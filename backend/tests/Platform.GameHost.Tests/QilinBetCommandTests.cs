using Games.Qilin;
using Platform.GameHost.Games.Qilin;
using Platform.Infrastructure.Games.Qilin;

namespace Platform.GameHost.Tests;

/// <summary>
/// A Kỳ Lân bet is for the round taking bets when it is read — the client names none (docs/HOP-DONG-QILIN.md §5.4). A request read off
/// the socket before that round opened was clicked in another round (queued behind a stall while its own closed and the next opened):
/// it is refused, never debited in a round the player had not seen. The bets the socket tests place right after a 904 are taken.
/// </summary>
public sealed class QilinBetCommandTests
{
    private static readonly DateTimeOffset Opens = new(2026, 11, 6, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(-1, true)]
    [InlineData(-5_000, true)]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(20_000, false)]
    public void A_request_read_before_the_round_opened_is_not_for_it(int readAfterOpeningMs, bool refused)
    {
        var round = new QilinRoundRecord(
            1, 7, QilinRoundStatus.Open, 1_000, 100_000_000, RoundSchedule.Default.TimesFrom(Opens), null, null, null, 1, null);

        Assert.Equal(refused, QilinBetCommand.OpenedAfter(round, Opens.AddMilliseconds(readAfterOpeningMs)));
    }
}
