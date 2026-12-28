using System.Text.Json.Nodes;
using Games.XiTo;
using Platform.Core.Identity;
using Platform.GameHost.Games.XiTo;
using Platform.GameHost.Tests.Rooms;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Correctness;
using Platform.Protocol.Tables;
using Platform.Protocol.XiTo;
using static Platform.GameHost.Tests.XiTo.XiToKit;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// Xì Tố on the generation-B wire (docs/cong/go88/HOP-DONG-XI-TO.md): the client's gid 7 is 2007 — no cap on a raise, betting from the
/// third card (X2) — on the real Hitclub host over PostgreSQL, the seats buying their chips as they join. The frames of that wire (an 802
/// with no <c>tP</c>, the 803 of the antes' street with <c>fP:{uid:""}</c>, pots counted from 1, an 804 whose rows say whether they won),
/// a seat whose time to choose ran out, a raise above twenty stakes taken and one above the most anybody could answer refused with
/// nothing written (§11.4), all-ins into two side pots, a round whose last cards are dealt out — and every coin where it was, every 804
/// row what the database holds, the ledger reconciled, no hole card told to anybody else before the 804.
/// </summary>
public sealed partial class GenerationBTablesOnPostgresTests
{
    /// <summary>A stake of 2007 whose hundred stakes, the most a sitting holds, are the signup grant: a raise above twenty fits.</summary>
    private const long XiToStake = 100_000;

    /// <summary>
    /// Four seats at a table of 2007, buying 100, 20, 40 and 60 stakes. Round 1: three of them choose their card, the fourth lets its time
    /// run out and the machine turns its lower card up; the 802 names no seat to bet and the 803 of the third card opens the first betting
    /// street with <c>fP:{uid:""}</c> and the antes in pot 1. Street 3: the first seat raises 21 stakes, taken; the 20 stakes seat calls
    /// all in, the others call. Street 4: everybody checks. Street 5: the first seat raises one above the most it may — 38 stakes, what the
    /// richest other seat could answer —: refused to its socket alone, nothing written; then the 38: taken; the 40 and the 60 stakes seats
    /// call all in — three pots, 1 to 3, to three different seats, one of which loses on the round. Round 2: the first seat in turn raises
    /// all in, one seat calls all in, the others fold — the cards left are dealt out and the call takes the pot.
    /// </summary>
    [Fact]
    public async Task Xi_to_2007_on_the_generation_b_wire_runs_its_three_streets_refuses_a_raise_above_the_most_splits_side_pots_deals_out_an_all_in_and_settles_on_the_ledger()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var host = new GenerationBSlice(db, slot: 1);

        // Round 1, seats 0-3: two pair (aces up, kings), a straight flush — the best —, a full house, three eights. The first seat shows
        // the best cards on every street; its hole card makes nothing.
        int[][] first = [H("7♠ A♠ A♥ K♠ K♥"), H("J♦ 7♦ 8♦ 9♦ T♦"), H("J♣ Q♦ Q♣ J♠ J♥"), H("8♠ 8♣ 8♥ T♣ 9♣")];
        int[][] second = [H("7♠ 8♣ 9♠ T♠ J♥"), H("K♠ A♠ A♦ K♥ Q♠"), H("7♣ Q♥ Q♦ 7♦ Q♣"), H("8♦ 9♣ T♣ J♣ K♣")];
        host.XiToDealing.Plan(first);
        host.XiToDealing.Plan(second);
        await host.ServeAsync(XiToVariants.UncappedThreeStreetsGameId);
        var coins = await CoinsAsync(db);
        var players = new[]
        {
            await host.SignUpAsync("genbxito01", "genbxitoshow1"), await host.SignUpAsync("genbxito02", "genbxitoshow2"),
            await host.SignUpAsync("genbxito03", "genbxitoshow3"), await host.SignUpAsync("genbxito04", "genbxitoshow4"),
        };
        var seats = new RoomClient[players.Length];
        for (var i = 0; i < players.Length; i++)
        {
            (seats[i], _) = await host.CardAsync(players[i]);
        }

        var (ca, cb, cc, cd) = (seats[0], seats[1], seats[2], seats[3]);
        var s = XiToStake;

