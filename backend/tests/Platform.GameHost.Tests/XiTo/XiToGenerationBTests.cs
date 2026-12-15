using System.Text.Json.Nodes;
using Games.XiTo;
using Platform.GameHost.Games.XiTo;
using Platform.GameHost.Tables;
using Platform.Protocol.Tables;
using Platform.Protocol.XiTo;
using static Platform.GameHost.Tests.XiTo.XiToKit;

namespace Platform.GameHost.Tests.XiTo;

/// <summary>
/// Xì Tố 2007 on the generation-B wire (Hitclub, Go88; docs/cong/go88/HOP-DONG-XI-TO.md), behind the table seams: the frames its page
/// reads — the 803 that opens the betting on the third card with <c>fP</c> of nobody (L-X1), the 804 of a round nobody could bet in with
/// the same, a 9 sent as 8 while the hands still compare as 9 (L-X2), a 202 with <c>cs</c> on every row and <c>fc:-1</c> before the choice
/// (L-X6). The seats of XiToGameTests: 1001 at seat 0 with 10,000 chips and A♠ 7♣ K♠ 9♦ 8♥, 1002 at seat 2 with 5,000 and K♥ T♣ K♦ 8♦ 7♦,
/// 1003 at seat 4 with 300 and Q♠ J♣ Q♥ J♦ T♥; stake 100.
/// </summary>
public sealed class XiToGenerationBTests
{
    private const long Stake = 100;
    private const TableWireKind GenerationB = TableWireKind.GenerationB;

    private static readonly int[] Nothing = H("A♠ 7♣ K♠ 9♦ 8♥");
    private static readonly int[] Kings = H("K♥ T♣ K♦ 8♦ 7♦");
    private static readonly int[] TwoPairs = H("Q♠ J♣ Q♥ J♦ T♥");

    private static readonly DealRequest Request = new DealRequest([new(0, 1001), new(2, 1002), new(4, 1003)], Stake, Memory: null) { Chips = [10_000, 5_000, 300] };

    private static readonly TableSnapshot Table = XiToTables.Of(
        Stake,
        TablePhase.Playing,
        XiToTables.Seat(1001, 0, main: 50_000, chips: 10_000, dealt: true, owner: true),
        XiToTables.Seat(1004, 1, main: 2_000, chips: 0),
        XiToTables.Seat(1002, 2, main: 20_000, chips: 5_000, dealt: true),
        XiToTables.Seat(1003, 4, main: 1_000, chips: 300, dealt: true)) with { Wire = GenerationB };

    private static RoundStep.Moved Begun(TableWireKind wire, DealRequest? request = null, params int[][] hands) =>
        Assert.IsType<RoundStep.Moved>(new XiToGame(XiToVariants.UncappedThreeStreetsGameId, wire)
            .Deal(request ?? Request, Dealing(hands.Length == 0 ? [Nothing, Kings, TwoPairs] : hands)).Begin());

    private static RoundStep.Moved Move(RoundStep.Moved step, int seat, long command, JsonObject? body = null) =>
        Assert.IsType<RoundStep.Moved>(step.Next.Handle(seat, command, body ?? new JsonObject { ["cmd"] = command }));

    private static JsonObject Reveal(string card) => new() { ["cmd"] = XiToWire.Reveal, ["cs"] = (long)C(card) };

    private static string Told(Narration told) => told switch
    {
        Narration.Public spoken => Text(spoken.Frame.ToWire()),
        Narration.Private spoken => $"seat {spoken.Frame.Seat}: " + Text(spoken.Frame.ToWire()),
        Narration.Undealt spoken => "undealt: " + Text(spoken.Frame.ToWire()),
        _ => throw new Xunit.Sdk.XunitException($"Xì Tố never tells {told.GetType().Name}."),
    };

    /// <summary>The seat in turn checks, street after street, until the round is over.</summary>
    private static RoundStep.Moved CheckedDown(RoundStep.Moved step)
    {
        for (var moves = 0; step.Finished is null; moves++)
        {
            Assert.True(moves < 20, "the round never ended");
            step = Move(step, Assert.IsType<ClockRequest.For>(step.Clock).Seat!.Value, XiToWire.Check);
        }

        return step;
    }

