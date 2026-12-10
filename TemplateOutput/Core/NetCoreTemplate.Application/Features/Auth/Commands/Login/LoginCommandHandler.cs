using AutoMapper;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Http;
using NetCoreTemplate.Application.DTOs.Auth;
using NetCoreTemplate.Application.DTOs.Common;
using NetCoreTemplate.Application.Exceptions;
using NetCoreTemplate.Application.Services;
using NetCoreTemplate.Domain.Entities;
using NetCoreTemplate.Domain.Enums;
using NetCoreTemplate.Domain.Interfaces;
using NetCoreTemplate.Domain.Interfaces.Security;

namespace NetCoreTemplate.Application.Features.Auth.Commands.Login;

public class LoginCommandHandler : IRequestHandler<LoginCommand, ApiResponse<LoginResponseDto>>
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IPasswordHasher _passwordHasher;
    private readonly ITokenService _tokenService;
    private readonly IUserActivityLogger _activityLogger;
    private readonly IMapper _mapper;

    public LoginCommandHandler(IUnitOfWork unitOfWork, IPasswordHasher passwordHasher, ITokenService tokenService, IUserActivityLogger activityLogger, IMapper mapper)
    {
        _unitOfWork = unitOfWork;
        _passwordHasher = passwordHasher;
        _tokenService = tokenService;
        _activityLogger = activityLogger;
        _mapper = mapper;
    }

    public async Task<ApiResponse<LoginResponseDto>> Handle(LoginCommand request, CancellationToken cancellationToken)
    {
        var user = await _unitOfWork.AppUsers.GetByEmailOrUserNameAsync(request.EmailOrUserName, cancellationToken);
        if (user == null)
        {
            throw new UnauthorizedException("Geçersiz giriş bilgileri");
        }

        if (user.IsLockedOut)
        {
            await _activityLogger.LogAsync(user.Id, UserActivityType.AccountLocked, "Account locked due to failed login attempts", ipAddress: request.IpAddress, userAgent: request.UserAgent, cancellationToken: cancellationToken);
            throw new UnauthorizedException($"Hesap şu ana kadar kilitlendi: {user.LockoutEndDate:O}");
        }

        var passwordValid = _passwordHasher.VerifyPassword(request.Password, user.PasswordHash);

        // Sorgular izlemesiz döner; değişikliklerin kaydedilmesi için önce izlemeye alınır.
        _unitOfWork.AppUsers.Update(user);

        if (!passwordValid)
        {
            user.RecordFailedLogin();
            await _activityLogger.LogAsync(user.Id, UserActivityType.LoginFailed, $"Failed login attempt from {request.IpAddress}", ipAddress: request.IpAddress, userAgent: request.UserAgent, cancellationToken: cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            throw new UnauthorizedException("Geçersiz giriş bilgileri");
        }

        // Seed edilen hesaplarda bayrak açık ama yöntem None olabilir; bu 2FA kurulmamış demektir.
        if (user.TwoFactorEnabled && user.TwoFactorType != TwoFactorType.None)
        {
            // Hatalı deneme sayacı ikinci adım tamamlanana kadar sıfırlanmaz.
            await SendTwoFactorCodeAsync(user, cancellationToken);
            var pending = new LoginResponseDto(string.Empty, default, string.Empty, default, IsTwoFactorRequired: true);
            return ApiResponse.Success(pending, StatusCodes.Status200OK, "Doğrulama kodu e-posta adresinize gönderildi.");
        }

        user.RecordSuccessfulLogin();
        user.ResetAccessFailedCount();

        var (accessToken, accessExpires) = _tokenService.GenerateAccessToken(user);
        var refreshTokenRaw = _tokenService.GenerateRandomToken(64);
        var refreshExpires = _tokenService.GetRefreshTokenExpiration();
        var refreshToken = new AppUserRefreshToken(user.Id, _tokenService.HashToken(refreshTokenRaw), refreshExpires, TokenType.RefreshToken, request.IpAddress);

        await _unitOfWork.AppUserRefreshTokens.AddAsync(refreshToken, cancellationToken);
        await _activityLogger.LogAsync(user.Id, UserActivityType.Login, $"Successful login from {request.IpAddress}", ipAddress: request.IpAddress, userAgent: request.UserAgent, cancellationToken: cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var dto = new LoginResponseDto(accessToken, accessExpires, refreshTokenRaw, refreshExpires);
        return ApiResponse.Success(dto, StatusCodes.Status200OK, "Giriş başarılı.");
    }

    private async Task SendTwoFactorCodeAsync(AppUser user, CancellationToken cancellationToken)
    {
        var previousCodes = await _unitOfWork.AppUserRefreshTokens
            .GetWhere(t => t.AppUserId == user.Id && t.TokenType == TokenType.TwoFactor && !t.IsRevoked, false)
            .ToListAsync(cancellationToken);
        foreach (var previous in previousCodes)
        {
            _unitOfWork.AppUserRefreshTokens.Update(previous);
            previous.Revoke();
        }

        // Kod kısa olduğu için hızlı özet yerine parola özetleyicisiyle saklanır.
        var code = _tokenService.GenerateRandomToken(6);
        var codeToken = new AppUserRefreshToken(user.Id, _passwordHasher.HashPassword(code), DateTime.UtcNow.AddMinutes(5), TokenType.TwoFactor);
        await _unitOfWork.AppUserRefreshTokens.AddAsync(codeToken, cancellationToken);

        var htmlString = $@"
<html>
<body style=""font-family: Arial, sans-serif; padding: 20px;"">
    <h2>İki Faktörlü Doğrulama</h2>
    <p>Giriş işlemini tamamlamak için doğrulama kodunuz:</p>
    <p style=""font-size: 32px; font-weight: bold; letter-spacing: 8px; padding: 20px; background: #f5f5f5; display: inline-block; border-radius: 8px;"">{code}</p>
    <p>Bu kod 5 dakika boyunca geçerlidir. Giriş yapmayı siz denemediyseniz şifrenizi değiştirin.</p>
    <p>Saygılarımızla,<br/>NetCoreTemplate Ekibi</p>
</body>
</html>";

        await QueuedEmail.SaveAndSendAsync(_unitOfWork, user.Email, "İki Faktörlü Doğrulama Kodu", htmlString, cancellationToken);
    }
}
