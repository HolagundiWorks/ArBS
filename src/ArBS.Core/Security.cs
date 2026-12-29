using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ArBS.Core;

/// <summary>Kept inside the company file, so it is encrypted with everything else.</summary>
public class SecuritySettings
{
    public string TotpSecret { get; set; } = "";
    /// <summary>Hashes of the one-time codes for a lost phone.</summary>
    public List<string> Recovery { get; set; } = [];
    public long LastStep { get; set; }
    public int LockMinutes { get; set; } = 10;
    public bool TwoStep => TotpSecret.Length > 0;
}

/// <summary>Password encryption of a file: PBKDF2-SHA256 for the key, AES-256-GCM for the data.</summary>
public sealed class Vault
{
    private const int Iterations = 600_000;
    private record Envelope(string Arbs, int Iterations, byte[] Salt, byte[] Nonce, byte[] Tag, byte[] Data);

    private readonly byte[] _salt;
    private readonly byte[] _key;

    private Vault(byte[] salt, byte[] key) => (_salt, _key) = (salt, key);

    private static byte[] Derive(string password, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(password.Normalize(), salt, iterations, HashAlgorithmName.SHA256, 32);

    public static Vault Create(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        return new Vault(salt, Derive(password, salt, Iterations));
    }

    public bool Matches(string password) => CryptographicOperations.FixedTimeEquals(Derive(password, _salt, Iterations), _key);

    public static bool IsEncrypted(string text) => text.StartsWith("{\"Arbs\":\"locked\"", StringComparison.Ordinal);

    public string Encrypt(string text)
    {
        var plain = Encoding.UTF8.GetBytes(text);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var data = new byte[plain.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(_key, tag.Length);
        aes.Encrypt(nonce, plain, data, tag);
        return JsonSerializer.Serialize(new Envelope("locked", Iterations, _salt, nonce, tag, data));
    }

    private static Envelope Read(string text)
    {
        Envelope? e;
        try { e = JsonSerializer.Deserialize<Envelope>(text); }
        catch (JsonException) { e = null; }
        if (e is not { Salt.Length: > 0, Nonce.Length: 12, Tag.Length: 16, Data: not null, Iterations: > 0 and <= 10_000_000 })
            throw new CryptographicException("The locked file is damaged.");
        return e;
    }

    public string Decrypt(string text)
    {
        var e = Read(text);
        var data = new byte[e.Data.Length];
        using var aes = new AesGcm(_key, e.Tag.Length);
        aes.Decrypt(e.Nonce, e.Data, e.Tag, data);
        return Encoding.UTF8.GetString(data);
    }

    /// <summary>Throws <see cref="CryptographicException"/> when the password is wrong or the file was altered.</summary>
    public static (Vault Vault, string Text) Open(string fileText, string password)
    {
        var e = Read(fileText);
        var vault = new Vault(e.Salt, Derive(password, e.Salt, e.Iterations));
        return (vault, vault.Decrypt(fileText));
    }
}

/// <summary>The six-digit codes of authenticator apps (RFC 6238: SHA-1, 30 seconds).</summary>
public static class Totp
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public static string NewSecret() => Base32(RandomNumberGenerator.GetBytes(20));

    public static string Base32(byte[] bytes)
    {
        var sb = new StringBuilder();
        int buffer = 0, bits = 0;
        foreach (var b in bytes)
        {
            buffer = (buffer << 8) | b;
            bits += 8;
            while (bits >= 5) { sb.Append(Alphabet[(buffer >> (bits - 5)) & 31]); bits -= 5; }
        }
        if (bits > 0) sb.Append(Alphabet[(buffer << (5 - bits)) & 31]);
        return sb.ToString();
    }

    private static byte[] FromBase32(string text)
    {
        var bytes = new List<byte>();
        int buffer = 0, bits = 0;
        foreach (var c in text)
        {
            var v = Alphabet.IndexOf(char.ToUpperInvariant(c));
            if (v < 0) continue;
            buffer = (buffer << 5) | v;
            bits += 5;
            if (bits >= 8) { bytes.Add((byte)(buffer >> (bits - 8))); bits -= 8; }
        }
        return [.. bytes];
    }

    public static string Code(string secret, long step)
    {
        Span<byte> counter = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, step);
        var hash = HMACSHA1.HashData(FromBase32(secret), counter);
        var at = hash[^1] & 15;
        var number = BinaryPrimitives.ReadInt32BigEndian(hash.AsSpan(at, 4)) & 0x7FFFFFFF;
        return (number % 1_000_000).ToString("000000");
    }

    public static long Step(DateTimeOffset time) => time.ToUnixTimeSeconds() / 30;

    /// <summary>The time step the code belongs to, allowing a phone clock 30 seconds out, or null.</summary>
    public static long? Match(string secret, string code, DateTimeOffset now)
    {
        code = code.Replace(" ", "");
        var step = Step(now);
        foreach (var s in new[] { step, step - 1, step + 1 })
            if (CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Code(secret, s)), Encoding.UTF8.GetBytes(code)))
                return s;
        return null;
    }

    public static string Link(string secret, string account) =>
        $"otpauth://totp/ArBS:{Uri.EscapeDataString(account)}?secret={secret}&issuer=ArBS";

    private static string Hash(string code) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code.Replace("-", "").Replace(" ", "").ToUpperInvariant())));

    /// <summary>Turns two-step on and returns the recovery codes, which are shown only once.</summary>
    public static List<string> Enable(SecuritySettings s, string secret, long usedStep)
    {
        var codes = Enumerable.Range(0, 8).Select(_ =>
        {
            var c = Base32(RandomNumberGenerator.GetBytes(10));
            return $"{c[..4]}-{c[4..8]}-{c[8..12]}";
        }).ToList();
        s.TotpSecret = secret;
        s.LastStep = usedStep;
        s.Recovery = codes.Select(Hash).ToList();
        return codes;
    }

    public static void Disable(SecuritySettings s) => (s.TotpSecret, s.Recovery, s.LastStep) = ("", [], 0);

    /// <summary>Accepts an app code not used before, or a recovery code, which is then spent. Save afterwards.</summary>
    public static bool Verify(SecuritySettings s, string code, DateTimeOffset now)
    {
        if (Match(s.TotpSecret, code, now) is { } step && step > s.LastStep)
        {
            s.LastStep = step;
            return true;
        }
        return s.Recovery.Remove(Hash(code));
    }
}
