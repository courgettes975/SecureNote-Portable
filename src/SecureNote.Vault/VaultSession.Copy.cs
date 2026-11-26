using System.Security.Cryptography;
using SecureNote.Core.Model;
using SecureNote.Vault.Format;

namespace SecureNote.Vault;

/// <summary>What a duplication created: used for the status message and for the rollback on failure.</summary>
public sealed record CopyResult(Guid RootId, int Notebooks, int Notes, int Attachments);

/// <summary>Duplication of notes and notebooks.</summary>
public sealed partial class VaultSession
{
    private sealed class CopyScope
    {
        public List<Guid> Notebooks { get; } = [];
        public List<Guid> Notes { get; } = [];
        public List<Guid> Attachments { get; } = [];
    }

    /// <summary>
    /// Copies a note (text, encoding, BOM, line endings, rich/plain kind and attachments) next to the original, or
    /// into <paramref name="targetNotebookId"/>. Attachments are re-encrypted under new identifiers, so the copy is
    /// fully independent of the original. Versions, pin and favourite are not copied. All or nothing: if any part of
    /// the note cannot be decrypted, the vault is left unchanged and <see cref="VaultIntegrityException"/> is thrown.
    /// </summary>
    public CopyResult DuplicateNote(Guid noteId, string? title = null, Guid? targetNotebookId = null)
    {
        EnsureUnlocked();
        var source = Catalog.FindNote(noteId);
        var notebook = targetNotebookId ?? source.NotebookId;
        if (!Catalog.Notebooks.Any(n => n.Id == notebook)) throw new InvalidOperationException("Carnet introuvable.");
        var scope = new CopyScope();
        try
        {
            var copy = CopyNote(source, notebook, title ?? Catalog.CopyNameForNote(noteId), scope);
            IsDirty = true;
            return new CopyResult(copy.Id, 0, scope.Notes.Count, scope.Attachments.Count);
        }
        catch
        {
            Rollback(scope);
            throw;
        }
    }

    /// <summary>
    /// Copies a notebook next to the original with its sub-notebooks, its notes and their attachments. Notes and
    /// notebooks that are in the recycle bin are not copied. All or nothing, like <see cref="DuplicateNote"/>.
    /// </summary>
    public CopyResult DuplicateNotebook(Guid notebookId, string? name = null)
    {
        EnsureUnlocked();
        var source = Catalog.Notebooks.FirstOrDefault(n => n.Id == notebookId) ?? throw new InvalidOperationException("Carnet introuvable.");
        var scope = new CopyScope();
        try
        {
            var copy = CopyNotebook(source, source.ParentNotebookId, name ?? Catalog.CopyNameForNotebook(notebookId), scope);
            IsDirty = true;
            return new CopyResult(copy.Id, scope.Notebooks.Count, scope.Notes.Count, scope.Attachments.Count);
        }
        catch
        {
            Rollback(scope);
            throw;
        }
    }

    private NotebookNode CopyNotebook(NotebookNode source, Guid? parentId, string name, CopyScope scope)
    {
        var copy = new NotebookNode
        {
            FolderId = source.FolderId,
            ParentNotebookId = parentId,
            Name = VaultCatalog.RequireName(name),
            SortOrder = Catalog.Notebooks.Count,
        };
        Catalog.Notebooks.Add(copy);
        scope.Notebooks.Add(copy.Id);

        foreach (var note in Catalog.Notes.Where(n => n.NotebookId == source.Id && n.TrashedUtc is null).OrderBy(n => n.SortOrder).ToList())
            CopyNote(note, copy.Id, note.Title, scope);
        foreach (var child in Catalog.Notebooks.Where(n => n.ParentNotebookId == source.Id && n.TrashedUtc is null).OrderBy(n => n.SortOrder).ToList())
            CopyNotebook(child, copy.Id, child.Name, scope);
        return copy;
    }

    private NoteMeta CopyNote(NoteMeta source, Guid notebookId, string title, CopyScope scope)
    {
        var text = GetNoteText(source.Id); // throws VaultIntegrityException before anything is added for this note
        var copy = new NoteMeta
        {
            NotebookId = notebookId,
            Title = VaultCatalog.RequireName(title),
            Kind = source.Kind,
            EncodingId = source.EncodingId,
            HasBom = source.HasBom,
            LineEnding = source.LineEnding,
            SortOrder = Catalog.Notes.Count,
        };
        Catalog.Notes.Add(copy);
        scope.Notes.Add(copy.Id);
        _dirtyTexts[copy.Id] = text;
        foreach (var attachment in Catalog.AttachmentsOf(source.Id).ToList())
            CopyAttachment(attachment, copy.Id, scope);
        return copy;
    }

    private void CopyAttachment(AttachmentMeta source, Guid newNoteId, CopyScope scope)
    {
        var copy = new AttachmentMeta
        {
            NoteId = newNoteId,
            FileName = source.FileName,
            Size = source.Size,
            ChunkCount = source.ChunkCount,
            Sha256 = source.Sha256,
            TypeDescription = source.TypeDescription,
            IsImage = source.IsImage,
            ImageFormat = source.ImageFormat,
            Caption = source.Caption,
            AltText = source.AltText,
            DisplayWidthPercent = source.DisplayWidthPercent,
        };
        // Records are bound to their attachment id by the AEAD data: decrypt each chunk, encrypt it under the new id.
        var records = new List<VaultRecord>(source.ChunkCount);
        for (uint i = 0; i < source.ChunkCount; i++)
        {
            if (!_records.TryGetValue(new RecordKey(RecordType.AttachmentChunk, source.Id, i), out var chunk))
                throw new VaultIntegrityException("Un bloc de la pièce jointe est absent.");
            var plain = Decrypt(chunk);
            try
            {
                records.Add(Encrypt(RecordType.AttachmentChunk, copy.Id, i, plain));
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plain);
            }
        }
        foreach (var r in records) _records[r.Key] = r;
        Catalog.Attachments.Add(copy);
        scope.Attachments.Add(copy.Id);
    }

    /// <summary>Removes everything a failed duplication added.</summary>
    private void Rollback(CopyScope scope)
    {
        Catalog.Notebooks.RemoveAll(n => scope.Notebooks.Contains(n.Id));
        Catalog.Notes.RemoveAll(n => scope.Notes.Contains(n.Id));
        Catalog.Attachments.RemoveAll(a => scope.Attachments.Contains(a.Id));
        foreach (var id in scope.Notes) _dirtyTexts.Remove(id);
        foreach (var key in _records.Keys.Where(k => k.Type == RecordType.AttachmentChunk && scope.Attachments.Contains(k.Id)).ToList())
            _records.Remove(key);
    }
}
