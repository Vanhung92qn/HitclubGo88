using System.Globalization;
using System.Text.Json.Nodes;
using Games.Poker;
using Platform.Core.Identity;
using Platform.GameHost.Games.Poker;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Poker;
using Platform.Protocol.Tables;
using static Platform.GameHost.Tests.Poker.PokerKit;

namespace Platform.GameHost.Tests.Poker;

/// <summary>
/// Poker at real tables (docs/THIET-KE-POKER.md §7 B5): the real <see cref="TableActor"/> with the fake store of the table
/// stack and a recording socket for every binding. A round played as the client plays it — chips bought, "ready", the
/// countdown, the deal, the bets, the streets, the 752 after the settlement; the same round played again with other hidden
/// cards; then rounds by the hundred at random — seats that bet, send garbage, run out of time, come back on new sockets, sit
/// down in mid-round — and after each round everything every socket was told is read:
/// <list type="bullet">
/// <item><b>hidden cards</b>: every hole a frame shows a socket is its own seat's, or — in the 752 — a hand the showdown
/// made public; every board card a frame shows is one its street has turned, in order (a 753 adds its street's, never
/// more); no frame of any other kind carries a card at all;</item>
/// <item><b>money</b>: what the table handed the store is the rules' outcome of the round's own record (played again
/// here), every coin is where it was (main accounts, stacks and the house together), and the 752 says what the store
/// wrote — each seat's chips, its net, its main balance with its chips.</item>
/// </list>
/// </summary>
public sealed class PokerTableRunTests
{
    private const long Stake = 100;
    private const long Balance = 1_000_000;

    private static readonly TimeSpan Countdown = TimeSpan.FromSeconds(15);

    /// <summary>Longer than any clock a round asks for: a turn after the deal of nine seats is 4.06 s of animation and 21 s.</summary>
    private static readonly TimeSpan Turn = TimeSpan.FromSeconds(26);
    private static readonly TimeSpan ResultPhase = TimeSpan.FromMilliseconds(8_500);

    private static async Task<TableWorld> WorldAsync(IRandomSource random, int seats = 5, TableWireKind wire = TableWireKind.Sunwin)
    {
        var world = await TableWorld.CreateAsync(new PokerGame(wire), Stake, seats, random: random, wire: wire);
        world.Store.StackGames.Add(PokerWire.GameId);
        return world;
    }

    private static Task BuyAsync(TableWorld world, TestSeat seat, long amount) =>
        world.SayAsync(seat, TableWire.BuyIn, new JsonObject { ["m"] = amount });

    private static long[] Cards(JsonNode? cards) => [.. cards!.AsArray().Select(card => (long)card!)];

    private static long[] Codes(int[] cards) => [.. cards.Select(card => (long)card)];

    private static long Uid(JsonNode row) => long.Parse(row["uid"]!.GetValue<string>(), CultureInfo.InvariantCulture);

