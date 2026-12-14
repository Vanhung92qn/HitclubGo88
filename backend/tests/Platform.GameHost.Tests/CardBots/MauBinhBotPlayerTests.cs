using System.Text.Json.Nodes;
using Games.MauBinh;
using Games.MauBinh.FlatScoops;
using Games.MauBinh.ScaledScoops;
using Platform.GameHost.CardBots;
using Platform.GameHost.Games.MauBinh;
using Platform.Protocol.MauBinh;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.CardBots;

/// <summary>
/// A Mậu Binh bot made of the frames its seat is told (docs/THIET-KE-BOT-GAME-BAI.md §4.2, §5.3): the frames are built by the
/// server's own frame builders and travel as JSON, as the seat receives them; what the bot wants is what a client would send
/// — "ready" when it is invited, the owner too; its rows once it is dealt, after a person's while: "Xếp Xong" (603), or
/// "Báo Binh" (605) for a Mậu Binh, and rows after all when the server refuses that.
/// </summary>
public sealed class MauBinhBotPlayerTests
{
    private const long Me = 9;
    private const long Other = 7;
    private static readonly DateTimeOffset Now = new(2026, 10, 28, 9, 0, 0, TimeSpan.Zero);

    // No Mậu Binh: two pairs and odd cards.
    private static readonly int[] Plain = Codes("2s 2c 7d 9h Js Kc 3d 3h 8s Tc Qd Ah 5s");

    // Six pairs: a Mậu Binh of the cards alone.
    private static readonly int[] SixPairs = Codes("As Ac Kd Kh Qs Qc Jd Jh Ts Tc 9d 9h 2s");

    [Fact]
    public void It_says_ready_when_invited_and_at_a_waiting_table_it_sat_down_at_and_not_while_a_result_shows()
    {
        var bot = Bot();
        bot.Read(Wire(MauBinhFrames.TableSnapshot(Snapshot(TablePhase.Waiting, owner: Me))));
        var ready = Assert.IsType<CardBotIntent>(bot.Want(Now));
        Assert.Equal(("ready", TableWire.Ready, CardBotPace.Word), (ready.Key, ready.Command, ready.Pace));
        bot.Sent(ready, Now);
        bot.Read(Wire(TableFrames.Ready(Me)));
        Assert.Null(bot.Want(Now.AddSeconds(5)));

        // A round's result on the table: not before the table invites it again.
        bot.Read(Wire(Deal(Plain)));
        bot.Read(Wire(Finished()));
        Assert.Null(bot.Want(Now.AddSeconds(30)));
        bot.Read(Wire(TableFrames.ReadyInvite()));
        Assert.Equal("ready", Assert.IsType<CardBotIntent>(bot.Want(Now.AddSeconds(31))).Key);
    }

    [Fact]
    public void Dealt_in_it_lays_out_sound_rows_of_its_cards_once_and_says_xep_xong_after_a_persons_while()
    {
        var bot = Bot();
        bot.Read(Wire(Deal(Plain)));
        Assert.True(bot.InRound);

        var rows = Assert.IsType<CardBotIntent>(bot.Want(Now));
        Assert.Equal((MauBinhWire.Arranged, CardBotPace.Arrange), (rows.Command, rows.Pace));
        var laid = Arrangement.Of(CodesOf(rows.Body).Select(code => new Card(code)));
        Assert.Equal(Plain.Order(), laid.Codes.Order());
        Assert.False(FlatScoopsRules.Rules.IsFouled(laid));
        Assert.Same(rows, bot.Want(Now.AddSeconds(1)));

        bot.Sent(rows, Now.AddSeconds(20));
        Assert.Null(bot.Want(Now.AddSeconds(21)));
        bot.Read(Wire(MauBinhFrames.Arranged(Me, done: true)));
        Assert.Null(bot.Want(Now.AddSeconds(22)));
    }

