using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Games.XiTo;
using Platform.Core.Identity;
using Platform.GameHost.Games.XiTo;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Tables;
using Platform.Protocol.XiTo;
using static Platform.GameHost.Tests.XiTo.XiToKit;

namespace Platform.GameHost.Tests.XiTo;

/// <summary>
/// Xì Tố at real tables (docs/THIET-KE-XI-TO.md §7 step 4; contract docs/HOP-DONG-XI-TO.md §5): the real
/// <see cref="TableActor"/> with the fake store of the table stack and a recording socket for every binding. A round played
/// as the client plays it — chips bought, "ready", the countdown, the deal, the cards chosen and turned at once, four
/// streets of bets, an all-in and a side pot, the 804 after the settlement; pages that come back in mid-round and pages that
/// sit down; then rounds by the hundred at random — and after each round everything every socket was told is read:
/// <list type="bullet">
/// <item><b>hidden cards</b>: a socket is told its own two first cards (801, its own row of a 202 that resumes, with
/// <c>fc</c>), cards already face up (802, the rows of an 803 that deals a street, the other rows of a 202) — of a seat
/// that folded never more than it had face up when it folded — and in an 804 the five cards of the seats still in at a
/// showdown only; no frame of any other kind carries a card at all;</item>
/// <item><b>money</b>: what the table handed the store is the rules' outcome of the round's own record (played again
/// here), every coin is where it was (main accounts, stacks and the house together), and the 804 says what the store
/// wrote — each seat's chips, its net, its main balance with its chips;</item>
/// <item><b>non-interference</b>: one round is played twice, input for input, with cards one player never saw changed —
/// another seat's hole card, any card of a street not dealt yet (its own too), a folded seat's cards — and every byte that
/// player's sockets read, in both codecs, is the same until those cards become public.</item>
/// </list>
/// Sunwin's rounds are a golden record too: the SHA-256 of every frame every socket was told and of every settlement with its
/// record, pinned before the host took a second version of Xì Tố (Xì Tố step X2), so that Sunwin's tables play on byte for byte.
/// The rounds at random are played under each version (<see cref="XiToVariants"/>): Sunwin's 7 and Hitclub's and Go88's 2007, which
/// bets from the third card — its street of the antes is the one an 803 opens with no move (no <c>fP</c>), which Sunwin's never does —,
/// and 2007 again on its portals' wire, the generation-B wire, whose frames it also holds to that wire's shape (docs/cong/go88/HOP-DONG-XI-TO.md
/// §4-§9): <c>fP</c> of nobody where no move is to tell, the pots from 1, <c>iw</c>, <c>cs</c> on every row of a running round's 202.
/// </summary>
public sealed class XiToTableRunTests
{
    private const long Stake = 100;
    private const long Balance = 1_000_000;

    /// <summary>The SHA-256 of Sunwin's run (gid 7), taken on the host before step X2; any change to what its sockets read shows here.</summary>
    private const string SunwinRunSha256 = "ddc8e8569e7e6fe95a7ff5286f2f3dc74ee0fd8408b8f970d338acf8a8ff5daf";

    private static readonly TimeSpan Countdown = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan RevealPhase = TimeSpan.FromMilliseconds(12_500);
    private static readonly TimeSpan Turn = TimeSpan.FromSeconds(21);
    private static readonly TimeSpan ResultPhase = TimeSpan.FromMilliseconds(8_500);

    // One deal, three seats, every card named in the order the seat gets it: two at the deal, then one a street.
    //   1001 at seat 0: A♠ 9♣ | 8♠ T♦ J♥ — turns 9♣ up, A♠ in the hole: A J T 9 8, nothing.
    //   1002 at seat 1: K♥ 7♣ | Q♦ 8♣ 9♥ — turns K♥ up, 7♣ in the hole: K Q 9 8 7, nothing.
    //   1003 at seat 2: Q♠ J♣ | 7♥ T♠ A♦ — does not choose: the machine turns J♣ (its lower) up, Q♠ in the hole: A Q J T 7.
    private const string Ace = "A♠ 9♣ 8♠ T♦ J♥";
    private const string King = "K♥ 7♣ Q♦ 8♣ 9♥";
    private const string Queen = "Q♠ J♣ 7♥ T♠ A♦";

    private static async Task<TableWorld> WorldAsync(IRandomSource random, int gameId = XiToVariants.CappedFourStreetsGameId, TableWireKind wire = TableWireKind.Sunwin)
    {
        var world = await TableWorld.CreateAsync(new XiToGame(gameId, wire), Stake, seats: 5, random: random, wire: wire);
        world.Store.StackGames.Add(gameId);
        return world;
    }

    private static IRandomSource Dealing(params string[] seats) => XiToKit.Dealing([.. seats.Select(H)]);

    private static Task BuyAsync(TableWorld world, TestSeat seat, long amount) =>
        world.SayAsync(seat, TableWire.BuyIn, new JsonObject { ["m"] = amount });

    private static JsonObject Reveal(string card) => new() { ["cs"] = (long)C(card) };

    private static JsonObject Raise(long extra) => new() { ["b"] = extra };

    private static long Cmd(JsonNode frame) => frame[1] is JsonObject body && body["cmd"] is JsonValue cmd ? (long)cmd : -1;

    private static long[] Codes(JsonNode? cards) => [.. cards!.AsArray().Select(card => (long)card!)];

    private static long Uid(JsonNode row) => long.Parse(row["uid"]!.GetValue<string>(), CultureInfo.InvariantCulture);

    private static int Told(params TestSeat[] seats) => seats.Sum(seat => seat.Watch.Frames.Count);

