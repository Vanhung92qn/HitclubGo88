using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Games.LoDe;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.LoDe;
using Platform.Infrastructure.Games.LoDe.Md5;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.LoDe;

/// <summary>
/// Lô Đề Siêu Tốc MD5 (2303; docs/cong/go88/HOP-DONG-LO-DE.md §7-§8) on real PostgreSQL, as the runtime role: a ticket bought ahead
/// makes its draw SCHEDULED and waits in its escrow; the opening draws the sheet and its commitment in one transaction, the md5 held to
/// the string by the database; a scheduled draw nobody opened is voided at its close and refunds its tickets; the stream's set result
/// is laid at the next opening. The md5 is computed here from the contract's string, never by the code under test.
/// </summary>
public sealed class LoDeMd5StoreTests(PostgresFixture fixture)
{
    private const short Game = 2303;
    private const short Lo2 = 1;
    private const short DeDacBiet = 9;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_ticket_bought_ahead_schedules_its_draw_and_the_opening_draws_the_sheet_with_the_md5_of_its_string()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Md5World.CreateAsync(db);
        var lease = await world.LeaseAsync();
        var buyer = await world.Family.Players.PlayerAsync(100_000, Ct);
        var plan = Md5World.Plan(800, opensIn: TimeSpan.FromMinutes(1));

        var scheduled = await world.Md5.ScheduleAsync(Game, plan, Ct);
        Assert.NotNull(scheduled);
        Assert.Equal((LoDeDrawStatus.Scheduled, (PrizeSheet?)null), (scheduled.Status, scheduled.Sheet));
        // A second sale ahead finds the same row.
        Assert.Equal(scheduled.Id, (await world.Md5.ScheduleAsync(Game, plan, Ct))?.Id);

        var sale = await world.Family.Store.SellAsync(Md5World.Order(buyer, scheduled.Id, Lo2, 1_000, 27_000, "75"), Ct);
        Assert.True(sale.IsSold, sale.Refusal?.ToString());
        Assert.Equal(73_000, await world.Family.BalanceAsync(buyer.Main, Ct));
        Assert.Equal(27_000, await world.Family.EscrowAsync(scheduled.Id, Ct));
        await world.AssertCleanAsync();

        // Not before its time: the sheet of a draw is drawn at its opening, never earlier.
        Assert.Null(await world.Md5.OpenAsync(lease, plan, new CryptoRandomSource(), leversOn: false, Ct));
        Assert.Equal(LoDeDrawStatus.Scheduled, (await world.Family.Store.ReadDrawAsync(scheduled.Id, Ct))!.Status);

        await world.MoveAsync(scheduled.Id, opensAgo: TimeSpan.FromSeconds(1), closesIn: TimeSpan.FromMinutes(1));
        plan = await world.PlanOfAsync(scheduled.Id);
        var opened = await world.Md5.OpenAsync(lease, plan, new CryptoRandomSource(), leversOn: false, Ct);

        Assert.NotNull(opened);
        Assert.Equal((scheduled.Id, LoDeDrawStatus.Open, LoDeSheetSource.Drawn), (opened.Draw.Id, opened.Draw.Status, opened.Draw.SheetFrom));
        var sheet = opened.Draw.Sheet!;
        Assert.Equal(27, sheet.Numbers.Count);
        Assert.Matches("^[0-9A-Za-z]{32}$", opened.CommitKey);
        var origin = $"#{plan.DrawKey}{{{string.Join('-', sheet.Numbers)}}}{opened.CommitKey}";
        Assert.Equal(origin, opened.Origin);
        Assert.Equal(Md5Hex(origin), opened.Md5);
        Assert.Equal(Md5Hex(origin), await db.ScalarAsync<string>($"SELECT md5 FROM game.lode_draw WHERE id = {scheduled.Id}"));
        // The ticket bought ahead is the open draw's, its money still in the escrow.
        Assert.Single(await world.Family.Store.ReadTicketsAsync(scheduled.Id, Ct));
        Assert.Equal(27_000, await world.Family.EscrowAsync(scheduled.Id, Ct));
        await world.AssertCleanAsync();

