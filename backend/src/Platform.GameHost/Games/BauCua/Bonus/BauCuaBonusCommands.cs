using System.Text.Json.Nodes;
using Games.BauCua;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.BauCua;
using Platform.Protocol.BauCua.Bonus;

namespace Platform.GameHost.Games.BauCua.Bonus;

/// <summary>
/// Bầu Cua Bonus's requests on the generation-B clients' minigame socket — <c>["6","MiniGame","bauCuaBonusPlugin",{cmd,…}]</c>
/// (docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md §5) — as the zone table declares them, each needing the zone logged in. Its plugin is this
/// game's alone: no command of another game reaches it.
/// </summary>
internal sealed class BauCuaBonusCommands(
    BauCuaBonusSubscribeCommand subscribe,
    BauCuaBonusUnsubscribeCommand unsubscribe,
    BauCuaBonusBetCommand bet,
    BauCuaBonusRebetCommand rebet,
    BauCuaBonusChatCommand chat,
    BauCuaBonusPlayersCommand players)
{
    /// <summary>Bets per PLAYER (a click is a chip): 10 at once, then one every 200 ms. Over it: "too fast".</summary>
    public static readonly RequestBudget Bets = new("baucua bonus bets", 10, TimeSpan.FromMilliseconds(200), PerPlayer: true);

    /// <summary>Joins (23000) per socket: 3 at once, then one every 2 s.</summary>
    public static readonly RequestBudget Subscriptions = new("baucua bonus subscriptions", 3, TimeSpan.FromSeconds(2));

    /// <summary>Chat lines per PLAYER, as Tài Xỉu's minigame chat (contract §5): 2 at once, then one every 3 s.</summary>
    public static readonly RequestBudget Chats = new("baucua bonus chat", 2, TimeSpan.FromSeconds(3), PerPlayer: true);

    /// <summary>The player list (23016) per PLAYER: 5 at once, then one every second.</summary>
    public static readonly RequestBudget Queries = new("baucua bonus queries", 5, TimeSpan.FromSeconds(1), PerPlayer: true);

    /// <summary>23000 subscribe, 23001 leave, 23002 bet, 23010 bet again, 23008 chat, 23016 the players. The client sends nothing else (§5).</summary>
    public IReadOnlyList<ZoneCommand> Declared { get; } =
    [
        // Ordered, never dropped: the scene waits for its table.
        new(BauCuaBonusWire.Zone, BauCuaBonusWire.Plugin, BauCuaBonusWire.Subscribe, QueueClass.Ordered, Subscriptions, RequiresLogin: true, subscribe),
        new(BauCuaBonusWire.Zone, BauCuaBonusWire.Plugin, BauCuaBonusWire.Unsubscribe, QueueClass.Ordered, Budget: null, RequiresLogin: true, unsubscribe),
        new(BauCuaBonusWire.Zone, BauCuaBonusWire.Plugin, BauCuaBonusWire.Bet, QueueClass.Ordered, Bets, RequiresLogin: true, bet,
            new ZoneStake(_ => BauCuaBonusOptions.GameId, (_, words) => BauCuaBonusFrames.Error(words))),
        new(BauCuaBonusWire.Zone, BauCuaBonusWire.Plugin, BauCuaBonusWire.Rebet, QueueClass.Ordered, Bets, RequiresLogin: true, rebet,
            new ZoneStake(_ => BauCuaBonusOptions.GameId, (_, words) => BauCuaBonusFrames.Error(words))),
        // Droppable: nothing waits for a chat line.
        new(BauCuaBonusWire.Zone, BauCuaBonusWire.Plugin, BauCuaBonusWire.Chat, QueueClass.Droppable, Chats, RequiresLogin: true, chat,
            Chat: new ZoneChat(_ => BauCuaBonusOptions.GameId, (_, words) => BauCuaBonusFrames.Error(words))),
        new(BauCuaBonusWire.Zone, BauCuaBonusWire.Plugin, BauCuaBonusWire.Players, QueueClass.Ordered, Queries, RequiresLogin: true, players),
    ];
}

