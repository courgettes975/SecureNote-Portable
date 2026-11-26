using System.Security.Cryptography;
using System.Text;
using SecureNote.Core.Security;

namespace SecureNote.Crypto;

/// <summary>HKDF-SHA256 (RFC 5869) helpers used for key separation by purpose.</summary>
public static class KeyDerivation
{
    public const string InfoHeaderMac = "SecureNote/v1/header-mac";
    public const string InfoContent = "SecureNote/v1/content";
    public const string InfoKekPrefix = "SecureNote/v1/kek/";

    public static SensitiveBytes Hkdf(ReadOnlySpan<byte> ikm, ReadOnlySpan<byte> salt, string info, int length = 32)
    {
        var output = new SensitiveBytes(length);
        HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, output.WritableSpan, salt, Encoding.UTF8.GetBytes(info));
        return output;
    }

    public static byte[] HmacSha256(ReadOnlySpan<byte> key, ReadOnlySpan<byte> data) => HMACSHA256.HashData(key, data);
}
