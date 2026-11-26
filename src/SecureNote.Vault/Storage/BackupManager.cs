using System.Globalization;
using SecureNote.Vault.Format;

namespace SecureNote.Vault.Storage;

public sealed record BackupEntry(string Path, DateTime CreatedUtc, long Size);

/// <summary>
/// Encrypted backups: plain copies of the (already encrypted) vault file in Backups/, rotated.
/// A backup is never decrypted to disk.
/// </summary>
public sealed class BackupManager
{
    private readonly string _backupDirectory;

    public BackupManager(string backupDirectory)
    {
        _backupDirectory = backupDirectory;
    }

    public string CreateBackup(string vaultPath, int maxBackups)
    {
        Directory.CreateDirectory(_backupDirectory);
        // Structural check: never back up a file that is not a readable vault.
        VaultFileCodec.ReadFile(vaultPath);
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
        var dest = Path.Combine(_backupDirectory, $"{Path.GetFileNameWithoutExtension(vaultPath)}.{stamp}.snbak");
        File.Copy(vaultPath, dest, overwrite: false);
        Rotate(vaultPath, maxBackups);
        return dest;
    }

    public IReadOnlyList<BackupEntry> List(string vaultPath)
    {
        if (!Directory.Exists(_backupDirectory)) return [];
        var prefix = Path.GetFileNameWithoutExtension(vaultPath) + ".";
        return Directory.EnumerateFiles(_backupDirectory, "*.snbak")
            .Where(f => Path.GetFileName(f).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Select(f => new FileInfo(f))
            .Select(f => new BackupEntry(f.FullName, f.CreationTimeUtc, f.Length))
            .OrderByDescending(b => Path.GetFileName(b.Path), StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Restores a backup over <paramref name="targetVaultPath"/> transactionally; the current file is kept as .bak.</summary>
    public void Restore(string backupPath, string targetVaultPath)
    {
        VaultFileCodec.ReadFile(backupPath);
        new AtomicFileWriter().Write(targetVaultPath,
            s => { using var src = File.OpenRead(backupPath); src.CopyTo(s); },
            tmp => VaultFileCodec.ReadFile(tmp));
    }

    private void Rotate(string vaultPath, int maxBackups)
    {
        if (maxBackups < 1) maxBackups = 1;
        foreach (var old in List(vaultPath).Skip(maxBackups))
        {
            try { File.Delete(old.Path); }
            catch (IOException) { }
        }
    }
}
