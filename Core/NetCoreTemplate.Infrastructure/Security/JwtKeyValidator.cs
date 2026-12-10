using System.Text;

namespace NetCoreTemplate.Infrastructure.Security;

public static class JwtKeyValidator
{
    private const int MinimumBytes = 64; // HS512
    private const int MinimumDistinctCharacters = 16;

    private static readonly string[] PlaceholderMarkers = ["CHANGE_ME", "PLEASE_CHANGE", "REPLACE_WITH", "__JWT_SECRET__"];

    public static string EnsureStrong(string? key)
    {
        var problem =
            string.IsNullOrWhiteSpace(key) ? "is not configured"
            : PlaceholderMarkers.Any(m => key.Contains(m, StringComparison.OrdinalIgnoreCase)) ? "is still a placeholder value"
            : Encoding.UTF8.GetByteCount(key) < MinimumBytes ? $"must be at least {MinimumBytes} bytes"
            : key.Distinct().Count() < MinimumDistinctCharacters ? "is too repetitive to be random"
            : null;

        return problem == null
            ? key!
            : throw new InvalidOperationException(
                $"JwtSettings:SecretKey {problem}. Set a random value with " +
                "`dotnet user-secrets set \"JwtSettings:SecretKey\" <value>` (development) " +
                "or the JwtSettings__SecretKey environment variable.");
    }
}
