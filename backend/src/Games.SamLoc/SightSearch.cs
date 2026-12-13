using System.Buffers;
using System.Numerics;

namespace Games.SamLoc;

/// <summary>
/// The search behind <see cref="SuperExpertBrain"/>: the round from now, every hand known, as a game of two sides — the bots
/// at the table (one seat alone where no person sits) against everybody else. Iterative deepening with alpha-beta and a
/// transposition table; a position the search does not look past is played out to the round's end by a fast copy of
/// <see cref="BaselineBrain"/> and paid in cards. A seat's cards are bits of a 10-bit mask, so a position costs no allocation.
/// </summary>
/// <remarks>
/// <para>Everything here restates the round for speed: who acts next, whose fault a "Báo 1" is, what each end of a round costs
/// whom. What beats, leads and chops what is the variant's own answer (<see cref="SamLocRules"/>), asked once for each pair of
/// shapes a search meets: a shape — kind, length, low value — is all the rules read of a play (SamLocShapeTests). SightSearchTests
/// holds the rest to <see cref="Round"/> and <see cref="Settlement"/> on random rounds.</para>
/// <para>A chop is paid as it is made. Where the rules pay a chain of chops to its last chopper, a position also carries what the
/// chain on the table owes, by side (<c>_chain</c>), and a chop of the play on the table moves that money to the new chopper.</para>
/// <para>Told to give the round (<see cref="RoundIntent.Give"/>), the bots still search, but a person's replies are not searched:
/// a person is expected to play as a player does (the fast baseline), and the bots look for what lets that person win, then
/// for what leaves them the smallest bills. The bots' own moves stay real ones: a bot that can go out does.</para>
/// </remarks>
internal sealed class SightSearch
{
    /// <summary>What a person's win is worth to bots told to give the round, in cards: more than any bills.</summary>
    internal const int GiveWorth = 2_000;

    /// <summary>A pass, where a move's index goes.</summary>
    private const int Pass = -1;

    /// <summary>No move known for a position, where a move's index goes.</summary>
    private const int NoMove = -2;

    private const int NoTable = 0;
    private const int NoSeat = -1;
    private const int Infinity = 30_000;
    private const int LeastSlots = 1 << 15;
    private const int MostSlots = 1 << 20;
    private const int LastDepth = 120;
    private const int MostAvailable = 64;
    private const int LeadWidth = 10;
    private const int FollowWidth = 6;
    private const int WiderFromDepth = 6;
    private const int Wider = 4;
    private const int MustTakeScore = -1_000_000;

    // A move no better than this far below the best of a round the bots cannot get what they want from still does: cards at the end.
    private const int LostAnywaySlack = 3;

    // A natural move of a round given away may leave the bots this many cards of bills over the cheapest line known, and no more: a
    // round is given softly (the owner 2026-10-31: "nhả nhẹ"), it is not thrown.
    private const int GiveSlack = 4;

    // What the best move of a decision gets of its positions; the rest is shared among the moves a person would make.
    private const int BestMoveShare = 2;
    private const int ExtremeBonus = 100_000;
    private const int ScorePerTurn = 100;

    // A hand this long keeps its twos and fours back (BaselineBrain); an opponent this short ends the keeping back.
    private const int ShortHand = 4;
    private const int NearlyOut = 4;

    // A play of a position's "table" int: its kind, its length, its low value and what it costs if chopped.
    private const int LengthShift = 3;
    private const int LowShift = 7;
    private const int PriceShift = 11;
    private const int KindBits = 7;
    private const int LengthBits = 15;
    private const int LowBits = 15;
    private const int ShapeMask = (1 << PriceShift) - 1;

    // A chain of chops on the table as a position holds it: the prices its seats of the bots' side owe, summed, in the low bits;
    // those the other side's seats owe above ChainShift. Always 0 where each chopper is paid.
    private const int ChainShift = 10;
    private const int ChainMask = (1 << ChainShift) - 1;

    private readonly SamLocRules _rules;
    private readonly SamLocPrices _prices;
    private readonly ShapeTable _shapes;
    private readonly SeatTables[] _seats;
    private readonly int[] _hands;
    private readonly bool[] _side;
    private readonly bool _give;
    private readonly int _everyone;
    private readonly int _me;
    private readonly int _declarer;
    private readonly int _rootTable;
    private readonly int _rootLeader;
    private readonly int _rootPassed;
    private readonly bool _chained;

    // The chain of the position being weighed: the root's (from the sight), changed by a move and put back after it.
    private int _chain;

    private Slot[] _slots = [];
    private int _slotMask;
    private int _nodes;
    private int _limit;
    private bool _stopped;
    private bool _looked;
    private int _bestValue;

    public SightSearch(TableSight sight, RoundIntent intent, SamLocRules rules)
    {
        ArgumentNullException.ThrowIfNull(sight);
        ArgumentNullException.ThrowIfNull(rules);
        var count = sight.Seats.Length;
        if (count is < Deal.MinimumPlayers or > Deal.MaximumPlayers || (uint)sight.Me >= (uint)count)
        {
            throw new ArgumentException($"A table of {count} seats with seat {sight.Me} to act.", nameof(sight));
        }

        if (sight.OnTable is not null && sight.OnTableBy is null)
        {
            throw new ArgumentException("A play on the table has a seat that played it.", nameof(sight));
        }

        _rules = rules;
        _prices = rules.Prices;
        _shapes = new ShapeTable(rules);
        _seats = new SeatTables[count];
        _hands = new int[count];
        _side = new bool[count];
        _give = intent == RoundIntent.Give;
        _everyone = (1 << count) - 1;
        _me = sight.Me;
        _declarer = sight.Declarer ?? NoSeat;
        var person = sight.Seats.Any(seat => seat.IsPerson);
        for (var at = 0; at < count; at++)
        {
            var seat = sight.Seats[at];
            _seats[at] = new SeatTables(seat.Hand, this);
            _hands[at] = (1 << seat.Hand.Count) - 1;

            // The bots play as one side where a person sits: the money between them stays the house's.
            _side[at] = person ? !seat.IsPerson : at == sight.Me;
            _rootPassed |= seat.HasPassed ? 1 << at : 0;
        }

        _rootLeader = sight.OnTableBy ?? NoSeat;
        _rootTable = sight.OnTable is { } onTable ? TableOf(onTable) : NoTable;
        _chained = rules.ChainedChops == ChainedChopPayee.LastChopper;
        _chain = ChainOf(sight, rules);
        if (sight.OnTable is { } play)
        {
            _shapes.Add(play, _rootTable);
        }

        _shapes.Seal();
    }

