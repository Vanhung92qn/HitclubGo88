using System.Text.Json.Nodes;
using Games.Lieng;
using Platform.Core.Identity;
using Platform.GameHost.Games.Lieng;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tests.Rooms;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Correctness;
using Platform.Protocol.Lieng;
using Platform.Protocol.Tables;
using static Platform.GameHost.Tests.Lieng.LiengKit;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// Liêng on the generation-B wire (docs/cong/go88/HOP-DONG-LIENG.md): the client's gid 5 is 2005 — Sunwin's rules with three full betting
/// rounds (A13) — on the real Hitclub host over PostgreSQL, the seats buying their chips as they join. The frames of that wire (a 700 with a
/// row of each seat dealt in, a 202 with <c>cs:[]</c> on every row and <c>a</c> "", a 702 whose rows say whether they won, a bare 701 and a
/// 702 with <c>fP</c> when nobody can bet), the page's second copies of its own commands dropped (§10.2), a raise above the most a seat may
/// raise refused with nothing written (§11.5), an all-in into a side pot — and every coin where it was, every 702 row what the database
/// holds, the ledger reconciled.
/// </summary>
public sealed partial class GenerationBTablesOnPostgresTests
{
    /// <summary>Quick play's stake with the signup grant: the highest whose least buy-in, ten stakes, the grant covers — all of it.</summary>
    private const long LiengStake = 1_000_000;

    /// <summary>
    /// Three seats bet a round of 2005 through its three betting rounds. The first: the middle seat's page sends its check twice (its
    /// automatic box) — one 701, no "not your turn". The second: the middle seat raises one above the most it may, then −1: each refused
    /// with "Mức tố không hợp lệ." to its socket alone, no frame to anybody else, nothing on the ledger, its turn kept; it raises 2 stakes;
    /// the last seat folds twice, the first calls twice — the call closes the betting round and the next opens at that same seat, whose
    /// second copy spends nothing of it (R2). The third: the first seat raises the most it may, all in, and the middle seat calls all in.
    /// The round's record holds each move once.
    /// </summary>
    [Fact]
    public async Task A_round_of_lieng_2005_on_the_generation_b_wire_runs_three_betting_rounds_drops_a_pages_second_copies_refuses_a_raise_above_the_most_and_settles_on_the_ledger()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var host = new GenerationBSlice(db, slot: 1);

        // Seats 0, 1, 2: a straight (Liêng), three of a kind (Sáp) — the best —, six points; seat 0 bets first.
        int[][] hands = [H("Q♦ K♦ A♦"), H("7♠ 7♣ 7♥"), H("2♣ 5♥ 9♠")];
        host.LiengDealing.Plan(hands, first: 0);
        await host.ServeAsync(LiengVariants.ThreeBettingRoundsGameId);
        var coins = await CoinsAsync(db);
        var players = new[]
        {
            await host.SignUpAsync("genblie01", "genblieshow1"), await host.SignUpAsync("genblie02", "genblieshow2"), await host.SignUpAsync("genblie03", "genblieshow3"),
        };
        var (ca, _) = await host.CardAsync(players[0]);
        var (cb, _) = await host.CardAsync(players[1]);
        var (cc, _) = await host.CardAsync(players[2]);
        var (ua, ub, uc) = (ca.Uid, cb.Uid, cc.Uid);
        RoomClient[] seats = [ca, cb, cc];

        // 307 under gid 5: a pool of 2005, the stake whose ten stakes are the grant; each buys all of it as it joins.
        var tableId = await LiengTableAsync(host, db, seats);
        var waiting = ca.Of(TableWire.Snapshot)[0];
        Assert.Equal((10 * LiengStake, 100 * LiengStake), ((long)waiting["mMBI"]!, (long)waiting["MMBI"]!));
        Assert.All(waiting["ps"]!.AsArray(), row => Assert.Equal($$"""{"pi":false,"a":"{{Face((string)row!["uid"]!)}}","cs":[]}""", Picked(row.AsObject(), "pi", "a", "cs")));

        // Ready, the countdown (708), the deal: to each its own three cards and a row of every seat dealt in.
        var round = await DealLiengAsync(host, db, tableId, seats);
        var rows = $$"""[{"uid":"{{ua}}","pi":true},{"uid":"{{ub}}","pi":true},{"uid":"{{uc}}","pi":true}]""";
        for (var i = 0; i < seats.Length; i++)
        {
            Assert.Equal(
                $$"""{"cmd":700,"cs":{{Shown(hands[i])}},"lpi":["{{ua}}","{{ub}}","{{uc}}"],"ps":{{rows}}}""",
                Assert.Single(seats[i].Of(LiengWire.Deal)).ToJsonString());
        }

