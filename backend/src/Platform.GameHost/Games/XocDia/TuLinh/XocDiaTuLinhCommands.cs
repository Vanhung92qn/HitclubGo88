using Platform.Core.Identity;
using System.Text.Json.Nodes;
using Games.XocDia;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.GameHost.Games.Dual;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.XocDia;
using Platform.Protocol.Dual;
using Platform.Protocol.XocDia.TuLinh;

namespace Platform.GameHost.Games.XocDia.TuLinh;

/// <summary>
/// Xóc Đĩa Tứ Linh on the Dual socket (docs/HOP-DONG-DUAL.md §3): gid 14, reached by its table list and its four rooms, each
/// room a plugin; every request the client sends in a room carries the room's plugin (XocDiaTuLinhNetworkHandler.ts:66-150),
/// so each room has its own handlers, made for it.
/// </summary>
internal sealed class XocDiaTuLinhDualGame : IDualGame
{
    /// <summary>
    /// Bets per socket: 20 at once, then one more every 100 ms. The client sends a 900 for every chip clicked (one chip, one
    /// request — XocDiaTuLinhGameView.ts:1434-1438), so a quick hand clicks several a second; Tài Xỉu's two a second would
    /// refuse it. Each is batched with everybody's (<see cref="XocDiaBetWriter"/>). Over it the bet is answered "too fast".
    /// </summary>
    public static readonly RequestBudget Bets = new("xocdia bets", 20, TimeSpan.FromMilliseconds(100));

    /// <summary>
    /// The table list and joining a room, per socket: 6 at once, then one every 500 ms. A change of room is a 1951, the list,
    /// and the room (GV:1090-1101): three. Over it the request is answered "too fast" — never left unanswered: the first
    /// one after a LogIn puts up a spinner that only an answer takes down (GV:529, 1350).
    /// </summary>
    public static readonly RequestBudget Rooms = new("xocdia rooms", 6, TimeSpan.FromMilliseconds(500));

    /// <summary>
    /// The history, the ranking, the room's players, and the two the client asks of nothing (jackpot history, invitations):
    /// 5 at once, then one every 250 ms — per PLAYER, as Tài Xỉu's queries: each may read the database, and each puts up a
    /// spinner its answer takes down. Over it, "too fast" — an answer, never a drop.
    /// </summary>
    public static readonly RequestBudget Queries = new("xocdia queries", 5, TimeSpan.FromMilliseconds(250), PerPlayer: true);

    /// <summary>
    /// Chat lines: 2 at once, then one every 3 s — per PLAYER, over every socket it holds on the host — Tài Xỉu's
    /// (TaiXiuClassicCommands.Chat): a line is a frame for every zone in the room. Over it the line is answered "too fast".
    /// </summary>
    public static readonly RequestBudget Chat = new("xocdia chat", 2, TimeSpan.FromSeconds(3), PerPlayer: true);

