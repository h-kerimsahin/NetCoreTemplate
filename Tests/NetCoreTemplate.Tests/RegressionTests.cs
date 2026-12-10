using System.Net;
using System.Net.Http.Json;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NetCoreTemplate.Application.Behaviors;
using NetCoreTemplate.Application.Features.Auth.Commands.Login;
using NetCoreTemplate.Application.DTOs.Auth;
using NetCoreTemplate.Application.DTOs.Common;
using NetCoreTemplate.Domain.Enums;

namespace NetCoreTemplate.Tests;

public class RegressionTests : IDisposable
{
    private readonly ApiFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    private sealed class ListLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Add(formatter(state, exception));
    }

    [Fact]
    public async Task Request_logging_does_not_write_passwords()
    {
        var logger = new ListLogger<LoggingBehavior<LoginCommand, ApiResponse<LoginResponseDto>>>();
        var behavior = new LoggingBehavior<LoginCommand, ApiResponse<LoginResponseDto>>(logger);
        RequestHandlerDelegate<ApiResponse<LoginResponseDto>> next = _ => Task.FromResult<ApiResponse<LoginResponseDto>>(null!);

        await behavior.Handle(new LoginCommand("someone", "Very-Secret-Passw0rd!", false), next, CancellationToken.None);

        Assert.NotEmpty(logger.Messages);
        Assert.DoesNotContain(logger.Messages, m => m.Contains("Very-Secret-Passw0rd!"));
    }

    [Fact]
    public async Task Account_without_a_two_factor_method_logs_in_directly()
    {
        // Seed edilen SuperAdmin böyle kayıtlı: etkin bayrağı açık, yöntem None.
        var user = await _factory.CreateUserAsync();
        await _factory.WithDbAsync(async db =>
        {
            (await db.AppUsers.SingleAsync(u => u.Id == user.Id)).EnableTwoFactor(TwoFactorType.None);
            return await db.SaveChangesAsync();
        });

        var data = await ApiFactory.DataOf(await _factory.LoginAsync(_factory.CreateApiClient(), user));

        Assert.NotEqual("", data.GetProperty("accessToken").GetString());
    }

    [Fact]
    public async Task Stale_token_does_not_block_anonymous_endpoints()
    {
        var user = await _factory.CreateUserAsync();
        var client = _factory.CreateApiClient(_factory.TokenFor(user, securityStamp: "old-stamp"));

        var response = await _factory.LoginAsync(client, user);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Admin_unlock_is_persisted()
    {
        var user = await _factory.CreateUserAsync();
        var admin = await _factory.CreateUserAsync();
        var anonymous = _factory.CreateApiClient();
        for (var i = 0; i < 5; i++)
            await anonymous.PostAsJsonAsync("/api/v1/auth/login", new { emailOrUserName = user.Email, password = "Wrong-Passw0rd!", rememberMe = false });
        Assert.False((await _factory.LoginAsync(anonymous, user)).IsSuccessStatusCode);

        var unlock = await _factory.CreateApiClient(_factory.TokenFor(admin, "Admin"))
            .PostAsJsonAsync($"/api/v1/users-management/{user.Id}/unlock", new { });

        Assert.Equal(HttpStatusCode.OK, unlock.StatusCode);
        Assert.True((await _factory.LoginAsync(anonymous, user)).IsSuccessStatusCode);
    }
}
