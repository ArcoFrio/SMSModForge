using System;
using System.IO;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SMSModForge.Model;
using SMSModForge.View.Controls;
using SMSModForge.ViewModel;
using Xunit;
using Path = System.IO.Path;

namespace SMSModForge.Tests;

/// <summary>
/// Picking another character or object in the place preview picks it whole: a character's body, an object's picture -
/// not the part the one picked before had chosen (after 1.10.1, the author: "So if I have Shadow selected in an NPC
/// and move to another NPC, it shouldn't stick to Shadow"). The controls: the same one picked again keeps its part,
/// and (PlacePickAfterUndoTests) Ctrl+Z picking it again keeps it too.
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class PlacePickPartTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-pickpart-" + Guid.NewGuid().ToString("N"));

    public PlacePickPartTests() => Directory.CreateDirectory(Path.Combine(_dir, "Art"));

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

    /// <summary>A place with two guards standing in it, and two signs with an effect each.</summary>
    private void MakePack()
    {
        Png("Art/base.png", 2048, 1136, 40);
        Png("Art/back.png", 2048, 1136, 30);
        Png("Art/npc.png", 220, 420, 90);
        Png("Art/sign.png", 64, 64, 200);
        var pack = PackRepository.CreateEmpty("pickpart.pack");
        pack.Npcs.Add(new NpcDef { Key = "guard", DisplayName = "Guard", Sprite = "Art/npc.png" });
        var place = new PlaceDef { Key = "p", InternalName = "P", DisplayName = "P", BaseSprite = "Art/base.png", SecondarySprite = "Art/back.png" };
        new PlaceViewModel(place);   // its NPCs node
        var npcs = place.GameObjects.Single(g => g.IsNpcRoot).Npcs;
        npcs.Add(new NpcPlacementDef { Npc = "guard", Name = "Left", Body = new NpcTransform { X = -4, Y = -1 } });
        npcs.Add(new NpcPlacementDef { Npc = "guard", Name = "Right", Body = new NpcTransform { X = 4, Y = -1 } });
        place.GameObjects.Add(new GameObjectDef { Name = "SignA", Sprite = "Art/sign.png", X = -2, Y = 3, Effect = EffectDef.ForAPlace("vanilla:rain") });
        place.GameObjects.Add(new GameObjectDef { Name = "SignB", Sprite = "Art/sign.png", X = 2, Y = 3, Effect = EffectDef.ForAPlace("vanilla:rain") });
        pack.Places.Add(place);
        PackRepository.Save(pack, _dir);
    }

    [Fact]
    public void Another_character_or_object_picked_is_picked_whole_not_at_the_part_chosen_before()
    {
        MakePack();
        WindowHarness.Run(window =>
        {
            var vm = (MainViewModel)window.DataContext;
            vm.OpenPackFromPath(_dir);
            ((TabControl)window.FindName("MainTabs")).SelectedIndex = MainTab.Places;
            WindowHarness.Pump();
            vm.SelectedPlace = vm.Places.First();
            WindowHarness.Pump();
            var preview = (PlacePreview)window.FindName("PlacePreviewMain");
            var left = vm.SelectedPlace!.NpcsNode!.Npcs.Single(n => n.Name == "Left");
            var right = vm.SelectedPlace!.NpcsNode!.Npcs.Single(n => n.Name == "Right");

            Assert.True(preview.Pick(left));
            WindowHarness.Pump();
            preview.SetPart(PlacePreview.GizmoPart.Shadow);
            WindowHarness.Pump();
            Assert.Equal(PlacePreview.GizmoPart.Shadow, preview.PickedPart);
            // The control: the same character picked again keeps its part.
            Assert.True(preview.Pick(left));
            WindowHarness.Pump();
            Assert.Equal(PlacePreview.GizmoPart.Shadow, preview.PickedPart);
            // Another: its body.
            Assert.True(preview.Pick(right));
            WindowHarness.Pump();
            Assert.Same(right, preview.PickedRow);
            Assert.Equal(PlacePreview.GizmoPart.Body, preview.PickedPart);
            // And back to the first: its body too - Shadow was the first's choice for as long as it stayed picked.
            Assert.True(preview.Pick(left));
            WindowHarness.Pump();
            Assert.Equal(PlacePreview.GizmoPart.Body, preview.PickedPart);

            // An object's effect, then another object: its picture.
            var signA = vm.SelectedPlace!.GameObjects.Single(g => g.Name == "SignA");
            var signB = vm.SelectedPlace!.GameObjects.Single(g => g.Name == "SignB");
            Assert.True(preview.Pick(signA));
            WindowHarness.Pump();
            preview.SetObjectPart(PlacePreview.ObjectPart.Effect);
            WindowHarness.Pump();
            Assert.Equal(PlacePreview.ObjectPart.Effect, preview.PickedObjectPart);
            Assert.True(preview.Pick(signA));
            WindowHarness.Pump();
            Assert.Equal(PlacePreview.ObjectPart.Effect, preview.PickedObjectPart);
            Assert.True(preview.Pick(signB));
            WindowHarness.Pump();
            Assert.Same(signB, preview.PickedRow);
            Assert.Equal(PlacePreview.ObjectPart.Object, preview.PickedObjectPart);
            // A character's part chosen, then an object, then a character: its body.
            Assert.True(preview.Pick(right));
            WindowHarness.Pump();
            preview.SetPart(PlacePreview.GizmoPart.Shadow);
            Assert.True(preview.Pick(signA));
            WindowHarness.Pump();
            Assert.True(preview.Pick(right));
            WindowHarness.Pump();
            Assert.Equal(PlacePreview.GizmoPart.Body, preview.PickedPart);
        });
    }
}