        // 300 under gid 7: the row of the stake, a pool of 2007 nobody sits in yet; each buys its chips as it joins it.
        var tableId = await XiToTableAsync(host, db, seats, [100 * s, 20 * s, 40 * s, 60 * s]);
        var waiting = ca.Of(TableWire.Snapshot)[0];
        Assert.Equal((10 * s, 100 * s), ((long)waiting["mMBI"]!, (long)waiting["MMBI"]!));
        Assert.All(waiting["ps"]!.AsArray(), row => Assert.Equal(Face((string)row!["uid"]!), (string)row["a"]!));
        Assert.All(waiting["ps"]!.AsArray(), row => Assert.False(row!.AsObject().ContainsKey("cs")));

        // The deal: to each its own two cards and every seat dealt in.
        await DealXiToAsync(host, tableId, seats);
        var dealtIn = $"""["{ca.Uid}","{cb.Uid}","{cc.Uid}","{cd.Uid}"]""";
        for (var i = 0; i < seats.Length; i++)
        {
            Assert.Equal($$"""{"cmd":801,"cs":{{Shown(first[i][..2])}},"lpi":{{dealtIn}}}""", Assert.Single(seats[i].Of(XiToWire.Deal)).ToJsonString());
        }

        // Three choose; the fourth's time runs out: the machine turns its lower card, 8♣, up. 802 with no tP, then the third card.
        await RevealAsync(host, tableId, seats, ca, C("A♠"));
        await RevealAsync(host, tableId, seats, cb, C("7♦"));
        await RevealAsync(host, tableId, seats, cc, C("Q♦"));
        Assert.All(seats, socket => Assert.Empty(socket.Of(XiToWire.CardsRevealed)));
        await UntilToldAsync(host, tableId, seats, cd, XiToWire.CardsRevealed);
        foreach (var socket in seats)
        {
            var turned = Assert.Single(socket.Of(XiToWire.CardsRevealed));
            Assert.Equal(
                $$"""{"cmd":802,"ps":[{"uid":"{{ca.Uid}}","cs":{{C("A♠")}}},{"uid":"{{cb.Uid}}","cs":{{C("7♦")}}},{"uid":"{{cc.Uid}}","cs":{{C("Q♦")}}},{"uid":"{{cd.Uid}}","cs":{{C("8♣")}}}]}""",
                turned.ToJsonString());
            Assert.Equal(
                $$"""{"cmd":803,"fP":{"uid":""},"ps":[{{Up(ca, "A♠ A♥", 99 * s)}},{{Up(cb, "7♦ 8♦", 19 * s)}},{{Up(cc, "Q♦ Q♣", 39 * s)}},{{Up(cd, "8♣ 8♥", 59 * s)}}],"tP":{"uid":"{{ca.Uid}}"},"mb":0,"pots":[{"id":1,"m":{{4 * s}}}]}""",
                Assert.Single(socket.Of(XiToWire.Turn)).ToJsonString());
        }

        // Street 3: 21 stakes, above Sunwin's cap of twenty, taken; the 20 stakes seat calls all in, the others call.
        await SayAsync(host, tableId, seats, ca, XiToWire.Raise, 21 * s);
        Assert.Equal(
            $$"""{"uid":"{{ca.Uid}}","pS":{{(int)XiToSeatStatus.Raise}},"cb":{{21 * s}},"m":{{78 * s}}}""",
            cb.Of(XiToWire.Turn)[^1]["fP"]!.ToJsonString());
        foreach (var seat in new[] { cb, cc, cd })
        {
            await SayAsync(host, tableId, seats, seat, XiToWire.Call);
        }

        var pots = $$"""[{"id":1,"m":{{80 * s}}},{"id":2,"m":{{6 * s}}}]""";
        Assert.Equal(
            $$"""{"cmd":803,"fP":{"uid":"{{cd.Uid}}","pS":{{(int)XiToSeatStatus.Call}},"cb":{{21 * s}},"m":{{38 * s}}},"ps":[{{Up(ca, "A♠ A♥ K♠", 78 * s)}},{{Up(cb, "7♦ 8♦ 9♦", 0)}},{{Up(cc, "Q♦ Q♣ J♠", 18 * s)}},{{Up(cd, "8♣ 8♥ T♣", 38 * s)}}],"tP":{"uid":"{{ca.Uid}}"},"mb":0,"pots":{{pots}}}""",
            ca.Of(XiToWire.Turn)[^1].ToJsonString());

        // Street 4: everybody who can bet checks.
        foreach (var seat in new[] { ca, cc, cd })
        {
            await SayAsync(host, tableId, seats, seat, XiToWire.Check);
        }

