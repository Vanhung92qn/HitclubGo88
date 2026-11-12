using Platform.Infrastructure.Games.Live.C5;

namespace Platform.Ledger.Tests.Live;

/// <summary>
/// Which round a C5 frame is about (docs/THIET-KE-LIVE.md §4.3): a win result (code 104) names its round only by its wire id, so it
/// is placed by that id — a late result lands on ITS round, never on the next one that has started betting —, a result naming no
/// round goes only to the newest round once that round has left betting, and a round is recorded open once per connection. Pure.
/// </summary>
public sealed class C5RoundTrackerTests
{
    [Fact]
    public void A_late_result_lands_on_its_own_round_not_on_the_next_one_already_betting()
    {
        var rounds = new C5RoundTracker();
        Assert.True(rounds.OnRoundUpdate(845968, "77784-1000", "betting"));
        rounds.OnRoundUpdate(845968, "77784-1000", "locked");
        Assert.True(rounds.OnRoundUpdate(845969, "77784-2000", "betting"));

        Assert.Equal(845968L, rounds.RoundOfResult(null, "77784-1000"));
        Assert.Equal(845969L, rounds.CurrentRound);
    }

    [Fact]
    public void A_result_whose_id_was_never_seen_is_not_placed()
    {
        var rounds = new C5RoundTracker();
        rounds.OnRoundUpdate(845968, "77784-1000", "showResults");

        Assert.Null(rounds.RoundOfResult(null, "77784-9999"));
    }

    [Fact]
    public void A_result_naming_no_round_goes_to_the_newest_round_only_once_it_has_left_betting()
    {
        var rounds = new C5RoundTracker();
        rounds.OnRoundUpdate(845969, "77784-2000", "betting");
        Assert.Null(rounds.RoundOfResult(null, null));

        rounds.OnRoundUpdate(845969, "77784-2000", "locked");
        Assert.Equal(845969L, rounds.RoundOfResult(null, null));
    }

    [Fact]
    public void A_result_naming_its_number_is_placed_on_that_number()
    {
        var rounds = new C5RoundTracker();

        Assert.Equal(845960L, rounds.RoundOfResult(845960, "77784-unknown"));
    }

    [Fact]
    public void A_round_is_recorded_open_once_per_connection()
    {
        var rounds = new C5RoundTracker();

        Assert.True(rounds.OnRoundUpdate(845968, "77784-1000", "betting"));
        Assert.False(rounds.OnRoundUpdate(845968, "77784-1000", "betting"));
        Assert.False(rounds.OnRoundUpdate(845968, "77784-1000", "locked"));
        Assert.False(rounds.OnRoundUpdate(845970, "77784-3000", "waiting"));
    }

    [Fact]
    public void Ids_learnt_from_the_history_place_their_results_and_the_oldest_are_forgotten()
    {
        var rounds = new C5RoundTracker();
        for (var number = 1L; number <= C5RoundTracker.MostKeys + 1; number++)
        {
            rounds.Learn($"77784-{number}", number);
        }

        Assert.Null(rounds.RoundOfResult(null, "77784-1"));
        Assert.Equal(2L, rounds.RoundOfResult(null, "77784-2"));
        Assert.Equal((long)C5RoundTracker.MostKeys + 1, rounds.RoundOfResult(null, $"77784-{C5RoundTracker.MostKeys + 1}"));
    }
}
