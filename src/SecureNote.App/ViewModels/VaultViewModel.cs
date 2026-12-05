using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using AvaloniaEdit.Document;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SecureNote.App.Services;
using SecureNote.Core.Diagnostics;
using SecureNote.Core.Model;
using SecureNote.Core.Portable;
using SecureNote.Core.Settings;
using SecureNote.Core.Text;
using SecureNote.Vault;
using SecureNote.Vault.Format;
using SecureNote.Vault.Storage;
using SecureNote.Vault.Transfer;

namespace SecureNote.App.ViewModels;

public partial class TreeNodeViewModel : ObservableObject
{
    public TreeNodeViewModel(CatalogItemKind kind, Guid id, string name)
    {
        Kind = kind;
        Id = id;
        _name = name;
    }

    public CatalogItemKind Kind { get; }
    public Guid Id { get; }
    [ObservableProperty] private string _name;
    public ObservableCollection<TreeNodeViewModel> Children { get; } = [];
    /// <summary>Name of the colour icon (see Styles/Icons.axaml).</summary>
    public string IconKey => Kind switch { CatalogItemKind.Folder => "Folder", CatalogItemKind.Notebook => "Notebook", _ => "Note" };
}

/// <summary>One open note = one tab. The text lives in an AvaloniaEdit document until flushed to the session.</summary>
public partial class NoteTabViewModel : ObservableObject
{
    private readonly Func<NoteTabViewModel, Task> _close;

    public NoteTabViewModel(NoteMeta meta, string text, Func<NoteTabViewModel, Task> close)
    {
        Meta = meta;
        _close = close;
        _title = meta.Title;
        Document = new TextDocument(text);
        Document.UndoStack.ClearAll();
        Document.TextChanged += (_, _) => IsModified = true;
    }

    public NoteMeta Meta { get; }
    public TextDocument Document { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Header))]
    private string _title;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Header))]
    private bool _isModified;

    /// <summary>"●" marks unsaved changes in this tab.</summary>
    public string Header => IsModified ? Title + " ●" : Title;

    [RelayCommand]
    private Task CloseAsync() => _close(this);
}

public sealed record SearchResultViewModel(SearchHit Hit)
{
    public string Title => Hit.Note.Title;
    public string Location => $"ligne {Hit.Match.Line}, col. {Hit.Match.Column}";
    public string Preview => Hit.Match.Preview;
}

/// <summary>Unlocked state: tree, tabbed editor, encodings, TXT import/export, search, recycle bin, save and lock.</summary>
public partial class VaultViewModel : ObservableObject
{
    private readonly PortablePaths _paths;
    private readonly AppSettings _settings;
    private readonly SafeLog _log;
    private readonly BackupManager _backups;
    private readonly DialogService _dialogs;
    private readonly Action<string?> _lock;
    private readonly VaultCryptoServices _crypto;
    private bool _backupDoneThisSession;
    private int _caretLine = 1, _caretColumn = 1;
    private bool _overstrike;

    public VaultViewModel(VaultSession session, PortablePaths paths, AppSettings settings, SafeLog log,
        BackupManager backups, DialogService dialogs, VaultCryptoServices crypto, Action<string?> lockAction)
    {
        Session = session;
        _paths = paths;
        _settings = settings;
        _log = log;
        _backups = backups;
        _dialogs = dialogs;
        _lock = lockAction;
        _crypto = crypto;
        _editorFontSize = settings.EditorFontSize;
        _wordWrap = settings.WordWrap;
        _showInvisibles = settings.ShowInvisibles;
        _richDisplay = settings.RichDisplay;
        _convertTabsToSpaces = settings.ConvertTabsToSpaces;
        _tabWidth = settings.TabWidth;
        EditorFontFamily = settings.EditorFontFamily;
        VaultName = Path.GetFileNameWithoutExtension(session.FilePath);
        RebuildTree();
        UpdateSaveState();
    }

    public VaultSession Session { get; }
    public string VaultName { get; }
    public string EditorFontFamily { get; }

    /// <summary>Set by the view when the user copies/cuts from the editor, so lock can clear the clipboard.</summary>
    public bool ClipboardMayHoldVaultData { get; set; }

