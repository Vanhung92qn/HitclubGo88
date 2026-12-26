using System.Globalization;
using Games.BauCua;
using Platform.GameHost.Games.Bots;

namespace Platform.GameHost.Games.BauCua;

/// <summary>
/// What a guest of a Bầu Cua table says as a person types it (the owner, 2026-12-26: "bot chat như người gõ thật"): the family's words
/// (<see cref="BauCuaChatComposer"/>), and lines about what the table shows everybody — the animal the guest just took, the one that paid
/// it or lost it its money, what the soi cầu runs on (<see cref="BauCuaRoad"/>), the hũ where the room shows one —, written in the
/// guest's own hand (<see cref="ChatHand"/>). Never one of the client's quick lines (<see cref="BauCuaChatVoice.IsClientLine"/>), never
/// an amount. No state but the random source, which the caller guards.
/// </summary>
internal sealed class BauCuaGuestLines(BauCuaChatVoice voice, Random random)
{
    /// <summary>The longest line a guest says: short, as a line typed between two bets is.</summary>
    public const int MostLength = 45;

    // The draws a line gets to fit before the guest says nothing.
    private const int Attempts = 8;

    // Of a call or an idle line, how often it speaks of the soi cầu when the soi cầu shows something (per cent).
    private const int RoadShare = 40;

    // Of a won or a lost line, how often it names the animal (per cent).
    private const int OnGateShare = 45;

    // Of an idle line, how often it speaks of the hũ where the room shows one (per cent).
    private const int JackpotShare = 25;

    // Of an idle line, how often it speaks of a cell the round lit where the table shows some (per cent): the brightest thing on the
    // screen between the close and the bowl, so oftener than the hũ.
    private const int LitShare = 55;

    // A cell whose profit is this or more is a big one: the table says so (the B table's lines go to 50).
    private const int BigPayout = 20;

    // {0}: the animal the guest just took, which the last rounds all showed; {1}: how many rounds.
    private static readonly string[] RideForms =
    [
        "{0} đang bệt cứ theo", "đang bệt {0} mà", "ôm bệt {0}", "đu {0} tiếp", "còn {0} nữa", "{0} chưa gãy đâu", "bệt thì theo thôi {0}",
        "cứ {0} mà táng", "{0} {1} ván rồi vẫn theo",
    ];

    // {0}: the animal the guest just took, which no round has shown for {1} rounds.
    private static readonly string[] OverdueForms =
    [
        "{0} lâu ko ra rồi", "phải ra {0} rồi chứ", "{1} ván ko {0} rồi", "đến lúc {0} rồi", "nuôi {0} {1} ván rồi", "{0} gan quá nuôi tiếp",
        "kiểu gì cũng tới {0}", "đợi {0} dài cổ",
    ];

    // {0}: the animal that paid the guest.
    private static readonly string[] WonOnForms =
    [
        "ăn {0} rồi", "{0} về", "trúng {0}", "{0} đẹp", "biết ngay {0}", "{0} ngon", "{0} chuẩn bài", "đã bảo {0} mà", "cảm ơn {0}", "yêu {0}",
        "{0} cứu tôi", "{0} thật kìa", "{0} rồi nhé", "{0} ko phụ lòng", "mát tay {0}",
    ];

    // {0}: the animal that paid the guest, on two dice or three.
    private static readonly string[] WonDoubleForms = ["2 {0} luôn", "đôi {0} phê thật", "{0} ra đôi kìa", "ối 2 {0}", "{0} về cả đôi", "ăn đôi {0}"];
    private static readonly string[] WonTripleForms = ["3 {0} luôn", "ối 3 {0}", "{0} ra cả 3 kìa", "bão {0} rồi", "3 {0} mơ à", "nguyên bát {0}"];

    // {0}: the animal the guest lost the most on.
    private static readonly string[] LostOnForms =
    [
        "{0} ơi là {0}", "tin {0} mà toang", "{0} phản rồi", "{0} đâu rồi", "theo {0} là tạch", "ko ra {0} à", "{0} chạy đâu mất",
        "mất niềm tin vào {0}", "bỏ {0} thôi", "{0} hại tôi", "thua vì {0}", "đặt {0} là nó trốn", "{0} chơi mình rồi", "nuôi {0} mỏi tay",
    ];

