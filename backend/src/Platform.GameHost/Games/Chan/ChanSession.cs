using System.Collections.Frozen;
using System.Globalization;
using System.Text.Json.Nodes;
using Games.Chan;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Chan;
using Platform.Protocol.Cc30;
using Platform.Protocol.Chan;

namespace Platform.GameHost.Games.Chan;

/// <summary>What every Chắn seat of the host shares; what is no game's is the socket's (<see cref="Cc30Services"/>).</summary>
internal sealed record ChanServices(ChanRoundStore Store, ILedgerAccounts Ledger, DatabaseWork Database, ChanNarrator Narrator, IRandomSource Random, TimeProvider Time);

/// <summary>Chắn on the host's cc30 socket (<see cref="ICc30Game"/>, service "7992").</summary>
internal sealed class ChanGame(ChanServices services, ILoggerFactory loggers) : ICc30Game
{
    private readonly ILogger _logger = loggers.CreateLogger<ChanSession>();

    public string ServiceId => ChanWire.ServiceId;

    /// <inheritdoc />
    public short GameId => ChanHosting.GameId;

    /// <summary>
    /// A sitting (a group, quick join, a new table, a code, an invite) and play again: refused to a person banned from the game (part B2, Q5).
    /// Every other request goes on — a round's moves, its win and its call; a ready (the start takes a banned person's mark back).
    /// </summary>
    public static readonly FrozenSet<string> StakeRequests = new[]
    {
        ChanWire.JoinGroup,
        ChanWire.QuickJoin,
        ChanWire.CreateTable,
        ChanWire.JoinWithCode,
        ChanWire.PlayAgain,
        ChanWire.JoinWithInvite,
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <inheritdoc />
    public IReadOnlySet<string> Stakes => StakeRequests;

    /// <summary>Chắn's own "closed for maintenance" (ep 0099).</summary>
    public void RefuseBanned(Cc30Session socket, string? commandId, string words) =>
        socket.SendPrivate(ChanWire.Error, ChanWire.ErrorFrame(ChanWire.ServerMaintain, commandId), ChanWire.ServiceId);

    public ICc30Seat Seat(Cc30Session socket) => new ChanSession(socket, services, _logger);

    public void Offer(PlayerBalances balances) => services.Narrator.Offer(balances);
}

/// <summary>
/// Chắn's part of one cc30 socket of a logged-in player (docs/HOP-DONG-CHAN.md §4, §11): the lobby (the join, a group, quick join, a
/// private table and its code, play again, the help box), the table (ready, start, leave) and the round's moves. Every command is one
/// transaction of the store; its answer is sent after the COMMIT through the socket's watch — the narration names the command in the
/// frame of the move it made (<see cref="ChanNarration"/>).
/// </summary>
internal sealed partial class ChanSession : ICc30Seat
{
    private readonly Cc30Session _socket;
    private readonly ChanServices _services;
    private readonly ILogger _logger;
    private readonly Lock _lock = new();
    private ChanWatch? _watch;

    public ChanSession(Cc30Session socket, ChanServices services, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(services);
        _socket = socket;
        _services = services;
        _logger = logger;
    }

    private long PlayerId => _socket.PlayerId;

    /// <summary>At a table: its token is renewed while it is.</summary>
    public bool Seated => CurrentWatch() is not null;

    /// <summary>The socket ended: the narrator forgets it. Its seat stays (the machine plays for it) until the driver releases it.</summary>
    public void Released() => Unwatch();

