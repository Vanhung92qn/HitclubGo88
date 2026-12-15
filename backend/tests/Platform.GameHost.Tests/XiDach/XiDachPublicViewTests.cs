using Games.XiDach;
using Platform.GameHost.Games.XiDach;
using Platform.GameHost.Games.XiDach.HoangGia;
using Platform.Infrastructure.Games.XiDach;
using Platform.Protocol.XiDach.HoangGia;

namespace Platform.GameHost.Tests.XiDach;

/// <summary>
/// What a seat of a public table sees (docs/THIET-KE-XI-HOANG-GIA.md §8): another player's cards — and what a bet on them says — only once that
/// hand is turned over. Two tables alike but for another player's cards give the same bytes, frame for frame, until then.
/// </summary>
public sealed class XiDachPublicViewTests
{
    private const long Me = 504;
    private const long Other = 777;
    private static readonly DateTimeOffset T0 = new(2026, 11, 6, 10, 0, 0, TimeSpan.Zero);
    private static readonly XiDachHoangGiaViewer Viewer = new(Me, "an", "avatar_03", 990_000, AutoDraw: false, 16);
    private static readonly IReadOnlyDictionary<long, long> Wallets = new Dictionary<long, long> { [Me] = 990_000, [Other] = 480_000 };

    /// <summary>
    /// Me 9♥ 7♦ (16) with a cross bet of 1,000 on the other; the other's two cards are the scene's, both hands stood; the dealer 9♠ 6♦ (15) checks
    /// nobody alone, draws a 2♣ (17) and turns everyone over at "xét hết".
    /// </summary>
    private sealed class Scene
    {
        public Scene(string first, string second)
        {
            var opens = T0;
            var betting = opens + XiDachTimings.HoangGia.Start(solo: false);
            var closes = betting + XiDachTimings.HoangGia.Betting;
            DealtAt = closes + XiDachTimings.HoangGia.EndBetting(solo: false);
            DrawAt = DealtAt + XiDachTimings.HoangGia.Deal(3, solo: false);
            HostAt = DrawAt + XiDachTimings.HoangGia.DrawEarliestEnd;
            IReadOnlyList<Card> dealer = [Card.Parse("9B"), Card.Parse("6R")];
            IReadOnlyList<XiDachHandRow> hands =
            [
                new(new HandKey(Me, 0), [Card.Parse("9C"), Card.Parse("7R")], true, false, null),
                new(new HandKey(Other, 0), [Card.Parse(first), Card.Parse(second)], true, false, null),
            ];
            var draws = new Queue<Card>([Card.Parse("2H")]);
            var plan = DealerPlan.Make(dealer, XiDachRoundRow.PlannedHands(hands), _ => draws.Dequeue());
            ResultAt = HostAt + XiDachTimings.HoangGia.Host(plan, solo: false);
            var finishAt = ResultAt + XiDachTimings.HoangGia.Result;
            var endAt = finishAt + XiDachTimings.HoangGia.Finish(solo: false, doubleLoss: false);
            Read = new XiDachTableRead(
                T0,
                new XiDachTableRow(2, 422, XiDachTableKind.Public, null, 1_000, 2_000, 200_000, 1_000, 20_000, 5, false, 9),
                [new XiDachSeatRow(Me, T0, T0, 0), new XiDachSeatRow(Other, T0, T0, 0)],
                new XiDachRoundRow(
                    21, 2, 321, XiDachRoundStatus.Dealer, false, 1_000, 200_000, 1_000, 20_000,
                    opens, betting, closes, DealtAt, DrawAt, DrawAt + XiDachTimings.HoangGia.Draw - XiDachTimings.HoangGia.AutoDrawLead, HostAt, ResultAt, finishAt, endAt,
                    endAt + XiDachTimings.HoangGia.End, null, null, plan.DealerCards, false,
                    [.. hands.Select(hand => hand with { DealerCount = plan.CheckedAt[hand.Key] })],
                    [
                        new(Me, 0, BetGate.Main, null, 5_000),
                        new(Me, 0, BetGate.Cross, Other, 1_000),
                        new(Other, 0, BetGate.Main, null, 8_000),
                    ],
                    [new(Me, 6_000, null, null, null), new(Other, 8_000, null, null, null)]),
                new Dictionary<long, string> { [Me] = "an", [Other] = "binh" });
        }

        public DateTimeOffset DealtAt { get; }

        public DateTimeOffset DrawAt { get; }

        public DateTimeOffset HostAt { get; }

        public DateTimeOffset ResultAt { get; }

        public XiDachTableRead Read { get; }
    }

    private static string Frame(Scene scene, DateTimeOffset at) =>
        XiDachHoangGiaFrames.PublicState(XiDachHoangGiaPublicView.Build(scene.Read, Viewer, Wallets, at), null).ToJsonString();

