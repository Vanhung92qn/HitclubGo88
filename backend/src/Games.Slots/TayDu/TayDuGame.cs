using System.Text.Json;
using Games.Slots.Cc30;

namespace Games.Slots.TayDu;

/// <summary>Where a Tây Du session stands: what it waits for.</summary>
public enum TayDuPhase : short
{
    Finished = 0,

    /// <summary>Đại Náo Thiên Cung: waiting for a free spin (<c>fg</c>).</summary>
    FreeGame = 1,

    /// <summary>Tiệc Bàn Đào: waiting for a pick (<c>mg</c>). A free game the same spin opened waits behind it (TD8).</summary>
    Peaches = 2,
}

/// <summary>Đại Náo Thiên Cung in play (TD4-TD6).</summary>
/// <param name="Left">The free spins left (<c>fRe</c>).</param>
/// <param name="Total">The free spins the game has (<c>fta</c>): 8, never more.</param>
/// <param name="RawCoins">What its spins have won so far, before the multiplier (<c>fa</c> ÷ coin until the last spin).</param>
/// <param name="Multiplier">The multiplier (<c>mul</c>): 1, and one more for each weapon with a run of five, three at most a spin.</param>
/// <param name="Wilds">The cells of the Wilds it holds, ascending: the middle one from the start.</param>
public sealed record TayDuFree(int Left, int Total, long RawCoins, int Multiplier, IReadOnlyList<int> Wilds)
{
    public const int Spins = 8;

    /// <summary>The free game as six rows open it: 8 spins, the multiplier at 1, the middle Wild held.</summary>
    public static TayDuFree Starting { get; } = new(Spins, Spins, 0, 1, [TayDuFreeSpin.MiddleCell]);

    /// <summary>What the game pays as its last spin ends: its raw win times the multiplier, once (TD6).</summary>
    public long WonCoins => checked(RawCoins * Multiplier);
}

/// <summary>A Tây Du play session between its steps.</summary>
/// <param name="BetLevel">The session's bet level.</param>
/// <param name="Phase">What it waits for.</param>
/// <param name="Stopped">The paid spin's thirty cells (<c>mx0</c>, and <c>nMx</c> of a resume as its shown rows).</param>
/// <param name="PaidCoins">What the paid spin won, in coins: the session's <c>wat</c> counts it from the first frame on.</param>
/// <param name="Free">The free game in play, or waiting behind Tiệc Bàn Đào, or the one the step finished; null for none.</param>
/// <param name="FreeMatrix">The last free spin's cells (<c>fMx</c> of a resume); null before the first.</param>
/// <param name="Peaches">Tiệc Bàn Đào in play or played; null for a session that opened none.</param>
public sealed record TayDuSession(
    int BetLevel, TayDuPhase Phase, IReadOnlyList<short> Stopped, long PaidCoins, TayDuFree? Free, IReadOnlyList<short>? FreeMatrix, PeachState? Peaches);

/// <summary>What one step of a Tây Du session shows: the frame is built from this alone, the first time and on a resend alike.</summary>
/// <param name="Spin">The step's paid spin; null for a later step.</param>
/// <param name="FreeSpin">The step's free spin; null for any other.</param>
/// <param name="Pick">The step's pick of Tiệc Bàn Đào; null for a spin.</param>
/// <param name="After">The session after the step.</param>
public sealed record TayDuShown(PlayCommand Command, TayDuSpin? Spin, TayDuFreeSpin? FreeSpin, PeachReveal? Pick, TayDuSession After);

/// <summary>The kinds of an operator's order for a Tây Du paid spin (TD9).</summary>
public static class TayDuOrders
{
    /// <summary>Tiệc Bàn Đào, won with the order's tier.</summary>
    public const short Peaches = 1;

    /// <summary>Đại Náo Thiên Cung: a Kim Đan on each of reels 2, 3 and 4.</summary>
    public const short FreeGame = 2;

    /// <summary>A spin that pays nothing and opens nothing.</summary>
    public const short Nothing = 3;
}

/// <summary>
/// Tây Du (gid 412, the client's TAYDU; bundle cc30-tayduthankhi2-9947, service "9956"): five reels that open from three rows to six,
/// all ways from reel 1; Kim Đan opens a row and stands for every symbol; six rows open Đại Náo Thiên Cung, 8 free spins of held Wilds
/// whose win the weapons multiply at its end; three Bonus Hồ Lô open Tiệc Bàn Đào, nine peaches for the three jackpots of each bet.
/// Wire: docs/HOP-DONG-SLOT-CC30-WAYS.md §3; rules as approved: docs/THIET-KE-SLOT-CC30-WAYS.md §4.
/// </summary>
public sealed class TayDuGame : ICc30Slot
{
    public const short Gid = 412;

