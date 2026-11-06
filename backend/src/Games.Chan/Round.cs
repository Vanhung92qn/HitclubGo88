using System.Collections.Immutable;

namespace Games.Chan;

/// <summary>
/// A round of Chắn as a pure state machine (docs/THIET-KE-CHAN.md §4.2–4.5, owner-approved 2026-11-07). Times are the caller's
/// (milliseconds of any clock): the round only stores deadlines and compares them with the <c>now</c> it is given.
/// <para>
/// A round is fully replayable: the setup (with the shuffled deck) and the list of moves with their times rebuild it exactly —
/// the machine's moves, when a clock ran out, are moves of that list too (<see cref="RoundEvent.MachinePlayed"/>).
/// </para>
/// Seats are places in the playing order: the next seat (cửa dưới) is <c>seat + 1</c>, wrapping.
/// </summary>
public sealed record Round
{
    public const int MinSeats = 2;

    public const int MaxSeats = 4;

    private const int Unset = -1;

    public required RoundSetup Setup { get; init; }

    public required ImmutableArray<SeatState> Seats { get; init; }

    public required Stage Stage { get; init; }

    /// <summary>The seat that must act in <see cref="Stage.DealerDraw"/>, Opening, Discard, Turn, Drawn, Return and Calling.</summary>
    public int Actor { get; init; } = Unset;

    /// <summary>In <see cref="Stage.Turn"/>: the card the upper seat left on top of its spot.</summary>
    public Card? Offered { get; init; }

    public int OfferedFrom { get; init; } = Unset;

    /// <summary>The card in question in <see cref="Stage.Window"/>, OverWin, Drawn and Return.</summary>
    public Exposure? Exposure { get; init; }

    public ImmutableArray<Awaited> Awaited { get; init; } = [];

    public ImmutableArray<Declaration> Declarations { get; init; } = [];

    /// <summary>A seat that chose to claim in the current window (the claim happens once no win can come).</summary>
    public int? Claimer { get; init; }

    public ImmutableArray<Card> Stock { get; init; } = [];

    public int? StockGroup { get; init; }

    public int Dealer { get; init; } = Unset;

    /// <summary>Each seat's group of the deal (1–5).</summary>
    public ImmutableArray<int> GroupOfSeat { get; init; } = [];

    public Card? Flipped { get; init; }

    /// <summary>Cards drawn from the stock so far.</summary>
    public int StockDraws { get; init; }

    /// <summary>The end of the deal's animation (<see cref="Stage.Dealt"/>).</summary>
    public long? StageDeadline { get; init; }

    public int? Winner { get; init; }

    public WinContext? Win { get; init; }

    public CallVerdict? Verdict { get; init; }

    public DrawReason? DrawnBy { get; init; }

    public int SeatCount => Seats.Length;

    /// <summary>When the round next needs the machine (a clock running out), if ever.</summary>
    public long? NextDeadline
    {
        get
        {
            var awaited = Awaited.IsDefaultOrEmpty ? (long?)null : Awaited.Min(entry => entry.Deadline);
            return Stage == Stage.Dealt ? StageDeadline : awaited;
        }
    }

    public int Next(int seat) => (seat + 1) % SeatCount;

    /// <summary>What <paramref name="seat"/> may do now.</summary>
    public SeatOptions OptionsOf(int seat) => Awaited.FirstOrDefault(entry => entry.Seat == seat)?.Options ?? SeatOptions.None;

    public static RoundChange Start(RoundSetup setup, long now)
    {
        ArgumentNullException.ThrowIfNull(setup);
        if (setup.Seats is < MinSeats or > MaxSeats)
        {
            throw new ArgumentOutOfRangeException(nameof(setup), setup.Seats, "A Chắn table seats two to four.");
        }

        if (setup.Deck.Length != Card.DeckSize || setup.Deck.Distinct().Count() != Card.DeckSize)
        {
            throw new ArgumentException("The deck must hold each of the 100 cards once.", nameof(setup));
        }

        if (setup.Drawer < 0 || setup.Drawer >= setup.Seats || setup.Streak.Length != setup.Seats || !Enum.IsDefined(setup.Rule)
            || setup.Policy is null || !setup.Policy.Fits(setup.Seats))
        {
            throw new ArgumentException("The drawer, the streaks, the rule or the stock policy do not fit the table.", nameof(setup));
        }

        var round = new Round
        {
            Setup = setup,
            Seats = [.. Enumerable.Range(0, setup.Seats).Select(seat => new SeatState { Hand = [], Streak = setup.Streak[seat] })],
            Stage = Stage.DealerDraw,
            Actor = setup.Drawer,
            Awaited = [new Awaited(setup.Drawer, SeatOptions.ChooseDealer, now + ChanClock.Init + ChanClock.DealerDraw)],
        };
        return new RoundChange(round, [], null);
    }

