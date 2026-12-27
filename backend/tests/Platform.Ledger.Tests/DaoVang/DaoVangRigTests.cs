using Games.DaoVang;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.DaoVang;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.DaoVang;

/// <summary>
/// The admin's lever over one session, on real PostgreSQL through the runtime role (docs/cong/go88/HOP-DONG-DAO-VANG.md §11; the
/// lead, 2026-12-27): an order waiting for a player is taken by the first session that fits it, exactly once, in the same
/// transaction as the stake; the bomb then falls on the rock the order names, whichever rocks the player picks; and the money is
/// the ordinary money — the escrow, the house and the paytable, with the ledger's own invariants holding afterwards.
/// </summary>
/// <remarks>
/// With <see cref="FirstCellsAreBombs"/> the drawn board of two bombs is cells 0 and 1, and the rig's swap always takes the
/// LOWEST rock it may: every board below is worked out, not guessed. The player picks rocks that were bombs on the drawn board
/// on purpose — that is the whole point of deciding at each break rather than at the draw.
/// </remarks>
public sealed class DaoVangRigTests(PostgresFixture fixture)
{
    private const long Funds = 1_000_000;
    private const long Stake = 10_000;

    /// <summary>With <see cref="FirstCellsAreBombs"/>: cells 0 and 1 are the bombs, 2 … 19 are gold.</summary>
    private const int Mines = 2;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// "Blow the first rock." The player picks a rock the drawn board hid gold under; the order moves a bomb there, the stake
    /// goes to the house, and the session says where its result came from. An order that names another board waits for one.
    /// </summary>
    [Fact]
    public async Task An_order_blows_the_first_rock_whichever_rock_the_player_picks()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await DaoVangWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        // An order for a board of three bombs: a session of two does not fit it, so that session is an ordinary one and the
        // order goes on waiting.
        var order = await world.OrderAsync(player.Id, mines: 3, stake: null, gold: 0, Ct);
        var watch = Guid.NewGuid();
        var free = await world.Store.OpenAsync(player.Id, player.LoginId, Stake, Mines, [5], auto: false, watch, Ct);

        Assert.False(free.Move!.Blown);
        Assert.Equal((short)ResultSource.Natural, await world.RowAsync<short>(free.Move.SessionId, "source"));
        Assert.Equal((short)1, await world.OrderRowAsync<short>(order, "status"));
        Assert.Equal(DaoVangRefusal.None, (await world.Store.TakeAsync(player.Id, watch, Ct)).Refusal);

        // Now a board of three bombs: the order fits, and rock 7 — gold on the drawn board, whose bombs are 0, 1, 2 — blows up.
        var house = await world.HouseAsync(Ct);
        var blown = await world.Store.OpenAsync(player.Id, player.LoginId, Stake, 3, [7], auto: false, Guid.NewGuid(), Ct);

        var sessionId = blown.Move!.SessionId;
        Assert.True(blown.Move.Blown);
        Assert.True(blown.Move.Ended);
        Assert.Equal(0, blown.Move.Paid);
        Assert.Equal([7], blown.Move.Opened);
        Assert.Contains(7, blown.Move.Bombs!);
        Assert.Equal(3, blown.Move.Bombs!.Count);
        Assert.Equal((short)ResultSource.Order, await world.RowAsync<short>(sessionId, "source"));
        Assert.Equal((short)0, await world.RowAsync<short>(sessionId, "rig_gold"));
        Assert.Equal(order, await world.RowAsync<long>(sessionId, "rig_id"));
        Assert.Equal(0L, await world.EscrowAsync(sessionId, Ct));
        Assert.Equal(house + Stake, await world.HouseAsync(Ct));

