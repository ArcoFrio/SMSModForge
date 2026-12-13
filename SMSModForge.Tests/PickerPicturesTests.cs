using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SMSModForge.Model;
using SMSModForge.Services;
using SMSModForge.View;
using SMSModForge.View.Controls;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>
/// The pictures on an action's and a condition's row (2.0.0): beside each level, object and NPC in their lists, the one
/// under Animate's target, and the box beside Animate and Camera controls that does what the fields say. With
/// SMSMODFORGE_ROW_SHOTS set to a folder it keeps pictures there.
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class PickerPicturesTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-pickers-" + Guid.NewGuid().ToString("N"));

    public PickerPicturesTests(ITestOutputHelper o) { _out = o; Directory.CreateDirectory(Path.Combine(_dir, "art")); }
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        int n = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var deeper in Descendants<T>(child)) yield return deeper;
        }
    }

    private static NodeActionDef Act(string type, params string[] pairs)
    {
        var a = new NodeActionDef { Type = type };
        for (int i = 0; i < pairs.Length; i += 2) a.Params[pairs[i]] = pairs[i + 1];
        return a;
    }

    private void Art(string name, Color colour, int wide, int high)
    {
        var pixels = Enumerable.Repeat(new[] { colour.B, colour.G, colour.R, (byte)255 }, wide * high).SelectMany(p => p).ToArray();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(wide, high, 96, 96, PixelFormats.Bgra32, null, pixels, wide * 4)));
        using var file = File.Create(Path.Combine(_dir, "art", name));
        encoder.Save(file);
    }

    private ModPack Pack()
    {
        Art("lamp.png", Colors.Lime, 400, 500);
        Art("back.png", Colors.Blue, 1920, 1080);
        var pack = PackRepository.CreateEmpty("pickers.pack");
        var place = new PlaceDef { Key = "lighthouse", DisplayName = "The Lighthouse", BaseSprite = "art/back.png" };
        place.GameObjects.Add(new GameObjectDef { Name = "Lamp", Sprite = "art/lamp.png" });
        place.GameObjects.Add(new GameObjectDef { Name = "Holder" });
        pack.Places.Add(place);
        var rule = new UpdateRuleDef { Key = "evening" };
        rule.Actions.Add(Act(NodeActionTypes.Animate, "kind", "GameObjects", "overlayLevel", "place:lighthouse", "target", "Lamp", "animation", "grow", "percent", "140"));
        rule.Actions.Add(Act(NodeActionTypes.CameraControls, "move", "zoom", "percent", "150"));
        rule.Actions.Add(Act(NodeActionTypes.Wait, "seconds", "2"));
        pack.IntegrationRules.Add(rule);
        return pack;
    }

    private static Color Middle(ImageSource? picture) => Part(picture, 0.5);

    private static Color Part(ImageSource? picture, double across)
    {
        var bitmap = new FormatConvertedBitmap((BitmapSource)picture!, PixelFormats.Bgra32, null, 0);
        var one = new byte[4];
        bitmap.CopyPixels(new Int32Rect((int)(bitmap.PixelWidth * across), bitmap.PixelHeight / 2, 1, 1), one, 4, 0);
        return Color.FromArgb(one[3], one[2], one[1], one[0]);
    }

    private static void Settle(Func<bool> until)
    {
        for (int i = 0; i < 400 && !until(); i++) { WindowHarness.Pump(); WindowHarness.Idle(); System.Threading.Thread.Sleep(10); }
    }

    private static void Page(Window window, MainViewModel vm)
    {
        ((TabControl)window.FindName("MainTabs")).SelectedIndex = MainTab.Integration;
        vm.SelectedIntegrationRule = vm.IntegrationRules.Single();
        WindowHarness.Pump();
        WindowHarness.Idle();
    }

    [Fact]
    public void The_lists_of_levels_and_objects_show_each_ones_picture()
    {
        WindowHarness.Run(window =>
        {
            PackRepository.Save(Pack(), _dir);
            var vm = (MainViewModel)window.DataContext;
            vm.OpenPackFromPath(_dir);
            Page(window, vm);
            var row = vm.SelectedIntegrationRule!.Actions[0];
            var boxes = Descendants<ComboBox>(window).Where(c => ReferenceEquals(c.DataContext, row) && c.IsVisible).ToList();

            (OptionPicture Picture, double Text) Row(ComboBox box, string starts)
            {
                var item = Assert.Single(Items(box), i => (i.Content as NavigatorTargetOption)?.DisplayLabel.StartsWith(starts) ?? (i.Content as string) == starts);
                var words = Descendants<TextBlock>(item).First(t => t.Text.StartsWith(starts));
                return (Descendants<OptionPicture>(item).Single(), words.TranslatePoint(new Point(), item).X);
            }
            IEnumerable<ComboBoxItem> Items(ComboBox box) => Descendants<ComboBoxItem>(((Popup)box.Template.FindName("PART_Popup", box)).Child);

            // ── An object of the level: its picture, and the same room kept for one that has none ──
            var objects = boxes.Single(b => b.Text == "Lamp");
            objects.IsDropDownOpen = true;
            WindowHarness.Pump();
            WindowHarness.Idle();
            // All of it: what the box holds is the choice, not a search (it opened on the lamp alone).
            var shown = Items(objects).Where(i => i.IsVisible && i.ActualHeight > 0).Select(i => i.Content as string).ToList();
            Assert.Contains("Holder", shown);
            Assert.Equal(objects.Items.Count, shown.Count);
            var lamp = Row(objects, "Lamp");
            Settle(() => lamp.Picture.Picture != null);
            Assert.Equal(Colors.Lime, Middle(lamp.Picture.Picture));
            Assert.True(lamp.Picture.ActualHeight >= 30 && lamp.Picture.IsVisible);
            var holder = Row(objects, "Holder");
            Assert.Null(holder.Picture.Picture);
            Assert.Equal(lamp.Text, holder.Text, 1);
            Keep(((Popup)objects.Template.FindName("PART_Popup", objects)).Child, "list-objects");
            objects.IsDropDownOpen = false;

            // ── A level: the place as it looks, drawn once however often it is asked for ──
            var levels = boxes.Single(b => b.Text == "place:lighthouse");
            int drawn = LevelThumbs.DrawnCount;
            levels.IsDropDownOpen = true;
            WindowHarness.Pump();
            Settle(() => Items(levels).Any(i => Descendants<OptionPicture>(i).Any(p => p.Picture != null)));
            var ours = Items(levels).Single(i => (i.Content as NavigatorTargetOption)?.Token == "place:lighthouse");
            ours.BringIntoView();
            Settle(() => Descendants<OptionPicture>(ours).Single().Picture != null);
            var seen = Descendants<OptionPicture>(ours).Single();
            // As it looks on arrival: its back picture, with the lamp in the middle of it.
            Assert.True(Part(seen.Picture, 0.1) is { B: > 150, G: < 60 } && Middle(seen.Picture) is { G: > 150, B: < 60 }, Part(seen.Picture, 0.1) + " " + Middle(seen.Picture));
            Assert.True(seen.ActualWidth > seen.ActualHeight * 1.5);
            Settle(() => false);
            Keep(((Popup)levels.Template.FindName("PART_Popup", levels)).Child, "list-levels");
            _out.WriteLine($"{Items(levels).Count()} levels, {LevelThumbs.DrawnCount - drawn} drawn");
            levels.IsDropDownOpen = false;
            WindowHarness.Pump();
            drawn = LevelThumbs.DrawnCount;
            levels.IsDropDownOpen = true;
            WindowHarness.Pump(); WindowHarness.Idle();
            levels.IsDropDownOpen = false;
            Assert.Equal(drawn, LevelThumbs.DrawnCount);

            // ── The closed box says what it said, with no picture in it ──
            Assert.Equal("place:lighthouse", levels.Text);
            Assert.DoesNotContain(Descendants<OptionPicture>(levels), p => p.IsVisible);

            // ── Animate shows its target under it, as Set active does; one with no picture shows none ──
            ArtThumb? Target() => Descendants<ArtThumb>(window).FirstOrDefault(t => ReferenceEquals(t.DataContext, row) && t.IsVisible && t.Sprite.Length > 0);
            Assert.Equal("art/lamp.png", Target()?.Sprite);
            row.GoTarget = "Holder";
            WindowHarness.Pump(); WindowHarness.Idle();
            Assert.Null(Target());
        });
    }

    [Fact]
    public void The_long_list_of_the_games_levels_opens_at_once_and_draws_only_the_rows_in_sight()
    {
        WindowHarness.Run(window =>
        {
            var pack = Pack();
            pack.IntegrationRules[0].Conditions.Add(new NodeConditionDef { Type = NodeConditionTypes.LevelActive, Params = { ["level"] = "vanilla:14_Beach" } });
            PackRepository.Save(pack, _dir);
            var vm = (MainViewModel)window.DataContext;
            vm.OpenPackFromPath(_dir);
            Page(window, vm);
            var row = vm.SelectedIntegrationRule!.Conditions[0].ParamRows.Single(r => r.Key == "level");
            var box = Descendants<ComboBox>(window).Single(c => ReferenceEquals(c.DataContext, row) && c.IsVisible);
            Assert.True(box.Items.Count > 100);

            int drawn = LevelThumbs.DrawnCount;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            box.IsDropDownOpen = true;
            WindowHarness.Pump();
            long opened = clock.ElapsedMilliseconds;
            var popup = (FrameworkElement)((Popup)box.Template.FindName("PART_Popup", box)).Child;
            var list = Descendants<ScrollViewer>(popup).First();
            // The rows in sight, measured on the list: a list makes all of its rows as it opens.
            List<OptionPicture> Rows() => Descendants<OptionPicture>(popup).Where(p => p.IsVisible
                && p.TranslatePoint(new Point(0, p.ActualHeight), list).Y > 0 && p.TranslatePoint(new Point(), list).Y < list.ActualHeight).ToList();
            Settle(() => Rows() is { Count: > 0 } all && all.All(p => p.Picture != null));
            int rows = Rows().Count, pictures = LevelThumbs.DrawnCount - drawn;
            _out.WriteLine($"{box.Items.Count} levels: open in {opened} ms, {rows} rows in sight, {pictures} pictures drawn in {clock.ElapsedMilliseconds - opened} ms");
            Keep(popup, "list-game-levels");
            Assert.InRange(rows, 5, 30);
            Assert.True(pictures <= rows + 2, $"{pictures} drawn for {rows} rows");
            Assert.All(Rows(), p => Assert.NotNull(p.Picture));
            // Different places look different: not one picture for all of them.
            Assert.True(Rows().Select(p => Part(p.Picture, 0.3)).Distinct().Count() > rows / 2);

            // Scrolled to its end, past a hundred others: those at the end come, the ones on the way do not.
            drawn = LevelThumbs.DrawnCount;
            list.ScrollToEnd();
            WindowHarness.Pump();
            Settle(() => Rows().All(p => p.Picture != null));
            Assert.All(Rows(), p => Assert.NotNull(p.Picture));
            Assert.InRange(LevelThumbs.DrawnCount - drawn, 3, Rows().Count + 2);
            box.IsDropDownOpen = false;
        });
    }

    [Fact]
    public void A_box_beside_the_fields_does_what_they_say_and_is_seen_in_every_look()
    {
        WindowHarness.Run(window =>
        {
            PackRepository.Save(Pack(), _dir);
            var vm = (MainViewModel)window.DataContext;
            vm.OpenPackFromPath(_dir);
            Page(window, vm);
            var rows = vm.SelectedIntegrationRule!.Actions;

            MovePreview Of(object row) => Assert.Single(Descendants<MovePreview>(window), p => ReferenceEquals(p.DataContext, row));
            var animate = Of(rows[0]);
            var camera = Of(rows[1]);
            Assert.True(animate.IsVisible && camera.IsVisible);
            Assert.False(Of(rows[2]).IsVisible);   // a wait has nothing to show

            // ── To the right of every field, near the top, taking no room from a row without one ──
            double Right(object row) => Descendants<ComboBox>(window).Where(c => ReferenceEquals(c.DataContext, row) && c.IsVisible && Grid.GetColumn(c) == 1)
                                                                     .Max(c => c.TranslatePoint(new Point(c.ActualWidth, 0), window).X);
            Assert.True(animate.TranslatePoint(new Point(), window).X > Right(rows[0]));

            // ── The fields changed: it does the new thing. The same fields said again: it goes on undisturbed ──
            var was = animate.Show;
            rows[0].SetParam("percent", "60");
            WindowHarness.Pump(); WindowHarness.Idle();
            Assert.NotSame(was, animate.Show);
            was = animate.Show;
            rows[0].IsOpen = true;
            rows[0].SetParam("percent", "60");
            WindowHarness.Pump(); WindowHarness.Idle();
            Assert.Same(was, animate.Show);

            // ── In every look: the box's outline stands out from what it is drawn on, measured on the picture itself ──
            // (The window itself in each look takes minutes: these are the same two with each look's colours over them.)
            var sheet = new WrapPanel { Width = 4 * 190 };
            double worst = 99;
            foreach (var theme in ThemeManager.All)
                foreach (var row in new[] { rows[0], rows[1] })
                {
                    var preview = new MovePreview { DataContext = row };
                    var on = new Border { Child = preview, Padding = new Thickness(4) };
                    ThemeManager.PutColours(on.Resources, theme);
                    on.SetResourceReference(Border.BackgroundProperty, "Theme.Surface");
                    sheet.Children.Add(on);
                }
            sheet.Measure(new Size(sheet.Width, double.PositiveInfinity));
            sheet.Arrange(new Rect(sheet.DesiredSize));
            sheet.UpdateLayout();
            foreach (Border on in sheet.Children)
            {
                var picture = Drawn((FrameworkElement)on.Child);
                int y = picture.PixelHeight / 2;
                var paper = At(picture, 8, y);
                // Round the box: from its left side to its right one, as it stands at this moment.
                double best = Enumerable.Range(45, 70).Max(x => ThemeManager.Contrast(At(picture, x, y), paper));
                Assert.True(best >= 4.5, $"{best:0.0}");
                worst = Math.Min(worst, best);
                // The control: left of the box, where nothing is drawn, nothing stands out.
                Assert.True(Enumerable.Range(4, 30).Max(x => ThemeManager.Contrast(At(picture, x, y), paper)) < 1.5);
            }
            _out.WriteLine($"{ThemeManager.All.Count} looks, the box at least {worst:0.0} to 1 in each");
            Keep(sheet, "move-looks");
            Keep(animate, "move-animate");
            Keep(camera, "move-camera");

            // ── By itself, over and over, while it can be seen: not folded away, nor scrolled out of sight ──
            bool Moves(MovePreview p)
            {
                var places = new HashSet<string>();
                var clock = System.Diagnostics.Stopwatch.StartNew();
                while (clock.ElapsedMilliseconds < 3500) { WindowHarness.Pump(); System.Threading.Thread.Sleep(15); places.Add(p.Show!.OfBox + " " + p.Show.Picture); }
                return places.Count > 10;
            }
            Assert.False(Moves(animate));   // the control: the suite has the editor's movements off
            Motion.ForTests = true;
            try
            {
                rows[0].IsOpen = false; WindowHarness.Pump(); rows[0].IsOpen = true; WindowHarness.Pump();
                animate.BringIntoView(); WindowHarness.Pump();
                Assert.True(Moves(animate), "It stands still.");
                rows[0].IsOpen = false; WindowHarness.Pump();
                Assert.False(Moves(animate), "It goes on folded away.");
                rows[0].IsOpen = true; WindowHarness.Pump();
                DependencyObject? up = animate;
                while (up is not ScrollViewer) up = VisualTreeHelper.GetParent(up!);
                ((ScrollViewer)up).ScrollToTop(); WindowHarness.Pump();
                double at = animate.TranslatePoint(new Point(), (ScrollViewer)up).Y;
                window.Height = Math.Max(window.MinHeight, at - 60); WindowHarness.Pump(); WindowHarness.Idle();
                if (animate.TranslatePoint(new Point(), (ScrollViewer)up).Y > ((ScrollViewer)up).ViewportHeight)
                {
                    _out.WriteLine("scrolled out of sight too");
                    Assert.False(Moves(animate), "It goes on out of sight.");
                }
            }
            finally { Motion.ForTests = false; }

            // ── Narrow, it goes under the fields instead of squeezing them ──
            var panel = Descendants<FieldsWithPreview>(window).Single(p => ReferenceEquals(p.DataContext, rows[0]));
            var page = (FrameworkElement)VisualTreeHelper.GetParent(panel);
            page.Width = 400;
            WindowHarness.Pump(); WindowHarness.Idle();
            Assert.True(animate.TranslatePoint(new Point(), panel).X < 20);
            Assert.True(animate.TranslatePoint(new Point(), panel).Y >= ((FrameworkElement)panel.Children[0]).ActualHeight - 1);
            page.ClearValue(FrameworkElement.WidthProperty);
            WindowHarness.Pump(); WindowHarness.Idle();
            Assert.True(animate.TranslatePoint(new Point(), panel).X > 300);
            Keep(window, "move-rows");
        });
    }

    private static BitmapSource Drawn(FrameworkElement what)
    {
        var picture = new RenderTargetBitmap((int)Math.Ceiling(what.ActualWidth), (int)Math.Ceiling(what.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) dc.DrawRectangle(new VisualBrush(what) { Stretch = Stretch.None }, null, new Rect(0, 0, what.ActualWidth, what.ActualHeight));
        picture.Render(visual);
        return picture;
    }

    private static Color At(BitmapSource picture, int x, int y)
    {
        var one = new byte[4];
        picture.CopyPixels(new Int32Rect(x, y, 1, 1), one, 4, 0);
        return Color.FromRgb(one[2], one[1], one[0]);
    }

    private static void Keep(Visual what, string name)
    {
        if (Environment.GetEnvironmentVariable("SMSMODFORGE_ROW_SHOTS") is not { Length: > 0 } folder || what is not FrameworkElement it) return;
        Directory.CreateDirectory(folder);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(Drawn(it)));
        using var file = File.Create(Path.Combine(folder, (Environment.GetEnvironmentVariable("SMSMODFORGE_TEST_THEME") ?? "Light") + "-" + name + ".png"));
        encoder.Save(file);
    }
}
