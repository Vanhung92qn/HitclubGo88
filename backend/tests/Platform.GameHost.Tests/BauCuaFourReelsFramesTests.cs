using System.Text;
using System.Text.Json.Nodes;
using Games.BauCua;
using Platform.Protocol;
using Platform.Protocol.BauCua;
using Platform.Protocol.BauCua.FourReels;
using Platform.Protocol.Jackpot;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests;

/// <summary>
/// The generation-B Bầu Cua's frames (2012, FourReels; docs/cong/go88/HOP-DONG-BAU-CUA.md §3–§13): every name the client reads,
/// character for character in JSON — the generation-B client's only codec —, every animal as its <c>eid</c> through the one table of §3,
/// which is written out here apart from the code under test. No frame carries a gid, and none a name or a cmd the contract never sends.
/// </summary>
public sealed class BauCuaFourReelsFramesTests
{
    // The client's buttons, eid 0 to 5 (§3): Bầu, Cua, Tôm, Cá, Gà, Nai — the family's animals.
    private static readonly Animal[] AnimalOfEid = [Animal.Gourd, Animal.Crab, Animal.Shrimp, Animal.Fish, Animal.Rooster, Animal.Deer];

    // The cmds and names the contract never sends (§19 D5): the client would act on them, or they belong to another version.
    private static readonly long[] CommandsNeverSent = [7, 1410, 1412, 1416, 1105, 1106, 207, 206];

    private static readonly string[] NamesNeverSent = ["gid", "ruc", "htr", "wns"];

    [Fact]
    public void The_eid_table_is_the_clients_buttons_both_ways()
    {
        for (var eid = 0; eid < 6; eid++)
        {
            Assert.Equal((int)AnimalOfEid[eid], BauCuaFourReelsWire.GateOf(eid));
            Assert.Equal(eid, BauCuaFourReelsWire.EidOf((int)AnimalOfEid[eid]));
        }

        // By the family's names, so that a swap of two rows reads as what it is.
        Assert.Equal(
            [5, 0, 4, 3, 1, 2],
            new[] { Animal.Deer, Animal.Gourd, Animal.Rooster, Animal.Fish, Animal.Crab, Animal.Shrimp }.Select(animal => BauCuaFourReelsWire.EidOf((int)animal)));
        Assert.Null(BauCuaFourReelsWire.GateOf(-1));
        Assert.Null(BauCuaFourReelsWire.GateOf(6));
        Assert.Throws<ArgumentOutOfRangeException>(() => BauCuaFourReelsWire.EidOf(6));
        Assert.Throws<ArgumentOutOfRangeException>(() => BauCuaFourReelsWire.EidOf(-1));
    }

    [Fact]
    public void A_room_taking_bets_spells_every_name_the_join_reads_and_shows_no_cells()
    {
        var frame = BauCuaFourReelsFrames.JoinTableInfo(new BauCuaFourReelsTable(
            BauCuaFourReelsPhase.Betting,
            RemainingMilliseconds: 14_250,
            Players: [new BauCuaFourReelsPlayer(42, "show42", 1_250_000, "a1", [new BauCuaStake((int)Animal.Gourd, 10_000), new BauCuaStake((int)Animal.Deer, 5_000)])],
            People: 3,
            GateTotals: ByGate((Animal.Gourd, 10_000), (Animal.Deer, 5_000)),
            Results: [Dice(Animal.Gourd, Animal.Crab, Animal.Shrimp), Dice(Animal.Deer, Animal.Rooster, Animal.Fish)],
            Cells: null,
            Pot: 5_000_000,
            Chat:
            [
                new TableChatLine(42, "show42", "vào nai ae", DateTimeOffset.FromUnixTimeMilliseconds(1_797_840_000_123)),
                new TableChatLine(7, "", "no name, no line", DateTimeOffset.UnixEpoch),
                new TableChatLine(9, "nine", ":6", DateTimeOffset.FromUnixTimeMilliseconds(1_797_840_001_000)),
            ]));

        AssertFrame(
            """[5,{"cmd":202,"gS":4,"rmT":14250,"ps":[{"uid":"42","dn":"show42","m":1250000,"a":"a1","b":[{"eid":0,"v":10000},{"eid":5,"v":5000}]}]"""
            + ""","b":1000,"tTU":3,"coins":[1000,5000,10000,50000,100000,500000,1000000,5000000,10000000,50000000]"""
            + ""","ets":[{"eid":0,"v":10000},{"eid":1,"v":0},{"eid":2,"v":0},{"eid":3,"v":0},{"eid":4,"v":0},{"eid":5,"v":5000}]"""
            + ""","tr":[[0,1,2],[5,4,3]]"""
            + ""","cH":[{"uid":"42","tst":1797840000123,"mgs":"v\u00E0o nai ae","fu":"show42"},{"uid":"9","tst":1797840001000,"mgs":":6","fu":"nine"}]"""
            + ""","jpa":5000000}]""",
            frame);
    }