    /// <summary>The move of the seat to act, weighing about <paramref name="budget"/> positions.</summary>
    public Move Best(int budget)
    {
        var roots = Roots();
        var best = roots[0];
        if (roots.Length > 1 && !Finishes(best))
        {
            best = Searched(roots, budget);
        }

        return best == Pass ? Move.Pass : Move.Play(_seats[_me].CardsOf(_seats[_me].Moves[best].Mask));
    }

    /// <summary>
    /// The first of the <paramref name="proposals"/> — what a person would think of, the most natural first (<see cref="HumanPlay"/>) —
    /// that does not throw away what the bots want of the round: the round won, or told to give it, the round given. Seeing every
    /// hand is what vetoes a move here, not what makes one (docs/THIET-KE-BOT-GAME-BAI.md §4.10). Only when each of them would lose
    /// what the best move holds does the best move go. A round that goes against the bots whatever they do: the first within a few
    /// cards of the best.
    /// </summary>
    public Move Chosen(IReadOnlyList<Move> proposals, int budget)
    {
        ArgumentNullException.ThrowIfNull(proposals);
        var roots = Roots();
        if (roots.Length == 1 || Finishes(roots[0]))
        {
            return Played(roots[0]);
        }

        Rent(budget);
        try
        {
            var best = Deepened(roots, budget / BestMoveShare, out var value);
            var each = Math.Max(1, budget / BestMoveShare / Math.Max(1, proposals.Count));
            foreach (var proposal in proposals)
            {
                var move = IndexOf(proposal);
                if (move == best)
                {
                    return Played(best);
                }

                if (RunsAhead(move))
                {
                    continue;
                }

                Deepened([move], each, out var worth);
                if (worth is { } known && GoodEnough(known, value))
                {
                    return Played(move);
                }
            }

            return Played(best);
        }
        finally
        {
            ArrayPool<Slot>.Shared.Return(_slots);
            _slots = [];
        }
    }

    /// <summary>Whether the seat that declared goes through whatever the others do, by what about <paramref name="budget"/> positions show.</summary>
    public bool DeclarationHolds(int budget)
    {
        var roots = Roots();
        if (roots.Length == 1 && Finishes(roots[0]))
        {
            return true;
        }

        // A round played out says what a declaration comes to as well as a search does: whoever can beat a play of the declarer does.
        Searched(roots, budget);
        return _bestValue > 0;
    }

    // A natural move's worth against the best there is: it keeps what the bots want of the round, and told to give the round away, it
    // keeps it cheap. Where the best move does not get what they want either, a move not far below it does.
    private bool GoodEnough(int known, int? best)
    {
        if (known > 0)
        {
            return !_give || best is not { } most || known >= most - GiveSlack;
        }

        return best is { } value && value <= 0 && known >= value - LostAnywaySlack;
    }

    /// <summary>What the end of a round pays the bots' side in cards, chops apart, for a test.</summary>
    internal int EndValue(RoundEnding ending, int finisher, int gatekeeper) => ending switch
    {
        RoundEnding.WentOut => WentOutBills(finisher),
        RoundEnding.WentOutOnTwo => OnEachOther(finisher, _prices.WentOutOnTwoCards, finisherPays: true),
        RoundEnding.GatekeeperPays => Pays(gatekeeper, finisher, _prices.GatekeeperCards * (_hands.Length - 1)),
        RoundEnding.SamWon => OnEachOther(finisher, _prices.SamCards, finisherPays: false),
        RoundEnding.SamBlocked => Pays(_declarer, finisher, _prices.SamCards * (_hands.Length - 1)),
        _ => throw new ArgumentOutOfRangeException(nameof(ending), ending, "Not an end of a round played."),
    };

    /// <summary>The plays this search finds for a seat, for a test: every play of the hand there is.</summary>
    internal IEnumerable<CardSet> PlaysOf(int seat) => _seats[seat].Moves.Select(move => _seats[seat].CardsOf(move.Mask));

    /// <summary>Whether the search's rule says <paramref name="play"/> of <paramref name="seat"/> may go on <paramref name="onTable"/>, for a test.</summary>
    internal bool SaysBeats(int seat, CardSet play, Combination onTable)
    {
        var tables = _seats[seat];
        var move = Array.Find(tables.Moves, candidate => tables.CardsOf(candidate.Mask) == play);
        return Beats(move, TableOf(onTable));
    }

    /// <summary>The fewest plays that empty a seat's whole hand, for a test.</summary>
    internal int TurnsOf(int seat) => _seats[seat].Turns[_hands[seat]];

    /// <summary>What the seat to act's move leaves, by the search's own rules, for a test: who acts next, whether the trick was cleared, what it is worth as a chop, whose fault the move is.</summary>
    internal (int Turn, bool Cleared, int Chop, int Fault) After(Move move)
    {
        if (move.IsPass)
        {
            var (turn, table, _, _) = AfterPass(_me, _rootTable, _rootLeader, _rootPassed);
            return (turn, table == NoTable, 0, FaultOf(_me, _rootTable, Pass));
        }

        var moves = _seats[_me].Moves;
        var index = Array.FindIndex(moves, candidate => _seats[_me].CardsOf(candidate.Mask) == move.Cards);
        return (Next(_me, _rootPassed), false, IsChop(moves[index], _rootTable) ? ChopValue(_me, _rootLeader, _rootTable) : 0, FaultOf(_me, _rootTable, index));
    }

