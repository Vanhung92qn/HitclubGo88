using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Games.Phom;
using Platform.GameHost.Games.Phom;
using Platform.GameHost.Tables;
using Platform.Protocol.Phom;
using Platform.Protocol.Tables;
using static Platform.GameHost.Tests.Phom.PhomCards;
using SeatResult = Platform.GameHost.Tables.SeatResult;

namespace Platform.GameHost.Tests.Phom;

/// <summary>
/// The Hitclub and Go88 Phỏm (2008, <c>RisingEatsRules</c>; docs/cong/SO-LUAT-NHOM-A.md §17) on the same host frame as Sunwin's:
/// the same table under its own id and hold, each eat told at its own version's price, and a win by a lay or a send down to one
/// card — a player's or the machine's — told after its move, then settled, with no turn after it.
/// </summary>
public sealed partial class PhomGameTests
{
    private static readonly PhomGame Rising = new(PhomVariants.RisingEatsGameId, TableWireKind.Sunwin);

    private static readonly ImmutableArray<DealtSeat> ThreePlayers = [new(0, 1001), new(1, 1002), new(2, 1003)];

    [Fact]
    public void The_hitclub_and_go88_version_is_the_same_table_under_its_own_id_held_at_seventeen_stakes()
    {
        Assert.Equal(2008, Rising.GameId);
        Assert.Equal(Game.Rules.TableSizes, Rising.Rules.TableSizes);
        Assert.Equal(Game.Rules.Stakes, Rising.Rules.Stakes);
        Assert.Equal(
            (Game.Rules.MinimumPlayers, Game.Rules.Start, Game.Rules.RulesVersion, Game.Rules.RakeBasisPoints, Game.Rules.ResultDisplay, Game.Rules.Listing),
            (Rising.Rules.MinimumPlayers, Rising.Rules.Start, Rising.Rules.RulesVersion, Rising.Rules.RakeBasisPoints, Rising.Rules.ResultDisplay, Rising.Rules.Listing));
        Assert.Equal(Game.RoomCommands.Order(), Rising.RoomCommands.Order());
        foreach (var stake in Rising.Rules.Stakes)
        {
            foreach (var dealt in new[] { 2, 3, 4 })
            {
                Assert.Equal(17L * (dealt - 1) * stake, Rising.HoldFor(stake, dealt));
                Assert.Equal(11L * (dealt - 1) * stake, Game.HoldFor(stake, dealt));
            }
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => Rising.HoldFor(1_000, 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PhomGame(1008, TableWireKind.Sunwin));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PhomBotGame(1008));
        Assert.Equal(2008, new PhomBotGame(PhomVariants.RisingEatsGameId).GameId);
    }

    /// <summary>
    /// One deal and the same moves at both versions (Games.Phom.Tests.RisingEatsTests' three plain eats): seat 1 eats three of seat 0's
    /// cards before its laying turn — 1, 1, 1 stake at Sunwin's, 1, 2, 2 here — then lays all its melds down to 8♣. Here that is a
    /// win: the lay is told, then the round ends on the settlement, with no clock and no 851. At Sunwin's the seat throws on.
    /// </summary>
    [Fact]
    public void Each_eat_is_told_at_its_versions_price_and_a_lay_down_to_one_card_ends_the_round_here_only()
    {
        var deal = DealOf(0, [(0, "7s 9c Kd 2h 3c 8h 10c Qs Jh 6d"), (1, "5s 6s 9h 9d Jd Qd Ac 2d 4s")], "10h 3d 5c 8c");
        var prices = new Dictionary<int, long[]>();
        foreach (var game in new[] { Game, Rising })
        {
            var step = Assert.IsType<RoundStep.Moved>(game.Round(new DealRequest(TwoPlayers, 1_000, Memory: null), deal).Begin());
            var told = new List<long>();
            foreach (var (seat, command, body) in new (int, long, string)[]
            {
                (0, PhomWire.Discard, Code("7s")), (1, PhomWire.Eat, "{}"), (1, PhomWire.Discard, Code("2d")),
                (0, PhomWire.Draw, "{}"), (0, PhomWire.Discard, Code("9c")), (1, PhomWire.Eat, "{}"), (1, PhomWire.Discard, Code("4s")),
                (0, PhomWire.Draw, "{}"), (0, PhomWire.Discard, Code("Kd")), (1, PhomWire.Eat, "{}"), (1, PhomWire.Discard, Code("Ac")),
                (0, PhomWire.Draw, "{}"), (0, PhomWire.Discard, Code("5c")), (1, PhomWire.Draw, "{}"),
            })
            {
                step = Moved(step, seat, command, body);
                if (command == PhomWire.Eat)
                {
                    told.Add(Assert.Single(Frames(step, PhomWire.Eat).Select(frame => (long)frame["fP"]!["mX"]!).Distinct()));
                }
            }

            prices[game.GameId] = [.. told];
            var laid = Moved(step, 1, PhomWire.Lay, Codes("5s 6s 7s 9h 9d 9c Jd Qd Kd"));
            Assert.All(laid.Tell, narration => Assert.Equal(PhomWire.Lay, CommandOf(narration)));
            Assert.NotEmpty(laid.Tell);
            if (game == Game)
            {
                Assert.Null(laid.Finished);
                Assert.IsType<ClockRequest.Keep>(laid.Clock);
                continue;
            }

            // A win: nothing more is told, no clock runs, no seat may move; the settlement pays 1 + 2 + 2 of eats and 5 of a win, the
            // win alone raked (2% of 5,000).
            Assert.IsType<ClockRequest.None>(laid.Clock);
            Assert.Null(laid.MachineMoveFor);
            var end = laid.Finished!;
            Assert.Equal([new SeatResult(0, -10_000, 0), new SeatResult(1, 9_900, 100)], end.Seats);
            Assert.Equal((5_000L, 100L), (end.Collected, end.Rake));
            Assert.Equal(PhomClock.WinResultPhase, end.ResultPhase);
            Assert.Equal(new LastWinner(1002), end.Memory);
            var result = Result(end, [-10_000, 9_900]);
            Assert.Equal("""{"uid":"1002","pS":6,"lCs":[]}""", FrameAssert.Json(result["fP"]!));
            Assert.Equal([0L, 10L], result["ps"]!.AsArray().Select(row => (long)row!["fT"]!));
        }

        Assert.Equal([1_000L, 1_000L, 1_000L], prices[8]);
        Assert.Equal([1_000L, 2_000L, 2_000L], prices[2008]);
    }

