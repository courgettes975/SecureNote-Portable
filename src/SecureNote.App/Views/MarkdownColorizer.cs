using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using SecureNote.Core.Markdown;

namespace SecureNote.App.Views;

/// <summary>
/// Shows the Markdown formatting of a rich note while it is edited: bold, italic, strike-through, code, larger
/// headings, coloured list markers, quotes, code blocks and tables. The syntax characters stay in the text (dimmed),
/// so what is stored is exactly what is typed. Only the way the text is drawn changes.
/// </summary>
public sealed class MarkdownColorizer : DocumentColorizingTransformer
{
    private static readonly IBrush Dim = new SolidColorBrush(Color.FromRgb(0x8A, 0x8F, 0x98));
    private static readonly IBrush Accent = new SolidColorBrush(Color.FromRgb(0x3B, 0x82, 0xC4));
    private static readonly IBrush CodeBackground = new SolidColorBrush(Color.FromArgb(0x30, 0x80, 0x80, 0x80));
    private static readonly FontFamily Mono = new("Consolas, Cascadia Mono, Courier New");
    private static readonly double[] HeadingScale = [1.8, 1.5, 1.3, 1.15, 1.08, 1.0];

    private MdDocument? _doc;

    /// <summary>Off for plain-text notes: they are drawn exactly as written.</summary>
    public bool Enabled { get; set; }

    /// <summary>Forgets the parsed document; call after every text change.</summary>
    public void Invalidate() => _doc = null;

    /// <summary>The syntax characters of a line that the rich display hides or replaces (empty when it is off or for the caret line).</summary>
    internal IReadOnlyList<RichMarker> MarkersFor(DocumentLine line, string documentText)
    {
        if (!Enabled || !HideMarkers || line.LineNumber == CaretLine) return [];
        int index = line.LineNumber - 1;
        var doc = _doc ??= MarkdownParser.Parse(documentText);
        if (!Matches(doc, index, line))
        {
            doc = _doc = MarkdownParser.Parse(documentText);
            if (!Matches(doc, index, line)) return [];
        }
        return RichMarkers.ForLine(doc.LineText(index), doc.Lines[index]);
    }

    /// <summary>Rich display: hide Markdown markers on every line except the one holding the caret.</summary>
    public bool HideMarkers { get; set; } = true;

    /// <summary>Line (1-based) holding the caret; its markers stay visible so it can be edited.</summary>
    public int CaretLine { get; set; }

    protected override void ColorizeLine(DocumentLine line)
    {
        if (!Enabled) return;
        int index = line.LineNumber - 1;
        var doc = _doc ??= MarkdownParser.Parse(CurrentContext.Document.Text);
        if (!Matches(doc, index, line))
        {
            // The cache is older than the document: parse again once.
            doc = _doc = MarkdownParser.Parse(CurrentContext.Document.Text);
            if (!Matches(doc, index, line)) return;
        }

        var info = doc.Lines[index];
        var text = doc.LineText(index);
        int abs = line.Offset;
        int contentAbs = abs + info.ContentStart;
        string content = text[info.ContentStart..];

        switch (info.Kind)
        {
            case LineKind.Heading:
            {
                double scale = HeadingScale[Math.Clamp(info.Level, 1, 6) - 1];
                Range(contentAbs, content.Length, p => { Font(p, bold: true); p.SetFontRenderingEmSize(p.FontRenderingEmSize * scale); });
                Range(abs, info.ContentStart, p => p.SetForegroundBrush(Dim));
                Inline(contentAbs, content);
                break;
            }
            case LineKind.Bullet:
            case LineKind.Numbered:
            case LineKind.Task:
                Range(abs, info.ContentStart, p => { p.SetForegroundBrush(Accent); Font(p, bold: true); });
                if (info.Kind == LineKind.Task && info.Checked)
                    Range(contentAbs, content.Length, p => { p.SetForegroundBrush(Dim); p.SetTextDecorations(TextDecorations.Strikethrough); });
                Inline(contentAbs, content);
                break;
            case LineKind.Quote:
                Range(abs, info.ContentStart, p => p.SetForegroundBrush(Dim));
                Range(contentAbs, content.Length, p => { p.SetForegroundBrush(Dim); Font(p, italic: true); });
                Inline(contentAbs, content);
                break;
            case LineKind.Rule:
            case LineKind.Fence:
                Range(abs, text.Length, p => { p.SetForegroundBrush(Dim); if (info.Kind == LineKind.Fence) Font(p, family: Mono); });
                break;
            case LineKind.Code:
                Range(abs, text.Length, p => { Font(p, family: Mono); p.SetBackgroundBrush(CodeBackground); });
                break;
            case LineKind.TableSeparator:
                Range(abs, text.Length, p => p.SetForegroundBrush(Dim));
                break;
            case LineKind.TableHeader:
            case LineKind.TableRow:
                if (info.Kind == LineKind.TableHeader) Range(abs, text.Length, p => Font(p, bold: true));
                TableCells(abs, text);
                break;
            case LineKind.Text:
                Inline(abs, text);
                break;
        }
    }

    private static bool Matches(MdDocument doc, int index, DocumentLine line) =>
        index >= 0 && index < doc.Lines.Count && doc.Lines[index].Start == line.Offset && doc.Lines[index].Length == line.Length;

    /// <summary>Styles each cell on its own (so an asterisk in one cell never pairs with one in the next) and dims the pipes.</summary>
    private void TableCells(int abs, string text)
    {
        int cellStart = 0;
        for (int i = 0; i <= text.Length; i++)
        {
            if (i < text.Length && text[i] == '\\') { i++; continue; }
            if (i < text.Length && text[i] != '|') continue;
            if (i > cellStart) Inline(abs + cellStart, text.Substring(cellStart, i - cellStart));
            if (i < text.Length) Range(abs + i, 1, p => p.SetForegroundBrush(Dim));
            cellStart = i + 1;
        }
    }

    /// <summary>Applies bold, italic, strike-through and code styles to a stretch of text, and dims the markers.</summary>
    private void Inline(int abs, string content)
    {
        foreach (var run in InlineMarkdown.Parse(content))
        {
            int start = abs + run.Start;
            if (run.IsMarker)
            {
                Range(start, run.Length, p => p.SetForegroundBrush(Dim));
                continue;
            }
            if (run.Style == InlineStyle.None) continue;
            var style = run.Style;
            Range(start, run.Length, p =>
            {
                Font(p, bold: style.HasFlag(InlineStyle.Bold), italic: style.HasFlag(InlineStyle.Italic), family: style.HasFlag(InlineStyle.Code) ? Mono : null);
                if (style.HasFlag(InlineStyle.Strike)) p.SetTextDecorations(TextDecorations.Strikethrough);
                if (style.HasFlag(InlineStyle.Code)) p.SetBackgroundBrush(CodeBackground);
            });
        }
    }

    private void Range(int absoluteStart, int length, Action<VisualLineElementTextRunProperties> change)
    {
        if (length <= 0) return;
        ChangeLinePart(absoluteStart, absoluteStart + length, element => change(element.TextRunProperties));
    }

    /// <summary>Adds styles to the typeface already in use (a bold heading can still hold italic words).</summary>
    private static void Font(VisualLineElementTextRunProperties p, bool bold = false, bool italic = false, FontFamily? family = null)
    {
        var tf = p.Typeface;
        p.SetTypeface(new Typeface(family ?? tf.FontFamily, italic ? FontStyle.Italic : tf.Style, bold ? FontWeight.Bold : tf.Weight, tf.Stretch));
    }
}
