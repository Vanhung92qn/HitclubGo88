using System.Text.Json.Nodes;
using Platform.Protocol.Cc30;

namespace Platform.GameHost.Tests;

/// <summary>
/// The frames every crowded Ktek table of the generation-B portals shares (<see cref="KtekTableFrames"/>): the lobby's list,
/// the three joins and the pushed state, each as the clients read them — GS = Client/hitclub/assets/scripts/T412/gameState3998.js,
/// DIR = …/subgames/ktek_rng_3998/scripts/T410/Director3998.js, KNS = …/scripts/T205/ktNetworkGameState.js.
/// </summary>
public sealed class KtekTableFramesTests
{
    private const string Service = "3998";

    private static readonly IReadOnlyList<KtekListedTable> Tables =
    [
        new(KtekTableWire.TableId(Service, 1), 1_000, 1_000_000_000, 7, 3),
        new(KtekTableWire.TableId(Service, 2), 10_000, 1_000_000_000, 7, 0),
    ];

    /// <summary>A lobby row is five fields, in the order DIR:1054-1091 reads them; an empty lobby is an empty list, never a missing key.</summary>
    [Fact]
    public void A_lobby_row_is_the_id_stake_most_seats_and_seated()
    {
        Assert.Equal("3998T000001:1000:1000000000:7:3,3998T000002:10000:1000000000:7:0", KtekTableFrames.TableList(Tables));
        Assert.Equal(string.Empty, KtekTableFrames.Room([])["tlc"]!.GetValue<string>());
        Assert.Throws<InvalidOperationException>(() => KtekTableFrames.TableList([new("3998:1", 1_000, 2_000, 7, 0)]));
    }

    /// <summary>🔴 <c>state-updated</c> nests: GS:766 reads <c>data[tableId].data</c> with no fallback, so one <c>data</c> short is a frame the client never sees.</summary>
    [Fact]
    public void A_pushed_state_sits_under_its_key_and_a_second_data()
    {
        var pushed = KtekTableFrames.Pushed("3998T000001", new JsonObject { ["version"] = 7 });
        Assert.Equal(7, pushed["3998T000001"]!["data"]!["version"]!.GetValue<int>());
        Assert.Null(pushed["3998T000001"]!["version"]);
    }

    /// <summary>A join of the game in the lobby: the player for the lobby's header, the room under the service id, no table (GS:346-381).</summary>
    [Fact]
    public void A_join_of_the_game_carries_the_player_and_the_room_and_no_table_in_the_lobby()
    {
        var json = KtekTableFrames.JoinGameResult(Service, Tables, "504", "an:b,c", "Avatar3", 990_000, null, "c1");
        Assert.Equal("an b c", json["extendData"]!["mdu"]!["dn"]!.GetValue<string>());
        Assert.Equal(990_000, json["extendData"]!["mdu"]!["mn"]!.GetValue<long>());
        Assert.Null(json["extendData"]!["tableId"]);
        Assert.NotNull(json[Service]!["tlc"]);
        Assert.Equal("c1", json["commandId"]!.GetValue<string>());
        Assert.Null(json["504"]);
    }

    /// <summary>Seated, the same frame takes the player straight back to its table: GS:350-352 reads extendData.tableId and both frames.</summary>
    [Fact]
    public void A_join_of_the_game_by_a_seated_player_names_its_table_and_carries_both_frames()
    {
        var json = KtekTableFrames.JoinGameResult(
            Service, Tables, "504", "An", "Avatar3", 990_000, ("3998T000001", new JsonObject { ["cs"] = 1 }, new JsonObject { ["gn"] = 12 }), null);
        Assert.Equal("3998T000001", json["extendData"]!["tableId"]!.GetValue<string>());
        Assert.Equal(1, json["3998T000001"]!["cs"]!.GetValue<int>());
        Assert.Equal(12, json["504"]!["gn"]!.GetValue<int>());
        Assert.Null(json["commandId"]);
    }

