using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using SecureNote.App.Services;

namespace SecureNote.App.Tests;

/// <summary>Cmd shortcuts for macOS, checked on any platform through the forced variant.</summary>
public sealed class PlatformShortcutsTests
{
    [Fact]
    public void Ctrl_gesture_becomes_cmd()
    {
        var g = PlatformShortcuts.ToCommandGesture(new KeyGesture(Key.S, KeyModifiers.Control));
        Assert.NotNull(g);
        Assert.Equal(Key.S, g!.Key);
        Assert.Equal(KeyModifiers.Meta, g.KeyModifiers);

        var shift = PlatformShortcuts.ToCommandGesture(new KeyGesture(Key.F, KeyModifiers.Control | KeyModifiers.Shift));
        Assert.Equal(KeyModifiers.Meta | KeyModifiers.Shift, shift!.KeyModifiers);
    }

    [Fact]
    public void Tab_and_keys_without_ctrl_are_left_alone()
    {
        Assert.Null(PlatformShortcuts.ToCommandGesture(new KeyGesture(Key.Tab, KeyModifiers.Control)));
        Assert.Null(PlatformShortcuts.ToCommandGesture(new KeyGesture(Key.F2)));
        Assert.Null(PlatformShortcuts.ToCommandGesture(null));
    }

    [Fact]
    public void Texts_are_adapted()
    {
        Assert.Equal("Enregistrer (Cmd+S) ou Cmd+Z", PlatformShortcuts.AdaptText("Enregistrer (Ctrl+S) ou Ctrl+Z"));
    }

    [AvaloniaFact]
    public void Apply_adds_cmd_bindings_and_rewrites_hints()
    {
        var button = new Button();
        ToolTip.SetTip(button, "Verrouiller (Ctrl+L)");
        var item = new MenuItem { Header = "Enregistrer", InputGesture = new KeyGesture(Key.S, KeyModifiers.Control) };
        var panel = new StackPanel { Children = { button, new Menu { Items = { item } } } };
        panel.KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.L, KeyModifiers.Control) });
        panel.KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.Tab, KeyModifiers.Control) });
        panel.KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.F2) });

        PlatformShortcuts.Apply(panel, force: true);

        // Ctrl+L gained a Cmd+L twin; Tab and F2 did not.
        Assert.Equal(4, panel.KeyBindings.Count);
        Assert.Contains(panel.KeyBindings, b => b.Gesture.Key == Key.L && b.Gesture.KeyModifiers == KeyModifiers.Meta);
        Assert.Contains(panel.KeyBindings, b => b.Gesture.Key == Key.L && b.Gesture.KeyModifiers == KeyModifiers.Control);
        Assert.Equal(KeyModifiers.Meta, item.InputGesture!.KeyModifiers);
        Assert.Equal("Verrouiller (Cmd+L)", ToolTip.GetTip(button));
    }
}