    /// <summary>The chain of chops on the table as this search holds it — by side, see <c>ChainShift</c> — for a test: the sight's, between searches.</summary>
    internal int Chain => _chain;

    /// <summary>The chain the seat to act's move leaves, by the search's own rules, for a test.</summary>
    internal int ChainAfter(Move move) => ChainAfter(IndexOf(move), _me, _rootTable, _rootLeader, _rootPassed);

    private bool Finishes(int move) => move != Pass && _seats[_me].Moves[move].Mask == _hands[_me];

    // Told to give the round, a bot does not run ahead of the people, whatever the search expects of them: a person may well play
    // worse than it does, and a round given is a round that person wins.
    private bool RunsAhead(int move)
    {
        if (!_give || move == Pass)
        {
            return false;
        }

        var fewest = int.MaxValue;
        for (var seat = 0; seat < _hands.Length; seat++)
        {
            fewest = _side[seat] ? fewest : Math.Min(fewest, BitOperations.PopCount((uint)_hands[seat]));
        }

        return BitOperations.PopCount((uint)(_hands[_me] & ~_seats[_me].Moves[move].Mask)) <= fewest;
    }

    private Move Played(int move) => move == Pass ? Move.Pass : Move.Play(_seats[_me].CardsOf(_seats[_me].Moves[move].Mask));

    private int IndexOf(Move move) =>
        move.IsPass ? Pass : Array.FindIndex(_seats[_me].Moves, candidate => _seats[_me].CardsOf(candidate.Mask) == move.Cards);

    private int Searched(int[] roots, int budget)
    {
        Rent(budget);
        try
        {
            var best = Deepened(roots, budget, out var value);
            _bestValue = value ?? _bestValue;
            return best;
        }
        finally
        {
            ArrayPool<Slot>.Shared.Return(_slots);
            _slots = [];
        }
    }

    private void Rent(int budget)
    {
        var slots = Math.Clamp((int)BitOperations.RoundUpToPowerOf2((uint)budget), LeastSlots, MostSlots);
        _slots = ArrayPool<Slot>.Shared.Rent(slots);
        _slotMask = slots - 1;
        Array.Clear(_slots, 0, slots);
    }

    /// <summary>The best of <paramref name="roots"/> over about <paramref name="budget"/> positions more; <paramref name="worth"/> is what it comes to at the last depth weighed whole, null before any was.</summary>
    private int Deepened(int[] roots, int budget, out int? worth)
    {
        _nodes = 0;
        _limit = budget;
        _stopped = false;
        var best = roots[0];
        worth = null;
        for (var depth = 2; depth <= LastDepth; depth += 2)
        {
            _looked = false;
            var alpha = -Infinity;
            var found = NoMove;
            foreach (var root in roots)
            {
                var value = Step(root, depth - 1, alpha, Infinity, _me, _rootTable, _rootLeader, _rootPassed, NoSeat);
                if (_stopped)
                {
                    break;
                }

                // The first of equals stands: the roots come as a player would rank them.
                if (value > alpha)
                {
                    alpha = value;
                    found = root;
                }
            }

            if (found != NoMove)
            {
                // A deepening cut short has still weighed the last best move, the first of its roots, whole.
                best = found;
                worth = alpha;
                roots[Array.IndexOf(roots, best)] = roots[0];
                roots[0] = best;
            }

            if (_stopped || !_looked)
            {
                break;
            }
        }

        return best;
    }

    /// <summary>Every move of the seat to act that is worth weighing, the one a player would make first: at least one.</summary>
    private int[] Roots()
    {
        var tables = _seats[_me];
        var hand = _hands[_me];
        var natural = _give && _side[_me] ? GiveMove(_me, _rootTable) : PlayerMove(_me, _rootTable, _rootPassed);

        // A bot that can go out goes out, on anything but a two it would pay for: nobody passes with the round in hand.
        var roots = new List<int> { natural };
        var last = -1;
        for (var i = 0; i < tables.Moves.Length; i++)
        {
            var move = tables.Moves[i];
            if ((move.Mask & ~hand) != 0 || move.Same == last || !Legal(move, _rootTable))
            {
                continue;
            }

            last = move.Same;
            if (move.Mask == hand && !move.Two)
            {
                return [i];
            }

            if (i != natural)
            {
                roots.Add(i);
            }
        }

        if (_rootTable != NoTable && natural != Pass)
        {
            roots.Add(Pass);
        }

        var first = roots[0];
        var ranked = roots.Skip(1).OrderBy(move => move == Pass ? tables.Turns[hand] * ScorePerTurn : Score(tables, tables.Moves[move], hand)).ToList();
        ranked.Insert(0, first);
        return [.. ranked];
    }

    private static int Score(SeatTables tables, in PlayMove move, int hand)
    {
        var score = (tables.Turns[hand & ~move.Mask] * ScorePerTurn) + (BitOperations.TrailingZeroCount(move.Mask) * 2) - move.Length;
        return move.Two || Combination.IsBomb(move.Kind) ? score + (3 * ScorePerTurn) : score;
    }

