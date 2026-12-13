using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SMSModForge.Model;
using SMSModForge.Services;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>
/// A list of records beside a page never slides sideways when one of its rows is brought into view: its rows are as
/// wide as the list. Slid, the first letters of every row and the numbers before them were cut off. Seen in the guide's
/// pictures, measured here in the drawn window in both looks.
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class ListsStayStraightTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-straight-" + Guid.NewGuid().ToString("N"));

    public ListsStayStraightTests(ITestOutputHelper o)
    {
        _out = o;
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    [Theory]
    [InlineData("Light")]
    [InlineData("Neon")]
    public void ARowBroughtIntoView_DoesNotSlideItsListSideways(string theme)
    {
        PackRepository.Save(UndoCrawlPack.Make(_dir), _dir);
        WindowHarness.Run(window =>
        {
            var before = ThemeManager.Current;
            var vm = (MainViewModel)window.DataContext;
            var slid = new List<string>();
            int measured = 0, scrolled = 0;
            var unseen = new List<string>();
            try
            {
                ThemeManager.Apply(ThemeManager.All.First(t => t.Name == theme));
                vm.OpenPackFromPath(_dir);
                foreach (double width in new[] { 1180.0, 1920.0 })
                {
                    window.Width = width;
                    window.Height = 900;
                    for (int tab = MainTab.Characters; tab <= MainTab.Integration; tab++)
                    {
                        vm.SelectedTabIndex = tab;
                        WindowHarness.Wait(TimeSpan.FromMilliseconds(400));
                        window.UpdateLayout();
                        foreach (var list in GuideSectionShots.Below((DependencyObject)window.FindName("MainTabs")).OfType<ItemsControl>()
                                                              .Where(l => View.RecordList.GetIs(l) && l.IsVisible).ToList())
                        {
                            var page = GuideSectionShots.Below(list).OfType<ScrollViewer>().FirstOrDefault();
                            if (page == null) continue;
                            foreach (var row in GuideSectionShots.Below(list).OfType<TextBlock>().Where(t => t.IsVisible).Take(60).ToList())
                            {
                                if (!row.IsDescendantOf(page)) continue;   // its list made its rows again
                                page.ScrollToHorizontalOffset(0);
                                page.ScrollToVerticalOffset(page.ScrollableHeight);
                                window.UpdateLayout();
                                if (!row.IsDescendantOf(page)) continue;
                                double foot = page.VerticalOffset;
                                row.BringIntoView();
                                WindowHarness.Pump();
                                window.UpdateLayout();
                                measured++;
                                // Up or down it still goes to the row.
                                if (Math.Abs(page.VerticalOffset - foot) > 0.5) scrolled++;
                                double y = row.TranslatePoint(new Point(0, row.ActualHeight / 2), page).Y;
                                if (y < -1 || y > page.ActualHeight + 1) unseen.Add($"{MainTab.Name(tab)} at {width:0}: \"{row.Text}\" at {y:0} of {page.ActualHeight:0}");
                                if (page.HorizontalOffset > 0.5)
                                {
                                    slid.Add($"{MainTab.Name(tab)} at {width:0}: {list.Name} slid {page.HorizontalOffset:0.0} of {page.ScrollableWidth:0.0} for \"{row.Text}\"");
                                    break;
                                }
                            }
                            _out.WriteLine($"{theme} {width:0} {MainTab.Name(tab)} {list.Name}: room {page.ViewportWidth:0.0}, rows {page.ExtentWidth:0.0}");
                        }
                    }
                }
                foreach (string s in slid) _out.WriteLine("SLID " + s);
                Assert.True(measured > 100, $"only {measured} rows measured");
                _out.WriteLine($"{measured} rows, {scrolled} of them scrolled to");
                Assert.True(scrolled > 20, $"only {scrolled} rows were scrolled to: nothing shows the lists still go to a row");
                Assert.Empty(unseen);
                Assert.Empty(slid);
            }
            finally
            {
                ThemeManager.Apply(before);
                typeof(MainViewModel).GetMethod("MarkSaved", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(vm, null);
            }
        });
    }
}
