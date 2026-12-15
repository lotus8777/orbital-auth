using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OrbitalAuth.Web.Services;

/// <summary>Random token helpers equivalent to Python's <c>secrets</c> module.</summary>
public static class Tokens
{
    public static string UrlSafe(int nbytes) => Base64Url(RandomNumberGenerator.GetBytes(nbytes));

    public static string Hex(int nbytes) => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(nbytes));

    public static int Below(int exclusiveMax) => RandomNumberGenerator.GetInt32(exclusiveMax);

    public static string Base64Url(ReadOnlySpan<byte> data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static string Sha256Hex(string raw) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
}

/// <summary>scrypt (RFC 7914) implementation compatible with Python's <c>hashlib.scrypt</c>.</summary>
public static class Scrypt
{
    public static byte[] DeriveKey(byte[] password, byte[] salt, int n, int r, int p, int dkLen)
    {
        if (n < 2 || (n & (n - 1)) != 0) throw new ArgumentException("N must be a power of 2 greater than 1", nameof(n));
        var blockBytes = 128 * r;
        var words = 32 * r;
        var b = Rfc2898DeriveBytes.Pbkdf2(password, salt, 1, HashAlgorithmName.SHA256, p * blockBytes);
        var x = new uint[words];
        var y = new uint[words];
        var v = new uint[words * n];
        var tmp = new uint[16];

        for (var i = 0; i < p; i++)
        {
            var offset = i * blockBytes;
            for (var k = 0; k < words; k++)
                x[k] = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(offset + k * 4, 4));

            for (var j = 0; j < n; j++)
            {
                Array.Copy(x, 0, v, j * words, words);
                BlockMix(x, y, r, tmp);
            }
            for (var j = 0; j < n; j++)
            {
                var idx = (int)(x[(2 * r - 1) * 16] & (uint)(n - 1));
                var vOff = idx * words;
                for (var k = 0; k < words; k++) x[k] ^= v[vOff + k];
                BlockMix(x, y, r, tmp);
            }

            for (var k = 0; k < words; k++)
                BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(offset + k * 4, 4), x[k]);
        }

        return Rfc2898DeriveBytes.Pbkdf2(password, b, 1, HashAlgorithmName.SHA256, dkLen);
    }

    private static void BlockMix(uint[] b, uint[] y, int r, uint[] x)
    {
        Array.Copy(b, (2 * r - 1) * 16, x, 0, 16);
        for (var i = 0; i < 2 * r; i++)
        {
            for (var k = 0; k < 16; k++) x[k] ^= b[i * 16 + k];
            Salsa20_8(x);
            var dest = (i % 2 == 0 ? i / 2 : r + i / 2) * 16;
            Array.Copy(x, 0, y, dest, 16);
        }
        Array.Copy(y, b, 32 * r);
    }

    private static uint R(uint a, int c) => BitOperations.RotateLeft(a, c);

    private static void Salsa20_8(uint[] s)
    {
        uint x0 = s[0], x1 = s[1], x2 = s[2], x3 = s[3], x4 = s[4], x5 = s[5], x6 = s[6], x7 = s[7],
            x8 = s[8], x9 = s[9], x10 = s[10], x11 = s[11], x12 = s[12], x13 = s[13], x14 = s[14], x15 = s[15];
        for (var i = 0; i < 8; i += 2)
        {
            x4 ^= R(x0 + x12, 7); x8 ^= R(x4 + x0, 9); x12 ^= R(x8 + x4, 13); x0 ^= R(x12 + x8, 18);
            x9 ^= R(x5 + x1, 7); x13 ^= R(x9 + x5, 9); x1 ^= R(x13 + x9, 13); x5 ^= R(x1 + x13, 18);
            x14 ^= R(x10 + x6, 7); x2 ^= R(x14 + x10, 9); x6 ^= R(x2 + x14, 13); x10 ^= R(x6 + x2, 18);
            x3 ^= R(x15 + x11, 7); x7 ^= R(x3 + x15, 9); x11 ^= R(x7 + x3, 13); x15 ^= R(x11 + x7, 18);
            x1 ^= R(x0 + x3, 7); x2 ^= R(x1 + x0, 9); x3 ^= R(x2 + x1, 13); x0 ^= R(x3 + x2, 18);
            x6 ^= R(x5 + x4, 7); x7 ^= R(x6 + x5, 9); x4 ^= R(x7 + x6, 13); x5 ^= R(x4 + x7, 18);
            x11 ^= R(x10 + x9, 7); x8 ^= R(x11 + x10, 9); x9 ^= R(x8 + x11, 13); x10 ^= R(x9 + x8, 18);
            x12 ^= R(x15 + x14, 7); x13 ^= R(x12 + x15, 9); x14 ^= R(x13 + x12, 13); x15 ^= R(x14 + x13, 18);
        }
        s[0] += x0; s[1] += x1; s[2] += x2; s[3] += x3; s[4] += x4; s[5] += x5; s[6] += x6; s[7] += x7;
        s[8] += x8; s[9] += x9; s[10] += x10; s[11] += x11; s[12] += x12; s[13] += x13; s[14] += x14; s[15] += x15;
    }
}

