using System.Text.Json;
using System.Text.Json.Serialization;

namespace SecureNote.Vault.Format;

public static class KeySlotTypes
{
    public const string Password = "password";
    public const string Recovery = "recovery";
    public const string Fido2HmacSecret = "fido2-hmac-secret";
    public const string PasswordAndFido2 = "password+fido2-hmac-secret";
    /// <summary>Reserved — phase 6, only after real compatibility is established.</summary>
    public const string Piv = "piv";
    /// <summary>Reserved — phase 6, only after real compatibility is established.</summary>
    public const string YubiKeyChallengeResponse = "yubikey-chalresp";

    public static bool NeedsPassword(string type) => type is Password or PasswordAndFido2;
    public static bool NeedsHardware(string type) => type is Fido2HmacSecret or PasswordAndFido2;
}

public sealed class KdfInfo
{
    public string Alg { get; set; } = "argon2id";
    public byte[] Salt { get; set; } = [];
    public int MemoryKiB { get; set; }
    public int Iterations { get; set; }
    public int Parallelism { get; set; }
}

/// <summary>Public data identifying a hardware credential. Nothing here is secret (credential id = selector only).</summary>
public sealed class HardwareSlotInfo
{
    public string Provider { get; set; } = "";
    public string RpId { get; set; } = "";
    public byte[] CredentialId { get; set; } = [];
    /// <summary>hmac-secret salt (public input; the secret is computed inside the key).</summary>
    public byte[] Salt { get; set; } = [];
    public string? Description { get; set; }
}

public sealed class KeySlot
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Type { get; set; } = "";
    public string Label { get; set; } = "";
    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;
    public KdfInfo? Kdf { get; set; }
    public HardwareSlotInfo? Hardware { get; set; }
    public byte[] Nonce { get; set; } = [];
    /// <summary>AES-256-GCM(KEK, MK) = 32 bytes + 16-byte tag.</summary>
    public byte[] WrappedKey { get; set; } = [];
}

/// <summary>The only cleartext part of a vault. Authenticated by headerMac. Contains no title, name or path.</summary>
public sealed class VaultHeader
{
    public Guid VaultId { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }
    public long Generation { get; set; }
    public string Aead { get; set; } = "AES-256-GCM";
    public List<KeySlot> KeySlots { get; set; } = [];

    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
        WriteIndented = false,
    };

    public byte[] ToJsonBytes() => JsonSerializer.SerializeToUtf8Bytes(this, JsonOptions);

    public static VaultHeader FromJsonBytes(ReadOnlySpan<byte> json)
    {
        try
        {
            var header = JsonSerializer.Deserialize<VaultHeader>(json, JsonOptions) ?? throw new VaultFormatException("En-tête vide.");
            header.ValidateShape();
            return header;
        }
        catch (JsonException ex)
        {
            throw new VaultFormatException("En-tête du coffre illisible.", ex);
        }
    }

    /// <summary>Maximum number of key slots accepted in a header (a real vault has a handful).</summary>
    public const int MaxKeySlots = 32;

    /// <summary>Maximum sum of MemoryKiB × Iterations over all password slots (≈ 21 slots at the default cost).</summary>
    public const long MaxTotalKdfWork = 16L * 1024 * 1024;

    /// <summary>
    /// The header is unauthenticated until a slot has been unwrapped, so its shape is checked before any key
    /// derivation: no JSON nulls where the code dereferences, bounded slot count and bounded total Argon2id work.
    /// </summary>
    private void ValidateShape()
    {
        if (KeySlots is null) throw new VaultFormatException("En-tête invalide : slots absents.");
        if (KeySlots.Count > MaxKeySlots) throw new VaultFormatException("En-tête invalide : trop de slots de clé.");
        long work = 0;
        foreach (var s in KeySlots)
        {
            if (s is null || s.Type is null || s.Label is null || s.Nonce is null || s.WrappedKey is null)
                throw new VaultFormatException("En-tête invalide : slot incomplet.");
            if (s.Kdf is { } k)
            {
                if (k.Salt is null) throw new VaultFormatException("En-tête invalide : sel KDF absent.");
                work += (long)Math.Max(k.MemoryKiB, 0) * Math.Max(k.Iterations, 0);
                if (work > MaxTotalKdfWork) throw new VaultFormatException("En-tête invalide : coût de dérivation total excessif.");
            }
            if (s.Hardware is { } h && (h.Provider is null || h.RpId is null || h.CredentialId is null || h.Salt is null))
                throw new VaultFormatException("En-tête invalide : données matérielles incomplètes.");
        }
    }
}
