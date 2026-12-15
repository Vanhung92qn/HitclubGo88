using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Identity;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Rooms;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Correctness;
using Platform.Protocol.Poker;
using Platform.Protocol.Tables;
using static Platform.GameHost.Tests.Poker.PokerKit;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// The booking on the generation-B wire (docs/cong/go88/HOP-DONG-BAN-CHOI.md §2.7): a game that buys in — Poker 6 here — books a place
/// before it joins, from quick play's ri and from a row of the table list alike (BaseScene.ts:393-416, :450; TableCellRoomBinhThuong.ts:59):
/// <c>[6,"Simms","channelPlugin",{cmd:315,rid}]</c>, answered with the table and its bounds or with words; <c>{cmd:316,rid}</c> gives the
/// place back unanswered (AloneBookRoomView.ts:141-146). Sunwin's own handlers, the same lines (ZoneCommands.LobbyCommands). A game whose
/// switch is closed books no place and seats nobody new on either wire (§2.10; the root lead's package A).
/// </summary>
public sealed partial class GenerationBTablesOnPostgresTests
{
    [Fact]
    public async Task Poker_books_a_place_from_quick_plays_pool_joins_the_booked_table_buying_the_least_and_a_booking_given_back_frees_its_place()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var host = new GenerationBSlice(db, slot: 1);
        await host.ServeAsync(PokerWire.GameId);
        var coins = await CoinsAsync(db);
        var (a, b) = (await host.SignUpAsync("genbbook01", "genbbookshow1"), await host.SignUpAsync("genbbook02", "genbbookshow2"));
        var (ca, _) = await host.CardAsync(a);
        var (cb, _) = await host.CardAsync(b);

        // Quick play's ri, then the page's booking of its pool: the table found or opened, its stake and bounds, the booking's time.
        await ca.SendAsync(Lobby(TableWire.QuickPlay, PokerGid));
        var pool = (long)((JsonObject)(await ca.NextAsync(TableWire.QuickPlay))["ri"]!)["rid"]!;
        await ca.SendAsync(Booking(TableWire.BookRoom, pool));
        var booked = await ca.NextAsync(TableWire.BookRoom);
        var tableId = (long)booked["rid"]!;
        Assert.True(tableId is > 0 and < TableWire.FirstPoolNumber, booked.ToJsonString());
        Assert.Equal(
            $$"""{"cmd":315,"tfb":{{Milliseconds(TablePolicy.Default.Booking)}},"rid":{{tableId}},"b":{{PokerStake}},"MMBI":{{200 * PokerStake}},"mMBI":{{40 * PokerStake}},"sid":1,"hpwd":false}""",
            booked.ToJsonString());
        await host.SettleAsync(tableId, ca);
        Assert.Equal([a.PlayerId], Glance(host, tableId).Reserved);

        // The page's join of the booked table, buying the least (joinRoomAndBuyIn(rid, sid, pwd, mMBI), GamePlayManager.ts:378-386): the
        // place taken, a waiting table's 202, its 699 — on the ledger, once.
        Assert.Equal(tableId, await JoinBuyingAsync(host, ca, tableId, 40 * PokerStake));
        Assert.Equal(1L, (long)ca.Of(TableWire.Snapshot)[0]["gS"]!);
        Assert.Equal([(ca.Uid, 40 * PokerStake)], BoughtIn(ca));
        Assert.Equal((Grant - 40 * PokerStake, 40 * PokerStake), await host.MoneyAsync(a));
        Assert.Equal([a.PlayerId], Glance(host, tableId).Seated);
        Assert.Empty(Glance(host, tableId).Reserved);

