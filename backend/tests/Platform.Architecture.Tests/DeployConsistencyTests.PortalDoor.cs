using System.Text.RegularExpressions;

namespace Platform.Architecture.Tests;

/// <summary>
/// The generation-B portals' door (deploy/portal/Caddyfile; docs/cong/go88/HOP-DONG-DANG-NHAP.md §1.5, §2.7, §3) against the code it fronts:
/// every path of the gen B REST and of its profile goes to the api, the profile's two sockets go to the game host, the static profile of
/// step 1.2 is gone — and a portal keeps production's sign-up closed (owner 13/12: registration works in the code, production stays
/// closed).
/// </summary>
public sealed partial class DeployConsistencyTests
{
    private const string GenerationBFolder = "backend/src/Platform.Api/Dialects/SimmsJson";

    /// <summary>The mini games' bet history (Pha 3, C7a): SimmsJsonRest.History.cs's BetHistoryPath.</summary>
    private const string HistoryPath = "/api/history/bets";

    /// <summary>The bet history's own window (ticket 06 item 5): SimmsJsonRest.HistorySetting.cs's HistorySettingPath.</summary>
    private const string HistorySettingPath = "/api/history/settings";

    /// <summary>Their jackpot history (Pha 3, C7b): SimmsJsonRest.Boards.cs's JackpotHistoryPath.</summary>
    private const string JackpotHistoryPath = "/api/history/jackpots";

    /// <summary>Tài Xỉu's ranking, its two tabs (Pha 3, C7c): SimmsJsonRest.Ranking.cs's RankingWinsPath and RankingJackpotsPath.</summary>
    private const string RankingWinsPath = "/api/history/ranking/top";
    private const string RankingJackpotsPath = "/api/history/ranking/top-jp";

    /// <summary>The remote FAQ's images (Tài Xỉu MD5 step M6): SimmsJsonRest.Faq.cs's FaqPath.</summary>
    private const string FaqPath = "/faq/";

    /// <summary>The lobby's banners and remote tile icon (the real-like lobby): SimmsJsonRest.Banner.cs's BannerPath.</summary>
    private const string BannerPath = "/banner/";

    /// <summary>The inbox's bell (ticket C, C1): SimmsJsonRest.Inbox.cs's InboxCountPath, one of its five.</summary>
    private const string InboxCountPath = "/api/inbox/count";

    /// <summary>The quests' badge (ticket C, C3a): SimmsJsonRest.Quest.cs's QuestCountPath, one of its three.</summary>
    private const string QuestCountPath = "/api/quest/count";

    /// <summary>The rooms of the lobby's "Livestream" tile: SimmsJsonRest.LiveCasino.cs's LiveCasinoListPath.</summary>
    private const string LiveCasinoListPath = "/api/live-casino/list";

    /// <summary>The VIP profile: SimmsJsonRest.Loyalty.cs's LoyaltyProfilePath.</summary>
    private const string LoyaltyProfilePath = "/loyalty/ext/v1/profile";

    /// <summary>The C5 tables' video page (batch 4, ticket 05): SimmsJsonRest.C5Player.cs's C5PlayerPath.</summary>
    private const string C5PlayerPath = "/live/c5/";

    /// <summary>The TV of Live Tài Xỉu and Live Xóc Đĩa (docs/cong/go88/HOP-DONG-LIVE.md §6): SimmsJsonRest.LiveTv.cs's LiveTvPath.</summary>
    private const string LiveTvPath = "/live/tv/";

    /// <summary>The profile popup's avatar and password (batch 4, ticket 03): SimmsJsonRest.Account.cs's UpdateInfoPath.</summary>
    private const string UpdateInfoPath = "/api/user/update-info";

    /// <summary>The safe's two moves and the check a withdrawal makes first (batch 4, ticket 03): SimmsJsonRest.Safe.cs's.</summary>
    private const string SafeTransferPath = "/api/pay/safe-transfer";
    private const string VerifyDeviceWithdrawPath = "/api/pay/verify-device-withdraw";

