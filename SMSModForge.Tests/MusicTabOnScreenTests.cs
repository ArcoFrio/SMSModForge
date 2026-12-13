using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SMSModForge.Localization;
using SMSModForge.Model;
using SMSModForge.Services.Audio;
using SMSModForge.View.Controls;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>
/// The Music tab's new parts on screen (2026-12-08): a track played in place of one of the game's, the game's
/// own tracks listed beside the pack's, the marks of the part that loops as the strip draws them, and where
/// the track plays, a click away. Measured on the window built, never on the code's own sums.
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class MusicTabOnScreenTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-musictab-" + Guid.NewGuid().ToString("N"));

    public MusicTabOnScreenTests(ITestOutputHelper o)
    {
        _out = o;
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var inner in Descendants<T>(child)) yield return inner;
        }
    }

    private static void Press(Button b) => ((IInvokeProvider)new ButtonAutomationPeer(b).GetPattern(PatternInterface.Invoke)!).Invoke();

    /// <summary>A pack with one silent track of ten seconds, a line and a place's button that switch to it,
    /// and a line that switches to one of the game's.</summary>
    private void Prepare()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "Audio"));
        new AudioData(new[] { new float[8000 * 10] }, 8000).WriteWav(Path.Combine(_dir, "Audio", "calm.wav"));
        var pack = PackRepository.CreateEmpty("musictab.pack");
        pack.Music.Add(new MusicDef { Key = "calm", DisplayName = "Calm", AudioPath = "Audio/calm.wav" });
        var d = new DialogueDef { Key = "talk" };
        var node = new DialogueNodeDef { Id = 3 };
        node.ActionsOnStart.Add(new NodeActionDef { Type = NodeActionTypes.Music, Params = { ["music"] = "calm" } });
        d.Nodes.Add(node);
        var other = new DialogueNodeDef { Id = 4 };
        other.ActionsOnStart.Add(new NodeActionDef { Type = NodeActionTypes.Music, Params = { ["music"] = "Beach" } });
        d.Nodes.Add(other);
        pack.Dialogues.Add(d);
        var place = new PlaceDef { Key = "park" };
        place.NavigatorButtons.Add(new NavigatorButtonDef { Music = "calm" });
        pack.Places.Add(place);
        PackRepository.Save(pack, _dir);
    }

    private static SfxEditorViewModel Open(Window window, MainViewModel vm, string dir)
    {
        vm.OpenPackFromPath(dir);
        vm.SelectedTabIndex = MainTab.Music;
        vm.SelectedMusic = vm.Music.Single();
        WindowHarness.Pump();
        var editor = vm.MusicEditor!;
        for (int i = 0; i < 200 && editor.Current == null; i++) WindowHarness.Wait(TimeSpan.FromMilliseconds(20));
        Assert.NotNull(editor.Current);
        WindowHarness.Pump();
        window.UpdateLayout();
        return editor;
    }

    [Fact]
    public void PickingAGameTrack_ReplacesIt_AndTheGamesListSaysBy()
    {
        Prepare();
        WindowHarness.Run(window =>
        {
            var vm = (MainViewModel)window.DataContext;
            Open(window, vm, _dir);
            var box = (ComboBox)window.FindName("MusicReplacesBox");
            Assert.False(box.IsVisible, "control: the box is there before its tick");
            ((CheckBox)window.FindName("MusicReplacesTick")).IsChecked = true;
            WindowHarness.Pump();
            window.UpdateLayout();
            Assert.True(box.IsVisible, "the Plays in place of box is not on screen");
            Assert.Equal(VanillaMusic.All.Count + 1, box.Items.Count);

            // Picked as a person picks: the item in the box.
            box.SelectedItem = box.Items.Cast<GameTrackOption>().Single(o => o.Name == "Beach");
            WindowHarness.Pump();
            Assert.Equal("Beach", vm.Pack.Music.Single().Replaces);

            var list = Descendants<ListBox>((FrameworkElement)window.FindName("GameMusicPanel")).Single();
            var beach = list.Items.Cast<GameTrackRow>().Single(r => r.Name == "Beach");
            _out.WriteLine($"{beach.Name} / {beach.Note} / {beach.ChangedBy}; heading {vm.GameTracks.Heading}");
            Assert.Same(vm.SelectedMusic, beach.ChangeRecord);
            Assert.Equal(Loc.F("music.game.replacedBy", "name", "Calm"), beach.ChangedBy);
            Assert.Equal("Rich and Luxury", beach.Note);
            // The control: a track nobody replaces says nothing.
            Assert.Equal("", list.Items.Cast<GameTrackRow>().Single(r => r.Name == "Suburban").ChangedBy);

            // Saved under the name the game reads.
            Assert.True(vm.SavePack());
            Assert.Contains("\"replaces\": \"Beach\"", File.ReadAllText(Path.Combine(_dir, "modpack.json")));

            // None again: nothing is written.
            box.SelectedItem = box.Items.Cast<GameTrackOption>().First();
            WindowHarness.Pump();
            Assert.Null(vm.Pack.Music.Single().Replaces);
        });
    }

    /// <summary>
    /// The ▶ beside each of the game's tracks (2026-12-08): drawn whole in every row the list shows, and pressed as a
    /// person presses it, it plays that track's copy at the game's loudness and the line under the list says what
    /// plays; Stop takes the line away. The control: before any press the line is not on screen.
    /// SMSMODFORGE_SHOT_DIR: a picture of the list playing, in the run's theme.
    /// </summary>
    [Fact]
    public void TheGameTracksPlayButtons_AreInEveryRow_AndPlayTheirTrack()
    {
        Prepare();
        WindowHarness.Run(window =>
        {
            var vm = (MainViewModel)window.DataContext;
            Open(window, vm, _dir);
            var expander = (FrameworkElement)window.FindName("GameMusicPanel");
            var list = Descendants<ListBox>(expander).Single();
            var line = (FrameworkElement)window.FindName("GameMusicPlaying");
            Assert.False(line.IsVisible, "control: the playing line is shown before anything plays");

            Rect OnList(FrameworkElement e) => e.TransformToAncestor(list).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight));
            var listBox = new Rect(0, 0, list.ActualWidth, list.ActualHeight);
            int rows = 0;
            foreach (var row in list.Items.Cast<GameTrackRow>())
            {
                if (list.ItemContainerGenerator.ContainerFromItem(row) is not ListBoxItem item || !item.IsVisible) continue;
                var r = OnList(item);
                if (r.Bottom > listBox.Bottom || r.Top < 0) continue;      // part of the list scrolled out of sight
                var play = Descendants<Button>(item).Single(b => (b.Content as string) == "▶");
                Assert.True(play.IsVisible, $"{row.Name}: no ▶");
                var p = OnList(play);
                Assert.True(p.Width >= 14 && p.Height >= 14 && listBox.Contains(p), $"{row.Name}: the ▶ is {p}, the list {listBox}");
                rows++;
            }
            _out.WriteLine($"{rows} rows in sight, each with its ▶");
            Assert.True(rows >= 3, "fewer than three rows in sight");

            // Shower, pressed as a person presses it.
            var shower = list.Items.Cast<GameTrackRow>().Single(r => r.Name == "Shower");
            list.ScrollIntoView(shower);
            WindowHarness.Pump();
            window.UpdateLayout();
            var showerItem = (ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(shower);
            Press(Descendants<Button>(showerItem).Single(b => (b.Content as string) == "▶"));
            WindowHarness.Pump();
            window.UpdateLayout();
            Assert.Equal(VanillaMusic.PreviewOf("shower"), vm.MusicPreviewPlayer.LastPlayedFile);
            Assert.Equal(GameLoudness.Music(0.5f), vm.MusicPreviewPlayer.LastVolume!.Value, 4);
            Assert.True(line.IsVisible, "nothing says what plays");
            Assert.Contains("Shower", ((TextBlock)line).Text);
            var stop = (Button)window.FindName("GameMusicStop");
            Assert.True(stop.IsVisible, "no Stop beside it");

            if (Environment.GetEnvironmentVariable("SMSMODFORGE_SHOT_DIR") is { Length: > 0 } shots)
            {
                Directory.CreateDirectory(shots);
                string theme = Environment.GetEnvironmentVariable("SMSMODFORGE_TEST_THEME") ?? "Light";
                // The window drawn whole and the list's part cut out: an element rendered alone is drawn at its own
                // place in its parent, off a bitmap of its size.
                var root = (FrameworkElement)VisualTreeHelper.GetChild(window, 0);
                var rtb = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth), (int)Math.Ceiling(root.ActualHeight), 96, 96, PixelFormats.Pbgra32);
                rtb.Render(root);
                var at = expander.TransformToAncestor(root).TransformBounds(new Rect(0, 0, expander.ActualWidth, expander.ActualHeight));
                var cut = new Int32Rect((int)at.Left, (int)at.Top, Math.Min((int)at.Width, rtb.PixelWidth - (int)at.Left),
                                        Math.Min((int)at.Height, rtb.PixelHeight - (int)at.Top));
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(new CroppedBitmap(rtb, cut)));
                using var f = File.Create(Path.Combine(shots, $"music-game-tracks-{theme}.png"));
                png.Save(f);
            }

            Press(stop);
            WindowHarness.Pump();
            window.UpdateLayout();
            Assert.False(line.IsVisible, "the line stays after Stop");
        });
    }

    [Fact]
    public void TheLoopMarks_AreDrawnWhereTheyWereSet_AndGoWithTheLoopBox()
    {
        Prepare();
        WindowHarness.Run(window =>
        {
            var vm = (MainViewModel)window.DataContext;
            var editor = Open(window, vm, _dir);
            var buttons = Descendants<Button>(window).ToList();
            var from = buttons.Single(b => b.Command == editor.LoopFromCursorCommand);
            var to = buttons.Single(b => b.Command == editor.LoopToCursorCommand);
            Assert.True(from.IsVisible, "Loop from here is not on screen");

            // The spot picked, then the button - each after the window has caught up, as a person's click is.
            // (A press is queued and runs on the window's next pass.)
            editor.Cursor = 2;
            WindowHarness.Pump();
            Press(from);
            WindowHarness.Pump();
            editor.Cursor = 7.5;
            WindowHarness.Pump();
            Press(to);
            WindowHarness.Pump();
            editor.Cursor = 0.3;   // the red spot away from both marks
            WindowHarness.Pump();
            Assert.Equal(2, vm.Pack.Music.Single().LoopFrom);
            Assert.Equal(7.5, vm.Pack.Music.Single().LoopTo);

            // Where the marks are drawn: the columns in the theme's warning ink, under the ruler.
            var strip = Descendants<SfxStrip>(window).Single();
            strip.UpdateLayout();
            int w = (int)strip.ActualWidth, h = (int)strip.ActualHeight;
            var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(strip);
            var px = new byte[w * 4];
            bmp.CopyPixels(new Int32Rect(0, h - 8, w, 1), px, w * 4, 0);
            var ink = ((SolidColorBrush)strip.FindResource(Services.ThemeManager.KeyWarning)).Color;
            var marks = Enumerable.Range(0, w).Where(x =>
                Math.Abs(px[x * 4 + 2] - ink.R) < 12 && Math.Abs(px[x * 4 + 1] - ink.G) < 12 && Math.Abs(px[x * 4] - ink.B) < 12).ToList();
            _out.WriteLine($"strip {w} px wide; warning ink at {string.Join(",", marks)}");
            Assert.NotEmpty(marks);
            double length = editor.Length;
            Assert.Contains(marks, x => Math.Abs(x - 2 / length * w) <= 2);
            Assert.Contains(marks, x => Math.Abs(x - 7.5 / length * w) <= 2);
            Assert.DoesNotContain(marks, x => x > 10 && Math.Abs(x - 2 / length * w) > 2 && Math.Abs(x - 7.5 / length * w) > 2);

            // Unticked, the track does not loop: no marks, no buttons; the marks are kept for when it does.
            var loops = Descendants<CheckBox>(window).Single(c => c.IsVisible && c.GetBindingExpression(ToggleButton_IsChecked)?.ParentBinding.Path.Path == nameof(MusicViewModel.Loops));
            ((IToggleProvider)new CheckBoxAutomationPeer(loops).GetPattern(PatternInterface.Toggle)!).Toggle();
            WindowHarness.Pump();
            window.UpdateLayout();
            Assert.False(vm.Pack.Music.Single().Loop ?? true);
            Assert.False(from.IsVisible, "Loop from here is still on screen for a track that does not loop");
            Assert.False(editor.HasLoopPart);
            Assert.Equal(2, vm.Pack.Music.Single().LoopFrom);
        });
    }

    private static readonly DependencyProperty ToggleButton_IsChecked = System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty;

    [Fact]
    public void WhereItPlays_ListsTheLineAndTheButton_AndAClickGoesThere()
    {
        Prepare();
        WindowHarness.Run(window =>
        {
            var vm = (MainViewModel)window.DataContext;
            Open(window, vm, _dir);
            var box = (GroupBox)window.FindName("MusicUsesBox");
            Assert.True(box.IsVisible, "the Where it plays panel is not on screen");
            Assert.Equal(2, vm.SelectedMusicUses.Count);   // the line to Beach is not this track's

            var list = (ItemsControl)window.FindName("MusicUsesList");
            var links = Descendants<TextBlock>(list).SelectMany(t => t.Inlines.OfType<Hyperlink>()).ToList();
            Assert.Equal(2, links.Count);
            var line = links.Single(l => ((MusicUseRow)l.DataContext).Use.Kind == Services.MusicUses.Kind.Switches);
            line.RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent, line));
            WindowHarness.Pump();
            WindowHarness.Wait(TimeSpan.FromMilliseconds(200));
            Assert.Equal(MainTab.Dialogues, vm.SelectedTabIndex);
            Assert.Equal("talk", vm.SelectedDialogue?.Key);
            Assert.Equal(3, vm.SelectedNode?.Id);

            // Switched to somewhere new while the author was away: read again when the tab is opened.
            vm.Pack.IntegrationRules.Add(new UpdateRuleDef { Key = "night", Actions =
                { new NodeActionDef { Type = NodeActionTypes.Music, Params = { ["music"] = "calm" } } } });
            vm.SelectedTabIndex = MainTab.Music;
            WindowHarness.Pump();
            Assert.Equal(3, vm.SelectedMusicUses.Count);
        });
    }
}
