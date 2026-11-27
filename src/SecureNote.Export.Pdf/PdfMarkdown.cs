using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using SecureNote.Core.Markdown;

namespace SecureNote.Export.Pdf;

/// <summary>PDF rendering of rich notes: the Markdown subset of the editor (styles, headings, lists, quotes, code, tables).</summary>
public static partial class PdfExporter
{
    private static readonly double[] s_headingScale = [1.8, 1.5, 1.3, 1.15, 1.08, 1.0];
    private const string MonospaceFont = "Courier New";

    /// <summary>
    /// Renders the note's Markdown. Plain lines go through <paramref name="emitTextLine"/> so that image markers keep
    /// working; tables, lists and headings are rendered here.
    /// </summary>
    internal static void RenderMarkdown(Section section, string text, double baseSize, Unit textWidth, Action<string> emitTextLine)
    {
        var doc = MarkdownParser.Parse(text);
        foreach (var block in doc.Blocks)
        {
            switch (block)
            {
                case MdLineBlock line:
                    RenderMarkdownLine(section, line, baseSize, emitTextLine);
                    break;
                case MdCodeBlock code:
                    foreach (var codeLine in code.Lines)
                    {
                        var p = section.AddParagraph();
                        p.Format.Font.Name = MonospaceFont;
                        p.Format.Font.Size = baseSize * 0.9;
                        p.Format.Shading.Color = Color.FromRgb(238, 238, 238);
                        p.Format.SpaceAfter = 0;
                        p.AddText(codeLine.Length == 0 ? " " : codeLine.Replace("\t", "    ", StringComparison.Ordinal));
                    }
                    section.AddParagraph().Format.SpaceAfter = 2;
                    break;
                case MdTableBlock table:
                    RenderMarkdownTable(section, table.Table, baseSize, textWidth);
                    break;
            }
        }
    }

    private static void RenderMarkdownLine(Section section, MdLineBlock block, double baseSize, Action<string> emitTextLine)
    {
        var info = block.Info;
        string content = block.Text[info.ContentStart..];
        switch (info.Kind)
        {
            case LineKind.Blank:
                section.AddParagraph();
                break;
            case LineKind.Text:
                emitTextLine(block.Text);
                break;
            case LineKind.Heading:
            {
                var p = section.AddParagraph();
                p.Format.Font.Size = baseSize * s_headingScale[Math.Clamp(info.Level, 1, 6) - 1];
                p.Format.SpaceBefore = info.Level <= 2 ? 8 : 4;
                p.Format.SpaceAfter = 3;
                p.Format.KeepWithNext = true;
                AddInline(p, content, bold: true);
                break;
            }
            case LineKind.Rule:
            {
                var p = section.AddParagraph(" ");
                p.Format.Font.Size = 2;
                p.Format.Borders.Bottom.Width = 0.75;
                p.Format.Borders.Bottom.Color = Colors.Gray;
                p.Format.SpaceBefore = 4;
                p.Format.SpaceAfter = 6;
                break;
            }
            case LineKind.Quote:
            {
                var p = section.AddParagraph();
                p.Format.LeftIndent = Unit.FromMillimeter(6);
                p.Format.Borders.Left.Width = 2;
                p.Format.Borders.Left.Color = Colors.Gray;
                p.Format.Borders.DistanceFromLeft = Unit.FromMillimeter(2);
                AddInline(p, content, italic: true, color: Colors.Gray);
                break;
            }
            case LineKind.Bullet:
            case LineKind.Numbered:
            case LineKind.Task:
            {
                // Hanging indent: the marker sits in the margin, wrapped lines align with the text.
                double indentMm = 6 + info.Level * 6;
                string marker = info.Kind switch
                {
                    LineKind.Bullet => info.Level % 2 == 0 ? "•" : "-",
                    LineKind.Numbered => info.Number.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".",
                    _ => info.Checked ? "[x]" : "[ ]",
                };
                var p = section.AddParagraph();
                p.Format.LeftIndent = Unit.FromMillimeter(indentMm);
                p.Format.FirstLineIndent = Unit.FromMillimeter(-6);
                p.Format.TabStops.AddTabStop(Unit.FromMillimeter(indentMm));
                p.AddText(marker + "\t");
                bool done = info.Kind == LineKind.Task && info.Checked;
                AddInline(p, content, color: done ? Colors.Gray : null);
                break;
            }
        }
    }

