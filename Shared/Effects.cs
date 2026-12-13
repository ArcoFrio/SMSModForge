using System;
using System.Collections.Generic;

namespace SMSModForge.Shared
{
    /// <summary>
    /// The FX tab (1.10.0): a pack's effects - particles, the social-media points a Starmaker photo gets, a flash,
    /// words that float up - made from a template, set off by an action or by what happens in the game.
    /// <para/>
    /// The author: "an FX tab, where we can create new FX based on templates, such as the social media points that
    /// get displayed whenever a Starmaker photo is on screen, as well as defining when they should appear (and also
    /// adding actions that proc these effects) ... change a vanilla FX, add a new FX based on a vanilla FX template,
    /// or add a new FX with a new ModForge template ... the user should be able to set the textures and parameters
    /// for the particles and effects."
    /// <para/>
    /// Every game template below was set off in the test copy, copied out of where the game keeps it, and looked at
    /// over a room and over nothing (PLAN-1.10.0.md, E2): each draws on its own, away from its level. Left out: what
    /// did not (the splash on scene pictures emits nothing by itself) and what is too small to see at the game's
    /// scale (birds, leaves).
    /// <para/>
    /// Compiled into the plugin, which plays them, and the editor, which offers them. C# 7.3: the plugin's.
    /// </summary>
    public static class Effects
    {
        // ── The manifest ────────────────────────────────────────────────────────────────────────────
        public const string ListKey = "effects";
        public const string FoldersKey = "effectFolders";

        public const string KeyField = "key";
        public const string TemplateField = "template";
        public const string ChangesGameField = "changesGame";
        public const string XField = "x", YField = "y", EndXField = "endX", EndYField = "endY";
        public const string LayerField = "layer";
        public const string ScaleField = "scale";
        public const string TextureField = "texture";
        public const string GameTextureField = "gameTexture";
        public const string ColorField = "color";
        public const string AmountField = "amount";
        public const string SizeField = "size";
        public const string SpeedField = "speed";
        public const string LifetimeField = "lifetime";
        public const string GravityField = "gravity";
        public const string SecondsField = "seconds";
        public const string SpreadField = "spread";
        public const string FloatSecondsField = "floatSeconds";
        public const string TravelSecondsField = "travelSeconds";
        public const string TextField = "text";
        public const string GlowField = "glow";
        public const string PlayWhenField = "playWhen";
        public const string ConditionsField = "conditions";
        public const string UnderField = "under";
        /// <summary>The effects of a pack with the same word here play together: whatever plays one plays them all, and stopping
        /// one stops them all (2.0.0). Not for one that changes the game's.</summary>
        public const string TogetherField = "together";
        /// <summary>An object's effect (after 1.10.0): how far from the object it plays, in the object's own units -
        /// the effect's local position under it. Empty = at the object.</summary>
        public const string LocalXField = "localX", LocalYField = "localY";
        /// <summary>Where its particles start (after 1.10.1, the author: "I wanted to be able to change their effective area
        /// by dragging instead, like we already do with the wet effect"): times as wide and as tall on the screen as the
        /// effect's own. Empty = its own. Stretches each system's emitter shape (<see cref="AreaAxes"/>), never the
        /// particles.</summary>
        public const string AreaWidthField = "areaWidth", AreaHeightField = "areaHeight";

        // ── Actions ─────────────────────────────────────────────────────────────────────────────────
        public const string PlayAction = "PlayEffect";
        public const string StopAction = "StopEffect";
        public const string EffectParam = "effect";

        /// <summary>The object-active condition's "anything under it" (1.10.0): true asks whether something under
        /// the object is on rather than the object itself - one of the game's photos under the photos' manager,
        /// which is always on.</summary>
        public const string UnderParam = "under";

        // ── When an effect plays ────────────────────────────────────────────────────────────────────
        /// <summary>Only when an action plays it.</summary>
        public const string OnAction = "action";
        /// <summary>Every time its conditions become true.</summary>
        public const string WhenTrue = "becomesTrue";
        /// <summary>For as long as its conditions are true.</summary>
        public const string WhileTrue = "whileTrue";
        /// <summary>Every time something under an object turns on - each new Starmaker photo, though the one
        /// before it was on until that moment (which "becomes true" cannot see).</summary>
        public const string WhenUnderTurnsOn = "underTurnsOn";

