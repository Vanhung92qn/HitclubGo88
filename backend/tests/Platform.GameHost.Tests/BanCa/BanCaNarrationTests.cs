using System.Text.Json.Nodes;
using Games.BanCa;
using Games.BanCa.ThiemThu;
using Platform.GameHost.Games.BanCa;
using Platform.Protocol;
using Platform.Protocol.BanCa;

namespace Platform.GameHost.Tests.BanCa;

/// <summary>
/// What a desk tells of its fish world (docs/THIET-KE-BAN-CA.md §5.2; docs/HOP-DONG-BAN-CA.md §5): every arrival once and on
/// time, a parade's start and end, the room a joiner is shown, the same whichever host tells it — every frame through the
/// socket's own MessagePack codec. The clock is the test's: the world's milliseconds are given.
/// </summary>
public sealed class BanCaNarrationTests
{
    /// <summary>Thiềm Thừ's rules (400): the fish, parades and worlds these tests draw.</summary>
    private static BanCaRules ThiemThu => BanCaThiemThuRules.Rules;

    private const long Seed = 1_993;

    /// <summary>The world's millisecond 0 on the server's clock.</summary>
    private const long Start = 1_762_500_000_000;

    private static readonly HashSet<long> NoneCaught = [];

    [Fact]
    public void Ticks_tell_every_arrival_once_and_a_parade_its_start_and_its_end()
    {
        var world = ThiemThu.WorldOf(Seed, RoomKind.Normal);
        var parade = world.Phase(1);
        var after = world.Phase(2);
        var end = after.StartMs + 20_000;

        var told = Tick(world, from: -100, to: end, NoneCaught);

        // Every arrival once, in the tick its time falls in (ids are not in time order: a school's members come after).
        var arrivals = Ticked(world, from: -100, to: end, NoneCaught);
        var expected = world.Phase(0).Spawns.Concat(after.Spawns.Where(spawn => spawn.AtMs <= end)).ToDictionary(spawn => spawn.FishId);
        Assert.Equal(expected.Keys.Order(), arrivals.Select(arrival => arrival.Fish["fid"]!.GetValue<long>()).Order());
        Assert.All(arrivals, arrival =>
        {
            var spawn = expected[arrival.Fish["fid"]!.GetValue<long>()];
            Assert.InRange(spawn.AtMs, arrival.From + 1, arrival.To);
            Assert.Equal(Start + spawn.AtMs, arrival.Fish["bt"]!.GetValue<long>());
            Assert.Equal((0L, 0L), (arrival.Fish["tf"]!.GetValue<long>(), arrival.Fish["etf"]!.GetValue<long>()));
            Assert.Equal(spawn.Path.Points.Count, arrival.Fish["pos"]!.AsArray().Count);
        });

        var starts = told.Where(frame => Id(frame) == BanCaWire.GameParadeStart).ToList();
        var start = Assert.Single(starts)["content"]!;
        Assert.Equal(parade.Parade!.Shape.ParadeKind, start["pkd"]!.GetValue<long>());
        Assert.Equal(parade.SceneKind, start["skd"]!.GetValue<long>());
        Assert.Equal(parade.Parade.Slots.Select(slot => (slot.FishId, (long)slot.Kind)), start["lf"]!.AsArray().Select(slot => (slot!["fid"]!.GetValue<long>(), slot["fkd"]!.GetValue<long>())));
        Assert.Null(start["buildTick"]);
        var round = Assert.Single(told, frame => Id(frame) == BanCaWire.GameChangeRound)["content"]!;
        Assert.Equal("""{"skd":__}""".Replace("__", after.SceneKind.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal), round.ToJsonString());

        // In order: the first phase's fish, the parade, its end, the next phase's fish.
        var order = told.Select(Id).ToList();
        Assert.True(order.LastIndexOf(BanCaWire.GameCreateFish) > order.IndexOf(BanCaWire.GameChangeRound));
        Assert.True(order.IndexOf(BanCaWire.GameParadeStart) < order.IndexOf(BanCaWire.GameChangeRound));
        Assert.Equal(world.Phase(0).Spawns.Count, told.TakeWhile(frame => Id(frame) != BanCaWire.GameParadeStart).Where(frame => Id(frame) == BanCaWire.GameCreateFish).Sum(frame => frame["content"]!.AsArray().Count));
    }

