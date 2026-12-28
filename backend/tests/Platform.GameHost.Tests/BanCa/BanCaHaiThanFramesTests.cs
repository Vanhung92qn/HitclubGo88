using System.Globalization;
using System.Text.Json.Nodes;
using Games.BanCa;
using MessagePack;
using Platform.Core.Identity;
using Platform.GameHost.Games.BanCa.HaiThan;
using Platform.GameHost.Games.BanCa.ThiemThu;
using Platform.Infrastructure.Games.BanCa;
using Platform.Protocol;
using Platform.Protocol.BanCa;
using Platform.Protocol.BanCa.HaiThan;

namespace Platform.GameHost.Tests.BanCa;

/// <summary>
/// The frames each version's bundle reads its own way (steps B4.3, B4.4): Hải Thần's as ktek_fish_1999 reads them — every trap of
/// docs/cong/go88/HOP-DONG-BAN-CA.md §10 the lobby, the notices, 2048, 2002 and the boss's 2007 can fall into — and Thiềm Thừ's, byte for
/// byte what Sunwin's bundle was sent before. F9 = subgames/ktek_fish_1999/scripts of the gen-B client.
/// </summary>
public sealed class BanCaHaiThanFramesTests
{
    private static readonly BanCaHaiThanWire HaiThan = new();
    private static readonly BanCaThiemThuWire ThiemThu = new();

    [Fact]
    public void The_numbers_are_the_bundles()
    {
        // 2048: PopupAutoBotSetting1999.js:396-414; the atlas avarta.plist holds Avatar0..Avatar59; the dragon's banner "32" (§6).
        Assert.Equal((2048, 60, 32), (BanCaWire.GameAutoBot, BanCaHaiThanFrames.AtlasAvatars, BanCaHaiThanFrames.DragonBanner));
    }

    /// <summary>§10.5: 1007 is ONE object <c>{am}</c> (F9/T337/MainController1999.js:34-38) — a map on the wire, not an array.</summary>
    [Fact]
    public void Hai_Thans_1007_is_one_object_the_dragons_jackpot()
    {
        Assert.Equal("""{"requestId":1007,"content":{"am":7}}""", RoundTrip(HaiThan.LobbyJackpots(Amounts((RoomKind.Dragon, 7), (RoomKind.Frog, 9)))));
        Assert.Equal("""{"requestId":1007,"content":{"am":0}}""", RoundTrip(HaiThan.LobbyJackpots(Amounts())));

        var reader = new MessagePackReader(WireCodec.EncodeMessagePack(HaiThan.LobbyJackpots(Amounts((RoomKind.Dragon, 7)))));
        Assert.Equal(2, reader.ReadMapHeader());
        Assert.Equal("requestId", reader.ReadString());
        Assert.Equal(1007, reader.ReadInt32());
        Assert.Equal("content", reader.ReadString());
        Assert.Equal(MessagePackType.Map, reader.NextMessagePackType);
    }

    /// <summary>
    /// §6, §10.6: <c>[name, amount, banner]</c> — the name a string, the amount second, the banner last (F9/T336/Config1999.js:85-88), to a
    /// lobby (1008) and to a desk (2036): the banner of the pop's jackpot by its cause — the dragon's 32, the golden god's 79, the silver
    /// god's 39; a frog's pop has no banner in this bundle: no notice.
    /// </summary>
    [Fact]
    public void Hai_Thans_notice_is_name_amount_and_its_jackpots_banner()
    {
        Assert.Equal(
            """{"requestId":1008,"content":{"typ":1,"data":["Teo",50000000,32]}}""",
            RoundTrip(HaiThan.JackpotNotice(BanCaWire.LobbyNotify, Pop(1, RoomKind.Dragon, 50_000_000, BanCaPopCause.DragonBall))!));
        Assert.Equal(
            """{"requestId":2036,"content":{"typ":1,"data":["Teo",7,32]}}""",
            RoundTrip(HaiThan.JackpotNotice(BanCaWire.GameNotify, Pop(2, RoomKind.Dragon, 7, BanCaPopCause.DragonBall))!));
        Assert.Equal(
            """{"requestId":1008,"content":{"typ":1,"data":["Teo",80000000,79]}}""",
            RoundTrip(HaiThan.JackpotNotice(BanCaWire.LobbyNotify, Pop(3, RoomKind.Frog, 80_000_000, BanCaPopCause.GoldenGod))!));
        Assert.Equal(
            """{"requestId":2036,"content":{"typ":1,"data":["Teo",9,39]}}""",
            RoundTrip(HaiThan.JackpotNotice(BanCaWire.GameNotify, Pop(4, RoomKind.Frog, 9, BanCaPopCause.SilverGod))!));
        Assert.Null(HaiThan.JackpotNotice(BanCaWire.LobbyNotify, Pop(5, RoomKind.Frog, 7, BanCaPopCause.FrogStage)));
        Assert.Null(HaiThan.JackpotNotice(BanCaWire.LobbyNotify, Pop(6, RoomKind.Frog, 7, BanCaPopCause.FrogCritical)));
    }

