using System.Text.Json.Nodes;
using Games.XocDia.Live;
using Platform.Core.Live;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Dual;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Protocol.XocDia.Live;

namespace Platform.GameHost.Games.XocDia.Live;

/// <summary>
/// Xóc Đĩa Live on the core's zone "Livestream", served where the Dual zone is (docs/THIET-KE-LIVE.md §6.1, docs/THIET-KE-XOC-DIA-LIVE.md §5):
/// gid 306, one plugin, its requests <c>[6,"Livestream","ShakeDiskLivestreamPlugin",{cmd,…}]</c> (XocDiaLiveStreamNetworkHandler.ts:42-156).
/// Every request needs the zone logged in. Registered by ONE line of LiveGameCatalog (<see cref="XocDiaLiveHosting.AddXocDiaLive"/>).
/// </summary>
internal sealed class XocDiaLiveGame(
    XocDiaLiveSubscribeCommand subscribe,
    XocDiaLiveUnsubscribeCommand unsubscribe,
    XocDiaLiveBetCommand bet,
    XocDiaLiveHistoryCommand history,
    XocDiaLiveQuietCommands quiet) : IDualGame
{
    /// <summary>Bets per PLAYER: ten at once, then one every 100 ms (Sun Rồng's).</summary>
    public static readonly RequestBudget Bets = new("xocdia-live bets", 10, TimeSpan.FromMilliseconds(100), PerPlayer: true);

    /// <summary>Joins (1950) per socket: 3 at once, then one every 2 s. The client sends one at each login and each time its tab shows.</summary>
    public static readonly RequestBudget Subscriptions = new("xocdia-live subscriptions", 3, TimeSpan.FromSeconds(2));

    /// <summary>The pages of its popups, per player: 5 at once, then one every 250 ms.</summary>
    public static readonly RequestBudget Queries = new("xocdia-live queries", 5, TimeSpan.FromMilliseconds(250), PerPlayer: true);

    public long GameId => XocDiaLiveWire.GameId;

    public IReadOnlyList<string> Plugins { get; } = [XocDiaLiveWire.Plugin];

    public IReadOnlyList<DualCommand> Commands { get; } =
    [
        new(XocDiaLiveWire.Plugin, XocDiaLiveWire.Subscribe, QueueClass.Ordered, Subscriptions, RequiresLogin: true, subscribe),
        new(XocDiaLiveWire.Plugin, XocDiaLiveWire.Unsubscribe, QueueClass.Ordered, Budget: null, RequiresLogin: true, unsubscribe),
        new(XocDiaLiveWire.Plugin, XocDiaLiveWire.Bet, QueueClass.Ordered, Bets, RequiresLogin: true, bet),
        new(XocDiaLiveWire.Plugin, XocDiaLiveWire.BetMulti, QueueClass.Ordered, Bets, RequiresLogin: true, bet),
        new(XocDiaLiveWire.Plugin, XocDiaLiveWire.BetHistory, QueueClass.Ordered, Queries, RequiresLogin: true, history),
        new(XocDiaLiveWire.Plugin, XocDiaLiveWire.FetchTop, QueueClass.Ordered, Queries, RequiresLogin: true, quiet),
        new(XocDiaLiveWire.Plugin, XocDiaLiveWire.JackpotHistory, QueueClass.Ordered, Queries, RequiresLogin: true, quiet),
        new(XocDiaLiveWire.Plugin, XocDiaLiveWire.ChatHistory, QueueClass.Ordered, Queries, RequiresLogin: true, quiet),
        new(XocDiaLiveWire.Plugin, XocDiaLiveWire.Chat, QueueClass.Droppable, Queries, RequiresLogin: true, quiet),
        new(XocDiaLiveWire.Plugin, XocDiaLiveWire.SendTip, QueueClass.Ordered, Queries, RequiresLogin: true, quiet),
    ];
}