    public XocDiaTuLinhDualGame(
        XocDiaTuLinhNarrator narrator,
        [FromKeyedServices(XocDiaTuLinhOptions.GameId)] XocDiaBetWriter writer,
        [FromKeyedServices(XocDiaTuLinhOptions.GameId)] IXocDiaRoundStore store,
        [FromKeyedServices(XocDiaTuLinhOptions.GameId)] IXocDiaChat chat,
        DatabaseWork database,
        BalanceReader balances,
        BusinessCalendar calendar,
        TimeProvider time,
        XocDiaTuLinhOptions options,
        XocDiaTuLinhVirtualTop virtualTop,
        XocDiaTuLinhJackpot jackpot,
        JackpotStore jackpots)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(jackpot);
        var commands = new List<DualCommand>
        {
            new(XocDiaTuLinhWire.TableList, DualWire.Subscribe, QueueClass.Ordered, Rooms, RequiresLogin: true, new XocDiaTuLinhTableListCommand(narrator, balances)),
        };
        foreach (var room in XocDiaTuLinhOptions.AllRooms)
        {
            var plugin = XocDiaTuLinhPlugins.Of(room);
            var roomOptions = options.Of(room);
            commands.Add(new(plugin, DualWire.Subscribe, QueueClass.Ordered, Rooms, RequiresLogin: true, new XocDiaTuLinhJoinCommand(narrator, room)));
            // No budget: leaving costs nothing but the watch it removes, and keeps its place among the zone's requests.
            commands.Add(new(plugin, DualWire.Unsubscribe, QueueClass.Ordered, Budget: null, RequiresLogin: true, new XocDiaTuLinhLeaveCommand(room)));
            commands.Add(new(plugin, XocDiaTuLinhWire.SelfBet, QueueClass.Ordered, Bets, RequiresLogin: true, new XocDiaTuLinhBetCommand(narrator, writer, database, room, roomOptions, multi: false), Stakes: true));
            commands.Add(new(plugin, DualWire.BetMulti, QueueClass.Ordered, Bets, RequiresLogin: true, new XocDiaTuLinhBetCommand(narrator, writer, database, room, roomOptions, multi: true), Stakes: true));
            commands.Add(new(plugin, DualWire.BetHistory, QueueClass.Ordered, Queries, RequiresLogin: true, new XocDiaTuLinhHistoryCommand(store, database, room)));
            commands.Add(new(plugin, DualWire.FetchTop, QueueClass.Ordered, Queries, RequiresLogin: true, new XocDiaTuLinhRankCommand(store, database, calendar, time, virtualTop, room)));
            commands.Add(new(plugin, XocDiaTuLinhWire.RoomPlayers, QueueClass.Ordered, Queries, RequiresLogin: true, new XocDiaTuLinhRoomPlayersCommand(narrator, balances, room)));
            // The jackpot's history: Hoàng Kim Long's while the jackpot runs (LAB ONLY); every other room's, and while it is off, none.
            IZoneCommandHandler jackpotHistory = jackpot.Enabled && (short)room == XocDiaJackpotRoom.Room
                ? new XocDiaTuLinhJackpotHistoryCommand(jackpots, database)
                : new XocDiaTuLinhAnswerCommand(XocDiaTuLinhFrames.JackpotHistory);
            commands.Add(new(plugin, DualWire.JackpotHistory, QueueClass.Ordered, Queries, RequiresLogin: true, jackpotHistory));
            commands.Add(new(plugin, XocDiaTuLinhWire.PlayersToInvite, QueueClass.Ordered, Queries, RequiresLogin: true, new XocDiaTuLinhAnswerCommand(XocDiaTuLinhFrames.PlayersToInvite)));
            commands.Add(new(plugin, XocDiaTuLinhWire.Chat, QueueClass.Droppable, Chat, RequiresLogin: true, new XocDiaTuLinhChatCommand(chat, database, room), Chats: true));
        }

        Commands = commands;
    }

    public long GameId => XocDiaTuLinhWire.GameId;

    public IReadOnlyList<string> Plugins { get; } = [XocDiaTuLinhWire.TableList, .. XocDiaTuLinhPlugins.Rooms];

    public IReadOnlyList<DualCommand> Commands { get; }

    /// <summary>The answer to a request over its budget: "too fast" — which also takes the client's spinner down (GV:1055).</summary>
    internal static Closing? TooFast(ZoneRequest request, Unserved why) =>
        why == Unserved.OverBudget ? request.Connection.Reply(request.Codec, XocDiaTuLinhFrames.Error(XocDiaMessages.TooFast)) : null;

    /// <summary>
    /// A query's answer, read from the database on the request lane: when the database could not answer in time the player
    /// is told "busy" — the spinner its request put up comes down, and nothing is left waiting.
    /// </summary>
    internal static async Task<Closing?> AnswerAsync(ZoneRequest request, Func<CancellationToken, Task<JsonArray>> read, CancellationToken cancellationToken)
    {
        JsonArray answer;
        try
        {
            answer = await read(cancellationToken);
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
        {
            answer = XocDiaTuLinhFrames.Error(XocDiaMessages.Busy);
        }

        return request.Connection.Reply(request.Codec, answer);
    }
}

