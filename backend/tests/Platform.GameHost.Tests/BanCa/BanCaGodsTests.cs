using System.Text.Json.Nodes;
using Games.BanCa;
using Games.BanCa.HaiThan;
using MessagePack;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.GameHost.Games.BanCa;
using Platform.GameHost.Games.BanCa.HaiThan;
using Platform.GameHost.Games.BanCa.ThiemThu;
using Platform.Infrastructure.Games.BanCa;
using Platform.Protocol;
using Platform.Protocol.BanCa;

namespace Platform.GameHost.Tests.BanCa;

/// <summary>
/// Hải Thần's room 4, "Đón Lộc Thần Tiền" (step P4c; docs/cong/go88/HOP-DONG-BAN-CA.md §2.1, §2.2, §5, §6; docs/THIET-KE-BAN-CA.md §2.9):
/// the gods' frames as ktek_fish_1999 reads them — every trap of the contract's §10 they can fall into —, a god's way in, and a desk's
/// decisions on its gods and what it tells of them, the money's draws planned. No database: the frames, the world and the desk alone.
/// F9 = subgames/ktek_fish_1999/scripts of the gen-B client.
/// </summary>
public sealed class BanCaGodsTests
{
    private static readonly BanCaHaiThanWire HaiThan = new();
    private static readonly BanCaThiemThuWire ThiemThu = new();

