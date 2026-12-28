using System.Text.RegularExpressions;

namespace Platform.Architecture.Tests;

/// <summary>
/// The public origin is written in three places that must agree, or the client fails silently: the api's
/// <c>Platform__PublicOrigin</c> (get-bid builds every <c>wss://host/ws/…</c> URL from it), the Caddy site address
/// (certificate and routes), and the CSP <c>connect-src</c> (the browser refuses a WebSocket host it does not list).
/// The Caddyfile takes both of its from <c>PLATFORM_SITE_HOST</c>, so each stack — production (deploy/compose.yml) and
/// staging (deploy/compose.staging.yml, an overlay of it) — sets the host twice, and the two must agree.
/// </summary>
public sealed partial class DeployConsistencyTests
{
    private const string OriginKey = "Platform__PublicOrigin:";
    private const string SiteHostKey = "PLATFORM_SITE_HOST:";

    [Theory]
    [InlineData("deploy/compose.yml", "varder4.online")]
    [InlineData("deploy/compose.staging.yml", "staging.platform.internal")]
    public void Each_stack_gives_its_api_and_its_caddy_the_same_public_host(string composeFile, string expectedHost)
    {
        var compose = ReadLines(composeFile);

        var origin = Assert.Single(compose, l => l.StartsWith(OriginKey, StringComparison.Ordinal))[OriginKey.Length..].Trim().Trim('"');
        var siteHost = Assert.Single(compose, l => l.StartsWith(SiteHostKey, StringComparison.Ordinal))[SiteHostKey.Length..].Trim().Trim('"');

        Assert.Equal(expectedHost, new Uri(origin, UriKind.Absolute).Authority);
        Assert.Equal(expectedHost, siteHost);
    }

    [Fact]
    public void The_caddy_site_address_and_the_csp_wss_host_both_come_from_the_site_host()
    {
        var caddyfile = ReadLines("deploy/caddy/Caddyfile");

        Assert.Contains("{$PLATFORM_SITE_HOST} {", caddyfile);
        // The admin site (admin.{$PLATFORM_SITE_HOST}) carries its own CSP with no wss connect-src; this invariant is
        // about the player site's WebSocket host, so match the one CSP that lists a wss origin.
        var csp = Assert.Single(
            caddyfile,
            l => l.StartsWith("Content-Security-Policy ", StringComparison.Ordinal)
                && l.Contains("connect-src 'self' wss://", StringComparison.Ordinal));
        Assert.Contains(" connect-src 'self' wss://{$PLATFORM_SITE_HOST};", csp, StringComparison.Ordinal);
        // No host written out in the configuration itself: the stack decides it, in one place.
        Assert.DoesNotContain(caddyfile, l => !l.StartsWith('#') && l.Contains("varder4", StringComparison.Ordinal));
    }

    [Fact]
    public void The_player_site_frames_itself_and_https_pages_and_opens_nothing_else_for_them()
    {
        // C3a.2 (the owner's choice (c), 13/11): the live games' video plays on the operator's own https page, on a domain that
        // rotates, in an iframe. frame-src allows exactly that — not http:, not any host written out — and it is the ONLY
        // directive opened for it: the framed page runs under its own CSP, so scripts, connections and media stay ours alone.
        var csp = Directives(Assert.Single(
            ReadLines("deploy/caddy/Caddyfile"),
            l => l.StartsWith("Content-Security-Policy ", StringComparison.Ordinal)
                && l.Contains("connect-src 'self' wss://", StringComparison.Ordinal)));

        Assert.Equal("'self' https:", csp["frame-src"]);
        Assert.Equal("'self'", csp["default-src"]);
        Assert.Equal("'self'", csp["media-src"]);
        Assert.Equal("'self' wss://{$PLATFORM_SITE_HOST}", csp["connect-src"]);
        Assert.Equal("'self' 'unsafe-eval' 'wasm-unsafe-eval'", csp["script-src"]);
        Assert.Equal("'none'", csp["worker-src"]);
        Assert.Equal("'none'", csp["object-src"]);
        Assert.Equal("'self'", csp["frame-ancestors"]);
        Assert.False(csp.ContainsKey("child-src"));
    }

