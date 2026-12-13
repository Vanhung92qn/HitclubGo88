using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Games.SamLoc;
using Games.SamLoc.FoursOnly;
using Platform.GameHost.CardBots;
using Platform.GameHost.Games.SamLoc;
using Platform.Protocol.SamLoc;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.CardBots;

/// <summary>
/// A Sâm Lốc bot made of the frames its seat is told (docs/THIET-KE-BOT-GAME-BAI.md §4.2, §5.2): the frames are built by the
/// server's own frame builders and travel as JSON, as the seat receives them; what the bot wants is what a client would send
/// — "ready" as a guest, the start as the owner once everybody else is ready, its answer to "Báo Sâm?" once it has looked at
/// its cards, its brain's move on its turn, once.
/// </summary>
public sealed class SamLocBotPlayerTests
{
    private const long Me = 9;
    private const long Other = 7;
    private static readonly DateTimeOffset Now = new(2026, 10, 28, 9, 0, 0, TimeSpan.Zero);

    // 3s 3c 5d 7h 9s Jc Kd 4h 8s 10c: four plays and more — never declared.
    private static readonly int[] Weak = [8, 9, 18, 27, 32, 41, 50, 15, 28, 37];

    // 5s 6c 7d 8h 9s 10c Jd Qh Ks and 2s: a straight of nine nobody holds the like of, and a two to go out on.
    private static readonly int[] Strong = [16, 21, 26, 31, 32, 37, 42, 47, 48, 4];

    // The two plays that empty it, each as a lead's codes.
    private static readonly int[][] StrongSplit = [[16, 21, 26, 31, 32, 37, 42, 47, 48], [4]];

    [Fact]
    public void A_guest_says_ready_after_the_snapshot_and_not_again_once_the_table_echoes_it()
    {
        var bot = Bot();
        bot.Read(Wire(SamLocFrames.Snapshot(Snapshot(TablePhase.Waiting, owner: Other))));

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
        // A table of five, two seated: the owner waits for one more player, 4–9 s from the first "ready" it saw.
        var bot = Bot();
        bot.Read(Wire(SamLocFrames.Snapshot(Snapshot(TablePhase.Waiting, owner: Me))));
        Assert.Null(bot.Want(Now));

        bot.Read(Wire(TableFrames.Ready(Other)));
        Assert.Null(bot.Want(Now));
        Assert.Null(bot.Want(Now + CardBotOwnerPatience.Least - TimeSpan.FromMilliseconds(1)));
        var start = Assert.IsType<CardBotIntent>(bot.Want(Now + CardBotOwnerPatience.Most));
        Assert.Equal(("start", TableWire.Ready), (start.Key, start.Command));

        // A full table: at once.
        var full = Bot();
        full.Read(Wire(SamLocFrames.Snapshot(Snapshot(TablePhase.Waiting, owner: Me) with { Seats = 2 })));
        full.Read(Wire(TableFrames.Ready(Other)));
        Assert.Equal("start", Assert.IsType<CardBotIntent>(full.Want(Now)).Key);
    }

