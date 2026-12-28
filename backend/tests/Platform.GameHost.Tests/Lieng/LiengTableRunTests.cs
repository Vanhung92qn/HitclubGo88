using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Games.Lieng;
using Platform.Core.Identity;
using Platform.GameHost.Games.Lieng;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Lieng;
using Platform.Protocol.Tables;
using static Platform.GameHost.Tests.Lieng.LiengKit;

namespace Platform.GameHost.Tests.Lieng;

/// <summary>
/// Liêng at real tables (docs/THIET-KE-LIENG.md §6): the real <see cref="TableActor"/> with the fake store of the table
/// stack and a recording socket for every binding. A round played as the client plays it — chips bought, "ready", the
/// countdown, the deal, the squeeze, the bets, the 702 after the settlement; then rounds by the hundred at random — seats
/// that bet, show, send garbage, run out of time, come back on new sockets, sit down in mid-round — and after each round
/// everything every socket was told is read:
/// <list type="bullet">
/// <item><b>hidden cards</b>: every card a frame shows a socket is a card of that socket's own seat, a card its seat
/// turned up (709, <c>fc</c>), or — in the 702 — a hand the round's showdown made public; no frame of any other kind
/// carries a card at all;</item>
/// <item><b>money</b>: what the table handed the store is the rules' outcome of the round's own record (played again
/// here), every coin is where it was (main accounts, stacks and the house together), and the 702 says what the store
/// wrote — each seat's chips, its net, its main balance with its chips.</item>
/// </list>
/// Sunwin's rounds are a golden record too: the SHA-256 of every frame every socket was told and of every settlement, pinned
/// before the host took a second version of Liêng (Liêng step L2), so that Sunwin's tables play on byte for byte. The random run
/// plays Hitclub's and Go88's version (2005, three betting rounds) the same way, with the same checks — on Sunwin's wire and on
/// theirs, the generation-B wire, whose frames it also holds to that wire's shape (docs/cong/go88/HOP-DONG-LIENG.md §4-§9).
/// </summary>
public sealed class LiengTableRunTests
{
    private const long Stake = 100;
    private const long Balance = 1_000_000;

    /// <summary>The SHA-256 of Sunwin's run (gid 5), taken on the host before step L2; any change to what its sockets read shows here.</summary>
    private const string SunwinRunSha256 = "81b96bb797e941de0f7fc934faf32118878c4d76df0d13d93e67c3704799d5ad";

    private static readonly TimeSpan Countdown = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan Squeeze = TimeSpan.FromMilliseconds(10_500);
    private static readonly TimeSpan Turn = TimeSpan.FromSeconds(21);
    private static readonly TimeSpan ResultPhase = TimeSpan.FromMilliseconds(8_500);

    private static async Task<TableWorld> WorldAsync(IRandomSource random, int seats = 5, int gameId = LiengVariants.OneBettingRoundGameId, TableWireKind wire = TableWireKind.Sunwin)
    {
        var world = await TableWorld.CreateAsync(new LiengGame(gameId, wire), Stake, seats, random: random, wire: wire);
        world.Store.StackGames.Add(gameId);
        return world;
    }

    private static Task BuyAsync(TableWorld world, TestSeat seat, long amount) =>
        world.SayAsync(seat, TableWire.BuyIn, new JsonObject { ["m"] = amount });

    private static long[] Cards(JsonNode? cards) => [.. cards!.AsArray().Select(card => (long)card!)];

    private static long[] Codes(int[] cards) => [.. cards.Select(card => (long)card)];

