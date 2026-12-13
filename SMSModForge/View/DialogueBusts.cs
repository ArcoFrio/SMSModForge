using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using SMSModForge.Model;
using SMSModForge.Rendering;
using SMSModForge.ViewModel;

namespace SMSModForge.View;

/// <summary>
/// The people speaking in a dialogue, head and shoulders, behind its row in the Dialogues list (2.0.0, Arco:
/// "semi-transparent bust up previews of characters involved in dialogues ... Starting from the right hand side of
/// the button"). Whoever speaks first is at the row's right edge, the next to their left, up to <see cref="Most"/>;
/// each in the outfit they first speak in: the one their first line names, else their own. The player, a line nobody speaks
/// and a voice with no bust have none.
/// <para/>
/// A row is given its dialogue by <c>view:DialogueBusts.Of</c> (a dialogue, or a tree's leaf holding one); its
/// template fills its strip with <c>view:DialogueBusts.Picture</c>, lined up on the right. Looked at again while the
/// editor is idle after each undo step, as <see cref="PlaceArt"/> is: a speaker added, an outfit changed or a bust's
/// files written again shows on the row.
/// </summary>
public static class DialogueBusts
{
    public static readonly DependencyProperty OfProperty = DependencyProperty.RegisterAttached(
        "Of", typeof(object), typeof(DialogueBusts), new PropertyMetadata(null, OnOfChanged));

    public static object? GetOf(DependencyObject d) => d.GetValue(OfProperty);
    public static void SetOf(DependencyObject d, object? value) => d.SetValue(OfProperty, value);

    /// <summary>The row's dialogue's speakers as a brush, lined up on the right, or null (nobody, or not a dialogue).</summary>
    public static readonly DependencyProperty PictureProperty = DependencyProperty.RegisterAttached(
        "Picture", typeof(Brush), typeof(DialogueBusts), new PropertyMetadata(null));

    public static Brush? GetPicture(DependencyObject d) => (Brush?)d.GetValue(PictureProperty);
    public static void SetPicture(DependencyObject d, Brush? value) => d.SetValue(PictureProperty, value);

    /// <summary>The most busts behind one row: a crowd's later speakers are left out.</summary>
    internal const int Most = 4;

    /// <summary>How far along each bust stands from the one before it, in its own widths: a little over each other,
    /// as people standing together.</summary>
    private const double Step = 0.85;

    private static MainViewModel? _pack;

    /// <summary>Show the rows' speakers from <paramref name="vm"/>'s pack, and again after each undo step.</summary>
    public static void Watch(MainViewModel vm)
    {
        if (ReferenceEquals(_pack, vm)) return;
        if (_pack != null) _pack.Undo.StateChanged -= LookSoon;
        _pack = vm;
        vm.Undo.StateChanged += LookSoon;
        LookSoon();
    }

