using System.Text.RegularExpressions;
using Platform.GameHost.Games.XocDia.Classic;
using Platform.Infrastructure.Games.Sicbo;
using Platform.Protocol.XocDia.Classic;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// The crowd names' split production's game hosts run with: the bot settings' seed (V441, <see cref="SeedBotSettings"/>) — the compose
/// file's <c>Crowd__</c> lines until the deploy that brought the settings, which took them out (docs/THIET-KE-QUAN-LY-BOT.md §5). Every
/// game's places together must still hold: places taking more than the whole crowd, a stay longer than a stint … the settings refuse.
/// </summary>
public sealed class CrowdComposeTests
{
    [Fact]
    public void Productions_crowd_lines_hold_together_as_a_host_reads_them()
    {
        var uses = ProductionUses();

        // The real count of crowd names, and Sicbo's racers, seats and guests. Raised 15,000 -> 25,000 (2026-11-17) for headroom as the
        // C5 live games add their seats and guests (the sum below stays well under 0.5 as they do).
        Assert.Equal(25_000, uses.Reserve);
        var sicbo = uses.Of(SicboRoundStore.GameId);
        Assert.NotNull(sicbo);
        Assert.Equal(20, sicbo.Racers);
        Assert.True(sicbo.Seats.Size >= 7 && sicbo.Guests.Size > 0, "Sicbo takes seat candidates for its seven seats and standing guests");
        // Every game's places together within the crowd, with room to spare — and every rule the admin page's saves are held to.
        Assert.InRange(uses.Uses.Sum(use => uses.Share(use, CrowdUseKind.Seats) + uses.Share(use, CrowdUseKind.Guests)), 0, 0.5);
        Assert.Empty(SeedBotSettings.Version1.Problems());
    }

    /// <summary>
    /// Every virtual top the seed switches on has its racers named: a top races only the names the bot layer gives its game
    /// (CrowdRace; with no racers, none), so a top on with no racers would silently empty its board (server-2d, 2026-10-17) — and a game
    /// that races names has a top to show them in.
    /// </summary>
    [Fact]
    public void Every_virtual_top_production_switches_on_has_its_racers_named()
    {
        var games = SeedBotSettings.Version1.Games.Values;
        var on = games.Where(game => game.TopOn == true).ToList();

        Assert.Equal(23, on.Count);
        Assert.All(on, game => Assert.True(game.Racers > 0, $"game {game.GameId}'s top is on and names no racers"));
        Assert.All(games.Where(game => game.Racers > 0), game => Assert.True(game.TopOn is not null, $"game {game.GameId} races names and has no top"));
    }

    /// <summary>
    /// The classic Xóc Đĩa's virtual table (2026-10-17) has its crowd names exactly when production switches it on (the compose file's
    /// master switch): on with none, it would show nobody; off with some, it would hold names nobody shows.
    /// </summary>
    [Fact]
    public void The_classic_xoc_dias_virtual_table_has_its_crowd_names_exactly_when_it_is_on()
    {
        var uses = ProductionUses();
        var on = Environment().Any(line => line.Key == XocDiaClassicHosting.VirtualEnabledKey && string.Equals(line.Value, "true", StringComparison.OrdinalIgnoreCase));
        var named = uses.Of(XocDiaClassicWire.GameId) is { } use && (use.Seats.Size > 0 || use.Guests.Size > 0);
        Assert.True(on == named, $"{XocDiaClassicHosting.VirtualEnabledKey} on: {on}; game 9's names in the seed: {named}");
    }

    // Production's crowd split: the bot settings' seed, as a host reads it.
    internal static CrowdUses ProductionUses() => SeedBotSettings.Uses;

    // The compose file's environment lines of the games (Area__Key: "value"), each key as configuration reads it (Area:Key).
    private static List<(string Key, string Value)> Environment() =>
        [.. File.ReadLines(Path.Combine(RepositoryRoot(), "deploy", "compose.yml"))
            .Select(line => line.Trim())
            .Where(line => Regex.IsMatch(line, @"^(Crowd|Sicbo|BauCua|XocDia|RongHo|Baccarat|Roulette|LoDe|Aviator|Xeng|Keno|SunRong|Qilin|XiDach|TaiXiuLive|TaiXiuC5Jackpot)__\w+:"))
            .Select(line => line.Split(':', 2))
            .Select(pair => (pair[0].Replace("__", ":", StringComparison.Ordinal), pair[1].Trim().Trim('"')))];

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "backend", "src")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("The repository's root was not found.");
    }
}
