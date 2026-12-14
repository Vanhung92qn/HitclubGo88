using System.Text.Json.Nodes;
using Games.TienLen;
using Games.TienLen.LightBombs;
using Games.TienLen.Tests;
using Platform.GameHost.Games.TienLen;
using Platform.GameHost.Tables;
using Platform.Protocol.Tables;
using Platform.Protocol.TienLen;
using static Platform.GameHost.Tests.TienLen.TestTables;

namespace Platform.GameHost.Tests.TienLen;

/// <summary>
/// The legality machine (tools/tlmn-diff) held against the GAME CLASS, not only against the rules: for every trial of a
/// corpus of the client's own verdicts — the cards on a table, a hand — a round of the real game is dealt and played to
/// exactly that table and that hand, and EVERY subset of the hand is sent to it as a player sends a play: a 253 whose
/// <c>cs</c> holds the wire's card codes. What the round takes (<see cref="RoundStep.Moved"/>) must be what the rules
/// take, play for play — and so what the client lets a player send, but for the differences Games.TienLen.Tests names.
/// A mistake between the wire and the rules — a code read as another card, a list read wrongly, a state that is not the
/// one told — has nowhere to hide in tens of millions of plays.
/// </summary>
public sealed class TienLenClientCorpusTests
{
    private const string CorpusVariable = "TLMN_DIFF_CORPUS";
    private const string ReportVariable = "TLMN_DIFF_GAME_REPORT";
    private const long FrozenTrials = 10_000;

    private static readonly string FrozenCorpus = Path.Combine(AppContext.BaseDirectory, "TestData", "client-verdicts.txt");
    private static readonly TienLenGame Game = new(global::Games.TienLen.TienLenVariants.LightBombsGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin);

    public static TheoryData<string> Corpora()
    {
        var corpora = new TheoryData<string> { FrozenCorpus };
        if (Environment.GetEnvironmentVariable(CorpusVariable) is { Length: > 0 } fresh)
        {
            corpora.Add(fresh);
        }

        return corpora;
    }

    [Theory]
    [MemberData(nameof(Corpora))]
    public void A_round_takes_from_a_seat_exactly_the_plays_the_rules_take_whatever_cards_the_seat_sends(string corpus)
    {
        var report = ClientCorpus.Judge(corpus, RoundAt);
        if (corpus != FrozenCorpus && Environment.GetEnvironmentVariable(ReportVariable) is { Length: > 0 } reportPath)
        {
            File.WriteAllText(reportPath, report.ToString());
        }

        var described = report.Describe(CorpusReport.UnexpectedQuoted);
        Assert.True(report.Unexpected.Count == 0, described);

        // It looked at what it claims: nearly every trial was brought to a real round, and every subset of every such hand
        // was sent. (Two kinds of trial cannot be: twelve cards on the table before a hand of fewer than thirteen - whoever
        // lays twelve cards down after another play of its own is out - and a hand that wins at the deal under both lists.)
        Assert.True(report.Trials >= FrozenTrials, described);
        Assert.True(report.TrialsJudgedTwice + report.TrialsNotJudgedTwice == report.Trials && report.TrialsNotJudgedTwice * 50 < report.Trials, described);
        Assert.True(report.PlaysJudgedTwice > report.CandidatePlays * 95 / 100 && report.LegalPlays > report.Trials, described);
        Assert.All(Enum.GetValues<TableKind>(), table => Assert.True(report.TrialsByTable[(int)table] > 0, $"no trial with {table} on the table"));
    }

