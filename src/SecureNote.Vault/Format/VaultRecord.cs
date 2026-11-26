using System.Buffers.Binary;
using System.Text;

namespace SecureNote.Vault.Format;

public enum RecordType : byte
{
    Catalog = 1,
    NoteContent = 2,
    AttachmentChunk = 3,
    NoteVersion = 4,
}

public readonly record struct RecordKey(RecordType Type, Guid Id, uint Chunk);

/// <summary>One encrypted record exactly as stored on disk. Can be copied verbatim to a new file version.</summary>
public sealed class VaultRecord
{
    public VaultRecord(RecordType type, Guid id, uint chunk, byte[] nonce, byte[] ciphertextAndTag)
    {
        Type = type;
        Id = id;
        Chunk = chunk;
        Nonce = nonce;
        CiphertextAndTag = ciphertextAndTag;
    }

    public RecordType Type { get; }
    public Guid Id { get; }
    public uint Chunk { get; }
    public byte[] Nonce { get; }
    public byte[] CiphertextAndTag { get; }

    public RecordKey Key => new(Type, Id, Chunk);

    public ReadOnlySpan<byte> Tag => CiphertextAndTag.AsSpan(CiphertextAndTag.Length - 16);

    private static readonly byte[] s_recPrefix = Encoding.ASCII.GetBytes("SNV1-REC");

    /// <summary>AAD binding the record to its vault, type, id and chunk index.</summary>
    public static byte[] BuildAad(Guid vaultId, RecordType type, Guid id, uint chunk)
    {
        var aad = new byte[s_recPrefix.Length + 16 + 1 + 16 + 4];
        var span = aad.AsSpan();
        s_recPrefix.CopyTo(span);
        int o = s_recPrefix.Length;
        vaultId.TryWriteBytes(span[o..]); o += 16;
        span[o++] = (byte)type;
        id.TryWriteBytes(span[o..]); o += 16;
        BinaryPrimitives.WriteUInt32LittleEndian(span[o..], chunk);
        return aad;
    }
}
