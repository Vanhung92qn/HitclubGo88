using Games.MauBinh;
using Games.MauBinh.FlatScoops;
using Games.MauBinh.ScaledScoops;
using Platform.GameHost.Games.MauBinh;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Protocol.MauBinh;
using Platform.Protocol.Tables;
using static Platform.GameHost.Tests.MauBinh.MauBinhKit;

namespace Platform.GameHost.Tests.MauBinh;

/// <summary>
/// The Hitclub and Go88 version of Mậu Binh under its canonical id 2004 (<see cref="MauBinhVariants"/>; docs/cong/SO-LUAT-NHOM-A.md
/// §13): the same table as Sunwin's 4, held, played, settled and told at its own prices (<see cref="ScaledScoopsRules"/>).
/// </summary>
public sealed partial class MauBinhGameTests
{
    private static readonly MauBinhGame Go88 = new(MauBinhVariants.ScaledScoopsGameId, TableWireKind.Sunwin);

    // Seat 0: four nines behind, a full house in the middle, a triple in front — a bonus in every row, at either portal. Seat 1:
    // two pairs, a pair, a queen. Seat 0 takes every row: "Sập Hầm".
    private const string BonusRows = "9s 9c 9d 9h Kh | 8s 8c 8d 3h 3c | 5s 5c 5d";
    private const string Beaten = "Ad Ac 7d 7h 2s | Ks Kd Tc 6h 4s | Qs Jd 4c";

    // Two straight flushes: Sunwin's server lays the ace-to-five behind (AutoArrange), a hand the Go88 client calls fouled.
    private const string TwoStraightFlushes = "As 2s 3s 4s 5s Ah Kh Qh Jh Th 9d 7c 6d";
    private const string Odd = "2c 3d 4h 6c 7d 8h Tc Jd Qs Ks 3c 5d 8s";

