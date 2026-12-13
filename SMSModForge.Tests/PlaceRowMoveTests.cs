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
using SMSModForge.Services;
using SMSModForge.Shared;
using SMSModForge.View.Controls;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>
/// A row of the place preview's hierarchy moved under another stays where it is in the picture (the author, after
/// 1.10.1: "We can go with your pick" - Unity's way): its numbers are made again for its new parent. A pack's object
/// outside the NPCs part stands in the world while one inside it composes on its parent, so a group moved across
/// changes how its children are placed too, and they are given numbers that keep them where they were. Measured as
/// drawn: each picture's transform on the world layer, before and after (as PlaceHandlePlacementTests); control: the
/// old numbers put back draw it elsewhere. And what goes with the row: its picked, hidden and folded states, one undo
/// step, the rows of dialogues that named it.
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class PlaceRowMoveTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-rowmove-" + Guid.NewGuid().ToString("N"));

    public PlaceRowMoveTests(ITestOutputHelper o)
    {
        _out = o;
        Directory.CreateDirectory(Path.Combine(_dir, "Art"));
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private void Png(string rel, int w, int h, byte grey)
    {
        var px = new byte[w * h * 4];
        for (int i = 0; i < px.Length; i += 4) { px[i] = px[i + 1] = px[i + 2] = grey; px[i + 3] = 255; }
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4)));
        using var fs = File.Create(Path.Combine(_dir, rel));
        enc.Save(fs);
    }

    private static T Field<T>(object o, string name)
        => (T)typeof(PlacePreview).GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(o)!;

    /// <summary>A place: Dot (with its child Kid) and A, B at the top; in the NPCs object a turned, mirrored, scaled
    /// Turned and the character Guard; a rule switching Kid on by its path.</summary>
    private void Run(Action<MainWindow, MainViewModel, PlacePreview, PlaceViewModel> body)
    {
        Png("Art/base.png", 2048, 1136, 80);
        Png("Art/dot.png", 16, 16, 250);
        Png("Art/kid.png", 12, 12, 200);
        Png("Art/npc.png", 40, 60, 150);
        var pack = PackRepository.CreateEmpty("rowmove.pack");
        pack.Npcs.Add(new NpcDef { Key = "guard", DisplayName = "Guard", Sprite = "Art/npc.png" });
        var place = new PlaceDef
        {
            Key = "p", InternalName = "P", DisplayName = "P", BaseSprite = "Art/base.png",
            GameObjects =
            {
                new GameObjectDef { Name = "Dot", Sprite = "Art/dot.png", X = 5, Y = 2,
                                    Children = { new GameObjectDef { Name = "Kid", Sprite = "Art/kid.png", X = -3, Y = 1 } } },
                new GameObjectDef { Name = "A", X = 1.25f, Y = -0.5f, RotationZ = 10, ScaleX = 1.5f, ScaleY = 0.75f },
                new GameObjectDef { Name = "B" },
            },
        };
        new PlaceViewModel(place);   // its NPCs object
        var npcs = place.GameObjects.Single(g => g.IsNpcRoot);
        npcs.Children.Add(new GameObjectDef { Name = "Turned", X = 2, Y = -1, RotationZ = 30, ScaleX = 2, ScaleY = -2 });
        // Turned and stretched unevenly: a child keeps its place, but a turn of its own under it is a skew no
        // position, turn and size can hold - dropped, as Unity drops it.
        npcs.Children.Add(new GameObjectDef { Name = "Stretched", X = -1, Y = 1, RotationZ = 30, ScaleX = 2, ScaleY = 1 });
        // Flipped to face the other way, as characters' hosts often are.
        npcs.Children.Add(new GameObjectDef { Name = "Flipped", X = 1, Y = 0, ScaleX = -1, ScaleY = 1 });
        npcs.Npcs.Add(new NpcPlacementDef { Npc = "guard", Name = "Guard", Body = new NpcTransform { X = -4, Y = 1 } });
        pack.Places.Add(place);
        var rule = new UpdateRuleDef { Key = "rule" };
        var a = new NodeActionDef { Type = NodeActionTypes.SetGameObjectActive };
        a.Params["kind"] = "GameObjects";
        a.Params["target"] = "Dot > Kid";
        a.Params["overlayLevel"] = "place:p";
        rule.Actions.Add(a);
        pack.IntegrationRules.Add(rule);
        PackRepository.Save(pack, _dir);

        WindowHarness.Run(window =>
        {
            var vm = (MainViewModel)window.DataContext;
            vm.OpenPackFromPath(_dir);
            ((TabControl)window.FindName("MainTabs")).SelectedIndex = MainTab.Places;
            WindowHarness.Pump();
            vm.SelectedPlace = vm.Places.First();
            WindowHarness.Pump();
            var preview = (PlacePreview)window.FindName("PlacePreviewMain");
            try { body(window, vm, preview, vm.SelectedPlace!); }
            finally { typeof(MainViewModel).GetMethod("MarkSaved", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(vm, null); }
        });
    }

    /// <summary>Where the picture of size <paramref name="w"/> x <paramref name="h"/> is drawn: its transform.</summary>
    private static Matrix Drawn(PlacePreview preview, int w, int h)
    {
        WindowHarness.Pump();
        var img = Field<Canvas>(preview, "_worldLayer").Children.OfType<Image>()
            .Single(i => i.Source is BitmapSource b && b.PixelWidth == w && b.PixelHeight == h);
        return ((MatrixTransform)img.RenderTransform).Matrix;
    }

    /// <summary>Where the middle of the picture of size <paramref name="w"/> x <paramref name="h"/> is drawn.</summary>
    private static Point Centre(PlacePreview preview, int w, int h)
    {
        WindowHarness.Pump();
        var img = Field<Canvas>(preview, "_worldLayer").Children.OfType<Image>()
            .Single(i => i.Source is BitmapSource b && b.PixelWidth == w && b.PixelHeight == h);
        return ((MatrixTransform)img.RenderTransform).Matrix.Transform(new Point(img.Width / 2, img.Height / 2));
    }

    [Fact]
    public void UnderAFlippedParentItIsFlippedOnX()
    {
        // The picture is the same either way; the numbers read as a person would set them: flipped on X, not turned
        // half round and flipped on Y. And a flipped row under a flipped parent is not flipped at all.
        Run((window, vm, preview, place) =>
        {
            Matrix dot = Drawn(preview, 16, 16);
            var made = Assert.IsType<GameObjectViewModel>(preview.MoveRow(Named(place.GameObjects, "Dot"), Named(place.GameObjects, "Flipped"), 0));
            Same("Dot, under Flipped", dot, Drawn(preview, 16, 16));
            _out.WriteLine($"Dot under Flipped: rot {made.RotationZ}, scale {made.ScaleX}, {made.ScaleY}");
            Assert.True(made.ScaleX < 0 && made.ScaleY > 0, $"Dot under Flipped is scaled {made.ScaleX}, {made.ScaleY}");
            Assert.True(Math.Abs(made.RotationZ) < 0.01, $"Dot under Flipped is turned {made.RotationZ}");

            // Its flip taken off under Flipped, so it is drawn flipped; moved out to the top it reads as flipped on X.
            made.ScaleX = -made.ScaleX;
            var flippedDot = Drawn(preview, 16, 16);
            var again = Assert.IsType<GameObjectViewModel>(preview.MoveRow(made, null, 0));
            Same("Dot, flipped, at the top", flippedDot, Drawn(preview, 16, 16));
            Assert.True(again.ScaleX < 0 && again.ScaleY > 0 && Math.Abs(again.RotationZ) < 0.01,
                        $"Dot flipped at the top: rot {again.RotationZ}, scale {again.ScaleX}, {again.ScaleY}");
        });
    }

    [Fact]
    public void UnderAStretchedParentItKeepsItsPlace()
    {
        Run((window, vm, preview, place) =>
        {
            Point dot = Centre(preview, 16, 16), kid = Centre(preview, 12, 12);
            var made = Assert.IsType<GameObjectViewModel>(preview.MoveRow(Named(place.GameObjects, "Dot"), Named(place.GameObjects, "Stretched"), 0));
            Point dotNow = Centre(preview, 16, 16), kidNow = Centre(preview, 12, 12);
            _out.WriteLine($"Dot {dot} -> {dotNow}; Kid {kid} -> {kidNow}");
            Assert.True((dot - dotNow).Length < 0.5, $"Dot left its place under Stretched: {dot} -> {dotNow}");
            Assert.True((kid - kidNow).Length < 0.5, $"Kid left its place under Stretched: {kid} -> {kidNow}");
            // Control: its old numbers there put it elsewhere.
            made.X = 5; made.Y = 2;
            Assert.True((dot - Centre(preview, 16, 16)).Length > 5, "with its old numbers under Stretched, Dot is where it was");
        });
    }

    private void Same(string what, Matrix was, Matrix now)
    {
        _out.WriteLine($"{what}: {was} -> {now}");
        Assert.True(Math.Abs(was.OffsetX - now.OffsetX) < 0.5 && Math.Abs(was.OffsetY - now.OffsetY) < 0.5,
                    $"{what} moved in the picture: from ({was.OffsetX:F2}, {was.OffsetY:F2}) to ({now.OffsetX:F2}, {now.OffsetY:F2})");
        double axes = new[] { was.M11 - now.M11, was.M12 - now.M12, was.M21 - now.M21, was.M22 - now.M22 }.Max(Math.Abs);
        double size = new[] { was.M11, was.M12, was.M21, was.M22 }.Max(Math.Abs);
        Assert.True(axes < 0.01 * size, $"{what} turned or changed size in the picture: {was} -> {now}");
    }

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

    private static GameObjectViewModel Named(IEnumerable<GameObjectViewModel> rows, string name) => All(rows).Single(r => r.Name == name);

    [Fact]
    public void IntoATurnedScaledParentAndBackOutItStaysPut()
    {
        Run((window, vm, preview, place) =>
        {
            Matrix dot = Drawn(preview, 16, 16), kid = Drawn(preview, 12, 12);
            var turned = Named(place.GameObjects, "Turned");

            // From the world (the top) into the NPCs part, under an object turned 30 degrees, mirrored and scaled:
            // Dot now composes on Turned, and so does Kid on Dot - both given numbers that keep them where they were.
            var made = Assert.IsType<GameObjectViewModel>(preview.MoveRow(Named(place.GameObjects, "Dot"), turned, int.MaxValue));
            Assert.Contains(made, Named(place.GameObjects, "Turned").Children);
            Same("Dot, into Turned", dot, Drawn(preview, 16, 16));
            Same("Kid, under Dot into Turned", kid, Drawn(preview, 12, 12));
            _out.WriteLine($"Dot's numbers there: {made.X}, {made.Y}, {made.RotationZ}, {made.ScaleX}, {made.ScaleY}");

            // Control: its old numbers put back draw it elsewhere - the numbers are what kept it put.
            float x = made.X, y = made.Y, r = made.RotationZ, sx = made.ScaleX, sy = made.ScaleY;
            made.X = 5; made.Y = 2; made.RotationZ = 0; made.ScaleX = 1; made.ScaleY = 1;
            var elsewhere = Drawn(preview, 16, 16);
            Assert.True(Math.Abs(elsewhere.OffsetX - dot.OffsetX) + Math.Abs(elsewhere.OffsetY - dot.OffsetY) > 5,
                        $"with its old numbers under Turned, Dot is drawn where it was: {elsewhere}");
            made.X = x; made.Y = y; made.RotationZ = r; made.ScaleX = sx; made.ScaleY = sy;
            Same("Dot, its numbers given back", dot, Drawn(preview, 16, 16));

            // Back out to the top: in the world again, where it was, its numbers what they were.
            var back = Assert.IsType<GameObjectViewModel>(preview.MoveRow(made, null, 0));
            Assert.Same(place.GameObjects[0], back);
            Same("Dot, back at the top", dot, Drawn(preview, 16, 16));
            Same("Kid, back at the top under Dot", kid, Drawn(preview, 12, 12));
            Assert.Equal(5, back.X, 3);
            Assert.Equal(2, back.Y, 3);
            Assert.Equal(1, back.ScaleX, 3);
            Assert.Equal(1, back.ScaleY, 3);
        });
    }

    [Fact]
    public void ACharacterBetweenHostsStaysPut()
    {
        Run((window, vm, preview, place) =>
        {
            Matrix guard = Drawn(preview, 40, 60);
            var placed = place.NpcsNode.Npcs.Single(n => n.Model.Name == "Guard");
            var made = Assert.IsType<NpcPlacementViewModel>(preview.MoveRow(placed, Named(place.GameObjects, "Turned"), 0));
            Assert.Same(placed.Model, made.Model);
            Same("Guard, onto Turned", guard, Drawn(preview, 40, 60));
            // Control: its old body put back draws it elsewhere.
            float x = made.Body.X, y = made.Body.Y;
            made.Body.X = -4; made.Body.Y = 1;
            var elsewhere = Drawn(preview, 40, 60);
            Assert.True(Math.Abs(elsewhere.OffsetX - guard.OffsetX) + Math.Abs(elsewhere.OffsetY - guard.OffsetY) > 5,
                        $"with its old body on Turned, Guard is drawn where it was: {elsewhere}");
            made.Body.X = x; made.Body.Y = y;
        });
    }

    [Fact]
    public void AReorderLeavesTheNumbersAlone()
    {
        Run((window, vm, preview, place) =>
        {
            var a = Named(place.GameObjects, "A");
            int b = place.GameObjects.IndexOf(Named(place.GameObjects, "B"));
            var made = Assert.IsType<GameObjectViewModel>(preview.MoveRow(a, null, b + 1));
            Assert.Equal(b, place.GameObjects.IndexOf(made));
            Assert.Equal(1.25f, made.X);
            Assert.Equal(-0.5f, made.Y);
            Assert.Equal(10f, made.RotationZ);
            Assert.Equal(1.5f, made.ScaleX);
            Assert.Equal(0.75f, made.ScaleY);
        });
    }

    [Fact]
    public void ItIsPickedInSightAndItsStatesGoWithIt()
    {
        Run((window, vm, preview, place) =>
        {
            var hidden = Field<HashSet<string>>(preview, "_hidden");
            var folded = Field<HashSet<string>>(preview, "_collapsed");
            hidden.Add("Dot/Kid");
            folded.Add("Dot");
            folded.Add("NPCs/Turned");
            // Control: a path the move does not touch keeps its state where it is.
            hidden.Add("B");

            var made = preview.MoveRow(Named(place.GameObjects, "Dot"), Named(place.GameObjects, "Turned"), 0);
            Assert.NotNull(made);
            Assert.Same(made, preview.PickedRow);
            Assert.Contains("NPCs/Turned/Dot/Kid", hidden);
            Assert.DoesNotContain("Dot/Kid", hidden);
            Assert.Contains("NPCs/Turned/Dot", folded);
            Assert.DoesNotContain("Dot", folded);
            Assert.DoesNotContain("NPCs/Turned", folded);   // unfolded, so the moved row is in sight
            Assert.Contains("B", hidden);
        });
    }

    [Fact]
    public void OneUndoPutsItBackAndDialoguesAreTold()
    {
        Run((window, vm, preview, place) =>
        {
            vm.Undo.Checkpoint();
            string before = PackRepository.Serialize(vm.Pack);
            int depth = vm.Undo.Depth;
            var kid = Named(place.GameObjects, "Kid");
            Assert.NotNull(preview.MoveRow(kid, Named(place.GameObjects, "Turned"), 0));
            WindowHarness.Pump();
            string after = PackRepository.Serialize(vm.Pack);
            Assert.NotEqual(before, after);
            Assert.Equal(depth + 1, vm.Undo.Depth);

            var row = vm.Pack.IntegrationRules.Single().Actions.Single();
            Assert.Equal("NPCs > Turned > Kid", row.Params["target"]);
            Assert.Contains("Kid", vm.LastMoveSummary);

            RealKeys.Press(window, Key.Z, ModifierKeys.Control);
            WindowHarness.Pump();
            Assert.Equal(before, PackRepository.Serialize(vm.Pack));
            Assert.Equal(depth, vm.Undo.Depth);
            RealKeys.Press(window, Key.Y, ModifierKeys.Control);
            WindowHarness.Pump();
            Assert.Equal(after, PackRepository.Serialize(vm.Pack));
        });
    }
}
