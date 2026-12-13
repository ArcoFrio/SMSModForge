using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SMSModForge.Model;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>
/// Two of Arco's asks for the Dialogues and Scenes records (2.0.0, visual round): "hide the Runtime name field ...
/// under a collapsible button unless clicked" - a conversation's and a scene's - and "make the box for the record end
/// right below Treat as a Starmaker photo instead of going all the way down". Measured in the drawn window, in both
/// looks. And every other record's runtime name folded the same way (visual round 2: "Did we not hide all Runtime
/// name fields under a little collapse symbol?").
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class RecordFoldsTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-folds-" + Guid.NewGuid().ToString("N"));

    public RecordFoldsTests(ITestOutputHelper o) { _out = o; Directory.CreateDirectory(_dir); }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    /// <summary>A picture of the part of the window round <paramref name="around"/>, for a person to look at. Off unless
    /// asked for: <c>SMSMODFORGE_RECORD_SHOTS=&lt;folder&gt;</c>.</summary>
    private static void Shot(Window window, FrameworkElement around, string name)
    {
        string? folder = Environment.GetEnvironmentVariable("SMSMODFORGE_RECORD_SHOTS");
        if (string.IsNullOrEmpty(folder)) return;
        var root = (FrameworkElement)window.Content;
        var shot = ThemeSnapshotTests.Render(root, window.Background);
        var r = around.TransformToAncestor(root).TransformBounds(new Rect(around.RenderSize));
        r.Inflate(16, 16);
        r.Intersect(new Rect(0, 0, shot.PixelWidth, shot.PixelHeight));
        var crop = new System.Windows.Media.Imaging.CroppedBitmap(shot,
            new Int32Rect((int)r.X, (int)r.Y, (int)r.Width, (int)r.Height));
        var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
        png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(crop));
        Directory.CreateDirectory(folder);
        using var file = File.Create(Path.Combine(folder, name + ".png"));
        png.Save(file);
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var inner in Descendants<T>(child)) yield return inner;
        }
    }

    private string Saved()
    {
        var pack = PackRepository.CreateEmpty("folds.pack");
        var d = new DialogueDef { Key = "chat_runtime", DisplayName = "Chat" };
        d.Nodes.Add(new DialogueNodeDef { Id = 1, Text = "Hi!" });
        d.RootNodeIds.Add(1);
        pack.Dialogues.Add(d);
        pack.Scenes.Add(new SceneDef { Key = "kiss_runtime", DisplayName = "Kiss", VanillaFrame = "PhotoFrame.png" });
        pack.Npcs.Add(new NpcDef { Key = "guard_runtime", DisplayName = "Guard" });
        pack.Places.Add(new PlaceDef { Key = "dock_runtime", InternalName = "dock_runtime", DisplayName = "Dock" });
        pack.Music.Add(new MusicDef { Key = "theme_runtime", DisplayName = "Theme" });
        pack.Sfx.Add(new SfxDef { Key = "boom_runtime", DisplayName = "Boom" });
        pack.Wallpapers.Add(new WallpaperDef { Key = "sky_runtime", DisplayName = "Sky" });
        pack.Effects.Add(new EffectDef { Key = "rain_runtime", DisplayName = "Rain" });
        pack.Quests.Add(new QuestDef { Key = "errand_runtime", Title = "Errand", Tasks = { new QuestTaskDef { Key = "fetch_runtime", Name = "Fetch" } } });
        pack.IntegrationRules.Add(new UpdateRuleDef { Key = "rule_runtime", DisplayName = "Rule" });
        PackRepository.Save(pack, _dir);
        return _dir;
    }

    private static void Settle(Window window) { WindowHarness.Pump(); window.UpdateLayout(); WindowHarness.Pump(); }

    /// <summary>
    /// The runtime name - a box showing the record's key - is not on screen until Internal names is opened, then it
    /// is; on a conversation and on a scene. Control: the name box above it is on screen all along.
    /// </summary>
    [Theory]
    [InlineData("Light")]
    [InlineData("Neon")]
    public void TheRuntimeNameIsFoldedAwayUntilOpened(string theme)
    {
        string dir = Saved();
        WindowHarness.Run(window =>
        {
            var before = Services.ThemeManager.Current;
            try
            {
                Services.ThemeManager.Apply(Services.ThemeManager.All.First(t => t.Name == theme));
                var vm = (MainViewModel)window.DataContext;
                window.Width = 1600; window.Height = 1000;
                vm.OpenPackFromPath(dir);
                foreach (var (tab, fold, key, name, select) in new (int, string, string, string, Action)[]
                {
                    (MainTab.Dialogues, "DialogueInternalNames", "chat_runtime", "Chat",
                        () => { vm.SelectedDialogue = vm.Dialogues.Single(); vm.SelectedDialogue.IdentityOpen = true; }),
                    (MainTab.Scenes, "SceneInternalNames", "kiss_runtime", "Kiss", () => vm.SelectedScene = vm.Scenes.Single()),
                    (MainTab.Npcs, "NpcInternalNames", "guard_runtime", "Guard", () => vm.SelectedNpc = vm.Npcs.Single()),
                    (MainTab.Places, "PlaceInternalNames", "dock_runtime", "Dock", () => vm.SelectedPlace = vm.Places.Single()),
                    (MainTab.Music, "MusicInternalNames", "theme_runtime", "Theme", () => vm.SelectedMusic = vm.Music.Single()),
                    (MainTab.Sfx, "SfxInternalNames", "boom_runtime", "Boom", () => vm.SelectedSfx = vm.Sfx.Single()),
                    (MainTab.Wallpapers, "WallpaperInternalNames", "sky_runtime", "Sky", () => vm.SelectedWallpaper = vm.Wallpapers.Single()),
                    (MainTab.Fx, "EffectInternalNames", "rain_runtime", "Rain", () => vm.SelectedEffect = vm.Effects.Single()),
                    (MainTab.Quests, "QuestInternalNames", "errand_runtime", "Errand", () => vm.SelectedQuest = vm.Quests.Single()),
                    (MainTab.Quests, "QuestTaskInternalNames", "fetch_runtime", "Fetch",
                        () => { vm.SelectedQuest = vm.Quests.Single(); vm.SelectedQuest.SelectedTask = vm.SelectedQuest.TaskRows.Single(); }),
                    (MainTab.Integration, "IntegrationInternalNames", "rule_runtime", "Rule", () => vm.SelectedIntegrationRule = vm.IntegrationRules.Single()),
                })
                {
                    vm.SelectedTabIndex = tab;
                    select();
                    Settle(window);
                    _out.WriteLine($"{theme}: {fold}");
                    TextBox? Shown(string text) => Descendants<TextBox>(window).FirstOrDefault(t => t.Text == text && t.IsVisible && t.ActualHeight > 0);
                    Assert.NotNull(Shown(name));
                    Assert.Null(Shown(key));
                    var expander = (Expander)window.FindName(fold);
                    Assert.True(expander.IsVisible, $"{theme}: {fold} is not shown");
                    var card = (FrameworkElement)VisualTreeHelper.GetParent(expander);
                    Shot(window, card, $"{theme}-{fold}-folded");
                    expander.IsExpanded = true;
                    Settle(window);
                    Shot(window, card, $"{theme}-{fold}-open");
                    Assert.NotNull(Shown(key));
                    Assert.NotNull(Shown(name));
                    expander.IsExpanded = false;
                    Settle(window);
                }
            }
            finally { Services.ThemeManager.Apply(before); }
        });
    }

    /// <summary>
    /// The scene's record box ends a little under its last line - since every record ends with where it is used
    /// (2.0.0), that box's "Nothing in the pack uses it yet." under "Treat as a Starmaker photo" - in a tall window, rather than at the bottom of the tab; in a short one it fills the tab and scrolls. Control: in
    /// the tall window the tab has room under the box, or this proves nothing.
    /// </summary>
    [Theory]
    [InlineData("Light")]
    [InlineData("Neon")]
    public void ASceneRecordEndsUnderItsLastLine(string theme)
    {
        string dir = Saved();
        WindowHarness.Run(window =>
        {
            var before = Services.ThemeManager.Current;
            try
            {
                Services.ThemeManager.Apply(Services.ThemeManager.All.First(t => t.Name == theme));
                var vm = (MainViewModel)window.DataContext;
                window.Width = 1600; window.Height = 1600;
                vm.OpenPackFromPath(dir);
                vm.SelectedTabIndex = MainTab.Scenes;
                vm.SelectedScene = vm.Scenes.Single();
                Settle(window);
                var root = (FrameworkElement)window.Content;
                var record = (ScrollViewer)window.FindName("SceneRecord");
                var box = record.TransformToAncestor(root).TransformBounds(new Rect(record.RenderSize));
                var room = (FrameworkElement)VisualTreeHelper.GetParent(record);
                var tab = room.TransformToAncestor(root).TransformBounds(new Rect(room.RenderSize));
                var note = Descendants<TextBlock>(record).Last(t => t.IsVisible && t.ActualHeight > 0 && !string.IsNullOrEmpty(t.Text));
                var last = note.TransformToAncestor(root).TransformBounds(new Rect(note.RenderSize));
                _out.WriteLine($"{theme}: box {box.Top:0}..{box.Bottom:0}, last line '{note.Text}' ends {last.Bottom:0}, tab ends {tab.Bottom:0}");
                Assert.Equal(Localization.Loc.T("recordUses.none"), note.Text);
                Shot(window, room, $"{theme}-scene-record");
                // The window is tall enough to show the difference: the tab has room to spare under the last line.
                Assert.True(tab.Bottom - last.Bottom > 100, $"{theme}: the tab has {tab.Bottom - last.Bottom:0} px under the last line - the window proves nothing");
                Assert.True(box.Bottom - last.Bottom is > 0 and < 40, $"{theme}: the box ends {box.Bottom - last.Bottom:0} px under its last line");

                window.Height = 700;
                Settle(window);
                box = record.TransformToAncestor(root).TransformBounds(new Rect(record.RenderSize));
                tab = room.TransformToAncestor(root).TransformBounds(new Rect(room.RenderSize));
                Assert.True(record.ScrollableHeight > 0, $"{theme}: a record taller than the tab does not scroll");
                Assert.True(box.Bottom <= tab.Bottom + 1, $"{theme}: the box runs {box.Bottom - tab.Bottom:0} px past the tab");
            }
            finally { Services.ThemeManager.Apply(before); }
        });
    }
    /// <summary>
    /// Every tab's record box ends a little under what it holds (2.0.0, Arco's S3, asked for every tab after the
    /// scene's): found by looking - every box drawn with the record style, each tab's first record picked - and
    /// measured in the drawn window in both looks. A record taller than the tab fills it and scrolls. Control: the
    /// box as it was, stretched to the bottom of the tab; at least six records must be short enough to tell.
    /// </summary>
    [Theory]
    [InlineData("Light")]
    [InlineData("Neon")]
    public void EveryTabsRecordEndsUnderWhatItHolds(string theme)
    {
        var pack = UndoCrawlPack.Make(_dir);
        PackRepository.Save(pack, _dir);
        WindowHarness.Run(window =>
        {
            var before = Services.ThemeManager.Current;
            try
            {
                Services.ThemeManager.Apply(Services.ThemeManager.All.First(t => t.Name == theme));
                var vm = (MainViewModel)window.DataContext;
                window.Width = 1600; window.Height = 1600;
                vm.OpenPackFromPath(_dir);
                Settle(window);
                var root = (FrameworkElement)window.Content;
                var style = (Style)window.FindResource("Theme.Record");
                var picks = new (int Tab, string What, Action Pick)[]
                {
                    (MainTab.Characters, "character", () => vm.SelectedCharacter = vm.Characters.First(c => c.Outfits.Count > 0)),
                    (MainTab.Npcs, "NPC", () => vm.SelectedNpc = vm.Npcs.First()),
                    (MainTab.Places, "place", () => vm.SelectedPlace = vm.Places.First()),
                    (MainTab.Places, "game place's extension", () => vm.SelectedVanillaExtension = vm.VanillaExtensions.First()),
                    (MainTab.Dialogues, "conversation", () => { vm.SelectedDialogue = vm.Dialogues.First(d => d.Nodes.Count > 0); vm.SelectedNode = vm.SelectedDialogue!.Nodes.First(); }),
                    (MainTab.Scenes, "scene", () => vm.SelectedScene = vm.Scenes.First()),
                    (MainTab.Music, "music", () => vm.SelectedMusic = vm.Music.First()),
                    (MainTab.Sfx, "sound", () => vm.SelectedSfx = vm.Sfx.First()),
                    (MainTab.Wallpapers, "wallpaper", () => vm.SelectedWallpaper = vm.Wallpapers.First()),
                    (MainTab.Fx, "effect", () => vm.SelectedEffect = vm.Effects.First()),
                    (MainTab.Quests, "quest", () => vm.SelectedQuest = vm.Quests.First()),
                    (MainTab.Variables, "variable", () => vm.SelectedVariable = vm.Variables.First()),
                    (MainTab.Integration, "rule", () => vm.SelectedIntegrationRule = vm.IntegrationRules.First()),
                };
                var seen = new HashSet<ScrollViewer>();
                int shortOnes = 0;
                var failures = new List<string>();
                foreach (var (tab, what, pick) in picks)
                {
                    vm.SelectedTabIndex = tab;
                    Settle(window);
                    pick();
                    Settle(window);
                    foreach (var record in Descendants<ScrollViewer>(root).Where(r => r.Style == style && r.IsVisible && r.ActualHeight > 0))
                    {
                        seen.Add(record);
                        var box = record.TransformToAncestor(root).TransformBounds(new Rect(record.RenderSize));
                        var room = (FrameworkElement)VisualTreeHelper.GetParent(record);
                        var space = room.TransformToAncestor(root).TransformBounds(new Rect(room.RenderSize));
                        // What it holds: the content's own height (a stretched box stretches its content too).
                        var content = (FrameworkElement)record.Content;
                        var held = content.TransformToAncestor(root).TransformBounds(new Rect(new Size(content.ActualWidth, content.DesiredSize.Height)));
                        string name = $"{what} ({record.Name})";
                        _out.WriteLine($"{theme} {name}: box {box.Top:0}..{box.Bottom:0}, holds to {held.Bottom:0}, room to {space.Bottom:0}, scrolls {record.ScrollableHeight:0}");
                        if (record.ScrollableHeight > 0)
                        {
                            if (box.Bottom > space.Bottom + 1) failures.Add($"{name}: runs {box.Bottom - space.Bottom:0} px past its room");
                            continue;
                        }
                        if (space.Bottom - held.Bottom > 100) shortOnes++;
                        if (box.Bottom - held.Bottom > 40) failures.Add($"{name}: ends {box.Bottom - held.Bottom:0} px under what it holds");
                    }
                }
                Assert.True(seen.Count >= 12, $"{theme}: only {seen.Count} record boxes were found");
                Assert.True(shortOnes >= 6, $"{theme}: only {shortOnes} records were short enough to tell - the window proves nothing");
                Assert.True(failures.Count == 0, theme + ": " + string.Join("; ", failures));
            }
            finally { Services.ThemeManager.Apply(before); }
        });
    }
}
