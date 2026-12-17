using Games.XiDach;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Infrastructure.Games.XiDach;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using static Platform.Ledger.Tests.XiDach.XiDachWorld;

namespace Platform.Ledger.Tests.XiDach;

/// <summary>
/// V737 (docs/KE-HOACH-DON-SUNWIN.md step 2, package 2D-solo): Xì Dách plays public tables alone. On a database that already holds a round
/// of 2422 played to its settlement — its hands, bets and moves, all on hand 0 —, as production does, it changes nothing and the books
/// reconcile clean at the end of the stream; a solo table, a solo round, or a hand, a bet or a move on a hand other than 0 stops it, and
/// nothing of it stays: the code from this version would read such a row as a public one.
/// Cards: rank A 2…9 M(10) J Q K, suit C ♥ · R ♦ · H ♣ · B ♠.
/// </summary>
public sealed class XiDachPublicTablesOnlyMigrationTests(PostgresFixture fixture)
{
    /// <summary>V736, the newest migration before V737.</summary>
    private const string V736 = "20261221070000_RemoveLiveGames305306325329";

    private const string V737 = "20261221080000_XiDachPublicTablesOnly";

    /// <summary>The family's rows, counted table by table: what V737 leaves as it found them.</summary>
    private const string Rows =
        """
        SELECT 'tables=' || (SELECT count(*) FROM game.xidach_table) || ' seats=' || (SELECT count(*) FROM game.xidach_seat)
               || ' rounds=' || (SELECT count(*) FROM game.xidach_round) || ' players=' || (SELECT count(*) FROM game.xidach_round_player)
               || ' hands=' || (SELECT count(*) FROM game.xidach_hand) || ' bets=' || (SELECT count(*) FROM game.xidach_bet)
               || ' moves=' || (SELECT count(*) FROM game.xidach_move)
        """;

    /// <summary>Every ledger account: id, kind, balance and the count of its entries, in order.</summary>
    private const string Accounts =
        "SELECT string_agg(id || ':' || kind || ':' || balance || ':' || entry_seq, ',' ORDER BY id) FROM ledger.account";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task V737_changes_nothing_where_a_public_round_was_played_to_its_end_and_the_books_reconcile_clean()
    {
        string? rows = null;
        string? accounts = null;
        ReconciliationReport? report = null;
        await fixture.MigrateThroughWithStoresAsync(
            V736,
            async db =>
            {
                await PlayAsync(db);
                rows = await db.ScalarAsync<string>(Rows);

                // V260's six public tables of 422 (kept for step 4) and V721's six of 2422; the round's two seats, two players, two hands, four
                // bets, two stands.
                Assert.Equal("tables=12 seats=2 rounds=1 players=2 hands=2 bets=4 moves=2", rows);
                Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.xidach_table WHERE kind <> 1"));
                Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.xidach_round WHERE solo"));
                accounts = await db.ScalarAsync<string>(Accounts);
            },
            async db =>
            {
                Assert.Equal(rows, await db.ScalarAsync<string>(Rows));
                Assert.Equal(accounts, await db.ScalarAsync<string>(Accounts));
            },
            V737,
            atLatest: async db => report = await Reconciler(db).RunAsync(Ct));

        Assert.NotNull(report);
        Assert.True(report.AccountsExamined > 0, "the reconciliation saw no ledger account");
        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
    }

    /// <summary>
    /// Refused, with what stops it named: the round played as above, then one row of it made what this version cannot read — a solo
    /// table beside it, the round made solo, its first hand, a main bet or a move put on hand 1. The migration is one transaction: nothing
    /// of it stays.
    /// </summary>
    [Theory]
    [InlineData("solo-table", "a solo table")]
    [InlineData("solo-round", "a solo round")]
    [InlineData("hand", "a hand row names a hand other than 0")]
    [InlineData("bet", "a bet names a hand other than 0")]
    [InlineData("move", "a move names a hand other than 0")]
    public async Task V737_stops_on_a_solo_table_a_solo_round_or_a_hand_a_bet_or_a_move_on_another_hand(string what, string said)
    {
        var refused = await Record.ExceptionAsync(() => fixture.MigrateThroughWithStoresAsync(
            V736,
            async db => await (await PlayAsync(db)).AsOwnerAsync(Seed(what), Ct),
            _ => throw new InvalidOperationException("V737 went through"),
            V737));

        var postgres = Assert.IsType<PostgresException>(refused);
        Assert.Equal("P0001", postgres.SqlState);
        Assert.Contains(said, postgres.MessageText, StringComparison.Ordinal);
    }

    /// <summary>One row the code of V737 cannot read, written with the triggers off (<see cref="XiDachWorld.AsOwnerAsync"/>).</summary>
    private static string Seed(string what) => what switch
    {
        "solo-table" =>
            """
            INSERT INTO game.xidach_table (game_id, kind, owner_id, stake, entry, main_most, side_least, side_most, capacity)
            SELECT 2422, 2, min(player_id), 1000, 2000, 200000000, 1000, 20000000, 1 FROM game.xidach_seat
            """,
        "solo-round" => "UPDATE game.xidach_round SET solo = true",
        "hand" => "UPDATE game.xidach_hand SET hand_no = 1 WHERE ctid = (SELECT min(ctid) FROM game.xidach_hand)",
        "bet" => "UPDATE game.xidach_bet SET hand_no = 1 WHERE ctid = (SELECT min(ctid) FROM game.xidach_bet WHERE gate = 1)",
        "move" => "UPDATE game.xidach_move SET hand_no = 1 WHERE ctid = (SELECT min(ctid) FROM game.xidach_move)",
        _ => throw new ArgumentOutOfRangeException(nameof(what), what, "Not a seed."),
    };

    /// <summary>
    /// A round of 2422 played as the gen-B portals play it, to its settlement: A 9♥ 9♦ (a pair, 18) with a pair bet, B K♥ 7♦ (17) with a
    /// cross bet on A, both standing; the dealer K♣ 9♣ (19) stands: both lose, A's pair pays.
    /// </summary>
    private static async Task<XiDachWorld> PlayAsync(TestDatabase db)
    {
        var world = await PartWayAsync(db, XiDachVariants.AutoDrawTo21GameId);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var a = await world.SeatedAsync(table, 100_000, Ct);
        var b = await world.SeatedAsync(table, 100_000, Ct);
        var round = await world.BettingAsync(lease, table, Ct);
        Assert.True((await world.BetAsync(round, table, a, Command(), MainBet(10_000), PlayerPair(1_000))).IsDone);
        Assert.True((await world.BetAsync(round, table, b, Command(), MainBet(20_000), Cross(a, 2_000))).IsDone);

        var deck = Deal([(a.Id, "9C", "9R"), (b.Id, "KC", "7R")], ("KH", "9H"));
        Assert.Equal(XiDachDealOutcome.Dealt, await world.DealAsync(lease, round, deck, Ct));
        await world.DrawingAsync(round, Ct);
        Assert.Equal(XiDachAnswer.Done, await world.Store.StandAsync(round, a.Id, Command(), Ct));
        Assert.Equal(XiDachAnswer.Done, await world.Store.StandAsync(round, b.Id, Command(), Ct));
        await world.PlanAsync(lease, round, deck, Ct);
        await world.SettleAsync(lease, round, Ct);
        Assert.Equal(XiDachRoundStatus.Settled, (await world.RoundAsync(round, Ct)).Status);
        return world;
    }

    private static LedgerReconciler Reconciler(TestDatabase db) =>
        new(db.App, new OutboxMonitor(db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }), new RecordingLogger<LedgerReconciler>());
}
