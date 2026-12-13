using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using SMSModForge.Model;
using SMSModForge.View.Controls;
using FX = SMSModForge.Shared.Effects;

namespace SMSModForge.Rendering;

/// <summary>
/// An effect's settings on one of the game's particle systems, as the plugin puts them on the game's own copy of it
/// (SMSModForge.PackPlugin/EffectRuntime.cs: <c>CopyGames</c>, then <c>Adjust</c> with forge: false). So an object's
/// effect that IS one of the measured systems (<see cref="Shared.Effects.GameSystemOf"/>) draws, in the editor, as the
/// game draws it with those settings - the same birds as a place's Keep seagulls, then changed by what the author set.
/// <para/>
/// Each step names the plugin's line (EffectRuntime.cs, as of 1.10.x) it mirrors; the plugin is the reference and these
/// follow it - never the other way round. The description (<see cref="GameParticleSystem.Description"/>) is never
/// changed: <see cref="Apply"/> works on a copy and returns a NEW system (the vanilla ones are cached and shared).
/// </summary>
internal static class EffectSettingsOnSystem
{
    /// <summary>The game's system with <paramref name="e"/>'s settings on it. A new system every time; the one given is untouched.</summary>
    /// <param name="packRoot">Where the pack's own pictures are (the effect's Texture is pack-relative); null for none.</param>
    internal static GameParticleSystem Apply(GameParticleSystem s, EffectDef e, string? packRoot = null)
    {
        var d = (JObject)s.Description.DeepClone();
        // (Never set a token into the container it is already in: Newtonsoft clones it, and the edits go to the clone.)
        if (d["main"] is not JObject main) d["main"] = main = new JObject();

        // EffectRuntime.Adjust, 431-432: F(def, field, 1f) - an unset setting is 1.
        double amount = e.Amount ?? 1f, size = e.Size ?? 1f, speed = e.Speed ?? 1f, lifetime = e.Lifetime ?? 1f;
        // 433: the gravity only when the effect sets it.
        double? gravity = e.Gravity;
        // 434: the colour the author gave (Colour(hex): null when none or unreadable).
        var tint = EffectPreview.ParseColour(e.Color);
        // 435, 649-655 (Picture): one of the pack's pictures, else one of the game's by name.
        var picture = EffectPreview.PictureFor(e, packRoot);
        // CopyGames 335: the scale the effect asks for (F(def, ScaleField, 1f)).
        double scale = e.Scale ?? 1f;

        // Adjust (amount != 1): times as many - rate over time and over distance Times(.., Amount) whatever their form (both
        // constants of a rate random between two, a curve's multiplier, a constant never below 0), each burst's count the same,
        // and the cap on live particles ceil(maxParticles * Amount), at least 1. (The plugin went through Unity's multiplier until
        // S30 measured Amount 2 on the seagulls' 2..1 making 2..2, a third more; read back as 4..2 since: S32, after 1.10.1.)
        if (!Same(amount, 1))
        {
            if (d["emission"] is JObject em)
            {
                Times(em["rateOverTime"], amount);
                Times(em["rateOverDistance"], amount);
                if (em["bursts"] is JArray bursts)
                    foreach (var b in bursts.OfType<JObject>())
                        Times(b["count"], amount);   // 455-459: b.count = Times(b.count, amount)
            }
            main["maxParticles"] = Math.Max(1, (int)Math.Ceiling(((double?)main["maxParticles"] ?? 1000) * amount));   // 461
        }

        // Adjust, ScaleStartSize: the start size Scaled by Size (startSizeX/Y/Z each when the size is 3D).
        if (!Same(size, 1)) ScaleSize(main, size);

        // Adjust 490: every system but a Hierarchy one takes the scale on its start size - a Shape one, whose scale sizes only its
        // shape, and a Local CHILD of the copy (the inside rain's drops under Rain_Core), which ignores the copy's scale - except
        // the copy's own Local system (CopyGames' scaledByItsOwn), whose own scale (below) sizes it already: the plugin counted
        // Scale twice there until the in-game check measured Scale 2 drawing the seagulls four times as big (S30, after 1.10.1).
        // The copy's own system is the one AT the template's game object; any other is one of its children.
        string scaling = (string?)main["scalingMode"] ?? "Local";
        bool isLocal = string.Equals(scaling, "Local", StringComparison.OrdinalIgnoreCase);
        string? gamePath = FX.Find(e.Template)?.GamePath, path = (string?)d["path"];
        bool copysOwn = gamePath == null || path == null || string.Equals(path, gamePath, StringComparison.Ordinal);
        bool scaledByItsOwn = copysOwn && isLocal;
        if (!Same(scale, 1) && !string.Equals(scaling, "Hierarchy", StringComparison.OrdinalIgnoreCase) && !scaledByItsOwn)
            ScaleSize(main, scale);

        // Adjust: the start speed Scaled by Speed, and velocity over lifetime's x, y and z with it when it is on.
        if (!Same(speed, 1))
        {
            Multiply(main["startSpeed"], speed);
            if (d["modules"]?["velocityOverLifetime"] is JObject vel && (bool?)vel["enabled"] == true)
            {
                Multiply(vel["x"], speed);
                Multiply(vel["y"], speed);
                Multiply(vel["z"], speed);
            }
        }

        // Adjust: the start lifetime Scaled by Lifetime.
        if (!Same(lifetime, 1)) Multiply(main["startLifetime"], lifetime);

        // 474: gravityModifierMultiplier = Gravity (set, not multiplied).
        if (gravity.HasValue) SetCurve(main["gravityModifier"], gravity.Value, main, "gravityModifier");

        // 475, 523-531 (Tinted): the start colour times the tint, per mode.
        if (tint.HasValue) main["startColor"] = Tinted(main["startColor"] as JObject, tint.Value);

        // 486-506: the author's own picture on the system's material (_MainTex / _BaseMap, 500-501), and - 504 - one picture, not
        // the game's sheet of them: the texture sheet animation off.
        if (picture != null && d["modules"]?["textureSheetAnimation"] is JObject sheet) sheet["enabled"] = false;

        // CopyGames: the copy's own scale is the source's times Scale (a Local system's: its own local scale times Scale, whatever
        // the object's - S30; a Hierarchy one's: its lossy scale times Scale over its parent's). Positions and sizes of a Hierarchy
        // or Local system grow with it; the player reads the system's own scale from transform.localScale, and a Shape system's
        // shape from its whole hierarchy's (lossy), which grows with the copy's for every system. A Local child ignores the copy's
        // scale: its own stays (its start size took the Scale above).
        if (!Same(scale, 1) && d["transform"] is JObject tr)
        {
            if (tr["lossy"] is JArray lossy)
                for (int i = 0; i < lossy.Count; i++) lossy[i] = (double)lossy[i] * scale;
            if (!(isLocal && !copysOwn))
            {
                if (tr["localScale"] is JArray ls)
                    for (int i = 0; i < ls.Count; i++) ls[i] = (double)ls[i] * scale;
                if (tr["levelLocal"]?["scale"] is JArray lls)
                    for (int i = 0; i < lls.Count; i++) lls[i] = (double)lls[i] * scale;
            }
        }

        // Adjust, StretchArea (after 1.10.1): where its particles start, times the effect's Area along the screen's width and
        // height - the shape's own axis that lies most along each once turned (FX.AreaAxes, from the measured turns as the plugin
        // chooses from Unity's) - its particles as they were.
        double areaW = e.AreaWidth ?? 1f, areaH = e.AreaHeight ?? 1f;
        if ((!Same(areaW, 1) || !Same(areaH, 1)) && d["shape"] is JObject shape && (bool?)shape["enabled"] != false)
        {
            var (alongX, alongY) = GameParticles.ShapeAxesOnScreen(s);
            FX.AreaAxes(alongX, alongY, out int wide, out int tall);
            if (shape["scale"] is not JArray sc) shape["scale"] = sc = new JArray(1.0, 1.0, 1.0);
            while (sc.Count < 3) sc.Add(1.0);
            sc[wide] = (double)sc[wide] * areaW;
            sc[tall] = (double)sc[tall] * areaH;
        }

        return GameParticleSystem.From(d, picture);
    }

