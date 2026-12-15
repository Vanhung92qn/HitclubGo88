using System.Text.Json.Nodes;
using Games.Lieng;
using Games.Lieng.OneBettingRound;
using Games.Lieng.ThreeBettingRounds;
using Platform.GameHost.CardBots;
using Platform.GameHost.Games.Lieng;
using Platform.Protocol.Lieng;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.CardBots;

/// <summary>
/// A Liêng bot made of the frames its seat is told (docs/THIET-KE-BOT-GAME-BAI.md §4.2, §5.4): the frames are built by the
/// server's own frame builders and travel as JSON, as the seat receives them; what the bot wants is what a client would send
/// — its chips bought when it has fewer than a stake (and again when it runs short), "ready" when invited and holding chips,
/// its brain's bet on its turn, once.
/// </summary>
public sealed class LiengBotPlayerTests
{
    private const long Me = 9;
    private const long Other = 7;
    private const long Stake = 1_000;
    private const long BuyIn = 30_000;
    private static readonly DateTimeOffset Now = new(2026, 10, 28, 9, 0, 0, TimeSpan.Zero);

    // A♠ A♣ A♦ — a triple of aces: always raised. 2♠ 3♦ 5♣ — points of nothing.
    private static readonly int[] Aces = [0, 1, 2];
    private static readonly int[] Nothing = [4, 10, 17];

    [Fact]
    public void Sat_down_with_no_chips_it_buys_them_then_says_ready()
    {
        var bot = Bot();
        bot.Read(Wire(Snapshot(myChips: 0)));
        var buy = Assert.IsType<CardBotIntent>(bot.Want(Now));
        Assert.Equal(("buy-in", TableWire.BuyIn, BuyIn), (buy.Key, buy.Command, buy.Body["m"]!.GetValue<long>()));
        bot.Sent(buy, Now);
        Assert.Null(bot.Want(Now.AddSeconds(1)));

        bot.Read(Wire(TableFrames.BoughtIn(Me, BuyIn)));
        var ready = Assert.IsType<CardBotIntent>(bot.Want(Now.AddSeconds(2)));
        Assert.Equal("ready", ready.Key);
        bot.Sent(ready, Now.AddSeconds(2));
        bot.Read(Wire(TableFrames.Ready(Me)));
        Assert.Null(bot.Want(Now.AddSeconds(10)));
    }

    [Fact]
    public void A_buy_in_refused_twice_is_not_asked_again()
    {
        var bot = Bot();
        bot.Read(Wire(Snapshot(myChips: 0)));
        for (var i = 0; i < 2; i++)
        {
            bot.Sent(bot.Want(Now.AddSeconds(10 * i))!, Now.AddSeconds(10 * i));
            bot.Read(Wire(TableFrames.Error("Số dư không đủ.")));
            Assert.NotNull(bot.TakeRefusal());
        }

        Assert.Null(bot.Want(Now.AddSeconds(30)));
    }

    [Fact]
    public void On_its_turn_it_bets_its_brains_move_once_and_reads_the_table_bet_from_every_move()
    {
        var bot = Bot();
        bot.Read(Wire(Snapshot(myChips: BuyIn)));
        bot.Read(Wire(LiengFrames.Deal(Aces, [Other, Me])));
        Assert.True(bot.InRound);
        Assert.Null(bot.Want(Now));

        // The other seat bets first, and raises.
        bot.Read(Wire(LiengFrames.BettingOpened(Other)));
        Assert.Null(bot.Want(Now));
        bot.Read(Wire(LiengFrames.Acted(new LiengMove(Other, LiengSeatStatus.Raise, 3_000, BuyIn - 3_000), Me, maxBet: 3_000)));

        // A triple of aces raises again: above the call, within what both seats can answer.
        var raise = Assert.IsType<CardBotIntent>(bot.Want(Now.AddSeconds(1)));
        Assert.Equal(LiengWire.Raise, raise.Command);
        var extra = raise.Body["b"]!.GetValue<long>();
        Assert.InRange(extra, Stake, BuyIn - 3_000);
        Assert.Same(raise, bot.Want(Now.AddSeconds(2)));
        bot.Sent(raise, Now.AddSeconds(2));
        Assert.Null(bot.Want(Now.AddSeconds(3)));
    }

