using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SMSModForge.Localization;
using SMSModForge.Model;
using SMSModForge.ViewModel;
using FX = SMSModForge.Shared.Effects;
using Ellipse = System.Windows.Shapes.Ellipse;
using Line = System.Windows.Shapes.Line;
using Rectangle = System.Windows.Shapes.Rectangle;

namespace SMSModForge.View.Controls;

/// <summary>
/// An object's light and effect as parts of it, as a character's shadow and blink are (after 1.10.0, the author:
/// "when we add an effect to a GO, can we have the effect appear like if it were an extra GO in an NPC (Shadow,
/// Blink, etc)? And similarly to the wet particles, I'd like to when we have it selected I have a scalable box around
/// it. And if we add a light, I'd also like to have it appear up there so we can select it and edit like we would a
/// normal light. Keep in mind that when either is created, we'd also need to have a button for the main GO").
/// <list type="bullet">
/// <item><b>Object</b>: the object's own move / turn / size handles, and nothing of its light's over them.</item>
/// <item><b>Light</b>: the light's handles only, as a light of its own has them. The light is where the object is.</item>
/// <item><b>Effect</b>: a box round where the effect's particles start. Dragged inside, the effect moves away from the
/// object - an offset in the object's own units, the effect's local position under it in the game; its sides and corners
/// change that area (the effect's Area width and height, after 1.10.1; its Scale before), the side across staying put.</item>
/// </list>
/// Offered when there is something to tell apart: an effect, or a light on an object that draws a picture. A light
/// and nothing else is a light, and keeps the handles it always had - its own and the light's together.
/// </summary>
public sealed partial class PlacePreview
{
    internal enum ObjectPart { Object, Light, Effect }

    private WrapPanel _objPartRow = new();
    private Button _btnObject = new(), _btnObjLight = new(), _btnObjEffect = new();

    /// <summary>The part chosen with the chips: the part shown while the picked object has it (as
    /// <see cref="_partChosen"/> is for a character's).</summary>
    private ObjectPart _objPartChosen = ObjectPart.Object;

    /// <summary>The part of the picked object the handles are for: the one chosen, while the object has it.</summary>
    internal ObjectPart PickedObjectPart
        => _selPlacement == null && _selNode is { } n && HasParts(n) && Offers(n, _objPartChosen) ? _objPartChosen : ObjectPart.Object;

    /// <summary>Whether the picked object's parts are offered (tests).</summary>
    internal bool ObjectPartsShown => _objPartRow.Visibility == Visibility.Visible;

    /// <summary>Which of the parts' chips are shown (tests).</summary>
    internal ObjectPart[] ObjectPartsOffered
        => ObjectPartsShown
            ? new[] { (_btnObject, ObjectPart.Object), (_btnObjLight, ObjectPart.Light), (_btnObjEffect, ObjectPart.Effect) }
                  .Where(c => c.Item1.Visibility == Visibility.Visible).Select(c => c.Item2).ToArray()
            : Array.Empty<ObjectPart>();

    private static bool DrawsAPicture(GameObjectViewModel n)
        => !string.IsNullOrEmpty(n.Model.Sprite) || n.Model.Baseline?.SpriteRenderer != null;

    /// <summary>Whether <paramref name="n"/>'s light is a part of its own to pick: there is something else of the
    /// object's for its handles to be in the way of.</summary>
    private static bool LightIsApart(GameObjectViewModel n) => n.HasLight && (DrawsAPicture(n) || n.HasEffect);

    private static bool HasParts(GameObjectViewModel n) => LightIsApart(n) || n.HasEffect;

    private static bool Offers(GameObjectViewModel n, ObjectPart p) => p switch
    {
        ObjectPart.Light => LightIsApart(n),
        ObjectPart.Effect => n.HasEffect,
        _ => true,
    };

