using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;

namespace SecureNote.App.Views;

/// <summary>Turns an icon name ("Folder", "Note"…) into the colour vector icon <c>Icon.&lt;name&gt;</c> of the application resources.</summary>
public sealed class IconConverter : IValueConverter
{
    public static IconConverter Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string key || Application.Current is not { } app) return null;
        return app.TryGetResource("Icon." + key, app.ActualThemeVariant, out var icon) ? icon : null;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
