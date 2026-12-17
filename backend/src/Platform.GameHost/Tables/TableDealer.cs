using System.Collections.Immutable;
using Microsoft.Extensions.Logging.Abstractions;

namespace Platform.GameHost.Tables;

/// <summary>Which lever steered a deal: the admin's two (docs/THIET-KE-CAN-THIEP-GAME-BAI.md §4), or a bot's recovery.</summary>
internal enum DealLever
{
    /// <summary>The game's standing bias: the seats' labels ranked TEST, BOT, everybody else.</summary>
    Bias = 1,

    /// <summary>A one-round set hand for one player.</summary>
    SetHand = 2,

    /// <summary>A bot recovering from its business-day loss (docs/THIET-KE-BOT-GAME-BAI.md §12).</summary>
    Recovery = 3,

    /// <summary>A round the bots give to the people at the table: the people's cards the strongest of it, and the bots told (§4.9, part F).</summary>
    Give = 4,

    /// <summary>A round the bots play to win: the strongest cards of the table a bot's (§4.9, part F).</summary>
    Win = 5,
}

/// <summary>How a game recovers its bots (<c>game.card_bot_settings.recovery_mode</c>, V094): 0 is off and never reaches a deal.</summary>
internal enum RecoveryMode
{
    /// <summary>The bias: the recovering bot's cards the strongest of the table, a deal like any other — it still has to play them.</summary>
    Light = 1,

    /// <summary>The strongest of many deals for the recovering bot, as a set hand for the strongest would choose.</summary>
    Strong = 2,
}

/// <summary>The recovering bots of one deal.</summary>
/// <param name="Seats">Their indexes in the deal's request, the deepest loss of the day first; never every seat of the deal.</param>
internal sealed record DealRecovery(RecoveryMode Mode, ImmutableArray<int> Seats);

/// <summary>What a one-round set hand asks for its player's seat.</summary>
internal enum SetHandKind
{
    /// <summary>The strongest cards of the candidates, the strongest of the table if one is.</summary>
    Strongest = 1,

    /// <summary>The weakest cards of the candidates, the weakest of the table if one is.</summary>
    Weakest = 2,

    /// <summary>A named hand of the game (<see cref="ISteerableDeal.NamedHands"/>).</summary>
    Named = 3,
}

/// <summary>A one-round set hand waiting for its player's next deal at its game.</summary>
/// <param name="Id">Its row (<c>game.card_deal_override</c>).</param>
/// <param name="Named">The named hand when <paramref name="Kind"/> is <see cref="SetHandKind.Named"/>; null otherwise.</param>
internal sealed record SetHand(long Id, long PlayerId, SetHandKind Kind, string? Named);

/// <summary>What the levers say of one deal, as the host last read them.</summary>
/// <param name="BiasPercent">The game's bias, 0 to 100: the share of its deals steered by the seats' ranks.</param>
/// <param name="Ranks">The rank of each seat of the request, in its order: 3 TEST, 2 BOT, 0 everybody else.</param>
/// <param name="SetHand">The oldest set hand waiting for a player of the deal at this game, if one does.</param>
/// <param name="Recovery">The deal's recovering bots, when no set hand steers it and some are.</param>
/// <param name="Give">What the deal may give the people at the table, when no set hand and no recovery steers it.</param>
internal sealed record DealSteer(int BiasPercent, ImmutableArray<int> Ranks, SetHand? SetHand, DealRecovery? Recovery = null, DealGive? Give = null);

/// <summary>A share of a game's deals its bots give away (docs/THIET-KE-BOT-GAME-BAI.md §4.9, part F).</summary>
/// <param name="Percent">The admin's share of the game's deals, 1 to 100.</param>
/// <param name="Auto">The share follows the people's business day (<see cref="GiveShare"/>).</param>
/// <param name="Net">The people's net for the business day, in coins.</param>
/// <param name="LostInARow">The most rounds any of them has lost running, up to now.</param>
/// <param name="People">The indexes in the deal's request of the seats that are people: at least one, never every seat.</param>
/// <param name="WinDeals">In a round not given away, the strongest cards of the table go to a bot.</param>
internal sealed record DealGive(int Percent, bool Auto, long Net, int LostInARow, ImmutableArray<int> People, bool WinDeals = false);

