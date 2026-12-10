using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using NetCoreTemplate.Domain.Enums;

namespace NetCoreTemplate.Tests;

public class TwoFactorTests : IDisposable
{
    private readonly ApiFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Login_with_two_factor_enabled_does_not_issue_tokens()
    {
        var client = _factory.CreateApiClient();
        var user = await _factory.CreateUserAsync(twoFactor: true);

        var data = await ApiFactory.DataOf(await _factory.LoginAsync(client, user));

        Assert.True(data.GetProperty("isTwoFactorRequired").GetBoolean());
        Assert.Equal("", data.GetProperty("accessToken").GetString());
        Assert.Equal("", data.GetProperty("refreshToken").GetString());
        var refreshTokens = await _factory.WithDbAsync(db => db.AppUserRefreshTokens.CountAsync(t => t.AppUserId == user.Id && t.TokenType == TokenType.RefreshToken));
        Assert.Equal(0, refreshTokens);
    }

    [Fact]
    public async Task Emailed_code_completes_the_login_once_and_is_not_stored_in_plain_text()
    {
        var client = _factory.CreateApiClient();
        var user = await _factory.CreateUserAsync(twoFactor: true);
        await _factory.LoginAsync(client, user);
        var code = ApiFactory.TwoFactorCodeIn(_factory.LastEmailBodyTo(user.Email));

        var stored = await _factory.WithDbAsync(db => db.AppUserRefreshTokens.Where(t => t.AppUserId == user.Id && t.TokenType == TokenType.TwoFactor).Select(t => t.Token).ToListAsync());
        Assert.NotEmpty(stored);
        Assert.DoesNotContain(code, stored);

        var request = new { emailOrUserName = user.Email, code };
        var data = await ApiFactory.DataOf(await client.PostAsJsonAsync("/api/v1/auth/verify-2fa", request));
        Assert.NotEqual("", data.GetProperty("accessToken").GetString());

        var replay = await client.PostAsJsonAsync("/api/v1/auth/verify-2fa", request);
        Assert.False(replay.IsSuccessStatusCode);
    }

    [Fact]
    public async Task Wrong_codes_lock_the_account()
    {
        var client = _factory.CreateApiClient();
        var user = await _factory.CreateUserAsync(twoFactor: true);
        await _factory.LoginAsync(client, user);
        var code = ApiFactory.TwoFactorCodeIn(_factory.LastEmailBodyTo(user.Email));

        for (var i = 0; i < 5; i++)
            await client.PostAsJsonAsync("/api/v1/auth/verify-2fa", new { emailOrUserName = user.Email, code = "wrong!" });
        var afterLockout = await client.PostAsJsonAsync("/api/v1/auth/verify-2fa", new { emailOrUserName = user.Email, code });

        Assert.False(afterLockout.IsSuccessStatusCode);
    }

    [Fact]
    public async Task Enabling_two_factor_is_persisted()
    {
        var user = await _factory.CreateUserAsync();
        var client = _factory.CreateApiClient(_factory.TokenFor(user));

        await ApiFactory.DataOf(await client.PostAsJsonAsync("/api/v1/auth/enable-2fa", new { type = "Email" }));

        var enabled = await _factory.WithDbAsync(db => db.AppUsers.Where(u => u.Id == user.Id).Select(u => u.TwoFactorEnabled).SingleAsync());
        Assert.True(enabled);
    }
}
