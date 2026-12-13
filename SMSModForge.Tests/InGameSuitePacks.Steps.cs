using System.Collections.Generic;
using System.Linq;
using SMSModForge.Model;
using SMSModForge.Shared;

namespace SMSModForge.Tests;

internal static partial class InGameSuitePacks
{
    /// <summary>An action done only if a pack variable is this.</summary>
    public static NodeActionDef OnlyIf(NodeActionDef action, params NodeConditionDef[] conditions)
    {
        action.OnlyIf.AddRange(conditions);
        return action;
    }

    /// <summary>Writes a letter at the end of a text: what ran, in the order it ran.</summary>
    public static NodeActionDef Write(string variable, string text) => Change(variable, VarChange.AddText, text);

    public static NodeActionDef Change(string variable, string how, string value, string to = "")
        => Act(NodeActionTypes.ChangeVariable, ("name", variable), (VarChange.OperationParam, how), (VarChange.ValueParam, value), (VarChange.ToParam, to));

    public static NodeActionDef RunSet(string key) => Act(NodeActionTypes.RunActionSet, (ActionSets.SetParam, key));

    /// <summary>
    /// <c>suitesteps</c> (2.0.0): what actions and conditions can do since, each started by a switch <c>…Go</c> turning true.
    /// What ran is written in a text of its own, a letter each, so the order is read back too.
    /// <list type="bullet">
    ///   <item><c>setGo</c>: a, the set <c>outer</c> (1, half a second, the set <c>inner</c> (2, half a second), 3), z.</item>
    ///   <item><c>loopGo</c>: the set <c>loop</c>, which writes x and runs itself; then e.</item>
    ///   <item><c>ifGo</c>: <c>met</c> turned on, then y only if it is on and n only if it is off.</item>
    ///   <item><c>sumGo</c>: 3 x 2.5; 50 kept within 0 and 20; a number from 4 to 6; <c>ten</c> held to "between" and "one of".</item>
    ///   <item><c>dayGo</c>: a letter for each way the Day condition looks, for a Wednesday that is the 17th of autumn, and a dash
    ///   for its opposite; <c>tripGo</c>: the weekend, and not the Wednesday.</item>
    ///   <item><c>sinceGo</c>: how many days since <c>gift</c> changed, 0 to 2, and a dash for <c>never</c>, which never does.</item>
    ///   <item><c>playedGo</c>: what has been played, of the dialogue <c>chat</c> and of one of the game's conversations.</item>
    ///   <item><c>pcMine</c>, <c>pcGame</c>, <c>pcWrong</c>, <c>pcBack</c> select the PC's wallpaper: the pack's, the game's, one
    ///   that is not there, the player's own again. <c>pcAsk</c>: which it is now.</item>
    ///   <item><c>camera_...</c>, one each of <see cref="CameraSteps"/>.</item>
    ///   <item>The place <see cref="Stage"/>: the <see cref="ThingsToMove"/> with the four old actions converted, and <c>Post</c>,
    ///   which <c>animate_...</c> animates, one each of <see cref="AnimateSteps"/>; <c>wear</c>: a line by Dana in each of her
    ///   two outfits.</item>
    ///   <item><c>packsGo</c>: which other packs are installed.</item>
    ///   <item><c>music_...</c>, one each for <see cref="MusicSteps"/>: what the Music action does.</item>
    /// </list>
    /// </summary>
    public static class Steps
    {
        public const string Id = "suitesteps";

        /// <summary>One of the game's, of two lines, that does nothing but say them and that no other check plays.</summary>
        public const string GameConversation = "8_Room_Talk/Kitchen/Pre_events/AnnaAdrianQuickyThanks";

        /// <summary>Two of the game's tracks no other pack of the suite changes or plays in place of.</summary>
        public const string TrackA = "Romantic", TrackB = "Hiking";

