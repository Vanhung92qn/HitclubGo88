using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Platform.GameHost.Games.BauCua;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Sicbo;
using Platform.GameHost.Games.XocDia.Classic;
using Platform.GameHost.Games.XocDia.TuLinh;
using Platform.Infrastructure.Games.Sicbo;
using Platform.Protocol.BauCua.LocThu;
using Platform.Protocol.XocDia.Classic;
using Platform.Protocol.XocDia.TuLinh;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// The crowd names' split as production's compose file sets it, every game's <c>Crowd__</c> lines together (server-b6,
/// 2026-10-16: each game ships its own lines — Sicbo's, Bầu Cua's, Xóc Đĩa's — and together they must still hold).
/// <see cref="CrowdUses.From"/> reads them as a host does at startup: places taking more than the whole crowd, a stay longer
/// than a stint, a key nobody reads … would kill every game host.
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
        // Every game's places together within the crowd, with room to spare.
        Assert.InRange(uses.Uses.Sum(use => uses.Share(use, CrowdUseKind.Seats) + uses.Share(use, CrowdUseKind.Guests)), 0, 0.5);
    }

    /// <summary>
    /// Every virtual top production can switch on has its racers named: a top races only the names the bot layer gives its game
    /// (CrowdRace; without a <c>Crowd__Uses__&lt;gid&gt;__Racers</c> line, none), so a switch on with the line gone would
    /// silently empty its board (server-2d, 2026-10-17). A switch is on when it says true, or defaults to true from .env.
    /// </summary>
    [Fact]
    public void Every_virtual_top_production_switches_on_has_its_racers_named()
    {
        var uses = ProductionUses();
        var switches = Environment()
            .Where(line => line.Key is SicboBotOptions.VirtualTopEnabledKey or BauCuaBotOptions.VirtualTopEnabledKey or XocDiaTuLinhHosting.VirtualTopEnabledKey
                or Platform.GameHost.Games.RongHo.RongHoBotOptions.VirtualTopEnabledKey or Platform.GameHost.Games.Baccarat.BaccaratBotOptions.VirtualTopEnabledKey or Platform.GameHost.Games.Roulette.RouletteBotOptions.VirtualTopEnabledKey
                or Platform.GameHost.Games.LoDe.SieuToc.LoDeSieuTocBotOptions.VirtualTopEnabledKey
                or Platform.GameHost.Games.Aviator.AviatorBotOptions.VirtualTopEnabledKey
                or Platform.GameHost.Games.Xeng.XengBotOptions.VirtualTopEnabledKey
                or Platform.GameHost.Games.Keno.KenoBotOptions.VirtualTopEnabledKey
                or Platform.GameHost.Games.SunRong.SunRongBotOptions.VirtualTopEnabledKey
                or Platform.GameHost.Games.Qilin.QilinBotOptions.VirtualTopEnabledKey
                or Platform.GameHost.Games.XiDach.XiDachBotOptions.VirtualTopEnabledKey
                or Platform.GameHost.Games.TaiXiu.Live.TaiXiuLiveBotOptions.VirtualTopEnabledKey
                or Platform.GameHost.Games.XocDia.Live.XocDiaLiveBotOptions.VirtualTopEnabledKey
                or Platform.GameHost.Games.BauCua.Live.BauCuaLiveBotOptions.VirtualTopEnabledKey
                or Platform.GameHost.Games.Baccarat.Live.BaccaratLiveBotOptions.VirtualTopEnabledKey
                or Platform.GameHost.Games.TaiXiu.C5Jackpot.TaiXiuC5JackpotBotOptions.VirtualTopEnabledKey)
            .ToList();

        Assert.Equal(18, switches.Count);
        foreach (var (key, value) in switches)
        {
            var on = string.Equals(Regex.Match(value, @"^\$\{\w+:-(?<default>.*)\}$") is { Success: true } fromEnv ? fromEnv.Groups["default"].Value : value, "true", StringComparison.OrdinalIgnoreCase);
            var gameId = key switch
            {
                SicboBotOptions.VirtualTopEnabledKey => SicboRoundStore.GameId,
                BauCuaBotOptions.VirtualTopEnabledKey => BauCuaLocThuWire.GameId,
                Platform.GameHost.Games.RongHo.RongHoBotOptions.VirtualTopEnabledKey => Platform.Protocol.RongHo.RongHoWire.GameId,
                Platform.GameHost.Games.Baccarat.BaccaratBotOptions.VirtualTopEnabledKey => Platform.GameHost.Games.Baccarat.BaccaratOptions.KimTai.GameId,
                Platform.GameHost.Games.Roulette.RouletteBotOptions.VirtualTopEnabledKey => Platform.GameHost.Games.Roulette.RouletteOptions.ThreeD.GameId,
                Platform.GameHost.Games.LoDe.SieuToc.LoDeSieuTocBotOptions.VirtualTopEnabledKey => Platform.GameHost.Games.LoDe.SieuToc.LoDeSieuTocOptions.GameId,
                Platform.GameHost.Games.Aviator.AviatorBotOptions.VirtualTopEnabledKey => Platform.GameHost.Games.Aviator.AviatorGame.GameId,
                Platform.GameHost.Games.Xeng.XengBotOptions.VirtualTopEnabledKey => Platform.GameHost.Games.Xeng.XengOptions.TaiXiu.GameId,
                Platform.GameHost.Games.Keno.KenoBotOptions.VirtualTopEnabledKey => Platform.GameHost.Games.Keno.KenoOptions.Approved.GameId,
                Platform.GameHost.Games.SunRong.SunRongBotOptions.VirtualTopEnabledKey => Platform.GameHost.Games.SunRong.SunRongGame.GameId,
                Platform.GameHost.Games.Qilin.QilinBotOptions.VirtualTopEnabledKey => Platform.GameHost.Games.Qilin.QilinGame.GameId,
                Platform.GameHost.Games.XiDach.XiDachBotOptions.VirtualTopEnabledKey => Platform.GameHost.Games.XiDach.XiDachHosting.GameId,
                Platform.GameHost.Games.TaiXiu.Live.TaiXiuLiveBotOptions.VirtualTopEnabledKey => Platform.GameHost.Games.TaiXiu.Live.TaiXiuLiveNarrator.GameId,
                Platform.GameHost.Games.XocDia.Live.XocDiaLiveBotOptions.VirtualTopEnabledKey => global::Games.XocDia.Live.XocDiaLiveRules.LiveGameId,
                Platform.GameHost.Games.BauCua.Live.BauCuaLiveBotOptions.VirtualTopEnabledKey => global::Games.BauCua.Live.BauCuaLiveRules.Id,
                Platform.GameHost.Games.Baccarat.Live.BaccaratLiveBotOptions.VirtualTopEnabledKey => global::Games.Baccarat.Live.BaccaratLiveRules.Id,
                Platform.GameHost.Games.TaiXiu.C5Jackpot.TaiXiuC5JackpotBotOptions.VirtualTopEnabledKey => global::Games.TaiXiu.C5Jackpot.TaiXiuC5JackpotRules.Gid,
                _ => XocDiaTuLinhWire.GameId,
            };
            Assert.True(!on || uses.Of(gameId) is { Racers: > 0 }, $"{key} is on and game {gameId} names no racers");
        }
    }

    /// <summary>
    /// The classic Xóc Đĩa's virtual table (2026-10-17) has its crowd names exactly when production switches it on: off, no
    /// <c>Crowd__Uses__9</c> line at all — the places are ordered by the games the uses name, so its lines alone would move every
    /// later game's names once (CrowdUses, CrowdNames) — and on, seats or guests for game 9: on with none, it would show nobody.
    /// </summary>
    [Fact]
    public void The_classic_xoc_dias_virtual_table_has_its_crowd_names_exactly_when_it_is_on()
    {
        var uses = ProductionUses();
        var on = Environment().Any(line => line.Key == XocDiaClassicHosting.VirtualEnabledKey && string.Equals(line.Value, "true", StringComparison.OrdinalIgnoreCase));
        var named = uses.Of(XocDiaClassicWire.GameId) is { } use && (use.Seats.Size > 0 || use.Guests.Size > 0);
        Assert.True(on == named, $"{XocDiaClassicHosting.VirtualEnabledKey} on: {on}; Crowd:Uses:9 names: {named}");
        Assert.True(on || !Environment().Any(line => line.Key.StartsWith("Crowd:Uses:9:", StringComparison.Ordinal)), "game 9's crowd lines ship with its table switched on, never before");
    }

    // Production's crowd split, as a host reads it from the compose file's Crowd__ lines.
    internal static CrowdUses ProductionUses()
    {
        var lines = Environment().Where(line => line.Key.StartsWith("Crowd:", StringComparison.Ordinal)).ToList();
        // A key set twice (two services, one anchor) must say the same.
        Assert.All(lines.GroupBy(line => line.Key), key => Assert.Single(key.Select(line => line.Value).Distinct()));
        return CrowdUses.From(new ConfigurationBuilder()
            .AddInMemoryCollection(lines.DistinctBy(line => line.Key).ToDictionary(line => line.Key, line => (string?)line.Value))
            .Build());
    }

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
