using System.Security.Cryptography;
using SecureNote.Core.Security;

namespace SecureNote.Hardware.Simulated;

/// <summary>A virtual key: keeps a random internal secret like a real authenticator's CredRandom.</summary>
public sealed class SimulatedKey
{
    internal SimulatedKey(string model, bool hmacSecret)
    {
        Model = model;
        SupportsHmacSecret = hmacSecret;
    }

    public string Model { get; }
    public bool SupportsHmacSecret { get; }
    public bool IsConnected { get; set; } = true;
    internal Dictionary<string, byte[]> Credentials { get; } = new(StringComparer.Ordinal); // credId(b64) -> credRandom
}

/// <summary>
/// Test double reproducing hmac-secret semantics: output = HMAC-SHA256(credRandom, salt), deterministic per
/// (credential, salt), different for each key. Used by automated tests so they never need real hardware.
/// It is never registered in a Release build of the application.
/// </summary>
public sealed class SimulatedHardwareKeyProvider : IHardwareKeyProvider
{
    private readonly List<SimulatedKey> _keys = [];

    public string ProviderId => "simulated";
    public string DisplayName => "Clé simulée (tests)";
    public bool IsPlatformSupported => true;
    public bool SupportsHmacSecretOperations => true;

    /// <summary>When true, operations behave as if the user dismissed the security prompt.</summary>
    public bool SimulateUserCancel { get; set; }

    public SimulatedKey AddKey(string model = "SimKey FIDO2", bool supportsHmacSecret = true)
    {
        var k = new SimulatedKey(model, supportsHmacSecret);
        _keys.Add(k);
        return k;
    }

    /// <summary>Key that will be used by the next enrollment (simulates "the key currently plugged in").</summary>
    public SimulatedKey? Active => _keys.LastOrDefault(k => k.IsConnected);

    public Task<IReadOnlyList<HardwareKeyInfo>> DetectAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<HardwareKeyInfo> list = _keys.Where(k => k.IsConnected).Select(k => new HardwareKeyInfo(
            ProviderId, "Simulation", k.Model, $"SIM-{_keys.IndexOf(k):D2}",
            k.SupportsHmacSecret ? HardwareKeyStatus.Ready : HardwareKeyStatus.Incompatible,
            [
                new(HardwareCapability.Fido2, CapabilityState.Supported),
                new(HardwareCapability.HmacSecret, k.SupportsHmacSecret ? CapabilityState.Supported : CapabilityState.NotSupported),
                new(HardwareCapability.UserPresence, CapabilityState.Supported),
                new(HardwareCapability.Piv, CapabilityState.NotSupported),
                new(HardwareCapability.ChallengeResponse, CapabilityState.NotSupported),
            ],
            k.SupportsHmacSecret ? [] : ["hmac-secret absent : impossible d'envelopper la clé du coffre avec cette clé."])).ToList();
        return Task.FromResult(list);
    }

    public Task<HardwareEnrollment> EnrollHmacSecretAsync(string rpId, string label, CancellationToken cancellationToken = default)
    {
        if (SimulateUserCancel) throw new HardwareKeyCancelledException();
        var key = Active ?? throw new HardwareKeyNotPresentException();
        if (!key.SupportsHmacSecret) throw new HardwareKeyIncompatibleException("Cette clé ne prend pas en charge l'extension hmac-secret.");
        var credId = RandomNumberGenerator.GetBytes(32);
        key.Credentials[Convert.ToBase64String(credId)] = RandomNumberGenerator.GetBytes(32);
        var salt = RandomNumberGenerator.GetBytes(32);
        var secret = Evaluate(key, credId, salt);
        return Task.FromResult(new HardwareEnrollment(ProviderId, rpId, credId, salt, $"{key.Model} — {label}", secret));
    }

    public Task<SensitiveBytes> GetHmacSecretAsync(HmacSecretRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (SimulateUserCancel) throw new HardwareKeyCancelledException();
        var id = Convert.ToBase64String(request.CredentialId);
        var key = _keys.FirstOrDefault(k => k.IsConnected && k.Credentials.ContainsKey(id))
                  ?? throw new HardwareKeyNotPresentException();
        return Task.FromResult(Evaluate(key, request.CredentialId, request.Salt));
    }

    private static SensitiveBytes Evaluate(SimulatedKey key, byte[] credId, byte[] salt)
    {
        var credRandom = key.Credentials[Convert.ToBase64String(credId)];
        return SensitiveBytes.TakeOwnership(HMACSHA256.HashData(credRandom, salt));
    }
}