    /// <summary>A seat's move. Refused moves leave the round unchanged.</summary>
    public static RoundChange Apply(Round round, int seat, Move move, long now)
    {
        ArgumentNullException.ThrowIfNull(round);
        ArgumentNullException.ThrowIfNull(move);
        if (seat < 0 || seat >= round.SeatCount)
        {
            return new RoundChange(round, [], Refusal.NotYourTurn);
        }

        if (round.Stage == Stage.Ended)
        {
            return new RoundChange(round, [], move is Move.CallOut && seat == round.Winner ? Refusal.AlreadyCalled : Refusal.NotYourTurn);
        }

        if (round.Seats[seat].Flagged)
        {
            return new RoundChange(round, [], Refusal.Flagged);
        }

        var play = new Play(round, now);
        var refused = play.Do(seat, move);
        if (refused is not null)
        {
            return new RoundChange(round, [], refused);
        }

        play.Moment();
        play.Settle();
        return play.Change();
    }

    /// <summary>Plays the machine for every clock run out at <paramref name="now"/> (and ends the deal's animation).</summary>
    public static RoundChange Elapse(Round round, long now)
    {
        ArgumentNullException.ThrowIfNull(round);
        var play = new Play(round, now);
        for (var guard = 0; guard < 10_000; guard++)
        {
            var current = play.Round;
            if (current.Stage == Stage.Dealt && current.StageDeadline <= now)
            {
                play.Open();
                play.Moment();
                play.Settle();
                continue;
            }

            var due = current.Awaited.Where(entry => entry.Deadline <= now).OrderBy(entry => entry.Deadline).ThenBy(entry => entry.Seat).FirstOrDefault();
            if (due is null)
            {
                return play.Change();
            }

            play.Machine(due.Seat);
            play.Settle();
        }

        throw new InvalidOperationException("The round does not settle.");
    }

    /// <summary>What the machine plays for <paramref name="seat"/> when its clock runs out (or at once for a flagged seat).</summary>
    public static Move MachineMove(Round round, int seat)
    {
        ArgumentNullException.ThrowIfNull(round);
        var options = round.OptionsOf(seat);
        return round.Stage switch
        {
            Stage.DealerDraw when round.StockGroup is null => new Move.ChooseStock(1),
            Stage.DealerDraw => new Move.ChooseFlip(Enumerable.Range(1, RoundSetup.Groups).First(group => group != round.StockGroup)),
            Stage.Opening => new Move.SkipWin(),
            Stage.Discard => new Move.Discard(MachineDiscard(round.Seats[seat])),
            Stage.Return => new Move.ReturnCard(MachineDiscard(round.Seats[seat])),
            Stage.Turn => new Move.Draw(),
            Stage.Drawn => new Move.Pass(),
            Stage.Window or Stage.OverWin when options.HasFlag(SeatOptions.DeclareWin) => new Move.SkipWin(),
            Stage.Window or Stage.OverWin when options.HasFlag(SeatOptions.ClaimWin) => new Move.SkipClaimWin(),
            Stage.Window or Stage.OverWin => new Move.SkipClaim(),
            Stage.Calling => new Move.CallOut(PatternTally.Empty),
            _ => throw new InvalidOperationException($"Nothing to play in {round.Stage}."),
        };
    }

    /// <summary>The machine's discard: one that commits no fault if it can, a loose card before a paired one, the highest id last.</summary>
    private static Card MachineDiscard(SeatState seat) =>
        seat.Hand
            .OrderBy(card => (Faults.OnDiscard(seat, card.Face).Count * 100)
                             + (seat.Count(card.Face) >= 2 ? 10 : 0)
                             + (seat.Hand.Any(other => other.Face.MakesRankPairWith(card.Face)) ? 5 : 0))
            .ThenByDescending(card => card.Id)
            .First();

