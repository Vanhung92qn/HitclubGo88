using System.Text.Json.Nodes;
using Games.MauBinh;
using Platform.GameHost.Realtime.Dialects;
using Platform.Protocol.MauBinh;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests;

/// <summary>
/// Mậu Binh's frames on the generation-B wire (Hitclub, Go88; docs/cong/go88/HOP-DONG-MAU-BINH.md), in JSON — the only codec of its
/// client —, beside Sunwin's: the client's gid 4 is 2004; a refused declaration carries its words; the table's 202 draws that wire's
/// rows (<c>As</c>, <c>pi</c>, no avatar) and keeps Mậu Binh's own <c>gS</c> 1 / 4 / 5 — the table frame's "4 for a running round"
/// never touches them (§4); and no frame carries what the page's "new arranging" reads (<c>nArr</c>, <c>fPNArr</c>, <c>aCs</c>,
/// <c>aiCs</c>) nor a 602 row's <c>hsc</c>, <c>dn</c> or <c>nbSCs</c> (§8.1, §10, D4). Every other byte is Sunwin's (MauBinhFramesTests).
/// </summary>
public sealed class MauBinhGenerationBFramesTests
{
    private const TableWireKind GenerationB = TableWireKind.GenerationB;

    private static readonly int[] Hand = [6, 18, 34, 42, 50, 44, 45, 11, 25, 28, 0, 13, 23];

    // What the generation-B page reads that no frame of ours may carry (D4): its "new arranging" in a 202, and in a 602 a row's hsc, dn
    // and nbSCs (a 202 row's dn is the seat's name, the table frame's).
    private static readonly string[] NeverInSnapshot = ["nArr", "fPNArr", "ps.aCs", "ps.aiCs"];
    private static readonly string[] NeverInResult = ["ps.hsc", "ps.dn", "ps.nbSCs", "nArr", "fPNArr", "ps.aCs", "ps.aiCs"];

    private static readonly TableSnapshot Playing = new(
        Stake: 1_000,
        TablePhase.Playing,
        Seats: 4,
        ResultMilliseconds: 7_000,
        [
            new TableSeat(1001, Seat: 0, "p1", 500_000, IsOwner: true, "Avatar3", IsReady: false, Dealt: true),
            new TableSeat(1002, Seat: 1, "p2", 300_000, IsOwner: false, "Avatar7", IsReady: false, Dealt: true),
            new TableSeat(1003, Seat: 2, "p3", 200_000, IsOwner: false, "Avatar9", IsReady: false, Dealt: false),
        ],
        Wire: GenerationB);

    private static readonly MauBinhSeatState[] States =
        [new(1001, Dealt: true, Done: true), new(1002, Dealt: true, Done: false), new(1003, Dealt: false, Done: false)];

    /// <summary>D1: the generation-B wire names Mậu Binh 2004 by the client's 4 and never reaches Sunwin's 4; Sunwin's never reaches 2004.</summary>
    [Fact]
    public void The_generation_b_wire_names_mau_binh_2004_by_the_clients_4_and_sunwins_wire_never_reaches_2004()
    {
        var genB = SocketDialects.SimmsJsonTables;
        Assert.Equal(MauBinhVariants.ScaledScoopsGameId, genB.CanonicalOf(MauBinhWire.GameId));
        Assert.Equal(MauBinhWire.GameId, genB.ClientOf(MauBinhVariants.ScaledScoopsGameId));
        Assert.Null(genB.CanonicalOf(MauBinhVariants.ScaledScoopsGameId));
        Assert.Null(genB.ClientOf(MauBinhVariants.FlatScoopsGameId));

        var sunwin = SocketDialects.SunwinTables;
        Assert.Equal(MauBinhVariants.FlatScoopsGameId, sunwin.CanonicalOf(MauBinhWire.GameId));
        Assert.Null(sunwin.CanonicalOf(MauBinhVariants.ScaledScoopsGameId));
        Assert.Null(sunwin.ClientOf(MauBinhVariants.ScaledScoopsGameId));
    }

