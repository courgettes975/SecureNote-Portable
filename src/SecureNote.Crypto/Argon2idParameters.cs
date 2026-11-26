namespace SecureNote.Crypto;

/// <summary>Argon2id cost parameters (RFC 9106). Stored per key slot so they can evolve without breaking old vaults.</summary>
public sealed record Argon2idParameters(int MemoryKiB, int Iterations, int Parallelism)
{
    /// <summary>Default for the master password on a modern PC: 256 MiB, 3 passes, 4 lanes (≈ 0.5–1.5 s).</summary>
    public static Argon2idParameters Default { get; } = new(256 * 1024, 3, 4);

    /// <summary>Recovery codes already carry 160 bits of entropy: lighter cost is enough.</summary>
    public static Argon2idParameters Recovery { get; } = new(64 * 1024, 2, 2);

    /// <summary>For machines with little RAM (still above the RFC 9106 "second recommended" 64 MiB option).</summary>
    public static Argon2idParameters LowMemory { get; } = new(64 * 1024, 4, 4);

    /// <summary>
    /// Bounds enforced when reading a vault header: protects against a crafted header that would ask for
    /// absurd memory/time (denial of service) or weak values (downgrade).
    /// </summary>
    public void Validate(bool allowWeakForTests = false)
    {
        int minMem = allowWeakForTests ? 8 * Parallelism : 19 * 1024;
        if (Parallelism is < 1 or > 64) throw new InvalidDataException("Parallélisme Argon2id hors limites (1–64).");
        if (MemoryKiB < minMem || MemoryKiB > 4 * 1024 * 1024) throw new InvalidDataException("Mémoire Argon2id hors limites.");
        if (Iterations < 1 || Iterations > 64) throw new InvalidDataException("Itérations Argon2id hors limites (1–64).");
    }
}
