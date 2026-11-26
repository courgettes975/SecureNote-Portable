using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using SecureNote.Core.Model;
using SecureNote.Export.Pdf;

namespace SecureNote.App.Services;

public sealed record AttachmentEdit(string FileName, string Caption, string AltText, int DisplayWidthPercent);

/// <summary>Dialogs for attachments, images and PDF export.</summary>
public partial class DialogService
{
    public virtual async Task<IReadOnlyList<string>> PickFilesAsync(string title, bool imagesOnly)
    {
        var options = new FilePickerOpenOptions { Title = title, AllowMultiple = true };
        if (imagesOnly)
        {
            options.FileTypeFilter =
            [
                new FilePickerFileType("Images") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.gif", "*.bmp", "*.webp", "*.tif", "*.tiff"] },
                FilePickerFileTypes.All,
            ];
        }
        var files = await RequireOwner().StorageProvider.OpenFilePickerAsync(options);
        return files.Select(f => f.TryGetLocalPath()).Where(p => p is not null).Select(p => p!).ToList();
    }

    public virtual async Task<string?> SaveFileAsync(string title, string suggestedName, string extension)
    {
        var file = await RequireOwner().StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedName,
            DefaultExtension = extension.TrimStart('.'),
            ShowOverwritePrompt = true,
        });
        return file?.TryGetLocalPath();
    }

    /// <summary>Opens a decrypted temporary file with its associated application.</summary>
    public virtual void OpenExternally(string path)
    {
        using var _ = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    /// <summary>Image currently in the clipboard (screenshot, copied picture…) re-encoded as PNG, or null.</summary>
    public virtual async Task<byte[]?> GetClipboardImageAsync()
    {
        var clipboard = Owner?.Clipboard;
        if (clipboard is null) return null;
        using var bitmap = await clipboard.TryGetBitmapAsync();
        if (bitmap is null) return null;
        using var ms = new MemoryStream();
        bitmap.Save(ms);
        return ms.ToArray();
    }

    public virtual async Task<AttachmentEdit?> EditAttachmentAsync(AttachmentMeta meta)
    {
        var name = new TextBox { Text = meta.FileName, MaxLength = 255 };
        var caption = new TextBox { Text = meta.Caption, Watermark = "Légende (affichée sous l'image dans le PDF)" };
        var alt = new TextBox { Text = meta.AltText, Watermark = "Texte alternatif (description pour lecteur d'écran)" };
        var width = new NumericUpDown { Value = meta.DisplayWidthPercent, Minimum = 10, Maximum = 100, Increment = 5, FormatString = "0" };
        var panel = new StackPanel { Spacing = 6, MinWidth = 420 };
        panel.Children.Add(new TextBlock { Text = "Nom du fichier" });
        panel.Children.Add(name);
        if (meta.IsImage)
        {
            panel.Children.Add(new TextBlock { Text = "Légende" });
            panel.Children.Add(caption);
            panel.Children.Add(new TextBlock { Text = "Texte alternatif" });
            panel.Children.Add(alt);
            panel.Children.Add(new TextBlock { Text = "Largeur d'affichage dans les exports (% de la largeur du texte)" });
            panel.Children.Add(width);
        }
        int r = await ShowAsync("Propriétés de la pièce jointe",
            $"{meta.TypeDescription} — {Core.Files.FileTypeDetector.FormatSize(meta.Size)}\nSHA-256 : {meta.Sha256}",
            panel, ["OK", "Annuler"], i => i != 0 || !string.IsNullOrWhiteSpace(name.Text));
        return r == 0
            ? new AttachmentEdit(name.Text!.Trim(), caption.Text ?? "", alt.Text ?? "", (int)(width.Value ?? 100))
            : null;
    }

    /// <summary>Full-screen image viewer (Esc or click closes). The image only exists in memory.</summary>
    public virtual async Task ShowImageAsync(byte[] imageBytes, string title)
    {
        Bitmap bitmap;
        try
        {
            using var ms = new MemoryStream(imageBytes, writable: false);
            bitmap = new Bitmap(ms);
        }
        catch (Exception)
        {
            await InfoAsync(title, "Cette image ne peut pas être affichée.");
            return;
        }
        var viewer = new Window
        {
            Title = title,
            WindowState = WindowState.Maximized,
            Background = Brushes.Black,
            ShowInTaskbar = false,
            Content = new Image { Source = bitmap, Stretch = Stretch.Uniform },
        };
        viewer.KeyDown += (_, e) => { if (e.Key is Key.Escape or Key.Enter or Key.Space) viewer.Close(); };
        viewer.PointerPressed += (_, _) => viewer.Close();
        viewer.Closed += (_, _) => bitmap.Dispose();
        await viewer.ShowDialog(RequireOwner());
    }

    /// <summary>PDF export options. Null = cancelled.</summary>
    public virtual async Task<PdfExportOptions?> PdfOptionsAsync(string scopeDescription, string defaultTitle)
    {
        var title = new TextBox { Text = defaultTitle };
        var author = new TextBox { Watermark = "Auteur (facultatif)" };
        var date = new CheckBox { Content = "Afficher la date", IsChecked = true };
        var header = new TextBox { Watermark = "En-tête (facultatif)" };
        var footer = new TextBox { Watermark = "Pied de page (facultatif)" };
        var pageNumbers = new CheckBox { Content = "Numéros de page", IsChecked = true };
        var toc = new CheckBox { Content = "Table des matières (s'il y a plusieurs notes)" };
        var images = new CheckBox { Content = "Inclure les images", IsChecked = true };
        var captions = new CheckBox { Content = "Inclure les légendes", IsChecked = true };
        var attachments = new CheckBox { Content = "Lister les pièces jointes (nom, taille, SHA-256)", IsChecked = true };
        var format = new ComboBox { ItemsSource = new[] { "A4", "Letter" }, SelectedIndex = 0, MinWidth = 110 };
        var orientation = new ComboBox { ItemsSource = new[] { "Portrait", "Paysage" }, SelectedIndex = 0, MinWidth = 110 };
        var margin = new NumericUpDown { Value = 20, Minimum = 5, Maximum = 60, Increment = 1, FormatString = "0", MinWidth = 110 };
        var font = new ComboBox { ItemsSource = PdfExporter.Fonts, SelectedIndex = 0, MinWidth = 170 };
        var size = new NumericUpDown { Value = 10.5m, Minimum = 6, Maximum = 24, Increment = 0.5m, FormatString = "0.0", MinWidth = 110 };
        var protect = new CheckBox { Content = "Protéger le PDF par un mot de passe d'ouverture (AES-256)" };
        var pwd1 = new TextBox { PasswordChar = '•', Watermark = "Mot de passe du PDF", IsEnabled = false };
        var pwd2 = new TextBox { PasswordChar = '•', Watermark = "Confirmer", IsEnabled = false };
        var allowPrint = new CheckBox { Content = "Autoriser l'impression", IsChecked = true, IsEnabled = false };
        var allowCopy = new CheckBox { Content = "Autoriser la copie du texte", IsChecked = true, IsEnabled = false };
        protect.IsCheckedChanged += (_, _) =>
        {
            bool on = protect.IsChecked == true;
            pwd1.IsEnabled = pwd2.IsEnabled = allowPrint.IsEnabled = allowCopy.IsEnabled = on;
        };

        static StackPanel Row(params Control[] controls)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            foreach (var c in controls) { c.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(c); }
            return row;
        }

        var panel = new StackPanel { Spacing = 6, MinWidth = 480 };
        foreach (Control c in new Control[]
                 {
                     new TextBlock { Text = "Titre" }, title, author, date, header, footer, pageNumbers, toc, images, captions, attachments,
                     Row(new TextBlock { Text = "Format" }, format, orientation, new TextBlock { Text = "Marges (mm)" }, margin),
                     Row(new TextBlock { Text = "Police" }, font, new TextBlock { Text = "Taille" }, size),
                     new Separator(), protect, pwd1, pwd2, allowPrint, allowCopy,
                     new TextBlock
                     {
                         Text = "Sans mot de passe, le PDF n'est PAS chiffré. Les restrictions d'impression et de copie ne sont pas une protection : un lecteur PDF peut les ignorer.",
                         TextWrapping = TextWrapping.Wrap, Foreground = Brushes.OrangeRed, FontSize = 12, MaxWidth = 480,
                     },
                 })
        {
            panel.Children.Add(c);
        }

        int r = await ShowAsync("Exporter en PDF", scopeDescription, new ScrollViewer { Content = panel, MaxHeight = 560 },
            ["Générer l'aperçu", "Annuler"],
            i => i != 0 || protect.IsChecked != true || (!string.IsNullOrEmpty(pwd1.Text) && string.Equals(pwd1.Text, pwd2.Text, StringComparison.Ordinal)));
        if (r != 0) return null;
        return new PdfExportOptions
        {
            Title = title.Text ?? "",
            Author = author.Text ?? "",
            IncludeDate = date.IsChecked == true,
            HeaderText = header.Text ?? "",
            FooterText = footer.Text ?? "",
            PageNumbers = pageNumbers.IsChecked == true,
            TableOfContents = toc.IsChecked == true,
            IncludeImages = images.IsChecked == true,
            IncludeCaptions = captions.IsChecked == true,
            IncludeAttachmentList = attachments.IsChecked == true,
            PageFormat = format.SelectedIndex == 1 ? PdfPageFormat.Letter : PdfPageFormat.A4,
            Landscape = orientation.SelectedIndex == 1,
            MarginMm = (double)(margin.Value ?? 20),
            FontFamily = font.SelectedItem as string ?? "Arial",
            FontSize = (double)(size.Value ?? 10.5m),
            OpenPassword = protect.IsChecked == true ? pwd1.Text : null,
            AllowPrint = allowPrint.IsChecked == true,
            AllowCopy = allowCopy.IsChecked == true,
        };
    }
}