    [Fact]
    public async Task A_round_is_bought_into_counted_down_dealt_turned_up_bet_through_four_streets_and_settled_between_the_stacks()
    {
        await using var world = await WorldAsync(Dealing(Ace, King, Queen));
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        var third = await world.SitAsync(1003);
        var viewer = await world.SitAsync(1004);
        Assert.Equal([0, 1, 2, 3], new[] { owner, guest, third, viewer }.Select(seat => seat.Place));
        var total = world.Store.Total;

        // 699: chips bought from the main account, told to the whole table after the commit — m absolute.
        await BuyAsync(world, owner, 5_000);
        await BuyAsync(world, guest, 5_000);
        await BuyAsync(world, third, 1_000);
        Assert.Equal([5_000L, 5_000L, 1_000L], viewer.Watch.Of(TableWire.BuyIn).Select(body => (long)body["m"]!));
        Assert.Equal((995_000L, 5_000L), (world.Store.MainOf(1001), world.Store.StackOf(1001)));

        // Three seats ready: the countdown (800, T in ms); when it runs out the ready seats are dealt — the viewer is not.
        await world.PastQuietAsync();
        await world.ReadyAsync(owner);
        await world.ReadyAsync(guest);
        await world.ReadyAsync(third);
        Assert.Equal(15_000L, (long)viewer.Watch.Of(XiToWire.BettingCountdown)[^1]["T"]!);
        await world.AdvanceAsync(Countdown);

        // 801: each seat its own two cards, nobody else's; the viewer the deal with none.
        Assert.Equal("""{"cmd":801,"cs":[0,33],"lpi":["1001","1002","1003"]}""", Text(Assert.Single(owner.Watch.Of(XiToWire.Deal))));
        Assert.Equal("""{"cmd":801,"cs":[51,25],"lpi":["1001","1002","1003"]}""", Text(Assert.Single(guest.Watch.Of(XiToWire.Deal))));
        Assert.Equal("""{"cmd":801,"cs":[44,41],"lpi":["1001","1002","1003"]}""", Text(Assert.Single(third.Watch.Of(XiToWire.Deal))));
        Assert.Equal("""{"cmd":801,"cs":[],"lpi":["1001","1002","1003"]}""", Text(Assert.Single(viewer.Watch.Of(XiToWire.Deal))));
        Assert.DoesNotContain(viewer.Watch.Of(TableWire.Snapshot), body => (long)body["gS"]! == XiToWire.PlayingState);

        // While the cards are chosen nobody bets, and a seat chooses one of ITS two first cards — refusals to the sender alone.
        await world.SayAsync(guest, XiToWire.Check);
        await world.SayAsync(owner, XiToWire.Reveal, Reveal("K♥"));
        await world.SayAsync(owner, XiToWire.Reveal, Reveal("8♠"));   // its third card: not dealt yet
        Assert.Equal([XiToWords.Revealing], guest.Errors);
        Assert.Equal([XiToWords.BadReveal, XiToWords.BadReveal], owner.Errors);
        Assert.Empty(third.Errors);

        // A choice tells nobody anything; the third seat does not choose.
        var before = Told(owner, guest, third, viewer);
        await world.SayAsync(owner, XiToWire.Reveal, Reveal("9♣"));
        await world.SayAsync(guest, XiToWire.Reveal, Reveal("K♥"));
        await world.AdvanceAsync(RevealPhase - TimeSpan.FromMilliseconds(1));
        Assert.Equal(before, Told(owner, guest, third, viewer));

        // The time to choose is over (the deal's animation, the client's 10 s, a margin): the machine turns up 1003's lower
        // card, J♣, and every card is turned at once — 1002's K♥ last: the best card up bets first.
        await world.AdvanceAsync(TimeSpan.FromMilliseconds(1));
        var turned = """{"cmd":802,"ps":[{"uid":"1001","cs":33},{"uid":"1003","cs":41}],"tP":{"uid":"1002","cs":51}}""";
        Assert.Equal(turned, Text(Assert.Single(viewer.Watch.Of(XiToWire.CardsRevealed))));

        // Street 1 (the ante is its bet): 1002 raises 200, 1003 and 1001 call — the next card goes up to every seat, the
        // bets go into the pot, and 1002 (K♥ Q♦) bets first again.
        await world.SayAsync(owner, XiToWire.Call);
        Assert.Equal([XiToWords.BadReveal, XiToWords.BadReveal, XiToWords.NotYourTurn], owner.Errors);
        await world.SayAsync(guest, XiToWire.Raise, Raise(200));
        await world.SayAsync(third, XiToWire.Call);
        await world.SayAsync(owner, XiToWire.Call);

        // Street 2: 1002 checks, 1003 puts its last 700 in (a raise of everything it has), 1001 and 1002 call.
        await world.SayAsync(guest, XiToWire.Check);
        await world.SayAsync(third, XiToWire.Raise, Raise(700));
        await world.SayAsync(owner, XiToWire.Check);
        Assert.Equal(XiToWords.MustCallOrFold, owner.Errors[^1]);
        await world.SayAsync(owner, XiToWire.Call);
        await world.SayAsync(guest, XiToWire.Call);

        // Street 3: 1003 is all in; 1002 raises 500, 1001 calls. Street 4: both check — the hands are shown.
        await world.SayAsync(guest, XiToWire.Raise, Raise(500));
        await world.SayAsync(owner, XiToWire.Call);
        await world.SayAsync(guest, XiToWire.Check);
        await world.SayAsync(owner, XiToWire.Check);

        Assert.Equal(
        [
            turned,
            """{"cmd":803,"fP":{"uid":"1002","pS":4,"cb":300,"m":4700},"tP":{"uid":"1003"},"mb":300}""",
            """{"cmd":803,"fP":{"uid":"1003","pS":2,"cb":300,"m":700},"tP":{"uid":"1001"},"mb":300}""",
            """{"cmd":803,"fP":{"uid":"1001","pS":2,"cb":300,"m":4700},"ps":[{"uid":"1001","cs":[33,28],"cb":0,"m":4700},{"uid":"1002","cs":[51,46],"cb":0,"m":4700},"""
            + """{"uid":"1003","cs":[41,27],"cb":0,"m":700}],"tP":{"uid":"1002"},"mb":0,"pots":[{"id":0,"m":900}]}""",
            """{"cmd":803,"fP":{"uid":"1002","pS":3,"cb":0,"m":4700},"tP":{"uid":"1003"},"mb":0}""",
            """{"cmd":803,"fP":{"uid":"1003","pS":5,"cb":700,"m":0},"tP":{"uid":"1001"},"mb":700}""",
            """{"cmd":803,"fP":{"uid":"1001","pS":2,"cb":700,"m":4000},"tP":{"uid":"1002"},"mb":700}""",
            """{"cmd":803,"fP":{"uid":"1002","pS":2,"cb":700,"m":4000},"ps":[{"uid":"1001","cs":[33,28,38],"cb":0,"m":4000},{"uid":"1002","cs":[51,46,29],"cb":0,"m":4000},"""
            + """{"uid":"1003","cs":[41,27,36],"cb":0,"m":0}],"tP":{"uid":"1002"},"mb":0,"pots":[{"id":0,"m":3000}]}""",
            """{"cmd":803,"fP":{"uid":"1002","pS":4,"cb":500,"m":3500},"tP":{"uid":"1001"},"mb":500}""",
            """{"cmd":803,"fP":{"uid":"1001","pS":2,"cb":500,"m":3500},"ps":[{"uid":"1001","cs":[33,28,38,43],"cb":0,"m":3500},{"uid":"1002","cs":[51,46,29,35],"cb":0,"m":3500},"""
            + """{"uid":"1003","cs":[41,27,36,2],"cb":0,"m":0}],"tP":{"uid":"1002"},"mb":0,"pots":[{"id":0,"m":3000},{"id":1,"m":1000}]}""",
            """{"cmd":803,"fP":{"uid":"1002","pS":3,"cb":0,"m":3500},"tP":{"uid":"1001"},"mb":0}""",
        ],
        viewer.Watch.Frames.Where(frame => Cmd(frame) is XiToWire.CardsRevealed or XiToWire.Turn).Select(frame => Text(frame[1]!)));

        // Two pots: 3,000 (everybody up to 1003's 1,000) to 1003's A Q J T 7; 1,000 (1001 and 1002 above it) to 1001's
        // A J T 9 8. The rake is 2 % of what each winner took from the others: 2,000 and 500. The stacks alone moved.
        Assert.Equal((4_490L, 3_500L, 2_960L, 50L), (world.Store.StackOf(1001), world.Store.StackOf(1002), world.Store.StackOf(1003), world.Store.HouseRake));
        Assert.Equal((995_000L, 995_000L, 999_000L), (world.Store.MainOf(1001), world.Store.MainOf(1002), world.Store.MainOf(1003)));
        Assert.Equal(total, world.Store.Total);
        var result =
            """{"cmd":804,"fP":{"uid":"1001","pS":3,"cb":0,"m":4490,"mX":-510,"rM":999490,"rh":0,"cs":[0,33,28,38,43]},"ps":"""
            + """[{"uid":"1002","m":3500,"mX":-1500,"rM":998500,"rh":0,"cs":[25,51,46,29,35]},{"uid":"1003","m":2960,"mX":1960,"rM":1001960,"rh":0,"cs":[44,41,27,36,2]}],"pots":"""
            + """[{"id":0,"m":3000,"uid":"1003"},{"id":1,"m":1000,"uid":"1001"}]}""";
        Assert.Equal(result, Text(Assert.Single(viewer.Watch.Of(XiToWire.Finish))));

        // Every seat was told the same public frames; its own deal was the one frame told to it alone.
        foreach (var seat in new[] { owner, guest, third })
        {
            Assert.Equal(
                viewer.Watch.Frames.Where(frame => Cmd(frame) is XiToWire.CardsRevealed or XiToWire.Turn or XiToWire.Finish).Select(Text),
                seat.Watch.Frames.Where(frame => Cmd(frame) is XiToWire.CardsRevealed or XiToWire.Turn or XiToWire.Finish).Select(Text));
        }

        // The result shown, every seat is invited to the next round (204) — its one invitation of the round. (A page buys
        // chips as it sits, the viewer's too; one whose first buy-in is yet to come is invited when its chips are told.)
        await BuyAsync(world, viewer, 1_000);
        var invited = viewer.Watch.Of(TableWire.ReadyInvite).Count;
        await world.AdvanceAsync(ResultPhase);
        Assert.Equal(invited + 1, viewer.Watch.Of(TableWire.ReadyInvite).Count);
        Assert.Equal(0, world.Meter.Sum("tables.command.faults") + world.Meter.Sum("tables.actor.faults"));
        Assert.Empty(world.Ended);
    }