    private static void OnOfChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        object? record = e.NewValue is UnitLeafNode leaf ? leaf.Item : e.NewValue;
        if (record is DialogueViewModel)
        {
            var entry = Entries.GetValue(record, r => new PlaceArt.Entry(r));
            BindingOperations.SetBinding(d, PictureProperty, new Binding(nameof(PlaceArt.Entry.Picture)) { Source = entry, Mode = BindingMode.OneWay });
            if (entry.Drawn == null) LookSoon();
        }
        else BindingOperations.ClearBinding(d, PictureProperty);
    }

    private static readonly ConditionalWeakTable<object, PlaceArt.Entry> Entries = new();

    /// <summary>How many rows' busts have been put together: for tests.</summary>
    internal static int DrawnCount { get; private set; }

    /// <summary>The busts of <paramref name="dialogue"/> now, or null: for tests.</summary>
    internal static Brush? PictureOf(DialogueViewModel dialogue) => Entries.TryGetValue(dialogue, out var e) ? e.Picture : null;

    private static bool _looking;

    private static void LookSoon()
    {
        if (_looking || _pack == null) return;
        _looking = true;
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(DrawSome));
    }

    /// <summary>The rows whose speakers differ from what they show put together again, for about a hundredth of a
    /// second, then the rest at the next idle moment: cutting a bust the first time takes a few hundredths, and a
    /// long list never holds the editor up.</summary>
    private static void DrawSome()
    {
        _looking = false;
        var vm = _pack;
        if (vm == null) return;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var files = new Dictionary<string, (string Base, string? Blink)?>(StringComparer.OrdinalIgnoreCase);
        var stamps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var dialogue in vm.Dialogues.ToList())
        {
            if (!Entries.TryGetValue(dialogue, out var entry)) continue;   // no row has asked for it
            var busts = new List<(string Base, string? Blink)>();
            foreach (var (actor, outfit) in Speakers(dialogue.Model))
            {
                string key = actor + "\n" + outfit;
                if (!files.TryGetValue(key, out var found)) files[key] = found = vm.BustFilesOf(actor, outfit);
                if (found is { } f) busts.Add(f);
            }
            string what = string.Join("\n", busts.Select(b => Stamp(b.Base, stamps) + "|" + (b.Blink == null ? "" : Stamp(b.Blink, stamps))));
            if (what == entry.Drawn) continue;
            entry.Drawn = what;
            entry.Picture = Draw(busts);
            DrawnCount++;
            if (clock.ElapsedMilliseconds > 12) { LookSoon(); return; }
        }
    }

    /// <summary>A file as it is now: where it is, how long and when it was written.</summary>
    private static string Stamp(string path, Dictionary<string, string> known)
    {
        if (known.TryGetValue(path, out var stamp)) return stamp;
        var info = new FileInfo(path);
        return known[path] = info.Exists ? $"{path}:{info.Length}:{info.LastWriteTimeUtc.Ticks}" : path;
    }

    /// <summary>
    /// Who speaks in <paramref name="dialogue"/>, in the order they first do as it plays from its start (its lines no
    /// path reaches last, in the order they are kept), each with the outfit their first line names: "" when it names
    /// none, and for a variable's, which is not known until the game runs.
    /// </summary>
    internal static IReadOnlyList<(string Actor, string Outfit)> Speakers(DialogueDef dialogue)
    {
        var byId = new Dictionary<int, DialogueNodeDef>();
        foreach (var node in dialogue.Nodes) byId.TryAdd(node.Id, node);

        var order = new List<DialogueNodeDef>();
        var seen = new HashSet<int>();
        var stack = new Stack<int>();
        for (int i = dialogue.RootNodeIds.Count - 1; i >= 0; i--) stack.Push(dialogue.RootNodeIds[i]);
        while (stack.Count > 0)
        {
            int id = stack.Pop();
            if (!seen.Add(id) || !byId.TryGetValue(id, out var node)) continue;
            order.Add(node);
            for (int i = node.Children.Count - 1; i >= 0; i--) stack.Push(node.Children[i]);
        }
        order.AddRange(dialogue.Nodes.Where(n => !seen.Contains(n.Id)));

        var speakers = new List<(string Actor, string Outfit)>();
        var heard = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in order)
        {
            string actor = (node.Actor ?? "").Trim();
            if (actor.Length == 0 || !heard.Add(actor)) continue;
            string outfit = (node.Outfit ?? "").Trim();
            speakers.Add((actor, outfit.StartsWith('$') ? "" : outfit));
        }
        return speakers;
    }

    /// <summary>The busts side by side, the first speaker's at the right and in front of the one beside them; null
    /// when none has a head and shoulders to show.</summary>
    private static Brush? Draw(IReadOnlyList<(string Base, string? Blink)> speakers)
    {
        var cut = speakers.Select(s => CharacterFace.HeadAndShoulders(s.Base, s.Blink)).Where(b => b != null).Take(Most).ToList();
        if (cut.Count == 0) return null;
        double w = CharacterFace.BustWidth, h = CharacterFace.BustHeight, step = w * Step;
        double across = w + step * (cut.Count - 1);
        var group = new DrawingGroup();
        for (int i = cut.Count - 1; i >= 0; i--)
            group.Children.Add(new ImageDrawing(cut[i], new Rect(across - w - step * i, 0, w, h)));
        RenderOptions.SetBitmapScalingMode(group, BitmapScalingMode.HighQuality);
        group.Freeze();
        var brush = new DrawingBrush(group) { Stretch = Stretch.Uniform, AlignmentX = AlignmentX.Right, AlignmentY = AlignmentY.Center };
        brush.Freeze();
        return brush;
    }
}
