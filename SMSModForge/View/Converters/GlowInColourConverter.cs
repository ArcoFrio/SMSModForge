using System;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace SMSModForge.View.Converters;

/// <summary>
/// The theme's soft glow (Ex.GlowSoft) in another colour: the mat round a character's box on the Characters tab glows
/// in their name's colour, as its line is drawn (2.0.0, Arco: "the color chosen for the character ... sync live with
/// that field"). Values: the theme's glow, which is none in a light theme (and then none here either), and the brush
/// to take the colour of.
/// </summary>
public sealed class GlowInColourConverter : IMultiValueConverter
{
    public static readonly GlowInColourConverter Instance = new();

    public object? Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length < 2 || values[0] is not DropShadowEffect glow || values[1] is not SolidColorBrush brush) return null;
        var tinted = new DropShadowEffect
        {
            Color = Color.FromRgb(brush.Color.R, brush.Color.G, brush.Color.B),
            ShadowDepth = 0,
            BlurRadius = glow.BlurRadius,
            Opacity = glow.Opacity * brush.Color.A / 255.0,
        };
        tinted.Freeze();
        return tinted;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
