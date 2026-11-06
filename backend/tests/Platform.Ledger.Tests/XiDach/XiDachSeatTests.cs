using Games.XiDach;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.XiDach;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.Ledger.Tests.XiDach.XiDachWorld;

namespace Platform.Ledger.Tests.XiDach;

/// <summary>
/// Xì Dách's seats and the reads the host builds on (docs/THIET-KE-XI-HOANG-GIA.md §7.4-7.5), on real PostgreSQL through the runtime
/// role: who may sit where, a player's money keeping it at its table, a solo player's next round on demand, the snapshot a narrator
/// tells from, the driver's look, and seats nobody watches.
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
        for (var i = 0; i < 5; i++)
        {
            await world.SeatedAsync(table, 100_000, Ct);
        }

        var late = await world.Players.PlayerAsync(100_000, Ct);
        Assert.Equal(XiDachRefusal.Full, (await world.Store.SitAsync(table, late.Id, 100_000, Ct)).Answer.Refusal);

        var other = await world.PublicTableAsync(2, Ct);
        Assert.Equal(XiDachRefusal.NotEnoughMoney, (await world.Store.SitAsync(other, late.Id, 199_999, Ct)).Answer.Refusal);

        // Someone else's solo table is nobody else's to sit at.
        var (_, solo) = await world.SoloAsync(100_000, Ct);
        Assert.Equal(XiDachRefusal.BadRequest, (await world.Store.SitAsync(solo, late.Id, 100_000, Ct)).Answer.Refusal);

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
        var round = await world.BettingAsync(lease, table, Ct);
        Assert.True((await world.BetAsync(round, table, staking, "c", MainBet(5_000))).IsDone);
        var seq = (await world.Store.ReadTableAsync(table, Ct))!.Table.Seq;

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
        Assert.Equal(5_000, after.Round.MainOn(new HandKey(staking.Id, 0)));
    }

    [Fact]
    public async Task A_solo_player_opens_its_next_round_at_once_and_the_driver_sees_its_table()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var (player, table) = await world.SoloAsync(1_000_000, Ct);
        Assert.Equal(table, await world.Store.EnsureSoloTableAsync(player.Id, Ct));

        var first = await world.BettingAsync(lease, table, Ct);
        Assert.Null(await world.Store.OpenNextSoloAsync(table, player.Id, Ct));
        Assert.Equal(XiDachDealOutcome.Empty, await world.DealAsync(lease, first, new ScriptedDeck(), Ct));

        // The last round's end has not come: the driver waits for it, "Ván mới" does not.
        await world.AsOwnerAsync($"UPDATE game.xidach_round SET ends_at = now() + interval '1 minute' WHERE id = {first}", Ct);
        Assert.Null(await world.Store.OpenAsync(lease, table, Ct));
        var second = await world.Store.OpenNextSoloAsync(table, player.Id, Ct);
        Assert.NotNull(second);
        Assert.Null(await world.Store.OpenNextSoloAsync(table, player.Id, Ct));

        var look = await world.Store.LookAtTablesAsync(Ct);
        Assert.Equal(6, look.Tables.Count(t => t.Kind == XiDachTableKind.Public));
        var mine = Assert.Single(look.Tables, t => t.TableId == table);
        Assert.Equal((second, XiDachRoundStatus.Betting, 1), (mine.RoundId, mine.Status, mine.SeatsAlive));
        var read = await world.Store.ReadTableAsync(table, Ct);
        Assert.True(read!.Round!.Solo);
        Assert.Equal(XiDachRoundStore.SoloLimits, read.Round.Limits);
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
