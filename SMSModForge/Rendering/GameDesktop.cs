using System;
using System.Collections.Generic;
using System.Linq;
using SMSModForge.Model;

namespace SMSModForge.Rendering;

/// <summary>What of the game's PC desktop is drawn over a wallpaper.</summary>
[Flags]
public enum DesktopParts
{
    None = 0,
    /// <summary>The desktop's icons, left and right, with their words.</summary>
    Icons = 1,
    /// <summary>The browser bar along the top.</summary>
    Bar = 2,
    /// <summary>Three of the game's spam ads, which the game shows until the player buys the ad blocker.</summary>
    Ads = 4,
}

/// <summary>
/// The game's PC desktop with a wallpaper of the pack's on it (2.0.0, Arco's visual round 2: "I think it'd be nice to
/// be able to see exactly how the desktop will look after applying the wallpaper, so with the icons and whole overlay
/// there"): 9_MainCanvas/Desktop drawn by the renderer that draws the game's screens, the wallpaper in its place under
/// the rest - stretched over the whole screen whatever its shape, as the game does. The screen's moving lines, over it
/// all, are the preview's (<see cref="LineHeight"/>). Held to the game by the in-game check E2.
/// </summary>
public static class GameDesktop
{
    public const string Surface = "9_MainCanvas";
    private const string PictureKey = "forge:wallpaper";
    private const int AdsShown = 3;   // RandomChildEnabler.numberOfChildrenToEnable on DesAds_List

    // The lines over the game's desktop (the material CRTOverlayWebsite: AllIn1SpriteShader's hologram, black, over a square of
    // 3000): stripes of 0.003 of the square's height, each from 0.3 x 0.28 of black at its top to none at its foot, going down
    // at 0.1 x time / 20 of the square's height a second. Measured on two pictures of the game a second apart: 9 rows, and 15.
    public const double LineHeight = 9, LineSpeed = 15;
    /// <summary>The line's strongest black, as the game blends it (in linear light).</summary>
    public const double LineAlpha = 0.084;

    /// <summary>One of the desktop's icons: its object's name in the game, the word under it there, and whether the player
    /// has it from the start of the game (the rest come with the story).</summary>
    public sealed record Icon(string Name, string Words, bool FromTheStart);

    /// <summary>The desktop's icons, as the game lists them: the left columns, then the right one. Empty without the
    /// game's extracted interface.</summary>
    public static IReadOnlyList<Icon> Icons => _icons.Value;

    private static readonly Lazy<IReadOnlyList<Icon>> _icons = new(() =>
        VanillaUiLibrary.Surface(Surface)?.Root.Children.FirstOrDefault(c => c.Name == "Desktop") is not { } desktop
            ? Array.Empty<Icon>()
            : desktop.Children.Where(IsIcons).SelectMany(g => g.Children.OrderBy(c => c.SiblingIndex))
                     .Select(i => new Icon(i.Name, (i.Children.FirstOrDefault(c => c.Text != null)?.Text?.Value ?? i.Name).Replace("\n", " "), i.ActiveSelf)).ToList());

    private static bool IsIcons(VanillaUiSurface.Node n) => n.Name is "Buttons" or "Buttons (1)";

    /// <summary>What a wallpaper does to the desktop, read for drawing: the pack's record and the pictures it names, each
    /// null where it could not be read.</summary>
    public sealed record Look(DesktopLookDef Def, IReadOnlyDictionary<string, UiSprite> Pictures);

    /// <summary>
    /// The desktop with <paramref name="wallpaper"/> on it, at the game's 1920x1080 (premultiplied BGRA, rows from the top);
    /// null without the game's extracted interface. With no wallpaper, only what is over it. <paramref name="ads"/> picks
    /// which three ads are shown, <paramref name="look"/> what the wallpaper does to the rest.
    /// </summary>
    public static byte[]? Render(UiSprite? wallpaper, DesktopParts parts, int ads, out int width, out int height, UiRenderReport? report = null, Look? look = null)
    {
        width = height = 0;
        if (!VanillaUiLibrary.IsAvailable) return null;
        var source = VanillaUiLibrary.Surface(Surface);
        if (source == null || !source.IsDrawable) return null;
        var desktop = source.Root.Children.FirstOrDefault(c => c.Name == "Desktop");
        if (desktop == null) return null;
        width = (int)Math.Round(source.Width);
        height = (int)Math.Round(source.Height);
        return UiSceneRenderer.RenderBase(source, With(desktop, parts, ads, wallpaper != null, look), new WithPicture(VanillaUiLibrary.Assets, wallpaper, look), report);
    }