/// <summary>
/// 23000 — into the table (BRH:23-28): the table as it stands (§6.1); the zone watches the game from now on, in place of what it watched
/// of it. A table that cannot be read yet comes with a later turn of the zone.
/// </summary>
internal sealed class BauCuaBonusSubscribeCommand(BauCuaBonusNarrator narrator) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var session = request.Session!;
        var watcher = narrator.Watch(session.PlayerId, session.DisplayName, session.AvatarId, request.Watches!);
        var table = await watcher.AnswerAsync(request.Codec, cancellationToken);
        return table.Length == 0 ? null : request.Connection.Enqueue(table);
    }

    /// <summary>Over its budget: a zone that does not watch yet watches from now, its table its first turn, after a pause.</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why)
    {
        if (why == Unserved.OverBudget && !request.Watches!.IsWatching(BauCuaBonusWire.Plugin))
        {
            narrator.RetryTable(narrator.Watch(request.Session!.PlayerId, request.Session.DisplayName, request.Session.AvatarId, request.Watches));
        }

        return null;
    }
}

/// <summary>23001 — out of the table (BRH:29-34): the zone stops watching. No answer.</summary>
internal sealed class BauCuaBonusUnsubscribeCommand : IZoneCommandHandler
{
    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        request.Watches!.Unwatch(BauCuaBonusWire.Plugin);
        return Task.FromResult<Closing?>(null);
    }
}

/// <summary>
/// 23002 <c>{b, aid, eid}</c> — one chip <c>b</c> ADDED to gate <c>eid</c> (BRH:35-43): placed on the round taking bets by this host's
/// sight and answered once its batch's fate is known — 23002 with the player's gates after the COMMIT (CLAUDE.md rule 19), or the error
/// frame (§6.8). Every request is answered.
/// </summary>
internal sealed class BauCuaBonusBetCommand(
    [FromKeyedServices(BauCuaBonusOptions.GameId)] BauCuaRoundView rounds,
    [FromKeyedServices(BauCuaBonusOptions.GameId)] BauCuaBetWriter writer,
    BauCuaBonusNarrator narrator)
    : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!BauCuaBonusBets.TryReadStake(request.Body, "eid", "b", out var stake))
        {
            return request.Reply(BauCuaBonusFrames.Error(BauCuaMessages.InvalidBet));
        }

        return request.Reply(await BauCuaBonusBets.PlaceAsync(request.Session!, rounds, writer, narrator, BauCuaBonusWire.Bet, [stake], cancellationToken));
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => BauCuaBonusBets.Refuse(request, why);
}

/// <summary>
/// 23010 <c>{b: [{eid, v}], sid, aid, iRB}</c> — "đặt lại" or "x2": the last round's gates again, or twice, each ADDED (BCC:488-522), taken
/// or refused whole, as one request. A <c>sid</c> other than the round taking bets is refused "too late" (§5). Answered as 23002 is.
/// </summary>
internal sealed class BauCuaBonusRebetCommand(
    [FromKeyedServices(BauCuaBonusOptions.GameId)] BauCuaRoundView rounds,
    [FromKeyedServices(BauCuaBonusOptions.GameId)] BauCuaBetWriter writer,
    BauCuaBonusNarrator narrator)
    : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!TryRead(request.Body, out var stakes) || !FrameValues.TryInteger(request.Body["sid"], out var sid))
        {
            return request.Reply(BauCuaBonusFrames.Error(BauCuaMessages.InvalidBet));
        }

        if (rounds.BettingRound() is not { } round || round.Gn != sid)
        {
            return request.Reply(BauCuaBonusFrames.Error(BauCuaMessages.BettingClosed));
        }

        return request.Reply(await BauCuaBonusBets.PlaceAsync(request.Session!, rounds, writer, narrator, BauCuaBonusWire.Rebet, stakes, cancellationToken));
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => BauCuaBonusBets.Refuse(request, why);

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
            if (item is not JsonObject entry || !BauCuaBonusBets.TryReadStake(entry, "eid", "v", out var stake) || read.Any(seen => seen.GateId == stake.GateId))
            {
                return false;
            }

            read.Add(stake);
        }

        stakes = read;
        return true;
    }
}

/// <summary>What 23002 and 23010 share: reading a stake by the client's eid, placing it, answering it in the Bonus frames.</summary>
internal static class BauCuaBonusBets
{
    /// <summary>A client's <c>eid</c> (0..5) — turned into the family's gate here, the one place (<see cref="BauCuaBonusWire.TryGateOf"/>) — and an amount.</summary>
    public static bool TryReadStake(JsonObject body, string eidName, string amountName, out BetStake stake)
    {
        stake = default;
        if (!FrameValues.TryInteger(body[eidName], out var eid) || !BauCuaBonusWire.TryGateOf(eid, out var gate)
            || !FrameValues.TryInteger(body[amountName], out var amount) || amount is < 1 or > MoneyLimits.MaxAbsoluteAmount)
        {
            return false;
        }

        stake = new BetStake(gate, amount);
        return true;
    }

