using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Tables;

/// <summary>A public frame of a toy game: <c>[5, {cmd, …}]</c>.</summary>
internal sealed record ToyFrame(JsonObject Payload) : TableFrame
{
    public override JsonArray ToWire() => [5, Payload.DeepClone()];
}

/// <summary>A frame of a toy game for ONE seat.</summary>
internal sealed record ToySeatFrame(int ForSeat, JsonObject Payload) : SeatFrame
{
    public override int Seat => ForSeat;

    public override JsonArray ToWire() => [5, Payload.DeepClone()];
}

/// <summary>Where a test makes a toy game fail: each is asked at the named place and throws what it returns.</summary>
internal sealed class ToyFaults
{
    /// <summary>What the game answers for its hold, in place of its rule, when this gives a number: for a game whose hold is WRONG.</summary>
    public Func<long, int, long?>? HoldFor { get; set; }

    /// <summary>Thrown while the game says what its round will be told: before any hold is sent.</summary>
    public Func<Exception?>? ParametersOf { get; set; }

    public Func<Exception?>? Deal { get; set; }

    public Func<Exception?>? Begin { get; set; }

    public Func<int, long, Exception?>? Handle { get; set; }

    public Func<Exception?>? Elapsed { get; set; }

    public Func<Exception?>? Result { get; set; }

    public Func<int, Exception?>? ViewOf { get; set; }

    /// <summary>The seat a round's view NAMES when it is asked for the view of a seat: for a game that hands out the wrong one.</summary>
    public Func<int, int>? ViewNames { get; set; }

    /// <summary>What the round answers a command with, in place of its rules, when this gives a step: for a game that is WRONG.</summary>
    public Func<ITableRound, RoundStep?>? HandleStep { get; set; }

    /// <summary>What the round answers its clock with, in place of its rules, when this gives a step.</summary>
    public Func<ITableRound, RoundStep?>? ElapsedStep { get; set; }

    /// <summary>What the turn game's round ends with, in place of the end it computed, when this is set: other money on the game's own record and result.</summary>
    public Func<RoundEnd, RoundEnd>? EndAs { get; set; }

    /// <summary>
    /// The rules the game SAYS it has, in place of its own, when this is set — asked at every read: a game whose rules
    /// change under a table that is open (a rake rate moved between a hold and its round's end), or one that needs more
    /// seats than two.
    /// </summary>
    public Func<TableRules, TableRules>? RulesAs { get; set; }

    /// <summary>The 202 the game builds for the table, in place of the plain one, when this is set: for a game with its own fields or gS.</summary>
    public Func<TableSnapshot, JsonArray>? SnapshotAs { get; set; }

    /// <summary>What a round of the low-card game says at its first step after its own words, when this is set: for a game that speaks to the seats it did not deal.</summary>
    public Func<ImmutableArray<Narration>>? BeginAlso { get; set; }

    /// <summary>Every move the turn game took, in order: the seat, its points, and whether the machine made it.</summary>
    public List<(int Seat, int Points, bool Machine)> Taken { get; } = [];

    /// <summary>Seats <see cref="ITableRound.ViewOf"/> was asked for, in order.</summary>
    public List<int> Viewed { get; } = [];

    /// <summary>The round shows itself to a seat that only watches it (<see cref="IWatchedRound"/>): off, it gives none, as a game that does not.</summary>
    public bool Watches { get; set; }

    /// <summary>Thrown while the round builds its snapshot for a watcher: for a game that fails there.</summary>
    public Func<Exception?>? WatchOf { get; set; }

    /// <summary>The players <see cref="IWatchedRound.WatchOf"/> was asked for, in order.</summary>
    public List<long> Watched { get; } = [];

    /// <summary>Thrown while the round writes its record so far (<see cref="IRecordedRound"/>): for a game that fails there.</summary>
    public Func<Exception?>? RecordSoFar { get; set; }

    public static void Throw(Exception? fault)
    {
        if (fault is not null)
        {
            throw fault;
        }
    }
}

/// <summary>
/// The frame's first test game (docs/THIET-KE-P6.md §5.1): every seat draws one hidden number; "show" tells the table that
/// a seat showed; when the TABLE's clock runs out the lowest number pays every other seat one stake. It is unlike Tiến Lên
/// on purpose, in the six ways the frame must not assume: a clock of the whole table, a command that keeps the clock
/// running, a frame for everybody but one seat, a hold that grows with the seats dealt in, a result phase that changes
/// from round to round, and a memory of the table. A seat of the deal may leave it.
/// </summary>
internal sealed class LowCardPays(ToyFaults? faults = null) : ITableGame
{
    public const int Id = 98;

