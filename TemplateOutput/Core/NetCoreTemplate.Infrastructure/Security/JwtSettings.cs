namespace NetCoreTemplate.Infrastructure.Security;

public class JwtSettings
{
    public string Issuer { get; set; } = "NetCoreTemplate";
    public string Audience { get; set; } = "NetCoreTemplate.Users";
    public string SecretKey { get; set; } = "";
    public int AccessTokenExpirationMinutes { get; set; } = 15;
    public int RefreshTokenExpirationDays { get; set; } = 14;
}
