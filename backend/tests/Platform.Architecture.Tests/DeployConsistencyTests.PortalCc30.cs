using System.Text.RegularExpressions;

namespace Platform.Architecture.Tests;

/// <summary>
/// The Ktek bundles on the generation-B portals — Xì Dách 2422 (step X3, docs/cong/THIET-KE-XI-DACH-DOI-B.md §2.1, §8.1 B2) and the cc30
/// slot family, The Witcher 620 first (docs/cong/go88/HOP-DONG-WITCHER.md §6), Bầu Cua Mini 4012
/// (docs/cong/go88/HOP-DONG-BAU-CUA-MINI.md §7), Sicbo Dragon 2407 (docs/cong/go88/HOP-DONG-SICBO-DRAGON.md §10) and Sicbo Super 3407
/// (docs/cong/go88/HOP-DONG-SICBO-SUPER.md §3) —: their socket.io at
/// the page's root and their REST calls
/// relative to the page (API_URL "") reach the game host's cc30 door — the socket as it is, the REST rewritten under the door's prefix —
/// and no handle the portal's door asks before takes them.
/// </summary>
public sealed partial class DeployConsistencyTests
{
    /// <summary>
    /// What the bundles ask, as the page's root resolves it (docs/cong/THIET-KE-XI-DACH-DOI-B.md §2.1; Go88's assets/scripts/T240/game-network.js:1116-1159,
    /// subgames/ktek_rng_7994/scripts/T454/G7994DialogHistory.js:190-209 and G7994DialogTopWiner.js:86-100) — and the four the slot family
    /// asks, the same line of both clients' shared Ktek libraries (scripts/T328/BetHistory.js:37, scripts/T328/BetDetailHistory.js:125 and
    /// :203 — the portrait dialog asks the same two at scripts/T325/BetDetailHistoryPortrail.js:132, :198 —, scripts/T244/JackpotHistory.js:32).
    /// Bầu Cua Mini's three of its own: its last results, its top winners and its jackpot history (hitclub's
    /// assets/scripts/T360/StaticPopupController5998.js:34, TopPopupController5998.js:32, HistoryJackpot5998.js:71).
    /// Sicbo Dragon's five are its own bundle's, Client/hitclub/assets/subgames/ktek_rng_3998/scripts: the user history at
    /// T413/RoomView3998.js:178 and T413/HistoryPopup3998.js:296, the last result at T411/GameLayer3998.js:499 and T411/StatisticPanel3998.js:310,
    /// the top winners at T413/RoomView3998.js:207 and T413/TopWinners3998.js:146, the table's player list at
    /// T414/ListUserPopupController3998.js:61 and :95, and the history switch at T408/HistorySetting3998.js:120. Baccarat Classic 3997 asks
    /// four: the statistic at scripts/T186/BTAnalytics_v2.js:75 (its own path, subgames/ktek_rng_3997/scripts/T128/ConfigBacarat.js:41), the
    /// top winners at scripts/T200/BTPopupTopWiner.js:62 and :76, the user history at
    /// subgames/ktek_rng_3997/scripts/T131/PopupHistoryBacarat.js:173, and the table's player list at scripts/T200/BTPopupListUser.js:119
    /// and :132 — never the last result: its bundle registers the handler
    /// (T347/Director3997.js:39) but fires it nowhere, its road reading the statistic instead.
    /// Sicbo Super's three of its own, Client/hitclub/assets/subgames/ktek_rng_3932/scripts: its top winners at
    /// T435/BTPopupTopWiner3932.js:61-67 and :75-81, its table's player list at T424/BTDirector3932.js:910-921, and the chart popup's
    /// statistic history at T448/PopupController3932.js:49-62 and T435/BTPopupController3932.js:141-153 — the first bundle of the
    /// line to ask THAT path, which is the cc30 layer's (Cc30Rest.StatisticHistoryPath), not one game's.
    /// Rồng Hổ Ktek's three of its
    /// own are in Client/hitclub/assets/subgames/ktek_rng_3919/scripts: the statistics at T402/PopupAnalytics3919.js:91-105 and
    /// T367/GameDirector3919.js:604-620, the top winners at T403/PopupTopWinner3919.js:66-71 and the table's player list at
    /// T379/BTDirector3919.js:908-918 — its user history and its login are the shared paths above. A path the door drops answers
    /// nothing and leaves no line in the browser's network log (CLAUDE.md §4), so each one is named here.
    /// </summary>
    private static readonly string[] KtekRestAsked =
    [
        "/auth/token/login", "/history/getUserHistory", "/action/7994/getTopWinnersInfo",
        "/history/getHistoryUserSpins", "/history/getHistoryUserSpinSummary", "/history/getHistoryUserSpinDetails", "/jackpothistory/slot",
        "/history/getLastResult", "/action/5998/getTopWinnersInfo", "/jackpothistory/rng",
        "/action/3998/getTopWinnersInfo", "/action/3998/getTablePlayers", "/history/update-settings",
        "/history/getStatisticBaccarat", "/action/3997/getTopWinnersInfo", "/action/3997/getTablePlayers",
        "/action/3932/getTopWinnersInfo", "/action/3932/getTablePlayers", "/history/getStatisticHistory",
        "/history/getStatisticHistoryFull", "/action/3919/getTopWinnersInfo", "/action/3919/getTablePlayers",
    ];

