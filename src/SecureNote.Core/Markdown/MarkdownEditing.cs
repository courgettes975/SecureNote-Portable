using System.Text;

namespace SecureNote.Core.Markdown;

/// <summary>A replacement to apply to the document, and where the selection should be afterwards.</summary>
public readonly record struct TextEdit(int Start, int Length, string Replacement, int SelectionStart, int SelectionLength)
{
    public string ApplyTo(string text) => string.Concat(text.AsSpan(0, Start), Replacement, text.AsSpan(Start + Length));
}

public enum LinePrefix
{
    Bullet,
    Numbered,
    Task,
    Quote,
}

/// <summary>
/// Formatting commands of the rich-note editor as pure functions on the note text: each takes the text and the
/// selection and returns the edit to apply (or null when there is nothing to do). They never touch the UI, so they
/// are tested directly.
/// </summary>
public static class MarkdownEditing
{
    // ───────────────────────── inline: bold, italic, strike, code ─────────────────────────

    /// <summary>
    /// Toggles <paramref name="marker"/> (<c>**</c>, <c>*</c>, <c>~~</c> or a backtick) around the selection, or around the
    /// word at the caret; with nothing to wrap, inserts an empty pair with the caret inside. A selection over several
    /// lines is formatted line by line. Bold and italic combine (<c>***x***</c>) and toggle independently.
    /// </summary>
    public static TextEdit? ToggleInline(string text, int selStart, int selLength, string marker)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentException.ThrowIfNullOrEmpty(marker);
        (selStart, selLength) = Clamp(text, selStart, selLength);
        if (selLength == 0)
        {
            var (ws, we) = WordAt(text, selStart);
            if (we <= ws) return new TextEdit(selStart, 0, marker + marker, selStart + marker.Length, 0);
            selStart = ws;
            selLength = we - ws;
        }
        int selEnd = selStart + selLength;
        var edits = new List<TextEdit>();
        foreach (var (ls, ll, _) in MarkdownParser.SplitLines(text))
        {
            int a = Math.Max(selStart, ls), b = Math.Min(selEnd, ls + ll);
            if (a < b && ToggleSegment(text, a, b, marker) is { } edit) edits.Add(edit);
        }
        if (edits.Count == 0) return null;
        if (edits.Count == 1) return edits[0];

