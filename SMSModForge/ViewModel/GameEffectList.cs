using System;
using System.Collections.Generic;
using System.Linq;
using SMSModForge.Localization;
using SMSModForge.Model;
using FX = SMSModForge.Shared.Effects;

namespace SMSModForge.ViewModel;

/// <summary>One of the game's effects in the FX tab's list.</summary>
public sealed class GameEffectRow : GameRow
{
    internal GameEffectRow(string templateId, string path, string name, string where) : base(templateId, path, name, where) { }

    /// <summary>What an effect that changes it has as its template.</summary>
    public string TemplateId => Id;

    /// <summary>The pack's effect that changes it, or null.</summary>
    public EffectViewModel? Change => ChangeRecord as EffectViewModel;
}

/// <summary>
/// The game's own effects in the FX tab (2.0.0, Arco's visual round 2: "Is the tab also capable of editing vanilla effects?
/// If not, please make it so"), under the pack's, as Scenes and Dialogues have the game's under theirs: every one by the
/// place it is in (<see cref="GameList{TRow,TRecord}"/>). One the pack does not change plays in the pane beside the list.
/// </summary>
public sealed class GameEffectList : GameList<GameEffectRow, EffectViewModel>
{
    /// <param name="effects">The pack's effects.</param>
    /// <param name="goTo">Picks one of them.</param>
    /// <param name="change">Makes the pack's effect that changes a row's.</param>
    /// <param name="showing">A row's card is about to take the pane: the pack's list lets go.</param>
    public GameEffectList(Func<IEnumerable<EffectViewModel>> effects, Action<EffectViewModel> goTo, Action<GameEffectRow> change, Action showing)
        : base(effects, goTo, change, showing) { }

    protected override IEnumerable<GameEffectRow> MakeRows() => Known().Select(k => new GameEffectRow(k.Id, k.Path, k.Name, k.Where));
    protected override string? IdChangedBy(EffectViewModel effect) => effect.ChangesGame ? effect.Model.Template : null;
    protected override string NameOf(EffectViewModel effect) => effect.Display;
    protected override string HeadingKey => "fx.game.heading";

    // ── The rows ───────────────────────────────────────────────────────────────────────────────

    private static string? _madeIn;
    private static IReadOnlyList<(string Id, string Path, string Name, string Where)> _known = Array.Empty<(string, string, string, string)>();

    /// <summary>The row of the game's effect a template changes, or null when it is none of the game's.</summary>
    public static (string Name, string Where, string Path)? Describe(string? templateId)
    {
        foreach (var k in Known())
            if (k.Id == templateId) return (k.Name, k.Where, k.Path);
        return null;
    }

    private static IReadOnlyList<(string Id, string Path, string Name, string Where)> Known()
    {
        // Their words are the editor's: another language makes them again.
        if (_madeIn == Loc.T("fx.game.heading") && _known.Count > 0) return _known;
        var all = new List<(string Id, string Path, string Name, int Order, string Where)>();
        foreach (var t in FX.Catalog)
            if (t.CanChangeGames && t.Kind != FX.Kind.Particles)
                all.Add((t.Id, t.GamePath, Loc.T("fx.template." + t.Name), 0, Loc.T("fx.game.where.screen")));
        foreach (var e in VanillaEffects.All)
        {
            var (order, where) = PlaceOf(e.Path);
            var template = FX.Find(e.TemplateId);
            string name = template is { IsGames: false } ? Loc.T("fx.template." + template.Name) : Loc.T("fx.game.word." + e.Word);
            all.Add((e.TemplateId, e.Path, name, order, where));
        }
        var made = new List<(string, string, string, string)>();
        foreach (var place in all.GroupBy(a => (a.Order, a.Where)).OrderBy(g => g.Key.Order).ThenBy(g => g.Key.Where, StringComparer.CurrentCultureIgnoreCase))
        {
            var count = place.GroupBy(a => a.Name).ToDictionary(g => g.Key, g => g.Count());
            var nth = new Dictionary<string, int>();
            foreach (var a in place.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                int n = nth[a.Name] = nth.GetValueOrDefault(a.Name) + 1;
                made.Add((a.Id, a.Path, count[a.Name] > 1 ? a.Name + " " + n : a.Name, a.Where));
            }
        }
        _madeIn = Loc.T("fx.game.heading");
        return _known = made;
    }

