using Games.XiDach;
using Platform.GameHost.Games.XiDach.AutoDrawTo21;
using Platform.Infrastructure.Games.XiDach;
using Platform.Protocol.XiDach.AutoDrawTo21;

namespace Platform.GameHost.Tests.XiDach;

/// <summary>
/// What a seat of an AutoDrawTo21 table sees (docs/cong/go88/HOP-DONG-XI-DACH.md L7, W9, W10): another player's cards, score, strength and result —
/// and what a bet on them says — only once that hand is turned over; its own cards from the deal. Two tables alike but for another player's
/// cards give the same player frame, byte for byte, until then. A guest's hand is another player's (docs/cong/THIET-KE-XI-DACH-DOI-B.md §12).
/// </summary>
public sealed class XiDachAutoDrawTo21ViewTests
{
    private const long Me = 504;
    private const long Other = 777;
    private const long Guest = 888;
    private static readonly DateTimeOffset T0 = new(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);
    private static readonly XiDachTimings Timings = XiDachVariants.AutoDrawTo21.Timings;
    private static readonly XiDachAutoDrawTo21Viewer Viewer = new(Me, "an", "Avatar3", 990_000, AutoDraw: true, 21);
    private static readonly IReadOnlyDictionary<long, long> Wallets = new Dictionary<long, long> { [Me] = 990_000, [Other] = 480_000 };

    /// <summary>
    /// Me 9♥ 7♦ (16) with a pair bet on the dealer's of 1,000 and a cross bet of 1,000 on the other; the other's two cards the scene's, both hands
    /// stood; the dealer 9♠ 6♦ (15) checks nobody alone, draws a 2♣ (17) and turns everyone over at "xét hết". Settled when asked.
    /// </summary>
    private sealed class Scene
    {
        public Scene(string first, string second, bool settled = false)
        {
            var opens = T0;
            var betting = opens + Timings.Start;
            var closes = betting + Timings.Betting;
            DealtAt = closes + Timings.EndBetting;
            DrawAt = DealtAt + Timings.Deal(3);
            HostAt = DrawAt + Timings.DrawEarliestEnd;
            IReadOnlyList<Card> dealer = [Card.Parse("9B"), Card.Parse("6R")];
            IReadOnlyList<XiDachHandRow> hands =
            [
                new(Me, [Card.Parse("9C"), Card.Parse("7R")], true, false, null),
                new(Other, [Card.Parse(first), Card.Parse(second)], true, false, null),
            ];
            var draws = new Queue<Card>([Card.Parse("2H")]);
            var plan = DealerPlan.Make(dealer, XiDachRoundRow.PlannedHands(hands), _ => draws.Dequeue());
            ResultAt = HostAt + Timings.Host(plan);
            FinishAt = ResultAt + Timings.Result;
            var endAt = FinishAt + Timings.Finish(doubleLoss: false);
            Round = new XiDachRoundRow(
                21, 9, 321, settled ? XiDachRoundStatus.Settled : XiDachRoundStatus.Dealer, 1_000, 200_000, 1_000, 20_000,
                opens, betting, closes, DealtAt, DrawAt, DrawAt + Timings.Draw - Timings.AutoDrawLead, HostAt, ResultAt, FinishAt, endAt,
                endAt + Timings.End, plan.DealerCards, false,
                [.. hands.Select(hand => hand with { DealerCount = plan.CheckedAt[hand.PlayerId] })],
                [
                    new(Me, BetGate.Main, null, 5_000),
                    new(Me, BetGate.DealerPair, null, 1_000),
                    new(Me, BetGate.Cross, Other, 1_000),
                    new(Other, BetGate.Main, null, 8_000),
                ],
                [new(Me, 7_000, null, null, null), new(Other, 8_000, null, null, null)]);
            Read = new XiDachTableRead(
                T0,
                new XiDachTableRow(9, XiDachVariants.AutoDrawTo21GameId, 1_000, 2_000, 200_000, 1_000, 20_000, 4, false, 9),
                [new XiDachSeatRow(Me, T0, T0, 0), new XiDachSeatRow(Other, T0, T0, 0)],
                Round,
                new Dictionary<long, string> { [Me] = "an", [Other] = "binh" });
        }

