using Games.XiDach;
using Platform.GameHost.Games.XiDach;
using Platform.GameHost.Games.XiDach.HoangGia;
using Platform.Infrastructure.Games.XiDach;
using Platform.Protocol.XiDach.HoangGia;

namespace Platform.GameHost.Tests.XiDach;

/// <summary>
/// What a solo table's player sees, moment by moment (docs/THIET-KE-XI-HOANG-GIA.md §7.5, §8): the phases from the round's times, its own
/// cards from the deal and turned over in phase 7, the dealer's cards face down until their step, the dealer's pair only once turned over.
/// The rounds are built by the pure rules, so their plan replays as the store's would.
/// </summary>
public sealed class XiDachSoloViewTests
{
    private const long Owner = 504;
    private static readonly DateTimeOffset T0 = new(2026, 11, 6, 10, 0, 0, TimeSpan.Zero);
    private static readonly XiDachHoangGiaViewer Viewer = new(Owner, "an", "avatar_03", 990_000, AutoDraw: true, 16);

    /// <summary>
    /// The player's two hands: middle 2♥ 3♦ (it draws a 4♠, "chống non" a 7♣: 16) and left 10♠ 9♦ (19), 10,000 each; a dealer pair bet of
    /// 1,000 on the middle hand and a pair bet of 1,000 on the left one. The dealer's cards and draws are the scene's.
    /// </summary>
    private sealed class Scene
    {
        public Scene(string first, string second, params string[] draws)
        {
            var opens = T0;
            var betting = opens + XiDachTimings.HoangGia.Start(solo: true);
            var closes = betting + XiDachTimings.HoangGia.Betting;
            DealtAt = closes + XiDachTimings.HoangGia.EndBetting(solo: true);
            DrawAt = DealtAt + XiDachTimings.HoangGia.Deal(3, solo: true);
            var hostBound = DrawAt + XiDachTimings.HoangGia.SoloDrawMost(2);
            var middle = new HandKey(Owner, 0);
            var left = new HandKey(Owner, 1);
            IReadOnlyList<Card> dealer = [Card.Parse(first), Card.Parse(second)];
            IReadOnlyList<XiDachBetTotal> bets =
            [
                new(Owner, 0, BetGate.Main, null, 10_000),
                new(Owner, 0, BetGate.DealerPair, null, 1_000),
                new(Owner, 1, BetGate.Main, null, 10_000),
                new(Owner, 1, BetGate.PlayerPair, null, 1_000),
            ];
            IReadOnlyList<XiDachPosition> positions = [new(Owner, 22_000, null, null, null)];

            // A natural on either side is fixed against the dealer's two cards at the deal, as the store writes it.
            var dealerNatural = Hand.Of(dealer).IsNatural;
            int? Fixed(IReadOnlyList<Card> cards) => dealerNatural || Hand.Of(cards).IsNatural ? 2 : null;

            Drawing = Read(new XiDachRoundRow(
                11, 9, 123, XiDachRoundStatus.Drawing, true, 1_000, 200_000_000, 1_000, 20_000_000,
                opens, betting, closes, DealtAt, DrawAt, hostBound, hostBound, null, null, null, null,
                0, DrawAt + XiDachTimings.HoangGia.SoloTurn, dealer, false,
                [new(middle, Cards("2C", "3R"), false, false, Fixed(Cards("2C", "3R"))), new(left, Cards("MB", "9R"), false, false, Fixed(Cards("MB", "9R")))],
                bets, positions));
            if (dealerNatural)
            {
                // The round has no dealer's turn: the tests of a natural look at it while it draws.
                HostAt = RevealAt = DrawAt;
                Planned = Settled = Drawing;
                return;
            }

            // The middle hand drew and was drawn for; the left one stood. The dealer plays by its plan from here.
            IReadOnlyList<XiDachHandRow> done =
            [
                new(middle, Cards("2C", "3R", "4B", "7H"), true, true, null),
                new(left, Cards("MB", "9R"), true, false, null),
            ];
            var drawn = new Queue<Card>(draws.Select(Card.Parse));
            var plan = DealerPlan.Make(dealer, XiDachRoundRow.PlannedHands(done), _ => drawn.Dequeue());
            HostAt = DrawAt + TimeSpan.FromSeconds(30);
            var resultAt = HostAt + XiDachTimings.HoangGia.Host(plan, solo: true);
            var finishAt = resultAt + XiDachTimings.HoangGia.Result;
            var endAt = finishAt + XiDachTimings.HoangGia.Finish(solo: true, doubleLoss: false);
            RevealAt = HostAt + XiDachTimings.HoangGia.HostLead(solo: true);
            Planned = Read(new XiDachRoundRow(
                11, 9, 123, XiDachRoundStatus.Dealer, true, 1_000, 200_000_000, 1_000, 20_000_000,
                opens, betting, closes, DealtAt, DrawAt, hostBound, HostAt, resultAt, finishAt, endAt, endAt + XiDachTimings.HoangGia.End,
                null, null, plan.DealerCards, false,
                [.. done.Select(hand => hand with { DealerCount = plan.CheckedAt[hand.Key] })],
                bets, positions));
            Settled = Read(Planned.Round! with { Status = XiDachRoundStatus.Settled, Positions = [new(Owner, 22_000, 0, 0, 0)] });
        }

