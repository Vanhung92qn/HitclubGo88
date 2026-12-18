using System.Buffers;
using System.Numerics;

namespace Games.TienLen;

/// <summary>
/// The search behind <see cref="SuperExpertBrain"/>: the round from now, every hand known, as a game of two sides — the bots
/// at the table (one seat alone where no person sits) against everybody else. Iterative deepening with alpha-beta and a
/// transposition table; a position the search does not look past is played out to the round's end by a fast copy of
/// <see cref="BaselineBrain"/> and paid in cards. A seat's cards are bits of a 13-bit mask, so a position costs no allocation.
/// It searches the rounds that end at the first seat out and are paid in cards (<see cref="CardCountPrices"/>), by the table's
/// own numbers, and a chain of chops paid as the table's rules pay it (<see cref="ChainedChopPayee"/>).
/// </summary>
/// <remarks>
/// <para>Everything here restates the rules for speed: which plays exist, what beats what, who acts next, what a chop and a
/// held card cost. SightSearchTests holds each of them to <see cref="Round"/> and <see cref="CardCountSettlement"/> on random
/// rounds of every set of rules it searches.</para>
/// <para>A chop moves money the moment it is made, as <see cref="TienLenSettlement.TransferInUnits"/> moves it: where a chain is
/// paid to its last chopper, the seat chopped hands on what the chain gave it before its own cards. The position's table
/// carries that, so two positions that differ in it are two positions.</para>
/// <para>Told to give the round (<see cref="RoundIntent.Give"/>), the bots still search, but a person's replies are not
/// searched: a person is expected to play as a player does (the fast baseline), and the bots look for what lets that person
/// win, then for what leaves them the smallest bills. The bots' own moves stay real ones: a bot that can go out does.</para>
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
    private const int Infinity = 30_000;
    private const int FirstTwoOrder = (Card.TwoRank - Card.LowestRank) * Card.SuitCount;
    private const int LeastSlots = 1 << 15;
    private const int MostSlots = 1 << 20;
    private const int LastDepth = 120;

    // Above this many plays of a hand a position forgets the rest: only a hand of many runs gets there.
    private const int MostAvailable = 96;
    private const int LeadWidth = 10;
    private const int FollowWidth = 6;
    private const int WiderFromDepth = 6;
    private const int Wider = 4;
    private const int WorstScore = 1_000_000;
    private const int MustTakeScore = -1_000_000;

    // A move no better than this far below the best of a round the bots cannot get what they want from still does: cards at the end.
    private const int LostAnywaySlack = 3;

    // A natural move of a round given away may leave the bots this many cards of bills over the cheapest line known, and no more: a
    // round is given softly (the owner 2026-10-31: "nhả nhẹ"), it is not thrown.
    private const int GiveSlack = 4;

    // What the best move of a decision gets of its positions; the rest is shared among the moves a person would make.
    private const int BestMoveShare = 2;
    private const int ExtremeBonus = 100_000;

    // A hand this long keeps its twos back (BaselineBrain.ShortHand); an opponent this short makes a seat that never played take anything.
    private const int ShortHand = 4;
    private const int NearlyOut = 3;

    // A play of a position's "table" int: its kind, its length, its top card, what it costs if chopped, and what its seat hands
    // on beyond that where a chain of chops is paid to its last chopper (0 elsewhere): the chain's earlier links.
    private const int LengthShift = 3;
    private const int TopShift = 7;
    private const int PriceShift = 13;
    private const int ChainShift = 19;
    private const int KindBits = 7;
    private const int LengthBits = 15;
    private const int TopBits = 63;
    private const int PriceBits = 63;
    private const int MostChain = (1 << (31 - ChainShift)) - 1;

    private readonly CardCountPrices _prices;
    private readonly bool _lastChopper;
    private readonly SeatTables[] _seats;
    private readonly int[] _hands;
    private readonly bool[] _side;
    private readonly bool _give;
    private readonly int _everyone;
    private readonly int _me;
    private readonly int _rootTable;
    private readonly int _rootLeader;
    private readonly int _rootPassed;

    private Slot[] _slots = [];
    private int _slotMask;
    private int _nodes;
    private int _limit;
    private bool _stopped;
    private bool _looked;

    /// <param name="rules">The rules of the table's round: what it charges and who is paid for a chain of chops.</param>
    public SightSearch(TableSight sight, RoundIntent intent, TienLenRules rules)
    {
        ArgumentNullException.ThrowIfNull(sight);
        ArgumentNullException.ThrowIfNull(rules);
        _prices = Searched(rules);
        _lastChopper = rules.ChainedChops == ChainedChopPayee.LastChopper;
        var count = sight.Seats.Length;
        if (count is < Deal.MinimumPlayers or > Deal.MaximumPlayers || (uint)sight.Me >= (uint)count)
        {
            throw new ArgumentException($"A table of {count} seats with seat {sight.Me} to act.", nameof(sight));
        }

        if (sight.OnTable is not null && sight.OnTableBy is null)
        {
            throw new ArgumentException("A play on the table has a seat that played it.", nameof(sight));
        }

        if (sight.OnTableChain is < 0 or > MostChain || (sight.OnTableChain > 0 && sight.OnTable is null))
        {
            throw new ArgumentException($"A chain of {sight.OnTableChain} units ends in a play on the table.", nameof(sight));
        }

        _seats = new SeatTables[count];
        _hands = new int[count];
        _side = new bool[count];
        _give = intent == RoundIntent.Give;
        _everyone = (1 << count) - 1;
        _me = sight.Me;
        var person = sight.Seats.Any(seat => seat.IsPerson);
        for (var at = 0; at < count; at++)
        {
            var seat = sight.Seats[at];
            _seats[at] = new SeatTables(seat.Hand, _prices);
            _hands[at] = (1 << seat.Hand.Count) - 1;

            // The bots play as one side where a person sits: the money between them stays the house's.
            _side[at] = person ? !seat.IsPerson : at == sight.Me;
            _rootPassed |= seat.HasPassed ? 1 << at : 0;
        }

        _rootLeader = sight.OnTableBy ?? -1;
        _rootTable = sight.OnTable is { } onTable ? TableOf(onTable, _prices) | ((_lastChopper ? sight.OnTableChain : 0) << ChainShift) : NoTable;
    }

    /// <summary>
    /// The rules' prices, for rules the search knows (<see cref="SuperExpertBrain.Plays"/>). Others are refused — the search
    /// would weigh them by rules that are not theirs.
    /// </summary>
    internal static CardCountPrices Searched(TienLenRules rules) =>
        SuperExpertBrain.Plays(rules)
            ? (CardCountPrices)rules.Prices
            : throw new ArgumentException("The search plays a round to its first seat out, paid in cards, where any play may lead.", nameof(rules));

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
            var (best, value) = Deepened(roots, budget / BestMoveShare);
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

                var (_, worth) = Deepened([move], each);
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

    /// <summary>What the end of a round pays the bots' side in cards, chops apart, for a test: the winner's hand is empty, the others' as they are.</summary>
    internal int EndValue(int winner, bool threeOfSpades) => End(winner, threeOfSpades);

    /// <summary>What the seat to act's move leaves, by the search's own rules, for a test: who acts next, whether the trick was cleared, what it is worth as a chop.</summary>
    internal (int Turn, bool Cleared, int Chop) After(Move move)
    {
        if (move.IsPass)
        {
            var (turn, table, _, _) = AfterPass(_me, _rootTable, _rootLeader, _rootPassed);
            return (turn, table == NoTable, 0);
        }

        var played = Array.Find(_seats[_me].Moves, candidate => _seats[_me].CardsOf(candidate.Mask) == move.Cards);
        return (Next(_me, _rootPassed), false, played.Bomb && _rootTable != NoTable ? ChopValue(_me, _rootLeader, _rootTable) : 0);
    }

    /// <summary>What a chop of <paramref name="chopped"/> costs by the search's own table, for a test.</summary>
    internal int PriceOfTable(Combination chopped) => PriceOf(TableOf(chopped, _prices));

    /// <summary>The plays this search finds for a seat, for a test: every play of the hand there is.</summary>
    internal IEnumerable<CardSet> PlaysOf(int seat) => _seats[seat].Moves.Select(move => _seats[seat].CardsOf(move.Mask));

    /// <summary>Whether the search's rule says <paramref name="play"/> of <paramref name="seat"/> may go on <paramref name="onTable"/>, for a test.</summary>
    internal bool SaysBeats(int seat, CardSet play, Combination onTable)
    {
        var tables = _seats[seat];
        var move = Array.Find(tables.Moves, candidate => tables.CardsOf(candidate.Mask) == play);
        return Beats(move, TableOf(onTable, _prices));
    }

    /// <summary>The fewest plays that empty a seat's whole hand, for a test.</summary>
    internal int TurnsOf(int seat) => _seats[seat].Turns[_hands[seat]];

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
            return Deepened(roots, budget).Best;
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

    /// <summary>The best of <paramref name="roots"/> over about <paramref name="budget"/> positions more, and what it comes to at the last depth weighed whole; null before any was.</summary>
    private (int Best, int? Value) Deepened(int[] roots, int budget)
    {
        _nodes = 0;
        _limit = budget;
        _stopped = false;
        var best = roots[0];
        int? worth = null;
        for (var depth = 2; depth <= LastDepth; depth += 2)
        {
            _looked = false;
            var alpha = -Infinity;
            var found = NoMove;
            foreach (var root in roots)
            {
                var value = Step(root, depth - 1, alpha, Infinity, _me, _rootTable, _rootLeader, _rootPassed);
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
                roots[Array.IndexOf(roots, best)] = roots[0];
                roots[0] = best;
                worth = alpha;
            }

            if (_stopped || !_looked)
            {
                break;
            }
        }

        return (best, worth);
    }

    /// <summary>Every move of the seat to act that is worth weighing, the one a player would make first: at least one.</summary>
    private int[] Roots()
    {
        var tables = _seats[_me];
        var hand = _hands[_me];
        var natural = _give ? GiveMove(_me, _rootTable) : PlayerMove(_me, _rootTable);

        // A bot that can go out goes out, whatever it was told: nobody passes with the round in hand.
        var roots = new List<int> { natural };
        var last = -1;
        for (var i = 0; i < tables.Moves.Length; i++)
        {
            var move = tables.Moves[i];
            if ((move.Mask & ~hand) != 0 || move.Same == last || (_rootTable != NoTable && !Beats(move, _rootTable)))
            {
                continue;
            }

            last = move.Same;
            if (move.Mask == hand)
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

    private const int ScorePerTurn = 100;

    private static int Score(SeatTables tables, in PlayMove move, int hand)
    {
        var score = (tables.Turns[hand & ~move.Mask] * ScorePerTurn) + (BitOperations.TrailingZeroCount(move.Mask) * 2) - move.Length;
        return move.Two || move.Bomb ? score + (3 * ScorePerTurn) : score;
    }

    private int Search(int depth, int alpha, int beta, int turn, int table, int leader, int passed)
    {
        if (++_nodes >= _limit)
        {
            _stopped = true;
            return 0;
        }

        if (_give && !_side[turn])
        {
            // A person, as a player plays: no branch to weigh.
            return Step(PlayerMove(turn, table), depth - 1, alpha, beta, turn, table, leader, passed);
        }

        if (depth <= 0)
        {
            _looked = true;
            return Rollout(turn, table, leader, passed);
        }

        var key = KeyOf(turn, table, leader, passed);
        ref var slot = ref _slots[(int)key & _slotMask];
        var hint = NoMove;
        if (slot.Key == key)
        {
            hint = slot.Move;
            if (slot.Depth >= depth)
            {
                if (slot.Bound == Bound.Exact
                    || (slot.Bound == Bound.AtLeast && slot.Value >= beta)
                    || (slot.Bound == Bound.AtMost && slot.Value <= alpha))
                {
                    return slot.Value;
                }
            }
        }

        Span<int> candidates = stackalloc int[LeadWidth + Wider + 3];
        var count = Candidates(turn, table, hint, depth, candidates);
        if (count == 1 && candidates[0] == Pass)
        {
            // Nothing beats the table: not a decision, and not worth a ply of the search's depth.
            return Step(Pass, depth, alpha, beta, turn, table, leader, passed);
        }

        var maximizing = _side[turn];
        var best = maximizing ? -Infinity : Infinity;
        var bestMove = candidates[0];
        var (low, high) = (alpha, beta);
        for (var i = 0; i < count; i++)
        {
            var value = Step(candidates[i], depth - 1, low, high, turn, table, leader, passed);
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
    private int Step(int move, int depth, int alpha, int beta, int turn, int table, int leader, int passed)
    {
        if (move == Pass)
        {
            var after = AfterPass(turn, table, leader, passed);
            return Search(depth, alpha, beta, after.Turn, after.Table, after.Leader, after.Passed);
        }

        var played = _seats[turn].Moves[move];
        var chop = played.Bomb && table != NoTable ? ChopValue(turn, leader, table) : 0;
        var hand = _hands[turn];
        var left = hand & ~played.Mask;
        if (left == 0)
        {
            _hands[turn] = 0;
            var end = End(turn, played.ThreeOfSpades) + chop;
            _hands[turn] = hand;
            return end;
        }

        _hands[turn] = left;
        var value = chop + Search(depth, alpha - chop, beta - chop, Next(turn, passed), TableAfter(played, table), turn, passed);
        _hands[turn] = hand;
        return value;
    }

    /// <summary>
    /// The moves of a position worth weighing, the likeliest first: the known best, what goes out, what chops, the plays that
    /// leave the fewest turns, the lowest and the highest of each shape (a high card keeps the lead) and, following, the pass.
    /// </summary>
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
            if ((move.Mask & ~hand) != 0 || move.Same == last || (table != NoTable && !Beats(move, table)))
            {
                continue;
            }

            last = move.Same;
            var score = move.Mask == hand ? MustTakeScore : i == hint ? MustTakeScore + 1 : Score(tables, move, hand);
            if (table != NoTable && move.Bomb)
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
        var pass = tables.Turns[hand] * ScorePerTurn;
        if (hint == Pass)
        {
            pass = MustTakeScore;
        }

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
    private int Rollout(int turn, int table, int leader, int passed)
    {
        Span<int> saved = stackalloc int[_hands.Length];
        _hands.CopyTo(saved);
        var total = 0;
        while (true)
        {
            var move = _give && _side[turn] ? GiveMove(turn, table) : PlayerMove(turn, table);
            if (move == Pass)
            {
                (turn, table, leader, passed) = AfterPass(turn, table, leader, passed);
                continue;
            }

            ref readonly var played = ref _seats[turn].Moves[move];
            if (played.Bomb && table != NoTable)
            {
                total += ChopValue(turn, leader, table);
            }

            _hands[turn] &= ~played.Mask;
            if (_hands[turn] == 0)
            {
                total += End(turn, played.ThreeOfSpades);
                break;
            }

            (table, leader, turn) = (TableAfter(played, table), turn, Next(turn, passed));
        }

        saved.CopyTo(_hands);
        return total;
    }

    /// <summary>The fast baseline (<see cref="BaselineBrain"/>, with the same tie-breaks): what a seat plays that goes by its own hand and the table's counts.</summary>
    private int PlayerMove(int turn, int table)
    {
        var tables = _seats[turn];
        var hand = _hands[turn];
        var turns = tables.Turns;
        var moves = tables.Moves;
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

        var held = BitOperations.PopCount((uint)hand);
        var keepTwos = held > ShortHand && (table == NoTable || TopOf(table) < FirstTwoOrder);
        var mayBeChopped = table != NoTable && PriceOf(table) > 0;
        var lead = table == NoTable;

        // The best of each kind of choice the baseline makes, in one pass over the hand's plays. A rank packs its tie-breaks
        // into one number, the most important highest: the fewest turns left, the lowest card, the most cards.
        int any = NoMove, wanted = NoMove, bomb = NoMove, strongest = NoMove, cheapest = NoMove, many = NoMove;
        int anyRank = int.MaxValue, wantedRank = int.MaxValue, manyRank = int.MaxValue, bombRank = int.MaxValue, cheapRank = int.MaxValue, strongTop = -1;
        for (var i = 0; i < moves.Length; i++)
        {
            ref readonly var move = ref moves[i];
            if ((move.Mask & ~hand) != 0 || (!lead && !Beats(move, table)))
            {
                continue;
            }

            if (move.Mask == hand)
            {
                return i;
            }

            var after = turns[hand & ~move.Mask];
            var shortness = Deal.HandSize + 2 - move.Length;
            var byTop = (move.Top << 4) | shortness;
            var rank = (after << 10) | byTop;
            if (byTop < cheapRank)
            {
                (cheapest, cheapRank) = (i, byTop);
            }

            if (move.Top > strongTop)
            {
                (strongest, strongTop) = (i, move.Top);
            }

            if (move.Bomb && byTop < bombRank)
            {
                (bomb, bombRank) = (i, byTop);
            }

            if (rank < anyRank)
            {
                (any, anyRank) = (i, rank);
            }

            if (move.Length > 1 && rank < manyRank)
            {
                (many, manyRank) = (i, rank);
            }

            if (lead ? !move.Bomb && !move.Two : !keepTwos || !move.Two)
            {
                var low = lead ? BitOperations.TrailingZeroCount(move.Mask) : move.Top;
                var wantedBy = (after << 16) | (low << 10) | (shortness << 6) | move.Top;
                if (wantedBy < wantedRank)
                {
                    (wanted, wantedRank) = (i, wantedBy);
                }
            }
        }

        if (lead)
        {
            return danger ? (many != NoMove ? many : strongest) : wanted != NoMove ? wanted : any;
        }

        if (mayBeChopped && bomb != NoMove)
        {
            return bomb;
        }

        if (any == NoMove)
        {
            return Pass;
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
                    if (moves[i].Mask == hand)
                    {
                        return i;
                    }

                    if (moves[i].Length == 1 && (lowest == NoMove || moves[i].Top < moves[lowest].Top))
                    {
                        lowest = i;
                    }
                }
            }

            return lowest;
        }

        for (var i = 0; i < moves.Length; i++)
        {
            if (moves[i].Mask == hand && Beats(moves[i], table))
            {
                return i;
            }
        }

        return Pass;
    }

    // A pass: the seat is out of the trick; when nobody is left but the seat that played last, the table clears and that seat leads.
    private (int Turn, int Table, int Leader, int Passed) AfterPass(int turn, int table, int leader, int passed)
    {
        var nowPassed = passed | (1 << turn);
        return (nowPassed | (1 << leader)) == _everyone ? (leader, NoTable, -1, 0) : (Next(turn, nowPassed), table, leader, nowPassed);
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

    // What a chop of the table moves from the seat chopped to the chopper, for the bots' side: the table's price, and what its seat
    // was given by the chain before (0 where every chop is paid to its own chopper).
    private int ChopValue(int chopper, int chopped, int table)
    {
        if (_side[chopper] == _side[chopped])
        {
            return 0;
        }

        var units = PriceOf(table) + ChainOf(table);
        return _side[chopper] ? units : -units;
    }

    // The table a play leaves: the play, and where a chain is paid to its last chopper and the play chopped the table, what the
    // chain has given its seat — the table's price and its own chain.
    private int TableAfter(in PlayMove played, int table) =>
        _lastChopper && played.Bomb && table != NoTable ? played.Table | ((PriceOf(table) + ChainOf(table)) << ChainShift) : played.Table;

    /// <summary>The round is over, <paramref name="winner"/> out: what the end's bills come to for the bots' side.</summary>
    private int End(int winner, bool threeOfSpades)
    {
        var ours = 0;
        var theirs = 0;
        for (var seat = 0; seat < _hands.Length; seat++)
        {
            if (seat != winner)
            {
                var bill = _seats[seat].Bill(_hands[seat], threeOfSpades);
                if (_side[seat])
                {
                    ours += bill;
                }
                else
                {
                    theirs += bill;
                }
            }
        }

        if (_side[winner])
        {
            return _give ? theirs - GiveWorth : theirs;
        }

        return _give ? GiveWorth - ours : -ours;
    }

    private ulong KeyOf(int turn, int table, int leader, int passed)
    {
        ulong hands = 0;
        for (var seat = 0; seat < _hands.Length; seat++)
        {
            hands = (hands << Deal.HandSize) | (uint)_hands[seat];
        }

        var rest = ((ulong)(uint)table << 9) | ((ulong)(uint)(leader + 1) << 6) | ((ulong)(uint)passed << 2) | (uint)turn;
        return (hands * 0x9E3779B97F4A7C15UL) ^ (rest * 0xC2B2AE3D27D4EB4FUL) ^ (hands >> 29);
    }

    private static bool Beats(in PlayMove move, int table)
    {
        var kind = (CombinationKind)(table & KindBits);
        var top = TopOf(table);
        if (move.Kind == kind)
        {
            return move.Length == ((table >> LengthShift) & LengthBits) && move.Top > top;
        }

        var twos = top >= FirstTwoOrder && kind is CombinationKind.SingleCard or CombinationKind.Pair;
        return move.Kind switch
        {
            CombinationKind.ThreePairStraight => twos && kind == CombinationKind.SingleCard,
            CombinationKind.FourOfAKind => twos || kind == CombinationKind.ThreePairStraight,
            CombinationKind.FourPairStraight => twos || kind is CombinationKind.ThreePairStraight or CombinationKind.FourOfAKind,
            _ => false,
        };
    }

    private static int TopOf(int table) => (table >> TopShift) & TopBits;

    private static int PriceOf(int table) => (table >> PriceShift) & PriceBits;

    private static int ChainOf(int table) => table >> ChainShift;

    private static int TableOf(Combination play, CardCountPrices prices)
    {
        var price = play.CanBeChopped ? prices.ChopPriceInUnits(play) : 0;
        if (price > PriceBits)
        {
            throw new ArgumentOutOfRangeException(nameof(prices), price, $"A chop the search prices at {PriceBits} units at most.");
        }

        return (int)play.Kind | (play.Length << LengthShift) | (play.Top.Order << TopShift) | (price << PriceShift);
    }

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
    /// <param name="Same">Its top card's number among the hand's shapes: plays of one <paramref name="Same"/> come together, the one that keeps the higher cards first.</param>
    /// <param name="Table">The play as a position's table holds it.</param>
    private readonly record struct PlayMove(int Mask, CombinationKind Kind, byte Length, byte Top, bool Bomb, bool Two, bool ThreeOfSpades, short Same, int Table);

    /// <summary>What a search knows of one seat's hand: its plays, the turns each part of it needs, and what each part costs held at the end.</summary>
    private sealed class SeatTables
    {
        private readonly Card[] _cards;
        private readonly CardCountPrices _prices;
        private readonly short[] _penalties;

        public SeatTables(CardSet hand, CardCountPrices prices)
        {
            _cards = [.. hand];
            _prices = prices;
            Moves = MovesOf(_cards, prices);
            Turns = TurnsOf(_cards.Length, Moves);
            _penalties = new short[1 << _cards.Length];
            Array.Fill(_penalties, (short)-1);
        }

        public PlayMove[] Moves { get; }

        public sbyte[] Turns { get; }

        public CardSet CardsOf(int mask)
        {
            var cards = CardSet.Empty;
            for (var bits = (uint)mask; bits != 0; bits &= bits - 1)
            {
                cards = cards.Union(CardSet.Of(_cards[BitOperations.TrailingZeroCount(bits)]));
            }

            return cards;
        }

        /// <summary>What a loser holding <paramref name="mask"/> pays at the round's end, in cards (<see cref="CardCountSettlement"/>'s lines added up).</summary>
        public int Bill(int mask, bool threeOfSpades)
        {
            var count = BitOperations.PopCount((uint)mask);
            var line = count == Deal.HandSize ? _prices.NeverPlayed : count;
            return (threeOfSpades ? line * 2 : line) + Penalty(mask);
        }

        private int Penalty(int mask)
        {
            var known = _penalties[mask];
            if (known >= 0)
            {
                return known;
            }

            var cards = CardsOf(mask);
            var penalty = _prices.UnitsOf(_prices.CostliestBombs(cards));
            foreach (var card in cards)
            {
                if (card.IsTwo)
                {
                    penalty += card.IsRed ? _prices.RedTwo : _prices.BlackTwo;
                }
            }

            _penalties[mask] = (short)penalty;
            return penalty;
        }

        private static sbyte[] TurnsOf(int cards, PlayMove[] moves)
        {
            var byWeakest = new List<int>[cards];
            for (var i = 0; i < cards; i++)
            {
                byWeakest[i] = [];
            }

            foreach (var move in moves)
            {
                byWeakest[BitOperations.TrailingZeroCount(move.Mask)].Add(move.Mask);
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

        // Every play of the hand there is, by shape and top card; among plays of one shape and top card, the one that uses the
        // weakest other cards comes first.
        private static PlayMove[] MovesOf(Card[] cards, CardCountPrices prices)
        {
            var masks = new List<int>();
            var byRank = new List<int>[Card.RankCount];
            for (var rank = 0; rank < byRank.Length; rank++)
            {
                byRank[rank] = [];
            }

            for (var i = 0; i < cards.Length; i++)
            {
                byRank[cards[i].Rank - Card.LowestRank].Add(i);
            }

            foreach (var ofRank in byRank)
            {
                for (var subset = 1; subset < 1 << ofRank.Count; subset++)
                {
                    var mask = 0;
                    for (var i = 0; i < ofRank.Count; i++)
                    {
                        mask |= (subset >> i & 1) << ofRank[i];
                    }

                    masks.Add(mask);
                }
            }

            var lastRun = Card.AceRank - Card.LowestRank;
            for (var low = 0; low <= lastRun; low++)
            {
                for (var high = low; high <= lastRun && byRank[high].Count > 0; high++)
                {
                    var ranks = high - low + 1;
                    if (ranks >= Combination.ShortestStraight)
                    {
                        Runs(byRank, high, low, 0, 1, masks);
                    }

                    if (ranks is 3 or 4)
                    {
                        Runs(byRank, high, low, 0, 2, masks);
                    }
                }
            }

            var plays = new List<PlayMove>(masks.Count);
            foreach (var mask in masks)
            {
                plays.Add(Made(cards, mask, prices));
            }

            plays.Sort((left, right) => (left.Kind, left.Length, left.Top, Others(left)).CompareTo((right.Kind, right.Length, right.Top, Others(right))));
            var same = (short)-1;
            for (var i = 0; i < plays.Count; i++)
            {
                if (i == 0 || (plays[i].Kind, plays[i].Length, plays[i].Top) != (plays[i - 1].Kind, plays[i - 1].Length, plays[i - 1].Top))
                {
                    same++;
                }

                plays[i] = plays[i] with { Same = same };
            }

            return [.. plays];
        }

        // What a play spends besides its top card: the less, the more it keeps.
        private static int Others(PlayMove play)
        {
            var others = 0;
            for (var bits = (uint)play.Mask & ~(1u << BitOperations.Log2((uint)play.Mask)); bits != 0; bits &= bits - 1)
            {
                others += BitOperations.TrailingZeroCount(bits);
            }

            return others;
        }

        private static void Runs(List<int>[] byRank, int high, int rank, int mask, int each, List<int> into)
        {
            if (rank > high)
            {
                into.Add(mask);
                return;
            }

            var cards = byRank[rank];
            if (each == 1)
            {
                foreach (var card in cards)
                {
                    Runs(byRank, high, rank + 1, mask | (1 << card), each, into);
                }

                return;
            }

            for (var first = 0; first < cards.Count; first++)
            {
                for (var second = first + 1; second < cards.Count; second++)
                {
                    Runs(byRank, high, rank + 1, mask | (1 << cards[first]) | (1 << cards[second]), each, into);
                }
            }
        }

        private static PlayMove Made(Card[] cards, int mask, CardCountPrices prices)
        {
            var set = CardSet.Empty;
            for (var bits = (uint)mask; bits != 0; bits &= bits - 1)
            {
                set = set.Union(CardSet.Of(cards[BitOperations.TrailingZeroCount(bits)]));
            }

            var play = Combination.Classify(set) ?? throw new InvalidOperationException($"{set} is no play.");
            return new PlayMove(
                mask,
                play.Kind,
                (byte)play.Length,
                (byte)play.Top.Order,
                play.IsBomb,
                set.HighestRank == Card.TwoRank,
                play.Kind == CombinationKind.SingleCard && play.Top == Card.ThreeOfSpades,
                0,
                TableOf(play, prices));
        }
    }
}
