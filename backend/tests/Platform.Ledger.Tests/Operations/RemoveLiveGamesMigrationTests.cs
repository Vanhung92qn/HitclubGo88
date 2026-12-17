using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Relay;
using Platform.Infrastructure.Games.Volta;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Live.Relay;
using Platform.Ledger.Tests.Outbox;

namespace Platform.Ledger.Tests.Operations;

/// <summary>
/// V736 (docs/KE-HOACH-DON-SUNWIN.md step 2, package 2G) on a database that already holds rows of the four Live games it takes out of this
/// line — Tài Xỉu Live (305), Xóc Đĩa Live (306), Volta S (325), Xóc Đĩa Jackpot (329) — as production does: a template the fixture clones
/// holds none, so a migration that only passes there proves nothing (CLAUDE.md §4). Their switches, the rows that point at them and their
/// lease rows go; their Live rows stay; the reconciliation is clean after it (GameHasItsSwitch); a betting round still live, an escrow
/// holding coins or a crowd pool of theirs stops it. And the deploy's order: a receiver of the code before this one, still serving the
/// fifteen games, goes on applying the relay — the four's Dealer rows and every other game's — on the migrated database.
/// </summary>
public sealed class RemoveLiveGamesMigrationTests(PostgresFixture fixture)
{
    /// <summary>V733, the newest migration before V736.</summary>
    private const string BeforeV736 = "20261221040000_RemoveGames426And415And422";

    /// <summary>V736: the end these tests were written for.</summary>
    private const string V736 = "20261221070000_RemoveLiveGames305306325329";

    /// <summary>Xóc Đĩa Techplay, a Live game this line keeps.</summary>
    private const short Techplay = 321;

    /// <summary>Volta, a Live game this line keeps.</summary>
    private const short Volta = 313;

    /// <summary>The games a receiver of the code before this package serves (its LiveFakeFeed.Games): the fifteen, the four among them.</summary>
    private static readonly IReadOnlySet<int> ServedBefore =
        new HashSet<int> { 305, 306, 313, 320, 321, 322, 323, 324, 325, 327, 328, 329, 435, 2305, 2306 };

    /// <summary>The four, as they stand in <see cref="SwitchesAndLeases"/>'s lists.</summary>
    private static readonly string[] Removed = [",305,", ",306,", ",325,", ",329,"];

    /// <summary>Every game with a switch, then every game with a lease, each list in order.</summary>
    private const string SwitchesAndLeases =
        """
        SELECT (SELECT string_agg(game_id::text, ',' ORDER BY game_id) FROM game.game_switch) || ' / '
               || (SELECT string_agg(game_id::text, ',' ORDER BY game_id) FROM game.lease)
        """;

    /// <summary>The rows V736 deletes or leaves, counted by table and game: "table:game=count", in order.</summary>
    private const string Rows =
        """
        SELECT string_agg(line, ' ' ORDER BY line) FROM (
            SELECT 'window:' || coalesce(game_id::text, 'site') || '=' || count(*) AS line FROM game.maintenance_window GROUP BY game_id
            UNION ALL SELECT 'crowd:' || game_id || '=' || count(*) FROM game.crowd_settings GROUP BY game_id
            UNION ALL SELECT 'dealer:' || game_id || '=' || count(*) FROM game.live_round GROUP BY game_id
            UNION ALL SELECT 'bets:' || game_id || '=' || count(*) FROM game.live_bet_round GROUP BY game_id
            UNION ALL SELECT 'escrow:' || r.game_id || '=' || count(*)
                        FROM ledger.account AS a JOIN game.live_bet_round AS r ON r.id = a.owner_id WHERE a.kind = 73 GROUP BY r.game_id
            UNION ALL SELECT 'match:' || game_id || '=' || count(*) FROM game.volta_match GROUP BY game_id) AS lines
        """;

