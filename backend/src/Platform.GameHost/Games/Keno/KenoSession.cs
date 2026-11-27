using System.Globalization;
using System.Text.Json.Nodes;
using Games.Keno;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Keno;
using Platform.Protocol;
using Platform.Protocol.Cc30;
using Platform.Protocol.Keno;

namespace Platform.GameHost.Games.Keno;

/// <summary>What every Keno seat of the host shares; what is no game's is the socket's (<see cref="Cc30Services"/>).</summary>
internal sealed record KenoServices(
    IKenoRoundStore Store,
    ILedgerAccounts Ledger,
    DatabaseWork Database,
    KenoRoom Room,
    KenoNarrator Narrator,
    KenoBetWriter Writer,
    Cc30Clock Clock,
    KenoOptions Options,
    TimeProvider Time);

/// <summary>Keno on the host's cc30 socket (<see cref="ICc30Game"/>, service "3995").</summary>
internal sealed class KenoGame(KenoServices services, ILoggerFactory loggers) : ICc30Game
{
    private readonly ILogger _logger = loggers.CreateLogger<KenoSession>();

    public string ServiceId => KenoWire.ServiceId;

    /// <inheritdoc />
    public short GameId => services.Options.GameId;

    public ICc30Seat Seat(Cc30Session socket) => new KenoSession(socket, services, _logger);

    public void Offer(PlayerBalances balances) => services.Room.Offer(balances);
}

/// <summary>
/// Keno's part of one cc30 socket of a logged-in player (docs/HOP-DONG-KENO.md §3–4) — Roulette's seat on the same cc-common betting path, by
/// design (docs/THIET-KE-KENO.md §4.5–4.6): the join and the glt, the side bets — each waits for its batch beside the socket's loop —, the ticket
/// orders, leaving and the chat; and what the table tells it, through its socket (<see cref="Cc30Session"/>), which answers what is no game's (the
/// wallet, the token) and checked the request's token. GS = cc30-keno-3995/_restored_scripts/r000/GameState3995.ts, BGT =
/// cc-common/_restored_scripts/r023/BTGameStateTable.ts.
/// </summary>
/// <remarks>
/// 🔴 Every answer is ONE <c>cbr</c> a command, its <c>cId</c> that command's id exactly (GS:223-224), and it carries the player's side stakes AND its
/// tickets: the client replaces its whole row with it (GS:228), so a <c>cbr</c> without <c>bn</c> would drop the tickets it shows. 🔴 No request is
/// refused for what its <c>remains</c> name: Keno's client never takes an answered request out of them (GS:218-263).
/// </remarks>
internal sealed partial class KenoSession : ICc30Seat
{
    /// <summary>Requests of one socket — side bets and ticket orders — waiting at once; one more is refused at once.</summary>
    public const int MaxRequestsInFlight = 16;

    /// <summary>Side gate entries a request names at most: the twenty gates and a few of the tickets' (which are skipped).</summary>
    public const int MaxBettingDetails = 128;

    /// <summary>A chat line at most this often per socket, at most this long; the table keeps no line longer.</summary>
    public static readonly TimeSpan ChatEvery = TimeSpan.FromSeconds(2);

    public const int ChatMaxLength = 100;

    /// <summary>A round that ended this long ago with no next one: the game is stopped, and the client is told "maintenance".</summary>
    public static readonly TimeSpan StoppedAfter = TimeSpan.FromSeconds(30);

    /// <summary>The prefix of the tickets' entries in the side bet request's details, which the client keeps beside the gates (betting-gate-manager3995.ts:26-30).</summary>
    private const string TicketGatePrefix = "ticket_";

    private readonly Cc30Session _socket;
    private readonly KenoServices _services;
    private readonly ILogger _logger;

    private readonly Lock _lock = new();

    // The socket's own: its client numbers its requests (idx) on its own.
    private readonly Guid _socketKey = Guid.NewGuid();

    private bool _joined;
    private long _indexRound;
    private long _highestIndex;

