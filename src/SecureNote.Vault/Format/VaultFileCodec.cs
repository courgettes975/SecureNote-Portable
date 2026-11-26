using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using SecureNote.Crypto;

namespace SecureNote.Vault.Format;

/// <summary>Parsed but not yet authenticated vault file.</summary>
public sealed class ParsedVaultFile
{
    internal ParsedVaultFile(ushort formatVersion, byte[] authenticatedPrefix, VaultHeader header, byte[] headerMac, List<VaultRecord> records, byte[] trailerMac)
    {
        FormatVersion = formatVersion;
        AuthenticatedPrefix = authenticatedPrefix;
        Header = header;
        HeaderMac = headerMac;
        Records = records;
        TrailerMac = trailerMac;
    }

    public ushort FormatVersion { get; }
    /// <summary>magic ‖ version ‖ flags ‖ headerLength ‖ header JSON — the bytes covered by headerMac.</summary>
    internal byte[] AuthenticatedPrefix { get; }
    public VaultHeader Header { get; }
    internal byte[] HeaderMac { get; }
    public IReadOnlyList<VaultRecord> Records { get; }
    internal byte[] TrailerMac { get; }
}

/// <summary>Binary layout of .snvault v1 (see docs/03-FORMAT-COFFRE.md).</summary>
public static class VaultFileCodec
{
    public const ushort CurrentVersion = 1;
    public static ReadOnlySpan<byte> Magic => "SNVAULT\0"u8;

    private const int MaxHeaderLength = 1024 * 1024;
    private const int MaxRecordLength = 64 * 1024 * 1024;
    private const int MaxRecords = 1_000_000;
    private static readonly byte[] s_trailerPrefix = Encoding.ASCII.GetBytes("SNV1-TRAILER");

    public static void Write(Stream output, VaultHeader header, IReadOnlyList<VaultRecord> records, ReadOnlySpan<byte> headerMacKey)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(records);

        var json = header.ToJsonBytes();
        if (json.Length > MaxHeaderLength) throw new VaultFormatException("En-tête trop volumineux.");

        var prefix = new byte[16 + json.Length];
        Magic.CopyTo(prefix);
        BinaryPrimitives.WriteUInt16LittleEndian(prefix.AsSpan(8), CurrentVersion);
        BinaryPrimitives.WriteUInt16LittleEndian(prefix.AsSpan(10), 0);
        BinaryPrimitives.WriteUInt32LittleEndian(prefix.AsSpan(12), (uint)json.Length);
        json.CopyTo(prefix, 16);

        var headerMac = KeyDerivation.HmacSha256(headerMacKey, prefix);
        output.Write(prefix);
        output.Write(headerMac);

        Span<byte> u32 = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(u32, (uint)records.Count);
        output.Write(u32);

        Span<byte> recHeader = stackalloc byte[1 + 16 + 4 + 4];
        foreach (var r in records)
        {
            recHeader[0] = (byte)r.Type;
            r.Id.TryWriteBytes(recHeader[1..]);
            BinaryPrimitives.WriteUInt32LittleEndian(recHeader[17..], r.Chunk);
            BinaryPrimitives.WriteUInt32LittleEndian(recHeader[21..], (uint)r.CiphertextAndTag.Length);
            output.Write(recHeader);
            output.Write(r.Nonce);
            output.Write(r.CiphertextAndTag);
        }

