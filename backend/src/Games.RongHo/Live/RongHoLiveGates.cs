namespace Games.RongHo.Live;

/// <summary>
/// A gate of Rồng Hổ Live (gid 320), valued as the live money layer stores a bet on it (<c>game.live_bet.gate</c>, 1..999): the page's own
/// enum order plus one (c5-rongho-livestream r002/C5_RHLDefine.ts:50-55: dragon 0, tiger 1, tie 2, suited_tie 3). Not the family's
/// <see cref="Gate"/>: this version has no colour gates, and a suited tie is a gate of its own.
/// </summary>
public enum RongHoLiveGate : short
{
    /// <summary>Rồng: the Dragon's card is higher.</summary>
    Dragon = 1,

    /// <summary>Hổ: the Tiger's card is higher.</summary>
    Tiger = 2,

    /// <summary>Hoà: the two cards are of one value (a suited tie is one too).</summary>
    Tie = 3,

    /// <summary>Hoà đồng hoa: the two cards are of one value and one suit.</summary>
    SuitedTie = 4,
}

/// <summary>
/// The four gates of Rồng Hổ Live as its C5 page names them on the wire and says them, and the Dealer's result as the live round mirror
/// keeps it: the winning gate's wire name alone (<c>dragon</c>, <c>tiger</c>, <c>tie</c>, <c>suited_tie</c>; docs/THIET-KE-LIVE.md §4.3, V354;
/// measured on prod 2026-11-16: 0 of 8 714 results in another form). The page compares these names exactly (r000/C5_RHLViewController.ts:
/// 641-658, r000/C5_RHLHistoryBetViewController.ts:97-111). Pure.
/// </summary>
public static class RongHoLiveGates
{
    /// <summary>The longest wire name (<c>suited_tie</c>): a longer result is no result of this game.</summary>
    public const int MostResultLength = 10;

    /// <summary>Every gate, in stored order.</summary>
    public static IReadOnlyList<RongHoLiveGate> All { get; } =
        [RongHoLiveGate.Dragon, RongHoLiveGate.Tiger, RongHoLiveGate.Tie, RongHoLiveGate.SuitedTie];

    /// <summary>Each gate's wire name, by gate − 1 (r002/C5_RHLDefine.ts:50-55).</summary>
    public static IReadOnlyList<string> WireNames { get; } = ["dragon", "tiger", "tie", "suited_tie"];

    /// <summary>
    /// Each gate's Vietnamese name, by gate − 1, as the page's own bet history says it (r000/C5_RHLHistoryBetItemViewController.ts:104-107).
    /// </summary>
    public static IReadOnlyList<string> Words { get; } = ["Rồng", "Hổ", "Hoà", "Hoà đồng hoa"];

    /// <summary>The stored value of <paramref name="gate"/> (1..4).</summary>
    public static short IdOf(RongHoLiveGate gate) => (short)(Index(gate) + 1);

    /// <summary>The wire name of <paramref name="gate"/>.</summary>
    public static string NameOf(RongHoLiveGate gate) => WireNames[Index(gate)];

    /// <summary>The Vietnamese name of <paramref name="gate"/>.</summary>
    public static string WordOf(RongHoLiveGate gate) => Words[Index(gate)];

    /// <summary>The gate a wire name names, compared exactly (lower case, nothing around it); false for anything else.</summary>
    public static bool TryGate(string? name, out RongHoLiveGate gate)
    {
        for (var i = 0; i < WireNames.Count; i++)
        {
            if (string.Equals(WireNames[i], name, StringComparison.Ordinal))
            {
                gate = All[i];
                return true;
            }
        }

        gate = default;
        return false;
    }

    /// <summary>The gate a stored value stands for; false for a value that is not one of the four.</summary>
    public static bool TryGateOfId(short id, out RongHoLiveGate gate)
    {
        if (id is >= 1 and <= 4)
        {
            gate = (RongHoLiveGate)id;
            return true;
        }

        gate = default;
        return false;
    }

    /// <summary>
    /// The winning gate of a Dealer result as <c>game.live_round.result_raw</c> keeps it — exactly one of the four wire names. Null for
    /// anything else (the long form with cards, another case, spaces): never read on a guess.
    /// </summary>
    public static RongHoLiveGate? WinnerOf(string? resultRaw) =>
        resultRaw is { Length: <= MostResultLength } && TryGate(resultRaw, out var gate) ? gate : null;

    private static int Index(RongHoLiveGate gate) =>
        gate is >= RongHoLiveGate.Dragon and <= RongHoLiveGate.SuitedTie
            ? (int)gate - 1
            : throw new ArgumentOutOfRangeException(nameof(gate), gate, "A Rồng Hổ Live gate is 1 to 4.");
}
