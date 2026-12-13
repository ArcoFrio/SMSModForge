using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using SMSModForge.Localization;

namespace SMSModForge.View.Controls;

/// <summary>
/// A field's way back to its default (2.0.0, Arco's visual round: "Default buttons on most fields that have a default
/// value, all across the app"). Put beside the field and bound to the same value: shown while the value is not the
/// default - its room kept, so nothing beside it moves - and clicked, it writes the default back through the binding,
/// as typing it would. Its tip says what the default is.
/// <code>&lt;ctl:DefaultButton Value="{Binding WetAmount}" Default="1"/&gt;</code>
/// <see cref="Default"/> is written as text ("1", "0.75", "#FFFFFF") and read as the value's own type; <c>{x:Null}</c>
/// for a field whose default is to say nothing (an NPC's own, the game's). <see cref="EmptyIsDefault"/> for text
/// whose blank already means the default.
/// </summary>
public sealed class DefaultButton : Button
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(object), typeof(DefaultButton),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((DefaultButton)d).Refresh())
        { DefaultUpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });

    public static readonly DependencyProperty DefaultProperty = DependencyProperty.Register(
        nameof(Default), typeof(string), typeof(DefaultButton), new PropertyMetadata(null, (d, _) => ((DefaultButton)d).Refresh()));

    public static readonly DependencyProperty EmptyIsDefaultProperty = DependencyProperty.Register(
        nameof(EmptyIsDefault), typeof(bool), typeof(DefaultButton), new PropertyMetadata(false, (d, _) => ((DefaultButton)d).Refresh()));

    public static readonly DependencyProperty ShownAsProperty = DependencyProperty.Register(
        nameof(ShownAs), typeof(string), typeof(DefaultButton), new PropertyMetadata(null, (d, _) => ((DefaultButton)d).Refresh()));

    /// <summary>The field's value: bind it to what the field is bound to.</summary>
    public object? Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

    /// <summary>The default, as text; null for none (the field left empty).</summary>
    public string? Default { get => (string?)GetValue(DefaultProperty); set => SetValue(DefaultProperty, value); }

    /// <summary>An empty value is the default as well (a tint left blank is white).</summary>
    public bool EmptyIsDefault { get => (bool)GetValue(EmptyIsDefaultProperty); set => SetValue(EmptyIsDefaultProperty, value); }

    /// <summary>How the tip names the default, where its text alone would not say it ("the NPC's").</summary>
    public string? ShownAs { get => (string?)GetValue(ShownAsProperty); set => SetValue(ShownAsProperty, value); }

    public DefaultButton()
    {
        SetResourceReference(StyleProperty, "DefaultButtonStyle");
        Focusable = false;
        Refresh();
    }

    /// <summary>Whether the value is the default now.</summary>
    public bool IsAtDefault => Same(Value, Default, EmptyIsDefault);

    protected override void OnClick()
    {
        base.OnClick();
        if (IsAtDefault) return;
        Value = Default == null ? null : As(Default, Value);
        BindingOperations.GetBindingExpression(this, ValueProperty)?.UpdateSource();
    }

    private void Refresh()
    {
        Visibility = IsAtDefault ? Visibility.Hidden : Visibility.Visible;
        string shown = ShownAs ?? (Default is { Length: > 0 } d ? d : "");
        ToolTip = shown.Length > 0 ? Loc.F("common.default.tip", "value", shown) : Loc.T("common.default.tipPlain");
    }

    /// <summary>The default read as the value's own type (a float field takes 1f, not "1").</summary>
    internal static object? As(string text, object? like)
    {
        var inv = CultureInfo.InvariantCulture;
        return like switch
        {
            float => float.Parse(text, NumberStyles.Float, inv),
            double => double.Parse(text, NumberStyles.Float, inv),
            int => int.Parse(text, NumberStyles.Integer, inv),
            decimal => decimal.Parse(text, NumberStyles.Float, inv),
            bool => bool.Parse(text),
            _ => text,
        };
    }

    internal static bool Same(object? value, string? @default, bool emptyIsDefault)
    {
        if (value == null || value is string { Length: 0 } || (value is string s0 && s0.Trim().Length == 0))
            return @default == null || @default.Length == 0 || emptyIsDefault;
        if (@default == null) return false;
        var inv = CultureInfo.InvariantCulture;
        switch (value)
        {
            case float or double or int or decimal or long:
                return double.TryParse(@default, NumberStyles.Float, inv, out double d)
                       && Math.Abs(Convert.ToDouble(value, inv) - d) < 1e-6;
            case bool b:
                return bool.TryParse(@default, out bool db) && b == db;
            default:
                return string.Equals(value.ToString()?.Trim(), @default.Trim(), StringComparison.OrdinalIgnoreCase);
        }
    }
}