        // The order is taken exactly once, and stamped with the session that took it.
        Assert.Equal((short)2, await world.OrderRowAsync<short>(order, "status"));
        Assert.Equal(sessionId, await world.OrderRowAsync<long>(order, "applied_session_id"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.daovang_force WHERE status = 1"));
        await AssertLedgerHoldsAsync(db);
    }

    /// <summary>
    /// "Give them three rocks of gold, then the bomb." The player digs rocks 0 and 1 — both bombs on the drawn board — and they
    /// come out gold; the fourth rock blows up whichever one it is. Taking the money at three pays the paytable's three.
    /// </summary>
    [Fact]
    public async Task An_order_gives_the_gold_it_names_and_lays_the_bomb_on_the_very_next_rock()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await DaoVangWorld.CreateAsync(db, Ct);
        var winner = await world.Players.PlayerAsync(Funds, Ct);
        var loser = await world.Players.PlayerAsync(Funds, Ct);
        var paid = Paytable.Paid(Stake, Mines, 3);

        // The one who stops at three: every rock of the drawn board's two bombs comes out gold.
        var order = await world.OrderAsync(winner.Id, mines: null, stake: null, gold: 3, Ct);
        var watch = Guid.NewGuid();
        var opened = await world.Store.OpenAsync(winner.Id, winner.LoginId, Stake, Mines, [0], auto: false, watch, Ct);
        var sessionId = opened.Move!.SessionId;
        Assert.False(opened.Move.Blown);
        Assert.False((await world.Store.BreakAsync(winner.Id, 1, watch, Ct)).Move!.Blown);
        var third = await world.Store.BreakAsync(winner.Id, 4, watch, Ct);
        Assert.Equal(3, third.Move!.Gold);
        Assert.Equal(paid, third.Move.Held);

        var took = await world.Store.TakeAsync(winner.Id, watch, Ct);

        Assert.Equal(paid, took.Move!.Paid);
        Assert.Equal(Funds - Stake + paid, await world.MainAsync(winner, Ct));
        Assert.Equal(0L, await world.EscrowAsync(sessionId, Ct));
        Assert.Equal((short)ResultSource.Order, await world.RowAsync<short>(sessionId, "source"));
        Assert.Equal((short)3, await world.RowAsync<short>(sessionId, "rig_gold"));
        Assert.Equal((short)2, await world.OrderRowAsync<short>(order, "status"));

        // 🔴 The one who digs on: the FOURTH rock is the bomb, and it is a rock the drawn board had left gold.
        await world.OrderAsync(loser.Id, mines: null, stake: null, gold: 3, Ct);
        var blown = await world.Store.OpenAsync(loser.Id, loser.LoginId, Stake, Mines, [0, 1, 4, 9, 10], auto: true, Guid.NewGuid(), Ct);

        Assert.True(blown.Move!.Blown);
        Assert.Equal([0, 1, 4, 9], blown.Move.Opened);
        Assert.Equal(3, blown.Move.Gold);
        Assert.Equal(0, blown.Move.Paid);
        Assert.Contains(9, blown.Move.Bombs!);
        Assert.Equal(Funds - Stake, await world.MainAsync(loser, Ct));
        await AssertLedgerHoldsAsync(db);
    }

    /// <summary>The same NHẬN twice on a session an order set: one payment, one order taken, the escrow empty.</summary>
    [Fact]
    public async Task The_same_take_twice_pays_a_rigged_session_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await DaoVangWorld.CreateAsync(db, Ct, new DaoVangOptions { Quiet = TimeSpan.FromMinutes(5) });
        var player = await world.Players.PlayerAsync(Funds, Ct);
        // "Let them clear the whole board": the order names no count, so the bomb is never reached.
        var order = await world.OrderAsync(player.Id, mines: Mines, stake: Stake, gold: null, Ct);
        var watch = Guid.NewGuid();
        var opened = await world.Store.OpenAsync(player.Id, player.LoginId, Stake, Mines, [0], auto: false, watch, Ct);
        var sessionId = opened.Move!.SessionId;
        var paid = Paytable.Paid(Stake, Mines, 1);

        var first = await world.Store.TakeAsync(player.Id, watch, Ct);
        var again = await world.Store.TakeAsync(player.Id, watch, Ct);

