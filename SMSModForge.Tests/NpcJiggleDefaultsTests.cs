using Newtonsoft.Json;
using SMSModForge.Model;
using SMSModForge.ViewModel;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>
/// A new NPC's jiggle is what its Default buttons put back (after 1.10.1, the author: "use the defaults that are
/// currently set with the buttons"). It started at the game's NPC preset (4 / 0.02 / 2 / 12 / 2 / 0.06, pixel snap on)
/// while each Default put back the busts' values (3 / -0.02 / 4 / 5 / 0.5 / 0.06, no snap) - "the value a new NPC
/// starts with", its tooltip said. An NPC already made keeps the numbers saved with it.
/// </summary>
public sealed class NpcJiggleDefaultsTests
{
    private static readonly string[] Fields = { "Speed", "Strength", "Frequency", "NoiseScale", "NoiseSpeed", "NoiseStrength", "Tint", "PixelSnap" };

    [Fact]
    public void ANewNpcStartsWhereEachDefaultPutsItBack()
    {
        var npc = new NpcViewModel(new NpcDef());
        string fresh = JsonConvert.SerializeObject(npc.Model.Jiggle);
        foreach (var field in Fields) npc.ResetJiggleCommand.Execute(field);
        Assert.Equal(fresh, JsonConvert.SerializeObject(npc.Model.Jiggle));

        // Control: a number changed is put back by its button, to where the new NPC started.
        npc.JiggleSpeed = 9;
        Assert.Equal(9, npc.Model.Jiggle.Speed);
        npc.ResetJiggleCommand.Execute("Speed");
        Assert.Equal(new NpcDef().Jiggle.Speed, npc.Model.Jiggle.Speed);
    }

    [Fact]
    public void AnNpcAlreadyMadeKeepsItsNumbers()
    {
        // As every pack writes an NPC: the whole jiggle block, the old preset in it.
        const string saved = "{\"key\":\"guard\",\"jiggle\":{\"speed\":4.0,\"strength\":0.02,\"frequency\":2.0,\"noiseScale\":12.0,"
                           + "\"noiseSpeed\":2.0,\"noiseStrength\":0.06,\"tint\":\"#FFFFFFFF\",\"pixelSnap\":true}}";
        var npc = JsonConvert.DeserializeObject<NpcDef>(saved, PackRepository.ManifestSettings)!;
        Assert.Equal(4f, npc.Jiggle.Speed);
        Assert.Equal(0.02f, npc.Jiggle.Strength);
        Assert.Equal(12f, npc.Jiggle.NoiseScale);
        Assert.True(npc.Jiggle.PixelSnap);
        // Control: one with no jiggle written starts where a new one does.
        var bare = JsonConvert.DeserializeObject<NpcDef>("{\"key\":\"guard\"}", PackRepository.ManifestSettings)!;
        Assert.Equal(JsonConvert.SerializeObject(new NpcDef().Jiggle), JsonConvert.SerializeObject(bare.Jiggle));
    }
}
