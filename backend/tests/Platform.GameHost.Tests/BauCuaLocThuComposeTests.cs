using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Platform.GameHost.Games.BauCua;
using Platform.GameHost.Games.BauCua.Classic;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// Production's compose as the game host reads it (deploy/compose.yml): Bầu Cua's virtual tables and games 16's and 12's shares
/// of the crowd's names load, as the owner chose them (docs/THIET-KE-BAU-CUA.md §4.11, §12) — a wrong line there stops the host
/// at start on production, not in any other test.
/// </summary>
public sealed partial class BauCuaLocThuComposeTests
{
    [Fact]
    public void Productions_compose_turns_the_table_on_with_game_16s_names_as_the_owner_chose()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(ComposeSettings()).Build();

        var bots = BauCuaBotOptions.FromConfiguration(configuration);
        var uses = CrowdUses.From(configuration);

        Assert.True(bots.Enabled);
        Assert.Equal(15_000, uses.Reserve);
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
        var use = Assert.IsType<CrowdUse>(CrowdUses.From(configuration).Of(12));

        Assert.True(bots.Enabled);
        // The classic game has no Vinh danh: no switch for a virtual top.
        Assert.False(bots.VirtualTopEnabled);
        // Its guests talk unless the operator says otherwise, as game 16's (the line is read with its default by compose).
        Assert.Contains(
            "    BauCua__Classic__Bots__ChatEnabled: \"${BAUCUA_CLASSIC_BOTS_CHAT_ENABLED:-true}\"",
            File.ReadAllLines(Path.Combine(RepositoryRoot(), "deploy", "compose.yml")));
        Assert.Equal(new CrowdPlace(14, 14), use.Seats);
        Assert.Equal(new CrowdPlace(90, 6.4), use.Guests);
        Assert.Equal(0, use.Racers);
    }

    /// <summary>The literal lines of the services' environment for the crowd's names and Bầu Cua's table, as configuration keys.</summary>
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

    [GeneratedRegex("""^\s+(?<key>Crowd__\w+|BauCua__Bots__Enabled|BauCua__Classic__Bots__Enabled):\s+"(?<value>[^"$]*)"\s*$""")]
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
