using System.Text;
using SecureNote.Core.Model;
using SecureNote.Core.Portable;
using SecureNote.Core.Text;

namespace SecureNote.Vault.Transfer;

public sealed class TxtExportOptions
{
    /// <summary>Null = keep each note's own encoding.</summary>
    public string? EncodingId { get; init; }
    /// <summary>Null = keep each note's own BOM setting (ignored for non-Unicode encodings).</summary>
    public bool? WithBom { get; init; }
    /// <summary>Null = keep the text's line endings untouched.</summary>
    public LineEnding? LineEnding { get; init; }
    /// <summary>Recreate Folder/Notebook/Sub-notebook directories.</summary>
    public bool CreateFolderStructure { get; init; } = true;
    public bool WriteIndex { get; init; }
    /// <summary>Also write each note's attachments (decrypted) into a "<note>_pièces-jointes" sub-folder.</summary>
    public bool ExportAttachments { get; init; }
    /// <summary>Explicit user consent to replace unrepresentable characters by '?'.</summary>
    public bool AllowLoss { get; init; }
}

public sealed record TxtExportResult(int FileCount, string? IndexPath, IReadOnlyList<string> WrittenFiles, int AttachmentCount = 0);

public sealed record SearchHit(NoteMeta Note, SearchMatch Match);

/// <summary>TXT import / export and multi-note search. Exported files are NOT protected by the vault.</summary>
public static class TxtTransfer
{
    public const long MaxImportBytes = 64L * 1024 * 1024;

    /// <summary>Imports a text file as a new note: encoding auto-detected, BOM and line-ending style remembered.</summary>
    public static NoteMeta ImportFile(VaultSession session, Guid notebookId, string path)
    {
        ArgumentNullException.ThrowIfNull(session);
        var info = new FileInfo(path);
        if (info.Length > MaxImportBytes) throw new IOException("Fichier trop volumineux pour une note texte (64 Mo maximum).");
        var bytes = File.ReadAllBytes(path);
        var decoded = TextCodec.DecodeAuto(bytes);
        var note = session.Catalog.AddNote(notebookId, Path.GetFileNameWithoutExtension(path));
        note.EncodingId = decoded.EncodingId;
        note.HasBom = decoded.HasBom;
        note.LineEnding = decoded.LineEnding;
        session.SetNoteText(note.Id, decoded.Text);
        return note;
    }

