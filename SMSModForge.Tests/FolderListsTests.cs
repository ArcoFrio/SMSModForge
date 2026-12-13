using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using Newtonsoft.Json.Linq;
using SMSModForge.Model;
using SMSModForge.Services;
using SMSModForge.View.Controls;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>
/// Every list with folders, held to one behaviour (2.0.0, Arco's visual round, G3: "One shared folder control for every
/// tab that has folders, so none behaves differently"). What Arco met: a new record or folder made inside whatever
/// folder happened to be picked, the list not moving to show it ("I just get lost finding them"), a rename moving a
/// record to another folder - and, asked for, a colour per folder, fainter down its tree.
/// <para/>
/// Walked through the window, list by list, as a person does it: rows picked, the bar's and the rows' own buttons
/// pressed, and what the list shows read back from the list.
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class FolderListsTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-folders-" + Guid.NewGuid().ToString("N"));

    public FolderListsTests(ITestOutputHelper o)
    {
        _out = o;
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    /// <summary>Every list that has folders: its tab, its tree, and where the pack keeps its folders.</summary>
    private static readonly (string Name, int Tab, string View, string Folders)[] Lists =
    {
        ("places", MainTab.Places, "PlaceTreeView", nameof(ModPack.PlaceFolders)),
        ("npcs", MainTab.Npcs, "NpcTreeView", nameof(ModPack.NpcFolders)),
        ("dialogues", MainTab.Dialogues, "DialogueTreeView", nameof(ModPack.DialogueFolders)),
        ("scenes", MainTab.Scenes, "SceneTreeView", nameof(ModPack.SceneFolders)),
        ("music", MainTab.Music, "MusicTreeView", nameof(ModPack.MusicFolders)),
        ("sfx", MainTab.Sfx, "SfxTreeView", nameof(ModPack.SfxFolders)),
        ("wallpapers", MainTab.Wallpapers, "WallpaperTreeView", nameof(ModPack.WallpaperFolders)),
        ("fx", MainTab.Fx, "EffectTreeView", nameof(ModPack.EffectFolders)),
        ("quests", MainTab.Quests, "QuestTreeView", nameof(ModPack.QuestFolders)),
        ("variables", MainTab.Variables, "VariableTreeView", nameof(ModPack.VariableFolders)),
        ("rules", MainTab.Integration, "IntegrationTreeView", nameof(ModPack.IntegrationFolders)),
        ("sets", MainTab.Integration, "ActionSetTreeView", nameof(ModPack.ActionSetFolders)),
    };

    // ── Reading a list ─────────────────────────────────────────────────────────────────────────────────────────────

    private static IEnumerable? Kids(object node) => node.GetType().GetProperty("Children")?.GetValue(node) as IEnumerable;

    private static string FolderName(object node) => (string)node.GetType().GetProperty("Name")!.GetValue(node)!;

    /// <summary>The record a row is for; null for a folder's.</summary>
    private static object? RecordOf(object node)
        => Kids(node) != null ? null
            : new[] { "Item", "Dialogue", "Variable", "Rule" }.Select(n => node.GetType().GetProperty(n))
                .FirstOrDefault(p => p != null)?.GetValue(node);

    /// <summary>What a record's folder knows it by: its key, a variable's name.</summary>
    private static string KeyOf(object record)
        => (string)(record is PackVariableViewModel ? record.GetType().GetProperty("Name") : record.GetType().GetProperty("Key"))!
            .GetValue(record)!;

    /// <summary>Every row of a list, folders and records, from the top down.</summary>
    private static IEnumerable<(object Node, string Path)> All(IEnumerable level, string at = "")
    {
        foreach (var node in level)
        {
            yield return (node, at);
            if (Kids(node) is { } kids)
                foreach (var inner in All(kids, at.Length == 0 ? FolderName(node) : at + "/" + FolderName(node)))
                    yield return inner;
        }
    }

    /// <summary>Where a record is: "" at the top, "Box" or "Box/Inner" in folders, null when the list has it not.</summary>
    private static string? PathOf(TreeView tv, Func<object, bool> isIt)
        => All(tv.Items).Where(r => RecordOf(r.Node) is { } rec && isIt(rec)).Select(r => r.Path).Cast<string?>().FirstOrDefault();

    private static List<object> Records(TreeView tv) => All(tv.Items).Select(r => RecordOf(r.Node)).OfType<object>().ToList();

    private static object FolderNode(TreeView tv, string path)
        => All(tv.Items).Single(r => Kids(r.Node) != null && (r.Path.Length == 0 ? FolderName(r.Node) : r.Path + "/" + FolderName(r.Node)) == path).Node;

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

    private static TreeView Tree(Window window, string name) => (TreeView)window.FindName(name);

    private static void ToTab(Window window, int tab)
    {
        ((TabControl)window.FindName("MainTabs")).SelectedIndex = tab;
        Settle(window);
    }

    /// <summary>Every folder down to a row opened, as a person opens them to reach it.</summary>
    private static void OpenTo(TreeView tv, object node)
    {
        bool Walk(IEnumerable level)
        {
            foreach (var n in level)
            {
                if (ReferenceEquals(n, node)) return true;
                if (Kids(n) is { } kids && Walk(kids)) { n.GetType().GetProperty("IsExpanded")!.SetValue(n, true); return true; }
            }
            return false;
        }
        Walk(tv.Items);
    }

    private static TreeViewItem? Row(TreeView tv, object node)
        => Descendants<TreeViewItem>(tv).FirstOrDefault(i => ReferenceEquals(i.DataContext, node));

    /// <summary>A row picked, as a click picks it.</summary>
    private static void Pick(Window window, TreeView tv, object node)
    {
        OpenTo(tv, node);
        Settle(window);
        var row = Row(tv, node);
        Assert.True(row != null, "no row drawn for what is picked");
        row!.IsSelected = true;
        Settle(window);
    }

    private static void Click(Window window, Button button)
    {
        Assert.True(button.IsEnabled, $"{button.Tag} is not enabled");
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)!).Invoke();
        Settle(window);
    }

    /// <summary>What the list itself offers: its last line's Add, the new folder beside its name.</summary>
    private static Button BarButton(TreeView tv, string role)
        => (RowTools.GetBar(tv) is not { } bar ? null : role == "add" ? bar.Foot?.Buttons.First() : role == "folder" ? bar.FolderShown : bar.Role(role))
           ?? throw new Xunit.Sdk.XunitException($"{tv.Name} has no {role}");

    /// <summary>A row's own buttons, made as hovering makes them.</summary>
    private static RowTools ToolsOf(TreeViewItem row)
    {
        var tools = (RowTools)row.Template.FindName("rowTools", row);
        tools.Build();
        return tools;
    }

    /// <summary>The list's search box's filter.</summary>
    private static TreeFilterViewModel FilterOf(TreeView tv)
        => (TreeFilterViewModel)RowTools.GetBar(tv)!.Filter!;

    /// <summary>Whether a row is drawn where the list shows it: in its scroller's view, top to bottom.</summary>
    /// <summary>Where a row is against its list's view, for the output.</summary>
    private static string Where(TreeView tv, TreeViewItem row)
    {
        var strip = (FrameworkElement)row.Template.FindName("Bd", row);
        var scrollers = Descendants<ScrollViewer>(tv).ToList();
        var scroller = scrollers.First();
        var box = strip.TransformToAncestor(ViewOf(scroller)).TransformBounds(new Rect(0, 0, strip.ActualWidth, strip.ActualHeight));
        return $"(visible {row.IsVisible}, at {box.Top:F0}-{box.Bottom:F0} in a view {scroller.ViewportHeight:F0} high, offset {scroller.VerticalOffset:F0} of {scroller.ExtentHeight:F0}, {scrollers.Count} scrollers, {tv.Items.Count} rows at the top)";
    }

    private static bool InView(TreeView tv, TreeViewItem row)
    {
        if (!row.IsVisible) return false;
        var strip = (FrameworkElement)row.Template.FindName("Bd", row);
        var scroller = Descendants<ScrollViewer>(tv).First();
        var box = strip.TransformToAncestor(ViewOf(scroller)).TransformBounds(new Rect(0, 0, strip.ActualWidth, strip.ActualHeight));
        return box.Top >= -1 && box.Bottom <= scroller.ViewportHeight + 1;
    }

    /// <summary>The part of a scroller that shows its content: the viewport's own top, not the scroller's edge (a
    /// look whose scroller has a border or a padding puts the two a pixel or more apart).</summary>
    private static Visual ViewOf(ScrollViewer scroller)
        => Descendants<ScrollContentPresenter>(scroller).FirstOrDefault() ?? (Visual)scroller;

    /// <summary>The page of the tab shows the record (its record pane is about it).</summary>
    private static bool PageShows(Window window, int tab, object record)
    {
        var page = (FrameworkElement)((TabItem)((TabControl)window.FindName("MainTabs")).Items[tab]).Content;
        return Descendants<ScrollViewer>(page).Any(s => ReferenceEquals(s.DataContext, record) && s.IsVisible);
    }

    // ── The pack ───────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The walk's pack (a record of every kind), each list made long enough to scroll, saved; then opened in the
    /// window and each list's first record put in a folder "Box" of its own, saved and opened again. Returns the
    /// records in the boxes, by list.
    /// </summary>
    private Dictionary<string, string> Opened(Window window, out MainViewModel vm, Action<ModPack>? more = null)
    {
        var pack = UndoCrawlPack.Make(_dir);
        for (int i = 1; i <= 30; i++)
        {
            string key = $"filler{i:00}", name = $"Filler {i:00}";
            pack.Places.Add(new PlaceDef { Key = key, DisplayName = name });
            pack.Npcs.Add(new NpcDef { Key = key, DisplayName = name });
            pack.Dialogues.Add(new DialogueDef { Key = key, DisplayName = name });
            pack.Scenes.Add(new SceneDef { Key = key, DisplayName = name });
            pack.Music.Add(new MusicDef { Key = key, DisplayName = name });
            pack.Sfx.Add(new SfxDef { Key = key, DisplayName = name });
            pack.Wallpapers.Add(new WallpaperDef { Key = key, DisplayName = name });
            pack.Effects.Add(new EffectDef { Key = key, DisplayName = name });
            pack.Quests.Add(new QuestDef { Key = key, Title = name });
            pack.Variables.Add(new PackVariableDef { Name = key });
            pack.IntegrationRules.Add(new UpdateRuleDef { Key = key, DisplayName = name });
            pack.ActionSets.Add(new ActionSetDef { Key = key, DisplayName = name });
        }
        more?.Invoke(pack);
        PackRepository.Save(pack, _dir);
        vm = (MainViewModel)window.DataContext;
        vm.OpenPackFromPath(_dir);

        // The first record each list shows at its top.
        var boxed = new Dictionary<string, string>();
        foreach (var l in Lists)
        {
            ToTab(window, l.Tab);
            boxed[l.Name] = KeyOf(Tree(window, l.View).Items.Cast<object>().Select(RecordOf).First(r => r != null)!);
        }
        foreach (var l in Lists)
        {
            var folders = (IList)typeof(ModPack).GetProperty(l.Folders)!.GetValue(pack)!;
            folders.Add(FolderDef(folders.GetType().GetGenericArguments()[0], "Box", boxed[l.Name]));
        }
        PackRepository.Save(pack, _dir);
        vm.OpenPackFromPath(_dir);
        Settle(window);
        return boxed;
    }

    /// <summary>A folder of the pack's own kind for a list, holding some records and some folders.</summary>
    private static object FolderDef(Type kind, string name, string? key, params object[] inside)
    {
        var def = Activator.CreateInstance(kind)!;
        kind.GetProperty("Name")!.SetValue(def, name);
        if (key != null)
            ((List<string>)kind.GetProperties().Single(p => p.PropertyType == typeof(List<string>)).GetValue(def)!).Add(key);
        var folders = (IList)kind.GetProperty("Folders")!.GetValue(def)!;
        foreach (var f in inside) folders.Add(f);
        return def;
    }

    // ── A rename keeps the folder ──────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void ARecordRenamedEitherWayStaysInItsFolder_InEveryList()
    {
        WindowHarness.Run(window =>
        {
            var boxed = Opened(window, out var vm);
            var renamed = new Dictionary<string, string>();
            var wrong = new List<string>();
            foreach (var l in Lists)
            {
                ToTab(window, l.Tab);
                var tv = Tree(window, l.View);
                var node = All(tv.Items).Single(r => RecordOf(r.Node) is { } rec && KeyOf(rec) == boxed[l.Name]).Node;
                var record = RecordOf(node)!;
                Pick(window, tv, node);
                if (!PageShows(window, l.Tab, record)) wrong.Add($"{l.Name}: picking its row does not open it");

                // Its name (F2), then its key (the pencil beside its runtime name), each as the window asks for it.
                vm.PromptForText = (_, _, now) => now + " two";
                vm.RenameItemCommand.Execute(null);
                vm.PromptForText = (_, _, _) => "renamed" + l.Name;
                vm.EditRuntimeNameCommand.Execute(null);
                Settle(window);
                string key = KeyOf(record);
                renamed[l.Name] = key;
                if (key == boxed[l.Name]) { wrong.Add($"{l.Name}: its key did not change ({key})"); continue; }

                // Undone and done again: the list is made again from the pack, and the record found where the pack has it.
                vm.Undo.Checkpoint();
                vm.UndoCommand.Execute(null);
                Settle(window);
                vm.RedoCommand.Execute(null);
                Settle(window);
                string? at = PathOf(Tree(window, l.View), r => KeyOf(r) == key);
                _out.WriteLine($"{l.Name}: {boxed[l.Name]} -> {key}, after undo and redo in '{at}'");
                if (at != "Box") wrong.Add($"{l.Name}: renamed, it is in '{at}' after an undo and a redo");
            }

            // Saved, and opened again.
            vm.PromptForText = null;
            Assert.True(vm.SavePack());
            vm.OpenPackFromPath(_dir);
            Settle(window);
            foreach (var l in Lists)
            {
                if (!renamed.TryGetValue(l.Name, out var key) || key == boxed[l.Name]) continue;
                ToTab(window, l.Tab);
                string? at = PathOf(Tree(window, l.View), r => KeyOf(r) == key);
                if (at != "Box") wrong.Add($"{l.Name}: saved and opened again, it is in '{at}'");
            }
            Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
        });
    }

    // ── Where a new one goes, and that it is shown ─────────────────────────────────────────────────────────────────

    [Fact]
    public void NewOnesGoWhereTheButtonSays_AndAreShown_InEveryList()
    {
        WindowHarness.Run(window =>
        {
            var boxed = Opened(window, out var vm);
            var wrong = new List<string>();
            foreach (var l in Lists)
            {
                ToTab(window, l.Tab);
                var tv = Tree(window, l.View);
                object Boxed() => All(tv.Items).Single(r => RecordOf(r.Node) is { } rec && KeyOf(rec) == boxed[l.Name]).Node;

                // 1. The bar's Add, with a record in a folder picked and the search showing only it: the new one at the
                //    top of the list - not in the picked record's folder - and shown: the search let go, the list
                //    scrolled to it.
                Pick(window, tv, Boxed());
                var filter = FilterOf(tv);
                filter.FilterText = ((IFilterableTreeNode)Boxed()).FilterKey;
                Settle(window);
                var before = Records(tv);
                Click(window, BarButton(tv, "add"));
                var made = Records(tv).Except(before).ToList();
                if (made.Count != 1) { wrong.Add($"{l.Name}: the bar's Add made {made.Count}"); continue; }
                string? at = PathOf(tv, r => ReferenceEquals(r, made[0]));
                var row = All(tv.Items).Select(r => r.Node).First(n => ReferenceEquals(RecordOf(n), made[0]));
                Settle(window);
                var drawn = Row(tv, row);
                _out.WriteLine($"{l.Name}: Add -> '{at}', search '{filter.FilterText}', row {(drawn == null ? "none" : InView(tv, drawn) ? "in view" : "out of view " + Where(tv, drawn))}");
                if (at != "") wrong.Add($"{l.Name}: the bar's Add put the new one in '{at}', not at the top");
                if (drawn == null || !InView(tv, drawn)) wrong.Add($"{l.Name}: the bar's Add's new one is not shown");
                if (!PageShows(window, l.Tab, made[0])) wrong.Add($"{l.Name}: the bar's Add's new one is not the one open");

                // 2. A folder's own "+": in that folder, shown.
                filter.FilterText = "";
                var box = FolderNode(tv, "Box");
                box.GetType().GetProperty("IsExpanded")!.SetValue(box, false);
                Settle(window);
                before = Records(tv);
                var boxRow = Row(tv, box)!;
                ToolsOf(boxRow).Press("addHere");
                Settle(window);
                made = Records(tv).Except(before).ToList();
                if (made.Count != 1) { wrong.Add($"{l.Name}: the folder's own + made {made.Count}"); continue; }
                at = PathOf(tv, r => ReferenceEquals(r, made[0]));
                drawn = Row(tv, All(tv.Items).Select(r => r.Node).First(n => ReferenceEquals(RecordOf(n), made[0])));
                if (at != "Box") wrong.Add($"{l.Name}: the folder's own + put the new one in '{at}'");
                if (drawn == null || !InView(tv, drawn)) wrong.Add($"{l.Name}: the folder's own +'s new one is not shown");

                // 3. Duplicate on a record in a folder: the copy beside it.
                before = Records(tv);
                var original = Row(tv, Boxed());
                if (original == null) { wrong.Add($"{l.Name}: no row for the boxed record"); continue; }
                ToolsOf(original).Press("duplicate");
                made = Records(tv).Except(before).ToList();
                if (made.Count != 1) wrong.Add($"{l.Name}: Duplicate made {made.Count}");
                else if (PathOf(tv, r => ReferenceEquals(r, made[0])) is var dup && dup != "Box")
                    wrong.Add($"{l.Name}: Duplicate put the copy in '{dup}', not beside the original");

                // 4. The bar's new folder with a folder picked: at the top. The folder's own: inside it.
                int Folders(string? under) => All(tv.Items).Count(r => Kids(r.Node) != null && (under == null ? r.Path == "" : r.Path == under));
                Pick(window, tv, FolderNode(tv, "Box"));
                int top = Folders(null), inBox = Folders("Box");
                Click(window, BarButton(tv, "folder"));
                if (Folders(null) != top + 1 || Folders("Box") != inBox)
                    wrong.Add($"{l.Name}: the bar's new folder, with Box picked, went into Box");
                ToolsOf(Row(tv, FolderNode(tv, "Box"))!).Press("folderHere");
                Settle(window);
                if (Folders("Box") != inBox + 1) wrong.Add($"{l.Name}: the folder's own new folder is not in it");
                else if (tv.SelectedItem is not { } picked || Kids(picked) == null || Row(tv, picked) is not { } fresh || !InView(tv, fresh))
                    wrong.Add($"{l.Name}: the folder's own new folder is not picked and shown");
            }
            Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
        });
    }

    // ── A folder's colour ──────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The mean of a strip, how far it leans to red from grey.</summary>
    private static double Redness(TreeViewItem row)
    {
        var strip = (FrameworkElement)row.Template.FindName("Bd", row);
        int w = (int)Math.Ceiling(strip.ActualWidth), h = (int)Math.Ceiling(strip.ActualHeight);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
            dc.DrawRectangle(new VisualBrush(strip) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, w, h) },
                             null, new Rect(0, 0, w, h));
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var px = new byte[w * h * 4];
        bitmap.CopyPixels(px, w * 4, 0);
        // The row's right half: clear of its words and its own buttons.
        double sum = 0; int n = 0;
        for (int y = 2; y < h - 2; y++)
            for (int x = w / 2; x < w - 4; x++)
            {
                int i = (y * w + x) * 4;
                sum += px[i + 2] - (px[i] + px[i + 1]) / 2.0;
                n++;
            }
        return sum / n;
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Neon")]
    public void AFoldersColourIsOnItsRow_FainterDownItsTree_AndSaved(string theme)
    {
        WindowHarness.Run(window =>
        {
            var was = ThemeManager.Current;
            try
            {
                ThemeManager.Apply(ThemeManager.All.First(t => t.Name == theme));
                var vm = (MainViewModel)window.DataContext;
                var pack = PackRepository.CreateEmpty("folders.colour");
                foreach (var name in new[] { "inBox", "inInner", "outside" }) pack.Variables.Add(new PackVariableDef { Name = name });
                pack.VariableFolders.Add((VariableFolderDef)FolderDef(typeof(VariableFolderDef), "Box", "inBox",
                    FolderDef(typeof(VariableFolderDef), "Inner", "inInner")));
                PackRepository.Save(pack, _dir);
                vm.OpenPackFromPath(_dir);
                ToTab(window, MainTab.Variables);
                var tv = Tree(window, "VariableTreeView");
                TreeViewItem RowOf(string key) => Row(tv, All(tv.Items).Single(r => RecordOf(r.Node) is { } rec && KeyOf(rec) == key).Node)!;
                OpenTo(tv, All(tv.Items).Single(r => RecordOf(r.Node) is { } rec && KeyOf(rec) == "inInner").Node);
                Settle(window);
                double plain = Redness(RowOf("outside"));

                // Red, from the folder's right-click menu.
                var boxRow = Row(tv, FolderNode(tv, "Box"))!;
                var owner = Descendants<FrameworkElement>(boxRow).First(e => e.ContextMenu != null);
                var menu = owner.ContextMenu!;
                // Opened as a right-click opens it (ContextMenuService: on the row, then open): its items act on the
                // folder they were opened on, and an item of a menu never opened has none.
                menu.PlacementTarget = owner;
                menu.IsOpen = true;
                Settle(window);
                var red = Flatten(menu.Items).OfType<MenuItem>().Single(m => (m.Tag as string) == "#E5484D");
                red.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                menu.IsOpen = false;
                Settle(window);
                _out.WriteLine($"menu's context {red.DataContext?.GetType().Name ?? "none"}; folder colour saved as '{pack.VariableFolders[0].Color}' / view '{vm.Pack.VariableFolders.FirstOrDefault()?.Color}'");

                double box = Redness(Row(tv, FolderNode(tv, "Box"))!), inBox = Redness(RowOf("inBox")),
                       inner = Redness(Row(tv, FolderNode(tv, "Box/Inner"))!), inInner = Redness(RowOf("inInner")),
                       outside = Redness(RowOf("outside"));
                _out.WriteLine($"{theme}: plain {plain:F1}; box {box:F1}, in it {inBox:F1}, Inner {inner:F1}, in Inner {inInner:F1}, outside {outside:F1}");
                Assert.True(box - plain > 12, $"the folder's own row is not red: {box:F1} against {plain:F1}");
                Assert.True(inBox - plain > 3 && inBox < box - 3, $"a record in it is not a fainter red: {inBox:F1} (folder {box:F1})");
                Assert.True(Math.Abs(inner - inBox) < 2, $"a folder in it is not as faint as a record beside it: {inner:F1} against {inBox:F1}");
                Assert.True(inInner - plain > 1 && inInner < inBox - 1.5, $"a record a level further down is not fainter still: {inInner:F1} (one up {inBox:F1})");
                Assert.True(Math.Abs(outside - plain) < 1, $"a record outside the folder took its colour: {outside:F1}");

                // Saved with the pack, and drawn again from it.
                Assert.True(vm.SavePack());
                var saved = JObject.Parse(File.ReadAllText(Path.Combine(_dir, PackRepository.ManifestFileName)));
                Assert.Equal("#E5484D", (string?)saved["variableFolders"]?[0]?["color"]);
                Assert.Null(saved["variableFolders"]?[0]?["folders"]?[0]?["color"]);
                vm.OpenPackFromPath(_dir);
                ToTab(window, MainTab.Variables);
                tv = Tree(window, "VariableTreeView");
                Assert.True(Redness(Row(tv, FolderNode(tv, "Box"))!) - plain > 12, "opened again, the folder lost its colour");

                // None, from the same menu: the rows as they were.
                owner = Descendants<FrameworkElement>(Row(tv, FolderNode(tv, "Box"))!).First(e => e.ContextMenu != null);
                menu = owner.ContextMenu!;
                menu.PlacementTarget = owner;
                menu.IsOpen = true;
                Settle(window);
                Flatten(menu.Items).OfType<MenuItem>().Single(m => (m.Tag as string) == "").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                menu.IsOpen = false;
                Settle(window);
                Assert.True(Math.Abs(Redness(Row(tv, FolderNode(tv, "Box"))!) - plain) < 1, "No colour left the folder red");
            }
            finally { ThemeManager.Apply(was); }
        });
    }

    private static IEnumerable<object> Flatten(ItemCollection items)
    {
        foreach (var item in items)
        {
            yield return item;
            if (item is MenuItem m)
                foreach (var inner in Flatten(m.Items)) yield return inner;
        }
    }
}
