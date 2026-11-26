using System.Security.Cryptography;
using Konscious.Security.Cryptography;
using SecureNote.Core.Security;

namespace SecureNote.Crypto;

/// <summary>
/// Argon2id (RFC 9106) through Konscious.Security.Cryptography (managed implementation).
/// Correctness is checked against the official RFC 9106 test vector in the test suite.
/// </summary>
public sealed class Argon2idKdf : IPasswordKdf
{
    public string AlgorithmId => "argon2id";

    /// <summary>When true, accepts tiny parameters (tests only).</summary>
    public bool AllowWeakParameters { get; init; }

    public SensitiveBytes Derive(ReadOnlySpan<byte> secret, ReadOnlySpan<byte> salt, Argon2idParameters parameters, int outputLength = 32)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        parameters.Validate(AllowWeakParameters);
        if (salt.Length < 16) throw new ArgumentException("Sel Argon2id trop court (16 octets minimum).", nameof(salt));

        return DeriveCore(secret, salt, parameters, outputLength, knownSecret: null, associatedData: null);
    }

    /// <summary>Full RFC 9106 interface (secret key K and associated data X) — used by the test vector.</summary>
    internal static SensitiveBytes DeriveCore(ReadOnlySpan<byte> password, ReadOnlySpan<byte> salt, Argon2idParameters p, int outputLength, byte[]? knownSecret, byte[]? associatedData)
    {
        // The library needs byte[]: use a pinned copy and wipe it afterwards.
        using var pwd = SensitiveBytes.CopyFrom(password);
        var argon = new Argon2id(pwd.DangerousGetArray())
        {
            Salt = salt.ToArray(),
            MemorySize = p.MemoryKiB,
            Iterations = p.Iterations,
            DegreeOfParallelism = p.Parallelism,
            KnownSecret = knownSecret,
            AssociatedData = associatedData,
        };
        try
        {
            var raw = argon.GetBytes(outputLength);
            return SensitiveBytes.TakeOwnership(raw);
        }
        finally
        {
            (argon as IDisposable)?.Dispose();
            CryptographicOperations.ZeroMemory(argon.Salt);
        }
    }
}
