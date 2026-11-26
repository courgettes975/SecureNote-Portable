using System.Security.Cryptography;
using System.Text;
using SecureNote.Core.Model;
using SecureNote.Core.Text;
using SecureNote.Vault;
using SecureNote.Vault.Format;

namespace SecureNote.Tests;

public class CopyTests
{
    private const string Pwd = "correct horse battery staple";

    /// <summary>Folder > "Source" (2 notes, one with an attachment, one trashed) > "Sous" (1 note) .</summary>
    private static (VaultSession S, string Path, NotebookNode Source, NoteMeta Rich, byte[] Data) Build(TempDir dir)
    {
        var path = dir.File("v.snvault");
        var s = VaultSession.Create(path, Pwd, TestSupport.Services(), false).Session;
        var folder = s.Catalog.AddFolder("Dossier");
        var source = s.Catalog.AddNotebook(folder.Id, "Source");
        var sub = s.Catalog.AddNotebook(folder.Id, "Sous", source.Id);

        var rich = s.Catalog.AddNote(source.Id, "Rapport");
        rich.Kind = NoteKind.Rich;
        rich.EncodingId = EncodingCatalog.Windows1252Id;
        rich.LineEnding = LineEnding.Lf;
        rich.Pinned = true;
        rich.Favorite = true;
        s.SetNoteText(rich.Id, "Texte du rapport\n[[image:plan.bin]]");
        var data = RandomNumberGenerator.GetBytes(1_500_000);
        var att = s.AddAttachment(rich.Id, "plan.bin", new MemoryStream(data));
        att.Caption = "Légende";
        att.DisplayWidthPercent = 60;

        var plain = s.Catalog.AddNote(source.Id, "Mémo");
        s.SetNoteText(plain.Id, "mémo simple");
        var trashed = s.Catalog.AddNote(source.Id, "Jeté");
        s.SetNoteText(trashed.Id, "à la corbeille");
        s.Catalog.TrashNote(trashed.Id);
        var inSub = s.Catalog.AddNote(sub.Id, "Dans le sous-carnet");
        s.SetNoteText(inSub.Id, "contenu profond");
        s.Save();
        return (s, path, source, rich, data);
    }

    [Theory]
    [InlineData("Note", new string[0], "Note (copie)")]
    [InlineData("Note", new[] { "Note (copie)" }, "Note (copie 2)")]
    [InlineData("Note", new[] { "note (COPIE)", "Note (copie 2)" }, "Note (copie 3)")]
    [InlineData("Note", new[] { "Autre" }, "Note (copie)")]
    public void Copy_names_are_unique_among_siblings(string name, string[] siblings, string expected) =>
        Assert.Equal(expected, VaultCatalog.UniqueCopyName(name, siblings));

    [Fact]
    public void Copy_name_stays_within_255_characters()
    {
        var name = VaultCatalog.UniqueCopyName(new string('x', 255), []);
        Assert.Equal(255, name.Length);
        Assert.EndsWith(" (copie)", name, StringComparison.Ordinal);
        Assert.Equal(255, VaultCatalog.UniqueCopyName(new string('x', 255), [name]).Length);
    }

    [Fact]
    public async Task Note_copy_keeps_text_settings_and_attachments_and_is_independent_of_the_original()
    {
        using var dir = new TempDir();
        var (s, path, _, rich, data) = Build(dir);

        var r = s.DuplicateNote(rich.Id);
        var copy = s.Catalog.FindNote(r.RootId);
        Assert.Equal("Rapport (copie)", copy.Title);
        Assert.Equal((0, 1, 1), (r.Notebooks, r.Notes, r.Attachments));
        Assert.Equal(rich.NotebookId, copy.NotebookId);
        Assert.Equal((NoteKind.Rich, EncodingCatalog.Windows1252Id, LineEnding.Lf), (copy.Kind, copy.EncodingId, copy.LineEnding));
        Assert.False(copy.Pinned || copy.Favorite);                    // personal marks are not copied
        Assert.Equal(s.GetNoteText(rich.Id), s.GetNoteText(copy.Id));
        var copied = Assert.Single(s.Catalog.AttachmentsOf(copy.Id));
        Assert.NotEqual(s.Catalog.AttachmentsOf(rich.Id).Single().Id, copied.Id);
        Assert.Equal(("plan.bin", "Légende", 60), (copied.FileName, copied.Caption, copied.DisplayWidthPercent));
        Assert.Equal(data, s.ReadAttachment(copied.Id));
        Assert.True(s.IsDirty);

        Assert.Equal("Rapport (copie 2)", s.Catalog.CopyNameForNote(rich.Id));

        // Independence: editing or deleting the original does not touch the copy, before and after a round trip.
        s.SetNoteText(rich.Id, "modifié");
        s.RemoveAttachment(s.Catalog.AttachmentsOf(rich.Id).Single().Id);
        s.Save();
        s.Dispose();
        using var o = await VaultSession.OpenAsync(path, new UnlockRequest { Password = Pwd }, TestSupport.Services());
        Assert.StartsWith("Texte du rapport", o.GetNoteText(copy.Id), StringComparison.Ordinal);
        Assert.Equal(data, o.ReadAttachment(o.Catalog.AttachmentsOf(copy.Id).Single().Id));
        Assert.Empty(o.VerifyIntegrity());
    }