    private WrapPanel BuildObjectPartRow()
    {
        _btnObject = MakeChip(Chip("preview.gizmo.object"), () => SetObjectPart(ObjectPart.Object));
        _btnObjLight = MakeChip(Chip("preview.gizmo.light"), () => SetObjectPart(ObjectPart.Light));
        _btnObjEffect = MakeChip(Chip("preview.gizmo.effect"), () => SetObjectPart(ObjectPart.Effect));
        LocText.Bind(_btnObject, ToolTipProperty, "preview.gizmo.object.tip");
        LocText.Bind(_btnObjLight, ToolTipProperty, "preview.gizmo.light.tip");
        LocText.Bind(_btnObjEffect, ToolTipProperty, "preview.gizmo.effect.tip");
        _objPartRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 4), Visibility = Visibility.Collapsed };
        foreach (var b in new[] { _btnObject, _btnObjLight, _btnObjEffect }) _objPartRow.Children.Add(b);
        return _objPartRow;
    }

    /// <summary>Pick a part of the picked object, as its chip does.</summary>
    internal void SetObjectPart(ObjectPart part)
    {
        _objPartChosen = part;
        UpdateGizmoToolbar();
        RefreshGizmo();
    }

    /// <summary>The object's chips as the picked object offers them, the part shown lit.</summary>
    private void UpdateObjectParts()
    {
        var n = _selPlacement == null ? _selNode : null;
        bool shown = n != null && HasParts(n);
        _objPartRow.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        if (!shown) return;
        _btnObjLight.Visibility = LightIsApart(n!) ? Visibility.Visible : Visibility.Collapsed;
        _btnObjEffect.Visibility = n!.HasEffect ? Visibility.Visible : Visibility.Collapsed;
        var part = PickedObjectPart;
        Paint(_btnObject, part == ObjectPart.Object);
        Paint(_btnObjLight, part == ObjectPart.Light);
        Paint(_btnObjEffect, part == ObjectPart.Effect);
    }

    /// <summary>The handles of the picked object's light or effect, when one is the part picked: true when drawn,
    /// and the object's own are not.</summary>
    private bool DrawObjectPart()
    {
        switch (PickedObjectPart)
        {
            case ObjectPart.Light: DrawLightHandles(); return true;
            case ObjectPart.Effect: DrawEffectBox(); return true;
            default: return false;
        }
    }

    // ── The effect's box ────────────────────────────────────────────────
    // The author (after 1.10.1): "we talked about and implemented scaling effects by dragging their edges in the preview, but
    // that's not really what I meant. I wanted to be able to change their effective area by dragging instead, like we already do
    // with the wet effect." So the box is where the particles start, and its sides and corners change that area (the effect's
    // Area width and height) - never its Scale, which sizes the particles too - the side across staying where it is, as the wet
    // box's does. An effect whose particles start at one point has no area: only a box to move it by.

    /// <summary>How far across the box is drawn along a way its particles do not spread, canvas px: something to take hold of
    /// to move it (a burst's point, the rain's line).</summary>
    internal const double EffectBoxLeast = 60;

    /// <summary>Less than this across, canvas px, and the particles start at a point that way: no side to drag.</summary>
    private const double EffectNoArea = 0.5;

    private const double EffectGrip = 14;
    private static readonly Brush EffectBoxBrush = MakeEffectBoxBrush();

    private static Brush MakeEffectBoxBrush()
    {
        var b = new SolidColorBrush(Color.FromRgb(0xFF, 0xA6, 0x4D));
        b.Freeze();
        return b;
    }

    /// <summary>Where an object's effect plays on the canvas: at the object, moved by its offset in the object's own
    /// units - as its copy stands under the object in the game.</summary>
    private Point EffectCentre(SceneEntry e, EffectDef def) => ObjectToCanvas(e.World, def.LocalX ?? 0, def.LocalY ?? 0);

    /// <summary>The box round where an effect's particles start, on the canvas, as far as they spread each way. A way they do not
    /// spread (<see cref="Wide"/> or <see cref="Tall"/> false: a burst's point, the rain's line) is drawn
    /// <see cref="EffectBoxLeast"/> across and has no side to drag.</summary>
    internal readonly record struct EffectArea(Rect Box, bool Wide, bool Tall);

    private static EffectArea AreaAbout(Point middle, double width, double height)
    {
        bool wide = width >= EffectNoArea, tall = height >= EffectNoArea;
        double w = wide ? width : EffectBoxLeast, h = tall ? height : EffectBoxLeast;
        return new EffectArea(new Rect(middle.X - w / 2, middle.Y - h / 2, w, h), wide, tall);
    }

    /// <summary>A preset's area, as the preview starts its particles (EffectPreview's spawn area: the template's, in the screen's
    /// height, times the effect's Scale and Area), about where the effect plays.</summary>
    private static EffectArea PresetAreaOf(EffectDef def, Point at)
    {
        var look = EffectPreview.EffectLook.For(FX.Find(def.Template) ?? FX.Catalog[0]);
        double scale = def.Scale ?? 1;
        return AreaAbout(at, look.SpawnWidth * CanvasHeight * scale * (def.AreaWidth ?? 1),
                             look.SpawnHeight * CanvasHeight * scale * (def.AreaHeight ?? 1));
    }

    /// <summary>A GAME system's area: its own emitter shape as the player starts particles in it (GameParticles.SpawnExtent: turned as
    /// the game turns it, in the system's space with its scale - the effect's Scale and Area on it, EffectSettingsOnSystem), about the
    /// anchor moved by the shape's position.</summary>
    private EffectArea GameAreaOf(GameParticleLayer layer, Point anchor)
    {
        var s = layer.System;
        double ppu = ParticlePpu(s);   // in the units its particles are drawn in (a Local system's: the world's)
        var (hw, hh, cx, cy) = Rendering.GameParticles.SpawnExtent(s);
        return AreaAbout(new Point(anchor.X + ppu * cx, anchor.Y - ppu * cy), 2 * hw * ppu, 2 * hh * ppu);
    }

    /// <summary>The picked object's effect's area: of the system the box is for when the game's own draw it, else the preset's.</summary>
    private EffectArea EffectAreaOf(SceneEntry e, EffectDef def)
    {
        var c = EffectCentre(e, def);
        return e.Node != null && _effectGameLayers.TryGetValue(e.Node, out var layers)
            ? GameAreaOf(layers[0], layers[0].Anchor ?? c)
            : PresetAreaOf(def, c);
    }

    /// <summary>The effect's box as last drawn, on the canvas (tests); null when none is.</summary>
    internal Rect? EffectBoxDrawn { get; private set; }

    /// <summary>The effect's area as last drawn: its box and which ways it has sides to drag (tests).</summary>
    internal EffectArea? EffectAreaDrawn { get; private set; }

    /// <summary>Where the effect's grips were drawn, the corners first (tests take a grip there).</summary>
    internal Point[] EffectGripsDrawn { get; private set; } = Array.Empty<Point>();

    /// <summary>Which way out of the box each of <see cref="EffectGripsDrawn"/> pulls: -1, 0 or 1 across, and up the canvas
    /// (-1 its top).</summary>
    private (int X, int Y)[] _effectGripWays = Array.Empty<(int, int)>();

    /// <summary>Every grip a box can have, the corners first, then the sides' middles: top, right, bottom, left.</summary>
    private static readonly (int X, int Y)[] AllGripWays = { (-1, -1), (1, -1), (1, 1), (-1, 1), (0, -1), (1, 0), (0, 1), (-1, 0) };

    /// <summary>The picked object's effect: its box, a grip at each side it spreads to and the corners when it spreads both ways,
    /// and a line back to the object when it has been moved away from it.</summary>
    private void DrawEffectBox()
    {
        EffectBoxDrawn = null;
        EffectAreaDrawn = null;
        EffectGripsDrawn = Array.Empty<Point>();
        _effectGripWays = Array.Empty<(int, int)>();
        var e = SelectedEntry();
        if (e?.Node?.Model.Effect is not { } def) return;
        var c = EffectCentre(e, def);
        var area = EffectAreaOf(e, def);
        var box = area.Box;
        EffectBoxDrawn = box;
        EffectAreaDrawn = area;

        // Inside it: drag to move it - never less than EffectBoxLeast either way, a small area still something to take hold of.
        var hold = box;
        if (hold.Width < EffectBoxLeast) { hold.X -= (EffectBoxLeast - hold.Width) / 2; hold.Width = EffectBoxLeast; }
        if (hold.Height < EffectBoxLeast) { hold.Y -= (EffectBoxLeast - hold.Height) / 2; hold.Height = EffectBoxLeast; }
        var inside = new Rectangle { Width = hold.Width, Height = hold.Height, Fill = Brushes.Transparent };
        Canvas.SetLeft(inside, hold.X); Canvas.SetTop(inside, hold.Y);
        Attach(inside, GizmoHandle.EffectMove);
        inside.Cursor = Cursors.SizeAll;
        inside.ToolTip = Loc.T("preview.effect.box.tip");
        _gizmoLayer.Children.Add(inside);

        // Back to the object, when it is away from it: what it moves with.
        var at = ObjectToCanvas(e.World, 0, 0);
        if ((at - c).Length > 2)
        {
            _gizmoLayer.Children.Add(new Line { X1 = at.X, Y1 = at.Y, X2 = c.X, Y2 = c.Y, Stroke = EffectBoxBrush, StrokeThickness = 1.5,
                                                StrokeDashArray = new DoubleCollection { 3, 3 }, IsHitTestVisible = false });
            var pip = new Ellipse { Width = 10, Height = 10, Fill = Brushes.White, Stroke = Brushes.Black, StrokeThickness = 1, IsHitTestVisible = false };
            Canvas.SetLeft(pip, at.X - 5); Canvas.SetTop(pip, at.Y - 5);
            _gizmoLayer.Children.Add(pip);
        }

        foreach (var (stroke, thickness, opacity, dashed) in new[] { (Brushes.Black, 4.0, 0.5, false), (EffectBoxBrush, 2.0, 1.0, true) })
        {
            var outline = new Rectangle { Width = box.Width, Height = box.Height, Stroke = stroke, StrokeThickness = thickness, Opacity = opacity,
                                          IsHitTestVisible = false };
            if (dashed) outline.StrokeDashArray = new DoubleCollection { 5, 4 };
            Canvas.SetLeft(outline, box.X); Canvas.SetTop(outline, box.Y);
            _gizmoLayer.Children.Add(outline);
        }

        // Its middle, a small cross.
        foreach (var (dx, dy) in new[] { (1.0, 0.0), (0.0, 1.0) })
            _gizmoLayer.Children.Add(new Line { X1 = c.X - dx * 7, Y1 = c.Y - dy * 7, X2 = c.X + dx * 7, Y2 = c.Y + dy * 7, Stroke = EffectBoxBrush,
                                                StrokeThickness = 2, IsHitTestVisible = false });

        // The grips: a side's middle for each way the particles spread, the corners when they spread both ways.
        var grips = AllGripWays.Where(g => (g.X == 0 || area.Wide) && (g.Y == 0 || area.Tall)).ToArray();
        _effectGripWays = grips;
        EffectGripsDrawn = grips.Select(g => new Point(box.X + box.Width / 2 + g.X * box.Width / 2, box.Y + box.Height / 2 + g.Y * box.Height / 2)).ToArray();
        for (int i = 0; i < grips.Length; i++)
        {
            var (gx, gy) = grips[i];
            var where = EffectGripsDrawn[i];
            var cursor = gx == 0 ? Cursors.SizeNS : gy == 0 ? Cursors.SizeWE : gx == gy ? Cursors.SizeNWSE : Cursors.SizeNESW;
            var hit = new Rectangle { Width = EffectGrip + 10, Height = EffectGrip + 10, Fill = Brushes.Transparent };
            Canvas.SetLeft(hit, where.X - hit.Width / 2); Canvas.SetTop(hit, where.Y - hit.Height / 2);
            var grip = new Rectangle { Width = EffectGrip, Height = EffectGrip, Fill = EffectBoxBrush, Stroke = Brushes.Black, StrokeThickness = 1.5 };
            Canvas.SetLeft(grip, where.X - EffectGrip / 2); Canvas.SetTop(grip, where.Y - EffectGrip / 2);
            foreach (var s in new[] { grip, hit })
            {
                Attach(s, GizmoHandle.EffectSize);
                s.Cursor = cursor;
                s.ToolTip = Loc.T("preview.effect.grip.tip");
            }
            _gizmoLayer.Children.Add(grip);
            _gizmoLayer.Children.Add(hit);
        }
    }

    private static bool IsEffectHandle(GizmoHandle h) => h is GizmoHandle.EffectMove or GizmoHandle.EffectSize;

    private Point _effectFrom;           // where the effect played as it was taken
    private Rect _effectBoxFrom;         // its box as it was taken
    private (int X, int Y) _effectWay;   // the grip taken: which way out of the box it pulls
    private double _effectAreaW, _effectAreaH;

    /// <summary>The box taken: where the effect was, its box, its area, and - a grip - which one (the grip nearest where it was
    /// taken).</summary>
    private void StartEffectHandle()
    {
        var e = SelectedEntry();
        if (e?.Node?.Model.Effect is not { } def) return;
        _effectFrom = EffectCentre(e, def);
        _effectBoxFrom = EffectAreaOf(e, def).Box;
        _effectAreaW = def.AreaWidth ?? 1;
        _effectAreaH = def.AreaHeight ?? 1;
        _effectWay = (0, 0);
        if (_activeHandle != GizmoHandle.EffectSize || EffectGripsDrawn.Length == 0) return;
        int nearest = 0;
        for (int i = 1; i < EffectGripsDrawn.Length; i++)
            if ((EffectGripsDrawn[i] - _dragStartMouse).Length < (EffectGripsDrawn[nearest] - _dragStartMouse).Length) nearest = i;
        _effectWay = _effectGripWays[nearest];
    }

    /// <summary>
    /// The box dragged to <paramref name="p"/>. Inside: the effect goes where the pointer went, its offset read back in the object's
    /// own units. A grip: the side (or the two of a corner) goes as far out or in as the pointer did, the area across that way grown
    /// or shrunk with it - the effect's Area width or height, times as wide or tall as it was - and the side across stays where it
    /// is: the effect, the box's middle, goes half as far. Never less than <see cref="EffectViewModel.MinArea"/> of its own.
    /// </summary>
    private void DragEffectHandle(Point p)
    {
        var e = SelectedEntry();
        var effect = _selNode?.Effect;
        if (e == null || effect == null) return;
        Vector pulled = p - _dragStartMouse;
        if (_activeHandle == GizmoHandle.EffectMove)
        {
            var (x, y) = CanvasToObject(e.World, _effectFrom + pulled);
            effect.LocalX = x;
            effect.LocalY = y;
        }
        else
        {
            var (gx, gy) = _effectWay;
            double w0 = _effectBoxFrom.Width, h0 = _effectBoxFrom.Height;
            // The area first, as it is kept (rounded): the box's middle moves by what it truly grew.
            if (gx != 0 && w0 > 0) effect.AreaWidth = _effectAreaW * (w0 + pulled.X * gx) / w0;
            if (gy != 0 && h0 > 0) effect.AreaHeight = _effectAreaH * (h0 + pulled.Y * gy) / h0;
            double grewW = gx != 0 ? w0 * (effect.AreaWidth / _effectAreaW - 1) : 0;
            double grewH = gy != 0 ? h0 * (effect.AreaHeight / _effectAreaH - 1) : 0;
            var (x, y) = CanvasToObject(e.World, _effectFrom + new Vector(gx * grewW / 2, gy * grewH / 2));
            effect.LocalX = x;
            effect.LocalY = y;
        }
        DrawEffects();
        DrawGizmo();
    }
}