        Assert.Equal(
            $$"""{"cmd":803,"fP":{"uid":"{{cd.Uid}}","pS":{{(int)XiToSeatStatus.Check}},"cb":0,"m":{{38 * s}}},"ps":[{{Up(ca, "A♠ A♥ K♠ K♥", 78 * s)}},{{Up(cb, "7♦ 8♦ 9♦ T♦", 0)}},{{Up(cc, "Q♦ Q♣ J♠ J♥", 18 * s)}},{{Up(cd, "8♣ 8♥ T♣ 9♣", 38 * s)}}],"tP":{"uid":"{{ca.Uid}}"},"mb":0,"pots":{{pots}}}""",
            ca.Of(XiToWire.Turn)[^1].ToJsonString());

        // Street 5: one above the most — 38 stakes, what the richest other seat could answer — refused to its socket alone, nothing
        // told to anybody else, nothing written, its turn kept; the 38 taken.
        var round = await db.ScalarAsync<long>($"SELECT max(id) FROM game.card_round WHERE table_id = {tableId}");
        var told = seats.Select(socket => socket.Seen.Count).ToArray();
        var written = await LedgerRowsAsync(db);
        await SayAsync(host, tableId, seats, ca, XiToWire.Raise, (38 * s) + 1);
        Assert.Equal(TableFrames.Error(XiToWords.BadRaise).ToJsonString(), Assert.Single(ca.Seen.Skip(told[0])).ToJsonString());
        Assert.Equal(told[1..], seats[1..].Select(socket => socket.Seen.Count));
        Assert.Equal(written, await LedgerRowsAsync(db));
        Assert.Equal((short)CardRoundStatus.Playing, await db.ScalarAsync<short>($"SELECT status FROM game.card_round WHERE id = {round}"));
        await SayAsync(host, tableId, seats, ca, XiToWire.Raise, 38 * s);
        Assert.Equal($$"""{"uid":"{{ca.Uid}}","pS":{{(int)XiToSeatStatus.Raise}},"cb":{{38 * s}},"m":{{40 * s}}}""", cc.Of(XiToWire.Turn)[^1]["fP"]!.ToJsonString());
        await SayAsync(host, tableId, seats, cc, XiToWire.Call);
        await SayAsync(host, tableId, seats, cd, XiToWire.Call);
        await UntilToldAsync(host, tableId, seats, ca, XiToWire.Finish);
        Assert.Equal((short)CardRoundStatus.Settled, await db.ScalarAsync<short>($"SELECT status FROM game.card_round WHERE id = {round}"));

        // Put in: 60, 20, 40 and 60 stakes. Pot 1, 80 stakes, to the straight flush; pot 2, 60, to the full house; pot 3, 40, to the
        // three eights — which still lose 2.04 million on the round: iw false. Each pot raked 2 % of what it takes from the others.
        await AssertFinishedAsync(
            host,
            players,
            seats,
            fP: cd,
            $$"""[{"id":1,"m":{{80 * s}},"uid":"{{cb.Uid}}"},{"id":2,"m":{{60 * s}},"uid":"{{cc.Uid}}"},{"id":3,"m":{{40 * s}},"uid":"{{cd.Uid}}"}]""",
            [(-60 * s, false, 2), (5_880_000L, true, 8), (1_920_000L, true, 6), (-2_040_000L, false, 3)]);
        Assert.Equal(
            [(0L, 40 * s), (80 * s, 7_880_000L), (60 * s, 5_920_000L), (40 * s, 3_960_000L)],
            [await host.MoneyAsync(players[0]), await host.MoneyAsync(players[1]), await host.MoneyAsync(players[2]), await host.MoneyAsync(players[3])]);

        // Round 2: every seat chooses; the aces bet first and raise all they may — 58.2 stakes, the chips the full house has left —; the
        // full house calls all in, the others fold: nobody else can bet, the cards left are dealt out and the full house takes the pot.
        await DealXiToAsync(host, tableId, seats, round: 2);
        foreach (var (seat, card) in new[] { (ca, "8♣"), (cb, "A♠"), (cc, "Q♥"), (cd, "9♣") })
        {
            await RevealAsync(host, tableId, seats, seat, C(card));
        }

