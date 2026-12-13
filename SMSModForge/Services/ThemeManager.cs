using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Newtonsoft.Json;
using SMSModForge.ViewModel;
using SMSModForge.Localization;

namespace SMSModForge.Services;

/// <summary>
/// One editor colour theme: a few colours an author of themes chooses, from
/// which every colour the editor draws with is worked out
/// (<see cref="ThemeManager.Palette"/>).
/// <para/>
/// Made the way VS Code's themes are (the author, 2026-10-21: themes that were
/// colour variations rather than themes, buttons the colour of the background,
/// a selected row white on white): a base - the window, the bars, the panels,
/// the boxes you type in, the text - and ONE accent, which marks what is
/// selected, focused or open. Everything else is derived from those, and every
/// text colour is pushed until it reads against what it is drawn on, so a new
/// theme cannot be unreadable by accident. Any derived colour can still be
/// given by hand.
/// </summary>
public sealed class ThemeDef : ObservableObject
{
    /// <summary>What the theme is saved as. Never shown - <see cref="DisplayName"/> is.</summary>
    public string Name { get; init; } = "";

    /// <summary>The key of its name in the English file.</summary>
    public string NameKey => "theme." + Name.ToLowerInvariant();

    /// <summary>One the person made (1.8.0): its name is theirs, shown as
    /// they wrote it, and it is kept in their settings rather than here.</summary>
    public bool IsCustom { get; init; }

    public string DisplayName => IsCustom ? Name : Loc.T(NameKey);

    /// <summary>What choosing it is saved as. A theme of one's own can be
    /// called anything, Light included, so its name is kept apart.</summary>
    public string SavedAs => IsCustom ? ThemeManager.CustomPrefix + Name : Name;

    /// <summary>Light text on dark surfaces. Decides which way derived colours
    /// lean, and the Light / Dark heading it is listed under.</summary>
    public bool IsDark { get; init; }

    /// <summary>
    /// Drawn the EX way (1.8.0): the same window and controls in another
    /// shape - cut corners, glows, lines for boxes, a condensed typeface
    /// (View/Themes/Ex.xaml). Listed under EX rather than Normal.
    /// </summary>
    public bool IsEx { get; init; }

    /// <summary>Behind everything: the tab pages.</summary>
    public string Window { get; init; } = "#F3F3F3";
    /// <summary>The menu bar, the tab strip, the status bar.</summary>
    public string Chrome { get; init; } = "#E8E8E8";
    /// <summary>Panels: a record's groups, the lists' frames.</summary>
    public string Surface { get; init; } = "#FFFFFF";
    /// <summary>Boxes to type in, lists, trees.</summary>
    public string Control { get; init; } = "#FFFFFF";
    /// <summary>Words.</summary>
    public string Text { get; init; } = "#1F1F1F";
    /// <summary>
    /// The theme's accent: what is selected is circled in it, what is focused or on is drawn in it, the main button
    /// is filled with it, and on a dark EX theme it is the glow. Always the theme's own (a colour picked apart from
    /// the theme, 2.0.0's Marker menu, was taken out before release: Arco, "always make it the theme's own").
    /// </summary>
    public string Accent { get; init; } = "#005FB8";

    // ── What makes a theme a material rather than a colour (2026-12-09) ──────────────────────────────
    // The author: "the available themes are too set on the specific colors for them, so theme changes feel like
    // full color changes instead of a difference of theme". The editor became a light table (impeccable's
    // decision page, Arco's pick): every theme is a photographic material - a table, its panels, their light and
    // edges, the film's own print.

    /// <summary>Numbers - counts, values, sizes, frame rates - printed as film's edge print is.</summary>
    public string EdgePrint { get; init; } = "#9A5800";
    /// <summary>The film border a preview sits in - and the ground a bust is drawn on when no room is behind it, so
    /// every built-in theme keeps it dark, as the #222 it replaced (2.0.0): art judged over white or yellow looks
    /// other than it does in the game.</summary>
    public string Rebate { get; init; } = "#0B0A0F";
    /// <summary>Corners, in pixels: Classic's rounding, EX's cut.</summary>
    public double Corner { get; init; } = 3;
    /// <summary>How lit the panels are, 0-1: a light table's panels have a bright edge, a darkroom's marker glows.</summary>
    public double Light { get; init; }
    /// <summary>Grain over the table, 0-1: paper, a cyanotype's fibre, film.</summary>
    public double Grain { get; init; }
    /// <summary>How firmly panels and boxes are ruled, 0-1: faint lines on a light table, ink on a proof sheet.</summary>
    public double Rules { get; init; } = 0.4;

    // Worked out when not given.
    public string? ChromeText { get; init; }
    public string? Heading { get; init; }
    public string? Border { get; init; }
    public string? Button { get; init; }
    public string? Selection { get; init; }

    private bool _isCurrent;
    /// <summary>True for the active theme — drives the menu checkmark.</summary>
    public bool IsCurrent
    {
        get => _isCurrent;
        set { _isCurrent = value; OnPropertyChanged(); }
    }
}

/// <summary>
/// Holds the theme catalogue, applies a theme to the live application
/// resources, and persists the choice across launches.
/// </summary>
public static class ThemeManager
{
    // ── The colours a theme provides, as resource keys ─────────────────
    // App.xaml's styles and the window bind these with DynamicResource, so a
    // theme switch re-skins everything live.

    public const string KeyWindow = "Theme.Window";
    public const string KeyChrome = "Theme.Chrome";
    public const string KeyChromeText = "Theme.ChromeText";
    public const string KeySurface = "Theme.Surface";
    public const string KeySurfaceAlt = "Theme.SurfaceAlt";
    public const string KeyControl = "Theme.Control";
    public const string KeyControlBorder = "Theme.ControlBorder";
    public const string KeyBorder = "Theme.Border";
    public const string KeyHover = "Theme.Hover";
    public const string KeyText = "Theme.Text";
    public const string KeyTextMuted = "Theme.TextMuted";
    public const string KeyTextDisabled = "Theme.TextDisabled";
    /// <summary>A group's title. Kept under its old key, which still reads it.</summary>
    public const string KeyAccentText = "Theme.AccentText";
    public const string KeyHeading = "Theme.Heading";
    public const string KeyAccent = "Theme.Accent";
    public const string KeyAccentHover = "Theme.AccentHover";
    public const string KeyAccentSoft = "Theme.AccentSoft";
    /// <summary>Words and icons in the marker's colour - the start page's icons, a step's number, a changed row's
    /// dot - moved only as far as reading on every ground they sit on needs (2.0.0): drawn as it is, the logo's pink
    /// read at 3.3 to 1 on its own wash.</summary>
    public const string KeyAccentInk = "Theme.AccentInk";
    public const string KeyOnAccent = "Theme.OnAccent";
    /// <summary>The accent as words - a link, a count - darkened or lightened
    /// until it reads on a panel.</summary>
    public const string KeyLink = "Theme.Link";
    public const string KeyButton = "Theme.Button";
    public const string KeyButtonHover = "Theme.ButtonHover";
    public const string KeyButtonPressed = "Theme.ButtonPressed";
    public const string KeyButtonBorder = "Theme.ButtonBorder";
    public const string KeyButtonText = "Theme.ButtonText";
    public const string KeySelection = "Theme.Selection";
    public const string KeySelectionText = "Theme.SelectionText";
    public const string KeySelectionInactive = "Theme.SelectionInactive";
    public const string KeySelectionInactiveText = "Theme.SelectionInactiveText";
    public const string KeyTabActive = "Theme.TabActive";
    public const string KeyTabActiveText = "Theme.TabActiveText";
    public const string KeyTabInactive = "Theme.TabInactive";
    public const string KeyTabInactiveText = "Theme.TabInactiveText";
    public const string KeyTabHover = "Theme.TabHover";
    public const string KeyDanger = "Theme.Danger";
    public const string KeyWarning = "Theme.Warning";
    public const string KeySuccess = "Theme.Success";
    /// <summary>A note's box: the warning's or the danger's colour, faint.</summary>
    public const string KeyWarningSoft = "Theme.WarningSoft";
    public const string KeyDangerSoft = "Theme.DangerSoft";
    public const string KeySplitter = "Theme.Splitter";
    public const string KeyScrollTrack = "Theme.ScrollTrack";
    public const string KeyScrollThumb = "Theme.ScrollThumb";
    public const string KeyScrollThumbHover = "Theme.ScrollThumbHover";
    public const string KeyToolTip = "Theme.ToolTip";
    public const string KeyToolTipText = "Theme.ToolTipText";
    /// <summary>The status bar along the bottom: the bars' colour, or the
    /// accent for an EX theme, and its words.</summary>
    public const string KeyStatusBar = "Theme.StatusBar";
    public const string KeyStatusBarText = "Theme.StatusBarText";

