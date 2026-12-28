using System.Globalization;
using System.Text.Json.Nodes;
using Platform.Core.Identity;
using Platform.GameHost.Games.Poker;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Rooms;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Correctness;
using Platform.Protocol.Poker;
using Platform.Protocol.Tables;
using static Platform.GameHost.Tests.Poker.PokerKit;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// Poker on the generation-B wire (docs/cong/go88/HOP-DONG-POKER.md; the rules are Sunwin's, docs/cong/SO-LUAT-NHOM-A.md §15): the client's
/// gid 6, the canonical 6, on the real Hitclub host over PostgreSQL. Three seats buy their chips as they join (<c>[3,"Simms",rid,"",null,{m}]</c>),
/// unevenly; a round is dealt, raised, called to the flop; a raise above the most a seat may raise is refused with nothing written and the turn
/// kept; two seats go all in on the flop and the board runs out to a showdown with a side pot — each 753 of the run-out naming nobody to act
/// (<c>{uid:""}</c>), the later ones no move either, the 752 no last move, its pots counted from 1, each row saying whether it won (<c>iw</c>).
/// A seat comes back on a new socket mid-round and a player sits down to watch: no socket reads a card it may not see. Every coin is where it was,
/// every 752 row says what the database holds, and the ledger reconciles.
/// </summary>
public sealed partial class GenerationBTablesOnPostgresTests
{
    private const int PokerGid = 6;

    /// <summary>The stake quick play picks with the signup grant: the highest whose least buy-in, 40 stakes, the grant covers.</summary>
    private const long PokerStake = 200_000;

    // Uneven stacks: the short seat is all in for less, and the pot splits into a main pot and a side pot.
    private const long LongStack = 10_000_000;
    private const long MiddleStack = 9_000_000;
    private const long ShortStack = 8_000_000;

    [Fact]
    public async Task A_round_of_poker_bought_into_at_the_join_runs_out_to_a_showdown_with_a_side_pot_on_the_generation_b_wire_and_settles_on_the_ledger_as_6()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var host = new GenerationBSlice(db, slot: 1);

        // Seats 0, 1, 2: high card, two kings, two aces; the button on seat 0 — 3♠ 8♦ is the button, K♠ K♥ the small blind, A♠ A♥ the big.
        int[][] holes = [H("3♠ 8♦"), H("K♠ K♥"), H("A♠ A♥")];
        var board = H("2♣ 7♦ 9♠ J♥ 4♣");
        host.PokerDealing.Plan(holes, board, button: 0);
        await host.ServeAsync(PokerWire.GameId);
        var coins = await CoinsAsync(db);
        var players = new[]
        {
            await host.SignUpAsync("genbpok01", "genbpokshow1"), await host.SignUpAsync("genbpok02", "genbpokshow2"), await host.SignUpAsync("genbpok03", "genbpokshow3"),
            await host.SignUpAsync("genbpok04", "genbpokshow4"), await host.SignUpAsync("genbpok05", "genbpokshow5"),
        };
        var (a, b, c, watcher, late) = (players[0], players[1], players[2], players[3], players[4]);
        var (ca, _) = await host.CardAsync(a);
        var (cb, _) = await host.CardAsync(b);
        var (cc, _) = await host.CardAsync(c);
        var (ua, ub, uc) = (ca.Uid, cb.Uid, cc.Uid);

        // 307 under gid 6: the highest stake whose 40 stakes the grant covers, at the first size; the row is 6 — the same game as Sunwin's.
        await ca.SendAsync(Lobby(TableWire.QuickPlay, PokerGid));
        var ticket = (JsonObject)(await ca.NextAsync(TableWire.QuickPlay))["ri"]!;
        Assert.Equal(((long)PokerGid, PokerStake, 5L), ((long)ticket["gid"]!, (long)ticket["b"]!, (long)ticket["Mu"]!));
        var pool = (long)ticket["rid"]!;

