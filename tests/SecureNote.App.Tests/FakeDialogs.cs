using SecureNote.App.Services;
using SecureNote.Vault.Transfer;

namespace SecureNote.App.Tests;

/// <summary>Scripted user: each dialog call consumes the next queued answer and is recorded in <see cref="Log"/>.</summary>
internal sealed class FakeDialogs : DialogService
{
    public Queue<string?> Prompts { get; } = new();
    /// <summary>When set, answers prompts instead of the queue (receives the dialog title).</summary>
    public Func<string, string?>? PromptHandler { get; set; }
    public Queue<string?> Passwords { get; } = new();
    public Queue<bool> Confirms { get; } = new();
    public Queue<int> Choices { get; } = new();
    /// <summary>(index of the item to select, button index)</summary>
    public Queue<(int Item, int Button)> Picks { get; } = new();
    public Queue<TxtExportOptions?> ExportOptions { get; } = new();
    public Queue<string?> Folders { get; } = new();
    public Queue<IReadOnlyList<string>> TextFiles { get; } = new();
    public List<string> Log { get; } = [];
    public string? Clipboard { get; private set; }

    public override Task<string?> PromptAsync(string title, string label, string initial = "")
    {
        Log.Add("prompt:" + title);
        return Task.FromResult(PromptHandler is not null ? PromptHandler(title) : Prompts.Dequeue());
    }

    public override Task<string?> PromptPasswordAsync(string title, string message)
    {
        Log.Add("password:" + title);
        return Task.FromResult(Passwords.Dequeue());
    }

    public override Task<bool> ConfirmAsync(string title, string message, string ok = "Oui", string cancel = "Non")
    {
        Log.Add("confirm:" + title + "|" + message);
        return Task.FromResult(Confirms.Dequeue());
    }

    public override Task InfoAsync(string title, string message)
    {
        Log.Add("info:" + title + "|" + message);
        return Task.CompletedTask;
    }

    public override Task<int> ChooseAsync(string title, string message, params string[] buttons)
    {
        Log.Add("choose:" + title);
        return Task.FromResult(Choices.Dequeue());
    }

    public override Task<(T? Item, int Button)> PickAsync<T>(string title, string message, IReadOnlyList<T> items, Func<T, string> display, params string[] buttons)
        where T : class
    {
        Log.Add("pick:" + title + "|" + string.Join(";", items.Select(display)));
        var (item, button) = Picks.Dequeue();
        return Task.FromResult((item >= 0 && item < items.Count ? items[item] : null, button));
    }

    public override Task<TxtExportOptions?> ExportOptionsAsync(string scopeDescription)
    {
        Log.Add("export:" + scopeDescription);
        return Task.FromResult(ExportOptions.Dequeue());
    }

    public override Task<string?> PickFolderAsync(string title) => Task.FromResult(Folders.Dequeue());

    public override Task<IReadOnlyList<string>> PickTextFilesAsync() => Task.FromResult(TextFiles.Dequeue());

    public override Task SetClipboardTextAsync(string text)
    {
        Clipboard = text;
        return Task.CompletedTask;
    }

    public override Task ClearClipboardAsync()
    {
        Clipboard = null;
        return Task.CompletedTask;
    }

    // ── phase 5: attachments, images, PDF ──
    public Queue<IReadOnlyList<string>> Files { get; } = new();
    public Queue<string?> SavePaths { get; } = new();
    public Queue<AttachmentEdit?> Edits { get; } = new();
    public Queue<SecureNote.Export.Pdf.PdfExportOptions?> PdfOptions { get; } = new();
    public List<string> OpenedExternally { get; } = [];
    public List<string> ViewedImages { get; } = [];
    public byte[]? ClipboardImage { get; set; }

    public override Task<IReadOnlyList<string>> PickFilesAsync(string title, bool imagesOnly) => Task.FromResult(Files.Dequeue());

    public override Task<string?> SaveFileAsync(string title, string suggestedName, string extension)
    {
        Log.Add("save:" + suggestedName);
        return Task.FromResult(SavePaths.Dequeue());
    }

    public override void OpenExternally(string path) => OpenedExternally.Add(path);

    public override Task<byte[]?> GetClipboardImageAsync() => Task.FromResult(ClipboardImage);

    public override Task<AttachmentEdit?> EditAttachmentAsync(SecureNote.Core.Model.AttachmentMeta meta) => Task.FromResult(Edits.Dequeue());

    public override Task ShowImageAsync(byte[] imageBytes, string title)
    {
        ViewedImages.Add(title);
        return Task.CompletedTask;
    }

    public override Task<SecureNote.Export.Pdf.PdfExportOptions?> PdfOptionsAsync(string scopeDescription, string defaultTitle)
    {
        Log.Add("pdf:" + scopeDescription);
        return Task.FromResult(PdfOptions.Dequeue());
    }

    // ── phase 7: settings ──
    /// <summary>Edits the settings like the user would; returns false to cancel.</summary>
    public Func<SecureNote.Core.Settings.AppSettings, bool>? SettingsHandler { get; set; }

    public override Task<bool> SettingsAsync(SecureNote.Core.Settings.AppSettings settings)
    {
        Log.Add("settings");
        return Task.FromResult(SettingsHandler?.Invoke(settings) ?? false);
    }

    // ── formatting ──
    public Queue<(int Columns, int Rows)?> TableSizes { get; } = new();

    public override Task<(int Columns, int Rows)?> TableSizeAsync()
    {
        Log.Add("table-size");
        return Task.FromResult(TableSizes.Dequeue());
    }
}
