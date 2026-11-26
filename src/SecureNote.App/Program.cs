using System.Runtime.InteropServices;
using Avalonia;
using SecureNote.Core.Portable;

namespace SecureNote.App;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        PreloadNativeLibraries();
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont();

    /// <summary>
    /// The published package keeps its native libraries in Data\lib so that the portable folder contains only the
    /// executable and one folder. They are loaded here by full path, before anything needs them: Windows then
    /// reuses the already-loaded modules when Skia, HarfBuzz or ANGLE are requested by name.
    /// Nothing is extracted to the host's %TEMP%. In a development build the folder does not exist and the
    /// libraries are found next to the executable as usual.
    /// </summary>
    private static void PreloadNativeLibraries()
    {
        var lib = new PortablePaths().NativeLibraries;
        if (!Directory.Exists(lib)) return;
        foreach (var dll in Directory.EnumerateFiles(lib, "*.dll"))
        {
            NativeLibrary.TryLoad(dll, out _);
        }
    }
}
