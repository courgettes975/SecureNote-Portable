using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using SecureNote.Core.Security;
using SecureNote.Hardware;
using SecureNote.Vault;
using SecureNote.Vault.Format;

namespace SecureNote.App.ViewModels;

/// <summary>Security menu: unlock methods (password, recovery code, hardware keys).</summary>
public partial class VaultViewModel
{
    private IHardwareKeyProvider? UsableKeyProvider =>
        _crypto.Hardware.Providers.FirstOrDefault(p => p.IsPlatformSupported && p.SupportsHmacSecretOperations);

    /// <summary>
    /// Lists the vault's unlock methods and lets the user add a hardware key, change the password, create a new
    /// recovery code or remove a method. Every new method is TESTED before it is kept, and the last method can
    /// never be removed.
    /// </summary>
    [RelayCommand]
    private async Task ManageUnlockMethodsAsync()
    {
        while (true)
        {
            var slots = Session.KeySlots.ToList();
            var message = "Méthodes qui ouvrent ce coffre. "
                + (Session.HasRecoveryPath
                    ? "Chaque méthode fonctionne indépendamment des autres (sauf « mot de passe ET clé »)."
                    : "⚠ UNE SEULE méthode : si vous la perdez, le coffre est définitivement illisible. Ajoutez un code de récupération ou une clé de secours.");
            var (slot, button) = await _dialogs.PickAsync("Méthodes de déverrouillage", message, slots, DescribeSlot,
                "Ajouter une clé matérielle", "Changer le mot de passe", "Nouveau code de récupération", "Supprimer", "Fermer");
            switch (button)
            {
                case 0: await AddHardwareKeyAsync(); break;
                case 1: await ChangePasswordAsync(slot); break;
                case 2: await AddRecoveryCodeAsync(); break;
                case 3: await RemoveSlotAsync(slot); break;
                default: return;
            }
        }
    }

    /// <summary>Direct entry of the Security menu: changes the main password without opening the methods list.</summary>
    [RelayCommand]
    private Task ChangeMainPasswordAsync() => ChangePasswordAsync(null);

    private static string DescribeSlot(KeySlot s)
    {
        var kind = s.Type switch
        {
            KeySlotTypes.Password => "🔤 Mot de passe",
            KeySlotTypes.Recovery => "🧾 Code de récupération",
            KeySlotTypes.Fido2HmacSecret => "🔑 Clé matérielle FIDO2",
            KeySlotTypes.PasswordAndFido2 => "🔐 Mot de passe ET clé matérielle",
            _ => s.Type,
        };
        var detail = s.Hardware?.Description is { Length: > 0 } d ? $" [{d}]" : "";
        return $"{kind} — {s.Label}{detail}   (ajouté le {s.CreatedUtc.ToLocalTime().ToString("d", CultureInfo.CurrentCulture)})";
    }

    private async Task AddHardwareKeyAsync()
    {
        if (UsableKeyProvider is not { } provider)
        {
            await _dialogs.InfoAsync("Clé matérielle", "Aucun moyen d'utiliser une clé FIDO2 avec hmac-secret n'a été détecté sur ce système (voir le diagnostic de l'écran d'accueil).");
            return;
        }
        int mode = await _dialogs.ChooseAsync("Ajouter une clé matérielle",
            "Comment cette clé doit-elle ouvrir le coffre ?\n\n"
            + "• Clé seule : la clé (avec son PIN ou votre empreinte) suffit. Les autres méthodes restent valables.\n"
            + "• Mot de passe ET clé : il faudra les deux à la fois pour cette méthode.",
            "Clé seule", "Mot de passe ET clé", "Annuler");
        if (mode is not (0 or 1)) return;

        string? combinedPassword = null;
        if (mode == 1)
        {
            combinedPassword = await _dialogs.PromptPasswordAsync("Mot de passe ET clé", "Mot de passe à associer à cette clé :");
            if (combinedPassword is null) return;
            if (!PasswordStrength.Evaluate(combinedPassword).IsAcceptable)
            {
                await _dialogs.InfoAsync("Mot de passe trop faible", "Choisissez une phrase de passe plus longue. Rien n'a été modifié.");
                return;
            }
        }

        int existing = Session.KeySlots.Count(s => KeySlotTypes.NeedsHardware(s.Type));
        var label = await _dialogs.PromptAsync("Ajouter une clé matérielle", "Nom de cette clé (pour la reconnaître) :", existing == 0 ? "Clé principale" : "Clé de secours");
        if (label is null) return;

        await _dialogs.InfoAsync("Ajouter une clé matérielle",
            "Insérez la clé à enregistrer et retirez les autres.\n\n"
            + "Windows va vous solliciter TROIS fois (toucher la clé, PIN ou empreinte) :\n"
            + "  1. création de l'identifiant sur la clé ;\n"
            + "  2. lecture du secret qui protégera le coffre ;\n"
            + "  3. vérification que la clé rouvre bien le coffre.\n\n"
            + "Le PIN et l'empreinte sont traités par Windows et la clé : SecureNote ne les voit jamais.");

        KeySlot? slot = null;
        try
        {
            slot = await Session.AddHardwareSlotAsync(provider, label, combinedPassword);
            // Test before keeping: the key must reproduce the same secret in a separate ceremony.
            bool ok = await Session.TestUnlockAsync(new UnlockRequest { SlotId = slot.Id, UseHardware = true, Password = combinedPassword });
            if (!ok)
            {
                Session.RemoveSlot(slot.Id);
                await _dialogs.InfoAsync("Clé non ajoutée", "La vérification a échoué : cette clé ne redonne pas le même secret. Elle n'a PAS été ajoutée et rien n'a changé dans le coffre.");
                return;
            }
        }
        catch (HardwareKeyException ex)
        {
            if (slot is not null) Session.RemoveSlot(slot.Id);
            // Our own messages: they never contain secrets.
            await _dialogs.InfoAsync("Clé non ajoutée", ex.Message + "\n\nRien n'a été modifié dans le coffre.");
            _log.Exception("HW_ENROLL", ex);
            return;
        }

        Save();
        StatusMessage = Session.IsDirty ? StatusMessage : $"Clé « {label} » ajoutée et vérifiée.";
        OnPropertyChanged(nameof(RecoveryWarningText));
    }

