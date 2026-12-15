using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Json;

namespace OrbitalAuth.Web.Services;

/// <summary>
/// Maps all JSON REST & OAuth2/OIDC endpoints with the exact paths, snake_case JSON
/// shapes, status codes, and cookie behavior of the original Python server.
/// </summary>
public static class ApiEndpoints
{
    public static readonly JsonSerializerOptions SnakeJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DictionaryKeyPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static void MapOrbitalAuthApi(this WebApplication app)
    {
        app.Use(async (ctx, next) =>
        {
            if (HttpMethods.IsOptions(ctx.Request.Method))
            {
                ctx.Response.StatusCode = StatusCodes.Status204NoContent;
                ctx.Response.Headers.AccessControlAllowOrigin = "*";
                ctx.Response.Headers.AccessControlAllowMethods = "GET, POST, PUT, DELETE, OPTIONS";
                ctx.Response.Headers.AccessControlAllowHeaders = "Authorization, Content-Type";
                return;
            }
            await next();
        });

        // ---------------- Public Config & Captcha ----------------

        app.MapGet("/api/config", (HttpContext ctx, AuthDb db, AuthSettings settings) =>
        {
            NoStore(ctx);
            return JsonOk(db.GetConfig(settings.EmailEnabled));
        });

        app.MapGet("/api/captcha", (HttpContext ctx, CaptchaService captcha, AuthSettings settings) =>
        {
            NoStore(ctx);
            var (code, capVal) = captcha.Create();
            SetCaptchaCookie(ctx, settings, capVal, CaptchaService.TtlSec);
            return Results.Content(CaptchaService.RenderSvg(code), "image/svg+xml; charset=utf-8");
        });

        // ---------------- Session / Me / Internal Verify ----------------

        app.MapGet("/api/me", (HttpContext ctx, AuthDb db, AuthSettings settings) =>
        {
            NoStore(ctx);
            var rawCookie = ReadCookieToken(ctx, settings);
            var user = db.VerifySession(rawCookie ?? ReadBearerToken(ctx));
            if (user is null && !string.IsNullOrEmpty(rawCookie))
            {
                SetSessionCookie(ctx, settings, "", 0);
            }
            return JsonOk(new { authenticated = user is not null, user });
        });

        app.MapGet("/api/internal/verify", (HttpContext ctx, AuthDb db, AuthSettings settings, string? touch) =>
        {
            NoStore(ctx);
            var shouldTouch = !string.Equals(touch, "0", StringComparison.Ordinal);
            var rawCookie = ReadCookieToken(ctx, settings);
            var user = db.VerifySession(rawCookie ?? ReadBearerToken(ctx), touch: shouldTouch);
            if (user is null)
            {
                if (!string.IsNullOrEmpty(rawCookie))
                {
                    SetSessionCookie(ctx, settings, "", 0);
                }
                return JsonStatus(StatusCodes.Status401Unauthorized, new { authenticated = false, user = (UserDto?)null });
            }
            return JsonOk(new { authenticated = true, user });
        });

        // ---------------- OIDC Discovery & OAuth2 ----------------

        app.MapGet("/.well-known/openid-configuration", (HttpContext ctx, AuthSettings settings) =>
        {
            NoStore(ctx);
            var iss = settings.Issuer;
            return JsonOk(new
            {
                issuer = iss,
                authorization_endpoint = $"{iss}/#/authorize",
                token_endpoint = $"{iss}/oauth/token",
                userinfo_endpoint = $"{iss}/oauth/userinfo",
                response_types_supported = new[] { "code" },
                subject_types_supported = new[] { "public" },
                id_token_signing_alg_values_supported = new[] { "HS256" },
                scopes_supported = new[] { "openid", "profile", "email" },
            });
        });

        app.MapGet("/api/oauth/client", (HttpContext ctx, AuthDb db, string? client_id) =>
        {
            NoStore(ctx);
            var cid = (client_id ?? "").Trim();
            var client = db.GetOAuthClient(cid);
            return client is null
                ? JsonError(StatusCodes.Status404NotFound, "Unknown OAuth client")
                : JsonOk(client);
        });

        app.MapGet("/oauth/userinfo", (HttpContext ctx, AuthDb db, AuthSettings settings) =>
        {
            NoStore(ctx);
            var user = db.VerifyOAuthToken(ReadBearerToken(ctx)) ?? CurrentUser(ctx, db, settings);
            if (user is null) return JsonError(StatusCodes.Status401Unauthorized, "Invalid token");
            return JsonOk(new
            {
                sub = user.Id.ToString(),
                preferred_username = user.Username,
                name = user.DisplayName,
                email = user.Email,
                role = user.Role,
            });
        });

        app.MapPost("/api/oauth/approve", async (HttpContext ctx, AuthDb db, AuthSettings settings) =>
        {
            NoStore(ctx);
            var user = CurrentUser(ctx, db, settings);
            if (user is null) return JsonError(StatusCodes.Status401Unauthorized, "Not authenticated");
            try
            {
                var body = await ReadJsonObjectAsync(ctx);
                var code = db.CreateOAuthCode(
                    Str(body, "client_id"),
                    user.Id,
                    Str(body, "redirect_uri"),
                    StrOr(body, "scope", "openid profile email"));
                return JsonOk(new { code });
            }
            catch (AuthValidationException ex) { return JsonError(StatusCodes.Status400BadRequest, ex.Message); }
            catch (JsonException) { return JsonError(StatusCodes.Status400BadRequest, "Invalid JSON body"); }
        });

        app.MapPost("/oauth/token", async (HttpContext ctx, AuthDb db, AuthSettings settings) =>
        {
            NoStore(ctx);
            try
            {
                string code, clientId, clientSecret, redirectUri;
                var ctype = ctx.Request.ContentType ?? "";
                if (ctype.Contains("application/json", StringComparison.OrdinalIgnoreCase))
                {
                    var body = await ReadJsonObjectAsync(ctx);
                    code = Str(body, "code");
                    clientId = Str(body, "client_id");
                    clientSecret = Str(body, "client_secret");
                    redirectUri = Str(body, "redirect_uri");
                }
                else
                {
                    var form = await ctx.Request.ReadFormAsync();
                    code = form["code"].ToString();
                    clientId = form["client_id"].ToString();
                    clientSecret = form["client_secret"].ToString();
                    redirectUri = form["redirect_uri"].ToString();
                }

                var tokRes = db.ExchangeOAuthCode(code, clientId, clientSecret, redirectUri, settings.Issuer, settings.JwtSecret);
                return JsonOk(tokRes);
            }
            catch (AuthForbiddenException ex) { return JsonError(StatusCodes.Status401Unauthorized, ex.Message); }
            catch (AuthValidationException ex) { return JsonError(StatusCodes.Status400BadRequest, ex.Message); }
            catch (Exception ex) when (ex is JsonException or InvalidDataException)
            {
                return JsonError(StatusCodes.Status400BadRequest, ex.Message);
            }
        });

        // ---------------- Auth Flows (Email Code, Register, Login, Logout, Reset) ----------------

        app.MapPost("/api/email/send-code", async (HttpContext ctx, AuthDb db, AuthSettings settings, Mailer mailer) =>
        {
            NoStore(ctx);
            if (!settings.EmailEnabled) return JsonError(StatusCodes.Status400BadRequest, "服务端未配置邮件发送服务");
            try
            {
                var body = await ReadJsonObjectAsync(ctx);
                var email = Str(body, "email").Trim().ToLowerInvariant();
                var purpose = StrOr(body, "purpose", "register").Trim();
                var code = db.IssueEmailCode(email, purpose);
                var cfg = db.GetConfig(emailEnabled: true);
                var (subject, html, text) = Mailer.BuildCodeEmail(cfg.SiteTitle, purpose, code);
                await mailer.SendAsync(email, subject, html, text, ctx.RequestAborted);
                return JsonOk(new { ok = true, expires_in = 600 });
            }
            catch (AuthForbiddenException ex) { return JsonError(StatusCodes.Status403Forbidden, ex.Message); }
            catch (AuthValidationException ex) { return JsonError(StatusCodes.Status400BadRequest, ex.Message); }
            catch (MailException ex) { return JsonError(StatusCodes.Status502BadGateway, ex.Message); }
            catch (JsonException) { return JsonError(StatusCodes.Status400BadRequest, "Invalid JSON body"); }
        });

        app.MapPost("/api/register", async (HttpContext ctx, AuthDb db, AuthSettings settings) =>
        {
            NoStore(ctx);
            var ip = ClientIp(ctx);
            try
            {
                var body = await ReadJsonObjectAsync(ctx);
                var password = Str(body, "password");
                var user = db.RegisterUser(
                    username: Str(body, "username"),
                    email: Str(body, "email"),
                    password: password,
                    displayName: Str(body, "display_name"),
                    inviteCode: Str(body, "invite_code"),
                    ip: ip,
                    emailCode: Str(body, "email_code"),
                    enforceEmailVerify: settings.EmailEnabled);

                var authRes = db.Authenticate(
                    user.Username,
                    password,
                    userAgent: ctx.Request.Headers.UserAgent.ToString(),
                    ip: ip);

                if (authRes is { } res)
                {
                    SetSessionCookie(ctx, settings, res.RawToken, AuthDb.SessionCookieMaxAge);
                    var ret = NormalizeReturnTo(Str(body, "return_to"));
                    var redirectUrl = db.IsAllowedRedirect(ret) ? ret : "";
                    return JsonOk(new { user = res.User, redirect_url = redirectUrl });
                }
                return JsonOk(new { user });
            }
            catch (AuthForbiddenException ex) { return JsonError(StatusCodes.Status403Forbidden, ex.Message); }
            catch (AuthValidationException ex) { return JsonError(StatusCodes.Status400BadRequest, ex.Message); }
            catch (JsonException) { return JsonError(StatusCodes.Status400BadRequest, "Invalid JSON body"); }
        });

        app.MapPost("/api/login", async (HttpContext ctx, AuthDb db, AuthSettings settings, CaptchaService captcha) =>
        {
            NoStore(ctx);
            var ip = ClientIp(ctx);
            JsonElement body;
            try
            {
                body = await ReadJsonObjectAsync(ctx);
            }
            catch (Exception ex) when (ex is JsonException or AuthValidationException)
            {
                return JsonError(StatusCodes.Status400BadRequest, ex.Message);
            }

            if (!captcha.Verify(ctx.Request.Cookies[CaptchaService.CookieName], Str(body, "captcha")))
            {
                return JsonError(StatusCodes.Status400BadRequest, "验证码不正确或已过期");
            }

            try
            {
                var res = db.Authenticate(
                    login: Str(body, "login"),
                    password: Str(body, "password"),
                    userAgent: ctx.Request.Headers.UserAgent.ToString(),
                    ip: ip);
                if (res is null)
                {
                    return JsonError(StatusCodes.Status401Unauthorized, "Invalid username/email or password");
                }
                var ret = NormalizeReturnTo(Str(body, "return_to"));
                var redirectUrl = db.IsAllowedRedirect(ret) ? ret : "";
                SetSessionCookie(ctx, settings, res.Value.RawToken, AuthDb.SessionCookieMaxAge);
                SetCaptchaCookie(ctx, settings, "", 0);
                return JsonOk(new { user = res.Value.User, redirect_url = redirectUrl });
            }
            catch (AuthForbiddenException ex) { return JsonError(StatusCodes.Status403Forbidden, ex.Message); }
            catch (AuthValidationException ex) { return JsonError(StatusCodes.Status400BadRequest, ex.Message); }
        });

        app.MapPost("/api/logout", (HttpContext ctx, AuthDb db, AuthSettings settings) =>
        {
            NoStore(ctx);
            db.RevokeSession(ReadCookieToken(ctx, settings), ip: ClientIp(ctx));
            SetSessionCookie(ctx, settings, "", 0);
            return JsonOk(new { ok = true });
        });

        app.MapPost("/api/password/reset", async (HttpContext ctx, AuthDb db) =>
        {
            NoStore(ctx);
            try
            {
                var body = await ReadJsonObjectAsync(ctx);
                var user = db.ResetPasswordWithCode(
                    email: Str(body, "email"),
                    code: Str(body, "code"),
                    newPassword: Str(body, "new_password"),
                    ip: ClientIp(ctx));
                return JsonOk(new { ok = true, username = user.Username });
            }
            catch (AuthForbiddenException ex) { return JsonError(StatusCodes.Status403Forbidden, ex.Message); }
            catch (AuthValidationException ex) { return JsonError(StatusCodes.Status400BadRequest, ex.Message); }
            catch (JsonException) { return JsonError(StatusCodes.Status400BadRequest, "Invalid JSON body"); }
        });

        // ---------------- Self-service Profile / Password ----------------

        app.MapPut("/api/me/profile", async (HttpContext ctx, AuthDb db, AuthSettings settings) =>
        {
            NoStore(ctx);
            var user = CurrentUser(ctx, db, settings);
            if (user is null) return JsonError(StatusCodes.Status401Unauthorized, "Not authenticated");
            try
            {
                var body = await ReadJsonObjectAsync(ctx);
                var upd = db.UpdateProfile(user.Id, Str(body, "display_name"), Str(body, "email"));
                return JsonOk(new { user = upd });
            }
            catch (AuthValidationException ex) { return JsonError(StatusCodes.Status400BadRequest, ex.Message); }
            catch (JsonException) { return JsonError(StatusCodes.Status400BadRequest, "Invalid JSON body"); }
        });

        app.MapPut("/api/me/password", async (HttpContext ctx, AuthDb db, AuthSettings settings) =>
        {
            NoStore(ctx);
            var user = CurrentUser(ctx, db, settings);
            if (user is null) return JsonError(StatusCodes.Status401Unauthorized, "Not authenticated");
            try
            {
                var body = await ReadJsonObjectAsync(ctx);
                db.ChangePassword(user.Id, Str(body, "old_password"), Str(body, "new_password"));
                return JsonOk(new { ok = true });
            }
            catch (AuthForbiddenException ex) { return JsonError(StatusCodes.Status403Forbidden, ex.Message); }
            catch (AuthValidationException ex) { return JsonError(StatusCodes.Status400BadRequest, ex.Message); }
            catch (JsonException) { return JsonError(StatusCodes.Status400BadRequest, "Invalid JSON body"); }
        });

        // ---------------- Admin Endpoints ----------------

        app.MapGet("/api/admin/overview", (HttpContext ctx, AuthDb db, AuthSettings settings) =>
        {
            NoStore(ctx);
            var (admin, err) = RequireAdmin(ctx, db, settings);
            if (admin is null) return err!;
            return JsonOk(db.GetAdminOverview(settings.EmailEnabled));
        });

        app.MapPut("/api/admin/settings", async (HttpContext ctx, AuthDb db, AuthSettings settings) =>
        {
            NoStore(ctx);
            var (admin, err) = RequireAdmin(ctx, db, settings);
            if (admin is null) return err!;
            try
            {
                var body = await ReadJsonObjectAsync(ctx);
                var upd = new SettingsUpdate(
                    body.TryGetProperty("registration_mode", out var rm) && rm.ValueKind == JsonValueKind.String ? rm.GetString() : null,
                    body.TryGetProperty("require_email_verify", out var ev) && (ev.ValueKind == JsonValueKind.True || ev.ValueKind == JsonValueKind.False) ? ev.GetBoolean() : null,
                    body.TryGetProperty("site_title", out var st) && st.ValueKind == JsonValueKind.String ? st.GetString() : null,
                    body.TryGetProperty("site_subtitle", out var ss) && ss.ValueKind == JsonValueKind.String ? ss.GetString() : null);
                var cfg = db.UpdateSettings(admin.Username, upd, ip: ClientIp(ctx), emailEnabled: settings.EmailEnabled);
                return JsonOk(cfg);
            }
            catch (AuthValidationException ex) { return JsonError(StatusCodes.Status400BadRequest, ex.Message); }
            catch (JsonException) { return JsonError(StatusCodes.Status400BadRequest, "Invalid JSON body"); }
        });

        app.MapPost("/api/admin/test-email", async (HttpContext ctx, AuthDb db, AuthSettings settings, Mailer mailer) =>
        {
            NoStore(ctx);
            var (admin, err) = RequireAdmin(ctx, db, settings);
            if (admin is null) return err!;
            if (!settings.EmailEnabled) return JsonError(StatusCodes.Status400BadRequest, "RESEND_API_KEY 未配置");
            try
            {
                var body = await ReadJsonObjectAsync(ctx);
                var toEmail = Str(body, "to_email").Trim();
                if (toEmail.Length == 0) toEmail = admin.Email;
                if (!toEmail.Contains('@')) throw new AuthValidationException("请输入有效的收件邮箱地址");
                var cfg = db.GetConfig(emailEnabled: true);
                var (subject, html, text) = Mailer.BuildTestEmail(cfg.SiteTitle, settings.Issuer, toEmail, admin.Username);
                var id = await mailer.SendAsync(toEmail, subject, html, text, ctx.RequestAborted);
                return JsonOk(new { ok = true, id, to = toEmail });
            }
            catch (AuthValidationException ex) { return JsonError(StatusCodes.Status400BadRequest, ex.Message); }
            catch (MailException ex) { return JsonError(StatusCodes.Status502BadGateway, ex.Message); }
            catch (JsonException) { return JsonError(StatusCodes.Status400BadRequest, "Invalid JSON body"); }
        });

        app.MapPost("/api/admin/invites", async (HttpContext ctx, AuthDb db, AuthSettings settings) =>
        {
            NoStore(ctx);
            var (admin, err) = RequireAdmin(ctx, db, settings);
            if (admin is null) return err!;
            try
            {
                var body = await ReadJsonObjectAsync(ctx);
                var inv = db.CreateInvite(
                    actor: admin.Username,
                    maxUses: IntOr(body, "max_uses", 1),
                    expiresHours: IntOr(body, "expires_hours", 168),
                    note: Str(body, "note"),
                    ip: ClientIp(ctx));
                return JsonOk(inv);
            }
            catch (AuthValidationException ex) { return JsonError(StatusCodes.Status400BadRequest, ex.Message); }
            catch (JsonException) { return JsonError(StatusCodes.Status400BadRequest, "Invalid JSON body"); }
        });

        app.MapDelete("/api/admin/invites", (HttpContext ctx, AuthDb db, AuthSettings settings, string? code) =>
        {
            NoStore(ctx);
            var (admin, err) = RequireAdmin(ctx, db, settings);
            if (admin is null) return err!;
            var ok = db.DeleteInvite(admin.Username, code ?? "", ip: ClientIp(ctx));
            return JsonStatus(ok ? StatusCodes.Status200OK : StatusCodes.Status404NotFound, new { ok });
        });

        app.MapPut("/api/admin/user", async (HttpContext ctx, AuthDb db, AuthSettings settings) =>
        {
            NoStore(ctx);
            var (admin, err) = RequireAdmin(ctx, db, settings);
            if (admin is null) return err!;
            try
            {
                var body = await ReadJsonObjectAsync(ctx);
                if (!body.TryGetProperty("id", out var idEl) || !idEl.TryGetInt64(out var uid))
                    return JsonError(StatusCodes.Status400BadRequest, "Invalid user id");
                var upd = db.UpdateUserAdmin(
                    actor: admin.Username,
                    userId: uid,
                    role: StrOr(body, "role", "user"),
                    status: StrOr(body, "status", "active"),
                    ip: ClientIp(ctx));
                return upd is null
                    ? JsonError(StatusCodes.Status404NotFound, "User not found")
                    : JsonOk(upd);
            }
            catch (AuthValidationException ex) { return JsonError(StatusCodes.Status400BadRequest, ex.Message); }
            catch (JsonException) { return JsonError(StatusCodes.Status400BadRequest, "Invalid JSON body"); }
        });

        app.MapDelete("/api/admin/user", (HttpContext ctx, AuthDb db, AuthSettings settings, string? id) =>
        {
            NoStore(ctx);
            var (admin, err) = RequireAdmin(ctx, db, settings);
            if (admin is null) return err!;
            var uid = long.TryParse(id, out var parsed) ? parsed : 0;
            var ok = db.DeleteUserAdmin(admin.Username, uid, ip: ClientIp(ctx));
            return JsonStatus(ok ? StatusCodes.Status200OK : StatusCodes.Status400BadRequest, new { ok });
        });

        app.MapPost("/api/admin/clients", async (HttpContext ctx, AuthDb db, AuthSettings settings) =>
        {
            NoStore(ctx);
            var (admin, err) = RequireAdmin(ctx, db, settings);
            if (admin is null) return err!;
            try
            {
                var body = await ReadJsonObjectAsync(ctx);
                var c = db.CreateOAuthClient(
                    actor: admin.Username,
                    name: Str(body, "name"),
                    redirectUris: Str(body, "redirect_uris"),
                    ip: ClientIp(ctx));
                return JsonOk(c);
            }
            catch (AuthValidationException ex) { return JsonError(StatusCodes.Status400BadRequest, ex.Message); }
            catch (JsonException) { return JsonError(StatusCodes.Status400BadRequest, "Invalid JSON body"); }
        });

        app.MapDelete("/api/admin/clients", (HttpContext ctx, AuthDb db, AuthSettings settings, string? client_id) =>
        {
            NoStore(ctx);
            var (admin, err) = RequireAdmin(ctx, db, settings);
            if (admin is null) return err!;
            var ok = db.DeleteOAuthClient(admin.Username, client_id ?? "", ip: ClientIp(ctx));
            return JsonStatus(ok ? StatusCodes.Status200OK : StatusCodes.Status404NotFound, new { ok });
        });
    }