    [Fact]
    public async Task A_round_is_bought_into_counted_down_dealt_squeezed_bet_and_settled_between_the_stacks()
    {
        int[] triple = H("7♠ 7♣ 7♥");
        int[] six = H("2♣ 5♥ 9♠");
        await using var world = await WorldAsync(Dealing([triple, six], first: 0));
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        var viewer = await world.SitAsync(1003);
        var total = world.Store.Total;

        // 699: chips bought from the main account, told to the whole table after the commit — m absolute.
        await BuyAsync(world, owner, 5_000);
        await BuyAsync(world, guest, 1_000);
        Assert.Equal([5_000L, 1_000L], viewer.Watch.Of(TableWire.BuyIn).Select(body => (long)body["m"]!));
        Assert.Equal((995_000L, 5_000L), (world.Store.MainOf(1001), world.Store.StackOf(1001)));

        // Two seats ready: the countdown (708, T in ms); when it runs out the ready seats are dealt — the viewer is not.
        await world.PastQuietAsync();
        await world.ReadyAsync(owner);
        await world.ReadyAsync(guest);
        Assert.Equal(15_000L, (long)viewer.Watch.Of(LiengWire.BettingCountdown)[^1]["T"]!);
        await world.AdvanceAsync(Countdown);

        Assert.Equal(Codes(triple), Cards(Assert.Single(owner.Watch.Of(LiengWire.Deal))["cs"]));
        Assert.Equal(Codes(six), Cards(Assert.Single(guest.Watch.Of(LiengWire.Deal))["cs"]));
        var watched = Assert.Single(viewer.Watch.Of(LiengWire.Deal));
        Assert.Equal("""{"cmd":700,"cs":[],"lpi":["1001","1002"]}""", Text(watched));
        Assert.DoesNotContain(viewer.Watch.Of(TableWire.Snapshot), body => (long)body["gS"]! == LiengWire.PlayingState);

        // The squeeze ends: 1001 bets first (drawn: the table's first round).
        await world.AdvanceAsync(Squeeze);
        Assert.Equal("""{"cmd":701,"tP":{"uid":"1001"}}""", Text(viewer.Watch.Of(LiengWire.Turn)[^1]));

        // A bet out of turn reads its words; 1001 raises 200, 1002 calls: the round is over.
        await world.SayAsync(guest, LiengWire.Call);
        Assert.Equal([LiengWords.NotYourTurn], guest.Errors);
        await world.SayAsync(owner, LiengWire.Raise, new JsonObject { ["b"] = 200L });
        Assert.Equal("""{"cmd":701,"fP":{"uid":"1001","pS":4,"cb":300,"m":4700},"tP":{"uid":"1002"},"mb":300}""", Text(viewer.Watch.Of(LiengWire.Turn)[^1]));
        await world.SayAsync(guest, LiengWire.Call);

        // One pot of 600, 1001's (Sáp): 2 % of the 300 it took from 1002. The settlement moved the stacks alone.
        Assert.Equal((5_294L, 700L, 6L), (world.Store.StackOf(1001), world.Store.StackOf(1002), world.Store.HouseRake));
        Assert.Equal((995_000L, 999_000L), (world.Store.MainOf(1001), world.Store.MainOf(1002)));
        Assert.Equal(total, world.Store.Total);
        Assert.Equal(
            """{"cmd":702,"fP":{"uid":"1002","pS":2,"cb":300,"m":700,"mX":-300,"rM":999700,"rh":6,"cs":[5,19,32]},"ps":"""
            + """[{"uid":"1001","m":5294,"mX":294,"rM":1000294,"rh":12,"cs":[24,25,27]}],"pots":[{"id":0,"m":600,"uid":"1001"}]}""",
            Text(Assert.Single(viewer.Watch.Of(LiengWire.Finish))));
        Assert.Equal(Text(Assert.Single(owner.Watch.Of(LiengWire.Finish))), Text(Assert.Single(viewer.Watch.Of(LiengWire.Finish))));

        // The result shown, every seat is invited to the next round (204) — its one invitation of the round. (A page buys
        // chips as it sits, the viewer's too; one whose first buy-in is yet to come is invited when its chips are told.)
        await BuyAsync(world, viewer, 1_000);
        var invited = viewer.Watch.Of(TableWire.ReadyInvite).Count;
        await world.AdvanceAsync(ResultPhase);
        Assert.Equal(invited + 1, viewer.Watch.Of(TableWire.ReadyInvite).Count);
        Assert.Equal(0, world.Meter.Sum("tables.command.faults") + world.Meter.Sum("tables.actor.faults"));
        Assert.Empty(world.Ended);
    }

