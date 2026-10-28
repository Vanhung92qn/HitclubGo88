using System.Text.Json.Nodes;
using Games.Phom;
using Platform.GameHost.CardBots;
using Platform.GameHost.Games.Phom;
using Platform.Protocol.Phom;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.CardBots;

/// <summary>
/// A Phỏm bot made of the frames its seat is told (docs/THIET-KE-BOT-GAME-BAI.md §4.2, §5.5): the frames are built by the
/// server's own frame builders and travel as JSON, as the seat receives them; what the bot wants is what a client would send
/// — "ready" as a guest, the start as the owner; on its turn one move at a time: a dry win declared, eat when the server says
/// it may, draw otherwise, then throw one card — <c>{cs: code}</c>, one number.
/// </summary>
public sealed class PhomBotPlayerTests
{
    private const long Me = 9;
    private const long Other = 7;
    private static readonly DateTimeOffset Now = new(2026, 10, 28, 9, 0, 0, TimeSpan.Zero);

    // A♠ 2♠ 3♠ 5♣ 5♦ 9♥ J♥ K♦ Q♣ — a run, a pair and odd cards; and the tenth card of the seat that plays first, 7♥.
    private static readonly int[] Nine = [0, 4, 8, 17, 18, 35, 43, 50, 45];
    private static readonly int[] Ten = [.. Nine, 27];

    // A♠ 5♠ 9♠ K♠ 2♣ 6♣ 10♣ 3♦ 7♦ — no meld and no cạ: a dry win.
    private static readonly int[] Dry = [0, 16, 32, 48, 5, 21, 37, 10, 26];

    [Fact]
    public void A_guest_says_ready_and_an_owner_starts_once_every_other_seat_is_ready()
    {
        var guest = Bot();
        guest.Read(Wire(TableFrames.Snapshot(Snapshot(owner: Other))));
        Assert.Equal("ready", Assert.IsType<CardBotIntent>(guest.Want(Now)).Key);

        var owner = Bot();
        owner.Read(Wire(TableFrames.Snapshot(Snapshot(owner: Me))));
        Assert.Null(owner.Want(Now));
        owner.Read(Wire(TableFrames.Ready(Other)));
        Assert.Equal("start", Assert.IsType<CardBotIntent>(owner.Want(Now)).Key);
    }

    [Fact]
    public void Playing_first_with_ten_cards_it_throws_one_card_as_one_number_and_not_on_anybody_elses_turn()
    {
        var bot = Bot();
        bot.Read(Wire(PhomFrames.Deal(new PhomDeal(Ten, FirstPlayerId: Me, [Other, Me], MayDeclare: false))));
        Assert.True(bot.InRound);

        var thrown = Assert.IsType<CardBotIntent>(bot.Want(Now));
        Assert.Equal(PhomWire.Discard, thrown.Command);
        var card = thrown.Body["cs"]!.GetValue<int>();
        Assert.Contains(card, Ten);
        bot.Sent(thrown, Now);
        Assert.Null(bot.Want(Now.AddSeconds(1)));

        bot.Read(Wire(PhomFrames.Turn(Me, card, Other)));
        Assert.Null(bot.Want(Now.AddSeconds(2)));
    }

    [Fact]
    public void On_its_turn_it_eats_when_the_server_says_it_may_and_draws_otherwise_then_throws()
    {
        var eater = Bot();
        eater.Read(Wire(PhomFrames.Deal(new PhomDeal(Nine, FirstPlayerId: Other, [Other, Me], MayDeclare: false))));
        Assert.Null(eater.Want(Now));
        eater.Read(Wire(PhomFrames.Turn(Other, 12, Me, mayEat: true)));
        Assert.Equal(PhomWire.Eat, Assert.IsType<CardBotIntent>(eater.Want(Now)).Command);

        var drawer = Bot();
        drawer.Read(Wire(PhomFrames.Deal(new PhomDeal(Nine, FirstPlayerId: Other, [Other, Me], MayDeclare: false))));
        drawer.Read(Wire(PhomFrames.Turn(Other, 51, Me, mayEat: false)));
        var draw = Assert.IsType<CardBotIntent>(drawer.Want(Now));
        Assert.Equal(PhomWire.Draw, draw.Command);
        drawer.Sent(draw, Now);
        drawer.Read(Wire(PhomFrames.DrawnToDrawer(Me, 27, noMeld: false, new PhomHints([], [], []))));

        // Drawn: the highest card out of a meld goes — the king of diamonds.
        var thrown = Assert.IsType<CardBotIntent>(drawer.Want(Now.AddSeconds(1)));
        Assert.Equal((PhomWire.Discard, 50), (thrown.Command, thrown.Body["cs"]!.GetValue<int>()));
    }

    [Fact]
    public void A_dry_win_is_declared_before_any_move_whoever_is_to_act()
    {
        var bot = Bot();
        bot.Read(Wire(PhomFrames.Deal(new PhomDeal(Dry, FirstPlayerId: Other, [Other, Me], MayDeclare: true))));
        Assert.Equal(PhomWire.Declare, Assert.IsType<CardBotIntent>(bot.Want(Now)).Command);
    }

    private static PhomBotPlayer Bot() => new(Me, new BaselineBrain(), new CryptoShuffleSource());

    private static TableSnapshot Snapshot(long owner) => new(
        Stake: 1_000,
        Phase: TablePhase.Waiting,
        Seats: 4,
        ResultMilliseconds: 5_000,
        Players: [.. new[] { Other, Me }.Select((player, seat) => new TableSeat(player, seat, "player" + player, 1_000_000, IsOwner: player == owner, "1", IsReady: false))]);

    // As the seat receives a frame: the JSON the table encoded, read back.
    private static JsonArray Wire(JsonArray frame) => (JsonArray)JsonNode.Parse(frame.ToJsonString())!;
}
