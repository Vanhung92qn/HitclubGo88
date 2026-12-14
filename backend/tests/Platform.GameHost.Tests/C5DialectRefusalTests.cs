using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Platform.Core.Live;
using Platform.GameHost.Games.Live.C5;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Tests;

/// <summary>
/// What each wire tells a C5 page whose bet or tip a seat refused (step C3 of docs/cong/THIET-KE-C5-DOI-B.md): Sunwin's the frame its seat
/// built, byte for byte; the generation-B clients' the code their bundle reads for the refusal's kind — over every reason of both enums
/// (<see cref="C5Refusal.All"/>), so a reason added and forgotten is red. And what each tells of a voided round, the one notice of its kind.
/// </summary>
public sealed class C5DialectRefusalTests
{
    /// <summary>The client's eight table ids, and the Sunwin ids of the same tables.</summary>
    private static readonly string[] PageGameIds = [.. SimmsJsonC5Dialect.WireGameIds.Keys.Order(StringComparer.Ordinal)];

    private static readonly string[] SunwinGameIds = [.. SimmsJsonC5Dialect.WireGameIds.Values.Order(StringComparer.Ordinal)];

    /// <summary>
    /// The table the portal lead approved (§8.1 question 3, SessionEnded with the failed transactions: 15/12), written out by hand — not read
    /// from the code — in <see cref="C5Refusal.All"/>'s order: the bet reasons RoundClosed, SessionEnded, Malformed, UnknownGate, BelowLeast,
    /// NotAUnit, OverGateLimit, OverRoundLimit, ExclusiveGate, InsufficientFunds; the tip reasons Malformed, SessionEnded, GameClosed,
    /// InsufficientFunds; then BetBanned, BetBusy, TipBanned, TipBusy.
    /// </summary>
    private const string Approved = """
        XocDia: 409 408 408 408 408 408 408 408 408 413 | 400 400 400 413 | 408 408 400 400
        TaiXiuJackpot: 409 402 405 405 405 405 407 407 405 406 | 412 412 412 413 | 402 402 412 412
        BauCua: 409 408 408 408 408 408 408 408 408 413 | 400 400 400 413 | 408 408 400 400
        RongHo: 409 408 408 408 408 408 408 408 408 413 | 400 400 400 413 | 408 408 400 400
        Roulette: 409 402 405 405 405 405 407 407 405 406 | 412 412 412 413 | 402 402 412 412
        SicboBigWin: 409 402 405 405 405 405 407 407 405 406 | 412 412 412 413 | 402 402 412 412
        Baccarat: 409 408 408 408 408 408 408 408 408 413 | 400 400 400 413 | 408 408 400 400
        Baccarat2: 409 408 408 408 408 408 408 408 408 406 | 400 400 400 413 | 408 408 400 400
        """;

    [Fact]
    public void Every_refusal_of_both_enums_has_a_code_in_each_generation_b_bundle_never_1_never_one_its_page_stops_on_and_never_407_on_baccarat2()
    {
        int[] stops = [1, 401, 403, 411, 414, 415];
        var checkedCodes = 0;
        foreach (var bundle in Enum.GetValues<C5Bundle>())
        {
            foreach (var refusal in C5Refusal.All)
            {
                var code = SimmsJsonC5Dialect.CodeOf(bundle, refusal);
                Assert.True(code is >= 400 and <= 416, $"{bundle} {refusal}: {code}");
                Assert.DoesNotContain(code, stops);
                Assert.False(bundle == C5Bundle.Baccarat2 && code == 407, $"Baccarat2 {refusal}: 407 is 'Thao tác quá nhanh' there.");
                checkedCodes++;
            }
        }

        // Every reason of both enums and the four others, in each of the eight bundles: seen, none skipped.
        Assert.Equal(8 * (Enum.GetValues<LiveBetRefusal>().Length + Enum.GetValues<LiveTipRefusal>().Length + 4), checkedCodes);
        Assert.Equal(8, Enum.GetValues<C5Bundle>().Length);
    }

    [Fact]
    public void The_generation_b_codes_are_the_table_the_portal_lead_approved()
    {
        var actual = string.Join("\n", Enum.GetValues<C5Bundle>().Select(bundle => $"{bundle}: {Codes(bundle)}"));
        Assert.Equal(Approved, actual);
    }

