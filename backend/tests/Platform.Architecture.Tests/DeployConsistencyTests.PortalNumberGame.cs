using System.Text.RegularExpressions;

namespace Platform.Architecture.Tests;

/// <summary>
/// Number Game 609 on the generation-B portals (docs/cong/go88/HOP-DONG-NUMBER-GAME.md §2.1, §4, §5). Its page joins each path onto the
/// profile's <c>numbergame.api</c> with no "/" before it (NGC:298-302), and opens the profile's <c>numbergame.socket</c>: every URL it asks
/// must be a route the game host maps, and the portal's door must send them all to the game host. Both profile keys are ALWAYS sent (both
/// clients default them to "", and <c>new WebSocket("")</c> throws), and two keys of this game are never sent —
/// <c>broadCastNumbergame</c> (a list of one line hangs the tab, defect N3) and <c>server_vg.number_game.url</c> (the PlayWeb button would
/// put the login's token in a URL, defect N2).
/// </summary>
public sealed partial class DeployConsistencyTests
{
    private const string NumberGameFolder = "backend/src/Platform.GameHost/Games/NumberGame";

    /// <summary>The three paths the page joins onto numbergame.api and POSTs (contract §4; NGC:462-613). Any other path: 404.</summary>
    private static readonly string[] NumberGamePageAsks = ["user/authenticate", "result", "bet"];

    [Fact]
    public void Every_url_the_number_game_page_writes_from_the_profile_is_a_route_of_the_game_host_and_the_door_sends_it_there()
    {
        var routes = File.ReadAllText(Path.Combine(RepositoryLayout.RepositoryRoot, NumberGameFolder, "NumberGameRoutes.cs"));
        string PathOf(string name) => Regex.Match(routes, $@"public const string {name} = ""(/[^""]*)"";").Groups[1].Value;
        var (rest, socket) = (PathOf("Rest"), PathOf("Socket"));
        Assert.Equal(("/numbergame", "/ws/numbergame"), (rest, socket));
        Assert.Contains("var rest = app.MapGroup(Rest)", routes, StringComparison.Ordinal);
        Assert.Contains("app.Map(Socket, ServeSocketAsync)", routes, StringComparison.Ordinal);
        var mapped = Regex.Matches(routes, @"rest\.MapPost\(""(/[^""]*)""").Select(m => rest + m.Groups[1].Value).ToList();
        Assert.Equal(NumberGamePageAsks.Length, mapped.Count);

        // The profile: one object, api the REST root with a "/" after it, socket the socket — on the portal's own origin.
        var profile = File.ReadAllText(Path.Combine(RepositoryLayout.RepositoryRoot, GenerationBFolder, "SimmsJsonProfile.cs"));
        string Constant(string name) => Regex.Match(profile, $@"private const string {name} = ""(/[^""]*)"";").Groups[1].Value;
        Assert.Contains("[\"api\"] = origin.Https(NumberGameRest),", profile, StringComparison.Ordinal);
        Assert.Contains("[\"socket\"] = origin.Wss(NumberGameSocket),", profile, StringComparison.Ordinal);
        Assert.Equal((rest + "/", socket), (Constant("NumberGameRest"), Constant("NumberGameSocket")));
        // Never sent: a season's greetings (the client's loop never ends on one line) and the PlayWeb page (the token would be in its URL).
        Assert.DoesNotMatch(@"\[""broadCastNumbergame\w*""\]", profile);
        Assert.DoesNotMatch(@"\[""number_game""\]", profile);

        // Every URL the page asks, written as it writes it, is a route of the host.
        var asked = NumberGamePageAsks.Select(path => new Uri(new Uri("https://portal.example" + rest + "/"), path).AbsolutePath).ToList();
        Assert.All(asked, path => Assert.Contains(path, mapped));
        Assert.Contains("/numbergame/user/authenticate", asked);

        // The door: @genbNumberGame takes the REST and the socket, to the game host, the socket's settings, the browser's address alone.
        var door = ReadLines("deploy/portal/Caddyfile");
        var routed = Assert.Single(door, l => l.StartsWith("@genbNumberGame path ", StringComparison.Ordinal))["@genbNumberGame path ".Length..]
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal([rest + "/*", socket], routed);
        Assert.All(asked.Append(socket), path => Assert.True(routed.Any(route => Takes(route, path)), $"The door's @genbNumberGame does not take {path}."));
        var at = door.IndexOf("handle @genbNumberGame {");
        var block = BlockAt(door, at);
        Assert.Contains("name gamehost", block);
        Assert.Contains("port 8080", block);
        Assert.Contains("stream_close_delay 5m", block);
        Assert.Contains("stream_buffer_size 4KiB", block);
        Assert.Contains("header_up X-Forwarded-For {client_ip}", block);
        Assert.DoesNotContain(block, l => l.Contains("api:8080", StringComparison.Ordinal));

        // No handle written before it takes a path the page asks: the door serves the first that matches.
        var site = door.IndexOf("http://:8080 {");
        Assert.True(site >= 0 && site < at, "@genbNumberGame is not in the game site.");
        var matchers = BlockAt(door, site).Select(l => Regex.Match(l, @"^(@\w+) path (.+)$")).Where(m => m.Success)
            .ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        var before = 0;
        foreach (var line in door.Skip(site + 1).Take(at - site - 1).Where(l => Regex.IsMatch(l, @"^(handle|handle_path|route)\b")))
        {
            var named = Regex.Match(line, @"^handle (@\w+) \{$");
            var inline = Regex.Match(line, @"^(?:handle|handle_path|route) (/\S*) \{$");
            var taken = named.Success && matchers.TryGetValue(named.Groups[1].Value, out var found) ? found
                : inline.Success ? [inline.Groups[1].Value] : null;
            Assert.True(taken is not null, $"The door asks a handle it cannot read before @genbNumberGame: {line}");
            Assert.False(
                taken.Any(route => asked.Append(socket).Any(path => Takes(route, path))),
                $"{line} takes a Number Game path before @genbNumberGame.");
            before++;
        }

        // The reading saw the handles before it (the public health's, and Keno's own block, at least).
        Assert.True(before >= 7, $"Only {before} handles were read before @genbNumberGame.");
    }
}
