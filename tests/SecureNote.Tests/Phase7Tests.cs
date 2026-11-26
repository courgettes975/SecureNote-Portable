using System.Security.Cryptography;
using SecureNote.Hardware.Simulated;
using SecureNote.Vault;
using SecureNote.Vault.Format;
using SecureNote.Vault.Storage;

namespace SecureNote.Tests;

/// <summary>Hardening: partial corruption, repair on a copy, master key rotation, crash leftovers.</summary>
public class Phase7Tests
{
    private const string Pwd = "correct horse battery staple";

    /// <summary>Vault with 3 notes and 1 attachment; returns the byte offset of each record body in the file.</summary>
    private static (string Path, Guid[] Notes, Guid Attachment, string? Code) BuildVault(TempDir dir)
    {
        var path = dir.File("v.snvault");
        var c = VaultSession.Create(path, Pwd, TestSupport.Services(), withRecoveryCode: true);
        var s = c.Session;
        var nb = s.Catalog.AddNotebook(s.Catalog.AddFolder("Dossier").Id, "Carnet");
        var ids = new Guid[3];
        for (int i = 0; i < 3; i++)
        {
            var n = s.Catalog.AddNote(nb.Id, $"Note {i}");
            s.SetNoteText(n.Id, $"contenu {i} " + new string((char)('a' + i), 400));
            ids[i] = n.Id;
        }
        var att = s.AddAttachment(ids[0], "plan.bin", new MemoryStream(RandomNumberGenerator.GetBytes(2500)));
        s.Save();
        s.Dispose();
        return (path, ids, att.Id, c.RecoveryCode);
    }

    /// <summary>Flips one byte in the middle of the ciphertext of the first record matching the predicate.</summary>
    private static void CorruptRecord(string path, Func<VaultRecord, bool> which)
    {
        var bytes = File.ReadAllBytes(path);
        var target = VaultFileCodec.ReadFile(path).Records.First(which);
        int index = bytes.AsSpan().IndexOf(target.CiphertextAndTag);
        Assert.True(index > 0);
        bytes[index + target.CiphertextAndTag.Length / 2] ^= 0x55;
        File.WriteAllBytes(path, bytes);
    }

