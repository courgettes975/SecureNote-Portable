using SecureNote.Core.Model;
using SecureNote.Vault;
using SecureNote.Vault.Format;
using SecureNote.Vault.Storage;

namespace SecureNote.Tests;

public class VaultTests
{
    private const string Pwd = "correct horse battery staple";

    private static (VaultSession s, string? code) NewVault(string path, bool recovery = true)
    {
        var c = VaultSession.Create(path, Pwd, TestSupport.Services(), recovery);
        return (c.Session, c.RecoveryCode);
    }

    private static Guid AddSampleNote(VaultSession s, string text)
    {
        var f = s.Catalog.AddFolder("Perso");
        var nb = s.Catalog.AddNotebook(f.Id, "Journal");
        var n = s.Catalog.AddNote(nb.Id, "Première note");
        s.SetNoteText(n.Id, text);
        return n.Id;
    }

    [Fact]
    public async Task Create_then_open_with_correct_password_restores_notes()
    {
        using var dir = new TempDir();
        var path = dir.File("a.snvault");
        var (s, _) = NewVault(path);
        var id = AddSampleNote(s, "Texte secret é€漢");
        s.Save();
        s.Lock();

        using var o = await VaultSession.OpenAsync(path, new UnlockRequest { Password = Pwd }, TestSupport.Services());
        Assert.Equal("Texte secret é€漢", o.GetNoteText(id));
        Assert.Equal("Première note", o.Catalog.FindNote(id).Title);
    }

    [Fact]
    public async Task Wrong_password_is_refused()
    {
        using var dir = new TempDir();
        var path = dir.File("a.snvault");
        NewVault(path).s.Dispose();
        await Assert.ThrowsAsync<VaultUnlockException>(() => VaultSession.OpenAsync(path, new UnlockRequest { Password = "mauvais" }, TestSupport.Services()));
    }

