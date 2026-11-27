using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using AvaloniaEdit;
using SecureNote.App.Services;
using SecureNote.App.ViewModels;
using SecureNote.App.Views;
using SecureNote.Core.Diagnostics;
using SecureNote.Core.Model;
using SecureNote.Core.Portable;
using SecureNote.Core.Settings;
using SecureNote.Core.Text;
using SecureNote.Crypto;
using SecureNote.Hardware;
using SecureNote.Hardware.Simulated;
using SecureNote.Vault.Format;
using SecureNote.Vault;
using SecureNote.Vault.Storage;
using SecureNote.Vault.Transfer;

[assembly: AvaloniaTestApplication(typeof(SecureNote.App.Tests.TestAppBuilder))]

namespace SecureNote.App.Tests;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp()
    {
        var builder = AppBuilder.Configure<SecureNote.App.App>();
        // With SN_UI_SHOTS set, real rendering (Skia) is enabled so that screenshots can be captured for a visual check.
        return Environment.GetEnvironmentVariable("SN_UI_SHOTS") is { Length: > 0 }
            ? builder.UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            : builder.UseHeadless(new AvaloniaHeadlessPlatformOptions());
    }
}

public sealed class UiTests : IDisposable
{
    private const string Pwd = "cheval correct pile agrafe";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "sn-ui-" + Guid.NewGuid().ToString("N"));
    private readonly PortablePaths _paths;
    private readonly AppSettings _settings = new();
    private readonly SafeLog _log;
    private readonly FakeDialogs _dialogs = new();
    private readonly SimulatedHardwareKeyProvider _sim = new();
    private readonly VaultCryptoServices _crypto;

    private VaultCryptoServices BuildCrypto() => new()
    {
        Kdf = new Argon2idKdf { AllowWeakParameters = true },
        Aead = new AesGcmCipher(),
        Hardware = new HardwareKeyRegistry([_sim]),
        PasswordParameters = new Argon2idParameters(1024, 1, 1),
        RecoveryParameters = new Argon2idParameters(1024, 1, 1),
    };

    public UiTests()
    {
        _crypto = BuildCrypto();
        _paths = new PortablePaths(_root);
        _paths.EnsureCreated();
        _log = new SafeLog(_paths.Logs);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); }
        catch (IOException) { }
    }

    private string VaultPath => Path.Combine(_paths.Vaults, "ui.snvault");

    /// <summary>Vault with Perso › Journal › "Ma note", shown in a real (headless) VaultView.</summary>
    private (VaultViewModel Vm, VaultView View, TextEditor Editor, NoteMeta Note, Window Window) OpenVaultView(string text = "Bonjour\r\nligne 2")
    {
        var session = VaultSession.Create(VaultPath, Pwd, _crypto, true).Session;
        var folder = session.Catalog.AddFolder("Perso");
        var nb = session.Catalog.AddNotebook(folder.Id, "Journal");
        var note = session.Catalog.AddNote(nb.Id, "Ma note");
        session.SetNoteText(note.Id, text);
        session.Save();
        var vm = new VaultViewModel(session, _paths, _settings, _log, new BackupManager(_paths.Backups), _dialogs, _crypto, _ => { });
        var view = new VaultView { DataContext = vm };
        var window = new Window { Content = view, Width = 1100, Height = 750 };
        window.Show();
        vm.SelectedNode = vm.Roots.Single().Children.Single().Children.Single();
        vm.OpenSelected();
        var editor = view.GetVisualDescendants().OfType<TextEditor>().Single();
        return (vm, view, editor, note, window);
    }

    // ───────────────────────── welcome ─────────────────────────

    [AvaloniaFact]
    public void Welcome_view_loads_and_lists_medium_information()
    {
        var vm = new WelcomeViewModel(_paths, _settings, _log, _crypto, new UnlockThrottle(), _dialogs, _ => { }, null, null);
        var window = new Window { Content = new WelcomeView { DataContext = vm } };
        window.Show();
        Assert.Contains("Support :", vm.MediumText, StringComparison.Ordinal);
        vm.NewPassword = "azerty";
        Assert.Equal(0, vm.StrengthValue);
        vm.NewPassword = Pwd;
        Assert.True(vm.StrengthValue >= 2);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Create_flow_requires_a_tested_recovery_code_before_opening()
    {
        VaultSession? opened = null;
        var vm = new WelcomeViewModel(_paths, _settings, _log, _crypto, new UnlockThrottle(), _dialogs, s => opened = s, null, null)
        {
            NewVaultName = "ui",
            NewPassword = Pwd,
            NewPasswordConfirm = Pwd,
        };
        await vm.CreateCommand.ExecuteAsync(null);
        Assert.Equal("", vm.CreateError);
        Assert.True(vm.IsRecoveryStepVisible);
        Assert.Null(opened);
        var code = vm.PendingRecoveryCode;
        await vm.CopyRecoveryCodeCommand.ExecuteAsync(null);
        Assert.Equal(code, _dialogs.Clipboard);

        vm.RecoveryConfirmInput = RecoveryCode.Generate(); // a wrong code must not pass the test
        await vm.ConfirmRecoveryCommand.ExecuteAsync(null);
        Assert.True(vm.IsRecoveryStepVisible);
        Assert.NotEqual("", vm.RecoveryError);

        vm.RecoveryConfirmInput = code;
        await vm.ConfirmRecoveryCommand.ExecuteAsync(null);
        Assert.False(vm.IsRecoveryStepVisible);
        Assert.Equal("", vm.PendingRecoveryCode);
        Assert.Null(_dialogs.Clipboard); // the copied code does not stay in the clipboard
        Assert.NotNull(opened);
        opened!.Dispose();

        // Stored relative to the portable root, so a drive letter change does not break it.
        Assert.Equal(Path.Combine("Data", "Vaults", "ui.snvault"), _settings.RecentVaults[0]);
    }

    [AvaloniaFact]
    public async Task Creating_without_recovery_needs_an_explicit_confirmation()
    {
        VaultSession? opened = null;
        var vm = new WelcomeViewModel(_paths, _settings, _log, _crypto, new UnlockThrottle(), _dialogs, s => opened = s, null, null)
        {
            NewVaultName = "sans", NewPassword = Pwd, NewPasswordConfirm = Pwd, WithRecoveryCode = false,
        };
        _dialogs.Confirms.Enqueue(false);
        await vm.CreateCommand.ExecuteAsync(null);
        Assert.Null(opened);
        Assert.False(File.Exists(Path.Combine(_paths.Vaults, "sans.snvault")));

        _dialogs.Confirms.Enqueue(true);
        await vm.CreateCommand.ExecuteAsync(null);
        Assert.NotNull(opened);
        Assert.False(opened!.HasRecoveryPath);
        opened.Dispose();
    }

    [AvaloniaFact]
    public async Task Wrong_password_shows_generic_error_and_throttles()
    {
        VaultSession.Create(VaultPath, Pwd, _crypto, false).Session.Dispose();
        VaultSession? opened = null;
        var vm = new WelcomeViewModel(_paths, _settings, _log, _crypto, new UnlockThrottle(), _dialogs, s => opened = s, VaultPath, null);
        for (int i = 0; i < 4; i++)
        {
            vm.OpenPassword = "mauvais mot de passe";
            await vm.OpenCommand.ExecuteAsync(null);
        }
        Assert.Null(opened);
        vm.OpenPassword = Pwd;
        await vm.OpenCommand.ExecuteAsync(null);
        Assert.Contains("Trop de tentatives", vm.OpenError, StringComparison.Ordinal);
        Assert.Null(opened);
    }

    // ───────────────────────── vault: tabs, save ─────────────────────────

    [AvaloniaFact]
    public async Task Vault_view_opens_a_note_in_a_tab_edits_saves_and_reopens()
    {
        var (vm, _, editor, note, window) = OpenVaultView();
        var tab = Assert.Single(vm.Tabs);
        Assert.Same(tab.Document, editor.Document);
        Assert.Equal("Bonjour\r\nligne 2", editor.Text);
        foreach (var part in new[] { "Ligne 1", "UTF-8", "CRLF", "INS", "100 %", "16 caractères" })
            Assert.Contains(part, vm.CaretStatus, StringComparison.Ordinal);

        editor.Document.Insert(editor.Document.TextLength, "\r\nligne 3 é€");
        Assert.True(tab.IsModified);
        Assert.EndsWith("●", tab.Header, StringComparison.Ordinal);
        Assert.StartsWith("●", vm.SaveState, StringComparison.Ordinal);
        vm.SaveCommand.Execute(null);
        Assert.False(tab.IsModified);
        Assert.StartsWith("✔", vm.SaveState, StringComparison.Ordinal);
        Assert.Single(Directory.GetFiles(_paths.Backups, "*.snbak"));

        vm.ZoomInCommand.Execute(null);
        Assert.NotEqual(100, vm.ZoomPercent);
        Assert.DoesNotContain("100 %", vm.CaretStatus, StringComparison.Ordinal);
        vm.ZoomResetCommand.Execute(null);
        Assert.Equal(100, vm.ZoomPercent);

        vm.SaveAndClose();
        Assert.True(vm.Session.IsLocked);
        window.Close();

        using var reopened = await VaultSession.OpenAsync(VaultPath, new UnlockRequest { Password = Pwd }, _crypto);
        Assert.Equal("Bonjour\r\nligne 2\r\nligne 3 é€", reopened.GetNoteText(note.Id));
    }

    [AvaloniaFact]
    public async Task Closing_a_modified_tab_asks_cancel_discard_or_save()
    {
        var (vm, _, editor, note, _) = OpenVaultView("origine");
        var tab = vm.Tabs.Single();

        editor.Document.Insert(0, "A");
        _dialogs.Choices.Enqueue(2); // Annuler
        await tab.CloseCommand.ExecuteAsync(null);
        Assert.Single(vm.Tabs);
        Assert.True(tab.IsModified);

        _dialogs.Choices.Enqueue(1); // Ne pas enregistrer
        await tab.CloseCommand.ExecuteAsync(null);
        Assert.Empty(vm.Tabs);
        Assert.Equal("origine", vm.Session.GetNoteText(note.Id));

        vm.OpenSelected();
        tab = vm.Tabs.Single();
        tab.Document.Insert(0, "B");
        _dialogs.Choices.Enqueue(0); // Enregistrer
        await vm.CloseCurrentTabCommand.ExecuteAsync(null);
        Assert.Empty(vm.Tabs);
        Assert.False(vm.Session.IsDirty);
        Assert.Equal("Borigine", vm.Session.GetNoteText(note.Id));

        // An unmodified tab closes without any question.
        vm.OpenSelected();
        await vm.Tabs.Single().CloseCommand.ExecuteAsync(null);
        Assert.Empty(vm.Tabs);
        Assert.Equal(3, _dialogs.Log.Count(l => l.StartsWith("choose:", StringComparison.Ordinal)));
    }

    // ───────────────────────── encodings ─────────────────────────

    [AvaloniaFact]
    public async Task Convert_lists_lost_characters_and_changes_nothing_when_cancelled()
    {
        var (vm, _, editor, note, _) = OpenVaultView("Prix 10 € 漢");

        _dialogs.Confirms.Enqueue(false);
        await vm.ConvertToCommand.ExecuteAsync(EncodingCatalog.Iso88591Id);
        Assert.Equal("Prix 10 € 漢", editor.Text);
        Assert.Equal(EncodingCatalog.Utf8Id, note.EncodingId);
        Assert.Contains("U+20AC", _dialogs.Log[^1], StringComparison.Ordinal);
        Assert.Contains("U+6F22", _dialogs.Log[^1], StringComparison.Ordinal);

        _dialogs.Confirms.Enqueue(true);
        await vm.ConvertToCommand.ExecuteAsync(EncodingCatalog.Iso88591Id);
        Assert.Equal("Prix 10 ? ?", editor.Text);
        Assert.Equal(EncodingCatalog.Iso88591Id, note.EncodingId);
        Assert.Contains("ISO-8859-1", vm.CaretStatus, StringComparison.Ordinal);

        // Lossless conversion asks nothing.
        int questions = _dialogs.Log.Count;
        await vm.ConvertToCommand.ExecuteAsync(EncodingCatalog.Utf16LeId);
        Assert.Equal(questions, _dialogs.Log.Count);
        Assert.Equal(EncodingCatalog.Utf16LeId, note.EncodingId);
        Assert.True(vm.Session.IsDirty);
    }

    [AvaloniaFact]
    public async Task Interpret_as_rereads_the_bytes_and_is_distinct_from_convert()
    {
        // A Windows-1252 file wrongly read as UTF-8 would show "Ã©"; here we repair the opposite mistake.
        var (vm, _, editor, note, _) = OpenVaultView("Ã©tÃ©");
        note.EncodingId = EncodingCatalog.Windows1252Id;

        _dialogs.Confirms.Enqueue(true);
        await vm.InterpretAsCommand.ExecuteAsync(EncodingCatalog.Utf8Id);
        Assert.Equal("été", editor.Text);
        Assert.Equal(EncodingCatalog.Utf8Id, note.EncodingId);
        Assert.Contains("Aperçu", _dialogs.Log[^1], StringComparison.Ordinal);

        // Text that does not fit its declared encoding cannot be re-read byte for byte: explained, not attempted.
        editor.Document.Text = "漢";
        note.EncodingId = EncodingCatalog.Windows1252Id;
        await vm.InterpretAsCommand.ExecuteAsync(EncodingCatalog.Utf8Id);
        Assert.StartsWith("info:", _dialogs.Log[^1], StringComparison.Ordinal);
        Assert.Equal("漢", editor.Text);
    }

    [AvaloniaFact]
    public void Line_endings_and_bom_are_changed_from_the_encoding_menu()
    {
        var (vm, view, editor, note, _) = OpenVaultView("a\r\nb\nc");
        Assert.Contains("Mixte", vm.CaretStatus, StringComparison.Ordinal);
        vm.ConvertLineEndingsCommand.Execute(LineEnding.Lf);
        Assert.Equal("a\nb\nc", editor.Text);
        Assert.Equal(LineEnding.Lf, note.LineEnding);
        Assert.Contains("| LF |", vm.CaretStatus, StringComparison.Ordinal);

        vm.ToggleBomCommand.Execute(null);
        Assert.True(note.HasBom);
        Assert.Contains("UTF-8 BOM", vm.CaretStatus, StringComparison.Ordinal);

        // The Encodage menu offers both operations with the main encodings and the other code pages.
        var interpret = view.FindControl<MenuItem>("InterpretMenu")!;
        var convert = view.FindControl<MenuItem>("ConvertMenu")!;
        Assert.Equal(13, interpret.Items.Count); // 11 encodings + separator + "Autres pages de codes"
        Assert.Equal(13, convert.Items.Count);
        var others = Assert.IsType<MenuItem>(convert.Items[12]);
        Assert.True(others.Items.Count > 40);

        vm.ShowInvisibles = true;
        vm.SetTabWidthCommand.Execute("8");
        Assert.True(editor.Options.ShowSpaces && editor.Options.ShowTabs && editor.Options.ShowEndOfLine);
        Assert.Equal(8, editor.Options.IndentationSize);
    }

    // ───────────────────────── import / export ─────────────────────────

    [AvaloniaFact]
    public async Task Import_txt_detects_encoding_and_export_asks_before_losing_characters()
    {
        var (vm, _, editor, _, _) = OpenVaultView();
        var source = Path.Combine(_root, "ancien.txt");
        File.WriteAllBytes(source, TextCodec.Encode("Élève 漢\nfin", EncodingCatalog.Utf16BeId, true));

        _dialogs.TextFiles.Enqueue([source]);
        await vm.ImportTxtCommand.ExecuteAsync(null);
        Assert.Equal(2, vm.Tabs.Count);
        Assert.Equal("ancien", vm.SelectedTab!.Title);
        Assert.Equal("Élève 漢\nfin", editor.Text);
        Assert.Contains("UTF-16 Big Endian BOM", vm.CaretStatus, StringComparison.Ordinal);
        Assert.Contains("| LF |", vm.CaretStatus, StringComparison.Ordinal);

        // Export to Windows-1252: the user is warned and refuses → nothing is written.
        var outDir = Path.Combine(_root, "export");
        var options = new TxtExportOptions { EncodingId = EncodingCatalog.Windows1252Id, CreateFolderStructure = false };
        _dialogs.ExportOptions.Enqueue(options);
        _dialogs.Confirms.Enqueue(false);
        await vm.ExportCurrentNoteCommand.ExecuteAsync(null);
        Assert.False(Directory.Exists(outDir));
        Assert.Contains("ancien", _dialogs.Log[^1], StringComparison.Ordinal);

        // Whole vault, each note's own encoding, with folders and index.
        _dialogs.ExportOptions.Enqueue(new TxtExportOptions { WriteIndex = true });
        _dialogs.Folders.Enqueue(outDir);
        await vm.ExportVaultCommand.ExecuteAsync(null);
        var exported = Path.Combine(outDir, "Perso", "Journal", "ancien.txt");
        Assert.Equal(File.ReadAllBytes(source), File.ReadAllBytes(exported));
        Assert.True(File.Exists(Path.Combine(outDir, "Perso", "Journal", "Ma note.txt")));
        Assert.True(File.Exists(Path.Combine(outDir, "index.txt")));
        Assert.Contains("EN CLAIR", vm.StatusMessage, StringComparison.Ordinal);
    }

    // ───────────────────────── search, go to line ─────────────────────────

    [AvaloniaFact]
    public async Task Vault_search_finds_unsaved_text_and_navigates_to_the_match()
    {
        var (vm, _, editor, _, _) = OpenVaultView("première\r\nune aiguille ici");
        var other = vm.Session.Catalog.AddNote(vm.Session.Catalog.Notebooks.Single().Id, "Autre");
        vm.Session.SetNoteText(other.Id, "rien");
        editor.Document.Insert(0, "AIGUILLE en tête\r\n"); // not saved yet

        vm.SearchQuery = "aiguille";
        vm.SearchCommand.Execute(null);
        Assert.Equal(2, vm.SearchResults.Count);
        Assert.Contains("2 résultat(s) dans tout le coffre, 1 note(s)", vm.SearchSummary, StringComparison.Ordinal);

        vm.SelectedSearchResult = vm.SearchResults[1];
        Assert.Equal("aiguille", editor.SelectedText);
        Assert.Contains("Ligne 3", vm.CaretStatus, StringComparison.Ordinal);

        vm.SearchCaseSensitive = true;
        vm.SearchCommand.Execute(null);
        Assert.Single(vm.SearchResults);

        vm.SearchRegex = true;
        vm.SearchQuery = "(";
        vm.SearchCommand.Execute(null);
        Assert.Empty(vm.SearchResults);
        Assert.Contains("invalide", vm.SearchSummary, StringComparison.Ordinal);

        _dialogs.Prompts.Enqueue("2");
        await vm.GoToLineCommand.ExecuteAsync(null);
        Assert.Contains("Ligne 2 | Col. 1 ", vm.CaretStatus, StringComparison.Ordinal);
        _dialogs.Prompts.Enqueue("999");
        await vm.GoToLineCommand.ExecuteAsync(null);
        Assert.Contains("invalide", vm.StatusMessage, StringComparison.Ordinal);
    }

    // ───────────────────────── recycle bin ─────────────────────────

    [AvaloniaFact]
    public async Task Recycle_bin_restores_and_permanently_deletes()
    {
        var (vm, _, _, note, _) = OpenVaultView();
        vm.SelectedNode = vm.Roots.Single().Children.Single(); // the notebook
        _dialogs.Confirms.Enqueue(true);
        await vm.TrashCommand.ExecuteAsync(null);
        Assert.Empty(vm.Tabs);
        Assert.Empty(vm.Roots.Single().Children);

        _dialogs.Picks.Enqueue((0, 0));  // Restaurer
        _dialogs.Picks.Enqueue((-1, 3)); // (bin now empty → info dialog, loop ends before this is used)
        await vm.TrashBinCommand.ExecuteAsync(null);
        Assert.Contains("Carnet — Journal", _dialogs.Log.First(l => l.StartsWith("pick:", StringComparison.Ordinal)), StringComparison.Ordinal);
        var restored = vm.Roots.Single().Children.Single().Children.Single();
        Assert.Equal("Ma note", restored.Name);
        Assert.Null(note.TrashedUtc);

        vm.SelectedNode = restored;
        _dialogs.Confirms.Enqueue(true);
        await vm.TrashCommand.ExecuteAsync(null);
        _dialogs.Picks.Clear();
        _dialogs.Picks.Enqueue((0, 1));  // Supprimer définitivement
        _dialogs.Confirms.Enqueue(true);
        await vm.TrashBinCommand.ExecuteAsync(null);
        Assert.Empty(vm.Session.Catalog.Notes);
        vm.SaveCommand.Execute(null);
        Assert.False(vm.Session.IsDirty);
    }

    // ───────────────────────── shell ─────────────────────────

    [AvaloniaFact]
    public void Shell_locks_and_returns_to_welcome()
    {
        var session = VaultSession.Create(VaultPath, Pwd, _crypto, true).Session;
        _settings.AutoLockMinutes = 10;
        var shell = new MainWindowViewModel(_paths, _settings, _log, _crypto, new UnlockThrottle(), new BackupManager(_paths.Backups), _dialogs);
        var welcome = Assert.IsType<WelcomeViewModel>(shell.CurrentPage);

        typeof(MainWindowViewModel).GetMethod("ShowVault", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(shell, [session]);
        Assert.IsType<VaultViewModel>(shell.CurrentPage);

        shell.CheckAutoLock(); // recent activity: stays open
        Assert.IsType<VaultViewModel>(shell.CurrentPage);
        _settings.AutoLockMinutes = 0; // disabled: never locks
        shell.CheckAutoLock();
        Assert.IsType<VaultViewModel>(shell.CurrentPage);

        shell.LockCurrent("test");
        var after = Assert.IsType<WelcomeViewModel>(shell.CurrentPage);
        Assert.NotSame(welcome, after);
        Assert.Equal("test", after.Notice);
        Assert.True(session.IsLocked);
        Assert.Equal(session.FilePath, after.SelectedVault!.FullPath);
    }
}
