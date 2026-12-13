using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SMSModForge.Model;
using SMSModForge.Rendering;
using SMSModForge.Services;
using SMSModForge.View.Controls;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>
/// The game's own districts and places on the Map tab (2.0.0, Arco's visual round 2, R4), in the drawn window and in
/// both looks: each a row under the pack's cards, one changed a card in its place, and the map beside them drawn as
/// the pack leaves it.
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class GameMapTabTests : IDisposable
{
    private const string Seaside = GameMapButtonDef.Districts + "Seaside", Suburbs = GameMapButtonDef.Districts + "Suburbs",
                         Beach = GameMapButtonDef.Rings + "Seaside/Beach", Sofia = GameMapButtonDef.Rings + "Seaside/Sofia";

    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-gamemaptab-" + Guid.NewGuid().ToString("N"));

    public GameMapTabTests(ITestOutputHelper o)
    {
        _out = o;
        Directory.CreateDirectory(_dir);
        var pack = PackRepository.CreateEmpty("gamemaptab.pack");
        pack.Places.Add(new PlaceDef { Key = "cave", DisplayName = "Cave" });
        pack.MapButtons.Add(new MapButtonDef { Label = "To the cave", Target = "self:cave", District = "Seaside" });
        PackRepository.Save(pack, _dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    private static void Settle(Window window)
    {
        for (int i = 0; i < 3; i++) { WindowHarness.Pump(); window.UpdateLayout(); }
        WindowHarness.Idle();
        window.UpdateLayout();
    }

    private static void Themed(string theme, Action body)
    {
        var was = ThemeManager.Current;
        try { ThemeManager.Apply(ThemeManager.All.First(t => t.Name == theme)); body(); }
        finally { ThemeManager.Apply(was); }
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var inner in Descendants<T>(child)) yield return inner;
        }
    }

    private (MainViewModel Vm, WorldMapPreview Map, ItemsControl Rows) Open(Window window)
    {
        var vm = (MainViewModel)window.DataContext;
        window.Width = 1600; window.Height = 1000;
        vm.OpenPackFromPath(_dir);
        vm.SelectedTabIndex = MainTab.MapButtons;
        Settle(window);
        return (vm, (WorldMapPreview)window.FindName("MapPreview"), (ItemsControl)window.FindName("GameMapRows"));
    }

    private static FrameworkElement RowOf(MainViewModel vm, ItemsControl rows, string source)
        => (FrameworkElement)rows.ItemContainerGenerator.ContainerFromItem(vm.GameMap.RowOf(source)!);

    /// <summary>The words drawn in an element, top to bottom.</summary>
    private static string Words(DependencyObject e)
        => string.Join(" | ", Descendants<TextBlock>(e).Where(t => t.IsVisible && t.ActualWidth > 0 && t.Text.Length > 0).Select(t => t.Text));

    private static Button ButtonOf(FrameworkElement row, ICommand command) => Descendants<Button>(row).Single(b => b.IsVisible && b.Command == command);

    private static void PressCommand(Button b)
    {
        Assert.True(b.IsEnabled && b.Command.CanExecute(b.CommandParameter));
        ((System.Windows.Automation.Provider.IInvokeProvider)new System.Windows.Automation.Peers.ButtonAutomationPeer(b)).Invoke();
        WindowHarness.Pump();
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Neon")]
    public void EveryOneOfTheGames_IsARow_AndChangeMakesItACardWhereItWas(string theme)
    {
        WindowHarness.Run(window => Themed(theme, () =>
        {
            var (vm, map, rows) = Open(window);
            Assert.Equal(GameMapButtons.All.Count, rows.Items.Count);
            var seaside = RowOf(vm, rows, Seaside);
            var beach = RowOf(vm, rows, Beach);
            _out.WriteLine(Words(seaside) + "\n" + Words(beach));
            Assert.Contains(GameMapButtons.Find(Beach)!.Words, Words(beach));
            // Where it leads, beside its name; not twice when the two say the same, as Beach's do.
            var club = RowOf(vm, rows, GameMapButtonDef.Rings + "NeonRow/Club");
            Assert.Contains("Nightclub | " + VanillaPlaces.FindByGoName("33_Club")!.DisplayName, Words(club));
            Assert.Equal(1, Words(beach).Split("Beach").Length - 1);
            // Its Change button is drawn only on the row picked or pointed at.
            Assert.Equal(0, ButtonOf(beach, vm.GameMap.RowOf(Beach)!.ChangeCommand).Opacity);
            vm.GameMap.Selected = vm.GameMap.RowOf(Beach);
            Settle(window);
            Assert.Equal(1, ButtonOf(beach, vm.GameMap.RowOf(Beach)!.ChangeCommand).Opacity);
            Assert.Equal(0, ButtonOf(club, vm.GameMap.RowOf(GameMapButtonDef.Rings + "NeonRow/Club")!.ChangeCommand).Opacity);
            // The place is under its district and set in from it.
            double X(FrameworkElement row) => Descendants<TextBlock>(row).First(t => t.IsVisible && t.Text != SMSModForge.Localization.Loc.T("mapButtons.game.change")).TranslatePoint(new Point(0, 0), window).X;
            Assert.True(beach.TranslatePoint(new Point(0, 0), window).Y > seaside.TranslatePoint(new Point(0, 0), window).Y);
            Assert.True(X(beach) > X(seaside) + 10, "a place is not set in from its district");

            // Changed: a card in the row's place, the record made, the map gone to its ring. Control: nothing before.
            Assert.Empty(vm.Pack.GameMapButtons);
            PressCommand(ButtonOf(beach, vm.GameMap.RowOf(Beach)!.ChangeCommand));
            Settle(window);
            Assert.Equal(Beach, Assert.Single(vm.Pack.GameMapButtons).Source);
            beach = RowOf(vm, rows, Beach);
            var card = Descendants<ContentControl>(beach).Single(c => c.IsVisible && c.Style == (Style)c.FindResource("Theme.Card"));
            Assert.Equal("Flair", card.Tag);   // picked
            Assert.Equal("Seaside", map.RingShown);
            Assert.DoesNotContain(Descendants<Button>(beach), b => b.IsVisible && b.Command == vm.GameMap.RowOf(Beach)!.ChangeCommand);
            Assert.DoesNotContain(Descendants<ContentControl>(RowOf(vm, rows, Sofia)), c => c.Style == (Style)c.FindResource("Theme.Card"));
            // Beach is never locked in the game, Sofia's is: only hers offers to take the lock off.
            string lockWords = SMSModForge.Localization.Loc.T("mapButtons.game.ignoreLock");
            bool OffersLock(FrameworkElement row) => Descendants<CheckBox>(row).Any(c => c.IsVisible && Equals(c.Content, lockWords));
            Assert.False(OffersLock(beach));
            PressCommand(ButtonOf(RowOf(vm, rows, Sofia), vm.GameMap.RowOf(Sofia)!.ChangeCommand));
            Settle(window);
            Assert.True(OffersLock(RowOf(vm, rows, Sofia)));

            // Only the changed ones listed, and how many there are said.
            ((CheckBox)window.FindName("GameMapOnlyChanged")).IsChecked = true;
            Settle(window);
            Assert.Equal(new[] { Beach, Sofia }, rows.Items.Cast<GameMapRow>().Select(r => r.Game.Source));
            Assert.Contains(SMSModForge.Localization.Loc.F("mapButtons.game.changedCount", "n", 2), Words((DependencyObject)window.FindName("GameMapPanel")), StringComparison.OrdinalIgnoreCase);
            ((CheckBox)window.FindName("GameMapOnlyChanged")).IsChecked = false;
            Settle(window);

            // Given back to the game: a row again.
            PressCommand(ButtonOf(RowOf(vm, rows, Sofia), vm.GameMap.RowOf(Sofia)!.Change!.RemoveCommand));
            PressCommand(ButtonOf(RowOf(vm, rows, Beach), vm.GameMap.RowOf(Beach)!.Change!.RemoveCommand));
            Settle(window);
            Assert.Empty(vm.Pack.GameMapButtons);
            Assert.DoesNotContain(Descendants<ContentControl>(rows), c => c.IsVisible && c.Style == (Style)c.FindResource("Theme.Card"));
        }));
    }

    [Fact]
    public void TheMapIsDrawnAsThePackLeavesIt()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "Map"));
        WritePng(Path.Combine(_dir, "Map", "red.png"), Colors.Red);
        WindowHarness.Run(window =>
        {
            var (vm, map, _) = Open(window);
            Assert.Equal(new[] { "Beach", "Sofia", "Return", "cave" }, map.RingButtonNames("Seaside"));

            var beach = vm.ChangeGameMapButton(Beach);
            Settle(window);
            var hit = map.RingButtonHit("Seaside", "Beach")!;
            var was = At(Shot(map), map.CentreOf(hit), 12);
            beach.Picture = "Map/red.png";
            Settle(window);
            var red = At(Shot(map), map.CentreOf(map.RingButtonHit("Seaside", "Beach")!), 12);
            var sofia = At(Shot(map), map.CentreOf(map.RingButtonHit("Seaside", "Sofia")!), 12);
            _out.WriteLine($"Beach {was} -> {red}, Sofia {sofia}");
            Assert.True(red.R > red.G + 60 && red.R > red.B + 60, "the pack's picture is not on the button");
            Assert.False(sofia.R > sofia.G + 60 && sofia.R > sofia.B + 60, "the picture is on a button the pack does not change");

            // Its words, its place, and off the map altogether.
            beach.Picture = "";
            beach.Label = "Somewhere else";
            Settle(window);
            Assert.True(Distance(was, At(Shot(map), map.CentreOf(map.RingButtonHit("Seaside", "Beach")!), 12)) > 2, "the new words are not drawn");
            beach.Place = 3;
            Settle(window);
            Assert.Equal(new[] { "Sofia", "Return", "Beach", "cave" }, map.RingButtonNames("Seaside"));
            beach.Hidden = true;
            Settle(window);
            Assert.Equal(new[] { "Sofia", "Return", "cave" }, map.RingButtonNames("Seaside"));

            // The pack's own given a place among them.
            vm.MapButtons[0].Place = "1";
            Settle(window);
            Assert.Equal(new[] { "cave", "Sofia", "Return" }, map.RingButtonNames("Seaside"));

            // Where one leads, on the card shown under the pointer.
            beach.Hidden = false;
            beach.Place = beach.GamePlace;
            beach.Target = "self:cave";
            Settle(window);
            hit = map.RingButtonHit("Seaside", "Beach")!;
            map.PointAt(hit, true);
            Settle(window);
            Assert.True(map.CardShown);
            Assert.Equal(vm.Places.Single(p => p.Key == "cave").Display, map.CardName);
            map.PointAt(hit, false);

            // The district the game has switched off: not there, until the pack brings it out.
            Assert.Null(map.DistrictHit("Canyon"));
            var canyon = vm.ChangeGameMapButton(GameMapButtonDef.Districts + "Canyon");
            Settle(window);
            Assert.Null(map.DistrictHit("Canyon"));   // control: changed is not brought out
            Assert.True(canyon.HasLock);
            canyon.IgnoreLock = true;
            Settle(window);
            Assert.NotNull(map.DistrictHit("Canyon"));
            canyon.Hidden = true;
            Settle(window);
            Assert.Null(map.DistrictHit("Canyon"));
        });
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Neon")]
    public void ADistrictPickedIsDraggedOverTheMap_AndUndoPutsItBack(string theme)
    {
        WindowHarness.Run(window => Themed(theme, () =>
        {
            var (vm, map, _) = Open(window);
            var gameAt = map.CentreOf(map.DistrictHit("Suburbs")!);
            var other = map.CentreOf(map.DistrictHit("Seaside")!);

            // Control: held and moved while it is not being changed, it stays, and opens its ring as in the game.
            Assert.False(map.Drag("Suburbs", new Vector(60, 30)));

            var suburbs = vm.ChangeGameMapButton(Suburbs);
            vm.Undo.Checkpoint();   // as the window cuts one when its Change button is let go
            Settle(window);
            Assert.Null(map.RingShown);   // a district is seen on the whole map
            Assert.True(map.Drag("Suburbs", new Vector(60, 30)));
            Settle(window);
            Assert.Equal(Math.Round(suburbs.GameX + 60, 1), Math.Round(suburbs.Model.X!.Value, 1));
            Assert.Equal(Math.Round(suburbs.GameY - 30, 1), Math.Round(suburbs.Model.Y!.Value, 1));   // up is up
            var now = map.CentreOf(map.DistrictHit("Suburbs")!);
            _out.WriteLine($"Suburbs {gameAt} -> {now} at {map.Scale:0.###} of the game's pixels");
            Assert.Equal(60 * map.Scale, now.X - gameAt.X, 0);
            Assert.Equal(30 * map.Scale, now.Y - gameAt.Y, 0);
            Assert.True((map.CentreOf(map.DistrictHit("Seaside")!) - other).Length < 0.5, "another district moved");

            // One step: undo gives the place back, redo takes it again.
            vm.Undo.Undo();
            Settle(window);
            Assert.Null(vm.Pack.GameMapButtons.Single().X);
            Assert.True((map.CentreOf(map.DistrictHit("Suburbs")!) - gameAt).Length < 0.5, "undo left the district where it was dragged");
            vm.Undo.Redo();
            Settle(window);
            Assert.NotNull(vm.Pack.GameMapButtons.Single().X);
        }));
    }

    [Fact]
    public void PickingOneOfTheGames_LetsGoOfThePacks_AndTheOtherWayRound()
    {
        WindowHarness.Run(window =>
        {
            var (vm, map, _) = Open(window);
            vm.SelectedMapButton = vm.MapButtons[0];
            Settle(window);
            Assert.True(map.ButtonMarked(vm.MapButtons[0]));

            // Pressed on the map: its row is picked, though the pack does not change it.
            map.Click(map.RingButtonHit("Seaside", "Sofia")!);
            Settle(window);
            Assert.Equal(Sofia, vm.GameMap.Selected?.Game.Source);
            Assert.Null(vm.SelectedMapButton);
            Assert.False(map.ButtonMarked(vm.MapButtons[0]));
            Assert.Empty(vm.Pack.GameMapButtons);   // picking changes nothing

            vm.SelectedMapButton = vm.MapButtons[0];
            Settle(window);
            Assert.Null(vm.GameMap.Selected);
        });
    }

    // ── Reading the drawn window ────────────────────────────────────────

    private static void WritePng(string path, Color colour)
    {
        var px = new byte[64 * 64 * 4];
        for (int i = 0; i < px.Length; i += 4) { px[i] = colour.B; px[i + 1] = colour.G; px[i + 2] = colour.R; px[i + 3] = 255; }
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(64, 64, 96, 96, PixelFormats.Bgra32, null, px, 64 * 4)));
        using var file = File.Create(path);
        encoder.Save(file);
    }

    private static BitmapSource Shot(FrameworkElement e)
    {
        var window = Window.GetWindow(e)!;
        window.UpdateLayout();
        var rtb = new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth), (int)Math.Ceiling(window.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        rtb.Render(window);
        var at = e.TransformToAncestor(window).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight));
        int x = (int)Math.Round(at.X), y = (int)Math.Round(at.Y);
        return new CroppedBitmap(rtb, new Int32Rect(x, y, Math.Min((int)Math.Round(at.Width), rtb.PixelWidth - x),
                                                          Math.Min((int)Math.Round(at.Height), rtb.PixelHeight - y)));
    }

    private static (double R, double G, double B) At(BitmapSource shot, Point p, int half)
    {
        int x0 = Math.Clamp((int)p.X - half, 0, shot.PixelWidth - 1), y0 = Math.Clamp((int)p.Y - half, 0, shot.PixelHeight - 1);
        int w = Math.Min(half * 2 + 1, shot.PixelWidth - x0), h = Math.Min(half * 2 + 1, shot.PixelHeight - y0);
        var px = new byte[w * h * 4];
        shot.CopyPixels(new Int32Rect(x0, y0, w, h), px, w * 4, 0);
        double r = 0, g = 0, b = 0;
        for (int i = 0; i < w * h; i++) { b += px[i * 4]; g += px[i * 4 + 1]; r += px[i * 4 + 2]; }
        return (r / (w * h), g / (w * h), b / (w * h));
    }

    private static double Distance((double R, double G, double B) a, (double R, double G, double B) b)
        => Math.Sqrt((a.R - b.R) * (a.R - b.R) + (a.G - b.G) * (a.G - b.G) + (a.B - b.B) * (a.B - b.B));
}
