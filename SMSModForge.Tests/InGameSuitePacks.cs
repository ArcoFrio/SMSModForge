using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SMSModForge.Localization;
using SMSModForge.Model;
using SMSModForge.Rendering;
using SMSModForge.Shared;

namespace SMSModForge.Tests;

/// <summary>
/// The packs the in-game suite plays (1.8.0, 12.13), made the way an author's
/// are - the editor's model, saved and exported by the editor's own code - so
/// what the game is given is what an author would give it. Each area's pack
/// says beside it what the game must show; <see cref="InGameSuiteTests"/>
/// reads it back.
/// <para/>
/// Nothing here starts on its own: whatever a check needs to happen is done
/// by the check, through the bridge.
/// </summary>
internal static partial class InGameSuitePacks
{
    /// <summary>The pack ids the suite installs, and nothing else is left in
    /// the test copy's Mods.</summary>
    public static readonly string[] Ids = { "gamecheck", "gameorder", World.Id, Story.Id, Quests.Id, Rules.Id, Saving.Id, Talk.Id, Looks.Id, BareNames.Id, Effects.Id, Ambience.Id, Steps.Id };

    /// <summary>Exports every pack into the test copy's Mods folder, which the
    /// suite owns: a pack left there by anything else is taken out.</summary>
    public static List<string> ExportInto(string mods, string scratch)
    {
        Directory.CreateDirectory(mods);
        var said = new List<string>();
        foreach (var stale in Directory.GetFiles(mods, "*" + PackExporter.FileExtension))
            if (!Ids.Contains(Path.GetFileNameWithoutExtension(stale), StringComparer.OrdinalIgnoreCase))
            {
                File.Delete(stale);
                said.Add("took out " + Path.GetFileName(stale));
            }
        void Export(ModPack pack, string folder, Action<ModPack, string>? alongside = null)
        {
            PackRepository.Save(pack, folder);
            alongside?.Invoke(pack, folder);
            var result = PackExporter.Export(folder, Path.Combine(mods, pack.PackId + PackExporter.FileExtension));
            said.Add($"{pack.PackId}: {result}");
        }
        string Folder(string id) { var f = Path.Combine(scratch, id); Directory.CreateDirectory(f); return f; }
        Export(InGameCheckPacksTests.GameCheck(Folder("gamecheck")), Folder("gamecheck"));
        Export(InGameCheckPacksTests.GameOrder(), Folder("gameorder"));
        Export(World.Make(Folder(World.Id)), Folder(World.Id));
        Export(Story.Make(Folder(Story.Id)), Folder(Story.Id));
        Export(Quests.Make(), Folder(Quests.Id));
        Export(Rules.Make(), Folder(Rules.Id));
        Export(Saving.Make(), Folder(Saving.Id));
        Export(Talk.Make(Folder(Talk.Id)), Folder(Talk.Id), Talk.Translate);
        Export(Looks.Make(Folder(Looks.Id)), Folder(Looks.Id));
        Export(BareNames.Make(), Folder(BareNames.Id));
        Export(Effects.Make(Folder(Effects.Id)), Folder(Effects.Id));
        Export(Ambience.Make(Folder(Ambience.Id)), Folder(Ambience.Id));
        Export(Steps.Make(Folder(Steps.Id)), Folder(Steps.Id));
        return said;
    }

    // ── The pieces packs are made of ────────────────────────────────────

    /// <summary>A PNG of one colour, written into the pack.</summary>
    /// <summary>One of the tutorials' practice pictures, inside their folder (I2).</summary>
    public const string PracticeScene = "Scenes/Dummy/DummyScene01.png";