    [Fact]
    public void Each_of_the_eight_client_table_ids_opens_one_bundle_and_no_two_the_same()
    {
        Assert.Equal(PageGameIds, SimmsJsonC5Dialect.Bundles.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(8, SimmsJsonC5Dialect.Bundles.Values.Distinct().Count());
    }

    [Fact]
    public void A_generation_b_refusal_carries_the_seats_words_as_its_message_and_none_when_its_sunwin_frame_has_none()
    {
        var dialect = new SimmsJsonC5Dialect(null!);
        Assert.Equal(
            """{"code":409,"message":"Hết giờ"}""",
            dialect.Refusal("lctp_xocdia_77786", C5Refusal.Bet(LiveBetRefusal.RoundClosed), Frame(1, "Hết giờ")).ToJsonString(Unescaped));
        Assert.Equal(
            """{"code":400}""",
            dialect.Refusal("lctp_dragontiger_314", C5Refusal.TipBusy, new JsonObject { ["code"] = 412 }).ToJsonString());
        Assert.Throws<InvalidOperationException>(() => dialect.Refusal("bc_77784", C5Refusal.BetBusy, Frame(1, "x")));
    }

    /// <summary>
    /// The root lead's condition (§8.1 question 2): on Sunwin's wire every refusal — each reason of both enums, and the four others — is
    /// told in the frame its seat built, the very one: the bytes the seats' builders make (C5SunwinRefusalFramesTests) reach the page as they are.
    /// </summary>
    [Fact]
    public void The_sunwin_dialect_tells_every_refusal_of_every_table_in_the_frame_its_seat_built_byte_for_byte()
    {
        var dialect = new SunwinC5Dialect(null!);
        var told = 0;
        foreach (var gameId in SunwinGameIds)
        {
            foreach (var refusal in C5Refusal.All)
            {
                var frame = Frame(406, "Số dư của bạn không đủ");
                var bytes = frame.ToJsonString();
                var said = dialect.Refusal(gameId, refusal, frame);
                Assert.Same(frame, said);
                Assert.Equal(bytes, said.ToJsonString());
                told++;
            }
        }

        Assert.Equal(8 * C5Refusal.All.Count, told);
    }

    /// <summary>
    /// The codes Sicbo Big Win names (CmdSicbwWs, C5SicboBigWinBuild.ts:10395-10430), copied by hand: its switch has a case for each it
    /// reads (10524-10563) and its text table covers 400-416 (SICBW_ERR_TEXT, 10431-10449).
    /// </summary>
    private static readonly int[] SicboBigWinNamedCodes =
        [100, 101, 102, 103, 104, 105, 106, 107, 108, 109, 110, 111, 198, 199, 200, 201, .. Enumerable.Range(400, 18)];

    /// <summary>
    /// A voided round (the lead's choice B, 15/12): on the generation-B wire Sicbo Big Win's page is told the seat's words under a code it
    /// names nowhere — so its switch's default shows them, "(418)" after — never Sunwin's 406, which it reads as short of coins. Only Sicbo
    /// Big Win's page is told one; Sunwin's page is told the seat's frame itself.
    /// </summary>
    [Fact]
    public void A_voided_round_is_told_to_a_generation_b_sicbo_page_in_a_code_its_bundle_names_nowhere_and_to_a_sunwin_page_as_its_seat_built_it()
    {
        Assert.DoesNotContain(SimmsJsonC5Dialect.RoundVoidedCode, SicboBigWinNamedCodes);
        Assert.InRange(SimmsJsonC5Dialect.RoundVoidedCode, 400, int.MaxValue);

        var sunwinFrame = Frame(406, "Ván #7 đã bị huỷ, tiền cược đã được hoàn");
        var told = new SimmsJsonC5Dialect(null!).RoundVoided("lctp_sicbo_77783", sunwinFrame);
        Assert.Equal("""{"code":418,"message":"Ván #7 đã bị huỷ, tiền cược đã được hoàn"}""", told.ToJsonString(Unescaped));
        foreach (var other in PageGameIds.Where(id => id != "lctp_sicbo_77783").Append("sb_77783"))
        {
            Assert.Throws<InvalidOperationException>(() => new SimmsJsonC5Dialect(null!).RoundVoided(other, sunwinFrame));
        }

        var bytes = sunwinFrame.ToJsonString();
        var said = new SunwinC5Dialect(null!).RoundVoided("sb_77783", sunwinFrame);
        Assert.Same(sunwinFrame, said);
        Assert.Equal(bytes, said.ToJsonString());
    }

    private static readonly JsonSerializerOptions Unescaped = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static string Codes(C5Bundle bundle)
    {
        var codes = C5Refusal.All.Select(refusal => SimmsJsonC5Dialect.CodeOf(bundle, refusal).ToString(CultureInfo.InvariantCulture)).ToArray();
        return $"{string.Join(' ', codes[..10])} | {string.Join(' ', codes[10..14])} | {string.Join(' ', codes[14..])}";
    }

    private static JsonObject Frame(int code, string message) => new() { ["code"] = code, ["message"] = message };
}
