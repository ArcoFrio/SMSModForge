using SMSModForge.Localization;
using SMSModForge.Services;

namespace SMSModForge.ViewModel;

/// <summary>One place that switches to a music track, as the Music tab lists it (2026-12-08): how, where, and
/// whether the editor can go there. The Variables tab's <see cref="VariableUseRow"/>, for music.</summary>
public sealed class MusicUseRow
{
    public MusicUseRow(MusicUses.Use use) => Use = use;

    public MusicUses.Use Use { get; }

    public string How => Use.Kind switch
    {
        MusicUses.Kind.Button => Loc.T("music.uses.button"),
        MusicUses.Kind.Wallpaper => Loc.T("music.uses.wallpaper"),
        _ => Loc.T("music.uses.switches"),
    };

    public string HowTip => Use.Kind switch
    {
        MusicUses.Kind.Button => Loc.T("music.uses.button.tip"),
        MusicUses.Kind.Wallpaper => Loc.T("music.uses.wallpaper.tip"),
        _ => Loc.T("music.uses.switches.tip"),
    };

    public string Where => Use.Where;

    /// <summary>Somewhere that is one record - not "elsewhere in the pack".</summary>
    public bool CanGo => Use.Path.Length > 0;
}
