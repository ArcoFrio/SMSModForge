using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NAudio.Vorbis;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>
/// The game's own seagulls, beach sound and weather, as the editor ships them (Resources/VanillaAmbience, made by
/// Tools/Ambience/ambience-from-game.py from the running game): each particle system of the eight is there with the
/// picture it draws, and each sound's clip decodes to the length the game reports.
/// </summary>
public sealed class VanillaAmbienceDataTests
{
    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "VanillaAmbience");

    private static readonly string[] SystemIds =
    {
        "seagulls", "rainOutside", "snowOutside", "windOutside",
        "rainInside", "rainInsideDrops", "snowInside", "windInside",
        "snowDriving", "windDriving", "windCar",
    };

    private static JObject Read(string name)
    {
        string path = Path.Combine(Folder, name);
        Assert.True(File.Exists(path), "not deployed beside the editor: " + path);
        return JObject.Parse(File.ReadAllText(path));
    }

    [Fact]
    public void EveryIdHasItsSystemAndPicture()
    {
        var systems = Read("systems.json");
        var problems = new System.Collections.Generic.List<string>();
        foreach (string id in SystemIds)
        {
            var s = systems[id] as JObject;
            if (s == null) { problems.Add(id + ": not in systems.json"); continue; }
            if (s["main"] == null || s["emission"] == null || s["shape"] == null || s["renderer"] == null)
                problems.Add(id + ": a block is missing (main, emission, shape or renderer)");
            if (s["gravity"] is not JArray g || g.Count != 3) problems.Add(id + ": no gravity [x, y, z]");
            var material = s["renderer"]?["material"] as JObject;
            if (material == null) { problems.Add(id + ": no material"); continue; }
            // What it draws: its material's picture, or the procedural glow, or - for a system whose own material
            // draws nothing (a flat one) - the picture its trails are drawn with.
            bool draws = false;
            foreach (var key in new[] { "material", "trailMaterial" })
            {
                var m = s["renderer"][key] as JObject;
                if (m == null) continue;
                string texture = (string)m["texture"];
                if (!string.IsNullOrEmpty(texture))
                {
                    if (!File.Exists(Path.Combine(Folder, texture))) problems.Add(id + ": " + key + " picture " + texture + " is not there");
                    else if (key == "material" || (bool?)s["modules"]?["trails"]?["enabled"] == true) draws = true;
                }
                else if ((string)m["textureName"] != null)
                    problems.Add(id + ": " + key + " names the picture " + (string)m["textureName"] + " but has no file");
                else if (key == "material" && ((string)m["shader"] ?? "").Contains("Procedural", StringComparison.OrdinalIgnoreCase))
                    draws = true;
            }
            if (!draws) problems.Add(id + ": draws nothing (no picture, not the procedural glow, no trail picture)");
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void EverySoundDecodesToItsLength()
    {
        var sounds = Read("sounds.json");
        foreach (string id in new[] { "beach", "rainOutside", "rainInside", "snowOutside", "snowInside" })
        {
            var s = sounds[id] as JObject;
            Assert.True(s != null, id + ": not in sounds.json");
            string file = Path.Combine(Folder, (string)s["file"]);
            Assert.True(File.Exists(file), id + ": clip " + file + " is not there");
            using var reader = new VorbisWaveReader(file);
            double length = (double)s["length"];
            Assert.True(Math.Abs(reader.TotalTime.TotalSeconds - length) <= 0.1,
                id + ": decodes to " + reader.TotalTime.TotalSeconds + " s, the game says " + length);
        }
    }

    /// <summary>
    /// Every picture a system draws - its material's and its trail material's - says how the game reads it, from the running
    /// game (the bridge's particles-json): its filter and how many smaller copies it has, and its texture block agrees. Control:
    /// the seagulls' picture (Point, 1) and the rain's (Bilinear, 7) differ, so a reader that gives one answer for all fails.
    /// </summary>
    [Fact]
    public void EveryPictureSaysHowTheGameReadsIt()
    {
        var systems = Read("systems.json");
        var problems = new System.Collections.Generic.List<string>();
        int pictures = 0;
        foreach (string id in SystemIds)
            foreach (var key in new[] { "material", "trailMaterial" })
            {
                if (systems[id]?["renderer"]?[key] is not JObject m || string.IsNullOrEmpty((string)m["texture"])) continue;
                pictures++;
                string filter = (string)m["textureFilter"];
                int mips = (int?)m["textureMipmaps"] ?? 0;
                if (filter is not ("Point" or "Bilinear" or "Trilinear")) problems.Add($"{id} {key}: filter {filter ?? "missing"}");
                if (mips < 1) problems.Add($"{id} {key}: {mips} copies");
                var info = m["textureInfo"]?["_MainTex"] as JObject;
                if (info == null) problems.Add($"{id} {key}: no textureInfo._MainTex");
                else if ((string)info["filter"] != filter || (int?)info["mipmaps"] != mips || (string)info["name"] != (string)m["textureName"])
                    problems.Add($"{id} {key}: textureInfo says {info["name"]} {info["filter"]} {info["mipmaps"]}");
            }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
        Assert.Equal(8, pictures);   // rain x2, wind trail x2, the drops' trail, the seagulls; the driving snow's and the car's wind trails
        Assert.Equal(("Point", 1), ((string)systems["seagulls"]["renderer"]["material"]["textureFilter"], (int)systems["seagulls"]["renderer"]["material"]["textureMipmaps"]));
        Assert.Equal(("Bilinear", 7), ((string)systems["rainOutside"]["renderer"]["material"]["textureFilter"], (int)systems["rainOutside"]["renderer"]["material"]["textureMipmaps"]));
    }

    [Fact]
    public void AMadeUpIdIsNotThere()
    {
        // The control: the lookups above would also pass on a reader that finds everything.
        Assert.Null(Read("systems.json")["nope"]);
        Assert.Null(Read("sounds.json")["nope"]);
        Assert.False(File.Exists(Path.Combine(Folder, "nope.ogg")));
    }
}
