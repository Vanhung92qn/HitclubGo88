using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Games.TienLen;
using Games.TienLen.LightBombs;
using Platform.GameHost.Games.TienLen;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Tables;
using Platform.Protocol.TienLen;
using static Platform.GameHost.Tests.TienLen.TestCards;
using SettledSeatRow = Platform.Infrastructure.Tables.SeatSettlement;

namespace Platform.GameHost.Tests.TienLen;

/// <summary>
/// The real game at real tables (docs/THIET-KE-P6.md §8: V1, first checker; V4; and the money through seam 2): rounds
/// by the thousand through the real <see cref="TableActor"/>, with the fake store and a recording socket for every
/// binding — two, three and four seats dealt in, players that play, pass, send garbage, drop, come back at any moment
/// and sit down in mid-round, clocks that run out, hands that win at the deal, chops. Beside every table runs the
/// rules' own account of its round (a <see cref="RoundState"/> the test keeps, move for move), and after EVERY single
/// thing done to a table everything every socket was told is read:
/// <list type="bullet">
/// <item><b>hidden cards</b> — the bytes of each frame, in both codecs, decoded by libraries that are not the platform's:
/// every card a frame shows a socket is a card of that socket's own seat now, or a card played on the table; nothing
/// is told to a socket that is not its seat's current one;</item>
/// <item><b>events to frames, one to one</b> — each thing the rules say happened is told to every socket bound to the
/// table as exactly the frame the contract writes for it (the text is written out here, not built by the code under
/// test), and nothing else is told; a new trick is told by NO frame, and the client's own pass counter — a copy of
/// its code, fed each socket's frames — clears the table exactly when the rules start a new trick, for a page that
/// came back in mid-trick too;</item>
/// <item><b>money</b> — what the table hands the store at the end of every round is the rules' settlement of the
/// outcome, seat by seat, chop money in it, with the rake's base; the store takes every one (a round the frame's own
/// check refused would have been VOIDED); the record written with it plays the round again to the same end.</item>
/// <item><b>the bar and the machine</b> (V39, the server's part) — every page draws a bar for the seat to act, from the
/// moment it READS the frame that starts the turn (a frame told in the quiet after its snapshot it reads when the quiet
/// is over); whenever a clock runs out, on every page that bar was empty before the page reads the machine's move, and
/// on the page of the seat itself a full margin before — a turn that began in its quiet included.</item>
/// </list>
/// </summary>
public sealed class TienLenTableRunTests
{
    /// <summary>Tables played in one run; each plays <see cref="RoundsATable"/> rounds, its first the table's opening round.</summary>
    private const int Tables = 2_500;

    private const int RoundsATable = 4;

    /// <summary>One table in so many is played a second time with the cards one seat never saw changed (the second scanner).</summary>
    private const int ReplayEvery = 3;

    [Fact]
    public async Task Rounds_at_real_tables_tell_each_socket_its_own_cards_and_the_tables_and_pay_what_the_rules_say()
    {
        var tally = new RunTally();
        for (var table = 0; table < Tables; table++)
        {
            await using var run = await TableRun.OpenAsync(seed: 20261010 + table, tally);
            await run.PlayAsync(RoundsATable);
            if (table % ReplayEvery == 0)
            {
                await run.ReplayWithOtherHiddenCardsAsync();
            }
        }

        TestContext.Current.TestOutputHelper?.WriteLine(tally.ToString());
        tally.AssertItSawWhatItClaims(Tables * RoundsATable);
    }

    /// <summary>
    /// The chop that ENDS a round, at a real table. The play that ends a round has no 251, so its chop is told by no frame
    /// of its own - no <c>mX</c> on any 251 - and is paid all the same: in the one settlement the table sends, and so in
    /// the nets of the 252 every socket reads.
    /// </summary>
    [Fact]
    public async Task A_chop_that_ends_a_round_at_a_real_table_is_told_by_no_251_and_paid_in_the_rounds_one_settlement()
    {
        await using var stage = await TienLenTableStage.OpenAsync(stake: 1_000, places: 4);
        long[] players = [1001, 1002, 1003];
        foreach (var player in players)
        {
            Assert.NotNull(await stage.SitAsync(player));
        }

        await stage.AdvanceAsync(TimeSpan.FromSeconds(1));
        await stage.SayAsync(1002, 0, TableWire.Ready, "{}");
        await stage.SayAsync(1003, 0, TableWire.Ready, "{}");

        // Three straights of nine cards, each higher than the last; seat 2 wins the trick and leads its 2♥; seat 1, left
        // with nothing but its four kings, chops it and is out.
        stage.Plan(DealOf(
            firstSeat: 0,
            "3c 4c 5c 6c 7c 8c 9c 10c Jc 3s 9s 10s Qs",
            "3h 4h 5h 6h 7h 8h 9h 10h Jh Ks Kc Kd Kh",
            "4d 5d 6d 7d 8d 9d 10d Jd Qd 2h 6s 7s 8s"));
        await stage.SayAsync(1001, 0, TableWire.Ready, "{}");
        (long Player, string? Cards)[] moves =
        [
            (1001, "3c 4c 5c 6c 7c 8c 9c 10c Jc"), (1002, "3h 4h 5h 6h 7h 8h 9h 10h Jh"), (1003, "4d 5d 6d 7d 8d 9d 10d Jd Qd"),
            (1001, null), (1002, null), (1003, "2h"), (1001, null), (1002, "Ks Kc Kd Kh"),
        ];
        foreach (var (player, cards) in moves)
        {
            await stage.SayAsync(player, 0, cards is null ? TienLenWire.Pass : TienLenWire.Play, cards is null ? "{}" : $$"""{"cs":[{{string.Join(',', Codes(cards))}}]}""");
        }

        // The settlement: seat 2 owes its three cards and the two, seat 0 its four cards; the winner collects the seven
        // cards less the rake - which is taken from them alone - and the six of the chop on top.
        var settled = Assert.Single(stage.World.Store.Calls, call => call.What == "settle");
        var request = (SettleRequest)settled.Request!;
        Assert.Equal("0:-4000:0,1:12860:140,2:-9000:0", string.Join(',', request.Seats.Select(seat => $"{seat.Seat}:{seat.Net}:{seat.Rake}")));
        Assert.Equal((7_000, 140), (request.Collected, request.Rake));
        Assert.Equal(CardRoundStatus.Settled, stage.World.Store.StatusOf(request.RoundId));

        // Every socket: its 250, seven 251 - none with an amount - and the 252, whose nets carry the chop.
        foreach (var player in players)
        {
            var watch = stage.SocketsOf(player)[0].Watch;
            Assert.Single(watch.Of(TienLenWire.Deal));
            var told = watch.Of(TienLenWire.Move);
            Assert.Equal(7, told.Count);
            Assert.DoesNotContain(told, move => move["fP"]!.AsObject().ContainsKey("mX"));
            var result = Assert.Single(watch.Of(TienLenWire.Finish));
            Assert.Equal(
                $$"""{"cmd":252,"fP":{"uid":"1002","dCs":{{Wire("Ks Kc Kd Kh")}},"m":{{5_000_000 + 12_860}},"mX":12860},"ps":[{"uid":"1001","m":{{5_000_000 - 4_000}},"mX":-4000,"cs":{{Wire("3s 9s 10s Qs")}}},{"uid":"1003","m":{{5_000_000 - 9_000}},"mX":-9000,"cs":{{Wire("6s 7s 8s")}}}]}""",
                result.ToJsonString());
        }

        Assert.Equal(0, stage.World.Meter.Sum("tables.actor.faults") + stage.World.Meter.Sum("tables.command.faults"));
    }

    /// <summary>What a run did and saw, counted: at its end it asserts that it looked at what it claims to have checked.</summary>
    internal sealed class RunTally
    {
        /// <summary>The moments of a round at which a seat of it came back.</summary>
        private static readonly string[] Moments = ["to act", "to act, leading", "passed", "waiting", "in the first turn"];

        private static readonly string[] Sentences = [TienLenWords.NotYourTurn, TienLenWords.BadPlay, TienLenWords.MustLead];

        public int Rounds { get; set; }

        public int[] RoundsBySeats { get; } = new int[Deal.MaximumPlayers + 1];

        public int OpeningRounds { get; set; }

        public SortedDictionary<InstantWinKind, int> InstantWinsSeen { get; } = [];

        public SortedDictionary<long, int> FramesByCommand { get; } = [];

        public int Frames { get; set; }

        public long CardsShown { get; set; }

        public int Plays { get; set; }

        public int Passes { get; set; }

        public int TrickResets { get; set; }

        public int ClientClears { get; set; }

        public int MachinePasses { get; set; }

        public int MachineLeads { get; set; }

        public int Chops { get; set; }

        public int ChopsThatEndedARound { get; set; }

        public int WinnersBelowZero { get; set; }

        public SortedDictionary<string, int> Refusals { get; } = [];

        public int Dropped { get; set; }