    [Fact]
    public async Task Hitclubs_and_Go88s_round_turns_the_cards_opens_on_the_third_card_takes_a_raise_above_twenty_stakes_and_settles()
    {
        await using var world = await WorldAsync(Dealing(Ace, King, Queen), XiToVariants.UncappedThreeStreetsGameId);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        var third = await world.SitAsync(1003);
        var viewer = await world.SitAsync(1004);
        var total = world.Store.Total;
        await BuyAsync(world, owner, 5_000);
        await BuyAsync(world, guest, 5_000);
        await BuyAsync(world, third, 1_000);
        await world.PastQuietAsync();
        await world.ReadyAsync(owner);
        await world.ReadyAsync(guest);
        await world.ReadyAsync(third);
        await world.AdvanceAsync(Countdown);

        // The same choices as Sunwin's round above: 9♣ and K♥, and the machine turns 1003's J♣. Nobody bets on one card: a check on
        // it is refused, and the cards turned name nobody to bet.
        await world.SayAsync(owner, XiToWire.Reveal, Reveal("9♣"));
        await world.SayAsync(guest, XiToWire.Reveal, Reveal("K♥"));
        await world.AdvanceAsync(RevealPhase);
        await world.SayAsync(owner, XiToWire.Check);
        Assert.Equal([XiToWords.NotYourTurn], owner.Errors);

        // Street 2, the first that bets: 1002 (K♥ Q♦) raises twenty-one stakes — Sunwin's version takes twenty at the most —, 1003
        // calls with its last 900, 1001 calls. Street 3: both check. Street 4: both check — the hands are shown.
        await world.SayAsync(guest, XiToWire.Raise, Raise(2_100));
        await world.SayAsync(third, XiToWire.Call);
        await world.SayAsync(owner, XiToWire.Call);
        await world.SayAsync(guest, XiToWire.Check);
        await world.SayAsync(owner, XiToWire.Check);
        await world.SayAsync(guest, XiToWire.Check);
        await world.SayAsync(owner, XiToWire.Check);
        Assert.Equal([XiToWords.NotYourTurn], owner.Errors);
        Assert.Empty(guest.Errors);

        Assert.Equal(
        [
            """{"cmd":802,"ps":[{"uid":"1001","cs":33},{"uid":"1002","cs":51},{"uid":"1003","cs":41}]}""",
            """{"cmd":803,"ps":[{"uid":"1001","cs":[33,28],"cb":0,"m":4900},{"uid":"1002","cs":[51,46],"cb":0,"m":4900},"""
            + """{"uid":"1003","cs":[41,27],"cb":0,"m":900}],"tP":{"uid":"1002"},"mb":0,"pots":[{"id":0,"m":300}]}""",
            """{"cmd":803,"fP":{"uid":"1002","pS":4,"cb":2100,"m":2800},"tP":{"uid":"1003"},"mb":2100}""",
            """{"cmd":803,"fP":{"uid":"1003","pS":5,"cb":900,"m":0},"tP":{"uid":"1001"},"mb":2100}""",
            """{"cmd":803,"fP":{"uid":"1001","pS":2,"cb":2100,"m":2800},"ps":[{"uid":"1001","cs":[33,28,38],"cb":0,"m":2800},{"uid":"1002","cs":[51,46,29],"cb":0,"m":2800},"""
            + """{"uid":"1003","cs":[41,27,36],"cb":0,"m":0}],"tP":{"uid":"1002"},"mb":0,"pots":[{"id":0,"m":3000},{"id":1,"m":2400}]}""",
            """{"cmd":803,"fP":{"uid":"1002","pS":3,"cb":0,"m":2800},"tP":{"uid":"1001"},"mb":0}""",
            """{"cmd":803,"fP":{"uid":"1001","pS":3,"cb":0,"m":2800},"ps":[{"uid":"1001","cs":[33,28,38,43],"cb":0,"m":2800},{"uid":"1002","cs":[51,46,29,35],"cb":0,"m":2800},"""
            + """{"uid":"1003","cs":[41,27,36,2],"cb":0,"m":0}],"tP":{"uid":"1002"},"mb":0,"pots":[{"id":0,"m":3000},{"id":1,"m":2400}]}""",
            """{"cmd":803,"fP":{"uid":"1002","pS":3,"cb":0,"m":2800},"tP":{"uid":"1001"},"mb":0}""",
        ],
        viewer.Watch.Frames.Where(frame => Cmd(frame) is XiToWire.CardsRevealed or XiToWire.Turn).Select(frame => Text(frame[1]!)));

        // Two pots: 3,000 (everybody up to 1003's 1,000) to 1003's A Q J T 7; 2,400 (1001 and 1002 above it) to 1001's A J T 9 8.
        // The rake is 2 % of what each winner took from the others: 2,000 and 1,200. The stacks alone moved.
        Assert.Equal((5_176L, 2_800L, 2_960L, 64L), (world.Store.StackOf(1001), world.Store.StackOf(1002), world.Store.StackOf(1003), world.Store.HouseRake));
        Assert.Equal(total, world.Store.Total);
        var hold = (HoldRequest)world.Store.Calls.Single(call => call.What == "hold").Request!;
        Assert.Equal((2007, 200), (hold.GameId, hold.RakeBasisPoints));
        var result =
            """{"cmd":804,"fP":{"uid":"1001","pS":3,"cb":0,"m":5176,"mX":176,"rM":1000176,"rh":0,"cs":[0,33,28,38,43]},"ps":"""
            + """[{"uid":"1002","m":2800,"mX":-2200,"rM":997800,"rh":0,"cs":[25,51,46,29,35]},{"uid":"1003","m":2960,"mX":1960,"rM":1001960,"rh":0,"cs":[44,41,27,36,2]}],"pots":"""
            + """[{"id":0,"m":3000,"uid":"1003"},{"id":1,"m":2400,"uid":"1001"}]}""";
        Assert.Equal(result, Text(Assert.Single(viewer.Watch.Of(XiToWire.Finish))));
        foreach (var seat in new[] { owner, guest, third })
        {
            Assert.Equal(
                viewer.Watch.Frames.Where(frame => Cmd(frame) is XiToWire.CardsRevealed or XiToWire.Turn or XiToWire.Finish).Select(Text),
                seat.Watch.Frames.Where(frame => Cmd(frame) is XiToWire.CardsRevealed or XiToWire.Turn or XiToWire.Finish).Select(Text));
        }

        Assert.Equal(0, world.Meter.Sum("tables.command.faults") + world.Meter.Sum("tables.actor.faults"));
    }

    [Fact]
    public async Task A_page_that_comes_back_in_mid_round_reads_its_own_cards_hole_first_and_a_page_that_sits_down_reads_none()
    {
        await using var world = await WorldAsync(Dealing(Ace, King, Queen));
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        var third = await world.SitAsync(1003);
        await BuyAsync(world, owner, 5_000);
        await BuyAsync(world, guest, 5_000);
        await BuyAsync(world, third, 1_000);
        await world.PastQuietAsync();
        await world.ReadyAsync(owner);
        await world.ReadyAsync(guest);
        await world.ReadyAsync(third);
        await world.AdvanceAsync(Countdown);
        await world.SayAsync(guest, XiToWire.Reveal, Reveal("K♥"));

        // A player who sits down while the cards are chosen watches (the owner, 2026-11-02): nobody's card is face up yet —
        // not even the one 1002 chose, turned for everybody at once by 802 —, no hole card, nobody in turn.
        var late = await world.SitAsync(1004);
        var whileChosen = Assert.Single(late.Watch.Of(TableWire.Snapshot));
        Assert.Equal(4L, (long)whileChosen["gS"]!);
        Assert.Null(whileChosen["re"]);
        Assert.All(whileChosen["ps"]!.AsArray(), row => Assert.True(row!["cs"] is null && row["fc"] is null, $"a card in the row of {row["uid"]}"));
        Assert.Equal(0L, (long)whileChosen["rmT"]!);

        // 1001 comes back before it chose: re 1, its two cards as dealt, no fc (its page opens the choice again), nobody's
        // cards in another row — not even which card 1002 chose; nobody is in turn.
        owner = await world.RejoinAsync(owner);
        var choosing = Assert.Single(owner.Watch.Of(TableWire.Snapshot));
        Assert.Equal((4L, 1L, 0L), ((long)choosing["gS"]!, (long)choosing["re"]!, (long)choosing["rmT"]!));
        Assert.Equal([0L, 33L], Codes(choosing["ps"]![0]!["cs"]));
        Assert.Null(choosing["ps"]![0]!["fc"]);
        Assert.All(choosing["ps"]!.AsArray().Skip(1), row => Assert.True(row!["cs"] is null && row["fc"] is null));

        // 1002 comes back after it chose: its hole card first, named in fc, then its card face up.
        guest = await world.RejoinAsync(guest);
        var chosen = Assert.Single(guest.Watch.Of(TableWire.Snapshot));
        Assert.Equal([25L, 51L], Codes(chosen["ps"]![1]!["cs"]));
        Assert.Equal(25L, (long)chosen["ps"]![1]!["fc"]!);
        Assert.True(chosen["ps"]![0]!["cs"] is null && chosen["ps"]![2]!["cs"] is null);

        await world.SayAsync(owner, XiToWire.Reveal, Reveal("9♣"));
        await world.SayAsync(third, XiToWire.Reveal, Reveal("J♣"));
        await world.SayAsync(guest, XiToWire.Raise, Raise(200));
        await world.SayAsync(third, XiToWire.Call);
        await world.SayAsync(owner, XiToWire.Call);

        // Street 2, 1002 to act: 1003 comes back — its hole card and its three cards dealt so far in its own row, the
        // others' cards face up in theirs and nothing more, 1002 in turn (pS 6) with a full bar (the street's card
        // animation and the margin are the server's), the pot of street 1.
        third = await world.RejoinAsync(third);
        var resumed = Assert.Single(third.Watch.Of(TableWire.Snapshot));
        var rows = resumed["ps"]!.AsArray();
        Assert.Equal((4L, 1L, 20_000L, 0L), ((long)resumed["gS"]!, (long)resumed["re"]!, (long)resumed["rmT"]!, (long)resumed["mb"]!));
        Assert.Equal([44L, 41L, 27L], Codes(rows[2]!["cs"]));
        Assert.Equal(44L, (long)rows[2]!["fc"]!);
        Assert.Equal([33L, 28L], Codes(rows[0]!["cs"]));
        Assert.Equal([51L, 46L], Codes(rows[1]!["cs"]));
        Assert.True(rows[0]!["fc"] is null && rows[1]!["fc"] is null);
        Assert.Equal((6L, 0L), ((long)rows[1]!["pS"]!, (long)rows[0]!["pS"]!));
        Assert.Equal("""[{"id":0,"m":900}]""", Text(resumed["pots"]!));

        // The watcher comes back now: its 202 shows the round as everybody sees it — every seat's cards face up in its row
        // and no hole card anywhere (no fc), 1002 in turn with its bar, the pot of street 1 —, and it buys its chips.
        late = await world.RejoinAsync(late);
        var drawn = Assert.Single(late.Watch.Of(TableWire.Snapshot));
        Assert.Equal(4L, (long)drawn["gS"]!);
        Assert.Null(drawn["re"]);
        var watched = drawn["ps"]!.AsArray();
        Assert.DoesNotContain(watched, row => row!["fc"] is not null);
        Assert.Equal([33L, 28L], Codes(watched[0]!["cs"]));
        Assert.Equal([51L, 46L], Codes(watched[1]!["cs"]));
        Assert.Equal([41L, 27L], Codes(watched[2]!["cs"]));
        Assert.Null(watched[3]!["cs"]);
        Assert.Equal(6L, (long)watched[1]!["pS"]!);
        Assert.InRange((long)drawn["rmT"]!, 1, 20_000);
        Assert.Equal("""[{"id":0,"m":900}]""", Text(drawn["pots"]!));
        await BuyAsync(world, late, 1_000);
        Assert.Equal(1_000L, world.Store.StackOf(1004));

        // A seat of the round may not leave it.
        Assert.False((await world.LeaveAsync(owner)).Answer.Left);
        Assert.Equal(0, world.Meter.Sum("tables.command.faults") + world.Meter.Sum("tables.actor.faults"));
    }

