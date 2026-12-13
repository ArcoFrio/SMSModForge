using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using SMSModForge.Localization;

namespace SMSModForge.ViewModel;

/// <summary>
/// One of a list's filters beside its search (2.0.0, Arco's visual round: "Filters beside every tab's search ...
/// extra nice looking filters. Dialogues: filter by person in the dialogue, the choice showing the characters' little
/// bust icons"): what the list's records are told apart by - who speaks in a dialogue, a variable's type - and a
/// choice for each value the list's records have. Choosing some shows only the records with one of them; choosing in
/// two filters shows the records with one of each.
/// <para/>
/// The choices are what the records have now, worked out when the list's filters are opened
/// (<see cref="Refresh"/>), so there is never a choice that would show nothing; a chosen one stays while it is chosen.
/// </summary>
public sealed class FilterFacet : ObservableObject
{
    private readonly string _titleKey;
    private readonly Func<object, IEnumerable<string>> _valuesOf;
    private readonly Func<string, string> _labelOf;
    private readonly IReadOnlyList<string>? _order;

    /// <param name="titleKey">The language key of its heading ("Who speaks").</param>
    /// <param name="valuesOf">The values a record has for it: a dialogue's speakers, a variable's one type.</param>
    /// <param name="labelOf">How a value is shown.</param>
    /// <param name="order">The values' order where it is not their names' (an enum's); by name otherwise.</param>
    /// <param name="faces">The values are speakers: each choice shows their face, as the Actor picker does.</param>
    public FilterFacet(string titleKey, Func<object, IEnumerable<string>> valuesOf, Func<string, string> labelOf,
                       IReadOnlyList<string>? order = null, bool faces = false)
    {
        _titleKey = titleKey;
        _valuesOf = valuesOf;
        _labelOf = labelOf;
        _order = order;
        ShowsFaces = faces;
    }

    /// <summary>A record's one value, for the filters whose records have exactly one.</summary>
    public static Func<object, IEnumerable<string>> One(Func<object, string?> valueOf)
        => record => valueOf(record) is { Length: > 0 } v ? new[] { v } : Array.Empty<string>();

    public string Title => Loc.T(_titleKey);

    /// <summary>The choices show the speakers' faces (<see cref="View.Controls.ActorFaces"/>).</summary>
    public bool ShowsFaces { get; }

    /// <summary>A choice for every value the list's records have, and any chosen one besides.</summary>
    public ObservableCollection<FilterOption> Options { get; } = new();

    /// <summary>Told when a choice is made or taken back.</summary>
    internal event Action? Changed;

    public bool AnyOn => Options.Any(o => o.IsOn);

    internal IEnumerable<string> ValuesOf(object record)
    {
        try { return (_valuesOf(record) ?? Enumerable.Empty<string>()).ToList(); }
        catch (Exception e) when (e is InvalidCastException or NullReferenceException or ArgumentException)
        {
            return Enumerable.Empty<string>();   // a record half made: none of the values
        }
    }

    /// <summary>Whether a record has one of the chosen values; every record while none is chosen.</summary>
    internal bool Passes(object record)
    {
        var on = Options.Where(o => o.IsOn).Select(o => o.Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return on.Count == 0 || ValuesOf(record).Any(on.Contains);
    }

    /// <summary>The choices again from <paramref name="records"/>: one per value, with how many records have it.</summary>
    internal void Refresh(IEnumerable<object> records)
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var record in records)
            foreach (var value in ValuesOf(record).Distinct(StringComparer.OrdinalIgnoreCase))
                counts[value] = counts.TryGetValue(value, out int n) ? n + 1 : 1;
        foreach (var kept in Options.Where(o => o.IsOn))
            counts.TryAdd(kept.Value, 0);

        IEnumerable<string> values = counts.Keys;
        values = _order != null
            ? values.OrderBy(v => Place(_order, v)).ThenBy(_labelOf, StringComparer.CurrentCultureIgnoreCase)
            : values.OrderBy(_labelOf, StringComparer.CurrentCultureIgnoreCase);

        var was = Options.ToDictionary(o => o.Value, StringComparer.OrdinalIgnoreCase);
        var now = new List<FilterOption>();
        foreach (var value in values)
        {
            if (!was.TryGetValue(value, out var option)) option = new FilterOption(this, value);
            option.Label = _labelOf(value);
            option.Count = counts[value];
            now.Add(option);
        }
        // In place where nothing changed: a choice under the mouse is not made again.
        if (!now.SequenceEqual(Options))
        {
            Options.Clear();
            foreach (var o in now) Options.Add(o);
        }
        OnPropertyChanged(nameof(Title));
    }

    private static int Place(IReadOnlyList<string> order, string value)
    {
        for (int i = 0; i < order.Count; i++)
            if (string.Equals(order[i], value, StringComparison.OrdinalIgnoreCase)) return i;
        return int.MaxValue;
    }

    internal void OptionChanged()
    {
        OnPropertyChanged(nameof(AnyOn));
        Changed?.Invoke();
    }

    /// <summary>Every choice taken back, without telling the list (it is clearing itself).</summary>
    internal void ClearQuietly()
    {
        foreach (var o in Options.Where(o => o.IsOn).ToList()) o.SetQuietly(false);
        OnPropertyChanged(nameof(AnyOn));
    }
}

/// <summary>A value a list can be narrowed to: its words, how many records have it, whether it is chosen.</summary>
public sealed class FilterOption : ObservableObject
{
    internal FilterOption(FilterFacet facet, string value)
    {
        Facet = facet;
        Value = value;
        TakeBackCommand = new RelayCommand(() => IsOn = false);
    }

    public FilterFacet Facet { get; }
    public string Value { get; }

    /// <summary>Its ✕ under the search box.</summary>
    public RelayCommand TakeBackCommand { get; }

    private string _label = "";
    public string Label { get => _label; internal set { if (_label == value) return; _label = value; OnPropertyChanged(); } }

    private int _count;
    public int Count { get => _count; internal set { if (_count == value) return; _count = value; OnPropertyChanged(); } }

    private bool _isOn;
    public bool IsOn
    {
        get => _isOn;
        set
        {
            if (_isOn == value) return;
            _isOn = value;
            OnPropertyChanged();
            Facet.OptionChanged();
        }
    }

    internal void SetQuietly(bool on)
    {
        if (_isOn == on) return;
        _isOn = on;
        OnPropertyChanged(nameof(IsOn));
    }
}
