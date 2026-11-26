using System.Security.Cryptography;
using System.Text;
using SecureNote.Core.Security;

namespace SecureNote.Crypto;

/// <summary>
/// High-entropy recovery code: 160 random bits shown as 32 Crockford base32 characters in 8 groups of 4
/// (e.g. <c>7K3M-…</c>). Never stored by the application: shown once, confirmed by the user.
/// </summary>
public static class RecoveryCode
{
    public const int EntropyBytes = 20;
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ"; // Crockford: no I, L, O, U

    /// <summary>Generates a new code. The returned string is immutable (.NET limitation): show it, then drop the reference.</summary>
    public static string Generate()
    {
        var raw = RandomNumberGenerator.GetBytes(EntropyBytes);
        try
        {
            return Format(raw);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(raw);
        }
    }

    internal static string Format(ReadOnlySpan<byte> raw)
    {
        var sb = new StringBuilder(40);
        int buffer = 0, bits = 0, count = 0;
        foreach (var b in raw)
        {
            buffer = (buffer << 8) | b;
            bits += 8;
            while (bits >= 5)
            {
                bits -= 5;
                if (count > 0 && count % 4 == 0) sb.Append('-');
                sb.Append(Alphabet[(buffer >> bits) & 31]);
                count++;
            }
        }
        return sb.ToString();
    }

    /// <summary>
    /// Normalises user input (case, spaces, dashes, I/L→1, O→0) and returns the canonical bytes used as KDF input.
    /// Returns null if the code is malformed (wrong length or character) so the UI can say so before running Argon2id.
    /// </summary>
    public static SensitiveBytes? TryNormalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var chars = new List<char>(32);
        foreach (var c0 in input.ToUpperInvariant())
        {
            char c = c0 switch { 'I' or 'L' => '1', 'O' => '0', _ => c0 };
            if (c is '-' or ' ' or '\t') continue;
            if (Alphabet.IndexOf(c, StringComparison.Ordinal) < 0) return null;
            chars.Add(c);
        }
        if (chars.Count != 32) return null;
        var canonical = Encoding.ASCII.GetBytes(chars.ToArray());
        return SensitiveBytes.TakeOwnership(canonical);
    }
}
