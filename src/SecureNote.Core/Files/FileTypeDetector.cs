using System.Text;

namespace SecureNote.Core.Files;

public enum FileCategory
{
    Unknown,
    Image,
    Pdf,
    OfficeDocument,
    Archive,
    Text,
    Executable,
}

/// <summary>What the content really is (from its first bytes), compared with what the file name claims.</summary>
public sealed record DetectedFileType(FileCategory Category, string Description, string? ImageFormat, bool IsActiveContent, string? Warning)
{
    public bool IsImage => Category == FileCategory.Image;
}

/// <summary>
/// Cautious file-type identification by magic numbers — never by executing or fully parsing the file.
/// Used to label attachments, to decide whether an image can be previewed, and to block active content.
/// </summary>
public static class FileTypeDetector
{
    /// <summary>Extensions Windows may execute or interpret: opening is blocked by default.</summary>
    private static readonly HashSet<string> s_activeExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".msi", ".msp", ".bat", ".cmd", ".ps1", ".psm1", ".js", ".jse", ".vbs", ".vbe", ".wsf", ".wsh", ".scr",
        ".com", ".pif", ".lnk", ".hta", ".jar", ".cpl", ".reg", ".dll", ".msc", ".url", ".scf", ".inf", ".chm",
        ".appx", ".msix", ".application", ".gadget", ".iso", ".img", ".vhd", ".docm", ".xlsm", ".pptm", ".dotm", ".xlam",
        // Handlers that run or load content with one click (not covered by the list above).
        ".rdp", ".jnlp", ".library-ms", ".search-ms", ".searchconnector-ms", ".settingcontent-ms", ".theme", ".themepack",
        ".appref-ms", ".diagcab", ".vsto", ".wsc", ".sct", ".ps1xml", ".psd1", ".psc1", ".xll", ".wll", ".mht", ".mhtml",
        ".hta", ".vbscript", ".msh", ".msh1", ".msh2", ".mshxml", ".terminal", ".command", ".pkg", ".dmg", ".app", ".sh",
        ".ppsm", ".potm", ".sldm", ".xltm", ".xlsb", ".ade", ".adp", ".mde", ".mdb", ".accde", ".accdb", ".dot", ".xla",
    };

    /// <summary>
    /// The extension exactly as it will be written to disk when an attachment is opened externally: only ASCII
    /// letters and digits of the last segment (max 10), lower-cased, with a leading dot. The block list must be
    /// evaluated on THIS value, otherwise "x.b-at" would pass the check and be launched as "x.bat".
    /// </summary>
    public static string NormalizeExtension(string? extension)
    {
        var last = (extension ?? "").Split('.', '\\', '/')[^1];
        var ext = new string(last.Where(char.IsAsciiLetterOrDigit).Take(10).ToArray()).ToLowerInvariant();
        return ext.Length > 0 ? "." + ext : "";
    }

    private static readonly string[] s_imageExtensions = [".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".tif", ".tiff"];

    public const int HeaderBytesNeeded = 512;

    public static bool HasActiveExtension(string fileName)
    {
        var raw = Path.GetExtension(fileName);
        return s_activeExtensions.Contains(raw) || s_activeExtensions.Contains(NormalizeExtension(raw));
    }

    public static DetectedFileType Detect(ReadOnlySpan<byte> header, string fileName)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        var (category, description, imageFormat) = Sniff(header, ext);

        bool active = HasActiveExtension(fileName) || category == FileCategory.Executable;
        string? warning = null;
        if (category == FileCategory.Executable && !HasActiveExtension(fileName))
        {
            warning = $"Le contenu est un programme exécutable alors que l'extension « {ext} » suggère autre chose.";
        }
        else if (category == FileCategory.Image && ext.Length > 0 && !s_imageExtensions.Contains(ext))
        {
            warning = $"Le contenu est une image {imageFormat} mais l'extension est « {ext} ».";
        }
        else if (s_imageExtensions.Contains(ext) && category != FileCategory.Image)
        {
            warning = $"L'extension « {ext} » annonce une image, mais le contenu n'en est pas une ({description}).";
        }
        else if (ext == ".pdf" && category != FileCategory.Pdf)
        {
            warning = $"L'extension annonce un PDF, mais le contenu n'en est pas un ({description}).";
        }
        else if (active)
        {
            warning = "Format actif (programme, script ou macro) : ouverture bloquée par défaut.";
        }
        return new DetectedFileType(category, description, imageFormat, active, warning);
    }

    private static (FileCategory, string, string?) Sniff(ReadOnlySpan<byte> h, string ext)
    {
        if (h.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A])) return (FileCategory.Image, "Image PNG", "PNG");
        if (h.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF])) return (FileCategory.Image, "Image JPEG", "JPEG");
        if (h.StartsWith("GIF87a"u8) || h.StartsWith("GIF89a"u8)) return (FileCategory.Image, "Image GIF", "GIF");
        if (h.Length >= 12 && h.StartsWith("RIFF"u8) && h.Slice(8, 4).SequenceEqual("WEBP"u8)) return (FileCategory.Image, "Image WebP", "WebP");
        if (h.StartsWith((ReadOnlySpan<byte>)[0x49, 0x49, 0x2A, 0x00]) || h.StartsWith((ReadOnlySpan<byte>)[0x4D, 0x4D, 0x00, 0x2A])) return (FileCategory.Image, "Image TIFF", "TIFF");
        if (h.StartsWith("BM"u8) && h.Length >= 14 && ext == ".bmp") return (FileCategory.Image, "Image BMP", "BMP");
        if (h.StartsWith("%PDF-"u8)) return (FileCategory.Pdf, "Document PDF", null);
        if (h.StartsWith("MZ"u8)) return (FileCategory.Executable, "Programme Windows (exécutable)", null);
        if (h.StartsWith((ReadOnlySpan<byte>)[0x7F, 0x45, 0x4C, 0x46])) return (FileCategory.Executable, "Programme ELF (exécutable)", null);
        if (h.StartsWith((ReadOnlySpan<byte>)[0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1]))
            return ext == ".msi" ? (FileCategory.Executable, "Paquet d'installation Windows", null) : (FileCategory.OfficeDocument, "Document Office (ancien format)", null);
        if (h.StartsWith((ReadOnlySpan<byte>)[0x50, 0x4B, 0x03, 0x04]) || h.StartsWith((ReadOnlySpan<byte>)[0x50, 0x4B, 0x05, 0x06]))
        {
            return ext switch
            {
                ".docx" or ".docm" or ".dotx" => (FileCategory.OfficeDocument, "Document Word", null),
                ".xlsx" or ".xlsm" => (FileCategory.OfficeDocument, "Classeur Excel", null),
                ".pptx" or ".pptm" => (FileCategory.OfficeDocument, "Présentation PowerPoint", null),
                ".odt" or ".ods" or ".odp" => (FileCategory.OfficeDocument, "Document OpenDocument", null),
                ".jar" => (FileCategory.Executable, "Archive Java exécutable", null),
                _ => (FileCategory.Archive, "Archive ZIP", null),
            };
        }
        if (h.StartsWith((ReadOnlySpan<byte>)[0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C])) return (FileCategory.Archive, "Archive 7-Zip", null);
        if (h.StartsWith("Rar!"u8)) return (FileCategory.Archive, "Archive RAR", null);
        if (h.StartsWith((ReadOnlySpan<byte>)[0x1F, 0x8B])) return (FileCategory.Archive, "Archive GZip", null);
        if (LooksLikeText(h)) return (FileCategory.Text, "Fichier texte", null);
        return (FileCategory.Unknown, "Type non reconnu", null);
    }

    private static bool LooksLikeText(ReadOnlySpan<byte> h)
    {
        if (h.Length == 0) return true;
        if (h.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]) || h.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]) || h.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF])) return true;
        foreach (var b in h)
        {
            if (b == 0 || (b < 0x20 && b is not (0x09 or 0x0A or 0x0D or 0x0C or 0x1B))) return false;
        }
        return true;
    }

    public static string FormatSize(long bytes)
    {
        string[] units = ["octets", "Ko", "Mo", "Go"];
        double v = bytes;
        int u = 0;
        while (v >= 1024 && u < units.Length - 1) { v /= 1024; u++; }
        return u == 0 ? $"{bytes} octets" : string.Create(System.Globalization.CultureInfo.GetCultureInfo("fr-FR"), $"{v:0.#} {units[u]}");
    }
}