    /// <summary>A line of text of a rich note, with its inline styles.</summary>
    internal static void AddMarkdownText(Section section, string line, double baseSize)
    {
        var p = section.AddParagraph();
        if (line.Length == 0) return;
        var expanded = line.Replace("\t", "    ", StringComparison.Ordinal);
        int indent = expanded.Length - expanded.TrimStart(' ').Length;
        if (indent > 0) p.AddText(new string(' ', indent));
        AddInline(p, expanded[indent..]);
        _ = baseSize;
    }

    /// <summary>
    /// Adds text with its Markdown inline styles. MigraDoc has no strike-through, so struck text is printed in grey.
    /// Only the styles that apply are set, so a bold table header or a grey quote is not overridden.
    /// </summary>
    private static void AddInline(Paragraph paragraph, string markdown, bool bold = false, bool italic = false, Color? color = null)
    {
        foreach (var run in InlineMarkdown.Parse(markdown))
        {
            if (run.IsMarker || run.Length == 0) continue;
            var ft = paragraph.AddFormattedText(markdown.Substring(run.Start, run.Length));
            if (bold || run.Style.HasFlag(InlineStyle.Bold)) ft.Bold = true;
            if (italic || run.Style.HasFlag(InlineStyle.Italic)) ft.Italic = true;
            if (color is { } c) ft.Font.Color = c;
            if (run.Style.HasFlag(InlineStyle.Strike)) ft.Font.Color = Colors.Gray;
            if (run.Style.HasFlag(InlineStyle.Code))
            {
                ft.Font.Name = MonospaceFont;
                ft.Font.Color = Color.FromRgb(90, 40, 40);
            }
        }
    }

    private static void RenderMarkdownTable(Section section, MdTableModel model, double baseSize, Unit textWidth)
    {
        var table = section.AddTable();
        table.Borders.Width = 0.5;
        table.Borders.Color = Colors.Gray;
        table.TopPadding = table.BottomPadding = 2;
        table.LeftPadding = table.RightPadding = 4;
        table.Format.Font.Size = baseSize * 0.95;

        // Column widths follow the length of the content, within reasonable bounds, and fill the text width.
        var weights = Enumerable.Range(0, model.Columns)
            .Select(c => Math.Clamp(model.Rows.Select(r => r[c].Length).Append(model.Header[c].Length).Max(), 5, 40))
            .Select(w => (double)w).ToList();
        double sum = weights.Sum();
        foreach (var w in weights) table.AddColumn(Unit.FromPoint(textWidth.Point * w / sum));

        ParagraphAlignment Align(int c) => (c < model.Align.Count ? model.Align[c] : ColumnAlign.None) switch
        {
            ColumnAlign.Center => ParagraphAlignment.Center,
            ColumnAlign.Right => ParagraphAlignment.Right,
            _ => ParagraphAlignment.Left,
        };

        var header = table.AddRow();
        header.HeadingFormat = true;
        header.Shading.Color = Color.FromRgb(228, 228, 228);
        for (int c = 0; c < model.Columns; c++)
        {
            var p = header.Cells[c].AddParagraph();
            p.Format.Alignment = Align(c);
            AddInline(p, model.Header[c], bold: true);
        }
        foreach (var rowCells in model.Rows)
        {
            var row = table.AddRow();
            for (int c = 0; c < model.Columns; c++)
            {
                var p = row.Cells[c].AddParagraph();
                p.Format.Alignment = Align(c);
                AddInline(p, rowCells[c]);
            }
        }
        section.AddParagraph().Format.SpaceAfter = 4;
    }
}