    /// <summary>The same number as <see cref="TakeTurns.Take"/>: two games, one number, two meanings.</summary>
    public const long Show = 900;

    public const long Hand = 901;
    public const long Shown = 902;
    public const long YouShowed = 903;
    public const long Result = 905;
    public const string AlreadyShown = "Bạn đã mở bài rồi.";

    public static readonly TimeSpan TableClock = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan ResultDisplay = TimeSpan.FromSeconds(3);

    public ToyFaults Faults { get; } = faults ?? new ToyFaults();

    public int GameId => Id;

    private static readonly TableRules Own = new([2, 4], [100, 500], MinimumPlayers: 2, new StartPolicy.OwnerStarts(), RulesVersion: 1, RakeBasisPoints: 0, ResultDisplay, TableListing.PoolsWithPlayers);

    public TableRules Rules => Faults.RulesAs?.Invoke(Own) ?? Own;

    public IReadOnlySet<long> RoomCommands { get; } = FrozenSet.Create(Show);

    public long HoldFor(long stake, int dealt) => Faults.HoldFor?.Invoke(stake, dealt) ?? stake * (dealt - 1);

    public JsonArray Snapshot(TableSnapshot table) => Faults.SnapshotAs?.Invoke(table) ?? TableFrames.Snapshot(table);

    public string ParametersOf(DealRequest request)
    {
        ToyFaults.Throw(Faults.ParametersOf?.Invoke());
        return $$"""{"round":{{(request.Memory as int? ?? 0) + 1}}}""";
    }

    public ITableRound Deal(DealRequest request, IRandomSource random)
    {
        ToyFaults.Throw(Faults.Deal?.Invoke());
        return new Round(this, request, [.. request.Seats.Select(dealt => (dealt.Seat, Card: random.NextBelow(52)))], Showed: []);
    }

    /// <summary>How long the result of the table's <paramref name="round"/>-th round is shown: a second longer each time.</summary>
    public static TimeSpan ResultPhaseOf(int round) => ResultDisplay + TimeSpan.FromSeconds(round);

    private sealed record Round(LowCardPays Game, DealRequest Request, ImmutableArray<(int Seat, int Card)> Cards, ImmutableHashSet<int> Showed) : ITableRound, IRoundResult, IWatchedRound
    {
        private static readonly ClockToken OnlyClock = new(1);

        public RoundStep Begin()
        {
            ToyFaults.Throw(Game.Faults.Begin?.Invoke());
            return new RoundStep.Moved(
                this,
                [
                    .. Cards.Select(held => (Narration)new Narration.Private(new ToySeatFrame(held.Seat, new JsonObject { ["cmd"] = Hand, ["card"] = held.Card }))),
                    .. Game.Faults.BeginAlso?.Invoke() ?? [],
                ],
                new ClockRequest.For(Seat: null, TableClock, OnlyClock),
                MachineMoveFor: null,
                Finished: null);
        }

        public RoundStep Handle(int seat, long command, JsonObject body)
        {
            ToyFaults.Throw(Game.Faults.Handle?.Invoke(seat, command));
            if (command != Show || Showed.Contains(seat))
            {
                return new RoundStep.Refused(AlreadyShown);
            }

            return new RoundStep.Moved(
                this with { Showed = Showed.Add(seat) },
                [
                    new Narration.AllExcept(seat, new ToyFrame(new JsonObject { ["cmd"] = Shown, ["uid"] = TableWire.Uid(Player(seat)) })),
                    new Narration.Private(new ToySeatFrame(seat, new JsonObject { ["cmd"] = YouShowed, ["card"] = Cards.Single(held => held.Seat == seat).Card })),
                ],
                new ClockRequest.Keep(),
                MachineMoveFor: null,
                Finished: null);
        }

        public RoundStep Elapsed(ClockToken token)
        {
            ToyFaults.Throw(Game.Faults.Elapsed?.Invoke());
            if (token != OnlyClock)
            {
                return new RoundStep.Unchanged();
            }

            var loser = Cards.OrderBy(held => held.Card).ThenBy(held => held.Seat).First().Seat;
            ImmutableArray<SeatResult> seats =
                [.. Cards.Select(held => new SeatResult(held.Seat, held.Seat == loser ? -Request.Stake * (Cards.Length - 1) : Request.Stake, RakePaid: 0))];
            var rounds = (Request.Memory as int? ?? 0) + 1;
            var end = new RoundEnd(seats, Collected: Request.Stake * (Cards.Length - 1), Rake: 0, ResultPhaseOf(rounds), new RoundRecord(1, new byte[] { (byte)loser }), Memory: rounds, Result: this);
            return new RoundStep.Moved(this, [], new ClockRequest.None(), MachineMoveFor: null, end);
        }

