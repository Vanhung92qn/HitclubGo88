using System.Text.Json.Nodes;
using Platform.Protocol.Cc30;

namespace Platform.GameHost.Tests;

/// <summary>
/// The frames of a crowded Ktek table without a table lobby (<see cref="KtekTableFrames"/>): the join, the catch-up, the pushed state
/// and the leave, each as the client reads them — GS = Client/hitclub/assets/scripts/T412/gameState3998.js,
/// KNS = …/scripts/T205/ktNetworkGameState.js.
/// </summary>
public sealed class KtekTableFramesTests
{
    private const string Service = "3998";

    /// <summary>🔴 <c>state-updated</c> nests: GS:766 reads <c>data[tableId].data</c> with no fallback, so one <c>data</c> short is a frame the client never sees.</summary>
    [Fact]
    public void A_pushed_state_sits_under_its_key_and_a_second_data()
    {
        var pushed = KtekTableFrames.Pushed("3998T000001", new JsonObject { ["version"] = 7 });
        Assert.Equal(7, pushed["3998T000001"]!["data"]!["version"]!.GetValue<int>());
        Assert.Null(pushed["3998T000001"]!["version"]);
    }

    /// <summary>
    /// A join of the game puts the player at the table: GS:350-367 reads extendData.tableId and both frames. 🔴 No room rides along — an
    /// answer the client took for one leaves it on its room view, drawn at opacity 0.
    /// </summary>
    [Fact]
    public void A_join_of_the_game_names_the_table_and_carries_both_frames_and_the_player()
    {
        var json = KtekTableFrames.JoinGameResult(
            "504", "an:b,c", "Avatar3", 990_000, "3998T000001", new JsonObject { ["cs"] = 1 }, new JsonObject { ["gn"] = 12 }, "c1");
        Assert.Equal("an b c", json["extendData"]!["mdu"]!["dn"]!.GetValue<string>());
        Assert.Equal(990_000, json["extendData"]!["mdu"]!["mn"]!.GetValue<long>());
        Assert.Equal("3998T000001", json["extendData"]!["tableId"]!.GetValue<string>());
        Assert.Equal(1, json["3998T000001"]!["cs"]!.GetValue<int>());
        Assert.Equal(12, json["504"]!["gn"]!.GetValue<int>());
        Assert.Null(json[Service]);
        Assert.Equal("c1", json["commandId"]!.GetValue<string>());
    }

    /// <summary>🔴 In a <c>glt</c>'s answer the player's own frame names its table by <c>tbId</c>, not <c>tableId</c> (GS:837-838): the other name takes the client off the table.</summary>
    [Fact]
    public void A_glt_answer_names_the_table_by_tb_id_and_carries_both_frames()
    {
        var json = KtekTableFrames.MultiState("504", "3998T000001", new JsonObject { ["cs"] = 1 }, new JsonObject { ["gn"] = 12 }, "c3");
        Assert.Equal("3998T000001", json["504"]!["tbId"]!.GetValue<string>());
        Assert.Null(json["504"]!["tableId"]);
        Assert.Equal(1, json["3998T000001"]!["cs"]!.GetValue<int>());
        Assert.Null(json[Service]);
        Assert.Equal("c3", json["commandId"]!.GetValue<string>());
    }

    /// <summary>Leaving answers something, naming its command: the client matches it by that (GS:1051-1054, 1067-1071).</summary>
    [Fact]
    public void Leaving_the_game_answers_with_the_service_id_and_the_command()
    {
        var json = KtekTableFrames.LeaveGameResult(Service, "c5");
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
