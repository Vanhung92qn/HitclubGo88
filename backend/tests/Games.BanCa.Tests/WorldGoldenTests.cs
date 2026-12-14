using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Games.BanCa.ThiemThu;

namespace Games.BanCa.Tests;

/// <summary>
/// Thiềm Thừ's fish worlds (400) to the last bit, as the code before the versions' split drew them (step B3, docs/THIET-KE-BAN-CA.md
/// §2.6): every room, five seeds, the first twelve phases — each arrival's id, kind, start, path, end and last hittable moment, each
/// dragon's visit and side, each parade's kind, anchor, slots and schools. A world here is the server's whole truth about its fish:
/// a hit is judged by it, and the client was told it. A version's rules that moved a draw by one step, or a speed by one bit, fail
/// here. The file holds one SHA-256 a world, and the counts that prove the description saw its fish.
/// </summary>
public sealed class WorldGoldenTests
{
    private const int Phases = 12;

    private static readonly long[] Seeds = [1, 7, 20_261_214, -5, 9_007_199_254_740_991];

    private static readonly RoomKind[] RoomKinds = [RoomKind.Normal, RoomKind.Dragon, RoomKind.Frog];

    [Fact]
    public void Thiem_thu_draws_every_world_it_drew_before_the_versions_split()
    {
        var lines = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "WorldGolden400.jsonl"));
        // A check that looked at nothing would pass: the file holds every room × seed once.
        Assert.Equal(RoomKinds.Length * Seeds.Length, lines.Length);

        var seen = 0;
        foreach (var line in lines)
        {
            using var json = JsonDocument.Parse(line);
            var root = json.RootElement;
            var room = (RoomKind)root.GetProperty("room").GetInt32();
            var seed = root.GetProperty("seed").GetInt64();
            Assert.Contains(room, RoomKinds);
            Assert.Contains(seed, Seeds);

            var drawn = Draw(room, seed);

            Assert.Equal(line, drawn);
            seen++;
        }

        Assert.Equal(15, seen);
    }

    /// <summary>A world's line: its counts, and the SHA-256 of its whole description.</summary>
    private static string Draw(RoomKind room, long seed)
    {
        var world = BanCaThiemThuRules.Rules.WorldOf(seed, room);
        var text = new StringBuilder();
        var spawns = 0;
        var slots = 0;
        var dragons = 0;
        for (var index = 0; index < Phases; index++)
        {
            var phase = world.Phase(index);
            text.Append(CultureInfo.InvariantCulture, $"P{phase.Index} {phase.Kind} {phase.StartMs}-{phase.EndMs} s{phase.SceneKind}\n");
            foreach (var spawn in phase.Spawns)
            {
                text.Append(CultureInfo.InvariantCulture, $" {spawn.FishId}:{spawn.Kind}@{spawn.AtMs} {spawn.EndMs} {spawn.UntilMs} d{spawn.Path.Duration:R}");
                foreach (var point in spawn.Path.Points)
                {
                    text.Append(CultureInfo.InvariantCulture, $" ({point.X:R},{point.Y:R})");
                }

                text.Append('\n');
                spawns++;
            }

            if (phase.Dragon is { } dragon)
            {
                text.Append(CultureInfo.InvariantCulture, $" D{dragon.FishId}@{dragon.AtMs} left:{dragon.FromLeft}\n");
                dragons++;
            }

            if (phase.Parade is { } parade)
            {
                text.Append(CultureInfo.InvariantCulture, $" R{parade.Shape.ParadeKind} a{parade.AnchorMs} {parade.FromMs}-{parade.UntilMs} d{parade.Shape.DurationMs}\n ");
                text.AppendJoin(',', parade.Slots.Select(slot => string.Create(CultureInfo.InvariantCulture, $"{slot.FishId}:{slot.Kind}")));
                text.Append("\n ");
                text.AppendJoin(',', parade.Shape.Schools.Select(school => string.Create(CultureInfo.InvariantCulture, $"{school.LeaderSlot}/{school.FirstFollower}/{school.Followers}")));
                text.Append('\n');
                slots += parade.Slots.Count;
            }
        }

        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
        return string.Create(
            CultureInfo.InvariantCulture,
            $$"""{"room":{{(int)room}},"seed":{{seed}},"phases":{{Phases}},"spawns":{{spawns}},"slots":{{slots}},"dragons":{{dragons}},"sha256":"{{hash}}"}""");
    }
}
