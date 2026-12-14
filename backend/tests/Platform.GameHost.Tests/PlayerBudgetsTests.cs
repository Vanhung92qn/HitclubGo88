using Microsoft.Extensions.Time.Testing;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.GameHost.Games.TaiXiu.Classic;

namespace Platform.GameHost.Tests;

/// <summary>
/// The budgets a player spends across every socket it holds on a host (review P5.6, N-1 and N-7), on a clock the test moves.
/// The numbers are written out: chat's "2 at once, then one every 3 s", the 30 s between sweeps.
/// </summary>
public sealed class PlayerBudgetsTests
{
    private static readonly RequestBudget Chat = new("test chat", 2, TimeSpan.FromSeconds(3), PerPlayer: true);
    private static readonly RequestBudget Queries = new("test queries", 5, TimeSpan.FromSeconds(1), PerPlayer: true);

    [Fact]
    public void A_player_spends_its_burst_then_one_more_per_interval_whichever_socket_asks()
    {
        var clock = new FakeTimeProvider();
        var budgets = new PlayerBudgets(clock);

        Assert.True(budgets.TryTake(Chat, 7));
        Assert.True(budgets.TryTake(Chat, 7));
        Assert.False(budgets.TryTake(Chat, 7));
        clock.Advance(TimeSpan.FromMilliseconds(2_999));
        Assert.False(budgets.TryTake(Chat, 7));
        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.True(budgets.TryTake(Chat, 7));
        Assert.False(budgets.TryTake(Chat, 7));

        // Never more than the burst, however long it waited — here 20 s, six lines' worth, before any sweep.
        clock.Advance(TimeSpan.FromSeconds(20));
        Assert.True(budgets.TryTake(Chat, 7));
        Assert.True(budgets.TryTake(Chat, 7));
        Assert.False(budgets.TryTake(Chat, 7));
    }

    /// <summary>
    /// "Any thread": the work loops of a login's sixteen sockets run side by side, and a budget is the player's over all of
    /// them. Asked from sixteen threads at the same instant, exactly the burst is spent — without the bucket's lock two
    /// of them read the same tokens and both spend them (review P5.6 round 2, NR-4: no test had two threads).
    /// </summary>
    [Fact]
    public void Sixteen_sockets_of_a_player_asking_at_the_same_instant_spend_exactly_its_burst()
    {
        const int Sockets = 16;
        const int Players = 500;
        var budgets = new PlayerBudgets(new FakeTimeProvider());
        var spent = new int[Players];
        // Every thread at the gate, then all through it together: once for each player.
        using var gate = new Barrier(Sockets);
        var sockets = Enumerable.Range(0, Sockets)
            .Select(_ => new Thread(() =>
            {
                for (var player = 0; player < Players; player++)
                {
                    gate.SignalAndWait();
                    if (budgets.TryTake(Queries, player + 1))
                    {
                        Interlocked.Increment(ref spent[player]);
                    }
                }
            }))
            .ToList();
        sockets.ForEach(socket => socket.Start());
        sockets.ForEach(socket => socket.Join());

        Assert.All(spent, taken => Assert.Equal(Queries.Burst, taken));
    }

    /// <summary>
    /// Review P5.6, C-12: the statistics popup's arrows ask for one session a click, and each click waits for the last
    /// answer. At one request a second after the first five, a player browsing at an ordinary pace met the budget within
    /// seconds — and was told "Phiên chưa kết thúc" of finished sessions. Four a second is never refused; a flood still is.
    /// </summary>
    [Fact]
    public void A_player_browsing_sessions_at_four_a_second_is_never_over_the_query_budget_and_a_flood_still_is()
    {
        var clock = new FakeTimeProvider();
        var budgets = new PlayerBudgets(clock);

        // A minute of it.
        for (var request = 1; request <= 240; request++)
        {
            Assert.True(budgets.TryTake(TaiXiuClassicCommands.Queries, 7), $"Request {request} of a player browsing at four sessions a second was over the budget.");
            clock.Advance(TimeSpan.FromMilliseconds(250));
        }

        // Five a second is one too many for as long as it lasts: the five at once last some twenty requests, then one
        // request in five is refused.
        clock.Advance(TimeSpan.FromSeconds(10));
        var refused = 0;
        for (var request = 1; request <= 100; request++)
        {
            refused += budgets.TryTake(TaiXiuClassicCommands.Queries, 7) ? 0 : 1;
            clock.Advance(TimeSpan.FromMilliseconds(200));
        }

        Assert.InRange(refused, 15, 17);
    }

    [Fact]
    public void Each_player_and_each_budget_has_its_own()
    {
        var budgets = new PlayerBudgets(new FakeTimeProvider());
        Assert.True(budgets.TryTake(Chat, 7));
        Assert.True(budgets.TryTake(Chat, 7));
        Assert.False(budgets.TryTake(Chat, 7));

        Assert.True(budgets.TryTake(Chat, 8));
        Assert.True(budgets.TryTake(Queries, 7));
        Assert.Equal(3, budgets.Count);
    }

    [Fact]
    public void A_bucket_full_again_is_dropped_at_the_next_sweep_and_one_still_spent_is_kept()
    {
        var clock = new FakeTimeProvider();
        var budgets = new PlayerBudgets(clock);
        var slow = new RequestBudget("test slow", 2, TimeSpan.FromSeconds(20), PerPlayer: true);
        for (var player = 1; player <= 1_000; player++)
        {
            Assert.True(budgets.TryTake(Chat, player));
        }

        Assert.True(budgets.TryTake(slow, 7));
        Assert.True(budgets.TryTake(slow, 7));
        Assert.Equal(1_001, budgets.Count);

        // 30 s on: chat's buckets are full again (2 × 3 s) and say nothing a new one would not. The slow one is not — full
        // after 2 × 20 s — and holds the one request it earned, not the two of a new bucket.
        clock.Advance(TimeSpan.FromSeconds(30));
        Assert.True(budgets.TryTake(slow, 7));
        Assert.False(budgets.TryTake(slow, 7));
        Assert.Equal(1, budgets.Count);

        // A dropped bucket's player starts from a full one, as it would have had.
        Assert.True(budgets.TryTake(Chat, 1));
        Assert.True(budgets.TryTake(Chat, 1));
        Assert.False(budgets.TryTake(Chat, 1));
    }

    [Fact]
    public void Between_two_sweeps_nothing_is_dropped()
    {
        var clock = new FakeTimeProvider();
        var budgets = new PlayerBudgets(clock);
        Assert.True(budgets.TryTake(Chat, 1));

        clock.Advance(TimeSpan.FromMilliseconds(29_999));
        Assert.True(budgets.TryTake(Chat, 2));
        Assert.Equal(2, budgets.Count);
        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.True(budgets.TryTake(Chat, 3));
        // Player 1's is full again (6 s); player 2's was spent from a millisecond ago.
        Assert.Equal(2, budgets.Count);
    }
}
