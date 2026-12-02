using PdfSharp.Fonts;

namespace SecureNote.Export.Pdf;

/// <summary>
/// Font resolver for systems where PDFsharp cannot read the system fonts by itself (macOS). It looks for TrueType
/// files named "Family.ttf", "Family Bold.ttf", "Family Italic.ttf" and "Family Bold Italic.ttf" in the given
/// folders. A family that is not installed falls back to a close one, so an export never fails for a font name.
/// </summary>
internal sealed class FileFontResolver : IFontResolver
{
    private readonly string[] _directories;

    /// <summary>Requested family (lower case) to the family tried instead when it is missing.</summary>
    private static readonly Dictionary<string, string> s_fallbacks = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Segoe UI"] = "Arial",
        ["Calibri"] = "Arial",
        ["Consolas"] = "Courier New",
    };

    public FileFontResolver(IEnumerable<string> directories)
    {
        _directories = directories.ToArray();
    }

    public FontResolverInfo? ResolveTypeface(string familyName, bool isBold, bool isItalic)
    {
        foreach (var family in Candidates(familyName))
        {
            var path = Find(family, isBold, isItalic);
            if (path is not null) return new FontResolverInfo(path);
        }
        return null;
    }

    public byte[]? GetFont(string faceName) => File.ReadAllBytes(faceName);

    private static IEnumerable<string> Candidates(string familyName)
    {
        yield return familyName;
        if (s_fallbacks.TryGetValue(familyName, out var alt)) yield return alt;
        if (!string.Equals(familyName, "Arial", StringComparison.OrdinalIgnoreCase)) yield return "Arial";
    }

    private string? Find(string family, bool bold, bool italic)
    {
        var style = (bold, italic) switch
        {
            (true, true) => " Bold Italic",
            (true, false) => " Bold",
            (false, true) => " Italic",
            _ => "",
        };
        foreach (var dir in _directories)
        {
            var path = Path.Combine(dir, family + style + ".ttf");
            if (File.Exists(path)) return path;
        }
        return null;
    }
}
