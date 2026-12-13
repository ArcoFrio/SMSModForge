using System;
using System.Globalization;
using System.Windows.Data;

namespace SMSModForge.View.Converters;

/// <summary>
/// One of a few answers as a radio button's tick (2.0.0: a character's pronouns as segments): checked when the value
/// is the ConverterParameter, and checking it writes that value. Unchecking writes nothing - the answer checked
/// beside it does.
/// </summary>
public sealed class IsValueConverter : IValueConverter
{
    public static readonly IsValueConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Equals(value, parameter);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is true && parameter != null ? parameter : Binding.DoNothing;
}
