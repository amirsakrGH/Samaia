using System.Globalization;
using System.Windows;
using System.Windows.Data;
using Samaia.App.ViewModels;

namespace Samaia.App;

public sealed class DurationConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is TimeSpan t && t > TimeSpan.Zero ? MainViewModel.Format(t) : "";
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Latin titles inside the Arabic UI (and the reverse) flow and trim in their own direction.</summary>
public sealed class TextFlowDirection : IValueConverter
{
    public static TextFlowDirection Instance { get; } = new();
    public object Convert(object? value, Type targetType, object parameter, CultureInfo culture) =>
        Samaia.Core.Library.TextDirection.IsRightToLeft(value as string) switch
        {
            true => FlowDirection.RightToLeft,
            false => FlowDirection.LeftToRight,
            null => DependencyProperty.UnsetValue,
        };
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>True when two paths name the same file (the library row that is playing).</summary>
public sealed class SamePath : IMultiValueConverter
{
    public static SamePath Instance { get; } = new();
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
        values is [string a, string b] && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class NotNullToVisibility : IValueConverter
{
    public static NotNullToVisibility Instance { get; } = new();
    public static NotNullToVisibility Inverse { get; } = new() { _invert = true };
    bool _invert;
    public object Convert(object? value, Type targetType, object parameter, CultureInfo culture) =>
        (value is null or "") ^ _invert ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class LocalTimeConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is DateTime d ? d.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : "";
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class InverseBoolToVisibility : IValueConverter
{
    public static InverseBoolToVisibility Instance { get; } = new();
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is true ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class InverseBool : IValueConverter
{
    public static InverseBool Instance { get; } = new();
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is not true;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => value is not true;
}