    /// <summary>
    /// D2 (L-M1): the generation-B page shows a <c>cmd 1</c> by its <c>mgs</c> alone (MainGameViewModel.ts:165-176 of Go88): the refusal
    /// carries the words Sunwin's page says of itself (AloneBinhMessageManager.ts:146). Sunwin's wire keeps its two fields.
    /// </summary>
    [Fact]
    public void A_refused_declaration_carries_its_words_on_the_generation_b_wire_and_is_sunwins_two_fields_on_sunwins()
    {
        // As the page decodes the wire's bytes: the JSON codec writes the words' letters as \u escapes.
        var genB = MauBinhFrames.DeclareRefused(GenerationB);
        Assert.Equal("""[5,{"cmd":1,"c":600,"mgs":"Báo Binh không thành công!"}]""", Decoded(genB));
        Assert.Equal("Báo Binh không thành công!", (string)JsonNode.Parse(FrameAssert.Json(genB))![1]!["mgs"]!);

        Assert.Equal("""[5,{"cmd":1,"c":600}]""", Text(MauBinhFrames.DeclareRefused(TableWireKind.Sunwin)));
        Assert.Equal(FrameAssert.Hex(MauBinhFrames.DeclareRefused()), FrameAssert.Hex(MauBinhFrames.DeclareRefused(TableWireKind.Sunwin)));
        Assert.Throws<ArgumentOutOfRangeException>(() => MauBinhFrames.DeclareRefused((TableWireKind)7));
    }

    /// <summary>
    /// D3: the table's 202 on the generation-B wire, waiting, arranging and showing a result: every row has <c>As</c>, <c>pi</c> and an
    /// avatar of the client's own (<c>a: ""</c>; HOP-DONG-BAN-CHOI.md §3.3); <c>gS</c> is Mậu Binh's 1, 4 and 5 — never moved by the
    /// table frame's own number for a running round (§4) —; and no row carries a card but the result's.
    /// </summary>
    [Fact]
    public void The_tables_202_draws_the_generation_b_rows_and_keeps_mau_binhs_own_gS_1_4_and_5()
    {
        var waiting = Playing with { Phase = TablePhase.Waiting, CountdownMilliseconds = 4_200, Players = [.. Playing.Players.Select(p => p with { Dealt = false })] };
        var told = new[]
        {
            (State: 1L, Frame: MauBinhFrames.TableSnapshot(waiting)),
            (State: 4L, Frame: MauBinhFrames.TableSnapshot(Playing)),
            (State: 4L, Frame: MauBinhFrames.WatchSnapshot(Playing, States, 41_500)),
            (State: 5L, Frame: MauBinhFrames.TableSnapshot(Playing with { Phase = TablePhase.Waiting, Result = Result(), ResultLeftMilliseconds = 9_000 })),
        };
        foreach (var (state, frame) in told)
        {
            var payload = (JsonObject)frame[1]!;
            Assert.Equal(state, (long)payload["gS"]!);
            Assert.False(payload.ContainsKey("re"));
            Assert.All(payload["ps"]!.AsArray(), row =>
            {
                var seat = row!.AsObject();
                Assert.Equal("{}", seat["As"]!.ToJsonString());
                Assert.NotNull(seat["pi"]);
                Assert.False(seat.ContainsKey("cs"));
            });
            Assert.Equal(["Avatar3", "Avatar7", "Avatar9"], payload["ps"]!.AsArray().Select(row => (string)row!["a"]!));
            AssertNeverSent(frame, NeverInSnapshot);
        }

        // The result phase replays the 602 everybody read; the waiting table's rows are not dealt in.
        Assert.Equal(9_000L, (long)told[3].Frame[1]!["rmT"]!);
        Assert.Equal(MauBinhWire.Finish, (long)told[3].Frame[1]!["fi"]!["cmd"]!);
        Assert.All(told[0].Frame[1]!["ps"]!.AsArray(), row => Assert.False((bool)row!["pi"]!));

        // Sunwin's wire, the same table: no As, its own avatars.
        var sunwin = (JsonObject)MauBinhFrames.TableSnapshot(Playing with { Wire = TableWireKind.Sunwin })[1]!;
        Assert.Equal(4L, (long)sunwin["gS"]!);
        Assert.All(sunwin["ps"]!.AsArray(), row => Assert.False(row!.AsObject().ContainsKey("As")));
        Assert.Equal("Avatar3", (string)sunwin["ps"]![0]!["a"]!);
    }