        // A second page books the same pool — the same table, a place kept — and closes its popup: 316, unanswered, the place free again.
        await cb.SendAsync(Booking(TableWire.BookRoom, pool));
        Assert.Equal(tableId, (long)(await cb.NextAsync(TableWire.BookRoom))["rid"]!);
        await host.SettleAsync(tableId, cb);
        Assert.Equal([b.PlayerId], Glance(host, tableId).Reserved);
        Assert.Equal(3, Glance(host, tableId).Free);
        var seen = cb.Seen.Count;
        await cb.SendAsync(Booking(TableWire.CancelBooking, tableId));
        await host.SettleAsync(tableId, cb);
        Assert.Equal((0, 4), (Glance(host, tableId).Reserved.Length, Glance(host, tableId).Free));
        Assert.DoesNotContain(cb.Seen.Skip(seen), frame => RoomClient.CommandOf(frame) is TableWire.BookRoom or TableWire.CancelBooking or TableWire.Error);
        Assert.Equal((Grant, 0L), await host.MoneyAsync(b));

        Assert.Equal(coins, await CoinsAsync(db));
        Assert.Empty(host.Logs.Errors);
        await LedgerProbe.AssertReconciledAsync(db, (await LedgerProbe.SnapshotAsync(db, Ct)).Transactions, Ct);
    }

    /// <summary>
    /// Poker's switch as it comes in, closed (on both portals until the owner opens it), and read so by the host: a booking of a pool and a
    /// join of a pool — a page that names a pool of a closed game: a crafted frame, a row of an old list; 307 itself is refused — are refused
    /// with the closed game's words, 315 with its error frame and the join with its own refusal, before anything is read, kept or written: no
    /// table opened, no place kept, no seat, no ledger row (the root lead's package A, 2026-12-15; Sunwin's wire, the same handlers:
    /// <see cref="A_closed_poker_on_sunwins_wire_books_no_place_and_seats_nobody_from_its_pool"/>).
    /// </summary>
    [Fact]
    public async Task A_closed_poker_books_no_place_and_seats_nobody_from_its_pool_with_the_closed_games_words_and_nothing_opened_kept_or_written()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var host = new GenerationBSlice(db, slot: 1);
        await host.ServeAsync(PokerWire.GameId, open: false);
        var player = await host.SignUpAsync("genbbook03", "genbbookshow3");
        var (client, _) = await host.CardAsync(player);
        await AssertClosedPokerRefusedAsync(db, host, client, player);
    }

    /// <summary>Sunwin's wire, both encodings: the same booking and join of a pool of a closed Poker, the same words, nothing written.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_closed_poker_on_sunwins_wire_books_no_place_and_seats_nobody_from_its_pool(bool json)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var sunwin = new GenerationBSlice(db, slot: 1, portal: null);
        await sunwin.ServeAsync(PokerWire.GameId, open: false);
        var player = await sunwin.SignUpAsync(json ? "sunbook01" : "sunbook02", json ? "sunbookshow1" : "sunbookshow2");
        using var client = await sunwin.SunwinAsync(player, slot: 1, json);
        await AssertClosedPokerRefusedAsync(db, sunwin, client, player);
    }

    /// <summary>
    /// The switch closes under a round of Poker in play (package A, condition 6: a seat already taken keeps today's ways). The round is
    /// played out and settles on the ledger; the seated player's booking of its own table answers as before. Nobody new books or sits: a
    /// third player's booking of that table and of its pool, and its join of the pool, read the closed game's words — and no other round
    /// is dealt.
    /// </summary>
    [Fact]
    public async Task Poker_closed_under_a_round_in_play_plays_it_out_while_nobody_new_books_or_sits_and_the_seated_player_books_its_own_table_as_before()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var host = new GenerationBSlice(db, slot: 1);

        // One round's cards and no more: a second deal would find none, a fault the logs would show.
        host.PokerDealing.Plan([H("3♠ 8♦"), H("K♠ K♥")], H("2♣ 7♦ 9♠ J♥ 4♣"), button: 0);
        await host.ServeAsync(PokerWire.GameId);
        var coins = await CoinsAsync(db);
        var (a, b, late) =(await host.SignUpAsync("genbbook05", "genbbookshow5"), await host.SignUpAsync("genbbook06", "genbbookshow6"),
            await host.SignUpAsync("genbbook07", "genbbookshow7"));
        var (ca, _) = await host.CardAsync(a);
        var (cb, _) = await host.CardAsync(b);
        var (cl, _) = await host.CardAsync(late);
        await ca.SendAsync(Lobby(TableWire.QuickPlay, PokerGid));
        var pool = (long)((JsonObject)(await ca.NextAsync(TableWire.QuickPlay))["ri"]!)["rid"]!;
        var tableId = await JoinBuyingAsync(host, ca, pool, 40 * PokerStake);
        Assert.Equal(tableId, await JoinBuyingAsync(host, cb, pool, 40 * PokerStake));
        RoomClient[] seats = [ca, cb];
        await host.PastQuietAsync();
        foreach (var seat in seats)
        {
            await seat.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
            await host.SettleAsync(tableId, seats);
        }

        await UntilToldAsync(host, tableId, seats, cb, PokerWire.Deal);
        var round = await db.ScalarAsync<long>($"SELECT id FROM game.card_round WHERE table_id = {tableId}");

        // The operator closes Poker; the host reads it closed.
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync((short)PokerWire.GameId, open: false, "the operator", null, Ct));
        await host.ReadSwitchAsync(PokerWire.GameId, open: false);
        var rows = await LedgerRowsAsync(db);

        // Nobody new: the table's own id and its pool, booked; the pool, joined.
        await host.StepAsync(TimeSpan.FromSeconds(1));
        await cl.SendAsync(Booking(TableWire.BookRoom, tableId));
        Assert.Equal(TableFrames.Error(TableWords.GameClosed).ToJsonString(), (await cl.NextAsync()).ToJsonString());
        await host.StepAsync(TimeSpan.FromSeconds(1));
        await cl.SendAsync(Booking(TableWire.BookRoom, pool));
        Assert.Equal(TableFrames.Error(TableWords.GameClosed).ToJsonString(), (await cl.NextAsync()).ToJsonString());
        await cl.SendAsync([3, TableWire.Zone, pool, "", null, new JsonObject { ["m"] = 40 * PokerStake }]);
        Assert.Equal(TableFrames.JoinRefused(TableWords.GameClosed).ToJsonString(), (await cl.NextAsync()).ToJsonString());
        Assert.Equal([a.PlayerId, b.PlayerId], Glance(host, tableId).Seated.Order());
        Assert.Empty(Glance(host, tableId).Reserved);
        Assert.Equal(rows, await LedgerRowsAsync(db));
        Assert.Equal((Grant, 0L), await host.MoneyAsync(late));

        // The seated player's booking of its own table: "booked" as it is, nothing kept.
        await host.StepAsync(TimeSpan.FromSeconds(1));
        await ca.SendAsync(Booking(TableWire.BookRoom, tableId));
        Assert.Equal(tableId, (long)(await ca.NextAsync(TableWire.BookRoom))["rid"]!);
        Assert.Empty(Glance(host, tableId).Reserved);

        // The round is played out: the seat that acts first folds, the other takes the blinds — settled on the ledger.
        var first = (string)ca.Of(PokerWire.Deal)[0]["tP"]!["uid"]!;
        await SayAsync(host, tableId, seats, first == ca.Uid ? ca : cb, PokerWire.Fold);
        await UntilToldAsync(host, tableId, seats, ca, PokerWire.Finish);
        await GenerationBSlice.UntilAsync(
            async () => await db.ScalarAsync<short>($"SELECT status FROM game.card_round WHERE id = {round}") == (short)CardRoundStatus.Settled,
            "The round was never settled.");

        // No other round: the result phase and a countdown's time later, still one round of the table, no other deal.
        for (var second = 0; second < 30; second++)
        {
            await BeatAsync(host, tableId, seats);
        }

        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.card_round WHERE table_id = {tableId}"));
        Assert.Single(ca.Of(PokerWire.Deal));
        Assert.Equal(coins, await CoinsAsync(db));
        Assert.Empty(host.Logs.Errors);
        await LedgerProbe.AssertReconciledAsync(db, (await LedgerProbe.SnapshotAsync(db, Ct)).Transactions, Ct);
    }

    /// <summary>A person the admin banned from Poker (part B2, gate G2) books nothing: the ban's words, as on Sunwin's wire, no place kept.</summary>
    [Fact]
    public async Task A_person_banned_from_poker_books_no_place_and_reads_the_bans_words()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var host = new GenerationBSlice(db, slot: 1);
        await host.ServeAsync(PokerWire.GameId);
        var player = await host.SignUpAsync("genbbook04", "genbbookshow4");
        var (client, _) = await host.CardAsync(player);
        await client.SendAsync(Lobby(TableWire.QuickPlay, PokerGid));
        var pool = (long)((JsonObject)(await client.NextAsync(TableWire.QuickPlay))["ri"]!)["rid"]!;
        await db.ScalarAsync<object>(
            $"INSERT INTO identity.player_restriction (player_id, what, game_id, until, reason, set_by) VALUES ({player.PlayerId}, 2, {PokerWire.GameId}, NULL, 'kiểm tra', 1)");
        await host.Services.GetRequiredService<Platform.GameHost.Realtime.PlayerRestrictions>().ReadAsync(Ct);
        var rows = await LedgerRowsAsync(db);

        await client.SendAsync(Booking(TableWire.BookRoom, pool));

        Assert.Equal(TableFrames.Error(IdentityMessages.GameBanned).ToJsonString(), (await client.NextAsync()).ToJsonString());
        Assert.DoesNotContain(Tables(host).Serving!.Directory.Look(), table => table.Glance.Holds(player.PlayerId));
        Assert.Equal(rows, await LedgerRowsAsync(db));
        Assert.Equal((Grant, 0L), await host.MoneyAsync(player));
    }

    /// <summary>
    /// A booking (315) and a join (<c>[3,…,{m}]</c>) of a pool of Poker whose switch the host read closed: each refused with the closed
    /// game's words — 315 with its error frame, the join with its own refusal — and nothing opened, kept or written.
    /// </summary>
    private static async Task AssertClosedPokerRefusedAsync(Platform.Ledger.Tests.Infrastructure.TestDatabase db, GenerationBSlice host, RoomClient client, SignedIn player)
    {
        var rows = await LedgerRowsAsync(db);
        var pool = new PoolNumber(PokerWire.GameId, StakeIndex: 0, Seats: 5, CreateNew: false).Encode();

        await client.SendAsync(Booking(TableWire.BookRoom, pool));
        Assert.Equal(TableFrames.Error(TableWords.GameClosed).ToJsonString(), (await client.NextAsync()).ToJsonString());
        await client.SendAsync([3, TableWire.Zone, pool, "", null, new JsonObject { ["m"] = 40 * PokerStake }]);
        Assert.Equal(TableFrames.JoinRefused(TableWords.GameClosed).ToJsonString(), (await client.NextAsync()).ToJsonString());

        Assert.Empty(Tables(host).Serving!.Directory.Look());
        Assert.Equal(
            (0L, 0L, 0L),
            (await db.ScalarAsync<long>("SELECT count(*) FROM game.card_table"), await db.ScalarAsync<long>("SELECT count(*) FROM game.card_seat"),
                await db.ScalarAsync<long>("SELECT count(*) FROM game.card_round")));
        Assert.Equal(rows, await LedgerRowsAsync(db));
        Assert.Equal((Grant, 0L), await host.MoneyAsync(player));
        Assert.Empty(host.Logs.Errors);
    }

    /// <summary>A BOOK_ROOM (315) or a CANCEL_BOOKING_ROOM (316) as the page sends it (GamePlayManager.ts:44-92; AloneBookRoomView.ts:141-146).</summary>
    private static JsonArray Booking(long command, long roomId) =>
        [6, TableWire.Zone, "channelPlugin", new JsonObject { ["cmd"] = command, ["rid"] = roomId }];

    private static TableHost Tables(GenerationBSlice host) => host.Services.GetRequiredService<TableHost>();

    /// <summary>The table as its actor last showed it: who sits, whose place is kept, how many are free.</summary>
    private static TableGlance Glance(GenerationBSlice host, long tableId) =>
        Tables(host).Serving!.Directory.Look().Single(table => table.TableId == tableId).Glance;

    private static string Milliseconds(TimeSpan span) => ((long)span.TotalMilliseconds).ToString(CultureInfo.InvariantCulture);
}
