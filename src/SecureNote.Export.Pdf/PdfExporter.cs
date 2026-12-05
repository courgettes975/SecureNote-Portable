using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using MigraDoc.DocumentObjectModel;
using MigraDoc.Rendering;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf.Security;
using SecureNote.Core.Files;
using SecureNote.Core.Model;
using SecureNote.Vault;

namespace SecureNote.Export.Pdf;

public enum PdfPageFormat { A4, Letter }

public sealed class PdfExportOptions
{
    public string Title { get; init; } = "";
    public string Author { get; init; } = "";
    public bool IncludeDate { get; init; } = true;
    public string HeaderText { get; init; } = "";
    public string FooterText { get; init; } = "";
    public bool PageNumbers { get; init; } = true;
    public bool TableOfContents { get; init; }
    public bool IncludeImages { get; init; } = true;
    public bool IncludeCaptions { get; init; } = true;
    public bool IncludeAttachmentList { get; init; } = true;
    public PdfPageFormat PageFormat { get; init; } = PdfPageFormat.A4;
    public bool Landscape { get; init; }
    public double MarginMm { get; init; } = 20;
    public string FontFamily { get; init; } = "Arial";
    public double FontSize { get; init; } = 10.5;

    /// <summary>Password required to OPEN the PDF. Null or empty = standard, unencrypted PDF.</summary>
    public string? OpenPassword { get; init; }
    /// <summary>Permissions are advisory: a non-compliant reader can ignore them. They are not a protection.</summary>
    public bool AllowPrint { get; init; } = true;
    public bool AllowCopy { get; init; } = true;

    public bool IsProtected => !string.IsNullOrEmpty(OpenPassword);
}

public sealed record PdfExportResult(byte[] Pdf, int PageCount, int NoteCount, int ImageCount, bool Encrypted, IReadOnlyList<string> Warnings);

/// <summary>
/// Renders notes to PDF entirely in memory (no clear-text temporary file is ever written).
/// The caller writes the returned bytes to the destination chosen by the user.
/// </summary>
public static partial class PdfExporter
{
    /// <summary>Fonts offered in the export dialog (present on every supported Windows; the core macOS families on a Mac).</summary>
    public static IReadOnlyList<string> Fonts { get; } = OperatingSystem.IsMacOS()
        ? ["Arial", "Times New Roman", "Courier New"]
        : OperatingSystem.IsLinux()
            ? ["Liberation Sans", "Liberation Serif", "Liberation Mono", "DejaVu Sans"]
            : ["Arial", "Segoe UI", "Calibri", "Times New Roman", "Consolas", "Courier New"];

    private static readonly string[] MacFontDirectories = ["/System/Library/Fonts/Supplemental", "/Library/Fonts"];

    private static readonly object s_fontLock = new();
    private static bool s_fontsConfigured;

    [GeneratedRegex(@"\[\[image:(?<name>[^\]\r\n]+)\]\]")]
    private static partial Regex ImageMarkerRegex();

