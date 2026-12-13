using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SMSModForge.Localization;
using SMSModForge.Model;
using SMSModForge.Services;
using SMSModForge.View.Controls;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>
/// The hierarchy beside the place preview: a row grabbed and dropped on another moves there (after 1.10.1, the
/// author: "can we support clicking and dragging in the hierarchy to change the hierarchy level of a GO?"). The top
/// quarter of a row means before it, the bottom quarter after it, the middle inside it; an unfolded row's bottom edge
/// means first inside it, as in Unity. What is shown is where it really lands - a line, or a box round the row -
/// and where it cannot go there is no marker, the no-entry cursor and why. Driven through the very methods the
/// mouse's handlers call (the desktop tests run on has no mouse), at points of the rows as laid out, in Classic and
/// in EX; the marker measured where it is drawn.
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class PlaceHierarchyDragTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-hierdrag-" + Guid.NewGuid().ToString("N"));

    public PlaceHierarchyDragTests(ITestOutputHelper o)
    {
        _out = o;
        Directory.CreateDirectory(Path.Combine(_dir, "Art"));
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private static T Field<T>(object o, string name)
        => (T)typeof(PlacePreview).GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(o)!;

    private sealed class Scene
    {
        public MainWindow Window = null!;
        public MainViewModel Vm = null!;
        public PlacePreview Preview = null!;
        public PlaceViewModel Place = null!;
        public StackPanel List => Field<StackPanel>(Preview, "_objectMenuList");

        public GameObjectViewModel Obj(string name) => All(Place.GameObjects).Single(r => r.Name == name);

        /// <summary>The top rows this test made, in order (the place's NPCs object and the light every pack place
        /// is given left out).</summary>
        public string[] Own() => Place.GameObjects.Select(g => g.Name).Where(n => n is "Dot" or "A" or "B").ToArray();
        public NpcPlacementViewModel Character(string name) => All(Place.GameObjects).SelectMany(g => g.Npcs).Single(n => n.Model.Name == name);

        private static IEnumerable<GameObjectViewModel> All(IEnumerable<GameObjectViewModel> rows)
        {
            foreach (var r in rows)
            {
                yield return r;
                foreach (var c in All(r.Children)) yield return c;
                foreach (var n in r.Npcs)
                    foreach (var c in All(n.Children)) yield return c;
            }
        }

        /// <summary>The hierarchy's row whose label ends with <paramref name="name"/>.</summary>
        public Button Row(string name)
        {
            WindowHarness.Pump();
            return List.Children.OfType<Button>().Single(b => b.Content is Panel p
                && p.Children.OfType<TextBlock>().Any(t => t.Text.EndsWith("  " + name, StringComparison.Ordinal)));
        }

        /// <summary>The row's bounds in the list.</summary>
        public Rect Bounds(string name)
        {
            var row = Row(name);
            return row.TransformToAncestor(List).TransformBounds(new Rect(0, 0, row.ActualWidth, row.ActualHeight));
        }

        /// <summary>A point of the row at <paramref name="down"/> of its height (0 its top, 1 its bottom).</summary>
        public Point At(string name, double down)
        {
            var b = Bounds(name);
            return new Point(b.X + b.Width / 2, b.Y + b.Height * down);
        }

        /// <summary>Where the marker is drawn, in the list; null when none is shown.</summary>
        public Rect? Marker()
        {
            WindowHarness.Pump();
            if (Preview.DropMarker is not { IsVisible: true } m) return null;
            return m.TransformToAncestor(List.Parent as Visual ?? List).TransformBounds(new Rect(0, 0, m.ActualWidth, m.ActualHeight));
        }

        public object? Drop(object row, string from, string onto, double down)
        {
            Preview.BeginRowDrag(row, At(from, 0.5));
            Preview.DragRowTo(At(onto, down));
            return Preview.EndRowDrag();
        }
    }

    /// <summary>A place: Dot (with its child Kid), A and B at the top; in the NPCs object Turned and Anis, with the
    /// characters Guard and Guard2 on Anis. Run in the look named.</summary>
    private void Run(string look, Action<Scene> body)
    {
        var px = new byte[64 * 36 * 4];
        for (int i = 0; i < px.Length; i += 4) { px[i] = px[i + 1] = px[i + 2] = 80; px[i + 3] = 255; }
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(64, 36, 96, 96, PixelFormats.Bgra32, null, px, 64 * 4)));
        using (var fs = File.Create(Path.Combine(_dir, "Art", "base.png"))) enc.Save(fs);

        var pack = PackRepository.CreateEmpty("hierdrag.pack");
        pack.Npcs.Add(new NpcDef { Key = "guard", DisplayName = "Guard" });
        var place = new PlaceDef
        {
            Key = "p", InternalName = "P", DisplayName = "P", BaseSprite = "Art/base.png",
            GameObjects =
            {
                new GameObjectDef { Name = "Dot", Children = { new GameObjectDef { Name = "Kid" } } },
                new GameObjectDef { Name = "A" },
                new GameObjectDef { Name = "B" },
            },
        };
        new PlaceViewModel(place);   // its NPCs object
        var npcs = place.GameObjects.Single(g => g.IsNpcRoot);
        npcs.Children.Add(new GameObjectDef { Name = "Turned" });
        npcs.Children.Add(new GameObjectDef
        {
            Name = "Anis",
            Npcs = { new NpcPlacementDef { Npc = "guard", Name = "Guard" }, new NpcPlacementDef { Npc = "guard", Name = "Guard2" } },
        });
        pack.Places.Add(place);
        PackRepository.Save(pack, _dir);

        WindowHarness.Run(window =>
        {
            var before = ThemeManager.Current;
            var vm = (MainViewModel)window.DataContext;
            // Tall enough that the list needs no scrolling: a row near its edge would scroll it while dragging
            // (as it should), moving the row under the pointer - run alone, the window was that small.
            window.Width = 1700;
            window.Height = 1000;
            try
            {
                ThemeManager.Apply(ThemeManager.All.Single(t => t.Name == look));
                vm.OpenPackFromPath(_dir);
                ((TabControl)window.FindName("MainTabs")).SelectedIndex = MainTab.Places;
                WindowHarness.Pump();
                vm.SelectedPlace = vm.Places.First();
                WindowHarness.Pump();
                var s = new Scene { Window = window, Vm = vm, Preview = (PlacePreview)window.FindName("PlacePreviewMain"), Place = vm.SelectedPlace! };
                body(s);
            }
            finally
            {
                ThemeManager.Apply(before);
                typeof(MainViewModel).GetMethod("MarkSaved", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(vm, null);
            }
        });
    }

    public static IEnumerable<object[]> Looks => new[] { new object[] { "Light" }, new object[] { "Neon" } };

    [Theory, MemberData(nameof(Looks))]
    public void EachZoneDropsWhereItsMarkerShows(string look)
    {
        Run(look, s =>
        {
            // The top quarter of A: before it - a line at A's top edge.
            s.Preview.BeginRowDrag(s.Obj("B"), s.At("B", 0.5));
            s.Preview.DragRowTo(s.At("A", 0.1));
            var line = Assert.IsType<Rect>(s.Marker());
            var a = s.Bounds("A");
            _out.WriteLine($"{look}: before A, marker {line}, A {a}");
            Assert.True(Math.Abs(line.Y + line.Height / 2 - a.Top) < 3 && line.Height < 5, $"the line before A is at {line}, A's top at {a.Top}");
            Assert.NotNull(s.Preview.EndRowDrag());
            Assert.Equal(new[] { "Dot", "B", "A" }, s.Own());

            // The middle of Dot: inside it, last - a box round Dot.
            s.Preview.BeginRowDrag(s.Obj("A"), s.At("A", 0.5));
            s.Preview.DragRowTo(s.At("Dot", 0.5));
            var box = Assert.IsType<Rect>(s.Marker());
            var dot = s.Bounds("Dot");
            _out.WriteLine($"{look}: inside Dot, marker {box}, Dot {dot}");
            Assert.True(Math.Abs(box.Top - dot.Top) < 3 && Math.Abs(box.Bottom - dot.Bottom) < 3, $"the box round Dot is at {box}, Dot at {dot}");
            Assert.NotNull(s.Preview.EndRowDrag());
            Assert.Equal(new[] { "Kid", "A" }, s.Obj("Dot").Children.Select(c => c.Name));

            // The bottom quarter of Dot, unfolded with children: first inside it - a line at its bottom edge.
            s.Preview.BeginRowDrag(s.Obj("B"), s.At("B", 0.5));
            s.Preview.DragRowTo(s.At("Dot", 0.9));
            line = Assert.IsType<Rect>(s.Marker());
            dot = s.Bounds("Dot");
            Assert.True(Math.Abs(line.Y + line.Height / 2 - dot.Bottom) < 3, $"the line first inside Dot is at {line}, Dot's bottom at {dot.Bottom}");
            Assert.True(line.Left > dot.Left + 4, $"the line first inside Dot is not indented: {line} under {dot}");
            Assert.NotNull(s.Preview.EndRowDrag());
            Assert.Equal(new[] { "B", "Kid", "A" }, s.Obj("Dot").Children.Select(c => c.Name));

            // The bottom quarter of Turned, which has no children: after it, among the NPCs object's.
            s.Preview.BeginRowDrag(s.Obj("Kid"), s.At("Kid", 0.5));
            s.Preview.DragRowTo(s.At("Turned", 0.9));
            line = Assert.IsType<Rect>(s.Marker());
            var turned = s.Bounds("Turned");
            Assert.True(Math.Abs(line.Y + line.Height / 2 - turned.Bottom) < 3, $"the line after Turned is at {line}, its bottom at {turned.Bottom}");
            Assert.NotNull(s.Preview.EndRowDrag());
            Assert.Equal(new[] { "Turned", "Kid", "Anis" }, s.Place.NpcsNode.Children.Select(c => c.Name));
        });
    }

    [Theory, MemberData(nameof(Looks))]
    public void AForbiddenPlaceShowsWhy(string look)
    {
        Run(look, s =>
        {
            string before = PackRepository.Serialize(s.Vm.Pack);
            s.Preview.BeginRowDrag(s.Character("Guard"), s.At("Guard", 0.5));
            s.Preview.DragRowTo(s.At("Dot", 0.5));
            Assert.Null(s.Marker());
            Assert.Equal(Loc.T("preview.place.drag.charactersInNpcs"), s.Preview.DropReason);
            var shown = FindText(s.Preview, Loc.T("preview.place.drag.charactersInNpcs"));
            Assert.NotNull(shown);
            Assert.True(shown!.IsVisible && shown.ActualWidth > 20, "the reason is not drawn by the pointer");
            // All of it inside the list, which cuts off whatever reaches past its sides (seen: the reason put right of
            // the pointer ran off the list's right edge).
            var said = shown.TransformToAncestor((Visual)s.List.Parent).TransformBounds(new Rect(0, 0, shown.ActualWidth, shown.ActualHeight));
            _out.WriteLine($"{look}: the reason at {said} in a list {s.List.ActualWidth:F0} wide");
            Assert.True(said.Left >= 0 && said.Right <= s.List.ActualWidth + 0.5, $"the reason at {said} reaches past the list, {s.List.ActualWidth:F0} wide");
            Assert.Equal(Cursors.No, Field<ScrollViewer>(s.Preview, "_objectMenuScroll").Cursor);
            Assert.Null(s.Preview.EndRowDrag());
            Assert.Equal(before, PackRepository.Serialize(s.Vm.Pack));
            Assert.False(FindText(s.Preview, Loc.T("preview.place.drag.charactersInNpcs")) is { IsVisible: true }, "the reason stays after the drop");

            // Control: onto an object in the NPCs part it shows where, and goes.
            s.Preview.BeginRowDrag(s.Character("Guard"), s.At("Guard", 0.5));
            s.Preview.DragRowTo(s.At("Turned", 0.5));
            Assert.NotNull(s.Marker());
            Assert.Null(s.Preview.DropReason);
            Assert.NotEqual(Cursors.No, Field<ScrollViewer>(s.Preview, "_objectMenuScroll").Cursor);
            Assert.IsType<NpcPlacementViewModel>(s.Preview.EndRowDrag());
            Assert.Single(s.Obj("Turned").Npcs);
        });
    }

    private static TextBlock? FindText(DependencyObject root, string text)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is TextBlock t && t.Text == text) return t;
            if (FindText(child, text) is { } deeper) return deeper;
        }
        return null;
    }

    [Theory, MemberData(nameof(Looks))]
    public void APlainClickOnlySelects(string look)
    {
        Run(look, s =>
        {
            var row = s.Row("Dot");
            var texts = ((Panel)row.Content).Children.OfType<TextBlock>().ToList();
            var arrow = texts.First(t => t.Text.StartsWith("▾", StringComparison.Ordinal));
            var label = texts.Last();
            void Press(UIElement on) => on.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseDownEvent });

            // A press on the fold arrow arms no drag; control: one on the label does.
            Press(arrow);
            Assert.False(s.Preview.RowDragArmed);
            Press(label);
            Assert.True(s.Preview.RowDragArmed);
            // Let go without moving: no drag, nothing moved - and the click picks the row, as before.
            string before = PackRepository.Serialize(s.Vm.Pack);
            Field<ScrollViewer>(s.Preview, "_objectMenuScroll").RaiseEvent(
                new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseUpEvent });
            Assert.False(s.Preview.RowDragArmed);
            ((System.Windows.Automation.Provider.IInvokeProvider)new System.Windows.Automation.Peers.ButtonAutomationPeer(s.Row("Dot"))
                .GetPattern(System.Windows.Automation.Peers.PatternInterface.Invoke)!).Invoke();
            WindowHarness.Pump();
            Assert.Same(s.Obj("Dot"), s.Preview.PickedRow);
            Assert.Equal(before, PackRepository.Serialize(s.Vm.Pack));
        });
    }

    /// <summary>The way the mouse's handlers go (the reviewer, after 1.10.1: with a real mouse every drag let go of
    /// itself as it began - the row's button losing the mouse to the list, which WPF tells by bubbling up through the
    /// list, was taken for the list losing it).</summary>
    [Theory, MemberData(nameof(Looks))]
    public void TheRowLettingGoOfTheMouseKeepsTheDrag(string look)
    {
        Run(look, s =>
        {
            var scroll = Field<ScrollViewer>(s.Preview, "_objectMenuScroll");
            MouseEventArgs Lost() => new(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = Mouse.LostMouseCaptureEvent };
            s.Preview.BeginRowDrag(s.Obj("A"), s.At("A", 0.5));
            s.Preview.DragRowTo(s.At("Turned", 0.5));
            s.Row("A").RaiseEvent(Lost());
            Assert.NotNull(s.Marker());
            // Control: the list itself losing the mouse (another window took it) lets go of the drag, nothing moved.
            scroll.RaiseEvent(Lost());
            Assert.Null(s.Marker());
            Assert.Null(s.Preview.EndRowDrag());
            Assert.Contains(s.Obj("A"), s.Place.GameObjects);
        });
    }

    [Theory, MemberData(nameof(Looks))]
    public void AMovePastTheDragDistanceTakesTheRow(string look)
    {
        Run(look, s =>
        {
            // (The desktop tests run on cannot give a window the mouse - CaptureMouse says no there - so the list taking
            // it is not seen here; TheRowLettingGoOfTheMouseKeepsTheDrag holds the hand-over from the row.)
            var label = ((Panel)s.Row("A").Content).Children.OfType<TextBlock>().Last();
            label.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseDownEvent });
            Assert.True(s.Preview.RowDragArmed);
            // The pointer moved over Turned with the button held: the row is taken and where it lands is shown.
            s.Preview.ArmedMovedTo(s.At("Turned", 0.5), pressed: true);
            Assert.NotNull(s.Marker());
            // The button no longer held when the pointer next moves (its letting go was missed): the drag goes, nothing
            // moved - not a drag left hanging, to drop on the next click.
            s.Preview.ArmedMovedTo(s.At("Turned", 0.6), pressed: false);
            Assert.Null(s.Marker());
            Assert.Null(s.Preview.EndRowDrag());
            Assert.Contains(s.Obj("A"), s.Place.GameObjects);
        });
    }

    [Theory, MemberData(nameof(Looks))]
    public void ADragStartsQuietOverItself(string look)
    {
        Run(look, s =>
        {
            // Over the middle of the row taken - where every drag starts - nothing is shown and nothing said.
            s.Preview.BeginRowDrag(s.Obj("Dot"), s.At("Dot", 0.5));
            Assert.Null(s.Marker());
            Assert.Null(s.Preview.DropReason);
            Assert.NotEqual(Cursors.No, Field<ScrollViewer>(s.Preview, "_objectMenuScroll").Cursor);
            // Control: over what is under it, it says why not.
            s.Preview.DragRowTo(s.At("Kid", 0.5));
            Assert.Equal(Loc.T("preview.place.drag.intoItself"), s.Preview.DropReason);
            s.Preview.DragRowTo(s.At("Dot", 0.5));
            Assert.Null(s.Preview.EndRowDrag());
        });
    }

    [Theory, MemberData(nameof(Looks))]
    public void EscCancels(string look)
    {
        Run(look, s =>
        {
            string before = PackRepository.Serialize(s.Vm.Pack);
            s.Preview.BeginRowDrag(s.Obj("A"), s.At("A", 0.5));
            s.Preview.DragRowTo(s.At("Turned", 0.5));
            Assert.NotNull(s.Marker());
            s.Preview.TakeKeyboard();
            RealKeys.Press(s.Window, Key.Escape);
            WindowHarness.Pump();
            Assert.Null(s.Marker());
            Assert.Null(s.Preview.EndRowDrag());
            Assert.Equal(before, PackRepository.Serialize(s.Vm.Pack));
            Assert.Contains(s.Obj("A"), s.Place.GameObjects);
        });
    }

    [Theory, MemberData(nameof(Looks))]
    public void ARebuildMidDragCarriesOn(string look)
    {
        Run(look, s =>
        {
            s.Preview.BeginRowDrag(s.Obj("A"), s.At("A", 0.5));
            var pointer = s.At("Turned", 0.5);
            s.Preview.DragRowTo(pointer);
            var old = s.Row("Turned");
            _out.WriteLine($"{look}: Turned at {s.Bounds("Turned")} before the list was made again");
            // Something makes the list again mid-drag - the rows are new ones.
            typeof(PlacePreview).GetMethod("RefreshObjectMenu", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(s.Preview, null);
            WindowHarness.Pump();
            Assert.NotSame(old, s.Row("Turned"));
            var box = Assert.IsType<Rect>(s.Marker());
            var turned = s.Bounds("Turned");
            _out.WriteLine($"{look}: Turned at {turned} after; the box at {box}; the pointer at {pointer}");
            Assert.True(Math.Abs(box.Top - turned.Top) < 3, $"after the list was made again the box is at {box}, Turned at {turned}");
            s.Preview.DragRowTo(s.At("Turned", 0.5));
            Assert.IsType<GameObjectViewModel>(s.Preview.EndRowDrag());
            Assert.Contains(s.Obj("A"), s.Obj("Turned").Children);
        });
    }

    [Theory, MemberData(nameof(Looks))]
    public void IntoAFoldedRow(string look)
    {
        Run(look, s =>
        {
            Field<HashSet<string>>(s.Preview, "_collapsed").Add("Dot");
            typeof(PlacePreview).GetMethod("RefreshObjectMenu", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(s.Preview, null);
            WindowHarness.Pump();
            Assert.DoesNotContain(s.List.Children.OfType<Button>(), b => b.Content is Panel p && p.Children.OfType<TextBlock>().Any(t => t.Text.EndsWith("  Kid", StringComparison.Ordinal)));

            // Folded, its bottom edge is after it - not first inside, as an unfolded row's.
            Assert.NotNull(s.Drop(s.Obj("B"), "B", "Dot", 0.9));
            Assert.Equal(new[] { "Dot", "B", "A" }, s.Own());
            // Its middle is inside it, last - and it unfolds, the moved row in sight.
            Assert.NotNull(s.Drop(s.Obj("A"), "A", "Dot", 0.5));
            Assert.Equal(new[] { "Kid", "A" }, s.Obj("Dot").Children.Select(c => c.Name));
            Assert.DoesNotContain("Dot", Field<HashSet<string>>(s.Preview, "_collapsed"));
            Assert.NotNull(s.Row("A"));
        });
    }
}