        public static readonly string[] PlayWhens = { OnAction, WhenTrue, WhileTrue, WhenUnderTurnsOn };

        // ── Where it is drawn ───────────────────────────────────────────────────────────────────────
        /// <summary>In front of the room, behind the characters (sorting layer Default, the room's art is at
        /// -15..-1).</summary>
        public const string Behind = "behind";
        /// <summary>In front of the characters and the photos (sorting layer Foreground). The game's screens are
        /// drawn over the world, so neither covers the dialogue box.</summary>
        public const string Front = "front";

        public static readonly string[] Layers = { Behind, Front };

        public const string BehindSortingLayer = "Default";
        public const string FrontSortingLayer = "Foreground";
        public const int SortingOrder = 0;

        /// <summary>The screen effects' canvas: over the game's own screens' effects (6_Effects/Effect_Canvas is at
        /// 5), under a conversation's box (125).</summary>
        public const int ScreenCanvasOrder = 6;

        /// <summary>The game's camera: orthographic, 5.4 units from the middle to the top (measured, 1.8E).</summary>
        public const float CameraHalfHeight = 5.4f;

        // ── Kinds of template ───────────────────────────────────────────────────────────────────────
        public const string VanillaPrefix = "vanilla:";
        public const string ForgePrefix = "forge:";
        /// <summary>Any particle effect of the game's, changed where it is (2.0.0): "game:" and where the game keeps it, from the
        /// scene's root. There is no copying one of these - the templates above are what an effect can be made from.</summary>
        public const string GamePrefix = "game:";

        public enum Kind
        {
            /// <summary>Particle systems: one of the game's copied, or one ModForge builds.</summary>
            Particles,
            /// <summary>Pictures that burst out of a point, drift, then fly to another (the social points).</summary>
            Points,
            /// <summary>The screen flashes a colour.</summary>
            Flash,
            /// <summary>Words that float up and fade.</summary>
            Popup,
        }

        /// <summary>The settings a template's effects can change. The editor shows these rows, the runtime reads
        /// these fields; anything else a manifest holds for it is ignored.</summary>
        [Flags]
        public enum Settings
        {
            None = 0,
            Position = 1,
            Layer = 2,
            Scale = 4,
            Texture = 8,
            Color = 16,
            Amount = 32,
            Size = 64,
            Speed = 128,
            Lifetime = 256,
            Gravity = 512,
            Seconds = 1024,
            EndPosition = 2048,
            Spread = 4096,
            Times = 8192,
            Text = 16384,
            Glow = 32768,
            /// <summary>Where the particles start: <see cref="AreaWidthField"/>, <see cref="AreaHeightField"/>.</summary>
            Area = 65536,
        }

        private const Settings Particle = Settings.Position | Settings.Layer | Settings.Scale | Settings.Texture | Settings.Color
                                          | Settings.Amount | Settings.Size | Settings.Speed | Settings.Lifetime | Settings.Gravity
                                          | Settings.Seconds | Settings.Area;

        public sealed class Template
        {
            /// <summary>"vanilla:campfire", "forge:burst".</summary>
            public readonly string Id;
            public readonly Kind Kind;
            /// <summary>Where the game keeps it (vanilla), from the scene's root; null for ModForge's own.</summary>
            public readonly string GamePath;
            /// <summary>The editor's group for it (a text key under fx.category.).</summary>
            public readonly string Category;
            /// <summary>Keeps going until stopped (true) or runs its course (false).</summary>
            public readonly bool Loops;
            /// <summary>Drawn behind or in front of the characters unless the author says otherwise.</summary>
            public readonly string DefaultLayer;
            /// <summary>An author can change the game's own (in place) rather than add one like it.</summary>
            public readonly bool CanChangeGames;
            /// <summary>The picture its particles draw, as the game names it - what the editor's preview shows and
            /// what an author's own picture replaces.</summary>
            public readonly string Texture;
            public readonly Settings Settings;

            public Template(string id, Kind kind, string gamePath, string category, bool loops, string defaultLayer,
                            bool canChangeGames, string texture, Settings settings)
            {
                Id = id; Kind = kind; GamePath = gamePath; Category = category; Loops = loops;
                DefaultLayer = defaultLayer; CanChangeGames = canChangeGames; Texture = texture; Settings = settings;
            }

