using System.Text.Json.Nodes;
using Games.TienLen;
using Games.TienLen.LightBombs;
using Platform.GameHost.Games.TienLen;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.TienLen;
using Platform.Protocol.Tables;
using Platform.Protocol.TienLen;
using static Platform.GameHost.Tests.TienLen.TestCards;
using TienLenRules = Games.TienLen;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// The fit check of seam 2 (docs/THIET-KE-P6.md §5.1, §9 P6.0c): <see cref="ITableGame"/> and <see cref="ITableRound"/> are
/// implemented twice — by a toy game that looks nothing like Tiến Lên (<see cref="LowCardPays"/>, which has since grown
/// into the test game of the frame's core), and by Tiến Lên itself — and each is played to the end of a round through
/// the interfaces alone. The seam was frozen on a SKETCH of Tiến Lên written in this file; since step P6.5a the game
/// behind these tests is the real one (<see cref="TienLenGame"/>), and not one assertion had to move for it.
/// </summary>
public sealed class TableGameFitTests
{
    [Fact]
    public void A_toy_game_plays_a_round_through_the_interfaces()
    {
        var game = new LowCardPays();
        var request = new DealRequest([new(0, 1001), new(2, 1002), new(3, 1003)], Stake: 500, Memory: null);
        // The hold depends on how many seats are dealt in: the lowest card pays every other seat one stake.
        Assert.Equal(1_000, game.HoldFor(500, dealt: 3));
        Assert.Equal("""{"round":1}""", game.ParametersOf(request));

        var round = game.Deal(request, new Counting());
        var begun = Assert.IsType<RoundStep.Moved>(round.Begin());
        // One private frame a seat, each carrying its own seat; then a clock for the whole table.
        Assert.Equal("0,2,3", string.Join(',', begun.Tell.Select(told => Assert.IsType<Narration.Private>(told).Frame.Seat)));
        var clock = Assert.IsType<ClockRequest.For>(begun.Clock);
        Assert.Null(clock.Seat);

        // A command of the game keeps the running clock; the seat gets its own frame, everybody else another.
        var shown = Assert.IsType<RoundStep.Moved>(begun.Next.Handle(seat: 2, LowCardPays.Show, new JsonObject()));
        Assert.IsType<ClockRequest.Keep>(shown.Clock);
        Assert.Equal(2, Assert.IsType<Narration.AllExcept>(shown.Tell[0]).Seat);
        Assert.IsType<RoundStep.Refused>(shown.Next.Handle(seat: 2, LowCardPays.Show, new JsonObject()));
        Assert.IsType<RoundStep.Refused>(shown.Next.Handle(seat: 0, command: 253, new JsonObject()));
        Assert.IsType<RoundStep.Unchanged>(shown.Next.Elapsed(new ClockToken(clock.Token.Value + 1)));

        var ended = Assert.IsType<RoundStep.Moved>(shown.Next.Elapsed(clock.Token));
        var end = ended.Finished!;
        Assert.Equal(0, end.Seats.Sum(seat => seat.Net) + end.Rake);
        Assert.All(end.Seats, seat => Assert.True(seat.Net >= -game.HoldFor(500, 3)));
        // The result is told from what the settlement wrote, and the table's memory comes back at the next deal.
        var result = end.Result.Tell([.. end.Seats.Select(seat => new SeatPayout(seat.Seat, seat.Net, 10_000 + seat.Net))]);
        Assert.Equal(LowCardPays.Result, (long)result.ToWire()[1]!["cmd"]!);
        Assert.Equal("""{"round":2}""", game.ParametersOf(request with { Memory = end.Memory }));
        Assert.True(end.ResultPhase > TimeSpan.Zero);
    }

