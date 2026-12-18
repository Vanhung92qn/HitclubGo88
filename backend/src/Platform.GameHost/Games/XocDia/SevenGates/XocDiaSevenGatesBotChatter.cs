using System.Globalization;
using Games.XocDia;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.XocDia.SevenGates;
using Platform.Protocol.XocDia.SevenGates;

namespace Platform.GameHost.Games.XocDia.SevenGates;

/// <summary>
/// The house rooms' guests talk: the family's chatter (<see cref="XocDiaBotChatter"/>) in each of the ten rooms — the players' tables have
/// no guest —, in the words of <see cref="XocDiaSevenGatesChatComposer"/>. Off unless the version's virtual table is on (its master switch,
/// <see cref="XocDiaSevenGatesVersion.BotsEnabledKey"/>, and names in the bot settings) and its row's <c>chat_on</c>. Only the guests in
/// the room's seats speak (<see cref="XocDiaSevenGatesSeating.SeatedGuests"/>), each under its own id: its line shows in its seat's bubble.
/// </summary>
internal sealed class XocDiaSevenGatesBotChatter : XocDiaBotChatter
{
    /// <param name="gameId">The version's gid: the bot settings its guests talk by.</param>
    /// <param name="tableOn">Whether the version's virtual table is on.</param>
    /// <param name="chatOn">Whether its chat is on without bot settings: the bot settings' switch stands in for it.</param>
    /// <param name="perMinute">The lines a room's guests may say a minute, all together, without bot settings.</param>
    /// <param name="knobs">The game's bot settings in force: where they say nothing, the options.</param>
    /// <param name="jackpotShown">Whether the Phoenix room shows "Hũ Phụng" (<see cref="XocDiaSevenGatesJackpot.On"/>): its guests then say the client's two jackpot lines too.</param>
    public XocDiaSevenGatesBotChatter(
        short gameId, Func<bool> tableOn, bool chatOn, int perMinute, TimeProvider time, ILogger<XocDiaSevenGatesBotChatter> logger, IBotKnobs knobs, bool jackpotShown)
        : base(tableOn, chatOn, perMinute, XocDiaSevenGatesWire.Rooms, XocDiaSevenGatesChatVoice.Of(jackpotShown), time, logger, Random.Shared, knobs, gameId)
    {
    }

    /// <param name="gameId">The version's gid: the bot settings its guests talk by.</param>
    /// <param name="enabled">Whether the guests talk: the version's virtual table's switch and its chat's, both.</param>
    /// <param name="perMinute">The lines a room's guests may say a minute, all together.</param>
    /// <param name="random">No money depends on it: <see cref="Random"/> is right here.</param>
    /// <param name="knobs">The game's bot settings in force, if any.</param>
    /// <param name="jackpotShown">Whether the Phoenix room shows "Hũ Phụng".</param>
    internal XocDiaSevenGatesBotChatter(
        short gameId, bool enabled, int perMinute, TimeProvider time, ILogger logger, Random random, IBotKnobs? knobs = null, bool jackpotShown = false)
        : base(() => enabled, enabled, perMinute, XocDiaSevenGatesWire.Rooms, XocDiaSevenGatesChatVoice.Of(jackpotShown), time, logger, random, knobs, gameId)
    {
    }
}

/// <summary>
/// What a guest of 2009's house rooms says: the generation-B client's quick lines — the 18 its chat popup offers in a room without a jackpot
/// (XocDiaController.ts:1463-1465, both portals alike), the words a player of the room clicks — and its emotions, sent as the popup sends
/// them: <c>:1</c> … <c>:12</c> (the popup's twelve buttons, ChatInGamePopup.prefab: <c>ChatEmoItem.onClickThis</c> sends each one's
/// custom data; the room shows them over the seat, GameController.ts:1134-1142 by ListChatIconConfig.ts:13-15) — and a few calls of the
/// gates the client has no line for. It decides nothing and knows no state: a call names only a gate the guest clicked, a won line is
/// said only by a guest that won, a lost line by one that lost; an idle line names no gate and nobody's luck. In a room that shows a
/// jackpot — Phụng, while "Hũ Phụng" runs — the client offers two more quick lines (<see cref="JackpotLines"/>, XocDiaController.ts:1464):
/// its guests say them idly too.
/// </summary>
internal static class XocDiaSevenGatesChatComposer
{
    /// <summary>The client's emotions a player clicks: <c>:1</c> … <c>:12</c>.</summary>
    public const int EmotionCount = 12;

    // The emotions by mood, by their faces (Spines/Emotion: the animation N the room plays for ":N"): 6, 11 and 12 grin, 8 grins slyly, 9
    // wears dark glasses and a cigar; 1 pleads, 10 cries; 3 and 4 frown, 5 zips its mouth; 2 laughs embarrassed, 7 is smug.

    public static IReadOnlyList<int> WinEmotions { get; } = [6, 8, 9, 11, 12];

    public static IReadOnlyList<int> LossEmotions { get; } = [1, 10, 5];

    public static IReadOnlyList<int> ThinkingEmotions { get; } = [3, 4, 7];

    public static IReadOnlyList<int> IdleEmotions { get; } = [2, 6, 7, 12];

    // The client's eighteen quick lines, each in one pool — or none: "Chẵn ơi, em ở đâu!" mourns a Chẵn that did not come, which the chatter
    // cannot tell from a loss elsewhere, so no guest says it.

    /// <summary>The client's quick lines a guest says at any time: of nobody's luck, of no gate.</summary>
    public static IReadOnlyList<string> IdleLines { get; } =
    [
        "Tất tay nào anh em!",
        "Cầu này khó quá. Đánh chậm lại nhé ae!",
        "Xin 1 tay chuẩn vị nào anh em",
        "Đm cầu ảo vãi",
    ];

