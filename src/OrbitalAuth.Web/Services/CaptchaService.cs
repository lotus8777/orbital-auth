using System.Security.Cryptography;
using System.Text;

namespace OrbitalAuth.Web.Services;

/// <summary>Stateless signed-cookie SVG captcha with single-use replay protection.</summary>
public sealed class CaptchaService(AuthSettings settings)
{
    public const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
    public const int TtlSec = 300;
    public const string CookieName = "orbital_cap";

    private static readonly string[] Colors = ["#D81B60", "#2563eb", "#dc2626", "#059669", "#7c3aed", "#334155"];

    private readonly object _gate = new();
    private readonly Dictionary<string, long> _used = new();

    private string Sign(string payload) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(settings.JwtSecret), Encoding.UTF8.GetBytes(payload)));

    /// <summary>Generates a 4-char code and the signed cookie value <c>exp.sig</c>.</summary>
    public (string Code, string CookieValue) Create()
    {
        var code = string.Concat(Enumerable.Range(0, 4).Select(_ => Alphabet[Tokens.Below(Alphabet.Length)]));
        var exp = (DateTimeOffset.UtcNow.ToUnixTimeSeconds() + TtlSec).ToString();
        return (code, $"{exp}.{Sign($"{code.ToLowerInvariant()}|{exp}")}");
    }

    public bool Verify(string? cookieValue, string? answer)
    {
        var raw = cookieValue ?? "";
        var dot = raw.IndexOf('.');
        if (dot <= 0) return false;
        var expStr = raw[..dot];
        var sig = raw[(dot + 1)..];
        if (!long.TryParse(expStr, out var exp)) return false;
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (exp < now) return false;

        var expected = Sign($"{(answer ?? "").Trim().ToLowerInvariant()}|{expStr}");
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(sig)))
            return false;

        lock (_gate)
        {
            if (_used.ContainsKey(sig)) return false;
            foreach (var key in _used.Where(kv => kv.Value < now).Select(kv => kv.Key).ToList()) _used.Remove(key);
            _used[sig] = exp;
            while (_used.Count > 8192) _used.Remove(_used.Keys.First());
        }
        return true;
    }

    public static string RenderSvg(string code)
    {
        string C() => Colors[Tokens.Below(Colors.Length)];
        var sb = new StringBuilder();
        sb.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"120\" height=\"44\" viewBox=\"0 0 120 44\">");
        sb.Append("<rect width=\"120\" height=\"44\" fill=\"#f4f6fa\"/>");
        for (var i = 0; i < 4; i++)
        {
            sb.Append(FormattableString.Invariant($"<line x1=\"{Tokens.Below(120)}\" y1=\"{Tokens.Below(44)}\" x2=\"{Tokens.Below(120)}\" y2=\"{Tokens.Below(44)}\" stroke=\"{C()}\" stroke-width=\"1\" opacity=\"0.45\"/>"));
        }
        for (var i = 0; i < code.Length; i++)
        {
            var x = 14 + i * 26;
            var y = 30 + Tokens.Below(7) - 3;
            var rot = Tokens.Below(41) - 20;
            sb.Append(FormattableString.Invariant($"<text x=\"{x}\" y=\"{y}\" font-family=\"monospace\" font-size=\"24\" font-weight=\"bold\" fill=\"{C()}\" transform=\"rotate({rot} {x} {y})\">{code[i]}</text>"));
        }
        for (var i = 0; i < 24; i++)
        {
            sb.Append(FormattableString.Invariant($"<circle cx=\"{Tokens.Below(120)}\" cy=\"{Tokens.Below(44)}\" r=\"1\" fill=\"{C()}\" opacity=\"0.5\"/>"));
        }
        sb.Append("</svg>");
        return sb.ToString();
    }
}
