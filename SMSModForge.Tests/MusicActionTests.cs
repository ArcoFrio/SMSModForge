using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SMSModForge.Localization;
using SMSModForge.Model;
using SMSModForge.Services;
using SMSModForge.Shared;
using SMSModForge.Validation;
using SMSModForge.ViewModel;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>
/// The Music action (2.0.0), which took Switch music's place: packs that have the old one, the fields each choice shows, what
/// Validate says. What it does to a track is heard in the in-game suite (Q6).
/// </summary>
public sealed class MusicActionTests
{
    private static NodeActionDef Old(string track) => new() { Type = NodeActionTypes.SwitchMusic, Params = { ["music"] = track } };

    /// <summary>The old action on a line, in a dice branch, in a set, on a quest's task and on a screen's button.</summary>
    private static ModPack PackWithTheOldOne()
    {
        var pack = PackRepository.CreateEmpty("music.pack");
        pack.Music.Add(new MusicDef { Key = "calm", AudioPath = "calm.ogg" });
        var node = new DialogueNodeDef { Id = 1, Text = "hi" };
        node.ActionsOnStart.Add(Old("calm"));
        node.ActionsOnFinish.Add(new NodeActionDef { Type = NodeActionTypes.DiceRoll, Branches = new List<DiceBranchDef> { new() { Chance = 100, Action = Old("Beach") } } });
        pack.Dialogues.Add(new DialogueDef { Key = "d", Nodes = { node }, RootNodeIds = { 1 } });
        pack.ActionSets.Add(new ActionSetDef { Key = "s", Actions = { Old("$song") } });
        var quest = new QuestDef { Key = "q" };
        quest.Tasks.Add(new QuestTaskDef { Key = "t", Actions = { Old("") } });
        pack.Quests.Add(quest);
        return pack;
    }

    private static NodeActionDef[] Of(ModPack pack) => new[]
    {
        pack.Dialogues[0].Nodes[0].ActionsOnStart[0], pack.Dialogues[0].Nodes[0].ActionsOnFinish[0].Branches[0].Action,
        pack.ActionSets[0].Actions[0], pack.Quests[0].Tasks[0].Actions[0],
    };

    [Fact]
    public void Switch_music_becomes_Music_and_switches_to_the_same_track()
    {
        var pack = PackWithTheOldOne();
        Assert.All(Of(pack), a => Assert.Equal("SwitchMusic", a.Type));
        var report = PackMigration.Apply(pack);
        Assert.Equal(4, Assert.Single(report.Changes, c => c.What == Loc.T("migration.musicAction")).Count);
        Assert.All(Of(pack), a => Assert.Equal("Music", a.Type));
        Assert.Equal(new[] { "switch calm", "switch Beach", "switch $song", "stop " },
                     Of(pack).Select(a => a.Params["do"] + " " + a.Params.GetValueOrDefault("music")));
        Assert.DoesNotContain(PackMigration.Apply(pack).Changes, c => c.What == Loc.T("migration.musicAction"));
        // Nothing lost and nothing for Validate to say about what worked before.
        Assert.DoesNotContain(PackValidator.Validate(pack, Path.GetTempPath()), i => i.Code is "action.paramMusicMissing" or "action.notANumber" or "action.unknownType");
        // The track's list of where it plays, and its rename, follow the new one.
        Assert.Single(MusicUses.Of(pack, "calm"));
        Assert.Equal(1, ReferenceRenamer.Rename(pack, RefKind.Music, "calm", "quiet"));
        Assert.Equal("quiet", Of(pack)[0].Params["music"]);
    }