        public SortedDictionary<string, int> Resumes { get; } = [];

        public int ViewerSnapshots { get; set; }

        public int Newcomers { get; set; }

        public int Detaches { get; set; }

        public int ViewersReady { get; set; }

        public int SeatsTakenAway { get; set; }

        public int Replays { get; set; }

        public int ReplayedSwaps { get; set; }

        public long ReplayedFrames { get; set; }

        public int ReplaysThatChangedNothing { get; set; }

        public int ReplaysSeenToDiffer { get; set; }

        /// <summary>Turns whose clock was set while the seat to act was still in the quiet after its snapshot.</summary>
        public int TurnsBegunInTheSeatsQuiet { get; set; }

        /// <summary>Of those, the turns the clock ended: the machine moved for a seat whose page read its turn late.</summary>
        public int ClocksRunOutAfterSuchATurn { get; set; }

        /// <summary>Bars held against a machine's move: one for every page that drew one, at every clock that ran out.</summary>
        public long BarsAgainstTheMachine { get; set; }

        /// <summary>The least time, over all of them, between a bar's end on a page and that page reading the machine's move.</summary>
        public TimeSpan LeastMargin { get; set; } = TimeSpan.MaxValue;

        /// <summary>The same on the page of the seat the machine moved for, where the bar began with the turn.</summary>
        public TimeSpan LeastMarginOfTheSeatItself { get; set; } = TimeSpan.MaxValue;

        public static void Count<TKey>(SortedDictionary<TKey, int> counts, TKey key)
            where TKey : notnull => counts[key] = counts.GetValueOrDefault(key) + 1;

