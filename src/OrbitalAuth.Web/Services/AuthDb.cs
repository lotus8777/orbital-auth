using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace OrbitalAuth.Web.Services;

/// <summary>
/// SQLite WAL store for users, sessions, invites, OAuth2 clients, and audit logs.
/// Schema and semantics are identical to the original Python <c>server/db.py</c>,
/// so an existing <c>data/auth.db</c> can be reused as-is.
/// </summary>
public sealed partial class AuthDb : IDisposable
{
    public const double SessionIdleTtlSec = 30 * 60.0;
    public const double SessionTouchIntervalSec = 30.0;
    public const int SessionCookieMaxAge = 12 * 3600;
    public const double OAuthCodeTtlSec = 300.0;
    public const double OAuthTokenTtlSec = 7 * 86400.0;

    [GeneratedRegex(@"^[a-zA-Z0-9][a-zA-Z0-9_-]{2,23}$")]
    private static partial Regex UsernameRe();

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex EmailRe();

    private readonly object _gate = new();
    private readonly SqliteConnection _conn;
    private SqliteTransaction? _tx;

    public string DbPath { get; }

    public AuthDb(AuthSettings settings)
        : this(settings.DataDir, settings.SiteTitle, settings.SiteSubtitle,
            settings.AdminUsername, settings.AdminEmail, settings.AdminPassword)
    {
    }