    [Fact]
    public void After_the_deal_it_answers_once_it_has_looked_at_its_cards_then_plays_its_brains_move_on_its_turn_once()
    {
        var bot = Bot();
        bot.Read(Wire(SamLocFrames.Snapshot(Snapshot(TablePhase.Waiting, owner: Other))));
        bot.Read(Wire(SamLocFrames.Deal(new SamLocDeal(Weak, [Other, Me]))));
        Assert.True(bot.InRound);

        // A look at the cards first; then "Không Sâm", paced as a move — part of the round, answered even on the way out.
        Assert.Null(bot.Want(Now));
        Assert.Null(bot.Want(Now.AddMilliseconds(500)));
        var answer = Assert.IsType<CardBotIntent>(bot.Want(Now.AddSeconds(1)));
        Assert.Equal(("decline", SamLocWire.Declare, CardBotPace.Move, false), (answer.Key, answer.Command, answer.Pace, answer.Body["ib"]!.GetValue<bool>()));
        bot.Sent(answer, Now.AddSeconds(2));
        Assert.Null(bot.Want(Now.AddSeconds(3)));
        bot.Read(Wire(SamLocFrames.Declined(Me)));

        // The play opens: the other seat leads the queen of spades, then it is this seat's turn.
        bot.Read(Wire(SamLocFrames.Opened(Other, declared: false)));
        Assert.Null(bot.Want(Now.AddSeconds(4)));
        bot.Read(Wire(SamLocFrames.Played(Other, [44], nextPlayerId: Me)));

        var move = Assert.IsType<CardBotIntent>(bot.Want(Now.AddSeconds(5)));
        var expected = new BaselineBrain(FoursOnlyRules.Rules).Decide(
            new SeatMemory(CardsOf(Weak), HasPlayed: false, [new Opponent(Other, 9, HasPassed: false)], Combination.Classify(CardsOf([44])), Other, CardsOf([44]), Declaration.None),
            new CryptoShuffleSource());
        Assert.Equal(SamLocWire.Play, move.Command);
        Assert.Equal(Codes(expected.Cards), Codes(move.Body));
        Assert.Same(move, bot.Want(Now.AddSeconds(6)));

        bot.Sent(move, Now.AddSeconds(6));
        Assert.Null(bot.Want(Now.AddSeconds(7)));
    }

    [Fact]
    public void Its_round_is_near_the_end_once_the_play_is_open_and_a_seat_of_it_holds_three_cards_or_fewer()
    {
        var bot = Bot();
        bot.Read(Wire(SamLocFrames.Deal(new SamLocDeal(Weak, [Other, Me]))));
        Assert.False(bot.NearTheEnd);

        // The play opens and the other seat leads a straight of seven, 3 to 9: three cards left to it.
        bot.Read(Wire(SamLocFrames.Opened(Other, declared: false)));
        Assert.False(bot.NearTheEnd);
        bot.Read(Wire(SamLocFrames.Played(Other, [10, 13, 19, 20, 25, 30, 34], nextPlayerId: Me)));
        Assert.True(bot.NearTheEnd);
    }

    [Fact]
    public void A_hand_that_goes_through_is_declared_and_the_declarer_leads_its_way_through()
    {
        var bot = Bot();
        bot.Read(Wire(SamLocFrames.Deal(new SamLocDeal(Strong, [Other, Me]))));
        Assert.Null(bot.Want(Now));

        var answer = Assert.IsType<CardBotIntent>(bot.Want(Now.AddSeconds(1)));
        Assert.Equal(("declare", true), (answer.Key, answer.Body["ib"]!.GetValue<bool>()));
        bot.Sent(answer, Now.AddSeconds(2));

        // The 703 that opens the play says who declared: this seat, which leads its way through — a play of the two that empty
        // its hand, the straight whole. (Against one other seat neither is beaten in nearly any deal: which goes first is the
        // measurement's to say; BotBrainTests pins the order against three.)
        bot.Read(Wire(SamLocFrames.Opened(Me, declared: true)));
        var lead = Assert.IsType<CardBotIntent>(bot.Want(Now.AddSeconds(3)));
        Assert.Contains(Codes(lead.Body), StrongSplit, new CodesComparer());
    }

    [Fact]
    public void Against_another_seats_declaration_it_beats_the_declarer_the_moment_it_can()
    {
        var bot = Bot();
        bot.Read(Wire(SamLocFrames.Deal(new SamLocDeal(Weak, [Other, Me]))));
        bot.Read(Wire(SamLocFrames.Opened(Other, declared: true)));
        bot.Read(Wire(SamLocFrames.Played(Other, [44], nextPlayerId: Me)));

        // The queen beaten by the king, the cheapest card that beats it.
        Assert.Equal([50], Codes(Assert.IsType<CardBotIntent>(bot.Want(Now)).Body));
    }