    /// <summary>The china marker that circles what is selected (2026-12-09): the accent, held to 3:1 against the
    /// panels and boxes it is drawn on, as a line that shows what something is must be.</summary>
    public const string KeyMarker = "Theme.Marker";
    /// <summary>Numbers as edge print, and the same on a preview's film border.</summary>
    public const string KeyEdgePrint = "Theme.EdgePrint";
    public const string KeyRebate = "Theme.Rebate";
    public const string KeyRebateText = "Theme.RebateText";
    /// <summary>Words set on the rebate - a home banner's title and lines (2.0.0): white, pushed until it reads on a
    /// rebate of one's own, which can be any colour.</summary>
    public const string KeyRebateTitle = "Theme.RebateTitle";
    /// <summary>A panel's lit edge: brighter than the panel on a light table, the plain border where nothing is lit.</summary>
    public const string KeyPanelEdge = "Theme.PanelEdge";
    /// <summary>Classic's open tab's light (2.0.0): the glass under the lit sheet glowing round its edge - white on a
    /// light table, a dim glow of the words' colour on a dark one, nothing where the material is not lit. A bar in the
    /// marker along the tab's top before.</summary>
    public const string KeyTabLight = "Theme.TabLight";
    /// <summary>The theme's corners, as resources: Classic's rounding (CornerRadius), small and large, and EX's cut (double).</summary>
    public const string KeyCorner = "Theme.Corner";
    public const string KeyCornerSmall = "Theme.CornerSmall";
    /// <summary>The theme's corners down a card's left side only: a picture down the left of a rounded card (2.0.0).</summary>
    public const string KeyCornerLeft = "Theme.CornerLeft";
    public const string KeyCut = "Ex.Cut";
    /// <summary>How round the marker's outline turns (MarkerRing.Radius, 2.0.0): the rows' own corner.</summary>
    public const string KeyRingRadius = "Theme.RingRadius";
    /// <summary>The film border round a preview with the material's grain in it (a tiled brush): the one place grain
    /// shows. Across the whole window it was too busy (Arco, 2026-12-09).</summary>
    public const string KeyRebateFill = "Theme.RebateFill";
    /// <summary>The font numbers are printed in.</summary>
    public const string KeyEdgeFont = "Theme.EdgeFont";
    /// <summary>A tab badge's number, on the danger, warning or muted colour the badge is filled with. The window's
    /// colour before 2.0.0 - which on the light table's grey read 3.9:1 on the red.</summary>
    public const string KeyBadgeText = "Theme.BadgeText";
    /// <summary>The line over the status bar: the border in Classic, the marker in EX.</summary>
    public const string KeyStatusRule = "Theme.StatusRule";

    /// <summary>Background for a GameObject row the vanilla level owns, and for
    /// one the pack has actually altered. Derived from the theme's own Surface
    /// rather than authored per theme, and OPAQUE on purpose: these rows nest,
    /// and a translucent tint let a parent's colour show through every child
    /// that sat inside it — which is what made a fresh child look like an
    /// untouched vanilla object, and an NPC look like a changed one.</summary>
    public const string KeyVanillaSurface = "Theme.VanillaSurface";
    public const string KeyChangedSurface = "Theme.ChangedSurface";

    /// <summary>The chip that names a row as the game's own ("vanilla"): the same hue as the row's cast, as
    /// strong as still leaves the theme's text readable on it. It was a fixed half-clear blue until 1.10.0,
    /// which the words read on at 4.19 in Dark and 3.79 in Graphite - found when a pack's place got a row of
    /// the game's own (its light) and the contrast walk met one for the first time.</summary>
    public const string KeyVanillaChip = "Theme.VanillaChip";
    public const string KeyWashOpacity = "Theme.WashOpacity";

    /// <summary>
    /// The ink a formatting tag is shown in inside a dialogue line, and the
    /// faint chip it sits on.
    /// <para/>
    /// A tag is an instruction rather than words, so it is drawn differently
    /// from the sentence around it — but it was drawn as flat grey, which on a
    /// white box is washed out and on a dark one is barely there. A HUE tells it
    /// apart from the words without having to be dimmer than them, and the chip
    /// says where the tag starts and stops.
    /// </summary>
    public const string KeyMarkup = "Theme.Markup";
    public const string KeyMarkupBack = "Theme.MarkupBack";

    /// <summary>
    /// The hue markup is pulled toward. Fixed rather than taken from the theme's
    /// own accent, so markup means the same on every theme.
    /// <para/>
    /// It is mixed into the theme's TEXT colour, which is the one thing
    /// guaranteed to contrast with the box the tag is written in — so the same
    /// rule gives a deep blue on the light themes and a pale one on the dark,
    /// rather than a single colour that only works on half of them.
    /// </summary>
    private static readonly Color MarkupHue = Color.FromRgb(0x3B, 0x82, 0xC4);

    /// <summary>WCAG's ratio for words; every text colour is held to it.</summary>
    public const double ReadableContrast = 4.5;

    /// <summary>
    /// Every text colour with what the editor draws it on. The theme tests
    /// hold every built-in theme to these; Your themes says when one of the
    /// person's own falls short - which their colours can make unavoidable:
    /// no one text colour reads on both a mid-grey panel and a near-black box.
    /// </summary>
    public static readonly (string Text, string[] On)[] TextPairs =
    {
        (KeyText, new[] { KeySurface, KeyControl, KeySelection, KeySelectionInactive, KeySurfaceAlt,
                          KeyVanillaSurface, KeyChangedSurface, KeyVanillaChip }),
        (KeyChromeText, new[] { KeyChrome }),
        // On an object's row too, whoever's it is (1.10.0): the notes under a row of the game's own are muted,
        // and read at 4.2 to 4.4 on its cast in three of the dark themes.
        (KeyTextMuted, new[] { KeySurface, KeyControl, KeyWindow, KeySurfaceAlt, KeyChrome, KeyVanillaSurface, KeyChangedSurface }),
        (KeyHeading, new[] { KeySurface, KeyAccentSoft }),
        (KeyButtonText, new[] { KeyButton, KeyButtonHover, KeyButtonPressed }),
        (KeySelectionText, new[] { KeySelection }),
        (KeySelectionInactiveText, new[] { KeySelectionInactive }),
        (KeyTabActiveText, new[] { KeyTabActive }),
        (KeyTabInactiveText, new[] { KeyTabInactive }),
        (KeyOnAccent, new[] { KeyAccent }),
        (KeyLink, new[] { KeySurface, KeyControl }),
        (KeyDanger, new[] { KeySurface, KeyControl }),
        (KeyWarning, new[] { KeySurface, KeyControl }),
        (KeySuccess, new[] { KeySurface, KeyControl }),
        (KeyToolTipText, new[] { KeyToolTip }),
        (KeyEdgePrint, new[] { KeySurface, KeyControl, KeyWindow, KeyChrome, KeyAccentSoft }),
        (KeyRebateText, new[] { KeyRebate }),
        (KeyRebateTitle, new[] { KeyRebate }),
        (KeyBadgeText, new[] { KeyDanger, KeyWarning, KeyTextMuted }),
        (KeyAccentInk, new[] { KeySurface, KeyControl, KeyWindow, KeyChrome, KeySurfaceAlt, KeyAccentSoft, KeySelection,
                               KeyHover, KeyButton }),
    };

    /// <summary>What a text colour must reach. OnAccent is black or white,
    /// whichever reads better, and a few mid-tone accents cannot give 4.5
    /// either way; the only words on them are short labels, held at 3:1.</summary>
    public static double NeededFor(string textKey) => textKey == KeyOnAccent ? 3.0 : ReadableContrast;

    /// <summary>The pairs of a theme whose words fall short, as "text on
    /// what = ratio"; empty for a theme that reads everywhere.</summary>
    public static List<string> Unreadable(ThemeDef theme)
    {
        var p = Palette(theme);
        var shortfalls = new List<string>();
        foreach (var (text, on) in TextPairs)
            foreach (var bg in on)
            {
                double ratio = Contrast(p[text], p[bg]);
                if (ratio < NeededFor(text)) shortfalls.Add($"{text} on {bg} = {ratio:0.00}");
            }
        return shortfalls;
    }