    [Fact]
    public void Another_players_cards_and_the_cross_bet_on_them_show_only_when_its_hand_turns_over()
    {
        // A pair of eights or 8♦ 7♠: the same two cards to everyone else until "xét hết".
        var pair = new Scene("8R", "8H");
        var no = new Scene("8R", "7B");
        var moments = 0;
        for (var at = pair.DealtAt.AddMilliseconds(-1); at < pair.ResultAt; at = at.AddMilliseconds(250))
        {
            Assert.Equal(Frame(no, at), Frame(pair, at));
            moments++;
        }

        Assert.True(moments > 60);

        var before = XiDachHoangGiaPublicView.Build(pair.Read, Viewer, Wallets, pair.ResultAt.AddMilliseconds(-1));
        var other = before.Others.Single(line => line.ExternalId == "777");
        Assert.Equal((2, 0, true, false), (other.Hand.NumOfCards, other.Hand.Codes.Count, other.Hand.IsStand, other.Hand.IsShowCards));
        Assert.Equal(("0", "STAND", (string?)null), (other.Hand.Score, other.Hand.Strength, other.Hand.WinLose));
        Assert.Empty(before.MyCrossResults);

        // Its own cards it sees from phase 7, and the dealer's from its reveal on.
        Assert.Equal(["9C", "7R"], before.Me.Hand.Codes);
        Assert.Equal(3, before.Others.Single(line => line.ExternalId == XiDachHoangGiaWire.DealerId).Hand.Codes.Count);

        var after = XiDachHoangGiaPublicView.Build(pair.Read, Viewer, Wallets, pair.ResultAt);
        Assert.Equal(["8R", "8H"], after.Others.Single(line => line.ExternalId == "777").Hand.Codes);
        Assert.Equal([new XiDachHoangGiaCrossResult("777", XiDachHoangGiaPublicView.PlayerPairGate, true, 15_000)], after.MyCrossResults);
        Assert.NotEqual(Frame(no, pair.ResultAt), Frame(pair, pair.ResultAt));
    }

    /// <summary>
    /// The draw phase of a round like the scene's, the dealer's turn not laid: me 9♥ 7♦ still deciding, the other's three cards the test's, stood or not.
    /// </summary>
    private static XiDachTableRead Drawing(string first, string second, string third, bool stood)
    {
        var opens = T0;
        var betting = opens + XiDachTimings.HoangGia.Start(solo: false);
        var closes = betting + XiDachTimings.HoangGia.Betting;
        var dealtAt = closes + XiDachTimings.HoangGia.EndBetting(solo: false);
        var drawAt = dealtAt + XiDachTimings.HoangGia.Deal(2, solo: false);
        var hostAt = drawAt + XiDachTimings.HoangGia.Draw;
        IReadOnlyList<XiDachHandRow> hands =
        [
            new(new HandKey(Me, 0), [Card.Parse("9C"), Card.Parse("7R")], false, false, null),
            new(new HandKey(Other, 0), [Card.Parse(first), Card.Parse(second), Card.Parse(third)], stood, false, null),
        ];
        return new XiDachTableRead(
            T0,
            new XiDachTableRow(2, 422, XiDachTableKind.Public, null, 1_000, 2_000, 200_000, 1_000, 20_000, 5, false, 9),
            [new XiDachSeatRow(Me, T0, T0, 0), new XiDachSeatRow(Other, T0, T0, 0)],
            new XiDachRoundRow(
                21, 2, 321, XiDachRoundStatus.Drawing, false, 1_000, 200_000, 1_000, 20_000,
                opens, betting, closes, dealtAt, drawAt, hostAt - XiDachTimings.HoangGia.AutoDrawLead, hostAt, null, null, null,
                null, null, null, [Card.Parse("9B"), Card.Parse("6R")], false,
                hands,
                [new(Me, 0, BetGate.Main, null, 5_000), new(Other, 0, BetGate.Main, null, 8_000)],
                [new(Me, 5_000, null, null, null), new(Other, 8_000, null, null, null)]),
            new Dictionary<long, string> { [Me] = "an", [Other] = "binh" });
    }

