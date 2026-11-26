using System.Globalization;
using System.Text;

namespace SecureNote.Core.Diagnostics;

public enum SafeLogLevel
{
    Off = 0,
    Error = 1,
    Warning = 2,
    Info = 3,
    Diagnostic = 4,
}

/// <summary>
/// Minimal technical log. By design the API only accepts an event code and short technical details;
/// callers must NEVER pass note content, titles, passwords, keys, recovery codes, clipboard text or full paths.
/// <see cref="RedactPath"/> keeps only the file name for messages that need to mention a file.
/// </summary>
public sealed class SafeLog
{
    private readonly object _gate = new();
    private readonly string _directory;

    public SafeLog(string directory, SafeLogLevel level = SafeLogLevel.Warning)
    {
        _directory = directory;
        Level = level;
    }

    public SafeLogLevel Level { get; set; }

    public string FilePath => Path.Combine(_directory, "securenote.log");

    public void Error(string eventCode, string? detail = null) => Write(SafeLogLevel.Error, eventCode, detail);
    public void Warning(string eventCode, string? detail = null) => Write(SafeLogLevel.Warning, eventCode, detail);
    public void Info(string eventCode, string? detail = null) => Write(SafeLogLevel.Info, eventCode, detail);
    public void Diagnostic(string eventCode, string? detail = null) => Write(SafeLogLevel.Diagnostic, eventCode, detail);

    /// <summary>Logs only the exception type and HResult — never its message, which may embed user data.</summary>
    public void Exception(string eventCode, Exception ex) =>
        Write(SafeLogLevel.Error, eventCode, $"{ex.GetType().Name} 0x{ex.HResult:X8}");

    public static string RedactPath(string? path) => string.IsNullOrEmpty(path) ? "" : "…\\" + Path.GetFileName(path);

    public void Clear()
    {
        lock (_gate)
        {
            if (File.Exists(FilePath)) File.Delete(FilePath);
        }
    }

    private void Write(SafeLogLevel level, string eventCode, string? detail)
    {
        if (level > Level || Level == SafeLogLevel.Off) return;
        var line = new StringBuilder()
            .Append(DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture))
            .Append(' ').Append(level.ToString().ToUpperInvariant())
            .Append(' ').Append(Sanitize(eventCode, 64));
        if (!string.IsNullOrEmpty(detail)) line.Append(" | ").Append(Sanitize(detail, 300));
        try
        {
            lock (_gate)
            {
                Directory.CreateDirectory(_directory);
                // Rotate at 1 MiB to limit writes on the USB key.
                var fi = new FileInfo(FilePath);
                if (fi.Exists && fi.Length > 1024 * 1024)
                {
                    File.Move(FilePath, FilePath + ".1", overwrite: true);
                }
                File.AppendAllText(FilePath, line.AppendLine().ToString(), Encoding.UTF8);
            }
        }
        catch (IOException)
        {
            // Logging must never break the application (USB removed, read-only medium…).
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static string Sanitize(string s, int max)
    {
        var clean = new string(s.Where(c => !char.IsControl(c)).Take(max).ToArray());
        return clean;
    }
}
