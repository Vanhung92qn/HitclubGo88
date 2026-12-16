using System.Globalization;
using Games.XocDia;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Sicbo;
using Platform.Protocol.XocDia.SevenGates;

namespace Platform.GameHost.Games.XocDia.SevenGates;

/// <summary>
/// The six tables' guests talk: the family's chatter (<see cref="XocDiaBotChatter"/>) at each of the six tables, in the words of
/// <see cref="XocDiaSevenGatesChatComposer"/>. Off unless the version's virtual table and its chat are both on (its version's
/// <see cref="XocDiaSevenGatesVersion.VirtualChatEnabledKey"/>). Only the guests in the table's seats speak
/// (<see cref="XocDiaSevenGatesSeating.SeatedGuests"/>), each under its own id: its line shows in its seat's bubble.
/// </summary>
internal sealed class XocDiaSevenGatesBotChatter : XocDiaBotChatter
{
    /// <param name="gameId">The version's gid: the bot settings its guests talk by.</param>
    /// <param name="tableOn">Whether the version's virtual table is on.</param>
    /// <param name="chatOn">Whether its chat is on, as configured: the bot settings' switch stands in for it.</param>
    /// <param name="perMinute">The lines a table's guests may say a minute, all together, as configured.</param>
    /// <param name="knobs">The game's bot settings in force: where they say nothing, the options.</param>
    public XocDiaSevenGatesBotChatter(short gameId, Func<bool> tableOn, bool chatOn, int perMinute, TimeProvider time, ILogger<XocDiaSevenGatesBotChatter> logger, IBotKnobs knobs)
        : base(tableOn, chatOn, perMinute, XocDiaSevenGatesWire.Stakes.Length, XocDiaSevenGatesChatVoice.Instance, time, logger, Random.Shared, knobs, gameId)
    {
    }

    /// <param name="gameId">The version's gid: the bot settings its guests talk by.</param>
    /// <param name="enabled">Whether the guests talk: the version's virtual table's switch and its chat's, both.</param>
    /// <param name="perMinute">The lines a table's guests may say a minute, all together.</param>
    /// <param name="random">No money depends on it: <see cref="Random"/> is right here.</param>
    /// <param name="knobs">The game's bot settings in force, if any.</param>
    internal XocDiaSevenGatesBotChatter(short gameId, bool enabled, int perMinute, TimeProvider time, ILogger logger, Random random, IBotKnobs? knobs = null)
        : base(() => enabled, enabled, perMinute, XocDiaSevenGatesWire.Stakes.Length, XocDiaSevenGatesChatVoice.Instance, time, logger, random, knobs, gameId)
    {
    }
}

/// <summary>
/// What a guest of the six tables' virtual table says: Sunwin's Xóc Đĩa client's quick lines and emotions (prefab_xocdia.prefab, the
/// chat popup's <c>text</c> and <c>emotions</c> — <c>emo_1</c> … <c>emo_16</c>, the node names it sends them as) — the words a
/// player of the table clicks — and a few calls of the gates, as Tứ Linh's guests make. It decides nothing and knows no state: a
/// call names only a gate the guest clicked, a won line is said only by a guest that won, a lost line by one that lost; an idle
/// line names no gate and nobody's luck.
/// </summary>
internal static class XocDiaSevenGatesChatComposer
{
    /// <summary>The client's emotions: <c>emo_1</c> … <c>emo_16</c>.</summary>
    public const int EmotionCount = 16;

    // The emotions by mood: emo_N plays assets/base-emotions/N.json, Sicbo's smiley N — so Sicbo's moods, of the first sixteen.
    public static IReadOnlyList<int> WinEmotions { get; } = OfTheClient(SicboChatComposer.WinEmotions);

    public static IReadOnlyList<int> LossEmotions { get; } = OfTheClient(SicboChatComposer.LossEmotions);

    public static IReadOnlyList<int> ThinkingEmotions { get; } = OfTheClient(SicboChatComposer.ThinkingEmotions);

