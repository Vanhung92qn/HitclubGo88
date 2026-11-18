using System.Globalization;

namespace Games.RongHo.Live;

/// <summary>
/// One card as Rồng Hổ Live's page names it: <c>s&lt;suit&gt;v&lt;value&gt;</c>, suit 1..4 and value 1 (ace, the lowest) to 13 (king) — the name
/// of its sprite (c5-rongho-livestream Data/assets_brand_s/Sprites/Popup/s1v1.png … s4v13.png; r000/C5_RHLSpriteFrameController.ts:61-63).
/// </summary>
public readonly record struct RongHoLiveCard
{
    public const int Suits = 4;

    public const int Values = 13;

    public RongHoLiveCard(int suit, int value)
    {
        Suit = suit is >= 1 and <= Suits ? suit : throw new ArgumentOutOfRangeException(nameof(suit), suit, "A suit is 1 to 4.");
        Value = value is >= 1 and <= Values ? value : throw new ArgumentOutOfRangeException(nameof(value), value, "A value is 1 (ace) to 13 (king).");
    }

    public int Suit { get; }

    public int Value { get; }

    /// <summary>The card as the page names its sprite, e.g. <c>s1v10</c>.</summary>
    public string Wire() => string.Create(CultureInfo.InvariantCulture, $"s{Suit}v{Value}");

    public override string ToString() => Wire();

    /// <summary>The card a sprite name names, exactly (lower case, no leading zero, nothing around it); false for anything else.</summary>
    public static bool TryRead(string? wire, out RongHoLiveCard card)
    {
        card = default;
        if (wire is null || wire.Length is < 4 or > 5 || wire[0] != 's' || wire[2] != 'v')
        {
            return false;
        }

        var suit = wire[1] - '0';
        var digits = wire.AsSpan(3);
        if (suit is < 1 or > Suits || digits[0] == '0' || !int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            || value is < 1 or > Values)
        {
            return false;
        }

        card = new RongHoLiveCard(suit, value);
        return true;
    }
}

/// <summary>
/// The two cards of a Rồng Hổ Live round, where the Dealer said them: only the long form of a history row (<c>dragon-s1v10:s1v9</c>, the
/// Dragon's card then the Tiger's — the page's own reading, r001/StringHelper.ts:103-110), which the round mirror keeps in its <c>result</c>
/// column for a few rounds (docs/HOP-DONG-RONG-HO-LIVE.md §9). Never money: the gate decides every bet. Read only to draw the two cards of the
/// bet history, and only when they are the cards of the result that was settled. Pure.
/// </summary>
public static class RongHoLiveCards
{
    /// <summary>
    /// Who wins with <paramref name="dragon"/> against <paramref name="tiger"/>: the higher value (ace lowest, king highest — the guide's
    /// "A &lt; 2 &lt; … &lt; K"), else a tie, suited when the suits are one too.
    /// </summary>
    public static RongHoLiveGate WinnerOf(RongHoLiveCard dragon, RongHoLiveCard tiger) =>
        dragon.Value > tiger.Value ? RongHoLiveGate.Dragon
        : dragon.Value < tiger.Value ? RongHoLiveGate.Tiger
        : dragon.Suit == tiger.Suit ? RongHoLiveGate.SuitedTie
        : RongHoLiveGate.Tie;

    /// <summary>
    /// The two cards of a long result <c>&lt;gate&gt;-&lt;dragon&gt;:&lt;tiger&gt;</c>, when it is exactly that and its cards win its own gate;
    /// false for anything else (the short form, a malformed card, cards that do not win the gate it names) — no card is ever drawn on a guess.
    /// </summary>
    public static bool TryRead(string? longResult, out RongHoLiveGate winner, out RongHoLiveCard dragon, out RongHoLiveCard tiger)
    {
        winner = default;
        dragon = default;
        tiger = default;
        if (longResult is null || longResult.Length > RongHoLiveGates.MostResultLength + 12)
        {
            return false;
        }

        var dash = longResult.IndexOf('-', StringComparison.Ordinal);
        var colon = longResult.IndexOf(':', StringComparison.Ordinal);
        if (dash < 0 || colon < dash
            || !RongHoLiveGates.TryGate(longResult[..dash], out var named)
            || !RongHoLiveCard.TryRead(longResult[(dash + 1)..colon], out var first)
            || !RongHoLiveCard.TryRead(longResult[(colon + 1)..], out var second)
            || WinnerOf(first, second) != named)
        {
            return false;
        }

        (winner, dragon, tiger) = (named, first, second);
        return true;
    }
}