    public Task HandleAsync(string eventName, JsonObject data, string? commandId, CancellationToken stop) => eventName switch
    {
        ChanWire.JoinGame => JoinGameAsync(null, commandId, stop),
        ChanWire.JoinWithInvite => JoinGameAsync(TableOf(data), commandId, stop),
        Cc30Wire.LatestState => LatestAsync(commandId, stop),
        ChanWire.JoinGroup => JoinAsync(token => GroupAsync(Number(data, "groupId"), token), commandId, stop),
        ChanWire.QuickJoin => JoinAsync(token => QuickAsync(Number(data, "groupId"), Number(data, "type"), token), commandId, stop),
        ChanWire.CreateTable => JoinAsync(
            token => CreateAsync(Number(data, "groupId"), Number(data, "type"), Number(data, "capacity"), Number(data, "betAmount"), token), commandId, stop),
        ChanWire.JoinWithCode => JoinAsync(token => CodeAsync(Text(data, "code"), token), commandId, stop),
        ChanWire.PlayAgain => JoinAsync(
            token => AgainAsync(Number(data, "luatUType"), Number(data, "denLangType"), Number(data, "betAmount"), token), commandId, stop),
        ChanWire.TableInfo => TableInfoAsync(Text(data, "code"), commandId, stop),
        ChanWire.ReadHelp => HelpAsync(commandId, stop),
        ChanWire.JoinLobby => LobbyAnswerAsync(ChanWire.JoinLobbyResult, commandId, stop),
        ChanWire.LeaveLobby => LobbyAnswerAsync(ChanWire.LeaveLobbyResult, commandId, stop),
        ChanWire.LeaveTable => LeaveAsync(commandId, stop),
        ChanWire.Ready => ReadyAsync(commandId, stop),
        ChanWire.HostStart => StartAsync(commandId, stop),
        ChanWire.DealerDraw => DealerDrawAsync(data, commandId, stop),
        ChanWire.Draw => MoveAsync(new Move.Draw(), commandId, stop),
        ChanWire.Eat => CardAsync(data, "selectCard", card => new Move.Eat(card), commandId, stop),
        ChanWire.Discard => CardAsync(data, "cardId", card => new Move.Discard(card), commandId, stop),
        ChanWire.Pass => MoveAsync(new Move.Pass(), commandId, stop),
        ChanWire.Claim => MoveAsync(new Move.Claim(), commandId, stop),
        ChanWire.SkipClaim => MoveAsync(new Move.SkipClaim(), commandId, stop),
        ChanWire.ReturnCard => CardAsync(data, "cardId", card => new Move.ReturnCard(card), commandId, stop),
        ChanWire.DeclareWin => MoveAsync(new Move.DeclareWin(), commandId, stop),
        ChanWire.SkipWin => MoveAsync(new Move.SkipWin(), commandId, stop),
        ChanWire.ClaimWin => MoveAsync(new Move.ClaimWin(), commandId, stop),
        ChanWire.SkipClaimWin => MoveAsync(new Move.SkipClaimWin(), commandId, stop),
        ChanWire.Call => CallAsync(data, commandId, stop),
        Cc30Wire.ReadChat => ReadChatAsync(),
        ChanWire.Active => Task.CompletedTask,
        _ => Ignored(eventName),
    };

