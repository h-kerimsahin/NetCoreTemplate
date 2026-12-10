using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using NetCoreTemplate.Domain.Entities;

namespace NetCoreTemplate.Tests;

public class AuthorizationTests : IDisposable
{
    private readonly ApiFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    private async Task<string> UploadAsync(AppUser owner)
    {
        var client = _factory.CreateApiClient(_factory.TokenFor(owner));
        var form = new MultipartFormDataContent
        {
            { new ByteArrayContent([1, 2, 3]), "File", "photo.jpg" },
            { new StringContent("avatars"), "Container" }
        };
        var data = await ApiFactory.DataOf(await client.PostAsync("/api/v1/file-storage/upload", form));
        return data.GetProperty("url").GetString()!;
    }

    private int StoredFileCount() =>
        Directory.Exists(_factory.StorageRoot) ? Directory.GetFiles(_factory.StorageRoot, "*.jpg", SearchOption.AllDirectories).Length : 0;

    private Task<HttpResponseMessage> DeleteAsync(AppUser caller, string url, string? role = null) =>
        _factory.CreateApiClient(_factory.TokenFor(caller, role))
            .DeleteAsync($"/api/v1/file-storage/delete?filePath={Uri.EscapeDataString(url)}");

    [Fact]
    public async Task User_cannot_delete_another_users_file()
    {
        var owner = await _factory.CreateUserAsync();
        var other = await _factory.CreateUserAsync();
        var url = await UploadAsync(owner);

        var response = await DeleteAsync(other, url);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(1, StoredFileCount());
    }

    [Fact]
    public async Task User_cannot_pass_the_ownership_check_with_a_traversal_path()
    {
        var owner = await _factory.CreateUserAsync();
        var other = await _factory.CreateUserAsync();
        var victim = await UploadAsync(owner);
        var own = await UploadAsync(other);
        var ownName = own[(own.LastIndexOf('/') + 1)..];

        var response = await DeleteAsync(other, $"{victim}/{ownName}/..");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(2, StoredFileCount());
    }

    [Fact]
    public async Task Owner_can_delete_own_file()
    {
        var owner = await _factory.CreateUserAsync();
        var url = await UploadAsync(owner);

        var response = await DeleteAsync(owner, url);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, StoredFileCount());
    }

    [Fact]
    public async Task Admin_can_delete_any_file()
    {
        var owner = await _factory.CreateUserAsync();
        var admin = await _factory.CreateUserAsync();
        var url = await UploadAsync(owner);

        var response = await DeleteAsync(admin, url, "Admin");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private Task<Guid> ProfileIdOf(AppUser user) =>
        _factory.WithDbAsync(db => db.AppUserProfiles.Where(p => p.AppUserId == user.Id).Select(p => p.Id).SingleAsync());

    [Fact]
    public async Task Regular_user_cannot_list_profiles()
    {
        var user = await _factory.CreateUserAsync();

        var response = await _factory.CreateApiClient(_factory.TokenFor(user)).GetAsync("/api/v1/user-profiles");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Regular_user_cannot_read_another_users_profile()
    {
        var owner = await _factory.CreateUserAsync();
        var other = await _factory.CreateUserAsync();

        var response = await _factory.CreateApiClient(_factory.TokenFor(other)).GetAsync($"/api/v1/user-profiles/{await ProfileIdOf(owner)}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Owner_and_admin_can_read_a_profile_and_admin_can_list()
    {
        var owner = await _factory.CreateUserAsync();
        var admin = await _factory.CreateUserAsync();
        var path = $"/api/v1/user-profiles/{await ProfileIdOf(owner)}";
        var adminClient = _factory.CreateApiClient(_factory.TokenFor(admin, "Admin"));

        Assert.Equal(HttpStatusCode.OK, (await _factory.CreateApiClient(_factory.TokenFor(owner)).GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.GetAsync("/api/v1/user-profiles")).StatusCode);
    }

    [Fact]
    public async Task Token_with_a_stale_security_stamp_is_rejected()
    {
        var user = await _factory.CreateUserAsync();
        var client = _factory.CreateApiClient(_factory.TokenFor(user, securityStamp: "old-stamp"));

        var response = await client.GetAsync($"/api/v1/user-profiles/{await ProfileIdOf(user)}");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Logout_all_devices_invalidates_the_current_token()
    {
        var user = await _factory.CreateUserAsync();
        var client = _factory.CreateApiClient(_factory.TokenFor(user));
        var path = $"/api/v1/user-profiles/{await ProfileIdOf(user)}";
        await ApiFactory.DataOf(await client.GetAsync(path));

        var logout = await client.PostAsJsonAsync("/api/v1/auth/logout-all-devices", new { });
        Assert.Equal(HttpStatusCode.OK, logout.StatusCode);

        // Damga 30 saniye önbellekte kalır; sürenin dolmasını taklit et.
        _factory.Services.GetRequiredService<IMemoryCache>().Remove($"user-stamp:{user.Id}");
        var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
