using Platform.Api.Dialects.SimmsJson;
using Platform.Infrastructure.Games.Live.Shell;

namespace Platform.Api.Tests.Dialects;

/// <summary>
/// The rooms behind the lobby's "Livestream" tile (docs/cong/THIET-KE-SANH-DOI-B.md §6), held to what the scene does with them
/// (subgames/livestream/scripts/T585/RoomItem.ts and LiveStreamRoom.ts, the same in both clients): a room opens the scene of the lobby tile
/// whose id it carries, and is drawn with a frame of the scene's atlases or an image of ours. The list itself, its switches read from the
/// database, is Platform.Identity.Tests' GenBLiveCasinoTests'.
/// </summary>
public sealed class GenerationBLiveCasinoTests
{
    /// <summary>
    /// The frames of our tables in the scene's two atlases (<c>subgames/livestream/_atlas/liveCasino.plist</c> and <c>prag_ezg.plist</c>, the
    /// same names in both clients), copied by hand.
    /// </summary>
    private static readonly string[] AtlasFrames =
    [
        "inhouse_tx_live", "inhouse_xd_live", "tp_bc_live", "tp_bcrBW_live", "tp_bcrLB_live", "tp_rh_live", "tp_roulette_live", "tp_sicboBW_live",
    ];

    /// <summary>What each tab's button hands the scene, and each maker's (LiveStream.fire, copied by hand); the house's rooms have no button.</summary>
    private static readonly string[] Tabs = ["baccarat", "roulette", "sicbo", "blackjack", "other"];
    private static readonly string[] MakersTheSceneOpensItself = ["inhouse", "Techplay"];

    [Theory]
    [InlineData("/8go88")]
    [InlineData("/ahit")]
    public void Every_room_opens_the_scene_of_a_tile_the_lobby_holds_and_is_drawn(string configPath)
    {
        var rooms = SimmsJsonLiveCasino.RoomsOf(new HashSet<short>());
        // Every C5 table there is, and the two tables of the house: a table added to the lobby is missed here if it is not among the rooms.
        Assert.Equal(
            C5GenerationBTables.All.Select(table => table.PageId).Concat(["qs_txgo-101", "qs_xocdia-102"]).Order(StringComparer.Ordinal),
            rooms.Select(room => room.GameId).Order(StringComparer.Ordinal));
        Assert.Equal(Enumerable.Range(1, rooms.Count), rooms.Select(room => room.Index));

        var lobby = SimmsJsonLobby.ConfigLobbyOf(configPath);
        var scenes = lobby["lobbyInfo"]!.AsArray().ToDictionary(tile => (string)tile!["id"]!, tile => (string?)tile!["sceneName"], StringComparer.Ordinal);
        Assert.Equal("LiveStream", scenes["lcvv_10011"]);
        var hot = lobby["sortLobby"]!["gameHot"]!.AsArray().Select(id => (string)id!).ToHashSet(StringComparer.Ordinal);
        foreach (var room in rooms)
        {
            // The scene opens a room by its tile's sceneName (getSceneNameByGameId), and Tài Xỉu Live, whose tile has none, by the mini
            // games' own window (onBtnTaiXiuLiveClicked): any other without a scene answers "Game tạm thời không khả dụng!".
            Assert.True(scenes.TryGetValue(room.GameId, out var scene), $"The lobby of {configPath} has no tile {room.GameId}.");
            Assert.Equal(room.GameId == "qs_txgo-101", string.IsNullOrEmpty(scene));
            Assert.Contains(room.Provider, MakersTheSceneOpensItself);
            Assert.Contains(room.Group, Tabs);
            Assert.Equal(hot.Contains(room.GameId), room.Hot);
            Assert.NotEmpty(room.Name);
            Assert.True(
                AtlasFrames.Contains(room.Icon, StringComparer.Ordinal)
                    || (room.Icon.StartsWith(SimmsJsonRest.BannerPath, StringComparison.Ordinal)
                        && SimmsJsonBanner.Images.ContainsKey(room.Icon[SimmsJsonRest.BannerPath.Length..])),
                $"{room.Name} is drawn with {room.Icon}, which is neither a frame of the scene's nor an image of ours.");
        }

        Assert.Equal(rooms.Count, rooms.Select(room => room.Icon).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void A_room_is_open_with_its_games_switch_and_under_maintenance_without_it()
    {
        var games = SimmsJsonLiveCasino.GameIds;
        Assert.Equal([2305, 2306, 321, 327, 323, 320, 324, 328, 322, 435], games);
        Assert.All(SimmsJsonLiveCasino.RoomsOf(new HashSet<short>()), room => Assert.Equal(2, room.State));
        Assert.All(SimmsJsonLiveCasino.RoomsOf(games.ToHashSet()), room => Assert.Equal(1, room.State));

        var open = SimmsJsonLiveCasino.RoomsOf(new HashSet<short> { 2306, 435, 999 }).Where(room => room.State == 1).Select(room => room.GameId);
        Assert.Equal(["qs_xocdia-102", "lctp_roulette_77886"], open);
    }
}