    [Fact]
    public void The_cards_turn_with_no_tP_and_the_third_card_opens_the_betting_with_fP_of_nobody_and_the_antes_as_pot_1()
    {
        // The deal reads as on Sunwin's wire: each seat its own two cards, lpi; a seat that watches none.
        var begun = Begun(GenerationB);
        Assert.Equal(Begun(TableWireKind.Sunwin).Tell.Select(Told), begun.Tell.Select(Told));

        var turned = Move(Move(Move(begun, 0, XiToWire.Reveal, Reveal("7♣")), 2, XiToWire.Reveal, Reveal("K♥")), 4, XiToWire.Reveal, Reveal("Q♠"));
        Assert.Equal(
        [
            """[5,{"cmd":802,"ps":[{"uid":"1001","cs":25},{"uid":"1002","cs":51},{"uid":"1003","cs":44}]}]""",
            """[5,{"cmd":803,"fP":{"uid":""},"ps":[{"uid":"1001","cs":[25,48],"cb":0,"m":9900},{"uid":"1002","cs":[51,50],"cb":0,"m":4900},{"uid":"1003","cs":[44,47],"cb":0,"m":200}],"tP":{"uid":"1002"},"mb":0,"pots":[{"id":1,"m":300}]}]""",
        ], turned.Tell.Select(Told));

        // The street a move closes: fP is the move, the pots from 1.
        var raised = Move(turned, 2, XiToWire.Raise, new JsonObject { ["cmd"] = XiToWire.Raise, ["b"] = 2_100L });
        var called = Move(Move(raised, 4, XiToWire.Call), 0, XiToWire.Call);
        var street = Assert.Single(called.Tell.Select(Told));
        Assert.StartsWith("""[5,{"cmd":803,"fP":{"uid":"1001","pS":2,"cb":2100,"m":7800},"ps":[""", street, StringComparison.Ordinal);
        // 1003 is all in at 300 in all: the antes and the street to its level are pot 1, the rest of 1001's and 1002's bets pot 2.
        Assert.EndsWith(""","pots":[{"id":1,"m":900},{"id":2,"m":3800}]}]""", street, StringComparison.Ordinal);
    }

    [Fact]
    public void A_round_nobody_can_bet_in_turns_the_cards_and_ends_with_fP_of_nobody()
    {
        // Each seat brings the ante and nothing more: after the choice nobody can bet, the cards are dealt out and the hands shown.
        var antesOnly = new DealRequest([new(0, 1001), new(2, 1002)], Stake, Memory: null) { Chips = [100, 100] };
        var end = Move(Move(Begun(GenerationB, antesOnly, Nothing, Kings), 0, XiToWire.Reveal, Reveal("7♣")), 2, XiToWire.Reveal, Reveal("K♥"));
        Assert.Equal(["""[5,{"cmd":802,"ps":[{"uid":"1001","cs":25},{"uid":"1002","cs":51}]}]"""], end.Tell.Select(Told));
        var finished = end.Finished!;
        Assert.Equal([(0, -100L, 0L), (2, 98L, 2L)], finished.Seats.Select(seat => (seat.Seat, seat.Net, seat.RakePaid)));

        Assert.Equal(
            """[5,{"cmd":804,"fP":{"uid":""},"ps":[{"uid":"1001","m":0,"mX":-100,"iw":false,"rM":7,"rh":0,"cs":[0,25,48,34,31]},"""
            + """{"uid":"1002","m":198,"mX":98,"iw":true,"rM":205,"rh":1,"cs":[37,51,50,30,26]}],"pots":[{"id":1,"m":200,"uid":"1002"}]}]""",
            Text(finished.Result.Tell([new SeatPayout(0, -100, 7, Chips: 0), new SeatPayout(2, 98, 7, Chips: 198)]).ToWire()));
    }