        // Once: the row is no longer scheduled, and the stream has its open draw.
        Assert.Null(await world.Md5.OpenAsync(lease, plan, new CryptoRandomSource(), leversOn: false, Ct));
    }

    [Fact]
    public async Task A_draw_nobody_bought_ahead_is_inserted_open_with_its_commitment_and_one_stream_has_one_open_draw()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Md5World.CreateAsync(db);
        var lease = await world.LeaseAsync();

        var opened = await world.Md5.OpenAsync(lease, Md5World.Plan(801), new CryptoRandomSource(), leversOn: false, Ct);

        Assert.NotNull(opened);
        Assert.Equal(LoDeDrawStatus.Open, opened.Draw.Status);
        Assert.Equal(Md5Hex(opened.Origin!), opened.Md5);
        Assert.Null(await world.Md5.OpenAsync(lease, Md5World.Plan(802), new CryptoRandomSource(), leversOn: false, Ct));
        Assert.NotNull(await world.Md5.OpenAsync(lease, Md5World.Plan(802, stream: "3"), new CryptoRandomSource(), leversOn: false, Ct));
        // Without the lease, nothing opens.
        Assert.Null(await world.Md5.OpenAsync(lease with { HolderId = Guid.NewGuid() }, Md5World.Plan(803, stream: "5"), new CryptoRandomSource(), false, Ct));
    }

    /// <summary>
    /// The database holds the commitment to its string (ck_lode_draw_commitment): a row whose md5 is not the md5 of its draw key, sheet
    /// and key is refused even from the runtime role, whatever the code would write. Mutation: drop the constraint ⇒ red. And it holds
    /// one open draw per stream (uq_lode_draw_open_stream_md5), whatever the store checks before it inserts — the guard when two drivers
    /// race. Mutation: make the index not unique ⇒ red.
    /// </summary>
    [Fact]
    public async Task The_database_refuses_an_md5_that_is_not_its_strings_a_scheduled_draw_of_another_game_and_a_second_open_draw_of_a_stream()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await Md5World.CreateAsync(db);
        var numbers = string.Join(",", LoDeWorld.North28Oct2026.Numbers.Select(n => $"'{n}'"));
        const string Key = "0123456789ABCDEFGHIJKLMNOPQRSTUV";
        const string NextKey = "20261216-0901";
        static string OriginOf(string drawKey) => $"#{drawKey}{{{string.Join('-', LoDeWorld.North28Oct2026.Numbers)}}}{Key}";
        var origin = OriginOf("20261216-0900");
        string Insert(short game, short status, string md5, string drawKey = "20261216-0900", string stream = "1") =>
            $"""
             INSERT INTO game.lode_draw (game_id, stream, draw_key, business_day, region, opens_at, closes_at, settles_at, status,
                                         sheet, sheet_from, drawn_at, commit_key, md5)
             VALUES ({game}, '{stream}', '{drawKey}', '2026-12-16', 1, now() - interval '1 second', now() + interval '1 minute',
                     now() + interval '1 minute', {status}, ARRAY[{numbers}], 1, now(), '{Key}', '{md5}')
             """;

        var wrong = await Assert.ThrowsAsync<PostgresException>(() => AppAsync(db, Insert(Game, 1, Md5Hex(origin + "x"))));
        Assert.Equal(("23514", "ck_lode_draw_commitment"), (wrong.SqlState, wrong.ConstraintName));
        var otherGame = await Assert.ThrowsAsync<PostgresException>(() => AppAsync(db, Insert(LoDeWorld.Classic, 1, Md5Hex(origin))));
        Assert.Equal("23514", otherGame.SqlState);
        // Lô Đề's draw of its station and day, with the state's sheet, so that the status alone is what is refused.
        var scheduledElsewhere = await Assert.ThrowsAsync<PostgresException>(() => AppAsync(db,
            $"""
             INSERT INTO game.lode_draw (game_id, stream, draw_key, business_day, region, opens_at, closes_at, settles_at, status, sheet, sheet_from, drawn_at)
             VALUES ({LoDeWorld.Classic}, '{LoDeWorld.North}', '20261216', '2026-12-16', 1, now(), now() + interval '1 minute', now() + interval '1 minute', 0, ARRAY[{numbers}], 4, now())
             """));
        Assert.Equal(("23514", "ck_lode_draw_status"), (scheduledElsewhere.SqlState, scheduledElsewhere.ConstraintName));

        // The right md5 goes in: the refusal above was the md5's.
        await AppAsync(db, Insert(Game, 1, Md5Hex(origin)));
        Assert.Equal(Md5Hex(origin), await db.ScalarAsync<string>("SELECT md5 FROM game.lode_draw WHERE game_id = 2303"));
        // And it never changes, with its sheet: not alone (no such transition), nor with one (the close).
        var alone = await Assert.ThrowsAsync<PostgresException>(() => AppAsync(db, $"UPDATE game.lode_draw SET md5 = '{Md5Hex(origin + "x")}' WHERE game_id = 2303"));
        Assert.Equal("GAM01", alone.SqlState);
        var closing = await Assert.ThrowsAsync<PostgresException>(() => AppAsync(db,
            $"UPDATE game.lode_draw SET status = 2, closed_at = clock_timestamp(), md5 = '{Md5Hex(origin + "x")}' WHERE game_id = 2303"));
        Assert.Equal("GAM02", closing.SqlState);

        // A second open draw of the stream is refused by the database; on another stream it goes in, so the refusal was the index's.
        var second = await Assert.ThrowsAsync<PostgresException>(() => AppAsync(db, Insert(Game, 1, Md5Hex(OriginOf(NextKey)), NextKey)));
        Assert.Equal(("23505", "uq_lode_draw_open_stream_md5"), (second.SqlState, second.ConstraintName));
        await AppAsync(db, Insert(Game, 1, Md5Hex(OriginOf(NextKey)), NextKey, stream: "3"));
        Assert.Equal(2L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lode_draw WHERE game_id = 2303 AND status = 1"));
    }

    /// <summary>
    /// A host that died before a draw's opening — or a game paused by its switch — leaves a scheduled draw with tickets: at its close
    /// the next driver voids it, every buyer refunded in the void's one transaction (the escrow emptied, the house untouched). Not
    /// before its opening time: a void writes closed_at, which is never before the draw's opening. Mutation: take the scheduled status
    /// out of the void's transition ⇒ the void is refused, red.
    /// </summary>
    [Fact]
    public async Task A_scheduled_draw_never_opened_is_voided_after_its_opening_time_and_refunds_every_ticket()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Md5World.CreateAsync(db);
        var lease = await world.LeaseAsync();
        var first = await world.Family.Players.PlayerAsync(100_000, Ct);
        var second = await world.Family.Players.PlayerAsync(50_000, Ct);
        var plan = Md5World.Plan(810, opensIn: TimeSpan.FromMinutes(1));
        var draw = (await world.Md5.ScheduleAsync(Game, plan, Ct))!;
        Assert.True((await world.Family.Store.SellAsync(Md5World.Order(first, draw.Id, Lo2, 1_000, 54_000, "75", "41"), Ct)).IsSold);
        Assert.True((await world.Family.Store.SellAsync(Md5World.Order(second, draw.Id, DeDacBiet, 5_000, 5_000, "75"), Ct)).IsSold);
        var house = await world.Family.HouseCapitalAsync();

        Assert.False(await world.Family.Store.VoidScheduledAsync(lease, draw.Id, Ct));
        Assert.Equal(59_000, await world.Family.EscrowAsync(draw.Id, Ct));

        await world.MoveAsync(draw.Id, opensAgo: TimeSpan.FromMinutes(1), closesIn: TimeSpan.FromSeconds(-1));
        Assert.True(await world.Family.Store.VoidScheduledAsync(lease, draw.Id, Ct));

        var voided = (await world.Family.Store.ReadDrawAsync(draw.Id, Ct))!;
        Assert.Equal((LoDeDrawStatus.Voided, (PrizeSheet?)null), (voided.Status, voided.Sheet));
        Assert.True(voided.ClosedAt >= voided.OpensAt);
        Assert.Equal(100_000, await world.Family.BalanceAsync(first.Main, Ct));
        Assert.Equal(50_000, await world.Family.BalanceAsync(second.Main, Ct));
        Assert.Equal(0, await world.Family.EscrowAsync(draw.Id, Ct));
        Assert.Equal(house, await world.Family.HouseCapitalAsync());
        Assert.Equal("20:2 22:1", await world.Family.TransactionsAsync(draw.Id));
        await world.AssertCleanAsync();
        // Again: the key was applied, nothing moves (the family's void, LoDeDrawStoreTests).
        Assert.True(await world.Family.Store.VoidScheduledAsync(lease, draw.Id, Ct));
        Assert.Equal((100_000L, 50_000L), (await world.Family.BalanceAsync(first.Main, Ct), await world.Family.BalanceAsync(second.Main, Ct)));
        Assert.Equal("20:2 22:1", await world.Family.TransactionsAsync(draw.Id));
    }

    /// <summary>
    /// An opening looks at the lease and the close first, then waits for the draw's row (a sale in flight holds it). What happens during
    /// that wait is the race: the lease taken by another host, or the close passing — after which that other host voids the draw as one
    /// never opened. The statement that opens asks both again, so nothing opens; the database refuses an opening past the close too
    /// (V680's trigger), and the draw is the scheduled one the driver voids. Mutations: take the lease, or the close, out of the opening
    /// statement; take the close out of the trigger ⇒ red.
    /// </summary>
    [Fact]
    public async Task An_opening_that_waited_for_its_draws_row_opens_nothing_once_its_lease_was_taken_or_its_close_passed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Md5World.CreateAsync(db);
        var lost = await world.LeaseAsync();
        var buyer = await world.Family.Players.PlayerAsync(100_000, Ct);
        var draw = (await world.Md5.ScheduleAsync(Game, Md5World.Plan(820, opensIn: TimeSpan.FromMinutes(1)), Ct))!;
        Assert.True((await world.Family.Store.SellAsync(Md5World.Order(buyer, draw.Id, Lo2, 1_000, 27_000, "75"), Ct)).IsSold);
        await world.MoveAsync(draw.Id, opensAgo: TimeSpan.FromSeconds(1), closesIn: TimeSpan.FromMinutes(1));
        var plan = await world.PlanOfAsync(draw.Id);

        // The lease is taken while the opening waits.
        LoDeLease taken;
        await using (var hold = await world.HoldAsync($"UPDATE game.lode_draw SET opens_at = opens_at WHERE id = {draw.Id}", triggersOff: true))
        {
            var opening = world.Md5.OpenAsync(lost, plan, new CryptoRandomSource(), leversOn: false, Ct);
            await LockWaits.UntilOneAsync(db, Ct);
            await world.CorruptAsync($"UPDATE game.lease SET expires_at = now() - interval '1 second' WHERE game_id = {Game}");
            taken = await world.Family.LeaseAsync(Game, "host-b", Ct);
            await hold.ReleaseAsync();
            Assert.Null(await opening);
        }

        Assert.Equal((LoDeDrawStatus.Scheduled, (PrizeSheet?)null), await world.StatusAndSheetAsync(draw.Id));

        // The close passes while the opening waits — the plan it holds still says a minute.
        await using (var hold = await world.HoldAsync(
            $"""
             UPDATE game.lode_draw
                SET opens_at = now() - interval '1 minute', closes_at = now() - interval '1 second', settles_at = now() - interval '1 second'
              WHERE id = {draw.Id}
             """,
            triggersOff: true))
        {
            var opening = world.Md5.OpenAsync(taken, plan, new CryptoRandomSource(), leversOn: false, Ct);
            await LockWaits.UntilOneAsync(db, Ct);
            await hold.ReleaseAsync();
            Assert.Null(await opening);
        }

        Assert.Equal((LoDeDrawStatus.Scheduled, (PrizeSheet?)null), await world.StatusAndSheetAsync(draw.Id));
        var refused = await Assert.ThrowsAsync<PostgresException>(() => AppAsync(db, Md5World.OpenedSql(draw.Id)));
        Assert.Equal("GAM05", refused.SqlState);
        Assert.Contains("past its close", refused.MessageText, StringComparison.Ordinal);

        Assert.True(await world.Family.Store.VoidScheduledAsync(taken, draw.Id, Ct));
        Assert.Equal(100_000, await world.Family.BalanceAsync(buyer.Main, Ct));
        await world.AssertCleanAsync();
    }

    /// <summary>
    /// The other side of the race: a host voids a scheduled draw while another host's opening of it is in flight — the void waits for
    /// the draw's row, and finds it OPEN when it gets it. A scheduled draw's void takes a scheduled draw only, so it refuses: the
    /// opened draw keeps its sheet and its tickets, and its winner is paid at the settlement — never refunded. Mutation: let the
    /// scheduled void take an open draw too (as the family's void does) ⇒ the opened draw is refunded, red.
    /// </summary>
    [Fact]
    public async Task A_void_that_waited_for_a_scheduled_draws_row_refuses_the_draw_opened_meanwhile_and_its_winner_is_paid()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Md5World.CreateAsync(db);
        var lease = await world.LeaseAsync();
        var buyer = await world.Family.Players.PlayerAsync(100_000, Ct);
        var draw = (await world.Md5.ScheduleAsync(Game, Md5World.Plan(830, opensIn: TimeSpan.FromMinutes(1)), Ct))!;
        // The special's last two digits: a lô on them wins whatever the rest of the sheet is.
        var winning = LoDeWorld.North28Oct2026.Special[^2..];
        Assert.True((await world.Family.Store.SellAsync(Md5World.Order(buyer, draw.Id, Lo2, 1_000, 27_000, winning), Ct)).IsSold);
        await world.MoveAsync(draw.Id, opensAgo: TimeSpan.FromSeconds(1), closesIn: TimeSpan.FromMinutes(1));

        // Another host's opening, in flight: 0 → 1 with its sheet and commitment, the triggers on, not committed yet.
        await using (var hold = await world.HoldAsync(Md5World.OpenedSql(draw.Id), triggersOff: false))
        {
            var voiding = world.Family.Store.VoidScheduledAsync(lease, draw.Id, Ct);
            await LockWaits.UntilOneAsync(db, Ct);
            await hold.ReleaseAsync();
            Assert.False(await voiding);
        }

        Assert.Equal((LoDeDrawStatus.Open, LoDeWorld.North28Oct2026.Numbers.Count), await world.StatusAndCountAsync(draw.Id));
        Assert.Equal(27_000, await world.Family.EscrowAsync(draw.Id, Ct));
        Assert.Equal(73_000, await world.Family.BalanceAsync(buyer.Main, Ct));

        await world.MoveAsync(draw.Id, opensAgo: TimeSpan.FromMinutes(2), closesIn: TimeSpan.FromSeconds(-1));
        Assert.True(await world.Family.Store.CloseAsync(lease, draw.Id, chooser: null, Ct));
        Assert.True(await world.Family.Store.SettleAsync(lease, draw.Id, Ct));
        Assert.True(await world.Family.BalanceAsync(buyer.Main, Ct) > 73_000);
        Assert.Equal("20:1 21:1", await world.Family.TransactionsAsync(draw.Id));
        await world.AssertCleanAsync();
    }

    /// <summary>
    /// The reconciler counts a scheduled draw as live: its escrow must hold its tickets' cost, it has paid nobody, and it is ended by its
    /// close. Mutation: drop the scheduled status from LoDeLiveDrawEscrowSql ⇒ the moved escrow goes unseen, red.
    /// </summary>
    [Fact]
    public async Task The_reconciler_holds_a_scheduled_draws_escrow_to_its_tickets_and_its_end_to_its_close()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Md5World.CreateAsync(db);
        var buyer = await world.Family.Players.PlayerAsync(100_000, Ct);
        var draw = (await world.Md5.ScheduleAsync(Game, Md5World.Plan(820, opensIn: TimeSpan.FromMinutes(1)), Ct))!;
        Assert.True((await world.Family.Store.SellAsync(Md5World.Order(buyer, draw.Id, Lo2, 1_000, 27_000, "75"), Ct)).IsSold);
        await world.AssertCleanAsync();

        await world.CorruptAsync($"UPDATE ledger.account SET balance = balance - 1 WHERE kind = {(short)AccountKind.LoDeDrawEscrow} AND owner_id = {draw.Id}");
        Assert.Contains(
            (ReconciliationCheck.LoDeLiveDrawEscrowHoldsItsTickets, (long?)draw.Id),
            (await world.ReconcileAsync()).Violations.Select(v => (v.Check, v.Subject)));
        await world.CorruptAsync($"UPDATE ledger.account SET balance = balance + 1 WHERE kind = {(short)AccountKind.LoDeDrawEscrow} AND owner_id = {draw.Id}");

        // Forgotten past its close (and the grace): its tickets' money sits in its escrow.
        await world.MoveAsync(draw.Id, opensAgo: TimeSpan.FromHours(2), closesIn: -TimeSpan.FromHours(1));
        Assert.Contains(
            (ReconciliationCheck.LoDeGameKeepsItsSchedule, (long?)draw.Id),
            (await world.ReconcileAsync()).Violations.Select(v => (v.Check, v.Subject)));
    }

    [Fact]
    public async Task The_streams_set_result_is_laid_at_its_next_opening_and_marked_applied_with_the_draw_only_while_the_levers_are_on()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Md5World.CreateAsync(db);
        var lease = await world.LeaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));

        Assert.Equal("stream", (await SetAsync(backoffice, "1 phút", "12345", null)).GetProperty("refused").GetString());
        Assert.Equal("special", (await SetAsync(backoffice, "1", "1234", null)).GetProperty("refused").GetString());
        Assert.Equal("numbers", (await SetAsync(backoffice, "1", "12345", ["12345"])).GetProperty("refused").GetString());
        var replaced = (await SetAsync(backoffice, "1", "11111", null)).GetProperty("id").GetInt64();
        var set = (await SetAsync(backoffice, "1", "12345", null)).GetProperty("id").GetInt64();
        Assert.Equal("3 Thay bằng lệnh mới.", await db.ScalarAsync<string>($"SELECT status || ' ' || reason FROM game.lode_md5_result_set WHERE id = {replaced}"));
        // The runtime role may not write a set.
        var denied = await Assert.ThrowsAsync<PostgresException>(() => AppAsync(db, "SELECT game.admin_set_lode_md5_result('1', '22222', NULL, 'admin:tester', NULL)"));
        Assert.Equal("42501", denied.SqlState);

        // Levers off (sign-up open): drawn, the set still pending.
        var drawn = (await world.Md5.OpenAsync(lease, Md5World.Plan(830), new CryptoRandomSource(), leversOn: false, Ct))!;
        Assert.Equal(LoDeSheetSource.Drawn, drawn.Draw.SheetFrom);
        Assert.Equal("1", await db.ScalarAsync<string>($"SELECT status::text FROM game.lode_md5_result_set WHERE id = {set}"));

        // Another stream's opening leaves it.
        var other = (await world.Md5.OpenAsync(lease, Md5World.Plan(830, stream: "3"), new CryptoRandomSource(), leversOn: true, Ct))!;
        Assert.Equal(LoDeSheetSource.Drawn, other.Draw.SheetFrom);

        await world.Family.MakeDueAsync(drawn.Draw.Id, cancellationToken: Ct);
        Assert.True(await world.Family.Store.CloseAsync(lease, drawn.Draw.Id, chooser: null, Ct));
        var laid = (await world.Md5.OpenAsync(lease, Md5World.Plan(831), new CryptoRandomSource(), leversOn: true, Ct))!;

        Assert.Equal((LoDeSheetSource.Set, "12345"), (laid.Draw.SheetFrom, laid.Draw.Sheet!.Numbers[0]));
        Assert.Equal(Md5Hex(laid.Origin!), laid.Md5);
        Assert.Equal($"2 {laid.Draw.DrawKey}", await db.ScalarAsync<string>($"SELECT status || ' ' || draw_key FROM game.lode_md5_result_set WHERE id = {set}"));
    }

