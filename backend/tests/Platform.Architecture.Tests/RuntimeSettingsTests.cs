using System.Xml.Linq;

namespace Platform.Architecture.Tests;

/// <summary>
/// The collectors the 20,000-socket runs of P4.5 chose (docs/THIET-KE-P4.md §12.2): moving one back is a measured decision,
/// never a tidy-up. The running host reports what it got in its metrics line (gc.heaps), and each load run's summary shows it.
/// </summary>
public sealed class RuntimeSettingsTests
{
    [Fact]
    public void The_game_host_collects_on_four_server_heaps_without_DATAS()
    {
        var project = Load("src/Platform.GameHost/Platform.GameHost.csproj");

        Assert.Equal("true", Property(project, "ServerGarbageCollection"));
        Assert.Equal("0", Property(project, "GarbageCollectionAdaptationMode"));
        Assert.Equal("4", RuntimeOption(project, "System.GC.HeapCount"));
    }

    [Fact]
    public void The_load_generator_collects_on_server_heaps_without_DATAS()
    {
        var project = Load("src/Platform.LoadGen/Platform.LoadGen.csproj");

        Assert.Equal("true", Property(project, "ServerGarbageCollection"));
        Assert.Equal("0", Property(project, "GarbageCollectionAdaptationMode"));
    }

    private static XDocument Load(string pathRelativeToBackend) => XDocument.Load(Path.Combine(RepositoryLayout.BackendRoot, pathRelativeToBackend));

    private static string? Property(XDocument project, string name) => project.Descendants(name).SingleOrDefault()?.Value;

    private static string? RuntimeOption(XDocument project, string name) =>
        (string?)project.Descendants("RuntimeHostConfigurationOption").SingleOrDefault(o => (string?)o.Attribute("Include") == name)?.Attribute("Value");
}