    // ── The catalogue ───────────────────────────────────────────────────
    // Forty themes, ten to each look's light and dark (Arco, 2026-12-09: "at least 10 themes for each light mode, in
    // each UI type"). The thirty-two of 1.10.1 are here under their own ids and names, so whoever chose one finds it
    // again; each is redrawn as a material rather than a colour poured over everything (Arco: theme changes felt like
    // "full color changes instead of a difference of theme"): the colour is in the table (Window), the bars, the
    // film border, the edge print and the accent, the panels on the table are near neutral, and the corners, the
    // light, the grain and the lines differ from theme to theme. The accent is each theme's own: what is selected is
    // circled in it (the person's own marker colour, chosen apart from the theme, was taken out the same day).
    // Light table is the sketch Arco picked (.impeccable/mocks/decision/lighttable.png), Classic's half; Neon is
    // its EX half.
    public static IReadOnlyList<ThemeDef> All { get; } = new[]
    {
        // Classic, light
        new ThemeDef { Name = "Light",      Window = "#E2E4E9", Chrome = "#F4F5F7", Surface = "#FFFFFF", Control = "#FFFFFF", Text = "#1B1C21", Accent = "#005FB8",
                       EdgePrint = "#2E5C99", Rebate = "#111318", Corner = 6, Light = 0.33, Grain = 0, Rules = 0.37 },
        new ThemeDef { Name = "LightTable", Window = "#D6D7DE", Chrome = "#F2F2F5", Surface = "#FBFBFD", Control = "#FFFFFF", Text = "#1D1C24", Accent = "#F04E92",
                       EdgePrint = "#9A5800", Rebate = "#0B0A0F", Corner = 2, Light = 1, Grain = 0, Rules = 0.37 },
        new ThemeDef { Name = "Slate",      Window = "#CCD3DC", Chrome = "#E4E8EE", Surface = "#F8FAFC", Control = "#FFFFFF", Text = "#18212B", Accent = "#3B6EA8",
                       EdgePrint = "#1F4E85", Rebate = "#10161E", Corner = 4, Light = 0.66, Grain = 0.32, Rules = 0.69 },
        new ThemeDef { Name = "Forest",     Window = "#CED7C8", Chrome = "#E5EAE0", Surface = "#FAFBF8", Control = "#FFFFFF", Text = "#1C2619", Accent = "#2E7D32",
                       EdgePrint = "#6B5A1E", Rebate = "#0E140C", Corner = 6, Light = 0.66, Grain = 0.32, Rules = 0.37 },
        new ThemeDef { Name = "Plum",       Window = "#D8D0DE", Chrome = "#EDE7F1", Surface = "#FCFAFD", Control = "#FFFFFF", Text = "#251B2B", Accent = "#7B3FA0",
                       EdgePrint = "#8A3D6B", Rebate = "#120C16", Corner = 8, Light = 0.66, Grain = 0.32, Rules = 0.05 },
        new ThemeDef { Name = "Ocean",      Window = "#C9D9DC", Chrome = "#E2ECEE", Surface = "#F8FBFB", Control = "#FFFFFF", Text = "#12262A", Accent = "#00838F",
                       EdgePrint = "#0B6177", Rebate = "#061418", Corner = 10, Light = 0.66, Grain = 0, Rules = 0.37 },
        new ThemeDef { Name = "Sandstone",  Window = "#DDD3C0", Chrome = "#EEE7D9", Surface = "#FDFAF3", Control = "#FFFDF8", Text = "#33291C", Accent = "#B5651D",
                       EdgePrint = "#8A4B12", Rebate = "#17110A", Corner = 2, Light = 0.33, Grain = 0.64, Rules = 0.69 },
        new ThemeDef { Name = "Rose",       Window = "#DDCDD3", Chrome = "#F1E6E9", Surface = "#FDF9FA", Control = "#FFFFFF", Text = "#2E1A20", Accent = "#B4325A",
                       EdgePrint = "#8E3A2E", Rebate = "#160A0E", Corner = 12, Light = 1, Grain = 0, Rules = 0.05 },
        new ThemeDef { Name = "Paper",      Window = "#E3DED3", Chrome = "#D7D1C4", Surface = "#F1EDE4", Control = "#FAF8F3", Text = "#141414", Accent = "#C0392B",
                       EdgePrint = "#3A3A3A", Rebate = "#141414", Corner = 0, Light = 0, Grain = 0.64, Rules = 1 },
        new ThemeDef { Name = "Daylight",   Window = "#E4E9F1", Chrome = "#D8DEE8", Surface = "#FFFFFF", Control = "#FFFFFF", Text = "#1A2130", Accent = "#D46A00",
                       EdgePrint = "#2A5BC8", Rebate = "#15171C", Corner = 8, Light = 0.66, Grain = 0, Rules = 0.69 },
        // Classic, dark
        new ThemeDef { Name = "Dark",       IsDark = true, Window = "#141416", Chrome = "#0E0E10", Surface = "#222225", Control = "#2B2B2F", Text = "#E4E4E8", Accent = "#3794FF",
                       EdgePrint = "#E2B04A", Rebate = "#000000", Corner = 4, Light = 0.66, Grain = 0, Rules = 0.37 },
        new ThemeDef { Name = "Midnight",   IsDark = true, Window = "#0C1B2E", Chrome = "#081322", Surface = "#1A2028", Control = "#212833", Text = "#E2EAF4", Accent = "#4FC3F7",
                       EdgePrint = "#9FD0FF", Rebate = "#04101E", Corner = 2, Light = 0.33, Grain = 0.32, Rules = 0.69 },
        new ThemeDef { Name = "Carbon",     IsDark = true, Window = "#101010", Chrome = "#090909", Surface = "#1E1E1E", Control = "#272727", Text = "#ECECEC", Accent = "#D4A72C",
                       EdgePrint = "#FF9A3C", Rebate = "#000000", Corner = 0, Light = 0.33, Grain = 0, Rules = 0.69 },
        new ThemeDef { Name = "Graphite",   IsDark = true, Window = "#1A1D22", Chrome = "#15181C", Surface = "#262A31", Control = "#2E333B", Text = "#CDD3DD", Accent = "#61AFEF",
                       EdgePrint = "#E5C07B", Rebate = "#0B0D10", Corner = 6, Light = 0.33, Grain = 0, Rules = 0.37 },
        new ThemeDef { Name = "Nightshade", IsDark = true, Window = "#1C1B26", Chrome = "#15141D", Surface = "#28293A", Control = "#323446", Text = "#F8F8F2", Accent = "#BD93F9",
                       EdgePrint = "#FFB86C", Rebate = "#0D0C14", Corner = 8, Light = 0.66, Grain = 0, Rules = 0.05 },
        new ThemeDef { Name = "Fjord",      IsDark = true, Window = "#242933", Chrome = "#1E222A", Surface = "#2E3440", Control = "#3B4252", Text = "#ECEFF4", Accent = "#88C0D0",
                       EdgePrint = "#EBCB8B", Rebate = "#191C23", Corner = 6, Light = 0, Grain = 0.32, Rules = 0.37 },
        new ThemeDef { Name = "Ember",      IsDark = true, Window = "#1A1A17", Chrome = "#141411", Surface = "#272822", Control = "#31322B", Text = "#F8F8F2", Accent = "#FD971F",
                       EdgePrint = "#E6DB74", Rebate = "#0E0E0B", Corner = 2, Light = 0.66, Grain = 0.32, Rules = 0.37 },
        new ThemeDef { Name = "DeepSea",    IsDark = true, Window = "#00212B", Chrome = "#001A22", Surface = "#14262B", Control = "#1B3036", Text = "#E3E9E6", Accent = "#2AA198",
                       EdgePrint = "#D6A520", Rebate = "#00141A", Corner = 4, Light = 0.33, Grain = 0.32, Rules = 0.37 },
        new ThemeDef { Name = "Moss",       IsDark = true, Window = "#121A13", Chrome = "#0D130E", Surface = "#1D221E", Control = "#252B26", Text = "#DCE8D9", Accent = "#8BC34A",
                       EdgePrint = "#C9B458", Rebate = "#070B07", Corner = 10, Light = 0.33, Grain = 0.64, Rules = 0.37 },
        new ThemeDef { Name = "Wine",       IsDark = true, Window = "#1C1115", Chrome = "#150C10", Surface = "#241D20", Control = "#2D2428", Text = "#F0E1E6", Accent = "#E0607E",
                       EdgePrint = "#E8A87C", Rebate = "#0E0609", Corner = 12, Light = 0.66, Grain = 0.32, Rules = 0.05 },
        // EX, light
        new ThemeDef { Name = "Frost",   IsEx = true, Window = "#E3E6EF", Chrome = "#D6DAE6", Surface = "#F7F8FB", Control = "#FFFFFF", Text = "#12131C", Accent = "#5B2EFF",
                       EdgePrint = "#A35600", Rebate = "#0B0A0F", Corner = 8, Light = 0.33, Grain = 0, Rules = 0.37 },
        new ThemeDef { Name = "Volt",    IsEx = true, Window = "#E9EAE2", Chrome = "#DCDDD0", Surface = "#FBFBF6", Control = "#FFFFFF", Text = "#191B12", Accent = "#D4006E",
                       EdgePrint = "#5F6200", Rebate = "#141410", Corner = 4, Light = 0, Grain = 0, Rules = 0.69 },
        new ThemeDef { Name = "Cobalt",  IsEx = true, Window = "#E0E7F1", Chrome = "#D2DCEA", Surface = "#F7FAFD", Control = "#FFFFFF", Text = "#0F1A2A", Accent = "#0062FF",
                       EdgePrint = "#B84A00", Rebate = "#0A1020", Corner = 10, Light = 0.33, Grain = 0, Rules = 0.69 },
        new ThemeDef { Name = "Mint",    IsEx = true, Window = "#DFEAE4", Chrome = "#CFDFD6", Surface = "#F6FBF8", Control = "#FFFFFF", Text = "#10211A", Accent = "#00A86B",
                       EdgePrint = "#9A5800", Rebate = "#06120D", Corner = 6, Light = 0.33, Grain = 0.32, Rules = 0.37 },
        new ThemeDef { Name = "Solar",   IsEx = true, Window = "#EFE7D8", Chrome = "#E4D9C4", Surface = "#FCF9F2", Control = "#FFFFFF", Text = "#22190E", Accent = "#F26A00",
                       EdgePrint = "#9C3D00", Rebate = "#140C05", Corner = 12, Light = 0.66, Grain = 0, Rules = 0.37 },
        new ThemeDef { Name = "Sakura",  IsEx = true, Window = "#EEE6EA", Chrome = "#E3D7DD", Surface = "#FDFAFB", Control = "#FFFFFF", Text = "#1F151A", Accent = "#E0307F",
                       EdgePrint = "#A35600", Rebate = "#0B0A0F", Corner = 14, Light = 0.66, Grain = 0, Rules = 0.05 },
        new ThemeDef { Name = "Glacier", IsEx = true, Window = "#E2EEF2", Chrome = "#D3E4EA", Surface = "#F8FCFD", Control = "#FFFFFF", Text = "#0E1E24", Accent = "#0090BA",
                       EdgePrint = "#2D4F9E", Rebate = "#04131A", Corner = 6, Light = 1, Grain = 0, Rules = 0.37 },
        new ThemeDef { Name = "Coral",   IsEx = true, Window = "#F1E4E0", Chrome = "#E7D4CE", Surface = "#FFFAF8", Control = "#FFFFFF", Text = "#26140F", Accent = "#E8483B",
                       EdgePrint = "#1F6F78", Rebate = "#170806", Corner = 10, Light = 0, Grain = 0, Rules = 0.37 },
        new ThemeDef { Name = "Citrus",  IsEx = true, Window = "#ECEEDC", Chrome = "#E0E3C8", Surface = "#FCFDF5", Control = "#FFFFFF", Text = "#1A1D0C", Accent = "#6A9000",
                       EdgePrint = "#9A5800", Rebate = "#0F1104", Corner = 4, Light = 0.33, Grain = 0.32, Rules = 0.69 },
        new ThemeDef { Name = "Chrome",  IsEx = true, Window = "#DEDFE2", Chrome = "#CFD0D4", Surface = "#FAFAFB", Control = "#FFFFFF", Text = "#111114", Accent = "#2B2B33",
                       EdgePrint = "#A01E50", Rebate = "#000000", Corner = 2, Light = 1, Grain = 0, Rules = 1 },
        // EX, dark: neon on near-black, each glowing in its own colour
        new ThemeDef { Name = "Neon",    IsEx = true, IsDark = true, Window = "#0B0A0F", Chrome = "#050407", Surface = "#16151C", Control = "#0E0D13", Text = "#EDEBF2", Accent = "#FF4F9A",
                       EdgePrint = "#FFB23E", Rebate = "#000000", Corner = 10, Light = 1, Grain = 0.32, Rules = 0.05 },
        new ThemeDef { Name = "Pulse",   IsEx = true, IsDark = true, Window = "#071016", Chrome = "#03090D", Surface = "#121A1F", Control = "#0A1319", Text = "#E2F1F7", Accent = "#00E0FF",
                       EdgePrint = "#FF6FE0", Rebate = "#000000", Corner = 14, Light = 0.66, Grain = 0, Rules = 0.37 },
        new ThemeDef { Name = "Venom",   IsEx = true, IsDark = true, Window = "#090D08", Chrome = "#050704", Surface = "#141814", Control = "#0C100C", Text = "#E5F1E1", Accent = "#9BF22E",
                       EdgePrint = "#F2D22E", Rebate = "#000000", Corner = 6, Light = 1, Grain = 0.32, Rules = 0.37 },
        new ThemeDef { Name = "Blaze",   IsEx = true, IsDark = true, Window = "#120A06", Chrome = "#0B0604", Surface = "#1C1715", Control = "#150E0A", Text = "#F4EADD", Accent = "#FF8A1F",
                       EdgePrint = "#FF6A4D", Rebate = "#050102", Corner = 8, Light = 1, Grain = 0.64, Rules = 0.37 },
        new ThemeDef { Name = "Phantom", IsEx = true, IsDark = true, Window = "#0C0914", Chrome = "#07050C", Surface = "#17141D", Control = "#0F0C17", Text = "#ECE7F7", Accent = "#A855FF",
                       EdgePrint = "#5EE6FF", Rebate = "#000000", Corner = 12, Light = 1, Grain = 0, Rules = 0.37 },
        new ThemeDef { Name = "Abyss",   IsEx = true, IsDark = true, Window = "#050A14", Chrome = "#03060D", Surface = "#11151D", Control = "#090D17", Text = "#E1E8F7", Accent = "#3D86FF",
                       EdgePrint = "#FFB23E", Rebate = "#000000", Corner = 10, Light = 0.66, Grain = 0.64, Rules = 0.37 },
        new ThemeDef { Name = "Aurum",   IsEx = true, IsDark = true, Window = "#0E0C07", Chrome = "#090704", Surface = "#1A1814", Control = "#12100B", Text = "#F2ECD9", Accent = "#FFC233",
                       EdgePrint = "#F28C5B", Rebate = "#000000", Corner = 4, Light = 0.66, Grain = 0.32, Rules = 0.37 },
        new ThemeDef { Name = "Jade",    IsEx = true, IsDark = true, Window = "#06100D", Chrome = "#030907", Surface = "#121A17", Control = "#0A1310", Text = "#DFF2EC", Accent = "#1DE9B6",
                       EdgePrint = "#FFB23E", Rebate = "#000000", Corner = 8, Light = 1, Grain = 0.32, Rules = 0.69 },
        new ThemeDef { Name = "Crimson", IsEx = true, IsDark = true, Window = "#100607", Chrome = "#0A0304", Surface = "#1B1516", Control = "#130A0C", Text = "#F6E1DE", Accent = "#FF3B47",
                       EdgePrint = "#FFB23E", Rebate = "#050102", Corner = 6, Light = 0.66, Grain = 0.32, Rules = 0.69 },
        new ThemeDef { Name = "Arctic",  IsEx = true, IsDark = true, Window = "#0A0E12", Chrome = "#05080B", Surface = "#161A1E", Control = "#0E1216", Text = "#EAF2F8", Accent = "#BFE3FF",
                       EdgePrint = "#FFB23E", Rebate = "#000000", Corner = 14, Light = 1, Grain = 0, Rules = 0.69 },
    };

