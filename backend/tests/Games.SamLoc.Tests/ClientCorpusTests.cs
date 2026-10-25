namespace Games.SamLoc.Tests;

/// <summary>
/// The rules against the CLIENT's own rule code. The client greys the cards it thinks cannot be played and hides its
/// PLAY button when it finds no answer: a server rule one branch off means a player who cannot press, and no error
/// anywhere. tools/sam-diff runs the client's shipped code headless and writes its verdicts into a corpus; here every
/// case of a corpus is judged by the rules.
/// <para>
/// CI has neither the client repository nor Node, so a corpus is frozen in <c>TestData/client-verdicts.txt</c>. A run of
/// the machine (<c>node tools/sam-diff/sam-diff.mjs run --client …</c>) points <c>SAM_DIFF_CORPUS</c> at a much larger
/// one, fresh from the client at hand, and this same test judges it too.
/// </para>
/// </summary>
public sealed class ClientCorpusTests
{
    /// <summary>
    /// The client code the frozen corpus was made from: the two rule modules of the shipped bundle
    /// <c>build/web-mobile/assets/base/index.20006.js</c> (2026-10-26). A corpus frozen from other code changes these
    /// lines — on purpose: re-baselining is a decision somebody reads in a diff, never a side effect.
    /// </summary>
    private const string FrozenCardModuleSha256 = "a65347c21855090d8d875783b9f970a1df7c814f6a3c5028b1df85c566bc48f5";
    private const string FrozenRuleModuleSha256 = "e2a5e137e79cbed5292c3f6233a1b9d94b27702d8df112c2e44f5a068d1e2f18";

    private const string CorpusVariable = "SAM_DIFF_CORPUS";
    private const string ReportVariable = "SAM_DIFF_REPORT";

    /// <summary>Beside the report, every difference the run met — expected or not — one to a line.</summary>
    private const string DifferencesExtension = ".differences.txt";

    /// <summary>Every set of one to four cards: 52 + 1,326 + 22,100 + 270,725.</summary>
    private const long SetsOfOneToFourCards = 294_203;

    private const long FrozenTrials = 6_000;

    private static readonly string FrozenCorpus = Path.Combine(AppContext.BaseDirectory, "TestData", "client-verdicts.txt");

    // Judged once for both tests.
    private static readonly Lazy<CorpusReport> Frozen = new(() => ClientCorpus.Judge(FrozenCorpus));

    /// <summary>
    /// What may be played on what — the beat table once more, as the cells of the report in which both sides must have
    /// accepted plays. A cell outside this list with a play in it, or a cell of this list without any, fails.
    /// </summary>
    private static readonly (CombinationKind Play, TableKind Table)[] PlayableCells =
    [
        (CombinationKind.SingleCard, TableKind.Nothing), (CombinationKind.SingleCard, TableKind.OneCard),
        (CombinationKind.Pair, TableKind.Nothing), (CombinationKind.Pair, TableKind.Pair),
        (CombinationKind.Triple, TableKind.Nothing), (CombinationKind.Triple, TableKind.Triple),
        (CombinationKind.Straight, TableKind.Nothing), (CombinationKind.Straight, TableKind.Straight),
        (CombinationKind.FourOfAKind, TableKind.Nothing), (CombinationKind.FourOfAKind, TableKind.OneTwo), (CombinationKind.FourOfAKind, TableKind.FourOfAKind),
        (CombinationKind.TwoFoursOfAKind, TableKind.PairOfTwos),
    ];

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
    public void The_rules_judge_every_case_as_the_client_does_except_in_the_expected_differences(string corpus)
    {
        var report = corpus == FrozenCorpus ? Frozen.Value : ClientCorpus.Judge(corpus);
        if (corpus != FrozenCorpus && Environment.GetEnvironmentVariable(ReportVariable) is { Length: > 0 } reportPath)
        {
            File.WriteAllText(reportPath, report.ToString());
            File.WriteAllLines(
                Path.ChangeExtension(reportPath, DifferencesExtension),
                [.. report.Unexpected.Select(d => $"UNEXPECTED: {d}"), .. report.EveryExpected.Select(d => $"{d.Class}: {d.Case}")]);
        }

        // No difference outside the expected ones.
        var described = report.Describe(CorpusReport.UnexpectedQuoted);
        Assert.True(report.Unexpected.Count == 0, described);

        // A check that found nothing must prove what it looked at: every shape among the card sets, every kind of table
        // among the trials, plays accepted by both sides in every cell of the beat table and in no other, and each
        // expected difference actually met — a class never seen would mean the client changed, or the corpus stopped
        // reaching it.
        Assert.True(report.CardSets >= SetsOfOneToFourCards + report.CardSetLines && report.CardSetLines > 20_000, described);
        Assert.Equal("-1234DS", string.Concat(report.CardSetsByClientLabel.Where(l => l.Value > 0).Select(l => l.Key).Order()));
        Assert.True(report.Trials >= FrozenTrials && report.TrialsWithPlayHidden > 0, described);
        Assert.All(Enum.GetValues<TableKind>(), table => Assert.True(report.TrialsByTable[(int)table] > 0, $"no trial with {table} on the table"));
        foreach (var play in Enum.GetValues<CombinationKind>())
        {
            foreach (var table in Enum.GetValues<TableKind>())
            {
                var agreed = report.AgreedPlays[(int)play, (int)table];
                Assert.True(
                    PlayableCells.Contains((play, table)) ? agreed > 0 : agreed == 0,
                    $"{play} on {table}: {agreed} plays accepted by both sides\n{described}");
            }
        }

        Assert.All(Enum.GetValues<ExpectedDifference>(), difference =>
            Assert.True(report.Expected.GetValueOrDefault(difference) > 0, $"{difference} was never met\n{described}"));
    }

    [Fact]
    public void The_frozen_corpus_is_the_one_made_from_the_pinned_client_code()
    {
        var report = Frozen.Value;

        Assert.Equal("seed=20261026 size=frozen trials=6000", report.Parameters);
        Assert.Equal(FrozenCardModuleSha256, report.ModuleSha256["MauBinh_CardLib.ts"]);
        Assert.Equal(FrozenRuleModuleSha256, report.ModuleSha256["Sam_CardLib.ts"]);
        Assert.Equal(FrozenTrials, report.Trials);
    }
}