        // Each buys as it joins: the 202 of a waiting table (gS 1, no board), then its 699 — on the ledger, once.
        var tableId = await JoinBuyingAsync(host, ca, pool, LongStack);
        Assert.Equal(tableId, await JoinBuyingAsync(host, cb, pool, MiddleStack));
        Assert.Equal(tableId, await JoinBuyingAsync(host, cc, pool, ShortStack));
        Assert.Equal(
            [(0L, LongStack), (Grant - MiddleStack, MiddleStack), (Grant - ShortStack, ShortStack)],
            [await host.MoneyAsync(a), await host.MoneyAsync(b), await host.MoneyAsync(c)]);
        Assert.Equal(3, await db.ScalarAsync<long>(BuyIns));
        Assert.Equal((short)PokerWire.GameId, await db.ScalarAsync<short>($"SELECT game_id FROM game.card_table WHERE id = {tableId}"));
        Assert.Equal(
            "0,1,2",
            await db.ScalarAsync<string>(
                $"SELECT string_agg(seat::text, ',' ORDER BY player_id) FROM game.card_seat WHERE table_id = {tableId} AND left_at IS NULL"));
        var joined = ca.Of(TableWire.Snapshot)[0];
        Assert.Equal((1L, 40 * PokerStake, 200 * PokerStake), ((long)joined["gS"]!, (long)joined["mMBI"]!, (long)joined["MMBI"]!));
        Assert.Null(joined["cmc"]);
        Assert.Equal($$"""{"As":{},"pi":false,"a":"{{Face((string)joined["ps"]![0]!["uid"]!)}}"}""", Picked(joined["ps"]![0]!.AsObject(), "As", "pi", "a"));

        // Ready, the countdown (754), the deal: to each its own two cards; the button acts first, three-handed.
        RoomClient[] seats = [ca, cb, cc];
        await host.PastQuietAsync();
        foreach (var seat in seats)
        {
            await seat.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
            await host.SettleAsync(tableId, seats);
        }

        Assert.Equal(15_000L, (long)ca.Of(PokerWire.BettingCountdown)[^1]["T"]!);
        await UntilToldAsync(host, tableId, seats, cc, PokerWire.Deal);
        var round = await db.ScalarAsync<long>($"SELECT id FROM game.card_round WHERE table_id = {tableId}");
        Assert.Equal(
            ((short)PokerWire.GameId, (short)CardMoneyModel.TableStack),
            (await db.ScalarAsync<short>($"SELECT game_id FROM game.card_round WHERE id = {round}"), await db.ScalarAsync<short>($"SELECT money_model FROM game.card_round WHERE id = {round}")));
        for (var i = 0; i < seats.Length; i++)
        {
            Assert.Equal(
                $$$"""{"cmd":750,"cs":{{{Shown(holes[i])}}},"lpi":["{{{ua}}}","{{{ub}}}","{{{uc}}}"],"tP":{"uid":"{{{ua}}}"},"D":"{{{ua}}}","sb":{"uid":"{{{ub}}}"},"bb":{"uid":"{{{uc}}}"}}""",
                Assert.Single(seats[i].Of(PokerWire.Deal)).ToJsonString());
        }

        // Preflop: the button raises 400,000 above the big blind, both blinds call — the flop, its one pot numbered 1.
        await SayAsync(host, tableId, seats, ca, PokerWire.Raise, PokerStake * 2);
        await SayAsync(host, tableId, seats, cb, PokerWire.Call);
        await SayAsync(host, tableId, seats, cc, PokerWire.Call);
        var flop = Assert.Single(ca.Of(PokerWire.NewStreet));
        Assert.Equal(
            $$"""{"cmd":753,"fP":{"uid":"{{uc}}","pS":2,"cb":800000,"m":7200000},"tP":{"uid":"{{ub}}"},"cmc":{{Shown(board[..3])}},"pots":[{"id":1,"m":2400000}],"mb":0}""",
            flop.ToJsonString());

        // A player sits down to watch: its 202 shows the round as everybody sees it — the flop, the marks, the pot from 1 — and no card on any row.
        var (cw, _) = await host.CardAsync(watcher);
        Assert.Equal(tableId, await JoinAsync(cw, pool));
        RoomClient[] everybody = [ca, cb, cc, cw];
        var watching = Assert.Single(cw.Of(TableWire.Snapshot));
        Assert.Equal((4L, false, ua, $"[{{\"id\":1,\"m\":2400000}}]"), ((long)watching["gS"]!, watching.ContainsKey("re"), (string)watching["D"]!, watching["pots"]!.ToJsonString()));
        Assert.Equal(Shown(board[..3]), watching["cmc"]!.ToJsonString());
        Assert.All(watching["ps"]!.AsArray(), row => Assert.False(row!.AsObject().ContainsKey("cs")));
        Assert.All(watching["ps"]!.AsArray(), row => Assert.Equal(Face((string)row!["uid"]!), (string)row["a"]!));
        Assert.Equal(
            [true, true, true, false],
            watching["ps"]!.AsArray().OrderBy(row => (long)row!["sit"]!).Select(row => (bool)row!["pi"]!));
        await host.PastQuietAsync();

