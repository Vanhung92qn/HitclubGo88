using Games.RongHo.Ktek;

namespace Games.RongHo.Tests.Ktek;

/// <summary>
/// The bundle's four phases read off the family's six instants. 🔴 The family's reveal and finish are ONE phase here (3):
/// a client sent a 4 would stay on the result screen and never reset (GameDefine3919.js:5-11 has no such state).
/// </summary>
public sealed class RongHoKtekPhasesTests
{
    private static readonly DateTimeOffset Opens = new(2026, 12, 27, 10, 0, 0, TimeSpan.FromHours(7));

    [Fact]
    public void A_round_lasts_thirty_seven_and_a_half_seconds()
    {
        Assert.Equal(TimeSpan.FromMilliseconds(37_500), RongHoKtekPhases.Length);
        var times = RongHoKtekPhases.Schedule.TimesFrom(Opens);
        Assert.Equal(Opens + TimeSpan.FromMilliseconds(3_500), times.Betting);
        Assert.Equal(Opens + TimeSpan.FromMilliseconds(20_500), times.Closes);
        Assert.Equal(Opens + TimeSpan.FromMilliseconds(21_500), times.Reveals);
        Assert.Equal(Opens + TimeSpan.FromMilliseconds(26_500), times.Settles);
        Assert.Equal(Opens + TimeSpan.FromMilliseconds(37_500), times.Ends);
    }

    [Theory]
    [InlineData(0, RongHoKtekPhase.Start, 3_500)]
    [InlineData(3_499, RongHoKtekPhase.Start, 3_500)]
    [InlineData(3_500, RongHoKtekPhase.Betting, 20_500)]
    [InlineData(20_499, RongHoKtekPhase.Betting, 20_500)]
    [InlineData(20_500, RongHoKtekPhase.Locked, 21_500)]
    [InlineData(21_499, RongHoKtekPhase.Locked, 21_500)]
    [InlineData(21_500, RongHoKtekPhase.Result, 37_500)]
    [InlineData(26_500, RongHoKtekPhase.Result, 37_500)]
    [InlineData(37_499, RongHoKtekPhase.Result, 37_500)]
    public void The_phase_and_the_end_it_counts_down_to(int afterOpen, RongHoKtekPhase phase, int endsAfterOpen)
    {
        var times = RongHoKtekPhases.Schedule.TimesFrom(Opens);
        var window = RongHoKtekPhases.PhaseAt(times, Opens + TimeSpan.FromMilliseconds(afterOpen));
        Assert.Equal(phase, window.Phase);
        Assert.Equal(Opens + TimeSpan.FromMilliseconds(endsAfterOpen), window.DeclaredEnd);
        Assert.True(window.Starts <= Opens + TimeSpan.FromMilliseconds(afterOpen));
    }

    /// <summary>The settlement falls inside the result phase: the money has moved before the next round opens.</summary>
    [Fact]
    public void The_money_moves_inside_the_result_phase()
    {
        var times = RongHoKtekPhases.Schedule.TimesFrom(Opens);
        Assert.Equal(RongHoKtekPhase.Result, RongHoKtekPhases.PhaseAt(times, times.Settles).Phase);
        Assert.True(times.Settles < times.Ends);
    }

    /// <summary>The client counts its 17 s from the start of the betting and stops exactly as the betting closes.</summary>
    [Fact]
    public void The_clients_own_countdown_ends_with_the_betting()
    {
        var times = RongHoKtekPhases.Schedule.TimesFrom(Opens);
        Assert.Equal(times.Closes, times.CountdownEnds);
        Assert.Equal(RoundSchedule.ClientCountdown, times.Closes - times.Betting);
    }
}
