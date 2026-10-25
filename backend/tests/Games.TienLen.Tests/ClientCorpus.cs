using System.Buffers;
using System.Globalization;
using System.Numerics;
using System.Text;

namespace Games.TienLen.Tests;

/// <summary>What lies on the table of a trial, as the chop table tells the kinds apart.</summary>
internal enum TableKind
{
    Nothing,
    OneCard,
    OneTwo,
    Pair,
    PairOfTwos,
    Triple,
    Straight,
    FourOfAKind,
    ThreePairStraight,
    FourPairStraight,
}

/// <summary>
/// The places where the client is NOT an oracle of legality (reconnaissance of 2026-10-09, fact 9), each an exact
/// predicate in <see cref="ClientCorpus"/>. A difference between the client and the rules that fits none of them fails.
/// </summary>
internal enum ExpectedDifference
{
    /// <summary>
    /// X1 — the client sends ONE card that does not beat the ONE TWO on the table. Its PLAY button never compares one card
    /// with one card (TienLenFullScreenGameView.ts:463); against a two, every card of a bomb the client offers may be
    /// picked, and so may be sent alone. The rules refuse it.
    /// </summary>
    ClientSendsOneCardThatDoesNotBeatATwo,

    /// <summary>
    /// X2 — the rules accept pair-straights on pair-straights of the same ranks because their highest card is higher (owner
    /// decision 2026-10-09: the standard rule); the client wants the LOWER card of its top pair above the table's top card
    /// (DemLa_CardLib.ts:331-333, 343-345) and does not send them.
    /// </summary>
    ClientCannotSendPairStraightsOfTheSameRanks,

    /// <summary>X2' — a trial in which the plays of X2 are the only legal ones: the client hides its PLAY button.</summary>
    ClientHidesPlayAlthoughPairStraightsOfTheSameRanksWin,

    /// <summary>
    /// X3 — the client keeps its PLAY button although nothing is legal: against a two, a pair of twos, a four of a kind or
    /// pair-straights it offers Q-Q-K-K-A-A-2-2 as "four pair-straights" (getHigherFourPairs has no guard against twos,
    /// DemLa_CardLib.ts:338-348), which its own PLAY button then refuses to send.
    /// </summary>
    ClientKeepsPlayForPairsFromTheQueenToTheTwo,
}

/// <summary>What judging a corpus found. <see cref="ToString"/> is the report the machine prints.</summary>
internal sealed class CorpusReport
{
    public const int ExamplesKept = 3;

    /// <summary>How many unexpected differences a failed assertion quotes; the machine's report has them all.</summary>
    public const int UnexpectedQuoted = 40;

    public required string Path { get; init; }

    public string Parameters { get; set; } = string.Empty;

    public Dictionary<string, string> ModuleSha256 { get; } = [];

    /// <summary>Every card set whose shape was compared: the exhaustive ones and the corpus's own lines.</summary>
    public long CardSets { get; set; }

    /// <summary>The corpus's own card-set lines, which its end mark counts.</summary>
    public long CardSetLines { get; set; }

    public SortedDictionary<char, long> CardSetsByClientLabel { get; } = [];

    public long Trials { get; set; }

    public long TrialsWithPlayHidden { get; set; }

    public long CandidatePlays { get; set; }

    public long LegalPlays { get; set; }

    /// <summary>Trials a second judge was asked about (<see cref="ClientCorpus.SecondJudge"/>), and the candidate plays it judged in them.</summary>
    public long TrialsJudgedTwice { get; set; }

    public long PlaysJudgedTwice { get; set; }

    /// <summary>Trials the second judge could not set up: judged by the rules alone.</summary>
    public long TrialsNotJudgedTwice { get; set; }

    public long[] TrialsByTable { get; } = new long[Enum.GetValues<TableKind>().Length];

    /// <summary>Plays both the rules and the client accept, by kind played and by what was on the table.</summary>
    public long[,] AgreedPlays { get; } = new long[Enum.GetValues<CombinationKind>().Length + 1, Enum.GetValues<TableKind>().Length];

    public SortedDictionary<ExpectedDifference, long> Expected { get; } = [];

    /// <summary>Every expected difference met, with its class, in the corpus's order: the machine keeps them all in a file.</summary>
    public List<(ExpectedDifference Class, string Case)> EveryExpected { get; } = [];

    /// <summary>Every difference that no expected class explains.</summary>
    public List<string> Unexpected { get; } = [];

    public override string ToString() => Describe(int.MaxValue);