    public AuthDb(string dataDir, string siteTitle, string siteSubtitle,
        string adminUsername, string adminEmail, string adminPassword)
    {
        Directory.CreateDirectory(dataDir);
        DbPath = Path.Combine(dataDir, "auth.db");
        _conn = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = DbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString());
        _conn.Open();
        Exec("PRAGMA journal_mode=WAL;");
        Exec("PRAGMA synchronous=NORMAL;");
        Exec("PRAGMA busy_timeout=5000;");
        InitSchema(siteTitle, siteSubtitle, adminUsername, adminEmail, adminPassword);
    }

    public static double Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;

    public static bool IsValidEmail(string email) => EmailRe().IsMatch(email);

    // ------------------------------------------------------------------ helpers

    private sealed class Row(Dictionary<string, object?> values)
    {
        public bool Has(string key) => values.ContainsKey(key);

        public string S(string key) => values.TryGetValue(key, out var v) && v is not null ? Convert.ToString(v) ?? "" : "";

        public double D(string key) => values.TryGetValue(key, out var v) && v is not null
            ? v switch { double d => d, long l => l, string s when double.TryParse(s, out var p) => p, _ => 0.0 }
            : 0.0;

        public long L(string key) => values.TryGetValue(key, out var v) && v is not null
            ? v switch { long l => l, double d => (long)d, string s when long.TryParse(s, out var p) => p, _ => 0L }
            : 0L;
    }

    private SqliteCommand Cmd(string sql, object?[] args)
    {
        var cmd = _conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.Transaction = _tx;
        for (var i = 0; i < args.Length; i++)
        {
            cmd.Parameters.AddWithValue($"@p{i.ToString(CultureInfo.InvariantCulture)}", args[i] ?? DBNull.Value);
        }
        return cmd;
    }

    private int Exec(string sql, params object?[] args)
    {
        using var cmd = Cmd(sql, args);
        return cmd.ExecuteNonQuery();
    }

    private long LastInsertId()
    {
        using var cmd = Cmd("SELECT last_insert_rowid()", []);
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    private List<Row> All(string sql, params object?[] args)
    {
        using var cmd = Cmd(sql, args);
        using var reader = cmd.ExecuteReader();
        var rows = new List<Row>();
        while (reader.Read())
        {
            var dict = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < reader.FieldCount; i++)
            {
                dict[reader.GetName(i)] = reader.IsDBNull(i) ? null : reader.GetValue(i);
            }
            rows.Add(new Row(dict));
        }
        return rows;
    }

    private Row? One(string sql, params object?[] args)
    {
        var rows = All(sql, args);
        return rows.Count > 0 ? rows[0] : null;
    }

    /// <summary>Runs <paramref name="work"/> inside the global lock and a single transaction.</summary>
    private T InTx<T>(Func<T> work)
    {
        lock (_gate)
        {
            if (_tx is not null) return work();
            _tx = _conn.BeginTransaction();
            try
            {
                var result = work();
                _tx.Commit();
                return result;
            }
            catch
            {
                _tx.Rollback();
                throw;
            }
            finally
            {
                _tx.Dispose();
                _tx = null;
            }
        }
    }

    private void InTx(Action work) => InTx(() => { work(); return true; });

    private void Audit(string actor, string action, string detail = "", string ip = "")
    {
        if (detail.Length > 500) detail = detail[..500];
        Exec("INSERT INTO audit_logs (ts, actor, action, detail, ip) VALUES (@p0, @p1, @p2, @p3, @p4)",
            Now(), actor, action, detail, ip);
    }

    private static UserDto UserDtoFrom(Row row) => new(
        row.L("id"),
        row.S("username"),
        row.S("email"),
        string.IsNullOrEmpty(row.S("display_name")) ? row.S("username") : row.S("display_name"),
        row.S("role"),
        row.S("status"),
        row.Has("email_verified") && row.L("email_verified") != 0,
        row.D("created_at"),
        row.D("last_login_at"));

    private static InviteDto InviteDtoFrom(Row r) => new(
        r.S("code"), r.S("created_by"), r.L("max_uses"), r.L("uses"), r.D("expires_at"), r.S("note"), r.D("created_at"));

    private static OAuthClientDto ClientDtoFrom(Row r, bool includeSecret) => new(
        r.S("client_id"), includeSecret ? r.S("client_secret") : null, r.S("name"), r.S("redirect_uris"), r.D("created_at"));

    // ------------------------------------------------------------------ schema

    private void InitSchema(string siteTitle, string siteSubtitle, string adminUsername, string adminEmail, string adminPassword)
    {
        var now = Now();
        InTx(() =>
        {
            Exec("""
                CREATE TABLE IF NOT EXISTS settings (
                    key TEXT PRIMARY KEY,
                    value TEXT NOT NULL
                );
                CREATE TABLE IF NOT EXISTS users (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    username TEXT NOT NULL UNIQUE COLLATE NOCASE,
                    email TEXT NOT NULL UNIQUE COLLATE NOCASE,
                    display_name TEXT DEFAULT '',
                    password_hash TEXT NOT NULL,
                    role TEXT DEFAULT 'user',
                    status TEXT DEFAULT 'active',
                    email_verified INTEGER DEFAULT 0,
                    created_at REAL DEFAULT 0,
                    last_login_at REAL DEFAULT 0
                );
                CREATE TABLE IF NOT EXISTS sessions (
                    token_hash TEXT PRIMARY KEY,
                    user_id INTEGER NOT NULL,
                    created_at REAL DEFAULT 0,
                    last_activity_at REAL DEFAULT 0,
                    expires_at REAL DEFAULT 0,
                    user_agent TEXT DEFAULT '',
                    ip TEXT DEFAULT ''
                );
                CREATE INDEX IF NOT EXISTS idx_sessions_user ON sessions(user_id);
                CREATE TABLE IF NOT EXISTS invites (
                    code TEXT PRIMARY KEY,
                    created_by TEXT DEFAULT '',
                    max_uses INTEGER DEFAULT 1,
                    uses INTEGER DEFAULT 0,
                    expires_at REAL DEFAULT 0,
                    note TEXT DEFAULT '',
                    created_at REAL DEFAULT 0
                );
                CREATE TABLE IF NOT EXISTS oauth_clients (
                    client_id TEXT PRIMARY KEY,
                    client_secret TEXT NOT NULL,
                    name TEXT NOT NULL,
                    redirect_uris TEXT NOT NULL,
                    created_at REAL DEFAULT 0
                );
                CREATE TABLE IF NOT EXISTS oauth_codes (
                    code TEXT PRIMARY KEY,
                    client_id TEXT NOT NULL,
                    user_id INTEGER NOT NULL,
                    redirect_uri TEXT NOT NULL,
                    scope TEXT DEFAULT 'openid profile email',
                    expires_at REAL DEFAULT 0,
                    used INTEGER DEFAULT 0
                );
                CREATE TABLE IF NOT EXISTS oauth_tokens (
                    token_hash TEXT PRIMARY KEY,
                    user_id INTEGER NOT NULL,
                    client_id TEXT NOT NULL,
                    scope TEXT DEFAULT 'openid profile email',
                    expires_at REAL DEFAULT 0
                );
                CREATE TABLE IF NOT EXISTS audit_logs (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    ts REAL NOT NULL,
                    actor TEXT NOT NULL,
                    action TEXT NOT NULL,
                    detail TEXT DEFAULT '',
                    ip TEXT DEFAULT ''
                );
                CREATE TABLE IF NOT EXISTS email_codes (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    email TEXT NOT NULL COLLATE NOCASE,
                    purpose TEXT NOT NULL,
                    code_hash TEXT NOT NULL,
                    expires_at REAL NOT NULL,
                    used INTEGER DEFAULT 0,
                    created_at REAL NOT NULL
                );
                CREATE INDEX IF NOT EXISTS idx_email_codes_lookup
                    ON email_codes(email, purpose, created_at);
                """);

            var userCols = All("PRAGMA table_info(users)").Select(r => r.S("name")).ToHashSet();
            if (!userCols.Contains("email_verified"))
                Exec("ALTER TABLE users ADD COLUMN email_verified INTEGER DEFAULT 0");
            var sessCols = All("PRAGMA table_info(sessions)").Select(r => r.S("name")).ToHashSet();
            if (!sessCols.Contains("last_activity_at"))
                Exec("ALTER TABLE sessions ADD COLUMN last_activity_at REAL DEFAULT 0");
            Exec("UPDATE sessions SET last_activity_at = created_at WHERE last_activity_at <= 0");
            Exec("""
                UPDATE sessions
                SET expires_at = CASE
                    WHEN last_activity_at > 0 THEN last_activity_at + @p0
                    ELSE created_at + @p0
                END
                WHERE expires_at > @p1
                """, SessionIdleTtlSec, now + SessionIdleTtlSec);
            Exec("DELETE FROM sessions WHERE expires_at <= @p0", now);

            var defaults = new Dictionary<string, string>
            {
                ["site_title"] = siteTitle,
                ["site_subtitle"] = siteSubtitle,
                ["registration_mode"] = "invite",
                ["require_email_verify"] = "1",
            };
            foreach (var (k, v) in defaults)
                Exec("INSERT OR IGNORE INTO settings (key, value) VALUES (@p0, @p1)", k, v);

            if (One("SELECT id FROM users WHERE role = 'admin' LIMIT 1") is null)
            {
                Exec("""
                    INSERT OR IGNORE INTO users (username, email, display_name, password_hash, role, status, created_at)
                    VALUES (@p0, @p1, @p2, @p3, 'admin', 'active', @p4)
                    """, adminUsername, adminEmail.ToLowerInvariant(), adminUsername, PasswordHasher.Hash(adminPassword), now);
            }

            if (One("SELECT client_id FROM oauth_clients WHERE client_id = 'pulse'") is null)
            {
                Exec("""
                    INSERT INTO oauth_clients (client_id, client_secret, name, redirect_uris, created_at)
                    VALUES (@p0, @p1, @p2, @p3, @p4)
                    """, "pulse", Tokens.Hex(24), "VPS Pulse Telemetry", "https://pulse.1x2y.uk/", now);
            }
        });
    }

    // ------------------------------------------------------------------ settings

    public AuthConfig GetConfig(bool emailEnabled = false)
    {
        lock (_gate)
        {
            var cfg = All("SELECT key, value FROM settings").ToDictionary(r => r.S("key"), r => r.S("value"));
            return new AuthConfig(
                cfg.GetValueOrDefault("site_title", "1x2y ID"),
                cfg.GetValueOrDefault("site_subtitle", "Unified Identity & SSO Hub"),
                cfg.GetValueOrDefault("registration_mode", "invite"),
                string.Equals(cfg.GetValueOrDefault("require_email_verify", "1"), "1", StringComparison.Ordinal),
                emailEnabled);
        }
    }

    public AuthConfig UpdateSettings(string actor, SettingsUpdate payload, string ip = "", bool emailEnabled = false)
    {
        InTx(() =>
        {
            if (payload.RegistrationMode is "open" or "invite" or "closed")
            {
                Exec("INSERT OR REPLACE INTO settings (key, value) VALUES ('registration_mode', @p0)", payload.RegistrationMode);
                Audit(actor, "update_registration_mode", payload.RegistrationMode, ip);
            }
            if (payload.RequireEmailVerify is { } verify)
            {
                var flag = verify ? "1" : "0";
                Exec("INSERT OR REPLACE INTO settings (key, value) VALUES ('require_email_verify', @p0)", flag);
                Audit(actor, "update_email_verify", flag, ip);
            }
            if (!string.IsNullOrWhiteSpace(payload.SiteTitle))
                Exec("INSERT OR REPLACE INTO settings (key, value) VALUES ('site_title', @p0)", payload.SiteTitle.Trim());
            if (!string.IsNullOrWhiteSpace(payload.SiteSubtitle))
                Exec("INSERT OR REPLACE INTO settings (key, value) VALUES ('site_subtitle', @p0)", payload.SiteSubtitle.Trim());
        });
        return GetConfig(emailEnabled);
    }

    // ------------------------------------------------------------------ email codes

    public string IssueEmailCode(string email, string purpose, int ttlSec = 600, int cooldownSec = 60)
    {
        email = email.Trim().ToLowerInvariant();
        if (!IsValidEmail(email)) throw new AuthValidationException("请输入有效的邮箱地址");
        if (purpose is not ("register" or "reset")) throw new AuthValidationException("不支持的验证码类型");

        var now = Now();
        return InTx(() =>
        {
            if (string.Equals(purpose, "register", StringComparison.Ordinal))
            {
                if (string.Equals(GetConfig().RegistrationMode, "closed", StringComparison.Ordinal)) throw new AuthForbiddenException("当前已关闭新用户注册");
                if (One("SELECT id FROM users WHERE email = @p0", email) is not null)
                    throw new AuthValidationException("该邮箱已注册");
            }
            else
            {
                var user = One("SELECT id, status FROM users WHERE email = @p0", email)
                    ?? throw new AuthValidationException("该邮箱未注册任何账号");
                if (!string.Equals(user.S("status"), "active", StringComparison.Ordinal)) throw new AuthForbiddenException("账号已被禁用");
            }

            var recent = One("""
                SELECT created_at FROM email_codes
                WHERE email = @p0 AND purpose = @p1 AND created_at > @p2
                ORDER BY created_at DESC LIMIT 1
                """, email, purpose, now - cooldownSec);
            if (recent is not null)
            {
                var waitSec = Math.Max(1, (int)(cooldownSec - (now - recent.D("created_at"))));
                throw new AuthValidationException($"发送过于频繁，请 {waitSec.ToString(CultureInfo.InvariantCulture)} 秒后再试");
            }

            var code = Tokens.Below(1_000_000).ToString("D6");
            Exec("UPDATE email_codes SET used = 1 WHERE email = @p0 AND purpose = @p1 AND used = 0", email, purpose);
            Exec("""
                INSERT INTO email_codes (email, purpose, code_hash, expires_at, used, created_at)
                VALUES (@p0, @p1, @p2, @p3, 0, @p4)
                """, email, purpose, Tokens.Sha256Hex($"{email}:{purpose}:{code}"), now + ttlSec, now);
            return code;
        });
    }

    private void ConsumeEmailCodeLocked(string email, string purpose, string code, double now)
    {
        var cleaned = code.Trim();
        if (cleaned.Length != 6 || !cleaned.All(char.IsAsciiDigit))
            throw new AuthValidationException("请输入 6 位数字邮箱验证码");
        var row = One("""
            SELECT id, expires_at FROM email_codes
            WHERE email = @p0 AND purpose = @p1 AND code_hash = @p2 AND used = 0
            ORDER BY id DESC LIMIT 1
            """, email, purpose, Tokens.Sha256Hex($"{email}:{purpose}:{cleaned}"));
        if (row is null || row.D("expires_at") < now) throw new AuthValidationException("邮箱验证码无效或已过期");
        Exec("UPDATE email_codes SET used = 1 WHERE id = @p0", row.L("id"));
    }

    // ------------------------------------------------------------------ users

    public UserDto RegisterUser(string username, string email, string password, string displayName = "",
        string inviteCode = "", string ip = "", string emailCode = "", bool enforceEmailVerify = false)
    {
        username = username.Trim();
        email = email.Trim().ToLowerInvariant();
        displayName = string.IsNullOrWhiteSpace(displayName) ? username : displayName.Trim();
        inviteCode = inviteCode.Trim();

        if (!UsernameRe().IsMatch(username))
            throw new AuthValidationException("Username must be 3-24 chars (letters, numbers, _ or -)");
        if (!IsValidEmail(email)) throw new AuthValidationException("Invalid email address");
        if (password.Length < 6 || password.Length > 128)
            throw new AuthValidationException("Password must be 6-128 characters");

        var now = Now();
        return InTx(() =>
        {
            var cfg = GetConfig();
            var mode = cfg.RegistrationMode;
            if (string.Equals(mode, "closed", StringComparison.Ordinal)) throw new AuthForbiddenException("Registration is currently closed");

            if (string.Equals(mode, "invite", StringComparison.Ordinal))
            {
                if (inviteCode.Length == 0) throw new AuthForbiddenException("Invite code is required");
                var inv = One("SELECT * FROM invites WHERE code = @p0 COLLATE NOCASE", inviteCode)
                    ?? throw new AuthForbiddenException("Invalid invite code");
                if (inv.D("expires_at") > 0 && inv.D("expires_at") < now)
                    throw new AuthForbiddenException("Invite code has expired");
                if (inv.L("max_uses") > 0 && inv.L("uses") >= inv.L("max_uses"))
                    throw new AuthForbiddenException("Invite code has reached max uses");
            }

            if (One("SELECT id FROM users WHERE username = @p0 OR email = @p1", username, email) is not null)
                throw new AuthValidationException("Username or email already exists");

            var requireVerify = enforceEmailVerify && cfg.RequireEmailVerify;
            if (requireVerify) ConsumeEmailCodeLocked(email, "register", emailCode, now);

            if (string.Equals(mode, "invite", StringComparison.Ordinal))
                Exec("UPDATE invites SET uses = uses + 1 WHERE code = @p0 COLLATE NOCASE", inviteCode);

            Exec("""
                INSERT INTO users (username, email, display_name, password_hash, role, status, email_verified, created_at)
                VALUES (@p0, @p1, @p2, @p3, 'user', 'active', @p4, @p5)
                """, username, email, displayName, PasswordHasher.Hash(password), requireVerify ? 1 : 0, now);
            var uid = LastInsertId();
            Audit(username, "register", $"mode={mode} invite={(inviteCode.Length > 0 ? inviteCode : "-")}", ip);
            return UserDtoFrom(One("SELECT * FROM users WHERE id = @p0", uid)!);
        });
    }

    public UserDto ResetPasswordWithCode(string email, string code, string newPassword, string ip = "")
    {
        email = email.Trim().ToLowerInvariant();
        if (!IsValidEmail(email)) throw new AuthValidationException("请输入有效的邮箱地址");
        if (newPassword.Length < 6 || newPassword.Length > 128)
            throw new AuthValidationException("新密码长度需在 6 到 128 位之间");

        var now = Now();
        return InTx(() =>
        {
            var row = One("SELECT * FROM users WHERE email = @p0", email)
                ?? throw new AuthValidationException("该邮箱未注册任何账号");
            if (!string.Equals(row.S("status"), "active", StringComparison.Ordinal)) throw new AuthForbiddenException("账号已被禁用");

            ConsumeEmailCodeLocked(email, "reset", code, now);
            Exec("UPDATE users SET password_hash = @p0, email_verified = 1 WHERE id = @p1",
                PasswordHasher.Hash(newPassword), row.L("id"));
            Exec("DELETE FROM sessions WHERE user_id = @p0", row.L("id"));
            Audit(row.S("username"), "reset_password", "via=email_code", ip);
            return UserDtoFrom(One("SELECT * FROM users WHERE id = @p0", row.L("id"))!);
        });
    }

    /// <summary>Returns <c>(rawToken, user)</c> on success, <c>null</c> on bad credentials.</summary>
    public (string RawToken, UserDto User)? Authenticate(string login, string password, string userAgent = "", string ip = "")
    {
        login = login.Trim();
        if (login.Length == 0 || password.Length == 0) return null;
        var now = Now();
        lock (_gate)
        {
            var row = One("SELECT * FROM users WHERE username = @p0 OR email = @p1 LIMIT 1", login, login.ToLowerInvariant());
            if (row is null || !PasswordHasher.Verify(password, row.S("password_hash"))) return null;
            if (!string.Equals(row.S("status"), "active", StringComparison.Ordinal)) throw new AuthForbiddenException("Account is disabled");

            var rawToken = Tokens.UrlSafe(36);
            return InTx(() =>
            {
                Exec("""
                    INSERT INTO sessions (token_hash, user_id, created_at, last_activity_at, expires_at, user_agent, ip)
                    VALUES (@p0, @p1, @p2, @p3, @p4, @p5, @p6)
                    """, Tokens.Sha256Hex(rawToken), row.L("id"), now, now, now + SessionIdleTtlSec,
                    userAgent.Length > 240 ? userAgent[..240] : userAgent, ip);
                Exec("UPDATE users SET last_login_at = @p0 WHERE id = @p1", now, row.L("id"));
                Audit(row.S("username"), "login", "session issued", ip);
                var updated = One("SELECT * FROM users WHERE id = @p0", row.L("id"))!;
                return (rawToken, UserDtoFrom(updated));
            });
        }
    }

    public UserDto? VerifySession(string? rawToken, bool touch = true) =>
        string.IsNullOrEmpty(rawToken) ? null : VerifySessionHash(Tokens.Sha256Hex(rawToken), touch);

    public UserDto? VerifySessionHash(string? tokenHash, bool touch = true)
    {
        if (string.IsNullOrEmpty(tokenHash)) return null;
        var now = Now();
        lock (_gate)
        {
            var row = One("""
                SELECT s.expires_at AS sess_expires_at,
                       s.last_activity_at AS sess_last_activity_at,
                       u.*
                FROM sessions s
                JOIN users u ON u.id = s.user_id
                WHERE s.token_hash = @p0 AND u.status = 'active'
                LIMIT 1
                """, tokenHash);
            if (row is null) return null;
            if (row.D("sess_expires_at") <= now)
            {
                Exec("DELETE FROM sessions WHERE token_hash = @p0", tokenHash);
                return null;
            }
            if (touch && now - row.D("sess_last_activity_at") >= SessionTouchIntervalSec)
            {
                Exec("UPDATE sessions SET last_activity_at = @p0, expires_at = @p1 WHERE token_hash = @p2",
                    now, now + SessionIdleTtlSec, tokenHash);
            }
            return UserDtoFrom(row);
        }
    }

    public void RevokeSession(string? rawToken, string ip = "")
    {
        if (string.IsNullOrEmpty(rawToken)) return;
        lock (_gate)
        {
            Exec("DELETE FROM sessions WHERE token_hash = @p0", Tokens.Sha256Hex(rawToken));
        }
    }

    public UserDto UpdateProfile(long userId, string displayName, string email)
    {
        displayName = displayName.Trim();
        email = email.Trim().ToLowerInvariant();
        if (displayName.Length == 0 || displayName.Length > 40) throw new AuthValidationException("Invalid display name");
        if (!IsValidEmail(email)) throw new AuthValidationException("Invalid email");
        return InTx(() =>
        {
            if (One("SELECT id FROM users WHERE email = @p0 AND id != @p1", email, userId) is not null)
                throw new AuthValidationException("Email already in use");
            Exec("UPDATE users SET display_name = @p0, email = @p1 WHERE id = @p2", displayName, email, userId);
            return UserDtoFrom(One("SELECT * FROM users WHERE id = @p0", userId)!);
        });
    }

    public void ChangePassword(long userId, string oldPw, string newPw)
    {
        if (newPw.Length < 6 || newPw.Length > 128)
            throw new AuthValidationException("New password must be 6-128 characters");
        InTx(() =>
        {
            var row = One("SELECT * FROM users WHERE id = @p0", userId);
            if (row is null || !PasswordHasher.Verify(oldPw, row.S("password_hash")))
                throw new AuthForbiddenException("Current password is incorrect");
            Exec("UPDATE users SET password_hash = @p0 WHERE id = @p1", PasswordHasher.Hash(newPw), userId);
            Audit(row.S("username"), "change_password");
        });
    }

    // ------------------------------------------------------------------ invites

    public InviteDto CreateInvite(string actor, int maxUses = 1, int expiresHours = 168, string note = "", string ip = "")
    {
        var code = Tokens.Hex(4).ToUpperInvariant();
        var now = Now();
        var exp = expiresHours > 0 ? now + expiresHours * 3600.0 : 0.0;
        note = note.Trim();
        if (note.Length > 120) note = note[..120];
        return InTx(() =>
        {
            Exec("""
                INSERT INTO invites (code, created_by, max_uses, uses, expires_at, note, created_at)
                VALUES (@p0, @p1, @p2, 0, @p3, @p4, @p5)
                """, code, actor, Math.Max(0, maxUses), exp, note, now);
            Audit(actor, "create_invite", $"{code} max={maxUses.ToString(CultureInfo.InvariantCulture)}", ip);
            return InviteDtoFrom(One("SELECT * FROM invites WHERE code = @p0", code)!);
        });
    }

    public bool DeleteInvite(string actor, string code, string ip = "") => InTx(() =>
    {
        var n = Exec("DELETE FROM invites WHERE code = @p0", code.Trim());
        if (n > 0) Audit(actor, "delete_invite", code.Trim(), ip);
        return n > 0;
    });

    // ------------------------------------------------------------------ admin user ops

    public UserDto? UpdateUserAdmin(string actor, long userId, string role, string status, string ip = "")
    {
        if (role is not ("user" or "admin") || status is not ("active" or "disabled"))
            throw new AuthValidationException("Invalid role or status");
        return InTx(() =>
        {
            var row = One("SELECT * FROM users WHERE id = @p0", userId);
            if (row is null) return null;
            Exec("UPDATE users SET role = @p0, status = @p1 WHERE id = @p2", role, status, userId);
            if (string.Equals(status, "disabled", StringComparison.Ordinal)) Exec("DELETE FROM sessions WHERE user_id = @p0", userId);
            Audit(actor, "update_user", $"{row.S("username")} role={role} status={status}", ip);
            return UserDtoFrom(One("SELECT * FROM users WHERE id = @p0", userId)!);
        });
    }

    public bool DeleteUserAdmin(string actor, long userId, string ip = "") => InTx(() =>
    {
        var row = One("SELECT username, role FROM users WHERE id = @p0", userId);
        if (row is null || string.Equals(row.S("username"), actor, StringComparison.Ordinal)) return false;
        Exec("DELETE FROM sessions WHERE user_id = @p0", userId);
        Exec("DELETE FROM oauth_tokens WHERE user_id = @p0", userId);
        var n = Exec("DELETE FROM users WHERE id = @p0", userId);
        if (n > 0) Audit(actor, "delete_user", row.S("username"), ip);
        return n > 0;
    });

    // ------------------------------------------------------------------ OAuth2 / OIDC

    public OAuthClientDto CreateOAuthClient(string actor, string name, string redirectUris, string ip = "")
    {
        name = name.Trim();
        redirectUris = redirectUris.Trim();
        if (name.Length == 0 || redirectUris.Length == 0)
            throw new AuthValidationException("Client name and redirect URIs are required");
        var cid = $"app_{Tokens.Hex(4)}";
        var secret = Tokens.Hex(24);
        var now = Now();
        return InTx(() =>
        {
            Exec("""
                INSERT INTO oauth_clients (client_id, client_secret, name, redirect_uris, created_at)
                VALUES (@p0, @p1, @p2, @p3, @p4)
                """, cid, secret, name, redirectUris, now);
            Audit(actor, "create_oauth_client", $"{cid} ({name})", ip);
            return ClientDtoFrom(One("SELECT * FROM oauth_clients WHERE client_id = @p0", cid)!, includeSecret: true);
        });
    }

    public bool DeleteOAuthClient(string actor, string clientId, string ip = "") => InTx(() =>
    {
        var n = Exec("DELETE FROM oauth_clients WHERE client_id = @p0", clientId.Trim());
        if (n > 0) Audit(actor, "delete_oauth_client", clientId.Trim(), ip);
        return n > 0;
    });

    public OAuthClientDto? GetOAuthClient(string clientId)
    {
        lock (_gate)
        {
            var row = One("SELECT client_id, name, redirect_uris, created_at FROM oauth_clients WHERE client_id = @p0", clientId);
            return row is null ? null : ClientDtoFrom(row, includeSecret: false);
        }
    }

    public bool IsAllowedRedirect(string? url)
    {
        if (string.IsNullOrEmpty(url)) return false;
        if (url.StartsWith('/') && !url.StartsWith("//", StringComparison.Ordinal)) return true;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var parsed)) return false;
        if (!string.Equals(parsed.Scheme, "https", StringComparison.Ordinal) || string.IsNullOrEmpty(parsed.Authority)) return false;
        var host = parsed.Host.ToLowerInvariant();
        if (string.Equals(host, "1x2y.uk", StringComparison.Ordinal) || host.EndsWith(".1x2y.uk", StringComparison.Ordinal)) return true;
        lock (_gate)
        {
            foreach (var c in All("SELECT redirect_uris FROM oauth_clients"))
            {
                foreach (var raw in c.S("redirect_uris").Split(','))
                {
                    var allowed = raw.Trim();
                    if (allowed.Length > 0 && url.StartsWith(allowed, StringComparison.Ordinal)) return true;
                }
            }
        }
        return false;
    }

    public string CreateOAuthCode(string clientId, long userId, string redirectUri, string scope = "openid profile email")
    {
        lock (_gate)
        {
            var c = One("SELECT * FROM oauth_clients WHERE client_id = @p0", clientId)
                ?? throw new AuthValidationException("Unknown client_id");
            var allowed = c.S("redirect_uris").Split(',').Select(u => u.Trim()).Where(u => u.Length > 0);
            if (!allowed.Any(a => redirectUri.StartsWith(a, StringComparison.Ordinal)))
                throw new AuthValidationException("Invalid redirect_uri");
            var code = Tokens.UrlSafe(24);
            Exec("""
                INSERT INTO oauth_codes (code, client_id, user_id, redirect_uri, scope, expires_at, used)
                VALUES (@p0, @p1, @p2, @p3, @p4, @p5, 0)
                """, code, clientId, userId, redirectUri, scope, Now() + OAuthCodeTtlSec);
            return code;
        }
    }

    public OAuthTokenResult ExchangeOAuthCode(string code, string clientId, string clientSecret, string redirectUri,
        string issuer, string jwtSecret)
    {
        var now = Now();
        return InTx(() =>
        {
            var client = One("SELECT * FROM oauth_clients WHERE client_id = @p0", clientId);
            if (client is null || !string.Equals(client.S("client_secret"), clientSecret, StringComparison.Ordinal))
                throw new AuthForbiddenException("Invalid client credentials");
            var row = One("SELECT * FROM oauth_codes WHERE code = @p0", code);
            if (row is null || row.L("used") != 0 || row.D("expires_at") < now || !string.Equals(row.S("client_id"), clientId, StringComparison.Ordinal))
                throw new AuthForbiddenException("Invalid or expired authorization code");
            if (redirectUri.Length > 0 && !string.Equals(row.S("redirect_uri"), redirectUri, StringComparison.Ordinal))
                throw new AuthForbiddenException("redirect_uri mismatch");
            Exec("UPDATE oauth_codes SET used = 1 WHERE code = @p0", code);

            var user = One("SELECT * FROM users WHERE id = @p0", row.L("user_id"));
            if (user is null || !string.Equals(user.S("status"), "active", StringComparison.Ordinal)) throw new AuthForbiddenException("User inactive");

            var accessToken = Tokens.UrlSafe(32);
            Exec("""
                INSERT INTO oauth_tokens (token_hash, user_id, client_id, scope, expires_at)
                VALUES (@p0, @p1, @p2, @p3, @p4)
                """, Tokens.Sha256Hex(accessToken), user.L("id"), clientId, row.S("scope"), now + OAuthTokenTtlSec);

            var displayName = user.S("display_name");
            var idToken = Jwt.SignHs256(new Dictionary<string, object?>
            {
                ["iss"] = issuer,
                ["sub"] = user.L("id").ToString(),
                ["aud"] = clientId,
                ["exp"] = (long)(now + 3600),
                ["preferred_username"] = user.S("username"),
                ["name"] = string.IsNullOrEmpty(displayName) ? user.S("username") : displayName,
                ["email"] = user.S("email"),
                ["role"] = user.S("role"),
            }, jwtSecret);
            return new OAuthTokenResult(accessToken, "Bearer", (long)OAuthTokenTtlSec, idToken, row.S("scope"));
        });
    }

    public UserDto? VerifyOAuthToken(string? rawToken)
    {
        if (string.IsNullOrEmpty(rawToken)) return null;
        lock (_gate)
        {
            var row = One("""
                SELECT u.*
                FROM oauth_tokens t
                JOIN users u ON u.id = t.user_id
                WHERE t.token_hash = @p0 AND t.expires_at > @p1 AND u.status = 'active'
                LIMIT 1
                """, Tokens.Sha256Hex(rawToken), Now());
            return row is null ? null : UserDtoFrom(row);
        }
    }

    public AdminOverview GetAdminOverview(bool emailEnabled = false)
    {
        lock (_gate)
        {
            return new AdminOverview(
                GetConfig(emailEnabled),
                All("SELECT * FROM users ORDER BY id ASC").Select(UserDtoFrom).ToList(),
                All("SELECT * FROM invites ORDER BY created_at DESC").Select(InviteDtoFrom).ToList(),
                All("SELECT * FROM oauth_clients ORDER BY created_at ASC").Select(r => ClientDtoFrom(r, true)).ToList(),
                All("SELECT * FROM audit_logs ORDER BY id DESC LIMIT 40")
                    .Select(r => new AuditLogDto(r.L("id"), r.D("ts"), r.S("actor"), r.S("action"), r.S("detail"), r.S("ip")))
                    .ToList());
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _conn.Dispose();
        }
        GC.SuppressFinalize(this);
    }
}
