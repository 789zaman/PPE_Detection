using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Ppe.Api.Auth;
using Ppe.Infrastructure.Persistence;

namespace Ppe.Tests;

/// <summary>Regression tests for the VAPT findings (evidence/VAPT-FINAL-REPORT.md).</summary>
public sealed class SecurityTests : IDisposable
{
    private const string CommittedJwtKey = "dev-only-change-me-please-use-32-chars!";
    private readonly ApiFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    private static string Jwt(string key, string role, TimeSpan? lifetime = null)
    {
        var creds = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)), SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer: "ppe",
            audience: "ppe",
            claims:
            [
                new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
                new Claim(ClaimTypes.Name, "t"),
                new Claim(ClaimTypes.Email, "t@test.local"),
                new Claim(ClaimTypes.Role, role)
            ],
            expires: DateTime.UtcNow.Add(lifetime ?? TimeSpan.FromMinutes(10)),
            signingCredentials: creds);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private HttpClient ClientAs(string role)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Jwt(ApiFactory.JwtKey, role));
        return client;
    }

    private static object Register(string email) => new
    {
        fullName = "Admin",
        email,
        password = "password1",
        confirmPassword = "password1"
    };

    // F-3
    [Theory]
    [InlineData(CommittedJwtKey)]
    [InlineData("")]
    [InlineData("short-key")]
    public void Startup_refuses_missing_weak_or_committed_jwt_key(string key)
    {
        using var factory = new ApiFactory(new Dictionary<string, string?> { ["Jwt:Key"] = key });
        Assert.ThrowsAny<InvalidOperationException>(() => factory.CreateClient());
    }

    // F-4
    [Theory]
    [InlineData("dev-internal-token")]
    [InlineData("")]
    public void Startup_refuses_committed_or_missing_internal_token(string token)
    {
        using var factory = new ApiFactory(new Dictionary<string, string?> { ["Internal:Token"] = token });
        Assert.ThrowsAny<InvalidOperationException>(() => factory.CreateClient());
    }

    // F-3
    [Fact]
    public async Task Token_forged_with_committed_key_is_rejected()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Jwt(CommittedJwtKey, "Super_Admin"));
        var res = await client.GetAsync("/api/v1/ppe/violations");
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    // F-4
    [Theory]
    [InlineData(null)]
    [InlineData("dev-internal-token")]
    [InlineData("wrong")]
    public async Task Internal_endpoints_reject_missing_or_wrong_token(string? token)
    {
        var client = _factory.CreateClient();
        if (token is not null)
            client.DefaultRequestHeaders.Add("X-Internal-Token", token);
        var res = await client.GetAsync("/internal/ai/configuration");
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    // F-4: with Internal:Port set, /internal is not served on the public listener.
    [Fact]
    public async Task Internal_routes_are_hidden_on_the_public_port()
    {
        using var factory = new ApiFactory(new Dictionary<string, string?> { ["Internal:Port"] = "59999" });
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Internal-Token", ApiFactory.InternalToken);
        var res = await client.GetAsync("/internal/ai/configuration");
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
        var health = await client.GetAsync("/health/live");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
    }

    // F-9
    [Fact]
    public async Task Concurrent_first_registration_creates_exactly_one_super_admin()
    {
        var tasks = Enumerable.Range(0, 30).Select(i =>
            _factory.CreateClient().PostAsJsonAsync("/api/v1/auth/register", Register($"race{i}@test.local")));
        var results = await Task.WhenAll(tasks);
        Assert.Equal(1, results.Count(r => r.IsSuccessStatusCode));

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.Users.CountAsync(u => u.Role == "Super_Admin"));
    }

    [Fact]
    public async Task Registration_can_be_disabled()
    {
        using var factory = new ApiFactory(new Dictionary<string, string?> { ["Auth:BootstrapRegistration"] = "false" });
        var res = await factory.CreateClient().PostAsJsonAsync("/api/v1/auth/register", Register("x@test.local"));
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    // F-12
    [Fact]
    public async Task Refresh_tokens_are_stored_hashed_and_still_work()
    {
        var client = _factory.CreateClient();
        var reg = await client.PostAsJsonAsync("/api/v1/auth/register", Register("hash@test.local"));
        reg.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await reg.Content.ReadAsStringAsync());
        var refresh = doc.RootElement.GetProperty("refreshToken").GetString()!;

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var stored = await db.RefreshTokens.Select(x => x.Token).ToListAsync();
            Assert.DoesNotContain(refresh, stored);
            Assert.Contains(AuthService.HashRefreshToken(refresh), stored);
        }

        var ok = await client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = refresh });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var replay = await client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = refresh });
        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);
        var hashAsToken = await client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = AuthService.HashRefreshToken(refresh) });
        Assert.Equal(HttpStatusCode.Unauthorized, hashAsToken.StatusCode);
    }

    // F-10 / F-11
    [Theory]
    [InlineData("POST", "/api/v1/ppe/notifications/{id}/acknowledge")]
    [InlineData("POST", "/api/v1/ppe/notifications/{id}/resolve")]
    [InlineData("POST", "/api/v1/ppe/notifications/{id}/read")]
    [InlineData("POST", "/api/v1/ppe/notifications/read-all")]
    [InlineData("GET", "/api/v1/ppe/violations/export")]
    public async Task Viewer_cannot_act_on_notifications_or_export(string method, string path)
    {
        var client = ClientAs("Viewer");
        var res = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path.Replace("{id}", Guid.NewGuid().ToString())));
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task Viewer_can_read_and_unknown_role_cannot()
    {
        Assert.Equal(HttpStatusCode.OK, (await ClientAs("Viewer").GetAsync("/api/v1/ppe/violations")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ClientAs("Hacker").GetAsync("/api/v1/ppe/violations")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ClientAs("Hacker").GetAsync("/api/v1/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Reviewer_can_export()
    {
        var res = await ClientAs("Reviewer").GetAsync("/api/v1/ppe/violations/export");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    // F-7 stays closed
    [Fact]
    public async Task Snapshots_require_authentication()
    {
        var res = await _factory.CreateClient().GetAsync("/snapshots/anything.jpg");
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    // F-13
    [Fact]
    public async Task Cors_does_not_reflect_arbitrary_or_loopback_origins()
    {
        var client = _factory.CreateClient();
        foreach (var origin in new[] { "http://evil.example", "http://127.0.0.1:9999" })
        {
            var req = new HttpRequestMessage(HttpMethod.Options, "/api/v1/ppe/violations");
            req.Headers.Add("Origin", origin);
            req.Headers.Add("Access-Control-Request-Method", "GET");
            var res = await client.SendAsync(req);
            Assert.False(res.Headers.Contains("Access-Control-Allow-Origin"), origin);
        }

        var good = new HttpRequestMessage(HttpMethod.Options, "/api/v1/ppe/violations");
        good.Headers.Add("Origin", "http://localhost:4200");
        good.Headers.Add("Access-Control-Request-Method", "GET");
        var ok = await client.SendAsync(good);
        Assert.Equal("http://localhost:4200", ok.Headers.GetValues("Access-Control-Allow-Origin").Single());
    }

    [Fact]
    public async Task OpenApi_is_not_served_outside_development()
    {
        var res = await _factory.CreateClient().GetAsync("/openapi/v1.json");
        Assert.NotEqual(HttpStatusCode.OK, res.StatusCode);
    }

    // N-1 / N-2
    [Fact]
    public async Task Responses_carry_security_headers_and_no_server_banner()
    {
        var res = await _factory.CreateClient().GetAsync("/health/live");
        Assert.Equal("nosniff", res.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", res.Headers.GetValues("X-Frame-Options").Single());
        Assert.True(res.Headers.Contains("Content-Security-Policy"));
        Assert.False(res.Headers.Contains("Server"));
    }

    // F-1 / N-6: MediaMTX HTTP auth decisions
    private async Task<HttpStatusCode> MediaMtx(object body)
    {
        var res = await _factory.CreateClient().PostAsJsonAsync("/internal/mediamtx/auth", body);
        return res.StatusCode;
    }

    [Fact]
    public async Task MediaMtx_denies_anonymous_publish_read_and_api()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, await MediaMtx(new { user = "", password = "", action = "publish", path = "cam-live-01", protocol = "rtsp", query = "" }));
        Assert.Equal(HttpStatusCode.Unauthorized, await MediaMtx(new { user = "", password = "", action = "read", path = "cam-live-01", protocol = "rtsp", query = "" }));
        Assert.Equal(HttpStatusCode.Unauthorized, await MediaMtx(new { user = "", password = "", action = "read", path = "cam-live-01", protocol = "webrtc", query = "" }));
        Assert.Equal(HttpStatusCode.Unauthorized, await MediaMtx(new { user = "", password = "", action = "api", path = "", protocol = "", query = "" }));
        // Reader credential cannot publish or use the API.
        Assert.Equal(HttpStatusCode.Unauthorized, await MediaMtx(new { user = ApiFactory.ReadUser, password = ApiFactory.ReadPassword, action = "publish", path = "cam-live-01", protocol = "rtsp", query = "" }));
        Assert.Equal(HttpStatusCode.Unauthorized, await MediaMtx(new { user = ApiFactory.ReadUser, password = ApiFactory.ReadPassword, action = "api", path = "", protocol = "", query = "" }));
        // A JWT signed with the committed key is not a valid viewer.
        Assert.Equal(HttpStatusCode.Unauthorized, await MediaMtx(new { user = "", password = "", action = "read", path = "cam-live-01", protocol = "webrtc", query = "jwt=" + Jwt(CommittedJwtKey, "Super_Admin") }));
        // JWT is only accepted for WebRTC playback, not to publish.
        Assert.Equal(HttpStatusCode.Unauthorized, await MediaMtx(new { user = "", password = "", action = "publish", path = "cam-live-01", protocol = "webrtc", query = "jwt=" + Jwt(ApiFactory.JwtKey, "Super_Admin") }));
    }

    [Fact]
    public async Task MediaMtx_allows_each_credential_for_its_own_action()
    {
        Assert.Equal(HttpStatusCode.OK, await MediaMtx(new { user = ApiFactory.PublishUser, password = ApiFactory.PublishPassword, action = "publish", path = "cam-live-01", protocol = "rtsp", query = "" }));
        Assert.Equal(HttpStatusCode.OK, await MediaMtx(new { user = ApiFactory.ReadUser, password = ApiFactory.ReadPassword, action = "read", path = "cam-live-01", protocol = "rtsp", query = "" }));
        Assert.Equal(HttpStatusCode.OK, await MediaMtx(new { user = ApiFactory.ApiUser, password = ApiFactory.ApiPassword, action = "api", path = "", protocol = "", query = "" }));
        Assert.Equal(HttpStatusCode.OK, await MediaMtx(new { user = "", password = "", action = "read", path = "cam-live-01", protocol = "webrtc", query = "jwt=" + Jwt(ApiFactory.JwtKey, "Viewer") }));
    }
}
