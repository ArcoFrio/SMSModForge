using System;
using System.Globalization;
using System.Windows.Data;
using SMSModForge.Model;
using SMSModForge.Localization;

namespace SMSModForge.View.Converters;

/// <summary>
/// One-way converter turning a <see cref="BustSource"/> group key into the
/// heading shown above that section of the character tree.
/// <para/>
/// The enum names are what the manifest stores and are deliberately terse;
/// these are what an author should read when scanning the list, which is a
/// different job. Grouping by the raw value would put "Pack" and "None" in the
/// sidebar, neither of which says anything useful about the characters under it.
/// <para/>
/// The game's cast is VANILLA and the pack's own are headed by the pack's name (Arco, 2.0.0: "THE GAME'S CHARACTERS
/// = VANILLA, THIS PACK's CHARACTERS = [MODPACKNAME]"), in the headings' capitals. As a multi-binding, the second
/// value is that name; without one it is the old words.
/// </summary>
public sealed class BustSourceHeaderConverter : IValueConverter, IMultiValueConverter
{
    public static readonly BustSourceHeaderConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Heading(value, null);

    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture)
        => Heading(values.Length > 0 ? values[0] : null, values.Length > 1 ? values[1] as string : null);

    private static string Heading(object? value, string? packName)
        => value switch
        {
            BustSource.Pack => string.IsNullOrWhiteSpace(packName)
                ? Loc.T("characters.group.pack")
                : packName.Trim().ToUpper(CultureInfo.CurrentCulture),
            // Not "vanilla-based" any more: these are the game's own cast,
            // present in every pack to be used rather than described.
            BustSource.Vanilla => Loc.T("characters.group.games"),
            BustSource.None => Loc.T("characters.group.voiceOnly"),
            _ => Loc.T("characters.group.rest"),
        };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