/// <summary>Password hashing compatible with the hashes stored by the Python version.</summary>
public static class PasswordHasher
{
    public static string Hash(string password, byte[]? salt = null)
    {
        var saltBytes = salt ?? RandomNumberGenerator.GetBytes(16);
        var digest = Scrypt.DeriveKey(Encoding.UTF8.GetBytes(password), saltBytes, 16384, 8, 1, 32);
        return $"scrypt${Convert.ToHexStringLower(saltBytes)}${Convert.ToHexStringLower(digest)}";
    }

    public static bool Verify(string password, string? storedHash)
    {
        if (string.IsNullOrEmpty(storedHash)) return false;
        var pwd = Encoding.UTF8.GetBytes(password);
        var parts = storedHash.Split('$');

        if (parts.Length == 4 && string.Equals(parts[0], "pbkdf2_sha256", StringComparison.Ordinal))
        {
            if (!int.TryParse(parts[1], out var iterations) || iterations < 1000 || iterations > 2_000_000) return false;
            var actual = Rfc2898DeriveBytes.Pbkdf2(pwd, Encoding.UTF8.GetBytes(parts[2]), iterations, HashAlgorithmName.SHA256, 32);
            return CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(Convert.ToHexStringLower(actual)), Encoding.ASCII.GetBytes(parts[3]));
        }

        var three = storedHash.Split('$', 3);
        if (three.Length != 3) return false;
        byte[] saltBytes, expected;
        try
        {
            saltBytes = Convert.FromHexString(three[1]);
            expected = Convert.FromHexString(three[2]);
        }
        catch (FormatException)
        {
            return false;
        }
        if (expected.Length == 0) return false;

        byte[] computed = three[0] switch
        {
            "scrypt" => Scrypt.DeriveKey(pwd, saltBytes, 16384, 8, 1, expected.Length),
            "pbkdf2" => Rfc2898DeriveBytes.Pbkdf2(pwd, saltBytes, 120000, HashAlgorithmName.SHA256, expected.Length),
            _ => [],
        };
        return computed.Length > 0 && CryptographicOperations.FixedTimeEquals(computed, expected);
    }
}

/// <summary>Minimal HS256 JWT signer (id_token for OIDC clients).</summary>
public static class Jwt
{
    public static string SignHs256(IEnumerable<KeyValuePair<string, object?>> claims, string secret)
    {
        var header = Tokens.Base64Url(JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, string>
        {
            ["alg"] = "HS256",
            ["typ"] = "JWT",
        }));
        var payloadObj = new Dictionary<string, object?> { ["iat"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds() };
        foreach (var kv in claims) payloadObj[kv.Key] = kv.Value;
        var payload = Tokens.Base64Url(JsonSerializer.SerializeToUtf8Bytes(payloadObj));
        var signingInput = Encoding.ASCII.GetBytes($"{header}.{payload}");
        var sig = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), signingInput);
        return $"{header}.{payload}.{Tokens.Base64Url(sig)}";
    }
}