    [Fact]
    public async Task A_page_that_comes_back_in_mid_round_reads_its_own_cards_and_a_page_that_sits_down_reads_none()
    {
        int[] triple = H("7♠ 7♣ 7♥");
        int[] six = H("2♣ 5♥ 9♠");
        await using var world = await WorldAsync(Dealing([triple, six], first: 1));
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await BuyAsync(world, owner, 2_000);
        await BuyAsync(world, guest, 3_000);
        await world.PastQuietAsync();
        await world.ReadyAsync(owner);
        await world.ReadyAsync(guest);
        await world.AdvanceAsync(Countdown);
        await world.AdvanceAsync(Squeeze);
        await world.SayAsync(guest, LiengWire.Show, new JsonObject { ["cs"] = new JsonArray(JsonValue.Create(19L)) });

        // 1002 is to act; its page comes back on a new socket: re 1, its cards in its own row, pS 6, its bar.
        var back = await world.RejoinAsync(guest);
        var resumed = Assert.Single(back.Watch.Of(TableWire.Snapshot));
        Assert.Equal((4L, 1L), ((long)resumed["gS"]!, (long)resumed["re"]!));
        var rows = resumed["ps"]!.AsArray();
        Assert.Equal(Codes(six), Cards(rows[1]!["cs"]));
        Assert.Null(rows[0]!["cs"]);
        Assert.Equal(6L, (long)rows[1]!["pS"]!);
        Assert.Equal([19L], Cards(rows[1]!["fc"]));
        Assert.InRange((long)resumed["rmT"]!, 1, 20_000);

        // A player who sits down now watches (the owner, 2026-11-02): its 202 shows the round as everybody sees it — the
        // card 1002 turned up, the seat in turn with what is left of its bar, the table's bet — and no card of any hand; and
        // it buys its chips at once.
        var late = await world.SitAsync(1004);
        var drawn = Assert.Single(late.Watch.Of(TableWire.Snapshot));
        Assert.Equal(4L, (long)drawn["gS"]!);
        Assert.Null(drawn["re"]);
        Assert.DoesNotContain(drawn["ps"]!.AsArray(), row => row!["cs"] is not null);
        var watched = drawn["ps"]!.AsArray();
        Assert.Equal(6L, (long)watched[1]!["pS"]!);
        Assert.Equal([19L], Cards(watched[1]!["fc"]));
        Assert.InRange((long)drawn["rmT"]!, 1, 20_000);
        Assert.True((long)drawn["mb"]! >= Stake);
        await BuyAsync(world, late, 1_000);
        Assert.Equal(1_000L, world.Store.StackOf(1004));

        // A seat of the round may not leave it.
        Assert.False((await world.LeaveAsync(owner)).Answer.Left);
        Assert.Equal(0, world.Meter.Sum("tables.command.faults") + world.Meter.Sum("tables.actor.faults"));
    }

    [Fact]
    public async Task A_round_of_2005_is_bet_through_three_betting_rounds_each_closing_move_naming_the_next_opener()
    {
        int[] triple = H("7♠ 7♣ 7♥");
        int[] six = H("2♣ 5♥ 9♠");
        await using var world = await WorldAsync(Dealing([triple, six], first: 0), gameId: LiengVariants.ThreeBettingRoundsGameId);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        var viewer = await world.SitAsync(1003);
        var total = world.Store.Total;
        await BuyAsync(world, owner, 5_000);
        await BuyAsync(world, guest, 1_000);
        await world.PastQuietAsync();
        await world.ReadyAsync(owner);
        await world.ReadyAsync(guest);
        await world.AdvanceAsync(Countdown);
        await world.AdvanceAsync(Squeeze);
        Assert.Equal("""{"cmd":701,"tP":{"uid":"1001"}}""", Text(viewer.Watch.Of(LiengWire.Turn)[^1]));

        // Betting round 1: two checks. The second closes it, and its 701 hands the turn to the seat that opens the next (T6) —
        // the first bettor again — where Sunwin's one betting round would have ended (A_round_is_bought_into…).
        await world.SayAsync(owner, LiengWire.Check);
        Assert.Equal("""{"cmd":701,"fP":{"uid":"1001","pS":3,"cb":100,"m":4900},"tP":{"uid":"1002"},"mb":100}""", Text(viewer.Watch.Of(LiengWire.Turn)[^1]));
        await world.SayAsync(guest, LiengWire.Check);
        Assert.Equal("""{"cmd":701,"fP":{"uid":"1002","pS":3,"cb":100,"m":900},"tP":{"uid":"1001"},"mb":100}""", Text(viewer.Watch.Of(LiengWire.Turn)[^1]));
        Assert.Empty(viewer.Watch.Of(LiengWire.Finish));

        // Betting round 2: the first bettor's time runs out — the machine checks for it, as it would in any betting round (T5) —, then a
        // check closes it into the third.
        await world.AdvanceAsync(Turn);
        Assert.Equal("""{"cmd":701,"fP":{"uid":"1001","pS":3,"cb":100,"m":4900},"tP":{"uid":"1002"},"mb":100}""", Text(viewer.Watch.Of(LiengWire.Turn)[^1]));
        await world.SayAsync(guest, LiengWire.Check);
        Assert.Equal("""{"cmd":701,"fP":{"uid":"1002","pS":3,"cb":100,"m":900},"tP":{"uid":"1001"},"mb":100}""", Text(viewer.Watch.Of(LiengWire.Turn)[^1]));
        Assert.Empty(viewer.Watch.Of(LiengWire.Finish));

        // Betting round 3: two checks, and the hands are shown: one pot of 200, 1001's (Sáp), 2 % of the 100 it took from 1002.
        await world.SayAsync(owner, LiengWire.Check);
        await world.SayAsync(guest, LiengWire.Check);
        Assert.Equal(6, viewer.Watch.Of(LiengWire.Turn).Count);
        var finish = Assert.Single(viewer.Watch.Of(LiengWire.Finish));
        Assert.Equal("""[{"id":0,"m":200,"uid":"1001"}]""", finish["pots"]!.ToJsonString());
        Assert.Equal((5_098L, 900L, 2L), (world.Store.StackOf(1001), world.Store.StackOf(1002), world.Store.HouseRake));
        Assert.Equal(total, world.Store.Total);

        // What the table handed the store is the record of a round of 2005, three betting rounds long — and no round of Sunwin's.
        var settle = (SettleRequest)world.Store.Calls.Last(call => call.What == "settle").Request!;
        var record = LiengRoundTranscript.Decode(settle.Record.Span, LiengVariants.Of(LiengVariants.ThreeBettingRoundsGameId).Rules);
        Assert.Equal(3, record.Replay().BettingRound);
        Assert.Contains(
            "RoundFinished",
            Assert.Throws<FormatException>(() => LiengRoundTranscript.Decode(settle.Record.Span, LiengVariants.Of(LiengVariants.OneBettingRoundGameId).Rules).Replay()).Message,
            StringComparison.Ordinal);
        Assert.Equal(0, world.Meter.Sum("tables.command.faults") + world.Meter.Sum("tables.actor.faults"));
    }

