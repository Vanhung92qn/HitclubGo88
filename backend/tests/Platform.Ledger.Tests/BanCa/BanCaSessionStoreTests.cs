using Games.BanCa;
using Games.BanCa.ThiemThu;
using Npgsql;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.BanCa;
using Platform.Infrastructure.Ledger;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.Ledger.Tests.BanCa.BanCaWorld;

namespace Platform.Ledger.Tests.BanCa;

/// <summary>
/// A session's money and its rows, on real PostgreSQL through the runtime role, with every way it can go wrong that
/// docs/THIET-KE-BAN-CA.md §8 lists. After every test the ledger's own invariants hold.
/// </summary>
public sealed class BanCaSessionStoreTests(PostgresFixture fixture)
{
    /// <summary>Thiềm Thừ's rules (400): the fish, parades and worlds these tests draw.</summary>
    private static BanCaRules ThiemThu => BanCaThiemThuRules.Rules;

    private const long Funds = 100_000;

    // Kinds of the catalogue (FishKinds.cs): 0 pays 2, 8 pays 10.
    private const int Small = 0;
    private const int Ten = 8;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task AssertLedgerHoldsAsync(TestDatabase db)
    {
        var report = await LedgerInvariants.CheckAsync(db, Ct);
        Assert.True(report.Accounts > 0);
        Assert.Empty(report.Violations);
    }