    // ---------------------------------------------------------------------------------------------------------------------
    // The lobby
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>cjg</c> (BGS:584-603) — or <c>cjti</c>, an invitation naming a table: the lobby, or — the player sits at a table, or just sat at the
    /// invited one — straight to it (<c>userInfo.tableId</c>, BGS:538-562). <c>mdu.av</c> must be there, or the client throws (BTD:783).
    /// </summary>
    private async Task JoinGameAsync(long? invited, string? commandId, CancellationToken stop)
    {
        var wallet = await WalletAsync(stop);
        if (invited is { } table)
        {
            await _services.Database.BoundedAsync(token => _services.Store.JoinTableAsync(table, PlayerId, wallet, token), stop);
        }

        var lobby = await _services.Narrator.LobbyAsync(stop);
        var user = new JsonObject
        {
            ["mdu"] = new JsonObject
            {
                ["dn"] = ChanWire.Clean(_socket.DisplayName),
                ["av"] = ChanWire.Clean(Cc30Rest.AvatarOf(PlayerId)),
                ["eui"] = _socket.UserId,
                ["mn"] = wallet,
            },
        };
        var seatedAt = await _services.Database.BoundedAsync(token => _services.Store.SeatTableOfAsync(PlayerId, token), stop);
        if (seatedAt is { } at && await ReadSeatedAsync(at, stop) is { } read)
        {
            var watch = WatchAt(read.Table.Id);
            var wallets = await _services.Narrator.WalletsAsync(read, stop);
            watch.Show(read, read.Clock.ToUnixTimeMilliseconds(), wallets, ChanWire.JoinGameResult, (player, tableFrame) =>
            {
                var id = ChanWire.TableId(read.Table.Id);
                user["tableId"] = id;
                var json = new JsonObject { [ChanWire.ServiceId] = ChanLobby.Room(lobby), ["userInfo"] = user, [_socket.UserId] = player, [id] = tableFrame };
                ChanWire.AddCommand(json, commandId);
                return json;
            });
            _services.Narrator.Watch(watch);
            await _socket.RenewTokenAsync(stop);
            return;
        }

        var answer = new JsonObject { [ChanWire.ServiceId] = ChanLobby.Room(lobby), ["userInfo"] = user };
        ChanWire.AddCommand(answer, commandId);
        _socket.SendPrivate(ChanWire.JoinGameResult, answer, ChanWire.ServiceId);
    }

    /// <summary><c>glt</c> ⇒ <c>mst</c> (GS:898-958): at its table, the player's state with <c>tbId</c> and the table; otherwise the lobby.</summary>
    private async Task LatestAsync(string? commandId, CancellationToken stop)
    {
        var seatedAt = await _services.Database.BoundedAsync(token => _services.Store.SeatTableOfAsync(PlayerId, token), stop);
        if (seatedAt is { } at && await ReadSeatedAsync(at, stop) is { } read)
        {
            Unwatch();
            var watch = WatchAt(read.Table.Id);
            var wallets = await _services.Narrator.WalletsAsync(read, stop);
            watch.Show(read, read.Clock.ToUnixTimeMilliseconds(), wallets, ChanWire.MultiState, (player, tableFrame) =>
            {
                var id = ChanWire.TableId(read.Table.Id);
                player["tbId"] = id;
                var json = new JsonObject { [_socket.UserId] = player, [id] = tableFrame };
                ChanWire.AddCommand(json, commandId);
                return json;
            });
            _services.Narrator.Watch(watch);
            await _socket.RenewTokenAsync(stop);
            return;
        }

        Unwatch();
        var lobby = await _services.Narrator.LobbyAsync(stop);
        var answer = new JsonObject { [ChanWire.ServiceId] = ChanLobby.Room(lobby) };
        ChanWire.AddCommand(answer, commandId);
        _socket.SendPrivate(ChanWire.MultiState, answer, ChanWire.ServiceId);
    }

    /// <summary>
    /// A join that seats the player (<c>cjt</c>, <c>cqjt</c>, <c>cct</c>, <c>cjtc</c>, <c>pag</c>): answered by <c>jtr</c> naming the command —
    /// the table under its id as <c>groupId</c>, the player under its user id (GS:693-721) — or by <c>ep</c> with the reason.
    /// </summary>
    private async Task JoinAsync(Func<CancellationToken, Task<ChanAnswer>> join, string? commandId, CancellationToken stop)
    {
        var answer = await _services.Database.BoundedAsync(join, stop);
        if (!answer.Done || answer.TableId is not { } table || await ReadSeatedAsync(table, stop) is not { } read)
        {
            Refuse(commandId, answer.Refusal switch
            {
                ChanRefusal.NotEnoughMoney => ChanWire.NotEnoughToPlay,
                ChanRefusal.TableFull => ChanWire.TableFull,
                ChanRefusal.GameClosed => ChanWire.ServerMaintain,
                ChanRefusal.SeatedElsewhere => ChanWire.RoundStarted,
                ChanRefusal.BadRequest => ChanWire.TableHidden,
                _ => ChanWire.TableGone,
            });
            return;
        }

        Unwatch();
        var watch = WatchAt(table);
        var wallets = await _services.Narrator.WalletsAsync(read, stop);
        watch.Show(read, read.Clock.ToUnixTimeMilliseconds(), wallets, ChanWire.JoinTableResult, (player, tableFrame) =>
        {
            var id = ChanWire.TableId(table);
            var json = new JsonObject { ["groupId"] = id, [_socket.UserId] = player, [id] = tableFrame };
            ChanWire.AddCommand(json, commandId);
            return json;
        });
        _services.Narrator.Watch(watch);
        _services.Narrator.Wake();
        await _socket.RenewTokenAsync(stop);
    }