    /// <summary>One transition: the round as it changes and what happened.</summary>
    private sealed class Play(Round round, long now)
    {
        public Round Round { get; private set; } = round;

        public List<RoundEvent> Events { get; } = [];

        private readonly List<RoundMoment> _moments = [];
        private int _marked;

        private Round R => Round;

        /// <summary>Closes a moment: the events since the last one, and the round they left.</summary>
        public void Moment()
        {
            if (Events.Count > _marked)
            {
                _moments.Add(new RoundMoment([.. Events.Skip(_marked)], Round));
                _marked = Events.Count;
            }
        }

        public RoundChange Change()
        {
            Moment();
            return new RoundChange(Round, [.. Events], null) { Moments = [.. _moments] };
        }

        public void Machine(int seat)
        {
            var move = MachineMove(R, seat);
            Events.Add(new RoundEvent.MachinePlayed(seat, move));
            if (Do(seat, move) is { } refused)
            {
                throw new InvalidOperationException($"The machine's {move} for seat {seat} was refused: {refused}.");
            }

            Moment();
        }

        /// <summary>After a move: a table of flagged seats ends; a flagged seat's turn is played at once.</summary>
        public void Settle()
        {
            for (var guard = 0; guard < 10_000; guard++)
            {
                if (R.Stage != Stage.Ended && R.Seats.All(seat => seat.Flagged))
                {
                    EndDraw(DrawReason.AllFlagged);
                    return;
                }

                var flagged = R.Awaited.FirstOrDefault(entry => R.Seats[entry.Seat].Flagged);
                if (flagged is null)
                {
                    return;
                }

                Machine(flagged.Seat);
            }

            throw new InvalidOperationException("Flagged seats do not settle.");
        }