    /// <summary>The desktop with only what is asked for shown: copies of what changes, the loaded screen never touched.</summary>
    private static VanillaUiSurface.Node With(VanillaUiSurface.Node desktop, DesktopParts parts, int ads, bool wallpaper, Look? look)
    {
        var copy = GameHud.Shallow(desktop);
        foreach (var child in desktop.Children)
        {
            switch (child.Name)
            {
                case "Wallpaper":
                    if (!wallpaper) break;
                    var holder = GameHud.Shallow(child);
                    var first = child.Children.OrderBy(c => c.SiblingIndex).FirstOrDefault();
                    if (first != null)
                    {
                        var ours = GameHud.Deep(first);
                        ours.ActiveSelf = true;
                        ours.Image = new VanillaUiSurface.Image { Sprite = PictureKey, SpriteKey = PictureKey };
                        holder.Children.Add(ours);
                    }
                    copy.Children.Add(holder);
                    break;
                case "Internetbar":
                    if (parts.HasFlag(DesktopParts.Bar)) copy.Children.Add(look == null ? child : Bar(child, look.Def));
                    break;
                case "Buttons":
                case "Buttons (1)":
                    if (parts.HasFlag(DesktopParts.Icons)) copy.Children.Add(look == null ? child : IconsAs(child, look));
                    break;
                case "Desktop_SpamAds":
                    if (parts.HasFlag(DesktopParts.Ads)) copy.Children.Add(SomeAds(child, ads));
                    break;
            }
        }
        return copy;
    }

    // What the plugin does to the same objects (DesktopLook), on copies of them: the colour of a picture is over its own,
    // a flat box's and a word's is its own.

    private static VanillaUiSurface.Node Bar(VanillaUiSurface.Node bar, DesktopLookDef look)
    {
        if (look.Bar == null && look.Signs == null) return bar;
        var copy = GameHud.Deep(bar);
        foreach (var part in copy.Children)
        {
            if (part.Image is { IsPlain: true } flat) flat.Color = look.Bar ?? flat.Color;
            else if (part.Image is { IsSliced: false } sign) sign.Color = look.Signs ?? sign.Color;
        }
        return copy;
    }

    private static VanillaUiSurface.Node IconsAs(VanillaUiSurface.Node icons, Look look)
    {
        var copy = GameHud.Deep(icons);
        foreach (var icon in copy.Children)
            foreach (var part in icon.Children)
            {
                if (part.Text != null) part.Text.Color = look.Def.Words ?? part.Text.Color;
                if (part.Image == null) continue;
                if (!look.Pictures.ContainsKey(icon.Name))
                {
                    part.Image.Color = look.Def.Icons ?? part.Image.Color;
                    continue;
                }
                part.Image.Color = "#FFFFFF";       // the pack's own picture, in its own colours
                part.Image.Sprite = part.Image.SpriteKey = IconKey + icon.Name;
                part.Image.PreserveAspect = true;   // in its own shape, whatever it is
                icon.ActiveSelf = true;             // one the story has not brought yet is shown too: the author is dressing it
            }
        return copy;
    }

    private const string IconKey = "forge:icon:";

    private static VanillaUiSurface.Node SomeAds(VanillaUiSurface.Node spam, int pick)
    {
        var copy = GameHud.Shallow(spam);
        foreach (var list in spam.Children)
        {
            var some = GameHud.Shallow(list);
            var random = new Random(pick);
            var chosen = Enumerable.Range(0, list.Children.Count).OrderBy(_ => random.Next()).Take(AdsShown).ToHashSet();
            for (int i = 0; i < list.Children.Count; i++)
            {
                if (!chosen.Contains(i)) continue;
                var ad = GameHud.Shallow(list.Children[i], keepChildren: true);
                ad.ActiveSelf = true;
                some.Children.Add(ad);
            }
            copy.Children.Add(some);
        }
        return copy;
    }

    /// <summary>The game's pictures, and the wallpaper's beside them.</summary>
    private sealed class WithPicture : IUiAssets
    {
        private readonly IUiAssets _games;
        private readonly UiSprite? _picture;
        private readonly Look? _look;
        public WithPicture(IUiAssets games, UiSprite? picture, Look? look) { _games = games; _picture = picture; _look = look; }
        public UiSprite? Sprite(string key)
            => key == PictureKey ? _picture
             : _look != null && key.StartsWith(IconKey, StringComparison.Ordinal) ? _look.Pictures.GetValueOrDefault(key[IconKey.Length..])
             : _games.Sprite(key);
        public UiSprite? SpriteByName(string name) => _games.SpriteByName(name);
        public UiFontSet? Font(string name) => _games.Font(name);
    }
}
