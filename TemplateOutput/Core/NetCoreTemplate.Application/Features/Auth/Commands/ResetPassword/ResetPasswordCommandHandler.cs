using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using NetCoreTemplate.Application.DTOs.Common;
using NetCoreTemplate.Application.Exceptions;
using NetCoreTemplate.Domain.Enums;
using NetCoreTemplate.Domain.Interfaces;
using NetCoreTemplate.Domain.Interfaces.Security;

namespace NetCoreTemplate.Application.Features.Auth.Commands.ResetPassword;

public class ResetPasswordCommandHandler : IRequestHandler<ResetPasswordCommand, ApiResponse<bool>>
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IUserActivityLogger _activityLogger;
    private readonly ITokenService _tokenService;

    public ResetPasswordCommandHandler(IUnitOfWork unitOfWork, IPasswordHasher passwordHasher, IUserActivityLogger activityLogger, ITokenService tokenService)
    {
        _unitOfWork = unitOfWork;
        _passwordHasher = passwordHasher;
        _activityLogger = activityLogger;
        _tokenService = tokenService;
    }

    public async Task<ApiResponse<bool>> Handle(ResetPasswordCommand request, CancellationToken cancellationToken)
    {
        var user = await _unitOfWork.AppUsers.GetByEmailAsync(request.Email, cancellationToken) ?? throw new NotFoundException("User with email not found");
        var tokenHash = _tokenService.HashToken(request.Token);
        var tokenValid = await _unitOfWork.AppUserRefreshTokens.GetWhere(t => t.Token == tokenHash && t.AppUserId == user.Id && t.TokenType == TokenType.ResetPassword && !t.IsRevoked && t.ExpiresAt > DateTime.UtcNow, false).AnyAsync(cancellationToken);

        if (!tokenValid)
            throw new BusinessException("Invalid or expired reset token");

        _unitOfWork.AppUsers.Update(user);
        user.UpdatePassword(_passwordHasher.HashPassword(request.NewPassword));
        // Kullanılan bağlantı, diğer sıfırlama bağlantıları ve açık oturumlar birlikte iptal edilir.
        await _unitOfWork.AppUserRefreshTokens.RevokeAllTokensForUserAsync(user.Id, cancellationToken);

        await _activityLogger.LogAsync(user.Id, UserActivityType.PasswordReset, "Password reset successfully", cancellationToken: cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return ApiResponse.Success(true, StatusCodes.Status200OK, "Şifreniz başarıyla güncellendi.");
    }
}