    [Fact]
    public void The_live_dashboard_is_its_own_site_in_the_repository_and_carries_none_of_the_clients_csp()
    {
        // A deploy checks the repository out with --force: a site written on the VPS only is removed by it (the dashboard died so,
        // 10/11). So the dashboard's block is here, on the stack's host, proxied to the live monitor — and, being its own site, it
        // takes none of the player site's headers: no CSP of the client (frame-src https:) reaches it.
        var caddyfile = ReadLines("deploy/caddy/Caddyfile");
        var start = caddyfile.FindIndex(l => l == "livestream.{$PLATFORM_SITE_HOST} {");
        Assert.True(start >= 0, "no livestream.{$PLATFORM_SITE_HOST} site in the Caddyfile");
        var block = BlockAt(caddyfile, start);

        Assert.Contains("reverse_proxy live-monitor:8899 {", block);
        Assert.Contains("Strict-Transport-Security \"max-age=31536000\"", block);
        Assert.Contains("header -Server", block);
        Assert.DoesNotContain(block, l => l.StartsWith("Content-Security-Policy", StringComparison.Ordinal));
        Assert.Single(caddyfile, l => l.StartsWith("livestream.", StringComparison.Ordinal));
    }

    [Fact]
    public void Only_caddy_of_sunwins_stack_joins_platform_edge_and_no_stack_rendered_with_staging_does()
    {
        // The portals' front door (docs/cong/KE-HOACH-HITCLUB-GO88.md §3.5). Docker's DNS answers a container on two networks from either, and a
        // Compose container on both resolves from platform-edge first (its name sorts first; measured 12/12): a service of Sunwin's there would
        // answer a portal door's own upstream names, as a portal's api there would answer Sunwin caddy's `api` (deploy/scripts/portal-guard.py
        // holds the portals' side). So platform-edge, named once here, carries caddy alone; and every stack rendered with compose.staging.yml —
        // staging, the drills, the load runs — keeps its caddy off it.
        var compose = File.ReadAllLines(Path.Combine(RepositoryLayout.RepositoryRoot, "deploy/compose.yml"));
        var networks = Array.IndexOf(compose, "networks:");
        Assert.True(networks > 0, "no top-level networks: in deploy/compose.yml");
        Assert.Equal(["  backend:", "  edge:", "    name: platform-edge"],
            compose.Skip(networks + 1).Where(l => l.Length > 0 && !l.TrimStart().StartsWith('#')).ToArray());

        Assert.Equal(["caddy"], ServicesNaming(compose, "edge"));
        Assert.Contains("    networks: [backend, edge]", ServiceBlock(compose, "caddy"));

        var staging = File.ReadAllLines(Path.Combine(RepositoryLayout.RepositoryRoot, "deploy/compose.staging.yml"));
        Assert.Contains("    networks: !override", ServiceBlock(staging, "caddy"));
        Assert.Empty(ServicesNaming(staging, "edge"));
    }

    [Fact]
    public void Each_portal_site_reaches_its_own_door_and_takes_none_of_the_player_sites_headers()
    {
        // Sunwin's caddy terminates TLS for every portal's two domains — the game site <portal>.<host> and the admin admin<portal>.<host> — and
        // hands them to that portal's door: :8080 the game, :8081 the admin. The door sets their headers; a CSP of Sunwin's here would be the
        // wrong client's. The door's own Caddyfile writes no access log either: the client's credentials ride in queries.
        var caddyfile = ReadLines("deploy/caddy/Caddyfile");
        var site = new Regex(@"^(admin)?([a-z][a-z0-9]{1,31})\.\{\$PLATFORM_SITE_HOST\} \{$");
        var portals = new List<string>();
        for (var at = 0; at < caddyfile.Count; at++)
        {
            var match = site.Match(caddyfile[at]);
            if (!match.Success || match.Groups[2].Value is "www" or "livestream" || (match.Groups[1].Success is false && match.Groups[2].Value == "admin"))
            {
                continue;
            }

            var portal = match.Groups[2].Value;
            var port = match.Groups[1].Success ? 8081 : 8080;
            Assert.Equal([$"import portal_door {portal}-door:{port}"], BlockAt(caddyfile, at));
            portals.Add(match.Groups[1].Value + portal);
        }

        Assert.Equal(["admingo88", "adminhitclub", "go88", "hitclub"], portals.Order(StringComparer.Ordinal));
        var snippet = BlockAt(caddyfile, caddyfile.IndexOf("(portal_door) {"));
        Assert.Contains("reverse_proxy {args[0]} {", snippet);
        Assert.DoesNotContain(snippet, l => l.StartsWith("Content-Security-Policy", StringComparison.Ordinal) || l.StartsWith("header {", StringComparison.Ordinal));

        var door = ReadLines("deploy/portal/Caddyfile");
        Assert.Contains("auto_https off", door);
        Assert.Contains("header_up X-Forwarded-For {client_ip}", door);
        Assert.DoesNotContain(door, l => !l.StartsWith('#') && Regex.IsMatch(l, @"^log(\s|\{|$)"));
    }

