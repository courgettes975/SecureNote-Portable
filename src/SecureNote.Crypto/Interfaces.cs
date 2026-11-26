using SecureNote.Core.Security;

namespace SecureNote.Crypto;

/// <summary>Password-based key derivation (memory-hard). Replaceable (e.g. libsodium) through DI.</summary>
public interface IPasswordKdf
{
    /// <summary>Algorithm id written in the vault header, e.g. "argon2id".</summary>
    string AlgorithmId { get; }

    SensitiveBytes Derive(ReadOnlySpan<byte> secret, ReadOnlySpan<byte> salt, Argon2idParameters parameters, int outputLength = 32);
}

/// <summary>Authenticated encryption with associated data.</summary>
public interface IAeadCipher
{
    /// <summary>Algorithm id written in the vault header, e.g. "AES-256-GCM".</summary>
    string AlgorithmId { get; }
    int KeySize { get; }
    int NonceSize { get; }
    int TagSize { get; }

    /// <summary>Encrypts with a fresh random nonce. Returns ciphertext‖tag.</summary>
    byte[] Seal(ReadOnlySpan<byte> key, ReadOnlySpan<byte> plaintext, ReadOnlySpan<byte> associatedData, out byte[] nonce);

    /// <summary>Decrypts ciphertext‖tag. Throws <see cref="System.Security.Cryptography.AuthenticationTagMismatchException"/> on any tampering or wrong key.</summary>
    byte[] Open(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> ciphertextAndTag, ReadOnlySpan<byte> associatedData);
}
