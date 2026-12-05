namespace SecureNote.Core.Markdown;

/// <summary>A stretch of a source line that the rich editor draws differently: hidden, or replaced by a glyph.</summary>
/// <param name="Start">Offset inside the line.</param>
/// <param name="Length">Number of source characters covered (at least 1).</param>
/// <param name="Replacement">What is drawn instead; empty means hidden.</param>
public readonly record struct RichMarker(int Start, int Length, string Replacement)
{
    public int End => Start + Length;
}

/// <summary>
/// Finds the syntax characters of a Markdown line that a rich-text editor hides while the caret is elsewhere:
/// heading hashes, the markers of bold, italic, strike-through and code, and the prefixes of bullets, tasks and quotes
/// (drawn as glyphs). Nothing is ever removed from the text: this only describes how it is displayed.
/// Tables and code blocks keep their source visible, so their columns stay aligned.
/// </summary>
public static class RichMarkers
{
    public const string BulletGlyph = "•";
    public const string TaskOpenGlyph = "☐";
    public const string TaskDoneGlyph = "☑";
    public const string QuoteGlyph = "▎";

    public static IReadOnlyList<RichMarker> ForLine(string lineText, LineInfo info)
    {
        var result = new List<RichMarker>();
        int indent = 0;
        while (indent < lineText.Length && (lineText[indent] == ' ' || lineText[indent] == '\t')) indent++;
        int content = Math.Clamp(info.ContentStart, 0, lineText.Length);

        switch (info.Kind)
        {
            case LineKind.Heading:
                if (content > 0) result.Add(new RichMarker(0, content, ""));
                break;
            case LineKind.Bullet:
                AddPrefix(result, indent, content, BulletGlyph + " ");
                break;
            case LineKind.Task:
                AddPrefix(result, indent, content, (info.Checked ? TaskDoneGlyph : TaskOpenGlyph) + " ");
                break;
            case LineKind.Quote:
                AddPrefix(result, indent, content, QuoteGlyph + " ");
                break;
            case LineKind.Numbered:
                break;
            case LineKind.Text:
                AddInline(result, lineText, 0);
                return result;
            default:
                return result;
        }

        if (info.Kind is LineKind.Heading or LineKind.Bullet or LineKind.Task or LineKind.Quote or LineKind.Numbered)
            AddInline(result, lineText[content..], content);
        return result;
    }

    private static void AddPrefix(List<RichMarker> result, int indent, int content, string glyph)
    {
        if (content > indent) result.Add(new RichMarker(indent, content - indent, glyph));
    }

    private static void AddInline(List<RichMarker> result, string text, int offset)
    {
        foreach (var run in InlineMarkdown.Parse(text))
            if (run.IsMarker && run.Length > 0)
                result.Add(new RichMarker(offset + run.Start, run.Length, ""));
    }
}