/// <summary>A deal the levers steered, as it is written down (<c>game.card_deal_rigging</c>).</summary>
/// <param name="SetHand">The set hand it applied; null for the bias and for a recovery.</param>
/// <param name="Goal"><c>bias</c>, <c>strongest</c>, <c>weakest</c>, <c>named:&lt;hand&gt;</c>, <c>recover:light</c>, <c>recover:strong</c>, <c>give</c> or <c>win</c>.</param>
/// <param name="Candidates">How many deals were drawn to choose this one.</param>
/// <param name="Reached">The goal was met: every pair of ranks the right way round; the player's seat the strongest or the weakest of the table; the named hand dealt.</param>
internal sealed record DealSteered(
    long RoundId, int GameId, DealLever Lever, SetHand? SetHand, string Goal, int Candidates, bool Reached, ImmutableArray<SteeredSeat> Seats);

/// <summary>One seat of a steered deal: who, at which rank, and how strong the cards it was dealt are.</summary>
internal readonly record struct SteeredSeat(int Seat, long PlayerId, int Rank, long Strength);

/// <summary>
/// The levers as the HOST keeps them (<see cref="DealLevers"/>): read for a deal without waiting, told of a steered deal
/// without waiting. A table waits for its own round's money and for nothing else.
/// </summary>
internal interface IDealLevers
{
    /// <summary>What the levers say of a deal of <paramref name="gameId"/> to <paramref name="seats"/>: null when nothing would steer it. Any thread; never waits.</summary>
    DealSteer? SteerFor(int gameId, ImmutableArray<DealtSeat> seats);

    /// <summary>A deal was steered: written down in the background, its set hand never offered again. Any thread; never waits, never throws.</summary>
    void Steered(DealSteered steered);

    /// <summary>What keeps the levers fresh and writes the steered deals down, until the host ends. A loop of the host's, supervised.</summary>
    Task RunAsync(CancellationToken stop);
}

/// <summary>
/// THE DEAL OF A ROUND, as the admin's levers have it (docs/THIET-KE-CAN-THIEP-GAME-BAI.md): a game the levers cannot
/// steer, or a deal no lever steers, is the game's own <see cref="ITableGame.Deal"/>, untouched. Otherwise the game draws
/// several deals (<see cref="ISteerableDeal.Draw"/>), each from the table's cryptographic source, and ONE is played —
/// the set hand first, then a bot's recovery (docs/THIET-KE-BOT-GAME-BAI.md §12.2), then the bias (§4.3); the others are
/// dropped, and nobody ever hears of them.
/// </summary>
/// <remarks>
/// <para><b>No money is touched.</b> The hold has committed before; the round chosen is settled as any round is.</para>
/// <para><b>A lever is no brake.</b> Steering that throws deals the round the plain way, and says so: a table closed for
/// the admin's convenience would be the fault, not the deal.</para>
/// </remarks>
internal sealed class TableDealer(IDealLevers levers, ILogger logger)
{
    /// <summary>The bias draws up to this many deals and plays the first that orders the seats as their ranks do.</summary>
    public const int BiasCandidates = 64;

    /// <summary>The strongest or the weakest of this many deals for a set hand.</summary>
    public const int SetHandCandidates = 200;

    /// <summary>
    /// A named hand is looked for among this many deals; none of them has it: the strongest of the first <see cref="SetHandCandidates"/>.
    /// A hand the game builds (<see cref="ISteerableDeal.DrawHolding"/>) is not looked for: <see cref="SetHandCandidates"/> built deals at most.
    /// </summary>
    public const int NamedCandidates = 20_000;

