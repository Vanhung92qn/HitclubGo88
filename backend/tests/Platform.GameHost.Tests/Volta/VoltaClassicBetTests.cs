using System.Text.Json;
using Platform.Core.Live;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Games.Volta.Classic;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Tests.Volta;

/// <summary>
/// The answer to <c>/volta/place-bet</c> (docs/cong/THIET-KE-VOLTA-DOI-B.md §5 W8, §8.1 question 2; step V4): what the desk said, read into one
/// fate, and each wire's body of it, read back as each page reads it. Generation B's page takes ANY body without an <c>errorCode</c> (or a
/// <c>status</c> "BAD_REQUEST") for a bet taken and adds its top-level <c>stake</c> (T762/VoVoltaController.ts:417-433): a refusal, and a bet
/// whose fate is unknown, carry an <c>errorCode</c> and the words; a bet taken, its <c>stake</c>. Sunwin: as before (its bytes are pinned by
/// SocketGatewayTests.VoltaSunwinWire).
/// </summary>
public sealed class VoltaClassicBetTests
{
    private const long RoundId = 4_242;
    private const long Stake = 50_000;
    private static readonly Guid Request = Guid.Parse("00000000-0000-0000-0000-000000000042");
    private static readonly string Ticket = VoltaClassicTickets.Of(RoundId, Request);
    private static readonly VoltaClassicSimmsJsonWire GenerationB = new(null!);
    private static readonly VoltaClassicSunwinWire Sunwin = new(null!);

    [Fact]
    public void The_desk_s_answer_is_read_into_the_fate_the_page_is_told_every_refusal_named()
    {
        Assert.Equal(new VoltaClassicBet(VoltaClassicBetFate.Taken, Ticket, Stake), VoltaClassicBet.Of(Answered(LiveBetFate.Taken), Stake));
        Assert.Equal(new VoltaClassicBet(VoltaClassicBetFate.Taken, Ticket, Stake), VoltaClassicBet.Of(Answered(LiveBetFate.AlreadyTaken), Stake));
        Assert.Equal(new VoltaClassicBet(VoltaClassicBetFate.Unknown, Ticket, Stake),
            VoltaClassicBet.Of(new LiveDeskAnswer(RoundId, LiveBetPlacement.Unknown, Request), Stake));
        Assert.Equal(new VoltaClassicBet(VoltaClassicBetFate.Banned, Banned: "bị cấm"), VoltaClassicBet.Of(LiveDeskAnswer.BannedFrom(Request, "bị cấm"), Stake));
        Assert.Equal(VoltaClassicBet.Closed, VoltaClassicBet.Of(LiveDeskAnswer.NoRoundOpen(Request), Stake));
        Assert.Equal(VoltaClassicBet.Closed, VoltaClassicBet.Of(Answered(LiveBetFate.Refused), Stake));
        Assert.Equal(VoltaClassicBet.Refused, VoltaClassicBet.Of(new LiveDeskAnswer(RoundId, LiveBetPlacement.Busy, Request), Stake));

        var expected = new Dictionary<LiveBetRefusal, VoltaClassicBetFate>
        {
            [LiveBetRefusal.RoundClosed] = VoltaClassicBetFate.Closed,
            [LiveBetRefusal.InsufficientFunds] = VoltaClassicBetFate.Funds,
            [LiveBetRefusal.OverGateLimit] = VoltaClassicBetFate.OverLimit,
            [LiveBetRefusal.OverRoundLimit] = VoltaClassicBetFate.OverLimit,
            [LiveBetRefusal.SessionEnded] = VoltaClassicBetFate.Refused,
            [LiveBetRefusal.Malformed] = VoltaClassicBetFate.Refused,
            [LiveBetRefusal.UnknownGate] = VoltaClassicBetFate.Refused,
            [LiveBetRefusal.BelowLeast] = VoltaClassicBetFate.Refused,
            [LiveBetRefusal.NotAUnit] = VoltaClassicBetFate.Refused,
            [LiveBetRefusal.ExclusiveGate] = VoltaClassicBetFate.Refused,
        };

        // Every refusal the core names is read: one added there must be told here too.
        Assert.Equal(Enum.GetValues<LiveBetRefusal>().Order(), expected.Keys.Order());
        foreach (var (refusal, fate) in expected)
        {
            Assert.Equal(new VoltaClassicBet(fate), VoltaClassicBet.Of(Answered(LiveBetFate.Refused, refusal), Stake));
        }
    }

