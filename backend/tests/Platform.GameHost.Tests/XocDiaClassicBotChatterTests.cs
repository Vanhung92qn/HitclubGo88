using Games.XocDia;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.GameHost.Games.XocDia.Classic;
using Platform.GameHost.Games.XocDia.SevenGates;
using Platform.Protocol.XocDia.Classic;

namespace Platform.GameHost.Tests;

/// <summary>
/// The classic game's guests talk in the classic client's words (<see cref="XocDiaSevenGatesChatComposer"/>): its nine quick lines,
/// its sixteen emotions and the calls of its six gates — never a line of another client's, never longer than its chat box.
/// </summary>
public sealed class XocDiaClassicBotChatterTests
{
    private static readonly DateTimeOffset Evening = XocDiaTuLinhGuestsTests.Peak;

    [Fact]
    public void A_guest_says_only_the_classic_clients_words_and_emotions()
    {
        var clock = new FakeTimeProvider(Evening);
        var chatter = new XocDiaSevenGatesBotChatter(XocDiaClassicHosting.Options.GameId, true, 600, clock, NullLogger.Instance, new Random(3));
        string[] calls = ["Chẵn đê 😎", "Chẵn", "Chẵn đi anh em", "Lẻ nào 😀", "Lẻ", "Theo Lẻ", "4 đỏ!", "Đỏ hết đi", "4 trắng!", "Trắng hết đi", "3 đỏ 1 trắng", "3 trắng 1 đỏ"];
        var words = XocDiaSevenGatesChatComposer.IdleLines.Concat(XocDiaSevenGatesChatComposer.WonLines).Concat(XocDiaSevenGatesChatComposer.LostLines).Concat(calls)
            .Concat(Enumerable.Range(1, XocDiaSevenGatesChatComposer.EmotionCount).Select(n => $"emo_{n}"))
            .ToHashSet();
        var said = new List<string>();
        for (var round = 1L; round <= 200; round++)
        {
            for (var table = 0; table < XocDiaClassicWire.Stakes.Length; table++)
            {
                List<long> listed = [.. Enumerable.Range(0, 6).Select(i => 9_000L + i)];
                List<PlacedBet> clicks = [.. listed.Take(4).Select((guest, i) => new PlacedBet(i + 1, guest, (int)((round + i) % XocDiaClassicWire.Gates), 100))];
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
        Assert.All(said, text => Assert.True(text.Length <= XocDiaClassicWire.ChatLength));
        Assert.Contains(said, text => text.StartsWith("emo_", StringComparison.Ordinal));
        Assert.Contains(said, text => XocDiaSevenGatesChatComposer.WonLines.Contains(text) || XocDiaSevenGatesChatComposer.LostLines.Contains(text));
    }

    [Fact]
    public void A_call_names_one_of_the_tables_six_gates_and_no_other()
    {
        var random = new Random(1);
        for (var gate = 0; gate < XocDiaClassicWire.Gates; gate++)
        {
            Assert.NotEmpty(XocDiaSevenGatesChatComposer.Call(gate, random));
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => XocDiaSevenGatesChatComposer.Call((int)Gate.DoublePair, random));
        Assert.Equal(9, XocDiaSevenGatesChatComposer.IdleLines.Count + XocDiaSevenGatesChatComposer.WonLines.Count + XocDiaSevenGatesChatComposer.LostLines.Count + 2);
    }

    [Fact]
    public void Off_it_says_nothing()
    {
        var clock = new FakeTimeProvider(Evening);
        var chatter = new XocDiaSevenGatesBotChatter(XocDiaClassicHosting.Options.GameId, false, 600, clock, NullLogger.Instance, new Random(3));
        chatter.Betting(0, 1, [new PlacedBet(1, 9_000, 2, 100)]);
        clock.Advance(TimeSpan.FromSeconds(10));
        Assert.False(chatter.Enabled);
        Assert.Empty(chatter.Tick(0, 1, [9_000], watched: true));
    }
}
