using SecureNote.Crypto;
using SecureNote.Hardware;
using SecureNote.Hardware.Simulated;
using SecureNote.Vault;

namespace SecureNote.Tests;

/// <summary>Fast (weak) Argon2id parameters so the suite runs in seconds. Never used by the application.</summary>
internal static class TestSupport
{
    public static readonly Argon2idParameters FastParams = new(1024, 1, 1);

    public static VaultCryptoServices Services(SimulatedHardwareKeyProvider? sim = null) => new()
    {
        Kdf = new Argon2idKdf { AllowWeakParameters = true },
        Aead = new AesGcmCipher(),
        Hardware = new HardwareKeyRegistry(sim is null ? [] : [sim]),
        PasswordParameters = FastParams,
        RecoveryParameters = FastParams,
    };
}

/// <summary>Disposable temp folder per test.</summary>
internal sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sn-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        try { Directory.Delete(Path, recursive: true); }
        catch (IOException) { }
    }
}

/// <summary>Stream that fails after N bytes: simulates the USB key being pulled out during a write.</summary>
internal sealed class FailingStream(Stream inner, long failAfter) : Stream
{
    private long _written;
    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => _written;
    public override long Position { get => _written; set => throw new NotSupportedException(); }
    public override void Flush() => inner.Flush();
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        if (_written + buffer.Length > failAfter) throw new IOException("Périphérique retiré (simulation).");
        inner.Write(buffer);
        _written += buffer.Length;
    }
}
