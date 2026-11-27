using SecureNote.Core.Model;
using SecureNote.Vault;

namespace SecureNote.Tests;

public class MoveTests
{
    private const string Pwd = "correct horse battery staple";

    /// <summary>Perso: A (sub A1 > A11), B ; Travail: C.</summary>
    private static (VaultCatalog C, FolderNode Perso, FolderNode Travail, NotebookNode A, NotebookNode A1, NotebookNode A11, NotebookNode B, NotebookNode Cn) Tree()
    {
        var c = new VaultCatalog();
        var perso = c.AddFolder("Perso");
        var travail = c.AddFolder("Travail");
        var a = c.AddNotebook(perso.Id, "A");
        var a1 = c.AddNotebook(perso.Id, "A1", a.Id);
        var a11 = c.AddNotebook(perso.Id, "A11", a1.Id);
        var b = c.AddNotebook(perso.Id, "B");
        var cn = c.AddNotebook(travail.Id, "C");
        return (c, perso, travail, a, a1, a11, b, cn);
    }

    [Fact]
    public void A_note_moves_to_a_notebook_of_another_folder_and_keeps_everything()
    {
        var (c, _, _, a, _, _, _, cn) = Tree();
        var note = c.AddNote(a.Id, "Note");
        note.Pinned = true;
        c.Attachments.Add(new AttachmentMeta { NoteId = note.Id, FileName = "p.bin" });

        c.MoveNote(note.Id, cn.Id);

        Assert.Equal(cn.Id, note.NotebookId);
        Assert.True(note.Pinned);
        Assert.Single(c.AttachmentsOf(note.Id));
        Assert.Empty(c.NotesOf(a.Id));
        Assert.Same(note, Assert.Single(c.NotesOf(cn.Id)));
        c.MoveNote(note.Id, cn.Id);                                    // same place: nothing happens
        Assert.Equal(cn.Id, note.NotebookId);
    }

    [Fact]
    public void A_note_cannot_go_to_the_recycle_bin_or_to_a_missing_notebook()
    {
        var (c, _, _, a, _, _, b, _) = Tree();
        var note = c.AddNote(a.Id, "Note");
        Assert.Throws<InvalidOperationException>(() => c.MoveNote(note.Id, Guid.NewGuid()));
        c.TrashNotebook(b.Id);
        Assert.Throws<InvalidOperationException>(() => c.MoveNote(note.Id, b.Id));
        c.TrashNote(note.Id);
        Assert.Throws<InvalidOperationException>(() => c.MoveNote(note.Id, a.Id));
    }

    [Fact]
    public void A_notebook_moves_to_another_folder_with_its_whole_subtree()
    {
        var (c, perso, travail, a, a1, a11, _, _) = Tree();
        var deep = c.AddNote(a11.Id, "Profonde");
        var trashed = c.AddNote(a1.Id, "Jetée");
        c.TrashNote(trashed.Id);

        c.MoveNotebook(a.Id, travail.Id, null);

        Assert.All(new[] { a, a1, a11 }, n => Assert.Equal(travail.Id, n.FolderId));
        Assert.Null(a.ParentNotebookId);
        Assert.Equal(a.Id, a1.ParentNotebookId);                       // structure below it is unchanged
        Assert.Equal(a1.Id, a11.ParentNotebookId);
        Assert.Contains(c.NotebooksOf(travail.Id), n => n.Id == a.Id);
        Assert.DoesNotContain(c.NotebooksOf(perso.Id), n => n.Id == a.Id);
        Assert.Same(deep, Assert.Single(c.NotesOf(a11.Id)));
        Assert.Single(c.TrashEntries());                               // the trashed note is still listed, once
    }

    [Fact]
    public void A_notebook_moves_under_another_notebook_of_another_folder()
    {
        var (c, _, travail, a, a1, _, b, cn) = Tree();
        c.MoveNotebook(b.Id, travail.Id, cn.Id);
        Assert.Equal((travail.Id, cn.Id), (b.FolderId, b.ParentNotebookId));
        c.MoveNotebook(a1.Id, a1.FolderId, null);                      // a sub-notebook becomes a top-level notebook
        Assert.Null(a1.ParentNotebookId);
        Assert.Equal(a.Id, c.Notebooks.Single(n => n.Name == "A").Id);
    }

