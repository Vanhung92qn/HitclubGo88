using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Platform.GameHost.Games.BauCua;
using Platform.GameHost.Games.BauCua.Classic;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// Production as the game host reads it: Bầu Cua's virtual tables switched on by the compose file (deploy/compose.yml), and games
/// 16's and 12's shares of the crowd's names in the bot settings' seed (V441, <see cref="SeedBotSettings"/>), as the owner chose them
/// (docs/THIET-KE-BAU-CUA.md §4.11, §12) — a wrong value there shows on production only.
/// </summary>
public sealed partial class BauCuaLocThuComposeTests
{
    [Fact]
    public void Productions_compose_turns_the_table_on_with_game_16s_names_as_the_owner_chose()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(ComposeSettings()).Build();

        var bots = BauCuaBotOptions.FromConfiguration(configuration);
        var uses = CrowdComposeTests.ProductionUses();

        Assert.True(bots.Enabled);
        Assert.Equal(25_000, uses.Reserve);
        var use = Assert.IsType<CrowdUse>(uses.Of(16));
        Assert.Equal(new CrowdPlace(14, 14), use.Seats);
        Assert.Equal(new CrowdPlace(90, 6.4), use.Guests);
        Assert.Equal(20, use.Racers);
    }

    [Fact]
    public void Productions_compose_turns_the_classic_table_on_with_game_12s_names_as_loc_thus_and_no_racers()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(ComposeSettings()).Build();

        var bots = BauCuaBotOptions.FromConfiguration(configuration, BauCuaClassicOptions.BotsSection);
        var use = Assert.IsType<CrowdUse>(CrowdComposeTests.ProductionUses().Of(12));
        var knobs = Assert.IsType<BotGameSettings>(SeedBotSettings.Version1.Of(12));

        Assert.True(bots.Enabled);
        // The classic game has no Vinh danh: no virtual top, no top switch in its settings.
        Assert.False(bots.VirtualTopEnabled);
        Assert.Null(knobs.TopOn);
        // Its guests talk, as game 16's: the settings' switch (the admin page's), no longer a compose line.
        Assert.True(knobs.ChatOn);
        Assert.Equal(new CrowdPlace(14, 14), use.Seats);
        Assert.Equal(new CrowdPlace(90, 6.4), use.Guests);
        Assert.Equal(0, use.Racers);
    }

    /// <summary>The literal lines of the services' environment for Bầu Cua's tables' switches, as configuration keys.</summary>
    private static Dictionary<string, string?> ComposeSettings()
    {
        var settings = new Dictionary<string, string?>();
        foreach (var line in File.ReadAllLines(Path.Combine(RepositoryRoot(), "deploy", "compose.yml")))
        {
            if (Setting().Match(line) is { Success: true } match)
            {
                settings[match.Groups["key"].Value.Replace("__", ":", StringComparison.Ordinal)] = match.Groups["value"].Value;
            }
        }

        return settings;
    }

    [GeneratedRegex("""^\s+(?<key>BauCua__Bots__Enabled|BauCua__Classic__Bots__Enabled):\s+"(?<value>[^"$]*)"\s*$""")]
    private static partial Regex Setting();

    // The repository from the test binary (CLAUDE.md beside backend/), on a workstation and in the CI container alike.
    private static string RepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "CLAUDE.md")) && Directory.Exists(Path.Combine(dir.FullName, "backend")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException($"Repository root (CLAUDE.md + backend/) not found above {AppContext.BaseDirectory}.");
    }
}
