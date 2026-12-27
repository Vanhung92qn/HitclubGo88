using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.Cc30;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Games.Slots.Cc30;

/// <summary>The draws of the family's trial play. A test lays its own.</summary>
internal sealed record Cc30SlotTrialRandom(IRandomSource Source);

/// <summary>What a trial request is answered with: the step's frame, or why there is none.</summary>
internal readonly record struct Cc30SlotTrialAnswer(JsonObject? Frame, Cc30SlotRefusal? Refusal)
{
    public static Cc30SlotTrialAnswer Refused(Cc30SlotRefusal refusal) => new(null, refusal);
}

/// <summary>
/// One socket's trial play of a version (docs/THIET-KE-SLOT-CC30.md Q7; docs/HOP-DONG-SLOT-CC30.md §12): its sessions drawn and
/// read by the version's own rules as paid ones are — without an operator's order or the auto-lose — its pools seeded and fed as
/// the real ones are, its frames the paid ones' with the trial's keys; and nothing else: no money, no row, no ledger entry. Kept
/// in the socket's memory and lost with it.
/// <para>
/// The client keeps its trial wallet itself — so many coins as it enters trial play (DEFAULT_TRIAL_WALLET), less each bet, plus
/// each session's win (DataStore.ts:75-77; SlotGameWriter.ts:557-561) — and reads no frame's <c>wallet</c>: none is kept here, a
/// frame tells an empty one as most recorded frames do, and nothing is refused for money — a wallet error would make the client
/// take the real wallet's amount for the trial one (Director.ts:574-582).
/// </para>
/// Not thread-safe: its seat asks it one request at a time.
/// </summary>
/// <param name="carries">What trial play starts from: the version's <see cref="ICc30Slot.TrialCarries"/> unless said.</param>
internal sealed class Cc30SlotTrial(ICc30Slot slot, ICc30SlotFrames frames, string userId, Cc30SlotCarries? carries = null)
{
    /// <summary>Answers kept by command, so that one sent again is answered as it was, drawn once.</summary>
    private const int AnswersKept = 16;

    // What the trial player carries of each level, as a step's carry left it (Ông Đồ's ribbons): the paid store's, in memory.
    private readonly Dictionary<int, string> _carries = (carries ?? slot.TrialCarries).BetLevels.ToDictionary(level => level, level => (carries ?? slot.TrialCarries).Of(level)!);
    private readonly Dictionary<(int BetLevel, JackpotTier Tier), long> _pools = [];
    private readonly Dictionary<string, JsonObject> _answers = new(StringComparer.Ordinal);
    private readonly Queue<string> _answered = new();
    private Session? _session;

    /// <summary>The answer a command was given, a copy; null for a command not answered.</summary>
    public JsonObject? Answered(string commandId) =>
        _answers.TryGetValue(commandId, out var answer) ? answer.DeepClone().AsObject() : null;

    /// <summary>A trial session's first step (<c>ngt</c>); refused while the session before it waits for a step.</summary>
    /// <param name="receivedAt">When the request came, the frame's <c>bt</c>; <paramref name="repliedAt"/> is its <c>rt</c>.</param>
    public Cc30SlotTrialAnswer Spin(string betId, string commandId, IRandomSource random, long receivedAt, long repliedAt)
    {
        if (Answered(commandId) is { } answered)
        {
            return new(answered, null);
        }

        if (slot.Bets.Of(betId) is not { } bet)
        {
            return Cc30SlotTrialAnswer.Refused(Cc30SlotRefusal.InvalidBet);
        }

        if (_session is { Next: not null })
        {
            return Cc30SlotTrialAnswer.Refused(Cc30SlotRefusal.SessionOpen);
        }

        var step = slot.Spin(bet, new Cc30SlotCarries(_carries), Cc30SlotLevers.None, random);
        Known(step.Pop);
        Carried(bet.BetLevel, step);

        // As a real pool: fed by a share of what this spin staked, held at the level the version plays for (ICc30Slot.PoolBet - its
        // own, or the one level a version shares); a pop pays all it holds, this spin's share with it, and the pool goes back to its
        // seed (Cc30SlotSessionStore).
        var owner = slot.PoolBet(bet);
        long jackpotWon = 0;
        foreach (var tier in slot.Jackpots.Tiers)
        {
            var holds = checked(Pool(owner, tier) + slot.Jackpots.Contribution(tier, bet));
            if (step.Pop?.Tier == tier)
            {
                jackpotWon = holds;
                holds = slot.Jackpots.Seed(tier, owner);
            }

            _pools[(owner.BetLevel, tier)] = holds;
        }

        var session = new Session(Guid.NewGuid(), bet, 1, step.Next, step.State, Paid(step, jackpotWon));
        _session = session;
        return Answer(commandId, PlayCommand.NormalSpin, session, step, jackpotWon, receivedAt, repliedAt);
    }

