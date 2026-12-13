using System.Windows;

namespace SMSModForge.View;

/// <summary>
/// What a part of the page shows of the pack, for an undo or redo to find and mark it when no box, list, tick or
/// slider in it says so: a list of links, as the effects an effect plays together with. Those controls need nothing
/// (MainWindow.History reads what they show), and an undo works without this: it only puts the glow on the right
/// place, and keeps the page there.
/// </summary>
public static class StepMark
{
    public static readonly DependencyProperty ShowsProperty = DependencyProperty.RegisterAttached(
        "Shows", typeof(string), typeof(StepMark), new PropertyMetadata(null));

    public static string? GetShows(DependencyObject of) => (string?)of.GetValue(ShowsProperty);
    public static void SetShows(DependencyObject of, string? value) => of.SetValue(ShowsProperty, value);
}