    private async Task ChangePasswordAsync(KeySlot? slot)
    {
        slot = slot is { Type: KeySlotTypes.Password } ? slot : Session.KeySlots.FirstOrDefault(s => s.Type == KeySlotTypes.Password);
        if (slot is null)
        {
            await _dialogs.InfoAsync("Changer le mot de passe", "Ce coffre n'a pas de méthode « mot de passe » seule.");
            return;
        }
        var password = await _dialogs.PromptPasswordAsync("Changer le mot de passe", $"Nouveau mot de passe pour « {slot.Label} » :");
        if (password is null) return;
        if (!PasswordStrength.Evaluate(password).IsAcceptable)
        {
            await _dialogs.InfoAsync("Mot de passe trop faible", "Choisissez une phrase de passe plus longue. L'ancien mot de passe est conservé.");
            return;
        }
        // The new slot is created and verified before the old one is dropped; note data is not re-encrypted.
        await Task.Run(() => Session.ChangePasswordAsync(slot.Id, password));
        Save();
        if (!Session.IsDirty) StatusMessage = "Mot de passe changé. L'ancien ne fonctionne plus.";
    }

    private async Task AddRecoveryCodeAsync()
    {
        var code = Session.AddRecoveryCodeSlot("Code de récupération du " + DateTime.Now.ToString("d", CultureInfo.CurrentCulture));
        var added = Session.KeySlots[^1];
        while (true)
        {
            await _dialogs.InfoAsync("Nouveau code de récupération",
                "Notez ce code sur papier, à l'écart de la clé USB. Il ne sera plus jamais affiché.\n\n" + code
                + "\n\nLes anciens codes restent valables tant que vous ne les supprimez pas.");
            var typed = await _dialogs.PromptAsync("Test de récupération", "Ressaisissez le code depuis votre copie :");
            if (typed is null)
            {
                Session.RemoveSlot(added.Id);
                StatusMessage = "Code de récupération abandonné : non enregistré.";
                return;
            }
            if (await Task.Run(() => Session.TestUnlockAsync(new UnlockRequest { RecoveryCode = typed, SlotId = added.Id }))) break;
        }
        Save();
        if (!Session.IsDirty) StatusMessage = "Nouveau code de récupération enregistré et vérifié.";
        OnPropertyChanged(nameof(RecoveryWarningText));
    }

    private async Task RemoveSlotAsync(KeySlot? slot)
    {
        if (slot is null) return;
        if (Session.KeySlots.Count <= 1)
        {
            await _dialogs.InfoAsync("Suppression impossible", "C'est la dernière méthode de déverrouillage : la supprimer rendrait le coffre illisible.");
            return;
        }
        var warning = Session.KeySlots.Count == 2
            ? "\n\n⚠ Il ne restera qu'UNE méthode : sa perte rendra le coffre définitivement illisible."
            : "";
        if (!await _dialogs.ConfirmAsync("Supprimer une méthode", $"Supprimer « {DescribeSlot(slot)} » ?\nElle ne pourra plus ouvrir ce coffre.{warning}", "Supprimer", "Annuler")) return;
        Session.RemoveSlot(slot.Id);
        Save();
        if (!Session.IsDirty) StatusMessage = "Méthode supprimée.";
        OnPropertyChanged(nameof(RecoveryWarningText));
    }

    /// <summary>Banner shown while the vault has a single unlock method.</summary>
    public string RecoveryWarningText => Session.IsLocked || Session.HasRecoveryPath
        ? ""
        : "⚠ Une seule méthode de déverrouillage : sa perte rend ce coffre illisible. Menu Sécurité › Méthodes de déverrouillage.";
}
