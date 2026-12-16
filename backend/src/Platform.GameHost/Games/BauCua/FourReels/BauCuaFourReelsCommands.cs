using System.Text.Json.Nodes;
using Games.BauCua;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.GameHost.Games.House;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.BauCua;
using Platform.Protocol.BauCua;
using Platform.Protocol.BauCua.FourReels;

namespace Platform.GameHost.Games.BauCua.FourReels;

/// <summary>
/// 1400, <c>{eid, v}</c> — one chip, <c>v</c>, ADDED to gate <c>eid</c> (BauCuaController.ts:548-566; docs/cong/go88/HOP-DONG-BAU-CUA.md
/// §6.1): a quick refusal from what this host sees of the round, then the bet waits for its batch (<see cref="BauCuaBetWriter"/>)
/// and is answered only once its fate is known — taken (1400, after the COMMIT, CLAUDE.md rule 19) or refused (1, E8). <c>eid</c>
/// is the generation-B one, read through the one table (<see cref="BauCuaFourReelsWire.GateOf"/>).
/// </summary>
/// <remarks>
/// <c>teb</c> — the gate's total — is answered 0, which the client skips (BauCuaController.ts:567-584): the totals come with the
/// next 1401, within half a second (the classic version's answer).
/// </remarks>
internal sealed class BauCuaFourReelsBetCommand(
    [FromKeyedServices(BauCuaFourReelsOptions.GameId)] BauCuaRoundView rounds,
    [FromKeyedServices(BauCuaFourReelsOptions.GameId)] BauCuaBetWriter writer,
    [FromKeyedServices(BauCuaFourReelsOptions.GameId)] BauCuaOptions options,
    BalanceReader balances) : IHouseRoomCommandHandler, IHouseRoomCommandRefusal
{
    public async Task<Closing?> HandleAsync(HouseRoomRequest request, CancellationToken cancellationToken)
    {
        if (!BauCuaFourReelsStakes.TryRead(request.Body, out var stake))
        {
            return request.Reply(BauCuaFourReelsFrames.Error(BauCuaMessages.InvalidBet));
        }

        var placed = await BauCuaBets.PlaceAsync(request.Session, rounds, writer, [stake], cancellationToken);
        return placed is { Round: { } round, Answer: { } answer }
            ? request.Reply(answer.Fate is BauCuaBetFate.Taken or BauCuaBetFate.AlreadyTaken
                ? BauCuaFourReelsFrames.SelfBet(stake.GateId, stake.Amount, await BauCuaBets.GoldAsync(answer, request.Session.PlayerId, balances, cancellationToken), gateTotal: 0)
                : BauCuaFourReelsFrames.Error(BauCuaMessages.For(answer.Refusal ?? BetRefusal.BettingClosed, round.MinimumStake, options.Limits.Of(stake.GateId))))
            : request.Reply(BauCuaFourReelsFrames.Error(placed.Message));
    }

    /// <summary>Over its budget: "too fast" (E8-f), never dropped or closed.</summary>
    public Closing? Refuse(HouseRoomRequest request) => request.Reply(BauCuaFourReelsFrames.Error(BauCuaMessages.TooFast));
}

/// <summary>
/// 1409, <c>{b: [{eid, v}]}</c> — "đặt lại" (the last round's bets again) or "x2" (what lies on each gate, again), each gate once
/// with what to ADD there (BauCuaController.ts:1366-1431; §6.2): ONE request of as many stakes, taken whole or refused whole
/// (<see cref="BetRequest"/>, the family's) — never a part of it. Answered with one 1409: the gold after it and what each gate was
/// added. A gate twice, an amount not above 0, an empty list — what the client never sends — is "Cược không hợp lệ".
/// </summary>
internal sealed class BauCuaFourReelsRebetCommand(
    [FromKeyedServices(BauCuaFourReelsOptions.GameId)] BauCuaRoundView rounds,
    [FromKeyedServices(BauCuaFourReelsOptions.GameId)] BauCuaBetWriter writer,
    [FromKeyedServices(BauCuaFourReelsOptions.GameId)] BauCuaOptions options,
    BalanceReader balances) : IHouseRoomCommandHandler, IHouseRoomCommandRefusal
{
    public async Task<Closing?> HandleAsync(HouseRoomRequest request, CancellationToken cancellationToken)
    {
        if (!TryRead(request.Body, out var stakes))
        {
            return request.Reply(BauCuaFourReelsFrames.Error(BauCuaMessages.InvalidBet));
        }

        var placed = await BauCuaBets.PlaceAsync(request.Session, rounds, writer, stakes, cancellationToken);
        if (placed is not { Round: { } round, Answer: { } answer })
        {
            return request.Reply(BauCuaFourReelsFrames.Error(placed.Message));
        }

        if (answer.Fate is BauCuaBetFate.Taken or BauCuaBetFate.AlreadyTaken)
        {
            var gold = await BauCuaBets.GoldAsync(answer, request.Session.PlayerId, balances, cancellationToken);
            return request.Reply(BauCuaFourReelsFrames.Rebet(gold, [.. stakes.Select(stake => new BauCuaStake(stake.GateId, stake.Amount))]));
        }

        // The gates share one limit (GateLimits.Default): the first gate's names it.
        return request.Reply(BauCuaFourReelsFrames.Error(BauCuaMessages.For(answer.Refusal ?? BetRefusal.BettingClosed, round.MinimumStake, options.Limits.Of(stakes[0].GateId))));
    }

    /// <summary>Over its budget: "too fast" (E8-f), never dropped or closed.</summary>
    public Closing? Refuse(HouseRoomRequest request) => request.Reply(BauCuaFourReelsFrames.Error(BauCuaMessages.TooFast));

    /// <summary><c>b</c>: one to six gates, each named once.</summary>
    private static bool TryRead(JsonObject body, out IReadOnlyList<BetStake> stakes)
    {
        stakes = [];
        if (body["b"] is not JsonArray list || list.Count is < 1 or > Gates.Count)
        {
            return false;
        }

        var read = new List<BetStake>(list.Count);
        foreach (var item in list)
        {
            if (item is not JsonObject entry || !BauCuaFourReelsStakes.TryRead(entry, out var stake) || read.Any(seen => seen.GateId == stake.GateId))
            {
                return false;
            }

            read.Add(stake);
        }

        stakes = read;
        return true;
    }
}

