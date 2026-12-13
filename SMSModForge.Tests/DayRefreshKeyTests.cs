using SMSModForge.Shared;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>
/// A pack's day turns once for each of the game's days (2.0.0). Which day its daily refresh last ran for is kept as
/// the game's own count of days (<c>Core[DaysPassed]</c>), which only ever goes up within a playthrough. Until 2.0.0
/// it was the weekday (<c>Core[Day]</c>, 1-5), and the same weekday a week on read as "already turned": a pack whose
/// day had not turned for a while kept yesterday's values through the whole of the next day.
/// </summary>
public sealed class DayRefreshKeyTests
{
    private const int Never = DayRefreshKey.Never;

    [Fact]
    public void The_day_count_it_last_ran_for_being_today_s_means_the_day_has_turned()
    {
        Assert.True(DayRefreshKey.RefreshedFor(12, 3, daysPassed: 12, weekday: 3));
    }

    [Fact]
    public void Another_day_count_means_the_day_has_not_turned()
    {
        Assert.False(DayRefreshKey.RefreshedFor(11, 2, daysPassed: 12, weekday: 3));
    }

    [Fact]
    public void The_same_weekday_a_week_later_is_another_day()
    {
        // Wednesday of the week before, and Wednesday now.
        Assert.False(DayRefreshKey.RefreshedFor(10, 3, daysPassed: 15, weekday: 3));
        // Control: judged by the weekday alone, as until 2.0.0, the two read as the same day.
        Assert.True(DayRefreshKey.RefreshedFor(Never, 3, daysPassed: 15, weekday: 3));
    }

    [Fact]
    public void A_new_game_s_first_day_turns_and_its_count_of_0_is_a_day_like_any_other()
    {
        // The game counts its first day as 0 days passed (measured: the title's Core[DaysPassed] is 0, Day 1).
        Assert.False(DayRefreshKey.RefreshedFor(Never, 0, daysPassed: 0, weekday: 1));
        Assert.True(DayRefreshKey.RefreshedFor(0, 1, daysPassed: 0, weekday: 1));
        Assert.False(DayRefreshKey.RefreshedFor(0, 1, daysPassed: 1, weekday: 2));
    }

    [Fact]
    public void A_save_from_before_the_count_was_kept_is_judged_by_its_weekday_until_its_day_next_turns()
    {
        // Made after the pack's Thursday had turned: still Thursday.
        Assert.True(DayRefreshKey.RefreshedFor(Never, 4, daysPassed: 33, weekday: 4));
        // Made before it had: owed.
        Assert.False(DayRefreshKey.RefreshedFor(Never, 3, daysPassed: 33, weekday: 4));
    }

    [Fact]
    public void A_save_with_no_record_of_either_owes_the_day()
    {
        Assert.False(DayRefreshKey.RefreshedFor(Never, 0, daysPassed: 7, weekday: 3));
    }

    [Fact]
    public void A_save_a_pack_has_records_for_from_further_on_than_the_game_s_owes_the_day()
    {
        // The game's save put back from an older copy beside the pack's newer file: the pack's day is not today's.
        Assert.False(DayRefreshKey.RefreshedFor(40, 2, daysPassed: 33, weekday: 2));
    }
}
