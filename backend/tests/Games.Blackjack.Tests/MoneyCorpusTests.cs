using System.Globalization;
using System.Text;

namespace Games.Blackjack.Tests;

/// <summary>
/// The money of Blackjack as the rules settle it, written out for a second reading: e2e/blackjack-rules.mjs was written from the rules
/// image and the owner's decisions, not from these rules, and the two are held against each other on a file of rounds —
/// e2e/testdata/blackjack-money.jsonl. A line is a round: its bets, its pair bets, every dealt hand as it ended, the dealer's cards,
/// every move, and what each player put in and got back.
/// <para>
/// This test keeps that file TRUE: it plays the same rounds again (seeded) and the text must be the file's, byte for byte. A change of
/// the rules turns it red here; the file is then written again (<c>BLACKJACK_MONEY_CORPUS_OUT</c> = e2e/testdata/blackjack-money.jsonl),
/// and the harness's test (<c>node --test e2e/blackjack-rules.test.mjs</c>) says whether the second reading still agrees.
/// </para>
/// </summary>
public sealed class MoneyCorpusTests
{
    private const string OutVariable = "BLACKJACK_MONEY_CORPUS_OUT";
    private const int Rounds = 1_500;

    private static readonly string Frozen = Path.Combine(AppContext.BaseDirectory, "TestData", "blackjack-money.jsonl");

    [Fact]
    public void The_file_of_settled_rounds_is_what_the_rules_settle_today()
    {
        var random = new Random(20_261_101);
        var cards = new Seeded(13);
        var text = new StringBuilder();
        for (var i = 1; i <= Rounds; i++)
        {
            text.Append(Line(i, RandomRounds.Play(random, cards))).Append('\n');
        }

        var output = Environment.GetEnvironmentVariable(OutVariable);
        if (output is { Length: > 0 })
        {
            File.WriteAllText(output, text.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            return;
        }

        var frozen = File.ReadAllText(Frozen).Split('\n');
        var written = text.ToString().Split('\n');
        for (var at = 0; at < Math.Min(frozen.Length, written.Length); at++)
        {
            if (frozen[at] != written[at])
            {
                Assert.Fail($"Line {at + 1} of e2e/testdata/blackjack-money.jsonl is not what the rules settle today (write the file again: {OutVariable}).\nfile:  {frozen[at]}\nrules: {written[at]}");
            }
        }

        Assert.Equal(frozen.Length, written.Length);
    }

    private static string Line(int number, PlayedRound played)
    {
        var round = played.Final;
        var settled = Settlement.Of(round);

        var moneyIn = played.Bets.ToDictionary(bet => bet.PlayerId, bet => bet.Bet);
        var moneyBack = played.Bets.ToDictionary(bet => bet.PlayerId, _ => 0L);
        foreach (var pair in played.Deal.Pairs)
        {
            moneyIn[pair.BettorId] += pair.Amount;
            moneyBack[pair.BettorId] += pair.Returned;
        }

        foreach (var move in played.Moves)
        {
            moneyIn[move.PlayerId] += move.Charged;
            moneyBack[move.PlayerId] += move.Paid;
        }

        foreach (var seat in settled.Seats)
        {
            moneyBack[seat.PlayerId] += seat.Returned;
        }

        var seats = string.Join(',', round.Seats.Select((seat, index) => Seat(seat, played.Bets[index].Bet)));
        var pairs = string.Join(',', played.PairBets.Select(bet => Invariant($"{{\"by\":{bet.BettorId},\"on\":{bet.TargetId},\"amount\":{bet.Amount}}}")));
        return Invariant($"{{\"n\":{number},\"dealer\":{Codes(round.Dealer)},\"seats\":[{seats}],\"pairs\":[{pairs}],\"in\":{Totals(moneyIn)},\"back\":{Totals(moneyBack)}}}");
    }

    private static string Seat(SeatState seat, long bet)
    {
        var hands = string.Join(',', seat.Hands.Select(hand => Invariant($"{{\"cards\":{Codes(hand.Cards)},\"bet\":{hand.Bet}}}")));
        return Invariant($"{{\"p\":{seat.PlayerId},\"bet\":{bet},\"insurance\":{seat.Insurance},\"exit\":{(int)seat.Exit},\"hands\":[{hands}]}}");
    }

    private static string Codes(IEnumerable<Card> cards) => $"[{string.Join(',', cards.Select(card => card.Code.ToString(CultureInfo.InvariantCulture)))}]";

    private static string Totals(Dictionary<long, long> totals) =>
        "{" + string.Join(',', totals.OrderBy(total => total.Key).Select(total => Invariant($"\"{total.Key}\":{total.Value}"))) + "}";

    private static string Invariant(FormattableString text) => FormattableString.Invariant(text);
}
