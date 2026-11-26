namespace SecureNote.Vault.Format;

/// <summary>The file is not a valid vault, is truncated or was modified.</summary>
public class VaultFormatException : Exception
{
    public VaultFormatException() { }
    public VaultFormatException(string message) : base(message) { }
    public VaultFormatException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>Authentication failed (header MAC, trailer MAC or a record tag): the vault was altered or corrupted.</summary>
public sealed class VaultIntegrityException : VaultFormatException
{
    public VaultIntegrityException() { }
    public VaultIntegrityException(string message) : base(message) { }
    public VaultIntegrityException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>
/// Wrong password / code / key. The message is intentionally generic: it never says which factor failed
/// nor whether a slot exists.
/// </summary>
public sealed class VaultUnlockException : Exception
{
    public VaultUnlockException() : base("Déverrouillage impossible : identifiants incorrects.") { }
    public VaultUnlockException(string message) : base(message) { }
    public VaultUnlockException(string message, Exception inner) : base(message, inner) { }
}