            public bool IsVanilla => Id.StartsWith(VanillaPrefix, StringComparison.Ordinal) || IsGames;

            /// <summary>One of the game's effects by its place in the scene (<see cref="GamePrefix"/>), which a pack only
            /// changes: it is in no list of templates, and has no words of its own.</summary>
            public bool IsGames => Id.StartsWith(GamePrefix, StringComparison.Ordinal);

            /// <summary>The id without its prefix: the text keys' name for it (fx.template.campfire).</summary>
            public string Name => Id.Substring(Id.IndexOf(':') + 1);

            public bool Has(Settings s) => (Settings & s) == s;
        }

        // Categories (text keys fx.category.*), in the order the editor lists them.
        public const string Basic = "basic", Light = "light", Weather = "weather", Magic = "magic", Love = "love",
                            Celebration = "celebration", Social = "social", Screen = "screen";

        public static readonly string[] Categories = { Basic, Social, Love, Light, Weather, Magic, Celebration, Screen };

        private static Template V(string name, string path, string category, bool loops, string layer, string texture,
                                  bool canChange = true)
            => new Template(VanillaPrefix + name, Kind.Particles, path, category, loops, layer, canChange, texture, Particle);

        private static Template F(string name, Kind kind, string category, bool loops, string layer, string texture, Settings settings)
            => new Template(ForgePrefix + name, kind, null, category, loops, layer, false, texture, settings);

        public const string FollowerPoints = VanillaPrefix + "followerPoints";
        public const string SubscriberPoints = VanillaPrefix + "subscriberPoints";
        /// <summary>The game's pink flash (what its "kiss" signal shows) and its camera flash (what "flash" shows).</summary>
        public const string PinkFlash = VanillaPrefix + "pinkFlash";
        public const string CameraFlash = VanillaPrefix + "cameraFlash";

        /// <summary>
        /// The game's own screen flashes (after 1.10.1; measured 2026-12-08 in the game's scripts): what its scenes show
        /// as they appear. The "kiss" signal's receiver (6_Effects/KissFlash) takes the canvas group of
        /// <see cref="PinkPath"/> to <see cref="PinkPeak"/>, the "flash" signal's (6_Effects/Camera_Flash) that of
        /// <see cref="WhitePath"/> to <see cref="WhitePeak"/>: up over <see cref="RiseSeconds"/>, then down to nothing
        /// over <see cref="FallSeconds"/>, both eased QuadInOut in unscaled time, each waited for. The game plugin
        /// plays them on those very objects; the editor draws them with these numbers.
        /// </summary>
        public static class GameFlashes
        {
            public const string PinkPath = "6_Effects/Effect_Canvas/Pink";
            public const string WhitePath = "6_Effects/Effect_Canvas/White";
            public const float PinkPeak = 0.3f, WhitePeak = 1f;
            public const float RiseSeconds = 0.1f, FallSeconds = 2f;
            /// <summary>Pink's own colour, as its Image stores it: r, g, b.</summary>
            public static readonly float[] PinkColour = { 0.9590949f, 0.4764151f, 1f };
            public static readonly float[] WhiteColour = { 1f, 1f, 1f };

            public static bool Is(string template) => template == PinkFlash || template == CameraFlash;

            public static float PeakOf(string template) => template == PinkFlash ? PinkPeak : WhitePeak;

            public static float[] ColourOf(string template) => template == PinkFlash ? PinkColour : WhiteColour;

            public static string PathOf(string template) => template == PinkFlash ? PinkPath : WhitePath;

            /// <summary>Game Creator's QuadInOut.</summary>
            public static float QuadInOut(float t)
            {
                if (t <= 0f) return 0f;
                if (t >= 1f) return 1f;
                return t < 0.5f ? 2f * t * t : 1f - (-2f * t + 2f) * (-2f * t + 2f) / 2f;
            }

            /// <summary>How far up the flash is <paramref name="seconds"/> after it starts (from nothing), as a share of
            /// full: up to <paramref name="peak"/>, then back down to nothing.</summary>
            public static float AlphaAt(float seconds, float peak)
            {
                if (seconds <= 0f) return 0f;
                if (seconds < RiseSeconds) return peak * QuadInOut(seconds / RiseSeconds);
                float down = seconds - RiseSeconds;
                if (down >= FallSeconds) return 0f;
                return peak * (1f - QuadInOut(down / FallSeconds));
            }

