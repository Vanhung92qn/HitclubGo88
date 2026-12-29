using System.Text.Json.Nodes;
using Games.DaoVang;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.DaoVang;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.DaoVang;

/// <summary>
/// A session's money and its row, on real PostgreSQL through the runtime role (docs/cong/go88/HOP-DONG-DAO-VANG.md §8): the
/// escrow holds exactly the stake while the board is being broken and nothing afterwards, breaking a rock of gold moves no money
/// at all, and every ending — the player's NHẬN, a bomb, the clock — pays out of the one paytable the player was shown. After
/// every test the ledger's own invariants hold.
/// </summary>
public sealed class DaoVangSessionStoreTests(PostgresFixture fixture)
{
    private const long Funds = 1_000_000;
    private const long Stake = 10_000;

    /// <summary>With <see cref="FirstCellsAreBombs"/>: cells 0 and 1 are the bombs, 2 … 19 are gold.</summary>
    private const int Mines = 2;

    private const int Bomb = 0;
    private const int FirstGold = 5;
    private const int SecondGold = 6;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_game_comes_in_closed_and_a_closed_game_opens_no_session()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        Assert.False(await db.ScalarAsync<bool>("SELECT open FROM game.game_switch WHERE game_id = 607"));
        Assert.Equal("dao_vang_session_escrow", await db.ScalarAsync<string>("SELECT name FROM ledger.account_kind WHERE code = 79"));
        Assert.False(await db.ScalarAsync<bool>("SELECT allow_negative FROM ledger.account_kind WHERE code = 79"));