    /// <param name="imageConverter">
    /// Converts an image PDFsharp cannot read natively (WebP, GIF, TIFF) to PNG; returns null if it cannot.
    /// </param>
    public static PdfExportResult Render(VaultSession session, IReadOnlyList<NoteMeta> notes, PdfExportOptions options, Func<byte[], byte[]?>? imageConverter = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(notes);
        ArgumentNullException.ThrowIfNull(options);
        ConfigureFonts();

        var warnings = new List<string>();
        var catalog = session.Catalog;
        double pageWidthMm = options.PageFormat == PdfPageFormat.A4 ? 210 : 215.9;
        double pageHeightMm = options.PageFormat == PdfPageFormat.A4 ? 297 : 279.4;
        if (options.Landscape) (pageWidthMm, pageHeightMm) = (pageHeightMm, pageWidthMm);
        double margin = Math.Clamp(options.MarginMm, 5, 60);
        var textWidth = Unit.FromMillimeter(pageWidthMm - 2 * margin);

        var doc = new Document();
        var title = string.IsNullOrWhiteSpace(options.Title) ? (notes.Count == 1 ? notes[0].Title : "Export SecureNote") : options.Title.Trim();
        doc.Info.Title = title;
        doc.Info.Author = options.Author ?? "";
        doc.Info.Subject = "Export SecureNote Portable";

        var normal = doc.Styles[StyleNames.Normal]!;
        normal.Font.Name = Fonts.Contains(options.FontFamily) ? options.FontFamily : "Arial";
        normal.Font.Size = Math.Clamp(options.FontSize, 6, 24);
        var h1 = doc.Styles[StyleNames.Heading1]!;
        h1.Font.Size = normal.Font.Size + 5;
        h1.Font.Bold = true;
        h1.ParagraphFormat.SpaceBefore = 6;
        h1.ParagraphFormat.SpaceAfter = 6;
        h1.ParagraphFormat.KeepWithNext = true;

        var section = doc.AddSection();
        var setup = section.PageSetup;
        setup.PageFormat = options.PageFormat == PdfPageFormat.A4 ? PageFormat.A4 : PageFormat.Letter;
        setup.Orientation = options.Landscape ? Orientation.Landscape : Orientation.Portrait;
        setup.LeftMargin = setup.RightMargin = Unit.FromMillimeter(margin);
        setup.TopMargin = setup.BottomMargin = Unit.FromMillimeter(margin + 5);

        if (!string.IsNullOrWhiteSpace(options.HeaderText))
        {
            var hp = section.Headers.Primary.AddParagraph(options.HeaderText.Trim());
            hp.Format.Font.Size = normal.Font.Size - 1.5;
            hp.Format.Alignment = ParagraphAlignment.Center;
        }
        if (options.PageNumbers || !string.IsNullOrWhiteSpace(options.FooterText))
        {
            var fp = section.Footers.Primary.AddParagraph();
            fp.Format.Font.Size = normal.Font.Size - 1.5;
            fp.Format.Alignment = ParagraphAlignment.Center;
            if (!string.IsNullOrWhiteSpace(options.FooterText)) fp.AddText(options.FooterText.Trim() + (options.PageNumbers ? "  —  " : ""));
            if (options.PageNumbers)
            {
                fp.AddText("Page ");
                fp.AddPageField();
                fp.AddText(" / ");
                fp.AddNumPagesField();
            }
        }

        // Title block
        var tp = section.AddParagraph(title);
        tp.Format.Font.Size = normal.Font.Size + 9;
        tp.Format.Font.Bold = true;
        tp.Format.SpaceAfter = 4;
        var sub = new List<string>();
        if (!string.IsNullOrWhiteSpace(options.Author)) sub.Add(options.Author.Trim());
        if (options.IncludeDate) sub.Add(DateTime.Now.ToString("d MMMM yyyy", CultureInfo.GetCultureInfo("fr-FR")));
        if (sub.Count > 0)
        {
            var sp = section.AddParagraph(string.Join("  •  ", sub));
            sp.Format.Font.Color = Colors.Gray;
            sp.Format.SpaceAfter = 10;
        }

        if (options.TableOfContents && notes.Count > 1)
        {
            var tocTitle = section.AddParagraph("Table des matières");
            tocTitle.Format.Font.Bold = true;
            tocTitle.Format.SpaceBefore = 6;
            tocTitle.Format.SpaceAfter = 4;
            for (int i = 0; i < notes.Count; i++)
            {
                var p = section.AddParagraph();
                p.Format.TabStops.AddTabStop(textWidth, TabAlignment.Right, TabLeader.Dots);
                var link = p.AddHyperlink(Bookmark(i), HyperlinkType.Bookmark);
                link.AddText(notes[i].Title);
                link.AddTab();
                link.AddPageRefField(Bookmark(i));
            }
            section.AddPageBreak();
        }

        int imageCount = 0;
        for (int i = 0; i < notes.Count; i++)
        {
            var note = notes[i];
            if (notes.Count > 1 || !string.Equals(note.Title, title, StringComparison.Ordinal))
            {
                var heading = section.AddParagraph(note.Title, StyleNames.Heading1);
                heading.AddBookmark(Bookmark(i));
            }
            var path = LocationOf(catalog, note);
            if (path.Length > 0 && notes.Count > 1)
            {
                var pp = section.AddParagraph(path);
                pp.Format.Font.Size = normal.Font.Size - 1.5;
                pp.Format.Font.Color = Colors.Gray;
                pp.Format.SpaceAfter = 4;
            }

            var attachments = catalog.AttachmentsOf(note.Id).ToList();
            var images = attachments.Where(a => a.IsImage).ToList();
            var placed = new HashSet<Guid>();
            var text = session.GetNoteText(note.Id);

            // One source line: text, with each image marker replaced by the image. addText prints a piece of text.
            void EmitLine(string rawLine, Action<string> addText)
            {
                int last = 0;
                bool wroteText = false;
                foreach (Match m in ImageMarkerRegex().Matches(rawLine))
                {
                    var image = images.FirstOrDefault(a => string.Equals(a.FileName, m.Groups["name"].Value.Trim(), StringComparison.OrdinalIgnoreCase));
                    if (image is null) continue; // not a marker of this note: printed as plain text
                    if (m.Index > last) { addText(rawLine[last..m.Index]); wroteText = true; }
                    last = m.Index + m.Length;
                    placed.Add(image.Id);
                    if (options.IncludeImages && AddImage(section, session, image, textWidth, options, imageConverter, warnings)) imageCount++;
                    wroteText = true;
                }
                if (last < rawLine.Length || !wroteText) addText(rawLine[last..]);
            }

            double baseSize = normal.Font.Size.Point;
            if (note.Kind == NoteKind.Rich)
            {
                // Rich notes are Markdown: styles, headings, lists, quotes, code and tables are rendered.
                RenderMarkdown(section, text, baseSize, textWidth, line => EmitLine(line, piece => AddMarkdownText(section, piece, baseSize)));
            }
            else
            {
                foreach (var rawLine in text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n'))
                    EmitLine(rawLine, piece => AddTextLine(section, piece));
            }

            // Images that have no marker in the text are appended after the note.
            if (options.IncludeImages)
            {
                foreach (var image in images.Where(a => !placed.Contains(a.Id)))
                {
                    if (AddImage(section, session, image, textWidth, options, imageConverter, warnings)) imageCount++;
                }
            }

            var others = attachments.Where(a => !a.IsImage || !options.IncludeImages).ToList();
            if (options.IncludeAttachmentList && others.Count > 0)
            {
                var ap = section.AddParagraph("Pièces jointes (restées dans le coffre, non incluses dans ce PDF) :");
                ap.Format.Font.Bold = true;
                ap.Format.SpaceBefore = 8;
                foreach (var a in others)
                {
                    var lp = section.AddParagraph($"•  {a.FileName} — {a.TypeDescription}, {FileTypeDetector.FormatSize(a.Size)} — SHA-256 {a.Sha256}");
                    lp.Format.Font.Size = normal.Font.Size - 1;
                    lp.Format.LeftIndent = Unit.FromMillimeter(4);
                }
            }
            if (i < notes.Count - 1) section.AddPageBreak();
        }

        var renderer = new PdfDocumentRenderer { Document = doc };
        renderer.RenderDocument();
        var pdf = renderer.PdfDocument;

        if (options.IsProtected)
        {
            // AES-256 (PDF 2.0, security handler revision 6). The owner password is random: nobody needs it.
            pdf.SecurityHandler.SetEncryptionToV5();
            pdf.SecuritySettings.UserPassword = options.OpenPassword!;
            pdf.SecuritySettings.OwnerPassword = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24));
            pdf.SecuritySettings.PermitPrint = options.AllowPrint;
            pdf.SecuritySettings.PermitFullQualityPrint = options.AllowPrint;
            pdf.SecuritySettings.PermitExtractContent = options.AllowCopy;
            pdf.SecuritySettings.PermitModifyDocument = false;
            pdf.SecuritySettings.PermitAnnotations = false;
            pdf.SecuritySettings.PermitFormsFill = false;
            pdf.SecuritySettings.PermitAssembleDocument = false;
        }

