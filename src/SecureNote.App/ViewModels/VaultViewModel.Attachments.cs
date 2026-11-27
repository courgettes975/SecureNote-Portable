using System.Collections.ObjectModel;
using System.Text;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SecureNote.App.Services;
using SecureNote.Core.Files;
using SecureNote.Core.Model;
using SecureNote.Core.Portable;
using SecureNote.Export.Pdf;
using SecureNote.Vault.Format;
using SecureNote.Vault.Transfer;

namespace SecureNote.App.ViewModels;

public sealed class AttachmentItemViewModel(AttachmentMeta meta)
{
    public AttachmentMeta Meta { get; } = meta;
    public string IconKey => Meta.IsImage ? "Image" : FileTypeDetector.HasActiveExtension(Meta.FileName) ? "Warning" : "Paperclip";
    public string Name => Meta.FileName;
    public string Detail => $"{Meta.TypeDescription} — {FileTypeDetector.FormatSize(Meta.Size)}";
}

/// <summary>Attachments panel, images, integrity check and PDF export.</summary>
public partial class VaultViewModel
{
    public const long LargeAttachmentWarningBytes = 100L * 1024 * 1024;

    public ObservableCollection<AttachmentItemViewModel> Attachments { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedImage))]
    private AttachmentItemViewModel? _selectedAttachment;

    /// <summary>Thumbnail of the selected image (decoded in memory, never written to disk).</summary>
    [ObservableProperty] private Bitmap? _previewImage;

    [ObservableProperty] private string _attachmentInfo = "";

    public bool HasSelectedImage => SelectedAttachment?.Meta.IsImage == true;

    partial void OnSelectedAttachmentChanged(AttachmentItemViewModel? value)
    {
        PreviewImage?.Dispose();
        PreviewImage = null;
        AttachmentInfo = "";
        if (value is null) return;
        var m = value.Meta;
        AttachmentInfo = $"{m.TypeDescription} — {FileTypeDetector.FormatSize(m.Size)}\nSHA-256 : {m.Sha256}"
                         + (m.Caption.Length > 0 ? $"\nLégende : {m.Caption}" : "")
                         + (m.AltText.Length > 0 ? $"\nTexte alternatif : {m.AltText}" : "");
        if (!m.IsImage || m.Size > 64 * 1024 * 1024) return;
        try
        {
            using var ms = new MemoryStream(Session.ReadAttachment(m.Id), writable: false);
            PreviewImage = Bitmap.DecodeToWidth(ms, 280);
        }
        catch (Exception ex) when (ex is VaultIntegrityException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            AttachmentInfo += "\n(Aperçu impossible pour ce format.)";
        }
    }

    private void RefreshAttachments(Guid? select = null)
    {
        Attachments.Clear();
        if (SelectedTab is { } tab)
        {
            foreach (var a in Session.Catalog.AttachmentsOf(tab.Meta.Id)) Attachments.Add(new AttachmentItemViewModel(a));
        }
        SelectedAttachment = Attachments.FirstOrDefault(a => a.Meta.Id == select);
    }

    // ───────────────────────── add ─────────────────────────

    [RelayCommand]
    private async Task AddAttachmentsAsync() => await AddFilesAsync(await _dialogs.PickFilesAsync("Ajouter des pièces jointes", imagesOnly: false));

    [RelayCommand]
    private async Task AddImagesAsync() => await AddFilesAsync(await _dialogs.PickFilesAsync("Insérer des images", imagesOnly: true), insertMarkers: true);

    /// <summary>Also used by drag-and-drop onto the window.</summary>
    public async Task AddFilesAsync(IReadOnlyList<string> files, bool insertMarkers = false)
    {
        if (files.Count == 0) return;
        if (SelectedTab is not { } tab)
        {
            StatusMessage = "Ouvrez la note qui recevra les fichiers.";
            return;
        }
        if (!await EnsureRichNoteAsync(tab)) return;

        int added = 0;
        AttachmentMeta? last = null;
        var warnings = new List<string>();
        foreach (var file in files)
        {
            try
            {
                var info = new FileInfo(file);
                if (!info.Exists) continue;
                if (info.Length > LargeAttachmentWarningBytes
                    && !await _dialogs.ConfirmAsync("Fichier volumineux",
                        $"« {info.Name} » pèse {FileTypeDetector.FormatSize(info.Length)}. Le coffre est réécrit en entier à chaque enregistrement : il deviendra lent sur une clé USB. Ajouter quand même ?"))
                {
                    continue;
                }
                using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
                last = Session.AddAttachment(tab.Meta.Id, info.Name, fs);
                added++;
                var header = new byte[FileTypeDetector.HeaderBytesNeeded];
                fs.Position = 0;
                int n = fs.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
                if (FileTypeDetector.Detect(header.AsSpan(0, n), info.Name).Warning is { } w) warnings.Add($"{info.Name} : {w}");
                if (insertMarkers && last.IsImage) InsertTextRequested?.Invoke(VaultCatalog.ImageMarker(last) + Environment.NewLine);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                warnings.Add($"{Path.GetFileName(file)} : lecture impossible.");
                _log.Exception("ATTACH_ADD", ex);
            }
        }
        RefreshAttachments(last?.Id);
        UpdateSaveState();
        StatusMessage = $"{added} pièce(s) jointe(s) ajoutée(s), chiffrée(s) dans le coffre à l'enregistrement.";
        if (warnings.Count > 0) await _dialogs.InfoAsync("Pièces jointes — à vérifier", string.Join("\n", warnings));
    }

    [RelayCommand]
    private async Task PasteImageAsync()
    {
        if (SelectedTab is not { } tab) { StatusMessage = "Ouvrez une note."; return; }
        var bytes = await _dialogs.GetClipboardImageAsync();
        if (bytes is null)
        {
            StatusMessage = "Le presse-papiers ne contient pas d'image.";
            return;
        }
        if (!await EnsureRichNoteAsync(tab)) return;
        var meta = Session.AddAttachment(tab.Meta.Id, $"image-{DateTime.Now:yyyyMMdd-HHmmss}.png", new MemoryStream(bytes));
        InsertTextRequested?.Invoke(VaultCatalog.ImageMarker(meta) + Environment.NewLine);
        RefreshAttachments(meta.Id);
        UpdateSaveState();
        StatusMessage = "Image collée depuis le presse-papiers.";
    }

    /// <summary>A plain-text note is never turned into a rich note silently.</summary>
    private async Task<bool> EnsureRichNoteAsync(NoteTabViewModel tab, bool forFormatting = false)
    {
        if (tab.Meta.Kind == NoteKind.Rich) return true;
        var message = forFormatting
            ? $"« {tab.Title} » est une note en texte brut. La mettre en forme (gras, listes, tableaux…) en fait une note enrichie : son contenu reste du texte "
              + "(syntaxe Markdown : **gras**, *italique*, - puces, | tableaux |) et s'exporte en TXT avec ces repères.\n\n"
              + "Le texte déjà écrit sera interprété avec cette syntaxe : par exemple *mot* s'affichera en italique.\n\nConvertir en note enrichie ?"
            : $"« {tab.Title} » est une note en texte brut. Lui ajouter des images ou des pièces jointes en fait une note enrichie : "
              + "son texte reste identique et exportable en TXT, mais les fichiers joints n'existent que dans le coffre.\n\n"
              + "Le texte est alors interprété avec la syntaxe Markdown (par exemple *mot* s'affichera en italique).\n\nConvertir en note enrichie ?";
        if (!await _dialogs.ConfirmAsync("Note en texte brut", message, "Convertir", "Annuler"))
        {
            return false;
        }
        tab.Meta.Kind = NoteKind.Rich;
        Session.MarkCatalogChanged();
        OnPropertyChanged(nameof(IsRichNote));
        return true;
    }

    // ───────────────────────── use ─────────────────────────

    /// <summary>Asks the view to insert text at the caret (image markers).</summary>
    public event Action<string>? InsertTextRequested;

    [RelayCommand]
    private void InsertImageMarker()
    {
        if (SelectedAttachment is { Meta.IsImage: true } a) InsertTextRequested?.Invoke(VaultCatalog.ImageMarker(a.Meta));
        else StatusMessage = "Sélectionnez une image dans le panneau des pièces jointes.";
    }

    [RelayCommand]
    private async Task ViewImageAsync()
    {
        if (SelectedAttachment is not { Meta.IsImage: true } a) { StatusMessage = "Sélectionnez une image."; return; }
        try
        {
            var bytes = Session.ReadAttachment(a.Meta.Id);
            await _dialogs.ShowImageAsync(ImageTools.ToPng(bytes) ?? bytes, a.Name);
        }
        catch (VaultIntegrityException ex)
        {
            StatusMessage = "Cette image est corrompue dans le coffre.";
            _log.Exception("ATTACH_READ", ex);
        }
    }

    /// <summary>
    /// Decrypts ONE attachment into the controlled Temp folder under a random name and opens it with its
    /// application. Active formats are blocked. The file is deleted when the vault is locked or closed.
    /// </summary>
    [RelayCommand]
    private async Task OpenAttachmentAsync()
    {
        if (SelectedAttachment is not { } a) { StatusMessage = "Sélectionnez une pièce jointe."; return; }
        byte[] header;
        try
        {
            header = HeaderOf(a.Meta);
        }
        catch (VaultIntegrityException ex)
        {
            StatusMessage = "Cette pièce jointe est corrompue dans le coffre.";
            _log.Exception("ATTACH_READ", ex);
            return;
        }
        var type = FileTypeDetector.Detect(header, a.Name);
        if (type.IsActiveContent)
        {
            await _dialogs.InfoAsync("Ouverture bloquée",
                $"« {a.Name} » est un format actif (programme, script, macro ou raccourci){(type.Warning is null ? "" : " — " + type.Warning)}\n\n"
                + "SecureNote ne l'ouvre pas. Si vous en avez réellement besoin, utilisez « Enregistrer sous… » puis vérifiez-le avec votre antivirus.");
            return;
        }
        if (!await _dialogs.ConfirmAsync("Ouvrir hors du coffre",
                $"« {a.Name} » va être déchiffré dans le dossier Temp de la clé USB, sous un nom aléatoire, puis ouvert par l'application associée.\n\n"
                + "• L'application externe peut créer ses propres copies ou fichiers temporaires, hors du contrôle de SecureNote.\n"
                + "• Le fichier temporaire est supprimé au verrouillage du coffre (fermez d'abord l'application externe).\n"
                + "• Les modifications faites dans l'application externe ne reviennent PAS dans le coffre."
                + (type.Warning is null ? "" : "\n\n⚠ " + type.Warning),
                "Déchiffrer et ouvrir", "Annuler"))
        {
            return;
        }
        var temp = _paths.NewTempFilePath(Path.GetExtension(a.Name));
        try
        {
            using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                Session.ReadAttachment(a.Meta.Id, fs);
            }
            _dialogs.OpenExternally(temp);
            StatusMessage = "Pièce jointe ouverte hors du coffre ; copie temporaire supprimée au verrouillage.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or VaultIntegrityException or System.ComponentModel.Win32Exception)
        {
            try { File.Delete(temp); } catch (IOException) { }
            StatusMessage = "Ouverture impossible (aucune application associée, support plein ou pièce jointe corrompue).";
            _log.Exception("ATTACH_OPEN", ex);
        }
    }

    [RelayCommand]
    private async Task SaveAttachmentAsAsync()
    {
        if (SelectedAttachment is not { } a) { StatusMessage = "Sélectionnez une pièce jointe."; return; }
        if (FileTypeDetector.Detect(HeaderOf(a.Meta), a.Name).IsActiveContent
            && !await _dialogs.ConfirmAsync("Format actif", $"« {a.Name} » est un programme, un script ou un document à macros. L'extraire quand même ? Ne l'ouvrez qu'après vérification.", "Extraire", "Annuler"))
        {
            return;
        }
        var path = await _dialogs.SaveFileAsync("Enregistrer la pièce jointe (copie NON chiffrée)", a.Name, Path.GetExtension(a.Name));
        if (path is null) return;
        try
        {
            using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
            Session.ReadAttachment(a.Meta.Id, fs);
            StatusMessage = "Pièce jointe extraite EN CLAIR — pensez à supprimer la copie après usage.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or VaultIntegrityException)
        {
            StatusMessage = "Extraction impossible (support inaccessible ou pièce jointe corrompue).";
            _log.Exception("ATTACH_SAVE", ex);
        }
    }

    [RelayCommand]
    private async Task EditAttachmentAsync()
    {
        if (SelectedAttachment is not { } a) { StatusMessage = "Sélectionnez une pièce jointe."; return; }
        var edit = await _dialogs.EditAttachmentAsync(a.Meta);
        if (edit is null) return;
        var oldMarker = VaultCatalog.ImageMarker(a.Meta);
        a.Meta.FileName = VaultCatalog.RequireName(Path.GetFileName(edit.FileName));
        a.Meta.Caption = edit.Caption.Trim();
        a.Meta.AltText = edit.AltText.Trim();
        a.Meta.DisplayWidthPercent = Math.Clamp(edit.DisplayWidthPercent, 10, 100);
        // Keep the marker in the note's text pointing at the renamed image.
        var newMarker = VaultCatalog.ImageMarker(a.Meta);
        if (oldMarker != newMarker && SelectedTab is { } tab && tab.Document.Text.Contains(oldMarker, StringComparison.Ordinal))
            tab.Document.Text = tab.Document.Text.Replace(oldMarker, newMarker, StringComparison.Ordinal);
        Session.MarkCatalogChanged();
        RefreshAttachments(a.Meta.Id);
        UpdateSaveState();
    }

    [RelayCommand]
    private async Task RemoveAttachmentAsync()
    {
        if (SelectedAttachment is not { } a) { StatusMessage = "Sélectionnez une pièce jointe."; return; }
        if (!await _dialogs.ConfirmAsync("Supprimer la pièce jointe", $"Supprimer « {a.Name} » du coffre ? Cette suppression est définitive à l'enregistrement.", "Supprimer", "Annuler")) return;
        Session.RemoveAttachment(a.Meta.Id);
        RefreshAttachments();
        UpdateSaveState();
        StatusMessage = "Pièce jointe supprimée ; l'espace est récupéré à l'enregistrement.";
    }

    /// <summary>On request: rewrites the image without EXIF / GPS / XMP metadata, optionally smaller. The original is replaced.</summary>
    [RelayCommand]
    private async Task CleanImageAsync()
    {
        if (SelectedAttachment is not { Meta.IsImage: true } a) { StatusMessage = "Sélectionnez une image."; return; }
        int choice = await _dialogs.ChooseAsync("Nettoyer l'image",
            $"« {a.Name} » ({FileTypeDetector.FormatSize(a.Meta.Size)}). L'image d'origine sera REMPLACÉE dans le coffre.\n\n"
            + "• Supprimer les métadonnées : retire EXIF, position GPS, date et modèle d'appareil (qualité conservée).\n"
            + "• Compresser : retire aussi les métadonnées, limite à 1920 px et recompresse (JPEG qualité 80).",
            "Supprimer les métadonnées", "Compresser", "Annuler");
        if (choice is not (0 or 1)) return;
        byte[] original = Session.ReadAttachment(a.Meta.Id);
        bool jpeg = a.Meta.ImageFormat == "JPEG";
        var cleaned = choice == 0 ? ImageTools.Clean(original, jpeg, 95) : ImageTools.Clean(original, jpeg, 80, 1920);
        if (cleaned is null)
        {
            await _dialogs.InfoAsync("Nettoyer l'image", "Ce format ne peut pas être ré-encodé. L'image n'a pas été modifiée.");
            return;
        }
        var (bytes, ext) = cleaned.Value;
        var old = a.Meta;
        var oldMarker = VaultCatalog.ImageMarker(old);
        var replacement = Session.AddAttachment(old.NoteId, Path.ChangeExtension(old.FileName, ext), new MemoryStream(bytes));
        replacement.Caption = old.Caption;
        replacement.AltText = old.AltText;
        replacement.DisplayWidthPercent = old.DisplayWidthPercent;
        Session.RemoveAttachment(old.Id);
        var newMarker = VaultCatalog.ImageMarker(replacement);
        if (oldMarker != newMarker && SelectedTab is { } tab && tab.Document.Text.Contains(oldMarker, StringComparison.Ordinal))
            tab.Document.Text = tab.Document.Text.Replace(oldMarker, newMarker, StringComparison.Ordinal);
        RefreshAttachments(replacement.Id);
        UpdateSaveState();
        StatusMessage = $"Image nettoyée : {FileTypeDetector.FormatSize(old.Size)} → {FileTypeDetector.FormatSize(replacement.Size)}.";
    }

    private byte[] HeaderOf(AttachmentMeta meta) => Session.ReadAttachmentHeader(meta.Id, FileTypeDetector.HeaderBytesNeeded);

    // ───────────────────────── integrity ─────────────────────────

    [RelayCommand]
    private async Task VerifyIntegrityAsync()
    {
        FlushAllTabs();
        var problems = await Task.Run(Session.VerifyIntegrity);
        await _dialogs.InfoAsync("Vérification d'intégrité", problems.Count == 0
            ? $"Coffre intact : {Session.Catalog.Notes.Count} note(s) et {Session.Catalog.Attachments.Count} pièce(s) jointe(s) déchiffrées et vérifiées."
            : "Éléments endommagés :\n\n" + string.Join("\n", problems)
              + "\n\nLes autres éléments restent lisibles. Une copie saine peut se trouver dans « .bak » ou dans le dossier Backups.");
    }

    // ───────────────────────── PDF ─────────────────────────

    [RelayCommand]
    private Task ExportPdfCurrentAsync() =>
        SelectedTab is { } tab
            ? ExportPdfAsync([tab.Meta], $"Exporter la note « {tab.Title} » en PDF.", tab.Title)
            : Task.FromResult(StatusMessage = "Ouvrez la note à exporter.");

    [RelayCommand]
    private Task ExportPdfSelectionAsync()
    {
        if (SelectedNode is not { } node)
        {
            StatusMessage = "Sélectionnez un dossier, un carnet ou une note à exporter.";
            return Task.CompletedTask;
        }
        var notes = TxtTransfer.SelectNotes(Session.Catalog, node.Kind, node.Id);
        return ExportPdfAsync(notes, $"Exporter « {node.Name} » en PDF : {notes.Count} note(s).", node.Name);
    }

    private async Task ExportPdfAsync(IReadOnlyList<NoteMeta> notes, string description, string defaultTitle)
    {
        if (notes.Count == 0) { StatusMessage = "Aucune note à exporter."; return; }
        FlushAllTabs();
        UpdateSaveState();
        var options = await _dialogs.PdfOptionsAsync(description, defaultTitle);
        if (options is null) return;

        PdfExportResult result;
        try
        {
            // Rendered entirely in memory: no clear-text PDF is ever written to a temporary folder.
            result = await Task.Run(() => PdfExporter.Render(Session, notes, options, ImageTools.ToPng));
        }
        catch (Exception ex) when (ex is VaultIntegrityException or InvalidOperationException or ArgumentException)
        {
            StatusMessage = "Génération du PDF impossible (note corrompue ou police indisponible).";
            _log.Exception("PDF_RENDER", ex);
            return;
        }

        var summary = new StringBuilder()
            .Append($"Aperçu du document : {result.PageCount} page(s), {result.NoteCount} note(s), {result.ImageCount} image(s), {FileTypeDetector.FormatSize(result.Pdf.Length)}.\n")
            .Append(options.PageFormat).Append(options.Landscape ? ", paysage" : ", portrait").Append($", police {options.FontFamily} {options.FontSize:0.#} pt.\n\n")
            .Append(result.Encrypted
                ? "🔒 PDF chiffré AES-256 : le mot de passe sera demandé à l'ouverture."
                : "⚠ PDF NON chiffré : toute personne qui obtient le fichier peut le lire.");
        if (result.Warnings.Count > 0) summary.Append("\n\n").Append(string.Join("\n", result.Warnings));
        if (!await _dialogs.ConfirmAsync("Exporter en PDF", summary.ToString(), "Enregistrer le PDF…", "Annuler")) return;

        var path = await _dialogs.SaveFileAsync("Enregistrer le PDF", FileNames.Sanitize(string.IsNullOrWhiteSpace(options.Title) ? defaultTitle : options.Title) + ".pdf", ".pdf");
        if (path is null) return;
        try
        {
            await File.WriteAllBytesAsync(path, result.Pdf);
            StatusMessage = result.Encrypted
                ? $"PDF chiffré exporté ({result.PageCount} page(s))."
                : $"PDF exporté EN CLAIR ({result.PageCount} page(s)) — pensez à le supprimer après usage.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusMessage = "Écriture du PDF impossible (dossier inaccessible, plein ou retiré).";
            _log.Exception("PDF_SAVE", ex);
        }
    }
}
