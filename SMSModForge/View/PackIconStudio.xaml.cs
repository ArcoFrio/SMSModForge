using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SMSModForge.Localization;
using SMSModForge.Model;
using SMSModForge.Services;

namespace SMSModForge.View;

/// <summary>
/// The pack's icon (2.1.0): a picture chosen and framed - moved, zoomed and
/// turned under a fixed rounded square, beside the row of the main menu it will
/// stand in. It opens in place of the tabs as the mask studio does
/// (<c>MainWindow.OpenPackIconStudio</c>) and changes the pack only when Use icon
/// is pressed: the framing goes into <see cref="ModPack.Icon"/>, so Undo has it,
/// and the save writes the game's picture from it (<see cref="PackIconRender"/>).
/// </summary>
public partial class PackIconStudio : UserControl
{
    /// <summary>The framing square's side on screen at most, in pixels.</summary>
    public const double FrameSide = 240;

    private readonly string _packRoot;
    private readonly bool _hadIcon;
    private readonly Action<PackIconDef?> _apply;

    private PackIconRender.Picture? _picture;
    private System.Windows.Media.Imaging.BitmapSource? _pictureImage;
    private string? _pictureInPack;   // its path in the pack, once kept there
    private string? _pictureFile;     // a picture chosen here and not kept yet
    private double _x, _y, _zoom = 1, _straighten;
    private int _quarters;
    private bool _dirty, _closed, _settingSliders, _dragging;
    private Point _dragFrom;
    private Rect _frame;

    /// <summary>Raised once the studio has closed, whichever way.</summary>
    public event EventHandler? Closed;

    /// <summary>What a test answers to "use the changes?" on closing; null asks the person (Yes, No or Cancel).</summary>
    public Func<MessageBoxResult>? AnswerUnsaved { get; set; }

    /// <summary>The last notice the studio gave, for tests (a notice is not shown under the harness).</summary>
    public string? LastNotice { get; private set; }

    public PackIconStudio(string packRoot, string packName, PackIconDef? icon, Action<PackIconDef?> apply)
    {
        InitializeComponent();
        _packRoot = packRoot;
        _apply = apply;
        SubtitleText.Text = Loc.F("packIcon.subtitle", "name", packName);
        RowName.Text = packName;

        if (icon != null && !string.IsNullOrWhiteSpace(icon.Picture))
        {
            var picture = PackIconRender.Load(Path.Combine(packRoot, icon.Picture.Replace('/', Path.DirectorySeparatorChar)));
            if (picture != null)
            {
                SetPicture(picture);
                _pictureInPack = icon.Picture;
                _x = icon.X; _y = icon.Y;
                _zoom = icon.Zoom > 0 && double.IsFinite(icon.Zoom) ? icon.Zoom : 1;
                double rotation = double.IsFinite(icon.Rotation) ? icon.Rotation : 0;
                _quarters = (int)Math.Round(rotation / 90);
                _straighten = rotation - _quarters * 90;
                _quarters = ((_quarters % 4) + 4) % 4;
            }
            _hadIcon = true;
        }
        Loaded += (_, _) => { Refresh(); Keyboard.Focus(this); };
        Refresh();
    }

    /// <summary>Whether a picture is being framed.</summary>
    public bool HasPicture => _picture != null;

    /// <summary>Whether something was changed that Use icon would give the pack.</summary>
    public bool IsDirty => _dirty;

    /// <summary>The turn, in degrees clockwise: quarter turns and the straightening on top.</summary>
    private double Rotation
    {
        get
        {
            double r = _quarters * 90 + _straighten;
            while (r > 180) r -= 360;
            while (r <= -180) r += 360;
            return r;
        }
    }

    /// <summary>The framing as it stands; its picture is the one kept in the pack, or empty until Use icon keeps it.</summary>
    public PackIconDef? Framing => _picture == null ? null : new PackIconDef
    {
        Picture = _pictureInPack ?? "",
        X = _x, Y = _y, Zoom = _zoom, Rotation = Rotation,
    };

    // ── Choosing the picture ──

