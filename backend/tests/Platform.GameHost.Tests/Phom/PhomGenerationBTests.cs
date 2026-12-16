using System.Collections.Immutable;
using System.Text;
using System.Text.Json.Nodes;
using Games.Phom;
using Games.Phom.RisingEats;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.GameHost.Games.Phom;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Phom;
using Platform.Protocol.Tables;
using static Platform.GameHost.Tests.Phom.PhomCards;

namespace Platform.GameHost.Tests.Phom;

/// <summary>
/// Phỏm 2008 at a real table on the generation-B wire (docs/cong/go88/HOP-DONG-PHOM.md §8, §10, §19; the portal lead's route C, 2026-12-15).
/// The 853's <c>fP.m</c> is the eater's balance as the table's own snapshots of the same round show it on that seat's row — given to the
/// round by the table at its deal (<see cref="IShownBalancesRound"/>), steered or not —, and never a number the round makes up: a round
/// on this wire that was not given it refuses to tell the eat. A win by a lay or a send down to one card ends the round there and then
/// (H3): its 854 or 856, the 855, and nothing of a turn after it — no 851, no 852, no move of the machine. Sunwin's 853 keeps every byte
/// at a table that gives its rounds those numbers too.
/// </summary>
public sealed class PhomGenerationBTests
{
    private const long Stake = 1_000;

    // The table's three players, lowest id first: each has a balance of its own, so a balance of the wrong seat shows.
    private static readonly (long Player, long Balance)[] Players = [(1001, 10_000_000), (1002, 7_000_000), (1003, 5_000_000)];

    private const long Watcher = 1004;

    // RisingEatsTests' ThreeSeats: A (1001) first; B (1002) eats A's K♠ as its final card in the laying turns, next to K♦ K♥; C (1003)
    // holds 2♠ 2♣ 2♦ · 5♥…9♥ and K♣, and draws 10♥ in its laying turn.
    private static readonly string[] Hands = ["Ks 4c 7d 10s 2h 5c 8d Jh Ah 6s", "Kd Kh 3h 3d 8c 9d 4s Jc Ac", "2s 2c 2d 5h 6h 7h 8h 9h Kc"];

    private const string StockTo10h = "As 3s 5s 8s 6c 7c 9c 4d Js 10h";

    private static PhomGame RisingOn(TableWireKind wire) => new(PhomVariants.RisingEatsGameId, wire);

