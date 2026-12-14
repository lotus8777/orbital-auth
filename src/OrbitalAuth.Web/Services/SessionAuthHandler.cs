using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace OrbitalAuth.Web.Services;

/// <summary>
/// Authenticates Blazor page / circuit requests from the shared <c>orbital_sso</c> session cookie.
/// The JSON API endpoints keep doing their own explicit session checks (exactly like the Python
/// server), so this handler deliberately skips them and never extends the idle timeout.
/// </summary>
public sealed class SessionAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    AuthDb db,
    AuthSettings settings)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "OrbitalSession";
    public const string SessionHashClaim = "orbital:sid";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var path = Request.Path;
        if (path.StartsWithSegments("/api") || path.StartsWithSegments("/oauth") ||
            path.StartsWithSegments("/.well-known") || path.StartsWithSegments("/static") ||
            path.StartsWithSegments("/lib") || path.StartsWithSegments("/css") || path.StartsWithSegments("/js"))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var token = Request.Cookies[settings.CookieName];
        if (string.IsNullOrEmpty(token)) return Task.FromResult(AuthenticateResult.NoResult());

        var tokenHash = Tokens.Sha256Hex(token);
        var user = db.VerifySessionHash(tokenHash, touch: false);
        if (user is null) return Task.FromResult(AuthenticateResult.NoResult());

        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Name, user.Username),
            new Claim(ClaimTypes.Role, user.Role),
            new Claim(SessionHashClaim, tokenHash),
        ], SchemeName);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }
}
