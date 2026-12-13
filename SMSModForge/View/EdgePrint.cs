using System;
using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace SMSModForge.View;

/// <summary>
/// Every number is edge print (2.0.0, the light table): a box that holds a number - a slider's value, a position, a
/// sorting order, a chance - is printed as film's edge is, in the theme's edge print and its mono face, so numbers
/// read apart from words at a glance and line up digit under digit.
/// <para/>
/// Found by itself rather than marked box by box: the editor's boxes for numbers are written by hand all over the
/// window. A box is one when it is marked as taking a number (<see cref="KnownValue.NumberProperty"/>), or when what
/// it shows is a number in the record: its text bound to a property of a numeric type. <see cref="IsNumberProperty"/>
/// says so, and the text box's style prints it - a style's trigger, so a field shown in red as wrong
/// (<see cref="KnownValue"/>, a local value) still is.
/// </summary>
public static class EdgePrint
{
    /// <summary>Look whether the box holds a number (set on every text box by its style).</summary>
    public static readonly DependencyProperty AutoProperty = DependencyProperty.RegisterAttached(
        "Auto", typeof(bool), typeof(EdgePrint), new PropertyMetadata(false, OnAuto));
    public static void SetAuto(DependencyObject o, bool value) => o.SetValue(AutoProperty, value);
    public static bool GetAuto(DependencyObject o) => (bool)o.GetValue(AutoProperty);

    /// <summary>Whether the box holds a number, so is printed as one.</summary>
    public static readonly DependencyProperty IsNumberProperty = DependencyProperty.RegisterAttached(
        "IsNumber", typeof(bool), typeof(EdgePrint), new PropertyMetadata(false));
    public static void SetIsNumber(DependencyObject o, bool value) => o.SetValue(IsNumberProperty, value);
    public static bool GetIsNumber(DependencyObject o) => (bool)o.GetValue(IsNumberProperty);

    private static void OnAuto(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox box || e.NewValue is not true) return;
        box.Loaded += (_, _) => Look(box);
        // Another record in the same box is the same property; a box whose record came after it was shown is not.
        box.DataContextChanged += (_, _) => { if (!GetIsNumber(box) && box.IsLoaded) Look(box); };
    }

    private static void Look(TextBox box)
    {
        bool number = KnownValue.GetNumber(box) != null || BoundToNumber(box);
        if (number != GetIsNumber(box)) SetIsNumber(box, number);
    }

    private static readonly ConcurrentDictionary<(Type, string), bool> Numeric = new();

    private static bool BoundToNumber(TextBox box)
    {
        var bound = BindingOperations.GetBindingExpression(box, TextBox.TextProperty);
        if (bound?.ResolvedSource is not { } source || string.IsNullOrEmpty(bound.ResolvedSourcePropertyName)) return false;
        return Numeric.GetOrAdd((source.GetType(), bound.ResolvedSourcePropertyName), key =>
        {
            Type? type;
            try { type = key.Item1.GetProperty(key.Item2)?.PropertyType; }
            catch (System.Reflection.AmbiguousMatchException) { return false; }   // a property hidden by another of its name
            if (type == null) return false;
            type = Nullable.GetUnderlyingType(type) ?? type;
            return type == typeof(int) || type == typeof(double) || type == typeof(float) || type == typeof(decimal)
                || type == typeof(long) || type == typeof(short) || type == typeof(uint) || type == typeof(byte);
        });
    }
}