    /// <summary>The services of a compose file whose block names <paramref name="network"/> among its networks (a list or a key).</summary>
    private static List<string> ServicesNaming(string[] compose, string network)
    {
        var naming = new List<string>();
        foreach (var service in ServiceNames(compose))
        {
            var block = ServiceBlock(compose, service);
            if (block.Any(l => !l.TrimStart().StartsWith('#')
                && (Regex.IsMatch(l, $@"^\s+networks:\s*\[[^\]]*\b{network}\b") || Regex.IsMatch(l, $@"^\s+{network}:\s*(\{{\}})?$"))))
            {
                naming.Add(service);
            }
        }

        return naming;
    }

    private static IEnumerable<string> ServiceNames(string[] compose)
    {
        var inServices = false;
        foreach (var line in compose)
        {
            if (line.Length > 0 && line[0] is not (' ' or '#'))
            {
                inServices = line == "services:";
            }
            else if (inServices && Regex.Match(line, @"^  ([a-z][a-z0-9-]*):\s*(&\S+)?$") is { Success: true } service)
            {
                yield return service.Groups[1].Value;
            }
        }
    }

    /// <summary>The lines of a service's block under <c>services:</c>, untrimmed, up to the next service or top-level key.</summary>
    private static List<string> ServiceBlock(string[] compose, string service)
    {
        var start = Array.FindIndex(compose, l => Regex.IsMatch(l, $@"^  {Regex.Escape(service)}:\s*(&\S+)?$"));
        Assert.True(start >= 0, $"no service {service}");
        return [.. compose.Skip(start + 1).TakeWhile(l => l.Length == 0 || l.StartsWith("   ", StringComparison.Ordinal) || l.StartsWith("  #", StringComparison.Ordinal))];
    }

    /// <summary>The lines of the site whose opening line is at <paramref name="start"/>, nested blocks included (lines are trimmed).</summary>
    private static List<string> BlockAt(List<string> lines, int start)
    {
        var block = new List<string>();
        var depth = 1;
        foreach (var line in lines.Skip(start + 1))
        {
            depth += line.EndsWith('{') ? 1 : line == "}" ? -1 : 0;
            if (depth == 0)
            {
                return block;
            }

            block.Add(line);
        }

        throw new InvalidOperationException("The site block is not closed.");
    }

    private static Dictionary<string, string> Directives(string headerLine)
    {
        var value = headerLine["Content-Security-Policy ".Length..].Trim().Trim('"');
        return value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(d => d.Split(' ', 2))
            .ToDictionary(d => d[0], d => d.Length > 1 ? d[1] : "", StringComparer.Ordinal);
    }

    [Fact]
    public void Slow_statements_are_logged_without_their_bind_parameters()
    {
        // log_min_duration_statement logs a slow statement with every bind parameter by default: a sign-up INSERT that
        // waits on a racing one would write a password hash and an IP into the PostgreSQL log (review round 3).
        var compose = ReadLines("deploy/compose.yml");

        Assert.Contains("- log_min_duration_statement=500", compose);
        Assert.Contains("- log_parameter_max_length=0", compose);
    }

