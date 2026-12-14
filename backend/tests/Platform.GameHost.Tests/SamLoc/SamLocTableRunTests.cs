using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Games.SamLoc;
using Games.SamLoc.FoursOnly;
using Platform.GameHost.Games.SamLoc;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol.SamLoc;
using Platform.Protocol.Tables;
using static Platform.GameHost.Tests.SamLoc.TestCards;

namespace Platform.GameHost.Tests.SamLoc;

/// <summary>
/// The real game at real tables (docs/THIET-KE-P6.md §8, V1; docs/THIET-KE-SAM-LOC.md §6): rounds by the thousand through
/// the real <see cref="TableActor"/>, with the fake store and a recording socket for every binding — two to five seats
/// dealt in, seats that declare, decline or say nothing, play, pass, send what is refused, drop, come back at any moment
/// and sit down in mid-round, clocks that run out, hands that win at the deal, chops. Beside every table runs the rules'
/// own account of its round (a <see cref="SamLocRoundState"/> the test keeps, move for move, and the asking's two clocks),
/// and after EVERY single thing done to a table everything every socket was told is read:
/// <list type="bullet">
/// <item><b>hidden cards</b> (scanner a) — the bytes of each frame, in both codecs, decoded by libraries that are not the
/// platform's: every card a frame shows a socket is a card of that socket's own seat now, or a card played on the table;</item>
/// <item><b>events to frames, one to one</b> — each thing the rules say happened is told to every socket bound to the
/// table as exactly the frame the contract writes for it (the text is written out here), and no other frame of the game
/// is told; the play never opens before the deal animation is over, and opens exactly when the asking is settled after it
/// or its bar has run out;</item>
/// <item><b>money</b> — what the table holds and hands the store at the end of every round is the rules' hold and the
/// rules' settlement of the outcome, seat by seat, chop money in it, with the rake's base; the record written with it
/// plays the round again to the same end;</item>
/// <item><b>the same frames for other hidden cards</b> (scanner b) — one table in <see cref="ReplayEvery"/> is played a
/// second time, input for input, with cards one socket never saw changed: everything that socket was told before the
/// result is the same, byte for byte.</item>
/// </list>
/// </summary>
public sealed class SamLocTableRunTests
{
    /// <summary>Tables played in one run; each plays <see cref="RoundsATable"/> rounds, its first the table's first.</summary>
    private const int Tables = 400;

    private const int RoundsATable = 4;

    private const int ReplayEvery = 3;

