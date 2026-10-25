namespace Platform.Infrastructure.Persistence;

/// <summary>
/// Reads SQL scripts embedded from <c>Persistence/Sql/</c>. Hand-written schema lives in plain .sql files so
/// reviewers read SQL, not C# strings; migrations only execute them.
/// </summary>
public static class EmbeddedSql
{
    public static string Read(string fileName)
    {
        var resource = $"Platform.Infrastructure.Persistence.Sql.{fileName}";
        using var stream = typeof(EmbeddedSql).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"Embedded SQL script '{resource}' not found.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
