using System.Text;
using SecureNote.Core.Model;
using SecureNote.Core.Portable;
using SecureNote.Core.Text;
using SecureNote.Vault;
using SecureNote.Vault.Transfer;

namespace SecureNote.Tests;

public class Phase3Tests
{
    private const string Pwd = "correct horse battery staple";

    private static VaultSession NewVault(TempDir dir) =>
        VaultSession.Create(dir.File("v.snvault"), Pwd, TestSupport.Services(), false).Session;

    // ───────────── search ─────────────

    [Fact]
    public void Search_plain_is_literal_and_case_insensitive_by_default()
    {
        var text = "Prix: 10.5 (TTC)\r\nprix: 1005\nPRIX";
        var hits = TextSearch.FindAll(text, new SearchOptions("prix"));
        Assert.Equal(3, hits.Count);
        Assert.Equal((1, 1), (hits[0].Line, hits[0].Column));
        Assert.Equal((2, 1), (hits[1].Line, hits[1].Column));
        Assert.Equal(3, hits[2].Line);
        Assert.Single(TextSearch.FindAll(text, new SearchOptions("prix", CaseSensitive: true)));
        // "." and "(" are not regex operators in plain mode
        Assert.Single(TextSearch.FindAll(text, new SearchOptions("10.5 (TTC)")));
    }

    [Fact]
    public void Search_regex_whole_word_and_invalid_pattern()
    {
        var text = "chat chaton\nchat";
        Assert.Equal(3, TextSearch.FindAll(text, new SearchOptions("chat")).Count);
        Assert.Equal(2, TextSearch.FindAll(text, new SearchOptions("chat", WholeWord: true)).Count);
        Assert.Equal(2, TextSearch.FindAll(text, new SearchOptions(@"^chat\b", UseRegex: true)).Count);
        Assert.ThrowsAny<ArgumentException>(() => TextSearch.FindAll(text, new SearchOptions("(", UseRegex: true)));
        Assert.ThrowsAny<ArgumentException>(() => TextSearch.FindAll(text, new SearchOptions("")));
    }

    [Fact]
    public void Replace_all_plain_is_literal_and_regex_supports_groups()
    {
        Assert.Equal("a $1 b $1", TextSearch.ReplaceAll("a X b x", new SearchOptions("x"), "$1", out int n));
        Assert.Equal(2, n);
        Assert.Equal("Dupont Jean", TextSearch.ReplaceAll("Jean Dupont", new SearchOptions(@"(\w+) (\w+)", UseRegex: true), "$2 $1", out n));
        Assert.Equal(1, n);
    }

    [Fact]
    public void Search_across_notebook_and_vault()
    {
        using var dir = new TempDir();
        using var s = NewVault(dir);
        var f = s.Catalog.AddFolder("F");
        var a = s.Catalog.AddNotebook(f.Id, "A");
        var b = s.Catalog.AddNotebook(f.Id, "B");
        var n1 = s.Catalog.AddNote(a.Id, "n1"); s.SetNoteText(n1.Id, "aiguille ici");
        var n2 = s.Catalog.AddNote(b.Id, "n2"); s.SetNoteText(n2.Id, "rien\nune AIGUILLE là");
        var n3 = s.Catalog.AddNote(b.Id, "n3"); s.SetNoteText(n3.Id, "aiguille supprimée");
        s.Catalog.TrashNote(n3.Id);

        var all = TxtTransfer.Search(s, TxtTransfer.SelectNotes(s.Catalog, null, null), new SearchOptions("aiguille"));
        Assert.Equal(2, all.Count); // trashed notes are not searched
        var inB = TxtTransfer.Search(s, TxtTransfer.SelectNotes(s.Catalog, CatalogItemKind.Notebook, b.Id), new SearchOptions("aiguille"));
        var hit = Assert.Single(inB);
        Assert.Equal(n2.Id, hit.Note.Id);
        Assert.Equal(2, hit.Match.Line);
    }

    // ───────────── TXT import / export ─────────────

