using Games.XiDach;
using Npgsql;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.Ledger.Tests.XiDach.XiDachWorld;

namespace Platform.Ledger.Tests.XiDach;

/// <summary>
/// What V260 declares must hold for Xì Dách whatever the code does (docs/THIET-KE-XI-HOANG-GIA.md §5), checked on real PostgreSQL through
/// the RUNTIME role (platform_app), as the hosts write: the game brought in closed with its six public tables, a round's steps in their
/// order and never voided once dealt, one live round a table, bets and positions only while betting, hands that only gain cards while
/// the round draws, a position's result written by its settlement alone, and nothing deleted or rewritten by the runtime role.
/// </summary>
public sealed class XiDachSchemaTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task AssertRefusedAsync(TestDatabase db, string sqlState, string statement)
    {
        await using var command = db.App.CreateCommand(statement);
        var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
        Assert.Equal(sqlState, error.SqlState);
    }

    [Fact]
    public async Task The_game_comes_in_closed_with_its_lease_its_escrow_kind_and_six_public_tables()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.False(await db.ScalarAsync<bool>($"SELECT open FROM game.game_switch WHERE game_id = {GameId}"));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.lease WHERE game_id = {GameId}"));
        Assert.Equal("xi_dach_round_escrow", await db.ScalarAsync<string>("SELECT name FROM ledger.account_kind WHERE code = 66"));
        Assert.False(await db.ScalarAsync<bool>("SELECT allow_negative OR singleton FROM ledger.account_kind WHERE code = 66"));

        // Three tiers of two tables (Q12): what it takes to sit is what the lobby's rows are coloured by (RoomItem3966.ts:22-24).
        Assert.Equal(
            "1000/2000/200000/1000/20000/5/t,1000/2000/200000/1000/20000/5/f,100000/200000/20000000/1000/2000000/5/f,"
            + "100000/200000/20000000/1000/2000000/5/f,1000000/2000000/200000000/1000/20000000/5/f,1000000/2000000/200000000/1000/20000000/5/f",
            await db.ScalarAsync<string>(
                $"""
                SELECT string_agg(concat_ws('/', stake, entry, main_most, side_least, side_most, capacity, CASE WHEN always_on THEN 't' ELSE 'f' END), ',' ORDER BY id)
                  FROM game.xidach_table WHERE game_id = {GameId} AND kind = 1
                """));
    }

    [Fact]
    public async Task A_round_moves_only_forward_and_is_never_voided_once_dealt()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var player = await world.SeatedAsync(table, 100_000, Ct);
        var round = await world.BettingAsync(lease, table, Ct);

        // Betting cannot jump to the dealer or the settlement.
        await AssertRefusedAsync(db, "GAM01", $"UPDATE game.xidach_round SET status = 3 WHERE id = {round}");
        await AssertRefusedAsync(db, "GAM01", $"UPDATE game.xidach_round SET status = 4, settled_at = now() WHERE id = {round}");

        Assert.True((await world.BetAsync(round, table, player, "bet-1", MainBet(5_000))).IsDone);
        Assert.Equal(Platform.Infrastructure.Games.XiDach.XiDachDealOutcome.Dealt, await world.DealAsync(lease, round, new ScriptedDeck("9C", "9B", "7R", "6R"), Ct));

        // Dealt: its results begin to show — no void, no way back to betting, no second deal.
        await AssertRefusedAsync(db, "GAM01", $"UPDATE game.xidach_round SET status = 6, voided_at = now() WHERE id = {round}");
        await AssertRefusedAsync(db, "GAM01", $"UPDATE game.xidach_round SET status = 1 WHERE id = {round}");
        await AssertRefusedAsync(db, "GAM02", $"UPDATE game.xidach_round SET dealer_cards = '{{1,2}}' WHERE id = {round}");
        await AssertRefusedAsync(db, "GAM02", $"UPDATE game.xidach_round SET host_at = host_at + interval '1 minute' WHERE id = {round}");
        await AssertRefusedAsync(db, "GAM02", $"UPDATE game.xidach_round SET closes_at = closes_at - interval '1 second' WHERE id = {round}");
    }

    [Fact]
    public async Task A_table_has_one_live_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        await world.SeatedAsync(table, 100_000, Ct);
        await world.BettingAsync(lease, table, Ct);

        await AssertRefusedAsync(
            db,
            "23505",
            $"""
            INSERT INTO game.xidach_round (game_id, table_id, gn, rules_version, solo, stake, main_most, side_least, side_most, opens_at, betting_at, closes_at)
            VALUES ({GameId}, {table}, nextval('game.xidach_round_gn'), 1, false, 1000, 200000, 1000, 20000, now(), now() + interval '2 s', now() + interval '17 s')
            """);
    }

    [Fact]
    public async Task Bets_and_positions_are_written_only_while_their_round_takes_bets()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var player = await world.SeatedAsync(table, 100_000, Ct);
        var other = await world.SeatedAsync(table, 100_000, Ct);
        var round = await world.BettingAsync(lease, table, Ct);
        Assert.True((await world.BetAsync(round, table, player, "bet-1", MainBet(5_000))).IsDone);
        await world.DealAsync(lease, round, new ScriptedDeck("9C", "9B", "7R", "6R"), Ct);

        await AssertRefusedAsync(
            db,
            "GAM03",
            $"INSERT INTO game.xidach_bet (round_id, player_id, login_id, command_id, hand_no, gate, total, amount) VALUES ({round}, {player.Id}, {player.LoginId}, 'late', 0, 1, 9000, 4000)");
        await AssertRefusedAsync(db, "GAM03", $"INSERT INTO game.xidach_round_player (round_id, player_id, stake) VALUES ({round}, {other.Id}, 1000)");
        await AssertRefusedAsync(db, "GAM04", $"UPDATE game.xidach_round_player SET stake = stake + 1 WHERE round_id = {round}");
    }

    [Fact]
    public async Task A_bet_names_a_gate_of_the_client_and_a_cross_bet_another_player()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var player = await world.SeatedAsync(table, 100_000, Ct);
        var round = await world.BettingAsync(lease, table, Ct);
        Assert.True((await world.BetAsync(round, table, player, "bet-1", MainBet(5_000))).IsDone);

        string Insert(int hand, int gate, string target, long total, long amount) =>
            $"INSERT INTO game.xidach_bet (round_id, player_id, login_id, command_id, hand_no, gate, target_id, total, amount) VALUES ({round}, {player.Id}, {player.LoginId}, 'x', {hand}, {gate}, {target}, {total}, {amount})";

        await AssertRefusedAsync(db, "23514", Insert(0, 5, "NULL", 6_000, 1_000));
        await AssertRefusedAsync(db, "23514", Insert(1, 2, "NULL", 6_000, 1_000));
        await AssertRefusedAsync(db, "23514", Insert(0, 4, "NULL", 6_000, 1_000));
        await AssertRefusedAsync(db, "23514", Insert(0, 4, player.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), 6_000, 1_000));
        await AssertRefusedAsync(db, "23514", Insert(0, 1, "NULL", 6_000, 7_000));

        // A total is taken once: the same total again on the same gate is the request already applied.
        await AssertRefusedAsync(db, "23505", Insert(0, 1, "NULL", 5_000, 1_000));
    }

    [Fact]
    public async Task A_hand_only_gains_cards_while_its_round_draws_and_its_result_is_written_by_the_settlement_alone()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var player = await world.SeatedAsync(table, 100_000, Ct);
        var round = await world.BettingAsync(lease, table, Ct);
        Assert.True((await world.BetAsync(round, table, player, "bet-1", MainBet(5_000))).IsDone);

        // 9♥ 7♦ against 9♠ 6♦: the dealer, at 15 with a hand left to check, takes a 2♣.
        var deck = new ScriptedDeck("9C", "9B", "7R", "6R", "2H");
        await world.DealAsync(lease, round, deck, Ct);

        await AssertRefusedAsync(db, "GAM04", $"UPDATE game.xidach_hand SET cards = cards[1:1] WHERE round_id = {round}");
        await AssertRefusedAsync(db, "GAM04", $"UPDATE game.xidach_hand SET cards = '{{1,2}}' WHERE round_id = {round}");
        await AssertRefusedAsync(db, "GAM04", $"UPDATE game.xidach_hand SET dealer_count = 2 WHERE round_id = {round}");
        await AssertRefusedAsync(db, "GAM04", $"UPDATE game.xidach_round_player SET returned = 0, extra_due = 0, extra_paid = 0 WHERE round_id = {round}");

        await world.PlanAsync(lease, round, deck, Ct);
        await AssertRefusedAsync(db, "GAM04", $"UPDATE game.xidach_hand SET cards = cards || 3::smallint WHERE round_id = {round}");
        await AssertRefusedAsync(db, "GAM04", $"UPDATE game.xidach_hand SET stood = false WHERE round_id = {round}");
        await AssertRefusedAsync(db, "GAM04", $"UPDATE game.xidach_round_player SET returned = 0, extra_due = 0, extra_paid = 0 WHERE round_id = {round}");

        await world.SettleAsync(lease, round, Ct);
        await AssertRefusedAsync(db, "GAM04", $"UPDATE game.xidach_round_player SET extra_paid = 0 WHERE round_id = {round}");
    }

    [Fact]
    public async Task The_runtime_role_deletes_nothing_and_rewrites_no_fixed_column()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var player = await world.SeatedAsync(table, 100_000, Ct);
        var round = await world.BettingAsync(lease, table, Ct);
        Assert.True((await world.BetAsync(round, table, player, "bet-1", MainBet(5_000))).IsDone);

        foreach (var name in new[] { "xidach_table", "xidach_seat", "xidach_setting", "xidach_round", "xidach_hand", "xidach_round_player", "xidach_bet", "xidach_move" })
        {
            await AssertRefusedAsync(db, "42501", $"DELETE FROM game.{name}");
        }

        await AssertRefusedAsync(db, "42501", $"UPDATE game.xidach_table SET stake = 1 WHERE id = {table}");
        await AssertRefusedAsync(db, "42501", $"UPDATE game.xidach_round SET gn = 5 WHERE id = {round}");
        await AssertRefusedAsync(db, "42501", $"UPDATE game.xidach_bet SET amount = 1 WHERE round_id = {round}");
        await AssertRefusedAsync(db, "GAM02", $"UPDATE game.xidach_table SET seq = seq WHERE id = {table}");
    }
}
