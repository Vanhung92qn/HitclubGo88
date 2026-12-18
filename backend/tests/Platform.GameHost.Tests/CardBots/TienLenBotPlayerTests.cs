using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Games.TienLen;
using Platform.GameHost.CardBots;
using Platform.GameHost.Games.TienLen;
using Platform.Protocol.Tables;
using Platform.Protocol.TienLen;
using Platform.Protocol.TienLen.StakeMultiples;

namespace Platform.GameHost.Tests.CardBots;

/// <summary>
/// A Tiến Lên bot made of the frames its seat is told (docs/THIET-KE-BOT-GAME-BAI.md §4.2, §5.1): the frames are built by the
/// server's own frame builders and travel as JSON, as the seat receives them; what the bot wants is what a client would send
/// — "ready" as a guest, the start as the owner once everybody else is ready, its brain's move on its turn, once.
/// </summary>
public sealed class TienLenBotPlayerTests
{
    private const long Me = 9;

    // Sunwin's Tiến Lên rules, as its bots are handed them (TienLenBotGame).
    private static readonly TienLenRules Rules = TienLenVariants.Of(TienLenVariants.LightBombsGameId).OtherRounds;
    private const long Other = 7;
    private static readonly DateTimeOffset Now = new(2026, 10, 28, 9, 0, 0, TimeSpan.Zero);

    // 3s 4c 5d 6h 7s 8c 9d 10h Js Qc Kd Ah, and 2s: a straight of twelve and a two.
    private static readonly int[] Hand = [8, 13, 18, 23, 24, 29, 34, 39, 40, 45, 50, 3, 4];

    [Fact]
    public void A_guest_says_ready_after_the_snapshot_and_not_again_once_the_table_echoes_it()
    {
        var bot = Bot();
        bot.Read(Wire(TableFrames.Snapshot(Snapshot(TablePhase.Waiting, owner: Other))));

        var ready = Assert.IsType<CardBotIntent>(bot.Want(Now));
        Assert.Equal(("ready", TableWire.Ready, CardBotPace.Word), (ready.Key, ready.Command, ready.Pace));
        bot.Sent(ready, Now);
        Assert.Null(bot.Want(Now.AddSeconds(1)));

        bot.Read(Wire(TableFrames.Ready(Me)));
        Assert.Null(bot.Want(Now.AddSeconds(10)));
    }

    [Fact]
    public void An_owner_starts_once_every_other_seat_is_ready_at_once_at_a_full_table_and_after_an_owners_wait_at_one_with_a_place_left()
    {
        // A table of four, two seated: the owner waits for one more player, 4–9 s from the first "ready" it saw.
        var bot = Bot();
        bot.Read(Wire(TableFrames.Snapshot(Snapshot(TablePhase.Waiting, owner: Me))));
        Assert.Null(bot.Want(Now));

        bot.Read(Wire(TableFrames.Ready(Other)));
        Assert.Null(bot.Want(Now));
        Assert.Null(bot.Want(Now + CardBotOwnerPatience.Least - TimeSpan.FromMilliseconds(1)));
        var start = Assert.IsType<CardBotIntent>(bot.Want(Now + CardBotOwnerPatience.Most));
        Assert.Equal(("start", TableWire.Ready), (start.Key, start.Command));

        // A full table: at once.
        var full = Bot();
        full.Read(Wire(TableFrames.Snapshot(Snapshot(TablePhase.Waiting, owner: Me) with { Seats = 2 })));
        full.Read(Wire(TableFrames.Ready(Other)));
        Assert.Equal("start", Assert.IsType<CardBotIntent>(full.Want(Now)).Key);
    }

    [Fact]
    public void On_its_turn_it_plays_its_brains_move_once_and_not_on_anybody_elses_turn()
    {
        var bot = Bot();
        bot.Read(Wire(TableFrames.Snapshot(Snapshot(TablePhase.Waiting, owner: Other))));
        bot.Read(Wire(TienLenFrames.Deal(new TienLenDeal(Hand, FirstPlayerId: Me, DealtPlayerIds: [Other, Me]))));
        Assert.True(bot.InRound);

        var move = Assert.IsType<CardBotIntent>(bot.Want(Now));
        var expected = new BaselineBrain(Rules).Decide(
            new SeatMemory(CardsOf(Hand), HasPlayed: false, [new Opponent(Other, 13, HasPassed: false)], OnTable: null, OnTableBy: null, CardSet.Empty),
            new CryptoShuffleSource());
        Assert.Equal(TienLenWire.Play, move.Command);
        Assert.Equal(Codes(expected.Cards), Codes(move.Body));
        Assert.Same(move, bot.Want(Now.AddSeconds(1)));

        bot.Sent(move, Now);
        Assert.Null(bot.Want(Now.AddSeconds(2)));
        bot.Read(Wire(TienLenFrames.Played(Me, Codes(move.Body), nextPlayerId: Other)));
        Assert.Null(bot.Want(Now.AddSeconds(3)));
    }

