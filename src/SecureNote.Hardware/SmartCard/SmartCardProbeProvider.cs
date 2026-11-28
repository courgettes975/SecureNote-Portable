using SecureNote.Core.Security;

namespace SecureNote.Hardware.SmartCard;

/// <summary>A PC/SC reader stack (winscard.dll on Windows). Abstracted so the probe can be tested without hardware.</summary>
public interface ISmartCardBus
{
    /// <summary>False when the OS has no smart-card stack at all.</summary>
    bool IsAvailable { get; }

    /// <summary>Names of the readers; empty when there is none. Throws <see cref="HardwareKeyException"/> if the service is stopped.</summary>
    IReadOnlyList<string> ListReaders();

    /// <summary>Opens the card in a reader in shared mode; null when the reader is empty.</summary>
    ISmartCardSession? Connect(string reader);
}

public interface ISmartCardSession : IDisposable
{
    /// <summary>Sends one command APDU and returns the full response (data plus the two status bytes).</summary>
    byte[] Transmit(byte[] commandApdu);
}

/// <summary>
/// Read-only probe of PIV and YubiKey OTP applets over PC/SC (phase 6). It only sends SELECT commands, which change
/// nothing on the key and never prompt for a PIN or a touch. It reports what the card ANSWERS; it does not offer an
/// unlock method: PIV and challenge-response unlocking stay disabled until they are proven on a real key.
/// </summary>
public sealed class SmartCardProbeProvider : IHardwareKeyProvider
{
    /// <summary>PIV application identifier (NIST SP 800-73), SELECT form without the version suffix.</summary>
    public static readonly byte[] PivAid = [0xA0, 0x00, 0x00, 0x03, 0x08, 0x00, 0x00, 0x10, 0x00];

    /// <summary>YubiKey OTP application identifier (Yubico documentation).</summary>
    public static readonly byte[] YubicoOtpAid = [0xA0, 0x00, 0x00, 0x05, 0x27, 0x20, 0x01];

    private readonly ISmartCardBus _bus;

    public SmartCardProbeProvider(ISmartCardBus bus)
    {
        _bus = bus ?? throw new ArgumentNullException(nameof(bus));
    }

    public string ProviderId => "pcsc-probe";
    public string DisplayName => "Cartes à puce PIV et YubiKey OTP (PC/SC, lecture seule)";
    public bool IsPlatformSupported => _bus.IsAvailable;

    /// <summary>Always false: this provider only diagnoses. Nothing here can wrap a vault key.</summary>
    public bool SupportsHmacSecretOperations => false;

    public Task<IReadOnlyList<HardwareKeyInfo>> DetectAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<string> readers;
        try
        {
            readers = _bus.ListReaders();
        }
        catch (HardwareKeyException ex)
        {
            return Task.FromResult<IReadOnlyList<HardwareKeyInfo>>(
            [
                new(ProviderId, "Microsoft", "Service Carte à puce indisponible", "PC/SC", HardwareKeyStatus.Incompatible,
                    [new(HardwareCapability.Piv, CapabilityState.Unknown, ex.Message)],
                    ["Sans le service « Carte à puce » de Windows, PIV et OTP ne peuvent pas être détectés."]),
            ]);
        }

        var result = new List<HardwareKeyInfo>();
        foreach (var reader in readers)
        {
            cancellationToken.ThrowIfCancellationRequested();
            result.Add(Probe(reader));
        }
        if (result.Count == 0)
        {
            result.Add(new HardwareKeyInfo(ProviderId, "—", "Aucun lecteur PC/SC", "PC/SC", HardwareKeyStatus.NotPresent, [],
                ["Les clés FIDO seules (sans interface carte à puce) n'apparaissent pas ici, ce qui est normal."]));
        }
        return Task.FromResult<IReadOnlyList<HardwareKeyInfo>>(result);
    }

    private HardwareKeyInfo Probe(string reader)
    {
        ISmartCardSession? session;
        try
        {
            session = _bus.Connect(reader);
        }
        catch (HardwareKeyException ex)
        {
            return new HardwareKeyInfo(ProviderId, "—", reader, "PC/SC", HardwareKeyStatus.Unknown,
                [new(HardwareCapability.Piv, CapabilityState.Unknown, ex.Message)],
                ["Lecteur occupé ou inaccessible : aucune conclusion n'est tirée."]);
        }
        if (session is null)
        {
            return new HardwareKeyInfo(ProviderId, "—", reader, "PC/SC", HardwareKeyStatus.NotPresent, [],
                ["Aucune carte dans ce lecteur."]);
        }

        using (session)
        {
            var piv = Select(session, PivAid);
            var otp = Select(session, YubicoOtpAid);
            return new HardwareKeyInfo(ProviderId, "—", reader, "PC/SC", HardwareKeyStatus.Ready,
            [
                new(HardwareCapability.Piv, piv,
                    piv == CapabilityState.Supported
                        ? "Applet PIV présent. Aucune opération n'est tentée : le déverrouillage PIV n'est pas encore proposé."
                        : piv == CapabilityState.NotSupported ? "Applet PIV absent sur cette carte." : "Réponse inattendue de la carte."),
                new(HardwareCapability.ChallengeResponse, otp == CapabilityState.Supported ? CapabilityState.Unknown : otp,
                    otp == CapabilityState.Supported
                        ? "Applet YubiKey OTP présent ; configuration d'un emplacement HMAC-SHA1 non vérifiée."
                        : otp == CapabilityState.NotSupported ? "Applet YubiKey OTP absent." : "Réponse inattendue de la carte."),
            ],
            ["Détection par commandes SELECT uniquement (lecture seule, aucun PIN, aucun toucher demandé)."]);
        }
    }

    /// <summary>SELECT by name: present when the card answers 90 00 (or 61 xx), absent on 6A 82 / 6A 86 / 6D 00.</summary>
    internal static CapabilityState Select(ISmartCardSession session, byte[] aid)
    {
        var apdu = new byte[5 + aid.Length];
        apdu[0] = 0x00; apdu[1] = 0xA4; apdu[2] = 0x04; apdu[3] = 0x00; apdu[4] = (byte)aid.Length;
        aid.CopyTo(apdu, 5);
        try
        {
            return InterpretStatus(session.Transmit(apdu));
        }
        catch (HardwareKeyException)
        {
            return CapabilityState.Unknown;
        }
    }

    internal static CapabilityState InterpretStatus(byte[] response)
    {
        if (response.Length < 2) return CapabilityState.Unknown;
        byte sw1 = response[^2], sw2 = response[^1];
        if (sw1 == 0x90 && sw2 == 0x00) return CapabilityState.Supported;
        if (sw1 == 0x61) return CapabilityState.Supported;                       // T=0: more data available
        if (sw1 == 0x6A && sw2 is 0x82 or 0x86) return CapabilityState.NotSupported; // file / application not found
        if (sw1 == 0x6D || sw1 == 0x6E) return CapabilityState.NotSupported;        // instruction / class not supported
        return CapabilityState.Unknown;
    }

    public Task<HardwareEnrollment> EnrollHmacSecretAsync(string rpId, string label, CancellationToken cancellationToken = default) =>
        throw new HardwareKeyIncompatibleException("La sonde PC/SC ne sert qu'au diagnostic : aucun enregistrement n'est possible par cette voie.");

    public Task<SensitiveBytes> GetHmacSecretAsync(HmacSecretRequest request, CancellationToken cancellationToken = default) =>
        throw new HardwareKeyIncompatibleException("La sonde PC/SC ne sert qu'au diagnostic : aucun secret ne peut en être tiré.");
}