    [Fact]
    public void Statement_statistics_are_loaded_without_role_statements_and_the_diagnostic_logs_are_on()
    {
        // docs/THIET-KE-VONG-DOI-DU-LIEU.md §8 #10-#11: pg_stat_statements needs its library loaded at start (V503 only creates the
        // extension), and must not keep the migrator's ALTER ROLE ... PASSWORD, which a tracked utility statement would.
        var compose = ReadLines("deploy/compose.yml");

        Assert.Contains("- shared_preload_libraries=pg_stat_statements", compose);
        Assert.Contains("- pg_stat_statements.track_utility=off", compose);
        Assert.Contains("- track_io_timing=on", compose);
        Assert.Contains("- log_temp_files=64MB", compose);
        Assert.Contains("- log_autovacuum_min_duration=1s", compose);
        Assert.Contains("- log_lock_waits=on", compose);
    }

    [Fact]
    public void The_worker_opens_the_seeds_Sunwin_sockets_only_when_the_VPS_says_so()
    {
        // The upstream feeds only the newest socket of a token and mutes the others while they stay open (prod, 2026-11-12):
        // ONE process holds the seed's Sunwin sockets (docs/THIET-KE-LIVE.md §4.7), so the worker's are off unless the VPS
        // .env turns them on — once the live monitor no longer opens its own. Exactly one such line, defaulting to off.
        var compose = ReadLines("deploy/compose.yml");

        var sunwin = Assert.Single(compose, l => l.StartsWith("Live__Sunwin__Enabled:", StringComparison.Ordinal));
        Assert.Equal("Live__Sunwin__Enabled: \"${LIVE_SUNWIN_ENABLED:-false}\"", sunwin);
    }

    [Fact]
    public void The_worker_keeps_the_video_tickets_only_when_the_VPS_says_so()
    {
        // C3a.2: the broker mints the nine games' Dealer-video tickets upstream; off unless the VPS .env turns it on (the lead, once
        // the owner says so). Exactly one such line, defaulting to off.
        var video = Assert.Single(ReadLines("deploy/compose.yml"), l => l.StartsWith("Live__Video__Enabled:", StringComparison.Ordinal));
        Assert.Equal("Live__Video__Enabled: \"${LIVE_VIDEO_ENABLED:-false}\"", video);
    }

    [Fact]
    public void The_relay_override_makes_the_worker_a_receiver_with_every_operator_switch_off_and_production_names_no_mode()
    {
        // A relay's receiving server (docs/THIET-KE-NGUON-LIVE-CHUNG.md §11): deploy/compose.relay.yml over the production stack. Its worker
        // in Relay mode, each operator switch off by name (the lead's review of step 4), the source and the key from that server's .env alone;
        // 435 closing a second earlier, on both colours (Q-R2). Production names no mode — Off — and no relay setting.
        var relay = ReadLines("deploy/compose.relay.yml");
        foreach (var line in new[]
                 {
                     "Live__Mode: \"Relay\"", "Live__Enabled: \"false\"", "Live__Sunwin__Enabled: \"false\"", "Live__Video__Enabled: \"false\"",
                     "Live__Relay__Url: \"${LIVE_RELAY_URL:?LIVE_RELAY_URL is not set}\"", "Live__Relay__Key: \"${LIVE_RELAY_KEY:?LIVE_RELAY_KEY is not set}\"",
                     "Live__Betting__Games__435__CloseMargin: \"00:00:04\"",
                 })
        {
            Assert.Single(relay, l => l == line);
        }

        Assert.Equal("environment: &relay-gamehost", relay[relay.IndexOf("gamehost-blue:") + 1]);
        Assert.Equal("environment: *relay-gamehost", relay[relay.IndexOf("gamehost-green:") + 1]);
        Assert.DoesNotContain(relay, l => l.StartsWith("Live__", StringComparison.Ordinal) && l.Contains("${LIVE_ENABLED", StringComparison.Ordinal));

        var production = ReadLines("deploy/compose.yml");
        Assert.Contains("Live__Enabled: \"${LIVE_ENABLED:-false}\"", production);
        Assert.DoesNotContain(production, l => l.StartsWith("Live__Mode:", StringComparison.Ordinal) || l.StartsWith("Live__Relay__", StringComparison.Ordinal));
    }

