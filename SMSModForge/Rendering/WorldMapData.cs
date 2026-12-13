using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using Newtonsoft.Json.Linq;

namespace SMSModForge.Rendering;

/// <summary>
/// The World Map as the game has it, for the Map tab's preview (2.0.0, Arco's visual round, M2: "the full map sprite
/// with its animation, every map button; clicking a button opens its sub-items with the game's little animation").
/// Read from <c>VanillaMap/map.json</c>, which <c>Tools/Map/map-from-game.py</c> writes from the game's own scene:
/// <list type="bullet">
/// <item>the picture (<c>Core/Map_Big</c>): twelve SpriteRenderer parts, their sprites, meshes and places, and the one
/// material they share - what the UI extraction (VanillaUi) cannot hold, since they are not UI;</item>
/// <item>the Game Creator instructions the map runs: each district button's click and hover, each ring's opening and
/// each ring's Return, decoded step by step (<see cref="Step"/>);</item>
/// <item>the level each of the game's ring buttons travels to.</item>
/// </list>
/// The buttons themselves - their places, pictures and words - are the UI extraction's, through the same tree the UI
/// tab edits, so a pack's restyle of them is in the preview as it is in the game.
/// </summary>
public sealed class WorldMapData
{
    /// <summary>Where the data was deployed to, beside the exe.</summary>
    public static string Folder => Path.Combine(AppContext.BaseDirectory, "VanillaMap");

    private static readonly object Gate = new();
    private static WorldMapData? _game;
    private static bool _tried;

    /// <summary>The game's map, or null when the data was never shipped or cannot be read (the preview says so).</summary>
    public static WorldMapData? Game
    {
        get
        {
            lock (Gate)
            {
                if (_tried) return _game;
                _tried = true;
                try
                {
                    string file = Path.Combine(Folder, "map.json");
                    if (File.Exists(file)) _game = Read(JObject.Parse(File.ReadAllText(file)), Folder);
                }
                catch (Exception)
                {
                    _game = null;
                }
                return _game;
            }
        }
    }

    /// <summary>One part of the picture: a sprite under <c>Map_Big</c>.</summary>
    public sealed record Part(
        string Name, string File, float PixelsPerUnit, float PivotX, float PivotY,
        float X, float Y, float ScaleX, float ScaleY, int Width, int Height,
        float[] Color, bool PointFilter, float[][] MeshPoints, int[][] Triangles)
    {
        /// <summary>The part's sprite on disk.</summary>
        public string Path => System.IO.Path.Combine(Folder, File);
    }

    /// <summary>The material every part is drawn with: AllIn1SpriteShader's variant with a two-colour gradient, an
    /// outline with a noisy width, an alpha outline and the hand-drawn wobble (see <see cref="WorldMapMaterial"/>).</summary>
    public sealed record Material(
        float[] Color, float Alpha,
        float GradientBlend, float GradientBoostY, float[] GradientTop, float[] GradientBottom,
        float[] OutlineColor, float OutlineAlpha, float OutlineGlow, float OutlineWidth,
        string DistortTexture, float DistortAmount, float DistortSpeedX, float DistortSpeedY,
        float DistortScaleX, float DistortScaleY, float DistortOffsetX, float DistortOffsetY,
        float[] AlphaOutlineColor, float AlphaOutlineGlow, float AlphaOutlinePower, float AlphaOutlineMinAlpha,
        float AlphaOutlineBlend, float HandDrawnAmount, float HandDrawnSpeed, float RandomSeed);

    /// <summary>
    /// One Game Creator instruction, as the map runs it. <see cref="Do"/> names it: <c>scale</c>, <c>move</c>,
    /// <c>turn</c> (a Transform's), <c>alpha</c> (a CanvasGroup's), <c>material</c> (a material's float),
    /// <c>wait</c>, <c>show</c>/<c>hide</c>, <c>remember</c> (a global name variable set to an object) - and the
    /// instruction's own class name for the ones the preview has nothing to do with (a debug line, a lock).
    /// A target is an object's name, <c>self</c>, <c>parent of ...</c> or <c>global ...</c>.
    /// </summary>
    public sealed record Step(
        string Do, string Target, double[] To, double Seconds, string Easing, bool Waits,
        string Property, string Into, string Value);

    /// <summary>The game's screen the map is laid out on, and where its <c>Core</c> rests (its anchored position):
    /// the Return instructions move it back there.</summary>
    public const double ScreenW = 1920, ScreenH = 1080, RestX = 0, RestY = -50;

    /// <summary>A point of <c>Map_Big</c>'s space on the screen, with the map at rest.</summary>
    public Point ToScreen(double x, double y)
        => new(ScreenW / 2 + RestX + PictureX + PictureScaleX * x, ScreenH / 2 - (RestY + PictureY + PictureScaleY * y));

    /// <summary>Where a part is drawn on the screen with the map at rest.</summary>
    public Rect OnScreen(Part part)
    {
        double w = part.Width / part.PixelsPerUnit * part.ScaleX * PictureScaleX;
        double h = part.Height / part.PixelsPerUnit * part.ScaleY * PictureScaleY;
        var c = ToScreen(part.X, part.Y);
        return new Rect(c.X - part.PivotX * w, c.Y - (1 - part.PivotY) * h, w, h);
    }

    public float PictureX { get; private init; }
    public float PictureY { get; private init; }
    public float PictureScaleX { get; private init; }
    public float PictureScaleY { get; private init; }
    public IReadOnlyList<Part> Parts { get; private init; } = Array.Empty<Part>();
    public Material Look { get; private init; } = null!;