    /// <summary>A later step of the trial session (<c>fot</c>, <c>fgt</c>, <c>mgt</c>), refused as the real store refuses one.</summary>
    public Cc30SlotTrialAnswer Advance(PlayCommand command, int argument, string commandId, IRandomSource random, long receivedAt, long repliedAt)
    {
        if (Answered(commandId) is { } answered)
        {
            return new(answered, null);
        }

        if (_session is not { Next: { } next } session)
        {
            return Cc30SlotTrialAnswer.Refused(Cc30SlotRefusal.NoSession);
        }

        if (next != command || slot.Advance(session.State, command, argument, random) is not { } step)
        {
            return Cc30SlotTrialAnswer.Refused(Cc30SlotRefusal.OutOfTurn);
        }

        Known(step.Pop);
        Carried(session.Bet.BetLevel, step);
        long jackpotWon = 0;
        if (step.Pop is { } pop)
        {
            var owner = slot.PoolBet(session.Bet);
            jackpotWon = Pool(owner, pop.Tier);
            _pools[(owner.BetLevel, pop.Tier)] = slot.Jackpots.Seed(pop.Tier, owner);
        }

        var moved = session with
        {
            Version = session.Version + 1,
            Next = step.Next,
            State = step.State,
            Won = checked(session.Won + Paid(step, jackpotWon)),
        };
        _session = moved;
        return Answer(commandId, command, moved, step, jackpotWon, receivedAt, repliedAt);
    }

    /// <summary>
    /// A gamble round of trial play (<c>ggt</c>), or the player collecting (a <paramref name="stake"/> of 0). As the paid one:
    /// a round is a session of its own, of one step, and what it stakes is what the trial session before it won — never the
    /// number the client sent, which is read only for whether it is zero.
    /// </summary>
    public Cc30SlotTrialAnswer Gamble(int option, long stake, string commandId, IRandomSource random, long receivedAt, long repliedAt)
    {
        if (Answered(commandId) is { } answered)
        {
            return new(answered, null);
        }

        if (slot is not ICc30SlotGamble gamble)
        {
            return Cc30SlotTrialAnswer.Refused(Cc30SlotRefusal.OutOfTurn);
        }

        if (_session is not { } session)
        {
            return Cc30SlotTrialAnswer.Refused(Cc30SlotRefusal.NoSession);
        }

        if (session.Next is not null)
        {
            return Cc30SlotTrialAnswer.Refused(Cc30SlotRefusal.SessionOpen);
        }

        if (stake == 0)
        {
            if (session.Won < 1 || frames.Collected(Guid.NewGuid(), session.Won, commandId) is not { } collected)
            {
                return Cc30SlotTrialAnswer.Refused(Cc30SlotRefusal.OutOfTurn);
            }

            Trialled(collected, receivedAt, repliedAt);
            return new(Kept(commandId, collected), null);
        }

        var staking = gamble.StakeOf(session.State, session.Won);
        if (staking < 1 || gamble.Gamble(session.Bet, staking, session.State, Cc30SlotLevers.None, option, random) is not { } step)
        {
            return Cc30SlotTrialAnswer.Refused(Cc30SlotRefusal.OutOfTurn);
        }

        var round = new Session(Guid.NewGuid(), session.Bet, 1, step.Next, step.State, step.Won);
        _session = round;
        return Answer(commandId, PlayCommand.GambleSpin, round, step, 0, receivedAt, repliedAt);
    }