        var world = await DaoVangWorld.CreateAsync(db, Ct);
        await new GameSwitchStore(db.App).SetAsync(DaoVangOptions.GameId, open: false, "the tests", "closed", Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        var turn = await world.Store.OpenAsync(player.Id, player.LoginId, Stake, Mines, [FirstGold], auto: false, Guid.NewGuid(), Ct);

        Assert.Equal(DaoVangRefusal.Closed, turn.Refusal);
        Assert.Equal(Funds, await world.MainAsync(player, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.daovang_session"));
    }

    [Fact]
    public async Task Opening_a_session_takes_the_stake_into_its_escrow_and_breaking_gold_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await DaoVangWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var watch = Guid.NewGuid();

        var opened = await world.Store.OpenAsync(player.Id, player.LoginId, Stake, Mines, [FirstGold], auto: false, watch, Ct);

        var session = opened.Move!;
        Assert.Equal(DaoVangRefusal.None, opened.Refusal);
        Assert.False(session.Ended);
        Assert.Null(session.Bombs);
        Assert.Equal(1, session.Gold);
        Assert.Equal(Paytable.Paid(Stake, Mines, 1), session.Held);
        Assert.Equal(Funds - Stake, await world.MainAsync(player, Ct));
        Assert.Equal(Stake, await world.EscrowAsync(session.SessionId, Ct));

        var house = await world.HouseAsync(Ct);
        var broken = await world.Store.BreakAsync(player.Id, SecondGold, watch, Ct);

        Assert.Equal(DaoVangRefusal.None, broken.Refusal);
        Assert.Equal(2, broken.Move!.Gold);
        Assert.Equal([FirstGold, SecondGold], broken.Move.Opened);
        Assert.Equal(Paytable.Paid(Stake, Mines, 2), broken.Move.Held);
        // 🔴 No money moved for the rock: the escrow still holds the stake and nothing else changed.
        Assert.Equal(Funds - Stake, await world.MainAsync(player, Ct));
        Assert.Equal(Stake, await world.EscrowAsync(session.SessionId, Ct));
        Assert.Equal(house, await world.HouseAsync(Ct));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task Taking_the_money_pays_the_table_and_empties_the_escrow()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await DaoVangWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var watch = Guid.NewGuid();
        var opened = await world.Store.OpenAsync(player.Id, player.LoginId, Stake, Mines, [FirstGold], auto: false, watch, Ct);
        var sessionId = opened.Move!.SessionId;
        await world.Store.BreakAsync(player.Id, SecondGold, watch, Ct);
        var house = await world.HouseAsync(Ct);
        var paid = Paytable.Paid(Stake, Mines, 2);

        var taken = await world.Store.TakeAsync(player.Id, watch, Ct);

        Assert.Equal(DaoVangRefusal.None, taken.Refusal);
        Assert.True(taken.Move!.Ended);
        Assert.False(taken.Move.AutoTaken);
        Assert.Equal(paid, taken.Move.Paid);
        // The bombs reach the client only now, and they are the whole board's (§7).
        Assert.Equal([0, 1], taken.Move.Bombs);
        Assert.Equal(Funds - Stake + paid, await world.MainAsync(player, Ct));
        Assert.Equal(0L, await world.EscrowAsync(sessionId, Ct));
        Assert.Equal(house + Stake - paid, await world.HouseAsync(Ct));
        Assert.Equal((short)SessionStatus.Taken, await world.RowAsync<short>(sessionId, "status"));
        await AssertLedgerHoldsAsync(db);
    }

    /// <summary>
    /// The same NHẬN twice — the client's button double-tapped, or a frame sent again: the second is answered with the first's
    /// frame and moves no money. The key <c>dv:end:&lt;id&gt;:&lt;rocks&gt;:p</c> is the same either way, so even a second that
    /// reached the ledger would apply once (CLAUDE.md rule 3).
    /// </summary>
    [Fact]
    public async Task The_same_take_twice_pays_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await DaoVangWorld.CreateAsync(db, Ct, new DaoVangOptions { Quiet = TimeSpan.FromMinutes(5) });
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var watch = Guid.NewGuid();
        var opened = await world.Store.OpenAsync(player.Id, player.LoginId, Stake, Mines, [FirstGold], auto: false, watch, Ct);
        var sessionId = opened.Move!.SessionId;
        var paid = Paytable.Paid(Stake, Mines, 1);

        var first = await world.Store.TakeAsync(player.Id, watch, Ct);
        var again = await world.Store.TakeAsync(player.Id, watch, Ct);

        Assert.Equal(paid, first.Move!.Paid);
        Assert.Equal(DaoVangRefusal.None, again.Refusal);
        Assert.Equal(first.Move.SessionId, again.Move!.SessionId);
        Assert.Equal(paid, again.Move.Paid);
        Assert.Equal(Funds - Stake + paid, await world.MainAsync(player, Ct));
        Assert.Equal(0L, await world.EscrowAsync(sessionId, Ct));
        Assert.Equal(2L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.DaoVangSession} AND reference_id = {sessionId}"));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task A_bomb_gives_the_stake_to_the_house_and_pays_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await DaoVangWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var watch = Guid.NewGuid();
        var opened = await world.Store.OpenAsync(player.Id, player.LoginId, Stake, Mines, [FirstGold], auto: false, watch, Ct);
        var sessionId = opened.Move!.SessionId;
        var house = await world.HouseAsync(Ct);

        var blown = await world.Store.BreakAsync(player.Id, Bomb, watch, Ct);

        Assert.Equal(DaoVangRefusal.None, blown.Refusal);
        Assert.True(blown.Move!.Blown);
        Assert.True(blown.Move.Ended);
        Assert.Equal(0, blown.Move.Paid);
        // The bomb is the last rock broken: the client blows up that one (BoardGridMines.ts:107).
        Assert.Equal([FirstGold, Bomb], blown.Move.Opened);
        Assert.Equal(Funds - Stake, await world.MainAsync(player, Ct));
        Assert.Equal(0L, await world.EscrowAsync(sessionId, Ct));
        Assert.Equal(house + Stake, await world.HouseAsync(Ct));
        Assert.Equal((short)SessionStatus.Blown, await world.RowAsync<short>(sessionId, "status"));
        Assert.Equal(0L, await world.RowAsync<long>(sessionId, "held"));
        await AssertLedgerHoldsAsync(db);
    }

    /// <summary>
    /// One automatic turn: the whole set of rocks in one call, the session opened and ended in ONE ledger transaction. The rocks
    /// after the bomb are never broken.
    /// </summary>
    [Fact]
    public async Task An_automatic_turn_opens_and_ends_in_one_transaction()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await DaoVangWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var paid = Paytable.Paid(Stake, Mines, 3);
        var house = await world.HouseAsync(Ct);