    // -----------------------------------------------------------------------------------------------------------------
    // What V340 brings
    // -----------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_game_comes_in_closed_with_the_approved_rooms_and_its_escrow_kind()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.False(await db.ScalarAsync<bool>("SELECT open FROM game.game_switch WHERE game_id = 400"));
        Assert.True(await db.ScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM game.session_game WHERE game_id = 400)"));
        Assert.Equal("ban_ca_session_escrow:f:f", await db.ScalarAsync<string>("SELECT concat_ws(':', name, allow_negative, singleton) FROM ledger.account_kind WHERE code = 72"));
        Assert.Equal(3L, await db.ScalarAsync<long>("SELECT count(*) FROM game.banca_room WHERE game_id = 400"));
        foreach (var room in Rooms.Defaults)
        {
            Assert.Equal(
                $"{string.Join(',', room.Bets)}|{room.RtpBasisPoints}",
                await db.ScalarAsync<string>($"SELECT array_to_string(bets, ',') || '|' || rtp_bp FROM game.banca_room WHERE game_id = 400 AND room_kind = {(int)room.Kind}"));
        }
    }

    [Fact]
    public async Task A_desk_s_world_starts_before_it_opens_by_one_reading_of_the_clock()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);

        var desk = await world.DeskAsync(Ct);
        var now = await world.Store.OpenDeskAsync(BanCaVersions.ThiemThuGameId, RoomKind.Frog, seed: -7, preRoll: TimeSpan.Zero, Ct);

        Assert.Equal(TimeSpan.FromSeconds(30), desk.OpenedAt - desk.WorldStartedAt);
        Assert.Equal((RoomKind.Normal, 1_993L), (desk.Room, desk.Seed));
        Assert.Equal(now.OpenedAt, now.WorldStartedAt);
        Assert.Equal(desk, await world.Store.ReadDeskAsync(desk.Id, Ct));
    }

    [Fact]
    public async Task A_free_seat_is_found_at_the_fullest_desk_of_its_room()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        Assert.Null(await world.Store.FindSeatAsync(BanCaVersions.ThiemThuGameId, RoomKind.Normal, Ct));
        var first = await world.DeskAsync(Ct);
        var second = await world.DeskAsync(Ct);
        var frog = await world.Store.OpenDeskAsync(BanCaVersions.ThiemThuGameId, RoomKind.Frog, seed: 5, preRoll: TimeSpan.Zero, Ct);

        Assert.Equal((first.Id, (short)0), await world.Store.FindSeatAsync(BanCaVersions.ThiemThuGameId, RoomKind.Normal, Ct));
        await world.OpenAsync(Funds, second.Id, 0, Ct);
        await world.OpenAsync(Funds, second.Id, 2, Ct);
        Assert.Equal((second.Id, (short)1), await world.Store.FindSeatAsync(BanCaVersions.ThiemThuGameId, RoomKind.Normal, Ct));

        var (_, leaving) = await world.OpenAsync(Funds, second.Id, 1, Ct);
        await world.OpenAsync(Funds, second.Id, 3, Ct);
        Assert.Equal((first.Id, (short)0), await world.Store.FindSeatAsync(BanCaVersions.ThiemThuGameId, RoomKind.Normal, Ct));
        Assert.Equal((frog.Id, (short)0), await world.Store.FindSeatAsync(BanCaVersions.ThiemThuGameId, RoomKind.Frog, Ct));
        Assert.Null(await world.Store.FindSeatAsync(BanCaVersions.ThiemThuGameId, RoomKind.Dragon, Ct));

        await world.Store.CloseAsync(leaving.SessionId, Ct);
        Assert.Equal((second.Id, (short)1), await world.Store.FindSeatAsync(BanCaVersions.ThiemThuGameId, RoomKind.Normal, Ct));
    }

    [Fact]
    public async Task A_desk_reads_its_seats_with_names_and_holds_and_its_catches_from_a_fish_on()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var desk = await world.DeskAsync(Ct);
        var other = await world.DeskAsync(Ct);
        var (first, sitting) = await world.OpenAsync(Funds, desk.Id, 0, Ct);
        var (second, leaving) = await world.OpenAsync(50_000, desk.Id, 2, Ct);
        var (_, elsewhere) = await world.OpenAsync(Funds, other.Id, 0, Ct);
        await world.WriteAsync(Batch(sitting, desk, 1, shots: [new(1, 100)]), Ct);
        await world.WriteAsync(Batch(sitting, desk, 2, hits: [new(1, 10_005, Ten, 10)]), Ct);
        await world.WriteAsync(Batch(elsewhere, other, 1, shots: [new(1, 100)]), Ct);
        await world.WriteAsync(Batch(elsewhere, other, 2, hits: [new(1, 10_006, Ten, 10)]), Ct);

        Assert.Equal(
            [new BanCaSeatRow(sitting.SessionId, 0, first.Id, $"name{first.Id}", Funds - 100 + 1_000), new BanCaSeatRow(leaving.SessionId, 2, second.Id, $"name{second.Id}", 50_000)],
            await world.Store.ReadSeatsAsync(desk.Id, Ct));
        Assert.Equal([10_005L], await world.Store.ReadKillsAsync(desk.Id, 1, Ct));
        Assert.Equal([10_005L], await world.Store.ReadKillsAsync(desk.Id, 10_005, Ct));
        Assert.Empty(await world.Store.ReadKillsAsync(desk.Id, 10_006, Ct));

        await world.Store.CloseAsync(leaving.SessionId, Ct);
        Assert.Equal([sitting.SessionId], (await world.Store.ReadSeatsAsync(desk.Id, Ct)).Select(seat => seat.SessionId));
    }

    [Fact]
    public async Task The_rooms_read_as_the_database_holds_them()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);

        var rooms = await world.Store.ReadRoomsAsync(BanCaVersions.ThiemThuGameId, Ct);

        Assert.Equal(
            Rooms.Defaults.Select(room => (room.Kind, string.Join(',', room.Bets), room.RtpBasisPoints)),
            rooms.Select(room => (room.Kind, string.Join(',', room.Bets), room.RtpBasisPoints)));
        Rooms.Validate(ThiemThu, rooms);
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Opening
    // -----------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_closed_game_opens_no_session_and_takes_no_money()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var desk = await world.DeskAsync(Ct);
        await new GameSwitchStore(db.App).SetAsync(BanCaVersions.ThiemThuGameId, open: false, "the tests", "closed", Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        var open = await world.Store.OpenAsync(Request(player, desk.Id, 0), Ct);

        Assert.Equal(BanCaOpenRefusal.Closed, open.Refusal);
        Assert.Null(open.Session);
        Assert.Equal(Funds, await world.MainAsync(player, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.banca_session"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT coalesce(sum(balance), 0)::bigint FROM ledger.account WHERE kind = 72"));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task Opening_takes_the_whole_main_balance_into_the_escrow()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var desk = await world.DeskAsync(Ct);

        var (player, session) = await world.OpenAsync(Funds, desk.Id, 2, Ct);

        Assert.Equal(Funds, session.BuyIn);
        Assert.Equal(0, await world.MainAsync(player, Ct));
        Assert.Equal(Funds, await world.EscrowAsync(session.SessionId, Ct));
        Assert.Equal(Funds, await world.SessionAsync<long>(session.SessionId, "buy_in"));
        Assert.Equal((short)2, await world.SessionAsync<short>(session.SessionId, "seat"));
        Assert.Equal(0, await world.SessionAsync<int>(session.SessionId, "batch_seq"));
        Assert.Equal(1L, await world.TransactionsAsync(session.SessionId));
        Assert.Equal(session.SessionId, (await world.Store.FindOpenAsync(player.Id, Ct))!.Id);
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task A_wallet_below_the_smallest_bullet_or_an_ended_login_opens_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var desk = await world.DeskAsync(Ct);
        var poor = await world.Players.PlayerAsync(LeastBet - 1, Ct);
        var gone = await world.Players.PlayerAsync(Funds, Ct);
        await world.Players.RevokeAsync(gone.LoginId, Ct);

        Assert.Equal(BanCaOpenRefusal.InsufficientFunds, (await world.Store.OpenAsync(Request(poor, desk.Id, 0), Ct)).Refusal);
        Assert.Equal(BanCaOpenRefusal.SessionEnded, (await world.Store.OpenAsync(Request(gone, desk.Id, 1), Ct)).Refusal);

        Assert.Equal(LeastBet - 1, await world.MainAsync(poor, Ct));
        Assert.Equal(Funds, await world.MainAsync(gone, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.banca_session"));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task Ten_opens_at_once_take_the_money_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var desks = new List<BanCaDeskRow>();
        for (var i = 0; i < 10; i++)
        {
            desks.Add(await world.DeskAsync(Ct));
        }

        var player = await world.Players.PlayerAsync(Funds, Ct);

        var answers = await Task.WhenAll(desks.Select(desk => Task.Run(() => world.Store.OpenAsync(Request(player, desk.Id, 0), Ct), Ct)));

        var opened = Assert.Single(answers, answer => answer.Session is not null);
        Assert.All(answers.Where(answer => answer.Session is null), answer => Assert.Equal(BanCaOpenRefusal.AlreadyOpen, answer.Refusal));
        Assert.Equal(Funds, opened.Session!.BuyIn);
        Assert.Equal(0, await world.MainAsync(player, Ct));
        Assert.Equal(Funds, await world.EscrowAsync(opened.Session.SessionId, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.banca_session"));
        await AssertLedgerHoldsAsync(db);
    }

    /// <summary>
    /// The race of the ten opens, made to happen: another open of the player commits between this open's look for a session and
    /// its read of the balance, both outside the transaction. The balance is gone into that session: the answer is AlreadyOpen,
    /// not InsufficientFunds, and nothing is written.
    /// </summary>
    [Fact]
    public async Task An_open_that_commits_between_the_look_and_the_balance_read_is_told_as_the_session_already_open()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var first = await world.DeskAsync(Ct);
        var second = await world.DeskAsync(Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        BanCaOpen? other = null;
        var slow = world.AnotherStore();
        slow.AfterTheLookForAnOpenSession = async (playerId, token) =>
        {
            Assert.Equal(player.Id, playerId);
            other = await world.Store.OpenAsync(Request(player, first.Id, 0), token);
        };

        var late = await slow.OpenAsync(Request(player, second.Id, 0), Ct);

        Assert.Equal((Funds, BanCaOpenRefusal.None), (other!.Session!.BuyIn, other.Refusal));
        Assert.Null(late.Session);
        Assert.Equal(BanCaOpenRefusal.AlreadyOpen, late.Refusal);
        Assert.Equal(0, await world.MainAsync(player, Ct));
        Assert.Equal(Funds, await world.EscrowAsync(other.Session.SessionId, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.banca_session"));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task A_seat_holds_one_session()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var desk = await world.DeskAsync(Ct);
        await world.OpenAsync(Funds, desk.Id, 3, Ct);
        var second = await world.Players.PlayerAsync(Funds, Ct);

        var open = await world.Store.OpenAsync(Request(second, desk.Id, 3), Ct);

        Assert.Equal(BanCaOpenRefusal.SeatTaken, open.Refusal);
        Assert.Equal(Funds, await world.MainAsync(second, Ct));
        await AssertLedgerHoldsAsync(db);
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Batches
    // -----------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_batch_charges_its_fires_pays_its_catches_and_gives_back_its_refunds()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var desk = await world.DeskAsync(Ct);
        var (_, session) = await world.OpenAsync(Funds, desk.Id, 0, Ct);

        var fired = await world.WriteAsync(Batch(session, desk, 1, shots: [new(1, 100), new(2, 100), new(3, 200)]), Ct);

        Assert.Equal([1L, 2, 3], fired.Charged);
        Assert.Empty(fired.Refused);
        Assert.Equal((400L, 0L, 0L, Funds - 400), (fired.Staked, fired.Won, fired.RefundedAmount, fired.Escrow));
        Assert.Equal(Funds - 400, await world.EscrowAsync(session.SessionId, Ct));
        Assert.Equal(400, await world.HouseAsync(Ct));

        var hit = await world.WriteAsync(Batch(session, desk, 2, hits: [new(1, 10_001, Ten, 10), new(2, 10_002, Small, 0)], refunds: [3]), Ct);

        Assert.Equal([new BanCaCatch(1, 10_001, Ten, 100, 10, 1_000)], hit.Caught);
        Assert.Equal([2L], hit.Missed);
        Assert.Equal([new BanCaRefund(3, 200)], hit.Refunded);
        Assert.Empty(hit.Void);
        Assert.Equal((0L, 1_000L, 200L, Funds + 800), (hit.Staked, hit.Won, hit.RefundedAmount, hit.Escrow));
        Assert.Equal(Funds + 800, await world.EscrowAsync(session.SessionId, Ct));
        Assert.Equal(-800, await world.HouseAsync(Ct));

        Assert.Equal("2|400|1000|200", await db.ScalarAsync<string>($"SELECT concat_ws('|', batch_seq, staked, won, refunded) FROM game.banca_session WHERE id = {session.SessionId}"));
        Assert.Equal("2:2", await world.BulletAsync(session.SessionId, 1));
        Assert.Equal("1:2", await world.BulletAsync(session.SessionId, 2));
        Assert.Equal("3:2", await world.BulletAsync(session.SessionId, 3));
        Assert.Equal(
            $"{session.SessionId}|1|2|8|100|10|1000",
            await db.ScalarAsync<string>($"SELECT concat_ws('|', session_id, bullet_id, seq, fish_kind, bet, multiplier, won) FROM game.banca_kill WHERE desk_id = {desk.Id} AND fish_id = 10001"));
        Assert.Equal(
            "1:3:400:0:0:0:0:0:0,2:0:0:0:2:1:1000:1:200",
            await db.ScalarAsync<string>(
                $"SELECT string_agg(concat_ws(':', seq, shots, staked, refused, hits, caught, won, refunds, refunded), ',' ORDER BY seq) FROM game.banca_batch WHERE session_id = {session.SessionId}"));
        Assert.Equal(3L, await world.TransactionsAsync(session.SessionId));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task A_batch_sent_again_is_read_back_and_never_written_twice()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var desk = await world.DeskAsync(Ct);
        var (_, session) = await world.OpenAsync(Funds, desk.Id, 0, Ct);
        var fire = Batch(session, desk, 1, shots: [new(1, 100), new(2, 100), new(3, 100)]);
        var hits = Batch(session, desk, 2, hits: [new(1, 7, Ten, 10), new(2, 8, Small, 0), new(99, 9, Ten, 10)], refunds: [3]);
        var misses = Batch(session, desk, 3, hits: [new(4, 10, Small, 0)]);

        var fired = await world.WriteAsync(fire, Ct);
        var firedAgain = await world.WriteAsync(fire, Ct);
        var paid = await world.WriteAsync(hits, Ct);
        var paidAgain = await world.WriteAsync(hits, Ct);

        // A batch without money has no ledger key: its own row knows it.
        var nothing = await world.WriteAsync(misses, Ct);
        var nothingAgain = await world.WriteAsync(misses, Ct);

        Assert.Equal(fired.Charged, firedAgain.Charged);
        Assert.Equal(fired.Staked, firedAgain.Staked);
        Assert.Equal(fired.Refused, firedAgain.Refused);
        Assert.Equal(paid.Caught, paidAgain.Caught);
        Assert.Equal(paid.Missed, paidAgain.Missed);
        Assert.Equal(paid.Void, paidAgain.Void);
        Assert.Equal(paid.Refunded, paidAgain.Refunded);
        Assert.Equal((paid.Won, paid.RefundedAmount, paid.Escrow), (paidAgain.Won, paidAgain.RefundedAmount, paidAgain.Escrow));
        Assert.Equal([4L], nothing.Void);
        Assert.Equal(nothing.Void, nothingAgain.Void);

        Assert.Equal(Funds - 300 + 1_000 + 100, await world.EscrowAsync(session.SessionId, Ct));
        Assert.Equal(3, await world.SessionAsync<int>(session.SessionId, "batch_seq"));
        Assert.Equal(3L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.banca_batch WHERE session_id = {session.SessionId}"));
        Assert.Equal(3L, await world.TransactionsAsync(session.SessionId));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task Another_batch_under_a_written_number_is_stale_and_writes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var desk = await world.DeskAsync(Ct);
        var (_, session) = await world.OpenAsync(Funds, desk.Id, 0, Ct);
        await world.WriteAsync(Batch(session, desk, 1, shots: [new(1, 100)]), Ct);
        await world.WriteAsync(Batch(session, desk, 2, hits: [new(1, 5, Small, 0)]), Ct);

        // Through the ledger (its key holds other content), through the batch's row (a batch without money), and ahead.
        var underTheKey = await world.Store.WriteAsync(Batch(session, desk, 1, shots: [new(2, 100)]), Ct);
        var underTheRow = await world.Store.WriteAsync(Batch(session, desk, 2, hits: [new(1, 6, Small, 0)]), Ct);
        var ahead = await world.Store.WriteAsync(Batch(session, desk, 4, shots: [new(3, 100)]), Ct);

        Assert.All([underTheKey, underTheRow, ahead], write => Assert.Equal((null, BanCaWriteFailure.Stale), (write.Written, write.Failure)));
        Assert.Equal(Funds - 100, await world.EscrowAsync(session.SessionId, Ct));
        Assert.Equal(2, await world.SessionAsync<int>(session.SessionId, "batch_seq"));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.banca_bullet WHERE session_id = {session.SessionId}"));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task One_fish_pays_once_whoever_catches_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var desk = await world.DeskAsync(Ct);
        var (a, first) = await world.OpenAsync(Funds, desk.Id, 0, Ct);
        var (b, second) = await world.OpenAsync(Funds, desk.Id, 1, Ct);
        const int Fish = 20;
        BanCaShot[] shots = [.. Enumerable.Range(1, Fish).Select(i => new BanCaShot(i, 100))];
        await world.WriteAsync(Batch(first, desk, 1, shots: shots), Ct);
        await world.WriteAsync(Batch(second, desk, 1, shots: shots), Ct);

        for (var i = 1; i <= Fish; i++)
        {
            var bullet = i;
            var both = await Task.WhenAll(
                Task.Run(() => world.Store.WriteAsync(Batch(first, desk, bullet + 1, hits: [new(bullet, 1_000 + bullet, Ten, 10)]), Ct), Ct),
                Task.Run(() => world.Store.WriteAsync(Batch(second, desk, bullet + 1, hits: [new(bullet, 1_000 + bullet, Ten, 10)]), Ct), Ct));

            Assert.Single(both, write => write.Written!.Caught.Count == 1);
            Assert.Single(both, write => write.Written!.Missed.Count == 1);
        }

        Assert.Equal($"{Fish}:{Fish * 1_000}", await db.ScalarAsync<string>($"SELECT count(*) || ':' || sum(won) FROM game.banca_kill WHERE desk_id = {desk.Id}"));
        Assert.Equal(2 * Funds - (2 * Fish * 100) + (Fish * 1_000), await world.EscrowAsync(first.SessionId, Ct) + await world.EscrowAsync(second.SessionId, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.banca_bullet WHERE session_id IN ({first.SessionId}, {second.SessionId}) AND outcome IS NULL"));
        _ = (a, b);
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task A_bullet_resolves_once_and_a_bullet_never_charged_catches_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var desk = await world.DeskAsync(Ct);
        var (_, session) = await world.OpenAsync(Funds, desk.Id, 0, Ct);
        await world.WriteAsync(Batch(session, desk, 1, shots: [new(1, 100)]), Ct);

        var hit = await world.WriteAsync(Batch(session, desk, 2, hits: [new(1, 11, Ten, 10), new(1, 12, Ten, 10), new(99, 13, Ten, 10)]), Ct);
        var later = await world.WriteAsync(Batch(session, desk, 3, hits: [new(1, 14, Ten, 10)], refunds: [1]), Ct);

        Assert.Equal(11, Assert.Single(hit.Caught).FishId);
        Assert.Equal([1L, 99L], hit.Void);
        Assert.Equal([1L], later.Void);
        Assert.Empty(later.Caught);
        Assert.Empty(later.Refunded);
        Assert.Equal("11", await db.ScalarAsync<string>($"SELECT string_agg(fish_id::text, ',') FROM game.banca_kill WHERE desk_id = {desk.Id}"));
        Assert.Equal(Funds - 100 + 1_000, await world.EscrowAsync(session.SessionId, Ct));
        Assert.Equal(3L, await world.TransactionsAsync(session.SessionId));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task Fires_the_escrow_cannot_pay_bets_no_room_offers_and_ids_used_before_are_refused()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var desk = await world.DeskAsync(Ct);
        var (_, session) = await world.OpenAsync(250, desk.Id, 0, Ct);

        var first = await world.WriteAsync(Batch(session, desk, 1, shots: [new(1, 100), new(1, 100), new(2, 100), new(3, 100)]), Ct);
        var second = await world.WriteAsync(Batch(session, desk, 2, shots: [new(2, 50)], refunds: [2]), Ct);
        var third = await world.WriteAsync(Batch(session, desk, 3, shots: [new(4, CatchOdds.MostBet + 1), new(5, 0), new(6, -100)]), Ct);

        Assert.Equal([1L, 2], first.Charged);
        Assert.Equal([1L, 3], first.Refused);
        Assert.Equal(50, first.Escrow);
        Assert.Equal([2L], second.Refused);
        Assert.Equal((100L, 150L), (second.RefundedAmount, second.Escrow));
        Assert.Empty(third.Charged);
        Assert.Equal([4L, 5, 6], third.Refused);
        Assert.Equal(150, await world.EscrowAsync(session.SessionId, Ct));
        Assert.Equal(2L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.banca_bullet WHERE session_id = {session.SessionId}"));
        Assert.Equal("1:2:200:2,2:0:0:1,3:0:0:3", await db.ScalarAsync<string>(
            $"SELECT string_agg(concat_ws(':', seq, shots, staked, refused), ',' ORDER BY seq) FROM game.banca_batch WHERE session_id = {session.SessionId}"));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task A_batch_whose_money_nets_to_nothing_is_written_without_a_ledger_transaction()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var desk = await world.DeskAsync(Ct);
        var (_, session) = await world.OpenAsync(Funds, desk.Id, 0, Ct);

        // A fire and its refund in one batch: the ledger's path finds nothing to move and gives way.
        var even = await world.WriteAsync(Batch(session, desk, 1, shots: [new(1, 100)], refunds: [1]), Ct);

        Assert.Equal((100L, 100L, Funds), (even.Staked, even.RefundedAmount, even.Escrow));
        Assert.Equal("3:1", await world.BulletAsync(session.SessionId, 1));
        Assert.Equal(1, await world.SessionAsync<int>(session.SessionId, "batch_seq"));
        Assert.Equal("100|100", await db.ScalarAsync<string>($"SELECT concat_ws('|', staked, refunded) FROM game.banca_session WHERE id = {session.SessionId}"));
        Assert.Equal(1L, await world.TransactionsAsync(session.SessionId));
        Assert.Equal(Funds, await world.EscrowAsync(session.SessionId, Ct));
        await AssertLedgerHoldsAsync(db);
    }

    [Theory]
    [InlineData(LedgerFaultPoint.AfterKeyClaimed)]
    [InlineData(LedgerFaultPoint.AfterPostingsResolved)]
    [InlineData(LedgerFaultPoint.AfterEntriesInserted)]
    [InlineData(LedgerFaultPoint.BeforeCommit)]
    public async Task A_batch_killed_anywhere_inside_applies_once(LedgerFaultPoint point)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var desk = await world.DeskAsync(Ct);
        var (_, session) = await world.OpenAsync(Funds, desk.Id, 0, Ct);
        await world.WriteAsync(Batch(session, desk, 1, shots: [new(1, 100), new(2, 100)]), Ct);
        var batch = Batch(session, desk, 2, shots: [new(3, 100)], hits: [new(1, 21, Ten, 10), new(2, 22, Small, 0)]);
        var terminated = false;
        var fault = new OneShotFault(point, async (connection, ct) => terminated = await Backends.TerminateAsync(db.Admin, connection.ProcessID, ct));
        db.Ledger.FaultInjector = fault.InjectAsync;

        // Whatever the attempt said, the seat sends the same batch again: the rows decide.
        _ = await Record.ExceptionAsync(() => world.Store.WriteAsync(batch, Ct));
        Assert.True(fault.Fired);
        Assert.True(terminated);
        db.Ledger.FaultInjector = null;
        var written = await world.WriteAsync(batch, Ct);

        Assert.Equal([3L], written.Charged);
        Assert.Equal(1_000, Assert.Single(written.Caught).Won);
        Assert.Equal([2L], written.Missed);
        Assert.Equal(Funds - 300 + 1_000, written.Escrow);
        Assert.Equal(Funds - 300 + 1_000, await world.EscrowAsync(session.SessionId, Ct));
        Assert.Equal(2, await world.SessionAsync<int>(session.SessionId, "batch_seq"));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.banca_kill WHERE desk_id = {desk.Id}"));
        Assert.Equal(3L, await world.TransactionsAsync(session.SessionId));
        await AssertLedgerHoldsAsync(db);
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Top-up and close
    // -----------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_top_up_brings_in_what_the_main_account_received()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var desk = await world.DeskAsync(Ct);
        var (player, session) = await world.OpenAsync(1_000, desk.Id, 0, Ct);

        Assert.Equal(new BanCaTopUp(0, 1_000), await world.Store.TopUpAsync(session.SessionId, Ct));
        await world.FundAsync(player, 5_000, Ct);
        Assert.Equal(new BanCaTopUp(5_000, 6_000), await world.Store.TopUpAsync(session.SessionId, Ct));

        Assert.Equal(0, await world.MainAsync(player, Ct));
        Assert.Equal(6_000, await world.EscrowAsync(session.SessionId, Ct));
        Assert.Equal("5000|1", await db.ScalarAsync<string>($"SELECT concat_ws('|', top_ups, top_up_count) FROM game.banca_session WHERE id = {session.SessionId}"));
        Assert.Equal(2L, await world.TransactionsAsync(session.SessionId));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task Closing_refunds_the_bullets_in_flight_and_pays_the_escrow_back_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var desk = await world.DeskAsync(Ct);
        var (player, session) = await world.OpenAsync(10_000, desk.Id, 0, Ct);
        await world.WriteAsync(Batch(session, desk, 1, shots: [new(1, 100), new(2, 100), new(3, 100)]), Ct);
        await world.WriteAsync(Batch(session, desk, 2, hits: [new(1, 31, Ten, 10)]), Ct);

        var closed = await world.Store.CloseAsync(session.SessionId, Ct);
        var again = await world.Store.CloseAsync(session.SessionId, Ct);
        var late = await world.Store.WriteAsync(Batch(session, desk, 4, shots: [new(9, 100)]), Ct);

        Assert.False(closed.ClosedBefore);
        Assert.Equal([2L, 3], closed.Refunded.Select(refund => refund.BulletId).Order());
        Assert.Equal(10_900, closed.CashedOut);
        Assert.Equal((true, 10_900L), (again.ClosedBefore, again.CashedOut));
        Assert.Equal(BanCaWriteFailure.Closed, late.Failure);
        Assert.Equal(10_900, await world.MainAsync(player, Ct));
        Assert.Equal(0, await world.EscrowAsync(session.SessionId, Ct));
        Assert.Equal(-900, await world.HouseAsync(Ct));
        Assert.Equal("2|3|200|10900", await db.ScalarAsync<string>($"SELECT concat_ws('|', status, batch_seq, refunded, cashed_out) FROM game.banca_session WHERE id = {session.SessionId}"));
        Assert.Equal("3:0:0:0:2:200", await db.ScalarAsync<string>(
            $"SELECT concat_ws(':', seq, shots, staked, hits, refunds, refunded) FROM game.banca_batch WHERE session_id = {session.SessionId} AND seq = 3"));
        Assert.Null(await world.Store.FindOpenAsync(player.Id, Ct));
        Assert.Equal(4L, await world.TransactionsAsync(session.SessionId));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task A_session_holding_nothing_closes_without_a_ledger_transaction()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var desk = await world.DeskAsync(Ct);
        var (player, session) = await world.OpenAsync(LeastBet, desk.Id, 0, Ct);
        await world.WriteAsync(Batch(session, desk, 1, shots: [new(1, LeastBet)]), Ct);
        await world.WriteAsync(Batch(session, desk, 2, hits: [new(1, 41, Small, 0)]), Ct);

        var closed = await world.Store.CloseAsync(session.SessionId, Ct);

        Assert.Equal((0L, false), (closed.CashedOut, closed.ClosedBefore));
        Assert.Empty(closed.Refunded);
        Assert.Equal("2|2|0", await db.ScalarAsync<string>($"SELECT concat_ws('|', status, batch_seq, cashed_out) FROM game.banca_session WHERE id = {session.SessionId}"));
        Assert.Equal(0, await world.MainAsync(player, Ct));
        Assert.Equal(2L, await world.TransactionsAsync(session.SessionId));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task Four_closers_at_once_pay_back_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var desk = await world.DeskAsync(Ct);
        var (player, session) = await world.OpenAsync(Funds, desk.Id, 0, Ct);
        await world.WriteAsync(Batch(session, desk, 1, shots: [new(1, 100)]), Ct);

        var closes = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => world.Store.CloseAsync(session.SessionId, Ct), Ct)));

        Assert.Single(closes, close => !close.ClosedBefore);
        Assert.All(closes, close => Assert.Equal(Funds, close.CashedOut));
        Assert.Equal(Funds, await world.MainAsync(player, Ct));
        Assert.Equal(0, await world.EscrowAsync(session.SessionId, Ct));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task A_batch_racing_a_close_lands_before_it_or_not_at_all()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var desk = await world.DeskAsync(Ct);
        var outcomes = new HashSet<bool>();

        for (var round = 0; round < 12; round++)
        {
            var (player, session) = await world.OpenAsync(10_000, desk.Id, 0, Ct);
            await world.WriteAsync(Batch(session, desk, 1, shots: [new(1, 100)]), Ct);

            var write = Task.Run(() => world.Store.WriteAsync(Batch(session, desk, 2, hits: [new(1, 100 + round, Ten, 10)]), Ct), Ct);
            var close = Task.Run(() => world.Store.CloseAsync(session.SessionId, Ct), Ct);
            var (written, closed) = (await write, await close);

            // Before the close: the catch is paid and the close pays it back. After: the close refunded the bullet first.
            var caughtFirst = written.Written is { Caught.Count: 1 };
            outcomes.Add(caughtFirst);
            Assert.Equal(caughtFirst ? 10_900 : 10_000, closed.CashedOut);
            Assert.Equal(caughtFirst ? BanCaWriteFailure.None : BanCaWriteFailure.Closed, written.Failure);
            Assert.Equal(closed.CashedOut, await world.MainAsync(player, Ct));
            Assert.Equal(0, await world.EscrowAsync(session.SessionId, Ct));
        }

        Assert.NotEmpty(outcomes);
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task A_seat_held_by_nobody_is_found_by_the_sweep()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var desk = await world.DeskAsync(Ct);
        var (_, session) = await world.OpenAsync(Funds, desk.Id, 0, Ct);

        Assert.DoesNotContain(session.SessionId, await world.Store.ReadAbandonedAsync(100, Ct));
        Assert.True(await world.Store.HoldAsync(session.SessionId, TimeSpan.FromMilliseconds(1), Ct));
        await Task.Delay(TimeSpan.FromMilliseconds(50), Ct);
        Assert.Contains(session.SessionId, await world.Store.ReadAbandonedAsync(100, Ct));
        Assert.True(await world.Store.HoldAsync(session.SessionId, Held, Ct));
        Assert.DoesNotContain(session.SessionId, await world.Store.ReadAbandonedAsync(100, Ct));

        await world.Store.CloseAsync(session.SessionId, Ct);
        Assert.False(await world.Store.HoldAsync(session.SessionId, Held, Ct));
    }

    // -----------------------------------------------------------------------------------------------------------------
    // What the rows refuse whatever the code does
    // -----------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_rows_refuse_what_the_code_must_never_do()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var desk = await world.DeskAsync(Ct);
        var other = await world.DeskAsync(Ct);
        var (_, session) = await world.OpenAsync(Funds, desk.Id, 0, Ct);
        await world.WriteAsync(Batch(session, desk, 1, shots: [new(1, 100), new(2, 100)]), Ct);
        await world.WriteAsync(Batch(session, desk, 2, hits: [new(1, 51, Ten, 10)]), Ct);
        var id = session.SessionId;

        foreach (var write in new[]
        {
            $"UPDATE game.banca_session SET batch_seq = batch_seq + 2 WHERE id = {id}",
            $"UPDATE game.banca_session SET won = won + 1 WHERE id = {id}",
            $"UPDATE game.banca_session SET batch_seq = batch_seq + 1, staked = staked - 1 WHERE id = {id}",
            $"UPDATE game.banca_session SET top_up_count = top_up_count + 1 WHERE id = {id}",
            $"UPDATE game.banca_session SET status = 2, closed_at = now(), cashed_out = 1 WHERE id = {id}",
            $"UPDATE game.banca_bullet SET outcome = 3, resolved_seq = 3 WHERE session_id = {id} AND bullet_id = 1",
            $"INSERT INTO game.banca_kill (desk_id, fish_id, session_id, bullet_id, seq, fish_kind, bet, multiplier, won) VALUES ({desk.Id}, 52, {id}, 2, 3, 8, 100, 10, 1001)",
            $"INSERT INTO game.banca_bullet (session_id, bullet_id, bet, fired_seq) VALUES ({id}, 3, {CatchOdds.MostBet + 1}, 3)",
        })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => world.ExecuteAsAppAsync(write));
            Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState);
        }

        // What a row was opened or fired with never changes — not even for the owner, whom no column right stops.
        foreach (var write in new[]
        {
            $"UPDATE game.banca_session SET buy_in = buy_in + 1 WHERE id = {id}",
            $"UPDATE game.banca_session SET ticket_hash = sha256('other'::bytea) WHERE id = {id}",
            $"UPDATE game.banca_bullet SET bet = 200 WHERE session_id = {id} AND bullet_id = 2",
            $"UPDATE game.banca_desk SET seed = seed + 1 WHERE id = {desk.Id}",
        })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => db.ScalarAsync<object>(write));
            Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState);
        }

        // A fish caught twice; a catch at another bet than its bullet's, or at another desk than its session's.
        var twice = await Assert.ThrowsAsync<PostgresException>(() => world.ExecuteAsAppAsync(
            $"INSERT INTO game.banca_kill (desk_id, fish_id, session_id, bullet_id, seq, fish_kind, bet, multiplier, won) VALUES ({desk.Id}, 51, {id}, 2, 3, 8, 100, 10, 1000)"));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, twice.SqlState);
        foreach (var write in new[]
        {
            $"INSERT INTO game.banca_kill (desk_id, fish_id, session_id, bullet_id, seq, fish_kind, bet, multiplier, won) VALUES ({desk.Id}, 53, {id}, 2, 3, 8, 200, 10, 2000)",
            $"INSERT INTO game.banca_kill (desk_id, fish_id, session_id, bullet_id, seq, fish_kind, bet, multiplier, won) VALUES ({other.Id}, 54, {id}, 2, 3, 8, 100, 10, 1000)",
        })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => world.ExecuteAsAppAsync(write));
            Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, refused.SqlState);
        }

        // Nothing is deleted, a bet or a batch is never rewritten: the runtime role has no such right.
        foreach (var write in new[]
        {
            $"DELETE FROM game.banca_kill WHERE session_id = {id}",
            $"DELETE FROM game.banca_bullet WHERE session_id = {id}",
            $"DELETE FROM game.banca_batch WHERE session_id = {id}",
            $"DELETE FROM game.banca_session WHERE id = {id}",
            $"UPDATE game.banca_session SET buy_in = buy_in + 1 WHERE id = {id}",
            $"UPDATE game.banca_bullet SET bet = 200 WHERE session_id = {id}",
            $"UPDATE game.banca_batch SET won = 0 WHERE session_id = {id}",
            $"UPDATE game.banca_room SET rtp_bp = 10000",
        })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => world.ExecuteAsAppAsync(write));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
        }

        // The session paid back by its sums: the close still works after every refusal.
        var closed = await world.Store.CloseAsync(id, Ct);
        Assert.Equal(Funds - 200 + 1_000 + 100, closed.CashedOut);
        var after = await Assert.ThrowsAsync<PostgresException>(() => world.ExecuteAsAppAsync($"UPDATE game.banca_session SET held_until = now() WHERE id = {id}"));
        Assert.Equal(PostgresErrorCodes.CheckViolation, after.SqlState);
        await AssertLedgerHoldsAsync(db);
    }
}
