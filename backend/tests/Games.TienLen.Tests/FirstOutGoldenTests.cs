using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Games.TienLen.HeavyBombs;

namespace Games.TienLen.Tests;

/// <summary>
/// The rounds that end with the first empty hand — Sunwin's (LightBombs) and Đếm Lá's (HeavyBombs) — pinned to what the
/// rules did before a round could be played on until every seat is placed. Seeded random rounds of two, three and four
/// players, dealt at random and dealt loaded with bombs, are played out; everything the rules say on the way is written
/// down — every event, every chop, the state after every move, the move a timeout would make, the outcome, and the
/// settlement — and each round's record is hashed. The golden file holds those hashes as the rules of commit a249b448
/// wrote them: a change of the round machine that changes anything a round of these variants does is red here, round by
/// round, whatever the other tests say.
/// <para>
/// The file is written only by hand, from rules known to be right: set <c>TIENLEN_WRITE_FIRST_OUT_GOLDEN=1</c> and run
/// this test once. Rewriting it to make the test green defeats it.
/// </para>
/// </summary>
public sealed class FirstOutGoldenTests
{
    private const string GoldenName = "first-out-golden.txt";

    private const string WriteVariable = "TIENLEN_WRITE_FIRST_OUT_GOLDEN";

    private const int RoundsOfEachKind = 150;

    private const long Stake = 1_000;

    private static readonly (string Name, TienLenRules Rules)[] Variants =
    [
        ("LightBombs.OpeningRound", LightBombsRules.OpeningRound),
        ("LightBombs.OtherRounds", LightBombsRules.OtherRounds),
        ("HeavyBombs.Rules", HeavyBombsRules.Rules),
    ];