    [Fact]
    public void A_trick_everybody_else_passed_on_is_cleared_and_the_bot_leads_anything()
    {
        var bot = Bot();
        bot.Read(Wire(TienLenFrames.Deal(new TienLenDeal(Hand, FirstPlayerId: Other, DealtPlayerIds: [Other, Me]))));
        bot.Read(Wire(TienLenFrames.Played(Other, [9], nextPlayerId: Me)));
        var follow = Assert.IsType<CardBotIntent>(bot.Want(Now));
        Assert.Equal(TienLenWire.Play, follow.Command);
        bot.Sent(follow, Now);
        bot.Read(Wire(TienLenFrames.Played(Me, Codes(follow.Body), nextPlayerId: Other)));

        bot.Read(Wire(TienLenFrames.Passed(Other, nextPlayerId: Me)));

        // Nothing on the table now: a lead, which is never a pass.
        Assert.Equal(TienLenWire.Play, Assert.IsType<CardBotIntent>(bot.Want(Now.AddSeconds(5))).Command);
    }

    [Fact]
    public void A_resume_gives_back_the_hand_and_the_turn()
    {
        var bot = Bot();
        var table = Snapshot(TablePhase.Playing, owner: Other, players: [Other, Me]);
        bot.Read(Wire(TienLenFrames.ResumeSnapshot(
            table,
            new TienLenResume(Me, Hand[..5], [], 10_000, [new TienLenSeatProgress(Other, TienLenSeatStatus.InRound, 10), new TienLenSeatProgress(Me, TienLenSeatStatus.ToAct, 5)]))));

        Assert.True(bot.InRound);
        var move = Assert.IsType<CardBotIntent>(bot.Want(Now));
        Assert.Equal(TienLenWire.Play, move.Command);
        Assert.All(Codes(move.Body), code => Assert.Contains(code, Hand[..5]));
    }

    /// <summary>
    /// A win at the deal: the one 252 with no fP and no 250 before it, a row for every seat dealt in (TienLenFrames.InstantWin;
    /// the page deals from its own row, TLFS:783-789). A bot it has a row for played the round — without it, a bot at a person's
    /// table that played one round and should leave sat on — and a bot it has none for, at the table but not dealt in, did not.
    /// </summary>
    [Fact]
    public void A_win_at_the_deal_counts_the_round_for_a_seat_it_has_a_row_for_and_for_no_other()
    {
        var dealtIn = Bot();
        dealtIn.Read(Wire(TienLenFrames.InstantWin(
        [
            new TienLenInstantWinRow(Other, 1_039_000, 39_000, [0, 1, 2, 5, 6, 7, 9, 10, 11, 12, 14, 15, 16], InstantWinCode: 1),
            new TienLenInstantWinRow(Me, 961_000, -39_000, Hand, InstantWinCode: null),
        ])));
        Assert.Equal((1, false), (dealtIn.RoundsPlayed, dealtIn.InRound));

        var watching = Bot();
        watching.Read(Wire(TienLenFrames.InstantWin(
        [
            new TienLenInstantWinRow(Other, 1_039_000, 39_000, [0, 1, 2, 5, 6, 7, 9, 10, 11, 12, 14, 15, 16], InstantWinCode: 1),
            new TienLenInstantWinRow(Other + 1, 961_000, -39_000, Hand, InstantWinCode: null),
        ])));
        Assert.Equal((0, false), (watching.RoundsPlayed, watching.InRound));
    }