    /// <summary>
    /// Three seats (Games.Phom.Tests.RisingEatsTests.ThreeSeats): B ate A's K♠ as its final card; C, in its laying turn, lays down to
    /// one card — all nine melded cards — or lays eight and sends K♣ onto B's kings. Either way the move is told, then the round ends,
    /// and B covers the win for the whole table: A pays B its final card (4,000), B pays C 5,000 for each other seat, A nothing for it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_win_by_a_lay_or_a_send_is_told_after_its_move_and_the_last_final_eater_covers_it(bool bySend)
    {
        var step = ThreeSeats("10h");
        step = Moved(step, 2, PhomWire.Draw);
        if (bySend)
        {
            step = Moved(step, 2, PhomWire.Lay, Codes("2s 2c 2d 5h 6h 7h 8h 9h"));
            Assert.Null(step.Finished);
            step = Moved(step, 2, PhomWire.Send, Codes("Kc"));
        }
        else
        {
            step = Moved(step, 2, PhomWire.Lay, Codes("2s 2c 2d 5h 6h 7h 8h 9h 10h"));
        }

        var move = bySend ? PhomWire.Send : PhomWire.Lay;
        Assert.All(step.Tell, narration => Assert.Equal(move, CommandOf(narration)));
        Assert.NotEmpty(step.Tell);
        Assert.IsType<ClockRequest.None>(step.Clock);
        var end = step.Finished!;
        Assert.Equal([new SeatResult(0, -4_000, 0), new SeatResult(1, -6_000, 0), new SeatResult(2, 9_800, 200)], end.Seats);
        Assert.Equal((10_000L, 200L), (end.Collected, end.Rake));
        Assert.Equal(PhomClock.WinResultPhase, end.ResultPhase);
        var result = Result(end, [-4_000, -6_000, 9_800]);
        Assert.Equal("""{"uid":"1003","pS":6,"lCs":[]}""", FrameAssert.Json(result["fP"]!));

        // fT: A nothing (0), B covers the table (12), C won covered (7) — never 13.
        Assert.Equal([0L, 12L, 7L], result["ps"]!.AsArray().Select(row => (long)row!["fT"]!));
        for (var seat = 0; seat < 3; seat++)
        {
            Refused(step, seat, PhomWire.Draw, "{}", PhomWords.BadDraw);
        }
    }