    [Fact]
    public void Points_of_nothing_fold_against_a_big_raise()
    {
        var bot = Bot();
        bot.Read(Wire(Snapshot(myChips: BuyIn)));
        bot.Read(Wire(LiengFrames.Deal(Nothing, [Other, Me])));
        bot.Read(Wire(LiengFrames.BettingOpened(Other)));
        bot.Read(Wire(LiengFrames.Acted(new LiengMove(Other, LiengSeatStatus.Raise, 20_000, BuyIn - 20_000), Me, maxBet: 20_000)));
        Assert.Equal(LiengWire.Fold, Assert.IsType<CardBotIntent>(bot.Want(Now)).Command);
    }

    [Fact]
    public void It_reads_each_other_seats_raises_from_the_moves_a_bet_above_the_tables_bet_and_nothing_else()
    {
        // The other seat checks: no raise.
        var quiet = new RecordingBrain();
        var bot = new LiengBotPlayer(Me, OneBettingRoundRules.Rules, quiet, new CryptoShuffleSource(), BuyIn);
        bot.Read(Wire(Snapshot(myChips: BuyIn)));
        bot.Read(Wire(LiengFrames.Deal(Nothing, [Other, Me])));
        bot.Read(Wire(LiengFrames.BettingOpened(Other)));
        bot.Read(Wire(LiengFrames.Acted(new LiengMove(Other, LiengSeatStatus.Check, Stake, BuyIn - Stake), Me, maxBet: Stake)));
        bot.Want(Now);
        Assert.Equal(0, Assert.Single(quiet.Seen).Opponents.Single().Raises);

        // It raises the table's bet, this seat calls, it raises again: two raises — the call between them none.
        var reading = new RecordingBrain();
        bot = new LiengBotPlayer(Me, OneBettingRoundRules.Rules, reading, new CryptoShuffleSource(), BuyIn);
        bot.Read(Wire(Snapshot(myChips: BuyIn)));
        bot.Read(Wire(LiengFrames.Deal(Nothing, [Other, Me])));
        bot.Read(Wire(LiengFrames.BettingOpened(Other)));
        bot.Read(Wire(LiengFrames.Acted(new LiengMove(Other, LiengSeatStatus.Raise, 3_000, BuyIn - 3_000), Me, maxBet: 3_000)));
        bot.Sent(bot.Want(Now)!, Now);
        bot.Read(Wire(LiengFrames.Acted(new LiengMove(Me, LiengSeatStatus.Call, 3_000, BuyIn - 3_000), Other, maxBet: 3_000)));
        bot.Read(Wire(LiengFrames.Acted(new LiengMove(Other, LiengSeatStatus.Raise, 6_000, BuyIn - 6_000), Me, maxBet: 6_000)));
        bot.Want(Now.AddSeconds(5));
        Assert.Equal([1, 2], reading.Seen.Select(memory => memory.Opponents.Single().Raises));
    }

    [Fact]
    public void Its_turn_is_near_the_end_once_every_other_seat_still_in_the_round_has_acted()
    {
        var bot = Bot();
        bot.Read(Wire(Snapshot(myChips: BuyIn)));
        bot.Read(Wire(LiengFrames.Deal(Nothing, [Other, Me])));
        bot.Read(Wire(LiengFrames.BettingOpened(Other)));
        Assert.False(bot.NearTheEnd);

        // The other seat checks: this seat's turn may close the betting.
        bot.Read(Wire(LiengFrames.Acted(new LiengMove(Other, LiengSeatStatus.Check, Stake, BuyIn - Stake), Me, maxBet: Stake)));
        Assert.True(bot.NearTheEnd);

        // It raises: the other seat's turn, not this one's.
        bot.Read(Wire(LiengFrames.Acted(new LiengMove(Me, LiengSeatStatus.Raise, 3_000, BuyIn - 3_000), Other, maxBet: 3_000)));
        Assert.False(bot.NearTheEnd);
    }

