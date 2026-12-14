using System.Globalization;
using System.Text.Json.Nodes;
using Games.BanCa;
using MessagePack;
using Platform.Core.Identity;
using Platform.GameHost.Games.BanCa.HaiThan;
using Platform.GameHost.Games.BanCa.ThiemThu;
using Platform.GameHost.Games.Cc30;
using Platform.Infrastructure.Games.BanCa;
using Platform.Protocol;
using Platform.Protocol.BanCa;
using Platform.Protocol.BanCa.HaiThan;

namespace Platform.GameHost.Tests.BanCa;

/// <summary>
/// The frames each version's bundle reads its own way (step B4.3): Hải Thần's as ktek_fish_1999 reads them — every trap of
/// docs/cong/go88/HOP-DONG-BAN-CA.md §10 the lobby, the notices and 2048 can fall into — and Thiềm Thừ's, byte for byte what Sunwin's
/// bundle was sent before. F9 = subgames/ktek_fish_1999/scripts of the gen-B client.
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
    /// §10.6: <c>[name, amount, 32]</c> — the name a string, the amount second, the banner last (F9/T336/Config1999.js:85-88), to a lobby
    /// (1008) and to a desk (2036); room 4's pop has no banner in this bundle: no notice.
    /// </summary>
    [Fact]
    public void Hai_Thans_notice_is_name_amount_and_the_dragons_banner()
    {
        Assert.Equal(
            """{"requestId":1008,"content":{"typ":1,"data":["Teo",50000000,32]}}""",
            RoundTrip(HaiThan.JackpotNotice(BanCaWire.LobbyNotify, new BanCaPopNotice(1, (short)RoomKind.Dragon, 50_000_000, "Teo"))!));
        Assert.Equal(
            """{"requestId":2036,"content":{"typ":1,"data":["Teo",7,32]}}""",
            RoundTrip(HaiThan.JackpotNotice(BanCaWire.GameNotify, new BanCaPopNotice(2, (short)RoomKind.Dragon, 7, "Teo"))!));
        Assert.Null(HaiThan.JackpotNotice(BanCaWire.LobbyNotify, new BanCaPopNotice(3, (short)RoomKind.Frog, 7, "Teo")));
        Assert.Null(HaiThan.JackpotNotice(BanCaWire.LobbyNotify, new BanCaPopNotice(4, (short)RoomKind.Normal, 7, "Teo")));
    }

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
    /// The player's avatar has ONE source (<see cref="AvatarUrls.IdFor"/>): the one it chose (1..20), else the default its id gives — the
    /// least chosen "Avatar0", the most "Avatar19"; a choice outside 1..20 is no choice, as for every other game's url.
    /// </summary>
    [Theory]
    [InlineData(9_001L, null, "Avatar1")]
    [InlineData(9_001L, (short)1, "Avatar0")]
    [InlineData(9_001L, (short)20, "Avatar19")]
    [InlineData(9_001L, (short)21, "Avatar1")]
    [InlineData(9_001L, (short)0, "Avatar1")]
    [InlineData(9_001L, (short)-1, "Avatar1")]
    [InlineData(9_019L, null, "Avatar19")]
    [InlineData(9_020L, null, "Avatar0")]
    [InlineData(-9_001L, null, "Avatar1")]
    public void A_players_avatar_is_the_one_it_chose_else_its_default(long playerId, short? chosen, string name)
    {
        Assert.Equal(name, HaiThan.AvatarOf(playerId, chosen));
    }

    /// <summary>The same index as the url every other game sends: "Avatar{NN−1}" of "avatar_NN", for every choice and none.</summary>
    [Fact]
    public void Hai_Thans_avatar_and_the_url_name_the_same_avatar()
    {
        var checkedCount = 0;
        foreach (var playerId in new long[] { 1, 19, 20, 9_001, 123_456_789 })
        {
            foreach (var chosen in Enumerable.Range(-1, 23).Select(id => (short?)id).Append(null))
            {
                var url = AvatarUrls.UrlFor(playerId, chosen);
                var number = int.Parse(url.AsSpan(url.Length - 6, 2), CultureInfo.InvariantCulture);
                Assert.Equal("Avatar" + (number - 1).ToString(CultureInfo.InvariantCulture), HaiThan.AvatarOf(playerId, chosen));
                checkedCount++;
            }
        }

        Assert.Equal(5 * 24, checkedCount);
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
                var told = ThiemThu.JackpotNotice(requestId, new BanCaPopNotice(1, (short)room, 50_000_000, "Teo"))!;
                Assert.Equal(
                    WireCodec.EncodeMessagePack(BanCaFrames.JackpotNotice(requestId, "Teo", kind, 50_000_000)).ToArray(),
                    WireCodec.EncodeMessagePack(told).ToArray());
                Assert.Equal($$$"""{"requestId":{{{requestId}}},"content":{"typ":1,"data":["Teo",{{{kind}}},50000000]}}""", RoundTrip(told));
            }
        }

        foreach (short? chosen in new short?[] { null, 1, 20 })
        {
            Assert.Equal(Cc30Rest.AvatarOf(9_001), ThiemThu.AvatarOf(9_001, chosen));
        }

        Assert.Equal("avatar_02", ThiemThu.AvatarOf(9_001, 20));
        Assert.Null(ThiemThu.AutoBot());
    }

    private static Dictionary<RoomKind, long> Amounts(params (RoomKind Room, long Amount)[] amounts) =>
        amounts.ToDictionary(pair => pair.Room, pair => pair.Amount);

    private static string RoundTrip(JsonObject frame) => WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(frame), 1_000)!.ToJsonString();
}