    /// <summary>
    /// A seat that folded keeps on the table the cards it had face up when it folded — and no other: its hole card and the
    /// cards of the streets it never played reach nobody, a page that comes back included (docs/HOP-DONG-XI-TO.md §5: "lá
    /// của ghế úp: lá ngửa đã lộ giữ nguyên; tẩy và lá chưa chia không bao giờ").
    /// </summary>
    [Fact]
    public async Task A_seat_that_folded_shows_a_page_that_comes_back_only_the_cards_it_had_face_up_when_it_folded()
    {
        await using var world = await WorldAsync(Dealing(Ace, King, Queen));
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        var third = await world.SitAsync(1003);
        await BuyAsync(world, owner, 5_000);
        await BuyAsync(world, guest, 5_000);
        await BuyAsync(world, third, 1_000);
        await world.PastQuietAsync();
        await world.ReadyAsync(owner);
        await world.ReadyAsync(guest);
        await world.ReadyAsync(third);
        await world.AdvanceAsync(Countdown);
        await world.SayAsync(owner, XiToWire.Reveal, Reveal("9♣"));
        await world.SayAsync(guest, XiToWire.Reveal, Reveal("K♥"));
        await world.SayAsync(third, XiToWire.Reveal, Reveal("J♣"));

        // Street 1: everybody checks. Street 2 (K♥ Q♦ up): 1002 folds; 1003 and 1001 check — street 3 is dealt to them two.
        await world.SayAsync(guest, XiToWire.Check);
        await world.SayAsync(third, XiToWire.Check);
        await world.SayAsync(owner, XiToWire.Check);
        await world.SayAsync(guest, XiToWire.Fold);
        await world.SayAsync(third, XiToWire.Check);
        await world.SayAsync(owner, XiToWire.Check);
        Assert.Equal(
            """{"cmd":803,"fP":{"uid":"1001","pS":3,"cb":0,"m":4900},"ps":[{"uid":"1001","cs":[33,28,38],"cb":0,"m":4900},{"uid":"1003","cs":[41,27,36],"cb":0,"m":900}],"tP":{"uid":"1003"},"mb":0,"pots":[{"id":0,"m":300}]}""",
            Text(owner.Watch.Of(XiToWire.Turn)[^1]));

        // 1001 comes back: 1002's row shows K♥ Q♦, what it had face up when it folded — not its 8♣ of street 3, never dealt.
        owner = await world.RejoinAsync(owner);
        var other = Assert.Single(owner.Watch.Of(TableWire.Snapshot))["ps"]![1]!;
        Assert.Equal(1L, (long)other["pS"]!);
        Assert.Equal([51L, 46L], Codes(other["cs"]));

        // 1002 comes back: its own row is its hole card and the cards it had face up — not a card of a street it never played.
        guest = await world.RejoinAsync(guest);
        var own = Assert.Single(guest.Watch.Of(TableWire.Snapshot))["ps"]![1]!;
        Assert.Equal(25L, (long)own["fc"]!);
        Assert.Equal([25L, 51L, 46L], Codes(own["cs"]));
        Assert.Equal(0, world.Meter.Sum("tables.command.faults") + world.Meter.Sum("tables.actor.faults"));
    }

    // ---- Non-interference: the same round twice, with cards one player never saw changed.

    private static readonly long[] Players = [1001, 1002, 1003, 1004];

    /// <summary>One input to the table: a command, a page that comes back, time that passes.</summary>
    private delegate Task Act(TableWorld world, Dictionary<long, List<TestSeat>> seats);

    private static Act Say(long player, long command, JsonObject? body = null) => (world, seats) => world.SayAsync(seats[player][^1], command, body);

    private static Act Back(long player) => async (world, seats) => seats[player].Add(await world.RejoinAsync(seats[player][^1]));

    private static Act Wait(TimeSpan by) => (world, _) => world.AdvanceAsync(by);

    /// <summary>
    /// The round of <see cref="A_round_is_bought_into_counted_down_dealt_turned_up_bet_through_four_streets_and_settled_between_the_stacks"/>
    /// — an all-in, a side pot, a showdown —, with pages coming back at every stage (before and after their choice, in each
    /// street, the viewer too) and the machine's choice and move. Built anew for each run: a command's body is the run's own.
    /// </summary>
    private static Act[] ShowdownScript(string guestTurnsUp) =>
    [
        Say(1001, TableWire.Ready), Say(1002, TableWire.Ready), Say(1003, TableWire.Ready), Wait(Countdown),
        Say(1001, XiToWire.Reveal, Reveal("9♣")),
        Say(1002, XiToWire.Reveal, Reveal(guestTurnsUp)),
        Back(1001),                                         // chose; 1002 chose too, nobody is told what
        Back(1003),                                         // has not chosen
        Back(1004),                                         // the viewer
        Wait(RevealPhase),                                  // the machine turns 1003's lower card up: the 802
        Say(1002, XiToWire.Raise, Raise(200)),
        Say(1003, XiToWire.Call),
        Back(1002),
        Say(1001, XiToWire.Call),                           // street 2
        Say(1002, XiToWire.Check),
        Say(1003, XiToWire.Raise, Raise(700)),              // all in
        Back(1001),
        Say(1001, XiToWire.Call),
        Say(1002, XiToWire.Call),                           // street 3
        Back(1004),
        Say(1002, XiToWire.Raise, Raise(500)),
        Back(1003),
        Say(1001, XiToWire.Call),                           // street 4
        Say(1002, XiToWire.Check),
        Back(1001),
        Back(1002),
        Wait(Turn + TimeSpan.FromSeconds(3)),               // the machine checks for 1001: the showdown, the 804
        Wait(ResultPhase),
    ];

    /// <summary>1002 folds in street 2 with K♥ Q♦ up; 1001 and 1003 play on to a showdown; pages come back in streets 3 and 4.</summary>
    private static Act[] FoldScript() =>
    [
        Say(1001, TableWire.Ready), Say(1002, TableWire.Ready), Say(1003, TableWire.Ready), Wait(Countdown),
        Say(1001, XiToWire.Reveal, Reveal("9♣")),
        Say(1002, XiToWire.Reveal, Reveal("K♥")),
        Say(1003, XiToWire.Reveal, Reveal("J♣")),           // the 802
        Say(1002, XiToWire.Call),                           // nothing to call: a check
        Say(1003, XiToWire.Check),
        Say(1001, XiToWire.Check),                          // street 2
        Say(1002, XiToWire.Fold),
        Back(1002),
        Say(1003, XiToWire.Check),
        Say(1001, XiToWire.Check),                          // street 3: 1001 and 1003
        Back(1001),
        Back(1002),
        Back(1004),
        Say(1003, XiToWire.Check),
        Say(1001, XiToWire.Check),                          // street 4
        Back(1003),
        Back(1002),
        Say(1003, XiToWire.Check),
        Say(1001, XiToWire.Check),                          // the showdown, the 804
        Wait(ResultPhase),
    ];

    /// <summary>A run: every socket of every player, and how many frames each had been told before each input.</summary>
    /// <param name="Settled">The round was settled: after the moment the changed cards are public, a run's inputs may no longer fit it.</param>
    private sealed record Played(Dictionary<long, List<RecordingWatch>> Sockets, List<Dictionary<(long Player, int Socket), int>> Before, bool Settled);

    private static async Task<Played> PlayAsync(string[] deal, Act[] script, int gameId = XiToVariants.CappedFourStreetsGameId, TableWireKind wire = TableWireKind.Sunwin)
    {
        await using var world = await WorldAsync(Dealing(deal), gameId, wire);
        var seats = new Dictionary<long, List<TestSeat>>();
        foreach (var player in Players)
        {
            seats[player] = [await world.SitAsync(player)];
        }

        await BuyAsync(world, seats[1001][0], 5_000);
        await BuyAsync(world, seats[1002][0], 5_000);
        await BuyAsync(world, seats[1003][0], 1_000);
        await world.PastQuietAsync();

        var before = new List<Dictionary<(long Player, int Socket), int>>();
        foreach (var act in script)
        {
            before.Add(Counted(seats));
            await act(world, seats);
        }

        before.Add(Counted(seats));
        Assert.Equal(0, world.Meter.Sum("tables.command.faults") + world.Meter.Sum("tables.actor.faults"));
        return new Played(
            seats.ToDictionary(seat => seat.Key, seat => seat.Value.Select(socket => socket.Watch).ToList()),
            before,
            world.Store.Calls.Count(call => call.What == "settle") == 1);

        static Dictionary<(long Player, int Socket), int> Counted(Dictionary<long, List<TestSeat>> seats) =>
            seats.SelectMany(seat => seat.Value.Select((socket, index) => (Key: (seat.Key, index), socket.Watch.Frames.Count))).ToDictionary(told => told.Key, told => told.Count);
    }

    /// <summary>
    /// The first input after which the changed cards are public: 1 — the 802 (a choice); 2 to 4 — the 803 that deals that
    /// street; 5 — the 804 (a hole card). Any 804 ends the comparison: from it on, the round's end is told. 0: never — every
    /// frame of the run is compared.
    /// </summary>
    private static int PublicFrom(Played played, int visible)
    {
        bool Public(JsonNode frame) => Cmd(frame) switch
        {
            XiToWire.CardsRevealed => visible == 1,
            XiToWire.Turn => frame[1]!["ps"] is JsonArray rows && rows[0]!["cs"]!.AsArray().Count >= visible && visible is >= 2 and <= 4,
            XiToWire.Finish => visible != 0,
            _ => false,
        };

        for (var input = 0; input < played.Before.Count - 1; input++)
        {
            foreach (var ((player, socket), count) in played.Before[input + 1])
            {
                var watch = played.Sockets[player][socket];
                var from = played.Before[input].GetValueOrDefault((player, socket));
                if (watch.Frames.Skip(from).Take(count - from).Any(Public))
                {
                    return input;
                }
            }
        }

        Assert.True(visible == 0, $"The cards changed (public from {visible}) never became public in the run: the variant tests nothing.");
        return played.Before.Count - 1;
    }