    [Fact]
    public async Task Partially_corrupted_vault_still_opens_and_only_the_damaged_note_is_unreadable()
    {
        using var dir = new TempDir();
        var (path, notes, _, _) = BuildVault(dir);
        CorruptRecord(path, r => r.Type == RecordType.NoteContent && r.Id == notes[1]);

        using var s = await VaultSession.OpenAsync(path, new UnlockRequest { Password = Pwd }, TestSupport.Services());
        Assert.StartsWith("contenu 0", s.GetNoteText(notes[0]), StringComparison.Ordinal);
        Assert.Throws<VaultIntegrityException>(() => s.GetNoteText(notes[1]));
        Assert.StartsWith("contenu 2", s.GetNoteText(notes[2]), StringComparison.Ordinal);
        var problem = Assert.Single(s.VerifyIntegrity());
        Assert.Contains("Note 1", problem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Repair_writes_a_new_vault_with_everything_still_readable_and_never_touches_the_original()
    {
        using var dir = new TempDir();
        var (path, notes, attachment, code) = BuildVault(dir);
        CorruptRecord(path, r => r.Type == RecordType.NoteContent && r.Id == notes[1]);
        CorruptRecord(path, r => r.Type == RecordType.AttachmentChunk);
        var damagedBytes = File.ReadAllBytes(path);
        var repaired = dir.File("repare.snvault");

        var report = await VaultSession.RepairToCopyAsync(path, repaired, new UnlockRequest { Password = Pwd }, TestSupport.Services());

        Assert.Equal(damagedBytes, File.ReadAllBytes(path));
        Assert.Equal((2, 1, 0, 1), (report.NotesRecovered, report.NotesLost, report.AttachmentsRecovered, report.AttachmentsLost));
        Assert.False(report.CatalogRebuilt);
        Assert.False(report.NothingLost);

        // The repaired copy is a fully valid vault, openable with every original method.
        using var s = await VaultSession.OpenAsync(repaired, new UnlockRequest { RecoveryCode = code }, TestSupport.Services());
        Assert.Empty(s.VerifyIntegrity());
        Assert.StartsWith("contenu 0", s.GetNoteText(notes[0]), StringComparison.Ordinal);
        Assert.Contains("Contenu perdu", s.GetNoteText(notes[1]), StringComparison.Ordinal);
        Assert.StartsWith("[contenu perdu] Note 1", s.Catalog.FindNote(notes[1]).Title, StringComparison.Ordinal);
        Assert.DoesNotContain(s.Catalog.Attachments, a => a.Id == attachment);

        await Assert.ThrowsAsync<IOException>(() => VaultSession.RepairToCopyAsync(path, repaired, new UnlockRequest { Password = Pwd }, TestSupport.Services()));
        await Assert.ThrowsAsync<IOException>(() => VaultSession.RepairToCopyAsync(path, path, new UnlockRequest { Password = Pwd }, TestSupport.Services()));
    }

    [Fact]
    public async Task Repair_rebuilds_a_recovery_notebook_when_the_catalogue_is_lost()
    {
        using var dir = new TempDir();
        var (path, _, _, _) = BuildVault(dir);
        CorruptRecord(path, r => r.Type == RecordType.Catalog);
        await Assert.ThrowsAnyAsync<VaultFormatException>(() => VaultSession.OpenAsync(path, new UnlockRequest { Password = Pwd }, TestSupport.Services()));

        var repaired = dir.File("repare.snvault");
        var report = await VaultSession.RepairToCopyAsync(path, repaired, new UnlockRequest { Password = Pwd }, TestSupport.Services());
        Assert.True(report.CatalogRebuilt);
        Assert.Equal((3, 0, 1, 0), (report.NotesRecovered, report.NotesLost, report.AttachmentsRecovered, report.AttachmentsLost));

        using var s = await VaultSession.OpenAsync(repaired, new UnlockRequest { Password = Pwd }, TestSupport.Services());
        Assert.Equal("Récupération", Assert.Single(s.Catalog.Folders).Name);
        var texts = s.Catalog.Notes.Select(n => s.GetNoteText(n.Id)).ToList();
        for (int i = 0; i < 3; i++) Assert.Contains(texts, t => t.StartsWith($"contenu {i}", StringComparison.Ordinal));
        var rescued = Assert.Single(s.Catalog.Attachments);
        Assert.Equal(2500, rescued.Size);
        Assert.Equal(2500, s.ReadAttachment(rescued.Id).Length);
    }

    [Fact]
    public async Task Repair_salvages_the_beginning_of_a_truncated_file()
    {
        using var dir = new TempDir();
        var (path, _, _, _) = BuildVault(dir);
        var bytes = File.ReadAllBytes(path);
        File.WriteAllBytes(path, bytes[..(bytes.Length - 1500)]); // cuts the attachment and the trailer
        await Assert.ThrowsAnyAsync<VaultFormatException>(() => VaultSession.OpenAsync(path, new UnlockRequest { Password = Pwd }, TestSupport.Services()));

        var repaired = dir.File("repare.snvault");
        var report = await VaultSession.RepairToCopyAsync(path, repaired, new UnlockRequest { Password = Pwd }, TestSupport.Services());
        Assert.True(report.FileDamaged);
        Assert.Equal(3, report.NotesRecovered);
        Assert.Equal(1, report.AttachmentsLost);
        using var s = await VaultSession.OpenAsync(repaired, new UnlockRequest { Password = Pwd }, TestSupport.Services());
        Assert.Equal(3, s.Catalog.Notes.Count);
        Assert.Empty(s.VerifyIntegrity());
    }

    [Fact]
    public async Task Repair_needs_a_valid_unlock_method_and_a_readable_header()
    {
        using var dir = new TempDir();
        var (path, _, _, _) = BuildVault(dir);
        await Assert.ThrowsAsync<VaultUnlockException>(() => VaultSession.RepairToCopyAsync(path, dir.File("x.snvault"), new UnlockRequest { Password = "faux" }, TestSupport.Services()));
        Assert.False(File.Exists(dir.File("x.snvault")));

        File.WriteAllBytes(path, File.ReadAllBytes(path)[..40]); // header itself destroyed
        await Assert.ThrowsAnyAsync<VaultFormatException>(() => VaultSession.RepairToCopyAsync(path, dir.File("y.snvault"), new UnlockRequest { Password = Pwd }, TestSupport.Services()));
    }

    [Fact]
    public async Task Master_key_rotation_reencrypts_everything_and_revokes_all_previous_methods()
    {
        using var dir = new TempDir();
        var sim = new SimulatedHardwareKeyProvider();
        sim.AddKey();
        var svc = TestSupport.Services(sim);
        var path = dir.File("v.snvault");
        var creation = VaultSession.Create(path, Pwd, svc, withRecoveryCode: true);
        var s = creation.Session;
        var note = s.Catalog.AddNote(s.Catalog.AddNotebook(s.Catalog.AddFolder("F").Id, "N").Id, "Note");
        s.SetNoteText(note.Id, "texte à conserver");
        var data = RandomNumberGenerator.GetBytes(1_200_000);
        var att = s.AddAttachment(note.Id, "gros.bin", new MemoryStream(data));
        await s.AddHardwareSlotAsync(sim, "Clé");
        s.Save();
        var before = VaultFileCodec.ReadFile(path).Records.Where(r => r.Type != RecordType.Catalog).ToDictionary(r => r.Key, r => Convert.ToHexString(r.Tag));
        File.Copy(path, dir.File("ancien.snvault"));

        var newCode = s.RotateMasterKey("nouvelle phrase de passe apres rotation", withRecoveryCode: true);

        Assert.NotNull(newCode);
        Assert.Equal(2, s.KeySlots.Count);
        Assert.DoesNotContain(s.KeySlots, k => KeySlotTypes.NeedsHardware(k.Type));
        Assert.Equal("texte à conserver", s.GetNoteText(note.Id));
        Assert.Equal(data, s.ReadAttachment(att.Id));
        s.Dispose();

        // Every record was re-encrypted (new tags), none copied.
        var after = VaultFileCodec.ReadFile(path).Records.Where(r => r.Type != RecordType.Catalog).ToList();
        Assert.Equal(before.Count, after.Count);
        Assert.All(after, r => Assert.NotEqual(before[r.Key], Convert.ToHexString(r.Tag)));

        // Old password, old recovery code and the hardware key no longer open the vault…
        await Assert.ThrowsAsync<VaultUnlockException>(() => VaultSession.OpenAsync(path, new UnlockRequest { Password = Pwd }, svc));
        await Assert.ThrowsAsync<VaultUnlockException>(() => VaultSession.OpenAsync(path, new UnlockRequest { RecoveryCode = creation.RecoveryCode }, svc));
        await Assert.ThrowsAsync<VaultUnlockException>(() => VaultSession.OpenAsync(path, new UnlockRequest { UseHardware = true }, svc));
        // …the new ones do, and the content is intact.
        using (var o = await VaultSession.OpenAsync(path, new UnlockRequest { RecoveryCode = newCode }, svc))
        {
            Assert.Empty(o.VerifyIntegrity());
            Assert.Equal(data, o.ReadAttachment(att.Id));
        }
        // A copy made before the rotation is still opened by the OLD password: rotation does not reach old copies.
        using (var old = await VaultSession.OpenAsync(dir.File("ancien.snvault"), new UnlockRequest { Password = Pwd }, svc))
            Assert.Equal("texte à conserver", old.GetNoteText(note.Id));
    }

    [Fact]
    public async Task Rotation_is_refused_without_change_when_a_record_is_corrupted()
    {
        using var dir = new TempDir();
        var (path, notes, _, _) = BuildVault(dir);
        CorruptRecord(path, r => r.Type == RecordType.NoteContent && r.Id == notes[2]);
        var s = await VaultSession.OpenAsync(path, new UnlockRequest { Password = Pwd }, TestSupport.Services());
        var bytes = File.ReadAllBytes(path);
        Assert.Throws<VaultIntegrityException>(() => s.RotateMasterKey("une autre phrase de passe", true));
        Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.Equal(2, s.KeySlots.Count);
        Assert.StartsWith("contenu 0", s.GetNoteText(notes[0]), StringComparison.Ordinal); // session still usable with the old key
        s.Dispose();
    }

    [Fact]
    public async Task Leftovers_of_a_crashed_write_are_removed_and_the_vault_is_unaffected()
    {
        using var dir = new TempDir();
        var (path, notes, _, _) = BuildVault(dir);
        File.WriteAllBytes(dir.File(".sn-0123456789abcdef.tmp"), new byte[300]); // half-written file left by a crash
        File.WriteAllText(dir.File("notes.tmp"), "fichier de l'utilisateur");

        Assert.Equal(1, AtomicFileWriter.CleanupStaleTempFiles(dir.Path));
        Assert.False(File.Exists(dir.File(".sn-0123456789abcdef.tmp")));
        Assert.True(File.Exists(dir.File("notes.tmp"))); // only our own temp files are touched
        using var s = await VaultSession.OpenAsync(path, new UnlockRequest { Password = Pwd }, TestSupport.Services());
        Assert.StartsWith("contenu 0", s.GetNoteText(notes[0]), StringComparison.Ordinal);
    }
}
