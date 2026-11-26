using System.Security.Cryptography;
using System.Text.Json;
using SecureNote.Core.Model;
using SecureNote.Core.Security;
using SecureNote.Crypto;
using SecureNote.Vault.Format;
using SecureNote.Vault.KeySlots;

namespace SecureNote.Vault;

public sealed record RepairReport(
    int NotesRecovered, int NotesLost, int AttachmentsRecovered, int AttachmentsLost,
    bool CatalogRebuilt, bool FileDamaged, IReadOnlyList<string> Details)
{
    public bool NothingLost => NotesLost == 0 && AttachmentsLost == 0 && !CatalogRebuilt;
}

/// <summary>Master key rotation and repair of a damaged vault.</summary>
public sealed partial class VaultSession
{
    /// <summary>
    /// Replaces the master key: every record is re-encrypted with keys derived from a new random master key.
    /// ALL existing unlock methods are discarded (their owners' secrets would be needed to re-wrap the new key) and
    /// replaced by a new password and, optionally, a new recovery code. Hardware keys must be enrolled again.
    /// Use after a suspected compromise of the old key material. Older backups remain openable with the old methods.
    /// Nothing is changed if any record fails to decrypt.
    /// </summary>
    public string? RotateMasterKey(string newPassword, bool withRecoveryCode)
    {
        EnsureUnlocked();
        if (string.IsNullOrEmpty(newPassword)) throw new ArgumentException("Mot de passe vide.", nameof(newPassword));

        var newMaster = SensitiveBytes.Random(32);
        var vaultId = Header.VaultId.ToByteArray();
        var newHeaderKey = KeyDerivation.Hkdf(newMaster.Span, vaultId, KeyDerivation.InfoHeaderMac);
        var newContentKey = KeyDerivation.Hkdf(newMaster.Span, vaultId, KeyDerivation.InfoContent);
        var rotated = new Dictionary<RecordKey, VaultRecord>(_records.Count);
        try
        {
            foreach (var record in _records.Values)
            {
                if (record.Type == RecordType.Catalog) continue; // rewritten by Save
                var plain = Decrypt(record);                     // throws VaultIntegrityException: abort, nothing changed
                try
                {
                    var aad = VaultRecord.BuildAad(Header.VaultId, record.Type, record.Id, record.Chunk);
                    var ct = _svc.Aead.Seal(newContentKey.Span, plain, aad, out var nonce);
                    rotated[record.Key] = new VaultRecord(record.Type, record.Id, record.Chunk, nonce, ct);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(plain);
                }
            }
        }
        catch
        {
            newMaster.Dispose();
            newHeaderKey.Dispose();
            newContentKey.Dispose();
            throw;
        }

        _masterKey!.Dispose();
        _headerKey!.Dispose();
        _contentKey!.Dispose();
        _masterKey = newMaster;
        _headerKey = newHeaderKey;
        _contentKey = newContentKey;
        _records = rotated;
        Header.KeySlots.Clear();
        AddPasswordSlot(newPassword, "Mot de passe principal");
        string? code = withRecoveryCode ? AddRecoveryCodeSlot("Code de récupération") : null;
        IsDirty = true;
        Save();
        return code;
    }