    /// <summary>
    /// A seat back in the round it arranges (§9): <c>gS</c> 4, <c>re: true</c> — the page resumes on any truthy value (MauBinhController.ts:349)
    /// —, the generation-B rows, and the receiver's rows in its own row alone; never the page's "new arranging" fields.
    /// </summary>
    [Fact]
    public void A_seat_comes_back_with_gS_4_re_true_and_its_own_rows_in_its_row_alone_on_the_generation_b_rows()
    {
        var frame = MauBinhFrames.ResumeSnapshot(Playing, new MauBinhResume(1002, Hand, NaturalCode: null, 30_000, States));
        var payload = (JsonObject)frame[1]!;
        Assert.Equal((4L, "true", 30_000L), ((long)payload["gS"]!, payload["re"]!.ToJsonString(), (long)payload["rmT"]!));
        var rows = payload["ps"]!.AsArray().Select(row => row!.AsObject()).ToList();
        Assert.Equal(
            """{"uid":"1002","sit":1,"dn":"p2","m":300000,"C":false,"a":"Avatar7","r":false,"As":{},"pi":true,"pS":2,"cs":[6,18,34,42,50,44,45,11,25,28,0,13,23]}""",
            rows[1].ToJsonString());
        Assert.Equal("""{"pi":true,"pS":3}""", Picked(rows[0], "pi", "pS", "cs"));
        Assert.Equal("""{"pi":false,"pS":0}""", Picked(rows[2], "pi", "pS", "cs"));
        AssertNeverSent(frame, NeverInSnapshot);
    }

    /// <summary>
    /// §8.1, D4: the 602 is Sunwin's — every row its thirteen cards and three arrays of <c>gr</c>, the fouled row too —, and no row carries
    /// <c>hsc</c>, <c>dn</c> or <c>nbSCs</c>: the page then plays the fouled row outside the rows' comparison, as Sunwin's does.
    /// </summary>
    [Fact]
    public void A_result_has_cards_and_three_gr_arrays_on_every_row_the_fouled_one_too_and_no_hsc_dn_or_nbSCs_on_any()
    {
        var result = Result();
        var rows = result[1]!["ps"]!.AsArray().Select(row => row!.AsObject()).ToList();
        Assert.Equal(2, rows.Count);
        Assert.All(rows, row =>
        {
            Assert.Equal(13, row["cs"]!.AsArray().Count);
            Assert.Equal(3, row["gr"]!.AsArray().Count);
            Assert.False(row.ContainsKey("hsc"));
        });
        Assert.Equal(MauBinhWire.FouledCode, (long)rows[1]["rr"]!);
        AssertNeverSent(result, NeverInResult);
    }

    /// <summary>A 602 of two seats: 1001 compares nothing — 1002 fouled: six chi a row, "So Binh".</summary>
    private static JsonArray Result() => MauBinhFrames.Finished(new MauBinhResult(
        AnyShowdown: true,
        AnyCompared: false,
        AnyScoop: false,
        AnyScoopAll: false,
        [
            new MauBinhResultSeat(1001, Hand, [[new(1002, 0)], [new(1002, 0)], [new(1002, 0)]], 0, 0, 6, 6, null, 5_880, 505_880),
            new MauBinhResultSeat(1002, [1, 2, 3, 4, 5, 7, 8, 9, 10, 12, 14, 15, 16], [[new(1001, 0)], [new(1001, 0)], [new(1001, 0)]], 0, 0, -6, -6, MauBinhWire.FouledCode, -6_000, 294_000),
        ]));

    /// <summary>No key of <paramref name="never"/>, at its place or under another object (a 202's <c>fi</c>); the scan saw the rows.</summary>
    private static void AssertNeverSent(JsonArray frame, string[] never)
    {
        var keys = FrameAssert.Keys(frame);
        Assert.Contains("ps.uid", keys);
        foreach (var key in never)
        {
            Assert.DoesNotContain(keys, seen => seen == key || seen.EndsWith("." + key, StringComparison.Ordinal));
        }
    }

    private static string Text(JsonArray frame) => FrameAssert.Json(frame);

    /// <summary>The frame's wire bytes as its page decodes them: escapes read back to their letters.</summary>
    private static string Decoded(JsonArray frame) =>
        JsonNode.Parse(FrameAssert.Json(frame))!.ToJsonString(new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    private static string Picked(JsonObject row, params string[] keys) =>
        new JsonObject(keys.Where(row.ContainsKey).Select(key => KeyValuePair.Create(key, row[key]?.DeepClone()))).ToJsonString();
}
