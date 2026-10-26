using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace Games.Lieng.Tests;

/// <summary>
/// The money of Liêng as the rules SETTLE it, written out for a second reading (docs/THIET-KE-LIENG.md §6): the end-to-end
/// harness has a money module of its own, written from the rule sheet, the owner's decisions and the contract and not from
/// these rules (e2e/lieng-rules.mjs, another way of cutting the pots), and the two are held against each other on a file of
/// rounds — e2e/testdata/lieng-money.jsonl. A line is one round: its setup (stake, rake, first seat, each seat's chips and
/// cards), every step in order (the machine's marked), and what the settlement answered — each seat's bet and net, every
/// pot with its contenders, winner, take and rake, the hands made public with their labels.
/// <para>
/// This test keeps that file TRUE: it plays the same rounds again (seeded) and the text must be the file's, byte for byte.
/// A change of the rules turns it red here, in CI; the file is then written again (<c>LIENG_MONEY_CORPUS_OUT</c> =
/// e2e/testdata/lieng-money.jsonl), and the harness's own test (<c>node --test e2e/lieng-rules.test.mjs</c>) says whether the
/// second reading still agrees. Once the game class exists, its rounds take this file's place (as Tiến Lên's do).
/// </para>
/// <para>
/// What is in it: rounds as chance makes them — two to nine seats, every stake —; then, from a larger run, the rounds money
/// is most easily wrong about: side pots, several seats all in, a raise below the stake, a seat left alone after a raise, a
/// round nobody could bet in.
/// </para>
/// </summary>
public sealed class MoneyCorpusTests
{
    private const string OutVariable = "LIENG_MONEY_CORPUS_OUT";
    private const int Seed = 20_261_027;
    private const int AsTheyCome = 1_000;
    private const int Searched = 60_000;
    private const int EachKind = 100;

    private static readonly string Frozen = Path.Combine(AppContext.BaseDirectory, "TestData", "lieng-money.jsonl");

    [Fact]
    public void The_file_of_settled_rounds_is_what_the_rules_settle_today()
    {
        var random = new Random(Seed);
        var rounds = new List<LiengRoundTranscript>();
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
        Assert.True(kept.Count == 5 && kept.Values.All(n => n == EachKind), said);

        var frozen = File.ReadAllText(Frozen).Split('\n');
        var written = text.ToString().Split('\n');
        for (var at = 0; at < Math.Min(frozen.Length, written.Length); at++)
        {
            if (frozen[at] != written[at])
            {
                Assert.Fail($"Line {at + 1} of e2e/testdata/lieng-money.jsonl is not what the rules settle today (write the file again: {OutVariable}).\nfile:  {frozen[at]}\ntoday: {written[at]}");
            }
        }

        Assert.Equal(frozen.Length, written.Length);
    }

    // The case of a round money is most easily wrong about, or null.
    private static string? KindOf(LiengRoundTranscript round)
    {
        var state = round.Replay();
        var outcome = state.Outcome!;
        if (outcome.LastMove is null)
        {
            return "nobody could bet";
        }

        // The rarest first.
        if (round.Steps.Any(s => s.Kind == StepKind.Raise && s.Extra < round.Setup.Stake))
        {
            return "raise below the stake";
        }

        if (outcome.Pots.Length >= 3)
        {
            return "side pots";
        }

        if (state.Seats.Count(s => s.IsAllIn) >= 3)
        {
            return "all in";
        }

        return !outcome.Showdown && round.Steps.Any(s => s.Kind == StepKind.Raise) ? "alone after a raise" : null;
    }

    private static string Line(int id, LiengRoundTranscript round)
    {
        var state = round.Replay();
        var outcome = state.Outcome!;
        var setup = round.Setup;
        var seats = new JsonArray();
        foreach (var (seat, hand) in setup.Deal.Hands)
        {
            seats.Add(new JsonObject { ["seat"] = seat, ["chips"] = setup.Chips[seat], ["hand"] = Codes(hand.Cards) });
        }

        var steps = new JsonArray();
        foreach (var step in round.Steps)
        {
            JsonArray item = step.Kind switch
            {
                StepKind.OpenBetting => ["open"],
                StepKind.Show => ["show", step.Seat, Codes(step.Cards)],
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
                ["amount"] = pot.Amount, ["winner"] = pot.Winner, ["contenders"] = new JsonArray([.. pot.Contenders.Select(c => (JsonNode)c)]),
                ["take"] = pot.Take, ["rake"] = pot.Rake,
            });
        }

        var results = new JsonArray();
        foreach (var result in outcome.Seats)
        {
            results.Add(new JsonArray(result.Seat, result.Bet, result.Net));
        }

        var shown = new JsonArray();
        foreach (var (seat, hand) in outcome.Shown)
        {
            shown.Add(new JsonArray(seat, hand.Label));
        }

        var line = new JsonObject
        {
            ["id"] = id,
            ["stake"] = setup.Stake,
            ["rakeBp"] = setup.RakeBasisPoints,
            ["first"] = setup.FirstSeat,
            ["seats"] = seats,
            ["steps"] = steps,
            ["expected"] = new JsonObject
            {
                ["seats"] = results,
                ["pots"] = pots,
                ["rake"] = outcome.Rake,
                ["collected"] = outcome.Collected,
                ["shown"] = shown,
            },
        };
        return line.ToJsonString();
    }

    private static JsonArray Codes(IEnumerable<Card> cards) => new([.. cards.Select(c => (JsonNode)c.Code)]);
}