    /// <summary>
    /// The generation-B page's automatic box sends a check twice when a 701 gives it the turn (docs/cong/go88/HOP-DONG-LIENG.md §10.1): on
    /// that wire the second copy reads nothing — one 701, no words (R1) —, on Sunwin's it reads "not your turn", as it always did.
    /// </summary>
    [Theory]
    [InlineData(TableWireKind.Sunwin)]
    [InlineData(TableWireKind.GenerationB)]
    public async Task A_page_that_sends_its_check_twice_reads_one_701_and_on_sunwins_wire_the_words_of_the_second(TableWireKind wire)
    {
        await using var world = await WorldAsync(Dealing([H("7♠ 7♣ 7♥"), H("2♣ 5♥ 9♠")], first: 0), gameId: LiengVariants.ThreeBettingRoundsGameId, wire: wire);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await BuyAsync(world, owner, 5_000);
        await BuyAsync(world, guest, 1_000);
        await world.PastQuietAsync();
        await world.ReadyAsync(owner);
        await world.ReadyAsync(guest);
        await world.AdvanceAsync(Countdown);
        await world.AdvanceAsync(Squeeze);
        var told = guest.Watch.Of(LiengWire.Turn).Count;

        await world.SayAsync(owner, LiengWire.Check);
        await world.SayAsync(owner, LiengWire.Check);
        Assert.Equal("""{"cmd":701,"fP":{"uid":"1001","pS":3,"cb":100,"m":4900},"tP":{"uid":"1002"},"mb":100}""", Text(Assert.Single(guest.Watch.Of(LiengWire.Turn).Skip(told))));
        Assert.Equal(wire == TableWireKind.GenerationB ? [] : [LiengWords.NotYourTurn], owner.Errors);
        Assert.Equal(0, world.Meter.Sum("tables.command.faults") + world.Meter.Sum("tables.actor.faults"));
    }