    [Fact]
    public async Task A_round_is_bought_into_counted_down_dealt_bet_street_by_street_and_settled_between_the_stacks()
    {
        int[] aces = H("A♠ A♥");
        int[] kings = H("K♠ K♥");
        int[] board = H("A♦ K♦ 7♥ 3♣ 9♠");
        await using var world = await WorldAsync(Dealing([aces, kings], board, button: 0));
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        var viewer = await world.SitAsync(1003);
        var total = world.Store.Total;

        // 699: chips bought from the main account, told to the whole table after the commit — m absolute. Below 40b the
        // whole buy-in is refused.
        await BuyAsync(world, owner, 3_900);
        Assert.Equal(0L, world.Store.StackOf(1001));
        await BuyAsync(world, owner, 10_000);
        await BuyAsync(world, guest, 5_000);
        Assert.Equal([10_000L, 5_000L], viewer.Watch.Of(TableWire.BuyIn).Select(body => (long)body["m"]!));
        Assert.Equal((990_000L, 10_000L), (world.Store.MainOf(1001), world.Store.StackOf(1001)));

        // Two seats ready: the countdown (754, T in ms); when it runs out the ready seats are dealt — the viewer is not.
        await world.PastQuietAsync();
        await world.ReadyAsync(owner);
        await world.ReadyAsync(guest);
        Assert.Equal(15_000L, (long)viewer.Watch.Of(PokerWire.BettingCountdown)[^1]["T"]!);
        await world.AdvanceAsync(Countdown);

        // Heads-up: the button (1001, drawn: the table's first round) is the small blind and acts first.
        Assert.Equal(Codes(aces), Cards(Assert.Single(owner.Watch.Of(PokerWire.Deal))["cs"]));
        Assert.Equal(Codes(kings), Cards(Assert.Single(guest.Watch.Of(PokerWire.Deal))["cs"]));
        Assert.Equal(
            """{"cmd":750,"cs":[],"lpi":["1001","1002"],"tP":{"uid":"1001"},"D":"1001","sb":{"uid":"1001"},"bb":{"uid":"1002"}}""",
            Text(Assert.Single(viewer.Watch.Of(PokerWire.Deal))));
        Assert.DoesNotContain(viewer.Watch.Of(TableWire.Snapshot), body => (long)body["gS"]! == PokerWire.PlayingState);

        // A move out of turn reads its words; 1001 raises 300, 1002 calls: the flop.
        await world.SayAsync(guest, PokerWire.Call);
        Assert.Equal([PokerWords.NotYourTurn], guest.Errors);
        await world.SayAsync(owner, PokerWire.Raise, new JsonObject { ["b"] = 300L });
        Assert.Equal("""{"cmd":751,"fP":{"uid":"1001","pS":4,"cb":500,"m":9500},"tP":{"uid":"1002"},"mb":500}""", Text(viewer.Watch.Of(PokerWire.Turn)[^1]));
        await world.SayAsync(guest, PokerWire.Call);
        Assert.Equal(
            """{"cmd":753,"fP":{"uid":"1002","pS":2,"cb":500,"m":4500},"tP":{"uid":"1002"},"cmc":[2,50,27],"pots":[{"id":0,"m":1000}],"mb":0}""",
            Text(viewer.Watch.Of(PokerWire.NewStreet)[^1]));

        // Checked down: the turn, the river, the showdown.
        foreach (var street in new[] { 4, 5, 0 })
        {
            await world.SayAsync(guest, PokerWire.Check);
            await world.SayAsync(owner, PokerWire.Check);
            if (street > 0)
            {
                Assert.Equal(street, Cards(viewer.Watch.Of(PokerWire.NewStreet)[^1]["cmc"]).Length);
            }
        }

        // One pot of 1,000, 1001's (three aces against three kings): 2 % of the 500 it took from 1002. The settlement moved
        // the stacks alone.
        Assert.Equal((10_490L, 4_500L, 10L), (world.Store.StackOf(1001), world.Store.StackOf(1002), world.Store.HouseRake));
        Assert.Equal((990_000L, 995_000L), (world.Store.MainOf(1001), world.Store.MainOf(1002)));
        Assert.Equal(total, world.Store.Total);
        Assert.Equal(
            """{"cmd":752,"fP":{"uid":"1001","pS":3,"cb":0,"m":10490,"mX":490,"rM":1000490,"rh":3,"cs":[0,3],"ph":[0,3,2,50,32]},"ps":"""
            + """[{"uid":"1002","m":4500,"mX":-500,"rM":999500,"rh":3,"cs":[48,51],"ph":[48,51,2,50,32]}],"cmc":[2,50,27,9,32],"pots":[{"id":0,"m":1000,"wns":["1001"]}]}""",
            Text(Assert.Single(viewer.Watch.Of(PokerWire.Finish))));
        Assert.Equal(Text(Assert.Single(owner.Watch.Of(PokerWire.Finish))), Text(Assert.Single(viewer.Watch.Of(PokerWire.Finish))));

        // The result shown, every seat is invited to the next round (204) — its one invitation of the round. (A page buys
        // chips as it sits, the viewer's too; one whose first buy-in is yet to come is invited when its chips are told.)
        await BuyAsync(world, viewer, 5_000);
        var invited = viewer.Watch.Of(TableWire.ReadyInvite).Count;
        await world.AdvanceAsync(ResultPhase);
        Assert.Equal(invited + 1, viewer.Watch.Of(TableWire.ReadyInvite).Count);
        Assert.Equal(0, world.Meter.Sum("tables.command.faults") + world.Meter.Sum("tables.actor.faults"));
        Assert.Empty(world.Ended);
    }

