using System.Globalization;
using System.Security.Cryptography;

namespace OrbitalAuth.Web.Services;

/// <summary>
/// Runtime configuration. Reads the same environment variables / .env file as the
/// original Python implementation so existing deployments keep working unchanged.
/// </summary>
public sealed class AuthSettings
{
    public required string Host { get; init; }
    public required int Port { get; init; }
    public required string DataDir { get; init; }
    public required string CookieDomain { get; init; }
    public required string CookieName { get; init; }
    public required string Issuer { get; init; }
    public required string JwtSecret { get; init; }
    public required string AdminUsername { get; init; }
    public required string AdminEmail { get; init; }
    public required string AdminPassword { get; init; }
    public required string SiteTitle { get; init; }
    public required string SiteSubtitle { get; init; }
    public string ResendApiKey { get; init; } = "";
    public string MailFrom { get; init; } = "1x2y ID <noreply@1x2y.uk>";
    public bool GeneratedPasswordNotice { get; init; }

    public bool EmailEnabled => !string.IsNullOrEmpty(ResendApiKey);

    public static void LoadDotEnv(string path)
    {
        if (!File.Exists(path)) return;
        try
        {
            foreach (var rawLine in File.ReadAllLines(path))
            {
                var line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith('#') || !line.Contains('=')) continue;
                var idx = line.IndexOf('=');
                var key = line[..idx].Trim();
                var val = line[(idx + 1)..].Trim();
                if (val.Length >= 2 &&
                    ((val.StartsWith('"') && val.EndsWith('"')) || (val.StartsWith('\'') && val.EndsWith('\''))))
                {
                    val = val[1..^1];
                }
                if (key.Length > 0 && Environment.GetEnvironmentVariable(key) is null)
                {
                    Environment.SetEnvironmentVariable(key, val);
                }
            }
        }
        catch (IOException)
        {
            // ignore unreadable .env
        }
    }

    private static string Env(string key, string fallback)
    {
        var v = Environment.GetEnvironmentVariable(key)?.Trim();
        return string.IsNullOrEmpty(v) ? fallback : v;
    }

    public static AuthSettings Load(string baseDir)
    {
        LoadDotEnv(Path.Combine(baseDir, ".env"));

        var host = Env("HOST", "127.0.0.1");
        var port = int.TryParse(Environment.GetEnvironmentVariable("PORT"), out var p) ? p : 3090;

        var dataDir = Env("DATA_DIR", Path.Combine(baseDir, "data"));
        if (!Path.IsPathRooted(dataDir)) dataDir = Path.GetFullPath(Path.Combine(baseDir, dataDir));

        var adminPassword = Env("ADMIN_PASSWORD", "");
        var generated = false;
        if (adminPassword.Length == 0)
        {
            adminPassword = Tokens.UrlSafe(12);
            generated = true;
        }

        return new AuthSettings
        {
            Host = host,
            Port = port,
            DataDir = dataDir,
            CookieDomain = (Environment.GetEnvironmentVariable("COOKIE_DOMAIN") ?? "").Trim(),
            CookieName = Env("COOKIE_NAME", "orbital_sso"),
            Issuer = Env("ISSUER", $"http://{host}:{port.ToString(CultureInfo.InvariantCulture)}").TrimEnd('/'),
            JwtSecret = Env("JWT_SECRET", Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32))),
            AdminUsername = Env("ADMIN_USERNAME", "lotus8777"),
            AdminEmail = Env("ADMIN_EMAIL", "lotus8777@gmail.com"),
            AdminPassword = adminPassword,
            SiteTitle = Env("SITE_TITLE", "1x2y ID"),
            SiteSubtitle = Env("SITE_SUBTITLE", "Unified Identity & SSO Hub"),
            ResendApiKey = (Environment.GetEnvironmentVariable("RESEND_API_KEY") ?? "").Trim(),
            MailFrom = Env("MAIL_FROM", "1x2y ID <noreply@1x2y.uk>"),
            GeneratedPasswordNotice = generated,
        };
    }
}
