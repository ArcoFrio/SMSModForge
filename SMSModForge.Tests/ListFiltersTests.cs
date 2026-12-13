using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SMSModForge.Localization;
using SMSModForge.Model;
using SMSModForge.Services;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>
/// The filters beside every list's search (2.0.0, Arco's visual round, G10: "Filters beside every tab's search ...
/// extra nice looking filters. Dialogues: filter by person in the dialogue, the choice showing the characters' little
/// bust icons"). Walked through the window: the funnel pressed, choices pressed, the chosen ones' ✕ pressed, and what
/// the list shows read back from the rows drawn.
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class ListFiltersTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-filters-" + Guid.NewGuid().ToString("N"));

    public ListFiltersTests(ITestOutputHelper o)
    {
        _out = o;
        Directory.CreateDirectory(Path.Combine(_dir, "Art"));
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    // ── The window ─────────────────────────────────────────────────────────────────────────────────────────────────

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var inner in Descendants<T>(child)) yield return inner;
        }
    }

    private static void Settle(Window window)
    {
        for (int i = 0; i < 3; i++) { WindowHarness.Pump(); window.UpdateLayout(); }
        WindowHarness.Idle();
        window.UpdateLayout();
    }

    private static void ToTab(Window window, int tab)
    {
        ((TabControl)window.FindName("MainTabs")).SelectedIndex = tab;
        Settle(window);
    }

    /// <summary>The search box of a list, as drawn on its tab: the one drawn by the search template (its own Filter
    /// button, a ContentControl too, takes the same DataContext from it).</summary>
    private static ContentControl SearchOf(Window window, TreeFilterViewModel filter)
        => Descendants<ContentControl>(window).SingleOrDefault(c => ReferenceEquals(c.DataContext, filter) && c.IsVisible
                                                                      && c.Template?.FindName("FilterButton", c) is ToggleButton)
           ?? throw new Xunit.Sdk.XunitException("no search box drawn for the list");

    private static T Part<T>(ContentControl search, string name) where T : FrameworkElement
        => (T)search.Template.FindName(name, search);

    private static void Toggle(Window window, ToggleButton button)
    {
        Assert.True(button.IsVisible && button.IsEnabled, "the button is not there to press");
        ((IToggleProvider)new ToggleButtonAutomationPeer(button).GetPattern(PatternInterface.Toggle)!).Toggle();
        Settle(window);
    }

    private static void Press(Window window, Button button)
    {
        Assert.True(button.IsVisible && button.IsEnabled, "the button is not there to press");
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)!).Invoke();
        Settle(window);
    }

    /// <summary>The words drawn under <paramref name="root"/>, the icons' glyphs left out.</summary>
    private static string Words(DependencyObject root)
        => string.Join(" ", Descendants<TextBlock>(root).Where(t => t.IsVisible && t.FontFamily.Source != "Segoe MDL2 Assets")
            .Select(t => t.Text).Where(t => t.Length > 0));

    /// <summary>The records a list draws rows for now.</summary>
    private static int RowsShown(TreeView tv)
        => Descendants<TreeViewItem>(tv).Count(i => i.IsVisible && i.DataContext is UnitLeafNode or CharacterViewModel);

    /// <summary>The choices drawn in the open panel: each one's words, as drawn, and its button.</summary>
    private static List<(string Label, string Count, ToggleButton Chip)> Chips(ContentControl search)
    {
        var panel = Part<Border>(search, "FilterPanel");
        Assert.True(panel.IsVisible, "the filters' panel is not open");
        return Descendants<ToggleButton>(panel).Where(t => t.IsVisible)
            .Select(t =>
            {
                var texts = Descendants<TextBlock>(t).Where(b => b.IsVisible && b.Text.Length > 0 && b.FontFamily.Source != "Segoe MDL2 Assets").ToList();
                return (texts[0].Text, texts.Count > 1 ? texts[1].Text : "", t);
            }).ToList();
    }

    private static ToggleButton Chip(ContentControl search, string label)
        => Chips(search).SingleOrDefault(c => c.Label == label).Chip
           ?? throw new Xunit.Sdk.XunitException($"no choice '{label}' among: {string.Join(", ", Chips(search).Select(c => c.Label))}");

    /// <summary>The records whose rows the list draws now.</summary>
    private static List<string> Shown(TreeView tv)
        => Descendants<TreeViewItem>(tv).Where(i => i.IsVisible && i.DataContext is UnitLeafNode)
            .Select(i => ((UnitLeafNode)i.DataContext).Item switch
            {
                DialogueViewModel d => d.Key,
                PackVariableViewModel v => v.Name,
                var other => other.ToString()!,
            }).OrderBy(k => k, StringComparer.Ordinal).ToList();

    private static List<string> FoldersShown(TreeView tv)
        => Descendants<TreeViewItem>(tv).Where(i => i.IsVisible && i.DataContext is UnitFolderNode)
            .Select(i => ((UnitFolderNode)i.DataContext).Name).OrderBy(k => k, StringComparer.Ordinal).ToList();

    // ── The pack ───────────────────────────────────────────────────────────────────────────────────────────────────

    private void Png(string name, Color colour)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var paint = new SolidColorBrush(colour);
            dc.DrawEllipse(paint, null, new Point(200, 120), 60, 70);
            dc.DrawRectangle(paint, null, new Rect(0, 175, 400, 225));
        }
        var bitmap = new RenderTargetBitmap(400, 400, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(_dir, "Art", name));
        encoder.Save(file);
    }

    private CharacterDef Character(string key, string name, Color colour)
    {
        Png(key + ".png", colour);
        var c = new CharacterDef { Key = key, DisplayName = name, DefaultOutfit = key + "plain", Pronouns = Pronouns.Female };
        c.Outfits.Add(new OutfitDef { Key = key + "plain", GameObjectName = name + "Plain", BaseSprite = "Art/" + key + ".png", PackArt = true });
        return c;
    }

    private static DialogueDef Dialogue(string key, params string[] actors)
    {
        var d = new DialogueDef { Key = key, DisplayName = key };
        for (int i = 0; i < actors.Length; i++)
        {
            var node = new DialogueNodeDef { Id = i + 1, Actor = actors[i], Text = "Line " + (i + 1) };
            if (i + 1 < actors.Length) node.Children.Add(i + 2);
            d.Nodes.Add(node);
        }
        if (actors.Length > 0) d.RootNodeIds.Add(1);
        return d;
    }

    private static void Themed(string theme, Action body)
    {
        var was = ThemeManager.Current;
        try
        {
            ThemeManager.Apply(ThemeManager.All.First(t => t.Name == theme));
            body();
        }
        finally { ThemeManager.Apply(was); }
    }

    // ── Dialogues: who speaks ──────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("Light")]
    [InlineData("Neon")]
    public void TheDialoguesFilterOffersWhoSpeaks_WithTheirFaces_AndShowsOnlyTheirDialogues(string theme)
    {
        var pack = PackRepository.CreateEmpty("filters.pack");
        pack.Characters.Add(Character("rosa", "Rosa", Color.FromRgb(220, 30, 30)));
        pack.Characters.Add(Character("bleu", "Bleu", Color.FromRgb(30, 30, 220)));
        pack.Dialogues.Add(Dialogue("solo", "rosa"));
        pack.Dialogues.Add(Dialogue("duo", "rosa", "bleu", "rosa"));
        pack.Dialogues.Add(Dialogue("bleuonly", "bleu"));
        pack.Dialogues.Add(Dialogue("quiet", ""));
        pack.Dialogues.Add(Dialogue("boxed", "rosa"));
        pack.Dialogues.Add(Dialogue("quietboxed"));
        pack.DialogueFolders.Add(new DialogueFolderDef { Name = "Box", Dialogues = { "boxed" } });
        pack.DialogueFolders.Add(new DialogueFolderDef { Name = "Other", Dialogues = { "quietboxed" } });
        PackRepository.Save(pack, _dir);

        WindowHarness.Run(window => Themed(theme, () =>
        {
            var vm = (MainViewModel)window.DataContext;
            vm.OpenPackFromPath(_dir);
            ToTab(window, MainTab.Dialogues);
            var tv = (TreeView)window.FindName("DialogueTreeView");
            var search = SearchOf(window, vm.DialogueTree.Filter);
            var funnel = Part<ToggleButton>(search, "FilterButton");
            var all = new[] { "bleuonly", "boxed", "duo", "quiet", "quietboxed", "solo" };
            foreach (var f in tv.Items.OfType<UnitFolderNode>()) f.IsExpanded = true;
            Settle(window);
            Assert.Equal(all, Shown(tv));

            Toggle(window, funnel);
            var panel = Part<Border>(search, "FilterPanel");
            string words = Words(panel);
            _out.WriteLine($"{theme}: the panel reads: {words}");
            Assert.Contains(Loc.T("listFilter.speakers"), words);
            var chips = Chips(search);
            Assert.Equal(new[] { "Bleu 2", "Rosa 3" }, chips.Select(c => c.Label + " " + c.Count).ToArray());

            // Each speaker's face, cut from their bust, beside their name.
            var clock = System.Diagnostics.Stopwatch.StartNew();
            List<Image> Faces() => chips.SelectMany(c => Descendants<Image>(c.Chip)).Where(i => i.IsVisible && i.Source != null).ToList();
            while (Faces().Count < 2 && clock.ElapsedMilliseconds < 8000) Settle(window);
            var faces = Faces();
            _out.WriteLine($"{theme}: faces drawn: {string.Join(", ", faces.Select(f => $"{f.ActualWidth}x{f.ActualHeight}"))}");
            Assert.Equal(2, faces.Count);
            Assert.All(faces, f => Assert.True(f.ActualWidth >= 12 && f.ActualHeight >= 12, "a face too small to see"));

            Toggle(window, Chip(search, "Bleu"));
            Assert.Equal(new[] { "bleuonly", "duo" }, Shown(tv));
            Assert.Empty(FoldersShown(tv));
            Assert.Equal("1", Words(funnel).Split(' ').Last());   // the funnel says how many are chosen

            Toggle(window, Chip(search, "Rosa"));
            Assert.Equal(new[] { "bleuonly", "boxed", "duo", "solo" }, Shown(tv));
            Assert.Equal(new[] { "Box" }, FoldersShown(tv));

            // Shut, the panel leaves what is chosen under the box, each with its ✕.
            Toggle(window, funnel);
            Assert.False(panel.IsVisible);
            var chosen = Part<ItemsControl>(search, "FilterChosen");
            Assert.True(chosen.IsVisible, "what is chosen is not shown under the box");
            Assert.Equal("Bleu Rosa", Words(chosen));
            var rosaX = Descendants<Button>(chosen).Single(b => Words(VisualTreeHelper.GetParent(b)).Contains("Rosa"));
            Press(window, rosaX);
            Assert.Equal(new[] { "bleuonly", "duo" }, Shown(tv));
            Assert.Equal("Bleu", Words(chosen));

            // Words and a choice together: what has both.
            vm.DialogueTree.Filter.FilterText = "duo";
            Settle(window);
            Assert.Equal(new[] { "duo" }, Shown(tv));

            // Clear all: every row again, nothing chosen, no words.
            Toggle(window, funnel);
            Press(window, Descendants<Button>(panel).Single(b => b.IsVisible && Words(b) == Loc.T("listFilter.clearAll")));
            Assert.Equal(all, Shown(tv));
            Assert.Equal("", vm.DialogueTree.Filter.FilterText);
            Assert.False(Chips(search).Any(c => c.Chip.IsChecked == true), "a choice is still on after Clear all");
        }));
    }

    // ── Two filters ────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void TwoFiltersShowOnlyWhatHasOneOfEach_AndNoFacesWhereTheChoicesAreNotPeople()
    {
        var pack = PackRepository.CreateEmpty("filters.pack");
        pack.Variables.Add(new PackVariableDef { Name = "boolkept", Type = PackVariableType.Bool, Persisted = true });
        pack.Variables.Add(new PackVariableDef { Name = "boolgone", Type = PackVariableType.Bool, Persisted = false });
        pack.Variables.Add(new PackVariableDef { Name = "intgone", Type = PackVariableType.Int, Persisted = false });
        pack.Variables.Add(new PackVariableDef { Name = "intkept", Type = PackVariableType.Int, Persisted = true });
        PackRepository.Save(pack, _dir);

        WindowHarness.Run(window =>
        {
            var vm = (MainViewModel)window.DataContext;
            vm.OpenPackFromPath(_dir);
            ToTab(window, MainTab.Variables);
            var tv = (TreeView)window.FindName("VariableTreeView");
            var search = SearchOf(window, vm.VariableTree.Filter);
            Toggle(window, Part<ToggleButton>(search, "FilterButton"));

            string boolWords = nameof(PackVariableType.Bool);   // as the Type box shows it
            string notKept = Loc.T("listFilter.variableKept.kept.no");
            Toggle(window, Chip(search, notKept));
            Assert.Equal(new[] { "boolgone", "intgone" }, Shown(tv));
            Toggle(window, Chip(search, boolWords));
            Assert.Equal(new[] { "boolgone" }, Shown(tv));

            var panel = Part<Border>(search, "FilterPanel");
            var pictures = Descendants<Image>(panel).Where(i => i.IsVisible).ToList();
            Assert.True(pictures.Count == 0, "pictures in the panel: " + string.Join("; ", pictures.Select(i =>
            {
                var chain = new List<string>();
                for (DependencyObject? at = i; at != null && at != panel; at = VisualTreeHelper.GetParent(at))
                    chain.Add(at.GetType().Name + (at is FrameworkElement { Name.Length: > 0 } f ? "#" + f.Name : ""));
                return $"{i.ActualWidth}x{i.ActualHeight} source {(i.Source == null ? "none" : "set")} in {string.Join(" < ", chain)}";
            })));
            Assert.DoesNotContain(Descendants<TextBlock>(panel), t => t.IsVisible && t.Text == "");
        });
    }

    // ── Every list ─────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void EveryListHasItsFiltersBesideItsSearch_EachWithChoicesFromItsRecords()
    {
        PackRepository.Save(UndoCrawlPack.Make(_dir), _dir);
        WindowHarness.Run(window =>
        {
            var vm = (MainViewModel)window.DataContext;
            vm.OpenPackFromPath(_dir);
            var lists = new (string Name, int Tab, TreeFilterViewModel Filter)[]
            {
                ("characters", MainTab.Characters, vm.CharacterTreeFilter),
                ("npcs", MainTab.Npcs, vm.NpcTree.Filter),
                ("places", MainTab.Places, vm.PlaceTree.Filter),
                ("dialogues", MainTab.Dialogues, vm.DialogueTree.Filter),
                ("scenes", MainTab.Scenes, vm.SceneTree.Filter),
                ("music", MainTab.Music, vm.MusicTree.Filter),
                ("sfx", MainTab.Sfx, vm.SfxTree.Filter),
                ("wallpapers", MainTab.Wallpapers, vm.WallpaperTree.Filter),
                ("fx", MainTab.Fx, vm.EffectTree.Filter),
                ("quests", MainTab.Quests, vm.QuestTree.Filter),
                ("variables", MainTab.Variables, vm.VariableTree.Filter),
                ("rules", MainTab.Integration, vm.IntegrationTree.Filter),
            };
            var wrong = new List<string>();
            foreach (var (name, tab, filter) in lists)
            {
                ToTab(window, tab);
                var search = SearchOf(window, filter);
                // The list under it: the search is in the list's own header (2.0.0), so up from it to the first that holds a list.
                DependencyObject holder = search;
                while (Descendants<TreeView>(holder).FirstOrDefault(t => t.IsVisible) == null)
                    holder = VisualTreeHelper.GetParent(holder) ?? throw new Xunit.Sdk.XunitException(name + ": no list under its search");
                var tv = Descendants<TreeView>(holder).First(t => t.IsVisible);
                // Every heading open, as a person counting would: the Characters list keeps Vanilla shut.
                foreach (var g in Descendants<GroupItem>(tv).ToList()) g.Tag = true;
                Settle(window);
                var funnel = Part<ToggleButton>(search, "FilterButton");
                if (!funnel.IsVisible) { wrong.Add(name + ": no filters button"); continue; }
                Toggle(window, funnel);
                var chips = Chips(search);
                _out.WriteLine($"{name}: {Words(Part<Border>(search, "FilterPanel"))}");
                if (chips.Count == 0) wrong.Add(name + ": no choices");
                // A choice's count is how many rows the list keeps when it is chosen.
                foreach (var (label, count, chip) in chips)
                {
                    Toggle(window, chip);
                    int shown = RowsShown(tv);
                    if (count != shown.ToString()) wrong.Add($"{name}: '{label}' says {count}, the list shows {shown}");
                    // The game's characters and the player are spoken of as the game speaks of them: never "not chosen".
                    if (name == "characters" && label == Loc.T("characters.pronouns.missing"))
                    {
                        var game = Descendants<TreeViewItem>(tv)
                            .Where(i => i.IsVisible && i.DataContext is CharacterViewModel c && (c.Model.IsVanillaCharacter || c.Model.IsPlayer))
                            .Select(i => ((CharacterViewModel)i.DataContext).Model.Key).ToList();
                        if (game.Count > 0) wrong.Add($"characters: {game.Count} of the game's own under '{label}': {string.Join(", ", game.Take(5))}");
                    }
                    Toggle(window, chip);
                }
                Toggle(window, funnel);
            }
            Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        });
    }
}