/// <summary>Xóc Đĩa Live's parts on the host, behind ONE line of LiveGameCatalog.</summary>
internal static class XocDiaLiveHosting
{
    public static IServiceCollection AddXocDiaLive(this IServiceCollection services)
    {
        // The bot layer's names (CrowdUses): registered by the games before, here too when none did.
        services.TryAddSingleton(provider => CrowdUses.From(provider.GetRequiredService<IConfiguration>()));
        return services
            .AddSingleton(provider => XocDiaLiveBotOptions.From(provider.GetRequiredService<IConfiguration>()))
            .AddSingleton<XocDiaLiveCrowd>()
            .AddSingleton<XocDiaLiveVirtualTable>()
            .AddHostedService<XocDiaLiveCrowdRoster>()
            .AddSingleton<XocDiaLiveNarrator>()
            .AddHostedService(provider => provider.GetRequiredService<XocDiaLiveNarrator>())
            .AddSingleton<XocDiaLiveSubscribeCommand>()
            .AddSingleton<XocDiaLiveUnsubscribeCommand>()
            .AddSingleton<XocDiaLiveBetCommand>()
            .AddSingleton<XocDiaLiveHistoryCommand>()
            .AddSingleton<XocDiaLiveQuietCommands>()
            .AddSingleton<IDualGame, XocDiaLiveGame>();
    }
}

/// <summary>SUBSCRIBE_INFO 1950: answered with the table (1950), and the zone watches from now on (the maintenance cover rides in it).</summary>
internal sealed class XocDiaLiveSubscribeCommand(XocDiaLiveNarrator narrator) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var session = request.Session!;
        var watcher = narrator.Watch(session.PlayerId, session.DisplayName, request.Watches!);
        var table = await watcher.AnswerAsync(request.Codec, cancellationToken);
        return table.Length > 0 ? request.Connection.Enqueue(table) : null;
    }

    /// <summary>Over its budget: a zone that does not watch yet watches from now, its table its first turn, after a pause.</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why)
    {
        if (why == Unserved.OverBudget && !request.Watches!.IsWatching(XocDiaLiveWire.Plugin))
        {
            narrator.RetryTable(narrator.Watch(request.Session!.PlayerId, request.Session.DisplayName, request.Watches));
        }

        return null;
    }
}

/// <summary>UNSUBSCRIBE_INFO 1951: the zone stops watching (its game hidden or left); answered 1951, which the client reads as nothing.</summary>
internal sealed class XocDiaLiveUnsubscribeCommand : IZoneCommandHandler
{
    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        request.Watches!.Unwatch(XocDiaLiveWire.Plugin);
        return Task.FromResult(request.Reply(XocDiaLiveFrames.Unsubscribed()));
    }
}

/// <summary>
/// BET 1952 <c>{b, eid, sid}</c> and BET_MULTI 1953 <c>{bs:[{b, eid}], sid}</c> (XocDiaLiveStreamNetworkHandler.ts:135-156): one request at the
/// core's desk, taken whole or refused whole; answered 1952 — the player's totals on every gate and its balance — only after the COMMIT
/// (CLAUDE.md rule 19), or the game's words (docs/THIET-KE-XOC-DIA-LIVE.md §8). A bet whose outcome nobody knows is never told lost: its
/// standing is read again and told (rule 10).
/// </summary>
internal sealed class XocDiaLiveBetCommand(ILiveBetDesk desk, XocDiaLiveNarrator narrator, BalanceReader balances) : IZoneCommandHandler, IZoneCommandRefusal
{
    private static readonly short GameId = XocDiaLiveRules.LiveGameId;

    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var multi = request.Body["bs"] is not null;
        if (LinesOf(request.Body) is not { } lines || !FrameValues.TryInteger(request.Body["sid"], out var sid))
        {
            return request.Reply(XocDiaLiveFrames.Error(XocDiaLiveWire.Words.InvalidBet));
        }

        // The round the client bets on is the one it was told: a request for another (a stale screen) is not sent on.
        if (desk.TableOf(GameId)?.Table.Round is not { Status: LiveBetRoundStatus.Open } open || open.SessionId != sid)
        {
            return request.Reply(XocDiaLiveFrames.Error(XocDiaLiveWire.Words.BettingStopped));
        }