/// <summary>A request answered with the same frame every time: the invitations — none — and a jackpot history of a room without the jackpot.</summary>
internal sealed class XocDiaTuLinhAnswerCommand(Func<JsonArray> answer) : IZoneCommandHandler, IZoneCommandRefusal
{
    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(request.Connection.Reply(request.Codec, answer()));

    public Closing? Refuse(ZoneRequest request, Unserved why) => XocDiaTuLinhDualGame.TooFast(request, why);
}

/// <summary>
/// 1963, <c>{limit, skip}</c>: a page of Hoàng Kim Long's jackpot history (XocDiaTuLinhJackpotHistoryView.ts:91-110, five a
/// page; the client asks it of that room alone, GV:354-371) — each pop, newest first, its amount, when it popped, the slot
/// machine's four faces and its largest shares (<see cref="JackpotStore.WinnersShown"/>, the rows of the client's detail).
/// </summary>
internal sealed class XocDiaTuLinhJackpotHistoryCommand(JackpotStore jackpots, DatabaseWork database) : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>The most pops a page holds: the client asks for five.</summary>
    public const int PageMost = 20;

    /// <summary>The deepest page asked: far past any jackpot's history.</summary>
    public const int SkipMost = 100_000;

    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var limit = FrameValues.TryInteger(request.Body["limit"], out var asked) && asked >= 1 ? (int)Math.Min(asked, PageMost) : 5;
        var skip = FrameValues.TryInteger(request.Body["skip"], out var from) && from >= 0 ? (int)Math.Min(from, SkipMost) : 0;
        return XocDiaTuLinhDualGame.AnswerAsync(
            request,
            async token =>
            {
                var (items, count) = await database.BoundedAsync(t => jackpots.ReadHistoryAsync(XocDiaJackpotRoom.GameId, limit, skip, t), token);
                return XocDiaTuLinhFrames.JackpotHistory(
                    [
                        .. items.Select(item => new XocDiaTuLinhJackpotItem(
                            item.Pop.Amount ?? 0,
                            (item.Pop.DecidedAt ?? item.Pop.AskedAt).ToUnixTimeMilliseconds(),
                            item.Pop.Results ?? XocDiaTuLinhJackpot.ResultsOf(item.Pop.Gate),
                            [.. item.Winners.Select(winner => new XocDiaTuLinhJackpotWinner(winner.DisplayName, winner.Stake, winner.Won))])),
                    ],
                    count);
            },
            cancellationToken);
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => XocDiaTuLinhDualGame.TooFast(request, why);
}

/// <summary>1954, <c>{limit, skip}</c>: a page of the player's own history in the room (BetHistoryView.ts:72-86; six a page).</summary>
internal sealed class XocDiaTuLinhHistoryCommand(IXocDiaRoundStore store, DatabaseWork database, XocDiaTuLinhRoom room) : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>The most rows a page holds: the client asks for six.</summary>
    public const int PageMost = 20;

    /// <summary>The deepest page: a month of rounds is kept (P7b), one every 33 s.</summary>
    public const int SkipMost = 100_000;

    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var limit = FrameValues.TryInteger(request.Body["limit"], out var asked) && asked >= 1 ? (int)Math.Min(asked, PageMost) : 6;
        var skip = FrameValues.TryInteger(request.Body["skip"], out var from) && from >= 0 ? (int)Math.Min(from, SkipMost) : 0;
        var playerId = request.Session!.PlayerId;
        return XocDiaTuLinhDualGame.AnswerAsync(
            request,
            async token => XocDiaTuLinhFrames.BetHistory(
                [.. (await database.BoundedAsync(t => store.ReadPlayerHistoryAsync((short)room, playerId, limit, skip, t), token)).Select(Item)]),
            cancellationToken);
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => XocDiaTuLinhDualGame.TooFast(request, why);

    private static XocDiaTuLinhHistoryItem Item(XocDiaHistoryRound round) => new(
        round.Gn,
        round.OpensAt.ToUnixTimeMilliseconds(),
        [.. round.Gates.OrderBy(gate => gate.Key).Select(gate => new XocDiaTuLinhChip(gate.Key, gate.Value))],
        round.Status == XocDiaRoundStatus.Settled ? (round.Returned ?? 0) - round.Stake : 0,
        Refunded: round.Status is XocDiaRoundStatus.Voided or XocDiaRoundStatus.Voiding,
        InPlay: round.Status is XocDiaRoundStatus.Open or XocDiaRoundStatus.Closed,
        round.WhiteCount);
}

