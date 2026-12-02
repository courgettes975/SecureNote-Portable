using SecureNote.Core.Portable;
using SecureNote.Export.Pdf;

namespace SecureNote.Tests;

/// <summary>macOS support: portable root around the .app bundle and PDF font lookup. Runs on any OS.</summary>
public class MacSupportTests
{
    [Fact]
    public void Root_is_the_folder_that_contains_the_app_bundle()
    {
        var usb = Path.Combine(Path.GetTempPath(), "usb-key");
        var inBundle = Path.Combine(usb, "SecureNote Portable.app", "Contents", "MacOS");

        Assert.Equal(Path.GetFullPath(usb), PortablePaths.ResolveRoot(inBundle));
        Assert.Equal(Path.GetFullPath(usb), PortablePaths.ResolveRoot(inBundle + Path.DirectorySeparatorChar));
        Assert.Equal(Path.Combine(Path.GetFullPath(usb), "Data"), new PortablePaths(PortablePaths.ResolveRoot(inBundle)).Data);
    }

    [Fact]
    public void Root_is_unchanged_outside_a_bundle()
    {
        var plain = Path.Combine(Path.GetTempPath(), "SecureNotePortable");
        var lookalike = Path.Combine(Path.GetTempPath(), "x", "Contents", "MacOS");

        Assert.Equal(Path.GetFullPath(plain), PortablePaths.ResolveRoot(plain));
        Assert.Equal(Path.GetFullPath(lookalike), PortablePaths.ResolveRoot(lookalike));
    }

    [Fact]
    public void Font_resolver_finds_styles_and_falls_back_to_a_close_family()
    {
        using var dir = new TempDir();
        foreach (var name in new[] { "Arial.ttf", "Arial Bold.ttf", "Courier New.ttf" })
            File.WriteAllBytes(dir.File(name), [0]);
        var resolver = new FileFontResolver([dir.Path]);

        Assert.EndsWith("Arial Bold.ttf", resolver.ResolveTypeface("Arial", true, false)!.FaceName);
        Assert.EndsWith("Courier New.ttf", resolver.ResolveTypeface("Consolas", false, false)!.FaceName);
        // Missing style of an existing family: no file, and Arial has no italic either -> null, never an exception.
        Assert.Null(resolver.ResolveTypeface("Arial", false, true));
        Assert.EndsWith("Arial.ttf", resolver.ResolveTypeface("Inconnue", false, false)!.FaceName);
    }
}
