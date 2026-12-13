using System;
using System.Globalization;
using System.Windows.Data;

namespace SMSModForge.View.Converters;

/// <summary>
/// The parameter when its two values are the same object, else null (2.0.0, the Map tab's cards): the picked card is
/// matted - Theme.Card's <c>Tag="Flair"</c> - and the rest are not.
/// </summary>
public sealed class SameThenConverter : IMultiValueConverter
{
    public static readonly SameThenConverter Instance = new();

    public object? Convert(object?[] values, Type targetType, object? parameter, CultureInfo culture)
        => values.Length == 2 && values[0] != null && ReferenceEquals(values[0], values[1]) ? parameter : null;

    public object[] ConvertBack(object? value, Type[] targetTypes, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
