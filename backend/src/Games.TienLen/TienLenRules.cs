using System.Collections.Immutable;

namespace Games.TienLen;

/// <summary>
/// The rules a round is played under, where the variants of Tiến Lên differ: which hands win at the deal, and what the
/// settlement charges. A round is started with them (<see cref="Round.Start"/>), carries them to its end, and its outcome
/// is settled by them (<see cref="RoundOutcome.Rules"/>) — so a round cannot be priced by another variant's list. The
/// variants are in their folders (LightBombs/LightBombsRules.cs); this level names none.
/// </summary>
public sealed record TienLenRules
{
    /// <param name="instantWins">The instant wins in force for the round, in priority order (<see cref="Games.TienLen.InstantWins.Winner"/>); empty for none.</param>
    public TienLenRules(ImmutableArray<InstantWinKind> instantWins, CardCountPrices prices)
    {
        if (instantWins.IsDefault)
        {
            throw new ArgumentException("A list of instant wins, empty when there is none.", nameof(instantWins));
        }

        ArgumentNullException.ThrowIfNull(prices);
        InstantWins = instantWins;
        Prices = prices;
    }

    public ImmutableArray<InstantWinKind> InstantWins { get; }

    public CardCountPrices Prices { get; }
}
