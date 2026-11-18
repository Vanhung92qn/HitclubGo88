using System.Text.Json;
using Games.Slots.Cc30;

namespace Games.Slots.LanSinh;

/// <summary>Where a Lân Sinh session stands: what it waits for.</summary>
public enum LanSinhPhase : short
{
    Finished = 0,

    /// <summary>The free game: waiting for a free spin (<c>fg</c>).</summary>
    FreeGame = 1,

    /// <summary>Lì Xì Phát Lộc: waiting for a pick (<c>mg</c>). A free game it opened in waits behind it.</summary>
    Envelopes = 2,
}

/// <summary>
/// What a player carries of one bet level of Lân Sinh (<c>game.cc30_slot_carry</c>; docs/THIET-KE-SLOT-CC30-WAYS.md LS5): the Wilds the
/// level's spins showed since its last Lì Xì Phát Lộc, which the Lân shows as its level. Shown only: no chance reads it.
/// </summary>
/// <param name="Wilds">The Wild cells gathered (<c>ami</c>'s second part).</param>
public sealed record LanSinhCarry(int Wilds)
{
    /// <summary>A level the player never played.</summary>
    public static LanSinhCarry Starting { get; } = new(0);

    /// <summary>The Lân's level, 0 to 3 (<c>ami</c>'s first part; the client shows it plus one, JackpotLevel9738.ts).</summary>
    public int Level => LanSinhOdds.LionLevels.Count(at => Wilds >= at);
}

/// <summary>The free game of a session.</summary>
/// <param name="Left">The free spins left (<c>fRe</c>).</param>
/// <param name="Total">The free spins it has had and has (<c>fta</c>).</param>
/// <param name="WonCoins">What its spins have won, in coins (<c>fa</c> ÷ coin): never a jackpot.</param>
public sealed record LanSinhFree(int Left, int Total, long WonCoins);

/// <summary>A Lân Sinh play session between its steps.</summary>
/// <param name="BetLevel">The session's bet level.</param>
/// <param name="Matrix">The paid spin's grid: what a join that resumes the session shows of it (<c>nMx</c>).</param>
/// <param name="Stack">The paid spin's golden stack (<c>ngsi</c> of a resume).</param>
/// <param name="Free">The free game in play, or the one waiting behind Lì Xì, or the one the step finished; null for none.</param>
/// <param name="FreeMatrix">The last free spin's grid (<c>fMx</c> of a resume); null before the first.</param>
/// <param name="FreeStack">The last free spin's golden stack (<c>fgsi</c>).</param>
/// <param name="Envelopes">
/// Lì Xì Phát Lộc in play, or the last one the session played: the free spins after it still tell its closed envelopes (<c>lrea</c>,
/// TutorialData9738.json frame 15); null for a session that played none.
/// </param>
/// <param name="Lion">What the session's bet level carries after the step.</param>
/// <param name="EnvelopesPlayed">How many times the session opened Lì Xì Phát Lộc (<c>bTa</c>).</param>
public sealed record LanSinhSession(
    int BetLevel, LanSinhPhase Phase, IReadOnlyList<short> Matrix, GoldenStrip? Stack, LanSinhFree? Free, IReadOnlyList<short>? FreeMatrix,
    GoldenStrip? FreeStack, EnvelopeState? Envelopes, LanSinhCarry Lion, int EnvelopesPlayed = 0);

/// <summary>What one step of a Lân Sinh session shows: the frame is built from this alone, the first time and on a resend alike.</summary>
/// <param name="Spin">The step's spin, paid or free; null for a pick.</param>
/// <param name="Pick">The step's pick of Lì Xì Phát Lộc; null for a spin.</param>
/// <param name="After">The session after the step.</param>
public sealed record LanSinhShown(PlayCommand Command, LanSinhSpin? Spin, EnvelopeReveal? Pick, LanSinhSession After);

/// <summary>The kinds of an operator's order for a Lân Sinh paid spin (LS8).</summary>
public static class LanSinhOrders
{
    /// <summary>Lì Xì Phát Lộc, won with the order's tier.</summary>
    public const short Envelopes = 1;

    /// <summary>8 free spins: a Scatter run of three reels.</summary>
    public const short FreeSpins8 = 2;