    [Fact]
    public void A_room_outside_betting_shows_the_last_finished_rounds_cells_and_one_taking_bets_never_does()
    {
        var waiting = BauCuaFourReelsFrames.JoinTableInfo(new BauCuaFourReelsTable(
            BauCuaFourReelsPhase.Waiting,
            RemainingMilliseconds: 0,
            Players: [new BauCuaFourReelsPlayer(7, "seven", 0, "", [])],
            People: 1,
            GateTotals: ByGate(),
            Results: [],
            Cells: [(int)Animal.Gourd, (int)Animal.Gourd, (int)Animal.Crab, (int)Animal.Deer],
            Pot: null,
            Chat: []));

        // No jpa while the jackpot is off: the label stays as it was.
        AssertFrame(
            """[5,{"cmd":202,"gS":1,"rmT":0,"ps":[{"uid":"7","dn":"seven","m":0,"a":"","b":[]}],"b":1000,"tTU":1"""
            + ""","coins":[1000,5000,10000,50000,100000,500000,1000000,5000000,10000000,50000000]"""
            + ""","ets":[{"eid":0,"v":0},{"eid":1,"v":0},{"eid":2,"v":0},{"eid":3,"v":0},{"eid":4,"v":0},{"eid":5,"v":0}],"tr":[],"cH":[],"jSRs":[0,0,1,5]}]""",
            waiting);

        // §13: the cells of a round are its result — a room that takes bets carries none.
        Assert.Throws<ArgumentException>(() => BauCuaFourReelsFrames.JoinTableInfo(new BauCuaFourReelsTable(
            BauCuaFourReelsPhase.Betting, 1_000, [], 0, ByGate(), [], [0, 1, 2, 3], null, [])));
    }

    [Fact]
    public void The_start_and_the_bets_spell_their_names_by_eid()
    {
        // 200: somebody came in, a row of the room without bets; somebody left.
        AssertFrame("""[5,{"cmd":200,"t":1,"p":{"uid":"42","dn":"show42","m":25000000,"a":"a1"}}]""", BauCuaFourReelsFrames.PlayerJoined(42, "show42", 25_000_000, "a1"));
        AssertFrame("""[5,{"cmd":200,"t":2,"p":{"uid":"42"}}]""", BauCuaFourReelsFrames.PlayerLeft(42));

        // 1404: its cmd only — nothing of the round (§5, §13).
        AssertFrame("""[5,{"cmd":1404}]""", BauCuaFourReelsFrames.StartGame());

        AssertFrame(
            """[5,{"cmd":1400,"eid":3,"b":7000,"m":993000,"teb":0}]""",
            BauCuaFourReelsFrames.SelfBet((int)Animal.Fish, 7_000, 993_000, 0));
        AssertFrame(
            """[5,{"cmd":1400,"eid":4,"b":1000,"m":0,"teb":21000}]""",
            BauCuaFourReelsFrames.SelfBet((int)Animal.Rooster, 1_000, 0, 21_000));

        // 1409: one answer for the whole rebet, each gate with what was added there and teb 0.
        AssertFrame(
            """[5,{"cmd":1409,"m":975000,"ets":[{"eid":0,"b":10000,"teb":0},{"eid":5,"b":5000,"teb":0}]}]""",
            BauCuaFourReelsFrames.Rebet(975_000, [new BauCuaStake((int)Animal.Gourd, 10_000), new BauCuaStake((int)Animal.Deer, 5_000)]));

        // 1401: the six totals by eid, each bettor by uid with what it holds in all on each gate, everyone in the room.
        AssertFrame(
            """[5,{"cmd":1401,"ets":[{"eid":0,"v":0},{"eid":1,"v":30000},{"eid":2,"v":2000},{"eid":3,"v":0},{"eid":4,"v":0},{"eid":5,"v":0}]"""
            + ""","ps":[{"uid":"42","m":968000,"b":[{"eid":1,"v":30000},{"eid":2,"v":2000}]}],"tTU":4}]""",
            BauCuaFourReelsFrames.OthersBet(
                ByGate((Animal.Crab, 30_000), (Animal.Shrimp, 2_000)),
                [new BauCuaFourReelsBettor(42, 968_000, [new BauCuaStake((int)Animal.Crab, 30_000), new BauCuaStake((int)Animal.Shrimp, 2_000)])],
                people: 4));
    }

