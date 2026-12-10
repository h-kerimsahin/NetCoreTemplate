using MediatR;
using Microsoft.AspNetCore.Http;
using NetCoreTemplate.Application.DTOs.Auth;
using NetCoreTemplate.Application.DTOs.Common;
using NetCoreTemplate.Application.Exceptions;
using NetCoreTemplate.Domain.Enums;
using NetCoreTemplate.Domain.Interfaces;
using NetCoreTemplate.Domain.Interfaces.Security;

namespace NetCoreTemplate.Application.Features.Auth.Commands.RefreshToken;

public class RefreshTokenCommandHandler : IRequestHandler<RefreshTokenCommand, ApiResponse<RefreshTokenResponseDto>>
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ITokenService _tokenService;

    public RefreshTokenCommandHandler(IUnitOfWork unitOfWork, ITokenService tokenService)
    {
        _unitOfWork = unitOfWork;
        _tokenService = tokenService;
    }

    public async Task<ApiResponse<RefreshTokenResponseDto>> Handle(RefreshTokenCommand request, CancellationToken cancellationToken)
    {
        var matching = await _unitOfWork.AppUserRefreshTokens.GetByTokenAsync(_tokenService.HashToken(request.Token), cancellationToken);

        if (matching == null || matching.IsRevoked || matching.TokenType != TokenType.RefreshToken || matching.ExpiresAt < DateTime.UtcNow)
            throw new UnauthorizedException("Invalid or expired refresh token");

        var user = await _unitOfWork.AppUsers.GetByIdAsync(matching.AppUserId, cancellationToken) ?? throw new NotFoundException(nameof(Domain.Entities.AppUser), matching.AppUserId);

        _unitOfWork.AppUserRefreshTokens.Update(matching);
        matching.Revoke();

        var (accessToken, accessExpires) = _tokenService.GenerateAccessToken(user);
        var newRefreshRaw = _tokenService.GenerateRandomToken(64);
        var newRefreshExpires = _tokenService.GetRefreshTokenExpiration();

        await _unitOfWork.AppUserRefreshTokens.AddAsync(new Domain.Entities.AppUserRefreshToken(user.Id, _tokenService.HashToken(newRefreshRaw), newRefreshExpires, TokenType.RefreshToken, request.IpAddress), cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var dto = new RefreshTokenResponseDto(accessToken, accessExpires, newRefreshRaw, newRefreshExpires);
        return ApiResponse.Success(dto, StatusCodes.Status200OK, "Token yenileme başarılı.");
    }
}
