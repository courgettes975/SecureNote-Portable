using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using PdfSharp.Pdf.IO;
using SecureNote.Core.Files;
using SecureNote.Core.Model;
using SecureNote.Core.Portable;
using SecureNote.Export.Pdf;
using SecureNote.Vault;
using SecureNote.Vault.Format;
using SecureNote.Vault.Transfer;

namespace SecureNote.Tests;

public class Phase5Tests
{
    private const string Pwd = "correct horse battery staple";

    private static (VaultSession S, NoteMeta Note) NewVault(TempDir dir)
    {
        var s = VaultSession.Create(dir.File("v.snvault"), Pwd, TestSupport.Services(), false).Session;
        var note = s.Catalog.AddNote(s.Catalog.AddNotebook(s.Catalog.AddFolder("Dossier").Id, "Carnet").Id, "Note illustrée");
        s.SetNoteText(note.Id, "Texte de la note");
        return (s, note);
    }

    /// <summary>Minimal valid PNG (RGB, solid colour) built by hand so that tests need no imaging library.</summary>
    internal static byte[] MakePng(int width, int height)
    {
        using var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), height);
        ihdr[8] = 8; ihdr[9] = 2;
        Chunk(ms, "IHDR", ihdr);
        var raw = new byte[height * (1 + width * 3)];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                raw[y * (1 + width * 3) + 1 + x * 3] = 200;
        using var z = new MemoryStream();
        using (var zs = new ZLibStream(z, CompressionLevel.Optimal, leaveOpen: true)) zs.Write(raw);
        Chunk(ms, "IDAT", z.ToArray());
        Chunk(ms, "IEND", []);
        return ms.ToArray();

        static void Chunk(Stream s, string type, byte[] data)
        {
            Span<byte> len = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
            s.Write(len);
            var body = Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
            s.Write(body);
            BinaryPrimitives.WriteUInt32BigEndian(len, System.IO.Hashing.Crc32.HashToUInt32(body));
            s.Write(len);
        }
    }

    // ───────────── attachments ─────────────

    [Fact]
    public async Task Large_attachment_is_chunked_encrypted_and_restored_identically()
    {
        using var dir = new TempDir();
        var (s, note) = NewVault(dir);
        var data = RandomNumberGenerator.GetBytes(3 * 1024 * 1024 + 4321);
        "MARQUEUR-EN-CLAIR"u8.CopyTo(data.AsSpan(100));
        var meta = s.AddAttachment(note.Id, @"C:\Users\moi\Contrat secret.bin", new MemoryStream(data));

        Assert.Equal("Contrat secret.bin", meta.FileName); // only the file name is kept, never the source path
        Assert.Equal(data.Length, meta.Size);
        Assert.Equal(4, meta.ChunkCount);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(data)), meta.Sha256);
        s.Save();
        s.Dispose();

        var raw = File.ReadAllBytes(dir.File("v.snvault"));
        var latin = Encoding.Latin1.GetString(raw);
        Assert.DoesNotContain("MARQUEUR-EN-CLAIR", latin, StringComparison.Ordinal);
        Assert.DoesNotContain("Contrat", latin, StringComparison.Ordinal);
        Assert.Equal(4, VaultFileCodec.ReadFile(dir.File("v.snvault")).Records.Count(r => r.Type == RecordType.AttachmentChunk));

        using var o = await VaultSession.OpenAsync(dir.File("v.snvault"), new UnlockRequest { Password = Pwd }, TestSupport.Services());
        Assert.Equal(data, o.ReadAttachment(meta.Id));
    }

    [Fact]
    public void Removing_an_attachment_or_purging_its_note_compacts_the_vault()
    {
        using var dir = new TempDir();
        var path = dir.File("v.snvault");
        var (s, note) = NewVault(dir);
        var a = s.AddAttachment(note.Id, "a.bin", new MemoryStream(RandomNumberGenerator.GetBytes(300_000)));
        s.AddAttachment(note.Id, "b.bin", new MemoryStream(RandomNumberGenerator.GetBytes(300_000)));
        s.Save();
        long full = new FileInfo(path).Length;

        s.RemoveAttachment(a.Id);
        s.Save();
        long afterRemove = new FileInfo(path).Length;
        Assert.InRange(afterRemove, full - 310_000, full - 290_000);

        s.Catalog.TrashNote(note.Id);
        s.Catalog.PurgeAllTrash();
        s.MarkCatalogChanged();
        s.Save();
        Assert.True(new FileInfo(path).Length < afterRemove - 290_000);
        Assert.Empty(s.Catalog.Attachments);
        s.Dispose();
    }

    [Fact]
    public async Task Tampered_attachment_is_detected()
    {
        using var dir = new TempDir();
        var path = dir.File("v.snvault");
        var (s, note) = NewVault(dir);
        var meta = s.AddAttachment(note.Id, "a.bin", new MemoryStream(new byte[5000]));
        s.Save();
        Assert.Empty(s.VerifyIntegrity());
        s.Dispose();

        // One flipped bit inside the attachment's ciphertext. Record bodies are authenticated when they are read
        // (AES-GCM tag) and by the explicit integrity check — the note itself stays readable.
        var bytes = File.ReadAllBytes(path);
        bytes[^3000] ^= 1;
        File.WriteAllBytes(path, bytes);
        using var o = await VaultSession.OpenAsync(path, new UnlockRequest { Password = Pwd }, TestSupport.Services());
        Assert.Equal("Texte de la note", o.GetNoteText(note.Id));
        Assert.Throws<VaultIntegrityException>(() => o.ReadAttachment(meta.Id));
        var problem = Assert.Single(o.VerifyIntegrity());
        Assert.Contains("a.bin", problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("photo.png", new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, FileCategory.Image, false, false)]
    [InlineData("photo.jpg", new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }, FileCategory.Image, false, false)]
    [InlineData("doc.pdf", new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D }, FileCategory.Pdf, false, false)]
    [InlineData("setup.exe", new byte[] { 0x4D, 0x5A, 0x90, 0x00 }, FileCategory.Executable, true, true)]
    [InlineData("facture.pdf", new byte[] { 0x4D, 0x5A, 0x90, 0x00 }, FileCategory.Executable, true, true)]   // disguised program
    [InlineData("vacances.jpg", new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D }, FileCategory.Pdf, false, true)]  // wrong extension
    [InlineData("script.ps1", new byte[] { 0x57, 0x72, 0x69, 0x74, 0x65 }, FileCategory.Text, true, true)]
    [InlineData("macro.docm", new byte[] { 0x50, 0x4B, 0x03, 0x04 }, FileCategory.OfficeDocument, true, true)]
    [InlineData("notes.txt", new byte[] { 0x61, 0x62, 0x63, 0x0A }, FileCategory.Text, false, false)]
    [InlineData("archive.zip", new byte[] { 0x50, 0x4B, 0x03, 0x04 }, FileCategory.Archive, false, false)]
    public void File_type_is_identified_from_content_and_active_formats_are_flagged(string name, byte[] header, FileCategory category, bool active, bool warns)
    {
        var t = FileTypeDetector.Detect(header, name);
        Assert.Equal(category, t.Category);
        Assert.Equal(active, t.IsActiveContent);
        Assert.Equal(warns, t.Warning is not null);
    }

    [Theory]
    [InlineData(".exe"), InlineData(".MSI"), InlineData(".bat"), InlineData(".cmd"), InlineData(".ps1"), InlineData(".js"), InlineData(".vbs"), InlineData(".scr")]
    public void Listed_active_extensions_are_blocked(string ext) => Assert.True(FileTypeDetector.HasActiveExtension("x" + ext));

    // Audit 2026-12: the block list must judge the extension the temp file will really get.
    [Theory]
    [InlineData("x.b-at"), InlineData("x.ba t"), InlineData("x.bat "), InlineData("x.cm-d"), InlineData("x.v_bs"), InlineData("x.ps​1")]
    public void Extensions_that_normalise_to_an_active_one_are_blocked(string name)
    {
        Assert.True(FileTypeDetector.HasActiveExtension(name));
        Assert.True(FileTypeDetector.Detect("echo test"u8, name).IsActiveContent);
    }

    [Theory]
    [InlineData(".rdp"), InlineData(".jnlp"), InlineData(".library-ms"), InlineData(".settingcontent-ms"), InlineData(".xll"), InlineData(".theme"), InlineData(".appref-ms")]
    public void One_click_handler_extensions_are_blocked(string ext) => Assert.True(FileTypeDetector.HasActiveExtension("x" + ext));

    [Theory]
    [InlineData("rapport.pdf"), InlineData("photo.jpg"), InlineData("notes.txt"), InlineData("README")]
    public void Ordinary_extensions_are_not_blocked(string name) => Assert.False(FileTypeDetector.HasActiveExtension(name));

    [Fact]
    public void Temp_file_extension_matches_the_checked_extension()
    {
        using var dir = new TempDir();
        var p = new PortablePaths(dir.Path);
        Assert.EndsWith(".bat", p.NewTempFilePath(Path.GetExtension("x.b-at")));
        Assert.Equal(".bat", FileTypeDetector.NormalizeExtension(".b-at"));
    }

    private static string SlotJson(string hardware = "null", int mem = 65536, int it = 3) =>
        "{\"id\":\"" + Guid.NewGuid() + "\",\"type\":\"password\",\"label\":\"p\",\"nonce\":\"AAAA\",\"wrappedKey\":\"AAAA\","
        + "\"kdf\":{\"alg\":\"argon2id\",\"salt\":\"AAAA\",\"memoryKiB\":" + mem + ",\"iterations\":" + it + ",\"parallelism\":4},"
        + "\"hardware\":" + hardware + "}";

    private static byte[] HeaderJson(params string[] slots) =>
        Encoding.UTF8.GetBytes("{\"vaultId\":\"" + Guid.NewGuid() + "\",\"generation\":1,\"aead\":\"AES-256-GCM\",\"keySlots\":[" + string.Join(',', slots) + "]}");

    [Fact]
    public void Header_with_a_normal_slot_is_accepted() =>
        Assert.Single(VaultHeader.FromJsonBytes(HeaderJson(SlotJson())).KeySlots);

    [Fact]
    public void Header_with_too_many_slots_is_rejected_before_any_kdf() =>
        Assert.Throws<VaultFormatException>(() => VaultHeader.FromJsonBytes(HeaderJson(Enumerable.Range(0, VaultHeader.MaxKeySlots + 1).Select(_ => SlotJson(mem: 19 * 1024, it: 1)).ToArray())));

    [Fact]
    public void Header_with_excessive_total_kdf_work_is_rejected() =>
        Assert.Throws<VaultFormatException>(() => VaultHeader.FromJsonBytes(HeaderJson(SlotJson(mem: 4 * 1024 * 1024, it: 64))));

    [Theory]
    [InlineData("{\"provider\":\"windows-webauthn\",\"rpId\":\"x\",\"credentialId\":\"AAAA\",\"salt\":null}")]
    [InlineData("{\"provider\":\"windows-webauthn\",\"rpId\":\"x\",\"credentialId\":null,\"salt\":\"AAAA\"}")]
    [InlineData("{\"provider\":null,\"rpId\":\"x\",\"credentialId\":\"AAAA\",\"salt\":\"AAAA\"}")]
    public void Header_with_null_hardware_fields_is_rejected(string hardware) =>
        Assert.Throws<VaultFormatException>(() => VaultHeader.FromJsonBytes(HeaderJson(SlotJson(hardware))));

    [Fact]
    public void Temp_file_names_are_random_and_reveal_only_the_extension()
    {
        using var dir = new TempDir();
        var p = new PortablePaths(dir.Path);
        var a = p.NewTempFilePath(".pdf");
        var b = p.NewTempFilePath("pdf");
        Assert.NotEqual(a, b);
        Assert.StartsWith(p.Temp, a, StringComparison.OrdinalIgnoreCase);
        Assert.Matches(@"^[0-9a-f]{16}\.pdf$", Path.GetFileName(a));
        Assert.Matches(@"^[0-9a-f]{16}\.pdf$", Path.GetFileName(b));
        Assert.DoesNotContain("..", p.NewTempFilePath(@"..\..\x"), StringComparison.Ordinal);
    }

    [Fact]
    public void Txt_export_can_include_attachments_in_a_sub_folder()
    {
        using var dir = new TempDir();
        var (s, note) = NewVault(dir);
        var data = RandomNumberGenerator.GetBytes(2000);
        s.AddAttachment(note.Id, "plan.bin", new MemoryStream(data));
        s.AddAttachment(note.Id, "plan.bin", new MemoryStream([1, 2, 3]));
        var r = TxtTransfer.Export(s, [note], dir.File("out"), new TxtExportOptions { CreateFolderStructure = false, ExportAttachments = true });
        Assert.Equal(2, r.AttachmentCount);
        var sub = Path.Combine(dir.File("out"), "Note illustrée_pièces-jointes");
        Assert.Equal(data, File.ReadAllBytes(Path.Combine(sub, "plan.bin")));
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(Path.Combine(sub, "plan (2).bin")));
        s.Dispose();
    }

    // ───────────── PDF ─────────────

    [Fact]
    public void Pdf_export_with_toc_images_and_attachment_list()
    {
        using var dir = new TempDir();
        var (s, note) = NewVault(dir);
        var img = s.AddAttachment(note.Id, "schema.png", new MemoryStream(MakePng(40, 20)));
        img.Caption = "Figure 1 — schéma";
        img.DisplayWidthPercent = 50;
        s.AddAttachment(note.Id, "contrat.pdf", new MemoryStream("%PDF-1.4 faux"u8.ToArray()));
        s.SetNoteText(note.Id, "Avant l'image\r\n" + VaultCatalog.ImageMarker(img) + "\r\nAprès l'image\r\n\tligne indentée");
        var second = s.Catalog.AddNote(note.NotebookId, "Deuxième note");
        s.SetNoteText(second.Id, string.Join("\n", Enumerable.Range(1, 120).Select(i => $"Ligne {i}")));

        var options = new PdfExportOptions { Title = "Mon export", Author = "Moi", TableOfContents = true, HeaderText = "Confidentiel", FooterText = "SecureNote" };
        var r = PdfExporter.Render(s, [note, second], options);

        Assert.True(r.Pdf.AsSpan().StartsWith("%PDF-"u8));
        Assert.Equal(2, r.NoteCount);
        Assert.Equal(1, r.ImageCount);
        Assert.False(r.Encrypted);
        Assert.Empty(r.Warnings);
        Assert.True(r.PageCount >= 4, $"pages = {r.PageCount}"); // TOC + note 1 + note 2 on several pages
        using var doc = PdfReader.Open(new MemoryStream(r.Pdf), PdfDocumentOpenMode.Import);
        Assert.Equal(r.PageCount, doc.PageCount);
        Assert.Equal("Mon export", doc.Info.Title);
        Assert.Equal("Moi", doc.Info.Author);
        Assert.DoesNotContain("/Encrypt", Encoding.Latin1.GetString(r.Pdf), StringComparison.Ordinal);
        s.Dispose();
    }

    [Fact]
    public void Protected_pdf_uses_aes256_and_needs_the_password_to_open()
    {
        using var dir = new TempDir();
        var (s, note) = NewVault(dir);
        var r = PdfExporter.Render(s, [note], new PdfExportOptions { OpenPassword = "mot de passe du pdf", AllowCopy = false, AllowPrint = false });
        Assert.True(r.Encrypted);
        var raw = Encoding.Latin1.GetString(r.Pdf);
        Assert.Contains("/Encrypt", raw, StringComparison.Ordinal);
        Assert.Contains("AESV3", raw, StringComparison.Ordinal); // AES-256 crypt filter (PDF 2.0)

        Assert.ThrowsAny<Exception>(() => PdfReader.Open(new MemoryStream(r.Pdf), PdfDocumentOpenMode.Import));
        Assert.ThrowsAny<Exception>(() => PdfReader.Open(new MemoryStream(r.Pdf), "mauvais", PdfDocumentOpenMode.Import));
        using var doc = PdfReader.Open(new MemoryStream(r.Pdf), "mot de passe du pdf", PdfDocumentOpenMode.Import);
        Assert.Equal(1, doc.PageCount);
        s.Dispose();
    }

    [Fact]
    public void Unsupported_image_is_reported_or_converted_and_export_leaves_no_temp_file()
    {
        using var dir = new TempDir();
        var (s, note) = NewVault(dir);
        var webp = "RIFF\0\0\0\0WEBPVP8 "u8.ToArray();
        s.AddAttachment(note.Id, "photo.webp", new MemoryStream(webp));
        var tempBefore = Directory.GetFiles(Path.GetTempPath()).Length;

        var r = PdfExporter.Render(s, [note], new PdfExportOptions());
        Assert.Equal(0, r.ImageCount);
        Assert.Contains("photo.webp", Assert.Single(r.Warnings), StringComparison.Ordinal);

        // With a converter (the application supplies one based on Skia) the image is included.
        r = PdfExporter.Render(s, [note], new PdfExportOptions(), _ => MakePng(10, 10));
        Assert.Equal(1, r.ImageCount);
        Assert.Empty(r.Warnings);

        // Images can be left out entirely.
        r = PdfExporter.Render(s, [note], new PdfExportOptions { IncludeImages = false });
        Assert.Equal(0, r.ImageCount);
        Assert.Empty(Directory.GetFiles(dir.Path, "*.pdf", SearchOption.AllDirectories));
        Assert.True(Directory.GetFiles(Path.GetTempPath()).Length <= tempBefore + 2); // nothing systematic written to %TEMP%
        s.Dispose();
    }
}
