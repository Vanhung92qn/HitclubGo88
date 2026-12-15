using Platform.Core.Live;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.Volta.Classic;

/// <summary>What became of a <c>/volta/place-bet</c> request, as the page is told it (docs/cong/THIET-KE-VOLTA-DOI-B.md §5 W8).</summary>
internal enum VoltaClassicBetFate
{
    /// <summary>Taken, or already taken: a ticket.</summary>
    Taken = 1,

    /// <summary>Its fate unknown (the core's <c>MayBeTaken</c>): it may be taken — never told as taken, never as refused.</summary>
    Unknown,

    /// <summary>Refused: no round of ours takes bets on its match now (closed, another match's, none).</summary>
    Closed,

    /// <summary>Refused: the player's balance, read under its lock, does not cover it.</summary>
    Funds,

    /// <summary>Refused: the player's total on a gate, or on the match, would pass its most.</summary>
    OverLimit,

    /// <summary>Refused: the admin banned the person from the game (<see cref="VoltaClassicBet.Banned"/> the words).</summary>
    Banned,

    /// <summary>Refused for any other reason (the other side of a match bet on, a stake no page sends), or not sent (busy).</summary>
    Refused,
}

/// <summary>
/// The fate of one <c>/volta/place-bet</c> request: its ticket and stake when taken or unknown, the admin's words when banned. Each wire
/// tells it in its own body (<see cref="IVoltaClassicWire.Bet"/>).
/// </summary>
internal readonly record struct VoltaClassicBet(VoltaClassicBetFate Fate, string? Ticket = null, long Stake = 0, string? Banned = null)
{
    public static VoltaClassicBet Closed { get; } = new(VoltaClassicBetFate.Closed);

    public static VoltaClassicBet Refused { get; } = new(VoltaClassicBetFate.Refused);

    /// <summary>The desk's answer to a bet of <paramref name="stake"/>. Pure.</summary>
    public static VoltaClassicBet Of(LiveDeskAnswer answer, long stake)
    {
        ArgumentNullException.ThrowIfNull(answer);
        if (answer.Banned is { } words)
        {
            return new VoltaClassicBet(VoltaClassicBetFate.Banned, Banned: words);
        }

        if (answer.RoundId is not { } roundId || answer.NoRound)
        {
            return Closed;
        }

        var ticket = VoltaClassicTickets.Of(roundId, answer.RequestId);
        if (answer.Placement.MayBeTaken)
        {
            return new VoltaClassicBet(VoltaClassicBetFate.Unknown, ticket, stake);
        }

        return answer.Placement.Answer switch
        {
            { Fate: LiveBetFate.Taken or LiveBetFate.AlreadyTaken } => new VoltaClassicBet(VoltaClassicBetFate.Taken, ticket, stake),
            // No refusal named: the round closed before the batch was ever applied.
            { Fate: LiveBetFate.Refused, Refusal: null or LiveBetRefusal.RoundClosed } => Closed,
            { Fate: LiveBetFate.Refused, Refusal: LiveBetRefusal.InsufficientFunds } => new VoltaClassicBet(VoltaClassicBetFate.Funds),
            { Fate: LiveBetFate.Refused, Refusal: LiveBetRefusal.OverGateLimit or LiveBetRefusal.OverRoundLimit } => new VoltaClassicBet(VoltaClassicBetFate.OverLimit),
            _ => Refused,
        };
    }
}
