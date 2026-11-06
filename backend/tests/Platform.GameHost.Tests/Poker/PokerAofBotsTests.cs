using Games.Poker.Aof;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.GameHost.Games.Poker.Aof;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Poker;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.Ledger.Tests.Poker.PokerWorld;

namespace Platform.GameHost.Tests.Poker;

/// <summary>
/// Poker AOF's bots on a real database (docs/THIET-KE-POKER-AOF.md §10): a bot waits at each group where nobody plays — and no hand is dealt
/// to bots alone; a person sits down with one; the bot moves when its turn comes, from what its seat sees; turned off, every bot leaves with
/// its stack back in its wallet.
/// </summary>
public sealed class PokerAofBotsTests(PostgresFixture fixture)
{
    private const long BotFunds = 10_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Bots_wait_at_every_group_sit_with_a_person_move_in_turn_and_leave_when_turned_off()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(Ct);
        await world.AsOwnerAsync(
            """
            UPDATE game.poker_bot_settings
               SET enabled = true, join_min_ms = 0, join_max_ms = 0, think_min_ms = 300, think_max_ms = 300, hands_min = 50, hands_max = 50
             WHERE game_id = 426
            """);
        var bots = new List<TestPlayer>();
        for (var i = 0; i < 20; i++)
        {
            bots.Add(await world.Players.PlayerAsync(BotFunds, Ct));
        }

        var director = new PokerAofBots(
            world.Store, new FixedReserve([.. bots.Select(b => new CardBotRow(b.Id, 0, $"bot{b.Id}", $"Bot {b.Id}", BotFunds))]), new SeededSource(5), TimeZoneInfo.Utc, NullLogger.Instance);

        // Each look seats at most four: four looks, two seconds apart on the clock it is given, wait one bot at each of the sixteen groups.
        var (_, start) = await world.Store.LookAsync(Ct);
        for (var look = 0; look < 5; look++)
        {
            var (tables, _) = await world.Store.LookAsync(Ct);
            await director.StepAsync(tables, start + (PokerAofBots.SeatingEvery * look), Ct);
        }

        Assert.Equal(16, await db.ScalarAsync<long>("SELECT count(*) FROM game.poker_seat WHERE left_at IS NULL AND machine AND bought_in"));
        Assert.Equal(16, await db.ScalarAsync<long>(
            "SELECT count(DISTINCT (t.level, t.capacity)) FROM game.poker_seat AS s JOIN game.poker_table AS t ON t.id = s.table_id WHERE s.left_at IS NULL"));

        // Bots alone deal nothing.
        foreach (var tableId in await TablesAsync(db))
        {
            Assert.Null(await world.Store.DealAsync(lease, tableId, new SeededSource(1), new SeededSource(2), Ct));
        }

        // A person who comes to the two-seat group of level 1 sits with its waiting bot; the bot (the button, first to act heads-up) folds a
        // weak hole when its turn comes, from its own view.
        var table = await world.TableAsync(1, 2, Ct);
        var person = await world.SeatedAsync(table, 1_000_000, 0, Ct);
        var hand = await world.DealAsync(lease, table, 0, "7♣ 2♦", "A♠ A♥");
        var (now, clock) = await world.Store.LookAsync(Ct);
        Assert.Contains(now, t => t.HandId == hand && t.TurnMachine);
        await director.StepAsync(now, clock, Ct);
        Assert.Equal(2, await db.ScalarAsync<short>($"SELECT action FROM game.poker_hand_seat WHERE hand_id = {hand} AND seat_no = 1"));
        Assert.Equal(1, await db.ScalarAsync<long>($"SELECT count(*) FROM game.poker_action WHERE hand_id = {hand} AND command_id = 'bot-{hand}-1'"));
        await world.CloseAndSettleAsync(lease, hand);
        Assert.Equal(1_000_000 + 250, await world.MainAsync(person) + await world.StackAsync(person));

        // Off: every bot leaves at the next look, its stack back in its wallet.
        await world.AsOwnerAsync("UPDATE game.poker_bot_settings SET enabled = false WHERE game_id = 426");
        var (after, _) = await world.Store.LookAsync(Ct);
        await director.StepAsync(after, start + TimeSpan.FromMinutes(1), Ct);
        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM game.poker_seat WHERE left_at IS NULL AND machine"));
        foreach (var bot in bots)
        {
            Assert.Equal(0, await world.StackAsync(bot));
        }

        Assert.Equal(20 * BotFunds - 250, (await Task.WhenAll(bots.Select(world.MainAsync))).Sum());
    }

    private static async Task<long[]> TablesAsync(TestDatabase db) =>
        [.. (await db.ScalarAsync<string>("SELECT string_agg(id::text, ',') FROM game.poker_table WHERE status = 1")).Split(',').Select(long.Parse)];

    private sealed class FixedReserve(IReadOnlyList<CardBotRow> bots) : ICardBotReserve
    {
        public Task<IReadOnlyList<CardBotRow>> ReadAsync(CancellationToken cancellationToken) => Task.FromResult(bots);
    }
}
