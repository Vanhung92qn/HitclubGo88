using System.Text.RegularExpressions;

namespace Platform.Architecture.Tests;

/// <summary>
/// Volta, 313, on the generation-B portals (V6; docs/cong/THIET-KE-VOLTA-DOI-B.md §7 V6). Its page asks the game host by URLs it writes itself:
/// its setting on the page's own origin, then each of its URL defaults — the profile's <c>voltaConfig</c> merged over them — after a domain
/// of that setting. Every one must be a route the game host maps, and the portal's door must send them all to the game host.
/// </summary>
public sealed partial class DeployConsistencyTests
{
    private const string VoltaClassicFolder = "backend/src/Platform.GameHost/Games/Volta/Classic";

    /// <summary>The setting's URL, on the page's own origin: the portal patch V14 (T768/VoConfigManager.ts:59), then the agent.</summary>
    private const string VoltaSettingUrl = "/volta/setting?agentId=";

    /// <summary>
    /// The page's URL defaults, copied by hand from T607/RMCVoltaConfig.ts:5-16 (Go88 6c6370ff7 and Hitclub 7c84fc633, the same bytes);
    /// <c>timeLimitBet</c>, a number, left out. The page merges the profile's <c>voltaConfig</c> over them (:18-21).
    /// </summary>
    private static readonly Dictionary<string, string> VoltaPageDefaults = new(StringComparer.Ordinal)
    {
        ["urlAPIEvents"] = "/volta?lang=vi&agentId=@agent-id",
        ["urlAPICaculateBet"] = "/calculateBets",
        ["urlAPIGetUserInfo"] = "/user/getUserByToken",
        ["urlAPIGetBalanceUser"] = "/user/getBalanceUser",
        ["urlAPIPlaceBet"] = "/volta/place-bet",
        ["urlGetLivestream"] = "/volta/streaming/get-live-link/@event-id?brand=@brand-id",
        ["urlAPIGetHistoryMatches"] = "/volta/history",
        ["urlAPIGetHistoryTransaction"] = "/volta/bet-reporting",
        ["urlAPIGetHistoryTransactionGroup"] = "/volta/bet/groupReporting",
        ["urlAPIStatistics"] = "/volta/statistics",
        ["urlAPIStatisticsPlayer"] = "/player",
        ["urlWebSocket"] = "/ws?clientId=@client-id&token=@token-id",
    };

    /// <summary>
    /// What the page asks with them: the method ("WS" the socket), the key of the URL it writes, what the call puts after it (Go88's lines;
    /// Hitclub's are the same code). Two keys are written but never asked: <c>urlAPICaculateBet</c> (VoVoltaController.ts:459, in
    /// requestCalculateBet, which only RequestCalculateBetData calls, :122-123, and nothing calls that) and <c>urlAPIGetHistoryTransaction</c>
    /// (nothing reads it).
    /// </summary>
    private static readonly (string Method, string Key, string After)[] VoltaPageAsks =
    [
        ("GET", "urlAPIEvents", ""), // T762/VoVoltaController.ts:218
        ("GET", "urlAPIGetUserInfo", "?token=sg_x"), // T765/VoLoginScene.ts:72, T751/VoUserInfo.ts:120
        ("GET", "urlAPIGetBalanceUser", "?token=sg_x"), // T751/VoUserInfo.ts:91
        ("POST", "urlAPIPlaceBet", ""), // VoVoltaController.ts:417
        ("GET", "urlGetLivestream", ""), // subgames/vo/scripts/T760/VoLivestreamUtils.ts:12-14
        ("GET", "urlAPIGetHistoryMatches", ""), // T759/VoCommonPrefabsManager.ts:121, its popup's query after it
        ("GET", "urlAPIGetHistoryTransactionGroup", ""), // VoCommonPrefabsManager.ts:108, the same
        ("GET", "urlAPIStatistics", ""), // VoVoltaController.ts:313
        ("GET", "urlAPIStatistics", "/12/48211"), // :329, the league and the match
        ("GET", "urlAPIStatisticsPlayer", "?eventId=48211"), // :97
        ("WS", "urlWebSocket", ""), // :87
    ];

    [Fact]
    public void Every_url_the_volta_page_writes_from_the_profile_and_the_setting_is_a_route_of_the_game_host()
    {
        var volta = ReadVolta();

        // The profile sends two keys, each one of the page's own.
        Assert.Equal(["urlGetLivestream", "urlWebSocket"], volta.Config.Keys.Order(StringComparer.Ordinal));
        Assert.All(volta.Config.Keys, key => Assert.True(VoltaPageDefaults.ContainsKey(key), $"voltaConfig.{key} is no URL of the page."));

        var asked = volta.Asked(volta.Config);
        Assert.Equal(VoltaPageAsks.Length + 2, asked.Count);
        var unmapped = asked.Where(ask => !volta.Maps(ask.Method, ask.Path)).Select(ask => $"{ask.Method} {ask.Path} ({ask.Key})").ToList();
        Assert.Empty(unmapped);
        // Known places: the live link under the game host's /volta, the socket at its /ws/volta.
        Assert.Contains(("GET", "urlGetLivestream", "/volta/streaming/get-live-link/48211"), asked);
        Assert.Contains(("WS", "urlWebSocket", "/ws/volta"), asked);
        Assert.Contains(("GET", "urlAPIStatisticsPlayer", "/volta/volta/statistics/player"), asked);

        // The page's defaults alone miss exactly the keys the profile sends: no key is sent for nothing, none is missing.
        var missed = volta.Asked(new Dictionary<string, string>(StringComparer.Ordinal))
            .Where(ask => !volta.Maps(ask.Method, ask.Path))
            .Select(ask => ask.Key)
            .Distinct()
            .Order(StringComparer.Ordinal);
        Assert.Equal(volta.Config.Keys.Order(StringComparer.Ordinal), missed);
    }

