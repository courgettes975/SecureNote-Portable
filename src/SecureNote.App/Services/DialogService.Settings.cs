using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using SecureNote.Core.Diagnostics;
using SecureNote.Core.Settings;

namespace SecureNote.App.Services;

public partial class DialogService
{
    /// <summary>Edits <paramref name="settings"/> in place. Returns false when cancelled (nothing changed).</summary>
    public virtual async Task<bool> SettingsAsync(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var theme = new ComboBox { ItemsSource = new[] { "Thème du système", "Clair", "Sombre" }, SelectedIndex = (int)settings.Theme, MinWidth = 200 };
        var autoLock = Number(settings.AutoLockMinutes, 0, 240);
        var autoSave = Number(settings.AutoSaveMinutes, 0, 60);
        var backups = Number(settings.MaxBackups, 1, 100);
        var minimize = Check("Verrouiller à la réduction de la fenêtre", settings.LockOnMinimize);
        var winLock = Check("Verrouiller au verrouillage de Windows ou au changement d'utilisateur", settings.LockOnWindowsLock);
        var suspend = Check("Verrouiller à la mise en veille", settings.LockOnSuspend);
        var keyRemoval = Check("Verrouiller au retrait d'une clé de sécurité USB", settings.LockOnKeyRemoval);
        var clipboard = Check("Vider le presse-papiers au verrouillage s'il contient du texte copié depuis le coffre", settings.ClearClipboardOnLock);
        var capture = Check("Masquer la fenêtre aux captures d'écran et enregistrements", settings.ExcludeFromScreenCapture);
        var log = new ComboBox
        {
            ItemsSource = new[] { "Désactivé", "Erreurs", "Erreurs et avertissements", "Informations techniques", "Diagnostic" },
            SelectedIndex = (int)settings.LogLevel,
            MinWidth = 240,
        };

        static NumericUpDown Number(int value, int min, int max) =>
            new() { Value = value, Minimum = min, Maximum = max, Increment = 1, FormatString = "0", MinWidth = 120 };
        static CheckBox Check(string text, bool value) => new() { Content = text, IsChecked = value };
        static StackPanel Row(string label, Control control)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, MinWidth = 300 });
            row.Children.Add(control);
            return row;
        }

        var panel = new StackPanel { Spacing = 8, MinWidth = 540 };
        foreach (Control c in new Control[]
                 {
                     Row("Apparence", theme),
                     new Separator(),
                     Row("Verrouillage après inactivité (minutes, 0 = jamais)", autoLock),
                     minimize, winLock, suspend, keyRemoval, clipboard, capture,
                     new Separator(),
                     Row("Enregistrement automatique (minutes, 0 = désactivé)", autoSave),
                     Row("Nombre de sauvegardes chiffrées conservées", backups),
                     Row("Journal technique (jamais de contenu ni de secret)", log),
                     new TextBlock
                     {
                         Text = "Le retrait de la clé USB qui contient l'application verrouille toujours le coffre. "
                                + "Le masquage des captures et le verrouillage au retrait d'une clé de sécurité ne concernent que les clés USB et Windows 10 2004 ou plus récent.",
                         TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.8, MaxWidth = 540,
                     },
                 })
        {
            panel.Children.Add(c);
        }

        if (await ShowAsync("Paramètres", "Réglages enregistrés dans Config\\settings.json, sur la clé USB.", panel, ["Enregistrer", "Annuler"], _ => true) != 0)
            return false;

        settings.Theme = (ThemeChoice)Math.Max(0, theme.SelectedIndex);
        settings.AutoLockMinutes = (int)(autoLock.Value ?? 10);
        settings.AutoSaveMinutes = (int)(autoSave.Value ?? 3);
        settings.MaxBackups = (int)(backups.Value ?? 10);
        settings.LockOnMinimize = minimize.IsChecked == true;
        settings.LockOnWindowsLock = winLock.IsChecked == true;
        settings.LockOnSuspend = suspend.IsChecked == true;
        settings.LockOnKeyRemoval = keyRemoval.IsChecked == true;
        settings.ClearClipboardOnLock = clipboard.IsChecked == true;
        settings.ExcludeFromScreenCapture = capture.IsChecked == true;
        settings.LogLevel = (SafeLogLevel)Math.Max(0, log.SelectedIndex);
        return true;
    }
}