    private int Search(int depth, int alpha, int beta, int turn, int table, int leader, int passed, int fault)
    {
        if (++_nodes >= _limit)
        {
            _stopped = true;
            return 0;
        }

        if (_give && !_side[turn])
        {
            // A person, as a player plays: no branch to weigh.
            return Step(PlayerMove(turn, table, passed), depth - 1, alpha, beta, turn, table, leader, passed, fault);
        }

        if (depth <= 0)
        {
            _looked = true;
            return Rollout(turn, table, leader, passed, fault);
        }

        var key = KeyOf(turn, table, leader, passed, fault);
        ref var slot = ref _slots[(int)key & _slotMask];
        var hint = NoMove;
        if (slot.Key == key)
        {
            hint = slot.Move;
            if (slot.Depth >= depth
                && (slot.Bound == Bound.Exact || (slot.Bound == Bound.AtLeast && slot.Value >= beta) || (slot.Bound == Bound.AtMost && slot.Value <= alpha)))
            {
                return slot.Value;
            }
        }

        Span<int> candidates = stackalloc int[LeadWidth + Wider + 3];
        var count = Candidates(turn, table, hint, depth, candidates);
        if (count == 1 && candidates[0] == Pass)
        {
            // Nothing beats the table: not a decision, and not worth a ply of the search's depth.
            return Step(Pass, depth, alpha, beta, turn, table, leader, passed, fault);
        }

        var maximizing = _side[turn];
        var best = maximizing ? -Infinity : Infinity;
        var bestMove = candidates[0];
        var (low, high) = (alpha, beta);
        for (var i = 0; i < count; i++)
        {
            var value = Step(candidates[i], depth - 1, low, high, turn, table, leader, passed, fault);
            if (_stopped)
            {
                return 0;
            }

            if (maximizing ? value > best : value < best)
            {
                best = value;
                bestMove = candidates[i];
            }

            if (maximizing)
            {
                low = Math.Max(low, best);
            }
            else
            {
                high = Math.Min(high, best);
            }

            if (low >= high)
            {
                break;
            }
        }

        // The child searches moved the slots about: the reference found above may name another position by now, and that is fine.
        ref var store = ref _slots[(int)key & _slotMask];
        if (store.Key != key || store.Depth <= depth)
        {
            store.Key = key;
            store.Depth = (short)depth;
            store.Value = (short)best;
            store.Move = (short)bestMove;
            store.Bound = best <= alpha ? Bound.AtMost : best >= beta ? Bound.AtLeast : Bound.Exact;
        }

        return best;
    }

    /// <summary>What a move comes to: the money it moves now, and the position it leaves.</summary>
    private int Step(int move, int depth, int alpha, int beta, int turn, int table, int leader, int passed, int fault)
    {
        if (move == Pass)
        {
            var nextFault = FaultOf(turn, table, Pass);
            var after = AfterPass(turn, table, leader, passed);
            var chain = _chain;
            _chain = ChainAfter(Pass, turn, table, leader, passed);
            var passedOn = Search(depth, alpha, beta, after.Turn, after.Table, after.Leader, after.Passed, nextFault);
            _chain = chain;
            return passedOn;
        }

        ref readonly var played = ref _seats[turn].Moves[move];
        if (_declarer != NoSeat && _declarer != turn)
        {
            return Ended(Pays(_declarer, turn, _prices.SamCards * (_hands.Length - 1)), winner: turn);
        }

        var chop = IsChop(played, table) ? ChopValue(turn, leader, table) : 0;
        var hand = _hands[turn];
        var left = hand & ~played.Mask;
        if (left == 0)
        {
            _hands[turn] = 0;
            var end = WentOut(turn, played.Two, fault) + chop;
            _hands[turn] = hand;
            return end;
        }

        var nowFault = FaultOf(turn, table, move);
        var nextTable = played.Table;
        var before = _chain;
        _chain = ChainAfter(move, turn, table, leader, passed);
        _hands[turn] = left;
        var value = chop + Search(depth, alpha - chop, beta - chop, Next(turn, passed), nextTable, turn, passed, nowFault);
        _hands[turn] = hand;
        _chain = before;
        return value;
    }

    /// <summary>The moves of a position worth weighing, the likeliest first: the known best, what goes out, what chops, the plays that leave the fewest turns, the lowest and the highest of each shape, and, following, the pass.</summary>
    private int Candidates(int turn, int table, int hint, int depth, Span<int> into)
    {
        var tables = _seats[turn];
        var hand = _hands[turn];
        Span<int> found = stackalloc int[MostAvailable];
        Span<int> scores = stackalloc int[MostAvailable];
        var count = 0;
        var last = -1;
        var shape = -1;
        var moves = tables.Moves;
        for (var i = 0; i < moves.Length; i++)
        {
            ref readonly var move = ref moves[i];
            if ((move.Mask & ~hand) != 0 || move.Same == last || !Legal(move, table))
            {
                continue;
            }

            last = move.Same;
            var score = move.Mask == hand ? MustTakeScore : i == hint ? MustTakeScore + 1 : Score(tables, move, hand);
            if (IsChop(move, table))
            {
                score -= ExtremeBonus;
            }

            var ofShape = ((int)move.Kind * (Deal.HandSize + 1)) + move.Length;
            if (ofShape != shape)
            {
                // The lowest of a shape, and the highest as the last one seen before the next shape.
                score -= ExtremeBonus;
                if (count > 0 && table == NoTable)
                {
                    scores[count - 1] -= ExtremeBonus;
                }

                shape = ofShape;
            }

            if (count < MostAvailable)
            {
                found[count] = i;
                scores[count++] = score;
            }
        }

        if (count > 0 && table == NoTable)
        {
            scores[count - 1] -= ExtremeBonus;
        }

        var width = (table == NoTable ? LeadWidth : FollowWidth) + (depth >= WiderFromDepth ? Wider : 0);
        var taken = 0;
        while (taken < width && taken < count)
        {
            var at = taken;
            for (var i = taken + 1; i < count; i++)
            {
                if (scores[i] < scores[at])
                {
                    at = i;
                }
            }

            (found[taken], found[at]) = (found[at], found[taken]);
            (scores[taken], scores[at]) = (scores[at], scores[taken]);
            into[taken] = found[taken];
            taken++;
        }

        if (table == NoTable)
        {
            return taken;
        }

        // The pass, where it ranks among the plays: behind those that leave the hand fewer turns.
        var pass = hint == Pass ? MustTakeScore : tables.Turns[hand] * ScorePerTurn;
        var place = taken;
        while (place > 0 && scores[place - 1] > pass)
        {
            into[place] = into[place - 1];
            place--;
        }

        into[place] = Pass;
        return taken + 1;
    }

