using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using SMSModForge.Model;
using SMSModForge.Services;
using SMSModForge.View.Controls;
using SMSModForge.ViewModel;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>
/// The beach heard in a place's preview: it plays while the Places tab shows a pack place that keeps the beach's audio,
/// with the Ambient sound tick on and the window not minimized; not on another tab, not minimized, not on a place
/// without the setting, not with the tick off; one sound at full screen; and an undo of the setting stops it. Measured
/// from what the editor's one player was given (its Playing list), each with a control that comes out the other way.
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class PlaceAmbienceSoundTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-ambience-sound-" + Guid.NewGuid().ToString("N"));

    public PlaceAmbienceSoundTests() => Directory.CreateDirectory(_dir);

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    private void WritePack(bool beachKeeps, bool otherKeeps)
    {
        var pack = PackRepository.CreateEmpty("ambience-sound.pack");
        pack.Places.Add(new PlaceDef { Key = "beach", InternalName = "Beach", DisplayName = "Beach", KeepAudio = beachKeeps });
        pack.Places.Add(new PlaceDef { Key = "other", InternalName = "Other", DisplayName = "Other", KeepAudio = otherKeeps });
        PackRepository.Save(pack, _dir);
    }

    private static void Settle(Window window)
    {
        WindowHarness.Pump();
        window.UpdateLayout();
        WindowHarness.Pump();
    }

    private static void MarkSaved(MainViewModel vm)
        => typeof(MainViewModel).GetMethod("MarkSaved", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(vm, null);

    private static void Click(ToggleButton tick)
        => typeof(ButtonBase).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(tick, null);

    private static float Beach => GameLoudness.Ambience(AmbientSound.Vanilla("beach")!);

    private void Run(bool beachKeeps, bool otherKeeps, Action<MainWindow, MainViewModel, TabControl> body)
    {
        bool wasSound = EditorPrefs.PlaceAmbientSound;
        EditorPrefs.PlaceAmbientSound = true;
        try
        {
            WritePack(beachKeeps, otherKeeps);
            WindowHarness.Run(window =>
            {
                var vm = (MainViewModel)window.DataContext;
                window.Width = 1600;
                window.Height = 1000;
                try
                {
                    vm.OpenPackFromPath(_dir);
                    var tabs = (TabControl)window.FindName("MainTabs");
                    tabs.SelectedIndex = MainTab.Places;
                    WindowHarness.Pump();
                    vm.SelectedPlace = vm.Places.First(p => p.Key == "beach");
                    Settle(window);
                    body(window, vm, tabs);
                }
                finally
                {
                    window.LeaveFullScreen();
                    MarkSaved(vm);
                }
            });
        }
        finally { EditorPrefs.PlaceAmbientSound = wasSound; }
    }

    [Fact]
    public void TheBeachPlaysOnlyWithKeepBeachAudioAndTheSoundTick()
    {
        Run(beachKeeps: true, otherKeeps: false, (window, vm, tabs) =>
        {
            var (id, gain) = Assert.Single(vm.AmbiencePlayer.Playing);
            Assert.Equal("beach", id);
            Assert.Equal(Beach, gain);

            // Control: the tick off gives none, and on again gives the beach.
            var tick = (CheckBox)window.FindName("PlaceAmbientSound");
            Click(tick);
            Settle(window);
            Assert.False(vm.PlaceAmbientSound);
            Assert.Empty(vm.AmbiencePlayer.Playing);
            Click(tick);
            Settle(window);
            Assert.Single(vm.AmbiencePlayer.Playing);

            // Control: Keep beach audio off gives none.
            vm.SelectedPlace!.KeepAudio = false;
            Settle(window);
            Assert.Empty(vm.AmbiencePlayer.Playing);
            vm.SelectedPlace!.KeepAudio = true;
            Settle(window);
            Assert.Single(vm.AmbiencePlayer.Playing);
        });
    }

    [Fact]
    public void AnotherTabOrMinimizedStopsItAndBackStartsIt()
    {
        Run(beachKeeps: true, otherKeeps: false, (window, vm, tabs) =>
        {
            Assert.Single(vm.AmbiencePlayer.Playing);

            tabs.SelectedIndex = MainTab.Characters;
            Settle(window);
            Assert.Empty(vm.AmbiencePlayer.Playing);
            tabs.SelectedIndex = MainTab.Places;
            Settle(window);
            Assert.Single(vm.AmbiencePlayer.Playing);

            window.WindowState = WindowState.Minimized;
            Settle(window);
            Assert.Empty(vm.AmbiencePlayer.Playing);
            window.WindowState = WindowState.Normal;
            Settle(window);
            Assert.Single(vm.AmbiencePlayer.Playing);
        });
    }

    [Fact]
    public void AnotherPlaceWithoutItStopsIt()
    {
        Run(beachKeeps: true, otherKeeps: false, (window, vm, tabs) =>
        {
            Assert.Single(vm.AmbiencePlayer.Playing);
            vm.SelectedPlace = vm.Places.First(p => p.Key == "other");
            Settle(window);
            Assert.Empty(vm.AmbiencePlayer.Playing);
            vm.SelectedPlace = vm.Places.First(p => p.Key == "beach");
            Settle(window);
            Assert.Single(vm.AmbiencePlayer.Playing);
        });
    }

    [Fact]
    public void AGameLevelBeingExtendedPlaysNone()
    {
        Run(beachKeeps: true, otherKeeps: true, (window, vm, tabs) =>
        {
            Assert.Single(vm.AmbiencePlayer.Playing);
            vm.SelectedVanillaExtension = new VanillaPlaceExtensionViewModel(new VanillaPlaceExtensionDef { Source = "vanilla:14_Beach" });
            Settle(window);
            Assert.Null(vm.SelectedPlace);
            Assert.Empty(vm.AmbiencePlayer.Playing);
        });
    }

    [Fact]
    public void FullScreenPlaysOneSound()
    {
        Run(beachKeeps: true, otherKeeps: false, (window, vm, tabs) =>
        {
            Assert.Single(vm.AmbiencePlayer.Playing);
            int starts = vm.AmbiencePlayer.Starts;
            window.EnterFullScreen((PlacePreview)window.FindName("PlacePreviewMain"));
            Settle(window);
            Assert.NotNull(window.FullScreenPreview);
            Assert.Single(vm.AmbiencePlayer.Playing);
            Assert.Equal(starts, vm.AmbiencePlayer.Starts);   // it was not started again
            window.LeaveFullScreen();
            Settle(window);
            Assert.Single(vm.AmbiencePlayer.Playing);
        });
    }

    [Fact]
    public void UndoOfKeepBeachAudioStopsIt()
    {
        Run(beachKeeps: false, otherKeeps: false, (window, vm, tabs) =>
        {
            Assert.Empty(vm.AmbiencePlayer.Playing);   // control: not kept, none
            // Ticked as a person does, then undone with the real keys.
            vm.Undo.Checkpoint();
            Click(FindKeepBox(window));
            Settle(window);
            vm.Undo.Checkpoint();
            Assert.Single(vm.AmbiencePlayer.Playing);

            RealKeys.Press(window, Key.Z, ModifierKeys.Control);
            Settle(window);
            Assert.False(vm.SelectedPlace!.KeepAudio);
            Assert.Empty(vm.AmbiencePlayer.Playing);

            RealKeys.Press(window, Key.Y, ModifierKeys.Control);
            Settle(window);
            Assert.True(vm.SelectedPlace!.KeepAudio);
            Assert.Single(vm.AmbiencePlayer.Playing);
        });
    }

    private static CheckBox FindKeepBox(Window window)
    {
        foreach (var box in Visuals<CheckBox>(window))
            if (box.GetBindingExpression(ToggleButton.IsCheckedProperty)?.ParentBinding.Path.Path == "KeepAudio" && box.IsVisible) return box;
        throw new InvalidOperationException("The Keep beach audio box is not on the page.");
    }

    private static IEnumerable<T> Visuals<T>(DependencyObject parent) where T : DependencyObject
    {
        int n = VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < n; i++)
        {
            var c = VisualTreeHelper.GetChild(parent, i);
            if (c is T t) yield return t;
            foreach (var d in Visuals<T>(c)) yield return d;
        }
    }
}