    /// <summary>The report, with at most so many of the unexpected differences written out.</summary>
    public string Describe(int unexpectedShown)
    {
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"corpus: {Path}");
        text.AppendLine(CultureInfo.InvariantCulture, $"  {Parameters}");
        foreach (var (module, sha256) in ModuleSha256.OrderBy(m => m.Key, StringComparer.Ordinal))
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"  client module {module} sha256 {sha256}");
        }

        text.AppendLine(CultureInfo.InvariantCulture, $"classification: {CardSets:N0} card sets; by the client's label: {string.Join(", ", CardSetsByClientLabel.Select(l => $"'{l.Key}' {l.Value:N0}"))}");
        text.AppendLine(CultureInfo.InvariantCulture, $"plays: {Trials:N0} trials ({TrialsWithPlayHidden:N0} with the client's PLAY button hidden), {CandidatePlays:N0} candidate plays judged, {LegalPlays:N0} legal by the rules");
        if (TrialsJudgedTwice + TrialsNotJudgedTwice > 0)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"judged a second time, through the game class at a table: {PlaysJudgedTwice:N0} candidate plays in {TrialsJudgedTwice:N0} trials ({TrialsNotJudgedTwice:N0} trials could not be brought to a table)");
        }

        text.AppendLine("trials by what is on the table:");
        foreach (var table in Enum.GetValues<TableKind>())
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"  {TrialsByTable[(int)table],9:N0}  {table}");
        }

        text.AppendLine("plays both sides accept, by what is played on what:");
        foreach (var kind in Enum.GetValues<CombinationKind>())
        {
            foreach (var table in Enum.GetValues<TableKind>())
            {
                if (AgreedPlays[(int)kind, (int)table] > 0)
                {
                    text.AppendLine(CultureInfo.InvariantCulture, $"  {AgreedPlays[(int)kind, (int)table],11:N0}  {kind} on {table}");
                }
            }
        }

        text.AppendLine("expected differences (the client is not an oracle of legality there):");
        foreach (var difference in Enum.GetValues<ExpectedDifference>())
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"  {Expected.GetValueOrDefault(difference),9:N0}  {difference}");
            foreach (var (_, example) in EveryExpected.Where(e => e.Class == difference).Take(ExamplesKept))
            {
                text.AppendLine(CultureInfo.InvariantCulture, $"             e.g. {example}");
            }
        }

        text.AppendLine(CultureInfo.InvariantCulture, $"UNEXPECTED differences: {Unexpected.Count:N0}");
        foreach (var difference in Unexpected.Take(unexpectedShown))
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"  {difference}");
        }

        if (Unexpected.Count > unexpectedShown)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"  … and {Unexpected.Count - unexpectedShown:N0} more");
        }

        return text.ToString();
    }
}

/// <summary>
/// Judges a corpus written by tools/tlmn-diff: every case carries the CLIENT's verdict, and the rules must give the same
/// one except in the expected differences.
/// <list type="bullet">
/// <item><c>E k labels</c> — the shape of every set of k cards, k = 1…4, one character per set in the order of its
///   ascending codes;</item>
/// <item><c>C cards label</c> — the shape of one card set (thirteen hexadecimal digits, bit i = card code i);</item>
/// <item><c>T table hand P|H masks</c> — a trial: the cards on the table, a hand, whether the client shows its PLAY button,
///   and the subsets of the hand it lets the player send (bit j = the hand's j-th card by ascending code). EVERY subset
///   of the hand is judged: the rules must accept exactly those.</item>
/// </list>
/// Labels: <c>-</c> nothing, <c>1</c> one card, <c>2</c> pair, <c>3</c> triple, <c>4</c> four of a kind, <c>S</c> straight,
/// <c>X</c> three pair-straights, <c>Y</c> four pair-straights.
/// </summary>
internal static class ClientCorpus
{
    public const string Format = "# tlmn-diff corpus v1";

    private const int CardMaskDigits = 13;
    private const int ExhaustiveUpTo = 4;
    private const int QueenRank = 12;

    /// <summary>
    /// A second judge of a trial's plays, asked beside the rules: for the cards on the table and a hand, a function that
    /// says whether a subset of the hand is TAKEN as a play - or null when it cannot bring a round to that table and that
    /// hand (the trial is then judged by the rules alone, and counted). It must say what the rules say, for every subset.
    /// May be called on several threads at once.
    /// </summary>
    public delegate Func<CardSet, bool>? SecondJudge(CardSet onTable, IReadOnlyList<Card> hand);