        public bool MayLeave(int seat) => true;

        public SeatFrame ViewOf(int seat, TableSnapshot table, TimeSpan clockLeft)
        {
            Game.Faults.Viewed.Add(seat);
            ToyFaults.Throw(Game.Faults.ViewOf?.Invoke(seat));
            return new ToySeatFrame(seat, new JsonObject
            {
                ["cmd"] = TableWire.Snapshot,
                ["re"] = 1,
                ["card"] = Cards.Single(held => held.Seat == seat).Card,
                ["left"] = (long)clockLeft.TotalMilliseconds,
                ["showed"] = new JsonArray([.. Showed.Order().Select(showed => (JsonNode)TableWire.Uid(Player(showed)))]),
                ["ps"] = new JsonArray([.. table.Players.Select(player => (JsonNode)TableWire.Uid(player.PlayerId))]),
                ["ms"] = new JsonArray([.. table.Players.Select(player => (JsonNode)player.Balance)]),
            });
        }

        /// <summary>What everybody knows of the round: who is in it and who showed — never a card.</summary>
        public TableFrame? WatchOf(long watcherId, TableSnapshot table, TimeSpan clockLeft)
        {
            if (!Game.Faults.Watches)
            {
                return null;
            }

            Game.Faults.Watched.Add(watcherId);
            ToyFaults.Throw(Game.Faults.WatchOf?.Invoke());
            return new ToyFrame(new JsonObject
            {
                ["cmd"] = TableWire.Snapshot,
                ["gS"] = (long)table.Phase,
                ["watcher"] = TableWire.Uid(watcherId),
                ["left"] = (long)clockLeft.TotalMilliseconds,
                ["dealt"] = new JsonArray([.. Cards.Select(held => (JsonNode)TableWire.Uid(Player(held.Seat)))]),
                ["showed"] = new JsonArray([.. Showed.Order().Select(showed => (JsonNode)TableWire.Uid(Player(showed)))]),
                ["ps"] = new JsonArray([.. table.Players.Select(player => (JsonNode)TableWire.Uid(player.PlayerId))]),
            });
        }

        public TableFrame Tell(ImmutableArray<SeatPayout> settled)
        {
            ToyFaults.Throw(Game.Faults.Result?.Invoke());
            return new ToyFrame(new JsonObject
            {
                ["cmd"] = Result,
                ["ps"] = new JsonArray([
                    .. settled.Select(seat => (JsonNode)new JsonObject
                    {
                        ["uid"] = TableWire.Uid(Player(seat.Seat)),
                        ["m"] = seat.BalanceAfter,
                        ["mX"] = seat.Net,
                        ["card"] = Cards.Single(held => held.Seat == seat.Seat).Card,
                    }),
                ]),
            });
        }

        private long Player(int seat) => Request.Seats.Single(dealt => dealt.Seat == seat).PlayerId;
    }
}

/// <summary>
/// The frame's second test game, shaped like a card game of turns: the seats of the deal act in ascending order, each
/// under a clock of its own; "take" adds one to three points; a clock that runs out takes one point for the seat — a
/// machine's move; after two turns each the most points wins one stake from every other seat, less a rake. It uses the
/// SAME command number as <see cref="LowCardPays"/> for another thing, and a seat of its deal may not leave.
/// </summary>
internal sealed class TakeTurns(ToyFaults? faults = null) : ITableGame
{
    public const int Id = 97;
    public const long Take = 900;
    public const long Secret = 911;
    public const long Took = 913;
    public const long Result = 914;
    public const int TurnsEach = 2;
    public const string NotYourTurn = "Chưa tới lượt của bạn.";
    public const string BadMove = "Nước đi không hợp lệ.";

    public static readonly TimeSpan Turn = TimeSpan.FromSeconds(4);
    public static readonly TimeSpan ResultDisplay = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan ResultPhase = ResultDisplay + TimeSpan.FromMilliseconds(1_500);

    public ToyFaults Faults { get; } = faults ?? new ToyFaults();

    public int GameId => Id;

    private static readonly TableRules Own = new([2, 4], [100, 1_000], MinimumPlayers: 2, new StartPolicy.OwnerStarts(), RulesVersion: 3, RakeBasisPoints: 200, ResultDisplay, TableListing.PoolsWithPlayers);