    [Fact]
    public void The_portal_door_sends_every_volta_path_the_page_asks_to_the_game_host_and_no_handle_before_takes_them()
    {
        var volta = ReadVolta();
        List<string> paths = [volta.Rest + "/*", volta.Socket];

        var door = ReadLines("deploy/portal/Caddyfile");
        var routed = Assert.Single(door, l => l.StartsWith("@genbVolta path ", StringComparison.Ordinal))["@genbVolta path ".Length..]
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(paths, routed);
        var asked = volta.Asked(volta.Config).Select(ask => ask.Path).Distinct().ToList();
        Assert.All(asked, path => Assert.True(routed.Any(route => Takes(route, path)), $"The door's @genbVolta does not take {path}."));

        // As Bắn Cá's: the colours' shared alias, sockets kept past a reload, small copy buffers, the browser's address alone.
        var at = door.IndexOf("handle @genbVolta {");
        var block = BlockAt(door, at);
        Assert.Contains("name gamehost", block);
        Assert.Contains("port 8080", block);
        Assert.Contains("stream_close_delay 5m", block);
        Assert.Contains("stream_buffer_size 4KiB", block);
        Assert.Contains("header_up X-Forwarded-For {client_ip}", block);
        Assert.DoesNotContain(block, l => l.Contains("api:8080", StringComparison.Ordinal));
        // The game host writes the setting's domains from the Host: a proxy that rewrote it would point the page at the container.
        Assert.DoesNotContain(block, l => l.StartsWith("header_up Host", StringComparison.Ordinal));

        // The door serves the first handle that matches, in the order the file writes them: none written before this one may take a path
        // the page asks. A handle the reading cannot place fails it.
        var site = door.IndexOf("http://:8080 {");
        Assert.True(site >= 0 && site < at, "@genbVolta is not in the game site.");
        var matchers = BlockAt(door, site).Select(l => Regex.Match(l, @"^(@\w+) path (.+)$")).Where(m => m.Success)
            .ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        var before = new List<string>();
        foreach (var line in door.Skip(site + 1).Take(at - site - 1).Where(l => Regex.IsMatch(l, @"^(handle|handle_path|route)\b")))
        {
            var named = Regex.Match(line, @"^handle (@\w+) \{$");
            var inline = Regex.Match(line, @"^(?:handle|handle_path|route) (/\S*) \{$");
            var routes = named.Success && matchers.TryGetValue(named.Groups[1].Value, out var found) ? found
                : inline.Success ? [inline.Groups[1].Value] : null;
            Assert.True(routes is not null, $"The door asks a handle it cannot read before @genbVolta: {line}");
            Assert.False(routes.Any(route => asked.Any(path => Takes(route, path))), $"{line} takes a Volta path before @genbVolta.");
            before.Add(line);
        }

        // The reading saw the handles the file writes before it.
        Assert.Equal(["handle @publicHealth {", "handle @c5Ranking {", "handle @genbTvPicture {", "handle @genbRest {", "handle @genbSockets {", "handle @genbFish {"], before);
    }

