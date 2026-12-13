using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using SMSModForge.Model;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>
/// "Where it's used" at the foot of each tab's record (Arco's visual round 2: "add more hotlinks everywhere? They
/// should always show on the bottom to not be too intrusive, so the Music tab needs fixing"): on the Characters,
/// NPCs, Places, Dialogues, Scenes, SFX, Effects and Quests tabs, the record's list is drawn under everything else in
/// it, names what uses the record, and goes there when clicked; and the Music tab's own list is at its foot too.
/// Measured in the drawn window, in both looks.
/// </summary>
[Trait("Speed", "Slow")]   // builds a real window; see CLAUDE.md
public sealed class RecordUsesBoxTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-uses-" + Guid.NewGuid().ToString("N"));

    public RecordUsesBoxTests(ITestOutputHelper o) { _out = o; Directory.CreateDirectory(_dir); }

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

    private static NodeActionDef Action(string type, string key, string value)
        => new() { Type = type, Params = new Dictionary<string, string> { [key] = value } };

    private string Saved()
    {
        var pack = PackRepository.CreateEmpty("uses.pack");
        pack.Characters.Add(new CharacterDef { Key = "ann", Name = "Ann", DisplayName = "Ann" });
        var chat = new DialogueDef { Key = "Chat", DisplayName = "Chat" };
        var line = new DialogueNodeDef { Id = 1, Text = "Hi.", Actor = "ann" };
        line.ActionsOnStart.Add(Action(NodeActionTypes.ActivateScene, "scene", "Kiss"));
        line.ActionsOnStart.Add(Action(NodeActionTypes.PlaySFX, "clip", "Boom"));
        line.ActionsOnStart.Add(Action(NodeActionTypes.PlayEffect, Shared.Effects.EffectParam, "Rain"));
        chat.Nodes.Add(line);
        chat.RootNodeIds.Add(1);
        pack.Dialogues.Add(chat);
        pack.Dialogues.Add(new DialogueDef { Key = "Other", DisplayName = "Other" });

        var rule = new UpdateRuleDef { Key = "Rule", DisplayName = "Rule" };
        rule.Actions.Add(Action(NodeActionTypes.Quest, Shared.QuestVocabulary.QuestParam, "Errand"));
        rule.Actions.Add(Action(NodeActionTypes.PlayDialogue, "dialogue", "Other"));
        rule.Actions.Add(Action(NodeActionTypes.RunActionSet, Shared.ActionSets.SetParam, "Greeting"));
        pack.ActionSets.Add(new ActionSetDef { Key = "Greeting", DisplayName = "Greeting" });
        pack.IntegrationRules.Add(rule);

        var dock = new PlaceDef { Key = "Dock", InternalName = "Dock", DisplayName = "Dock" };
        var stand = new GameObjectDef { Name = "Stand" };
        stand.Npcs.Add(new NpcPlacementDef { Npc = "Guard" });
        dock.GameObjects.Add(stand);
        pack.Places.Add(dock);
        pack.MapButtons.Add(new MapButtonDef { Label = "To the dock", Target = "Dock", District = "Seaside" });
        pack.Npcs.Add(new NpcDef { Key = "Guard", DisplayName = "Guard" });
        pack.Scenes.Add(new SceneDef { Key = "Kiss", DisplayName = "Kiss" });
        pack.Sfx.Add(new SfxDef { Key = "Boom", DisplayName = "Boom" });
        pack.Effects.Add(new EffectDef { Key = "Rain", DisplayName = "Rain" });
        pack.Quests.Add(new QuestDef { Key = "Errand", Title = "Errand" });
        pack.Music.Add(new MusicDef { Key = "Theme", DisplayName = "Theme" });
        PackRepository.Save(pack, _dir);
        return _dir;
    }

    private static void Settle(Window window)
    {
        for (int i = 0; i < 3; i++) { WindowHarness.Pump(); window.UpdateLayout(); }
    }

    /// <summary>How far the box's top is above the lowest bottom of the rest of its record: 0 or less when nothing
    /// in the record is drawn under it.</summary>
    private static double Overlap(FrameworkElement box)
    {
        var panel = (Panel)VisualTreeHelper.GetParent(box);
        double top = box.TransformToAncestor(panel).TransformBounds(new Rect(box.RenderSize)).Top;
        double lowest = panel.Children.OfType<FrameworkElement>()
            .Where(c => !ReferenceEquals(c, box) && c.IsVisible && c.ActualHeight > 0)
            .Select(c => c.TransformToAncestor(panel).TransformBounds(new Rect(c.RenderSize)).Bottom)
            .DefaultIfEmpty(0).Max();
        return lowest - top;
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Neon")]
    public void EachRecordSaysWhereItIsUsed_AtItsFoot_AndGoesThere(string theme)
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
                var wrong = new List<string>();
                foreach (var (tab, box, select, used, wentTo) in new (int, string, Action, string, Func<bool>)[]
                {
                    (MainTab.Characters, "CharacterUsesBox", () => vm.PickCharacterRow(vm.Characters.Single(c => c.Key == "ann")),
                        "Chat", () => vm.SelectedTabIndex == MainTab.Dialogues && vm.SelectedDialogue?.Key == "Chat"),
                    (MainTab.Npcs, "NpcUsesBox", () => vm.SelectedNpc = vm.Npcs.Single(),
                        "Dock", () => vm.SelectedTabIndex == MainTab.Places && vm.SelectedPlace?.Key == "Dock"),
                    (MainTab.Places, "PlaceUsesBox", () => vm.SelectedPlace = vm.Places.Single(),
                        "To the dock", () => vm.SelectedTabIndex == MainTab.MapButtons),
                    (MainTab.Dialogues, "DialogueUsesBox", () => vm.SelectedDialogue = vm.Dialogues.Single(d => d.Key == "Other"),
                        "Rule", () => vm.SelectedTabIndex == MainTab.Integration && vm.SelectedIntegrationRule?.Key == "Rule"),
                    (MainTab.Scenes, "SceneUsesBox", () => vm.SelectedScene = vm.Scenes.Single(s => s.Key == "Kiss"),
                        "Chat", () => vm.SelectedTabIndex == MainTab.Dialogues && vm.SelectedDialogue?.Key == "Chat"),
                    (MainTab.Sfx, "SfxUsesBox", () => vm.SelectedSfx = vm.Sfx.Single(),
                        "Chat", () => vm.SelectedTabIndex == MainTab.Dialogues && vm.SelectedDialogue?.Key == "Chat"),
                    (MainTab.Fx, "EffectUsesBox", () => vm.SelectedEffect = vm.Effects.Single(),
                        "Chat", () => vm.SelectedTabIndex == MainTab.Dialogues && vm.SelectedDialogue?.Key == "Chat"),
                    (MainTab.Quests, "QuestUsesBox", () => vm.SelectedQuest = vm.Quests.Single(),
                        "Rule", () => vm.SelectedTabIndex == MainTab.Integration && vm.SelectedIntegrationRule?.Key == "Rule"),
                    (MainTab.Integration, "ActionSetUsesBox", () => vm.SelectedActionSet = vm.ActionSets.Single(),
                        "Rule", () => vm.SelectedActionSet == null && vm.SelectedIntegrationRule?.Key == "Rule"),
                })
                {
                    vm.SelectedTabIndex = tab;
                    Settle(window);
                    select();
                    Settle(window);
                    var shown = (FrameworkElement)window.FindName(box);
                    if (!shown.IsVisible || shown.ActualHeight <= 0) { wrong.Add($"{box} is not drawn"); continue; }
                    double overlap = Overlap(shown);
                    var links = Descendants<TextBlock>(shown).SelectMany(t => t.Inlines.OfType<Hyperlink>()).ToList();
                    string words = string.Join(" | ", links.Select(l => new TextRange(l.ContentStart, l.ContentEnd).Text));
                    _out.WriteLine($"{theme} {box}: {words}; the rest of the record ends {overlap:0.#} below its top");
                    if (overlap > 0.5) wrong.Add($"{box} is not at the foot of its record ({overlap:0.#} px of it is under its top)");
                    var link = links.FirstOrDefault(l => new TextRange(l.ContentStart, l.ContentEnd).Text.Contains(used));
                    if (link == null) { wrong.Add($"{box} does not name '{used}' ({words})"); continue; }
                    link.RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent, link));
                    Settle(window);
                    if (!wentTo()) wrong.Add($"{box}'s link to '{used}' went to tab {vm.SelectedTabIndex}");
                }

                // The Music tab's own list, at its foot too.
                vm.SelectedTabIndex = MainTab.Music;
                Settle(window);
                vm.SelectedMusic = vm.Music.Single();
                Settle(window);
                var music = (FrameworkElement)window.FindName("MusicUsesBox");
                double musicOverlap = Overlap(music);
                _out.WriteLine($"{theme} MusicUsesBox: the rest of the record ends {musicOverlap:0.#} below its top");
                if (!music.IsVisible || musicOverlap > 0.5) wrong.Add($"MusicUsesBox is not at the foot of its record ({musicOverlap:0.#})");
                Assert.Empty(wrong);
            }
            finally { Services.ThemeManager.Apply(before); }
        });
    }
}