    /// <summary>
    /// Builds a NEW vault at <paramref name="destinationPath"/> from everything that can still be decrypted in a
    /// damaged vault. The damaged file is only read, never modified. Requires a working unlock method
    /// (the key slots in the header must be intact enough to unwrap the master key).
    /// </summary>
    public static async Task<RepairReport> RepairToCopyAsync(string sourcePath, string destinationPath, UnlockRequest request,
        VaultCryptoServices svc, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(svc);
        if (File.Exists(destinationPath)) throw new IOException("Le fichier de destination existe déjà.");
        if (string.Equals(Path.GetFullPath(sourcePath), Path.GetFullPath(destinationPath), StringComparison.OrdinalIgnoreCase))
            throw new IOException("La réparation écrit toujours dans un nouveau fichier.");

        var (file, damaged) = VaultFileCodec.ReadTolerant(sourcePath);
        var details = new List<string>();
        if (damaged) details.Add("Structure du fichier endommagée ou tronquée : lecture arrêtée au premier enregistrement illisible.");

        var mk = await UnwrapAnyAsync(file.Header, request, svc, new KeySlotCrypto(svc.Kdf, svc.Aead), cancellationToken).ConfigureAwait(false);
        var session = new VaultSession(destinationPath, file.Header, svc, mk);
        try
        {
            // Keep only the records whose authentication tag is valid.
            var good = new Dictionary<RecordKey, VaultRecord>();
            foreach (var record in file.Records)
            {
                try
                {
                    CryptographicOperations.ZeroMemory(session.Decrypt(record));
                    good[record.Key] = record;
                }
                catch (VaultIntegrityException)
                {
                    // counted below, per note / attachment
                }
            }
            session._records = good;

            VaultCatalog? catalog = null;
            if (good.TryGetValue(new RecordKey(RecordType.Catalog, Guid.Empty, 0), out var catalogRecord))
            {
                var json = session.Decrypt(catalogRecord);
                try
                {
                    catalog = JsonSerializer.Deserialize<VaultCatalog>(json, s_json);
                }
                catch (JsonException)
                {
                    catalog = null;
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(json);
                }
            }

            int notesOk = 0, notesLost = 0, attOk = 0, attLost = 0;
            bool rebuilt = catalog is null;
            if (catalog is not null)
            {
                session._catalog = catalog;
                foreach (var note in catalog.Notes)
                {
                    bool expected = file.Records.Any(r => r.Type == RecordType.NoteContent && r.Id == note.Id);
                    if (good.ContainsKey(new RecordKey(RecordType.NoteContent, note.Id, 0)) || (!expected && !damaged))
                    {
                        notesOk++;
                    }
                    else
                    {
                        notesLost++;
                        details.Add($"Note « {note.Title} » : contenu perdu (titre conservé).");
                        session._dirtyTexts[note.Id] = "[Contenu perdu lors de la réparation du coffre]";
                        note.Title = "[contenu perdu] " + note.Title;
                    }
                }
                // Versions whose record is damaged are simply dropped (the current content is what matters).
                catalog.Versions.RemoveAll(v => !good.ContainsKey(new RecordKey(RecordType.NoteVersion, v.Id, 0)));
                foreach (var a in catalog.Attachments.ToList())
                {
                    if (session.AttachmentIsIntact(a))
                    {
                        attOk++;
                    }
                    else
                    {
                        attLost++;
                        details.Add($"Pièce jointe « {a.FileName} » : perdue.");
                        catalog.Attachments.Remove(a);
                    }
                }
            }
            else
            {
                // The catalogue (tree, titles) is gone: rescue the bodies into a recovery notebook.
                details.Add("Catalogue illisible : arborescence et titres perdus, contenus regroupés dans le dossier « Récupération ».");
                catalog = new VaultCatalog();
                session._catalog = catalog;
                var notebook = catalog.AddNotebook(catalog.AddFolder("Récupération").Id, "Notes récupérées");
                int n = 0;
                foreach (var record in good.Values.Where(r => r.Type == RecordType.NoteContent).OrderBy(r => r.Id))
                {
                    n++;
                    catalog.Notes.Add(new NoteMeta { Id = record.Id, NotebookId = notebook.Id, Title = $"Note récupérée {n}", SortOrder = n });
                    notesOk++;
                }

                NoteMeta? holder = null;
                int k = 0;
                foreach (var group in good.Values.Where(r => r.Type == RecordType.AttachmentChunk).GroupBy(r => r.Id))
                {
                    var chunks = group.OrderBy(r => r.Chunk).ToList();
                    if (chunks.Select((c, i) => c.Chunk == i).Any(ok => !ok))
                    {
                        attLost++;
                        details.Add("Une pièce jointe incomplète a été abandonnée.");
                        foreach (var c in chunks) good.Remove(c.Key);
                        continue;
                    }
                    holder ??= catalog.AddNote(notebook.Id, "Pièces jointes récupérées");
                    session._dirtyTexts.TryAdd(holder.Id, "Pièces jointes retrouvées sans leur nom d'origine.");
                    holder.Kind = NoteKind.Rich;
                    k++;
                    var meta = new AttachmentMeta { Id = group.Key, NoteId = holder.Id, FileName = $"pièce-jointe-{k}.bin", ChunkCount = chunks.Count };
                    using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    byte[]? head = null;
                    foreach (var c in chunks)
                    {
                        var plain = session.Decrypt(c);
                        head ??= plain.AsSpan(0, Math.Min(plain.Length, Core.Files.FileTypeDetector.HeaderBytesNeeded)).ToArray();
                        sha.AppendData(plain);
                        meta.Size += plain.Length;
                        CryptographicOperations.ZeroMemory(plain);
                    }
                    meta.Sha256 = Convert.ToHexString(sha.GetHashAndReset());
                    var type = Core.Files.FileTypeDetector.Detect(head ?? [], meta.FileName);
                    meta.TypeDescription = type.Description;
                    meta.IsImage = type.IsImage;
                    meta.ImageFormat = type.ImageFormat;
                    catalog.Attachments.Add(meta);
                    attOk++;
                }
            }

            session.IsDirty = true;
            session.Save();
            return new RepairReport(notesOk, notesLost, attOk, attLost, rebuilt, damaged, details);
        }
        finally
        {
            session.Dispose();
        }
    }

    private bool AttachmentIsIntact(AttachmentMeta meta)
    {
        try
        {
            ReadAttachment(meta.Id, Stream.Null);
            return true;
        }
        catch (VaultIntegrityException)
        {
            return false;
        }
    }
}