    /// <summary>12 free spins: a Scatter run of four reels.</summary>
    public const short FreeSpins12 = 3;

    /// <summary>20 free spins: a Scatter run of five reels.</summary>
    public const short FreeSpins20 = 4;

    /// <summary>A spin that pays nothing and opens nothing.</summary>
    public const short Nothing = 5;

    /// <summary>The Scatter run an order of free spins asks for; 0 for any other kind.</summary>
    public static int ScatterReelsOf(short kind) => kind switch
    {
        FreeSpins8 => 3,
        FreeSpins12 => 4,
        FreeSpins20 => 5,
        _ => 0,
    };
}

/// <summary>
/// Lân Sinh Phú Quý (gid 330, the client's LANSINHPHUQUY; bundle cc30-lan-sinhphu-quy-9738, service "9738"): five reels of four, 1024
/// ways from reel 1; three Wilds, golden stacks; 8, 12 or 20 free spins for a Scatter run; Lì Xì Phát Lộc, twelve envelopes for the
/// four jackpots of each bet level, which any Wild may open. Wire: docs/HOP-DONG-SLOT-CC30-WAYS.md §2; rules as approved:
/// docs/THIET-KE-SLOT-CC30-WAYS.md §3.
/// </summary>
public sealed class LanSinhGame : ICc30Slot
{
    public const short Gid = 330;

    /// <summary>
    /// The ten bets, by total: 1,000 … 1,000,000 (LSIMG 5; TutorialData9738.json's ten pool keys 1 … a); a coin is a twentieth of the
    /// total (TOTAL_BET_CREDIT 20, Config9738.ts:39), and the one extra level, keyed 0, is the 20 coins (EXTRA_BETS {0: 1}).
    /// </summary>
    public static readonly BetLadder Ladder = new([50, 100, 250, 500, 1_000, 2_500, 5_000, 10_000, 25_000, 50_000], [20], firstExtraKey: 0);

    /// <summary>
    /// The four jackpots of each bet: seeds of 1,000 · 2,000 · 10,000 · 20,000 coins (DEFAULT_TRIAL_JACKPOT, Config9738.ts:41-82), fed
    /// MAJOR 0.3% and GRAND 0.5% of every paid spin's bet, MINI and MINOR nothing (TutorialData9738.json trialJpl: +60 and +100 a spin of 20,000).
    /// </summary>
    public static readonly JackpotLadder Pools = new(
    [
        (JackpotTier.Mini, 1_000, 0),
        (JackpotTier.Minor, 2_000, 0),
        (JackpotTier.Major, 10_000, 30),
        (JackpotTier.Grand, 20_000, 50),
    ]);

