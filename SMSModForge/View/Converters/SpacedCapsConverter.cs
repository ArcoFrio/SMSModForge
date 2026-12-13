using System;
using System.Globalization;
using System.Text;
using System.Windows.Data;

namespace SMSModForge.View.Converters;

/// <summary>
/// A heading as the light table prints it (2.0.0, the sketch Arco picked): in capitals, spaced out a little, as the
/// small labels on a contact sheet are. WPF has no letter spacing, so a hair space goes between the letters of a
/// script that is spaced that way (Latin, Greek, Cyrillic); Japanese and Korean are left as they are, which is how
/// they are set. One way only: what the heading says is unchanged, and the text pencils read it from its binding.
/// </summary>
public sealed class SpacedCapsConverter : IValueConverter
{
    public static readonly SpacedCapsConverter Instance = new();

    private const char Hair = ' ';

    public static string Of(string? text, CultureInfo culture)
    {
        if (string.IsNullOrEmpty(text)) return text ?? "";
        string upper = text.ToUpper(culture);
        var sb = new StringBuilder(upper.Length * 2);
        for (int i = 0; i < upper.Length; i++)
        {
            char c = upper[i];
            sb.Append(c);
            if (i + 1 < upper.Length && Spaced(c) && Spaced(upper[i + 1])) sb.Append(Hair);
        }
        return sb.ToString();
    }

    /// <summary>A visible letter or figure of a script set with spaced capitals.</summary>
    private static bool Spaced(char c) => c < '԰' && !char.IsWhiteSpace(c);

    /// <summary>ConverterParameter "tight": capitals only, unspaced - a record's name in EX, set large.</summary>
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is not string s ? value ?? ""
         : parameter as string == "tight" ? s.ToUpper(CultureInfo.CurrentUICulture)
         : Of(s, CultureInfo.CurrentUICulture);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}
