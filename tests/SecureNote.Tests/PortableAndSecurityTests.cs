using SecureNote.Core.Diagnostics;
using SecureNote.Core.Portable;
using SecureNote.Core.Security;
using SecureNote.Core.Settings;
using SecureNote.Vault;

namespace SecureNote.Tests;

public class PortableAndSecurityTests
{
    [Fact]
    public void Paths_on_the_portable_medium_are_stored_relative()
    {
        using var dir = new TempDir();
        var p = new PortablePaths(dir.Path);
        p.EnsureCreated();
        var vault = Path.Combine(p.Vaults, "MonCoffre.snvault");
        var stored = p.ToStoredPath(vault);
        Assert.False(Path.IsPathFullyQualified(stored));
        Assert.Equal(Path.Combine("Data", "Vaults", "MonCoffre.snvault"), stored);
    }

    [Fact]
    public void Portable_folder_holds_only_the_executable_and_one_data_folder()
    {
        using var dir = new TempDir();
        var p = new PortablePaths(dir.Path);
        p.EnsureCreated();
        Assert.Equal(["Data"], Directory.GetFileSystemEntries(dir.Path).Select(Path.GetFileName));
        Assert.Equal(new[] { "Backups", "Config", "Logs", "Temp", "Vaults" }, Directory.GetDirectories(p.Data).Select(Path.GetFileName).Order());
        Assert.StartsWith(p.Data, p.NativeLibraries, StringComparison.Ordinal);
    }

    [Fact]
    public void Layout_of_earlier_versions_is_moved_into_data_without_overwriting()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(Path.Combine(dir.Path, "Vaults"));
        File.WriteAllText(Path.Combine(dir.Path, "Vaults", "ancien.snvault"), "x");
        Directory.CreateDirectory(Path.Combine(dir.Path, "Config"));
        File.WriteAllText(Path.Combine(dir.Path, "Config", "settings.json"), "{}");
        // Backups already exists in the new place: the old folder must be left alone, not merged blindly.
        Directory.CreateDirectory(Path.Combine(dir.Path, "Data", "Backups"));
        Directory.CreateDirectory(Path.Combine(dir.Path, "Backups"));
        File.WriteAllText(Path.Combine(dir.Path, "Backups", "vieux.snbak"), "y");

        var p = new PortablePaths(dir.Path);
        p.EnsureCreated();

