using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SecureNote.App.Services;
using SecureNote.Core.Diagnostics;
using SecureNote.Core.Portable;
using SecureNote.Core.Security;
using SecureNote.Core.Settings;
using SecureNote.Hardware;
using SecureNote.Vault;
using SecureNote.Vault.Format;

namespace SecureNote.App.ViewModels;

public sealed record VaultFileItem(string Name, string FullPath)
{
    public override string ToString() => Name;
}

/// <summary>Locked state: open an existing vault, create one (with a tested recovery code), hardware diagnostic.</summary>
public partial class WelcomeViewModel : ObservableObject
{
    private readonly PortablePaths _paths;
    private readonly AppSettings _settings;
    private readonly SafeLog _log;
    private readonly VaultCryptoServices _crypto;
    private readonly UnlockThrottle _throttle;
    private readonly DialogService _dialogs;
    private readonly Action<VaultSession> _onOpened;
    private VaultSession? _pendingSession;

    public WelcomeViewModel(PortablePaths paths, AppSettings settings, SafeLog log, VaultCryptoServices crypto,
        UnlockThrottle throttle, DialogService dialogs, Action<VaultSession> onOpened, string? preselectPath, string? notice)
    {
        _paths = paths;
        _settings = settings;
        _log = log;
        _crypto = crypto;
        _throttle = throttle;
        _dialogs = dialogs;
        _onOpened = onOpened;
        _notice = notice ?? "";

        var medium = MediumInfo.For(paths.Root);
        MediumText = $"Support : {medium.Root}  •  {medium.FileSystem}  •  {medium.DriveType}"
                     + (medium.Warnings.Count > 0 ? "\n⚠ " + string.Join("\n⚠ ", medium.Warnings) : "");
        RefreshKnownVaults(preselectPath);
    }

    public string MediumText { get; }

    public ObservableCollection<VaultFileItem> KnownVaults { get; } = [];
    public ObservableCollection<string> DiagnosticLines { get; } = [];

    [ObservableProperty] private string _notice;
    [ObservableProperty] private bool _isBusy;

    // ── open ──
    [ObservableProperty] private VaultFileItem? _selectedVault;
    [ObservableProperty] private string _openPassword = "";
    [ObservableProperty] private bool _useRecoveryCode;
    [ObservableProperty] private string _openRecoveryCode = "";
    [ObservableProperty] private string _openError = "";
    /// <summary>"Mot de passe ET clé": the password slot also needs the hardware key.</summary>
    [ObservableProperty] private bool _passwordWithKey;

    /// <summary>Hardware unlock is offered only when a provider can really evaluate hmac-secret on this system.</summary>
    public bool CanUseHardwareKey => _crypto.Hardware.Providers.Any(p => p.IsPlatformSupported && p.SupportsHmacSecretOperations);

    // ── create ──
    [ObservableProperty] private string _newVaultName = "MonCoffre";
    [ObservableProperty] private string _newPassword = "";
    [ObservableProperty] private string _newPasswordConfirm = "";
    [ObservableProperty] private bool _showPasswords;
    [ObservableProperty] private bool _withRecoveryCode = true;
    /// <summary>Fill the new vault with non-sensitive demonstration notes.</summary>
    [ObservableProperty] private bool _withDemoData;
    [ObservableProperty] private string _strengthText = "";
    [ObservableProperty] private int _strengthValue;
    [ObservableProperty] private string _createError = "";

    // ── recovery code step (shown once, must be confirmed and tested) ──
    [ObservableProperty] private bool _isRecoveryStepVisible;
    [ObservableProperty] private string _pendingRecoveryCode = "";
    [ObservableProperty] private string _recoveryConfirmInput = "";
    [ObservableProperty] private string _recoveryError = "";

    public char? PasswordChar => ShowPasswords ? null : '•';

    partial void OnShowPasswordsChanged(bool value) => OnPropertyChanged(nameof(PasswordChar));

    partial void OnNewPasswordChanged(string value)
    {
        var r = PasswordStrength.Evaluate(value);
        StrengthValue = (int)r.Level;
        var label = r.Level switch
        {
            PasswordStrengthLevel.TooWeak => "Trop faible",
            PasswordStrengthLevel.Weak => "Faible",
            PasswordStrengthLevel.Fair => "Correct",
            PasswordStrengthLevel.Strong => "Robuste",
            _ => "Très robuste",
        };
        StrengthText = value.Length == 0 ? "" : $"{label} (≈ {r.EstimatedBits:0} bits)" + (r.Warnings.Count > 0 ? " — " + string.Join(" ", r.Warnings) : "");
    }