    [Fact]
    public void Tien_Len_sits_behind_the_interfaces_and_plays_a_round_to_its_settlement()
    {
        var game = new TienLenGame(global::Games.TienLen.TienLenVariants.LightBombsGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin);
        var request = new DealRequest([new(0, 1001), new(1, 1002), new(3, 1004)], Stake: 1_000, Memory: "a round was dealt here");
        var hold = game.HoldFor(request.Stake, request.Seats.Length);
        Assert.Equal(100_000, hold);
        Assert.Equal("""{"opening":false}""", game.ParametersOf(request));

        var step = Assert.IsType<RoundStep.Moved>(game.Deal(request, new Seeded(20261010)).Begin());
        // 250: one private frame a seat, thirteen cards each, no card twice over the table.
        var hands = step.Tell.Select(told => Assert.IsType<Narration.Private>(told).Frame).ToList();
        Assert.Equal("0,1,3", string.Join(',', hands.Select(frame => frame.Seat)));
        Assert.Equal(39, hands.SelectMany(frame => frame.ToWire()[1]!["cs"]!.AsArray().Select(card => (long)card!)).Distinct().Count());

        var first = Assert.IsType<ClockRequest.For>(step.Clock);
        var resumed = step.Next.ViewOf(first.Seat!.Value, Snapshot(request), clockLeft: TimeSpan.FromSeconds(14.5));
        Assert.Equal(first.Seat, resumed.Seat);
        Assert.Equal(1, (long)resumed.ToWire()[1]!["re"]!);
        Assert.False(step.Next.MayLeave(first.Seat.Value));
        Assert.True(step.Next.MayLeave(seat: 2));

        // A bad body, a wrong turn, a stale clock: refusals and nothing else - the round is the same value after them.
        var other = request.Seats.First(dealt => dealt.Seat != first.Seat).Seat;
        Assert.IsType<RoundStep.Refused>(step.Next.Handle(first.Seat.Value, TienLenWire.Play, new JsonObject { ["cs"] = "8" }));
        Assert.IsType<RoundStep.Refused>(step.Next.Handle(first.Seat.Value, TienLenWire.Play, new JsonObject { ["cs"] = new JsonArray(1e40, -1) }));
        Assert.IsType<RoundStep.Refused>(step.Next.Handle(other, TienLenWire.Pass, new JsonObject()));
        Assert.IsType<RoundStep.Unchanged>(step.Next.Elapsed(new ClockToken(first.Token.Value + 99)));

        // The machine plays every turn: a pass when it may, the lowest card when it leads. Every move is marked as its own.
        var machineMoves = 0;
        while (step.Finished is null)
        {
            var clock = Assert.IsType<ClockRequest.For>(step.Clock);
            step = Assert.IsType<RoundStep.Moved>(step.Next.Elapsed(clock.Token));
            Assert.Equal(clock.Seat, step.MachineMoveFor);
            Assert.All(step.Tell, told => Assert.IsType<Narration.Public>(told));
            machineMoves++;
        }

        var end = step.Finished;
        Assert.True(machineMoves >= 13);
        Assert.Equal(0, end.Seats.Sum(seat => seat.Net) + end.Rake);
        Assert.All(end.Seats, seat => Assert.True(seat.Net >= -hold));
        Assert.Equal(end.Rake, end.Seats.Sum(seat => seat.RakePaid));
        // 252 with fP, from the rows of the settlement.
        var told = end.Result.Tell([.. end.Seats.Select(seat => new SeatPayout(seat.Seat, seat.Net, 500_000 + seat.Net))]).ToWire();
        Assert.Equal(TienLenWire.Finish, (long)told[1]!["cmd"]!);
        Assert.Equal(end.Seats.Single(seat => seat.Net > 0).Net, (long)told[1]!["fP"]!["mX"]!);
        Assert.Equal(2, told[1]!["ps"]!.AsArray().Count);
    }

    /// <summary>
    /// Chop money through seam 2, as the real game (P6.5a) will tell it: the 251 of a chop carries <c>fP.mX</c> = the price
    /// of what was chopped × the stake — the rules' <c>MoveResult.Chop</c> — and NO other 251 of the round carries the key:
    /// not the lead that is chopped, not a pass, not a move the machine makes. (On any other play an <c>mX</c> would draw a
    /// "−" on the seat that played before, TLFS:1100-1114.) Nothing moves at the chop; it is paid in the one settlement,
    /// inside the nets.
    /// </summary>
    [Fact]
    public void The_251_of_a_chop_carries_its_price_times_the_stake_and_no_other_251_carries_an_amount()
    {
        var game = new TienLenGame(global::Games.TienLen.TienLenVariants.LightBombsGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin);
        var request = new DealRequest([new(0, 1001), new(1, 1002)], Stake: 1_000, Memory: "a round was dealt here");
        // Seat 0 holds the 2♥ and plays first; seat 1 holds the four nines.
        var dealing = new DealingSource(DealOf(firstSeat: 0, "2h 3s 3c 4d 5c 6h 7s 8d 10c Jh Qs Kd Ac", "9s 9c 9d 9h 4s 5d 6c 7h 8s 10d Jc Qh Ks"));
        var step = Assert.IsType<RoundStep.Moved>(game.Deal(request, dealing).Begin());
        Assert.Equal(0, Assert.IsType<ClockRequest.For>(step.Clock).Seat);

        // Every frame told after the deal, in order.
        var told = new List<JsonNode>();
        void Take(RoundStep answer)
        {
            step = Assert.IsType<RoundStep.Moved>(answer);
            told.AddRange(step.Tell.Select(narration => Assert.IsType<Narration.Public>(narration).Frame.ToWire()[1]!));
        }

        // A red two is led; the four nines chop it; seat 0 passes. Then the machine plays the rest: seat 1 leads its lowest
        // card eight times and seat 0 passes eight times, and seat 1's last card ends the round (a 252, no 251).
        Take(step.Next.Handle(seat: 0, TienLenWire.Play, Play("2h")));
        Take(step.Next.Handle(seat: 1, TienLenWire.Play, Play("9s 9c 9d 9h")));
        var chop = told[^1];
        Take(step.Next.Handle(seat: 0, TienLenWire.Pass, new JsonObject()));
        while (step.Finished is null)
        {
            Take(step.Next.Elapsed(Assert.IsType<ClockRequest.For>(step.Clock).Token));
        }

        Assert.Equal(3 + 16, told.Count);
        Assert.All(told, frame => Assert.Equal(TienLenWire.Move, (long)frame["cmd"]!));

        // The chop's own frame: seat 1 played it, and a red two costs 6 cards.
        Assert.Equal("1002", chop["fP"]!["uid"]!.ToString());
        Assert.Equal(6 * request.Stake, (long)chop["fP"]!["mX"]!);
        // And that frame alone.
        Assert.Same(chop, Assert.Single(told, frame => frame["fP"]!.AsObject().ContainsKey("mX")));

        // Paid in the settlement: seat 0 owes its twelve cards to the winner and the two to the seat that chopped it -
        // here the same seat, which bears the rake of the twelve cards alone.
        var end = step.Finished;
        Assert.Equal("-18000,17760", string.Join(',', end.Seats.Select(seat => seat.Net)));
        Assert.Equal(240, end.Rake);
        Assert.Equal(0, end.Seats.Sum(seat => seat.Net) + end.Rake);
    }