        Assert.True(File.Exists(Path.Combine(p.Vaults, "ancien.snvault")));
        Assert.True(File.Exists(p.SettingsFile));
        Assert.False(Directory.Exists(Path.Combine(dir.Path, "Vaults")));
        Assert.True(File.Exists(Path.Combine(dir.Path, "Backups", "vieux.snbak")));
        Assert.Equal(0, p.MigrateLegacyLayout()); // idempotent
    }

    [Fact]
    public void Stored_path_survives_a_drive_letter_change()
    {
        using var dirE = new TempDir();
        using var dirF = new TempDir();
        var asE = new PortablePaths(dirE.Path);
        var stored = asE.ToStoredPath(Path.Combine(asE.Vaults, "c.snvault"));
        // Same folder mounted elsewhere (E: became F:).
        var asF = new PortablePaths(dirF.Path);
        Assert.Equal(Path.Combine(asF.Vaults, "c.snvault"), asF.FromStoredPath(stored));
    }

    [Fact]
    public void Temp_folder_is_cleaned()
    {
        using var dir = new TempDir();
        var p = new PortablePaths(dir.Path);
        p.EnsureCreated();
        Directory.CreateDirectory(Path.Combine(p.Temp, "sub"));
        File.WriteAllText(Path.Combine(p.Temp, "a.bin"), "x");
        File.WriteAllText(Path.Combine(p.Temp, "sub", "b.bin"), "x");
        File.SetAttributes(Path.Combine(p.Temp, "a.bin"), FileAttributes.ReadOnly);
        Assert.Equal(0, p.CleanTemp());
        Assert.Empty(Directory.GetFiles(p.Temp, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public void Medium_info_reports_a_file_system()
    {
        var info = MediumInfo.For(Path.GetTempPath());
        Assert.False(string.IsNullOrEmpty(info.FileSystem));
        var fat = new MediumInfo("X:\\", "FAT32", DriveType.Removable, null, []);
        Assert.True(fat.IsFat32);
        Assert.Equal(MediumInfo.Fat32MaxFileSize, fat.MaxFileSize);
    }

    [Fact]
    public void Settings_roundtrip_and_recent_list()
    {
        using var dir = new TempDir();
        var file = dir.File("Config/settings.json");
        var s = new AppSettings { AutoLockMinutes = 3, Theme = ThemeChoice.Dark };
        for (int i = 0; i < 15; i++) s.TouchRecent($"Vaults\\v{i}.snvault");
        s.TouchRecent("Vaults\\v14.snvault");
        s.Save(file);
        var loaded = AppSettings.Load(file);
        Assert.Equal(3, loaded.AutoLockMinutes);
        Assert.Equal(ThemeChoice.Dark, loaded.Theme);
        Assert.Equal(10, loaded.RecentVaults.Count);
        Assert.Equal("Vaults\\v14.snvault", loaded.RecentVaults[0]);
    }

    [Fact]
    public void Log_respects_level_strips_control_chars_and_can_be_cleared()
    {
        using var dir = new TempDir();
        var log = new SafeLog(dir.Path, SafeLogLevel.Warning);
        log.Info("IGNORED");
        log.Warning("VAULT_SAVE", "détail\r\ninjecté");
        log.Exception("OPEN_FAIL", new IOException("C:\\Users\\secret\\chemin.snvault"));
        var text = File.ReadAllText(log.FilePath);
        Assert.DoesNotContain("IGNORED", text, StringComparison.Ordinal);
        Assert.Contains("VAULT_SAVE | détailinjecté", text, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", text, StringComparison.Ordinal); // exception messages are never logged
        Assert.Equal("…\\x.snvault", SafeLog.RedactPath("C:\\a\\b\\x.snvault"));
        log.Clear();
        Assert.False(File.Exists(log.FilePath));
    }

    [Fact]
    public void Sensitive_buffer_is_wiped_on_dispose()
    {
        var s = SensitiveBytes.Random(32);
        var array = s.DangerousGetArray();
        Assert.Contains(array, b => b != 0);
        s.Dispose();
        Assert.All(array, b => Assert.Equal(0, b));
        Assert.Throws<ObjectDisposedException>(() => s.Length);
    }

    [Theory]
    [InlineData("", PasswordStrengthLevel.TooWeak)]
    [InlineData("azerty", PasswordStrengthLevel.TooWeak)]
    [InlineData("password123", PasswordStrengthLevel.Weak)]
    [InlineData("aaaaaaaaaaaaaaaa", PasswordStrengthLevel.TooWeak)]
    public void Weak_passwords_are_rejected(string pwd, PasswordStrengthLevel expected)
    {
        var r = PasswordStrength.Evaluate(pwd);
        Assert.Equal(expected, r.Level);
        Assert.False(r.IsAcceptable);
    }

    [Theory]
    [InlineData("cheval correct pile agrafe violet")]
    [InlineData("T9#vLq2!xWz8@Rk4")]
    public void Strong_passwords_are_accepted(string pwd) => Assert.True(PasswordStrength.Evaluate(pwd).IsAcceptable);

    [Fact]
    public void Throttle_delays_progressively_and_never_locks_forever()
    {
        var now = DateTimeOffset.UnixEpoch;
        var t = new UnlockThrottle(() => now);
        for (int i = 0; i < 3; i++) t.RecordFailure("v");
        Assert.Equal(TimeSpan.Zero, t.RemainingDelay("v"));
        t.RecordFailure("v");
        Assert.Equal(TimeSpan.FromSeconds(2), t.RemainingDelay("v"));
        t.RecordFailure("v");
        Assert.Equal(TimeSpan.FromSeconds(4), t.RemainingDelay("v"));
        for (int i = 0; i < 20; i++) t.RecordFailure("v");
        Assert.Equal(t.MaxDelay, t.RemainingDelay("v"));
        now += TimeSpan.FromMinutes(2);
        Assert.Equal(TimeSpan.Zero, t.RemainingDelay("v")); // still openable after waiting
        t.RecordSuccess("v");
        Assert.Equal(0, t.Failures("v"));
    }
}
