namespace Platform.Architecture.Tests;

/// <summary>
/// The round in play leaves its table, every hand of it, for ONE place: the admin's live view (IRecordedRound; the owner,
/// 2026-11-03, "hiện cả bài úp"; docs/THIET-KE-ADMIN-GAME-BAI.md §7). The record so far is asked of the table on its own lane,
/// answered as a TableLiveRecord, handed by the host to its live writer, and written by that writer into the store for the
/// admin — never into a frame, a log line or a socket. Read from the sources: who may name each link of that path.
/// </summary>
public sealed class LiveRecordTests
{
    private static readonly string[] Games = ["TienLen", "SamLoc", "Phom", "Lieng", "Poker", "XiTo", "MauBinh", "Catte", "CaoRua"];

    private static readonly Lazy<IReadOnlyDictionary<string, string>> Sources = new(() =>
        Directory.EnumerateFiles(Path.Combine(RepositoryLayout.BackendRoot, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToDictionary(RepositoryLayout.Relative, File.ReadAllText));

    [Fact]
    public void Every_card_games_round_writes_its_record_so_far()
    {
        foreach (var game in Games)
        {
            var round = Sources.Value[$"backend/src/Platform.GameHost/Games/{game}/{game}Round.cs"];
            Assert.Matches($@"\binternal\s+sealed\s+class\s+{game}Round\s*:[^{{]*\bIRecordedRound\b", round);
            Assert.Contains("public RoundRecord RecordSoFar() =>", round, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Only_the_tables_own_lane_asks_a_round_for_its_record_so_far()
    {
        // Callers, not the games' own definitions nor the seam that declares it.
        var callers = Sources.Value
            .Where(file => file.Value.Contains("RecordSoFar()", StringComparison.Ordinal)
                && !file.Key.StartsWith("backend/src/Platform.GameHost/Games/", StringComparison.Ordinal)
                && file.Key != "backend/src/Platform.GameHost/Tables/Abstractions/RecordedRound.cs")
            .Select(file => file.Key)
            .ToList();
        Assert.Equal(["backend/src/Platform.GameHost/Tables/TableActor.Live.cs"], callers);

        // And in the games' folders, only each round's own definition names it.
        foreach (var game in Games)
        {
            var others = Sources.Value
                .Where(file => file.Key.StartsWith($"backend/src/Platform.GameHost/Games/{game}/", StringComparison.Ordinal)
                    && file.Key != $"backend/src/Platform.GameHost/Games/{game}/{game}Round.cs"
                    && file.Value.Contains("RecordSoFar", StringComparison.Ordinal))
                .Select(file => file.Key)
                .ToList();
            Assert.Empty(others);
        }
    }

    [Fact]
    public void The_record_so_far_goes_from_the_table_to_the_live_writer_and_to_the_store_alone()
    {
        // Who names the answer: the message that carries it, the lane that answers it, the directory and host that pass it on
        // — nothing that tells a seat, logs or speaks to a socket (the live writer takes it as it comes, below).
        var named = Sources.Value
            .Where(file => file.Value.Contains("TableLiveRecord", StringComparison.Ordinal))
            .Select(file => file.Key)
            .Order(StringComparer.Ordinal)
            .ToList();
        Assert.Equal(
            [
                "backend/src/Platform.GameHost/Tables/TableActor.Live.cs",
                "backend/src/Platform.GameHost/Tables/TableDirectory.cs",
                "backend/src/Platform.GameHost/Tables/TableHost.cs",
                "backend/src/Platform.GameHost/Tables/TableMessages.cs",
            ],
            named);

        // The host's RecordAsync is called by the live writer alone, which hands each record to the store's WriteAsync.
        var callers = Sources.Value
            .Where(file => file.Value.Contains("host.RecordAsync(", StringComparison.Ordinal) || file.Value.Contains(".RecordAsync(tableId", StringComparison.Ordinal))
            .Select(file => file.Key)
            .Order(StringComparer.Ordinal)
            .ToList();
        Assert.Equal(["backend/src/Platform.GameHost/Games/TableLiveWriter.cs", "backend/src/Platform.GameHost/Tables/TableHost.cs"], callers);
        Assert.Contains("store.WriteAsync(tableId, live.RoundId, live.Record.Format, live.Record.Bytes", Sources.Value["backend/src/Platform.GameHost/Games/TableLiveWriter.cs"], StringComparison.Ordinal);
    }
}
