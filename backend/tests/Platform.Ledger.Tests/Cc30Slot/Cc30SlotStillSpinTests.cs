using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.KhungLong;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Cc30Slot;

/// <summary>
/// The paid spin that moves nothing: it pays back exactly its bet, in a version that keeps no pool (Khủng Long, 633). Every posting of
/// it nets to zero, and the ledger takes no transaction of nothing (PostingRules.Normalize) — so it is written without one, exactly as
/// it was drawn. Found by playing the version on the real client (2026-12-28): each such spin failed, nothing written, and the client
/// asked again for another draw. A version with a jackpot never meets it: a spin always feeds a pool.
/// </summary>
public sealed class Cc30SlotStillSpinTests(PostgresFixture fixture)
{
    private const long Funds = 10_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly ICc30Slot Slot = Cc30Slots.Of(KhungLongGame.Gid)!;

    /// <summary>The cheapest plain bet of the ladder.</summary>
    private static readonly CoinBet Bet = KhungLongGame.Ladder.At(1, KhungLongGame.Ladder.FirstExtraKey)!.Value;

    [Fact]
    public async Task A_spin_that_pays_back_exactly_its_bet_is_played_as_it_was_drawn_and_moves_nothing()
    {
        var purpose = StillPurpose();
        var drawn = Slot.Spin(Bet, Cc30SlotCarries.None, Cc30SlotLevers.None, Draws(purpose));
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, Draws(purpose), KhungLongGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var house = await world.HouseAsync(Ct);
        var order = await world.SpinOrderAsync(player, Bet.Id, Ct);

        var result = await world.Store.SpinAsync(order, Ct);

        // 🔴 The very spin that was drawn, never another one: a store that drew again until money moved would throw away every spin
        // that pays exactly its bet, and the version would pay less than its rules were measured at.
        var played = result.Played ?? throw new Xunit.Sdk.XunitException($"The paid spin was refused: {result.Refusal}.");
        Assert.Equal((order.SessionId, 1, Bet.TotalBet, drawn.Next is null), (played.SessionId, played.Version, played.Paid, played.Finished));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(drawn.Shown), JsonNode.Parse(played.Shown)));

        // Nothing moved, and the books say nothing of it; the session and its step stand.
        Assert.Equal((Funds, house), (await world.BalanceAsync(player.Main, Ct), await world.HouseAsync(Ct)));
        Assert.Equal(0L, await world.TransactionsAsync(played.SessionId));
        Assert.Equal(
            $"{Bet.TotalBet}:{Bet.TotalBet}:1:0:0:0",
            await db.ScalarAsync<string>(
                $"SELECT s.total_bet || ':' || t.won || ':' || t.command || ':' || t.contribution || ':' || t.top_up || ':' || t.jackpot_won FROM game.cc30_slot_session AS s JOIN game.cc30_slot_step AS t ON t.session_id = s.id WHERE s.id = {played.SessionId}"));

        // The same command again — from the same seat, or from another socket under a session id of its own — is answered from its step.
        foreach (var again in new[] { order, order with { SessionId = await world.Store.NextSessionIdAsync(Ct), PublicId = Guid.NewGuid() } })
        {
            var answer = (await world.Store.SpinAsync(again, Ct)).Played!;
            Assert.Equal((played.SessionId, played.PublicId, played.Paid), (answer.SessionId, answer.PublicId, answer.Paid));
        }

        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.cc30_slot_session"));

        // The session goes on as any other: what its later steps pay reaches the wallet, each in its own transaction.
        var later = await world.PlayOutAsync(player, 0, Ct);
        Assert.Equal(Funds + later.Sum(step => step.Paid), await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(later.Count(step => step.Paid > 0), await world.AssertBooksBalanceAsync());
    }

    [Fact]
    public async Task A_player_who_cannot_pay_the_bet_is_refused_a_spin_that_would_move_nothing()
    {
        // The balance is read under the wallet's lock before anything is drawn, whichever way the spin would have been written.
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, Draws(StillPurpose()), KhungLongGame.Gid);
        var player = await world.Players.PlayerAsync(Bet.TotalBet - 1, Ct);

        var result = await world.Store.SpinAsync(await world.SpinOrderAsync(player, Bet.Id, Ct), Ct);

        Assert.Equal(Cc30SlotRefusal.InsufficientFunds, result.Refusal);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.cc30_slot_session"));
    }

    [Fact]
    public async Task One_command_sent_many_times_at_once_plays_once_whichever_way_it_is_written()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, Draws(StillPurpose()), KhungLongGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var order = await world.SpinOrderAsync(player, Bet.Id, Ct);
        var orders = new List<Cc30SpinOrder>();
        for (var i = 0; i < 8; i++)
        {
            orders.Add(order with { SessionId = await world.Store.NextSessionIdAsync(Ct), PublicId = Guid.NewGuid() });
        }

        var answers = await Task.WhenAll(orders.Select(sent => world.Store.SpinAsync(sent, Ct)));

        var session = await db.ScalarAsync<long>("SELECT min(id) FROM game.cc30_slot_session");
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.cc30_slot_session"));
        Assert.All(answers, answer => Assert.Equal(session, answer.Played?.SessionId));
        Assert.Equal(Funds - Bet.TotalBet + answers[0].Played!.Paid, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task The_books_reconcile_over_a_spin_that_moved_nothing_and_not_over_one_that_hides_money()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Cc30SlotWorld.CreateAsync(db, Ct, Draws(StillPurpose()), KhungLongGame.Gid);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var still = await world.SpinAsync(player, Bet.Id, Ct);
        await world.PlayOutAsync(player, 0, Ct);
        await world.OrderAsync(player, KhungLongOrders.Nothing, null);
        var lost = await world.SpinAsync(player, Bet.Id, Ct);
        Assert.Equal((Bet.TotalBet, 0L, 1L), (still.Paid, lost.Paid, await world.TransactionsAsync(lost.SessionId)));

        Assert.Empty(await StepViolationsAsync(db));

        // A paid spin without a transaction is right only when its own figures say nothing moved: a coin more, and it is named.
        await AsOwnerAsync(db, $"UPDATE game.cc30_slot_step SET won = won + 1 WHERE session_id = {still.SessionId} AND version = 1");
        Assert.Equal([still.SessionId], await StepViolationsAsync(db));

        // And one that lost says it paid its bet back: its transaction, which took the bet, is still there.
        await AsOwnerAsync(db, $"UPDATE game.cc30_slot_step SET won = won - 1 WHERE session_id = {still.SessionId} AND version = 1");
        await AsOwnerAsync(db, $"UPDATE game.cc30_slot_step SET won = {Bet.TotalBet} WHERE session_id = {lost.SessionId} AND version = 1");
        Assert.Equal([lost.SessionId], await StepViolationsAsync(db));
    }

    /// <summary>A repeatable source: the same draws for the store as for the rules asked beforehand.</summary>
    private static SeededRandom Draws(int purpose) => new(KhungLongGame.Gid, Bet.TotalBet, new DateOnly(2026, 12, 28), purpose);

    /// <summary>The first sequence of draws whose paid spin pays back exactly its bet: found by the rules, so a change of the odds only finds another.</summary>
    private static int StillPurpose()
    {
        for (var purpose = 0; purpose < 100_000; purpose++)
        {
            if (Slot.Spin(Bet, Cc30SlotCarries.None, Cc30SlotLevers.None, Draws(purpose)) is { Pop: null } step && step.Won == Bet.TotalBet)
            {
                return purpose;
            }
        }

        throw new Xunit.Sdk.XunitException("No paid spin in 100,000 pays back exactly its bet.");
    }

    /// <summary>The sessions the check of a step against its transaction names.</summary>
    private static async Task<long[]> StepViolationsAsync(TestDatabase db)
    {
        var reconciler = new LedgerReconciler(
            db.App,
            new OutboxMonitor(db.App),
            Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance);
        var report = await reconciler.RunAsync(Ct);
        return [.. report.Violations.Where(v => v.Check == ReconciliationCheck.Cc30SlotStepMovedAsItSays).Select(v => v.Subject!.Value).Distinct().Order()];
    }

    /// <summary>A write no role of the game may make, as the owner with the triggers off: what a broken row looks like.</summary>
    private static async Task AsOwnerAsync(TestDatabase db, string sql)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var write = new NpgsqlCommand(sql, connection, transaction))
        {
            Assert.Equal(1, await write.ExecuteNonQueryAsync(Ct));
        }

        await transaction.CommitAsync(Ct);
    }
}