    [Fact]
    public void A_tick_tells_what_arrived_within_it_and_nothing_twice()
    {
        var world = ThiemThu.WorldOf(Seed, RoomKind.Normal);
        var arrival = world.Phase(0).Spawns[5];

        var before = BanCaNarration.Between(world, Start, arrival.AtMs - 100, arrival.AtMs - 1, NoneCaught);
        var at = BanCaNarration.Between(world, Start, arrival.AtMs - 1, arrival.AtMs, NoneCaught);
        var after = BanCaNarration.Between(world, Start, arrival.AtMs, arrival.AtMs + 1, NoneCaught);

        Assert.DoesNotContain(before.Where(frame => Id(frame) == BanCaWire.GameCreateFish).SelectMany(frame => frame["content"]!.AsArray()), fish => fish!["fid"]!.GetValue<long>() == arrival.FishId);
        Assert.Contains(at.Single()["content"]!.AsArray(), fish => fish!["fid"]!.GetValue<long>() == arrival.FishId);
        Assert.DoesNotContain(after.Where(frame => Id(frame) == BanCaWire.GameCreateFish).SelectMany(frame => frame["content"]!.AsArray()), fish => fish!["fid"]!.GetValue<long>() == arrival.FishId);
        Assert.Empty(BanCaNarration.Between(world, Start, 5_000, 5_000, NoneCaught));
    }

    [Fact]
    public void A_joiner_is_shown_the_fish_swimming_with_their_own_build_tick_and_never_a_caught_one()
    {
        var world = ThiemThu.WorldOf(Seed, RoomKind.Normal);
        var now = world.Phase(0).StartMs + 60_000;
        var swimming = world.SwimmingAt(now).Where(spawn => now + BanCaNarration.LeastLeftMs <= spawn.EndMs).ToList();
        var caught = swimming[0].FishId;

        var room = BanCaNarration.Room(world, Start, now, new HashSet<long> { caught });
        var board = Decode(BanCaFrames.Board(Start + now, room, []));

        var data = board["content"]!["rd"]!;
        Assert.Equal(world.Phase(0).SceneKind, data["skd"]!.GetValue<long>());
        Assert.Equal(-1, data["pkd"]!.GetValue<long>());
        Assert.Equal(Start + now, board["content"]!["st"]!.GetValue<long>());
        var shown = data["lf"]!.AsArray();
        Assert.Equal(swimming.Skip(1).Select(spawn => spawn.FishId), shown.Select(fish => fish!["fid"]!.GetValue<long>()));
        Assert.True(swimming.Count > 10);

        // The client rebuilds each path from the frame and starts it mid-way (gfBaseFish.ts:105-107): where the server has it.
        foreach (var fish in shown)
        {
            var spawn = swimming.Single(one => one.FishId == fish!["fid"]!.GetValue<long>());
            var points = fish!["pos"]!.AsArray().Select(point => new PathPoint(point!["x"]!.GetValue<double>(), point["y"]!.GetValue<double>())).ToList();
            var path = FishPath.Of(points, ThiemThu.KindOf((int)fish["fkd"]!.GetValue<long>()).Speed);
            var elapsed = (Start + now - fish["bt"]!.GetValue<long>()) / 1000.0;
            Assert.Equal(spawn.Path.PositionAt(elapsed), path.PositionAt(elapsed));
            Assert.Equal(spawn.Path.Duration, path.Duration);
        }
    }

