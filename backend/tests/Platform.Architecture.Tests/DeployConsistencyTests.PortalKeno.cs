using System.Text.RegularExpressions;

namespace Platform.Architecture.Tests;

/// <summary>
/// Keno 2415 on the generation-B portals (docs/cong/go88/HOP-DONG-KENO.md §2.1, §4.1, §5). Its page joins each path onto the profile's
/// <c>urlKeno</c> with no "/" before it (KC:229-241), and opens the profile's <c>kenoSocket</c>: every URL it asks must be a route the game
/// host maps, and the portal's door must send them all to the game host. The profile ALWAYS sends <c>kenoSocket</c> (Hitclub's default is the
/// old provider's socket, Hitclub GCM:221) and never a season's greetings of one line or less (the client's loop never ends, KC:1051).
/// </summary>
public sealed partial class DeployConsistencyTests
{
    private const string KenoFolder = "backend/src/Platform.GameHost/Games/Keno/TwentyOfEighty";

    /// <summary>The paths the page joins onto urlKeno and calls (KC:231-241; KC:301-617 the calls), POST each; the four it never calls are not.</summary>
    private static readonly string[] KenoPageAsks =
    [
        "user/auth", "odds", "bet", "result/get", "result?offset=0&limit=20", "bet/ofday?offset=0&limit=20",
        "bet/detail/20261216?offset=0&limit=5&reverse=false",
    ];

    [Fact]
    public void Every_url_the_keno_page_writes_from_the_profile_is_a_route_of_the_game_host_and_the_door_sends_it_there()
    {
        var routes = File.ReadAllText(Path.Combine(RepositoryLayout.RepositoryRoot, KenoFolder, "KenoTwentyOfEightyRoutes.cs"));
        string PathOf(string name) => Regex.Match(routes, $@"public const string {name} = ""(/[^""]*)"";").Groups[1].Value;
        var (rest, socket) = (PathOf("Rest"), PathOf("Socket"));
        Assert.Equal(("/keno", "/ws/keno"), (rest, socket));
        Assert.Contains("var rest = app.MapGroup(Rest)", routes, StringComparison.Ordinal);
        Assert.Contains("app.Map(Socket, ServeSocketAsync)", routes, StringComparison.Ordinal);
        var mapped = Regex.Matches(routes, @"rest\.MapPost\(""(/[^""]*)""").Select(m => rest + m.Groups[1].Value).ToList();
        Assert.Equal(7, mapped.Count);

        // The profile: urlKeno the REST root with a "/" after it, kenoSocket the socket — on the portal's own origin.
        var profile = File.ReadAllText(Path.Combine(RepositoryLayout.RepositoryRoot, GenerationBFolder, "SimmsJsonProfile.cs"));
        string Constant(string name) => Regex.Match(profile, $@"private const string {name} = ""(/[^""]*)"";").Groups[1].Value;
        Assert.Contains("[\"urlKeno\"] = origin.Https(KenoRest),", profile, StringComparison.Ordinal);
        Assert.Contains("[\"kenoSocket\"] = origin.Wss(KenoSocket),", profile, StringComparison.Ordinal);
        Assert.Equal((rest + "/", socket), (Constant("KenoRest"), Constant("KenoSocket")));
        // Never a season's greetings sent: the client's own three stand (a list of one line would hang the tab).
        Assert.DoesNotMatch(@"\[""broadCastKeno\w*""\]", profile);

        // Every URL the page asks, written as it writes it, is a route of the host.
        var asked = KenoPageAsks.Select(path => new Uri(new Uri("https://portal.example" + rest + "/"), path).AbsolutePath).ToList();
        Assert.All(asked, path => Assert.True(
            mapped.Any(route => KenoFits(route.Split('/'), path.Split('/'))), $"The game host maps no POST {path}."));
        Assert.Contains("/keno/bet/detail/20261216", asked);

        // The door: @genbKeno takes the REST and the socket, to the game host, the socket's settings, the browser's address alone.
        var door = ReadLines("deploy/portal/Caddyfile");
        var routed = Assert.Single(door, l => l.StartsWith("@genbKeno path ", StringComparison.Ordinal))["@genbKeno path ".Length..]
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal([rest + "/*", socket], routed);
        Assert.All(asked.Append(socket), path => Assert.True(routed.Any(route => Takes(route, path)), $"The door's @genbKeno does not take {path}."));
        var at = door.IndexOf("handle @genbKeno {");
        var block = BlockAt(door, at);
        Assert.Contains("name gamehost", block);
        Assert.Contains("port 8080", block);
        Assert.Contains("stream_close_delay 5m", block);
        Assert.Contains("stream_buffer_size 4KiB", block);
        Assert.Contains("header_up X-Forwarded-For {client_ip}", block);
        Assert.DoesNotContain(block, l => l.Contains("api:8080", StringComparison.Ordinal));

        // No handle written before it takes a path the page asks: the door serves the first that matches.
        var site = door.IndexOf("http://:8080 {");
        Assert.True(site >= 0 && site < at, "@genbKeno is not in the game site.");
        var matchers = BlockAt(door, site).Select(l => Regex.Match(l, @"^(@\w+) path (.+)$")).Where(m => m.Success)
            .ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        var before = 0;
        foreach (var line in door.Skip(site + 1).Take(at - site - 1).Where(l => Regex.IsMatch(l, @"^(handle|handle_path|route)\b")))
        {
            var named = Regex.Match(line, @"^handle (@\w+) \{$");
            var inline = Regex.Match(line, @"^(?:handle|handle_path|route) (/\S*) \{$");
            var taken = named.Success && matchers.TryGetValue(named.Groups[1].Value, out var found) ? found
                : inline.Success ? [inline.Groups[1].Value] : null;
            Assert.True(taken is not null, $"The door asks a handle it cannot read before @genbKeno: {line}");
            Assert.False(taken.Any(route => asked.Append(socket).Any(path => Takes(route, path))), $"{line} takes a Keno path before @genbKeno.");
            before++;
        }

        // The reading saw the handles before it (the public health's at least).
        Assert.True(before >= 6, $"Only {before} handles were read before @genbKeno.");
    }

    private static bool KenoFits(string[] template, string[] path) =>
        template.Length == path.Length && template.Zip(path).All(part => part.First.StartsWith('{') ? part.Second.Length > 0 : part.First == part.Second);
}
