using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Games.MauBinh;
using Games.MauBinh.FlatScoops;
using Platform.GameHost.Games.MauBinh;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol.MauBinh;
using Platform.Protocol.Tables;
using static Platform.GameHost.Tests.MauBinh.MauBinhKit;

namespace Platform.GameHost.Tests.MauBinh;

/// <summary>
/// Mậu Binh at a REAL table (<see cref="TableActor"/>, the frame's own lanes, clock and money calls against the fake
/// store): the round as a page lives it — invited (204), marked ready, counted down (607), dealt (600), arranged
/// (603/604/605/606), shown (602) — and what the table pays for it. The plug-in alone is MauBinhGameTests; the ledger
/// under the same table is TableActorOnPostgresTests' kind.
/// </summary>
public sealed class MauBinhTableTests
{
    private const long Stake = 1_000;

    // Seat 0 ordinary rows, seat 1 a dragon, seat 2 two flushes over a pair: in wire order, each a hand as dealt.
    private const string Plain = "Ad Ac 7d 7h 2s | Ks Kd 9c 8h 3s | Qs Jd 4c";
    private const string Dragon = "As 2c 3d 4h 5s | 6s 7c 8d 9h Ts | Jc Qd Kh";
    private const string Flushes = "Ah Qh Jh Th 2h | Kc Qc Tc 8c 6c | 9s 9d 4s";

    private static readonly TimeSpan Countdown = TimeSpan.FromSeconds(7);
    private static readonly TimeSpan Instant = TimeSpan.FromMilliseconds(1);

    private static HoldRequest[] Holds(TableWorld world) =>
        [.. world.Store.Calls.Where(call => call.What == "hold").Select(call => (HoldRequest)call.Request!)];