        var turn = await world.Store.OpenAsync(player.Id, player.LoginId, Stake, Mines, [5, 6, 7], auto: true, Guid.NewGuid(), Ct);

        Assert.True(turn.Move!.Ended);
        Assert.False(turn.Move.Blown);
        Assert.Equal(3, turn.Move.Gold);
        Assert.Equal(paid, turn.Move.Paid);
        Assert.Equal(Funds - Stake + paid, await world.MainAsync(player, Ct));
        Assert.Equal(0L, await world.EscrowAsync(turn.Move.SessionId, Ct));
        Assert.Equal(house + Stake - paid, await world.HouseAsync(Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.DaoVangSession} AND reference_id = {turn.Move.SessionId}"));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task An_automatic_turn_stops_at_its_first_bomb()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await DaoVangWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        var turn = await world.Store.OpenAsync(player.Id, player.LoginId, Stake, Mines, [5, Bomb, 7], auto: true, Guid.NewGuid(), Ct);

        Assert.True(turn.Move!.Blown);
        Assert.Equal([5, Bomb], turn.Move.Opened);
        Assert.Equal(0, turn.Move.Paid);
        Assert.Equal(Funds - Stake, await world.MainAsync(player, Ct));
        await AssertLedgerHoldsAsync(db);
    }

    /// <summary>
    /// The clock running out: the game takes the money for the player, on whatever host sweeps first, and says so (<c>aco</c>).
    /// A session already taken is not taken again.
    /// </summary>
    [Fact]
    public async Task The_clock_running_out_takes_the_money_for_the_player()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await DaoVangWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var watch = Guid.NewGuid();
        var opened = await world.Store.OpenAsync(player.Id, player.LoginId, Stake, Mines, [FirstGold], auto: false, watch, Ct);
        var sessionId = opened.Move!.SessionId;
        var paid = Paytable.Paid(Stake, Mines, 1);
        Assert.Empty(await world.Store.ReadDueAsync(Ct));

        await world.MakeDueAsync(sessionId, Ct);
        Assert.Equal([sessionId], await world.Store.ReadDueAsync(Ct));
        var taken = await world.Store.TakeDueAsync(sessionId, Ct);

        Assert.Equal(player.Id, taken!.PlayerId);
        Assert.True(taken.Move.AutoTaken);
        Assert.Equal(paid, taken.Move.Paid);
        Assert.Equal(Funds - Stake + paid, await world.MainAsync(player, Ct));
        Assert.Equal(0L, await world.EscrowAsync(sessionId, Ct));
        Assert.True(await world.RowAsync<bool>(sessionId, "auto_taken"));

