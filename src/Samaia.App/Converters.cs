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

public sealed class NotNullToVisibility : IValueConverter
{
    public static NotNullToVisibility Instance { get; } = new();
    public object Convert(object? value, Type targetType, object parameter, CultureInfo culture) =>
        value is null or "" ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
