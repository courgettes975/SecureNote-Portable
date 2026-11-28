using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using SecureNote.Hardware.SmartCard;

namespace SecureNote.Hardware.Windows;

/// <summary>
/// PC/SC through winscard.dll (present on every Windows, no administrator rights needed). Connections are shared
/// and short-lived, and only the commands the caller sends are transmitted.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed unsafe partial class WinscardBus : ISmartCardBus
{
    private const uint ScopeUser = 0, ShareShared = 2, ProtocolT0 = 1, ProtocolT1 = 2, LeaveCard = 0;
    private const int ErrNoReaders = unchecked((int)0x8010002E), ErrNoService = unchecked((int)0x8010001D),
        ErrServiceStopped = unchecked((int)0x8010001E), ErrNoSmartcard = unchecked((int)0x8010000C),
        ErrRemovedCard = unchecked((int)0x80100069), ErrUnresponsive = unchecked((int)0x80100066),
        ErrSharing = unchecked((int)0x8010000B);

    [LibraryImport("winscard.dll")]
    private static partial int SCardEstablishContext(uint scope, nint reserved1, nint reserved2, out nint context);

    [LibraryImport("winscard.dll")]
    private static partial int SCardReleaseContext(nint context);

    [LibraryImport("winscard.dll", EntryPoint = "SCardListReadersW")]
    private static partial int SCardListReaders(nint context, nint groups, char* readers, ref uint length);

    [LibraryImport("winscard.dll", EntryPoint = "SCardConnectW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SCardConnect(nint context, string reader, uint shareMode, uint preferredProtocols, out nint card, out uint activeProtocol);

    [LibraryImport("winscard.dll")]
    private static partial int SCardDisconnect(nint card, uint disposition);

    [LibraryImport("winscard.dll")]
    private static partial int SCardTransmit(nint card, IoRequest* sendPci, byte* sendBuffer, uint sendLength, nint recvPci, byte* recvBuffer, ref uint recvLength);

    [StructLayout(LayoutKind.Sequential)]
    private struct IoRequest
    {
        public uint Protocol;
        public uint PciLength;
    }

    public bool IsAvailable => OperatingSystem.IsWindows() && ProbeLibrary();

    private static bool ProbeLibrary()
    {
        try
        {
            return NativeLibrary.TryLoad("winscard.dll", out var h) && Free(h);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    private static bool Free(nint handle)
    {
        NativeLibrary.Free(handle);
        return true;
    }

    public IReadOnlyList<string> ListReaders()
    {
        int rc = SCardEstablishContext(ScopeUser, 0, 0, out var ctx);
        if (rc == ErrNoService || rc == ErrServiceStopped)
            throw new HardwareKeyException("Le service « Carte à puce » de Windows n'est pas démarré.");
        if (rc != 0) throw new HardwareKeyException($"Contexte PC/SC indisponible (0x{rc:X8}).");
        try
        {
            uint length = 0;
            rc = SCardListReaders(ctx, 0, null, ref length);
            if (rc == ErrNoReaders) return [];
            if (rc != 0) throw new HardwareKeyException($"Liste des lecteurs PC/SC indisponible (0x{rc:X8}).");
            var buffer = new char[length];
            fixed (char* p = buffer)
            {
                rc = SCardListReaders(ctx, 0, p, ref length);
            }
            if (rc == ErrNoReaders) return [];
            if (rc != 0) throw new HardwareKeyException($"Liste des lecteurs PC/SC indisponible (0x{rc:X8}).");
            return new string(buffer, 0, (int)length).Split('\0', StringSplitOptions.RemoveEmptyEntries);
        }
        finally
        {
            SCardReleaseContext(ctx);
        }
    }

    public ISmartCardSession? Connect(string reader)
    {
        int rc = SCardEstablishContext(ScopeUser, 0, 0, out var ctx);
        if (rc != 0) throw new HardwareKeyException($"Contexte PC/SC indisponible (0x{rc:X8}).");
        rc = SCardConnect(ctx, reader, ShareShared, ProtocolT0 | ProtocolT1, out var card, out var protocol);
        if (rc == ErrNoSmartcard || rc == ErrRemovedCard)
        {
            SCardReleaseContext(ctx);
            return null;
        }
        if (rc != 0)
        {
            SCardReleaseContext(ctx);
            throw rc is ErrSharing or ErrUnresponsive
                ? new HardwareKeyException("Lecteur occupé par une autre application ou carte muette.")
                : new HardwareKeyException($"Connexion au lecteur impossible (0x{rc:X8}).");
        }
        return new Session(ctx, card, protocol);
    }

    private sealed class Session(nint context, nint card, uint protocol) : ISmartCardSession
    {
        private bool _disposed;

        public byte[] Transmit(byte[] commandApdu)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var pci = new IoRequest { Protocol = protocol, PciLength = 8 };
            var response = new byte[258];
            uint length = (uint)response.Length;
            int rc;
            fixed (byte* send = commandApdu)
            fixed (byte* recv = response)
            {
                rc = SCardTransmit(card, &pci, send, (uint)commandApdu.Length, 0, recv, ref length);
            }
            if (rc != 0) throw new HardwareKeyException($"Échange avec la carte impossible (0x{rc:X8}).");
            return response.AsSpan(0, (int)length).ToArray();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            SCardDisconnect(card, LeaveCard);
            SCardReleaseContext(context);
        }
    }
}