    private Cc30SlotTrialAnswer Answer(
        string commandId, PlayCommand command, Session session, Cc30SlotStep step, long jackpotWon, long receivedAt, long repliedAt)
    {
        var bet = session.Bet;
        var played = new Cc30SlotPlayed(
            0, session.PublicId, slot.GameId, bet.BetLevel, bet.ExtraLevel, session.Version, commandId, command, step.Shown, step.Won,
            step.Pop?.Tier, jackpotWon, step.Pop?.Boost ?? 0, session.Won, step.Next is null);
        var frame = frames.Step(played, userId);
        Trialled(frame, receivedAt, repliedAt);
        if (step.Pop is { } pop)
        {
            // The pool as it stood when it popped, the boost apart: the client shows it so before the seed (TutorialMgr.ts:422-430).
            frame[Cc30SlotWire.TrialPoolWonKey] = new JsonArray(Entry(slot.PoolBet(bet).BetLevel, pop.Tier, jackpotWon));
        }

        return new(Kept(commandId, frame), null);
    }

    /// <summary>What every frame of trial play carries over a paid one's: when it was asked and answered, and the trial's pools.</summary>
    private void Trialled(JsonObject frame, long receivedAt, long repliedAt)
    {
        frame[Cc30SlotWire.ReceivedAtKey] = receivedAt;
        frame[Cc30SlotWire.RepliedAtKey] = repliedAt;

        // After isT, which the client reads as isTrialMode too, key by key in order (U2:292-298; MKM:174-177): the later stands.
        frame[Cc30SlotWire.TrialModeKey] = true;
        frame[Cc30SlotWire.TrialWalletKey] = new JsonArray();
        frame[Cc30SlotWire.TrialPoolsKey] = PoolsShown();
    }

    /// <summary>The frame as the command's answer, kept so that the command sent again is answered as it was.</summary>
    private JsonObject Kept(string commandId, JsonObject frame)
    {
        if (_answers.TryAdd(commandId, frame.DeepClone().AsObject()))
        {
            _answered.Enqueue(commandId);
            while (_answered.Count > AnswersKept)
            {
                _answers.Remove(_answered.Dequeue());
            }
        }

        return frame;
    }

    /// <summary>
    /// Every pool the version has, as the client reads them into its trial jackpots (TutorialMgr.ts:451-457): one a bet level and tier
    /// for the family, one a tier for a version that shares a pool between its levels (<see cref="ICc30Slot.PoolBet"/>) - each key once,
    /// as the recorded frames carry it, by the level of the pool and not of the bet (Ngũ Long keys them by the extra level).
    /// </summary>
    private JsonArray PoolsShown()
    {
        var shown = new JsonArray();
        foreach (var owner in slot.Bets.All.Select(slot.PoolBet).DistinctBy(pool => pool.BetLevel).OrderBy(pool => pool.BetLevel))
        {
            foreach (var tier in slot.Jackpots.Tiers)
            {
                shown.Add(Entry(owner.BetLevel, tier, Pool(owner, tier)));
            }
        }

        return shown;
    }

    private string Entry(int betLevel, JackpotTier tier, long amount) =>
        frames.PoolKeyOf(betLevel, tier) + ";" + Cc30SlotFrame.Amount(amount);

    /// <summary>What the pool of a bet's pools holds: its seed until a spin that plays for it first feeds it.</summary>
    private long Pool(CoinBet owner, JackpotTier tier) =>
        _pools.TryGetValue((owner.BetLevel, tier), out var holds) ? holds : slot.Jackpots.Seed(tier, owner);

    // What the step leaves of its level, kept for the level's next trial spin.
    private void Carried(int betLevel, Cc30SlotStep step)
    {
        if (step.Carry is { } carry)
        {
            _carries[betLevel] = carry;
        }
    }

    private static long Paid(Cc30SlotStep step, long jackpotWon) => checked(step.Won + jackpotWon + (step.Pop?.Boost ?? 0));

    private void Known(JackpotPop? pop)
    {
        if (pop is not null && !slot.Jackpots.Tiers.Contains(pop.Tier))
        {
            throw new InvalidOperationException($"Game {slot.GameId} popped {pop.Tier}, a jackpot it has no pool of.");
        }
    }

    private sealed record Session(Guid PublicId, CoinBet Bet, int Version, PlayCommand? Next, string State, long Won);
}
