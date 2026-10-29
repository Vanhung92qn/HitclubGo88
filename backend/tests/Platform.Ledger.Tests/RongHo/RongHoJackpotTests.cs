using Games.RongHo;
using Npgsql;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.RongHo;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.RongHo;

/// <summary>
/// Rồng Hổ's jackpot at the close, on real PostgreSQL (docs/THIET-KE-HU.md model A — LAB ONLY; docs/THIET-KE-RONG-HO.md §8): an
/// operator's ask of a round no wallet bet the asked gate in and no result was set for pops at its close — a pair of the asked
/// side, five gems of its colour, the pool shared to the names the virtual table showed on that gate and back to its seed, no
/// ledger — and settles the wallets' bets on the other gates by its cards; a wallet on the gate or a set result cancels it,
/// the cards as dealt or set; auto-lose gives way to an ask that will pop; only the three sides can be asked; and a jackpot the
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

    /// <summary>The owner, 2026-10-29: "nếu đã set trước mới có người đặt thì lệnh set bị hủy" — a wallet on the asked gate after the ask.</summary>
    [Fact]
    public async Task A_wallet_bet_on_the_asked_gate_after_the_ask_cancels_it_at_the_close_and_the_round_keeps_its_cards_and_gems()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, DragonOnABlackKing, Ct);
        Assert.True((await new RongHoJackpotAsker(db.App).AskAsync(507, (int)Gate.Tiger, "the tests", null, Ct)).Stands);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RongHoWorld.Request(p1, 1, (Gate.Tiger, 10_000)));

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        var closed = await world.Store.CloseAsync(lease, round.Id, Shown, Ct);

        Assert.Equal(JackpotPopStatus.Cancelled, closed.Jackpot!.Status);
        Assert.Equal(JackpotStore.Reasons.WalletOnGateAtClose(round.Gn), closed.Jackpot.Reason);
        var kept = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        Assert.Equal(DragonOnABlackKing, kept.Coup);
        Assert.Equal(RongHoWorld.Gems, kept.Gems);
        // The round added to the pool all the same: the wallet's 10,000 and the table's 200,000.
        Assert.Equal(Seed + 13_650, (await new JackpotStore(db.App).ReadPoolAsync(507, Ct))!.Amount);
    }

    /// <summary>
    /// A wallet on a gate other than the asked one does not stop the pop (the owner, 2026-10-29: only "cửa đó"): the pop lays a
    /// tiger pair, and the wallet's bets on Rồng and Rồng Đen are settled by it — lost, the escrow empty, every transaction's
    /// entries adding to zero; the wallet gets no share.
    /// </summary>
    [Fact]
    public async Task A_wallet_on_another_gate_does_not_stop_the_pop_and_its_cards_settle_the_wallets_bets()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, DragonOnABlackKing, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RongHoWorld.Request(p1, 1, (Gate.Dragon, 10_000), (Gate.DragonBlack, 4_000)));
        Assert.True((await new RongHoJackpotAsker(db.App).AskAsync(507, (int)Gate.Tiger, "the tests", null, Ct)).Stands);

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        var closed = await world.Store.CloseAsync(lease, round.Id, Shown, Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));

        Assert.Equal(JackpotPopStatus.Popped, closed.Jackpot!.Status);
        // The pool: the seed and 650 basis points of the wallet's 14,000 and the table's 200,000.
        Assert.Equal(Seed + 13_910, closed.Jackpot.Amount);
        var laid = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        Assert.Equal((RongHoRoundStatus.Settled, Winner.Tiger), (laid.Status, laid.Coup.Winner));
        Assert.Equal(new SlotGems(3, 3, 3, 3, 3), laid.Gems);
        Assert.Equal(Funds - 14_000, await world.BalanceAsync(p1.Main, Ct));
        Assert.Equal(0L, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM (SELECT e.transaction_id FROM ledger.entry AS e GROUP BY e.transaction_id HAVING sum(e.amount) <> 0) AS unbalanced"));
        Assert.Equal([9001L, 9002L], (await new JackpotStore(db.App).ReadSharesAsync(closed.Jackpot.Id, int.MaxValue, Ct)).Select(share => share.PlayerId));
    }

    /// <summary>
    /// Auto-lose at full strength gives way to an ask that will pop (the owner, 2026-10-29: set result, then the jackpot, then the
    /// dial): a wallet on Rồng, an ask on Hổ — the round pops, never forced by the dial.
    /// </summary>
    [Fact]
    public async Task Auto_lose_gives_way_to_an_ask_that_will_pop()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct, RongHoWorld.SignUpClosed);
        await world.ArmAutoLoseAsync(100, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, DragonOnABlackKing, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RongHoWorld.Request(p1, 1, (Gate.Dragon, 10_000)));
        Assert.True((await new RongHoJackpotAsker(db.App).AskAsync(507, (int)Gate.Tiger, "the tests", null, Ct)).Stands);

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        var closed = await world.Store.CloseAsync(lease, round.Id, Shown, Ct);

        Assert.Equal(JackpotPopStatus.Popped, closed.Jackpot!.Status);
        Assert.Equal(new SlotGems(3, 3, 3, 3, 3), (await world.Store.ReadRoundAsync(round.Id, Ct))!.Gems);
    }

    /// <summary>
    /// An ask that cannot pop for want of names on its gate is told so, even when auto-lose then strikes the round (the review of
    /// 2026-10-29): no result was set, so the set result's reason would be untrue.
    /// </summary>
    [Fact]
    public async Task An_ask_with_nobody_on_its_gate_is_cancelled_for_that_even_when_auto_lose_strikes()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct, RongHoWorld.SignUpClosed);
        await world.ArmAutoLoseAsync(100, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, DragonOnABlackKing, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RongHoWorld.Request(p1, 1, (Gate.Dragon, 10_000)));
        // The virtual table showed nobody on Hòa (gate 3).
        Assert.True((await new RongHoJackpotAsker(db.App).AskAsync(507, (int)Gate.Tie, "the tests", null, Ct)).Stands);

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        var closed = await world.Store.CloseAsync(lease, round.Id, Shown, Ct);

        Assert.Equal(JackpotPopStatus.Cancelled, closed.Jackpot!.Status);
        Assert.Equal(JackpotStore.Reasons.NobodyOnTheGate(round.Gn), closed.Jackpot.Reason);
        // Auto-lose did strike: the wallet's Rồng lost.
        Assert.NotEqual(Winner.Dragon, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Coup.Winner);
    }

    /// <summary>
    /// The worker's ask of a round a wallet already bet: on the asked gate it is written cancelled, with the reason; on another
    /// gate it stands (the owner, 2026-10-29: "nếu có người thật đang đặt cược cửa đó thì không cho set").
    /// </summary>
    [Fact]
    public async Task The_workers_ask_is_refused_on_a_gate_a_wallet_already_bet_and_stands_on_another()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, DragonOnABlackKing, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RongHoWorld.Request(p1, 1, (Gate.Tiger, 10_000)));
        var asker = new RongHoJackpotAsker(db.App);

        var refused = await asker.AskAsync(507, (int)Gate.Tiger, "the tests", null, Ct);
        var stands = await asker.AskAsync(507, (int)Gate.Dragon, "the tests", null, Ct);

        Assert.False(refused.Stands);
        Assert.Equal(JackpotStore.Reasons.WalletOnGateAtAsk(round.Gn), refused.Refusal);
        Assert.True(stands.Stands, stands.Refusal);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop WHERE gate = 2 AND status = 3"));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop WHERE gate = 1 AND status = 1"));
    }

    /// <summary>
    /// The database's own guard (V104, GAM02, as Tứ Linh's V033): a pop of 507 on a side a wallet bet in its round is refused
    /// whoever writes it — here the owner, past every check of the store; on the side no wallet bet it is taken.
    /// </summary>
    [Fact]
    public async Task The_database_refuses_a_pop_on_a_side_a_wallet_bet()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, DragonOnABlackKing, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RongHoWorld.Request(p1, 1, (Gate.Tiger, 10_000)));
        string Popped(int gate) =>
            $"""
            INSERT INTO game.jackpot_pop (game_id, round_id, gn, gate, asked_at, asked_by, status, decided_at, amount, results)
            VALUES (507, {round.Id}, {round.Gn}, {gate}, now(), 'admin:tester', 2, now(), 50000000, ARRAY[4, 4, 4, 4, 4]::smallint[])
            """;

        await using (var tiger = db.Admin.CreateCommand(Popped((int)Gate.Tiger)))
        {
            Assert.Equal("GAM02", (await Assert.ThrowsAsync<PostgresException>(() => tiger.ExecuteNonQueryAsync(Ct))).SqlState);
        }

        await using var dragon = db.Admin.CreateCommand(Popped((int)Gate.Dragon));
        Assert.Equal(1, await dragon.ExecuteNonQueryAsync(Ct));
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
        Assert.Equal("closed", await AdminRefusalAsync(db, gate: 1));

        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.BettingAsync(lease, DragonOnABlackKing, Ct);
        foreach (var colourGate in new[] { 0, 4, 5, 6, 7 })
        {
            var refused = await asker.AskAsync(507, colourGate, "the tests", null, Ct);
            Assert.False(refused.Stands);
            Assert.Equal("Rồng Hổ chỉ nổ hũ ở cửa 1 Rồng, 2 Hổ hoặc 3 Hòa.", refused.Refusal);
            Assert.Equal("gate", await AdminRefusalAsync(db, (short)colourGate));
        }

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop"));
        Assert.NotNull(await AdminAskAsync(db, gate: 3));
        // One ask a round: a second, of any side, is not written.
        Assert.Equal("standing", await AdminRefusalAsync(db, gate: 1));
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

    // The admin host's ask, as the owner calls the function (its grant to backoffice_app is V103's): the ask's id, or null.
    private static async Task<long?> AdminAskAsync(TestDatabase db, short gate) =>
        long.TryParse(await AdminAnswerAsync(db, gate, "id"), out var id) ? id : null;

    // Why the admin host's ask was not asked (V104), or null when it was.
    private static Task<string?> AdminRefusalAsync(TestDatabase db, short gate) => AdminAnswerAsync(db, gate, "refused");

    private static async Task<string?> AdminAnswerAsync(TestDatabase db, short gate, string key)
    {
        await using var ask = db.Admin.CreateCommand($"SELECT game.admin_ask_rongho_jackpot(507::smallint, {gate}::smallint, 'admin:tester', NULL) ->> '{key}'");
        return await ask.ExecuteScalarAsync(Ct) as string;
    }
}
