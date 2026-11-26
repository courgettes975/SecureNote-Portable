using System.Security.Cryptography;

namespace SecureNote.Vault.Storage;

/// <summary>
/// Transactional file replacement suited to USB media:
/// 1) write a neutrally named temp file in the same folder (same volume), 2) flush to the device,
/// 3) verify it by re-reading, 4) replace the target, keeping the previous valid version as "*.bak".
/// If anything fails before step 4, the original file is untouched and the temp file is removed.
/// </summary>
public sealed class AtomicFileWriter
{
    /// <summary>Test hook used to simulate a USB removal / I/O error during the write.</summary>
    internal Func<Stream, Stream>? StreamWrapper { get; set; }

    public static string BackupPathFor(string target) => target + ".bak";

    public void Write(string targetPath, Action<Stream> writeContent, Action<string> verify)
    {
        ArgumentNullException.ThrowIfNull(writeContent);
        ArgumentNullException.ThrowIfNull(verify);
        var full = Path.GetFullPath(targetPath);
        var dir = Path.GetDirectoryName(full) ?? throw new IOException("Dossier cible invalide.");
        Directory.CreateDirectory(dir);
        // Neutral name: reveals nothing about the content.
        var tmp = Path.Combine(dir, ".sn-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant() + ".tmp");

        try
        {
            using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.WriteThrough))
            {
                var s = StreamWrapper?.Invoke(fs) ?? fs;
                writeContent(s);
                s.Flush();
                fs.Flush(flushToDisk: true);
            }

            verify(tmp);

            if (File.Exists(full))
            {
                var bak = BackupPathFor(full);
                try
                {
                    File.Replace(tmp, full, bak, ignoreMetadataErrors: true);
                }
                catch (Exception ex) when (ex is IOException or PlatformNotSupportedException or UnauthorizedAccessException)
                {
                    // Some file systems / drivers refuse ReplaceFile: fall back to copy-then-move.
                    File.Copy(full, bak, overwrite: true);
                    File.Move(tmp, full, overwrite: true);
                }
            }
            else
            {
                File.Move(tmp, full);
            }
        }
        finally
        {
            TryDelete(tmp);
        }
    }

    /// <summary>
    /// Removes temp files left by a write that was interrupted by a crash or power loss (".sn-*.tmp").
    /// They are incomplete by definition: the real vault was never replaced. Returns the number removed.
    /// </summary>
    public static int CleanupStaleTempFiles(string directory)
    {
        if (!Directory.Exists(directory)) return 0;
        int n = 0;
        foreach (var f in Directory.EnumerateFiles(directory, ".sn-*.tmp"))
        {
            TryDelete(f);
            if (!File.Exists(f)) n++;
        }
        return n;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
