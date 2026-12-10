using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using NetCoreTemplate.Domain.Enums;

namespace NetCoreTemplate.Tests;

public class TokenStorageTests : IDisposable
{
    private const string NewPassword = "Another-Passw0rd!";
    private readonly ApiFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    private static string Sha256(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    [Fact]
    public async Task Refresh_token_is_stored_as_its_sha256_hash()
    {
        var client = _factory.CreateApiClient();
        var user = await _factory.CreateUserAsync();

        var data = await ApiFactory.DataOf(await _factory.LoginAsync(client, user));
        var raw = data.GetProperty("refreshToken").GetString()!;

        var stored = await _factory.WithDbAsync(db => db.AppUserRefreshTokens.Where(t => t.AppUserId == user.Id).Select(t => t.Token).SingleAsync());
        Assert.Equal(Sha256(raw), stored);
    }

    [Fact]
    public async Task Refresh_token_can_be_used_only_once()
    {
        var client = _factory.CreateApiClient();
        var user = await _factory.CreateUserAsync();
        var login = await ApiFactory.DataOf(await _factory.LoginAsync(client, user));
        var request = new { refreshToken = login.GetProperty("refreshToken").GetString() };

        var first = await ApiFactory.DataOf(await client.PostAsJsonAsync("/api/v1/auth/refresh", request));
        var replay = await client.PostAsJsonAsync("/api/v1/auth/refresh", request);

        Assert.False(replay.IsSuccessStatusCode);
        await ApiFactory.DataOf(await client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = first.GetProperty("refreshToken").GetString() }));
    }

    [Fact]
    public async Task Reset_token_is_hashed_and_the_link_uses_the_configured_base_url()
    {
        var client = _factory.CreateApiClient();
        var user = await _factory.CreateUserAsync();

        await ApiFactory.DataOf(await client.PostAsJsonAsync("/api/v1/auth/forgot-password", new { email = user.Email }));

        var body = _factory.LastEmailBodyTo(user.Email);
        var raw = ApiFactory.ResetTokenIn(body);
        Assert.Contains($"{ApiFactory.AppBaseUrl}/reset-password?token=", body);

        var stored = await _factory.WithDbAsync(db => db.AppUserRefreshTokens.Where(t => t.AppUserId == user.Id && t.TokenType == TokenType.ResetPassword).Select(t => t.Token).SingleAsync());
        Assert.Equal(Sha256(raw), stored);

        var payloads = await _factory.WithDbAsync(db => db.BackgroundJobLogs.Select(j => j.Payload).ToListAsync());
        Assert.DoesNotContain(payloads, p => p != null && p.Contains(raw));
    }

    [Fact]
    public async Task Newest_reset_link_changes_the_password_and_works_only_once()
    {
        var client = _factory.CreateApiClient();
        var user = await _factory.CreateUserAsync();
        await client.PostAsJsonAsync("/api/v1/auth/forgot-password", new { email = user.Email });
        await Task.Delay(1100); // Hangfire EnqueuedAt sıralaması için
        await client.PostAsJsonAsync("/api/v1/auth/forgot-password", new { email = user.Email });
        var request = new { email = user.Email, token = ApiFactory.ResetTokenIn(_factory.LastEmailBodyTo(user.Email)), newPassword = NewPassword, confirmNewPassword = NewPassword };

        await ApiFactory.DataOf(await client.PostAsJsonAsync("/api/v1/auth/reset-password", request));
        var replay = await client.PostAsJsonAsync("/api/v1/auth/reset-password", request);
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { emailOrUserName = user.Email, password = NewPassword, rememberMe = false });

        Assert.False(replay.IsSuccessStatusCode);
        Assert.True(login.IsSuccessStatusCode);
    }

    [Fact]
    public async Task Audit_and_activity_records_do_not_contain_secrets()
    {
        var client = _factory.CreateApiClient();
        var user = await _factory.CreateUserAsync();
        await ApiFactory.DataOf(await _factory.LoginAsync(client, user));
        await client.PostAsJsonAsync("/api/v1/auth/forgot-password", new { email = user.Email });
        var resetToken = ApiFactory.ResetTokenIn(_factory.LastEmailBodyTo(user.Email));
        await client.PostAsJsonAsync("/api/v1/auth/reset-password", new { email = user.Email, token = resetToken, newPassword = NewPassword, confirmNewPassword = NewPassword });

        // Değişiklik izlenen (tracked) bir kayıt üzerinden de yapılır ki "güncelleme" denetimi çalışsın.
        var (oldHash, oldStamp, newHash, newStamp) = await _factory.WithDbAsync(async db =>
        {
            var tracked = await db.AppUsers.SingleAsync(u => u.Id == user.Id);
            var before = (tracked.PasswordHash, tracked.SecurityStamp);
            tracked.UpdatePassword("brand-new-password-hash");
            await db.SaveChangesAsync();
            return (before.PasswordHash, before.SecurityStamp, tracked.PasswordHash, tracked.SecurityStamp);
        });

        var tokens = await _factory.WithDbAsync(db => db.AppUserRefreshTokens.Select(t => t.Token).ToListAsync());
        var secrets = new List<string> { user.PasswordHash, user.SecurityStamp, oldHash, oldStamp, newHash, newStamp, resetToken };
        secrets.AddRange(tokens);

        var written = await _factory.WithDbAsync(async db =>
        {
            var audit = await db.AuditEntries.Select(a => (a.OldValue ?? "") + "|" + (a.NewValue ?? "")).ToListAsync();
            var activity = await db.AppUserActivities.Select(a => a.Description).ToListAsync();
            return string.Join("\n", audit.Concat(activity));
        });

        foreach (var secret in secrets) Assert.DoesNotContain(secret, written);
        // Değişikliğin kendisi yine de kayıtlı olmalı.
        var passwordChangeAudited = await _factory.WithDbAsync(db => db.AuditEntries.AnyAsync(a => a.EntityId == user.Id && a.PropertyName == "PasswordHash" && a.EntityState == 2));
        Assert.True(passwordChangeAudited);
    }
}