    /// <summary>
    /// 🔴 A hand that stopped by itself — quắc, 21, five cards — looks to everyone else like one still deciding until the draw phase is over: the table
    /// sees its player's "Dằn", never what its cards did (§8; review 2026-11-06, M2).
    /// </summary>
    [Fact]
    public void Another_players_hand_that_stopped_by_itself_looks_like_one_still_deciding_until_the_draw_phase_is_over()
    {
        // K♥ Q♦ 5♣ (25: quắc, it can draw no more) or 2♥ 3♦ 5♣ (10: still deciding), both drawn to three cards.
        var busted = Drawing("KC", "QR", "5H", stood: false);
        var open = Drawing("2C", "3R", "5H", stood: false);
        var drawAt = busted.Round!.DrawAt!.Value;
        var hostAt = busted.Round.HostAt!.Value;
        var moments = 0;
        for (var at = drawAt; at < hostAt; at = at.AddMilliseconds(250))
        {
            Assert.Equal(
                XiDachHoangGiaFrames.PublicState(XiDachHoangGiaPublicView.Build(open, Viewer, Wallets, at), null).ToJsonString(),
                XiDachHoangGiaFrames.PublicState(XiDachHoangGiaPublicView.Build(busted, Viewer, Wallets, at), null).ToJsonString());
            moments++;
        }

        Assert.True(moments > 60);
        var line = XiDachHoangGiaPublicView.Build(busted, Viewer, Wallets, drawAt).Others.Single(l => l.ExternalId == "777");
        Assert.Equal((3, false, (string?)null), (line.Hand.NumOfCards, line.Hand.IsStand, line.Hand.Strength));

        // Its player's own "Dằn" is the table's to see; and once the draw phase is over, every hand shows it.
        var stood = XiDachHoangGiaPublicView.Build(Drawing("2C", "3R", "5H", stood: true), Viewer, Wallets, drawAt).Others.Single(l => l.ExternalId == "777");
        Assert.Equal((true, "STAND"), (stood.Hand.IsStand, stood.Hand.Strength));
        var over = XiDachHoangGiaPublicView.Build(busted, Viewer, Wallets, hostAt).Others.Single(l => l.ExternalId == "777");
        Assert.Equal((true, "STAND", 0), (over.Hand.IsStand, over.Hand.Strength, over.Hand.Codes.Count));
    }

    [Fact]
    public void Its_own_cards_come_in_the_first_frame_of_phase_7_and_never_before()
    {
        var scene = new Scene("8R", "7B");
        Assert.Empty(XiDachHoangGiaPublicView.Build(scene.Read, Viewer, Wallets, scene.DealtAt).Me.Hand.Codes);
        Assert.Equal(2, XiDachHoangGiaPublicView.Build(scene.Read, Viewer, Wallets, scene.DealtAt).Me.Hand.NumOfCards);
        Assert.Equal(["9C", "7R"], XiDachHoangGiaPublicView.Build(scene.Read, Viewer, Wallets, scene.DrawAt).Me.Hand.Codes);
    }

    private const long Guest = 888;

    /// <summary>
    /// A table with a guest (docs/THIET-KE-XI-HOANG-GIA.md §19): me alone seated, the guest seated after me with a shown wallet of 5,000,000 and a
    /// bet of 3,000 that shows 4 s into the betting. Taking bets (no hands), or — <paramref name="guestCards"/> given — at the dealer's turn: me
    /// 9♥ 7♦ with a cross bet of 1,000 on the guest, the guest's two cards the test's, the dealer 9♠ 6♦ drawing a 2♣ and checking both at once.
    /// </summary>
    private static XiDachTableRead WithGuest(string[]? guestCards)
    {
        var opens = T0;
        var betting = opens + XiDachTimings.HoangGia.Start(solo: false);
        var closes = betting + XiDachTimings.HoangGia.Betting;
        var dealtAt = closes + XiDachTimings.HoangGia.EndBetting(solo: false);
        var drawAt = dealtAt + XiDachTimings.HoangGia.Deal(3, solo: false);
        var hostAt = drawAt + XiDachTimings.HoangGia.DrawEarliestEnd;
        IReadOnlyList<XiDachBetTotal> bets = [new(Me, 0, BetGate.Main, null, 5_000), new(Me, 0, BetGate.Cross, Guest, 1_000)];
        XiDachRoundRow round;
        if (guestCards is null)
        {
            round = new XiDachRoundRow(
                21, 2, 321, XiDachRoundStatus.Betting, false, 1_000, 200_000, 1_000, 20_000,
                opens, betting, closes, null, null, null, null, null, null, null, null, null, null, [], false, [], bets, [new(Me, 6_000, null, null, null)]);
        }
        else
        {
            IReadOnlyList<Card> dealer = [Card.Parse("9B"), Card.Parse("6R")];
            IReadOnlyList<XiDachHandRow> hands =
            [
                new(new HandKey(Me, 0), [Card.Parse("9C"), Card.Parse("7R")], true, false, null),
                new(new HandKey(Guest, 0), [.. guestCards.Select(Card.Parse)], true, false, null),
            ];
            var draws = new Queue<Card>([Card.Parse("2H")]);
            var plan = DealerPlan.Make(dealer, XiDachRoundRow.PlannedHands(hands), _ => draws.Dequeue());
            var resultAt = hostAt + XiDachTimings.HoangGia.Host(plan, solo: false);
            var finishAt = resultAt + XiDachTimings.HoangGia.Result;
            var endAt = finishAt + XiDachTimings.HoangGia.Finish(solo: false, doubleLoss: false);
            round = new XiDachRoundRow(
                21, 2, 321, XiDachRoundStatus.Dealer, false, 1_000, 200_000, 1_000, 20_000,
                opens, betting, closes, dealtAt, drawAt, drawAt + XiDachTimings.HoangGia.Draw - XiDachTimings.HoangGia.AutoDrawLead, hostAt, resultAt, finishAt, endAt,
                endAt + XiDachTimings.HoangGia.End, null, null, plan.DealerCards, false,
                [.. hands.Select(hand => hand with { DealerCount = plan.CheckedAt[hand.Key] })], bets, [new(Me, 6_000, null, null, null)]);
        }

        return new XiDachTableRead(
            T0,
            new XiDachTableRow(2, 422, XiDachTableKind.Public, null, 1_000, 2_000, 200_000, 1_000, 20_000, 5, false, 9),
            [new XiDachSeatRow(Me, T0, T0, 0)],
            round with { GuestBets = [new XiDachGuestBet(Guest, 3_000, betting + TimeSpan.FromSeconds(4))] },
            new Dictionary<long, string> { [Me] = "an", [Guest] = "thanhtung" })
        {
            Guests = [new XiDachGuestRow(Guest, T0.AddSeconds(1), 5_000_000)],
        };
    }

