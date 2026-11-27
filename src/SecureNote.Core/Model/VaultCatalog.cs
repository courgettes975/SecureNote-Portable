using System.Text.Json.Serialization;
using SecureNote.Core.Text;

namespace SecureNote.Core.Model;

public enum NoteKind
{
    PlainText = 0,
    /// <summary>Rich note (images, attachments) — phase 5. A plain note is never converted silently.</summary>
    Rich = 1,
}

public enum CatalogItemKind
{
    Folder = 0,
    Notebook = 1,
    Note = 2,
}

/// <summary>A place an item can be moved to: a folder root (<see cref="NotebookId"/> null) or a notebook.</summary>
public sealed record MoveDestination(Guid FolderId, Guid? NotebookId, string Path);

public sealed record TrashEntry(CatalogItemKind Kind, Guid Id, string Name, DateTimeOffset TrashedUtc);

public sealed class FolderNode
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public int SortOrder { get; set; }
    public DateTimeOffset CreatedUtc { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? TrashedUtc { get; set; }
}

public sealed class NotebookNode
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid FolderId { get; set; }
    /// <summary>Non-null for a sub-notebook.</summary>
    public Guid? ParentNotebookId { get; set; }
    public string Name { get; set; } = "";
    public int SortOrder { get; set; }
    public DateTimeOffset CreatedUtc { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? TrashedUtc { get; set; }
}

public sealed class NoteMeta
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid NotebookId { get; set; }
    public string Title { get; set; } = "";
    public NoteKind Kind { get; set; } = NoteKind.PlainText;
    public DateTimeOffset CreatedUtc { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ModifiedUtc { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Encoding id from <see cref="EncodingCatalog"/> (e.g. "utf-8", "windows-1252"). Used for export and conversions.</summary>
    public string EncodingId { get; set; } = EncodingCatalog.Utf8Id;
    public bool HasBom { get; set; }
    public LineEnding LineEnding { get; set; } = LineEnding.CrLf;

    public bool Pinned { get; set; }
    public bool Favorite { get; set; }
    public int SortOrder { get; set; }
    public DateTimeOffset? TrashedUtc { get; set; }
}

/// <summary>
/// An attachment (or image) of a note. Its bytes live in encrypted 1 MiB chunk records inside the vault;
/// this metadata (name, size, hash, caption) is part of the encrypted catalogue.
/// </summary>
public sealed class AttachmentMeta
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid NoteId { get; set; }
    public string FileName { get; set; } = "";
    public long Size { get; set; }
    public int ChunkCount { get; set; }
    /// <summary>SHA-256 of the stored bytes, upper-case hexadecimal.</summary>
    public string Sha256 { get; set; } = "";
    /// <summary>Detected type description at import time (from the content, not the extension).</summary>
    public string TypeDescription { get; set; } = "";
    public bool IsImage { get; set; }
    public string? ImageFormat { get; set; }
    public string Caption { get; set; } = "";
    public string AltText { get; set; } = "";
    /// <summary>Display width in exports, as a percentage of the text width (10–100).</summary>
    public int DisplayWidthPercent { get; set; } = 100;
    public DateTimeOffset AddedUtc { get; init; } = DateTimeOffset.UtcNow;
}

/// <summary>An earlier content of a note, kept (encrypted) when versioning is enabled for the vault.</summary>
public sealed class NoteVersionMeta
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid NoteId { get; set; }
    /// <summary>When this content was replaced by a newer one.</summary>
    public DateTimeOffset SavedUtc { get; init; } = DateTimeOffset.UtcNow;
    public int Bytes { get; set; }
}

public sealed class VaultSettings
{
    public int AutoLockMinutes { get; set; } = 10;
    public bool KeepNoteVersions { get; set; }
    public int MaxVersionsPerNote { get; set; } = 20;
}

/// <summary>
/// The encrypted catalogue: the whole tree and every note's metadata.
/// Note bodies are stored in separate encrypted records and decrypted on demand.
/// </summary>
public sealed class VaultCatalog
{
    public int CatalogVersion { get; set; } = 1;
    public List<FolderNode> Folders { get; set; } = [];
    public List<NotebookNode> Notebooks { get; set; } = [];
    public List<NoteMeta> Notes { get; set; } = [];
    public List<AttachmentMeta> Attachments { get; set; } = [];
    public List<NoteVersionMeta> Versions { get; set; } = [];
    public VaultSettings Settings { get; set; } = new();

