using Games.RongHo;
using Npgsql;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.RongHo;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.RongHo;

/// <summary>
/// Rồng Hổ's jackpot at the close, on real PostgreSQL (docs/THIET-KE-HU.md model A — LAB ONLY; docs/THIET-KE-RONG-HO.md §8): an
/// operator's ask of a round no wallet bet in and no result was set for pops at its close — a pair of the asked side, five gems
/// of its colour, the pool shared to the names the virtual table showed on that gate and back to its seed, no ledger — a
/// wallet bet or a set result cancels it, the cards as dealt or set; only the three sides can be asked; and a jackpot the
/// database refuses never stops the close.
/// </summary>
public sealed class RongHoJackpotTests(PostgresFixture fixture)
{
    private const long Funds = 100_000;
    private const long Seed = 50_000_000;
    private static readonly Coup DragonOnABlackKing = RongHoWorld.Deal("ks", "9h");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Two names the virtual table showed on Hổ (gate 2), one on Rồng, and the table's whole stake.
    private static readonly JackpotClose Shown = new(
        200_000,
        new Dictionary<int, IReadOnlyList<JackpotStake>>
        {
            [2] = [new JackpotStake(9001, "Thu Trang", 30_000), new JackpotStake(9002, "Hoang Nam", 10_000)],
            [1] = [new JackpotStake(9003, "Duc Anh", 50_000)],
        });

