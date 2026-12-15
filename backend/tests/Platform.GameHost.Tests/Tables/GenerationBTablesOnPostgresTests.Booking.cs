using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Identity;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Rooms;
using Platform.Ledger.Tests.Correctness;
using Platform.Protocol.Poker;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// The booking on the generation-B wire (docs/cong/go88/HOP-DONG-BAN-CHOI.md §2.7): a game that buys in — Poker 6 here — books a place
/// before it joins, from quick play's ri and from a row of the table list alike (BaseScene.ts:393-416, :450; TableCellRoomBinhThuong.ts:59):
/// <c>[6,"Simms","channelPlugin",{cmd:315,rid}]</c>, answered with the table and its bounds or with words; <c>{cmd:316,rid}</c> gives the
/// place back unanswered (AloneBookRoomView.ts:141-146). Sunwin's own handlers, the same lines (ZoneCommands.LobbyCommands).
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
    /// Poker's switch as it comes in, closed (on both portals until the owner opens it). The booking reads no switch — as on Sunwin's wire,
    /// the same handler; the join of a pool reads none either — so a page that names a pool of a closed game (a crafted frame, a row of an
    /// old list: 307 itself is refused) is booked and seated at an empty table. The money is where the switch is read: the join's chips are
    /// refused with the closed game's words, nothing is written to the ledger, no round is opened (lead's choice B for P2, 2026-12-15; the
    /// gate at 315 and the join on both wires is a package of its own).
    /// </summary>
    [Fact]
    public async Task A_booking_of_poker_while_its_switch_is_closed_seats_nobody_with_money_the_joins_chips_refused_with_its_words_and_nothing_written()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var host = new GenerationBSlice(db, slot: 1);
        await host.ServeAsync(PokerWire.GameId, open: false);
        var player = await host.SignUpAsync("genbbook03", "genbbookshow3");
        var (client, _) = await host.CardAsync(player);
        var rows = await LedgerRowsAsync(db);

        await client.SendAsync(Booking(TableWire.BookRoom, new PoolNumber(PokerWire.GameId, StakeIndex: 0, Seats: 5, CreateNew: false).Encode()));
        var booked = await client.NextAsync(TableWire.BookRoom);
        var tableId = (long)booked["rid"]!;
        Assert.Equal(tableId, await JoinBuyingAsync(host, client, tableId, (long)booked["mMBI"]!));

        Assert.Equal([TableWords.GameClosed], Told(client));
        Assert.Equal(TableFrames.Error(TableWords.GameClosed).ToJsonString(), client.Seen.Single(frame => RoomClient.CommandOf(frame) == TableWire.Error).ToJsonString());
        Assert.Empty(BoughtIn(client));
        Assert.Equal(rows, await LedgerRowsAsync(db));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.card_round"));
        Assert.Equal((Grant, 0L), await host.MoneyAsync(player));
        Assert.Empty(host.Logs.Errors);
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

    /// <summary>A BOOK_ROOM (315) or a CANCEL_BOOKING_ROOM (316) as the page sends it (GamePlayManager.ts:44-92; AloneBookRoomView.ts:141-146).</summary>
    private static JsonArray Booking(long command, long roomId) =>
        [6, TableWire.Zone, "channelPlugin", new JsonObject { ["cmd"] = command, ["rid"] = roomId }];

    private static TableHost Tables(GenerationBSlice host) => host.Services.GetRequiredService<TableHost>();

    /// <summary>The table as its actor last showed it: who sits, whose place is kept, how many are free.</summary>
    private static TableGlance Glance(GenerationBSlice host, long tableId) =>
        Tables(host).Serving!.Directory.Look().Single(table => table.TableId == tableId).Glance;

    private static string Milliseconds(TimeSpan span) => ((long)span.TotalMilliseconds).ToString(CultureInfo.InvariantCulture);
}
