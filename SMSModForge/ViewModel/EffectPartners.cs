using System;
using System.Collections.Generic;
using System.Linq;
using SMSModForge.Model;

namespace SMSModForge.ViewModel;

/// <summary>
/// "Plays together with", in the FX tab's record (2.0.0, Arco's visual round 2: "Can we add a way to combine 2 VFX
/// records so they play together everywhere that references them?"): the effects that share the picked one's word
/// (<see cref="EffectDef.Together"/>), and those that could join them.
/// <para/>
/// A word they share, rather than names written in one another: it goes both ways by itself, and an effect renamed or
/// deleted leaves nothing behind that points at it.
/// </summary>
public sealed class EffectPartners : ObservableObject
{
    private readonly Func<IEnumerable<EffectViewModel>> _effects;

    public EffectPartners(Func<IEnumerable<EffectViewModel>> effects) => _effects = effects;

    /// <summary>The effect whose record is open.</summary>
    public EffectViewModel? Of { get; private set; }

    public IReadOnlyList<EffectPartnerRow> Rows { get; private set; } = Array.Empty<EffectPartnerRow>();

    /// <summary>The pack's other effects, by name: not those that change the game's, which the game plays.</summary>
    public IReadOnlyList<EffectViewModel> Options { get; private set; } = Array.Empty<EffectViewModel>();

    public bool Any => Rows.Count > 0;
    /// <summary>Who they are, in a word: what the box shows of the pack (View.StepMark).</summary>
    public string Names => string.Join("|", Rows.Select(r => r.Effect.Key));
    public bool CanAdd => Options.Count > 0;
    /// <summary>Nothing to play it with: the pack has no other effect.</summary>
    public bool Alone => !Any && !CanAdd;

    private bool _inPreview = true;
    /// <summary>The preview plays them with it: the author's look at it, nothing of the pack's.</summary>
    public bool InPreview
    {
        get => _inPreview;
        set { _inPreview = value; OnPropertyChanged(); Show(); }
    }

    /// <summary>What the preview plays with it. The same list while nothing in it changed: a new one starts the preview again.</summary>
    public IReadOnlyList<EffectDef> Shown { get; private set; } = Array.Empty<EffectDef>();

    /// <summary>The box's list: picking one adds it, and the box is empty again.</summary>
    public EffectViewModel? Add
    {
        get => null;
        set
        {
            if (value != null && Of != null) { Join(_effects(), Of, value); Refresh(Of); }
            OnPropertyChanged();
        }
    }

    public void Refresh(EffectViewModel? of)
    {
        Of = of;
        var others = of == null || of.ChangesGame ? new List<EffectViewModel>()
            : _effects().Where(e => !ReferenceEquals(e, of) && !e.ChangesGame)
                        .OrderBy(e => e.Display, StringComparer.CurrentCultureIgnoreCase).ToList();
        var with = others.Where(e => of!.Together != null && e.Together == of.Together).ToList();
        if (!with.SequenceEqual(Rows.Select(r => r.Effect)))
        {
            Rows = with.Select(e => new EffectPartnerRow(e, this)).ToList();
            OnPropertyChanged(nameof(Rows));
            OnPropertyChanged(nameof(Any));
            OnPropertyChanged(nameof(Names));
        }
        var options = others.Except(with).ToList();
        if (!options.SequenceEqual(Options)) { Options = options; OnPropertyChanged(nameof(Options)); }
        OnPropertyChanged(nameof(CanAdd));
        OnPropertyChanged(nameof(Alone));
        Show();
    }

    private void Show()
    {
        var shown = _inPreview ? Rows.Select(r => r.Effect.Model).ToList() : new List<EffectDef>();
        if (shown.SequenceEqual(Shown)) return;
        Shown = shown;
        OnPropertyChanged(nameof(Shown));
    }

    internal void Remove(EffectViewModel gone)
    {
        Part(_effects(), gone);
        Refresh(Of);
    }

    /// <summary>The two play together, with every effect either of them already played with.</summary>
    internal static void Join(IEnumerable<EffectViewModel> effects, EffectViewModel a, EffectViewModel b)
    {
        var all = effects.ToList();
        string word = a.Together ?? b.Together ?? Unused(all);
        string? other = b.Together;
        foreach (var e in all)
            if (ReferenceEquals(e, a) || ReferenceEquals(e, b) || (other != null && e.Together == other)) e.Together = word;
    }

    /// <summary>It plays by itself again; so does the last one left of what it played with.</summary>
    internal static void Part(IEnumerable<EffectViewModel> effects, EffectViewModel gone)
    {
        string? word = gone.Together;
        if (word == null) return;
        gone.Together = null;
        var left = effects.Where(e => !ReferenceEquals(e, gone) && e.Together == word).ToList();
        if (left.Count == 1) left[0].Together = null;
    }

    private static string Unused(IReadOnlyCollection<EffectViewModel> all)
    {
        for (int n = 1; ; n++)
        {
            string word = "group" + n;
            if (all.All(e => e.Together != word)) return word;
        }
    }

    /// <summary>The edit is the effects' own word (<see cref="EffectViewModel.Together"/>); this only shows it.</summary>
    protected override bool TouchesPack(string? name) => false;
}

/// <summary>One of the effects the picked one plays together with: a link to it, and a button that parts them.</summary>
public sealed class EffectPartnerRow : IUnchanging
{
    public EffectPartnerRow(EffectViewModel effect, EffectPartners box)
    {
        Effect = effect;
        RemoveCommand = new RelayCommand(() => box.Remove(effect));
    }

    public EffectViewModel Effect { get; }
    public RelayCommand RemoveCommand { get; }
}
