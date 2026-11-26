using System.Security.Cryptography;
using SecureNote.Crypto;

namespace SecureNote.Tests;

public class CryptoTests
{
    [Fact]
    public void Argon2id_matches_RFC9106_test_vector()
    {
        // RFC 9106 §5.3: Argon2id, m=32 KiB, t=3, p=4, tag 32 bytes.
        var password = Enumerable.Repeat((byte)0x01, 32).ToArray();
        var salt = Enumerable.Repeat((byte)0x02, 16).ToArray();
        var secret = Enumerable.Repeat((byte)0x03, 8).ToArray();
        var ad = Enumerable.Repeat((byte)0x04, 12).ToArray();
        using var tag = Argon2idKdf.DeriveCore(password, salt, new Argon2idParameters(32, 3, 4), 32, secret, ad);
        Assert.Equal("0D640DF58D78766C08C037A34A8B53C9D01EF0452D75B65EB52520E96B01E659", Convert.ToHexString(tag.Span));
    }

    [Fact]
    public void Argon2id_refuses_out_of_range_parameters_by_default()
    {
        var kdf = new Argon2idKdf();
        Assert.Throws<InvalidDataException>(() => kdf.Derive("x"u8, new byte[16], new Argon2idParameters(8, 1, 1)));
        Assert.Throws<InvalidDataException>(() => kdf.Derive("x"u8, new byte[16], new Argon2idParameters(64 * 1024, 1000, 1)));
    }

    [Fact]
    public void Hkdf_matches_RFC5869_test_case_1()
    {
        var ikm = Enumerable.Repeat((byte)0x0b, 22).ToArray();
        var salt = Convert.FromHexString("000102030405060708090a0b0c");
        var info = Convert.FromHexString("f0f1f2f3f4f5f6f7f8f9");
        var okm = new byte[42];
        HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, okm, salt, info);
        Assert.Equal("3CB25F25FAACD57A90434F64D0362F2A2D2D0A90CF1A5A4C5DB02D56ECC4C5BF34007208D5B887185865", Convert.ToHexString(okm));
    }

    [Fact]
    public void AesGcm_roundtrip_and_tamper_detection()
    {
        var aead = new AesGcmCipher();
        var key = RandomNumberGenerator.GetBytes(32);
        var ct = aead.Seal(key, "bonjour"u8, "aad"u8, out var nonce);
        Assert.Equal("bonjour"u8.ToArray(), aead.Open(key, nonce, ct, "aad"u8));

        var tampered = (byte[])ct.Clone();
        tampered[0] ^= 1;
        Assert.ThrowsAny<CryptographicException>(() => aead.Open(key, nonce, tampered, "aad"u8));
        Assert.ThrowsAny<CryptographicException>(() => aead.Open(key, nonce, ct, "autre"u8));
        Assert.ThrowsAny<CryptographicException>(() => aead.Open(RandomNumberGenerator.GetBytes(32), nonce, ct, "aad"u8));
    }

    [Fact]
    public void AesGcm_never_reuses_a_nonce()
    {
        var aead = new AesGcmCipher();
        var key = RandomNumberGenerator.GetBytes(32);
        var seen = new HashSet<string>();
        for (int i = 0; i < 5000; i++)
        {
            aead.Seal(key, "x"u8, default, out var nonce);
            Assert.True(seen.Add(Convert.ToHexString(nonce)));
        }
    }

    [Fact]
    public void Recovery_code_has_160_bits_and_normalizes_user_typing()
    {
        var code = RecoveryCode.Generate();
        Assert.Matches("^([0-9A-HJKMNP-TV-Z]{4}-){7}[0-9A-HJKMNP-TV-Z]{4}$", code);
        Assert.NotEqual(code, RecoveryCode.Generate());

        using var a = RecoveryCode.TryNormalize(code)!;
        using var b = RecoveryCode.TryNormalize("  " + code.ToLowerInvariant().Replace("-", " ", StringComparison.Ordinal) + " ")!;
        Assert.Equal(a.Span.ToArray(), b.Span.ToArray());
        Assert.Null(RecoveryCode.TryNormalize("TROP-COURT"));
        Assert.Null(RecoveryCode.TryNormalize(code + "U"));
    }
}