    /// <summary>
    /// The chop that ENDS the round, through seam 2. The play that ends a round has no 251 — the 252 tells it — so its chop
    /// is told by no frame of its own: no <c>mX</c> on any 251 of the round, nothing but the cards and the nets on the 252
    /// (no <c>sm</c>, no <c>rfu</c>, no <c>lm</c>: docs/HOP-DONG-TIEN-LEN.md). The rules still say it was a chop
    /// (<c>MoveResult.Chop</c> is set on that play), and it is paid: it is in the nets the settlement leaves through the
    /// seam, and so in the <c>mX</c> of the 252's rows.
    /// </summary>
    [Fact]
    public void A_chop_that_ends_the_round_has_no_251_and_is_told_by_the_nets_of_the_252_alone()
    {
        string[] dealt =
        [
            "3c 4c 5c 6c 7c 8c 9c 10c Jc 3s 3d 4s 5s",
            "3h 4h 5h 6h 7h 8h 9h 10h Jh Ks Kc Kd Kh",
            "4d 5d 6d 7d 8d 9d 10d Jd Qd 2h 6s 7s 8s",
        ];
        // Three straights of nine cards, each higher than the last; seat 2 wins the trick and leads its 2♥; seat 1, left
        // with nothing but its four kings, chops it and is out.
        (int Seat, string? Cards)[] moves =
        [
            (0, "3c 4c 5c 6c 7c 8c 9c 10c Jc"), (1, "3h 4h 5h 6h 7h 8h 9h 10h Jh"), (2, "4d 5d 6d 7d 8d 9d 10d Jd Qd"),
            (0, null), (1, null), (2, "2h"), (0, null), (1, "Ks Kc Kd Kh"),
        ];

        var game = new TienLenGame(global::Games.TienLen.TienLenVariants.LightBombsGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin);
        var request = new DealRequest([new(0, 1001), new(1, 1002), new(2, 1003)], Stake: 1_000, Memory: "a round was dealt here");
        var step = Assert.IsType<RoundStep.Moved>(game.Deal(request, new DealingSource(DealOf(firstSeat: 0, dealt))).Begin());
        Assert.Equal(0, Assert.IsType<ClockRequest.For>(step.Clock).Seat);

        var told = new List<JsonNode>();
        foreach (var (seat, cards) in moves)
        {
            Assert.Null(step.Finished);
            step = Assert.IsType<RoundStep.Moved>(cards is null
                ? step.Next.Handle(seat, TienLenWire.Pass, new JsonObject())
                : step.Next.Handle(seat, TienLenWire.Play, Play(cards)));
            if (step.Finished is null)
            {
                told.Add(Assert.IsType<Narration.Public>(Assert.Single(step.Tell)).Frame.ToWire()[1]!);
            }
        }

        // Seven 251 for the seven moves before the last, none with an amount; the last move is told by no 251 at all.
        var end = step.Finished ?? throw new Xunit.Sdk.XunitException("The four kings were seat 1's last cards.");
        Assert.Empty(step.Tell);
        Assert.IsType<ClockRequest.None>(step.Clock);
        Assert.Equal(7, told.Count);
        Assert.All(told, frame => Assert.Equal(TienLenWire.Move, (long)frame["cmd"]!));
        Assert.DoesNotContain(told, frame => frame["fP"]!.AsObject().ContainsKey("mX"));

        // The rules, played the same way, say that last play WAS a chop: seat 1 chopped seat 2's red two, six cards.
        var rules = TienLenRules.Round.Start(
            new TienLenRules.Deal(dealt.Select((hand, seat) => new SeatHand(seat, CardSet.Of([.. hand.Split(' ').Select(CardOf)]))), firstSeat: 0),
            LightBombsRules.OtherRounds).State;
        MoveResult? last = null;
        foreach (var (seat, cards) in moves)
        {
            last = cards is null
                ? TienLenRules.Round.Pass(rules, seat)
                : TienLenRules.Round.Apply(rules, seat, TienLenRules.Move.Play(CardSet.Of([.. cards.Split(' ').Select(CardOf)])));
            Assert.True(last.Accepted);
            rules = last.State;
        }

        Assert.True(rules.IsFinished);
        Assert.Equal(new Chop(ChopperSeat: 1, ChoppedSeat: 2, Combination.Classify(CardSet.Of(CardOf("2h")))!, PriceInUnits: 6), last!.Chop);

        // And the chop is paid in the one settlement: seat 2 owes its three cards and the two, seat 0 its four cards; the
        // winner collects the seven cards less the rake, and the six of the chop on top.
        Assert.Equal("-4000,12860,-9000", string.Join(',', end.Seats.Select(seat => seat.Net)));
        Assert.Equal(140, end.Rake);
        Assert.Equal(0, end.Seats.Sum(seat => seat.Net) + end.Rake);

        // The 252: the play that ended the round and the nets. Nothing else speaks of the chop.
        var finish = end.Result.Tell([.. end.Seats.Select(seat => new SeatPayout(seat.Seat, seat.Net, 500_000 + seat.Net))]).ToWire()[1]!;
        Assert.Equal(TienLenWire.Finish, (long)finish["cmd"]!);
        Assert.Equal(12_860, (long)finish["fP"]!["mX"]!);
        Assert.Equal(4, finish["fP"]!["dCs"]!.AsArray().Count);
        Assert.Equal("-4000,-9000", string.Join(',', finish["ps"]!.AsArray().Select(row => (long)row!["mX"]!)));
        Assert.DoesNotContain(FrameAssert.Keys(finish), key => key.Split('.')[^1] is "sm" or "rfu" or "lm");
    }

