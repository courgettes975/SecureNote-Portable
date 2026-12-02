using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SecureNote.Core.Security;
using SecureNote.Vault;
using SecureNote.Vault.Format;

namespace SecureNote.App.ViewModels;

/// <summary>Autosave, settings access, log clearing, master key rotation, hardware key indicator.</summary>
public partial class VaultViewModel
{
    /// <summary>Set by the shell: opens the settings dialog.</summary>
    public Func<Task>? OpenSettings { get; set; }

    /// <summary>Status bar indicator: USB security keys currently plugged in.</summary>
    [ObservableProperty] private string _keyStatus = "";

    [RelayCommand]
    private Task SettingsAsync() => OpenSettings?.Invoke() ?? Task.CompletedTask;

    /// <summary>Periodic save: silent when there is nothing to write.</summary>
    public void AutoSave()
    {
        if (!Session.IsDirty && !Tabs.Any(t => t.IsModified)) return;
        Save();
        if (!Session.IsDirty) StatusMessage = $"Enregistrement automatique à {DateTime.Now.ToString("HH:mm:ss", CultureInfo.CurrentCulture)}.";
    }

    /// <summary>Used when the medium disappeared: nothing can be written, keys are wiped at once.</summary>
    public void CloseWithoutSaving()
    {
        if (Session.IsDirty || Tabs.Any(t => t.IsModified))
            _log.Error("VAULT_LOCK_UNSAVED", "Support retiré : modifications non enregistrées perdues.");
        Tabs.Clear();
        Roots.Clear();
        SearchResults.Clear();
        Attachments.Clear();
        SelectedAttachment = null;
        Session.Dispose();
    }

    [RelayCommand]
    private async Task ClearLogAsync()
    {
        if (!await _dialogs.ConfirmAsync("Journal technique", "Effacer le journal technique (dossier Logs) ?")) return;
        _log.Clear();
        StatusMessage = "Journal technique effacé.";
    }

    /// <summary>
    /// Renews the master key: everything is re-encrypted, every existing unlock method is revoked and replaced by
    /// a new password and a new recovery code. A backup of the current state is taken first.
    /// </summary>
    [RelayCommand]
    private async Task RotateMasterKeyAsync()
    {
        int keys = Session.KeySlots.Count(s => KeySlotTypes.NeedsHardware(s.Type));
        if (!await _dialogs.ConfirmAsync("Renouveler la clé maîtresse",
                "À utiliser si vous pensez qu'un mot de passe, un code de récupération ou une copie du coffre a pu être compromis.\n\n"
                + "• Toutes les notes et pièces jointes sont rechiffrées avec une nouvelle clé (opération longue sur un gros coffre).\n"
                + $"• TOUTES les méthodes de déverrouillage actuelles sont révoquées ({Session.KeySlots.Count}, dont {keys} clé(s) matérielle(s)) : "
                + "vous choisirez un nouveau mot de passe, recevrez un nouveau code de récupération, et devrez réenregistrer vos clés.\n"
                + "• Les anciennes sauvegardes restent ouvrables avec les anciennes méthodes : supprimez-les si elles ont pu être copiées.\n\nContinuer ?",
                "Renouveler", "Annuler"))
        {
            return;
        }
        var password = await _dialogs.PromptPasswordAsync("Renouveler la clé maîtresse", "Nouveau mot de passe du coffre :");
        if (password is null) return;
        if (!PasswordStrength.Evaluate(password).IsAcceptable)
        {
            await _dialogs.InfoAsync("Mot de passe trop faible", "Choisissez une phrase de passe plus longue. Rien n'a été modifié.");
            return;
        }

        if (Session.IsDirty || Tabs.Any(t => t.IsModified)) Save(); // pending edits first
        if (Session.IsDirty)
        {
            await _dialogs.InfoAsync("Renouveler la clé maîtresse", "L'enregistrement préalable a échoué : opération annulée, rien n'a été modifié.");
            return;
        }
        try
        {
            // Always keep an encrypted copy of the state before rotation, even when nothing was pending.
            _backups.CreateBackup(Session.FilePath, _settings.MaxBackups);
            _backupDoneThisSession = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or VaultFormatException)
        {
            await _dialogs.InfoAsync("Renouveler la clé maîtresse", "Impossible de créer la sauvegarde préalable : opération annulée, rien n'a été modifié.");
            _log.Exception("ROTATE_BACKUP", ex);
            return;
        }

        string? code;
        try
        {
            code = await Task.Run(() => Session.RotateMasterKey(password, withRecoveryCode: true));
        }
        catch (VaultIntegrityException ex)
        {
            await _dialogs.InfoAsync("Renouveler la clé maîtresse",
                "Un élément du coffre est corrompu : la rotation a été refusée et rien n'a été modifié. Lancez « Vérifier l'intégrité », puis réparez une copie du coffre.");
            _log.Exception("ROTATE_INTEGRITY", ex);
            return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            UpdateSaveState();
            await _dialogs.InfoAsync("Renouveler la clé maîtresse",
                SecureNote.App.Services.PlatformShortcuts.Adapt("La nouvelle clé est en place en mémoire mais l'écriture a échoué : le fichier sur le support est encore l'ancien. Vérifiez le support puis enregistrez (Ctrl+S) avant de fermer."));
            _log.Exception("ROTATE_IO", ex);
            return;
        }

        // The new recovery code must be written down and proven before we consider the rotation finished.
        while (true)
        {
            await _dialogs.InfoAsync("Nouveau code de récupération",
                "Clé maîtresse renouvelée. Notez ce NOUVEAU code de récupération sur papier ; l'ancien ne fonctionne plus.\n\n" + code);
            var typed = await _dialogs.PromptAsync("Test de récupération", "Ressaisissez le nouveau code depuis votre copie :");
            if (typed is not null && await Task.Run(() => Session.TestUnlockAsync(new UnlockRequest { RecoveryCode = typed }))) break;
            if (typed is null && await _dialogs.ConfirmAsync("Code non vérifié",
                    "Sans ce code, seul le nouveau mot de passe ouvrira le coffre. Continuer sans vérifier le code ?", "Continuer sans vérifier", "Réafficher le code"))
            {
                break;
            }
        }
        UpdateSaveState();
        OnPropertyChanged(nameof(RecoveryWarningText));
        StatusMessage = "Clé maîtresse renouvelée : anciennes méthodes révoquées. Réenregistrez vos clés matérielles (menu Sécurité).";
    }
}
