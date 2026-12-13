using SMSModForge.Model;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>
/// The gain of one of the game's ambience sounds, on made-up values so the formula itself is held: volume, times the
/// mixer when it goes through Master, times the 3D level (Logarithmic rolloff, blended by spatialBlend).
/// </summary>
public sealed class GameLoudnessAmbienceTests
{
    private static AmbientSound Sound(float volume = 0.4f, string group = "Master", float blend = 0f, float min = 1f, float distance = 10f)
        => new("x", "x.ogg", 1.0, volume, group, blend, min, distance);

    [Fact]
    public void AFlatSoundIsItsVolumeTimesTheMixer()
    {
        Assert.Equal(0.4f * GameLoudness.Mixer, GameLoudness.Ambience(Sound(blend: 0f)), 5);
        // Control: not the bare volume.
        Assert.NotEqual(0.4f, GameLoudness.Ambience(Sound(blend: 0f)), 2);
    }

    [Fact]
    public void AFullyThreeDSoundIsHeardAtTheRolloffOfItsDistance()
    {
        float flat = GameLoudness.Ambience(Sound(blend: 0f));
        Assert.Equal(0.1f * flat, GameLoudness.Ambience(Sound(blend: 1f, min: 1f, distance: 10f)), 5);
        // Closer than its min distance it is not louder than flat.
        Assert.Equal(flat, GameLoudness.Ambience(Sound(blend: 1f, min: 5f, distance: 2f)), 5);
    }

    [Fact]
    public void ABlendInterpolates()
        => Assert.Equal(0.55f * GameLoudness.Ambience(Sound(blend: 0f)), GameLoudness.Ambience(Sound(blend: 0.5f, min: 1f, distance: 10f)), 5);

    [Fact]
    public void AGroupThatIsNotMasterSkipsTheMixer()
    {
        Assert.Equal(0.4f, GameLoudness.Ambience(Sound(group: "Music")), 5);
        // Control: Master does not.
        Assert.NotEqual(0.4f, GameLoudness.Ambience(Sound(group: "Master")), 2);
    }

    [Fact]
    public void NoDistanceAtAllIsNotNaN()
    {
        float flat = GameLoudness.Ambience(Sound(blend: 0f));
        Assert.Equal(flat, GameLoudness.Ambience(Sound(blend: 0f, min: 0f, distance: 0f)), 5);
        Assert.False(float.IsNaN(GameLoudness.Ambience(Sound(blend: 1f, min: 0f, distance: 0f))));
        Assert.False(float.IsNaN(GameLoudness.Ambience(Sound(blend: 0.5f, min: 0f, distance: 0f))));
    }
}
