using SMSModForge.Services.Audio;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>Sounds already read are kept up to a size, not a number (2.1.0): 64 tracks read out could be several GB.</summary>
public sealed class AudioReadingsTests
{
    private static AudioData Sound(int kilobytes) => new(new[] { new float[kilobytes * 128], new float[kilobytes * 128] }, 44100);

    [Fact]
    public void The_longest_unused_goes_first_and_the_size_holds()
    {
        var kept = new AudioReadings(300 << 10);
        kept.Keep("a", Sound(100)); kept.Keep("b", Sound(100)); kept.Keep("c", Sound(100));
        Assert.Equal(300 << 10, kept.Bytes);
        Assert.NotNull(kept.Find("A"));      // a path's case is nothing on Windows; used again, so no longer the oldest
        kept.Keep("d", Sound(100));
        Assert.Null(kept.Find("b"));
        Assert.NotNull(kept.Find("a")); Assert.NotNull(kept.Find("c")); Assert.NotNull(kept.Find("d"));
        Assert.Equal(300 << 10, kept.Bytes);
    }

    [Fact]
    public void One_larger_than_the_room_is_kept_while_it_is_the_newest()
    {
        var kept = new AudioReadings(300 << 10);
        kept.Keep("a", Sound(100));
        kept.Keep("long", Sound(900));
        Assert.Null(kept.Find("a"));
        Assert.NotNull(kept.Find("long"));
        kept.Keep("b", Sound(100));
        Assert.Null(kept.Find("long"));
        Assert.Equal(100 << 10, kept.Bytes);
    }

    [Fact]
    public void The_same_one_read_again_counts_once()
    {
        var kept = new AudioReadings(300 << 10);
        var second = Sound(50);
        kept.Keep("a", Sound(100)); kept.Keep("a", second);
        Assert.Same(second, kept.Find("a"));
        Assert.Equal(50 << 10, kept.Bytes);
    }
}