    [Fact]
    public void Deploy_and_switch_ask_which_stack_the_server_runs_before_they_change_anything_and_hand_compose_its_answer()
    {
        // deploy/scripts/relay-role.sh decides — a receiver (LIVE_RELAY_URL in its .env) runs deploy/compose.relay.yml over the stack, every
        // other server the stack alone, the source naming a relay is refused — and tools/test_relay_role.py runs it every way. Here: both
        // scripts that run production's compose (deploy.sh, and through it a rollback; switch.sh) ask it before they take production's lock,
        // a deploy's first change, and hand its answer to every compose command; and the directory it looks into is the one whose seed
        // the worker mounts.
        foreach (var script in new[] { "deploy/scripts/deploy.sh", "deploy/scripts/switch.sh" })
        {
            var lines = ReadLines(script);
            var asked = lines.IndexOf("relay=\"$(bash deploy/scripts/relay-role.sh \"$ENV_FILE\" \"${PLATFORM_LIVE_MONITOR_DIR:-/opt/live-monitor}\")\"");
            Assert.True(asked >= 0, $"{script} does not ask relay-role.sh");
            Assert.True(asked < lines.IndexOf("lock=\"$HOME/deploy-state/production.lock\""), $"{script} asks after its first change");
            Assert.Equal(asked + 1, lines.IndexOf("read -r -a relay_files <<< \"$relay\""));
            Assert.Single(lines, l => l.Contains("-f deploy/compose.yml ${relay_files[@]+\"${relay_files[@]}\"} --env-file \"$ENV_FILE\"", StringComparison.Ordinal));
            Assert.DoesNotContain(lines, l => l.Contains("-f deploy/compose.yml --env-file", StringComparison.Ordinal));
        }

        Assert.Contains("source: /opt/live-monitor/seed", ReadLines("deploy/compose.yml"));
        var role = ReadLines("deploy/scripts/relay-role.sh");
        Assert.Contains("monitor=\"${2:-/opt/live-monitor}\"", role);
        Assert.Contains("echo \"-f deploy/compose.relay.yml\"", role);
        Assert.True(File.Exists(Path.Combine(RepositoryLayout.RepositoryRoot, "deploy/compose.relay.yml")));
    }

    [Fact]
    public void The_game_hosts_read_the_bot_settings_from_the_database_and_the_compose_file_sets_none_of_them()
    {
        // One source (docs/THIET-KE-QUAN-LY-BOT.md §5): the crowd's split and each game's chat, tips, top and guests a desk are the bot
        // settings in the database, edited on the admin page; a line left here would be dead — or, for Crowd:Uses, stop every game host
        // at start (BotSettingsCache). The masters (<Game>__Bots__Enabled) and Tài Xỉu's own (game 100 is
        // not in the settings) stay.
        var compose = ReadLines("deploy/compose.yml");

        Assert.Equal("BotSettings__Source: \"Database\"", Assert.Single(compose, l => l.StartsWith("BotSettings__", StringComparison.Ordinal)));
        Assert.Contains(compose, l => l.StartsWith("Sicbo__Bots__Enabled:", StringComparison.Ordinal));
        Assert.Contains("TaiXiu__Bots__ChatEnabled: \"true\"", compose);
        var settings = new Regex(@"^(Crowd__\w+|\w+__(ChatEnabled|ChatPerMinute|VirtualTopEnabled|TopEnabled|TipEverySeconds|TipsPerMinute|MostPerDesk)):");
        Assert.DoesNotContain(compose, l => settings.IsMatch(l) && !l.StartsWith("TaiXiu__Bots__ChatEnabled:", StringComparison.Ordinal));

        // A portal's overlay the same: the generation-B games' masters — Xóc Đĩa 2009's on (its house rooms' guests, V802's row),
        // Bầu Cua 2012's (V981's), Bát Môn 601's (V985's), Tam Hoa 602's (V1130's), Hắc Hồng 610's (V921's), Aviator Classic 2506's (V990's), Live Tài Xỉu 2305's and Live
        // Xóc Đĩa 2306's (V810's), Siêu Tốc MD5 2303's (V845's), Đào Vàng 607's (V881's), Number Game 609's (V901's), Cò Quay Nga 611's
        // (V931's), Long Tu 612's (V942's), Bầu Cua Mini 4012's (V912's), Sicbo Dragon
        // 2407's (V1006's), Sicbo Super 3407's (V1010's), Baccarat Classic 2420's (V1041's), Rồng Hổ Ktek 2507's (V1076's),
        // Xì Dách 2422's (V1125's), Keno 2415's (V1126's) — and no knob.
        var portal = ReadLines("deploy/compose.portal.yml");
        Assert.Contains("XocDia__SevenGates__Bots__Enabled: \"true\"", portal);
        Assert.Contains("BauCua__FourReels__Bots__Enabled: \"true\"", portal);
        Assert.Contains("BauCua__Bonus__Bots__Enabled: \"true\"", portal);
        Assert.Contains("BauCua__Mini__Bots__Enabled: \"true\"", portal);
        Assert.Contains("BatMon__Bots__Enabled: \"true\"", portal);
        Assert.Contains("TamHoa__Bots__Enabled: \"true\"", portal);
        Assert.Contains("HacHong__Bots__Enabled: \"true\"", portal);
        Assert.Contains("Aviator__Classic__Bots__Enabled: \"true\"", portal);
        Assert.Contains("TaiXiu__LiveBigSmall__Bots__Enabled: \"true\"", portal);
        Assert.Contains("XocDia__LiveSevenGates__Bots__Enabled: \"true\"", portal);
        Assert.Contains("LoDe__Md5__Bots__Enabled: \"true\"", portal);
        Assert.Contains("NumberGame__Bots__Enabled: \"true\"", portal);
        Assert.Contains("DaoVang__Bots__Enabled: \"true\"", portal);
        Assert.Contains("RussianRoulette__Bots__Enabled: \"true\"", portal);
        Assert.Contains("LongTu__Bots__Enabled: \"true\"", portal);
        Assert.Contains("Sicbo__Dragon__Bots__Enabled: \"true\"", portal);
        Assert.Contains("Sicbo__Super__Bots__Enabled: \"true\"", portal);
        Assert.Contains("Baccarat__Classic__Bots__Enabled: \"true\"", portal);
        Assert.Contains("RongHo__Ktek__Bots__Enabled: \"true\"", portal);
        Assert.Contains("XiDach__AutoDrawTo21__Bots__Enabled: \"true\"", portal);
        Assert.Contains("Keno__TwentyOfEighty__Bots__Enabled: \"true\"", portal);
        Assert.DoesNotContain(portal, settings.IsMatch);
    }