    [Fact]
    public async Task A_round_goes_from_the_invitation_to_the_result_and_the_table_pays_what_the_rules_say()
    {
        var dealing = new PlannedShuffle();
        await using var world = await TableWorld.CreateAsync(new MauBinhGame(global::Games.MauBinh.MauBinhVariants.FlatScoopsGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin), Stake, seats: 4, random: dealing);
        var owner = await world.SitAsync(1001);
        var dragon = await world.SitAsync(1002);
        var flushes = await world.SitAsync(1003);
        var watcher = await world.SitAsync(1004);
        TestSeat[] everybody = [owner, dragon, flushes, watcher];
        var coins = world.Store.Total;

        // Every page is invited; "ready" is a mark, the owner's too; two marks count 7 s down on every page.
        Assert.All(everybody, seat => Assert.Single(seat.Watch.Of(TableWire.ReadyInvite)));
        await world.ReadyAsync(owner);
        await world.ReadyAsync(dragon);
        Assert.All(everybody, seat => Assert.Equal(7_000L, (long)Assert.Single(seat.Watch.Of(MauBinhWire.Countdown))["T"]!));
        await world.ReadyAsync(flushes);
        dealing.Plan(Cards(Plain + " " + Dragon + " " + Flushes));
        await world.AdvanceAsync(Countdown - Instant);
        Assert.Empty(Holds(world));

        // The countdown runs out: the three ready seats are held for two hundred stakes each, out of what they hold.
        await world.AdvanceAsync(Instant);
        var hold = Assert.Single(Holds(world));
        Assert.Equal([1001L, 1002L, 1003L], hold.Seats.Select(seat => seat.PlayerId));
        Assert.Equal((200 * Stake, 200), (hold.Hold, hold.RakeBasisPoints));
        Assert.Equal(0, dealing.Left);

        // Each its own thirteen, as dealt; the seat that watches the 600 with none, so its page draws the round.
        Assert.Equal(Codes(Plain), CodesOf(Assert.Single(owner.Watch.Of(MauBinhWire.Deal))["cs"]));
        Assert.Equal(Codes(Dragon), CodesOf(Assert.Single(dragon.Watch.Of(MauBinhWire.Deal))["cs"]));
        Assert.Equal(Codes(Flushes), CodesOf(Assert.Single(flushes.Watch.Of(MauBinhWire.Deal))["cs"]));
        Assert.Equal("""{"cmd":600,"cs":[],"lpi":["1001","1002","1003"]}""", Assert.Single(watcher.Watch.Of(MauBinhWire.Deal)).ToJsonString());

        // Done: the fact to every page, no card.
        await world.SayAsync(owner, MauBinhWire.Arranged, Body(MauBinhWire.Arranged, Codes(Plain)));
        Assert.All(everybody, seat => Assert.Equal("""{"cmd":603,"uid":"1001","iar":true}""", Assert.Single(seat.Watch.Of(MauBinhWire.Arranged)).ToJsonString()));

        // A dragon declared: its code to the declarer alone.
        await world.SayAsync(dragon, MauBinhWire.Declare, Body(MauBinhWire.Declare, Codes(Dragon)));
        Assert.Equal("""{"cmd":603,"uid":"1002","iar":true,"r":10}""", dragon.Watch.Of(MauBinhWire.Arranged)[^1].ToJsonString());
        Assert.All(new[] { owner, flushes, watcher }, seat => Assert.Equal("""{"cmd":603,"uid":"1002","iar":true}""", seat.Watch.Of(MauBinhWire.Arranged)[^1].ToJsonString()));
        Assert.DoesNotContain(world.Store.Calls, call => call.What == "settle");

        // The last seat done ends the round at once. The dragon takes 50 chi from each; the flushes beat the plain rows in
        // all three and scoop them: 3 + 3. The dragon alone wins money: 2 % of its 100,000 is the rake.
        await world.SayAsync(flushes, MauBinhWire.Arranged, Body(MauBinhWire.Arranged, Codes(Flushes)));
        Assert.Equal(
            (1_000_000L - 56_000, 1_000_000L + 98_000, 1_000_000L - 44_000, 1_000_000L),
            (world.Store.MainOf(1001), world.Store.MainOf(1002), world.Store.MainOf(1003), world.Store.MainOf(1004)));
        Assert.Equal((0L, 0L, 0L), (world.Store.StackOf(1001), world.Store.StackOf(1002), world.Store.StackOf(1003)));
        Assert.Equal(2_000L, world.Store.HouseRake);
        Assert.Equal(coins, world.Store.Total);

        // One 602 to every page, the watcher's too: every card now, and what the settlement wrote.
        var result = Assert.Single(owner.Watch.Of(MauBinhWire.Finish)).ToJsonString();
        Assert.All(everybody, seat => Assert.Equal(result, Assert.Single(seat.Watch.Of(MauBinhWire.Finish)).ToJsonString()));
        var shown = Assert.Single(owner.Watch.Of(MauBinhWire.Finish))["ps"]!.AsArray().ToDictionary(p => (string)p!["uid"]!);
        Assert.Equal((-56_000L, 944_000L), (Number(shown["1001"]!["mX"]), Number(shown["1001"]!["m"])));
        Assert.Equal((98_000L, 1_098_000L, 10L), (Number(shown["1002"]!["mX"]), Number(shown["1002"]!["m"]), Number(shown["1002"]!["rr"])));
        Assert.Equal((-44_000L, 956_000L), (Number(shown["1003"]!["mX"]), Number(shown["1003"]!["m"])));
        Assert.Equal(Codes(Flushes), CodesOf(shown["1003"]!["cs"]));

        // The result phase over, every page is invited to the next round.
        await world.AdvanceAsync(MauBinhClock.ResultPhase(Settlement.Settle(
            [new SeatPlay(0, Arrangement.Of(Cards(Plain)), null), new SeatPlay(1, Arrangement.Of(Cards(Dragon)), NaturalKind.Dragon), new SeatPlay(2, Arrangement.Of(Cards(Flushes)), null)],
            FlatScoopsRules.Rules,
            Stake)));
        Assert.All(everybody, seat => Assert.Equal(2, seat.Watch.Of(TableWire.ReadyInvite).Count));
        Assert.Empty(world.Log.Errors);
    }

