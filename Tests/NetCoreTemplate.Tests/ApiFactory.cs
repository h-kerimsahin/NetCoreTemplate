using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Hangfire;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NetCoreTemplate.Domain.Entities;
using NetCoreTemplate.Domain.Interfaces.Security;
using NetCoreTemplate.Infrastructure.Persistence;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;

// Hangfire'ın JobStorage'ı statik olduğu için testler sırayla çalışır.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace NetCoreTemplate.Tests;

/// <summary>API'yi bellek içi veritabanı ve bellek içi Hangfire ile ayağa kaldırır.</summary>
public class ApiFactory : WebApplicationFactory<Program>
{
    public const string TestSecretKey = "test-only-signing-key-0123456789abcdefghijklmnopqrstuvwxyz-ABCDEFGHIJ";
    public const string Password = "Test-Passw0rd!";
    public const string AppBaseUrl = "https://app.example.test";

    private readonly string _databaseName = Guid.NewGuid().ToString();

    public string StorageRoot { get; } = Path.Combine(Path.GetTempPath(), "nct-tests", Guid.NewGuid().ToString("N"));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        // Erişilemeyen sunucu: Hangfire bellek içi depoya düşer.
        builder.UseSetting("ConnectionStrings:DefaultConnection", "Server=127.0.0.1,1;Database=x;User Id=x;Password=x;Connect Timeout=1;TrustServerCertificate=True");
        builder.UseSetting("JwtSettings:SecretKey", TestSecretKey);
        builder.UseSetting("EmailSettings:AppBaseUrl", AppBaseUrl);
        builder.UseSetting("FileStorage:LocalRootPath", StorageRoot);

        builder.ConfigureTestServices(services =>
        {
            // Hangfire sunucusu kaldırılır ki kuyruğa atılan e-postalar testte okunabilsin.
            var hangfireServers = services
                .Where(d => d.ServiceType == typeof(IHostedService) && d.ImplementationFactory?.Method.DeclaringType?.Assembly.GetName().Name?.StartsWith("Hangfire") == true)
                .ToList();
            foreach (var descriptor in hangfireServers) services.Remove(descriptor);

            var dbDescriptors = services
                .Where(d => d.ServiceType == typeof(DbContextOptions<AppDbContext>)
                            || d.ServiceType == typeof(IDbContextOptionsConfiguration<AppDbContext>))
                .ToList();
            foreach (var descriptor in dbDescriptors) services.Remove(descriptor);

            services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(_databaseName));
        });
    }

    public HttpClient CreateApiClient(string? accessToken = null)
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        if (accessToken != null) client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    public async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        using var scope = Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    public async Task<AppUser> CreateUserAsync(bool twoFactor = false)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
        var name = "u" + Guid.NewGuid().ToString("N")[..10];
        var user = new AppUser(name, $"{name}@example.test", hasher.HashPassword(Password));
        if (twoFactor) user.EnableTwoFactor(NetCoreTemplate.Domain.Enums.TwoFactorType.Email);
        db.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    /// <summary>Rol claim'i de içerebilen imzalı bir erişim token'ı üretir.</summary>
    public string TokenFor(AppUser user, string? role = null, string? securityStamp = null)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new("security_stamp", securityStamp ?? user.SecurityStamp)
        };
        if (role != null) claims.Add(new Claim(ClaimTypes.Role, role));

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(TestSecretKey));
        var token = new JwtSecurityToken("NetCoreTemplate", "NetCoreTemplate.Users", claims,
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha512));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    /// <summary>Verilen adrese kuyruğa atılmış son e-postanın HTML gövdesi.</summary>
    public string LastEmailBodyTo(string email)
    {
        var jobs = JobStorage.Current.GetMonitoringApi().EnqueuedJobs("default", 0, 1000);
        var job = jobs
            .Where(j => j.Value.Job?.Args.Count > 3 && (string)j.Value.Job.Args[1] == email)
            .OrderByDescending(j => j.Value.EnqueuedAt)
            .FirstOrDefault();
        Assert.True(job.Value != null, $"{email} adresine kuyrukta e-posta yok.");
        return (string)job.Value!.Job!.Args[3];
    }

    public static string ResetTokenIn(string body) => Uri.UnescapeDataString(Regex.Match(body, @"token=([^&""]+)").Groups[1].Value);

    public static string TwoFactorCodeIn(string body) => Regex.Match(body, @"border-radius: 8px;"">([^<]+)</p>").Groups[1].Value;

    public static async Task<JsonElement> DataOf(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement.GetProperty("data").Clone();
    }

    public Task<HttpResponseMessage> LoginAsync(HttpClient client, AppUser user) =>
        client.PostAsJsonAsync("/api/v1/auth/login", new { emailOrUserName = user.Email, password = Password, rememberMe = false });

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (Directory.Exists(StorageRoot)) Directory.Delete(StorageRoot, true);
    }
}