    [Theory]
    [InlineData(601)]
    [InlineData(602)]
    [InlineData(610)]
    [InlineData(611)]
    [InlineData(2009)]
    [InlineData(2012)]
    [InlineData(2506)]
    [InlineData(4012)]
    public void The_portals_turn_on_a_table_s_jackpot_for_every_process_alike(int gameId)
    {
        // Xóc Đĩa 2009's "Hũ Phụng" (the lead, 2026-12-18), Bầu Cua 2012's, Bát Môn 601's and Aviator Classic 2506's (the owner,
        // 2026-12-26), Tam Hoa 602's, Hắc Hồng 610's, Cò Quay Nga 611's and Bầu Cua Mini 4012's (the lead, 2026-12-27): on in the portal's own map, which every process takes — the gamehost shows and closes it, the admin and the worker
        // pop it, the api names it — not in the hosts' map alone: a process that read it off would refuse what another one shows.
        var portal = ReadLines("deploy/compose.portal.yml");
        var opens = portal.IndexOf("x-portal-env: &portal-env");
        var ends = portal.FindIndex(opens + 1, l => l.StartsWith("x-", StringComparison.Ordinal) || l.StartsWith("services:", StringComparison.Ordinal));

        Assert.True(opens >= 0 && ends > opens);
        Assert.Contains($"Jackpot__Games__{gameId}__Enabled: \"true\"", portal.GetRange(opens, ends - opens));
        Assert.Single(portal, l => l.StartsWith($"Jackpot__Games__{gameId}__", StringComparison.Ordinal));
    }