    // ------------------------------------------------------------------ helpers

    public static string NormalizeReturnTo(string? raw)
    {
        var ret = (raw ?? "").Trim();
        if (string.Equals(ret, "https://3x4y.us.ci", StringComparison.Ordinal) || ret.StartsWith("https://3x4y.us.ci/", StringComparison.Ordinal))
        {
            var suffix = ret["https://3x4y.us.ci".Length..];
            return "https://sub.1x2y.uk" + (string.IsNullOrEmpty(suffix) ? "/" : suffix);
        }
        return ret;
    }

    public static void SetSessionCookie(HttpContext ctx, AuthSettings settings, string value, int maxAgeSeconds)
    {
        var opts = new CookieOptions
        {
            Path = "/",
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
            MaxAge = TimeSpan.FromSeconds(maxAgeSeconds),
        };
        if (!string.IsNullOrEmpty(settings.CookieDomain))
        {
            opts.Domain = settings.CookieDomain;
            opts.Secure = true;
        }
        ctx.Response.Cookies.Append(settings.CookieName, value, opts);
    }

    public static void SetCaptchaCookie(HttpContext ctx, AuthSettings settings, string value, int maxAgeSeconds)
    {
        var opts = new CookieOptions
        {
            Path = "/",
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
            MaxAge = TimeSpan.FromSeconds(maxAgeSeconds),
            Secure = settings.Issuer.StartsWith("https://", StringComparison.OrdinalIgnoreCase),
        };
        ctx.Response.Cookies.Append(CaptchaService.CookieName, value, opts);
    }

