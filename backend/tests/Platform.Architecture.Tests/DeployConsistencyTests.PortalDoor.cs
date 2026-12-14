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

    /// <summary>Their jackpot history (Pha 3, C7b): SimmsJsonRest.Boards.cs's JackpotHistoryPath.</summary>
    private const string JackpotHistoryPath = "/api/history/jackpots";

    /// <summary>Tài Xỉu's ranking, its two tabs (Pha 3, C7c): SimmsJsonRest.Ranking.cs's RankingWinsPath and RankingJackpotsPath.</summary>
    private const string RankingWinsPath = "/api/history/ranking/top";
    private const string RankingJackpotsPath = "/api/history/ranking/top-jp";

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
        Assert.Equal(11, restPaths.Count);
        Assert.Equal(4, profilePaths.Count);
        // Known paths, one of each file: a reading of the wrong place finds neither.
        Assert.Contains("/api/user/verify", restPaths);
        Assert.Contains(HistoryPath, restPaths);
        Assert.Contains(JackpotHistoryPath, restPaths);
        Assert.Contains(RankingWinsPath, restPaths);
        Assert.Contains(RankingJackpotsPath, restPaths);

        var door = ReadLines("deploy/portal/Caddyfile");
        var routed = Assert.Single(door, l => l.StartsWith("@genbRest path ", StringComparison.Ordinal))["@genbRest path ".Length..]
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var served = restPaths.Concat(profilePaths).ToList();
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
    public void The_portal_door_sends_the_profiles_three_sockets_to_whichever_game_host_colour_runs()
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

        var door = ReadLines("deploy/portal/Caddyfile");
        var routed = Assert.Single(door, l => l.StartsWith("@genbSockets path ", StringComparison.Ordinal))["@genbSockets path ".Length..]
            .Split(' ', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(named, routed);
        // As Sunwin's /ws/*: the colours' shared alias, sockets kept past a reload, small copy buffers, the browser's address alone.
        var block = BlockAt(door, door.IndexOf("handle @genbSockets {"));
        Assert.Contains("name gamehost", block);
        Assert.Contains("port 8080", block);
        Assert.Contains("stream_close_delay 5m", block);
        Assert.Contains("stream_buffer_size 4KiB", block);
        Assert.Contains("header_up X-Forwarded-For {client_ip}", block);
        Assert.DoesNotContain(block, l => l.Contains("api:8080", StringComparison.Ordinal));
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

        Assert.Contains("    environment: *portal-app-env", ServiceBlock(File.ReadAllLines(Path.Combine(RepositoryLayout.RepositoryRoot, "deploy/compose.portal.yml")), "api"));
    }

    /// <summary>Whether a Caddy path matcher <paramref name="route"/> takes <paramref name="path"/>: the same path, or a prefix ending in <c>/*</c>.</summary>
    private static bool Covers(string route, string path) =>
        route == path || (route.EndsWith("/*", StringComparison.Ordinal) && path.StartsWith(route[..^1], StringComparison.Ordinal));
}