        public DateTimeOffset DealtAt { get; }

        public DateTimeOffset DrawAt { get; }

        public DateTimeOffset HostAt { get; }

        public DateTimeOffset ResultAt { get; }

        public DateTimeOffset FinishAt { get; }

        public XiDachRoundRow Round { get; }

        public XiDachTableRead Read { get; }
    }

    private static XiDachAutoDrawTo21PlayerState State(XiDachTableRead read, DateTimeOffset at) => XiDachAutoDrawTo21View.Build(read, Viewer, Wallets, at);

    private static string Frame(Scene scene, DateTimeOffset at) => XiDachAutoDrawTo21Frames.Player(State(scene.Read, at), 0).ToJsonString();

    private static XiDachAutoDrawTo21Line LineOf(XiDachAutoDrawTo21PlayerState state, long player) =>
        state.Lines.Single(line => line.ExternalId == player.ToString(System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>The face beside another player's name is the one it picked, else its id's (777 is frame 57 of the sixty).</summary>
    [Fact]
    public void Another_player_sits_with_the_face_it_picked()
    {
        var scene = new Scene("8R", "8H");
        Assert.Equal("Avatar57", LineOf(State(scene.Read, scene.DealtAt), Other).Avatar);

        var picked = scene.Read with { Avatars = new Dictionary<long, short> { [Other] = 37, [Me] = 9 } };
        var state = State(picked, scene.DealtAt);
        Assert.Equal(("Avatar36", Viewer.Avatar), (LineOf(state, Other).Avatar, LineOf(state, Me).Avatar));
    }

    /// <summary>🔴 The other's cards, score, strength and result — and the cross bet's result on them — in no frame before its hand turns over.</summary>
    [Fact]
    public void Another_players_cards_and_the_cross_bet_on_them_show_only_when_its_hand_turns_over()
    {
        // A pair of eights or 8♦ 7♠: the same frame to everyone else until "xét hết".
        var pair = new Scene("8R", "8H");
        var no = new Scene("8R", "7B");
        var moments = 0;
        for (var at = pair.DealtAt.AddMilliseconds(-1); at < pair.ResultAt; at = at.AddMilliseconds(250))
        {
            Assert.Equal(Frame(no, at), Frame(pair, at));
            moments++;
        }

        Assert.True(moments > 30);

        var before = State(pair.Read, pair.ResultAt.AddMilliseconds(-1));
        var other = LineOf(before, Other);
        Assert.Equal((2, 0, true, false), (other.Hand.NumOfCards, other.Hand.Codes.Count, other.Hand.IsStand, other.Hand.IsShowCards));
        Assert.Equal((string.Empty, "STAND", (string?)null), (other.Hand.Score, other.Hand.Strength, other.Hand.WinLose));

        // 🔴 Cut to 14 fields: an empty winLose would read as a tie (PVM:375-404, W10).
        Assert.Equal(XiDachAutoDrawTo21Line.FieldsBeforeResult, other.ToWire().Split(':').Length);
        Assert.Empty(before.MyCrossResults);

        var after = State(pair.Read, pair.ResultAt);
        Assert.Equal(["8R", "8H"], LineOf(after, Other).Hand.Codes);
        Assert.Equal(XiDachAutoDrawTo21Line.Fields, LineOf(after, Other).ToWire().Split(':').Length);
        Assert.Equal([new XiDachAutoDrawTo21CrossResult("777", XiDachAutoDrawTo21Wire.PlayerPairGate, true, 15_000)], after.MyCrossResults);
        Assert.NotEqual(Frame(no, pair.ResultAt), Frame(pair, pair.ResultAt));
    }

    /// <summary>
    /// Its own cards from the first frame of the deal — the client counts them as it deals (GAME:192-230, W9) — with their score; never before.
    /// The dealer's two cards are dealt face down: their count, no code, until its reveal.
    /// </summary>
    [Fact]
    public void Its_own_cards_come_with_the_deal_and_the_dealers_only_with_its_reveal()
    {
        var scene = new Scene("8R", "7B");
        var betting = State(scene.Read, scene.DealtAt.AddMilliseconds(-1));
        Assert.Equal((0, 0), (betting.Me.Hand.NumOfCards, betting.Me.Hand.Codes.Count));

        var dealt = State(scene.Read, scene.DealtAt);
        Assert.Equal(XiDachAutoDrawTo21Wire.PhaseDeal, dealt.Phase);
        Assert.Equal(["9C", "7R"], dealt.Me.Hand.Codes);
        Assert.Equal("16", dealt.Me.Hand.Score);
        Assert.Equal(dealt.Me, dealt.Lines[0]);
        var dealer = dealt.Lines[^1];
        Assert.Equal((XiDachAutoDrawTo21Wire.DealerId, true, true, 2, 0, string.Empty), (dealer.ExternalId, dealer.IsHost, dealer.IsReady, dealer.Hand.NumOfCards, dealer.Hand.Codes.Count, dealer.Hand.Score));

        // The dealer's own pair bet's result only with its cards: none while they are face down.
        Assert.Empty(State(scene.Read, scene.HostAt).MySideResults);
    }

    /// <summary>
    /// 🔴 A hand that stopped by itself — quắc, 21, five cards — looks to everyone else like one still deciding until the draw phase is over: the
    /// table sees its player's "Dằn", never what its cards did.
    /// </summary>
    [Fact]
    public void Another_players_hand_that_stopped_by_itself_looks_like_one_still_deciding_until_the_draws_are_over()
    {
        var busted = Drawing("KC", "QR", "5H", stood: false);
        var open = Drawing("2C", "3R", "5H", stood: false);
        var drawAt = busted.Round!.DrawAt!.Value;
        var hostAt = busted.Round.HostAt!.Value;
        var moments = 0;
        for (var at = drawAt; at < hostAt; at = at.AddMilliseconds(250))
        {
            Assert.Equal(
                XiDachAutoDrawTo21Frames.Player(State(open, at), 0).ToJsonString(),
                XiDachAutoDrawTo21Frames.Player(State(busted, at), 0).ToJsonString());
            moments++;
        }

        Assert.True(moments > 40);
        var line = LineOf(State(busted, drawAt), Other);
        Assert.Equal((3, false, (string?)null, string.Empty), (line.Hand.NumOfCards, line.Hand.IsStand, line.Hand.Strength, line.Hand.Score));

        var stood = LineOf(State(Drawing("2C", "3R", "5H", stood: true), drawAt), Other);
        Assert.Equal((true, "STAND"), (stood.Hand.IsStand, stood.Hand.Strength));
        var over = LineOf(State(busted, hostAt), Other);
        Assert.Equal((true, "STAND", 0), (over.Hand.IsStand, over.Hand.Strength, over.Hand.Codes.Count));
    }

    /// <summary>
    /// What it may do (GS:244-260): bets while they are taken; a draw and "Dằn" on its open hand in phase 7 ("Dằn" alone once "chống non" drew
    /// for it); leaving only with no money of its in the live round — after the settlement, again.
    /// </summary>
    [Fact]
    public void It_is_offered_bets_while_they_are_taken_a_draw_on_its_open_hand_and_leaving_only_without_money_in_the_round()
    {
        var drawing = Drawing("2C", "3R", "5H", stood: false);
        var round = drawing.Round!;
        Assert.Equal(
            [XiDachAutoDrawTo21Wire.MayBet, XiDachAutoDrawTo21Wire.MaySideBet, XiDachAutoDrawTo21Wire.MayLeave],
            State(drawing with { Round = round with { Status = XiDachRoundStatus.Betting, Bets = [], Positions = [] } }, round.BettingAt).Actions);
        Assert.Equal(
            [XiDachAutoDrawTo21Wire.MayBet, XiDachAutoDrawTo21Wire.MaySideBet],
            State(drawing with { Round = round with { Status = XiDachRoundStatus.Betting } }, round.BettingAt).Actions);
        Assert.Equal([XiDachAutoDrawTo21Wire.MayDraw, XiDachAutoDrawTo21Wire.MayStand], State(drawing, round.DrawAt!.Value).Actions);

        var autoDrawn = drawing with { Round = round with { Hands = [.. round.Hands.Select(hand => hand.PlayerId == Me ? hand with { AutoDrawn = true } : hand)] } };
        Assert.Equal([XiDachAutoDrawTo21Wire.MayStand], State(autoDrawn, round.DrawAt!.Value).Actions);

        var settled = new Scene("8R", "7B", settled: true);
        Assert.Equal([XiDachAutoDrawTo21Wire.MayLeave], State(settled.Read, settled.FinishAt).Actions);
    }

    /// <summary>
    /// The end (FST:221-503, L6): from the first frame of phase 10, what each player netted (<c>ws</c>) — its winnings and its bets' losses
    /// alike —, every line with its result, and who played (<c>pp</c>).
    /// </summary>
    [Fact]
    public void The_end_tells_what_each_player_netted_and_every_lines_result()
    {
        var scene = new Scene("8R", "8H", settled: true);
        var result = State(scene.Read, scene.FinishAt.AddMilliseconds(-1));
        Assert.Equal(XiDachAutoDrawTo21Wire.PhaseResult, result.Phase);
        Assert.Null(result.Winners);

        var end = State(scene.Read, scene.FinishAt);
        Assert.Equal(XiDachAutoDrawTo21Wire.PhaseFinish, end.Phase);

        // Me 16 against the dealer's 17: the main bet lost (−5,000), the dealer's pair lost (−1,000), the cross on the other's pair won (+15,000).
        // The other 8♦ 8♥ (16) against 17: −8,000.
        Assert.Equal([("504", 9_000L), ("777", -8_000L)], end.Winners!.Select(won => (won.Player, won.Net)));
        Assert.All(end.Lines.Where(line => line.ExternalId != XiDachAutoDrawTo21Wire.DealerId), line => Assert.NotNull(line.Hand.WinLose));
        Assert.Equal(("-1", -5_000L), (end.Me.Hand.WinLose, end.Me.Hand.WonAmount));
        Assert.Equal(["504", "777"], end.Playing);
        Assert.Contains("ws", XiDachAutoDrawTo21Frames.Player(end, 1).Select(field => field.Key));
    }

    /// <summary>
    /// A guest (docs/cong/THIET-KE-XI-DACH-DOI-B.md §12) sits after the players who came before it, its bet at its own moment of the betting: until then a seat
    /// with its whole wallet and nothing laid, no gate for a cross bet; from then on a bet like a player's, its wallet less it, its hand to bet on.
    /// </summary>
    [Fact]
    public void A_guest_sits_among_the_players_and_its_bet_shows_at_its_moment_with_its_wallet_less_it()
    {
        var read = WithGuest(null);
        var betting = read.Round!.BettingAt;

        var early = State(read, betting.AddSeconds(4).AddMilliseconds(-1));
        var guest = LineOf(early, Guest);
        Assert.Equal(["504", "888", XiDachAutoDrawTo21Wire.DealerId], early.Lines.Select(line => line.ExternalId));
        Assert.Equal(("thanhtung", false, 0L, 5_000_000L), (guest.DisplayName, guest.IsReady, guest.BetAmount, guest.Money));
        Assert.Empty(early.Crossable);
        Assert.Equal(["504"], early.Playing);

        // The narrator looks again at that moment (NextChange): the bet shows by itself, not with the next thing a player does.
        Assert.Equal(betting.AddSeconds(4), XiDachAutoDrawTo21Timeline.Of(read.Round).NextChange(betting.AddSeconds(1)));

        var shown = State(read, betting.AddSeconds(4));
        guest = LineOf(shown, Guest);
        Assert.Equal((true, 3_000L, 4_997_000L), (guest.IsReady, guest.BetAmount, guest.Money));
        Assert.Equal([new XiDachAutoDrawTo21Cross("888", XiDachAutoDrawTo21Wire.PlayerPairGate, 3_000)], shown.Crossable);
        Assert.Equal(["504", "888"], shown.Playing);
    }

    /// <summary>
    /// 🔴 A guest's cards are another player's to everyone: hidden until its hand turns over, and so the cross bet on them. At the end it nets what its
    /// shown bet makes of its hand's result, among the players — its money is nobody's.
    /// </summary>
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
                XiDachAutoDrawTo21Frames.Player(State(no, at), 0).ToJsonString(),
                XiDachAutoDrawTo21Frames.Player(State(pair, at), 0).ToJsonString());
            moments++;
        }