    [Fact]
    public async Task The_clock_lays_out_every_seat_still_arranging_the_round_is_paid_within_the_hold_and_every_idle_seat_is_stood_up()
    {
        var dealing = new PlannedShuffle();
        await using var world = await TableWorld.CreateAsync(new MauBinhGame(global::Games.MauBinh.MauBinhVariants.FlatScoopsGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin), Stake, seats: 4, random: dealing);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        var coins = world.Store.Total;
        await world.ReadyAsync(guest);
        dealing.Plan(Cards(Plain + " " + Flushes));

        // The owner's START deals at once, to itself and the seat that is ready.
        await world.SayAsync(owner, TableWire.StartNow);
        Assert.Equal([1001L, 1002L], Assert.Single(Holds(world)).Seats.Select(seat => seat.PlayerId));

        // The owner moved a card: that is nobody else's business, and it does not end the round. The guest does nothing.
        var moved = Codes(Plain);
        (moved[0], moved[12]) = (moved[12], moved[0]);
        await world.SayAsync(owner, MauBinhWire.Update, Body(MauBinhWire.Update, moved));
        Assert.Empty(guest.Watch.Of(MauBinhWire.Arranged));

        // A viewer sits down in mid-round (the owner, 2026-11-02): the two rows of the round read as arranging, its own as
        // not dealt in, no card — and the page's clock runs: what is left of the 60 s (the clock asked 63 s, nothing passed).
        var viewer = await world.SitAsync(1003);
        var watched = viewer.Watch.Of(TableWire.Snapshot)[^1];
        Assert.Equal((4L, 60_000L), (Number(watched["gS"]), Number(watched["rmT"])));
        Assert.Equal(["1001:True:2", "1002:True:2", "1003:False:0"], Rows(watched));
        Assert.Empty(CardArrays(watched));
        Assert.Null(watched["re"]);

        // The page's 60 s and the margin: nothing before 63 s, the result at 63 s — to the viewer too.
        await world.AdvanceAsync(TimeSpan.FromSeconds(63) - Instant);
        Assert.Empty(owner.Watch.Of(MauBinhWire.Finish));
        await world.AdvanceAsync(Instant);
        var result = Assert.Single(owner.Watch.Of(MauBinhWire.Finish));
        Assert.All(new[] { guest, viewer }, seat => Assert.Equal(result.ToJsonString(), Assert.Single(seat.Watch.Of(MauBinhWire.Finish)).ToJsonString()));

        // Laid out by the server: each seat's own cards, rows that are not fouled (no rr 1), and the money within the hold.
        foreach (var (seat, hand) in new[] { (owner, Plain), (guest, Flushes) })
        {
            var row = result["ps"]!.AsArray().Single(p => (string)p!["uid"]! == seat.Uid)!;
            Assert.Equal(Codes(hand).Order(), CodesOf(row["cs"]).Order());
            Assert.False(FlatScoopsRules.Rules.IsFouled(Arrangement.Of(CodesOf(row["cs"]).Select(code => new Card(code)))));
            Assert.Null(row["rr"]);
            Assert.True(Number(row["mX"]) >= -100 * Stake);
        }

        // In the result phase, a newcomer and a seat of the round that comes back both read gS 5 and the 602 to replay
        // (fi), from where the phase is.
        var phase = MauBinhClock.ResultPhase(Settlement.Settle(
            [new SeatPlay(0, AutoArrange.Best(Cards(Plain), FlatScoopsRules.Rules), null), new SeatPlay(1, AutoArrange.Best(Cards(Flushes), FlatScoopsRules.Rules), null)], FlatScoopsRules.Rules, Stake));
        phase = phase > TimeSpan.FromSeconds(7) ? phase : TimeSpan.FromSeconds(7);
        await world.AdvanceAsync(TimeSpan.FromSeconds(1));
        var newcomer = await world.SitAsync(1004);
        await world.DetachAsync(owner);
        owner = await world.RejoinAsync(owner);
        foreach (var seat in new[] { newcomer, owner })
        {
            var told = seat.Watch.Of(TableWire.Snapshot)[^1];
            Assert.Equal((5L, (long)(phase - TimeSpan.FromSeconds(1)).TotalMilliseconds), (Number(told["gS"]), Number(told["rmT"])));
            Assert.Equal(((JsonObject)result).ToJsonString(), told["fi"]!.ToJsonString());
            Assert.Equal(["1001:True:3", "1002:True:3", "1003:False:0", "1004:False:0"], Rows(told));

            // The money under each name is the balance the settlement wrote — what the 602 told as m: a page that replays
            // the result from fi leaves the number of its row (probe B3).
            foreach (var played in result["ps"]!.AsArray())
            {
                var row = told["ps"]!.AsArray().Single(row => (string)row!["uid"]! == (string)played!["uid"]!)!;
                Assert.Equal(Number(played!["m"]), Number(row["m"]));
            }
        }

        // The phase over: the guest, laid out by the machine and with no move of its own, is stood up — though it was not
        // the first seat the clock laid out; the owner, who moved a card, stays.
        await world.AdvanceAsync(phase - TimeSpan.FromSeconds(1));
        Assert.Equal(TableWords.PlayedNoMove, guest.LeaveWords);
        Assert.All(new[] { owner, viewer, newcomer }, seat => Assert.Null(seat.LeaveWords));
        Assert.Equal(coins + (2 * 1_000_000), world.Store.Total);
        Assert.Empty(world.Log.Errors);
    }

