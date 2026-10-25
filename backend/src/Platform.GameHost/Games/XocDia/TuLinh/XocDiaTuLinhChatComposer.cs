using System.Globalization;
using Games.XocDia;
using Platform.GameHost.Games.Sicbo;

namespace Platform.GameHost.Games.XocDia.TuLinh;

/// <summary>
/// What a guest of the virtual table says (owner, 2026-10-15: bot chat, as Sicbo's): the Tứ Linh client's own quick lines and
/// emotions (prefab_xdtl.prefab, XocDiaTuLinhUserChatPopup <c>text</c> and <c>emotions</c>) — the words a player of the room
/// clicks — and a few calls of the gates. The client's lines about the jackpot are left out: v1 has no jackpot.
/// <para>
/// It decides nothing and knows no state: <see cref="XocDiaTuLinhBotChatter"/> asks for a call only of a gate the guest clicked, a
/// won line only of a guest that won. So nothing here claims what a player could see is false: a call names its gate and no
/// other, never the size of the stake; a won line names Chẵn only for a guest Chẵn paid, a lost line Lẻ only for one that
/// lost on Lẻ; an idle line names no gate.
/// </para>
/// </summary>
internal static class XocDiaTuLinhChatComposer
{
    /// <summary>The client's emotions: <c>emo_1</c> … <c>emo_16</c>, the node names it sends them as, shown as a bubble.</summary>
    public const int EmotionCount = 16;

    // The emotions by mood. emo_N plays assets/base-emotions/N.json: Sicbo's smiley N, the same bones and slots
    // (cc-common/cc30-lobby-999/data/clientData4/smiley/N.json) — so Sicbo's moods, read off their pictures, of the first sixteen.
    public static IReadOnlyList<int> WinEmotions { get; } = OfTheClient(SicboChatComposer.WinEmotions);

    public static IReadOnlyList<int> LossEmotions { get; } = OfTheClient(SicboChatComposer.LossEmotions);

    public static IReadOnlyList<int> ThinkingEmotions { get; } = OfTheClient(SicboChatComposer.ThinkingEmotions);

    public static IReadOnlyList<int> IdleEmotions { get; } = OfTheClient(SicboChatComposer.IdleEmotions);

    // The client's eight quick lines that are not of the jackpot, each in one pool: a line that boasts of a win, or mourns a
    // loss, is said only by a guest that won, or lost — never idly, a moment after the round paid it the other way.

    /// <summary>The client's quick lines a guest says at any time: of nobody's luck.</summary>
    public static IReadOnlyList<string> IdleLines { get; } = ["Bẻ cầu nào anh em 😉", "Xin củ tam thất 😘"];

    /// <summary>The client's quick lines of a guest that won.</summary>
    public static IReadOnlyList<string> WonLines { get; } = ["Mang tiền về cho mẹ 😎"];

    /// <summary>The client's quick lines of a guest that lost.</summary>
    public static IReadOnlyList<string> LostLines { get; } = ["Toang rồi bu ạ 😭", "Xin là xin vĩnh biệt cụ 😅", "Còn thở là còn gỡ 😤"];

    /// <summary>The client's quick line of a guest that won on Chẵn.</summary>
    public const string WonOnEven = "Nhà tôi ba đời đặt Chẵn 😎";

    /// <summary>The client's quick line of a guest that lost on Lẻ.</summary>
    public const string LostOnOdd = "Thôi rồi Lẻ ơi 😔";

    /// <summary>A guest's call of the gate it just clicked: what a player says as it bets.</summary>
    public static string Call(int gate, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        IReadOnlyList<string> calls = Gates.Of(gate) switch
        {
            Gate.Even => ["Chẵn", "Chẵn đi anh em", WonOnEven],
            Gate.Odd => ["Lẻ", "Lẻ nào", "Theo Lẻ"],
            Gate.FourRed => ["4 đỏ!", "Đỏ hết đi"],
            Gate.FourWhite => ["4 trắng!", "Trắng hết đi"],
            Gate.ThreeRed => ["3 đỏ 1 trắng"],
            Gate.ThreeWhite => ["3 trắng 1 đỏ"],
            Gate.DoublePair => ["Sấp đôi đi"],
            _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "Not a gate."),
        };
        return Pick(calls, random);
    }

    /// <summary>Words of a guest that won the round — of Chẵn too when it took Chẵn and Chẵn won (<paramref name="onEven"/>).</summary>
    public static string Won(bool onEven, Random random) => Pick(onEven ? [.. WonLines, WonOnEven] : WonLines, random);

    /// <summary>Words of a guest that lost the round — of Lẻ too when it took Lẻ and Lẻ lost (<paramref name="onOdd"/>).</summary>
    public static string Lost(bool onOdd, Random random) => Pick(onOdd ? [.. LostLines, LostOnOdd] : LostLines, random);

    /// <summary>A guest's idle line: one of the client's quick lines that name no gate.</summary>
    public static string Idle(Random random) => Pick(IdleLines, random);

    /// <summary>One of <paramref name="mood"/>'s emotions, as the client sends one: <c>emo_N</c>.</summary>
    public static string Emotion(IReadOnlyList<int> mood, Random random)
    {
        ArgumentNullException.ThrowIfNull(mood);
        ArgumentNullException.ThrowIfNull(random);
        return "emo_" + mood[random.Next(mood.Count)].ToString(CultureInfo.InvariantCulture);
    }

    private static int[] OfTheClient(IReadOnlyList<int> mood) => [.. mood.Where(emotion => emotion <= EmotionCount)];

    private static string Pick(IReadOnlyList<string> lines, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        return lines[random.Next(lines.Count)];
    }
}

/// <summary>The Tứ Linh client's words as the family's chatter asks for them (<see cref="XocDiaTuLinhChatComposer"/>).</summary>
internal sealed class XocDiaTuLinhChatVoice : IXocDiaChatVoice
{
    public static XocDiaTuLinhChatVoice Instance { get; } = new();

    private XocDiaTuLinhChatVoice()
    {
    }

    public IReadOnlyList<int> WinEmotions => XocDiaTuLinhChatComposer.WinEmotions;

    public IReadOnlyList<int> LossEmotions => XocDiaTuLinhChatComposer.LossEmotions;

    public IReadOnlyList<int> ThinkingEmotions => XocDiaTuLinhChatComposer.ThinkingEmotions;

    public IReadOnlyList<int> IdleEmotions => XocDiaTuLinhChatComposer.IdleEmotions;

    public string Call(int gate, Random random) => XocDiaTuLinhChatComposer.Call(gate, random);

    public string Won(bool onEven, Random random) => XocDiaTuLinhChatComposer.Won(onEven, random);

    public string Lost(bool onOdd, Random random) => XocDiaTuLinhChatComposer.Lost(onOdd, random);

    public string Idle(Random random) => XocDiaTuLinhChatComposer.Idle(random);

    public string Emotion(IReadOnlyList<int> mood, Random random) => XocDiaTuLinhChatComposer.Emotion(mood, random);
}
