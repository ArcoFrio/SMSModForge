namespace SMSModForge.View.Controls;

/// <summary>
/// What is picked is drawn in full while it is (2.0.0). The preview fades what starts off, and what stands under something
/// that does, to 15%: right for the people of three groups of which the game picks one, but whoever was opened from the NPCs
/// tab to be given a picture stood there as good as invisible. A group picked shows the people in it; the rest stay faded.
/// </summary>
public sealed partial class PlacePreview
{
    /// <summary>The object or character the last drawing showed in full for being picked, or null.</summary>
    private object? _pickInFull;

    private object? Picked => (object?)_selNode ?? _selPlacement;

    private static bool Is(SceneEntry e, object picked) => ReferenceEquals(e.Node, picked) || ReferenceEquals(e.Npc, picked);

    private bool FadedByItself(SceneEntry e)
        => e.ParentInactive && DimUnderInactiveParent || !(e.Node?.StartActive ?? e.Npc?.StartActive ?? true) && DimInactive;

    /// <summary>Which rows are the picked one's, before they are drawn: it and what stands under it, when it would be faded.</summary>
    private void MarkPicked()
    {
        _pickInFull = null;
        if (AsTheGameShows || Picked is not { } picked) return;
        int depth = -1;
        foreach (var e in _scene)
        {
            if (depth >= 0 && e.Depth <= depth) return;   // past what is under it
            if (depth < 0 && Is(e, picked))
            {
                if (!FadedByItself(e)) return;
                depth = e.Depth;
                _pickInFull = picked;
            }
            e.InPicked = depth >= 0;
        }
    }

    /// <summary>How much of a row's own opacity it is drawn at: less where the game draws nothing there to begin with.</summary>
    private double Ghost(SceneEntry e, bool startsActive, double off)
        => _pickInFull != null && Is(e, _pickInFull) ? 1.0
         : e.ParentInactive && DimUnderInactiveParent && !e.InPicked ? 0.15
         : !startsActive && DimInactive ? off : 1.0;

    /// <summary>Something else is picked, or nothing: drawn again when that changes what is faded.</summary>
    private void FadeForThePick()
    {
        object? now = null;
        if (!AsTheGameShows && Picked is { } picked)
            foreach (var e in _scene)
                if (Is(e, picked)) { if (FadedByItself(e)) now = picked; break; }
        if (!ReferenceEquals(now, _pickInFull)) QueueRebuild();
    }
}