    [Theory]
    [InlineData(EncodingCatalog.Utf8Id, true, "\r\n")]
    [InlineData(EncodingCatalog.Utf8Id, false, "\n")]
    [InlineData(EncodingCatalog.Utf16LeId, true, "\r\n")]
    [InlineData(EncodingCatalog.Utf16BeId, true, "\r")]
    public void Import_then_export_reproduces_the_file_byte_for_byte(string encodingId, bool bom, string eol)
    {
        using var dir = new TempDir();
        using var s = NewVault(dir);
        var nb = s.Catalog.AddNotebook(s.Catalog.AddFolder("F").Id, "N");
        var original = TextCodec.Encode($"Élève à Noël : 10 €{eol}ligne 2{eol}", encodingId, bom);
        var source = dir.File("Mon fichier.txt");
        File.WriteAllBytes(source, original);

        var note = TxtTransfer.ImportFile(s, nb.Id, source);
        Assert.Equal("Mon fichier", note.Title);
        Assert.Equal(encodingId, note.EncodingId);
        Assert.Equal(bom, note.HasBom);
        Assert.Equal(eol, note.LineEnding.ToSequence());

        var result = TxtTransfer.Export(s, [note], dir.File("out"), new TxtExportOptions { CreateFolderStructure = false });
        Assert.Equal(original, File.ReadAllBytes(Assert.Single(result.WrittenFiles)));
    }

    [Fact]
    public void Import_of_legacy_ansi_file_keeps_accents()
    {
        using var dir = new TempDir();
        using var s = NewVault(dir);
        var nb = s.Catalog.AddNotebook(s.Catalog.AddFolder("F").Id, "N");
        var source = dir.File("ansi.txt");
        File.WriteAllBytes(source, TextCodec.Encode("été à Noël", EncodingCatalog.AnsiId, false));
        var note = TxtTransfer.ImportFile(s, nb.Id, source);
        Assert.Equal(EncodingCatalog.AnsiId, note.EncodingId);
        Assert.Equal("été à Noël", s.GetNoteText(note.Id));
    }

    [Fact]
    public void Export_with_structure_sanitized_names_duplicates_and_index()
    {
        using var dir = new TempDir();
        using var s = NewVault(dir);
        var f = s.Catalog.AddFolder("Travail: 2026");
        var nb = s.Catalog.AddNotebook(f.Id, "Projets");
        var sub = s.Catalog.AddNotebook(f.Id, "CON", nb.Id);
        foreach (var (book, title) in new[] { (nb, "a/b?"), (nb, "a/b?"), (sub, "note") })
            s.SetNoteText(s.Catalog.AddNote(book.Id, title).Id, "x");

        var outDir = dir.File("export");
        var r = TxtTransfer.Export(s, TxtTransfer.SelectNotes(s.Catalog, null, null), outDir, new TxtExportOptions { WriteIndex = true });

        Assert.Equal(3, r.FileCount);
        Assert.True(File.Exists(Path.Combine(outDir, "Travail_ 2026", "Projets", "a_b_.txt")));
        Assert.True(File.Exists(Path.Combine(outDir, "Travail_ 2026", "Projets", "a_b_ (2).txt")));
        Assert.True(File.Exists(Path.Combine(outDir, "Travail_ 2026", "Projets", "_CON", "note.txt")));
        Assert.NotNull(r.IndexPath);
        Assert.Contains("a/b?", File.ReadAllText(r.IndexPath!), StringComparison.Ordinal);
    }

    [Fact]
    public void Export_converts_encoding_line_endings_and_bom_on_request()
    {
        using var dir = new TempDir();
        using var s = NewVault(dir);
        var nb = s.Catalog.AddNotebook(s.Catalog.AddFolder("F").Id, "N");
        var note = s.Catalog.AddNote(nb.Id, "n");
        s.SetNoteText(note.Id, "é\r\nb");

        var r = TxtTransfer.Export(s, [note], dir.File("o1"), new TxtExportOptions { EncodingId = EncodingCatalog.Utf16LeId, WithBom = true, LineEnding = LineEnding.Lf, CreateFolderStructure = false });
        Assert.Equal(new byte[] { 0xFF, 0xFE, 0xE9, 0, 0x0A, 0, 0x62, 0 }, File.ReadAllBytes(r.WrittenFiles[0]));

        // BOM is never written for a non-Unicode encoding, even if requested.
        r = TxtTransfer.Export(s, [note], dir.File("o2"), new TxtExportOptions { EncodingId = EncodingCatalog.Windows1252Id, WithBom = true, CreateFolderStructure = false });
        Assert.Equal(new byte[] { 0xE9, 0x0D, 0x0A, 0x62 }, File.ReadAllBytes(r.WrittenFiles[0]));
    }

