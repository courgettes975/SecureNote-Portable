using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using SecureNote.Core.Files;
using SecureNote.Core.Model;
using SecureNote.Vault.Format;

namespace SecureNote.App.ViewModels;

/// <summary>Optional note versioning: earlier contents are kept encrypted in the vault and can be restored.</summary>
public partial class VaultViewModel
{
    /// <summary>Per-vault option (stored in the encrypted catalogue).</summary>
    public bool KeepNoteVersions
    {
        get => !Session.IsLocked && Session.Catalog.Settings.KeepNoteVersions;
        set
        {
            if (Session.IsLocked || Session.Catalog.Settings.KeepNoteVersions == value) return;
            Session.Catalog.Settings.KeepNoteVersions = value;
            Session.MarkCatalogChanged();
            UpdateSaveState();
            OnPropertyChanged();
            StatusMessage = value
                ? $"Versionnage activé : à chaque enregistrement, le contenu remplacé est conservé ({Session.Catalog.Settings.MaxVersionsPerNote} versions par note au plus)."
                : "Versionnage désactivé. Les versions déjà conservées restent disponibles.";
        }
    }

    /// <summary>Lists the earlier versions of the open note: preview, or restore into the editor (undoable, not saved yet).</summary>
    [RelayCommand]
    private async Task NoteVersionsAsync()
    {
        if (SelectedTab is not { } tab)
        {
            StatusMessage = "Ouvrez la note dont vous voulez voir les versions.";
            return;
        }
        while (true)
        {
            var versions = Session.Catalog.VersionsOf(tab.Meta.Id).ToList();
            if (versions.Count == 0)
            {
                await _dialogs.InfoAsync("Versions de la note", KeepNoteVersions
                    ? "Aucune version antérieure pour cette note : une version est créée chaque fois qu'un enregistrement remplace son contenu."
                    : "Le versionnage n'est pas activé pour ce coffre (menu Carnet › Conserver les versions des notes).");
                return;
            }
            var (version, button) = await _dialogs.PickAsync("Versions de la note", $"Versions antérieures de « {tab.Title} », de la plus récente à la plus ancienne :",
                versions, DescribeVersion, "Aperçu", "Restaurer dans l'éditeur", "Fermer");
            if (version is null || button is not (0 or 1)) return;
            string text;
            try
            {
                text = Session.GetNoteVersionText(version.Id);
            }
            catch (VaultIntegrityException ex)
            {
                await _dialogs.InfoAsync("Versions de la note", "Cette version est corrompue et ne peut pas être lue.");
                _log.Exception("VERSION_READ", ex);
                continue;
            }
            if (button == 0)
            {
                await _dialogs.InfoAsync("Aperçu — " + DescribeVersion(version), text.Length > 3000 ? text[..3000] + "\n…" : text);
                continue;
            }
            tab.Document.Text = text;
            StatusMessage = SecureNote.App.Services.PlatformShortcuts.Adapt("Version restaurée dans l'éditeur : enregistrez pour la conserver, ou Ctrl+Z pour revenir.");
            return;
        }
    }

    private static string DescribeVersion(NoteVersionMeta v) =>
        $"Remplacée le {v.SavedUtc.ToLocalTime().ToString("G", CultureInfo.CurrentCulture)} — {FileTypeDetector.FormatSize(v.Bytes)}";
}