    /// <summary>Each row of a 202 as "uid:pi:pS".</summary>
    private static string[] Rows(JsonObject snapshot) =>
        [.. snapshot["ps"]!.AsArray().Select(row => $"{(string)row!["uid"]!}:{(bool)row["pi"]!}:{Number(row["pS"])}")];

    /// <summary>Tables played in one run, and rounds at each.</summary>
    private const int Tables = 300;

    private const int RoundsATable = 3;

    /// <summary>What every player of the run sits down with: no round of it can leave one short of a hold.</summary>
    private const long Funds = 50 * 300 * Stake;

    // Hands that ARE a Mậu Binh as dealt (Games.MauBinh.Tests.NaturalsTests): one is planted at a seat of a round in four.
    private static readonly string[] NaturalHands =
    [
        "As 2c 3d 4h 5s | 6s 7c 8d 9h Ts | Jc Qd Kh",
        "As Ac Kd Kh Qs | Qc Jd Jh Ts Tc | 9d 9h 2s",
        "As Ac Ad Kh Ks | Qc Qd Jh Js Tc | Td 9h 9s",
        "As Ks Qs Js 9s | Ac Kc Qc Jc 9c | 2s 3c 4s",
        "3s 4c 5d 6h 7s | 9c Td Jh Qs Kc | Ah 2d 3h",
        "2h 5h 9h Jh Kh | 3d 6d 8d Td Qd | 4c 7c 9c",
        "2s 3s 4s 5s 6s | 7s 8s 9s Ts Js | Qs Ks As",
    ];

    /// <summary>
    /// Tables of two to four players, a few rounds each, every page doing what pages do — arranging and sending it, moving
    /// cards, declaring (rightly and wrongly), arranging again, leaving the clock to it, its socket dropping and coming
    /// back. After every round, from what the sockets READ and what the store HOLDS:
    /// <list type="bullet">
    /// <item>no socket read a card it was not dealt before the 602 (every <c>cs</c> of every frame it read);</item>
    /// <item>the 602 is the same on every socket, and shows each seat the rows it sent, or the server's, never fouled;</item>
    /// <item>every <c>mX</c> and <c>m</c> is what the rules settle those rows at and what the store wrote; the house got the
    /// rake; no coin was made or lost; each hold was a hundred stakes for each other seat dealt in.</item>
    /// </list>
    /// </summary>
    [Fact]
    public async Task Rounds_at_real_tables_show_each_socket_only_its_own_cards_and_pay_what_the_rules_say()
    {
        var tally = new RunTally();
        for (var table = 0; table < Tables; table++)
        {
            await PlayTableAsync(seed: 20261027 + table, tally);
        }

        TestContext.Current.TestOutputHelper?.WriteLine(tally.ToString());
        Assert.Equal(Tables * RoundsATable, tally.Rounds + tally.Unplayed);
        Assert.All(
            new (string What, int Count)[]
            {
                ("rounds of 2", tally.Dealt[2]), ("rounds of 3", tally.Dealt[3]), ("rounds of 4", tally.Dealt[4]),
                ("watched rounds", tally.Watched), ("started by the owner", tally.Started), ("cards moved", tally.Moved),
                ("declared", tally.Declared), ("declarations refused", tally.Refused), ("arranged again", tally.Rearranged),
                ("laid out by the clock", tally.ByClock), ("fouled", tally.Fouled), ("scoops", tally.Scoops),
                ("scoops of all", tally.ScoopsOfAll), ("sockets back", tally.Back), ("seats stood up", tally.StoodUp), ("seats stood up not the first laid out", tally.StoodUpNotFirst), ("card arrays read", tally.CardArrays),
            },
            seen => Assert.True(seen.Count > 0, $"The run saw no {seen.What}: {tally}"));
    }