    [Fact]
    public void A_guest_sits_among_the_players_and_its_bet_shows_at_its_moment_with_its_wallet_less_it()
    {
        var read = WithGuest(null);
        var betting = read.Round!.BettingAt;

        var early = XiDachHoangGiaPublicView.Build(read, Viewer, Wallets, betting.AddSeconds(1));
        var guest = early.Others.Single(line => line.ExternalId == "888");
        Assert.Equal(("thanhtung", false, (long?)0, 5_000_000L), (guest.DisplayName, guest.IsReady, guest.BetAmount, guest.DisplayMoney));
        Assert.Empty(early.Crossable);

        var shown = XiDachHoangGiaPublicView.Build(read, Viewer, Wallets, betting.AddSeconds(5));
        guest = shown.Others.Single(line => line.ExternalId == "888");
        Assert.Equal((true, 3_000L, 4_997_000L), (guest.IsReady, guest.BetAmount!.Value, guest.DisplayMoney));
        Assert.Equal([new XiDachHoangGiaCross("888", XiDachHoangGiaPublicView.PlayerPairGate, 3_000)], shown.Crossable);
    }

    /// <summary>🔴 A guest's cards are another player's to everyone: hidden until its hand turns over, and so the cross bet on it.</summary>
    [Fact]
    public void A_guests_cards_and_the_cross_bet_on_them_show_only_when_its_hand_turns_over()
    {
        var pair = WithGuest(["8R", "8H"]);
        var no = WithGuest(["8R", "7B"]);
        var resultAt = pair.Round!.ResultAt!.Value;
        var moments = 0;
        for (var at = pair.Round.DealtAt!.Value.AddMilliseconds(-1); at < resultAt; at = at.AddMilliseconds(250))
        {
            Assert.Equal(
                XiDachHoangGiaFrames.PublicState(XiDachHoangGiaPublicView.Build(no, Viewer, Wallets, at), null).ToJsonString(),
                XiDachHoangGiaFrames.PublicState(XiDachHoangGiaPublicView.Build(pair, Viewer, Wallets, at), null).ToJsonString());
            moments++;
        }

        Assert.True(moments > 60);
        var after = XiDachHoangGiaPublicView.Build(pair, Viewer, Wallets, resultAt);
        Assert.Equal(["8R", "8H"], after.Others.Single(line => line.ExternalId == "888").Hand.Codes);
        Assert.Equal([new XiDachHoangGiaCrossResult("888", XiDachHoangGiaPublicView.PlayerPairGate, true, 15_000)], after.MyCrossResults);
    }

    [Fact]
    public void A_line_shows_the_players_stake_and_wallet_and_the_dealers_none()
    {
        var scene = new Scene("8R", "7B");
        var state = XiDachHoangGiaPublicView.Build(scene.Read, Viewer, Wallets, scene.DrawAt);
        Assert.Equal((5_000L, 990_000L, true), (state.Me.BetAmount!.Value, state.Me.DisplayMoney, state.Me.IsReady));
        var other = state.Others[0];
        Assert.Equal(("777", "binh", 8_000L, 480_000L), (other.ExternalId, other.DisplayName, other.BetAmount!.Value, other.DisplayMoney));
        Assert.Null(state.Others[^1].BetAmount);
        Assert.Equal([new XiDachHoangGiaCross("777", XiDachHoangGiaPublicView.PlayerPairGate, 1_000)], state.MyCrosses);
    }
}
