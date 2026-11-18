using Games.Volta;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.Volta;

/// <summary>One chip a guest is shown putting down: a side, an amount, when after betting opened — never a bet, a row or a ledger entry.</summary>
internal readonly record struct VoltaGuestBet(long PlayerId, VoltaGate Side, long Amount, TimeSpan At);

/// <summary>A round of the virtual table: its guests' chips over its betting <paramref name="Window"/>.</summary>
internal sealed record VoltaVirtualRound(long SessionId, TimeSpan Window, IReadOnlyList<VoltaGuestBet> Bets)
{
    /// <summary>The guests' money and how many have put any down, on each side, <paramref name="elapsed"/> into the betting.</summary>
    public VoltaSideTotals ShownAt(TimeSpan elapsed)
    {
        long home = 0;
        long away = 0;
        var homeUsers = new HashSet<long>();
        var awayUsers = new HashSet<long>();
        foreach (var bet in Bets)
        {
            if (bet.At > elapsed)
            {
                continue;
            }

            if (bet.Side == VoltaGate.Home)
            {
                home += bet.Amount;
                homeUsers.Add(bet.PlayerId);
            }
            else
            {
                away += bet.Amount;
                awayUsers.Add(bet.PlayerId);
            }
        }

        return new VoltaSideTotals(home, away, homeUsers.Count, awayUsers.Count);
    }
}

/// <summary>
/// Draws a round of a Volta page's virtual table (docs/THIET-KE-VOLTA.md §B.5.9; owner 2026-11-13 for the live pages: our players and the
/// lane's virtual bots, never the provider's numbers). Pure: the same match and guests give the same round on every host — its draws are seeded
/// by the match's number (<see cref="Random"/>: no money depends on them). It takes the match's number and the names, never the result. A guest
/// bets one side (the two exclude each other), with the page's chips (r006/VoltaPopup.ts:44) clicked once to thrice. Every chip is down by
/// <see cref="LastShare"/> of the betting time: none is ever shown after our close.
/// </summary>
internal static class VoltaVirtualPlan
{
    /// <summary>How many of a page's guests bet in a round, per cent (Q-V9's proposal: most of those standing there).</summary>
    public const int BetChance = 80;

    /// <summary>The share of the betting time every chip is down by.</summary>
    public const double LastShare = 0.9;

    private const ulong BetSalt = 0x0313_7017_A000_0001UL;

    // The page's chips by how often a guest stakes them: a proposal (the provider's room was never measured on this) — small chips mostly,
    // the 5 and 20 million now and then.
    private static readonly (long Chip, int Weight)[] Chips =
        [(1_000, 60), (10_000, 300), (50_000, 280), (100_000, 200), (500_000, 120), (5_000_000, 15), (20_000_000, 2)];

    // How many times the chip is clicked.
    private static readonly (int Clicks, int Weight)[] Clicks = [(1, 60), (2, 25), (3, 15)];

    /// <summary>The chips of match <paramref name="sessionId"/> of game <paramref name="gameId"/> over our betting <paramref name="window"/>, in the order they are put down.</summary>
    /// <param name="betChance">How often a guest bets: the bot settings' share when given (docs/THIET-KE-QUAN-LY-BOT.md §3.3), else <see cref="BetChance"/>.</param>
    public static VoltaVirtualRound ForRound(short gameId, long sessionId, TimeSpan window, IReadOnlyList<VoltaGuest> guests, int betChance = BetChance)
    {
        ArgumentNullException.ThrowIfNull(guests);
        var bets = new List<VoltaGuestBet>();
        if (window <= TimeSpan.Zero)
        {
            return new VoltaVirtualRound(sessionId, window, bets);
        }

        foreach (var guest in guests)
        {
            var random = new Random(Seed(gameId, sessionId, guest.PlayerId));
            if (random.Next(100) >= betChance)
            {
                continue;
            }

            var side = random.Next(2) == 0 ? VoltaGate.Home : VoltaGate.Away;
            var at = TimeSpan.FromTicks((long)(window.Ticks * LastShare * Math.Pow(random.NextDouble(), 0.6)));
            bets.Add(new VoltaGuestBet(guest.PlayerId, side, Pick(Chips, random) * Pick(Clicks, random), at));
        }

        return new VoltaVirtualRound(sessionId, window, [.. bets.OrderBy(bet => bet.At).ThenBy(bet => bet.PlayerId)]);
    }

    private static T Pick<T>((T Value, int Weight)[] table, Random random)
    {
        var roll = random.Next(table.Sum(entry => entry.Weight));
        foreach (var (value, weight) in table)
        {
            if (roll < weight)
            {
                return value;
            }

            roll -= weight;
        }

        throw new InvalidOperationException("A weight table adds up to more than its weights.");
    }

    private static int Seed(short gameId, long sessionId, long playerId) =>
        (int)(BotPresence.Mix(BotPresence.Mix(BotPresence.Mix((ulong)sessionId ^ BetSalt) ^ (ulong)gameId) ^ (ulong)playerId) & int.MaxValue);
}

/// <summary>
/// The Volta pages' virtual table on this host: the plan of each version's newest round, drawn once and shared by every page. Off ⇒ nothing.
/// Display only: no bet, no row, no ledger entry, no wallet.
/// </summary>
internal sealed class VoltaVirtualTable(VoltaCrowd crowd, IBotKnobs? knobs = null)
{
    private readonly Lock _lock = new();
    private readonly Dictionary<short, (long RoundId, VoltaVirtualRound Plan)> _plans = [];

    /// <summary>The guests' money and people on each side of <paramref name="round"/> as shown at <paramref name="now"/>; none while off.</summary>
    public VoltaSideTotals TotalsOf(short gameId, LiveBetRoundRecord? round, DateTimeOffset now)
    {
        if (round is null || PlanOf(gameId, round) is not { } plan)
        {
            return VoltaSideTotals.None;
        }

        return plan.ShownAt(round.Status == LiveBetRoundStatus.Open ? now - round.OpensAt : plan.Window);
    }

    /// <summary>The plan of <paramref name="round"/>, the one every page is shown and the guests' chat speaks of; none while off.</summary>
    public VoltaVirtualRound? PlanOf(short gameId, LiveBetRoundRecord round)
    {
        ArgumentNullException.ThrowIfNull(round);
        // Nothing while the bot settings hide the game's bots; its guests bet as often as they say when the round is drawn
        // (docs/THIET-KE-QUAN-LY-BOT.md §3.3).
        var settings = knobs?.Now(gameId);
        if (!crowd.Enabled(gameId) || !LiveBotKnobs.Shown(settings))
        {
            return null;
        }

        lock (_lock)
        {
            if (!_plans.TryGetValue(gameId, out var kept) || kept.RoundId != round.Id)
            {
                kept = (round.Id, VoltaVirtualPlan.ForRound(
                    gameId,
                    round.SessionId,
                    round.ClosesAt - round.OpensAt,
                    crowd.GuestsAt(gameId, round.OpensAt),
                    LiveBotKnobs.BetPercent(settings, VoltaVirtualPlan.BetChance)));
                _plans[gameId] = kept;
            }

            return kept.Plan;
        }
    }
}