        /// <summary>What each <c>music_...</c> rule does.</summary>
        public static readonly (string Name, (string Key, string Value)[] Does)[] MusicSteps =
        {
            ("toA", new[] { ("do", MusicDo.Switch), ("music", TrackA) }),
            ("toB", new[] { ("do", MusicDo.Switch), ("music", TrackB), ("fade", "1.5") }),
            ("room", new[] { ("do", MusicDo.Switch), ("music", VanillaMusic.Default) }),
            ("back", new[] { ("do", MusicDo.Back) }),
            ("backAgain", new[] { ("do", MusicDo.Back), ("resume", "false") }),
            ("half", new[] { ("do", MusicDo.Loudness), ("loudness", "50") }),
            ("loud", new[] { ("do", MusicDo.Loudness), ("loudness", "300") }),
            ("down", new[] { ("do", MusicDo.Loudness), ("loudness", "0"), ("seconds", "2") }),
            ("slow", new[] { ("do", MusicDo.Speed), ("speed", "50") }),
            ("wall", new[] { ("do", MusicDo.Muffle) }),
            ("pause", new[] { ("do", MusicDo.Pause) }),
            ("goOn", new[] { ("do", MusicDo.Continue) }),
            ("again", new[] { ("do", MusicDo.Restart) }),
            ("stop", new[] { ("do", MusicDo.Stop) }),
        };

        private static NodeConditionDef Asks(string type, params (string Key, string Value)[] p)
        {
            var c = new NodeConditionDef { Type = type };
            foreach (var (k, v) in p) c.Params[k] = v;
            return c;
        }

        private static NodeConditionDef Day(string look, params (string Key, string Value)[] p)
            => Asks(NodeConditionTypes.Day, p.Prepend((GameDay.LookParam, look)).ToArray());

        private static NodeConditionDef Where(string name, string comparison, string value, string to = "")
        {
            var c = new NodeConditionDef { Type = NodeConditionTypes.VariableCompare };
            foreach (var (k, v) in new[] { ("source", "pack"), ("name", name), ("comparison", comparison), ("value", value), (VarChange.ToParam, to) })
                if (v.Length > 0) c.Params[k] = v;
            return c;
        }

        private static UpdateRuleDef When(string variable, params NodeActionDef[] actions)
        {
            var rule = new UpdateRuleDef { Key = variable, DisplayName = variable, TriggerMode = UpdateRuleTriggerMode.OnRisingEdge, Conditions = { Is(variable, "true") } };
            rule.Actions.AddRange(actions);
            return rule;
        }

        private static ActionSetDef Set(string key, params NodeActionDef[] actions)
        {
            var set = new ActionSetDef { Key = key, DisplayName = key };
            set.Actions.AddRange(actions);
            return set;
        }

        private static NodeActionDef Wait(string seconds) => Act(NodeActionTypes.Wait, ("seconds", seconds));

        /// <summary>The wallpaper the pack has, which its own list never offers, and one of the game's that no pack changes.</summary>
        public const string PcOne = "pcOne", PcGames = "Wallpaper (4)";

        private static NodeActionDef Select(string which) => which == PcWallpaper.Players
            ? Act(NodeActionTypes.SelectPcWallpaper, (PcWallpaper.SelectParam, PcWallpaper.Players))
            : Act(NodeActionTypes.SelectPcWallpaper, (PcWallpaper.SelectParam, PcWallpaper.Named), (PcWallpaper.WallpaperParam, which));

        private static NodeConditionDef Selected(string which) => Asks(NodeConditionTypes.PcWallpaperIs, Select(which).Params.Select(p => (p.Key, p.Value)).ToArray());

        private static NodeConditionDef Has(string pack, string atLeast = "")
            => Asks(NodeConditionTypes.PackInstalled, (InstalledPack.PackParam, pack), (InstalledPack.VersionParam, atLeast));