    [Fact]
    public void A_joiner_during_a_parade_is_shown_its_kind_its_anchor_and_its_caught_slots_at_minus_one()
    {
        var world = ThiemThu.WorldOf(Seed, RoomKind.Normal);
        var phase = world.Phase(1);
        var parade = phase.Parade!;
        var caught = new HashSet<long> { parade.Slots[0].FishId, parade.Slots[3].FishId };

        var board = Decode(BanCaFrames.Board(Start + phase.StartMs + 10_000, BanCaNarration.Room(world, Start, phase.StartMs + 10_000, caught), []));

        var data = board["content"]!["rd"]!;
        Assert.Equal(parade.Shape.ParadeKind, data["pkd"]!.GetValue<long>());
        Assert.Equal(Start + parade.AnchorMs, data["pttl"]!.GetValue<long>());
        Assert.Equal(phase.SceneKind, data["skd"]!.GetValue<long>());
        Assert.Empty(data["lf"]!.AsArray());
        var slots = data["lpf"]!.AsArray().Select(slot => (slot!["fid"]!.GetValue<long>(), slot["fkd"]!.GetValue<long>())).ToList();
        Assert.Equal(parade.Slots.Select(slot => (slot.FishId, caught.Contains(slot.FishId) ? -1L : slot.Kind)), slots);
    }