            /// <summary>How long the whole flash lasts.</summary>
            public const float Seconds = RiseSeconds + FallSeconds;
        }

        private const Settings PointSettings = Settings.Position | Settings.EndPosition | Settings.Scale | Settings.Texture
                                               | Settings.Color | Settings.Amount | Settings.Spread | Settings.Times;

        /// <summary>Every template, in the order the editor lists them within a category.</summary>
        public static readonly Template[] Catalog =
        {
            // ModForge's own: built from nothing, any picture.
            F("burst", Kind.Particles, Basic, false, Front, "cfxr magic star", Particle | Settings.Glow),
            F("rising", Kind.Particles, Basic, true, Front, "cfxr card heart", Particle | Settings.Glow),
            F("falling", Kind.Particles, Basic, true, Behind, "Default-ParticleSystem", Particle | Settings.Glow),
            F("drifting", Kind.Particles, Basic, true, Behind, "fx_glow1", Particle | Settings.Glow),
            F("points", Kind.Points, Social, false, Front, "cfxr card heart", PointSettings),
            F("flash", Kind.Flash, Screen, false, Front, null, Settings.Color | Settings.Seconds),
            F("popup", Kind.Popup, Screen, false, Front, null, Settings.Position | Settings.Color | Settings.Size | Settings.Seconds | Settings.Text),

            // The game's own screen flashes, as its scenes show them (GameFlashes). Played, there is nothing to set: they are the
            // game's. Changed where they are (2.0.0), their colour is the author's, its alpha how strong.
            new Template(PinkFlash, Kind.Flash, GameFlashes.PinkPath, Screen, false, Front, true, null, Settings.Color),
            new Template(CameraFlash, Kind.Flash, GameFlashes.WhitePath, Screen, false, Front, true, null, Settings.Color),

            // The social points a Starmaker photo gets (Attractor_Canvas; PhotoBonus sets them off).
            new Template(FollowerPoints, Kind.Points, "Attractor_Canvas/Attractor_Follower", Social, false, Front, true, "Attractor_NewFollower", PointSettings),
            new Template(SubscriberPoints, Kind.Points, "Attractor_Canvas/Attractor_Subscriber", Social, false, Front, true, "Attractor_NewSubscriber", PointSettings),

            V("heartShower", "6_Effects/NewHeartLevelReached/Yeha (1)/Particle System (1)", Love, false, Front, "Heart"),
            V("giftHearts", "Gift_Effect", Love, false, Front, "cfxr card heart"),
            V("loveHeart", "6_Effects/CFXR2 Expression Loving (Timed)", Love, false, Front, "cfxr card heart"),
            V("sparkleRing", "6_Effects/CFXR2 Expression Sparkles (Timed, Alt)", Love, false, Front, "cfxr magic star"),
            V("bigHeart", "Racing_Minigame/Racing_PC/Racing_Hearts", Love, false, Front, "Heart"),

            V("campfire", "5_Levels/51_HikeCamp/CFXR Fire Plain", Light, true, Behind, "cfxr flamme plain"),
            V("stoveFlame", "5_Levels/73_VIlla_Sauna/CFXR Flame", Light, true, Behind, "cfxr flamme blur"),
            V("candle", "5_Levels/5_MyRoom/Candle/CFXR Flame Candle", Light, true, Behind, "cfxr flamme candle"),
            V("lightOrbs", "5_Levels/33_Club/Particle System", Light, true, Behind, "fx_glow1"),
            V("halo", "Barista_Game/TheEnd/Angeleffect", Light, true, Front, "fx_glow1"),

            V("rain", "Weather_System_Inside/Prefab_Rainy_Day/Rain_Core", Weather, true, Behind, "cfxr stretch rain blur", canChange: false),
            V("snow", "Weather_System_Driving/Prefab_Snowy_Day/Snow_Core", Weather, true, Behind, "Default-ParticleSystem", canChange: false),
            V("fog", "5_Levels/53_Hotelroom/Particle System", Weather, true, Behind, "fogcloud1"),
            V("chimneySmoke", "5_Levels/133_HarborDistrict/Particle System", Weather, true, Behind, "cfxr ww smoke bright"),
            V("speedLines", "5_Levels/22_InsideCar/CFXR4 Wind Trails", Weather, true, Front, "Default-ParticleSystem"),
            V("bubbles", "5_Levels/59_Gasstation/gasstation bubbles", Weather, true, Behind, "cfxr bubble 2"),
            V("ripples", "5_Levels/144_HarborSewers/CFXR Water Ripples (Loop)", Weather, true, Behind, "Default-ParticleSystem"),
            // Anna's towel's. Until 2.0.0 this named an object of the in-game suite's own pack, so in any other game it did nothing.
            V("drip", "2_Bust_Manager/Anna_Towel/MBase1/Particle System", Weather, true, Front, "Default-ParticleSystem"),
            // Small at the game's scale - what the beach and the outdoor levels show far off, in a place's sky.
            V("seagulls", "5_Levels/14_Beach/Particle System (2)", Weather, true, Behind, "BirdFlapAnim"),
            V("leaves", "5_Levels/99_TropicalBeach/Particle System (1)", Weather, true, Behind, "equip_icon_leaf"),

            V("portal", "5_Levels/5_MyRoom/SuccubusPortalVFX", Magic, true, Behind, "cfxr ring spikes revert"),
            V("goldenAura", "2_Bust_Manager/XXX_Celeste_Bust/D1Base/Celeste_Aura", Magic, true, Front, "fx_circle_line2"),
            V("magicBurst", "4_Bust_Effects/Particle_NyxaraLeaves", Magic, false, Front, "cfxr magic star"),
            V("darkBats", "4_Bust_Effects/Particle_LadyNoire_Leaves", Magic, false, Front, "NoireBats"),
            V("magicPoof", "5_Levels/19_Bar/SecretEgg_4/CFXR Magic Poof", Magic, false, Front, "cfxr star"),
            V("electricBurst", "5_Levels/136_HarborScifiPrison/CFXR Electric Explosion + Text", Magic, false, Front, "cfxr electric spark"),
            V("souls", "5_Levels/80_Shrine/CFXR2 Wandering Souls", Magic, true, Behind, "Default-ParticleSystem"),
            V("sparks", "5_Levels/135_HarborScifiLab/CFXR2 Sparks Rain", Magic, true, Behind, "cfxr stretch trait"),
            V("gasLeak", "5_Levels/135_HarborScifiLab/CFXR Gas Leak", Magic, true, Behind, "cfxr smoke cloud x4"),

            V("fireworks", "5_Levels/3_LivingRoom/NewYearsFireworkLivingRoom/CFXR4 Firework with Glows HDR Shoot Multiple Loop (Random Color)", Celebration, true, Behind, "Default-ParticleSystem"),
            V("paperBurst", "6_Effects/RipPayout_Particle", Celebration, false, Front, "cfxr debris unlit 3x3"),
            V("fightCloud", "5_Levels/81_Abandonedshack/CFXR2 Cartoon Fight Ground (Loop)", Celebration, true, Front, "cfxr smoke cloud x4"),
        };

