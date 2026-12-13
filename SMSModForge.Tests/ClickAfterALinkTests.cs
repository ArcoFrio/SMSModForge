using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using SMSModForge.Model;
using SMSModForge.View.Controls;
using SMSModForge.ViewModel;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>
/// A click after a link (2.0.0, Arco's visual round 2: "clicking on "more" just crashes it"). A help line's "more"
/// is a link, and a link takes the keyboard when it is clicked; the window's click handler then walked up from what
/// had the keyboard through the drawn tree only, and a link is not drawn on its own (it is part of its text), so the
/// next click anywhere in a tab closed the editor ("'Hyperlink' is not a Visual or Visual3D", Windows' log of the
/// crash). Every walk up from what was clicked or has the keyboard steps across to the written tree where the drawn
/// one does not go (<see cref="View.TreeWalk"/>).
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class ClickAfterALinkTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-linkclick-" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    [Fact]
    public void AClickAfterAHelpLinesMoreKeepsTheEditorOpen()
    {
        PackRepository.Save(PackRepository.CreateEmpty("linkclick.pack"), _dir);
        WindowHarness.Run(window =>
        {
            var vm = (MainViewModel)window.DataContext;
            vm.OpenPackFromPath(_dir);
            vm.SelectedTabIndex = MainTab.MapButtons;
            WindowHarness.Pump();
            window.UpdateLayout();

            var help = GuideSectionShots.Below(window).OfType<HelpText>().First(h => h.IsVisible && h.Key == "mapPreview.hint");
            var words = help.Children.OfType<TextBlock>().First(t => t.Inlines.FirstInline is Hyperlink);
            var link = (Hyperlink)words.Inlines.FirstInline;

            // "more", as a person clicks it: the link takes the keyboard, then opens the help.
            Keyboard.Focus(link);
            link.RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent, link));
            WindowHarness.Pump();
            Assert.Same(link, Keyboard.FocusedElement);
            Assert.True(help.IsOpen);

            // The next click in the tab: on the help's own words, and on the map beside it.
            int seen = 0;
            object? focusAtClick = null;
            ((TabControl)window.FindName("MainTabs")).PreviewMouseLeftButtonDown += (_, _) => { seen++; focusAtClick = Keyboard.FocusedElement; };
            // A press goes down as the general mouse-down, which each element raises again as its left-button one.
            Press(words);
            Press((UIElement)window.FindName("MapPreview"));
            WindowHarness.Pump();
            Assert.Equal(2, seen);
            Assert.Same(link, focusAtClick);
        });
    }

    private static void Press(UIElement on)
        => on.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseDownEvent });
}
