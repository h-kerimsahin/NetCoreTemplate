using NetCoreTemplate.Domain.Entities;
using NetCoreTemplate.Domain.Enums;

namespace NetCoreTemplate.Domain.Interfaces.Security;

public interface ITokenService
{
    (string accessToken, DateTime expiresAt) GenerateAccessToken(AppUser user);
    string GenerateRandomToken(int length = 32);
    /// <summary>Yüksek entropili belirteçlerin veritabanında saklanan ve indeksle aranan SHA-256 özeti.</summary>
    string HashToken(string rawToken);
    DateTime GetRefreshTokenExpiration();
    Task<bool> ValidateTokenAsync(string token);
}