    private static async Task PlayTableAsync(int seed, RunTally tally)
    {
        var chance = new Random(seed);
        var dealing = new PlannedShuffle(otherwise: new Random(chance.Next()));
        await using var world = await TableWorld.CreateAsync(new MauBinhGame(global::Games.MauBinh.MauBinhVariants.FlatScoopsGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin), Stake, seats: 4, random: dealing);
        var count = 2 + chance.Next(3);
        var sockets = new List<TestSeat>();
        var nextPlayer = 1001L;
        for (var player = 0; player < count; player++)
        {
            sockets.Add(await world.SitAsync(nextPlayer++, balance: Funds));
        }

        // The last of three or four may only watch: it never says "ready". The first is the owner, while it sits.
        var watcher = count >= 3 && chance.Next(3) == 0 ? sockets[^1].PlayerId : 0;
        var owner = sockets[0].PlayerId;
        var coins = world.Store.Total;
        var from = sockets.ToDictionary(socket => socket, _ => 0);
        for (var round = 0; round < RoundsATable; round++)
        {
            foreach (var socket in sockets.Where(socket => socket.PlayerId != watcher).OrderBy(_ => chance.Next()))
            {
                await world.ReadyAsync(socket);
            }

            var players = sockets.Where(socket => socket.PlayerId != watcher).OrderBy(socket => socket.Place).ToList();
            if (chance.Next(4) == 0)
            {
                // A Mậu Binh as dealt for one of them; the others' cards at random.
                var natural = Cards(NaturalHands[chance.Next(NaturalHands.Length)]);
                var rest = Enumerable.Range(0, Card.DeckSize).Select(code => new Card(code)).Except(natural).OrderBy(_ => chance.Next()).ToList();
                var at = chance.Next(players.Count);
                dealing.Plan(Enumerable.Range(0, players.Count).SelectMany(index => index == at ? natural : rest.Skip(13 * (index < at ? index : index - 1)).Take(13)));
            }

            var rake = world.Store.HouseRake;
            if (chance.Next(3) == 0 && sockets[0].PlayerId == owner)
            {
                await world.SayAsync(sockets[0], TableWire.StartNow);
                tally.Started++;
            }
            else
            {
                await world.AdvanceAsync(Countdown);
            }

            var hold = Holds(world)[round];
            Assert.Equal(0, dealing.Left);
            Assert.Equal(players.Select(socket => socket.PlayerId), hold.Seats.Select(seat => seat.PlayerId));
            Assert.Equal((players.Count - 1) * 100 * Stake, hold.Hold);
            var seats = players.ToDictionary(socket => socket.PlayerId, socket => new SeatState(socket, CodesOf(socket.Watch.Of(MauBinhWire.Deal)[^1]["cs"])));
            tally.Dealt[players.Count]++;
            tally.Watched += watcher == 0 ? 0 : 1;

            var byClock = await ArrangeAsync(world, chance, seats, sockets, from, tally);
            var shown = Result(seats, sockets, tally);
            var settlement = Settlement.Settle(
                [.. shown.Select(row => new SeatPlay(
                    seats[long.Parse((string)row["uid"]!, CultureInfo.InvariantCulture)].Socket.Place,
                    Arrangement.Of(CodesOf(row["cs"]).Select(code => new Card(code))),
                    Natural(row)))],
                FlatScoopsRules.Rules,
                Stake);
            foreach (var seat in settlement.Seats)
            {
                var player = players.Single(socket => socket.Place == seat.Seat).PlayerId;
                var row = shown.Single(row => (string)row["uid"]! == TableWire.Uid(player));
                Assert.Equal((seat.Net, world.Store.MainOf(player)), (Number(row["mX"]), Number(row["m"])));
                Assert.Equal(0, world.Store.StackOf(player));
            }

            Assert.Equal(settlement.Rake, world.Store.HouseRake - rake);
            Assert.Equal(coins, world.Store.Total);
            tally.Scoops += settlement.Seats.Count(seat => seat.Scoop > 0);
            tally.ScoopsOfAll += settlement.Seats.Count(seat => seat.ScoopAll > 0);
            tally.Fouled += settlement.Seats.Count(seat => seat.Code == Naturals.FouledCode);

            await world.AdvanceAsync(MauBinhClock.ResultPhase(settlement));

            // Every frame each socket read this round, but the 602: no card in it that is not its own.
            foreach (var socket in sockets)
            {
                Scan(socket, seats.TryGetValue(socket.PlayerId, out var state) ? state.Hand : [], from, tally);
            }

            // The frame stands up every seat of the round that the machine moved for and that made no move of its own
            // (TableWords.PlayedNoMove): each seat the clock laid out — the first named as the machine's move, the others
            // as its moves also made in that step (seam 2 revision 4).
            var laidOut = byClock ? seats.Values.Where(seat => !seat.Done).OrderBy(seat => seat.Socket.Place).ToList() : [];
            var stoodUp = 0;
            foreach (var socket in sockets.ToList())
            {
                if (laidOut.FirstOrDefault(seat => seat.Socket == socket) is { Moved: false } idle)
                {
                    Assert.Equal(TableWords.PlayedNoMove, socket.LeaveWords);
                    sockets.Remove(socket);
                    stoodUp++;
                    tally.StoodUp++;
                    tally.StoodUpNotFirst += idle == laidOut[0] ? 0 : 1;
                }
                else
                {
                    Assert.Null(socket.LeaveWords);
                }
            }

            tally.Rounds++;
            if (sockets.Count == 0)
            {
                // Everybody was stood up: the table is empty, and an empty table closes. Its run ends here.
                Assert.True(world.Table.Glance.Closed);
                tally.Emptied++;
                tally.Unplayed += RoundsATable - round - 1;
                break;
            }

            for (; stoodUp > 0; stoodUp--)
            {
                sockets.Add(await world.SitAsync(nextPlayer++, balance: Funds));
                coins += Funds;
            }
        }

        Assert.Empty(world.Log.Errors);
    }