    private static bool Same(double a, double b) => Math.Abs(a - b) < 1e-5;   // Mathf.Approximately, near enough

    /// <summary>A curve as the plugin's <c>Scaled</c> (EffectRuntime.Adjust: size, speed, lifetime, velocity) makes it, every value
    /// of it: a constant's value, both constants of a pair, a curve's multiplier - never held at 0. (The plugin went through Unity's
    /// *Multiplier until S33 measured it moving a pair's upper constant alone: Size 2 on the fight cloud's 2..3 made 2..6.)</summary>
    private static void Multiply(JToken? curve, double by)
    {
        if (curve is not JObject c) return;
        switch ((string?)c["mode"] ?? "Constant")
        {
            case "TwoConstants":
                Mul(c, "constantMin", by); Mul(c, "constantMax", by); break;
            case "Curve": case "TwoCurves":
                Mul(c, "multiplier", by); break;
            default:
                Mul(c, "constant", by); break;
        }
    }

    /// <summary>The plugin's <c>Times</c> (EffectRuntime 512-521): a constant (never below 0), a pair, or a curve's multiplier.</summary>
    private static JToken Times(JToken? curve, double by)
    {
        if (curve is not JObject c) return curve ?? new JObject();
        switch ((string?)c["mode"] ?? "Constant")
        {
            case "Constant": c["constant"] = Math.Max(0, ((double?)c["constant"] ?? 0) * by); break;
            case "TwoConstants": Mul(c, "constantMin", by); Mul(c, "constantMax", by); break;
            default: Mul(c, "multiplier", by); break;
        }
        return c;
    }

