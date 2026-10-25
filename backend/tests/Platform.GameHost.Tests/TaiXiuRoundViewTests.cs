using Games.TaiXiu;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.TaiXiu;

namespace Platform.GameHost.Tests;

/// <summary>
/// The round as a host reads it (<see cref="TaiXiuRoundView"/>), for what the bet writer asks of it: the moment a round
/// is SEEN to be no longer open (review P5.6 round 3, M3-2). Its reads are on a clock the test moves.
/// </summary>
public sealed class TaiXiuRoundViewTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);
    private static readonly DateTimeOffset Noon = new(2026, 10, 10, 12, 0, 0, TimeSpan.Zero);
    private static readonly RoundParameters Classic = new(TimeSpan.FromSeconds(50), TimeSpan.FromSeconds(15), 200, 1_000);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// A round is seen to leave "open" at the READ that shows it with another status — not before that read, however
    /// long ago the database changed — and at once when the view already shows another round as the newest.
    /// </summary>
    [Fact]
    public async Task A_round_is_seen_to_leave_open_at_the_read_that_shows_it_so()
    {
        var rounds = new ScriptedRounds();
        var open = new RoundRecord(10, 1, RoundStatus.Open, Classic, Noon, Noon + Classic.Betting, null, null, null, null, null);
        rounds.Show(open);
        var clock = new StagedClock(Noon);
        using var gate = new DatabaseGate(RealtimeMetrics.Unread, TimeProvider.System);
        await using var view = new TaiXiuRoundView(rounds, new DatabaseWork(new NoLedger(), TimeProvider.System, gate), clock, NullLogger<TaiXiuRoundView>.Instance);
        await view.StartAsync(Ct);
        await clock.AsleepAsync(1);
        Assert.Equal(open, view.Current);

        var left = view.LeftOpenAsync(open.Id, Ct);
        clock.Advance(TaiXiuRoundView.PollInterval);
        await clock.AsleepAsync(1);
        Assert.False(left.IsCompleted, "The round was read open again.");

        rounds.Show(open with { Status = RoundStatus.Closed, ClosedAt = open.ClosesAt, Dice = new Dice(2, 5, 6), Matched = 0 });
        Assert.False(left.IsCompleted, "The view has not read the close yet.");
        clock.Advance(TaiXiuRoundView.PollInterval);
        await left.WaitAsync(Patience, Ct);

        // Another round than the one the view shows: over, whatever became of it.
        await view.LeftOpenAsync(9, Ct).WaitAsync(Patience, Ct);

        // And one that stays open is waited for until the asker gives up.
        var next = new RoundRecord(11, 2, RoundStatus.Open, Classic, Noon, Noon + Classic.Betting, null, null, null, null, null);
        rounds.Show(next);
        await clock.AsleepAsync(1);
        clock.Advance(TaiXiuRoundView.PollInterval);
        await clock.AsleepAsync(1);
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var waiting = view.LeftOpenAsync(next.Id, patience.Token);
        Assert.False(waiting.IsCompleted);
        await patience.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
    }
}