    /// <summary>The sandbox's phone activation (V823, SimmsJsonRest.Phone.cs): the code goes to the player's inbox, never to a telephone.</summary>
    private const string PhoneSendOtpPath = "/api/pay/phone/send-otp";
    private const string PhoneVerifyOtpPath = "/api/pay/phone/verify-otp";

    /// <summary>The security tab's authenticator (V821, SimmsJsonRest.Totp.cs): under /api/user/*, which the door already carries.</summary>
    private const string TotpQrPath = "/api/user/totp";
    private const string TotpRegisterPath = "/api/user/totp/register";
    private const string TotpUnbindPath = "/api/user/totp/unbind";
    private const string OtpSettingPath = "/api/user/otp/setting";

    [Fact]
    public void The_portal_door_sends_every_generation_b_rest_path_to_the_api_and_nothing_else_of_it()
    {
        var profile = File.ReadAllText(Path.Combine(RepositoryLayout.RepositoryRoot, GenerationBFolder, "SimmsJsonProfile.cs"));
        // What the api serves on that wire: its REST (login, register, captcha, session check, logout, the safe; Pha 3's history, jackpots,
        // ranking) and its profile's paths. Every part of SimmsJsonRest, whichever file it is in: a path in a partial file the door does not
        // route is a button that fails in production while this stays green (C7a found the earlier reading of SimmsJsonRest.cs alone blind
        // to it).
        var restFiles = Directory.GetFiles(Path.Combine(RepositoryLayout.RepositoryRoot, GenerationBFolder), "SimmsJsonRest*.cs");
        var restPaths = restFiles
            .SelectMany(file => Regex.Matches(File.ReadAllText(file), @"public const string \w+Path = ""(/[^""]+)"";").Select(m => m.Groups[1].Value))
            .ToList();
        var profilePaths = Regex.Matches(Regex.Match(profile, @"Paths = \[([^\]]*)\];").Groups[1].Value, @"""(/[^""]+)""").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(35, restPaths.Count);
        Assert.Equal(4, profilePaths.Count);
        // Known paths, one of each file: a reading of the wrong place finds neither.
        Assert.Contains("/api/user/verify", restPaths);
        Assert.Contains(HistoryPath, restPaths);
        Assert.Contains(HistorySettingPath, restPaths);
        Assert.Contains(JackpotHistoryPath, restPaths);
        Assert.Contains(RankingWinsPath, restPaths);
        Assert.Contains(RankingJackpotsPath, restPaths);
        Assert.Contains(FaqPath, restPaths);
        Assert.Contains(BannerPath, restPaths);
        Assert.Contains(InboxCountPath, restPaths);
        Assert.Contains(QuestCountPath, restPaths);
        Assert.Contains(LiveCasinoListPath, restPaths);
        Assert.Contains(LoyaltyProfilePath, restPaths);
        Assert.Contains(C5PlayerPath, restPaths);
        Assert.Contains(LiveTvPath, restPaths);
        Assert.Contains(UpdateInfoPath, restPaths);
        Assert.Contains(SafeTransferPath, restPaths);
        Assert.Contains(VerifyDeviceWithdrawPath, restPaths);
        Assert.Contains(PhoneSendOtpPath, restPaths);
        Assert.Contains(PhoneVerifyOtpPath, restPaths);
        Assert.Contains(TotpQrPath, restPaths);
        Assert.Contains(TotpRegisterPath, restPaths);
        Assert.Contains(TotpUnbindPath, restPaths);
        Assert.Contains(OtpSettingPath, restPaths);
        // The video page's script asks the table's ticket at the live endpoints' path, written there as a literal: the door opens that one.
        var live = File.ReadAllText(Path.Combine(RepositoryLayout.RepositoryRoot, "backend/src/Platform.Api/Live/LiveEndpoints.cs"));
        var ticketPath = Regex.Match(live, @"public const string StreamTokenPath = ""(/[^""]+)"";").Groups[1].Value;
        Assert.Equal("/gw/live/c5/stream-token", ticketPath);
        Assert.Contains($"const TICKET = \"{ticketPath}\";", File.ReadAllText(Path.Combine(RepositoryLayout.RepositoryRoot, GenerationBFolder, "C5Player/player.js")), StringComparison.Ordinal);

        var door = ReadLines("deploy/portal/Caddyfile");
        var routed = Assert.Single(door, l => l.StartsWith("@genbRest path ", StringComparison.Ordinal))["@genbRest path ".Length..]
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var served = restPaths.Concat(profilePaths).Append(ticketPath).ToList();
        Assert.All(served, path => Assert.True(routed.Any(route => Covers(route, path)), $"The door does not route {path} to the api."));
        // Nothing of the api beyond them is public here: each route covers one of its paths (its live relay, its readiness stay inside).
        Assert.All(routed, route => Assert.True(served.Any(path => Covers(route, path)), $"The door routes {route}, which the gen B REST does not serve."));
        // The history's client appends "/?from=…" to bet_history_url (SlotLSCView.showData): the path it asks ends with a slash, and a
        // Caddy path matcher is exact.
        Assert.True(routed.Any(route => Covers(route, HistoryPath + "/")), $"The door does not route {HistoryPath}/, the path the client asks.");
        Assert.Equal(["import upstream api:8080"], BlockAt(door, door.IndexOf("handle @genbRest {")));

        // The profile is the api's now (built from Platform:PublicOrigin), never the door's own answer.
        Assert.DoesNotContain(door, l => l.StartsWith("respond", StringComparison.Ordinal));
    }

