using System.Globalization;

namespace SecureNote.Core.Portable;

/// <summary>Turns titles into safe Windows file names for exports (valid on NTFS, exFAT and FAT32).</summary>
public static class FileNames
{
    private static readonly HashSet<string> s_reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    private static readonly char[] s_invalid = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];

    public static string Sanitize(string? title, int maxLength = 100)
    {
        var chars = (title ?? "").Select(c => c < 32 || s_invalid.Contains(c) ? '_' : c).ToArray();
        var name = new string(chars).Trim().TrimEnd('.', ' ');
        if (name.Length > maxLength) name = name[..maxLength].TrimEnd('.', ' ');
        if (name.Length == 0) name = "Sans titre";
        if (s_reserved.Contains(name) || s_reserved.Contains(name.Split('.')[0])) name = "_" + name;
        return name;
    }

    /// <summary>Returns "name.ext", then "name (2).ext", "name (3).ext"… — unique within <paramref name="used"/> (case-insensitive).</summary>
    public static string MakeUnique(string baseName, string extension, ISet<string> used)
    {
        ArgumentNullException.ThrowIfNull(used);
        var candidate = baseName + extension;
        for (int i = 2; !used.Add(candidate.ToUpperInvariant()); i++)
        {
            candidate = $"{baseName} ({i.ToString(CultureInfo.InvariantCulture)}){extension}";
        }
        return candidate;
    }
}