    /// <summary><c>cjt</c> {groupId}: a seat in the lobby tile's group.</summary>
    private async Task<ChanAnswer> GroupAsync(long? groupId, CancellationToken stop) =>
        groupId is { } group
            ? await _services.Store.JoinGroupAsync(group, PlayerId, await WalletAsync(stop), stop)
            : ChanAnswer.Refused(ChanRefusal.BadRequest);

    /// <summary>
    /// <c>cqjt</c> {type, groupId} (PopupQuickJoin7992.ts:188-210): the hall entry and rule chosen — the dearest of its groups the wallet
    /// reaches, four seats before two.
    /// </summary>
    private async Task<ChanAnswer> QuickAsync(long? hallId, long? rule, CancellationToken stop)
    {
        var wallet = await WalletAsync(stop);
        var groups = await _services.Store.ReadGroupsAsync(stop);
        var group = groups.Where(group => group.HallId == hallId && (int)group.Rule == rule && group.Enabled && group.EntryLeast * group.Stake <= wallet)
            .OrderByDescending(group => group.Stake).ThenByDescending(group => group.Capacity).FirstOrDefault();
        return group is null
            ? ChanAnswer.Refused(groups.Any(other => other.HallId == hallId && (int)other.Rule == rule) ? ChanRefusal.NotEnoughMoney : ChanRefusal.BadRequest)
            : await _services.Store.JoinGroupAsync(group.Id, PlayerId, wallet, stop);
    }

    /// <summary>
    /// <c>cct</c> {betAmount, capacity, type, groupId} (PopupCreateTable7992.ts:284-302): <c>groupId</c> is the first hall entry of the chosen
    /// đền làng with the rule, the stake any of <c>bln</c>'s — the private table goes to the hall entry of that đền làng whose stakes hold it.
    /// </summary>
    private async Task<ChanAnswer> CreateAsync(long? hallId, long? rule, long? capacity, long? stake, CancellationToken stop)
    {
        var halls = await _services.Store.ReadHallsAsync(stop);
        if (halls.FirstOrDefault(hall => hall.Id == hallId) is not { } asked || rule is not { } chosen || stake is not { } amount)
        {
            return ChanAnswer.Refused(ChanRefusal.BadRequest);
        }

        var hall = halls.FirstOrDefault(hall => hall.Enabled && hall.DenLang == asked.DenLang && hall.Stakes.Contains(amount)
                                                && hall.Rules.Any(entry => (int)entry.Rule == chosen));
        if (hall is null)
        {
            return ChanAnswer.Refused(ChanRefusal.BadRequest);
        }

        var size = hall.Rules.Where(entry => (int)entry.Rule == chosen).Select(entry => entry.Capacity)
            .OrderByDescending(entry => entry == capacity).ThenByDescending(entry => entry).First();
        return await _services.Store.CreatePrivateAsync(hall.Id, (WinRule)chosen, size, amount, PlayerId, await WalletAsync(stop), _services.Random, stop);
    }

    /// <summary><c>cjtc</c> {code}: a seat at the open private table of this code.</summary>
    private async Task<ChanAnswer> CodeAsync(string? code, CancellationToken stop) =>
        code is { Length: 4 }
            ? await _services.Store.JoinCodeAsync(code, PlayerId, await WalletAsync(stop), stop)
            : ChanAnswer.Refused(ChanRefusal.NoTable);

