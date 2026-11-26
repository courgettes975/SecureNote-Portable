using System.Globalization;
using System.Text;

namespace SecureNote.Core.Text;

/// <summary>An encoding the user can pick, plus whether it uses a byte order mark.</summary>
public sealed record TextEncodingInfo(string Id, string DisplayName, int CodePage, bool IsUnicode, string Group)
{
    public override string ToString() => DisplayName;
}

/// <summary>
/// List of encodings offered in the "Encodage" menu, comparable to Notepad++.
/// Ids are stable strings stored in the vault (never a code page number alone, which is ambiguous for UTF-16 BE/LE).
/// </summary>
public static class EncodingCatalog
{
    public const string Utf8Id = "utf-8";
    public const string Utf16LeId = "utf-16le";
    public const string Utf16BeId = "utf-16be";
    public const string Utf32LeId = "utf-32le";
    public const string Utf32BeId = "utf-32be";
    public const string AnsiId = "ansi";
    public const string Windows1252Id = "windows-1252";
    public const string Iso88591Id = "iso-8859-1";
    public const string Iso885915Id = "iso-8859-15";
    public const string AsciiId = "us-ascii";
    public const string Oem850Id = "ibm850";

    private static readonly Lazy<IReadOnlyList<TextEncodingInfo>> s_all = new(BuildAll);

    static EncodingCatalog()
    {
        // Legacy code pages (1252, 850, ISO-8859-x…) are not available in .NET by default.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    /// <summary>Ensures the code-pages provider is registered (call once at start-up).</summary>
    public static void EnsureRegistered() { _ = s_all.Value; }

    public static IReadOnlyList<TextEncodingInfo> All => s_all.Value;

    public static int AnsiCodePage => CultureInfo.CurrentCulture.TextInfo.ANSICodePage;

    public static TextEncodingInfo Get(string id) =>
        All.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentException($"Encodage inconnu : {id}", nameof(id));

    public static bool TryGet(string id, out TextEncodingInfo info)
    {
        info = All.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase))!;
        return info is not null;
    }

    /// <summary>
    /// Returns an <see cref="Encoding"/> that does NOT emit a preamble by itself (BOM handling is explicit)
    /// and, when <paramref name="strict"/>, throws on unrepresentable characters / invalid bytes.
    /// </summary>
    public static Encoding Create(string id, bool strict = false)
    {
        var info = Get(id);
        EncoderFallback ef = strict ? EncoderFallback.ExceptionFallback : EncoderFallback.ReplacementFallback;
        DecoderFallback df = strict ? DecoderFallback.ExceptionFallback : DecoderFallback.ReplacementFallback;
        return info.Id switch
        {
            Utf8Id => new UTF8Encoding(false, strict),
            Utf16LeId => new UnicodeEncoding(false, false, strict),
            Utf16BeId => new UnicodeEncoding(true, false, strict),
            Utf32LeId => new UTF32Encoding(false, false, strict),
            Utf32BeId => new UTF32Encoding(true, false, strict),
            _ => Encoding.GetEncoding(info.CodePage, ef, df),
        };
    }

    /// <summary>Byte order mark for Unicode encodings, empty otherwise.</summary>
    public static byte[] Bom(string id) => id.ToLowerInvariant() switch
    {
        Utf8Id => [0xEF, 0xBB, 0xBF],
        Utf16LeId => [0xFF, 0xFE],
        Utf16BeId => [0xFE, 0xFF],
        Utf32LeId => [0xFF, 0xFE, 0x00, 0x00],
        Utf32BeId => [0x00, 0x00, 0xFE, 0xFF],
        _ => [],
    };

    private static List<TextEncodingInfo> BuildAll()
    {
        int ansi = AnsiCodePage;
        string ansiName;
        try { ansiName = Encoding.GetEncoding(ansi).WebName; }
        catch (NotSupportedException) { ansiName = ansi.ToString(CultureInfo.InvariantCulture); }

        var list = new List<TextEncodingInfo>
        {
            new(Utf8Id, "UTF-8", 65001, true, "Unicode"),
            new(Utf16LeId, "UTF-16 Little Endian", 1200, true, "Unicode"),
            new(Utf16BeId, "UTF-16 Big Endian", 1201, true, "Unicode"),
            new(Utf32LeId, "UTF-32 Little Endian", 12000, true, "Unicode"),
            new(Utf32BeId, "UTF-32 Big Endian", 12001, true, "Unicode"),
            new(AnsiId, $"ANSI (page de codes système {ansi} – {ansiName})", ansi, false, "Windows"),
            new(Windows1252Id, "Windows-1252 (Europe occidentale)", 1252, false, "Windows"),
            new(Iso88591Id, "ISO-8859-1 (Latin-1)", 28591, false, "ISO"),
            new(Iso885915Id, "ISO-8859-15 (Latin-9, €)", 28605, false, "ISO"),
            new(AsciiId, "US-ASCII", 20127, false, "Autres"),
            new(Oem850Id, "OEM 850 (DOS Europe occidentale)", 850, false, "OEM"),
        };

        // Every other code page available on this system.
        var known = new HashSet<int>(list.Select(e => e.CodePage));
        var extra = Encoding.GetEncodings()
            .Concat(CodePagesEncodingProvider.Instance.GetEncodings())
            .Where(e => known.Add(e.CodePage))
            .Select(e => new TextEncodingInfo(e.Name.ToLowerInvariant(), $"{e.DisplayName} ({e.CodePage})", e.CodePage, false, "Autres pages de codes"))
            .Where(e => !list.Any(x => x.Id == e.Id))
            .OrderBy(e => e.CodePage);
        list.AddRange(extra);
        return list;
    }
}