        // The squeeze is over: the betting opens at seat 0.
        await UntilToldAsync(host, tableId, seats, ca, LiengWire.Turn);
        Assert.Equal(ua, (string)ca.Of(LiengWire.Turn)[0]["tP"]!["uid"]!);

        // Betting round 1: the first seat checks; the middle seat's page sends its check twice in one go — one 701, no cmd 1 (R1).
        await SayAsync(host, tableId, seats, ca, LiengWire.Check);
        await TwiceAsync(host, tableId, seats, cb, LiengWire.Check);
        Assert.Equal($$"""{"cmd":701,"fP":{"uid":"{{ub}}","pS":3,"cb":{{LiengStake}},"m":{{9 * LiengStake}}},"tP":{"uid":"{{uc}}"},"mb":{{LiengStake}}}""", cc.Of(LiengWire.Turn)[^1].ToJsonString());
        Assert.Equal(3, ca.Of(LiengWire.Turn).Count);
        await SayAsync(host, tableId, seats, cc, LiengWire.Check);

        // Betting round 2 opens at seat 0: it checks. The middle seat raises one above the most it may — 9 stakes, what the richest other
        // seat could answer —, then −1: each refused to its socket alone, nothing told to anybody else, nothing written, its turn kept.
        Assert.Equal($$"""{"uid":"{{ua}}"}""", ca.Of(LiengWire.Turn)[^1]["tP"]!.ToJsonString());
        await SayAsync(host, tableId, seats, ca, LiengWire.Check);
        foreach (var refused in new[] { (9 * LiengStake) + 1, -1 })
        {
            var told = seats.Select(socket => socket.Seen.Count).ToArray();
            var written = await LedgerRowsAsync(db);
            await SayAsync(host, tableId, seats, cb, LiengWire.Raise, refused);
            Assert.Equal(TableFrames.Error(LiengWords.BadRaise).ToJsonString(), Assert.Single(cb.Seen.Skip(told[1])).ToJsonString());
            Assert.Equal([told[0], told[2]], new[] { ca, cc }.Select(socket => socket.Seen.Count));
            Assert.Equal(written, await LedgerRowsAsync(db));
            Assert.Equal((short)CardRoundStatus.Playing, await db.ScalarAsync<short>($"SELECT status FROM game.card_round WHERE id = {round}"));
        }

        // Its raise of two stakes is taken; the last seat folds twice — its second is dropped, the turn not its own any more (R1, case b) —;
        // the first seat calls twice: the call closes betting round 2 and round 3 opens at it — with the table's bet, its second copy spends
        // nothing: no frame to anybody, no cmd 1, its turn and its clock kept (R2, case d).
        await SayAsync(host, tableId, seats, cb, LiengWire.Raise, 2 * LiengStake);
        await TwiceAsync(host, tableId, seats, cc, LiengWire.Fold);
        var beforeCalls = seats.Select(socket => socket.Seen.Count).ToArray();
        await TwiceAsync(host, tableId, seats, ca, LiengWire.Call);
        Assert.Equal(
            $$"""[5,{"cmd":701,"fP":{"uid":"{{ua}}","pS":2,"cb":{{3 * LiengStake}},"m":{{7 * LiengStake}}},"tP":{"uid":"{{ua}}"},"mb":{{3 * LiengStake}}}]""",
            Assert.Single(cb.Seen.Skip(beforeCalls[1])).ToJsonString());
        Assert.All(seats, socket => Assert.Empty(socket.Of(TableWire.Error).Skip(socket == cb ? 2 : 0)));

        // Betting round 3: the first seat raises the most it may — 7 stakes, all in —: taken; the middle seat calls all in: the 702.
        await SayAsync(host, tableId, seats, ca, LiengWire.Raise, 7 * LiengStake);
        Assert.Equal($$"""{"cmd":701,"fP":{"uid":"{{ua}}","pS":5,"cb":{{10 * LiengStake}},"m":0},"tP":{"uid":"{{ub}}"},"mb":{{10 * LiengStake}}}""", cb.Of(LiengWire.Turn)[^1].ToJsonString());
        await SayAsync(host, tableId, seats, cb, LiengWire.Call);
        await UntilToldAsync(host, tableId, seats, cc, LiengWire.Finish);
        Assert.Equal((short)CardRoundStatus.Settled, await db.ScalarAsync<short>($"SELECT status FROM game.card_round WHERE id = {round}"));