    /// <summary>
    /// A jackpot decided at its round's close is told by its table, never by the api's public list, which would show the pool back at its seed
    /// seconds before the result: every jackpot a portal turns on but Tài Xỉu's (told masked there) is one of PublicJackpots' exceptions.
    /// </summary>
    [Fact]
    public void Every_jackpot_a_portal_turns_on_but_tai_xius_is_told_at_its_table_alone()
    {
        var on = ReadLines("deploy/compose.portal.yml")
            .Select(line => Regex.Match(line, @"^Jackpot__Games__(\d+)__Enabled: ""true""$"))
            .Where(match => match.Success)
            .Select(match => match.Groups[1].Value)
            .ToList();
        var alone = Assert.Single(
            ReadLines("backend/src/Platform.Api/ClientConfig/PublicJackpots.cs"), line => line.Contains("> ToldAtTheTableAlone = ", StringComparison.Ordinal));
        var told = Regex.Matches(alone, @"\b\d+\b").Select(match => match.Value).ToList();

        Assert.Contains("601", on);
        Assert.Contains("601", told);
        Assert.Equal(["100"], on.Except(told));
    }

    [Fact]
    public void The_daily_data_retention_is_off_until_the_lead_turns_it_on()
    {
        // The first pass is the lead's by hand — a dry run, then a real one — and only then the schedule (docs/THIET-KE-VONG-DOI-DU-LIEU.md
        // §6.1): the worker reads Retention:ScheduleEnabled from the VPS .env, false when it says nothing.
        Assert.Contains("Retention__ScheduleEnabled: \"${DATA_RETENTION_SCHEDULE_ENABLED:-false}\"", ReadLines("deploy/compose.yml"));
        Assert.Contains("# DATA_RETENTION_SCHEDULE_ENABLED=false", ReadLines("deploy/.env.example"));
    }

