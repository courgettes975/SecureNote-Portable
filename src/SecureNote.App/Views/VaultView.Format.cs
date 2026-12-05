using Avalonia.Controls;
using Avalonia.Threading;
using SecureNote.App.ViewModels;
using SecureNote.Core.Markdown;
using SecureNote.Core.Text;

namespace SecureNote.App.Views;

/// <summary>Formatting of rich notes: live styling, the formatted preview and the application of formatting commands.</summary>
public partial class VaultView
{
    private readonly MarkdownColorizer _colorizer = new();
    private readonly DispatcherTimer _previewTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };

    private bool PreviewVisible => _vm is { ShowPreview: true, IsRichNote: true };

    private void InitializeFormatting()
    {
        Editor.TextArea.TextView.LineTransformers.Add(_colorizer);
        Editor.TextArea.TextView.ElementGenerators.Add(new MarkdownMarkerGenerator(_colorizer));
        Editor.TextArea.Caret.PositionChanged += (_, _) => UpdateRichCaretLine();
        Preview.ImageProvider = name => _vm?.PreviewImageFor(name);
        _previewTimer.Tick += (_, _) =>
        {
            _previewTimer.Stop();
            RenderPreview();
        };
    }

    /// <summary>The text changed: forget the parsed document, redraw (a line can change how others look) and refresh the preview.</summary>
    private void OnDocumentTextChanged()
    {
        if (_vm?.IsRichNote == true)
        {
            _colorizer.Invalidate();
            Editor.TextArea.TextView.Redraw();
        }
        if (PreviewVisible)
        {
            _previewTimer.Stop();
            _previewTimer.Start();
        }
    }

    /// <summary>The caret moved to another line: show its markers again and hide those of the line it left.</summary>
    private void UpdateRichCaretLine()
    {
        int line = Editor.TextArea.Caret.Line;
        if (line == _colorizer.CaretLine) return;
        _colorizer.CaretLine = line;
        if (_colorizer.Enabled && _colorizer.HideMarkers) Editor.TextArea.TextView.Redraw();
    }

    /// <summary>Rich notes are drawn with their formatting; the preview pane follows the "Aperçu" option.</summary>
    private void UpdateFormattingMode()
    {
        _colorizer.Enabled = _vm?.IsRichNote == true;
        _colorizer.HideMarkers = _vm?.RichDisplay ?? true;
        _colorizer.CaretLine = Editor.TextArea.Caret.Line;
        _colorizer.Invalidate();
        Editor.TextArea.TextView.Redraw();
        bool show = PreviewVisible;
        // Only the widths change: replacing the column collection would leave the children in their old cells.
        EditorHost.ColumnDefinitions[1].Width = show ? new GridLength(4) : new GridLength(0);
        EditorHost.ColumnDefinitions[2].Width = show ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        PreviewSplitter.IsVisible = Preview.IsVisible = show;
        if (show) RenderPreview();
    }

    private void RenderPreview()
    {
        if (!PreviewVisible) return;
        Preview.FontSize = _vm!.EditorFontSize;
        Preview.Render(Editor.Document.Text);
    }

    private void OnFormatRequested(FormatAction action)
    {
        if (_vm?.SelectedTab is not { } tab) return;
        var text = Editor.Document.Text;
        int start = Editor.SelectionStart, length = Editor.SelectionLength, caret = Editor.CaretOffset;
        var eol = tab.Meta.LineEnding.ToSequence();
        TextEdit? edit;
        string? error = null;

        switch (action.Name)
        {
            case "bold": edit = MarkdownEditing.ToggleInline(text, start, length, "**"); break;
            case "italic": edit = MarkdownEditing.ToggleInline(text, start, length, "*"); break;
            case "strike": edit = MarkdownEditing.ToggleInline(text, start, length, "~~"); break;
            case "code": edit = MarkdownEditing.ToggleInline(text, start, length, "`"); break;
            case "h0": edit = MarkdownEditing.SetHeading(text, caret, 0); break;
            case "h1": edit = MarkdownEditing.SetHeading(text, caret, 1); break;
            case "h2": edit = MarkdownEditing.SetHeading(text, caret, 2); break;
            case "h3": edit = MarkdownEditing.SetHeading(text, caret, 3); break;
            case "bullet": edit = MarkdownEditing.ToggleLinePrefix(text, start, length, LinePrefix.Bullet); break;
            case "numbered": edit = MarkdownEditing.ToggleLinePrefix(text, start, length, LinePrefix.Numbered); break;
            case "task": edit = MarkdownEditing.ToggleLinePrefix(text, start, length, LinePrefix.Task); break;
            case "quote": edit = MarkdownEditing.ToggleLinePrefix(text, start, length, LinePrefix.Quote); break;
            case "rule": edit = MarkdownEditing.InsertRule(text, caret, eol); break;
            case "indent": edit = MarkdownEditing.Indent(text, start, length, +1); break;
            case "outdent": edit = MarkdownEditing.Indent(text, start, length, -1); break;
            case "clear": edit = MarkdownEditing.ClearFormatting(text, start, length); break;
            case "table-insert": edit = MarkdownTables.InsertNew(text, caret, action.A, action.B, eol); break;
            case "table-format": edit = MarkdownTables.Apply(text, caret, TableOp.Format, eol, out error); break;
            case "table-addrow": edit = MarkdownTables.Apply(text, caret, TableOp.AddRow, eol, out error); break;
            case "table-addcol": edit = MarkdownTables.Apply(text, caret, TableOp.AddColumn, eol, out error); break;
            case "table-delrow": edit = MarkdownTables.Apply(text, caret, TableOp.DeleteRow, eol, out error); break;
            case "table-delcol": edit = MarkdownTables.Apply(text, caret, TableOp.DeleteColumn, eol, out error); break;
            case "table-left": edit = MarkdownTables.Apply(text, caret, TableOp.AlignLeft, eol, out error); break;
            case "table-center": edit = MarkdownTables.Apply(text, caret, TableOp.AlignCenter, eol, out error); break;
            case "table-right": edit = MarkdownTables.Apply(text, caret, TableOp.AlignRight, eol, out error); break;
            default: return;
        }

        if (edit is not { } e)
        {
            _vm.StatusMessage = error ?? "Rien à modifier à cet endroit.";
            return;
        }
        Editor.Document.Replace(e.Start, e.Length, e.Replacement);
        Editor.Select(e.SelectionStart, e.SelectionLength);
        Editor.TextArea.Caret.BringCaretToView();
        Editor.Focus();
    }
}