    [Fact]
    public async Task A_page_that_comes_back_in_mid_round_reads_its_own_cards_and_the_board_and_a_page_that_sits_down_reads_neither()
    {
        int[] aces = H("A♠ A♥");
        int[] kings = H("K♠ K♥");
        await using var world = await WorldAsync(Dealing([aces, kings], H("A♦ K♦ 7♥ 3♣ 9♠"), button: 1));
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await BuyAsync(world, owner, 6_000);
        await BuyAsync(world, guest, 8_000);
        await world.PastQuietAsync();
        await world.ReadyAsync(owner);
        await world.ReadyAsync(guest);
        await world.AdvanceAsync(Countdown);

        // 1002 has the button: it calls, 1001 checks — the flop; 1001 bets 200 and 1002 is to act.
        await world.SayAsync(guest, PokerWire.Call);
        await world.SayAsync(owner, PokerWire.Check);
        await world.SayAsync(owner, PokerWire.Raise, new JsonObject { ["b"] = 200L });

        // 1002's page comes back on a new socket: re 1, its cards in its own row, pS 6, its bar, the flop, the pot.
        var back = await world.RejoinAsync(guest);
        var resumed = Assert.Single(back.Watch.Of(TableWire.Snapshot));
        Assert.Equal((4L, 1L), ((long)resumed["gS"]!, (long)resumed["re"]!));
        var rows = resumed["ps"]!.AsArray();
        Assert.Equal(Codes(kings), Cards(rows[1]!["cs"]));
        Assert.Null(rows[0]!["cs"]);
        Assert.Equal((6L, 0L), ((long)rows[1]!["pS"]!, (long)rows[1]!["cb"]!));
        Assert.Equal((4L, 200L), ((long)rows[0]!["pS"]!, (long)rows[0]!["cb"]!));
        Assert.Equal([2L, 50, 27], Cards(resumed["cmc"]));
        Assert.Equal(("1002", "1002", "1001", 200L), (resumed["D"]!.GetValue<string>(), resumed["sb"]!.GetValue<string>(), resumed["bb"]!.GetValue<string>(), (long)resumed["mb"]!));
        Assert.Equal("""[{"id":0,"m":400}]""", resumed["pots"]!.ToJsonString());
        Assert.InRange((long)resumed["rmT"]!, 1, 20_000);

        // A player who sits down now watches (the owner, 2026-11-02; F2): its 202 shows the round as everybody sees it — the
        // board, the dealer and the blinds, the street's bet, the pot, 1002 in turn with its bar — and no hole card; and it
        // buys its chips at once.
        var late = await world.SitAsync(1004);
        var drawn = Assert.Single(late.Watch.Of(TableWire.Snapshot));
        Assert.Equal(4L, (long)drawn["gS"]!);
        Assert.Null(drawn["re"]);
        Assert.DoesNotContain(drawn["ps"]!.AsArray(), row => row!["cs"] is not null);
        Assert.Equal([2L, 50, 27], Cards(drawn["cmc"]));
        Assert.Equal(("1002", "1002", "1001", 200L), (drawn["D"]!.GetValue<string>(), drawn["sb"]!.GetValue<string>(), drawn["bb"]!.GetValue<string>(), (long)drawn["mb"]!));
        Assert.Equal("""[{"id":0,"m":400}]""", drawn["pots"]!.ToJsonString());
        Assert.Equal(6L, (long)drawn["ps"]![1]!["pS"]!);
        Assert.InRange((long)drawn["rmT"]!, 1, 20_000);
        await BuyAsync(world, late, 4_000);
        Assert.Equal(4_000L, world.Store.StackOf(1004));

        // A seat of the round may not leave it.
        Assert.False((await world.LeaveAsync(owner)).Answer.Left);
        Assert.Equal(0, world.Meter.Sum("tables.command.faults") + world.Meter.Sum("tables.actor.faults"));
    }

