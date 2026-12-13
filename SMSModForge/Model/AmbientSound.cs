using System;
using System.IO;
using Newtonsoft.Json.Linq;

namespace SMSModForge.Model;

/// <summary>
/// One of the game's ambience sounds as measured from the running game (Resources/VanillaAmbience/sounds.json):
/// the clip, how loud its AudioSource plays it, and how far from the listener it sits (<see cref="GameLoudness.Ambience"/>).
/// </summary>
public sealed record AmbientSound(string Id, string File, double Length, float Volume, string Group,
                                  float SpatialBlend, float MinDistance, float ListenerDistance)
{
    private static JObject? _all;

    private static string Folder => System.IO.Path.Combine(AppContext.BaseDirectory, "VanillaAmbience");

    /// <summary>Where the clip is, beside the editor.</summary>
    public string ClipPath => System.IO.Path.Combine(Folder, File);

    /// <summary>The game's sound of that name ("beach", "rainOutside", ...), or null when the data has none.</summary>
    public static AmbientSound? Vanilla(string id)
    {
        try
        {
            _all ??= JObject.Parse(System.IO.File.ReadAllText(System.IO.Path.Combine(Folder, "sounds.json")));
            if (_all[id] is not JObject s) return null;
            return new AmbientSound(id, (string?)s["file"] ?? "", (double?)s["length"] ?? 0, (float?)s["volume"] ?? 1f,
                (string?)s["group"] ?? "Master", (float?)s["spatialBlend"] ?? 0f, (float?)s["minDistance"] ?? 1f,
                (float?)s["listenerDistance"] ?? 0f);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Newtonsoft.Json.JsonException)
        {
            return null;
        }
    }
}
