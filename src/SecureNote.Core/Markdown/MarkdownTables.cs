using System.Globalization;
using System.Text;

namespace SecureNote.Core.Markdown;

public enum TableOp
{
    Format,
    AddRow,
    AddColumn,
    DeleteRow,
    DeleteColumn,
    AlignLeft,
    AlignCenter,
    AlignRight,
}

/// <summary>Creation, alignment and editing of Markdown pipe tables, as pure functions on the note text.</summary>
public static class MarkdownTables
{
    public const int MaxColumns = 20;
    public const int MaxRows = 200;

    /// <summary>Width in monospace cells: wide East Asian characters and emoji count 2, combining marks 0.</summary>
    public static int DisplayWidth(string s)
    {
        ArgumentNullException.ThrowIfNull(s);
        int w = 0;
        foreach (var r in s.EnumerateRunes())
        {
            var cat = Rune.GetUnicodeCategory(r);
            if (cat is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.Format) continue;
            int v = r.Value;
            bool wide = v is (>= 0x1100 and <= 0x115F) or (>= 0x2E80 and <= 0xA4CF) or (>= 0xAC00 and <= 0xD7A3)
                or (>= 0xF900 and <= 0xFAFF) or (>= 0xFE30 and <= 0xFE6F) or (>= 0xFF00 and <= 0xFF60) or (>= 0xFFE0 and <= 0xFFE6)
                or (>= 0x1F300 and <= 0x1FAFF) or (>= 0x20000 and <= 0x3FFFD);
            w += wide ? 2 : 1;
        }
        return w;
    }

    /// <summary>A new table: a header "Colonne 1…n" and <paramref name="bodyRows"/> empty rows.</summary>
    public static MdTableModel New(int columns, int bodyRows)
    {
        columns = Math.Clamp(columns, 1, MaxColumns);
        bodyRows = Math.Clamp(bodyRows, 0, MaxRows);
        var header = Enumerable.Range(1, columns).Select(i => $"Colonne {i}").ToList();
        var align = Enumerable.Repeat(ColumnAlign.None, columns).ToList();
        var rows = Enumerable.Range(0, bodyRows).Select(_ => (IReadOnlyList<string>)Enumerable.Repeat("", columns).ToList()).ToList();
        return new MdTableModel(header, align, rows);
    }

    /// <summary>The table as aligned source lines: header, separator, then the body rows.</summary>
    public static IReadOnlyList<string> RenderLines(MdTableModel t, out IReadOnlyList<int> columnWidths)
    {
        ArgumentNullException.ThrowIfNull(t);
        int cols = t.Columns;
        var align = Align(t);
        var widths = new int[cols];
        for (int c = 0; c < cols; c++)
        {
            widths[c] = Math.Max(3, DisplayWidth(t.Header[c]));
            foreach (var row in t.Rows) widths[c] = Math.Max(widths[c], DisplayWidth(row[c]));
        }
        columnWidths = widths;

        string Pad(string cell, int c)
        {
            int gap = widths[c] - DisplayWidth(cell);
            return align[c] switch
            {
                ColumnAlign.Right => new string(' ', gap) + cell,
                ColumnAlign.Center => new string(' ', gap / 2) + cell + new string(' ', gap - gap / 2),
                _ => cell + new string(' ', gap),
            };
        }
        string Line(IEnumerable<string> cells) => "| " + string.Join(" | ", cells.Select((cell, c) => Pad(cell, c))) + " |";

        var lines = new List<string> { Line(t.Header) };
        lines.Add("| " + string.Join(" | ", Enumerable.Range(0, cols).Select(c => align[c] switch
        {
            ColumnAlign.Left => ":" + new string('-', widths[c] - 1),
            ColumnAlign.Right => new string('-', widths[c] - 1) + ":",
            ColumnAlign.Center => ":" + new string('-', widths[c] - 2) + ":",
            _ => new string('-', widths[c]),
        })) + " |");
        foreach (var row in t.Rows) lines.Add(Line(row));
        return lines;
    }

    /// <summary>Inserts a new table after the caret line. The header text of the first column is selected so it can be typed over.</summary>
    public static TextEdit InsertNew(string text, int caret, int columns, int bodyRows, string eol)
    {
        var model = New(columns, bodyRows);
        var lines = RenderLines(model, out _);
        return MarkdownEditing.InsertBlockAfterLine(text, caret, lines, eol, 2, model.Header[0].Length);
    }

