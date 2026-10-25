namespace Platform.Architecture.Tests;

/// <summary>Locates the repository from the test binary, both on a workstation and in the CI container.</summary>
internal static class RepositoryLayout
{
    public static string RepositoryRoot { get; } = FindRoot();

    public static string BackendRoot => Path.Combine(RepositoryRoot, "backend");

    public static string Relative(string fullPath) =>
        Path.GetRelativePath(RepositoryRoot, fullPath).Replace('\\', '/');

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "CLAUDE.md"))
                && Directory.Exists(Path.Combine(dir.FullName, "backend")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException(
            $"Repository root (CLAUDE.md + backend/) not found above {AppContext.BaseDirectory}.");
    }
}
