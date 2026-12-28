using System.Globalization;
using Games.RongHo.Ktek;
using Platform.Protocol.RongHo.Ktek;

namespace Platform.GameHost.Games.RongHo.Ktek;

/// <summary>
/// What a guest of the 3919 table says: the family's words (<see cref="RongHoChatComposer"/>) over this bundle's own board —
/// nineteen gates, so the calls name Rồng tài, Hổ bích and the rest — and the bundle's own smileys, <c>"Emotion_N"</c> with
/// N from 1 to <see cref="RongHoKtekWire.TotalEmotions"/> (BTPlayerControl3919.js:431-457 splits the line on "_" and takes
/// <c>smileys[N - 1]</c>; Config3919.js:355 TOTAL_SMILEY is 14, not the thirty of the Sunwin bundles).
/// <para>
/// It decides nothing and knows no state: <see cref="RongHoKtekBotChatter"/> asks for a call only of a gate the guest took,
/// a win only of a guest that won. A call names its gate and never the size of the stake; the won, lost and idle words name
/// no gate; no line speaks of a jackpot, which this game has none of.
/// </para>
/// </summary>
internal static class RongHoKtekChatComposer
{
    // The smileys of this bundle, by mood: 1 to 14, each the animation of the same number (BTPlayerControl3919.js:457).
    public static readonly IReadOnlyList<int> WinEmotions = [1, 4, 7, 11];
    public static readonly IReadOnlyList<int> LossEmotions = [2, 6, 9, 13];
    public static readonly IReadOnlyList<int> ThinkingEmotions = [5, 10];
    public static readonly IReadOnlyList<int> IdleEmotions = [3, 8, 12, 14];

    /// <summary>The idle words a guest of this table reaches for: the family's.</summary>
    public static readonly IReadOnlyList<string> IdleWords = RongHoChatComposer.IdleWords;

    /// <summary>A call of gate <paramref name="gateId"/> (1–19): its name, often with a word before or after it.</summary>
    public static string Call(int gateId, bool slang, Random random) =>
        RongHoChatComposer.Call(NamesOf(RongHoKtekGates.Of(gateId)), slang, random);

    /// <summary>Words of a guest that won the round.</summary>
    public static string Won(bool slang, Random random) => RongHoChatComposer.Won(slang, random);

    /// <summary>Words of a guest that lost the round.</summary>
    public static string Lost(bool slang, Random random) => RongHoChatComposer.Lost(slang, random);

    /// <summary>An idle word: a greeting, a laugh, a wish — never a claim about the table.</summary>
    public static string Idle(bool slang, Random random) => RongHoChatComposer.Idle(IdleWords, slang, random);

    /// <summary>One of <paramref name="mood"/>'s smileys, as the client sends one: "Emotion_N" (BTPlayerControl3919.js:433-436).</summary>
    public static string Emotion(IReadOnlyList<int> mood, Random random)
    {
        ArgumentNullException.ThrowIfNull(mood);
        ArgumentNullException.ThrowIfNull(random);
        return RongHoKtekWire.EmotionPrefix + mood[random.Next(mood.Count)].ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The ways players name a gate of this board, its plain name first (GameDefine3919.js:18-38 MAP_GATE_ID; the suits as
    /// players say them: cơ, rô, tép, bích).
    /// </summary>
    internal static string[] NamesOf(RongHoKtekGate gate) => gate switch
    {
        RongHoKtekGate.Dragon => ["Rồng", "con rồng", "cửa rồng"],
        RongHoKtekGate.Tiger => ["Hổ", "con hổ", "cửa hổ"],
        RongHoKtekGate.Tie => ["Hòa", "cửa hòa"],
        RongHoKtekGate.DragonBlack => ["Rồng đen", "rồng đen"],
        RongHoKtekGate.DragonRed => ["Rồng đỏ", "rồng đỏ"],
        RongHoKtekGate.TigerBlack => ["Hổ đen", "hổ đen"],
        RongHoKtekGate.TigerRed => ["Hổ đỏ", "hổ đỏ"],
        RongHoKtekGate.DragonHigh => ["Rồng tài", "tài rồng"],
        RongHoKtekGate.DragonLow => ["Rồng xỉu", "xỉu rồng"],
        RongHoKtekGate.TigerHigh => ["Hổ tài", "tài hổ"],
        RongHoKtekGate.TigerLow => ["Hổ xỉu", "xỉu hổ"],
        RongHoKtekGate.DragonHeart => ["Rồng cơ", "rồng chất cơ"],
        RongHoKtekGate.TigerHeart => ["Hổ cơ", "hổ chất cơ"],
        RongHoKtekGate.DragonDiamond => ["Rồng rô", "rồng chất rô"],
        RongHoKtekGate.TigerDiamond => ["Hổ rô", "hổ chất rô"],
        RongHoKtekGate.DragonClub => ["Rồng tép", "rồng chất tép"],
        RongHoKtekGate.TigerClub => ["Hổ tép", "hổ chất tép"],
        RongHoKtekGate.DragonSpade => ["Rồng bích", "rồng chất bích"],
        RongHoKtekGate.TigerSpade => ["Hổ bích", "hổ chất bích"],
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "A gate id is 1 to 19."),
    };
}
