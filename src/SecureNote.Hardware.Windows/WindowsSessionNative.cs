using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace SecureNote.Hardware.Windows;

public enum WindowsSessionEvent
{
    None,
    /// <summary>Workstation locked, session disconnected, user switched or logging off.</summary>
    SessionLocked,
    /// <summary>The computer is going to sleep / hibernate.</summary>
    Suspending,
    /// <summary>A device was plugged in or removed (USB drive, security key…).</summary>
    DevicesChanged,
}

/// <summary>
/// Windows notifications used for automatic locking, and process-level hardening. None of this needs
/// administrator rights or writes to the registry.
/// </summary>
[SupportedOSPlatform("windows")]
public static partial class WindowsSessionNative
{
    private const uint WmWtsSessionChange = 0x02B1, WmPowerBroadcast = 0x0218, WmDeviceChange = 0x0219;
    private const int WtsConsoleDisconnect = 0x2, WtsRemoteDisconnect = 0x4, WtsSessionLogoff = 0x6, WtsSessionLock = 0x7;
    private const int PbtApmSuspend = 0x4;
    private const int DbtDevNodesChanged = 0x0007, DbtDeviceArrival = 0x8000, DbtDeviceRemoveComplete = 0x8004;
    private const uint WdaNone = 0x0, WdaExcludeFromCapture = 0x11;
    private const uint WerFaultReportingFlagNoHeap = 0x1;

    [LibraryImport("wtsapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WTSRegisterSessionNotification(nint hWnd, uint flags);

    [LibraryImport("wtsapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WTSUnRegisterSessionNotification(nint hWnd);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowDisplayAffinity(nint hWnd, uint affinity);

    [LibraryImport("kernel32.dll")]
    private static partial int WerSetFlags(uint flags);

    /// <summary>Asks Windows to send session lock / unlock messages to this window.</summary>
    public static bool RegisterSessionNotifications(nint hwnd)
    {
        try { return WTSRegisterSessionNotification(hwnd, 0); }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return false; }
    }

    public static void UnregisterSessionNotifications(nint hwnd)
    {
        try { WTSUnRegisterSessionNotification(hwnd); }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { }
    }

    /// <summary>Maps a window message to the event the application cares about.</summary>
    public static WindowsSessionEvent Classify(uint message, nint wParam)
    {
        int w = (int)wParam;
        return message switch
        {
            WmWtsSessionChange when w is WtsSessionLock or WtsConsoleDisconnect or WtsRemoteDisconnect or WtsSessionLogoff => WindowsSessionEvent.SessionLocked,
            WmPowerBroadcast when w == PbtApmSuspend => WindowsSessionEvent.Suspending,
            WmDeviceChange when w is DbtDevNodesChanged or DbtDeviceArrival or DbtDeviceRemoveComplete => WindowsSessionEvent.DevicesChanged,
            _ => WindowsSessionEvent.None,
        };
    }

    /// <summary>
    /// Hides the window from screenshots, screen recording and remote-desktop capture (Windows 10 2004+).
    /// A camera pointed at the screen, or an administrator, can still see it.
    /// </summary>
    public static bool SetCaptureExclusion(nint hwnd, bool exclude)
    {
        try { return SetWindowDisplayAffinity(hwnd, exclude ? WdaExcludeFromCapture : WdaNone); }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return false; }
    }

    /// <summary>
    /// Tells Windows Error Reporting not to include this process's heap (where decrypted notes live) in crash
    /// reports. Process-wide flag, nothing is written to the registry. Does not stop a debugger or an
    /// administrator from dumping the process.
    /// </summary>
    public static bool ExcludeHeapFromCrashReports()
    {
        try { return WerSetFlags(WerFaultReportingFlagNoHeap) >= 0; }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return false; }
    }
}