    // The side bets of the round placed with the writer, by (idx, commandId): a copy of one is left to the first one's answer, which this socket
    // sent, or will send, before anything it could answer the copy with.
    private readonly HashSet<(long Index, string? CommandId)> _placed = [];

    // The ticket orders of the round placed with the writer, by commandId: a copy of one is left to the first one's answer.
    private readonly HashSet<string> _orders = [];
    private long _lastChatAt;
    private int _inFlight;

    public KenoSession(Cc30Session socket, KenoServices services, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(services);
        _socket = socket;
        _services = services;
        _logger = logger;
    }

    public long PlayerId => _socket.PlayerId;

    public long LoginId => _socket.LoginId;

    public string DisplayName => _socket.DisplayName;

    /// <summary>The player's id as the client knows it: its user id (auth/token/login), the key of its row in nlr and mst.</summary>
    public string UserId => _socket.UserId;

    /// <summary>At the table: joined, or back by a glt, and not left since.</summary>
    public bool Seated
    {
        get
        {
            lock (_lock)
            {
                return _joined;
            }
        }
    }

    public void Released() => _services.Room.Leave(this);

    /// <summary>A private message, XOR this socket's key, on its root.</summary>
    public void SendPrivate(string eventName, JsonNode data, string serviceId = KenoWire.ServiceId) =>
        _socket.SendPrivate(eventName, data, serviceId);

    /// <summary>A private message of the player's own row — nlr, mst, cbr, pse, pfe — versioned as it is queued (<see cref="Cc30Session.SendVersioned"/>).</summary>
    public void SendVersioned(string eventName, Func<long, JsonNode> build) => _socket.SendVersioned(eventName, KenoWire.ServiceId, build);

    /// <summary>A message of the table's channel, encoded once for all: queued only once the client opened that channel.</summary>
    public void SendTable(Cc30WireMessage[] group) => _socket.SendChannel(KenoRoom.TableNamespace, group);

    /// <summary>A request of Keno (its <c>serviceId</c>, or a chat request of the socket's game), its token checked by the socket.</summary>
    public Task HandleAsync(string eventName, JsonObject data, string? commandId, CancellationToken stop) =>
        (eventName, Text(data, "serviceId")) switch
        {
            (Cc30Wire.JoinGame, KenoWire.ServiceId) => JoinAsync(commandId, joining: true, stop),
            (Cc30Wire.LatestState, KenoWire.ServiceId) => JoinAsync(commandId, joining: false, stop),
            (Cc30Wire.Bet, KenoWire.ServiceId) => BetAsync(data, commandId, stop),
            (KenoWire.BuyTickets, KenoWire.ServiceId) => BuyAsync(data, commandId),
            (Cc30Wire.LeaveTable, KenoWire.ServiceId) => LeaveAsync(commandId),
            (Cc30Wire.ReadChat, Cc30Wire.ChatServiceId) => ReadChatAsync(),
            (Cc30Wire.SendChat, Cc30Wire.ChatServiceId) => ChatAsync(data),
            _ => Ignored(eventName),
        };

    /// <summary>
    /// The join, or a glt — the client's catch-up after a reconnection or a panic, which joins too — and, once at the table, the socket's token
    /// renewed (<see cref="Cc30Session.RenewTokenAsync"/>). One refused (the game stopped) renews nothing.
    /// </summary>
    private async Task JoinAsync(string? commandId, bool joining, CancellationToken stop)
    {
        await StateAsync(commandId, joining, stop);
        bool joined;
        lock (_lock)
        {
            joined = _joined;
        }

        if (joined)
        {
            await _socket.RenewTokenAsync(stop);
        }
    }

    private Task Ignored(string eventName)
    {
        Log.Ignored(_logger, eventName);
        return Task.CompletedTask;
    }

