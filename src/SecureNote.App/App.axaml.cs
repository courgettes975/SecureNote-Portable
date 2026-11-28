using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Microsoft.Extensions.DependencyInjection;
using SecureNote.App.Services;
using SecureNote.App.ViewModels;
using SecureNote.App.Views;
using SecureNote.Core.Diagnostics;
using SecureNote.Core.Portable;
using SecureNote.Core.Settings;
using SecureNote.Core.Text;
using SecureNote.Hardware;
using SecureNote.Hardware.SmartCard;
using SecureNote.Hardware.Windows;
using SecureNote.Vault;
using SecureNote.Vault.Storage;

namespace SecureNote.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var services = BuildServices();
            var settings = services.GetRequiredService<AppSettings>();
            RequestedThemeVariant = settings.Theme switch
            {
                ThemeChoice.Light => ThemeVariant.Light,
                ThemeChoice.Dark => ThemeVariant.Dark,
                _ => ThemeVariant.Default,
            };

            var window = new MainWindow();
            services.GetRequiredService<DialogService>().Owner = window;
            if (OperatingSystem.IsWindows() && services.GetService<WindowsWebAuthnProvider>() is { } webAuthn)
            {
                // The Windows security prompt (PIN / fingerprint / touch) is owned by our window.
                webAuthn.WindowHandleProvider = () => window.TryGetPlatformHandle()?.Handle ?? 0;
            }
            var shell = services.GetRequiredService<MainWindowViewModel>();
            if (OperatingSystem.IsWindows())
            {
                shell.SecurityKeyScanner = () => OperatingSystem.IsWindows()
                    ? UsbSecurityKeyScanner.Scan().Select(k => $"{k.Manufacturer} ({k.Id})").ToList()
                    : [];
            }
            window.DataContext = shell;
            desktop.MainWindow = window;
        }
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Composition root: every implementation can be swapped here (crypto, hardware providers…).</summary>
    private static ServiceProvider BuildServices()
    {
        EncodingCatalog.EnsureRegistered();
        var paths = new PortablePaths();
        paths.EnsureCreated();
        paths.CleanTemp(); // leftovers from an abnormal stop
        AtomicFileWriter.CleanupStaleTempFiles(paths.Vaults); // half-written files of an interrupted save
        if (OperatingSystem.IsWindows()) WindowsSessionNative.ExcludeHeapFromCrashReports();
        var settings = AppSettings.Load(paths.SettingsFile);

        var sc = new ServiceCollection();
        sc.AddSingleton(paths);
        sc.AddSingleton(settings);
        sc.AddSingleton(new SafeLog(paths.Logs, settings.LogLevel));
        sc.AddSingleton(new BackupManager(paths.Backups));
        sc.AddSingleton<UnlockThrottle>(_ => new UnlockThrottle());
        sc.AddSingleton<DialogService>();

        // Hardware providers: only those that exist on this OS. The simulated provider is test-only.
        var providers = new List<IHardwareKeyProvider>();
        if (OperatingSystem.IsWindows())
        {
            var webAuthn = new WindowsWebAuthnProvider();
            providers.Add(webAuthn);
            sc.AddSingleton(webAuthn);
            // Read-only PIV / YubiKey OTP detection (SELECT only): appears in the diagnostic, never as an unlock method.
            providers.Add(new SmartCardProbeProvider(new WinscardBus()));
        }
        sc.AddSingleton(VaultCryptoServices.CreateDefault(providers));

        sc.AddSingleton<MainWindowViewModel>();
        return sc.BuildServiceProvider();
    }
}
