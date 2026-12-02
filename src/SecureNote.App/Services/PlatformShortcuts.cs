using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.LogicalTree;

namespace SecureNote.App.Services;

/// <summary>
/// Keyboard shortcuts per platform. The shortcuts are written with Ctrl in the views (Windows and Linux habit).
/// On macOS the command key (Cmd, Avalonia "Meta") is the usual modifier: each Ctrl shortcut also answers to Cmd,
/// and the menu hints and tooltips show Cmd. The Ctrl versions stay valid.
/// </summary>
public static class PlatformShortcuts
{
    /// <summary>Cmd version of a Ctrl shortcut, or null when it must not change (no Ctrl, or Tab: Cmd+Tab belongs to macOS).</summary>
    public static KeyGesture? ToCommandGesture(KeyGesture? gesture)
    {
        if (gesture is null || !gesture.KeyModifiers.HasFlag(KeyModifiers.Control) || gesture.Key == Key.Tab) return null;
        var modifiers = (gesture.KeyModifiers & ~KeyModifiers.Control) | KeyModifiers.Meta;
        return new KeyGesture(gesture.Key, modifiers);
    }

    /// <summary>Replaces "Ctrl+" by "Cmd+" in a user-facing text.</summary>
    public static string AdaptText(string text) => text.Replace("Ctrl+", "Cmd+", StringComparison.Ordinal);

    /// <summary>Same as <see cref="AdaptText(string)"/>, only when running on macOS.</summary>
    public static string Adapt(string text) => OperatingSystem.IsMacOS() ? AdaptText(text) : text;

    /// <summary>Adds the Cmd shortcuts, and rewrites the menu hints and tooltips, below <paramref name="root"/>. No effect outside macOS.</summary>
    public static void Apply(Control root)
    {
        if (!OperatingSystem.IsMacOS()) return;
        Apply(root, force: true);
    }

    /// <summary>Platform-independent core of <see cref="Apply(Control)"/> (used by the tests).</summary>
    public static void Apply(Control root, bool force)
    {
        if (!force) return;

        foreach (var binding in root.KeyBindings.ToList())
        {
            var cmd = ToCommandGesture(binding.Gesture);
            if (cmd is null) continue;
            root.KeyBindings.Add(new KeyBinding { Gesture = cmd, Command = binding.Command, CommandParameter = binding.CommandParameter });
        }

        foreach (var control in root.GetLogicalDescendants().OfType<Control>())
        {
            if (control is MenuItem item && ToCommandGesture(item.InputGesture) is { } g) item.InputGesture = g;

            if (ToolTip.GetTip(control) is string tip && tip.Contains("Ctrl+", StringComparison.Ordinal)) ToolTip.SetTip(control, AdaptText(tip));
            var name = Avalonia.Automation.AutomationProperties.GetName(control);
            if (name is not null && name.Contains("Ctrl+", StringComparison.Ordinal)) Avalonia.Automation.AutomationProperties.SetName(control, AdaptText(name));
        }
    }
}