    /// <summary>The position played out to the round's end by seats that play as the baseline does: what it comes to, in cards.</summary>
    private int Rollout(int turn, int table, int leader, int passed, int fault)
    {
        Span<int> saved = stackalloc int[_hands.Length];
        _hands.CopyTo(saved);
        var chain = _chain;
        var total = 0;
        while (true)
        {
            var move = _give && _side[turn] ? GiveMove(turn, table) : PlayerMove(turn, table, passed);
            if (move == Pass)
            {
                fault = FaultOf(turn, table, Pass);
                _chain = ChainAfter(Pass, turn, table, leader, passed);
                (turn, table, leader, passed) = AfterPass(turn, table, leader, passed);
                continue;
            }

            ref readonly var played = ref _seats[turn].Moves[move];
            if (_declarer != NoSeat && _declarer != turn)
            {
                total += Ended(Pays(_declarer, turn, _prices.SamCards * (_hands.Length - 1)), winner: turn);
                break;
            }

            if (IsChop(played, table))
            {
                total += ChopValue(turn, leader, table);
            }

            _chain = ChainAfter(move, turn, table, leader, passed);
            var nowFault = FaultOf(turn, table, move);
            _hands[turn] &= ~played.Mask;
            if (_hands[turn] == 0)
            {
                total += WentOut(turn, played.Two, fault);
                break;
            }

            fault = nowFault;
            (table, leader, turn) = (played.Table, turn, Next(turn, passed));
        }

        saved.CopyTo(_hands);
        _chain = chain;
        return total;
    }

    /// <summary>The fast baseline (<see cref="BaselineBrain"/>, its declarer simplified): what a seat plays that goes by its own hand and the table's counts.</summary>
    private int PlayerMove(int turn, int table, int passed)
    {
        var tables = _seats[turn];
        var hand = _hands[turn];
        var turns = tables.Turns;
        var moves = tables.Moves;
        var held = BitOperations.PopCount((uint)hand);
        var lead = table == NoTable;

        var danger = false;
        var nearlyOut = false;
        for (var other = 0; other < _hands.Length; other++)
        {
            if (other != turn)
            {
                var left = BitOperations.PopCount((uint)_hands[other]);
                danger |= left == 1;
                nearlyOut |= left <= NearlyOut;
            }
        }

        var after = (turn + 1) % _hands.Length;
        var guarded = BitOperations.PopCount((uint)_hands[after]) == 1 && (passed & (1 << after)) == 0;
        var twos = BitOperations.PopCount((uint)(hand & tables.TwoMask));
        var outOnTwo = _prices.WentOutOnTwoCards * (_hands.Length - 1) < held + tables.HeldExtra(hand, neverPlayed: false);
        var declared = _declarer != NoSeat;

        int any = NoMove, wanted = NoMove, chop = NoMove, strongest = NoMove, cheapest = NoMove, many = NoMove, twoPlay = NoMove, single = NoMove, cheapestLegal = NoMove, highest = NoMove;
        int anyRank = int.MaxValue, wantedRank = int.MaxValue, manyRank = int.MaxValue, cheapRank = int.MaxValue, twoRank = int.MaxValue, cheapLegalRank = int.MaxValue, strongLow = -1, singleLow = -1, highestRank = -1;
        for (var i = 0; i < moves.Length; i++)
        {
            ref readonly var move = ref moves[i];
            if ((move.Mask & ~hand) != 0 || !Legal(move, table))
            {
                continue;
            }

            var byLow = (move.Low << 4) | (Deal.HandSize + 2 - move.Length);
            if (byLow < cheapLegalRank)
            {
                (cheapestLegal, cheapLegalRank) = (i, byLow);
            }

            var whole = move.Mask == hand;
            if (whole && (!move.Two || outOnTwo || declared))
            {
                return i;
            }

            var rest = hand & ~move.Mask;
            var cost = turns[rest] + (rest != 0 && (rest & ~tables.TwoMask) == 0 ? 2 : 0);
            if (declared && turn == _declarer)
            {
                // The declarer leads its way through: the fewest turns left, the highest play.
                var plan = (cost << 8) | (LowBits - move.Low);
                if (plan < anyRank)
                {
                    (any, anyRank) = (i, plan);
                }

                continue;
            }

            if (whole)
            {
                // Going out on a two costs more than it saves: not while anything else may be played.
                if (move.Low > highestRank)
                {
                    (highest, highestRank) = (i, move.Low);
                }

                continue;
            }

            var rank = (cost << 10) | byLow;
            if (byLow < cheapRank)
            {
                (cheapest, cheapRank) = (i, byLow);
            }

            if (move.Low > strongLow)
            {
                (strongest, strongLow) = (i, move.Low);
            }

            if (IsChop(move, table))
            {
                chop = chop == NoMove || byLow < ((moves[chop].Low << 4) | (Deal.HandSize + 2 - moves[chop].Length)) ? i : chop;
            }

            if (rank < anyRank)
            {
                (any, anyRank) = (i, rank);
            }

            if (move.Length > 1 && rank < manyRank)
            {
                (many, manyRank) = (i, rank);
            }

            if (move.Two && rank < twoRank)
            {
                (twoPlay, twoRank) = (i, rank);
            }

            if (move.Kind == CombinationKind.SingleCard && move.Low > singleLow)
            {
                (single, singleLow) = (i, move.Low);
            }

            var kept = lead || (held > ShortHand && !nearlyOut);
            if (!kept || (!move.Two && !Combination.IsBomb(move.Kind)))
            {
                var low = lead ? BitOperations.TrailingZeroCount(move.Mask) : move.Low;
                var wantedBy = (cost << 18) | (low << 10) | ((Deal.HandSize + 2 - move.Length) << 5) | move.Low;
                if (wantedBy < wantedRank)
                {
                    (wanted, wantedRank) = (i, wantedBy);
                }
            }
        }

        if (declared && turn == _declarer)
        {
            return any != NoMove ? any : cheapestLegal != NoMove ? cheapestLegal : Pass;
        }

        if (declared && !lead)
        {
            // Whatever beats the declarer ends the round, and the declarer pays twenty for every other seat.
            return cheapestLegal != NoMove ? cheapestLegal : Pass;
        }

        if (lead)
        {
            if (guarded || danger)
            {
                return many != NoMove ? many : strongest != NoMove ? strongest : highest != NoMove ? highest : cheapestLegal;
            }

            if (twoPlay != NoMove && turns[hand] <= 2 && twos < held)
            {
                return twoPlay;
            }

            return wanted != NoMove ? wanted : any != NoMove ? any : highest != NoMove ? highest : cheapestLegal;
        }

        if (chop != NoMove)
        {
            return chop;
        }

        if (any == NoMove)
        {
            return Pass;
        }

        if (guarded && (CombinationKind)(table & KindBits) == CombinationKind.SingleCard && single != NoMove)
        {
            return single;
        }

        if (danger)
        {
            return strongest;
        }

        return wanted != NoMove ? wanted : held == Deal.HandSize && nearlyOut ? cheapest : Pass;
    }

