using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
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
/// Arco's visual round 1 (2.0.0), measured on the window as drawn, in both looks: the rows' pictures as strips at their
/// own shape (P1, N1), the Default buttons and what an empty box means (N4), the records' own buttons after their
/// words (G8), the red X that deletes (G9), and the rail's names and counts (G1, G2).
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class VisualRoundOneTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-round1-" + Guid.NewGuid().ToString("N"));

    public VisualRoundOneTests(ITestOutputHelper o)
    {
        _out = o;
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    // ── Helpers ────────────────────────────────────────────────────────────────────────────────────────────────────

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var inner in Descendants<T>(child)) yield return inner;
        }
    }

    private static void Settle(Window window) { WindowHarness.Pump(); window.UpdateLayout(); WindowHarness.Pump(); }

    private static void InLook(string theme, Action body)
    {
        var was = ThemeManager.Current;
        try
        {
            ThemeManager.Apply(ThemeManager.All.First(t => t.Name == theme));
            body();
        }
        finally { ThemeManager.Apply(was); }
    }

    /// <summary>The element as drawn, BGRA.</summary>
    private static (byte[] Pixels, int W, int H) Shot(FrameworkElement e)
    {
        int w = (int)Math.Ceiling(e.ActualWidth), h = (int)Math.Ceiling(e.ActualHeight);
        Assert.True(w > 0 && h > 0, $"{e.GetType().Name} is not drawn ({w}x{h})");
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
            // The element's own box, at its own scale: whatever of it overflows (a badge over its tab's top, a glow)
            // stretched the whole picture into the box instead, and nothing measured was where it was drawn.
            dc.DrawRectangle(new VisualBrush(e) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, w, h) },
                             null, new Rect(0, 0, w, h));
        var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var pixels = new byte[w * h * 4];
        bitmap.CopyPixels(pixels, w * 4, 0);
        return (pixels, w, h);
    }

    /// <summary>The mean colour of a part of a shot (red, green, blue).</summary>
    private static (double R, double G, double B) Mean((byte[] Pixels, int W, int H) shot, int x0, int x1)
    {
        double r = 0, g = 0, b = 0;
        int n = 0;
        for (int y = 0; y < shot.H; y++)
            for (int x = Math.Max(0, x0); x < Math.Min(shot.W, x1); x++)
            {
                int i = (y * shot.W + x) * 4;
                b += shot.Pixels[i]; g += shot.Pixels[i + 1]; r += shot.Pixels[i + 2]; n++;
            }
        Assert.True(n > 0, "nothing to measure");
        return (r / n, g / n, b / n);
    }

    private void Png(string name, int w, int h, Func<int, int, Color> at)
    {
        var pixels = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var c = at(x, y);
                int i = (y * w + x) * 4;
                pixels[i] = c.B; pixels[i + 1] = c.G; pixels[i + 2] = c.R; pixels[i + 3] = c.A;
            }
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4)));
        Directory.CreateDirectory(Path.Combine(_dir, "Art"));
        using var file = File.Create(Path.Combine(_dir, "Art", name));
        encoder.Save(file);
    }

    private static readonly Color Red = Color.FromRgb(220, 30, 30), Blue = Color.FromRgb(30, 30, 220);

    /// <summary>A row of a tree and the strip it is drawn on.</summary>
    private static (TreeViewItem Row, FrameworkElement Strip) Row(Window window, string tree, Func<object, bool> record)
    {
        window.UpdateLayout();
        var row = Descendants<TreeViewItem>((TreeView)window.FindName(tree)).Single(i => i.DataContext is UnitLeafNode leaf && record(leaf.Item));
        return (row, (FrameworkElement)row.Template.FindName("Bd", row));
    }

    /// <summary>Where the row's picture is drawn whole: the half of its strip the fade has reached, in the strip's
    /// coordinates.</summary>
    private static (int X0, int X1) WholePart(TreeViewItem row, FrameworkElement strip)
    {
        var art = (FrameworkElement)row.Template.FindName("art", row);
        double left = art.TranslatePoint(new Point(0, 0), strip).X;
        return ((int)Math.Ceiling(left + art.ActualWidth / 2) + 1, (int)Math.Floor(left + art.ActualWidth) - 1);
    }

    // ── P1: a place's picture, a strip at its own shape ────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("Light")]
    [InlineData("Neon")]
    public void APlacesPictureIsAStripAtItsOwnShape_HoweverWideTheListIs(string theme)
    {
        // Upright stripes, red and blue: squeezed, they would come out narrower and the strip's colours would move.
        Png("stripes.png", 1024, 568, (x, _) => (x / 64) % 2 == 0 ? Red : Blue);
        var pack = PackRepository.CreateEmpty("round1.places");
        pack.Places.Add(new PlaceDef { Key = "striped", DisplayName = "Striped", InternalName = "Striped", BaseSprite = "Art/stripes.png" });
        pack.Places.Add(new PlaceDef { Key = "bare", DisplayName = "Bare", InternalName = "Bare" });
        PackRepository.Save(pack, _dir);

        WindowHarness.Run(window => InLook(theme, () =>
        {
            window.Width = 1600; window.Height = 1000;
            var vm = (MainViewModel)window.DataContext;
            vm.OpenPackFromPath(_dir);
            vm.SelectedTabIndex = MainTab.Places;
            vm.SelectedPlace = vm.Places.Single(p => p.Key == "bare");
            WindowHarness.Pump();
            WindowHarness.Idle();
            var grid = Descendants<Grid>(window).Single(g => Dividers.GetKey(g) == "places" && g.IsVisible);

            (byte[] Pixels, int W, int H) At(double listWidth, out double artWidth)
            {
                grid.ColumnDefinitions[0].Width = new GridLength(listWidth);
                Settle(window);
                var (row, strip) = Row(window, "PlaceTreeView", o => o is PlaceViewModel p && p.Key == "striped");
                artWidth = ((FrameworkElement)row.Template.FindName("art", row)).ActualWidth;
                var shot = Shot(strip);
                var (x0, x1) = WholePart(row, strip);
                // Past the row's words: since a place's strip is longer than a narrow list is wide (Arco's visual
                // round 2), its whole part reaches under them there.
                var words = (FrameworkElement)row.Template.FindName("PART_Header", row);
                x0 = Math.Max(x0, (int)Math.Ceiling(words.TranslatePoint(new Point(words.DesiredSize.Width, 0), strip).X) + 2);
                // The whole part alone, right-aligned: the same columns of the picture whatever the strip's width.
                int w = x1 - x0, h = shot.H;
                var part = new byte[w * h * 4];
                for (int y = 0; y < h; y++)
                    Array.Copy(shot.Pixels, (y * shot.W + x0) * 4, part, y * w * 4, w * 4);
                return (part, w, h);
            }

            var wide = At(460, out double wideArt);
            var narrow = At(280, out double narrowArt);
            _out.WriteLine($"{theme}: picture {wideArt:F1} px wide in a 460 px list, {narrowArt:F1} in a 280 px one");
            Assert.InRange(narrowArt, wideArt - 0.5, wideArt + 0.5);
            // The columns both show, right-aligned: the narrow list's words cover more of the strip.
            int common = Math.Min(wide.W, narrow.W);
            Assert.True(common > 100, $"only {common} columns of the picture to compare");
            (byte[] Pixels, int W, int H) Right((byte[] Pixels, int W, int H) part)
            {
                var kept = new byte[common * part.H * 4];
                for (int y = 0; y < part.H; y++)
                    Array.Copy(part.Pixels, (y * part.W + part.W - common) * 4, kept, y * common * 4, common * 4);
                return (kept, common, part.H);
            }
            wide = Right(wide);
            narrow = Right(narrow);

            // The stripes are there to see: red and blue columns, not one smear.
            var reds = Enumerable.Range(0, wide.W).Select(x => Mean((wide.Pixels, wide.W, wide.H), x, x + 1)).Select(c => c.R - c.B).ToList();
            Assert.True(reds.Max() - reds.Min() > 8, $"no stripes in the row's picture ({reds.Min():F1} .. {reds.Max():F1})");
            // And the same stripes at both widths: not squeezed.
            double diff = 0;
            for (int i = 0; i < wide.Pixels.Length; i++) diff += Math.Abs(wide.Pixels[i] - narrow.Pixels[i]);
            diff /= wide.Pixels.Length;
            _out.WriteLine($"{theme}: the picture's whole part differs by {diff:F2} a channel between the widths");
            Assert.True(diff < 2, $"the place's picture changes with the list's width ({diff:F2} a channel): squeezed");
        }));
    }

    // ── N1: an NPC's figure at its row's right end ─────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("Light")]
    [InlineData("Neon")]
    public void AnNpcsRowShowsItsFigure_AtTheRowsRightEnd(string theme)
    {
        // A blue figure on an empty sheet.
        Png("npc.png", 256, 512, (x, y) => x >= 64 && x < 192 && y >= 32 && y < 480 ? Blue : Color.FromArgb(0, 0, 0, 0));
        var pack = PackRepository.CreateEmpty("round1.npcs");
        pack.Npcs.Add(new NpcDef { Key = "blue", DisplayName = "Blue", Sprite = "Art/npc.png" });
        pack.Npcs.Add(new NpcDef { Key = "bare", DisplayName = "Bare" });
        PackRepository.Save(pack, _dir);

        WindowHarness.Run(window => InLook(theme, () =>
        {
            window.Width = 1600; window.Height = 1000;
            var vm = (MainViewModel)window.DataContext;
            vm.OpenPackFromPath(_dir);
            vm.SelectedTabIndex = MainTab.Npcs;
            vm.SelectedNpc = vm.Npcs.Single(n => n.Key == "bare");
            Settle(window);

            var blue = Row(window, "NpcTreeView", o => o is NpcViewModel n && n.Key == "blue");
            for (int i = 0; i < 200 && PlaceArt.GetPicture(blue.Row) == null; i++) { System.Threading.Thread.Sleep(20); WindowHarness.Pump(); }
            Assert.NotNull(PlaceArt.GetPicture(blue.Row));
            Settle(window);
            blue = Row(window, "NpcTreeView", o => o is NpcViewModel n && n.Key == "blue");
            var bare = Row(window, "NpcTreeView", o => o is NpcViewModel n && n.Key == "bare");
            Assert.Null(PlaceArt.GetPicture(bare.Row));

            var (b0, b1) = WholePart(blue.Row, blue.Strip);
            var (n0, n1) = WholePart(bare.Row, bare.Strip);
            var blueEnd = Mean(Shot(blue.Strip), b0, b1);
            var bareEnd = Mean(Shot(bare.Strip), n0, n1);
            // The row's middle, clear of a strip at its right end: a figure stretched over the row would show there.
            var blueShot = Shot(blue.Strip);
            var blueMiddle = Mean(blueShot, (int)(blueShot.W * 0.40), (int)(blueShot.W * 0.45));
            _out.WriteLine($"{theme}: blue's right end {blueEnd}, its middle {blueMiddle}; bare's right end {bareEnd}");
            // Against the bare NPC's row, the control: an NPC without a texture has nothing there (a look's rows have
            // a tint of their own).
            var bareShot = Shot(bare.Strip);
            var bareMiddle = Mean(bareShot, (int)(bareShot.W * 0.40), (int)(bareShot.W * 0.45));
            static double Blue((double R, double G, double B) c) => c.B - c.R;
            Assert.True(Blue(blueEnd) - Blue(bareEnd) > 8, $"the NPC's row does not show its figure at its right end: {blueEnd} against {bareEnd}");
            // A strip at the right end, not the figure stretched over the row: its middle is as the bare row's.
            Assert.True(Math.Abs(Blue(blueMiddle) - Blue(bareMiddle)) < 3, $"the figure is stretched over the row: its middle {blueMiddle} against {bareMiddle}");
        }));
    }

    // ── N4: Default buttons, and what an empty box means ───────────────────────────────────────────────────────────

    [Theory]
    [InlineData("Light")]
    [InlineData("Neon")]
    public void ADefaultButtonPutsTheDefaultBack_AndHidesWhileTheValueIsIt(string theme)
    {
        PackRepository.Save(UndoCrawlPack.Make(_dir), _dir);
        WindowHarness.Run(window => InLook(theme, () =>
        {
            window.Width = 1700; window.Height = 1000;
            var vm = (MainViewModel)window.DataContext;
            vm.OpenPackFromPath(_dir);
            vm.SelectedTabIndex = MainTab.Fx;
            vm.SelectedEffect = vm.Effects.First(e => e.Key == "fire");
            Settle(window);
            var fire = vm.SelectedEffect!;
            fire.Size = 2.5;
            Settle(window);

            var button = Descendants<DefaultButton>(window).Single(b => b.IsVisible
                && BindingOperations.GetBinding(b, DefaultButton.ValueProperty)?.Path?.Path == "Size");
            Assert.Contains("1", button.ToolTip as string ?? "");
            ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)!).Invoke();
            Settle(window);
            Assert.Equal(1.0, fire.Size);
            Assert.Null(fire.Model.Size);   // the default is written as nothing, as typing 1 writes it
            Assert.False(button.IsVisible, "the Default button still shows with the value at its default");
        }));
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Neon")]
    public void AnEmptyWetTintSaysWhatEmptyMeans_UntilSomethingIsTyped(string theme)
    {
        var pack = PackRepository.CreateEmpty("round1.wet");
        pack.Npcs.Add(new NpcDef { Key = "wet", DisplayName = "Wet" });
        PackRepository.Save(pack, _dir);
        WindowHarness.Run(window => InLook(theme, () =>
        {
            window.Width = 1600; window.Height = 1000;
            var vm = (MainViewModel)window.DataContext;
            vm.OpenPackFromPath(_dir);
            vm.SelectedTabIndex = MainTab.Npcs;
            vm.SelectedNpc = vm.Npcs.Single();
            Settle(window);
            var box = Descendants<TextBox>(window).Single(t => t.IsVisible && EmptyNote.GetText(t) == Localization.Loc.T("npcs.wetTint.empty"));
            Assert.Equal("", box.Text);
            Assert.False(EmptyNote.DrawnOn(box).IsEmpty, "an empty Tint box says nothing of what empty means");
            box.Text = "#FF0000";
            Settle(window);
            Assert.True(EmptyNote.DrawnOn(box).IsEmpty, "the note is drawn over a colour typed in the box");
            // Its Default button empties it again.
            var reset = Descendants<DefaultButton>(window).Single(b => b.IsVisible
                && BindingOperations.GetBinding(b, DefaultButton.ValueProperty)?.Path?.Path == "WetTint");
            ((IInvokeProvider)new ButtonAutomationPeer(reset).GetPattern(PatternInterface.Invoke)!).Invoke();
            Settle(window);
            Assert.True(string.IsNullOrEmpty(vm.Npcs.Single().WetTint) || vm.Npcs.Single().WetTint.Equals("#FFFFFF", StringComparison.OrdinalIgnoreCase),
                $"the Default button left the tint at '{vm.Npcs.Single().WetTint}'");
        }));
    }

    // ── G8 + G9: the records' own buttons after their words; the red X ─────────────────────────────────────────────

    private void DialoguePack()
    {
        var pack = PackRepository.CreateEmpty("round1.dialogues");
        foreach (var key in new[] { "alpha", "beta" })
        {
            var d = new DialogueDef { Key = key, DisplayName = key };
            d.Nodes.Add(new DialogueNodeDef { Id = 1, Text = "Hi." });
            d.RootNodeIds.Add(1);
            pack.Dialogues.Add(d);
        }
        PackRepository.Save(pack, _dir);
    }

    private static TreeViewItem DialogueRow(Window window, string key)
    {
        window.UpdateLayout();
        return Descendants<TreeViewItem>((TreeView)window.FindName("DialogueTreeView"))
            .Single(i => i.DataContext is UnitLeafNode { Item: DialogueViewModel d } && d.Key == key);
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Neon")]
    public void ARecordsOwnButtonsSitAfterItsWords_AndWorkOnThatRecord(string theme)
    {
        DialoguePack();
        WindowHarness.Run(window => InLook(theme, () =>
        {
            window.Width = 1600; window.Height = 1000;
            var vm = (MainViewModel)window.DataContext;
            vm.OpenPackFromPath(_dir);
            vm.SelectedTabIndex = MainTab.Dialogues;
            vm.SelectedDialogue = vm.Dialogues.Single(d => d.Key == "alpha");
            Settle(window);

            var row = DialogueRow(window, "beta");
            var tools = (RowTools)row.Template.FindName("rowTools", row);
            Assert.False(tools.IsVisible, "a record's buttons show without the mouse on it");
            tools.Visibility = Visibility.Visible;   // as the mouse over the row shows them
            Settle(window);
            var roles = tools.Children.OfType<Button>().Where(b => b.IsVisible).Select(b => (string)b.Tag).ToList();
            _out.WriteLine($"{theme}: {string.Join(", ", roles)}");
            Assert.Equal(new[] { "row:rename", "row:duplicate", "row:delete" }, roles);
            Assert.All(tools.Children.OfType<Button>(), b => Assert.False(string.IsNullOrEmpty(b.ToolTip as string), $"{b.Tag} has no tip"));

            // After the words, not at the row's far end where its busts are.
            var strip = (FrameworkElement)row.Template.FindName("Bd", row);
            var words = (FrameworkElement)row.Template.FindName("PART_Header", row);
            double wordsEnd = words.TranslatePoint(new Point(words.DesiredSize.Width, 0), strip).X;
            var box = tools.TransformToAncestor(strip).TransformBounds(new Rect(0, 0, tools.ActualWidth, tools.ActualHeight));
            _out.WriteLine($"{theme}: words end at {wordsEnd:F0}, buttons {box.Left:F0}..{box.Right:F0} of {strip.ActualWidth:F0}");
            Assert.InRange(box.Left, wordsEnd, wordsEnd + 12);
            Assert.True(box.Right < strip.ActualWidth / 2, "the buttons are not beside the words");
            Assert.True(box.Top >= -2 && box.Bottom <= strip.ActualHeight + 2, "the buttons stand out of their row");

            // G9: the delete is a red X, in either look.
            var delete = tools.Children.OfType<Button>().Single(b => (string)b.Tag == "row:delete");
            // Measured in the row as drawn, where the button is.
            var shot = Shot(strip);
            var where = delete.TransformToAncestor(strip).TransformBounds(new Rect(0, 0, delete.ActualWidth, delete.ActualHeight));
            int red = 0;
            for (int y = (int)where.Top; y < (int)where.Bottom; y++)
                for (int x = (int)where.Left; x < (int)where.Right; x++)
                {
                    int i = (y * shot.W + x) * 4;
                    if (shot.Pixels[i + 2] > 120 && shot.Pixels[i + 2] - shot.Pixels[i + 1] > 60 && shot.Pixels[i + 2] - shot.Pixels[i] > 60) red++;
                }
            _out.WriteLine($"{theme}: {red} red pixels on the delete button");
            Assert.True(red > 10, "the delete button is not red");

            // Duplicate on beta, with alpha chosen: a copy of beta.
            int before = vm.Dialogues.Count;
            tools.Press("duplicate");
            Settle(window);
            Assert.Equal(before + 1, vm.Dialogues.Count);
            Assert.Contains(vm.Dialogues, d => d.Key != "beta" && d.Key.StartsWith("beta", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(vm.Dialogues, d => d.Key != "alpha" && d.Key.StartsWith("alpha", StringComparison.OrdinalIgnoreCase));

            // Delete on beta: beta goes, alpha stays.
            row = DialogueRow(window, "beta");
            tools = (RowTools)row.Template.FindName("rowTools", row);
            tools.Visibility = Visibility.Visible;
            Settle(window);
            tools.Press("delete");
            Settle(window);
            Assert.DoesNotContain(vm.Dialogues, d => d.Key == "beta");
            Assert.Contains(vm.Dialogues, d => d.Key == "alpha");
        }));
    }

    [Fact]
    public void AFoldersRowHasNoDuplicate()
    {
        DialoguePack();
        WindowHarness.Run(window =>
        {
            window.Width = 1600; window.Height = 1000;
            var vm = (MainViewModel)window.DataContext;
            vm.OpenPackFromPath(_dir);
            vm.SelectedTabIndex = MainTab.Dialogues;
            Settle(window);
            vm.AddDialogueFolderCommand.Execute(null);
            Settle(window);
            var row = Descendants<TreeViewItem>((TreeView)window.FindName("DialogueTreeView")).Single(i => i.DataContext is UnitFolderNode);
            var tools = (RowTools)row.Template.FindName("rowTools", row);
            tools.Visibility = Visibility.Visible;
            Settle(window);
            var roles = tools.Children.OfType<Button>().Where(b => b.IsVisible).Select(b => (string)b.Tag).ToList();
            Assert.Contains("row:rename", roles);
            Assert.DoesNotContain("row:duplicate", roles);
        });
    }

    // ── G1 + G2: the rail's names, and its numbers over the ring ───────────────────────────────────────────────────

    [Fact]
    public void TheRailNamesEveryTab_AndItsNumbersAreOverTheRing()
    {
        DialoguePack();
        WindowHarness.Run(window => InLook("Neon", () =>
        {
            window.Width = 1600; window.Height = 1000;
            var vm = (MainViewModel)window.DataContext;
            vm.OpenPackFromPath(_dir);
            var tabs = (TabControl)window.FindName("MainTabs");
            var dialogues = tabs.Items.OfType<TabItem>().Single(t => t.Header as string == Localization.Loc.T("dialogues.dialogues"));
            tabs.SelectedItem = dialogues;
            Settle(window);

            // G1: every tab's name drawn under its icon, whole.
            foreach (var tab in tabs.Items.OfType<TabItem>().Where(t => t.IsVisible))
            {
                var header = (FrameworkElement)tab.Template.FindName("header", tab);
                Assert.True(header.IsVisible && header.ActualWidth > 4, $"the rail does not name '{tab.Header}'");
                foreach (var text in Descendants<TextBlock>(header))
                {
                    var clip = VisualTreeHelper.GetClip(text);
                    Assert.True(clip == null || clip.Bounds.Width >= text.ActualWidth - 0.5, $"'{tab.Header}' is cut on the rail");
                    Assert.True(text.ActualWidth <= ((FrameworkElement)tab.Template.FindName("root", tab)).ActualWidth, $"'{tab.Header}' is wider than its tab");
                }
            }

            // G2: the open tab's count, shown; and the numbers over the ring (Arco: "the Issue count shows fine, but
            // under the highlight when the tab is selected") - the Issues badge on the Home tab, which stands highest.
            var chip = (FrameworkElement)dialogues.Template.FindName("countChip", dialogues);
            Assert.True(chip.IsVisible, "the rail does not count the dialogues");
            Assert.Equal(vm.Dialogues.Count.ToString(), Descendants<TextBlock>(chip).Single().Text);

            var home = tabs.Items.OfType<TabItem>().First();
            tabs.SelectedItem = home;
            vm.ValidateCommand.Execute(null);
            Settle(window);
            var badge = (FrameworkElement)home.Template.FindName("badge", home);
            Assert.True(badge.IsVisible, $"no Issues badge to measure ({vm.Issues.Count} issues)");
            var ring = (FrameworkElement)home.Template.FindName("iconRing", home);
            var root = (FrameworkElement)home.Template.FindName("root", home);
            // The badge's face, clear of its rounded corners, where the ring's glow shows round it: in from each end by
            // the corners' radius, a pill's being its whole half height (3 pixels in measured the glow at its corners,
            // which grew when the badge came down 2 pixels out of the tab's clip - IssueCountPillTests).
            double corner = badge is Border { CornerRadius: var radius } ? Math.Max(radius.TopLeft, radius.BottomLeft) : 3;
            var at = badge.TransformToAncestor(root).TransformBounds(
                new Rect(corner, 0, Math.Max(1, badge.ActualWidth - 2 * corner), badge.ActualHeight));
            at.Intersect(new Rect(0, 0, root.ActualWidth, root.ActualHeight));
            byte[] Face()
            {
                var shot = Shot(root);
                var part = new List<byte>();
                for (int y = (int)at.Top; y < (int)at.Bottom; y++)
                    for (int x = (int)at.Left; x < (int)at.Right; x++)
                        for (int c = 0; c < 4; c++) part.Add(shot.Pixels[(y * shot.W + x) * 4 + c]);
                return part.ToArray();
            }
            // The ring draws itself in as its tab opens: measured once it is whole.
            for (int i = 0; i < 30; i++) { System.Threading.Thread.Sleep(20); WindowHarness.Pump(); }
            Settle(window);
            var drawn = Face();
            ring.Visibility = Visibility.Hidden;
            Settle(window);
            var withoutRing = Face();
            // The control: the ring drawn over everything does cross the badge.
            ring.ClearValue(UIElement.VisibilityProperty);
            Panel.SetZIndex(ring, 5);
            // Shown again, the ring draws itself in: measured once it is whole.
            for (int i = 0; i < 30; i++) { System.Threading.Thread.Sleep(20); WindowHarness.Pump(); }
            Settle(window);
            var ringOnTop = Face();
            Panel.SetZIndex(ring, -1);
            Settle(window);

            static double Diff(byte[] a, byte[] b) => a.Zip(b, (x, y) => (double)Math.Abs(x - y)).Average();
            double asDrawn = Diff(drawn, withoutRing), onTop = Diff(ringOnTop, withoutRing);
            _out.WriteLine($"the badge with the ring as drawn differs {asDrawn:F2} from without it; with the ring on top {onTop:F2}");
            Assert.True(onTop > 1, "the ring never reaches the badge: this measures nothing");
            Assert.True(asDrawn < onTop / 4, "the ring is drawn over the Issues badge");
        }));
    }
}
