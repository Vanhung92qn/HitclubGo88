using Games.XocDia;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.GameHost.Games.XocDia.SevenGates;
using Platform.Protocol.XocDia.SevenGates;

namespace Platform.GameHost.Tests;

/// <summary>
/// 2009's guests talk (<see cref="XocDiaSevenGatesChatComposer"/>), built here switched on: its host keeps them quiet with its virtual
/// table off. Nine quick lines, sixteen emotions and the calls of six gates — none yet for Sấp Đôi — never a line of another
/// client's, never longer than the chat box.
/// </summary>
public sealed class XocDiaSevenGatesBotChatterTests
{
    /// <summary>21:00 in Vietnam: the evening peak.</summary>
    private static readonly DateTimeOffset Evening = new(2026, 10, 15, 14, 0, 0, TimeSpan.Zero);

    /// <summary>The gates the composer has calls for: every gate but Sấp Đôi.</summary>
    private const int CalledGates = 6;

    [Fact]
    public void A_guest_says_only_the_composers_words_and_emotions()
    {
        var clock = new FakeTimeProvider(Evening);
        var chatter = new XocDiaSevenGatesBotChatter(XocDiaSevenGatesHosting.Version.GameId, true, 600, clock, NullLogger.Instance, new Random(3));
        string[] calls = ["Chẵn đê 😎", "Chẵn", "Chẵn đi anh em", "Lẻ nào 😀", "Lẻ", "Theo Lẻ", "4 đỏ!", "Đỏ hết đi", "4 trắng!", "Trắng hết đi", "3 đỏ 1 trắng", "3 trắng 1 đỏ"];
        var words = XocDiaSevenGatesChatComposer.IdleLines.Concat(XocDiaSevenGatesChatComposer.WonLines).Concat(XocDiaSevenGatesChatComposer.LostLines).Concat(calls)
            .Concat(Enumerable.Range(1, XocDiaSevenGatesChatComposer.EmotionCount).Select(n => $"emo_{n}"))
            .ToHashSet();
        var said = new List<string>();
        for (var round = 1L; round <= 200; round++)
        {
            for (var table = 0; table < XocDiaSevenGatesWire.Stakes.Length; table++)
            {
                List<long> listed = [.. Enumerable.Range(0, 6).Select(i => 9_000L + i)];
                List<PlacedBet> clicks = [.. listed.Take(4).Select((guest, i) => new PlacedBet(i + 1, guest, (int)((round + i) % CalledGates), 100))];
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
        Assert.Contains(said, text => text.StartsWith("emo_", StringComparison.Ordinal));
        Assert.Contains(said, text => XocDiaSevenGatesChatComposer.WonLines.Contains(text) || XocDiaSevenGatesChatComposer.LostLines.Contains(text));
    }

    [Fact]
    public void A_call_names_one_of_six_gates_and_none_yet_for_sap_doi()
    {
        var random = new Random(1);
        for (var gate = 0; gate < CalledGates; gate++)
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
        var chatter = new XocDiaSevenGatesBotChatter(XocDiaSevenGatesHosting.Version.GameId, false, 600, clock, NullLogger.Instance, new Random(3));
        chatter.Betting(0, 1, [new PlacedBet(1, 9_000, 2, 100)]);
        clock.Advance(TimeSpan.FromSeconds(10));
        Assert.False(chatter.Enabled);
        Assert.Empty(chatter.Tick(0, 1, [9_000], watched: true));
    }
}