    [JsonIgnore]
    public IEnumerable<FolderNode> ActiveFolders => Folders.Where(f => f.TrashedUtc is null).OrderBy(f => f.SortOrder).ThenBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase);

    public FolderNode AddFolder(string name)
    {
        var f = new FolderNode { Name = RequireName(name), SortOrder = Folders.Count };
        Folders.Add(f);
        return f;
    }

    public NotebookNode AddNotebook(Guid folderId, string name, Guid? parentNotebookId = null)
    {
        if (!Folders.Any(f => f.Id == folderId))
            throw new InvalidOperationException("Dossier introuvable.");
        if (parentNotebookId is { } p)
        {
            var parent = Notebooks.FirstOrDefault(n => n.Id == p) ?? throw new InvalidOperationException("Carnet parent introuvable.");
            if (parent.FolderId != folderId)
                throw new InvalidOperationException("Le sous-carnet doit appartenir au même dossier que son parent.");
        }
        var nb = new NotebookNode { FolderId = folderId, ParentNotebookId = parentNotebookId, Name = RequireName(name), SortOrder = Notebooks.Count };
        Notebooks.Add(nb);
        return nb;
    }

    public NoteMeta AddNote(Guid notebookId, string title)
    {
        if (!Notebooks.Any(n => n.Id == notebookId))
            throw new InvalidOperationException("Carnet introuvable.");
        var note = new NoteMeta { NotebookId = notebookId, Title = RequireName(title), SortOrder = Notes.Count };
        Notes.Add(note);
        return note;
    }

    public IEnumerable<NotebookNode> NotebooksOf(Guid folderId, Guid? parent = null) =>
        Notebooks.Where(n => n.FolderId == folderId && n.ParentNotebookId == parent && n.TrashedUtc is null)
                 .OrderBy(n => n.SortOrder).ThenBy(n => n.Name, StringComparer.CurrentCultureIgnoreCase);

    public IEnumerable<NoteMeta> NotesOf(Guid notebookId) =>
        Notes.Where(n => n.NotebookId == notebookId && n.TrashedUtc is null)
             .OrderByDescending(n => n.Pinned).ThenBy(n => n.SortOrder).ThenBy(n => n.Title, StringComparer.CurrentCultureIgnoreCase);

    /// <summary>
    /// "Name (copie)", then "Name (copie 2)", "Name (copie 3)"… — the first one not already used among
    /// <paramref name="siblings"/>. The base name is shortened when needed so the result stays within 255 characters.
    /// </summary>
    public static string UniqueCopyName(string name, IEnumerable<string> siblings)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(siblings);
        var taken = new HashSet<string>(siblings, StringComparer.CurrentCultureIgnoreCase);
        string Make(string suffix)
        {
            int room = 255 - suffix.Length;
            return (name.Length > room ? name[..room].TrimEnd() : name) + suffix;
        }
        var candidate = Make(" (copie)");
        for (int i = 2; taken.Contains(candidate); i++) candidate = Make($" (copie {i})");
        return candidate;
    }

    /// <summary>
    /// Places where an item can be moved. For a note: every active notebook except its current one. For a notebook:
    /// the root of every folder and every active notebook except itself, its sub-notebooks and its current place.
    /// </summary>
    public IReadOnlyList<MoveDestination> MoveDestinations(CatalogItemKind kind, Guid id)
    {
        if (kind == CatalogItemKind.Folder) return [];
        var list = new List<MoveDestination>();
        var excluded = kind == CatalogItemKind.Notebook ? DescendantNotebookIds(id).ToHashSet() : [];
        NotebookNode? current = kind == CatalogItemKind.Notebook ? Notebooks.FirstOrDefault(n => n.Id == id) : null;
        Guid? currentNotebook = kind == CatalogItemKind.Note ? FindNote(id).NotebookId : null;

        foreach (var folder in ActiveFolders)
        {
            if (kind == CatalogItemKind.Notebook && !(current is not null && current.FolderId == folder.Id && current.ParentNotebookId is null))
                list.Add(new MoveDestination(folder.Id, null, folder.Name + " (racine du dossier)"));
            Walk(folder, null, folder.Name);
        }
        return list;

        void Walk(FolderNode folder, Guid? parent, string path)
        {
            foreach (var nb in NotebooksOf(folder.Id, parent))
            {
                if (excluded.Contains(nb.Id)) continue;
                var here = path + " › " + nb.Name;
                bool isCurrentPlace = nb.Id == currentNotebook || (current is not null && current.ParentNotebookId == nb.Id);
                if (!isCurrentPlace) list.Add(new MoveDestination(folder.Id, nb.Id, here));
                Walk(folder, nb.Id, here);
            }
        }
    }

    /// <summary>Moves a note to another notebook (of any folder). Its attachments and versions follow it.</summary>
    public void MoveNote(Guid noteId, Guid targetNotebookId)
    {
        var note = FindNote(noteId);
        if (note.TrashedUtc is not null) throw new InvalidOperationException("Une note de la corbeille ne peut pas être déplacée : restaurez-la d'abord.");
        var target = Notebooks.FirstOrDefault(n => n.Id == targetNotebookId && n.TrashedUtc is null)
                     ?? throw new InvalidOperationException("Carnet de destination introuvable.");
        if (note.NotebookId == target.Id) return;
        note.NotebookId = target.Id;
        note.SortOrder = Notes.Count(n => n.NotebookId == target.Id);
    }

    /// <summary>
    /// Moves a notebook with everything it contains to another folder, and/or under another notebook of that folder
    /// (<paramref name="targetParentNotebookId"/> null = directly in the folder). A notebook cannot go into itself or
    /// into one of its own sub-notebooks.
    /// </summary>
    public void MoveNotebook(Guid notebookId, Guid targetFolderId, Guid? targetParentNotebookId)
    {
        var nb = Notebooks.FirstOrDefault(n => n.Id == notebookId) ?? throw new InvalidOperationException("Carnet introuvable.");
        if (nb.TrashedUtc is not null) throw new InvalidOperationException("Un carnet de la corbeille ne peut pas être déplacé : restaurez-le d'abord.");
        if (!Folders.Any(f => f.Id == targetFolderId && f.TrashedUtc is null)) throw new InvalidOperationException("Dossier de destination introuvable.");
        var subtree = DescendantNotebookIds(nb.Id).ToList();
        if (targetParentNotebookId is { } parentId)
        {
            var parent = Notebooks.FirstOrDefault(n => n.Id == parentId && n.TrashedUtc is null)
                         ?? throw new InvalidOperationException("Carnet de destination introuvable.");
            if (parent.FolderId != targetFolderId) throw new InvalidOperationException("Le carnet de destination n'appartient pas au dossier indiqué.");
            if (subtree.Contains(parentId)) throw new InvalidOperationException("Un carnet ne peut pas être déplacé dans lui-même ni dans l'un de ses sous-carnets.");
        }
        if (nb.FolderId == targetFolderId && nb.ParentNotebookId == targetParentNotebookId) return;
        foreach (var id in subtree) Notebooks.First(n => n.Id == id).FolderId = targetFolderId;
        nb.ParentNotebookId = targetParentNotebookId;
        nb.SortOrder = Notebooks.Count(n => n.FolderId == targetFolderId && n.ParentNotebookId == targetParentNotebookId);
    }

    /// <summary>Suggested title for a copy of a note: unique among the active notes of the same notebook.</summary>
    public string CopyNameForNote(Guid noteId)
    {
        var note = FindNote(noteId);
        return UniqueCopyName(note.Title, Notes.Where(n => n.NotebookId == note.NotebookId && n.TrashedUtc is null).Select(n => n.Title));
    }

    /// <summary>Suggested name for a copy of a notebook: unique among the active notebooks next to it.</summary>
    public string CopyNameForNotebook(Guid notebookId)
    {
        var nb = Notebooks.FirstOrDefault(n => n.Id == notebookId) ?? throw new InvalidOperationException("Carnet introuvable.");
        return UniqueCopyName(nb.Name, Notebooks
            .Where(n => n.FolderId == nb.FolderId && n.ParentNotebookId == nb.ParentNotebookId && n.TrashedUtc is null)
            .Select(n => n.Name));
    }

    /// <summary>Versions of a note, most recent first.</summary>
    public IEnumerable<NoteVersionMeta> VersionsOf(Guid noteId) =>
        Versions.Where(v => v.NoteId == noteId).OrderByDescending(v => v.SavedUtc);

    public IEnumerable<AttachmentMeta> AttachmentsOf(Guid noteId) =>
        Attachments.Where(a => a.NoteId == noteId).OrderBy(a => a.AddedUtc);

    public AttachmentMeta FindAttachment(Guid id) =>
        Attachments.FirstOrDefault(a => a.Id == id) ?? throw new InvalidOperationException("Pièce jointe introuvable.");

    /// <summary>Marker inserted in a rich note's text where an image must appear in exports.</summary>
    public static string ImageMarker(AttachmentMeta a) => $"[[image:{a.FileName}]]";

    public IEnumerable<NoteMeta> TrashedNotes => Notes.Where(n => n.TrashedUtc is not null);

    /// <summary>Logical delete (internal recycle bin). Data is physically removed only by <see cref="PurgeNote"/> + save (compaction).</summary>
    public void TrashNote(Guid noteId) => FindNote(noteId).TrashedUtc = DateTimeOffset.UtcNow;

    public void RestoreNote(Guid noteId)
    {
        var n = FindNote(noteId);
        n.TrashedUtc = null;
        // If its notebook was trashed or removed, the note stays orphaned: restore the notebook chain too.
        var nb = Notebooks.FirstOrDefault(x => x.Id == n.NotebookId);
        while (nb is not null)
        {
            nb.TrashedUtc = null;
            var folder = Folders.FirstOrDefault(f => f.Id == nb.FolderId);
            if (folder is not null) folder.TrashedUtc = null;
            nb = nb.ParentNotebookId is { } pid ? Notebooks.FirstOrDefault(x => x.Id == pid) : null;
        }
    }

    /// <summary>Permanently removes the note from the catalogue. Returns true when found (its content record must then be dropped).</summary>
    public bool PurgeNote(Guid noteId) => Notes.RemoveAll(n => n.Id == noteId) > 0;

    /// <summary>Trashes a notebook with its sub-notebooks and notes. Everything trashed together shares one timestamp,
    /// so that restoring the notebook brings back exactly what this operation removed.</summary>
    public void TrashNotebook(Guid notebookId) => TrashNotebook(notebookId, DateTimeOffset.UtcNow);

    private void TrashNotebook(Guid notebookId, DateTimeOffset stamp)
    {
        foreach (var id in DescendantNotebookIds(notebookId).ToList())
        {
            var nb = Notebooks.First(n => n.Id == id);
            if (nb.TrashedUtc is null) nb.TrashedUtc = stamp;
            foreach (var note in Notes.Where(n => n.NotebookId == id && n.TrashedUtc is null)) note.TrashedUtc = stamp;
        }
    }

    public void TrashFolder(Guid folderId)
    {
        var folder = Folders.FirstOrDefault(f => f.Id == folderId) ?? throw new InvalidOperationException("Dossier introuvable.");
        var stamp = DateTimeOffset.UtcNow;
        foreach (var nb in Notebooks.Where(n => n.FolderId == folderId && n.ParentNotebookId is null && n.TrashedUtc is null).ToList())
            TrashNotebook(nb.Id, stamp);
        folder.TrashedUtc = stamp;
    }

    public void RestoreNotebook(Guid notebookId)
    {
        var root = Notebooks.FirstOrDefault(n => n.Id == notebookId) ?? throw new InvalidOperationException("Carnet introuvable.");
        var stamp = root.TrashedUtc;
        foreach (var id in DescendantNotebookIds(notebookId).ToList())
        {
            var nb = Notebooks.First(n => n.Id == id);
            if (nb.TrashedUtc == stamp) nb.TrashedUtc = null;
            foreach (var note in Notes.Where(n => n.NotebookId == id && n.TrashedUtc == stamp)) note.TrashedUtc = null;
        }
        // A restored notebook must be reachable: restore its parents too.
        for (var p = root; p is not null; p = p.ParentNotebookId is { } pid ? Notebooks.FirstOrDefault(x => x.Id == pid) : null)
            p.TrashedUtc = null;
        if (Folders.FirstOrDefault(f => f.Id == root.FolderId) is { } folder) folder.TrashedUtc = null;
    }

    public void RestoreFolder(Guid folderId)
    {
        var folder = Folders.FirstOrDefault(f => f.Id == folderId) ?? throw new InvalidOperationException("Dossier introuvable.");
        var stamp = folder.TrashedUtc;
        folder.TrashedUtc = null;
        foreach (var nb in Notebooks.Where(n => n.FolderId == folderId && n.TrashedUtc == stamp))
        {
            nb.TrashedUtc = null;
            foreach (var note in Notes.Where(n => n.NotebookId == nb.Id && n.TrashedUtc == stamp)) note.TrashedUtc = null;
        }
    }

    /// <summary>What the recycle bin shows: only the item the user actually trashed, not everything it contained.</summary>
    public IReadOnlyList<TrashEntry> TrashEntries()
    {
        var list = new List<TrashEntry>();
        foreach (var f in Folders.Where(f => f.TrashedUtc is not null))
            list.Add(new(CatalogItemKind.Folder, f.Id, f.Name, f.TrashedUtc!.Value));
        foreach (var nb in Notebooks.Where(n => n.TrashedUtc is not null))
        {
            var parentStamp = nb.ParentNotebookId is { } pid
                ? Notebooks.FirstOrDefault(x => x.Id == pid)?.TrashedUtc
                : Folders.FirstOrDefault(f => f.Id == nb.FolderId)?.TrashedUtc;
            if (parentStamp != nb.TrashedUtc) list.Add(new(CatalogItemKind.Notebook, nb.Id, nb.Name, nb.TrashedUtc!.Value));
        }
        foreach (var n in Notes.Where(n => n.TrashedUtc is not null))
        {
            if (Notebooks.FirstOrDefault(x => x.Id == n.NotebookId)?.TrashedUtc != n.TrashedUtc)
                list.Add(new(CatalogItemKind.Note, n.Id, n.Title, n.TrashedUtc!.Value));
        }
        return list.OrderByDescending(e => e.TrashedUtc).ToList();
    }

    public void Restore(TrashEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        switch (entry.Kind)
        {
            case CatalogItemKind.Folder: RestoreFolder(entry.Id); break;
            case CatalogItemKind.Notebook: RestoreNotebook(entry.Id); break;
            default: RestoreNote(entry.Id); break;
        }
    }

    /// <summary>Permanently removes one trashed entry and everything in it. Returns the number of notes destroyed.</summary>
    public int Purge(TrashEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        switch (entry.Kind)
        {
            case CatalogItemKind.Note:
                return PurgeNote(entry.Id) ? 1 : 0;
            case CatalogItemKind.Notebook:
                return PurgeNotebooks(DescendantNotebookIds(entry.Id).ToHashSet());
            default:
                int n = PurgeNotebooks(Notebooks.Where(x => x.FolderId == entry.Id).Select(x => x.Id).ToHashSet());
                Folders.RemoveAll(f => f.Id == entry.Id);
                return n;
        }
    }

    /// <summary>Empties the recycle bin. Returns the number of notes destroyed.</summary>
    public int PurgeAllTrash()
    {
        int n = 0;
        foreach (var e in TrashEntries()) n += Purge(e);
        return n;
    }

    private int PurgeNotebooks(HashSet<Guid> ids)
    {
        int n = Notes.RemoveAll(x => ids.Contains(x.NotebookId));
        Notebooks.RemoveAll(x => ids.Contains(x.Id));
        return n;
    }

    public IEnumerable<Guid> DescendantNotebookIds(Guid notebookId)
    {
        yield return notebookId;
        foreach (var child in Notebooks.Where(n => n.ParentNotebookId == notebookId).ToList())
            foreach (var d in DescendantNotebookIds(child.Id))
                yield return d;
    }

    public NoteMeta FindNote(Guid id) => Notes.FirstOrDefault(n => n.Id == id) ?? throw new InvalidOperationException("Note introuvable.");

    public static string RequireName(string name)
    {
        var trimmed = (name ?? "").Trim();
        if (trimmed.Length == 0) throw new ArgumentException("Le nom ne peut pas être vide.", nameof(name));
        if (trimmed.Length > 255) throw new ArgumentException("Nom trop long (255 caractères maximum).", nameof(name));
        return trimmed;
    }
}