    public static ThemeDef Current { get; private set; } = All[0];

    /// <summary>After a theme is applied: for controls that draw their own
    /// pixels rather than bind the theme's brushes, which then draw again.</summary>
    public static event Action? Changed;

    /// <summary>The Themes menu's groups (the author, 2026-10-21: light and
    /// dark apart in the list; 1.8.0: Normal and EX, each light and dark).</summary>
    public static IReadOnlyList<ThemeDef> LightThemes { get; } = All.Where(t => !t.IsDark && !t.IsEx).ToArray();
    public static IReadOnlyList<ThemeDef> DarkThemes { get; } = All.Where(t => t.IsDark && !t.IsEx).ToArray();
    public static IReadOnlyList<ThemeDef> ExLightThemes { get; } = All.Where(t => !t.IsDark && t.IsEx).ToArray();
    public static IReadOnlyList<ThemeDef> ExDarkThemes { get; } = All.Where(t => t.IsDark && t.IsEx).ToArray();

    private static string FilePath => AppDataFolder.PathOf("theme.json");

    // ── Themes of one's own (1.8.0) ─────────────────────────────────────
    // The author: "How about giving users the ability to create custom
    // themes?" Made of exactly what a built-in theme is made of - a look (EX
    // or Classic) and the six colours - so the palette works them out the
    // same way, words pushed until they read whatever is picked.

    /// <summary>What a saved choice of one's own theme starts with.</summary>
    public const string CustomPrefix = "custom:";

    /// <summary>The person's own themes, in the order they made them; the
    /// Themes menu lists them under Yours.</summary>
    public static System.Collections.ObjectModel.ObservableCollection<ThemeDef> Custom { get; } = new();

    private static string CustomPath => AppDataFolder.PathOf("custom-themes.json");