    /// <summary><c>pag</c> {luatUType, denLangType, betAmount} (LastGameInfo7992.ts:122-125): a group of that rule, đền làng and stake.</summary>
    private async Task<ChanAnswer> AgainAsync(long? rule, long? denLang, long? stake, CancellationToken stop)
    {
        var groups = await _services.Store.ReadGroupsAsync(stop);
        var group = groups.Where(group => (int)group.Rule == rule && group.DenLang == denLang && group.Stake == stake && group.Enabled)
            .OrderByDescending(group => group.Capacity).FirstOrDefault();
        return group is null
            ? ChanAnswer.Refused(ChanRefusal.BadRequest)
            : await _services.Store.JoinGroupAsync(group.Id, PlayerId, await WalletAsync(stop), stop);
    }

    /// <summary>
    /// <c>gtc</c> {code} ⇒ <c>tbci</c> {cs "phase:time", ti, tId, dtp} (GS:634-672): what the confirm box shows of a private table — or
    /// <c>ep</c> 0021. The client sends it twice; both are answered.
    /// </summary>
    private async Task TableInfoAsync(string? code, string? commandId, CancellationToken stop)
    {
        var found = code is { Length: 4 } ? await _services.Database.BoundedAsync(token => _services.Store.FindCodeAsync(code, token), stop) : null;
        var read = found is null ? null : await _services.Database.BoundedAsync(token => _services.Store.ReadTableAsync(found.Id, token), stop);
        if (read is null)
        {
            Refuse(commandId, ChanWire.TableGone);
            return;
        }

        var wallets = await _services.Narrator.WalletsAsync(read, stop);
        var scene = ChanNarration.Now(read, read.Clock.ToUnixTimeMilliseconds(), wallets, new ChanViewer(PlayerId, _socket.DisplayName));
        var answer = new JsonObject
        {
            ["cs"] = string.Create(CultureInfo.InvariantCulture, $"{scene.Phase.Phase}:{scene.Phase.Starts}"),
            ["ti"] = ChanView.Info(scene),
            ["tId"] = ChanWire.TableId(read.Table.Id),
            ["dtp"] = (int)read.Table.DenLang,
        };
        ChanWire.AddCommand(answer, commandId);
        _socket.SendPrivate(ChanWire.TableInfoResult, answer, ChanWire.ServiceId);
    }

    /// <summary><c>glr</c> ⇒ <c>glr</c> {"7992": {hiln}} (PopupHelp7992.ts:68-81; DIR:88-97, 408-424): the help box's entry ranges.</summary>
    private async Task HelpAsync(string? commandId, CancellationToken stop)
    {
        var lobby = await _services.Narrator.LobbyAsync(stop);
        var answer = new JsonObject { [ChanWire.ServiceId] = new JsonObject { ["hiln"] = ChanLobby.Help(lobby) } };
        ChanWire.AddCommand(answer, commandId);
        _socket.SendPrivate(ChanWire.HelpResult, answer, ChanWire.ServiceId);
    }