        public DateTimeOffset DealtAt { get; }

        public DateTimeOffset DrawAt { get; }

        public DateTimeOffset HostAt { get; }

        public DateTimeOffset RevealAt { get; }

        public XiDachTableRead Drawing { get; }

        public XiDachTableRead Planned { get; }

        public XiDachTableRead Settled { get; }

        private static XiDachTableRead Read(XiDachRoundRow round) => new(
            T0,
            new XiDachTableRow(9, 422, XiDachTableKind.Solo, Owner, 1_000, 2_000, 200_000_000, 1_000, 20_000_000, 1, false, 5),
            [new XiDachSeatRow(Owner, T0, T0, 0)],
            round);
    }

    private static IReadOnlyList<Card> Cards(params string[] codes) => [.. codes.Select(Card.Parse)];

    private static string Frame(XiDachTableRead read, DateTimeOffset now) => XiDachHoangGiaFrames.SoloState(XiDachHoangGiaSoloView.Build(read, Viewer, now), null).ToJsonString();

    [Fact]
    public void The_phases_follow_the_rounds_times()
    {
        // 9♥ 7♥ (16): the dealer checks the middle hand alone, draws a 5♥ (21) and checks the left one with the rest.
        var scene = new Scene("9H", "7C", "5C");
        var round = scene.Planned.Round!;
        int Phase(XiDachTableRead read, DateTimeOffset at) => XiDachHoangGiaSoloView.Build(read, Viewer, at).Phase;

        Assert.Equal(XiDachHoangGiaWire.PhaseEndBetting, Phase(scene.Drawing, scene.DealtAt.AddMilliseconds(-1)));
        Assert.Equal(XiDachHoangGiaWire.PhaseDeal, Phase(scene.Drawing, scene.DealtAt));
        Assert.Equal(XiDachHoangGiaWire.PhaseDraw, Phase(scene.Drawing, scene.DrawAt));
        Assert.Equal(XiDachHoangGiaWire.PhaseDraw, Phase(scene.Drawing, scene.DrawAt.AddMinutes(5)));
        Assert.Equal(XiDachHoangGiaWire.PhaseHost, Phase(scene.Planned, scene.HostAt));
        Assert.Equal(XiDachHoangGiaWire.PhaseResult, Phase(scene.Planned, round.ResultAt!.Value));
        Assert.Equal(XiDachHoangGiaWire.PhaseResult, Phase(scene.Planned, round.FinishAt!.Value.AddMinutes(1)));
        Assert.Equal(XiDachHoangGiaWire.PhaseFinish, Phase(scene.Settled, round.FinishAt!.Value));
        Assert.Equal(XiDachHoangGiaWire.PhaseEnd, Phase(scene.Settled, round.EndAt!.Value));

        var host = XiDachHoangGiaSoloView.Build(scene.Planned, Viewer, scene.HostAt);
        Assert.Equal((XiDachHoangGiaSoloView.Milliseconds(scene.HostAt), XiDachHoangGiaSoloView.Milliseconds(round.ResultAt!.Value)), (host.PhaseStarts, host.PhaseEnds));
    }

    [Fact]
    public void Its_own_cards_come_with_the_deal_face_down_and_turn_over_in_phase_7()
    {
        var scene = new Scene("9H", "7C", "5C");

        var dealing = XiDachHoangGiaSoloView.Build(scene.Drawing, Viewer, scene.DealtAt);
        Assert.Equal(["2C", "3R"], dealing.Hands[0].Hand.Codes);
        Assert.False(dealing.Hands[0].Hand.IsShowCards);
        Assert.Equal("0", dealing.Hands[0].Hand.Score);
        Assert.Empty(dealing.SideResults);

        var drawing = XiDachHoangGiaSoloView.Build(scene.Drawing, Viewer, scene.DrawAt);
        Assert.True(drawing.Hands[0].Hand.IsShowCards);
        Assert.Equal("5", drawing.Hands[0].Hand.Score);
        Assert.Equal((0, XiDachHoangGiaSoloView.Milliseconds(scene.DrawAt), XiDachHoangGiaSoloView.Milliseconds(scene.DrawAt + XiDachTimings.HoangGia.SoloTurn)), drawing.Turn);
        Assert.Contains(XiDachHoangGiaWire.MayDraw, drawing.Actions);

        // Its own pair bet's result shows with its own cards (10♠ 9♦ is no pair); the dealer's pair waits for the dealer.
        Assert.Equal([new XiDachHoangGiaSoloSideResult(1, XiDachHoangGiaSoloView.PlayerPairGate, false, 1_000)], drawing.SideResults);
    }