    /// <summary>
    /// Applies <paramref name="op"/> to the table that contains the caret and rewrites it aligned. Returns null with an
    /// explanation in <paramref name="error"/> when the caret is not in a table or the operation is not allowed.
    /// </summary>
    public static TextEdit? Apply(string text, int caret, TableOp op, string eol, out string? error)
    {
        ArgumentNullException.ThrowIfNull(text);
        error = null;
        caret = Math.Clamp(caret, 0, text.Length);
        var doc = MarkdownParser.Parse(text);
        int li = doc.LineAt(caret);
        var block = doc.Blocks.OfType<MdTableBlock>().FirstOrDefault(b => li >= b.FirstLine && li <= b.LastLine);
        if (block is null)
        {
            error = "Placez le curseur dans un tableau.";
            return null;
        }

        var t = block.Table;
        int row = li - block.FirstLine;        // 0 = header, 1 = separator, 2… = body
        int bodyRow = row - 2;
        int col = ColumnAt(doc.LineText(li), caret - doc.Lines[li].Start, t.Columns);
        var header = t.Header.ToList();
        var align = Align(t).ToList();
        var rows = t.Rows.Select(r => r.ToList()).ToList();
        int focusLine = row, focusCol = col;

        switch (op)
        {
            case TableOp.Format:
                break;
            case TableOp.AddRow:
            {
                int at = Math.Clamp(bodyRow + 1, 0, rows.Count);
                if (rows.Count >= MaxRows) { error = $"Un tableau est limité à {MaxRows} lignes."; return null; }
                rows.Insert(at, Enumerable.Repeat("", t.Columns).ToList());
                focusLine = at + 2;
                focusCol = 0;
                break;
            }
            case TableOp.AddColumn:
                if (t.Columns >= MaxColumns) { error = $"Un tableau est limité à {MaxColumns} colonnes."; return null; }
                header.Insert(col + 1, $"Colonne {t.Columns + 1}");
                align.Insert(col + 1, ColumnAlign.None);
                foreach (var r in rows) r.Insert(col + 1, "");
                focusCol = col + 1;
                break;
            case TableOp.DeleteRow:
                if (bodyRow < 0) { error = "La ligne d'en-tête ne peut pas être supprimée (supprimez plutôt le tableau)."; return null; }
                rows.RemoveAt(bodyRow);
                focusLine = rows.Count == 0 ? 0 : Math.Min(bodyRow, rows.Count - 1) + 2;
                break;
            case TableOp.DeleteColumn:
                if (t.Columns <= 1) { error = "Un tableau doit garder au moins une colonne."; return null; }
                header.RemoveAt(col);
                align.RemoveAt(col);
                foreach (var r in rows) r.RemoveAt(col);
                focusCol = Math.Min(col, header.Count - 1);
                break;
            case TableOp.AlignLeft: align[col] = ColumnAlign.Left; break;
            case TableOp.AlignCenter: align[col] = ColumnAlign.Center; break;
            case TableOp.AlignRight: align[col] = ColumnAlign.Right; break;
        }

        var model = new MdTableModel(header, align, rows.Select(r => (IReadOnlyList<string>)r).ToList());
        var lines = RenderLines(model, out var widths);
        var replacement = string.Join(eol, lines);
        int start = doc.Lines[block.FirstLine].Start;
        int length = doc.Lines[block.LastLine].End - start;

        int selStart = start;
        for (int i = 0; i < focusLine && i < lines.Count; i++) selStart += lines[i].Length + eol.Length;
        selStart += 2;
        for (int c = 0; c < focusCol; c++) selStart += widths[c] + 3;
        return new TextEdit(start, length, replacement, selStart, 0);
    }

    private static List<ColumnAlign> Align(MdTableModel t) =>
        Enumerable.Range(0, t.Columns).Select(i => i < t.Align.Count ? t.Align[i] : ColumnAlign.None).ToList();

    /// <summary>Column of the caret in a table row: the number of unescaped pipes before it, ignoring the leading one.</summary>
    private static int ColumnAt(string line, int charIndex, int columns)
    {
        charIndex = Math.Clamp(charIndex, 0, line.Length);
        int pipes = 0;
        for (int i = 0; i < charIndex; i++)
        {
            if (line[i] == '\\') { i++; continue; }
            if (line[i] == '|') pipes++;
        }
        bool leading = line.TrimStart().StartsWith('|');
        return Math.Clamp(leading ? pipes - 1 : pipes, 0, columns - 1);
    }
}