        // The three of a kind takes the pot: 11 stakes from the others, 2 % of them raked. fP the call that ended the round; every row iw, its
        // chips and its main balance as the database holds them; no bare 701 in a round with a move.
        foreach (var socket in seats)
        {
            var finish = Assert.Single(socket.Of(LiengWire.Finish));
            Assert.Equal((ub, 5L, 10 * LiengStake), ((string)finish["fP"]!["uid"]!, (long)finish["fP"]!["pS"]!, (long)finish["fP"]!["cb"]!));
            Assert.Equal($$"""[{"id":0,"m":{{21 * LiengStake}},"uid":"{{ub}}"}]""", finish["pots"]!.AsArray().ToJsonString());
            var results = finish["ps"]!.AsArray().Select(row => row!.AsObject()).Prepend(finish["fP"]!.AsObject()).ToDictionary(row => (string)row["uid"]!);
            Assert.Equal(
                [(-10 * LiengStake, false), (10_780_000L, true), (-LiengStake, false)],
                new[] { ua, ub, uc }.Select(uid => ((long)results[uid]["mX"]!, (bool)results[uid]["iw"]!)));
            for (var i = 0; i < players.Length; i++)
            {
                var (main, stack) = await host.MoneyAsync(players[i]);
                Assert.Equal((stack, main + stack), ((long)results[seats[i].Uid]["m"]!, (long)results[seats[i].Uid]["rM"]!));
            }

            Assert.DoesNotContain(socket.Seen, frame => frame.ToJsonString() == """[5,{"cmd":701}]""");
        }

        Assert.Equal([(0L, 0L), (0L, 20_780_000L), (0L, 9 * LiengStake)], [await host.MoneyAsync(players[0]), await host.MoneyAsync(players[1]), await host.MoneyAsync(players[2])]);

        // The record holds each move once: the copies never reached the rules.
        var record = LiengRoundTranscript.Decode(
            await db.ScalarAsync<byte[]>($"SELECT record FROM game.card_round WHERE id = {round}"),
            LiengVariants.Of(LiengVariants.ThreeBettingRoundsGameId).Rules);
        Assert.Equal(
            [(StepKind.OpenBetting, 0), (StepKind.Check, 0), (StepKind.Check, 1), (StepKind.Check, 2), (StepKind.Check, 0), (StepKind.Raise, 1),
                (StepKind.Fold, 2), (StepKind.Call, 0), (StepKind.Raise, 0), (StepKind.Call, 1)],
            record.Steps.Select(step => (step.Kind, step.Seat)));

        // No socket read a card it may not see before the 702.
        for (var i = 0; i < seats.Length; i++)
        {
            SawNoOtherLiengCards(seats[i], hands[i]);
        }