    private static BanCaPopNotice Pop(long id, RoomKind room, long amount, BanCaPopCause cause) =>
        new(id, (short)room, amount, "Teo", cause, 1, DateTimeOffset.UnixEpoch);

    /// <summary>§10.1: 2048 is answered <c>{}</c> — its fish list and its time default (PopupAutoBotSetting1999.js:396-414).</summary>
    [Fact]
    public void Hai_Thans_2048_is_answered_with_an_empty_map()
    {
        Assert.Equal("""{"requestId":2048,"content":{}}""", RoundTrip(HaiThan.AutoBot()!));
    }

    /// <summary>
    /// §2.1, the lead's Q3: avatar id n is the atlas's "Avatar{n−1}" — the least (1) "Avatar0", the most the atlas holds (60) "Avatar59";
    /// any id outside it "Avatar0", what the bundle shows for a name it does not find (F9/T225/gfLobbyLayer.js:177-190).
    /// </summary>
    [Theory]
    [InlineData(1, "Avatar0")]
    [InlineData(2, "Avatar1")]
    [InlineData(20, "Avatar19")]
    [InlineData(60, "Avatar59")]
    [InlineData(61, "Avatar0")]
    [InlineData(0, "Avatar0")]
    [InlineData(-1, "Avatar0")]
    [InlineData(int.MaxValue, "Avatar0")]
    [InlineData(int.MinValue, "Avatar0")]
    public void An_avatar_id_is_named_as_the_atlas_names_it(int avatarId, string name)
    {
        Assert.Equal(name, BanCaHaiThanFrames.Avatar(avatarId));
    }

    /// <summary>
    /// The player's avatar has ONE source (<see cref="AvatarNames.IdFor"/>): the one it picked (1..60), else the default its id gives — the
    /// least "Avatar0", the most "Avatar59"; a pick outside 1..60 is no pick.
    /// </summary>
    [Theory]
    [InlineData(9_001L, null, "Avatar1")]
    [InlineData(9_001L, (short)1, "Avatar0")]
    [InlineData(9_001L, (short)20, "Avatar19")]
    [InlineData(9_001L, (short)21, "Avatar20")]
    [InlineData(9_001L, (short)60, "Avatar59")]
    [InlineData(9_001L, (short)61, "Avatar1")]
    [InlineData(9_001L, (short)0, "Avatar1")]
    [InlineData(9_001L, (short)-1, "Avatar1")]
    [InlineData(9_019L, null, "Avatar19")]
    [InlineData(9_020L, null, "Avatar20")]
    [InlineData(9_059L, null, "Avatar59")]
    [InlineData(9_060L, null, "Avatar0")]
    [InlineData(-9_001L, null, "Avatar1")]
    [InlineData(long.MinValue, null, "Avatar8")]
    public void A_players_avatar_is_the_one_it_chose_else_its_default(long playerId, short? chosen, string name)
    {
        Assert.Equal(name, HaiThan.AvatarOf(playerId, chosen));
    }

    /// <summary>
    /// The same index as the url the older games send, "Avatar{NN−1}" of "avatar_NN", for every choice that url's catalogue of twenty
    /// holds. Past twenty only the atlas has a face, and with no choice each gives the id one of its own (the theory above).
    /// </summary>
    [Fact]
    public void Hai_Thans_avatar_and_the_url_name_the_same_avatar()
    {
        var checkedCount = 0;
        foreach (var playerId in new long[] { 1, 19, 20, 9_001, 123_456_789 })
        {
            foreach (var chosen in Enumerable.Range(1, AvatarUrls.Count).Select(id => (short?)id))
            {
                var url = AvatarUrls.UrlFor(playerId, chosen);
                var number = int.Parse(url.AsSpan(url.Length - 6, 2), CultureInfo.InvariantCulture);
                Assert.Equal("Avatar" + (number - 1).ToString(CultureInfo.InvariantCulture), HaiThan.AvatarOf(playerId, chosen));
                checkedCount++;
            }
        }

        Assert.Equal(5 * 20, checkedCount);
    }