    [Fact]
    public void The_end_of_a_round_counts_it_and_the_next_ready_waits_out_the_result()
    {
        var bot = Bot();
        bot.Read(Wire(TienLenFrames.Deal(new TienLenDeal(Hand, FirstPlayerId: Other, DealtPlayerIds: [Other, Me]))));
        bot.Read(Wire(TienLenFrames.Finished(
            new TienLenFinisher(Other, [9], Balance: 1_000_000, Net: 13_000),
            [new TienLenSeatResult(Me, 987_000, -13_000, Hand)])));

        // The table's whole result phase, not only the client's display: a start inside it is refused "busy" to an owner.
        Assert.Equal((1, false), (bot.RoundsPlayed, bot.InRound));
        Assert.Null(bot.Want(Now));
        Assert.Null(bot.Want(Now + TienLenClock.ResultPhase - TimeSpan.FromMilliseconds(1)));
        Assert.Equal("ready", Assert.IsType<CardBotIntent>(bot.Want(Now + TienLenClock.ResultPhase)).Key);

        // An instant win — the 252 without fP — is shown longer.
        var instant = Bot();
        instant.Read(Wire(TienLenFrames.InstantWin(
        [
            new TienLenInstantWinRow(Other, 1_039_000, 39_000, [0, 1, 2, 5, 6, 7, 9, 10, 11, 12, 14, 15, 16], InstantWinCode: 1),
            new TienLenInstantWinRow(Me, 961_000, -39_000, Hand, InstantWinCode: null),
        ])));
        Assert.Null(instant.Want(Now));
        Assert.Null(instant.Want(Now + TienLenClock.InstantWinResultPhase - TimeSpan.FromMilliseconds(1)));
        Assert.Equal("ready", Assert.IsType<CardBotIntent>(instant.Want(Now + TienLenClock.InstantWinResultPhase)).Key);
    }

    [Fact]
    public void Its_round_is_near_the_end_once_a_seat_of_it_holds_three_cards_or_fewer()
    {
        var bot = Bot();
        Assert.False(bot.NearTheEnd);
        bot.Read(Wire(TienLenFrames.Deal(new TienLenDeal(Hand, FirstPlayerId: Other, DealtPlayerIds: [Other, Me]))));
        Assert.False(bot.NearTheEnd);

        // The other seat plays a straight of ten, 3 to Q: three cards left to it.
        bot.Read(Wire(TienLenFrames.Played(Other, [9, 14, 19, 20, 25, 30, 35, 36, 41, 46], nextPlayerId: Me)));
        Assert.True(bot.NearTheEnd);

        bot.Read(Wire(TienLenFrames.Finished(new TienLenFinisher(Other, [9], Balance: 1_000_000, Net: 13_000), [new TienLenSeatResult(Me, 987_000, -13_000, Hand)])));
        Assert.False(bot.NearTheEnd);
    }

    /// <summary>
    /// A 202 of a running round reads alike on both wires: Sunwin's says <c>gS</c> 3 and <c>re</c> 1, the generation-B wire's (Hitclub,
    /// Go88; 2001's and 3001's tables) <c>gS</c> 4 and <c>re</c> true (TableFrames.Snapshot, TableFrames.ResumeMark). A seat back in its
    /// round takes its turn with its own cards; a seat that sat down while the round runs says nothing — no "ready" until it is over.
    /// </summary>
    [Theory]
    [InlineData(TableWireKind.Sunwin)]
    [InlineData(TableWireKind.GenerationB)]
    public void A_running_round_reads_alike_on_either_wire_a_seat_back_in_it_plays_its_turn_and_a_watcher_waits(TableWireKind wire)
    {
        var table = Snapshot(TablePhase.Playing, owner: Other, players: [Other, Me]) with { Wire = wire };
        var resume = Wire(TienLenFrames.ResumeSnapshot(
            table,
            new TienLenResume(Me, Hand[..5], [], 10_000, [new TienLenSeatProgress(Other, TienLenSeatStatus.InRound, 10), new TienLenSeatProgress(Me, TienLenSeatStatus.ToAct, 5)])));
        Assert.Equal(wire == TableWireKind.GenerationB ? (4, "true") : (3, "1"), ((int)resume[1]!["gS"]!, resume[1]!["re"]!.ToJsonString()));

        var bot = Bot();
        bot.Read(resume);
        Assert.True(bot.InRound);
        var move = Assert.IsType<CardBotIntent>(bot.Want(Now));
        Assert.Equal(TienLenWire.Play, move.Command);
        Assert.All(Codes(move.Body), code => Assert.Contains(code, Hand[..5]));

        var running = Wire(TableFrames.Snapshot(Snapshot(TablePhase.Playing, owner: Other) with { Wire = wire }));
        Assert.Equal(wire == TableWireKind.GenerationB ? 4 : 3, (int)running[1]!["gS"]!);
        var watcher = Bot();
        watcher.Read(running);
        Assert.Equal((false, (CardBotIntent?)null), (watcher.InRound, watcher.Want(Now)));
    }

