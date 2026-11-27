using SecureNote.Core.Model;
using SecureNote.Core.Text;
using SecureNote.Vault;
using SecureNote.Vault.Format;
using SecureNote.Vault.Transfer;

namespace SecureNote.Tests;

public class Phase8Tests
{
    private const string Pwd = "correct horse battery staple";

    private static (VaultSession S, NoteMeta Note, string Path) NewVault(TempDir dir)
    {
        var path = dir.File("v.snvault");
        var s = VaultSession.Create(path, Pwd, TestSupport.Services(), false).Session;
        var note = s.Catalog.AddNote(s.Catalog.AddNotebook(s.Catalog.AddFolder("F").Id, "N").Id, "Note");
        return (s, note, path);
    }

    // ───────────── versioning ─────────────

    [Fact]
    public void No_version_is_kept_unless_the_option_is_enabled()
    {
        using var dir = new TempDir();
        var (s, note, path) = NewVault(dir);
        s.SetNoteText(note.Id, "un"); s.Save();
        s.SetNoteText(note.Id, "deux"); s.Save();
        Assert.Empty(s.Catalog.Versions);
        Assert.DoesNotContain(VaultFileCodec.ReadFile(path).Records, r => r.Type == RecordType.NoteVersion);
        s.Dispose();
    }