    /// <summary>
    /// The deal of the scripted round (<see cref="Ace"/>, <see cref="King"/>, <see cref="Queen"/>) and the same round with
    /// cards changed that <paramref name="player"/> never saw by then; every byte its sockets read up to the moment those
    /// cards become public is the same, in both codecs. The cards that change keep every card face up before that moment
    /// and every choice — the machine's too (a seat that does not choose turns its LOWER card up: its hole card stays the
    /// higher) — so the round is played the same until then.
    /// </summary>
    [Theory]
    // Another seat's hole card: public in the 804 only, the showdown's.
    [InlineData(1001, "A♠ 9♣ 8♠ T♦ J♥", "K♥ A♥ Q♦ 8♣ 9♥", "K♠ J♣ 7♥ T♠ A♦", "showdown", 5)]
    [InlineData(1002, "A♣ 9♣ 8♠ T♦ J♥", "K♥ 7♣ Q♦ 8♣ 9♥", "K♠ J♣ 7♥ T♠ A♦", "showdown", 5)]
    [InlineData(1003, "K♣ 9♣ 8♠ T♦ J♥", "K♥ 8♦ Q♦ 8♣ 9♥", "Q♠ J♣ 7♥ T♠ A♦", "showdown", 5)]
    [InlineData(1004, "A♣ 9♣ 8♠ T♦ J♥", "K♥ A♥ Q♦ 8♣ 9♥", "K♠ J♣ 7♥ T♠ A♦", "showdown", 5)]
    // The cards of a street not dealt yet — the player's own too: public in the 803 that deals it.
    [InlineData(1001, "A♠ 9♣ 8♠ T♦ J♠", "K♥ 7♣ Q♦ 8♣ 9♠", "Q♠ J♣ 7♥ T♠ A♥", "showdown", 4)]
    [InlineData(1002, "A♠ 9♣ 8♠ T♥ Q♥", "K♥ 7♣ Q♦ 8♥ K♣", "Q♠ J♣ 7♥ T♣ A♣", "showdown", 3)]
    [InlineData(1003, "A♣ 9♣ 7♠ T♥ Q♥", "K♥ A♥ 9♦ 8♥ K♣", "Q♠ J♣ J♠ T♣ K♦", "showdown", 2)]
    [InlineData(1004, "A♣ 9♣ 7♠ T♥ Q♥", "K♥ A♥ 9♦ 8♥ K♣", "K♠ J♣ J♠ T♣ K♦", "showdown", 2)]
    // Which card a seat chose: nobody's business until the 802 — a page that comes back in between included.
    [InlineData(1001, Ace, King, Queen, "other choice", 1)]
    [InlineData(1003, Ace, King, Queen, "other choice", 1)]
    [InlineData(1004, Ace, King, Queen, "other choice", 1)]
    // A seat that folded: its hole card and the cards of the streets it never played are never public — the 804 included.
    [InlineData(1001, Ace, "K♥ A♥ Q♦ K♣ K♦", Queen, "fold", 0)]
    [InlineData(1003, Ace, "K♥ A♥ Q♦ K♣ K♦", Queen, "fold", 0)]
    [InlineData(1004, Ace, "K♥ A♥ Q♦ K♣ K♦", Queen, "fold", 0)]
    public async Task Whatever_the_cards_a_player_never_saw_its_sockets_read_the_same_bytes_until_they_are_public(
        long player, string first, string second, string third, string script, int visible)
    {
        Act[] Script(bool changed) => script switch
        {
            "showdown" => ShowdownScript("K♥"),
            "other choice" => ShowdownScript(changed ? "7♣" : "K♥"),
            "fold" => FoldScript(),
            _ => throw new ArgumentOutOfRangeException(nameof(script)),
        };

        var original = await PlayAsync([Ace, King, Queen], Script(changed: false));
        var changed = await PlayAsync([first, second, third], Script(changed: true));
        Assert.True(original.Settled, "The scripted round was not settled.");

        // The variant keeps what the player saw at the deal: its own two first cards.
        if (player != 1004)
        {
            var own = (int)(player - 1001);
            Assert.Equal(H(new[] { Ace, King, Queen }[own])[..2], H(new[] { first, second, third }[own])[..2]);
        }

        var cut = PublicFrom(original, visible);
        Assert.Equal(cut, PublicFrom(changed, visible));

        // Socket by socket, frame by frame, both codecs: the same bytes up to the moment the cards are public.
        var compared = 0;
        for (var socket = 0; socket < original.Sockets[player].Count; socket++)
        {
            var told = original.Before[cut].GetValueOrDefault((player, socket));
            var a = original.Sockets[player][socket];
            Assert.True(changed.Sockets[player].Count > socket && changed.Sockets[player][socket].Frames.Count >= told, $"socket {socket} of {player} was told less");
            var b = changed.Sockets[player][socket];
            for (var index = 0; index < told; index++)
            {
                Assert.True(
                    a.Bytes[index].AsSpan().SequenceEqual(b.Bytes[index]) && a.JsonBytes[index].AsSpan().SequenceEqual(b.JsonBytes[index]),
                    $"frame {index} of socket {socket} of {player} changed with cards it never saw:{Environment.NewLine}{Text(a.Frames[index])}{Environment.NewLine}{Text(b.Frames[index])}");
                compared++;
            }
        }

        // The check saw what it claims: the player's deal, the comings back, the bets — and the runs DID differ for somebody.
        Assert.True(compared >= (visible == 1 ? 6 : 12), $"{player} was compared on {compared} frames");
        Assert.True(original.Sockets[player].Count >= 2, $"{player} never came back");
        Assert.Contains(Players, other => Enumerable.Range(0, original.Sockets[other].Count).Any(socket =>
            changed.Sockets[other].Count <= socket
            || !original.Sockets[other][socket].Bytes.Select(Convert.ToHexString).SequenceEqual(changed.Sockets[other][socket].Bytes.Select(Convert.ToHexString))));
    }

    /// <summary>
    /// Hitclub's and Go88's round (2007) on their wire: 1001 turns 9♣ up, 1002 K♥, the machine 1003's J♣; the third card opens the betting
    /// on the 803 of nobody (L-X1); everybody checks the three streets down to the showdown. Pages come back while the cards are chosen
    /// (1003 before its choice: <c>fc:-1</c>), in each street, the viewer too.
    /// </summary>
    private static Act[] GenerationBScript() =>
    [
        Say(1001, TableWire.Ready), Say(1002, TableWire.Ready), Say(1003, TableWire.Ready), Wait(Countdown),
        Say(1001, XiToWire.Reveal, Reveal("9♣")),
        Back(1001),                                         // chose; nobody is told what
        Back(1003),                                         // has not chosen: fc -1
        Back(1004),                                         // the viewer
        Say(1002, XiToWire.Reveal, Reveal("K♥")),
        Wait(RevealPhase),                                  // the machine turns 1003's J♣: the 802, and the 803 of the third card
        Say(1002, XiToWire.Check),                          // street 2: K♥ Q♦ opens
        Say(1003, XiToWire.Check),
        Back(1001),
        Say(1001, XiToWire.Check),
        Say(1002, XiToWire.Check),                          // street 3: K♥ Q♦ 8♣
        Back(1004),
        Back(1001),
        Say(1003, XiToWire.Check),
        Say(1001, XiToWire.Check),
        Back(1002),                                         // street 4: J♣ 7♥ T♠ A♦ opens
        Say(1003, XiToWire.Check),
        Say(1001, XiToWire.Check),
        Say(1002, XiToWire.Check),                          // the showdown, the 804
        Wait(ResultPhase),
    ];

    /// <summary>
    /// NON-INTERFERENCE on the generation-B wire (docs/cong/go88/HOP-DONG-XI-TO.md §12): the round of <see cref="GenerationBScript"/>
    /// played twice, input for input, with cards a seat (1001) and the viewer (1004) never saw changed — the other seats' hole cards, public
    /// in the 804; the cards of the last street, the seat's own too, public in the 803 that deals it — and every byte their sockets read,
    /// in both codecs, is the same until then. Where the cards turn public is counted in streets dealt, not in cards seen: a frame that told
    /// a card a street early could not move the line it is held to.
    /// </summary>
    [Theory]
    [InlineData(Ace, "K♥ A♥ Q♦ 8♣ 9♥", "K♠ J♣ 7♥ T♠ A♦", 5)]                // 1002's and 1003's hole cards
    [InlineData("A♠ 9♣ 8♠ T♦ J♠", "K♥ 7♣ Q♦ 8♣ 9♠", "Q♠ J♣ 7♥ T♠ A♥", 4)]  // every seat's fifth card, 1001's own too
    public async Task On_the_generation_b_wire_the_cards_a_player_never_saw_change_no_byte_it_reads_until_they_are_public(string first, string second, string third, int visible)
    {
        var original = await PlayAsync([Ace, King, Queen], GenerationBScript(), XiToVariants.UncappedThreeStreetsGameId, TableWireKind.GenerationB);
        var changed = await PlayAsync([first, second, third], GenerationBScript(), XiToVariants.UncappedThreeStreetsGameId, TableWireKind.GenerationB);
        Assert.True(original.Settled && changed.Settled, "The scripted round was not settled.");

        var cut = StreetsDealtFrom(original, visible);
        Assert.Equal(cut, StreetsDealtFrom(changed, visible));
        foreach (var player in new long[] { 1001, 1004 })
        {
            var compared = 0;
            for (var socket = 0; socket < original.Sockets[player].Count; socket++)
            {
                var told = original.Before[cut].GetValueOrDefault((player, socket));
                var (a, b) = (original.Sockets[player][socket], changed.Sockets[player][socket]);
                Assert.True(b.Frames.Count >= told, $"socket {socket} of {player} was told less");
                for (var index = 0; index < told; index++)
                {
                    Assert.True(
                        a.Bytes[index].AsSpan().SequenceEqual(b.Bytes[index]) && a.JsonBytes[index].AsSpan().SequenceEqual(b.JsonBytes[index]),
                        $"frame {index} of socket {socket} of {player} changed with cards it never saw:{Environment.NewLine}{Text(a.Frames[index])}{Environment.NewLine}{Text(b.Frames[index])}");
                    compared++;
                }
            }

            // The check saw what it claims: the player's frames up to the line, and pages that came back — the 202s of the wire.
            Assert.True(compared >= 12, $"{player} was compared on {compared} frames");
            Assert.True(original.Sockets[player].Count >= 3, $"{player} came back {original.Sockets[player].Count - 1} times");
        }

        // The runs DID differ, from the line on.
        Assert.Contains(Players, other => Enumerable.Range(0, original.Sockets[other].Count).Any(socket =>
            !original.Sockets[other][socket].JsonBytes.Select(Convert.ToHexString).SequenceEqual(changed.Sockets[other][socket].JsonBytes.Select(Convert.ToHexString))));
    }