    /// <summary>
    /// The machine plays a seat's laying turn as a player may (docs/cong/SO-LUAT-NHOM-A.md §17.2, step 3): it never wins by a lay — a
    /// hand that wins is declared (C draws 10♥: a win, covered by B) — but its send down to one card wins as a player's would (C draws
    /// Q♦: it lays eight cards, sends K♣, and keeps Q♦). Both end the round inside the machine's turn: nothing follows them.
    /// </summary>
    [Theory]
    [InlineData("10h", RoundEnding.Win)]
    [InlineData("Qd", RoundEnding.SentWin)]
    public void When_the_clock_runs_out_in_the_laying_turn_the_machine_declares_or_wins_by_its_send(string lastCard, RoundEnding ending)
    {
        var step = ThreeSeats(lastCard);
        var token = Assert.IsType<ClockRequest.For>(step.Clock);
        Assert.Equal(2, token.Seat);

        var played = Assert.IsType<RoundStep.Moved>(step.Next.Elapsed(token.Token));
        Assert.Equal(2, played.MachineMoveFor);
        Assert.IsType<ClockRequest.None>(played.Clock);
        var end = played.Finished!;
        var commands = played.Tell.Select(CommandOf).Distinct().ToList();
        Assert.Equal(ending == RoundEnding.SentWin ? [PhomWire.Draw, PhomWire.Lay, PhomWire.Send] : [PhomWire.Draw], commands);
        Assert.Equal([new SeatResult(0, -4_000, 0), new SeatResult(1, -6_000, 0), new SeatResult(2, 9_800, 200)], end.Seats);
        var result = Result(end, [-4_000, -6_000, 9_800]);
        // A sent win's melds are on the table already; a declared win lays its melds in the result.
        var laid = result["fP"]!["lCs"]!.AsArray().SelectMany(meld => meld!["cs"]!.AsArray().Select(code => (int)(long)code!)).Order();
        Assert.Equal(ending == RoundEnding.SentWin ? [] : S("2s 2c 2d 5h 6h 7h 8h 9h 10h").Select(card => card.Code), laid);
        Assert.Equal([0L, 12L, 7L], result["ps"]!.AsArray().Select(row => (long)row!["fT"]!));
    }

    /// <summary>
    /// The three seats of <see cref="A_win_by_a_lay_or_a_send_is_told_after_its_move_and_the_last_final_eater_covers_it"/> through the
    /// host round at 1,000 and 2% rake, until C is to draw <paramref name="lastCard"/> in its laying turn.
    /// </summary>
    private static RoundStep.Moved ThreeSeats(string lastCard)
    {
        var deal = DealOf(
            0,
            [(0, "Ks 4c 7d 10s 2h 5c 8d Jh Ah 6s"), (1, "Kd Kh 3h 3d 8c 9d 4s Jc Ac"), (2, "2s 2c 2d 5h 6h 7h 8h 9h Kc")],
            $"As 3s 5s 8s 6c 7c 9c 4d Js {lastCard}");
        var step = Assert.IsType<RoundStep.Moved>(Rising.Round(new DealRequest(ThreePlayers, 1_000, Memory: null), deal).Begin());
        step = Moved(step, 0, PhomWire.Discard, Code("10s"));
        var seat = 1;
        foreach (var card in new[] { "As", "3s", "5s", "8s", "6c", "7c", "9c", "4d" })
        {
            step = Moved(Moved(step, seat, PhomWire.Draw), seat, PhomWire.Discard, Code(card));
            seat = (seat + 1) % 3;
        }

        step = Moved(Moved(step, 0, PhomWire.Draw), 0, PhomWire.Discard, Code("Ks"));
        var eaten = Moved(step, 1, PhomWire.Eat);
        Assert.Contains(Frames(eaten, PhomWire.Eat), frame => (long)frame["fP"]!["mX"]! == 4_000 && (bool)frame["ic"]!);
        step = Moved(Moved(eaten, 1, PhomWire.Lay, """{"cs":[]}"""), 1, PhomWire.Discard, Code("Ac"));
        Assert.Equal(2, Assert.IsType<ClockRequest.For>(step.Clock).Seat);
        return step;
    }

    // The frames of one command a step tells, every narration's body.
    private static IEnumerable<JsonObject> Frames(RoundStep.Moved step, long command) =>
        step.Tell.Where(narration => CommandOf(narration) == command).Select(narration => (JsonObject)WireOf(narration)[1]!);

    private static long CommandOf(Narration narration) => (long)WireOf(narration)[1]!["cmd"]!;

    private static JsonArray WireOf(Narration narration) => narration switch
    {
        Narration.Public told => told.Frame.ToWire(),
        Narration.Private told => told.Frame.ToWire(),
        Narration.AllExcept told => told.Frame.ToWire(),
        _ => throw new Xunit.Sdk.XunitException("Phỏm says nothing to the seats not dealt in alone."),
    };

    // The 855 of a finished round, with the balances the store would have written: a million for each seat, moved by its net.
    private static JsonObject Result(RoundEnd end, long[] nets) =>
        (JsonObject)end.Result.Tell([.. nets.Select((net, seat) => new SeatPayout(seat, net, 1_000_000 + net))]).ToWire()[1]!;

    private static string Code(string card) => $$"""{"cs":{{C(card).Code}}}""";

    private static string Codes(string cards) => $$"""{"cs":[{{string.Join(',', S(cards).Select(card => card.Code))}}]}""";
}