        /// <summary>What the pack can have the camera do, each by <c>camera_(name)</c>.</summary>
        public static readonly (string Name, (string Key, string Value)[] Does)[] CameraSteps =
        {
            ("zoom", new[] { ("move", CameraMoves.Zoom), ("percent", "200"), ("spotX", "30"), ("spotY", "70"), ("seconds", "0"), ("once", "false") }),
            ("out", new[] { ("move", CameraMoves.Zoom), ("percent", "80"), ("seconds", "0"), ("once", "false") }),
            ("slide", new[] { ("move", CameraMoves.Slide), ("x", "10"), ("y", "-5"), ("seconds", "0"), ("once", "false"), ("hideEdges", "false") }),
            ("tilt", new[] { ("move", CameraMoves.Tilt), ("degrees", "12"), ("seconds", "0"), ("once", "false") }),
            ("over", new[] { ("move", CameraMoves.Flip), ("seconds", "0"), ("once", "false") }),
            ("bars", new[] { ("move", CameraMoves.Bars), ("bars", "12"), ("seconds", "0"), ("once", "false") }),
            ("shake", new[] { ("move", CameraMoves.Shake), ("lasts", "1") }),
            ("shaking", new[] { ("move", CameraMoves.Shake), ("strength", "$strong"), ("once", "false") }),
            ("calm", new[] { ("move", CameraMoves.Clear), ("clear", CameraMoves.Shake), ("seconds", "0.2") }),
            ("clear", new[] { ("move", CameraMoves.Clear), ("seconds", "0") }),
        };

        public const string Stage = "checkstage", StageObject = "CheckStage", DanaDay = "SuiteDanaDay", DanaNight = "SuiteDanaNight",
                            OfTheHud = "9_MainCanvas/TalkButton/Button";

        /// <summary>What each <c>animate_...</c> rule does, and to what: the Post, unless it says another.</summary>
        public static readonly (string Name, string Target, (string Key, string Value)[] Does)[] AnimateSteps =
        {
            ("lean", "Post", new[] { (Do, ObjectMoves.Lean), ("degrees", "30"), ("seconds", "0"), ("once", "false") }),
            ("grow", "Post", new[] { (Do, ObjectMoves.Grow), ("percent", "200"), ("seconds", "0"), ("once", "false") }),
            ("tint", "Post", new[] { (Do, ObjectMoves.Tint), ("color", "#FF0000"), ("seconds", "0"), ("once", "false") }),
            ("over", "Post", new[] { (Do, ObjectMoves.Flip), ("seconds", "0"), ("once", "false") }),
            ("leave", "Post", new[] { (Do, ObjectMoves.Leave), ("direction", "left"), ("seconds", "0") }),
            ("enter", "Post", new[] { (Do, ObjectMoves.Enter), ("direction", "right"), ("seconds", "0.4") }),
            ("clear", "Post", new[] { (Do, ObjectMoves.Clear), ("seconds", "0") }),
            ("hop", "Post", new[] { (Do, ObjectMoves.Hop), ("times", "2"), ("strength", "$strong") }),
            ("tremble", "Post", new[] { (Do, ObjectMoves.Tremble), ("once", "false") }),
            ("calm", "Post", new[] { (Do, ObjectMoves.Clear), ("clear", ObjectMoves.Tremble), ("seconds", "0.2") }),
            ("turn", "Post", new[] { (Do, ObjectMoves.Turn), ("round", "2"), ("once", "false") }),
            ("stop", "Post", new[] { (Do, ObjectMoves.Clear), ("clear", ObjectMoves.Turn), ("back", "false") }),
            ("away", "Post", new[] { (Do, ObjectMoves.Move), ("x", "2"), ("relative", "true"), ("seconds", "0.2"), ("stays", "0.8") }),
            ("dim", "Holder", new[] { (Do, ObjectMoves.Fade), ("to", "0.5"), ("seconds", "0"), ("once", "false") }),
            ("bright", "Holder", new[] { (Do, ObjectMoves.Clear), ("seconds", "0") }),
            ("dana", "dana", new[] { (Do, ObjectMoves.Lean), ("degrees", "20"), ("seconds", "0"), ("once", "false") }),
            ("danaBack", "dana", new[] { (Do, ObjectMoves.Clear), ("seconds", "0") }),
            ("hud", OfTheHud, new[] { (Do, ObjectMoves.Lean), ("degrees", "20"), ("around", ObjectMoves.Middle), ("seconds", "0"), ("once", "false") }),
            ("hudBack", OfTheHud, new[] { (Do, ObjectMoves.Clear), ("seconds", "0") }),
        };

