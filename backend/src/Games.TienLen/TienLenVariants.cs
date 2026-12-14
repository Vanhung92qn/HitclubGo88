using System.Collections.Immutable;
using Games.TienLen.HeavyBombs;
using Games.TienLen.LightBombs;
using Games.TienLen.StakeMultiples;

namespace Games.TienLen;

/// <summary>
/// A version of Tiến Lên under its canonical game id (docs/cong/README.md §5): the rules its rounds are played, held, settled and
/// played again under — one set for a table's opening round, one for every other round, the same set twice where the version has
/// one — and its rake.
/// </summary>
public sealed record TienLenVariant
{
    /// <param name="gameId">The canonical id: what the database, the ledger and the admin know the version by.</param>
    /// <param name="openingRound">The rules of a table's first round.</param>
    /// <param name="otherRounds">The rules of every other round.</param>
    /// <param name="rakeBasisPoints">The house's part of what a seat collects, in basis points.</param>
    /// <exception cref="ArgumentException">The two sets do not charge the same: a hold taken before the frame knows which round it is
    /// would be another set's.</exception>
    public TienLenVariant(int gameId, TienLenRules openingRound, TienLenRules otherRounds, int rakeBasisPoints)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(gameId);
        ArgumentNullException.ThrowIfNull(openingRound);
        ArgumentNullException.ThrowIfNull(otherRounds);
        if (!ReferenceEquals(openingRound.Prices, otherRounds.Prices))
        {
            throw new ArgumentException($"Tiến Lên {gameId}: the opening round and the others are priced alike, so that they hold alike.", nameof(otherRounds));
        }

        TienLenSettlement.RequireRake(rakeBasisPoints);
        GameId = gameId;
        OpeningRound = openingRound;
        OtherRounds = otherRounds;
        RakeBasisPoints = rakeBasisPoints;
    }

    public int GameId { get; }

    public TienLenRules OpeningRound { get; }

    public TienLenRules OtherRounds { get; }

    public int RakeBasisPoints { get; }

    /// <summary>The rules of a round: the opening round's, or the others'.</summary>
    public TienLenRules RulesOf(bool opening) => opening ? OpeningRound : OtherRounds;

    /// <summary>What the server holds of each of <paramref name="dealt"/> seats at the deal: the same for both sets (<see cref="TienLenRules.MaximumLoss"/>).</summary>
    public long HoldFor(long stake, int dealt) => OtherRounds.MaximumLoss(stake, dealt);
}

/// <summary>
/// The versions of Tiến Lên by canonical game id — the ONE place a game id picks the rules. The table (hold, deal, settlement and
/// rake) and the admin's replay of a round ask here, so that a round is never held under one version and settled or played again
/// under another.
/// </summary>
public static class TienLenVariants
{
    /// <summary>Sunwin's Tiến Lên Miền Nam: the bombs priced light, an opening round of its own (<see cref="LightBombsRules"/>).</summary>
    public const int LightBombsGameId = 1;

    /// <summary>The Hitclub and Go88 Tiến Lên Đếm Lá (their gid 1): the bombs priced heavy (<see cref="HeavyBombsRules"/>). 2000 + 1.</summary>
    public const int HeavyBombsGameId = 2001;

    /// <summary>The Hitclub and Go88 Tiến Lên Miền Nam (their gid 11): places paid in stakes (<see cref="StakeMultiplesRules"/>). 3000 + 1.</summary>
    public const int StakeMultiplesGameId = 3001;

    /// <summary>Every version, each id once.</summary>
    public static ImmutableArray<TienLenVariant> All { get; } =
    [
        new(LightBombsGameId, LightBombsRules.OpeningRound, LightBombsRules.OtherRounds, LightBombsRules.DefaultRakeBasisPoints),
        new(HeavyBombsGameId, HeavyBombsRules.Rules, HeavyBombsRules.Rules, HeavyBombsRules.DefaultRakeBasisPoints),
        new(StakeMultiplesGameId, StakeMultiplesRules.Rules, StakeMultiplesRules.Rules, StakeMultiplesRules.DefaultRakeBasisPoints),
    ];

    /// <summary>The version of a canonical game id; null for an id no version of Tiến Lên has.</summary>
    public static TienLenVariant? Find(int gameId)
    {
        foreach (var variant in All)
        {
            if (variant.GameId == gameId)
            {
                return variant;
            }
        }

        return null;
    }

    /// <summary>The version of a canonical game id. An id no version has THROWS: no version is assumed.</summary>
    public static TienLenVariant Of(int gameId) =>
        Find(gameId) ?? throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "No version of Tiến Lên has this game id.");
}
