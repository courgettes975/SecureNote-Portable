using CommunityToolkit.Mvvm.ComponentModel;
using SecureNote.App.Services;
using SecureNote.Core.Diagnostics;
using SecureNote.Core.Portable;
using SecureNote.Core.Settings;
using SecureNote.Vault;
using SecureNote.Vault.Storage;

namespace SecureNote.App.ViewModels;

/// <summary>
/// Shell: shows either the welcome page (locked) or the vault page (unlocked) and owns every automatic lock
/// trigger (inactivity, minimise, Windows lock, sleep, removal of the USB medium or of a security key) and autosave.
/// </summary>
public partial class MainWindowViewModel : ObservableObject
{
    private readonly PortablePaths _paths;
    private readonly AppSettings _settings;
    private readonly SafeLog _log;
    private readonly VaultCryptoServices _crypto;
    private readonly UnlockThrottle _throttle;
    private readonly BackupManager _backups;
    private readonly DialogService _dialogs;
    private DateTimeOffset _lastActivity = DateTimeOffset.UtcNow;
    private DateTimeOffset _lastAutoSave = DateTimeOffset.UtcNow;
    private int _securityKeyCount;

    [ObservableProperty]
    private ObservableObject _currentPage;

    [ObservableProperty]
    private string _title = "SecureNote Portable";

    public MainWindowViewModel(PortablePaths paths, AppSettings settings, SafeLog log, VaultCryptoServices crypto,
        UnlockThrottle throttle, BackupManager backups, DialogService dialogs)
    {
        _paths = paths;
        _settings = settings;
        _log = log;
        _crypto = crypto;
        _throttle = throttle;
        _backups = backups;
        _dialogs = dialogs;
        _currentPage = CreateWelcome(null, null);
    }

    public AppSettings Settings => _settings;

    /// <summary>Lists the USB security keys currently plugged in (set by the composition root; empty elsewhere).</summary>
    public Func<IReadOnlyList<string>> SecurityKeyScanner { get; set; } = () => [];

    /// <summary>Raised after the settings dialog changed something the window must apply (theme, capture exclusion).</summary>
    public event Action? SettingsApplied;

    /// <summary>Clock, replaceable in tests.</summary>
    public Func<DateTimeOffset> Clock { get; set; } = () => DateTimeOffset.UtcNow;

    private WelcomeViewModel CreateWelcome(string? preselect, string? notice) =>
        new(_paths, _settings, _log, _crypto, _throttle, _dialogs, ShowVault, preselect, notice) { OpenSettings = OpenSettingsAsync };

    private void ShowVault(VaultSession session)
    {
        _lastActivity = _lastAutoSave = Clock();
        var vault = new VaultViewModel(session, _paths, _settings, _log, _backups, _dialogs, _crypto, n => LockCurrent(n)) { OpenSettings = OpenSettingsAsync };
        CurrentPage = vault;
        Title = $"SecureNote Portable — {Path.GetFileNameWithoutExtension(session.FilePath)}";
        RefreshSecurityKeys(vault);
    }

    /// <summary>
    /// Hides the content, then (unless <paramref name="save"/> is false because the medium is gone) saves pending
    /// changes, wipes keys, cleans temp files, clears the clipboard and returns to the welcome page.
    /// </summary>
    public void LockCurrent(string? notice = null, bool save = true)
    {
        if (CurrentPage is not VaultViewModel vault) return;
        var path = vault.Session.FilePath;
        // Hide content first, then do the slower work.
        CurrentPage = CreateWelcome(path, notice);
        Title = "SecureNote Portable";
        if (save) vault.SaveAndClose();
        else vault.CloseWithoutSaving();
        _paths.CleanTemp();
        if (_settings.ClearClipboardOnLock && vault.ClipboardMayHoldVaultData)
        {
            _ = _dialogs.ClearClipboardAsync();
        }
        // Decrypted note texts are managed strings: nothing can wipe them, but dropping every reference and
        // collecting now shortens the time they stay in memory.
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    public void NotifyActivity() => _lastActivity = Clock();

    /// <summary>Called by a timer: locks after the configured idle time.</summary>
    public void CheckAutoLock()
    {
        if (CurrentPage is not VaultViewModel || _settings.AutoLockMinutes <= 0) return;
        if (Clock() - _lastActivity >= TimeSpan.FromMinutes(_settings.AutoLockMinutes))
        {
            LockCurrent($"Coffre verrouillé automatiquement après {_settings.AutoLockMinutes} min d'inactivité.");
        }
    }

    /// <summary>Called by a timer: verified save of pending changes, so an abnormal stop loses at most a few minutes.</summary>
    public void CheckAutoSave()
    {
        if (CurrentPage is not VaultViewModel vault || _settings.AutoSaveMinutes <= 0) return;
        if (Clock() - _lastAutoSave < TimeSpan.FromMinutes(_settings.AutoSaveMinutes)) return;
        _lastAutoSave = Clock();
        vault.AutoSave();
    }

    public void OnMinimized()
    {
        if (_settings.LockOnMinimize) LockCurrent("Coffre verrouillé à la réduction de la fenêtre.");
    }

    public void OnSessionLocked()
    {
        if (_settings.LockOnWindowsLock) LockCurrent("Coffre verrouillé : session Windows verrouillée ou changement d'utilisateur.");
    }

    public void OnSuspending()
    {
        if (_settings.LockOnSuspend) LockCurrent("Coffre verrouillé avant la mise en veille.");
    }

    /// <summary>A device was plugged in or removed: check the application's own medium, then the security keys.</summary>
    public void OnDevicesChanged()
    {
        if (CurrentPage is not VaultViewModel vault) return;
        if (!Directory.Exists(_paths.Root) || !File.Exists(vault.Session.FilePath))
        {
            // The medium is gone: saving is impossible. Wipe the keys and hide everything immediately.
            LockCurrent("Support retiré : le coffre a été verrouillé. Les modifications non enregistrées depuis le dernier enregistrement sont perdues.", save: false);
            return;
        }
        int before = _securityKeyCount;
        RefreshSecurityKeys(vault);
        if (_settings.LockOnKeyRemoval && _securityKeyCount < before)
        {
            LockCurrent("Coffre verrouillé : clé de sécurité retirée.");
        }
    }

    private void RefreshSecurityKeys(VaultViewModel vault)
    {
        IReadOnlyList<string> keys;
        try
        {
            keys = SecurityKeyScanner();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            keys = [];
            _log.Exception("KEY_SCAN", ex);
        }
        _securityKeyCount = keys.Count;
        vault.KeyStatus = keys.Count == 0 ? "🔑 Aucune clé USB" : "🔑 " + string.Join(", ", keys);
    }

    public async Task OpenSettingsAsync()
    {
        if (!await _dialogs.SettingsAsync(_settings)) return;
        _log.Level = _settings.LogLevel;
        try
        {
            _settings.Save(_paths.SettingsFile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Exception("SETTINGS_SAVE", ex);
        }
        SettingsApplied?.Invoke();
    }

    /// <summary>Clean shutdown: save, wipe, clean temp, persist settings.</summary>
    public void OnClosing()
    {
        LockCurrent();
        try
        {
            _settings.Save(_paths.SettingsFile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Exception("SETTINGS_SAVE", ex);
        }
    }
}