    /// <summary>
    /// NON-INTERFERENCE (docs/cong/go88/HOP-DONG-LIENG.md §12): the same round, the same moves, with the other seats' hands changed — what
    /// a seat and a watcher read before the 702 shows the hands is the same, byte for byte, on Sunwin's wire (5) and on the generation-B wire
    /// (2005, its three betting rounds). A card no frame was meant to carry cannot move a single byte — a 700's rows on that wire included.
    /// </summary>
    [Theory]
    [InlineData(TableWireKind.Sunwin)]
    [InlineData(TableWireKind.GenerationB)]
    public async Task Another_seats_hand_changes_no_byte_a_seat_or_a_watcher_reads_before_the_hands_are_shown(TableWireKind wire)
    {
        var played = await PlayAsync([H("Q♦ K♦ A♦"), H("7♠ 7♣ 7♥"), H("2♣ 5♥ 9♠")], wire);
        var otherHands = await PlayAsync([H("Q♦ K♦ A♦"), H("3♠ 8♦ J♣"), H("4♥ 4♣ T♠")], wire);
        foreach (var player in new long[] { 1001, 1004 })
        {
            var (before, after) = (played[player], otherHands[player]);
            var shownAt = before.FindIndex(frame => Cmd(frame) == LiengWire.Finish);
            Assert.True(shownAt > 6, $"{player} read {before.Count} frames");
            Assert.Equal(before.Take(shownAt).Select(Text), after.Take(shownAt).Select(Text));
            Assert.NotEqual(Text(before[shownAt]), Text(after[shownAt]));
        }

        static async Task<Dictionary<long, List<JsonNode>>> PlayAsync(int[][] hands, TableWireKind wire)
        {
            var gameId = wire == TableWireKind.GenerationB ? LiengVariants.ThreeBettingRoundsGameId : LiengVariants.OneBettingRoundGameId;
            await using var world = await WorldAsync(Dealing(hands, first: 0), gameId: gameId, wire: wire);
            var seats = new Dictionary<long, TestSeat>();
            foreach (var player in new long[] { 1001, 1002, 1003, 1004 })
            {
                seats[player] = await world.SitAsync(player);
            }

            foreach (var player in new long[] { 1001, 1002, 1003 })
            {
                await BuyAsync(world, seats[player], 5_000);
            }

            await world.PastQuietAsync();
            foreach (var player in new long[] { 1001, 1002, 1003 })
            {
                await world.ReadyAsync(seats[player]);
            }

            await world.AdvanceAsync(Countdown);
            await world.AdvanceAsync(Squeeze);

            // Everybody checks every betting round down — every move the same, whatever the cards.
            for (var bettingRound = 0; bettingRound < LiengVariants.Of(gameId).Rules.BettingRounds; bettingRound++)
            {
                foreach (var player in new long[] { 1001, 1002, 1003 })
                {
                    await world.SayAsync(seats[player], LiengWire.Check);
                }
            }

            Assert.Single(seats[1004].Watch.Of(LiengWire.Finish));
            return seats.ToDictionary(seat => seat.Key, seat => seat.Value.Watch.Frames.ToList());
        }
    }

    /// <summary>Tables played at random; each plays <see cref="RoundsATable"/> rounds.</summary>
    private const int Tables = 120;

    private const int RoundsATable = 4;

    [Theory]
    [InlineData(LiengVariants.OneBettingRoundGameId, TableWireKind.Sunwin)]
    [InlineData(LiengVariants.ThreeBettingRoundsGameId, TableWireKind.Sunwin)]
    [InlineData(LiengVariants.ThreeBettingRoundsGameId, TableWireKind.GenerationB)]
    public async Task Rounds_at_random_tell_each_socket_only_the_cards_it_may_see_and_pay_what_the_rules_say(int gameId, TableWireKind wire)
    {
        var seen = new Dictionary<string, int>();
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (var table = 0; table < Tables; table++)
        {
            await using var run = await RandomTable.OpenAsync(20261027 + table, seen, digest, gameId, wire);
            await run.PlayAsync(RoundsATable);
        }

        // The run reached what it is meant to reach — on the generation-B wire, the rows of its 700s and 202s and the marks of its 702s too.
        Assert.True(seen.GetValueOrDefault("round") >= Tables * 2, $"{seen.GetValueOrDefault("round")} rounds settled");
        string[] reached = ["showdown", "alone", "side pot", "machine", "resume", "show", "viewer joined", "refused", "top-up", "face-up checked"];
        string[] generationB = ["deal rows", "empty cs", "empty cs on 200", "won row", "lost row"];
        foreach (var what in wire == TableWireKind.GenerationB ? [.. reached, .. generationB] : reached)
        {
            Assert.True(seen.GetValueOrDefault(what) > 0, $"no table saw a {what}");
        }

        // Rounds that went past their first betting round: every one of 2005's that nobody ended early, none of Sunwin's.
        if (gameId == LiengVariants.ThreeBettingRoundsGameId)
        {
            Assert.True(seen.GetValueOrDefault("betting round 2") > 0 && seen.GetValueOrDefault("betting round 3") > 0, $"{seen.GetValueOrDefault("betting round 2")} rounds reached a second betting round, {seen.GetValueOrDefault("betting round 3")} a third");
            return;
        }

        Assert.DoesNotContain(seen.Keys, what => what.StartsWith("betting round", StringComparison.Ordinal));
        var actual = Convert.ToHexStringLower(digest.GetHashAndReset());
        Assert.True(actual == SunwinRunSha256, $"Sunwin's tables hash to {actual} over {seen.GetValueOrDefault("round")} rounds, frozen {SunwinRunSha256}");
    }