    /// <summary>
    /// Thiềm Thừ's frames through the wire are the bytes Sunwin's bundle was sent before step B4.3: 1007 the array of rooms 1, 3 and 4;
    /// a notice <c>[name, 32|64, amount]</c>; the avatar of the player's id whatever it chose; 2048 never answered.
    /// </summary>
    [Fact]
    public void Thiem_Thus_frames_are_the_bytes_of_before()
    {
        var amounts = Amounts((RoomKind.Dragon, 7), (RoomKind.Frog, 9));
        Assert.Equal(
            WireCodec.EncodeMessagePack(BanCaFrames.LobbyJackpots([(1, 0), (3, 7), (4, 9)])).ToArray(),
            WireCodec.EncodeMessagePack(ThiemThu.LobbyJackpots(amounts)).ToArray());
        Assert.Equal("""{"requestId":1007,"content":[{"kind":1,"am":0},{"kind":3,"am":7},{"kind":4,"am":9}]}""", RoundTrip(ThiemThu.LobbyJackpots(amounts)));
        Assert.Equal("""{"requestId":1007,"content":[{"kind":1,"am":0},{"kind":3,"am":0},{"kind":4,"am":0}]}""", RoundTrip(ThiemThu.LobbyJackpots(Amounts())));

        foreach (var (room, kind) in new[] { (RoomKind.Dragon, FishKinds.Dragon), (RoomKind.Frog, FishKinds.GoldenFrog) })
        {
            foreach (var requestId in new[] { BanCaWire.LobbyNotify, BanCaWire.GameNotify })
            {
                var told = ThiemThu.JackpotNotice(requestId, Pop(1, room, 50_000_000, room == RoomKind.Dragon ? BanCaPopCause.DragonBall : BanCaPopCause.FrogStage))!;
                Assert.Equal(
                    WireCodec.EncodeMessagePack(BanCaFrames.JackpotNotice(requestId, "Teo", kind, 50_000_000)).ToArray(),
                    WireCodec.EncodeMessagePack(told).ToArray());
                Assert.Equal($$$"""{"requestId":{{{requestId}}},"content":{"typ":1,"data":["Teo",{{{kind}}},50000000]}}""", RoundTrip(told));
            }
        }

        foreach (short? chosen in new short?[] { null, 1, 20 })
        {
            Assert.Equal("avatar_02", ThiemThu.AvatarOf(9_001, chosen));
        }

        Assert.Null(ThiemThu.AutoBot());
    }

