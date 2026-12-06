using System.Text;

namespace SecureNote.Core.Markdown;

[Flags]
public enum InlineStyle
{
    None = 0,
    Bold = 1,
    Italic = 2,
    Strike = 4,
    Code = 8,
}

/// <summary>
/// A slice of a line. <see cref="IsMarker"/> runs are the syntax characters (<c>**</c>, <c>*</c>, <c>~~</c>, the backticks
/// and the backslash of an escape): the editor dims them, exports drop them. The other runs carry the style to apply.
/// Runs are contiguous and cover the whole text.
/// </summary>
public readonly record struct InlineRun(int Start, int Length, InlineStyle Style, bool IsMarker)
{
    public int End => Start + Length;
}

/// <summary>
/// Inline styles of the supported Markdown subset: <c>**bold**</c>, <c>*italic*</c>, <c>***both***</c>,
/// <c>~~strike~~</c> and <c>`code`</c>; a backslash escapes the next punctuation character.
/// A delimiter opens only before a non-space and closes only after a non-space, so "2 * 3 * 4" stays plain text.
/// Underscore emphasis is deliberately not supported (it triggers on identifiers such as snake_case_name).
/// </summary>
public static class InlineMarkdown
{
    private static readonly (string Marker, InlineStyle Style)[] s_delimiters =
    [
        ("***", InlineStyle.Bold | InlineStyle.Italic),
        ("**", InlineStyle.Bold),
        ("~~", InlineStyle.Strike),
        ("*", InlineStyle.Italic),
    ];

    private const string Escapable = "\\`*_{}[]()#+-.!|~>";

    public static IReadOnlyList<InlineRun> Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var runs = new List<InlineRun>();
        ParseRange(text, 0, text.Length, InlineStyle.None, runs, new ScanBudget(text.Length));
        return runs;
    }

    /// <summary>
    /// Bounds the characters FindClose may examine for one line. Each opener without a closer scans to the end of
    /// the line, so "*a *a *a ..." costs O(n²). Ordinary text never comes near the limit; past it, the remaining
    /// openers are simply treated as plain text instead of freezing the UI thread (audit 2026-12, point 5).
    /// </summary>
    private sealed class ScanBudget(int length)
    {
        public long Left = 1_000_000 + 32L * length;
    }

    /// <summary>The text as a reader sees it: no markers, escapes resolved.</summary>
    public static string StripMarkers(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var sb = new StringBuilder(text.Length);
        foreach (var run in Parse(text))
        {
            if (!run.IsMarker) sb.Append(text, run.Start, run.Length);
        }
        return sb.ToString();
    }

    private static void ParseRange(string t, int start, int end, InlineStyle style, List<InlineRun> runs, ScanBudget budget)
    {
        int textStart = start;
        int i = start;

        void Flush(int to)
        {
            if (to > textStart) runs.Add(new InlineRun(textStart, to - textStart, style, false));
        }

        while (i < end)
        {
            char c = t[i];
            if (c == '\\' && i + 1 < end && Escapable.Contains(t[i + 1], StringComparison.Ordinal))
            {
                Flush(i);
                runs.Add(new InlineRun(i, 1, style, true));
                textStart = i + 1;   // the escaped character is literal text
                i += 2;
                continue;
            }
            if (c == '`')
            {
                int close = i + 1 < end ? t.IndexOf('`', i + 1, end - (i + 1)) : -1;
                if (close > i + 1)
                {
                    Flush(i);
                    runs.Add(new InlineRun(i, 1, style, true));
                    runs.Add(new InlineRun(i + 1, close - i - 1, style | InlineStyle.Code, false));
                    runs.Add(new InlineRun(close, 1, style, true));
                    i = textStart = close + 1;
                    continue;
                }
            }

            bool matched = false;
            foreach (var (marker, add) in s_delimiters)
            {
                if (string.CompareOrdinal(t, i, marker, 0, marker.Length) != 0) continue;
                int innerStart = i + marker.Length;
                if (innerStart >= end || char.IsWhiteSpace(t[innerStart])) continue;
                if (marker == "*" && t[innerStart] == '*') continue;
                int close = FindClose(t, innerStart, end, marker, budget);
                if (close < 0) continue;
                Flush(i);
                runs.Add(new InlineRun(i, marker.Length, style, true));
                ParseRange(t, innerStart, close, style | add, runs, budget);
                runs.Add(new InlineRun(close, marker.Length, style, true));
                i = textStart = close + marker.Length;
                matched = true;
                break;
            }
            if (!matched) i++;
        }
        Flush(end);
    }

    private static int FindClose(string t, int from, int end, string marker, ScanBudget budget)
    {
        if (budget.Left <= 0) return -1;
        for (int j = from; j <= end - marker.Length; j++)
        {
            if (--budget.Left < 0) return -1;
            char c = t[j];
            if (c == '\\') { j++; continue; }
            if (c == '`')
            {
                int k = j + 1 < end ? t.IndexOf('`', j + 1, end - (j + 1)) : -1;
                if (k > j) j = k;   // delimiters inside a code span do not count
                continue;
            }
            if (string.CompareOrdinal(t, j, marker, 0, marker.Length) != 0) continue;
            if (j == from || char.IsWhiteSpace(t[j - 1])) continue;
            if (marker == "*" && ((j + 1 < end && t[j + 1] == '*') || t[j - 1] == '*')) continue;  // part of a bold marker
            return j;
        }
        return -1;
    }
}