    /// <summary>
    /// NON-INTERFERENCE: the same round, the same moves, with other hidden cards — what a socket reads up to the moment a
    /// changed card is turned is the same, byte for byte. A card no frame was meant to carry cannot move a single byte. On
    /// Sunwin's wire and on the generation-B wire (docs/cong/go88/HOP-DONG-POKER.md §12).
    /// </summary>
    [Theory]
    [InlineData(TableWireKind.Sunwin)]
    [InlineData(TableWireKind.GenerationB)]
    public async Task Another_seats_hole_and_a_board_card_not_yet_turned_change_no_byte_a_socket_reads_before_it_is_turned(TableWireKind wire)
    {
        var holes = new[] { H("A♠ A♥"), H("K♠ K♥"), H("7♣ 2♦") };
        var board = H("A♦ K♦ 7♥ 3♣ 9♠");

        // Seat 0's view and a watcher's: the others' holes changed, the turn and the river changed — the flop kept.
        var played = await PlayAsync(holes, board, wire);
        var otherCards = await PlayAsync([holes[0], H("Q♣ J♣"), H("5♦ 4♦")], [.. board[..3], .. H("2♠ 8♥")], wire);
        foreach (var player in new long[] { 1001, 1004 })
        {
            var (before, after) = (played[player], otherCards[player]);
            var turnAt = before.FindIndex(frame => Cmd(frame) == PokerWire.NewStreet && Cards(Body(frame)["cmc"]).Length == 4);
            Assert.True(turnAt > 10, $"{player} read {before.Count} frames");
            Assert.Equal(before.Take(turnAt).Select(Text), after.Take(turnAt).Select(Text));
            Assert.NotEqual(Text(before[turnAt]), Text(after[turnAt]));
        }

        // 1002's view: only the river changed — the same up to the river, its own cards the same.
        var riverChanged = await PlayAsync(holes, [.. board[..4], 8], wire);
        var own = played[1002];
        var riverAt = own.FindIndex(frame => Cmd(frame) == PokerWire.NewStreet && Cards(Body(frame)["cmc"]).Length == 5);
        Assert.True(riverAt > 10);
        Assert.Equal(own.Take(riverAt).Select(Text), riverChanged[1002].Take(riverAt).Select(Text));
        Assert.NotEqual(Text(own[riverAt]), Text(riverChanged[1002][riverAt]));

        static async Task<Dictionary<long, List<JsonNode>>> PlayAsync(int[][] holes, int[] board, TableWireKind wire)
        {
            await using var world = await WorldAsync(Dealing(holes, board, button: 0), wire: wire);
            var seats = new Dictionary<long, TestSeat>();
            foreach (var player in new long[] { 1001, 1002, 1003, 1004 })
            {
                seats[player] = await world.SitAsync(player);
            }

            foreach (var player in new long[] { 1001, 1002, 1003 })
            {
                await BuyAsync(world, seats[player], 10_000);
            }

            await world.PastQuietAsync();
            foreach (var player in new long[] { 1001, 1002, 1003 })
            {
                await world.ReadyAsync(seats[player]);
            }

            await world.AdvanceAsync(Countdown);

            // Button 1001, blinds 1002 and 1003; everybody calls, then checks down — every move the same, whatever the cards.
            await world.SayAsync(seats[1001], PokerWire.Call);
            await world.SayAsync(seats[1002], PokerWire.Call);
            await world.SayAsync(seats[1003], PokerWire.Check);
            for (var street = 0; street < 3; street++)
            {
                await world.SayAsync(seats[1002], PokerWire.Check);
                await world.SayAsync(seats[1003], PokerWire.Check);
                await world.SayAsync(seats[1001], PokerWire.Check);
            }

            Assert.Single(seats[1004].Watch.Of(PokerWire.Finish));
            return seats.ToDictionary(seat => seat.Key, seat => seat.Value.Watch.Frames.ToList());
        }
    }

    /// <summary>Tables played at random; each plays <see cref="RoundsATable"/> rounds.</summary>
    private const int Tables = 120;

    private const int RoundsATable = 4;

    /// <summary>
    /// On Sunwin's wire and on the generation-B wire, whose frames the scan also holds to that wire's own shape (docs/cong/go88/HOP-DONG-POKER.md
    /// §4-§9): pots counted from 1, a <c>tP</c> / <c>fP</c> of nobody (<c>{uid:""}</c>) wherever Sunwin's leaves one out, <c>iw</c> on every
    /// result row, a board array on every 202 of a running round, no avatar, and a seat's own row dealt in only with its cards.
    /// </summary>
    [Theory]
    [InlineData(TableWireKind.Sunwin)]
    [InlineData(TableWireKind.GenerationB)]
    public async Task Rounds_at_random_tell_each_socket_only_the_cards_it_may_see_and_pay_what_the_rules_say(TableWireKind wire)
    {
        var seen = new Dictionary<string, int>();
        for (var table = 0; table < Tables; table++)
        {
            await using var run = await RandomTable.OpenAsync(20261029 + table, seen, wire);
            await run.PlayAsync(RoundsATable);
        }

        // The run reached what it is meant to reach.
        Assert.True(seen.GetValueOrDefault("round") >= Tables * 2, $"{seen.GetValueOrDefault("round")} rounds settled");
        string[] reached = ["showdown", "alone", "side pot", "split", "run-out", "river", "machine", "resume", "viewer joined", "refused", "top-up", "watcher's board"];
        string[] generationB = ["street of nobody", "result of nobody"];
        foreach (var what in wire == TableWireKind.GenerationB ? [.. reached, .. generationB] : reached)
        {
            Assert.True(seen.GetValueOrDefault(what) > 0, $"no table saw a {what}");
        }
    }

