using SecureNote.Vault.Format;

namespace SecureNote.Vault.Migrations;

/// <summary>A step converting an unlocked vault from one format version to the next.</summary>
public interface IVaultMigration
{
    ushort FromVersion { get; }
    ushort ToVersion { get; }
}

/// <summary>
/// Format version policy. Rule: the format is never changed without a migration AND a timestamped backup of the
/// original file in Backups/ taken before the first write in the new format.
/// Version 1 is the first format: there is no migration yet.
/// </summary>
public static class VaultMigrator
{
    public static IReadOnlyList<IVaultMigration> Migrations { get; } = [];

    public static void EnsureReadable(ushort version)
    {
        if (version == 0) throw new VaultFormatException("Version de format invalide.");
        if (version > VaultFileCodec.CurrentVersion)
            throw new VaultFormatException($"Ce coffre utilise le format v{version}, créé par une version plus récente de SecureNote. Mettez l'application à jour ; le fichier n'a pas été modifié.");
        if (version < VaultFileCodec.CurrentVersion && !Migrations.Any(m => m.FromVersion == version))
            throw new VaultFormatException($"Aucune migration disponible depuis le format v{version}.");
    }

    public static bool NeedsMigration(ushort version) => version < VaultFileCodec.CurrentVersion;
}
