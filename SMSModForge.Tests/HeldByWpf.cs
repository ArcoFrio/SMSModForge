using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Windows;

namespace SMSModForge.Tests;

/// <summary>
/// What WPF keeps in memory because the window bound to it and it cannot say it changed (2.1.0). Binding to a property
/// of an object that is no INotifyPropertyChanged makes WPF listen through the property's own descriptor, in a table
/// that lives as long as the program and holds the object itself: <c>ConditionClip</c> (2.0.0) held its record there,
/// the record its place, the place its preview's pictures and the window - some 90 MB for each window a test closed, until the
/// test run of 2.1.0 ran out of memory. The editor's types are asked one by one, so one that holds a window says its name;
/// most named here are small and hold nothing else, which is no fault.
/// </summary>
internal static class HeldByWpf
{
    private static readonly FieldInfo Table =
        typeof(PropertyDescriptor).GetField("_valueChangedHandlers", BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new InvalidOperationException("PropertyDescriptor keeps its listeners elsewhere in this .NET: this check sees nothing");

    private static List<PropertyDescriptor>? _descriptors;

    /// <summary>Every property of the editor's own types that has an object waiting on it, as "Type.Property".</summary>
    public static IReadOnlyList<string> Now()
    {
        _descriptors ??= typeof(MainWindow).Assembly.GetTypes()
            .Where(t => !t.IsGenericTypeDefinition && !t.IsInterface && !typeof(DependencyObject).IsAssignableFrom(t))
            .SelectMany(t => TypeDescriptor.GetProperties(t).Cast<PropertyDescriptor>()).Distinct().ToList();
        return _descriptors.Where(d => Count(d) > 0)
            .Select(d => $"{d.ComponentType.Name}.{d.Name} ({Count(d)})").Distinct().OrderBy(s => s, StringComparer.Ordinal).ToList();
    }

    private static int Count(PropertyDescriptor d)
        => (Table.GetValue(d) as ConcurrentDictionary<object, EventHandler?>)?.Count ?? 0;
}