    /// <summary>
    /// <c>nlr</c> (a join) or <c>mst</c> (a glt). The player's row — side stakes, numbering, tickets — is read from the database, the table is the
    /// narrator's; in phase 3 or 4 the row carries the result as <c>pse</c> / <c>pfe</c> give it (GW:261-325).
    /// </summary>
    private async Task StateAsync(string? commandId, bool joining, CancellationToken stop)
    {
        if (_services.Narrator.Current is not { } view || IsStopped(view))
        {
            SendPrivate(Cc30Wire.Error, KenoFrames.Error(Cc30Wire.ServerMaintain, commandId));
            return;
        }

        var balances = await _services.Database.BoundedAsync(token => _services.Ledger.ReadPlayerBalancesAsync([PlayerId], token), stop);
        var mine = await _services.Database.BoundedAsync(token => _services.Store.ReadPlayerRoundAsync(view.Round.Id, PlayerId, token), stop);
        if (_socket.Own(balances) is not { } balance)
        {
            // A player without a main account is a bug elsewhere (CLAUDE.md rule 20): no table for it.
            throw new InvalidOperationException($"Player {PlayerId} has no balances.");
        }

        _services.Room.Join(this, balance);
        lock (_lock)
        {
            _joined = true;
        }

        var id = commandId ?? string.Empty;
        SendVersioned(joining ? Cc30Wire.JoinResult : Cc30Wire.MultiState, version =>
        {
            var player = PlayerState(view, version, mine.Stakes, mine.LastIndex, mine.Tickets, balance.Gold);
            var row = Row(view, player);
            var table = KenoFrames.Table(_services.Narrator.TableState(view, Math.Max(1, view.TableVersion - 1)), view.Facts, view.Board);
            return joining ? KenoFrames.JoinResult(UserId, player, row, table, id) : KenoFrames.MultiState(UserId, KenoRoom.TableId, row, table, id);
        });
        _socket.BalanceChanged(balance);
    }

    /// <summary>
    /// <c>client-betting-request</c> on the side gates (BGT:516-545): taken whole or refused whole by the ledger batch it joins; <c>cbr</c> with the
    /// player's stakes as they stand, or <c>ep 0031</c> — the code that makes the client give the chips back. The tickets' entries the client
    /// keeps beside the gates (<c>ticket_&lt;n&gt;</c>, docs/HOP-DONG-KENO.md §3.1) are skipped; a request of nothing else is answered with the
    /// player's row as it stands. A copy of a bet placed this round (the client resends a command without its ack, under the same commandId) is
    /// left to the first one's answer.
    /// </summary>
    private async Task BetAsync(JsonObject data, string? commandId, CancellationToken stop)
    {
        var view = _services.Narrator.Current;
        bool joined;
        lock (_lock)
        {
            joined = _joined;
        }

        if (view is null || Text(data, "gn") != KenoFrames.GameNumber(view.Round.Gn) || !TryIndex(data, out var index) || !joined)
        {
            RefuseBet(commandId);
            return;
        }

        bool copy;
        lock (_lock)
        {
            NoteRound(view.Round.Id);
            copy = _placed.Contains((index, commandId));
        }

        if (copy)
        {
            Log.CopyLeftToTheFirst(_logger, index);
            return;
        }

        if (!TryStakes(data, out var stakes))
        {
            RefuseBet(commandId);
            return;
        }

        if (stakes.Count == 0)
        {
            // Only the tickets' entries: nothing to take — the row as it stands, under the command (a cbr for it, or the client waits for one).
            await AnswerWithTheRowAsync(view, commandId, stop);
            return;
        }

        if (Interlocked.Increment(ref _inFlight) > MaxRequestsInFlight)
        {
            Interlocked.Decrement(ref _inFlight);
            RefuseBet(commandId);
            return;
        }

        lock (_lock)
        {
            _placed.Add((index, commandId));
            _highestIndex = Math.Max(_highestIndex, index);
        }

        _ = PlaceAsync(view, new BetRequest(Guid.NewGuid(), LoginId, PlayerId, index, stakes), commandId);
    }

