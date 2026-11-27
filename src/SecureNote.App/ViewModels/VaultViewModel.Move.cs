using CommunityToolkit.Mvvm.Input;
using SecureNote.Core.Model;

namespace SecureNote.App.ViewModels;

/// <summary>Moving notes and notebooks between notebooks and folders.</summary>
public partial class VaultViewModel
{
    /// <summary>
    /// Moves the selected note to another notebook, or the selected notebook (with its sub-notebooks, notes and
    /// attachments) to another folder or under another notebook. The destination is chosen from the list of places.
    /// </summary>
    [RelayCommand]
    private async Task MoveAsync()
    {
        if (SelectedNode is not { Kind: CatalogItemKind.Note or CatalogItemKind.Notebook } node)
        {
            StatusMessage = "Sélectionnez une note ou un carnet à déplacer.";
            return;
        }
        var catalog = Session.Catalog;
        var destinations = catalog.MoveDestinations(node.Kind, node.Id);
        if (destinations.Count == 0)
        {
            await _dialogs.InfoAsync("Déplacer", node.Kind == CatalogItemKind.Note
                ? "Il n'existe aucun autre carnet où déplacer cette note. Créez d'abord un carnet."
                : "Il n'existe aucun autre emplacement pour ce carnet. Créez d'abord un dossier ou un autre carnet.");
            return;
        }

        var (choice, button) = await _dialogs.PickAsync("Déplacer",
            $"Déplacer « {node.Name} » vers :", destinations, d => d.Path, "Déplacer", "Annuler");
        if (choice is null || button != 0) return;

        try
        {
            if (node.Kind == CatalogItemKind.Note)
                catalog.MoveNote(node.Id, choice.NotebookId!.Value);
            else
                catalog.MoveNotebook(node.Id, choice.FolderId, choice.NotebookId);
        }
        catch (InvalidOperationException ex)
        {
            // Our own messages (destination vanished, cycle…): they never contain note content.
            StatusMessage = "Déplacement impossible : " + ex.Message;
            return;
        }
        CatalogChanged(node.Id);
        StatusMessage = $"« {node.Name} » déplacé vers « {choice.Path} ».";
    }
}
