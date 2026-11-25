namespace Platform.Infrastructure.Persistence;

/// <summary>
/// Reads SQL scripts embedded from <c>Persistence/Sql/</c>. Hand-written schema lives in plain .sql files so
/// reviewers read SQL, not C# strings; migrations only execute them.
/// </summary>
public static class EmbeddedSql
{
    /// <summary>The line that ends a statement of a script read by <see cref="ReadStatements"/>.</summary>
    public const string StatementEnd = "-- end of statement";

    public static string Read(string fileName)
    {
        var resource = $"Platform.Infrastructure.Persistence.Sql.{fileName}";
        using var stream = typeof(EmbeddedSql).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"Embedded SQL script '{resource}' not found.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>
    /// A script's statements, each to be sent as a command of its own: what runs in no transaction block (CREATE INDEX
    /// CONCURRENTLY) cannot share a command — several statements sent at once run as one implicit transaction. Each statement
    /// ends at a line reading <see cref="StatementEnd"/>; what follows the last such line must be comments or nothing.
    /// </summary>
    /// <exception cref="InvalidOperationException">The script has no statement, or SQL after its last end.</exception>
    public static IReadOnlyList<string> ReadStatements(string fileName)
    {
        var statements = new List<string>();
        var current = new List<string>();
        foreach (var line in Read(fileName).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            if (line.Trim() == StatementEnd)
            {
                statements.Add(string.Join('\n', current).Trim());
                current.Clear();
            }
            else
            {
                current.Add(line);
            }
        }

        if (current.Any(line => line.Trim().Length > 0 && !line.TrimStart().StartsWith("--", StringComparison.Ordinal)))
        {
            throw new InvalidOperationException($"Embedded SQL script '{fileName}' has SQL after its last '{StatementEnd}'.");
        }

        return statements.Count > 0
            ? statements
            : throw new InvalidOperationException($"Embedded SQL script '{fileName}' has no '{StatementEnd}'.");
    }
}