    private static void Mul(JObject c, string field, double by) => c[field] = ((double?)c[field] ?? 0) * by;

    private static void ScaleSize(JObject main, double by)
    {
        Multiply(main["startSize"], by);
        if ((bool?)main["startSize3D"] == true) { Multiply(main["startSizeX"], by); Multiply(main["startSizeY"], by); }
    }

    /// <summary>The plugin's <c>SetTo</c> (EffectRuntime.Adjust's Gravity): the modifier is the value for every particle - a
    /// constant, both constants of a pair, a curve's multiplier. (Through gravityModifierMultiplier a pair kept its lower
    /// constant: the rain's drops, 0.2..2, at Gravity 0.7 were 0.2..0.7 - S33.)</summary>
    private static void SetCurve(JToken? curve, double value, JObject owner, string name)
    {
        if (curve is not JObject c) { owner[name] = new JObject { ["mode"] = "Constant", ["constant"] = value }; return; }
        switch ((string?)c["mode"] ?? "Constant")
        {
            case "TwoConstants": c["constantMin"] = value; c["constantMax"] = value; break;
            case "Curve": case "TwoCurves": c["multiplier"] = value; break;
            default: c["constant"] = value; c["constantMin"] = value; c["constantMax"] = value; break;
        }
    }

    private static double[] Floats(JToken? t, double[] otherwise)
        => t is JArray a && a.Count >= 3 ? new[] { (double)a[0], (double)a[1], (double)a[2], a.Count > 3 ? (double)a[3] : 1 } : otherwise;

    /// <summary>EffectRuntime.Tinted: a colour (or two) times the tint; any gradient or random-colour mode becomes the tint alone.</summary>
    private static JObject Tinted(JObject? g, System.Windows.Media.Color tint)
    {
        double[] t = { tint.R / 255.0, tint.G / 255.0, tint.B / 255.0, tint.A / 255.0 };
        static JArray Times4(double[] c, double[] t) => new() { c[0] * t[0], c[1] * t[1], c[2] * t[2], c[3] * t[3] };
        string mode = (string?)g?["mode"] ?? "Color";
        var one = new[] { 1.0, 1.0, 1.0, 1.0 };
        switch (mode)
        {
            case "Color":
                return new JObject { ["mode"] = "Color", ["colorMin"] = Times4(Floats(g?["colorMin"], one), t), ["colorMax"] = Times4(Floats(g?["colorMax"], one), t) };
            case "TwoColors":
                return new JObject { ["mode"] = "TwoColors", ["colorMin"] = Times4(Floats(g?["colorMin"], one), t), ["colorMax"] = Times4(Floats(g?["colorMax"], one), t) };
            default:
                return new JObject { ["mode"] = "Color", ["colorMin"] = new JArray(t[0], t[1], t[2], t[3]), ["colorMax"] = new JArray(t[0], t[1], t[2], t[3]) };
        }
    }
}