    private const int Percent = 100;

    /// <summary>A dealer no lever reaches: every deal is the game's own. What a table is given when its host gives it none.</summary>
    public static TableDealer Plain { get; } = new(new NoLevers(), NullLogger.Instance);

    public Task RunAsync(CancellationToken stop) => levers.RunAsync(stop);

    /// <summary>The round of <paramref name="request"/>: called where the table would call <see cref="ITableGame.Deal"/>, once the hold has committed.</summary>
    public ITableRound Deal(ITableGame game, long tableId, long roundId, DealRequest request, IRandomSource random) =>
        Deal(game, tableId, roundId, request, random, out _);

    /// <summary>The round of <paramref name="request"/>, and whether it was drawn as one the bots give to the people at the table (<paramref name="give"/>).</summary>
    public ITableRound Deal(ITableGame game, long tableId, long roundId, DealRequest request, IRandomSource random, out bool give)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(random);
        give = false;
        if (game is not ISteerableDeal steerable || levers.SteerFor(game.GameId, request.Seats) is not { } steer)
        {
            return game.Deal(request, random);
        }

        try
        {
            if (Choose(steerable, request, random, steer) is not { } steered)
            {
                return game.Deal(request, random);
            }

            var round = steerable.Round(request, steered.Chosen.Drawn);
            give = steered.Lever == DealLever.Give;
            var told = new DealSteered(
                roundId, game.GameId, steered.Lever, steered.SetHand, steered.Goal, steered.Chosen.Candidates, steered.Chosen.Reached,
                [.. request.Seats.Select((dealt, at) => new SteeredSeat(dealt.Seat, dealt.PlayerId, steer.Ranks[at], steered.Chosen.Strengths[at]))]);
            levers.Steered(told);
            Say(() => TableLog.DealSteered(logger, tableId, roundId, steered.Goal, steered.Chosen.Candidates, steered.Chosen.Reached));
            return round;
        }
        catch (Exception fault) when (fault is not OperationCanceledException)
        {
            Say(() => TableLog.DealNotSteered(logger, tableId, roundId, TableLog.Describe(fault)));
            return game.Deal(request, random);
        }
    }

    /// <summary>The lever that steers this deal and the deal it chose; null when none does (a bias not drawn this time, or seats of one rank).</summary>
    /// <remarks>A recovery steers every deal of its bots, not a share of them: "light" only puts their cards on top of the table's.</remarks>
    private static Steered? Choose(ISteerableDeal game, DealRequest request, IRandomSource random, DealSteer steer)
    {
        if (steer.Ranks.Length != request.Seats.Length)
        {
            throw new InvalidOperationException("The levers ranked other seats than the deal's.");
        }

        if (steer.SetHand is { } setHand)
        {
            var target = request.Seats.IndexOf(request.Seats.First(dealt => dealt.PlayerId == setHand.PlayerId));
            var (goal, chosen) = setHand.Kind switch
            {
                SetHandKind.Strongest => ("strongest", DealChoice.Strongest(game, request, random, target, SetHandCandidates)),
                SetHandKind.Weakest => ("weakest", DealChoice.Weakest(game, request, random, target, SetHandCandidates)),
                SetHandKind.Named when setHand.Named is { } named && game.NamedHands.Contains(named) =>
                    ($"named:{named}", DealChoice.Named(game, request, random, target, named, NamedCandidates, SetHandCandidates)),
                _ => throw new InvalidOperationException("A set hand names a hand its game does not know."),
            };
            return new Steered(DealLever.SetHand, setHand, goal, chosen);
        }

        if (steer.Recovery is { } recovery)
        {
            return recovery.Mode switch
            {
                RecoveryMode.Light => new Steered(
                    DealLever.Recovery, null, "recover:light",
                    DealChoice.Biased(game, request, random, [.. request.Seats.Select((_, at) => recovery.Seats.Contains(at) ? 1 : 0)], BiasCandidates)),
                RecoveryMode.Strong => new Steered(
                    DealLever.Recovery, null, "recover:strong", DealChoice.Strongest(game, request, random, recovery.Seats[0], SetHandCandidates)),
                _ => throw new InvalidOperationException("A recovery of a mode this host does not know."),
            };
        }

        // A round the bots give away, drawn as auto-lose is drawn: the people's cards the strongest of the table, a deal like
        // any other, so that what they win they seem to win by their cards.
        if (steer.Give is { } give && random.NextBelow(Percent) < GiveShare.PercentOf(give, request.Stake))
        {
            return new Steered(
                DealLever.Give, null, "give",
                DealChoice.Biased(game, request, random, [.. request.Seats.Select((_, at) => give.People.Contains(at) ? 1 : 0)], BiasCandidates));
        }

        // The bias, drawn as auto-lose is drawn: a share of the game's deals, each decided by the table's cryptographic source.
        if (steer.BiasPercent > 0 && steer.Ranks.Distinct().Count() >= 2 && random.NextBelow(Percent) < steer.BiasPercent)
        {
            return new Steered(DealLever.Bias, null, "bias", DealChoice.Biased(game, request, random, steer.Ranks, BiasCandidates));
        }

        // A round the bots play to win: whatever else the deal is, the best hand at the table is not a person's.
        if (steer.Give is { WinDeals: true } win)
        {
            return new Steered(DealLever.Win, null, "win", DealChoice.TopNotAmong(game, request, random, win.People, BiasCandidates));
        }

        return null;
    }

    // What a dealer writes cannot end the table's turn: its state is already what it must be.
    private static void Say(Action say)
    {
        try
        {
            say();
        }
        catch (Exception)
        {
            // Nothing to do, and nobody to tell.
        }
    }

    private sealed record Steered(DealLever Lever, SetHand? SetHand, string Goal, DealChoice.Chosen Chosen);

    /// <summary>No lever, ever: what <see cref="Plain"/> asks. Its loop only waits for the host's end.</summary>
    private sealed class NoLevers : IDealLevers
    {
        public DealSteer? SteerFor(int gameId, ImmutableArray<DealtSeat> seats) => null;

        public void Steered(DealSteered steered)
        {
        }

        public async Task RunAsync(CancellationToken stop)
        {
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, stop);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                // The host ended.
            }
        }
    }
}

