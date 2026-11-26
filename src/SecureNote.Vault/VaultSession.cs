using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using SecureNote.Core.Model;
using SecureNote.Core.Security;
using SecureNote.Crypto;
using SecureNote.Hardware;
using SecureNote.Vault.Format;
using SecureNote.Vault.KeySlots;
using SecureNote.Vault.Storage;

namespace SecureNote.Vault;

/// <summary>Replaceable crypto/hardware services and cost parameters (injected).</summary>
public sealed class VaultCryptoServices
{
    public required IPasswordKdf Kdf { get; init; }
    public required IAeadCipher Aead { get; init; }
    public required HardwareKeyRegistry Hardware { get; init; }
    public Argon2idParameters PasswordParameters { get; init; } = Argon2idParameters.Default;
    public Argon2idParameters RecoveryParameters { get; init; } = Argon2idParameters.Recovery;
    /// <summary>Relying-party id used for FIDO2 credentials (local only, no server).</summary>
    public string RpId { get; init; } = "securenote.local";

    public static VaultCryptoServices CreateDefault(IEnumerable<IHardwareKeyProvider> providers) => new()
    {
        Kdf = new Argon2idKdf(),
        Aead = new AesGcmCipher(),
        Hardware = new HardwareKeyRegistry(providers),
    };
}

/// <summary>What the user supplies to unlock. A null field means "not provided".</summary>
public sealed class UnlockRequest
{
    public string? Password { get; init; }
    public string? RecoveryCode { get; init; }
    /// <summary>Restrict the attempt to one slot (e.g. a specific hardware key).</summary>
    public Guid? SlotId { get; init; }
    /// <summary>When neither password nor code is given, try hardware slots.</summary>
    public bool UseHardware { get; init; }
}

public sealed record VaultCreation(VaultSession Session, string? RecoveryCode);

/// <summary>
/// An unlocked vault. Holds the master key and derived keys in pinned buffers until <see cref="Lock"/>.
/// Note bodies are decrypted on demand and kept only while the session is open.
/// </summary>
public sealed partial class VaultSession : IDisposable
{
    private static readonly JsonSerializerOptions s_json = new()
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly VaultCryptoServices _svc;
    private readonly KeySlotCrypto _slots;
    private SensitiveBytes? _masterKey;
    private SensitiveBytes? _headerKey;
    private SensitiveBytes? _contentKey;
    private Dictionary<RecordKey, VaultRecord> _records = [];
    private readonly Dictionary<Guid, string> _dirtyTexts = [];
    private VaultCatalog? _catalog;

    private VaultSession(string path, VaultHeader header, VaultCryptoServices svc, SensitiveBytes masterKey)
    {
        FilePath = Path.GetFullPath(path);
        Header = header;
        _svc = svc;
        _slots = new KeySlotCrypto(svc.Kdf, svc.Aead);
        SetMasterKey(masterKey);
    }

    public string FilePath { get; private set; }
    public VaultHeader Header { get; }
    public bool IsLocked => _masterKey is null;
    public bool IsDirty { get; private set; }

    /// <summary>Test hook / USB robustness: the writer used by <see cref="Save"/>.</summary>
    internal AtomicFileWriter Writer { get; set; } = new();

    public VaultCatalog Catalog => _catalog ?? throw new InvalidOperationException("Coffre verrouillé.");

    public IReadOnlyList<KeySlot> KeySlots => Header.KeySlots;

    /// <summary>True when at least two independent ways to open the vault exist (loss of one factor is survivable).</summary>
    public bool HasRecoveryPath => Header.KeySlots.Count >= 2;

    // ───────────────────────────── create / open ─────────────────────────────