        Assert.Equal(cb.Uid, (string)ca.Of(XiToWire.Turn)[^1]["tP"]!["uid"]!);
        Assert.Equal($$"""[{"id":1,"m":{{4 * s}}}]""", ca.Of(XiToWire.Turn)[^1]["pots"]!.ToJsonString());
        await SayAsync(host, tableId, seats, cb, XiToWire.Raise, 5_820_000);
        await SayAsync(host, tableId, seats, cc, XiToWire.Call);
        await SayAsync(host, tableId, seats, cd, XiToWire.Fold);
        await SayAsync(host, tableId, seats, ca, XiToWire.Fold);
        await UntilToldAsync(host, tableId, seats, ca, XiToWire.Finish, count: 2);
        var secondRound = await db.ScalarAsync<long>($"SELECT max(id) FROM game.card_round WHERE table_id = {tableId}");
        Assert.Equal((short)CardRoundStatus.Settled, await db.ScalarAsync<short>($"SELECT status FROM game.card_round WHERE id = {secondRound}"));
        await AssertFinishedAsync(
            host,
            players,
            seats,
            fP: ca,
            $$"""[{"id":1,"m":12040000,"uid":"{{cc.Uid}}"}]""",
            [(-s, false, null), (-5_920_000L, false, 2), (5_997_600L, true, 6), (-s, false, null)]);
        foreach (var socket in seats)
        {
            // The two hands dealt out: five cards each, shown.
            var finish = socket.Of(XiToWire.Finish)[^1];
            var rows = finish["ps"]!.AsArray().Select(row => row!.AsObject()).Prepend(finish["fP"]!.AsObject()).ToDictionary(row => (string)row["uid"]!);
            Assert.Equal(Shown(H("7♣ Q♥ Q♦ 7♦ Q♣")), rows[cc.Uid]["cs"]!.ToJsonString());
            Assert.Equal(Shown(H("K♠ A♠ A♦ K♥ Q♠")), rows[cb.Uid]["cs"]!.ToJsonString());
        }

        Assert.Equal(
            [(0L, 3_900_000L), (80 * s, 1_960_000L), (60 * s, 11_917_600L), (40 * s, 3_860_000L)],
            [await host.MoneyAsync(players[0]), await host.MoneyAsync(players[1]), await host.MoneyAsync(players[2]), await host.MoneyAsync(players[3])]);

        // No socket read another seat's hole card before the 804 of its round.
        int[] holes1 = [C("7♠"), C("J♦"), C("J♣"), C("8♠")];
        int[] holes2 = [C("7♠"), C("K♠"), C("7♣"), C("8♦")];
        for (var i = 0; i < seats.Length; i++)
        {
            SawNoOtherHoleCard(seats[i], 1, first[i][..2], [.. holes1.Where((_, at) => at != i)]);
            SawNoOtherHoleCard(seats[i], 2, second[i][..2], [.. holes2.Where((_, at) => at != i)]);
        }

