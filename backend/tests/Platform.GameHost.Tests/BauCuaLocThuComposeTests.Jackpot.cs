using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.GameHost.Tests;

/// <summary>
/// Production's compose runs the model-A jackpots (docs/THIET-KE-HU.md — LAB ONLY): the switches of Bầu Cua's games 16 and 12,
/// of Tứ Linh's 14, of Roulette's 427, of Sun Rồng's 501, of Aviator's 506, of Kỳ Lân's 508 (since 10bd17d), of Keno's 415 (owner 2026-11-08) and of Rồng Hổ's 507 on, and sign-up closed — without which every jackpot is off — as
/// the game hosts, the api and the worker read them (<see cref="JackpotSwitch.On"/>). Tài Xỉu's virtual jackpot (100, Pha 3 step 4b) is
/// written OFF, not left to a missing key; the portals' stacks write their own (<see cref="A_portals_compose_writes_tai_xius_jackpot_off_for_every_process"/>).
/// </summary>
public sealed partial class BauCuaLocThuComposeTests
{
    [Fact]
    public void Productions_compose_runs_the_jackpots_of_games_16_12_14_415_427_501_506_507_and_508_with_sign_up_closed_and_100_written_off()
    {
        var settings = new Dictionary<string, string?>();
        foreach (var line in File.ReadAllLines(Path.Combine(RepositoryRoot(), "deploy", "compose.yml")))
        {
            if (JackpotSetting().Match(line) is { Success: true } match)
            {
                settings[match.Groups["key"].Value.Replace("__", ":", StringComparison.Ordinal)] = match.Groups["value"].Value;
            }
        }

        Assert.Equal([12, 14, 16, 415, 427, 501, 506, 507, 508], JackpotSwitch.On(new ConfigurationBuilder().AddInMemoryCollection(settings).Build()));
        Assert.Equal("false", settings["Jackpot:Games:100:Enabled"]);

        // And every process reads it alike: the admin that pops and the hosts that would run it.
        var sunwin = File.ReadAllLines(Path.Combine(RepositoryRoot(), "deploy", "compose.yml"));
        Assert.Equal(["false"], Processes.Select(service => Effective(service, sunwin)[TaiXiuJackpot]).Distinct());
    }

    /// <summary>
    /// A portal's stack (deploy/compose.portal.yml) writes Tài Xỉu's virtual jackpot OFF, as a plain value, once in the whole file: in
    /// <c>&amp;portal-env</c>, which the admin takes as it is and <c>&amp;portal-app-env</c> merges for the api, the game hosts and the
    /// worker — so the hosts that run the jackpot and the admin that pops it read the same switch, and turning it on is that one value.
    /// First what each of those processes reads in the end — compose.yml, then compose.portal.yml over it, as the portal's command line
    /// gives them (the lead's condition: an admin that may pop while the hosts run no jackpot, or the other way, is red here); then where
    /// it is written. Each block is found by a line it is known to hold, so a block read wrong fails rather than reads as clean.
    /// </summary>
    [Fact]
    public void A_portals_compose_writes_tai_xius_jackpot_off_for_every_process()
    {
        var sunwin = File.ReadAllLines(Path.Combine(RepositoryRoot(), "deploy", "compose.yml"));
        var lines = File.ReadAllLines(Path.Combine(RepositoryRoot(), "deploy", "compose.portal.yml"));
        var read = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var service in Processes)
        {
            var environment = Effective(service, sunwin, lines);
            // Read from both files: the portal's own name, its own role's connection string — the admin's backoffice pool, the others the portal's ten.
            Assert.Equal("${PLATFORM_PORTAL:?PLATFORM_PORTAL is not set}", environment["Platform__Portal"]);
            Assert.Contains(service == "admin" ? "Username=backoffice_app;" : "Username=platform_app;", environment["ConnectionStrings__Platform"], StringComparison.Ordinal);
            Assert.Contains("Maximum Pool Size=10;", environment["ConnectionStrings__Platform"], StringComparison.Ordinal);
            read[service] = environment[TaiXiuJackpot];
        }

        Assert.True(read.Values.Distinct().Count() == 1, $"The portal's processes read Tài Xỉu's jackpot switch apart: {string.Join(", ", read.Select(r => $"{r.Key}={r.Value}"))}.");
        Assert.Equal("false", read["admin"]);

        const string Off = "  Jackpot__Games__100__Enabled: \"false\"";
        Assert.Single(lines, line => line.Contains("Jackpot__Games__100__Enabled", StringComparison.Ordinal));

        var portalEnv = Anchor(lines, "x-portal-env: &portal-env");
        Assert.Contains(portalEnv, line => line.StartsWith("  Platform__Portal: ", StringComparison.Ordinal));
        Assert.Contains(Off, portalEnv);

        var appEnv = Anchor(lines, "x-portal-app-env: &portal-app-env");
        Assert.Contains(appEnv, line => line.StartsWith("  ConnectionStrings__Platform: ", StringComparison.Ordinal));
        Assert.Contains("  <<: *portal-env", appEnv);