/// <summary>
/// 1960, <c>{t: "BET"}</c>: the room's ten players who staked most TODAY — the business day, Vietnam's (owner's choice,
/// 2026-10-15): refunded rounds, test accounts and the crowd left out — ranked among the virtual top's racers of the room when
/// it is on (owner, 2026-10-16; <see cref="XocDiaTuLinhVirtualTop"/>), each real player with its own amount (<see cref="RanksOf"/>).
/// </summary>
internal sealed class XocDiaTuLinhRankCommand(
    IXocDiaRoundStore store, DatabaseWork database, BusinessCalendar calendar, TimeProvider time, XocDiaTuLinhVirtualTop virtualTop, XocDiaTuLinhRoom room)
    : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>The rows the client's rank popup holds.</summary>
    public const int Shown = 10;

    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var day = calendar.BusinessDayOf(now);
        return XocDiaTuLinhDualGame.AnswerAsync(
            request,
            async token =>
            {
                var real = await database.BoundedAsync(t => store.ReadTopBettorsAsync((short)room, calendar.StartOf(day), calendar.StartOf(day.AddDays(1)), Shown, t), token);
                // The virtual top's names are read once a business day; its amounts are computed, never read nor written.
                var racers = virtualTop.Enabled ? await virtualTop.StandingsAsync(room, now, token) : [];
                return XocDiaTuLinhFrames.Rank([.. RanksOf(real, racers).Select(bettor => (bettor.DisplayName, bettor.Total))]);
            },
            cancellationToken);
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => XocDiaTuLinhDualGame.TooFast(request, why);

    /// <summary>
    /// The ranking shown: the <see cref="Shown"/> biggest of the real stakers and the virtual top's racers together, by amount —
    /// ties by player id — each with its own amount. Without racers, the real stakers as read.
    /// </summary>
    public static IReadOnlyList<XocDiaTopBettor> RanksOf(IReadOnlyList<XocDiaTopBettor> real, IReadOnlyList<XocDiaTopBettor> racers)
    {
        ArgumentNullException.ThrowIfNull(real);
        ArgumentNullException.ThrowIfNull(racers);
        return [.. real.Concat(racers).OrderByDescending(bettor => bettor.Total).ThenBy(bettor => bettor.PlayerId).Take(Shown)];
    }
}