/// <summary>
/// Which of several drawn deals a lever plays: pure, given the game and the table's source. Every strength is the game's
/// own (<see cref="ISteerableDeal.Strength"/>); a seat is named by its index in the request.
/// </summary>
internal static class DealChoice
{
    /// <summary>A deal chosen, how many were drawn for it, whether it met its goal, and every seat's strength in it (the request's order).</summary>
    public sealed record Chosen(object Drawn, int Candidates, bool Reached, ImmutableArray<long> Strengths);

    /// <summary>
    /// THE BIAS: the FIRST deal whose strengths order every two seats of different ranks as their ranks do — a deal like
    /// any other, only the right way round. When none of <paramref name="candidates"/> does, the one with the most pairs
    /// the right way round (the first among equals).
    /// </summary>
    public static Chosen Biased(ISteerableDeal game, DealRequest request, IRandomSource random, ImmutableArray<int> ranks, int candidates)
    {
        var seats = request.Seats;
        var pairs = 0;
        for (var i = 0; i < seats.Length; i++)
        {
            for (var j = i + 1; j < seats.Length; j++)
            {
                pairs += ranks[i] != ranks[j] ? 1 : 0;
            }
        }

        Chosen? best = null;
        var bestScore = int.MinValue;
        for (var drawn = 1; drawn <= candidates; drawn++)
        {
            var deal = game.Draw(request, random);
            var strengths = StrengthsOf(game, deal, seats);
            var score = 0;
            for (var i = 0; i < seats.Length; i++)
            {
                for (var j = i + 1; j < seats.Length; j++)
                {
                    if (ranks[i] != ranks[j])
                    {
                        score += Math.Sign(strengths[i].CompareTo(strengths[j])) * Math.Sign(ranks[i].CompareTo(ranks[j]));
                    }
                }
            }

            if (score > bestScore)
            {
                bestScore = score;
                best = new Chosen(deal, drawn, score == pairs, strengths);
                if (score == pairs)
                {
                    return best;
                }
            }
        }

        return best is null ? throw new ArgumentOutOfRangeException(nameof(candidates), candidates, "No deal was drawn.") : best with { Candidates = candidates };
    }