    /// <summary>
    /// L-P1 and H3 on the generation-B wire, through a deal of the game's own and through one the levers steered: B comes back before it
    /// eats and C after, somebody sits down to watch; every 853 any socket reads says the m that B's row says in every snapshot of the
    /// round (202) — its balance, the round's hold in it —, and −mX at A. C wins by a lay or a send down to one card: the round ends on
    /// it — no 851, no 852 after —, the clock of the turn is gone and the machine never moves, however long the table then waits.
    /// </summary>
    [Theory]
    [InlineData(false, "lay", RoundEnding.LaidWin)]
    [InlineData(false, "send", RoundEnding.SentWin)]
    [InlineData(true, "lay", RoundEnding.LaidWin)]
    public async Task An_eat_shows_the_eaters_balance_as_its_row_shows_it_and_a_win_by_one_card_left_ends_the_round_there(bool steered, string how, RoundEnding ending)
    {
        var levers = new SteerEveryDeal();
        await using var world = await TableWorld.CreateAsync(
            steered ? new ScriptedSteerablePhom(RisingOn(TableWireKind.GenerationB), Hands, StockTo10h) : new ScriptedPhom(RisingOn(TableWireKind.GenerationB), Hands, StockTo10h),
            Stake,
            4,
            dealer: steered ? new TableDealer(levers, NullLogger.Instance) : null,
            wire: TableWireKind.GenerationB);
        var seats = new List<TestSeat>();
        foreach (var (player, balance) in Players)
        {
            seats.Add(await world.SitAsync(player, balance));
        }

        await world.AdvanceAsync(TimeSpan.FromSeconds(1));
        foreach (var seat in seats.Skip(1))
        {
            await world.SayAsync(seat, TableWire.Ready);
        }

        await world.SayAsync(seats[0], TableWire.Ready);
        var hold = (HoldRequest)Assert.Single(world.Store.Calls, call => call.What == "hold").Request!;
        Assert.Equal(steered ? 1 : 0, levers.Steered.Count);
        var sockets = seats.Select(seat => seat.Watch).ToList();
        async Task Say(int at, long command, string cards = "")
        {
            var codes = new JsonArray([.. S(cards).Select(card => (JsonNode?)JsonValue.Create((long)card.Code))]);
            await world.SayAsync(seats[at], command, command == PhomWire.Discard ? new JsonObject { ["cs"] = codes.Single()!.DeepClone() }
                : command is PhomWire.Lay or PhomWire.Send ? new JsonObject { ["cs"] = codes }
                : []);
            Assert.True(seats[at].Errors.Count == 0, $"{command} {cards}: {string.Join(" | ", seats[at].Errors)}");
        }

        await Say(0, PhomWire.Discard, "10s");
        var next = 1;
        foreach (var card in new[] { "As", "3s", "5s", "8s", "6c", "7c", "9c", "4d" })
        {
            await Say(next, PhomWire.Draw);
            await Say(next, PhomWire.Discard, card);
            next = (next + 1) % 3;
        }

        // Somebody sits down to watch, and B comes back, both before the eat.
        var watcher = await world.SitAsync(Watcher, 3_000_000);
        await world.PastQuietAsync();
        seats[1] = await world.RejoinAsync(seats[1]);
        await world.PastQuietAsync();
        sockets.AddRange([watcher.Watch, seats[1].Watch]);

        await Say(0, PhomWire.Draw);
        await Say(0, PhomWire.Discard, "Ks");
        await Say(1, PhomWire.Eat);
        seats[2] = await world.RejoinAsync(seats[2]);
        await world.PastQuietAsync();
        sockets.Add(seats[2].Watch);
        await Say(1, PhomWire.Lay);
        await Say(1, PhomWire.Discard, "Ac");
        await Say(2, PhomWire.Draw);
        if (how == "lay")
        {
            await Say(2, PhomWire.Lay, "2s 2c 2d 5h 6h 7h 8h 9h 10h");
        }
        else
        {
            await Say(2, PhomWire.Lay, "2s 2c 2d 5h 6h 7h 8h 9h");
            await Say(2, PhomWire.Send, "Kc");
        }

        var settle = (SettleRequest)Assert.Single(world.Store.Calls, call => call.What == "settle").Request!;
        Assert.Equal(hold.RoundId, settle.RoundId);

        // H3: however long the table waits now, nothing of a turn comes — the round ended on C's move: on every socket that saw it,
        // its 854 or 856 is the last move told, and the 855 the one frame of the game after it.
        await world.AdvanceAsync(PhomClock.FirstTurn + PhomClock.Turn);
        var record = RoundTranscript.Decode(settle.RecordFormat, settle.Record.Span);
        Assert.DoesNotContain(record.Moves, move => move.ByMachine);
        Assert.Equal(ending, record.Replay(RisingEatsRules.Rules).Outcome!.Ending);
        Assert.Equal(1, world.Store.Calls.Count(call => call.What == "settle"));
        foreach (var watch in new[] { seats[0].Watch, seats[1].Watch, seats[2].Watch, watcher.Watch })
        {
            var games = watch.Frames.Select(Command).Where(command => command is >= PhomWire.Deal and <= PhomWire.Declare).ToList();
            var won = games.FindLastIndex(command => command == (how == "lay" ? PhomWire.Lay : PhomWire.Send));
            Assert.True(won >= 0 && games.Skip(won + 1).SequenceEqual([PhomWire.Finish]), $"after the win: {string.Join(", ", games.Skip(won + 1))}");
        }

        // Every snapshot of the round shows B's row at 7,000,000 — what B owns at the table, the hold in it — and every 853 says so.
        var shownRows = sockets.SelectMany(watch => watch.Of(TableWire.Snapshot)).Where(body => body.ContainsKey("cP"))
            .Select(body => body["ps"]!.AsArray().Single(row => (string)row!["uid"]! == "1002")!["m"]!.GetValue<long>()).ToList();
        Assert.True(shownRows.Count >= 3, $"{shownRows.Count} snapshots of the round read");
        Assert.All(shownRows, shown => Assert.Equal(7_000_000, shown));
        var eats = sockets.SelectMany(watch => watch.Of(PhomWire.Eat)).ToList();
        Assert.Equal(4, eats.Count);
        Assert.All(eats, eat =>
        {
            var paid = eat["fP"]!.AsObject();
            Assert.Equal(("1002", "1001", 4_000L, 7_000_000L, -4_000L), ((string)paid["uid"]!, (string)paid["puid"]!, (long)paid["mX"]!, (long)paid["m"]!, (long)paid["lm"]!));
        });

        // 851 says pS 4. The watcher read the round's snapshot as it sat down, then the plain one of the waiting table once the result
        // was over: only the round's own draws a row as dealt. The result lays no meld twice.
        Assert.All(sockets.SelectMany(watch => watch.Of(PhomWire.Turn)), turn => Assert.Equal(4, (long)turn["fP"]!["pS"]!));
        var watcherSnapshots = watcher.Watch.Of(TableWire.Snapshot).ToList();
        Assert.Equal([true, false], watcherSnapshots.Select(body => body.ContainsKey("cP")));
        Assert.Equal([true, true, true, false], watcherSnapshots[0]["ps"]!.AsArray().Select(row => (bool)row!["pi"]!));
        Assert.All(watcherSnapshots.Where(body => !body.ContainsKey("cP")).SelectMany(body => body["ps"]!.AsArray()), row => Assert.False((bool)row!["pi"]!));
        foreach (var watch in new[] { seats[0].Watch, seats[1].Watch, seats[2].Watch, watcher.Watch })
        {
            var finished = Assert.Single(watch.Of(PhomWire.Finish));
            Assert.Equal("""{"uid":"1003","pS":6,"lCs":[]}""", finished["fP"]!.ToJsonString());
            Assert.Equal(
                [("1001", 0L), ("1002", 12L), ("1003", 7L)],
                finished["ps"]!.AsArray().Select(row => ((string)row!["uid"]!, (long)row["fT"]!)));
            Assert.DoesNotContain("ps.mes", FrameAssert.Keys(finished));
        }

        Assert.Empty(world.Log.Errors);
    }