    /// <summary>What a bot told to give the round does when nothing is weighed: goes out if it can, leaves the trick to whoever holds it, leads its lowest card.</summary>
    private int GiveMove(int turn, int table)
    {
        var tables = _seats[turn];
        var hand = _hands[turn];
        var moves = tables.Moves;
        if (table == NoTable)
        {
            var lowest = NoMove;
            for (var i = 0; i < moves.Length; i++)
            {
                if ((moves[i].Mask & ~hand) == 0)
                {
                    if (moves[i].Mask == hand && !moves[i].Two)
                    {
                        return i;
                    }

                    if (moves[i].Length == 1 && (lowest == NoMove || moves[i].Low < moves[lowest].Low))
                    {
                        lowest = i;
                    }
                }
            }

            return lowest;
        }

        for (var i = 0; i < moves.Length; i++)
        {
            if (moves[i].Mask == hand && !moves[i].Two && Beats(moves[i], table))
            {
                return i;
            }
        }

        return Pass;
    }

    // "Báo 1": the seat itself when this move of it lets the seat after it, holding one card, go out. Asked before the move
    // leaves its hand.
    private int FaultOf(int seat, int table, int move)
    {
        if (_declarer != NoSeat)
        {
            return NoSeat;
        }

        if (BitOperations.PopCount((uint)_hands[(seat + 1) % _hands.Length]) != 1)
        {
            return NoSeat;
        }

        var highest = _seats[seat].HighestRankOf(_hands[seat]);
        if (table == NoTable)
        {
            return move != Pass && _seats[seat].Moves[move].Length == 1 && _seats[seat].Moves[move].Low < highest ? seat : NoSeat;
        }

        return move == Pass && (CombinationKind)(table & KindBits) == CombinationKind.SingleCard && highest > ((table >> LowShift) & LowBits) ? seat : NoSeat;
    }

    // A pass: the seat is out of the trick; when nobody is left but the seat that played last, the table clears and that seat leads.
    private (int Turn, int Table, int Leader, int Passed) AfterPass(int turn, int table, int leader, int passed)
    {
        var nowPassed = passed | (1 << turn);
        return (nowPassed | (1 << leader)) == _everyone ? (leader, NoTable, NoSeat, 0) : (Next(turn, nowPassed), table, leader, nowPassed);
    }

    private int Next(int from, int passed)
    {
        for (var step = 1; step < _hands.Length; step++)
        {
            var seat = (from + step) % _hands.Length;
            if ((passed & (1 << seat)) == 0)
            {
                return seat;
            }
        }

        throw new InvalidOperationException("No seat is left to answer: the trick should have been reset.");
    }

    private bool IsChop(in PlayMove move, int table) => table != NoTable && _declarer == NoSeat && _shapes.Chops(move.Shape, table);

    // A chop's worth: the price of the play chopped, paid by the seat that played it; and where the chain on the table is paid to
    // its last chopper, what the chain owes, moved from the seat chopped now to its chopper.
    private int ChopValue(int chopper, int chopped, int table)
    {
        var price = Pays(chopped, chopper, table >> PriceShift);
        return _chain == 0 ? price : price + ChainOwed(chopper) - ChainOwed(chopped);
    }

    // What the chain on the table pays the seat that ends it, to the bots' side: the other side's part to a seat of the bots, and
    // the bots' part away from any other. A seat's own part it owes nobody.
    private int ChainOwed(int payee) => _side[payee] ? _chain >> ChainShift : -(_chain & ChainMask);

    // The chain once `move` of `turn` is made: a chop of the play on the table adds its price to what the side of the seat that
    // played it owes; any other play starts no chain; a pass keeps it, until the trick is over and its last chopper keeps the money.
    private int ChainAfter(int move, int turn, int table, int leader, int passed)
    {
        if (move == Pass)
        {
            return AfterPass(turn, table, leader, passed).Table == NoTable ? 0 : _chain;
        }

        return _chained && IsChop(_seats[turn].Moves[move], table) ? _chain + ((table >> PriceShift) << (_side[leader] ? 0 : ChainShift)) : 0;
    }

    // The chain the sight's play on the table ends, by side: nothing where each chopper is paid.
    private int ChainOf(TableSight sight, SamLocRules rules)
    {
        var plays = sight.ChopChain.IsDefault ? [] : sight.ChopChain;
        if (plays.IsEmpty)
        {
            return 0;
        }

        if (sight.OnTable is not { } onTable)
        {
            throw new ArgumentException("A chain of chops ends in a play on the table.", nameof(sight));
        }

        var chain = 0;
        for (var i = 0; i < plays.Length; i++)
        {
            var (seat, play) = plays[i];
            var chopper = i + 1 < plays.Length ? plays[i + 1].Play : onTable;
            if ((uint)seat >= (uint)_hands.Length || !rules.IsChopOf(chopper, play))
            {
                throw new ArgumentException($"{play.Cards} of seat {seat} is no play of the chain {onTable.Cards} ends.", nameof(sight));
            }

            var price = rules.ChopPriceInCards(play) ?? throw new ArgumentException($"Nothing chops {play.Cards}.", nameof(sight));
            chain += price << (_side[seat] ? 0 : ChainShift);
        }

        return _chained ? chain : 0;
    }

