using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SMSModForge.ViewModel;

namespace SMSModForge.View.Controls;

/// <summary>
/// The sentence over an action's or a condition's row (2.0.0): what the row says it does, its values standing out
/// (<see cref="IFoldingRow.Sentence"/>). Said again when anything in the row changes, and when the page is shown again -
/// a character renamed on another tab has its new name here.
/// </summary>
public sealed class RowSentence : TextBlock
{
    private bool _waiting;

    public RowSentence()
    {
        TextWrapping = TextWrapping.Wrap;
        FontWeight = FontWeights.Normal;   // Classic's folds are named in heavy letters: only the values are here
        // One height for every line. EX's font gives a line with heavier words in it 14.4 px or 16.6, the same sentence
        // one or the other from one layout to the next: the page under it moved by itself.
        LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        LineHeight = LineFor(FontSize);
        DataContextChanged += (_, e) =>
        {
            // Weakly: a row's template is made again far more often than the row is.
            if (e.OldValue is INotifyPropertyChanged was) PropertyChangedEventManager.RemoveHandler(was, OnRowChanged, "");
            if (e.NewValue is INotifyPropertyChanged now) PropertyChangedEventManager.AddHandler(now, OnRowChanged, "");
            Say();
        };
        IsVisibleChanged += (_, e) => { if ((bool)e.NewValue) Say(); };
    }

    private static double LineFor(double fontSize) => Math.Ceiling(fontSize * 4 / 3);

    static RowSentence() => FontSizeProperty.OverrideMetadata(typeof(RowSentence), new FrameworkPropertyMetadata(SystemFonts.MessageFontSize,
        FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender,
        (d, e) => ((RowSentence)d).LineHeight = LineFor((double)e.NewValue)));

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        // One edit says several things changed: the sentence is said once, after them.
        if (_waiting || e.PropertyName == nameof(IFoldingRow.IsOpen)) return;
        _waiting = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => { _waiting = false; Say(); }));
    }

    private string _said = "";

    private void Say()
    {
        string sentence = (DataContext as IFoldingRow)?.Sentence ?? "";
        if (sentence == _said) return;
        _said = sentence;
        Inlines.Clear();
        int at = 0;
        while (at < sentence.Length)
        {
            int open = sentence.IndexOf(RowSentences.Open, at);
            if (open < 0) open = sentence.Length;
            if (open > at) Inlines.Add(new Run(sentence.Substring(at, open - at)));
            if (open == sentence.Length) break;
            int close = sentence.IndexOf(RowSentences.Close, open);
            if (close < 0) close = sentence.Length;
            var value = new Run(sentence.Substring(open + 1, close - open - 1)) { FontWeight = FontWeights.SemiBold };
            value.SetResourceReference(TextElement.ForegroundProperty, "Theme.Heading");
            Inlines.Add(value);
            at = close + 1;
        }
    }
}

/// <summary>
/// On the fold an action's or a condition's row is in: with Shift held, folding or unfolding it does the same to every
/// row of its list.
/// </summary>
public static class RowFold
{
    public static readonly DependencyProperty WholeListProperty = DependencyProperty.RegisterAttached(
        "WholeList", typeof(bool), typeof(RowFold), new PropertyMetadata(false, (d, e) =>
        {
            if (d is not Expander fold || !(bool)e.NewValue) return;
            fold.Expanded += OnFolded;
            fold.Collapsed += OnFolded;
        }));
    public static void SetWholeList(DependencyObject d, bool value) => d.SetValue(WholeListProperty, value);
    public static bool GetWholeList(DependencyObject d) => (bool)d.GetValue(WholeListProperty);

    private static void OnFolded(object sender, RoutedEventArgs e)
    {
        // A fold inside this one says so too, and Windows' own bubbling brings it here.
        if (!ReferenceEquals(e.OriginalSource, sender) || (Keyboard.Modifiers & ModifierKeys.Shift) == 0) return;
        FoldListOf((Expander)sender);
    }

    /// <summary>Every row of the list <paramref name="fold"/>'s row is in, as that one is.</summary>
    internal static void FoldListOf(Expander fold)
    {
        if (fold.DataContext is not IFoldingRow row) return;
        for (DependencyObject? at = fold; at != null; at = VisualTreeHelper.GetParent(at))
        {
            if (at is not ItemsControl list || list.Items.IndexOf(row) < 0) continue;
            foreach (object item in list.Items) if (item is IFoldingRow other) other.IsOpen = row.IsOpen;
            return;
        }
    }

    /// <summary>Opens whatever <paramref name="target"/> is folded away in, for what is about to show it.</summary>
    internal static void Open(DependencyObject target)
    {
        if (target is FrameworkElement { DataContext: IFoldingRow own }) own.IsOpen = true;
        for (DependencyObject? at = target; at != null; at = VisualTreeHelper.GetParent(at))
            if (at is Expander { IsExpanded: false } fold) fold.SetCurrentValue(Expander.IsExpandedProperty, true);
    }
}
