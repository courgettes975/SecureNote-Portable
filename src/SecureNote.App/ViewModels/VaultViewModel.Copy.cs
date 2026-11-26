using CommunityToolkit.Mvvm.Input;
using SecureNote.Core.Model;
using SecureNote.Vault.Format;

namespace SecureNote.App.ViewModels;

/// <summary>Duplication of the selected note or notebook (rename and delete are in the main part).</summary>
public partial class VaultViewModel
{
    /// <summary>
    /// Copies the selected note, or the selected notebook with its sub-notebooks, notes and attachments.
    /// The name of the copy is proposed ("X (copie)") and can be changed before the copy is made.
    /// </summary>
    [RelayCommand]
    private async Task DuplicateAsync()
    {
        if (SelectedNode is not { Kind: CatalogItemKind.Note or CatalogItemKind.Notebook } node)
        {
            StatusMessage = "Sélectionnez une note ou un carnet à dupliquer.";
            return;
        }
        FlushAllTabs(); // the copy must contain what is on screen, not only what was last handed to the session
        UpdateSaveState();
        var catalog = Session.Catalog;
        bool isNote = node.Kind == CatalogItemKind.Note;
        var name = await _dialogs.PromptAsync("Dupliquer",
            isNote ? "Nom de la copie de la note :" : "Nom de la copie du carnet (sous-carnets, notes et pièces jointes inclus) :",
            isNote ? catalog.CopyNameForNote(node.Id) : catalog.CopyNameForNotebook(node.Id));
        if (name is null) return;

        try
        {
            var result = await Task.Run(() => isNote ? Session.DuplicateNote(node.Id, name) : Session.DuplicateNotebook(node.Id, name));
            CatalogChanged(result.RootId);
            StatusMessage = isNote
                ? $"Note copiée : « {name} »" + (result.Attachments > 0 ? $" ({result.Attachments} pièce(s) jointe(s) copiée(s))." : ".")
                : $"Carnet copié : « {name} » ({result.Notebooks - 1} sous-carnet(s), {result.Notes} note(s), {result.Attachments} pièce(s) jointe(s)).";
        }
        catch (VaultIntegrityException ex)
        {
            StatusMessage = "Copie impossible : un élément est corrompu. Rien n'a été copié (menu Sécurité › Vérifier l'intégrité).";
            _log.Exception("COPY_INTEGRITY", ex);
        }
    }
}