        // The flop: the small blind checks; the short stack raises above the most it may (its 7,200,000 chips): refused, to its socket
        // alone, nothing written, the turn still its own (docs/cong/go88/HOP-DONG-POKER.md §11.4).
        await SayAsync(host, tableId, everybody, cb, PokerWire.Check);
        var told = everybody.Select(socket => socket.Seen.Count).ToArray();
        var written = await LedgerRowsAsync(db);
        await SayAsync(host, tableId, everybody, cc, PokerWire.Raise, 7_200_001);
        Assert.Equal(TableFrames.Error(PokerWords.BadRaise).ToJsonString(), Assert.Single(cc.Seen.Skip(told[2])).ToJsonString());
        Assert.Equal([told[0], told[1], told[3]], new[] { ca, cb, cw }.Select(socket => socket.Seen.Count));
        Assert.Equal(written, await LedgerRowsAsync(db));
        Assert.Equal((short)CardRoundStatus.Playing, await db.ScalarAsync<short>($"SELECT status FROM game.card_round WHERE id = {round}"));

        // The most it may raise is taken: all in. The button calls; the small blind's page loses its socket — and comes back to its turn.
        await SayAsync(host, tableId, everybody, cc, PokerWire.Raise, 7_200_000);
        Assert.Equal($$"""{"cmd":751,"fP":{"uid":"{{uc}}","pS":5,"cb":7200000,"m":0},"tP":{"uid":"{{ua}}"},"mb":7200000}""", ca.Of(PokerWire.Turn)[^1].ToJsonString());
        await SayAsync(host, tableId, everybody, ca, PokerWire.Call);
        cb.Dispose();
        var (back, info) = await host.CardAsync(b);
        Assert.Equal($$"""{"gid":{{PokerGid}},"rid":{{tableId}},"pwd":""}""", info["lr"]!.ToJsonString());
        await back.SendAsync([3, TableWire.Zone, tableId, "", true]);
        Assert.Equal($"[3,true,0,{tableId},\"\"]", (await back.NextAsync()).ToJsonString());
        var resumed = await back.NextAsync(TableWire.Snapshot);

        // re 1 — the page reads it as truthy (PokerController.ts:190) —, its own cards on its own row and on no other, its turn (pS 6).
        Assert.Equal((4L, "1", "[{\"id\":1,\"m\":2400000}]", 7_200_000L), ((long)resumed["gS"]!, resumed["re"]!.ToJsonString(), resumed["pots"]!.ToJsonString(), (long)resumed["mb"]!));
        var rows = resumed["ps"]!.AsArray().Select(row => row!.AsObject()).ToDictionary(row => (string)row["uid"]!);
        Assert.Equal((Shown(holes[1]), 6L, 0L, true), (rows[ub]["cs"]!.ToJsonString(), (long)rows[ub]["pS"]!, (long)rows[ub]["cb"]!, (bool)rows[ub]["pi"]!));
        Assert.All(rows.Values.Where(row => (string)row["uid"]! != ub), row => Assert.False(row.ContainsKey("cs")));
        Assert.Equal((5L, 7_200_000L, 2L, 7_200_000L), ((long)rows[uc]["pS"]!, (long)rows[uc]["cb"]!, (long)rows[ua]["pS"]!, (long)rows[ua]["cb"]!));
        RoomClient[] now = [ca, back, cc, cw];
        await host.PastQuietAsync();

        // All in for its 1,000,000 above the call; the button calls and closes the flop. Nobody can bet: the board runs out.
        await SayAsync(host, tableId, now, back, PokerWire.Raise, 1_000_000);
        await SayAsync(host, tableId, now, ca, PokerWire.Call);
        const string Pots = """[{"id":1,"m":24000000},{"id":2,"m":2000000}]""";
        Assert.Equal(
            $$"""{"cmd":753,"fP":{"uid":"{{ua}}","pS":2,"cb":8200000,"m":1000000},"tP":{"uid":""},"cmc":{{Shown(board[..4])}},"pots":{{Pots}},"mb":0}""",
            cw.Of(PokerWire.NewStreet)[^1].ToJsonString());
        await UntilToldAsync(host, tableId, now, cw, PokerWire.NewStreet, count: 2);
        Assert.Equal(
            $$"""{"cmd":753,"fP":{"uid":""},"tP":{"uid":""},"cmc":{{Shown(board)}},"pots":{{Pots}},"mb":0}""",
            cw.Of(PokerWire.NewStreet)[^1].ToJsonString());