    /// <summary>The seats do what pages do, in a random order, until the round is shown or the clock is left to it.</summary>
    /// <returns>Whether the clock ended the round.</returns>
    private static async Task<bool> ArrangeAsync(TableWorld world, Random chance, Dictionary<long, SeatState> seats, List<TestSeat> sockets, Dictionary<TestSeat, int> from, RunTally tally)
    {
        for (var step = 0; step < 3 * seats.Count && !Shown(seats); step++)
        {
            var seat = seats.Values.ElementAt(chance.Next(seats.Count));
            int[] Shuffled() => [.. seat.Hand.OrderBy(_ => chance.Next())];
            switch (chance.Next(8))
            {
                case 0:
                    await SendAsync(MauBinhWire.Arranged, Shuffled());
                    break;
                case 1:
                    await SendAsync(MauBinhWire.Arranged, [.. AutoArrange.Best([.. seat.Hand.Select(code => new Card(code))], FlatScoopsRules.Rules).Codes]);
                    break;
                case 2:
                    await SendAsync(MauBinhWire.Arranged, seat.Hand);
                    break;
                case 3:
                    var moved = Shuffled();
                    await world.SayAsync(seat.Socket, MauBinhWire.Update, Body(MauBinhWire.Update, moved));
                    if (!seat.Done)
                    {
                        (seat.Current, seat.Moved) = (moved, true);
                        tally.Moved++;
                    }

                    break;
                case 4:
                    // As dealt: a Mậu Binh when one was planted there, and refused otherwise (almost always).
                    var natural = Naturals.Of(Arrangement.Of(seat.Hand.Select(code => new Card(code))));
                    var refusals = seat.Socket.Watch.Of(1).Count;
                    await world.SayAsync(seat.Socket, MauBinhWire.Declare, Body(MauBinhWire.Declare, seat.Hand));
                    seat.Moved = true; // refused or not, a step of the seat's own
                    if (seat.Done)
                    {
                        break;
                    }

                    if (natural is null)
                    {
                        Assert.Equal("""{"cmd":1,"c":600}""", Assert.Single(seat.Socket.Watch.Of(1).Skip(refusals)).ToJsonString());
                        tally.Refused++;
                    }
                    else
                    {
                        (seat.Current, seat.Done, seat.Natural) = (seat.Hand, true, natural);
                        tally.Declared++;
                    }

                    break;
                case 5:
                    await world.SayAsync(seat.Socket, MauBinhWire.Rearrange, Body(MauBinhWire.Rearrange));
                    if (seat.Done && seat.Natural is null)
                    {
                        (seat.Done, seat.Moved) = (false, true);
                        tally.Rearranged++;
                    }

                    break;
                case 6:
                    // The socket drops and the page comes back: the table as it is, its own rows as it last laid them out.
                    if (Shown(seats))
                    {
                        break;
                    }

                    await world.DetachAsync(seat.Socket);
                    Scan(seat.Socket, seat.Hand, from, tally);
                    var back = await world.RejoinAsync(seat.Socket);
                    sockets[sockets.IndexOf(seat.Socket)] = back;
                    from[back] = 0;
                    var resumed = back.Watch.Of(TableWire.Snapshot)[^1];
                    Assert.True((bool)resumed["re"]!);
                    Assert.Equal(seat.Current, CodesOf(Assert.Single(CardArrays(resumed))));
                    seat.Socket = back;
                    tally.Back++;
                    break;
                default:
                    break;
            }

            async Task SendAsync(long command, int[] codes)
            {
                await world.SayAsync(seat.Socket, command, Body(command, codes));
                if (!seat.Done)
                {
                    (seat.Current, seat.Done, seat.Moved) = (codes, true, true);
                }
            }
        }

        if (Shown(seats))
        {
            return false;
        }

        await world.AdvanceAsync(TimeSpan.FromSeconds(63));
        tally.ByClock++;
        return true;
    }

