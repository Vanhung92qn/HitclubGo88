using System.Globalization;
using System.Text.Json.Nodes;
using Games.Catte;
using Platform.GameHost.Games.Catte;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol;
using Platform.Protocol.Catte;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Catte;

/// <summary>
/// The real game at real tables (docs/cong/go88/HOP-DONG-CATTE.md §11, §16 C4): hundreds of rounds through the real
/// <see cref="Tables.TableActor"/> on the generation-B wire, with the fake store and a recording socket for every seat — two to six
/// players, who lead, beat, lay cards face down, show in round 5, play out of turn and against the rules now and then, leave turns
/// to the machine, come back on a new socket, and somebody who sits down mid-round to watch. Each player reads ONLY its own socket,
/// as a page does, and plays from what it read. When a round is settled, everything every socket was told in it is read against the
/// round's own record (the deal and every card, as the table handed it to the store):
/// <list type="bullet">
/// <item><b>hidden cards</b> — the deal a socket reads is its seat's hand and no other; a card laid face down reaches its seat's
/// socket alone (<c>iGC</c>), and it is the card that seat laid; a resume snapshot carries a hand on its own row alone, and only cards
/// of that seat; before the result, every other card a socket is told is one played face up; the result shows the last card of each
/// seat of round 6, every hand of an instant win, and never a card of a seat shut out; every frame is the same frame in both
/// codecs;</item>
/// <item><b>money</b> — what the table handed the store is the rules' settlement of the round its record plays again to, seat by
/// seat, with the rake's base, and each row of the result says its seat's net.</item>
/// </list>
/// A check that looked at nothing proves nothing: each socket's frames are counted, its own dealt cards must be among them, and every
/// kind of thing the checks guard must have happened somewhere in the run.
/// </summary>
public sealed class CatteTableRunTests
{
    private const int Tables = 150;

    private const int RoundsATable = 3;

    private const long Stake = 1_000;

    private const long Watcher = 1_009;

    [Fact]
    public async Task Rounds_at_real_tables_tell_each_socket_only_its_own_cards_and_pay_what_the_rules_say()
    {
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var table = 0; table < Tables; table++)
        {
            var random = new Random(20261217 + table);
            await using var world = await TableWorld.CreateAsync(new CatteGame(), Stake, 6, random: new SeededRandom(random.Next()), wire: TableWireKind.GenerationB);
            var players = new List<Player>();
            for (var i = 0; i < 2 + (table % 5); i++)
            {
                players.Add(new Player(1001 + i, await world.SitAsync(1001 + i, balance: 10_000_000)));
            }

            await world.AdvanceAsync(TimeSpan.FromSeconds(1));
            for (var round = 0; round < RoundsATable && players.Count >= 2; round++)
            {
                await PlayRoundAsync(world, players, random, seen, $"table {table}, round {round}");
                await world.AdvanceAsync(CatteClock.ShowdownResultPhase(6) + TimeSpan.FromSeconds(1));
                foreach (var gone in players.Where(player => player.Seat.LeaveWords is not null))
                {
                    seen[$"left: {gone.Seat.LeaveWords}"] = seen.GetValueOrDefault($"left: {gone.Seat.LeaveWords}") + 1;
                }

                players.RemoveAll(player => player.Seat.LeaveWords is not null);
            }

            Assert.True(world.Log.Errors.Count == 0, $"table {table}: {string.Join(" | ", world.Log.Errors)}");
        }

        TestContext.Current.TestOutputHelper?.WriteLine(string.Join(Environment.NewLine, seen.OrderBy(kind => kind.Key, StringComparer.Ordinal).Select(kind => $"{kind.Key}: {kind.Value}")));