    [Fact]
    public void A_notebook_cannot_be_moved_into_itself_or_its_descendants_or_inconsistent_places()
    {
        var (c, perso, travail, a, a1, a11, _, cn) = Tree();
        Assert.Throws<InvalidOperationException>(() => c.MoveNotebook(a.Id, perso.Id, a.Id));
        Assert.Throws<InvalidOperationException>(() => c.MoveNotebook(a.Id, perso.Id, a1.Id));
        Assert.Throws<InvalidOperationException>(() => c.MoveNotebook(a.Id, perso.Id, a11.Id));
        Assert.Throws<InvalidOperationException>(() => c.MoveNotebook(a.Id, perso.Id, cn.Id));     // parent is in another folder
        Assert.Throws<InvalidOperationException>(() => c.MoveNotebook(a.Id, Guid.NewGuid(), null));
        c.TrashFolder(travail.Id);
        Assert.Throws<InvalidOperationException>(() => c.MoveNotebook(a.Id, travail.Id, null));
        Assert.Throws<InvalidOperationException>(() => c.MoveNotebook(cn.Id, perso.Id, null));    // trashed notebook
        Assert.Equal((perso.Id, (Guid?)null), (a.FolderId, a.ParentNotebookId));                   // nothing moved
        Assert.Equal(a.Id, a1.ParentNotebookId);
    }

    [Fact]
    public void Destinations_exclude_the_current_place_and_the_notebook_own_subtree()
    {
        var (c, perso, travail, a, a1, _, b, cn) = Tree();
        var note = c.AddNote(a.Id, "Note");

        var forNote = c.MoveDestinations(CatalogItemKind.Note, note.Id).Select(d => d.Path).ToList();
        Assert.DoesNotContain("Perso › A", forNote);                                                // where it already is
        Assert.Contains("Perso › A › A1", forNote);
        Assert.Contains("Perso › B", forNote);
        Assert.Contains("Travail › C", forNote);
        Assert.DoesNotContain(forNote, p => p.Contains("racine", StringComparison.Ordinal));        // a note needs a notebook

        var forNotebook = c.MoveDestinations(CatalogItemKind.Notebook, a.Id);
        var paths = forNotebook.Select(d => d.Path).ToList();
        Assert.DoesNotContain("Perso (racine du dossier)", paths);                                  // already there
        Assert.Contains("Travail (racine du dossier)", paths);
        Assert.Contains("Perso › B", paths);
        Assert.Contains("Travail › C", paths);
        Assert.DoesNotContain(paths, p => p.StartsWith("Perso › A", StringComparison.Ordinal));      // itself and its sub-notebooks

        var forSub = c.MoveDestinations(CatalogItemKind.Notebook, a1.Id).Select(d => d.Path).ToList();
        Assert.Contains("Perso (racine du dossier)", forSub);                                        // can leave its parent
        Assert.DoesNotContain("Perso › A", forSub);                                                  // its current parent
        Assert.Empty(c.MoveDestinations(CatalogItemKind.Folder, perso.Id));
        Assert.Equal(travail.Id, forNotebook.Single(d => d.Path == "Travail › C").FolderId);
        Assert.Equal(cn.Id, forNotebook.Single(d => d.Path == "Travail › C").NotebookId);
        Assert.Equal(b.Id, forNotebook.Single(d => d.Path == "Perso › B").NotebookId);
    }

    [Fact]
    public async Task Moves_survive_a_save_and_reopen_and_attachments_stay_readable()
    {
        using var dir = new TempDir();
        var path = dir.File("v.snvault");
        var s = VaultSession.Create(path, Pwd, TestSupport.Services(), false).Session;
        var perso = s.Catalog.AddFolder("Perso");
        var travail = s.Catalog.AddFolder("Travail");
        var a = s.Catalog.AddNotebook(perso.Id, "A");
        var c = s.Catalog.AddNotebook(travail.Id, "C");
        var note = s.Catalog.AddNote(a.Id, "Note");
        s.SetNoteText(note.Id, "contenu");
        var att = s.AddAttachment(note.Id, "p.bin", new MemoryStream([1, 2, 3, 4]));
        s.Save();

        s.Catalog.MoveNote(note.Id, c.Id);
        s.Catalog.MoveNotebook(a.Id, travail.Id, c.Id);
        s.MarkCatalogChanged();
        s.Save();
        s.Dispose();

        using var o = await VaultSession.OpenAsync(path, new UnlockRequest { Password = Pwd }, TestSupport.Services());
        Assert.Equal(c.Id, o.Catalog.FindNote(note.Id).NotebookId);
        Assert.Equal((travail.Id, c.Id), (o.Catalog.Notebooks.Single(n => n.Id == a.Id).FolderId, o.Catalog.Notebooks.Single(n => n.Id == a.Id).ParentNotebookId));
        Assert.Equal("contenu", o.GetNoteText(note.Id));
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, o.ReadAttachment(att.Id));
        Assert.Empty(o.VerifyIntegrity());
    }
}