    [Fact]
    public async Task An_ask_on_the_tiger_pops_at_the_close_with_a_tiger_pair_and_five_purple_gems_shared_to_the_names_on_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, DragonOnABlackKing, Ct);
        var asked = await new RongHoJackpotAsker(db.App).AskAsync(507, (int)Gate.Tiger, "the tests", null, Ct);
        Assert.True(asked.Stands, asked.Refusal);

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        var closed = await world.Store.CloseAsync(lease, round.Id, Shown, Ct);

        Assert.True(closed.Closed);
        var pop = closed.Jackpot!;
        Assert.Equal(JackpotPopStatus.Popped, pop.Status);
        // The pool with the round's part in it: 650 basis points of the 200,000 the table showed.
        Assert.Equal(Seed + 13_000, pop.Amount);
        Assert.Equal([3, 3, 3, 3, 3], pop.Results);
        var laid = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        Assert.Equal(Winner.Tiger, laid.Coup.Winner);
        Assert.Equal(new SlotGems(3, 3, 3, 3, 3), laid.Gems);

        var store = new JackpotStore(db.App);
        var shares = await store.ReadSharesAsync(pop.Id, int.MaxValue, Ct);
        Assert.Equal([9001L, 9002L], shares.Select(share => share.PlayerId));
        Assert.Equal(pop.Amount, shares.Sum(share => share.Won));
        Assert.Equal(Seed, (await store.ReadPoolAsync(507, Ct))!.Amount);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction"));
    }

    [Fact]
    public async Task A_wallet_bet_after_the_ask_cancels_it_at_the_close_and_the_round_keeps_its_cards_and_gems()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, DragonOnABlackKing, Ct);
        Assert.True((await new RongHoJackpotAsker(db.App).AskAsync(507, (int)Gate.Tiger, "the tests", null, Ct)).Stands);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RongHoWorld.Request(p1, 1, (Gate.Dragon, 10_000)));

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        var closed = await world.Store.CloseAsync(lease, round.Id, Shown, Ct);

        Assert.Equal(JackpotPopStatus.Cancelled, closed.Jackpot!.Status);
        Assert.Equal(JackpotStore.Reasons.WalletsAtClose(round.Gn), closed.Jackpot.Reason);
        var kept = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        Assert.Equal(DragonOnABlackKing, kept.Coup);
        Assert.Equal(RongHoWorld.Gems, kept.Gems);
        // The round added to the pool all the same: the wallet's 10,000 and the table's 200,000.
        Assert.Equal(Seed + 13_650, (await new JackpotStore(db.App).ReadPoolAsync(507, Ct))!.Amount);
    }

    /// <summary>A set result for the round (sign-up closed): the forced cards are laid, and the ask is cancelled with its own reason.</summary>
    [Fact]
    public async Task A_set_result_cancels_the_ask_with_its_own_reason_and_lays_its_own_cards()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct, RongHoWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, DragonOnABlackKing, Ct);
        Assert.True((await new RongHoJackpotAsker(db.App).AskAsync(507, (int)Gate.Tiger, "the tests", null, Ct)).Stands);
        var named = RongHoWorld.Deal("qd", "qs");
        await world.SetResultAsync(null, named, Ct);

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        var closed = await world.Store.CloseAsync(lease, round.Id, Shown, Ct);

        Assert.Equal(JackpotPopStatus.Cancelled, closed.Jackpot!.Status);
        Assert.Equal(JackpotStore.Reasons.ForcedAtClose(round.Gn), closed.Jackpot.Reason);
        var laid = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        Assert.Equal(named, laid.Coup);
        Assert.Equal(RongHoWorld.Gems, laid.Gems);
    }

    [Fact]
    public async Task Only_the_three_sides_can_be_asked_by_the_worker_or_through_the_admins_function()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct);
        var asker = new RongHoJackpotAsker(db.App);

        // No round taking bets yet: refused, nothing written.
        Assert.False((await asker.AskAsync(507, (int)Gate.Dragon, "the tests", null, Ct)).Stands);
        Assert.Null(await AdminAskAsync(db, gate: 1));

        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.BettingAsync(lease, DragonOnABlackKing, Ct);
        foreach (var colourGate in new[] { 0, 4, 5, 6, 7 })
        {
            var refused = await asker.AskAsync(507, colourGate, "the tests", null, Ct);
            Assert.False(refused.Stands);
            Assert.Equal("Rồng Hổ chỉ nổ hũ ở cửa 1 Rồng, 2 Hổ hoặc 3 Hòa.", refused.Refusal);
            Assert.Null(await AdminAskAsync(db, (short)colourGate));
        }

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop"));
        Assert.NotNull(await AdminAskAsync(db, gate: 3));
        // One ask a round: a second, of any side, is not written.
        Assert.Null(await AdminAskAsync(db, gate: 1));
        Assert.Equal(3, await db.ScalarAsync<short>("SELECT gate FROM game.jackpot_pop WHERE status = 1"));
    }

    /// <summary>
    /// The pool unreadable to the runtime role: the jackpot's statements roll back to their savepoint and the round still
    /// closes on its deal, the ask left to the next close's sweep — a jackpot never holds a round open.
    /// </summary>
    [Fact]
    public async Task A_jackpot_the_database_refuses_never_stops_the_close()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, DragonOnABlackKing, Ct);
        Assert.True((await new RongHoJackpotAsker(db.App).AskAsync(507, (int)Gate.Tiger, "the tests", null, Ct)).Stands);
        await using (var revoke = db.Admin.CreateCommand("REVOKE SELECT ON game.jackpot_pool FROM platform_app"))
        {
            await revoke.ExecuteNonQueryAsync(Ct);
        }

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        var closed = await world.Store.CloseAsync(lease, round.Id, Shown, Ct);

        Assert.True(closed.Closed);
        Assert.Null(closed.Jackpot);
        var kept = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        Assert.Equal((RongHoRoundStatus.Closed, DragonOnABlackKing, RongHoWorld.Gems), (kept.Status, kept.Coup, kept.Gems));
        Assert.Equal(1, await db.ScalarAsync<short>("SELECT status FROM game.jackpot_pop"));
    }

    // The admin host's ask, as the owner calls the function (its grant to backoffice_app is V103's).
    private static async Task<long?> AdminAskAsync(TestDatabase db, short gate)
    {
        await using var ask = db.Admin.CreateCommand($"SELECT game.admin_ask_rongho_jackpot(507::smallint, {gate}::smallint, 'admin:tester', NULL)");
        return await ask.ExecuteScalarAsync(Ct) is long id ? id : null;
    }
}
