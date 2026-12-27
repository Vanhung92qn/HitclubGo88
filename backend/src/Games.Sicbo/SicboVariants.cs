using System.Collections.Immutable;

namespace Games.Sicbo;

/// <summary>
/// A version of Sicbo under its canonical game id (docs/cong/README.md §5): the rules are the family's — the 52 gates
/// (<see cref="Gates"/>), what each pays (<see cref="Paytable"/>) and how a round settles (<see cref="RoundRules"/>) are
/// the same for every version. What a version brings is a set of VALUES: how long its phases last, the least it takes on a
/// gate, how much a gate holds, and whether it has the toad's bonus at all.
/// </summary>
/// <param name="GameId">The canonical id: what the database, the ledger and the admin know the version by.</param>
/// <param name="Schedule">How long each phase of its round lasts.</param>
/// <param name="MinimumStake">The least a gate takes from one player, whole coins.</param>
/// <param name="Limits">The most one player may hold on each gate (the client's <c>mxa</c>).</param>
/// <param name="Bonus">How often a round gives a winning gate a multiplier; <see cref="BonusOdds.Never"/> for a version without one.</param>
public sealed record SicboVariant(short GameId, RoundSchedule Schedule, long MinimumStake, GateLimits Limits, BonusOdds Bonus)
{
    /// <summary>Whether a round of this version can carry the toad's bonus at all: the frames of a version without one never mention it.</summary>
    public bool HasBonus => Bonus.ChanceBasisPoints > 0;

    /// <summary>
    /// How often each gate's rate rises at the close ("Tụ Phú Quý", <see cref="GateBonusDraw"/>);
    /// <see cref="GateBonusOdds.Never"/> for a version without it. A version has this or <see cref="Bonus"/>, never both.
    /// </summary>
    public GateBonusOdds RichGates { get; init; } = GateBonusOdds.Never;

    /// <summary>Whether a round of this version can carry a raised gate at all.</summary>
    public bool HasRichGates => RichGates.CanRise;

    /// <summary>The most this version multiplies a win by, for <see cref="RoundRules.MostReturned"/>: 88, 3 or 1.</summary>
    public int HighestBonusMultiple => HasBonus ? BonusMultipliers.Highest : HasRichGates ? GateBonusSteps.HighestMultiple : 1;

    /// <summary>
    /// The version commits to its dice written in brackets, <c>"[d1-d2-d3]"</c>, because that is what its client shows and
    /// copies (<see cref="Commitment.BracketedKeyRLength"/>). It changes the SPELLING of the commitment's visible half and
    /// nothing else: the hash is still <c>MD5(keyR + "|" + key)</c> and the dice are still in it, so the commitment binds
    /// exactly as before. Fixed at the open (<see cref="RoundDraw.Draw"/>) and never rewritten.
    /// </summary>
    public bool BracketedKeyR { get; init; }
}

/// <summary>
/// The versions of Sicbo by canonical game id — the ONE place a game id picks a version's values, as
/// <c>XiDachVariants</c> is for Xì Dách. The store, the host and the admin ask here, so a round is never played under one
/// version's values and told or settled under another's.
/// </summary>
public static class SicboVariants
{
    /// <summary>
    /// Sicbo "Tài Phú" (Sunwin, client gid 3979): the first version, and the one every measured value below was read
    /// from. No portal of this line serves it (its switch is closed); it is kept because the family's values are its.
    /// </summary>
    public const short TaiPhuGameId = 407;

    /// <summary>
    /// Sicbo Dragon, the gen-B clients' <c>ktek_rng_3998</c> (Hitclub, Go88): canonical id 2000 + 407
    /// (docs/cong/README.md §5, docs/cong/go88/KHAO-SAT-KTEK.md §8.3).
    /// </summary>
    public const short DragonGameId = 2407;

    /// <summary>
    /// Sicbo Super, the gen-B clients' <c>ktek_rng_3932</c>: the family's SECOND portal-only version, so 3000 + 407
    /// (docs/cong/go88/KHAO-SAT-KTEK.md §8.3).
    /// </summary>
    public const short SuperGameId = 3407;

    /// <summary>Tài Phú (407): the live Sunwin game's schedule, minimum, limits and bonus, measured on 2026-10-11.</summary>
    public static SicboVariant TaiPhu { get; } =
        new(TaiPhuGameId, RoundSchedule.Measured, MinimumStake: 1_000, GateLimits.Measured, BonusOdds.Approved);

    /// <summary>
    /// Sicbo Dragon (2407): the family's rules and paytable, its OWN gate ceilings (<see cref="GateLimits.Dragon"/>, read
    /// from its bundle's help popup), the least its client lets a player stake (Config3998.js:26-28 BETTING_VALUE.min
    /// 1,000), and NO bonus — the bundle has no gate bonus of any kind (docs/cong/go88/HOP-DONG-SICBO-DRAGON.md §11).
    /// The schedule is Tài Phú's measured one: nothing of the former operator's timing survives in the bundle, and the
    /// client counts down to whatever a frame's <c>nt</c> says (§3.2), so the round owns the lengths. Its commitment is
    /// written in brackets (<see cref="SicboVariant.BracketedKeyR"/>, contract §7.2-7.3).
    /// </summary>
    public static SicboVariant Dragon { get; } =
        new(DragonGameId, RoundSchedule.Measured, MinimumStake: 1_000, GateLimits.Dragon, BonusOdds.Never) { BracketedKeyR = true };

    /// <summary>
    /// Sicbo Super (3407): the family's rules and paytable, Dragon's gate ceilings and minimum (its own bundle prints no
    /// number of either — the help popup's rate and max-bet columns are blank art the client fills at runtime, and all 52
    /// max-bet labels in PopupHelp3932.prefab are the placeholder "200M"; the smallest chip its config offers is 1,000,
    /// Config3932.js:26-35 CHIPS.rob). What it brings of its own is <b>Tụ Phú Quý</b>
    /// (<see cref="GateBonusOdds.Super"/>, docs/cong/go88/THIET-KE-SICBO-SUPER.md §4) and no toad. Its commitment is not
    /// bracketed: 3932 lays the MD5 out as <c>MD5(key[0:keyI] + keyR + key[keyI:])</c> (T445/MD53932.js:131-146), which
    /// is its own package.
    /// </summary>
    public static SicboVariant Super { get; } =
        new(SuperGameId, RoundSchedule.Measured, MinimumStake: 1_000, GateLimits.Dragon, BonusOdds.Never)
        {
            RichGates = GateBonusOdds.Super,
        };

    /// <summary>Every version, each id once.</summary>
    public static ImmutableArray<SicboVariant> All { get; } = [TaiPhu, Dragon, Super];

    /// <summary>The version of a canonical game id; null for an id no version of Sicbo has.</summary>
    public static SicboVariant? Find(int gameId)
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
    public static SicboVariant Of(int gameId) =>
        Find(gameId) ?? throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "No version of Sicbo has this game id.");
}