    /// <summary>The places of the game that are not one of its levels, by what their path starts with, and the text key
    /// (fx.game.where.*) of each. The screen's first, then the weather, the levels, the characters, the minigames.</summary>
    private static readonly (string Root, int Order, string Key)[] Places =
    {
        ("6_Effects", 0, "screen"), ("9_MainCanvas", 0, "screen"), ("Gift_Effect", 0, "screen"), ("Sprite_Overlay", 0, "screen"),
        ("X_Movies", 0, "movies"),
        ("Weather_System_Outside", 1, "weatherOutside"), ("Weather_System_Inside", 1, "weatherInside"), ("Weather_System_Driving", 1, "weatherDriving"),
        ("4_Bust_Effects", 3, "characterEffects"),
        // English on purpose: where the game's scene keeps it.
        ("16_Minigames", 4, "hitIt"), ("Avoid it", 4, "avoidIt"), ("Barista_Game", 4, "barista"), ("Camcorder_Minigame", 4, "camcorder"),
        ("Dishwashing_Minigame", 4, "dishwashing"), ("Ghost_Minigame", 4, "ghost"), ("MilkingMinigame", 4, "milking"),
        ("Racing_Minigame", 4, "racing"), ("Sword_Minigame", 4, "sword"), ("Tabletop_Minigame", 4, "tabletop"),
        ("Upgrade_Motorbike", 4, "motorbike"), ("WindowCleaning_Minigame", 4, "windowCleaning"),
    };

    private static readonly string[] Seasons = { "Spring", "Summer", "Autumn", "Winter" };
    private const string SeasonPrefix = "Map_Variation_";

    internal static (int Order, string Where) PlaceOf(string path)
    {
        var parts = path.Split('/');
        if (parts[0] == "5_Levels" && parts.Length > 1)
        {
            string level = VanillaPlaces.FindByGoName(parts[1])?.DisplayName ?? parts[1];
            string? season = parts.FirstOrDefault(p => p.StartsWith(SeasonPrefix, StringComparison.Ordinal))?.Substring(SeasonPrefix.Length);
            return (2, season != null && Seasons.Contains(season)
                ? Loc.F("fx.game.where.season", "place", level, "season", Loc.T("fx.game.season." + season.ToLowerInvariant())) : level);
        }
        if (parts[0] == "2_Bust_Manager" && parts.Length > 1)
            return (3, VanillaBusts.FindByGoName(parts[1])?.Character ?? parts[1]);
        foreach (var (root, order, key) in Places)
            if (root == parts[0]) return (order, Loc.T("fx.game.where." + key));
        return (5, parts[0]);
    }

    /// <summary>Every text key built from a name here, for the check that every text in the English file is shown.</summary>
    public static IEnumerable<string> ComposedTextKeys()
        => Places.Select(p => "fx.game.where." + p.Key).Concat(Seasons.Select(s => "fx.game.season." + s.ToLowerInvariant()))
            .Concat(VanillaEffects.All.Select(e => "fx.game.word." + e.Word)).Distinct();

    // ── The one picked ─────────────────────────────────────────────────────────────────────────

    protected override void CardIs(GameEffectRow? row)
        => Shown = row == null ? null : new EffectDef { Template = row.TemplateId, ChangesGame = true };

    protected override void CardChanged()
    {
        base.CardChanged();
        OnPropertyChanged(nameof(Shown));
        OnPropertyChanged(nameof(DrawsNothing));
    }

    /// <summary>What the card's preview plays: the game's effect as it is. In no pack.</summary>
    public EffectDef? Shown { get; private set; }

    /// <summary>The preview has nothing to play for it by itself (it shows only as something moves, or it is a mesh).</summary>
    public bool DrawsNothing => Selected != null && Silent.Contains(Selected.Path);

    /// <summary>The ones that emit only as the game moves them or at its own say-so, measured over the first seconds of
    /// each (GameEffectListTests holds this list to what the preview draws).</summary>
    // English on purpose: where the game's scene keeps them.
    internal static readonly HashSet<string> Silent = new(StringComparer.Ordinal)
    {
        "16_Minigames/Hit_it/Ball/Particle System (1)", "16_Minigames/Hit_it/Hit", "16_Minigames/Hit_it/Miss",
        "9_MainCanvas/OtherHud/Mood_Indicator/Mood_Particle",
        "Avoid it/Core/dancecursor/Particle System (1)", "Racing_Minigame/CFXR4 Wind Trails",
    };
}
