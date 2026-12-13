using System;
using System.ComponentModel;
using System.Windows;
using SMSModForge.Services;

namespace SMSModForge.View;

/// <summary>
/// How big the pictures at the head of the Characters list's rows are (2.0.0, Arco: "We can go with default of 2x for
/// both, but now I feel like we could have a slider up top to change that as well"): times the look's own row
/// (<c>Theme.PictureRowBase</c>, 32 in Classic and 22 in EX), from once to three times, twice at first. The slider
/// over the list binds <see cref="Scale"/>; the pictures read <c>Theme.PictureScale</c>, which it keeps. The editor's,
/// not the pack's: one for both looks and every pack, kept between sessions (<see cref="EditorPrefs.ListPictureScale"/>).
/// </summary>
public static class ListPictures
{
    public const string ScaleKey = "Theme.PictureScale";
    public const double Least = 1, Most = 3, Step = 0.25;

    private static double _scale = 2;

    /// <summary>For the slider's binding to a static property.</summary>
    public static event EventHandler<PropertyChangedEventArgs>? StaticPropertyChanged;

    public static double Scale
    {
        get => _scale;
        set
        {
            double v = Math.Clamp(Math.Round(value / Step) * Step, Least, Most);
            if (v == _scale) return;
            _scale = v;
            Show(v);
            EditorPrefs.ListPictureScale = v;
            StaticPropertyChanged?.Invoke(null, new PropertyChangedEventArgs(nameof(Scale)));
        }
    }

    /// <summary>At start: as the slider was last left.</summary>
    public static void ApplySaved()
    {
        _scale = Math.Clamp(Math.Round(EditorPrefs.ListPictureScale / Step) * Step, Least, Most);
        Show(_scale);
        StaticPropertyChanged?.Invoke(null, new PropertyChangedEventArgs(nameof(Scale)));
    }

    private static void Show(double scale)
    {
        if (Application.Current is { } app) app.Resources[ScaleKey] = scale;
    }
}
