using System.Text.RegularExpressions;

namespace SecureNote.Core.Markdown;

public enum LineKind
{
    Text,
    Blank,
    Heading,
    Bullet,
    Numbered,
    Task,
    Quote,
    Rule,
    Fence,
    Code,
    TableHeader,
    TableSeparator,
    TableRow,
}

public enum ColumnAlign
{
    None,
    Left,
    Center,
    Right,
}

/// <summary>
/// Classification of one source line. <see cref="Start"/> is the offset of the line in the document,
/// <see cref="Length"/> excludes the line terminator, <see cref="ContentStart"/> is relative to the line and points
/// after the syntax prefix ("## ", "- ", "1. ", "> ", "- [ ] ").
/// </summary>
public sealed record LineInfo(int Start, int Length, LineKind Kind, int Level, int ContentStart, bool Checked, int Number)
{
    public int End => Start + Length;
}

public sealed record MdTableModel(IReadOnlyList<string> Header, IReadOnlyList<ColumnAlign> Align, IReadOnlyList<IReadOnlyList<string>> Rows)
{
    public int Columns => Header.Count;
}

public abstract record MdBlock(int FirstLine, int LastLine);

/// <summary>A single line that is not part of a table or a code block.</summary>
public sealed record MdLineBlock(int FirstLine, LineInfo Info, string Text) : MdBlock(FirstLine, FirstLine);

public sealed record MdCodeBlock(int FirstLine, int LastLine, IReadOnlyList<string> Lines) : MdBlock(FirstLine, LastLine);

public sealed record MdTableBlock(int FirstLine, int LastLine, MdTableModel Table) : MdBlock(FirstLine, LastLine);

public sealed class MdDocument
{
    internal MdDocument(string text, IReadOnlyList<LineInfo> lines, IReadOnlyList<MdBlock> blocks)
    {
        Text = text;
        Lines = lines;
        Blocks = blocks;
    }

    public string Text { get; }
    /// <summary>One entry per source line (a final empty line when the text ends with a line break).</summary>
    public IReadOnlyList<LineInfo> Lines { get; }
    public IReadOnlyList<MdBlock> Blocks { get; }

    public string LineText(int line) => Text.Substring(Lines[line].Start, Lines[line].Length);

    /// <summary>Index of the line that contains <paramref name="offset"/>.</summary>
    public int LineAt(int offset)
    {
        for (int i = 0; i < Lines.Count; i++)
        {
            if (offset <= Lines[i].End) return i;
        }
        return Lines.Count - 1;
    }
}

/// <summary>
/// Markdown subset used by rich notes: headings (#, ##, ###…), bullet / numbered / task lists, block quotes, horizontal
/// rules, fenced code blocks and pipe tables. Everything else is plain text, so a note stays readable as raw text.
/// </summary>
public static partial class MarkdownParser
{
    private static readonly Regex s_heading = new(@"^ {0,3}(#{1,6})[ \t]+", RegexOptions.CultureInvariant);
    private static readonly Regex s_rule = new(@"^ {0,3}(?:(?:-[ \t]*){3,}|(?:\*[ \t]*){3,}|(?:_[ \t]*){3,})$", RegexOptions.CultureInvariant);
    private static readonly Regex s_task = new(@"^(?<i>[ \t]*)[-*+][ \t]+\[(?<c>[ xX])\][ \t]+", RegexOptions.CultureInvariant);
    private static readonly Regex s_bullet = new(@"^(?<i>[ \t]*)[-*+][ \t]+", RegexOptions.CultureInvariant);
    private static readonly Regex s_numbered = new(@"^(?<i>[ \t]*)(?<n>\d{1,9})[.)][ \t]+", RegexOptions.CultureInvariant);
    private static readonly Regex s_quote = new(@"^ {0,3}>[ \t]?", RegexOptions.CultureInvariant);
    private static readonly Regex s_separator = new(@"^\|?[ \t]*:?-+:?[ \t]*(\|[ \t]*:?-+:?[ \t]*)*\|?$", RegexOptions.CultureInvariant);