    public static IReadOnlyList<int> IdleEmotions { get; } = OfTheClient(SicboChatComposer.IdleEmotions);

    // The client's nine quick lines, each in one pool: a line that boasts or mourns is said only by a guest that won, or lost.

    /// <summary>The client's quick lines a guest says at any time: of nobody's luck, of no gate.</summary>
    public static IReadOnlyList<string> IdleLines { get; } = ["Chơi khô máu luôn 😤", "Tất tay cho anh 🤭"];

    /// <summary>The client's quick lines of a guest that won.</summary>
    public static IReadOnlyList<string> WonLines { get; } = ["Nhà có điều kiện! 😌", "Chú còn non lắm 😎"];

    /// <summary>The client's quick lines of a guest that lost.</summary>
    public static IReadOnlyList<string> LostLines { get; } = ["Thôi xong 😭", "Trời không thương rồi 🥹", "Đen thế 🥲"];

    /// <summary>The client's quick line of a guest that just bet on Chẵn.</summary>
    public const string CallEven = "Chẵn đê 😎";

    /// <summary>The client's quick line of a guest that just bet on Lẻ.</summary>
    public const string CallOdd = "Lẻ nào 😀";

    /// <summary>A guest's call of the gate it just clicked — one of the table's six: what a player says as it bets.</summary>
    public static string Call(int gate, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        IReadOnlyList<string> calls = Gates.Of(gate) switch
        {
            Gate.Even => [CallEven, "Chẵn", "Chẵn đi anh em"],
            Gate.Odd => [CallOdd, "Lẻ", "Theo Lẻ"],
            Gate.FourRed => ["4 đỏ!", "Đỏ hết đi"],
            Gate.FourWhite => ["4 trắng!", "Trắng hết đi"],
            Gate.ThreeRed => ["3 đỏ 1 trắng"],
            Gate.ThreeWhite => ["3 trắng 1 đỏ"],
            _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "Not one of the classic table's six gates."),
        };
        return Pick(calls, random);
    }

    /// <summary>Words of a guest that won the round: the client has no line of Chẵn's win, so <paramref name="onEven"/> adds none.</summary>
    public static string Won(bool onEven, Random random) => Pick(WonLines, random);

    /// <summary>Words of a guest that lost the round: the client has no line of Lẻ's loss, so <paramref name="onOdd"/> adds none.</summary>
    public static string Lost(bool onOdd, Random random) => Pick(LostLines, random);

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

/// <summary>The words of <see cref="XocDiaSevenGatesChatComposer"/> as the family's chatter asks for them.</summary>
internal sealed class XocDiaSevenGatesChatVoice : IXocDiaChatVoice
{
    public static XocDiaSevenGatesChatVoice Instance { get; } = new();

    private XocDiaSevenGatesChatVoice()
    {
    }

    public IReadOnlyList<int> WinEmotions => XocDiaSevenGatesChatComposer.WinEmotions;

    public IReadOnlyList<int> LossEmotions => XocDiaSevenGatesChatComposer.LossEmotions;

    public IReadOnlyList<int> ThinkingEmotions => XocDiaSevenGatesChatComposer.ThinkingEmotions;

    public IReadOnlyList<int> IdleEmotions => XocDiaSevenGatesChatComposer.IdleEmotions;

    public string Call(int gate, Random random) => XocDiaSevenGatesChatComposer.Call(gate, random);

    public string Won(bool onEven, Random random) => XocDiaSevenGatesChatComposer.Won(onEven, random);

    public string Lost(bool onOdd, Random random) => XocDiaSevenGatesChatComposer.Lost(onOdd, random);

    public string Idle(Random random) => XocDiaSevenGatesChatComposer.Idle(random);

    public string Emotion(IReadOnlyList<int> mood, Random random) => XocDiaSevenGatesChatComposer.Emotion(mood, random);
}