    [Fact]
    public void Export_refuses_silent_character_loss()
    {
        using var dir = new TempDir();
        using var s = NewVault(dir);
        var nb = s.Catalog.AddNotebook(s.Catalog.AddFolder("F").Id, "N");
        var ok = s.Catalog.AddNote(nb.Id, "ok"); s.SetNoteText(ok.Id, "abc");
        var bad = s.Catalog.AddNote(nb.Id, "kanji"); s.SetNoteText(bad.Id, "漢字");
        var options = new TxtExportOptions { EncodingId = EncodingCatalog.Windows1252Id, CreateFolderStructure = false };

        var lossy = Assert.Single(TxtTransfer.FindLossyNotes(s, [ok, bad], options));
        Assert.Equal(bad.Id, lossy.Note.Id);
        Assert.Equal(2, lossy.Lost.Count);
        Assert.Throws<EncoderFallbackException>(() => TxtTransfer.Export(s, [ok, bad], dir.File("o"), options));

        var consent = new TxtExportOptions { EncodingId = EncodingCatalog.Windows1252Id, CreateFolderStructure = false, AllowLoss = true };
        var r = TxtTransfer.Export(s, [bad], dir.File("o2"), consent);
        Assert.Equal("??"u8.ToArray(), File.ReadAllBytes(r.WrittenFiles[0]));
    }

    [Theory]
    [InlineData("a<b>:c", "a_b__c")]
    [InlineData("  fin. ", "fin")]
    [InlineData("", "Sans titre")]
    [InlineData("nul", "_nul")]
    [InlineData("COM1.txt", "_COM1.txt")]
    public void File_names_are_sanitized(string title, string expected) => Assert.Equal(expected, FileNames.Sanitize(title));

    // ───────────── recycle bin ─────────────

    [Fact]
    public void Trash_lists_only_what_the_user_trashed_and_restores_exactly_that()
    {
        var c = new VaultCatalog();
        var f = c.AddFolder("F");
        var nb = c.AddNotebook(f.Id, "NB");
        var sub = c.AddNotebook(f.Id, "Sub", nb.Id);
        var early = c.AddNote(nb.Id, "supprimée avant");
        var kept = c.AddNote(sub.Id, "dans le sous-carnet");

        c.TrashNote(early.Id);
        Thread.Sleep(5);
        c.TrashNotebook(nb.Id);

        var entries = c.TrashEntries();
        Assert.Equal(2, entries.Count); // the note trashed earlier + the notebook (not its content)
        Assert.Contains(entries, e => e.Kind == CatalogItemKind.Notebook && e.Id == nb.Id);
        Assert.Contains(entries, e => e.Kind == CatalogItemKind.Note && e.Id == early.Id);

        c.Restore(entries.Single(e => e.Kind == CatalogItemKind.Notebook));
        Assert.Null(kept.TrashedUtc);
        Assert.Null(sub.TrashedUtc);
        Assert.NotNull(early.TrashedUtc); // was trashed separately: stays in the bin
        Assert.Single(c.TrashEntries());
    }

    [Fact]
    public async Task Emptying_the_trash_removes_data_from_the_file()
    {
        using var dir = new TempDir();
        var path = dir.File("v.snvault");
        var s = VaultSession.Create(path, Pwd, TestSupport.Services(), false).Session;
        var f = s.Catalog.AddFolder("F");
        var nb = s.Catalog.AddNotebook(f.Id, "NB");
        var keep = s.Catalog.AddNote(s.Catalog.AddNotebook(f.Id, "Autre").Id, "garder"); s.SetNoteText(keep.Id, "ok");
        for (int i = 0; i < 3; i++) s.SetNoteText(s.Catalog.AddNote(nb.Id, "n" + i).Id, new string('z', 5000));
        s.Save();
        long before = new FileInfo(path).Length;

        s.Catalog.TrashNotebook(nb.Id);
        Assert.Equal(3, s.Catalog.PurgeAllTrash());
        s.MarkCatalogChanged();
        s.Save();
        s.Dispose();

        Assert.True(new FileInfo(path).Length < before - 14000);
        using var o = await VaultSession.OpenAsync(path, new UnlockRequest { Password = Pwd }, TestSupport.Services());
        Assert.Equal("ok", o.GetNoteText(keep.Id));
        Assert.Single(o.Catalog.Notes);
        Assert.Empty(o.Catalog.TrashEntries());
    }
}
