using System;
using System.Globalization;
using System.Linq;
using System.Windows.Data;

namespace SMSModForge.View.Converters;

/// <summary>
/// The first of its values with words in it (2.0.0, a record's title): a record's display name, else its runtime
/// name. The list beside it adds the runtime name in brackets; the title does not need to, as the runtime name is
/// shown just under it.
/// </summary>
public sealed class FirstTextConverter : IMultiValueConverter
{
    public static readonly FirstTextConverter Instance = new();

    public object Convert(object?[] values, Type targetType, object? parameter, CultureInfo culture)
        => values.OfType<string>().Select(v => v.Trim()).FirstOrDefault(v => v.Length > 0) ?? "";

    public object[] ConvertBack(object? value, Type[] targetTypes, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
