using System.Security.Cryptography;
using System.Text;
using SecureNote.Core.Security;
using SecureNote.Crypto;
using SecureNote.Vault.Format;

namespace SecureNote.Vault.KeySlots;

/// <summary>
/// Wraps / unwraps the master key (MK) for one key slot:
/// KEK = HKDF-SHA256(ikm = argon2id(password|code) ‖ hardwareSecret, salt = vaultId, info = "SecureNote/v1/kek/&lt;type&gt;"),
/// wrappedKey = AES-256-GCM(KEK, MK, AAD = "SNV1-SLOT" ‖ vaultId ‖ slotId ‖ type).
/// </summary>
public sealed class KeySlotCrypto
{
    private static readonly byte[] s_slotPrefix = Encoding.ASCII.GetBytes("SNV1-SLOT");
    private readonly IPasswordKdf _kdf;
    private readonly IAeadCipher _aead;

    public KeySlotCrypto(IPasswordKdf kdf, IAeadCipher aead)
    {
        _kdf = kdf;
        _aead = aead;
    }

    /// <summary>Text secrets are NFC-normalised so that "é" typed in two different ways gives the same key.</summary>
    public static SensitiveBytes PasswordBytes(string password)
    {
        ArgumentNullException.ThrowIfNull(password);
        var normalized = password.Normalize(NormalizationForm.FormC);
        var bytes = Encoding.UTF8.GetBytes(normalized);
        return SensitiveBytes.TakeOwnership(bytes);
    }

    public KeySlot CreateSlot(Guid vaultId, SensitiveBytes masterKey, string type, string label,
        SensitiveBytes? textSecret, Argon2idParameters? kdfParameters, HardwareSlotInfo? hardware, SensitiveBytes? hardwareSecret)
    {
        ArgumentNullException.ThrowIfNull(masterKey);
        var slot = new KeySlot { Type = type, Label = label, Hardware = hardware };
        if (textSecret is not null)
        {
            var p = kdfParameters ?? throw new ArgumentNullException(nameof(kdfParameters));
            slot.Kdf = new KdfInfo
            {
                Alg = _kdf.AlgorithmId,
                Salt = RandomNumberGenerator.GetBytes(16),
                MemoryKiB = p.MemoryKiB,
                Iterations = p.Iterations,
                Parallelism = p.Parallelism,
            };
        }
        using var kek = DeriveKek(vaultId, slot, textSecret, hardwareSecret);
        slot.WrappedKey = _aead.Seal(kek.Span, masterKey.Span, SlotAad(vaultId, slot), out var nonce);
        slot.Nonce = nonce;
        return slot;
    }

    /// <summary>Returns the MK, or throws <see cref="VaultUnlockException"/> (generic message) on any failure.</summary>
    public SensitiveBytes Unwrap(Guid vaultId, KeySlot slot, SensitiveBytes? textSecret, SensitiveBytes? hardwareSecret)
    {
        ArgumentNullException.ThrowIfNull(slot);
        using var kek = DeriveKek(vaultId, slot, textSecret, hardwareSecret);
        try
        {
            var mk = _aead.Open(kek.Span, slot.Nonce, slot.WrappedKey, SlotAad(vaultId, slot));
            if (mk.Length != 32)
            {
                CryptographicOperations.ZeroMemory(mk);
                throw new VaultUnlockException();
            }
            return SensitiveBytes.TakeOwnership(mk);
        }
        catch (CryptographicException ex)
        {
            throw new VaultUnlockException("Déverrouillage impossible : identifiants incorrects.", ex);
        }
    }

    private SensitiveBytes DeriveKek(Guid vaultId, KeySlot slot, SensitiveBytes? textSecret, SensitiveBytes? hardwareSecret)
    {
        bool needsText = slot.Type is KeySlotTypes.Password or KeySlotTypes.Recovery or KeySlotTypes.PasswordAndFido2;
        bool needsHw = KeySlotTypes.NeedsHardware(slot.Type);
        if (needsText && textSecret is null) throw new VaultUnlockException("Mot de passe ou code requis pour cet emplacement.");
        if (needsHw && hardwareSecret is null) throw new VaultUnlockException("Clé matérielle requise pour cet emplacement.");
        if (!needsText && !needsHw) throw new VaultFormatException($"Type d'emplacement non pris en charge : {slot.Type}");

        SensitiveBytes? stretched = null;
        try
        {
            if (needsText)
            {
                var k = slot.Kdf ?? throw new VaultFormatException("Paramètres KDF manquants.");
                if (!string.Equals(k.Alg, _kdf.AlgorithmId, StringComparison.Ordinal))
                    throw new VaultFormatException($"Algorithme KDF non pris en charge : {k.Alg}");
                try
                {
                    stretched = _kdf.Derive(textSecret!.Span, k.Salt, new Argon2idParameters(k.MemoryKiB, k.Iterations, k.Parallelism));
                }
                catch (Exception ex) when (ex is InvalidDataException or ArgumentException)
                {
                    // Crafted header asking for absurd / weak cost: refuse instead of running it.
                    throw new VaultFormatException("Paramètres Argon2id de l'emplacement refusés.", ex);
                }
            }

            int len = (stretched?.Length ?? 0) + (needsHw ? hardwareSecret!.Length : 0);
            using var ikm = new SensitiveBytes(len);
            int o = 0;
            if (stretched is not null) { stretched.Span.CopyTo(ikm.WritableSpan); o = stretched.Length; }
            if (needsHw) hardwareSecret!.Span.CopyTo(ikm.WritableSpan[o..]);

            return KeyDerivation.Hkdf(ikm.Span, vaultId.ToByteArray(), KeyDerivation.InfoKekPrefix + slot.Type);
        }
        finally
        {
            stretched?.Dispose();
        }
    }

    private static byte[] SlotAad(Guid vaultId, KeySlot slot)
    {
        var type = Encoding.UTF8.GetBytes(slot.Type);
        var aad = new byte[s_slotPrefix.Length + 32 + type.Length];
        s_slotPrefix.CopyTo(aad, 0);
        vaultId.TryWriteBytes(aad.AsSpan(s_slotPrefix.Length));
        slot.Id.TryWriteBytes(aad.AsSpan(s_slotPrefix.Length + 16));
        type.CopyTo(aad, s_slotPrefix.Length + 32);
        return aad;
    }
}