    /// <summary>
    /// The first input after which the cards of <paramref name="visible"/> are public under 2007: 2 to 4 — the 803 that deals that street, the
    /// (visible − 1)-th 803 with <c>ps</c> of the round; 5 — the 804.
    /// </summary>
    private static int StreetsDealtFrom(Played played, int visible)
    {
        var streets = 0;
        for (var input = 0; input < played.Before.Count - 1; input++)
        {
            var told = played.Before[input + 1]
                .SelectMany(socket => played.Sockets[socket.Key.Player][socket.Key.Socket].Frames.Skip(played.Before[input].GetValueOrDefault(socket.Key)).Take(socket.Value - played.Before[input].GetValueOrDefault(socket.Key)))
                .ToList();
            if (told.Any(frame => Cmd(frame) == XiToWire.Turn && frame[1]!["ps"] is JsonArray))
            {
                streets++;
            }

            if (visible == 5 ? told.Any(frame => Cmd(frame) == XiToWire.Finish) : streets == visible - 1)
            {
                return input;
            }
        }

        throw new Xunit.Sdk.XunitException($"The cards of {visible} never turned public in the run.");
    }

    // ---- Rounds at random.

    /// <summary>Tables played at random; each plays <see cref="RoundsATable"/> rounds.</summary>
    private const int Tables = 120;

    private const int RoundsATable = 4;

    [Theory]
    [InlineData(XiToVariants.CappedFourStreetsGameId, TableWireKind.Sunwin)]
    [InlineData(XiToVariants.UncappedThreeStreetsGameId, TableWireKind.Sunwin)]
    [InlineData(XiToVariants.UncappedThreeStreetsGameId, TableWireKind.GenerationB)]
    public async Task Rounds_at_random_tell_each_socket_only_the_cards_it_may_see_and_pay_what_the_rules_say(int gameId, TableWireKind wire)
    {
        var seen = new Dictionary<string, int>();
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (var table = 0; table < Tables; table++)
        {
            await using var run = await RandomTable.OpenAsync(20261028 + table, seen, digest, gameId, wire);
            await run.PlayAsync(RoundsATable);
        }

        // The run reached what it is meant to reach — under Hitclub's and Go88's version, streets opened by no move and raises
        // above Sunwin's cap of twenty stakes too.
        Assert.True(seen.GetValueOrDefault("round") >= Tables * 2, $"{seen.GetValueOrDefault("round")} rounds settled");
        string[] versions = gameId == XiToVariants.UncappedThreeStreetsGameId ? ["opened by no move", "above twenty stakes"] : ["opened on the cards turned"];
        string[] roads =
        [
            "showdown", "alone", "side pot", "all in", "dealt out", "street 4", "machine", "machine reveal", "resume", "resume while choosing",
            "resume after a fold", "viewer joined", "refused", "top-up", .. versions,
            .. wire == TableWireKind.GenerationB ? ["cs on every row", "empty cs", "empty cs on 200", "fc -1", "won row", "lost row", "pots from 1"] : Array.Empty<string>(),
        ];
        foreach (var what in roads)
        {
            Assert.True(seen.GetValueOrDefault(what) > 0, $"no table saw a {what}");
        }

        Assert.Equal(0, seen.GetValueOrDefault(gameId == XiToVariants.UncappedThreeStreetsGameId ? "opened on the cards turned" : "opened by no move"));
        if (gameId == XiToVariants.CappedFourStreetsGameId)
        {
            var actual = Convert.ToHexStringLower(digest.GetHashAndReset());
            Assert.True(actual == SunwinRunSha256, $"Sunwin's tables hash to {actual} over {seen.GetValueOrDefault("round")} rounds, frozen {SunwinRunSha256}");
        }
    }

    /// <summary>What a round's record says each player was dealt, chose, folded and showed: what every frame of the round is held to.</summary>
    private sealed class RoundTruth
    {
        /// <summary>Each player's five cards, in the order it got them.</summary>
        public Dictionary<long, long[]> Cards { get; } = [];

        public Dictionary<long, long> Revealed { get; } = [];

        public Dictionary<long, long> Hole { get; } = [];

        /// <summary>The street a player folded in: the number of cards it had face up then, and keeps.</summary>
        public Dictionary<long, int> FoldedIn { get; } = [];

        /// <summary>The five cards each seat still in at a showdown showed, the hole card first.</summary>
        public Dictionary<long, long[]> Shown { get; } = [];

        /// <summary>The cards a player had face up in <paramref name="street"/>: the one it turned, then one a street.</summary>
        public long[] UpCards(long player, int street) => [Revealed[player], .. Cards[player].Skip(Deal.DealtFirst).Take(street - 1)];

        /// <summary>The most cards a player may show face up: as many as it had when it folded, four otherwise.</summary>
        public int MostFaceUp(long player) => FoldedIn.TryGetValue(player, out var street) ? street : Round.Streets;
    }

    /// <summary>One table of the random run, and its checks.</summary>
    private sealed class RandomTable : IAsyncDisposable
    {
        private readonly TableWorld _world;
        private readonly Random _random;
        private readonly Dictionary<string, int> _seen;
        private readonly IncrementalHash _digest;
        private readonly XiToVariant _variant;
        private readonly TableWireKind _wire;
        private readonly Dictionary<long, TestSeat> _current = [];
        private readonly List<(long Player, TestSeat Seat)> _sockets = [];
        private readonly Dictionary<RecordingWatch, int> _scanned = [];
        private long _total;
        private long _nextPlayer = 2_000;

        private RandomTable(TableWorld world, Random random, Dictionary<string, int> seen, IncrementalHash digest, XiToVariant variant, TableWireKind wire)
        {
            _world = world;
            _random = random;
            _seen = seen;
            _digest = digest;
            _variant = variant;
            _wire = wire;
            _total = world.Store.Total;
        }

        private bool GenerationB => _wire == TableWireKind.GenerationB;

        public static async Task<RandomTable> OpenAsync(int seed, Dictionary<string, int> seen, IncrementalHash digest, int gameId, TableWireKind wire)
        {
            var random = new Random(seed);
            var world = await WorldAsync(new SeededDraws(seed), gameId, wire);
            var table = new RandomTable(world, random, seen, digest, XiToVariants.Of(gameId), wire);
            for (var i = 2 + random.Next(world.Places - 1); i > 0; i--)
            {
                await table.SitAsync();
            }

            return table;
        }

        public async Task PlayAsync(int rounds)
        {
            await _world.PastQuietAsync();

            for (var round = 0; round < rounds && !Closed; round++)
            {
                await TopUpAsync();
                await PlayRoundAsync();
            }

            // A table ends only when everybody has left it — the machine played for every seat of a round — never for a fault.
            Assert.Equal(0, _world.Meter.Sum("tables.command.faults") + _world.Meter.Sum("tables.actor.faults"));
            Assert.All(_world.Ended, ended => Assert.False(ended.Fenced));
            Assert.True(_world.Ended.Count == 0 || _world.Table.Glance.Seated.IsEmpty, "The table ended with seats in it.");
            if (Closed)
            {
                Saw("emptied");
            }
        }

        public ValueTask DisposeAsync() => _world.DisposeAsync();

        private void Saw(string what) => _seen[what] = _seen.GetValueOrDefault(what) + 1;

        private async Task SitAsync()
        {
            var player = ++_nextPlayer;
            var seat = await _world.TrySitAsync(player, Balance);

            // The world funds the player whether it found a place or not.
            _total += Balance;
            if (seat is not null)
            {
                _current[player] = seat;
                _sockets.Add((player, seat));
            }
        }

        /// <summary>Seats the table took away — a round played by the machine alone, a seat idle or short too long — are gone from the run.</summary>
        private void Prune()
        {
            foreach (var player in _current.Keys.Where(player => !_world.Table.Glance.Seated.Contains(player)).ToList())
            {
                _current.Remove(player);
                Saw("taken away");
            }
        }

        private bool Closed => _world.Table.Glance.Closed;

        private async Task TopUpAsync()
        {
            Prune();
            while (_current.Count < 2 && !Closed)
            {
                await SitAsync();
            }

            await _world.PastQuietAsync();
            foreach (var (player, seat) in _current.ToList())
            {
                var chips = _world.Store.StackOf(player);
                if (chips < Stake * 2 || _random.Next(8) == 0)
                {
                    await BuyAsync(_world, seat, Stake * (10 + _random.Next(60)));
                    if (_world.Store.StackOf(player) > chips)
                    {
                        Saw("top-up");
                    }
                }
            }
        }

        private int Settled => _world.Store.Calls.Count(call => call.What == "settle");

        // Deals told: an 801 to any socket the run ever had.
        private int Dealt => _sockets.Sum(socket => socket.Seat.Watch.Of(XiToWire.Deal).Count);