    [Fact]
    public void Copied_attachment_is_stored_encrypted_under_its_own_identifier()
    {
        using var dir = new TempDir();
        var (s, path, _, rich, _) = Build(dir);
        s.DuplicateNote(rich.Id);
        s.Save();
        var chunks = VaultFileCodec.ReadFile(path).Records.Where(r => r.Type == RecordType.AttachmentChunk).ToList();
        Assert.Equal(4, chunks.Count);                                  // 2 chunks for the original + 2 for the copy
        Assert.Equal(2, chunks.Select(c => c.Id).Distinct().Count());
        Assert.Equal(4, chunks.Select(c => Convert.ToHexString(c.Nonce)).Distinct().Count());
        Assert.DoesNotContain("plan.bin", Encoding.Latin1.GetString(File.ReadAllBytes(path)), StringComparison.Ordinal);
        s.Dispose();
    }

    [Fact]
    public async Task Notebook_copy_is_deep_skips_the_recycle_bin_and_survives_a_round_trip()
    {
        using var dir = new TempDir();
        var (s, path, source, _, data) = Build(dir);

        var r = s.DuplicateNotebook(source.Id);
        Assert.Equal((2, 3, 1), (r.Notebooks, r.Notes, r.Attachments)); // copy + sub-notebook; Rapport, Mémo, Dans le sous-carnet
        var copy = s.Catalog.Notebooks.Single(n => n.Id == r.RootId);
        Assert.Equal("Source (copie)", copy.Name);
        Assert.Equal((source.FolderId, source.ParentNotebookId), (copy.FolderId, copy.ParentNotebookId));
        var sub = Assert.Single(s.Catalog.Notebooks, n => n.ParentNotebookId == copy.Id);
        Assert.Equal("Sous", sub.Name);
        Assert.Equal(["Mémo", "Rapport"], s.Catalog.NotesOf(copy.Id).Select(n => n.Title).Order());
        Assert.Equal("Dans le sous-carnet", Assert.Single(s.Catalog.NotesOf(sub.Id)).Title);
        Assert.DoesNotContain(s.Catalog.NotesOf(copy.Id), n => n.Title == "Jeté");
        // Source untouched.
        Assert.Equal(3, s.Catalog.Notes.Count(n => n.NotebookId == source.Id));
        s.Save();
        s.Dispose();

        using var o = await VaultSession.OpenAsync(path, new UnlockRequest { Password = Pwd }, TestSupport.Services());
        var rapport = o.Catalog.NotesOf(copy.Id).Single(n => n.Title == "Rapport");
        Assert.Equal(data, o.ReadAttachment(o.Catalog.AttachmentsOf(rapport.Id).Single().Id));
        Assert.Equal("contenu profond", o.GetNoteText(o.Catalog.NotesOf(sub.Id).Single().Id));
        Assert.Empty(o.VerifyIntegrity());
    }

    [Fact]
    public async Task A_corrupted_attachment_makes_the_copy_fail_without_changing_the_vault()
    {
        using var dir = new TempDir();
        var (s, path, source, _, _) = Build(dir);
        s.Dispose();
        var bytes = File.ReadAllBytes(path);
        var chunk = VaultFileCodec.ReadFile(path).Records.First(r => r.Type == RecordType.AttachmentChunk).CiphertextAndTag;
        bytes[bytes.AsSpan().IndexOf(chunk) + 100] ^= 0x40;
        File.WriteAllBytes(path, bytes);

        using var o = await VaultSession.OpenAsync(path, new UnlockRequest { Password = Pwd }, TestSupport.Services());
        int notebooks = o.Catalog.Notebooks.Count, notes = o.Catalog.Notes.Count, attachments = o.Catalog.Attachments.Count;
        Assert.Throws<VaultIntegrityException>(() => o.DuplicateNotebook(source.Id));
        Assert.Equal((notebooks, notes, attachments), (o.Catalog.Notebooks.Count, o.Catalog.Notes.Count, o.Catalog.Attachments.Count));
        Assert.False(o.IsDirty);
        Assert.Single(o.VerifyIntegrity());                             // only the pre-existing damage remains, no half-copy
    }

    [Fact]
    public void Copy_to_another_notebook_and_invalid_targets()
    {
        using var dir = new TempDir();
        var (s, _, _, rich, _) = Build(dir);
        var other = s.Catalog.AddNotebook(s.Catalog.Folders[0].Id, "Autre");
        var r = s.DuplicateNote(rich.Id, "Ailleurs", other.Id);
        Assert.Equal(other.Id, s.Catalog.FindNote(r.RootId).NotebookId);
        Assert.Throws<InvalidOperationException>(() => s.DuplicateNote(rich.Id, "x", Guid.NewGuid()));
        Assert.Throws<InvalidOperationException>(() => s.DuplicateNotebook(Guid.NewGuid()));
        Assert.Throws<ArgumentException>(() => s.DuplicateNote(rich.Id, "   "));
        Assert.Single(s.Catalog.Notes, n => n.Title == "Ailleurs");     // the refused copies left nothing behind
        s.Dispose();
    }
}