    /// <summary>The request numbers and commands this socket remembers are one round's. Under the lock.</summary>
    private void NoteRound(long roundId)
    {
        if (_indexRound != roundId)
        {
            _indexRound = roundId;
            _highestIndex = 0;
            _placed.Clear();
            _orders.Clear();
        }
    }

    /// <summary>Waits for the bet's batch beside the socket's loop, and answers it — with the tickets as the database holds them. Never throws.</summary>
    private async Task PlaceAsync(KenoView view, BetRequest request, string? commandId)
    {
        try
        {
            var placement = await _services.Writer.PlaceAsync(view.Round.Id, _socketKey, request);
            if (placement.Answer is { Fate: KenoBetFate.Taken or KenoBetFate.AlreadyTaken } answer)
            {
                var mine = await ReadMineAsync(view);
                var gold = answer.Balance ?? _services.Room.GoldOf(PlayerId) ?? 0;
                SendVersioned(
                    Cc30Wire.BetResult,
                    version => KenoFrames.BetResult(PlayerState(view, version, answer.Stakes, mine.LastIndex, mine.Tickets, gold), commandId ?? string.Empty));
            }
            else if (!placement.MayBeTaken)
            {
                RefuseBet(commandId);
            }
        }
        catch (Exception ex)
        {
            // The writer's task never faults; this is the answer's read or build, after the money. Nothing more is told: the client asks the state.
            Log.BetFailed(_logger, ex);
        }
        finally
        {
            Interlocked.Decrement(ref _inFlight);
        }
    }

    /// <summary>
    /// <c>bet-number-request</c> (GS:153-178): every ticket of the command bought or refused WHOLE by the store, through the writer's queue in its
    /// order among the socket's bets (<see cref="KenoBetWriter.BuyAsync"/>). Answered <c>cbr</c> under the command — the player's row with every
    /// ticket of the round — or <c>ep 0031</c>, which makes the client mark the command's tickets failed and give their money back (GS:241-263).
    /// 🔴 An outcome nobody knows is answered NOTHING: the tickets may be bought; the client's three seconds run out and the glt it sends then is
    /// answered from the database (GS:167-175; CLAUDE.md rules 10, 19). A copy of a command placed this round is left to the first one's answer.
    /// </summary>
    private Task BuyAsync(JsonObject data, string? commandId)
    {
        var view = _services.Narrator.Current;
        bool joined;
        lock (_lock)
        {
            joined = _joined;
        }

        if (!joined || commandId is not { Length: >= 1 and <= KenoRoundStore.LongestCommandId } || view is null
            || Text(data, "gn") != KenoFrames.GameNumber(view.Round.Gn))
        {
            RefuseBet(commandId);
            return Task.CompletedTask;
        }

        bool copy;
        lock (_lock)
        {
            NoteRound(view.Round.Id);
            copy = _orders.Contains(commandId);
        }

        if (copy)
        {
            Log.OrderCopyLeftToTheFirst(_logger);
            return Task.CompletedTask;
        }

        if (!TryTickets(data, out var lines))
        {
            RefuseBet(commandId);
            return Task.CompletedTask;
        }

        if (Interlocked.Increment(ref _inFlight) > MaxRequestsInFlight)
        {
            Interlocked.Decrement(ref _inFlight);
            RefuseBet(commandId);
            return Task.CompletedTask;
        }

        lock (_lock)
        {
            _orders.Add(commandId);
        }

        _ = PlaceOrderAsync(view, new KenoTicketRequest(Guid.NewGuid(), view.Round.Id, LoginId, PlayerId, commandId, lines));
        return Task.CompletedTask;
    }