    [Fact]
    public void An_instant_win_of_Tien_Len_is_over_at_Begin_with_nothing_told_before_its_settlement()
    {
        // An unshuffled deck gives the lowest seat the four threes: an instant win at a table's opening round.
        var game = new TienLenGame(global::Games.TienLen.TienLenVariants.LightBombsGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin);
        var request = new DealRequest([new(0, 1001), new(1, 1002)], Stake: 1_000, Memory: null);
        Assert.Equal("""{"opening":true}""", game.ParametersOf(request));

        var step = Assert.IsType<RoundStep.Moved>(game.Deal(request, new Unshuffled()).Begin());

        Assert.Empty(step.Tell);
        Assert.IsType<ClockRequest.None>(step.Clock);
        var end = step.Finished!;
        Assert.Equal("25480,-26000", string.Join(',', end.Seats.Select(seat => seat.Net)));
        var told = end.Result.Tell([new(0, 25_480, 525_480), new(1, -26_000, 474_000)]).ToWire();
        Assert.DoesNotContain("fP", FrameAssert.Keys(told));
        Assert.Equal((long)InstantWinKind.FourThrees, (long)told[1]!["ps"]![0]!["whR"]!);
    }

    private static TableSnapshot Snapshot(DealRequest request) => new(
        request.Stake,
        TablePhase.Playing,
        Seats: 4,
        ResultMilliseconds: 5_000,
        [.. request.Seats.Select(dealt => new TableSeat(dealt.PlayerId, dealt.Seat, "p" + dealt.PlayerId, 500_000, dealt.Seat == 0, "/a/01.png", false))]);

    private sealed class Counting : IRandomSource
    {
        private int _next;

        public int NextBelow(int exclusiveUpperBound) => _next++ % exclusiveUpperBound;
    }

    private sealed class Seeded(int seed) : IRandomSource
    {
        private readonly Random _random = new(seed);

        public int NextBelow(int exclusiveUpperBound) => _random.Next(exclusiveUpperBound);
    }

    private sealed class Unshuffled : IRandomSource
    {
        public int NextBelow(int exclusiveUpperBound) => exclusiveUpperBound - 1;
    }
}