    private void RefreshKnownVaults(string? preselect)
    {
        KnownVaults.Clear();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string path)
        {
            var full = Path.GetFullPath(path);
            if (File.Exists(full) && seen.Add(full))
                KnownVaults.Add(new VaultFileItem(Path.GetFileName(full), full));
        }
        if (preselect is not null) Add(preselect);
        foreach (var r in _settings.RecentVaults) Add(_paths.FromStoredPath(r));
        if (Directory.Exists(_paths.Vaults))
            foreach (var f in Directory.EnumerateFiles(_paths.Vaults, "*.snvault").Order(StringComparer.OrdinalIgnoreCase)) Add(f);
        SelectedVault = KnownVaults.FirstOrDefault();
    }

    [RelayCommand]
    private async Task BrowseAsync()
    {
        var file = await _dialogs.PickVaultFileAsync(_paths.Vaults);
        if (file is null) return;
        var item = KnownVaults.FirstOrDefault(v => string.Equals(v.FullPath, file, StringComparison.OrdinalIgnoreCase));
        if (item is null)
        {
            item = new VaultFileItem(Path.GetFileName(file), file);
            KnownVaults.Insert(0, item);
        }
        SelectedVault = item;
    }

    [RelayCommand]
    private async Task OpenAsync()
    {
        OpenError = "";
        if (SelectedVault is null) { OpenError = "Choisissez un coffre."; return; }
        var path = SelectedVault.FullPath;
        var wait = _throttle.RemainingDelay(path);
        if (wait > TimeSpan.Zero)
        {
            OpenError = $"Trop de tentatives. Réessayez dans {Math.Ceiling(wait.TotalSeconds):0} s.";
            return;
        }
        var request = UseRecoveryCode
            ? new UnlockRequest { RecoveryCode = OpenRecoveryCode }
            : new UnlockRequest { Password = OpenPassword, UseHardware = PasswordWithKey };
        if (string.IsNullOrEmpty(request.Password) && string.IsNullOrWhiteSpace(request.RecoveryCode))
        {
            OpenError = UseRecoveryCode ? "Saisissez le code de récupération." : "Saisissez le mot de passe.";
            return;
        }
        await OpenCoreAsync(path, request);
    }

    /// <summary>Unlock with an enrolled FIDO2 key alone (Windows asks for the key, then PIN or fingerprint).</summary>
    [RelayCommand]
    private async Task OpenWithHardwareKeyAsync()
    {
        OpenError = "";
        if (SelectedVault is null) { OpenError = "Choisissez un coffre."; return; }
        var path = SelectedVault.FullPath;
        var wait = _throttle.RemainingDelay(path);
        if (wait > TimeSpan.Zero)
        {
            OpenError = $"Trop de tentatives. Réessayez dans {Math.Ceiling(wait.TotalSeconds):0} s.";
            return;
        }
        await OpenCoreAsync(path, new UnlockRequest { UseHardware = true });
    }

    private async Task OpenCoreAsync(string path, UnlockRequest request)
    {

        IsBusy = true;
        try
        {
            var session = await Task.Run(() => VaultSession.OpenAsync(path, request, _crypto));
            _throttle.RecordSuccess(path);
            OpenPassword = "";
            OpenRecoveryCode = "";
            Remember(path);
            _onOpened(session);
        }
        catch (HardwareKeyCancelledException)
        {
            OpenError = "Opération annulée sur la clé matérielle."; // not counted as a failed attempt
        }
        catch (VaultUnlockException ex)
        {
            _throttle.RecordFailure(path);
            OpenPassword = "";
            OpenError = request.Password is null && request.RecoveryCode is null
                ? ex.Message
                : "Déverrouillage impossible : identifiants incorrects" + (request.UseHardware ? " ou clé matérielle absente." : ".");
        }
        catch (VaultFormatException ex)
        {
            // Our own messages: they describe the file state, never its content.
            OpenError = ex.Message + " Une copie « .bak » ou une sauvegarde du dossier Backups peut être ouverte avec « Parcourir ».";
            _log.Exception("VAULT_OPEN_FORMAT", ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            OpenError = "Fichier inaccessible (support retiré, fichier verrouillé ou droits insuffisants).";
            _log.Exception("VAULT_OPEN_IO", ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task CreateAsync()
    {
        CreateError = "";
        var name = (NewVaultName ?? "").Trim();
        if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            CreateError = "Nom de coffre invalide.";
            return;
        }
        if (!string.Equals(NewPassword, NewPasswordConfirm, StringComparison.Ordinal))
        {
            CreateError = "Les deux mots de passe ne sont pas identiques.";
            return;
        }
        if (!PasswordStrength.Evaluate(NewPassword).IsAcceptable)
        {
            CreateError = "Mot de passe trop faible. Utilisez une phrase de passe d'au moins 4 mots ou 12 caractères variés.";
            return;
        }
        var path = Path.Combine(_paths.Vaults, name + ".snvault");
        if (File.Exists(path))
        {
            CreateError = "Un coffre porte déjà ce nom.";
            return;
        }
        if (!WithRecoveryCode && !await _dialogs.ConfirmAsync("Aucune méthode de récupération",
                "Sans code de récupération ni clé de secours, l'oubli du mot de passe rend le coffre DÉFINITIVEMENT illisible.\n\nCréer quand même le coffre sans récupération ?",
                "Créer sans récupération", "Annuler"))
        {
            return;
        }

        IsBusy = true;
        try
        {
            var password = NewPassword;
            bool recovery = WithRecoveryCode, demo = WithDemoData;
            var creation = await Task.Run(() =>
            {
                var created = VaultSession.Create(path, password, _crypto, recovery);
                if (demo)
                {
                    SecureNote.Vault.Transfer.DemoData.Populate(created.Session);
                    created.Session.Save();
                }
                return created;
            });
            NewPassword = "";
            NewPasswordConfirm = "";
            Remember(path);
            if (creation.RecoveryCode is null)
            {
                _onOpened(creation.Session);
                return;
            }
            _pendingSession = creation.Session;
            PendingRecoveryCode = creation.RecoveryCode;
            RecoveryConfirmInput = "";
            RecoveryError = "";
            IsRecoveryStepVisible = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CreateError = "Écriture impossible sur le support (protégé en écriture, plein ou retiré).";
            _log.Exception("VAULT_CREATE_IO", ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private Task CopyRecoveryCodeAsync() => _dialogs.SetClipboardTextAsync(PendingRecoveryCode);

    /// <summary>Recovery test: the code typed back by the user must really unwrap the master key before we continue.</summary>
    [RelayCommand]
    private async Task ConfirmRecoveryAsync()
    {
        if (_pendingSession is null) return;
        RecoveryError = "";
        IsBusy = true;
        try
        {
            var session = _pendingSession;
            var typed = RecoveryConfirmInput;
            bool ok = await Task.Run(() => session.TestUnlockAsync(new UnlockRequest { RecoveryCode = typed }));
            if (!ok)
            {
                RecoveryError = "Ce code n'ouvre pas le coffre. Vérifiez votre copie et ressaisissez-le.";
                return;
            }
            // The code leaves the UI; if it was copied, the clipboard is cleared as well.
            PendingRecoveryCode = "";
            RecoveryConfirmInput = "";
            IsRecoveryStepVisible = false;
            await _dialogs.ClearClipboardAsync();
            _pendingSession = null;
            _onOpened(session);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task DetectHardwareAsync()
    {
        DiagnosticLines.Clear();
        if (_crypto.Hardware.Providers.Count == 0)
        {
            DiagnosticLines.Add("Aucun fournisseur de clé matérielle disponible sur ce système.");
            return;
        }
        foreach (var provider in _crypto.Hardware.Providers)
        {
            DiagnosticLines.Add($"■ {provider.DisplayName}" + (provider.IsPlatformSupported ? "" : " — non pris en charge par ce système"));
            if (!provider.IsPlatformSupported) continue;
            try
            {
                foreach (var key in await provider.DetectAsync())
                {
                    DiagnosticLines.Add($"   {key.Manufacturer} — {key.Model}  [{key.NonSensitiveId}]  état : {key.Status}");
                    foreach (var c in key.Capabilities)
                    {
                        var state = c.State switch
                        {
                            CapabilityState.Supported => "✔ détecté",
                            CapabilityState.NotSupported => "✘ absent",
                            _ => "? non vérifiable sans action de l'utilisateur",
                        };
                        DiagnosticLines.Add($"      {c.Capability} : {state}" + (c.Note is null ? "" : $" — {c.Note}"));
                    }
                    foreach (var l in key.Limitations) DiagnosticLines.Add($"      ⚠ {l}");
                    DiagnosticLines.Add(key.CanWrapVaultKey
                        ? "      → Utilisable pour déverrouiller un coffre."
                        : "      → Non proposée comme méthode de déverrouillage tant que hmac-secret/PRF n'est pas prouvé.");
                }
            }
            catch (HardwareKeyException ex)
            {
                DiagnosticLines.Add("   Détection impossible.");
                _log.Exception("HW_DETECT", ex);
            }
        }
    }

    private void Remember(string path)
    {
        _settings.TouchRecent(_paths.ToStoredPath(path));
        try
        {
            _settings.Save(_paths.SettingsFile);
        }
        catch (IOException ex)
        {
            _log.Exception("SETTINGS_SAVE", ex);
        }
    }
}