    private const long Seed = 0x1999_0004;
    private const long Session = 7;
    private const long Bet = 1_000;
    private static readonly DateTimeOffset WorldStart = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000);
    private static readonly FishSchedule World = BanCaHaiThanRules.Rules.WorldOf(Seed, RoomKind.Frog);

    private static readonly HashSet<long> NoneCaught = [];

    /// <summary>Hải Thần's room 4 as V605 writes it: room 3's seven levels, 96%.</summary>
    private static readonly RoomRules Room4 = new(RoomKind.Frog, [100, 200, 500, 1_000, 2_000, 5_000, 10_000], 9_600);

    [Fact]
    public void The_numbers_of_the_gods_are_the_bundles()
    {
        // NetworkParser1999.js:24-27 (1012, 2034); GoldenGodConfig1999.js:141-143 (2057); Config1999.js:80-81 (39, 79).
        Assert.Equal(
            (1012, 2034, 2057, 79, 39),
            (BanCaWire.LobbyGodJackpot, BanCaWire.GameGodJackpot, BanCaWire.GameGoldenGodGone, FishKinds.GoldenGod, FishKinds.SilverGod));
        Assert.Equal(RoomBoss.Gods, BanCaHaiThanRules.Rules.PlanOf(RoomKind.Frog).Boss);
    }

    /// <summary>
    /// §2.2, §10: 1012 and 2034 are ONE object <c>{kind, am}</c> each — <c>kind</c> the god's KindID, <c>am</c> its amount
    /// (F9/T337/MainController1999.js:30-33; F9/T336/DataStore1999.js:42-46) — the golden god's then the silver god's, never an array.
    /// </summary>
    [Fact]
    public void The_gods_jackpots_are_one_object_each_never_an_array()
    {
        var gods = new Dictionary<BanCaPot, long> { [BanCaPot.Silver] = 9, [BanCaPot.Golden] = 7 };
        foreach (var requestId in new[] { BanCaWire.LobbyGodJackpot, BanCaWire.GameGodJackpot })
        {
            var frames = HaiThan.GodJackpots(requestId, gods);
            Assert.Equal(
                [$$$"""{"requestId":{{{requestId}}},"content":{"kind":79,"am":7}}""", $$$"""{"requestId":{{{requestId}}},"content":{"kind":39,"am":9}}"""],
                frames.Select(RoundTrip));
            Assert.All(frames, frame => Assert.Equal(MessagePackType.Map, ContentType(frame)));
        }

        Assert.Empty(HaiThan.GodJackpots(BanCaWire.LobbyGodJackpot, new Dictionary<BanCaPot, long>()));
        Assert.Empty(ThiemThu.GodJackpots(BanCaWire.LobbyGodJackpot, gods));
    }

    /// <summary>
    /// §2.1: <c>jpifn {"79": X, "39": Y}</c> in a 1001, 1005, 2001 — both keys, strings, where each god's jackpot is full
    /// (F9/T336/DataStore1999.js:73-82 reads both unguarded once the key is there); a row without its ceiling: no <c>jpifn</c> at all, the
    /// client's defaults stand. Thiềm Thừ's frames are left as they are.
    /// </summary>
    [Fact]
    public void Jpifn_carries_both_ceilings_or_is_not_sent()
    {
        BanCaPotRow[] pots = [new(BanCaPot.Silver, 2_000_000, 10_000_000), new(BanCaPot.Golden, 10_000_000, 80_000_000)];
        var login = HaiThan.WithGodCeilings(BanCaFrames.LobbyResume(5, [1]), pots);
        Assert.Equal("""{"79":80000000,"39":10000000}""", Decode(login)["content"]!["jpifn"]!.ToJsonString());

        var reader = new MessagePackReader(WireCodec.EncodeMessagePack(login));
        Assert.Equal(2, reader.ReadMapHeader());
        reader.Skip();
        reader.Skip();
        reader.ReadString();
        var fields = reader.ReadMapHeader();
        for (var field = 0; field < fields; field++)
        {
            if (reader.ReadString() != "jpifn")
            {
                reader.Skip();
                continue;
            }

            Assert.Equal(2, reader.ReadMapHeader());
            Assert.Equal(MessagePackType.String, reader.NextMessagePackType);
        }

        Assert.Null(Decode(HaiThan.WithGodCeilings(BanCaFrames.LobbyResume(5, [1]), [pots[1]]))["content"]!["jpifn"]);
        Assert.Equal(
            WireCodec.EncodeMessagePack(BanCaFrames.LobbyResume(5, [1])).ToArray(),
            WireCodec.EncodeMessagePack(ThiemThu.WithGodCeilings(BanCaFrames.LobbyResume(5, [1]), pots)).ToArray());
    }

    /// <summary>
    /// §5: 2042 of the golden god is a BARE array of <c>{iid, staId, grw}</c> (F9/T343/GodEffectLayer1999.js:87-100); the silver god drops
    /// none — a 2042 while it is the client's boss would be read as its items (F9/T343/GodManager1999.js:73-78): never sent.
    /// </summary>
    [Fact]
    public void The_golden_gods_items_are_a_bare_array_and_the_silver_god_drops_none()
    {
        var (golden, silver) = (Visit(golden: true), Visit(golden: false));
        var items = HaiThan.GodItems(golden, [(1, 0, 2_000), (7, 2, 100_000)])!;
        Assert.Equal("""{"requestId":2042,"content":[{"iid":1,"staId":0,"grw":2000},{"iid":7,"staId":2,"grw":100000}]}""", RoundTrip(items));
        Assert.Equal(MessagePackType.Array, ContentType(items));

        Assert.Null(HaiThan.GodItems(silver, [(1, 0, 2_000)]));
        Assert.Null(HaiThan.GodItems(golden, []));
        Assert.Null(ThiemThu.GodItems(golden, [(1, 0, 2_000)]));
    }

    /// <summary>
    /// §5: 2043 <c>{w: true, r: [{staId, wam}]}</c> — one winner (F9/T343/GoldenGod1999.js:192-195; SilverGod1999.js:56-59) —; 2057
    /// <c>{}</c>, its content not read. Thiềm Thừ has neither.
    /// </summary>
    [Fact]
    public void A_god_popped_is_w_true_with_its_one_winner_and_a_god_gone_is_empty()
    {
        Assert.Equal("""{"requestId":2043,"content":{"w":true,"r":[{"staId":1,"wam":5}]}}""", RoundTrip(HaiThan.GodPopped(1, 5)!));
        Assert.Equal("""{"requestId":2057,"content":{}}""", RoundTrip(HaiThan.GodGone()!));
        Assert.Null(ThiemThu.GodPopped(1, 5));
        Assert.Null(ThiemThu.GodGone());
    }

    /// <summary>
    /// §5: a god's warning is the dragon's 2044, 4 s before it; then the god in 2006 — the golden one <c>pos []</c> with its <c>ip</c>
    /// (1..12) and <c>dur</c>, the silver one its two points and <c>dur</c>, no <c>ip</c> —; a joiner's 2002 shows it while it swims with a
    /// second of its way left, never once it popped or vanished.
    /// </summary>
    [Fact]
    public void A_god_is_warned_then_comes_in_2006_and_is_in_the_room_while_it_swims()
    {
        foreach (var god in new[] { Visit(golden: true), Visit(golden: false) })
        {
            var start = WorldStart.ToUnixTimeMilliseconds();
            Assert.Contains(BanCaWire.GameBossWarning, BanCaNarration.Between(World, start, god.WarnAtMs - 1, god.WarnAtMs, NoneCaught, HaiThan).Select(Id));
            Assert.DoesNotContain(BanCaWire.GameBossWarning, BanCaNarration.Between(World, start, god.WarnAtMs, god.EndMs, NoneCaught, HaiThan).Select(Id));
            var arrival = BanCaNarration.Between(World, start, god.AtMs - 1, god.AtMs, NoneCaught, HaiThan).Single();
            var shown = Decode(arrival)["content"]!.AsArray().Single(fish => fish!["fid"]!.GetValue<long>() == god.FishId)!.AsObject();
            Assert.Equal((long)god.Kind, shown["fkd"]!.GetValue<long>());
            Assert.Equal(start + god.AtMs, shown["bt"]!.GetValue<long>());
            Assert.Equal((long)god.DurationMs, shown["dur"]!.GetValue<long>());
            if (god.Golden)
            {
                Assert.Equal("[]", shown["pos"]!.ToJsonString());
                Assert.Equal((long)god.Path, shown["ip"]!.GetValue<long>());
                Assert.InRange(god.Path, 1, Gods.GoldenPaths);
            }
            else
            {
                Assert.Equal(2, shown["pos"]!.AsArray().Count);
                Assert.False(shown.ContainsKey("ip"));
                Assert.Equal(Gods.SilverStaysMs, god.DurationMs);
            }

            bool InRoom(long now, IReadOnlySet<long> killed) => BanCaNarration.Room(World, start, now, killed, HaiThan).Fish.Any(fish => fish.FishId == god.FishId);
            Assert.True(InRoom(god.AtMs + 1_000, NoneCaught));
            Assert.False(InRoom(god.EndMs - 500, NoneCaught));
            Assert.False(InRoom(god.AtMs + 1_000, new HashSet<long> { god.FishId }));
        }
    }

    /// <summary>
    /// The golden god (§2.9): a hit's item (ItemID 1, ×2) — no catch, the house's —; its 2042 once its batch is written, to the seat, told
    /// once whatever read brings it again; with no jackpot read here, items still drop and no hit pops; read, a hit that drops none pops it
    /// — one pop a visit while its batch is written —; written, 2043 to the winner's seat; every hit after misses.
    /// </summary>
    [Fact]
    public void The_golden_god_drops_an_item_then_pops_its_jackpot_each_told_once_written_and_then_misses()
    {
        var god = Visit(golden: true);
        var (desk, draws, heard, jackpots) = Desk(god);
        var at = HostAt(god.AtMs + 3_000);

        draws.Plan(0);
        var item = desk.Decide(god.FishId, Session, Bet, at, holdsLaser: false);
        Assert.Equal((FishKinds.GoldenGod, 0, (BanCaPopAsk?)null), (item.Kind, item.Multiplier, item.Pop));
        Assert.Equal(new BanCaAward(BanCaAwardKind.GodItem, 1, null, null, 2), item.Award);
        Assert.Empty(item.Along);

        // Its batch written: 2042 to its seat; the same row read again is not told again.
        desk.BossesWritten(Session, Batch(god, item), Written() with { Awards = [new BanCaAwarded(1, god.FishId, item.Award!, Bet, 2 * Bet)] });
        Assert.Equal("""{"requestId":2042,"content":[{"iid":1,"staId":0,"grw":2000}]}""", Assert.Single(heard, IsId(BanCaWire.GameBossAward)).ToJsonString());
        desk.GodRead(god, new BanCaGodRows([(Session, 1, 1, 2 * Bet)], null), god.AtMs + 3_500);
        Assert.Single(heard, IsId(BanCaWire.GameBossAward));

        // No jackpot read: a hit that drops none does not pop.
        draws.Plan(GoldenGod.ItemDraw - 1, 0);
        Assert.Null(desk.Decide(god.FishId, Session, Bet, at, holdsLaser: false).Pop);

        // Read: it pops; a second pop waits for the first one's batch.
        jackpots[BanCaPot.Golden] = 10_000_000;
        draws.Plan(GoldenGod.ItemDraw - 1, 0);
        var pop = desk.Decide(god.FishId, Session, Bet, at, holdsLaser: false);
        Assert.Equal(new BanCaPopAsk((short)RoomKind.Frog, BanCaPopCause.GoldenGod, null), pop.Pop);
        Assert.Null(pop.Award);
        draws.Plan(GoldenGod.ItemDraw - 1, 0);
        Assert.Null(desk.Decide(god.FishId, Session + 1, Bet, at, holdsLaser: false).Pop);

        desk.BossesWritten(Session, Batch(god, pop), Written() with
        {
            Pops = [new BanCaPopped(2, god.FishId, (short)RoomKind.Frog, BanCaPopCause.GoldenGod, Bet, 10_000_000, 10_000_000)],
        });
        Assert.Equal("""{"requestId":2043,"content":{"w":true,"r":[{"staId":0,"wam":10000000}]}}""", Assert.Single(heard, IsId(BanCaWire.GameBossEnd)).ToJsonString());

        draws.Plan(0);
        var after = desk.Decide(god.FishId, Session, Bet, at, holdsLaser: false);
        Assert.Equal((0, (BanCaAward?)null, (BanCaPopAsk?)null), (after.Multiplier, after.Award, after.Pop));
        desk.GodRead(god, new BanCaGodRows([], (Session, 10_000_000)), god.AtMs + 4_000);
        Assert.Single(heard, IsId(BanCaWire.GameBossEnd));
    }

    /// <summary>
    /// The silver god (§2.9): no jackpot read here, a hit misses without a draw (the brake closed); read, a hit pops it or nothing — never an
    /// item. Its pop's winner left: no seat for its 2043 (the client would throw), the god vanishes (2057).
    /// </summary>
    [Fact]
    public void The_silver_god_pops_only_against_a_jackpot_read_and_vanishes_when_its_winner_left()
    {
        var god = Visit(golden: false);
        var (desk, draws, heard, jackpots) = Desk(god);
        var at = HostAt(god.AtMs + 3_000);

        draws.Plan(0, 0);
        Assert.Null(desk.Decide(god.FishId, Session, Bet, at, holdsLaser: false).Pop);
        Assert.Equal(2, draws.Left);

        jackpots[BanCaPot.Silver] = 2_000_000;
        draws.Plan(int.MaxValue);
        var missed = desk.Decide(god.FishId, Session, Bet, at, holdsLaser: false);
        Assert.Equal(((BanCaAward?)null, (BanCaPopAsk?)null), (missed.Award, missed.Pop));
        draws.Plan(0);
        var pop = desk.Decide(god.FishId, Session + 1, Bet, at, holdsLaser: false);
        Assert.Equal(new BanCaPopAsk((short)RoomKind.Frog, BanCaPopCause.SilverGod, null), pop.Pop);

        // Its winner's seat is gone by the time its pop is read: 2057, never a 2043 without its seat.
        desk.GodRead(god, new BanCaGodRows([], (Session + 1, 2_000_000)), god.AtMs + 3_500);
        Assert.DoesNotContain(heard, IsId(BanCaWire.GameBossEnd));
        Assert.Equal("""{"requestId":2057,"content":{}}""", Assert.Single(heard, IsId(BanCaWire.GameGoldenGodGone)).ToJsonString());
    }

    /// <summary>
    /// §5, the lead's Q7: the golden jackpot popped at ANOTHER desk of the room, after this desk's golden god came — 2057 here, once, and every
    /// hit on it from then misses. Not for a pop of this desk, one from before the god came, a silver pop, or a silver god here.
    /// </summary>
    [Fact]
    public void A_golden_pop_at_another_desk_vanishes_the_golden_god_here_once_and_its_hits_miss_after()
    {
        var god = Visit(golden: true);
        var (desk, draws, heard, _) = Desk(god);
        var at = HostAt(god.AtMs + 3_000);
        var came = WorldStart.AddMilliseconds(god.AtMs);

        desk.GodsPoppedElsewhere([Pop(BanCaPopCause.GoldenGod, deskId: 1, came.AddSeconds(1)), Pop(BanCaPopCause.GoldenGod, deskId: 2, came.AddSeconds(-1)), Pop(BanCaPopCause.SilverGod, deskId: 2, came.AddSeconds(1))]);
        Assert.Empty(heard);
        draws.Plan(0);
        Assert.NotNull(desk.Decide(god.FishId, Session, Bet, at, holdsLaser: false).Award);

        desk.GodsPoppedElsewhere([Pop(BanCaPopCause.GoldenGod, deskId: 2, came.AddSeconds(1))]);
        desk.GodsPoppedElsewhere([Pop(BanCaPopCause.GoldenGod, deskId: 3, came.AddSeconds(2))]);
        Assert.Equal("""{"requestId":2057,"content":{}}""", Assert.Single(heard).ToJsonString());
        draws.Plan(0);
        var after = desk.Decide(god.FishId, Session, Bet, at, holdsLaser: false);
        Assert.Equal((0, (BanCaAward?)null, (BanCaPopAsk?)null), (after.Multiplier, after.Award, after.Pop));

        var silver = Visit(golden: false);
        var (silverDesk, _, silverHeard, _) = Desk(silver);
        silverDesk.GodsPoppedElsewhere([Pop(BanCaPopCause.GoldenGod, deskId: 2, WorldStart.AddMilliseconds(silver.AtMs + 1_000))]);
        Assert.Empty(silverHeard);
    }

    /// <summary>
    /// §5: a god that swims out unpopped ends with NO frame — the client's god dies at its path's end; a <c>w: false</c> would break a
    /// winner's popup (F9/T343/GodEffectLayer1999.js:57-69). Read at its end and the margin: over, nothing told.
    /// </summary>
    [Fact]
    public void A_god_that_swam_out_unpopped_ends_with_no_frame()
    {
        foreach (var god in new[] { Visit(golden: true), Visit(golden: false) })
        {
            var (desk, _, heard, _) = Desk(god, hostMs: god.EndMs + BanCaDesk.DragonEndMarginMs + 100);
            Assert.Equal(god.FishId, desk.GodReadStarts(god.EndMs + BanCaDesk.DragonEndMarginMs + 100)?.FishId);
            desk.GodRead(god, new BanCaGodRows([], null), god.EndMs + BanCaDesk.DragonEndMarginMs + 100);
            Assert.Null(desk.GodReadStarts(god.EndMs + BanCaDesk.DragonEndMarginMs + 200));
            Assert.DoesNotContain(heard, frame => IsId(BanCaWire.GameBossEnd)(frame) || IsId(BanCaWire.GameGoldenGodGone)(frame));
        }
    }

    /// <summary>
    /// The lead's Q11, M10: room 4 of Hải Thần is the gods' (<see cref="WorldPlan.Boss"/>), never the frog's — a hit on the frog's id is a
    /// miss, nothing awarded, nothing popped, however the draw falls.
    /// </summary>
    [Fact]
    public void Hai_Thans_room_4_has_no_frog()
    {
        var god = Visit(golden: true);
        var (desk, draws, heard, jackpots) = Desk(god, hostMs: 60_000);
        jackpots[BanCaPot.Golden] = 10_000_000;
        Assert.Equal(RoomBoss.Gods, desk.Boss);
        for (var draw = 0; draw < 3; draw++)
        {
            draws.Plan(draw, draw, draw);
            var hit = desk.Decide(BanCaGame.FrogFishId(1), Session, Bet, HostAt(60_000), holdsLaser: false);
            Assert.Equal((0, (BanCaAward?)null, (BanCaPopAsk?)null), (hit.Multiplier, hit.Award, hit.Pop));
        }

        Assert.Empty(heard);
    }

    /// <summary>
    /// The admin's order on a god's jackpot (step P4d; docs/THIET-KE-BAN-CA.md §11): the ordered player's next hit on THAT god pops its
    /// jackpot — no draw, no item, past the auto-lose dial —, carrying the order; another player's hit, a hit on the other god, a hit while
    /// sign-up is open, or none read of its jackpot (the brake closed), never. Taken by its batch, it pops nothing more until the next read
    /// says what is pending.
    /// </summary>
    [Fact]
    public void An_order_pops_the_ordered_players_next_hit_on_that_god_and_nothing_else()
    {
        const long Player = 100;
        const long OrderId = 55;
        var god = Visit(golden: true);
        var (desk, draws, heard, jackpots) = Desk(god, leversOn: true);
        var at = HostAt(god.AtMs + 3_000);
        desk.SeatsRead([new BanCaSeatRow(Session, 0, Player, "Teo", 1_000_000), new BanCaSeatRow(Session + 1, 1, Player + 1, "Ti", 1_000_000)], at);
        BanCaLevers Ordered(BanCaPot pot) => new(Room4, 100, null) { GodOrders = new Dictionary<BanCaPot, (long, long)> { [pot] = (OrderId, Player) } };

        // The silver god's order: a hit on the golden god is the dial's (its one draw), nothing won.
        jackpots[BanCaPot.Golden] = 10_000_000;
        desk.UseLevers(Ordered(BanCaPot.Silver));
        draws.Plan(0, 0, 0);
        var missed = desk.Decide(god.FishId, Session, Bet, at, holdsLaser: false);
        Assert.Equal(((BanCaAward?)null, (BanCaPopAsk?)null, 2), (missed.Award, missed.Pop, draws.Left));

        // The golden god's: another player's hit is the dial's; the ordered player's pops, no draw at all, no item.
        desk.UseLevers(Ordered(BanCaPot.Golden));
        Assert.Null(desk.Decide(god.FishId, Session + 1, Bet, at, holdsLaser: false).Pop);
        Assert.Equal(1, draws.Left);
        var pop = desk.Decide(god.FishId, Session, Bet, at, holdsLaser: false);
        Assert.Equal(new BanCaPopAsk((short)RoomKind.Frog, BanCaPopCause.GoldenGod, null) { OrderId = OrderId }, pop.Pop);
        Assert.Equal(((BanCaAward?)null, 0, 1), (pop.Award, pop.Multiplier, draws.Left));

        // One pop a visit while its batch is written; written, the order taken: the next golden god's hits are the dial's again.
        Assert.Null(desk.Decide(god.FishId, Session, Bet, at, holdsLaser: false).Pop);
        Assert.Equal(1, draws.Left);
        desk.BossesWritten(Session, Batch(god, pop), Written() with
        {
            Pops = [new BanCaPopped(2, god.FishId, (short)RoomKind.Frog, BanCaPopCause.GoldenGod, Bet, 10_000_000, 10_000_000)],
        });
        Assert.Single(heard, IsId(BanCaWire.GameBossEnd));
        var next = Visit(golden: true, skip: 1);
        var later = HostAt(next.AtMs + 3_000);
        draws.Plan(0, 0);
        Assert.Null(desk.Decide(next.FishId, Session, Bet, later, holdsLaser: false).Pop);
        Assert.Equal(1, draws.Left);

        // Read again pending: it pops on that god — unless no jackpot is read here.
        desk.UseLevers(Ordered(BanCaPot.Golden));
        jackpots.Remove(BanCaPot.Golden);
        draws.Plan(GoldenGod.ItemDraw - 1, 0);
        Assert.Null(desk.Decide(next.FishId, Session, Bet, later, holdsLaser: false).Pop);
        jackpots[BanCaPot.Golden] = 10_000_000;
        Assert.Equal(OrderId, desk.Decide(next.FishId, Session, Bet, later, holdsLaser: false).Pop?.OrderId);
    }

    /// <summary>Sign-up open: the levers do nothing — an order is no pop, the hit draws as any.</summary>
    [Fact]
    public void An_order_does_nothing_while_sign_up_is_open()
    {
        var god = Visit(golden: false);
        var (desk, draws, _, jackpots) = Desk(god, leversOn: false);
        jackpots[BanCaPot.Silver] = 2_000_000;
        desk.UseLevers(new BanCaLevers(Room4, 100, null) { GodOrders = new Dictionary<BanCaPot, (long, long)> { [BanCaPot.Silver] = (56, 100) } });
        draws.Plan(int.MaxValue);
        Assert.Null(desk.Decide(god.FishId, Session, Bet, HostAt(god.AtMs + 3_000), holdsLaser: false).Pop);
        Assert.Equal(0, draws.Left);
    }

    /// <summary>
    /// The guests never aim at a god (docs §12.2, step P4d): a guest's hit would draw on a real jackpot. Every god of the world's first
    /// phases, golden and silver, through its visit: the guests' sight has fish, never it.
    /// </summary>
    [Fact]
    public void The_guests_never_aim_at_a_god()
    {
        var gods = Enumerable.Range(0, 80).Select(index => World.Phase(index * 2).God).OfType<GodVisit>().ToList();
        Assert.Contains(gods, god => god.Golden);
        Assert.Contains(gods, god => !god.Golden);
        var (desk, _, _, _) = Desk(gods[0]);
        var seen = 0;
        foreach (var god in gods)
        {
            for (var ms = god.AtMs; ms < god.EndMs; ms += 2_000)
            {
                var sight = desk.GuestSight(HostAt(ms));
                seen += sight.Count;
                Assert.DoesNotContain(sight, target => target.FishId == god.FishId || target.Kind is FishKinds.GoldenGod or FishKinds.SilverGod);
            }
        }

        Assert.True(seen > 0);
    }

    /// <summary>The first golden or silver god of the world's normal phases, or the one after <paramref name="skip"/> of them.</summary>
    private static GodVisit Visit(bool golden, int skip = 0) =>
        Enumerable.Range(0, 80).Select(index => World.Phase(index * 2).God).Where(god => god is not null && god.Golden == golden).Skip(skip).First()!;

    private static long HostAt(long worldMs) => WorldStart.ToUnixTimeMilliseconds() + worldMs;

    /// <summary>A desk of room 4 whose host's clock is <paramref name="hostMs"/> into its world (default: 3 s into the god's visit), its seat 0 the session's.</summary>
    private static (BanCaDesk Desk, Planned Draws, List<JsonObject> Heard, Dictionary<BanCaPot, long> Jackpots) Desk(GodVisit god, long? hostMs = null, bool leversOn = false)
    {
        var draws = new Planned();
        var heard = new List<JsonObject>();
        var jackpots = new Dictionary<BanCaPot, long>();
        var time = new FakeTimeProvider(WorldStart.AddMilliseconds(hostMs ?? god.AtMs + 3_000));
        var options = BanCaOptions.FromConfiguration(new ConfigurationBuilder().Build());
        var services = new BanCaServices(null!, null!, null!, null!, options, time)
        {
            Wire = HaiThan,
            Draws = draws,
            GodJackpotOf = (_, pot) => jackpots.TryGetValue(pot, out var amount) ? amount : null,
            LeversOn = () => leversOn,
        };
        var desk = new BanCaDesk(
            new BanCaDeskRow(1, BanCaVersions.HaiThanGameId, RoomKind.Frog, Seed, WorldStart, WorldStart, null), Room4, [], services, NullLoggerFactory.Instance, CancellationToken.None)
        {
            Heard = frame => heard.Add(Decode(frame)),
        };
        desk.SeatsRead([new BanCaSeatRow(Session, 0, 100, "Teo", 1_000_000)], time.GetUtcNow().ToUnixTimeMilliseconds());
        return (desk, draws, heard, jackpots);
    }

    private static BanCaBatch Batch(GodVisit god, BanCaDecision decision) =>
        new(Session, 1, 1, [], [new BanCaHit(1, god.FishId, god.Kind, 0) { Award = decision.Award, Pop = decision.Pop }], []) { Gods = true };

    private static BanCaWritten Written() => new(1, [], [], [], [], [], [], 0, 0, 0, 0);

    private static BanCaPopNotice Pop(BanCaPopCause cause, long deskId, DateTimeOffset at) => new(9, (short)RoomKind.Frog, 10_000_000, "Teo", cause, deskId, at);

    private static Predicate<JsonObject> IsId(int requestId) => frame => Id(frame) == requestId;

    private static long Id(JsonObject frame) => frame["requestId"]!.GetValue<long>();

    private static JsonObject Decode(JsonObject frame) => WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(frame), 100_000)!.AsObject();

    private static string RoundTrip(JsonObject frame) => Decode(frame).ToJsonString();

    /// <summary>The MessagePack type of a frame's content.</summary>
    private static MessagePackType ContentType(JsonObject frame)
    {
        var reader = new MessagePackReader(WireCodec.EncodeMessagePack(frame));
        Assert.Equal(2, reader.ReadMapHeader());
        Assert.Equal("requestId", reader.ReadString());
        reader.Skip();
        Assert.Equal("content", reader.ReadString());
        return reader.NextMessagePackType;
    }

    /// <summary>Draws planned before each decision, each within its range, then always 0; how many are left.</summary>
    private sealed class Planned : IRandomSource
    {
        private readonly Queue<int> _next = new();

        public int Left => _next.Count;

        public void Plan(params int[] draws)
        {
            _next.Clear();
            foreach (var draw in draws)
            {
                _next.Enqueue(draw);
            }
        }

        public int NextBelow(int exclusiveMax) => Math.Min(_next.Count > 0 ? _next.Dequeue() : 0, exclusiveMax - 1);
    }
}