    /// <summary>
    /// The request on the round taking bets, answered once its batch's fate is known: <paramref name="command"/> with the player's gates —
    /// its own total on each, the table's as last told (at least its own) — or the error frame.
    /// </summary>
    public static async Task<JsonArray> PlaceAsync(
        Session session,
        BauCuaRoundView rounds,
        BauCuaBetWriter writer,
        BauCuaBonusNarrator narrator,
        long command,
        IReadOnlyList<BetStake> stakes,
        CancellationToken cancellationToken)
    {
        var placed = await BauCuaBets.PlaceAsync(session, rounds, writer, stakes, cancellationToken);
        if (placed is not { Round: { } round, Answer: { } answer })
        {
            return BauCuaBonusFrames.Error(placed.Message);
        }

        if (answer.Fate is not (BauCuaBetFate.Taken or BauCuaBetFate.AlreadyTaken))
        {
            // The gates share one limit (BauCuaBonusOptions.GateLimit): the first gate's names it.
            return BauCuaBonusFrames.Error(BauCuaMessages.For(
                answer.Refusal ?? BetRefusal.BettingClosed, round.MinimumStake, BauCuaBonusOptions.Production.Limits.Of(stakes[0].GateId)));
        }

        long[] own = [.. Enumerable.Range(0, Gates.Count).Select(gate => answer.Stakes.GetValueOrDefault(gate))];
        var told = narrator.TotalsOf(round.Id);
        long[] totals = [.. Enumerable.Range(0, Gates.Count).Select(gate => Math.Max(told[gate], own[gate]))];
        return BauCuaBonusFrames.OwnBets(command, own, totals);
    }

    /// <summary>Too fast (E8-f) over the budget; busy (E8-h) when the zone is not logged in.</summary>
    public static Closing? Refuse(ZoneRequest request, Unserved why) =>
        request.Reply(BauCuaBonusFrames.Error(why == Unserved.OverBudget ? BauCuaMessages.TooFast : BauCuaMessages.Busy));
}

/// <summary>
/// 23008 <c>{mgs}</c> (BCH:143-148): a line told by the narrator to every zone at the table here, its writer's own too
/// (<see cref="BauCuaBonusNarrator.TellChat"/>). Only from a zone at the table, at most <see cref="MaxLength"/> characters, and only a line
/// the client could show as one line of text (<see cref="TaiXiu.TaiXiuChatCommand.Line"/>), as Tài Xỉu's minigame chat (contract §5).
/// Nothing answers a line, told or dropped.
/// </summary>
internal sealed class BauCuaBonusChatCommand(BauCuaBonusNarrator narrator) : IZoneCommandHandler
{
    /// <summary>As Tài Xỉu's minigame chat (<see cref="TaiXiu.TaiXiuChatCommand.MaxLength"/>).</summary>
    public const int MaxLength = TaiXiu.TaiXiuChatCommand.MaxLength;

    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (request.Watches!.IsWatching(BauCuaBonusWire.Plugin)
            && FrameValues.TryText(request.Body["mgs"], out var written)
            && TaiXiu.TaiXiuChatCommand.Line(written.Trim()) is { Length: <= MaxLength } line)
        {
            narrator.TellChat(request.Session!.PlayerId, request.Session.DisplayName, line);
        }

        return Task.FromResult<Closing?>(null);
    }
}

/// <summary>23016 <c>{pS, pI}</c> (BMM:26-31): the players at the table, the asker among them, at most <c>pS</c> (§6.7). Always answered.</summary>
internal sealed class BauCuaBonusPlayersCommand(BauCuaBonusNarrator narrator) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var most = FrameValues.TryInteger(request.Body["pS"], out var asked) ? (int)Math.Clamp(asked, 1, BauCuaBonusWire.MostListed) : BauCuaBonusWire.MostListed;
        var session = request.Session!;
        return request.Reply(BauCuaBonusFrames.Players(
            await narrator.PlayersAsync(session.PlayerId, session.DisplayName, session.AvatarId, most, cancellationToken)));
    }

    /// <summary>Over its budget: an empty list — the client's loading overlay waits for an answer.</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why) => why == Unserved.OverBudget ? request.Reply(BauCuaBonusFrames.Players([])) : null;
}