    [Fact]
    public void The_portal_door_sends_the_ktek_bundles_socket_and_rest_to_the_game_hosts_cc30_door_and_no_handle_before_takes_them()
    {
        // The door's side in the game host, from its code: the socket's path, the REST's prefix, the login's and the history's paths mapped.
        var hosting = File.ReadAllText(Path.Combine(RepositoryLayout.RepositoryRoot, "backend/src/Platform.GameHost/Games/Cc30/Cc30Hosting.cs"));
        var rest = File.ReadAllText(Path.Combine(RepositoryLayout.RepositoryRoot, "backend/src/Platform.GameHost/Games/Cc30/Cc30Rest.cs"));
        var socket = Regex.Match(hosting, @"public const string SocketPath = ""(/[^""]+/)"";").Groups[1].Value;
        var prefix = Regex.Match(rest, @"public const string Prefix = ""(/[^""]+/)"";").Groups[1].Value;
        Assert.Equal(("/socket.io/", "/cc30/"), (socket, prefix));
        Assert.Contains("app.Map(SocketPath, ServeAsync)", hosting, StringComparison.Ordinal);
        List<string> mapped =
        [
            Regex.Match(rest, @"public const string LoginPath = Prefix \+ ""([^""]+)"";").Groups[1].Value,
            Regex.Match(rest, @"public const string UserHistoryPath = Prefix \+ ""([^""]+)"";").Groups[1].Value,
            Regex.Match(rest, @"public const string StatisticHistoryPath = Prefix \+ ""([^""]+)"";").Groups[1].Value,
            Regex.Match(rest, @"public const string StatisticHistoryFullPath = Prefix \+ ""([^""]+)"";").Groups[1].Value,
        ];
        Assert.Equal(["auth/token/login", "history/getUserHistory", "history/getStatisticHistory", "history/getStatisticHistoryFull"], mapped);
        Assert.Contains("app.MapPost(LoginPath,", rest, StringComparison.Ordinal);
        Assert.Contains("app.MapGet(UserHistoryPath,", rest, StringComparison.Ordinal);
        Assert.Contains("app.MapGet(StatisticHistoryPath,", rest, StringComparison.Ordinal);
        Assert.Contains("app.MapGet(StatisticHistoryFullPath,", rest, StringComparison.Ordinal);

        var door = ReadLines("deploy/portal/Caddyfile");
        var socketRoutes = Assert.Single(door, l => l.StartsWith("@genbCc30Socket path ", StringComparison.Ordinal))["@genbCc30Socket path ".Length..]
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal([socket + "*"], socketRoutes);
        var restRoutes = Assert.Single(door, l => l.StartsWith("@genbKtekRest path ", StringComparison.Ordinal))["@genbKtekRest path ".Length..]
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(
            ["/auth/token/login", "/history/getUserHistory", "/action/7994/*",
             "/history/getHistoryUserSpins", "/history/getHistoryUserSpinSummary", "/history/getHistoryUserSpinDetails", "/jackpothistory/slot",
             "/history/getLastResult", "/action/5998/*", "/jackpothistory/rng", "/action/3998/*", "/history/getStatisticBaccarat",
             "/action/3997/*", "/history/update-settings", "/action/3932/*", "/history/getStatisticHistory",
             "/history/getStatisticHistoryFull", "/action/3919/*"],
            restRoutes);
        Assert.All(KtekRestAsked, path => Assert.True(restRoutes.Any(route => Takes(route, path)), $"The door's @genbKtekRest does not take {path}."));

        // The socket as the fish's: the colours' shared alias, sockets kept past a reload, small copy buffers, the browser's address alone.
        var socketAt = door.IndexOf("handle @genbCc30Socket {");
        var socketBlock = BlockAt(door, socketAt);
        Assert.Contains("name gamehost", socketBlock);
        Assert.Contains("port 8080", socketBlock);
        Assert.Contains("stream_close_delay 5m", socketBlock);
        Assert.Contains("stream_buffer_size 4KiB", socketBlock);
        Assert.Contains("header_up X-Forwarded-For {client_ip}", socketBlock);
        Assert.DoesNotContain(socketBlock, l => l.StartsWith("rewrite", StringComparison.Ordinal));

        // The REST under the door's prefix, its query kept ({uri}: the path and the query), to the same colours; no socket's settings.
        var restAt = door.IndexOf("handle @genbKtekRest {");
        var restBlock = BlockAt(door, restAt);
        Assert.Equal("rewrite * " + prefix.TrimEnd('/') + "{uri}", restBlock[0]);
        Assert.Contains("name gamehost", restBlock);
        Assert.Contains("port 8080", restBlock);
        Assert.Contains("header_up X-Forwarded-For {client_ip}", restBlock);
        Assert.DoesNotContain(restBlock, l => l.StartsWith("stream_", StringComparison.Ordinal));
        Assert.DoesNotContain(restBlock, l => l.Contains("api:8080", StringComparison.Ordinal) || l.StartsWith("header_up Host", StringComparison.Ordinal));

        // The door serves the first handle that matches, in the order the file writes them: none written before these may take a path the
        // bundle asks. A handle the reading cannot place fails it.
        List<string> asked = [socket, .. KtekRestAsked];
        var site = door.IndexOf("http://:8080 {");
        Assert.True(site >= 0 && site < socketAt && socketAt < restAt, "@genbCc30Socket and @genbKtekRest are not in the game site, in that order.");
        var matchers = BlockAt(door, site).Select(l => Regex.Match(l, @"^(@\w+) path (.+)$")).Where(m => m.Success)
            .ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        var before = new List<string>();
        foreach (var line in door.Skip(site + 1).Take(socketAt - site - 1).Where(l => Regex.IsMatch(l, @"^(handle|handle_path|route)\b")))
        {
            var named = Regex.Match(line, @"^handle (@\w+) \{$");
            var inline = Regex.Match(line, @"^(?:handle|handle_path|route) (/\S*) \{$");
            var routes = named.Success && matchers.TryGetValue(named.Groups[1].Value, out var found) ? found
                : inline.Success ? [inline.Groups[1].Value] : null;
            Assert.True(routes is not null, $"The door asks a handle it cannot read before @genbCc30Socket: {line}");
            Assert.False(routes.Any(route => asked.Any(path => Takes(route, path))), $"{line} takes a path of the Ktek bundle before its handles.");
            before.Add(line);
        }

        // The reading saw the handles the file writes before them; neither of the two takes the other's paths.
        Assert.Equal(
            ["handle @publicHealth {", "handle @c5Ranking {", "handle @genbTvPicture {", "handle @genbRest {", "handle @genbSockets {", "handle @genbFish {", "handle @genbVolta {",
             "handle @genbLoDeMd5 {", "handle @genbLoDe {", "handle @genbKeno {", "handle @genbNumberGame {"],
            before);
        Assert.False(socketRoutes.Any(route => KtekRestAsked.Any(path => Takes(route, path))), "@genbCc30Socket takes a REST path of the Ktek bundle.");
    }
}