    /// <summary>Asks the view to select (offset, length) in the current editor and scroll to it.</summary>
    public event Action<int, int>? NavigateRequested;

    public ObservableCollection<TreeNodeViewModel> Roots { get; } = [];
    public ObservableCollection<NoteTabViewModel> Tabs { get; } = [];
    public ObservableCollection<SearchResultViewModel> SearchResults { get; } = [];

    /// <summary>The 11 encodings named in the requirements; the rest are system code pages.</summary>
    public static IReadOnlyList<TextEncodingInfo> MainEncodings { get; } = EncodingCatalog.All.Take(11).ToList();
    public static IReadOnlyList<TextEncodingInfo> OtherEncodings { get; } = EncodingCatalog.All.Skip(11).ToList();

    [ObservableProperty] private TreeNodeViewModel? _selectedNode;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOpenTab))]
    private NoteTabViewModel? _selectedTab;

    [ObservableProperty] private string _statusMessage = "";
    [ObservableProperty] private string _saveState = "";
    /// <summary>Colours the save indicator (orange while changes are pending, green once saved).</summary>
    [ObservableProperty] private bool _hasUnsavedChanges;
    [ObservableProperty] private string _caretStatus = "";
    [ObservableProperty] private double _editorFontSize;
    [ObservableProperty] private bool _wordWrap;
    [ObservableProperty] private bool _showInvisibles;
    [ObservableProperty] private bool _richDisplay = true;
    [ObservableProperty] private bool _convertTabsToSpaces;
    [ObservableProperty] private int _tabWidth;

    // vault / notebook search
    [ObservableProperty] private string _searchQuery = "";
    [ObservableProperty] private bool _searchCaseSensitive;
    [ObservableProperty] private bool _searchRegex;
    [ObservableProperty] private bool _searchWholeVault = true;
    [ObservableProperty] private string _searchSummary = "";
    [ObservableProperty] private SearchResultViewModel? _selectedSearchResult;

    public bool HasOpenTab => SelectedTab is not null;

    public int ZoomPercent => (int)Math.Round(EditorFontSize / _settings.EditorFontSize * 100);

    partial void OnEditorFontSizeChanged(double value)
    {
        OnPropertyChanged(nameof(ZoomPercent));
        RefreshStatus();
    }

    partial void OnWordWrapChanged(bool value) => _settings.WordWrap = value;
    partial void OnShowInvisiblesChanged(bool value) => _settings.ShowInvisibles = value;
    partial void OnRichDisplayChanged(bool value) => _settings.RichDisplay = value;
    partial void OnConvertTabsToSpacesChanged(bool value) => _settings.ConvertTabsToSpaces = value;
    partial void OnTabWidthChanged(int value) => _settings.TabWidth = value;
    partial void OnSelectedTabChanged(NoteTabViewModel? value)
    {
        RefreshStatus();
        RefreshAttachments();
        OnPropertyChanged(nameof(IsRichNote));
    }

    // ───────────────────────── tree ─────────────────────────

    private void RebuildTree(Guid? select = null)
    {
        var catalog = Session.Catalog;
        Roots.Clear();
        TreeNodeViewModel? toSelect = null;
        void Track(TreeNodeViewModel n) { if (n.Id == select) toSelect = n; }

        foreach (var folder in catalog.ActiveFolders)
        {
            var fNode = new TreeNodeViewModel(CatalogItemKind.Folder, folder.Id, folder.Name);
            Track(fNode);
            foreach (var nb in catalog.NotebooksOf(folder.Id)) fNode.Children.Add(BuildNotebook(nb));
            Roots.Add(fNode);
        }
        SelectedNode = toSelect;

        TreeNodeViewModel BuildNotebook(NotebookNode nb)
        {
            var node = new TreeNodeViewModel(CatalogItemKind.Notebook, nb.Id, nb.Name);
            Track(node);
            foreach (var sub in catalog.NotebooksOf(nb.FolderId, nb.Id)) node.Children.Add(BuildNotebook(sub));
            foreach (var note in catalog.NotesOf(nb.Id))
            {
                var n = new TreeNodeViewModel(CatalogItemKind.Note, note.Id, note.Title);
                Track(n);
                node.Children.Add(n);
            }
            return node;
        }
    }

    /// <summary>Notebook designated by the selection (a notebook, or the notebook of the selected note).</summary>
    private Guid? SelectedNotebookId() => SelectedNode switch
    {
        { Kind: CatalogItemKind.Notebook } nb => nb.Id,
        { Kind: CatalogItemKind.Note } n => Session.Catalog.FindNote(n.Id).NotebookId,
        _ => null,
    };

    [RelayCommand]
    private async Task NewFolderAsync()
    {
        var name = await _dialogs.PromptAsync("Nouveau dossier", "Nom du dossier :");
        if (name is null) return;
        var f = Session.Catalog.AddFolder(name);
        CatalogChanged(f.Id);
    }

    [RelayCommand]
    private async Task NewNotebookAsync()
    {
        var catalog = Session.Catalog;
        Guid folderId;
        Guid? parent = null;
        switch (SelectedNode)
        {
            case { Kind: CatalogItemKind.Folder } f:
                folderId = f.Id;
                break;
            case { Kind: CatalogItemKind.Notebook } nb:
                folderId = catalog.Notebooks.First(n => n.Id == nb.Id).FolderId;
                parent = nb.Id;
                break;
            default:
                StatusMessage = "Sélectionnez un dossier (carnet) ou un carnet (sous-carnet).";
                return;
        }
        var name = await _dialogs.PromptAsync(parent is null ? "Nouveau carnet" : "Nouveau sous-carnet", "Nom du carnet :");
        if (name is null) return;
        var created = catalog.AddNotebook(folderId, name, parent);
        CatalogChanged(created.Id);
    }

    [RelayCommand]
    private async Task NewNoteAsync()
    {
        if (SelectedNotebookId() is not { } notebookId)
        {
            StatusMessage = "Sélectionnez d'abord un carnet : une note appartient toujours à un carnet.";
            return;
        }
        var title = await _dialogs.PromptAsync("Nouvelle note", "Titre de la note :", "Sans titre");
        if (title is null) return;
        var note = Session.Catalog.AddNote(notebookId, title);
        Session.SetNoteText(note.Id, "");
        CatalogChanged(note.Id);
        OpenNote(note.Id);
    }

    [RelayCommand]
    private async Task RenameAsync()
    {
        if (SelectedNode is not { } node)
        {
            StatusMessage = "Sélectionnez l'élément à renommer.";
            return;
        }
        var name = await _dialogs.PromptAsync("Renommer", "Nouveau nom :", node.Name);
        if (name is null) return;
        var catalog = Session.Catalog;
        switch (node.Kind)
        {
            case CatalogItemKind.Folder: catalog.Folders.First(f => f.Id == node.Id).Name = name; break;
            case CatalogItemKind.Notebook: catalog.Notebooks.First(n => n.Id == node.Id).Name = name; break;
            default:
                catalog.FindNote(node.Id).Title = name;
                if (Tabs.FirstOrDefault(t => t.Meta.Id == node.Id) is { } tab) tab.Title = name;
                break;
        }
        CatalogChanged(node.Id);
    }

    [RelayCommand]
    private async Task TrashAsync()
    {
        if (SelectedNode is not { } node)
        {
            StatusMessage = "Sélectionnez l'élément à mettre à la corbeille.";
            return;
        }
        if (!await _dialogs.ConfirmAsync("Corbeille", $"Mettre « {node.Name} » à la corbeille du coffre ?")) return;
        var catalog = Session.Catalog;
        switch (node.Kind)
        {
            case CatalogItemKind.Folder: catalog.TrashFolder(node.Id); break;
            case CatalogItemKind.Notebook: catalog.TrashNotebook(node.Id); break;
            default: catalog.TrashNote(node.Id); break;
        }
        // The text of open tabs is kept (it can be restored from the bin), the tabs are closed.
        foreach (var tab in Tabs.Where(t => t.Meta.TrashedUtc is not null).ToList())
        {
            FlushTab(tab);
            Tabs.Remove(tab);
        }
        CatalogChanged(null);
        StatusMessage = "Élément placé dans la corbeille (Carnet › Corbeille… pour restaurer).";
    }

    /// <summary>Recycle bin: restore, delete one entry permanently, or empty the bin.</summary>
    [RelayCommand]
    private async Task TrashBinAsync()
    {
        var catalog = Session.Catalog;
        while (true)
        {
            var entries = catalog.TrashEntries();
            if (entries.Count == 0)
            {
                await _dialogs.InfoAsync("Corbeille", "La corbeille du coffre est vide.");
                return;
            }
            var (item, button) = await _dialogs.PickAsync("Corbeille", "Éléments supprimés (les données restent chiffrées dans le coffre jusqu'à leur suppression définitive) :",
                entries, DescribeTrashEntry, "Restaurer", "Supprimer définitivement", "Vider la corbeille", "Fermer");
            switch (button)
            {
                case 0 when item is not null:
                    catalog.Restore(item);
                    CatalogChanged(item.Id);
                    StatusMessage = $"« {item.Name} » restauré.";
                    break;
                case 1 when item is not null:
                    if (await _dialogs.ConfirmAsync("Suppression définitive", $"Supprimer définitivement « {item.Name} » et son contenu ? Cette action est irréversible après enregistrement."))
                    {
                        int n = catalog.Purge(item);
                        CatalogChanged(null);
                        StatusMessage = $"{n} note(s) supprimée(s) définitivement ; l'espace est récupéré à l'enregistrement.";
                    }
                    break;
                case 2:
                    if (await _dialogs.ConfirmAsync("Vider la corbeille", "Supprimer définitivement tout le contenu de la corbeille ?"))
                    {
                        int n = catalog.PurgeAllTrash();
                        CatalogChanged(null);
                        StatusMessage = $"Corbeille vidée ({n} note(s)) ; le coffre sera compacté à l'enregistrement.";
                        return;
                    }
                    break;
                default:
                    return;
            }
        }
    }

    private static string DescribeTrashEntry(TrashEntry e)
    {
        var kind = e.Kind switch { CatalogItemKind.Folder => "📁 Dossier", CatalogItemKind.Notebook => "📓 Carnet", _ => "📄 Note" };
        return $"{kind} — {e.Name}   (supprimé le {e.TrashedUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)})";
    }

    private void CatalogChanged(Guid? select)
    {
        Session.MarkCatalogChanged();
        RebuildTree(select);
        UpdateSaveState();
    }

    // ───────────────────────── tabs ─────────────────────────

    /// <summary>Opens the selected note (double-click / Enter in the tree).</summary>
    public void OpenSelected()
    {
        if (SelectedNode is { Kind: CatalogItemKind.Note } n) OpenNote(n.Id);
    }

    private NoteTabViewModel? OpenNote(Guid noteId)
    {
        var existing = Tabs.FirstOrDefault(t => t.Meta.Id == noteId);
        if (existing is null)
        {
            try
            {
                var meta = Session.Catalog.FindNote(noteId);
                existing = new NoteTabViewModel(meta, Session.GetNoteText(noteId), CloseTabAsync);
                existing.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(NoteTabViewModel.IsModified)) UpdateSaveState();
                };
                Tabs.Add(existing);
            }
            catch (VaultIntegrityException ex)
            {
                StatusMessage = "Cette note est corrompue et ne peut pas être déchiffrée.";
                _log.Exception("NOTE_DECRYPT", ex);
                return null;
            }
        }
        SelectedTab = existing;
        return existing;
    }

    /// <summary>Closing a modified tab asks what to do: save, discard this tab's edits, or cancel.</summary>
    private async Task CloseTabAsync(NoteTabViewModel tab)
    {
        if (tab.IsModified)
        {
            int choice = await _dialogs.ChooseAsync("Note modifiée", $"« {tab.Title} » contient des modifications non enregistrées.",
                "Enregistrer", "Ne pas enregistrer", "Annuler");
            if (choice == 0)
            {
                SelectedTab = tab;
                Save();
                if (tab.IsModified || Session.IsDirty) return; // save failed: keep the tab open
            }
            else if (choice != 1)
            {
                return;
            }
        }
        int index = Tabs.IndexOf(tab);
        Tabs.Remove(tab);
        if (SelectedTab is null && Tabs.Count > 0) SelectedTab = Tabs[Math.Min(index, Tabs.Count - 1)];
        UpdateSaveState();
    }

    [RelayCommand]
    private Task CloseCurrentTabAsync() => SelectedTab is { } t ? CloseTabAsync(t) : Task.CompletedTask;

    [RelayCommand]
    private void NextTab() => CycleTab(+1);

    [RelayCommand]
    private void PreviousTab() => CycleTab(-1);

    private void CycleTab(int delta)
    {
        if (Tabs.Count < 2 || SelectedTab is null) return;
        int i = (Tabs.IndexOf(SelectedTab) + delta + Tabs.Count) % Tabs.Count;
        SelectedTab = Tabs[i];
    }

    private void FlushTab(NoteTabViewModel tab)
    {
        if (!tab.IsModified) return;
        var text = tab.Document.Text;
        var stats = LineEndings.Analyze(text);
        if (stats.HasAny) tab.Meta.LineEnding = stats.Dominant;
        Session.SetNoteText(tab.Meta.Id, text);
        tab.IsModified = false;
    }

    private void FlushAllTabs()
    {
        foreach (var tab in Tabs) FlushTab(tab);
    }

    // ───────────────────────── save / lock ─────────────────────────

    [RelayCommand]
    private void Save()
    {
        try
        {
            FlushAllTabs();
            if (!Session.IsDirty)
            {
                StatusMessage = "Aucune modification à enregistrer.";
                return;
            }
            // One encrypted backup per session, before the first write (limits wear on the USB key).
            if (!_backupDoneThisSession && File.Exists(Session.FilePath))
            {
                _backups.CreateBackup(Session.FilePath, _settings.MaxBackups);
                _backupDoneThisSession = true;
            }
            Session.Save();
            StatusMessage = $"Enregistré à {DateTime.Now.ToString("HH:mm:ss", CultureInfo.CurrentCulture)} (écriture vérifiée).";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or VaultFormatException)
        {
            StatusMessage = "ÉCHEC de l'enregistrement : le fichier précédent est intact. Vérifiez le support puis réessayez.";
            _log.Exception("VAULT_SAVE", ex);
        }
        UpdateSaveState();
    }

    [RelayCommand]
    private void Lock() => _lock(null);

    /// <summary>Called by the shell while locking / closing: best-effort save, then wipe keys.</summary>
    public void SaveAndClose()
    {
        Save();
        if (Session.IsDirty)
        {
            _log.Error("VAULT_LOCK_UNSAVED", "Modifications non enregistrées perdues au verrouillage (support indisponible).");
        }
        Tabs.Clear();
        Roots.Clear();
        SearchResults.Clear();
        Attachments.Clear();
        SelectedAttachment = null; // also releases the decoded preview
        Session.Dispose();
    }

    private void UpdateSaveState()
    {
        bool dirty = Session.IsDirty || Tabs.Any(t => t.IsModified);
        SaveState = dirty ? "● Modifications non enregistrées" : "✔ Enregistré";
        HasUnsavedChanges = dirty;
    }

    // ───────────────────────── encodings and line endings ─────────────────────────

    /// <summary>
    /// "Interpréter comme": the note's bytes are re-read with another encoding. Characters are NOT converted;
    /// this repairs a text that was imported with the wrong encoding.
    /// </summary>
    [RelayCommand]
    private async Task InterpretAsAsync(string encodingId)
    {
        if (SelectedTab is not { } tab) { StatusMessage = "Ouvrez une note."; return; }
        var current = tab.Meta.EncodingId;
        if (string.Equals(current, encodingId, StringComparison.OrdinalIgnoreCase)) return;
        var text = tab.Document.Text;
        if (TextCodec.FindUnrepresentable(text, current, 1).Count > 0)
        {
            await _dialogs.InfoAsync("Interpréter comme…",
                $"Ce texte contient des caractères absents de son encodage actuel ({Name(current)}) : il ne peut pas être relu octet par octet. Utilisez plutôt « Convertir vers ».");
            return;
        }
        var reinterpreted = TextCodec.Reinterpret(text, current, encodingId);
        var preview = reinterpreted.Length > 300 ? reinterpreted[..300] + "…" : reinterpreted;
        if (!await _dialogs.ConfirmAsync("Interpréter comme…",
                $"Relire les octets de cette note comme {Name(encodingId)} (au lieu de {Name(current)}) ?\n\n"
                + SecureNote.App.Services.PlatformShortcuts.Adapt("Aucun caractère n'est converti : seul l'affichage change. Annulable avec Ctrl+Z tant que la note n'est pas enregistrée.") + "\n\nAperçu :\n" + preview,
                "Interpréter", "Annuler"))
        {
            return;
        }
        tab.Document.Text = reinterpreted;
        ApplyEncoding(tab, encodingId);
        StatusMessage = $"Texte interprété comme {Name(encodingId)}.";
    }

    /// <summary>
    /// "Convertir vers": the characters stay the same and the note will be stored/exported with another encoding.
    /// Characters the target cannot represent are listed first; nothing is lost without explicit consent.
    /// </summary>
    [RelayCommand]
    private async Task ConvertToAsync(string encodingId)
    {
        if (SelectedTab is not { } tab) { StatusMessage = "Ouvrez une note."; return; }
        if (string.Equals(tab.Meta.EncodingId, encodingId, StringComparison.OrdinalIgnoreCase)) return;
        var text = tab.Document.Text;
        var lost = TextCodec.FindUnrepresentable(text, encodingId, 200);
        if (lost.Count > 0)
        {
            var sb = new StringBuilder();
            sb.Append(CultureInfo.CurrentCulture, $"{(lost.Count >= 200 ? "Au moins 200" : lost.Count.ToString(CultureInfo.CurrentCulture))} caractère(s) n'existent pas en {Name(encodingId)} et seraient remplacés par « ? » :\n\n");
            foreach (var l in lost.Take(12)) sb.Append("  • ").Append(l.Display).Append('\n');
            if (lost.Count > 12) sb.Append("  …\n");
            sb.Append("\nConvertir quand même ?");
            if (!await _dialogs.ConfirmAsync("Convertir vers… — perte de caractères", sb.ToString(), "Convertir avec perte", "Annuler"))
            {
                StatusMessage = "Conversion annulée : aucun caractère modifié.";
                return;
            }
            // Show exactly what will be stored.
            tab.Document.Text = TextCodec.Decode(TextCodec.Encode(text, encodingId, false, allowLoss: true), encodingId).Text;
        }
        ApplyEncoding(tab, encodingId);
        StatusMessage = lost.Count > 0 ? $"Converti en {Name(encodingId)} avec perte ({lost.Count} caractère(s))." : $"Converti en {Name(encodingId)} sans perte.";
    }

    [RelayCommand]
    private void ToggleBom()
    {
        if (SelectedTab is not { } tab) return;
        if (!EncodingCatalog.Get(tab.Meta.EncodingId).IsUnicode)
        {
            StatusMessage = "Le BOM n'existe que pour les encodages Unicode.";
            return;
        }
        tab.Meta.HasBom = !tab.Meta.HasBom;
        MetaChanged();
        StatusMessage = tab.Meta.HasBom ? "BOM activé pour cette note." : "BOM désactivé pour cette note.";
    }

    [RelayCommand]
    private void ConvertLineEndings(LineEnding target)
    {
        if (SelectedTab is not { } tab) return;
        var converted = LineEndings.Convert(tab.Document.Text, target);
        if (!string.Equals(converted, tab.Document.Text, StringComparison.Ordinal)) tab.Document.Text = converted;
        tab.Meta.LineEnding = target;
        MetaChanged();
        StatusMessage = $"Fins de ligne converties en {target.ToLabel()}.";
    }

    private void ApplyEncoding(NoteTabViewModel tab, string encodingId)
    {
        tab.Meta.EncodingId = encodingId;
        if (!EncodingCatalog.Get(encodingId).IsUnicode) tab.Meta.HasBom = false;
        MetaChanged();
    }

    private void MetaChanged()
    {
        Session.MarkCatalogChanged();
        UpdateSaveState();
        RefreshStatus();
    }

    private static string Name(string encodingId) => EncodingCatalog.TryGet(encodingId, out var i) ? i.DisplayName : encodingId;

    // ───────────────────────── TXT import / export ─────────────────────────

    [RelayCommand]
    private async Task ImportTxtAsync()
    {
        if (SelectedNotebookId() is not { } notebookId)
        {
            StatusMessage = "Sélectionnez le carnet qui recevra les fichiers importés.";
            return;
        }
        var files = await _dialogs.PickTextFilesAsync();
        if (files.Count == 0) return;
        int ok = 0, failed = 0;
        NoteMeta? last = null;
        foreach (var file in files)
        {
            try
            {
                last = TxtTransfer.ImportFile(Session, notebookId, file);
                ok++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed++;
                _log.Exception("TXT_IMPORT", ex);
            }
        }
        CatalogChanged(last?.Id);
        if (last is not null) OpenNote(last.Id);
        StatusMessage = $"{ok} fichier(s) importé(s)" + (failed > 0 ? $", {failed} en échec" : "")
                        + (last is not null && ok == 1 ? $" — encodage détecté : {Name(last.EncodingId)}{(last.HasBom ? " BOM" : "")}, {last.LineEnding.ToLabel()}." : ".");
    }

    [RelayCommand]
    private Task ExportCurrentNoteAsync() =>
        SelectedTab is { } tab
            ? ExportAsync([tab.Meta], $"Exporter la note « {tab.Title} ».")
            : Task.FromResult(StatusMessage = "Ouvrez la note à exporter.");

    /// <summary>Exports the selected folder / notebook / note.</summary>
    [RelayCommand]
    private Task ExportSelectionAsync()
    {
        if (SelectedNode is not { } node)
        {
            StatusMessage = "Sélectionnez un dossier, un carnet ou une note à exporter.";
            return Task.CompletedTask;
        }
        var notes = TxtTransfer.SelectNotes(Session.Catalog, node.Kind, node.Id);
        return ExportAsync(notes, $"Exporter « {node.Name} » : {notes.Count} note(s).");
    }

    [RelayCommand]
    private Task ExportVaultAsync()
    {
        var notes = TxtTransfer.SelectNotes(Session.Catalog, null, null);
        return ExportAsync(notes, $"Exporter tout le coffre : {notes.Count} note(s).");
    }

    private async Task ExportAsync(IReadOnlyList<NoteMeta> notes, string description)
    {
        if (notes.Count == 0)
        {
            StatusMessage = "Aucune note à exporter.";
            return;
        }
        FlushAllTabs();
        UpdateSaveState();
        var options = await _dialogs.ExportOptionsAsync(description);
        if (options is null) return;

        var lossy = TxtTransfer.FindLossyNotes(Session, notes, options);
        if (lossy.Count > 0)
        {
            var sb = new StringBuilder("Certaines notes contiennent des caractères absents de l'encodage choisi ; ils seraient remplacés par « ? » :\n\n");
            foreach (var (note, lost) in lossy.Take(8)) sb.Append("  • ").Append(note.Title).Append(" — ").Append(lost[0].Display).Append('\n');
            if (lossy.Count > 8) sb.Append("  …\n");
            sb.Append("\nExporter quand même ? (Le contenu du coffre n'est pas modifié.)");
            if (!await _dialogs.ConfirmAsync("Export TXT — perte de caractères", sb.ToString(), "Exporter avec perte", "Annuler")) return;
            options = new TxtExportOptions
            {
                EncodingId = options.EncodingId, WithBom = options.WithBom, LineEnding = options.LineEnding,
                CreateFolderStructure = options.CreateFolderStructure, WriteIndex = options.WriteIndex, AllowLoss = true,
            };
        }

        var folder = await _dialogs.PickFolderAsync("Dossier de destination de l'export (non chiffré)");
        if (folder is null) return;
        try
        {
            var result = TxtTransfer.Export(Session, notes, folder, options);
            StatusMessage = $"{result.FileCount} fichier(s) TXT exporté(s) EN CLAIR — pensez à les supprimer après usage.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusMessage = "Export interrompu : dossier inaccessible, plein ou retiré.";
            _log.Exception("TXT_EXPORT", ex);
        }
    }

    // ───────────────────────── search in notebook / vault, go to line ─────────────────────────

    [RelayCommand]
    private void Search()
    {
        SearchResults.Clear();
        if (string.IsNullOrEmpty(SearchQuery))
        {
            SearchSummary = "";
            return;
        }
        FlushAllTabs();
        UpdateSaveState();
        IReadOnlyList<NoteMeta> scope;
        string where;
        if (!SearchWholeVault && (SelectedNotebookId() ?? SelectedTab?.Meta.NotebookId) is { } notebookId)
        {
            scope = TxtTransfer.SelectNotes(Session.Catalog, CatalogItemKind.Notebook, notebookId);
            where = "dans le carnet";
        }
        else
        {
            scope = TxtTransfer.SelectNotes(Session.Catalog, null, null);
            where = "dans tout le coffre";
        }
        try
        {
            var hits = TxtTransfer.Search(Session, scope, new SearchOptions(SearchQuery, SearchCaseSensitive, SearchRegex));
            foreach (var h in hits) SearchResults.Add(new SearchResultViewModel(h));
            SearchSummary = hits.Count == 0 ? $"Aucun résultat {where}."
                : $"{hits.Count}{(hits.Count >= 500 ? "+" : "")} résultat(s) {where}, {hits.Select(h => h.Note.Id).Distinct().Count()} note(s).";
        }
        catch (ArgumentException)
        {
            SearchSummary = "Expression régulière invalide ou trop coûteuse.";
        }
        catch (VaultIntegrityException ex)
        {
            SearchSummary = "Recherche interrompue : une note est corrompue.";
            _log.Exception("SEARCH_DECRYPT", ex);
        }
    }

    partial void OnSelectedSearchResultChanged(SearchResultViewModel? value)
    {
        if (value is null) return;
        if (OpenNote(value.Hit.Note.Id) is not { } tab) return;
        int offset = Math.Min(value.Hit.Match.Index, tab.Document.TextLength);
        int length = Math.Min(value.Hit.Match.Length, tab.Document.TextLength - offset);
        NavigateRequested?.Invoke(offset, length);
    }

    [RelayCommand]
    private async Task GoToLineAsync()
    {
        if (SelectedTab is not { } tab) return;
        var input = await _dialogs.PromptAsync("Aller à la ligne", $"Numéro de ligne (1 – {tab.Document.LineCount}) :", _caretLine.ToString(CultureInfo.InvariantCulture));
        if (input is null) return;
        if (!int.TryParse(input, NumberStyles.Integer, CultureInfo.InvariantCulture, out int line) || line < 1 || line > tab.Document.LineCount)
        {
            StatusMessage = "Numéro de ligne invalide.";
            return;
        }
        NavigateRequested?.Invoke(tab.Document.GetLineByNumber(line).Offset, 0);
    }

    // ───────────────────────── editor / status bar ─────────────────────────

    [RelayCommand]
    private void ZoomIn() => EditorFontSize = Math.Min(EditorFontSize + 1, 72);

    [RelayCommand]
    private void ZoomOut() => EditorFontSize = Math.Max(EditorFontSize - 1, 6);

    [RelayCommand]
    private void ZoomReset() => EditorFontSize = _settings.EditorFontSize;

    [RelayCommand]
    private void SetTabWidth(string width) => TabWidth = int.Parse(width, CultureInfo.InvariantCulture);

    /// <summary>Called by the view on caret / text / mode changes.</summary>
    public void UpdateCaret(int line, int column, bool overstrike)
    {
        _caretLine = line;
        _caretColumn = column;
        _overstrike = overstrike;
        RefreshStatus();
    }

    /// <summary>"Ligne 24 | Col. 16 | 1 284 caractères | UTF-8 | CRLF | INS | 100 %"</summary>
    private void RefreshStatus()
    {
        if (SelectedTab is not { } tab)
        {
            CaretStatus = "";
            return;
        }
        var fr = CultureInfo.GetCultureInfo("fr-FR");
        var enc = Name(tab.Meta.EncodingId);
        if (tab.Meta.HasBom) enc += " BOM";
        var stats = LineEndings.Analyze(tab.Document.Text);
        var eol = stats.IsMixed ? "Mixte" : (stats.HasAny ? stats.Dominant : tab.Meta.LineEnding).ToLabel();
        CaretStatus = $"Ligne {_caretLine} | Col. {_caretColumn} | {tab.Document.TextLength.ToString("N0", fr)} caractères | {enc} | {eol} | {(_overstrike ? "RFP" : "INS")} | {ZoomPercent} %";
    }
}
