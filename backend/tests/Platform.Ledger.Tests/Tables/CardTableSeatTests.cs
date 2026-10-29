using System.Collections.Immutable;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Tables;

/// <summary>
/// Who sits where (docs/THIET-KE-P6.md §5.8; seam 1, <see cref="ISeatRegistry"/>) and the round ids, on real PostgreSQL,
/// through the runtime role: "one table per account" and "one player per place" are the database's indexes — V19 —, a
/// sitting is its row, and every answer of a seat that is not "seated" wrote nothing.
/// </summary>
public sealed class CardTableSeatTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_table_is_opened_under_its_hosts_claim_and_a_seat_is_one_row_with_the_players_table_stack_opened()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var ann = await world.PlayerAsync(123_456);
        Assert.Null(await db.Ledger.FindBalanceAsync(AccountKind.PlayerTableStack, ann.Id, Ct));

        var table = Assert.IsType<TableOpening.Opened>(await world.Store.OpenTableAsync(world.Host, CardTableWorld.Game, 5_000, 4, Ct)).TableId;
        var seated = Assert.IsType<Seating.Seated>(await world.Store.SeatAsync(world.Host, new SeatKey(table, 2, ann.Id), Ct));
        var standing = Assert.IsType<StoreAnswer<PlayerStanding>.Done>(await world.Store.ReadStandingAsync(ann.Id, Ct)).Value;

        Assert.InRange(table, 1, 1_999_999_999);
        Assert.Equal(
            $"{CardTableWorld.Game}:1:{world.Host.Epoch}:5000:4:1",
            await db.ScalarAsync<string>($"SELECT concat_ws(':', game_id, host_slot, host_epoch, stake, seats, status) FROM game.card_table WHERE id = {table}"));
        Assert.Equal(new SeatRow(seated.SeatRowId, new SeatKey(table, 2, ann.Id), CardTableWorld.Game, 5_000, 4, 1, world.Host.Epoch), standing.Seat);
        Assert.Equal(new PlayerBalances(ann.Id, 123_456, 1, 0, 0), standing.Balances);
        Assert.Equal(0, standing.TableStack);
        Assert.Empty(standing.Notices);
        Assert.Equal(0, await db.Ledger.FindBalanceAsync(AccountKind.PlayerTableStack, ann.Id, Ct));
        Assert.Equal(1L, await world.CountAsync($"game.card_seat WHERE id = {seated.SeatRowId} AND table_id = {table} AND seat = 2 AND player_id = {ann.Id} AND left_at IS NULL"));
    }

    /// <summary>
    /// V19: one table per account. Two hosts — two slots, two connections — seat the same player at their own tables at
    /// the same moment, a thousand times: exactly one of them seats it, the other reads "seated elsewhere", and the
    /// database never holds two open rows of one player.
    /// </summary>
    [Fact]
    public async Task Two_hosts_that_seat_the_same_player_at_the_same_moment_never_both_succeed()
    {
        const int Players = 4;
        const int RacesAPlayer = 250;
        await using var db = await fixture.CreateDatabaseAsync();
        await using var pool = RuntimeRolePool.Create(db, RuntimeRolePool.SizeFor(Players * 2));
        var world = await CardTableWorld.CreateAsync(db);
        var blue = world.Host;
        var green = await world.ClaimAsync(slot: 2);
        var store = world.AnotherStore(pool, TestDatabase.LedgerOver(pool));
        var players = new List<TestPlayer>();
        for (var i = 0; i < Players; i++)
        {
            players.Add(await world.PlayerAsync());
        }

        var wins = await Task.WhenAll(players.Select((player, index) => Task.Run(
            async () =>
            {
                var blueTable = await world.TableAsync(host: blue);
                var greenTable = await world.TableAsync(host: green);
                var (onBlue, onGreen) = (0, 0);
                for (var race = 0; race < RacesAPlayer; race++)
                {
                    var blueFirst = (race + index) % 2 == 0;
                    var first = store.SeatAsync(blueFirst ? blue : green, new SeatKey(blueFirst ? blueTable : greenTable, 0, player.Id), Ct);
                    var second = store.SeatAsync(blueFirst ? green : blue, new SeatKey(blueFirst ? greenTable : blueTable, 0, player.Id), Ct);
                    var answers = await Task.WhenAll(first, second);

                    var seated = Assert.Single(answers.OfType<Seating.Seated>());
                    Assert.Single(answers.OfType<Seating.SeatedElsewhere>());
                    Assert.Equal(1L, await world.CountAsync($"game.card_seat WHERE player_id = {player.Id} AND left_at IS NULL"));
                    _ = (answers[0] is Seating.Seated) == blueFirst ? onBlue++ : onGreen++;
                    Assert.True(Assert.IsType<StoreAnswer<bool>.Done>(await store.EndSeatAsync(seated.SeatRowId, Ct)).Value);
                }

                return (onBlue, onGreen);
            },
            Ct)));

        Assert.Equal(Players * RacesAPlayer, wins.Sum(win => win.onBlue + win.onGreen));
        Assert.True(wins.Sum(win => win.onBlue) > 0 && wins.Sum(win => win.onGreen) > 0, "The race was never won by both sides.");
        Assert.Equal((long)Players * RacesAPlayer, await world.CountAsync("game.card_seat"));
        Assert.Equal(0L, await world.CountAsync("game.card_seat WHERE left_at IS NULL"));
    }

    /// <summary>One player per place, and the answers of a seat that is not given: each of them wrote nothing.</summary>
    [Fact]
    public async Task A_seat_is_refused_for_a_place_that_is_taken_a_player_seated_elsewhere_and_a_table_that_is_not_open()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var table = await world.TableAsync();
        var closed = await world.TableAsync();
        await world.Store.CloseTableAsync(closed, Ct);
        await world.SitAsync(table, 0, ann);

        var placeTaken = await world.Store.SeatAsync(world.Host, new SeatKey(table, 0, bob.Id), Ct);
        var elsewhere = await world.Store.SeatAsync(world.Host, new SeatKey(table, 1, ann.Id), Ct);
        var both = await world.Store.SeatAsync(world.Host, new SeatKey(table, 0, ann.Id), Ct);
        var closedTable = await world.Store.SeatAsync(world.Host, new SeatKey(closed, 0, bob.Id), Ct);
        var noTable = await world.Store.SeatAsync(world.Host, new SeatKey(closed + 1_000, 0, bob.Id), Ct);
        var otherIncarnation = await world.Store.SeatAsync(world.Host with { Incarnation = Guid.NewGuid() }, new SeatKey(table, 1, bob.Id), Ct);

        Assert.IsType<Seating.PlaceTaken>(placeTaken);
        Assert.IsType<Seating.SeatedElsewhere>(elsewhere);
        Assert.IsType<Seating.SeatedElsewhere>(both);
        Assert.IsType<Seating.TableNotOpen>(closedTable);
        Assert.IsType<Seating.TableNotOpen>(noTable);
        Assert.IsType<Seating.TableNotOpen>(otherIncarnation);
        Assert.Equal(1L, await world.CountAsync("game.card_seat"));
        Assert.IsType<Seating.Seated>(await world.Store.SeatAsync(world.Host, new SeatKey(table, 1, bob.Id), Ct));
    }

    /// <summary>
    /// A SITTING IS ITS ROW (seam revision 2, point 1): the end of an earlier sitting, arriving late, ends the row it
    /// names — closed already — and never the row of the same player's NEXT sitting at the same place.
    /// </summary>
    [Fact]
    public async Task Ending_a_seat_row_ends_that_row_alone_however_late_and_whoever_sits_at_its_place_by_now()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var ann = await world.PlayerAsync();
        var table = await world.TableAsync();
        var first = await world.SitAsync(table, 0, ann);

        var ended = await world.Store.EndSeatAsync(first, Ct);
        var second = await world.SitAsync(table, 0, ann);
        var late = await world.Store.EndSeatAsync(first, Ct);
        var unknown = await world.Store.EndSeatAsync(second + 1_000, Ct);

        Assert.True(Assert.IsType<StoreAnswer<bool>.Done>(ended).Value);
        Assert.False(Assert.IsType<StoreAnswer<bool>.Done>(late).Value);
        Assert.False(Assert.IsType<StoreAnswer<bool>.Done>(unknown).Value);
        Assert.NotEqual(first, second);
        Assert.Equal(second, Assert.IsType<StoreAnswer<PlayerStanding>.Done>(await world.Store.ReadStandingAsync(ann.Id, Ct)).Value.Seat!.Id);
        Assert.Equal(1L, await world.CountAsync($"game.card_seat WHERE id = {second} AND left_at IS NULL"));
    }

    /// <summary>
    /// THE SOCKET'S STOP TOKEN FLOWS INTO THE SEAT'S INSERT (the gateway's review). An attempt that is cancelled while its
    /// statement is on the server reaches the caller as <see cref="Seating.Unknown"/> — a VALUE, never a throw, and never
    /// "nothing was written": the registry writer's look takes it from there. An attempt cancelled before anything was
    /// sent is a value too — "unavailable": no statement left this process.
    /// </summary>
    [Fact]
    public async Task A_seat_attempt_that_is_cancelled_is_answered_as_a_value_unknown_once_its_statement_was_sent_and_never_thrown()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var ann = await world.PlayerAsync();
        var table = await world.TableAsync();
        var otherTable = await world.TableAsync();
        await using var tagged = RuntimeLedger.CreateDataSource(db, builder => builder.ApplicationName = "the-seat-that-is-cancelled");
        var store = world.AnotherStore(tagged, TestDatabase.LedgerOver(tagged));
        await EnsureStackAsync(world, ann);

        // Somebody else is seating the same player and has not committed: the store's INSERT waits for it.
        await using var owner = await db.Admin.OpenConnectionAsync(Ct);
        await using var uncommitted = await owner.BeginTransactionAsync(Ct);
        await using (var insert = new NpgsqlCommand($"INSERT INTO game.card_seat (table_id, seat, player_id) VALUES ({otherTable}, 1, {ann.Id})", owner, uncommitted))
        {
            await insert.ExecuteNonQueryAsync(Ct);
        }

        using var socket = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var seating = store.SeatAsync(world.Host, new SeatKey(table, 0, ann.Id), socket.Token);
        await WaitingBackendAsync(db, "the-seat-that-is-cancelled");
        await socket.CancelAsync();
        var sent = await seating;
        await uncommitted.RollbackAsync(Ct);

        // The socket ended before the join reached the store: nothing is sent, and that is said as a value as well.
        var neverSent = await store.SeatAsync(world.Host, new SeatKey(table, 0, ann.Id), socket.Token);
        var tableNeverSent = await store.OpenTableAsync(world.Host, CardTableWorld.Game, CardTableWorld.Stake, 2, socket.Token);

        Assert.IsType<Seating.Unknown>(sent);
        Assert.IsType<Seating.Unavailable>(neverSent);
        Assert.IsType<TableOpening.Unavailable>(tableNeverSent);
        Assert.Equal(0L, await world.CountAsync("game.card_seat"));

        // The place is free: the same player sits down there on its next join.
        Assert.IsType<Seating.Seated>(await store.SeatAsync(world.Host, new SeatKey(table, 0, ann.Id), Ct));
    }

    /// <summary>
    /// WHAT THE REGISTRY WRITER ASKS, as it asks it (docs/THIET-KE-P6.md §9, the store's points 10–12): each call at least
    /// once, again until "done". A row is ended whatever became of its table — a look ends a garbage row after the table
    /// was closed; a table closed twice and a row ended twice are "done" both times; a report sent again is recorded
    /// again, which is accepted; and a writer that is stopping — its token cancelled — is answered "unavailable" by every
    /// one of them: a value, never a throw, which would end its loop.
    /// </summary>
    [Fact]
    public async Task The_registry_writers_calls_are_done_when_repeated_end_a_row_of_a_closed_table_and_answer_a_value_to_a_writer_that_stops()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var table = await world.TableAsync();
        var (annRow, bobRow) = (await world.SitAsync(table, 0, ann), await world.SitAsync(table, 1, bob));
        var report = new TableReport(table, RoundId: null, ann.Id, [new SeatKey(table, 0, ann.Id), new SeatKey(table, 1, bob.Id)]);

        // The table's row is closed FIRST: its rows are ended after it, and a look still finds and ends one.
        var closed = (await world.Store.CloseTableAsync(table, Ct), await world.Store.CloseTableAsync(table, Ct));
        var found = Assert.IsType<StoreAnswer<PlayerStanding>.Done>(await world.Store.ReadStandingAsync(ann.Id, Ct)).Value;
        var ended = (await world.Store.EndSeatAsync(found.Seat!.Id, Ct), await world.Store.EndSeatAsync(annRow, Ct), await world.Store.EndSeatAsync(bobRow, Ct));
        var recorded = (await world.Store.RecordReportAsync(report, Ct), await world.Store.RecordReportAsync(report, Ct));

        Assert.Equal((true, false), (Assert.IsType<StoreAnswer<bool>.Done>(closed.Item1).Value, Assert.IsType<StoreAnswer<bool>.Done>(closed.Item2).Value));
        Assert.Equal(annRow, found.Seat.Id);
        Assert.Equal(
            (true, false, true),
            (Assert.IsType<StoreAnswer<bool>.Done>(ended.Item1).Value, Assert.IsType<StoreAnswer<bool>.Done>(ended.Item2).Value, Assert.IsType<StoreAnswer<bool>.Done>(ended.Item3).Value));
        Assert.NotEqual(Assert.IsType<StoreAnswer<long>.Done>(recorded.Item1).Value, Assert.IsType<StoreAnswer<long>.Done>(recorded.Item2).Value);
        Assert.Equal((0L, 2L), (await world.CountAsync("game.card_seat WHERE left_at IS NULL"), await world.CountAsync("game.card_report")));
        Assert.Null(Assert.IsType<StoreAnswer<PlayerStanding>.Done>(await world.Store.ReadStandingAsync(ann.Id, Ct)).Value.Seat);

        // The writer stops: every call it has under way, or makes next, is "unavailable" — and nothing more is written.
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();
        Assert.IsType<StoreAnswer<bool>.Unavailable>(await world.Store.EndSeatAsync(annRow, stop.Token));
        Assert.IsType<StoreAnswer<bool>.Unavailable>(await world.Store.CloseTableAsync(table, stop.Token));
        Assert.IsType<StoreAnswer<long>.Unavailable>(await world.Store.RecordReportAsync(report, stop.Token));
        Assert.IsType<StoreAnswer<PlayerStanding>.Unavailable>(await world.Store.ReadStandingAsync(ann.Id, stop.Token));
        Assert.IsType<StoreAnswer<int>.Unavailable>(await world.Store.MarkNoticesShownAsync([1], stop.Token));
        Assert.Equal(2L, await world.CountAsync("game.card_report"));
    }

    /// <summary>
    /// The row may or may not exist: the INSERT was sent and its answer never came (the session died while the statement
    /// waited). That is "unknown" — never "nothing was written" — and a database that cannot be reached at all is
    /// "unavailable": nothing was sent.
    /// </summary>
    [Fact]
    public async Task A_seat_whose_statement_was_sent_and_never_answered_is_unknown_and_one_that_was_never_sent_is_unavailable()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var ann = await world.PlayerAsync();
        var table = await world.TableAsync();
        var otherTable = await world.TableAsync();
        await using var tagged = RuntimeLedger.CreateDataSource(db, builder => builder.ApplicationName = "the-seat-under-test");
        var store = world.AnotherStore(tagged, TestDatabase.LedgerOver(tagged));
        await EnsureStackAsync(world, ann);

        // Somebody else is seating the same player and has not committed: the store's INSERT waits for it.
        await using var owner = await db.Admin.OpenConnectionAsync(Ct);
        await using var uncommitted = await owner.BeginTransactionAsync(Ct);
        await using (var insert = new NpgsqlCommand($"INSERT INTO game.card_seat (table_id, seat, player_id) VALUES ({otherTable}, 1, {ann.Id})", owner, uncommitted))
        {
            await insert.ExecuteNonQueryAsync(Ct);
        }

        var seating = store.SeatAsync(world.Host, new SeatKey(table, 0, ann.Id), Ct);
        var waiting = await WaitingBackendAsync(db, "the-seat-under-test");
        Assert.True(await Backends.TerminateAsync(db.Admin, waiting, Ct));
        var sent = await seating;
        await uncommitted.RollbackAsync(Ct);

        await using var nowhere = NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(db.AppConnectionString) { Port = 1, Timeout = 1 }.ConnectionString);
        var unreachable = world.AnotherStore(nowhere, TestDatabase.LedgerOver(nowhere));
        var neverSent = await unreachable.SeatAsync(world.Host, new SeatKey(table, 0, ann.Id), Ct);
        var tableNeverSent = await unreachable.OpenTableAsync(world.Host, CardTableWorld.Game, CardTableWorld.Stake, 2, Ct);
        var standing = await unreachable.ReadStandingAsync(ann.Id, Ct);
        var end = await unreachable.EndSeatAsync(1, Ct);
        var ids = await unreachable.DrawRoundIdsAsync(64, Ct);

        Assert.IsType<Seating.Unknown>(sent);
        Assert.IsType<Seating.Unavailable>(neverSent);
        Assert.IsType<TableOpening.Unavailable>(tableNeverSent);
        Assert.IsType<StoreAnswer<PlayerStanding>.Unavailable>(standing);
        Assert.IsType<StoreAnswer<bool>.Unavailable>(end);
        Assert.IsType<StoreAnswer<RoundIdBlock>.Unavailable>(ids);
        Assert.Equal(0L, await world.CountAsync("game.card_seat"));
    }

    [Fact]
    public async Task Closing_a_table_and_recording_a_report_and_reading_the_pools_say_what_the_rows_say()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var players = new List<TestPlayer>();
        for (var i = 0; i < 5; i++)
        {
            players.Add(await world.PlayerAsync());
        }

        var two = await world.TableAsync(seats: 2);
        var four = await world.TableAsync(seats: 4);
        var fourAgain = await world.TableAsync(seats: 4);
        var dear = await world.TableAsync(seats: 4, stake: 5_000);
        var closed = await world.TableAsync(seats: 2);

        // Another game hosted by its tables, as the migration that brings it would declare it: a switch, and its row.
        await world.AsOwnerAsync(
            "INSERT INTO game.game_switch (game_id, open, changed_at, changed_by) VALUES (3, false, now(), 'the test'); INSERT INTO game.card_game (game_id) VALUES (3)");
        var otherGame = await world.TableAsync(seats: 2, game: 3);
        await world.SitAsync(two, 0, players[0]);
        await world.SitAsync(four, 0, players[1]);
        await world.SitAsync(fourAgain, 3, players[2]);
        await world.SitAsync(closed, 0, players[3]);
        await world.SitAsync(otherGame, 0, players[4]);

        var first = await world.Store.CloseTableAsync(closed, Ct);
        var again = await world.Store.CloseTableAsync(closed, Ct);
        var pools = Assert.IsType<StoreAnswer<ImmutableArray<PoolCount>>.Done>(await world.Store.ReadPoolsAsync(CardTableWorld.Game, Ct)).Value;
        var report = Assert.IsType<StoreAnswer<long>.Done>(await world.Store.RecordReportAsync(
            new TableReport(four, RoundId: 65, players[1].Id, [new SeatKey(four, 0, players[1].Id), new SeatKey(four, 1, players[0].Id)]), Ct)).Value;
        var serving = Assert.IsType<StoreAnswer<TableServing>.Done>(await world.Store.ReadServingAsync(Ct)).Value;

        Assert.True(Assert.IsType<StoreAnswer<bool>.Done>(first).Value);
        Assert.False(Assert.IsType<StoreAnswer<bool>.Done>(again).Value);

        // A pool is every open table of one stake and one size; `dear` has nobody seated, and is not a row.
        Assert.Equal([new PoolCount(CardTableWorld.Stake, 2, 1), new PoolCount(CardTableWorld.Stake, 4, 2)], pools);
        Assert.Equal(
            $"{four}:65:{players[1].Id}:[{{\"seat\": 0, \"player\": {players[1].Id}}}, {{\"seat\": 1, \"player\": {players[0].Id}}}]",
            await db.ScalarAsync<string>($"SELECT concat_ws(':', table_id, round_id, reporter_id, seated::text) FROM game.card_report WHERE id = {report}"));

        // Closing a table touches neither its seats nor anybody's money.
        Assert.Equal(1L, await world.CountAsync($"game.card_seat WHERE table_id = {closed} AND left_at IS NULL"));
        Assert.Equal(
            [(1, SlotState.Stopped, world.Host.Epoch, true, false, 5), (2, SlotState.Stopped, 0L, false, false, 0)],
            serving.Slots.Select(slot => ((int)slot.Slot, slot.State, slot.Epoch, slot.Held, slot.Swept, slot.OpenTables)));
        Assert.Equal(TimeSpan.MaxValue, serving.Slots[1].HeartbeatAge);
        Assert.InRange(serving.Slots[0].HeartbeatAge, TimeSpan.Zero, TimeSpan.FromMinutes(1));
        // Every switch as its row says, whatever games the migrations bring (each brings its own row): the serving read says
        // what the rows say — and among them, the two this test set up.
        Assert.Equal(await SwitchRowsAsync(db), serving.Games);
        Assert.Contains(new GameSwitch(CardTableWorld.Game, true), serving.Games);
        Assert.Contains(new GameSwitch(3, false), serving.Games);
        Assert.NotEqual(0, dear);
    }

    /// <summary>Where a player stands, in one read: its balances, its table stack, its open seat — and the words it has not read yet, oldest first.</summary>
    [Fact]
    public async Task A_players_standing_carries_its_balances_its_held_stack_and_its_unread_notices_oldest_first_until_they_are_marked_shown()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(700_000), await world.PlayerAsync());
        var (_, first) = await world.HeldAsync(ann, bob);
        Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Applied>(await world.Store.VoidAsync(first, VoidReason.NotDealt, "first words", Ct));
        var table = await world.TableOfAsync();
        Assert.True(Assert.IsType<StoreAnswer<bool>.Done>(await world.Store.EndSeatAsync(await db.ScalarAsync<long>($"SELECT id FROM game.card_seat WHERE player_id = {ann.Id} AND left_at IS NULL"), Ct)).Value);
        Assert.True(Assert.IsType<StoreAnswer<bool>.Done>(await world.Store.EndSeatAsync(await db.ScalarAsync<long>($"SELECT id FROM game.card_seat WHERE player_id = {bob.Id} AND left_at IS NULL"), Ct)).Value);
        await world.SitAsync(table, 0, ann);
        await world.SitAsync(table, 1, bob);
        var second = await world.RoundIdAsync();
        Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Store.HoldAsync(world.HoldOf(second, table, ann, bob), Ct));
        await world.AsOwnerAsync($"INSERT INTO game.player_notice (player_id, body) SELECT {ann.Id}, 'filler ' || g FROM generate_series(1, {CardTableStore.MostNoticesARead + 3}) AS g");

        var standing = Assert.IsType<StoreAnswer<PlayerStanding>.Done>(await world.Store.ReadStandingAsync(ann.Id, Ct)).Value;
        var shown = await world.Store.MarkNoticesShownAsync([.. standing.Notices.Select(notice => notice.Id)], Ct);
        var again = await world.Store.MarkNoticesShownAsync([.. standing.Notices.Select(notice => notice.Id)], Ct);
        var next = Assert.IsType<StoreAnswer<PlayerStanding>.Done>(await world.Store.ReadStandingAsync(ann.Id, Ct)).Value;
        var none = await world.Store.MarkNoticesShownAsync([], Ct);

        // 700,000 with 100,000 of it held: the main balance is what is left to spend, the stack what a round holds.
        Assert.Equal((600_000, 100_000), (standing.Balances.Gold, standing.TableStack));

        // Its place in the account's history: the funding, the first hold, its void, this hold.
        Assert.Equal(4, standing.Balances.GoldSeq);
        Assert.Equal(CardTableStore.MostNoticesARead, standing.Notices.Length);
        Assert.Equal("first words", standing.Notices[0].Body);
        Assert.Equal(standing.Notices.OrderBy(notice => notice.Id), standing.Notices);
        Assert.Equal(CardTableStore.MostNoticesARead, Assert.IsType<StoreAnswer<int>.Done>(shown).Value);
        Assert.Equal(0, Assert.IsType<StoreAnswer<int>.Done>(again).Value);
        Assert.Equal(["filler 32", "filler 33", "filler 34", "filler 35"], next.Notices.Select(notice => notice.Body));
        Assert.Equal(0, Assert.IsType<StoreAnswer<int>.Done>(none).Value);

        // A player the ledger does not know is a broken invariant, not "no balance".
        await Assert.ThrowsAsync<LedgerInvariantViolationException>(() => world.Store.ReadStandingAsync(987_654_321, Ct));
    }

    /// <summary>
    /// V6: a round id is never given twice, whoever draws and however often a host restarts — blocks drawn at the same
    /// moment by several hosts never overlap — and the runtime role cannot set the sequence back.
    /// </summary>
    [Fact]
    public async Task Round_ids_are_drawn_in_blocks_that_never_overlap_and_the_sequence_cannot_be_set_back()
    {
        const int Hosts = 8;
        const int DrawsAHost = 25;
        await using var db = await fixture.CreateDatabaseAsync();
        await using var pool = RuntimeRolePool.Create(db, RuntimeRolePool.SizeFor(Hosts));
        var world = await CardTableWorld.CreateAsync(db);

        var blocks = (await Task.WhenAll(Enumerable.Range(0, Hosts).Select(host => Task.Run(
            async () =>
            {
                // Each "host" is a store of its own, as after a restart: nothing of an id lives in a process.
                var store = world.AnotherStore(pool, TestDatabase.LedgerOver(pool));
                var drawn = new List<RoundIdBlock>();
                for (var i = 0; i < DrawsAHost; i++)
                {
                    drawn.Add(Assert.IsType<StoreAnswer<RoundIdBlock>.Done>(await store.DrawRoundIdsAsync(host % 2 == 0 ? CardTableStore.MostRoundIdsAtOnce : 7, Ct)).Value);
                }

                return drawn;
            },
            Ct)))).SelectMany(drawn => drawn).ToList();
        var setBack = await Record.ExceptionAsync(async () =>
        {
            await using var command = db.App.CreateCommand("SELECT setval('game.card_round_id', 1)");
            await command.ExecuteScalarAsync(Ct);
        });

        var ids = blocks.SelectMany(block => Enumerable.Range(0, block.Count).Select(offset => block.First + offset)).ToList();
        Assert.Equal(Hosts * DrawsAHost, blocks.Count);
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.All(ids, id => Assert.True(id > 0));
        Assert.Equal(CardTableStore.MostRoundIdsAtOnce, await db.ScalarAsync<long>("SELECT seqincrement FROM pg_sequence WHERE seqrelid = 'game.card_round_id'::regclass"));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, Assert.IsType<PostgresException>(setBack).SqlState);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => world.Store.DrawRoundIdsAsync(0, Ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => world.Store.DrawRoundIdsAsync(CardTableStore.MostRoundIdsAtOnce + 1, Ct));
    }

    private static async Task EnsureStackAsync(CardTableWorld world, TestPlayer player) =>
        await world.Db.Ledger.EnsureAccountAsync(AccountKind.PlayerTableStack, player.Id, Ct);

    /// <summary>Every row of game.game_switch, by game: what a serving read must say of the games.</summary>
    private static async Task<List<GameSwitch>> SwitchRowsAsync(TestDatabase db)
    {
        var rows = new List<GameSwitch>();
        await using var command = db.Admin.CreateCommand("SELECT game_id, open FROM game.game_switch ORDER BY game_id");
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            rows.Add(new GameSwitch(reader.GetInt16(0), reader.GetBoolean(1)));
        }

        return rows;
    }

    /// <summary>The backend of the session named <paramref name="applicationName"/> once it WAITS for a lock: a statement that is sent and not answered.</summary>
    private static async Task<int> WaitingBackendAsync(TestDatabase db, string applicationName)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            await using var command = db.Admin.CreateCommand(
                "SELECT pid FROM pg_stat_activity WHERE application_name = $1 AND wait_event_type = 'Lock' AND datname = current_database()");
            command.Parameters.Add(new NpgsqlParameter { Value = applicationName });
            if (await command.ExecuteScalarAsync(Ct) is int pid)
            {
                return pid;
            }

            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(4), "The statement under test never waited for a lock.");
            await Task.Delay(TimeSpan.FromMilliseconds(10), Ct);
        }
    }
}