    private void Choose_Click(object sender, RoutedEventArgs e)
    {
        if (Services.TestMode.Active) return;
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = Loc.T("packIcon.choose.title"),
            Filter = Loc.T("packIcon.filter") + "|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.webp",
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) UsePicture(dialog.FileName);
    }

    private void FrameArea_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void FrameArea_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0) UsePicture(files[0]);
        e.Handled = true;
    }

    /// <summary>
    /// Frame this file's picture, filling the square upright - what choosing a
    /// picture or dropping one does. False, with a notice, when it is not one.
    /// </summary>
    public bool UsePicture(string file)
    {
        var picture = File.Exists(file) ? PackIconRender.Load(file) : null;
        if (picture == null)
        {
            Notify(Loc.T("packIcon.notPicture"));
            return false;
        }
        SetPicture(PackIconRender.Shrunk(picture));
        _pictureFile = file;
        _pictureInPack = null;
        _x = _y = 0; _zoom = 1; _quarters = 0; _straighten = 0;
        _dirty = true;
        Refresh();
        return true;
    }

    private void SetPicture(PackIconRender.Picture picture)
    {
        _picture = picture;
        _pictureImage = System.Windows.Media.Imaging.BitmapSource.Create(picture.Width, picture.Height, 96, 96,
            PixelFormats.Pbgra32, null, picture.Pixels, picture.Width * 4);
        _pictureImage.Freeze();
        WholePicture.Source = _pictureImage;
    }

    // ── Framing ──

    /// <summary>Zoom to this, keeping what is at the middle of the square there.</summary>
    public void SetZoom(double zoom)
    {
        if (_picture == null || !double.IsFinite(zoom)) return;
        zoom = Math.Clamp(zoom, Math.Pow(2, ZoomSlider.Minimum), Math.Pow(2, ZoomSlider.Maximum));
        if (Math.Abs(zoom - _zoom) < 1e-9) return;
        _x *= zoom / _zoom; _y *= zoom / _zoom;
        _zoom = zoom;
        Changed();
    }

    /// <summary>Move the picture by this much of the square's side.</summary>
    public void MoveBy(double dx, double dy)
    {
        if (_picture == null) return;
        _x += dx; _y += dy;
        Changed();
    }

    /// <summary>Turn a quarter: clockwise when positive.</summary>
    public void Turn(int quarters)
    {
        if (_picture == null) return;
        _quarters = (((_quarters + quarters) % 4) + 4) % 4;
        Changed();
    }

    /// <summary>Straighten by this many degrees on top of the quarter turns (-45 to 45).</summary>
    public void SetStraighten(double degrees)
    {
        if (_picture == null || !double.IsFinite(degrees)) return;
        _straighten = Math.Clamp(degrees, StraightenSlider.Minimum, StraightenSlider.Maximum);
        Changed();
    }

    private void Fill_Click(object sender, RoutedEventArgs e)
    {
        if (_picture == null) return;
        _x = _y = 0; _zoom = 1;
        Changed();
    }

    private void Whole_Click(object sender, RoutedEventArgs e)
    {
        if (_picture == null) return;
        _x = _y = 0; _zoom = PackIconRender.WholeZoom(_picture);
        Changed();
    }

    private void TurnLeft_Click(object sender, RoutedEventArgs e) => Turn(-1);
    private void TurnRight_Click(object sender, RoutedEventArgs e) => Turn(1);

    private void Upright_Click(object sender, RoutedEventArgs e)
    {
        if (_picture == null) return;
        _quarters = 0; _straighten = 0;
        Changed();
    }

    private void ZoomSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_settingSliders) SetZoom(Math.Pow(2, e.NewValue));
    }

    private void StraightenSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_settingSliders) SetStraighten(e.NewValue);
    }

    private void FrameArea_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_picture == null) return;
        _dragging = true;
        _dragFrom = e.GetPosition(FrameArea);
        FrameArea.CaptureMouse();
        e.Handled = true;
    }

    private void FrameArea_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragging || _frame.Width <= 0) return;
        var at = e.GetPosition(FrameArea);
        MoveBy((at.X - _dragFrom.X) / _frame.Width, (at.Y - _dragFrom.Y) / _frame.Width);
        _dragFrom = at;
    }

    private void FrameArea_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        FrameArea.ReleaseMouseCapture();
        e.Handled = true;
    }

    private void FrameArea_LostCapture(object sender, MouseEventArgs e) => _dragging = false;

    private void FrameArea_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_picture == null) return;
        double notches = e.Delta / 120.0;
        if ((Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift) SetStraighten(_straighten + notches);
        else SetZoom(_zoom * Math.Pow(1.1, notches));
        e.Handled = true;
    }

    private void Changed()
    {
        _dirty = true;
        Refresh();
    }

    // ── Drawing ──

    private void FrameArea_SizeChanged(object sender, SizeChangedEventArgs e) => Refresh();

    /// <summary>Lay out the square, the picture under it and both previews from the framing.</summary>
    private void Refresh()
    {
        bool has = _picture != null;
        EmptyState.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
        HintText.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        FramingControls.IsEnabled = has;
        ApplyButton.IsEnabled = has;
        RemoveButton.IsEnabled = _hadIcon;
        WholePicture.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        FrameOutline.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        FrameArea.Cursor = has ? Cursors.SizeAll : Cursors.Arrow;

        _settingSliders = true;
        ZoomSlider.Value = Math.Log2(_zoom);
        StraightenSlider.Value = _straighten;
        _settingSliders = false;

        double w = FrameArea.ActualWidth, h = FrameArea.ActualHeight;
        double side = Math.Max(64, Math.Min(FrameSide, Math.Min(w, h) - 64));
        _frame = new Rect((w - side) / 2, (h - side) / 2, side, side);
        double radius = side * Shared.PackIcon.CornerRadius;
        Canvas.SetLeft(FrameOutline, _frame.X); Canvas.SetTop(FrameOutline, _frame.Y);
        FrameOutline.Width = side; FrameOutline.Height = side;
        FrameOutline.CornerRadius = new CornerRadius(radius);
        Dimming.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        Dimming.Data = new CombinedGeometry(GeometryCombineMode.Exclude,
            new RectangleGeometry(new Rect(0, 0, Math.Max(0, w), Math.Max(0, h))),
            new RectangleGeometry(_frame, radius, radius));

        if (_picture == null)
        {
            BigIcon.Source = null; RowIcon.Source = null;
            return;
        }

        // The picture as the renderer frames it: its shorter side spans the square at zoom 1, turned about its
        // middle, which sits at the square's middle moved by X and Y.
        double scale = _zoom * side / Math.Min(_picture.Width, _picture.Height);
        WholePicture.Width = _picture.Width * scale;
        WholePicture.Height = _picture.Height * scale;
        Canvas.SetLeft(WholePicture, 0); Canvas.SetTop(WholePicture, 0);
        var place = new TransformGroup();
        place.Children.Add(new TranslateTransform(-WholePicture.Width / 2, -WholePicture.Height / 2));
        place.Children.Add(new RotateTransform(Rotation));
        place.Children.Add(new TranslateTransform(_frame.X + side / 2 + _x * side, _frame.Y + side / 2 + _y * side));
        WholePicture.RenderTransform = place;

        var icon = PackIconRender.ToBitmap(PackIconRender.Render(_picture, Framing!));
        BigIcon.Source = icon;
        RowIcon.Source = icon;
    }

    // ── Leaving ──

    private void Apply_Click(object sender, RoutedEventArgs e) => Apply();

    /// <summary>
    /// Give the pack the framing - keeping a newly chosen picture in its folder
    /// first - and close. False when the picture could not be kept.
    /// </summary>
    public bool Apply()
    {
        if (_closed) return true;
        if (_picture == null) { Close(); return true; }
        if (_pictureFile != null)
        {
            var kept = PackIconRender.Keep(_pictureFile, _packRoot);
            if (kept == null) { Notify(Loc.T("packIcon.notPicture")); return false; }
            _pictureInPack = kept;
            _pictureFile = null;
        }
        if (_dirty) _apply(Framing);
        _dirty = false;
        Close();
        return true;
    }

    private void Remove_Click(object sender, RoutedEventArgs e) => Remove();

    /// <summary>Take the pack's icon away and close; Undo brings it back.</summary>
    public void Remove()
    {
        if (_closed) return;
        _apply(null);
        _dirty = false;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => TryClose();

    private void Studio_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Handled || e.Key != Key.Escape || _dragging) return;
        TryClose();
        e.Handled = true;
    }

    /// <summary>
    /// Close, asking first when there are changes: Yes gives them to the pack,
    /// No drops them, Cancel stays. False when the studio stays open.
    /// </summary>
    public bool TryClose()
    {
        if (_closed) return true;
        if (_dragging) FrameArea.ReleaseMouseCapture();
        if (_dirty)
        {
            var answer = AnswerUnsaved?.Invoke()
                         ?? (Services.TestMode.Active
                             ? MessageBoxResult.No
                             : MessageBox.Show(Window.GetWindow(this)!, Loc.T("packIcon.leave"), Loc.T("packIcon.title"),
                                               MessageBoxButton.YesNoCancel, MessageBoxImage.Question));
            if (answer == MessageBoxResult.Cancel) return false;
            if (answer == MessageBoxResult.Yes) return Apply();
        }
        Close();
        return true;
    }

    private void Close()
    {
        if (_closed) return;
        _closed = true;
        Closed?.Invoke(this, EventArgs.Empty);
    }

    private void Notify(string message)
    {
        LastNotice = message;
        if (!Services.TestMode.Active)
            MessageBox.Show(Window.GetWindow(this)!, message, Loc.T("packIcon.title"), MessageBoxButton.OK, MessageBoxImage.Information);
    }
}
