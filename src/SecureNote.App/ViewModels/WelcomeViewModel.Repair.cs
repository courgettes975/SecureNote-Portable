using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using SecureNote.Hardware;
using SecureNote.Vault;
using SecureNote.Vault.Format;

namespace SecureNote.App.ViewModels;

/// <summary>Settings access and repair of a damaged vault from the welcome page.</summary>
public partial class WelcomeViewModel
{
    /// <summary>Set by the shell: opens the settings dialog.</summary>
    public Func<Task>? OpenSettings { get; set; }

    [RelayCommand]
    private Task SettingsAsync() => OpenSettings?.Invoke() ?? Task.CompletedTask;

    /// <summary>
    /// Builds a new vault from everything still readable in the selected (damaged) vault, using the password or
    /// recovery code typed in the "Ouvrir" panel. The damaged file is never modified.
    /// </summary>
    [RelayCommand]
    private async Task RepairAsync()
    {
        OpenError = "";
        if (SelectedVault is null) { OpenError = "Choisissez le coffre à réparer."; return; }
        var request = UseRecoveryCode
            ? new UnlockRequest { RecoveryCode = OpenRecoveryCode }
            : new UnlockRequest { Password = OpenPassword, UseHardware = PasswordWithKey };
        if (string.IsNullOrEmpty(request.Password) && string.IsNullOrWhiteSpace(request.RecoveryCode))
        {
            OpenError = "Saisissez d'abord le mot de passe ou le code de récupération du coffre à réparer.";
            return;
        }
        var source = SelectedVault.FullPath;
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var destination = Path.Combine(_paths.Vaults, $"{Path.GetFileNameWithoutExtension(source)}-réparé-{stamp}.snvault");
        if (!await _dialogs.ConfirmAsync("Réparer un coffre",
                $"Tout ce qui est encore lisible dans « {SelectedVault.Name} » sera copié dans un NOUVEAU coffre :\n{Path.GetFileName(destination)}\n\n"
                + "Le fichier d'origine n'est jamais modifié. Si une sauvegarde saine existe (fichier « .bak » ou dossier Backups), préférez-la : elle est complète.",
                "Réparer", "Annuler"))
        {
            return;
        }

        IsBusy = true;
        try
        {
            var report = await Task.Run(() => VaultSession.RepairToCopyAsync(source, destination, request, _crypto));
            OpenPassword = "";
            OpenRecoveryCode = "";
            RefreshKnownVaults(destination);
            var summary = $"Nouveau coffre : {Path.GetFileName(destination)}\n\n"
                          + $"Notes récupérées : {report.NotesRecovered} — perdues : {report.NotesLost}\n"
                          + $"Pièces jointes récupérées : {report.AttachmentsRecovered} — perdues : {report.AttachmentsLost}"
                          + (report.NothingLost ? "\n\nRien n'a été perdu." : "")
                          + (report.Details.Count > 0 ? "\n\n" + string.Join("\n", report.Details.Take(15)) + (report.Details.Count > 15 ? "\n…" : "") : "")
                          + "\n\nIl s'ouvre avec les mêmes méthodes que l'original.";
            await _dialogs.InfoAsync("Réparation terminée", summary);
        }
        catch (VaultUnlockException)
        {
            OpenPassword = "";
            OpenError = "Réparation impossible : identifiants incorrects, ou emplacements de clé détruits dans ce fichier.";
        }
        catch (HardwareKeyException ex)
        {
            OpenError = ex.Message;
        }
        catch (VaultFormatException ex)
        {
            OpenError = "Réparation impossible : " + ex.Message;
            _log.Exception("VAULT_REPAIR_FORMAT", ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            OpenError = "Réparation impossible : lecture ou écriture refusée sur le support.";
            _log.Exception("VAULT_REPAIR_IO", ex);
        }
        finally
        {
            IsBusy = false;
        }
    }
}