        public Refusal? Do(int seat, Move move)
        {
            var options = R.OptionsOf(seat);
            switch (move)
            {
                case Move.ChooseStock(var group):
                    if (R.Stage != Stage.DealerDraw || seat != R.Actor || R.StockGroup is not null)
                    {
                        return Refusal.NotYourTurn;
                    }

                    if (group is < 1 or > RoundSetup.Groups)
                    {
                        return Refusal.BadCard;
                    }

                    Round = R with { StockGroup = group, Awaited = [new Awaited(seat, SeatOptions.ChooseDealer, now + ChanClock.DealerDraw)] };
                    Events.Add(new RoundEvent.StockChosen(seat, group));
                    return null;

                case Move.ChooseFlip(var group):
                    if (R.Stage != Stage.DealerDraw || seat != R.Actor || R.StockGroup is null)
                    {
                        return Refusal.NotYourTurn;
                    }

                    if (group is < 1 or > RoundSetup.Groups || group == R.StockGroup)
                    {
                        return Refusal.BadCard;
                    }

                    Deal(group);
                    return null;

                case Move.Draw:
                    if (R.Stage != Stage.Turn || seat != R.Actor)
                    {
                        return Refusal.NotYourTurn;
                    }

                    if (R.Stock.Length <= 1)
                    {
                        return Refusal.CannotDraw;
                    }

                    DrawCard(seat);
                    return null;

                case Move.Eat(var handCard):
                    if ((R.Stage != Stage.Turn && R.Stage != Stage.Drawn) || seat != R.Actor)
                    {
                        return Refusal.NotYourTurn;
                    }

                    var target = R.Stage == Stage.Turn ? R.Offered!.Value : R.Exposure!.Card;
                    if (!R.Seats[seat].Hand.Contains(handCard) || !handCard.Face.PairsWith(target.Face) || !CanEat(R.Seats[seat], target))
                    {
                        return Refusal.BadCard;
                    }

                    Eat(seat, handCard, target, R.Stage == Stage.Turn ? R.OfferedFrom : seat);
                    return null;

                case Move.Pass:
                    if (R.Stage != Stage.Drawn || seat != R.Actor)
                    {
                        return Refusal.NotYourTurn;
                    }

                    PassCard(seat);
                    return null;

                case Move.Discard(var card):
                    if (R.Stage != Stage.Discard || seat != R.Actor)
                    {
                        return Refusal.NotYourTurn;
                    }

                    if (!R.Seats[seat].Hand.Contains(card))
                    {
                        return Refusal.BadCard;
                    }

                    DiscardCard(seat, card);
                    return null;

                case Move.ReturnCard(var card):
                    if (R.Stage != Stage.Return || seat != R.Actor)
                    {
                        return Refusal.NotYourTurn;
                    }

                    if (!R.Seats[seat].Hand.Contains(card))
                    {
                        return Refusal.BadCard;
                    }

                    ReturnCard(seat, card);
                    return null;

                case Move.DeclareWin:
                    if (!options.HasFlag(SeatOptions.DeclareWin))
                    {
                        return R.Declarations.Any(declared => declared.Seat == seat) ? Refusal.AlreadyDeclared : Refusal.CannotWin;
                    }

                    if (R.Stage == Stage.Opening)
                    {
                        BeginCalling(seat, byClaim: false);
                        return null;
                    }

                    Declare(seat, byClaim: false);
                    return null;

                case Move.ClaimWin:
                    if (!options.HasFlag(SeatOptions.ClaimWin))
                    {
                        return R.Declarations.Any(declared => declared.Seat == seat) ? Refusal.AlreadyDeclared : Refusal.CannotWin;
                    }

                    Declare(seat, byClaim: true);
                    return null;

                case Move.SkipWin:
                    if (!options.HasFlag(SeatOptions.SkipWin))
                    {
                        return Refusal.NotYourTurn;
                    }

                    SkipWin(seat, byClaim: false);
                    return null;

                case Move.SkipClaimWin:
                    if (!options.HasFlag(SeatOptions.SkipClaimWin))
                    {
                        return Refusal.NotYourTurn;
                    }

                    SkipWin(seat, byClaim: true);
                    return null;

                case Move.Claim:
                    if (!options.HasFlag(SeatOptions.Claim))
                    {
                        return Refusal.CannotClaim;
                    }

                    Round = R with { Claimer = seat, Awaited = Without(seat) };
                    Resolve();
                    return null;

                case Move.SkipClaim:
                    if (!options.HasFlag(SeatOptions.SkipClaim))
                    {
                        return Refusal.NotYourTurn;
                    }

                    Round = R with { Awaited = Without(seat) };
                    Events.Add(new RoundEvent.SkippedClaim(seat));
                    Resolve();
                    return null;

                case Move.CallOut(var called):
                    if (R.Stage != Stage.Calling || seat != R.Winner)
                    {
                        return Refusal.CannotCall;
                    }

                    CallPatterns(seat, called);
                    return null;

                default:
                    return Refusal.NotYourTurn;
            }
        }

        /// <summary>Ends the deal's animation: the dealer may win as dealt, or discards.</summary>
        public void Open()
        {
            var dealer = R.Dealer;
            Events.Add(new RoundEvent.Opened(dealer));
            var hand = R.Seats[dealer].Hand.Select(card => card.Face);
            if (HandShape.IsWin(LaidPairs.None, hand))
            {
                Round = R with
                {
                    Stage = Stage.Opening,
                    Actor = dealer,
                    StageDeadline = null,
                    Awaited = [new Awaited(dealer, SeatOptions.DeclareWin | SeatOptions.SkipWin, now + ChanClock.Win)],
                };
                return;
            }

            BeginDiscard(dealer);
        }