        /// <summary>
        /// The id of the measured game particle system a template is, in the editor's VanillaAmbience/systems.json, or null
        /// when none of the measured ones is that template's game object. The editor draws an effect with one of these with
        /// the measured copy (the same player the place's own ambience uses), the effect's settings applied as the plugin
        /// applies them to the game's system. Editor only: the plugin copies the game's own object whatever this says.
        /// </summary>
        public static string GameSystemOf(string template)
        {
            var all = GameSystemsOf(template);
            return all != null ? all[0] : null;
        }

        /// <summary>
        /// Every measured system a template's copy holds, the first the one its box is drawn for (where its particles start),
        /// or null when the template is none of the measured ones. A template whose game object is one system is that system
        /// (the seagulls, the car's wind trails); one whose object holds several is all of them, each where it stands in the
        /// copy: vanilla:rain is the inside weather's Rain_Core (its falling rain and its drops), vanilla:snow the driving
        /// scene's Snow_Core (its snow and its wind). Measured 2026-12-01: the driving snow and the car's wind trails differ
        /// from the weather's own systems, so they are their own ids.
        /// </summary>
        public static string[] GameSystemsOf(string template)
        {
            switch (template)
            {
                case VanillaPrefix + "seagulls": return new[] { "seagulls" };
                case VanillaPrefix + "rain": return new[] { "rainInside", "rainInsideDrops" };
                case VanillaPrefix + "snow": return new[] { "snowDriving", "windDriving" };
                case VanillaPrefix + "speedLines": return new[] { "windCar" };
                default: return null;
            }
        }