        // A second sweep of the same session finds it gone and writes nothing.
        Assert.Null(await world.Store.TakeDueAsync(sessionId, Ct));
        Assert.Equal(Funds - Stake + paid, await world.MainAsync(player, Ct));
        await AssertLedgerHoldsAsync(db);
    }

    /// <summary>
    /// 🔴 The sweep and the player's NHẬN race for one session: whichever conditional UPDATE gets the row first ends it, and the
    /// other writes nothing (CLAUDE.md rule 18). The money moves once either way.
    /// </summary>
    [Fact]
    public async Task A_sweep_and_a_take_at_once_end_the_session_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await DaoVangWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var watch = Guid.NewGuid();
        var opened = await world.Store.OpenAsync(player.Id, player.LoginId, Stake, Mines, [FirstGold], auto: false, watch, Ct);
        var sessionId = opened.Move!.SessionId;
        var paid = Paytable.Paid(Stake, Mines, 1);
        await world.MakeDueAsync(sessionId, Ct);

        var sweeping = world.Store.TakeDueAsync(sessionId, Ct);
        var taking = world.Store.TakeAsync(player.Id, watch, Ct);
        var swept = await sweeping;
        var took = await taking;

        Assert.True(swept is not null || took.Refusal == DaoVangRefusal.None);
        Assert.Equal(Funds - Stake + paid, await world.MainAsync(player, Ct));
        Assert.Equal(0L, await world.EscrowAsync(sessionId, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.DaoVangSession} AND reference_id = {sessionId} AND kind = {(short)TransactionKind.Settle}"));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task A_player_with_a_session_open_opens_no_second_one()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await DaoVangWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var watch = Guid.NewGuid();
        await world.Store.OpenAsync(player.Id, player.LoginId, Stake, Mines, [FirstGold], auto: false, watch, Ct);

        var again = await world.Store.OpenAsync(player.Id, player.LoginId, Stake, Mines, [SecondGold], auto: false, watch, Ct);

        Assert.Equal(DaoVangRefusal.AlreadyOpen, again.Refusal);
        Assert.Equal(Funds - Stake, await world.MainAsync(player, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.daovang_session"));
    }

    [Fact]
    public async Task A_stake_above_the_balance_opens_no_session()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await DaoVangWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(5_000, Ct);

        var turn = await world.Store.OpenAsync(player.Id, player.LoginId, 10_000, Mines, [FirstGold], auto: false, Guid.NewGuid(), Ct);

        Assert.Equal(DaoVangRefusal.InsufficientFunds, turn.Refusal);
        Assert.Equal(5_000L, await world.MainAsync(player, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.daovang_session"));
    }

    /// <summary>
    /// 🔴 The purse is read under its lock BEFORE the board is written, so an automatic turn — which opens and ends the session
    /// in one transaction, netting the stake against what it pays — cannot be played out of a purse that does not hold the stake.
    /// Without that read the net of a winning board is positive and the non-negative balance check lets it through, while a losing
    /// board is refused and written nowhere: free digging, winnings only (the lead, 2026-12-27). The board here is rigged to win.
    /// </summary>
    [Theory]
    [InlineData(0L)]
    [InlineData(Stake - 1)]
    public async Task An_automatic_turn_that_would_win_is_refused_when_the_purse_is_short(long funds)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await DaoVangWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(funds, Ct);

        // Three rocks of gold at two bombs pays 1.35 × the stake: a winning board, and a positive net on the main account.
        var turn = await world.Store.OpenAsync(player.Id, player.LoginId, Stake, Mines, [FirstGold, SecondGold, 7], auto: true, Guid.NewGuid(), Ct);

        Assert.Equal(DaoVangRefusal.InsufficientFunds, turn.Refusal);
        Assert.Null(turn.Move);
        Assert.Equal(funds, await world.MainAsync(player, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.daovang_session"));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {(short)LedgerReferenceKind.DaoVangSession}"));
        Assert.Equal(0L, await world.HouseAsync(Ct));
        await AssertLedgerHoldsAsync(db);
    }

    /// <summary>A socket that no longer holds the session cannot move it: the player came back on another one.</summary>
    [Fact]
    public async Task Only_the_socket_holding_the_session_may_move_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await DaoVangWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var first = Guid.NewGuid();
        var opened = await world.Store.OpenAsync(player.Id, player.LoginId, Stake, Mines, [FirstGold], auto: false, first, Ct);
        var second = Guid.NewGuid();
        Assert.NotNull(await world.Store.ClaimAsync(player.Id, second, Ct));

        var stale = await world.Store.BreakAsync(player.Id, SecondGold, first, Ct);
        var taken = await world.Store.TakeAsync(player.Id, first, Ct);

        Assert.Equal(DaoVangRefusal.Stale, stale.Refusal);
        Assert.Equal(DaoVangRefusal.Stale, taken.Refusal);
        Assert.Equal(1, (await world.Store.ClaimAsync(player.Id, second, Ct))!.Gold);
        Assert.Equal(Stake, await world.EscrowAsync(opened.Move!.SessionId, Ct));
    }

    /// <summary>What the subscribe frame reads: the session standing open, then the last one that ended.</summary>
    [Fact]
    public async Task Claiming_reads_the_open_session_then_the_last_ended_one()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await DaoVangWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var watch = Guid.NewGuid();
        Assert.Null(await world.Store.ClaimAsync(player.Id, watch, Ct));

        var opened = await world.Store.OpenAsync(player.Id, player.LoginId, Stake, Mines, [FirstGold], auto: false, watch, Ct);
        var open = await world.Store.ClaimAsync(player.Id, watch, Ct);

        Assert.False(open!.Ended);
        Assert.Equal(opened.Move!.SessionId, open.SessionId);
        Assert.Equal([FirstGold], open.Opened);
        Assert.Equal(Paytable.Paid(Stake, Mines, 1), open.Held);
        Assert.True(open.RemainingMs > 0);

        await world.MakeDueAsync(open.SessionId, Ct);
        await world.Store.TakeDueAsync(open.SessionId, Ct);
        var ended = await world.Store.ClaimAsync(player.Id, watch, Ct);

        Assert.True(ended!.Ended);
        Assert.True(ended.AutoTaken);
        Assert.Equal(Paytable.Paid(Stake, Mines, 1), ended.Paid);
        Assert.Equal(Mines, ended.Mines);
    }

    /// <summary>
    /// The admin's page of a player (V540, V1133), as the page's role reads it: an open session's stake has left the main account, so the
    /// page says where it is, names its entry by the game, and drops it once the money is taken. The board stays out of it.
    /// </summary>
    [Fact]
    public async Task The_admins_page_of_a_player_shows_an_open_session_until_its_money_is_taken()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await DaoVangWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var watch = Guid.NewGuid();
        await using var page = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        async Task<JsonNode> ReadAsync(string call)
        {
            await using var command = page.CreateCommand($"SELECT game.{call}::text");
            command.Parameters.AddWithValue(player.Id);
            return JsonNode.Parse((string)(await command.ExecuteScalarAsync(Ct))!)!;
        }

        Assert.Null((await ReadAsync("admin_player_money($1)"))["daoVang"]);
        var opened = (await world.Store.OpenAsync(player.Id, player.LoginId, Stake, Mines, [FirstGold], auto: false, watch, Ct)).Move!;

        var session = (await ReadAsync("admin_player_money($1)"))["daoVang"]!.AsObject();
        Assert.Equal(["gameId", "gold", "held", "id", "stake", "startedAt"], session.Select(field => field.Key).Order(StringComparer.Ordinal));
        Assert.Equal((opened.SessionId, 607, Stake, 1, Paytable.Paid(Stake, Mines, 1)),
            (session["id"]!.GetValue<long>(), session["gameId"]!.GetValue<int>(), session["stake"]!.GetValue<long>(), session["gold"]!.GetValue<int>(), session["held"]!.GetValue<long>()));
        var seat = Assert.Single((await ReadAsync("admin_player_seats($1)")).AsArray())!;
        Assert.Equal(("daovang", 607), (seat["family"]!.GetValue<string>(), seat["gameId"]!.GetValue<int>()));
        var entry = (await ReadAsync("admin_player_statement($1, NULL, 1)"))[0]!;
        Assert.Equal((LedgerReferenceKind.DaoVangSession, 607, -Stake), (entry["refKind"]!.GetValue<short>(), entry["gameId"]!.GetValue<int>(), entry["amount"]!.GetValue<long>()));
        Assert.Empty((await ReadAsync("admin_player_lifetime($1)")).AsArray());

        await world.Store.TakeAsync(player.Id, watch, Ct);
        Assert.Null((await ReadAsync("admin_player_money($1)"))["daoVang"]);
        Assert.Empty((await ReadAsync("admin_player_seats($1)")).AsArray());
        var lifetime = Assert.Single((await ReadAsync("admin_player_lifetime($1)")).AsArray())!;
        Assert.Equal((607, 1L, Stake, Paytable.Paid(Stake, Mines, 1) - Stake),
            (lifetime["gameId"]!.GetValue<int>(), lifetime["rounds"]!.GetValue<long>(), lifetime["staked"]!.GetValue<long>(), lifetime["net"]!.GetValue<long>()));
    }

    private static async Task AssertLedgerHoldsAsync(TestDatabase db)
    {
        var report = await LedgerInvariants.CheckAsync(db, Ct);
        Assert.True(report.Accounts > 0);
        Assert.Empty(report.Violations);
    }
}