    public static string ClientIp(HttpContext ctx)
    {
        var xff = ctx.Request.Headers["X-Forwarded-For"].FirstOrDefault()?.Trim();
        if (!string.IsNullOrEmpty(xff)) return xff.Split(',')[0].Trim();
        var xri = ctx.Request.Headers["X-Real-IP"].FirstOrDefault()?.Trim();
        if (!string.IsNullOrEmpty(xri)) return xri;
        return ctx.Connection.RemoteIpAddress?.ToString() ?? "";
    }

    private static void NoStore(HttpContext ctx) => ctx.Response.Headers.CacheControl = "no-store";

    private static string? ReadCookieToken(HttpContext ctx, AuthSettings settings) =>
        ctx.Request.Cookies.TryGetValue(settings.CookieName, out var v) && !string.IsNullOrEmpty(v) ? v : null;

    private static string? ReadBearerToken(HttpContext ctx)
    {
        var auth = ctx.Request.Headers.Authorization.FirstOrDefault() ?? "";
        return auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? auth[7..].Trim() : null;
    }

    private static UserDto? CurrentUser(HttpContext ctx, AuthDb db, AuthSettings settings) =>
        db.VerifySession(ReadCookieToken(ctx, settings) ?? ReadBearerToken(ctx));

    private static (UserDto? Admin, IResult? Error) RequireAdmin(HttpContext ctx, AuthDb db, AuthSettings settings)
    {
        var user = CurrentUser(ctx, db, settings);
        if (user is null) return (null, JsonError(StatusCodes.Status401Unauthorized, "Not authenticated"));
        if (!user.IsAdmin) return (null, JsonError(StatusCodes.Status403Forbidden, "Admin role required"));
        return (user, null);
    }

    private static IResult JsonOk(object? data) => Results.Json(data, SnakeJson);

    private static IResult JsonStatus(int status, object? data) => Results.Json(data, SnakeJson, statusCode: status);

    private static IResult JsonError(int status, string message) =>
        Results.Json(new { error = message }, SnakeJson, statusCode: status);

    private static async Task<JsonElement> ReadJsonObjectAsync(HttpContext ctx)
    {
        if (ctx.Request.ContentLength > 131_072) throw new AuthValidationException("Invalid request body length");
        using var doc = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted);
        if (doc.RootElement.ValueKind != JsonValueKind.Object) throw new AuthValidationException("JSON body must be an object");
        return doc.RootElement.Clone();
    }

    private static string Str(JsonElement obj, string key) =>
        obj.TryGetProperty(key, out var v) && v.ValueKind != JsonValueKind.Null ? v.ToString() : "";

    private static string StrOr(JsonElement obj, string key, string fallback)
    {
        var s = Str(obj, key);
        return string.IsNullOrEmpty(s) ? fallback : s;
    }

    private static int IntOr(JsonElement obj, string key, int fallback) =>
        obj.TryGetProperty(key, out var v) && v.TryGetInt32(out var i) ? i : fallback;
}
