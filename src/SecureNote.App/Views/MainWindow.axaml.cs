using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.Threading;
using SecureNote.App.ViewModels;
using SecureNote.Core.Settings;
using SecureNote.Hardware.Windows;

namespace SecureNote.App.Views;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer _idleTimer = new() { Interval = TimeSpan.FromSeconds(15) };
    /// <summary>Plugging one device produces a burst of notifications: react once, shortly after the last one.</summary>
    private readonly DispatcherTimer _deviceDebounce = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private nint _hwnd;

    public MainWindow()
    {
        InitializeComponent();

        // Any keyboard or pointer activity resets the inactivity timer (tunnel: seen even when handled by children).
        AddHandler(KeyDownEvent, (_, _) => Vm?.NotifyActivity(), RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, (_, _) => Vm?.NotifyActivity(), RoutingStrategies.Tunnel);
        AddHandler(PointerWheelChangedEvent, (_, _) => Vm?.NotifyActivity(), RoutingStrategies.Tunnel);

        _idleTimer.Tick += (_, _) =>
        {
            Vm?.CheckAutoLock();
            Vm?.CheckAutoSave();
        };
        _idleTimer.Start();

        _deviceDebounce.Tick += (_, _) =>
        {
            _deviceDebounce.Stop();
            Vm?.OnDevicesChanged();
        };

        Opened += (_, _) => AttachToWindows();
        Closing += (_, _) =>
        {
            _idleTimer.Stop();
            _deviceDebounce.Stop();
            if (OperatingSystem.IsWindows() && _hwnd != 0) WindowsSessionNative.UnregisterSessionNotifications(_hwnd);
            Vm?.OnClosing();
        };
    }

    private MainWindowViewModel? Vm => DataContext as MainWindowViewModel;

    /// <summary>Windows lock / sleep / device notifications arrive as window messages.</summary>
    private void AttachToWindows()
    {
        if (Vm is { } vm) vm.SettingsApplied += ApplySettings;
        if (OperatingSystem.IsWindows())
        {
            _hwnd = TryGetPlatformHandle()?.Handle ?? 0;
            if (_hwnd != 0)
            {
                WindowsSessionNative.RegisterSessionNotifications(_hwnd);
                Win32Properties.AddWndProcHookCallback(this, WndProc);
            }
        }
        ApplySettings();
    }

    private nint WndProc(nint hWnd, uint msg, nint wParam, nint lParam, ref bool handled)
    {
        if (!OperatingSystem.IsWindows()) return 0;
        switch (WindowsSessionNative.Classify(msg, wParam))
        {
            case WindowsSessionEvent.SessionLocked:
                Vm?.OnSessionLocked();
                break;
            case WindowsSessionEvent.Suspending:
                Vm?.OnSuspending();
                break;
            case WindowsSessionEvent.DevicesChanged:
                _deviceDebounce.Stop();
                _deviceDebounce.Start();
                break;
        }
        return 0; // never mark as handled: Avalonia must still process these messages
    }

    private void ApplySettings()
    {
        if (Vm is not { } vm) return;
        if (Application.Current is { } app)
        {
            app.RequestedThemeVariant = vm.Settings.Theme switch
            {
                ThemeChoice.Light => ThemeVariant.Light,
                ThemeChoice.Dark => ThemeVariant.Dark,
                _ => ThemeVariant.Default,
            };
        }
        if (OperatingSystem.IsWindows() && _hwnd != 0)
        {
            WindowsSessionNative.SetCaptureExclusion(_hwnd, vm.Settings.ExcludeFromScreenCapture);
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WindowStateProperty && change.GetNewValue<WindowState>() == WindowState.Minimized)
        {
            Vm?.OnMinimized();
        }
    }
}
