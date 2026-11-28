using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using SecureNote.Core.Security;
using static SecureNote.Hardware.Windows.WebAuthnNative;

namespace SecureNote.Hardware.Windows;

/// <summary>
/// FIDO2 through the Windows WebAuthn API (webauthn.dll) — works without administrator rights for USB/NFC
/// security keys such as FEITIAN BioPass or YubiKey.
/// <para>
/// Method: a non-resident credential is created with the <c>hmac-secret</c> extension; at unlock Windows asks
/// the key for HMAC(credRandom, salt) (32 bytes), which is used as key material to unwrap the vault master key.
/// User verification (PIN or fingerprint) is always REQUIRED: CTAP2.1 keys return a different secret with and
/// without verification, so it must be constant. PIN and fingerprint are handled by Windows and the key only.
/// </para>
/// <para>
/// webauthn.dll cannot enumerate plugged keys nor read their capabilities without a user ceremony: a key's
/// hmac-secret support is established during <see cref="EnrollHmacSecretAsync"/>, never assumed.
/// </para>
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsWebAuthnProvider : IHardwareKeyProvider
{
    private const uint TimeoutMs = 120_000;

    /// <summary>AAGUIDs documented by the vendor. Indicative only: shown as "modèle probable".</summary>
    private static readonly Dictionary<Guid, string> s_knownAaguids = new()
    {
        [new Guid("cb69481e-8ff7-4039-93ec-0a2729a154a8")] = "YubiKey 5 (USB)",
        [new Guid("ee882879-721c-4913-9775-3dfcce97072a")] = "YubiKey 5 (USB)",
        [new Guid("fa2b99dc-9e39-4257-8f92-4a30d23c4118")] = "YubiKey 5 NFC",
        [new Guid("2fc0579f-8113-47ea-b116-bb5a8db9202a")] = "YubiKey 5 NFC",
        [new Guid("c5ef55ff-ad9a-4b9f-b580-adebafe026d0")] = "YubiKey 5Ci",
        [new Guid("d8522d9f-575b-4866-88a9-ba99fa02f35b")] = "YubiKey Bio",
        [new Guid("6d44ba9b-f6ec-2e49-b930-0c8fe920cb73")] = "Security Key NFC by Yubico",
    };

    /// <summary>Supplies the HWND of the application window that owns the Windows security prompt.</summary>
    public Func<nint>? WindowHandleProvider { get; set; }

    public string ProviderId => "windows-webauthn";
    public string DisplayName => "Clé de sécurité FIDO2 (Windows WebAuthn)";
    public bool IsPlatformSupported => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 18362);

    /// <summary>True only when this Windows actually exposes hmac-secret salt values (API version 4+).</summary>
    public bool SupportsHmacSecretOperations => IsPlatformSupported && TryGetApiVersion() >= ApiVersionWithHmacSecretValues;

    public Task<IReadOnlyList<HardwareKeyInfo>> DetectAsync(CancellationToken cancellationToken = default)
    {
        var version = TryGetApiVersion();
        if (version is null)
        {
            IReadOnlyList<HardwareKeyInfo> none =
            [
                new(ProviderId, "Microsoft", "API WebAuthn absente", "—", HardwareKeyStatus.Incompatible,
                    [new(HardwareCapability.Fido2, CapabilityState.NotSupported, "webauthn.dll introuvable (Windows antérieur à 1903 ?)")],
                    ["FIDO2 indisponible sans droits administrateur sur ce système."]),
            ];
            return Task.FromResult(none);
        }

        bool hmac = version.Value >= ApiVersionWithHmacSecretValues;
        var platformUv = TryIsPlatformAuthenticatorAvailable();
        var result = new List<HardwareKeyInfo>
        {
            new(ProviderId, "Microsoft", $"API Windows WebAuthn v{version.Value.ToString(CultureInfo.InvariantCulture)}",
                $"webauthn-api-{version.Value}", hmac ? HardwareKeyStatus.Ready : HardwareKeyStatus.Incompatible,
                [
                    new(HardwareCapability.Fido2, CapabilityState.Supported, "Accès FIDO2 sans droits administrateur via webauthn.dll."),
                    new(HardwareCapability.HmacSecret, hmac ? CapabilityState.Unknown : CapabilityState.NotSupported,
                        hmac ? "Pris en charge par ce Windows ; reste à prouver pour CHAQUE clé lors de son enregistrement."
                             : "Ce Windows (API < 4) ne transmet pas les valeurs hmac-secret : mettez Windows à jour."),
                    new(HardwareCapability.UserVerificationPin, CapabilityState.Unknown, "Propre à chaque clé ; demandé par Windows."),
                    new(HardwareCapability.UserVerificationBiometric, CapabilityState.Unknown, "Propre à chaque clé (ex. FEITIAN BioPass) ; l'empreinte reste dans la clé."),
                    new(HardwareCapability.UserPresence, CapabilityState.Supported),
                ],
                [
                    "webauthn.dll ne permet pas de lister les clés FIDO2 branchées sans demander une action à l'utilisateur.",
                    "Le modèle et les capacités d'une clé sont établis lors de son enregistrement (Sécurité › Méthodes de déverrouillage).",
                    platformUv == true
                        ? "Windows Hello est disponible sur ce PC mais n'est pas utilisé : il est lié à cet ordinateur, pas à la clé USB."
                        : "Pas d'authentificateur de plateforme Windows Hello détecté (sans incidence).",
                ]),
        };

        // Keys actually plugged in over USB (read from Plug-and-Play properties, without opening the device).
        var usbKeys = UsbSecurityKeyScanner.Scan();
        foreach (var key in usbKeys)
        {
            result.Add(new HardwareKeyInfo(ProviderId, key.Manufacturer, key.DeviceDescription.Length > 0 ? key.DeviceDescription : "Clé FIDO", key.Id,
                HardwareKeyStatus.Ready,
                [
                    new(HardwareCapability.Fido2, CapabilityState.Supported, "Interface FIDO (HID F1D0) présente."),
                    new(HardwareCapability.HmacSecret, CapabilityState.Unknown, "Constaté seulement à l'enregistrement de la clé."),
                    new(HardwareCapability.UserVerificationBiometric, CapabilityState.Unknown, "Non lisible sans interroger la clé."),
                    new(HardwareCapability.Piv, CapabilityState.Unknown, "Voir la section « Cartes à puce PIV » ci-dessous."),
                    new(HardwareCapability.ChallengeResponse, key.VendorId == "1050" ? CapabilityState.Unknown : CapabilityState.NotSupported,
                        key.VendorId == "1050" ? "Possible sur certaines YubiKey ; voir la section « Cartes à puce PIV » ci-dessous." : "Fonction propre aux YubiKey."),
                ],
                ["Détection par les propriétés USB : le modèle exact et le firmware ne sont pas lisibles sans droits administrateur."]));
        }
        if (usbKeys.Count == 0)
        {
            result.Add(new HardwareKeyInfo(ProviderId, "—", "Aucune clé de sécurité USB branchée", "—", HardwareKeyStatus.NotPresent, [],
                ["Les clés NFC et Bluetooth ne sont pas visibles par cette détection."]));
        }
        return Task.FromResult<IReadOnlyList<HardwareKeyInfo>>(result);
    }

    public Task<HardwareEnrollment> EnrollHmacSecretAsync(string rpId, string label, CancellationToken cancellationToken = default)
    {
        EnsureUsable();
        nint hwnd = WindowHandle();
        return Task.Run(() =>
        {
            // 1) Create the credential, asking for hmac-secret.
            var created = MakeCredential(hwnd, rpId, label);
            if (!created.HmacSecretCreated)
            {
                throw new HardwareKeyIncompatibleException(
                    $"Cette clé ({created.Describe()}) n'a pas activé l'extension hmac-secret : elle peut authentifier, mais pas protéger la clé d'un coffre. Elle n'a pas été ajoutée.");
            }
            // 2) Evaluate it once with a fresh salt: proves the secret is really obtainable through this Windows.
            var salt = RandomNumberGenerator.GetBytes(HmacSecretLength);
            var (_, secret) = GetAssertion(hwnd, rpId, [new HmacSecretRequest(rpId, created.CredentialId, salt)]);
            return new HardwareEnrollment(ProviderId, rpId, created.CredentialId, salt, created.Describe(), secret);
        }, cancellationToken);
    }

    public async Task<SensitiveBytes> GetHmacSecretAsync(HmacSecretRequest request, CancellationToken cancellationToken = default)
    {
        var (_, secret) = await GetHmacSecretAnyAsync([request], cancellationToken).ConfigureAwait(false);
        return secret;
    }

    /// <summary>One Windows prompt for all enrolled keys: the key that is plugged in answers for its own credential.</summary>
    public Task<(int Index, SensitiveBytes Secret)> GetHmacSecretAnyAsync(IReadOnlyList<HmacSecretRequest> requests, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(requests);
        if (requests.Count == 0) throw new HardwareKeyNotPresentException();
        EnsureUsable();
        nint hwnd = WindowHandle();
        var rpId = requests[0].RpId;
        if (requests.Any(r => !string.Equals(r.RpId, rpId, StringComparison.Ordinal) || r.Salt.Length != HmacSecretLength))
            throw new HardwareKeyIncompatibleException("Données d'emplacement matériel incohérentes.");
        return Task.Run(() => GetAssertion(hwnd, rpId, requests), cancellationToken);
    }

    private void EnsureUsable()
    {
        if (!SupportsHmacSecretOperations)
            throw new HardwareKeyIncompatibleException("Ce système ne permet pas l'usage de hmac-secret via Windows WebAuthn (API version 4 minimum).");
    }

    private nint WindowHandle()
    {
        nint h = WindowHandleProvider?.Invoke() ?? 0;
        if (h == 0) throw new HardwareKeyException("Fenêtre de l'application indisponible pour afficher l'invite de sécurité Windows.");
        return h;
    }

    private sealed record CreatedCredential(byte[] CredentialId, Guid? Aaguid, bool UserVerified, uint Transport, bool HmacSecretCreated)
    {
        public string Describe()
        {
            var transport = Transport switch { 1 => "USB", 2 => "NFC", 4 => "Bluetooth", 0x10 => "interne", 0x20 => "hybride", _ => "transport inconnu" };
            string model = Aaguid is { } a && a != Guid.Empty
                ? (s_knownAaguids.TryGetValue(a, out var name) ? $"modèle probable : {name}, AAGUID {a}" : $"AAGUID {a}")
                : "modèle non communiqué par la clé";
            return $"{model} ; {transport} ; vérification utilisateur {(UserVerified ? "effectuée" : "non effectuée")}";
        }
    }

    private static byte[] ClientDataJson(string type, string rpId)
    {
        var challenge = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return Encoding.UTF8.GetBytes($"{{\"type\":\"{type}\",\"challenge\":\"{challenge}\",\"origin\":\"https://{rpId}\",\"crossOrigin\":false}}");
    }

    private static unsafe CreatedCredential MakeCredential(nint hwnd, string rpId, string label)
    {
        var userId = RandomNumberGenerator.GetBytes(16);
        var clientDataJson = ClientDataJson("webauthn.create", rpId);
        int enableHmacSecret = 1;

        fixed (char* pRpId = rpId, pRpName = "SecureNote Portable", pUserName = label, pType = "public-key", pSha = "SHA-256", pHmacId = "hmac-secret")
        fixed (byte* pUserId = userId, pClientData = clientDataJson)
        {
            var rp = new RpEntity { dwVersion = 1, pwszId = pRpId, pwszName = pRpName };
            var user = new UserEntity { dwVersion = 1, cbId = (uint)userId.Length, pbId = pUserId, pwszName = pUserName, pwszDisplayName = pUserName };
            var cose = new CoseParameter { dwVersion = 1, pwszCredentialType = pType, lAlg = CoseEs256 };
            var coseList = new CoseParameters { cCredentialParameters = 1, pCredentialParameters = &cose };
            var clientData = new ClientData { dwVersion = 1, cbClientDataJSON = (uint)clientDataJson.Length, pbClientDataJSON = pClientData, pwszHashAlgId = pSha };
            var ext = new Extension { pwszExtensionIdentifier = pHmacId, cbExtension = sizeof(int), pvExtension = &enableHmacSecret };
            var options = new MakeCredentialOptions
            {
                dwVersion = 3,
                dwTimeoutMilliseconds = TimeoutMs,
                Extensions = new Extensions { cExtensions = 1, pExtensions = &ext },
                dwAuthenticatorAttachment = AttachmentCrossPlatform,   // roaming key, never Windows Hello
                bRequireResidentKey = 0,                               // nothing is stored on the key
                dwUserVerificationRequirement = UserVerificationRequired,
                dwAttestationConveyancePreference = AttestationNone,
            };

            CredentialAttestation* attestation = null;
            int hr = WebAuthNAuthenticatorMakeCredential(hwnd, &rp, &user, &coseList, &clientData, &options, &attestation);
            ThrowIfFailed(hr, creating: true);
            if (attestation is null) throw new HardwareKeyException("Réponse vide de l'API WebAuthn.");
            try
            {
                var credentialId = new ReadOnlySpan<byte>(attestation->pbCredentialId, (int)attestation->cbCredentialId).ToArray();
                var authData = new ReadOnlySpan<byte>(attestation->pbAuthenticatorData, (int)attestation->cbAuthenticatorData);
                // authenticatorData = rpIdHash(32) ‖ flags(1) ‖ signCount(4) ‖ [AAGUID(16) ‖ …] when AT (0x40) is set
                byte flags = authData.Length > 32 ? authData[32] : (byte)0;
                Guid? aaguid = (flags & 0x40) != 0 && authData.Length >= 53 ? new Guid(authData.Slice(37, 16), bigEndian: true) : null;

                bool hmacCreated = false;
                if (attestation->dwVersion >= 2)
                {
                    for (uint i = 0; i < attestation->Extensions.cExtensions; i++)
                    {
                        var e = attestation->Extensions.pExtensions[i];
                        if (e.pwszExtensionIdentifier is not null && new string(e.pwszExtensionIdentifier) == "hmac-secret"
                            && e.cbExtension >= sizeof(int) && e.pvExtension is not null)
                        {
                            hmacCreated = *(int*)e.pvExtension != 0;
                        }
                    }
                }
                uint transport = attestation->dwVersion >= 3 ? attestation->dwUsedTransport : 0;
                return new CreatedCredential(credentialId, aaguid, (flags & 0x04) != 0, transport, hmacCreated);
            }
            finally
            {
                WebAuthNFreeCredentialAttestation(attestation);
            }
        }
    }

    private static unsafe (int Index, SensitiveBytes Secret) GetAssertion(nint hwnd, string rpId, IReadOnlyList<HmacSecretRequest> requests)
    {
        var clientDataJson = ClientDataJson("webauthn.get", rpId);
        int n = requests.Count;
        var pins = new List<GCHandle>(n * 2);
        var credentials = (Credential*)NativeMemory.AllocZeroed((nuint)n, (nuint)sizeof(Credential));
        var salts = (HmacSecretSalt*)NativeMemory.AllocZeroed((nuint)n, (nuint)sizeof(HmacSecretSalt));
        var credSalts = (CredWithHmacSecretSalt*)NativeMemory.AllocZeroed((nuint)n, (nuint)sizeof(CredWithHmacSecretSalt));
        try
        {
            fixed (char* pRpId = rpId, pType = "public-key", pSha = "SHA-256")
            fixed (byte* pClientData = clientDataJson)
            {
                for (int i = 0; i < n; i++)
                {
                    var hId = GCHandle.Alloc(requests[i].CredentialId, GCHandleType.Pinned);
                    var hSalt = GCHandle.Alloc(requests[i].Salt, GCHandleType.Pinned);
                    pins.Add(hId);
                    pins.Add(hSalt);
                    var pId = (byte*)hId.AddrOfPinnedObject();
                    credentials[i] = new Credential { dwVersion = 1, cbId = (uint)requests[i].CredentialId.Length, pbId = pId, pwszCredentialType = pType };
                    salts[i] = new HmacSecretSalt { cbFirst = (uint)requests[i].Salt.Length, pbFirst = (byte*)hSalt.AddrOfPinnedObject() };
                    credSalts[i] = new CredWithHmacSecretSalt { cbCredID = credentials[i].cbId, pbCredID = pId, pHmacSecretSalt = &salts[i] };
                }
                var saltValues = new HmacSecretSaltValues
                {
                    pGlobalHmacSalt = &salts[0], // per-credential values below take precedence
                    cCredWithHmacSecretSaltList = (uint)n,
                    pCredWithHmacSecretSaltList = credSalts,
                };
                var clientData = new ClientData { dwVersion = 1, cbClientDataJSON = (uint)clientDataJson.Length, pbClientDataJSON = pClientData, pwszHashAlgId = pSha };
                var options = new GetAssertionOptions
                {
                    dwVersion = 6,
                    dwTimeoutMilliseconds = TimeoutMs,
                    CredentialList = new Credentials { cCredentials = (uint)n, pCredentials = credentials },
                    dwAuthenticatorAttachment = AttachmentCrossPlatform,
                    dwUserVerificationRequirement = UserVerificationRequired,
                    dwFlags = HmacSecretValuesFlag,
                    pHmacSecretSaltValues = &saltValues,
                };

                Assertion* assertion = null;
                int hr = WebAuthNAuthenticatorGetAssertion(hwnd, pRpId, &clientData, &options, &assertion);
                ThrowIfFailed(hr, creating: false);
                if (assertion is null) throw new HardwareKeyException("Réponse vide de l'API WebAuthn.");
                try
                {
                    if (assertion->dwVersion < 3 || assertion->pHmacSecret is null
                        || assertion->pHmacSecret->pbFirst is null || assertion->pHmacSecret->cbFirst != HmacSecretLength)
                    {
                        throw new HardwareKeyIncompatibleException("La clé a répondu sans secret hmac-secret : elle ne peut pas déverrouiller un coffre.");
                    }
                    var usedId = new ReadOnlySpan<byte>(assertion->Credential.pbId, (int)assertion->Credential.cbId);
                    int index = -1;
                    for (int i = 0; i < n; i++)
                    {
                        if (usedId.SequenceEqual(requests[i].CredentialId)) { index = i; break; }
                    }
                    if (index < 0)
                    {
                        if (n != 1) throw new HardwareKeyException("La clé a répondu pour un identifiant inattendu.");
                        index = 0;
                    }
                    var secret = SensitiveBytes.CopyFrom(new ReadOnlySpan<byte>(assertion->pHmacSecret->pbFirst, HmacSecretLength));
                    // Wipe the native copy before Windows frees it.
                    new Span<byte>(assertion->pHmacSecret->pbFirst, HmacSecretLength).Clear();
                    return (index, secret);
                }
                finally
                {
                    WebAuthNFreeAssertion(assertion);
                }
            }
        }
        finally
        {
            foreach (var h in pins) h.Free();
            NativeMemory.Free(credentials);
            NativeMemory.Free(salts);
            NativeMemory.Free(credSalts);
        }
    }

    private static void ThrowIfFailed(int hr, bool creating)
    {
        if (hr >= 0) return;
        var code = $"0x{hr:X8} {ErrorName(hr)}".Trim();
        throw hr switch
        {
            NteUserCancelled or ErrorCancelled or ErrorTimeout => new HardwareKeyCancelledException(),
            NteNotFound or NteDeviceNotFound when !creating =>
                new HardwareKeyNotPresentException("La clé présentée n'est pas enregistrée pour ce coffre, ou aucune clé n'a été présentée."),
            NteNotSupported or NteInvalidParameter =>
                new HardwareKeyIncompatibleException($"La clé ou ce Windows ne prend pas en charge l'opération demandée ({code})."),
            _ => new HardwareKeyException($"Échec de l'opération FIDO2 ({code})."),
        };
    }
}