        Assert.False(opened.Move.Blown);
        Assert.Equal((short)(Board.Cells - Mines), await world.RowAsync<short>(sessionId, "rig_gold"));
        Assert.Equal(paid, first.Move!.Paid);
        Assert.Equal(DaoVangRefusal.None, again.Refusal);
        Assert.Equal(sessionId, again.Move!.SessionId);
        Assert.Equal(paid, again.Move.Paid);
        Assert.Equal(Funds - Stake + paid, await world.MainAsync(player, Ct));
        Assert.Equal(0L, await world.EscrowAsync(sessionId, Ct));
        Assert.Equal(2L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.DaoVangSession} AND reference_id = {sessionId}"));
        Assert.Equal((short)2, await world.OrderRowAsync<short>(order, "status"));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.daovang_force WHERE status = 2 AND applied_session_id = {sessionId}"));
        await AssertLedgerHoldsAsync(db);
    }

    /// <summary>
    /// The auto-lose dial at 100 %: every session's FIRST rock is the bomb (the lead, 2026-12-27, condition 4 — one rock of gold
    /// and NHẬN is already a profit). It writes no order row, and the session says the dial did it.
    /// </summary>
    [Fact]
    public async Task The_auto_lose_dial_blows_the_first_rock_and_writes_no_order()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await DaoVangWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.AutoLoseAsync(100, Ct);
        var house = await world.HouseAsync(Ct);

        var blown = await world.Store.OpenAsync(player.Id, player.LoginId, Stake, Mines, [12], auto: false, Guid.NewGuid(), Ct);

        var sessionId = blown.Move!.SessionId;
        Assert.True(blown.Move.Blown);
        Assert.Equal([12], blown.Move.Opened);
        Assert.Equal((short)ResultSource.AutoLose, await world.RowAsync<short>(sessionId, "source"));
        Assert.Equal((short)0, await world.RowAsync<short>(sessionId, "rig_gold"));
        Assert.True(await db.ScalarAsync<bool>($"SELECT rig_id IS NULL FROM game.daovang_session WHERE id = {sessionId}"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.daovang_force"));
        Assert.Equal(Funds - Stake, await world.MainAsync(player, Ct));
        Assert.Equal(house + Stake, await world.HouseAsync(Ct));
        await AssertLedgerHoldsAsync(db);
    }

    /// <summary>
    /// 🔴 The guard of V882, through the runtime role — the only role that may write a session at all: the board of a session
    /// NOBODY set never changes; a rigged one may deal its UNBROKEN rocks again; and no session, rigged or not, may turn gold
    /// the player has already dug into a bomb.
    /// </summary>
    [Fact]
    public async Task A_board_nobody_set_never_changes_and_a_rigged_one_keeps_the_rocks_already_broken()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await DaoVangWorld.CreateAsync(db, Ct);
        var plain = await world.Players.PlayerAsync(Funds, Ct);
        var rigged = await world.Players.PlayerAsync(Funds, Ct);
        var free = (await world.Store.OpenAsync(plain.Id, plain.LoginId, Stake, Mines, [5], auto: false, Guid.NewGuid(), Ct)).Move!;
        await world.OrderAsync(rigged.Id, mines: null, stake: null, gold: null, Ct);
        var set = (await world.Store.OpenAsync(rigged.Id, rigged.LoginId, Stake, Mines, [5], auto: false, Guid.NewGuid(), Ct)).Move!;

        // A session nobody set: its board is drawn once. Even the runtime role cannot move a bomb of it.
        var frozen = await Assert.ThrowsAsync<PostgresException>(() => MoveBombAsync(db, free.SessionId, from: 0, to: 19, Ct));
        Assert.Equal("trg_daovang_session_guard", frozen.ConstraintName);
        Assert.Equal(PostgresErrorCodes.CheckViolation, frozen.SqlState);
        Assert.Equal(3, await world.RowAsync<int>(free.SessionId, "layout"));

        // A rigged session may: rock 19 is not broken, and rock 5 — broken, gold — stays gold.
        await MoveBombAsync(db, set.SessionId, from: 0, to: 19, Ct);
        Assert.Equal((1 << 1) | (1 << 19), await world.RowAsync<int>(set.SessionId, "layout"));

        // …but never a rock already broken: a write that lays a bomb under the gold the player has already dug — and ends the
        // session on it, so that every other rule of the guard is satisfied — is refused.
        var cheated = await Assert.ThrowsAsync<PostgresException>(() => CheatBrokenRockAsync(db, set.SessionId, broken: 5, Ct));
        Assert.Equal("trg_daovang_session_guard", cheated.ConstraintName);
        Assert.Equal(PostgresErrorCodes.CheckViolation, cheated.SqlState);
        Assert.Equal((short)SessionStatus.Open, await world.RowAsync<short>(set.SessionId, "status"));
    }

    private static async Task AssertLedgerHoldsAsync(TestDatabase db)
    {
        var report = await LedgerInvariants.CheckAsync(db, Ct);
        Assert.True(report.Accounts > 0);
        Assert.Empty(report.Violations);
    }

    /// <summary>The runtime role moving one bomb of a session's board from one rock to another, and nothing else.</summary>
    private static async Task MoveBombAsync(TestDatabase db, long sessionId, int from, int to, CancellationToken cancellationToken)
    {
        await using var update = db.App.CreateCommand(
            $"UPDATE game.daovang_session SET layout = (layout & ~{1 << from}) | {1 << to} WHERE id = {sessionId} AND status = 1");
        Assert.Equal(1, await update.ExecuteNonQueryAsync(cancellationToken));
    }

    /// <summary>
    /// The write the guard exists for: a bomb laid under a rock the player has ALREADY dug gold out of, the session blown on it.
    /// Every other rule holds — one bomb broken, it is the last rock, the gold adds up, the bomb count is the board's — so the
    /// only thing that can refuse it is "a rock already broken keeps what it was".
    /// </summary>
    private static async Task CheatBrokenRockAsync(TestDatabase db, long sessionId, int broken, CancellationToken cancellationToken)
    {
        await using var update = db.App.CreateCommand(
            $"""
            UPDATE game.daovang_session
               SET layout = (layout & ~{1 << 1}) | {1 << broken}, status = 3, gold = 0, held = 0, ended_at = clock_timestamp()
             WHERE id = {sessionId} AND status = 1
            """);
        Assert.Equal(1, await update.ExecuteNonQueryAsync(cancellationToken));
    }
}