        private const string Do = ObjectMoves.MoveParam;

        /// <summary>The place things move in, the character and what is done to them.</summary>
        private static void AddStage(ModPack pack, string folder)
        {
            string sign = Png(folder, "Art/sign.png", 40, 40, System.Windows.Media.Color.FromRgb(0xCC, 0x22, 0x22));
            var stage = new PlaceDef
            {
                Key = Stage, InternalName = StageObject, DisplayName = "Check Stage",
                BaseSprite = Png(folder, "Art/stage.png", 2048, 1136, System.Windows.Media.Color.FromRgb(0x10, 0x60, 0x10)),
                SecondarySprite = Png(folder, "Art/stage2.png", 2048, 1136, System.Windows.Media.Color.FromRgb(0x10, 0x40, 0x10)),
                // On the left, clear of the others.
                GameObjects = { new GameObjectDef { Name = "Post", X = -4f, Y = 1f, SortingOrder = 6, Sprite = Png(folder, "Art/post.png", 100, 200, System.Windows.Media.Color.FromRgb(0xFF, 0x00, 0xFF)) } },
            };
            stage.GameObjects.AddRange(ThingsToMove(Png(folder, "Art/lamp.png", 64, 32, System.Windows.Media.Color.FromRgb(0xFF, 0xCC, 0x00)), sign));
            pack.Places.Add(stage);

            // What a pack from before 2.0.0 says, opened.
            var old = PackRepository.CreateEmpty("old");
            old.Dialogues.AddRange(MovingThings(Stage, sign));
            PackMigration.Apply(old);
            pack.Dialogues.AddRange(old.Dialogues);

            var dana = new CharacterDef { Key = "dana", Name = "SuiteDana", DisplayName = "Dana", Pronouns = Pronouns.Female, BustSource = BustSource.Pack };
            foreach (var (key, go, colour) in new[] { ("day", DanaDay, System.Windows.Media.Color.FromRgb(0x33, 0x66, 0xFF)), ("night", DanaNight, System.Windows.Media.Color.FromRgb(0x11, 0x22, 0x44)) })
            {
                var outfit = new OutfitDef { Key = key, GameObjectName = go, BlinkEnabled = false, BaseSprite = Png(folder, "Busts/dana_" + key + ".png", 256, 512, colour),
                                             Mouth = { Enabled = false }, Expression = { Enabled = false } };
                outfit.Particles.Clear();
                dana.Outfits.Add(outfit);
            }
            pack.Characters.Add(dana);
            var wear = new DialogueDef { Key = "wear", DisplayName = "wear", LeaveBustsAtEnd = true, StartConditions = { Is("never", "true") } };
            wear.Nodes.Add(new DialogueNodeDef { Id = 1, Actor = "dana", Outfit = DanaDay, Text = "By day.", Children = { 2 } });
            wear.Nodes.Add(new DialogueNodeDef { Id = 2, Actor = "dana", Outfit = DanaNight, Text = "By night." });
            wear.RootNodeIds.Add(1);
            pack.Dialogues.Add(wear);

            foreach (var (name, target, does) in AnimateSteps)
            {
                pack.Variables.Add(Var("animate_" + name, PackVariableType.Bool, "false"));
                var action = Act(NodeActionTypes.Animate, does);
                action.Params["target"] = target;
                action.Params["kind"] = target == "dana" ? ObjectMoves.CharacterKind : target == OfTheHud ? "Direct Path" : "GameObjects";
                if (target is "Post" or "Holder") action.Params["overlayLevel"] = "self:" + Stage;
                pack.IntegrationRules.Add(When("animate_" + name, action));
            }
        }

