using Games.XocDia;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.GameHost.Games.XocDia.SevenGates;
using Platform.Protocol.XocDia.SevenGates;

namespace Platform.GameHost.Tests;

/// <summary>
/// 2009's guests talk (<see cref="XocDiaSevenGatesChatComposer"/>), built here switched on: the generation-B client's quick lines, its
/// twelve emotions as it sends them (<c>:1</c> … <c>:12</c>) and the calls of the seven gates, Sấp Đôi's among them — never a line of
/// another client's, never longer than the chat box.
/// </summary>
public sealed class XocDiaSevenGatesBotChatterTests
{
    /// <summary>21:00 in Vietnam: the evening peak.</summary>
    private static readonly DateTimeOffset Evening = new(2026, 10, 15, 14, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// The client's quick lines in a room without a jackpot, as its chat popup lists them (XocDiaController.ts:1463-1465 of both portals'
    /// clients, Go88 T773 and Hitclub T774, alike).
    /// </summary>
    private static readonly string[] ClientLines =
    [
        "Tất tay nào anh em!", "Bạc đỏ muốn thua cũng khó", "Má! Bẻ cầu lại thua đau thật", "Ăn thông nhé bà con. Toàn chuẩn vị",
        "Cầu này khó quá. Đánh chậm lại nhé ae!", "Đặt chẵn ra lẻ, đặt lẻ ra chẵn. Đời quá đen",
        "Tới cầu của tôi rồi nhé. Các ông theo tôi kiếm tiền", "Đm cầu ảo vãi", "Xin 1 tay chuẩn vị nào anh em", "Chẵn đi ae", "Lẻ đi ae",
        "Gãy phát này đau quá", "Thôi rồi Lẻ ơi!", "Chẵn ơi, em ở đâu!", "1 ván thành vô sản luôn, đậu xanh !!!", "Moá lại sập cầu",
        "Thời tới khó cản", "Đỏ rồi ae ơi",
    ];

    [Fact]
    public void A_guest_says_only_the_composers_words_and_emotions()
    {
        var clock = new FakeTimeProvider(Evening);
        var chatter = new XocDiaSevenGatesBotChatter(XocDiaSevenGatesHosting.Version.GameId, true, 600, clock, NullLogger.Instance, new Random(3));
        string[] calls = ["Chẵn", "Lẻ", "4 đỏ!", "Đỏ hết đi", "4 trắng!", "Trắng hết đi", "3 đỏ 1 trắng", "3 trắng 1 đỏ", "Sấp đôi!", "2 đỏ 2 trắng"];
        var words = ClientLines.Concat(calls).Concat(Enumerable.Range(1, XocDiaSevenGatesChatComposer.EmotionCount).Select(n => $":{n}")).ToHashSet();
        var said = new List<string>();
        for (var round = 1L; round <= 200; round++)
        {
            for (var table = XocDiaSevenGatesWire.FirstHouseRoom; table < XocDiaSevenGatesWire.Rooms; table++)
            {
                List<long> listed = [.. Enumerable.Range(0, 6).Select(i => 9_000L + i)];
                List<PlacedBet> clicks = [.. listed.Take(4).Select((guest, i) => new PlacedBet(i + 1, guest, (int)((round + i) % Gates.Count), 1_000))];
                chatter.Betting(table, round, clicks);
                List<PlayerOutcome> outcomes = [.. clicks.Select((click, i) => new PlayerOutcome(click.PlayerId, click.Amount, i % 2 == 0 ? 0 : 198))];
                var stakes = clicks.ToDictionary(click => click.PlayerId, click => (IReadOnlyDictionary<int, long>)new Dictionary<int, long> { [click.GateId] = click.Amount });
                chatter.Finished(table, round, new Coins(CoinFace.Red, CoinFace.Red, CoinFace.White, CoinFace.Red), outcomes, stakes);
                for (var tick = 0; tick < 5; tick++)
                {
                    clock.Advance(TimeSpan.FromSeconds(1));
                    said.AddRange(chatter.Tick(table, round, listed, watched: true).Select(line => line.Text));
                }
            }
        }

        Assert.NotEmpty(said);
        Assert.All(said, text => Assert.Contains(text, words));
        Assert.All(said, text => Assert.True(text.Length <= XocDiaSevenGatesWire.ChatLength));
        Assert.Contains(said, text => text.StartsWith(':'));
        Assert.Contains(said, text => XocDiaSevenGatesChatComposer.WonLines.Contains(text) || XocDiaSevenGatesChatComposer.LostLines.Contains(text));
        Assert.Contains(said, text => text is "Sấp đôi!" or "2 đỏ 2 trắng");
    }

    /// <summary>
    /// A call for each of the seven gates; the composer's quick lines are the client's eighteen but one — "Chẵn ơi, em ở đâu!" mourns a Chẵn
    /// that did not come, which a guest's loss cannot tell — each in one pool.
    /// </summary>
    [Fact]
    public void A_call_names_any_of_the_seven_gates_and_the_quick_lines_are_the_clients()
    {
        var random = new Random(1);
        for (var gate = 0; gate < Gates.Count; gate++)
        {
            Assert.NotEmpty(XocDiaSevenGatesChatComposer.Call(gate, random));
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => XocDiaSevenGatesChatComposer.Call(Gates.Count, random));
        string[] composed =
        [
            .. XocDiaSevenGatesChatComposer.IdleLines, .. XocDiaSevenGatesChatComposer.WonLines, .. XocDiaSevenGatesChatComposer.LostLines,
            XocDiaSevenGatesChatComposer.LostOnOdd, XocDiaSevenGatesChatComposer.CallEven, XocDiaSevenGatesChatComposer.CallOdd,
        ];
        Assert.Equal(composed.Length, composed.Distinct().Count());
        Assert.Equal(["Chẵn ơi, em ở đâu!"], ClientLines.Except(composed));
        Assert.Empty(composed.Except(ClientLines));
    }

    /// <summary>
    /// With "Hũ Phụng" on, Phụng's guests say the client's two jackpot lines too (XocDiaController.ts:1464: the room whose jackpot shows
    /// lists them) — never Long's, Hổ's or Sư's; with it off, nobody does.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void With_hu_phung_on_phung_s_guests_say_the_jackpot_lines_and_no_other_room_does(bool jackpotShown)
    {
        var clock = new FakeTimeProvider(Evening);
        var chatter = new XocDiaSevenGatesBotChatter(
            XocDiaSevenGatesHosting.Version.GameId, true, 600, clock, NullLogger.Instance, new Random(5), jackpotShown: jackpotShown);
        var said = new Dictionary<int, List<string>>();
        for (var round = 1L; round <= 300; round++)
        {
            for (var table = XocDiaSevenGatesWire.FirstHouseRoom; table < XocDiaSevenGatesWire.Rooms; table++)
            {
                List<long> listed = [.. Enumerable.Range(0, 6).Select(i => 9_000L + i)];
                for (var tick = 0; tick < 5; tick++)
                {
                    clock.Advance(TimeSpan.FromSeconds(1));
                    var lines = said.TryGetValue(table, out var kept) ? kept : said[table] = [];
                    lines.AddRange(chatter.Tick(table, round, listed, watched: true).Select(line => line.Text));
                }
            }
        }

        var phoenix = said[XocDiaSevenGatesWire.RoomOf(XocDiaSevenGatesHouse.Phoenix)];
        Assert.NotEmpty(phoenix);
        if (jackpotShown)
        {
            Assert.All(XocDiaSevenGatesChatComposer.JackpotLines, line => Assert.Contains(line, phoenix));
        }
        else
        {
            Assert.DoesNotContain(phoenix, XocDiaSevenGatesChatComposer.JackpotLines.Contains);
        }

        foreach (var (table, lines) in said.Where(room => room.Key != XocDiaSevenGatesWire.RoomOf(XocDiaSevenGatesHouse.Phoenix)))
        {
            Assert.NotEmpty(lines);
            Assert.DoesNotContain(lines, XocDiaSevenGatesChatComposer.JackpotLines.Contains);
        }
    }

    [Fact]
    public void Off_it_says_nothing()
    {
        var clock = new FakeTimeProvider(Evening);
        var chatter = new XocDiaSevenGatesBotChatter(XocDiaSevenGatesHosting.Version.GameId, false, 600, clock, NullLogger.Instance, new Random(3));
        chatter.Betting(0, 1, [new PlacedBet(1, 9_000, 2, 100)]);
        clock.Advance(TimeSpan.FromSeconds(10));
        Assert.False(chatter.Enabled);
        Assert.Empty(chatter.Tick(0, 1, [9_000], watched: true));
    }
}
