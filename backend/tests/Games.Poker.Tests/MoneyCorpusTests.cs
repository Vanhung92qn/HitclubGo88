using System.Text;
using System.Text.Json.Nodes;

namespace Games.Poker.Tests;

/// <summary>
/// The money of Poker as the rules SETTLE it, written out for a second reading (docs/THIET-KE-POKER.md §7 B2): the end-to-end
/// harness has a money module of its own, written from the owner's decisions and the contract and not from these rules
/// (e2e/poker-rules.mjs: hands judged by sorting every five, pots peeled), and the two are held against each other on a
/// file of rounds — e2e/testdata/poker-money.jsonl. A line is one round: its setup (stake, rake, button, each seat's chips
/// and hole, the board), every step in order (the machine's marked), and what the settlement answered — each seat's bet and
/// net, every pot with its contenders and each winner's share, take and rake, the hands made public with their labels and
/// best five, the board as far as it was turned.
/// <para>
/// This test keeps that file TRUE: it plays the same rounds again (seeded) and the text must be the file's, byte for byte.
/// A change of the rules turns it red here, in CI; the file is then written again (<c>POKER_MONEY_CORPUS_OUT</c> =
/// e2e/testdata/poker-money.jsonl), and the harness's own test (<c>node --test e2e/poker-rules.test.mjs</c>) says whether the
/// second reading still agrees.
/// </para>
/// <para>
/// What is in it: rounds as chance makes them — two to nine seats, every stake —; then, from a larger run, the rounds money
/// is most easily wrong about: a board run out from the deal, an odd chip, a raise below the stake, a split pot, three pots
/// or more, a seat left alone after a raise.
/// </para>
/// </summary>
public sealed class MoneyCorpusTests
{
    private const string OutVariable = "POKER_MONEY_CORPUS_OUT";
    private const int Seed = 20_261_028;
    private const int AsTheyCome = 1_000;
    private const int Searched = 80_000;
    private const int EachKind = 100;
    private const int Kinds = 6;

    private static readonly string Frozen = Path.Combine(AppContext.BaseDirectory, "TestData", "poker-money.jsonl");

