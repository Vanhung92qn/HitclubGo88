using Games.XiDach;
using Platform.GameHost.Games.XiDach.AutoDrawTo21;
using Platform.Infrastructure.Games.XiDach;
using Platform.Protocol.XiDach.AutoDrawTo21;

namespace Platform.GameHost.Tests.XiDach;

/// <summary>
/// What a seat of an AutoDrawTo21 table sees (docs/cong/go88/HOP-DONG-XI-DACH.md L7, W9, W10): another player's cards, score, strength and result —
/// and what a bet on them says — only once that hand is turned over; its own cards from the deal. Two tables alike but for another player's
/// cards give the same player frame, byte for byte, until then.
/// </summary>
public sealed class XiDachAutoDrawTo21ViewTests
{
    private const long Me = 504;
    private const long Other = 777;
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
            var betting = opens + Timings.Start(solo: false);
            var closes = betting + Timings.Betting;
            DealtAt = closes + Timings.EndBetting(solo: false);
            DrawAt = DealtAt + Timings.Deal(3, solo: false);
            HostAt = DrawAt + Timings.DrawEarliestEnd;
            IReadOnlyList<Card> dealer = [Card.Parse("9B"), Card.Parse("6R")];
            IReadOnlyList<XiDachHandRow> hands =
            [
                new(new HandKey(Me, 0), [Card.Parse("9C"), Card.Parse("7R")], true, false, null),
                new(new HandKey(Other, 0), [Card.Parse(first), Card.Parse(second)], true, false, null),
            ];
            var draws = new Queue<Card>([Card.Parse("2H")]);
            var plan = DealerPlan.Make(dealer, XiDachRoundRow.PlannedHands(hands), _ => draws.Dequeue());
            ResultAt = HostAt + Timings.Host(plan, solo: false);
            FinishAt = ResultAt + Timings.Result;
            var endAt = FinishAt + Timings.Finish(solo: false, doubleLoss: false);
            Round = new XiDachRoundRow(
                21, 9, 321, settled ? XiDachRoundStatus.Settled : XiDachRoundStatus.Dealer, false, 1_000, 200_000, 1_000, 20_000,
                opens, betting, closes, DealtAt, DrawAt, DrawAt + Timings.Draw - Timings.AutoDrawLead, HostAt, ResultAt, FinishAt, endAt,
                endAt + Timings.End, null, null, plan.DealerCards, false,
                [.. hands.Select(hand => hand with { DealerCount = plan.CheckedAt[hand.Key] })],
                [
                    new(Me, 0, BetGate.Main, null, 5_000),
                    new(Me, 0, BetGate.DealerPair, null, 1_000),
                    new(Me, 0, BetGate.Cross, Other, 1_000),
                    new(Other, 0, BetGate.Main, null, 8_000),
                ],
                [new(Me, 7_000, null, null, null), new(Other, 8_000, null, null, null)]);
            Read = new XiDachTableRead(
                T0,
                new XiDachTableRow(9, XiDachVariants.AutoDrawTo21GameId, XiDachTableKind.Public, null, 1_000, 2_000, 200_000, 1_000, 20_000, 4, false, 9),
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

        var autoDrawn = drawing with { Round = round with { Hands = [.. round.Hands.Select(hand => hand.Key.PlayerId == Me ? hand with { AutoDrawn = true } : hand)] } };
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
    /// The draw phase of a round like the scene's, the dealer's turn not laid: me 9♥ 7♦ still deciding, the other's three cards the test's,
    /// stood or not.
    /// </summary>
    private static XiDachTableRead Drawing(string first, string second, string third, bool stood)
    {
        var opens = T0;
        var betting = opens + Timings.Start(solo: false);
        var closes = betting + Timings.Betting;
        var dealtAt = closes + Timings.EndBetting(solo: false);
        var drawAt = dealtAt + Timings.Deal(2, solo: false);
        var hostAt = drawAt + Timings.Draw;
        IReadOnlyList<XiDachHandRow> hands =
        [
            new(new HandKey(Me, 0), [Card.Parse("9C"), Card.Parse("7R")], false, false, null),
            new(new HandKey(Other, 0), [Card.Parse(first), Card.Parse(second), Card.Parse(third)], stood, false, null),
        ];
        return new XiDachTableRead(
            T0,
            new XiDachTableRow(9, XiDachVariants.AutoDrawTo21GameId, XiDachTableKind.Public, null, 1_000, 2_000, 200_000, 1_000, 20_000, 4, false, 9),
            [new XiDachSeatRow(Me, T0, T0, 0), new XiDachSeatRow(Other, T0, T0, 0)],
            new XiDachRoundRow(
                21, 9, 321, XiDachRoundStatus.Drawing, false, 1_000, 200_000, 1_000, 20_000,
                opens, betting, closes, dealtAt, drawAt, hostAt - Timings.AutoDrawLead, hostAt, null, null, null,
                null, null, null, [Card.Parse("9B"), Card.Parse("6R")], false,
                hands,
                [new(Me, 0, BetGate.Main, null, 5_000), new(Other, 0, BetGate.Main, null, 8_000)],
                [new(Me, 5_000, null, null, null), new(Other, 8_000, null, null, null)]),
            new Dictionary<long, string> { [Me] = "an", [Other] = "binh" });
    }
}
