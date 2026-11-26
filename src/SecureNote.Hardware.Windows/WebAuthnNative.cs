using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace SecureNote.Hardware.Windows;

/// <summary>
/// P/Invoke surface of webauthn.dll, transcribed from the Windows SDK header webauthn.h (10.0.26100).
/// Since Windows 10 1903, non-elevated processes cannot talk to FIDO HID devices directly; webauthn.dll is
/// the supported route, and Windows itself shows the PIN / fingerprint UI — the application never sees PIN
/// or biometric data.
/// Only the leading fields of each versioned structure are declared; dwVersion tells Windows (and us) how far
/// the structure extends, which is the header's documented compatibility contract.
/// </summary>
[SupportedOSPlatform("windows")]
internal static unsafe partial class WebAuthnNative
{
    private const string Dll = "webauthn.dll";

    internal const uint ApiVersionWithHmacSecretValues = 4; // GET_ASSERTION_OPTIONS v6 + ASSERTION v3

    internal const uint AttachmentCrossPlatform = 2;
    internal const uint UserVerificationRequired = 1;
    internal const uint AttestationNone = 1;
    internal const uint HmacSecretValuesFlag = 0x00100000;   // salts are RAW 32-byte hmac-secret salts
    internal const int CoseEs256 = -7;
    internal const int HmacSecretLength = 32;

    internal const int NteUserCancelled = unchecked((int)0x80090036);
    internal const int NteNotFound = unchecked((int)0x80090011);
    internal const int NteDeviceNotFound = unchecked((int)0x80090035);
    internal const int NteNotSupported = unchecked((int)0x80090029);
    internal const int NteInvalidParameter = unchecked((int)0x80090027);
    internal const int ErrorCancelled = unchecked((int)0x800704C7);
    internal const int ErrorTimeout = unchecked((int)0x800705B4);

    [StructLayout(LayoutKind.Sequential)]
    internal struct RpEntity { public uint dwVersion; public char* pwszId; public char* pwszName; public char* pwszIcon; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct UserEntity { public uint dwVersion; public uint cbId; public byte* pbId; public char* pwszName; public char* pwszIcon; public char* pwszDisplayName; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ClientData { public uint dwVersion; public uint cbClientDataJSON; public byte* pbClientDataJSON; public char* pwszHashAlgId; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CoseParameter { public uint dwVersion; public char* pwszCredentialType; public int lAlg; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CoseParameters { public uint cCredentialParameters; public CoseParameter* pCredentialParameters; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Credential { public uint dwVersion; public uint cbId; public byte* pbId; public char* pwszCredentialType; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Credentials { public uint cCredentials; public Credential* pCredentials; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Extension { public char* pwszExtensionIdentifier; public uint cbExtension; public void* pvExtension; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Extensions { public uint cExtensions; public Extension* pExtensions; }

