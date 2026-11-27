using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using SecureNote.Core.Text;
using SecureNote.Vault.Transfer;

namespace SecureNote.App.Services;

/// <summary>
/// Modal dialogs, file pickers and clipboard, kept out of the view models.
/// Every method is virtual so that UI tests can script the user's answers.
/// </summary>
public partial class DialogService
{
    public Window? Owner { get; set; }

    private Window RequireOwner() => Owner ?? throw new InvalidOperationException("Fenêtre principale non initialisée.");

    public virtual async Task<string?> PromptAsync(string title, string label, string initial = "")
    {
        var box = new TextBox { Text = initial, MinWidth = 320, MaxLength = 255 };
        int r = await ShowAsync(title, label, box, ["OK", "Annuler"], i => i != 0 || !string.IsNullOrWhiteSpace(box.Text));
        return r == 0 ? box.Text!.Trim() : null;
    }

    /// <summary>Masked password entry with confirmation. Null = cancelled. The two entries must match to close.</summary>
    public virtual async Task<string?> PromptPasswordAsync(string title, string message)
    {
        var first = new TextBox { PasswordChar = '•', Watermark = "Mot de passe ou phrase de passe", MinWidth = 340 };
        var second = new TextBox { PasswordChar = '•', Watermark = "Confirmer" };
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(first);
        panel.Children.Add(second);
        int r = await ShowAsync(title, message, panel, ["OK", "Annuler"],
            i => i != 0 || (!string.IsNullOrEmpty(first.Text) && string.Equals(first.Text, second.Text, StringComparison.Ordinal)));
        return r == 0 ? first.Text : null;
    }

    public virtual async Task<bool> ConfirmAsync(string title, string message, string ok = "Oui", string cancel = "Non") =>
        await ShowAsync(title, message, null, [ok, cancel], _ => true) == 0;

    public virtual Task InfoAsync(string title, string message) => ShowAsync(title, message, null, ["OK"], _ => true);

    /// <summary>Returns the index of the chosen button, or -1 when the dialog is dismissed. The last button is the cancel button.</summary>
    public virtual Task<int> ChooseAsync(string title, string message, params string[] buttons) =>
        ShowAsync(title, message, null, buttons, _ => true);

    /// <summary>List + action buttons. Returns (selected item, button index); index -1 = closed.</summary>
    public virtual async Task<(T? Item, int Button)> PickAsync<T>(string title, string message, IReadOnlyList<T> items, Func<T, string> display, params string[] buttons)
        where T : class
    {
        var list = new ListBox
        {
            ItemsSource = items.Select(display).ToList(),
            Height = 260,
            MinWidth = 460,
            SelectedIndex = items.Count > 0 ? 0 : -1,
        };
        int r = await ShowAsync(title, message, list, buttons, _ => true);
        var item = list.SelectedIndex >= 0 && list.SelectedIndex < items.Count ? items[list.SelectedIndex] : null;
        return (item, r);
    }