        Assert.Equal(coins, await CoinsAsync(db));
        Assert.Empty(host.Logs.Errors);
        await LedgerProbe.AssertReconciledAsync(db, (await LedgerProbe.SnapshotAsync(db, Ct)).Transactions, Ct);
    }

    /// <summary>
    /// The list under gid 7 (300; the generation-B lobby has no 313, HOP-DONG-BAN-CHOI.md §2.3), its row of <see cref="XiToStake"/> — the
    /// pool of 2007 at that stake —; each joins it buying <paramref name="buys"/>: the table's id.
    /// </summary>
    private static async Task<long> XiToTableAsync(GenerationBSlice host, Platform.Ledger.Tests.Infrastructure.TestDatabase db, RoomClient[] seats, long[] buys)
    {
        await seats[0].SendAsync(Lobby(TableWire.TableList, XiToWire.GameId));
        var row = Assert.Single((await seats[0].NextAsync(TableWire.TableList))["rs"]!.AsArray(), row => (long)row!["b"]! == XiToStake)!.AsObject();
        Assert.Equal(((long)XiToWire.GameId, 0L), ((long)row["gid"]!, (long)row["uC"]!));
        var pool = (long)row["rid"]!;
        var tableId = 0L;
        for (var i = 0; i < seats.Length; i++)
        {
            var joined = await JoinBuyingAsync(host, seats[i], pool, buys[i]);
            tableId = tableId == 0 ? joined : tableId;
            Assert.Equal(tableId, joined);
        }

        Assert.Equal((short)XiToVariants.UncappedThreeStreetsGameId, await db.ScalarAsync<short>($"SELECT game_id FROM game.card_table WHERE id = {tableId}"));
        return tableId;
    }

    /// <summary>Ready, the countdown, the deal of the table's <paramref name="round"/>-th round.</summary>
    private static async Task DealXiToAsync(GenerationBSlice host, long tableId, RoomClient[] seats, int round = 1)
    {
        await host.PastQuietAsync();
        if (round > 1)
        {
            // The result phase (XiToClock: 8.5 s) is over: the table waits again.
            for (var beat = 0; beat < 9; beat++)
            {
                await BeatAsync(host, tableId, seats);
            }
        }

        foreach (var seat in seats)
        {
            await seat.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
            await host.SettleAsync(tableId, seats);
        }

        await UntilToldAsync(host, tableId, seats, seats[^1], XiToWire.Deal, count: round);
    }

    /// <summary>805: the card <paramref name="seat"/> turns up.</summary>
    private static async Task RevealAsync(GenerationBSlice host, long tableId, RoomClient[] everybody, RoomClient seat, int card)
    {
        await seat.SendAsync(ClientFrames.Room(tableId, XiToWire.Reveal, new JsonObject { ["cs"] = (long)card }));
        await host.SettleAsync(tableId, everybody);
    }

    /// <summary>A row of an 803 that deals a street: the seat's cards face up, no bet in the new street, its chips left.</summary>
    private static string Up(RoomClient seat, string cards, long chips) =>
        $$"""{"uid":"{{seat.Uid}}","cs":{{Shown(H(cards))}},"cb":0,"m":{{chips}}}""";

    /// <summary>
    /// The last 804 every socket was told: <paramref name="fP"/>'s row as <c>fP</c>, the pots, and each seat's net, whether it won (its net
    /// above 0) and its hand's label (null: not shown) — its chips and its main balance plus chips what the database holds.
    /// </summary>
    private static async Task AssertFinishedAsync(
        GenerationBSlice host, SignedIn[] players, RoomClient[] seats, RoomClient fP, string pots, (long Net, bool Won, int? Label)[] results)
    {
        foreach (var socket in seats)
        {
            var finish = socket.Of(XiToWire.Finish)[^1];
            Assert.Equal(fP.Uid, (string)finish["fP"]!["uid"]!);
            Assert.Equal(pots, finish["pots"]!.ToJsonString());
            var rows = finish["ps"]!.AsArray().Select(row => row!.AsObject()).Prepend(finish["fP"]!.AsObject()).ToDictionary(row => (string)row["uid"]!);
            Assert.Equal(seats.Length, rows.Count);
            Assert.Equal(results, seats.Select(seat => ((long)rows[seat.Uid]["mX"]!, (bool)rows[seat.Uid]["iw"]!, (int?)rows[seat.Uid]["rh"])));
            for (var i = 0; i < players.Length; i++)
            {
                var (main, stack) = await host.MoneyAsync(players[i]);
                Assert.Equal((stack, main + stack), ((long)rows[seats[i].Uid]["m"]!, (long)rows[seats[i].Uid]["rM"]!));
            }
        }
    }

    /// <summary>
    /// From the <paramref name="round"/>-th 801 <paramref name="socket"/> read to that round's 804: the 801 carries its own two cards, and no
    /// <c>cs</c> or <c>fc</c> of any frame names a hole card of another seat. It saw data: its deal at least.
    /// </summary>
    private static void SawNoOtherHoleCard(RoomClient socket, int round, int[] own, int[] others)
    {
        var seen = socket.Seen.ToList();
        var from = seen.Select((frame, at) => (frame, at)).Where(f => RoomClient.CommandOf(f.frame) == XiToWire.Deal).ElementAt(round - 1).at;
        var to = seen.Select((frame, at) => (frame, at)).Where(f => RoomClient.CommandOf(f.frame) == XiToWire.Finish).ElementAt(round - 1).at;
        Assert.Equal(Shown(own), seen[from][1]!["cs"]!.ToJsonString());
        var cards = new List<int>();
        foreach (var frame in seen.Skip(from).Take(to - from))
        {
            CardsIn(frame, cards);
        }

        Assert.Contains(own[0], cards);
        Assert.Empty(cards.Intersect(others));
    }

    private static void CardsIn(JsonNode? node, List<int> cards)
    {
        switch (node)
        {
            case JsonObject body:
                foreach (var (key, value) in body)
                {
                    if (key is "cs" or "fc" && value is JsonValue one && one.TryGetValue<int>(out var card))
                    {
                        cards.Add(card);
                    }
                    else if (key is "cs" && value is JsonArray many)
                    {
                        cards.AddRange(many.Select(code => (int)code!));
                    }
                    else
                    {
                        CardsIn(value, cards);
                    }
                }

                break;
            case JsonArray list:
                foreach (var item in list)
                {
                    CardsIn(item, cards);
                }

                break;
        }
    }
}