        private void Deal(int flipGroup)
        {
            var setup = R.Setup;
            var seats = R.SeatCount;
            var stockGroup = R.StockGroup!.Value;
            ImmutableArray<Card> Group(int group) => [.. setup.Deck.Skip((group - 1) * RoundSetup.GroupSize).Take(RoundSetup.GroupSize)];

            var flipped = Group(flipGroup)[0];
            var dealer = (setup.Drawer + ((flipped.Face.Rank - 1) % seats)) % seats;
            var stock = Group(stockGroup).AddRange(setup.Deck.Skip(RoundSetup.Groups * RoundSetup.GroupSize)).ToBuilder();

            var hands = new ImmutableArray<Card>[seats];
            var groupOf = new int[seats];
            hands[dealer] = Group(flipGroup).Add(stock[0]);
            stock.RemoveAt(0);
            groupOf[dealer] = flipGroup;
            var others = Enumerable.Range(1, RoundSetup.Groups).Where(group => group != stockGroup && group != flipGroup).ToList();
            var seat = dealer;
            for (var i = 1; i < seats; i++)
            {
                seat = R.Next(seat);
                groupOf[seat] = others[i - 1];
                hands[seat] = Group(others[i - 1]);
            }

            foreach (var spare in others.Skip(seats - 1))
            {
                stock.AddRange(Group(spare));
            }

            var dealt = R.Seats.Select((state, index) =>
            {
                var counts = hands[index].GroupBy(card => card.Face).ToList();
                return state with
                {
                    Hand = hands[index],
                    FoursAtDeal = [.. counts.Where(face => face.Count() == Card.CopiesPerFace).Select(face => face.Key)],
                    NoPairAtDeal = counts.All(face => face.Count() < 2),
                };
            });

            Round = R with
            {
                Seats = [.. dealt],
                Stage = Stage.Dealt,
                Dealer = dealer,
                Actor = dealer,
                Flipped = flipped,
                GroupOfSeat = [.. groupOf],
                Stock = stock.ToImmutable(),
                StageDeadline = now + ChanClock.DealAnimation,
                Awaited = [],
            };
            Events.Add(new RoundEvent.DealerFound(setup.Drawer, stockGroup, flipGroup, flipped, dealer, [.. groupOf]));
        }

        private void BeginDiscard(int seat) =>
            Round = R with
            {
                Stage = Stage.Discard,
                Actor = seat,
                Offered = null,
                OfferedFrom = Unset,
                Exposure = null,
                StageDeadline = null,
                Awaited = [new Awaited(seat, SeatOptions.Discard, now + ChanClock.Turn)],
            };

        /// <summary>
        /// Whether a seat may eat <paramref name="card"/>: a hand card pairs with it and another stays to discard — eating with the last card
        /// would leave nothing to discard (a hand of one loose card waits on a drawn card, it cannot win on an eaten one, Q16).
        /// </summary>
        private static bool CanEat(SeatState state, Card card) => state.Hand.Length > 1 && state.Hand.Any(held => held.Face.PairsWith(card.Face));

        private void BeginTurn(int seat, Card offered, int from)
        {
            var canEat = CanEat(R.Seats[seat], offered);
            Round = R with
            {
                Stage = Stage.Turn,
                Actor = seat,
                Offered = offered,
                OfferedFrom = from,
                Exposure = null,
                Declarations = [],
                Claimer = null,
                Awaited = [new Awaited(seat, (canEat ? SeatOptions.Eat : SeatOptions.None) | SeatOptions.Draw, now + ChanClock.Turn)],
            };
        }

        private void DrawCard(int seat)
        {
            NoteSkip(seat, R.Offered!.Value);
            // A steered round's stock policy may take a card below the top; the cards passed over go to the bottom (Steering.cs).
            var index = R.Setup.Policy.Pick(R);
            var card = R.Stock[index];
            Round = R with { Stock = R.Stock.RemoveRange(0, index + 1).AddRange(R.Stock.Take(index)), StockDraws = R.StockDraws + 1 };
            Events.Add(new RoundEvent.Drew(seat, card));
            Expose(card, ExposureKind.Drawn, seat, excluded: Unset);
        }

        private void PassCard(int seat)
        {
            var card = R.Exposure!.Card;
            NoteSkip(seat, card);
            SetSeat(seat, state => state with { Spot = state.Spot.Add(card), Passed = state.Passed.Add(card) });
            Events.Add(new RoundEvent.Passed(seat, card));
            BeginTurn(R.Next(seat), card, seat);
        }

        private void NoteSkip(int seat, Card card)
        {
            var state = R.Seats[seat];
            var couldSame = state.Count(card.Face) > 0;
            var couldRank = state.Hand.Any(held => held.Face.MakesRankPairWith(card.Face));
            if (couldSame || couldRank)
            {
                SetSeat(seat, current => current with { Skips = current.Skips.Add(new Skip(card.Face, couldSame, couldRank)) });
            }
        }