    /// <summary>
    /// THE FIRST deal whose strongest hand is not at any of <paramref name="seats"/> — a deal like any other, its top cards only
    /// elsewhere; those seats are dealt as they would be, but for the best hand of a table. When none of <paramref name="candidates"/>
    /// is, the first one drawn (not reached).
    /// </summary>
    public static Chosen TopNotAmong(ISteerableDeal game, DealRequest request, IRandomSource random, ImmutableArray<int> seats, int candidates)
    {
        Chosen? first = null;
        for (var drawn = 1; drawn <= candidates; drawn++)
        {
            var deal = game.Draw(request, random);
            var strengths = StrengthsOf(game, deal, request.Seats);
            var top = 0;
            for (var at = 1; at < strengths.Length; at++)
            {
                top = strengths[at] > strengths[top] ? at : top;
            }

            if (!seats.Contains(top))
            {
                return new Chosen(deal, drawn, Reached: true, strengths);
            }

            first ??= new Chosen(deal, drawn, Reached: false, strengths);
        }

        return first is null ? throw new ArgumentOutOfRangeException(nameof(candidates), candidates, "No deal was drawn.") : first with { Candidates = candidates };
    }

    /// <summary>The deal of <paramref name="candidates"/> in which the seat at <paramref name="target"/> is strongest: the strongest of the table first, then the strongest.</summary>
    public static Chosen Strongest(ISteerableDeal game, DealRequest request, IRandomSource random, int target, int candidates)
    {
        var strongest = new Extreme(game, request, target, strongest: true);
        for (var drawn = 0; drawn < candidates; drawn++)
        {
            strongest.Offer(game.Draw(request, random));
        }

        return strongest.Best(candidates);
    }

    /// <summary>The deal of <paramref name="candidates"/> in which the seat at <paramref name="target"/> is weakest: the weakest of the table first, then the weakest.</summary>
    public static Chosen Weakest(ISteerableDeal game, DealRequest request, IRandomSource random, int target, int candidates)
    {
        var weakest = new Extreme(game, request, target, strongest: false);
        for (var drawn = 0; drawn < candidates; drawn++)
        {
            weakest.Offer(game.Draw(request, random));
        }

        return weakest.Best(candidates);
    }

    /// <summary>
    /// The first deal of <paramref name="candidates"/> that gives the seat at <paramref name="target"/> the named hand and
    /// leaves it the strongest of the table; else the first that gives it the hand at all; else — the hand was never
    /// dealt — the strongest for that seat among the first <paramref name="fallback"/> (not reached). A hand the game BUILDS
    /// (<see cref="ISteerableDeal.DrawHolding"/>) is not looked for: <see cref="Built"/>.
    /// </summary>
    public static Chosen Named(ISteerableDeal game, DealRequest request, IRandomSource random, int target, string named, int candidates, int fallback)
    {
        var seat = request.Seats[target].Seat;
        if (game.DrawHolding(request, random, seat, named) is { } built)
        {
            return Built(game, request, random, target, named, built, fallback);
        }

        var strongest = new Extreme(game, request, target, strongest: true);
        Chosen? found = null;
        for (var drawn = 1; drawn <= candidates; drawn++)
        {
            var deal = game.Draw(request, random);
            if (drawn <= fallback)
            {
                strongest.Offer(deal);
            }

            if (!game.Holds(deal, seat, named))
            {
                continue;
            }

            var strengths = StrengthsOf(game, deal, request.Seats);
            if (IsAlone(strengths, target, strongest: true))
            {
                return new Chosen(deal, drawn, Reached: true, strengths);
            }

            found ??= new Chosen(deal, drawn, Reached: true, strengths);
        }

        return found is not null ? found with { Candidates = candidates } : strongest.Best(candidates) with { Reached = false };
    }