    /// <summary>
    /// §4.5: a fin or a piece of Trấn Hải Thần is its 2007 with <c>mnbi {iid}</c>, <c>grw</c> what it paid; its gem the WHOLE pay with
    /// <c>mnbi {iid: 6, die: true, bf}</c> — <c>die</c> a boolean (F9/T224/gfMiniBoss33.js:454), each guard <c>{fid, grw}</c>. Never
    /// <c>lItm</c> on a 2007: the client would take it for the catcher's items (G/T224/gfFishManager.js:166-175).
    /// </summary>
    [Fact]
    public void Hai_Thans_boss_frames_carry_its_item_and_its_gem_the_guards_that_died_with_it()
    {
        Assert.Equal(BanCaHaiThanFrames.GemItem, (int)MiniBossItem.Gem);
        Assert.Equal(
            """{"requestId":2007,"content":{"fid":10001,"staId":2,"grw":120000,"bmul":1000,"wl":99000,"mnbi":{"iid":5}}}""",
            RoundTrip(BanCaHaiThanFrames.MiniBossItem(2, 10_001, 120_000, 1_000, 99_000, (int)MiniBossItem.Shield)));
        Assert.Equal(
            """{"requestId":2007,"content":{"fid":10001,"staId":0,"grw":7000,"bmul":1000,"wl":5,"mnbi":{"iid":1}}}""",
            RoundTrip(BanCaHaiThanFrames.MiniBossItem(0, 10_001, 7_000, 1_000, 5, (int)MiniBossItem.Fin)));
        Assert.Equal(
            """{"requestId":2007,"content":{"fid":10001,"staId":1,"grw":295000,"bmul":1000,"wl":7,"mnbi":{"iid":6,"die":true,"bf":[{"fid":10002,"grw":80000},{"fid":10003,"grw":20000},{"fid":10004,"grw":5000},{"fid":10005,"grw":40000}]}}}""",
            RoundTrip(BanCaHaiThanFrames.MiniBossCaught(1, 10_001, 295_000, 1_000, 7, [(10_002, 80_000), (10_003, 20_000), (10_004, 5_000), (10_005, 40_000)])));
        Assert.Equal(
            """{"requestId":2007,"content":{"fid":10001,"staId":1,"grw":150000,"bmul":1000,"wl":7,"mnbi":{"iid":6,"die":true,"bf":[]}}}""",
            RoundTrip(BanCaHaiThanFrames.MiniBossCaught(1, 10_001, 150_000, 1_000, 7, [])));

        // die: a MessagePack boolean, not 1.
        var mnbi = WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(BanCaHaiThanFrames.MiniBossCaught(1, 10_001, 150_000, 1_000, 7, [])), 1_000)!["content"]!["mnbi"]!;
        Assert.Equal(System.Text.Json.JsonValueKind.True, mnbi["die"]!.GetValueKind());
    }

    /// <summary>
    /// §4.4: Hải Thần's 2002 carries <c>lpf</c> always — empty without a parade —, a living boss's slot its items (<c>lItm</c>), a lucky
    /// fish its times (<c>mul</c>) and the dragon its path (<c>ip</c>); Thiềm Thừ's is BanCaFrames' byte for byte, no <c>lpf</c> without a parade.
    /// </summary>
    [Fact]
    public void Hai_Thans_2002_has_lpf_always_and_Thiem_Thus_is_the_bytes_of_before()
    {
        var fish = new BanCaFishShown(11, 5, 1_000, [(1.5, 2)]) { Lucky = 3 };
        var dragon = HaiThan.Dragon(new BanCaFishShown(12, FishKinds.Dragon, 1_000, []), new DragonVisit(12, 0, FromLeft: true, Path: 2));
        var swimming = new BanCaRoomShown(1, [fish, dragon], null);
        Assert.Equal(
            """{"skd":1,"lf":[{"fid":11,"fkd":5,"bt":1000,"pos":[{"x":1.5,"y":2}],"tf":0,"etf":0,"mul":3},{"fid":12,"fkd":32,"bt":1000,"pos":[],"tf":0,"etf":0,"ip":2}],"pkd":-1,"lpf":[]}""",
            Data(HaiThan.Board(5, swimming, [])));

        var parade = new BanCaRoomShown(2, [], new BanCaParadeShown(0, [(20_001, 33), (20_002, 34), (20_003, -1)], 900)
        {
            Items = new Dictionary<long, IReadOnlyList<int>> { [20_001] = [3, 6] },
        });
        Assert.Equal(
            """{"skd":2,"lf":[],"pkd":0,"lpf":[{"fid":20001,"fkd":33,"lItm":[3,6]},{"fid":20002,"fkd":34},{"fid":20003,"fkd":-1}],"pttl":900}""",
            Data(HaiThan.Board(5, parade, [])));

        // Thiềm Thừ: its dragon from its side; its 2002 BanCaFrames', without lpf when no parade swims.
        var plain = new BanCaRoomShown(1, [new BanCaFishShown(11, 5, 1_000, []), ThiemThu.Dragon(new BanCaFishShown(12, FishKinds.Dragon, 1_000, []), new DragonVisit(12, 0, FromLeft: true, Path: 2))], null);
        Assert.Equal(WireCodec.EncodeMessagePack(BanCaFrames.Board(5, plain, [])).ToArray(), WireCodec.EncodeMessagePack(ThiemThu.Board(5, plain, [])).ToArray());
        Assert.Equal(
            """{"skd":1,"lf":[{"fid":11,"fkd":5,"bt":1000,"pos":[],"tf":0,"etf":0},{"fid":12,"fkd":32,"bt":1000,"pos":[],"tf":0,"etf":0,"isL":true}],"pkd":-1}""",
            Data(ThiemThu.Board(5, plain, [])));
    }

    private static string Data(JsonObject board) => WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(board), 1_000)!["content"]!["rd"]!.ToJsonString();

    private static Dictionary<RoomKind, long> Amounts(params (RoomKind Room, long Amount)[] amounts) =>
        amounts.ToDictionary(pair => pair.Room, pair => pair.Amount);

    private static string RoundTrip(JsonObject frame) => WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(frame), 1_000)!.ToJsonString();
}
