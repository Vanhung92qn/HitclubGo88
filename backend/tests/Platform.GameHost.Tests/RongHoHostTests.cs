using Games.RongHo;
using Microsoft.Extensions.Configuration;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.RongHo;
using Platform.Infrastructure.Games.RongHo;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// What Rồng Hổ's host parts do differently from Bầu Cua's, whose code they were made from: gates numbered from 1 (eid 1..7,
/// where Bầu Cua's are 0..5) — the virtual table's guests bet on gates 1..7 and its totals are indexed eid − 1, as the
/// narrator's OTHERS_BET lays them out —, guests paid by the cards, and the guests' chat in the client's limits.
/// </summary>
public sealed class RongHoHostTests
{
    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    private static readonly DateTimeOffset Evening = new(2026, 10, 28, 15, 0, 0, TimeSpan.Zero);

    private static readonly IReadOnlyList<RongHoBot> Eligible = [.. Enumerable.Range(1, 500).Select(id => new RongHoBot(20_000 + id, $"guest{id}"))];

    [Fact]
    public void The_virtual_tables_guests_bet_on_gates_one_to_seven_and_its_totals_are_indexed_eid_less_one()
    {
        var table = new RongHoVirtualTable(Crowd());
        var gatesSeen = new HashSet<int>();
        for (long gn = 1; gn <= 40; gn++)
        {
            var round = Round(gn, new Coup(Card.FromWire("ks"), Card.FromWire("2h")));
            table.Begin(round, round.Times.Betting, RongHoNarrator.BetsTold, new RongHoTableGuests([], Eligible), []);
            var bets = table.Close(round.Id);
            Assert.All(bets, bet => Assert.InRange(bet.Gate, 1, 7));
            gatesSeen.UnionWith(bets.Select(bet => bet.Gate));

            var totals = table.Totals;
            Assert.Equal(7, totals.Count);
            for (var gate = 1; gate <= 7; gate++)
            {
                Assert.Equal(bets.Where(bet => bet.Gate == gate).Sum(bet => bet.Amount), totals[gate - 1]);
            }

            // Paid by the cards: the Dragon's black king wins Rồng 2x and Rồng Đen 4x, every other gate is lost.
            foreach (var paid in table.Paid(round))
            {
                var own = bets.Where(bet => bet.PlayerId == paid.PlayerId).ToList();
                Assert.Equal(own.Sum(bet => bet.Amount), paid.Staked);
                Assert.Equal(own.Sum(bet => bet.Amount * Paytable.ReturnMultiple((Gate)bet.Gate, round.Coup)), paid.Returned);
            }
        }

        // Over forty rounds every gate is bet on — the tie and the colours too.
        Assert.Equal([1, 2, 3, 4, 5, 6, 7], gatesSeen.Order());
    }

    [Fact]
    public void Every_line_a_guest_says_fits_the_clients_chat_box_without_an_emoji_it_would_strip()
    {
        var random = new Random(507);
        var lines = new List<string>();
        for (var i = 0; i < 4_000; i++)
        {
            var slang = i % 2 == 0;
            lines.Add(RongHoChatComposer.Call(1 + (i % 7), slang, random));
            lines.Add(RongHoChatComposer.Won(slang, random));
            lines.Add(RongHoChatComposer.Lost(slang, random));
            lines.Add(RongHoChatComposer.Idle(RongHoGame.ChatVoice.IdleWords, slang, random));
        }

        Assert.All(lines, line =>
        {
            Assert.InRange(line.Length, 1, RongHoChatCommand.MaxLength);
            Assert.DoesNotContain(line, char.IsSurrogate);
            Assert.DoesNotContain("_", line, StringComparison.Ordinal);
            Assert.All(line.Split(' '), word => Assert.True(word.Length <= RongHoChatComposer.MaxWordLength, $"\"{word}\" in \"{line}\""));
        });
        Assert.Matches("^emo_([1-9]|1[0-6])$", RongHoChatComposer.Emotion(RongHoChatComposer.WinEmotions, random));
    }

    [Fact]
    public void A_call_names_the_gate_the_guest_put_the_most_on()
    {
        var random = new Random(1);
        for (var gate = 1; gate <= 7; gate++)
        {
            var names = RongHoChatComposer.NamesOf((Gate)gate);
            for (var i = 0; i < 200; i++)
            {
                var call = RongHoChatComposer.Call(gate, slang: false, random);
                Assert.True(
                    names.Any(name => call.Contains(name, StringComparison.OrdinalIgnoreCase)) || call.Contains("theo", StringComparison.OrdinalIgnoreCase),
                    $"gate {gate}: \"{call}\"");
            }
        }
    }

    private static RongHoCrowd Crowd() =>
        new(RongHoGame.Production, RongHoBotOptions.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection([new KeyValuePair<string, string?>(RongHoBotOptions.EnabledKey, "true")]).Build()), CrowdUses.None, Calendar);

    private static RongHoRoundRecord Round(long gn, Coup coup) =>
        new(gn, gn, RongHoRoundStatus.Settled, 1_000, RoundSchedule.Default.TimesFrom(Evening.AddSeconds(32 * gn)), null, null, null, coup, new SlotGems(1, 2, 3, 4, 5));
}
