using System.Text.Json;
using System.Text.Json.Serialization;
using SecureNote.Core.Diagnostics;

namespace SecureNote.Core.Settings;

public enum ThemeChoice { System = 0, Light = 1, Dark = 2 }

/// <summary>Application settings stored in Config/settings.json (never in the registry). Contains no secret.</summary>
public sealed class AppSettings
{
    /// <summary>Recent vaults, stored relative to the portable root when on the same medium.</summary>
    public List<string> RecentVaults { get; set; } = [];
    public ThemeChoice Theme { get; set; } = ThemeChoice.System;
    public int AutoLockMinutes { get; set; } = 10;
    public bool LockOnMinimize { get; set; }
    public bool ClearClipboardOnLock { get; set; } = true;
    public int MaxBackups { get; set; } = 10;
    /// <summary>Automatic verified save of pending changes; 0 = disabled.</summary>
    public int AutoSaveMinutes { get; set; } = 3;
    public bool LockOnWindowsLock { get; set; } = true;
    public bool LockOnSuspend { get; set; } = true;
    /// <summary>Lock when a USB security key is unplugged (only acts if a key was plugged in while unlocked).</summary>
    public bool LockOnKeyRemoval { get; set; }
    /// <summary>Ask Windows to hide the window from screenshots and screen recording.</summary>
    public bool ExcludeFromScreenCapture { get; set; }
    public SafeLogLevel LogLevel { get; set; } = SafeLogLevel.Warning;
    /// <summary>Consolas first: it has real bold and italic faces, which rich-note formatting needs.</summary>
    public const string DefaultFontFamily = "Consolas, Cascadia Mono, Courier New";
    private const string PreviousDefaultFontFamily = "Cascadia Mono, Consolas, Courier New";

    public string EditorFontFamily { get; set; } = DefaultFontFamily;
    public double EditorFontSize { get; set; } = 14;
    public bool WordWrap { get; set; } = true;
    public bool ShowInvisibles { get; set; }
    /// <summary>Rich notes: hide the Markdown symbols (except on the caret line) instead of only dimming them.</summary>
    public bool RichDisplay { get; set; } = true;
    public bool ConvertTabsToSpaces { get; set; }
    public int TabWidth { get; set; } = 4;

    private static readonly JsonSerializerOptions s_json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static AppSettings Load(string file)
    {
        try
        {
            if (File.Exists(file))
            {
                var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(file), s_json) ?? new AppSettings();
                // The former default font has no usable bold face (variable font): formatting would not show.
                if (string.Equals(loaded.EditorFontFamily, PreviousDefaultFontFamily, StringComparison.Ordinal))
                    loaded.EditorFontFamily = DefaultFontFamily;
                return loaded;
            }
        }
        catch (JsonException) { }
        catch (IOException) { }
        return new AppSettings();
    }

    public void Save(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var tmp = file + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, s_json));
        File.Move(tmp, file, overwrite: true);
    }

    public void TouchRecent(string storedPath)
    {
        RecentVaults.RemoveAll(p => string.Equals(p, storedPath, StringComparison.OrdinalIgnoreCase));
        RecentVaults.Insert(0, storedPath);
        if (RecentVaults.Count > 10) RecentVaults.RemoveRange(10, RecentVaults.Count - 10);
    }
}