    /// <summary>The theme a saved choice names, built-in or one's own; null
    /// for one that no longer exists.</summary>
    public static ThemeDef? Find(string? saved)
    {
        if (string.IsNullOrWhiteSpace(saved)) return null;
        if (saved.StartsWith(CustomPrefix, StringComparison.Ordinal))
        {
            string name = saved.Substring(CustomPrefix.Length);
            return Custom.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
        }
        return All.FirstOrDefault(t => string.Equals(t.Name, saved, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// A theme of one's own from its look and colours. Light or dark is not
    /// asked: it is whichever the background is, which is what decides how
    /// everything else is worked out.
    /// </summary>
    public static ThemeDef MakeCustom(string name, bool ex, string window, string chrome, string surface,
                                      string control, string text, string accent, ThemeDef? material = null)
    {
        var back = Hex(window);
        bool dark = Contrast(Colors.White, back) > Contrast(Colors.Black, back);
        // What it is made of beyond its colours (2026-12-09): given, or - for a theme made before there was such a
        // thing - the first built-in material of its look, light or dark.
        var m = material ?? MaterialOf(ex, dark);
        return new ThemeDef
        {
            Name = name, IsCustom = true, IsEx = ex, IsDark = dark,
            Window = window, Chrome = chrome, Surface = surface, Control = control, Text = text, Accent = accent,
            EdgePrint = m.EdgePrint, Rebate = m.Rebate, Corner = Math.Clamp(m.Corner, 0, MaxCorner),
            Light = Math.Clamp(m.Light, 0, 1), Grain = Math.Clamp(m.Grain, 0, 1), Rules = Math.Clamp(m.Rules, 0, 1),
        };
    }

    /// <summary>The most a corner is rounded or cut, in pixels.</summary>
    public const double MaxCorner = 14;

    /// <summary>The built-in material a theme of one's own starts from when it has none: its look's first, light or dark.</summary>
    internal static ThemeDef MaterialOf(bool ex, bool dark) => All.First(t => t.IsEx == ex && t.IsDark == dark);

    /// <summary>The same theme with other colours, material, look or name - a theme is never changed in place, so
    /// whatever holds the old one keeps a whole one.</summary>
    public static ThemeDef With(ThemeDef t, string? name = null, bool? ex = null, string? window = null, string? chrome = null,
                                string? surface = null, string? control = null, string? text = null, string? accent = null,
                                string? edgePrint = null, string? rebate = null, double? corner = null, double? light = null,
                                double? grain = null, double? rules = null)
        => MakeCustom(name ?? t.Name, ex ?? t.IsEx, window ?? t.Window, chrome ?? t.Chrome, surface ?? t.Surface,
                      control ?? t.Control, text ?? t.Text, accent ?? t.Accent,
                      new ThemeDef
                      {
                          EdgePrint = edgePrint ?? t.EdgePrint, Rebate = rebate ?? t.Rebate, Corner = corner ?? t.Corner,
                          Light = light ?? t.Light, Grain = grain ?? t.Grain, Rules = rules ?? t.Rules,
                      });

    /// <summary>A name no theme of one's own has yet: the name asked for, or
    /// it with a number after.</summary>
    public static string UniqueCustomName(string wanted, ThemeDef? except = null)
    {
        wanted = string.IsNullOrWhiteSpace(wanted) ? Loc.T("theme.custom.newName") : wanted.Trim();
        bool Taken(string n) => Custom.Any(t => !ReferenceEquals(t, except) && string.Equals(t.Name, n, StringComparison.OrdinalIgnoreCase));
        if (!Taken(wanted)) return wanted;
        for (int i = 2; ; i++)
            if (!Taken(wanted + " " + i)) return wanted + " " + i;
    }

    /// <summary>Put <paramref name="now"/> where <paramref name="was"/> is (or
    /// at the end), keep the file in step, and - if it was the one in use -
    /// show it at once.</summary>
    public static void PutCustom(ThemeDef? was, ThemeDef now)
    {
        int at = was == null ? -1 : Custom.IndexOf(was);
        if (at >= 0) Custom[at] = now; else Custom.Add(now);
        SaveCustom();
        if (was != null && ReferenceEquals(Current, was)) Apply(now);
    }

    /// <summary>Take a theme of one's own away; if it was in use, the
    /// default takes its place.</summary>
    public static void RemoveCustom(ThemeDef theme)
    {
        if (!Custom.Remove(theme)) return;
        SaveCustom();
        if (ReferenceEquals(Current, theme)) Apply(Default);
    }

    private sealed class CustomFile
    {
        public string Name { get; set; } = "";
        public bool Ex { get; set; }
        public string Window { get; set; } = "";
        public string Chrome { get; set; } = "";
        public string Surface { get; set; } = "";
        public string Control { get; set; } = "";
        public string Text { get; set; } = "";
        public string Accent { get; set; } = "";
        // 2026-12-09: what it is made of. Absent in a file written before, where the look's first material stands in.
        public string? EdgePrint { get; set; }
        public string? Rebate { get; set; }
        public double? Corner { get; set; }
        public double? Light { get; set; }
        public double? Grain { get; set; }
        public double? Rules { get; set; }
    }

    private static string? SolidHex(string text)
        => ColorMath.TryParse(text.Trim(), out byte r, out byte g, out byte b, out _) ? $"#{r:X2}{g:X2}{b:X2}" : null;

    /// <summary>A saved theme of one's own's material, what it lacks taken from its look's first.</summary>
    private static ThemeDef MaterialFrom(CustomFile c)
    {
        var back = Hex(c.Window);
        var m = MaterialOf(c.Ex, Contrast(Colors.White, back) > Contrast(Colors.Black, back));
        return new ThemeDef
        {
            EdgePrint = SolidHex(c.EdgePrint ?? "") ?? m.EdgePrint, Rebate = SolidHex(c.Rebate ?? "") ?? m.Rebate,
            Corner = c.Corner ?? m.Corner, Light = c.Light ?? m.Light, Grain = c.Grain ?? m.Grain, Rules = c.Rules ?? m.Rules,
        };
    }

    /// <summary>Read the person's own themes. A colour that does not read
    /// leaves that theme out rather than the editor unable to start.</summary>
    internal static void LoadCustom()
    {
        Custom.Clear();
        try
        {
            if (!File.Exists(CustomPath)) return;
            var saved = JsonConvert.DeserializeObject<List<CustomFile>>(File.ReadAllText(CustomPath)) ?? new();
            foreach (var c in saved)
            {
                try
                {
                    if (string.IsNullOrWhiteSpace(c.Name) || Custom.Any(t => string.Equals(t.Name, c.Name, StringComparison.OrdinalIgnoreCase))) continue;
                    var theme = MakeCustom(c.Name.Trim(), c.Ex, c.Window, c.Chrome, c.Surface, c.Control, c.Text, c.Accent, MaterialFrom(c));
                    _ = Palette(theme);   // every colour reads, or this one is skipped
                    Custom.Add(theme);
                }
                catch (Exception) { /* a theme that cannot be read is left out */ }
            }
        }
        catch (Exception) { /* an unreadable file: no themes of one's own, nothing lost on disk */ }
    }

    private static void SaveCustom()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CustomPath)!);
            File.WriteAllText(CustomPath, JsonConvert.SerializeObject(Custom.Select(t => new CustomFile
            {
                Name = t.Name, Ex = t.IsEx, Window = t.Window, Chrome = t.Chrome, Surface = t.Surface,
                Control = t.Control, Text = t.Text, Accent = t.Accent,
                EdgePrint = t.EdgePrint, Rebate = t.Rebate, Corner = t.Corner, Light = t.Light, Grain = t.Grain, Rules = t.Rules,
            }).ToList(), Formatting.Indented));
        }
        catch (Exception) { /* best-effort, like the theme choice */ }
    }

    // ── Working out the colours ─────────────────────────────────────────

    /// <summary>
    /// Every colour of a theme by its resource key: what it gives, and what is
    /// worked out from that. Public so a test can hold every pair the editor
    /// draws text with to <see cref="ReadableContrast"/> without a window.
    /// </summary>
    public static IReadOnlyDictionary<string, Color> Palette(ThemeDef t)
    {
        bool dark = t.IsDark;
        Color window = Hex(t.Window), chrome = Hex(t.Chrome), surface = Hex(t.Surface),
              control = Hex(t.Control), text = Hex(t.Text), accent = Hex(t.Accent);
        // How firmly lines are drawn: 0.55 to 1.45 times what a theme had before materials.
        double rules = 0.55 + Math.Clamp(t.Rules, 0, 1) * 0.9;
        var p = new Dictionary<string, Color>();

        // Words sit on the accent - a Save button, a toggle that is in - in
        // white or near-black, whichever reads better; and the accent is moved
        // in lightness only as far as they need. Sandstone's #B5651D sat in the
        // middle, where both read at 4.3 (found when the contrast checks
        // reached the mask editor's tool buttons, after 1.8.0).
        var onAccent = Contrast(Colors.White, accent) >= Contrast(Color.FromRgb(0x11, 0x11, 0x11), accent)
            ? Colors.White : Color.FromRgb(0x11, 0x11, 0x11);
        accent = Readable(accent, onAccent);

        p[KeyWindow] = window;
        p[KeyChrome] = chrome;
        p[KeySurface] = surface;
        p[KeyControl] = control;
        p[KeyAccent] = accent;
        // Blended toward a hue rather than alpha-composited, so the result is
        // opaque and still tracks whether the theme is light or dark.
        var vanillaHue = Color.FromRgb(0x5B, 0x8F, 0xCB);
        var vanillaSurface = Blend(surface, vanillaHue, 0.16);
        var changedSurface = Blend(surface, accent, dark ? 0.24 : 0.18);

        p[KeyText] = Readable(text, surface, control, vanillaSurface, changedSurface);
        p[KeyChromeText] = t.ChromeText is { } ct ? Hex(ct) : Readable(text, chrome);
        p[KeySurfaceAlt] = Blend(surface, text, dark ? 0.045 : 0.035);
        p[KeyBorder] = t.Border is { } b ? Hex(b) : Blend(surface, text, (dark ? 0.20 : 0.17) * rules);
        // A box stays a box on the faintest lines (forty themes, 2026-12-09: three at the lightest lines drew theirs
        // at 1.48 to 1 on white).
        p[KeyControlBorder] = Blend(control, text, Math.Clamp((dark ? 0.30 : 0.32) * rules, 0.24, 0.6));
        p[KeyHover] = Under(surface, text, dark ? 0.09 : 0.06, text);
        p[KeyTextMuted] = Readable(Blend(text, surface, 0.36), surface, control, p[KeySurfaceAlt], window, chrome, vanillaSurface, changedSurface);
        p[KeyTextDisabled] = Blend(text, surface, 0.55);

        p[KeyAccentHover] = dark ? Blend(accent, Colors.White, 0.15) : Blend(accent, Colors.Black, 0.12);
        p[KeyAccentSoft] = Blend(control, accent, dark ? 0.28 : 0.16);

        // A group's title - and the title of a box drawn on the soft accent,
        // like a dialogue's pinned "Required" level row.
        var heading = t.Heading is { } h ? Hex(h) : Blend(text, accent, dark ? 0.45 : 0.55);
        p[KeyHeading] = p[KeyAccentText] = Readable(heading, surface, p[KeyAccentSoft]);
        p[KeyOnAccent] = onAccent;
        // On the bars too: the EX rail draws the open tab's icon with it.
        p[KeyLink] = Readable(accent, surface, control, chrome);

        // Buttons stand off the panel they are on - they used to be its colour.
        var button = t.Button is { } bt ? Hex(bt) : Blend(surface, text, dark ? 0.13 : 0.08);
        p[KeyButton] = button;
        p[KeyButtonBorder] = Blend(surface, text, dark ? 0.30 : 0.28);
        p[KeyButtonHover] = Under(button, accent, dark ? 0.32 : 0.20, text);
        p[KeyButtonPressed] = Under(button, accent, dark ? 0.50 : 0.34, text);
        p[KeyButtonText] = Readable(text, button, p[KeyButtonHover], p[KeyButtonPressed]);

        // What is selected: the accent while the list has the keyboard, a
        // neutral tint when it has not - never the system's light grey.
        // The words in a selected row are the theme's own (a row's text is
        // not told it is selected), so the selection gives way to them.
        // Fainter since the marker circles it (2026-12-09): a wash, the ring says which.
        var selection = t.Selection is { } s ? Hex(s) : Under(control, accent, dark ? 0.26 : 0.15, text);
        p[KeySelection] = selection;
        p[KeySelectionText] = Readable(text, selection);
        p[KeySelectionInactive] = Under(control, text, dark ? 0.17 : 0.11, text);
        p[KeySelectionInactiveText] = Readable(text, p[KeySelectionInactive]);

        // Tabs: the open one is the panel's colour; the rest are words on the strip. Classic's strip is a band of
        // its own a shade darker than the table (2.0.0, the sketch Arco picked: #C8C9D1 under a #D6D7DE table);
        // EX's rail is the bars' colour.
        var strip = t.IsEx ? chrome : dark ? Blend(window, Colors.Black, 0.3) : Blend(window, text, 0.07);
        p[KeyTabActive] = surface;
        p[KeyTabActiveText] = Readable(text, surface);
        p[KeyTabInactive] = strip;
        p[KeyTabInactiveText] = Readable(Blend(text, strip, 0.2), strip, Blend(strip, text, dark ? 0.10 : 0.07));
        p[KeyTabHover] = Blend(strip, text, dark ? 0.10 : 0.07);

        p[KeyDanger] = Readable(dark ? Color.FromRgb(0xF4, 0x87, 0x71) : Color.FromRgb(0xC4, 0x2B, 0x1C), surface, control);
        p[KeyWarning] = Readable(dark ? Color.FromRgb(0xE9, 0xC4, 0x6A) : Color.FromRgb(0x9A, 0x67, 0x00), surface, control);
        p[KeySuccess] = Readable(dark ? Color.FromRgb(0x89, 0xD1, 0x85) : Color.FromRgb(0x2E, 0x7D, 0x32), surface, control);

        p[KeyWarningSoft] = Blend(surface, p[KeyWarning], dark ? 0.16 : 0.12);
        p[KeyDangerSoft] = Blend(surface, p[KeyDanger], dark ? 0.16 : 0.10);

        p[KeySplitter] = p[KeyBorder];
        p[KeyScrollTrack] = Blend(window, text, dark ? 0.03 : 0.025);
        p[KeyScrollThumb] = Blend(surface, text, dark ? 0.28 : 0.25);
        p[KeyScrollThumbHover] = Blend(surface, text, dark ? 0.42 : 0.40);
        p[KeyToolTip] = dark ? Blend(chrome, text, 0.10) : Blend(control, chrome, 0.35);
        p[KeyToolTipText] = Readable(text, p[KeyToolTip]);
        // The status bar (2.0.0, the sketch Arco picked): the bars' colour in Classic; in EX the panels', under a
        // rule of the accent that glows (StatusRule, Ex.xaml).
        p[KeyStatusBar] = t.IsEx ? surface : chrome;
        p[KeyStatusBarText] = t.IsEx ? Readable(Blend(text, surface, 0.2), surface) : p[KeyChromeText];

        // The light table (2026-12-09). The marker is a line that says what is selected: 3:1 against what it is
        // drawn on, as WCAG asks of a line that carries meaning.
        p[KeyMarker] = Visible(accent, control, surface, p[KeySelection]);
        p[KeyEdgePrint] = Readable(Hex(t.EdgePrint), surface, control, window, chrome, p[KeyAccentSoft], p[KeyTabInactive]);
        var rebate = Hex(t.Rebate);
        p[KeyRebate] = rebate;
        // On the rebate and on its grain's lightest specks: the measure takes the colour behind the words.
        var specked = Grain.Furthest(t.Grain, rebate);
        p[KeyRebateText] = Readable(Hex(t.EdgePrint), rebate, specked);
        p[KeyRebateTitle] = Readable(Colors.White, rebate, specked);
        // A lit panel's edge: toward white on a light table, a dim glow on a dark one; the plain border unlit.
        double lit = Math.Clamp(t.Light, 0, 1);
        p[KeyPanelEdge] = lit <= 0 ? p[KeyBorder]
            : dark ? Blend(p[KeyBorder], text, 0.18 * lit)
            : Blend(p[KeyBorder], Colors.White, lit);
        p[KeyTabLight] = lit <= 0 ? Color.FromArgb(0, 0, 0, 0)
            : dark ? Color.FromArgb((byte)Math.Round(110 * lit), text.R, text.G, text.B)
            : Color.FromArgb((byte)Math.Round(255 * lit), 0xFF, 0xFF, 0xFF);
        p[KeyStatusRule] = t.IsEx ? p[KeyMarker] : p[KeyBorder];
        p[KeyBadgeText] = Readable(dark ? window : Colors.White, p[KeyDanger], p[KeyWarning], p[KeyTextMuted]);
        p[KeyAccentInk] = Readable(accent, surface, control, window, chrome, p[KeySurfaceAlt], p[KeyAccentSoft], p[KeySelection],
                                   p[KeyHover], p[KeyButton]);

        p[KeyVanillaSurface] = vanillaSurface;
        p[KeyChangedSurface] = changedSurface;
        p[KeyVanillaChip] = Under(vanillaSurface, vanillaHue, 0.5, p[KeyText]);

        // Six parts of the way from the theme's own text colour to the markup
        // hue: far enough to read as a different KIND of thing, near enough to
        // keep the text colour's contrast with the box behind it.
        var ink = Blend(p[KeyText], MarkupHue, 0.6);
        // Faint: a chip that says where the tag starts, not a highlighter -
        // and the ink pushed until it reads on the chip as well as the box.
        var chip = Blend(control, ink, 0.12);
        p[KeyMarkup] = Readable(ink, control, chip);
        p[KeyMarkupBack] = chip;
        return p;
    }

    /// <summary>Apply <paramref name="theme"/> to the running app + persist it.</summary>
    public static void Apply(ThemeDef theme)
    {
        if (theme == null || Application.Current == null) return;
        FollowWindows();
        var r = Application.Current.Resources;
        var p = PutColours(r, theme);
        r[KeyFontFamily] = theme.IsEx ? ExFont : NormalFont;
        r[KeyEdgeFont] = EdgeFont;
        ApplyStructure(theme.IsEx);

        foreach (var t in All.Concat(Custom)) t.IsCurrent = ReferenceEquals(t, theme);
        Current = theme;
        foreach (Window window in Application.Current.Windows) NativeWindowLook.Apply(window, theme, p);
        SaveName(theme.SavedAs);
        Changed?.Invoke();
    }

    /// <summary>
    /// The current theme as it would be on dark panels: itself when it is dark; else its accent and look over the
    /// dark of the place preview's panels (after 1.10.0), so a record's own editors shown in one read as the panel does.
    /// </summary>
    public static ThemeDef DarkOf(ThemeDef theme) => theme.IsDark ? theme
        : With(theme, window: "#1E2024", chrome: "#1A1C1F", surface: "#26292D", control: "#2E3136", text: "#F2F4F6");

    /// <summary>
    /// Every colour of <paramref name="theme"/> into <paramref name="r"/>: the theme's keys, its glows, and the
    /// system's colours WPF's own templates draw with. The application's resources for the theme in use; a
    /// panel's own for a part of the window drawn in another (<see cref="DarkOf"/>), whose controls find them
    /// first.
    /// </summary>
    public static IReadOnlyDictionary<string, Color> PutColours(ResourceDictionary r, ThemeDef theme)
    {
        var p = Palette(theme);
        foreach (var (key, colour) in p) r[key] = Frozen(colour);
        // A glow on a dark theme only. On a light one the same halo reads as
        // a blur rather than as light, and the words inside it lose their
        // sharp edges (the author, 1.8.0: "look more like blurs than actual
        // glow"); the accent border and underline say the same thing there.
        // At full strength on every dark theme: tying it to how lit a material is dimmed EX's neon until Arco saw
        // "no light emanating from anything anymore, and I want it back" (2026-12-09).
        // As strong as the sketch Arco picked draws it (a ring's halo 8 px of the accent at half strength round a
        // box): the same halo round a 2 px line, as WPF draws it, needs nearly the whole of the colour to read.
        r[KeyGlow] = theme.IsDark ? Glow(p[KeyAccent], 12, 1.0) : null;
        r[KeyGlowSoft] = theme.IsDark ? Glow(p[KeyAccent], 9, 0.85) : null;

        // The material's shape (2026-12-09): Classic's corners rounded, EX's cut, both from the theme.
        double corner = Math.Clamp(theme.Corner, 0, MaxCorner);
        r[KeyCorner] = new CornerRadius(theme.IsEx ? 0 : corner);
        r[KeyCornerSmall] = new CornerRadius(theme.IsEx ? 0 : Math.Min(corner, 3));
        r[KeyCornerLeft] = theme.IsEx ? new CornerRadius(0) : new CornerRadius(corner, 0, 0, corner);
        r[KeyCut] = theme.IsEx ? Math.Max(2, corner) : 0.0;
        r[KeyRingRadius] = theme.IsEx ? 0.0 : Math.Min(corner, 3);
        r[KeyRebateFill] = Grain.Surface(theme.Grain, p[KeyRebate]);
        // A speaker's colour washing a node row (a pastel, usually) lifts a
        // dark row far more than a light one: half as strong on a dark theme.
        r[KeyWashOpacity] = theme.IsDark ? 0.5 : 1.0;

        // WPF's own templates - anything not re-templated in App.xaml, and the
        // parts of those that are - draw selection, disabled text, tooltips and
        // 3-D edges in the system's colours: light ones, under a dark theme's
        // light words. The white-on-white selected dialogue was exactly that.
        // The system keys are answered with the theme's.
        void Sys(ResourceKey brush, ResourceKey? colour, Color c)
        {
            r[brush] = Frozen(c);
            if (colour != null) r[colour] = c;
        }
        Sys(SystemColors.HighlightBrushKey, SystemColors.HighlightColorKey, p[KeySelection]);
        Sys(SystemColors.HighlightTextBrushKey, SystemColors.HighlightTextColorKey, p[KeySelectionText]);
        Sys(SystemColors.InactiveSelectionHighlightBrushKey, null, p[KeySelectionInactive]);
        Sys(SystemColors.InactiveSelectionHighlightTextBrushKey, null, p[KeySelectionInactiveText]);
        Sys(SystemColors.ControlBrushKey, SystemColors.ControlColorKey, p[KeySurface]);
        Sys(SystemColors.ControlTextBrushKey, SystemColors.ControlTextColorKey, p[KeyText]);
        Sys(SystemColors.GrayTextBrushKey, SystemColors.GrayTextColorKey, p[KeyTextDisabled]);
        Sys(SystemColors.WindowBrushKey, SystemColors.WindowColorKey, p[KeyControl]);
        Sys(SystemColors.WindowTextBrushKey, SystemColors.WindowTextColorKey, p[KeyText]);
        Sys(SystemColors.MenuBrushKey, SystemColors.MenuColorKey, p[KeyChrome]);
        Sys(SystemColors.MenuBarBrushKey, SystemColors.MenuBarColorKey, p[KeyChrome]);
        Sys(SystemColors.MenuTextBrushKey, SystemColors.MenuTextColorKey, p[KeyChromeText]);
        Sys(SystemColors.MenuHighlightBrushKey, SystemColors.MenuHighlightColorKey, p[KeyHover]);
        Sys(SystemColors.InfoBrushKey, SystemColors.InfoColorKey, p[KeyToolTip]);
        Sys(SystemColors.InfoTextBrushKey, SystemColors.InfoTextColorKey, p[KeyToolTipText]);
        Sys(SystemColors.ControlLightBrushKey, SystemColors.ControlLightColorKey, p[KeyBorder]);
        Sys(SystemColors.ControlLightLightBrushKey, SystemColors.ControlLightLightColorKey, p[KeySurface]);
        Sys(SystemColors.ControlDarkBrushKey, SystemColors.ControlDarkColorKey, p[KeyButtonBorder]);
        Sys(SystemColors.ControlDarkDarkBrushKey, SystemColors.ControlDarkDarkColorKey, p[KeyText]);
        Sys(SystemColors.ActiveBorderBrushKey, SystemColors.ActiveBorderColorKey, p[KeyBorder]);
        Sys(SystemColors.InactiveBorderBrushKey, SystemColors.InactiveBorderColorKey, p[KeyBorder]);
        Sys(SystemColors.HotTrackBrushKey, SystemColors.HotTrackColorKey, p[KeyLink]);
        return p;
    }

    // ── The EX structure ─────────────────────────────────────────────────

    public const string KeyFontFamily = "Theme.FontFamily";
    public const string KeyGlow = "Ex.Glow";
    public const string KeyGlowSoft = "Ex.GlowSoft";

    /// <summary>The typeface the editor's words are in: the system's own for
    /// a Normal theme - Yu Gothic UI on a Japanese Windows, not Segoe -
    /// and Bahnschrift's condensed lines for an EX one, falling back to the
    /// system's for letters it does not have.</summary>
    private static FontFamily NormalFont => SystemFonts.MessageFontFamily;
    private static FontFamily ExFont => new("Bahnschrift, " + SystemFonts.MessageFontFamily.Source);
    /// <summary>Edge print (2026-12-09): numbers in a mono face whose figures line up - Cascadia Mono where
    /// Windows has it, Consolas on every Windows, then the system's.</summary>
    private static FontFamily EdgeFont => new FontFamily("Cascadia Mono, Consolas, " + SystemFonts.MessageFontFamily.Source);

    private static ResourceDictionary? _ex;
    private static readonly Dictionary<object, object?> _normal = new();
    private static bool _structureIsEx;

    /// <summary>Whether the EX templates are the ones in use. For tests.</summary>
    internal static bool StructureIsEx => _structureIsEx;

    /// <summary>
    /// Every resource View/Themes/Ex.xaml gives - templates for buttons,
    /// boxes, lists, tabs, groups... - put over App.xaml's of the same key
    /// while an EX theme is on, and App.xaml's own put back for a Normal one.
    /// The styles reach their templates through DynamicResource, so every
    /// control in every open window takes the other template where it stands.
    /// </summary>
    private static void ApplyStructure(bool ex)
    {
        if (ex == _structureIsEx) return;
        var r = Application.Current.Resources;
        _ex ??= new ResourceDictionary { Source = new Uri("pack://application:,,,/SMSModForge;component/View/Themes/Ex.xaml", UriKind.Absolute) };
        foreach (var key in _ex.Keys)
        {
            if (ex)
            {
                if (!_normal.ContainsKey(key)) _normal[key] = r.Contains(key) ? r[key] : null;
                r[key] = _ex[key];
            }
            else if (_normal.TryGetValue(key, out var normal))
            {
                if (normal != null) r[key] = normal;
                else r.Remove(key);
            }
        }
        _structureIsEx = ex;
    }

    private static DropShadowEffect Glow(Color accent, double blur, double opacity)
    {
        var glow = new DropShadowEffect { Color = accent, ShadowDepth = 0, BlurRadius = blur, Opacity = opacity };
        glow.Freeze();
        return glow;
    }

    private static bool _following;

    /// <summary>
    /// Every window, as it opens, takes the theme's typeface and has its title
    /// bar drawn to match (<see cref="NativeWindowLook"/>) - the ones open when
    /// the theme changes are done in <see cref="Apply"/>.
    /// </summary>
    private static void FollowWindows()
    {
        if (_following) return;
        _following = true;
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, _) =>
        {
            if (sender is not Window window) return;
            window.SetResourceReference(Control.FontFamilyProperty, KeyFontFamily);
            NativeWindowLook.Apply(window, Current, Palette(Current));
        }));
        foreach (Window window in Application.Current.Windows)
            window.SetResourceReference(Control.FontFamilyProperty, KeyFontFamily);
    }

    /// <summary>The theme a first start opens in, and the one an unknown saved
    /// name falls back to: Frost, an EX theme (the author, 1.8.0).</summary>
    public static ThemeDef Default => All.First(t => t.Name == "Frost");

    /// <summary>Apply the persisted theme (or the default). Call once at
    /// startup, before the main window is shown.</summary>
    public static void ApplySaved()
    {
        LoadCustom();
        string? name = LoadName();
        var (theme, moved) = ThemeAtStart(name, File.Exists(MovedToExPath));
        if (moved)
        {
            MovedAtStart = (Find(name)!, theme);
            SaveName(theme.Name);
        }
        MarkMovedToEx();
        Apply(theme);
    }

    /// <summary>
    /// The theme this start moved the person from, and the EX one it moved
    /// them to - once, at the first start of 1.8.0 - so the window can say so
    /// and say how to go back (the author, 1.8.0). Null at every other start.
    /// </summary>
    public static (ThemeDef From, ThemeDef To)? MovedAtStart { get; private set; }

    /// <summary>
    /// The theme a start opens in, from the saved name and whether this
    /// person has been moved to EX before. Once - at the first start of
    /// 1.8.0 - a Classic choice becomes the EX theme most like it (the author:
    /// "so they also get to experiment the UI switch firsthand"); after that
    /// a Classic theme picked again stays picked.
    /// </summary>
    internal static (ThemeDef Theme, bool Moved) ThemeAtStart(string? savedName, bool movedBefore)
    {
        var saved = Find(savedName);
        if (saved == null) return (Default, false);
        if (saved.IsEx || saved.IsCustom || movedBefore) return (saved, false);
        return (ExEquivalent(saved), true);
    }

    /// <summary>The EX theme most like a Classic one: light for light, dark for dark, and the accent nearest in hue.</summary>
    public static ThemeDef ExEquivalent(ThemeDef theme)
    {
        if (theme.IsEx) return theme;
        double hue = Hue(Hex(theme.Accent));
        return All.Where(t => t.IsEx && t.IsDark == theme.IsDark)
                  .OrderBy(t => HueApart(Hue(Hex(t.Accent)), hue))
                  .First();
    }

    /// <summary>The colour wheel's angle of a colour, 0-360.</summary>
    internal static double Hue(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        if (d < 1e-9) return 0;
        double h = max == r ? (g - b) / d % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        return (h * 60 + 360) % 360;
    }

    private static double HueApart(double a, double b) => Math.Min(Math.Abs(a - b), 360 - Math.Abs(a - b));

    /// <summary>Written at the first start of 1.8.0: whoever has it has been
    /// moved to EX once, and is not moved again.</summary>
    private static string MovedToExPath => AppDataFolder.PathOf("theme-moved-to-ex.json");

    private static void MarkMovedToEx()
    {
        if (TestMode.Active) return;   // as SaveName: a run never writes a person's settings
        try
        {
            if (File.Exists(MovedToExPath)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(MovedToExPath)!);
            File.WriteAllText(MovedToExPath, JsonConvert.SerializeObject(ForgeVersionText));
        }
        catch { /* best-effort: at worst they are moved once more */ }
    }

    private static string ForgeVersionText => Shared.ForgeVersion.Current;

    // ── Colour arithmetic ───────────────────────────────────────────────

    internal static Color Hex(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    private static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    /// <summary>Mix <paramref name="amount"/> of <paramref name="toward"/> into
    /// <paramref name="base"/>, staying fully opaque.</summary>
    internal static Color Blend(Color @base, Color toward, double amount)
    {
        byte Mix(byte a, byte b) => (byte)Math.Round(a + (b - a) * amount);
        return Color.FromRgb(Mix(@base.R, toward.R), Mix(@base.G, toward.G), Mix(@base.B, toward.B));
    }

    /// <summary>WCAG's contrast ratio between two colours, 1 to 21.</summary>
    public static double Contrast(Color a, Color b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    private static double Luminance(Color c)
    {
        static double Lin(byte v)
        {
            double s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
    }

    /// <summary>
    /// <paramref name="base"/> with as much of <paramref name="toward"/> as
    /// <paramref name="amount"/> asks, or less - as much as still leaves
    /// <paramref name="ink"/> readable on it. For the colours words sit on:
    /// a selection, a hover, a pressed button.
    /// </summary>
    internal static Color Under(Color @base, Color toward, double amount, Color ink)
    {
        for (double a = amount; a > 0.03; a -= 0.02)
        {
            var c = Blend(@base, toward, a);
            if (Contrast(ink, c) >= ReadableContrast) return c;
        }
        return Blend(@base, toward, 0.03);
    }

    /// <summary>
    /// <paramref name="ink"/>, moved toward black or white - whichever it is
    /// already leaning to - until it reads against every one of
    /// <paramref name="backgrounds"/>. A theme's words never come out
    /// unreadable on a surface somebody forgot to check.
    /// </summary>
    /// <summary>
    /// <paramref name="line"/> moved toward black or white only as far as it takes to stand 3:1 off every one of
    /// <paramref name="backgrounds"/> - the measure WCAG gives a line that carries meaning (a ring round what is
    /// selected), where words need 4.5. A marker the person picked keeps its own colour wherever it can.
    /// </summary>
    internal static Color Visible(Color line, params Color[] backgrounds)
    {
        const double needed = 3.0;
        foreach (var toward in new[] { Luminance(line) >= Luminance(backgrounds[0]) ? Colors.White : Colors.Black,
                                       Luminance(line) >= Luminance(backgrounds[0]) ? Colors.Black : Colors.White })
            for (int step = 0; step <= 20; step++)
            {
                var c = Blend(line, toward, step * 0.05);
                if (backgrounds.All(b => Contrast(c, b) >= needed)) return c;
            }
        return Readable(line, backgrounds);
    }

    internal static Color Readable(Color ink, params Color[] backgrounds)
    {
        var leaning = Luminance(ink) >= Luminance(backgrounds[0]) ? Colors.White : Colors.Black;
        var c = Pushed(ink, leaning, backgrounds);
        if (Worst(c, backgrounds) >= ReadableContrast) return c;
        // Pushed all the way and still short: a background in the middle -
        // a mid grey, which white does not read on - that only the other end
        // reads on. A theme of one's own can be any colours at all (1.8.0);
        // whichever end reads better wins.
        var other = Pushed(ink, leaning == Colors.White ? Colors.Black : Colors.White, backgrounds);
        return Worst(other, backgrounds) > Worst(c, backgrounds) ? other : c;
    }

    private static Color Pushed(Color ink, Color toward, Color[] backgrounds)
    {
        var c = ink;
        for (int step = 0; step <= 20 && backgrounds.Any(b => Contrast(c, b) < ReadableContrast); step++)
            c = Blend(ink, toward, step * 0.05);
        return c;
    }

    private static double Worst(Color ink, Color[] backgrounds) => backgrounds.Min(b => Contrast(ink, b));

    // ── Remembering the choice ──────────────────────────────────────────

    private static string? LoadName()
    {
        try { return File.Exists(FilePath) ? JsonConvert.DeserializeObject<string>(File.ReadAllText(FilePath)) : null; }
        catch { return null; }
    }

    private static void SaveName(string name)
    {
        // The tests switch themes and put back the one they started with, which
        // under the harness is the default rather than the person's own - so
        // saving would reset the theme of whoever ran them.
        if (TestMode.Active) return;
        try
        {
            var dir = Path.GetDirectoryName(FilePath)!;
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(FilePath, JsonConvert.SerializeObject(name));
        }
        catch { /* best-effort, same as RecentFilesService */ }
    }
}