    /// <summary>WEBAUTHN_AUTHENTICATOR_MAKE_CREDENTIAL_OPTIONS, version 3.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct MakeCredentialOptions
    {
        public uint dwVersion;
        public uint dwTimeoutMilliseconds;
        public Credentials CredentialList;
        public Extensions Extensions;
        public uint dwAuthenticatorAttachment;
        public int bRequireResidentKey;
        public uint dwUserVerificationRequirement;
        public uint dwAttestationConveyancePreference;
        public uint dwFlags;
        public Guid* pCancellationId;          // v2
        public void* pExcludeCredentialList;   // v3
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct HmacSecretSalt { public uint cbFirst; public byte* pbFirst; public uint cbSecond; public byte* pbSecond; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CredWithHmacSecretSalt { public uint cbCredID; public byte* pbCredID; public HmacSecretSalt* pHmacSecretSalt; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct HmacSecretSaltValues { public HmacSecretSalt* pGlobalHmacSalt; public uint cCredWithHmacSecretSaltList; public CredWithHmacSecretSalt* pCredWithHmacSecretSaltList; }

    /// <summary>WEBAUTHN_AUTHENTICATOR_GET_ASSERTION_OPTIONS, version 6 (API version 4).</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct GetAssertionOptions
    {
        public uint dwVersion;
        public uint dwTimeoutMilliseconds;
        public Credentials CredentialList;
        public Extensions Extensions;
        public uint dwAuthenticatorAttachment;
        public uint dwUserVerificationRequirement;
        public uint dwFlags;
        public char* pwszU2fAppId;                 // v2
        public int* pbU2fAppId;
        public Guid* pCancellationId;              // v3
        public void* pAllowCredentialList;         // v4
        public uint dwCredLargeBlobOperation;      // v5
        public uint cbCredLargeBlob;
        public byte* pbCredLargeBlob;
        public HmacSecretSaltValues* pHmacSecretSaltValues; // v6
    }

    /// <summary>Leading fields of WEBAUTHN_CREDENTIAL_ATTESTATION (through version 3).</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct CredentialAttestation
    {
        public uint dwVersion;
        public char* pwszFormatType;
        public uint cbAuthenticatorData;
        public byte* pbAuthenticatorData;
        public uint cbAttestation;
        public byte* pbAttestation;
        public uint dwAttestationDecodeType;
        public void* pvAttestationDecode;
        public uint cbAttestationObject;
        public byte* pbAttestationObject;
        public uint cbCredentialId;
        public byte* pbCredentialId;
        public Extensions Extensions;   // v2
        public uint dwUsedTransport;    // v3
    }

    /// <summary>Leading fields of WEBAUTHN_ASSERTION (through version 3).</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct Assertion
    {
        public uint dwVersion;
        public uint cbAuthenticatorData;
        public byte* pbAuthenticatorData;
        public uint cbSignature;
        public byte* pbSignature;
        public Credential Credential;
        public uint cbUserId;
        public byte* pbUserId;
        public Extensions Extensions;          // v2
        public uint cbCredLargeBlob;
        public byte* pbCredLargeBlob;
        public uint dwCredLargeBlobStatus;
        public HmacSecretSalt* pHmacSecret;    // v3
    }

    [LibraryImport(Dll)]
    internal static partial uint WebAuthNGetApiVersionNumber();

    [LibraryImport(Dll)]
    internal static partial int WebAuthNIsUserVerifyingPlatformAuthenticatorAvailable(int* available);

    [LibraryImport(Dll)]
    internal static partial int WebAuthNAuthenticatorMakeCredential(nint hWnd, RpEntity* rp, UserEntity* user, CoseParameters* pubKeyCredParams,
        ClientData* clientData, MakeCredentialOptions* options, CredentialAttestation** attestation);

    [LibraryImport(Dll)]
    internal static partial int WebAuthNAuthenticatorGetAssertion(nint hWnd, char* rpId, ClientData* clientData, GetAssertionOptions* options, Assertion** assertion);

    [LibraryImport(Dll)]
    internal static partial void WebAuthNFreeCredentialAttestation(CredentialAttestation* attestation);

    [LibraryImport(Dll)]
    internal static partial void WebAuthNFreeAssertion(Assertion* assertion);

    [LibraryImport(Dll)]
    internal static partial char* WebAuthNGetErrorName(int hr);

    /// <summary>Returns the API version, or null when webauthn.dll / the entry point is missing (older Windows).</summary>
    internal static uint? TryGetApiVersion()
    {
        try
        {
            return WebAuthNGetApiVersionNumber();
        }
        catch (DllNotFoundException) { return null; }
        catch (EntryPointNotFoundException) { return null; }
    }

    internal static bool? TryIsPlatformAuthenticatorAvailable()
    {
        try
        {
            int available = 0;
            return WebAuthNIsUserVerifyingPlatformAuthenticatorAvailable(&available) == 0 ? available != 0 : null;
        }
        catch (DllNotFoundException) { return null; }
        catch (EntryPointNotFoundException) { return null; }
    }

    internal static string ErrorName(int hr)
    {
        try
        {
            var p = WebAuthNGetErrorName(hr);
            return p is null ? "" : new string(p);
        }
        catch (EntryPointNotFoundException) { return ""; }
    }
}