    public TableRules Rules => Faults.RulesAs?.Invoke(Own) ?? Own;

    public IReadOnlySet<long> RoomCommands { get; } = FrozenSet.Create(Take);

    public long HoldFor(long stake, int dealt) => Faults.HoldFor?.Invoke(stake, dealt) ?? stake * 3;

    public JsonArray Snapshot(TableSnapshot table) => Faults.SnapshotAs?.Invoke(table) ?? TableFrames.Snapshot(table);

    public string ParametersOf(DealRequest request) => """{"turns":2}""";

    public ITableRound Deal(DealRequest request, IRandomSource random)
    {
        ToyFaults.Throw(Faults.Deal?.Invoke());
        return new Round(
            this,
            request,
            [.. request.Seats.Select(dealt => new Hand(dealt.Seat, Secret: random.NextBelow(1_000), Points: 0, Turns: 0))],
            Turn: 0,
            Clock: 1);
    }

    private readonly record struct Hand(int Seat, int Secret, int Points, int Turns);

    private sealed record Round(TakeTurns Game, DealRequest Request, ImmutableArray<Hand> Hands, int Turn, long Clock) : ITableRound, IWatchedRound, IRecordedRound
    {
        /// <summary>Format 9: one byte the turn, then each seat and its secret's low byte — every hand, as a real record has them.</summary>
        public RoundRecord RecordSoFar()
        {
            ToyFaults.Throw(Game.Faults.RecordSoFar?.Invoke());
            byte[] bytes = [(byte)Turn, .. Hands.SelectMany(hand => new[] { (byte)hand.Seat, (byte)hand.Secret })];
            return new RoundRecord(9, bytes);
        }

        private int ToAct => Hands[Turn % Hands.Length].Seat;

        public RoundStep Begin()
        {
            ToyFaults.Throw(Game.Faults.Begin?.Invoke());
            return new RoundStep.Moved(
                this,
                [.. Hands.Select(hand => (Narration)new Narration.Private(new ToySeatFrame(hand.Seat, new JsonObject { ["cmd"] = Secret, ["secret"] = hand.Secret, ["turn"] = TableWire.Uid(Player(ToAct)) })))],
                new ClockRequest.For(ToAct, TakeTurns.Turn, new ClockToken(Clock)),
                MachineMoveFor: null,
                Finished: null);
        }

        public RoundStep Handle(int seat, long command, JsonObject body)
        {
            ToyFaults.Throw(Game.Faults.Handle?.Invoke(seat, command));
            if (Game.Faults.HandleStep?.Invoke(this) is { } wrong)
            {
                return wrong;
            }

            if (command != Take || Turn >= Hands.Length * TurnsEach)
            {
                return new RoundStep.Refused(BadMove);
            }

            if (seat != ToAct)
            {
                return new RoundStep.Refused(NotYourTurn);
            }

            return body.Count == 2 && FrameValues.TryInteger(body["n"], out var points) && points is >= 1 and <= 3
                ? Taken((int)points, machine: false)
                : new RoundStep.Refused(BadMove);
        }

        public RoundStep Elapsed(ClockToken token)
        {
            ToyFaults.Throw(Game.Faults.Elapsed?.Invoke());
            if (Game.Faults.ElapsedStep?.Invoke(this) is { } wrong)
            {
                return wrong;
            }

            return token.Value == Clock && Turn < Hands.Length * TurnsEach ? Taken(1, machine: true) : new RoundStep.Unchanged();
        }

        public bool MayLeave(int seat) => Hands.All(hand => hand.Seat != seat);

        public SeatFrame ViewOf(int seat, TableSnapshot table, TimeSpan clockLeft)
        {
            Game.Faults.Viewed.Add(seat);
            ToyFaults.Throw(Game.Faults.ViewOf?.Invoke(seat));
            return new ToySeatFrame(Game.Faults.ViewNames?.Invoke(seat) ?? seat, new JsonObject
            {
                ["cmd"] = TableWire.Snapshot,
                ["re"] = 1,
                ["secret"] = Hands.Single(hand => hand.Seat == seat).Secret,
                ["left"] = (long)clockLeft.TotalMilliseconds,
                ["turn"] = TableWire.Uid(Player(ToAct)),
                ["points"] = new JsonArray([.. Hands.Select(hand => (JsonNode)hand.Points)]),
                ["ps"] = new JsonArray([.. table.Players.Select(player => (JsonNode)new JsonObject { ["uid"] = TableWire.Uid(player.PlayerId), ["m"] = player.Balance, ["C"] = player.IsOwner })]),
            });
        }

