using System.Text;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using AvaloniaEdit;
using SecureNote.App.Services;
using SecureNote.App.ViewModels;
using SecureNote.App.Views;
using SecureNote.Core.Diagnostics;
using SecureNote.Core.Model;
using SecureNote.Core.Portable;
using SecureNote.Core.Settings;
using SecureNote.Crypto;
using SecureNote.Export.Pdf;
using SecureNote.Hardware;
using SecureNote.Vault;
using SecureNote.Vault.Storage;
using SkiaSharp;

namespace SecureNote.App.Tests;

/// <summary>Attachments panel, images and PDF export through the real view and view model.</summary>
public sealed class AttachmentUiTests : IDisposable
{
    private const string Pwd = "cheval correct pile agrafe";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "sn-att-" + Guid.NewGuid().ToString("N"));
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

    public AttachmentUiTests()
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

    private (VaultViewModel Vm, TextEditor Editor, NoteMeta Note) Open(string text = "Texte")
    {
        var session = VaultSession.Create(Path.Combine(_paths.Vaults, "a.snvault"), Pwd, _crypto, true).Session;
        var note = session.Catalog.AddNote(session.Catalog.AddNotebook(session.Catalog.AddFolder("Perso").Id, "Journal").Id, "Ma note");
        session.SetNoteText(note.Id, text);
        session.Save();
        var vm = new VaultViewModel(session, _paths, _settings, _log, new BackupManager(_paths.Backups), _dialogs, _crypto, _ => { });
        var view = new VaultView { DataContext = vm };
        new Window { Content = view, Width = 1200, Height = 760 }.Show();
        vm.SelectedNode = vm.Roots.Single().Children.Single().Children.Single();
        vm.OpenSelected();
        return (vm, view.GetVisualDescendants().OfType<TextEditor>().Single(), note);
    }

    private string WriteFile(string name, byte[] content)
    {
        var dir = Path.Combine(_root, "source");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, name);
        File.WriteAllBytes(path, content);
        return path;
    }

    private static byte[] MakeImage(int width, int height, SKEncodedImageFormat format)
    {
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.SteelBlue);
            using var paint = new SKPaint { Color = SKColors.Orange };
            canvas.DrawCircle(width / 2f, height / 2f, Math.Min(width, height) / 3f, paint);
        }
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, 95);
        return data.ToArray();
    }

    [AvaloniaFact]
    public async Task Plain_note_is_converted_only_with_consent_then_files_and_images_are_attached()
    {
        var (vm, editor, note) = Open("Début\r\n");
        var png = WriteFile("schema.png", MakeImage(60, 30, SKEncodedImageFormat.Png));
        var txt = WriteFile("memo.txt", "contenu du mémo"u8.ToArray());

        _dialogs.Files.Enqueue([txt]);
        _dialogs.Confirms.Enqueue(false);            // refuses the conversion to a rich note
        await vm.AddAttachmentsCommand.ExecuteAsync(null);
        Assert.Equal(NoteKind.PlainText, note.Kind);
        Assert.Empty(vm.Attachments);

        _dialogs.Files.Enqueue([txt]);
        _dialogs.Confirms.Enqueue(true);
        await vm.AddAttachmentsCommand.ExecuteAsync(null);
        Assert.Equal(NoteKind.Rich, note.Kind);
        Assert.Single(vm.Attachments);

        editor.TextArea.Caret.Offset = editor.Document.TextLength;
        _dialogs.Files.Enqueue([png]);               // already rich: no more question
        await vm.AddImagesCommand.ExecuteAsync(null);
        Assert.Equal(2, vm.Attachments.Count);
        Assert.Contains("[[image:schema.png]]", editor.Text, StringComparison.Ordinal);
        Assert.True(vm.HasSelectedImage);
        Assert.NotNull(vm.PreviewImage);
        Assert.Contains("SHA-256", vm.AttachmentInfo, StringComparison.Ordinal);

        vm.SaveCommand.Execute(null);
        Assert.False(vm.Session.IsDirty);
        var raw = Encoding.Latin1.GetString(File.ReadAllBytes(vm.Session.FilePath));
        Assert.DoesNotContain("contenu du m", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("schema.png", raw, StringComparison.Ordinal);
        vm.SaveAndClose();
        Assert.Null(vm.PreviewImage);
    }

    [AvaloniaFact]
    public async Task Opening_decrypts_one_file_under_a_random_temp_name_and_executables_are_blocked()
    {
        var (vm, _, _) = Open();
        _dialogs.Files.Enqueue([WriteFile("rapport confidentiel.txt", "secret"u8.ToArray()), WriteFile("outil.exe", [0x4D, 0x5A, 0x90, 0x00, 1, 2, 3])]);
        _dialogs.Confirms.Enqueue(true);             // convert to rich note
        await vm.AddAttachmentsCommand.ExecuteAsync(null);
        Assert.Contains(_dialogs.Log, l => l.StartsWith("info:Pièces jointes", StringComparison.Ordinal) && l.Contains("outil.exe", StringComparison.Ordinal));

        vm.SelectedAttachment = vm.Attachments.Single(a => a.Name == "outil.exe");
        await vm.OpenAttachmentCommand.ExecuteAsync(null);
        Assert.Empty(_dialogs.OpenedExternally);
        Assert.StartsWith("info:Ouverture bloquée", _dialogs.Log[^1], StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(_paths.Temp));

        vm.SelectedAttachment = vm.Attachments.Single(a => a.Name.EndsWith(".txt", StringComparison.Ordinal));
        _dialogs.Confirms.Enqueue(false);            // reads the warning and cancels
        await vm.OpenAttachmentCommand.ExecuteAsync(null);
        Assert.Empty(Directory.GetFiles(_paths.Temp));
        Assert.Contains("ses propres copies", _dialogs.Log[^1], StringComparison.Ordinal);

        _dialogs.Confirms.Enqueue(true);
        await vm.OpenAttachmentCommand.ExecuteAsync(null);
        var temp = Assert.Single(_dialogs.OpenedExternally);
        Assert.Equal("secret"u8.ToArray(), File.ReadAllBytes(temp));
        Assert.Matches(@"^[0-9a-f]{16}\.txt$", Path.GetFileName(temp)); // nothing of "rapport confidentiel" in the name
        Assert.Equal(0, _paths.CleanTemp());         // what locking does
        Assert.False(File.Exists(temp));

        // Explicit extraction of the executable needs a second confirmation.
        vm.SelectedAttachment = vm.Attachments.Single(a => a.Name == "outil.exe");
        var dest = Path.Combine(_root, "extrait.exe");
        _dialogs.Confirms.Enqueue(true);
        _dialogs.SavePaths.Enqueue(dest);
        await vm.SaveAttachmentAsCommand.ExecuteAsync(null);
        Assert.Equal(new byte[] { 0x4D, 0x5A, 0x90, 0x00, 1, 2, 3 }, File.ReadAllBytes(dest));
        Assert.Contains("EN CLAIR", vm.StatusMessage, StringComparison.Ordinal);
        vm.SaveAndClose();
    }

    [AvaloniaFact]
    public async Task Image_properties_cleaning_viewer_clipboard_and_removal()
    {
        var (vm, editor, note) = Open("");
        _dialogs.Files.Enqueue([WriteFile("photo.jpg", MakeImage(3000, 2000, SKEncodedImageFormat.Jpeg))]);
        _dialogs.Confirms.Enqueue(true);
        await vm.AddImagesCommand.ExecuteAsync(null);
        var original = vm.SelectedAttachment!.Meta;
        Assert.Equal("JPEG", original.ImageFormat);

        // Rename + caption: the marker in the text follows the new name.
        _dialogs.Edits.Enqueue(new AttachmentEdit("vacances.jpg", "Plage au coucher du soleil", "Photo de plage", 60));
        await vm.EditAttachmentCommand.ExecuteAsync(null);
        Assert.Contains("[[image:vacances.jpg]]", editor.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("photo.jpg", editor.Text, StringComparison.Ordinal);
        Assert.Contains("Légende : Plage", vm.AttachmentInfo, StringComparison.Ordinal);

        // Compress: smaller, at most 1920 px, caption and width kept.
        _dialogs.Choices.Enqueue(1);
        await vm.CleanImageCommand.ExecuteAsync(null);
        var cleaned = vm.SelectedAttachment!.Meta;
        Assert.NotEqual(original.Id, cleaned.Id);
        Assert.True(cleaned.Size < original.Size);
        Assert.Equal((1920, 1280), ImageTools.Size(vm.Session.ReadAttachment(cleaned.Id)));
        Assert.Equal("Plage au coucher du soleil", cleaned.Caption);
        Assert.Equal(60, cleaned.DisplayWidthPercent);
        Assert.Single(vm.Session.Catalog.AttachmentsOf(note.Id));

        await vm.ViewImageCommand.ExecuteAsync(null);
        Assert.Equal("vacances.jpg", Assert.Single(_dialogs.ViewedImages));

        // Clipboard: nothing, then an image.
        await vm.PasteImageCommand.ExecuteAsync(null);
        Assert.Contains("ne contient pas d'image", vm.StatusMessage, StringComparison.Ordinal);
        _dialogs.ClipboardImage = MakeImage(20, 20, SKEncodedImageFormat.Png);
        await vm.PasteImageCommand.ExecuteAsync(null);
        Assert.Equal(2, vm.Attachments.Count);
        Assert.Matches(@"\[\[image:image-\d{8}-\d{6}\.png\]\]", editor.Text);

        _dialogs.Confirms.Enqueue(true);
        await vm.RemoveAttachmentCommand.ExecuteAsync(null);
        Assert.Single(vm.Attachments);
        vm.SaveAndClose();
    }

    [AvaloniaFact]
    public async Task Pdf_export_shows_a_summary_writes_only_the_final_file_and_can_be_encrypted()
    {
        var (vm, _, _) = Open("Ligne 1\r\nLigne 2");
        _dialogs.Files.Enqueue([WriteFile("figure.webp", MakeImage(80, 40, SKEncodedImageFormat.Webp))]);
        _dialogs.Confirms.Enqueue(true);
        await vm.AddImagesCommand.ExecuteAsync(null);

        // 1) Summary refused: nothing is written anywhere.
        var clear = Path.Combine(_root, "export.pdf");
        _dialogs.PdfOptions.Enqueue(new PdfExportOptions { Title = "Mon export" });
        _dialogs.Confirms.Enqueue(false);
        await vm.ExportPdfCurrentCommand.ExecuteAsync(null);
        Assert.False(File.Exists(clear));
        Assert.Contains("NON chiffré", _dialogs.Log[^1], StringComparison.Ordinal);
        Assert.Contains("1 image(s)", _dialogs.Log[^1], StringComparison.Ordinal); // WebP converted by Skia

        // 2) Standard PDF.
        _dialogs.PdfOptions.Enqueue(new PdfExportOptions { Title = "Mon export" });
        _dialogs.Confirms.Enqueue(true);
        _dialogs.SavePaths.Enqueue(clear);
        await vm.ExportPdfCurrentCommand.ExecuteAsync(null);
        Assert.True(File.ReadAllBytes(clear).AsSpan().StartsWith("%PDF-"u8));
        Assert.Contains("EN CLAIR", vm.StatusMessage, StringComparison.Ordinal);
        Assert.Contains(_dialogs.Log, l => l == "save:Mon export.pdf");

        // 3) Password-protected PDF for the selected notebook.
        var locked = Path.Combine(_root, "protege.pdf");
        vm.SelectedNode = vm.Roots.Single().Children.Single();
        _dialogs.PdfOptions.Enqueue(new PdfExportOptions { OpenPassword = "mot de passe pdf", TableOfContents = true });
        _dialogs.Confirms.Enqueue(true);
        _dialogs.SavePaths.Enqueue(locked);
        await vm.ExportPdfSelectionCommand.ExecuteAsync(null);
        var raw = Encoding.Latin1.GetString(File.ReadAllBytes(locked));
        Assert.Contains("/Encrypt", raw, StringComparison.Ordinal);
        Assert.Contains("AES-256", _dialogs.Log.Last(l => l.StartsWith("confirm:Exporter en PDF", StringComparison.Ordinal)), StringComparison.Ordinal);
        Assert.Contains("chiffré exporté", vm.StatusMessage, StringComparison.Ordinal);

        // No clear-text PDF (or anything else) was left in the controlled temp folder.
        Assert.Empty(Directory.GetFiles(_paths.Temp, "*", SearchOption.AllDirectories));

        await vm.VerifyIntegrityCommand.ExecuteAsync(null);
        Assert.Contains("Coffre intact", _dialogs.Log[^1], StringComparison.Ordinal);
        vm.SaveAndClose();
    }
}