    [Fact]
    public void The_portal_door_sends_the_profiles_five_sockets_to_whichever_game_host_colour_runs()
    {
        var profile = File.ReadAllText(Path.Combine(RepositoryLayout.RepositoryRoot, GenerationBFolder, "SimmsJsonProfile.cs"));
        var dialect = File.ReadAllText(Path.Combine(RepositoryLayout.RepositoryRoot, "backend/src/Platform.GameHost/Realtime/Dialects/SimmsJsonSocketDialect.cs"));
        // The URIs the profile hands the client (server_vg; configLivestream since Live L4a) are the paths the game host's dialect serves.
        var named = Regex.Matches(profile, @"origin\.Wss\(""(/ws/[a-z-]+)""\)").Select(m => m.Groups[1].Value).Order(StringComparer.Ordinal).ToList();
        var spoken = Regex.Matches(Regex.Match(dialect, @"Served = new\[\] \{([^}]*)\}").Groups[1].Value, @"""([a-z-]+)""")
            .Select(m => "/ws/" + m.Groups[1].Value).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(3, named.Count);
        Assert.Equal(named, spoken);

        // The Live socket's zone the profile names is the one the dialect serves where the Dual zone is: the api does not reference the
        // wire's project, so the profile writes it as a literal (Live L4a; HOP-DONG-LIVE.md §1.1).
        var wire = File.ReadAllText(Path.Combine(RepositoryLayout.RepositoryRoot, "backend/src/Platform.Protocol/Live/LiveGenerationBWire.cs"));
        var liveZone = Regex.Match(wire, @"public const string Zone = ""([A-Za-z0-9]+)"";").Groups[1].Value;
        Assert.Equal("MiniGame2", liveZone);
        Assert.Contains($"[\"zoneNameLiveGames\"] = \"{liveZone}\",", profile, StringComparison.Ordinal);
        Assert.Contains("wireZone == LiveGenerationBWire.Zone ? SocketSession.DualZone", dialect, StringComparison.Ordinal);

        // The C5 tables' two sockets (C7a; THIET-KE-C5-DOI-B.md §2.10): c5Config names them by C5Paths, the constants the game host maps
        // (C5LiveHosting's SocketPath and ChatPath), each URL with its bundle's marks after it.
        var paths = File.ReadAllText(Path.Combine(RepositoryLayout.RepositoryRoot, "backend/src/Platform.Infrastructure/Games/Live/Shell/C5BundleCatalog.cs"));
        string C5Path(string name) => Regex.Match(paths, $@"public const string {name} = ""(/ws/[a-z0-9-]+)"";").Groups[1].Value;
        List<string> c5 = [C5Path("GameSocket"), C5Path("ChatSocket")];
        Assert.Equal(["/ws/c5-live", "/ws/c5-chat"], c5);
        Assert.Contains("[\"wsGame\"] = origin.Wss(C5Paths.GameSocket) + \"?token={{token}}&tableId={{tableId}}\",", profile, StringComparison.Ordinal);
        Assert.Contains("[\"urlSocketChat\"] = origin.Wss(C5Paths.ChatSocket) + \"?access_token={{token}}&room_id=\" + table.ChatRoom,", profile, StringComparison.Ordinal);
        var hosting = File.ReadAllText(Path.Combine(RepositoryLayout.RepositoryRoot, "backend/src/Platform.GameHost/Games/Live/C5/C5LiveHosting.cs"));
        Assert.Contains("public const string SocketPath = C5Paths.GameSocket;", hosting, StringComparison.Ordinal);
        Assert.Contains("public const string ChatPath = C5Paths.ChatSocket;", hosting, StringComparison.Ordinal);
        Assert.Contains("app.Map(SocketPath, ServeAsync)", hosting, StringComparison.Ordinal);
        Assert.Contains("app.Map(ChatPath, ServeChatAsync)", hosting, StringComparison.Ordinal);

        var door = ReadLines("deploy/portal/Caddyfile");
        var routed = Assert.Single(door, l => l.StartsWith("@genbSockets path ", StringComparison.Ordinal))["@genbSockets path ".Length..]
            .Split(' ', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(named.Concat(c5).Order(StringComparer.Ordinal), routed);
        // As Sunwin's /ws/*: the colours' shared alias, sockets kept past a reload, small copy buffers, the browser's address alone.
        var block = BlockAt(door, door.IndexOf("handle @genbSockets {"));
        Assert.Contains("name gamehost", block);
        Assert.Contains("port 8080", block);
        Assert.Contains("stream_close_delay 5m", block);
        Assert.Contains("stream_buffer_size 4KiB", block);
        Assert.Contains("header_up X-Forwarded-For {client_ip}", block);
        Assert.DoesNotContain(block, l => l.Contains("api:8080", StringComparison.Ordinal));
    }

    /// <summary>
    /// The picture inside the TV of Live Tài Xỉu and Live Xóc Đĩa (docs/cong/go88/HOP-DONG-LIVE.md §6), the one page of the site that runs an
    /// outside script: under a policy of its own it has no origin, and reaches the two hosts its script names and no other. Before @genbRest,
    /// which covers its path too and would leave it the site's policy.
    /// </summary>
    [Fact]
    public void The_portal_door_gives_the_tvs_picture_a_policy_of_its_own_with_no_origin_and_the_two_hosts_its_script_names()
    {
        var door = ReadLines("deploy/portal/Caddyfile");
        Assert.Equal(LiveTvPath + "picture.html", Assert.Single(door, l => l.StartsWith("@genbTvPicture path ", StringComparison.Ordinal))["@genbTvPicture path ".Length..]);
        var at = door.IndexOf("handle @genbTvPicture {");
        Assert.True(at >= 0 && at < door.IndexOf("handle @genbRest {"), "The door asks @genbRest before the TV's picture.");
        var block = BlockAt(door, at);
        Assert.Equal(2, block.Count);
        Assert.Equal("import upstream api:8080", block[1]);
        var policy = Regex.Match(block[0], @"^header Content-Security-Policy ""([^""]+)""$").Groups[1].Value.Split("; ")
            .ToDictionary(d => d.Split(' ')[0], d => string.Join(' ', d.Split(' ').Skip(1)), StringComparer.Ordinal);
        // allow-same-origin beside allow-scripts would hand the outside script this site's storage, its cookies and the client's page.
        Assert.Equal("allow-scripts", policy["sandbox"]);
        Assert.Equal("'none'", policy["default-src"]);

        var script = File.ReadAllText(Path.Combine(RepositoryLayout.RepositoryRoot, GenerationBFolder, "LiveTv/picture.js"));
        string Named(string name) => new Uri(Regex.Match(script, $@"const {name} = ""([^""]+)"";").Groups[1].Value).GetLeftPart(UriPartial.Authority);
        Assert.Equal("https://{$PLATFORM_SITE_HOST} " + Named("PLAYER"), policy["script-src"]);
        Assert.Equal(Named("SERVER"), policy["connect-src"]);

        // And the frame itself, whatever its page's headers: a browser that dropped them would still give it no origin.
        var tv = File.ReadAllText(Path.Combine(RepositoryLayout.RepositoryRoot, GenerationBFolder, "LiveTv/tv.js"));
        Assert.Contains("frame.setAttribute(\"sandbox\", \"allow-scripts\");", tv, StringComparison.Ordinal);
    }

    /// <summary>
    /// The C5 tables' ranking (C6b; docs/cong/THIET-KE-C5-DOI-B.md §2.9, Q4): the "Tổng thắng" the popup asks under the api's ranking root for a
    /// C5 table's id goes to the game host, whose route (C5GenerationBRanking.cs) it is — before @genbRest, which covers it too. Its jackpot tab
    /// (SimmsJsonRest.JackpotTabGames) stays the api's.
    /// </summary>
    [Fact]
    public void The_portal_door_sends_the_c5_tables_wins_tab_to_the_game_host_and_leaves_their_jackpot_tab_to_the_api()
    {
        var ranking = File.ReadAllText(Path.Combine(RepositoryLayout.RepositoryRoot, "backend/src/Platform.GameHost/Games/Live/C5/C5GenerationBRanking.cs"));
        // The game host's one route, up to its page: the api's ranking path, then the page a C5 table's own id (lctp_*).
        var routes = Regex.Matches(ranking, @"public const string \w+Route = ""(/[^""{]+)\{page\}[^""]*"";").Select(m => m.Groups[1].Value + "lctp_*").ToList();
        Assert.Equal([RankingWinsPath + "/lctp_*"], routes);

        var door = ReadLines("deploy/portal/Caddyfile");
        var routed = Assert.Single(door, l => l.StartsWith("@c5Ranking path ", StringComparison.Ordinal))["@c5Ranking path ".Length..]
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(routes, routed);
        var block = BlockAt(door, door.IndexOf("handle @c5Ranking {"));
        Assert.Contains("name gamehost", block);
        Assert.Contains("port 8080", block);
        Assert.Contains("header_up X-Forwarded-For {client_ip}", block);
        Assert.DoesNotContain(block, l => l.Contains("api:8080", StringComparison.Ordinal));

        // @genbRest covers this path too (/api/history/*): the door serves the first handle that matches, so this one comes first.
        var rest = Assert.Single(door, l => l.StartsWith("@genbRest path ", StringComparison.Ordinal))["@genbRest path ".Length..]
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Assert.Contains(rest, route => Covers(route, RankingWinsPath + "/lctp_sicbo_77783/daily/win"));
        Assert.Contains(rest, route => Covers(route, RankingJackpotsPath + "/lctp_sicbo_77782/daily"));
        Assert.True(door.IndexOf("handle @c5Ranking {") < door.IndexOf("handle @genbRest {"), "The door asks @genbRest before the C5 ranking.");
    }

    /// <summary>
    /// Bắn Cá 2400 (B5.1; docs/cong/go88/HOP-DONG-BAN-CA.md §1.1, §7): its one socket — the lobby and the desks — and its jackpot history go to
    /// the game host, which maps them, and no handle the door asks before them takes either path.
    /// </summary>
    [Fact]
    public void The_portal_door_sends_the_fishs_socket_and_jackpot_history_to_the_game_host_and_no_handle_before_takes_them()
    {
        // The two paths, from the code that serves them: the socket's (BanCaWire.Path: the lobby's, and 1006's url for the desks, written
        // from the Host the game host is asked with) and the gen B version's jackpot history (the wire the game host's dialect hands it).
        var wire = File.ReadAllText(Path.Combine(RepositoryLayout.RepositoryRoot, "backend/src/Platform.Protocol/BanCa/BanCaWire.cs"));
        var version = File.ReadAllText(Path.Combine(RepositoryLayout.RepositoryRoot, "backend/src/Platform.GameHost/Games/BanCa/HaiThan/BanCaHaiThanWire.cs"));
        List<string> fish =
        [
            Regex.Match(wire, @"public const string Path = ""(/[^""]+)"";").Groups[1].Value,
            Regex.Match(version, @"public string JackpotHistoryPath => ""(/[^""]+)"";").Groups[1].Value,
        ];
        Assert.Equal(["/ws/banca", "/jackpothistory/fish"], fish);
        var hosting = File.ReadAllText(Path.Combine(RepositoryLayout.RepositoryRoot, "backend/src/Platform.GameHost/Games/BanCa/BanCaHosting.cs"));
        Assert.Contains("app.Map(BanCaWire.Path, ServeAsync)", hosting, StringComparison.Ordinal);
        Assert.Contains("app.MapGet(app.Services.GetRequiredService<IBanCaDialect>().Wire.JackpotHistoryPath, BanCaRest.JackpotsAsync)", hosting, StringComparison.Ordinal);
        Assert.Contains("var deskUrl = $\"wss://{http.Request.Host.ToUriComponent()}{BanCaWire.Path}\";", hosting, StringComparison.Ordinal);

        var door = ReadLines("deploy/portal/Caddyfile");
        var routed = Assert.Single(door, l => l.StartsWith("@genbFish path ", StringComparison.Ordinal))["@genbFish path ".Length..]
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(fish, routed);
        // As the profile's sockets: the colours' shared alias, sockets kept past a reload, small copy buffers, the browser's address alone.
        var at = door.IndexOf("handle @genbFish {");
        var block = BlockAt(door, at);
        Assert.Contains("name gamehost", block);
        Assert.Contains("port 8080", block);
        Assert.Contains("stream_close_delay 5m", block);
        Assert.Contains("stream_buffer_size 4KiB", block);
        Assert.Contains("header_up X-Forwarded-For {client_ip}", block);
        Assert.DoesNotContain(block, l => l.Contains("api:8080", StringComparison.Ordinal));
        // The game host writes 1006's url from the Host: a proxy that rewrote it would hand the client the container's name.
        Assert.DoesNotContain(block, l => l.StartsWith("header_up Host", StringComparison.Ordinal));

        // The door serves the first handle that matches, in the order the file writes them (caddy adapt of this Caddyfile keeps it, B5.1):
        // no handle written before this one may take either path — a prefix in @genbRest's (/ws/*, /jackpothistory/*) would send them to
        // the api. A handle the reading cannot place (no matcher, a matcher of another kind) fails it.
        var site = door.IndexOf("http://:8080 {");
        Assert.True(site >= 0 && site < at, "@genbFish is not in the game site.");
        var matchers = BlockAt(door, site).Select(l => Regex.Match(l, @"^(@\w+) path (.+)$")).Where(m => m.Success)
            .ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        var before = new List<string>();
        foreach (var line in door.Skip(site + 1).Take(at - site - 1).Where(l => Regex.IsMatch(l, @"^(handle|handle_path|route)\b")))
        {
            var named = Regex.Match(line, @"^handle (@\w+) \{$");
            var inline = Regex.Match(line, @"^(?:handle|handle_path|route) (/\S*) \{$");
            var routes = named.Success && matchers.TryGetValue(named.Groups[1].Value, out var paths) ? paths
                : inline.Success ? [inline.Groups[1].Value] : null;
            Assert.True(routes is not null, $"The door asks a handle it cannot read before @genbFish: {line}");
            Assert.False(routes.Any(route => fish.Any(path => Takes(route, path))), $"{line} takes the fish's paths before @genbFish.");
            before.Add(line);
        }

        // The reading saw the handles the file writes before it.
        Assert.Equal(["handle @publicHealth {", "handle @c5Ranking {", "handle @genbTvPicture {", "handle @genbRest {", "handle @genbSockets {"], before);
    }

    /// <summary>
    /// Whether a Caddy path matcher <paramref name="route"/> takes <paramref name="path"/>, as Caddy reads one, whatever the case: the same path, a
    /// prefix ending in <c>*</c>, a suffix after one, a part between two; a <c>*</c> elsewhere fails the reading.
    /// </summary>
    private static bool Takes(string route, string path)
    {
        var inner = route.Trim('*');
        Assert.False(inner.Contains('*', StringComparison.Ordinal), $"The door's {route} is a pattern this reading does not place.");
        return (route.StartsWith('*'), route.EndsWith('*')) switch
        {
            (true, true) => path.Contains(inner, StringComparison.OrdinalIgnoreCase),
            (false, true) => path.StartsWith(inner, StringComparison.OrdinalIgnoreCase),
            (true, false) => path.EndsWith(inner, StringComparison.OrdinalIgnoreCase),
            _ => string.Equals(route, path, StringComparison.OrdinalIgnoreCase),
        };
    }

    [Fact]
    public void A_portal_keeps_sign_up_closed_as_production_does_and_its_env_file_cannot_open_it()
    {
        // Production's switch: one line, a literal — no ${…} a .env could fill — in the variables every host merges (app-env), the api's
        // among them. A host without the key treats sign-up as open (IdentityOptions.RegistrationOpen).
        var production = File.ReadAllLines(Path.Combine(RepositoryLayout.RepositoryRoot, "deploy/compose.yml"));
        var at = Array.FindIndex(production, l => l.Contains("Identity__RegistrationOpen:", StringComparison.Ordinal));
        Assert.True(at >= 0, "compose.yml does not name Identity__RegistrationOpen.");
        Assert.Equal("    Identity__RegistrationOpen: \"false\"", production[at]);
        Assert.Single(production, l => l.Contains("Identity__RegistrationOpen:", StringComparison.Ordinal));
        var anchor = Array.IndexOf(production, "  environment: &app-env");
        Assert.True(anchor >= 0 && anchor < at, "The switch is not under app-env.");
        Assert.True(production.Skip(anchor + 1).Take(at - anchor - 1).All(l => l.Length == 0 || l.StartsWith("    ", StringComparison.Ordinal)), "The switch is not under app-env.");
        Assert.Contains("      <<: *app-env", ServiceBlock(production, "api"));

        // A portal renders compose.yml with its overlays (compose.portal.yml, compose.relay.yml): environments are merged key by key, so the
        // switch stays unless an overlay names it or replaces an environment whole.
        foreach (var overlay in new[] { "deploy/compose.portal.yml", "deploy/compose.relay.yml" })
        {
            var lines = File.ReadAllLines(Path.Combine(RepositoryLayout.RepositoryRoot, overlay));
            Assert.NotEmpty(lines);
            Assert.DoesNotContain(lines, l => l.Contains("RegistrationOpen", StringComparison.Ordinal));
            Assert.DoesNotContain(lines, l => Regex.IsMatch(l, @"^\s+environment:\s*!(override|reset)\b"));
        }

        // The portal's api takes that same environment — by the alias alone, or merged under keys of its own (Identity__CaptchaColourShare).
        var portalApi = ServiceBlock(File.ReadAllLines(Path.Combine(RepositoryLayout.RepositoryRoot, "deploy/compose.portal.yml")), "api");
        Assert.Contains(portalApi, line => line is "    environment: *portal-app-env" or "      <<: *portal-app-env");
    }

    /// <summary>Whether a Caddy path matcher <paramref name="route"/> takes <paramref name="path"/>: the same path, or a prefix ending in <c>/*</c>.</summary>
    private static bool Covers(string route, string path) =>
        route == path || (route.EndsWith("/*", StringComparison.Ordinal) && path.StartsWith(route[..^1], StringComparison.Ordinal));
}
