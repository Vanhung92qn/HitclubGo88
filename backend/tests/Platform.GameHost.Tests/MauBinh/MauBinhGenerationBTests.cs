using System.Globalization;
using Games.MauBinh;
using Platform.GameHost.Games.MauBinh;
using Platform.GameHost.Tables;
using Platform.Protocol.MauBinh;
using Platform.Protocol.Tables;
using static Platform.GameHost.Tests.MauBinh.MauBinhKit;

namespace Platform.GameHost.Tests.MauBinh;

/// <summary>
/// A round of Mậu Binh 2004 told on the generation-B wire (docs/cong/go88/HOP-DONG-MAU-BINH.md §7.2, L-M1): a refused declaration is
/// told to its declarer alone as two frames — the words in <c>mgs</c>, then its own 603 of arranging again, which gives the page's two
/// locked buttons back — the second only while the seat still arranges. Everything else a round tells is Sunwin's (MauBinhGameTests).
/// </summary>
public sealed class MauBinhGenerationBTests
{
    private static readonly MauBinhGame GenerationB = new(MauBinhVariants.ScaledScoopsGameId, TableWireKind.GenerationB);
    private static readonly MauBinhGame Sunwin = new(MauBinhVariants.ScaledScoopsGameId, TableWireKind.Sunwin);

    // Seat 0 a dragon, seat 1 thirteen ordinary cards (MauBinhGameTests' deal).
    private const string Dragon = "As 2c 3d 4h 5s | 6s 7c 8d 9h Ts | Jc Qd Kh";
    private const string Plain = "Ad Ac 7d 7h 2s | Ks Kd 9c 8h 3s | Qs Jd 4c";

    private const string Words = """[5,{"cmd":1,"c":600,"mgs":"Báo Binh không thành công!"}]""";

    [Fact]
    public void A_declaration_refused_while_the_seat_arranges_tells_it_the_words_and_its_own_603_of_arranging_again_and_nobody_else()
    {
        var begun = Begun(GenerationB);
        var refused = Step(begun.Next, 1, MauBinhWire.Declare, Codes(Plain));
        Assert.Equal(2, refused.Tell.Length);
        var words = Assert.IsType<Narration.Private>(refused.Tell[0]);
        var again = Assert.IsType<Narration.Private>(refused.Tell[1]);
        Assert.Equal((1, 1), (words.Frame.Seat, again.Frame.Seat));
        Assert.Equal(Words, Decoded(words.Frame.ToWire()));
        Assert.Equal("""[5,{"cmd":603,"uid":"1002","iar":false}]""", FrameAssert.Json(again.Frame.ToWire()));

        // Nothing changes: the same round, its clock kept, the seat still arranging.
        Assert.Same(begun.Next, refused.Next);
        Assert.IsType<ClockRequest.Keep>(refused.Clock);

        // A body that is no hand at all, the same.
        var nothing = Step(begun.Next, 1, MauBinhWire.Declare);
        Assert.Equal([Words, """[5,{"cmd":603,"uid":"1002","iar":false}]"""], nothing.Tell.Select(Json));
    }

    [Fact]
    public void A_declaration_refused_once_the_seat_is_done_tells_it_the_words_alone()
    {
        var begun = Begun(GenerationB);
        var done = Step(begun.Next, 1, MauBinhWire.Arranged, Codes(Plain));
        var refused = Step(done.Next, 1, MauBinhWire.Declare, Codes(Plain));
        var words = Assert.IsType<Narration.Private>(Assert.Single(refused.Tell));
        Assert.Equal(1, words.Frame.Seat);
        Assert.Equal(Words, Decoded(words.Frame.ToWire()));
        Assert.Same(done.Next, refused.Next);

        // A seat whose Mậu Binh was taken is done too: a second declaration is told the words alone.
        var declared = Step(begun.Next, 0, MauBinhWire.Declare, Codes(Dragon));
        Assert.Equal([Words], Step(declared.Next, 0, MauBinhWire.Declare, Codes(Dragon)).Tell.Select(Json));
    }

    [Fact]
    public void Sunwins_wire_tells_a_refused_declaration_its_two_fields_alone_whether_the_seat_arranges_or_is_done()
    {
        var begun = Begun(Sunwin);
        Assert.Equal(["""[5,{"cmd":1,"c":600}]"""], Step(begun.Next, 1, MauBinhWire.Declare, Codes(Plain)).Tell.Select(Json));
        var done = Step(begun.Next, 1, MauBinhWire.Arranged, Codes(Plain));
        Assert.Equal(["""[5,{"cmd":1,"c":600}]"""], Step(done.Next, 1, MauBinhWire.Declare, Codes(Plain)).Tell.Select(Json));
    }

    /// <summary>An accepted declaration, done and arranging again are told on the generation-B wire as on Sunwin's: byte for byte.</summary>
    [Fact]
    public void Every_other_frame_of_a_round_is_sunwins_on_the_generation_b_wire()
    {
        var (genB, sunwin) = (Begun(GenerationB), Begun(Sunwin));
        Assert.Equal(sunwin.Tell.Select(Json), genB.Tell.Select(Json));
        Assert.Equal(Step(sunwin.Next, 0, MauBinhWire.Declare, Codes(Dragon)).Tell.Select(Json), Step(genB.Next, 0, MauBinhWire.Declare, Codes(Dragon)).Tell.Select(Json));
        var (genBDone, sunwinDone) = (Step(genB.Next, 1, MauBinhWire.Arranged, Codes(Plain)), Step(sunwin.Next, 1, MauBinhWire.Arranged, Codes(Plain)));
        Assert.Equal(sunwinDone.Tell.Select(Json), genBDone.Tell.Select(Json));
        Assert.Equal(Step(sunwinDone.Next, 1, MauBinhWire.Rearrange).Tell.Select(Json), Step(genBDone.Next, 1, MauBinhWire.Rearrange).Tell.Select(Json));
    }

    private static RoundStep.Moved Begun(MauBinhGame game) =>
        Assert.IsType<RoundStep.Moved>(game.Deal(
            new DealRequest([new DealtSeat(0, 1001), new DealtSeat(1, 1002)], 1_000, Memory: null),
            new PlannedShuffle(Cards(Dragon), Cards(Plain))).Begin());

    private static RoundStep.Moved Step(ITableRound round, int seat, long command, int[]? cs = null) =>
        Assert.IsType<RoundStep.Moved>(round.Handle(seat, command, Body(command, cs)));

    /// <summary>The frame's wire bytes as its page decodes them: the JSON codec writes the words' letters as \u escapes.</summary>
    private static string Decoded(System.Text.Json.Nodes.JsonArray frame) =>
        System.Text.Json.Nodes.JsonNode.Parse(FrameAssert.Json(frame))!.ToJsonString(
            new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    private static string Json(Narration told) => told switch
    {
        Narration.Private own => Decoded(own.Frame.ToWire()),
        Narration.Public all => FrameAssert.Json(all.Frame.ToWire()),
        Narration.AllExcept rest => rest.Seat.ToString(CultureInfo.InvariantCulture) + ":" + FrameAssert.Json(rest.Frame.ToWire()),
        Narration.Undealt watching => "undealt:" + FrameAssert.Json(watching.Frame.ToWire()),
        _ => throw new InvalidOperationException($"No test reads {told}."),
    };
}