    [Fact]
    public void Every_round_that_ends_with_the_first_empty_hand_does_what_it_did_before()
    {
        var lines = new List<string>();
        var finishes = 0;
        var instantWins = 0;
        var chops = 0;
        var chained = 0;
        foreach (var (name, rules) in Variants)
        {
            for (var players = Deal.MinimumPlayers; players <= Deal.MaximumPlayers; players++)
            {
                var random = new Random(20261213 + (players * 31) + name.Length);
                for (var round = 0; round < RoundsOfEachKind; round++)
                {
                    var loaded = round % 3 == 2;
                    var seats = Enumerable.Range(0, Deal.MaximumPlayers).OrderBy(_ => random.Next()).Take(players).ToArray();
                    var deal = loaded ? ChopPropertyTests.LoadedDeal(seats, random) : Deal.Shuffle(seats, new SeededShuffleSource(random.Next()));
                    var (record, outcome) = Play(deal, rules, random);
                    finishes += outcome.InstantWin is null ? 1 : 0;
                    instantWins += outcome.InstantWin is null ? 0 : 1;
                    chops += outcome.Chops.Length;
                    chained += outcome.Chops.Count(chop => chop.ChopsAChop);
                    lines.Add($"{name} {players} {round} {Hash(record)}");
                }
            }
        }

        // The rounds pinned are of every kind there is to pin.
        Assert.True(
            finishes >= 900 && instantWins >= 300 && chops >= 150 && chained >= 5,
            $"{finishes} played out, {instantWins} instant wins, {chops} chops, {chained} of them chopping a chop");

        var path = GoldenPath();
        if (Environment.GetEnvironmentVariable(WriteVariable) == "1")
        {
            File.WriteAllText(path, string.Join('\n', lines) + "\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            return;
        }

        var golden = File.ReadAllLines(path);
        Assert.Equal(lines.Count, golden.Length);
        for (var i = 0; i < lines.Count; i++)
        {
            Assert.True(golden[i] == lines[i], $"Line {i + 1} of {GoldenName}: the rules of a249b448 wrote '{golden[i]}', these write '{lines[i]}'.");
        }
    }

    // The round played to its end by a seeded player, and everything the rules said on the way, in words.
    private static (string Record, RoundOutcome Outcome) Play(Deal deal, TienLenRules rules, Random random)
    {
        var record = new StringBuilder();
        var start = Round.Start(deal, rules);
        Write(record, start.Events);
        var state = start.State;
        Write(record, state);
        while (!state.IsFinished)
        {
            var seat = state.TurnSeat ?? throw new InvalidOperationException("A round that goes on has a seat to act.");
            record.Append(CultureInfo.InvariantCulture, $"timeout {Move(Round.TimeoutMove(state))}\n");
            var move = Choose(state, random);
            var result = Round.Apply(state, seat, move);
            Assert.True(result.Accepted, $"seat {seat} {move}: refused with {result.Refusal}");
            record.Append(CultureInfo.InvariantCulture, $"seat {seat} {Move(move)}\n");
            if (result.Chop is { } chop)
            {
                Write(record, "chop", chop);
            }

            Write(record, result.Events);
            state = result.State;
            Write(record, state);
        }

        var outcome = state.Outcome!;
        Write(record, CardCountSettlement.Settle(outcome, Stake, LightBombsRules.DefaultRakeBasisPoints));
        for (var i = 0; i < outcome.Chops.Length; i++)
        {
            record.Append(CultureInfo.InvariantCulture, $"transfer {i} {TienLenSettlement.TransferInUnits(rules, outcome.Chops, i)}\n");
        }

        return (record.ToString(), outcome);
    }

    // A chop four times in five when there is one, so that chains of chops are pinned too; else a pass one time in three
    // when a pass is allowed, else any play the rules take. Plays are the subsets of the hand that the rules take
    // (RandomRounds.LegalPlays), so the choice owes nothing to how the rules find plays.
    private static Move Choose(RoundState state, Random random)
    {
        var plays = RandomRounds.LegalPlays(state);
        var chopsOfTable = state.OnTable is { } onTable
            ? plays.Where(cards => Combination.Classify(cards) is { } play && play.IsChopOf(onTable)).ToList()
            : [];
        if (chopsOfTable.Count > 0 && random.Next(5) != 0)
        {
            return Games.TienLen.Move.Play(chopsOfTable[random.Next(chopsOfTable.Count)]);
        }

        return state.OnTable is not null && (plays.Count == 0 || random.Next(3) == 0) ? Games.TienLen.Move.Pass : Games.TienLen.Move.Play(plays[random.Next(plays.Count)]);
    }

    private static void Write(StringBuilder record, IEnumerable<RoundEvent> events)
    {
        foreach (var happened in events)
        {
            switch (happened)
            {
                case RoundStarted started:
                    record.Append(CultureInfo.InvariantCulture, $"started first {started.FirstSeat} {string.Join(' ', started.Hands.Select(h => $"{h.Seat}:{Cards(h.Hand)}"))}\n");
                    break;
                case CardsPlayed played:
                    record.Append(CultureInfo.InvariantCulture, $"played {played.Seat} {Play(played.Play)} left {played.CardsLeft} next {played.NextSeat}\n");
                    break;
                case TurnPassed passed:
                    record.Append(CultureInfo.InvariantCulture, $"passed {passed.Seat} next {passed.NextSeat}\n");
                    break;
                case TrickReset reset:
                    record.Append(CultureInfo.InvariantCulture, $"reset {reset.LeaderSeat}\n");
                    break;
                case RoundFinished finished:
                    Write(record, finished.Outcome);
                    break;
                default:
                    record.Append(CultureInfo.InvariantCulture, $"event {happened.GetType().Name}\n");
                    break;
            }
        }
    }

    private static void Write(StringBuilder record, RoundOutcome outcome)
    {
        record.Append(CultureInfo.InvariantCulture, $"finished winner {outcome.WinnerSeat} instant {outcome.InstantWin?.ToString() ?? "-"} by {(outcome.FinishingPlay is { } play ? Play(play) : "-")} spades {outcome.ThreeOfSpadesFinish}\n");
        record.Append(CultureInfo.InvariantCulture, $"hands {string.Join(' ', outcome.Hands.Select(h => $"{h.Seat}:{Cards(h.Hand)}"))}\n");
        foreach (var chop in outcome.Chops)
        {
            Write(record, "owed", chop);
        }
    }

    private static void Write(StringBuilder record, RoundState state)
    {
        record.Append(CultureInfo.InvariantCulture, $"state turn {state.TurnSeat?.ToString(CultureInfo.InvariantCulture) ?? "-"} table {(state.OnTable is { } onTable ? Play(onTable) : "-")} by {state.OnTableSeat?.ToString(CultureInfo.InvariantCulture) ?? "-"} chopping {state.OnTableIsAChop} chops {state.Chops.Length}");
        foreach (var seat in state.Seats)
        {
            record.Append(CultureInfo.InvariantCulture, $" {seat.Seat}:{seat.Hand.Count}{(seat.HasPassed ? "p" : string.Empty)}");
        }

        record.Append('\n');
    }

    private static void Write(StringBuilder record, string what, Chop chop) =>
        record.Append(CultureInfo.InvariantCulture, $"{what} {chop.ChopperSeat} chops {chop.ChoppedSeat} {Play(chop.Chopped)} price {chop.PriceInUnits} chain {chop.ChopsAChop}\n");

    private static void Write(StringBuilder record, RoundSettlement settlement)
    {
        record.Append(CultureInfo.InvariantCulture, $"settled winner {settlement.WinnerSeat} collected {settlement.Collected} rake {settlement.Rake}\n");
        foreach (var seat in settlement.Seats)
        {
            record.Append(CultureInfo.InvariantCulture, $"seat {seat.Seat} net {seat.Net} rake {seat.RakePaid} owes {Lines(seat.Owes)} receives {Lines(seat.Receives)}\n");
        }
    }

    private static string Lines(IEnumerable<SettlementLine> lines) =>
        string.Join(',', lines.Select(line => $"{(int)line.Reason}x{line.Count}={line.Units}/{line.Amount}"));

    private static string Move(Move move) => move.IsPass ? "pass" : Cards(move.Cards);

    private static string Play(Combination play) => $"{play.Kind}/{play.Length}/{play.Top.Code}[{Cards(play.Cards)}]";

    private static string Cards(CardSet cards) => string.Join(',', cards.Select(card => card.Code.ToString(CultureInfo.InvariantCulture)));

    private static string Hash(string record) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(record)))[..16].ToLowerInvariant();

    private static string GoldenPath([CallerFilePath] string here = "") => Path.Combine(Path.GetDirectoryName(here)!, "TestData", GoldenName);
}