    /// <summary>Object path under <c>Core</c> -> what starts the list (<c>click</c>, <c>enable</c>,
    /// <c>hoverEnter</c>, <c>hoverExit</c>) -> its steps in order.</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyList<Step>>> Scripts { get; private init; }
        = new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyList<Step>>>();

    /// <summary>Ring (a <c>Radial_Buttons</c> child) -> button -> the level its click travels to.</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Rings { get; private init; }
        = new Dictionary<string, IReadOnlyDictionary<string, string>>();

    /// <summary>The steps an object runs when <paramref name="when"/> happens, or none.</summary>
    public IReadOnlyList<Step> ScriptOf(string path, string when)
        => Scripts.TryGetValue(path, out var lists) && lists.TryGetValue(when, out var steps) ? steps : Array.Empty<Step>();

    /// <summary>The level a game ring button travels to, or null.</summary>
    public string? LevelOf(string ring, string button)
        => Rings.TryGetValue(ring, out var buttons) && buttons.TryGetValue(button, out var level) ? level : null;

    /// <summary>The ring a district button opens: the <c>show</c> of its click that names a ring.</summary>
    public string? RingOpenedBy(string districtButton)
        => ScriptOf("District_Buttons/" + districtButton, "click")
            .Where(s => s.Do == "show" && Rings.ContainsKey(s.Target))
            .Select(s => s.Target).FirstOrDefault();

    // ── Reading ─────────────────────────────────────────────────────────────────────────────────────────────────

    internal static WorldMapData Read(JObject json, string folder)
    {
        var picture = (JObject)json["picture"]!;
        var m = (JObject)picture["material"]!;
        var gradient = (JObject)m["gradient"]!;
        var outline = (JObject)m["outline"]!;
        var distort = (JObject)outline["distort"]!;
        var ao = (JObject)m["alphaOutline"]!;
        var hand = (JObject)m["handDrawn"]!;

        var parts = new List<Part>();
        foreach (JObject p in (JArray)picture["parts"]!)
        {
            var mesh = (JObject)p["mesh"]!;
            parts.Add(new Part(
                (string)p["name"]!, (string)p["file"]!, (float)p["pixelsPerUnit"]!,
                F(p["pivot"], 0), F(p["pivot"], 1), F(p["position"], 0), F(p["position"], 1),
                F(p["scale"], 0), F(p["scale"], 1), (int)p["size"]![0]!, (int)p["size"]![1]!,
                Floats(p["color"]), (string?)p["filter"] == "point",
                ((JArray)mesh["points"]!).Select(Floats).ToArray(),
                ((JArray)mesh["triangles"]!).Select(t => t.Select(v => (int)v).ToArray()).ToArray()));
        }

        var scripts = new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyList<Step>>>(StringComparer.Ordinal);
        foreach (var (path, lists) in (JObject)json["scripts"]!)
        {
            var byWhen = new Dictionary<string, IReadOnlyList<Step>>(StringComparer.Ordinal);
            foreach (var (when, steps) in (JObject)lists!)
                byWhen[when] = ((JArray)steps!).Cast<JObject>().Select(StepOf).ToList();
            scripts[path] = byWhen;
        }

        var rings = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
        foreach (var (ring, buttons) in (JObject)json["rings"]!)
            rings[ring] = ((JObject)buttons!).Properties().ToDictionary(b => b.Name, b => (string)b.Value!, StringComparer.Ordinal);

        return new WorldMapData
        {
            PictureX = F(picture["position"], 0), PictureY = F(picture["position"], 1),
            PictureScaleX = F(picture["scale"], 0), PictureScaleY = F(picture["scale"], 1),
            Parts = parts,
            Look = new Material(
                Floats(m["color"]), (float)m["alpha"]!,
                (float)gradient["blend"]!, (float)gradient["boostY"]!, Floats(gradient["top"]), Floats(gradient["bottom"]),
                Floats(outline["color"]), (float)outline["alpha"]!, (float)outline["glow"]!, (float)outline["width"]!,
                Path.Combine(folder, (string)distort["texture"]!), (float)distort["amount"]!,
                F(distort["speed"], 0), F(distort["speed"], 1), F(distort["scale"], 0), F(distort["scale"], 1),
                F(distort["offset"], 0), F(distort["offset"], 1),
                Floats(ao["color"]), (float)ao["glow"]!, (float)ao["power"]!, (float)ao["minAlpha"]!, (float)ao["blend"]!,
                (float)hand["amount"]!, (float)hand["speed"]!, (float)m["randomSeed"]!),
            Scripts = scripts,
            Rings = rings,
        };
    }

    private static Step StepOf(JObject s)
    {
        double[] to = s["to"] switch
        {
            JArray a => a.Select(v => (double)v).ToArray(),
            JValue { Type: JTokenType.Float or JTokenType.Integer } v => new[] { (double)v },
            _ => Array.Empty<double>(),
        };
        if (s["do"]?.ToString() == "wait" && s["seconds"] != null) to = Array.Empty<double>();
        return new Step(
            (string?)s["do"] ?? "", (string?)s["target"] ?? "", to,
            (double?)s["seconds"] ?? 0, (string?)s["easing"] ?? "Linear", (bool?)s["waits"] ?? false,
            (string?)s["property"] ?? "", (string?)s["into"] ?? "", (string?)s["value"] ?? "");
    }

    private static float F(JToken? array, int i) => (float)array![i]!;
    private static float[] Floats(JToken? array) => array!.Select(v => (float)v).ToArray();
}
