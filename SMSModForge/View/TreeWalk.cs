using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace SMSModForge.View;

/// <summary>
/// One step up from what was clicked or has the keyboard. What a click lands on, or what takes the keyboard, is not
/// always drawn on its own: a link or a run of words is part of its text (2.0.0, Arco: "clicking on "more" just crashes
/// it" - the link took the keyboard, and the window's next click walked up from it through the drawn tree alone, which
/// throws for anything not drawn). Such a piece steps to what holds it; anything drawn steps as it always did.
/// </summary>
internal static class TreeWalk
{
    public static DependencyObject? Up(DependencyObject d)
        => d is Visual or Visual3D
            ? VisualTreeHelper.GetParent(d)
            : LogicalTreeHelper.GetParent(d) ?? (d is ContentElement piece ? ContentOperations.GetParent(piece) : null);
}