        private void Eat(int seat, Card handCard, Card taken, int from)
        {
            var before = R.Seats[seat];
            var faults = Faults.OnEat(before, handCard.Face, taken.Face);
            var waits = handCard.Face == taken.Face
                ? []
                : HandShape.WaitingFor(before.LaidPairs, before.Hand.Select(card => card.Face)).ToImmutableArray();
            if (from != seat)
            {
                SetSeat(from, state => state with { Spot = state.Spot.RemoveAt(state.Spot.Length - 1) });
            }

            SetSeat(seat, state => state with
            {
                Hand = state.Hand.Remove(handCard),
                Laid = state.Laid.Add(new LaidSet(LaidKind.Eaten, [handCard], taken, from)),
                Eats = state.Eats.Add(new EatenPair(handCard.Face, taken.Face)),
                WaitsWhenAteRankPair = waits,
            });
            Events.Add(new RoundEvent.Ate(seat, handCard, taken, from));
            Mark(seat, faults, FaultAction.Eat, handCard, taken);
            BeginDiscard(seat);
        }

        private void DiscardCard(int seat, Card card)
        {
            var before = R.Seats[seat];
            var faults = Faults.OnDiscard(before, card.Face);
            SetSeat(seat, state => state with
            {
                Hand = state.Hand.Remove(card),
                Spot = state.Spot.Add(card),
                Discards = state.Discards.Add(new DiscardedCard(card.Face, before.Count(card.Face) >= 2)),
                WaitsWhenAteRankPair = [],
            });
            Events.Add(new RoundEvent.Discarded(seat, card));
            Mark(seat, faults, FaultAction.Discard, card, null);
            Expose(card, ExposureKind.Discarded, seat, excluded: seat);
        }

        private void ReturnCard(int seat, Card card)
        {
            var before = R.Seats[seat];
            var victim = R.Exposure!.SpotSeat;
            var faults = Faults.OnDiscard(before, card.Face);
            SetSeat(seat, state => state with
            {
                Hand = state.Hand.Remove(card),
                Discards = state.Discards.Add(new DiscardedCard(card.Face, before.Count(card.Face) >= 2)),
                WaitsWhenAteRankPair = [],
            });
            SetSeat(victim, state => state with { Spot = state.Spot.Add(card) });
            Events.Add(new RoundEvent.Returned(seat, card, victim));
            Mark(seat, faults, FaultAction.ReturnCard, card, null);
            Expose(card, ExposureKind.Returned, victim, excluded: seat);
        }

        /// <summary>Opens the window on an exposed card, or goes on when nobody can win on it or claim it.</summary>
        private void Expose(Card card, ExposureKind kind, int spotSeat, int excluded)
        {
            var exposure = new Exposure(card, kind, spotSeat, kind == ExposureKind.Drawn && R.StockDraws == 1);
            var awaited = new List<Awaited>();
            for (var seat = 0; seat < R.SeatCount; seat++)
            {
                var state = R.Seats[seat];
                if (state.Flagged || seat == excluded)
                {
                    continue;
                }

                var three = state.Count(card.Face) == 3;
                var wins = HandShape.IsWin(state.LaidPairs, state.Hand.Select(held => held.Face).Append(card.Face));
                if (three && wins)
                {
                    awaited.Add(new Awaited(seat, SeatOptions.ClaimWin | SeatOptions.SkipClaimWin, now + ChanClock.Win));
                }
                else if (wins && kind == ExposureKind.Drawn)
                {
                    awaited.Add(new Awaited(seat, SeatOptions.DeclareWin | SeatOptions.SkipWin, now + ChanClock.Win));
                }
                else if (three && state.Hand.Length > 3)
                {
                    awaited.Add(new Awaited(seat, SeatOptions.Claim | SeatOptions.SkipClaim, now + ChanClock.Claim));
                }
            }

            if (awaited.Count == 0)
            {
                Continue(exposure);
                return;
            }

            Round = R with
            {
                Stage = Stage.Window,
                Exposure = exposure,
                Offered = null,
                OfferedFrom = Unset,
                Declarations = [],
                Claimer = null,
                Awaited = [.. awaited],
            };
            Events.Add(new RoundEvent.WindowOpened(card, [.. awaited.Select(entry => entry.Seat)]));
        }