    /// <summary>
    /// A round of the real game brought to this table and this hand — the seat to act holds exactly the hand, the cards
    /// on the table are exactly these — and the function that sends it a play. Null when no round can be brought there.
    /// </summary>
    private static Func<CardSet, bool>? RoundAt(CardSet onTable, IReadOnlyList<Card> hand)
    {
        const int Leader = 0;
        const int Seat = 1;
        var holds = CardSet.Of([.. hand]);
        var spare = Deal.HandSize - holds.Count;

        // A seat with fewer than thirteen cards led its other cards away first; to lay the table's cards the other seat
        // must then win one trick with a card of its own - and keep a card after the table's.
        var needsAnswer = spare > 0 && !onTable.IsEmpty;
        if (onTable.Count + (needsAnswer ? 1 : 0) >= Deal.HandSize + (spare == 0 ? 1 : 0))
        {
            return null;
        }

        // The cards nobody of the trial holds, taken in strides: neighbours in a hand are then of different ranks, and a
        // hand completed with them is seldom one that wins at the deal.
        var free = CardSet.FullDeck.Except(onTable).Except(holds).ToArray();
        var stride = Strides.First(step => free.Length % step != 0);
        for (var attempt = 0; attempt < 8; attempt++)
        {
            // The cards the seat leads away (the lowest of them last), the leader's answer to that last one, and whatever
            // completes the leader's hand: other free cards at each attempt, the table's opening round at every second.
            var opening = attempt % 2 == 1;
            var turned = Enumerable.Range(0, free.Length).Select(index => free[((attempt / 2 * 3) + (index * stride)) % free.Length]).ToArray();
            var away = turned.Take(spare).Order().ToArray();
            var rest = turned.Skip(spare).ToArray();
            Card? answer = needsAnswer ? rest.Max() : null;
            if (answer is { } higher && higher < away[0])
            {
                continue;
            }

            var fill = rest.Where(card => card != answer).Take(Deal.HandSize - onTable.Count - (needsAnswer ? 1 : 0));
            var leaderHolds = onTable.Union(CardSet.Of([.. fill])).Union(answer is { } card ? CardSet.Of(card) : CardSet.Empty);
            var deal = new Deal([new SeatHand(Leader, leaderHolds), new SeatHand(Seat, holds.Union(CardSet.Of(away)))], spare > 0 || onTable.IsEmpty ? Seat : Leader);
            if (InstantWins.Winner(deal, opening ? LightBombsRules.OpeningRound.InstantWins : LightBombsRules.OtherRounds.InstantWins) is not null)
            {
                continue;
            }

            var step = Assert.IsType<RoundStep.Moved>(Game.Deal(Request(deal, opening: opening), new DealingSource(deal)).Begin());
            void Send(int seat, CardSet? cards) => step = Assert.IsType<RoundStep.Moved>(
                cards is { } played ? step.Next.Handle(seat, TienLenWire.Play, TestCards.Play(TestCards.Codes(played))) : step.Next.Handle(seat, TienLenWire.Pass, TestCards.Pass()));

            // The seat leads its spare cards away one by one, the lowest last; the leader passes on each but the last,
            // which it beats; the seat passes, and the leader lays the table's cards.
            foreach (var led in Enumerable.Reverse(away))
            {
                Send(Seat, CardSet.Of(led));
                Send(Leader, led == away[0] && answer is { } beats ? CardSet.Of(beats) : null);
            }

            if (needsAnswer)
            {
                Send(Seat, null);
            }

            if (!onTable.IsEmpty)
            {
                Send(Leader, onTable);
            }

            // The round says so itself: this table, this hand, this seat to act.
            Assert.Null(step.Finished);
            var view = step.Next.ViewOf(Seat, Snapshot, TimeSpan.FromSeconds(10)).ToWire()[1]!;
            Assert.Equal(TestCards.Wire(onTable), view["ldc"]!.ToJsonString());
            Assert.Equal((3, TestCards.Wire(holds)), ((long)view["ps"]![Seat]!["pS"]!, view["ps"]![Seat]!["cs"]!.ToJsonString()));

            // Every subset is sent as a 253: its cards as the wire's codes, in ONE body whose list is written anew each time.
            var round = step.Next;
            var codes = new JsonArray();
            var body = new JsonObject { ["cmd"] = TienLenWire.Play, ["cs"] = codes };
            var nodes = new JsonNode?[Card.DeckSize];
            return subset =>
            {
                codes.Clear();
                foreach (var sent in subset)
                {
                    codes.Add(nodes[sent.Code] ??= JsonValue.Create((long)sent.Code));
                }

                return round.Handle(Seat, TienLenWire.Play, body) is RoundStep.Moved;
            };
        }

        return null;
    }

    /// <summary>Steps through the free cards: the first that does not divide their number visits every one of them.</summary>
    private static readonly int[] Strides = [7, 11, 13, 17];

    private static TableSnapshot Snapshot { get; } = new(
        Stake: 1_000,
        TablePhase.Playing,
        Seats: 2,
        ResultMilliseconds: 5_000,
        [new TableSeat(PlayerAt(0), 0, "p0", 500_000, true, "/a/01.png", false), new TableSeat(PlayerAt(1), 1, "p1", 500_000, false, "/a/01.png", false)]);
}
