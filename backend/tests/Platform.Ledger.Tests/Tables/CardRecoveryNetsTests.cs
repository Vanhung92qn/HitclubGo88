using Platform.Core.Ledger;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Tables;

/// <summary>
/// What a bot's recovery reads of the ledger (docs/THIET-KE-BOT-GAME-BAI.md §12.2) over real card rounds, through the
/// runtime role: the nets of the rounds a player sat in that were SETTLED since an instant, in the order they ended — a
/// round still being played is none of them, and a player without one is left out.
/// </summary>
public sealed class CardRecoveryNetsTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_nets_since_an_instant_are_the_players_settled_rounds_in_the_order_they_ended()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob, cat) = (await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync());
        var levers = new CardDealLeverStore(db.App);
        var before = await ClockAsync(db, seconds: -60);

        // Two rounds settled at one table — bob wins the first (less the rake, 2 % of 8,000), ann the second — and a third
        // held, still being played.
        var (table, first) = await world.HeldAsync(ann, bob);
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(world.SettlementOf(first, 8_000, -8_000, 8_000), Ct));
        var second = await world.RoundIdAsync();
        Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Store.HoldAsync(world.HoldOf(second, table, ann, bob), Ct));
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(world.SettlementOf(second, 3_000, 3_000, -3_000), Ct));
        var third = await world.RoundIdAsync();
        Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Store.HoldAsync(world.HoldOf(third, table, ann, bob), Ct));

        var nets = await levers.NetsSinceAsync([ann.Id, bob.Id, cat.Id], before, Ct);

        Assert.Equal([-8_000L, 2_940], nets[ann.Id]);
        Assert.Equal([7_840L, -3_000], nets[bob.Id]);
        Assert.False(nets.ContainsKey(cat.Id));

        // Since a moment after them: none.
        Assert.Empty(await levers.NetsSinceAsync([ann.Id, bob.Id], await ClockAsync(db, seconds: 60), Ct));
    }

    /// <summary>
    /// A round of bots alone — staged for a person (docs/THIET-KE-BOT-GAME-BAI.md §4.7, part E) — is no bot's loss to recover
    /// (the owner 2026-10-29): its nets are none of the bots' nets; the round a person then sits in and is dealt counts.
    /// </summary>
    [Fact]
    public async Task A_round_of_bots_alone_is_none_of_their_nets_and_the_round_a_person_is_dealt_in_counts()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob, cat) = (await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync());
        await world.AsOwnerAsync($"UPDATE identity.player SET kind = 2 WHERE id IN ({ann.Id}, {bob.Id})");
        var levers = new CardDealLeverStore(db.App);
        var before = await ClockAsync(db, seconds: -60);

        // The bots ann and bob alone at a table of four: bob wins the staged round.
        var table = await world.TableAsync(seats: 4);
        await world.SitAsync(table, 0, ann);
        await world.SitAsync(table, 1, bob);
        var staged = await world.RoundIdAsync();
        Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Store.HoldAsync(world.HoldOf(staged, table, ann, bob), Ct));
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(world.SettlementOf(staged, 8_000, -8_000, 8_000), Ct));
        Assert.Empty(await levers.NetsSinceAsync([ann.Id, bob.Id], before, Ct));

        // The person cat sits down and is dealt in with them: ann wins that one (less the rake, 2 % of 6,000).
        await world.SitAsync(table, 2, cat);
        var played = await world.RoundIdAsync();
        Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Store.HoldAsync(world.HoldOf(played, table, ann, bob, cat), Ct));
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(world.SettlementOf(played, 6_000, 6_000, -3_000, -3_000), Ct));

        var nets = await levers.NetsSinceAsync([ann.Id, bob.Id, cat.Id], before, Ct);
        Assert.Equal([5_880L], nets[ann.Id]);
        Assert.Equal([-3_000L], nets[bob.Id]);
        Assert.Equal([-3_000L], nets[cat.Id]);
    }

    // The database's own clock — the one that stamps a round's end — moved by some seconds.
    private static async Task<DateTimeOffset> ClockAsync(TestDatabase db, int seconds) =>
        DateTimeOffset.FromUnixTimeMilliseconds(await db.ScalarAsync<long>("SELECT (extract(epoch FROM clock_timestamp()) * 1000)::bigint") + (seconds * 1_000L));
}
