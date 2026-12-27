using System.Text.RegularExpressions;

namespace Platform.Architecture.Tests;

/// <summary>
/// Lô Đề 302 on the generation-B portals (docs/cong/go88/HOP-DONG-LO-DE.md §2.1, §3): the profile's <c>lodeConfig.urlLode</c> names the
/// game host's REST root — the api does not reference the game host, so it writes it as its own constant — and the portal's door must
/// send it to the game host. 302 has no socket of its own: its chat rides the minigame socket (§9).
/// </summary>
public sealed partial class DeployConsistencyTests
{
    private const string LoDeClassicFolder = "backend/src/Platform.GameHost/Games/LoDe/Classic";

    [Fact]
    public void The_profiles_lode_url_is_the_game_hosts_route_and_the_door_sends_it_there()
    {
        var profile = File.ReadAllText(Path.Combine(RepositoryLayout.RepositoryRoot, GenerationBFolder, "SimmsJsonProfile.cs"));
        var rest = File.ReadAllText(Path.Combine(RepositoryLayout.RepositoryRoot, LoDeClassicFolder, "LoDeClassicRest.cs"));
        string Constant(string text, string name) => Regex.Match(text, $@"const string {name} = ""(/[^""]*)"";").Groups[1].Value;

        var root = Constant(rest, "Prefix");
        Assert.Equal("/lode", root);
        Assert.Equal(root, Constant(profile, "LoDeRestRoot"));
        // The key as the client reads it (GCM:1233-1234), and the chat's red names beside it (GCM:973-978).
        Assert.Contains("[\"urlLode\"] = origin.Https(LoDeRestRoot),", profile, StringComparison.Ordinal);
        Assert.Contains("[\"listCSKHLoDe\"] = SupportName,", profile, StringComparison.Ordinal);
        // Every REST route is under the root: the eight calls of §3.1, and Nuôi số's two of §4.
        var mapped = Regex.Matches(rest, @"app\.Map(?:Get|Post)\((\w+) \+ ""(/[^""]*)""").Select(m => (m.Groups[1].Value, m.Groups[2].Value)).ToList();
        Assert.Equal(10, mapped.Count);
        Assert.All(mapped, route => Assert.Equal("Prefix", route.Item1));
        Assert.Contains(("Prefix", "/lotte/order"), mapped);
        Assert.Contains(("Prefix", "/user/history"), mapped);
        // Nuôi số (§4): the week's schedule and the order of one region.
        Assert.Contains(("Prefix", "/lotte/draw-schedule"), mapped);
        Assert.Contains(("Prefix", "/lotte/auto-order"), mapped);

        var door = ReadLines("deploy/portal/Caddyfile");
        var routed = Assert.Single(door, l => l.StartsWith("@genbLoDe path ", StringComparison.Ordinal))["@genbLoDe path ".Length..]
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal([root + "/*"], routed);
        string[] asked = [root + "/user", root + "/lotte/categories/bac", root + "/lotte/order", root + "/user/history"];
        Assert.All(asked, path => Assert.True(routed.Any(route => Takes(route, path)), $"The door's @genbLoDe does not take {path}."));

        var at = door.IndexOf("handle @genbLoDe {");
        var block = BlockAt(door, at);
        Assert.Contains("name gamehost", block);
        Assert.Contains("port 8080", block);
        Assert.Contains("header_up X-Forwarded-For {client_ip}", block);
        Assert.DoesNotContain(block, l => l.Contains("api:8080", StringComparison.Ordinal));
        // 🔴 The token rides on these URLs (§2.3, the lead's decision 7): no access log is written anywhere in the door.
        Assert.DoesNotContain(door, l => l.Contains("log {", StringComparison.Ordinal) || l.TrimStart().StartsWith("log ", StringComparison.Ordinal));

        // The door serves the first handle that matches: none written before this one in the game site may take its paths.
        var site = door.IndexOf("http://:8080 {");
        Assert.True(site >= 0 && site < at, "@genbLoDe is not in the game site.");
        var matchers = BlockAt(door, site).Select(l => Regex.Match(l, @"^(@\w+) path (.+)$")).Where(m => m.Success)
            .ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        var before = 0;
        foreach (var line in door.Skip(site + 1).Take(at - site - 1).Where(l => Regex.IsMatch(l, @"^(handle|handle_path|route)\b")))
        {
            var named = Regex.Match(line, @"^handle (@\w+) \{$");
            var inline = Regex.Match(line, @"^(?:handle|handle_path|route) (/\S*) \{$");
            var routes = named.Success && matchers.TryGetValue(named.Groups[1].Value, out var found) ? found
                : inline.Success ? [inline.Groups[1].Value] : null;
            Assert.True(routes is not null, $"The door asks a handle it cannot read before @genbLoDe: {line}");
            Assert.False(routes.Any(route => asked.Any(path => Takes(route, path))), $"{line} takes a Lô Đề path before @genbLoDe.");
            before++;
        }

        // The reading saw the handles written before it: the seven of the game site up to Volta's, and Siêu Tốc MD5's.
        Assert.Equal(8, before);
    }
}
