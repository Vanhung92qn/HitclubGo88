namespace Platform.Architecture.Tests;

/// <summary>SQL shapes that once cost dearly and must not come back anywhere in the backend's sources.</summary>
public sealed class SqlPatternTests
{
    [Fact]
    public void No_account_lookup_compares_the_owner_with_is_not_distinct_from()
    {
        // PostgreSQL cannot use "owner_id IS NOT DISTINCT FROM $2" as an index condition: every lookup read all accounts of
        // the kind, twice per sign-up and twice per lobby login (review round 2). Build the predicate by nullness.
        var offenders = Directory.EnumerateFiles(Path.Combine(RepositoryLayout.BackendRoot, "src"), "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".sql", StringComparison.Ordinal))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(f => File.ReadLines(f)
                .Select(line => line.Trim())
                .Any(line => !line.StartsWith("//", StringComparison.Ordinal) && !line.StartsWith("--", StringComparison.Ordinal)
                             && line.Contains("owner_id IS NOT DISTINCT FROM", StringComparison.OrdinalIgnoreCase)))
            .Select(RepositoryLayout.Relative)
            .ToList();

        Assert.Empty(offenders);
    }
}