    [Fact]
    public async Task Rounds_at_real_tables_tell_each_socket_its_own_cards_and_the_tables_and_pay_what_the_rules_say()
    {
        var tally = new SamLocTally();
        for (var table = 0; table < Tables; table++)
        {
            await using var run = await SamLocRun.OpenAsync(seed: 20261026 + table, tally);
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
    /// Two seats at a real table, every frame written out: the deal, the answers, the play opened when the deal animation
    /// is over and not a moment before, a chop with its price on its 703, and ONE settlement — hold and record included.
    /// </summary>
    [Fact]
    public async Task A_round_of_two_seats_opens_when_the_deal_animation_is_over_and_pays_its_chop_in_its_one_settlement()
    {
        var dealing = new DealingSource();
        await using var world = await TableWorld.CreateAsync(new SamLocGame(SamLocVariants.FoursOnlyGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin), stake: 1_000, seats: 2, random: dealing);
        var first = await world.SitAsync(1001);
        var second = await world.SitAsync(1002);
        await world.AdvanceAsync(TimeSpan.FromSeconds(1));
        await world.ReadyAsync(second);
        var deal = DealOf(firstSeat: 0, "2s 3c 5d 8h 10s Qc 4h 6s 9d Jh", "7s 7c 7d 7h 3s 5s 8s 10c Kd Ah");
        dealing.Plan(deal);
        var told = new[] { first.Watch.Frames.Count, second.Watch.Frames.Count };
        await world.ReadyAsync(first);

        var hold = (HoldRequest)Assert.Single(world.Store.Calls, call => call.What == "hold").Request!;
        Assert.Equal((2, 1_000, 45_000, 200, 1, """{"previousWinner":null}"""), (hold.GameId, hold.Stake, hold.Hold, hold.RakeBasisPoints, hold.RulesVersion, hold.Parameters));
        Assert.Equal(0, dealing.Left);
        Assert.Equal([$$"""{"cmd":700,"cs":{{Wire(deal.Hands[0].Hand)}},"lpi":["1001","1002"]}"""], GameFrames(first, ref told[0]));
        Assert.Equal([$$"""{"cmd":700,"cs":{{Wire(deal.Hands[1].Hand)}},"lpi":["1001","1002"]}"""], GameFrames(second, ref told[1]));

        // Both answer at once; the play waits for the client's deal animation all the same.
        await world.SayAsync(second, SamLocWire.Declare, new JsonObject { ["ib"] = false });
        await world.SayAsync(first, SamLocWire.Declare, new JsonObject { ["ib"] = false });
        Assert.Equal(["""{"cmd":702,"uid":"1002"}""", """{"cmd":702,"uid":"1001"}"""], GameFrames(first, ref told[0]));
        await world.AdvanceAsync(TimeSpan.FromMilliseconds(2_499));
        Assert.Empty(GameFrames(first, ref told[0]));
        await world.AdvanceAsync(TimeSpan.FromMilliseconds(1));
        Assert.Equal(["""{"cmd":703,"tP":{"uid":"1001"}}"""], GameFrames(first, ref told[0]));
        Assert.Equal(["""{"cmd":702,"uid":"1002"}""", """{"cmd":702,"uid":"1001"}""", """{"cmd":703,"tP":{"uid":"1001"}}"""], GameFrames(second, ref told[1]));

        (TestSeat Seat, string? Cards)[] moves =
        [
            (first, "2s"), (second, "7h 7c 7s 7d"), (first, null), (second, "3s"), (first, null), (second, "5s"), (first, null),
            (second, "8s"), (first, null), (second, "10c"), (first, null), (second, "Kd"), (first, null), (second, "Ah"),
        ];
        foreach (var (seat, cards) in moves)
        {
            await world.SayAsync(seat, cards is null ? SamLocWire.Pass : SamLocWire.Play, cards is null ? null : Play(cards));
        }

        var settled = (SettleRequest)Assert.Single(world.Store.Calls, call => call.What == "settle").Request!;
        Assert.Equal("0:-19000:0,1:18820:180", string.Join(',', settled.Seats.Select(seat => $"{seat.Seat}:{seat.Net}:{seat.Rake}")));
        Assert.Equal((9_000, 180), (settled.Collected, settled.Rake));
        Assert.Equal(CardRoundStatus.Settled, world.Store.StatusOf(settled.RoundId));
        var record = SamLocRoundTranscript.Decode(settled.RecordFormat, settled.Record.Span);
        Assert.Equal(16, record.Moves.Length);
        Assert.Equal(RoundEnding.WentOut, record.Replay(FoursOnlyRules.Rules).Outcome!.Ending);

        foreach (var (seat, at) in new[] { (first, 0), (second, 1) })
        {
            var game = GameFrames(seat, ref told[at]);
            Assert.Equal(14, game.Count);
            Assert.Equal($$$"""{"cmd":703,"fP":{"uid":"1002","pS":1,"dCs":{{{Wire("7s 7c 7d 7h")}}},"mX":10000},"tP":{"uid":"1001"}}""", game[1]);
            Assert.Equal(
                $$"""{"cmd":701,"fP":{"uid":"1002","dCs":{{Wire("Ah")}},"m":1018820,"mX":18820,"lt":0},"ps":[{"uid":"1001","m":981000,"mX":-19000,"cs":{{Wire("3c 5d 8h 10s Qc 4h 6s 9d Jh")}},"lt":0}]}""",
                game[^1]);
        }

        Assert.Equal(0, world.Meter.Sum("tables.actor.faults") + world.Meter.Sum("tables.command.faults"));
    }

    /// <summary>
    /// Nobody answers: the play opens when the client's bar has run out and a margin — 12.3 s after the deal — and the
    /// machine plays a turn that runs out 21 s later. A seat that only watches is told what everybody is told, and no 700.
    /// </summary>
    [Fact]
    public async Task Silence_opens_the_play_when_the_bar_has_run_out_and_the_machine_plays_a_turn_that_runs_out()
    {
        var dealing = new DealingSource();
        await using var world = await TableWorld.CreateAsync(new SamLocGame(SamLocVariants.FoursOnlyGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin), stake: 100, seats: 5, random: dealing);
        TestSeat[] seats = [await world.SitAsync(1001), await world.SitAsync(1002), await world.SitAsync(1003), await world.SitAsync(1004)];
        await world.AdvanceAsync(TimeSpan.FromSeconds(1));
        await world.ReadyAsync(seats[1]);
        await world.ReadyAsync(seats[2]);
        var deal = DealWith(firstSeat: 2, "3c 9c", "4d", "5h");
        dealing.Plan(deal);
        var told = seats.Select(seat => seat.Watch.Frames.Count).ToArray();
        await world.ReadyAsync(seats[0]);

        var hold = (HoldRequest)Assert.Single(world.Store.Calls, call => call.What == "hold").Request!;
        Assert.Equal(6_000, hold.Hold);
        Assert.Equal([0, 1, 2], hold.Seats.Select(seat => seat.Seat));
        Assert.Contains(seats[3].Watch.Frames.Skip(told[3]), frame => SamLocRun.CommandOf(frame) == TableWire.Snapshot);
        Assert.Empty(GameFrames(seats[3], ref told[3]));
        for (var at = 0; at < 3; at++)
        {
            Assert.Single(GameFrames(seats[at], ref told[at]));
        }

        // The first clock — the deal animation — ends with nobody answered: nothing is told, the rest of the bar begins.
        await world.AdvanceAsync(TimeSpan.FromMilliseconds(2_500));
        await world.AdvanceAsync(TimeSpan.FromMilliseconds(9_799));
        Assert.All(Enumerable.Range(0, 4), at => Assert.Empty(GameFrames(seats[at], ref told[at])));
        await world.AdvanceAsync(TimeSpan.FromMilliseconds(1));
        Assert.All(Enumerable.Range(0, 4), at => Assert.Equal(["""{"cmd":703,"tP":{"uid":"1003"}}"""], GameFrames(seats[at], ref told[at])));

        await world.AdvanceAsync(TimeSpan.FromMilliseconds(20_999));
        Assert.All(Enumerable.Range(0, 4), at => Assert.Empty(GameFrames(seats[at], ref told[at])));
        await world.AdvanceAsync(TimeSpan.FromMilliseconds(1));
        var lowest = deal.Hands[2].Hand.Lowest;
        Assert.All(Enumerable.Range(0, 4), at => Assert.Equal(
            [$$$"""{"cmd":703,"fP":{"uid":"1003","pS":1,"dCs":{{{Wire(CardSet.Of(lowest))}}}},"tP":{"uid":"1001"}}"""],
            GameFrames(seats[at], ref told[at])));
        Assert.Equal(0, world.Meter.Sum("tables.actor.faults") + world.Meter.Sum("tables.command.faults"));
    }

    /// <summary>
    /// A declaration while the rest of the bar runs opens the play at once for the declarer; the first play on it ends the
    /// round, and the declarer pays the blocker twenty for each other seat.
    /// </summary>
    [Fact]
    public async Task A_declaration_after_the_animation_opens_the_play_at_once_and_a_block_ends_the_round_in_one_settlement()
    {
        var dealing = new DealingSource();
        await using var world = await TableWorld.CreateAsync(new SamLocGame(SamLocVariants.FoursOnlyGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin), stake: 1_000, seats: 5, random: dealing);
        TestSeat[] seats = [await world.SitAsync(1001), await world.SitAsync(1002), await world.SitAsync(1003)];
        await world.AdvanceAsync(TimeSpan.FromSeconds(1));
        await world.ReadyAsync(seats[1]);
        await world.ReadyAsync(seats[2]);
        dealing.Plan(DealWith(firstSeat: 0, "3c 9c", "4d", "5h"));
        await world.ReadyAsync(seats[0]);
        var told = seats.Select(seat => seat.Watch.Frames.Count).ToArray();

        await world.AdvanceAsync(TimeSpan.FromMilliseconds(3_000));
        await world.SayAsync(seats[2], SamLocWire.Declare, new JsonObject { ["ib"] = true });
        Assert.All(Enumerable.Range(0, 3), at => Assert.Equal(["""{"cmd":703,"tP":{"uid":"1003","ib":true}}"""], GameFrames(seats[at], ref told[at])));
        await world.SayAsync(seats[0], SamLocWire.Declare, new JsonObject { ["ib"] = false });
        Assert.Equal(["Đã hết thời gian báo Sâm."], seats[0].Errors);

        await world.SayAsync(seats[2], SamLocWire.Play, Play("5h"));
        await world.SayAsync(seats[0], SamLocWire.Play, Play("9c"));
        var settled = (SettleRequest)Assert.Single(world.Store.Calls, call => call.What == "settle").Request!;
        Assert.Equal("0:39200:800,1:0:0,2:-40000:0", string.Join(',', settled.Seats.Select(seat => $"{seat.Seat}:{seat.Net}:{seat.Rake}")));
        Assert.Equal((40_000, 800), (settled.Collected, settled.Rake));
    }

    // The frames of the game a seat's socket was told since the last look, as their text: the game's own commands and
    // the table's refusal (cmd 1), nothing of the frame's other vocabulary.
    private static List<string> GameFrames(TestSeat seat, ref int from)
    {
        var told = new List<string>();
        for (; from < seat.Watch.Frames.Count; from++)
        {
            if (SamLocRun.GameText(seat.Watch.Frames[from]) is { } text)
            {
                told.Add(text);
            }
        }

        return told;
    }
}

/// <summary>What a run did and saw, counted: at its end it asserts that it looked at what it claims to have checked.</summary>
internal sealed class SamLocTally
{
    public int Rounds { get; set; }

    public int[] RoundsBySeats { get; } = new int[SamLocWire.MaximumPlayers + 1];

    public Dictionary<RoundEnding, int> Endings { get; } = [];

    public int Declared { get; set; }

    public int OpenedAtTheAnimationsEnd { get; set; }

    public int OpenedByTheLastAnswer { get; set; }

    public int OpenedAtTheBarsEnd { get; set; }

    public int LedByTheLastWinner { get; set; }

    public int Chops { get; set; }

    public int MachineMoves { get; set; }

    public int OwnMoves { get; set; }

    public Dictionary<string, int> Refusals { get; } = [];

    public int ResumesWhileAsked { get; set; }

    public int ResumesInPlay { get; set; }

    public int Viewers { get; set; }

    /// <summary>Snapshots of a running round a seat that only watches it read as the round as everybody sees it.</summary>
    public int Watches { get; set; }

    public int SeatsTakenAway { get; set; }

    public int FramesScanned { get; set; }

    /// <summary>The 202s read, every one of them with its tfbs.</summary>
    public int Snapshots { get; set; }

    public int CardsSeen { get; set; }

    public int Replays { get; set; }

    public int ReplayedFrames { get; set; }

    public int ReplaySwaps { get; set; }

    public void AssertItSawWhatItClaims(int rounds)
    {
        var said = ToString();
        Assert.True(Rounds == rounds, said);
        Assert.All(Enumerable.Range(2, 4), seats => Assert.True(RoundsBySeats[seats] > 0, said));
        Assert.All(Enum.GetValues<RoundEnding>(), ending => Assert.True(Endings.GetValueOrDefault(ending) > 0, $"no round ended {ending}\n{said}"));
        Assert.True(Declared > 0 && OpenedAtTheAnimationsEnd > 0 && OpenedByTheLastAnswer > 0 && OpenedAtTheBarsEnd > 0 && LedByTheLastWinner > 0, said);
        Assert.True(Chops > 0 && MachineMoves > 0 && OwnMoves > 0 && SeatsTakenAway > 0, said);
        Assert.All(
            [SamLocWords.NotYourTurn, SamLocWords.BadPlay, SamLocWords.MustLead, SamLocWords.StillDeclaring, SamLocWords.DeclaringOver, SamLocWords.SamTaken, SamLocWords.AlreadyAnswered],
            words => Assert.True(Refusals.GetValueOrDefault(words) > 0, $"never refused with '{words}'\n{said}"));
        Assert.True(ResumesWhileAsked > 0 && ResumesInPlay > 0 && Viewers > 0 && Watches > 0, said);
        Assert.True(FramesScanned > rounds * 10 && CardsSeen > rounds * 10 && Snapshots > rounds, said);
        Assert.True(Replays > 0 && ReplayedFrames > Replays * 10 && ReplaySwaps >= Replays, said);
    }

    public override string ToString() =>
        $"rounds {Rounds} (by seats {string.Join('/', RoundsBySeats.Skip(2))}); endings {string.Join(", ", Endings.OrderBy(e => e.Key).Select(e => $"{e.Key} {e.Value}"))}; "
        + $"declared {Declared}; opened at the animation's end {OpenedAtTheAnimationsEnd}, by the last answer {OpenedByTheLastAnswer}, at the bar's end {OpenedAtTheBarsEnd}; "
        + $"led by the last winner {LedByTheLastWinner}; chops {Chops}; moves {OwnMoves} own, {MachineMoves} machine; seats taken away {SeatsTakenAway}; "
        + $"refusals {string.Join(", ", Refusals.Select(r => $"'{r.Key}' {r.Value}"))}; resumes {ResumesWhileAsked} asked, {ResumesInPlay} in play; viewers {Viewers}, {Watches} watched; "
        + $"frames scanned {FramesScanned}, cards seen {CardsSeen}, 202s {Snapshots}; replays {Replays} ({ReplaySwaps} cards swapped, {ReplayedFrames} frames compared)";
}

/// <summary>
/// ONE table of a run: a real table of the real game, the rules' account of its round beside it, and every socket it
/// ever had. Everything done to the table is written down, so that it can be played again with other hidden cards.
/// </summary>
internal sealed class SamLocRun : IAsyncDisposable
{
    private static readonly long[] Stakes = [100, 1_000, 50_000, 10_000_000];
    private static readonly long[] Ids = [1001, 1002, 1003, 1004, 1005, 1006];
    private static readonly JsonSerializerOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static readonly string[] Malformed =
    [
        """{}""", """{"cs":"3s"}""", """{"cs":[]}""", """{"cs":[52]}""", """{"cs":[-1]}""", """{"cs":[1.5]}""", """{"cs":[null]}""",
        """{"cs":[0,1,2,3,4,5,6,7,8,9,10]}""", """{"cs":{"0":1}}""",
    ];

    private readonly Random _random;
    private readonly SamLocTally _tally;
    private readonly DealingSource _dealing;
    private readonly Dictionary<long, Guest> _guests = [];
    private readonly List<Input> _script = [];
    private readonly List<Live> _rounds = [];
    private TimeSpan _now;
    private Live? _live;

    // The rules' account of what the table remembers: who won its last round.
    private DealtSeat? _winner;

    private SamLocRun(TableWorld world, DealingSource dealing, Random random, SamLocTally tally, int seed)
    {
        World = world;
        _dealing = dealing;
        _random = random;
        _tally = tally;
        Seed = seed;
    }

    public TableWorld World { get; }

    public int Seed { get; }

    private string Where => $"seed {Seed}, round {_rounds.Count}, at {_now.TotalMilliseconds} ms";

    public static async Task<SamLocRun> OpenAsync(int seed, SamLocTally tally)
    {
        var random = new Random(seed);
        var places = random.Next(4) == 0 ? 2 : 5;
        var stake = Stakes[random.Next(Stakes.Length)];
        var dealing = new DealingSource();
        var world = await TableWorld.CreateAsync(new SamLocGame(SamLocVariants.FoursOnlyGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin), stake, places, random: dealing);
        return new SamLocRun(world, dealing, random, tally, seed);
    }

    /// <summary>The <c>cmd</c> of an extension frame; null for any other frame.</summary>
    public static long? CommandOf(JsonNode frame) =>
        frame is JsonArray { Count: >= 2 } array && array[1] is JsonObject payload && Platform.GameHost.Realtime.FrameValues.TryInteger(payload["cmd"], out var command) ? command : null;

    /// <summary>The text of a frame of the game (700–703) or of a refusal (cmd 1, as "1:" and its words); null for any other frame.</summary>
    public static string? GameText(JsonNode frame) => CommandOf(frame) switch
    {
        TableWire.Error => "1:" + (string)frame[1]!["mgs"]!,
        >= SamLocWire.Deal and <= SamLocWire.Turn => frame[1]!.ToJsonString(Plain),
        _ => null,
    };

    public ValueTask DisposeAsync() => World.DisposeAsync();

    public async Task PlayAsync(int rounds)
    {
        for (var round = 0; round < rounds; round++)
        {
            await SeatAsync();
            await DealAsync();
            if (_live is { State.Phase: RoundPhase.Declaring })
            {
                await AskAsync();
            }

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
        Assert.Equal(rounds, World.Store.Rounds.Count);
        Assert.All(World.Store.Rounds, round => Assert.Equal(CardRoundStatus.Settled, World.Store.StatusOf(round)));
    }

    // ---- Between rounds.

    /// <summary>Before a deal: enough players at the table — a newcomer now and then, somebody gone now and then.</summary>
    private async Task SeatAsync()
    {
        var places = World.Places;
        var wanted = places == 2 ? 2 : 2 + _random.Next(4);
        if (Seated().Count > 2 && _random.Next(100) < 15)
        {
            var leaving = Seated().Where(guest => guest != Owner()).ToList()[_random.Next(Seated().Count - 1)];
            await LeaveAsync(leaving);
            Told(_ => []);
        }

        foreach (var id in Ids.OrderBy(_ => _random.Next()))
        {
            if (Seated().Count >= wanted)
            {
                break;
            }

            if (!GuestOf(id).Seated)
            {
                await SitAsync(GuestOf(id));
                Told(_ => []);
            }
        }

        await PassTimeAsync(TablePolicy.Default.SnapshotQuiet + TimeSpan.FromMilliseconds(_random.Next(1, 400)));
        Told(_ => []);
    }

    /// <summary>The seats that are not the owner's say "ready" — but for some, who watch this round — and the owner starts.</summary>
    private async Task DealAsync()
    {
        var owner = Owner();
        foreach (var guest in Seated().Where(guest => guest != owner).OrderBy(guest => guest.Place).ToList())
        {
            var others = Seated().Count(other => other != owner && (other.Ready || other.Place > guest.Place));
            if (others > 0 && _random.Next(100) < 20)
            {
                continue;
            }

            await SayAsync(guest, TableWire.Ready, "{}");
            guest.Ready = true;
            Told(_ => []);
        }

        int[] places = [.. Seated().Where(guest => guest == owner || guest.Ready).Select(guest => guest.Place).Order()];
        var planned = RandomDeal(_random, places);
        Plan(planned);
        var balances = Seated().ToDictionary(guest => guest.Id, guest => World.Store.MainOf(guest.Id));
        var holds = World.Store.Calls.Count(call => call.What == "hold");

        await SayAsync(owner, TableWire.Ready, "{}");

        var held = World.Store.Calls.Where(call => call.What == "hold").Select(call => (HoldRequest)call.Request!).ToList();
        Assert.True(held.Count == holds + 1, $"{Where}: the owner's start dealt nothing");
        var hold = held[^1];
        var playerAt = places.ToDictionary(place => place, place => Seated().Single(guest => guest.Place == place).Id);

        // The previous winner leads when it is dealt in again in its seat: what the game must have remembered (S10).
        int? leader = _winner is { } won && playerAt.GetValueOrDefault(won.Seat) == won.PlayerId ? won.Seat : null;
        Assert.True(hold.Seats.Select(seat => seat.Seat).SequenceEqual(places), $"{Where}: other seats were held");
        Assert.Equal(
            (SamLocWire.GameId, World.Stake, FoursOnlyRules.Rules.MaximumLoss(World.Stake, places.Length), 200, 1),
            (hold.GameId, hold.Stake, hold.Hold, hold.RakeBasisPoints, hold.RulesVersion));
        Assert.Equal(leader is { } seat ? $$"""{"previousWinner":{{seat}}}""" : """{"previousWinner":null}""", hold.Parameters);
        Assert.True(_dealing.Left == 0, $"{Where}: the game drew other numbers than a deal's");
        _tally.LedByTheLastWinner += leader is not null && leader != planned.FirstSeat ? 1 : 0;

        var deal = new Deal(planned.Hands, leader ?? planned.FirstSeat);
        var start = Round.Start(deal, FoursOnlyRules.Rules);
        _live = new Live(_rounds.Count + 1, planned, deal, start.State, playerAt, balances) { DealtAt = _now, Inputs = _script.Count };
        _rounds.Add(_live);
        foreach (var guest in _guests.Values)
        {
            guest.Ready = false;
        }

        _tally.Rounds++;
        _tally.RoundsBySeats[places.Length]++;
        _tally.Viewers += Seated().Count(guest => !IsDealt(guest));

        if (start.State.IsFinished)
        {
            // Over at the deal: no 700 at all — everybody the result.
            Finished(_live);
            return;
        }

        _live.Asking = Asking.Animation;
        _live.Due = _now + SamLocClock.DealAnimation;
        Told(socket => IsDealt(socket.Guest) ? [DealText(_live, socket.Guest.Place)] : []);
    }

    /// <summary>The result is shown; then the table waits again, and the run looks who still sits at it.</summary>
    private async Task ShowAsync()
    {
        var live = _live ?? throw new Xunit.Sdk.XunitException("No round was played.");

        // Whoever dropped comes back while the result is shown: the run keeps no seat away long enough for the table's
        // idle policy, which is the frame's and tested there.
        foreach (var away in Seated().Where(guest => !guest.Bound).ToList())
        {
            await RejoinAsync(away);
            Told(_ => []);
        }

        await PassTimeAsync(live.State.Outcome!.InstantWin is null ? SamLocClock.ResultPhase : SamLocClock.InstantWinResultPhase);
        Told(_ => []);
        Assert.False(World.Table.Glance.InPlay, $"{Where}: the result phase did not end when the game said it would");

        // A seat the machine played every turn of is taken away; any other seat of the round stays.
        var seated = World.Table.Glance.Seated;
        foreach (var (place, player) in live.PlayerAt)
        {
            var machineOnly = live.MachineMoves.GetValueOrDefault(place) > 0 && live.OwnMoves.GetValueOrDefault(place) == 0;
            Assert.True(seated.Contains(player) != machineOnly, $"{Where}: seat {place} made {live.OwnMoves.GetValueOrDefault(place)} move(s), the machine {live.MachineMoves.GetValueOrDefault(place)}, and it {(machineOnly ? "stayed" : "was taken away")}");
            if (machineOnly)
            {
                GuestOf(player).Seated = false;
                GuestOf(player).Current = null;
                _tally.SeatsTakenAway++;
            }
        }
    }

    // ---- The asking.

    /// <summary>
    /// Each seat dealt in answers at a moment of its own, or never: the owner always does (a seat whose every turn the
    /// machine plays is taken away, and the run keeps its owner). Meanwhile somebody may drop, come back, or send what
    /// is refused.
    /// </summary>
    private async Task AskAsync()
    {
        var live = _live!;
        var owner = Owner();
        // The owner answers while the deal animation runs, so that its answer is always taken.
        var answers = live.PlayerAt
            .Select(seat => GuestOf(seat.Value))
            .Select(guest => (Guest: guest, Declare: _random.Next(100) < 6, At: TimeSpan.FromMilliseconds(_random.Next(0, guest == owner ? 2_400 : 11_800)), Silent: guest != owner && _random.Next(100) < 30))
            .Where(answer => !answer.Silent)
            .OrderBy(answer => answer.At)
            .ToList();
        foreach (var (guest, intent, at, _) in answers)
        {
            var declare = intent && !(guest == owner && live.State.DeclarerSeat is not null);
            if (live.DealtAt + at > _now)
            {
                await PassTimeAsync(live.DealtAt + at - _now);
                Told(_ => []);
            }

            switch (_random.Next(100))
            {
                case < 6:
                    await ComeBackInMidRoundAsync();
                    break;
                case < 10:
                    await DropAsync();
                    break;
                case < 18:
                    await SendWhatIsRefusedAsync();
                    break;
                default:
                    break;
            }

            if (guest.Bound)
            {
                await AnswerAsync(guest, declare);
            }
        }

        // Nobody else answers: the clocks of the asking run out — the first, and the second when it comes.
        for (var clocks = 0; clocks < 2 && live.State.Phase == RoundPhase.Declaring; clocks++)
        {
            await PassTimeAsync(live.Due!.Value - _now);
            Told(_ => []);
        }

        Assert.True(live.State.Phase != RoundPhase.Declaring, $"{Where}: the asking did not end");
    }

    private async Task AnswerAsync(Guest guest, bool declare)
    {
        var live = _live!;
        await SayAsync(guest, SamLocWire.Declare, declare ? """{"ib":true}""" : """{"ib":false}""");
        var answered = Round.Answer(live.State, guest.Place, declare);
        if (answered.Refusal is { } refusal)
        {
            Refused(guest, refusal);
            return;
        }

        live.State = answered.State;
        live.Moves.Add(new RecordedMove(guest.Place, declare ? Move.Declare : Move.Decline, ByMachine: false));
        live.OwnMoves[guest.Place] = live.OwnMoves.GetValueOrDefault(guest.Place) + 1;
        _tally.OwnMoves++;
        _tally.Declared += declare ? 1 : 0;
        List<string> told = declare ? [] : [$$"""{"cmd":702,"uid":"{{guest.Id}}"}"""];
        if (live.Asking == Asking.Rest && Round.DeclaringSettled(live.State))
        {
            told.Add(Open(live));
            _tally.OpenedByTheLastAnswer++;
        }

        Told(_ => told);
    }

    /// <summary>The clock the round asked for last ran out: what the server does then, in the rules' account, and what it tells.</summary>
    private List<string> ClockRan(Live live)
    {
        live.Due = null;
        if (live.State.Phase == RoundPhase.Declaring)
        {
            if (live.Asking == Asking.Animation && !Round.DeclaringSettled(live.State))
            {
                live.Asking = Asking.Rest;
                live.Due = _now + SamLocClock.AskingRest;
                return [];
            }

            (live.Asking == Asking.Animation ? (Action)(() => _tally.OpenedAtTheAnimationsEnd++) : () => _tally.OpenedAtTheBarsEnd++)();
            return [Open(live)];
        }

        var seat = live.State.TurnSeat!.Value;
        var move = Round.TimeoutMove(live.State);
        var result = Round.Apply(live.State, seat, move);
        Assert.True(result.Accepted, $"{Where}: the rules refuse the machine's move");
        _tally.MachineMoves++;
        return Took(seat, move, result, byMachine: true);
    }

    private string Open(Live live)
    {
        var opened = Round.OpenPlay(live.State);
        live.State = opened.State;
        live.Asking = Asking.None;
        TurnClock(live);
        var leader = live.State.TurnSeat!.Value;
        return live.State.DeclarerSeat is null
            ? $$$"""{"cmd":703,"tP":{"uid":"{{{live.PlayerAt[leader]}}}"}}"""
            : $$$"""{"cmd":703,"tP":{"uid":"{{{live.PlayerAt[leader]}}}","ib":true}}""";
    }

    // The turn's clock, from now: 21 s, and what is left of the quiet after the snapshot of the seat to act, if any.
    private void TurnClock(Live live)
    {
        var guest = GuestOf(live.PlayerAt[live.State.TurnSeat!.Value]);
        var quiet = guest.QuietUntil > _now ? guest.QuietUntil - _now : TimeSpan.Zero;
        live.Due = _now + SamLocClock.Turn + quiet;
        live.TurnSetAt = _now;
    }

    // ---- The play.

    private async Task ActAsync()
    {
        var live = _live!;
        var toAct = GuestOf(live.PlayerAt[live.State.TurnSeat!.Value]);
        var dice = _random.Next(100);
        if (dice < 52 && toAct.Bound)
        {
            await MoveAsync(toAct);
        }
        else if (dice < 64 || !toAct.Bound)
        {
            await PassTimeAsync(live.Due!.Value - _now);
            Told(_ => []);
        }
        else if (dice < 76)
        {
            await SendWhatIsRefusedAsync();
        }
        else if (dice < 84)
        {
            await ComeBackInMidRoundAsync();
        }
        else if (dice < 90)
        {
            await DropAsync();
        }
        else if (dice < 94)
        {
            await SitDownInMidRoundAsync();
        }
        else
        {
            await ThinkAsync(TimeSpan.FromSeconds(19));
            Told(_ => []);
        }
    }

    /// <summary>The seat to act makes a move of its own, after a moment's thought: a pass now and then, else any play the rules take.</summary>
    private async Task MoveAsync(Guest mover)
    {
        var live = _live!;
        await ThinkAsync(TimeSpan.FromMilliseconds(_random.Next(30, 3_000)));
        if (live.State.IsFinished || live.State.TurnSeat != mover.Place)
        {
            return;
        }

        var plays = LegalPlays(live.State);
        var passing = live.State.DeclarerSeat is { } declarer && declarer != mover.Place ? 85 : 35;
        var move = live.State.OnTable is not null && (plays.Count == 0 || _random.Next(100) < passing)
            ? Move.Pass
            : Move.Play(plays[_random.Next(plays.Count)]);
        var result = Round.Apply(live.State, mover.Place, move);
        Assert.True(result.Accepted, $"{Where}: the run chose a move the rules refuse");

        // The cards go as a page sends them — in any order.
        await SayAsync(mover, move.IsPass ? SamLocWire.Pass : SamLocWire.Play, move.IsPass ? "{}" : $$"""{"cs":[{{string.Join(',', Codes(move.Cards).OrderBy(_ => _random.Next()))}}]}""");
        _tally.OwnMoves++;
        var told = Took(mover.Place, move, result, byMachine: false);
        if (!live.State.IsFinished)
        {
            Told(_ => told);
        }
    }

    /// <summary>The rules' account takes a move; what the table must tell of it (the result of a round that ended is <see cref="Finished"/>'s).</summary>
    private List<string> Took(int seat, Move move, MoveResult result, bool byMachine)
    {
        var live = _live!;
        live.State = result.State;
        live.Played = live.Played.Union(move.Cards);
        live.Moves.Add(new RecordedMove(seat, move, byMachine));
        var counts = byMachine ? live.MachineMoves : live.OwnMoves;
        counts[seat] = counts.GetValueOrDefault(seat) + 1;
        _tally.Chops += result.Chop is null ? 0 : 1;
        if (live.State.IsFinished)
        {
            live.Due = null;
            Finished(live);
            return [];
        }

        TurnClock(live);
        var next = live.PlayerAt[live.State.TurnSeat!.Value];
        if (move.IsPass)
        {
            return [$$$"""{"cmd":703,"fP":{"uid":"{{{live.PlayerAt[seat]}}}","pS":2},"tP":{"uid":"{{{next}}}"}}"""];
        }

        var chop = result.Chop is { } chopped ? $",\"mX\":{chopped.PriceInCards * World.Stake}" : "";
        return [$$$"""{"cmd":703,"fP":{"uid":"{{{live.PlayerAt[seat]}}}","pS":1,"dCs":{{{Wire(move.Cards)}}}{{{chop}}}},"tP":{"uid":"{{{next}}}"}}"""];
    }

    /// <summary>
    /// The round is over: ONE settlement, the rules' to the coin, with its record; and the 701 to every socket, built from
    /// what the settlement wrote.
    /// </summary>
    private void Finished(Live live)
    {
        var outcome = live.State.Outcome!;
        _tally.Endings[outcome.Ending] = _tally.Endings.GetValueOrDefault(outcome.Ending) + 1;
        var bill = Settlement.Settle(outcome, World.Stake, FoursOnlyRules.DefaultRakeBasisPoints);
        var settled = World.Store.Calls.Where(call => call.What == "settle").Select(call => (SettleRequest)call.Request!).ToList();
        Assert.True(settled.Count == live.Number, $"{Where}: {settled.Count} settlements for {live.Number} rounds");
        var request = settled[^1];
        Assert.Equal(
            string.Join(',', bill.Seats.Select(seat => $"{seat.Seat}:{seat.Net}:{seat.RakePaid}")),
            string.Join(',', request.Seats.Select(seat => $"{seat.Seat}:{seat.Net}:{seat.Rake}")));
        Assert.Equal((bill.Collected, bill.Rake), (request.Collected, request.Rake));
        Assert.All(request.Seats, seat => Assert.True(seat.Net >= -FoursOnlyRules.Rules.MaximumLoss(World.Stake, live.PlayerAt.Count), $"{Where}: a seat lost more than its hold"));

        // The record plays the round again: the same moves, the machine's marked, the same end.
        var record = SamLocRoundTranscript.Decode(request.RecordFormat, request.Record.Span);
        Assert.Equal(live.Moves, record.Moves);
        var replayed = record.Replay(FoursOnlyRules.Rules).Outcome!;
        Assert.Equal((outcome.Ending, outcome.FinisherSeat, outcome.InstantWin), (replayed.Ending, replayed.FinisherSeat, replayed.InstantWin));
        Assert.True(outcome.Hands.SequenceEqual(replayed.Hands), Where);

        _winner = outcome.WinnerSeat is { } winner ? new DealtSeat(winner, live.PlayerAt[winner]) : null;
        var result = ResultText(live, bill);
        live.ResultAt = _script.Count;
        Told(_ => [result], cutAtTheResult: live);
    }

    // ---- Things done in mid-round.

    /// <summary>Something no table takes as a move: refused in the contract's words, to its sender alone.</summary>
    private async Task SendWhatIsRefusedAsync()
    {
        var live = _live!;
        var dealt = Seated().Where(guest => guest.Bound && IsDealt(guest)).ToList();
        if (dealt.Count == 0)
        {
            return;
        }

        var sender = dealt[_random.Next(dealt.Count)];
        var hand = live.State.HandOf(sender.Place);
        string body;
        long command;
        switch (_random.Next(6))
        {
            case 0:
                (command, body) = (SamLocWire.Play, Malformed[_random.Next(Malformed.Length)]);
                break;
            case 1:
                (command, body) = (SamLocWire.Play, $$"""{"cs":[{{hand.Lowest.Code}}]}""");
                break;
            case 2:
                (command, body) = (SamLocWire.Pass, "{}");
                break;
            case 3:
                // A card the seat does not hold: one the table has seen already.
                if (live.Played.IsEmpty)
                {
                    return;
                }

                (command, body) = (SamLocWire.Play, $$"""{"cs":[{{live.Played.Lowest.Code}}]}""");
                break;
            case 4:
                (command, body) = (SamLocWire.Declare, _random.Next(2) == 0 ? """{"ib":true}""" : """{"ib":false}""");
                break;
            default:
                (command, body) = (SamLocWire.Declare, """{"ib":"yes"}""");
                break;
        }

        var refusal = Judged(live.State, sender.Place, command, body);
        if (refusal is null)
        {
            // It would be a move: not what this step is for.
            return;
        }

        await SayAsync(sender, command, body);
        Refused(sender, refusal.Value);
    }

    // What the rules say of a command from a seat, read as the round reads it: a refusal, or null for a move.
    private static MoveRefusal? Judged(SamLocRoundState state, int seat, long command, string body)
    {
        var parsed = JsonNode.Parse(body)!.AsObject();
        switch (command)
        {
            case SamLocWire.Declare:
                return parsed["ib"] is JsonValue value && value.TryGetValue(out bool declare) ? Round.Answer(state, seat, declare).Refusal : MoveRefusal.NotACombination;
            case SamLocWire.Pass:
                return Round.Pass(state, seat).Refusal;
            default:
                // A body that is no list of codes is "no cards" to the rules — after whose turn it is, which they say first.
                var codes = parsed["cs"] is JsonArray { Count: >= 1 and <= Deal.HandSize } cards
                    && cards.All(card => card is JsonValue code && code.TryGetValue(out long value) && value is >= 0 and < Card.DeckSize)
                    ? cards.Select(card => (int)card!.GetValue<long>()).ToArray()
                    : null;
                return Round.Play(state, seat, codes).Refusal;
        }
    }

    private void Refused(Guest sender, MoveRefusal refusal)
    {
        var words = refusal switch
        {
            MoveRefusal.NotYourTurn => SamLocWords.NotYourTurn,
            MoveRefusal.MustLead => SamLocWords.MustLead,
            MoveRefusal.StillDeclaring => SamLocWords.StillDeclaring,
            MoveRefusal.DeclaringOver => SamLocWords.DeclaringOver,
            MoveRefusal.SamTaken => SamLocWords.SamTaken,
            MoveRefusal.AlreadyAnswered => SamLocWords.AlreadyAnswered,
            _ => SamLocWords.BadPlay,
        };
        _tally.Refusals[words] = _tally.Refusals.GetValueOrDefault(words) + 1;
        Told(socket => socket.Guest == sender ? ["1:" + words] : []);
    }

    /// <summary>A seated player whose socket ended comes back on a new one: to its round — its own cards — or to watch it.</summary>
    private async Task ComeBackInMidRoundAsync()
    {
        var live = _live!;
        var away = Seated().Where(guest => !guest.Bound).ToList();
        if (away.Count == 0)
        {
            return;
        }

        var guest = away[_random.Next(away.Count)];
        var socket = await RejoinAsync(guest);
        var snapshot = socket.Seat.Watch.Frames.Last(frame => CommandOf(frame) == TableWire.Snapshot)[1]!.AsObject();
        if (IsDealt(guest))
        {
            var declaring = live.State.Phase == RoundPhase.Declaring;
            Assert.Equal((declaring ? 3L : 4L, 1L, 10_000L), ((long)snapshot["gS"]!, (long)snapshot["re"]!, (long)snapshot["tfbs"]!));
            Assert.Equal(Wire(live.State.HandOf(guest.Place)), snapshot["ps"]!.AsArray().Single(row => (string)row!["uid"]! == guest.Id.ToString(System.Globalization.CultureInfo.InvariantCulture))!["cs"]!.ToJsonString());
            Assert.Equal(declaring || live.State.OnTable is null ? "[]" : Wire(live.State.OnTable.Cards), snapshot["ldc"]!.ToJsonString());
            Assert.Equal(BarLeft(live, guest), (long)snapshot["rmT"]!);
            foreach (var row in snapshot["ps"]!.AsArray().Select(row => row!.AsObject()))
            {
                var player = long.Parse((string)row["uid"]!, System.Globalization.CultureInfo.InvariantCulture);
                var place = live.PlayerAt.Where(seat => seat.Value == player).Select(seat => (int?)seat.Key).SingleOrDefault();
                var state = place is { } at ? live.State.Seats.Single(seat => seat.Seat == at) : (SeatState?)null;
                var status = state is not { } dealt ? 0 : declaring ? 1 : dealt.Seat == live.State.TurnSeat ? 3 : dealt.HasPassed ? 2 : 1;
                Assert.Equal(((long)status, (long)(state?.Hand.Count ?? 0)), ((long)row["pS"]!, (long)row["rmC"]!));
                Assert.Equal(declaring && state?.Answer == SamAnswer.Declined, row.ContainsKey("icbs"));
                Assert.Equal(!declaring && state?.Answer == SamAnswer.Declared, row.ContainsKey("ib"));
                Assert.Equal(player == guest.Id, row.ContainsKey("cs"));
            }

            (declaring ? (Action)(() => _tally.ResumesWhileAsked++) : () => _tally.ResumesInPlay++)();
        }
        else
        {
            // A seat that only watches (IWatchedRound; the owner, 2026-11-02): the round as everybody sees it — every seat's
            // backs and status, the answers as the table was told them, the play on the table —, an EMPTY hand on its own
            // row, and no hand on any other.
            var declaring = live.State.Phase == RoundPhase.Declaring;
            Assert.Equal((declaring ? 3L : 4L, 1L, 10_000L), ((long)snapshot["gS"]!, (long)snapshot["re"]!, (long)snapshot["tfbs"]!));
            Assert.Equal(declaring || live.State.OnTable is null ? "[]" : Wire(live.State.OnTable.Cards), snapshot["ldc"]!.ToJsonString());
            Assert.Equal(WatcherBarLeft(live), (long)snapshot["rmT"]!);
            foreach (var row in snapshot["ps"]!.AsArray().Select(row => row!.AsObject()))
            {
                var player = long.Parse((string)row["uid"]!, System.Globalization.CultureInfo.InvariantCulture);
                var place = live.PlayerAt.Where(seat => seat.Value == player).Select(seat => (int?)seat.Key).SingleOrDefault();
                var state = place is { } at ? live.State.Seats.Single(seat => seat.Seat == at) : (SeatState?)null;
                var status = state is not { } dealt ? 0 : declaring ? 1 : dealt.Seat == live.State.TurnSeat ? 3 : dealt.HasPassed ? 2 : 1;
                Assert.Equal(((long)status, (long)(state?.Hand.Count ?? 0)), ((long)row["pS"]!, (long)row["rmC"]!));
                Assert.Equal(declaring && state?.Answer == SamAnswer.Declined, row.ContainsKey("icbs"));
                Assert.Equal(!declaring && state?.Answer == SamAnswer.Declared, row.ContainsKey("ib"));
                Assert.Equal(player == guest.Id ? "[]" : null, row["cs"]?.ToJsonString());
            }

            _tally.Watches++;
        }

        Told(_ => []);
    }

    // rmT of a seat that watches: what is left of the bar of the asking or of the turn, of the clock the round asked for.
    private long WatcherBarLeft(Live live)
    {
        var left = live.Due!.Value - _now;
        if (live.State.Phase == RoundPhase.Declaring)
        {
            var asked = live.Asking == Asking.Animation ? SamLocClock.DealAnimation : SamLocClock.AskingRest;
            return Math.Min((long)SamLocClock.DeclareBarLeft(left < asked ? left : asked).TotalMilliseconds, SamLocWire.DeclareBarMilliseconds);
        }

        var turn = left < SamLocClock.Turn ? left : SamLocClock.Turn;
        return Math.Min((long)SamLocClock.TurnBarLeft(turn).TotalMilliseconds, SamLocWire.TurnBarMilliseconds);
    }

    // rmT of a seat that comes back now: what is left of the bar of the asking, or of the turn — of the clock the round
    // asked for, never of what the table put on top for a quiet. While the deal animation runs, the bar is cut short only
    // when the seat KNOWS the asking is over: it declared, or it answered and every other seat said "Không Sâm".
    private long BarLeft(Live live, Guest guest)
    {
        var left = live.Due!.Value - _now;
        if (live.State.Phase == RoundPhase.Declaring)
        {
            var asked = live.Asking == Asking.Animation ? SamLocClock.DealAnimation : SamLocClock.AskingRest;
            var own = live.State.Seats.Single(seat => seat.Seat == guest.Place).Answer;
            var known = own == SamAnswer.Declared || (own == SamAnswer.Declined && live.State.Seats.All(seat => seat.Seat == guest.Place || seat.Answer == SamAnswer.Declined));
            var asking = (left < asked ? left : asked) + (live.Asking == Asking.Animation && !known ? SamLocClock.AskingRest : TimeSpan.Zero);
            return Math.Min((long)SamLocClock.DeclareBarLeft(asking).TotalMilliseconds, SamLocWire.DeclareBarMilliseconds);
        }

        var turn = left < SamLocClock.Turn ? left : SamLocClock.Turn;
        return Math.Min((long)SamLocClock.TurnBarLeft(turn).TotalMilliseconds, SamLocWire.TurnBarMilliseconds);
    }

    /// <summary>A socket ends; its seat stays. Nobody is told anything.</summary>
    private async Task DropAsync()
    {
        var owner = Owner();
        var bound = Seated().Where(guest => guest.Bound && guest != owner).ToList();
        if (bound.Count == 0)
        {
            return;
        }

        await DetachAsync(bound[_random.Next(bound.Count)]);
        Told(_ => []);
    }

    /// <summary>Somebody sits down while the round is on: it watches, and is told nothing of the round's cards.</summary>
    private async Task SitDownInMidRoundAsync()
    {
        var newcomer = Ids.Select(GuestOf).FirstOrDefault(guest => !guest.Seated);
        if (newcomer is null || World.Table.Glance.Free == 0)
        {
            return;
        }

        await SitAsync(newcomer);
        _tally.Viewers++;
        Told(_ => []);
    }

    /// <summary>Time passes and nothing happens: never as far as the clock.</summary>
    private async Task ThinkAsync(TimeSpan most)
    {
        var live = _live!;
        var left = live.Due!.Value - _now - TimeSpan.FromMilliseconds(1);
        var by = left < most ? left : most;
        if (by > TimeSpan.Zero)
        {
            await AdvanceAsync(by);
        }
    }

    // ---- The checks after every input.

    /// <summary>
    /// What every socket was told by the last thing done: the frames of the game and the refusals exactly as written
    /// (<paramref name="expected"/>, for each socket that holds a seat now; nothing for any other), and on every frame of
    /// every socket the hidden-card scan.
    /// </summary>
    /// <param name="cutAtTheResult">The round whose result this is: where each socket's frames before the result end is written down for the replay.</param>
    private void Told(Func<Socket, IReadOnlyList<string>> expected, Live? cutAtTheResult = null)
    {
        foreach (var guest in _guests.Values)
        {
            foreach (var socket in guest.Sockets)
            {
                var watch = socket.Seat.Watch;
                var game = new List<string>();
                for (; socket.Read < watch.Frames.Count; socket.Read++)
                {
                    var where = $"{Where}: frame {socket.Read} of player {guest.Id}'s socket {socket.Index}";
                    var shown = CardScan.CardsShown(watch.Bytes[socket.Read], watch.JsonBytes[socket.Read], where);
                    _tally.FramesScanned++;
                    if (shown is not { } cards)
                    {
                        Assert.True(_live is { State.IsFinished: true }, $"{where}: a result while the round goes on");
                        cutAtTheResult?.ToldBeforeTheResult.TryAdd(socket, socket.Read);
                    }
                    else
                    {
                        var own = _live is { State.IsFinished: false } live && guest.Current == socket && IsDealt(guest) ? live.State.HandOf(guest.Place) : CardSet.Empty;
                        var allowed = own.Union(_live?.Played ?? CardSet.Empty);
                        Assert.True(allowed.ContainsAll(cards), $"{where} shows {cards.Except(allowed)}, which it may not see");
                        _tally.CardsSeen += cards.Count;
                    }

                    // Every 202 of a Sâm table says how long the bar of the asking is: the client reads tfbs from each one it
                    // gets — the plain ones the frame sends, through the game's own snapshot, as the seat's own (P2).
                    if (CommandOf(watch.Frames[socket.Read]) == TableWire.Snapshot)
                    {
                        Assert.True(
                            Platform.GameHost.Realtime.FrameValues.TryInteger(watch.Frames[socket.Read][1]!["tfbs"], out var tfbs) && tfbs == SamLocWire.DeclareBarMilliseconds,
                            $"{where}: a 202 without tfbs");
                        _tally.Snapshots++;
                    }

                    if (GameText(watch.Frames[socket.Read]) is { } text)
                    {
                        game.Add(text);
                    }
                }

                cutAtTheResult?.ToldBeforeTheResult.TryAdd(socket, socket.Read);
                IReadOnlyList<string> wanted = guest.Current == socket ? expected(socket) : [];
                Assert.True(wanted.SequenceEqual(game), $"{Where}: player {guest.Id}'s socket {socket.Index} was told\n  {string.Join("\n  ", game)}\nand should have been told\n  {string.Join("\n  ", wanted)}");
            }
        }
    }

    // ---- The texts the contract writes.

    private static string DealText(Live live, int place) =>
        $$"""{"cmd":700,"cs":{{Wire(live.Deal.Hands.Single(hand => hand.Seat == place).Hand)}},"lpi":[{{string.Join(',', live.PlayerAt.OrderBy(seat => seat.Key).Select(seat => $"\"{seat.Value}\""))}}]}""";

    private static string ResultText(Live live, RoundSettlement bill)
    {
        var outcome = live.State.Outcome!;
        long Net(int seat) => bill.Seats.Single(row => row.Seat == seat).Net;
        int Mark(int seat) => (int)bill.Seats.Single(row => row.Seat == seat).Mark;
        long Balance(int seat) => live.BalanceBefore[live.PlayerAt[seat]] + Net(seat);
        CardSet Hand(int seat) => outcome.Hands.Single(hand => hand.Seat == seat).Hand;
        if (outcome.InstantWin is { } instant)
        {
            var all = string.Join(',', outcome.Hands.Select(hand =>
                $$$"""{"uid":"{{{live.PlayerAt[hand.Seat]}}}","m":{{{Balance(hand.Seat)}}},"mX":{{{Net(hand.Seat)}}},"cs":{{{Wire(hand.Hand)}}}{{{(hand.Seat == instant.Seat ? $",\"wcr\":{(int)instant.Kind}" : "")}}}}"""));
            return $$"""{"cmd":701,"ps":[{{all}}]}""";
        }

        var finisher = outcome.FinisherSeat!.Value;
        var left = Hand(finisher).IsEmpty ? "" : $",\"cs\":{Wire(Hand(finisher))}";
        var rows = string.Join(',', outcome.Hands.Where(hand => hand.Seat != finisher).Select(hand =>
            $$$"""{"uid":"{{{live.PlayerAt[hand.Seat]}}}","m":{{{Balance(hand.Seat)}}},"mX":{{{Net(hand.Seat)}}},"cs":{{{Wire(hand.Hand)}}},"lt":{{{Mark(hand.Seat)}}}}"""));
        return $$$"""{"cmd":701,"fP":{"uid":"{{{live.PlayerAt[finisher]}}}","dCs":{{{Wire(outcome.FinishingPlay!.Cards)}}},"m":{{{Balance(finisher)}}},"mX":{{{Net(finisher)}}},"lt":{{{Mark(finisher)}}}{{{left}}}},"ps":[{{{rows}}}]}""";
    }

    // ---- The second scanner.

    /// <summary>
    /// One round of this table played again — the same inputs, one by one — with cards changed that one socket never saw
    /// before the result: not its own, not played. Everything that socket was told up to the result is the same, byte for
    /// byte, in both codecs. Two holders swap a card — a seat of the round, or the cards nobody was dealt — as long as the
    /// rules play the round move for move as it was played (the machine's moves among them).
    /// </summary>
    public async Task ReplayWithOtherHiddenCardsAsync()
    {
        var played = _rounds.Where(round => round.State.Outcome!.InstantWin is null).ToList();
        if (played.Count == 0)
        {
            return;
        }

        var round = played[_random.Next(played.Count)];
        var watched = round.ToldBeforeTheResult.Keys.ToList();
        var watcher = watched[_random.Next(watched.Count)];
        int? ownSeat = round.PlayerAt.Where(seat => seat.Value == watcher.Guest.Id).Select(seat => (int?)seat.Key).SingleOrDefault();

        var hands = round.Deal.Hands.ToDictionary(hand => hand.Seat, hand => hand.Hand);
        var stock = round.Deal.Hands.Aggregate(CardSet.FullDeck, (cards, hand) => cards.Except(hand.Hand));
        var holders = round.Deal.Hands.Where(hand => hand.Seat != ownSeat).Select(hand => (int?)hand.Seat).Append(null).ToList();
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
            var trial = hands.ToDictionary(hand => hand.Key, hand => hand.Value);
            var trialStock = stock;
            if (from is { } a)
            {
                trial[a] = trial[a].Except(given).Union(taken);
            }
            else
            {
                trialStock = trialStock.Except(given).Union(taken);
            }

            if (to is { } b)
            {
                trial[b] = trial[b].Except(taken).Union(given);
            }
            else
            {
                trialStock = trialStock.Except(taken).Union(given);
            }

            var changed = new Deal(trial.Select(hand => new SeatHand(hand.Key, hand.Value)), round.Deal.FirstSeat);
            if (PlaysAsBefore(round, changed))
            {
                hands = trial;
                stock = trialStock;
                swaps++;
            }
        }

        if (swaps == 0)
        {
            return;
        }

        var other = new Deal(hands.Select(hand => new SeatHand(hand.Key, hand.Value)), round.Planned.FirstSeat);
        var replay = await ReplayAsync(round.ResultAt, round.Number, other);
        var mine = watcher.Seat.Watch;
        var theirs = replay[(watcher.Guest.Id, watcher.Index)].Watch;
        var cut = round.ToldBeforeTheResult[watcher];
        Assert.True(theirs.Frames.Count >= cut, $"seed {Seed}: the replay told player {watcher.Guest.Id}'s socket {watcher.Index} {theirs.Frames.Count} frames, the first run {cut} before the result");
        for (var at = 0; at < cut; at++)
        {
            Assert.True(
                mine.Bytes[at].AsSpan().SequenceEqual(theirs.Bytes[at]) && mine.JsonBytes[at].AsSpan().SequenceEqual(theirs.JsonBytes[at]),
                $"seed {Seed}, round {round.Number}: frame {at} of player {watcher.Guest.Id}'s socket {watcher.Index} differs when cards it never saw differ:\n  {mine.Frames[at].ToJsonString()}\n  {theirs.Frames[at].ToJsonString()}");
        }

        _tally.Replays++;
        _tally.ReplaySwaps += swaps;
        _tally.ReplayedFrames += cut;
    }

    // The round dealt from the other cards takes every recorded move as it took it, and the machine makes the same moves.
    private static bool PlaysAsBefore(Live round, Deal changed)
    {
        if (InstantWins.Winner(new Deal(changed.Hands, round.Deal.FirstSeat)) is not null)
        {
            return false;
        }

        var state = Round.Start(new Deal(changed.Hands, round.Deal.FirstSeat), FoursOnlyRules.Rules).State;
        foreach (var recorded in round.Moves)
        {
            if (!recorded.Move.IsAnswer && state.Phase == RoundPhase.Declaring)
            {
                state = Round.OpenPlay(state).State;
            }

            if (recorded.ByMachine && Round.TimeoutMove(state) != recorded.Move)
            {
                return false;
            }

            var result = Round.Apply(state, recorded.Seat, recorded.Move);
            if (!result.Accepted)
            {
                return false;
            }

            state = result.State;
        }

        return state.IsFinished;
    }

    /// <summary>This table played again from its first input up to (not including) the <paramref name="inputs"/>-th, with deal number <paramref name="number"/> replaced.</summary>
    private async Task<Dictionary<(long Player, int Socket), TestSeat>> ReplayAsync(int inputs, int number, Deal other)
    {
        var dealing = new DealingSource();
        await using var world = await TableWorld.CreateAsync(new SamLocGame(SamLocVariants.FoursOnlyGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin), World.Stake, World.Places, random: dealing);
        var sockets = new Dictionary<long, List<TestSeat>>();
        var deals = 0;
        foreach (var input in _script.Take(inputs))
        {
            switch (input.What)
            {
                case "plan":
                    dealing.Plan(++deals == number ? other : input.Deal!);
                    break;
                case "sit":
                    var seat = await world.SitAsync(input.Player, balance: Balance);
                    (sockets.TryGetValue(input.Player, out var list) ? list : sockets[input.Player] = []).Add(seat);
                    break;
                case "rejoin":
                    sockets[input.Player].Add(await world.RejoinAsync(sockets[input.Player][^1]));
                    break;
                case "detach":
                    await world.DetachAsync(sockets[input.Player][input.Socket]);
                    break;
                case "leave":
                    await world.LeaveAsync(sockets[input.Player][input.Socket]);
                    break;
                case "say":
                    await world.SayAsync(sockets[input.Player][input.Socket], input.Command, JsonNode.Parse(input.Body!)!.AsObject());
                    break;
                case "advance":
                    await world.AdvanceAsync(input.By);
                    break;
                default:
                    throw new Xunit.Sdk.XunitException($"Unknown input '{input.What}'.");
            }
        }

        // The sockets are read once the world is gone: what they recorded stays.
        return sockets.SelectMany(player => player.Value.Select((seat, index) => (Key: (player.Key, index), seat))).ToDictionary(pair => pair.Key, pair => pair.seat);
    }

    // ---- The inputs, each written down.

    private long Balance => World.Stake * 90 * 50;

    private void Plan(Deal deal)
    {
        _script.Add(new Input("plan", Deal: deal));
        _dealing.Plan(deal);
    }

    private async Task SitAsync(Guest guest)
    {
        _script.Add(new Input("sit", guest.Id));
        var seat = await World.SitAsync(guest.Id, balance: Balance);
        Opened(guest, seat);
    }

    private async Task<Socket> RejoinAsync(Guest guest)
    {
        _script.Add(new Input("rejoin", guest.Id));
        var seat = await World.RejoinAsync(guest.Sockets[^1].Seat);
        return Opened(guest, seat);
    }

    private async Task DetachAsync(Guest guest)
    {
        var socket = guest.Current!;
        _script.Add(new Input("detach", guest.Id, socket.Index));
        await World.DetachAsync(socket.Seat);
        guest.Current = null;
    }

    private async Task LeaveAsync(Guest guest)
    {
        var socket = guest.Current!;
        _script.Add(new Input("leave", guest.Id, socket.Index));
        await World.LeaveAsync(socket.Seat);
        guest.Seated = false;
        guest.Current = null;
    }

    private async Task SayAsync(Guest guest, long command, string body)
    {
        var socket = guest.Current!;
        _script.Add(new Input("say", guest.Id, socket.Index, command, body));
        await World.SayAsync(socket.Seat, command, JsonNode.Parse(body)!.AsObject());
    }

    private async Task AdvanceAsync(TimeSpan by)
    {
        _script.Add(new Input("advance", By: by));
        await World.AdvanceAsync(by);
        _now += by;
    }

    /// <summary>
    /// Time passes: to each deadline of the round on its way exactly — where the rules' account does what the server does,
    /// and each socket is checked for what it was told — and then the rest.
    /// </summary>
    private async Task PassTimeAsync(TimeSpan by)
    {
        var target = _now + by;
        while (_live is { State.IsFinished: false, Due: { } due } live && due <= target)
        {
            await AdvanceAsync(due - _now);
            var told = ClockRan(live);
            if (!live.State.IsFinished)
            {
                Told(_ => told);
            }
        }

        if (target > _now)
        {
            await AdvanceAsync(target - _now);
        }
    }

    private Socket Opened(Guest guest, TestSeat seat)
    {
        var socket = new Socket(guest, seat, guest.Sockets.Count);
        guest.Sockets.Add(socket);
        guest.Current = socket;
        guest.Seated = true;
        guest.Place = seat.Place;
        guest.QuietUntil = _now + (seat.Watch.Snapshots.Count > 0 ? seat.Watch.Snapshots[^1].Quiet : TimeSpan.Zero);
        return socket;
    }

    private Guest GuestOf(long id) => _guests.TryGetValue(id, out var guest) ? guest : _guests[id] = new Guest(id);

    private List<Guest> Seated() => [.. _guests.Values.Where(guest => guest.Seated).OrderBy(guest => guest.SeatedOrder())];

    // The table's owner: the first player who sat down, who never leaves and always answers (a seat the machine played
    // every turn of is taken away — the run keeps its owner).
    private Guest Owner() => GuestOf(_script.First(input => input.What == "sit").Player);

    private bool IsDealt(Guest guest) => _live is { } live && live.PlayerAt.GetValueOrDefault(guest.Place) == guest.Id && guest.Seated;

    private enum Asking
    {
        None = 0,
        Animation = 1,
        Rest = 2,
    }

    private sealed record Input(string What, long Player = 0, int Socket = -1, long Command = 0, string? Body = null, TimeSpan By = default, Deal? Deal = null);

    /// <summary>A player of a run: where it sits, which of its sockets holds its seat.</summary>
    private sealed class Guest(long id)
    {
        public long Id { get; } = id;

        public List<Socket> Sockets { get; } = [];

        public Socket? Current { get; set; }

        public bool Seated { get; set; }

        public int Place { get; set; }

        public bool Ready { get; set; }

        public TimeSpan QuietUntil { get; set; }

        public bool Bound => Current is not null;

        public int SeatedOrder() => Place;
    }

    /// <summary>One socket of a player: what it was told, and how much of it the run has read.</summary>
    private sealed class Socket(Guest guest, TestSeat seat, int index)
    {
        public Guest Guest { get; } = guest;

        public TestSeat Seat { get; } = seat;

        public int Index { get; } = index;

        public int Read { get; set; }
    }

    /// <summary>The round being played, as the rules account for it beside the table.</summary>
    private sealed class Live(int number, Deal planned, Deal deal, SamLocRoundState state, Dictionary<int, long> playerAt, Dictionary<long, long> balanceBefore)
    {
        public int Number { get; } = number;

        /// <summary>The deal the run planned: the game leads with its first seat unless the last winner is dealt in again.</summary>
        public Deal Planned { get; } = planned;

        public Deal Deal { get; } = deal;

        public SamLocRoundState State { get; set; } = state;

        public Dictionary<int, long> PlayerAt { get; } = playerAt;

        public Dictionary<long, long> BalanceBefore { get; } = balanceBefore;

        public CardSet Played { get; set; } = CardSet.Empty;

        public List<RecordedMove> Moves { get; } = [];

        public Dictionary<int, int> OwnMoves { get; } = [];

        public Dictionary<int, int> MachineMoves { get; } = [];

        public TimeSpan DealtAt { get; init; }

        public int Inputs { get; init; }

        public Asking Asking { get; set; }

        /// <summary>When the clock the round asked for last comes due; null when none runs.</summary>
        public TimeSpan? Due { get; set; }

        public TimeSpan TurnSetAt { get; set; }

        /// <summary>The number of inputs before the one that told the result.</summary>
        public int ResultAt { get; set; }

        /// <summary>For each socket: how many frames it had been told before the result.</summary>
        public Dictionary<Socket, int> ToldBeforeTheResult { get; } = [];
    }
}
