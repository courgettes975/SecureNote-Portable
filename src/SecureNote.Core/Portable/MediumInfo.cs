namespace SecureNote.Core.Portable;

public sealed record MediumInfo(string Root, string FileSystem, DriveType DriveType, long? FreeBytes, IReadOnlyList<string> Warnings)
{
    public const long Fat32MaxFileSize = 4L * 1024 * 1024 * 1024 - 1;

    public bool IsFat32 => string.Equals(FileSystem, "FAT32", StringComparison.OrdinalIgnoreCase) || string.Equals(FileSystem, "FAT", StringComparison.OrdinalIgnoreCase);
    public bool IsExFat => string.Equals(FileSystem, "exFAT", StringComparison.OrdinalIgnoreCase);
    public bool IsNtfs => string.Equals(FileSystem, "NTFS", StringComparison.OrdinalIgnoreCase);

    /// <summary>Largest single file the medium accepts (vault, backup, export).</summary>
    public long? MaxFileSize => IsFat32 ? Fat32MaxFileSize : null;

    public static MediumInfo For(string path)
    {
        var root = Path.GetPathRoot(Path.GetFullPath(path)) ?? path;
        var warnings = new List<string>();
        try
        {
            var d = new DriveInfo(root);
            var fs = d.IsReady ? d.DriveFormat : "inconnu";
            var info = new MediumInfo(root, fs, d.DriveType, d.IsReady ? d.AvailableFreeSpace : null, warnings);
            if (info.IsFat32)
            {
                warnings.Add("FAT32 : un fichier ne peut pas dépasser 4 Go (coffre, sauvegardes, exports). Remplacement de fichier moins robuste qu'en NTFS.");
            }
            else if (info.IsExFat)
            {
                warnings.Add("exFAT : pas de journalisation ; retirez la clé seulement après l'avoir éjectée.");
            }
            else if (!info.IsNtfs)
            {
                warnings.Add($"Système de fichiers « {fs} » : comportement non vérifié.");
            }
            return info;
        }
        catch (ArgumentException)
        {
            warnings.Add("Support non identifiable (chemin réseau ?).");
            return new MediumInfo(root, "inconnu", DriveType.Unknown, null, warnings);
        }
    }
}