    [Fact]
    public void The_finish_pays_by_uid_lights_each_animal_of_the_dice_once_and_always_carries_the_jackpot()
    {
        IReadOnlyList<int> cells = [(int)Animal.Gourd, (int)Animal.Crab, (int)Animal.Shrimp, (int)Animal.Fish];
        AssertFrame(
            """[5,{"cmd":1407,"rt":[0,0,1],"ps":[{"uid":"42","m":1030000,"wm":30000},{"uid":"9","m":0,"wm":0}],"ew":[{"eid":0},{"eid":1}]"""
            + ""","jpl":[{"jpMS":[0,1,2,3],"jpf":false,"jpa":0,"jpi":0,"jpl":[]}]}]""",
            BauCuaFourReelsFrames.FinishGame(
                Dice(Animal.Gourd, Animal.Gourd, Animal.Crab),
                [new BauCuaFourReelsPayee(42, 1_030_000, 30_000), new BauCuaFourReelsPayee(9, 0, 0)],
                BauCuaFourReelsJackpot.Off(cells)));

        // A pop: four cells alike, the pool after it in jpa and jpi, each share by uid.
        AssertFrame(
            """[5,{"cmd":1407,"rt":[5,4,3],"ps":[],"ew":[{"eid":5},{"eid":4},{"eid":3}]"""
            + ""","jpl":[{"jpMS":[1,1,1,1],"jpf":true,"jpa":5000000,"jpi":5000000,"jpl":[{"un":"42","jpr":123456}]}]}]""",
            BauCuaFourReelsFrames.FinishGame(
                Dice(Animal.Deer, Animal.Rooster, Animal.Fish),
                [],
                new BauCuaFourReelsJackpot([(int)Animal.Crab, (int)Animal.Crab, (int)Animal.Crab, (int)Animal.Crab], Popped: true, 5_000_000, [new JackpotWinnerShown(42, 123_456)])));

        // No pop, no shares: whatever the caller passed.
        var quiet = BauCuaFourReelsFrames.FinishGame(
            Dice(Animal.Deer, Animal.Deer, Animal.Deer), [], new BauCuaFourReelsJackpot(cells, Popped: false, 7_000_000, [new JackpotWinnerShown(42, 1)]));
        Assert.Equal("""{"jpMS":[0,1,2,3],"jpf":false,"jpa":7000000,"jpi":7000000,"jpl":[]}""", quiet[1]!["jpl"]![0]!.ToJsonString());
    }