    [Fact]
    public async Task Replaced_contents_are_kept_encrypted_and_can_be_read_back()
    {
        using var dir = new TempDir();
        var (s, note, path) = NewVault(dir);
        s.Catalog.Settings.KeepNoteVersions = true;
        s.SetNoteText(note.Id, "version A SECRET-A"); s.Save();   // first content: nothing to version yet
        Assert.Empty(s.Catalog.Versions);
        s.SetNoteText(note.Id, "version B"); s.Save();
        s.SetNoteText(note.Id, "version B"); s.Save();            // identical content: no new version
        s.SetNoteText(note.Id, "version C"); s.Save();
        s.Dispose();

        Assert.DoesNotContain("SECRET-A", System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(path)), StringComparison.Ordinal);
        using var o = await VaultSession.OpenAsync(path, new UnlockRequest { Password = Pwd }, TestSupport.Services());
        var versions = o.Catalog.VersionsOf(note.Id).ToList();
        Assert.Equal(2, versions.Count);
        Assert.Equal("version B", o.GetNoteVersionText(versions[0].Id)); // most recent first
        Assert.Equal("version A SECRET-A", o.GetNoteVersionText(versions[1].Id));
        Assert.Equal("version C", o.GetNoteText(note.Id));
        Assert.Empty(o.VerifyIntegrity());
    }

    [Fact]
    public void Old_versions_are_pruned_and_disappear_with_their_note()
    {
        using var dir = new TempDir();
        var (s, note, path) = NewVault(dir);
        s.Catalog.Settings.KeepNoteVersions = true;
        s.Catalog.Settings.MaxVersionsPerNote = 3;
        for (int i = 0; i < 7; i++)
        {
            s.SetNoteText(note.Id, "contenu " + i);
            s.Save();
        }
        var kept = s.Catalog.VersionsOf(note.Id).Select(v => s.GetNoteVersionText(v.Id)).ToList();
        Assert.Equal(["contenu 5", "contenu 4", "contenu 3"], kept);
        Assert.Equal(3, VaultFileCodec.ReadFile(path).Records.Count(r => r.Type == RecordType.NoteVersion));

        s.Catalog.TrashNote(note.Id);
        s.Catalog.PurgeAllTrash();
        s.MarkCatalogChanged();
        s.Save();
        Assert.Empty(s.Catalog.Versions);
        Assert.DoesNotContain(VaultFileCodec.ReadFile(path).Records, r => r.Type == RecordType.NoteVersion);
        s.Dispose();
    }

    [Fact]
    public async Task Versions_survive_a_master_key_rotation_and_a_failed_save_adds_none()
    {
        using var dir = new TempDir();
        var (s, note, path) = NewVault(dir);
        s.Catalog.Settings.KeepNoteVersions = true;
        s.SetNoteText(note.Id, "A"); s.Save();
        s.SetNoteText(note.Id, "B"); s.Save();

        s.SetNoteText(note.Id, "C");
        s.Writer = new Vault.Storage.AtomicFileWriter { StreamWrapper = fs => new FailingStream(fs, 200) };
        Assert.Throws<IOException>(() => s.Save());
        Assert.Single(s.Catalog.Versions);                         // the failed save did not leave a phantom version
        s.Writer = new Vault.Storage.AtomicFileWriter();

        s.RotateMasterKey("nouvelle phrase de passe apres rotation", false);
        s.Dispose();
        using var o = await VaultSession.OpenAsync(path, new UnlockRequest { Password = "nouvelle phrase de passe apres rotation" }, TestSupport.Services());
        var versions = o.Catalog.VersionsOf(note.Id).Select(v => o.GetNoteVersionText(v.Id)).ToList();
        Assert.Equal(["B", "A"], versions);
        Assert.Equal("C", o.GetNoteText(note.Id));
    }

    // ───────────── demonstration data ─────────────

    [Fact]
    public async Task Demo_data_is_consistent_exportable_and_contains_nothing_but_fiction()
    {
        using var dir = new TempDir();
        var path = dir.File("demo.snvault");
        var s = VaultSession.Create(path, Pwd, TestSupport.Services(), true).Session;
        int count = DemoData.Populate(s);
        s.Save();
        s.Dispose();

        using var o = await VaultSession.OpenAsync(path, new UnlockRequest { Password = Pwd }, TestSupport.Services());
        Assert.Equal(count, o.Catalog.Notes.Count);
        Assert.True(count >= 10);
        Assert.Equal(2, o.Catalog.ActiveFolders.Count());
        Assert.Contains(o.Catalog.Notebooks, n => n.ParentNotebookId is not null);       // a sub-notebook
        Assert.Single(o.Catalog.TrashEntries());                                          // something to restore
        Assert.Single(o.Catalog.Attachments);
        Assert.Empty(o.VerifyIntegrity());

        // Every note fits the encoding it declares: exporting the demo never loses a character.
        var notes = TxtTransfer.SelectNotes(o.Catalog, null, null);
        Assert.Empty(TxtTransfer.FindLossyNotes(o, notes, new TxtExportOptions()));
        var export = TxtTransfer.Export(o, notes, dir.File("out"), new TxtExportOptions { ExportAttachments = true, WriteIndex = true });
        Assert.Equal(notes.Count, export.FileCount);

        // The formatting example is a rich note whose Markdown really contains a table and the styles it describes.
        var formatted = o.Catalog.Notes.Single(n => n.Title == "Mise en forme et tableaux");
        Assert.Equal(NoteKind.Rich, formatted.Kind);
        var parsed = SecureNote.Core.Markdown.MarkdownParser.Parse(o.GetNoteText(formatted.Id));
        var table = Assert.Single(parsed.Blocks.OfType<SecureNote.Core.Markdown.MdTableBlock>());
        Assert.Equal(["Fruit", "Quantité", "Prix"], table.Table.Header);
        Assert.Equal(2, table.Table.Rows.Count);
        Assert.Contains(parsed.Lines, l => l.Kind == SecureNote.Core.Markdown.LineKind.Task && l.Checked);

        // The search example given in the welcome note finds the two recipes (and the welcome note that names the word).
        Assert.Equal(3, TxtTransfer.Search(o, notes, new SearchOptions("cannelle")).Select(h => h.Note.Id).Distinct().Count());

        // The "wrongly decoded" example is repaired by re-reading its bytes as UTF-8.
        var broken = o.Catalog.Notes.Single(n => n.Title == "Texte mal décodé");
        Assert.Equal(EncodingCatalog.Windows1252Id, broken.EncodingId);
        var repaired = TextCodec.Reinterpret(o.GetNoteText(broken.Id), broken.EncodingId, EncodingCatalog.Utf8Id);
        Assert.Contains("été, Noël, cœur, 10 €", repaired, StringComparison.Ordinal);
        Assert.DoesNotContain('�', repaired);

        // Line endings match what each note announces.
        foreach (var n in o.Catalog.Notes.Where(n => n.TrashedUtc is null))
        {
            var stats = LineEndings.Analyze(o.GetNoteText(n.Id));
            Assert.False(stats.IsMixed, n.Title);
            if (stats.HasAny) Assert.Equal(n.LineEnding, stats.Dominant);
        }
    }
}