        /// <summary>After an exposed card's window closed with no win and no claim.</summary>
        private void Continue(Exposure exposure)
        {
            if (R.Stock.Length <= 1)
            {
                Round = R with { Exposure = exposure };
                EndDraw(DrawReason.StockOut);
                return;
            }

            if (exposure.Kind != ExposureKind.Drawn)
            {
                BeginTurn(R.Next(exposure.SpotSeat), exposure.Card, exposure.SpotSeat);
                return;
            }

            var seat = exposure.SpotSeat;
            var canEat = CanEat(R.Seats[seat], exposure.Card);
            Round = R with
            {
                Stage = Stage.Drawn,
                Actor = seat,
                Exposure = exposure,
                Declarations = [],
                Claimer = null,
                Awaited = [new Awaited(seat, (canEat ? SeatOptions.Eat : SeatOptions.None) | SeatOptions.Pass, now + ChanClock.Turn)],
            };
        }

        private void Declare(int seat, bool byClaim)
        {
            Events.Add(new RoundEvent.WinDeclared(seat, R.Exposure?.Card, byClaim));
            var declarations = R.Declarations.Add(new Declaration(seat, byClaim));

            // Once a win is declared no claim can come: only seats that can still win on the card are waited for (ù đè).
            var stillWinning = Without(seat).Where(entry => (entry.Options & (SeatOptions.DeclareWin | SeatOptions.ClaimWin)) != 0);
            Round = R with { Stage = Stage.OverWin, Declarations = declarations, Claimer = null, Awaited = [.. stillWinning] };
            Resolve();
        }

        private void SkipWin(int seat, bool byClaim)
        {
            SetSeat(seat, state => state with { SkippedWin = true });
            Events.Add(new RoundEvent.SkippedWin(seat, byClaim));
            var awaited = Without(seat);
            if (R.Stage == Stage.Opening)
            {
                Round = R with { Awaited = awaited };
                BeginDiscard(seat);
                return;
            }

            // Letting a claim win go leaves the claim itself, when no win was declared yet.
            if (byClaim && R.Stage == Stage.Window)
            {
                awaited = awaited.Add(new Awaited(seat, SeatOptions.Claim | SeatOptions.SkipClaim, now + ChanClock.Claim));
            }

            Round = R with { Awaited = awaited };
            Resolve();
        }

        /// <summary>When nobody is waited for any more: the win, the claim, or play goes on.</summary>
        private void Resolve()
        {
            if (!R.Awaited.IsEmpty)
            {
                return;
            }

            var exposure = R.Exposure!;
            if (!R.Declarations.IsEmpty)
            {
                var spot = exposure.SpotSeat;
                var winner = R.Declarations
                    .OrderBy(declared => declared.Seat == spot ? 0 : 1)
                    .ThenBy(declared => declared.ByClaim ? 0 : 1)
                    .ThenBy(declared => (declared.Seat - spot + R.SeatCount) % R.SeatCount)
                    .First();
                BeginCalling(winner.Seat, winner.ByClaim);
                return;
            }

            if (R.Claimer is { } claimer)
            {
                ExecuteClaim(claimer, exposure);
                return;
            }

            Continue(exposure);
        }

        private void ExecuteClaim(int seat, Exposure exposure)
        {
            var before = R.Seats[seat];
            var faults = Faults.OnClaim(before, exposure.Card.Face);
            var held = before.Hand.Where(card => card.Face == exposure.Card.Face).ToImmutableArray();
            if (exposure.Kind != ExposureKind.Drawn)
            {
                SetSeat(exposure.SpotSeat, state => state with { Spot = state.Spot.RemoveAt(state.Spot.Length - 1) });
            }

            SetSeat(seat, state => state with
            {
                Hand = state.Hand.RemoveRange(held),
                Laid = state.Laid.Add(new LaidSet(LaidKind.Claimed, held, exposure.Card, exposure.SpotSeat)),
                Claims = state.Claims + 1,
            });
            Events.Add(new RoundEvent.Claimed(seat, held, exposure.Card, exposure.SpotSeat));
            Mark(seat, faults, FaultAction.Claim, exposure.Card, null);
            Round = R with
            {
                Stage = Stage.Return,
                Actor = seat,
                Claimer = null,
                Awaited = [new Awaited(seat, SeatOptions.ReturnCard, now + ChanClock.Return)],
            };
        }

