using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SMSModForge.Localization;
using SMSModForge.Model;
using SMSModForge.Rendering;
using SMSModForge.ViewModel;

namespace SMSModForge.View.Controls;

/// <summary>
/// The weather in a pack place's preview (2026-11-29, the author: "We could add weather in as toggleable as well, with a
/// button directly on the preview instead that changes between the weathers on the top right"): a button over the
/// picture's top right that goes Clear, Rain, Snow, Clear, and the weather it shows played as the game plays it on a rainy
/// or snowy day, in the place's own form (its Weather, Inside or Outside):
/// <list type="bullet">
/// <item>its particle systems (<see cref="GameParticleSystem.VanillaWeather"/>): each a <see cref="GameParticleLayer"/> of the
/// scene, as the seagulls are, at its sorting order - standing where the game has it from the camera, the canvas's middle
/// (the game's camera always shows the canvas, 19.2 x 10.8 units round its middle: PlacePreview.View), and not drifting
/// with the level: the weather systems are at the scene's root, not under the level. Each particle drawn as the game draws
/// it (Task 9b, PlacePreview.Ambience): the rain's stretched streaks blended over, the snow's procedural glow added, in
/// linear light on the card and in WPF's closest form of it with the look off; unlit, as their materials are; their
/// pictures read as the game reads them; the wind's and the inside drops' own quads not drawn, their trails drawn as the game's
/// mesh lays them (Task 9c, PlacePreview.Ambience: the wind's white sweeps, the drops' black dissolving streaks); and with a
/// weather on, the look's flares leave out what the weather's particles and trails cover (the game's flares' layer);</item>
/// <item>its colour, through the look (<see cref="LookWeather"/>, each part under its own look box);</item>
/// <item>its sound, played by the editor's one ambience player under the Ambient sound tick
/// (MainViewModel.SyncAmbience, which reads the same choice).</item>
/// </list>
/// Only for a pack place - the preview's DataContext a PlaceViewModel - whose Weather is Inside or Outside, in a preview that
/// offers the button (<see cref="HasWeatherButton"/>): for None the button is not there and the weather plays nothing; never
/// for a game level the pack extends, nor the place pictures export (<see cref="AsTheGameShows"/>). Over the placeholder (a
/// place whose picture is not there) the button stays, as its sound does. The Ambient effects tick does not hide it: the
/// button is its switch. The choice is
/// the session's (MainViewModel.PlaceWeather, bound to <see cref="Weather"/>): a way of looking, never in the pack - the
/// window's undo has nothing to do with it.
/// </summary>
public sealed partial class PlacePreview
{
    public static readonly DependencyProperty WeatherProperty =
        DependencyProperty.Register(nameof(Weather), typeof(PreviewWeather), typeof(PlacePreview),
            new FrameworkPropertyMetadata(PreviewWeather.Clear, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
                (d, _) => ((PlacePreview)d).WeatherMayHaveChanged()));

    /// <summary>The weather the button shows (bound to the session's MainViewModel.PlaceWeather). It plays only on a pack
    /// place whose Weather is Inside or Outside.</summary>
    public PreviewWeather Weather { get => (PreviewWeather)GetValue(WeatherProperty); set => SetValue(WeatherProperty, value); }

    private bool _hasWeatherButton = true;

    /// <summary>Whether this preview offers the weather button at all: the Places tab's does; the mask studio's view of a place
    /// does not (DESIGN-PREVIEW-AMBIENCE, non-goals: any other preview). Without it the preview plays no weather at all,
    /// whatever its <see cref="Weather"/> says (Task 9a's review).</summary>
    public bool HasWeatherButton
    {
        get => _hasWeatherButton;
        set
        {
            if (_hasWeatherButton == value) return;
            _hasWeatherButton = value;
            WeatherMayHaveChanged();
        }
    }