    [Fact]
    public void A_ten_to_ace_flush_is_sent_as_8_and_still_beats_a_nine_to_king_flush()
    {
        // 1001: A♠ T♠ | J♠ Q♠ K♠, T♠ up — Sunwin's 9, "TPS Thượng". 1002: K♥ 9♥ | T♥ J♥ Q♥, K♥ up — 8, a straight flush to the king.
        var hands = new[] { H("A♠ T♠ J♠ Q♠ K♠"), H("K♥ 9♥ T♥ J♥ Q♥") };
        var twoSeats = new DealRequest([new(0, 1001), new(2, 1002)], Stake, Memory: null) { Chips = [10_000, 5_000] };
        string ResultOn(TableWireKind wire)
        {
            var turned = Move(Move(Begun(wire, twoSeats, hands), 0, XiToWire.Reveal, Reveal("T♠")), 2, XiToWire.Reveal, Reveal("K♥"));
            var end = CheckedDown(turned).Finished!;
            Assert.Equal([(0, 98L), (2, -100L)], end.Seats.Select(seat => (seat.Seat, seat.Net)));
            return Text(end.Result.Tell([new SeatPayout(0, 98, 1, Chips: 10_098), new SeatPayout(2, -100, 1, Chips: 4_900)]).ToWire());
        }

        // The label only: the pot goes to the ten-to-ace on both wires (the hands compare as 9 above 8), and only Sunwin's says 9.
        var generationB = ResultOn(GenerationB);
        Assert.Contains("""{"uid":"1001","m":10098,"mX":98,"iw":true,"rM":10099,"rh":8,"cs":[0,36,40,44,48]}""", generationB, StringComparison.Ordinal);
        Assert.StartsWith("""[5,{"cmd":804,"fP":{"uid":"1002","pS":3,"cb":0,"m":4900,"mX":-100,"iw":false,"rM":4901,"rh":8,"cs":[35,51,39,43,47]},""", generationB, StringComparison.Ordinal);
        Assert.EndsWith(""","pots":[{"id":1,"m":200,"uid":"1001"}]}]""", generationB, StringComparison.Ordinal);
        var sunwin = ResultOn(TableWireKind.Sunwin);
        Assert.Contains("""{"uid":"1001","m":10098,"mX":98,"rM":10099,"rh":9,"cs":[0,36,40,44,48]}""", sunwin, StringComparison.Ordinal);
        Assert.EndsWith(""","pots":[{"id":0,"m":200,"uid":"1001"}]}]""", sunwin, StringComparison.Ordinal);
    }

    [Fact]
    public void A_seat_that_comes_back_before_it_chose_reads_its_two_cards_and_fc_minus_1_and_after_its_hole_card()
    {
        var begun = Begun(GenerationB);
        var before = Body(begun.Next.ViewOf(2, Table, TimeSpan.FromSeconds(9)).ToWire());
        var rows = before["ps"]!.AsArray();
        Assert.Equal(("[51,37]", -1L), (rows[2]!["cs"]!.ToJsonString(), (long)rows[2]!["fc"]!));   // its page opens the choice again
        Assert.Equal(["[]", "[]", "[]"], new[] { rows[0], rows[1], rows[3] }.Select(row => row!["cs"]!.ToJsonString()));
        Assert.All(rows, row => Assert.Equal("", (string)row!["a"]!));
        Assert.Equal((100L, 100L, 1L), ((long)before["mb"]!, (long)rows[2]!["cb"]!, (long)before["re"]!));
        Assert.Empty(before["pots"]!.AsArray());

        // Chosen: its hole card first, named in fc — and nobody else learns it, not even that it chose.
        var chosen = Move(begun, 2, XiToWire.Reveal, Reveal("K♥"));
        var after = Body(chosen.Next.ViewOf(2, Table, TimeSpan.FromSeconds(8)).ToWire())["ps"]![2]!;
        Assert.Equal(("[37,51]", 37L), (after["cs"]!.ToJsonString(), (long)after["fc"]!));
        Assert.Equal(
            Text(begun.Next.ViewOf(0, Table, TimeSpan.FromSeconds(8)).ToWire()),
            Text(chosen.Next.ViewOf(0, Table, TimeSpan.FromSeconds(8)).ToWire()));
    }

    [Fact]
    public void The_tables_snapshot_of_a_running_round_has_an_empty_cs_on_every_row_and_no_fc()
    {
        var body = Body(new XiToGame(XiToVariants.UncappedThreeStreetsGameId, GenerationB).Snapshot(Table));
        Assert.Equal((4L, 100L), ((long)body["gS"]!, (long)body["mb"]!));
        Assert.Null(body["re"]);
        Assert.Equal(
            [(true, "[]"), (false, "[]"), (true, "[]"), (true, "[]")],
            body["ps"]!.AsArray().Select(row => ((bool)row!["pi"]!, row["cs"]!.ToJsonString())));
        Assert.All(body["ps"]!.AsArray(), row => Assert.Equal(((JsonNode?)null, ""), (row!["fc"], (string)row["a"]!)));
    }
}
