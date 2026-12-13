using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using SMSModForge.Rendering;
using FX = SMSModForge.Shared.Effects;

namespace SMSModForge.Model;

/// <summary>
/// Every particle effect the game has in its scene (Starmaker Story 1.8E), for the FX tab's list of them (2.0.0): where it
/// is, what it looks like, and its systems as the Debug bridge measured them, for the preview. Made by
/// Tools/Fx/game-effects-from-game.py from a game with no pack in it.
/// <para/>
/// What a minigame makes as it goes is not here: nothing of it exists when a pack loads, so there is nothing to change.
/// </summary>
public static class VanillaEffects
{
    /// <summary>One of them. <see cref="Path"/> is its object, from the scene's root; <see cref="Word"/> what it looks like
    /// (the text key fx.game.word.*).</summary>
    public sealed class Effect
    {
        internal Effect(string path, string word, JArray systems) { Path = path; Word = word; Systems = systems; }

        public string Path { get; }
        public string Word { get; }
        internal JArray Systems { get; }

        /// <summary>What an effect that changes it has as its template.</summary>
        public string TemplateId => FX.ChangeIdOf(Path);
    }

    private static readonly Lazy<(IReadOnlyList<Effect> All, Dictionary<string, Effect> ByPath, JObject Materials)> Data = new(Read);

    /// <summary>Where the data and its pictures are, beside the editor.</summary>
    internal static string Folder { get; } = System.IO.Path.Combine(AppContext.BaseDirectory, "VanillaEffects");

    /// <summary>Every one, in the order of their paths. Empty when the editor was built without the data.</summary>
    public static IReadOnlyList<Effect> All => Data.Value.All;

    public static Effect? Find(string? path) => path != null && Data.Value.ByPath.TryGetValue(path, out var e) ? e : null;

    private static (IReadOnlyList<Effect>, Dictionary<string, Effect>, JObject) Read()
    {
        try
        {
            var root = JObject.Parse(File.ReadAllText(System.IO.Path.Combine(Folder, "game-effects.json")));
            var all = ((JArray)root["effects"]!).OfType<JObject>()
                .Select(e => new Effect((string)e["path"]!, (string)e["word"]!, (JArray)e["systems"]!)).ToArray();
            return (all, all.ToDictionary(e => e.Path, StringComparer.Ordinal), (JObject)root["materials"]!);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Newtonsoft.Json.JsonException)
        {
            return (Array.Empty<Effect>(), new Dictionary<string, Effect>(), new JObject());
        }
    }

    private static readonly Dictionary<string, IReadOnlyList<GameParticleSystem>> Made = new(StringComparer.Ordinal);

    /// <summary>The effect's systems, its own first, ready to play. Empty for a path that is none of the game's.</summary>
    internal static IReadOnlyList<GameParticleSystem> SystemsOf(string? path)
    {
        if (Find(path) is not { } effect) return Array.Empty<GameParticleSystem>();
        lock (Made)
        {
            if (Made.TryGetValue(effect.Path, out var known)) return known;
            var made = effect.Systems.OfType<JObject>().Select(s =>
            {
                var d = (JObject)s.DeepClone();
                d["id"] = FX.GamePrefix + (string)d["path"]!;
                if (d["renderer"] is JObject r)
                    foreach (string slot in new[] { "material", "trailMaterial" })
                        if ((string?)r[slot] is { } name) r[slot] = Data.Value.Materials[name]!.DeepClone();
                return GameParticleSystem.From(d, null);
            }).ToArray();
            return Made[effect.Path] = made;
        }
    }
}
