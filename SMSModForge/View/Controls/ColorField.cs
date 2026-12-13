using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using SMSModForge.Localization;
using SMSModForge.ViewModel;

namespace SMSModForge.View.Controls;

/// <summary>
/// A colour that may be left alone (2.0.0): a square of what is seen, a box to write it in, the button that opens the
/// wheel, and the way back to the game's own. Empty is "the game's", which the box says in grey and the square shows
/// (<see cref="Games"/>).
/// </summary>
public sealed class ColorField : StackPanel
{
    public static readonly DependencyProperty ColorProperty = DependencyProperty.Register(
        nameof(Color), typeof(string), typeof(ColorField),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((ColorField)d).ShowIt())
        { DefaultUpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });

    /// <summary>"#RRGGBB", or empty for the game's.</summary>
    public string Color { get => (string)GetValue(ColorProperty); set => SetValue(ColorProperty, value); }

    public static readonly DependencyProperty GamesProperty = DependencyProperty.Register(
        nameof(Games), typeof(string), typeof(ColorField), new PropertyMetadata("#FFFFFF", (d, _) => ((ColorField)d).ShowIt()));

    /// <summary>What the game has there.</summary>
    public string Games { get => (string)GetValue(GamesProperty); set => SetValue(GamesProperty, value); }

    public static readonly DependencyProperty StartsProperty = DependencyProperty.Register(
        nameof(Starts), typeof(string), typeof(ColorField), new PropertyMetadata(null, (d, e) => ((ColorField)d).StartWith((string?)e.NewValue)));

    /// <summary>For a colour of the pack's own rather than one of the game's: what it starts as, which the way back puts
    /// there again.</summary>
    public string? Starts { get => (string?)GetValue(StartsProperty); set => SetValue(StartsProperty, value); }

    private void StartWith(string? colour)
    {
        if (string.IsNullOrEmpty(colour)) return;
        BindingOperations.ClearBinding(_box, EmptyNote.TextProperty);
        _box.ClearValue(EmptyNote.TextProperty);
        BindingOperations.ClearBinding(_back, DefaultButton.ShownAsProperty);
        _back.ClearValue(DefaultButton.ShownAsProperty);
        _back.Default = colour;
        Games = colour;
    }

    private readonly Border _square = new() { Width = 18, Height = 18, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
    private readonly TextBox _box = new() { Width = 90, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _pick = new() { Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly DefaultButton _back = new() { EmptyIsDefault = true };

    public ColorField()
    {
        Orientation = Orientation.Horizontal;
        _square.SetResourceReference(Border.BorderBrushProperty, "Theme.Border");
        LocText.Bind(_pick, ContentControl.ContentProperty, "colorField.pick");
        LocText.Bind(_pick, ToolTipProperty, "colorField.pick.tip");
        _box.SetBinding(TextBox.TextProperty, new Binding(nameof(Color)) { Source = this, Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        _box.SetBinding(ToolTipProperty, new Binding(nameof(ToolTip)) { Source = this });
        LocText.Bind(_box, EmptyNote.TextProperty, "colorField.games");
        _back.SetBinding(DefaultButton.ValueProperty, new Binding(nameof(Color)) { Source = this, Mode = BindingMode.TwoWay });
        LocText.Bind(_back, DefaultButton.ShownAsProperty, "colorField.games");
        _pick.Click += (_, _) => Pick();
        Children.Add(_square);
        Children.Add(_box);
        Children.Add(_pick);
        Children.Add(_back);
        ShowIt();
    }

    private void ShowIt()
    {
        var shown = EffectPreview.ParseColour(Color);
        _square.Background = new SolidColorBrush(shown ?? EffectPreview.ParseColour(Games) ?? Colors.White);
        // Written so that it is no colour: red, as a number that is none.
        if (shown == null && !string.IsNullOrWhiteSpace(Color) && !Color.TrimStart().StartsWith('$')) _box.SetResourceReference(Control.ForegroundProperty, "Theme.Danger");
        else _box.ClearValue(Control.ForegroundProperty);
    }

    private void Pick()
    {
        var window = Window.GetWindow(this);
        if (window == null || ColorPickerWindow.Pick(window, string.IsNullOrWhiteSpace(Color) ? Games : Color) is not { } picked) return;
        // These colours have no see-through to them: a picked one is kept without it.
        void Put() => Color = picked.Length == 9 ? picked[..7] : picked;
        if (window.DataContext is MainViewModel vm) vm.EditWithUndo(Put);
        else Put();
    }
}
