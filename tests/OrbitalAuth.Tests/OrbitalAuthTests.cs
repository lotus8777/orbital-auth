using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using OrbitalAuth.Web.Services;
using Xunit;

namespace OrbitalAuth.Tests;

public class CryptoAndDbTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"orbital-test-{Guid.NewGuid():N}");

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void PasswordHasher_MatchesPythonScryptAndPbkdf2Vectors()
    {
        const string scryptFromPython =
            "scrypt$00112233445566778899aabbccddeeff$7afdf0fa217f4e50b118debaebd611c5e54f48aa2bb6525f4cd8380248fb99f3";
        const string pbkdf2FromPython =
            "pbkdf2$00112233445566778899aabbccddeeff$67abce178419177963524725e6fc9b6169a5c025db694618b63f6400e70a3432";

        Assert.True(PasswordHasher.Verify("orbital-pass", scryptFromPython));
        Assert.True(PasswordHasher.Verify("orbital-pass", pbkdf2FromPython));
        Assert.False(PasswordHasher.Verify("wrong-pass", scryptFromPython));

        var fresh = PasswordHasher.Hash("new-secret");
        Assert.StartsWith("scrypt$", fresh);
        Assert.True(PasswordHasher.Verify("new-secret", fresh));
    }

    [Fact]
    public void AuthDb_SeedsAdminAndPulseClient_AndHandlesInviteOAuthFlow()
    {
        using var db = new AuthDb(_tempDir, "1x2y ID", "Hub", "admin", "admin@1x2y.uk", "AdminPass123!");

        var overview = db.GetAdminOverview();
        Assert.Single(overview.Users);
        Assert.Equal("admin", overview.Users[0].Username);
        Assert.Contains(overview.Clients, c => c.ClientId == "pulse");

        // Invite-only registration
        Assert.Throws<AuthForbiddenException>(() =>
            db.RegisterUser("alice", "alice@1x2y.uk", "Pass1234!"));

        var inv = db.CreateInvite("admin", maxUses: 1, expiresHours: 24, note: "test");
        var alice = db.RegisterUser("alice", "alice@1x2y.uk", "Pass1234!", "Alice", inv.Code);
        Assert.Equal("user", alice.Role);

        var auth = db.Authenticate("alice", "Pass1234!");
        Assert.NotNull(auth);
        var verified = db.VerifySession(auth.Value.RawToken);
        Assert.NotNull(verified);
        Assert.Equal("alice", verified.Username);

        // OAuth2 code -> token exchange
        var client = db.CreateOAuthClient("admin", "TestApp", "https://app.1x2y.uk/cb");
        var code = db.CreateOAuthCode(client.ClientId, alice.Id, "https://app.1x2y.uk/cb");
        var tok = db.ExchangeOAuthCode(code, client.ClientId, client.ClientSecret!, "https://app.1x2y.uk/cb",
            "https://auth.1x2y.uk", "test-jwt-secret");
        Assert.Equal("Bearer", tok.TokenType);
        Assert.NotNull(db.VerifyOAuthToken(tok.AccessToken));
    }

    [Fact]
    public void Captcha_IsCaseInsensitiveAndSingleUse()
    {
        var settings = AuthSettings.Load(_tempDir);
        var cap = new CaptchaService(settings);
        var (code, cookie) = cap.Create();
        Assert.True(cap.Verify(cookie, code.ToLowerInvariant()));
        Assert.False(cap.Verify(cookie, code));
    }
}

public class ApiIntegrationTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"orbital-api-{Guid.NewGuid():N}");

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task Config_OidcDiscovery_Captcha_And_AuthEndpoints_Work()
    {
        Environment.SetEnvironmentVariable("DATA_DIR", _tempDir);
        Environment.SetEnvironmentVariable("ADMIN_USERNAME", "admin");
        Environment.SetEnvironmentVariable("ADMIN_EMAIL", "admin@1x2y.uk");
        Environment.SetEnvironmentVariable("ADMIN_PASSWORD", "AdminPass123!");
        Environment.SetEnvironmentVariable("ISSUER", "https://auth.1x2y.uk");
        Environment.SetEnvironmentVariable("JWT_SECRET", "integration-test-secret");
        Environment.SetEnvironmentVariable("COOKIE_DOMAIN", "");

        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(b => b.UseEnvironment("Development"));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });

        // Home page renders Blazor app
        var home = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, home.StatusCode);

        // Split admin pages render Blazor app & legacy /admin redirects cleanly
        foreach (var path in new[] { "/admin/settings", "/admin/users", "/admin/invites", "/admin/clients", "/admin/logs" })
        {
            var resp = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        }

        using var noRedirectClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });
        var adminRoot = await noRedirectClient.GetAsync("/admin");
        Assert.Equal(HttpStatusCode.Found, adminRoot.StatusCode);
        Assert.EndsWith("/admin/settings", adminRoot.Headers.Location?.ToString());

        var adminLegacyUsers = await noRedirectClient.GetAsync("/admin?tab=Users");
        Assert.Equal(HttpStatusCode.Found, adminLegacyUsers.StatusCode);
        Assert.EndsWith("/admin/users", adminLegacyUsers.Headers.Location?.ToString());

        var adminUnknown = await noRedirectClient.GetAsync("/admin/unknown");
        Assert.Equal(HttpStatusCode.Found, adminUnknown.StatusCode);
        Assert.EndsWith("/admin/settings", adminUnknown.Headers.Location?.ToString());

        // Config
        var cfg = await client.GetFromJsonAsync<JsonElement>("/api/config");
        Assert.Equal("1x2y ID", cfg.GetProperty("site_title").GetString());
        Assert.Equal("invite", cfg.GetProperty("registration_mode").GetString());

        // OIDC discovery
        var oidc = await client.GetFromJsonAsync<JsonElement>("/.well-known/openid-configuration");
        Assert.Equal("https://auth.1x2y.uk", oidc.GetProperty("issuer").GetString());
        Assert.Equal("https://auth.1x2y.uk/oauth/token", oidc.GetProperty("token_endpoint").GetString());

        // Internal verify unauthenticated
        var verifyFail = await client.GetAsync("/api/internal/verify?touch=0");
        Assert.Equal(HttpStatusCode.Unauthorized, verifyFail.StatusCode);

        // Captcha + login
        var capResp = await client.GetAsync("/api/captcha");
        Assert.Equal(HttpStatusCode.OK, capResp.StatusCode);
        var svg = await capResp.Content.ReadAsStringAsync();
        Assert.Contains("<svg", svg);

        // Extract captcha cookie & test login failure with wrong captcha
        var badLogin = await client.PostAsJsonAsync("/api/login", new { login = "admin", password = "AdminPass123!", captcha = "0000" });
        Assert.Equal(HttpStatusCode.BadRequest, badLogin.StatusCode);
    }
}