    /// <summary>The 602 every socket read alike; each seat shows the rows it sent, or the server's, from its own cards.</summary>
    private static JsonObject[] Result(Dictionary<long, SeatState> seats, List<TestSeat> sockets, RunTally tally)
    {
        var first = seats.Values.First().Socket.Watch.Of(MauBinhWire.Finish)[^1];
        Assert.All(sockets, socket => Assert.Equal(first.ToJsonString(), socket.Watch.Of(MauBinhWire.Finish)[^1].ToJsonString()));
        JsonObject[] shown = [.. first["ps"]!.AsArray().Select(row => row!.AsObject())];
        Assert.Equal(seats.Count, shown.Length);
        foreach (var seat in seats.Values)
        {
            var row = shown.Single(row => (string)row["uid"]! == seat.Socket.Uid);
            var rows = CodesOf(row["cs"]);
            Assert.Equal(seat.Hand.Order(), rows.Order());
            if (seat.Done)
            {
                Assert.Equal(seat.Current, rows);
                Assert.Equal(seat.Natural, Natural(row));
            }
            else
            {
                Assert.False(FlatScoopsRules.Rules.IsFouled(Arrangement.Of(rows.Select(code => new Card(code)))));
                tally.Laid++;
            }
        }

        return shown;
    }

    private static bool Shown(Dictionary<long, SeatState> seats) => seats.Values.All(seat => seat.Done);