        int from = edits.Min(e => e.Start), to = edits.Max(e => e.Start + e.Length);
        var region = new StringBuilder(text.Substring(from, to - from));
        foreach (var e in edits.OrderByDescending(e => e.Start))
            region.Remove(e.Start - from, e.Length).Insert(e.Start - from, e.Replacement);
        return new TextEdit(from, to - from, region.ToString(), from, region.Length);
    }

    private static TextEdit? ToggleSegment(string t, int a, int b, string marker)
    {
        while (a < b && char.IsWhiteSpace(t[a])) a++;
        while (b > a && char.IsWhiteSpace(t[b - 1])) b--;
        if (a >= b) return null;
        int m = marker.Length;
        bool present, outside;

        if (marker[0] == '*')
        {
            // Count asterisks around (or at the ends of) the selection: 1 = italic, 2 = bold, 3 = both.
            int k = Math.Min(Math.Min(RunBefore(t, a, '*', 0), RunAfter(t, b, '*', t.Length)), 3);
            outside = k > 0;
            if (!outside)
            {
                k = Math.Min(Math.Min(RunAfter(t, a, '*', b), RunBefore(t, b, '*', a)), 3);
                if (k > 0 && (b - a <= 2 * k || t.IndexOf('*', a + k, b - a - 2 * k) >= 0)) k = 0;
            }
            present = m == 1 ? k is 1 or 3 : k >= 2;
        }
        else
        {
            outside = a >= m && b + m <= t.Length
                      && string.CompareOrdinal(t, a - m, marker, 0, m) == 0 && string.CompareOrdinal(t, b, marker, 0, m) == 0;
            bool inside = b - a > 2 * m && string.CompareOrdinal(t, a, marker, 0, m) == 0 && string.CompareOrdinal(t, b - m, marker, 0, m) == 0;
            present = outside || inside;
        }

        if (!present)
        {
            return new TextEdit(a, b - a, string.Concat(marker, t.AsSpan(a, b - a), marker), a + m, b - a);
        }
        return outside
            ? new TextEdit(a - m, b - a + 2 * m, t.Substring(a, b - a), a - m, b - a)
            : new TextEdit(a, b - a, t.Substring(a + m, b - a - 2 * m), a, b - a - 2 * m);
    }

    // ───────────────────────── lines: lists, quote, heading, indent ─────────────────────────

    /// <summary>
    /// Applies (or, when every selected line already has it, removes) a list or quote prefix on the selected lines.
    /// An existing prefix of another kind is replaced. Table rows and code blocks are left alone.
    /// </summary>
    public static TextEdit? ToggleLinePrefix(string text, int selStart, int selLength, LinePrefix kind)
    {
        ArgumentNullException.ThrowIfNull(text);
        (selStart, selLength) = Clamp(text, selStart, selLength);
        var doc = MarkdownParser.Parse(text);
        var raw = MarkdownParser.SplitLines(text);
        var (first, last) = LineRange(doc, selStart, selLength);

        var wanted = kind switch { LinePrefix.Bullet => LineKind.Bullet, LinePrefix.Numbered => LineKind.Numbered, LinePrefix.Task => LineKind.Task, _ => LineKind.Quote };
        bool keepIndent = kind != LinePrefix.Quote;
        var targets = Enumerable.Range(first, last - first + 1)
            .Where(i => IsEditable(doc.Lines[i].Kind) && (doc.Lines[i].Kind != LineKind.Blank || first == last))
            .ToList();
        if (targets.Count == 0) return null;
        bool remove = targets.All(i => doc.Lines[i].Kind == wanted);

        var sb = new StringBuilder();
        int counter = 1;
        for (int i = first; i <= last; i++)
        {
            var line = doc.LineText(i);
            var info = doc.Lines[i];
            string newLine = line;
            if (targets.Contains(i))
            {
                bool prefixed = info.Kind is LineKind.Bullet or LineKind.Numbered or LineKind.Task or LineKind.Quote or LineKind.Heading;
                string content = prefixed ? line[info.ContentStart..] : line.TrimStart();
                string indent = keepIndent ? LeadingWhitespace(info.Kind is LineKind.Bullet or LineKind.Numbered or LineKind.Task or LineKind.Text ? line : "") : "";
                string prefix = remove ? "" : kind switch
                {
                    LinePrefix.Bullet => "- ",
                    LinePrefix.Numbered => $"{counter++}. ",
                    LinePrefix.Task => "- [ ] ",
                    _ => "> ",
                };
                newLine = indent + prefix + content;
            }
            sb.Append(newLine);
            if (i < last) sb.Append(text, raw[i].Start + raw[i].Length, raw[i].Terminator);
        }
        int start = raw[first].Start;
        int length = raw[last].Start + raw[last].Length - start;
        var replacement = sb.ToString();
        bool caretOnly = selLength == 0 && first == last;
        return new TextEdit(start, length, replacement, caretOnly ? start + replacement.Length : start, caretOnly ? 0 : replacement.Length);
    }

    /// <summary>Sets the heading level (1 to 6) of the caret line; the same level again, or 0, removes the heading.</summary>
    public static TextEdit? SetHeading(string text, int caret, int level)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (level is < 0 or > 6) throw new ArgumentOutOfRangeException(nameof(level));
        var doc = MarkdownParser.Parse(text);
        int li = doc.LineAt(Math.Clamp(caret, 0, text.Length));
        var info = doc.Lines[li];
        if (!IsEditable(info.Kind) || info.Kind == LineKind.Rule) return null;
        var line = doc.LineText(li);
        bool prefixed = info.Kind is LineKind.Bullet or LineKind.Numbered or LineKind.Task or LineKind.Quote or LineKind.Heading;
        string content = prefixed ? line[info.ContentStart..] : line.TrimStart();
        bool same = info.Kind == LineKind.Heading && info.Level == level;
        string newLine = level == 0 || same ? content : new string('#', level) + " " + content;
        return new TextEdit(info.Start, info.Length, newLine, info.Start + newLine.Length, 0);
    }

    /// <summary>Adds (<paramref name="delta"/> &gt; 0) or removes two spaces of indentation on the selected lines (nested lists).</summary>
    public static TextEdit? Indent(string text, int selStart, int selLength, int delta)
    {
        ArgumentNullException.ThrowIfNull(text);
        (selStart, selLength) = Clamp(text, selStart, selLength);
        var doc = MarkdownParser.Parse(text);
        var raw = MarkdownParser.SplitLines(text);
        var (first, last) = LineRange(doc, selStart, selLength);
        var sb = new StringBuilder();
        bool changed = false;
        for (int i = first; i <= last; i++)
        {
            var line = doc.LineText(i);
            string newLine = line;
            if (delta > 0 && line.Trim().Length > 0) newLine = "  " + line;
            else if (delta < 0)
            {
                if (line.StartsWith('\t')) newLine = line[1..];
                else if (line.StartsWith("  ", StringComparison.Ordinal)) newLine = line[2..];
                else if (line.StartsWith(' ')) newLine = line[1..];
            }
            changed |= newLine != line;
            sb.Append(newLine);
            if (i < last) sb.Append(text, raw[i].Start + raw[i].Length, raw[i].Terminator);
        }
        if (!changed) return null;
        int start = raw[first].Start, length = raw[last].Start + raw[last].Length - start;
        return new TextEdit(start, length, sb.ToString(), start, sb.Length);
    }

    /// <summary>Removes the Markdown syntax (prefixes and inline markers) from the selected lines. Tables, code and rules are kept.</summary>
    public static TextEdit? ClearFormatting(string text, int selStart, int selLength)
    {
        ArgumentNullException.ThrowIfNull(text);
        (selStart, selLength) = Clamp(text, selStart, selLength);
        var doc = MarkdownParser.Parse(text);
        var raw = MarkdownParser.SplitLines(text);
        var (first, last) = LineRange(doc, selStart, selLength);
        var sb = new StringBuilder();
        bool changed = false;
        for (int i = first; i <= last; i++)
        {
            var line = doc.LineText(i);
            var info = doc.Lines[i];
            string newLine = line;
            if (IsEditable(info.Kind) && info.Kind != LineKind.Rule && info.Kind != LineKind.Blank)
            {
                bool prefixed = info.Kind is LineKind.Bullet or LineKind.Numbered or LineKind.Task or LineKind.Quote or LineKind.Heading;
                newLine = InlineMarkdown.StripMarkers(prefixed ? line[info.ContentStart..] : line);
            }
            changed |= newLine != line;
            sb.Append(newLine);
            if (i < last) sb.Append(text, raw[i].Start + raw[i].Length, raw[i].Terminator);
        }
        if (!changed) return null;
        int start = raw[first].Start, length = raw[last].Start + raw[last].Length - start;
        return new TextEdit(start, length, sb.ToString(), start, sb.Length);
    }

    // ───────────────────────── blocks: rule, generic insertion ─────────────────────────

    /// <summary>Inserts a horizontal rule after the caret line, with a blank line on each side.</summary>
    public static TextEdit InsertRule(string text, int caret, string eol) => InsertBlockAfterLine(text, caret, ["---"], eol, 3, 0);

    /// <summary>
    /// Inserts <paramref name="blockLines"/> as a separate block after the caret line (on the caret line itself when it is
    /// blank), making sure a blank line separates it from the text before and after. The selection is placed at
    /// <paramref name="selOffset"/> inside the block.
    /// </summary>
    public static TextEdit InsertBlockAfterLine(string text, int caret, IReadOnlyList<string> blockLines, string eol, int selOffset, int selLength)
    {
        ArgumentNullException.ThrowIfNull(text);
        var raw = MarkdownParser.SplitLines(text);
        int li = 0;
        caret = Math.Clamp(caret, 0, text.Length);
        for (int i = 0; i < raw.Count; i++)
        {
            li = i;
            if (caret <= raw[i].Start + raw[i].Length) break;
        }
        bool IsBlank(int i) => text.AsSpan(raw[i].Start, raw[i].Length).Trim().Length == 0;
        bool lineBlank = IsBlank(li);
        bool prevNonBlank = li > 0 && !IsBlank(li - 1);
        bool nextNonBlank = li + 1 < raw.Count && !IsBlank(li + 1);
        var block = string.Join(eol, blockLines);

        int start;
        string prefix, replacement;
        if (lineBlank)
        {
            start = raw[li].Start;
            prefix = prevNonBlank ? eol : "";
            replacement = prefix + block + (nextNonBlank ? eol : "");
        }
        else
        {
            start = raw[li].Start + raw[li].Length;
            prefix = eol + eol;
            replacement = prefix + block + (nextNonBlank ? eol : "");
        }
        return new TextEdit(start, 0, replacement, start + prefix.Length + Math.Max(0, selOffset), selLength);
    }

    // ───────────────────────── helpers ─────────────────────────

    private static bool IsEditable(LineKind kind) =>
        kind is not (LineKind.TableHeader or LineKind.TableSeparator or LineKind.TableRow or LineKind.Code or LineKind.Fence);

    private static (int Start, int Length) Clamp(string text, int start, int length)
    {
        start = Math.Clamp(start, 0, text.Length);
        length = Math.Clamp(length, 0, text.Length - start);
        return (start, length);
    }

    /// <summary>First and last line touched by a selection (a selection ending exactly at the start of a line does not include it).</summary>
    private static (int First, int Last) LineRange(MdDocument doc, int selStart, int selLength)
    {
        int first = doc.LineAt(selStart);
        if (selLength == 0) return (first, first);
        int end = selStart + selLength;
        int last = doc.LineAt(end);
        if (last > first && end == doc.Lines[last].Start) last--;
        return (first, last);
    }

    private static string LeadingWhitespace(string s)
    {
        int i = 0;
        while (i < s.Length && (s[i] == ' ' || s[i] == '\t')) i++;
        return s[..i];
    }

    private static (int Start, int End) WordAt(string text, int pos)
    {
        static bool IsWord(char c) => char.IsLetterOrDigit(c) || c == '_';
        int s = pos, e = pos;
        while (s > 0 && IsWord(text[s - 1])) s--;
        while (e < text.Length && IsWord(text[e])) e++;
        return (s, e);
    }

    private static int RunBefore(string t, int pos, char c, int low)
    {
        int n = 0;
        while (pos - 1 - n >= low && t[pos - 1 - n] == c) n++;
        return n;
    }

    private static int RunAfter(string t, int pos, char c, int high)
    {
        int n = 0;
        while (pos + n < high && t[pos + n] == c) n++;
        return n;
    }
}