        var session = request.Session!;
        var answer = await desk.BetAsync(GameId, session.PlayerId, session.LoginId, lines, cancellationToken);
        if (answer.NoRound)
        {
            return request.Reply(XocDiaLiveFrames.Error(XocDiaLiveWire.Words.BettingStopped));
        }

        if (answer.Placement.MayBeTaken)
        {
            // Nobody knows if it went in: nothing is said now; the standing, read once the writer settled, is told (rule 10).
            narrator.Recheck(request.Watches, answer.RoundId!.Value, session.PlayerId);
            return null;
        }

        if (answer.Placement.Answer is not { } placed)
        {
            return request.Reply(XocDiaLiveFrames.Error(XocDiaLiveWire.Words.Busy));
        }

        if (placed.Fate == LiveBetFate.Refused)
        {
            return request.Reply(XocDiaLiveFrames.Error(WordsOf(placed.Refusal, multi)));
        }

        var balance = placed.Balance ?? await BalanceOrNoneAsync(session.PlayerId, cancellationToken);
        if (balance is not { } gold)
        {
            // The bet is in; its balance could not be read: the table, read again, tells the zone what stands.
            narrator.Recheck(request.Watches, answer.RoundId!.Value, session.PlayerId);
            return null;
        }

        return request.Reply(XocDiaLiveFrames.OwnBets(XocDiaLiveNarrator.AllGates(placed.Stakes), gold));
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => request.Reply(XocDiaLiveFrames.Error(XocDiaLiveWire.Words.Busy));

    /// <summary>The words of a refusal: the client's own where it has them (docs/THIET-KE-XOC-DIA-LIVE.md §8).</summary>
    internal static string WordsOf(LiveBetRefusal? refusal, bool multi) => refusal switch
    {
        // No reason: the batch's fate read once the round closed found the request not in it (LiveBetStore.ReadBetBatchFateAsync).
        null or LiveBetRefusal.RoundClosed => XocDiaLiveWire.Words.BettingStopped,
        LiveBetRefusal.InsufficientFunds => multi ? XocDiaLiveWire.Words.NotEnoughBalance : XocDiaLiveWire.Words.NotEnoughToBet,
        LiveBetRefusal.OverGateLimit or LiveBetRefusal.OverRoundLimit => XocDiaLiveWire.Words.OverLimit,
        LiveBetRefusal.ExclusiveGate => XocDiaLiveWire.Words.BothEvenAndOdd,
        LiveBetRefusal.SessionEnded => XocDiaLiveWire.Words.SessionEnded,
        _ => XocDiaLiveWire.Words.InvalidBet,
    };

    /// <summary>
    /// The request's lines: 1952's one chip <c>{b, eid}</c>, or 1953's list <c>bs</c> — a gate by its wire name, exactly; an amount a positive
    /// integer; no gate twice. Any other shape is none (the client never sends one).
    /// </summary>
    internal static IReadOnlyList<LiveBetLine>? LinesOf(JsonObject body)
    {
        ArgumentNullException.ThrowIfNull(body);
        var lines = new List<LiveBetLine>();
        if (body["bs"] is JsonArray list)
        {
            foreach (var item in list)
            {
                if (item is not JsonObject one || LineOf(one) is not { } line || lines.Any(seen => seen.Gate == line.Gate))
                {
                    return null;
                }

                lines.Add(line);
            }
        }
        else if (body["bs"] is null && LineOf(body) is { } single)
        {
            lines.Add(single);
        }

        return lines.Count is > 0 and <= LiveBetAdmission.MostLines ? lines : null;
    }

    private static LiveBetLine? LineOf(JsonObject item) =>
        FrameValues.TryText(item["eid"], out var name) && XocDiaLiveGates.TryParseWireName(name, out var gate)
        && FrameValues.TryInteger(item["b"], out var amount) && amount > 0
            ? new LiveBetLine((short)gate, amount)
            : null;