    [Fact]
    public void The_end_of_a_round_counts_it_and_a_seat_left_short_buys_again()
    {
        var bot = Bot();
        bot.Read(Wire(Snapshot(myChips: BuyIn)));
        bot.Read(Wire(LiengFrames.Deal(Nothing, [Other, Me])));
        bot.Read(Wire(LiengFrames.Finished(
            new LiengLastMove(LiengSeatStatus.AllIn, BuyIn, new LiengSeatResult(Other, 2 * BuyIn, 1_000_000, BuyIn, Shown: null)),
            [new LiengSeatResult(Me, 0, 970_000, -BuyIn, Shown: null)],
            [new LiengPot(2 * BuyIn, Other)])));

        Assert.Equal((1, false), (bot.RoundsPlayed, bot.InRound));
        var buy = Assert.IsType<CardBotIntent>(bot.Want(Now));
        Assert.Equal(TableWire.BuyIn, buy.Command);
    }

    [Fact]
    public void A_round_it_only_watches_asks_nothing_of_it()
    {
        var bot = Bot();
        var table = Table(TablePhase.Playing, myChips: BuyIn);
        bot.Read(Wire(LiengFrames.Snapshot(table, 10 * Stake, 100 * Stake, new LiengRoundOnTable(Stake, [new LiengSeatInRound(Other, LiengSeatStatus.None, Stake, 2 * BuyIn - Stake, [])]))));
        Assert.Equal((false, (CardBotIntent?)null), (bot.InRound, bot.Want(Now)));
    }

    [Fact]
    public void Under_three_betting_rounds_its_turn_is_near_the_end_only_in_the_last_and_a_closer_that_opens_the_next_is_read()
    {
        var bot = Bot(ThreeBettingRoundsRules.Rules);
        bot.Read(Wire(Snapshot(myChips: BuyIn)));
        bot.Read(Wire(LiengFrames.Deal(Nothing, [Other, Me])));
        bot.Read(Wire(LiengFrames.BettingOpened(Other)));

        // The first two betting rounds: every seat has acted when this seat's turn comes, and its move closes the betting round into
        // the next, never into the end. The 701 of its check names the next round's opener, the other seat, which acted already.
        for (var bettingRound = 1; bettingRound <= 2; bettingRound++)
        {
            bot.Read(Wire(LiengFrames.Acted(new LiengMove(Other, LiengSeatStatus.Check, Stake, BuyIn - Stake), Me, maxBet: Stake)));
            Assert.False(bot.NearTheEnd, $"betting round {bettingRound}");
            bot.Read(Wire(LiengFrames.Acted(new LiengMove(Me, LiengSeatStatus.Check, Stake, BuyIn - Stake), Other, maxBet: Stake)));
            Assert.False(bot.NearTheEnd);
        }

        // The third: as Sunwin's one.
        bot.Read(Wire(LiengFrames.Acted(new LiengMove(Other, LiengSeatStatus.Check, Stake, BuyIn - Stake), Me, maxBet: Stake)));
        Assert.True(bot.NearTheEnd);

        // This seat opens every betting round, the other raises, this one calls: the call closes the first and opens the second for this
        // same seat (T6, case d) — its turn there is not near the end; the other seat's check brings it nearer, not to it.
        var opener = Bot(ThreeBettingRoundsRules.Rules);
        opener.Read(Wire(Snapshot(myChips: BuyIn)));
        opener.Read(Wire(LiengFrames.Deal(Nothing, [Other, Me])));
        opener.Read(Wire(LiengFrames.BettingOpened(Me)));
        opener.Read(Wire(LiengFrames.Acted(new LiengMove(Me, LiengSeatStatus.Check, Stake, BuyIn - Stake), Other, maxBet: Stake)));
        opener.Read(Wire(LiengFrames.Acted(new LiengMove(Other, LiengSeatStatus.Raise, 2 * Stake, BuyIn - (2 * Stake)), Me, maxBet: 2 * Stake)));
        Assert.False(opener.NearTheEnd);
        opener.Read(Wire(LiengFrames.Acted(new LiengMove(Me, LiengSeatStatus.Call, 2 * Stake, BuyIn - (2 * Stake)), Me, maxBet: 2 * Stake)));
        Assert.False(opener.NearTheEnd);
        Assert.NotNull(opener.Want(Now));
    }