    [Fact]
    public void A_trick_everybody_else_passed_on_is_cleared_and_the_bot_leads_anything()
    {
        var bot = Bot();
        bot.Read(Wire(SamLocFrames.Deal(new SamLocDeal(Weak, [Other, Me]))));
        bot.Read(Wire(SamLocFrames.Opened(Other, declared: false)));
        bot.Read(Wire(SamLocFrames.Played(Other, [44], nextPlayerId: Me)));
        var follow = Assert.IsType<CardBotIntent>(bot.Want(Now));
        bot.Sent(follow, Now);
        bot.Read(Wire(SamLocFrames.Played(Me, Codes(follow.Body), nextPlayerId: Other)));

        bot.Read(Wire(SamLocFrames.Passed(Other, nextPlayerId: Me)));

        // Nothing on the table now: a lead, which is never a pass.
        Assert.Equal(SamLocWire.Play, Assert.IsType<CardBotIntent>(bot.Want(Now.AddSeconds(5))).Command);
    }

    [Fact]
    public void A_refused_answer_to_bao_sam_is_no_fault_of_the_bot_and_a_refused_move_is_told_once()
    {
        var bot = Bot();
        bot.Read(Wire(SamLocFrames.Deal(new SamLocDeal(Strong, [Other, Me]))));
        bot.Want(Now);
        bot.Sent(bot.Want(Now.AddSeconds(1))!, Now.AddSeconds(1));
        bot.Read(Wire(TableFrames.Error("Đã có người báo Sâm.")));
        Assert.Null(bot.TakeRefusal());

        bot.Read(Wire(SamLocFrames.Opened(Me, declared: false)));
        bot.Sent(bot.Want(Now.AddSeconds(3))!, Now.AddSeconds(3));
        bot.Read(Wire(TableFrames.Error("Bài đánh không hợp lệ.")));
        Assert.Equal("Bài đánh không hợp lệ.", bot.TakeRefusal());
        Assert.Null(bot.TakeRefusal());
    }

    [Fact]
    public void A_win_at_the_deal_counts_the_round_and_the_next_ready_waits_out_its_longer_result()
    {
        var bot = Bot();
        bot.Read(Wire(SamLocFrames.Snapshot(Snapshot(TablePhase.Waiting, owner: Other))));
        bot.Sent(bot.Want(Now)!, Now);
        bot.Read(Wire(TableFrames.Ready(Me)));

        // No 700 before it: a row for every seat dealt in, each with its ten cards.
        bot.Read(Wire(SamLocFrames.InstantWin(
        [
            new SamLocInstantWinRow(Other, 1_020_000, 20_000, [0, 1, 2, 3, 5, 6, 7, 10, 11, 12], InstantWinCode: 2),
            new SamLocInstantWinRow(Me, 980_000, -20_000, Weak, InstantWinCode: null),
        ])));

        // The table's whole result phase of a win at the deal: a word inside it is refused "busy" to an owner.
        Assert.Equal((1, false), (bot.RoundsPlayed, bot.InRound));
        Assert.Null(bot.Want(Now));
        Assert.Null(bot.Want(Now + SamLocClock.InstantWinResultPhase - TimeSpan.FromMilliseconds(1)));
        Assert.Equal("ready", Assert.IsType<CardBotIntent>(bot.Want(Now + SamLocClock.InstantWinResultPhase)).Key);
    }

    [Fact]
    public void A_played_round_ends_counted_and_the_next_ready_waits_out_the_result()
    {
        var bot = Bot();
        bot.Read(Wire(SamLocFrames.Deal(new SamLocDeal(Weak, [Other, Me]))));
        bot.Read(Wire(SamLocFrames.Finished(
            new SamLocFinisher(Other, [44], [], Balance: 1_010_000, Net: 10_000, Mark: 0),
            [new SamLocSeatResult(Me, 990_000, -10_000, Weak, Mark: 0)])));

        // The table's whole result phase: a word inside it is refused "busy" to an owner.
        Assert.Equal((1, false), (bot.RoundsPlayed, bot.InRound));
        Assert.Null(bot.Want(Now));
        Assert.Null(bot.Want(Now + SamLocClock.ResultPhase - TimeSpan.FromMilliseconds(1)));
        Assert.Equal("ready", Assert.IsType<CardBotIntent>(bot.Want(Now + SamLocClock.ResultPhase)).Key);
    }

