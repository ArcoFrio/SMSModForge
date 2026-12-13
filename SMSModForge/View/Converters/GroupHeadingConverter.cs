using System;
using System.Globalization;
using System.Windows.Data;

namespace SMSModForge.View.Converters;

/// <summary>
/// A dropdown's group heading as drawn: the pack's group under the pack's own name (2.0.0, Arco's visual round: "the
/// pack's own" becomes the mod pack's name), every other heading as it is ("Vanilla" for the game's). The groups keep
/// their one fixed name, <see cref="MusicOriginConverter.PackHeading"/>, so nothing that sorts into them changes; only
/// the words over them do. Values: the group's name, the open pack's name.
/// </summary>
public sealed class GroupHeadingConverter : IMultiValueConverter
{
    public static readonly GroupHeadingConverter Instance = new();

    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        string name = values.Length > 0 ? values[0]?.ToString() ?? "" : "";
        string pack = values.Length > 1 ? values[1] as string ?? "" : "";
        return name == MusicOriginConverter.PackHeading && !string.IsNullOrWhiteSpace(pack) ? pack : name;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