        /// <summary>
        /// Which of a system's emitter-shape axes (0 x, 1 y, 2 z of its shape's scale) an effect's Area stretches: the one that
        /// lies most along the screen's width, and of the other two the one most along its height. The shape is turned by its
        /// own rotation and the system's, so its own x is not always the screen's: the game's rain is a rectangle laid flat
        /// (90 degrees about x), its height going into the screen, and the wind's box is turned 91 degrees about the vertical,
        /// its depth going across. <paramref name="alongX"/>[i] and <paramref name="alongY"/>[i] are how far the shape's axis i
        /// points along the screen's x and y, once turned.
        /// <para/>
        /// The plugin turns the axes with the system's world rotation and the shape's (Unity's own), the editor with the
        /// measured ones: both choose here, so both stretch the same axis.
        /// </summary>
        public static void AreaAxes(double[] alongX, double[] alongY, out int width, out int height)
        {
            width = 0;
            for (int i = 1; i < 3; i++)
                if (Math.Abs(alongX[i]) > Math.Abs(alongX[width]) + 1e-9) width = i;
            height = width == 0 ? 1 : 0;
            for (int i = 0; i < 3; i++)
                if (i != width && Math.Abs(alongY[i]) > Math.Abs(alongY[height]) + 1e-9) height = i;
        }

        public static Template Find(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            foreach (var t in Catalog)
                if (t.Id == id) return t;
            if (id.Length > GamePrefix.Length && id.StartsWith(GamePrefix, StringComparison.Ordinal))
                lock (Games)
                {
                    Template made;
                    if (!Games.TryGetValue(id, out made))
                        Games[id] = made = new Template(id, Kind.Particles, id.Substring(GamePrefix.Length), Screen, true, Front, true, null, Particle);
                    return made;
                }
            return null;
        }

        /// <summary>The templates made for the game's effects a pack changes by where they are, each once.</summary>
        private static readonly Dictionary<string, Template> Games = new Dictionary<string, Template>(StringComparer.Ordinal);

        /// <summary>The template an author changes the game's effect at <paramref name="path"/> with: one of the catalog's when it
        /// is there and can be changed in place, so what its checkbox and the list of the game's effects make is the same
        /// thing; else <see cref="GamePrefix"/> and the path.</summary>
        public static string ChangeIdOf(string path)
        {
            foreach (var t in Catalog)
                if (t.CanChangeGames && t.GamePath == path) return t.Id;
            return GamePrefix + path;
        }

        /// <summary>The game's pictures a ModForge template can draw instead of a pack's own (the "game picture"
        /// choice), by the name the game gives them.</summary>
        public static readonly string[] GameTextures =
        {
            "Default-ParticleSystem", "fx_glow1", "cfxr magic star", "cfxr star", "cfxr card heart", "Heart",
            "cfxr bubble 2", "cfxr smoke cloud x4", "cfxr ember blur", "cfxr stretch rain blur", "equip_icon_leaf",
            "JapaneseFlowerParticle", "MoneyBillParticlepng", "XPparticle", "Icon_Gems_Glow", "icon_skull",
        };

        // ── Defaults an effect starts with ──────────────────────────────────────────────────────────
        /// <summary>How far the points spread, as a share of the screen's height: the game's followers spread
        /// 10 of the camera's 10.8 units (its hearts 20).</summary>
        public const float DefaultPointsSpread = 0.93f;
        public const float DefaultFloatSeconds = 2f;         // the game's followers
        public const float DefaultTravelSeconds = 1f;
        public const int DefaultPointsCount = 5;             // a photo's followers
        public const float DefaultFlashSeconds = 0.4f;
        public const float DefaultPopupSeconds = 1.6f;

        /// <summary>Where the game's points come from and go to, as fractions of the screen: from the middle (a
        /// photo's), to below the bottom edge.</summary>
        public const float PointsStartX = 0.5f, PointsStartY = 0.5f, PointsEndX = 0.5f, PointsEndY = -0.16f;
    }
}
