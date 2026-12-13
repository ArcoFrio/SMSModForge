using System.Linq;
using SMSModForge.Model;
using SMSModForge.View;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>
/// Who stands behind a Dialogues row, in what order and in what clothes (2.0.0, View/DialogueBusts): in the order
/// they first speak as the dialogue plays from its start, each once, in the outfit their first line names.
/// </summary>
public sealed class DialogueSpeakersTests
{
    private static DialogueNodeDef Line(int id, string actor, string outfit = "", params int[] children)
    {
        var node = new DialogueNodeDef { Id = id, Actor = actor, Outfit = outfit };
        node.Children.AddRange(children);
        return node;
    }

    [Fact]
    public void SpeakersComeInTheOrderTheDialoguePlays_NotTheOrderItsLinesAreKept()
    {
        // Kept as Bleu, Rosa, Kiki; played as Rosa (1), then Bleu (2), then Kiki (3).
        var d = new DialogueDef();
        d.Nodes.Add(Line(2, "bleu", "", 3));
        d.Nodes.Add(Line(1, "rosa", "", 2));
        d.Nodes.Add(Line(3, "kiki"));
        d.RootNodeIds.Add(1);
        Assert.Equal(new[] { "rosa", "bleu", "kiki" }, DialogueBusts.Speakers(d).Select(s => s.Actor));
    }

    [Fact]
    public void EachSpeakerIsThereOnce_InTheOutfitOfTheirFirstLine()
    {
        var d = new DialogueDef();
        d.Nodes.Add(Line(1, "rosa", "", 2));
        d.Nodes.Add(Line(2, "bleu", "$bleuWears", 3));
        d.Nodes.Add(Line(3, "Rosa", "beach"));
        d.RootNodeIds.Add(1);
        var speakers = DialogueBusts.Speakers(d);
        // Rosa's later change of clothes is not what she first speaks in; a variable's outfit is not known yet.
        Assert.Equal(new[] { ("rosa", ""), ("bleu", "") }, speakers.ToArray());
    }

    [Fact]
    public void ANarratorsLinesHaveNobody_AndLinesNoPathReachesComeLast()
    {
        var d = new DialogueDef();
        d.Nodes.Add(Line(9, "kiki"));             // reached by nothing
        d.Nodes.Add(Line(1, "", "", 2));          // a voice nobody plays
        d.Nodes.Add(Line(2, "rosa"));
        d.RootNodeIds.Add(1);
        Assert.Equal(new[] { "rosa", "kiki" }, DialogueBusts.Speakers(d).Select(s => s.Actor));
    }
}