    /// <summary>Splits on CRLF, LF or lone CR. Always returns at least one line; a trailing break yields a final empty line.</summary>
    public static IReadOnlyList<(int Start, int Length, int Terminator)> SplitLines(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var lines = new List<(int, int, int)>();
        int start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c != '\r' && c != '\n') continue;
            int term = c == '\r' && i + 1 < text.Length && text[i + 1] == '\n' ? 2 : 1;
            lines.Add((start, i - start, term));
            i += term - 1;
            start = i + 1;
        }
        lines.Add((start, text.Length - start, 0));
        return lines;
    }

    public static MdDocument Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var raw = SplitLines(text);
        int n = raw.Count;
        var lines = new LineInfo?[n];
        var blocks = new List<MdBlock>();
        string Line(int i) => text.Substring(raw[i].Start, raw[i].Length);

        bool inCode = false;
        int codeStart = 0;
        var codeLines = new List<string>();

        for (int i = 0; i < n; i++)
        {
            var (start, length, _) = raw[i];
            var line = Line(i);

            if (IsFence(line))
            {
                lines[i] = new LineInfo(start, length, LineKind.Fence, 0, length, false, 0);
                if (!inCode)
                {
                    inCode = true;
                    codeStart = i;
                    codeLines = [];
                }
                else
                {
                    inCode = false;
                    blocks.Add(new MdCodeBlock(codeStart, i, codeLines));
                }
                continue;
            }
            if (inCode)
            {
                lines[i] = new LineInfo(start, length, LineKind.Code, 0, 0, false, 0);
                codeLines.Add(line);
                continue;
            }

            if (line.Contains('|', StringComparison.Ordinal) && i + 1 < n && IsSeparator(Line(i + 1))
                && SplitRow(line).Count == SplitRow(Line(i + 1)).Count)
            {
                int last = i + 1;
                while (last + 1 < n && Line(last + 1).Contains('|', StringComparison.Ordinal) && Line(last + 1).Trim().Length > 0) last++;
                var model = BuildTable(line, Line(i + 1), Enumerable.Range(i + 2, last - i - 1).Select(Line));
                for (int k = i; k <= last; k++)
                {
                    var kind = k == i ? LineKind.TableHeader : k == i + 1 ? LineKind.TableSeparator : LineKind.TableRow;
                    lines[k] = new LineInfo(raw[k].Start, raw[k].Length, kind, 0, 0, false, 0);
                }
                blocks.Add(new MdTableBlock(i, last, model));
                i = last;
                continue;
            }

            var info = Classify(line, start);
            lines[i] = info;
            blocks.Add(new MdLineBlock(i, info, line));
        }

        if (inCode) blocks.Add(new MdCodeBlock(codeStart, n - 1, codeLines));   // unclosed fence: the rest of the note
        return new MdDocument(text, lines!, blocks);
    }

    /// <summary>Classifies a line on its own (no code-block or table context).</summary>
    public static LineInfo Classify(string line, int start = 0)
    {
        int length = line.Length;
        if (line.Trim().Length == 0) return new LineInfo(start, length, LineKind.Blank, 0, 0, false, 0);
        Match m;
        if ((m = s_heading.Match(line)).Success) return new LineInfo(start, length, LineKind.Heading, m.Groups[1].Length, m.Length, false, 0);
        if (s_rule.IsMatch(line)) return new LineInfo(start, length, LineKind.Rule, 0, length, false, 0);
        if ((m = s_quote.Match(line)).Success) return new LineInfo(start, length, LineKind.Quote, 0, m.Length, false, 0);
        if ((m = s_task.Match(line)).Success)
            return new LineInfo(start, length, LineKind.Task, IndentLevel(m.Groups["i"].Value), m.Length, m.Groups["c"].Value != " ", 0);
        if ((m = s_bullet.Match(line)).Success)
            return new LineInfo(start, length, LineKind.Bullet, IndentLevel(m.Groups["i"].Value), m.Length, false, 0);
        if ((m = s_numbered.Match(line)).Success)
            return new LineInfo(start, length, LineKind.Numbered, IndentLevel(m.Groups["i"].Value), m.Length, false, int.Parse(m.Groups["n"].Value, System.Globalization.CultureInfo.InvariantCulture));
        return new LineInfo(start, length, LineKind.Text, 0, 0, false, 0);
    }

    private static int IndentLevel(string indent)
    {
        int width = indent.Sum(c => c == '\t' ? 4 : 1);
        return Math.Min(width / 2, 6);
    }

    private static bool IsFence(string line) => line.TrimStart(' ').StartsWith("```", StringComparison.Ordinal) && line.Length - line.TrimStart(' ').Length <= 3;

    private static bool IsSeparator(string line)
    {
        var t = line.Trim();
        return t.Contains('|', StringComparison.Ordinal) && s_separator.IsMatch(t);
    }

    /// <summary>
    /// Cells of a table row. The outer pipes are optional; <c>\|</c> is a literal pipe and stays escaped in the
    /// returned text (the inline parser resolves it when displaying).
    /// </summary>
    public static List<string> SplitRow(string line)
    {
        var s = line.Trim();
        if (s.StartsWith('|')) s = s[1..];
        if (s.EndsWith('|') && !EndsWithEscapedPipe(s)) s = s[..^1];
        var cells = new List<string>();
        var current = new System.Text.StringBuilder();
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '\\' && i + 1 < s.Length && s[i + 1] == '|')
            {
                current.Append("\\|");
                i++;
            }
            else if (s[i] == '|')
            {
                cells.Add(current.ToString().Trim());
                current.Clear();
            }
            else
            {
                current.Append(s[i]);
            }
        }
        cells.Add(current.ToString().Trim());
        return cells;
    }

    private static bool EndsWithEscapedPipe(string s)
    {
        int backslashes = 0;
        for (int i = s.Length - 2; i >= 0 && s[i] == '\\'; i--) backslashes++;
        return backslashes % 2 == 1;
    }

    private static MdTableModel BuildTable(string header, string separator, IEnumerable<string> rows)
    {
        var head = SplitRow(header);
        var align = SplitRow(separator).Select(c =>
        {
            bool left = c.StartsWith(':'), right = c.EndsWith(':');
            return left && right ? ColumnAlign.Center : right ? ColumnAlign.Right : left ? ColumnAlign.Left : ColumnAlign.None;
        }).ToList();
        int columns = head.Count;
        var body = rows.Select(r =>
        {
            var cells = SplitRow(r);
            while (cells.Count < columns) cells.Add("");
            return (IReadOnlyList<string>)cells.Take(columns).ToList();
        }).ToList();
        return new MdTableModel(head, align, body);
    }
}
