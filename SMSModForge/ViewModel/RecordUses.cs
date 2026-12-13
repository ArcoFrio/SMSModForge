using System;
using System.Collections.Generic;
using System.Linq;
using SMSModForge.Localization;
using SMSModForge.Model;
using SMSModForge.Services;

namespace SMSModForge.ViewModel;

/// <summary>
/// "Where it's used" at the foot of a tab's record (Arco's visual round 2: "could we look through each of the tabs
/// and see if we can add more hotlinks everywhere? They should always show on the bottom to not be too intrusive"):
/// every line, rule, place, button and screen that names the record picked, each a link to go there. What a rename of
/// the record would change (<see cref="ReferenceRenamer.UsesOf"/>), so the list and a rename never disagree.
/// <para/>
/// Read again when the tab is opened and when another record is picked: never more than one tab change behind the
/// pack, as the Music and Variables tabs' lists are.
/// </summary>
public sealed class RecordUsesBox : ObservableObject
{
    public RecordUsesBox(RefKind kind) => Kind = kind;

    public RefKind Kind { get; }

    public IReadOnlyList<RecordUseRow> Rows { get; private set; } = Array.Empty<RecordUseRow>();

    public string Heading => Loc.P("recordUses.heading", Rows.Count);

    public bool None => Rows.Count == 0;

    /// <summary>What uses <paramref name="key"/> in <paramref name="pack"/>; nothing when no record is picked.</summary>
    public void Refresh(ModPack? pack, string? key)
    {
        Rows = string.IsNullOrEmpty(key)
            ? Array.Empty<RecordUseRow>()
            : ReferenceRenamer.UsesOf(pack, Kind, key).Select(s => new RecordUseRow(s)).ToList();
        OnPropertyChanged(nameof(Rows));
        OnPropertyChanged(nameof(Heading));
        OnPropertyChanged(nameof(None));
    }

    /// <summary>A list read again is not an edit.</summary>
    protected override bool TouchesPack(string? name) => false;
}

/// <summary>One place that uses a record: where, in words, and whether the editor can go there.</summary>
public sealed class RecordUseRow
{
    public RecordUseRow(PackWalk.Spot spot) => Spot = spot;

    public PackWalk.Spot Spot { get; }

    public string Where => Spot.Where;

    /// <summary>Somewhere that is one record - not "elsewhere in the pack".</summary>
    public bool CanGo => Spot.Path.Length > 0;
}
