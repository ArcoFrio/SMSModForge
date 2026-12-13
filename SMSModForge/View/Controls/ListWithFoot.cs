using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace SMSModForge.View.Controls;

/// <summary>
/// A list and its last line (2.0.0, Arco's visual round 2: buttons "as integrated with the record lists as
/// possible"): what adds to the list, in words, just after its last row - and at the list's bottom edge, always in
/// sight, once the rows fill it. The line lies over the list itself, in room the list keeps free for it at its
/// bottom, so the space under a short list is still the list's: a row can be dropped there.
/// </summary>
public sealed class ListWithFoot : Panel
{
    private NavigatorFoot? _foot;
    private Thickness? _ownPadding;
    private double _top, _left, _width;

    public ListWithFoot()
    {
        LayoutUpdated += (_, _) => { if (IsVisible && _foot != null && Place()) InvalidateArrange(); };
        // Let through by a drag (below), back as soon as the mouse is its own again.
        PreviewMouseMove += (_, _) => { if (_foot is { IsHitTestVisible: false }) _foot.IsHitTestVisible = true; };
    }

    /// <summary>The list: the one child written here.</summary>
    internal Control? List => InternalChildren.OfType<Control>().FirstOrDefault();

    internal NavigatorFoot MakeFoot(NavigatorBar head)
    {
        _foot = new NavigatorFoot { Head = head, AllowDrop = true };
        // A row dragged over the line is dragged over the list under it: at its end.
        _foot.PreviewDragOver += (_, _) => _foot.IsHitTestVisible = false;
        InternalChildren.Add(_foot);
        InvalidateMeasure();
        return _foot;
    }

    protected override Size MeasureOverride(Size available)
    {
        if (List is not { } list) return new Size();
        if (_foot != null)
        {
            _foot.Measure(new Size(available.Width, double.PositiveInfinity));
            _ownPadding ??= list.Padding;
            var own = _ownPadding.Value;
            var padding = new Thickness(own.Left, own.Top, own.Right, own.Bottom + _foot.DesiredSize.Height);
            if (list.Padding != padding) list.Padding = padding;
        }
        list.Measure(available);
        return list.DesiredSize;
    }

    protected override Size ArrangeOverride(Size final)
    {
        if (List is { } list)
        {
            list.Arrange(new Rect(final));
            if (_foot != null)
            {
                Place();
                _foot.Arrange(new Rect(_left, _top, Math.Max(0, _width), _foot.DesiredSize.Height));
            }
        }
        return final;
    }

    /// <summary>Where the line goes, by the list as it is drawn: just after the last row, at its bottom edge when the
    /// rows do not all show. True when that has changed.</summary>
    private bool Place()
    {
        if (List is not { } list) return false;
        double top = 0, left = 0, width = list.ActualWidth;
        if (Presenter(list) is { TemplatedParent: ScrollViewer viewer } page && IsAncestorOf(page))
        {
            var at = page.TransformToAncestor(this).Transform(new Point());
            double content = viewer.ScrollableHeight > 0 || page.Content is not UIElement rows
                ? page.ActualHeight
                : Math.Min(page.ActualHeight, rows.DesiredSize.Height);
            (top, left, width) = (at.Y + content, at.X, page.ActualWidth);
        }
        if (Math.Abs(top - _top) < 0.5 && Math.Abs(left - _left) < 0.5 && Math.Abs(width - _width) < 0.5) return false;
        (_top, _left, _width) = (top, left, width);
        return true;
    }

    /// <summary>The list's own scrolled page: the first one down, not one inside a row.</summary>
    private static ScrollContentPresenter? Presenter(DependencyObject at)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
        {
            var child = VisualTreeHelper.GetChild(at, i);
            if (child is ScrollContentPresenter page) return page;
            if (child is ItemsPresenter) continue;
            if (Presenter(child) is { } found) return found;
        }
        return null;
    }
}

/// <summary>
/// The words that add to a list, quiet until pointed at: its head's Add and the variants of it ("+ Character",
/// "+ Voice"), not what adds inside a row, which the rows have. Made by <see cref="ListWithFoot"/> under a list's last row; written in place under records that are no
/// list's rows (the Map tab's cards), with its <see cref="Head"/>.
/// </summary>
public sealed class NavigatorFoot : WrapPanel
{
    public static readonly DependencyProperty HeadProperty = DependencyProperty.Register(
        nameof(Head), typeof(NavigatorBar), typeof(NavigatorFoot),
        new PropertyMetadata(null, (d, e) => ((NavigatorFoot)d).Build(e.NewValue as NavigatorBar)));

    /// <summary>The list's head, whose adds these are.</summary>
    public NavigatorBar? Head { get => (NavigatorBar?)GetValue(HeadProperty); set => SetValue(HeadProperty, value); }

    /// <summary>The words, in order: the list's Add first.</summary>
    internal IEnumerable<Button> Buttons => Children.OfType<Button>();

    private void Build(NavigatorBar? head)
    {
        Children.Clear();
        if (head?.Role("add") is not { } add) return;
        var button = Word(add);
        button.Tag = "foot:add";
        button.SetBinding(VisibilityProperty, new Binding(nameof(NavigatorBar.AddCommand)) { Source = head, Converter = NavigatorBar.HasValue.Instance });
        button.SetBinding(TutorialAnchor.IdProperty, new Binding(nameof(NavigatorBar.AddAnchor)) { Source = head });
        button.SetBinding(ToolTipProperty, NavigatorBar.Tip(add, "navigator.addKeys", words: false));
        // No search box to list the keys: here, under what this one does.
        if (!head.HasSearch) button.ToolTipOpening += (_, _) => button.ToolTip = AddTip(head);
        Children.Add(button);
        foreach (var variant in head.Variants.OfType<Button>().Where(v => !NavigatorBar.GetRowAdd(v))) Children.Add(Word(variant));
        Paint();
    }

    /// <summary>The tip of a list's Add where there is no search box: what it does, then the list's keys.</summary>
    internal static string AddTip(NavigatorBar head)
    {
        string does = head.AddTip as string ?? "";
        return (does.Length > 0 ? does + Environment.NewLine + Environment.NewLine : "") + head.KeysText();
    }

    private static Button Word(Button from)
    {
        var button = new Button();
        button.SetResourceReference(StyleProperty, "Theme.ListFootAdd");
        button.SetBinding(ContentControl.ContentProperty, new Binding(nameof(Button.Content)) { Source = from });
        button.SetBinding(Button.CommandProperty, new Binding(nameof(Button.Command)) { Source = from });
        button.SetBinding(Button.CommandParameterProperty, new Binding(nameof(Button.CommandParameter)) { Source = from });
        button.SetBinding(ToolTipProperty, new Binding(nameof(ToolTip)) { Source = from });
        button.SetBinding(VisibilityProperty, new Binding(nameof(Visibility)) { Source = from });
        if (TutorialAnchor.GetId(from) is { } anchor)
        {
            TutorialAnchor.SetId(button, anchor);   // the one drawn is the one a tutorial points at
            from.ClearValue(TutorialAnchor.IdProperty);
        }
        return button;
    }

    /// <summary>In the heading colour while the window's keys go to this list, where another could have them
    /// (<see cref="NavigatorBar.KeysActive"/>).</summary>
    internal void Paint()
    {
        foreach (var b in Buttons)
            if (Head?.KeysActive == true) b.SetResourceReference(Control.ForegroundProperty, "Theme.Heading");
            else b.ClearValue(Control.ForegroundProperty);
    }
}
