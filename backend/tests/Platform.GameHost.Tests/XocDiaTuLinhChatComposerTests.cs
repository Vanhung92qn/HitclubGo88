using Games.XocDia;
using Platform.GameHost.Games.XocDia.TuLinh;

namespace Platform.GameHost.Tests;

/// <summary>
/// What a guest of the Xóc Đĩa virtual table says (<see cref="XocDiaTuLinhChatComposer"/>): the client's own quick lines and
/// emotions, and calls of the gates — each true to what the chatter knows of the guest.
/// </summary>
public sealed class XocDiaTuLinhChatComposerTests
{
    /// <summary>The Tứ Linh client's quick lines, as its chat popup holds them (prefab_xdtl.prefab, XocDiaTuLinhUserChatPopup <c>text</c>).</summary>
    public static readonly string[] ClientLines =
    [
        "Đặt ngay lụm cái hũ 🤑", "Xin là xin vĩnh biệt cụ 😅", "Mang tiền về cho mẹ 😎", "Còn chờ gì mà chưa nổ hũ 😐",
        "Hũ về anh hết 🤑", "Xin củ tam thất 😘", "Còn thở là còn gỡ 😤", "Bẻ cầu nào anh em 😉", "Nhà tôi ba đời đặt Chẵn 😎",
        "Thôi rồi Lẻ ơi 😔", "Cho anh xin cái hũ 🥳", "Toang rồi bu ạ 😭",
    ];

    /// <summary>Every call a guest may make of each gate.</summary>
    public static readonly IReadOnlyDictionary<Gate, string[]> CallsOf = new Dictionary<Gate, string[]>
    {
        [Gate.Even] = ["Chẵn", "Chẵn đi anh em", "Nhà tôi ba đời đặt Chẵn 😎"],
        [Gate.Odd] = ["Lẻ", "Lẻ nào", "Theo Lẻ"],
        [Gate.FourRed] = ["4 đỏ!", "Đỏ hết đi"],
        [Gate.FourWhite] = ["4 trắng!", "Trắng hết đi"],
        [Gate.ThreeRed] = ["3 đỏ 1 trắng"],
        [Gate.ThreeWhite] = ["3 trắng 1 đỏ"],
        [Gate.DoublePair] = ["Sấp đôi đi"],
    };

    [Fact]
    public void The_moods_are_sicbos_of_the_same_pictures_within_the_clients_sixteen_emotions()
    {
        Assert.Equal([2, 7, 9, 11], XocDiaTuLinhChatComposer.WinEmotions);
        Assert.Equal([1, 5, 12, 15], XocDiaTuLinhChatComposer.LossEmotions);
        Assert.Equal([3, 14], XocDiaTuLinhChatComposer.ThinkingEmotions);
        Assert.Equal([4, 8, 13], XocDiaTuLinhChatComposer.IdleEmotions);

        // No emotion in two moods; 6, 10 and 16 in none, as Sicbo leaves them out.
        int[] all = [.. XocDiaTuLinhChatComposer.WinEmotions, .. XocDiaTuLinhChatComposer.LossEmotions, .. XocDiaTuLinhChatComposer.ThinkingEmotions, .. XocDiaTuLinhChatComposer.IdleEmotions];
        Assert.Equal(all.Length, all.Distinct().Count());
        Assert.Equal([6, 10, 16], Enumerable.Range(1, XocDiaTuLinhChatComposer.EmotionCount).Except(all));
    }

    [Fact]
    public void An_emotion_is_sent_as_the_client_sends_one()
    {
        var random = new Random(3);
        var sent = Enumerable.Range(0, 200).Select(_ => XocDiaTuLinhChatComposer.Emotion(XocDiaTuLinhChatComposer.WinEmotions, random)).ToHashSet();
        Assert.Equal(["emo_11", "emo_2", "emo_7", "emo_9"], sent.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Every_line_said_is_one_of_the_clients_quick_lines_and_none_speaks_of_the_jackpot()
    {
        // The eight that are not of the jackpot, each in one pool.
        string[] said = [.. XocDiaTuLinhChatComposer.IdleLines, .. XocDiaTuLinhChatComposer.WonLines, .. XocDiaTuLinhChatComposer.LostLines, XocDiaTuLinhChatComposer.WonOnEven, XocDiaTuLinhChatComposer.LostOnOdd];
        Assert.All(said, line => Assert.Contains(line, ClientLines));
        Assert.Equal(8, said.Length);
        Assert.Equal(8, said.Distinct().Count());
        Assert.Equal(ClientLines.Where(line => !line.Contains("hũ", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal), said.Order(StringComparer.Ordinal));

        // An idle line names no gate.
        Assert.All(XocDiaTuLinhChatComposer.IdleLines, line => Assert.False(line.Contains("Chẵn", StringComparison.Ordinal) || line.Contains("Lẻ", StringComparison.Ordinal), line));
    }

    [Fact]
    public void A_call_names_its_gate_and_no_other()
    {
        var random = new Random(5);
        foreach (var gate in Gates.All)
        {
            var said = Enumerable.Range(0, 300).Select(_ => XocDiaTuLinhChatComposer.Call((int)gate, random)).ToHashSet();
            Assert.Equal(CallsOf[gate].Order(StringComparer.Ordinal), said.Order(StringComparer.Ordinal));
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => XocDiaTuLinhChatComposer.Call(7, random));
    }

    [Fact]
    public void A_won_line_names_chan_only_when_chan_paid_and_a_lost_line_le_only_when_le_lost()
    {
        var random = new Random(9);
        string[] Said(Func<string> line) => [.. Enumerable.Range(0, 300).Select(_ => line()).Distinct().Order(StringComparer.Ordinal)];
        string[] Of(params IEnumerable<string>[] lines) => [.. lines.SelectMany(line => line).Distinct().Order(StringComparer.Ordinal)];

        Assert.Equal(Of(XocDiaTuLinhChatComposer.WonLines), Said(() => XocDiaTuLinhChatComposer.Won(onEven: false, random)));
        Assert.Equal(Of(XocDiaTuLinhChatComposer.WonLines, [XocDiaTuLinhChatComposer.WonOnEven]), Said(() => XocDiaTuLinhChatComposer.Won(onEven: true, random)));
        Assert.Equal(Of(XocDiaTuLinhChatComposer.LostLines), Said(() => XocDiaTuLinhChatComposer.Lost(onOdd: false, random)));
        Assert.Equal(Of(XocDiaTuLinhChatComposer.LostLines, [XocDiaTuLinhChatComposer.LostOnOdd]), Said(() => XocDiaTuLinhChatComposer.Lost(onOdd: true, random)));
        Assert.Equal(Of(XocDiaTuLinhChatComposer.IdleLines), Said(() => XocDiaTuLinhChatComposer.Idle(random)));
    }
}