    /// <summary>Waits for the order beside the socket's loop, and answers it — with the side stakes as the database holds them. Never throws.</summary>
    private async Task PlaceOrderAsync(KenoView view, KenoTicketRequest order)
    {
        try
        {
            var placement = await _services.Writer.BuyAsync(order);
            if (placement.Outcome is { Verdict: TicketVerdict.Buy or TicketVerdict.Replay } bought)
            {
                var mine = await ReadMineAsync(view);
                var gold = bought.Balance ?? _services.Room.GoldOf(PlayerId) ?? 0;
                SendVersioned(
                    Cc30Wire.BetResult,
                    version => KenoFrames.BetResult(PlayerState(view, version, mine.Stakes, mine.LastIndex, bought.Tickets, gold), order.CommandId));
            }
            else if (!placement.MayBeBought)
            {
                RefuseBet(order.CommandId);
            }
        }
        catch (Exception ex)
        {
            Log.OrderFailed(_logger, ex);
        }
        finally
        {
            Interlocked.Decrement(ref _inFlight);
        }
    }

    /// <summary>The player's row of the round as the database holds it, for a <c>cbr</c> that must carry what its own answer does not.</summary>
    private Task<KenoPlayerRound> ReadMineAsync(KenoView view) =>
        _services.Database.BoundedAsync(token => _services.Store.ReadPlayerRoundAsync(view.Round.Id, PlayerId, token), CancellationToken.None);

    /// <summary>A side bet request with nothing to take: a <c>cbr</c> with the row as it stands.</summary>
    private async Task AnswerWithTheRowAsync(KenoView view, string? commandId, CancellationToken stop)
    {
        var mine = await _services.Database.BoundedAsync(token => _services.Store.ReadPlayerRoundAsync(view.Round.Id, PlayerId, token), stop);
        var gold = _services.Room.GoldOf(PlayerId) ?? 0;
        SendVersioned(
            Cc30Wire.BetResult,
            version => KenoFrames.BetResult(PlayerState(view, version, mine.Stakes, mine.LastIndex, mine.Tickets, gold), commandId ?? string.Empty));
    }

    private void RefuseBet(string? commandId) =>
        SendPrivate(Cc30Wire.Error, KenoFrames.Error(Cc30Wire.BettingActionFailed, commandId));

    /// <summary>Leaving the table is leaving the game: <c>lg</c> (live {groupId, serviceId, gc, cId}; BGT:563-590).</summary>
    private Task LeaveAsync(string? commandId)
    {
        _services.Room.Leave(this);
        lock (_lock)
        {
            _joined = false;
        }

        SendPrivate(Cc30Wire.LeaveGameResult, new JsonObject
        {
            ["groupId"] = KenoWire.ServiceId,
            ["serviceId"] = KenoWire.ServiceId,
            ["gc"] = KenoWire.RoomChannel,
            ["cId"] = commandId ?? "null",
        });
        return Task.CompletedTask;
    }

    /// <summary><c>chat-history</c> ({groupId, listMessageChat, serviceId}, as Sicbo's).</summary>
    private Task ReadChatAsync()
    {
        SendPrivate(Cc30Wire.ChatHistory, new JsonObject
        {
            ["groupId"] = KenoRoom.TableId,
            ["listMessageChat"] = _services.Room.ChatHistory(),
            ["serviceId"] = KenoWire.ServiceId,
        });
        return Task.CompletedTask;
    }

    /// <summary>
    /// <c>chat-message</c> to the table ({senderName, content "&lt;id&gt;:::&lt;text&gt;", groupId, av}, as Sicbo's): a joined player's line
    /// (<see cref="ChatLine"/>), at most <see cref="ChatMaxLength"/> characters and one every
    /// <see cref="ChatEvery"/>, told by the table under the player's id once (<see cref="KenoRoom.Tell"/>).
    /// </summary>
    private Task ChatAsync(JsonObject data)
    {
        var text = ChatLine(Text(data, "content"), UserId);
        lock (_lock)
        {
            if (!_joined || text is null || (_lastChatAt != 0 && _services.Time.GetElapsedTime(_lastChatAt) < ChatEvery))
            {
                return Task.CompletedTask;
            }

            _lastChatAt = _services.Time.GetTimestamp();
        }

        _services.Room.Tell(PlayerId, DisplayName, text.Length > ChatMaxLength ? text[..ChatMaxLength] : text);
        return Task.CompletedTask;
    }

