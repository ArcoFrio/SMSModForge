using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace SMSModForge.View;

/// <summary>
/// An optional field behind a tick (2.0.0, Arco's visual round, G5: "Every field that is optional shows only when a
/// tick/toggle is on, so we're not cluttering the UI with empty fields" - and compact: the field BESIDE the tick, not
/// under it).
/// <para/>
/// The tick is the field's label: a CheckBox with <see cref="ValueProperty"/> bound to what the field edits, and the
/// field (and anything that goes with it, an Edit button, a note) marked <see cref="ShownByProperty"/> with the tick.
/// The tick is on while the field has something in it; ticking it shows the field, empty, to be filled; taking it off
/// empties the field - the value goes back to nothing, which is what an optional field left empty always meant - and
/// hides it. A field ticked open stays open from record to record, as a fold does, until it is taken off: it closed on
/// the next record at first, and an undo that went to another record and back (an Add undone) closed it under the
/// person who had opened it - the walk over every control found it.
/// <para/>
/// Nothing here is the pack's: the tick shows what the value is. The one write is the emptying, through the field's
/// own binding, so it is a step like any edit.
/// </summary>
public static class Optional
{
    /// <summary>On the tick: the value the field edits (bound two-way). Empty is null, blank text or an empty list.</summary>
    public static readonly DependencyProperty ValueProperty = DependencyProperty.RegisterAttached(
        "Value", typeof(object), typeof(Optional),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnValueChanged));

    public static object? GetValue(DependencyObject d) => d.GetValue(ValueProperty);
    public static void SetValue(DependencyObject d, object? value) => d.SetValue(ValueProperty, value);

    /// <summary>On the field, and on whatever goes with it: the tick that shows it.</summary>
    public static readonly DependencyProperty ShownByProperty = DependencyProperty.RegisterAttached(
        "ShownBy", typeof(ToggleButton), typeof(Optional), new PropertyMetadata(null, OnShownByChanged));

    public static ToggleButton? GetShownBy(DependencyObject d) => (ToggleButton?)d.GetValue(ShownByProperty);
    public static void SetShownBy(DependencyObject d, ToggleButton? value) => d.SetValue(ShownByProperty, value);

    private static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached(
        "State", typeof(State), typeof(Optional), new PropertyMetadata(null));

    /// <summary>What a tick keeps: the elements it shows, whether it was ticked open with nothing in it yet.</summary>
    private sealed class State
    {
        public readonly List<WeakReference<UIElement>> Shown = new();
        public bool HeldOpen;
        public bool Setting;
    }

    private static State StateOf(ToggleButton tick)
    {
        if (tick.GetValue(StateProperty) is State s) return s;
        s = new State();
        tick.SetValue(StateProperty, s);
        tick.Checked += (_, _) => Ticked(tick, true);
        tick.Unchecked += (_, _) => Ticked(tick, false);
        tick.DataContextChanged += (_, _) => Sync(tick);
        tick.Loaded += (_, _) => Sync(tick);
        return s;
    }

    /// <summary>Whether a value counts as filled in.</summary>
    public static bool HasSomething(object? value) => value switch
    {
        null => false,
        string s => !string.IsNullOrWhiteSpace(s),
        ICollection c => c.Count > 0,
        _ => true,
    };

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ToggleButton tick) { StateOf(tick); Sync(tick); }
    }

    private static void OnShownByChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement field || e.NewValue is not ToggleButton tick) return;
        var state = StateOf(tick);
        state.Shown.RemoveAll(w => !w.TryGetTarget(out var t) || ReferenceEquals(t, field));
        state.Shown.Add(new WeakReference<UIElement>(field));
        Sync(tick);
    }

    /// <summary>Whether the tick is on: something is in the field, or it was ticked open.</summary>
    public static bool IsOpen(ToggleButton tick)
        => HasSomething(tick.GetValue(ValueProperty)) || (tick.GetValue(StateProperty) as State)?.HeldOpen == true;

    /// <summary>The tick and what it shows, in step with the value.</summary>
    private static void Sync(ToggleButton tick)
    {
        var state = StateOf(tick);
        bool open = IsOpen(tick);
        if (tick.IsChecked != open)
        {
            state.Setting = true;
            try { tick.SetCurrentValue(ToggleButton.IsCheckedProperty, open); }
            finally { state.Setting = false; }
        }
        foreach (var w in state.Shown.ToList())
        {
            if (!w.TryGetTarget(out var shown)) { state.Shown.Remove(w); continue; }
            shown.SetCurrentValue(UIElement.VisibilityProperty, open ? Visibility.Visible : Visibility.Collapsed);
        }
    }

    /// <summary>A person ticked it or took it off.</summary>
    private static void Ticked(ToggleButton tick, bool on)
    {
        var state = StateOf(tick);
        if (state.Setting) return;
        if (on)
        {
            state.HeldOpen = true;
            Sync(tick);
            // Straight into the field, as a person who ticks it is about to fill it in.
            if (tick.IsKeyboardFocusWithin || tick.IsMouseOver)
                tick.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => FocusField(tick)));
            return;
        }
        state.HeldOpen = false;
        object? was = tick.GetValue(ValueProperty);
        if (HasSomething(was))
        {
            // Emptied through the field's own binding: a step like any edit.
            object? empty = was is string ? "" : null;
            tick.SetCurrentValue(ValueProperty, empty);
        }
        Sync(tick);
    }

    private static void FocusField(ToggleButton tick)
    {
        foreach (var w in StateOf(tick).Shown)
            if (w.TryGetTarget(out var shown) && shown.IsVisible && FirstBox(shown) is { } box)
            {
                box.Focus();
                return;
            }
    }

    private static Control? FirstBox(DependencyObject root)
    {
        if (root is TextBox or ComboBox) return (Control)root;
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
            if (FirstBox(System.Windows.Media.VisualTreeHelper.GetChild(root, i)) is { } found) return found;
        return null;
    }

    /// <summary>
    /// The field shown if a tick hides it, ticked open as a person would: for whatever has to point at it - a
    /// tutorial's step, an issue's link. True when it was hidden behind one.
    /// </summary>
    public static bool Reveal(DependencyObject field)
    {
        for (DependencyObject? at = field; at != null; at = System.Windows.Media.VisualTreeHelper.GetParent(at) ?? LogicalTreeHelper.GetParent(at))
        {
            if (GetShownBy(at) is not { } tick || IsOpen(tick)) continue;
            Open(tick);
            return true;
        }
        return false;
    }

    /// <summary>The tick ticked open: what a click on it does.</summary>
    public static void Open(ToggleButton tick)
    {
        StateOf(tick).HeldOpen = true;
        Sync(tick);
    }
}