    [Fact]
    public void A_mau_binh_is_declared_and_a_refused_declaration_is_told_once_and_laid_out_as_rows_instead()
    {
        var bot = Bot();
        bot.Read(Wire(Deal(SixPairs)));
        var declare = Assert.IsType<CardBotIntent>(bot.Want(Now));
        Assert.Equal(MauBinhWire.Declare, declare.Command);
        Assert.Equal(NaturalKind.SixPairs, Naturals.Of(Arrangement.Of(CodesOf(declare.Body).Select(code => new Card(code)))));

        bot.Sent(declare, Now.AddSeconds(20));
        bot.Read(Wire(MauBinhFrames.DeclareRefused()));
        Assert.NotNull(bot.TakeRefusal());
        Assert.Null(bot.TakeRefusal());

        var rows = Assert.IsType<CardBotIntent>(bot.Want(Now.AddSeconds(21)));
        Assert.Equal(MauBinhWire.Arranged, rows.Command);
        Assert.False(FlatScoopsRules.Rules.IsFouled(Arrangement.Of(CodesOf(rows.Body).Select(code => new Card(code)))));
    }

    [Fact]
    public void The_end_of_a_round_counts_it_and_a_round_it_only_watches_asks_nothing_of_it()
    {
        var bot = Bot();
        bot.Read(Wire(Deal(Plain)));
        bot.Read(Wire(Finished()));
        Assert.Equal((1, false), (bot.RoundsPlayed, bot.InRound));

        var watcher = Bot();
        watcher.Read(Wire(MauBinhFrames.TableSnapshot(Snapshot(TablePhase.Playing, owner: Other))));
        watcher.Read(Wire(MauBinhFrames.Deal([], [Other, 5])));
        Assert.Equal((false, (CardBotIntent?)null), (watcher.InRound, watcher.Want(Now)));
    }

    [Fact]
    public void A_resume_while_the_round_is_arranged_lays_out_and_says_xep_xong_unless_it_was_done()
    {
        var table = Snapshot(TablePhase.Playing, owner: Other);
        var arranging = Bot();
        arranging.Read(Wire(MauBinhFrames.ResumeSnapshot(table, new MauBinhResume(Me, Plain, null, 40_000, [new MauBinhSeatState(Other, true, false), new MauBinhSeatState(Me, true, false)]))));
        Assert.True(arranging.InRound);
        Assert.Equal(MauBinhWire.Arranged, Assert.IsType<CardBotIntent>(arranging.Want(Now)).Command);

        var done = Bot();
        done.Read(Wire(MauBinhFrames.ResumeSnapshot(table, new MauBinhResume(Me, Plain, null, 40_000, [new MauBinhSeatState(Other, true, false), new MauBinhSeatState(Me, true, true)]))));
        Assert.Null(done.Want(Now));
    }

    [Fact]
    public void It_is_the_last_of_its_round_once_every_other_seat_is_done_and_not_once_it_is_done_itself()
    {
        var bot = Bot();
        bot.Read(Wire(Deal(Plain)));
        Assert.False(bot.NearTheEnd);

        // The other seat says "Xếp Xong", then lays its rows out again, then is done once more.
        bot.Read(Wire(MauBinhFrames.Arranged(Other, done: true)));
        Assert.True(bot.NearTheEnd);
        bot.Read(Wire(MauBinhFrames.Arranged(Other, done: false)));
        Assert.False(bot.NearTheEnd);
        bot.Read(Wire(MauBinhFrames.Arranged(Other, done: true)));
        bot.Read(Wire(MauBinhFrames.Arranged(Me, done: true)));
        Assert.False(bot.NearTheEnd);

        // Back in a round after a resume: the seats the snapshot says are done count.
        var resumed = Bot();
        resumed.Read(Wire(MauBinhFrames.ResumeSnapshot(Snapshot(TablePhase.Playing, owner: Other), new MauBinhResume(Me, Plain, null, 40_000, [new MauBinhSeatState(Other, true, true), new MauBinhSeatState(Me, true, false)]))));
        Assert.True(resumed.NearTheEnd);
    }

