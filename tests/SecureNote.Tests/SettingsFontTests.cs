using SecureNote.Core.Settings;

namespace SecureNote.Tests;

public class SettingsFontTests
{
    [Fact]
    public void The_default_editor_font_starts_with_a_font_that_has_real_bold_faces()
    {
        Assert.StartsWith("Consolas", AppSettings.DefaultFontFamily, StringComparison.Ordinal);
        Assert.Equal(AppSettings.DefaultFontFamily, new AppSettings().EditorFontFamily);
    }

    [Fact]
    public void A_saved_previous_default_is_migrated_but_a_chosen_font_is_kept()
    {
        using var dir = new TempDir();
        var file = dir.File("settings.json");

        File.WriteAllText(file, "{ \"EditorFontFamily\": \"Cascadia Mono, Consolas, Courier New\", \"AutoLockMinutes\": 7 }");
        var migrated = AppSettings.Load(file);
        Assert.Equal(AppSettings.DefaultFontFamily, migrated.EditorFontFamily);
        Assert.Equal(7, migrated.AutoLockMinutes);                    // everything else is left as saved

        File.WriteAllText(file, "{ \"EditorFontFamily\": \"Courier New\" }");
        Assert.Equal("Courier New", AppSettings.Load(file).EditorFontFamily);
    }
}