    /// <summary>The client's two quick lines more in a room whose jackpot shows (XocDiaController.ts:1464): idle, of nobody's luck.</summary>
    public static IReadOnlyList<string> JackpotLines { get; } =
    [
        "Hũ ơi em ở đâu ?",
        "Mày chạy đâu cho thoát Hũ ơi",
    ];

    /// <summary>The client's quick lines of a guest that won.</summary>
    public static IReadOnlyList<string> WonLines { get; } =
    [
        "Bạc đỏ muốn thua cũng khó",
        "Ăn thông nhé bà con. Toàn chuẩn vị",
        "Tới cầu của tôi rồi nhé. Các ông theo tôi kiếm tiền",
        "Thời tới khó cản",
        "Đỏ rồi ae ơi",
    ];

    /// <summary>The client's quick lines of a guest that lost.</summary>
    public static IReadOnlyList<string> LostLines { get; } =
    [
        "Má! Bẻ cầu lại thua đau thật",
        "Đặt chẵn ra lẻ, đặt lẻ ra chẵn. Đời quá đen",
        "Gãy phát này đau quá",
        "1 ván thành vô sản luôn, đậu xanh !!!",
        "Moá lại sập cầu",
    ];

    /// <summary>The client's quick line of a guest that lost on Lẻ.</summary>
    public const string LostOnOdd = "Thôi rồi Lẻ ơi!";

    /// <summary>The client's quick line of a guest that just bet on Chẵn.</summary>
    public const string CallEven = "Chẵn đi ae";

    /// <summary>The client's quick line of a guest that just bet on Lẻ.</summary>
    public const string CallOdd = "Lẻ đi ae";

    /// <summary>A guest's call of the gate it just clicked, any of the seven: what a player says as it bets.</summary>
    public static string Call(int gate, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        IReadOnlyList<string> calls = Gates.Of(gate) switch
        {
            Gate.Even => [CallEven, "Chẵn"],
            Gate.Odd => [CallOdd, "Lẻ"],
            Gate.FourRed => ["4 đỏ!", "Đỏ hết đi"],
            Gate.FourWhite => ["4 trắng!", "Trắng hết đi"],
            Gate.ThreeRed => ["3 đỏ 1 trắng"],
            Gate.ThreeWhite => ["3 trắng 1 đỏ"],
            Gate.DoublePair => ["Sấp đôi!", "2 đỏ 2 trắng"],
            _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "Not one of the seven gates."),
        };
        return Pick(calls, random);
    }

    /// <summary>Words of a guest that won the round: the client has no line of Chẵn's win, so <paramref name="onEven"/> adds none.</summary>
    public static string Won(bool onEven, Random random) => Pick(WonLines, random);

    /// <summary>Words of a guest that lost the round — its loss on Lẻ, too, when it lost there (<paramref name="onOdd"/>).</summary>
    public static string Lost(bool onOdd, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        return onOdd && random.Next(LostLines.Count + 1) == 0 ? LostOnOdd : Pick(LostLines, random);
    }

    /// <summary>A guest's idle line: one of the client's quick lines that name no gate — with the jackpot's two where its room shows one.</summary>
    public static string Idle(bool jackpotShown, Random random) => Pick(jackpotShown ? [.. IdleLines, .. JackpotLines] : IdleLines, random);

    /// <summary>One of <paramref name="mood"/>'s emotions, as the client sends one: <c>:N</c>.</summary>
    public static string Emotion(IReadOnlyList<int> mood, Random random)
    {
        ArgumentNullException.ThrowIfNull(mood);
        ArgumentNullException.ThrowIfNull(random);
        return ":" + mood[random.Next(mood.Count)].ToString(CultureInfo.InvariantCulture);
    }

    private static string Pick(IReadOnlyList<string> lines, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        return lines[random.Next(lines.Count)];
    }
}

/// <summary>The words of <see cref="XocDiaSevenGatesChatComposer"/> as the family's chatter asks for them.</summary>
internal sealed class XocDiaSevenGatesChatVoice : IXocDiaChatVoice
{
    private static readonly XocDiaSevenGatesChatVoice Plain = new(null);

    private static readonly XocDiaSevenGatesChatVoice WithJackpot = new(XocDiaSevenGatesJackpotRoom.Room);

    private readonly int? _jackpotRoom;

    private XocDiaSevenGatesChatVoice(int? jackpotRoom)
    {
        _jackpotRoom = jackpotRoom;
    }

    /// <summary>The words of the version's guests: the Phoenix room's with the jackpot's two lines when it shows "Hũ Phụng".</summary>
    public static XocDiaSevenGatesChatVoice Of(bool jackpotShown) => jackpotShown ? WithJackpot : Plain;

    public IReadOnlyList<int> WinEmotions => XocDiaSevenGatesChatComposer.WinEmotions;

    public IReadOnlyList<int> LossEmotions => XocDiaSevenGatesChatComposer.LossEmotions;

    public IReadOnlyList<int> ThinkingEmotions => XocDiaSevenGatesChatComposer.ThinkingEmotions;

    public IReadOnlyList<int> IdleEmotions => XocDiaSevenGatesChatComposer.IdleEmotions;

    public string Call(int gate, Random random) => XocDiaSevenGatesChatComposer.Call(gate, random);

    public string Won(bool onEven, Random random) => XocDiaSevenGatesChatComposer.Won(onEven, random);

    public string Lost(bool onOdd, Random random) => XocDiaSevenGatesChatComposer.Lost(onOdd, random);

    public string Idle(int room, Random random) => XocDiaSevenGatesChatComposer.Idle(room == _jackpotRoom, random);

    public string Emotion(IReadOnlyList<int> mood, Random random) => XocDiaSevenGatesChatComposer.Emotion(mood, random);
}