    // The soi cầu, said only when it shows it. {0}: the animal; {1}: how many rounds.
    private static readonly string[] StreakForms =
    [
        "{0} {1} ván liền", "bệt {0} kìa", "{0} về hoài", "lại {0} nữa à", "{0} bệt dài phết", "{1} ván liền có {0}", "ai còn ôm {0} ko",
        "cầu {0} đẹp", "{0} chưa chịu gãy", "con {0} đang nóng",
    ];

    private static readonly string[] AbsentForms =
    [
        "{0} đâu mất tiêu", "{1} ván ko thấy {0}", "{0} trốn kỹ thế", "bao giờ mới ra {0}", "ai nuôi {0} chưa", "{0} ngủ quên rồi", "lâu ko thấy {0}",
        "{0} nghỉ phép rồi à",
    ];

    private static readonly string[] RepeatedForms = ["vừa ra {1} {0} kìa", "{1} {0} luôn ghê", "ai dính {1} {0} ko", "ván trước {1} {0} mà"];

    // A cell the round lit, said only while the table shows them. {0}: its animal; {1}: its profit per coin.
    private static readonly string[] LitForms =
    [
        "{0} x{1} kìa", "sáng {0} x{1} rồi", "ô {0} x{1} ngon", "{0} đang sáng x{1}", "thưởng {0} x{1} luôn", "x{1} ở {0} đấy",
        "ai ôm {0} x{1} ko", "{0} x{1} mà tôi ko vào", "tiếc {0} x{1}", "lạy {0} x{1}", "ra {0} đi x{1}", "cầu {0} x{1} nổ phát",
        "{0} x{1} về đi", "mong {0} x{1}", "nãy ko vào {0} x{1}",
    ];

    // A lit cell whose profit is big. {0}: its animal; {1}: its profit.
    private static readonly string[] BigLitForms =
    [
        "{0} x{1} to thế", "ối {0} x{1}", "x{1} luôn hả", "{0} x{1} khủng", "x{1} {0} điên thật", "chưa thấy x{1} bao giờ",
        "{0} x{1} là ăn đậm", "x{1} mà ra {0} thì giàu",
    ];

    // A guest the round paid through a cell on its animal. {0}: the animal; {1}: the cell's profit.
    private static readonly string[] WonBonusForms =
    [
        "ăn thưởng {0} x{1}", "trúng ô {0} x{1}", "x{1} {0} về rồi", "ăn x{1} luôn", "{0} x{1} vào tay tôi", "ôm {0} x{1} ngon quá",
        "dính ô {0} x{1}", "x{1} thật rồi", "{0} x{1} đúng bài", "được ô thưởng {0}",
    ];

    private static readonly string[] JackpotForms =
    [
        "hũ to phết", "hũ béo quá", "nổ hũ đi", "hũ nổ phát cho ấm", "bao giờ nổ hũ đây", "nuôi hũ hoài", "canh hũ thôi", "dính hũ phát là nghỉ",
        "hũ này về tay ai đây", "mơ trúng hũ", "ngồi đây vì cái hũ", "thèm hũ quá", "ai ăn hũ bao giờ chưa", "hũ ơi về với anh", "nổ hũ chia đều ae",
        "hũ vẫn đang tăng", "nhìn hũ mà thèm", "hũ nổ con nào đây", "có ai săn hũ ko", "4 con giống nhau khó thật", "hũ lên nhanh ghê",
    ];

    // {0}: the animal the hũ just popped on.
    private static readonly string[] PoppedForms =
    [
        "nổ hũ rồi", "nổ hũ kìa", "hũ nổ {0} kìa", "ối nổ hũ", "nổ {0} rồi", "4 {0} kìa", "ai ăn hũ thế", "hũ nổ thật kìa", "ai đặt {0} trúng rồi",
        "tiếc ko vào {0}", "chúc mừng mấy bác {0}", "đỉnh quá nổ hũ {0}", "vừa nói xong nổ luôn", "biết thế vào {0}",
    ];

    /// <summary>A call of <paramref name="gate"/>, the animal the guest just put the most on; null when no draw fits.</summary>
    public string? Call(long guestId, int gate, BauCuaRoad road) => Written(guestId, hand =>
    {
        if (random.Next(100) < RoadShare)
        {
            if (road.Streak is { } streak && streak.Gate == gate)
            {
                return Fill(RideForms, gate, streak.Rounds);
            }

            if (road.Absent is { } absent && absent.Gate == gate)
            {
                return Fill(OverdueForms, gate, absent.Rounds);
            }
        }

        return BauCuaChatComposer.Call(gate, hand.Slang, random);
    });