        public override string ToString() =>
            $"{Rounds} rounds ({RoundsBySeats[2]} / {RoundsBySeats[3]} / {RoundsBySeats[4]} of two / three / four seats; {OpeningRounds} opening rounds; "
            + $"instant wins: {string.Join(", ", InstantWinsSeen.Select(win => $"{win.Key} {win.Value}"))}); "
            + $"{Frames} frames scanned in both codecs ({string.Join(", ", FramesByCommand.Select(frames => $"{frames.Key}: {frames.Value}"))}), {CardsShown} cards shown in them; "
            + $"{Plays} plays, {Passes} passes, {TrickResets} new tricks ({ClientClears} tables cleared by a page), {MachineLeads} + {MachinePasses} moves of the machine (leads + passes); "
            + $"{Chops} chops ({ChopsThatEndedARound} ended a round), {WinnersBelowZero} rounds whose winner ended below zero; "
            + $"refused: {string.Join(", ", Refusals.Select(refusal => $"{refusal.Value} × \"{refusal.Key}\""))}; {Dropped} dropped; "
            + $"came back: {string.Join(", ", Resumes.Select(resume => $"{resume.Key} {resume.Value}"))}; {ViewerSnapshots} snapshots of a seat that watches, {Newcomers} sat down in mid-round, "
            + $"{Detaches} dropped their socket, {ViewersReady} said ready while watching, {SeatsTakenAway} seats taken away after a round; "
            + $"{Replays} tables played again with {ReplayedSwaps} hidden cards exchanged ({ReplayedFrames} frames compared byte for byte; {ReplaysThatChangedNothing} with nothing to exchange, {ReplaysSeenToDiffer} seen to differ for somebody once the result was in); "
            + $"{BarsAgainstTheMachine} bars held against a machine's move — the least margin {LeastMargin.TotalMilliseconds} ms, {LeastMarginOfTheSeatItself.TotalMilliseconds} ms on the seat's own page; "
            + $"{TurnsBegunInTheSeatsQuiet} turns began in the seat's quiet, {ClocksRunOutAfterSuchATurn} of them ended by the clock";

        public void AssertItSawWhatItClaims(int rounds)
        {
            var said = ToString();
            Assert.True(Rounds == rounds && RoundsBySeats[2] > rounds / 5 && RoundsBySeats[3] > rounds / 10 && RoundsBySeats[4] > rounds / 10, said);
            Assert.True(OpeningRounds == rounds / RoundsATable, said);

            // Every instant win of both lists, each at a real table.
            Assert.All(LightBombsRules.OpeningRound.InstantWins.Concat(LightBombsRules.OtherRounds.InstantWins), kind => Assert.True(InstantWinsSeen.GetValueOrDefault(kind) > 0, $"no {kind}: {said}"));

            // The four frames of a round, the three kinds of snapshot — and cards in them.
            Assert.True(FramesByCommand.GetValueOrDefault(250) > rounds && FramesByCommand.GetValueOrDefault(251) > rounds * 20 && FramesByCommand.GetValueOrDefault(252) > rounds, said);
            Assert.True(Resumes.Values.Sum() > rounds / 2 && ViewerSnapshots > rounds / 4 && Newcomers > rounds / 20, said);
            Assert.All(Moments, moment => Assert.True(Resumes.GetValueOrDefault(moment) > 10, $"no page came back {moment}: {said}"));
            Assert.True(Resumes.GetValueOrDefault("watching") > rounds / 4, $"too few snapshots of a round for a seat that watches it: {said}");
            Assert.True(CardsShown > rounds * 100L, said);

            Assert.True(Plays > rounds * 8 && Passes > rounds * 4 && TrickResets > rounds * 2 && ClientClears > TrickResets, said);
            Assert.True(MachineLeads > rounds / 2 && MachinePasses > rounds / 2, said);
            // (A chop that ENDS a round is rare at random: it has a table of its own below.)
            Assert.True(Chops > rounds / 20 && WinnersBelowZero > 0, said);
            Assert.All(Sentences, words => Assert.True(Refusals.GetValueOrDefault(words) > rounds / 10, $"\"{words}\": {said}"));
            Assert.True(Dropped > rounds / 10 && Detaches > rounds / 10 && ViewersReady > 0 && SeatsTakenAway > 0, said);
            Assert.True(Replays >= Tables / ReplayEvery && ReplayedSwaps > Replays && ReplayedFrames > Replays * 20L && ReplaysThatChangedNothing < Replays / 4, said);
            Assert.True(ReplaysSeenToDiffer > (Replays - ReplaysThatChangedNothing) * 9 / 10, said);

            // V39: bars were held against the machine at every clock that ran out, turns that began in a quiet among them;
            // no bar outlived the machine's move, and the seat's own page kept the whole margin.
            Assert.True(BarsAgainstTheMachine > MachineLeads + MachinePasses && TurnsBegunInTheSeatsQuiet > rounds / 20 && ClocksRunOutAfterSuchATurn > 20, said);
            Assert.True(LeastMargin > TimeSpan.Zero && LeastMarginOfTheSeatItself >= TienLenClock.TurnMargin, said);
        }
    }

    /// <summary>A player of a run: where it sits, which of its sockets holds its seat, what the table knows of it.</summary>
    private sealed class Guest(long id)
    {
        public long Id { get; } = id;

        public string Uid { get; } = TablePlay.Text(id);

        public bool Seated { get; set; }

        public int Place { get; set; } = -1;

        /// <summary>The socket that holds the seat now, by the order the player's sockets were opened in; −1 when none does.</summary>
        public int Current { get; set; } = -1;

        /// <summary>The player said "ready" on the socket that holds its seat now.</summary>
        public bool Ready { get; set; }

        /// <summary>Until when (on the run's clock) the table keeps quiet after the snapshot that answered this socket's join.</summary>
        public TimeSpan? QuietUntil { get; set; }

        /// <summary>When (on the run's clock) the socket that held the seat ended, while no other has taken it since.</summary>
        public TimeSpan? DroppedAt { get; set; }

        public bool Bound => Seated && Current >= 0;
    }

    /// <summary>One socket of a player: what it was told so far, and the client's page behind it.</summary>
    private sealed class Page(Guest guest, int index, TestSeat socket)
    {
        public Guest Guest { get; } = guest;

        public int Index { get; } = index;

        public TestSeat Socket { get; } = socket;

        public ClientPage Model { get; } = new(guest.Uid);

        /// <summary>The frames of this socket already read by the run.</summary>
        public int Seen { get; set; }

        /// <summary>Until when (on the run's clock) what is told to this socket after its first snapshot is held back.</summary>
        public TimeSpan QuietUntil { get; init; }

        /// <summary>When the bar this page draws for the seat to act is empty; null while it draws none.</summary>
        public TimeSpan? BarEnds { get; set; }

        /// <summary>The bar began with the turn (a 250 or a 251), not with a snapshot of a turn already running.</summary>
        public bool BarBeganWithTheTurn { get; set; }

        public bool IsCurrent => Guest.Bound && Guest.Current == Index;
    }

    /// <summary>What one socket must have been told by one thing done to the table: a frame's exact text, or what a frame must be.</summary>
    private sealed record Want(string? Text, Action<JsonNode>? Check)
    {
        public static implicit operator Want(string text) => new(text, null);

        public static Want That(Action<JsonNode> check) => new(null, check);
    }

    /// <summary>The round being played, as the rules account for it beside the table.</summary>
    private sealed class Live(int number, Deal deal, RoundState state, bool opening, HoldRequest hold)
    {
        /// <summary>The table's how-manieth deal, from 1.</summary>
        public int Number { get; } = number;

        public Deal Deal { get; } = deal;

        /// <summary>The player dealt in at each seat.</summary>
        public Dictionary<int, long> PlayerAt { get; } = hold.Seats.ToDictionary(seat => seat.Seat, seat => seat.PlayerId);

        public RoundState State { get; set; } = state;

        public bool Opening { get; } = opening;

        public long RoundId { get; } = hold.RoundId;

        /// <summary>Every card played on the table so far.</summary>
        public CardSet Played { get; set; } = CardSet.Empty;

        public RoundTranscript Transcript { get; set; } = new(deal);

        public Dictionary<int, int> OwnMoves { get; } = deal.Hands.ToDictionary(hand => hand.Seat, _ => 0);

        public Dictionary<int, int> MachineMoves { get; } = deal.Hands.ToDictionary(hand => hand.Seat, _ => 0);

        /// <summary>The clock the round asked for last: how long, and when it comes due on the run's clock.</summary>
        public TimeSpan Asked { get; set; }

        public TimeSpan Due { get; set; }

        /// <summary>The turn that runs began while the seat to act was in the quiet after its snapshot: its clock is that much longer.</summary>
        public bool BeganInTheSeatsQuiet { get; set; }

        public bool FirstTurn { get; set; } = true;

        public Dictionary<long, long> BalanceBefore { get; } = [];

        /// <summary>For each socket the table had when the round's result was told: how many frames it had been told before that result.</summary>
        public Dictionary<(long Player, int Socket), int> ToldBeforeTheResult { get; } = [];

        /// <summary>How many things had been done to the table when the round's result was told.</summary>
        public int InputsToTheResult { get; set; }
    }

    /// <summary>ONE table of a run: the stage it is played on, the rules' account of its round, and every socket it ever had.</summary>
    private sealed class TableRun : IAsyncDisposable
    {
        private static readonly long[] Stakes = [100, 1_000, 50_000, 10_000_000];
        private static readonly long[] Ids = [1001, 1002, 1003, 1004, 1005, 1006];
        private static readonly TimeSpan Quiet = TablePolicy.Default.SnapshotQuiet;

        // The client's own times, as the probes measured them at their worst (docs/soat/p6/phep-thu-client.md, S2): the
        // first turn's bar starts when the thirteenth card has landed, up to 2.08 s after the 250 was read; a page that
        // came through the table list has drawn its table up to 0.46 s after the 202. The bar itself is 20 s.
        private static readonly TimeSpan DealAnimationSeen = TimeSpan.FromMilliseconds(2_080);
        private static readonly TimeSpan SnapshotDrawnSeen = TimeSpan.FromMilliseconds(460);

        private static readonly JsonSerializerOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        private static readonly string[] Malformed =
        [
            "{}", """{"cs":null}""", """{"cs":"8"}""", """{"cs":[]}""", """{"cs":[[8]]}""", """{"cs":[8.5]}""", """{"cs":[-1]}""", """{"cs":[52]}""", """{"cs":[8,8]}""",
            """{"cs":[1099511627776]}""", """{"cs":[0,1,2,3,4,5,6,7,8,9,10,11,12,13]}""", """{"cs":{"a":1}}""", """{"cs":true}""",
        ];

        private readonly TienLenTableStage _stage;
        private readonly int _seed;
        private readonly Random _random;
        private readonly RunTally _tally;
        private readonly Dictionary<long, Guest> _guests = [];
        private readonly List<Page> _pages = [];
        private readonly List<Live> _rounds = [];
        private TimeSpan _now;
        private Live? _live;
        private int _dealt;
        private int _acts;

        private TableRun(TienLenTableStage stage, int seed, RunTally tally)
        {
            _stage = stage;
            _seed = seed;
            _random = new Random(seed);
            _tally = tally;
        }

        private TableWorld World => _stage.World;

        private string Where => $"table {_seed}, round {_dealt}, after {_acts} thing(s) done";

        public static async Task<TableRun> OpenAsync(int seed, RunTally tally)
        {
            var random = new Random(seed ^ 0x5bd1e995);
            return new TableRun(await TienLenTableStage.OpenAsync(Stakes[random.Next(Stakes.Length)], places: random.Next(3) == 0 ? 2 : 4), seed, tally);
        }

        public ValueTask DisposeAsync() => _stage.DisposeAsync();

        // ---- A table's life: rounds, one after the other.

        public async Task PlayAsync(int rounds)
        {
            for (var round = 0; round < rounds; round++)
            {
                await SeatAsync();
                await DealAsync();
                while (_live is { State.IsFinished: false })
                {
                    await ActAsync();
                }

                await ShowAsync();
            }

            // Not one fault of a table or of a command, not one round ended but by its settlement, not one error line.
            Assert.True(World.Meter.Sum("tables.actor.faults") == 0 && World.Meter.Sum("tables.command.faults") == 0, Where);
            Assert.DoesNotContain(World.Store.Calls, call => call.What is "void" or "quarantine");
            Assert.Empty(World.Log.Errors);
            Assert.False(World.Table.Glance.Closed, Where);
            Assert.Equal(rounds, World.Store.Rounds.Count);
            Assert.All(World.Store.Rounds, round => Assert.Equal(CardRoundStatus.Settled, World.Store.StatusOf(round)));
        }

        /// <summary>Before a deal: enough players at the table, most of them behind their seat.</summary>
        private async Task SeatAsync()
        {
            Refresh();
            var wanted = _stage.Places == 2 ? 2 : 2 + _random.Next(3);
            foreach (var id in Ids.OrderBy(_ => _random.Next()))
            {
                if (_guests.Values.Count(guest => guest.Seated) >= wanted)
                {
                    break;
                }

                if (!Guest(id).Seated)
                {
                    await SitAsync(Guest(id));
                }
            }

            foreach (var absent in _guests.Values.Where(guest => guest.Seated && !guest.Bound).ToList())
            {
                if (_random.Next(100) < 80 || _guests.Values.Count(guest => guest.Bound) < 2)
                {
                    await ComeBackAsync(absent);
                }
            }

            // Most of the time the quiet after those snapshots is over before the deal; sometimes the deal falls into it.
            if (_random.Next(100) < 70)
            {
                await PassTimeAsync(Quiet + TimeSpan.FromMilliseconds(_random.Next(1, 400)));
            }

            // A seat whose socket stayed away may have reached, in that time, the thirty seconds a waiting table keeps
            // it (the frame's idle policy, step P6.4b): it is gone, and whoever is left was told.
            Collect();
            Refresh();
        }

        /// <summary>The seats that are not the owner's say "ready" — but for some, who watch this round — and the owner starts.</summary>
        private async Task DealAsync()
        {
            var owner = Owner();
            Assert.True(owner.Bound, $"{Where}: the table's owner has no socket");
            foreach (var guest in _guests.Values.Where(guest => guest.Bound && guest != owner && !guest.Ready).OrderBy(guest => guest.Place).ToList())
            {
                var others = _guests.Values.Count(other => other.Bound && other != owner && (other.Ready || other.Place > guest.Place));
                if (others > 0 && _random.Next(100) < 20)
                {
                    continue;
                }

                await SayAsync(guest, TableWire.Ready, "{}");
                guest.Ready = true;
            }

            int[] places = [.. _guests.Values.Where(guest => guest.Bound && (guest == owner || guest.Ready)).Select(guest => guest.Place).Order()];
            var opening = _dealt == 0;
            var deal = TablePlay.DealFor(places, opening, _random);
            _stage.Plan(deal);
            Collect();
            var balances = _guests.Values.Where(guest => guest.Seated).ToDictionary(guest => guest.Id, guest => World.Store.MainOf(guest.Id));
            var holds = World.Store.Calls.Count(call => call.What == "hold");

            await SayAsync(owner, TableWire.Ready, "{}");

            var held = World.Store.Calls.Where(call => call.What == "hold").Select(call => (HoldRequest)call.Request!).ToList();
            Assert.True(held.Count == holds + 1, $"{Where}: the owner's start dealt nothing; it read [{string.Join(" | ", Current(owner).Socket.Errors)}]");
            var hold = held[^1];

            // What the hold recorded of the round: the seats the run meant, one hundred stakes each, and the game's word on the round.
            Assert.True(hold.Seats.Select(seat => seat.Seat).SequenceEqual(places), $"{Where}: seats {string.Join(',', hold.Seats.Select(seat => seat.Seat))} were held, the run meant {string.Join(',', places)}");
            Assert.Equal((1, _stage.Stake, 100 * _stage.Stake, 200, 1), (hold.GameId, hold.Stake, hold.Hold, hold.RakeBasisPoints, hold.RulesVersion));
            Assert.Equal(opening ? """{"opening":true}""" : """{"opening":false}""", hold.Parameters);
            Assert.True(_stage.UndrawnNumbers == 0, $"{Where}: the game drew other numbers than a deal's");

            var start = Round.Start(deal, opening ? LightBombsRules.OpeningRound : LightBombsRules.OtherRounds);
            _dealt++;
            _acts = 0;
            _live = new Live(_dealt, deal, start.State, opening, hold);
            _rounds.Add(_live);
            foreach (var (id, balance) in balances)
            {
                _live.BalanceBefore[id] = balance;
            }

            foreach (var guest in _guests.Values)
            {
                guest.Ready = false;
            }

            _tally.Rounds++;
            _tally.RoundsBySeats[places.Length]++;
            _tally.OpeningRounds += opening ? 1 : 0;

            if (start.State.Outcome is { } won)
            {
                // Over at the deal: no 250 at all — the seats that watch read "a round is on", then everybody the result.
                RunTally.Count(_tally.InstantWinsSeen, won.InstantWin!.Value);
                var result = ResultOf(_live);
                Told(ResultTold(Collect()), page => IsDealt(page.Guest) ? [result] : [Want.That(IsViewerSnapshot), result]);
                return;
            }

            ClockSet(TienLenClock.FirstTurn);
            // A seat the deal left out: "a round is on", then — the deal told — the round as everybody sees it.
            var dealt = _live;
            Told(Collect(), page => IsDealt(page.Guest) ? [DealOf(dealt, page.Guest.Place)] : [Want.That(IsViewerSnapshot), Want.That(WatchOf(dealt, page.Guest))]);
        }

        /// <summary>The result is shown; then the table waits again, and the run looks who still sits at it.</summary>
        private async Task ShowAsync()
        {
            var live = _live ?? throw new Xunit.Sdk.XunitException("No round was played.");
            var phase = live.State.Outcome!.InstantWin is null ? TienLenClock.ResultPhase : TienLenClock.InstantWinResultPhase;

            // The run goes on at this table, and a table nobody is left at closes. Who is left when it waits again: not
            // a seat the machine played every turn of, and not a seat whose socket will have been gone for as long as a
            // waiting table keeps it (the frame's idle policy, step P6.4b). If that is everybody, one of the players
            // whose socket ended comes back now, while the result is shown.
            bool MachineOnly(Guest guest) => IsDealt(guest) && live.MachineMoves[guest.Place] > 0 && live.OwnMoves[guest.Place] == 0;
            bool Stays(Guest guest) => !MachineOnly(guest) && (guest.Bound || guest.DroppedAt is not { } dropped || _now + phase - dropped < TablePolicy.Default.AbsentSeatKept);
            var sitting = _guests.Values.Where(guest => guest.Seated).ToList();
            if (!sitting.Any(Stays) && sitting.FirstOrDefault(guest => !guest.Bound && !MachineOnly(guest)) is { } back)
            {
                await ComeBackAsync(back);
            }

            await PassTimeAsync(phase);
            Collect();
            Assert.False(World.Table.Glance.InPlay, $"{Where}: the result phase did not end when the game said it would");

            // A seat the machine played every turn of is taken away. So is a seat whose socket has been gone, by the
            // moment the table waits again, for as long as a waiting table keeps such a seat (the frame's idle policy,
            // step P6.4b: TablePolicy.AbsentSeatKept — in the round itself nobody is taken away). Any other seat of the
            // round stays.
            var seated = World.Table.Glance.Seated;
            foreach (var (place, player) in live.Deal.Hands.Select(hand => (hand.Seat, Guest(PlayerAt(live, hand.Seat)))))
            {
                var machineOnly = live.MachineMoves[place] > 0 && live.OwnMoves[place] == 0;
                var absentTooLong = !player.Bound && player.DroppedAt is { } dropped && _now - dropped >= TablePolicy.Default.AbsentSeatKept;
                var gone = machineOnly || absentTooLong;
                Assert.True(seated.Contains(player.Id) != gone, $"{Where}: seat {place} made {live.OwnMoves[place]} move(s), the machine {live.MachineMoves[place]}, its socket {(player.Bound ? "is there" : $"ended at {player.DroppedAt}")} (now {_now}), and it {(gone ? "stayed" : "was taken away")}");
                _tally.SeatsTakenAway += machineOnly ? 1 : 0;
            }

            Refresh();
        }

        // ---- One thing done to a table in mid-round.

        private async Task ActAsync()
        {
            var live = _live!;
            _acts++;
            var toAct = Guest(PlayerAt(live, live.State.TurnSeat!.Value));
            var dice = _random.Next(100);
            if (dice < 48 && toAct.Bound)
            {
                await MoveAsync(toAct);
            }
            else if (dice < 60 || (dice < 48 && !toAct.Bound))
            {
                await RunOutAsync();
            }
            else if (dice < 71)
            {
                await SendWhatIsRefusedAsync(toAct);
            }
            else if (dice < 80)
            {
                await ComeBackInMidRoundAsync();
            }
            else if (dice < 84)
            {
                await DropAsync();
            }
            else if (dice < 88)
            {
                await SitDownInMidRoundAsync();
            }
            else if (dice < 91)
            {
                await ReadyWhileWatchingAsync();
            }
            else
            {
                // Time passes and nothing happens: never as far as the clock.
                await ThinkAsync(TimeSpan.FromSeconds(19));
                Told(Collect(), _ => []);
            }
        }

        /// <summary>The seat to act makes a move of its own, after a moment's thought.</summary>
        private async Task MoveAsync(Guest mover)
        {
            var live = _live!;
            await ThinkAsync(TimeSpan.FromMilliseconds(_random.Next(30, 3_000)));
            var move = TablePlay.Choose(live.State, _random);
            var result = Round.Apply(live.State, mover.Place, move);
            Assert.True(result.Accepted, $"{Where}: the run chose a move the rules refuse");

            // The cards go as a page sends them — in any order.
            var body = move.IsPass ? "{}" : $$"""{"cs":[{{string.Join(',', Codes(move.Cards).OrderBy(_ => _random.Next()))}}]}""";
            await SayAsync(mover, move.IsPass ? TienLenWire.Pass : TienLenWire.Play, body);

            Took(mover.Place, move, result, byMachine: false);
        }

        /// <summary>The clock of the turn runs out: the machine moves for the seat.</summary>
        private async Task RunOutAsync()
        {
            var live = _live!;
            var seat = live.State.TurnSeat!.Value;
            var move = Round.TimeoutMove(live.State);
            var result = Round.Apply(live.State, seat, move);

            // Not a moment before the clock is due.
            if (live.Due - _now > TimeSpan.FromMilliseconds(1))
            {
                await PassTimeAsync(live.Due - _now - TimeSpan.FromMilliseconds(1));
                Told(Collect(), _ => []);
            }

            // V39: the machine moves NOW (live.Due). On every page that draws a bar for this seat, the bar was empty
            // before the page reads that move — a page still in its quiet reads it when the quiet is over —, and on the
            // seat's own page, where the bar began with the turn, a whole margin before the move is even made.
            foreach (var page in _pages)
            {
                if (!page.IsCurrent || page.BarEnds is not { } barEnds)
                {
                    continue;
                }

                var margin = (live.Due > page.QuietUntil ? live.Due : page.QuietUntil) - barEnds;
                if (margin <= TimeSpan.Zero)
                {
                    Assert.Fail($"{Where}: the page of socket {page.Index} of player {page.Guest.Id} still shows {-margin.TotalMilliseconds} ms of the bar of seat {seat} when it reads the machine's move");
                }

                _tally.BarsAgainstTheMachine++;
                _tally.LeastMargin = margin < _tally.LeastMargin ? margin : _tally.LeastMargin;
                if (page.Guest.Place == seat && IsDealt(page.Guest) && page.BarBeganWithTheTurn)
                {
                    var own = live.Due - barEnds;
                    if (own < TienLenClock.TurnMargin)
                    {
                        Assert.Fail($"{Where}: the page of socket {page.Index} of player {page.Guest.Id} — the seat the machine moves for — had its bar and only {own.TotalMilliseconds} ms after it");
                    }

                    _tally.LeastMarginOfTheSeatItself = own < _tally.LeastMarginOfTheSeatItself ? own : _tally.LeastMarginOfTheSeatItself;
                }
            }

            _tally.ClocksRunOutAfterSuchATurn += live.BeganInTheSeatsQuiet ? 1 : 0;
            await PassTimeAsync(live.Due - _now);

            _tally.MachineLeads += move.IsPass ? 0 : 1;
            _tally.MachinePasses += move.IsPass ? 1 : 0;
            Took(seat, move, result, byMachine: true);
        }

        /// <summary>
        /// The rules took a move: the round goes on in the run's account, and every socket bound to the table must have
        /// been told exactly what the contract writes for what the rules say happened — a 251, or the round's result.
        /// </summary>
        private void Took(int seat, Move move, MoveResult result, bool byMachine)
        {
            var live = _live!;
            live.State = result.State;
            live.Played = live.Played.Union(move.Cards);
            live.Transcript = live.Transcript.With(seat, move, byMachine);
            (byMachine ? live.MachineMoves : live.OwnMoves)[seat]++;
            live.FirstTurn = false;

            var reset = result.Events.OfType<TrickReset>().Any();
            _tally.Plays += move.IsPass ? 0 : 1;
            _tally.Passes += move.IsPass ? 1 : 0;
            _tally.TrickResets += reset ? 1 : 0;
            _tally.Chops += result.Chop is null ? 0 : 1;

            if (result.State.Outcome is { } outcome)
            {
                _tally.ChopsThatEndedARound += result.Chop is null ? 0 : 1;
                Assert.Equal(outcome, Assert.IsType<RoundFinished>(Assert.Single(result.Events)).Outcome);
                var end = ResultOf(live);
                Told(ResultTold(Collect(reset)), _ => [end]);
                return;
            }

            // What the rules say happened, and the ONE frame it is told by. A new trick is told by none.
            var uid = PlayerAt(live, seat);
            var amount = result.Chop is null ? "" : ",\"mX\":" + TablePlay.Text(result.Chop.PriceInUnits * _stage.Stake);
            var frame = result.Events[0] switch
            {
                CardsPlayed played when played.Seat == seat && result.Events.Length == 1 =>
                    $$$"""[5,{"cmd":251,"fP":{"uid":"{{{uid}}}","pS":1,"dCs":{{{Wire(played.Play.Cards)}}}{{{amount}}}},"tP":{"uid":"{{{PlayerAt(live, played.NextSeat)}}}"}}]""",
                TurnPassed passed when passed.Seat == seat && result.Events.Length == (reset ? 2 : 1) =>
                    $$$"""[5,{"cmd":251,"fP":{"uid":"{{{uid}}}","pS":2},"tP":{"uid":"{{{PlayerAt(live, passed.NextSeat)}}}"}}]""",
                _ => throw new Xunit.Sdk.XunitException($"{Where}: the rules told of [{string.Join(", ", result.Events.Select(told => told.GetType().Name))}]"),
            };

            ClockSet(TienLenClock.Turn);
            Told(Collect(reset), _ => [frame]);
        }

        /// <summary>Something no table takes as a move: refused in the contract's words to its sender alone, or dropped unanswered.</summary>
        private async Task SendWhatIsRefusedAsync(Guest toAct)
        {
            var live = _live!;
            var dealt = _guests.Values.Where(guest => guest.Bound && IsDealt(guest)).ToList();
            var others = dealt.Where(guest => guest != toAct).ToList();
            var watching = _guests.Values.Where(guest => guest.Bound && !IsDealt(guest)).ToList();
            var replaced = _pages.Where(page => !page.IsCurrent && page.Guest.Seated).ToList();
            var table = live.State.OnTable;

            // (who, on which socket, what, the rules' own answer to it — null where the table does not even ask the rules)
            var ways = new List<(Guest Sender, int Socket, long Command, string Body, MoveRefusal? Refusal)>();
            if (toAct.Bound)
            {
                ways.Add((toAct, toAct.Current, TienLenWire.Play, Malformed[_random.Next(Malformed.Length)], Round.Play(live.State, toAct.Place, null).Refusal));
                if (table is null)
                {
                    // A pass by the seat that leads: the client sends one whenever its two counts of a trick disagree.
                    ways.AddRange(Enumerable.Repeat((toAct, toAct.Current, TienLenWire.Pass, "{}", Round.Pass(live.State, toAct.Place).Refusal), 4));
                }

                // A card of its own that is no answer to the table, and a card that was played already.
                if (live.State.HandOf(toAct.Place).Select(card => new[] { card.Code }).FirstOrDefault(codes => Round.Play(live.State, toAct.Place, codes).Refusal is not null) is { } low)
                {
                    ways.Add((toAct, toAct.Current, TienLenWire.Play, $$"""{"cs":[{{low[0]}}]}""", Round.Play(live.State, toAct.Place, low).Refusal));
                }

                if (!live.Played.IsEmpty)
                {
                    int[] gone = [live.Played.ElementAt(_random.Next(live.Played.Count)).Code];
                    ways.Add((toAct, toAct.Current, TienLenWire.Play, $$"""{"cs":[{{gone[0]}}]}""", Round.Play(live.State, toAct.Place, gone).Refusal));
                }

                ways.Add((toAct, toAct.Current, 900, """{"cs":[8]}""", null));
            }

            foreach (var other in others)
            {
                int[] lowest = [live.State.HandOf(other.Place).Lowest.Code];
                ways.Add((other, other.Current, TienLenWire.Play, $$"""{"cs":[{{lowest[0]}}]}""", Round.Play(live.State, other.Place, lowest).Refusal));
                ways.Add((other, other.Current, TienLenWire.Pass, "{}", Round.Pass(live.State, other.Place).Refusal));
                ways.Add((other, other.Current, TienLenWire.Play, Malformed[_random.Next(Malformed.Length)], Round.Play(live.State, other.Place, null).Refusal));
            }

            foreach (var viewer in watching)
            {
                ways.Add((viewer, viewer.Current, _random.Next(2) == 0 ? TienLenWire.Play : TienLenWire.Pass, """{"cs":[8]}""", null));
            }

            foreach (var old in replaced)
            {
                ways.Add((old.Guest, old.Index, TienLenWire.Pass, "{}", null));
            }

            if (ways.Count == 0)
            {
                await RunOutAsync();
                return;
            }

            var (sender, socket, command, body, refusal) = ways[_random.Next(ways.Count)];
            await _stage.SayAsync(sender.Id, socket, command, body);

            if (refusal is null)
            {
                // Not from a seat of the deal through its current socket, or no command of the game: nobody reads anything.
                _tally.Dropped++;
                Told(Collect(), _ => []);
                return;
            }

            var words = refusal switch
            {
                MoveRefusal.NotYourTurn => "Chưa tới lượt của bạn.",
                MoveRefusal.MustLead => "Bạn đang được đánh trước, hãy ra bài.",
                _ => "Bài đánh không hợp lệ!",
            };
            RunTally.Count(_tally.Refusals, words);
            Told(Collect(), page => page.Guest == sender ? [$$"""[5,{"cmd":1,"mgs":"{{words}}"}]"""] : []);
        }

        /// <summary>A player with a seat comes back on a new socket: to its round, or to watch one.</summary>
        private async Task ComeBackInMidRoundAsync()
        {
            var seated = _guests.Values.Where(guest => guest.Seated).ToList();
            var guest = seated[_random.Next(seated.Count)];
            var expected = IsDealt(guest) ? Want.That(ResumeOf(_live!, guest)) : Want.That(WatchOf(_live!, guest));
            await ComeBackAsync(guest);
            _tally.ViewerSnapshots += IsDealt(guest) ? 0 : 1;
            Told(Collect(), page => page.Guest == guest ? [expected] : []);
        }

        /// <summary>A socket ends; its seat stays. Nobody is told anything.</summary>
        private async Task DropAsync()
        {
            var bound = _guests.Values.Where(guest => guest.Bound).ToList();
            if (bound.Count == 0)
            {
                await RunOutAsync();
                return;
            }

            var guest = bound[_random.Next(bound.Count)];
            await _stage.DetachAsync(guest.Id, guest.Current);
            guest.Current = -1;
            guest.Ready = false;
            guest.QuietUntil = null;
            guest.DroppedAt = _now;
            _tally.Detaches++;
            Told(Collect(), _ => []);
        }

        /// <summary>Somebody sits down while the round is on: it watches — the round as everybody sees it, "sat down" for everybody else.</summary>
        private async Task SitDownInMidRoundAsync()
        {
            var free = Ids.Where(id => !Guest(id).Seated).ToList();
            if (free.Count == 0 || _guests.Values.Count(guest => guest.Seated) >= _stage.Places)
            {
                await ComeBackInMidRoundAsync();
                return;
            }

            var guest = Guest(free[_random.Next(free.Count)]);
            await SitAsync(guest);
            _tally.Newcomers++;
            _tally.ViewerSnapshots++;
            Told(Collect(), page => page.Guest == guest
                ? [Want.That(WatchOf(_live!, guest))]
                : [Want.That(frame => Assert.Equal((200, 1, guest.Uid), ((long)frame[1]!["cmd"]!, (long)frame[1]!["t"]!, (string)frame[1]!["p"]!["uid"]!)))]);
        }

        /// <summary>A seat that watches says "ready" for the next round: its own page hears it at once, nobody else does.</summary>
        private async Task ReadyWhileWatchingAsync()
        {
            var watching = _guests.Values.Where(guest => guest.Bound && !IsDealt(guest)).ToList();
            if (watching.Count == 0)
            {
                await ComeBackInMidRoundAsync();
                return;
            }

            var guest = watching[_random.Next(watching.Count)];
            await SayAsync(guest, TableWire.Ready, "{}");
            guest.Ready = true;
            _tally.ViewersReady++;
            Told(Collect(), page => page.Guest == guest ? [$$"""[5,{"cmd":5,"uid":"{{guest.Uid}}"}]"""] : []);
        }

        // ---- What a frame must be.

        /// <summary>250 for the seat at <paramref name="place"/>: its own thirteen cards, weakest first; who plays first; who was dealt in.</summary>
        private static string DealOf(Live live, int place) =>
            $$"""[5,{"cmd":250,"cs":{{Wire(live.Deal.Hands.Single(hand => hand.Seat == place).Hand)}},"tP":{"uid":"{{PlayerAt(live, live.Deal.FirstSeat)}}"},"lpi":[{{string.Join(',', live.Deal.Hands.Select(hand => $"\"{PlayerAt(live, hand.Seat)}\""))}}]}]""";

        /// <summary>
        /// 252 of the round that is over — and, before it is written out, the money: what the table handed the store is
        /// the rules' settlement of the outcome, the store took it, and the record plays the round again to the same end.
        /// </summary>
        private string ResultOf(Live live)
        {
            var outcome = live.State.Outcome!;
            var paid = CardCountSettlement.Settle(outcome, _stage.Stake, LightBombsRules.DefaultRakeBasisPoints);
            var request = World.Store.Calls.Where(call => call.What == "settle").Select(call => (SettleRequest)call.Request!).LastOrDefault(settle => settle.RoundId == live.RoundId)
                ?? throw new Xunit.Sdk.XunitException($"{Where}: the round is over under the rules and no settlement was sent");

            // Seat by seat: the net (chop money in it), the rake, the turns the seat had and those the machine played.
            Assert.Equal(
                paid.Seats.Select(seat => new SettledSeatRow(seat.Seat, seat.Net, seat.RakePaid, live.OwnMoves[seat.Seat] + live.MachineMoves[seat.Seat], live.MachineMoves[seat.Seat])),
                request.Seats);
            Assert.True((paid.Collected, paid.Rake) == (request.Collected, request.Rake), $"{Where}: the rake's base and the rake");
            Assert.True(World.Store.StatusOf(live.RoundId) == CardRoundStatus.Settled && World.Store.CollectedOf(live.RoundId) == paid.Collected, $"{Where}: the store did not take the settlement");
            foreach (var seat in paid.Seats)
            {
                var player = PlayerAt(live, seat.Seat);
                Assert.True(World.Store.MainOf(player) == live.BalanceBefore[player] + seat.Net && World.Store.StackOf(player) == 0, $"{Where}: seat {seat.Seat} was not paid its net");
            }

            _tally.WinnersBelowZero += paid.Seats.Single(seat => seat.Seat == outcome.WinnerSeat).Net < 0 ? 1 : 0;

            // The record: this deal, these moves, the machine's marked — and played again, this outcome.
            Assert.Equal(RoundTranscript.Format, request.RecordFormat);
            var record = RoundTranscript.Decode(request.RecordFormat, request.Record.Span);
            Assert.Equal(live.Deal.Hands, record.Deal.Hands);
            Assert.Equal(live.Deal.FirstSeat, record.Deal.FirstSeat);
            Assert.Equal(live.Transcript.Moves, record.Moves);
            var again = record.Replay(live.Opening ? LightBombsRules.OpeningRound : LightBombsRules.OtherRounds).Outcome
                ?? throw new Xunit.Sdk.XunitException($"{Where}: played again, the record is a round that is not over");
            Assert.True(again.WinnerSeat == outcome.WinnerSeat && again.InstantWin == outcome.InstantWin && again.Hands.SequenceEqual(outcome.Hands) && again.Chops.SequenceEqual(outcome.Chops), $"{Where}: played again, the record ends otherwise");

            string Row(SeatHand hand, string more = "") =>
                $$"""{"uid":"{{PlayerAt(live, hand.Seat)}}","m":{{World.Store.MainOf(PlayerAt(live, hand.Seat))}},"mX":{{paid.Seats.Single(seat => seat.Seat == hand.Seat).Net}},"cs":{{Wire(hand.Hand)}}{{more}}}""";

            if (outcome.InstantWin is { } kind)
            {
                return $$"""[5,{"cmd":252,"ps":[{{string.Join(',', outcome.Hands.Select(hand => Row(hand, hand.Seat == outcome.WinnerSeat ? $",\"whR\":{(int)kind}" : "")))}}]}]""";
            }

            var winner = PlayerAt(live, outcome.WinnerSeat);
            return $$"""[5,{"cmd":252,"fP":{"uid":"{{winner}}","dCs":{{Wire(outcome.FinishingPlay!.Cards)}},"m":{{World.Store.MainOf(winner)}},"mX":{{paid.Seats.Single(seat => seat.Seat == outcome.WinnerSeat).Net}}},"ps":[{{string.Join(',', outcome.Hands.Where(hand => hand.Seat != outcome.WinnerSeat).Select(hand => Row(hand)))}}]}]""";
        }

        /// <summary>
        /// 202 with <c>re: 1</c> for a seat of the round, as the round stands when the seat asks: its own cards in its own
        /// row and in no other, a status and a count in every row, the table, and what is left of the bar.
        /// </summary>
        private Action<JsonNode> ResumeOf(Live live, Guest guest)
        {
            var state = live.State;
            var hand = state.HandOf(guest.Place);
            var onTable = state.OnTable is { } play ? Wire(play.Cards) : "[]";
            var left = live.Due - _now < live.Asked ? live.Due - _now : live.Asked;
            var bar = Math.Clamp((long)(left - TienLenClock.TurnMargin).TotalMilliseconds, 0, 20_000);
            var rows = _guests.Values.Where(seated => seated.Seated).OrderBy(seated => seated.Place).Select(seated =>
            {
                if (!IsDealt(seated))
                {
                    return $"{seated.Uid}: pS 0, rmC 0";
                }

                var held = state.Seats.Single(seat => seat.Seat == seated.Place);
                var status = held.Seat == state.TurnSeat ? 3 : held.HasPassed ? 2 : 1;
                return $"{seated.Uid}: pS {status}, rmC {held.Hand.Count}{(seated == guest ? $", cs {Wire(hand)}" : "")}";
            }).ToList();
            var moment = live.FirstTurn ? "in the first turn"
                : state.TurnSeat == guest.Place ? state.OnTable is null ? "to act, leading" : "to act"
                : state.Seats.Single(seat => seat.Seat == guest.Place).HasPassed ? "passed" : "waiting";

            return frame =>
            {
                var body = frame[1]!.AsObject();
                Assert.Equal((202, 3, 1, onTable, bar), ((long)body["cmd"]!, (long)body["gS"]!, (long)body["re"]!, body["ldc"]!.ToJsonString(), (long)body["rmT"]!));
                Assert.Equal((_stage.Stake, _stage.Places, 5_000), ((long)body["b"]!, (long)body["Mu"]!, (long)body["tfeg"]!));
                Assert.Equal(
                    rows,
                    body["ps"]!.AsArray().Select(row => $"{(string)row!["uid"]!}: pS {(long)row["pS"]!}, rmC {(long)row["rmC"]!}{(row["cs"] is { } cs ? $", cs {cs.ToJsonString()}" : "")}"));
                RunTally.Count(_tally.Resumes, moment);
            };
        }

        /// <summary>
        /// 202 with <c>re: 1</c> for a seat that only WATCHES the round (IWatchedRound; the owner, 2026-11-02): a status and a
        /// count in every row, an EMPTY hand in the watcher's own row and no hand in any other, the table, what is left of the bar.
        /// </summary>
        private Action<JsonNode> WatchOf(Live live, Guest guest)
        {
            var state = live.State;
            var onTable = state.OnTable is { } play ? Wire(play.Cards) : "[]";
            var left = live.Due - _now < live.Asked ? live.Due - _now : live.Asked;
            var bar = Math.Clamp((long)(left - TienLenClock.TurnMargin).TotalMilliseconds, 0, 20_000);
            var rows = _guests.Values.Where(seated => seated.Seated).OrderBy(seated => seated.Place).Select(seated =>
            {
                if (!IsDealt(seated))
                {
                    return $"{seated.Uid}: pS 0, rmC 0{(seated == guest ? ", cs []" : "")}";
                }

                var held = state.Seats.Single(seat => seat.Seat == seated.Place);
                var status = held.Seat == state.TurnSeat ? 3 : held.HasPassed ? 2 : 1;
                return $"{seated.Uid}: pS {status}, rmC {held.Hand.Count}";
            }).ToList();

            return frame =>
            {
                var body = frame[1]!.AsObject();
                Assert.Equal((202, 3, 1, onTable, bar), ((long)body["cmd"]!, (long)body["gS"]!, (long)body["re"]!, body["ldc"]!.ToJsonString(), (long)body["rmT"]!));
                Assert.Equal((_stage.Stake, _stage.Places, 5_000), ((long)body["b"]!, (long)body["Mu"]!, (long)body["tfeg"]!));
                Assert.Equal(
                    rows,
                    body["ps"]!.AsArray().Select(row => $"{(string)row!["uid"]!}: pS {(long)row["pS"]!}, rmC {(long)row["rmC"]!}{(row["cs"] is { } cs ? $", cs {cs.ToJsonString()}" : "")}"));
                RunTally.Count(_tally.Resumes, "watching");
            };
        }

        /// <summary>The table's plain snapshot for a seat that watches a round: "a round is on", and nothing of the round.</summary>
        private void IsViewerSnapshot(JsonNode frame)
        {
            var body = frame[1]!.AsObject();
            Assert.Equal(["cmd", "b", "gS", "rmT", "aid", "Mu", "hpwd", "tfeg", "ps"], body.Select(pair => pair.Key));
            Assert.Equal((202, 3, 0), ((long)body["cmd"]!, (long)body["gS"]!, (long)body["rmT"]!));
            Assert.All(body["ps"]!.AsArray(), row => Assert.Equal(["uid", "sit", "dn", "m", "C", "a", "r"], row!.AsObject().Select(pair => pair.Key)));
        }

        // ---- Reading what every socket was told.

        /// <summary>
        /// Everything every socket of the table was told since the run last looked — each frame scanned for cards as its
        /// bytes show them, and read by the page behind its socket.
        /// </summary>
        /// <param name="newTrick">The rules started a new trick with the move just made; null when no move was made.</param>
        private Dictionary<Page, List<JsonNode>> Collect(bool? newTrick = null)
        {
            var told = new Dictionary<Page, List<JsonNode>>();
            foreach (var page in _pages)
            {
                var watch = page.Socket.Watch;
                var fresh = new List<JsonNode>();
                for (var index = page.Seen; index < watch.Frames.Count; index++)
                {
                    var frame = watch.Frames[index];
                    var where = $"{Where}: frame {index} of socket {page.Index} of player {page.Guest.Id}";

                    // Told to the binding this socket was given, and to no other.
                    Assert.True(ReferenceEquals(page.Socket.Binding, watch.Named[index]), $"{where} was told for another binding");

                    // V1: the cards its BYTES show are this seat's own cards now, or cards played on the table.
                    if (CardScan.CardsShown(watch.Bytes[index], watch.JsonBytes[index], where) is { } shown)
                    {
                        var allowed = MaySee(page.Guest);
                        Assert.True(allowed.ContainsAll(shown), $"{where} shows {shown.Except(allowed).Count} card(s) its seat may not see: {frame.ToJsonString()}");
                        _tally.CardsShown += shown.Count;
                    }

                    _tally.Frames++;
                    var command = (long)frame[0]! == TableWire.ExtensionResponse ? (long)frame[1]!["cmd"]! : -(long)frame[0]!;
                    RunTally.Count(_tally.FramesByCommand, command);

                    // V4: the page behind the socket counts the passes; it clears its table when the rules start a new trick.
                    var playing = page.Model.Playing;
                    var cleared = page.Model.Read(frame, where);
                    if (command == TienLenWire.Move)
                    {
                        Assert.True(_live is { } live && live.Deal.Hands.Any(hand => TablePlay.Text(PlayerAt(live, hand.Seat)) == (string)frame[1]!["tP"]!["uid"]!), $"{where}: the turn goes to nobody of the round");
                        if (playing)
                        {
                            Assert.True(cleared == (newTrick == true), $"{where}: the page {(cleared ? "cleared" : "kept")} its table and the rules {(newTrick == true ? "started" : "did not start")} a new trick");
                        }

                        _tally.ClientClears += cleared ? 1 : 0;
                    }

                    // V39: the bar the page draws from this frame — from the moment it READS it: at once for the snapshot
                    // that answered its join, and for everything else not before the quiet after that snapshot is over.
                    var read = index == 0 || _now > page.QuietUntil ? _now : page.QuietUntil;
                    switch (command)
                    {
                        case TienLenWire.Deal:
                            (page.BarEnds, page.BarBeganWithTheTurn) = (read + DealAnimationSeen + TienLenClock.TurnBar, true);
                            break;
                        case TienLenWire.Move:
                            (page.BarEnds, page.BarBeganWithTheTurn) = (read + TienLenClock.TurnBar, true);
                            break;
                        case TableWire.Snapshot when frame[1]!["re"] is not null:
                            (page.BarEnds, page.BarBeganWithTheTurn) = (read + SnapshotDrawnSeen + TimeSpan.FromMilliseconds((long)frame[1]!["rmT"]!), false);
                            break;
                        case TableWire.Snapshot or TienLenWire.Finish:
                            page.BarEnds = null;
                            break;
                        default:
                            break;
                    }

                    fresh.Add(frame);
                }

                page.Seen = watch.Frames.Count;
                told[page] = fresh;
            }

            return told;
        }

        /// <summary>
        /// What one thing done to the table told: for each socket that holds a seat, exactly what <paramref name="wanted"/>
        /// says — and for every socket that holds none, nothing at all.
        /// </summary>
        private void Told(Dictionary<Page, List<JsonNode>> told, Func<Page, Want[]> wanted)
        {
            foreach (var (page, frames) in told)
            {
                var where = $"{Where}: socket {page.Index} of player {page.Guest.Id}";
                if (!page.IsCurrent)
                {
                    Assert.True(frames.Count == 0, $"{where} holds no seat and was told {frames.Count} frame(s): {string.Join(" ", frames.Select(frame => frame.ToJsonString(Plain)))}");
                    continue;
                }

                var wants = wanted(page);
                Assert.True(frames.Count == wants.Length, $"{where} was told {frames.Count} frame(s) where {wants.Length} are due: {string.Join(" ", frames.Select(frame => frame.ToJsonString(Plain)))}");
                for (var index = 0; index < wants.Length; index++)
                {
                    if (wants[index].Text is { } text)
                    {
                        Assert.True(text == frames[index].ToJsonString(Plain), $"{where} was told{Environment.NewLine}{frames[index].ToJsonString(Plain)}{Environment.NewLine}where the contract writes{Environment.NewLine}{text}");
                    }
                    else
                    {
                        wants[index].Check!(frames[index]);
                    }
                }
            }
        }

        /// <summary>The cards a player's socket may be shown now: its own hand while its round is played, and what was played on the table.</summary>
        private CardSet MaySee(Guest guest) =>
            _live is not { State.IsFinished: false } live ? CardSet.Empty
            : IsDealt(guest) ? live.Played.Union(live.State.HandOf(guest.Place))
            : live.Played;

        // ---- The table as the run knows it.

        private Guest Guest(long id) => _guests.TryGetValue(id, out var guest) ? guest : _guests[id] = new Guest(id);

        private Page Current(Guest guest) => _pages.Single(page => page.Guest == guest && page.Index == guest.Current);

        private bool IsDealt(Guest guest) => _live is { } live && guest.Seated && live.Deal.Hands.Any(hand => hand.Seat == guest.Place) && PlayerAt(live, guest.Place) == guest.Id;

        private static long PlayerAt(Live live, int place) => live.PlayerAt[place];

        /// <summary>The table's owner, as a socket that holds a seat was last told: by a 203, or by the row marked <c>C</c> of its last snapshot.</summary>
        private Guest Owner()
        {
            var page = Current(_guests.Values.First(guest => guest.Bound));
            foreach (var frame in page.Socket.Watch.Frames.Reverse())
            {
                if ((long)frame[0]! == TableWire.ExtensionResponse && (long)frame[1]!["cmd"]! == TableWire.OwnerChange)
                {
                    return Guest(long.Parse((string)frame[1]!["uid"]!, System.Globalization.CultureInfo.InvariantCulture));
                }

                if ((long)frame[0]! == TableWire.ExtensionResponse && (long)frame[1]!["cmd"]! == TableWire.Snapshot)
                {
                    var row = frame[1]!["ps"]!.AsArray().Single(seat => (bool)seat!["C"]!);
                    return Guest(long.Parse((string)row!["uid"]!, System.Globalization.CultureInfo.InvariantCulture));
                }
            }

            throw new Xunit.Sdk.XunitException($"{Where}: no socket was ever told who owns the table");
        }

        /// <summary>Who still sits at the table: a seat the table took away is gone, and so is the socket that held it.</summary>
        private void Refresh()
        {
            var seated = World.Table.Glance.Seated;
            foreach (var guest in _guests.Values.Where(guest => guest.Seated && !seated.Contains(guest.Id)))
            {
                guest.Seated = false;
                guest.Current = -1;
                guest.Ready = false;
                guest.QuietUntil = null;
                guest.Place = -1;
            }
        }

        private async Task SitAsync(Guest guest)
        {
            var socket = await _stage.SitAsync(guest.Id) ?? throw new Xunit.Sdk.XunitException($"{Where}: no place for player {guest.Id}");
            guest.Seated = true;
            guest.Place = socket.Place;
            Opened(guest, socket);
        }

        private async Task ComeBackAsync(Guest guest)
        {
            Opened(guest, await _stage.RejoinAsync(guest.Id));
        }

        private void Opened(Guest guest, TestSeat socket)
        {
            guest.Current = _stage.SocketsOf(guest.Id).Count - 1;
            guest.Ready = false;
            guest.QuietUntil = _now + Quiet;
            guest.DroppedAt = null;
            _pages.Add(new Page(guest, guest.Current, socket) { QuietUntil = _now + Quiet });
        }

        private Task SayAsync(Guest guest, long command, string body) => _stage.SayAsync(guest.Id, guest.Current, command, body);

        private async Task PassTimeAsync(TimeSpan by)
        {
            await _stage.AdvanceAsync(by);
            _now += by;
        }

        /// <summary>Some time passes within the turn that runs: at most <paramref name="most"/>, and never as far as its clock.</summary>
        private async Task ThinkAsync(TimeSpan most)
        {
            var room = _live!.Due - _now - TimeSpan.FromMilliseconds(1_500);
            var by = room < most ? room : most;
            if (by > TimeSpan.Zero)
            {
                await PassTimeAsync(TimeSpan.FromMilliseconds(_random.Next(1, (int)by.TotalMilliseconds + 1)));
            }
        }

        /// <summary>
        /// The round asked for a clock for the seat to act: due after what it asked — and, when that seat is still in the
        /// quiet after the snapshot that answered its join, after what is left of the quiet on top.
        /// </summary>
        private void ClockSet(TimeSpan asked)
        {
            var live = _live!;
            var toAct = Guest(PlayerAt(live, live.State.TurnSeat!.Value));
            var quiet = toAct.QuietUntil is { } until && until > _now ? until - _now : TimeSpan.Zero;
            live.Asked = asked;
            live.Due = _now + asked + quiet;
            live.BeganInTheSeatsQuiet = quiet > TimeSpan.Zero;
            _tally.TurnsBegunInTheSeatsQuiet += live.BeganInTheSeatsQuiet ? 1 : 0;
        }

        // ---- The second scanner: the same table, with the cards one seat never saw exchanged.

        /// <summary>The round's result was just told: where it stands in what each socket was told, and in what was done to the table.</summary>
        private Dictionary<Page, List<JsonNode>> ResultTold(Dictionary<Page, List<JsonNode>> told)
        {
            var live = _live!;
            foreach (var (page, frames) in told)
            {
                var result = frames.FindIndex(frame => (long)frame[0]! == TableWire.ExtensionResponse && (long)frame[1]!["cmd"]! == TienLenWire.Finish);
                live.ToldBeforeTheResult[(page.Guest.Id, page.Index)] = result < 0 ? page.Seen : page.Seen - frames.Count + result;
            }

            live.InputsToTheResult = _stage.Script.Count;
            return told;
        }

        /// <summary>
        /// Non-interference (docs/THIET-KE-P6.md V1, scanner b): one round of this table is dealt again with cards that ONE
        /// player never saw exchanged among those who held them - the other seats' cards that were never played, and the
        /// cards nobody was dealt - and the table is played again, input for input, up to that round's result. Every byte
        /// every socket of that player was sent before the result, in both codecs, must be the same: what a seat is never
        /// shown may be anything. It reads no frame's shape, so it also finds a card told in a form the first scanner
        /// does not know.
        /// </summary>
        public async Task ReplayWithOtherHiddenCardsAsync()
        {
            var round = _rounds[_random.Next(_rounds.Count)];
            var rules = round.Opening ? LightBombsRules.OpeningRound : LightBombsRules.OtherRounds;
            var deal = round.Deal;
            var dealt = round.PlayerAt.Values.ToList();
            var known = round.ToldBeforeTheResult.Keys.Select(socket => socket.Player).Distinct().ToList();
            var watcher = _random.Next(4) > 0 ? dealt[_random.Next(dealt.Count)] : known[_random.Next(known.Count)];
            var ownSeat = round.PlayerAt.Where(seat => seat.Value == watcher).Select(seat => (int?)seat.Key).FirstOrDefault();

            // The cards the watcher never saw before the result: not its own, and not played. Each of the other holders -
            // a seat, or the cards nobody was dealt - gives one and takes one, as long as the rules still play the round
            // move for move as it was played (the machine's leads among them: a seat's lowest card stays its lowest).
            var hands = deal.Hands.ToDictionary(hand => hand.Seat, hand => hand.Hand);
            var stock = deal.Hands.Aggregate(CardSet.FullDeck, (cards, hand) => cards.Except(hand.Hand));
            var holders = deal.Hands.Where(hand => hand.Seat != ownSeat).Select(hand => (int?)hand.Seat).Append(null).ToList();
            var wasOver = Round.Start(deal, rules).State.IsFinished;
            var swaps = 0;
            for (var attempt = 0; attempt < 40; attempt++)
            {
                var from = holders[_random.Next(holders.Count)];
                var to = holders[_random.Next(holders.Count)];
                var gives = (from is { } giver ? hands[giver] : stock).Except(round.Played);
                var takes = (to is { } taker ? hands[taker] : stock).Except(round.Played);
                if (from == to || gives.IsEmpty || takes.IsEmpty)
                {
                    continue;
                }

                var given = CardSet.Of(gives.ElementAt(_random.Next(gives.Count)));
                var taken = CardSet.Of(takes.ElementAt(_random.Next(takes.Count)));
                var (handsBefore, stockBefore) = (new Dictionary<int, CardSet>(hands), stock);
                Exchange(from, given, taken);
                Exchange(to, taken, given);

                var other = new Deal(hands.Select(hand => new SeatHand(hand.Key, hand.Value)), deal.FirstSeat);
                if (Round.Start(other, rules).State.IsFinished == wasOver && PlaysTheSame(other, round.Transcript, rules))
                {
                    swaps++;
                    continue;
                }

                (hands, stock) = (handsBefore, stockBefore);
            }

            void Exchange(int? holder, CardSet gives, CardSet takes)
            {
                if (holder is { } seat)
                {
                    hands[seat] = hands[seat].Except(gives).Union(takes);
                }
                else
                {
                    stock = stock.Except(gives).Union(takes);
                }
            }

            _tally.Replays++;
            _tally.ReplayedSwaps += swaps;
            if (swaps == 0)
            {
                _tally.ReplaysThatChangedNothing++;
                return;
            }

            var changed = new Deal(hands.Select(hand => new SeatHand(hand.Key, hand.Value)), deal.FirstSeat);
            await using var again = await TienLenTableStage.ReplayAsync(_stage, round.InputsToTheResult, (number, planned) => number == round.Number ? changed : planned);
            Assert.True(again.World.Meter.Sum("tables.actor.faults") == 0 && again.World.Meter.Sum("tables.command.faults") == 0, $"table {_seed}, played again: a fault");

            // Socket by socket, frame by frame, both codecs: the same bytes up to the result.
            var where = $"table {_seed}, round {round.Number} played again with {swaps} hidden card(s) exchanged";
            foreach (var ((player, socket), before) in round.ToldBeforeTheResult.Where(told => told.Key.Player == watcher))
            {
                var first = _stage.SocketsOf(player)[socket].Watch;
                Assert.True(again.SocketsOf(player).Count > socket && again.SocketsOf(player)[socket].Watch.Frames.Count >= before, $"{where}: socket {socket} of player {player} was told less");
                var second = again.SocketsOf(player)[socket].Watch;
                for (var index = 0; index < before; index++)
                {
                    Assert.True(
                        first.Bytes[index].AsSpan().SequenceEqual(second.Bytes[index]) && first.JsonBytes[index].AsSpan().SequenceEqual(second.JsonBytes[index]),
                        $"{where}: frame {index} of socket {socket} of player {player} changed with cards that player never saw:{Environment.NewLine}{first.Frames[index].ToJsonString()}{Environment.NewLine}{second.Frames[index].ToJsonString()}");
                    _tally.ReplayedFrames++;
                }
            }

            // And the exchange was real: with the result in, somebody at the table was sent other bytes.
            var differs = round.ToldBeforeTheResult.Keys.Any(told =>
                again.SocketsOf(told.Player).Count <= told.Socket
                || !_stage.SocketsOf(told.Player)[told.Socket].Watch.Bytes.Take(round.ToldBeforeTheResult[told] + 1).Select(Convert.ToHexString)
                    .SequenceEqual(again.SocketsOf(told.Player)[told.Socket].Watch.Bytes.Take(round.ToldBeforeTheResult[told] + 1).Select(Convert.ToHexString)));
            _tally.ReplaysSeenToDiffer += differs ? 1 : 0;
        }

        /// <summary>Under the rules the other deal is played move for move as the first was: the same seats, the same cards, the same marks of the machine - to the same end.</summary>
        private static bool PlaysTheSame(Deal other, RoundTranscript transcript, TienLenRules rules)
        {
            try
            {
                return new RoundTranscript(other, transcript.Moves).Replay(rules).IsFinished;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }
    }
}