    [Fact]
    public void The_jackpot_history_the_chat_an_error_and_the_closing_spell_their_names()
    {
        AssertFrame(
            """[5,{"cmd":1415,"jpl":[{"id":"1234","eid":1,"jpa":2000000,"tfeg":"16/12/2026 09:05:07","ps":[{"dn":"show42","jpa":2000000}]}]}]""",
            BauCuaFourReelsFrames.JackpotHistory(
                [new BauCuaFourReelsPop(1234, (int)Animal.Crab, 2_000_000, new DateTime(2026, 12, 16, 9, 5, 7, DateTimeKind.Unspecified), [new BauCuaFourReelsShare("show42", 2_000_000)])]));
        AssertFrame("""[5,{"cmd":1415,"jpl":[]}]""", BauCuaFourReelsFrames.JackpotHistory([]));

        AssertFrame("""[5,{"cmd":102,"uid":"42","mgs":"hi","dn":"show42"}]""", BauCuaFourReelsFrames.Chat(42, "hi", "show42"));
        AssertFrame("""[5,{"cmd":1,"mgs":"x"}]""", BauCuaFourReelsFrames.Error("x"));
        // §11: [4, true, 2, 0, 0, words] — never 7 {t:3}, which loads this client's mailbox.
        AssertFrame("""[4,true,2,0,0,"x"]""", BauCuaFourReelsFrames.Closed("x"));
    }

    [Fact]
    public void Nothing_the_client_cannot_read_is_ever_built()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => BauCuaFourReelsFrames.SelfBet(6, 1_000, 0, 1_000));
        Assert.Throws<ArgumentOutOfRangeException>(() => BauCuaFourReelsFrames.SelfBet(0, 0, 0, 0));
        Assert.Throws<ArgumentException>(() => BauCuaFourReelsFrames.Rebet(0, []));
        Assert.Throws<ArgumentException>(() => BauCuaFourReelsFrames.OthersBet([1, 2, 3], [], 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => BauCuaFourReelsFrames.FinishGame(new BauCuaDice(0, 1, 6), [], BauCuaFourReelsJackpot.Off([0, 1, 2, 3])));
        Assert.Throws<ArgumentException>(() => BauCuaFourReelsFrames.FinishGame(new BauCuaDice(0, 1, 2), [], BauCuaFourReelsJackpot.Off([0, 1, 2])));
        Assert.Throws<ArgumentOutOfRangeException>(() => BauCuaFourReelsFrames.FinishGame(
            new BauCuaDice(0, 1, 2), [new BauCuaFourReelsPayee(1, -1, 0)], BauCuaFourReelsJackpot.Off([0, 1, 2, 3])));
        Assert.Throws<ArgumentOutOfRangeException>(() => BauCuaFourReelsFrames.JoinTableInfo(new BauCuaFourReelsTable(
            BauCuaFourReelsPhase.Waiting, 0, [], 0, ByGate(), [.. Enumerable.Repeat(new BauCuaDice(0, 0, 0), BauCuaFourReelsWire.ResultsShown + 1)], null, null, [])));
        Assert.Throws<ArgumentOutOfRangeException>(() => BauCuaFourReelsFrames.JackpotHistory(
            [.. Enumerable.Repeat(new BauCuaFourReelsPop(1, 0, 1, default, []), BauCuaFourReelsWire.PopsShown + 1)]));
    }

    private static long[] ByGate(params (Animal Animal, long Amount)[] amounts)
    {
        var totals = new long[6];
        foreach (var (animal, amount) in amounts)
        {
            totals[(int)animal] = amount;
        }

        return totals;
    }

    private static BauCuaDice Dice(Animal first, Animal second, Animal third) => new((int)first, (int)second, (int)third);

    /// <summary>The frame as the client reads it, and nothing in it the contract never sends.</summary>
    private static void AssertFrame(string json, JsonArray frame)
    {
        Assert.Equal(json, Encoding.UTF8.GetString(WireCodec.EncodeJson(frame)));
        if (frame[1] is JsonObject body)
        {
            Assert.DoesNotContain(body["cmd"]!.GetValue<long>(), CommandsNeverSent);
            Assert.Empty(NamesIn(body).Intersect(NamesNeverSent));
        }
    }

    private static IEnumerable<string> NamesIn(JsonNode? node) => node switch
    {
        JsonObject body => body.SelectMany(entry => NamesIn(entry.Value).Prepend(entry.Key)),
        JsonArray list => list.SelectMany(NamesIn),
        _ => [],
    };
}
