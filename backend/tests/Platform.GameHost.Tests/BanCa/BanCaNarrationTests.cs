using System.Text.Json.Nodes;
using Games.BanCa;
using Games.BanCa.HaiThan;
using Games.BanCa.ThiemThu;
using Platform.GameHost.Games.BanCa;
using Platform.GameHost.Games.BanCa.HaiThan;
using Platform.GameHost.Games.BanCa.ThiemThu;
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

    /// <summary>Thiềm Thừ's frames (Sunwin's bundle): the dragon from its side.</summary>
    private static readonly BanCaThiemThuWire Wire = new();

    /// <summary>Hải Thần's frames (the gen-B bundle): the dragon along its path, 2002 with <c>lpf</c> always.</summary>
    private static readonly BanCaHaiThanWire HaiThanWire = new();

    /// <summary>Hải Thần's rules (2400): its lucky fish, its parade 0 with Trấn Hải Thần.</summary>
    private static BanCaRules HaiThan => BanCaHaiThanRules.Rules;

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

        var before = BanCaNarration.Between(world, Start, arrival.AtMs - 100, arrival.AtMs - 1, NoneCaught, Wire);
        var at = BanCaNarration.Between(world, Start, arrival.AtMs - 1, arrival.AtMs, NoneCaught, Wire);
        var after = BanCaNarration.Between(world, Start, arrival.AtMs, arrival.AtMs + 1, NoneCaught, Wire);

        Assert.DoesNotContain(before.Where(frame => Id(frame) == BanCaWire.GameCreateFish).SelectMany(frame => frame["content"]!.AsArray()), fish => fish!["fid"]!.GetValue<long>() == arrival.FishId);
        Assert.Contains(at.Single()["content"]!.AsArray(), fish => fish!["fid"]!.GetValue<long>() == arrival.FishId);
        Assert.DoesNotContain(after.Where(frame => Id(frame) == BanCaWire.GameCreateFish).SelectMany(frame => frame["content"]!.AsArray()), fish => fish!["fid"]!.GetValue<long>() == arrival.FishId);
        Assert.Empty(BanCaNarration.Between(world, Start, 5_000, 5_000, NoneCaught, Wire));
    }

    [Fact]
    public void A_joiner_is_shown_the_fish_swimming_with_their_own_build_tick_and_never_a_caught_one()
    {
        var world = ThiemThu.WorldOf(Seed, RoomKind.Normal);
        var now = world.Phase(0).StartMs + 60_000;
        var swimming = world.SwimmingAt(now).Where(spawn => now + BanCaNarration.LeastLeftMs <= spawn.EndMs).ToList();
        var caught = swimming[0].FishId;

        var room = BanCaNarration.Room(world, Start, now, new HashSet<long> { caught }, Wire);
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

        var board = Decode(BanCaFrames.Board(Start + phase.StartMs + 10_000, BanCaNarration.Room(world, Start, phase.StartMs + 10_000, caught, Wire), []));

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
        var late = Json(BanCaFrames.Board(Start + at, BanCaNarration.Room(second, Start, at, caught, Wire), []));
        var told = Tick(second, -100, at, caught).Select(frame => frame.ToJsonString()).ToList();

        Assert.Equal(Json(BanCaFrames.Board(Start + at, BanCaNarration.Room(first, Start, at, caught, Wire), [])), late);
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
            told.AddRange(BanCaNarration.Between(world, Start, at, Math.Min(at + 100, to), caught, Wire).Select(Decode));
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
            foreach (var frame in BanCaNarration.Between(world, Start, at, until, caught, Wire).Select(Decode).Where(frame => Id(frame) == BanCaWire.GameCreateFish))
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

        var frames = BanCaNarration.Between(world, Start, dragon.WarnAtMs - 1, dragon.AtMs, NoneCaught, Wire);
        Assert.Equal(BanCaWire.GameBossWarning, frames[0]["requestId"]!.GetValue<long>());
        var created = frames.Last(frame => frame["requestId"]!.GetValue<long>() == BanCaWire.GameCreateFish)["content"]!.AsArray();
        Assert.Equal(
            $$"""{"fid":{{dragon.FishId}},"fkd":32,"bt":{{Start + dragon.AtMs}},"pos":[],"tf":0,"etf":0,"isL":{{(dragon.FromLeft ? "true" : "false")}}}""",
            created[^1]!.ToJsonString());

        var joined = BanCaNarration.Room(world, Start, dragon.AtMs + 5_000, NoneCaught, Wire);
        Assert.Contains(joined.Fish, fish => fish.FishId == dragon.FishId && fish.Kind == FishKinds.Dragon && fish.FromLeft == dragon.FromLeft);
        Assert.DoesNotContain(BanCaNarration.Room(world, Start, dragon.AtMs + 5_000, new HashSet<long> { dragon.FishId }, Wire).Fish, fish => fish.FishId == dragon.FishId);
        Assert.DoesNotContain(BanCaNarration.Room(world, Start, dragon.EndMs, NoneCaught, Wire).Fish, fish => fish.FishId == dragon.FishId);
        Assert.DoesNotContain(BanCaNarration.Between(ThiemThu.WorldOf(Seed, RoomKind.Normal), Start, 0, 120_000, NoneCaught, Wire), frame => frame["requestId"]!.GetValue<long>() == BanCaWire.GameBossWarning);
    }

    /// <summary>
    /// Hải Thần's room (step B4.4; docs/cong/go88/HOP-DONG-BAN-CA.md §4.4, §4.5): parade 0's Trấn Hải Thần shown to a joiner with the
    /// items still on it — all five before a piece is written, the gem alone after four, none once it is caught (its slot −1) — while
    /// 2022 never carries them (full armour); the guards and every other slot without <c>lItm</c>.
    /// </summary>
    [Fact]
    public void Hai_Thans_room_shows_its_mini_boss_with_the_items_its_written_pieces_left()
    {
        var world = HaiThan.WorldOf(Seed, RoomKind.Normal);
        var phase = Enumerable.Range(0, 200).Select(world.Phase).First(phase => phase.Parade is { Shape.ParadeKind: 0 });
        var parade = phase.Parade!;
        var boss = parade.Slots.Single(slot => slot.Kind == MiniBoss.Kind).FishId;
        var at = parade.FromMs + 1_000;

        Assert.Equal([2, 3, 4, 5, 6], BanCaNarration.Room(world, Start, at, NoneCaught, HaiThanWire).Parade!.Items[boss]);
        Assert.Equal([2, 3, 6], BanCaNarration.Room(world, Start, at, NoneCaught, HaiThanWire, bossBroken: fishId => fishId == boss ? 2 : 0).Parade!.Items[boss]);
        Assert.Equal([6], BanCaNarration.Room(world, Start, at, NoneCaught, HaiThanWire, bossBroken: _ => 4).Parade!.Items[boss]);
        var shown = BanCaNarration.Room(world, Start, at, NoneCaught, HaiThanWire, bossBroken: _ => 1).Parade!;
        Assert.Equal([boss], shown.Items.Keys);

        // On the wire: lItm on the boss's slot alone.
        var slots = Decode(HaiThanWire.Board(Start + at, BanCaNarration.Room(world, Start, at, NoneCaught, HaiThanWire, bossBroken: _ => 1), []))["content"]!["rd"]!["lpf"]!.AsArray();
        Assert.Equal(parade.Slots.Count, slots.Count);
        Assert.Equal("""{"fid":BOSS,"fkd":33,"lItm":[2,3,4,6]}""".Replace("BOSS", boss.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal), slots[0]!.ToJsonString());
        Assert.Single(slots, slot => slot!["lItm"] is not null);

        // Caught: its slot −1, no items; 2022 the full armour.
        var caught = BanCaNarration.Room(world, Start, at, new HashSet<long> { boss }, HaiThanWire, bossBroken: _ => 5).Parade!;
        Assert.Empty(caught.Items);
        Assert.Equal(-1, caught.Slots[0].Kind);
        var start = BanCaNarration.Between(world, Start, phase.StartMs - 1, phase.StartMs, NoneCaught, HaiThanWire).Select(Decode).Single(frame => Id(frame) == BanCaWire.GameParadeStart);
        Assert.Equal(parade.Slots.Count, start["content"]!["lf"]!.AsArray().Count);
        Assert.DoesNotContain(start["content"]!["lf"]!.AsArray(), slot => slot!["lItm"] is not null);
    }

    /// <summary>
    /// Hải Thần's lucky fish with their times (<c>mul</c>, gfBaseFish.js:120, 195-202 of the gen-B client) — in 2006 and in a joiner's 2002 —
    /// and its dragon along its path (<c>ip</c>, never <c>isL</c>); 2002 with <c>lpf</c> even without a parade. Thiềm Thừ's world has no
    /// lucky fish: none of its fish carries <c>mul</c> or <c>ip</c>, its 2002 no <c>lpf</c> without a parade.
    /// </summary>
    [Fact]
    public void Hai_Thans_lucky_fish_carry_their_times_and_its_dragon_its_path()
    {
        var world = HaiThan.WorldOf(Seed, RoomKind.Normal);
        var lucky = Enumerable.Range(0, 40).Select(index => world.Phase(index * 2)).Where(phase => phase.Kind == PhaseKind.Normal)
            .SelectMany(phase => phase.Spawns).First(spawn => spawn.Lucky > LuckyFish.None && spawn.EndMs - spawn.AtMs > 5_000);
        var plain = world.PhaseAt(lucky.AtMs).Spawns.First(spawn => spawn.Lucky == LuckyFish.None && spawn.AtMs <= lucky.AtMs + 1_000 && lucky.AtMs + 1_000 + BanCaNarration.LeastLeftMs <= spawn.EndMs);

        var arrived = BanCaNarration.Between(world, Start, lucky.AtMs - 1, lucky.AtMs, NoneCaught, HaiThanWire).Select(Decode)
            .Where(frame => Id(frame) == BanCaWire.GameCreateFish).SelectMany(frame => frame["content"]!.AsArray()).Single(fish => fish!["fid"]!.GetValue<long>() == lucky.FishId)!;
        Assert.Equal(lucky.Lucky, arrived["mul"]!.GetValue<long>());

        var room = BanCaNarration.Room(world, Start, lucky.AtMs + 1_000, NoneCaught, HaiThanWire);
        Assert.Equal(lucky.Lucky, room.Fish.Single(fish => fish.FishId == lucky.FishId).Lucky);
        Assert.Null(room.Fish.Single(fish => fish.FishId == plain.FishId).Lucky);
        var data = Decode(HaiThanWire.Board(Start + lucky.AtMs + 1_000, room, []))["content"]!["rd"]!;
        Assert.Equal("[]", data["lpf"]!.ToJsonString());
        Assert.Equal(-1, data["pkd"]!.GetValue<long>());
        Assert.Null(data["lf"]!.AsArray().Single(fish => fish!["fid"]!.GetValue<long>() == plain.FishId)!["mul"]);

        var dragons = HaiThan.WorldOf(Seed, RoomKind.Dragon);
        var dragon = dragons.Phase(0).Dragon!;
        var told = BanCaNarration.Between(dragons, Start, dragon.AtMs - 1, dragon.AtMs, NoneCaught, HaiThanWire).Select(Decode)
            .Where(frame => Id(frame) == BanCaWire.GameCreateFish).SelectMany(frame => frame["content"]!.AsArray()).Single(fish => fish!["fid"]!.GetValue<long>() == dragon.FishId)!;
        Assert.Equal(
            $$"""{"fid":{{dragon.FishId}},"fkd":32,"bt":{{Start + dragon.AtMs}},"pos":[],"tf":0,"etf":0,"ip":{{dragon.Path}}}""",
            told.ToJsonString());
        var joined = BanCaNarration.Room(dragons, Start, dragon.AtMs + 5_000, NoneCaught, HaiThanWire).Fish.Single(fish => fish.FishId == dragon.FishId);
        Assert.Equal((null, dragon.Path), (joined.FromLeft, joined.PathId));

        // Thiềm Thừ: ten minutes of a world told, and a joiner at each minute — no mul, no ip, no lpf without a parade.
        var thiemThu = ThiemThu.WorldOf(Seed, RoomKind.Dragon);
        var fishTold = BanCaNarration.Between(thiemThu, Start, -1, 600_000, NoneCaught, Wire).Select(Decode)
            .Where(frame => Id(frame) == BanCaWire.GameCreateFish).SelectMany(frame => frame["content"]!.AsArray()).ToList();
        Assert.True(fishTold.Count > 100, $"only {fishTold.Count} fish told");
        Assert.Contains(fishTold, fish => fish!["isL"] is not null);
        Assert.All(fishTold, fish => Assert.True(fish!["mul"] is null && fish["ip"] is null));
        foreach (var minute in Enumerable.Range(0, 10))
        {
            var board = Decode(Wire.Board(Start + (minute * 60_000), BanCaNarration.Room(thiemThu, Start, minute * 60_000, NoneCaught, Wire), []))["content"]!["rd"]!;
            Assert.Equal(board["pkd"]!.GetValue<long>() >= 0, board["lpf"] is not null);
            Assert.DoesNotContain("lItm", board.ToJsonString(), StringComparison.Ordinal);
        }
    }
}