    [Fact]
    public void File_contains_no_cleartext_title_or_content()
    {
        using var dir = new TempDir();
        var path = dir.File("a.snvault");
        var (s, _) = NewVault(path);
        AddSampleNote(s, "CONTENU-TRES-SECRET");
        s.Save();
        s.Dispose();
        var bytes = File.ReadAllBytes(path);
        var latin = System.Text.Encoding.Latin1.GetString(bytes);
        Assert.DoesNotContain("CONTENU-TRES-SECRET", latin, StringComparison.Ordinal);
        Assert.DoesNotContain("Journal", latin, StringComparison.Ordinal);
        Assert.DoesNotContain("Perso", latin, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Recovery_code_opens_the_vault_and_wrong_code_does_not()
    {
        using var dir = new TempDir();
        var path = dir.File("a.snvault");
        var (s, code) = NewVault(path);
        s.Dispose();
        Assert.NotNull(code);

        using (var o = await VaultSession.OpenAsync(path, new UnlockRequest { RecoveryCode = code!.ToLowerInvariant() }, TestSupport.Services()))
            Assert.False(o.IsLocked);

        var wrong = Crypto.RecoveryCode.Generate();
        await Assert.ThrowsAsync<VaultUnlockException>(() => VaultSession.OpenAsync(path, new UnlockRequest { RecoveryCode = wrong }, TestSupport.Services()));
    }

    [Fact]
    public async Task Change_password_keeps_data_without_reencryption_and_old_password_stops_working()
    {
        using var dir = new TempDir();
        var path = dir.File("a.snvault");
        var (s, _) = NewVault(path);
        var id = AddSampleNote(s, "abc");
        s.Save();
        var recordBefore = VaultFileCodec.ReadFile(path).Records.Single(r => r.Type == RecordType.NoteContent);

        var slot = s.KeySlots.Single(k => k.Type == KeySlotTypes.Password);
        await s.ChangePasswordAsync(slot.Id, "nouvelle phrase de passe tres longue");
        s.Save();
        s.Dispose();

        var recordAfter = VaultFileCodec.ReadFile(path).Records.Single(r => r.Type == RecordType.NoteContent);
        Assert.Equal(recordBefore.Nonce, recordAfter.Nonce); // copied verbatim, not re-encrypted

        await Assert.ThrowsAsync<VaultUnlockException>(() => VaultSession.OpenAsync(path, new UnlockRequest { Password = Pwd }, TestSupport.Services()));
        using var o = await VaultSession.OpenAsync(path, new UnlockRequest { Password = "nouvelle phrase de passe tres longue" }, TestSupport.Services());
        Assert.Equal("abc", o.GetNoteText(id));
    }

    [Fact]
    public void Modified_record_gets_a_fresh_nonce()
    {
        using var dir = new TempDir();
        var path = dir.File("a.snvault");
        var (s, _) = NewVault(path);
        var id = AddSampleNote(s, "v1");
        s.Save();
        var n1 = VaultFileCodec.ReadFile(path).Records.Single(r => r.Type == RecordType.NoteContent).Nonce;
        s.SetNoteText(id, "v1");
        s.Save();
        var n2 = VaultFileCodec.ReadFile(path).Records.Single(r => r.Type == RecordType.NoteContent).Nonce;
        Assert.NotEqual(n1, n2);
        s.Dispose();
    }

    [Fact]
    public void Cannot_remove_the_last_unlock_method()
    {
        using var dir = new TempDir();
        var (s, _) = NewVault(dir.File("a.snvault"), recovery: false);
        Assert.False(s.HasRecoveryPath);
        Assert.Throws<InvalidOperationException>(() => s.RemoveSlot(s.KeySlots[0].Id));
        s.Dispose();
    }

    [Theory]
    [InlineData(-40)]   // inside the last record
    [InlineData(-10)]   // trailer MAC
    [InlineData(100)]   // inside the header JSON or header MAC
    public async Task Any_modified_byte_is_detected(int offset)
    {
        using var dir = new TempDir();
        var path = dir.File("a.snvault");
        var (s, code) = NewVault(path);
        AddSampleNote(s, new string('x', 200));
        s.Save();
        s.Dispose();

        var bytes = File.ReadAllBytes(path);
        int pos = offset < 0 ? bytes.Length + offset : offset;
        bytes[pos] ^= 0x20;
        File.WriteAllBytes(path, bytes);

        // Either the JSON becomes unreadable, the slot fails, or a MAC/tag fails — never a silent success.
        var ex = await Record.ExceptionAsync(() => VaultSession.OpenAsync(path, new UnlockRequest { RecoveryCode = code }, TestSupport.Services()));
        Assert.True(ex is VaultFormatException or VaultUnlockException, ex?.GetType().Name);
    }

    [Fact]
    public async Task Truncated_file_is_reported_as_format_error()
    {
        using var dir = new TempDir();
        var path = dir.File("a.snvault");
        NewVault(path).s.Dispose();
        var bytes = File.ReadAllBytes(path);
        File.WriteAllBytes(path, bytes[..(bytes.Length / 2)]);
        await Assert.ThrowsAnyAsync<VaultFormatException>(() => VaultSession.OpenAsync(path, new UnlockRequest { Password = Pwd }, TestSupport.Services()));
    }

    [Fact]
    public async Task Interrupted_save_leaves_previous_version_intact_and_no_temp_file()
    {
        using var dir = new TempDir();
        var path = dir.File("a.snvault");
        var (s, _) = NewVault(path);
        var id = AddSampleNote(s, "version stable");
        s.Save();
        var before = File.ReadAllBytes(path);

        s.SetNoteText(id, new string('y', 10_000));
        s.Writer = new AtomicFileWriter { StreamWrapper = fs => new FailingStream(fs, 300) };
        Assert.Throws<IOException>(() => s.Save());
        Assert.True(s.IsDirty);

        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Empty(Directory.GetFiles(dir.Path, "*.tmp"));
        s.Dispose();

        using var o = await VaultSession.OpenAsync(path, new UnlockRequest { Password = Pwd }, TestSupport.Services());
        Assert.Equal("version stable", o.GetNoteText(id));
    }

    [Fact]
    public async Task Previous_valid_version_is_kept_as_bak()
    {
        using var dir = new TempDir();
        var path = dir.File("a.snvault");
        var (s, _) = NewVault(path);
        var id = AddSampleNote(s, "ancienne");
        s.Save();
        s.SetNoteText(id, "nouvelle");
        s.Save();
        s.Dispose();

        var bak = AtomicFileWriter.BackupPathFor(path);
        Assert.True(File.Exists(bak));
        using var o = await VaultSession.OpenAsync(bak, new UnlockRequest { Password = Pwd }, TestSupport.Services());
        Assert.Equal("ancienne", o.GetNoteText(id));
    }

    [Fact]
    public void Future_format_version_is_refused_without_modifying_the_file()
    {
        using var dir = new TempDir();
        var path = dir.File("a.snvault");
        NewVault(path).s.Dispose();
        var bytes = File.ReadAllBytes(path);
        bytes[8] = 99;
        File.WriteAllBytes(path, bytes);
        var ex = Assert.Throws<VaultFormatException>(() => VaultFileCodec.ReadFile(path));
        Assert.Contains("v99", ex.Message, StringComparison.Ordinal);
        Assert.Equal(bytes, File.ReadAllBytes(path));
    }

    [Fact]
    public async Task Crafted_argon2_parameters_are_refused()
    {
        using var dir = new TempDir();
        var path = dir.File("a.snvault");
        NewVault(path, recovery: false).s.Dispose();
        var file = VaultFileCodec.ReadFile(path);
        file.Header.KeySlots[0].Kdf!.MemoryKiB = int.MaxValue;
        using (var fs = File.Create(path))
            VaultFileCodec.Write(fs, file.Header, file.Records, new byte[32]);
        await Assert.ThrowsAsync<VaultFormatException>(() => VaultSession.OpenAsync(path, new UnlockRequest { Password = Pwd }, TestSupport.Services()));
    }

    [Fact]
    public void Trash_restore_and_purge_with_compaction()
    {
        using var dir = new TempDir();
        var path = dir.File("a.snvault");
        var (s, _) = NewVault(path);
        var id = AddSampleNote(s, "à supprimer");
        s.Save();
        s.Catalog.TrashNote(id);
        Assert.Single(s.Catalog.TrashedNotes);
        s.Catalog.RestoreNote(id);
        Assert.Empty(s.Catalog.TrashedNotes);
        s.Catalog.TrashNote(id);
        s.PurgeNote(id);
        s.Save();
        Assert.DoesNotContain(VaultFileCodec.ReadFile(path).Records, r => r.Type == RecordType.NoteContent);
        s.Dispose();
    }

    [Fact]
    public async Task Test_unlock_validates_recovery_code_without_side_effects()
    {
        using var dir = new TempDir();
        var path = dir.File("a.snvault");
        var (s, code) = NewVault(path);
        Assert.True(await s.TestUnlockAsync(new UnlockRequest { RecoveryCode = code }));
        Assert.False(await s.TestUnlockAsync(new UnlockRequest { RecoveryCode = Crypto.RecoveryCode.Generate() }));
        Assert.False(s.IsDirty);
        s.Dispose();
    }

    [Fact]
    public void Lock_wipes_state()
    {
        using var dir = new TempDir();
        var (s, _) = NewVault(dir.File("a.snvault"));
        s.Lock();
        Assert.True(s.IsLocked);
        Assert.Throws<InvalidOperationException>(() => s.Catalog);
        Assert.Throws<InvalidOperationException>(() => s.GetNoteText(Guid.NewGuid()));
    }

    [Fact]
    public void Backups_are_rotated_and_restorable()
    {
        using var dir = new TempDir();
        var path = dir.File("a.snvault");
        NewVault(path).s.Dispose();
        var mgr = new BackupManager(dir.File("Backups"));
        for (int i = 0; i < 5; i++) mgr.CreateBackup(path, maxBackups: 3);
        var list = mgr.List(path);
        Assert.Equal(3, list.Count);

        File.WriteAllBytes(path, [1, 2, 3]); // simulate a corrupted vault
        mgr.Restore(list[0].Path, path);
        VaultFileCodec.ReadFile(path); // readable again
    }

    [Fact]
    public void Catalog_hierarchy_rules()
    {
        var c = new VaultCatalog();
        var f1 = c.AddFolder("A");
        var f2 = c.AddFolder("B");
        var nb = c.AddNotebook(f1.Id, "Carnet");
        var sub = c.AddNotebook(f1.Id, "Sous-carnet", nb.Id);
        Assert.Throws<InvalidOperationException>(() => c.AddNotebook(f2.Id, "X", nb.Id));
        Assert.Throws<ArgumentException>(() => c.AddFolder("   "));
        var note = c.AddNote(sub.Id, "N");
        c.TrashFolder(f1.Id);
        Assert.NotNull(note.TrashedUtc);
        c.RestoreNote(note.Id);
        Assert.Null(c.Folders.Single(f => f.Id == f1.Id).TrashedUtc);
        Assert.Null(c.Notebooks.Single(n => n.Id == sub.Id).TrashedUtc);
    }
}