    /// <summary>One table of the random run, and its checks.</summary>
    private sealed class RandomTable : IAsyncDisposable
    {
        private readonly TableWorld _world;
        private readonly Random _random;
        private readonly Dictionary<string, int> _seen;
        private readonly TableWireKind _wire;
        private readonly Dictionary<long, TestSeat> _current = [];
        private readonly List<(long Player, TestSeat Seat)> _sockets = [];
        private readonly Dictionary<RecordingWatch, int> _scanned = [];
        private long _total;
        private long _nextPlayer = 2_000;

        private RandomTable(TableWorld world, Random random, Dictionary<string, int> seen, TableWireKind wire)
        {
            _world = world;
            _random = random;
            _seen = seen;
            _wire = wire;
            _total = world.Store.Total;
        }

        public static async Task<RandomTable> OpenAsync(int seed, Dictionary<string, int> seen, TableWireKind wire)
        {
            var random = new Random(seed);
            var world = await WorldAsync(new SeededDraws(seed), seats: random.Next(2) == 0 ? 5 : 9, wire);
            var table = new RandomTable(world, random, seen, wire);
            for (var i = 2 + random.Next(Math.Min(world.Places, 6) - 1); i > 0; i--)
            {
                await table.SitAsync();
            }

            return table;
        }

        public async Task PlayAsync(int rounds)
        {
            await _world.PastQuietAsync();

            for (var round = 0; round < rounds && !Closed; round++)
            {
                await TopUpAsync();
                await PlayRoundAsync();
            }

            // A table ends only when everybody has left it — the machine played for every seat of a round — never for a fault.
            Assert.Equal(0, _world.Meter.Sum("tables.command.faults") + _world.Meter.Sum("tables.actor.faults"));
            Assert.All(_world.Ended, ended => Assert.False(ended.Fenced));
            Assert.True(_world.Ended.Count == 0 || _world.Table.Glance.Seated.IsEmpty, "The table ended with seats in it.");
        }

        public ValueTask DisposeAsync() => _world.DisposeAsync();

        private void Saw(string what) => _seen[what] = _seen.GetValueOrDefault(what) + 1;

        private async Task SitAsync()
        {
            var player = ++_nextPlayer;
            var seat = await _world.TrySitAsync(player, Balance);

            // The world funds the player whether it found a place or not.
            _total += Balance;
            if (seat is not null)
            {
                _current[player] = seat;
                _sockets.Add((player, seat));
            }
        }

        /// <summary>Seats the table took away — a round played by the machine alone, a seat idle or short too long — are gone from the run.</summary>
        private void Prune()
        {
            foreach (var player in _current.Keys.Where(player => !_world.Table.Glance.Seated.Contains(player)).ToList())
            {
                _current.Remove(player);
            }
        }

        private bool Closed => _world.Table.Glance.Closed;

        private async Task TopUpAsync()
        {
            Prune();
            while (_current.Count < 2 && !Closed)
            {
                await SitAsync();
            }

            await _world.PastQuietAsync();
            foreach (var (player, seat) in _current.ToList())
            {
                // Uneven stacks make side pots: from the least buy-in (40b) to a little below the most (200b).
                var chips = _world.Store.StackOf(player);
                if (chips < Stake * 2 || _random.Next(8) == 0)
                {
                    await BuyAsync(_world, seat, Stake * (40 + _random.Next(120)));
                    if (_world.Store.StackOf(player) > chips)
                    {
                        Saw("top-up");
                    }
                }
            }
        }

        private int Settled => _world.Store.Calls.Count(call => call.What == "settle");

        // Deals told: a 750 to any socket the run ever had.
        private int Dealt => _sockets.Sum(socket => socket.Seat.Watch.Of(PokerWire.Deal).Count);