        // A check that never saw what it guards proves nothing.
        string[] mustSee =
        [
            "round of 2", "round of 3", "round of 4", "round of 5", "round of 6", "ending Showdown", "ending LastStanding", "shut out", "burnt ace",
            "lead", "beat", "fold", "show round card", "machine turn", "came back", "deal checked", "iGC checked", "face-up card checked",
            "resume checked", "resume highest read", "showdown result checked", "last standing result checked", "watcher sat down", "watcher checked",
            "refused out of turn", $"refused: {CatteWords.MustBeat}", $"refused: {CatteWords.NoFoldToLead}", $"refused: {CatteWords.NoFoldInShowRound}",
            $"refused: {CatteWords.BadCard}",
        ];
        Assert.All(mustSee, kind => Assert.True(seen.ContainsKey(kind), $"no round had \"{kind}\"; seen: {string.Join(", ", seen.Keys.Order(StringComparer.Ordinal))}"));
    }

    /// <summary>
    /// An instant win at a real table (contract §4.2, §7.3): the round ends at the deal — no 1800, no 1802 to any socket —, the table
    /// settles it, and its 1801 shows every hand, the winner's kind — four of a kind above the six cards below six 1003 holds too
    /// (Q3) —, and the twelve stakes each other seat paid, the winner's 24,000 raked 2%.
    /// </summary>
    [Fact]
    public async Task An_instant_win_at_a_real_table_tells_no_deal_and_every_hand_after_the_settlement()
    {
        await using var world = await TableWorld.CreateAsync(
            new ScriptedCatte(["As Ks Qh Jd 9c 8c", "7s 7c 7d 7h 2s 3c", "2d 3d 4d 5d 4s 5c"]), Stake, 6, wire: TableWireKind.GenerationB);
        var players = new List<Player>();
        for (var i = 0; i < 3; i++)
        {
            players.Add(new Player(1001 + i, await world.SitAsync(1001 + i, balance: 10_000_000)));
        }

        await world.AdvanceAsync(TimeSpan.FromSeconds(1));
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        await PlayRoundAsync(world, players, new Random(5), seen, "instant win");
        Assert.True(seen.ContainsKey("ending InstantWin") && seen.ContainsKey("instant win result checked"), string.Join(", ", seen.Keys));
        foreach (var player in players)
        {
            var commands = player.Sockets
                .SelectMany(socket => socket.Watch.Frames.Skip(socket.From))
                .Select(frame => frame[1] is JsonObject body && FrameValues.TryInteger(body["cmd"], out var cmd) ? cmd : 0)
                .ToList();
            Assert.DoesNotContain(CatteWire.Deal, commands);
            Assert.DoesNotContain(CatteWire.Turn, commands);
            Assert.Contains(CatteWire.Finish, commands);
        }

        Assert.Equal(
            """{"cmd":1801,"ps":[{"uid":"1001","cs":[0,29,33,42,47,48],"lt":1,"mX":-12000,"m":9988000},{"uid":"1002","cs":[4,9,24,25,26,27],"wcr":3,"mX":23520,"m":10023520},{"uid":"1003","cs":[6,10,12,14,17,18],"lt":1,"mX":-12000,"m":9988000}]}""",
            players[2].Seat.Watch.Of(CatteWire.Finish).Single().ToJsonString());
        Assert.Empty(world.Log.Errors);
    }

    private static async Task PlayRoundAsync(TableWorld world, List<Player> players, Random random, Dictionary<string, int> seen, string where)
    {
        void Saw(string kind) => seen[kind] = seen.GetValueOrDefault(kind) + 1;

        var holds = world.Store.Calls.Count(call => call.What == "hold");
        foreach (var player in players)
        {
            player.StartRound();
        }

        // Everybody else says ready; the owner — the first seated — starts with the same command.
        foreach (var player in players.Skip(1))
        {
            await world.SayAsync(player.Seat, TableWire.Ready);
        }

        await world.SayAsync(players[0].Seat, TableWire.Ready);
        var hold = (HoldRequest)Assert.Single(world.Store.Calls.Where(call => call.What == "hold").Skip(holds)).Request!;
        Saw($"round of {hold.Seats.Length}");

        // Somebody who sits down while the round is on only watches it: read with the round, at its end.
        TestSeat? watcher = null;
        for (var steps = 0; !Settled(world, hold.RoundId); steps++)
        {
            Assert.True(steps < 2_000, $"{where}: the round does not end");
            foreach (var player in players)
            {
                player.Page.Read(player.Seat.Watch, Saw);
            }

            if (watcher is null && players.Count < 6 && random.Next(15) == 0)
            {
                watcher = await world.SitAsync(Watcher, balance: 10_000_000);
                await world.PastQuietAsync();
                Saw("watcher sat down");
                continue;
            }

            if (random.Next(30) == 0)
            {
                // A page that lost its socket comes back on a new one and plays on from the snapshot alone.
                var back = players[random.Next(players.Count)];
                back.ComeBack(await world.RejoinAsync(back.Seat));
                await world.PastQuietAsync();
                Saw("came back");
                continue;
            }

            var turn = players[0].Page.Turn ?? throw new Xunit.Sdk.XunitException($"{where}: nobody is to play");
            var actor = players.Single(player => player.Page.Uid == turn);
            if (random.Next(20) == 0 && players.Find(player => player != actor && !player.Page.Hand.IsEmpty) is { } early)
            {
                // A page that plays out of its turn is told so, and nothing moves.
                var errors = early.Seat.Errors.Count;
                await world.SayAsync(early.Seat, CatteWire.PlayUp, Body(early.Page.Hand.LowestRank));
                Assert.True(early.Seat.Errors.Count == errors + 1 && early.Seat.Errors[^1] == CatteWords.NotYourTurn, $"{where}: a card out of turn");
                Saw("refused out of turn");
                continue;
            }

            if (actor.OwnMoves > 0 && random.Next(8) == 0)
            {
                // The turn is left to the machine: its clock runs out.
                Saw("machine turn");
                await world.AdvanceAsync(CatteClock.FirstTurn + TimeSpan.FromSeconds(1));
                continue;
            }

            var move = actor.Page.Choose(random);
            var before = actor.Seat.Errors.Count;
            await world.SayAsync(actor.Seat, move.Command, Body(move.Card));

            // The page knew from what it read whether the card breaks a rule; the table says the same, in the same words.
            var refused = actor.Seat.Errors.Count > before ? actor.Seat.Errors[^1] : null;
            Assert.True(refused == move.Refusal, $"{where}: {move.Name} {move.Card} — the page expected \"{move.Refusal}\", the table said \"{refused}\"");
            if (refused is not null)
            {
                Saw($"refused: {refused}");
            }
            else
            {
                actor.OwnMoves++;
                Saw(move.Name);
            }
        }

        Check(world, players, hold, Saw, where);
        if (watcher is not null)
        {
            CheckWatcher(world, watcher, hold, Saw, where);
            Assert.True((await world.LeaveAsync(watcher)).Answer.Left, $"{where}: the watcher could not leave");
        }
    }

    // The round as the store took it, and everything every socket was told in it.
    private static void Check(TableWorld world, List<Player> players, HoldRequest hold, Action<string> saw, string where)
    {
        var settle = SettleOf(world, hold);
        Assert.Equal(RoundTranscript.Format, settle.RecordFormat);
        var record = RoundTranscript.Decode(settle.RecordFormat, settle.Record.Span);
        var outcome = record.Replay().Outcome ?? throw new Xunit.Sdk.XunitException($"{where}: the record does not end the round");
        saw($"ending {outcome.Ending}");
        if (outcome.Seats.Any(seat => seat.ShutOut))
        {
            saw("shut out");
        }

        if (outcome.Seats.Any(seat => seat.AcesHeld > 0))
        {
            saw("burnt ace");
        }

        // The money: the rules' settlement of the round the record plays again to, seat by seat.
        var paid = Settlement.Settle(outcome, Stake, Settlement.DefaultRakeBasisPoints);
        Assert.Equal(paid.Seats.Select(seat => (seat.Seat, seat.Net, seat.RakePaid)), settle.Seats.Select(seat => (seat.Seat, seat.Net, seat.Rake)));
        Assert.True((paid.Collected, paid.Rake) == (settle.Collected, settle.Rake), $"{where}: the rake's base and the rake");
        Assert.Equal(0, paid.Seats.Sum(seat => seat.Net) + paid.Rake);
        Assert.Equal(CardRoundStatus.Settled, world.Store.StatusOf(hold.RoundId));
        Assert.Equal(Settlement.MaximumLoss(Stake), hold.Hold);

        // What the table showed before the result: the cards played face up. What each seat laid face down: its own to know.
        var seatOf = hold.Seats.ToDictionary(seat => TableWire.Uid(seat.PlayerId), seat => seat.Seat);
        var shown = FaceUp(record);
        var netOf = paid.Seats.ToDictionary(seat => seat.Seat, seat => seat.Net);
        foreach (var player in players)
        {
            var me = player.Page.Uid;
            var seat = seatOf[me];
            var dealt = record.Deal.HandOf(seat);
            var folded = CardSet.Of([.. record.Moves.Where(move => move.Seat == seat && !move.Move.FaceUp).Select(move => move.Move.Card)]);
            var scanned = 0;
            var ownCardsSeen = false;
            var finishes = 0;
            foreach (var (watch, index) in player.Sockets.SelectMany(socket => Enumerable.Range(socket.From, socket.Watch.Frames.Count - socket.From).Select(index => (socket.Watch, index))))
            {
                // Each frame is one frame in both codecs.
                Assert.Equal(
                    FrameAssert.Json(WireCodec.DecodeMessagePack(watch.Bytes[index], 4096)!),
                    FrameAssert.Json(WireCodec.DecodeJson(watch.JsonBytes[index], 4096)!));
                if (watch.Frames[index][1] is not JsonObject body || !FrameValues.TryInteger(body["cmd"], out var cmd))
                {
                    continue;
                }

                scanned++;
                switch (cmd)
                {
                    case CatteWire.Deal:
                        Assert.True(Codes(body["cs"]) == dealt, $"{where}: player {me} was dealt {body["cs"]!.ToJsonString()}, its seat holds {dealt}");
                        ownCardsSeen = true;
                        saw("deal checked");
                        break;
                    case CatteWire.Turn:
                        var from = body["fP"] as JsonObject;
                        if (from is not null && FrameValues.TryInteger(from["c"], out var card) && card >= 0)
                        {
                            Assert.True(shown.Contains(new Card((int)card)), $"{where}: player {me} was told a card nobody played face up: {body.ToJsonString()}");
                            saw("face-up card checked");
                        }

                        if (from?["iGC"] is { } hidden)
                        {
                            Assert.True(Text(from["uid"]) == me, $"{where}: player {me} was told the card another seat laid face down: {body.ToJsonString()}");
                            Assert.True(FrameValues.TryInteger(hidden, out var code) && folded.Contains(new Card((int)code)), $"{where}: iGC is no card player {me} laid face down");
                            saw("iGC checked");
                        }

                        break;
                    case TableWire.Snapshot:
                        foreach (var row in body["ps"]!.AsArray().Select(row => row!.AsObject()))
                        {
                            var mine = Text(row["uid"]) == me;
                            Assert.True(!row.ContainsKey("cs") || (mine && body.ContainsKey("re")), $"{where}: a snapshot shows player {me} a hand on row {Text(row["uid"])}");
                            Assert.True(Within(Codes(row["cs"]), dealt), $"{where}: a snapshot shows player {me} a card it was not dealt");
                            Assert.True(Within(Codes(row["dCs"]), shown), $"{where}: a snapshot shows player {me} a card nobody played face up");
                            ownCardsSeen |= row.ContainsKey("cs");
                        }

                        if (body.ContainsKey("re"))
                        {
                            saw("resume checked");
                        }

                        break;
                    case CatteWire.Finish:
                        finishes++;
                        CheckResult(body, outcome, seatOf, netOf, saw, where);

                        // An instant win deals the hands in its result: there they are, checked against the deal, every row.
                        ownCardsSeen |= outcome.Ending == RoundEnding.InstantWin;
                        break;
                }
            }

            Assert.True(scanned > 0 && ownCardsSeen, $"{where}: player {me} — {scanned} frames read, its own cards {(ownCardsSeen ? "seen" : "never seen")}");
            Assert.True(finishes == 1, $"{where}: player {me} was told the end {finishes} times");
        }
    }

    // 1801 against the round's outcome: a row for each seat dealt in, the cards it may show, the net the settlement wrote.
    private static void CheckResult(JsonObject body, RoundOutcome outcome, Dictionary<string, int> seatOf, Dictionary<int, long> netOf, Action<string> saw, string where)
    {
        var rows = body["ps"]!.AsArray().Select(row => row!.AsObject()).ToList();
        if (body["fP"] is JsonObject first)
        {
            rows.Add(first);
        }

        Assert.Equal(outcome.Seats.Select(seat => seat.Seat).Order(), rows.Select(row => seatOf[Text(row["uid"])!]).Order());
        foreach (var row in rows)
        {
            var seat = outcome.SeatOf(seatOf[Text(row["uid"])!]);
            Assert.Equal(netOf[seat.Seat], (long)row["mX"]!);
            if (outcome.Ending == RoundEnding.InstantWin)
            {
                Assert.True(Codes(row["cs"]) == seat.Hand && !row.ContainsKey("c"), $"{where}: an instant win's row {row.ToJsonString()}");
                continue;
            }

            Assert.False(row.ContainsKey("cs"), $"{where}: a hand in a result: {row.ToJsonString()}");
            Assert.True(
                seat.ShutOut ? (long?)row["lt"] == 2 && !row.ContainsKey("c") : seat.LastCard is { } last ? (long?)row["c"] == last.Code : !row.ContainsKey("c"),
                $"{where}: row {row.ToJsonString()} of a seat {(seat.ShutOut ? "shut out" : $"whose last card is {seat.LastCard}")}");
        }

        saw(outcome.Ending switch
        {
            RoundEnding.InstantWin => "instant win result checked",
            RoundEnding.LastStanding => "last standing result checked",
            _ => "showdown result checked",
        });
    }

    /// <summary>
    /// What a seat that sat down mid-round read of it, until the result: the table's plain snapshot (<c>gS</c> 4, no <c>re</c>, no card
    /// on any row — the page then only says the table is playing, CC:583-594), and in every frame no card laid face down and only cards
    /// played face up.
    /// </summary>
    private static void CheckWatcher(TableWorld world, TestSeat watcher, HoldRequest hold, Action<string> saw, string where)
    {
        var shown = FaceUp(RoundTranscript.Decode(SettleOf(world, hold).RecordFormat, SettleOf(world, hold).Record.Span));
        var snapshots = 0;
        foreach (var body in watcher.Watch.Frames.Select(frame => frame[1]).OfType<JsonObject>())
        {
            if (!FrameValues.TryInteger(body["cmd"], out var cmd))
            {
                continue;
            }

            if (cmd == CatteWire.Finish)
            {
                break;
            }

            Assert.False(body.ToJsonString().Contains("\"iGC\"", StringComparison.Ordinal), $"{where}: the watcher was told iGC: {body.ToJsonString()}");
            Assert.NotEqual(CatteWire.Deal, cmd);
            if (cmd == TableWire.Snapshot)
            {
                snapshots++;
                Assert.False(body.ContainsKey("re"), $"{where}: a watcher's snapshot says re");
                Assert.Equal(4L, (long)body["gS"]!);
                Assert.All(body["ps"]!.AsArray(), row => Assert.False(row!.AsObject().ContainsKey("cs") || row.AsObject().ContainsKey("dCs"), $"{where}: a card on the watcher's snapshot"));
            }
            else if (cmd == CatteWire.Turn && body["fP"] is JsonObject from && FrameValues.TryInteger(from["c"], out var card) && card >= 0)
            {
                Assert.True(shown.Contains(new Card((int)card)), $"{where}: the watcher was told a card nobody played face up");
            }
        }

        Assert.True(snapshots >= 1, $"{where}: the watcher read {snapshots} snapshots of the round");
        saw("watcher checked");
    }

    private static SettleRequest SettleOf(TableWorld world, HoldRequest hold) =>
        (SettleRequest)world.Store.Calls.Last(call => call.What == "settle" && ((SettleRequest)call.Request!).RoundId == hold.RoundId).Request!;

    private static bool Settled(TableWorld world, long roundId) =>
        world.Store.Calls.Any(call => call.What == "settle" && ((SettleRequest)call.Request!).RoundId == roundId);

    // Every card the record says was played face up.
    private static CardSet FaceUp(RoundTranscript record) =>
        CardSet.Of([.. record.Moves.Where(move => move.Move.FaceUp).Select(move => move.Move.Card)]);

    private static bool Within(CardSet part, CardSet whole) => part.Except(whole).IsEmpty;

    private static JsonObject Body(Card card) => new() { ["cs"] = new JsonArray(JsonValue.Create((long)card.Code)) };

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    // The cards of a list of codes; -1 (a card face down, or beaten) is none.
    private static CardSet Codes(JsonNode? node)
    {
        var cards = CardSet.Empty;
        if (node is JsonArray list)
        {
            foreach (var item in list)
            {
                if (FrameValues.TryInteger(item, out var code) && code >= 0)
                {
                    cards = cards.With(new Card((int)code));
                }
            }
        }

        return cards;
    }

    private sealed class Player(long playerId, TestSeat seat)
    {
        public TestSeat Seat { get; private set; } = seat;

        public Page Page { get; } = new(playerId);

        /// <summary>The sockets of this round, in order, each with where the round's frames start in it.</summary>
        public List<(RecordingWatch Watch, int From)> Sockets { get; } = [];

        public int OwnMoves { get; set; }

        public void StartRound()
        {
            Sockets.Clear();
            Sockets.Add((Seat.Watch, Seat.Watch.Frames.Count));
            Page.Reset(Seat.Watch.Frames.Count);
            OwnMoves = 0;
        }

        /// <summary>The player is back on a new socket: its page knows nothing but what that socket tells it.</summary>
        public void ComeBack(TestSeat seat)
        {
            Seat = seat;
            Sockets.Add((seat.Watch, 0));
            Page.Reset(0);
        }
    }

    /// <summary>A card a page sends, the name of what it does, and the words the table should refuse it with (null: taken).</summary>
    private readonly record struct PageMove(long Command, Card Card, string Name, string? Refusal);

    /// <summary>
    /// A player's page, as far as a test needs one: what its own socket told it of its hand, whose turn it is in which round, and the
    /// round's highest card face up — and a card it would play from that, now and then one the rules refuse.
    /// </summary>
    private sealed class Page(long playerId)
    {
        private int _read;

        // The round the seat to play plays in, 1 to 5; nobody has played in it yet; its highest card face up.
        private int _round;
        private bool _leading;
        private Card? _highest;

        public string Uid { get; } = playerId.ToString(CultureInfo.InvariantCulture);

        public CardSet Hand { get; private set; }

        public string? Turn { get; private set; }

        public void Reset(int from)
        {
            _read = from;
            (Hand, Turn, _round, _leading, _highest) = (CardSet.Empty, null, 0, false, null);
        }

        public void Read(RecordingWatch watch, Action<string> saw)
        {
            for (; _read < watch.Frames.Count; _read++)
            {
                if (watch.Frames[_read][1] is not JsonObject body || !FrameValues.TryInteger(body["cmd"], out var cmd))
                {
                    continue;
                }

                switch (cmd)
                {
                    case CatteWire.Deal:
                        Hand = Codes(body["cs"]);
                        break;
                    case CatteWire.Turn:
                        Played(body);
                        break;
                    case TableWire.Snapshot when body.ContainsKey("re"):
                        Resumed(body, saw);
                        break;
                    case CatteWire.Finish:
                        Turn = null;
                        break;
                }
            }
        }

        public PageMove Choose(Random random)
        {
            Assert.False(Hand.IsEmpty, $"player {Uid} is to play with no card");
            var cards = Hand.ToList();
            var any = cards[random.Next(cards.Count)];
            if (random.Next(30) == 0)
            {
                var notHeld = CardSet.FullDeck.Except(Hand).ToList();
                return new PageMove(CatteWire.PlayUp, notHeld[random.Next(notHeld.Count)], "not held", CatteWords.BadCard);
            }

            if (_round == Round.ShowRound)
            {
                return random.Next(8) == 0
                    ? new PageMove(CatteWire.PlayDown, any, "fold", CatteWords.NoFoldInShowRound)
                    : new PageMove(CatteWire.PlayUp, any, "show round card", null);
            }

            if (_leading)
            {
                return random.Next(8) == 0
                    ? new PageMove(CatteWire.PlayDown, any, "fold", CatteWords.NoFoldToLead)
                    : new PageMove(CatteWire.PlayUp, any, "lead", null);
            }

            var highest = _highest ?? throw new Xunit.Sdk.XunitException($"player {Uid} follows in a round with no card face up");
            var beaters = cards.Where(card => card.Beats(highest)).ToList();
            var others = cards.Where(card => !card.Beats(highest)).ToList();
            var choice = random.Next(10);
            if (choice == 0 && others.Count > 0)
            {
                return new PageMove(CatteWire.PlayUp, others[random.Next(others.Count)], "beat", CatteWords.MustBeat);
            }

            return beaters.Count > 0 && choice < 6
                ? new PageMove(CatteWire.PlayUp, beaters[random.Next(beaters.Count)], "beat", null)
                : new PageMove(CatteWire.PlayDown, any, "fold", null);
        }

        // 1802 as the page reads it (CC:176-254): the card of the seat that played (fP.r counted from 1), then whose turn (tP.r counted
        // from 0) — the same round when tP.r + 1 is fP.r, a new one past it.
        private void Played(JsonObject body)
        {
            if (body["fP"] is JsonObject from)
            {
                var code = FrameValues.TryInteger(from["c"], out var shown) ? shown : CatteWire.FaceDown;
                if (Text(from["uid"]) == Uid)
                {
                    var own = new Card((int)(code >= 0 ? code : (long)from["iGC"]!));
                    Assert.True(Hand.Contains(own), $"player {Uid} was told it played {own}, a card it does not hold");
                    Hand = Hand.Without(own);
                }

                if (code >= 0 && (_highest is not { } top || new Card((int)code).Beats(top)))
                {
                    _highest = new Card((int)code);
                }

                _leading = false;
            }

            if (body["tP"] is JsonObject to)
            {
                Turn = Text(to["uid"]);
                var round = (int)(long)to["r"]! + 1;
                if (body["fP"] is not JsonObject played || round != (int)(long)played["r"]!)
                {
                    (_leading, _highest) = (true, null);
                }

                _round = round;
            }
            else
            {
                Turn = null;
            }
        }

        // 202 with re (CC:974-1071): its own row's cards; the seat to play (iTn) and how many cards it played say the round; the seats
        // that played in it more show its cards as the page shows them — a card beaten is -1 ("như màn"), so in rounds 1 to 4 one card
        // of the round is face up at most, and that one is the highest.
        private void Resumed(JsonObject body, Action<string> saw)
        {
            var rows = body["ps"]!.AsArray().Select(row => row!.AsObject()).Where(row => (bool)row["pi"]!).ToList();
            Hand = Codes(rows.Single(row => Text(row["uid"]) == Uid)["cs"]);
            var turn = rows.Single(row => row["iTn"] is not null);
            Turn = Text(turn["uid"]);
            var played = turn["dCs"]!.AsArray().Count;
            _round = played + 1;
            var ahead = rows.Where(row => row["dCs"]!.AsArray().Count > played).Select(row => (long)row["dCs"]![played]!).ToList();
            _leading = ahead.Count == 0;
            _highest = ahead.Where(code => code >= 0).Select(code => (Card?)new Card((int)code)).FirstOrDefault();
            if (!_leading && _round < Round.ShowRound)
            {
                Assert.True(ahead.Count(code => code >= 0) == 1, $"player {Uid} resumed into a round of {ahead.Count} cards with {ahead.Count(code => code >= 0)} face up");
                saw("resume highest read");
            }
        }
    }

    /// <summary>Catte dealing the hands it is given, to the seats dealt in by ascending seat; the first of them leads.</summary>
    private sealed class ScriptedCatte(string[] hands) : ITableGame
    {
        private readonly CatteGame _game = new();

        public int GameId => _game.GameId;

        public TableRules Rules => _game.Rules;

        public IReadOnlySet<long> RoomCommands => _game.RoomCommands;

        public long HoldFor(long stake, int dealt) => _game.HoldFor(stake, dealt);

        public string ParametersOf(DealRequest request) => _game.ParametersOf(request);

        public ITableRound Deal(DealRequest request, IRandomSource random) =>
            _game.Round(request, CatteCards.DealOf(request.Seats[0].Seat, [.. request.Seats.Select((seat, i) => (seat.Seat, hands[i]))]));

        public JsonArray Snapshot(TableSnapshot table) => _game.Snapshot(table);
    }
}