        output.Write(ComputeTrailerMac(headerMacKey, headerMac, records));
    }

    /// <summary>Parses structure only (no key needed). Throws <see cref="VaultFormatException"/> on truncation or bad magic.</summary>
    public static ParsedVaultFile Read(Stream input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var fixedPart = ReadExactly(input, 16);
        if (!fixedPart.AsSpan(0, 8).SequenceEqual(Magic)) throw new VaultFormatException("Ce fichier n'est pas un coffre SecureNote.");
        ushort version = BinaryPrimitives.ReadUInt16LittleEndian(fixedPart.AsSpan(8));
        Migrations.VaultMigrator.EnsureReadable(version);
        uint headerLength = BinaryPrimitives.ReadUInt32LittleEndian(fixedPart.AsSpan(12));
        if (headerLength == 0 || headerLength > MaxHeaderLength) throw new VaultFormatException("Longueur d'en-tête invalide.");

        var json = ReadExactly(input, (int)headerLength);
        var prefix = new byte[16 + json.Length];
        fixedPart.CopyTo(prefix, 0);
        json.CopyTo(prefix, 16);
        var header = VaultHeader.FromJsonBytes(json);
        var headerMac = ReadExactly(input, 32);

        uint count = BinaryPrimitives.ReadUInt32LittleEndian(ReadExactly(input, 4));
        if (count > MaxRecords) throw new VaultFormatException("Nombre d'enregistrements invalide.");

        var records = new List<VaultRecord>((int)Math.Min(count, 4096));
        for (uint i = 0; i < count; i++)
        {
            var rh = ReadExactly(input, 25);
            var type = (RecordType)rh[0];
            if (!Enum.IsDefined(type)) throw new VaultFormatException("Type d'enregistrement inconnu.");
            var id = new Guid(rh.AsSpan(1, 16));
            uint chunk = BinaryPrimitives.ReadUInt32LittleEndian(rh.AsSpan(17));
            uint len = BinaryPrimitives.ReadUInt32LittleEndian(rh.AsSpan(21));
            if (len < 16 || len > MaxRecordLength) throw new VaultFormatException("Taille d'enregistrement invalide.");
            var nonce = ReadExactly(input, 12);
            var ct = ReadExactly(input, (int)len);
            records.Add(new VaultRecord(type, id, chunk, nonce, ct));
        }
        var trailer = ReadExactly(input, 32);
        if (input.CanSeek && input.Position != input.Length) throw new VaultFormatException("Données inattendues après la fin du coffre.");
        return new ParsedVaultFile(version, prefix, header, headerMac, records, trailer);
    }

    /// <summary>
    /// Best-effort parser for repair: reads every record it can and stops at the first structural error instead of
    /// throwing. The header (key slots) must still be readable. Nothing is authenticated here.
    /// </summary>
    public static (ParsedVaultFile File, bool Damaged) ReadTolerant(string path)
    {
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.SequentialScan);
        var fixedPart = ReadExactly(input, 16);
        if (!fixedPart.AsSpan(0, 8).SequenceEqual(Magic)) throw new VaultFormatException("Ce fichier n'est pas un coffre SecureNote.");
        ushort version = BinaryPrimitives.ReadUInt16LittleEndian(fixedPart.AsSpan(8));
        Migrations.VaultMigrator.EnsureReadable(version);
        uint headerLength = BinaryPrimitives.ReadUInt32LittleEndian(fixedPart.AsSpan(12));
        if (headerLength == 0 || headerLength > MaxHeaderLength) throw new VaultFormatException("En-tête irrécupérable (longueur invalide).");
        var json = ReadExactly(input, (int)headerLength);
        var prefix = new byte[16 + json.Length];
        fixedPart.CopyTo(prefix, 0);
        json.CopyTo(prefix, 16);
        var header = VaultHeader.FromJsonBytes(json);

        var records = new List<VaultRecord>();
        byte[] headerMac = new byte[32], trailer = new byte[32];
        bool damaged = false;
        try
        {
            headerMac = ReadExactly(input, 32);
            uint count = BinaryPrimitives.ReadUInt32LittleEndian(ReadExactly(input, 4));
            if (count > MaxRecords) { damaged = true; count = MaxRecords; }
            for (uint i = 0; i < count; i++)
            {
                var rh = ReadExactly(input, 25);
                var type = (RecordType)rh[0];
                uint len = BinaryPrimitives.ReadUInt32LittleEndian(rh.AsSpan(21));
                if (!Enum.IsDefined(type) || len < 16 || len > MaxRecordLength) { damaged = true; break; }
                var nonce = ReadExactly(input, 12);
                var ct = ReadExactly(input, (int)len);
                records.Add(new VaultRecord(type, new Guid(rh.AsSpan(1, 16)), BinaryPrimitives.ReadUInt32LittleEndian(rh.AsSpan(17)), nonce, ct));
            }
            if (!damaged) trailer = ReadExactly(input, 32);
        }
        catch (VaultFormatException)
        {
            damaged = true; // truncated: keep what was read
        }
        // Duplicate keys can only come from corruption: keep the first occurrence.
        var unique = records.GroupBy(r => r.Key).Select(g => g.First()).ToList();
        if (unique.Count != records.Count) damaged = true;
        return (new ParsedVaultFile(version, prefix, header, headerMac, unique, trailer), damaged);
    }

    public static ParsedVaultFile ReadFile(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.SequentialScan);
        return Read(fs);
    }

    /// <summary>Verifies headerMac then trailerMac in constant time.</summary>
    public static void VerifyMacs(ParsedVaultFile file, ReadOnlySpan<byte> headerMacKey)
    {
        ArgumentNullException.ThrowIfNull(file);
        var expectedHeader = KeyDerivation.HmacSha256(headerMacKey, file.AuthenticatedPrefix);
        if (!CryptographicOperations.FixedTimeEquals(expectedHeader, file.HeaderMac))
            throw new VaultIntegrityException("L'en-tête du coffre a été modifié ou est corrompu.");
        var expectedTrailer = ComputeTrailerMac(headerMacKey, file.HeaderMac, file.Records);
        if (!CryptographicOperations.FixedTimeEquals(expectedTrailer, file.TrailerMac))
            throw new VaultIntegrityException("La liste des enregistrements du coffre a été modifiée ou est corrompue.");
    }

    private static byte[] ComputeTrailerMac(ReadOnlySpan<byte> key, ReadOnlySpan<byte> headerMac, IReadOnlyList<VaultRecord> records)
    {
        using var h = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, key);
        h.AppendData(s_trailerPrefix);
        h.AppendData(headerMac);
        Span<byte> buf = stackalloc byte[1 + 16 + 4];
        BinaryPrimitives.WriteUInt32LittleEndian(buf, (uint)records.Count);
        h.AppendData(buf[..4]);
        foreach (var r in records)
        {
            buf[0] = (byte)r.Type;
            r.Id.TryWriteBytes(buf[1..]);
            BinaryPrimitives.WriteUInt32LittleEndian(buf[17..], r.Chunk);
            h.AppendData(buf);
            h.AppendData(r.Nonce);
            h.AppendData(r.Tag);
        }
        return h.GetHashAndReset();
    }

    private static byte[] ReadExactly(Stream s, int count)
    {
        var buffer = new byte[count];
        try
        {
            s.ReadExactly(buffer);
        }
        catch (EndOfStreamException ex)
        {
            throw new VaultFormatException("Coffre tronqué (fichier incomplet).", ex);
        }
        return buffer;
    }
}