        // The showdown, after the settlement: no last move; the aces take the main pot (24,000,000, 2 % of the 16,000,000 they took), the
        // kings the side pot (2,000,000, 2 % of the 1,000,000 they took); every row its chips and its main balance as the database holds them.
        await UntilToldAsync(host, tableId, now, cw, PokerWire.Finish);
        Assert.Equal((short)CardRoundStatus.Settled, await db.ScalarAsync<short>($"SELECT status FROM game.card_round WHERE id = {round}"));
        foreach (var socket in now)
        {
            var finish = Assert.Single(socket.Of(PokerWire.Finish));
            Assert.Equal("""{"uid":""}""", finish["fP"]!.ToJsonString());
            Assert.Equal($$"""[{"id":1,"m":24000000,"wns":["{{uc}}"]},{"id":2,"m":2000000,"wns":["{{ub}}"]}]""", finish["pots"]!.ToJsonString());
            Assert.Equal(Shown(board), finish["cmc"]!.ToJsonString());
            var results = finish["ps"]!.AsArray().Select(row => row!.AsObject()).ToList();
            Assert.Equal([ua, ub, uc], results.Select(row => (string)row["uid"]!));
            Assert.Equal(
                [(-9_000_000L, false, 0L), (-7_020_000L, false, 1L), (15_680_000L, true, 1L)],
                results.Select(row => ((long)row["mX"]!, (bool)row["iw"]!, (long)row["rh"]!)));
            for (var i = 0; i < 3; i++)
            {
                var (main, stack) = await host.MoneyAsync(players[i]);
                Assert.Equal((stack, main + stack, Shown(holes[i])), ((long)results[i]["m"]!, (long)results[i]["rM"]!, results[i]["cs"]!.ToJsonString()));
            }
        }

        Assert.Equal(
            [(Grant - LongStack, 1_000_000L), (Grant - MiddleStack, 1_980_000L), (Grant - ShortStack, 23_680_000L)],
            [await host.MoneyAsync(a), await host.MoneyAsync(b), await host.MoneyAsync(c)]);

        // No socket read a card it may not see before the result: its own two at the deal and on coming back, the board as it was turned.
        var hidden = new Dictionary<string, int[]> { [ua] = holes[0], [ub] = holes[1], [uc] = holes[2] };
        foreach (var (socket, uid) in new[] { (ca, ua), (cb, ub), (back, ub), (cc, uc), (cw, cw.Uid) })
        {
            SawNoOtherCards(socket, uid, hidden.GetValueOrDefault(uid), board);
        }

        // A player who sits down in the result phase reads a waiting table — no round, no board (TableActor.Seats.cs: never a resume then).
        var (cl, _) = await host.CardAsync(late);
        Assert.Equal(tableId, await JoinAsync(cl, pool));
        var waiting = Assert.Single(cl.Of(TableWire.Snapshot));
        Assert.Equal((1L, false), ((long)waiting["gS"]!, waiting.ContainsKey("cmc")));
        Assert.All(waiting["ps"]!.AsArray(), row => Assert.Equal((Face((string)row!["uid"]!), false), ((string)row["a"]!, (bool)row["pi"]!)));

