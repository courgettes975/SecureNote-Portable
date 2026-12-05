using PdfSharp.Fonts;

namespace SecureNote.Export.Pdf;

/// <summary>
/// Font resolver for Linux (Debian and relatives): finds the Liberation and DejaVu TrueType files the distribution
/// installs, whatever their sub-folder. Arial, Times New Roman and Courier New map to their metric-compatible
/// Liberation twins; a family that is not installed falls back so an export never fails for a font name.
/// </summary>
internal sealed class LinuxFontResolver : IFontResolver
{
    // family → file stems for regular, bold, italic, bold italic
    private static readonly Dictionary<string, string[]> s_families = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Liberation Sans"] = ["LiberationSans-Regular", "LiberationSans-Bold", "LiberationSans-Italic", "LiberationSans-BoldItalic"],
        ["Liberation Serif"] = ["LiberationSerif-Regular", "LiberationSerif-Bold", "LiberationSerif-Italic", "LiberationSerif-BoldItalic"],
        ["Liberation Mono"] = ["LiberationMono-Regular", "LiberationMono-Bold", "LiberationMono-Italic", "LiberationMono-BoldItalic"],
        ["DejaVu Sans"] = ["DejaVuSans", "DejaVuSans-Bold", "DejaVuSans-Oblique", "DejaVuSans-BoldOblique"],
        ["DejaVu Sans Mono"] = ["DejaVuSansMono", "DejaVuSansMono-Bold", "DejaVuSansMono-Oblique", "DejaVuSansMono-BoldOblique"],
        ["DejaVu Serif"] = ["DejaVuSerif", "DejaVuSerif-Bold", "DejaVuSerif-Italic", "DejaVuSerif-BoldItalic"],
    };

    private static readonly Dictionary<string, string> s_aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Arial"] = "Liberation Sans", ["Helvetica"] = "Liberation Sans", ["Segoe UI"] = "Liberation Sans", ["Calibri"] = "Liberation Sans",
        ["Times New Roman"] = "Liberation Serif", ["Times"] = "Liberation Serif",
        ["Courier New"] = "Liberation Mono", ["Consolas"] = "Liberation Mono", ["Courier"] = "Liberation Mono",
    };

    private static readonly string[] s_roots = ["/usr/share/fonts", "/usr/local/share/fonts", "/usr/share/texmf/fonts"];

    private readonly Lazy<Dictionary<string, string>> _files = new(Index);

    public FontResolverInfo? ResolveTypeface(string familyName, bool isBold, bool isItalic)
    {
        foreach (var family in Candidates(familyName))
        {
            if (!s_families.TryGetValue(family, out var stems)) continue;
            var stem = stems[(isBold ? 1 : 0) + (isItalic ? 2 : 0)];
            if (_files.Value.TryGetValue(stem, out var path)) return new FontResolverInfo(path);
        }
        return null;
    }

    public byte[]? GetFont(string faceName) => File.ReadAllBytes(faceName);

    private static IEnumerable<string> Candidates(string familyName)
    {
        yield return s_aliases.TryGetValue(familyName, out var mapped) ? mapped : familyName;
        yield return "Liberation Sans";
        yield return "DejaVu Sans";
    }

    private static Dictionary<string, string> Index()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in s_roots)
        {
            if (!Directory.Exists(root)) continue;
            try
            {
                foreach (var file in Directory.EnumerateFiles(root, "*.ttf", SearchOption.AllDirectories))
                    map.TryAdd(Path.GetFileNameWithoutExtension(file), file);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return map;
    }
}