    /// <summary>
    /// Route C's bound: a round on the generation-B wire that the table did not give its balances never tells an eat — the step throws, no
    /// frame with a number of nobody's (its page would write NaN). The table gives them to every round it deals
    /// (PhomPlugInTests: <c>Every_round_the_tables_deal_is_given_its_balances</c>); Sunwin's rounds never need them. A round takes them
    /// once, before it begins, one from zero for every seat of the deal, and they go into no record.
    /// </summary>
    [Fact]
    public void A_round_on_the_generation_b_wire_takes_the_balances_once_before_it_begins_and_tells_no_eat_without_them()
    {
        var request = new DealRequest([new(0, 1001), new(1, 1002), new(2, 1003)], Stake, Memory: null);
        var deal = DealOf(0, [(0, Hands[0]), (1, Hands[1]), (2, Hands[2])], StockTo10h);
        var bare = PhomRound.Dealt(request, deal, 200, RisingEatsRules.Rules, TableWireKind.GenerationB);
        var given = (PhomRound)bare.WithShownBalances([10_000_000, 7_000_000, 5_000_000]);

        Assert.Throws<InvalidOperationException>(() => given.WithShownBalances([1, 2, 3]));
        Assert.Throws<ArgumentException>(() => bare.WithShownBalances([1, 2]));
        Assert.Throws<ArgumentException>(() => bare.WithShownBalances([1, -2, 3]));
        Assert.Throws<ArgumentException>(() => bare.WithShownBalances(default));
        var begun = Assert.IsType<RoundStep.Moved>(bare.Begin()).Next;
        Assert.Throws<InvalidOperationException>(() => ((PhomRound)begun).WithShownBalances([1, 2, 3]));

        // The same moves to B's eat under the round with balances, without them, and on Sunwin's wire without them.
        ITableRound Play(PhomRound round)
        {
            ITableRound at = Assert.IsType<RoundStep.Moved>(round.Begin()).Next;
            at = Moved(at.Handle(0, PhomWire.Discard, Card("10s")));
            var seat = 1;
            foreach (var card in new[] { "As", "3s", "5s", "8s", "6c", "7c", "9c", "4d" })
            {
                at = Moved(at.Handle(seat, PhomWire.Draw, []));
                at = Moved(at.Handle(seat, PhomWire.Discard, Card(card)));
                seat = (seat + 1) % 3;
            }

            at = Moved(at.Handle(0, PhomWire.Draw, []));
            return Moved(at.Handle(0, PhomWire.Discard, Card("Ks")));
        }

        var withBalances = Play(given);
        var eaten = Assert.IsType<RoundStep.Moved>(withBalances.Handle(1, PhomWire.Eat, []));
        Assert.All(
            eaten.Tell.Select(told => told switch { Narration.AllExcept all => all.Frame.ToWire(), Narration.Private own => own.Frame.ToWire(), _ => throw new InvalidOperationException() }),
            frame => Assert.Equal(7_000_000, (long)frame[1]!["fP"]!["m"]!));
        var unbalanced = Play(bare);
        Assert.Throws<InvalidOperationException>(() => unbalanced.Handle(1, PhomWire.Eat, []));
        var sunwin = Play(PhomRound.Dealt(request, deal, 200, RisingEatsRules.Rules, TableWireKind.Sunwin));
        Assert.IsType<RoundStep.Moved>(sunwin.Handle(1, PhomWire.Eat, []));

        // The balances are for the 853 alone: the record so far (IRecordedRound, the admin's live view) is the same bytes without them.
        Assert.Equal(
            Convert.ToHexString(((IRecordedRound)unbalanced).RecordSoFar().Bytes.Span),
            Convert.ToHexString(((IRecordedRound)withBalances).RecordSoFar().Bytes.Span));
    }