        private async Task PlayRoundAsync()
        {
            Prune();
            if (Closed)
            {
                return;
            }

            await _world.PastQuietAsync();
            var settledBefore = Settled;
            var dealtBefore = Dealt;
            foreach (var seat in _current.Values.ToList())
            {
                if (_random.Next(6) != 0)
                {
                    await _world.ReadyAsync(seat);
                }
            }

            await _world.AdvanceAsync(Countdown);
            if (Dealt == dealtBefore)
            {
                // Fewer than two seats were ready with chips: no round.
                await ScanAsync(round: null);
                return;
            }

            for (var step = 0; step < 600 && Settled == settledBefore; step++)
            {
                await ActAsync();
            }

            Assert.True(Settled == settledBefore + 1, "The round did not end:\n" + string.Join('\n', _sockets[0].Seat.Watch.Frames.TakeLast(40).Select(Text)));
            Saw("round");
            var settle = (SettleRequest)_world.Store.Calls.Last(call => call.What == "settle").Request!;
            var hold = (HoldRequest)_world.Store.Calls.Last(call => call.What == "hold" && ((HoldRequest)call.Request!).RoundId == settle.RoundId).Request!;
            await ScanAsync((settle, hold));
            await _world.AdvanceAsync(ResultPhase);
        }

        private async Task ActAsync()
        {
            Prune();
            if (_current.Count == 0)
            {
                await _world.AdvanceAsync(Turn);
                return;
            }

            var roll = _random.Next(100);
            var players = _current.Keys.ToList();
            var player = players[_random.Next(players.Count)];
            if (roll < 10)
            {
                await _world.AdvanceAsync(Turn);
            }
            else if (roll < 14)
            {
                _current[player] = await _world.RejoinAsync(_current[player]);
                _sockets.Add((player, _current[player]));
            }
            else if (roll < 16 && !Closed && _world.Table.Glance.Seated.Length < _world.Places)
            {
                await SitAsync();
                Saw("viewer joined");
            }
            else
            {
                // Mostly the seat in turn, by the last 751 / 753 its page read; any seat otherwise.
                var turn = _current.Values
                    .SelectMany(seat => seat.Watch.Frames.Where(frame => Cmd(frame) is PokerWire.Turn or PokerWire.NewStreet or PokerWire.Deal).TakeLast(1))
                    .LastOrDefault() is { } last ? Body(last)["tP"]?["uid"]?.GetValue<string>() : null;
                if (turn is { Length: > 0 } && _random.Next(10) < 8 && _current.ContainsKey(long.Parse(turn, CultureInfo.InvariantCulture)))
                {
                    player = long.Parse(turn, CultureInfo.InvariantCulture);
                }

                var (command, body) = _random.Next(9) switch
                {
                    0 or 1 => (PokerWire.Raise, new JsonObject { ["b"] = Stake * _random.Next(0, 60) }),
                    2 => (PokerWire.Raise, new JsonObject { ["b"] = Stake * _random.Next(60, 400) }),
                    3 => (PokerWire.Fold, new JsonObject()),
                    4 or 5 => (PokerWire.Check, new JsonObject()),
                    6 => (_random.Next(2) == 0 ? 709L : 699L, new JsonObject { ["cs"] = new JsonArray(JsonValue.Create(3L)), ["m"] = 4_000L }),
                    _ => (PokerWire.Call, new JsonObject()),
                };
                await _world.SayAsync(_current[player], command, body);
            }
        }

        /// <summary>Every frame told since the last scan, to every socket the run ever had — after a round, with its truth.</summary>
        private async Task ScanAsync((SettleRequest Settle, HoldRequest Hold)? round)
        {
            await Task.CompletedTask;
            var truth = new RoundTruth();
            if (round is { } told)
            {
                // The table handed the store the rules' outcome of its own record.
                var record = PokerRoundTranscript.Decode(told.Settle.Record.Span);
                var outcome = record.Replay().Outcome!;
                Assert.Equal(outcome.Seats.Select(seat => (seat.Seat, seat.Net, seat.RakePaid)), told.Settle.Seats.Select(seat => (seat.Seat, seat.Net, seat.Rake)));
                Assert.Equal((outcome.Collected, outcome.Rake), (told.Settle.Collected, told.Settle.Rake));
                Assert.Equal(_total, _world.Store.Total);
                var playerOf = told.Hold.Seats.ToDictionary(seat => seat.Seat, seat => seat.PlayerId);
                foreach (var (seat, hole) in record.Setup.Deal.Holes)
                {
                    truth.Holes[playerOf[seat]] = [.. hole.Cards.Select(card => (long)card.Code)];
                }

                truth.Board = [.. record.Setup.Deal.Board.Select(card => (long)card.Code)];
                foreach (var hand in outcome.Shown)
                {
                    truth.Shown.Add(playerOf[hand.Seat]);
                }

                Saw(outcome.Showdown ? "showdown" : "alone");
                if (outcome.Pots.Length > 1)
                {
                    Saw("side pot");
                }

                if (outcome.Pots.Any(pot => pot.Shares.Length > 1))
                {
                    Saw("split");
                }

                if (outcome.Board.Length == 5)
                {
                    Saw("river");
                }

                if (told.Settle.Seats.Any(seat => seat.MachineTurns > 0))
                {
                    Saw("machine");
                }
            }

            foreach (var (player, seat) in _sockets)
            {
                var frames = seat.Watch.Frames;
                var turned = 0;
                for (var at = _scanned.GetValueOrDefault(seat.Watch); at < frames.Count; at++)
                {
                    turned = Scan(player, frames[at], truth, turned);
                }

                _scanned[seat.Watch] = frames.Count;
            }
        }