    /// <summary><c>cjr</c> / <c>clr</c> (DIR:71-87): no screen sends them; answered with the room, as the framework reads it.</summary>
    private async Task LobbyAnswerAsync(string answerName, string? commandId, CancellationToken stop)
    {
        var lobby = await _services.Narrator.LobbyAsync(stop);
        var answer = new JsonObject { [ChanWire.ServiceId] = ChanLobby.Room(lobby) };
        ChanWire.AddCommand(answer, commandId);
        _socket.SendPrivate(answerName, answer, ChanWire.ServiceId);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The table
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary><c>clt</c> ⇒ <c>ltb</c> with the lobby (BBS:184-195) — refused while the player is dealt in a round still in play.</summary>
    private async Task LeaveAsync(string? commandId, CancellationToken stop)
    {
        var answer = await _services.Database.BoundedAsync(token => _services.Store.LeaveAsync(PlayerId, token), stop);
        if (!answer.Done && answer.Refusal == ChanRefusal.InRound)
        {
            Refuse(commandId, ChanWire.RoundStarted);
            return;
        }

        Unwatch();
        _services.Narrator.Wake();
        var lobby = await _services.Narrator.LobbyAsync(stop);
        var leave = new JsonObject { [ChanWire.ServiceId] = ChanLobby.Room(lobby) };
        ChanWire.AddCommand(leave, commandId);
        _socket.SendPrivate(ChanWire.LeaveTableResult, leave, ChanWire.ServiceId);
    }

    /// <summary><c>pr</c> ⇒ <c>pr</c>: ready for the next round (WaitingState7992.ts:161, 194).</summary>
    private async Task ReadyAsync(string? commandId, CancellationToken stop)
    {
        if (CurrentWatch() is not { } watch)
        {
            Refuse(commandId, ChanWire.TableGone);
            return;
        }

        var answer = await _services.Database.BoundedAsync(token => _services.Store.ReadyAsync(PlayerId, token), stop);
        if (!answer.Done && answer.Refusal != ChanRefusal.InRound)
        {
            Refuse(commandId, ChanWire.TableGone);
            return;
        }

        await AnswerAsync(watch, ChanWire.ReadyResult, commandId, stop);
    }

    /// <summary><c>hr</c> ⇒ <c>hr</c>: the owner starts the round — every seat's hold taken in one transaction (the store).</summary>
    private async Task StartAsync(string? commandId, CancellationToken stop)
    {
        if (CurrentWatch() is not { } watch)
        {
            Refuse(commandId, ChanWire.TableGone);
            return;
        }

        var (answer, _) = await _services.Database.BoundedAsync(token => _services.Store.StartAsync(watch.TableId, PlayerId, _services.Random, token), stop);
        if (!answer.Done)
        {
            Refuse(commandId, answer.Refusal == ChanRefusal.NotEnoughMoney ? ChanWire.NotEnoughToPlay : ChanWire.StartFailed);
            return;
        }

        await AnswerAsync(watch, ChanWire.HostStartResult, commandId, stop);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Moves
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>cbc</c> (DealCard7992.ts:291-310): first {nocIndex} — the stock's group — then {index, nocIndex} — the group whose top card finds the
    /// dealer. A flip whose stock was never told is played after it (its own command id "…-flip", which still holds the client's).
    /// </summary>
    private async Task DealerDrawAsync(JsonObject data, string? commandId, CancellationToken stop)
    {
        if (CurrentWatch() is not { } watch || commandId is null || Number(data, "nocIndex") is not { } stock)
        {
            Refuse(commandId, ChanWire.NotYourTurn);
            return;
        }

        var flip = Number(data, "index") is { } index and >= 1 ? (int)index : (int?)null;
        var read = await ReadSeatedAsync(watch.TableId, stop);
        var chosen = read?.Round is { Status: ChanRoundRead.Playing } round && round.Round.StockGroup is not null;
        if (!chosen)
        {
            var first = await _services.Database.BoundedAsync(token => _services.Store.MoveAsync(watch.TableId, PlayerId, commandId, new Move.ChooseStock((int)stock), token), stop);
            if (flip is null || first.Outcome == ChanMoveOutcome.Refused)
            {
                await AnsweredAsync(watch, first, ChanWire.DealerDrawResult, commandId, stop);
                return;
            }
        }

        if (flip is { } group)
        {
            var id = chosen ? commandId : (commandId.Length > 59 ? commandId[..59] : commandId) + "-flip";
            var second = await _services.Database.BoundedAsync(token => _services.Store.MoveAsync(watch.TableId, PlayerId, id, new Move.ChooseFlip(group), token), stop);
            await AnsweredAsync(watch, second, ChanWire.DealerDrawResult, commandId, stop);
            return;
        }

        await AnswerAsync(watch, ChanWire.DealerDrawResult, commandId, stop);
    }

    /// <summary>A move naming a card of the player's (<c>cec</c> {selectCard}, <c>cpc</c> / <c>ctc</c> {cardId}).</summary>
    private Task CardAsync(JsonObject data, string key, Func<Card, Move> move, string? commandId, CancellationToken stop) =>
        Number(data, key) is { } id and >= 0 and < Card.DeckSize
            ? MoveAsync(move(new Card((int)id)), commandId, stop)
            : RefuseAsync(commandId, Refusal.BadCard);

    /// <summary><c>cx</c> {type: [pattern, …]} (PopupResult7992.ts:355-420): the call, each pattern repeated as many times as called.</summary>
    private Task CallAsync(JsonObject data, string? commandId, CancellationToken stop)
    {
        if (data["type"] is not JsonArray types)
        {
            return RefuseAsync(commandId, Refusal.CannotCall);
        }

        var ids = new List<int>();
        foreach (var type in types)
        {
            if (type is not JsonValue value || !value.TryGetValue<int>(out var id) && !(value.TryGetValue<double>(out var real) && (id = (int)real) == real))
            {
                return RefuseAsync(commandId, Refusal.CannotCall);
            }

            ids.Add(id);
        }

        return PatternTally.FromIds(ids) is { } called ? MoveAsync(new Move.CallOut(called), commandId, stop) : RefuseAsync(commandId, Refusal.CannotCall);
    }

    /// <summary>
    /// A move: one transaction of the store, answered after its COMMIT — the narration names the command in the frame of the move; a command
    /// sent again is answered with the state now; a refused one by <c>ep</c> with the round's reason (CFG:274-288).
    /// </summary>
    private async Task MoveAsync(Move move, string? commandId, CancellationToken stop)
    {
        if (CurrentWatch() is not { } watch || commandId is null)
        {
            Refuse(commandId, ChanWire.NotYourTurn);
            return;
        }

        var result = await _services.Database.BoundedAsync(token => _services.Store.MoveAsync(watch.TableId, PlayerId, commandId, move, token), stop);
        await AnsweredAsync(watch, result, ChanNarration.AnswerOf(move), commandId, stop);
    }

    private async Task AnsweredAsync(ChanWatch watch, ChanMoveResult result, string answerName, string commandId, CancellationToken stop)
    {
        switch (result.Outcome)
        {
            case ChanMoveOutcome.Applied:
                _services.Narrator.Wake();
                if (await ReadSeatedAsync(watch.TableId, stop) is { } read)
                {
                    watch.Tell(read, read.Clock.ToUnixTimeMilliseconds(), await _services.Narrator.WalletsAsync(read, stop));
                }

                break;
            case ChanMoveOutcome.AlreadyApplied:
                await AnswerAsync(watch, answerName, commandId, stop);
                break;
            case ChanMoveOutcome.Refused:
                Refuse(commandId, CodeOf(result.Refusal ?? Refusal.NotYourTurn));
                break;
            default:
                Refuse(commandId, ChanWire.NotYourTurn);
                break;
        }
    }

    /// <summary>A round's refusal as the client's code (Moves.cs; CFG:274-288).</summary>
    public static string CodeOf(Refusal refusal) => refusal switch
    {
        Refusal.BadCard => "0121",
        Refusal.CannotClaim => "0118",
        Refusal.CannotWin => "0119",
        Refusal.Flagged => "0120",
        Refusal.CannotDraw => "0123",
        Refusal.AlreadyDeclared => "0127",
        Refusal.CannotCall => "0128",
        Refusal.AlreadyCalled => "0129",
        _ => ChanWire.NotYourTurn,
    };

    // ---------------------------------------------------------------------------------------------------------------------
    // Shared
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary><c>chat-history</c> ({groupId, listMessageChat, serviceId}, as the other cc30 games'): the table's chat is not kept yet.</summary>
    private Task ReadChatAsync()
    {
        if (CurrentWatch() is { } watch)
        {
            _socket.SendPrivate(Cc30Wire.ChatHistory, new JsonObject
            {
                ["groupId"] = ChanWire.TableId(watch.TableId),
                ["listMessageChat"] = new JsonArray(),
                ["serviceId"] = ChanWire.ServiceId,
            }, ChanWire.ServiceId);
        }

        return Task.CompletedTask;
    }

    /// <summary>After a command committed: what happened told, then the state now under the command's answer.</summary>
    private async Task AnswerAsync(ChanWatch watch, string answerName, string? commandId, CancellationToken stop)
    {
        _services.Narrator.Wake();
        if (await ReadSeatedAsync(watch.TableId, stop) is { } read)
        {
            watch.Answer(read, read.Clock.ToUnixTimeMilliseconds(), await _services.Narrator.WalletsAsync(read, stop), answerName, commandId);
        }
    }

    private Task RefuseAsync(string? commandId, Refusal refusal)
    {
        Refuse(commandId, CodeOf(refusal));
        return Task.CompletedTask;
    }

    /// <summary><c>ep</c>: the client reads the last element — its code and the command it answers (CFG:35-71).</summary>
    private void Refuse(string? commandId, string code) =>
        _socket.SendPrivate(ChanWire.Error, ChanWire.ErrorFrame(code, commandId), ChanWire.ServiceId);

    /// <summary>The table read whole, when this player sits there.</summary>
    private async Task<ChanTableRead?> ReadSeatedAsync(long tableId, CancellationToken stop)
    {
        var read = await _services.Database.BoundedAsync(token => _services.Store.ReadTableAsync(tableId, token), stop);
        return read is not null && read.Seats.Any(seat => seat.PlayerId == PlayerId) ? read : null;
    }

    private ChanWatch WatchAt(long tableId)
    {
        lock (_lock)
        {
            if (_watch is { Gone: false } kept && kept.TableId == tableId)
            {
                return kept;
            }
        }

        Unwatch();
        var watch = new ChanWatch(_socket, tableId, new ChanViewer(PlayerId, _socket.DisplayName));
        lock (_lock)
        {
            _watch = watch;
        }

        return watch;
    }

    private void Unwatch()
    {
        ChanWatch? watch;
        lock (_lock)
        {
            watch = _watch;
            _watch = null;
        }

        if (watch is not null)
        {
            _services.Narrator.Unwatch(watch);
        }
    }

    private ChanWatch? CurrentWatch()
    {
        lock (_lock)
        {
            return _watch is { Gone: false } watch ? watch : null;
        }
    }

    private async Task<long> WalletAsync(CancellationToken stop)
    {
        var balances = await _services.Database.BoundedAsync(token => _services.Ledger.ReadPlayerBalancesAsync([PlayerId], token), stop);
        return _socket.Own(balances)?.Gold ?? throw new InvalidOperationException($"Player {PlayerId} has no balances.");
    }

    private static long? TableOf(JsonObject data) =>
        ChanWire.TryParseTableId(Text(data, "tableId"), out var table) ? table : Number(data, "tableId") is { } number and > 0 ? number : null;

    /// <summary>A request's whole number — written as a number, or as its digits — or null.</summary>
    private static long? Number(JsonObject data, string key) => data[key] switch
    {
        JsonValue value when value.TryGetValue<long>(out var whole) => whole,
        JsonValue value when value.TryGetValue<double>(out var real) && real == Math.Floor(real) && Math.Abs(real) < 9e15 => (long)real,
        JsonValue value when value.TryGetValue<string>(out var text) && long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed) => parsed,
        _ => null,
    };

    private static string? Text(JsonObject data, string key) => data[key] switch
    {
        JsonValue value when value.TryGetValue<string>(out var text) => text,
        JsonValue value when value.TryGetValue<long>(out var number) => number.ToString(CultureInfo.InvariantCulture),
        _ => null,
    };

    private Task Ignored(string eventName)
    {
        Log.Ignored(_logger, eventName);
        return Task.CompletedTask;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "Chan request {Event} ignored")]
        public static partial void Ignored(ILogger logger, string @event);
    }
}