    /// <summary>A file of the tutorials' practice art copied into the pack as a tutorial copies it; its path in
    /// the pack.</summary>
    public static string PracticeArt(string packFolder, string inside)
    {
        string to = Path.Combine(packFolder, TutorialArt.Folder, inside.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        File.Copy(Path.Combine(SMSModForge.Tutorials.TutorialAssets.SourceRoot, inside.Replace('/', Path.DirectorySeparatorChar)), to, true);
        return TutorialArt.Folder + "/" + inside;
    }

    public static string Png(string packFolder, string rel, int w, int h, Color colour)
    {
        var pixels = new byte[w * h * 4];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = colour.B; pixels[i + 1] = colour.G; pixels[i + 2] = colour.R; pixels[i + 3] = colour.A;
        }
        var bitmap = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
        string path = Path.Combine(packFolder, rel.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        png.Save(file);
        return rel;
    }

    /// <summary>A picture written into the pack from a colour for each pixel
    /// (x right, y down, as the file lies), straight alpha.</summary>
    public static string PngOf(string packFolder, string rel, int w, int h, Func<int, int, Color> at)
    {
        var pixels = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var c = at(x, y);
                int i = (y * w + x) * 4;
                pixels[i] = c.B; pixels[i + 1] = c.G; pixels[i + 2] = c.R; pixels[i + 3] = c.A;
            }
        var bitmap = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
        string path = Path.Combine(packFolder, rel.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        png.Save(file);
        return rel;
    }

    /// <summary>A GIF whose frames are each one colour, written into the pack (no delays
    /// of its own: it plays at the default 0.1 s a frame). Saving the pack decodes it.</summary>
    public static string Gif(string packFolder, string rel, int w, int h, params Color[] frames)
    {
        var gif = new GifBitmapEncoder();
        foreach (var colour in frames)
        {
            var pixels = new byte[w * h * 4];
            for (int i = 0; i < pixels.Length; i += 4)
            {
                pixels[i] = colour.B; pixels[i + 1] = colour.G; pixels[i + 2] = colour.R; pixels[i + 3] = 255;
            }
            gif.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4)));
        }
        string path = Path.Combine(packFolder, rel.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var file = File.Create(path);
        gif.Save(file);
        return rel;
    }

    public static NodeConditionDef Is(string variable, string value) => new()
    {
        Type = NodeConditionTypes.VariableCompare,
        Params = { ["source"] = "pack", ["name"] = variable, ["comparison"] = "equals", ["value"] = value },
    };

    public static NodeActionDef Act(string type, params (string Key, string Value)[] p)
    {
        var a = new NodeActionDef { Type = type };
        foreach (var (k, v) in p) a.Params[k] = v;
        return a;
    }

    /// <summary>The objects <see cref="MovingThings"/> moves, as they are built.</summary>
    public static IEnumerable<GameObjectDef> ThingsToMove(string lamp, string sign) => new[]
    {
        new GameObjectDef { Name = "Lamp", Sprite = lamp, X = 1.5f, Y = -2f, RotationZ = 15f, ScaleX = 2f, SortingOrder = 3 },
        new GameObjectDef { Name = "Hidden", Sprite = lamp, StartActive = false },
        new GameObjectDef { Name = "Holder", Children = { new GameObjectDef { Name = "Inner", Sprite = sign, X = 4f, Y = 1f } } },
    };

    /// <summary>Actions on a room's objects, as a line of a conversation does them, with the four actions packs had for it before
    /// 2.0.0: <c>suiteworld</c> plays them as they are, as a pack exported back then does, and <c>suitesteps</c> as they become
    /// when the editor opens one.</summary>
    public static IEnumerable<DialogueDef> MovingThings(string room, string sign)
    {
        NodeActionDef On(string type, string target, params (string Key, string Value)[] more)
        {
            var a = Act(type, ("kind", "GameObjects"), ("target", target), ("overlayLevel", "self:" + room));
            foreach (var (k, v) in more) a.Params[k] = v;
            return a;
        }
        yield return Script("moves", "Things move.",
            On(NodeActionTypes.MoveGameObject, "Lamp", ("x", "3"), ("y", "-1"), ("seconds", "0.3")),
            On(NodeActionTypes.FadeSprite, "Inner", ("to", "0.25"), ("seconds", "0.2")),
            On(NodeActionTypes.SetSprite, "Hidden", ("sprite", sign)),
            On(NodeActionTypes.SetGameObjectActive, "Hidden", ("active", "true")),
            On(NodeActionTypes.SpinGameObject, "Holder", ("speed", "90"), ("enable", "true")));
        yield return Script("back", "Things go back.",
            On(NodeActionTypes.MoveGameObject, "Lamp", ("home", "true"), ("seconds", "0.2")),
            On(NodeActionTypes.SpinGameObject, "Holder", ("enable", "false")));
        // A picture framed as the game frames one: Inner to x 0.5 at twice
        // its size over 1.5 s, its y left as it is; the Lamp moved (held)
        // and then placed, which lets it go.
        yield return Script("frame", "Zoom in.",
            On(NodeActionTypes.TransformGameObject, "Inner", ("x", "0.5"), ("y", ""), ("scale", "2"), ("seconds", "1.5")),
            On(NodeActionTypes.MoveGameObject, "Lamp", ("x", "3"), ("y", "-1"), ("seconds", "0")),
            On(NodeActionTypes.TransformGameObject, "Lamp", ("x", "7")));
        yield return Script("unframe", "Zoom out.",
            On(NodeActionTypes.TransformGameObject, "Inner", ("x", "4"), ("scale", "1")),
            On(NodeActionTypes.TransformGameObject, "Lamp", ("x", "1.5"), ("y", "-2")));
    }

    public static NodeActionDef Add(string variable, int by = 1)
        => Act(NodeActionTypes.IncrementVariable, ("name", variable), ("delta", by.ToString()));

    public static PackVariableDef Var(string name, PackVariableType type, string value, bool persisted = false)
        => new() { Name = name, Type = type, DefaultValue = value, Persisted = persisted };

    // ── Places, their GameObjects, the game's levels, journeys ──────────

    /// <summary>
    /// <c>suiteworld</c>: a place of its own, and three of the game's levels.
    /// <list type="bullet">
    ///   <item>Place <c>checkroom</c> (map <c>&lt;n&gt;_CheckRoom</c>): its art
    ///   2048x1136 painted #204060 and its backdrop <c>CheckRoom_Secondary</c>
    ///   #102030; on it <c>Lamp</c> (64x32, at 1.5,-2, turned 15, twice as
    ///   wide, order 3), <c>Hidden</c> (starts off), <c>Sign</c> (on while
    ///   <c>signOn</c> is true), the container <c>Holder</c> with <c>Inner</c>
    ///   under it, and in its NPCs <c>Walker</c> (local 2,-1, order 5, eyes,
    ///   shadow, reflection) and <c>Ghost</c> (out while <c>ghostOn</c> is
    ///   true). Arriving adds 1 to <c>entered</c>, leaving 1 to <c>left</c>.
    ///   Its buttons: to the Storage Room, and one shown only while
    ///   <c>navOk</c> is true.</item>
    ///   <item>The Hiking Path's start, never visited: <c>HikeMark</c> made on it
    ///   at 2,1; its own <c>Light 2D</c> moved to 0.25,0.5 (a bound node that asks
    ///   to); its own <c>NPCs</c> bound with nothing asked of it but a child,
    ///   <c>NpcsMark</c> - so it must stay exactly where the game has it. Not the
    ///   Beach (1.9.2): the Beach is a bust preview's backdrop, captured in this
    ///   test copy, and its lamp was captured where this pack had moved it.</item>
    ///   <item>The Beach: a button to the room, <c>Check Room</c>.</item>
    ///   <item>The Storage Room (quiet: nobody talks as you arrive): a button
    ///   back to the room.</item>
    ///   <item>The World Map: <c>Map Room</c> in the Seaside district, to the
    ///   room, while <c>mapOk</c> is true.</item>
    ///   <item>Conversation <c>moves</c>: Lamp to 3,-1, Inner faded to 0.25,
    ///   Hidden given the sign's picture and switched on, Holder spun at 90
    ///   degrees a second; <c>back</c>: Lamp home, the spin stopped.</item>
    ///   <item>Downtown, whose crowd the game puts right on arrival:
    ///   <c>TownWalker</c> among it, out while <c>townNpc</c> is true.</item>
    /// </list>
    /// </summary>
    public static class World
    {
        public const string Id = "suiteworld";
        public const string Room = "checkroom", RoomObject = "CheckRoom";
        public const string Store = "32_StorageRoom", Town = "26_Downtown";
        /// <summary>The game's level the pack's bound objects are checked on (B4): one with a Light 2D and NPCs of
        /// its own, and no bust preview's backdrop (1.9.2).</summary>
        public const string Hike = "138_HikingPath_Start";

        /// <summary>The World Map's look the pack sets (2.0.0, B8): its own picture, a shorter fade, wider rings.</summary>
        public const string MapPicture = "Art/map.png";
        /// <summary>Seaside's own picture on the map (2.0.0, MA3), in the game's part for Seaside.</summary>
        public const string MapButtonPicture = "Art/fuel.png";
        public const string SeasidePicture = "Art/seaside.png", SeasidePart = "Part1 (2)";
        public const int SeasidePictureWidth = 64, SeasidePictureHeight = 48;
        public const int MapPictureWidth = 320, MapPictureHeight = 180;
        public const float MapFade = 0.4f, MapRingRadius = 160f;
        /// <summary>The map's screen the pack restyles in the UI tab, and the tint it gives Seaside's ring buttons
        /// (all but Return): the pack's own button in that ring takes it too.</summary>
        public const string MapScreen = "vanillaui:World_Map/Canvas/Core", RingTint = "#33CC99FF";

        /// <summary>The room's copies of the game's objects, and the game's
        /// effect the second is a copy of.</summary>
        public const string PlantCopy = "PlantCopy", HeartsCopy = "SuiteHearts",
                            HeartsEffect = "CFXR2 Expression Loving (Timed)", PlantLevel = "8_Pool";

        /// <summary>The Pool's potted plant - a prop with a picture and no
        /// scripts - as the editor's catalogue of the game's levels names it.</summary>
        public static string PlantSource()
            => VanillaLevelCatalog.RootChildren(VanillaLevelCatalog.FindLevel(PlantLevel))
                   .First(n => n.SpriteRenderer?.Sprite == "PottedPlant").Name;

        /// <summary>The game's character the pack adopts, and her two busts:
        /// the one given the pack's picture, and one left as the game has it.</summary>
        public const string Adopted = "Samantha";
        public static string OverriddenBust = "", UntouchedBust = "";

        public static ModPack Make(string folder)
        {
            var pack = PackRepository.CreateEmpty(Id);
            pack.PackId = Id;
            pack.Variables.Add(Var("entered", PackVariableType.Int, "0"));
            pack.Variables.Add(Var("left", PackVariableType.Int, "0"));
            pack.Variables.Add(Var("signOn", PackVariableType.Bool, "false"));
            pack.Variables.Add(Var("navOk", PackVariableType.Bool, "false"));
            pack.Variables.Add(Var("ghostOn", PackVariableType.Bool, "false"));
            pack.Variables.Add(Var("townNpc", PackVariableType.Bool, "true"));
            pack.Variables.Add(Var("mapOk", PackVariableType.Bool, "false"));
            pack.Variables.Add(Var("never", PackVariableType.Bool, "false"));

            string art = Png(folder, "Art/room.png", 2048, 1136, Color.FromRgb(0x20, 0x40, 0x60));
            string back = Png(folder, "Art/room2.png", 2048, 1136, Color.FromRgb(0x10, 0x20, 0x30));
            string lamp = Png(folder, "Art/lamp.png", 64, 32, Color.FromRgb(0xFF, 0xCC, 0x00));
            string sign = Png(folder, "Art/sign.png", 40, 40, Color.FromRgb(0xCC, 0x22, 0x22));

            // An NPC: a pose, eyes that blink, a shadow and a floor reflection.
            pack.Npcs.Add(new NpcDef
            {
                Key = "walker", DisplayName = "Walker",
                Sprite = Png(folder, "Npcs/walker.png", 120, 300, Color.FromRgb(0x33, 0xAA, 0x55)),
                Blink = { Sprite = Png(folder, "Npcs/walker_blink.png", 20, 10, Color.FromRgb(0x00, 0x00, 0x00)) },
                Reflection = { Enabled = true },
            });

            var things = ThingsToMove(lamp, sign).ToList();
            var room = new PlaceDef
            {
                Key = Room, InternalName = RoomObject, DisplayName = "Check Room",
                BaseSprite = art, SecondarySprite = back,
                GameObjects =
                {
                    things[0], things[1],
                    new GameObjectDef { Name = "Sign", Sprite = sign, X = -3f, ActiveConditions = { Is("signOn", "true") } },
                    things[2],
                    // Copies of the game's objects: the Pool's potted plant,
                    // here at 3,2; and the game's hearts effect, beside the
                    // original, its particles and its Hearts' recoloured.
                    new GameObjectDef { Name = PlantCopy, CopyOf = "5_Levels/" + PlantLevel + "/" + PlantSource(), OverrideTransform = true, X = 3f, Y = 2f,
                                        OverrideParallax = true, ParallaxStrength = 0.25f },
                    new GameObjectDef
                    {
                        Name = HeartsCopy, CopyOf = "6_Effects/" + HeartsEffect, CopyBeside = true, ParticleColor = "#FF99E6",
                        Children = { new GameObjectDef { Name = "Hearts", Bind = true, ParticleColor = "#FF59B3" } },
                    },
                    new GameObjectDef
                    {
                        Name = "NPCs", Role = GameObjectDef.RoleNpcRoot,
                        Npcs =
                        {
                            new NpcPlacementDef { Npc = "walker", Name = "Walker", StartActive = true, SortingOrder = 5,
                                                  Body = new NpcTransform { X = 2f, Y = -1f } },
                            new NpcPlacementDef { Npc = "walker", Name = "Ghost", StartActive = false,
                                                  ActiveConditions = { Is("ghostOn", "true") } },
                        },
                    },
                },
                OnEnter = { new LevelHookDef { Actions = { Add("entered") } } },
                OnExit = { new LevelHookDef { Actions = { Add("left") } } },
                NavigatorButtons =
                {
                    new NavigatorButtonDef { Target = "vanilla:" + Store, Label = "Check Store" },
                    new NavigatorButtonDef { Target = "vanilla:" + Store, Label = "Check Gated", Conditions = { Is("navOk", "true") } },
                },
            };
            pack.Places.Add(room);

            // One of the game's characters adopted as the editor adopts one,
            // with a picture of the pack's over her first outfit's body.
            var samantha = VanillaCastSeed.Make(VanillaCharacters.Find(Adopted) ?? throw new InvalidOperationException("No " + Adopted + " among the game's characters."));
            if (samantha.Outfits.Count < 2) throw new InvalidOperationException(Adopted + " has fewer than two outfits.");
            samantha.Outfits[0].SpriteOverrides.Add(new SpriteOverrideDef
            {
                Slot = SpriteSlotNames.Base,
                Sprite = Png(folder, "Busts/override.png", 256, 512, Color.FromRgb(0xAA, 0x33, 0xAA)),
            });
            OverriddenBust = samantha.Outfits[0].GameObjectName;
            UntouchedBust = samantha.Outfits[1].GameObjectName;
            pack.Characters.Add(samantha);

            pack.Dialogues.AddRange(MovingThings(Room, sign));

            // Journeys asked for from a line: to the room, to the Storage
            // Room (one of the game's), and to the Storage Room again - where
            // the player already is.
            pack.Dialogues.Add(Script("goroom", "Off to the room.", Act(NodeActionTypes.Travel, ("target", "place:" + Room))));
            pack.Dialogues.Add(Script("gostore", "Off to the store.", Act(NodeActionTypes.Travel, ("target", "vanilla:" + Store))));
            pack.Dialogues.Add(Script("gostoreagain", "The store again.", Act(NodeActionTypes.Travel, ("target", "vanilla:" + Store))));

            // On the World Map, in the Seaside district, once mapOk is true.
            pack.MapButtons.Add(new MapButtonDef { Target = "self:" + Room, District = "Seaside", Label = "Map Room",
                                                   Conditions = { Is("mapOk", "true") } });
            // The game's own buttons on it (2.0.0, B10): one led elsewhere, with words, a picture, a track and a place of
            // its own; one off the map; one shown while the game has it locked; one gated on trailOk that starts a track
            // on the game's own journey; a district moved and named anew, one taken off, and the one the game never shows.
            pack.Variables.Add(Var("trailOk", PackVariableType.Bool, "false"));
            pack.GameMapButtons.Add(new GameMapButtonDef { Source = GameMapButtonDef.Rings + "Shopside/Gasstation", Label = "Fuel Stop", Target = "self:" + Room,
                                                           Music = InGameCheckPacksTests.ControlTrack, Place = 1,
                                                           Picture = Png(folder, MapButtonPicture, 64, 48, Color.FromRgb(0x22, 0x88, 0xEE)) });
            pack.GameMapButtons.Add(new GameMapButtonDef { Source = GameMapButtonDef.Rings + "Downtown/Streets", Hidden = true });
            pack.GameMapButtons.Add(new GameMapButtonDef { Source = GameMapButtonDef.Rings + "Downtown/Hospital", IgnoreLock = true });
            pack.GameMapButtons.Add(new GameMapButtonDef { Source = GameMapButtonDef.Rings + "Evergreen/Trail", Music = VanillaMusic.Default,
                                                           Conditions = { Is("trailOk", "true") } });
            pack.GameMapButtons.Add(new GameMapButtonDef { Source = GameMapButtonDef.Districts + "Suburbs", Label = "Old Town", X = -300, Y = 40 });
            pack.GameMapButtons.Add(new GameMapButtonDef { Source = GameMapButtonDef.Districts + "Plainview", Hidden = true });
            pack.GameMapButtons.Add(new GameMapButtonDef { Source = GameMapButtonDef.Districts + "Canyon", IgnoreLock = true });
            // The map's own look (2.0.0, B8).
            pack.MapLook = new MapLookDef
            {
                Picture = Png(folder, MapPicture, MapPictureWidth, MapPictureHeight, Color.FromRgb(0x44, 0x66, 0x22)),
                FadeSeconds = MapFade,
                RingRadius = MapRingRadius,
                PartPictures = { [SeasidePart] = Png(folder, SeasidePicture, SeasidePictureWidth, SeasidePictureHeight, Color.FromRgb(0xEE, 0x22, 0xCC)) },
            };
            // Seaside's ring restyled in the UI tab, as "Restyle the map's buttons" opens it.
            var mapScreen = VanillaUiCatalog.Find(MapScreen) ?? throw new InvalidOperationException("No " + MapScreen + " in the editor's catalogue.");
            var mapRoot = VanillaUiSeed.FromBase(VanillaUiLibrary.Node(mapScreen)!);
            static IEnumerable<UiNodeDef> All(UiNodeDef n) => new[] { n }.Concat(n.Children.SelectMany(All));
            var ring = All(mapRoot).Where(n => n.Bind.StartsWith("Radial_Buttons/Seaside/", StringComparison.Ordinal)
                                               && n.Bind.Count(c => c == '/') == 2 && !n.Bind.EndsWith("/Return", StringComparison.Ordinal)
                                               && n.Image != null).ToList();
            if (ring.Count == 0) throw new InvalidOperationException(MapScreen + " has no Seaside ring buttons with a picture.");
            foreach (var n in ring) n.Image!.Tint = RingTint;
            pack.Uis.Add(new UiDef { Id = "maprings", Name = "Map rings", Source = mapScreen.Token, Nodes = { mapRoot } });

            pack.VanillaExtensions.Add(new VanillaPlaceExtensionDef
            {
                Source = "vanilla:14_Beach",
                NavigatorButtons = { new NavigatorButtonDef { Target = "self:" + Room, Label = "Check Room" } },
            });
            // A level that is no backdrop (1.9.2): the Beach is one, captured in this copy of the game.
            pack.VanillaExtensions.Add(new VanillaPlaceExtensionDef
            {
                Source = "vanilla:" + World.Hike,
                GameObjects =
                {
                    new GameObjectDef { Name = "HikeMark", Sprite = sign, X = 2f, Y = 1f },
                    new GameObjectDef { Name = "Light 2D", Bind = true, OverrideTransform = true, X = 0.25f, Y = 0.5f },
                    new GameObjectDef
                    {
                        Name = "NPCs", Bind = true,
                        Children = { new GameObjectDef { Name = "NpcsMark", Sprite = sign } },
                    },
                },
            });
            // Bound nodes as the editor makes them: seeded from the game's own
            // level, so one asked for nothing keeps what the game has.
            Seed(pack.VanillaExtensions[^1]);

            // The Storage Room - quiet: nobody starts talking as you arrive -
            // with the way back to the room.
            pack.VanillaExtensions.Add(new VanillaPlaceExtensionDef
            {
                Source = "vanilla:" + Store,
                NavigatorButtons = { new NavigatorButtonDef { Target = "self:" + Room, Label = "Check Room" } },
            });

            // Downtown, whose own crowd is put right as somebody arrives: every
            // child of its NPCs object off, then one group back on.
            pack.VanillaExtensions.Add(new VanillaPlaceExtensionDef
            {
                Source = "vanilla:" + Town,
                GameObjects =
                {
                    new GameObjectDef
                    {
                        Name = "NPCs", Bind = true,
                        Npcs = { new NpcPlacementDef { Npc = "walker", Name = "TownWalker", StartActive = true,
                                                       ActiveConditions = { Is("townNpc", "true") } } },
                    },
                },
            });
            Seed(pack.VanillaExtensions[^1]);
            return pack;
        }

        /// <summary>What the editor does to an extension's bound nodes as it
        /// opens one: each anchored to the object the game has.</summary>
        private static void Seed(VanillaPlaceExtensionDef ext)
        {
            var level = VanillaLevelCatalog.FindLevelByToken(ext.Source)
                        ?? throw new InvalidOperationException("The editor's catalog has no " + ext.Source);
            foreach (var node in ext.GameObjects.Where(n => n.Bind))
                VanillaDelta.Rebase(node, VanillaLevelCatalog.FindNode(level, node.Name)
                                          ?? throw new InvalidOperationException(ext.Source + " has no " + node.Name), level);
        }
    }

    // ── Wallpaper packs that come and go (W7) ───────────────────────────

    /// <summary>A pack of wallpapers, each one colour, always offered. Not one of the suite's packs: a check puts it
    /// in the test copy's Mods, and takes it out again, while the game runs.</summary>
    public static void WallpaperPack(string id, string folder, string mods, params (string Key, Color Colour)[] wallpapers)
    {
        Directory.CreateDirectory(folder);
        var pack = new ModPack { PackId = id, Version = "1.0.0" };
        foreach (var (key, colour) in wallpapers)
            pack.Wallpapers.Add(new WallpaperDef { Key = key, DisplayName = key, SpritePath = Png(folder, "Wallpapers/" + key + ".png", 192, 108, colour) });
        PackRepository.Save(pack, folder);
        PackExporter.Export(folder, Path.Combine(mods, id + PackExporter.FileExtension));
    }

    // ── What the busy wallpapers are painted with (E6) ──────────────────

    /// <summary>A grid over colours that differ everywhere: a picture out of its place, or the wrong way round, shows.</summary>
    public static Color BusyPicture(double x, double y)
        => Near(x * 16) || Near(y * 9) ? Color.FromRgb(0xF0, 0xF0, 0xE0) : Color.FromRgb((byte)(40 + 180 * x), (byte)(60 + 60 * y), (byte)(200 - 150 * x));

    public static Color BusyNight(double x, double y)
        => Near(x * 8) || Near(y * 5) ? Color.FromRgb(0x50, 0x60, 0x90) : Color.FromRgb((byte)(20 + 40 * x), (byte)(20 + 30 * y), 70);

    /// <summary>Bars with nothing between them, half seen through.</summary>
    public static Color BusyLayer(double x, double y)
        => Math.Abs(x * 6 - Math.Round(x * 6)) < 0.12 && y > 0.4 ? Color.FromArgb(0x80, 0x20, 0xD0, 0x50) : Color.FromArgb(0, 0, 0, 0);

    /// <summary>Its left half bounces, waves and shakes.</summary>
    public static Color JigglyMask(double x, double y) => x < 0.5 ? Color.FromArgb(0xFF, 0xFF, 0xC0, 0x80) : Color.FromArgb(0, 0, 0, 0);

    public static JiggleParams JigglyParams => new() { Strength = -0.04f, NoiseStrength = 0.06f };

    /// <summary>A video of a second, 64 x 36: half red (#DD2222), half blue (#2222DD). Made by ffmpeg, kept here so that no
    /// check needs it.</summary>
    public static string TinyVideo(string packFolder, string rel)
    {
        string path = Path.Combine(packFolder, rel.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, Convert.FromBase64String(
          "AAAAIGZ0eXBpc29tAAACAGlzb21pc28yYXZjMW1wNDEAAAOHbW9vdgAAAGxtdmhkAAAAAAAAAAAAAAAAAAAD6AAAA+gAAQAAAQAAAAAAAAAAAAAAAAEAAAAAAAAAAAAAAAAAAAABAAAAAAAAAAAAAA" +
          "AAAABAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAgAAAtZ0cmFrAAAAXHRraGQAAAADAAAAAAAAAAAAAAABAAAAAAAAA+gAAAAAAAAAAAAAAAAAAAAAAAEAAAAAAAAAAAAAAAAAAAABAAAA" +
          "AAAAAAAAAAAAAABAAAAAAEAAAAAkAAAAAAAkZWR0cwAAABxlbHN0AAAAAAAAAAEAAAPoAAAIAAABAAAAAAJObWRpYQAAACBtZGhkAAAAAAAAAAAAAAAAAAAoAAAAKABVxAAAAAAALWhkbHIAAAAAAA" +
          "AAAHZpZGUAAAAAAAAAAAAAAABWaWRlb0hhbmRsZXIAAAAB+W1pbmYAAAAUdm1oZAAAAAEAAAAAAAAAAAAAACRkaW5mAAAAHGRyZWYAAAAAAAAAAQAAAAx1cmwgAAAAAQAAAblzdGJsAAAAwXN0c2QA" +
          "AAAAAAAAAQAAALFhdmMxAAAAAAAAAAEAAAAAAAAAAAAAAAAAAAAAAEAAJABIAAAASAAAAAAAAAABDExhdmMgbGlieDI2NAAAAAAAAAAAAAAAAAAAAAAAAAAAGP//AAAAN2F2Y0MBZAAK/+EAGmdkAA" +
          "qscgREf58BEAAAAwAQAAADAUDxIlhGAQAGaOhDjyyL/fj4AAAAABBwYXNwAAAAAQAAAAEAAAAUYnRydAAAAAAAABu4AAAAAAAAABhzdHRzAAAAAAAAAAEAAAAKAAAEAAAAABRzdHNzAAAAAAAAAAEA" +
          "AAABAAAAWGN0dHMAAAAAAAAACQAAAAEAAAgAAAAAAQAAFAAAAAABAAAIAAAAAAEAAAAAAAAAAQAABAAAAAABAAAYAAAAAAEAAAgAAAAAAQAAAAAAAAACAAAEAAAAABxzdHNjAAAAAAAAAAEAAAABAA" +
          "AACgAAAAEAAAA8c3RzegAAAAAAAAAAAAAACgAAAtwAAAAPAAAADAAAAA0AAAANAAAAIwAAABkAAAAQAAAADQAAAA0AAAAUc3RjbwAAAAAAAAABAAADtwAAAD11ZHRhAAAANW1ldGEAAAAAAAAAIWhk" +
          "bHIAAAAAAAAAAG1kaXJhcHBsAAAAAAAAAAAAAAAACGlsc3QAAAAIZnJlZQAAA39tZGF0AAACsAYF//+s3EXpvebZSLeWLNgg2SPu73gyNjQgLSBjb3JlIDE2NSByMzIyMyAwNDgwY2IwIC0gSC4yNj" +
          "QvTVBFRy00IEFWQyBjb2RlYyAtIENvcHlsZWZ0IDIwMDMtMjAyNSAtIGh0dHA6Ly93d3cudmlkZW9sYW4ub3JnL3gyNjQuaHRtbCAtIG9wdGlvbnM6IGNhYmFjPTEgcmVmPTE2IGRlYmxvY2s9MTow" +
          "OjAgYW5hbHlzZT0weDM6MHgxMzMgbWU9dW1oIHN1Ym1lPTEwIHBzeT0xIHBzeV9yZD0xLjAwOjAuMDAgbWl4ZWRfcmVmPTEgbWVfcmFuZ2U9MjQgY2hyb21hX21lPTEgdHJlbGxpcz0yIDh4OGRjdD" +
          "0xIGNxbT0wIGRlYWR6b25lPTIxLDExIGZhc3RfcHNraXA9MSBjaHJvbWFfcXBfb2Zmc2V0PS0yIHRocmVhZHM9MSBsb29rYWhlYWRfdGhyZWFkcz0xIHNsaWNlZF90aHJlYWRzPTAgbnI9MCBkZWNp" +
          "bWF0ZT0xIGludGVybGFjZWQ9MCBibHVyYXlfY29tcGF0PTAgY29uc3RyYWluZWRfaW50cmE9MCBiZnJhbWVzPTggYl9weXJhbWlkPTIgYl9hZGFwdD0yIGJfYmlhcz0wIGRpcmVjdD0zIHdlaWdodG" +
          "I9MSBvcGVuX2dvcD0wIHdlaWdodHA9MiBrZXlpbnQ9MjUwIGtleWludF9taW49MTAgc2NlbmVjdXQ9NDAgaW50cmFfcmVmcmVzaD0wIHJjX2xvb2thaGVhZD02MCByYz1jcmYgbWJ0cmVlPTEgY3Jm" +
          "PTIzLjAgcWNvbXA9MC42MCBxcG1pbj0wIHFwbWF4PTY5IHFwc3RlcD00IGlwX3JhdGlvPTEuNDAgYXE9MToxLjAwAIAAAAAkZYiBAAIf/ubA+ZZPpx3+2IjzwRg0i5SXikjqwoiXld3s2iHBAAAAC0" +
          "GaCI2Ib//+p+5AAAAACEGeEEcQ7wr5AAAACQGeGCaIb/8N6AAAAAkBnhhtSG//DekAAAAfQZoZKXUCBAgLRDGg+BrB8A4gfALGD4G4BDf//qfuQQAAABVBniDFxD//7Ylt519cssNt1thWILUAAAAM" +
          "AZ4oraIb/+6cca6ZAAAACQGeKOySG/8N6AAAAAkBnikMkhv/Deg="));
        return rel;
    }

    private static bool Near(double of) => Math.Abs(of - Math.Round(of)) < 0.03;

    public static DesktopLookDef BusyLook(string folder) => new()
    {
        Icons = "#FFB060", Words = "#60FFD0", Bar = "#304060", Signs = "#FFE040", Lines = "#4080FF", LineStrength = 2,
        Pictures = { new DesktopIconDef { Icon = "Star", SpritePath = Painted(folder, "Wallpapers/staricon.png", 64, 64, (x, y) => Near(x * 4) ? Colors.White : Color.FromRgb(0x90, 0x20, 0x60)) } },
    };

    /// <summary>A PNG painted by a function of where in it, 0 to 1 across and down.</summary>
    public static string Painted(string packFolder, string rel, int w, int h, Func<double, double, Color> paint)
    {
        var px = new byte[w * h * 4];
        for (int y = 0, i = 0; y < h; y++)
            for (int x = 0; x < w; x++, i += 4)
            {
                var c = paint((x + 0.5) / w, (y + 0.5) / h);
                px[i] = c.B; px[i + 1] = c.G; px[i + 2] = c.R; px[i + 3] = c.A;
            }
        string path = Path.Combine(packFolder, rel.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4)));
        using var file = File.Create(path);
        png.Save(file);
        return rel;
    }

    // ── Scenes, photos, wallpapers, the pack's own screens ──────────────

    /// <summary>
    /// <c>suitestory</c>: what a pack shows over the game.
    /// <list type="bullet">
    ///   <item>Scenes <c>photo</c> (painted #8844CC, a Starmaker photo) and
    ///   <c>still</c> (#44CC88, not one); conversation <c>showphoto</c> shows the
    ///   first, <c>showstill</c> the second, <c>hidescenes</c> takes every scene
    ///   away.</item>
    ///   <item>Wallpaper <c>sunset</c> (#E06030), unlocked while <c>wallOk</c> is
    ///   true.</item>
    ///   <item>Screen <c>checkpanel</c> on a canvas of its own: a #224466 panel,
    ///   a button saying "Check Press" that adds 1 to <c>uiClicked</c> - only
    ///   while <c>uiClickOk</c> is true - and a red badge out while
    ///   <c>badgeOn</c> is true. <c>openpanel</c> / <c>closepanel</c> switch it.</item>
    ///   <item>Screens <c>opener</c>, which opens by itself when <c>openerGo</c>
    ///   becomes true ("Opens when"), and <c>nocond</c>, with no conditions,
    ///   which nothing opens.</item>
    ///   <item>The game's quit screen, one of its labels reworded to
    ///   "Check Quit" (see <see cref="PatchedLabel"/>).</item>
    /// </list>
    /// </summary>
    public static class Story
    {
        public const string Id = "suitestory";

        // The game's scenes the pack changes (1.9.0), all ones the game shows.
        /// <summary>Picture, frame and sound (kiss to flash).</summary>
        public const string GameSceneKiss = "4_CG_Manager-Sexy/AmeliaStretching";
        /// <summary>Sound only: silent.</summary>
        public const string GameSceneQuiet = "4_CG_Manager-Sexy/ameliajog";
        /// <summary>Nobody changes it: the control.</summary>
        public const string GameSceneControl = "4_CG_Manager-Sexy/ameliastrip";
        /// <summary>One of the game's photos whose trigger raises no signal: given a kiss.</summary>
        public const string GameSceneNoSignal = "4_CG_Manager-Photos/01_MSmile";
        /// <summary>Made a Starmaker photo.</summary>
        public const string GameScenePhoto = "4_CG_Manager-Sexy/ameliablow";
        /// <summary>The one scene whose art is drawn at half its size: a picture of the
        /// common size must come out the common size.</summary>
        public const string GameSceneBig = "4_CG_Manager-Photos/17_M1Poolpose5";
        /// <summary>Its row in the Starmaker site's gallery (shown by Gallery[16], which
        /// the photo sets), and a row nobody changes (B1_AnnaDowntown (1)'s).</summary>
        public const string GameSceneBigRow = "9_MainCanvas/Starmaker/Starmaker_Core/Gallery/Scrollarea/CoreGallery/Image (15)";
        public const string GalleryControlRow = "9_MainCanvas/Starmaker/Starmaker_Core/Gallery/Scrollarea/CoreGallery/Image (193)";
        /// <summary>Shown by the first line of one of the game's own conversations.</summary>
        public const string GameSceneClean = "4_CG_Manager-Sexy_Two/AnnaCleaning";
        public const string CleanTalk = "8_Core_Events/SmallTalks/Annacleansfloor/GameObject";
        /// <summary>Given a two-frame GIF.</summary>
        public const string GameSceneGif = "4_CG_Manager-Sexy/ameliastrip (1)";
        /// <summary>Given a frame of the pack's own (300x320).</summary>
        public const string GameSceneFrame = "4_CG_Manager-Sexy/ameliastrip (2)";
        /// <summary>Changed by this pack (picture, photo frame, kiss) and by the Talk pack, loaded
        /// later (another picture, silent).</summary>
        public const string GameSceneShared = "4_CG_Manager-Sexy/ameliablow (1)";
        /// <summary>Given a GIF and made a Starmaker photo by this pack, then a still and made a
        /// photo by the Talk pack (D5): the still shows, and both packs record the one photo.</summary>
        public const string GameSceneMoving = "4_CG_Manager-Sexy/ameliablow (2)";
        /// <summary>The scene every pack scene is cloned from, changed by this pack (D5): the
        /// Talk pack's own scene, built after, must not take the change.</summary>
        public const string GameScenePrototype = "4_CG_Manager-Sexy/Samanthabeach";
        /// <summary>Not a photo, but drawn with the picture of one (08_MPark's "Park1"), whose
        /// gallery row must keep the game's picture when this scene is given another (D5).</summary>
        public const string GameSceneSharesPhotoArt = "4_CG_Manager-Sexy/gropepark";
        public const string SharedArtRow = "9_MainCanvas/Starmaker/Starmaker_Core/Gallery/Scrollarea/CoreGallery/Image (7)";
        /// <summary>Nobody changes it: the pack shows it, repaints it and hides it again by where
        /// it sits, in the Scene category (D6), and a condition asks whether it is showing.</summary>
        public const string GameSceneByPath = "4_CG_Manager-Sexy_Four/EmmaXBigfoot (0)";
        /// <summary>The colour a sprite swap paints on a scene (D6).</summary>
        public const string SwapColour = "#55CC22";
        /// <summary>Its sound and effect chosen apart (2026-12-08, D7): None, with the camera's flash -
        /// its own kiss played on its own, and the white flash instead of the pink.</summary>
        public const string GameSceneParts = "4_CG_Manager-Sexy/AmeliaBeach";

        public static ModPack Make(string folder)
        {
            var pack = PackRepository.CreateEmpty(Id);
            pack.PackId = Id;
            pack.Version = "1.0.0";   // Q8 asks for it, for one before it and for one after it
            pack.Variables.Add(Var("never", PackVariableType.Bool, "false"));
            pack.Variables.Add(Var("wallOk", PackVariableType.Bool, "false"));
            pack.Variables.Add(Var("wallNight", PackVariableType.Bool, "false"));
            pack.Variables.Add(Var("uiClickOk", PackVariableType.Bool, "false"));
            pack.Variables.Add(Var("uiClicked", PackVariableType.Int, "0"));
            pack.Variables.Add(Var("badgeOn", PackVariableType.Bool, "false"));
            pack.Variables.Add(Var("openerGo", PackVariableType.Bool, "false"));

            pack.Scenes.Add(new SceneDef { Key = "photo", DisplayName = "Check Photo", StarmakerPhoto = true,
                                           SceneSprite = Png(folder, "Scenes/photo.png", 256, 256, Color.FromRgb(0x88, 0x44, 0xCC)) });
            pack.Scenes.Add(new SceneDef { Key = "still", DisplayName = "Check Still",
                                           SceneSprite = Png(folder, "Scenes/still.png", 256, 256, Color.FromRgb(0x44, 0xCC, 0x88)) });

            // Changes to the game's own scenes (1.9.0), each of one kind, beside
            // GameSceneControl, which nobody changes.
            pack.Scenes.Add(new SceneDef { Source = GameSceneKiss, Key = "gkiss", DisplayName = "Check Game Kiss",
                                           SceneSprite = Png(folder, "Scenes/gkiss.png", 256, 256, Color.FromRgb(0xCC, 0x44, 0x88)),
                                           VanillaFrame = "PhotoFrame.png", Sound = SceneSoundMode.Flash });
            pack.Scenes.Add(new SceneDef { Source = GameSceneQuiet, Key = "gquiet", Sound = SceneSoundMode.Silent });
            pack.Scenes.Add(new SceneDef { Source = GameSceneNoSignal, Key = "gnosig", Sound = SceneSoundMode.Kiss });
            pack.Scenes.Add(new SceneDef { Source = GameScenePhoto, Key = "gphoto", Sound = SceneSoundMode.None, StarmakerPhoto = true });
            pack.Scenes.Add(new SceneDef { Source = GameSceneBig, Key = "gbig", Sound = SceneSoundMode.None,
                                           SceneSprite = Png(folder, "Scenes/gbig.png", 256, 256, Color.FromRgb(0x22, 0x88, 0xCC)) });
            // The rest of what a change can be (D4): shown by one of the game's own
            // conversations, an animated picture, a frame of the pack's own, and one
            // scene the Talk pack (loaded later) changes too.
            pack.Scenes.Add(new SceneDef { Source = GameSceneClean, Key = "gclean", Sound = SceneSoundMode.Flash,
                                           SceneSprite = Png(folder, "Scenes/gclean.png", 256, 256, Color.FromRgb(0x44, 0xAA, 0x22)) });
            pack.Scenes.Add(new SceneDef { Source = GameSceneGif, Key = "ggif", Sound = SceneSoundMode.None,
                                           SceneSprite = Gif(folder, "Scenes/ggif.gif", 64, 64, Color.FromRgb(0xDD, 0x22, 0x22), Color.FromRgb(0x22, 0x22, 0xDD)) });
            pack.Scenes.Add(new SceneDef { Source = GameSceneFrame, Key = "gframe", Sound = SceneSoundMode.None,
                                           CustomFrameSprite = Png(folder, "Scenes/frame.png", 300, 320, Color.FromRgb(0x80, 0x80, 0x80)) });
            pack.Scenes.Add(new SceneDef { Source = GameSceneShared, Key = "gshared", Sound = SceneSoundMode.Kiss, VanillaFrame = "PhotoFrame.png",
                                           SceneSprite = Png(folder, "Scenes/gshared.png", 256, 256, Color.FromRgb(0xAA, 0x66, 0x00)) });
            // What the 1.9.0 review found (D5).
            pack.Scenes.Add(new SceneDef { Source = GameSceneMoving, Key = "gmoving", Sound = SceneSoundMode.None, StarmakerPhoto = true,
                                           SceneSprite = Gif(folder, "Scenes/gmoving.gif", 64, 64, Color.FromRgb(0xAA, 0x22, 0x88), Color.FromRgb(0x22, 0x88, 0xAA)) });
            pack.Scenes.Add(new SceneDef { Source = GameScenePrototype, Key = "gsam", Sound = SceneSoundMode.Flash, StarmakerPhoto = true,
                                           SceneSprite = Png(folder, "Scenes/gsam.png", 256, 256, Color.FromRgb(0x77, 0x33, 0xAA)),
                                           CustomFrameSprite = Png(folder, "Scenes/gsamframe.png", 310, 330, Color.FromRgb(0x60, 0x60, 0x60)) });
            pack.Scenes.Add(new SceneDef { Source = GameSceneSharesPhotoArt, Key = "ggrope", Sound = SceneSoundMode.None,
                                           SceneSprite = Png(folder, "Scenes/ggrope.png", 256, 256, Color.FromRgb(0x33, 0x55, 0xDD)) });
            // A scene's sound and effect chosen apart (2026-12-08, D7): a sound of the game's with the pink
            // flash, a kiss with no flash, Silent with nothing (the control), and one of the game's scenes
            // keeping its kiss with the camera's flash.
            pack.Scenes.Add(new SceneDef { Key = "sparts", DisplayName = "Check Parts", Sound = SceneSoundMode.Silent,
                                           SoundClip = SMSModForge.Shared.SceneShow.CameraClip, Effect = SMSModForge.Shared.Effects.PinkFlash,
                                           SceneSprite = Png(folder, "Scenes/sparts.png", 256, 256, Color.FromRgb(0x99, 0x33, 0x66)) });
            pack.Scenes.Add(new SceneDef { Key = "snopink", DisplayName = "Check No Pink", Sound = SceneSoundMode.Kiss, Effect = "",
                                           SceneSprite = Png(folder, "Scenes/snopink.png", 256, 256, Color.FromRgb(0x66, 0x33, 0x99)) });
            pack.Scenes.Add(new SceneDef { Key = "squiet", DisplayName = "Check Quiet", Sound = SceneSoundMode.Silent,
                                           SceneSprite = Png(folder, "Scenes/squiet.png", 256, 256, Color.FromRgb(0x33, 0x66, 0x99)) });
            pack.Scenes.Add(new SceneDef { Source = GameSceneParts, Key = "gparts", Sound = SceneSoundMode.None,
                                           Effect = SMSModForge.Shared.Effects.CameraFlash });

            pack.Wallpapers.Add(new WallpaperDef
            {
                Key = "sunset", DisplayName = "Check Sunset",
                SpritePath = Png(folder, "Wallpapers/sunset.png", 1920, 1080, Color.FromRgb(0xE0, 0x60, 0x30)),
                UnlockConditions = { Is("wallOk", "true") },
            });
            // The game's own, changed (2.0.0, E2): another picture, never offered, offered by a condition, and its lock lifted.
            // The game's 4 and 6 are left alone: one free, one locked.
            pack.Wallpapers.Add(new WallpaperDef { Key = "gpicture", DisplayName = "Check another picture", Changes = "Wallpaper (1)",
                                                   SpritePath = Png(folder, "Wallpapers/gpicture.png", 192, 108, Color.FromRgb(0x20, 0x60, 0xC0)) });
            pack.Wallpapers.Add(new WallpaperDef { Key = "ghidden", DisplayName = "Check never offered", Changes = "Wallpaper (2)", Hidden = true });
            pack.Wallpapers.Add(new WallpaperDef { Key = "gwhen", DisplayName = "Check offered when", Changes = "Wallpaper (3)", UnlockConditions = { Is("wallOk", "true") } });
            pack.Wallpapers.Add(new WallpaperDef { Key = "gunlocked", DisplayName = "Check lock lifted", Changes = "Wallpaper (5)", IgnoreLock = true });

            // What a wallpaper can do while it is up (2.0.0, E6): one that goes with the mouse under a layer that goes the other
            // way, another picture at night, every part of the desktop's look, a sound and a track; one that moves by itself;
            // and one that jiggles on its left half. BusyPicture and the rest are what the checks draw theirs from.
            pack.Wallpapers.Add(new WallpaperDef
            {
                Key = "busy", DisplayName = "Check Busy",
                SpritePath = Painted(folder, "Wallpapers/busy.png", 960, 540, BusyPicture), Move = 120,
                Pictures = { new WallpaperPictureDef { SpritePath = Painted(folder, "Wallpapers/busynight.png", 960, 540, BusyNight), Conditions = { Is("wallNight", "true") } } },
                Layers = { new WallpaperLayerDef { SpritePath = Painted(folder, "Wallpapers/busylayer.png", 960, 540, BusyLayer), Move = -60 } },
                Desktop = BusyLook(folder),
                Sound = "ownfaucet", Music = "Mafia",
            });
            pack.Wallpapers.Add(new WallpaperDef
            {
                Key = "moving", DisplayName = "Check Moving",
                SpritePath = Gif(folder, "Wallpapers/moving.gif", 64, 36, Color.FromRgb(0xDD, 0x22, 0x22), Color.FromRgb(0x22, 0x22, 0xDD)),
            });
            pack.Wallpapers.Add(new WallpaperDef
            {
                Key = "film", DisplayName = "Check Film", SpritePath = TinyVideo(folder, "Wallpapers/film.mp4"),
            });
            pack.Wallpapers.Add(new WallpaperDef
            {
                Key = "jiggly", DisplayName = "Check Jiggly",
                SpritePath = Painted(folder, "Wallpapers/jiggly.png", 960, 540, BusyPicture),
                JiggleMask = Painted(folder, "Wallpapers/jigglymask.png", 256, 256, JigglyMask), Jiggle = JigglyParams,
            });

            // The game's own sounds, changed (2.0.0, E4): softer and higher, another recording in its place, and silent. And a sound of
            // the pack's own whose file is called what one of them is.
            string Tone(string path, double seconds, double level)
            {
                string at = Path.Combine(folder, path);
                Directory.CreateDirectory(Path.GetDirectoryName(at)!);
                var samples = Enumerable.Range(0, (int)(44100 * seconds)).Select(i => (float)(level * Math.Sin(2 * Math.PI * 440 * i / 44100))).ToArray();
                new Services.Audio.AudioData(new[] { samples }, 44100).WriteWav(at);
                return path;
            }
            pack.Sfx.Add(new SfxDef { Key = "softfaucet", DisplayName = "Check softer and higher", Changes = "FaucetSound", DefaultVolume = 0.5f, Pitch = 2f });
            pack.Sfx.Add(new SfxDef { Key = "toned", DisplayName = "Check another recording", Changes = "Card Play Bonus", AudioPath = Tone("Audio/toned.wav", 0.5, 0.25), DefaultVolume = 1.2f });
            pack.Sfx.Add(new SfxDef { Key = "quiet", DisplayName = "Check silent", Changes = "Rip Paper 03", DefaultVolume = 0f });
            pack.Sfx.Add(new SfxDef { Key = "ownfaucet", DisplayName = "Check its own", AudioPath = Tone("Audio/FaucetSound.wav", 0.3, 0.6) });

            // The game's own tracks, changed (2.0.0, E5): twice as loud, faster and with fades; louder than a source goes; a part that
            // loops; one that plays once; and one that another pack plays a track of its own in place of.
            pack.Music.Add(new MusicDef { Key = "gharbor", DisplayName = "Check faster", Changes = "HarborMusic", Volume = 2, Speed = 1.25, FadeIn = 2, FadeOut = 1.5 });
            pack.Music.Add(new MusicDef { Key = "gdriving", DisplayName = "Check louder", Changes = "Driving", Volume = 2 });
            pack.Music.Add(new MusicDef { Key = "gnews", DisplayName = "Check its loop", Changes = "News", LoopFrom = 2, LoopTo = 6 });
            pack.Music.Add(new MusicDef { Key = "gbadlands", DisplayName = "Check once", Changes = "Badlands", Loop = false });
            pack.Music.Add(new MusicDef { Key = "gswapped", DisplayName = "Check not heard", Changes = InGameCheckPacksTests.SwappedTrack, Volume = 3, Speed = 2 });

            NodeActionDef Show(string kind, string target, bool on)
                => Act(NodeActionTypes.SetGameObjectActive, ("kind", kind), ("target", target), ("active", on ? "true" : "false"));
            pack.Dialogues.Add(Script("showphoto", "The photo.", Show("Scene", "photo", true)));
            pack.Dialogues.Add(Script("showstill", "The still.", Show("Scene", "still", true)));
            pack.Dialogues.Add(Script("hidescenes", "No scenes.", Act(NodeActionTypes.DeactivateAllScenes)));
            pack.Dialogues.Add(Script("showgkiss", "The game's scene.", Show("Scene", "gkiss", true)));
            pack.Dialogues.Add(Script("showsparts", "The camera's pop, the pink flash.", Show("Scene", "sparts", true)));
            pack.Dialogues.Add(Script("showsnopink", "A kiss, no flash.", Show("Scene", "snopink", true)));
            pack.Dialogues.Add(Script("showsquiet", "Nothing at all.", Show("Scene", "squiet", true)));
            // One of the game's scenes by where it sits (1.9.0, D6), and a sprite swap on
            // it and on one of the pack's own.
            pack.Dialogues.Add(Script("showgamepath", "The game's scene by where it sits.", Show("Scene", GameSceneByPath, true)));
            string swap = Png(folder, "Scenes/swap.png", 256, 256, Color.FromRgb(0x55, 0xCC, 0x22));
            pack.Dialogues.Add(Script("swapgamepath", "Repainted.",
                Act(NodeActionTypes.SetSprite, ("kind", "Scene"), ("target", GameSceneByPath), ("sprite", swap))));
            pack.Dialogues.Add(Script("swapstill", "Repainted too.",
                Act(NodeActionTypes.SetSprite, ("kind", "Scene"), ("target", "still"), ("sprite", swap))));
            pack.Dialogues.Add(Script("openpanel", "The panel.", Show("UI", "checkpanel", true)));
            pack.Dialogues.Add(Script("closepanel", "No panel.", Show("UI", "checkpanel", false)));
            // The tutorials' practice art (1.10.0, I2): copied into the pack as a tutorial copies it, so the export
            // leaves it out and the game reads the plugin's own copy. Control: a practice file nobody has.
            pack.Scenes.Add(new SceneDef { Key = "practice", DisplayName = "Practice", Sound = SceneSoundMode.None,
                                           SceneSprite = PracticeArt(folder, PracticeScene) });
            pack.Scenes.Add(new SceneDef { Key = "practicemissing", DisplayName = "Practice, missing", Sound = SceneSoundMode.None,
                                           SceneSprite = TutorialArt.Folder + "/Scenes/Dummy/NoSuchScene.png" });
            pack.Dialogues.Add(Script("showpractice", "Practice art.", Show("Scene", "practice", true)));
            pack.Dialogues.Add(Script("showpracticemissing", "No such art.", Show("Scene", "practicemissing", true)));

            pack.Uis.Add(new UiDef
            {
                Id = "checkpanel", Name = "Check Panel", HidesWithGameplayUi = false, SortingOrder = 40,
                Nodes =
                {
                    new UiNodeDef
                    {
                        // A picture tinted: an image with no picture is no image,
                        // in the editor's preview and in the game alike.
                        Name = "Panel", Rect = { Size = new[] { 500f, 300f } },
                        Image = new UiImageDef { Sprite = Png(folder, "Ui/panel.png", 8, 8, Colors.White), Tint = "#224466FF" },
                        Children =
                        {
                            new UiNodeDef
                            {
                                Name = "Go", Rect = { Position = new[] { 0f, 40f }, Size = new[] { 300f, 60f } },
                                Text = new UiTextDef { Value = "Check Press", Size = 32f },
                                OnClick = { Add("uiClicked") }, ClickConditions = { Is("uiClickOk", "true") },
                            },
                            new UiNodeDef
                            {
                                Name = "Badge", Rect = { Position = new[] { 0f, -60f }, Size = new[] { 80f, 80f } },
                                Image = new UiImageDef { Sprite = "Ui/panel.png", Tint = "#FF0000FF" }, ActiveConditions = { Is("badgeOn", "true") },
                            },
                            // In while the game's scene GameSceneByPath is showing (D6).
                            new UiNodeDef
                            {
                                Name = "SceneBadge", Rect = { Position = new[] { 100f, -60f }, Size = new[] { 40f, 40f } },
                                Image = new UiImageDef { Sprite = "Ui/panel.png", Tint = "#00FF00FF" },
                                ActiveConditions = { new NodeConditionDef { Type = NodeConditionTypes.GameObjectActive,
                                                                            Params = { ["kind"] = "Scene", ["target"] = GameSceneByPath } } },
                            },
                        },
                    },
                },
            });

            // Two small screens: one that opens by its own conditions, and one
            // with none - which must not mean always open.
            UiDef Small(string id, string tint, params NodeConditionDef[] opensWhen)
            {
                var ui = new UiDef
                {
                    Id = id, Name = id, HidesWithGameplayUi = false, SortingOrder = 41,
                    Nodes = { new UiNodeDef { Name = "Panel", Rect = { Size = new[] { 200f, 120f } },
                                              Image = new UiImageDef { Sprite = "Ui/panel.png", Tint = tint } } },
                };
                ui.OpenConditions.AddRange(opensWhen);
                return ui;
            }
            pack.Uis.Add(Small("opener", "#33AA55FF", Is("openerGo", "true")));
            pack.Uis.Add(Small("nocond", "#AA3355FF"));

            // One of the game's own screens, opened as the editor opens one -
            // every object seeded from the game's, bound to it - with one
            // label's words changed. The save keeps only that change.
            var screen = VanillaUiCatalog.Find(GameScreen) ?? throw new InvalidOperationException("No " + GameScreen + " in the editor's catalogue.");
            var root = VanillaUiSeed.FromBase(VanillaUiLibrary.Node(screen)!);
            var labels = Flatten(root).Where(n => n.Text != null && n.Text.Value.Trim().Length > 0 && !n.Bind.Contains('#') && n.Bind != "."
                                                  && n.Bind != DeepLabel && n.Bind != DeepKeptLabel).ToList();
            if (labels.Count < 2) throw new InvalidOperationException(GameScreen + " has fewer than two labels to work with.");
            PatchedLabel = labels[0].Bind;
            KeptLabel = labels[1].Bind;
            KeptWords = labels[1].Text!.Value;
            labels[0].Text!.Value = PatchedWords;
            // Further down: a button's own label reworded two levels down, and
            // an object added three levels down. Each is saved with its path
            // from the screen, as every bound object is.
            Flatten(root).Single(n => n.Bind == DeepLabel).Text!.Value = DeepWords;
            Flatten(root).Single(n => n.Bind == DeepParent).Children.Add(new UiNodeDef
            {
                Name = DeepAdded, Rect = { Size = new[] { 10f, 10f } },
                Image = new UiImageDef { Sprite = "Ui/panel.png", Tint = "#FF00FFFF" },
            });
            PatchedUi = new UiDef { Id = "quitpatch", Name = "Quit, patched", Source = screen.Token, Nodes = { root } };
            pack.Uis.Add(PatchedUi);

            // Screens of the pack's own, one on a canvas of its own and one on
            // the game's interface, each with an object in the bottom-right
            // corner, one stretched over the screen and one in the middle.
            UiNodeDef Placed(string name, float[] anchorMin, float[] anchorMax, float[] pivot, float[] size) => new()
            {
                Name = name,
                Rect = { AnchorMin = anchorMin, AnchorMax = anchorMax, Pivot = pivot, Size = size },
                Image = new UiImageDef { Sprite = "Ui/panel.png", Tint = "#20C0C040" },
            };
            foreach (var (id, hides) in new[] { (CornersOwn, false), (CornersGame, true) })
                pack.Uis.Add(new UiDef
                {
                    Id = id, Name = id, HidesWithGameplayUi = hides, SortingOrder = 43,
                    Nodes =
                    {
                        Placed("Corner", new[] { 1f, 0f }, new[] { 1f, 0f }, new[] { 1f, 0f }, new[] { 200f, 100f }),
                        Placed("Fill", new[] { 0f, 0f }, new[] { 1f, 1f }, new[] { 0.5f, 0.5f }, new[] { 0f, 0f }),
                        Placed("Middle", new[] { 0.5f, 0.5f }, new[] { 0.5f, 0.5f }, new[] { 0.5f, 0.5f }, new[] { 100f, 100f }),
                    },
                });

            // A group turned 90 degrees with two objects on it: one kept
            // upright, one not. And a picture of the pack's drawn tiled,
            // beside the plain ones above.
            var turned = Placed("Turned", new[] { 0.5f, 0.5f }, new[] { 0.5f, 0.5f }, new[] { 0.5f, 0.5f }, new[] { 120f, 60f });
            turned.Rect.RotationZ = 90f;
            var level = Placed("Level", new[] { 0.5f, 0.5f }, new[] { 0.5f, 0.5f }, new[] { 0.5f, 0.5f }, new[] { 40f, 20f });
            level.Upright = true;
            turned.Children.Add(level);
            turned.Children.Add(Placed("Along", new[] { 0.5f, 0.5f }, new[] { 0.5f, 0.5f }, new[] { 0.5f, 0.5f }, new[] { 40f, 20f }));
            var tiles = Placed("Tiles", new[] { 0f, 1f }, new[] { 0f, 1f }, new[] { 0f, 1f }, new[] { 64f, 64f });
            tiles.Image = new UiImageDef { Sprite = Png(folder, "Ui/tile.png", 8, 8, Colors.White), Type = "Tiled", Tint = "#C02020FF" };
            pack.Uis.Single(u => u.Id == CornersOwn).Nodes.AddRange(new[] { turned, tiles });
            pack.Dialogues.Add(Script("opencorners", "Corners.", Show("UI", CornersOwn, true), Show("UI", CornersGame, true)));
            pack.Dialogues.Add(Script("closecorners", "No corners.", Show("UI", CornersOwn, false), Show("UI", CornersGame, false)));

            // Grids of eight 40x40 columns, 4 apart, each sized to what it asks
            // for by a Content Size Fitter: three cells fitted to what they hold,
            // ten fitted, and three in Unity's own grid.
            UiNodeDef Grid(string name, float y, int cells, bool fit)
            {
                var grid = new UiNodeDef
                {
                    Name = name, Rect = { Position = new[] { 0f, y } },
                    Layout = new UiLayoutDef
                    {
                        Kind = UiLayoutKinds.Grid, Constraint = "FixedColumnCount", ConstraintCount = 8,
                        CellSize = new[] { 40f, 40f }, Spacing = new[] { 4f, 4f }, FitToContent = fit,
                    },
                    Components = { new ComponentDef { Type = "ContentSizeFitter",
                                                      Params = { ["horizontalFit"] = "PreferredSize", ["verticalFit"] = "PreferredSize" } } },
                };
                for (int i = 1; i <= cells; i++)
                    grid.Children.Add(new UiNodeDef { Name = "C" + i, Image = new UiImageDef { Sprite = "Ui/panel.png", Tint = "#C0C02080" } });
                return grid;
            }
            pack.Uis.Add(new UiDef
            {
                Id = Grids, Name = Grids, HidesWithGameplayUi = false, SortingOrder = 44,
                Nodes = { Grid("Fit", 200f, 3, true), Grid("Full", 0f, 10, true), Grid("Unfit", -200f, 3, false) },
            });
            // Card-style buttons, their look a child of the clickable object:
            // one with the game's hover bounce on it, one without.
            pack.Variables.Add(Var("cardClicks", PackVariableType.Int, "0"));
            UiNodeDef Card(string name, string words, float x, bool bounce)
            {
                var card = new UiNodeDef
                {
                    Name = name, Rect = { Position = new[] { x, 0f }, Size = new[] { 128f, 196f } },
                    Image = new UiImageDef { Sprite = "Ui/panel.png", Tint = "#FFFFFF00" },
                    OnClick = { Add("cardClicks") },
                    Children = { new UiNodeDef { Name = "Face", Rect = { Size = new[] { 120f, 60f } },
                                                 Text = new UiTextDef { Value = words, Size = 28f } } },
                };
                if (bounce)
                    card.Components.Add(new ComponentDef { Type = "UIHoverBounce", Params = { ["bounceType"] = "Scale", ["bounceAmount"] = 1.05,
                                                                                             ["speed"] = 12, ["bounciness"] = 0.3 } });
                return card;
            }
            // One that shrinks while held, on top of the bounce; and three that
            // keep moving: a fade pulse, a sweep, and one left still.
            var pressy = Card("Pressy", "Check Pressy", 0f, true);
            pressy.PressScale = 0.9f;
            UiNodeDef Mover(string name, float y, UiLoopDef? loop) => new()
            {
                Name = name, Rect = { Position = new[] { 0f, y }, Size = new[] { 40f, 10f } },
                Image = new UiImageDef { Sprite = "Ui/panel.png", Tint = "#FFE080FF" }, Loop = loop,
            };
            pack.Uis.Add(new UiDef
            {
                Id = Cards, Name = Cards, HidesWithGameplayUi = false, SortingOrder = 45,
                Nodes =
                {
                    Card("Bouncy", "Check Bouncy", -150f, true), Card("Plain", "Check Plain", 150f, false), pressy,
                    Mover("Glow", -200f, new UiLoopDef { Alpha = new[] { 0.2f, 1f }, Seconds = 1f }),
                    Mover("Shine", -240f, new UiLoopDef { MoveFrom = new[] { -100f, 0f }, MoveTo = new[] { 100f, 0f }, Seconds = 1f }),
                    Mover("Still", -280f, null),
                },
            });
            pack.Dialogues.Add(Script("opencards", "Cards.", Show("UI", Cards, true)));
            pack.Dialogues.Add(Script("closecards", "No cards.", Show("UI", Cards, false)));

            pack.Dialogues.Add(Script("opengrids", "Grids.", Show("UI", Grids, true)));
            pack.Dialogues.Add(Script("closegrids", "No grids.", Show("UI", Grids, false)));

            // Every setting of a UI object on one screen, for the preview to be
            // compared with what the game draws.
            pack.Uis.Add(InGameSuitePreviewSheet.Build());
            pack.Dialogues.Add(Script("opensheet", "Sheet.", Show("UI", InGameSuitePreviewSheet.Id, true)));
            pack.Dialogues.Add(Script("closesheet", "No sheet.", Show("UI", InGameSuitePreviewSheet.Id, false)));
            return pack;
        }

        /// <summary>The screen with grids fitted to what they hold, and one not.</summary>
        public const string Grids = "fitgrids";

        /// <summary>The screen with card-style buttons.</summary>
        public const string Cards = "cards";

        /// <summary>Deeper on the game's screen: a label two levels down the
        /// pack rewords and its neighbour's it leaves, and an object it adds
        /// three levels down.</summary>
        public const string DeepLabel = "Button/Text (TMP)", DeepWords = "Check Deep",
                            DeepKeptLabel = "Button (2)/Text (TMP)", DeepKeptWords = "Main Menu",
                            DeepParent = "Slider/Fill Area/Fill", DeepAdded = "CheckDeepMark";

        /// <summary>The two screens with objects in the corner, stretched and
        /// in the middle: on a canvas of their own, and on the game's interface.</summary>
        public const string CornersOwn = "cornersown", CornersGame = "cornersgame";

        /// <summary>The game's screen the pack changes, a label on it it
        /// rewords, and one it leaves alone (filled in as the pack is made).</summary>
        public const string GameScreen = "vanillaui:9_MainCanvas/Quitagme", PatchedWords = "Check Quit";
        public static string PatchedLabel = "", KeptLabel = "", KeptWords = "";

        /// <summary>That change as the pack holds it, for the preview to draw.</summary>
        public static UiDef? PatchedUi;

        private static IEnumerable<UiNodeDef> Flatten(UiNodeDef node)
            => new[] { node }.Concat(node.Children.SelectMany(Flatten));
    }

    // ── Quests ──────────────────────────────────────────────────────────

    /// <summary>
    /// <c>suitequest</c>: quest <c>chase</c> ("Check Chase for {name:josef}" - the
    /// game's Josef, renamed by gameorder: K9), starting once
    /// <c>questGo</c> is true and back to not started while <c>questReset</c> is.
    /// Its tasks in order: <c>first</c>, done once <c>firstDone</c> is true,
    /// adding 1 to <c>rewards</c> as it is; <c>count</c>, counting to 3 with
    /// <c>tally</c>; <c>last</c>, done by a Quest action (conversation
    /// <c>finishlast</c>). And the game's own "Explore The City" (The World Just
    /// Got Bigger) with a task <c>extra</c> added after the game's.
    /// </summary>
    public static class Quests
    {
        public const string Id = "suitequest";

        /// <summary>The game's quest the pack adds <c>extra</c> to.</summary>
        public const string GameQuest = "Explore The City";

        /// <summary>The quest's title as written, and as the journal should read it.</summary>
        public const string ChaseTitle = "Check Chase for {name:josef}";
        public const string ChaseTitleShown = "Check Chase for Joseph";

        public static ModPack Make()
        {
            var pack = PackRepository.CreateEmpty(Id);
            pack.PackId = Id;
            pack.Variables.Add(Var("never", PackVariableType.Bool, "false"));
            pack.Variables.Add(Var("questGo", PackVariableType.Bool, "false"));
            pack.Variables.Add(Var("questReset", PackVariableType.Bool, "false"));
            pack.Variables.Add(Var("firstDone", PackVariableType.Bool, "false"));
            pack.Variables.Add(Var("tally", PackVariableType.Int, "0"));
            pack.Variables.Add(Var("rewards", PackVariableType.Int, "0"));

            pack.Quests.Add(new QuestDef
            {
                Key = "chase", Title = ChaseTitle, Description = "Chase it down.",
                StartConditions = { Is("questGo", "true") },
                ResetConditions = { Is("questReset", "true") },
                Tasks =
                {
                    new QuestTaskDef { Key = "first", Name = "Find it", Conditions = { Is("firstDone", "true") }, Actions = { Add("rewards") } },
                    new QuestTaskDef { Key = "count", Name = "Count three", CountTo = 3, CountFrom = QuestVocabulary.CountFromVariable, CountVariable = "tally" },
                    new QuestTaskDef { Key = "last", Name = "Finish" },
                },
            });
            // One of the game's own quests, with a task of the pack's added
            // after the game's.
            pack.Quests.Add(new QuestDef
            {
                Key = "explore", Source = GameQuest,
                AddedTasks = { new AddedTaskDef { Key = "extra", Name = "Check the extra stop" } },
            });
            pack.Dialogues.Add(Script("finishlast", "Done.",
                Act(QuestVocabulary.ActionType, (QuestVocabulary.QuestParam, "chase"),
                    (QuestVocabulary.OperationParam, QuestVocabulary.CompleteTask), (QuestVocabulary.TaskParam, "last"))));
            return pack;
        }
    }

    // ── Integration rules ───────────────────────────────────────────────

    /// <summary>
    /// <c>suiterule</c>, every rule run by the game each frame:
    /// <list type="bullet">
    ///   <item><c>rise</c>: 1 more <c>fired</c> each time <c>ruleGo</c> turns true;
    ///   <c>fall</c>: 1 more <c>falls</c> each time it turns false.</item>
    ///   <item><c>pick</c>: <c>mode</c> "a" adds to <c>branchA</c>, "b" to
    ///   <c>branchB</c>, anything else to <c>branchElse</c> - once each time the
    ///   branch that holds changes.</item>
    ///   <item><c>each</c>, for Ann and Bob: <c>go_Ann</c> turning true adds 1 to
    ///   <c>count_Ann</c>, and Bob the same for his.</item>
    ///   <item><c>loaded</c>: set true as the game scene loads.</item>
    /// </list>
    /// </summary>
    public static class Rules
    {
        public const string Id = "suiterule";

        public static ModPack Make()
        {
            var pack = PackRepository.CreateEmpty(Id);
            pack.PackId = Id;
            foreach (var (name, type, value) in new[]
            {
                ("ruleGo", PackVariableType.Bool, "false"), ("fired", PackVariableType.Int, "0"), ("falls", PackVariableType.Int, "0"),
                ("mode", PackVariableType.String, ""), ("branchA", PackVariableType.Int, "0"), ("branchB", PackVariableType.Int, "0"),
                ("branchElse", PackVariableType.Int, "0"),
                ("go_Ann", PackVariableType.Bool, "false"), ("go_Bob", PackVariableType.Bool, "false"),
                ("count_Ann", PackVariableType.Int, "0"), ("count_Bob", PackVariableType.Int, "0"),
                ("loaded", PackVariableType.Bool, "false"), ("never", PackVariableType.Bool, "false"),
            })
                pack.Variables.Add(Var(name, type, value));

            // Condition debugging on a dialogue (1.10.0): the flagged one logs its breakdown when the world loads,
            // with no key pressed; its unflagged twin logs nothing. Neither can ever start.
            foreach (var (key, flagged) in new[] { ("debugflag", true), ("debugplain", false) })
            {
                var d = new DialogueDef { Key = key, DisplayName = key, DebugConditions = flagged, StartConditions = { Is("never", "true") } };
                d.Nodes.Add(new DialogueNodeDef { Id = 1, Text = "Never said." });
                d.RootNodeIds.Add(1);
                pack.Dialogues.Add(d);
            }

            pack.IntegrationRules.Add(new UpdateRuleDef { Key = "rise", TriggerMode = UpdateRuleTriggerMode.OnRisingEdge,
                                                          Conditions = { Is("ruleGo", "true") }, Actions = { Add("fired") } });
            pack.IntegrationRules.Add(new UpdateRuleDef { Key = "fall", TriggerMode = UpdateRuleTriggerMode.OnFallingEdge,
                                                          Conditions = { Is("ruleGo", "true") }, Actions = { Add("falls") } });
            pack.IntegrationRules.Add(new UpdateRuleDef
            {
                Key = "pick", TriggerMode = UpdateRuleTriggerMode.OnRisingEdge,
                Conditions = { Is("mode", "a") }, Actions = { Add("branchA") },
                Branches =
                {
                    new LevelHookDef { Conditions = { Is("mode", "b") }, Actions = { Add("branchB") } },
                    new LevelHookDef { Actions = { Add("branchElse") } },
                },
            });
            pack.IntegrationRules.Add(new UpdateRuleDef
            {
                Key = "each", TriggerMode = UpdateRuleTriggerMode.OnRisingEdge, ForEach = "Ann,Bob", ForEachAs = "who",
                Conditions = { Is("go_{who}", "true") }, Actions = { Add("count_{who}") },
            });
            pack.IntegrationRules.Add(new UpdateRuleDef
            {
                Key = "loaded", TriggerMode = UpdateRuleTriggerMode.OnSceneLoad,
                Actions = { Act(NodeActionTypes.SetVariable, ("name", "loaded"), ("value", "true")) },
            });
            return pack;
        }
    }

    // ── Effects (the FX tab, 1.10.0) ────────────────────────────────────

    /// <summary>
    /// <c>suitefx</c>, one effect of each way of playing:
    /// <list type="bullet">
    ///   <item><c>burst</c>: ModForge's burst in a star of the pack's own, gold, played by the rule <c>go</c> when
    ///   <c>burstGo</c> turns true.</item>
    ///   <item><c>fire</c>: the game's campfire, blue, at the bottom left, while <c>fireOn</c> is true.</item>
    ///   <item><c>photoHearts</c>: ModForge's points, 12 of them, each time a Starmaker photo is shown.</item>
    ///   <item><c>moreFollowers</c>: the game's own followers changed - three times as many, quicker.</item>
    ///   <item><c>words</c>: "+[PV:fans] Fans" floating up, played with the burst.</item>
    /// </list>
    /// </summary>
    public static class Effects
    {
        public const string Id = "suitefx";
        public const string Star = "Effects/star.png";
        /// <summary>The kitchen's objects: one with an effect, one without.</summary>
        public const string Hearth = "FxHearth", Plain = "FxPlain";
        /// <summary>The kitchen's object whose effect is away from it and bigger (S27): the object twice as big, its
        /// effect this far from it in its own units and this many times the game's size.</summary>
        public const string Moved = "FxMoved";
        public const float MovedX = 1.5f, MovedY = 0.75f, MovedScale = 3f;

        /// <summary>The game's own effects the pack changes where they are (P2, 2.0.0): none that another check measures - a
        /// minigame's and the driving scene's.</summary>
        public const string FightCloud = "Upgrade_Motorbike/Upgrade_Effect/CFXR2 Cartoon Fight Ground (Loop)";
        public const string DrivingRain = "Weather_System_Driving/Prefab_Rainy_Day/Rain_Core/CFXR4 Rain Falling (Intense)";
        public const string DrivingSplashes = "Weather_System_Driving/Prefab_Rainy_Day/Rain_Core/Particle System";
        public const string PinkNow = "#40C0FF";
        /// <summary>The effects that play together (P3).</summary>
        public const string PairHolds = "pairHolds", PairFellow = "pairFellow", TwiceA = "twiceA", TwiceB = "twiceB", PlacedA = "placedA", PlacedB = "placedB";
        public const float PlacedAX = 0.5f, PlacedAY = 0.5f, PlacedBX = 0.7f, PlacedBY = 0.6f;
        public static EffectDef[] GameChanges() => new[]
        {
            new EffectDef { Key = "bigCloud", DisplayName = "Big cloud", Template = SMSModForge.Shared.Effects.ChangeIdOf(FightCloud), ChangesGame = true, Scale = 2, Amount = 2 },
            new EffectDef { Key = "bigRain", DisplayName = "Big rain", Template = SMSModForge.Shared.Effects.ChangeIdOf(DrivingRain), ChangesGame = true, Size = 3, Speed = 0.5f },
        };

        /// <summary>
        /// Where they stand: the house's kitchen, which no other check looks at. Every pack of the suite is in for
        /// the whole session, and in the bedroom the fire burned through the checks that photograph the bedroom
        /// against the room the editor ships (S3, S4, S6, S9 failed with it, 1.10.0's first whole run).
        /// </summary>
        public const string HearthLevel = "2_Kitchen";

        public static ModPack Make(string folder)
        {
            var pack = PackRepository.CreateEmpty(Id);
            pack.PackId = Id;
            foreach (var (name, type, value) in new[]
            {
                ("burstGo", PackVariableType.Bool, "false"), ("fireOn", PackVariableType.Bool, "false"), ("fans", PackVariableType.Int, "10"),
                ("pairOn", PackVariableType.Bool, "false"), ("pairAt", PackVariableType.Bool, "false"), ("pairStop", PackVariableType.Bool, "false"),
            })
                pack.Variables.Add(Var(name, type, value));
            PngOf(folder, Star, 32, 32, (x, y) =>
            {
                double dx = x - 15.5, dy = y - 15.5;
                return Math.Abs(dx) * Math.Abs(dy) < 18 || dx * dx + dy * dy < 30 ? Color.FromArgb(255, 255, 255, 255) : Color.FromArgb(0, 0, 0, 0);
            });
            pack.Effects.Add(new EffectDef
            {
                Key = "burst", DisplayName = "Burst", Template = SMSModForge.Shared.Effects.ForgePrefix + "burst",
                Texture = Star, Color = "#FFD27AFF", Amount = 2, X = 0.5f, Y = 0.6f,
            });
            pack.Effects.Add(new EffectDef
            {
                Key = "fire", DisplayName = "Fire", Template = SMSModForge.Shared.Effects.VanillaPrefix + "campfire",
                Color = "#7AB8FFFF", X = 0.2f, Y = 0.25f, Layer = SMSModForge.Shared.Effects.Front,
                PlayWhen = SMSModForge.Shared.Effects.WhileTrue, Conditions = { Is("fireOn", "true") },
            });
            pack.Effects.Add(new EffectDef
            {
                Key = "photoHearts", DisplayName = "Photo hearts", Template = SMSModForge.Shared.Effects.ForgePrefix + "points",
                Amount = 12, Spread = 0.4f, PlayWhen = SMSModForge.Shared.Effects.WhenUnderTurnsOn, Under = "4_CG_Manager-Photos",
            });
            pack.Effects.Add(new EffectDef
            {
                Key = "moreFollowers", DisplayName = "More followers", Template = SMSModForge.Shared.Effects.FollowerPoints,
                ChangesGame = true, Amount = 3, FloatSeconds = 1, TravelSeconds = 0.5f,
            });
            pack.Effects.AddRange(GameChanges());
            // Effects that play together (P3, 2.0.0): one played while a condition holds and its fellow, which nothing else plays;
            // two whose conditions come true at once; two set apart on the screen, one played by an action at a place of its own.
            static EffectDef Loop(string key, string together, float x, float y) => new()
            {
                Key = key, DisplayName = key, Template = SMSModForge.Shared.Effects.ForgePrefix + "rising", Together = together, X = x, Y = y,
            };
            var holds = Loop(PairHolds, "pair", 0.2f, 0.2f);
            holds.PlayWhen = SMSModForge.Shared.Effects.WhileTrue;
            holds.Conditions.Add(Is("pairOn", "true"));
            pack.Effects.Add(holds);
            pack.Effects.Add(Loop(PairFellow, "pair", 0.3f, 0.2f));
            foreach (string key in new[] { TwiceA, TwiceB })
            {
                var twice = Loop(key, "twice", 0.5f, 0.5f);
                twice.PlayWhen = SMSModForge.Shared.Effects.WhenTrue;
                twice.Conditions.Add(Is("pairOn", "true"));
                pack.Effects.Add(twice);
            }
            pack.Effects.Add(Loop(PlacedA, "placed", PlacedAX, PlacedAY));
            pack.Effects.Add(Loop(PlacedB, "placed", PlacedBX, PlacedBY));
            pack.Effects.Add(new EffectDef { Key = "pinkNow", DisplayName = "Blue flash", Template = SMSModForge.Shared.Effects.PinkFlash, ChangesGame = true, Color = PinkNow });
            pack.Effects.Add(new EffectDef
            {
                Key = "words", DisplayName = "Words", Template = SMSModForge.Shared.Effects.ForgePrefix + "popup",
                Text = "+[PV:fans] Fans", Color = "#FFE07AFF", Seconds = 2,
            });
            // An object of the kitchen playing the game's campfire, blue (effects in places, 1.10.0); one beside it with none.
            pack.VanillaExtensions.Add(new VanillaPlaceExtensionDef
            {
                Source = "vanilla:" + HearthLevel,
                GameObjects =
                {
                    new GameObjectDef { Name = Hearth, X = -3f, Y = -2f, Effect = new EffectDef { Key = "", DisplayName = "", Template = SMSModForge.Shared.Effects.VanillaPrefix + "campfire", Color = "#80C0FFFF" } },
                    new GameObjectDef { Name = Plain, X = 3f, Y = -2f },
                    // ...and one twice as big whose effect was moved away from it and made bigger in the place
                    // preview's Effect part (S27, after 1.10.0).
                    new GameObjectDef
                    {
                        Name = Moved, X = 0f, Y = 1f, ScaleX = 2f, ScaleY = 2f,
                        Effect = new EffectDef { Key = "", DisplayName = "", Template = SMSModForge.Shared.Effects.VanillaPrefix + "campfire",
                                                 LocalX = MovedX, LocalY = MovedY, Scale = MovedScale },
                    },
                },
            });
            pack.IntegrationRules.Add(new UpdateRuleDef
            {
                Key = "go", TriggerMode = UpdateRuleTriggerMode.OnRisingEdge, Conditions = { Is("burstGo", "true") },
                Actions =
                {
                    Act(NodeActionTypes.PlayEffect, ("effect", "burst")),
                    Act(NodeActionTypes.PlayEffect, ("effect", "words"), ("x", "0.5"), ("y", "0.7")),
                },
            });
            pack.IntegrationRules.Add(new UpdateRuleDef
            {
                Key = "pairAt", TriggerMode = UpdateRuleTriggerMode.OnRisingEdge, Conditions = { Is("pairAt", "true") },
                Actions = { Act(NodeActionTypes.PlayEffect, ("effect", PlacedA), ("x", "0.4"), ("y", "0.3")) },
            });
            pack.IntegrationRules.Add(new UpdateRuleDef
            {
                Key = "pairStop", TriggerMode = UpdateRuleTriggerMode.OnRisingEdge, Conditions = { Is("pairStop", "true") },
                Actions = { Act(NodeActionTypes.StopEffect, ("effect", PlacedB)), Act(NodeActionTypes.StopEffect, ("effect", TwiceA)) },
            });
            return pack;
        }
    }

    // ── A place's ambience (the place preview's seagulls and beach sound, after 1.10.1) ──

    /// <summary>
    /// <c>suiteambience</c> (S28-S31), two places over one plain grey, so a bird is seen against one value:
    /// <list type="bullet">
    ///   <item><c>ambbeach</c>: Keep seagulls and Keep beach audio ticked - the game's own seagulls and beach loop. Its
    ///   objects: <c>AmbGulls</c> playing the game's seagulls as an object's effect, twice as many and half as big again;
    ///   <c>AmbBigGulls</c> the same at Scale 2; <c>AmbHeld</c>, an object twice the size, with the seagulls at Scale 1;
    ///   <c>AmbNoGulls</c> the seagulls at Amount 0;
    ///   and <c>AmbTied</c>, a red picture at sorting order 0 - the seagulls' own - where the place's birds fly.</item>
    ///   <item><c>ambbare</c>: neither ticked (the control).</item>
    /// </list>
    /// </summary>
    public static class Ambience
    {
        public const string Id = "suiteambience";
        public const string BeachKey = "ambbeach", BeachObject = "AmbBeach", BareKey = "ambbare", BareObject = "AmbBare";
        /// <summary>The weather's places (step 2): Weather Outside, Inside, and none.</summary>
        public const string OutsideKey = "ambout", OutsideObject = "AmbOutside", InsideKey = "ambin", InsideObject = "AmbInside", DryKey = "ambdry", DryObject = "AmbDry";
        public const string Gulls = "AmbGulls", BigGulls = "AmbBigGulls", Held = "AmbHeld", Tied = "AmbTied";
        /// <summary>The seagulls at Amount 0 (S32): none.</summary>
        public const string NoGulls = "AmbNoGulls";
        /// <summary>The game's effects S33 doubles in the bare place (objects One&lt;id&gt; as they are, Two&lt;id&gt; at Size,
        /// Lifetime and Speed 2): ones whose start size, lifetime or speed may be random between two constants.</summary>
        public static readonly string[] DoubledTemplates = { "sparks", "bubbles", "fog", "fightCloud" };
        /// <summary>The game's rain with Gravity 0.7, and as it is (S33): its drops' gravity is random between 0.2 and 2.</summary>
        public const string RainGravity = "RainGravity", RainPlain = "RainPlain";
        public const float RainGravityValue = 0.7f;
        /// <summary>S39, an effect's Area (after 1.10.1): the game's rain half as wide and twice as tall (RainPlain the control), its
        /// seagulls three times as wide and half as tall, and ModForge's drifting half as wide and twice as tall (DriftPlain the
        /// control).</summary>
        public const string RainArea = "RainArea", GullsArea = "GullsArea", DriftArea = "DriftArea", DriftPlain = "DriftPlain";
        public const float AreaW = 0.5f, AreaH = 2f, GullsAreaW = 3f, GullsAreaH = 0.5f;
        public const float GullsAmount = 2f, GullsSize = 1.5f, BigScale = 2f, HeldScale = 2f;
        /// <summary>The places' grey, as the picture has it.</summary>
        public const byte Sky = 150;
        /// <summary>The picture at the seagulls' sorting order: red, so a bird over it is told from one over the grey.</summary>
        public static readonly Color TiedColour = Color.FromRgb(200, 40, 40);
        /// <summary>Where it is and how big its picture is (pixels): a wide band over the left of the screen's top half, where the
        /// place's birds fly (a bird is read against what is round it: the band is high enough for a ring round a bird to be
        /// all red).</summary>
        public const float TiedX = -5f, TiedY = 3.3f;
        public const int TiedW = 1200, TiedH = 500;

        public static ModPack Make(string folder)
        {
            var pack = PackRepository.CreateEmpty(Id);
            pack.PackId = Id;
            string sky = PngOf(folder, "Places/sky.png", Looks.PlaceW, Looks.PlaceH, (_, _) => Color.FromRgb(Sky, Sky, Sky));
            string skyBack = PngOf(folder, "Places/sky-back.png", Looks.PlaceW, Looks.PlaceH, (_, _) => Color.FromRgb(Sky, Sky, Sky));
            string tied = PngOf(folder, "Places/tied.png", TiedW, TiedH, (_, _) => TiedColour);
            static EffectDef Seagulls() => new() { Key = "", DisplayName = "", Template = SMSModForge.Shared.Effects.VanillaPrefix + "seagulls" };
            var gulls = Seagulls();
            gulls.Amount = GullsAmount;
            gulls.Size = GullsSize;
            var big = Seagulls();
            big.Scale = BigScale;
            var none = Seagulls();
            none.Amount = 0;
            pack.Places.Add(new PlaceDef
            {
                Key = BeachKey, InternalName = BeachObject, DisplayName = "Ambience Beach",
                BaseSprite = sky, SecondarySprite = skyBack, KeepSeagulls = true, KeepAudio = true,
                GameObjects =
                {
                    new GameObjectDef { Name = Gulls, X = 8f, Y = 2.5f, Effect = gulls },
                    new GameObjectDef { Name = Held, X = 8f, Y = -0.5f, ScaleX = HeldScale, ScaleY = HeldScale, Effect = Seagulls() },
                    new GameObjectDef { Name = BigGulls, X = 10f, Y = -5f, Effect = big },
                    new GameObjectDef { Name = NoGulls, X = 4f, Y = -2f, Effect = none },
                    new GameObjectDef { Name = Tied, X = TiedX, Y = TiedY, Sprite = tied, SortingOrder = 0 },
                },
            });
            // S33: some of the game's effects as an object's, each twice - as it is, and at Size 2, Lifetime 2 and Speed 2.
            var bareObjects = new List<GameObjectDef>();
            float x = -8f;
            foreach (var template in DoubledTemplates)
            {
                bareObjects.Add(new GameObjectDef { Name = "One" + template, X = x, Y = 2f, Effect = new EffectDef { Key = "", DisplayName = "", Template = SMSModForge.Shared.Effects.VanillaPrefix + template } });
                bareObjects.Add(new GameObjectDef
                {
                    Name = "Two" + template, X = x, Y = -3f,
                    Effect = new EffectDef { Key = "", DisplayName = "", Template = SMSModForge.Shared.Effects.VanillaPrefix + template, Size = 2, Lifetime = 2, Speed = 2 },
                });
                x += 5f;
            }
            // ...and the game's rain (whose drops' gravity is random between 0.2 and 2) with Gravity 0.7, and as it is.
            bareObjects.Add(new GameObjectDef { Name = RainGravity, X = 0f, Y = 4f, Effect = new EffectDef { Key = "", DisplayName = "", Template = SMSModForge.Shared.Effects.VanillaPrefix + "rain", Gravity = 0.7f } });
            bareObjects.Add(new GameObjectDef { Name = RainPlain, X = 4f, Y = 4f, Effect = new EffectDef { Key = "", DisplayName = "", Template = SMSModForge.Shared.Effects.VanillaPrefix + "rain" } });
            // S39: where their particles start - the rain's line laid flat, the seagulls' sphere, ModForge's box.
            static EffectDef Area(string template, float w, float h) => new() { Key = "", DisplayName = "", Template = template, AreaWidth = w, AreaHeight = h };
            bareObjects.Add(new GameObjectDef { Name = RainArea, X = -4f, Y = 4f, Effect = Area(SMSModForge.Shared.Effects.VanillaPrefix + "rain", AreaW, AreaH) });
            bareObjects.Add(new GameObjectDef { Name = GullsArea, X = -6f, Y = -6f, Effect = Area(SMSModForge.Shared.Effects.VanillaPrefix + "seagulls", GullsAreaW, GullsAreaH) });
            bareObjects.Add(new GameObjectDef { Name = DriftArea, X = 6f, Y = -6f, Effect = Area(SMSModForge.Shared.Effects.ForgePrefix + "drifting", AreaW, AreaH) });
            bareObjects.Add(new GameObjectDef { Name = DriftPlain, X = 0f, Y = -6f, Effect = new EffectDef { Key = "", DisplayName = "", Template = SMSModForge.Shared.Effects.ForgePrefix + "drifting" } });
            pack.Places.Add(new PlaceDef
            {
                Key = BareKey, InternalName = BareObject, DisplayName = "Ambience Bare", GameObjects = bareObjects,
                BaseSprite = PngOf(folder, "Places/bare.png", Looks.PlaceW, Looks.PlaceH, (_, _) => Color.FromRgb(Sky, Sky, Sky)),
                SecondarySprite = PngOf(folder, "Places/bare-back.png", Looks.PlaceW, Looks.PlaceH, (_, _) => Color.FromRgb(Sky, Sky, Sky)),
                KeepSeagulls = false, KeepAudio = false,
            });
            // Step 2's weather (S36-S38): a place set to Outside, one set to Inside, and one set to none, each plain grey like the
            // bare place, with nothing else in them.
            foreach (var (key, name, weather) in new[] { (OutsideKey, OutsideObject, WeatherType.Outside), (InsideKey, InsideObject, WeatherType.Inside),
                                                       (DryKey, DryObject, WeatherType.None) })
                pack.Places.Add(new PlaceDef
                {
                    Key = key, InternalName = name, DisplayName = "Ambience " + name,
                    BaseSprite = PngOf(folder, "Places/" + key + ".png", Looks.PlaceW, Looks.PlaceH, (_, _) => Color.FromRgb(Sky, Sky, Sky)),
                    SecondarySprite = PngOf(folder, "Places/" + key + "-back.png", Looks.PlaceW, Looks.PlaceH, (_, _) => Color.FromRgb(Sky, Sky, Sky)),
                    KeepSeagulls = false, KeepAudio = false, WeatherType = weather,
                });
            return pack;
        }
    }

    // ── Dialogues ───────────────────────────────────────────────────────

    /// <summary>
    /// <c>suitetalk</c>, every conversation started by the bridge except
    /// <c>auto</c>:
    /// <list type="bullet">
    ///   <item><c>flow</c>: "Pick one." (1 more <c>started</c> as it starts, 1
    ///   more <c>finished</c> as it ends) offering Left, Right, and Secret -
    ///   the last only while <c>gateOk</c> is true. Each sets <c>took</c>; then
    ///   is followed by "You took [PV:took]." (ids 5, 6, 7) and the end.</item>
    ///   <item><c>jumpy</c>: "One.", then a jump to the line tagged <c>end</c> (a
    ///   top-level line of its own), past "Skipped." (One's next, which would set
    ///   <c>skipped</c>); "End." sets <c>jumped</c>.</item>
    ///   <item><c>dice</c>: one of two lines at random, adding to
    ///   <c>rolledA</c> or <c>rolledB</c>.</item>
    ///   <item><c>auto</c>: starts by itself once <c>autoGo</c> is true, setting
    ///   <c>autoRan</c> (and <c>autoGo</c> back to false).</item>
    ///   <item><c>dress</c>: Bea, a bust of the pack's own, says a line in her
    ///   first outfit (<c>SuiteBeaDay</c>, #3366FF), then one wearing whatever
    ///   <c>beaOutfit</c> names (<c>SuiteBeaNight</c>, #112244).</item>
    ///   <item><c>arrive</c>: starts by itself on arriving at the gas station
    ///   while <c>arriveGo</c> is true, adding 1 to <c>arrived</c> - no box
    ///   checked, so never while a conversation of the game's plays.</item>
    /// </list>
    /// </summary>
    public static class Talk
    {
        public const string Id = "suitetalk";

        public static ModPack Make(string folder)
        {
            var pack = PackRepository.CreateEmpty(Id);
            pack.PackId = Id;
            // Two of the game's scenes the Story pack changes too (D4): this pack loads
            // later, so where both set something, this one's shows.
            pack.Scenes.Add(new SceneDef { Source = Story.GameSceneShared, Key = "tshared", Sound = SceneSoundMode.Silent,
                                           SceneSprite = Png(folder, "Scenes/tshared.png", 256, 256, Color.FromRgb(0x00, 0x66, 0xAA)) });
            pack.Scenes.Add(new SceneDef { Source = Story.GameSceneNoSignal, Key = "tnosig", Sound = SceneSoundMode.Flash });
            // D5: a still over the Story pack's GIF, both a photo; and a scene of this pack's
            // own, cloned after the Story pack changed the scene pack scenes are cloned from.
            pack.Scenes.Add(new SceneDef { Source = Story.GameSceneMoving, Key = "tmoving", Sound = SceneSoundMode.None, StarmakerPhoto = true,
                                           SceneSprite = Png(folder, "Scenes/tmoving.png", 256, 256, Color.FromRgb(0x55, 0xAA, 0x33)) });
            pack.Scenes.Add(new SceneDef { Key = "tstill", DisplayName = "Check Talk Still",
                                           SceneSprite = Png(folder, "Scenes/tstill.png", 256, 256, Color.FromRgb(0x33, 0xAA, 0x77)) });
            foreach (var (name, type, value) in new[]
            {
                ("never", PackVariableType.Bool, "false"), ("gateOk", PackVariableType.Bool, "false"),
                ("started", PackVariableType.Int, "0"), ("finished", PackVariableType.Int, "0"),
                ("took", PackVariableType.String, ""), ("skipped", PackVariableType.Bool, "false"),
                ("jumped", PackVariableType.Bool, "false"), ("rolledA", PackVariableType.Int, "0"),
                ("rolledB", PackVariableType.Int, "0"), ("autoGo", PackVariableType.Bool, "false"),
                ("autoRan", PackVariableType.Bool, "false"),
                ("kidA", PackVariableType.Bool, "false"), ("kidB", PackVariableType.Bool, "false"),
                ("exitA", PackVariableType.Bool, "false"), ("exitB", PackVariableType.Bool, "false"),
                ("rootExit", PackVariableType.Bool, "false"), ("rootAfter", PackVariableType.Bool, "false"),
            })
                pack.Variables.Add(Var(name, type, value));

            static DialogueNodeDef Node(int id, string text, params NodeActionDef[] onStart)
            {
                var n = new DialogueNodeDef { Id = id, Text = text };
                n.ActionsOnStart.AddRange(onStart);
                return n;
            }
            static NodeActionDef Set(string name, string value) => Act(NodeActionTypes.SetVariable, ("name", name), ("value", value));

            var flow = new DialogueDef { Key = "flow", DisplayName = "flow", StartConditions = { Is("never", "true") } };
            var pick = Node(1, "Pick one.", Add("started"));
            pick.Kind = DialogueNodeKind.Choice;
            pick.ActionsOnFinish.Add(Add("finished"));
            pick.Children.AddRange(new[] { 2, 3, 4 });
            // An option's actions as the editor offers them: on finish.
            DialogueNodeDef Option(int id, string text, string took)
            {
                var o = Node(id, text);
                o.ActionsOnFinish.Add(Set("took", took));
                return o;
            }
            var secret = Option(4, "Secret", "secret");
            secret.Conditions.Add(Is("gateOk", "true"));
            flow.Nodes.AddRange(new[] { pick, Option(2, "Left", "left"), Option(3, "Right", "right"), secret });
            // Each choice its own line after it: a node is under one parent.
            foreach (var choice in flow.Nodes.Skip(1).ToList())
            {
                choice.Children.Add(choice.Id + 3);
                flow.Nodes.Add(Node(choice.Id + 3, "You took [PV:took]."));
            }
            flow.RootNodeIds.Add(1);
            pack.Dialogues.Add(flow);

            var jumpy = new DialogueDef { Key = "jumpy", DisplayName = "jumpy", StartConditions = { Is("never", "true") } };
            var one = Node(1, "One.");
            one.Jump = new JumpDef { Mode = JumpMode.Jump, TargetTag = "end" };
            one.Children.Add(2);
            var skippedLine = Node(2, "Skipped.", Set("skipped", "true"));
            // The target a line of its own at the top: Game Creator's jump
            // plays the target's plain-line ancestors again after it, so one
            // under the jumping line would come back round to the jump forever.
            var end = Node(3, "End.", Set("jumped", "true"));
            end.Tag = "end";
            jumpy.Nodes.AddRange(new[] { one, skippedLine, end });
            jumpy.RootNodeIds.AddRange(new[] { 1, 3 });
            pack.Dialogues.Add(jumpy);

            // How Game Creator plays a line's children, which the research into the
            // game's variables rests on (Tools/Research/Variables): both children of
            // a plain line, in order? An Exit in the first, does it stop the second?
            // And an Exit in a first root, the second root?
            var kids = new DialogueDef { Key = "kids", DisplayName = "kids", StartConditions = { Is("never", "true") } };
            var parent = Node(1, "Parent.");
            parent.Children.AddRange(new[] { 2, 3 });
            kids.Nodes.AddRange(new[] { parent, Node(2, "First child.", Set("kidA", "true")), Node(3, "Second child.", Set("kidB", "true")) });
            kids.RootNodeIds.Add(1);
            pack.Dialogues.Add(kids);

            var kidExit = new DialogueDef { Key = "kidexit", DisplayName = "kidexit", StartConditions = { Is("never", "true") } };
            var exitParent = Node(1, "Parent.");
            exitParent.Children.AddRange(new[] { 2, 3 });
            var leaving = Node(2, "Leaving.", Set("exitA", "true"));
            leaving.Jump = new JumpDef { Mode = JumpMode.Exit };
            kidExit.Nodes.AddRange(new[] { exitParent, leaving, Node(3, "After the exit.", Set("exitB", "true")) });
            kidExit.RootNodeIds.Add(1);
            pack.Dialogues.Add(kidExit);

            var rootExit = new DialogueDef { Key = "rootexit", DisplayName = "rootexit", StartConditions = { Is("never", "true") } };
            var firstRoot = Node(1, "First root.", Set("rootExit", "true"));
            firstRoot.Jump = new JumpDef { Mode = JumpMode.Exit };
            rootExit.Nodes.AddRange(new[] { firstRoot, Node(2, "Second root.", Set("rootAfter", "true")) });
            rootExit.RootNodeIds.AddRange(new[] { 1, 2 });
            pack.Dialogues.Add(rootExit);

            var dice = new DialogueDef { Key = "dice", DisplayName = "dice", StartConditions = { Is("never", "true") } };
            // A random line is a line like any other - said, then one of its
            // own picked - as the game's are; this one goes on by itself.
            var roll = Node(1, "Rolling.");
            roll.Kind = DialogueNodeKind.Random;
            roll.Duration = NodeDurationMode.Timeout;
            roll.Timeout = 0.3f;
            roll.Children.AddRange(new[] { 2, 3 });
            foreach (var (nid, side) in new[] { (2, "A"), (3, "B") })
            {
                var face = Node(nid, "Side " + side + ".", Add("rolled" + side));
                face.Duration = NodeDurationMode.Timeout;
                face.Timeout = 0.3f;
                dice.Nodes.Add(face);
            }
            dice.Nodes.Insert(0, roll);
            dice.RootNodeIds.Add(1);
            pack.Dialogues.Add(dice);

            // A character with a bust of the pack's own, in two outfits: plain
            // pictures, nothing that blinks, talks or pulls a face.
            pack.Variables.Add(Var("beaOutfit", PackVariableType.String, BeaNight));
            OutfitDef Outfit(string key, string go, Color colour)
            {
                var outfit = new OutfitDef
                {
                    Key = key, GameObjectName = go, BlinkEnabled = false,
                    BaseSprite = Png(folder, "Busts/" + key + ".png", 256, 512, colour),
                    Mouth = { Enabled = false }, Expression = { Enabled = false },
                };
                outfit.Particles.Clear();
                return outfit;
            }
            var bea = new CharacterDef { Key = "bea", Name = "SuiteBea", DisplayName = "Bea", Pronouns = Pronouns.Female, BustSource = BustSource.Pack };
            bea.Outfits.Add(Outfit("day", BeaDay, Color.FromRgb(0x33, 0x66, 0xFF)));
            bea.Outfits.Add(Outfit("night", BeaNight, Color.FromRgb(0x11, 0x22, 0x44)));
            pack.Characters.Add(bea);
            var dress = new DialogueDef { Key = "dress", DisplayName = "dress", StartConditions = { Is("never", "true") } };
            var day = new DialogueNodeDef { Id = 1, Actor = "bea", Text = "Day clothes." };
            day.Children.Add(2);
            var night = new DialogueNodeDef { Id = 2, Actor = "bea", Outfit = "$beaOutfit", Text = "Changed." };
            dress.Nodes.AddRange(new[] { day, night });
            dress.RootNodeIds.Add(1);
            pack.Dialogues.Add(dress);
            // One of the game's characters whose portrait follows ANOTHER
            // character's face number: Chloe's busts copy Charlotte's (found by the
            // variable research, 1.9.0; Shared/VanillaBustWatches.cs).
            var chloe = VanillaCastSeed.Make(VanillaCharacters.Find(Follower) ?? throw new InvalidOperationException("No " + Follower + " among the game's characters."));
            var chloeBust = chloe.Outfits.FirstOrDefault(o => o.GameObjectName == FollowerBust)
                            ?? throw new InvalidOperationException(Follower + " has no outfit on " + FollowerBust + ".");
            pack.Characters.Add(chloe);
            var smile = new DialogueDef { Key = "face", DisplayName = "face", StartConditions = { Is("never", "true") } };
            // A line's Outfit names the bust's object, as Bea's lines do.
            smile.Nodes.Add(new DialogueNodeDef { Id = 1, Actor = chloe.Key, Outfit = chloeBust.GameObjectName, Expression = "Happy", Text = "Smiling." });
            smile.RootNodeIds.Add(1);
            pack.Dialogues.Add(smile);

            // The same speaker in a dialogue that leaves its busts at the end.
            var bow = new DialogueDef { Key = "bow", DisplayName = "bow", LeaveBustsAtEnd = true, StartConditions = { Is("never", "true") } };
            bow.Nodes.Add(new DialogueNodeDef { Id = 1, Actor = "bea", Outfit = BeaDay, Text = "Goodbye.", Duration = NodeDurationMode.Timeout, Timeout = 0.5f });
            bow.RootNodeIds.Add(1);
            pack.Dialogues.Add(bow);

            var auto = Script("auto", "By itself.", Set("autoRan", "true"), Set("autoGo", "false"));
            auto.StartConditions.Clear();
            auto.StartConditions.Add(Is("autoGo", "true"));
            pack.Dialogues.Add(auto);

            // On arriving at one of the game's places where the game may start
            // a conversation of its own, every box on the Dialogues tab left
            // unchecked: it plays only while none of the game's is playing.
            pack.Variables.Add(Var("arriveGo", PackVariableType.Bool, "false"));
            pack.Variables.Add(Var("arrived", PackVariableType.Int, "0"));
            var arrive = Script("arrive", "Here already.", Add("arrived"));
            arrive.StartConditions.Clear();
            arrive.StartConditions.Add(new NodeConditionDef
            {
                Type = NodeConditionTypes.LevelActive,
                Params = { ["level"] = "vanilla:" + ArrivalLevel },
            });
            arrive.StartConditions.Add(Is("arriveGo", "true"));
            pack.Dialogues.Add(arrive);

            // Play dialogue: "caller" asks for "target" on its line, "callgame"
            // for one of the game's conversations; each says when it ended.
            pack.Variables.Add(Var("playedTarget", PackVariableType.Int, "0"));
            pack.Variables.Add(Var("afterTarget", PackVariableType.String, ""));
            pack.Variables.Add(Var("afterGame", PackVariableType.String, ""));
            pack.Dialogues.Add(Script("target", "Played for.", Add("playedTarget")));
            pack.Dialogues.Add(Script("caller", "Calling.",
                Act(NodeActionTypes.PlayDialogue, ("source", "pack"), ("dialogue", "target"),
                    ("afterName", "afterTarget"), ("afterValue", "done"))));
            pack.Dialogues.Add(Script("callgame", "Calling the game.",
                Act(NodeActionTypes.PlayDialogue, ("source", "vanilla"), ("conversation", GameConversation),
                    ("afterName", "afterGame"), ("afterValue", "done"))));

            // Z5: one of the game's conversations, extended by one change (a line's
            // timeout), so its lines go into the translation file too.
            var gameLines = new SMSModForge.ViewModel.DialogueViewModel(new DialogueDef()) { WantsVanilla = true };
            gameLines.VanillaSource = VanillaDialogueCatalog.Find(GameLinesConversation);
            var timed = gameLines.Model.Nodes.Single(n => n.Id == GameLineTimed);
            timed.Duration = NodeDurationMode.Timeout;
            timed.Timeout = 2f;
            pack.Dialogues.Add(gameLines.Model);
            return pack;
        }

        /// <summary>Z5: the game's conversation the pack extends; its line the pack's
        /// translation has, in it; a line it does not; the line it changed.</summary>
        public const string GameLinesConversation = "8_Room_Talk/Kitchen/AnnaGropeLove";
        public const int GameLineTranslated = -1831575103;   // "T-Thank you, hun..."
        public const int GameLineLeft = 1550987397;          // "Maybe next time."
        public const int GameLineTimed = -1215123634;
        public const string GameLineInPortuguese = "O-Obrigada, querido...";

        /// <summary>The language the pack carries a translation into, and its
        /// one translated line: <c>flow</c>'s after Right.</summary>
        public const string TranslatedInto = "pt-BR", TranslatedLine = "Você pegou [PV:took].";

        /// <summary>Bea's two outfits' bust objects.</summary>
        public const string BeaDay = "SuiteBeaDay", BeaNight = "SuiteBeaNight";
        /// <summary>A game character whose portrait follows another's face number, and that portrait.</summary>
        public const string Follower = "Chloe", FollowerBust = "Choe_Base";

        /// <summary>Where <c>arrive</c> waits: the gas station, whose room talk
        /// starts a car-wash conversation of the game's on arrival when the car
        /// wash is unlocked and not cooling down, on a Monday (1.8E).</summary>
        public const string ArrivalLevel = "59_Gasstation";

        /// <summary>The game's conversation "callgame" plays: one the suite
        /// already plays (K3), Anna not being in the kitchen.</summary>
        public const string GameConversation = "8_Room_Talk/Kitchen/Annanotthere";

        /// <summary>The pack's translation, made the way the editor makes the
        /// file - every text of the pack listed - with one line filled in.</summary>
        public static void Translate(ModPack pack, string folder)
        {
            var (path, _) = PackTranslations.CreateOrUpdate(pack, folder, TranslatedInto);
            string key = PackTexts.LineKey("flow", "6");
            // Z5: and one of the game's lines in the conversation it extends.
            string gameKey = PackTexts.LineKey(pack.Dialogues.Single(d => d.Source != null && d.Source.EndsWith(GameLinesConversation, StringComparison.Ordinal)).Key,
                                               GameLineTranslated.ToString(System.Globalization.CultureInfo.InvariantCulture));
            var lines = File.ReadAllLines(path)
                            .Select(l => l.StartsWith(key + " ", StringComparison.Ordinal) || l.StartsWith(key + "=", StringComparison.Ordinal)
                                         ? key + " = " + TranslatedLine
                                         : l.StartsWith(gameKey + " ", StringComparison.Ordinal) || l.StartsWith(gameKey + "=", StringComparison.Ordinal)
                                         ? gameKey + " = " + GameLineInPortuguese : l)
                            .ToArray();
            if (!lines.Contains(key + " = " + TranslatedLine)) throw new InvalidOperationException("No " + key + " in " + path);
            if (!lines.Contains(gameKey + " = " + GameLineInPortuguese)) throw new InvalidOperationException("No " + gameKey + " in " + path);
            File.WriteAllLines(path, lines, new System.Text.UTF8Encoding(false));
        }
    }

    // ── What a save keeps ───────────────────────────────────────────────

    /// <summary>
    /// <c>suitesave</c>: <c>keptNumber</c>, <c>keptWords</c> and <c>keptList</c>
    /// are kept by a save; <c>lostNumber</c> is not. <c>dailyCount</c> goes back
    /// to 0 each morning; rule <c>newday</c> sets <c>dayTurned</c> as a day turns.
    /// </summary>
    /// <summary>
    /// The bust shader check (1.9.1, S areas): a character whose art says where
    /// each of its texels is, so every pixel the game draws says which texel it
    /// read, and the editor's port must name the same one. Coded with gaps,
    /// because the game draws through an HDR buffer that gives some 8-bit values
    /// back one lower (measured: red 147, 154, 191... never came back as
    /// themselves): red is x mod 64 and green the row from the top mod 64, each
    /// x4 + 2; blue says which 64-texel block, x16 + 8. A rounding of one level
    /// cannot turn one texel into another. One outfit a channel of the mask, one with all
    /// three, one with none. Blink, mouth and expressions off; an empty border
    /// eight texels wide, as a bust's edges are. And one more outfit,
    /// <see cref="PartsBust"/>, for how the art is loaded: the same art and a
    /// blink of the pack's own (S2).
    /// </summary>
    public static partial class Looks
    {
        public const string Id = "suitelook";
        public static readonly (string Key, string Bust, Color Mask)[] Outfits =
        {
            ("noise", "SuiteLookNoise", Color.FromArgb(255, 0, 0, 255)),
            ("wave", "SuiteLookWave", Color.FromArgb(255, 0, 255, 0)),
            ("bounce", "SuiteLookBounce", Color.FromArgb(255, 255, 0, 0)),
            ("all", "SuiteLookAll", Color.FromArgb(255, 255, 255, 255)),
            ("still", "SuiteLookStill", Color.FromArgb(0, 0, 0, 0)),
        };
        public const int Size = 256, Border = 8;
        public const string PartsBust = "SuiteLookParts";

        /// <summary>Two flat grey busts, opaque edge to edge (no border, so no
        /// rim): what the game draws over them is what its lights do to a bust,
        /// a multiply and an add per screen pixel (S4).</summary>
        public static readonly (string Key, string Bust, byte Grey)[] Greys =
        {
            ("grey-dark", "SuiteLookGreyDark", 64),
            ("grey-light", "SuiteLookGreyLight", 160),
        };

        /// <summary>A bust shaped like a person - head, neck, shoulders and a
        /// torso cut off by the frame - with see-through space around it and
        /// smooth edges, as a pack's art has: what a bust's shadow and its edge
        /// glow are measured on (S6). Still (no mask), coloured as the art.</summary>
        public const string FigureBust = "SuiteLookFigure";
        public const string WetFigureBust = "SuiteLookWetFigure";

        public static Color FigureAt(int x, int y)
        {
            int hits = 0;
            for (int sy = 0; sy < 4; sy++)
                for (int sx = 0; sx < 4; sx++)
                    if (InFigure(x + (sx + 0.5) / 4, y + (sy + 0.5) / 4)) hits++;
            if (hits == 0) return Color.FromArgb(0, 0, 0, 0);
            var c = ArtAt(Math.Clamp(x, Border, Size - Border - 1), Math.Clamp(y, Border, Size - Border - 1));
            return Color.FromArgb((byte)(hits * 255 / 16), c.R, c.G, c.B);
        }

        /// <summary>The look NPC's closed eyes: two shut lids on its head, a flat skin colour with a dark lash line,
        /// smooth-edged, nothing else.</summary>
        public static Color BlinkAt(int x, int y)
        {
            int hits = 0;
            for (int sy = 0; sy < 4; sy++)
                for (int sx = 0; sx < 4; sx++)
                    if (InEye(x + (sx + 0.5) / 4, y + (sy + 0.5) / 4)) hits++;
            if (hits == 0) return Color.FromArgb(0, 0, 0, 0);
            return IsLash(y) ? Color.FromArgb((byte)(hits * 255 / 16), 40, 24, 30) : Color.FromArgb((byte)(hits * 255 / 16), 224, 180, 160);
        }

        /// <summary>The closed eyes' lash lines alone (<see cref="BlinkAt"/>'s dark rows).</summary>
        public static Color LashAt(int x, int y) => IsLash(y) ? BlinkAt(x, y) : Color.FromArgb(0, 0, 0, 0);

        private static bool IsLash(int y) => Math.Abs(y + 0.5 - (EyeRow + 2)) < 1.5;

        public const int EyeRow = 78, EyeApart = 16;

        private static bool InEye(double x, double y)
        {
            double dy = (y - EyeRow) / 6.0;
            foreach (int side in new[] { -1, 1 })
            {
                double dx = (x - (128 + side * EyeApart)) / 11.0;
                if (dx * dx + dy * dy < 1) return true;
            }
            return false;
        }

        /// <summary>Texel space, rows from the top.</summary>
        private static bool InFigure(double x, double y)
        {
            double dx = x - 128;
            if (dx * dx + (y - 82) * (y - 82) < 40 * 40) return true;              // head
            if (Math.Abs(dx) < 18 && y >= 110 && y <= 140) return true;             // neck
            if (y >= 182) return Math.Abs(dx) < 100 + (y - 182) * 0.15;            // torso
            return y >= 130 && dx * dx / (100.0 * 100) + (y - 182) * (y - 182) / (52.0 * 52) < 1; // shoulders
        }

        public static Color ArtAt(int x, int y)
            => x < Border || y < Border || x >= Size - Border || y >= Size - Border
                ? Color.FromArgb(0, 0, 0, 0)
                : Color.FromArgb(255, (byte)(x % 64 * 4 + 2), (byte)(y % 64 * 4 + 2), (byte)(((x / 64) * 4 + y / 64) * 16 + 8));

        /// <summary>The texel (x, row from the top) a drawn colour names, or null
        /// for a colour that is not one of the art's (the game's interface over it).</summary>
        public static (int x, int y)? TexelOf(byte r, byte g, byte b)
        {
            int xr = (int)Math.Round((r - 2) / 4.0), yr = (int)Math.Round((g - 2) / 4.0), block = (int)Math.Round((b - 8) / 16.0);
            if (xr < 0 || xr > 63 || yr < 0 || yr > 63 || block < 0 || block > 15) return null;
            if (Math.Abs(r - (xr * 4 + 2)) > 1 || Math.Abs(g - (yr * 4 + 2)) > 1 || Math.Abs(b - (block * 16 + 8)) > 3) return null;
            return ((block / 4) * 64 + xr, (block % 4) * 64 + yr);
        }

        public static ModPack Make(string folder)
        {
            var pack = PackRepository.CreateEmpty(Id);
            pack.PackId = Id;
            string art = PngOf(folder, "Busts/look.png", Size, Size, ArtAt);
            var look = new CharacterDef { Key = "look", Name = "SuiteLook", DisplayName = "Look", Pronouns = Pronouns.Neutral, BustSource = BustSource.Pack };
            foreach (var (key, bust, mask) in Outfits)
            {
                var outfit = new OutfitDef
                {
                    Key = key, GameObjectName = bust, BlinkEnabled = false, BaseSprite = art,
                    MaskSprite = PngOf(folder, "Busts/" + key + "-mask.png", Size, Size, (_, _) => mask),
                    Mouth = { Enabled = false }, Expression = { Enabled = false },
                };
                outfit.Particles.Clear();
                look.Outfits.Add(outfit);
            }
            var parts = new OutfitDef
            {
                Key = "parts", GameObjectName = PartsBust, BaseSprite = art,
                BlinkSprite = PngOf(folder, "Busts/parts-blink.png", Size, Size, (x, y) => x is >= 100 and < 156 && y is >= 90 and < 100 ? Color.FromRgb(0x20, 0x10, 0x10) : Color.FromArgb(0, 0, 0, 0)),
                Mouth = { Enabled = false }, Expression = { Enabled = false },
            };
            parts.Particles.Clear();
            look.Outfits.Add(parts);
            var figure = new OutfitDef
            {
                Key = "figure", GameObjectName = FigureBust, BlinkEnabled = false,
                BaseSprite = PngOf(folder, "Busts/figure.png", Size, Size, FigureAt),
                Mouth = { Enabled = false }, Expression = { Enabled = false },
            };
            figure.Particles.Clear();
            look.Outfits.Add(figure);
            // ...and the same figure wet (S20, after 1.10.0: "busts can carry the same wet drops in dialogues, and the
            // bust preview doesn't show them yet" - "yes"): its Wet particle on from the start.
            var wet = new OutfitDef
            {
                Key = "wetfigure", GameObjectName = WetFigureBust, BlinkEnabled = false,
                BaseSprite = PngOf(folder, "Busts/figure.png", Size, Size, FigureAt),
                Mouth = { Enabled = false }, Expression = { Enabled = false },
            };
            wet.Particles.Clear();
            wet.Particles.Add(new ParticleRef { Preset = "Wet", Active = true });
            look.Outfits.Add(wet);
            // ...and under the shower's (S22, after 1.10.0: "there should be a toggle between the two wet types for both
            // busts and npcs").
            var showered = new OutfitDef
            {
                Key = "showerfigure", GameObjectName = ShowerFigureBust, BlinkEnabled = false,
                BaseSprite = PngOf(folder, "Busts/figure.png", Size, Size, FigureAt),
                Mouth = { Enabled = false }, Expression = { Enabled = false },
            };
            showered.Particles.Clear();
            showered.Particles.Add(new ParticleRef { Preset = ParticleRef.PresetShower, Active = true });
            look.Outfits.Add(showered);
            foreach (var (key, bust, grey) in Greys)
            {
                var flat = new OutfitDef
                {
                    Key = key, GameObjectName = bust, BlinkEnabled = false,
                    BaseSprite = PngOf(folder, "Busts/" + key + ".png", Size, Size, (_, _) => Color.FromRgb(grey, grey, grey)),
                    Mouth = { Enabled = false }, Expression = { Enabled = false },
                };
                flat.Particles.Clear();
                look.Outfits.Add(flat);
            }
            pack.Characters.Add(look);

            // An NPC of the pack's own, shaped as the figure and moved by noise,
            // standing in the PC's room - off until a check turns it on: how the
            // game draws a pack NPC (S9; 1.9.1, the author: "the NPC preview
            // should match the Character one because I assume they behave very
            // similarly. We might need to confirm"). No shadow: the NPC alone.
            pack.Npcs.Add(new NpcDef
            {
                Key = "looknpc", DisplayName = "Look NPC",
                Sprite = PngOf(folder, "Npcs/figure.png", Size, Size, FigureAt),
                Mask = PngOf(folder, "Npcs/figure-mask.png", Size, Size, (_, _) => Color.FromArgb(255, 0, 0, 255)),
                Shadow = { Enabled = false },
                // Its eyes shut: only the eyes, see-through round them - where a glow of the
                // closed eyes' own edges would show most (N2, the visual round of 2026-12-08).
                Blink = { Sprite = PngOf(folder, "Npcs/figure-blink.png", Size, Size, BlinkAt) },
            });
            pack.VanillaExtensions.Add(new VanillaPlaceExtensionDef
            {
                Source = "vanilla:" + NpcLevel,
                GameObjects =
                {
                    new GameObjectDef
                    {
                        Name = "NPCs", Role = GameObjectDef.RoleNpcRoot,
                        Npcs = { new NpcPlacementDef { Npc = "looknpc", Name = NpcName, StartActive = false, SortingOrder = 5,
                                                       Body = new NpcTransform { ScaleX = 2f, ScaleY = 2f } } },
                    },
                },
            });

            People(pack, folder);

            // A place of the pack's own: coded art that changes smoothly (red across,
            // green down, in rising and falling ramps), moved by its mask's left half
            // only - the right half is the control: how the game moves a pack place's
            // art (S10; 1.9.1, the author's "full shader check").
            pack.Places.Add(new PlaceDef
            {
                Key = PlaceKey, InternalName = PlaceObject, DisplayName = "Look Place",
                BaseSprite = PngOf(folder, "Places/look.png", PlaceW, PlaceH, PlaceArtAt),
                // A place has both layers (PlaceFactory skips one without); the far one
                // behind the opaque front, flat.
                SecondarySprite = PngOf(folder, "Places/look-back.png", PlaceW, PlaceH, (_, _) => Color.FromRgb(0x30, 0x30, 0x30)),
                MaskSprite = PngOf(folder, "Places/look-mask.png", PlaceMaskW, PlaceMaskH,
                                   (x, _) => x < PlaceMaskW / 2 ? Color.FromArgb(255, 255, 255, 255) : Color.FromArgb(0, 0, 0, 0)),
            });
            // A place of the pack's own lit by every kind of light (1.10.0): flat grey,
            // so what a light does is all that changes; the template's light changed,
            // a round light narrowed to a turned cone with a glow, a free shape and a
            // picture light - how the game lights a pack place (S11).
            string lightArt = PngOf(folder, "Places/light.png", PlaceW, PlaceH, (_, _) => Color.FromRgb(0x50, 0x50, 0x50));
            pack.Places.Add(new PlaceDef
            {
                Key = LightPlaceKey, InternalName = LightPlaceObject, DisplayName = "Light Place",
                BaseSprite = lightArt,
                SecondarySprite = PngOf(folder, "Places/light-back.png", PlaceW, PlaceH, (_, _) => Color.FromRgb(0x50, 0x50, 0x50)),
                GameObjects =
                {
                    new GameObjectDef
                    {
                        Name = TemplateLight.ObjectName, Bind = true,
                        Light = new LightDef { Color = "#FF8040", Strength = 0.35f, OuterRadius = 55f, Falloff = 0.607f, Glow = 0.5f },
                    },
                    new GameObjectDef
                    {
                        Name = "LampA", X = -5f, Y = 1.5f, RotationZ = 30f,
                        Light = new LightDef { Color = "#FFE0B0", Strength = 0.8f, OuterRadius = 3f, InnerRadius = 0.6f,
                                               OuterAngle = 120f, InnerAngle = 60f, Falloff = 0.5f, Glow = 0.3f },
                    },
                    new GameObjectDef
                    {
                        Name = "Window", X = 4f, Y = 1.5f,
                        Light = new LightDef { Shape = LightDef.ShapeFree, Color = "#80C0FF", Strength = 0.6f, Falloff = 0.5f, Edge = 0.6f,
                                               Points = { new[] { -1.2f, -1f }, new[] { 1.2f, -1f }, new[] { 0.2f, 1.6f } } },
                    },
                    new GameObjectDef
                    {
                        Name = "Pattern", X = 0f, Y = -2.5f, ScaleX = 3f, ScaleY = 3f,
                        Light = new LightDef { Shape = LightDef.ShapePicture, Strength = 1f,
                                               Picture = PngOf(folder, "Lights/pattern.png", 64, 32, PatternAt) },
                    },
                },
            });
            // ...one where a character stands by a light that lights the characters too (S13): its template
            // light removed, so no lamp casts the bust's shadow.
            pack.Places.Add(new PlaceDef
            {
                Key = CharacterPlaceKey, InternalName = CharacterPlaceObject, DisplayName = "Character Place",
                BaseSprite = lightArt,
                SecondarySprite = PngOf(folder, "Places/character-back.png", PlaceW, PlaceH, (_, _) => Color.FromRgb(0x50, 0x50, 0x50)),
                GameObjects =
                {
                    new GameObjectDef { Name = TemplateLight.ObjectName, Bind = true, RemoveLight = true },
                    new GameObjectDef
                    {
                        Name = CharacterLamp, X = -2.2f, Y = 0f,
                        Light = new LightDef { Color = "#FF7A1A", Strength = 1.5f, OuterRadius = 5f, InnerRadius = 0.8f, Glow = 0.35f, LightsCharacters = true },
                    },
                },
            });
            // ...the same keeping its template light, which casts the bust's shadow (S13).
            pack.Places.Add(new PlaceDef
            {
                Key = ShadowPlaceKey, InternalName = ShadowPlaceObject, DisplayName = "Shadow Place",
                BaseSprite = lightArt,
                SecondarySprite = PngOf(folder, "Places/shadow-back.png", PlaceW, PlaceH, (_, _) => Color.FromRgb(0x50, 0x50, 0x50)),
                GameObjects =
                {
                    new GameObjectDef
                    {
                        Name = CharacterLamp, X = -2.2f, Y = 0f,
                        Light = new LightDef { Color = "#FF7A1A", Strength = 1.5f, OuterRadius = 5f, InnerRadius = 0.8f, Glow = 0.35f, LightsCharacters = true },
                    },
                },
            });
            // ...the same at night (S13, S14): its own base light dark and blue, the characters' left alone.
            pack.Places.Add(new PlaceDef
            {
                Key = NightPlaceKey, InternalName = NightPlaceObject, DisplayName = "Night Place",
                BaseSprite = lightArt,
                SecondarySprite = PngOf(folder, "Places/night-back.png", PlaceW, PlaceH, (_, _) => Color.FromRgb(0x50, 0x50, 0x50)),
                GameObjects =
                {
                    new GameObjectDef { Name = NightDarkness, Light = new LightDef { Shape = LightDef.ShapeAmbient, Color = "#8C9CCC", Strength = 0.35f } },
                    new GameObjectDef
                    {
                        Name = CharacterLamp, X = -2.2f, Y = 0f,
                        Light = new LightDef { Color = "#FF7A1A", Strength = 1.5f, OuterRadius = 5f, InnerRadius = 0.8f, Glow = 0.35f, LightsCharacters = true },
                    },
                },
            });
            // ...one whose lamps drift with the cursor (S15, after 1.10.0): with the back picture (drifting apart from
            // the front, and the other way), by a strength of their own, and one made before lamps could drift.
            string driftWall = PngOf(folder, "Places/drift-wall.png", 64, 64, (_, _) => Color.FromRgb(0x80, 0x70, 0x60));
            pack.Places.Add(new PlaceDef
            {
                Key = DriftPlaceKey, InternalName = DriftPlaceObject, DisplayName = "Drift Place",
                BaseSprite = lightArt,
                SecondarySprite = PngOf(folder, "Places/drift-back.png", PlaceW, PlaceH, (_, _) => Color.FromRgb(0x50, 0x50, 0x50)),
                ParallaxStrength = 0.75f, ParallaxSecondaryStrength = 1.2f, ParallaxSecondaryReversed = true,
                GameObjects =
                {
                    new GameObjectDef { Name = DriftBackLamp, X = -4f, ParallaxDisabled = false,
                                        Light = new LightDef { Color = "#FFE0B0", Strength = 0.6f, OuterRadius = 2f } },
                    new GameObjectDef { Name = DriftOwnLamp, X = 0f, ParallaxDisabled = false, ParallaxStrength = 0.3f,
                                        Light = new LightDef { Color = "#B0E0FF", Strength = 0.6f, OuterRadius = 2f } },
                    new GameObjectDef { Name = DriftFrontLamp, X = 4f,
                                        Light = new LightDef { Color = "#FFB0B0", Strength = 0.6f, OuterRadius = 2f } },
                    // ...one of its own set not to be reversed, and pictures of the pack's (cloned from the back picture)
                    // by a strength of their own, one unset and one not reversed (after 1.10.0, FROM-PACK-TESTING #21).
                    new GameObjectDef { Name = DriftForwardLamp, X = 2f, ParallaxDisabled = false, ParallaxStrength = 0.3f, ParallaxReversed = false,
                                        Light = new LightDef { Color = "#B0FFB0", Strength = 0.6f, OuterRadius = 2f } },
                    new GameObjectDef { Name = DriftOwnWall, X = -2f, Y = 2f, Sprite = driftWall, ParallaxDisabled = false, ParallaxStrength = 0.55f },
                    new GameObjectDef { Name = DriftForwardWall, X = 2f, Y = 2f, Sprite = driftWall, ParallaxDisabled = false, ParallaxStrength = 0.55f,
                                        ParallaxReversed = false },
                    // ...and characters standing in it the same three ways (S16, after 1.10.0).
                    new GameObjectDef
                    {
                        Name = "NPCs", Role = GameObjectDef.RoleNpcRoot,
                        Npcs =
                        {
                            new NpcPlacementDef { Npc = "looknpc", Name = DriftBackCharacter, StartActive = true, ParallaxDisabled = false,
                                                  Body = new NpcTransform { X = -4f, Y = -2f } },
                            new NpcPlacementDef { Npc = "looknpc", Name = DriftOwnCharacter, StartActive = true, ParallaxDisabled = false,
                                                  ParallaxStrength = 0.3f, Body = new NpcTransform { X = 0f, Y = -2f } },
                            new NpcPlacementDef { Npc = "looknpc", Name = DriftFrontCharacter, StartActive = true,
                                                  Body = new NpcTransform { X = 4f, Y = -2f } },
                            new NpcPlacementDef { Npc = "looknpc", Name = DriftForwardCharacter, StartActive = true, ParallaxDisabled = false,
                                                  ParallaxStrength = 0.3f, ParallaxReversed = false, Body = new NpcTransform { X = 2f, Y = -2f } },
                        },
                    },
                },
            });
            // ...one whose NPCs object drifts, with the back picture, and a character standing in it (S16).
            pack.Places.Add(new PlaceDef
            {
                Key = CrowdPlaceKey, InternalName = CrowdPlaceObject, DisplayName = "Crowd Place",
                BaseSprite = lightArt,
                SecondarySprite = PngOf(folder, "Places/crowd-back.png", PlaceW, PlaceH, (_, _) => Color.FromRgb(0x50, 0x50, 0x50)),
                ParallaxStrength = 0.75f, ParallaxSecondaryStrength = 1.2f, ParallaxSecondaryReversed = true,
                GameObjects =
                {
                    new GameObjectDef
                    {
                        Name = "NPCs", Role = GameObjectDef.RoleNpcRoot, ParallaxDisabled = false,
                        Npcs = { new NpcPlacementDef { Npc = "looknpc", Name = CrowdCharacter, StartActive = true, Body = new NpcTransform { Y = -2f } } },
                    },
                },
            });
            // ...one where wet characters stand (S17, after 1.10.0, the author: "a proper preview of the wet effects"):
            // the game's drops (cloned from Anna_Towel) over a dark floor with nothing in front - one as the editor
            // makes it under a body twice the size, one whose drops are scaled on their own, one whose drops are turned.
            pack.Npcs.Add(new NpcDef
            {
                Key = WetNpc, DisplayName = "Wet NPC",
                Sprite = PngOf(folder, "Npcs/wet.png", 32, 32, (_, _) => Color.FromRgb(0x30, 0x30, 0x30)),
                Shadow = { Enabled = false },
                Wet = { Enabled = true, StartActive = true },
            });
            string wetFloor = PngOf(folder, "Places/wet.png", PlaceW, PlaceH, (_, _) => Color.FromRgb(0x10, 0x10, 0x10));
            pack.Places.Add(new PlaceDef
            {
                Key = WetPlaceKey, InternalName = WetPlaceObject, DisplayName = "Wet Place",
                BaseSprite = wetFloor,
                SecondarySprite = PngOf(folder, "Places/wet-back.png", PlaceW, PlaceH, (_, _) => Color.FromRgb(0x10, 0x10, 0x10)),
                GameObjects =
                {
                    new GameObjectDef
                    {
                        Name = "NPCs", Role = GameObjectDef.RoleNpcRoot,
                        Npcs =
                        {
                            new NpcPlacementDef { Npc = WetNpc, Name = WetPlain, StartActive = true,
                                                  Body = new NpcTransform { X = -7f, Y = -4f, ScaleX = 2f, ScaleY = 2f } },
                            // With an area of its own (the author: "make sure we're not actually changing the droplet size
                            // by doing that, just the area of the effect"): wide and low, turned with the Wet object.
                            new NpcPlacementDef { Npc = WetNpc, Name = WetTurned, StartActive = true,
                                                  Body = new NpcTransform { X = 0f, Y = -4f },
                                                  Wet = new NpcTransform { X = 0f, Y = 5f, RotZ = 45f },
                                                  WetEffect = new WetEffectDef { Width = WetTurnedAreaW, Height = WetTurnedAreaH } },
                            new NpcPlacementDef { Npc = WetNpc, Name = WetScaled, StartActive = true,
                                                  Body = new NpcTransform { X = 7f, Y = -4f },
                                                  Wet = new NpcTransform { X = 0f, Y = 5f, ScaleX = 2f, ScaleY = 0.5f } },
                        },
                        // Nested as SMSAndroids' bathroom showers are (the author: "the wet effects on previously edited
                        // NPCs (like the Anis ones on the bathroom) now show with a much larger area than before. Did we
                        // test this in game"): in a group scaled 0.745, the body 1.36, the Wet off its middle.
                        Children =
                        {
                            new GameObjectDef
                            {
                                Name = WetGroup, X = -0.655f, Y = -0.389f, ScaleX = 0.745f, ScaleY = 0.745f,
                                Npcs =
                                {
                                    new NpcPlacementDef { Npc = WetNpc, Name = WetNested, StartActive = true,
                                                          Body = new NpcTransform { X = -2.5f, Y = -1.94f, ScaleX = 1.36f, ScaleY = 1.36f },
                                                          Wet = new NpcTransform { X = 1.57f, Y = 5.79f } },
                                },
                            },
                        },
                    },
                },
            });
            // ...and two showers (S21, after 1.10.0, the author: "I think the shower one might actually be the one that
            // resembles an actual shower ... we might only want to apply the top and bottom settings to that one"): the
            // game's AnnaInShower system as it is, and one with every setting - its look set on its NPC and one of them
            // changed by the placement over it, its box the placement's ("NPC sets them, placements can change").
            pack.Npcs.Add(new NpcDef
            {
                Key = ShowerNpc, DisplayName = "Shower NPC",
                Sprite = PngOf(folder, "Npcs/shower.png", 32, 32, (_, _) => Color.FromRgb(0x30, 0x30, 0x30)),
                Shadow = { Enabled = false },
                Wet = ShowerNpcWet,
            });
            pack.Places.Add(new PlaceDef
            {
                Key = ShowerPlaceKey, InternalName = ShowerPlaceObject, DisplayName = "Shower Place",
                BaseSprite = PngOf(folder, "Places/shower.png", PlaceW, PlaceH, (_, _) => Color.FromRgb(0x48, 0x48, 0x48)),
                SecondarySprite = PngOf(folder, "Places/shower-back.png", PlaceW, PlaceH, (_, _) => Color.FromRgb(0x48, 0x48, 0x48)),
                GameObjects =
                {
                    new GameObjectDef
                    {
                        Name = "NPCs", Role = GameObjectDef.RoleNpcRoot,
                        Npcs =
                        {
                            new NpcPlacementDef { Npc = WetNpc, Name = ShowerPlain, StartActive = true,
                                                  Body = new NpcTransform { X = -5f, Y = -4f },
                                                  WetEffect = new WetEffectDef { Kind = WetEffectDef.KindShower } },
                            new NpcPlacementDef { Npc = ShowerNpc, Name = ShowerSet, StartActive = true,
                                                  Body = new NpcTransform { X = 4f, Y = -4f },
                                                  Wet = new NpcTransform { X = 0f, Y = 7f, ScaleX = 1.2f, ScaleY = 1.2f },
                                                  WetEffect = ShowerSetOwn },
                        },
                    },
                },
            });
            // ...one whose objects move by masks of their own (S19, after 1.10.0, the author: "a way to add masks to other
            // GOs in the place ... choose between the jiggle and level masks"): still, with the back layer's mask, by a
            // level's mask, by a jiggle's - the back layer with a mask of its own, so the back layer's differs from still.
            string checker = PngOf(folder, "Places/mask-checker.png", 256, 256,
                                   (x, y) => ((x / 8 + y / 8) % 2 == 0) ? Color.FromRgb(0xF0, 0xF0, 0xF0) : Color.FromRgb(0x20, 0x20, 0x20));
            string full = PngOf(folder, "Places/mask-full.png", 64, 64, (_, _) => Color.FromArgb(255, 255, 255, 255));
            string jiggleMask = PngOf(folder, "Places/mask-jiggle.png", 64, 64, (_, _) => Color.FromArgb(255, 0, 255, 255));
            // A magenta square in the middle of a clear picture, and a mask of nothing but noise (S40).
            string wholeArt = PngOf(folder, "Places/whole.png", WholeSize, WholeSize, (x, y) =>
                x >= WholeSize / 4 && x < WholeSize * 3 / 4 && y >= WholeSize / 4 && y < WholeSize * 3 / 4
                    ? Color.FromArgb(255, 255, 0, 255) : Color.FromArgb(0, 0, 0, 0));
            string wholeMask = PngOf(folder, "Places/mask-whole.png", 64, 64, (_, _) => Color.FromArgb(255, 0, 0, 255));
            // And one hard by its picture's right edge, which the same jiggle carries past it (S41).
            string edgeArt = PngOf(folder, "Places/past-edge.png", WholeSize, WholeSize, (x, y) =>
                x >= EdgeSquareLeft && x < WholeSize - EdgeGap && y >= WholeSize / 4 && y < WholeSize * 3 / 4
                    ? Color.FromArgb(255, 255, 0, 255) : Color.FromArgb(0, 0, 0, 0));
            pack.Places.Add(new PlaceDef
            {
                Key = MaskPlaceKey, InternalName = MaskPlaceObject, DisplayName = "Mask Place",
                BaseSprite = PngOf(folder, "Places/mask.png", PlaceW, PlaceH, (_, _) => Color.FromRgb(0x30, 0x30, 0x30)),
                SecondarySprite = PngOf(folder, "Places/mask-back.png", PlaceW, PlaceH, (_, _) => Color.FromRgb(0x30, 0x30, 0x30)),
                SecondaryMaskSprite = full,
                GameObjects =
                {
                    new GameObjectDef { Name = MaskStill, Sprite = checker, X = -6f, Y = 1f, SortingOrder = 5 },
                    new GameObjectDef { Name = MaskBack, Sprite = checker, X = -2f, Y = 1f, SortingOrder = 5, MaskKind = GameObjectDef.MaskBackLayer },
                    new GameObjectDef { Name = MaskLevel, Sprite = checker, X = 2f, Y = 1f, SortingOrder = 5, Mask = full },
                    new GameObjectDef { Name = MaskJiggle, Sprite = checker, X = 6f, Y = 1f, SortingOrder = 5, Mask = jiggleMask,
                                        MaskKind = GameObjectDef.MaskJiggle, Jiggle = NpcDef.NewNpcJiggle() },
                    // ...and one the jiggle carries a fixed way off where it stands (S40, after 1.10.1, the author: "if
                    // there's too much movement on the shader, some times the image gets clipped out"): noise at no
                    // scale and no speed moves every pixel the same way, always.
                    new GameObjectDef { Name = MaskWhole, Sprite = wholeArt, X = 0f, Y = -3f, SortingOrder = 5, Mask = wholeMask,
                                        MaskKind = GameObjectDef.MaskJiggle, Jiggle = WholeJiggle },
                    new GameObjectDef { Name = MaskPastEdge, Sprite = edgeArt, X = 4f, Y = -3f, SortingOrder = 5, Mask = wholeMask,
                                        MaskKind = GameObjectDef.MaskJiggle, Jiggle = WholeJiggle },
                },
            });
            // ...one with eleven navigator buttons (S18, after 1.10.0, the author: "do a proper render there instead of
            // just a PNG slapped onto it"): two rows, a button without words, numbers past nine.
            var hud = new PlaceDef
            {
                Key = HudPlaceKey, InternalName = HudPlaceObject, DisplayName = "Hud Place",
                BaseSprite = PngOf(folder, "Places/hud.png", PlaceW, PlaceH, (_, _) => Color.FromRgb(0x60, 0x70, 0x60)),
                SecondarySprite = PngOf(folder, "Places/hud-back.png", PlaceW, PlaceH, (_, _) => Color.FromRgb(0x60, 0x70, 0x60)),
            };
            foreach (var (target, label) in HudButtons) hud.NavigatorButtons.Add(new NavigatorButtonDef { Target = target, Label = label });
            pack.Places.Add(hud);
            // ...one where a picture floats (S24, after 1.10.0, the author: "monsters in vats ... move up and down in a
            // smooth way"): a unit up and down over two seconds, from its middle going up, a child riding on it, and one
            // beside it that does not float.
            string floaterArt = PngOf(folder, "Places/floater.png", 64, 64, (_, _) => Color.FromRgb(0xC0, 0x40, 0x40));
            pack.Places.Add(new PlaceDef
            {
                Key = FloatPlaceKey, InternalName = FloatPlaceObject, DisplayName = "Float Place",
                BaseSprite = PngOf(folder, "Places/float.png", PlaceW, PlaceH, (_, _) => Color.FromRgb(0x40, 0x48, 0x50)),
                SecondarySprite = PngOf(folder, "Places/float-back.png", PlaceW, PlaceH, (_, _) => Color.FromRgb(0x40, 0x48, 0x50)),
                GameObjects =
                {
                    new GameObjectDef
                    {
                        Name = Floater, Sprite = floaterArt, X = -3f, Y = 0f, SortingOrder = 5,
                        Components = { FloaterComponent },
                        Children = { new GameObjectDef { Name = FloaterRider, Sprite = floaterArt, X = 0f, Y = 1f, SortingOrder = 6 } },
                    },
                    new GameObjectDef { Name = NotFloating, Sprite = floaterArt, X = 3f, Y = 0f, SortingOrder = 5 },
                },
            });
            // ...one where components play (S25, after 1.10.0, the author: "for the components that show something
            // visually, would we be able to see what they do in real time?"): ModForge's fades, blink and random child,
            // and the game's CinemaSpriteChanger, ConcertLightSwing, CarInteriorShake (started and not) and
            // RandomSpriteBlender, set as PlaceComponentPreviewTests sets them.
            string thing = PngOf(folder, "Places/anim-thing.png", 50, 50, (_, _) => Color.FromRgb(0xC0, 0x80, 0x40));
            GameObjectDef Thing(string name, float x, float y, params ComponentDef[] components)
            {
                var g = new GameObjectDef { Name = name, Sprite = thing, X = x, Y = y, SortingOrder = 5 };
                g.Components.AddRange(components);
                return g;
            }
            ComponentDef Game(string type, params (string Key, object Value)[] values)
            {
                var c = new ComponentDef { Type = type };
                foreach (var (k, v) in values) c.Params[k] = Newtonsoft.Json.Linq.JToken.FromObject(v);
                return c;
            }
            var anim = new PlaceDef
            {
                Key = AnimPlaceKey, InternalName = AnimPlaceObject, DisplayName = "Anim Place",
                BaseSprite = PngOf(folder, "Places/anim.png", PlaceW, PlaceH, (_, _) => Color.FromRgb(0x30, 0x30, 0x38)),
                SecondarySprite = PngOf(folder, "Places/anim-back.png", PlaceW, PlaceH, (_, _) => Color.FromRgb(0x30, 0x30, 0x38)),
            };
            anim.GameObjects.Add(Thing("FadeIn", -6, 3, new ComponentDef { Type = PackComponentType.FadeInSprite, StartDelay = 0.5f, FadeDuration = 1f, TargetAlpha = 0.8f }));
            var fadeOut = Thing("FadeOut", -4, 3, new ComponentDef { Type = PackComponentType.FadeOutSprite, StartDelay = 0f, Duration = 1f, DeactivateOnComplete = true });
            fadeOut.Children.Add(Thing("FadeOutChild", 0, 1));
            anim.GameObjects.Add(fadeOut);
            anim.GameObjects.Add(Thing("Blink", -2, 3, new ComponentDef { Type = PackComponentType.BlinkingSprite, BlinkInterval = 0.5f, MinAlpha = 0.2f, MaxAlpha = 0.9f }));
            var pickerObj = Thing("Picker", 0, 3, new ComponentDef { Type = PackComponentType.RandomChildActivator });
            for (int i = 0; i < 3; i++) pickerObj.Children.Add(Thing("Pick" + i, i, 0));
            anim.GameObjects.Add(pickerObj);
            var cinemaObj = Thing("Cinema", 4, 3, Game("CinemaSpriteChanger", ("activationInterval", 0.5)));
            for (int i = 0; i < 3; i++) cinemaObj.Children.Add(Thing("Frame" + i, i, 0));
            anim.GameObjects.Add(cinemaObj);
            anim.GameObjects.Add(Thing("Swing", -6, -2, Game("ConcertLightSwing", ("minAngle", -30), ("maxAngle", 30), ("swingSpeed", 0.5), ("useEasing", false),
                                                            ("speedVariation", 0), ("randomizeStartPhase", false))));
            anim.GameObjects.Add(Thing("Shake", -2, -2, Game("CarInteriorShake", ("shakeOnStart", true), ("shakeIntensity", 0.5), ("shakeSpeed", 10))));
            anim.GameObjects.Add(Thing("NoShake", 0, -2, Game("CarInteriorShake", ("shakeIntensity", 0.5), ("shakeSpeed", 10))));
            var blenderObj = Thing("Blender", 3, -2, Game("RandomSpriteBlender", ("blendDuration", 0.3), ("minDelay", 0.3), ("maxDelay", 0.5)));
            for (int i = 0; i < 2; i++) blenderObj.Children.Add(Thing("Blended" + i, i, 0));
            anim.GameObjects.Add(blenderObj);
            pack.Places.Add(anim);
            // ...and one with nothing but a striped picture that scrolls its texture (S26): does the game's
            // OffsetScrolling move a sprite's picture at all? (It scrolls its renderer's shared material.)
            var scroll = new PlaceDef
            {
                Key = ScrollPlaceKey, InternalName = ScrollPlaceObject, DisplayName = "Scroll Place",
                BaseSprite = PngOf(folder, "Places/scroll.png", PlaceW, PlaceH, (_, _) => Color.FromRgb(0x20, 0x20, 0x20)),
                SecondarySprite = PngOf(folder, "Places/scroll-back.png", PlaceW, PlaceH, (_, _) => Color.FromRgb(0x20, 0x20, 0x20)),
            };
            var striped = new GameObjectDef
            {
                Name = "Striped", SortingOrder = 5,
                Sprite = PngOf(folder, "Places/striped.png", 128, 64, (x, _) => (x / 8) % 2 == 0 ? Color.FromRgb(0xF0, 0xF0, 0xF0) : Color.FromRgb(0x10, 0x10, 0xF0)),
            };
            striped.Components.Add(Game("OffsetScrolling", ("scrollSpeed", 0.37)));
            scroll.GameObjects.Add(striped);
            pack.Places.Add(scroll);
            // ...one with a copy of the player's room's buttons (S23, after 1.10.0, the author: "I don't see the player
            // room buttons in the preview of the Bedroom for Androids at all"), as the Androids Bedroom has it: the
            // Sleep button moved, the Calendar switched off, the drift set to nothing so the cursor moves nothing.
            pack.Places.Add(new PlaceDef
            {
                Key = ButtonsPlaceKey, InternalName = ButtonsPlaceObject, DisplayName = "Buttons Place",
                BaseSprite = PngOf(folder, "Places/buttons.png", PlaceW, PlaceH, (_, _) => Color.FromRgb(0x58, 0x60, 0x70)),
                SecondarySprite = PngOf(folder, "Places/buttons-back.png", PlaceW, PlaceH, (_, _) => Color.FromRgb(0x58, 0x60, 0x70)),
                GameObjects =
                {
                    new GameObjectDef
                    {
                        Name = RoomButtonsObject, CopyOf = RoomButtons, StartActive = true, OverrideActive = true,
                        Children =
                        {
                            new GameObjectDef
                            {
                                Name = "Player_Room_Buttons", Bind = true, OverrideParallax = true, ParallaxStrength = 0f,
                                Children =
                                {
                                    new GameObjectDef { Name = "SleepButton", Bind = true, OverrideTransform = true, X = RoomSleepAt[0], Y = RoomSleepAt[1] },
                                    new GameObjectDef { Name = "CalendarButton", Bind = true, OverrideActive = true, StartActive = false },
                                },
                            },
                        },
                    },
                },
            });
            // ...and one whose template light is removed (S12): switched off in the game.
            pack.Places.Add(new PlaceDef
            {
                Key = DarkPlaceKey, InternalName = DarkPlaceObject, DisplayName = "Dark Place",
                BaseSprite = lightArt,
                SecondarySprite = PngOf(folder, "Places/dark-back.png", PlaceW, PlaceH, (_, _) => Color.FromRgb(0x50, 0x50, 0x50)),
                GameObjects = { new GameObjectDef { Name = TemplateLight.ObjectName, Bind = true, RemoveLight = true } },
            });
            return pack;
        }

        /// <summary>The light place (<see cref="Make"/>, S11): its key and object, and the objects whose lights it has.</summary>
        public const string LightPlaceKey = "lightplace", LightPlaceObject = "LightPlace";
        /// <summary>A place where a character stands by a light that lights the characters too (S13).</summary>
        public const string CharacterPlaceKey = "characterplace", CharacterPlaceObject = "CharacterPlace", CharacterLamp = "CharacterLamp";
        /// <summary>The same at night: its darkness object (S13, S14).</summary>
        public const string NightPlaceKey = "nightplace", NightPlaceObject = "NightPlace", NightDarkness = "Darkness";
        /// <summary>The same, keeping its template light (S13): the bust's shadow from it.</summary>
        public const string ShadowPlaceKey = "shadowplace", ShadowPlaceObject = "ShadowPlace";
        /// <summary>A place whose template light is removed (S12).</summary>
        public const string DarkPlaceKey = "darkplace", DarkPlaceObject = "DarkPlace";
        /// <summary>A place whose lamps drift with the cursor (S15): with the back picture, by their own strength, and
        /// one made before lamps could drift.</summary>
        public const string DriftPlaceKey = "driftplace", DriftPlaceObject = "DriftPlace",
                            DriftBackLamp = "BackLamp", DriftOwnLamp = "OwnLamp", DriftFrontLamp = "FrontLamp",
                            DriftForwardLamp = "ForwardLamp", DriftOwnWall = "OwnWall", DriftForwardWall = "ForwardWall";
        /// <summary>The characters standing in the drift place (S16), the same three ways as its lamps, and one by its own
        /// strength set not to be reversed.</summary>
        public const string DriftBackCharacter = "BackGuest", DriftOwnCharacter = "OwnGuest", DriftFrontCharacter = "FrontGuest",
                            DriftForwardCharacter = "ForwardGuest";
        /// <summary>A place whose NPCs object drifts with the back picture, and the character standing in it (S16).</summary>
        public const string CrowdPlaceKey = "crowdplace", CrowdPlaceObject = "CrowdPlace", CrowdCharacter = "CrowdGuest";
        /// <summary>The place whose objects move by masks (S19), and its four objects.</summary>
        public const string MaskPlaceKey = "maskplace", MaskPlaceObject = "MaskPlace",
                            MaskStill = "Still", MaskBack = "BackLayers", MaskLevel = "OwnLevel", MaskJiggle = "OwnJiggle",
                            MaskWhole = "WholePicture", MaskPastEdge = "PastTheEdge";
        /// <summary>The whole-picture object's art (S40): this many texels square, its middle half a magenta square.</summary>
        public const int WholeSize = 128;
        /// <summary>The past-the-edge object's art (S41): a magenta square from this column to this far short of the
        /// picture's right edge, its middle half up and down.</summary>
        public const int EdgeSquareLeft = 68, EdgeGap = 4;
        /// <summary>Its jiggle: no bounce, no wave; noise at no scale and no speed, so the noise is the same everywhere
        /// and always - by the shader's own sums, about a sixth of the picture to the right, and up or down by its
        /// hash at 100.</summary>
        public static JiggleParams WholeJiggle => new()
        {
            Speed = 0f, Strength = 0f, Frequency = 4f, NoiseScale = 0f, NoiseSpeed = 0f, NoiseStrength = 0.4f,
        };
        /// <summary>The place with eleven navigator buttons (S18): where each goes and its words.</summary>
        public const string HudPlaceKey = "hudplace", HudPlaceObject = "HudPlace";
        /// <summary>The place with a picture whose texture scrolls (S26).</summary>
        public const string ScrollPlaceKey = "scrollplace", ScrollPlaceObject = "ScrollPlace";
        /// <summary>The place where components play (S25).</summary>
        public const string AnimPlaceKey = "animplace", AnimPlaceObject = "AnimPlace";
        /// <summary>The place where a picture floats (S24).</summary>
        public const string FloatPlaceKey = "floatplace", FloatPlaceObject = "FloatPlace", Floater = "Floater", FloaterRider = "Rider",
                            NotFloating = "Still";
        public static ComponentDef FloaterComponent => new()
        {
            Type = PackComponentType.FloatingSprite, FloatHeight = 1f, FloatPeriod = 2f, FloatSway = 0f, FloatStart = 0f, FloatRandomStart = false,
        };
        /// <summary>The place with a copy of the player's room's buttons (S23).</summary>
        public const string ButtonsPlaceKey = "buttonsplace", ButtonsPlaceObject = "ButtonsPlace",
                            RoomButtons = "5_Levels/5_MyRoom/PlayerRoom_ButtonCanvas", RoomButtonsObject = "PlayerRoom_ButtonCanvas";
        /// <summary>Where the copy's Sleep button is moved to: canvas pixels from the middle of its parent.</summary>
        public static readonly float[] RoomSleepAt = { 0f, -140f };
        public static readonly (string Target, string Label)[] HudButtons =
        {
            ("vanilla:5_MyRoom", ""), ("self:" + WetPlaceKey, "Wet Place"), ("self:" + DriftPlaceKey, "Drift"),
            ("self:" + CrowdPlaceKey, "Back to the Crowd"), ("self:" + LightPlaceKey, "Light"), ("self:" + DarkPlaceKey, "Dark"),
            ("self:" + NightPlaceKey, "Night"), ("self:" + ShadowPlaceKey, "Shadow"), ("self:" + CharacterPlaceKey, "Character"),
            ("vanilla:14_Beach", "Beach"), ("vanilla:5_MyRoom", "Hallway"),
        };
        /// <summary>The place where wet characters stand (S17): the NPC, and its three placements.</summary>
        public const string WetPlaceKey = "wetplace", WetPlaceObject = "WetPlace", WetNpc = "wetnpc",
                            WetPlain = "WetPlain", WetTurned = "WetTurned", WetScaled = "WetScaled",
                            WetGroup = "Shower", WetNested = "WetNested";
        public const float WetTurnedAreaW = 8f, WetTurnedAreaH = 2f;
        /// <summary>The shower place (S21): the game's shower as it is, and one with every setting.</summary>
        public const string ShowerPlaceKey = "showerplace", ShowerPlaceObject = "ShowerPlace", ShowerPlain = "ShowerPlain", ShowerSet = "ShowerSet",
                            ShowerNpc = "showernpc";
        /// <summary>What the set shower is in the end: its NPC's look (<see cref="ShowerNpcWet"/>) with its placement's
        /// own values over it (<see cref="ShowerSetOwn"/>) - the game must merge them as the editor does.</summary>
        public static WetEffectDef ShowerSettings => new()
        {
            Kind = WetEffectDef.KindShower, Width = 3f, Height = 3f, FromTop = true, Floor = true,
            Tint = "#FFA080C0", Amount = 0.5f, Size = 1.5f, Fall = 0.8f,
        };
        /// <summary>The set shower's NPC: the kind, the tint, the size and the fall; twice the drops, which its placement
        /// halves and halves again.</summary>
        public static NpcWetDef ShowerNpcWet => new()
        {
            Enabled = true, StartActive = true, Kind = WetEffectDef.KindShower, Tint = "#FFA080C0", Amount = 2f, Size = 1.5f, Fall = 0.8f,
        };
        /// <summary>What the set shower's placement says itself: the box, the top and the floor, and its own amount.</summary>
        public static WetEffectDef ShowerSetOwn => new() { Width = 3f, Height = 3f, FromTop = true, Floor = true, Amount = 0.5f };
        /// <summary>The figure with the shower's drops (S22).</summary>
        public const string ShowerFigureBust = "SuiteLookShowerFigure";
        public static readonly string[] LightObjects = { TemplateLight.ObjectName, "LampA", "Window", "Pattern" };

        /// <summary>The picture light's picture: warm and cool stripes, fading out to the right, a see-through square in the middle.</summary>
        public static Color PatternAt(int x, int y)
        {
            if (x >= 28 && x < 36 && y >= 12 && y < 20) return Color.FromArgb(0, 255, 255, 255);
            byte a = (byte)(255 - x * 3);
            return x / 8 % 2 == 0 ? Color.FromArgb(a, 255, 180, 60) : Color.FromArgb(a, 60, 160, 255);
        }

        /// <summary>The look place (<see cref="Make"/>): its key, object, art and mask.</summary>
        public const string PlaceKey = "lookplace", PlaceObject = "LookPlace";
        public const int PlaceW = 1024, PlaceH = 576, PlaceMaskW = 256, PlaceMaskH = 144;

        public static Color PlaceArtAt(int x, int y) => Color.FromRgb(Ramp(x, 64), Ramp(y, 48), 128);

        private static byte Ramp(int p, int period)
        {
            int k = p % period, half = period / 2;
            return (byte)((k < half ? k : period - k) * 255 / half);
        }

        /// <summary>The look NPC (<see cref="Make"/>): its object, the level it stands in, its path.</summary>
        public const string NpcName = "SuiteLookNpc", NpcLevel = "5_MyRoom";
        public static string NpcPath => "5_Levels/" + NpcLevel + "/NPCs/" + NpcName;
    }

    public static class Saving
    {
        public const string Id = "suitesave";

        public static ModPack Make()
        {
            var pack = PackRepository.CreateEmpty(Id);
            pack.PackId = Id;
            pack.Variables.Add(Var("keptNumber", PackVariableType.Int, "0", persisted: true));
            pack.Variables.Add(Var("keptWords", PackVariableType.String, "", persisted: true));
            pack.Variables.Add(Var("keptList", PackVariableType.List, "", persisted: true));
            pack.Variables.Add(Var("lostNumber", PackVariableType.Int, "0", persisted: false));
            // A new day: one back to its default each morning, and a rule that
            // runs as the day turns.
            var daily = Var("dailyCount", PackVariableType.Int, "0", persisted: true);
            daily.RefreshMode = PackVariableRefreshMode.Daily;
            pack.Variables.Add(daily);
            pack.Variables.Add(Var("dayTurned", PackVariableType.Bool, "false", persisted: true));
            pack.IntegrationRules.Add(new UpdateRuleDef
            {
                Key = "newday", TriggerMode = UpdateRuleTriggerMode.OnDayChange,
                Actions = { Act(NodeActionTypes.SetVariable, ("name", "dayTurned"), ("value", "true")) },
            });
            // The day after keptNumber last changed, as the save remembers it (2.0.0).
            pack.Variables.Add(Var("aDayLater", PackVariableType.Bool, "false"));
            pack.IntegrationRules.Add(new UpdateRuleDef
            {
                Key = "later", TriggerMode = UpdateRuleTriggerMode.OnRisingEdge,
                Conditions = { new NodeConditionDef { Type = NodeConditionTypes.Day, Params = {
                    ["look"] = SMSModForge.Shared.GameDay.SinceVariable, ["variable"] = "keptNumber", ["amount"] = SMSModForge.Shared.GameDay.Exactly, ["count"] = "1" } } },
                Actions = { Act(NodeActionTypes.SetVariable, ("name", "aDayLater"), ("value", "true")) },
            });
            return pack;
        }
    }

    /// <summary>
    /// <c>suitebare</c> (1.10.0): a pack that names the game's characters by token and touches none of them - no
    /// character of its own, none of the game's changed or renamed, by this pack or (for Adrian) by any other the
    /// suite installs. As a pack's author reported it (Discord, 2026-11-20): Validate said "Names Anna in plain
    /// text" and offered {name:anna}; written so, "in-game it printed {name:anna} literally" while {PC} and [PV:]
    /// worked. K9's own line names characters a pack declares or renames; this is the one nobody declares.
    /// <list type="bullet">
    ///   <item><c>plain</c>: a line with the two tokens and nothing else to fill in - read once, as the pack loads.</item>
    ///   <item><c>counted</c>: a token beside a <c>[PV:]</c> - read as the line is said.</item>
    /// </list>
    /// </summary>
    public static class BareNames
    {
        public const string Id = "suitebare";
        public const string Plain = "Hello {name:anna}, meet {name:adrian}.";
        public const string PlainShown = "Hello Anna, meet Adrian.";
        public const string Counted = "Told [PV:count] times, {name:adrian}.";
        public const string CountedShown = "Told 3 times, Adrian.";

        public static ModPack Make()
        {
            var pack = PackRepository.CreateEmpty(Id);
            pack.PackId = Id;
            pack.Variables.Add(Var("never", PackVariableType.Bool, "false"));
            pack.Variables.Add(Var("count", PackVariableType.Int, "3"));
            var plain = Script("plain", Plain);
            var counted = Script("counted", Counted);
            // Long enough on screen to be read back.
            plain.Nodes[0].Timeout = 3f;
            counted.Nodes[0].Timeout = 3f;
            pack.Dialogues.Add(plain);
            pack.Dialogues.Add(counted);
            return pack;
        }
    }

    /// <summary>A conversation of one short line nobody has to click past,
    /// doing its actions as it starts - and never starting on its own: the
    /// bridge starts it (its start condition never holds).</summary>
    public static DialogueDef Script(string key, string text, params NodeActionDef[] actions)
    {
        var d = new DialogueDef { Key = key, DisplayName = key };
        var line = new DialogueNodeDef { Id = 1, Text = text, Duration = NodeDurationMode.Timeout, Timeout = 0.5f };
        line.ActionsOnStart.AddRange(actions);
        d.Nodes.Add(line);
        d.RootNodeIds.Add(1);
        d.StartConditions.Add(Is("never", "true"));
        return d;
    }
}