    /// <summary>
    /// Each version's bots lay out under its own rules (<see cref="MauBinhVariants"/>), at every skill. Two straight flushes, ace to
    /// five and ace-high: Sunwin's baseline bot lays them out as Sunwin's server does (<c>AutoArrange</c>), the ace-to-five behind
    /// — a hand the Go88 client calls fouled —; Go88's bots lay the ace-high behind.
    /// </summary>
    [Fact]
    public void Each_versions_bots_lay_out_rows_sound_under_its_own_rules()
    {
        var hand = Codes("As 2s 3s 4s 5s Ah Kh Qh Jh Th 9d 7c 6d");
        foreach (var skill in new[] { CardBotSkill.Novice, CardBotSkill.Baseline, CardBotSkill.Expert })
        {
            var sunwin = LaidOut(new MauBinhBotGame(MauBinhVariants.FlatScoopsGameId), skill, hand);
            var go88 = LaidOut(new MauBinhBotGame(MauBinhVariants.ScaledScoopsGameId), skill, hand);
            Assert.Equal(hand.Order(), go88.Codes.Order());
            Assert.False(FlatScoopsRules.Rules.IsFouled(sunwin), $"{skill} at Sunwin's: {sunwin}");
            Assert.False(ScaledScoopsRules.Rules.IsFouled(go88), $"{skill} at Go88's: {go88}");
            if (skill != CardBotSkill.Novice)
            {
                Assert.Equal(Codes("Ah Kh Qh Jh Th").Order(), go88.Back.Select(card => card.Code).Order());
            }

            if (skill == CardBotSkill.Baseline)
            {
                Assert.True(ScaledScoopsRules.Rules.IsFouled(sunwin), $"Sunwin's baseline {sunwin} is sound to Go88: the test lost its point.");
            }
        }

        Assert.Equal(MauBinhVariants.ScaledScoopsGameId, new MauBinhBotGame(MauBinhVariants.ScaledScoopsGameId).GameId);
        Assert.Throws<ArgumentOutOfRangeException>(() => new MauBinhBotGame(1004));
    }

    private static Arrangement LaidOut(MauBinhBotGame game, CardBotSkill skill, int[] hand)
    {
        var bot = game.NewPlayer(Me, skill, buyIn: 1_000_000);
        bot.Read(Wire(Deal(hand)));
        var rows = Assert.IsType<CardBotIntent>(bot.Want(Now));
        Assert.Equal(MauBinhWire.Arranged, rows.Command);
        return Arrangement.Of(CodesOf(rows.Body).Select(code => new Card(code)));
    }

    private static MauBinhBotPlayer Bot() => new(Me, FlatScoopsRules.Rules, new BaselineArranger(FlatScoopsRules.Rules), new CryptoRandomSource());

    private static JsonArray Deal(int[] hand) => MauBinhFrames.Deal(hand, [Other, Me]);

    // The bot reads a 602 for who was in it; the rest of it is the client's to play.
    private static JsonArray Finished() =>
        [TableWire.ExtensionResponse, new JsonObject { ["cmd"] = MauBinhWire.Finish, ["ps"] = new JsonArray(new JsonObject { ["uid"] = TableWire.Uid(Other) }, new JsonObject { ["uid"] = TableWire.Uid(Me) }) }];

    private static TableSnapshot Snapshot(TablePhase phase, long owner) => new(
        Stake: 1_000,
        Phase: phase,
        Seats: 4,
        ResultMilliseconds: 7_000,
        Players: [.. new[] { Other, Me }.Select((player, seat) => new TableSeat(player, seat, "player" + player, 1_000_000, IsOwner: player == owner, "1", IsReady: false, Dealt: phase == TablePhase.Playing))]);

    // As the seat receives a frame: the JSON the table encoded, read back.
    private static JsonArray Wire(JsonArray frame) => (JsonArray)JsonNode.Parse(frame.ToJsonString())!;

    private static int[] CodesOf(JsonObject body) => [.. ((JsonArray)JsonNode.Parse(body["cs"]!.ToJsonString())!).Select(node => node!.GetValue<int>())];

    private static int[] Codes(string text) =>
    [
        .. text.Split(' ').Select(card => Card.Of(
            card[..^1] switch { "A" => 14, "K" => 13, "Q" => 12, "J" => 11, "T" => 10, var digits => int.Parse(digits, System.Globalization.CultureInfo.InvariantCulture) },
            card[^1] switch { 's' => Suit.Spades, 'c' => Suit.Clubs, 'd' => Suit.Diamonds, _ => Suit.Hearts }).Code),
    ];
}
