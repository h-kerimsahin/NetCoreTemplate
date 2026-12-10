using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using NetCoreTemplate.Application.DTOs.Common;
using NetCoreTemplate.Application.DTOs.Settings;
using NetCoreTemplate.Application.Services;
using NetCoreTemplate.Domain.Entities;
using NetCoreTemplate.Domain.Enums;
using NetCoreTemplate.Domain.Interfaces;
using NetCoreTemplate.Domain.Interfaces.Security;

namespace NetCoreTemplate.Application.Features.Auth.Commands.ForgotPassword;

public class ForgotPasswordCommandHandler : IRequestHandler<ForgotPasswordCommand, ApiResponse<bool>>
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ITokenService _tokenService;
    private readonly IUserActivityLogger _activityLogger;
    private readonly ClientAppSettings _clientApp;

    public ForgotPasswordCommandHandler(IUnitOfWork unitOfWork, ITokenService tokenService, IUserActivityLogger activityLogger, IOptions<ClientAppSettings> clientApp)
    {
        _unitOfWork = unitOfWork;
        _tokenService = tokenService;
        _activityLogger = activityLogger;
        _clientApp = clientApp.Value;
    }

    public async Task<ApiResponse<bool>> Handle(ForgotPasswordCommand request, CancellationToken cancellationToken)
    {
        // Kullanıcı aranmadan önce denetlenir ki eksik ayar, e-postanın kayıtlı olup olmadığını ele vermesin.
        if (string.IsNullOrWhiteSpace(_clientApp.AppBaseUrl))
            throw new InvalidOperationException("EmailSettings:AppBaseUrl is not configured");

        var user = await _unitOfWork.AppUsers.GetByEmailAsync(request.Email, cancellationToken);
        if (user != null)
        {
            var resetTokenRaw = _tokenService.GenerateRandomToken(48);
            var resetToken = new AppUserRefreshToken(user.Id, _tokenService.HashToken(resetTokenRaw), DateTime.UtcNow.AddHours(1), TokenType.ResetPassword);

            await _unitOfWork.AppUserRefreshTokens.AddAsync(resetToken, cancellationToken);
            await _activityLogger.LogAsync(user.Id, UserActivityType.ForgotPasswordRequested, "Password reset requested", cancellationToken: cancellationToken);

            var resetLink = $"{_clientApp.AppBaseUrl.TrimEnd('/')}/reset-password?token={resetTokenRaw}&email={Uri.EscapeDataString(request.Email)}";
            var toEmail = request.Email;
            var subject = "Şifre Sıfırlama Talebi";
            var htmlString = $@"
<html>
<body style=""font-family: Arial, sans-serif; padding: 20px;"">
    <h2>Şifre Sıfırlama Talebi</h2>
    <p>Merhaba, şifrenizi sıfırlamak için aşağıdaki bağlantıya tıklayın:</p>
    <p><a href=""{resetLink}"" style=""padding: 10px 20px; background: #007bff; color: white; text-decoration: none; border-radius: 5px; display: inline-block;"">Şifremi Sıfırla</a></p>
    <p>Bu bağlantı 1 saat boyunca geçerlidir. Eğer bu talebi siz yapmadıysanız, bu e-postayı dikkate almayın.</p>
    <p>Saygılarımızla,<br/>NetCoreTemplate Ekibi</p>
</body>
</html>";

            await QueuedEmail.SaveAndSendAsync(_unitOfWork, toEmail, subject, htmlString, cancellationToken);
        }
        return ApiResponse.Success(true, StatusCodes.Status200OK, "Şifre sıfırlama bağlantısı e-posta adresinize gönderildi (kayıtlı ise).");
    }
}
