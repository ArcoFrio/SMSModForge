using System;
using System.Globalization;
using System.Windows.Data;

namespace SMSModForge.View.Converters;

/// <summary>
/// A share of a length, up to a ceiling: <c>ConverterParameter="0.25,150"</c>
/// gives a quarter of the bound length, never more than 150. For a panel that must
/// stay a minor part of the column it shares however short the window is - a
/// fixed ceiling alone let the dialogue cheatsheet outgrow the tree beside it
/// in a short window once it had more to say (1.8.0).
/// </summary>
/// <remarks>As a multi-binding, the share is bound too: the length, then the share, and the parameter is the
/// ceiling alone - a row's picture strip, as long as its row's own share says (2.0.0, View/PlaceArt.Share).</remarks>
public sealed class ShareOfConverter : IValueConverter, IMultiValueConverter
{
    public static readonly ShareOfConverter Instance = new();

    public object Convert(object?[] values, Type targetType, object? parameter, CultureInfo culture)
    {
        double share = values.Length > 1 && values[1] is double s ? s : 1;
        return Convert(values.Length > 0 ? values[0] : null, targetType,
                       share.ToString(CultureInfo.InvariantCulture) + "," + (parameter as string ?? "Infinity"), culture);
    }

    public object[] ConvertBack(object? value, Type[] targetTypes, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var bits = (parameter as string ?? "").Split(',');
        double share = bits.Length > 0 && double.TryParse(bits[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var s) ? s : 1;
        double most = bits.Length > 1 && double.TryParse(bits[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var m) ? m : double.PositiveInfinity;
        if (value is not double length || double.IsNaN(length) || length <= 0) return most;
        return Math.Min(most, length * share);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
