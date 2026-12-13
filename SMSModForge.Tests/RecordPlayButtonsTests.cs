using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using SMSModForge.Model;
using SMSModForge.Services;
using SMSModForge.Services.Audio;
using SMSModForge.View.Controls;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>
/// Arco's visual round 2, the Music and SFX tabs: "Play buttons on the records, for previewing quickly", and a track
/// left playing when the Music tab is left keeps playing, with "a small player with info on the music and a stop
/// button" at the window's top. Measured on the window built: what the player was asked to play, and what is drawn.
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class RecordPlayButtonsTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-playrows-" + Guid.NewGuid().ToString("N"));

    public RecordPlayButtonsTests(ITestOutputHelper o)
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

    private static void Settle(Window window) { WindowHarness.Pump(); window.UpdateLayout(); WindowHarness.Pump(); }

    private static void InLook(string theme, Action body)
    {
        var was = ThemeManager.Current;
        try
        {
            ThemeManager.Apply(ThemeManager.All.First(t => t.Name == theme));
            body();
        }
        finally { ThemeManager.Apply(was); }
    }

    /// <summary>Two tracks and two sounds, each a second of silence on disk.</summary>
    private void Prepare()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "Audio"));
        foreach (var name in new[] { "calm", "storm", "plap", "boom" })
            new AudioData(new[] { new float[8000] }, 8000).WriteWav(Path.Combine(_dir, "Audio", name + ".wav"));
        var pack = PackRepository.CreateEmpty("playrows.pack");
        pack.Music.Add(new MusicDef { Key = "calm", DisplayName = "Calm", AudioPath = "Audio/calm.wav" });
        pack.Music.Add(new MusicDef { Key = "storm", DisplayName = "Storm", AudioPath = "Audio/storm.wav" });
        pack.Sfx.Add(new SfxDef { Key = "plap", AudioPath = "Audio/plap.wav" });
        pack.Sfx.Add(new SfxDef { Key = "boom", AudioPath = "Audio/boom.wav" });
        pack.Dialogues.Add(new DialogueDef { Key = "talk" });
        PackRepository.Save(pack, _dir);
    }

    /// <summary>A record's row in a list, its buttons shown as the mouse over it shows them.</summary>
    private static RowTools ToolsOf(Window window, string list, Func<object, bool> record)
    {
        window.UpdateLayout();
        var row = Descendants<TreeViewItem>((TreeView)window.FindName(list))
            .Single(i => i.DataContext is UnitLeafNode leaf && record(leaf.Item));
        var tools = (RowTools)row.Template.FindName("rowTools", row);
        tools.Visibility = Visibility.Visible;
        Settle(window);
        return tools;
    }

    private static Button? PlayOn(RowTools tools)
        => tools.Children.OfType<Button>().FirstOrDefault(b => (string)b.Tag == "row:play");

    [Theory]
    [InlineData("Light")]
    [InlineData("Neon")]
    public void EachTrackAndSoundHasAPlayButtonOnItsRow_ThatPlaysThatOne_WithoutChoosingIt(string theme)
    {
        Prepare();
        WindowHarness.Run(window => InLook(theme, () =>
        {
            window.Width = 1600; window.Height = 1000;
            var vm = (MainViewModel)window.DataContext;
            vm.OpenPackFromPath(_dir);
            var player = vm.MusicPreviewPlayer;

            vm.SelectedTabIndex = MainTab.Music;
            vm.SelectedMusic = vm.Music.Single(m => m.Key == "calm");
            Settle(window);
            var tools = ToolsOf(window, "MusicTreeView", o => o is MusicViewModel { Key: "storm" });
            var play = PlayOn(tools);
            Assert.NotNull(play);
            Assert.True(play!.IsVisible && play.IsEnabled, "the track's play button is not there to press");
            Assert.False(string.IsNullOrEmpty(play.ToolTip as string), "the play button has no tip");
            // First of the row's buttons, before its Rename and Delete.
            Assert.Same(play, tools.Children.OfType<Button>().First(b => b.IsVisible));
            // The control: nothing has been asked to play yet.
            Assert.Null(player.LastPlayedFile);
            Press(play);
            Settle(window);
            _out.WriteLine($"{theme}: music row played {player.LastPlayedFile}");
            Assert.EndsWith("storm.wav", player.LastPlayedFile);
            Assert.Equal("calm", vm.SelectedMusic!.Key);

            vm.SelectedTabIndex = MainTab.Sfx;
            vm.SelectedSfx = vm.Sfx.Single(s => s.Key == "plap");
            Settle(window);
            var sound = PlayOn(ToolsOf(window, "SfxTreeView", o => o is SfxViewModel { Key: "boom" }));
            Assert.NotNull(sound);
            Press(sound!);
            Settle(window);
            _out.WriteLine($"{theme}: sound row played {player.LastPlayedFile}");
            Assert.EndsWith("boom.wav", player.LastPlayedFile);
            Assert.Equal("plap", vm.SelectedSfx!.Key);

            // The control: a list with nothing to play has no play button on its rows.
            vm.SelectedTabIndex = MainTab.Dialogues;
            Settle(window);
            var talk = ToolsOf(window, "DialogueTreeView", o => o is DialogueViewModel { Key: "talk" });
            Assert.Null(PlayOn(talk));
            Assert.NotEmpty(talk.Children.OfType<Button>());
        }));
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Neon")]
    public void ATrackLeftPlaying_KeepsPlaying_WithASmallPlayerAtTheTop_WhoseStopStopsIt(string theme)
    {
        Prepare();
        WindowHarness.Run(window => InLook(theme, () =>
        {
            window.Width = 1600; window.Height = 1000;
            var vm = (MainViewModel)window.DataContext;
            vm.OpenPackFromPath(_dir);
            var player = vm.MusicPreviewPlayer;
            var mini = (Border)window.FindName("MiniPlayer");

            vm.SelectedTabIndex = MainTab.Music;
            vm.SelectedMusic = vm.Music.Single(m => m.Key == "calm");
            Settle(window);
            Press(PlayOn(ToolsOf(window, "MusicTreeView", o => o is MusicViewModel { Key: "storm" }))!);
            Settle(window);
            Assert.True(player.IsPlaying);
            // The control: on the Music tab, which has its own Stop, there is none.
            Assert.False(mini.IsVisible, "the small player shows on the Music tab itself");

            vm.SelectedTabIndex = MainTab.Dialogues;
            Settle(window);
            Assert.True(player.IsPlaying, "leaving the Music tab stopped the track");
            Assert.True(mini.IsVisible, "no small player once the Music tab is left");
            string name = ((TextBlock)window.FindName("MiniPlayerName")).Text;
            string detail = ((TextBlock)window.FindName("MiniPlayerDetail")).Text;
            var box = mini.TransformToAncestor(window).TransformBounds(new Rect(0, 0, mini.ActualWidth, mini.ActualHeight));
            _out.WriteLine($"{theme}: \"{name}\" / \"{detail}\" at {box}");
            Assert.Equal("Storm", name);
            Assert.Contains("storm.wav", detail);
            Assert.Contains("0:01", detail);   // a second long
            Assert.True(box.Bottom < 60 && box.Width > 40, "the small player is not at the window's top");

            Press((Button)window.FindName("MiniPlayerStop"));
            Settle(window);
            Assert.False(player.IsPlaying, "its Stop did not stop the track");
            Assert.False(mini.IsVisible, "the small player stays after its Stop");

            // The control: a sound played on the SFX tab brings no small player.
            vm.SelectedTabIndex = MainTab.Sfx;
            Settle(window);
            Press(PlayOn(ToolsOf(window, "SfxTreeView", o => o is SfxViewModel { Key: "boom" }))!);
            Settle(window);
            Assert.True(player.IsPlaying);
            vm.SelectedTabIndex = MainTab.Dialogues;
            Settle(window);
            Assert.False(mini.IsVisible, "a sound brought up the music player");
            player.Stop();
        }));
    }
}