    /// <summary>
    /// The rows that point at a switch: a window of 305 that ran and ended, one of 329 still to come, one of Xóc Đĩa Techplay (321) and
    /// one of the whole site, which stay; Xóc Đĩa Live's crowd settings, a copy of Tài Xỉu's, which go, and Tài Xỉu's, which stay.
    /// </summary>
    private const string RowsPointingAtSwitches =
        """
        INSERT INTO game.maintenance_window (request_id, game_id, starts_at, ends_at, created_by, created_by_name, began_at, closed_switch, ended_at)
        VALUES (gen_random_uuid(), 305, now() - interval '2 hours', now() - interval '1 hour', 1, 'admin', now() - interval '2 hours', true,
                now() - interval '1 hour');
        INSERT INTO game.maintenance_window (request_id, game_id, starts_at, ends_at, created_by, created_by_name)
        VALUES (gen_random_uuid(), 329, now() + interval '1 hour', now() + interval '2 hours', 1, 'admin'),
               (gen_random_uuid(), 321, now() + interval '1 hour', now() + interval '2 hours', 1, 'admin'),
               (gen_random_uuid(), NULL, now() + interval '3 hours', now() + interval '4 hours', 1, 'admin');
        INSERT INTO game.crowd_settings
               (game_id, enabled, peak_bettors, peak_stake, hourly_percent, jitter_percent, chunk_ms, share_max, counter_cap, counter_step_max,
                counter_percent, counter_quiet_ms, changed_at, changed_by)
        SELECT 306, enabled, peak_bettors, peak_stake, hourly_percent, jitter_percent, chunk_ms, share_max, counter_cap, counter_step_max,
               counter_percent, counter_quiet_ms, changed_at, changed_by
          FROM game.crowd_settings WHERE game_id = 100;
        """;

