using Games.XiDach;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.XiDach;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.Ledger.Tests.XiDach.XiDachWorld;

namespace Platform.Ledger.Tests.XiDach;

/// <summary>
/// Xì Dách's seats and the reads the host builds on (docs/THIET-KE-XI-HOANG-GIA.md §7.4-7.5), on real PostgreSQL through the runtime
/// role: who may sit where, a player's money keeping it at its table, the snapshot a narrator tells from, the driver's look, and seats nobody watches.
/// </summary>
public sealed class XiDachSeatTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_seat_needs_the_game_open_the_entry_in_the_wallet_and_a_free_place()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var capacity = await db.ScalarAsync<int>($"SELECT capacity::integer FROM game.xidach_table WHERE id = {table}");
        for (var i = 0; i < capacity; i++)
        {
            await world.SeatedAsync(table, 100_000, Ct);
        }

        var late = await world.Players.PlayerAsync(100_000, Ct);
        Assert.Equal(XiDachRefusal.Full, (await world.Store.SitAsync(table, late.Id, 100_000, Ct)).Answer.Refusal);

        var other = await world.PublicTableAsync(2, Ct);
        Assert.Equal(XiDachRefusal.NotEnoughMoney, (await world.Store.SitAsync(other, late.Id, 199_999, Ct)).Answer.Refusal);

        await new GameSwitchStore(db.App).SetAsync(GameId, open: false, "the tests", "closed for the test", Ct);
        Assert.Equal(XiDachRefusal.SwitchClosed, (await world.Store.SitAsync(other, late.Id, 200_000, Ct)).Answer.Refusal);
        Assert.Null(await world.Store.ReadSeatTableAsync(late.Id, Ct));
    }

    [Fact]
    public async Task Money_in_a_live_round_keeps_a_player_at_its_table_and_a_seat_without_it_moves()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var next = await world.PublicTableAsync(2, Ct);
        var staking = await world.SeatedAsync(table, 1_000_000, Ct);
        var watching = await world.SeatedAsync(table, 1_000_000, Ct);
        await world.AsOwnerAsync($"UPDATE identity.player SET avatar_id = 37 WHERE id = {staking.Id}", Ct);
        var round = await world.BettingAsync(lease, table, Ct);
        Assert.True((await world.BetAsync(round, table, staking, "c", MainBet(5_000))).IsDone);
        var read = (await world.Store.ReadTableAsync(table, Ct))!;
        var seq = read.Table.Seq;

        // The face of the one who picked one, beside everyone's name.
        Assert.Equal([staking.Id, watching.Id], read.Names!.Keys.Order());
        Assert.Equal([KeyValuePair.Create(staking.Id, (short)37)], read.Avatars);

        var (answer, elsewhere) = await world.Store.SitAsync(next, staking.Id, 1_000_000, Ct);
        Assert.Equal(XiDachRefusal.Elsewhere, answer.Refusal);
        Assert.Equal(table, elsewhere);
        Assert.Equal(XiDachRefusal.HasStake, (await world.Store.LeaveAsync(table, staking.Id, Ct)).Refusal);

        Assert.True((await world.Store.SitAsync(next, watching.Id, 1_000_000, Ct)).Answer.IsDone);
        Assert.Equal(next, await world.Store.ReadSeatTableAsync(watching.Id, Ct));
        var after = await world.Store.ReadTableAsync(table, Ct);
        Assert.True(after!.Table.Seq > seq);
        Assert.Equal([staking.Id], after.Seats.Select(s => s.PlayerId));
        Assert.Equal(round, after.Round!.Id);
        Assert.Equal(5_000, after.Round.MainOn(staking.Id));
    }

    [Fact]
    public async Task A_seat_nobody_watches_ends_unless_its_money_is_in_a_live_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var staking = await world.SeatedAsync(table, 100_000, Ct);
        var gone = await world.SeatedAsync(table, 100_000, Ct);
        var here = await world.SeatedAsync(table, 100_000, Ct);
        var round = await world.BettingAsync(lease, table, Ct);
        Assert.True((await world.BetAsync(round, table, staking, "c", MainBet(5_000))).IsDone);
        await world.AsOwnerAsync($"UPDATE game.xidach_seat SET last_seen_at = now() - interval '5 minutes' WHERE player_id IN ({staking.Id}, {gone.Id}, {here.Id})", Ct);
        await world.Store.TouchSeatsAsync([here.Id], Ct);

        Assert.Equal(1, await world.Store.EndStaleSeatsAsync(Ct));
        Assert.Equal(table, await world.Store.ReadSeatTableAsync(staking.Id, Ct));
        Assert.Null(await world.Store.ReadSeatTableAsync(gone.Id, Ct));
        Assert.Equal(table, await world.Store.ReadSeatTableAsync(here.Id, Ct));
    }
}