        /// <summary>One frame read against the round's truth; <paramref name="turned"/>: the board cards this socket was shown so far in the round.</summary>
        private int Scan(long receiver, JsonNode frame, RoundTruth truth, int turned)
        {
            if (frame[1] is not JsonObject body)
            {
                return turned;
            }

            var text = Text(frame);
            WireShape(receiver, body);
            switch (Cmd(frame))
            {
                case PokerWire.Deal:
                    Assert.Equal(truth.Holes.TryGetValue(receiver, out var own) ? own : [], Cards(body["cs"]));
                    Assert.Null(body["cmc"]);
                    return 0;
                case TableWire.Snapshot:
                    foreach (var row in body["ps"]!.AsArray())
                    {
                        if (row!["cs"] is { } cards)
                        {
                            var uid = Uid(row);
                            Assert.True(uid == receiver && (long?)body["re"] == 1, $"a 202 to {receiver} carries the cards of {uid}");
                            Assert.Equal(truth.Holes[uid], Cards(cards));
                            Saw("resume");
                        }
                    }

                    if (body["cmc"] is { } snapshotBoard)
                    {
                        // A seat that comes back to its round, or one that only watches it: the board turned so far, no more.
                        Saw(body["re"] is null ? "watcher's board" : "resume's board");
                        return Turned(Cards(snapshotBoard), truth, turned, atLeast: false);
                    }

                    return turned;
                case PokerWire.NewStreet:
                    Assert.Null(body["cs"]);
                    if (Nobody(body["tP"]))
                    {
                        Saw("run-out");
                    }

                    return Turned(Cards(body["cmc"]), truth, turned, atLeast: true);
                case PokerWire.Finish:
                    var finalBoard = Cards(body["cmc"]);
                    foreach (var row in body["ps"]!.AsArray().Append(body["fP"]).OfType<JsonObject>().Where(row => !Nobody(row)))
                    {
                        var uid = Uid(row);
                        if (row["cs"] is { } cards)
                        {
                            Assert.Contains(uid, truth.Shown);
                            Assert.Equal(truth.Holes[uid], Cards(cards));
                            Assert.Equal(5, finalBoard.Length);
                            Assert.All(Cards(row["ph"]), card => Assert.True(truth.Holes[uid].Contains(card) || finalBoard.Contains(card), $"ph of {uid} names {card}"));
                        }
                        else
                        {
                            Assert.DoesNotContain(uid, truth.Shown);
                            Assert.Null(row["ph"]);
                        }

                        // What the store wrote: the chips after, the net, the main balance with the chips.
                        Assert.Equal(_world.Store.StackOf(uid), (long)row["m"]!);
                        Assert.Equal(_world.Store.MainOf(uid) + _world.Store.StackOf(uid), (long)row["rM"]!);
                    }

                    // The board as far as it was turned — all of it at a showdown, never a card more than the deal's.
                    Assert.Equal(truth.Board.Take(finalBoard.Length), finalBoard);
                    return 0;
                case TableWire.Error:
                    Saw("refused");
                    return turned;
                default:
                    Assert.DoesNotContain("\"cs\"", text, StringComparison.Ordinal);
                    Assert.DoesNotContain("\"cmc\"", text, StringComparison.Ordinal);
                    Assert.DoesNotContain("\"ph\"", text, StringComparison.Ordinal);
                    return turned;
            }
        }

        /// <summary>A <c>tP</c> or <c>fP</c> that names no seat: left out on Sunwin's wire, <c>{uid:""}</c> on the generation-B wire.</summary>
        private static bool Nobody(JsonNode? player) => player is null || (player is JsonObject named && named["uid"]?.GetValue<string>() == "");