    // What a bill between two seats is worth to the bots' side.
    private int Pays(int payer, int payee, int cards) => _side[payer] == _side[payee] ? 0 : _side[payee] ? cards : -cards;

    // The round is over on money and a winner: told to give it, the bots' side wants that winner to be a person.
    private int Ended(int money, int winner)
    {
        if (!_give)
        {
            return money;
        }

        return _side[winner] ? money - GiveWorth : money + GiveWorth;
    }

    private int OnEachOther(int finisher, int cards, bool finisherPays)
    {
        var total = 0;
        for (var seat = 0; seat < _hands.Length; seat++)
        {
            if (seat != finisher)
            {
                total += finisherPays ? Pays(finisher, seat, cards) : Pays(seat, finisher, cards);
            }
        }

        return total;
    }

    private int WentOutBills(int finisher)
    {
        var total = 0;
        for (var seat = 0; seat < _hands.Length; seat++)
        {
            if (seat != finisher)
            {
                total += Pays(seat, finisher, _seats[seat].Bill(_hands[seat]));
            }
        }

        return total;
    }

    // A seat played its last card: who pays whom by how it went out (Round.TakePlay's order). A two pays every other seat and
    // nobody has won; a declarer that went through, a gatekeeper that let it, or the others' bills are the finisher's win.
    private int WentOut(int finisher, bool onTwo, int fault)
    {
        if (_declarer == finisher)
        {
            return Ended(OnEachOther(finisher, _prices.SamCards, finisherPays: false), finisher);
        }

        if (onTwo)
        {
            var paid = OnEachOther(finisher, _prices.WentOutOnTwoCards, finisherPays: true);
            return _give && !_side[finisher] ? paid - GiveWorth : paid;
        }

        if (fault != NoSeat && (fault + 1) % _hands.Length == finisher)
        {
            return Ended(Pays(fault, finisher, _prices.GatekeeperCards * (_hands.Length - 1)), finisher);
        }

        return Ended(WentOutBills(finisher), finisher);
    }

    private bool Legal(in PlayMove move, int table) => table == NoTable ? _shapes.Leads(move.Shape) : Beats(move, table);

    private ulong KeyOf(int turn, int table, int leader, int passed, int fault)
    {
        ulong hands = 0;
        for (var seat = 0; seat < _hands.Length; seat++)
        {
            hands = (hands << Deal.HandSize) | (uint)_hands[seat];
        }

        var rest = ((ulong)(uint)_chain << 32) | ((ulong)(uint)table << 16) | ((ulong)(uint)(fault + 1) << 11) | ((ulong)(uint)(leader + 1) << 8) | ((ulong)(uint)passed << 3) | (uint)turn;
        return (hands * 0x9E3779B97F4A7C15UL) ^ (rest * 0xC2B2AE3D27D4EB4FUL) ^ (hands >> 29);
    }

    private bool Beats(in PlayMove move, int table) => _shapes.Beats(move.Shape, table);

    // A play as a position's table holds it: its shape, and what chopping it costs (nothing where nothing chops it).
    private int TableOf(Combination play) => TableOf(play.Kind, play.Length, play.LowValue, _rules.ChopPriceInCards(play) ?? 0);

    // Four pairs in a row (kind 8) do not fit the kind's three bits: they are held as 0, which is no other kind.
    private static int TableOf(CombinationKind kind, int length, int low, int price) =>
        (kind == CombinationKind.FourPairStraight ? 0 : (int)kind) | (length << LengthShift) | (low << LowShift) | (price << PriceShift);

    private enum Bound : byte
    {
        Exact = 1,
        AtLeast = 2,
        AtMost = 3,
    }

    private struct Slot
    {
        public ulong Key;
        public short Value;
        public short Depth;
        public short Move;
        public Bound Bound;
    }

    /// <summary>A play of a seat's hand, ready for a position.</summary>
    /// <param name="Same">Its number among the hand's plays that are one to the rules: suits never count here, so plays of one <paramref name="Same"/> come together and the first at hand stands for all.</param>
    /// <param name="Table">The play as a position's table holds it.</param>
    /// <param name="Shape">Its shape's number in the search's <see cref="ShapeTable"/>.</param>
    private readonly record struct PlayMove(int Mask, CombinationKind Kind, byte Length, byte Low, bool Two, short Same, int Table, short Shape);

    /// <summary>What a search knows of one seat's hand: its plays, the turns each part of it needs, and what each part costs held at the end.</summary>
    private sealed class SeatTables
    {
        private readonly Card[] _cards;
        private readonly SamLocPrices _prices;
        private readonly int[] _fours;

        public SeatTables(CardSet hand, SightSearch search)
        {
            _cards = [.. hand];
            _prices = search._prices;
            var fours = new List<int>();
            for (var i = 0; i < _cards.Length; i++)
            {
                TwoMask |= _cards[i].IsTwo ? 1 << i : 0;

                // The cards come weakest first: a four of a kind is four in a row of one rank.
                if (i >= Card.SuitCount - 1 && _cards[i - Card.SuitCount + 1].Rank == _cards[i].Rank)
                {
                    fours.Add(((1 << Card.SuitCount) - 1) << (i - Card.SuitCount + 1));
                }
            }

            _fours = [.. fours];
            Moves = MovesOf(_cards, search);
            Turns = TurnsOf(_cards.Length, Moves, search._shapes);
        }

        public PlayMove[] Moves { get; }

        public sbyte[] Turns { get; }

        /// <summary>The twos of the hand, as a mask.</summary>
        public int TwoMask { get; }

        public CardSet CardsOf(int mask)
        {
            var cards = CardSet.Empty;
            for (var bits = (uint)mask; bits != 0; bits &= bits - 1)
            {
                cards = cards.Union(CardSet.Of(_cards[BitOperations.TrailingZeroCount(bits)]));
            }

            return cards;
        }

        /// <summary>The highest rank in <paramref name="mask"/> (the cards come weakest first).</summary>
        public int HighestRankOf(int mask) => _cards[BitOperations.Log2((uint)mask)].Rank;