    [Fact]
    public void The_go88_version_is_sunwins_table_under_its_own_id()
    {
        Assert.Equal(2004, Go88.GameId);
        var (go88, sunwin) = (Go88.Rules, Game.Rules);
        Assert.Equal<IEnumerable<int>>(sunwin.TableSizes, go88.TableSizes);
        Assert.Equal<IEnumerable<long>>(sunwin.Stakes, go88.Stakes);
        Assert.Equal(
            (sunwin.MinimumPlayers, sunwin.Start, sunwin.RulesVersion, sunwin.ResultDisplay, sunwin.Listing),
            (go88.MinimumPlayers, go88.Start, go88.RulesVersion, go88.ResultDisplay, go88.Listing));

        // 2% of what a seat wins: the 7 results of Go88's tables a capture measured (SO-LUAT-NHOM-A §13.1).
        Assert.Equal(200, go88.RakeBasisPoints);
        Assert.Equal(Game.RoomCommands.Order(), Go88.RoomCommands.Order());
        Assert.Equal(TableCommands.For(Game).Commands.Keys.Order(), TableCommands.For(Go88).Commands.Keys.Order());
        Assert.Equal(Game.NamedHands, Go88.NamedHands);

        // No version is assumed for an id no version has.
        foreach (var other in new[] { 0, 2, 1004, 2002, 3004 })
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new MauBinhGame(other, TableWireKind.Sunwin));
        }
    }

    [Fact]
    public void A_go88_seat_is_held_for_144_stakes_for_every_other_seat_dealt_in()
    {
        foreach (var stake in Go88.Rules.Stakes)
        {
            Assert.Equal((144 * stake, 288 * stake, 432 * stake), (Go88.HoldFor(stake, 2), Go88.HoldFor(stake, 3), Go88.HoldFor(stake, 4)));
        }
    }

    /// <summary>
    /// One deal, both versions: Sunwin's rows 4 + 2 + 3 and a flat scoop of 3, Go88's rows 8 + 4 + 6 and a scoop of as much again
    /// — what the 602 tells each row (<c>gr[].sc</c>, the Go88 page shows them as sent: MauBinhController.ts:1117-1138), and the
    /// money: 2% off the winner either way.
    /// </summary>
    [Fact]
    public void The_same_deal_is_settled_and_told_at_each_versions_prices()
    {
        var sunwin = Played(Game, BonusRows, Beaten);
        Assert.Equal([(0, 11_760L, 240L), (1, -12_000L, 0L)], sunwin.End.Seats.Select(s => (s.Seat, s.Net, s.RakePaid)));
        Assert.Contains("""{"uid":"1001","cs":[""", sunwin.Told, StringComparison.Ordinal);
        Assert.Contains("""],"gr":[[{"sc":4,"uid":"1002"}],[{"sc":2,"uid":"1002"}],[{"sc":3,"uid":"1002"}]],"psh":3,"psl":0,"rp":0,"tp":12,"mX":11760,""", sunwin.Told, StringComparison.Ordinal);
        Assert.Contains("""],"gr":[[{"sc":-4,"uid":"1001"}],[{"sc":-2,"uid":"1001"}],[{"sc":-3,"uid":"1001"}]],"psh":-3,"psl":0,"rp":0,"tp":-12,"mX":-12000,""", sunwin.Told, StringComparison.Ordinal);

        var go88 = Played(Go88, BonusRows, Beaten);
        Assert.Equal([(0, 35_280L, 720L), (1, -36_000L, 0L)], go88.End.Seats.Select(s => (s.Seat, s.Net, s.RakePaid)));
        Assert.Contains("""],"gr":[[{"sc":8,"uid":"1002"}],[{"sc":4,"uid":"1002"}],[{"sc":6,"uid":"1002"}]],"psh":18,"psl":0,"rp":0,"tp":36,"mX":35280,""", go88.Told, StringComparison.Ordinal);
        Assert.Contains("""],"gr":[[{"sc":-8,"uid":"1001"}],[{"sc":-4,"uid":"1001"}],[{"sc":-6,"uid":"1001"}]],"psh":-18,"psl":0,"rp":0,"tp":-36,"mX":-36000,""", go88.Told, StringComparison.Ordinal);

        Assert.Equal(RoundTranscript.Format, go88.End.Record.Format);
        Assert.NotNull(RoundTranscript.Decode(go88.End.Record.Bytes.Span, ScaledScoopsRules.Rules));
    }

    /// <summary>
    /// The clock runs out on a 2004 table: the seats still arranging are laid out under Go88's rules — the ace-high straight flush
    /// behind — and the record plays again under them alone: under Sunwin's, the rows the server laid out are not the rows it
    /// would lay out, and the record reads as no round.
    /// </summary>
    [Fact]
    public void The_clock_lays_a_go88_seat_out_under_go88s_rules()
    {
        var begun = Assert.IsType<RoundStep.Moved>(Go88.Deal(Request(1_000, 0, 1), new PlannedShuffle(Cards(TwoStraightFlushes), Cards(Odd))).Begin());
        var elapsed = Assert.IsType<RoundStep.Moved>(begun.Next.Elapsed(Assert.IsType<ClockRequest.For>(begun.Clock).Token));
        var end = Assert.IsType<RoundEnd>(elapsed.Finished);

        var record = RoundTranscript.Decode(end.Record.Bytes.Span, ScaledScoopsRules.Rules)!;
        Assert.Equal([0, 1], record.Arranged);
        var laid = record.Plays.Single(play => play.Seat == 0).Arrangement;
        Assert.False(ScaledScoopsRules.Rules.IsFouled(laid));
        Assert.Equal(Codes("Ah Kh Qh Jh Th").Order(), laid.Back.Select(card => card.Code).Order());
        Assert.Null(RoundTranscript.Decode(end.Record.Bytes.Span, FlatScoopsRules.Rules));

        // The same deal at Sunwin's table lays the ace-to-five behind.
        var sunwin = Assert.IsType<RoundStep.Moved>(Game.Deal(Request(1_000, 0, 1), new PlannedShuffle(Cards(TwoStraightFlushes), Cards(Odd))).Begin());
        var sunwinEnd = Assert.IsType<RoundStep.Moved>(sunwin.Next.Elapsed(Assert.IsType<ClockRequest.For>(sunwin.Clock).Token)).Finished!;
        var sunwinLaid = RoundTranscript.Decode(sunwinEnd.Record.Bytes.Span, FlatScoopsRules.Rules)!.Plays.Single(play => play.Seat == 0).Arrangement;
        Assert.Equal(Codes("As 2s 3s 4s 5s").Order(), sunwinLaid.Back.Select(card => card.Code).Order());
    }

    /// <summary>
    /// The help image's order on the clock (lead, 2026-12-14): a seat holding an ace-to-five and a king-high straight flush that runs
    /// out of time at a 2004 table gets the king-high in "Chi 1" and the ace-to-five in the middle — never the layout the unpatched
    /// client would call sound and the server pays as fouled. At Sunwin's table the ace-to-five stays in "Chi 1".
    /// </summary>
    [Fact]
    public void The_clock_lays_the_ace_to_five_straight_flush_under_a_king_high_one_at_a_go88_table()
    {
        const string hand = "As 2s 3s 4s 5s 9h Th Jh Qh Kh 9d 7c 6d";
        RoundEnd LaidOut(MauBinhGame game)
        {
            var begun = Assert.IsType<RoundStep.Moved>(game.Deal(Request(1_000, 0, 1), new PlannedShuffle(Cards(hand), Cards(Odd))).Begin());
            return Assert.IsType<RoundStep.Moved>(begun.Next.Elapsed(Assert.IsType<ClockRequest.For>(begun.Clock).Token)).Finished!;
        }

        var laid = RoundTranscript.Decode(LaidOut(Go88).Record.Bytes.Span, ScaledScoopsRules.Rules)!.Plays.Single(play => play.Seat == 0).Arrangement;
        Assert.False(ScaledScoopsRules.Rules.IsFouled(laid));
        Assert.Equal(Codes("9h Th Jh Qh Kh").Order(), laid.Back.Select(card => card.Code).Order());
        Assert.Equal(Codes("As 2s 3s 4s 5s").Order(), laid.Middle.Select(card => card.Code).Order());

        var sunwinLaid = RoundTranscript.Decode(LaidOut(Game).Record.Bytes.Span, FlatScoopsRules.Rules)!.Plays.Single(play => play.Seat == 0).Arrangement;
        Assert.Equal(Codes("As 2s 3s 4s 5s").Order(), sunwinLaid.Back.Select(card => card.Code).Order());
    }

    // Both seats done with the rows as written; the result told with each seat's balance at 500,000 plus its net.
    private static (RoundEnd End, string Told) Played(MauBinhGame game, string first, string second)
    {
        var begun = Assert.IsType<RoundStep.Moved>(game.Deal(Request(1_000, 0, 1), new PlannedShuffle(Cards(first), Cards(second))).Begin());
        var done = Step(begun.Next, 0, MauBinhWire.Arranged, Codes(first));
        var end = Assert.IsType<RoundEnd>(Step(done.Next, 1, MauBinhWire.Arranged, Codes(second)).Finished);
        Assert.Equal(0, end.Seats.Sum(s => s.Net) + end.Rake);
        return (end, Json(end.Result.Tell([.. end.Seats.Select(s => new SeatPayout(s.Seat, s.Net, 500_000 + s.Net))])));
    }
}