    /// <summary>TXT export options. Null = cancelled. Reminds the user that exported files are not encrypted.</summary>
    public virtual async Task<TxtExportOptions?> ExportOptionsAsync(string scopeDescription)
    {
        var main = EncodingCatalog.All.Take(11).ToList();
        var encoding = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        encoding.ItemsSource = new[] { "Conserver l'encodage de chaque note" }.Concat(main.Select(e => e.DisplayName)).ToList();
        encoding.SelectedIndex = 0;
        var bom = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = new[] { "BOM : comme chaque note", "Avec BOM (Unicode)", "Sans BOM" }, SelectedIndex = 0 };
        var eol = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = new[] { "Fins de ligne : conserver", "CRLF (Windows)", "LF (Unix)", "CR (ancien Mac)" }, SelectedIndex = 0 };
        var structure = new CheckBox { Content = "Recréer les dossiers et carnets", IsChecked = true };
        var index = new CheckBox { Content = "Générer un fichier d'index (index.txt)" };
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(new TextBlock
        {
            Text = "⚠ Les fichiers TXT exportés ne sont PLUS protégés par le chiffrement du coffre. Supprimez-les après usage.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brushes.OrangeRed,
            FontWeight = FontWeight.SemiBold,
        });
        foreach (Control c in new Control[] { encoding, bom, eol, structure, index }) panel.Children.Add(c);

        int r = await ShowAsync("Exporter en TXT", scopeDescription, panel, ["Choisir le dossier et exporter", "Annuler"], _ => true);
        if (r != 0) return null;
        return new TxtExportOptions
        {
            EncodingId = encoding.SelectedIndex <= 0 ? null : main[encoding.SelectedIndex - 1].Id,
            WithBom = bom.SelectedIndex switch { 1 => true, 2 => false, _ => null },
            LineEnding = eol.SelectedIndex switch { 1 => LineEnding.CrLf, 2 => LineEnding.Lf, 3 => LineEnding.Cr, _ => null },
            CreateFolderStructure = structure.IsChecked == true,
            WriteIndex = index.IsChecked == true,
        };
    }

    /// <summary>Size of a new table: columns and body rows (the header row is always added). Null = cancelled.</summary>
    public virtual async Task<(int Columns, int Rows)?> TableSizeAsync()
    {
        var columns = new NumericUpDown { Value = 3, Minimum = 1, Maximum = Core.Markdown.MarkdownTables.MaxColumns, Increment = 1, FormatString = "0", MinWidth = 120 };
        var rows = new NumericUpDown { Value = 3, Minimum = 0, Maximum = Core.Markdown.MarkdownTables.MaxRows, Increment = 1, FormatString = "0", MinWidth = 120 };
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(new TextBlock { Text = "Colonnes" });
        panel.Children.Add(columns);
        panel.Children.Add(new TextBlock { Text = "Lignes (sans la ligne d'en-tête)" });
        panel.Children.Add(rows);
        int r = await ShowAsync("Insérer un tableau", "Le tableau est inséré après la ligne du curseur ; les colonnes et les lignes se modifient ensuite depuis le menu Format.", panel, ["Insérer", "Annuler"], _ => true);
        return r == 0 ? ((int)(columns.Value ?? 3), (int)(rows.Value ?? 3)) : null;
    }

    public virtual async Task<string?> PickVaultFileAsync(string startFolder)
    {
        var sp = RequireOwner().StorageProvider;
        var files = await sp.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Ouvrir un coffre",
            AllowMultiple = false,
            SuggestedStartLocation = await sp.TryGetFolderFromPathAsync(startFolder),
            FileTypeFilter =
            [
                new FilePickerFileType("Coffre SecureNote") { Patterns = ["*.snvault", "*.snbak", "*.bak"] },
                FilePickerFileTypes.All,
            ],
        });
        return files.Count == 1 ? files[0].TryGetLocalPath() : null;
    }

    public virtual async Task<IReadOnlyList<string>> PickTextFilesAsync()
    {
        var files = await RequireOwner().StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Importer des fichiers texte",
            AllowMultiple = true,
            FileTypeFilter =
            [
                new FilePickerFileType("Fichiers texte") { Patterns = ["*.txt", "*.md", "*.log", "*.csv", "*.ini", "*.json", "*.xml"] },
                FilePickerFileTypes.All,
            ],
        });
        return files.Select(f => f.TryGetLocalPath()).Where(p => p is not null).Select(p => p!).ToList();
    }

    public virtual async Task<string?> PickFolderAsync(string title)
    {
        var folders = await RequireOwner().StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
        return folders.Count == 1 ? folders[0].TryGetLocalPath() : null;
    }

    public virtual async Task SetClipboardTextAsync(string text)
    {
        var clipboard = Owner?.Clipboard;
        if (clipboard is not null) await clipboard.SetTextAsync(text);
    }

    public virtual async Task ClearClipboardAsync()
    {
        var clipboard = Owner?.Clipboard;
        if (clipboard is not null) await clipboard.ClearAsync();
    }

    private async Task<int> ShowAsync(string title, string message, Control? content, string[] buttonTexts, Func<int, bool> canClose)
    {
        var owner = RequireOwner();
        int result = -1;
        var dialog = new Window
        {
            Title = title,
            SizeToContent = SizeToContent.WidthAndHeight,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            Icon = owner.Icon,
            MinWidth = 380,
            MaxWidth = 620,
        };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        Button? first = null;
        for (int i = 0; i < buttonTexts.Length; i++)
        {
            int index = i;
            bool isLast = i == buttonTexts.Length - 1 && buttonTexts.Length > 1;
            var b = new Button
            {
                Content = buttonTexts[i],
                IsDefault = i == 0,
                IsCancel = isLast,
                MinWidth = 90,
                HorizontalContentAlignment = HorizontalAlignment.Center,
            };
            b.Click += (_, _) =>
            {
                if (!canClose(index)) return;
                result = index;
                dialog.Close();
            };
            first ??= b;
            buttons.Children.Add(b);
        }

        var panel = new StackPanel { Margin = new Thickness(20), Spacing = 14 };
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap });
        if (content is not null) panel.Children.Add(content);
        panel.Children.Add(buttons);
        dialog.Content = panel;
        dialog.Opened += (_, _) => ((content as TextBox) ?? (Control?)first)?.Focus();

        await dialog.ShowDialog(owner);
        return result;
    }
}
