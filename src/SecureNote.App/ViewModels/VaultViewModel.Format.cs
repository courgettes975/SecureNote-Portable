using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SecureNote.Core.Model;

namespace SecureNote.App.ViewModels;

/// <summary>A formatting request sent to the editor view. A and B carry numbers (table columns and rows).</summary>
public sealed record FormatAction(string Name, int A = 0, int B = 0);

/// <summary>
/// Formatting of rich notes: bold, italic, lists, headings, tables… The note text is Markdown, so everything stays
/// plain text (searchable, versioned, exportable). The editor view applies the edits; this part decides whether the
/// note may be formatted and keeps the preview option.
/// </summary>
public partial class VaultViewModel
{
    /// <summary>Raised when the editor must apply a formatting command to its selection.</summary>
    public event Action<FormatAction>? FormatRequested;

    /// <summary>Whether the open note is a rich note (its text is shown with the Markdown formatting applied).</summary>
    public bool IsRichNote => SelectedTab?.Meta.Kind == NoteKind.Rich;

    /// <summary>Formatted preview next to the editor.</summary>
    [ObservableProperty] private bool _showPreview;

    /// <summary>
    /// Runs a formatting command: "bold", "italic", "strike", "code", "h1".."h3", "h0" (no heading), "bullet", "numbered",
    /// "task", "quote", "rule", "indent", "outdent", "clear", "table-insert", "table-format", "table-addrow",
    /// "table-addcol", "table-delrow", "table-delcol", "table-left", "table-center", "table-right".
    /// A plain-text note becomes a rich note first, after confirmation.
    /// </summary>
    [RelayCommand]
    private async Task FormatAsync(string name)
    {
        if (SelectedTab is not { } tab)
        {
            StatusMessage = "Ouvrez une note pour la mettre en forme.";
            return;
        }
        if (!await EnsureRichNoteAsync(tab, forFormatting: true)) return;

        var action = new FormatAction(name);
        if (name == "table-insert")
        {
            var size = await _dialogs.TableSizeAsync();
            if (size is null) return;
            action = action with { A = size.Value.Columns, B = size.Value.Rows };
        }
        FormatRequested?.Invoke(action);
    }

    /// <summary>
    /// Turns a rich note back into a plain-text note: the formatting marks stay in the text as ordinary characters.
    /// Refused while the note has attachments or images, which only rich notes can hold.
    /// </summary>
    [RelayCommand]
    private async Task ConvertToPlainAsync()
    {
        if (SelectedTab is not { } tab || tab.Meta.Kind != NoteKind.Rich)
        {
            StatusMessage = "Cette note est déjà en texte brut.";
            return;
        }
        if (Session.Catalog.AttachmentsOf(tab.Meta.Id).Any())
        {
            await _dialogs.InfoAsync("Note enrichie",
                "Cette note a des pièces jointes ou des images : retirez-les d'abord pour la repasser en texte brut.");
            return;
        }
        if (!await _dialogs.ConfirmAsync("Repasser en texte brut",
                "La mise en forme n'est plus affichée : les repères (**, #, -, |…) restent dans le texte comme des caractères ordinaires.\n\nRepasser en texte brut ?",
                "Repasser en texte brut", "Annuler"))
        {
            return;
        }
        tab.Meta.Kind = NoteKind.PlainText;
        ShowPreview = false;
        Session.MarkCatalogChanged();
        UpdateSaveState();
        OnPropertyChanged(nameof(IsRichNote));
        StatusMessage = "Note repassée en texte brut.";
    }

    /// <summary>Image of the open note for the preview, decoded in memory (never written to disk). Null if there is none by that name.</summary>
    public Bitmap? PreviewImageFor(string fileName)
    {
        if (SelectedTab is not { } tab) return null;
        var meta = Session.Catalog.AttachmentsOf(tab.Meta.Id)
            .FirstOrDefault(a => a.IsImage && string.Equals(a.FileName, fileName, StringComparison.OrdinalIgnoreCase));
        if (meta is null || meta.Size > 32 * 1024 * 1024) return null;
        try
        {
            using var ms = new MemoryStream(Session.ReadAttachment(meta.Id), writable: false);
            return Bitmap.DecodeToWidth(ms, 900);
        }
        catch (Exception ex) when (ex is Vault.Format.VaultIntegrityException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }
}