    [Fact]
    public void A_host_that_rebuilds_the_desk_tells_the_same_world()
    {
        var caught = new HashSet<long> { 7, 12 };
        var first = ThiemThu.WorldOf(Seed, RoomKind.Normal);
        var second = ThiemThu.WorldOf(Seed, RoomKind.Normal);

        // Drawn in another order on the second host: a restart asks for the present first.
        var at = first.Phase(2).StartMs + 30_000;
        var late = Json(BanCaFrames.Board(Start + at, BanCaNarration.Room(second, Start, at, caught), []));
        var told = Tick(second, -100, at, caught).Select(frame => frame.ToJsonString()).ToList();

        Assert.Equal(Json(BanCaFrames.Board(Start + at, BanCaNarration.Room(first, Start, at, caught), [])), late);
        Assert.Equal(Tick(first, -100, at, caught).Select(frame => frame.ToJsonString()), told);
        Assert.DoesNotContain(told, frame => frame.Contains("\"fid\":7,", StringComparison.Ordinal) || frame.Contains("\"fid\":12,", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(2, 10_001)]
    [InlineData(7, 60_001)]
    public void A_desk_reads_the_catches_of_the_phase_under_way_and_the_one_before(int phaseIndex, long from)
    {
        var world = ThiemThu.WorldOf(Seed, RoomKind.Normal);

        Assert.Equal(from, BanCaNarration.RecentFishFrom(world, world.Phase(phaseIndex).StartMs + 1));
    }

    [Fact]
    public void The_desk_frames_are_the_clients()
    {
        Assert.Equal(
            """{"requestId":2001,"content":{"staId":2,"dId":41,"bc":[100,200],"kind":1,"fs":[0.15,0.25],"tgt":5,"lItm":[],"toc":"VND","cr":1,"jpif":[0,0,0,0,0,0]}}""",
            Json(BanCaFrames.GameLogin(2, 41, 1, [100, 200], BanCaFrames.NoDragonJackpots)));
        Assert.Equal(
            """{"requestId":2003,"content":{"staId":1,"uid":9,"nn":"player9","av":"avatar_10","wl":5000,"bmul":100,"skInf":[]}}""",
            Json(BanCaFrames.PlayerEnter(new BanCaSeatShown(1, 9, "player9", "avatar_10", 5_000, 100))));
        Assert.Equal("""{"requestId":2008,"content":{"staId":3}}""", Json(BanCaFrames.Exit(3)));
        Assert.Equal("""{"requestId":2028,"content":{"skd":2}}""", Json(BanCaFrames.ChangeRound(2)));
        Assert.Equal("""{"requestId":2029,"content":{"code":205}}""", Json(BanCaFrames.GameError(BanCaWire.Codes.NotEnoughToFire)));
        Assert.Equal("""{"requestId":2037,"content":{"staId":0,"wl":123}}""", Json(BanCaFrames.Wallet(0, 123)));
        Assert.Equal(
            """{"requestId":2006,"content":[{"fid":3,"fkd":8,"bt":99,"pos":[{"x":-200.5,"y":10},{"x":1500,"y":700.25}],"tf":0,"etf":0}]}""",
            Json(BanCaFrames.CreateFish([new BanCaFishShown(3, 8, 99, [(-200.5, 10), (1500, 700.25)])])));
        Assert.Equal(
            """{"requestId":2022,"content":{"pkd":1,"lf":[{"fid":10001,"fkd":2},{"fid":10002,"fkd":9}],"skd":3}}""",
            Json(BanCaFrames.ParadeStart(1, [(10_001, 2), (10_002, 9)], 3)));
    }

    /// <summary>The world told in ticks of 100 ms, as a desk does.</summary>
    private static List<JsonObject> Tick(FishSchedule world, long from, long to, IReadOnlySet<long> caught)
    {
        var told = new List<JsonObject>();
        for (var at = from; at < to; at += 100)
        {
            told.AddRange(BanCaNarration.Between(world, Start, at, Math.Min(at + 100, to), caught).Select(Decode));
        }

        return told;
    }

    /// <summary>Each fish of each 2006, with the tick that told it.</summary>
    private static List<(long From, long To, JsonObject Fish)> Ticked(FishSchedule world, long from, long to, IReadOnlySet<long> caught)
    {
        var told = new List<(long, long, JsonObject)>();
        for (var at = from; at < to; at += 100)
        {
            var until = Math.Min(at + 100, to);
            foreach (var frame in BanCaNarration.Between(world, Start, at, until, caught).Select(Decode).Where(frame => Id(frame) == BanCaWire.GameCreateFish))
            {
                told.AddRange(frame["content"]!.AsArray().Select(fish => (at, until, fish!.AsObject())));
            }
        }

        return told;
    }

    private static long Id(JsonObject frame) => frame["requestId"]!.GetValue<long>();

    /// <summary>Through the socket's codec: what the client decodes.</summary>
    private static JsonObject Decode(JsonObject frame) => WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(frame), 100_000)!.AsObject();

    private static string Json(JsonObject frame) => Decode(frame).ToJsonString();

    [Fact]
    public void Room_3_tells_the_dragons_warning_then_the_dragon_and_shows_it_to_a_joiner_while_it_swims()
    {
        var world = ThiemThu.WorldOf(Seed, RoomKind.Dragon);
        var dragon = world.Phase(0).Dragon!;

        var frames = BanCaNarration.Between(world, Start, dragon.WarnAtMs - 1, dragon.AtMs, NoneCaught);
        Assert.Equal(BanCaWire.GameBossWarning, frames[0]["requestId"]!.GetValue<long>());
        var created = frames.Last(frame => frame["requestId"]!.GetValue<long>() == BanCaWire.GameCreateFish)["content"]!.AsArray();
        Assert.Equal(
            $$"""{"fid":{{dragon.FishId}},"fkd":32,"bt":{{Start + dragon.AtMs}},"pos":[],"tf":0,"etf":0,"isL":{{(dragon.FromLeft ? "true" : "false")}}}""",
            created[^1]!.ToJsonString());

        var joined = BanCaNarration.Room(world, Start, dragon.AtMs + 5_000, NoneCaught);
        Assert.Contains(joined.Fish, fish => fish.FishId == dragon.FishId && fish.Kind == FishKinds.Dragon && fish.FromLeft == dragon.FromLeft);
        Assert.DoesNotContain(BanCaNarration.Room(world, Start, dragon.AtMs + 5_000, new HashSet<long> { dragon.FishId }).Fish, fish => fish.FishId == dragon.FishId);
        Assert.DoesNotContain(BanCaNarration.Room(world, Start, dragon.EndMs, NoneCaught).Fish, fish => fish.FishId == dragon.FishId);
        Assert.DoesNotContain(BanCaNarration.Between(ThiemThu.WorldOf(Seed, RoomKind.Normal), Start, 0, 120_000, NoneCaught), frame => frame["requestId"]!.GetValue<long>() == BanCaWire.GameBossWarning);
    }

}
