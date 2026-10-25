using Microsoft.Extensions.Configuration;
using Platform.GameHost.Games.Bots;

namespace Platform.GameHost.Tests;

/// <summary>
/// The games a bot may be in (owner, 2026-10-15: "a bot is in exactly one game at a time", Tài Xỉu included): one list,
/// <c>Bots:ActiveGames</c>, read by every game that shows bots. Set, it must name the game reading it, or that game keeps its
/// bots off — a game that counted itself in would place bots the others place elsewhere. Unset, a host of one game.
/// </summary>
public sealed class BotGamesTests
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 15, 14, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(100)]
    [InlineData(407)]
    [InlineData(16)]
    [InlineData(14)]
    public void A_game_named_by_the_list_reads_the_whole_list(long game)
    {
        Assert.Equal([14L, 16L, 100L, 407L], BotGames.NamedActiveGames(Settings("100,407,16,14"), game));
    }

    [Theory]
    [InlineData(100)]
    [InlineData(16)]
    public void A_game_the_set_list_leaves_out_refuses_its_bots(long game)
    {
        // The old reading counts the game in — the very thing that would put a bot in two games at once.
        var list = game == 100 ? "407,16,14" : "100,407,14";
        Assert.Null(BotGames.NamedActiveGames(Settings(list), game));
        Assert.Contains(game, BotGames.ActiveGames(Settings(list), game));
    }

    [Fact]
    public void Unset_a_host_of_one_game_keeps_its_bots()
    {
        Assert.Equal([100L], BotGames.NamedActiveGames(Settings(null), 100));
        Assert.Equal([100L], BotGames.NamedActiveGames(Settings(" "), 100));
        Assert.Throws<InvalidOperationException>(() => BotGames.NamedActiveGames(Settings("100,sicbo"), 100));
    }

    [Fact]
    public void Over_the_named_list_a_bot_is_in_exactly_one_game_at_a_time()
    {
        var games = BotGames.NamedActiveGames(Settings("100,407,16,14"), 100)!;
        var inEach = games.ToDictionary(game => game, _ => 0);
        for (long bot = 1; bot <= 2_000; bot++)
        {
            var at = games.Count(game => BotPresence.InGame([bot], game, T0, games).Count == 1);
            Assert.Equal(1, at);
            inEach[BotPresence.CurrentGame(bot, T0, games)!.Value]++;
        }

        // 2,000 bots over four games: about 500 each.
        Assert.All(inEach.Values, count => Assert.InRange(count, 420, 580));
    }

    [Fact]
    public void Xoc_Dia_and_Bau_Cua_have_an_audience_curve()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");
        Assert.InRange(BotAudience.Count(14, T0, zone), 500, 1_100);
        Assert.InRange(BotAudience.Count(16, T0, zone), 50, 110);
    }

    private static IConfiguration Settings(string? list) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [BotGames.ActiveGamesKey] = list }).Build();
}
