using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using SMSModForge.Model;
using SMSModForge.Services;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>
/// The Characters page at a 1440p window, its rows at 1x, 1.5x and 2x, for Arco to choose from (2.0.0: "I feel like a
/// 2x size increase might be enough, but I'd also like you to show me what the full page would look like with both 2x
/// and 1.5x"). Off unless asked for: <c>SMSMODFORGE_ROWSIZE_SHOTS=&lt;folder&gt;</c>;
/// <c>SMSMODFORGE_SNAPSHOT_PACK=&lt;pack folder&gt;</c> a real pack (copied first, the original never opened),
/// <c>SMSMODFORGE_ROWSIZE_THEMES</c> the themes (default Neon and Light table), <c>SMSMODFORGE_ROWSIZE_PICK</c> the
/// key of the character to open (default the pack's first of its own with two outfits or more).
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class CharacterRowSizeSnapshotTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-rowsize-" + Guid.NewGuid().ToString("N"));

    public CharacterRowSizeSnapshotTests(ITestOutputHelper o) => _out = o;

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    [Fact]
    public void TheCharactersPageAtEachRowSize()
    {
        string? outDir = Environment.GetEnvironmentVariable("SMSMODFORGE_ROWSIZE_SHOTS");
        if (string.IsNullOrWhiteSpace(outDir)) return;
        Directory.CreateDirectory(outDir);

        string packDir = Path.Combine(_dir, "pack");
        string? real = Environment.GetEnvironmentVariable("SMSMODFORGE_SNAPSHOT_PACK");
        if (!string.IsNullOrWhiteSpace(real)) ThemeSnapshotTests.CopyTree(real, packDir);
        else PackRepository.Save(ThemeSnapshotTests.Fixture(), packDir);

        var names = (Environment.GetEnvironmentVariable("SMSMODFORGE_ROWSIZE_THEMES") ?? "Neon,Light table")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string? pick = Environment.GetEnvironmentVariable("SMSMODFORGE_ROWSIZE_PICK");

        WindowHarness.Run(window =>
        {
            var vm = (MainViewModel)window.DataContext;
            var before = ThemeManager.Current;
            window.Width = 2560;
            window.Height = 1400;
            vm.OpenPackFromPath(packDir);
            WindowHarness.Pump();
            ((TabControl)window.FindName("MainTabs")).SelectedIndex = 1;
            WindowHarness.Pump();

            var chosen = vm.Characters.FirstOrDefault(c => string.Equals(c.Key, pick, StringComparison.OrdinalIgnoreCase))
                         ?? vm.Characters.FirstOrDefault(c => !c.Model.IsVanillaCharacter && !c.IsPlayer && c.Outfits.Count >= 2)
                         ?? vm.Characters.First();
            chosen.IsExpanded = true;
            vm.SelectedCharacter = chosen;
            var tree = (TreeView)window.FindName("CharacterTree");
            try
            {
                foreach (var theme in names.Select(n => ThemeManager.All.First(t => t.Name == n || t.DisplayName == n)))
                {
                    ThemeManager.Apply(theme);
                    double original = SMSModForge.View.ListPictures.Scale;
                    try
                    {
                        foreach (double scale in Scales())
                        foreach (bool vanillaOpen in new[] { false, true })
                        {
                            // As the slider over the list sets it.
                            SMSModForge.View.ListPictures.Scale = scale;
                            WindowHarness.Pump();
                            // The game's cast is closed when a pack opens; one picture so, at the chosen character with
                            // their outfits open, and one with the game's cast open at the top.
                            foreach (var group in Descendants<GroupItem>(tree))
                                group.Tag = vanillaOpen || !Equals((group.DataContext as CollectionViewGroup)?.Name, Model.BustSource.Vanilla);
                            WindowHarness.Pump();
                            window.UpdateLayout();
                            if (vanillaOpen) Descendants<ScrollViewer>(tree).FirstOrDefault()?.ScrollToTop();
                            else Descendants<TreeViewItem>(tree).FirstOrDefault(i => i.DataContext == chosen)?.BringIntoView();
                            WindowHarness.Pump();
                            WindowHarness.Idle();
                            string file = Path.Combine(outDir,
                                $"characters-{theme.Name.Replace(' ', '-')}-{scale.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)}x-{(vanillaOpen ? "vanilla" : "pack")}.png");
                            ThemeSnapshotTests.Save(ThemeSnapshotTests.Render((FrameworkElement)window.Content, window.Background), file);
                            _out.WriteLine(file);
                        }
                    }
                    finally { SMSModForge.View.ListPictures.Scale = original; }
                }
            }
            finally { ThemeManager.Apply(before); }
        });
    }

    /// <summary>The slider's settings to picture: SMSMODFORGE_ROWSIZE_SCALES ("2" or "1,2,3"), else 1, 1.5 and 2.</summary>
    private static double[] Scales()
        => Environment.GetEnvironmentVariable("SMSMODFORGE_ROWSIZE_SCALES") is { Length: > 0 } list
            ? list.Split(',').Select(v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray()
            : new[] { 1.0, 1.5, 2.0 };

    private static System.Collections.Generic.IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var d in Descendants<T>(child)) yield return d;
        }
    }
}