        /// <summary>
        /// The frame as its wire spells it (docs/cong/go88/HOP-DONG-POKER.md §4-§9). Both wires: the pots by place, from 0 on Sunwin's and
        /// from 1 on the generation-B wire. The generation-B wire only: <c>tP</c> on every 750, <c>tP</c> and <c>fP</c> on every 753,
        /// <c>fP</c> on every 752 — <c>{uid:""}</c> where nobody is named, and Sunwin's leaves them out —; <c>iw</c> on every result row,
        /// its net above 0; on every 202 rows with no avatar, a board array while a round runs, and the receiver's own row dealt in only
        /// with its cards. Sunwin's wire has none of <c>iw</c>, <c>{uid:""}</c>.
        /// </summary>
        private void WireShape(long receiver, JsonObject body)
        {
            var generationB = _wire == TableWireKind.GenerationB;
            if (body["pots"] is JsonArray pots)
            {
                Assert.Equal(Enumerable.Range(generationB ? 1 : 0, pots.Count).Select(id => (long)id), pots.Select(pot => (long)pot!["id"]!));
            }

            var text = Text(body);
            if (!generationB)
            {
                Assert.DoesNotContain("\"iw\"", text, StringComparison.Ordinal);
                Assert.DoesNotContain("\"uid\":\"\"", text, StringComparison.Ordinal);
                return;
            }

            switch ((long?)body["cmd"])
            {
                case PokerWire.Deal:
                    Assert.IsType<JsonObject>(body["tP"]);
                    break;
                case PokerWire.NewStreet:
                    Assert.IsType<JsonObject>(body["tP"]);
                    Assert.IsType<JsonObject>(body["fP"]);
                    if (Nobody(body["fP"]))
                    {
                        Assert.True(Nobody(body["tP"]), "a 753 with no move names somebody to act");
                        Saw("street of nobody");
                    }

                    break;
                case PokerWire.Finish:
                    Assert.IsType<JsonObject>(body["fP"]);
                    if (Nobody(body["fP"]))
                    {
                        Saw("result of nobody");
                    }

                    foreach (var row in body["ps"]!.AsArray().Append(body["fP"]).OfType<JsonObject>().Where(row => !Nobody(row)))
                    {
                        Assert.Equal((long)row["mX"]! > 0, (bool)row["iw"]!);
                    }

                    break;
                case TableWire.Snapshot:
                    var playing = (long)body["gS"]! == PokerWire.PlayingState;
                    Assert.True(!playing || body["cmc"] is JsonArray, "a 202 of a running round with no board array");
                    foreach (var row in body["ps"]!.AsArray().OfType<JsonObject>())
                    {
                        Assert.Equal(AvatarNames.Of(AvatarNames.IdFor(Uid(row), null)), (string)row["a"]!);
                        if (Uid(row) == receiver && (bool)row["pi"]!)
                        {
                            Assert.IsType<JsonArray>(row["cs"]);
                        }
                    }

                    if (playing && body["re"] is null && body["D"] is null)
                    {
                        // A 202 that tells no round: nobody dealt in, no board.
                        Assert.All(body["ps"]!.AsArray(), row => Assert.False((bool)row!["pi"]!));
                        Assert.Empty(body["cmc"]!.AsArray());
                        Saw("plain 202 of a round");
                    }

                    break;
            }
        }

        /// <summary>
        /// A board a frame shows: the deal's own first cards, as many as the streets turned — a 753 adds the cards of ONE
        /// street to what this socket was shown before (a socket that comes in late may first see a later street).
        /// </summary>
        private static int Turned(long[] board, RoundTruth truth, int turned, bool atLeast)
        {
            Assert.Equal(truth.Board.Take(board.Length), board);
            Assert.True(board.Length is 0 or 3 or 4 or 5, $"a board of {board.Length} cards");
            if (atLeast)
            {
                Assert.True(board.Length > turned && (turned == 0 || board.Length == turned + 1), $"a 753 shows {board.Length} cards after {turned}");
            }

            return board.Length;
        }
    }

    /// <summary>What a round really dealt, read from its record: each player's hole, the board, the players whose hands were shown.</summary>
    private sealed class RoundTruth
    {
        public Dictionary<long, long[]> Holes { get; } = [];

        public long[] Board { get; set; } = [];

        public HashSet<long> Shown { get; } = [];
    }
}
