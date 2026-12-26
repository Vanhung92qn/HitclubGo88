using Games.XocDia;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.GameHost.Games.XocDia;
using Platform.GameHost.Games.XocDia.SevenGates;
using Platform.Protocol.XocDia.SevenGates;

namespace Platform.GameHost.Tests;

/// <summary>
/// 2009's guests talk (<see cref="XocDiaSevenGatesChatComposer"/>), built here switched on: lines as a person types them, of the gate it
/// bet, of what it won or lost, of the soi cầu as it shows, of the hũ where the room shows one, and the client's twelve emotions as it
/// sends them (<c>:1</c> … <c>:12</c>) — never a sample line of the client's (the owner, 2026-12-26).
/// </summary>
public sealed class XocDiaSevenGatesBotChatterTests
{
    /// <summary>21:00 in Vietnam: the evening peak.</summary>
    private static readonly DateTimeOffset Evening = new(2026, 10, 15, 14, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// The client's quick lines, as its chat popup lists them in a room with a jackpot (XocDiaController.ts:1463-1465 of both portals'
    /// clients, Go88 T773 and Hitclub T774, alike).
    /// </summary>
    private static readonly string[] ClientLines =
    [
        "Tất tay nào anh em!", "Bạc đỏ muốn thua cũng khó", "Má! Bẻ cầu lại thua đau thật", "Ăn thông nhé bà con. Toàn chuẩn vị",
        "Cầu này khó quá. Đánh chậm lại nhé ae!", "Đặt chẵn ra lẻ, đặt lẻ ra chẵn. Đời quá đen",
        "Tới cầu của tôi rồi nhé. Các ông theo tôi kiếm tiền", "Đm cầu ảo vãi", "Xin 1 tay chuẩn vị nào anh em", "Chẵn đi ae", "Lẻ đi ae",
        "Gãy phát này đau quá", "Thôi rồi Lẻ ơi!", "Chẵn ơi, em ở đâu!", "1 ván thành vô sản luôn, đậu xanh !!!", "Moá lại sập cầu",
        "Thời tới khó cản", "Đỏ rồi ae ơi", "Hũ ơi em ở đâu ?", "Mày chạy đâu cho thoát Hũ ơi",
    ];

    private static readonly int Phoenix = XocDiaSevenGatesWire.RoomOf(XocDiaSevenGatesHouse.Phoenix);

    /// <summary>
    /// Ten minutes of the four house rooms, everybody betting, winning and losing: no line is one of the client's quick lines, whatever
    /// its marks and case; no room says a line again within its last fifty; every line is short; and the guests type each in its own way.
    /// </summary>
    [Fact]
    public void The_guests_type_their_own_lines_never_the_clients_and_never_one_the_room_just_said()
    {
        var said = Said(jackpotShown: true, rounds: 100, new Random(3));

        Assert.All(ClientLines, line => Assert.True(XocDiaSevenGatesChatComposer.IsClientLine(line.ToUpperInvariant())));
        foreach (var (_, lines) in said)
        {
            var words = lines.Where(line => !line.StartsWith(':') || line.Length > 3).ToList();
            Assert.True(words.Count > 100, $"{words.Count} lines");
            Assert.All(words, line => Assert.False(XocDiaSevenGatesChatComposer.IsClientLine(line), line));
            Assert.All(words, line => Assert.InRange(line.Length, 1, XocDiaSevenGatesChatComposer.MostLength));
            // Of the lines told, those held back by the room's rate remembered too: fewer than fifty between two alike.
            var keys = words.Select(XocDiaSevenGatesChatComposer.KeyOf).ToList();
            for (var i = 0; i < keys.Count; i++)
            {
                Assert.DoesNotContain(keys[i], keys.Skip(i + 1).Take(20));
            }
        }

        var all = said.Values.SelectMany(lines => lines).ToList();
        Assert.Contains(all, line => line.Any(character => character > 127 && char.IsLetter(character)));
        Assert.Contains(all, line => line.Contains("chan", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(all, line => line.StartsWith(':') && line.Length is 2 or 3);
    }

    /// <summary>A call for each of the seven gates, in words that name that gate and no other side; a gate that is none is refused.</summary>
    [Fact]
    public void A_call_names_the_gate_the_guest_clicked()
    {
        var random = new Random(1);
        (Gate Gate, string[] Words)[] named =
        [
            (Gate.Even, ["chan", "c"]), (Gate.Odd, ["le", "l"]), (Gate.FourRed, ["4do", "tudo", "dohet"]), (Gate.FourWhite, ["4tr", "tutr", "hhet", "gh", "tranghet"]),
            (Gate.ThreeRed, ["3do"]), (Gate.ThreeWhite, ["3tr"]), (Gate.DoublePair, ["sap", "spa", "22", "2do"]),
        ];
        foreach (var (gate, words) in named)
        {
            for (var guest = 9_000L; guest < 9_100; guest++)
            {
                var line = XocDiaSevenGatesChatComposer.Call(guest, gate, default, random);
                Assert.NotNull(line);
                Assert.True(words.Any(XocDiaSevenGatesChatComposer.KeyOf(line).Contains), $"{gate}: {line}");
            }
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => XocDiaSevenGatesChatComposer.Call(9_000, (Gate)Gates.Count, default, random));
    }

    /// <summary>The soi cầu is spoken of only as it shows: a run and its length, a run just broken, one by one, the last bowl of one colour.</summary>
    [Fact]
    public void The_road_reads_what_the_soi_cau_shows()
    {
        Assert.Equal(default, XocDiaRoad.Of([]));
        // 1, 2, 2, 4, 2: four rounds of Chẵn.
        Assert.Equal(new XocDiaRoad(Gate.Even, 4, 0, false, null), XocDiaRoad.Of([1, 2, 2, 4, 2]));
        // Three of Lẻ, then 4 Trắng broke them.
        Assert.Equal(new XocDiaRoad(Gate.Even, 1, 3, false, Gate.FourWhite), XocDiaRoad.Of([2, 1, 3, 1, 4]));
        Assert.Equal(new XocDiaRoad(Gate.Even, 1, 1, true, Gate.FourRed), XocDiaRoad.Of([2, 1, 2, 3, 0]));
        Assert.Equal(Gate.Even, XocDiaRoad.Of([1]).Other);
    }

    /// <summary>With "Hũ Phụng" on, Phụng's guests speak of the hũ — never Long's, Hổ's or Sư's; with it off, nobody does.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Only_phung_s_guests_speak_of_the_hu_and_only_while_it_shows(bool jackpotShown)
    {
        var said = Said(jackpotShown, rounds: 60, new Random(5));

        string[] words = ["nohu", "canhhu", "nuoihu", "hunay", "huto", "hubeo", "phuong", "dinhhu", "trunghu", "themhu"];
        bool OfTheJackpot(string line) => words.Any(XocDiaSevenGatesChatComposer.KeyOf(line).Contains);
        Assert.Equal(jackpotShown, said[Phoenix].Any(OfTheJackpot));
        foreach (var (_, lines) in said.Where(room => room.Key != Phoenix))
        {
            Assert.NotEmpty(lines);
            Assert.DoesNotContain(lines, OfTheJackpot);
        }
    }

    // What each house room's guests say over `rounds` rounds of 20 s: six seated, four of them betting, half of these paid.
    private static Dictionary<int, List<string>> Said(bool jackpotShown, int rounds, Random random)
    {
        var clock = new FakeTimeProvider(Evening);
        var chatter = new XocDiaSevenGatesBotChatter(
            XocDiaSevenGatesHosting.Version.GameId, true, 60, clock, NullLogger.Instance, random, jackpotShown: jackpotShown);
        var said = new Dictionary<int, List<string>>();
        var results = new List<int>();
        for (var round = 1L; round <= rounds; round++)
        {
            for (var table = XocDiaSevenGatesWire.FirstHouseRoom; table < XocDiaSevenGatesWire.Rooms; table++)
            {
                List<long> listed = [.. Enumerable.Range(0, 6).Select(i => 9_000L + (table * 100) + ((round / 5) * 6) + i)];
                List<PlacedBet> clicks = [.. listed.Take(4).Select((guest, i) => new PlacedBet(i + 1, guest, (int)((round + i) % Gates.Count), 1_000))];
                chatter.Betting(table, round, clicks);
                List<PlayerOutcome> outcomes = [.. clicks.Select(click => new PlayerOutcome(click.PlayerId, click.Amount, Gates.Wins(Gates.Of(click.GateId), 1) ? 1_980 : 0))];
                var stakes = clicks.ToDictionary(click => click.PlayerId, click => (IReadOnlyDictionary<int, long>)new Dictionary<int, long> { [click.GateId] = click.Amount });
                chatter.Finished(table, round, new Coins(CoinFace.Red, CoinFace.Red, CoinFace.White, CoinFace.Red), outcomes, stakes);
                var lines = said.TryGetValue(table, out var kept) ? kept : said[table] = [];
                for (var tick = 0; tick < 5; tick++)
                {
                    clock.Advance(TimeSpan.FromSeconds(1));
                    lines.AddRange(chatter.Tick(table, round, listed, watched: true, results: results).Select(line => line.Text));
                }
            }

            results.Add(random.Next(5));
        }

        return said;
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