    /// <summary>A join of a table names it by <c>groupId</c>, and the client panics without either frame (GS:1091-1108).</summary>
    [Fact]
    public void A_join_of_a_table_names_it_by_group_id_and_carries_both_frames()
    {
        var json = KtekTableFrames.JoinTableResult("504", "3998T000001", new JsonObject { ["cs"] = 1 }, new JsonObject { ["gn"] = 12 }, "c2");
        Assert.Equal("3998T000001", json["groupId"]!.GetValue<string>());
        Assert.NotNull(json["3998T000001"]);
        Assert.NotNull(json["504"]);
        Assert.Equal("c2", json["commandId"]!.GetValue<string>());
    }

    /// <summary>🔴 In a <c>glt</c>'s answer the player's own frame names its table by <c>tbId</c>, not <c>tableId</c> (GS:837-838): the other name leaves the client in the lobby.</summary>
    [Fact]
    public void A_glt_answer_names_the_table_by_tb_id_when_seated_and_carries_the_room_when_not()
    {
        var seated = KtekTableFrames.MultiState(
            Service, "504", Tables, ("3998T000001", new JsonObject { ["cs"] = 1 }, new JsonObject { ["gn"] = 12 }), "c3");
        Assert.Equal("3998T000001", seated["504"]!["tbId"]!.GetValue<string>());
        Assert.NotNull(seated["3998T000001"]);
        Assert.Null(seated[Service]);
        Assert.Equal("c3", seated["commandId"]!.GetValue<string>());

        var lobby = KtekTableFrames.MultiState(Service, "504", Tables, null, "c4");
        Assert.NotNull(lobby[Service]!["tlc"]);
        Assert.Null(lobby["504"]);
    }

    /// <summary>Leaving a table answers something: an empty body leaves the client waiting (KNS:835-868).</summary>
    [Fact]
    public void Leaving_a_table_answers_with_the_service_id()
    {
        var json = KtekTableFrames.LeaveTableResult(Service, "c5");
        Assert.Equal(Service, json["serviceId"]!.GetValue<string>());
        Assert.Equal("c5", json["commandId"]!.GetValue<string>());
    }

    /// <summary>An error is an array whose LAST element the client reads, and a command it answers may be none (GS:742-761).</summary>
    [Fact]
    public void An_error_is_a_one_element_array_of_a_code_and_the_command_it_answers()
    {
        var error = KtekTableFrames.Error("0031", "c6");
        Assert.Equal("0031", error[^1]!["code"]!.GetValue<string>());
        Assert.Equal("c6", error[^1]!["commandId"]!.GetValue<string>());
        Assert.Equal(string.Empty, KtekTableFrames.Error("0099", null)[^1]!["commandId"]!.GetValue<string>());
    }

    /// <summary>A table id is the service, a T and six digits; only an id this server gave parses (KNS:1311-1316).</summary>
    [Fact]
    public void A_table_id_is_the_service_a_T_and_six_digits_and_only_those_parse()
    {
        Assert.Equal("3998T000012", KtekTableWire.TableId(Service, 12));
        Assert.True(KtekTableWire.TryParseTableId(Service, "3998T000012", out var table));
        Assert.Equal(12, table);
        Assert.False(KtekTableWire.TryParseTableId(Service, "3998T00012", out _));
        Assert.False(KtekTableWire.TryParseTableId(Service, "3998000012", out _));
        Assert.False(KtekTableWire.TryParseTableId(Service, "3932T000012", out _));
        Assert.False(KtekTableWire.TryParseTableId(Service, null, out _));
    }

    /// <summary>The channels a seated client subscribes to (GS:417, 460-463).</summary>
    [Fact]
    public void The_channels_are_the_rooms_the_notify_and_the_tables()
    {
        Assert.Equal("presence-3998", KtekTableWire.RoomChannel(Service));
        Assert.Equal("presence-3998-notify", KtekTableWire.NotifyChannel(Service));
        Assert.Equal("presence-3998T000001", KtekTableWire.TableChannel("3998T000001"));
    }
}