    [Fact]
    public void A_resume_gives_back_the_hand_the_asking_and_the_turn()
    {
        var table = Snapshot(TablePhase.Playing, owner: Other);

        // Back while the seats are asked, not having answered: it answers.
        var asked = Bot();
        asked.Read(Wire(SamLocFrames.ResumeSnapshot(table, new SamLocResume(
            Me, Weak, [], Declaring: true, 8_000, [new SamLocSeatProgress(Other, SamLocSeatStatus.InRound, 10, Declined: true, Declared: false), new SamLocSeatProgress(Me, SamLocSeatStatus.InRound, 10, Declined: false, Declared: false)]))));
        Assert.True(asked.InRound);
        Assert.Null(asked.Want(Now));
        Assert.Equal(SamLocWire.Declare, Assert.IsType<CardBotIntent>(asked.Want(Now.AddSeconds(1))).Command);

        // Back in the play, its turn: it plays from the hand it was given back.
        var playing = Bot();
        playing.Read(Wire(SamLocFrames.ResumeSnapshot(table, new SamLocResume(
            Me, Weak[..5], [], Declaring: false, 15_000, [new SamLocSeatProgress(Other, SamLocSeatStatus.InRound, 8, Declined: false, Declared: false), new SamLocSeatProgress(Me, SamLocSeatStatus.ToAct, 5, Declined: false, Declared: false)]))));
        var move = Assert.IsType<CardBotIntent>(playing.Want(Now));
        Assert.Equal(SamLocWire.Play, move.Command);
        Assert.All(Codes(move.Body), code => Assert.Contains(code, Weak[..5]));
    }

    [Fact]
    public void A_round_it_only_watches_asks_nothing_of_it()
    {
        var watcher = Bot();
        watcher.Read(Wire(SamLocFrames.Snapshot(Snapshot(TablePhase.Playing, owner: Other))));
        Assert.Equal((false, (CardBotIntent?)null), (watcher.InRound, watcher.Want(Now)));
    }

    private static SamLocBotPlayer Bot() => new(Me, FoursOnlyRules.Rules, new BaselineBrain(FoursOnlyRules.Rules), new CryptoShuffleSource());

    private static TableSnapshot Snapshot(TablePhase phase, long owner) => new(
        Stake: 1_000,
        Phase: phase,
        Seats: 5,
        ResultMilliseconds: 5_000,
        Players: [.. new[] { Other, Me }.Select((player, seat) => new TableSeat(player, seat, "player" + player, 1_000_000, IsOwner: player == owner, "1", IsReady: false))]);

    // As the seat receives a frame: the JSON the table encoded, read back.
    private static JsonArray Wire(JsonArray frame) => (JsonArray)JsonNode.Parse(frame.ToJsonString())!;

    private static CardSet CardsOf(IEnumerable<int> codes) => CardSet.Of([.. codes.Select(code => new Card(code))]);

    private static int[] Codes(CardSet cards) => [.. cards.Select(card => card.Code).Order()];

    private static int[] Codes(JsonObject body) => [.. ((JsonArray)JsonNode.Parse(body["cs"]!.ToJsonString())!).Select(node => node!.GetValue<int>()).Order()];

    private sealed class CodesComparer : IEqualityComparer<int[]>
    {
        public bool Equals(int[]? x, int[]? y) => x is not null && y is not null && x.SequenceEqual(y);

        public int GetHashCode(int[] obj) => obj.Length;
    }
}
