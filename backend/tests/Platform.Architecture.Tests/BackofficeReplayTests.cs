namespace Platform.Architecture.Tests;

/// <summary>
/// The ONE file outside the games that reads every card of a round: the admin's round history (docs/THIET-KE-ADMIN-GAME-BAI.md,
/// step 3) reads a SETTLED round's record — game.card_round.record, written when the round is over — with each game's own
/// transcript type, for the owner's backoffice page. The owner chose to see every card there, the folded ones too (2026-11-03,
/// "Hiện cả bài úp"; a sandbox of virtual coins, docs/TINH-NANG-CHO-PHEP.md). Each card game's guard
/// ("…named in the rules and in the round's own file and nowhere else") lets this path through by name and nothing else; these
/// tests keep the exception that narrow: the file lives in the admin host — never a host a player's socket reaches — and only
/// the admin's own endpoint calls it.
/// </summary>
public sealed class BackofficeReplayTests
{
    /// <summary>The file each card game's guard lets through, by its exact path.</summary>
    internal const string File = "backend/src/Platform.Admin/CardReplays.cs";

    private const string Endpoints = "backend/src/Platform.Admin/AdminCardTableEndpoints.cs";

    private static readonly Lazy<IReadOnlyDictionary<string, string>> Sources = new(() =>
        Directory.EnumerateFiles(Path.Combine(RepositoryLayout.BackendRoot, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToDictionary(RepositoryLayout.Relative, path => System.IO.File.ReadAllText(path)));

    [Fact]
    public void The_reader_is_in_the_admin_host_and_reads_every_card_game()
    {
        // Not a stale exception: the file is there, and it is what the guards let through — the nine games' transcripts.
        Assert.True(Sources.Value.TryGetValue(File, out var reader), $"{File} is gone: drop its exception from the card games' guards.");
        foreach (var transcript in new[] { "TienLen.RoundTranscript", "SamLoc.SamLocRoundTranscript", "MauBinh.RoundTranscript", "Lieng.LiengRoundTranscript", "Phom.RoundTranscript", "Poker.PokerRoundTranscript", "XiTo.XiToRoundTranscript", "Catte.RoundTranscript", "CaoRua.RoundTranscript" })
        {
            Assert.Contains(transcript, reader, StringComparison.Ordinal);
        }

        // The admin host is the backoffice: no other host references it (DependencyRulesTests.Hosts_never_reference_each_other).
        Assert.StartsWith("backend/src/Platform.Admin/", File, StringComparison.Ordinal);
    }

    [Fact]
    public void Only_the_admins_endpoint_calls_the_reader()
    {
        var callers = Sources.Value
            .Where(file => file.Key != File && file.Value.Contains("CardReplays.", StringComparison.Ordinal))
            .Select(file => file.Key)
            .ToList();
        Assert.Equal([Endpoints], callers);
    }
}