    /// <summary>
    /// A betting round of 306 voided an hour ago, its escrow (73) empty: its money is done, so V736 may go and leaves both where they are.
    /// Written as the owner with the triggers off, so that the round needs no Dealer round nor the escrow a journal of its own.
    /// </summary>
    private const string EndedBetRound =
        """
        BEGIN;
        SET LOCAL session_replication_role = replica;
        WITH round AS (
            INSERT INTO game.live_bet_round (game_id, session_id, status, opens_at, closes_at, dealer_closes_at, closed_at, voided_at, void_reason)
            SELECT 306, 1, 4, t, t + interval '30 seconds', t + interval '35 seconds', t + interval '30 seconds', t + interval '40 seconds', 1
              FROM (SELECT now() - interval '1 hour' AS t) AS fixed
            RETURNING id)
        INSERT INTO ledger.account (kind, allow_negative, singleton, owner_id, balance) SELECT 73, false, false, id, 0 FROM round;
        COMMIT;
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task V736_takes_the_four_games_switches_leases_and_the_rows_pointing_at_them_and_leaves_their_live_rows()
    {
        string? switchesBefore = null;
        string? switchesAfter = null;
        ReconciliationReport? report = null;
        await fixture.MigrateThroughWithStoresAsync(
            BeforeV736,
            async db =>
            {
                await ExecuteAsync(db.Admin, RowsPointingAtSwitches);
                await ExecuteAsync(db.Admin, EndedBetRound);
                // Dealer rows of the four, as the relay wrote them: a Tài Xỉu Live round with its result, a Xóc Đĩa Jackpot round open, a
                // Volta S match.
                var rounds = new LiveRoundStore(db.App);
                var now = DateTimeOffset.UtcNow;
                Assert.Equal(LiveSettleResult.Settled, (await rounds.SettleAsync(305, 1, "1,2,3", null, null, null, false, now, Ct)).Result);
                await rounds.OpenAsync(329, 1, now, now.AddMinutes(1), 60, false, "Lan", Ct);
                await new VoltaMatchStore(db.App).RecordMatchAsync(Match(325, "first"), Ct);
                Assert.Equal(
                    "bets:306=1 crowd:100=1 crowd:306=1 dealer:305=1 dealer:329=1 escrow:306=1 match:325=1 window:305=1 window:321=1 "
                    + "window:329=1 window:site=1",
                    await ScalarAsync<string>(db.Admin, Rows));
                switchesBefore = await ScalarAsync<string>(db.Admin, SwitchesAndLeases);
                // Each of the four has its switch and its lease row.
                Assert.All(Removed, game => Assert.Equal(2, CountOf(switchesBefore, game)));
            },
            async db =>
            {
                switchesAfter = await ScalarAsync<string>(db.Admin, SwitchesAndLeases);
                Assert.Equal(
                    "bets:306=1 crowd:100=1 dealer:305=1 dealer:329=1 escrow:306=1 match:325=1 window:321=1 window:site=1",
                    await ScalarAsync<string>(db.Admin, Rows));
            },
            V736,
            atLatest: async db => report = await ReconcileAsync(db));

        // The reconciliation first: a lease left without its switch is its GameHasItsSwitch.
        AssertReconciledClean(report);
        Assert.Equal(
            Removed.Aggregate(switchesBefore!, (switches, game) => switches.Replace(game, ",", StringComparison.Ordinal)),
            switchesAfter);
    }

    /// <summary>
    /// Refused, with what stops it named: a betting round of one of the four not yet settled or voided (open, closed or frozen to void: its
    /// stakes in its escrow), a settled round whose escrow (73) still holds coins, or a crowd pool of theirs (a crowd player whose coins are
    /// the game's). The migration is one transaction: nothing of it stays.
    /// </summary>
    [Theory]
    [InlineData("305-open", "still live")]
    [InlineData("306-closed", "still live")]
    [InlineData("329-frozen", "still live")]
    [InlineData("325-escrow", "holds coins")]
    [InlineData("329-crowd-pool", "a crowd pool")]
    public async Task V736_stops_on_a_live_betting_round_an_escrow_holding_coins_or_a_crowd_pool_of_theirs(string what, string said)
    {
        var refused = await Record.ExceptionAsync(() => fixture.MigrateThroughAsync(
            BeforeV736,
            owner => ExecuteAsync(owner, AsOwner(Seed(what))),
            _ => throw new InvalidOperationException("V736 went through"),
            V736));

        var postgres = Assert.IsType<PostgresException>(refused);
        Assert.Equal(PostgresErrorCodes.RaiseException, postgres.SqlState);
        Assert.Contains(said, postgres.MessageText, StringComparison.Ordinal);
    }

    /// <summary>
    /// The deploy's order (the relay risk of package 2G): the migrator runs V736 while the worker of the code before it still receives. That
    /// receiver serves the fifteen games — the four among them — and the Sunwin stack's source hands every game's rows whatever a receiver
    /// names. On the migrated database it goes on applying them all: the four's Dealer rows still written (no Live table has a foreign key
    /// to the switch, and their CHECKs still admit the four until step 4), and the rows of the games this line keeps beside them, read
    /// after read, its cursor moving on. The receiver of this package passes the four's rows over and takes the rest.
    /// </summary>
    [Fact]
    public async Task A_receiver_of_the_code_before_V736_goes_on_applying_the_relay_on_the_migrated_database_for_every_game()
    {
        await using var source = await fixture.CreateDatabaseAsync();
        var relay = new RelaySource(source.App);
        var rounds = new LiveRoundStore(source.App);
        var volta = new VoltaMatchStore(source.App);
        var now = DateTimeOffset.UtcNow;
        await rounds.OpenAsync(305, 1, now, now.AddMinutes(1), 60, false, "Lan", Ct);
        await rounds.OpenAsync(Techplay, 1, now, now.AddMinutes(1), 60, false, "Mai", Ct);
        await volta.RecordFrameAsync(Volta, "https://player/first/", Ct);
        await volta.RecordMatchAsync(Match(325, "first"), Ct);
        var first = await relay.ReadAsync(null, Ct);
        Assert.Equal(4, first.Count);

        await fixture.MigrateThroughWithStoresAsync(
            BeforeV736,
            async db => Assert.Equal(new LiveRelayApplied(4, 0, 0, 0), await ReceiveAsync(db, first, ServedBefore)),
            async db =>
            {
                Assert.Equal(0L, await ScalarAsync<long>(
                    db.Admin,
                    "SELECT (SELECT count(*) FROM game.game_switch WHERE game_id IN (305, 306, 325, 329)) + (SELECT count(*) FROM game.lease WHERE game_id IN (305, 306, 325, 329))"));

                // The source goes on: 305's result, Techplay's result and its next round, Volta's next frame, Volta S's match again.
                Assert.Equal(LiveSettleResult.Settled, (await rounds.SettleAsync(305, 1, "1,2,3", null, null, null, false, now, Ct)).Result);
                Assert.Equal(LiveSettleResult.Settled, (await rounds.SettleAsync(Techplay, 1, "A", null, null, null, false, now, Ct)).Result);
                await rounds.OpenAsync(Techplay, 2, now, now.AddMinutes(1), 60, false, "Mai", Ct);
                await volta.RecordFrameAsync(Volta, "https://player/next/", Ct);
                await volta.RecordMatchAsync(Match(325, "next"), Ct);
                var next = await relay.ReadAsync(RelayCursor.Of(first), Ct);
                Assert.Equal(5, next.Count);

                Assert.Equal(new LiveRelayApplied(5, 0, 0, 0), await ReceiveAsync(db, next, ServedBefore));
                Assert.Equal(
                    "305:1:2 321:1:2 321:2:1 | 313 https://player/next/ | 325 https://cdn/next.m3u8",
                    await ScalarAsync<string>(
                        db.Admin,
                        """
                        SELECT concat(
                          (SELECT string_agg(concat(game_id, ':', session_id, ':', phase), ' ' ORDER BY game_id, session_id) FROM game.live_round),
                          ' | ', (SELECT string_agg(concat(game_id, ' ', video_base), ' ') FROM game.volta_feed),
                          ' | ', (SELECT string_agg(concat(game_id, ' ', video_link), ' ') FROM game.volta_match))
                        """));

                // The worker of this package, on the same read: the kept games' rows already here, the four's passed over.
                Assert.Equal(new LiveRelayApplied(0, 3, 0, 0, NotServed: 2), await ReceiveAsync(db, next, served: null));
            },
            V736);
    }

    private static VoltaMatchSighting Match(short game, string word) =>
        VoltaMatchSighting.Of(game, 406203, "Napoli", "Tottenham", DateTimeOffset.UtcNow, null, null, null, $"https://cdn/{word}.m3u8", null, null, null)!;

    /// <summary>A receiver's applier on <paramref name="db"/>: one serving <paramref name="served"/>, or this package's own games when null.</summary>
    private static async Task<LiveRelayApplied> ReceiveAsync(TestDatabase db, LiveRelayChanges changes, IReadOnlySet<int>? served)
    {
        var (rounds, tokens, matches) = (new LiveRoundStore(db.App), new LiveTokenVault(db.App), new VoltaMatchStore(db.App));
        var applier = served is null ? new LiveRelayApplier(rounds, tokens, matches) : new LiveRelayApplier(rounds, tokens, matches) { Served = served };
        await using var connection = await db.App.OpenConnectionAsync(Ct);
        return await applier.ApplyAsync(connection, changes, restored: false, newRoundsAllowed: true, Ct);
    }

    private static string Seed(string what) => what switch
    {
        "305-open" =>
            """
            INSERT INTO game.live_bet_round (game_id, session_id, status, opens_at, closes_at, dealer_closes_at)
            VALUES (305, 1, 1, now(), now() + interval '30 seconds', now() + interval '35 seconds');
            """,
        "306-closed" =>
            """
            INSERT INTO game.live_bet_round (game_id, session_id, status, opens_at, closes_at, dealer_closes_at, closed_at)
            VALUES (306, 1, 2, now() - interval '40 seconds', now() - interval '10 seconds', now() - interval '5 seconds', now() - interval '10 seconds');
            """,
        "329-frozen" =>
            """
            INSERT INTO game.live_bet_round (game_id, session_id, status, opens_at, closes_at, dealer_closes_at, closed_at, void_reason)
            VALUES (329, 1, 5, now() - interval '40 seconds', now() - interval '10 seconds', now() - interval '5 seconds', now() - interval '10 seconds', 1);
            """,
        "325-escrow" =>
            """
            WITH round AS (
                INSERT INTO game.live_bet_round
                       (game_id, session_id, status, opens_at, closes_at, dealer_closes_at, closed_at, settled_at, result_raw, rake_bp)
                VALUES (325, 1, 3, now() - interval '40 seconds', now() - interval '10 seconds', now() - interval '5 seconds',
                        now() - interval '10 seconds', now(), '1-0', 0)
                RETURNING id)
            INSERT INTO ledger.account (kind, allow_negative, singleton, owner_id, balance) SELECT 73, false, false, id, 5000 FROM round;
            """,
        // A crowd pool is a crowd player's (trg_crowd_pool_is_crowd): with the triggers off, so that the row needs no player of its own.
        "329-crowd-pool" => "INSERT INTO game.crowd_pool (game_id, side, player_id) VALUES (329, 1, -1);",
        _ => throw new ArgumentOutOfRangeException(nameof(what), what, null),
    };

    /// <summary><paramref name="sql"/> as the owner with the triggers off: the rows need no Dealer round, journal or player of their own.</summary>
    private static string AsOwner(string sql) => $"BEGIN; SET LOCAL session_replication_role = replica; {sql} COMMIT;";

    private static int CountOf(string text, string part)
    {
        var count = 0;
        for (var at = text.IndexOf(part, StringComparison.Ordinal); at >= 0; at = text.IndexOf(part, at + 1, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    /// <summary>A reconciliation of the whole database, as the worker runs it. Run at the end of the stream (the fixture's atLatest).</summary>
    private static Task<ReconciliationReport> ReconcileAsync(TestDatabase db) =>
        new LedgerReconciler(
                db.App,
                new OutboxMonitor(db.App),
                Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
                new RecordingLogger<LedgerReconciler>())
            .RunAsync(Ct);

    /// <summary>The reconciliation ran at the end of the stream, over a ledger it saw, and found nothing.</summary>
    private static void AssertReconciledClean(ReconciliationReport? report)
    {
        Assert.NotNull(report);
        Assert.True(report.AccountsExamined > 0, "the reconciliation saw no ledger account");
        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
    }

    private static async Task ExecuteAsync(NpgsqlDataSource owner, string sql)
    {
        await using var command = owner.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<T> ScalarAsync<T>(NpgsqlDataSource owner, string sql)
    {
        await using var command = owner.CreateCommand(sql);
        return (T)(await command.ExecuteScalarAsync(Ct))!;
    }
}
