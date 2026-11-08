using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;

namespace IpodMediaGrabber.Converters;

/// <summary>
/// View-only converter: returns true when the bound value equals the ConverterParameter (compared as text).
/// Used for the tab selector (two-way int), per-item kind checks, and the empty-state (Count == 0).
/// </summary>
public sealed class EqualsConverter : IValueConverter
{
    public static readonly EqualsConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => string.Equals(value?.ToString(), parameter?.ToString(), StringComparison.Ordinal);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is true && parameter is not null)
            return int.TryParse(parameter.ToString(), out var i) ? i : parameter.ToString()!;
        return BindingOperations.DoNothing;
    }
}
