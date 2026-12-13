namespace SMSModForge.ViewModel;

/// <summary>
/// The weather the place preview shows (2026-11-29, the author: "We could add weather in as toggleable as well, with a
/// button directly on the preview instead that changes between the weathers on the top right"): the game's two weathers,
/// each played in the place's own form (its Weather, Inside or Outside), or none. A way of looking, for the session
/// only (<see cref="MainViewModel.PlaceWeather"/>): never in the pack, never remembered between sessions.
/// </summary>
public enum PreviewWeather
{
    /// <summary>No weather: what the game shows on a day that is neither rainy nor snowy.</summary>
    Clear,
    /// <summary>The game's rainy day.</summary>
    Rain,
    /// <summary>The game's snowy day.</summary>
    Snow,
}
