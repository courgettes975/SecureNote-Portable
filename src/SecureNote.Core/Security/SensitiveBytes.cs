using System.Security.Cryptography;

namespace SecureNote.Core.Security;

/// <summary>
/// Owns a secret byte buffer (key, password bytes, hardware secret).
/// The array is allocated on the Pinned Object Heap so the GC never moves (and therefore never
/// silently copies) it, and it is zeroed on <see cref="Dispose"/>.
/// This reduces — but cannot eliminate — the exposure of secrets in process memory.
/// </summary>
public sealed class SensitiveBytes : IDisposable
{
    private byte[]? _buffer;

    public SensitiveBytes(int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        _buffer = GC.AllocateArray<byte>(length, pinned: true);
    }

    /// <summary>Copies <paramref name="source"/> into a new pinned buffer. The caller still owns (and should wipe) the source.</summary>
    public static SensitiveBytes CopyFrom(ReadOnlySpan<byte> source)
    {
        var s = new SensitiveBytes(source.Length);
        source.CopyTo(s._buffer);
        return s;
    }

    /// <summary>Takes ownership of <paramref name="array"/>: copies it into pinned memory and wipes the original.</summary>
    public static SensitiveBytes TakeOwnership(byte[] array)
    {
        var s = CopyFrom(array);
        CryptographicOperations.ZeroMemory(array);
        return s;
    }

    public static SensitiveBytes Random(int length)
    {
        var s = new SensitiveBytes(length);
        RandomNumberGenerator.Fill(s._buffer);
        return s;
    }

    public int Length => Buffer.Length;

    public ReadOnlySpan<byte> Span => Buffer;

    public Span<byte> WritableSpan => Buffer;

    /// <summary>Raw array for APIs that only accept byte[] (e.g. Argon2 libraries). Never keep the reference.</summary>
    public byte[] DangerousGetArray() => Buffer;

    public bool IsDisposed => _buffer is null;

    private byte[] Buffer => _buffer ?? throw new ObjectDisposedException(nameof(SensitiveBytes));

    public void Dispose()
    {
        var b = Interlocked.Exchange(ref _buffer, null);
        if (b is not null)
        {
            CryptographicOperations.ZeroMemory(b);
        }
    }
}