        foreach (var service in new[] { "api", "admin", "gamehost-blue", "gamehost-green", "worker" })
        {
            var start = Array.IndexOf(lines, $"  {service}:");
            Assert.True(start >= 0, $"compose.portal.yml has no service {service}.");
            var block = lines.Skip(start + 1).TakeWhile(line => line.Trim().Length == 0 || line.StartsWith("    ", StringComparison.Ordinal)).ToList();
            Assert.Contains(block, line => line.StartsWith("    mem_limit: ", StringComparison.Ordinal));
            Assert.True(
                block.Any(line => line.Trim() is "environment: *portal-env" or "environment: *portal-app-env" or "<<: *portal-app-env" or "<<: *portal-env"),
                $"compose.portal.yml's {service} does not take &portal-env.");
        }
    }

    private const string TaiXiuJackpot = "Jackpot__Games__100__Enabled";

    // The processes that read a game's jackpot switch: the hosts that run it, the api that shows it, the worker and the admin that pop it.
    private static readonly string[] Processes = ["admin", "api", "gamehost-blue", "gamehost-green", "worker"];

    /// <summary>
    /// What <paramref name="service"/>'s environment holds once Compose has read <paramref name="files"/> in order: in each file the
    /// service's own <c>environment:</c> — an alias of an anchored map, or a map whose <c>&lt;&lt;:</c> merges anchored maps under the keys
    /// it writes itself (a YAML merge: the written key wins) —, each file's merged over the one before key by key (Compose merges a
    /// mapping per key; the later file wins). Only the forms these files use are read: a tag (<c>!override</c>), a list or a line it
    /// cannot read fails the test rather than reads as clean; so does a service without its own environment.
    /// </summary>
    private static Dictionary<string, string> Effective(string service, params string[][] files)
    {
        var effective = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var lines in files)
        {
            var services = Array.IndexOf(lines, "services:");
            Assert.True(services >= 0, "A compose file without its services.");
            var start = Array.IndexOf(lines, $"  {service}:", services + 1);
            Assert.True(start > services, $"A compose file has no service {service}.");
            var at = -1;
            for (var i = start + 1; i < lines.Length && (Skipped(lines[i]) || Indent(lines[i]) > 2); i++)
            {
                if (lines[i].StartsWith("    environment:", StringComparison.Ordinal))
                {
                    at = i;
                    break;
                }
            }

            Assert.True(at > start, $"A compose file's {service} writes no environment of its own.");
            var inline = lines[at]["    environment:".Length..].Trim();
            var environment = inline.Length == 0 ? MapUnder(lines, at) : MapUnder(lines, AnchorLine(lines, Alias(inline)));
            foreach (var (key, value) in environment)
            {
                effective[key] = value;
            }
        }

        return effective;
    }

    // The map under line `at`: the lines one step (two spaces) further in, with `<<: *name` merging that anchored map under the keys written here.
    private static Dictionary<string, string> MapUnder(string[] lines, int at)
    {
        var indent = Indent(lines[at]) + 2;
        var written = new Dictionary<string, string>(StringComparer.Ordinal);
        var merged = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = at + 1; i < lines.Length; i++)
        {
            if (Skipped(lines[i]))
            {
                continue;
            }

            if (Indent(lines[i]) < indent)
            {
                break;
            }

            Assert.True(Indent(lines[i]) == indent, $"A compose line nested deeper than its map: '{lines[i]}'.");
            var entry = ComposeEntry().Match(lines[i].Trim());
            Assert.True(entry.Success, $"A compose line this test cannot read: '{lines[i]}'.");
            var key = entry.Groups["key"].Value;
            var value = entry.Groups["value"].Value.Trim();
            if (key == "<<")
            {
                foreach (var (name, text) in MapUnder(lines, AnchorLine(lines, Alias(value))))
                {
                    merged.TryAdd(name, text);
                }
            }
            else
            {
                Assert.True(written.TryAdd(key, value.Length > 1 && value[0] == '"' && value[^1] == '"' ? value[1..^1] : value), $"A compose map writes {key} twice.");
            }
        }

        Assert.True(written.Count + merged.Count > 0, $"An empty compose map under '{lines[at]}'.");
        foreach (var (key, value) in written)
        {
            merged[key] = value;
        }

        return merged;
    }

    private static string Alias(string value)
    {
        Assert.True(value.Length > 1 && value[0] == '*', $"Not an alias: '{value}'.");
        return value[1..];
    }

    private static int AnchorLine(string[] lines, string name)
    {
        var at = Array.FindIndex(lines, line => line.EndsWith($": &{name}", StringComparison.Ordinal));
        Assert.True(at >= 0, $"No anchor &{name}.");
        return at;
    }

    private static bool Skipped(string line) => line.Trim().Length == 0 || line.TrimStart().StartsWith('#');

    private static int Indent(string line) => line.Length - line.TrimStart(' ').Length;

    [GeneratedRegex("""^(?<key>[^:\s]+):(\s+(?<value>.*))?$""")]
    private static partial Regex ComposeEntry();

    // A top-level anchor's map: the lines two spaces in under its header line.
    private static List<string> Anchor(string[] lines, string header)
    {
        var start = Array.IndexOf(lines, header);
        Assert.True(start >= 0, $"compose.portal.yml has no line '{header}'.");
        var block = lines.Skip(start + 1).TakeWhile(line => line.StartsWith("  ", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(block);
        return block;
    }

    [GeneratedRegex("""^\s+(?<key>Jackpot__\w+|Identity__RegistrationOpen):\s+"(?<value>[^"$]*)"\s*$""")]
    private static partial Regex JackpotSetting();
}