        public static ModPack Make(string folder)
        {
            var pack = PackRepository.CreateEmpty(Id);
            pack.PackId = Id;
            foreach (string go in new[] { "setGo", "loopGo", "ifGo", "sumGo", "met", "dayGo", "tripGo", "sinceGo", "playedGo", "gift", "never" }) pack.Variables.Add(Var(go, PackVariableType.Bool, "false"));
            foreach (string text in new[] { "setRan", "loopRan", "ifRan", "asked", "dayRan", "sinceRan", "playedRan" }) pack.Variables.Add(Var(text, PackVariableType.String, ""));
            pack.Variables.Add(Var("product", PackVariableType.Float, "3"));
            pack.Variables.Add(Var("kept", PackVariableType.Int, "50"));
            pack.Variables.Add(Var("rolled", PackVariableType.Int, "0"));
            pack.Variables.Add(Var("ten", PackVariableType.Int, "10"));

            pack.ActionSets.Add(Set("outer", Write("setRan", "1"), Wait("0.5"), RunSet("inner"), Write("setRan", "3")));
            pack.ActionSets.Add(Set("inner", Write("setRan", "2"), Wait("0.5")));
            pack.ActionSets.Add(Set("loop", Write("loopRan", "x"), RunSet("loop")));

            pack.IntegrationRules.Add(When("setGo", Write("setRan", "a"), RunSet("outer"), Write("setRan", "z")));
            pack.IntegrationRules.Add(When("loopGo", RunSet("loop"), Write("loopRan", "e")));
            pack.IntegrationRules.Add(When("ifGo", Act(NodeActionTypes.SetVariable, ("name", "met"), ("value", "true")),
                                           OnlyIf(Write("ifRan", "y"), Is("met", "true")), OnlyIf(Write("ifRan", "n"), Is("met", "false"))));
            pack.IntegrationRules.Add(When("sumGo", Change("product", VarChange.Multiply, "2.5"), Change("kept", VarChange.Limit, "0", "20"),
                                           Change("rolled", VarChange.RandomNumber, "4", "6"),
                                           OnlyIf(Write("asked", "b"), Where("ten", VarChange.Between, "10", "12")),
                                           OnlyIf(Write("asked", "-"), Where("ten", VarChange.Between, "11", "12")),
                                           OnlyIf(Write("asked", "o"), Where("ten", VarChange.OneOf, "5, 10")),
                                           OnlyIf(Write("asked", "-"), Where("ten", VarChange.OneOf, "5, 11"))));

            NodeActionDef Says(string variable, string letter, NodeConditionDef when) => OnlyIf(Write(variable, letter), when);
            pack.IntegrationRules.Add(When("dayGo",
                Says("dayRan", "w", Day(GameDay.Weekday, ("days", "Monday,Wednesday"))), Says("dayRan", "-", Day(GameDay.Weekday, ("days", "Monday,Weekend"))),
                Says("dayRan", "s", Day(GameDay.Season, ("seasons", "Autumn"))), Says("dayRan", "-", Day(GameDay.Season, ("seasons", "Spring,Summer,Winter"))),
                Says("dayRan", "d", Day(GameDay.SeasonDay, ("from", "15"), ("to", "17"))), Says("dayRan", "-", Day(GameDay.SeasonDay, ("from", "18"), ("to", "20"))),
                Says("dayRan", "h", Day(GameDay.Special, ("special", "halloween"))), Says("dayRan", "-", Day(GameDay.Special, ("special", "christmas"))),
                Says("dayRan", "g", Day(GameDay.SinceStart, ("count", "0"))), Says("dayRan", "-", Day(GameDay.SinceStart, ("count", "9999"))),
                Says("dayRan", "v", Day(GameDay.Every, ("every", "1"))), Says("dayRan", "-", Day(GameDay.Every, ("every", "1"), ("start", "9999")))));
            pack.IntegrationRules.Add(When("tripGo",
                Says("dayRan", "t", Day(GameDay.Weekday, ("days", "Weekend"))), Says("dayRan", "-", Day(GameDay.Weekday, ("days", "Monday,Wednesday")))));
            NodeConditionDef Since(string variable, string amount, string count)
                => Day(GameDay.SinceVariable, ("variable", variable), ("amount", amount), ("count", count));
            pack.IntegrationRules.Add(When("sinceGo",
                Says("sinceRan", "0", Since("gift", GameDay.Exactly, "0")), Says("sinceRan", "1", Since("gift", GameDay.Exactly, "1")),
                Says("sinceRan", "2", Since("gift", GameDay.AtLeast, "2")), Says("sinceRan", "-", Since("never", GameDay.AtMost, "9999"))));

            pack.Dialogues.Add(Script("chat", "Hello."));
            NodeConditionDef Played(string how, params (string Key, string Value)[] p)
                => Asks(NodeConditionTypes.ConversationPlayed, p.Append((DayLog.PlayedParam, how)).ToArray());
            var own = (DayLog.DialogueParam, "chat");
            var game = (DayLog.ConversationParam, GameConversation);
            var games = (DayLog.SourceParam, "vanilla");
            pack.IntegrationRules.Add(When("playedGo",
                Says("playedRan", "e", Played(DayLog.Ever, own)), Says("playedRan", "t", Played(DayLog.TodayOnly, own)),
                Says("playedRan", "2", Played(DayLog.Times, own, ("amount", GameDay.Exactly), ("count", "2"))),
                Says("playedRan", "d", Day(GameDay.SinceConversation, own, ("amount", GameDay.Exactly), ("count", "3"))),
                Says("playedRan", "G", Played(DayLog.Ever, games, game)), Says("playedRan", "T", Played(DayLog.TodayOnly, games, game))));

            pack.Wallpapers.Add(new WallpaperDef { Key = PcOne, DisplayName = "Check one", SpritePath = Png(folder, "Wallpapers/one.png", 192, 108, System.Windows.Media.Color.FromRgb(0x40, 0x90, 0x50)),
                                                   UnlockConditions = { Is("never", "true") } });
            foreach (string go in new[] { "pcMine", "pcGame", "pcWrong", "pcBack", "pcAsk", "packsGo" }) pack.Variables.Add(Var(go, PackVariableType.Bool, "false"));
            foreach (string text in new[] { "pcRan", "packsRan" }) pack.Variables.Add(Var(text, PackVariableType.String, ""));
            pack.IntegrationRules.Add(When("pcMine", Select(PcOne)));
            pack.IntegrationRules.Add(When("pcGame", Select(PcGames)));
            pack.IntegrationRules.Add(When("pcWrong", Select("nothere")));
            pack.IntegrationRules.Add(When("pcBack", Select(PcWallpaper.Players)));
            pack.IntegrationRules.Add(When("pcAsk", Says("pcRan", "m", Selected(PcOne)), Says("pcRan", "g", Selected(PcGames)),
                                           Says("pcRan", "p", Selected(PcWallpaper.Players)), Says("pcRan", "x", Selected("nothere"))));
            // Another of the suite's packs, however its id is written, and by its version, which is 1.0.0; then none such.
            pack.IntegrationRules.Add(When("packsGo", Says("packsRan", "a", Has(Story.Id)), Says("packsRan", "b", Has(Story.Id.ToUpperInvariant())),
                                           Says("packsRan", "c", Has(Story.Id, "1.0.0")), Says("packsRan", "d", Has(Story.Id, "0.9.12")),
                                           Says("packsRan", "e", Has(Story.Id, "1.0.1")), Says("packsRan", "f", Has("no.such.pack"))));

            pack.Variables.Add(Var("strong", PackVariableType.Int, "250"));
            foreach (var (name, does) in CameraSteps)
            {
                pack.Variables.Add(Var("camera_" + name, PackVariableType.Bool, "false"));
                pack.IntegrationRules.Add(When("camera_" + name, Act(NodeActionTypes.CameraControls, does)));
            }

            AddStage(pack, folder);

            foreach (var (name, does) in MusicSteps)
            {
                pack.Variables.Add(Var("music_" + name, PackVariableType.Bool, "false"));
                pack.IntegrationRules.Add(When("music_" + name, Act(NodeActionTypes.Music, does)));
            }
            return pack;
        }
    }
}