    [Fact]
    public void No_deployed_process_is_ever_allowed_fake_live_rounds()
    {
        // A fake Dealer round beside real ones would be taken for the newest (docs/THIET-KE-LIVE.md §6.5): LiveFakeFeed.Refusal lets one be
        // written only where Live:Fake:Allowed is set, and no compose file, nor the .env template, ever sets it.
        foreach (var file in new[] { "deploy/compose.yml", "deploy/compose.relay.yml", "deploy/.env.example" })
        {
            var lines = ReadLines(file);
            Assert.NotEmpty(lines);
            Assert.DoesNotContain(lines, l => l.Contains("Live__Fake", StringComparison.OrdinalIgnoreCase) || l.Contains("LIVE_FAKE", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void No_request_url_reaches_a_log_neither_caddys_access_log_nor_a_request_logging_middleware()
    {
        // Credentials ride in queries: the lobby's refresh token (GameHTTPNetwork.ts:353-354), the Sicbo socket's access token, the C5
        // live pages' agent tickets (?token=, ?access_token=; the lead's review of C3b, 2026-11-12, docs/THIET-KE-LIVE.md §6.2). Caddy
        // writes no access log — one would carry every request's URI — and no host uses a middleware that logs the query; the hosts'
        // own "Request starting" lines are held at Warning (PlatformLoggingTests).
        var caddyfile = ReadLines("deploy/caddy/Caddyfile");
        Assert.Contains(caddyfile, l => l.StartsWith("reverse_proxy api:8080", StringComparison.Ordinal));
        Assert.DoesNotContain(caddyfile, l => !l.StartsWith('#') && Regex.IsMatch(l, @"^log(\s|\{|$)"));

        var sources = Directory.EnumerateFiles(Path.Combine(RepositoryLayout.BackendRoot, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToList();
        Assert.Contains(sources, path => path.EndsWith("PlatformHostingExtensions.cs", StringComparison.Ordinal));
        Assert.Empty(sources.Where(path => Regex.IsMatch(File.ReadAllText(path), @"\b(UseHttpLogging|AddHttpLogging|UseW3CLogging|AddW3CLogging)\b"))
            .Select(RepositoryLayout.Relative));
    }

    [Fact]
    public void The_telegram_bot_key_reaches_the_admin_the_api_and_the_worker_and_never_a_game_host()
    {
        // The runtime role reads identity.telegram_bot.token_sealed, and the game hosts run as that role too: the key is what keeps the
        // players' bot token from them (docs/THIET-KE-XAC-MINH-SDT.md §6.1). It goes to the admin (seals), the api and the worker (open)
        // — never in the shared x-app anchor, never in a gamehost — and unset it is "" (the feature closed), not a refused start.
        Assert.Equal(["admin", "api", "worker"], HoldersOf("Telegram__BotKey", "TELEGRAM_BOT_KEY"));
        Assert.Contains("# TELEGRAM_BOT_KEY=", ReadLines("deploy/.env.example"));
    }

    [Fact]
    public void Only_the_api_gets_the_key_of_the_players_authenticators()
    {
        // As the bot's: the game hosts and the worker run as the role that reads identity.player_totp (V821), and no key of theirs opens it.
        Assert.Equal(["api"], HoldersOf("Identity__TotpKey", "IDENTITY_TOTP_KEY"));
        Assert.Contains("# IDENTITY_TOTP_KEY=", ReadLines("deploy/.env.example"));
    }

    /// <summary>The services of deploy/compose.yml a key goes to, each as <c>{setting}: "${VARIABLE:-}"</c>: optional, "" when unset.</summary>
    private static List<string> HoldersOf(string setting, string variable)
    {
        var lines = File.ReadAllLines(Path.Combine(RepositoryLayout.RepositoryRoot, "deploy/compose.yml"));
        var holders = new List<string>();
        string? top = null;
        string? service = null;
        foreach (var line in lines)
        {
            if (line.Length > 0 && line[0] is not (' ' or '#') && line.Contains(':', StringComparison.Ordinal))
            {
                top = line[..line.IndexOf(':', StringComparison.Ordinal)];
                service = null;
            }
            else if (top == "services" && line.StartsWith("  ", StringComparison.Ordinal) && line.Length > 2 && line[2] is not (' ' or '#')
                && line.TrimEnd().EndsWith(':'))
            {
                service = line.Trim().TrimEnd(':');
            }

            if (!line.TrimStart().StartsWith('#')
                && (line.Contains(setting, StringComparison.Ordinal) || line.Contains(variable, StringComparison.Ordinal)))
            {
                Assert.Equal($"{setting}: \"${{{variable}:-}}\"", line.Trim());
                holders.Add(service ?? top ?? "?");
            }
        }

        return [.. holders.Order(StringComparer.Ordinal)];
    }

    [Fact]
    public void The_lobby_banners_pictures_reach_the_api_and_the_default_banner_is_the_apis_not_the_releases()
    {
        // V530 (the owner 2026-11-27: banners changed at the admin, no client build): a banner's picture is served by the Api under
        // /api100/gameapi/public/banner/ — /api100/* is the Api's and no more specific handle takes that path elsewhere — and the client's
        // default banner, rs_domain + "static/sun_default_banner/" (BannerView.ts:218-256), by the Api too: its own handle, before the
        // release's file_server, so the admin changes it with no deploy. The paths are the Api's constants, written once.
        var caddyfile = ReadLines("deploy/caddy/Caddyfile");
        var api = File.ReadAllText(Path.Combine(RepositoryLayout.RepositoryRoot, "backend/src/Platform.Api/Lobby/LobbyEndpoints.Banners.cs"));
        Assert.Contains("public const string DefaultBannerPath = \"/rs/static/sun_default_banner/\";", api, StringComparison.Ordinal);
        Assert.Contains("public const string BannerPath = \"/api100/gameapi/public/banner/\";", api, StringComparison.Ordinal);

        Assert.Equal(["reverse_proxy api:8080"], ProxiesOf(caddyfile, "handle /rs/static/sun_default_banner/* {"));
        Assert.Equal(["reverse_proxy api:8080"], ProxiesOf(caddyfile, "handle /api100/* {"));
        Assert.DoesNotContain(caddyfile, l => l.StartsWith("handle /api100/gameapi/public/banner", StringComparison.Ordinal));
        Assert.DoesNotContain(caddyfile, l => l.StartsWith("handle /rs/static/* ", StringComparison.Ordinal) || l == "handle /rs/* {");
    }

    // The reverse_proxy lines of the handle that opens with <paramref name="opening"/>, up to its closing brace.
    private static List<string> ProxiesOf(List<string> caddyfile, string opening)
    {
        var at = caddyfile.IndexOf(opening);
        Assert.True(at >= 0, opening);
        return [.. caddyfile.Skip(at + 1).TakeWhile(l => l != "}").Where(l => l.StartsWith("reverse_proxy", StringComparison.Ordinal))];
    }

    private static List<string> ReadLines(string relativePath) =>
        [.. File.ReadAllLines(Path.Combine(RepositoryLayout.RepositoryRoot, relativePath)).Select(l => l.Trim())];
}
