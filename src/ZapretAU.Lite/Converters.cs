using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace ZapretAU.Lite;

public static class Converters
{
    public static readonly IValueConverter StringToVisibilityConverter = new StringVisibilityConverterInternal();
    public static readonly IValueConverter BooleanToVisibilityConverter = new BoolVisibilityConverterInternal();

    private class StringVisibilityConverterInternal : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            return string.IsNullOrWhiteSpace(value as string) ? Visibility.Collapsed : Visibility.Visible;
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw exoticException();
    }

    private class BoolVisibilityConverterInternal : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            return value is true ? Visibility.Visible : Visibility.Collapsed;
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw exoticException();
    }

    private static NotImplementedException exoticException() => new();
}
