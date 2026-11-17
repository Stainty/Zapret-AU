using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using ZapretAU.Core.Models;

namespace ZapretAU.App.Converters;

public class ExecutionModeToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush GreenBrush = new((Color)ColorConverter.ConvertFromString("#10B981"));
    private static readonly SolidColorBrush YellowBrush = new((Color)ColorConverter.ConvertFromString("#F59E0B"));
    private static readonly SolidColorBrush RedBrush = new((Color)ColorConverter.ConvertFromString("#EF4444"));
    private static readonly SolidColorBrush GrayBrush = new((Color)ColorConverter.ConvertFromString("#6B7280"));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is ZapretExecutionMode mode)
        {
            return mode switch
            {
                ZapretExecutionMode.ServiceRunning or ZapretExecutionMode.BatRunning => GreenBrush,
                ZapretExecutionMode.Conflict => RedBrush,
                ZapretExecutionMode.ServiceStopped => YellowBrush,
                _ => GrayBrush
            };
        }

        return GrayBrush;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }
}

public class ExecutionModeToBadgeBackgroundConverter : IValueConverter
{
    private static readonly SolidColorBrush GreenBg = new((Color)ColorConverter.ConvertFromString("#ECFDF5"));
    private static readonly SolidColorBrush YellowBg = new((Color)ColorConverter.ConvertFromString("#FFFBEB"));
    private static readonly SolidColorBrush RedBg = new((Color)ColorConverter.ConvertFromString("#FEF2F2"));
    private static readonly SolidColorBrush GrayBg = new((Color)ColorConverter.ConvertFromString("#F3F4F6"));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is ZapretExecutionMode mode)
        {
            return mode switch
            {
                ZapretExecutionMode.ServiceRunning or ZapretExecutionMode.BatRunning => GreenBg,
                ZapretExecutionMode.Conflict => RedBg,
                ZapretExecutionMode.ServiceStopped => YellowBg,
                _ => GrayBg
            };
        }

        return GrayBg;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }
}

public class InverseBooleanToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var boolVal = value is bool b && b;
        return boolVal ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is System.Windows.Visibility v && v == System.Windows.Visibility.Collapsed;
    }
}