/// <summary>
/// 1106, <c>{L, S}</c>: a page of the room's people the zone's list does not show — its other players on this host, by id, then
/// the virtual table's guests, the richest first — with their money (XocDiaTuLinhUserOnlinePopup.ts:62-84). Only the page's
/// players' money is read. The client counts <c>S</c> from its list's page in the popup: it asks for its first page of hidden
/// users with S = 6 (:71-85), so the hidden users it has paged through are S less that page.
/// </summary>
internal sealed class XocDiaTuLinhRoomPlayersCommand(XocDiaTuLinhNarrator narrator, BalanceReader balances, XocDiaTuLinhRoom room) : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>The rows the client's popup holds.</summary>
    public const int PageMost = XocDiaTuLinhSeating.PopupPage;

    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var limit = FrameValues.TryInteger(request.Body["L"], out var asked) && asked >= 1 ? (int)Math.Min(asked, PageMost) : PageMost;
        var skip = FrameValues.TryInteger(request.Body["S"], out var from) && from >= 0 ? (int)Math.Clamp(from - XocDiaTuLinhSeating.PopupPage, 0, int.MaxValue - PageMost) : 0;
        var page = narrator.HiddenOf(room, request.Session!.PlayerId).Skip(skip).Take(limit).ToList();
        return XocDiaTuLinhDualGame.AnswerAsync(
            request,
            async token =>
            {
                var read = (await Task.WhenAll(page.Where(person => person.GuestMoney is null).Select(person => balances.AskAsync(person.Person.PlayerId, token))))
                    .ToDictionary(balance => balance.PlayerId, balance => balance.Gold);
                return XocDiaTuLinhFrames.RoomPlayers(
                    [.. page.Select(person => new XocDiaTuLinhShownPlayer(
                        XocDiaTuLinhPlugins.Uid(person.Person.PlayerId),
                        person.Person.DisplayName,
                        person.GuestMoney ?? read.GetValueOrDefault(person.Person.PlayerId),
                        Avatars.UrlFor(person.Person.PlayerId),
                        []))]);
            },
            cancellationToken);
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => XocDiaTuLinhDualGame.TooFast(request, why);
}

/// <summary>
/// 1950 to ShakeDiskPlugin: the four rooms and the players in each (TableListViewTuLinh.ts:148-176), then the player itself with
/// its balances read now (100, <see cref="XocDiaTuLinhFrames.UserInfo"/>): the table list shows the player's name, money and avatar
/// from it alone (GV:629-655, TableListViewTuLinh.ts:98-107) — the Dual LogIn tells none (docs/HOP-DONG-DUAL.md §1). A read
/// that fails leaves the player out: the list is answered all the same — a spinner waits for it (GV:529).
/// </summary>
internal sealed class XocDiaTuLinhTableListCommand(XocDiaTuLinhNarrator narrator, BalanceReader balances) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var list = XocDiaTuLinhFrames.TableList(narrator.TableList());
        var session = request.Session!;
        PlayerBalances read;
        try
        {
            read = await balances.AskAsync(session.PlayerId, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // No line: the read that failed told it, once for every zone it read for (BalanceReader).
            return request.Reply(list);
        }

        return request.Connection.Enqueue(SocketConnection.Encode(
            request.Codec, list, XocDiaTuLinhFrames.UserInfo(
                session.PlayerId, session.DisplayName, read.Gold, read.Safe, Avatars.UrlFor(session.PlayerId), PhoneNumbers.Wire(session.Phone))));
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => XocDiaTuLinhDualGame.TooFast(request, why);
}

/// <summary>
/// 1950 to a room: the zone leaves any other room of the game — one room a socket (server-58's request A to the gateway) —
/// is answered at once, which takes the client from the table list into the room (GV:538-550), and watches the room: its
/// first turn is the room's snapshot (202), after the answer.
/// </summary>
internal sealed class XocDiaTuLinhJoinCommand(XocDiaTuLinhNarrator narrator, XocDiaTuLinhRoom room) : IZoneCommandHandler, IZoneCommandRefusal
{
    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var zone = request.Watches!;
        var plugin = XocDiaTuLinhPlugins.Of(room);
        foreach (var other in XocDiaTuLinhPlugins.Rooms)
        {
            if (other != plugin)
            {
                zone.Unwatch(other);
            }
        }

        var closing = request.Connection.Reply(request.Codec, XocDiaTuLinhFrames.Joined());
        if (closing is null)
        {
            narrator.Watch(room, request.Session!, zone);
        }

        return Task.FromResult(closing);
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => XocDiaTuLinhDualGame.TooFast(request, why);
}

/// <summary>1951 to a room: the zone stops watching it. The client reads no answer (GV:552).</summary>
internal sealed class XocDiaTuLinhLeaveCommand(XocDiaTuLinhRoom room) : IZoneCommandHandler
{
    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        request.Watches!.Unwatch(XocDiaTuLinhPlugins.Of(room));
        return Task.FromResult<Closing?>(null);
    }
}

