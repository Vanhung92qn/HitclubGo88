using System.Text.RegularExpressions;

namespace Platform.Architecture.Tests;

/// <summary>
/// Lô Đề Siêu Tốc MD5, 2303, on the generation-B portals (docs/cong/go88/HOP-DONG-LO-DE.md §2.1, §5-§6): the profile's <c>lodeConfig</c>
/// names the game host's REST root and socket — the api does not reference the game host, so it writes them as its own constants — and
/// the portal's door must send both to the game host.
/// </summary>
public sealed partial class DeployConsistencyTests
{
    private const string LoDeMd5Folder = "backend/src/Platform.GameHost/Games/LoDe/Md5";

    [Fact]
    public void The_profiles_lode_md5_urls_are_the_game_hosts_routes_and_the_door_sends_them_there()
    {
        var profile = File.ReadAllText(Path.Combine(RepositoryLayout.RepositoryRoot, GenerationBFolder, "SimmsJsonProfile.cs"));
        var rest = File.ReadAllText(Path.Combine(RepositoryLayout.RepositoryRoot, LoDeMd5Folder, "LoDeMd5Rest.cs"));
        var hosting = File.ReadAllText(Path.Combine(RepositoryLayout.RepositoryRoot, LoDeMd5Folder, "LoDeMd5Hosting.cs"));
        string Constant(string text, string name) => Regex.Match(text, $@"const string {name} = ""(/[^""]*)"";").Groups[1].Value;

        var (root, socket) = (Constant(rest, "Prefix"), Constant(rest, "SocketPath"));
        Assert.Equal(("/lodestmd5", "/ws/lodestmd5"), (root, socket));
        Assert.Equal(root, Constant(profile, "LoDeMd5RestRoot"));
        Assert.Equal(socket, Constant(profile, "LoDeMd5SocketPath"));
        // The two keys as the client reads them (GCM:1233-1234), the socket's with the token written after it (WSM:105-107).
        Assert.Contains("[\"urlLodeSTMd5\"] = origin.Https(LoDeMd5RestRoot),", profile, StringComparison.Ordinal);
        Assert.Contains("[\"urlSocketLodeSTMd5\"] = origin.Wss(LoDeMd5SocketPath) + \"?token=\",", profile, StringComparison.Ordinal);
        Assert.Contains("app.Map(LoDeMd5Rest.SocketPath, ServeSocketAsync)", hosting, StringComparison.Ordinal);
        // Every REST route is under the root: the eight calls of §5.
        var mapped = Regex.Matches(rest, @"app\.Map(?:Get|Post)\((\w+) \+ ""(/[^""]*)""").Select(m => (m.Groups[1].Value, m.Groups[2].Value)).ToList();
        Assert.Equal(8, mapped.Count);
        Assert.All(mapped, route => Assert.Equal("Prefix", route.Item1));
        Assert.Contains(("Prefix", "/user/pre-bets"), mapped);

        var door = ReadLines("deploy/portal/Caddyfile");
        var routed = Assert.Single(door, l => l.StartsWith("@genbLoDeMd5 path ", StringComparison.Ordinal))["@genbLoDeMd5 path ".Length..]
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal([root + "/*", socket], routed);
        string[] asked = [root + "/categories", root + "/user/pre-bets", root + "/games/1/results", socket];
        Assert.All(asked, path => Assert.True(routed.Any(route => Takes(route, path)), $"The door's @genbLoDeMd5 does not take {path}."));

        var at = door.IndexOf("handle @genbLoDeMd5 {");
        var block = BlockAt(door, at);
        Assert.Contains("name gamehost", block);
        Assert.Contains("port 8080", block);
        Assert.Contains("stream_close_delay 5m", block);
        Assert.Contains("stream_buffer_size 4KiB", block);
        Assert.Contains("header_up X-Forwarded-For {client_ip}", block);
        Assert.DoesNotContain(block, l => l.Contains("api:8080", StringComparison.Ordinal));

        // The door serves the first handle that matches: none written before this one in the game site may take its paths.
        var site = door.IndexOf("http://:8080 {");
        Assert.True(site >= 0 && site < at, "@genbLoDeMd5 is not in the game site.");
        var matchers = BlockAt(door, site).Select(l => Regex.Match(l, @"^(@\w+) path (.+)$")).Where(m => m.Success)
            .ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        var before = 0;
        foreach (var line in door.Skip(site + 1).Take(at - site - 1).Where(l => Regex.IsMatch(l, @"^(handle|handle_path|route)\b")))
        {
            var named = Regex.Match(line, @"^handle (@\w+) \{$");
            var inline = Regex.Match(line, @"^(?:handle|handle_path|route) (/\S*) \{$");
            var routes = named.Success && matchers.TryGetValue(named.Groups[1].Value, out var found) ? found
                : inline.Success ? [inline.Groups[1].Value] : null;
            Assert.True(routes is not null, $"The door asks a handle it cannot read before @genbLoDeMd5: {line}");
            Assert.False(routes.Any(route => asked.Any(path => Takes(route, path))), $"{line} takes a Lô Đề MD5 path before @genbLoDeMd5.");
            before++;
        }

        // The reading saw the handles written before it: the seven of the game site up to Volta's.
        Assert.Equal(7, before);
    }
}