    /// <summary>
    /// The text of a <c>chat-message</c>'s <paramref name="content"/>, which the client writes under its own id, "&lt;id&gt;:::&lt;text&gt;" (the
    /// cc-common chat popup; GameWriter3995.ts:563-584 splits it back): trimmed and taken as the platform takes a chat line
    /// (<see cref="TaiXiu.TaiXiuChatCommand.Line"/>), an emotion only one the client has — Roulette's and Sicbo's rules. Null — the line is
    /// dropped — for a line under another id than <paramref name="userId"/>, an empty one, or an emotion the client does not have.
    /// </summary>
    internal static string? ChatLine(string? content, string userId)
    {
        var prefix = userId + Cc30Wire.ChatIdSeparator;
        if (content is null || !content.StartsWith(prefix, StringComparison.Ordinal)
            || TaiXiu.TaiXiuChatCommand.Line(content[prefix.Length..].Trim()) is not { Length: > 0 } text)
        {
            return null;
        }

        if (!text.StartsWith(Cc30Wire.EmotionPrefix, StringComparison.Ordinal))
        {
            return text;
        }

        return int.TryParse(text.AsSpan(Cc30Wire.EmotionPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var emotion)
            && emotion is >= 1 and <= Cc30Wire.TotalEmotions
                ? text
                : null;
    }

    private KenoPlayerState PlayerState(
        KenoView view, long version, IReadOnlyDictionary<int, long> stakes, long lastIndex, IReadOnlyList<HeldTicket> tickets, long gold)
    {
        long index;
        lock (_lock)
        {
            index = Math.Max(lastIndex, _indexRound == view.Round.Id ? _highestIndex : 0);
        }

        return new KenoPlayerState(
            version,
            view.Round.Gn,
            KenoRoom.TableId,
            new KenoSeat(PlayerId, DisplayName, KenoRoom.AvatarOf(PlayerId), gold),
            stakes,
            index,
            lastIndex,
            [.. tickets.Select(ticket => new KenoTicket(ticket.Index, ticket.Numbers, ticket.Amount))]);
    }

    /// <summary>
    /// The player's row for a join or catch-up: in phase 3 it carries the balls as <c>pse</c> gives them, in phase 4 the wins as <c>pfe</c> does.
    /// A refunded round is never told past phase 2 (KenoNarration.Shown).
    /// </summary>
    private static JsonObject Row(KenoView view, KenoPlayerState player)
    {
        if (!view.ResultShown || view.Reveal is not { } reveal)
        {
            return KenoFrames.Player(player);
        }

        if (view.WinsShown)
        {
            return KenoFrames.PlayerInFinish(player, view.StartsMilliseconds, view.EndMilliseconds, reveal, view.Wins!, view.Jackpot);
        }

        var times = view.Round.Times;
        return KenoFrames.PlayerInShowResult(
            player,
            times.Reveals.ToUnixTimeMilliseconds(),
            Math.Max(times.Settles.ToUnixTimeMilliseconds(), view.Phase == KenoPhase.ShowResult ? view.EndMilliseconds : 0),
            reveal,
            view.Wins?.Players.GetValueOrDefault(player.Me.PlayerId));
    }

    private bool IsStopped(KenoView view) =>
        _services.Narrator.Closed
        || (!view.Round.IsLive && _services.Clock.Now > view.Round.Times.Ends + StoppedAfter);

    private static bool TryIndex(JsonObject data, out long index)
    {
        index = 0;
        return FrameValues.TryInteger(data["idx"], out index) && index is >= 1 and <= int.MaxValue;
    }

    /// <summary>
    /// <c>bettingDetails</c>: [{type: a gate id, betAmount: whole coins}] (BGT:516-574; bt-betting-gate-manager.ts:215-224), a TOTAL for each. The
    /// client writes the gate as a STRING; a number or a string of digits is read, the tickets' entries (<c>ticket_&lt;n&gt;</c>) skipped, anything
    /// else refuses the request. What the rules refuse — a gate twice, below the minimum, over a limit — the batch decides (BetAdmission).
    /// </summary>
    private static bool TryStakes(JsonObject data, out IReadOnlyList<BetStake> stakes)
    {
        stakes = [];
        if (data["bettingDetails"] is not JsonArray { Count: >= 1 and <= MaxBettingDetails } details)
        {
            return false;
        }

        var list = new List<BetStake>(details.Count);
        foreach (var detail in details)
        {
            if (detail is not JsonObject item)
            {
                return false;
            }

            if (item["type"] is JsonValue type && type.TryGetValue<string>(out var name) && name.StartsWith(TicketGatePrefix, StringComparison.Ordinal))
            {
                continue;
            }

            if (!TryWhole(item["type"], out var gate) || gate > int.MaxValue || !Gates.IsValid((int)gate)
                || !TryWhole(item["betAmount"], out var amount) || amount < 1)
            {
                return false;
            }

            list.Add(new BetStake((int)gate, amount));
        }

        stakes = list;
        return true;
    }

    /// <summary>
    /// <c>bettingDetails</c> of a ticket order: [{index, betAmount, numbers, save}] (GS:153-178; docs/HOP-DONG-KENO.md §3.2). <c>index</c> and
    /// <c>betAmount</c> whole numbers; <c>numbers</c> an array of numbers — or of strings of digits, as a rebuy sends them —; <c>save</c> true or
    /// absent. At most <see cref="TicketAdmission.MostTicketsInARound"/> tickets; what the rules refuse the store decides (TicketAdmission).
    /// </summary>
    private static bool TryTickets(JsonObject data, out IReadOnlyList<TicketLine> lines)
    {
        lines = [];
        if (data["bettingDetails"] is not JsonArray { Count: >= 1 and <= TicketAdmission.MostTicketsInARound } details)
        {
            return false;
        }

        var list = new List<TicketLine>(details.Count);
        foreach (var detail in details)
        {
            if (detail is not JsonObject item
                || !TryWhole(item["index"], out var index) || index is < 1 or > int.MaxValue
                || !TryWhole(item["betAmount"], out var amount) || amount < 1
                || item["numbers"] is not JsonArray { Count: >= 1 and <= TicketPaytable.MostNumbers + 1 } numbers)
            {
                return false;
            }

            var picked = new List<int>(numbers.Count);
            foreach (var number in numbers)
            {
                if (!TryWhole(number, out var ball) || ball > Balls.Count)
                {
                    return false;
                }

                picked.Add((int)ball);
            }

            var save = item["save"] is JsonValue flag && flag.TryGetValue<bool>(out var saved) && saved;
            list.Add(new TicketLine((int)index, picked, amount, save));
        }

        lines = list;
        return true;
    }

    /// <summary>A whole number written as a JSON number, or as a string of at most 16 decimal digits (no sign, no point).</summary>
    private static bool TryWhole(JsonNode? node, out long value)
    {
        if (FrameValues.TryInteger(node, out value))
        {
            return true;
        }

        value = 0;
        return node is JsonValue text && text.TryGetValue<string>(out var digits)
            && digits.Length is >= 1 and <= 16 && digits.All(char.IsAsciiDigit)
            && long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    private static string? Text(JsonObject data, string key) => Cc30Session.Text(data, key);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "A Keno bet was taken and its answer could not be built; the client asks the state")]
        public static partial void BetFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Error, Message = "A Keno ticket order could not be answered; the client asks the state")]
        public static partial void OrderFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Keno request {Event} ignored")]
        public static partial void Ignored(ILogger logger, string @event);

        [LoggerMessage(Level = LogLevel.Debug, Message = "A copy of a Keno ticket order, placed this round, is left to the first one's answer")]
        public static partial void OrderCopyLeftToTheFirst(ILogger logger);

        [LoggerMessage(Level = LogLevel.Debug, Message = "A copy of Keno bet {Index}, placed this round, is left to the first one's answer")]
        public static partial void CopyLeftToTheFirst(ILogger logger, long index);
    }
}