/// <summary>
/// 900 — one chip, <c>{eid, v}</c>, v the amount ADDED (XocDiaTuLinhNetworkHandler.ts:66-77) — and 1953 — a re-bet,
/// <c>{bs:[{eid, b}]}</c>, b added on each gate (:79-85): one request, taken whole or refused whole, on the round the room
/// takes bets in, through the bet writer. The answer is the bettor's own (900 or 1953), or the words of a refusal (cmd 1).
/// </summary>
internal sealed class XocDiaTuLinhBetCommand(
    XocDiaTuLinhNarrator narrator, XocDiaBetWriter writer, DatabaseWork database, XocDiaTuLinhRoom room, XocDiaTuLinhRoomOptions options, bool multi)
    : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (Read(request.Body) is not { } chips)
        {
            return request.Connection.Reply(request.Codec, XocDiaTuLinhFrames.Error(XocDiaMessages.InvalidBet));
        }

        if (narrator.OpenRound(room) is not { } round)
        {
            return request.Connection.Reply(request.Codec, XocDiaTuLinhFrames.Error(XocDiaMessages.BettingClosed));
        }

        var session = request.Session!;
        var placement = await writer.PlaceAsync(
            round.Id, new BetRequest(Guid.NewGuid(), session.LoginId, session.PlayerId, [.. chips.Select(chip => new BetIncrement(chip.Eid, chip.Amount))]));
        switch (placement.Answer)
        {
            case { Fate: XocDiaBetFate.Taken } taken:
                // Its money after the batch, as the batch read it under lock; read now when the answer was its fate, read later.
                var money = taken.Balance ?? (await database.BackgroundBalancesAsync([session.PlayerId], cancellationToken)).Single().Gold;
                return request.Connection.Reply(
                    request.Codec,
                    multi ? XocDiaTuLinhFrames.BetMulti(money, chips) : XocDiaTuLinhFrames.SelfBet(chips[0].Eid, chips[0].Amount, money));

            case { Fate: XocDiaBetFate.Refused } refused:
                return request.Connection.Reply(request.Codec, XocDiaTuLinhFrames.Error(Words(refused.Refusal)));

            default:
                if (placement.MayBeTaken && request.Watches?.Watching(XocDiaTuLinhPlugins.Of(room)) is XocDiaTuLinhWatcher watcher)
                {
                    // Taken or not, the room's snapshot says which: the zone is shown it as its next turn.
                    watcher.Stale();
                }

                return request.Connection.Reply(request.Codec, XocDiaTuLinhFrames.Error(placement.MayBeTaken ? XocDiaMessages.Unknown : XocDiaMessages.Busy));
        }
    }

    /// <summary>Over the budget: "too fast", never dropped — the client keeps its chip on the gate until it is told.</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why) => XocDiaTuLinhDualGame.TooFast(request, why);

    private string Words(BetRefusal? refusal) => refusal switch
    {
        BetRefusal.InsufficientFunds => XocDiaMessages.InsufficientFunds,
        BetRefusal.SessionEnded => XocDiaMessages.SessionEnded,
        BetRefusal.BelowMinimum => XocDiaMessages.BelowMinimum(options.MinimumStake),
        BetRefusal.OverLimit => XocDiaMessages.OverLimit,
        BetRefusal.Malformed => XocDiaMessages.InvalidBet,
        _ => XocDiaMessages.BettingClosed,
    };

    /// <summary>
    /// The request's chips: each a gate this room SHOWS and a whole positive amount, no gate twice — or null. The client
    /// sends nothing else (Sấp Đôi only in a room of seven gates: docs/THIET-KE-XOC-DIA.md §4.13).
    /// </summary>
    private XocDiaTuLinhChip[]? Read(JsonObject body)
    {
        if (!multi)
        {
            return TryChip(body, "v", out var chip) ? [chip] : null;
        }

        if (!body.TryGetPropertyValue("bs", out var node) || node is not JsonArray bets || bets.Count == 0 || bets.Count > Gates.All.Count)
        {
            return null;
        }

        var chips = new List<XocDiaTuLinhChip>(bets.Count);
        foreach (var bet in bets)
        {
            if (bet is not JsonObject one || !TryChip(one, "b", out var chip) || chips.Any(other => other.Eid == chip.Eid))
            {
                return null;
            }

            chips.Add(chip);
        }

        return [.. chips];
    }

    private bool TryChip(JsonObject body, string amountKey, out XocDiaTuLinhChip chip)
    {
        chip = default;
        if (!FrameValues.TryInteger(body["eid"], out var eid) || eid is < 0 or > int.MaxValue || !options.Shows((int)eid)
            || !FrameValues.TryInteger(body[amountKey], out var amount) || amount <= 0)
        {
            return false;
        }

        chip = new XocDiaTuLinhChip((int)eid, amount);
        return true;
    }
}

