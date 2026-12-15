using System.Text.Json.Serialization;

namespace OrbitalAuth.Web.Services;

/// <summary>Maps to HTTP 400 (Python <c>ValueError</c>).</summary>
public sealed class AuthValidationException(string message) : Exception(message);

/// <summary>Maps to HTTP 403, or 401 on the token endpoint (Python <c>PermissionError</c>).</summary>
public sealed class AuthForbiddenException(string message) : Exception(message);

/// <summary>Maps to HTTP 502 (Python <c>RuntimeError</c> from the mailer).</summary>
public sealed class MailException(string message) : Exception(message);

public sealed record AuthConfig(
    string SiteTitle,
    string SiteSubtitle,
    string RegistrationMode,
    bool RequireEmailVerify,
    bool EmailEnabled);

public sealed record UserDto(
    long Id,
    string Username,
    string Email,
    string DisplayName,
    string Role,
    string Status,
    bool EmailVerified,
    double CreatedAt,
    double LastLoginAt)
{
    [JsonIgnore] public bool IsAdmin => string.Equals(Role, "admin", StringComparison.Ordinal);
}

public sealed record InviteDto(
    string Code,
    string CreatedBy,
    long MaxUses,
    long Uses,
    double ExpiresAt,
    string Note,
    double CreatedAt);

public sealed record OAuthClientDto(
    string ClientId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ClientSecret,
    string Name,
    string RedirectUris,
    double CreatedAt);

public sealed record AuditLogDto(long Id, double Ts, string Actor, string Action, string Detail, string Ip);

public sealed record AdminOverview(
    AuthConfig Config,
    IReadOnlyList<UserDto> Users,
    IReadOnlyList<InviteDto> Invites,
    IReadOnlyList<OAuthClientDto> Clients,
    IReadOnlyList<AuditLogDto> AuditLogs);

public sealed record SettingsUpdate(
    string? RegistrationMode,
    bool? RequireEmailVerify,
    string? SiteTitle,
    string? SiteSubtitle);

public sealed record OAuthTokenResult(
    string AccessToken,
    string TokenType,
    long ExpiresIn,
    string IdToken,
    string Scope);