    // Internal storage, not the wire: the version's own JSON, which only this class reads back.
    private static readonly JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };

    public string ServiceId => "9738";

    public short GameId => Gid;

    public BetLadder Bets => Ladder;

    public JackpotLadder Jackpots => Pools;

    /// <summary>Trial play starts every Lân at level 0: the client clears its trial levels as it enters (UIManager9738.ts:240).</summary>
    public Cc30SlotCarries TrialCarries => Cc30SlotCarries.None;

    /// <summary>Whether an order can be laid on a paid spin of this bet: a kind of Lân Sinh, with a tier for Lì Xì and only for it.</summary>
    public bool Fits(Cc30SlotOrder order, CoinBet bet)
    {
        ArgumentNullException.ThrowIfNull(order);
        if (Ladder.At(bet.BetLevel, bet.ExtraLevel) != bet)
        {
            return false;
        }

        return order.Kind switch
        {
            LanSinhOrders.Envelopes => order.Tier is not null && Pools.Tiers.Contains(order.Tier.Value),
            LanSinhOrders.FreeSpins8 or LanSinhOrders.FreeSpins12 or LanSinhOrders.FreeSpins20 or LanSinhOrders.Nothing => order.Tier is null,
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
            throw new ArgumentException("Not a bet of Lân Sinh.", nameof(bet));
        }

        LanSinhSpin spin;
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
                LanSinhOrders.Envelopes => (LanSinhSpin.DrawEnvelopes(free: false, random), order.Tier),
                LanSinhOrders.Nothing => (LanSinhSpin.DrawBlank(free: false, random), null),
                _ => (LanSinhSpin.DrawScatterRun(LanSinhOrders.ScatterReelsOf(order.Kind), free: false, random), (JackpotTier?)null),
            };
        }
        else if (levers.AutoLoseBp > 0 && random.NextBelow(PayRates.Scale) < levers.AutoLoseBp)
        {
            spin = LanSinhSpin.DrawBlank(free: false, random);
            source = OutcomeSource.AutoLose;
        }
        else
        {
            spin = LanSinhSpin.Draw(free: false, random);
            source = OutcomeSource.Drawn;
        }

        return Opened(bet, CarryOf(carries, bet.BetLevel), spin, winner, source, random);
    }

    /// <summary>
    /// The session a paid spin opens: Lì Xì Phát Lộc first when it opens both, then the free game; what the level carries on. Public for
    /// the tests of the recorded session.
    /// </summary>
    /// <param name="carry">What the bet level carried before the spin.</param>
    /// <param name="winner">The jackpot an order has Lì Xì won with; null for one drawn.</param>
    public static Cc30SlotStep Opened(CoinBet bet, LanSinhCarry carry, LanSinhSpin spin, JackpotTier? winner, OutcomeSource source, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(carry);
        ArgumentNullException.ThrowIfNull(spin);
        ArgumentNullException.ThrowIfNull(random);
        if (spin.Free)
        {
            throw new ArgumentException("A paid spin.", nameof(spin));
        }

        if (winner is not null && !spin.Envelopes)
        {
            throw new InvalidOperationException("An order's jackpot comes with Lì Xì Phát Lộc.");
        }

        var lion = Gathered(carry, spin);
        var won = spin.FreeSpinsWon;
        var free = won > 0 ? new LanSinhFree(won, won, 0) : null;
        var envelopes = spin.Envelopes ? LuckyEnvelopes.Open(winner is { } tier ? LuckyEnvelopes.Draw(tier, random) : LuckyEnvelopes.Draw(random)) : null;
        var phase = envelopes is not null ? LanSinhPhase.Envelopes : free is not null ? LanSinhPhase.FreeGame : LanSinhPhase.Finished;
        var after = new LanSinhSession(bet.BetLevel, phase, spin.Matrix, spin.Stack, free, null, null, envelopes, lion, envelopes is null ? 0 : 1);
        return Step(bet.Pay(spin.WonCoins), null, new LanSinhShown(PlayCommand.NormalSpin, spin, null, after), source, lion == carry ? null : lion);
    }

    public Cc30SlotStep? Advance(string state, PlayCommand command, int argument, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var session = Read(state);
        switch (session.Phase)
        {
            case LanSinhPhase.FreeGame when command == PlayCommand.FreeSpin && argument == 0:
                return Played(session, LanSinhSpin.Draw(free: true, random), random);
            case LanSinhPhase.Envelopes when command == PlayCommand.MiniGame:
                return LuckyEnvelopes.Pick(session.Envelopes!, argument) is { } reveal ? Picked(session, reveal) : null;
            default:
                return null;
        }
    }

    /// <summary>
    /// The step a free spin makes of the session: its Scatter run adds five, and its Wilds may open Lì Xì, which the free game then waits
    /// behind. Public for the tests of the recorded session.
    /// </summary>
    public static Cc30SlotStep Played(LanSinhSession session, LanSinhSpin spin, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(spin);
        ArgumentNullException.ThrowIfNull(random);
        if (session.Phase != LanSinhPhase.FreeGame || session.Free is not { Left: > 0 } free || !spin.Free)
        {
            throw new InvalidOperationException("A free spin of a free game with spins left.");
        }

        var bet = BetOf(session);
        var lion = Gathered(session.Lion, spin);
        var more = spin.FreeSpinsWon;
        var after = new LanSinhFree(free.Left - 1 + more, free.Total + more, free.WonCoins + spin.WonCoins);
        var envelopes = spin.Envelopes ? LuckyEnvelopes.Open(LuckyEnvelopes.Draw(random)) : null;
        var phase = envelopes is not null ? LanSinhPhase.Envelopes : after.Left > 0 ? LanSinhPhase.FreeGame : LanSinhPhase.Finished;
        var next = session with
        {
            Phase = phase,
            Free = after,
            FreeMatrix = spin.Matrix,
            FreeStack = spin.Stack,
            Envelopes = envelopes ?? session.Envelopes,
            Lion = lion,
            EnvelopesPlayed = session.EnvelopesPlayed + (envelopes is null ? 0 : 1),
        };
        return Step(bet.Pay(spin.WonCoins), null, new LanSinhShown(PlayCommand.FreeSpin, spin, null, next), OutcomeSource.Drawn, lion == session.Lion ? null : lion);
    }

    /// <summary>
    /// The step a pick makes: the next tier of the board; the third of the winner pops its jackpot with the house's extra, and the free
    /// game behind it, if any spins are left, goes on. Public for the tests of the recorded session.
    /// </summary>
    public static Cc30SlotStep Picked(LanSinhSession session, EnvelopeReveal reveal)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(reveal);
        if (session.Phase != LanSinhPhase.Envelopes)
        {
            throw new InvalidOperationException("A pick of a session in Lì Xì Phát Lộc.");
        }

        var bet = BetOf(session);
        JackpotPop? pop = null;
        var phase = LanSinhPhase.Envelopes;
        if (reveal.Won)
        {
            pop = new JackpotPop(reveal.Tier, bet.Pay(LuckyEnvelopes.BoostCoins(reveal.Tier)));
            phase = session.Free is { Left: > 0 } ? LanSinhPhase.FreeGame : LanSinhPhase.Finished;
        }

        var next = session with { Phase = phase, Envelopes = reveal.After };
        return Step(0, pop, new LanSinhShown(PlayCommand.MiniGame, null, reveal, next), OutcomeSource.Drawn, null);
    }

    /// <summary>What a player carries of a bet level: the level as it starts when they carry nothing of it.</summary>
    public static LanSinhCarry CarryOf(Cc30SlotCarries carries, int betLevel)
    {
        ArgumentNullException.ThrowIfNull(carries);
        return carries.Of(betLevel) is { } carry
            ? JsonSerializer.Deserialize<LanSinhCarry>(carry, Json) ?? throw new InvalidOperationException($"Bet level {betLevel} carries nothing readable.")
            : LanSinhCarry.Starting;
    }

    /// <summary>What a level carries, as a step's <see cref="Cc30SlotStep.Carry"/> holds it.</summary>
    public static string Write(LanSinhCarry carry) => JsonSerializer.Serialize(carry, Json);

    /// <summary>The session a step's <see cref="Cc30SlotStep.State"/> holds.</summary>
    public static LanSinhSession Read(string state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return JsonSerializer.Deserialize<LanSinhSession>(state, Json) ?? throw new InvalidOperationException("A Lân Sinh session that is empty.");
    }

    /// <summary>What a step's <see cref="Cc30SlotStep.Shown"/> holds.</summary>
    public static LanSinhShown ReadShown(string shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        return JsonSerializer.Deserialize<LanSinhShown>(shown, Json) ?? throw new InvalidOperationException("A Lân Sinh step that shows nothing.");
    }

    // The Wilds a spin shows go to the level's Lân; the spin that opens Lì Xì empties it (TutorialData9738.json: ami 0:24, then 0:0).
    private static LanSinhCarry Gathered(LanSinhCarry carry, LanSinhSpin spin) =>
        spin.Envelopes ? LanSinhCarry.Starting : spin.Wilds == 0 ? carry : new LanSinhCarry(carry.Wilds + spin.Wilds);

    private static CoinBet BetOf(LanSinhSession session) =>
        Ladder.At(session.BetLevel, Ladder.FirstExtraKey) ?? throw new InvalidOperationException("A session of no bet of Lân Sinh.");

    private static Cc30SlotStep Step(long won, JackpotPop? pop, LanSinhShown shown, OutcomeSource source, LanSinhCarry? carry) =>
        new(
            won,
            pop,
            shown.After.Phase switch
            {
                LanSinhPhase.FreeGame => PlayCommand.FreeSpin,
                LanSinhPhase.Envelopes => PlayCommand.MiniGame,
                _ => null,
            },
            JsonSerializer.Serialize(shown.After, Json),
            JsonSerializer.Serialize(shown, Json),
            source,
            carry is null ? null : Write(carry));
}