#pragma warning disable CA5351 // The contract's commitment is an md5 (HOP-DONG-LO-DE.md §7): computed here to check it, not to protect anything.
    private static string Md5Hex(string text) => Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(text)));
#pragma warning restore CA5351

    private static async Task AppAsync(TestDatabase db, string sql)
    {
        await using var command = db.App.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<JsonElement> SetAsync(NpgsqlDataSource backoffice, string stream, string special, IReadOnlyList<string>? numbers)
    {
        await using var command = backoffice.CreateCommand("SELECT game.admin_set_lode_md5_result($1, $2, $3, 'admin:tester', NULL)::text");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = stream });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = special });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text, Value = numbers is null ? DBNull.Value : numbers.ToArray() });
        using var answer = JsonDocument.Parse((string)(await command.ExecuteScalarAsync(Ct))!);
        return answer.RootElement.Clone();
    }

    /// <summary>A transaction of the owner holding a row: released by its commit, or rolled back when disposed first.</summary>
    private sealed class RowHold(NpgsqlConnection connection, NpgsqlTransaction transaction) : IAsyncDisposable
    {
        private bool _released;

        public async Task ReleaseAsync()
        {
            await transaction.CommitAsync(Ct);
            _released = true;
        }

        public async ValueTask DisposeAsync()
        {
            if (!_released)
            {
                await transaction.RollbackAsync(CancellationToken.None);
            }

            await transaction.DisposeAsync();
            await connection.DisposeAsync();
        }
    }

    /// <summary>Lô Đề's world (<see cref="LoDeWorld"/>) with 2303's switch opened and its store.</summary>
    private sealed class Md5World
    {
        private Md5World(LoDeWorld family)
        {
            Family = family;
            Md5 = new LoDeMd5Store(family.Db.App);
        }

        public LoDeWorld Family { get; }

        public LoDeMd5Store Md5 { get; }

        public static async Task<Md5World> CreateAsync(TestDatabase db)
        {
            var family = await LoDeWorld.CreateAsync(db, Ct);
            Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(Game, open: true, "the tests", "open for the tests", Ct));
            return new Md5World(family);
        }

        public Task<LoDeLease> LeaseAsync() => Family.LeaseAsync(Game, cancellationToken: Ct);

        /// <summary>A draw of the stream (1, 3 or 5 minutes) of 16 December 2026, opening <paramref name="opensIn"/> from now (a second ago).</summary>
        public static LoDeDrawPlan Plan(int sequence, string stream = "1", TimeSpan? opensIn = null)
        {
            var opens = DateTimeOffset.UtcNow + (opensIn ?? TimeSpan.FromSeconds(-1));
            var closes = opens + TimeSpan.FromMinutes(int.Parse(stream, System.Globalization.CultureInfo.InvariantCulture));
            return new LoDeDrawPlan(stream, DrawStreamSchedule.KeyOf(new DateOnly(2026, 12, 16), sequence), new DateOnly(2026, 12, 16), Region.North, opens, closes, closes);
        }

        public static LoDeTicketOrder Order(TestPlayer player, long drawId, short category, long unit, long total, params string[] numbers) =>
            new(Guid.NewGuid(), Game, drawId, player.Id, player.LoginId, category, numbers, unit, total);

        /// <summary>Moves a draw's times as the owner, its triggers off: open since <paramref name="opensAgo"/>, closing in <paramref name="closesIn"/>.</summary>
        public async Task MoveAsync(long drawId, TimeSpan opensAgo, TimeSpan closesIn) => await CorruptAsync(
            $"""
             UPDATE game.lode_draw
                SET opens_at = now() - {(long)opensAgo.TotalMilliseconds} * interval '1 millisecond',
                    closes_at = now() + {(long)closesIn.TotalMilliseconds} * interval '1 millisecond',
                    settles_at = now() + {(long)closesIn.TotalMilliseconds} * interval '1 millisecond'
              WHERE id = {drawId}
             """);

        /// <summary>The plan of the draw as its row has it now (after a move).</summary>
        public async Task<LoDeDrawPlan> PlanOfAsync(long drawId)
        {
            var row = (await Family.Store.ReadDrawAsync(drawId, Ct))!;
            return new LoDeDrawPlan(row.Stream, row.DrawKey, row.BusinessDay, row.Region, row.OpensAt, row.ClosesAt, row.SettlesAt);
        }

        /// <summary>
        /// The opening of a scheduled draw as a host writes it (0 → 1, the sheet of 28 October 2026, its commitment held to its string),
        /// for a test to run it as another host's opening in flight, or to see it refused.
        /// </summary>
        public static string OpenedSql(long drawId)
        {
            const string Key = "0123456789ABCDEFGHIJKLMNOPQRSTUV";
            var sheet = $"ARRAY[{string.Join(",", LoDeWorld.North28Oct2026.Numbers.Select(n => $"'{n}'"))}]::text[]";
            return $$"""
                UPDATE game.lode_draw
                   SET status = 1, sheet = {{sheet}}, sheet_from = 1, drawn_at = clock_timestamp(), commit_key = '{{Key}}',
                       md5 = md5('#' || draw_key || '{' || array_to_string({{sheet}}, '-') || '}' || '{{Key}}')
                 WHERE id = {{drawId}}
                """;
        }

        /// <summary>
        /// Runs <paramref name="sql"/> — one row changed — as the owner in a transaction left open: the row stays locked, and a statement
        /// that needs it waits, until <see cref="RowHold.ReleaseAsync"/> commits.
        /// </summary>
        public async Task<RowHold> HoldAsync(string sql, bool triggersOff)
        {
            var connection = await Family.Db.Admin.OpenConnectionAsync(Ct);
            var transaction = await connection.BeginTransactionAsync(Ct);
            if (triggersOff)
            {
                await using var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction);
                await replica.ExecuteNonQueryAsync(Ct);
            }

            await using (var change = new NpgsqlCommand(sql, connection, transaction))
            {
                Assert.Equal(1, await change.ExecuteNonQueryAsync(Ct));
            }

            return new RowHold(connection, transaction);
        }

        public async Task<(LoDeDrawStatus, PrizeSheet?)> StatusAndSheetAsync(long drawId)
        {
            var row = (await Family.Store.ReadDrawAsync(drawId, Ct))!;
            return (row.Status, row.Sheet);
        }

        public async Task<(LoDeDrawStatus, int)> StatusAndCountAsync(long drawId)
        {
            var row = (await Family.Store.ReadDrawAsync(drawId, Ct))!;
            return (row.Status, row.Sheet?.Numbers.Count ?? 0);
        }

        /// <summary>A statement as the owner with the triggers off.</summary>
        public async Task CorruptAsync(string sql)
        {
            await using var connection = await Family.Db.Admin.OpenConnectionAsync(Ct);
            await using var transaction = await connection.BeginTransactionAsync(Ct);
            await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
            {
                await replica.ExecuteNonQueryAsync(Ct);
            }

            await using (var change = new NpgsqlCommand(sql, connection, transaction))
            {
                Assert.Equal(1, await change.ExecuteNonQueryAsync(Ct));
            }

            await transaction.CommitAsync(Ct);
        }

        public async Task<ReconciliationReport> ReconcileAsync() =>
            await new LedgerReconciler(
                    Family.Db.App,
                    new OutboxMonitor(Family.Db.App),
                    Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
                    new RecordingLogger<LedgerReconciler>())
                .RunAsync(Ct);

        public async Task AssertCleanAsync()
        {
            var report = await ReconcileAsync();
            Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        }
    }
}