        private async Task PlayRoundAsync()
        {
            Prune();
            if (Closed)
            {
                return;
            }

            await _world.PastQuietAsync();
            var settledBefore = Settled;
            var dealtBefore = Dealt;
            foreach (var seat in _current.Values.ToList())
            {
                if (_random.Next(6) != 0)
                {
                    await _world.ReadyAsync(seat);
                }
            }

            await _world.AdvanceAsync(Countdown);
            if (Dealt == dealtBefore)
            {
                // Fewer than two seats were ready with chips: no round.
                await ScanAsync(round: null);
                return;
            }

            for (var step = 0; step < 400 && Settled == settledBefore; step++)
            {
                await ActAsync();
            }

            Assert.True(Settled == settledBefore + 1, "The round did not end:\n" + string.Join('\n', _sockets[0].Seat.Watch.Frames.TakeLast(40).Select(Text)));
            Saw("round");
            var settle = (SettleRequest)_world.Store.Calls.Last(call => call.What == "settle").Request!;
            var hold = (HoldRequest)_world.Store.Calls.Last(call => call.What == "hold" && ((HoldRequest)call.Request!).RoundId == settle.RoundId).Request!;
            await ScanAsync((settle, hold));
            await _world.AdvanceAsync(ResultPhase);
        }

        // The cards the player's pages were dealt last: what it may choose from.
        private JsonArray? FirstCardsOf(long player) =>
            _sockets.Where(socket => socket.Player == player).SelectMany(socket => socket.Seat.Watch.Of(XiToWire.Deal)).LastOrDefault()?["cs"]?.AsArray();

        // The seat in turn, by the last 802 or 803 a current page read.
        private long? InTurn() =>
            _current.Values
                .Select(seat => seat.Watch.Frames.LastOrDefault(frame => Cmd(frame) is XiToWire.CardsRevealed or XiToWire.Turn))
                .LastOrDefault(frame => frame is not null)?[1]?["tP"]?["uid"]?.GetValue<string>() is { } uid
                ? long.Parse(uid, CultureInfo.InvariantCulture)
                : null;

        private async Task ActAsync()
        {
            Prune();
            if (_current.Count == 0)
            {
                await _world.AdvanceAsync(Turn);
                return;
            }

            var roll = _random.Next(100);
            var players = _current.Keys.ToList();
            var player = players[_random.Next(players.Count)];
            if (roll < 12)
            {
                await _world.AdvanceAsync(Turn);
            }
            else if (roll < 17)
            {
                _current[player] = await _world.RejoinAsync(_current[player]);
                _sockets.Add((player, _current[player]));
            }
            else if (roll < 19 && !Closed && _world.Table.Glance.Seated.Length < _world.Places)
            {
                await SitAsync();
                Saw("viewer joined");
            }
            else if (roll < 32)
            {
                // A choice of the card to turn up: mostly one of the player's own two, now and then any code at all.
                var cards = FirstCardsOf(player);
                var code = cards is { Count: > 0 } && _random.Next(5) != 0 ? (long)cards[_random.Next(cards.Count)]! : _random.Next(52);
                await _world.SayAsync(_current[player], XiToWire.Reveal, new JsonObject { ["cs"] = code });
            }
            else
            {
                // Mostly the seat in turn, by the last frame its page read; any seat otherwise.
                if (InTurn() is { } turn && _random.Next(10) < 8 && _current.ContainsKey(turn))
                {
                    player = turn;
                }

                var (command, body) = _random.Next(6) switch
                {
                    0 => (XiToWire.Raise, new JsonObject { ["b"] = Stake * _random.Next(0, 26) }),
                    1 => (XiToWire.Fold, new JsonObject()),
                    2 => (XiToWire.Check, new JsonObject()),
                    _ => (XiToWire.Call, new JsonObject()),
                };
                await _world.SayAsync(_current[player], command, body);
            }
        }

        /// <summary>Every frame told since the last scan, to every socket the run ever had — after a round, with its truth.</summary>
        private async Task ScanAsync((SettleRequest Settle, HoldRequest Hold)? round)
        {
            await Task.CompletedTask;
            RoundTruth? truth = null;
            if (round is { } told)
            {
                truth = Truth(told.Settle, told.Hold);
                _digest.AppendData(Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture,
                    $"round {told.Settle.RoundId} game {told.Hold.GameId} hold {told.Hold.Hold} collected {told.Settle.Collected} rake {told.Settle.Rake} {string.Join(' ', told.Settle.Seats.Select(seat => $"{seat.Seat}:{seat.Net}:{seat.Rake}"))} record {told.Settle.RecordFormat}:{Convert.ToHexStringLower(told.Settle.Record.Span)}\n")));
            }