    [Fact]
    public void A_generation_b_bet_is_taken_with_its_stake_on_top_and_every_other_answer_is_an_error_code_with_the_page_s_words()
    {
        using var taken = Read(GenerationB.Bet(new VoltaClassicBet(VoltaClassicBetFate.Taken, Ticket, Stake)));
        Assert.True(TakenByThePage(taken));
        Assert.Equal(JsonValueKind.Number, taken.RootElement.GetProperty("stake").ValueKind);
        Assert.Equal(Stake, taken.RootElement.GetProperty("stake").GetInt64());
        Assert.Equal((Ticket, "Active", Stake), (taken.RootElement.GetProperty("ticketId").GetString(), taken.RootElement.GetProperty("status").GetString(),
            taken.RootElement.GetProperty("selections")[0].GetProperty("stake").GetInt64()));

        var told = new Dictionary<VoltaClassicBet, string>
        {
            [new VoltaClassicBet(VoltaClassicBetFate.Unknown, Ticket, Stake)] = "Lệnh cược đang được xử lý, vui lòng xem lịch sử cược",
            [VoltaClassicBet.Closed] = "Hết giờ đặt cược",
            [new VoltaClassicBet(VoltaClassicBetFate.Funds)] = "Tài khoản không đủ để đặt cược",
            [new VoltaClassicBet(VoltaClassicBetFate.OverLimit)] = "Số tiền cược phải nhỏ hơn mức cược tối đa!",
            [new VoltaClassicBet(VoltaClassicBetFate.Banned, Banned: "Bạn đang bị tạm ngưng chơi game này.")] = "Bạn đang bị tạm ngưng chơi game này.",
            [VoltaClassicBet.Refused] = "Đặt cược thất bại!",
        };
        Assert.Equal(Enum.GetValues<VoltaClassicBetFate>().Length - 1, told.Count);
        foreach (var (bet, words) in told)
        {
            using var answer = Read(GenerationB.Bet(bet));
            Assert.False(TakenByThePage(answer), bet.ToString());
            Assert.Equal((1, words), (answer.RootElement.GetProperty("errorCode").GetInt32(), answer.RootElement.GetProperty("message").GetString()));
            Assert.Equal(["errorCode", "message"], answer.RootElement.EnumerateObject().Select(property => property.Name));
        }
    }

    [Fact]
    public void A_sunwin_bet_is_a_ticket_when_taken_a_pending_one_when_unknown_and_an_empty_body_whatever_refused_it()
    {
        Assert.Equal(VoltaClassicBodies.BetTaken(Ticket, Stake).ToJsonString(), Sunwin.Bet(new VoltaClassicBet(VoltaClassicBetFate.Taken, Ticket, Stake)).ToJsonString());
        Assert.Equal(VoltaClassicBodies.BetPending(Ticket, Stake).ToJsonString(), Sunwin.Bet(new VoltaClassicBet(VoltaClassicBetFate.Unknown, Ticket, Stake)).ToJsonString());
        foreach (var fate in new[] { VoltaClassicBetFate.Closed, VoltaClassicBetFate.Funds, VoltaClassicBetFate.OverLimit, VoltaClassicBetFate.Banned, VoltaClassicBetFate.Refused })
        {
            Assert.Equal("{}", Sunwin.Bet(new VoltaClassicBet(fate, Banned: "x")).ToJsonString());
        }
    }

    /// <summary>The generation-B page's reading of a 2xx body (T762/VoVoltaController.ts:417-421, its emptiness T754/VoStringUtil.ts:137-139).</summary>
    internal static bool TakenByThePage(JsonDocument answer)
    {
        static bool Empty(JsonElement? value) =>
            value is not { } element || element.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined
            || (element.ValueKind == JsonValueKind.String && element.GetString() is "" or "undefined" or "null")
            || (element.ValueKind == JsonValueKind.Array && element.GetArrayLength() == 0);

        JsonElement? Of(string name) => answer.RootElement.TryGetProperty(name, out var value) ? value : null;
        return Empty(Of("errorCode")) && !(Of("status") is { ValueKind: JsonValueKind.String } status && status.GetString() == "BAD_REQUEST");
    }

    private static LiveDeskAnswer Answered(LiveBetFate fate, LiveBetRefusal? refusal = null) =>
        new(RoundId, new LiveBetPlacement(new LiveBetAnswer(fate, refusal, new Dictionary<short, long>(), null)), Request);

    private static JsonDocument Read(System.Text.Json.Nodes.JsonObject body) => JsonDocument.Parse(body.ToJsonString());
}