    /// <summary>
    /// A named hand the game builds, <paramref name="first"/> the first deal it built: the first of <paramref name="candidates"/>
    /// built deals that leaves the seat at <paramref name="target"/> the strongest of the table, else the first built — as
    /// <see cref="Named"/> chooses among the deals that hold the hand. A built deal that does not hold it is the game's fault:
    /// it throws, and the round is dealt the plain way (a lever is no brake).
    /// </summary>
    private static Chosen Built(ISteerableDeal game, DealRequest request, IRandomSource random, int target, string named, object first, int candidates)
    {
        var seat = request.Seats[target].Seat;
        var deal = first;
        Chosen? found = null;
        for (var drawn = 1; ; drawn++)
        {
            if (!game.Holds(deal, seat, named))
            {
                throw new InvalidOperationException($"A deal built to hold {named} does not hold it.");
            }

            var strengths = StrengthsOf(game, deal, request.Seats);
            if (IsAlone(strengths, target, strongest: true))
            {
                return new Chosen(deal, drawn, Reached: true, strengths);
            }

            found ??= new Chosen(deal, drawn, Reached: true, strengths);
            if (drawn >= candidates)
            {
                return found with { Candidates = candidates };
            }

            deal = game.DrawHolding(request, random, seat, named) ?? throw new InvalidOperationException($"A game built {named} once, then not.");
        }
    }

    private static ImmutableArray<long> StrengthsOf(ISteerableDeal game, object deal, ImmutableArray<DealtSeat> seats)
    {
        var strengths = ImmutableArray.CreateBuilder<long>(seats.Length);
        foreach (var dealt in seats)
        {
            strengths.Add(game.Strength(deal, dealt.Seat));
        }

        return strengths.MoveToImmutable();
    }

    // The seat at target is strictly above (or below) every other seat.
    private static bool IsAlone(ImmutableArray<long> strengths, int target, bool strongest)
    {
        for (var i = 0; i < strengths.Length; i++)
        {
            if (i != target && (strongest ? strengths[i] >= strengths[target] : strengths[i] <= strengths[target]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The deal offered so far in which one seat is strongest (or weakest): alone at that end of the table first, then by
    /// its own strength. The other seats are judged only for a deal that could still win — the target's cost is paid for
    /// every deal, theirs for few.
    /// </summary>
    private sealed class Extreme(ISteerableDeal game, DealRequest request, int target, bool strongest)
    {
        private readonly int _seat = request.Seats[target].Seat;
        private Chosen? _best;
        private bool _bestAlone;
        private long _bestOwn;
        private int _offered;

        public void Offer(object deal)
        {
            _offered++;
            var own = game.Strength(deal, _seat);
            var better = strongest ? own > _bestOwn : own < _bestOwn;
            if (_best is not null && _bestAlone && !better)
            {
                // Alone at its end with an own strength at least as good: no deal of the same own strength beats it.
                return;
            }

            var strengths = StrengthsOf(game, deal, request.Seats);
            var alone = IsAlone(strengths, target, strongest);
            if (_best is null || (alone && !_bestAlone) || (alone == _bestAlone && better))
            {
                _best = new Chosen(deal, _offered, alone, strengths);
                _bestAlone = alone;
                _bestOwn = own;
            }
        }

        public Chosen Best(int candidates) =>
            _best is null ? throw new InvalidOperationException("No deal was offered.") : _best with { Candidates = candidates };
    }
}