    /// <summary>
    /// Sunwin's 853 keeps every byte, in both codecs, at a table that now gives every round its balances: B eats A's K♠ under Sunwin's
    /// rules (8), and every other socket reads the frame PhomFramesTests pins — no <c>m</c>, no <c>lm</c>; the eater's own carries its
    /// suggestions beside the same <c>fP</c>.
    /// </summary>
    [Fact]
    public async Task Sunwins_853_keeps_every_byte_at_a_table_that_gives_its_rounds_their_balances()
    {
        await using var world = await TableWorld.CreateAsync(
            new ScriptedPhom(new PhomGame(PhomVariants.FlatEatsGameId, TableWireKind.Sunwin), Hands, StockTo10h), Stake, 4);
        var seats = new List<TestSeat>();
        foreach (var (player, balance) in Players)
        {
            seats.Add(await world.SitAsync(player, balance));
        }

        await world.AdvanceAsync(TimeSpan.FromSeconds(1));
        foreach (var seat in seats.Skip(1))
        {
            await world.SayAsync(seat, TableWire.Ready);
        }

        await world.SayAsync(seats[0], TableWire.Ready);
        await world.SayAsync(seats[0], PhomWire.Discard, Card("10s"));
        var next = 1;
        foreach (var card in new[] { "As", "3s", "5s", "8s", "6c", "7c", "9c", "4d" })
        {
            await world.SayAsync(seats[next], PhomWire.Draw);
            await world.SayAsync(seats[next], PhomWire.Discard, Card(card));
            next = (next + 1) % 3;
        }

        await world.SayAsync(seats[0], PhomWire.Draw);
        await world.SayAsync(seats[0], PhomWire.Discard, Card("Ks"));
        await world.SayAsync(seats[1], PhomWire.Eat);
        Assert.All(seats, seat => Assert.Empty(seat.Errors));

        const string Json = """[5,{"cmd":853,"fP":{"uid":"1002","puid":"1001","mX":4000},"cs":48,"ic":true}]""";
        const string MessagePack = "92-05-84-A3-63-6D-64-CD-03-55-A2-66-50-83-A3-75-69-64-A4-31-30-30-32-A4-70-75-69-64-A4-31-30-30-31-A2-6D-58-CD-0F-A0-A2-63-73-30-A2-69-63-C3";
        foreach (var seat in new[] { seats[0], seats[2] })
        {
            var at = Enumerable.Range(0, seat.Watch.Frames.Count).Single(index => Command(seat.Watch.Frames[index]) == PhomWire.Eat);
            Assert.Equal(Json, Encoding.UTF8.GetString(seat.Watch.JsonBytes[at]));
            Assert.Equal(MessagePack, BitConverter.ToString(seat.Watch.Bytes[at]));
        }

        var own = Assert.Single(seats[1].Watch.Of(PhomWire.Eat));
        Assert.Equal("""{"uid":"1002","puid":"1001","mX":4000}""", own["fP"]!.ToJsonString());
        Assert.Equal(["cmd", "fP", "cs", "ic", "sMs", "sAC"], own.Select(field => field.Key));
        Assert.Empty(world.Log.Errors);
    }

