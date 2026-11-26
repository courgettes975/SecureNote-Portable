using SecureNote.Core.Security;

namespace SecureNote.Hardware;

/// <summary>
/// One way of talking to hardware keys (Windows WebAuthn, PIV over PC/SC, YubiKey OTP, simulated…).
/// Implementations must report only what they actually detected.
/// </summary>
public interface IHardwareKeyProvider
{
    /// <summary>Stable id stored in key slots, e.g. "windows-webauthn", "simulated".</summary>
    string ProviderId { get; }

    string DisplayName { get; }

    /// <summary>True if the provider can run on this OS/runtime at all (does not mean a key is connected).</summary>
    bool IsPlatformSupported { get; }

    /// <summary>Whether <see cref="EnrollHmacSecretAsync"/> / <see cref="GetHmacSecretAsync"/> are implemented and usable now.</summary>
    bool SupportsHmacSecretOperations { get; }

    /// <summary>Detection / diagnostic. Must not prompt the user (no ceremony).</summary>
    Task<IReadOnlyList<HardwareKeyInfo>> DetectAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates a credential with the hmac-secret extension and immediately evaluates it once with a fresh
    /// random salt, proving the capability on THIS key before it is accepted as an unlock method.
    /// </summary>
    Task<HardwareEnrollment> EnrollHmacSecretAsync(string rpId, string label, CancellationToken cancellationToken = default);

    /// <summary>Evaluates hmac-secret for an enrolled credential (user presence / verification handled by the key + OS).</summary>
    Task<SensitiveBytes> GetHmacSecretAsync(HmacSecretRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Evaluates hmac-secret with whichever of the enrolled credentials the connected key owns (main key or
    /// backup key) and returns the index of the matching request. Providers that can do it in a single user
    /// prompt override this; the default tries each credential in turn.
    /// </summary>
    async Task<(int Index, SensitiveBytes Secret)> GetHmacSecretAnyAsync(IReadOnlyList<HmacSecretRequest> requests, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(requests);
        HardwareKeyException? last = null;
        for (int i = 0; i < requests.Count; i++)
        {
            try
            {
                return (i, await GetHmacSecretAsync(requests[i], cancellationToken).ConfigureAwait(false));
            }
            catch (HardwareKeyNotPresentException ex)
            {
                last = ex;
            }
        }
        throw last ?? new HardwareKeyNotPresentException();
    }
}

/// <summary>The user dismissed the operating system / key prompt.</summary>
public sealed class HardwareKeyCancelledException : HardwareKeyException
{
    public HardwareKeyCancelledException() : base("Opération annulée ou délai dépassé.") { }
    public HardwareKeyCancelledException(string message) : base(message) { }
    public HardwareKeyCancelledException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>Resolves the provider recorded in a key slot.</summary>
public sealed class HardwareKeyRegistry
{
    private readonly Dictionary<string, IHardwareKeyProvider> _providers;

    public HardwareKeyRegistry(IEnumerable<IHardwareKeyProvider> providers)
    {
        _providers = providers.ToDictionary(p => p.ProviderId, StringComparer.Ordinal);
    }

    public IReadOnlyCollection<IHardwareKeyProvider> Providers => _providers.Values;

    public IHardwareKeyProvider Get(string providerId) =>
        _providers.TryGetValue(providerId, out var p) ? p
        : throw new HardwareKeyIncompatibleException($"Fournisseur matériel « {providerId} » indisponible dans cette version ou sur ce système.");
}