        /// <summary>What a seat holding <paramref name="mask"/> pays the seat that went out, in cards (<see cref="Settlement"/>'s lines added up).</summary>
        public int Bill(int mask)
        {
            var neverPlayed = BitOperations.PopCount((uint)mask) == Deal.HandSize;
            return (neverPlayed ? _prices.NeverPlayedCards : BitOperations.PopCount((uint)mask)) + HeldExtra(mask, neverPlayed);
        }

        /// <summary>What the twos and fours of a kind of <paramref name="mask"/> cost held at the end (<see cref="SamLocPrices.HeldExtraInCards"/>).</summary>
        public int HeldExtra(int mask, bool neverPlayed)
        {
            var extra = BitOperations.PopCount((uint)(mask & TwoMask)) * (neverPlayed ? _prices.CardsPerHeldTwoNeverPlayed : _prices.CardsPerHeldTwo);
            var perFour = neverPlayed ? _prices.CardsPerHeldFourNeverPlayed : _prices.CardsPerHeldFour;
            if (perFour != 0)
            {
                foreach (var four in _fours)
                {
                    extra += (mask & four) == four ? perFour : 0;
                }
            }

            return extra;
        }

        // A play that may not lead is no step of the count (HandAnalysis): two fours of a kind, where the variant says so.
        private static sbyte[] TurnsOf(int cards, PlayMove[] moves, ShapeTable shapes)
        {
            var byWeakest = new List<int>[cards];
            for (var i = 0; i < cards; i++)
            {
                byWeakest[i] = [];
            }

            foreach (var move in moves)
            {
                if (shapes.Leads(move.Shape))
                {
                    byWeakest[BitOperations.TrailingZeroCount(move.Mask)].Add(move.Mask);
                }
            }

            var turns = new sbyte[1 << cards];
            for (var mask = 1; mask < turns.Length; mask++)
            {
                var fewest = sbyte.MaxValue;
                foreach (var play in byWeakest[BitOperations.TrailingZeroCount(mask)])
                {
                    if ((play & ~mask) == 0 && turns[mask ^ play] + 1 < fewest)
                    {
                        fewest = (sbyte)(turns[mask ^ play] + 1);
                    }
                }

                turns[mask] = fewest;
            }

            return turns;
        }

        // Every play of the hand there is, by kind, length and low value: ten cards are 1,024 subsets, asked of the rules once.
        private static PlayMove[] MovesOf(Card[] cards, SightSearch search)
        {
            var plays = new List<PlayMove>();
            var sets = new CardSet[1 << cards.Length];
            for (var mask = 1; mask < sets.Length; mask++)
            {
                sets[mask] = sets[mask & (mask - 1)].Union(CardSet.Of(cards[BitOperations.TrailingZeroCount(mask)]));
                if (search._rules.Classify(sets[mask]) is { } play)
                {
                    var table = search.TableOf(play);
                    plays.Add(new PlayMove(mask, play.Kind, (byte)play.Length, (byte)play.LowValue, sets[mask].CountOfRank(Card.TwoRank) > 0, 0, table, search._shapes.Add(play, table)));
                }
            }

            plays.Sort((left, right) => (left.Kind, left.Length, left.Low, left.Mask).CompareTo((right.Kind, right.Length, right.Low, right.Mask)));
            var same = (short)-1;
            for (var i = 0; i < plays.Count; i++)
            {
                if (i == 0 || (plays[i].Kind, plays[i].Length, plays[i].Low) != (plays[i - 1].Kind, plays[i - 1].Length, plays[i - 1].Low))
                {
                    same++;
                }

                plays[i] = plays[i] with { Same = same };
            }

            return [.. plays];
        }
    }

    /// <summary>
    /// The variant's answers for the shapes of one search: what leads, what beats and what chops what. A shape is a play's kind,
    /// length and low value — the table int below its price —, and the rules read no more of a play (SamLocShapeTests), so one
    /// play of each shape stands for all of it and each pair is asked of the rules once, when the search first meets it.
    /// </summary>
    private sealed class ShapeTable
    {
        private const byte Unknown = 0;
        private const byte No = 1;
        private const byte Yes = 2;

        private readonly SamLocRules _rules;
        private readonly short[] _index = new short[ShapeMask + 1];
        private readonly List<Combination> _plays = [];
        private readonly List<bool> _leads = [];
        private byte[] _beats = [];
        private byte[] _chops = [];

        public ShapeTable(SamLocRules rules)
        {
            _rules = rules;
            Array.Fill(_index, (short)-1);
        }

        /// <summary>The number of the shape of <paramref name="play"/>, held as <paramref name="table"/>: a new one until <see cref="Seal"/>.</summary>
        public short Add(Combination play, int table)
        {
            ref var known = ref _index[table & ShapeMask];
            if (known < 0)
            {
                if (_beats.Length > 0)
                {
                    throw new InvalidOperationException("The search's shapes are all known before it searches.");
                }

                known = (short)_plays.Count;
                _plays.Add(play);
                _leads.Add(_rules.CanLead(play));
            }

            return known;
        }

        /// <summary>Every shape of the search is known: the answers between them may be asked.</summary>
        public void Seal()
        {
            _beats = new byte[Math.Max(1, _plays.Count * _plays.Count)];
            _chops = new byte[_beats.Length];
        }

        public bool Leads(short shape) => _leads[shape];

        public bool Beats(short shape, int table) => Ask(_beats, shape, table, chop: false);

        public bool Chops(short shape, int table) => Ask(_chops, shape, table, chop: true);

        private bool Ask(byte[] answers, short shape, int table, bool chop)
        {
            var onTable = _index[table & ShapeMask];
            if (onTable < 0)
            {
                throw new InvalidOperationException($"The table {table} is no shape of this search.");
            }

            ref var answer = ref answers[(shape * _plays.Count) + onTable];
            if (answer == Unknown)
            {
                var play = _plays[shape];
                answer = (chop ? _rules.IsChopOf(play, _plays[onTable]) : _rules.Beats(play, _plays[onTable])) ? Yes : No;
            }

            return answer == Yes;
        }
    }
}