            foreach (var (player, seat) in _sockets)
            {
                var frames = seat.Watch.Frames;
                for (var at = _scanned.GetValueOrDefault(seat.Watch); at < frames.Count; at++)
                {
                    _digest.AppendData(seat.Watch.JsonBytes[at]);
                    Scan(player, frames[at], truth);
                }

                _scanned[seat.Watch] = frames.Count;
            }
        }

        /// <summary>
        /// The round's record, played again under the rules step by step: the table handed the store the rules' outcome of
        /// it, no coin was made or lost, and what each player was dealt, chose, folded and showed.
        /// </summary>
        private RoundTruth Truth(SettleRequest settle, HoldRequest hold)
        {
            // The round is of the table's version, and is played again under its rules.
            Assert.Equal((_variant.GameId, _variant.RakeBasisPoints), (hold.GameId, hold.RakeBasisPoints));
            var record = XiToRoundTranscript.Decode(settle.Record.Span, _variant.Rules);
            var state = Round.Start(record.Setup).State;
            var foldedIn = new Dictionary<int, int>();
            foreach (var step in record.Steps)
            {
                if (step.Kind == StepKind.Raise && step.Extra > Stake * 20)
                {
                    Saw("above twenty stakes");
                }

                var result = step.Kind switch
                {
                    StepKind.RevealTimeout => Round.RevealTimeout(state),
                    StepKind.Reveal => Round.Reveal(state, step.Seat, step.Card!.Value.Code),
                    StepKind.Raise => Round.Apply(state, step.Seat, Move.Raise(step.Extra), step.ByMachine),
                    StepKind.Check => Round.Apply(state, step.Seat, Move.Check, step.ByMachine),
                    StepKind.Call => Round.Apply(state, step.Seat, Move.Call, step.ByMachine),
                    StepKind.Fold => Round.Apply(state, step.Seat, Move.Fold, step.ByMachine),
                    _ => throw new Xunit.Sdk.XunitException($"A step of kind {step.Kind}."),
                };
                Assert.True(result.Accepted, $"The record's step {step} is refused by the rules: {result.Refusal}.");
                if (step.Kind == StepKind.Fold)
                {
                    foldedIn[step.Seat] = state.Street;
                }

                state = result.State;
            }

            var outcome = state.Outcome!;
            Assert.Equal(outcome.Seats.Select(seat => (seat.Seat, seat.Net, seat.RakePaid)), record.Replay().Outcome!.Seats.Select(seat => (seat.Seat, seat.Net, seat.RakePaid)));

            // The hands shown are those of the seats still in at the end, when two or more were: never a seat that folded.
            var stillIn = state.Seats.Where(seat => !seat.Folded).Select(seat => seat.Seat).ToList();
            IEnumerable<int> showing = stillIn.Count >= 2 ? stillIn : [];
            Assert.Equal(showing, outcome.Shown.Select(hand => hand.Seat));
            Assert.Equal(outcome.Seats.Select(seat => (seat.Seat, seat.Net, seat.RakePaid)), settle.Seats.Select(seat => (seat.Seat, seat.Net, seat.Rake)));
            Assert.Equal((outcome.Collected, outcome.Rake), (settle.Collected, settle.Rake));
            Assert.Equal(_total, _world.Store.Total);

            var playerOf = hold.Seats.ToDictionary(seat => seat.Seat, seat => seat.PlayerId);
            var truth = new RoundTruth();
            foreach (var seat in state.Seats)
            {
                var player = playerOf[seat.Seat];
                truth.Cards[player] = [.. seat.Cards.Select(card => (long)card.Code)];
                truth.Revealed[player] = seat.Revealed!.Value.Code;
                truth.Hole[player] = seat.Hole!.Value.Code;
                if (foldedIn.TryGetValue(seat.Seat, out var street))
                {
                    truth.FoldedIn[player] = street;
                }
            }

            foreach (var hand in outcome.Shown)
            {
                var player = playerOf[hand.Seat];
                truth.Shown[player] = [.. hand.Cards.Select(card => (long)card.Code)];

                // A hand shown is the seat's hole card, then its cards face up in the order they came: all five dealt.
                long[] laid = [truth.Hole[player], .. truth.UpCards(player, Round.Streets)];
                Assert.Equal(laid, truth.Shown[player]);
            }

            Saw(outcome.Showdown ? "showdown" : "alone");
            if (outcome.Showdown && state.Street < Round.Streets)
            {
                Saw("dealt out");
            }

            if (outcome.Pots.Length > 1)
            {
                Saw("side pot");
            }

            if (settle.Seats.Any(seat => seat.MachineTurns > 0))
            {
                Saw("machine");
            }

            if (record.Steps.Any(step => step.Kind == StepKind.RevealTimeout))
            {
                Saw("machine reveal");
            }

            return truth;
        }

        private void Scan(long receiver, JsonNode frame, RoundTruth? truth)
        {
            if (frame[1] is not JsonObject body)
            {
                return;
            }

            var text = Text(frame);
            switch (Cmd(frame))
            {
                case XiToWire.Deal:
                    // The receiver's own two first cards — none for a page that watches.
                    Assert.NotNull(truth);
                    long[] dealt = truth.Cards.TryGetValue(receiver, out var own) ? [own[0], own[1]] : [];
                    Assert.Equal(dealt, Codes(body["cs"]));
                    break;
                case XiToWire.CardsRevealed:
                    // Every seat's card turned up: the one it chose, or the machine for it. Who bets first is named (tP) only
                    // under a version that bets on the cards turned.
                    Assert.NotNull(truth);
                    var turned = body["ps"]!.AsArray().Append(body["tP"]).OfType<JsonObject>().ToList();
                    Assert.Equal(truth.Revealed.Keys.Order(), turned.Select(Uid).Order());
                    Assert.All(turned, row => Assert.Equal(truth.Revealed[Uid(row)], (long)row["cs"]!));
                    if (body["tP"] is not null)
                    {
                        Assert.Equal(1, _variant.Rules.FirstBettingStreet);
                        Saw("opened on the cards turned");
                    }

                    break;
                case XiToWire.Turn:
                    Assert.NotNull(truth);
                    if (body["ps"] is JsonArray street)
                    {
                        // A street dealt: each seat still in, with every card it has face up — never its hole card, never a
                        // card of a street to come, never a seat that folded before it.
                        var dealtStreet = 0;
                        foreach (var row in street)
                        {
                            var cards = Codes(row!["cs"]);
                            Assert.Equal(truth.UpCards(Uid(row), cards.Length), cards);
                            Assert.True(cards.Length <= truth.MostFaceUp(Uid(row)), $"an 803 deals street {cards.Length} to {Uid(row)}, which folded before it: {text}");
                            Saw($"street {cards.Length}");
                            dealtStreet = cards.Length;
                        }

                        // No move closed the street before it only when it is the first a version bets in after the cards turned:
                        // Sunwin's never (its 803 always has fP), Hitclub's and Go88's the third card's — and that one always. The
                        // generation-B wire says so with fP of nobody, never without fP.
                        var noMove = GenerationB ? Assert.IsType<JsonObject>(body["fP"])["uid"]!.GetValue<string>() == "" : body["fP"] is null;
                        Assert.True(
                            noMove == (dealtStreet == _variant.Rules.FirstBettingStreet && dealtStreet > 1),
                            $"an 803 deals street {dealtStreet} of game {_variant.GameId} {(noMove ? "with no move" : "after a move")}: {text}");
                        if (noMove)
                        {
                            Assert.True(!GenerationB || Text(body["fP"]!) == """{"uid":""}""", $"fP of nobody is that and nothing more: {text}");
                            Saw("opened by no move");
                        }

                        Pots(body["pots"]!);
                    }
                    else
                    {
                        Assert.DoesNotContain("\"cs\"", text, StringComparison.Ordinal);
                        Assert.DoesNotContain("\"fc\"", text, StringComparison.Ordinal);
                        Assert.NotNull(body["fP"]);
                    }

                    if ((long?)body["fP"]?["pS"] == (long)XiToSeatStatus.AllIn)
                    {
                        Saw("all in");
                    }

                    break;
                case TableWire.Snapshot:
                    var viewing = (long)body["gS"]! == XiToWire.PlayingState;
                    if (body["pots"] is JsonArray potsSoFar)
                    {
                        Pots(potsSoFar);
                    }

                    foreach (var row in body["ps"]!.AsArray().OfType<JsonObject>())
                    {
                        var uid = Uid(row);
                        if (GenerationB)
                        {
                            // Its player's face; while a round is viewed every row has cs, an array, empty when it has nothing to draw — and a
                            // seat dealt in that comes back before its choice names its hole card -1 (L-X6).
                            Assert.Equal(AvatarNames.Of(AvatarNames.IdFor(uid, null)), (string)row["a"]!);
                            if (viewing)
                            {
                                Assert.IsType<JsonArray>(row["cs"]);
                                Saw("cs on every row");
                                if (row["cs"]!.AsArray().Count == 0)
                                {
                                    Assert.Null(row["fc"]);
                                    Saw("empty cs");
                                    continue;
                                }
                            }
                            else
                            {
                                Assert.Null(row["cs"]);
                            }

                            if (row["fc"] is { } notChosen && (long)notChosen == -1)
                            {
                                Assert.NotNull(truth);
                                Assert.True(uid == receiver && (long?)body["re"] == 1, $"a 202 to {receiver} says {uid} has not chosen");
                                long[] dealtFirst = [truth.Cards[uid][0], truth.Cards[uid][1]];
                                Assert.Equal(dealtFirst, Codes(row["cs"]));
                                Saw("fc -1");
                                Saw("resume while choosing");
                                continue;
                            }
                        }

                        if (row["fc"] is { } hole)
                        {
                            // The receiver's own row as it comes back: its hole card first, named, then its cards face up.
                            Assert.NotNull(truth);
                            Assert.True(uid == receiver && (long?)body["re"] == 1, $"a 202 to {receiver} names the hole card of {uid}");
                            Assert.Equal(truth.Hole[uid], (long)hole);
                            var cards = Codes(row["cs"]);
                            long[] mine = [truth.Hole[uid], .. truth.UpCards(uid, cards.Length - 1)];
                            Assert.Equal(mine, cards);
                            Assert.True(cards.Length - 1 <= truth.MostFaceUp(uid), $"a 202 to {uid} shows it cards of streets it folded before: {text}");
                            Saw("resume");
                        }
                        else if (row["cs"] is { } cards && uid == receiver && (long?)body["re"] == 1)
                        {
                            // Before it chose: its two first cards, as dealt.
                            Assert.NotNull(truth);
                            long[] first = [truth.Cards[uid][0], truth.Cards[uid][1]];
                            Assert.Equal(first, Codes(cards));
                            Saw("resume while choosing");
                        }
                        else if (row["cs"] is { } up)
                        {
                            // Another seat: the cards it has face up — of a seat that folded, those it had then.
                            Assert.NotNull(truth);
                            var shown = Codes(up);
                            Assert.Equal(truth.UpCards(uid, shown.Length), shown);
                            Assert.True(shown.Length <= truth.MostFaceUp(uid), $"a 202 to {receiver} shows {uid}'s cards of streets it folded before: {text}");
                        }

                        if ((long)row["pS"]! == (long)XiToSeatStatus.Fold)
                        {
                            Saw("resume after a fold");
                        }
                    }

                    break;
                case XiToWire.Finish:
                    Assert.NotNull(truth);
                    Pots(body["pots"]!);
                    if (GenerationB)
                    {
                        // fP always; of nobody only when no move ended the round, every seat dealt in then a row of ps.
                        var last = Assert.IsType<JsonObject>(body["fP"]);
                        if (last["uid"]!.GetValue<string>() == "")
                        {
                            Assert.Equal("""{"uid":""}""", Text(last));
                            Assert.Equal(truth.Cards.Keys.Order(), body["ps"]!.AsArray().Select(row => Uid(row!)).Order());
                            Saw("fP of nobody");
                        }
                    }

                    foreach (var row in body["ps"]!.AsArray().Append(body["fP"]).OfType<JsonObject>().Where(row => row["uid"]!.GetValue<string>() != ""))
                    {
                        var uid = Uid(row);
                        if (GenerationB)
                        {
                            // Won or lost: its net above 0. No label above 8.
                            Assert.Equal((long)row["mX"]! > 0, (bool)row["iw"]!);
                            Assert.True(row["rh"] is null || (long)row["rh"]! <= 8, $"an 804 labels {uid} {row["rh"]}: {text}");
                            Saw((bool)row["iw"]! ? "won row" : "lost row");
                        }
                        else
                        {
                            Assert.Null(row["iw"]);
                        }

                        if (row["cs"] is { } cards)
                        {
                            Assert.True(truth.Shown.ContainsKey(uid), $"an 804 shows the hand of {uid}, which was not shown down: {text}");
                            Assert.Equal(truth.Shown[uid], Codes(cards));
                            Assert.NotNull(row["rh"]);
                        }
                        else
                        {
                            Assert.False(truth.Shown.ContainsKey(uid));
                            Assert.Null(row["rh"]);
                        }

                        // What the store wrote: the chips after, the main balance with the chips.
                        Assert.Equal(_world.Store.StackOf(uid), (long)row["m"]!);
                        Assert.Equal(_world.Store.MainOf(uid) + _world.Store.StackOf(uid), (long)row["rM"]!);
                    }

                    break;
                case TableWire.Error:
                    Saw("refused");
                    break;
                case TableWire.SeatChange when GenerationB && body["p"] is JsonObject joined && joined["cs"] is JsonArray { Count: 0 }:
                    // 200 carries the seat's row of a 202 (TableFrames.SeatJoined): while a round is viewed, on generation B that row's
                    // cs is the empty array — no card.
                    Saw("empty cs on 200");
                    Assert.DoesNotContain("\"fc\"", text, StringComparison.Ordinal);
                    Assert.Equal(2, text.Split("\"cs\"").Length);
                    break;
                default:
                    Assert.DoesNotContain("\"cs\"", text, StringComparison.Ordinal);
                    Assert.DoesNotContain("\"fc\"", text, StringComparison.Ordinal);
                    break;
            }
        }

        // The pots of a frame count from 0 on Sunwin's wire, from 1 on the generation-B wire (its page takes id − 1 for a pot's place).
        private void Pots(JsonNode pots)
        {
            var first = GenerationB ? 1 : 0;
            Assert.Equal(Enumerable.Range(first, pots.AsArray().Count).Select(id => (long)id), pots.AsArray().Select(pot => (long)pot!["id"]!));
            if (GenerationB && pots.AsArray().Count > 0)
            {
                Saw("pots from 1");
            }
        }
    }
}