        Assert.Equal(coins, await CoinsAsync(db));
        Assert.Empty(host.Logs.Errors);
        await LedgerProbe.AssertReconciledAsync(db, (await LedgerProbe.SnapshotAsync(db, Ct)).Transactions, Ct);
    }

    /// <summary>
    /// Three seats of 10 stakes. Round 1: the first raises 8 stakes, the second calls, the third folds; both check down the next two
    /// betting rounds and the first wins: 19.8, 1 and 9 stakes. Round 2 opens after the winner: the second seat is all in with its ante,
    /// the third raises all in, the first calls — two pots, the main one of three, a side pot of two (ids from 0), the main to the
    /// second seat, the side pot to the third.
    /// </summary>
    [Fact]
    public async Task Lieng_2005_on_the_generation_b_wire_goes_all_in_into_a_side_pot_and_every_702_row_is_what_the_ledger_holds()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var host = new GenerationBSlice(db, slot: 1);
        host.LiengDealing.Plan([H("7♠ 7♣ 7♥"), H("2♣ 5♥ 9♠"), H("3♦ 4♦ 8♣")], first: 0);
        host.LiengDealing.Plan([H("2♦ 3♣ 6♠"), H("K♠ K♣ K♥"), H("Q♣ K♦ A♣")]);
        await host.ServeAsync(LiengVariants.ThreeBettingRoundsGameId);
        var coins = await CoinsAsync(db);
        var players = new[]
        {
            await host.SignUpAsync("genblie11", "genblieshow11"), await host.SignUpAsync("genblie12", "genblieshow12"), await host.SignUpAsync("genblie13", "genblieshow13"),
        };
        var seats = new RoomClient[players.Length];
        for (var i = 0; i < players.Length; i++)
        {
            (seats[i], _) = await host.CardAsync(players[i]);
        }

        var (ca, cb, cc) = (seats[0], seats[1], seats[2]);
        var tableId = await LiengTableAsync(host, db, seats);

        // Round 1.
        await DealLiengAsync(host, db, tableId, seats);
        await UntilToldAsync(host, tableId, seats, ca, LiengWire.Turn);
        await SayAsync(host, tableId, seats, ca, LiengWire.Raise, 8 * LiengStake);
        await SayAsync(host, tableId, seats, cb, LiengWire.Call);
        await SayAsync(host, tableId, seats, cc, LiengWire.Fold);
        foreach (var seat in new[] { ca, cb, ca, cb })
        {
            await SayAsync(host, tableId, seats, seat, LiengWire.Check);
        }

        await UntilToldAsync(host, tableId, seats, cc, LiengWire.Finish);
        Assert.Equal(
            [(0L, 19_800_000L), (0L, LiengStake), (0L, 9 * LiengStake)],
            [await host.MoneyAsync(players[0]), await host.MoneyAsync(players[1]), await host.MoneyAsync(players[2])]);

        // Round 2, after the result phase: dealt again to the three, the second all in with its ante; the third opens.
        var second = await DealLiengAsync(host, db, tableId, seats, round: 2);
        await UntilToldAsync(host, tableId, seats, ca, LiengWire.Turn, count: 1 + ca.Of(LiengWire.Turn).Count);
        Assert.Equal(cc.Uid, (string)ca.Of(LiengWire.Turn)[^1]["tP"]!["uid"]!);
        await SayAsync(host, tableId, seats, cc, LiengWire.Raise, 8 * LiengStake);
        await SayAsync(host, tableId, seats, ca, LiengWire.Call);
        await UntilToldAsync(host, tableId, seats, cc, LiengWire.Finish, count: 2);
        Assert.Equal((short)CardRoundStatus.Settled, await db.ScalarAsync<short>($"SELECT status FROM game.card_round WHERE id = {second}"));

        // The main pot of 3 stakes to the kings (2 taken, 2 % raked), the side pot of 16 to the straight (8 taken, 2 % raked): the
        // straight's own ante went to the kings, so it nets 16 − 0.16 − 9.
        foreach (var socket in seats)
        {
            var finish = socket.Of(LiengWire.Finish)[^1];
            Assert.Equal(
                $$"""[{"id":0,"m":{{3 * LiengStake}},"uid":"{{cb.Uid}}"},{"id":1,"m":{{16 * LiengStake}},"uid":"{{cc.Uid}}"}]""",
                finish["pots"]!.ToJsonString());
            var results = finish["ps"]!.AsArray().Select(row => row!.AsObject()).Prepend(finish["fP"]!.AsObject()).ToDictionary(row => (string)row["uid"]!);
            Assert.Equal(
                [(-9 * LiengStake, false), (1_960_000L, true), (6_840_000L, true)],
                seats.Select(seat => ((long)results[seat.Uid]["mX"]!, (bool)results[seat.Uid]["iw"]!)));
            for (var i = 0; i < players.Length; i++)
            {
                var (main, stack) = await host.MoneyAsync(players[i]);
                Assert.Equal((stack, main + stack), ((long)results[seats[i].Uid]["m"]!, (long)results[seats[i].Uid]["rM"]!));
            }
        }

        Assert.Equal(
            [(0L, 10_800_000L), (0L, 2_960_000L), (0L, 15_840_000L)],
            [await host.MoneyAsync(players[0]), await host.MoneyAsync(players[1]), await host.MoneyAsync(players[2])]);
        Assert.Equal(coins, await CoinsAsync(db));
        Assert.Empty(host.Logs.Errors);
        await LedgerProbe.AssertReconciledAsync(db, (await LedgerProbe.SnapshotAsync(db, Ct)).Transactions, Ct);
    }

    /// <summary>
    /// Two seats of 10 stakes. Round 1: the first raises 8, the second calls, both check down and the first wins: the second is left with
    /// the one stake of its next ante. Round 2 opens after the winner: the second seat is all in with its ante, nobody can bet — every page
    /// is told a bare 701 (it turns its own cards up, HĐ §9, L-L3) right before the 702, whose fP is the first seat of lpi as a check of its
    /// bet, not repeated among the rows (L-L2).
    /// </summary>
    [Fact]
    public async Task A_round_of_lieng_2005_nobody_can_bet_in_is_told_a_bare_701_and_a_702_whose_fP_is_the_first_seat_dealt_in()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var host = new GenerationBSlice(db, slot: 1);
        host.LiengDealing.Plan([H("7♠ 7♣ 7♥"), H("2♣ 5♥ 9♠")], first: 0);
        host.LiengDealing.Plan([H("2♦ 3♣ 6♠"), H("K♠ K♣ K♥")]);
        await host.ServeAsync(LiengVariants.ThreeBettingRoundsGameId);
        var coins = await CoinsAsync(db);
        var players = new[] { await host.SignUpAsync("genblie21", "genblieshow21"), await host.SignUpAsync("genblie22", "genblieshow22") };
        var (ca, _) = await host.CardAsync(players[0]);
        var (cb, _) = await host.CardAsync(players[1]);
        RoomClient[] seats = [ca, cb];
        var tableId = await LiengTableAsync(host, db, seats);

        await DealLiengAsync(host, db, tableId, seats);
        await UntilToldAsync(host, tableId, seats, ca, LiengWire.Turn);
        await SayAsync(host, tableId, seats, ca, LiengWire.Raise, 8 * LiengStake);
        await SayAsync(host, tableId, seats, cb, LiengWire.Call);
        foreach (var seat in new[] { ca, cb, ca, cb })
        {
            await SayAsync(host, tableId, seats, seat, LiengWire.Check);
        }

        await UntilToldAsync(host, tableId, seats, cb, LiengWire.Finish);
        Assert.Equal([(0L, 18_820_000L), (0L, LiengStake)], [await host.MoneyAsync(players[0]), await host.MoneyAsync(players[1])]);

        // Round 2: nobody can bet. A bare 701, then the 702 right behind it.
        var second = await DealLiengAsync(host, db, tableId, seats, round: 2);
        await UntilToldAsync(host, tableId, seats, cb, LiengWire.Finish, count: 2);
        Assert.Equal((short)CardRoundStatus.Settled, await db.ScalarAsync<short>($"SELECT status FROM game.card_round WHERE id = {second}"));
        foreach (var socket in seats)
        {
            // The pongs left out ([6, 0, n]): a beat's ping is answered on the socket's own loop, and may land between two frames of the
            // table's one step.
            var seen = socket.Seen.Where(frame => !(FrameValues.TryInteger(frame[0], out var type) && type == 6)).ToList();
            var at = seen.FindLastIndex(frame => RoomClient.CommandOf(frame) == LiengWire.Finish);
            Assert.Equal("""[5,{"cmd":701}]""", seen[at - 1].ToJsonString());
            Assert.Single(seen, frame => frame.ToJsonString() == """[5,{"cmd":701}]""");
            var finish = seen[at][1]!.AsObject();
            Assert.Equal(
                $$"""{"uid":"{{ca.Uid}}","pS":3,"cb":{{LiengStake}},"m":17820000,"mX":-1000000,"iw":false,"rM":17820000,"rh":1,"cs":{{Shown(H("2♦ 3♣ 6♠"))}}}""",
                finish["fP"]!.ToJsonString());
            Assert.Equal(
                $$"""[{"uid":"{{cb.Uid}}","m":1980000,"mX":980000,"iw":true,"rM":1980000,"rh":12,"cs":{{Shown(H("K♠ K♣ K♥"))}}}]""",
                finish["ps"]!.ToJsonString());
            Assert.Equal($$"""[{"id":0,"m":{{2 * LiengStake}},"uid":"{{cb.Uid}}"}]""", finish["pots"]!.ToJsonString());
        }

        Assert.Equal([(0L, 17_820_000L), (0L, 1_980_000L)], [await host.MoneyAsync(players[0]), await host.MoneyAsync(players[1])]);
        Assert.Equal(coins, await CoinsAsync(db));
        Assert.Empty(host.Logs.Errors);
        await LedgerProbe.AssertReconciledAsync(db, (await LedgerProbe.SnapshotAsync(db, Ct)).Transactions, Ct);
    }

    /// <summary>Quick play under gid 5, the pool of 2005 at <see cref="LiengStake"/>; each joins it buying the whole grant: the table's id.</summary>
    private static async Task<long> LiengTableAsync(GenerationBSlice host, Platform.Ledger.Tests.Infrastructure.TestDatabase db, RoomClient[] seats)
    {
        await seats[0].SendAsync(Lobby(TableWire.QuickPlay, LiengWire.GameId));
        var ticket = (JsonObject)(await seats[0].NextAsync(TableWire.QuickPlay))["ri"]!;
        Assert.Equal(((long)LiengWire.GameId, LiengStake), ((long)ticket["gid"]!, (long)ticket["b"]!));
        var pool = (long)ticket["rid"]!;
        var tableId = 0L;
        foreach (var seat in seats)
        {
            var joined = await JoinBuyingAsync(host, seat, pool, 10 * LiengStake);
            tableId = tableId == 0 ? joined : tableId;
            Assert.Equal(tableId, joined);
        }

        Assert.Equal((short)LiengVariants.ThreeBettingRoundsGameId, await db.ScalarAsync<short>($"SELECT game_id FROM game.card_table WHERE id = {tableId}"));
        return tableId;
    }

    /// <summary>Ready, the countdown, the deal of the table's <paramref name="round"/>-th round: its id, a round of 2005 of the table stack.</summary>
    private static async Task<long> DealLiengAsync(GenerationBSlice host, Platform.Ledger.Tests.Infrastructure.TestDatabase db, long tableId, RoomClient[] seats, int round = 1)
    {
        await host.PastQuietAsync();
        if (round > 1)
        {
            // The result phase (LiengClock: 8.5 s) is over: the table waits again.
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

        await UntilToldAsync(host, tableId, seats, seats[^1], LiengWire.Deal, count: round);
        var id = await db.ScalarAsync<long>($"SELECT max(id) FROM game.card_round WHERE table_id = {tableId}");
        Assert.Equal(
            $"{LiengVariants.ThreeBettingRoundsGameId}:{(short)CardMoneyModel.TableStack}",
            await db.ScalarAsync<string>($"SELECT game_id || ':' || money_model FROM game.card_round WHERE id = {id}"));
        return id;
    }

    /// <summary>The page's automatic box: the same command twice in one go, then everything it set off.</summary>
    private static async Task TwiceAsync(GenerationBSlice host, long tableId, RoomClient[] everybody, RoomClient seat, long command)
    {
        await seat.SendAsync(ClientFrames.Room(tableId, command));
        await seat.SendAsync(ClientFrames.Room(tableId, command));
        await host.SettleAsync(tableId, everybody);
    }

    /// <summary>
    /// Every frame <paramref name="socket"/> read before the 702: a 700 carries its own three cards; a 202's rows carry none but
    /// <c>cs:[]</c>; nothing else carries a card. It saw data: its own deal at least.
    /// </summary>
    private static void SawNoOtherLiengCards(RoomClient socket, int[] own)
    {
        var deals = 0;
        foreach (var frame in socket.Seen.TakeWhile(frame => RoomClient.CommandOf(frame) != LiengWire.Finish))
        {
            if (frame.Count < 2 || frame[1] is not JsonObject body)
            {
                continue;
            }

            switch (RoomClient.CommandOf(frame))
            {
                case LiengWire.Deal:
                    Assert.Equal(Shown(own), body["cs"]!.ToJsonString());
                    Assert.All(body["ps"]!.AsArray(), row => Assert.False(row!.AsObject().ContainsKey("cs")));
                    deals++;
                    break;
                case TableWire.Snapshot:
                    Assert.All(body["ps"]!.AsArray(), row => Assert.Equal("[]", row!["cs"]!.ToJsonString()));
                    break;
                case TableWire.SeatChange:
                    Assert.True(body["p"]?["cs"] is null or JsonArray { Count: 0 }, body.ToJsonString());
                    break;
                default:
                    Assert.DoesNotContain("\"cs\"", body.ToJsonString(), StringComparison.Ordinal);
                    break;
            }
        }

        Assert.Equal(1, deals);
    }
}
