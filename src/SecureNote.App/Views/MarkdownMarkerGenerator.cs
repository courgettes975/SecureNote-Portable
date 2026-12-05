using AvaloniaEdit.Rendering;

namespace SecureNote.App.Views;

/// <summary>
/// Hides the Markdown syntax characters of rich notes (and draws glyphs for bullets, tasks and quotes) on every line
/// except the caret line. The document text is untouched; only its display changes.
/// </summary>
public sealed class MarkdownMarkerGenerator : VisualLineElementGenerator
{
    // A visual element needs a visible length of at least one character: a zero-width space draws nothing.
    private const string Nothing = "​";

    private readonly MarkdownColorizer _colorizer;

    public MarkdownMarkerGenerator(MarkdownColorizer colorizer) => _colorizer = colorizer;

    public override int GetFirstInterestedOffset(int startOffset)
    {
        if (!_colorizer.Enabled || !_colorizer.HideMarkers) return -1;
        var document = CurrentContext.Document;
        var line = document.GetLineByOffset(startOffset);
        foreach (var marker in _colorizer.MarkersFor(line, document.Text))
        {
            int at = line.Offset + marker.Start;
            if (at >= startOffset) return at;
        }
        return -1;
    }

    public override VisualLineElement? ConstructElement(int offset)
    {
        var document = CurrentContext.Document;
        var line = document.GetLineByOffset(offset);
        foreach (var marker in _colorizer.MarkersFor(line, document.Text))
        {
            if (line.Offset + marker.Start != offset) continue;
            int length = Math.Min(marker.Length, line.EndOffset - offset);
            if (length <= 0) return null;
            return new FormattedTextElement(marker.Replacement.Length == 0 ? Nothing : marker.Replacement, length);
        }
        return null;
    }
}