    [Fact]
    public void Nothing_of_the_dealers_cards_shows_before_the_dealer_plays()
    {
        // The same player, two dealers: a pair of nines (18, no draw) and 9♥ 7♥ who draws a 5♥. Frames before phase 8 are the same bytes.
        var pair = new Scene("9H", "9C");
        var seven = new Scene("9H", "7C", "5C");
        var moments = new List<DateTimeOffset>();
        for (var at = pair.DealtAt.AddMilliseconds(-1); at < pair.HostAt; at = at.AddMilliseconds(250))
        {
            moments.Add(at);
        }

        foreach (var at in moments)
        {
            Assert.Equal(Frame(seven.Drawing, at), Frame(pair.Drawing, at));
            Assert.Equal(Frame(seven.Planned, at), Frame(pair.Planned, at));
        }

        Assert.True(moments.Count > 100);

        // Phase 8 is the dealer's: from its reveal on, the two tables differ — and the dealer's pair shows then, not before.
        Assert.NotEqual(Frame(seven.Planned, pair.RevealAt), Frame(pair.Planned, pair.RevealAt));
        var before = XiDachHoangGiaSoloView.Build(pair.Planned, Viewer, pair.RevealAt.AddMilliseconds(-1));
        Assert.DoesNotContain(before.SideResults, result => result.Gate == XiDachHoangGiaSoloView.DealerPairGate);
        Assert.Empty(before.Dealer!.Codes);
        Assert.Equal(2, before.Dealer.NumOfCards);
        var after = XiDachHoangGiaSoloView.Build(pair.Planned, Viewer, pair.RevealAt);
        Assert.Contains(new XiDachHoangGiaSoloSideResult(0, XiDachHoangGiaSoloView.DealerPairGate, true, 15_000), after.SideResults);
        Assert.Equal(["9H", "9C"], after.Dealer!.Codes);
    }

    [Fact]
    public void The_dealer_shows_a_card_a_step_and_each_hand_its_result_at_its_check()
    {
        var scene = new Scene("9H", "7C", "5C");
        var round = scene.Planned.Round!;
        var plan = round.Plan()!;
        var offsets = XiDachTimings.HoangGia.StepOffsets(plan, solo: true);
        var checkMiddle = scene.HostAt + offsets[1];
        var drawFive = scene.HostAt + offsets[2];

        var revealed = XiDachHoangGiaSoloView.Build(scene.Planned, Viewer, scene.RevealAt);
        Assert.Equal(["9H", "7C"], revealed.Dealer!.Codes);
        Assert.All(revealed.Hands, hand => Assert.Null(hand.Hand.WinLose));

        var middleChecked = XiDachHoangGiaSoloView.Build(scene.Planned, Viewer, checkMiddle);
        Assert.Equal([0], middleChecked.Checked);
        Assert.Equal(XiDachHoangGiaWire.Tie, middleChecked.Hands[0].Hand.WinLose);
        Assert.Null(middleChecked.Hands[1].Hand.WinLose);

        var drew = XiDachHoangGiaSoloView.Build(scene.Planned, Viewer, drawFive);
        Assert.Equal(["9H", "7C", "5C"], drew.Dealer!.Codes);
        Assert.Null(drew.Hands[1].Hand.WinLose);

        // "Xét hết" turns the left hand over as phase 9 begins: 19 against 21 loses its 10,000.
        var all = XiDachHoangGiaSoloView.Build(scene.Planned, Viewer, round.ResultAt!.Value);
        Assert.Equal(XiDachHoangGiaWire.Lose, all.Hands[1].Hand.WinLose);
        Assert.Equal(-10_000, all.Hands[1].Hand.WonAmount);

        var finished = XiDachHoangGiaSoloView.Build(scene.Settled, Viewer, round.FinishAt!.Value);
        Assert.Equal([(0, 10_000L)], finished.Winnings);
        Assert.Contains(XiDachHoangGiaWire.MayNextGame, finished.Actions);
    }

    [Fact]
    public void A_dealers_natural_shows_at_once_in_phase_7()
    {
        // A♠ K♥: the round ends at the deal — nobody draws, every hand loses as phase 7 begins.
        var scene = new Scene("AB", "KC");
        var at = XiDachHoangGiaSoloView.Build(scene.Drawing, Viewer, scene.DrawAt);
        Assert.Equal(["AB", "KC"], at.Dealer!.Codes);
        Assert.All(at.Hands, hand => Assert.Equal(XiDachHoangGiaWire.Lose, hand.Hand.WinLose));
        Assert.Null(XiDachHoangGiaSoloView.Build(scene.Drawing, Viewer, scene.DrawAt.AddMilliseconds(-1)).Dealer!.WinLose);
        Assert.Empty(XiDachHoangGiaSoloView.Build(scene.Drawing, Viewer, scene.DrawAt.AddMilliseconds(-1)).Dealer!.Codes);
    }
}
