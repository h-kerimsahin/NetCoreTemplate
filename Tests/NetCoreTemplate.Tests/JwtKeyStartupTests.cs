using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace NetCoreTemplate.Tests;

public class JwtKeyStartupTests
{
    private sealed class KeyFactory(string key) : ApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("JwtSettings:SecretKey", key);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("too-short-key")]
    [InlineData("CHANGE_ME_DEV_ONLY_7f3a9c1e5b8d2f4a6c0e8b1d3f5a7c9e2b4d6f8a0c1e3b5d7f9a1c3e5")]
    [InlineData("REPLACE_WITH_MIN_64CHARS_CRYPTIC_SECRET_FROM_USER_SECRETS_OR_AZURE_KEY_VAULT")]
    [InlineData("THIS_IS_A_DEVELOPMENT_SECRET_KEY_PLEASE_CHANGE_IN_PRODUCTION_1234567890!@#$")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void Application_refuses_to_start_with_a_missing_or_weak_key(string key)
    {
        using var factory = new KeyFactory(key);

        Assert.ThrowsAny<Exception>(() => factory.CreateApiClient());
    }

    [Theory]
    [InlineData("appsettings.json")]
    [InlineData("appsettings.Development.json")]
    [InlineData("appsettings.Production.json")]
    public void Settings_files_ship_without_a_signing_key(string file)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "NetCoreTemplate.slnx"))) directory = directory.Parent;
        var path = Path.Combine(directory!.FullName, "Presentation", "NetCoreTemplate.Api", file);

        var config = new ConfigurationBuilder().AddJsonFile(path).Build();

        Assert.True(string.IsNullOrEmpty(config["JwtSettings:SecretKey"]));
    }
}