    private static JsonObject Card(string card) => new() { ["cs"] = (long)C(card).Code };

    private static ITableRound Moved(RoundStep step) => Assert.IsType<RoundStep.Moved>(step).Next;

    private static long? Command(JsonNode frame) => frame[1] is JsonObject body && body["cmd"] is JsonValue cmd && cmd.TryGetValue<long>(out var value) ? value : null;

    /// <summary>The levers at 100 % for every deal: the seat of the lowest player on top, the others below.</summary>
    private sealed class SteerEveryDeal : IDealLevers
    {
        public List<DealSteered> Steered { get; } = [];

        public DealSteer? SteerFor(int gameId, ImmutableArray<DealtSeat> seats) => new(100, [.. seats.Select((_, at) => at == 0 ? 3 : 0)], null);

        void IDealLevers.Steered(DealSteered steered) => Steered.Add(steered);

        public Task RunAsync(CancellationToken stop) => Task.CompletedTask;
    }

    /// <summary>
    /// <see cref="ScriptedPhom"/> whose deals the levers may steer (<see cref="ISteerableDeal"/>): every deal it draws is the scripted one,
    /// and the round of the deal the levers choose is the game's own round of it.
    /// </summary>
    private sealed class ScriptedSteerablePhom(PhomGame game, string[] hands, string stock) : ITableGame, ISteerableDeal
    {
        public int GameId => game.GameId;

        public TableRules Rules => game.Rules;

        public IReadOnlySet<long> RoomCommands => game.RoomCommands;

        public ImmutableArray<string> NamedHands => [];

        public long HoldFor(long stake, int dealt) => game.HoldFor(stake, dealt);

        public string ParametersOf(DealRequest request) => game.ParametersOf(request);

        public ITableRound Deal(DealRequest request, IRandomSource random) => Round(request, Draw(request, random));

        public object Draw(DealRequest request, IRandomSource random)
        {
            var seats = request.Seats.OrderBy(seat => seat.PlayerId).ToList();
            return DealOf(seats[0].Seat, [.. seats.Select((seat, i) => (seat.Seat, hands[i]))], stock);
        }

        public ITableRound Round(DealRequest request, object drawn) => game.Round(request, drawn);

        public long Strength(object drawn, int seat) => game.Strength(drawn, seat);

        public bool Holds(object drawn, int seat, string named) => false;

        public JsonArray Snapshot(TableSnapshot table) => game.Snapshot(table);
    }
}