    /// <summary>Active notes under a folder, a notebook (with sub-notebooks), one note, or the whole vault (id = null).</summary>
    public static IReadOnlyList<NoteMeta> SelectNotes(VaultCatalog catalog, CatalogItemKind? kind, Guid? id)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        IEnumerable<Guid> notebooks = kind switch
        {
            null => catalog.Notebooks.Select(n => n.Id),
            CatalogItemKind.Folder => catalog.Notebooks.Where(n => n.FolderId == id).Select(n => n.Id),
            CatalogItemKind.Notebook => catalog.DescendantNotebookIds(id!.Value),
            _ => [],
        };
        if (kind == CatalogItemKind.Note)
            return catalog.Notes.Where(n => n.Id == id && n.TrashedUtc is null).ToList();
        var set = notebooks.ToHashSet();
        return catalog.Notes.Where(n => set.Contains(n.NotebookId) && n.TrashedUtc is null).ToList();
    }

    private static string EffectiveEncoding(NoteMeta note, TxtExportOptions o) => o.EncodingId ?? note.EncodingId;

    private static string PrepareText(VaultSession session, NoteMeta note, TxtExportOptions o)
    {
        var text = session.GetNoteText(note.Id);
        return o.LineEnding is { } le ? LineEndings.Convert(text, le) : text;
    }

    /// <summary>Pre-flight: titles of notes that contain characters the target encoding cannot represent.</summary>
    public static IReadOnlyList<(NoteMeta Note, IReadOnlyList<LostCharacter> Lost)> FindLossyNotes(VaultSession session, IEnumerable<NoteMeta> notes, TxtExportOptions options)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(notes);
        ArgumentNullException.ThrowIfNull(options);
        var result = new List<(NoteMeta, IReadOnlyList<LostCharacter>)>();
        foreach (var note in notes)
        {
            var lost = TextCodec.FindUnrepresentable(session.GetNoteText(note.Id), EffectiveEncoding(note, options), max: 50);
            if (lost.Count > 0) result.Add((note, lost));
        }
        return result;
    }

    /// <summary>
    /// Writes one .txt per note into <paramref name="targetDirectory"/>. Throws <see cref="EncoderFallbackException"/>
    /// when a character would be lost and <see cref="TxtExportOptions.AllowLoss"/> is false (nothing partial is hidden:
    /// call <see cref="FindLossyNotes"/> first to ask the user).
    /// </summary>
    public static TxtExportResult Export(VaultSession session, IReadOnlyList<NoteMeta> notes, string targetDirectory, TxtExportOptions options)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(notes);
        ArgumentNullException.ThrowIfNull(options);
        var catalog = session.Catalog;
        Directory.CreateDirectory(targetDirectory);
        var usedPerDirectory = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var written = new List<string>();
        int attachmentCount = 0;
        var index = new StringBuilder();

        foreach (var note in notes)
        {
            var relativeDir = options.CreateFolderStructure ? RelativeDirectory(catalog, note) : "";
            var dir = Path.Combine(targetDirectory, relativeDir);
            Directory.CreateDirectory(dir);
            if (!usedPerDirectory.TryGetValue(dir, out var used))
            {
                used = new HashSet<string>(Directory.EnumerateFileSystemEntries(dir).Select(p => Path.GetFileName(p).ToUpperInvariant()));
                usedPerDirectory[dir] = used;
            }
            var fileName = FileNames.MakeUnique(FileNames.Sanitize(note.Title), ".txt", used);

            var encodingId = EffectiveEncoding(note, options);
            bool bom = (options.WithBom ?? note.HasBom) && EncodingCatalog.Get(encodingId).IsUnicode;
            var bytes = TextCodec.Encode(PrepareText(session, note, options), encodingId, bom, options.AllowLoss);

            var full = Path.Combine(dir, fileName);
            File.WriteAllBytes(full, bytes);
            written.Add(full);

            if (options.ExportAttachments)
            {
                var attachments = catalog.AttachmentsOf(note.Id).ToList();
                if (attachments.Count > 0)
                {
                    var subName = FileNames.MakeUnique(Path.GetFileNameWithoutExtension(fileName) + "_pièces-jointes", "", used);
                    var subDir = Path.Combine(dir, subName);
                    Directory.CreateDirectory(subDir);
                    var usedInSub = new HashSet<string>();
                    foreach (var a in attachments)
                    {
                        var ext = Path.GetExtension(a.FileName);
                        var name = FileNames.MakeUnique(FileNames.Sanitize(Path.GetFileNameWithoutExtension(a.FileName)), FileNames.Sanitize(ext).TrimStart('_') is { Length: > 0 } e && ext.Length > 0 ? ext : "", usedInSub);
                        using var fs = new FileStream(Path.Combine(subDir, name), FileMode.CreateNew, FileAccess.Write);
                        session.ReadAttachment(a.Id, fs);
                        attachmentCount++;
                    }
                }
            }
            index.Append(Path.Combine(relativeDir, fileName)).Append('\t').Append(note.Title).Append('\t')
                 .Append(EncodingCatalog.Get(encodingId).DisplayName).Append(bom ? " BOM" : "").Append("\r\n");
        }

        string? indexPath = null;
        if (options.WriteIndex)
        {
            var used = new HashSet<string>(Directory.EnumerateFileSystemEntries(targetDirectory).Select(p => Path.GetFileName(p).ToUpperInvariant()));
            indexPath = Path.Combine(targetDirectory, FileNames.MakeUnique("index", ".txt", used));
            File.WriteAllText(indexPath, "Fichier\tTitre\tEncodage\r\n" + index, new UTF8Encoding(true));
        }
        return new TxtExportResult(written.Count, indexPath, written, attachmentCount);
    }

    private static string RelativeDirectory(VaultCatalog catalog, NoteMeta note)
    {
        var parts = new List<string>();
        var nb = catalog.Notebooks.FirstOrDefault(n => n.Id == note.NotebookId);
        Guid? folderId = nb?.FolderId;
        while (nb is not null)
        {
            parts.Insert(0, FileNames.Sanitize(nb.Name));
            nb = nb.ParentNotebookId is { } pid ? catalog.Notebooks.FirstOrDefault(n => n.Id == pid) : null;
        }
        if (catalog.Folders.FirstOrDefault(f => f.Id == folderId) is { } folder) parts.Insert(0, FileNames.Sanitize(folder.Name));
        return Path.Combine(parts.ToArray());
    }

    /// <summary>Searches note bodies (decrypted in memory only) — "in notebook" or "in the whole vault".</summary>
    public static IReadOnlyList<SearchHit> Search(VaultSession session, IEnumerable<NoteMeta> notes, SearchOptions options, int maxHits = 500)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(notes);
        TextSearch.BuildRegex(options); // validate once, before decrypting anything
        var hits = new List<SearchHit>();
        foreach (var note in notes)
        {
            foreach (var m in TextSearch.FindAll(session.GetNoteText(note.Id), options, maxHits - hits.Count))
                hits.Add(new SearchHit(note, m));
            if (hits.Count >= maxHits) break;
        }
        return hits;
    }
}
