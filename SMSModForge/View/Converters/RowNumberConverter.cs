using System;
using System.Globalization;
using System.Windows.Data;

namespace SMSModForge.View.Converters;

/// <summary>
/// A row's place in its list as the light table numbers its strips (2.0.0, the sketch Arco picked): "01", "02" ...
/// from <c>ItemsControl.AlternationIndex</c>, which counts from 0 within each heading of a grouped list.
/// </summary>
public sealed class RowNumberConverter : IValueConverter
{
    public static readonly RowNumberConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is int i ? (i + 1).ToString("00", CultureInfo.InvariantCulture) : "";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}