    private async Task<long?> BalanceOrNoneAsync(long playerId, CancellationToken cancellationToken)
    {
        try
        {
            return (await balances.AskAsync(playerId, cancellationToken)).Gold;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested && (ex is OperationCanceledException || DatabaseWork.IsTransient(ex)))
        {
            return null;
        }
    }
}

/// <summary>
/// GET_BET_HISTORY 1954 <c>{limit, skip}</c> (XocDiaLiveStreamBetHistoryView.ts:69-77): the player's ended rounds, newest first, from the core
/// (ReadPlayerRoundsAsync). Always answered; an empty page when the database fails.
/// </summary>
internal sealed class XocDiaLiveHistoryCommand(ILiveBetDesk desk, DatabaseWork database) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var limit = FrameValues.TryInteger(request.Body["limit"], out var asked) ? (int)Math.Clamp(asked, 1, LiveBetStore.MostPlayerRoundsPerPage) : 4;
        var skip = FrameValues.TryInteger(request.Body["skip"], out var from) ? (int)Math.Clamp(from, 0, int.MaxValue) : 0;
        try
        {
            var page = await database.BoundedAsync(
                token => desk.ReadPlayerRoundsAsync(XocDiaLiveRules.LiveGameId, request.Session!.PlayerId, skip, limit, inPlayToo: false, token), cancellationToken);
            return request.Reply(XocDiaLiveFrames.BetHistory([.. page.Rounds.Select(RoundOf)], page.Count));
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
        {
            return request.Reply(XocDiaLiveFrames.BetHistory([], 0));
        }
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => request.Reply(XocDiaLiveFrames.BetHistory([], 0));

    /// <summary>A settled round with its result and net; a refunded one with neither — the client then writes "(Đã Huỷ)".</summary>
    internal static XocDiaLiveHistoryRound RoundOf(LivePlayerRound round)
    {
        ArgumentNullException.ThrowIfNull(round);
        var bets = XocDiaLiveNarrator.Held(round.Stakes);
        return round.Status == LiveBetRoundStatus.Settled
            ? new XocDiaLiveHistoryRound(round.SessionId, round.FirstBetAt, bets, round.Net ?? 0, XocDiaLiveWire.SettledState, round.ResultRaw ?? string.Empty)
            : new XocDiaLiveHistoryRound(round.SessionId, round.FirstBetAt, bets, 0, XocDiaLiveWire.VoidedState, string.Empty);
    }
}

/// <summary>
/// The requests answered without the money layer until their parts come (docs/THIET-KE-XOC-DIA-LIVE.md §9): the rankings empty (Q8 of the
/// core), the jackpot history empty (until live-core-4), the chat history empty and a chat line or a tip told it waits (until live-core-3).
/// Nothing moves money here.
/// </summary>
internal sealed class XocDiaLiveQuietCommands : IZoneCommandHandler, IZoneCommandRefusal
{
    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken) => Task.FromResult(Answer(request));

    public Closing? Refuse(ZoneRequest request, Unserved why) => Answer(request);

    private static Closing? Answer(ZoneRequest request)
    {
        var command = FrameValues.TryInteger(request.Body["cmd"], out var cmd) ? cmd : 0;
        return command switch
        {
            XocDiaLiveWire.FetchTop => request.Reply(XocDiaLiveFrames.EmptyTop(
                FrameValues.TryText(request.Body["t"], out var kind) && kind == XocDiaLiveWire.TopTips ? XocDiaLiveWire.TopTips : XocDiaLiveWire.TopBets)),
            XocDiaLiveWire.JackpotHistory => request.Reply(XocDiaLiveFrames.JackpotHistory([], 0)),
            XocDiaLiveWire.ChatHistory => request.Reply(XocDiaLiveFrames.ChatHistory([])),
            XocDiaLiveWire.Chat => request.Reply(XocDiaLiveFrames.Error(XocDiaLiveWire.Words.ChatClosed)),
            XocDiaLiveWire.SendTip => request.Reply(XocDiaLiveFrames.Error(XocDiaLiveWire.Words.TipClosed)),
            _ => null,
        };
    }
}