        private void BeginCalling(int seat, bool byClaim)
        {
            var exposure = R.Stage == Stage.Opening ? null : R.Exposure;
            var state = R.Seats[seat];
            var all = state.Hand.Select(card => card.Face).Concat(state.Laid.SelectMany(set => set.Cards).Select(card => card.Face)).ToList();
            var win = new WinContext(
                [.. state.Hand.Select(card => card.Face)],
                exposure?.Card.Face,
                [.. state.Laid.Select(set => set.Group)],
                exposure is null ? WinWay.AtDeal : byClaim ? WinWay.ClaimWin : WinWay.Drawn,
                exposure is { Kind: ExposureKind.Drawn or ExposureKind.Returned } && exposure.SpotSeat == seat,
                exposure is not null && ((exposure.Kind == ExposureKind.Drawn && exposure.FirstStockCard) || (byClaim && R.StockDraws == 0)),
                state.Streak,
                state.Claims,
                state.FoursAtDeal.Count(face => all.Count(held => held == face) == Card.CopiesPerFace),
                state.NoPairAtDeal);

            if (state.SkippedWin)
            {
                Mark(seat, [Fault.SkippedWinThenWon], FaultAction.Draw, exposure?.Card ?? state.Hand[0], null);
            }

            Events.Add(new RoundEvent.Won(seat, win));
            Round = R with { Stage = Stage.Calling, Actor = seat, Winner = seat, Win = win, Awaited = [] };

            // Ù Suông: the system calls Suông for every win (help picture IMG-HD1).
            if (R.Setup.Rule == WinRule.Plain)
            {
                var plain = PatternTally.Of((Pattern.Plain, 1));
                var verdict = new CallVerdict(CallOutcome.Right, plain, WinPatterns.Readings(win)[0], plain.Points, [Pattern.Plain], []);
                EndCalled(seat, verdict);
                return;
            }

            Round = R with { Awaited = [new Awaited(seat, SeatOptions.Call, now + ChanClock.Call)] };
        }

        private void CallPatterns(int seat, PatternTally called) => EndCalled(seat, WinPatterns.Judge(R.Win!, called));

        private void EndCalled(int seat, CallVerdict verdict)
        {
            Round = R with { Stage = Stage.Ended, Verdict = verdict, Awaited = [] };
            Events.Add(new RoundEvent.Called(seat, verdict));
        }

        private void EndDraw(DrawReason reason)
        {
            Round = R with { Stage = Stage.Ended, DrawnBy = reason, Awaited = [] };
            Events.Add(new RoundEvent.Drawn(reason));
        }

        /// <summary>Records faults on a seat not yet flagged; a fault of the third kind flags it.</summary>
        private void Mark(int seat, IReadOnlyList<Fault> faults, FaultAction action, Card card, Card? with)
        {
            if (faults.Count == 0 || R.Seats[seat].Flagged)
            {
                return;
            }

            var flags = faults.Any(fault => Faults.WeightOf(fault) == FaultWeight.Flags);
            var hangs = faults.Any(fault => Faults.WeightOf(fault) == FaultWeight.Hanging);
            SetSeat(seat, state => state with
            {
                Faults = state.Faults.AddRange(faults),
                Flagged = state.Flagged || flags,
                Hanging = state.Hanging || hangs,
            });
            foreach (var fault in faults)
            {
                Events.Add(new RoundEvent.Faulted(seat, fault, action, card, with));
            }

            if (flags)
            {
                Events.Add(new RoundEvent.Flagged(seat));
            }
        }

        private ImmutableArray<Awaited> Without(int seat) => R.Awaited.RemoveAll(entry => entry.Seat == seat);

        private void SetSeat(int seat, Func<SeatState, SeatState> change) => Round = R with { Seats = R.Seats.SetItem(seat, change(R.Seats[seat])) };
    }
}
