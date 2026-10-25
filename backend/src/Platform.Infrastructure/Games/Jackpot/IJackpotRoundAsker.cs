namespace Platform.Infrastructure.Games.Jackpot;

/// <summary>
/// A game family's part of an operator's ask that a round pop its game's jackpot (docs/THIET-KE-HU.md model A): it finds the
/// game's round open now, holds it FOR SHARE as a bet batch does — so the round's close waits for the ask and then reads
/// it — says whether an account with a wallet already bet in it, and hands the rest to <see cref="JackpotStore.AskWithinAsync"/>
/// in that transaction. The worker's command asks through the asker of the game it is given.
/// </summary>
public interface IJackpotRoundAsker
{
    /// <summary>The games this family asks for.</summary>
    IReadOnlyCollection<short> Games { get; }

    /// <summary>How many gates a pop can be asked on in <paramref name="gameId"/>: eid 0 to this − 1.</summary>
    int Gates(short gameId);

    /// <summary>The ask, written or refused (<see cref="JackpotAsked"/>), committed.</summary>
    Task<JackpotAsked> AskAsync(short gameId, int gate, string by, string? note, CancellationToken cancellationToken);
}