    /// <summary>Creates a new vault protected by a password and, optionally (recommended), a recovery code.</summary>
    public static VaultCreation Create(string path, string password, VaultCryptoServices svc, bool withRecoveryCode, VaultCatalog? initialCatalog = null)
    {
        ArgumentNullException.ThrowIfNull(svc);
        if (File.Exists(path)) throw new IOException("Un fichier porte déjà ce nom.");
        var header = new VaultHeader { VaultId = Guid.NewGuid(), CreatedUtc = DateTimeOffset.UtcNow, Aead = svc.Aead.AlgorithmId };
        var session = new VaultSession(path, header, svc, SensitiveBytes.Random(32))
        {
            _catalog = initialCatalog ?? new VaultCatalog(),
        };
        try
        {
            session.AddPasswordSlot(password, "Mot de passe principal");
            string? code = withRecoveryCode ? session.AddRecoveryCodeSlot("Code de récupération") : null;
            session.IsDirty = true;
            session.Save();
            return new VaultCreation(session, code);
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    public static async Task<VaultSession> OpenAsync(string path, UnlockRequest request, VaultCryptoServices svc, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(svc);
        var file = VaultFileCodec.ReadFile(path);
        var header = file.Header;
        if (!string.Equals(header.Aead, svc.Aead.AlgorithmId, StringComparison.Ordinal))
            throw new VaultFormatException($"Algorithme de chiffrement non pris en charge : {header.Aead}");

        var mk = await UnwrapAnyAsync(header, request, svc, new KeySlotCrypto(svc.Kdf, svc.Aead), cancellationToken).ConfigureAwait(false);
        var session = new VaultSession(path, header, svc, mk);
        try
        {
            VaultFileCodec.VerifyMacs(file, session._headerKey!.Span);
            session._records = file.Records.ToDictionary(r => r.Key);
            var catalogRecord = session._records.GetValueOrDefault(new RecordKey(RecordType.Catalog, Guid.Empty, 0))
                ?? throw new VaultIntegrityException("Catalogue du coffre absent.");
            var json = session.Decrypt(catalogRecord);
            try
            {
                session._catalog = JsonSerializer.Deserialize<VaultCatalog>(json, s_json) ?? throw new VaultFormatException("Catalogue vide.");
            }
            finally
            {
                CryptographicOperations.ZeroMemory(json);
            }
            return session;
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    private static async Task<SensitiveBytes> UnwrapAnyAsync(VaultHeader header, UnlockRequest request, VaultCryptoServices svc, KeySlotCrypto slots, CancellationToken ct)
    {
        if (request.SlotId is null && request.Password is null && request.RecoveryCode is null && request.UseHardware)
            return await UnwrapWithAnyHardwareKeyAsync(header, svc, slots, ct).ConfigureAwait(false);

        IEnumerable<KeySlot> candidates = header.KeySlots;
        if (request.SlotId is { } sid) candidates = candidates.Where(s => s.Id == sid);
        else if (request.RecoveryCode is not null) candidates = candidates.Where(s => s.Type == KeySlotTypes.Recovery);
        else if (request.Password is not null)
            candidates = candidates.Where(s => s.Type == KeySlotTypes.Password || (request.UseHardware && s.Type == KeySlotTypes.PasswordAndFido2));
        else if (request.UseHardware) candidates = candidates.Where(s => s.Type == KeySlotTypes.Fido2HmacSecret);
        else throw new VaultUnlockException("Aucun facteur de déverrouillage fourni.");

        Exception? last = null;
        foreach (var slot in candidates.ToList())
        {
            ct.ThrowIfCancellationRequested();
            SensitiveBytes? text = null, hw = null;
            try
            {
                if (slot.Type == KeySlotTypes.Recovery)
                {
                    text = RecoveryCode.TryNormalize(request.RecoveryCode);
                    if (text is null) throw new VaultUnlockException("Format du code de récupération invalide.");
                }
                else if (KeySlotTypes.NeedsPassword(slot.Type))
                {
                    if (request.Password is null) continue;
                    text = KeySlotCrypto.PasswordBytes(request.Password);
                }
                if (KeySlotTypes.NeedsHardware(slot.Type))
                {
                    var info = slot.Hardware ?? throw new VaultFormatException("Données matérielles manquantes.");
                    var provider = svc.Hardware.Get(info.Provider);
                    hw = await provider.GetHmacSecretAsync(new HmacSecretRequest(info.RpId, info.CredentialId, info.Salt), ct).ConfigureAwait(false);
                }
                return slots.Unwrap(header.VaultId, slot, text, hw);
            }
            catch (Exception ex) when (ex is VaultUnlockException or (HardwareKeyException and not HardwareKeyCancelledException))
            {
                last = ex;
            }
            finally
            {
                text?.Dispose();
                hw?.Dispose();
            }
        }
        throw last as VaultUnlockException ?? new VaultUnlockException("Déverrouillage impossible : identifiants incorrects ou clé matérielle absente.", last ?? new InvalidOperationException());
    }

    /// <summary>
    /// Hardware-only unlock: all enrolled keys of a provider are offered in ONE prompt; whichever key is plugged in
    /// (main or backup) answers for its own credential. A cancelled prompt propagates as
    /// <see cref="HardwareKeyCancelledException"/> so that it is not counted as a failed attempt.
    /// </summary>
    private static async Task<SensitiveBytes> UnwrapWithAnyHardwareKeyAsync(VaultHeader header, VaultCryptoServices svc, KeySlotCrypto slots, CancellationToken ct)
    {
        var hardwareSlots = header.KeySlots.Where(s => s.Type == KeySlotTypes.Fido2HmacSecret && s.Hardware is not null).ToList();
        if (hardwareSlots.Count == 0) throw new VaultUnlockException("Aucune clé matérielle n'est enregistrée pour ce coffre.");
        Exception? last = null;
        foreach (var group in hardwareSlots.GroupBy(s => s.Hardware!.Provider, StringComparer.Ordinal))
        {
            ct.ThrowIfCancellationRequested();
            var list = group.ToList();
            try
            {
                var provider = svc.Hardware.Get(group.Key);
                var requests = list.Select(s => new HmacSecretRequest(s.Hardware!.RpId, s.Hardware.CredentialId, s.Hardware.Salt)).ToList();
                var (index, secret) = await provider.GetHmacSecretAnyAsync(requests, ct).ConfigureAwait(false);
                using (secret)
                {
                    return slots.Unwrap(header.VaultId, list[index], null, secret);
                }
            }
            catch (Exception ex) when (ex is VaultUnlockException or (HardwareKeyException and not HardwareKeyCancelledException))
            {
                last = ex;
            }
        }
        throw new VaultUnlockException("Déverrouillage impossible : clé matérielle absente ou non reconnue pour ce coffre.", last ?? new InvalidOperationException());
    }

    // ───────────────────────────── notes ─────────────────────────────

    public string GetNoteText(Guid noteId)
    {
        EnsureUnlocked();
        if (_dirtyTexts.TryGetValue(noteId, out var t)) return t;
        if (!_records.TryGetValue(new RecordKey(RecordType.NoteContent, noteId, 0), out var rec)) return "";
        var json = Decrypt(rec);
        try
        {
            return JsonSerializer.Deserialize<NoteBody>(json, s_json)?.Text ?? "";
        }
        finally
        {
            CryptographicOperations.ZeroMemory(json);
        }
    }

    public void SetNoteText(Guid noteId, string text)
    {
        EnsureUnlocked();
        var note = Catalog.FindNote(noteId);
        _dirtyTexts[noteId] = text ?? "";
        note.ModifiedUtc = DateTimeOffset.UtcNow;
        IsDirty = true;
    }

    /// <summary>Text of an earlier version of a note (see <see cref="VaultCatalog.VersionsOf"/>).</summary>
    public string GetNoteVersionText(Guid versionId)
    {
        EnsureUnlocked();
        if (!_records.TryGetValue(new RecordKey(RecordType.NoteVersion, versionId, 0), out var rec))
            throw new VaultIntegrityException("Version introuvable dans le coffre.");
        var json = Decrypt(rec);
        try
        {
            return JsonSerializer.Deserialize<NoteBody>(json, s_json)?.Text ?? "";
        }
        finally
        {
            CryptographicOperations.ZeroMemory(json);
        }
    }

    /// <summary>Call after any change made directly to <see cref="Catalog"/> (rename, move, trash…).</summary>
    public void MarkCatalogChanged() => IsDirty = true;

    /// <summary>Permanently deletes a trashed note; its encrypted record disappears at the next save (compaction).</summary>
    public void PurgeNote(Guid noteId)
    {
        EnsureUnlocked();
        if (Catalog.PurgeNote(noteId))
        {
            _dirtyTexts.Remove(noteId);
            IsDirty = true;
        }
    }

    // ───────────────────────────── attachments ─────────────────────────────

    public const int AttachmentChunkSize = 1024 * 1024;

    /// <summary>
    /// Encrypts <paramref name="content"/> into the vault as an attachment of a note, in 1 MiB chunks read
    /// straight from the stream (the file is never held whole in clear text by this method).
    /// </summary>
    public AttachmentMeta AddAttachment(Guid noteId, string fileName, Stream content)
    {
        ArgumentNullException.ThrowIfNull(content);
        EnsureUnlocked();
        Catalog.FindNote(noteId);
        var meta = new AttachmentMeta { NoteId = noteId, FileName = VaultCatalog.RequireName(Path.GetFileName(fileName)) };
        var added = new List<VaultRecord>();
        var buffer = new byte[AttachmentChunkSize];
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        try
        {
            byte[]? head = null;
            uint chunk = 0;
            int read;
            while ((read = content.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false)) > 0)
            {
                var span = buffer.AsSpan(0, read);
                head ??= span[..Math.Min(read, Core.Files.FileTypeDetector.HeaderBytesNeeded)].ToArray();
                sha.AppendData(span);
                added.Add(Encrypt(RecordType.AttachmentChunk, meta.Id, chunk++, span));
                meta.Size += read;
            }
            meta.ChunkCount = (int)chunk;
            meta.Sha256 = Convert.ToHexString(sha.GetHashAndReset());
            var type = Core.Files.FileTypeDetector.Detect(head ?? [], meta.FileName);
            meta.TypeDescription = type.Description;
            meta.IsImage = type.IsImage;
            meta.ImageFormat = type.ImageFormat;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(buffer);
        }
        foreach (var r in added) _records[r.Key] = r;
        Catalog.Attachments.Add(meta);
        IsDirty = true;
        return meta;
    }

    /// <summary>Decrypts an attachment chunk by chunk into <paramref name="destination"/> and verifies its SHA-256.</summary>
    public void ReadAttachment(Guid attachmentId, Stream destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        EnsureUnlocked();
        var meta = Catalog.FindAttachment(attachmentId);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (uint i = 0; i < meta.ChunkCount; i++)
        {
            if (!_records.TryGetValue(new RecordKey(RecordType.AttachmentChunk, attachmentId, i), out var rec))
                throw new VaultIntegrityException("Un bloc de la pièce jointe est absent.");
            var plain = Decrypt(rec);
            try
            {
                sha.AppendData(plain);
                destination.Write(plain);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plain);
            }
        }
        if (!string.Equals(Convert.ToHexString(sha.GetHashAndReset()), meta.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new VaultIntegrityException("L'empreinte SHA-256 de la pièce jointe ne correspond pas.");
    }

    /// <summary>First bytes of an attachment (type detection): decrypts only its first chunk.</summary>
    public byte[] ReadAttachmentHeader(Guid attachmentId, int maxBytes)
    {
        EnsureUnlocked();
        var meta = Catalog.FindAttachment(attachmentId);
        if (meta.ChunkCount == 0) return [];
        if (!_records.TryGetValue(new RecordKey(RecordType.AttachmentChunk, attachmentId, 0), out var rec))
            throw new VaultIntegrityException("Un bloc de la pièce jointe est absent.");
        var plain = Decrypt(rec);
        try
        {
            return plain.AsSpan(0, Math.Min(maxBytes, plain.Length)).ToArray();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    /// <summary>Whole attachment in memory (images, PDF export). Prefer <see cref="ReadAttachment(Guid, Stream)"/> for large files.</summary>
    public byte[] ReadAttachment(Guid attachmentId)
    {
        using var ms = new MemoryStream();
        ReadAttachment(attachmentId, ms);
        return ms.ToArray();
    }

    /// <summary>Removes an attachment; its encrypted chunks disappear from the file at the next save.</summary>
    public void RemoveAttachment(Guid attachmentId)
    {
        EnsureUnlocked();
        if (Catalog.Attachments.RemoveAll(a => a.Id == attachmentId) == 0) return;
        foreach (var key in _records.Keys.Where(k => k.Type == RecordType.AttachmentChunk && k.Id == attachmentId).ToList())
            _records.Remove(key);
        IsDirty = true;
    }

    // ───────────────────────────── save ─────────────────────────────

    /// <summary>Writes a new version of the vault transactionally (temp → flush → verify → replace, previous kept as .bak).</summary>
    public void Save()
    {
        EnsureUnlocked();
        Header.Generation++;
        var newRecords = new List<VaultRecord>();
        var versionsBefore = Catalog.Versions.ToList();
        try
        {
            foreach (var note in Catalog.Notes)
            {
                var key = new RecordKey(RecordType.NoteContent, note.Id, 0);
                if (_dirtyTexts.TryGetValue(note.Id, out var text))
                {
                    var body = JsonSerializer.SerializeToUtf8Bytes(new NoteBody { Text = text }, s_json);
                    if (Catalog.Settings.KeepNoteVersions && _records.TryGetValue(key, out var previous))
                    {
                        // Versioning: the content being replaced is kept as its own encrypted record.
                        try
                        {
                            var oldBody = Decrypt(previous);
                            if (!oldBody.AsSpan().SequenceEqual(body))
                            {
                                var version = new NoteVersionMeta { NoteId = note.Id, Bytes = oldBody.Length };
                                newRecords.Add(Encrypt(RecordType.NoteVersion, version.Id, 0, oldBody));
                                Catalog.Versions.Add(version);
                            }
                            CryptographicOperations.ZeroMemory(oldBody);
                        }
                        catch (VaultIntegrityException)
                        {
                            // The previous content is unreadable: nothing to keep.
                        }
                    }
                    newRecords.Add(Encrypt(RecordType.NoteContent, note.Id, 0, body));
                    CryptographicOperations.ZeroMemory(body);
                }
                else if (_records.TryGetValue(key, out var existing))
                {
                    newRecords.Add(existing); // unchanged: copied encrypted, no re-encryption
                }
            }
            // Attachments: drop those whose note was purged, then copy the remaining encrypted chunks verbatim.
            var noteIds = Catalog.Notes.Select(n => n.Id).ToHashSet();
            Catalog.Attachments.RemoveAll(a => !noteIds.Contains(a.NoteId));
            var attachmentIds = Catalog.Attachments.Select(a => a.Id).ToHashSet();
            newRecords.AddRange(_records.Values
                .Where(r => r.Type == RecordType.AttachmentChunk && attachmentIds.Contains(r.Id))
                .OrderBy(r => r.Id).ThenBy(r => r.Chunk));
            // Versions: drop those of purged notes and the oldest beyond the per-note limit.
            Catalog.Versions.RemoveAll(v => !noteIds.Contains(v.NoteId));
            int keep = Math.Max(1, Catalog.Settings.MaxVersionsPerNote);
            foreach (var group in Catalog.Versions.GroupBy(v => v.NoteId).ToList())
            {
                foreach (var old in group.OrderByDescending(v => v.SavedUtc).Skip(keep)) Catalog.Versions.Remove(old);
            }
            var versionIds = Catalog.Versions.Select(v => v.Id).ToHashSet();
            newRecords.RemoveAll(r => r.Type == RecordType.NoteVersion && !versionIds.Contains(r.Id));
            newRecords.AddRange(_records.Values.Where(r => r.Type == RecordType.NoteVersion && versionIds.Contains(r.Id)));

            var catalogJson = JsonSerializer.SerializeToUtf8Bytes(Catalog, s_json);
            newRecords.Insert(0, Encrypt(RecordType.Catalog, Guid.Empty, 0, catalogJson));
            CryptographicOperations.ZeroMemory(catalogJson);

            var headerKey = _headerKey!.Span.ToArray();
            try
            {
                Writer.Write(FilePath,
                    s => VaultFileCodec.Write(s, Header, newRecords, headerKey),
                    tmp => VerifyWrittenFile(tmp, headerKey));
            }
            finally
            {
                CryptographicOperations.ZeroMemory(headerKey);
            }
        }
        catch
        {
            Header.Generation--;
            Catalog.Versions.Clear();
            Catalog.Versions.AddRange(versionsBefore);
            throw;
        }

        _records = newRecords.ToDictionary(r => r.Key);
        _dirtyTexts.Clear();
        IsDirty = false;
    }

    private void VerifyWrittenFile(string tmpPath, byte[] headerKey)
    {
        var parsed = VaultFileCodec.ReadFile(tmpPath);
        VaultFileCodec.VerifyMacs(parsed, headerKey);
        foreach (var r in parsed.Records)
        {
            var plain = Decrypt(r);
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    /// <summary>
    /// Full integrity check: decrypts every record (notes and attachment chunks are otherwise only authenticated
    /// when they are read) and re-computes each attachment's SHA-256. Returns a human-readable list of problems;
    /// empty = the whole vault is intact.
    /// </summary>
    public IReadOnlyList<string> VerifyIntegrity()
    {
        EnsureUnlocked();
        var problems = new List<string>();
        foreach (var note in Catalog.Notes)
        {
            if (_dirtyTexts.ContainsKey(note.Id)) continue;
            if (!_records.TryGetValue(new RecordKey(RecordType.NoteContent, note.Id, 0), out var rec)) continue;
            try
            {
                CryptographicOperations.ZeroMemory(Decrypt(rec));
            }
            catch (VaultIntegrityException)
            {
                problems.Add($"Note « {note.Title} » : contenu corrompu.");
            }
        }
        foreach (var a in Catalog.Attachments)
        {
            try
            {
                ReadAttachment(a.Id, Stream.Null);
            }
            catch (VaultIntegrityException)
            {
                problems.Add($"Pièce jointe « {a.FileName} » : contenu corrompu ou incomplet.");
            }
        }
        return problems;
    }

    // ───────────────────────────── key slots ─────────────────────────────

    public KeySlot AddPasswordSlot(string password, string label)
    {
        EnsureUnlocked();
        if (string.IsNullOrEmpty(password)) throw new ArgumentException("Mot de passe vide.", nameof(password));
        using var pwd = KeySlotCrypto.PasswordBytes(password);
        var slot = _slots.CreateSlot(Header.VaultId, _masterKey!, KeySlotTypes.Password, label, pwd, _svc.PasswordParameters, null, null);
        Header.KeySlots.Add(slot);
        IsDirty = true;
        return slot;
    }

    /// <summary>Adds a recovery-code slot and returns the code — shown ONCE to the user, never stored by the app.</summary>
    public string AddRecoveryCodeSlot(string label)
    {
        EnsureUnlocked();
        var code = RecoveryCode.Generate();
        using var normalized = RecoveryCode.TryNormalize(code)!;
        var slot = _slots.CreateSlot(Header.VaultId, _masterKey!, KeySlotTypes.Recovery, label, normalized, _svc.RecoveryParameters, null, null);
        Header.KeySlots.Add(slot);
        IsDirty = true;
        return code;
    }

    /// <summary>
    /// Enrolls a hardware key (hmac-secret) as an unlock method. With <paramref name="combinedPassword"/>, creates a
    /// "password AND key" slot instead. The provider proves the capability during enrollment.
    /// </summary>
    public async Task<KeySlot> AddHardwareSlotAsync(IHardwareKeyProvider provider, string label, string? combinedPassword = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(provider);
        EnsureUnlocked();
        if (!provider.SupportsHmacSecretOperations)
            throw new HardwareKeyIncompatibleException($"{provider.DisplayName} : l'enveloppement de clé par hmac-secret n'est pas disponible.");
        var enrollment = await provider.EnrollHmacSecretAsync(_svc.RpId, label, cancellationToken).ConfigureAwait(false);
        using var secret = enrollment.Secret;
        var info = new HardwareSlotInfo { Provider = enrollment.ProviderId, RpId = enrollment.RpId, CredentialId = enrollment.CredentialId, Salt = enrollment.Salt, Description = enrollment.Description };
        KeySlot slot;
        if (combinedPassword is not null)
        {
            using var pwd = KeySlotCrypto.PasswordBytes(combinedPassword);
            slot = _slots.CreateSlot(Header.VaultId, _masterKey!, KeySlotTypes.PasswordAndFido2, label, pwd, _svc.PasswordParameters, info, secret);
        }
        else
        {
            slot = _slots.CreateSlot(Header.VaultId, _masterKey!, KeySlotTypes.Fido2HmacSecret, label, null, null, info, secret);
        }
        Header.KeySlots.Add(slot);
        IsDirty = true;
        return slot;
    }

    /// <summary>
    /// Checks that <paramref name="request"/> really opens this vault (same master key) without changing anything.
    /// Used by the recovery-test wizard and before removing an old method.
    /// </summary>
    public async Task<bool> TestUnlockAsync(UnlockRequest request, CancellationToken cancellationToken = default)
    {
        EnsureUnlocked();
        try
        {
            using var mk = await UnwrapAnyAsync(Header, request, _svc, _slots, cancellationToken).ConfigureAwait(false);
            return CryptographicOperations.FixedTimeEquals(mk.Span, _masterKey!.Span);
        }
        catch (VaultUnlockException)
        {
            return false;
        }
    }

    /// <summary>Changes a password slot: the new slot is created and verified BEFORE the old one is removed. Data is not re-encrypted.</summary>
    public async Task ChangePasswordAsync(Guid slotId, string newPassword, CancellationToken cancellationToken = default)
    {
        var old = Header.KeySlots.FirstOrDefault(s => s.Id == slotId && s.Type == KeySlotTypes.Password)
                  ?? throw new InvalidOperationException("Emplacement mot de passe introuvable.");
        var created = AddPasswordSlot(newPassword, old.Label);
        if (!await TestUnlockAsync(new UnlockRequest { Password = newPassword, SlotId = created.Id }, cancellationToken).ConfigureAwait(false))
        {
            Header.KeySlots.Remove(created);
            throw new CryptographicException("Vérification du nouveau mot de passe impossible ; l'ancien est conservé.");
        }
        int index = Header.KeySlots.IndexOf(old);
        Header.KeySlots.Remove(created);
        Header.KeySlots[index] = created;
        IsDirty = true;
    }

    /// <summary>Removes an unlock method. Refuses to remove the last one.</summary>
    public void RemoveSlot(Guid slotId)
    {
        EnsureUnlocked();
        if (Header.KeySlots.Count <= 1) throw new InvalidOperationException("Impossible de supprimer la dernière méthode de déverrouillage.");
        if (Header.KeySlots.RemoveAll(s => s.Id == slotId) == 0) throw new InvalidOperationException("Emplacement introuvable.");
        IsDirty = true;
    }

    // ───────────────────────────── lock ─────────────────────────────

    /// <summary>Wipes keys and drops decrypted data. Unsaved changes are lost: the caller must save first.</summary>
    public void Lock()
    {
        _masterKey?.Dispose();
        _headerKey?.Dispose();
        _contentKey?.Dispose();
        _masterKey = _headerKey = _contentKey = null;
        _dirtyTexts.Clear();
        _records.Clear();
        _catalog = null;
    }

    public void Dispose() => Lock();

    // ───────────────────────────── internals ─────────────────────────────

    private void SetMasterKey(SensitiveBytes mk)
    {
        _masterKey = mk;
        _headerKey = KeyDerivation.Hkdf(mk.Span, Header.VaultId.ToByteArray(), KeyDerivation.InfoHeaderMac);
        _contentKey = KeyDerivation.Hkdf(mk.Span, Header.VaultId.ToByteArray(), KeyDerivation.InfoContent);
    }

    private VaultRecord Encrypt(RecordType type, Guid id, uint chunk, ReadOnlySpan<byte> plaintext)
    {
        var aad = VaultRecord.BuildAad(Header.VaultId, type, id, chunk);
        var ct = _svc.Aead.Seal(_contentKey!.Span, plaintext, aad, out var nonce);
        return new VaultRecord(type, id, chunk, nonce, ct);
    }

    private byte[] Decrypt(VaultRecord r)
    {
        try
        {
            return _svc.Aead.Open(_contentKey!.Span, r.Nonce, r.CiphertextAndTag, VaultRecord.BuildAad(Header.VaultId, r.Type, r.Id, r.Chunk));
        }
        catch (CryptographicException ex)
        {
            throw new VaultIntegrityException("Un enregistrement du coffre est corrompu ou a été modifié.", ex);
        }
    }

    private void EnsureUnlocked()
    {
        if (IsLocked) throw new InvalidOperationException("Coffre verrouillé.");
    }

    private sealed class NoteBody
    {
        public string Text { get; set; } = "";
    }
}