        int pageCount = pdf.PageCount; // must be read before Save: the document is frozen afterwards
        using var ms = new MemoryStream();
        pdf.Save(ms, closeStream: false);
        return new PdfExportResult(ms.ToArray(), pageCount, notes.Count, imageCount, options.IsProtected, warnings);
    }

    private static string Bookmark(int index) => "note" + index.ToString(CultureInfo.InvariantCulture);

    private static string LocationOf(VaultCatalog catalog, NoteMeta note)
    {
        var parts = new List<string>();
        var nb = catalog.Notebooks.FirstOrDefault(n => n.Id == note.NotebookId);
        Guid? folderId = nb?.FolderId;
        while (nb is not null)
        {
            parts.Insert(0, nb.Name);
            nb = nb.ParentNotebookId is { } pid ? catalog.Notebooks.FirstOrDefault(n => n.Id == pid) : null;
        }
        if (catalog.Folders.FirstOrDefault(f => f.Id == folderId) is { } folder) parts.Insert(0, folder.Name);
        return string.Join(" › ", parts);
    }

    /// <summary>One source line = one paragraph; indentation and tabs are preserved with non-breaking spaces.</summary>
    private static void AddTextLine(Section section, string line)
    {
        var p = section.AddParagraph();
        if (line.Length == 0) return;
        var expanded = line.Replace("\t", "    ", StringComparison.Ordinal);
        int indent = expanded.Length - expanded.TrimStart(' ').Length;
        p.AddText(new string(' ', indent) + expanded[indent..].Replace("  ", "  ", StringComparison.Ordinal));
    }

    private static bool AddImage(Section section, VaultSession session, AttachmentMeta image, Unit textWidth, PdfExportOptions options,
        Func<byte[], byte[]?>? converter, List<string> warnings)
    {
        byte[]? bytes = session.ReadAttachment(image.Id);
        bool native = image.ImageFormat is "PNG" or "JPEG" or "BMP";
        if (!native || !CanDecode(bytes)) bytes = converter?.Invoke(bytes);
        if (bytes is null || !CanDecode(bytes))
        {
            warnings.Add($"Image « {image.FileName} » ({image.ImageFormat ?? "format inconnu"}) non convertible : remplacée par une mention.");
            var missing = section.AddParagraph($"[Image non incluse : {image.FileName}]");
            missing.Format.Font.Italic = true;
            return false;
        }

        var ip = section.AddParagraph();
        ip.Format.Alignment = ParagraphAlignment.Center;
        ip.Format.SpaceBefore = 6;
        ip.Format.KeepWithNext = options.IncludeCaptions && image.Caption.Length > 0;
        var img = ip.AddImage("base64:" + Convert.ToBase64String(bytes));
        img.LockAspectRatio = true;
        img.Width = Unit.FromPoint(textWidth.Point * Math.Clamp(image.DisplayWidthPercent, 10, 100) / 100.0);

        if (options.IncludeCaptions && image.Caption.Length > 0)
        {
            var cp = section.AddParagraph(image.Caption);
            cp.Format.Alignment = ParagraphAlignment.Center;
            cp.Format.Font.Italic = true;
            cp.Format.Font.Size = section.Document!.Styles[StyleNames.Normal]!.Font.Size - 1;
            cp.Format.SpaceAfter = 6;
        }
        return true;
    }

    private static bool CanDecode(byte[] bytes)
    {
        try
        {
            using var ms = new MemoryStream(bytes, writable: false);
            using var x = XImage.FromStream(ms);
            return x.PixelWidth > 0 && x.PixelHeight > 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static void ConfigureFonts()
    {
        lock (s_fontLock)
        {
            if (s_fontsConfigured) return;
            // The cross-platform build of PDFsharp must be told to read the fonts installed in Windows.
            if (OperatingSystem.IsWindows()) GlobalFontSettings.UseWindowsFontsUnderWindows = true;
            else if (OperatingSystem.IsMacOS()) GlobalFontSettings.FontResolver = new FileFontResolver(MacFontDirectories);
            else if (OperatingSystem.IsLinux()) GlobalFontSettings.FontResolver = new LinuxFontResolver();
            s_fontsConfigured = true;
        }
    }
}