        Assert.Equal(coins, await CoinsAsync(db));
        Assert.Empty(host.Logs.Errors);
        await LedgerProbe.AssertReconciledAsync(db, (await LedgerProbe.SnapshotAsync(db, Ct)).Transactions, Ct);
    }

    /// <summary>
    /// Every frame <paramref name="socket"/> read before the 752: a 750 carries the receiver's own two cards (none for a seat not dealt in); a 202
    /// carries cards only on the receiver's own row, and only its own; a 753's board is the deal's, as far as its street; nothing else carries a
    /// card. It saw data: a frame with a card at least.
    /// </summary>
    private static void SawNoOtherCards(RoomClient socket, string uid, int[]? own, int[] board)
    {
        var withCards = 0;
        foreach (var frame in socket.Seen.TakeWhile(frame => RoomClient.CommandOf(frame) != PokerWire.Finish))
        {
            if (frame.Count < 2 || frame[1] is not JsonObject body)
            {
                continue;
            }

            switch (RoomClient.CommandOf(frame))
            {
                case PokerWire.Deal:
                    Assert.Equal(own is null ? "[]" : Shown(own), body["cs"]!.ToJsonString());
                    withCards += own is null ? 0 : 1;
                    break;
                case TableWire.Snapshot:
                    foreach (var row in body["ps"]!.AsArray().Select(row => row!.AsObject()).Where(row => row.ContainsKey("cs")))
                    {
                        Assert.Equal((uid, Shown(own!)), ((string)row["uid"]!, row["cs"]!.ToJsonString()));
                        withCards++;
                    }

                    if (body["cmc"] is JsonArray shown)
                    {
                        Assert.Equal(Shown(board[..shown.Count]), shown.ToJsonString());
                    }

                    break;
                case PokerWire.NewStreet:
                    var turned = body["cmc"]!.AsArray();
                    Assert.Equal(Shown(board[..turned.Count]), turned.ToJsonString());
                    Assert.DoesNotContain("\"cs\"", body.ToJsonString(), StringComparison.Ordinal);
                    withCards++;
                    break;
                default:
                    Assert.DoesNotContain("\"cs\"", body.ToJsonString(), StringComparison.Ordinal);
                    Assert.DoesNotContain("\"cmc\"", body.ToJsonString(), StringComparison.Ordinal);
                    break;
            }
        }

        Assert.True(withCards > 0, $"{uid} read no frame with a card: {socket.Trail}");
    }

    /// <summary>A room command of the seat, then everything it set off.</summary>
    private static async Task SayAsync(GenerationBSlice host, long tableId, RoomClient[] everybody, RoomClient seat, long command, long? extra = null)
    {
        await seat.SendAsync(ClientFrames.Room(tableId, command, extra is { } b ? new JsonObject { ["b"] = b } : null));
        await host.SettleAsync(tableId, everybody);
    }

    /// <summary>
    /// A second of the clock, each socket pinging as its page does (<c>["7","Simms","1",n]</c>, WHB:481-499), then everything it set off:
    /// a seat whose page was not heard from within 12 s is not dealt in (<see cref="TablePolicy.AliveWithin"/>), so the clock never
    /// leaps over a countdown.
    /// </summary>
    private static async Task BeatAsync(GenerationBSlice host, long tableId, RoomClient[] everybody)
    {
        await host.StepAsync(TimeSpan.FromSeconds(1));
        foreach (var socket in everybody)
        {
            await socket.SendAsync(["7", TableWire.Zone, "1", 0]);
        }

        await host.SettleAsync(tableId, everybody);
    }

    /// <summary>Beats until <paramref name="watched"/> has read <paramref name="count"/> frames of <paramref name="command"/>: twenty at the most.</summary>
    private static async Task UntilToldAsync(GenerationBSlice host, long tableId, RoomClient[] everybody, RoomClient watched, long command, int count = 1)
    {
        for (var beats = 0; watched.Of(command).Count < count; beats++)
        {
            if (beats == 20)
            {
                var rounds = await host.Db.ScalarAsync<string>(
                    $"SELECT coalesce(string_agg(id || ':' || status, ','), '-') FROM game.card_round WHERE table_id = {tableId}");
                Assert.Fail(
                    $"{command} was never told {count} times: {string.Join(" || ", everybody.Select(socket => socket.Trail))} | plan left {host.PokerDealing.Left}"
                    + $" | errors {string.Join(" / ", host.Logs.Errors)} | rounds {rounds} | {host.Describe()}");
            }

            await BeatAsync(host, tableId, everybody);
        }
    }

    /// <summary>Every row of the ledger's transactions and entries: what a refused move must not add to.</summary>
    private static async Task<(long Transactions, long Entries)> LedgerRowsAsync(Platform.Ledger.Tests.Infrastructure.TestDatabase db) =>
        (await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction"), await db.ScalarAsync<long>("SELECT count(*) FROM ledger.entry"));

    private static string Shown(IEnumerable<int> cards) => "[" + string.Join(',', cards.Select(card => card.ToString(CultureInfo.InvariantCulture))) + "]";
}