    /// <summary>
    /// The button, over the picture's top right in the same overlay as the picture's other corner controls (its size grip),
    /// with the look of the full-screen corner's Leave full screen: the theme's button, a little see-through. Not focusable,
    /// as the size grip: a click on it leaves the keyboard with the preview's keys. Placed under the game's interface's day
    /// and mood (<see cref="PlaceWeatherButton"/>).
    /// </summary>
    private readonly Button _weatherButton = new()
    {
        Name = "WeatherButton",
        HorizontalAlignment = HorizontalAlignment.Right,
        VerticalAlignment = VerticalAlignment.Top,
        Padding = new Thickness(8, 1, 8, 2),
        Opacity = 0.85,
        Focusable = false,
        Visibility = Visibility.Collapsed,
    };

    private readonly TextBlock _weatherIcon = new() { Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _weatherWord = new() { VerticalAlignment = VerticalAlignment.Center };

    /// <summary>The weather button - for tests, which press it as a click does.</summary>
    internal Button WeatherButtonForTests => _weatherButton;

    private readonly List<GameParticleLayer> _weatherLayers = new();

    /// <summary>The weather's particle systems in the scene now - for tests.</summary>
    internal IReadOnlyList<GameParticleLayer> WeatherLayers => _weatherLayers;

    /// <summary>The game's interface drawn over the preview (its HUD, or the old picture of it) - for tests.</summary>
    internal BitmapSource? InterfacePicture => _overlayImage.Source as BitmapSource;

    /// <summary>Whether the preview shows its message in place of the picture (no picture to draw) - for tests.</summary>
    internal bool PlaceholderShown => _placeholder.Visibility == Visibility.Visible;

    /// <summary>The weather played now (its form and kind), or null: what <see cref="LookWeather"/> was last given and the
    /// scene's layers were made for.</summary>
    private (string Form, string Kind)? _weatherPlayed;

    private INotifyPropertyChanged? _weatherSource;

    /// <summary>The button into the control and the place followed for its Weather: called once, from the constructor.
    /// Weakly, as the ambience: the place does not keep the preview alive.</summary>
    private void AddWeather()
    {
        _weatherButton.Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { _weatherIcon, _weatherWord } };
        LocText.Bind(_weatherButton, ToolTipProperty, "preview.place.weather.tip");
        _weatherButton.Click += (_, _) => NextWeather();
        SetColumn(_weatherButton, 1);
        // Over the picture and its panels (they are 15 and 16 over the whole screen), under the size grip's 20.
        SetZIndex(_weatherButton, 17);
        Children.Add(_weatherButton);
        DataContextChanged += (_, e) =>
        {
            if (_weatherSource != null) PropertyChangedEventManager.RemoveHandler(_weatherSource, OnWeatherSourceChanged, string.Empty);
            _weatherSource = e.NewValue as PlaceViewModel;
            if (_weatherSource != null) PropertyChangedEventManager.AddHandler(_weatherSource, OnWeatherSourceChanged, string.Empty);
            WeatherMayHaveChanged();
        };
        ShowWeatherOnButton();
    }