    /// <summary>
    /// The six bets, by total: 2,000 … 500,000 (TDIMG 2; TutorialData9947.json: "50" takes 100,000, "60" 500,000); a coin is a hundredth
    /// of the total (BETS of Config9947.ts:29-36 are the coins), and the one extra level, keyed 0, is the 100 coins (EXTRA_BETS {0: 1}).
    /// </summary>
    public static readonly BetLadder Ladder = new([20, 50, 100, 500, 1_000, 5_000], [100], firstExtraKey: 0);

    /// <summary>
    /// The three jackpots of each bet: seeds of 2,500 · 10,000 · 50,000 coins (25, 100, 500 total bets: TutorialData9947.json trialJpl), fed
    /// MINOR 0.2% · MAJOR 0.5% · GRAND 1% of every paid spin's bet (its trialJpl: +1,000, +2,500, +5,000 a spin of 500,000).
    /// </summary>
    public static readonly JackpotLadder Pools = new(
    [
        (JackpotTier.Minor, 2_500, 20),
        (JackpotTier.Major, 10_000, 50),
        (JackpotTier.Grand, 50_000, 100),
    ]);

    // Internal storage, not the wire: the version's own JSON, which only this class reads back.
    private static readonly JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };

    public string ServiceId => "9956";

    public short GameId => Gid;

    public BetLadder Bets => Ladder;

    public JackpotLadder Jackpots => Pools;

    /// <summary>Tây Du carries nothing from one session to the next.</summary>
    public Cc30SlotCarries TrialCarries => Cc30SlotCarries.None;

    /// <summary>Whether an order can be laid on a paid spin of this bet: a kind of Tây Du, with a tier for Tiệc Bàn Đào and only for it.</summary>
    public bool Fits(Cc30SlotOrder order, CoinBet bet)
    {
        ArgumentNullException.ThrowIfNull(order);
        if (Ladder.At(bet.BetLevel, bet.ExtraLevel) != bet)
        {
            return false;
        }

        return order.Kind switch
        {
            TayDuOrders.Peaches => order.Tier is not null && Pools.Tiers.Contains(order.Tier.Value),
            TayDuOrders.FreeGame or TayDuOrders.Nothing => order.Tier is null,
            _ => false,
        };
    }

    /// <summary>The paid spin of a bet level: an order first, then the auto-lose, then the plain draw.</summary>
    public Cc30SlotStep Spin(CoinBet bet, Cc30SlotCarries carries, Cc30SlotLevers levers, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(carries);
        ArgumentNullException.ThrowIfNull(levers);
        ArgumentNullException.ThrowIfNull(random);
        if (Ladder.At(bet.BetLevel, bet.ExtraLevel) != bet)
        {
            throw new ArgumentException("Not a bet of Tây Du.", nameof(bet));
        }

        TayDuSpin spin;
        OutcomeSource source;
        JackpotTier? winner = null;
        if (levers.Order is { } order)
        {
            if (!Fits(order, bet))
            {
                throw new InvalidOperationException("An order that does not fit the bet waits; it is not laid on this spin.");
            }

            source = OutcomeSource.Forced;
            (spin, winner) = order.Kind switch
            {
                TayDuOrders.Peaches => (TayDuSpin.DrawPeaches(random), order.Tier),
                TayDuOrders.FreeGame => (TayDuSpin.DrawFreeGame(random), (JackpotTier?)null),
                _ => (TayDuSpin.DrawBlank(random), null),
            };
        }
        else if (levers.AutoLoseBp > 0 && random.NextBelow(PayRates.Scale) < levers.AutoLoseBp)
        {
            spin = TayDuSpin.DrawBlank(random);
            source = OutcomeSource.AutoLose;
        }
        else
        {
            spin = TayDuSpin.Draw(random);
            source = OutcomeSource.Drawn;
        }

        return Opened(bet, spin, winner, source, random);
    }

    /// <summary>
    /// The session a paid spin opens: Tiệc Bàn Đào first when it opens both (TDMW:428), then the free game. Public for the tests of the
    /// recorded sessions.
    /// </summary>
    /// <param name="winner">The jackpot an order has Tiệc Bàn Đào won with; null for one drawn.</param>
    public static Cc30SlotStep Opened(CoinBet bet, TayDuSpin spin, JackpotTier? winner, OutcomeSource source, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(spin);
        ArgumentNullException.ThrowIfNull(random);
        if (winner is not null && !spin.OpensPeaches)
        {
            throw new InvalidOperationException("An order's jackpot comes with Tiệc Bàn Đào.");
        }

        var free = spin.OpensFreeGame ? TayDuFree.Starting : null;
        var peaches = spin.OpensPeaches ? PeachBanquet.Open(winner is { } tier ? PeachBanquet.Draw(tier, random) : PeachBanquet.Draw(random)) : null;
        var phase = peaches is not null ? TayDuPhase.Peaches : free is not null ? TayDuPhase.FreeGame : TayDuPhase.Finished;
        var after = new TayDuSession(bet.BetLevel, phase, spin.Stopped, spin.WonCoins, free, null, peaches);
        return Step(bet.Pay(spin.WonCoins), null, new TayDuShown(PlayCommand.NormalSpin, spin, null, null, after), source);
    }

    public Cc30SlotStep? Advance(string state, PlayCommand command, int argument, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var session = Read(state);
        switch (session.Phase)
        {
            case TayDuPhase.FreeGame when command == PlayCommand.FreeSpin && argument == 0:
                return Played(session, TayDuFreeSpin.Draw(session.Free!.Wilds, random));
            case TayDuPhase.Peaches when command == PlayCommand.MiniGame:
                // cOp is the peach's index plus one (MiniWriter9947.ts:84-94).
                return PeachBanquet.Pick(session.Peaches!, argument - 1) is { } reveal ? Picked(session, reveal) : null;
            default:
                return null;
        }
    }

    /// <summary>
    /// The step a free spin makes of the session: its win kept raw, its weapons' runs of five raising the multiplier; the last spin pays the
    /// whole game, times the multiplier, at once (TD6). Public for the tests of the recorded sessions.
    /// </summary>
    public static Cc30SlotStep Played(TayDuSession session, TayDuFreeSpin spin)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(spin);
        if (session.Phase != TayDuPhase.FreeGame || session.Free is not { Left: > 0 } free || !spin.Wilds.ToHashSet().IsSupersetOf(free.Wilds))
        {
            throw new InvalidOperationException("A free spin of a free game with spins left, holding its Wilds.");
        }

        var after = new TayDuFree(free.Left - 1, free.Total, checked(free.RawCoins + spin.WonCoins), free.Multiplier + spin.Raise, spin.Wilds);
        var over = after.Left == 0;
        var next = session with { Phase = over ? TayDuPhase.Finished : TayDuPhase.FreeGame, Free = after, FreeMatrix = spin.Matrix };
        var won = over ? BetOf(session).Pay(after.WonCoins) : 0;
        return Step(won, null, new TayDuShown(PlayCommand.FreeSpin, null, spin, null, next), OutcomeSource.Drawn);
    }

    /// <summary>
    /// The step a pick makes: the next tier of the board; the third of the winner pops its jackpot, its pool alone, and the free game behind
    /// it, if any, goes on. Public for the tests of the recorded sessions.
    /// </summary>
    public static Cc30SlotStep Picked(TayDuSession session, PeachReveal reveal)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(reveal);
        if (session.Phase != TayDuPhase.Peaches)
        {
            throw new InvalidOperationException("A pick of a session in Tiệc Bàn Đào.");
        }

        JackpotPop? pop = null;
        var phase = TayDuPhase.Peaches;
        if (reveal.Won)
        {
            pop = new JackpotPop(reveal.Tier, 0);
            phase = session.Free is { Left: > 0 } ? TayDuPhase.FreeGame : TayDuPhase.Finished;
        }

        var next = session with { Phase = phase, Peaches = reveal.After };
        return Step(0, pop, new TayDuShown(PlayCommand.MiniGame, null, null, reveal, next), OutcomeSource.Drawn);
    }

    /// <summary>The session a step's <see cref="Cc30SlotStep.State"/> holds.</summary>
    public static TayDuSession Read(string state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return JsonSerializer.Deserialize<TayDuSession>(state, Json) ?? throw new InvalidOperationException("A Tây Du session that is empty.");
    }

    /// <summary>What a step's <see cref="Cc30SlotStep.Shown"/> holds.</summary>
    public static TayDuShown ReadShown(string shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        return JsonSerializer.Deserialize<TayDuShown>(shown, Json) ?? throw new InvalidOperationException("A Tây Du step that shows nothing.");
    }

    /// <summary>The bet a session plays.</summary>
    public static CoinBet BetOf(TayDuSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return Ladder.At(session.BetLevel, Ladder.FirstExtraKey) ?? throw new InvalidOperationException("A session of no bet of Tây Du.");
    }

    private static Cc30SlotStep Step(long won, JackpotPop? pop, TayDuShown shown, OutcomeSource source) =>
        new(
            won,
            pop,
            shown.After.Phase switch
            {
                TayDuPhase.FreeGame => PlayCommand.FreeSpin,
                TayDuPhase.Peaches => PlayCommand.MiniGame,
                _ => null,
            },
            JsonSerializer.Serialize(shown.After, Json),
            JsonSerializer.Serialize(shown, Json),
            source);
}