    /// <summary>
    /// The game host's side, read from its code: the shell's paths (VoltaClassicPaths), the setting's domains on them, every REST route under
    /// /volta and the socket's; and the profile's <c>voltaConfig</c>.
    /// </summary>
    private static VoltaPage ReadVolta()
    {
        var bodies = File.ReadAllText(Path.Combine(RepositoryLayout.RepositoryRoot, VoltaClassicFolder, "VoltaClassicBodies.cs"));
        string PathOf(string name) => Regex.Match(bodies, $@"public const string {name} = ""(/[^""]*)"";").Groups[1].Value;
        var (rest, socket, player) = (PathOf("Rest"), PathOf("Socket"), PathOf("Player"));
        Assert.Equal(("/volta", "/ws/volta", "/volta/player"), (rest, socket, player));
        // The setting (VoltaClassicBodies.Setting): https://<host>/volta for expose and betting, wss://<host>/ws/volta for the socket, the
        // player page for the video.
        Assert.Contains(
            "new($\"https://{host}{VoltaClassicPaths.Rest}\", $\"wss://{host}{VoltaClassicPaths.Socket}\", $\"https://{host}{VoltaClassicPaths.Player}\")",
            bodies,
            StringComparison.Ordinal);
        foreach (var domain in new[] { "[\"expose\"] = urls.Expose,", "[\"betting\"] = urls.Expose,", "[\"socket\"] = urls.Socket,", "[\"urlVideoJS\"] = urls.Player," })
        {
            Assert.Contains(domain, bodies, StringComparison.Ordinal);
        }

        var routes = File.ReadAllText(Path.Combine(RepositoryLayout.RepositoryRoot, VoltaClassicFolder, "VoltaClassicRoutes.cs"));
        Assert.Contains("var rest = app.MapGroup(VoltaClassicPaths.Rest)", routes, StringComparison.Ordinal);
        Assert.Contains("app.Map(VoltaClassicPaths.Socket, ServeSocketAsync)", routes, StringComparison.Ordinal);
        var mapped = Regex.Matches(routes, @"rest\.Map(Get|Post)\(""(/[^""]*)""")
            .Select(m => (Method: m.Groups[1].Value.ToUpperInvariant(), Path: rest + m.Groups[2].Value))
            .ToList();
        Assert.Equal(15, mapped.Count);
        Assert.Contains(("GET", "/volta/streaming/get-live-link/{eventId}"), mapped);

        var profile = File.ReadAllText(Path.Combine(RepositoryLayout.RepositoryRoot, GenerationBFolder, "SimmsJsonProfile.cs"));
        var sent = Regex.Match(profile, @"\[""voltaConfig""\] = new JsonObject\s*\{([^}]*)\}");
        Assert.True(sent.Success, "The profile sends no voltaConfig.");
        var config = Regex.Matches(sent.Groups[1].Value, @"\[""(\w+)""\] = ""([^""]*)"",")
            .ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value, StringComparer.Ordinal);
        return new VoltaPage(rest, socket, player, mapped, config);
    }

    /// <param name="Mapped">The game host's REST routes under <paramref name="Rest"/>: method and template.</param>
    /// <param name="Config">The profile's <c>voltaConfig</c>.</param>
    private sealed record VoltaPage(string Rest, string Socket, string Player, List<(string Method, string Path)> Mapped, Dictionary<string, string> Config)
    {
        private const string Origin = "portal.example";

        /// <summary>
        /// Every request of the page with <paramref name="config"/> over its defaults: the setting and the video's player page (the setting's
        /// urlVideoJS, then "?link=": VoConfigManager.ts:76; VoLivestreamUtils.ts:49), then <see cref="VoltaPageAsks"/>, each URL written as
        /// the page writes it (VoConfigManager.ts:106-120): after the setting's betting domain for the bet, its socket domain for the socket,
        /// its expose domain for the rest, the player's statistics after the statistics'; its marks replaced as the page replaces them
        /// (:107, :119-120; VoLivestreamUtils.ts:12-13). Each is its method, its key and its path.
        /// </summary>
        public List<(string Method, string Key, string Path)> Asked(IReadOnlyDictionary<string, string> config)
        {
            var urls = new Dictionary<string, string>(VoltaPageDefaults, StringComparer.Ordinal);
            foreach (var (key, value) in config)
            {
                urls[key] = value;
            }

            var (expose, betting, socket) = ($"https://{Origin}{Rest}", $"https://{Origin}{Rest}", $"wss://{Origin}{Socket}");
            string Written(string key) => (key switch
            {
                "urlAPIPlaceBet" or "urlAPICaculateBet" => betting + urls[key],
                "urlAPIStatisticsPlayer" => expose + urls["urlAPIStatistics"] + urls[key],
                "urlWebSocket" => socket + urls[key],
                _ => expose + urls[key],
            })
                .Replace("@agent-id", "1", StringComparison.Ordinal)
                .Replace("@event-id", "48211", StringComparison.Ordinal)
                .Replace("@brand-id", "go88", StringComparison.Ordinal)
                .Replace("@client-id", "go88", StringComparison.Ordinal)
                .Replace("@token-id", "sg_x", StringComparison.Ordinal);

            return
            [
                ("GET", "urlSetting", new Uri($"https://{Origin}{VoltaSettingUrl}1").AbsolutePath),
                ("GET", "urlVideoJS", new Uri($"https://{Origin}{Player}?link=clip").AbsolutePath),
                .. VoltaPageAsks.Select(ask => (ask.Method, ask.Key, new Uri(Written(ask.Key) + ask.After).AbsolutePath)),
            ];
        }

        /// <summary>Whether the game host serves <paramref name="path"/>: the socket's path, or a REST route of that method, a <c>{…}</c> any segment.</summary>
        public bool Maps(string method, string path) =>
            method == "WS"
                ? path == Socket
                : Mapped.Any(route => route.Method == method && Fits(route.Path.Split('/'), path.Split('/')));

        private static bool Fits(string[] template, string[] path) =>
            template.Length == path.Length && template.Zip(path).All(part => part.First.StartsWith('{') ? part.Second.Length > 0 : part.First == part.Second);
    }
}