    private void OnWeatherSourceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(PlaceViewModel.WeatherType)) WeatherMayHaveChanged();
    }

    /// <summary>The next weather: Clear, Rain, Snow, Clear. What the button's click runs - and what pressing it in a test runs,
    /// through the click. Set as the preview's current value, so the binding to the session's choice stays and carries it.</summary>
    private void NextWeather()
    {
        var next = Weather switch
        {
            PreviewWeather.Clear => PreviewWeather.Rain,
            PreviewWeather.Rain => PreviewWeather.Snow,
            _ => PreviewWeather.Clear,
        };
        SetCurrentValue(WeatherProperty, next);
    }

    /// <summary>Whether this preview shows a place that has weather: a pack place whose Weather is Inside or Outside, in a
    /// preview that offers the button (<see cref="HasWeatherButton"/>), not as the game shows it for the pictures export.</summary>
    private PlaceViewModel? WeatherPlace()
        => _hasWeatherButton && !AsTheGameShows && DataContext is PlaceViewModel { WeatherType: WeatherType.Inside or WeatherType.Outside } place ? place : null;

    /// <summary>The weather to play now: the place's form and the button's kind, or null (Clear, or a place without weather).</summary>
    private (string Form, string Kind)? WantedWeather()
        => WeatherPlace() is { } place && Weather != PreviewWeather.Clear ? (place.WeatherType.ToString(), Weather.ToString()) : null;

    /// <summary>Something that decides the weather changed (the button, the place, its Weather): the button shown as it is, and
    /// when the weather played is another one, its colour given to the look and the scene built again with its systems.</summary>
    private void WeatherMayHaveChanged()
    {
        UpdateWeatherButton();
        var want = WantedWeather();
        if (want == _weatherPlayed) return;
        _weatherPlayed = want;
        LookWeather = want;
        QueueRebuild();
        LookAgain();
    }

    /// <summary>The button there for a place with weather, saying the weather it shows - over the placeholder too (a place
    /// whose picture is not there): its weather's loop is heard there, as the beach's is, and the button is what says so and
    /// switches it (Task 9a's review: the loop played while the button was hidden there).</summary>
    private void UpdateWeatherButton()
    {
        bool shown = WeatherPlace() != null;
        var visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        if (_weatherButton.Visibility != visibility)
        {
            _weatherButton.Visibility = visibility;
            // Placed as it is measured (PlaceWeatherButton).
            InvalidateMeasure();
        }
        ShowWeatherOnButton();
    }

    private PreviewWeather? _weatherOnButton;

    /// <summary>The button's words: a sign and the weather's name, the sign in the theme's accent while a weather is on.</summary>
    private void ShowWeatherOnButton()
    {
        var weather = Weather;
        if (_weatherOnButton == weather) return;
        _weatherOnButton = weather;
        switch (weather)
        {
            case PreviewWeather.Rain:
                _weatherIcon.Text = "☂";   // an umbrella
                LocText.Bind(_weatherWord, TextBlock.TextProperty, "preview.place.weather.rain");
                break;
            case PreviewWeather.Snow:
                _weatherIcon.Text = "❄";   // a snowflake
                LocText.Bind(_weatherWord, TextBlock.TextProperty, "preview.place.weather.snow");
                break;
            default:
                _weatherIcon.Text = "☀";   // a sun
                LocText.Bind(_weatherWord, TextBlock.TextProperty, "preview.place.weather.clear");
                break;
        }
        if (weather == PreviewWeather.Clear) _weatherIcon.ClearValue(TextBlock.ForegroundProperty);
        else _weatherIcon.SetResourceReference(TextBlock.ForegroundProperty, Services.ThemeManager.KeyAccentInk);
    }

    // ── Where the button stands ─────────────────────────────────────────

    /// <summary>The room left between the button and the picture's edge, the panel over its side, or the interface above it.</summary>
    private const double WeatherGap = 8;

    /// <summary>
    /// The button at the top right of the part of the picture <paramref name="right"/> leaves (the picture's edge on the page;
    /// over the whole screen, the settings panel over its right side), as high as it goes without covering the game's
    /// interface: under the lowest of the interface's pixels in the screen's top quarter over the columns it spans - the day
    /// and the mood, at the screen's top right. Worked out at the view's own fit (as the interface is drawn there), from
    /// <paramref name="picture"/>, the width the picture is given; called as the control is measured.
    /// </summary>
    private void PlaceWeatherButton(double picture, double right)
    {
        if (_weatherButton.Visibility != Visibility.Visible || picture <= 0) return;
        _weatherButton.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var now = _weatherButton.Margin;
        double width = Math.Max(0, _weatherButton.DesiredSize.Width - now.Left - now.Right);
        double scale = picture / CanvasWidth;
        double x1 = (picture - right) / scale, x0 = x1 - width / scale;
        double top = Math.Max(WeatherGap, InterfaceFloor(x0, x1) * scale + WeatherGap);
        var margin = new Thickness(0, Math.Ceiling(top), right, 0);
        if (Math.Abs(now.Top - margin.Top) > 0.5 || Math.Abs(now.Right - margin.Right) > 0.5 || now.Left != 0 || now.Bottom != 0)
            _weatherButton.Margin = margin;
    }

    /// <summary>The interface drawn over the preview changed (another picture of it): the button is placed again under it.</summary>
    private void InterfaceChanged()
    {
        if (_weatherButton.Visibility == Visibility.Visible) InvalidateMeasure();
    }

    /// <summary>How far down the canvas the game's interface reaches in the screen's top quarter over the canvas's columns
    /// <paramref name="x0"/> to <paramref name="x1"/> (0 when it has nothing there, or none is drawn).</summary>
    private double InterfaceFloor(double x0, double x1)
    {
        if (_overlayImage.Visibility != Visibility.Visible || _overlayImage.Source is not BitmapSource hud || hud.PixelWidth <= 0) return 0;
        var floors = InterfaceFloors(hud);
        double sx = hud.PixelWidth / CanvasWidth;
        int c0 = Math.Clamp((int)Math.Floor(x0 * sx), 0, floors.Length), c1 = Math.Clamp((int)Math.Ceiling(x1 * sx), 0, floors.Length);
        int most = 0;
        for (int c = c0; c < c1; c++) most = Math.Max(most, floors[c]);
        return most * CanvasHeight / hud.PixelHeight;
    }

    /// <summary>A picture of the interface's columns, each as far down as its last pixel in the top quarter that is drawn (alpha
    /// above 16): read once a picture.</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BitmapSource, int[]> _interfaceFloors = new();

    private static int[] InterfaceFloors(BitmapSource hud) => _interfaceFloors.GetValue(hud, picture =>
    {
        int w = picture.PixelWidth, rows = Math.Max(1, picture.PixelHeight / 4);
        var px = new byte[w * rows * 4];
        new FormatConvertedBitmap(picture, PixelFormats.Pbgra32, null, 0).CopyPixels(new Int32Rect(0, 0, w, rows), px, w * 4, 0);
        var floors = new int[w];
        for (int y = 0; y < rows; y++)
            for (int x = 0; x < w; x++)
                if (px[(y * w + x) * 4 + 3] > 16) floors[x] = y + 1;
        return floors;
    });

    // ── Its systems in the scene ────────────────────────────────────────

    /// <summary>The weather's systems of the form and kind, or none when the editor's copy of the game's data is not there to read.</summary>
    private static IReadOnlyList<GameParticleSystem> WeatherSystems(string form, string kind)
    {
        try { return GameParticleSystem.VanillaWeather(form, kind); }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or KeyNotFoundException or Newtonsoft.Json.JsonException)
        {
            return Array.Empty<GameParticleSystem>();
        }
    }

    /// <summary>
    /// The weather's systems into the scene's sort (from RebuildOverlayGos, after the place's own ambience): each at its sorting
    /// order - the outside rain in front of the place's pictures (-1), the inside weather behind them (-13), seen through their
    /// windows - and standing where the game has it from the camera: the canvas's middle, the weather's position from it in the
    /// world's units (their particles are in them: <see cref="GameParticleSystem.InWorldUnits"/>). At the scene's root in the
    /// game, they do not drift with the level. Ties at an order go as the place's own ambience's (an order no weather system
    /// shares with the place's pictures; which of the game's renderers wins a tie is not measured).
    /// </summary>
    private void CollectWeather(List<(int Order, int Tie, UIElement Element)> drawables)
    {
        _weatherLayers.Clear();
        if (_weatherPlayed is { } played)
            foreach (var system in WeatherSystems(played.Form, played.Kind))
            {
                if (system.Weather is not { } from) continue;
                // Seeded by its id: the same drops where they were when the place is built again.
                var layer = new GameParticleLayer(this, system, SeedOf(system.Id))
                {
                    Anchor = new Point(CanvasWidth / 2 + from.X * PixelsPerUnit, CanvasHeight / 2 - from.Y * PixelsPerUnit),
                    Order = system.SortingOrder,
                };
                ReadAsTheGame(layer);
                drawables.Add((system.SortingOrder, AmbientTie, layer));
                _weatherLayers.Add(layer);
            }
        SyncAmbientClock();
    }
}
