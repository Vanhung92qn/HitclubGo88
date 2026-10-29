using Games.LoDe;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.LoDe;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.LoDe;

/// <summary>
/// Lô Đề's draws in the database (docs/THIET-KE-LO-DE.md §6–7): a draw opened once per key and stream, tickets sold whole
/// and never twice nor after the close, the sheet drawn at the close with the tickets frozen, a settlement against the
/// house to the coin only once the reveal is over, voids, the escrow brake — on real PostgreSQL, through the runtime role,
/// every money result read back from the ledger. Expected amounts are worked out by hand from the published sheet of
/// 28 October 2026, never by the code under test.
/// </summary>
public sealed class LoDeDrawStoreTests(PostgresFixture fixture)
{
    // Lô Đề Nhanh's catalog (V130): ids as the client sends them back.
    private const short Lo2 = 1;
    private const short Xien2 = 3;
    private const short DeDacBiet = 9;
    private const short Truot4 = 11;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- Opening ----

    [Fact]
    public async Task A_draw_opens_once_and_a_stream_has_one_open_draw()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        var draw = await world.OpenAsync(lease, LoDeWorld.Plan(754), Ct);

        Assert.Equal(LoDeDrawStatus.Open, draw.Status);
        Assert.Equal("20261028-0754", draw.DrawKey);
        Assert.Null(draw.Sheet);
        Assert.Null(await world.Store.OpenAsync(lease, LoDeWorld.Plan(754), Ct));                 // the same draw
        Assert.Null(await world.Store.OpenAsync(lease, LoDeWorld.Plan(755), Ct));                 // the stream has one open
        Assert.NotNull(await world.Store.OpenAsync(lease, LoDeWorld.Plan(755, stream: "180"), Ct)); // another stream may
    }

    [Fact]
    public async Task No_draw_opens_while_the_switch_is_closed_without_the_lease_or_past_its_close()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = new LoDeDrawStore(db.App, db.Ledger, TimeProvider.System);
        var lease = await store.TryAcquireLeaseAsync(LoDeWorld.Nhanh, "host-a", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct);
        Assert.NotNull(lease);

        // V130 brings both games in closed.
        Assert.Null(await store.OpenAsync(lease, LoDeWorld.Plan(), Ct));

        var world = await LoDeWorld.CreateAsync(db, Ct);
        var stranger = lease with { HolderId = Guid.NewGuid() };
        Assert.Null(await world.Store.OpenAsync(stranger, LoDeWorld.Plan(), Ct));
        Assert.Null(await world.Store.OpenAsync(lease, LoDeWorld.Plan(closesIn: TimeSpan.FromSeconds(-1)), Ct));
        // Not before its opening: a draw that is ended later (closed, voided) always ends after it opened.
        Assert.Null(await world.Store.OpenAsync(lease, LoDeWorld.Plan() with { OpensAt = DateTimeOffset.UtcNow + TimeSpan.FromMinutes(1) }, Ct));
        Assert.NotNull(await world.Store.OpenAsync(lease, LoDeWorld.Plan(), Ct));
    }

    // ---- Selling ----

    [Fact]
    public async Task A_sale_moves_the_cost_from_the_buyer_to_the_draws_escrow_with_its_ticket()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var draw = await world.OpenAsync(await world.LeaseAsync(cancellationToken: Ct), cancellationToken: Ct);
        var buyer = await world.Players.PlayerAsync(100_000, Ct);

        // Lô 2 số, three numbers, 1,000 a number: 3 × 27 × 1,000.
        var sale = await world.Store.SellAsync(LoDeWorld.Order(buyer, draw.Id, Lo2, 1_000, 81_000, "75", "41", "12"), Ct);

        Assert.True(sale.IsSold, sale.Refusal?.ToString());
        Assert.Equal(81_000, sale.Cost);
        Assert.Equal(19_000, sale.BalanceAfter);
        Assert.Equal(19_000, await world.BalanceAsync(buyer.Main, Ct));
        Assert.Equal(81_000, await world.EscrowAsync(draw.Id, Ct));
        var ticket = Assert.Single(await world.Store.ReadTicketsAsync(draw.Id, Ct));
        Assert.Equal((BetKind.AnyPrize2, 27, 980_000L, 81_000L), (ticket.Kind, ticket.Price.PayCount, ticket.Price.RateBp, ticket.Cost));
        Assert.Equal(["75", "41", "12"], ticket.Numbers);
        Assert.Null(ticket.Returned);
        Assert.Equal("20:1", await world.TransactionsAsync(draw.Id));
    }

    [Fact]
    public async Task A_refused_sale_writes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var draw = await world.OpenAsync(lease, cancellationToken: Ct);
        var buyer = await world.Players.PlayerAsync(10_000, Ct);
        var revoked = await world.Players.PlayerAsync(100_000, Ct);
        await world.Players.RevokeAsync(revoked.LoginId, Ct);

        var mismatch = await world.Store.SellAsync(LoDeWorld.Order(buyer, draw.Id, Lo2, 1_000, 26_999, "75"), Ct);
        var unknown = await world.Store.SellAsync(LoDeWorld.Order(buyer, draw.Id, 99, 1_000, 1_000, "75"), Ct);
        var poor = await world.Store.SellAsync(LoDeWorld.Order(buyer, draw.Id, Lo2, 1_000, 27_000, "75"), Ct);
        var ended = await world.Store.SellAsync(LoDeWorld.Order(revoked, draw.Id, DeDacBiet, 1_000, 1_000, "75"), Ct);
        var otherGame = await world.Store.SellAsync(LoDeWorld.Order(buyer, draw.Id, DeDacBiet, 1_000, 1_000, "75") with { GameId = LoDeWorld.Classic }, Ct);
        var xienOfOne = await world.Store.SellAsync(LoDeWorld.Order(buyer, draw.Id, Xien2, 1_000, 1_000, "75"), Ct);
        await world.MakeDueAsync(draw.Id, cancellationToken: Ct);
        var late = await world.Store.SellAsync(LoDeWorld.Order(buyer, draw.Id, DeDacBiet, 1_000, 1_000, "75"), Ct);

        Assert.Equal(LoDeSaleRefusal.Ticket, mismatch.Refusal);
        Assert.Equal(TicketRefusal.TotalMismatch, mismatch.Ticket);
        Assert.Equal(LoDeSaleRefusal.UnknownCategory, unknown.Refusal);
        Assert.Equal(LoDeSaleRefusal.InsufficientFunds, poor.Refusal);
        Assert.Equal(LoDeSaleRefusal.SessionEnded, ended.Refusal);
        Assert.Equal(LoDeSaleRefusal.NoSuchDraw, otherGame.Refusal);
        Assert.Equal(LoDeSaleRefusal.Ticket, xienOfOne.Refusal);
        Assert.Equal(TicketRefusal.WrongCount, xienOfOne.Ticket);
        Assert.Equal(2, xienOfOne.Count);
        Assert.Equal(LoDeSaleRefusal.Closed, late.Refusal);
        Assert.Empty(await world.Store.ReadTicketsAsync(draw.Id, Ct));
        Assert.Equal(10_000, await world.BalanceAsync(buyer.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(draw.Id, Ct) ?? 0);
        Assert.Equal(string.Empty, await world.TransactionsAsync(draw.Id));
    }

    [Fact]
    public async Task The_database_takes_no_ticket_after_the_close_even_while_the_driver_is_late()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var draw = await world.OpenAsync(await world.LeaseAsync(cancellationToken: Ct), cancellationToken: Ct);
        var buyer = await world.Players.PlayerAsync(100_000, Ct);
        await world.MakeDueAsync(draw.Id, cancellationToken: Ct);

        // Still open — nobody closed it — but its close has come: the runtime role cannot slip a ticket in.
        var refused = await Assert.ThrowsAsync<PostgresException>(() => world.ExecuteAsAppAsync(
            $"""
            INSERT INTO game.lode_ticket (request_id, draw_id, player_id, login_id, category_id, bet_kind, numbers, unit_stake, pay_count, rate_bp, cost)
            VALUES (gen_random_uuid(), {draw.Id}, {buyer.Id}, {buyer.LoginId}, 9, 11, ARRAY['75'], 1000, 1, 980000, 1000)
            """,
            Ct));

        Assert.Equal("GAM03", refused.SqlState);
        Assert.Equal(LoDeDrawStatus.Open, (await world.Store.ReadDrawAsync(draw.Id, Ct))!.Status);
    }

    [Fact]
    public async Task The_database_refuses_a_ticket_whose_cost_is_not_its_sum_or_whose_numbers_repeat()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var draw = await world.OpenAsync(await world.LeaseAsync(cancellationToken: Ct), cancellationToken: Ct);
        var buyer = await world.Players.PlayerAsync(100_000, Ct);
        string Insert(string numbers, long cost) =>
            $"""
            INSERT INTO game.lode_ticket (request_id, draw_id, player_id, login_id, category_id, bet_kind, numbers, unit_stake, pay_count, rate_bp, cost)
            VALUES (gen_random_uuid(), {draw.Id}, {buyer.Id}, {buyer.LoginId}, 1, 1, {numbers}, 1000, 27, 980000, {cost})
            """;

        // Lô 2 số on two numbers costs 2 × 27 × 1,000 — not one number's price; and "75" twice is not two numbers.
        var cheap = await Assert.ThrowsAsync<PostgresException>(() => world.ExecuteAsAppAsync(Insert("ARRAY['75','41']", 27_000), Ct));
        var twice = await Assert.ThrowsAsync<PostgresException>(() => world.ExecuteAsAppAsync(Insert("ARRAY['75','75']", 54_000), Ct));

        Assert.Equal("ck_lode_ticket_cost", cheap.ConstraintName);
        Assert.Equal("ck_lode_ticket_numbers", twice.ConstraintName);
        Assert.All([cheap, twice], refused => Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState));
    }

    [Fact]
    public async Task The_database_sells_a_ticket_only_at_its_catalog_rows_price()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var draw = await world.OpenAsync(await world.LeaseAsync(cancellationToken: Ct), cancellationToken: Ct);
        var buyer = await world.Players.PlayerAsync(100_000, Ct);
        string Insert(short category, long rate) =>
            $"""
            INSERT INTO game.lode_ticket (request_id, draw_id, player_id, login_id, category_id, bet_kind, numbers, unit_stake, pay_count, rate_bp, cost)
            VALUES (gen_random_uuid(), {draw.Id}, {buyer.Id}, {buyer.LoginId}, {category}, 11, ARRAY['75'], 1000, 1, {rate}, 1000)
            """;

        // Row 9 (Đề Đặc Biệt) pays 1 ăn 98: not 1 ăn 980; and there is no row 99.
        var dearer = await Assert.ThrowsAsync<PostgresException>(() => world.ExecuteAsAppAsync(Insert(DeDacBiet, 9_800_000), Ct));
        var nowhere = await Assert.ThrowsAsync<PostgresException>(() => world.ExecuteAsAppAsync(Insert(99, 980_000), Ct));
        await world.ExecuteAsAppAsync(Insert(DeDacBiet, 980_000), Ct);

        Assert.Equal("GAM06", dearer.SqlState);
        Assert.Equal("GAM06", nowhere.SqlState);
        Assert.Single(await world.Store.ReadTicketsAsync(draw.Id, Ct));
    }

    /// <summary>
    /// Review round 1 (HIGH): a void of an open draw nobody had bought into ended it with ONE statement, whose snapshot was
    /// taken before it waited for a first sale's lock — the draw ended with that sale's ticket, its money in the escrow for
    /// ever. Here the sale is in flight as <see cref="LoDeDrawStore.SellAsync"/> holds it: the draw FOR SHARE, the ticket
    /// written, the commit still to come.
    /// </summary>
    [Fact]
    public async Task A_void_waits_for_a_first_sale_in_flight_and_never_ends_the_draw_under_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var draw = await world.OpenAsync(lease, cancellationToken: Ct);
        var buyer = await world.Players.PlayerAsync(100_000, Ct);
        await using var selling = await db.App.OpenConnectionAsync(Ct);
        await using var sale = await selling.BeginTransactionAsync(Ct);
        int seller;
        await using (var read = new NpgsqlCommand($"SELECT pg_backend_pid() FROM game.lode_draw WHERE id = {draw.Id} FOR SHARE", selling, sale))
        {
            seller = (int)(await read.ExecuteScalarAsync(Ct))!;
        }

        await using (var insert = new NpgsqlCommand(
            $"""
            INSERT INTO game.lode_ticket (request_id, draw_id, player_id, login_id, category_id, bet_kind, numbers, unit_stake, pay_count, rate_bp, cost)
            VALUES (gen_random_uuid(), {draw.Id}, {buyer.Id}, {buyer.LoginId}, 9, 11, ARRAY['75'], 1000, 1, 980000, 1000)
            """,
            selling,
            sale))
        {
            await insert.ExecuteNonQueryAsync(Ct);
        }

        var voiding = world.Store.VoidAsync(lease, draw.Id, Ct);
        await WaitUntilAsync(() => db.ScalarAsync<bool>($"SELECT EXISTS (SELECT 1 FROM pg_stat_activity AS a WHERE {seller} = ANY (pg_blocking_pids(a.pid)))"));
        await sale.CommitAsync(Ct);

        Assert.False(await voiding);
        Assert.Equal(LoDeDrawStatus.Open, (await world.Store.ReadDrawAsync(draw.Id, Ct))!.Status);
        Assert.Single(await world.Store.ReadTicketsAsync(draw.Id, Ct));
    }

    [Fact]
    public async Task A_request_id_sells_one_ticket_and_another_ticket_under_it_is_a_conflict()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var draw = await world.OpenAsync(await world.LeaseAsync(cancellationToken: Ct), cancellationToken: Ct);
        var buyer = await world.Players.PlayerAsync(100_000, Ct);
        var order = LoDeWorld.Order(buyer, draw.Id, DeDacBiet, 1_000, 1_000, "75");

        var first = await world.Store.SellAsync(order, Ct);
        var again = await world.Store.SellAsync(order, Ct);

        Assert.Equal(first.TicketId, again.TicketId);
        Assert.Null(again.BalanceAfter);
        Assert.Equal(99_000, await world.BalanceAsync(buyer.Main, Ct));
        Assert.Single(await world.Store.ReadTicketsAsync(draw.Id, Ct));
        // The same id for other numbers: money already moved under that key for another ticket — loud, never swallowed.
        await Assert.ThrowsAsync<IdempotencyConflictException>(() => world.Store.SellAsync(order with { Numbers = ["74"] }, Ct));
        Assert.Equal(99_000, await world.BalanceAsync(buyer.Main, Ct));
    }

    [Fact]
    public async Task Sales_racing_for_one_balance_never_overdraw_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var draw = await world.OpenAsync(await world.LeaseAsync(cancellationToken: Ct), cancellationToken: Ct);
        var buyer = await world.Players.PlayerAsync(60_000, Ct);

        // Ten tickets of 27,000 at once on 60,000: two are sold, eight refused, whatever the order.
        var sales = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ =>
            world.Store.SellAsync(LoDeWorld.Order(buyer, draw.Id, Lo2, 1_000, 27_000, "75"), Ct)));

        Assert.Equal(2, sales.Count(sale => sale.IsSold));
        Assert.All(sales.Where(sale => !sale.IsSold), sale => Assert.Equal(LoDeSaleRefusal.InsufficientFunds, sale.Refusal));
        Assert.Equal(6_000, await world.BalanceAsync(buyer.Main, Ct));
        Assert.Equal(54_000, await world.EscrowAsync(draw.Id, Ct));
        Assert.Equal(2, (await world.Store.ReadTicketsAsync(draw.Id, Ct)).Count);
        Assert.Equal("20:2", await world.TransactionsAsync(draw.Id));
    }

    // ---- Closing ----

    [Fact]
    public async Task A_close_draws_the_sheet_with_the_tickets_frozen_and_the_sheet_never_changes()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var draw = await world.OpenAsync(lease, cancellationToken: Ct);
        var buyer = await world.Players.PlayerAsync(100_000, Ct);
        Assert.True((await world.Store.SellAsync(LoDeWorld.Order(buyer, draw.Id, DeDacBiet, 1_000, 1_000, "75"), Ct)).IsSold);
        var chooser = new FixedSheet(LoDeWorld.North28Oct2026);

        Assert.False(await world.Store.CloseAsync(lease, draw.Id, chooser, Ct));   // not yet due
        await world.MakeDueAsync(draw.Id, cancellationToken: Ct);
        Assert.True(await world.Store.CloseAsync(lease, draw.Id, chooser, Ct));
        Assert.False(await world.Store.CloseAsync(lease, draw.Id, chooser, Ct));  // closed once

        var closed = (await world.Store.ReadDrawAsync(draw.Id, Ct))!;
        Assert.Equal(LoDeDrawStatus.Closed, closed.Status);
        Assert.Equal(LoDeWorld.North28Oct2026, closed.Sheet);
        Assert.Equal(LoDeSheetSource.Drawn, closed.SheetFrom);
        Assert.Equal(["75"], Assert.Single(chooser.Seen!).Numbers);
        var rewrite = await Assert.ThrowsAsync<PostgresException>(() => world.ExecuteAsAppAsync(
            $"UPDATE game.lode_draw SET sheet[1] = '00000' WHERE id = {draw.Id}", Ct));
        var rewriteAtSettlement = await Assert.ThrowsAsync<PostgresException>(() => world.ExecuteAsAppAsync(
            $"UPDATE game.lode_draw SET status = 3, settled_at = now(), sheet[1] = '00000' WHERE id = {draw.Id}", Ct));
        Assert.Equal("GAM01", rewrite.SqlState);              // a closed draw with a sheet takes no update but a transition
        Assert.Equal("GAM02", rewriteAtSettlement.SqlState);  // and no transition changes its sheet
        Assert.Equal(LoDeSaleRefusal.Closed, (await world.Store.SellAsync(LoDeWorld.Order(buyer, draw.Id, DeDacBiet, 1_000, 1_000, "75"), Ct)).Refusal);
    }

    [Fact]
    public async Task The_database_refuses_a_close_before_its_time_and_a_sheet_while_tickets_are_taken()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var draw = await world.OpenAsync(await world.LeaseAsync(cancellationToken: Ct), cancellationToken: Ct);
        var sheet = "ARRAY['74175','18190','62731','30468','95839','63573','61608','11741','53427','95088','4748','4683','0750','5861',"
            + "'5728','8517','1385','6152','3575','1561','001','997','249','58','30','05','41']";

        var early = await Assert.ThrowsAsync<PostgresException>(() => world.ExecuteAsAppAsync(
            $"UPDATE game.lode_draw SET status = 2, closed_at = now(), sheet = {sheet}, sheet_from = 1, drawn_at = now() WHERE id = {draw.Id}", Ct));
        var peek = await Assert.ThrowsAsync<PostgresException>(() => world.ExecuteAsAppAsync(
            $"UPDATE game.lode_draw SET sheet = {sheet}, sheet_from = 1, drawn_at = now() WHERE id = {draw.Id}", Ct));

        Assert.Equal("GAM05", early.SqlState);
        // An open draw with a sheet: the transition trigger refuses it before the CHECK would.
        Assert.Equal("GAM01", peek.SqlState);
    }

    [Fact]
    public async Task A_lo_de_draw_closes_without_a_sheet_and_takes_its_station_s_kept_one_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var classic = new LoDeClassicStore(db.App);
        var lease = await world.LeaseAsync(LoDeWorld.Classic, cancellationToken: Ct);
        var now = DateTimeOffset.UtcNow;
        var plan = new LoDeDrawPlan("cantho", "20261028", new DateOnly(2026, 10, 28), Region.South, now - TimeSpan.FromHours(1), now + TimeSpan.FromMinutes(5), now + TimeSpan.FromMinutes(5));
        var draw = await world.OpenAsync(lease, plan, Ct);
        var southern = new PrizeSheet(
            SheetLayout.CentralAndSouth,
            ["155455", "71298", "81976", "02541", "36560", "63510", "35884", "14690", "59504", "54504", "43938", "42228", "2295", "7001", "1504", "3205", "043", "59"]);
        await world.MakeDueAsync(draw.Id, cancellationToken: Ct);

        // Lô Đề settles on the state's results only: a drawn sheet is refused at the close, and as a source.
        var drawn = await Assert.ThrowsAsync<PostgresException>(() => world.Store.CloseAsync(lease, draw.Id, new FixedSheet(southern), Ct));
        Assert.Equal("ck_lode_draw_sheet_whose", drawn.ConstraintName);
        Assert.True(await world.Store.CloseAsync(lease, draw.Id, chooser: null, Ct));
        var notTheStates = await Assert.ThrowsAsync<PostgresException>(() => world.Store.WriteSheetAsync(lease, draw.Id, southern, LoDeSheetSource.Drawn, Ct));
        Assert.Equal("ck_lode_draw_sheet_whose", notTheStates.ConstraintName);
        Assert.False(await world.Store.SettleAsync(lease, draw.Id, Ct));   // no sheet yet: "Đang chờ"
        // A northern sheet does not fit a southern draw: the database refuses it, loudly.
        var misfit = await Assert.ThrowsAsync<PostgresException>(() => world.Store.WriteSheetAsync(lease, draw.Id, LoDeWorld.North28Oct2026, LoDeSheetSource.Sources, Ct));
        Assert.Equal(PostgresErrorCodes.CheckViolation, misfit.SqlState);
        // The state's results are its station's sheet of its day, kept (game.lode_sheet): none kept yet, refused loudly.
        var unkept = await Assert.ThrowsAsync<PostgresException>(() => world.Store.WriteSheetAsync(lease, draw.Id, southern, LoDeSheetSource.Sources, Ct));
        Assert.Equal("GAM02", unkept.SqlState);
        await classic.KeepSheetAsync("cantho", Region.South, new DateOnly(2026, 10, 28), southern, LoDeSheetSource.Sources, Ct);
        // Kept: not with a number changed, nor as kept from elsewhere.
        var changed = new PrizeSheet(SheetLayout.CentralAndSouth, [.. southern.Numbers.Take(17), "60"]);
        Assert.Equal("GAM02", (await Assert.ThrowsAsync<PostgresException>(() => world.Store.WriteSheetAsync(lease, draw.Id, changed, LoDeSheetSource.Sources, Ct))).SqlState);
        Assert.Equal("GAM02", (await Assert.ThrowsAsync<PostgresException>(() => world.Store.WriteSheetAsync(lease, draw.Id, southern, LoDeSheetSource.Confirmed, Ct))).SqlState);
        Assert.True(await world.Store.WriteSheetAsync(lease, draw.Id, southern, LoDeSheetSource.Sources, Ct));
        Assert.False(await world.Store.WriteSheetAsync(lease, draw.Id, southern, LoDeSheetSource.Sources, Ct));   // once
        Assert.True(await world.Store.SettleAsync(lease, draw.Id, Ct));

        var settled = (await world.Store.ReadDrawAsync(draw.Id, Ct))!;
        Assert.Equal(LoDeDrawStatus.Settled, settled.Status);
        Assert.Equal(LoDeSheetSource.Sources, settled.SheetFrom);
        Assert.Equal(southern, settled.Sheet);
    }

    // ---- Settling ----

    [Fact]
    public async Task A_settlement_pays_each_ticket_what_the_sheet_says_and_the_house_the_rest()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var draw = await world.OpenAsync(lease, cancellationToken: Ct);
        var ann = await world.Players.PlayerAsync(200_000, Ct);
        var bob = await world.Players.PlayerAsync(200_000, Ct);
        LoDeTicketOrder[] orders =
        [
            LoDeWorld.Order(ann, draw.Id, Lo2, 1_000, 81_000, "75", "41", "12"),           // 75 ×2, 41 ×2: 4 × 98,000
            LoDeWorld.Order(bob, draw.Id, DeDacBiet, 1_000, 1_000, "12"),                 // the đề is 75: lost
            LoDeWorld.Order(bob, draw.Id, Xien2, 1_000, 1_000, "75", "90"),               // both came out: 17,000
            LoDeWorld.Order(ann, draw.Id, Truot4, 1_000, 1_000, "12", "13", "14", "75"),  // 75 came out: lost
        ];
        foreach (var order in orders)
        {
            Assert.True((await world.Store.SellAsync(order, Ct)).IsSold);
        }

        var house = await world.HouseCapitalAsync();
        await world.MakeDueAsync(draw.Id, cancellationToken: Ct);
        Assert.True(await world.Store.CloseAsync(lease, draw.Id, new FixedSheet(LoDeWorld.North28Oct2026), Ct));

        Assert.True(await world.Store.SettleAsync(lease, draw.Id, Ct));

        Assert.Equal(200_000 - 82_000 + 392_000, await world.BalanceAsync(ann.Main, Ct));
        Assert.Equal(200_000 - 2_000 + 17_000, await world.BalanceAsync(bob.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(draw.Id, Ct));
        Assert.Equal(house - 325_000, await world.HouseCapitalAsync());   // 84,000 sold, 409,000 paid
        Assert.Equal(
            [(4, 392_000L), (0, 0L), (1, 17_000L), (0, 0L)],
            (await world.Store.ReadTicketsAsync(draw.Id, Ct)).Select(t => (t.Hits!.Value, t.Returned!.Value)));
        Assert.Equal(LoDeDrawStatus.Settled, (await world.Store.ReadDrawAsync(draw.Id, Ct))!.Status);

        // Again: the same key was applied — nothing moves a second time.
        Assert.True(await world.Store.SettleAsync(lease, draw.Id, Ct));
        Assert.Equal(200_000 - 82_000 + 392_000, await world.BalanceAsync(ann.Main, Ct));
        Assert.Equal("20:4 21:1", await world.TransactionsAsync(draw.Id));
    }

    [Fact]
    public async Task No_balance_tells_the_result_before_the_reveal_is_over()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var draw = await world.OpenAsync(lease, cancellationToken: Ct);
        var buyer = await world.Players.PlayerAsync(100_000, Ct);
        Assert.True((await world.Store.SellAsync(LoDeWorld.Order(buyer, draw.Id, DeDacBiet, 1_000, 1_000, "75"), Ct)).IsSold);
        await world.MakeDueAsync(draw.Id, settleIn: TimeSpan.FromMinutes(1), cancellationToken: Ct);
        Assert.True(await world.Store.CloseAsync(lease, draw.Id, new FixedSheet(LoDeWorld.North28Oct2026), Ct));

        Assert.False(await world.Store.SettleAsync(lease, draw.Id, Ct));
        var early = await Assert.ThrowsAsync<PostgresException>(() => world.ExecuteAsAppAsync(
            $"UPDATE game.lode_draw SET status = 3, settled_at = now() WHERE id = {draw.Id}", Ct));

        Assert.Equal("GAM05", early.SqlState);
        Assert.Equal(99_000, await world.BalanceAsync(buyer.Main, Ct));
        Assert.Equal(LoDeDrawStatus.Closed, (await world.Store.ReadDrawAsync(draw.Id, Ct))!.Status);
    }

    [Fact]
    public async Task A_tickets_result_is_written_only_by_the_settlement_of_its_draw()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var draw = await world.OpenAsync(await world.LeaseAsync(cancellationToken: Ct), cancellationToken: Ct);
        var buyer = await world.Players.PlayerAsync(100_000, Ct);
        Assert.True((await world.Store.SellAsync(LoDeWorld.Order(buyer, draw.Id, DeDacBiet, 1_000, 1_000, "75"), Ct)).IsSold);

        var early = await Assert.ThrowsAsync<PostgresException>(() => world.ExecuteAsAppAsync(
            $"UPDATE game.lode_ticket SET hits = 1, returned = 98000 WHERE draw_id = {draw.Id}", Ct));

        Assert.Equal("GAM04", early.SqlState);
    }

    [Fact]
    public async Task The_escrow_brake_stops_a_settlement_that_does_not_add_up()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var draw = await world.OpenAsync(lease, cancellationToken: Ct);
        var buyer = await world.Players.PlayerAsync(100_000, Ct);
        Assert.True((await world.Store.SellAsync(LoDeWorld.Order(buyer, draw.Id, DeDacBiet, 1_000, 1_000, "75"), Ct)).IsSold);
        // A ticket no money paid for, slipped in by the owner with the triggers off.
        await using (var connection = await db.Admin.OpenConnectionAsync(Ct))
        await using (var transaction = await connection.BeginTransactionAsync(Ct))
        {
            await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
            {
                await replica.ExecuteNonQueryAsync(Ct);
            }

            await using (var insert = new NpgsqlCommand(
                $"""
                INSERT INTO game.lode_ticket (request_id, draw_id, player_id, login_id, category_id, bet_kind, numbers, unit_stake, pay_count, rate_bp, cost)
                VALUES (gen_random_uuid(), {draw.Id}, {buyer.Id}, {buyer.LoginId}, 9, 11, ARRAY['75'], 50000, 1, 980000, 50000)
                """,
                connection,
                transaction))
            {
                await insert.ExecuteNonQueryAsync(Ct);
            }

            await transaction.CommitAsync(Ct);
        }

        await world.MakeDueAsync(draw.Id, cancellationToken: Ct);
        Assert.True(await world.Store.CloseAsync(lease, draw.Id, new FixedSheet(LoDeWorld.North28Oct2026), Ct));

        await Assert.ThrowsAsync<LoDeEscrowMismatchException>(() => world.Store.SettleAsync(lease, draw.Id, Ct));

        Assert.Equal(99_000, await world.BalanceAsync(buyer.Main, Ct));
        Assert.Equal(1_000, await world.EscrowAsync(draw.Id, Ct));
        Assert.Equal(LoDeDrawStatus.Closed, (await world.Store.ReadDrawAsync(draw.Id, Ct))!.Status);
    }

    // ---- Voiding ----

    [Fact]
    public async Task A_void_refunds_every_ticket_its_cost()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var draw = await world.OpenAsync(lease, cancellationToken: Ct);
        var ann = await world.Players.PlayerAsync(100_000, Ct);
        var bob = await world.Players.PlayerAsync(100_000, Ct);
        Assert.True((await world.Store.SellAsync(LoDeWorld.Order(ann, draw.Id, Lo2, 1_000, 54_000, "75", "41"), Ct)).IsSold);
        Assert.True((await world.Store.SellAsync(LoDeWorld.Order(ann, draw.Id, DeDacBiet, 2_000, 2_000, "75"), Ct)).IsSold);
        Assert.True((await world.Store.SellAsync(LoDeWorld.Order(bob, draw.Id, Xien2, 5_000, 5_000, "75", "90"), Ct)).IsSold);

        Assert.True(await world.Store.VoidAsync(lease, draw.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, draw.Id, Ct));   // again: the key was applied, nothing moves

        Assert.Equal(100_000, await world.BalanceAsync(ann.Main, Ct));
        Assert.Equal(100_000, await world.BalanceAsync(bob.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(draw.Id, Ct));
        Assert.All(await world.Store.ReadTicketsAsync(draw.Id, Ct), ticket => Assert.Null(ticket.Returned));
        var voided = (await world.Store.ReadDrawAsync(draw.Id, Ct))!;
        Assert.Equal(LoDeDrawStatus.Voided, voided.Status);
        Assert.NotNull(voided.ClosedAt);
        Assert.Equal("20:3 22:1", await world.TransactionsAsync(draw.Id));
        Assert.Equal(LoDeSaleRefusal.Closed, (await world.Store.SellAsync(LoDeWorld.Order(ann, draw.Id, DeDacBiet, 1_000, 1_000, "75"), Ct)).Refusal);
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> there)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        patience.CancelAfter(TimeSpan.FromSeconds(30));
        while (!await there())
        {
            await Task.Delay(10, patience.Token);
        }
    }

    // ---- The catalog ----

    [Fact]
    public async Task The_catalog_of_lo_de_nhanh_is_the_approved_one_in_the_clients_shape()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = new LoDeDrawStore(db.App, db.Ledger, TimeProvider.System);

        var catalog = await store.ReadCatalogAsync(LoDeWorld.Nhanh, Region.North, Ct);

        // The client keeps exactly these six groups, in this order (LDSTController.ts:572-584), and knows these codes (LDSTUtils.ts:81-82).
        Assert.Equal(["loto", "loxien", "lotruot", "dauduoi", "de", "3cang"], catalog.Select(c => c.Type).Distinct());
        Assert.Equal(
            ["loto_2so", "loto_3so", "loxien_2so", "loxien_3so", "loxien_4so", "lotruot4", "lotruot8", "lotruot10", "dauduoi_dau", "dauduoi_duoi", "de_dau", "de_dacbiet", "3cang"],
            catalog.Select(c => c.Code));
        Assert.All(catalog, c =>
        {
            Assert.Equal(Paytable.Approved(c.Kind, SheetLayout.North), c.Price);
            Assert.Contains(". ", c.Guide, StringComparison.Ordinal);
            Assert.Contains("{{ODDS}}", c.Guide, StringComparison.Ordinal);
            Assert.True(c.Enabled);
        });
        // The client's history tells trượt tickets by their ids (LDSTBettingHistory.ts:254).
        Assert.Equal([11, 12, 13], catalog.Where(c => c.Type == "lotruot").Select(c => (int)c.Id));
        Assert.Equal([BetKind.NoneOf4, BetKind.NoneOf8, BetKind.NoneOf10], catalog.Where(c => c.Type == "lotruot").Select(c => c.Kind));
    }

    public static TheoryData<Region, string[], string[], BetKind[]> ClassicCatalogs => new()
    {
        // The groups as each region's client shows them (docs/THIET-KE-LO-DE.md §4.3), every sub-mode in its group's order —
        // the client picks one by its place (docs/HOP-DONG-LO-DE.md §3.4) — and its kind (§4.2).
        {
            Region.North,
            ["loto", "loxien", "lotruot", "dauduoi", "de", "3cang"],
            ["loto_2so", "loto_3so", "loxien_2so", "loxien_3so", "loxien_4so", "lotruot4", "lotruot8", "lotruot10", "dauduoi_dau", "dauduoi_duoi", "de_dau", "de_dacbiet", "3cang"],
            [BetKind.AnyPrize2, BetKind.AnyPrize3, BetKind.AllOf2, BetKind.AllOf3, BetKind.AllOf4, BetKind.NoneOf4, BetKind.NoneOf8, BetKind.NoneOf10, BetKind.SpecialTens, BetKind.SpecialUnits, BetKind.Head2, BetKind.Special2, BetKind.Special3]
        },
        {
            Region.Central,
            ["loto", "loda", "lotruot", "dauduoi", "de", "3cang"],
            ["loto_2so", "loto_3so", "loda_2so", "loda_3so", "loda_4so", "lotruot4", "lotruot8", "lotruot10", "dauduoi_dau", "dauduoi_duoi", "de_dau", "de_dacbiet", "3cang_dau", "3cang_duoi", "3cang_dauduoi"],
            [BetKind.AnyPrize2, BetKind.AnyPrize3, BetKind.AllOf2, BetKind.AllOf3, BetKind.AllOf4, BetKind.NoneOf4, BetKind.NoneOf8, BetKind.NoneOf10, BetKind.SpecialTens, BetKind.SpecialUnits, BetKind.Head2, BetKind.Special2, BetKind.Head3, BetKind.Special3, BetKind.HeadAndSpecial3]
        },
        {
            Region.South,
            ["loto", "loda", "lotruot", "dauduoi", "de", "xiuchu"],
            ["loto_2so", "loto_3so", "loda_2so", "loda_3so", "loda_4so", "lotruot4", "lotruot8", "lotruot10", "dauduoi_dau", "dauduoi_duoi", "de_dauduoi", "de_dau", "de_dacbiet", "xiuchu_dau", "xiuchu_duoi", "xiuchu_dauduoi"],
            [BetKind.AnyPrize2, BetKind.AnyPrize3, BetKind.AllOf2, BetKind.AllOf3, BetKind.AllOf4, BetKind.NoneOf4, BetKind.NoneOf8, BetKind.NoneOf10, BetKind.SpecialTens, BetKind.SpecialUnits, BetKind.HeadAndSpecial2, BetKind.Head2, BetKind.Special2, BetKind.Head3, BetKind.Special3, BetKind.HeadAndSpecial3]
        },
    };

    [Theory]
    [MemberData(nameof(ClassicCatalogs))]
    public async Task The_catalog_of_lo_de_in_each_region_is_the_approved_one_in_the_clients_shape(Region region, string[] types, string[] codes, BetKind[] kinds)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = new LoDeDrawStore(db.App, db.Ledger, TimeProvider.System);

        var catalog = await store.ReadCatalogAsync(302, region, Ct);

        Assert.Equal(types, catalog.Select(c => c.Type).Distinct());
        Assert.Equal(codes, catalog.Select(c => c.Code));
        Assert.Equal(kinds, catalog.Select(c => c.Kind));
        Assert.All(catalog, c =>
        {
            Assert.Equal(Paytable.Approved(c.Kind, SheetLayout.Of(region)), c.Price);
            Assert.True(BetKinds.IsOffered(c.Kind, SheetLayout.Of(region)), $"{c.Code} is no kind of a {region} sheet");
            Assert.Contains(". ", c.Guide, StringComparison.Ordinal);
            Assert.Contains("{{ODDS}}", c.Guide, StringComparison.Ordinal);
            Assert.True(c.Enabled);
        });
    }
}
