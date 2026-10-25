using Games.BauCua;
using Platform.GameHost.Games.House;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.BauCua;
using Platform.Protocol.BauCua.Classic;

namespace Platform.GameHost.Games.BauCua.Classic;

/// <summary>
/// SELF_BET 1101, <c>{eid, v}</c> — one chip, <c>v</c>, ADDED to gate <c>eid</c> (BauCuaFullScreenGameView.ts:202-229): a quick
/// refusal from what this host sees of the round, then the bet waits for its batch (<see cref="BauCuaBetWriter"/>) and is
/// answered only once its fate is known — taken (1101, after the COMMIT, CLAUDE.md rule 19) or refused (ERROR_MESSAGE, E8).
/// "Đặt lại" and "x2" send one SELF_BET a gate, <c>v</c> 0 for the gates they leave as they are (:247-256): answered "Cược
/// không hợp lệ", which the client leaves untoasted.
/// </summary>
/// <remarks>
/// <c>teb</c> — the gate's total — is answered 0, which the client skips (:969-1003): the totals come with the next
/// OTHERS_BET, within half a second; a total read for each chip would be a query per click (Lộc Thú's answer).
/// </remarks>
internal sealed class BauCuaClassicBetCommand(
    [FromKeyedServices(BauCuaClassicOptions.GameId)] BauCuaRoundView rounds,
    [FromKeyedServices(BauCuaClassicOptions.GameId)] BauCuaBetWriter writer,
    [FromKeyedServices(BauCuaClassicOptions.GameId)] BauCuaOptions options,
    BalanceReader balances) : IHouseRoomCommandHandler, IHouseRoomCommandRefusal
{
    public async Task<Closing?> HandleAsync(HouseRoomRequest request, CancellationToken cancellationToken)
    {
        if (!BauCuaBets.TryReadStake(request.Body, "eid", "v", out var stake))
        {
            return request.Reply(BauCuaClassicFrames.Error(BauCuaMessages.InvalidBet));
        }

        var placed = await BauCuaBets.PlaceAsync(request.Session, rounds, writer, [stake], cancellationToken);
        return placed is { Round: { } round, Answer: { } answer }
            ? request.Reply(answer.Fate is BauCuaBetFate.Taken or BauCuaBetFate.AlreadyTaken
                ? BauCuaClassicFrames.SelfBet(stake.GateId, stake.Amount, await BauCuaBets.GoldAsync(answer, request.Session.PlayerId, balances, cancellationToken), gateTotal: 0)
                : BauCuaClassicFrames.Error(BauCuaMessages.For(answer.Refusal ?? BetRefusal.BettingClosed, round.MinimumStake, options.Limits.Of(stake.GateId))))
            : request.Reply(BauCuaClassicFrames.Error(placed.Message));
    }

    /// <summary>Over its budget: "too fast" (E8-f), never dropped or closed.</summary>
    public Closing? Refuse(HouseRoomRequest request) => request.Reply(BauCuaClassicFrames.Error(BauCuaMessages.TooFast));
}

/// <summary>
/// INGAME_USER_CHAT 102, <c>{mgs}</c> (BauCuaFullScreenGameView.ts:322-333): a line typed in the chat popup, or one of its quick
/// lines or emotions (BetGameUserChatPopup.ts:70-90), told by the narrator to every socket in the room here, its writer's own
/// too (<see cref="BauCuaClassicNarrator.TellChat"/>) — at most <see cref="MaxLength"/> characters, and only a line the client
/// could show as one line of text (<see cref="TaiXiu.TaiXiuChatCommand.Line"/>). Nothing answers a line, told or dropped: the
/// client waits for nothing. The client keeps its own rule: it sends nothing with less than 20K gold.
/// </summary>
internal sealed class BauCuaClassicChatCommand(BauCuaClassicNarrator narrator) : IHouseRoomCommandHandler
{
    /// <summary>The client's chat box takes 150 characters (prefab_baucua, the chat popup's EditBox); its quick lines are shorter.</summary>
    public const int MaxLength = 150;

    public Task<Closing?> HandleAsync(HouseRoomRequest request, CancellationToken cancellationToken)
    {
        if (FrameValues.TryText(request.Body["mgs"], out var written)
            && TaiXiu.TaiXiuChatCommand.Line(written.Trim()) is { Length: <= MaxLength } line)
        {
            narrator.TellChat(request.Session.PlayerId, line);
        }

        return Task.FromResult<Closing?>(null);
    }
}

/// <summary>
/// UPDATE_HIDDEN_USER_ONLINE 1106, <c>{L, S}</c> — the players' list paged past those it holds (BetGameUserOnlinePopup.ts:62-88):
/// answered with nobody, as the room lists every player (<c>ruc</c> 0). Nothing waits for it.
/// </summary>
internal sealed class BauCuaClassicHiddenPlayersCommand : IHouseRoomCommandHandler
{
    public Task<Closing?> HandleAsync(HouseRoomRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(request.Reply(BauCuaClassicFrames.NoHiddenPlayers()));
}
