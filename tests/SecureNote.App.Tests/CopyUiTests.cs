using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using SecureNote.App.ViewModels;
using SecureNote.App.Views;
using SecureNote.Core.Diagnostics;
using SecureNote.Core.Model;
using SecureNote.Core.Portable;
using SecureNote.Core.Settings;
using SecureNote.Crypto;
using SecureNote.Hardware;
using SecureNote.Vault;
using SecureNote.Vault.Storage;

namespace SecureNote.App.Tests;

/// <summary>Rename, duplicate and delete of notes and notebooks from the tree.</summary>
public sealed class CopyUiTests : IDisposable
{
    private const string Pwd = "cheval correct pile agrafe";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "sn-copy-" + Guid.NewGuid().ToString("N"));
    private readonly PortablePaths _paths;
    private readonly FakeDialogs _dialogs = new();
    private readonly VaultCryptoServices _crypto = new()
    {
        Kdf = new Argon2idKdf { AllowWeakParameters = true },
        Aead = new AesGcmCipher(),
        Hardware = new HardwareKeyRegistry([]),
        PasswordParameters = new Argon2idParameters(1024, 1, 1),
        RecoveryParameters = new Argon2idParameters(1024, 1, 1),
    };

    public CopyUiTests()
    {
        _paths = new PortablePaths(_root);
        _paths.EnsureCreated();
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); }
        catch (IOException) { }
    }

    private (VaultViewModel Vm, VaultView View, NoteMeta Note, NotebookNode Notebook) Open()
    {
        var session = VaultSession.Create(Path.Combine(_paths.Vaults, "c.snvault"), Pwd, _crypto, true).Session;
        var notebook = session.Catalog.AddNotebook(session.Catalog.AddFolder("Perso").Id, "Journal");
        var note = session.Catalog.AddNote(notebook.Id, "Ma note");
        session.SetNoteText(note.Id, "texte d'origine");
        session.AddAttachment(note.Id, "memo.txt", new MemoryStream("pièce"u8.ToArray()));
        session.Save();
        var vm = new VaultViewModel(session, _paths, new AppSettings(), new SafeLog(_paths.Logs), new BackupManager(_paths.Backups), _dialogs, _crypto, _ => { });
        var view = new VaultView { DataContext = vm };
        new Window { Content = view, Width = 1100, Height = 750 }.Show();
        return (vm, view, note, notebook);
    }

    private static TreeNodeViewModel Node(VaultViewModel vm, Guid id)
    {
        IEnumerable<TreeNodeViewModel> All(IEnumerable<TreeNodeViewModel> nodes) => nodes.SelectMany(n => new[] { n }.Concat(All(n.Children)));
        return All(vm.Roots).Single(n => n.Id == id);
    }

    [AvaloniaFact]
    public async Task Duplicating_a_note_proposes_a_name_copies_the_open_edits_and_selects_the_copy()
    {
        var (vm, _, note, _) = Open();
        vm.SelectedNode = Node(vm, note.Id);
        vm.OpenSelected();
        vm.Tabs.Single().Document.Text = "texte modifié, pas encore enregistré";

        _dialogs.PromptHandler = _ => null;                                    // cancelled: nothing copied
        await vm.DuplicateCommand.ExecuteAsync(null);
        Assert.Single(vm.Session.Catalog.Notes);

        string? proposed = null;
        _dialogs.PromptHandler = title => { proposed = title; return "Copie de travail"; };
        await vm.DuplicateCommand.ExecuteAsync(null);

        var copy = vm.Session.Catalog.Notes.Single(n => n.Title == "Copie de travail");
        Assert.Equal("Dupliquer", proposed);
        Assert.Equal("texte modifié, pas encore enregistré", vm.Session.GetNoteText(copy.Id)); // what was on screen
        Assert.Single(vm.Session.Catalog.AttachmentsOf(copy.Id));
        Assert.Equal(copy.Id, vm.SelectedNode!.Id);
        Assert.Contains("1 pièce(s) jointe(s)", vm.StatusMessage, StringComparison.Ordinal);
        Assert.StartsWith("●", vm.SaveState, StringComparison.Ordinal);
        vm.SaveAndClose();
    }

    [AvaloniaFact]
    public async Task Duplicating_a_notebook_copies_its_content_and_folders_are_refused()
    {
        var (vm, _, note, notebook) = Open();
        vm.SelectedNode = vm.Roots.Single();                                   // a folder
        await vm.DuplicateCommand.ExecuteAsync(null);
        Assert.Contains("une note ou un carnet", vm.StatusMessage, StringComparison.Ordinal);

        vm.SelectedNode = Node(vm, notebook.Id);
        _dialogs.PromptHandler = _ => "Journal bis";
        await vm.DuplicateCommand.ExecuteAsync(null);
        var copy = vm.Session.Catalog.Notebooks.Single(n => n.Name == "Journal bis");
        Assert.Equal(2, vm.Session.Catalog.Notebooks.Count);
        Assert.Equal("Ma note", Assert.Single(vm.Session.Catalog.NotesOf(copy.Id)).Title);
        Assert.Equal(2, vm.Roots.Single().Children.Count);
        Assert.Contains("1 note(s), 1 pièce(s) jointe(s)", vm.StatusMessage, StringComparison.Ordinal);
        Assert.Equal(note.NotebookId, notebook.Id);
        vm.SaveAndClose();
    }

    [AvaloniaFact]
    public async Task Rename_and_delete_work_on_notes_and_notebooks_including_an_open_tab()
    {
        var (vm, _, note, notebook) = Open();
        vm.SelectedNode = Node(vm, note.Id);
        vm.OpenSelected();
        var tab = vm.Tabs.Single();

        _dialogs.PromptHandler = _ => "Titre modifié";
        await vm.RenameCommand.ExecuteAsync(null);
        Assert.Equal("Titre modifié", note.Title);
        Assert.Equal("Titre modifié", tab.Title);                              // the open tab follows
        Assert.Equal("Titre modifié", Node(vm, note.Id).Name);

        vm.SelectedNode = Node(vm, notebook.Id);
        _dialogs.PromptHandler = _ => "Carnet renommé";
        await vm.RenameCommand.ExecuteAsync(null);
        Assert.Equal("Carnet renommé", notebook.Name);

        _dialogs.Confirms.Enqueue(false);                                      // refused: nothing deleted
        await vm.TrashCommand.ExecuteAsync(null);
        Assert.Empty(vm.Session.Catalog.TrashEntries());

        _dialogs.Confirms.Enqueue(true);
        await vm.TrashCommand.ExecuteAsync(null);
        Assert.Empty(vm.Tabs);                                                 // the note's tab closed with its notebook
        Assert.Equal("Carnet renommé", Assert.Single(vm.Session.Catalog.TrashEntries()).Name);
        Assert.Empty(vm.Roots.Single().Children);
        vm.SaveAndClose();
    }

    [AvaloniaFact]
    public void The_tree_offers_rename_duplicate_and_delete_by_right_click_and_delete_key()
    {
        var (vm, view, _, _) = Open();
        var tree = view.GetVisualDescendants().OfType<TreeView>().Single();
        var menu = Assert.IsType<ContextMenu>(tree.ContextMenu);
        Assert.Equal(["Renommer", "Dupliquer…", "Déplacer vers…", "Mettre à la corbeille"], menu.Items.OfType<MenuItem>().Select(i => i.Header as string));
        Assert.Contains(tree.KeyBindings, k => k.Gesture.Key == Avalonia.Input.Key.Delete);
        vm.SaveAndClose();
    }
}
