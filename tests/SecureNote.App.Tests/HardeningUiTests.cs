using System.Reflection;
using System.Text.RegularExpressions;
using Avalonia.Headless.XUnit;
using SecureNote.App.ViewModels;
using SecureNote.Core.Diagnostics;
using SecureNote.Core.Portable;
using SecureNote.Core.Settings;
using SecureNote.Crypto;
using SecureNote.Hardware;
using SecureNote.Vault;
using SecureNote.Vault.Format;
using SecureNote.Vault.Storage;

namespace SecureNote.App.Tests;

/// <summary>Automatic lock triggers, autosave, settings, master key rotation and repair, through the view models.</summary>
public sealed class HardeningUiTests : IDisposable
{
    private const string Pwd = "cheval correct pile agrafe";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "sn-hard-" + Guid.NewGuid().ToString("N"));
    private readonly PortablePaths _paths;
    private readonly AppSettings _settings = new();
    private readonly SafeLog _log;
    private readonly FakeDialogs _dialogs = new();
    private readonly VaultCryptoServices _crypto = new()
    {
        Kdf = new Argon2idKdf { AllowWeakParameters = true },
        Aead = new AesGcmCipher(),
        Hardware = new HardwareKeyRegistry([]),
        PasswordParameters = new Argon2idParameters(1024, 1, 1),
        RecoveryParameters = new Argon2idParameters(1024, 1, 1),
    };
    private List<string> _pluggedKeys = [];
    private DateTimeOffset _now = new(2026, 11, 26, 10, 0, 0, TimeSpan.Zero);

    public HardeningUiTests()
    {
        _paths = new PortablePaths(_root);
        _paths.EnsureCreated();
        _log = new SafeLog(_paths.Logs);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); }
        catch (IOException) { }
    }

    private string VaultPath => Path.Combine(_paths.Vaults, "h.snvault");

    private (MainWindowViewModel Shell, VaultViewModel Vault, Guid NoteId) OpenShell()
    {
        if (File.Exists(VaultPath)) File.Delete(VaultPath);
        var session = VaultSession.Create(VaultPath, Pwd, _crypto, true).Session;
        var note = session.Catalog.AddNote(session.Catalog.AddNotebook(session.Catalog.AddFolder("F").Id, "N").Id, "Note");
        session.SetNoteText(note.Id, "texte initial");
        session.Save();
        var shell = new MainWindowViewModel(_paths, _settings, _log, _crypto, new UnlockThrottle(), new BackupManager(_paths.Backups), _dialogs)
        {
            SecurityKeyScanner = () => _pluggedKeys.ToList(),
            Clock = () => _now,
        };
        typeof(MainWindowViewModel).GetMethod("ShowVault", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(shell, [session]);
        return (shell, (VaultViewModel)shell.CurrentPage, note.Id);
    }

    private static string Notice(MainWindowViewModel shell) => ((WelcomeViewModel)shell.CurrentPage).Notice;

    [AvaloniaFact]
    public void Windows_lock_and_sleep_lock_the_vault_unless_disabled()
    {
        _settings.LockOnWindowsLock = false;
        _settings.LockOnSuspend = false;
        var (shell, _, _) = OpenShell();
        shell.OnSessionLocked();
        shell.OnSuspending();
        Assert.IsType<VaultViewModel>(shell.CurrentPage);

        _settings.LockOnWindowsLock = true;
        shell.OnSessionLocked();
        Assert.Contains("session Windows", Notice(shell), StringComparison.Ordinal);

        _settings.LockOnSuspend = true;
        (shell, var vault, _) = OpenShell();
        shell.OnSuspending();
        Assert.Contains("mise en veille", Notice(shell), StringComparison.Ordinal);
        Assert.True(vault.Session.IsLocked);
    }

    [AvaloniaFact]
    public void Security_key_removal_locks_only_when_enabled_and_only_on_removal()
    {
        _pluggedKeys = ["FEITIAN Technologies (USB 096E:086E)"];
        var (shell, vault, _) = OpenShell();
        Assert.Equal("🔑 FEITIAN Technologies (USB 096E:086E)", vault.KeyStatus);

        _settings.LockOnKeyRemoval = false;
        _pluggedKeys = [];
        shell.OnDevicesChanged();
        Assert.IsType<VaultViewModel>(shell.CurrentPage);
        Assert.Equal("🔑 Aucune clé USB", vault.KeyStatus);

        _settings.LockOnKeyRemoval = true;
        _pluggedKeys = ["FEITIAN Technologies (USB 096E:086E)"];
        shell.OnDevicesChanged();                    // a key is plugged in: never a reason to lock
        Assert.IsType<VaultViewModel>(shell.CurrentPage);
        shell.OnDevicesChanged();                    // unrelated device event, same keys
        Assert.IsType<VaultViewModel>(shell.CurrentPage);

        _pluggedKeys = [];
        shell.OnDevicesChanged();
        Assert.Contains("clé de sécurité retirée", Notice(shell), StringComparison.Ordinal);
        Assert.True(vault.Session.IsLocked);
    }

    [AvaloniaFact]
    public void Removing_the_medium_locks_immediately_without_trying_to_write()
    {
        var (shell, vault, noteId) = OpenShell();
        vault.Session.SetNoteText(noteId, "modification non enregistrée");
        var hidden = VaultPath + ".retire";
        File.Move(VaultPath, hidden);                // the vault file is no longer reachable (USB key pulled out)

        shell.OnDevicesChanged();

        Assert.Contains("Support retiré", Notice(shell), StringComparison.Ordinal);
        Assert.True(vault.Session.IsLocked);
        Assert.False(File.Exists(VaultPath));        // nothing was (re)created
        Assert.Empty(Directory.GetFiles(_paths.Vaults, "*.tmp"));
        File.Move(hidden, VaultPath);
    }

    [AvaloniaFact]
    public async Task Autosave_writes_pending_changes_after_the_configured_delay()
    {
        _settings.AutoSaveMinutes = 3;
        var (shell, vault, noteId) = OpenShell();
        vault.Session.SetNoteText(noteId, "sauvegardé automatiquement");

        _now += TimeSpan.FromMinutes(2);
        shell.CheckAutoSave();
        Assert.True(vault.Session.IsDirty);          // too early

        _now += TimeSpan.FromMinutes(2);
        shell.CheckAutoSave();
        Assert.False(vault.Session.IsDirty);
        Assert.Contains("Enregistrement automatique", vault.StatusMessage, StringComparison.Ordinal);

        // Simulated crash: the process dies without locking; the file already holds the text.
        using (var reopened = await VaultSession.OpenAsync(VaultPath, new UnlockRequest { Password = Pwd }, _crypto))
            Assert.Equal("sauvegardé automatiquement", reopened.GetNoteText(noteId));

        _settings.AutoSaveMinutes = 0;               // disabled
        vault.Session.SetNoteText(noteId, "autre");
        _now += TimeSpan.FromHours(1);
        shell.CheckAutoSave();
        Assert.True(vault.Session.IsDirty);
        shell.LockCurrent();
    }

    [AvaloniaFact]
    public async Task Settings_are_applied_saved_and_cancellable()
    {
        var (shell, vault, _) = OpenShell();
        int applied = 0;
        shell.SettingsApplied += () => applied++;

        _dialogs.SettingsHandler = _ => false;       // cancelled
        await vault.SettingsCommand.ExecuteAsync(null);
        Assert.Equal(0, applied);
        Assert.False(File.Exists(_paths.SettingsFile));

        _dialogs.SettingsHandler = s =>
        {
            s.Theme = ThemeChoice.Dark;
            s.AutoLockMinutes = 2;
            s.LockOnKeyRemoval = true;
            s.ExcludeFromScreenCapture = true;
            s.LogLevel = SafeLogLevel.Off;
            return true;
        };
        await vault.SettingsCommand.ExecuteAsync(null);
        Assert.Equal(1, applied);
        var saved = AppSettings.Load(_paths.SettingsFile);
        Assert.Equal((ThemeChoice.Dark, 2, true, true, SafeLogLevel.Off),
            (saved.Theme, saved.AutoLockMinutes, saved.LockOnKeyRemoval, saved.ExcludeFromScreenCapture, saved.LogLevel));
        Assert.Equal(SafeLogLevel.Off, _log.Level);

        // The new inactivity delay is effective immediately.
        _now += TimeSpan.FromMinutes(3);
        shell.CheckAutoLock();
        Assert.Contains("2 min d'inactivité", Notice(shell), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task Master_key_rotation_from_the_security_menu_revokes_the_old_password()
    {
        var (shell, vault, noteId) = OpenShell();
        _dialogs.Confirms.Enqueue(true);
        _dialogs.Passwords.Enqueue("nouvelle phrase apres rotation");
        _dialogs.PromptHandler = _ => Regex.Match(_dialogs.Log.Last(l => l.StartsWith("info:Nouveau code", StringComparison.Ordinal)), "([0-9A-Z]{4}-){7}[0-9A-Z]{4}").Value;

        await vault.RotateMasterKeyCommand.ExecuteAsync(null);

        Assert.Contains("renouvelée", vault.StatusMessage, StringComparison.Ordinal);
        Assert.Contains(_dialogs.Log, l => l.StartsWith("confirm:Renouveler la clé maîtresse", StringComparison.Ordinal) && l.Contains("révoquées", StringComparison.Ordinal));
        Assert.Single(Directory.GetFiles(_paths.Backups, "*.snbak")); // state before rotation kept as an encrypted backup
        shell.LockCurrent();

        await Assert.ThrowsAsync<VaultUnlockException>(() => VaultSession.OpenAsync(VaultPath, new UnlockRequest { Password = Pwd }, _crypto));
        using var o = await VaultSession.OpenAsync(VaultPath, new UnlockRequest { Password = "nouvelle phrase apres rotation" }, _crypto);
        Assert.Equal("texte initial", o.GetNoteText(noteId));
    }

    [AvaloniaFact]
    public async Task Repair_from_the_welcome_page_creates_a_new_vault_and_reports_losses()
    {
        var (shell, _, noteId) = OpenShell();
        shell.LockCurrent();
        var bytes = File.ReadAllBytes(VaultPath);
        var body = VaultFileCodec.ReadFile(VaultPath).Records.First(r => r.Type == RecordType.NoteContent && r.Id == noteId).CiphertextAndTag;
        bytes[bytes.AsSpan().IndexOf(body) + 5] ^= 0x10;
        File.WriteAllBytes(VaultPath, bytes);

        var welcome = (WelcomeViewModel)shell.CurrentPage;
        await welcome.RepairCommand.ExecuteAsync(null);
        Assert.Contains("Saisissez d'abord", welcome.OpenError, StringComparison.Ordinal);

        welcome.OpenPassword = "mauvais mot de passe";
        _dialogs.Confirms.Enqueue(true);
        await welcome.RepairCommand.ExecuteAsync(null);
        Assert.Contains("identifiants incorrects", welcome.OpenError, StringComparison.Ordinal);
        Assert.Single(Directory.GetFiles(_paths.Vaults, "*.snvault"));

        welcome.OpenPassword = Pwd;
        _dialogs.Confirms.Enqueue(true);
        await welcome.RepairCommand.ExecuteAsync(null);
        Assert.Equal("", welcome.OpenError);
        var report = _dialogs.Log.Last(l => l.StartsWith("info:Réparation terminée", StringComparison.Ordinal));
        Assert.Contains("perdues : 1", report, StringComparison.Ordinal);
        Assert.Equal(bytes, File.ReadAllBytes(VaultPath)); // original untouched
        var repaired = Assert.Single(Directory.GetFiles(_paths.Vaults, "*-réparé-*.snvault"));
        Assert.Equal(repaired, welcome.SelectedVault!.FullPath);
        using var o = await VaultSession.OpenAsync(repaired, new UnlockRequest { Password = Pwd }, _crypto);
        Assert.Empty(o.VerifyIntegrity());
    }

    [AvaloniaFact]
    public async Task Technical_log_can_be_cleared_from_the_tools_menu()
    {
        var (shell, vault, _) = OpenShell();
        _log.Error("TEST", "ligne");
        Assert.True(File.Exists(_log.FilePath));
        _dialogs.Confirms.Enqueue(true);
        await vault.ClearLogCommand.ExecuteAsync(null);
        Assert.False(File.Exists(_log.FilePath));
        shell.LockCurrent();
    }

    [AvaloniaFact]
    public async Task Note_versions_can_be_previewed_and_restored_into_the_editor()
    {
        var (shell, vault, noteId) = OpenShell();
        vault.SelectedNode = vault.Roots.Single().Children.Single().Children.Single();
        vault.OpenSelected();
        var tab = vault.Tabs.Single();

        await vault.NoteVersionsCommand.ExecuteAsync(null);
        Assert.Contains("n'est pas activé", _dialogs.Log[^1], StringComparison.Ordinal);

        vault.KeepNoteVersions = true;
        Assert.Contains("Versionnage activé", vault.StatusMessage, StringComparison.Ordinal);
        tab.Document.Text = "deuxième rédaction";
        vault.SaveCommand.Execute(null);
        tab.Document.Text = "troisième rédaction";
        vault.SaveCommand.Execute(null);

        _dialogs.Picks.Enqueue((1, 0));              // oldest version → Aperçu
        _dialogs.Picks.Enqueue((1, 1));              // oldest version → Restaurer
        await vault.NoteVersionsCommand.ExecuteAsync(null);
        Assert.Contains(_dialogs.Log, l => l.StartsWith("info:Aperçu", StringComparison.Ordinal) && l.EndsWith("texte initial", StringComparison.Ordinal));
        Assert.Equal("texte initial", tab.Document.Text);
        Assert.True(tab.IsModified);                 // restored in the editor only: the user decides to save
        Assert.Equal("troisième rédaction", vault.Session.GetNoteText(noteId));
        shell.LockCurrent();
    }

    [AvaloniaFact]
    public async Task A_vault_can_be_created_with_demonstration_notes()
    {
        VaultSession? opened = null;
        var welcome = new WelcomeViewModel(_paths, _settings, _log, _crypto, new UnlockThrottle(), _dialogs, s => opened = s, null, null)
        {
            NewVaultName = "demo", NewPassword = Pwd, NewPasswordConfirm = Pwd, WithRecoveryCode = false, WithDemoData = true,
        };
        _dialogs.Confirms.Enqueue(true);             // accepts "no recovery method" for this test vault
        await welcome.CreateCommand.ExecuteAsync(null);
        Assert.NotNull(opened);
        Assert.False(opened!.IsDirty);
        Assert.Contains(opened.Catalog.Folders, f => f.Name == "Démonstration");
        Assert.True(opened.Catalog.Notes.Count >= 9);
        opened.Dispose();
    }
}
