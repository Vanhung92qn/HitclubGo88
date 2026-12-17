using System.Text.RegularExpressions;
using Games.LoDe;
using Platform.GameHost.Games.LoDe;
using Platform.GameHost.Games.LoDe.Classic;
using Platform.Ledger.Tests.LoDe;

namespace Platform.GameHost.Tests.LoDe;

/// <summary>
/// What the crowd's names say in a Lô Đề chat (docs/THIET-KE-LO-DE.md §18): a call's outcome is the game's own — a ticket of
/// its kind and numbers settled on the same sheet —, a won word only of a call that won and a lost one only of one that did
/// not, a result line only of what the sheet shows, every line one short line.
/// </summary>
public sealed class LoDeChatComposerTests
{
    // Words only a won reaction may hold, and words only a lost one may hold.
    private static readonly string[] WonMarks = ["về rồi", "nổ", "trúng", "ăn rồi", "ăn lô", "ăn đề", "ăn xiên", "ăn 3 càng", "ngon", "húp", "về bờ", "về đủ"];
    private static readonly string[] LostMarks = ["trượt", "tạch", "gãy", "không về", "toang", "bay màu", "thôi xong", "đen quá", "xa bờ"];

    [Fact]
    public void A_calls_outcome_is_a_ticket_of_its_kind_and_numbers_settled_on_the_same_sheet()
    {
        var random = new Random(303);
        var source = new SeededSource(random);
        var won = 0;
        var kinds = new HashSet<BetKind>();
        for (var i = 0; i < 2_000; i++)
        {
            var sheet = PrizeSheet.Draw(SheetLayout.North, source);
            var call = LoDeChatComposer.DrawCall(random);
            var price = Paytable.Approved(call.Kind, SheetLayout.North);
            var ticket = new Ticket(i, 1, call.Kind, [.. call.Numbers], 1_000, price, (long)TicketAdmission.CostOf(call.Kind, call.Numbers.Count, 1_000, price));

            var settled = Settlement.SettleOne(sheet, ticket);
            var outcome = LoDeChatComposer.OutcomeOf(call, sheet);

            Assert.Equal((settled.Won, settled.Hits), (outcome.Won, outcome.Hits));
            Assert.Equal(settled.NumbersOut, outcome.NumbersOut);
            won += outcome.Won ? 1 : 0;
            kinds.Add(call.Kind);
        }

        // Both outcomes were seen, and every kind the crowd calls.
        Assert.InRange(won, 100, 1_900);
        Assert.Equal(LoDeChatComposer.Called.Select(called => called.Kind).ToHashSet(), kinds);
    }

    [Fact]
    public void A_reaction_says_won_only_of_a_call_that_won_and_lost_only_of_one_that_did_not()
    {
        var random = new Random(29);
        var source = new SeededSource(random);
        var seen = (Won: 0, Lost: 0);
        for (var i = 0; i < 4_000; i++)
        {
            var sheet = PrizeSheet.Draw(SheetLayout.North, source);
            var call = LoDeChatComposer.DrawCall(random);
            var outcome = LoDeChatComposer.OutcomeOf(call, sheet);
            var line = LoDeChatComposer.Reaction(call, outcome, random).ToLowerInvariant();

            Assert.InRange(line.Length, 1, LoDeChatComposer.MaxLength);
            Assert.DoesNotContain(outcome.Won ? LostMarks : WonMarks, mark => line.Contains(mark, StringComparison.Ordinal));
            // "N nổ K nháy" counts the matches the sheet gave.
            if (Regex.Match(line, @"(\d{2}) nổ (\d+) nháy") is { Success: true } blown)
            {
                Assert.Equal((call.Numbers[0], outcome.Hits), (blown.Groups[1].Value, int.Parse(blown.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture)));
            }

            seen = outcome.Won ? (seen.Won + 1, seen.Lost) : (seen.Won, seen.Lost + 1);
        }

        Assert.True(seen.Won > 100 && seen.Lost > 100, $"{seen.Won} won, {seen.Lost} lost");
    }

    [Fact]
    public void A_result_line_reads_its_numbers_off_the_sheet_and_every_line_is_one_short_line()
    {
        var random = new Random(28);
        var sheet = LoDeWorld.North28Oct2026;
        var special = sheet.Special;
        var read = 0;
        for (var i = 0; i < 3_000; i++)
        {
            var result = LoDeChatComposer.Result(sheet, i % 3 == 0 ? "MB " : "", random);
            var call = LoDeChatComposer.DrawCall(random);
            foreach (var line in new[] { result, LoDeChatComposer.Call(call, "MB ", i % 2 == 0, random), LoDeChatComposer.Idle(LoDeClassicBotChatter.IdleWords, i % 2 == 1, random) })
            {
                Assert.InRange(line.Length, 1, LoDeChatComposer.MaxLength);
                Assert.DoesNotContain('\n', line);
            }

            var said = result.ToLowerInvariant();
            read += Check(said, @"đề về (\d{2})", special[^2..])
                + Check(said, @"đb về (\d{2})", special[^2..])
                + Check(said, @"đặc biệt (\d{5})", special)
                + Check(said, @"3 càng (\d{3})", special[^3..])
                + Check(said, @"giải nhất (\d{5})", sheet.NumbersOf(Prize.First)[0])
                + Check(said, @"đầu (\d) đuôi (\d)", $"{special[^2]}{special[^1]}");
            if (Regex.Match(said, @"lô (\d{2}) về (\d+) nháy") is { Success: true } repeated)
            {
                var count = sheet.Numbers.Count(number => number[^2..] == repeated.Groups[1].Value);
                Assert.Equal(count, int.Parse(repeated.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture));
                Assert.True(count > 1);
                read++;
            }
        }

        // Every result line was one of these readings.
        Assert.Equal(3_000, read);
    }

    // 1 when the line holds the reading and its number is the sheet's, 0 when it does not hold it; anything else fails.
    private static int Check(string line, string pattern, string expected)
    {
        var match = Regex.Match(line, pattern);
        if (!match.Success)
        {
            return 0;
        }

        Assert.Equal(expected, string.Concat(match.Groups.Values.Skip(1).Select(group => group.Value)));
        return 1;
    }

    private sealed class SeededSource(Random random) : IRandomSource
    {
        public int NextBelow(int exclusiveMax) => random.Next(exclusiveMax);
    }
}
