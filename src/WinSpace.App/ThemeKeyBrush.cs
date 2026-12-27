using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace WinSpace;

/// <summary>
/// Turns a theme brush name (from a tile) into the brush of the window showing it, since the quick bar and the panel
/// can be in different modes. Bind the name first and the element itself second.
/// </summary>
public sealed class ThemeKeyBrush : IMultiValueConverter
{
    public object? Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
        values.Length == 2 && values[0] is string key && values[1] is FrameworkElement element
            ? element.TryFindResource(key) ?? DependencyProperty.UnsetValue
            : DependencyProperty.UnsetValue;

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