    /// <summary>
    /// Words of a guest the round paid more than it staked; <paramref name="gate"/> the animal that paid it the most and
    /// <paramref name="shown"/> on how many dice, when known, <paramref name="bonusPayout"/> the profit of the cell that paid it there
    /// (0: no cell did).
    /// </summary>
    public string? Won(long guestId, int? gate, int shown, int bonusPayout = 0) => Written(guestId, hand =>
        gate is { } on && random.Next(100) < OnGateShare
            ? Fill(bonusPayout > 0 ? WonBonusForms : shown switch { >= 3 => WonTripleForms, 2 when random.Next(2) == 0 => WonDoubleForms, _ => WonOnForms }, on, bonusPayout)
                + Pick(BauCuaChatComposer.WonTails)
            : BauCuaChatComposer.Won(hand.Slang, random));

    /// <summary>Words of a guest the round took money from; <paramref name="gate"/> the animal it lost the most on, when known.</summary>
    public string? Lost(long guestId, int? gate) => Written(guestId, hand =>
        gate is { } on && random.Next(100) < OnGateShare
            ? Fill(LostOnForms, on) + Pick(BauCuaChatComposer.LostTails)
            : BauCuaChatComposer.Lost(hand.Slang, random));

    /// <summary>
    /// An idle line: of a cell the round lit where the table shows some (<paramref name="lit"/>, Bầu Cua Bonus), of the soi cầu when it
    /// shows something, of the hũ where the room shows one (<paramref name="jackpotShown"/>), otherwise small talk.
    /// </summary>
    public string? Idle(long guestId, BauCuaRoad road, bool jackpotShown, IReadOnlyList<BonusCell>? lit = null) => Written(guestId, hand =>
    {
        if (lit is { Count: > 0 } cells && random.Next(100) < LitShare)
        {
            var cell = cells[random.Next(cells.Count)];
            return Fill(cell.Payout >= BigPayout && random.Next(2) == 0 ? BigLitForms : LitForms, (int)cell.Gate, cell.Payout)
                + Pick(BauCuaChatComposer.IdleTails);
        }

        if (random.Next(100) < RoadShare && OfRoad(road) is { } read)
        {
            return read;
        }

        return jackpotShown && random.Next(100) < JackpotShare
            ? Pick(JackpotForms) + Pick(BauCuaChatComposer.IdleTails)
            : BauCuaChatComposer.Idle(voice.IdleWords, hand.Slang, random);
    });

    /// <summary>A guest that saw the hũ pop on <paramref name="gate"/>.</summary>
    public string? Popped(long guestId, int gate) => Written(guestId, _ => Fill(PoppedForms, gate) + Pick(BauCuaChatComposer.WonTails));

    // What the soi cầu shows, or null when it shows nothing worth a word.
    private string? OfRoad(BauCuaRoad road)
    {
        List<string> reads = [];
        if (road.Streak is { } streak)
        {
            reads.Add(Fill(StreakForms, streak.Gate, streak.Rounds));
        }

        if (road.Absent is { } absent)
        {
            reads.Add(Fill(AbsentForms, absent.Gate, absent.Rounds));
        }

        if (road.Repeated is { } repeated)
        {
            reads.Add(Fill(RepeatedForms, repeated.Gate, repeated.Count));
        }

        return reads.Count == 0 ? null : Pick(reads);
    }

    // A line drawn until it fits and is none of the client's, in the guest's hand; null when none did.
    private string? Written(long guestId, Func<ChatHand, string> draw)
    {
        var hand = ChatHand.Of(guestId);
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            var line = hand.Write(draw(hand), random);
            if (line.Length > 0 && line.Length <= Math.Min(MostLength, voice.MaxLength) && !voice.IsClientLine(line))
            {
                return line;
            }
        }

        return null;
    }

    // The animal in a word players type for it — {0} —, and a number — {1}.
    private string Fill(string[] forms, int gate, int count = 0) =>
        string.Format(CultureInfo.InvariantCulture, Pick(forms), Pick(BauCuaChatComposer.NamesOf(Gates.Of(gate))).ToLowerInvariant(), count);

    private string Pick(IReadOnlyList<string> pool) => pool[random.Next(pool.Count)];
}
