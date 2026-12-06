namespace SecureNote.Core.Portable;

/// <summary>
/// Every path used by the application, resolved relative to the folder that contains the executable.
/// The portable folder holds exactly two things: the executable and one <c>Data</c> folder with everything else
/// (vaults, backups, settings, logs, temporary files, native libraries).
/// Nothing is written to the registry, AppData or the host's %TEMP%.
/// </summary>
public sealed class PortablePaths
{
    public const string DataFolderName = "Data";

    public PortablePaths(string? rootOverride = null)
    {
        Root = Path.GetFullPath(rootOverride ?? ResolveRoot(AppContext.BaseDirectory));
    }

    /// <summary>
    /// On macOS the program lives in <c>Name.app/Contents/MacOS</c>: the portable root is then the folder that
    /// CONTAINS the <c>.app</c> bundle, so that Data sits next to the bundle on the USB drive. Elsewhere the root is
    /// the folder of the executable.
    /// </summary>
    public static string ResolveRoot(string baseDirectory)
    {
        var dir = new DirectoryInfo(Path.GetFullPath(baseDirectory));
        if (string.Equals(dir.Name, "MacOS", StringComparison.Ordinal)
            && dir.Parent is { Name: "Contents" } contents
            && contents.Parent is { } bundle
            && bundle.Name.EndsWith(".app", StringComparison.OrdinalIgnoreCase)
            && bundle.Parent is { } outside)
        {
            return outside.FullName;
        }
        // Installed from a .deb (under /opt or /usr) the program folder is read-only: keep the data in the user's own folder.
        if (OperatingSystem.IsLinux() && IsSystemInstallFolder(dir.FullName))
        {
            var home = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
            if (string.IsNullOrWhiteSpace(home))
                home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
            return Path.Combine(home, "SecureNotePortable");
        }
        return dir.FullName;
    }

    /// <summary>True for the folders a package manager owns (read-only for a normal user).</summary>
    public static bool IsSystemInstallFolder(string path)
    {
        var p = path.Replace('\\', '/');
        return p.StartsWith("/opt/", StringComparison.Ordinal) || p.StartsWith("/usr/", StringComparison.Ordinal);
    }

    /// <summary>Folder of the executable.</summary>
    public string Root { get; }

    /// <summary>The single folder that contains everything except the executable.</summary>
    public string Data => Path.Combine(Root, DataFolderName);

    public string Vaults => Path.Combine(Data, "Vaults");
    public string Backups => Path.Combine(Data, "Backups");
    public string Logs => Path.Combine(Data, "Logs");
    public string Temp => Path.Combine(Data, "Temp");
    public string Config => Path.Combine(Data, "Config");
    /// <summary>Native libraries of the published package (Skia, HarfBuzz, ANGLE).</summary>
    public string NativeLibraries => Path.Combine(Data, "lib");
    public string SettingsFile => Path.Combine(Config, "settings.json");

    /// <summary>Drive letter / root of the portable medium at this run (may differ from the previous run).</summary>
    public string VolumeRoot => Path.GetPathRoot(Root) ?? Root;

    public void EnsureCreated()
    {
        MigrateLegacyLayout();
        foreach (var d in new[] { Vaults, Backups, Logs, Temp, Config })
            Directory.CreateDirectory(d);
    }

    /// <summary>
    /// Versions up to 0.5 kept Vaults/, Backups/, Config/, Logs/ and Temp/ next to the executable. They are moved
    /// into Data/ once, so that existing vaults follow the new layout. Nothing is overwritten.
    /// Returns the number of folders moved.
    /// </summary>
    public int MigrateLegacyLayout()
    {
        int moved = 0;
        foreach (var name in new[] { "Vaults", "Backups", "Config", "Logs", "Temp" })
        {
            var old = Path.Combine(Root, name);
            var target = Path.Combine(Data, name);
            if (!Directory.Exists(old) || Directory.Exists(target)) continue;
            try
            {
                Directory.CreateDirectory(Data);
                Directory.Move(old, target);
                moved++;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return moved;
    }

    /// <summary>
    /// Stores a path relative to <see cref="Root"/> when it lives on the same medium, so that a change of
    /// USB drive letter (E: → F:) does not break the "recent vaults" list. Other paths stay absolute.
    /// </summary>
    public string ToStoredPath(string fullPath)
    {
        var full = Path.GetFullPath(fullPath);
        if (string.Equals(Path.GetPathRoot(full), VolumeRoot, StringComparison.OrdinalIgnoreCase))
        {
            return Path.GetRelativePath(Root, full);
        }
        return full;
    }

    public string FromStoredPath(string stored) =>
        Path.IsPathFullyQualified(stored) ? stored : Path.GetFullPath(Path.Combine(Root, stored));

    /// <summary>
    /// Path for a decrypted attachment opened in an external application: random name (reveals nothing about the
    /// content), original extension only (needed for the file association). Deleted by <see cref="CleanTemp"/>.
    /// </summary>
    public string NewTempFilePath(string extension)
    {
        Directory.CreateDirectory(Temp);
        // Keep only letters and digits of the last extension segment: no path separators, no "..".
        // Same normalisation as the active-content check (FileTypeDetector), so both agree on the real extension.
        var ext = SecureNote.Core.Files.FileTypeDetector.NormalizeExtension(extension);
        return Path.Combine(Temp, Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8)).ToLowerInvariant() + ext);
    }

    /// <summary>Deletes everything in Temp/ (decrypted attachments opened externally). Best effort.</summary>
    public int CleanTemp()
    {
        if (!Directory.Exists(Temp)) return 0;
        int failures = 0;
        foreach (var f in Directory.EnumerateFiles(Temp, "*", SearchOption.AllDirectories))
        {
            try
            {
                File.SetAttributes(f, FileAttributes.Normal);
                File.Delete(f);
            }
            catch (IOException) { failures++; }
            catch (UnauthorizedAccessException) { failures++; }
        }
        return failures;
    }
}