    /// <summary>One table of the random run, and its checks.</summary>
    private sealed class RandomTable : IAsyncDisposable
    {
        private readonly TableWorld _world;
        private readonly Random _random;
        private readonly Dictionary<string, int> _seen;
        private readonly IncrementalHash _digest;
        private readonly LiengRuleSet _rules;
        private readonly TableWireKind _wire;
        private readonly Dictionary<long, TestSeat> _current = [];
        private readonly List<(long Player, TestSeat Seat)> _sockets = [];
        private readonly Dictionary<RecordingWatch, int> _scanned = [];
        private long _total;
        private long _nextPlayer = 2_000;

        private RandomTable(TableWorld world, Random random, Dictionary<string, int> seen, IncrementalHash digest, LiengRuleSet rules, TableWireKind wire)
        {
            _world = world;
            _random = random;
            _seen = seen;
            _digest = digest;
            _rules = rules;
            _wire = wire;
            _total = world.Store.Total;
        }

        private bool GenerationB => _wire == TableWireKind.GenerationB;

        public static async Task<RandomTable> OpenAsync(int seed, Dictionary<string, int> seen, IncrementalHash digest, int gameId, TableWireKind wire)
        {
            var random = new Random(seed);
            var world = await WorldAsync(new SeededRandom(seed), seats: random.Next(2) == 0 ? 5 : 9, gameId, wire);
            var table = new RandomTable(world, random, seen, digest, LiengVariants.Of(gameId).Rules, wire);
            for (var i = 2 + random.Next(Math.Min(world.Places, 5) - 1); i > 0; i--)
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
            if (Closed)
            {
                Saw("emptied");
            }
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
                Saw("taken away");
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
                var chips = _world.Store.StackOf(player);
                if (chips < Stake * 2 || _random.Next(8) == 0)
                {
                    await BuyAsync(_world, seat, Stake * (10 + _random.Next(60)));
                    if (_world.Store.StackOf(player) > chips)
                    {
                        Saw("top-up");
                    }
                }
            }
        }

        private int Settled => _world.Store.Calls.Count(call => call.What == "settle");

        // Deals told: a 700 to any socket the run ever had.
        private int Dealt => _sockets.Sum(socket => socket.Seat.Watch.Of(LiengWire.Deal).Count);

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

