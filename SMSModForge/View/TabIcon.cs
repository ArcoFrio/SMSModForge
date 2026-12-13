using System.Windows;

namespace SMSModForge.View;

/// <summary>
/// A main tab's icon - a glyph of Windows' own icon font (Segoe MDL2 Assets).
/// Shown where a theme's tab strip has room for one: the EX themes' rail down
/// the side of the window (1.8.0). A Normal theme's tabs are words alone and
/// do not show it.
/// </summary>
public static class TabIcon
{
    public static readonly DependencyProperty GlyphProperty =
        DependencyProperty.RegisterAttached("Glyph", typeof(string), typeof(TabIcon), new PropertyMetadata(""));

    public static string GetGlyph(DependencyObject o) => (string)o.GetValue(GlyphProperty);
    public static void SetGlyph(DependencyObject o, string value) => o.SetValue(GlyphProperty, value);

    /// <summary>How many records the tab holds, small under its name on the
    /// EX rail (the author, 1.8.0); none shown at 0.</summary>
    public static readonly DependencyProperty CountProperty =
        DependencyProperty.RegisterAttached("Count", typeof(int), typeof(TabIcon), new PropertyMetadata(0));

    public static int GetCount(DependencyObject o) => (int)o.GetValue(CountProperty);
    public static void SetCount(DependencyObject o, int value) => o.SetValue(CountProperty, value);

    /// <summary>A number worth noticing - the ModForge tab's issues - as a
    /// badge on the icon; none shown at 0.</summary>
    public static readonly DependencyProperty BadgeProperty =
        DependencyProperty.RegisterAttached("Badge", typeof(int), typeof(TabIcon), new PropertyMetadata(0));

    public static int GetBadge(DependencyObject o) => (int)o.GetValue(BadgeProperty);
    public static void SetBadge(DependencyObject o, int value) => o.SetValue(BadgeProperty, value);

    /// <summary>How serious what the badge counts is - "error" (the default red), "warning" (amber) or "info"
    /// (muted) - so a pack with only notes does not shout like one that will not work (1.10.0, the author:
    /// "notification-like highlighting to the number of issues").</summary>
    public static readonly DependencyProperty BadgeLevelProperty =
        DependencyProperty.RegisterAttached("BadgeLevel", typeof(string), typeof(TabIcon), new PropertyMetadata("error"));

    public static string GetBadgeLevel(DependencyObject o) => (string)o.GetValue(BadgeLevelProperty);
    public static void SetBadgeLevel(DependencyObject o, string value) => o.SetValue(BadgeLevelProperty, value);

    /// <summary>A picture for the tab in place of its glyph, shown in both looks and drawn larger than the others'
    /// icons: the ModForge tab's own logo (2.0.0, Arco: "replacing the actual ModForge tab's icon with the new
    /// icon, while removing the hammers and making the button larger than the rest").</summary>
    public static readonly DependencyProperty ImageProperty =
        DependencyProperty.RegisterAttached("Image", typeof(System.Windows.Media.ImageSource), typeof(TabIcon), new PropertyMetadata(null));

    public static System.Windows.Media.ImageSource? GetImage(DependencyObject o) => (System.Windows.Media.ImageSource?)o.GetValue(ImageProperty);
    public static void SetImage(DependencyObject o, System.Windows.Media.ImageSource? value) => o.SetValue(ImageProperty, value);
}
