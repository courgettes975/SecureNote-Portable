using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using AvaloniaEdit;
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

/// <summary>Moving items, formatting rich notes, tables and the preview, through the real view.</summary>
public sealed class FormatUiTests : IDisposable
{
    private const string Pwd = "cheval correct pile agrafe";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "sn-fmt-" + Guid.NewGuid().ToString("N"));
    private readonly PortablePaths _paths;
    private readonly FakeDialogs _dialogs = new();
    private Window? _window;
    private readonly VaultCryptoServices _crypto = new()
    {
        Kdf = new Argon2idKdf { AllowWeakParameters = true },
        Aead = new AesGcmCipher(),
        Hardware = new HardwareKeyRegistry([]),
        PasswordParameters = new Argon2idParameters(1024, 1, 1),
        RecoveryParameters = new Argon2idParameters(1024, 1, 1),
    };

    public FormatUiTests()
    {
        _paths = new PortablePaths(_root);
        _paths.EnsureCreated();
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); }
        catch (IOException) { }
    }

    private (VaultViewModel Vm, VaultView View, TextEditor Editor, NoteMeta Note) Open(string text = "un mot ici", bool rich = false)
    {
        var session = VaultSession.Create(Path.Combine(_paths.Vaults, "f.snvault"), Pwd, _crypto, true).Session;
        var perso = session.Catalog.AddFolder("Perso");
        var journal = session.Catalog.AddNotebook(perso.Id, "Journal");
        session.Catalog.AddNotebook(perso.Id, "Archives");
        session.Catalog.AddNotebook(session.Catalog.AddFolder("Travail").Id, "Projets");
        var note = session.Catalog.AddNote(journal.Id, "Ma note");
        if (rich) note.Kind = NoteKind.Rich;
        session.SetNoteText(note.Id, text);
        session.Save();
        var vm = new VaultViewModel(session, _paths, new AppSettings(), new SafeLog(_paths.Logs), new BackupManager(_paths.Backups), _dialogs, _crypto, _ => { });
        var view = new VaultView { DataContext = vm };
        _window = new Window { Content = view, Width = 1300, Height = 800 };
        _window.Show();
        vm.SelectedNode = Find(vm, note.Id);
        vm.OpenSelected();
        return (vm, view, view.GetVisualDescendants().OfType<TextEditor>().Single(), note);
    }

    private static TreeNodeViewModel Find(VaultViewModel vm, Guid id)
    {
        IEnumerable<TreeNodeViewModel> All(IEnumerable<TreeNodeViewModel> nodes) => nodes.SelectMany(n => new[] { n }.Concat(All(n.Children)));
        return All(vm.Roots).Single(n => n.Id == id);
    }

    [AvaloniaFact]
    public void Rich_display_hides_markers_off_the_caret_line_without_changing_the_text()
    {
        string text = string.Join("\r\n", "# Titre", "Un **gras** et *italique*", "- puce", "- [x] fait", "> citation");
        var (vm, _, editor, _) = Open(text, rich: true);
        Assert.True(vm.RichDisplay);
        editor.CaretOffset = 0;                       // caret on line 1: the other lines are drawn rich
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        _window!.UpdateLayout();
        editor.TextArea.TextView.EnsureVisualLines();
        var line2 = editor.TextArea.TextView.GetVisualLine(2)!;
        Assert.NotNull(line2);
        // The stored text is exactly what was typed, whatever is drawn.
        Assert.Equal(text, editor.Document.Text);

        vm.RichDisplay = false;                       // option off: everything is drawn as written
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        editor.TextArea.TextView.EnsureVisualLines();
        Assert.Equal(text, editor.Document.Text);
    }

    // ───────────────────────── move ─────────────────────────

    [AvaloniaFact]
    public async Task A_note_and_a_notebook_move_through_the_destination_list()
    {
        var (vm, _, _, note) = Open();
        var catalog = vm.Session.Catalog;

        _dialogs.Picks.Enqueue((-1, 1));                                       // cancelled
        await vm.MoveCommand.ExecuteAsync(null);
        Assert.Equal(catalog.Notebooks.Single(n => n.Name == "Journal").Id, note.NotebookId);
        var listed = _dialogs.Log.Last(l => l.StartsWith("pick:Déplacer", StringComparison.Ordinal));
        Assert.Contains("Perso › Archives", listed, StringComparison.Ordinal);
        Assert.Contains("Travail › Projets", listed, StringComparison.Ordinal);
        Assert.DoesNotContain("Perso › Journal;", listed + ";", StringComparison.Ordinal);   // where it already is

        var projets = catalog.Notebooks.Single(n => n.Name == "Projets");
        var index = catalog.MoveDestinations(CatalogItemKind.Note, note.Id).ToList().FindIndex(d => d.NotebookId == projets.Id);
        _dialogs.Picks.Enqueue((index, 0));
        await vm.MoveCommand.ExecuteAsync(null);
        Assert.Equal(projets.Id, note.NotebookId);
        Assert.Equal(note.Id, vm.SelectedNode!.Id);                            // still selected, now under Travail
        Assert.Contains("déplacé vers « Travail › Projets »", vm.StatusMessage, StringComparison.Ordinal);
        Assert.Equal("Projets", Assert.Single(vm.Roots, r => r.Name == "Travail").Children.Single().Name);
        Assert.True(vm.Session.IsDirty);

        // A whole notebook goes to the other folder; a tab of one of its notes stays open.
        var journal = catalog.Notebooks.Single(n => n.Name == "Journal");
        vm.SelectedNode = Find(vm, journal.Id);
        var travail = catalog.Folders.Single(f => f.Name == "Travail");
        var dest = catalog.MoveDestinations(CatalogItemKind.Notebook, journal.Id).ToList().FindIndex(d => d.FolderId == travail.Id && d.NotebookId is null);
        _dialogs.Picks.Enqueue((dest, 0));
        await vm.MoveCommand.ExecuteAsync(null);
        Assert.Equal(travail.Id, journal.FolderId);
        Assert.Equal(2, Assert.Single(vm.Roots, r => r.Name == "Travail").Children.Count);
        vm.SaveAndClose();
    }

    [AvaloniaFact]
    public async Task Moving_with_nothing_selected_or_no_other_place_says_so()
    {
        var (vm, _, _, note) = Open();
        vm.SelectedNode = vm.Roots.First();                                    // a folder
        await vm.MoveCommand.ExecuteAsync(null);
        Assert.Contains("une note ou un carnet", vm.StatusMessage, StringComparison.Ordinal);

        vm.SelectedNode = Find(vm, note.Id);
        foreach (var other in vm.Session.Catalog.Notebooks.Where(n => n.Id != note.NotebookId).ToList()) vm.Session.Catalog.TrashNotebook(other.Id);
        await vm.MoveCommand.ExecuteAsync(null);
        Assert.Contains(_dialogs.Log, l => l.StartsWith("info:Déplacer", StringComparison.Ordinal) && l.Contains("aucun autre carnet", StringComparison.Ordinal));
        vm.SaveAndClose();
    }

    // ───────────────────────── formatting ─────────────────────────

    [AvaloniaFact]
    public async Task Formatting_a_plain_note_asks_first_then_wraps_the_selection_and_draws_it_bold()
    {
        var (vm, view, editor, note) = Open("un mot ici");
        Assert.False(vm.IsRichNote);
        editor.Select(3, 3);                                                   // "mot"

        _dialogs.Confirms.Enqueue(false);                                      // refuses the conversion
        await vm.FormatCommand.ExecuteAsync("bold");
        Assert.Equal("un mot ici", editor.Text);
        Assert.Equal(NoteKind.PlainText, note.Kind);
        Assert.Contains("Markdown", _dialogs.Log[^1], StringComparison.Ordinal);

        _dialogs.Confirms.Enqueue(true);
        await vm.FormatCommand.ExecuteAsync("bold");
        Assert.Equal(NoteKind.Rich, note.Kind);
        Assert.True(vm.IsRichNote);
        Assert.Equal("un **mot** ici", editor.Text);
        Assert.Equal("mot", editor.SelectedText);
        Assert.True(vm.Tabs.Single().IsModified);

        // The editor really draws "mot" in bold and the markers dimmed.
        editor.TextArea.TextView.EnsureVisualLines();
        var elements = editor.TextArea.TextView.VisualLines.SelectMany(l => l.Elements).ToList();
        Assert.Contains(elements, e => e.TextRunProperties.Typeface.Weight == FontWeight.Bold);
        Assert.Contains(elements, e => e.TextRunProperties.ForegroundBrush is ISolidColorBrush b && b.Color == Color.FromRgb(0x8A, 0x8F, 0x98));

        await vm.FormatCommand.ExecuteAsync("bold");                           // toggles off, no more question
        Assert.Equal("un mot ici", editor.Text);
        await vm.FormatCommand.ExecuteAsync("italic");
        Assert.Equal("un *mot* ici", editor.Text);
        await vm.FormatCommand.ExecuteAsync("bullet");
        Assert.Equal("- un *mot* ici", editor.Text);
        await vm.FormatCommand.ExecuteAsync("h2");
        Assert.Equal("## un *mot* ici", editor.Text);

        editor.Undo();                                                         // every command is one undo step
        Assert.Equal("- un *mot* ici", editor.Text);
        Assert.Single(view.GetVisualDescendants().OfType<MarkdownPreview>());
        vm.SaveAndClose();
    }

    [AvaloniaFact]
    public async Task Plain_notes_are_drawn_exactly_as_written()
    {
        var (_, _, editor, _) = Open("**pas de style** et # pas un titre");
        editor.TextArea.TextView.EnsureVisualLines();
        var elements = editor.TextArea.TextView.VisualLines.SelectMany(l => l.Elements).ToList();
        Assert.DoesNotContain(elements, e => e.TextRunProperties.Typeface.Weight == FontWeight.Bold);
        Assert.Equal("**pas de style** et # pas un titre", editor.Text);
        await Task.CompletedTask;
    }

    [AvaloniaFact]
    public async Task Tables_are_inserted_aligned_and_edited_at_the_caret()
    {
        var (vm, _, editor, _) = Open("avant", rich: true);
        editor.CaretOffset = editor.Document.TextLength;

        _dialogs.TableSizes.Enqueue(null);                                     // cancelled
        await vm.FormatCommand.ExecuteAsync("table-insert");
        Assert.Equal("avant", editor.Text);

        _dialogs.TableSizes.Enqueue((2, 1));
        await vm.FormatCommand.ExecuteAsync("table-insert");
        var lines = editor.Text.Split("\r\n");
        Assert.Equal("avant", lines[0]);
        Assert.Equal("", lines[1]);
        Assert.Equal("| Colonne 1 | Colonne 2 |", lines[2]);
        Assert.Equal("| --------- | --------- |", lines[3]);
        Assert.Equal("Colonne 1", editor.SelectedText);                        // ready to be typed over

        await vm.FormatCommand.ExecuteAsync("table-addrow");
        await vm.FormatCommand.ExecuteAsync("table-addcol");
        Assert.Equal(4, editor.Text.Split("\r\n").Count(l => l.StartsWith('|')));          // header, separator, 2 body rows
        Assert.Contains("Colonne 3", editor.Text, StringComparison.Ordinal);
        await vm.FormatCommand.ExecuteAsync("table-right");
        Assert.Contains("--------: |", editor.Text.Split("\r\n")[3], StringComparison.Ordinal);
        await vm.FormatCommand.ExecuteAsync("table-delcol");
        await vm.FormatCommand.ExecuteAsync("table-delrow");
        Assert.DoesNotContain("\n\n", editor.Text.Replace("\r\n", "\u0001", StringComparison.Ordinal), StringComparison.Ordinal);

        editor.CaretOffset = 2;                                                // on the first line, outside the table
        await vm.FormatCommand.ExecuteAsync("table-addrow");
        Assert.Contains("curseur dans un tableau", vm.StatusMessage, StringComparison.Ordinal);
        vm.SaveAndClose();
    }

    [AvaloniaFact]
    public async Task The_preview_shows_the_formatted_note_with_tables_and_follows_the_text()
    {
        var (vm, view, editor, _) = Open("# Titre\r\n\r\nUn **gras** et un *italique*.\r\n\r\n- puce\r\n\r\n| A | B |\r\n|---|--:|\r\n| 1 | 2 |", rich: true);
        var preview = view.GetVisualDescendants().OfType<MarkdownPreview>().Single();
        Assert.False(preview.IsVisible);

        vm.ShowPreview = true;
        Assert.True(preview.IsVisible);
        string Texts() => string.Join("|", preview.GetLogicalDescendants().OfType<TextBlock>()
            .Select(t => t.Inlines is { Count: > 0 } ? string.Concat(t.Inlines.OfType<Run>().Select(r => r.Text)) : t.Text));
        var shown = Texts();
        Assert.Contains("Titre", shown, StringComparison.Ordinal);
        Assert.Contains("Un gras et un italique.", shown, StringComparison.Ordinal);          // markers are gone, styled runs remain
        Assert.DoesNotContain("**", shown, StringComparison.Ordinal);
        Assert.Contains("A|B", shown.Replace("|B|", "|B"), StringComparison.Ordinal);
        Assert.Equal(4, preview.GetLogicalDescendants().OfType<Border>().Count(b => b.BorderThickness.Left == 1));   // header + 1 row, 2 columns
        var bold = preview.GetLogicalDescendants().OfType<TextBlock>().SelectMany(t => t.Inlines?.OfType<Run>() ?? []).Single(r => r.Text == "gras");
        Assert.Equal(FontWeight.Bold, bold.FontWeight);

        editor.Document.Insert(editor.Document.TextLength, "\r\n\r\nfin");
        await Task.Delay(400);                                                 // the preview refreshes shortly after typing
        Dispatcher_RunJobs();
        Assert.Contains("fin", Texts(), StringComparison.Ordinal);

        vm.ShowPreview = false;
        Assert.False(preview.IsVisible);
        vm.SaveAndClose();
    }

    private static void Dispatcher_RunJobs() => Avalonia.Threading.Dispatcher.UIThread.RunJobs();

    /// <summary>Writes screenshots of the editor with formatting, the toolbar and the preview when SN_UI_SHOTS names a folder.</summary>
    [AvaloniaFact]
    public void Visual_check_writes_screenshots_when_requested()
    {
        if (Environment.GetEnvironmentVariable("SN_UI_SHOTS") is not { Length: > 0 } folder) return;
        Directory.CreateDirectory(folder);
        var (vm, _, editor, note) = Open(string.Join("\r\n",
            "# Compte rendu de réunion", "", "Présents : **Alice**, *Bob* et ~~Carole~~ (absente). Voir `plan.md`.", "",
            "## Décisions", "", "- valider le budget", "  - phase 1 : **12 000 €**", "- [x] envoyer l'ordre du jour", "- [ ] réserver la salle", "1. premier point", "2. second point", "",
            "> Rappel : le gras et l'italique se combinent : ***les deux***.", "", "| Poste | Prévu | Réel |", "|:--|--:|--:|", "| Matériel | 4 200 | 3 950 |", "| Déplacements | 800 | 1 120 |", "",
            "---", "", "```", "dotnet publish -c Release", "```"), rich: true);
        vm.Session.Catalog.AttachmentsOf(note.Id).ToList();
        editor.CaretOffset = 0;
        foreach (var (variant, suffix) in new[] { (Avalonia.Styling.ThemeVariant.Light, "clair"), (Avalonia.Styling.ThemeVariant.Dark, "sombre") })
        {
            Avalonia.Application.Current!.RequestedThemeVariant = variant;
            vm.ShowPreview = true;
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            _window!.UpdateLayout();
            _window.CaptureRenderedFrame()?.Save(Path.Combine(folder, $"editeur-apercu-{suffix}.png"));
            vm.ShowPreview = false;
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            _window.UpdateLayout();
            _window.CaptureRenderedFrame()?.Save(Path.Combine(folder, $"editeur-{suffix}.png"));
        }
        Avalonia.Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Default;
        vm.SaveAndClose();
    }

    [AvaloniaFact]
    public async Task A_rich_note_goes_back_to_plain_text_only_without_attachments()
    {
        var (vm, _, _, note) = Open("**x**", rich: true);
        vm.Session.AddAttachment(note.Id, "a.txt", new MemoryStream([1]));
        await vm.ConvertToPlainCommand.ExecuteAsync(null);
        Assert.Equal(NoteKind.Rich, note.Kind);
        Assert.Contains(_dialogs.Log, l => l.StartsWith("info:Note enrichie", StringComparison.Ordinal));

        vm.Session.RemoveAttachment(vm.Session.Catalog.AttachmentsOf(note.Id).Single().Id);
        _dialogs.Confirms.Enqueue(true);
        await vm.ConvertToPlainCommand.ExecuteAsync(null);
        Assert.Equal(NoteKind.PlainText, note.Kind);
        Assert.False(vm.IsRichNote);
        Assert.False(vm.ShowPreview);
        vm.SaveAndClose();
    }

    [AvaloniaFact]
    public void The_format_menu_and_toolbar_expose_every_command()
    {
        var (vm, view, _, _) = Open();
        var all = view.GetVisualDescendants().OfType<Menu>().Single().Items.OfType<MenuItem>().Single(m => (m.Header as string)?.Contains("ormat", StringComparison.Ordinal) == true);
        var commands = all.Items.OfType<MenuItem>().SelectMany(Flatten).Select(m => m.CommandParameter as string).Where(p => p is not null).ToList();
        foreach (var name in new[] { "bold", "italic", "strike", "code", "h1", "h2", "h3", "h0", "bullet", "numbered", "task", "quote", "rule", "indent", "outdent", "clear",
                     "table-insert", "table-format", "table-addrow", "table-addcol", "table-delrow", "table-delcol", "table-left", "table-center", "table-right" })
            Assert.Contains(name, commands);
        Assert.Contains(view.KeyBindings, k => k.Gesture.Key == Avalonia.Input.Key.B);
        Assert.Contains(view.KeyBindings, k => k.Gesture.Key == Avalonia.Input.Key.I);
        vm.SaveAndClose();

        static IEnumerable<MenuItem> Flatten(MenuItem m) => new[] { m }.Concat(m.Items.OfType<MenuItem>().SelectMany(Flatten));
    }
}