    /// <param name="second">Another judge to hold against the rules on every candidate play (the game class behind a table: Platform.GameHost.Tests).</param>
    public static CorpusReport Judge(string path, SecondJudge? second = null)
    {
        var report = new CorpusReport { Path = path };
        var lines = File.ReadAllLines(path);
        Assert.True(lines.Length > 2 && lines[0] == Format, $"{path} is not a corpus of this format.");
        Assert.True(lines[^1].StartsWith("# end ", StringComparison.Ordinal), $"{path} is cut short: its last line is not the end mark.");

        var trialLines = new List<string>();
        foreach (var line in lines.AsSpan(1, lines.Length - 2))
        {
            Assert.True(line.Length > 0, $"{path}: an empty line.");
            switch (line[0])
            {
                case '#' when line.StartsWith("# module ", StringComparison.Ordinal):
                    var module = line.Split(' ');
                    report.ModuleSha256[module[2]] = module[3]["sha256=".Length..];
                    break;
                case '#' when line.StartsWith("# seed=", StringComparison.Ordinal):
                    report.Parameters = line[2..];
                    break;
                case '#':
                    break;
                case 'E':
                    JudgeEverySetOf(int.Parse(line.AsSpan(2, 1), CultureInfo.InvariantCulture), line.AsSpan(4), report);
                    break;
                case 'C':
                    report.CardSetLines++;
                    JudgeCardSet(CardsOf(line.AsSpan(2, CardMaskDigits)), line[2 + CardMaskDigits + 1], report);
                    break;
                case 'T':
                    trialLines.Add(line);
                    break;
                default:
                    throw new Xunit.Sdk.XunitException($"{path}: unknown line '{line[..Math.Min(line.Length, 40)]}'.");
            }
        }

        // Trials are judged side by side (half the processors) and added up in the corpus's order.
        var judged = new TrialResult[trialLines.Count];
        Parallel.For(
            0,
            trialLines.Count,
            new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) },
            index => judged[index] = JudgeTrial(trialLines[index], second));
        foreach (var trial in judged)
        {
            trial.AddTo(report);
        }

        var end = lines[^1];
        Assert.True(
            end == string.Create(CultureInfo.InvariantCulture, $"# end sets={report.CardSetLines} trials={report.Trials}"),
            $"{path}: the end mark says '{end}', the file holds {report.CardSetLines} card-set lines and {report.Trials} trials.");
        return report;
    }

    /// <summary>The rules' label for a card set, in the corpus's alphabet.</summary>
    public static char LabelOf(CardSet cards) => Combination.Classify(cards)?.Kind switch
    {
        null => '-',
        CombinationKind.SingleCard => '1',
        CombinationKind.Pair => '2',
        CombinationKind.Triple => '3',
        CombinationKind.FourOfAKind => '4',
        CombinationKind.Straight => 'S',
        CombinationKind.ThreePairStraight => 'X',
        CombinationKind.FourPairStraight => 'Y',
        var kind => throw new Xunit.Sdk.XunitException($"No label for {kind}."),
    };

    private static void JudgeEverySetOf(int size, ReadOnlySpan<char> labels, CorpusReport report)
    {
        Assert.InRange(size, 1, ExhaustiveUpTo);
        Span<int> codes = stackalloc int[size];
        Span<Card> cards = stackalloc Card[size];
        for (var i = 0; i < size; i++)
        {
            codes[i] = i;
        }

        var position = 0;
        while (true)
        {
            for (var i = 0; i < size; i++)
            {
                cards[i] = new Card(codes[i]);
            }

            Assert.True(position < labels.Length, $"The corpus has too few labels for the sets of {size} cards.");
            JudgeCardSet(CardSet.Of(cards), labels[position++], report);

            // The next set in the order of ascending codes.
            var moved = size - 1;
            while (moved >= 0 && codes[moved] == Card.DeckSize - size + moved)
            {
                moved--;
            }

            if (moved < 0)
            {
                break;
            }

            codes[moved]++;
            for (var i = moved + 1; i < size; i++)
            {
                codes[i] = codes[i - 1] + 1;
            }
        }

        Assert.True(position == labels.Length, $"The corpus has {labels.Length} labels for the {position} sets of {size} cards.");
    }

    private static void JudgeCardSet(CardSet cards, char clientLabel, CorpusReport report)
    {
        report.CardSets++;
        report.CardSetsByClientLabel[clientLabel] = report.CardSetsByClientLabel.GetValueOrDefault(clientLabel) + 1;
        var label = LabelOf(cards);
        if (label != clientLabel)
        {
            report.Unexpected.Add($"shape of [{cards}]: the client says '{clientLabel}', the rules say '{label}'");
        }
    }

    private static TrialResult JudgeTrial(string line, SecondJudge? second)
    {
        var fields = line.Split(' ');
        Assert.True(fields.Length == 5 && fields[3] is "P" or "H", $"Malformed trial '{line}'.");
        var tableCards = CardsOf(fields[1]);
        var hand = CardsOfByCode(fields[2]);
        var playShown = fields[3] == "P";
        var clientSends = fields[4] == "-" ? [] : fields[4].Split(',').Select(mask => int.Parse(mask, NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToArray();
        var context = $"table [{tableCards}] hand [{CardSet.Of(hand)}]";

        var result = new TrialResult { PlayShown = playShown };
        var table = Combination.Classify(tableCards);
        if (table is null && !tableCards.IsEmpty)
        {
            result.Unexpected.Add($"{context}: the rules do not know the table's cards as a combination");
            return result;
        }

        result.Table = TableKindOf(table);
        var taken = second?.Invoke(tableCards, hand);
        result.JudgedTwice = second is null ? null : taken is not null;
        var subsets = ArrayPool<CardSet>.Shared.Rent(1 << hand.Length);
        try
        {
            subsets[0] = CardSet.Empty;
            var next = 0;
            var onlyTheKnownPairStraightsAreLegal = true;
            for (var mask = 1; mask < 1 << hand.Length; mask++)
            {
                var subset = subsets[mask & (mask - 1)].Union(CardSet.Of(hand[BitOperations.TrailingZeroCount(mask)]));
                subsets[mask] = subset;
                var play = Combination.Classify(subset);
                var legal = play is not null && (table is null || play.Beats(table));
                var sent = next < clientSends.Length && clientSends[next] == mask;
                next += sent ? 1 : 0;
                result.CandidatePlays++;
                if (taken is not null && taken(subset) != legal)
                {
                    result.Unexpected.Add($"{context}: the rules {(legal ? "accept" : "refuse")} [{subset}] and the second judge does not");
                }

                if (legal && sent)
                {
                    result.AgreedPlays[(int)play!.Kind, (int)result.Table]++;
                }

                if (legal)
                {
                    result.LegalPlays++;
                    var known = !sent && IsPairStraightsOfTheSameRanksWonOnTheHighestCard(play!, table);
                    onlyTheKnownPairStraightsAreLegal &= known;
                    if (known)
                    {
                        result.Expect(ExpectedDifference.ClientCannotSendPairStraightsOfTheSameRanks, $"[{subset}] on [{tableCards}]");
                    }
                    else if (!sent)
                    {
                        result.Unexpected.Add($"{context}: the rules accept [{subset}], the client does not let the player send it");
                    }
                }
                else if (sent)
                {
                    if (subset.Count == 1 && result.Table == TableKind.OneTwo)
                    {
                        result.Expect(ExpectedDifference.ClientSendsOneCardThatDoesNotBeatATwo, $"[{subset}] on [{tableCards}], hand [{CardSet.Of(hand)}]");
                    }
                    else
                    {
                        result.Unexpected.Add($"{context}: the client lets the player send [{subset}], the rules refuse it");
                    }
                }
            }

            Assert.True(next == clientSends.Length, $"{context}: the client's plays are not ascending subsets of the hand.");

            // The PLAY button itself.
            var anyLegal = result.LegalPlays > 0;
            if (!playShown && anyLegal)
            {
                if (onlyTheKnownPairStraightsAreLegal)
                {
                    result.Expect(ExpectedDifference.ClientHidesPlayAlthoughPairStraightsOfTheSameRanksWin, context);
                }
                else
                {
                    result.Unexpected.Add($"{context}: the client hides its PLAY button although the rules have a legal play it knows");
                }
            }

            if (playShown && !anyLegal)
            {
                if (ClientOffersThePairsFromTheQueenToTheTwo(result.Table, CardSet.Of(hand)))
                {
                    result.Expect(ExpectedDifference.ClientKeepsPlayForPairsFromTheQueenToTheTwo, context);
                }
                else
                {
                    result.Unexpected.Add($"{context}: the client keeps its PLAY button although the rules have no legal play");
                }
            }
        }
        finally
        {
            ArrayPool<CardSet>.Shared.Return(subsets);
        }

        return result;
    }

    // X2: both are three pair-straights, or both four; the same ranks; the play's highest card wins (it is legal), yet the
    // lower card of its top pair is below the table's top card.
    private static bool IsPairStraightsOfTheSameRanksWonOnTheHighestCard(Combination play, Combination? table) =>
        table is not null
        && play.Kind is CombinationKind.ThreePairStraight or CombinationKind.FourPairStraight
        && play.Kind == table.Kind
        && play.Cards.LowestRank == table.Cards.LowestRank
        && play.Cards.Intersect(CardSet.AllOfRank(play.Top.Rank)).Lowest < table.Top;

    // X3: the tables for which the client's library asks for "four pair-straights" from the whole hand, and a hand with a
    // pair of every rank from the queen to the two.
    private static bool ClientOffersThePairsFromTheQueenToTheTwo(TableKind table, CardSet hand) =>
        table is TableKind.OneTwo or TableKind.PairOfTwos or TableKind.FourOfAKind or TableKind.ThreePairStraight or TableKind.FourPairStraight
        && Enumerable.Range(QueenRank, Card.TwoRank - QueenRank + 1).All(rank => hand.CountOfRank(rank) >= 2);

    private static TableKind TableKindOf(Combination? table) => table switch
    {
        null => TableKind.Nothing,
        { Kind: CombinationKind.SingleCard, Top.IsTwo: true } => TableKind.OneTwo,
        { Kind: CombinationKind.SingleCard } => TableKind.OneCard,
        { Kind: CombinationKind.Pair, Top.IsTwo: true } => TableKind.PairOfTwos,
        { Kind: CombinationKind.Pair } => TableKind.Pair,
        { Kind: CombinationKind.Triple } => TableKind.Triple,
        { Kind: CombinationKind.Straight } => TableKind.Straight,
        { Kind: CombinationKind.FourOfAKind } => TableKind.FourOfAKind,
        { Kind: CombinationKind.ThreePairStraight } => TableKind.ThreePairStraight,
        _ => TableKind.FourPairStraight,
    };

    private static CardSet CardsOf(ReadOnlySpan<char> mask) => CardSet.Of(CardsOfByCode(mask));

    // The cards of a mask (bit i = code i), by ascending code: the order a trial's subsets are numbered in.
    private static Card[] CardsOfByCode(ReadOnlySpan<char> mask)
    {
        var bits = ulong.Parse(mask, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        Assert.True(mask.Length == CardMaskDigits && bits < 1UL << Card.DeckSize, $"'{mask}' is not a set of cards.");
        var cards = new Card[BitOperations.PopCount(bits)];
        for (var i = 0; bits != 0; bits &= bits - 1)
        {
            cards[i++] = new Card(BitOperations.TrailingZeroCount(bits));
        }

        return cards;
    }

    private sealed class TrialResult
    {
        public bool PlayShown { get; init; }

        public TableKind Table { get; set; }

        public long CandidatePlays { get; set; }

        public long LegalPlays { get; set; }

        /// <summary>Null: no second judge was asked. False: it could not set the trial up.</summary>
        public bool? JudgedTwice { get; set; }

        public long[,] AgreedPlays { get; } = new long[Enum.GetValues<CombinationKind>().Length + 1, Enum.GetValues<TableKind>().Length];

        public List<(ExpectedDifference Class, string Case)> Expected { get; } = [];

        public List<string> Unexpected { get; } = [];

        public void Expect(ExpectedDifference difference, string example) => Expected.Add((difference, example));

        public void AddTo(CorpusReport report)
        {
            report.Trials++;
            report.TrialsWithPlayHidden += PlayShown ? 0 : 1;
            report.TrialsByTable[(int)Table]++;
            report.CandidatePlays += CandidatePlays;
            report.LegalPlays += LegalPlays;
            report.TrialsJudgedTwice += JudgedTwice == true ? 1 : 0;
            report.PlaysJudgedTwice += JudgedTwice == true ? CandidatePlays : 0;
            report.TrialsNotJudgedTwice += JudgedTwice == false ? 1 : 0;
            for (var kind = 0; kind < AgreedPlays.GetLength(0); kind++)
            {
                for (var table = 0; table < AgreedPlays.GetLength(1); table++)
                {
                    report.AgreedPlays[kind, table] += AgreedPlays[kind, table];
                }
            }

            foreach (var (difference, _) in Expected)
            {
                report.Expected[difference] = report.Expected.GetValueOrDefault(difference) + 1;
            }

            report.EveryExpected.AddRange(Expected);
            report.Unexpected.AddRange(Unexpected);
        }
    }
}
