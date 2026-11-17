using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.XocDia.TuLinh;
using Platform.Infrastructure.Games.XocDia;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// Production as the game host reads it: Xóc Đĩa's virtual table switched on by the compose file (deploy/compose.yml), its chat and its top
/// on and game 14's share of the crowd's names in the bot settings' seed (V441, <see cref="SeedBotSettings"/>) as the rooms are shaped
/// (<see cref="XocDiaTuLinhVirtualShape"/>) — the seat names every room's eight seats are kept full with, the standing guests, twenty racers
/// a room — a value out of step there shows on production only.
/// </summary>
public sealed partial class XocDiaTuLinhComposeTests
{
    [Fact]
    public void Productions_compose_turns_the_table_its_chat_and_its_top_on_with_game_14s_names_as_the_rooms_are_shaped()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(ComposeSettings()).Build();
        var uses = CrowdComposeTests.ProductionUses();
        var knobs = Assert.IsType<BotGameSettings>(SeedBotSettings.Version1.Of(14));

        // The master switch in compose; the chat and the top the settings' (the admin page's), no longer compose lines.
        Assert.True(configuration.GetValue<bool>(XocDiaTuLinhHosting.VirtualEnabledKey));
        Assert.True(knobs.Visible);
        Assert.True(knobs.ChatOn);
        Assert.True(knobs.TopOn);
        var use = Assert.IsType<CrowdUse>(uses.Of(14));
        Assert.Equal(new CrowdPlace(XocDiaTuLinhVirtualShape.SeatNames, 5), use.Seats);
        Assert.Equal(new CrowdPlace(XocDiaTuLinhOptions.AllRooms.Sum(XocDiaTuLinhGuests.StandingAtPeak), 4), use.Guests);
        Assert.Equal(XocDiaTuLinhVirtualTop.RacerNames, use.Racers);
        Assert.True(new XocDiaTuLinhVirtualTable(XocDiaTuLinhOptions.Production, true, uses, XocDiaTuLinhGuestsTests.Calendar).Enabled);
        Assert.True(new XocDiaTuLinhVirtualTop(null!, null!, uses, XocDiaTuLinhGuestsTests.Calendar, enabled: true).Enabled);
    }

    /// <summary>The literal lines of the services' environment for Xóc Đĩa's table switch, as configuration keys.</summary>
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

    [GeneratedRegex("""^\s+(?<key>XocDia__Virtual__\w+):\s+"(?<value>[^"$]*)"\s*$""")]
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
