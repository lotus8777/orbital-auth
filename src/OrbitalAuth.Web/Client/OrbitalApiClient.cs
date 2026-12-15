using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.JSInterop;
using OrbitalAuth.Web.Services;

namespace OrbitalAuth.Web.Client;

public sealed record ApiResponse<T>(bool Ok, int Status, T? Data, string? Error);

/// <summary>
/// Browser-side HTTP client that calls <c>/api/*</c> endpoints via <c>fetch</c> so
/// HttpOnly session and captcha cookies are handled natively by the browser.
/// Keeps Blazor UI components decoupled from backend database/mailer services.
/// </summary>
public sealed class OrbitalApiClient(IJSRuntime js)
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DictionaryKeyPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private sealed record RawResponse(bool Ok, int Status, JsonElement? Data);

    public async Task<ApiResponse<T>> SendAsync<T>(string method, string url, object? payload = null)
    {
        var raw = await js.InvokeAsync<RawResponse>("orbitalAuth.requestJson", method, url, payload);
        string? err = null;
        T? data = default;
        if (raw.Data is { ValueKind: not JsonValueKind.Null and not JsonValueKind.Undefined } el)
        {
            if (!raw.Ok && el.ValueKind == JsonValueKind.Object && el.TryGetProperty("error", out var errEl))
            {
                err = errEl.GetString();
            }
            if (raw.Ok)
            {
                data = el.Deserialize<T>(JsonOpts);
            }
        }
        return new ApiResponse<T>(raw.Ok, raw.Status, data, err);
    }

    public Task<ApiResponse<AuthConfig>> GetConfigAsync() =>
        SendAsync<AuthConfig>("GET", "/api/config");

    public Task<ApiResponse<MeResponse>> GetMeAsync() =>
        SendAsync<MeResponse>("GET", "/api/me");

    public Task<ApiResponse<AuthActionResponse>> LoginAsync(string login, string password, string captcha, string returnTo) =>
        SendAsync<AuthActionResponse>("POST", "/api/login", new
        {
            login,
            password,
            captcha,
            return_to = returnTo,
        });

    public Task<ApiResponse<AuthActionResponse>> RegisterAsync(
        string username, string email, string displayName, string password,
        string inviteCode, string emailCode, string returnTo) =>
        SendAsync<AuthActionResponse>("POST", "/api/register", new
        {
            username,
            email,
            display_name = displayName,
            password,
            invite_code = inviteCode,
            email_code = emailCode,
            return_to = returnTo,
        });

    public Task<ApiResponse<OkResponse>> SendEmailCodeAsync(string email, string purpose) =>
        SendAsync<OkResponse>("POST", "/api/email/send-code", new { email, purpose });

    public Task<ApiResponse<ResetPasswordResponse>> ResetPasswordAsync(string email, string code, string newPassword) =>
        SendAsync<ResetPasswordResponse>("POST", "/api/password/reset", new
        {
            email,
            code,
            new_password = newPassword,
        });

    public Task<ApiResponse<OkResponse>> LogoutAsync() =>
        SendAsync<OkResponse>("POST", "/api/logout", new { });

    public Task<ApiResponse<OAuthClientDto>> GetOAuthClientAsync(string clientId) =>
        SendAsync<OAuthClientDto>("GET", $"/api/oauth/client?client_id={Uri.EscapeDataString(clientId)}");

    public Task<ApiResponse<ApproveOAuthResponse>> ApproveOAuthAsync(string clientId, string redirectUri, string scope) =>
        SendAsync<ApproveOAuthResponse>("POST", "/api/oauth/approve", new
        {
            client_id = clientId,
            redirect_uri = redirectUri,
            scope,
        });

    public Task<ApiResponse<MeResponse>> UpdateProfileAsync(string displayName, string email) =>
        SendAsync<MeResponse>("PUT", "/api/me/profile", new
        {
            display_name = displayName,
            email,
        });

    public Task<ApiResponse<OkResponse>> ChangePasswordAsync(string oldPassword, string newPassword) =>
        SendAsync<OkResponse>("PUT", "/api/me/password", new
        {
            old_password = oldPassword,
            new_password = newPassword,
        });

    public Task<ApiResponse<AdminOverview>> GetAdminOverviewAsync() =>
        SendAsync<AdminOverview>("GET", "/api/admin/overview");

    public Task<ApiResponse<AuthConfig>> UpdateSettingsAsync(
        string siteTitle, string siteSubtitle, string registrationMode, bool requireEmailVerify) =>
        SendAsync<AuthConfig>("PUT", "/api/admin/settings", new
        {
            site_title = siteTitle,
            site_subtitle = siteSubtitle,
            registration_mode = registrationMode,
            require_email_verify = requireEmailVerify,
        });

    public Task<ApiResponse<TestEmailResponse>> SendTestEmailAsync(string toEmail) =>
        SendAsync<TestEmailResponse>("POST", "/api/admin/test-email", new { to_email = toEmail });

    public Task<ApiResponse<UserDto>> UpdateUserAdminAsync(long id, string role, string status) =>
        SendAsync<UserDto>("PUT", "/api/admin/user", new { id, role, status });

    public Task<ApiResponse<OkResponse>> DeleteUserAdminAsync(long id) =>
        SendAsync<OkResponse>("DELETE", $"/api/admin/user?id={id.ToString(CultureInfo.InvariantCulture)}");

    public Task<ApiResponse<InviteDto>> CreateInviteAsync(string note, int maxUses, int expiresHours) =>
        SendAsync<InviteDto>("POST", "/api/admin/invites", new
        {
            note,
            max_uses = maxUses,
            expires_hours = expiresHours,
        });

    public Task<ApiResponse<OkResponse>> DeleteInviteAsync(string code) =>
        SendAsync<OkResponse>("DELETE", $"/api/admin/invites?code={Uri.EscapeDataString(code)}");

    public Task<ApiResponse<OAuthClientDto>> CreateOAuthClientAsync(string name, string redirectUris) =>
        SendAsync<OAuthClientDto>("POST", "/api/admin/clients", new
        {
            name,
            redirect_uris = redirectUris,
        });

    public Task<ApiResponse<OkResponse>> DeleteOAuthClientAsync(string clientId) =>
        SendAsync<OkResponse>("DELETE", $"/api/admin/clients?client_id={Uri.EscapeDataString(clientId)}");
}

public sealed record MeResponse(bool Authenticated, UserDto? User);
public sealed record AuthActionResponse(UserDto? User, string? RedirectUrl);
public sealed record OkResponse(bool Ok);
public sealed record ResetPasswordResponse(bool Ok, string? Username);
public sealed record ApproveOAuthResponse(string Code);
public sealed record TestEmailResponse(bool Ok, string? Id, string? To);