            for (var step = 0; step < 400 && Settled == settledBefore; step++)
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
            if (roll < 14)
            {
                await _world.AdvanceAsync(Turn);
            }
            else if (roll < 19)
            {
                _current[player] = await _world.RejoinAsync(_current[player]);
                _sockets.Add((player, _current[player]));
            }
            else if (roll < 21 && !Closed && _world.Table.Glance.Seated.Length < _world.Places)
            {
                await SitAsync();
                Saw("viewer joined");
            }
            else if (roll < 30)
            {
                var deals = _current[player].Watch.Of(LiengWire.Deal);
                var hand = deals.Count > 0 ? deals[^1]["cs"]?.AsArray() : null;
                var code = hand is { Count: > 0 } && _random.Next(4) != 0 ? (long)hand[_random.Next(hand.Count)]! : _random.Next(52);
                await _world.SayAsync(_current[player], LiengWire.Show, new JsonObject { ["cs"] = new JsonArray(JsonValue.Create(code)) });
            }
            else
            {
                // Mostly the seat in turn, by the last 701 its page read; any seat otherwise.
                var turn = _current.Values.SelectMany(seat => seat.Watch.Of(LiengWire.Turn).TakeLast(1)).LastOrDefault()?["tP"]?["uid"]?.GetValue<string>();
                if (turn is not null && _random.Next(10) < 8 && _current.ContainsKey(long.Parse(turn, System.Globalization.CultureInfo.InvariantCulture)))
                {
                    player = long.Parse(turn, System.Globalization.CultureInfo.InvariantCulture);
                }

                var (command, body) = _random.Next(5) switch
                {
                    0 => (LiengWire.Raise, new JsonObject { ["b"] = Stake * _random.Next(0, 40) }),
                    1 => (LiengWire.Fold, new JsonObject()),
                    2 => (LiengWire.Check, new JsonObject()),
                    _ => (LiengWire.Call, new JsonObject()),
                };
                await _world.SayAsync(_current[player], command, body);
            }
        }

        /// <summary>Every frame told since the last scan, to every socket the run ever had — after a round, with its truth.</summary>
        private async Task ScanAsync((SettleRequest Settle, HoldRequest Hold)? round)
        {
            await Task.CompletedTask;
            Dictionary<long, long[]> hands = [];
            Dictionary<long, long[]> turnedUp = [];
            HashSet<long> shown = [];
            LiengRoundState? replayed = null;
            if (round is { } truth)
            {
                // The table handed the store the rules' outcome of its own record.
                var record = LiengRoundTranscript.Decode(truth.Settle.Record.Span, _rules);
                replayed = record.Replay();
                for (var bettingRound = 2; bettingRound <= replayed.BettingRound; bettingRound++)
                {
                    Saw($"betting round {bettingRound}");
                }

                var outcome = replayed.Outcome!;
                Assert.Equal(outcome.Seats.Select(seat => (seat.Seat, seat.Net, seat.RakePaid)), truth.Settle.Seats.Select(seat => (seat.Seat, seat.Net, seat.Rake)));
                Assert.Equal((outcome.Collected, outcome.Rake), (truth.Settle.Collected, truth.Settle.Rake));
                Assert.Equal(_total, _world.Store.Total);
                _digest.AppendData(Encoding.UTF8.GetBytes(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"round {truth.Settle.RoundId} hold {truth.Hold.Hold} collected {truth.Settle.Collected} rake {truth.Settle.Rake} {string.Join(' ', truth.Settle.Seats.Select(seat => $"{seat.Seat}:{seat.Net}:{seat.Rake}"))}\n")));
                var playerOf = truth.Hold.Seats.ToDictionary(seat => seat.Seat, seat => seat.PlayerId);
                foreach (var dealt in record.Setup.Deal.Hands)
                {
                    hands[playerOf[dealt.Seat]] = [.. dealt.Hand.Cards.Select(card => (long)card.Code)];
                }

                // The cards each seat turned up for the table (709) in the round: all a 202 may show of a seat's hand.
                foreach (var seat in replayed.Seats)
                {
                    turnedUp[playerOf[seat.Seat]] = [.. seat.Shown.Select(card => (long)card.Code)];
                }

                foreach (var hand in outcome.Shown)
                {
                    shown.Add(playerOf[hand.Seat]);
                }

                Saw(outcome.Showdown ? "showdown" : "alone");
                if (outcome.Pots.Length > 1)
                {
                    Saw("side pot");
                }

                if (truth.Settle.Seats.Any(seat => seat.MachineTurns > 0))
                {
                    Saw("machine");
                }
            }

            foreach (var (player, seat) in _sockets)
            {
                var frames = seat.Watch.Frames;
                for (var at = _scanned.GetValueOrDefault(seat.Watch); at < frames.Count; at++)
                {
                    _digest.AppendData(seat.Watch.JsonBytes[at]);
                    Scan(player, frames[at], hands, turnedUp, shown);
                }

                _scanned[seat.Watch] = frames.Count;
            }
        }

        private void Scan(long receiver, JsonNode frame, Dictionary<long, long[]> hands, Dictionary<long, long[]> turnedUp, HashSet<long> shown)
        {
            if (frame[1] is not JsonObject body)
            {
                return;
            }

            var text = Text(frame);
            switch (Cmd(frame))
            {
                case LiengWire.Deal:
                    Assert.Equal(hands.TryGetValue(receiver, out var own) ? own : [], Cards(body["cs"]));
                    if (GenerationB)
                    {
                        // A row {uid, pi:true} of each seat dealt in, lpi's order, and nothing else: no card, no chips.
                        Assert.Equal(
                            body["lpi"]!.AsArray().Select(uid => $$"""{"uid":"{{uid}}","pi":true}"""),
                            body["ps"]!.AsArray().Select(row => row!.ToJsonString()));
                        Saw("deal rows");
                    }
                    else
                    {
                        Assert.Null(body["ps"]);
                    }

                    break;
                case LiengWire.Turn when GenerationB && body["fP"] is null && body["tP"] is null:
                    // The bare 701 of a round nobody bet in: the cmd and nothing else.
                    Assert.Equal("""{"cmd":701}""", Text(body));
                    Saw("bare 701");
                    break;
                case TableWire.Snapshot:
                    var resumes = GenerationB ? body["re"] is JsonValue resumed && resumed.GetValueKind() == System.Text.Json.JsonValueKind.True : (long?)body["re"] == 1;
                    foreach (var row in body["ps"]!.AsArray())
                    {
                        var uid = long.Parse(row!["uid"]!.GetValue<string>(), System.Globalization.CultureInfo.InvariantCulture);
                        var cards = row["cs"];
                        if (GenerationB)
                        {
                            // Every row has cs, an array — empty unless it is the receiver's own resumed hand — and its player's face.
                            Assert.Equal(AvatarNames.Of(AvatarNames.IdFor(uid, null)), (string)row["a"]!);
                            if (cards!.AsArray().Count == 0)
                            {
                                Saw("empty cs");
                                cards = null;
                            }
                        }

                        if (cards is not null)
                        {
                            Assert.True(uid == receiver && resumes, $"a 202 to {receiver} carries the cards of {uid}");
                            Assert.Equal(hands[uid], Cards(cards));
                            Saw("resume");
                        }

                        if (row["fc"] is { } faceUp)
                        {
                            // Cards the seat turned up for the table, and no other card of its hand — a watcher reads these too.
                            Assert.All(Cards(faceUp), card => Assert.Contains(card, turnedUp[uid]));
                            Saw("face-up checked");
                        }
                    }

                    break;
                case LiengWire.Show:
                    var showing = long.Parse(body["uid"]!.GetValue<string>(), System.Globalization.CultureInfo.InvariantCulture);
                    Assert.All(Cards(body["cs"]), card => Assert.Contains(card, hands[showing]));
                    Saw("show");
                    break;
                case LiengWire.Finish:
                    if (GenerationB)
                    {
                        // fP always — its page reads fP.uid unchecked — and a seat in no other row.
                        var last = Assert.IsType<JsonObject>(body["fP"]);
                        Assert.DoesNotContain(body["ps"]!.AsArray(), row => (string)row!["uid"]! == (string)last["uid"]!);
                    }

                    foreach (var row in body["ps"]!.AsArray().Append(body["fP"]).OfType<JsonObject>())
                    {
                        var uid = long.Parse(row["uid"]!.GetValue<string>(), System.Globalization.CultureInfo.InvariantCulture);
                        if (GenerationB)
                        {
                            // Won or lost: its net above 0.
                            Assert.Equal((long)row["mX"]! > 0, (bool)row["iw"]!);
                            Saw((bool)row["iw"]! ? "won row" : "lost row");
                        }
                        else
                        {
                            Assert.Null(row["iw"]);
                        }

                        if (row["cs"] is { } cards)
                        {
                            Assert.Contains(uid, shown);
                            Assert.Equal(hands[uid], Cards(cards));
                        }
                        else
                        {
                            Assert.DoesNotContain(uid, shown);
                        }

                        // What the store wrote: the chips after, the net, the main balance with the chips.
                        Assert.Equal(_world.Store.StackOf(uid), (long)row["m"]!);
                        Assert.Equal(_world.Store.MainOf(uid) + _world.Store.StackOf(uid), (long)row["rM"]!);
                    }

                    break;
                case TableWire.Error:
                    Saw("refused");
                    break;
                case TableWire.SeatChange when GenerationB && body["p"] is JsonObject joined && joined["cs"] is JsonArray { Count: 0 }:
                    // 200 carries the seat's row of a 202 (TableFrames.SeatJoined), and on generation B that row's cs is
                    // the empty array: no card.
                    Saw("empty cs on 200");
                    Assert.DoesNotContain("\"fc\"", text, StringComparison.Ordinal);
                    Assert.Equal(2, text.Split("\"cs\"").Length);
                    break;
                default:
                    Assert.DoesNotContain("\"cs\"", text, StringComparison.Ordinal);
                    Assert.DoesNotContain("\"fc\"", text, StringComparison.Ordinal);
                    break;
            }
        }
    }
}