    /// <summary>
    /// A round played until every place is taken (Miền Nam, 3001) tells on every 251 whether a free trick follows it (<c>nR</c>,
    /// StakeMultiplesFrames.MarkTrick), and the bot believes it: with a seat out, the pass of the one other seat still playing frees
    /// the trick — though "everybody else" did not pass —, and the bot leads, here with cards that beat nothing on the table.
    /// </summary>
    [Fact]
    public void Where_every_place_is_taken_a_pass_that_frees_the_trick_lets_the_bot_lead_though_not_everybody_else_passed()
    {
        var rules = TienLenVariants.Of(TienLenVariants.StakeMultiplesGameId).OtherRounds;
        const long Third = 8;
        var table = Snapshot(TablePhase.Playing, owner: Other, players: [Other, Me, Third]) with { Wire = TableWireKind.GenerationB };

        // The third seat is out; the bot holds 3s 4c 5d and 2s, and leads.
        var bot = new TienLenBotPlayer(Me, rules, new BaselineBrain(rules), new CryptoShuffleSource());
        bot.Read(Wire(TienLenFrames.ResumeSnapshot(
            table,
            new TienLenResume(
                Me,
                [8, 13, 18, 4],
                [],
                10_000,
                [new TienLenSeatProgress(Other, TienLenSeatStatus.InRound, 5), new TienLenSeatProgress(Me, TienLenSeatStatus.ToAct, 4), new TienLenSeatProgress(Third, TienLenSeatStatus.InRound, 0)]))));
        Assert.True(bot.InRound);

        // It plays its 2s; the other seat still playing passes, and the table says a free trick follows: the bot's to lead.
        bot.Read(Wire(StakeMultiplesFrames.MarkTrick(TienLenFrames.Played(Me, [4], nextPlayerId: Other, chopAmount: null, choppedPlayerId: null, TableWireKind.GenerationB), freeTrick: false)));
        Assert.Null(bot.Want(Now));
        bot.Read(Wire(StakeMultiplesFrames.MarkTrick(TienLenFrames.Passed(Other, nextPlayerId: Me, TableWireKind.GenerationB), freeTrick: true)));

        var lead = Assert.IsType<CardBotIntent>(bot.Want(Now.AddSeconds(1)));
        Assert.Equal(TienLenWire.Play, lead.Command);
        Assert.All(Codes(lead.Body), code => Assert.Contains(code, (int[])[8, 13, 18]));
    }

    [Fact]
    public void A_round_it_only_watches_asks_nothing_of_it_and_a_refusal_of_what_it_sent_is_told_once()
    {
        var watcher = Bot();
        watcher.Read(Wire(TableFrames.Snapshot(Snapshot(TablePhase.Playing, owner: Other))));
        Assert.Equal((false, (CardBotIntent?)null), (watcher.InRound, watcher.Want(Now)));

        var bot = Bot();
        bot.Read(Wire(TableFrames.Snapshot(Snapshot(TablePhase.Waiting, owner: Other))));
        bot.Sent(bot.Want(Now)!, Now);
        bot.Read(Wire(TableFrames.Error("Bàn đang bận")));
        Assert.Equal("Bàn đang bận", bot.TakeRefusal());
        Assert.Null(bot.TakeRefusal());
    }

    private static TienLenBotPlayer Bot() => new(Me, Rules, new BaselineBrain(Rules), new CryptoShuffleSource());

    private static TableSnapshot Snapshot(TablePhase phase, long owner, long[]? players = null) => new(
        Stake: 1_000,
        Phase: phase,
        Seats: 4,
        ResultMilliseconds: 5_000,
        Players: [.. (players ?? [Other, Me]).Select((player, seat) => new TableSeat(player, seat, "player" + player, 1_000_000, IsOwner: player == owner, "1", IsReady: false))]);

    // As the seat receives a frame: the JSON the table encoded, read back.
    private static JsonArray Wire(JsonArray frame) => (JsonArray)JsonNode.Parse(frame.ToJsonString())!;

    private static CardSet CardsOf(IEnumerable<int> codes) => CardSet.Of([.. codes.Select(code => new Card(code))]);

    private static int[] Codes(CardSet cards) => [.. cards.Select(card => card.Code).Order()];

    private static int[] Codes(JsonObject body) => [.. ((JsonArray)JsonNode.Parse(body["cs"]!.ToJsonString())!).Select(node => node!.GetValue<int>()).Order()];
}