    /// <summary>
    /// Back in a running round, read from a 202 that resumes it — <c>re</c> as the table's wire spells it: 1 on Sunwin's, true on the
    /// generation-B wire (TableFrames.ResumeMark) —: its own cards, its turn, and its brain's bet.
    /// </summary>
    [Theory]
    [InlineData(TableWireKind.Sunwin)]
    [InlineData(TableWireKind.GenerationB)]
    public void Back_in_a_running_round_it_reads_its_cards_and_its_turn_on_either_wire(TableWireKind wire)
    {
        var bot = Bot();
        var round = new LiengRoundOnTable(
            3_000,
            [
                new LiengSeatInRound(Other, LiengSeatStatus.Raise, 3_000, (2 * BuyIn) - 3_000, []),
                new LiengSeatInRound(Me, LiengSeatStatus.ToAct, Stake, BuyIn - Stake, []),
            ]);
        var table = Table(TablePhase.Playing, BuyIn);
        table = table with { Players = [table.Players[0], table.Players[1] with { Dealt = true }], Wire = wire };
        var resume = LiengFrames.ResumeSnapshot(table, 10 * Stake, 100 * Stake, round, new LiengResume(Me, Aces, 15_000));
        Assert.Equal(wire == TableWireKind.GenerationB ? "true" : "1", resume[1]!["re"]!.ToJsonString());
        bot.Read(Wire(resume));
        Assert.True(bot.InRound);

        // A triple of aces raises: above the call, within what both seats can answer.
        var raise = Assert.IsType<CardBotIntent>(bot.Want(Now));
        Assert.Equal(LiengWire.Raise, raise.Command);
        Assert.InRange(raise.Body["b"]!.GetValue<long>(), Stake, BuyIn - 3_000);
    }

    [Fact]
    public void Each_versions_bots_read_the_table_under_its_own_rules()
    {
        Assert.Same(OneBettingRoundRules.Rules, ((LiengBotPlayer)new LiengBotGame(LiengVariants.OneBettingRoundGameId).NewPlayer(Me, CardBotSkill.Expert, BuyIn)).Rules);
        Assert.Same(ThreeBettingRoundsRules.Rules, ((LiengBotPlayer)new LiengBotGame(LiengVariants.ThreeBettingRoundsGameId).NewPlayer(Me, CardBotSkill.Expert, BuyIn)).Rules);
        Assert.Equal(LiengVariants.ThreeBettingRoundsGameId, new LiengBotGame(LiengVariants.ThreeBettingRoundsGameId).GameId);
        Assert.Throws<ArgumentOutOfRangeException>(() => new LiengBotGame(1005));
    }

    private static LiengBotPlayer Bot(LiengRuleSet? rules = null) => new(Me, rules ?? OneBettingRoundRules.Rules, new BaselineBrain(), new CryptoShuffleSource(), BuyIn);

    /// <summary>A brain that calls (or checks) and keeps every memory it was asked with.</summary>
    private sealed class RecordingBrain : ISeatBrain
    {
        public List<SeatMemory> Seen { get; } = [];

        public Move Decide(SeatMemory memory, IShuffleSource random)
        {
            Seen.Add(memory);
            return memory.ToCall == 0 ? Move.Check : Move.Call;
        }
    }

    private static JsonArray Snapshot(long myChips) => LiengFrames.Snapshot(Table(TablePhase.Waiting, myChips), 10 * Stake, 100 * Stake, round: null);

    private static TableSnapshot Table(TablePhase phase, long myChips) => new(
        Stake: Stake,
        Phase: phase,
        Seats: 5,
        ResultMilliseconds: 5_000,
        Players:
        [
            new TableSeat(Other, 0, "player7", 1_000_000, IsOwner: true, "1", IsReady: false, Chips: 2 * BuyIn, Dealt: phase == TablePhase.Playing),
            new TableSeat(Me, 1, "player9", 1_000_000, IsOwner: false, "1", IsReady: false, Chips: myChips, Dealt: false),
        ]);

    // As the seat receives a frame: the JSON the table encoded, read back.
    private static JsonArray Wire(JsonArray frame) => (JsonArray)JsonNode.Parse(frame.ToJsonString())!;
}
