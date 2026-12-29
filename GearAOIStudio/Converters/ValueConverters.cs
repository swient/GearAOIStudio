using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using GearAOIStudio.Models;

namespace GearAOIStudio.Converters;

public class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is true ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is Visibility.Visible;
}

public class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is not Visibility.Visible;
}

public class InverseBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is not true;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is not true;
}

public class NullToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool isInvert = parameter is string s && s.Equals("Invert", StringComparison.OrdinalIgnoreCase);
        bool hasValue = value is string str ? !string.IsNullOrEmpty(str) : value != null;
        return (hasValue ^ isInvert) ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public class StatusToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush OkBrush = Freeze(Color.FromRgb(0x0E, 0x70, 0x0E));
    private static readonly SolidColorBrush NgBrush = Freeze(Color.FromRgb(0xC4, 0x2B, 0x1C));
    private static readonly SolidColorBrush PendingBrush = Freeze(Color.FromRgb(0x6B, 0x6B, 0x6B));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        InspectionStatus.OK => OkBrush,
        InspectionStatus.NG => NgBrush,
        bool b => b ? OkBrush : NgBrush,
        _ => PendingBrush
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();

    private static SolidColorBrush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
}

public class StatusToBackgroundBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush OkBg = Freeze(Color.FromArgb(0x22, 0x10, 0x7C, 0x10));
    private static readonly SolidColorBrush NgBg = Freeze(Color.FromArgb(0x22, 0xC4, 0x2B, 0x1C));
    private static readonly SolidColorBrush PendingBg = Freeze(Color.FromArgb(0x18, 0x80, 0x80, 0x80));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        InspectionStatus.OK => OkBg,
        InspectionStatus.NG => NgBg,
        bool b => b ? OkBg : NgBg,
        _ => PendingBg
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();

    private static SolidColorBrush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
}

public class StatusToTextConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        InspectionStatus.OK => "OK 合格",
        InspectionStatus.NG => "NG 異常",
        _ => "待檢測"
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public class ClassNameToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush Gear13 = Freeze(Color.FromRgb(0x0F, 0x6C, 0xBD));
    private static readonly SolidColorBrush Gear14 = Freeze(Color.FromRgb(0x03, 0x83, 0x87));
    private static readonly SolidColorBrush NgGear = Freeze(Color.FromRgb(0xC4, 0x2B, 0x1C));
    private static readonly SolidColorBrush Default = Freeze(Color.FromRgb(0x5C, 0x5C, 0x5C));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value?.ToString() switch
    {
        "Gear13" => Gear13,
        "Gear14" => Gear14,
        "NGGear" => NgGear,
        _ => Default
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();

    private static SolidColorBrush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
}

public class ClassNameToBgBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush Gear13 = Freeze(Color.FromArgb(0x20, 0x0F, 0x6C, 0xBD));
    private static readonly SolidColorBrush Gear14 = Freeze(Color.FromArgb(0x20, 0x03, 0x83, 0x87));
    private static readonly SolidColorBrush NgGear = Freeze(Color.FromArgb(0x22, 0xC4, 0x2B, 0x1C));
    private static readonly SolidColorBrush Default = Freeze(Color.FromArgb(0x18, 0x5C, 0x5C, 0x5C));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value?.ToString() switch
    {
        "Gear13" => Gear13,
        "Gear14" => Gear14,
        "NGGear" => NgGear,
        _ => Default
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();

    private static SolidColorBrush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
}

public class AnomalyTypeToTextConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        AnomalyType.None => "無異常",
        AnomalyType.Defect => "外觀瑕疵",
        AnomalyType.WrongPart => "錯件混料",
        AnomalyType.CountShortage => "數量不足",
        AnomalyType.CountExcess => "數量過多",
        AnomalyType.NoPart => "未偵測到零件",
        _ => value?.ToString() ?? string.Empty
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public class PercentConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        double d => $"{d * 100.0:F1}%",
        float f => $"{f * 100.0:F1}%",
        _ => "0.0%"
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public class MsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        double d => $"{d:F1} ms",
        float f => $"{f:F1} ms",
        _ => "0.0 ms"
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public class FileNameOnlyConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is string s && !string.IsNullOrEmpty(s) ? System.IO.Path.GetFileName(s) : string.Empty;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