    [Fact]
    public void The_file_of_settled_rounds_is_what_the_rules_settle_today()
    {
        var random = new Random(Seed);
        var rounds = new List<PokerRoundTranscript>();
        for (var i = 0; i < AsTheyCome; i++)
        {
            rounds.Add(RandomRounds.Play(random, RandomRounds.Setup(random, 2 + (i % (Deal.MaximumPlayers - 1)))));
        }

        var kept = new Dictionary<string, int>();
        for (var i = 0; i < Searched; i++)
        {
            var round = RandomRounds.Play(random, RandomRounds.Setup(random, 2 + (i % (Deal.MaximumPlayers - 1))));
            var kind = KindOf(round);
            if (kind is not null && kept.GetValueOrDefault(kind) < EachKind)
            {
                kept[kind] = kept.GetValueOrDefault(kind) + 1;
                rounds.Add(round);
            }
        }

        var text = new StringBuilder();
        for (var i = 0; i < rounds.Count; i++)
        {
            text.Append(Line(i + 1, rounds[i])).Append('\n');
        }

        var said = $"{rounds.Count} rounds; searched for: {string.Join(", ", kept.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => $"{k.Key} {k.Value}"))}";
        TestContext.Current.TestOutputHelper?.WriteLine(said);
        var output = Environment.GetEnvironmentVariable(OutVariable);
        if (output is { Length: > 0 })
        {
            // The file is being written: there is nothing to hold it against yet.
            File.WriteAllText(output, text.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            return;
        }

        // What the second reading must meet is in the file, each many times.
        Assert.True(kept.Count == Kinds && kept.Values.All(n => n == EachKind), said);

        var frozen = File.ReadAllText(Frozen).Split('\n');
        var written = text.ToString().Split('\n');
        for (var at = 0; at < Math.Min(frozen.Length, written.Length); at++)
        {
            if (frozen[at] != written[at])
            {
                Assert.Fail($"Line {at + 1} of e2e/testdata/poker-money.jsonl is not what the rules settle today (write the file again: {OutVariable}).\nfile:  {frozen[at]}\ntoday: {written[at]}");
            }
        }

        Assert.Equal(frozen.Length, written.Length);
    }

    // The case of a round money is most easily wrong about, or null — the rarest first.
    private static string? KindOf(PokerRoundTranscript round)
    {
        var state = round.Replay();
        var outcome = state.Outcome!;
        if (Round.Start(round.Setup).State.Phase == RoundPhase.RunOut)
        {
            return "run out from the deal";
        }

        if (outcome.Pots.Any(p => p.Shares.Length > 1 && p.Shares[0].Share != p.Shares[^1].Share))
        {
            return "odd chip";
        }

        if (round.Steps.Any(s => s.Kind == StepKind.Raise && s.Extra < round.Setup.Stake))
        {
            return "raise below the stake";
        }

        if (outcome.Pots.Any(p => p.Shares.Length > 1))
        {
            return "split pot";
        }

        if (outcome.Pots.Length >= 3)
        {
            return "side pots";
        }

        return !outcome.Showdown && round.Steps.Any(s => s.Kind == StepKind.Raise) ? "alone after a raise" : null;
    }

    private static string Line(int id, PokerRoundTranscript round)
    {
        var outcome = round.Replay().Outcome!;
        var setup = round.Setup;
        var seats = new JsonArray();
        foreach (var (seat, hole) in setup.Deal.Holes)
        {
            seats.Add(new JsonObject { ["seat"] = seat, ["chips"] = setup.Chips[seat], ["hole"] = Codes(hole.Cards) });
        }

        var steps = new JsonArray();
        foreach (var step in round.Steps)
        {
            JsonArray item = step.Kind switch
            {
                StepKind.RunOut => ["runout"],
                StepKind.Raise => ["raise", step.Seat, step.Extra],
                var kind => [kind.ToString().ToLowerInvariant(), step.Seat],
            };
            if (step.ByMachine)
            {
                item.Add("machine");
            }

            steps.Add(item);
        }

        var pots = new JsonArray();
        foreach (var pot in outcome.Pots)
        {
            pots.Add(new JsonObject
            {
                ["amount"] = pot.Amount,
                ["contenders"] = new JsonArray([.. pot.Contenders.Select(c => (JsonNode)c)]),
                ["shares"] = new JsonArray([.. pot.Shares.Select(s => (JsonNode)new JsonArray(s.Seat, s.Share, s.Take, s.Rake))]),
            });
        }

        var results = new JsonArray();
        foreach (var result in outcome.Seats)
        {
            results.Add(new JsonArray(result.Seat, result.Committed, result.Net));
        }

        var shown = new JsonArray();
        foreach (var hand in outcome.Shown)
        {
            shown.Add(new JsonArray(hand.Seat, (int)hand.Value.Category, Codes(hand.BestFive)));
        }

        var line = new JsonObject
        {
            ["id"] = id,
            ["stake"] = setup.Stake,
            ["rakeBp"] = setup.RakeBasisPoints,
            ["button"] = setup.Button,
            ["seats"] = seats,
            ["board"] = Codes(setup.Deal.Board),
            ["steps"] = steps,
            ["expected"] = new JsonObject
            {
                ["seats"] = results,
                ["pots"] = pots,
                ["rake"] = outcome.Rake,
                ["collected"] = outcome.Collected,
                ["shown"] = shown,
                ["board"] = Codes(outcome.Board),
            },
        };
        return line.ToJsonString();
    }

    private static JsonArray Codes(IEnumerable<Card> cards) => new([.. cards.Select(c => (JsonNode)c.Code)]);
}
