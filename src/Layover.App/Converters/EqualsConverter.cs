using System.Globalization;
using System.Windows.Data;

namespace Layover.App.Converters;

/// <summary>True when the bound value equals ConverterParameter, e.g. to highlight the active nav item.</summary>
public sealed class EqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Equals(value, parameter);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