        /// <summary>What everybody knows of the round: the points, whose turn, the time left of it — never a secret.</summary>
        public TableFrame? WatchOf(long watcherId, TableSnapshot table, TimeSpan clockLeft)
        {
            if (!Game.Faults.Watches)
            {
                return null;
            }

            Game.Faults.Watched.Add(watcherId);
            ToyFaults.Throw(Game.Faults.WatchOf?.Invoke());
            return new ToyFrame(new JsonObject
            {
                ["cmd"] = TableWire.Snapshot,
                ["gS"] = (long)table.Phase,
                ["watcher"] = TableWire.Uid(watcherId),
                ["left"] = (long)clockLeft.TotalMilliseconds,
                ["turn"] = TableWire.Uid(Player(ToAct)),
                ["points"] = new JsonArray([.. Hands.Select(hand => (JsonNode)hand.Points)]),
                ["ps"] = new JsonArray([.. table.Players.Select(player => (JsonNode)TableWire.Uid(player.PlayerId))]),
            });
        }

        private RoundStep.Moved Taken(int points, bool machine)
        {
            var seat = ToAct;
            var index = Turn % Hands.Length;
            var hand = Hands[index];
            Game.Faults.Taken.Add((seat, points, machine));
            var next = this with { Hands = Hands.SetItem(index, hand with { Points = hand.Points + points, Turns = hand.Turns + 1 }), Turn = Turn + 1, Clock = Clock + 1 };
            if (next.Turn == Hands.Length * TurnsEach)
            {
                return new RoundStep.Moved(next, [], new ClockRequest.None(), machine ? seat : null, next.End(lastMover: seat, lastPoints: points));
            }

            return new RoundStep.Moved(
                next,
                [new Narration.Public(new ToyFrame(new JsonObject { ["cmd"] = Took, ["uid"] = TableWire.Uid(Player(seat)), ["n"] = points, ["turn"] = TableWire.Uid(Player(next.ToAct)) }))],
                new ClockRequest.For(next.ToAct, TakeTurns.Turn, new ClockToken(next.Clock)),
                machine ? seat : null,
                Finished: null);
        }

        private RoundEnd End(int lastMover, int lastPoints)
        {
            var winner = Hands.OrderByDescending(hand => hand.Points).ThenBy(hand => hand.Seat).First().Seat;
            var collected = Request.Stake * (Hands.Length - 1);
            var rake = collected * Game.Rules.RakeBasisPoints / 10_000;
            ImmutableArray<SeatResult> seats =
                [.. Hands.Select(hand => hand.Seat == winner ? new SeatResult(hand.Seat, collected - rake, rake) : new SeatResult(hand.Seat, -Request.Stake, RakePaid: 0))];
            var end = new RoundEnd(
                seats, collected, rake, ResultPhase, new RoundRecord(2, new byte[] { (byte)winner, (byte)lastMover, (byte)lastPoints }), Memory: null,
                new Outcome(Request, winner, [.. Hands.Select(hand => hand.Points)]));
            return Game.Faults.EndAs?.Invoke(end) ?? end;
        }

        private long Player(int seat) => Request.Seats.Single(dealt => dealt.Seat == seat).PlayerId;
    }

    private sealed class Outcome(DealRequest request, int winner, ImmutableArray<int> points) : IRoundResult
    {
        public TableFrame Tell(ImmutableArray<SeatPayout> settled) => new ToyFrame(new JsonObject
        {
            ["cmd"] = Result,
            ["winner"] = TableWire.Uid(request.Seats.Single(dealt => dealt.Seat == winner).PlayerId),
            ["points"] = new JsonArray([.. points.Select(scored => (JsonNode)scored)]),
            ["ps"] = new JsonArray([
                .. settled.Select(seat => (JsonNode)new JsonObject
                {
                    ["uid"] = TableWire.Uid(request.Seats.Single(dealt => dealt.Seat == seat.Seat).PlayerId),
                    ["m"] = seat.BalanceAfter,
                    ["mX"] = seat.Net,
                }),
            ]),
        });
    }
}

/// <summary>A source of chance that gives the numbers a test wrote down, in order — and the last of them from then on.</summary>
internal sealed class ScriptedRandom(params int[] draws) : IRandomSource
{
    private int _next;

    public int NextBelow(int exclusiveUpperBound) => draws[Math.Min(_next++, draws.Length - 1)] % exclusiveUpperBound;
}