/// <summary>What 1400 and 1409 share: a stake as the generation-B client writes it.</summary>
internal static class BauCuaFourReelsStakes
{
    /// <summary>
    /// <c>{eid, v}</c>: a generation-B eid (0..5), turned into the family's gate by the one table, and a positive amount within the
    /// JavaScript-safe range.
    /// </summary>
    public static bool TryRead(JsonObject body, out BetStake stake)
    {
        stake = default;
        if (!FrameValues.TryInteger(body["eid"], out var eid) || BauCuaFourReelsWire.GateOf(eid) is not { } gate
            || !FrameValues.TryInteger(body["v"], out var amount) || amount is < 1 or > MoneyLimits.MaxAbsoluteAmount)
        {
            return false;
        }

        stake = new BetStake(gate, amount);
        return true;
    }
}

/// <summary>
/// 102, <c>{mgs}</c>: a line typed in the chat box, or one of its quick lines or emotions, told by the narrator to every socket in the
/// room here, its writer's own too, under the writer's name (<see cref="BauCuaFourReelsNarrator.TellChat"/>) — at most
/// <see cref="MaxLength"/> characters, and only a line the client could show as one line of text
/// (<see cref="TaiXiu.TaiXiuChatCommand.Line"/>). Nothing answers a line, told or dropped. The client keeps its own rule: nothing
/// below 20K gold (BauCuaController.ts:1591-1593).
/// </summary>
internal sealed class BauCuaFourReelsChatCommand(BauCuaFourReelsNarrator narrator) : IHouseRoomCommandHandler
{
    /// <summary>The characters a line may have: the classic version's chat box, as the generation-B Xóc Đĩa's.</summary>
    public const int MaxLength = 150;

    public Task<Closing?> HandleAsync(HouseRoomRequest request, CancellationToken cancellationToken)
    {
        if (FrameValues.TryText(request.Body["mgs"], out var written)
            && TaiXiu.TaiXiuChatCommand.Line(written.Trim()) is { Length: <= MaxLength } line)
        {
            narrator.TellChat(request.Session.PlayerId, request.Session.DisplayName, line);
        }

        return Task.FromResult<Closing?>(null);
    }
}

/// <summary>
/// 1415, <c>{}</c> — the jackpot's history (BauCuaRequestHandler.ts:9-14; §10): the version's last
/// <see cref="BauCuaFourReelsWire.PopsShown"/> pops, newest first, each with its round, its gate, its amount, its time in
/// Asia/Ho_Chi_Minh and its largest shares — none while the jackpot is off or never popped, nor when they cannot be read: the
/// popup shows an empty list. Reads only.
/// </summary>
internal sealed class BauCuaFourReelsJackpotHistoryCommand(
    [FromKeyedServices(BauCuaFourReelsOptions.GameId)] BauCuaJackpot jackpot, BusinessCalendar calendar) : IHouseRoomCommandHandler
{
    public async Task<Closing?> HandleAsync(HouseRoomRequest request, CancellationToken cancellationToken)
    {
        IReadOnlyList<BauCuaFourReelsPop> pops;
        try
        {
            pops =
            [
                .. (await jackpot.PopsAsync(BauCuaFourReelsWire.PopsShown, cancellationToken)).Select(item => new BauCuaFourReelsPop(
                    item.Pop.Gn,
                    item.Pop.Gate,
                    item.Pop.Amount ?? 0,
                    calendar.LocalTimeOf(item.Pop.DecidedAt ?? item.Pop.AskedAt).DateTime,
                    [.. item.Winners.Select(winner => new BauCuaFourReelsShare(winner.DisplayName, winner.Won))])),
            ];
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
        {
            pops = [];
        }

        return request.Reply(BauCuaFourReelsFrames.JackpotHistory(pops));
    }
}