    /// <summary>The frames the socket read since <paramref name="from"/> says, but a 602: every card in them is one of <paramref name="own"/>.</summary>
    private static void Scan(TestSeat socket, int[] own, Dictionary<TestSeat, int> from, RunTally tally)
    {
        foreach (var frame in socket.Watch.Frames.Skip(from.GetValueOrDefault(socket)))
        {
            if (frame[1] is JsonObject body && Number(body["cmd"]) == MauBinhWire.Finish)
            {
                continue;
            }

            foreach (var cards in CardArrays(frame))
            {
                tally.CardArrays += cards.Count > 0 ? 1 : 0;
                Assert.True(CodesOf(cards).All(own.Contains), $"Player {socket.PlayerId} read {cards.ToJsonString()} before the result: {frame.ToJsonString()}");
            }
        }

        from[socket] = socket.Watch.Frames.Count;
    }

    private static long Number(JsonNode? node) =>
        Platform.GameHost.Realtime.FrameValues.TryInteger(node, out var value) ? value : throw new Xunit.Sdk.XunitException($"{node?.ToJsonString() ?? "nothing"} is no whole number.");

    /// <summary>The Mậu Binh a 602 row shows (its <c>rr</c>, but 1: a fouled hand), or null.</summary>
    private static NaturalKind? Natural(JsonObject row) =>
        row["rr"] is { } code && Number(code) != Naturals.FouledCode ? (NaturalKind)Number(code) : null;

    /// <summary>Every <c>cs</c> anywhere in a frame.</summary>
    private static List<JsonArray> CardArrays(JsonNode? node)
    {
        var found = new List<JsonArray>();
        Walk(node);
        return found;

        void Walk(JsonNode? at)
        {
            switch (at)
            {
                case JsonObject body:
                    foreach (var (key, value) in body)
                    {
                        if (key == "cs" && value is JsonArray cards)
                        {
                            found.Add(cards);
                        }
                        else
                        {
                            Walk(value);
                        }
                    }

                    break;
                case JsonArray items:
                    foreach (var item in items)
                    {
                        Walk(item);
                    }

                    break;
            }
        }
    }

    /// <summary>A seat of the round as its page knows it: its cards, its rows, whether it sent them, its Mậu Binh.</summary>
    private sealed class SeatState(TestSeat socket, int[] hand)
    {
        public TestSeat Socket { get; set; } = socket;

        public int[] Hand { get; } = hand;

        public int[] Current { get; set; } = hand;

        public bool Done { get; set; }

        public NaturalKind? Natural { get; set; }

        /// <summary>A command of its own made a step of the round (what the frame counts as the seat's own move).</summary>
        public bool Moved { get; set; }
    }

    private sealed class RunTally
    {
        public int Rounds { get; set; }

        public int[] Dealt { get; } = new int[5];

        public int Watched { get; set; }

        public int Started { get; set; }

        public int Moved { get; set; }

        public int Declared { get; set; }

        public int Refused { get; set; }

        public int Rearranged { get; set; }

        public int ByClock { get; set; }

        public int Laid { get; set; }

        public int Fouled { get; set; }

        public int Scoops { get; set; }

        public int ScoopsOfAll { get; set; }

        public int Back { get; set; }

        public int StoodUp { get; set; }

        public int StoodUpNotFirst { get; set; }

        public int Emptied { get; set; }

        public int Unplayed { get; set; }

        public int CardArrays { get; set; }

        public override string ToString() => new StringBuilder()
            .Append(CultureInfo.InvariantCulture, $"rounds {Rounds} (2: {Dealt[2]}, 3: {Dealt[3]}, 4: {Dealt[4]}), watched {Watched}, started by the owner {Started}, ")
            .Append(CultureInfo.InvariantCulture, $"moved {Moved}, declared {Declared}, refused {Refused}, arranged again {Rearranged}, by the clock {ByClock} ({Laid} seats laid out), ")
            .Append(CultureInfo.InvariantCulture, $"fouled {Fouled}, scoops {Scoops}, scoops of all {ScoopsOfAll}, sockets back {Back}, stood up {StoodUp} ({StoodUpNotFirst} not the first laid out, {Emptied} tables emptied, {Unplayed} rounds unplayed), card arrays read {CardArrays}")
            .ToString();
    }
}