/// <summary>
/// 102, <c>{mgs}</c> (XocDiaTuLinhNetworkHandler.ts:118-128): a line written in the room the zone is in. The narrator tells it
/// to the room — a bubble over its writer's seat — as <see cref="XocDiaTuLinhLiveChat"/> lets it, and to its writer's own zones in
/// every case: the client shows nothing of its own line until it comes back. Nothing answers a line written. A line the
/// client could not show as one line of text is dropped without a word, as Tài Xỉu's (<see cref="TaiXiu.TaiXiuChatCommand.Line"/>);
/// one longer than the client's box is told back to its writer alone, in the client's own words for it
/// (<see cref="XocDiaTuLinhWire.ChatTooLong"/>). Everything else the client checks before it sends — a word over 10 characters,
/// a balance under 20,000 — it checks itself, as every game's client does, and the server sends on what comes.
/// </summary>
internal sealed partial class XocDiaTuLinhChatCommand(IXocDiaChat chat, DatabaseWork database, XocDiaTuLinhRoom room) : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>The client's chat box takes 200 characters (prefab_xdtl.prefab, its EditBox's _maxLength); game.xocdia_chat holds as many.</summary>
    public const int MaxLength = 200;

    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        // Only in the room the zone watches: the client writes in the room it shows (XocDiaTuLinhNetworkHandler.ts:126).
        if (request.Watches?.Watching(XocDiaTuLinhPlugins.Of(room)) is not XocDiaTuLinhWatcher
            || !FrameValues.TryText(request.Body["mgs"], out var written)
            || TaiXiu.TaiXiuChatCommand.Line(written) is not { } line)
        {
            return null;
        }

        var playerId = request.Session!.PlayerId;
        if (line.Length > MaxLength)
        {
            return request.Connection.Reply(request.Codec, XocDiaTuLinhFrames.Chat(XocDiaTuLinhPlugins.Uid(playerId), XocDiaTuLinhWire.ChatTooLong));
        }

        try
        {
            await database.BoundedAsync(
                async token =>
                {
                    await chat.PostAsync((short)room, playerId, line, token);
                    return true;
                },
                cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // A line never costs its socket: whatever kept it from the database, its writer is told "busy".
            Log.PostFailed(request.Logger, ex);
            return request.Connection.Reply(request.Codec, XocDiaTuLinhFrames.Error(XocDiaMessages.Busy));
        }

        return null;
    }

    /// <summary>Over the budget: "too fast". A zone not logged in has nobody to name, and its line is dropped.</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why) =>
        why == Unserved.OverBudget ? request.Connection.Reply(request.Codec, XocDiaTuLinhFrames.Error(XocDiaMessages.ChatTooFast)) : null;

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "A Xóc Đĩa chat line could not be written; its writer was told the system is busy")]
        public static partial void PostFailed(ILogger logger, Exception exception);
    }
}