        Assert.True(moments > 30);
        var before = LineOf(State(pair, resultAt.AddMilliseconds(-1)), Guest);
        Assert.Equal((2, 0, false, (string?)null), (before.Hand.NumOfCards, before.Hand.Codes.Count, before.Hand.IsShowCards, before.Hand.WinLose));

        var after = State(pair, resultAt);
        Assert.Equal(["8R", "8H"], LineOf(after, Guest).Hand.Codes);
        Assert.Equal([new XiDachAutoDrawTo21CrossResult("888", XiDachAutoDrawTo21Wire.PlayerPairGate, true, 15_000)], after.MyCrossResults);

        // Me 16 against the dealer's 17: the main bet lost (−5,000), the cross on the guest's pair won (+15,000). The guest's 16 lost its shown 3,000,
        // and its wallet is whole again once the round is settled: the seat's row already holds what is left.
        var end = State(pair with { Round = pair.Round with { Status = XiDachRoundStatus.Settled } }, pair.Round.FinishAt!.Value);
        Assert.Equal([("504", 10_000L), ("888", -3_000L)], end.Winners!.Select(won => (won.Player, won.Net)));
        Assert.Equal(("-1", -3_000L, 5_000_000L), (LineOf(end, Guest).Hand.WinLose, LineOf(end, Guest).Hand.WonAmount, LineOf(end, Guest).Money));
        Assert.Equal(["504", "888"], end.Playing);
    }

    /// <summary>
    /// A table with a guest: me alone seated, the guest seated a second after me with a shown wallet of 5,000,000 and a bet of 3,000 that shows 4 s
    /// into the betting. Taking bets (no hands), or — <paramref name="guestCards"/> given — at the dealer's turn: me 9♥ 7♦ with a cross bet of 1,000
    /// on the guest, the guest's two cards the test's, the dealer 9♠ 6♦ drawing a 2♣ and checking both at once.
    /// </summary>
    private static XiDachTableRead WithGuest(string[]? guestCards)
    {
        var opens = T0;
        var betting = opens + Timings.Start;
        var closes = betting + Timings.Betting;
        var dealtAt = closes + Timings.EndBetting;
        var drawAt = dealtAt + Timings.Deal(3);
        var hostAt = drawAt + Timings.DrawEarliestEnd;
        IReadOnlyList<XiDachBetTotal> bets = [new(Me, BetGate.Main, null, 5_000), new(Me, BetGate.Cross, Guest, 1_000)];
        XiDachRoundRow round;
        if (guestCards is null)
        {
            round = new XiDachRoundRow(
                21, 9, 321, XiDachRoundStatus.Betting, 1_000, 200_000, 1_000, 20_000,
                opens, betting, closes, null, null, null, null, null, null, null, null, [], false, [], bets, [new(Me, 6_000, null, null, null)]);
        }
        else
        {
            IReadOnlyList<Card> dealer = [Card.Parse("9B"), Card.Parse("6R")];
            IReadOnlyList<XiDachHandRow> hands =
            [
                new(Me, [Card.Parse("9C"), Card.Parse("7R")], true, false, null),
                new(Guest, [.. guestCards.Select(Card.Parse)], true, false, null),
            ];
            var draws = new Queue<Card>([Card.Parse("2H")]);
            var plan = DealerPlan.Make(dealer, XiDachRoundRow.PlannedHands(hands), _ => draws.Dequeue());
            var resultAt = hostAt + Timings.Host(plan);
            var finishAt = resultAt + Timings.Result;
            var endAt = finishAt + Timings.Finish(doubleLoss: false);
            round = new XiDachRoundRow(
                21, 9, 321, XiDachRoundStatus.Dealer, 1_000, 200_000, 1_000, 20_000,
                opens, betting, closes, dealtAt, drawAt, drawAt + Timings.Draw - Timings.AutoDrawLead, hostAt, resultAt, finishAt, endAt,
                endAt + Timings.End, plan.DealerCards, false,
                [.. hands.Select(hand => hand with { DealerCount = plan.CheckedAt[hand.PlayerId] })], bets, [new(Me, 6_000, null, null, null)]);
        }

        return new XiDachTableRead(
            T0,
            new XiDachTableRow(9, XiDachVariants.AutoDrawTo21GameId, 1_000, 2_000, 200_000, 1_000, 20_000, 4, false, 9),
            [new XiDachSeatRow(Me, T0, T0, 0)],
            round with { GuestBets = [new XiDachGuestBet(Guest, 3_000, betting + TimeSpan.FromSeconds(4))] },
            new Dictionary<long, string> { [Me] = "an", [Guest] = "thanhtung" })
        {
            Guests = [new XiDachGuestRow(Guest, T0.AddSeconds(1), 5_000_000)],
        };
    }

    /// <summary>
    /// The draw phase of a round like the scene's, the dealer's turn not laid: me 9♥ 7♦ still deciding, the other's three cards the test's,
    /// stood or not.
    /// </summary>
    private static XiDachTableRead Drawing(string first, string second, string third, bool stood)
    {
        var opens = T0;
        var betting = opens + Timings.Start;
        var closes = betting + Timings.Betting;
        var dealtAt = closes + Timings.EndBetting;
        var drawAt = dealtAt + Timings.Deal(2);
        var hostAt = drawAt + Timings.Draw;
        IReadOnlyList<XiDachHandRow> hands =
        [
            new(Me, [Card.Parse("9C"), Card.Parse("7R")], false, false, null),
            new(Other, [Card.Parse(first), Card.Parse(second), Card.Parse(third)], stood, false, null),
        ];
        return new XiDachTableRead(
            T0,
            new XiDachTableRow(9, XiDachVariants.AutoDrawTo21GameId, 1_000, 2_000, 200_000, 1_000, 20_000, 4, false, 9),
            [new XiDachSeatRow(Me, T0, T0, 0), new XiDachSeatRow(Other, T0, T0, 0)],
            new XiDachRoundRow(
                21, 9, 321, XiDachRoundStatus.Drawing, 1_000, 200_000, 1_000, 20_000,
                opens, betting, closes, dealtAt, drawAt, hostAt - Timings.AutoDrawLead, hostAt, null, null, null,
                null, [Card.Parse("9B"), Card.Parse("6R")], false,
                hands,
                [new(Me, BetGate.Main, null, 5_000), new(Other, BetGate.Main, null, 8_000)],
                [new(Me, 5_000, null, null, null), new(Other, 8_000, null, null, null)]),
            new Dictionary<long, string> { [Me] = "an", [Other] = "binh" });
    }
}
