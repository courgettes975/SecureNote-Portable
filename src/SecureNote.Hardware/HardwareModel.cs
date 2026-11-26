namespace SecureNote.Hardware;

/// <summary>Functions a hardware key may offer. Each one is reported with a tri-state <see cref="CapabilityState"/>.</summary>
public enum HardwareCapability
{
    Fido2,
    /// <summary>CTAP2 hmac-secret extension: deterministic 32-byte secret usable to wrap the master key.</summary>
    HmacSecret,
    /// <summary>WebAuthn PRF extension (built on hmac-secret).</summary>
    Prf,
    Piv,
    UserCertificate,
    /// <summary>YubiKey OTP HMAC-SHA1 challenge-response (slot 1/2).</summary>
    ChallengeResponse,
    UserPresence,
    UserVerificationPin,
    UserVerificationBiometric,
}

/// <summary>
/// Never "assume": a capability is <see cref="Supported"/> only when actually detected,
/// <see cref="Unknown"/> when it cannot be checked without a user ceremony.
/// </summary>
public enum CapabilityState
{
    Unknown = 0,
    Supported = 1,
    NotSupported = 2,
}

public sealed record CapabilityReport(HardwareCapability Capability, CapabilityState State, string? Note = null);

public enum HardwareKeyStatus
{
    Ready,
    PinRequired,
    Locked,
    NotPresent,
    Incompatible,
    Unknown,
}

/// <summary>What the diagnostic screen shows for one detected key (or platform API).</summary>
public sealed record HardwareKeyInfo(
    string ProviderId,
    string Manufacturer,
    string Model,
    /// <summary>Non-sensitive identifier (e.g. AAGUID, USB VID:PID). Never a secret, never the credential id.</summary>
    string NonSensitiveId,
    HardwareKeyStatus Status,
    IReadOnlyList<CapabilityReport> Capabilities,
    IReadOnlyList<string> Limitations)
{
    public CapabilityState StateOf(HardwareCapability c) =>
        Capabilities.FirstOrDefault(x => x.Capability == c)?.State ?? CapabilityState.Unknown;

    /// <summary>The only properties that allow wrapping the master key with this key.</summary>
    public bool CanWrapVaultKey => StateOf(HardwareCapability.HmacSecret) == CapabilityState.Supported
                                || StateOf(HardwareCapability.Prf) == CapabilityState.Supported;
}

/// <summary>
/// Result of enrolling a key for the hmac-secret method. The credential id is PUBLIC (a selector);
/// only <see cref="Secret"/> (the hmac-secret output) is secret and must be wiped after wrapping.
/// </summary>
public sealed record HardwareEnrollment(string ProviderId, string RpId, byte[] CredentialId, byte[] Salt, string Description, Core.Security.SensitiveBytes Secret);

public sealed record HmacSecretRequest(string RpId, byte[] CredentialId, byte[] Salt);

public class HardwareKeyException : Exception
{
    public HardwareKeyException() { }
    public HardwareKeyException(string message) : base(message) { }
    public HardwareKeyException(string message, Exception inner) : base(message, inner) { }
}

public sealed class HardwareKeyNotPresentException : HardwareKeyException
{
    public HardwareKeyNotPresentException() : base("Aucune clé matérielle correspondante n'est connectée.") { }
    public HardwareKeyNotPresentException(string message) : base(message) { }
    public HardwareKeyNotPresentException(string message, Exception inner) : base(message, inner) { }
}

public sealed class HardwareKeyIncompatibleException : HardwareKeyException
{
    public HardwareKeyIncompatibleException() : base("Cette clé ne prend pas en charge la méthode demandée.") { }
    public HardwareKeyIncompatibleException(string message) : base(message) { }
    public HardwareKeyIncompatibleException(string message, Exception inner) : base(message, inner) { }
}
