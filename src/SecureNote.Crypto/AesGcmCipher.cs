using System.Security.Cryptography;

namespace SecureNote.Crypto;

/// <summary>AES-256-GCM via <see cref="AesGcm"/> (Windows CNG, AES-NI). 96-bit random nonce, 128-bit tag.</summary>
public sealed class AesGcmCipher : IAeadCipher
{
    public string AlgorithmId => "AES-256-GCM";
    public int KeySize => 32;
    public int NonceSize => 12;
    public int TagSize => 16;

    public byte[] Seal(ReadOnlySpan<byte> key, ReadOnlySpan<byte> plaintext, ReadOnlySpan<byte> associatedData, out byte[] nonce)
    {
        RequireKey(key);
        nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var output = new byte[plaintext.Length + TagSize];
        using var gcm = new AesGcm(key, TagSize);
        gcm.Encrypt(nonce, plaintext, output.AsSpan(0, plaintext.Length), output.AsSpan(plaintext.Length), associatedData);
        return output;
    }

    public byte[] Open(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> ciphertextAndTag, ReadOnlySpan<byte> associatedData)
    {
        RequireKey(key);
        if (nonce.Length != NonceSize) throw new CryptographicException("Nonce de taille invalide.");
        if (ciphertextAndTag.Length < TagSize) throw new CryptographicException("Bloc chiffré tronqué.");
        int len = ciphertextAndTag.Length - TagSize;
        var plaintext = new byte[len];
        using var gcm = new AesGcm(key, TagSize);
        try
        {
            gcm.Decrypt(nonce, ciphertextAndTag[..len], ciphertextAndTag[len..], plaintext, associatedData);
        }
        catch
        {
            CryptographicOperations.ZeroMemory(plaintext);
            throw;
        }
        return plaintext;
    }

    private void RequireKey(ReadOnlySpan<byte> key)
    {
        if (key.Length != KeySize) throw new CryptographicException("Clé AES-256 invalide.");
    }
}