    [Fact]
    public void Opening_a_pack_writes_nothing_and_its_first_save_keeps_the_original()
    {
        string dir = Path.Combine(Path.GetTempPath(), "smsmodforge-music-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            PackRepository.Save(PackWithTheOldOne(), dir);
            string manifest = Path.Combine(dir, "modpack.json"), original = File.ReadAllText(manifest);
            Assert.Contains("SwitchMusic", original);
            var pack = PackRepository.Load(dir);
            Assert.Equal(original, File.ReadAllText(manifest));
            PackRepository.Save(pack, dir);
            Assert.DoesNotContain("SwitchMusic", File.ReadAllText(manifest));
            Assert.Contains(Directory.GetFiles(dir), f => PackMigration.IsBackup(Path.GetFileName(f)) && File.ReadAllText(f) == original);
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    [Fact]
    public void Each_choice_shows_its_own_fields()
    {
        var def = new NodeActionDef { Type = NodeActionTypes.Music };
        var row = new NodeActionViewModel(def, null);
        string[] Shown(string does)
        {
            row.ParamRows.First(r => r.Key == "do").Value = does;
            return row.ParamRows.Where(r => r.IsShown && r.Key != "do").Select(r => r.Key).ToArray();
        }
        Assert.Equal(new[] { "music", "fade" }, Shown(MusicDo.Switch));
        Assert.Equal(new[] { "resume", "fade" }, Shown(MusicDo.Back));
        Assert.Equal(new[] { "loudness", "seconds" }, Shown(MusicDo.Loudness));
        Assert.Equal(new[] { "speed", "seconds" }, Shown(MusicDo.Speed));
        Assert.Equal(new[] { "muffle", "seconds" }, Shown(MusicDo.Muffle));
        foreach (string one in new[] { MusicDo.Pause, MusicDo.Continue, MusicDo.Stop }) Assert.Equal(new[] { "seconds" }, Shown(one));
        Assert.Empty(Shown(MusicDo.Restart));
        Assert.DoesNotContain(NodeActionTypes.SwitchMusic, NodeActionTypes.All);
        Assert.Contains(NodeActionTypes.Music, NodeActionTypes.All);
    }

    private static string[] Codes(params (string Key, string Value)[] p)
    {
        var pack = PackRepository.CreateEmpty("music.pack");
        pack.IntegrationRules.Add(new UpdateRuleDef { Key = "r", Actions = { InGameSuitePacks.Act(NodeActionTypes.Music, p) } });
        return PackValidator.Validate(pack, Path.GetTempPath()).Select(i => i.Code).Where(c => c is "action.paramMusicMissing" or "action.notANumber").ToArray();
    }

    [Fact]
    public void Validate_says_when_it_switches_to_nothing_or_by_no_number()
    {
        Assert.Empty(Codes(("do", "switch"), ("music", "Beach"), ("fade", "2.5")));
        Assert.Empty(Codes(("do", "switch"), ("music", "Beach"), ("fade", "$long")));
        Assert.Equal(new[] { "action.paramMusicMissing" }, Codes(("do", "switch")));
        Assert.Equal(new[] { "action.paramMusicMissing" }, Codes());
        Assert.Equal(new[] { "action.notANumber" }, Codes(("do", "switch"), ("music", "Beach"), ("fade", "slowly")));
        Assert.Equal(new[] { "action.notANumber" }, Codes(("do", "loudness"), ("loudness", "half")));
        // What is left in a field the choice does not show is nobody's number.
        Assert.Empty(Codes(("do", "pause"), ("loudness", "half")));
    }

    [Fact]
    public void Percentages_are_what_they_say_and_stay_in_bounds()
    {
        Assert.Equal((0f, 0.5f, 3f, 3f), (MusicDo.LoudnessAt(-5), MusicDo.LoudnessAt(50), MusicDo.LoudnessAt(300), MusicDo.LoudnessAt(900)));
        Assert.Equal((0.5f, 1f, 2f), (MusicDo.SpeedAt(10), MusicDo.SpeedAt(100), MusicDo.SpeedAt(400)));
        Assert.Equal(MusicDo.Open, MusicDo.CutoffAt(0), 0);
        Assert.Equal(MusicDo.Closed, MusicDo.CutoffAt(1), 0);
        // Halfway is halfway in octaves.
        Assert.Equal(Math.Sqrt(MusicDo.Open * (double)MusicDo.Closed), MusicDo.CutoffAt(0.5f), 0);
    }
}
