using Platform.Core.Ledger;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Tables;

/// <summary>
/// Part B2 of docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md (§4.3) on real PostgreSQL, through the runtime role: a seated person the admin banned from
/// the game is dealt no round — the hold of the per-round model and the deal of the table-stack model each read the ban in their own
/// transaction (PlayerRestrictionSql.MayPlay), refuse that seat as <see cref="SeatHoldFault.GameBanned"/> and take nothing of anyone; a
/// ban of another game, one past its time, one lifted, take nothing out.
/// </summary>
public sealed class CardTableBanTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_hold_refuses_the_seat_of_a_person_banned_from_its_game_and_takes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var table = await world.TableOfAsync(ann, bob);
        // Ann: banned from another game, and from this one long ago (past its time) — both nothing here.
        await BanAsync(world, ann.Id, CardTableWorld.Game + 1, null);
        await BanAsync(world, ann.Id, CardTableWorld.Game, "now() - interval '1 minute'", setAt: "now() - interval '2 minutes'");
        await BanAsync(world, bob.Id, CardTableWorld.Game, "now() + interval '1 day'");
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        var outcome = await world.Store.HoldAsync(world.HoldOf(await world.RoundIdAsync(), table, ann, bob), Ct);

        var refusal = Assert.IsType<HoldRefusal.Seats>(Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Refused>(outcome).Why);
        Assert.Equal([new SeatHoldRefusal(1, SeatHoldFault.GameBanned)], refusal.Refused);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(0L, await world.CountAsync("game.card_round"));

        // Lifted: dealt again, under a new round id.
        await world.AsOwnerAsync($"UPDATE identity.player_restriction SET lifted_at = clock_timestamp() WHERE player_id = {bob.Id} AND lifted_at IS NULL");
        Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Store.HoldAsync(world.HoldOf(await world.RoundIdAsync(), table, ann, bob), Ct));
    }

    [Fact]
    public async Task A_deal_of_the_table_stack_refuses_the_seat_of_a_person_banned_from_its_game_and_moves_no_chip()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableStackWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (table, rows) = await world.TableOfAsync(ann, bob);
        await world.BuyAsync(table, rows[0], 0, ann, 0, 50_000);
        await world.BuyAsync(table, rows[1], 1, bob, 0, 30_000);
        await BanAsync(world.Cards, ann.Id, CardTableStackWorld.Game, null);
        await BanAsync(world.Cards, bob.Id, CardTableWorld.Game, null);
        var round = await world.Cards.RoundIdAsync();
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        var refused = Assert.IsType<HoldRefusal.Seats>(Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Refused>(
            await world.Store.HoldAsync(world.DealOf(round, table, ann, bob), Ct)).Why);

        Assert.Equal([new SeatHoldRefusal(0, SeatHoldFault.GameBanned)], refused.Refused);
        Assert.Equal([new SeatFunds(0, ann.Id, 950_000, 50_000), new SeatFunds(1, bob.Id, 970_000, 30_000)], refused.Funds);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Null(await world.Cards.RoundAsync(round));
    }

    /// <summary>A ban written as V542 writes it (what 2), by the owner: until <paramref name="until"/> (SQL), or for good.</summary>
    private static Task BanAsync(CardTableWorld world, long playerId, int gameId, string? until, string setAt = "now()") =>
        world.AsOwnerAsync(
            $"INSERT INTO identity.player_restriction (player_id, what, game_id, until, reason, set_by, set_at) VALUES ({playerId}, 2, {gameId}, {until ?? "NULL"}, 'kiểm tra', 1, {setAt})");
}
