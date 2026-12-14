using System.Text.Json.Nodes;
using Platform.Core.Identity;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Tables;
using Log = Platform.GameHost.Realtime.SocketLog;

namespace Platform.GameHost.Realtime;

/// <summary>
/// A stake's tile, <c>[6,"Simms","channelPlugin",{cmd:313,gid,aid,b,Mu}]</c> (QUICK_PLAY_WITH_BET, GamePlayManager.ts:
/// 161-173), the "create a table" popup, <c>{cmd:308,gid,aid,b,Mu,pwd,iJ}</c> (CREATE_TABLE, GamePlayManager.ts:
/// 189-203), and quick play, <c>{cmd:307,gid,aid}</c> (QUICK_PLAY, GamePlayManager.ts:175-187 — <c>Mu</c> only from Sâm
/// and Tiến Lên, no stake), on a host that holds card tables (docs/THIET-KE-P6.md §5.8; docs/HOP-DONG-TIEN-LEN.md §2.1,
/// §2.3; docs/HOP-DONG-LIENG.md §2.3). ALWAYS answered — the client's overlay has no deadline: with where to join
/// (<c>ri</c>), or with words (<c>mgs</c>).
/// </summary>
/// <remarks>
/// <para>In the design's order, the first that applies:</para>
/// <list type="number">
/// <item>a notice the player has not read: its words — marked shown; the next tap goes on;</item>
/// <item>a game this host's tables do not serve: the words of a game without tables, as before them; a game closed by
///   its switch: sentence b;</item>
/// <item>a size a game of a choice (2 or 4 seats) does not serve — a game with ONE size takes it whatever Mu says; quick
///   play with no Mu takes the game's first —, a stake off the game's list, a value that is no number: c; a password on a
///   new table: f;</item>
/// <item>a seat the player holds: its own table, on the slot that holds it — whichever tile was tapped — while that
///   table lives; otherwise d, never a room at a dead table;</item>
/// <item>table money with no seat: v, and an Error line;</item>
/// <item>a balance below what sitting there takes — a round's hold, or the least buy-in of a game that buys in: a. Quick
///   play names no stake: it takes the HIGHEST stake whose least the balance covers — the rule of Xóc Đĩa's quick play
///   (owner, 2026-10-16), which the owner left to the lead for the card tables (2026-10-28) —, or reads a with the
///   lowest stake's least;</item>
/// <item>no table server can take a new seat now: d;</item>
/// <item>the POOL of that game, stake and size (<see cref="PoolNumber"/>; "create" for 308) on the table server that
///   takes new seats.</item>
/// </list>
/// <para>A room of a game that buys in carries the least and the most a sitting buys there (<c>mMBI</c>, <c>MMBI</c>):
/// its page BOOKS it (cmd 315) before it joins (TableViewController.ts:425-433).</para>
/// <para>On a wire whose client never follows <c>sid</c> (the generation-B wire, docs/cong/go88/THIET-KE-BAN-CHOI.md §2, D1): <c>gid</c> is
/// the client's (<see cref="LobbyTables.GameNamed"/>; <c>ri.gid</c> too), and where the answer would send the page to ANOTHER slot — its
/// seat there (step 4), or the table server that takes new seats (step 7) — the socket is closed instead
/// (<see cref="Closing.SeatElsewhere"/>): the page would join on this very socket. It reconnects, and the door it lands at next answers
/// it.</para>
/// <para>Steps 1, 4, 5 and 6 come from ONE read of where the player stands (<see cref="LobbyTables.StandingAsync"/>);
/// steps 2 and 7 from the lobby's shared read of the slots and switches. A read that fails answers d. Nothing here
/// decides money: the join and the hold read again.</para>
/// <para>Over its budget, or from a zone not logged in, a tile is answered too (<see cref="Refuse"/>) — never dropped.</para>
/// </remarks>
/// <param name="command">313, 308 or 307.</param>
internal sealed class TableTileCommand(LobbyTables tables, long command) : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>A PLAYER's tiles and new tables together: five at once, then one a second (docs/THIET-KE-P6.md §5.8).</summary>
    public static readonly RequestBudget Budget = new("table tile", Burst: 5, TimeSpan.FromSeconds(1), PerPlayer: true);

    /// <summary>f — a new table with a password (docs/HOP-DONG-TIEN-LEN.md §12): there is none yet.</summary>
    public const string PasswordNotServed = "Bàn có mật khẩu chưa được hỗ trợ.";

    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var (answer, notice) = await AnswerAsync(request, cancellationToken);
        if (answer is null)
        {
            // Another slot's: the page joins on this socket, and this host neither holds that seat nor takes a new one.
            return Closing.SeatElsewhere;
        }

        var closing = request.Reply(answer);
        if (closing is null && notice is { } shown)
        {
            // In the send queue: shown, whatever becomes of it.
            await tables.MarkShownAsync(shown, request.Logger, cancellationToken);
        }

        return closing;
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) =>
        request.Reply(Words(why == Unserved.NotLoggedIn ? IdentityMessages.SessionEnded : TableWords.Busy));

    /// <returns>The answer and the notice it shows; no answer when the socket is closed instead (the generation-B wire).</returns>
    private async Task<(JsonArray? Answer, long? Notice)> AnswerAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var body = request.Body;
        var player = request.Session!.PlayerId;

        // 1. Where the player stands: the notice it has not read comes first.
        if (await tables.StandingAsync(player, request.Logger, cancellationToken) is not var (standing, lastRoom))
        {
            return (Words(TableWords.Busy), null);
        }

        if (!standing.Notices.IsDefaultOrEmpty)
        {
            var notice = standing.Notices[0];
            return (Words(notice.Body), notice.Id);
        }

        // 2. The game.
        if (!FrameValues.TryInteger(body["gid"], out var gameId) || tables.GameNamed(gameId) is not { } game)
        {
            return (Words(ZoneCommands.NoTableYetMessage), null);
        }

        if (await tables.ServingAsync(cancellationToken) is not { } serving)
        {
            return (Words(TableWords.Busy), null);
        }

        if (!LobbyTables.IsOpen(serving, game.GameId))
        {
            return (Words(TableWords.GameClosed), null);
        }

        // 3. The stake and the size, as the game serves them. A game with ONE table size (Phỏm, Mậu Binh — their client
        //    sends Mu:0, GamePlayManager.ts:161-173) takes that size whatever Mu says; a game with a choice (Tiến Lên 2
        //    and 4) still needs a size it serves.
        int seats;
        if (game.Rules.TableSizes.Length == 1)
        {
            seats = game.Rules.TableSizes[0];
        }
        else if (FrameValues.TryInteger(body["Mu"], out var size) && size is >= 0 and <= int.MaxValue && game.Rules.TableSizes.Contains((int)size))
        {
            seats = (int)size;
        }
        else if (command == TableWire.QuickPlay && body["Mu"] is null)
        {
            seats = game.Rules.TableSizes[0];
        }
        else
        {
            return (Words(TableWords.StakeNotOpen), null);
        }

        // The stake a tile or a new table names; quick play names none — it is chosen at step 6, from the balance.
        var stakeIndex = -1;
        if (command != TableWire.QuickPlay
            && (!FrameValues.TryInteger(body["b"], out var asked) || (stakeIndex = game.Rules.Stakes.IndexOf(asked)) < 0))
        {
            return (Words(TableWords.StakeNotOpen), null);
        }

        if (command == TableWire.CreateTable && body["pwd"] is { } password && (!FrameValues.TryText(password, out var text) || text.Length > 0))
        {
            return (Words(PasswordNotServed), null);
        }

        // 4. A seat the player holds: back to it, whichever tile was tapped — or busy, never a room at a dead table.
        if (standing.Seat is { } seat)
        {
            if (lastRoom is { } room)
            {
                return OnThisSocket(room.ServerId, request, newSeat: false) ? (Found(SeatTicket(room.RoomId, room.ServerId, seat)), null) : (null, null);
            }

            return seat.Slot != tables.OwnSlot && LobbyTables.SeatLives(serving, seat)
                ? OnThisSocket(seat.Slot, request, newSeat: false) ? (Found(SeatTicket(seat.Key.TableId, seat.Slot, seat)), null) : (null, null)
                : (Words(TableWords.Busy), null);
        }

        // 5. Table money and no seat: stranded by a fault.
        if (standing.TableStack != 0)
        {
            Log.StrandedAtTile(request.Logger, player, standing.TableStack);
            return (Words(TableWords.StrandedStack), null);
        }

        // 6. What sitting there takes, refused early on a read; the hold, or the buy-in, decides. Quick play: the highest
        //    stake whose least the balance covers, or the lowest — whose least the words then name.
        if (command == TableWire.QuickPlay)
        {
            stakeIndex = HighestCovered(game, seats, standing.Balances.Gold);
        }

        var stake = game.Rules.Stakes[stakeIndex];
        var toSit = game.ToSit(stake, seats);
        if (standing.Balances.Gold < toSit)
        {
            return (Words(TableWords.NeedsAtLeast(toSit, stake)), null);
        }

        // 7. A table server that takes new seats.
        if (LobbyTables.SlotForNewSeats(serving) is not { } slot)
        {
            return (Words(TableWords.Busy), null);
        }

        if (!OnThisSocket(slot, request, newSeat: true))
        {
            return (null, null);
        }

        // 8. The pool.
        var pool = new PoolNumber(game.GameId, stakeIndex, seats, CreateNew: command == TableWire.CreateTable).Encode();
        return (Found(game.Ticket(pool, slot, stake, seats)), null);
    }

    /// <summary>The index of the highest stake whose least <paramref name="gold"/> covers at that size, or the lowest's when it covers none.</summary>
    private static int HighestCovered(ITableGame game, int seats, long gold)
    {
        for (var index = game.Rules.Stakes.Length - 1; index > 0; index--)
        {
            if (gold >= game.ToSit(game.Rules.Stakes[index], seats))
            {
                return index;
            }
        }

        return 0;
    }

    /// <summary>
    /// Whether the page may be sent to a room on <paramref name="serverId"/>: always where the client opens the socket a room names
    /// (Sunwin's); on a wire whose client joins on the socket it has, only on this host's own slot — logged, the socket then closes.
    /// </summary>
    private bool OnThisSocket(long serverId, ZoneRequest request, bool newSeat)
    {
        if (request.Connection.Dialect.FollowsServerId || serverId == tables.OwnSlot)
        {
            return true;
        }

        if (newSeat)
        {
            Log.NoNewSeatHere(request.Logger, tables.OwnSlot);
        }
        else
        {
            Log.SeatElsewhere(request.Logger, serverId, tables.OwnSlot);
        }

        return false;
    }

    /// <summary>The room found, its game under the gid the client names it by.</summary>
    private JsonArray Found(TableTicket ticket) =>
        TableFrames.TableFound(command, ticket with { GameId = tables.ClientGameIdOf(ticket.GameId) });

    /// <summary>The room of the player's own seat — of the seat's game, whichever tile was tapped.</summary>
    private TableTicket SeatTicket(long roomId, long serverId, SeatRow seat) =>
        tables.Game(seat.GameId)?.Ticket(roomId, serverId, seat.Stake, seat.Seats)
            ?? new TableTicket(roomId, serverId, seat.GameId, seat.Stake, seat.Seats);

    private JsonArray Words(string words) => ServerFrames.NoTable(command, words);
}

/// <summary>
/// The stakes a new table may take, <c>[6,"Simms","channelPlugin",{cmd:311,gid,aid}]</c>: the generation-B client asks before its
/// "create a table" popup and offers the stakes the answer lists (docs/cong/go88/HOP-DONG-BAN-CHOI.md §2.4; BaseScene.ts:415-426 at
/// Go88) — <c>[5,{cmd:311,b:[…]}]</c> (<see cref="TableFrames.StakesToCreate"/>), each stake of the game whose least the balance covers
/// at the game's smallest table, in the game's order. None: the client says the balance is too low to open a table. A gid of no game
/// the wire's tables serve, a game closed, a read that fails: the words, in the lobby's popup (<see cref="TableFrames.Error"/>;
/// MainGameViewModel.ts:165-176 at Go88). Nothing here decides money: 308 reads again, and the hold decides.
/// </summary>
internal sealed class CreateTableStakesCommand(LobbyTables tables) : IZoneCommandHandler
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken) =>
        request.Reply(await AnswerAsync(request, cancellationToken));

    private async Task<JsonArray> AnswerAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!FrameValues.TryInteger(request.Body["gid"], out var gameId) || tables.GameNamed(gameId) is not { } game)
        {
            return TableFrames.Error(ZoneCommands.NoTableYetMessage);
        }

        if (await tables.ServingAsync(cancellationToken) is not { } serving)
        {
            return TableFrames.Error(TableWords.Busy);
        }

        if (!LobbyTables.IsOpen(serving, game.GameId))
        {
            return TableFrames.Error(TableWords.GameClosed);
        }

        if (await tables.StandingAsync(request.Session!.PlayerId, request.Logger, cancellationToken) is not var (standing, _))
        {
            return TableFrames.Error(TableWords.Busy);
        }

        var seats = game.Rules.TableSizes.Min();
        return TableFrames.StakesToCreate([.. game.Rules.Stakes.Where(stake => standing.Balances.Gold >= game.ToSit(stake, seats))]);
    }
}

/// <summary>
/// The table list, <c>[6,"Simms","channelPlugin",{cmd:300,gid,aid}]</c> (GamePlayManager.ts:513-523), on a host that
/// holds card tables (docs/THIET-KE-P6.md §5.8; docs/HOP-DONG-TIEN-LEN.md §2.2): a row a POOL — stake and size —, over
/// every table server: <c>uC</c> its seats taken — the game's bots that sit there among them, and nothing more
/// (docs/THIET-KE-BOT-GAME-BAI.md §4.6) —, <c>mM</c> what its table holds for a round, its
/// pool's number and the table server that takes new seats. Which pools get a row is the game's client's to say (<see cref="TableRules.Listing"/>):
/// the client of Tiến Lên and Sâm draws a tile for each of the fifteen stakes of the size chosen whatever the list holds,
/// and adds the rows' <c>uC</c> to them (TableListView.ts:414-441) — a row for a pool somebody sits in; the client of Mậu
/// Binh and Phỏm draws a tile for a stake a row names and for no other (TableListView.ts:390-412) — a row for every
/// stake and size the game serves, <c>uC</c> 0 included. A row is sent only for a stake and a size the game serves. The
/// client of a game that buys in lists TABLES (<see cref="TableListing.EveryTable"/>; Liêng): see
/// <see cref="EveryTableAsync"/>. A game the host's tables do not serve: <c>rs: []</c>, as before.
/// </summary>
internal sealed class TablePoolsCommand(LobbyTables tables) : IZoneCommandHandler
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!FrameValues.TryInteger(request.Body["gid"], out var gameId) || tables.GameNamed(gameId) is not { } game)
        {
            return request.Reply(ServerFrames.TableList([]));
        }

        if (game.Rules.Listing == TableListing.EveryTable)
        {
            return request.Reply(ServerFrames.TableList(await EveryTableAsync(game, cancellationToken)));
        }

        var counted = await tables.PoolsAsync(game.GameId, cancellationToken);
        var serving = await tables.ServingAsync(cancellationToken);
        var server = (serving is null ? null : LobbyTables.SlotForNewSeats(serving)) ?? tables.OwnSlot;

        // Every pool the game serves: its seats taken.
        var everyPool = game.Rules.Stakes.SelectMany(stake => game.Rules.TableSizes.Select(seats => new PoolCount(
            stake,
            seats,
            counted.Where(pool => pool.Stake == stake && pool.Seats == seats).Sum(pool => pool.Seated))));
        var rows = (game.Rules.Listing == TableListing.EveryStake ? everyPool : everyPool.Where(pool => pool.Seated > 0))
            .OrderBy(pool => pool.Stake)
            .ThenBy(pool => pool.Seats)
            .Select(pool => new TableRow(
                Inc: 0,
                tables.ClientGameIdOf(game.GameId),
                new PoolNumber(game.GameId, game.Rules.Stakes.IndexOf(pool.Stake), pool.Seats, CreateNew: false).Encode(),
                pool.Stake,
                server,
                pool.Seats,
                pool.Seated,
                game.HoldFor(pool.Stake, pool.Seats),
                MinBuyIn: 0,
                MaxBuyIn: 0,
                HasPassword: false,
                IsBigTable: false,
                ChanModes: null));
        return request.Reply(ServerFrames.TableList(rows));
    }

    /// <summary>
    /// The rows of a game that lists its tables (docs/HOP-DONG-LIENG.md §2.2): each OPEN table at a table server that lives
    /// — its own id, its slot, its seats taken, the game's bots that sit there among them; the page books it there — and,
    /// for each stake and size the game serves that no listed table has, its pool's number on the table server that takes
    /// new seats, nobody seated (the booking finds or opens a table of it, and the bots come to whoever sits). By stake,
    /// size, then table: the page's own "create a table" row of a stake takes the
    /// size of its first row (TableListView.ts:321-345). Every row carries the least and the most a sitting buys there
    /// (<c>mMBI</c>, <c>MMBI</c>, above 0) and <c>mM</c> the least.
    /// </summary>
    private async Task<IEnumerable<TableRow>> EveryTableAsync(ITableGame game, CancellationToken cancellationToken)
    {
        var buyIn = game.Rules.BuyIn ?? throw new InvalidOperationException($"Game {game.GameId} lists its tables one by one and buys no chips in.");
        var open = await tables.TablesAsync(game.GameId, cancellationToken);
        var serving = await tables.ServingAsync(cancellationToken);
        var server = (serving is null ? null : LobbyTables.SlotForNewSeats(serving)) ?? tables.OwnSlot;
        var listed = open
            .Where(table => game.Rules.Stakes.Contains(table.Stake)
                && game.Rules.TableSizes.Contains(table.Seats)
                && (serving is null || LobbyTables.SlotLives(serving, table.Slot)))
            .Select(table => (table.Stake, table.Seats, Row: Row(game.GameId, buyIn, table.TableId, table.Stake, table.Slot, table.Seats, table.Seated)))
            .ToList();
        var unlisted = game.Rules.Stakes
            .SelectMany(stake => game.Rules.TableSizes.Select(seats => (Stake: stake, Seats: seats)))
            .Where(pool => !listed.Any(table => table.Stake == pool.Stake && table.Seats == pool.Seats))
            .Select(pool => (pool.Stake, pool.Seats, Row: Row(
                game.GameId,
                buyIn,
                new PoolNumber(game.GameId, game.Rules.Stakes.IndexOf(pool.Stake), pool.Seats, CreateNew: false).Encode(),
                pool.Stake,
                server,
                pool.Seats,
                seated: 0)));
        return listed.Concat(unlisted)
            .OrderBy(row => row.Stake)
            .ThenBy(row => row.Seats)
            .ThenBy(row => row.Row.RoomId)
            .Select(row => row.Row);
    }

    private TableRow Row(int gameId, BuyInRules buyIn, long roomId, long stake, long server, int seats, int seated) => new(
        Inc: 0,
        tables.ClientGameIdOf(gameId),
        roomId,
        stake,
        server,
        seats,
        seated,
        MinMoney: buyIn.LeastBuyIn(stake),
        MinBuyIn: buyIn.LeastBuyIn(stake),
        MaxBuyIn: buyIn.MostBuyIn(stake),
        HasPassword: false,
        IsBigTable: false,
        ChanModes: null);
}

/// <summary>
/// A BOOK_ROOM, <c>[6,"Simms","channelPlugin",{cmd:315,rid}]</c> (GamePlayManager.ts:44-92), on a host that holds card
/// tables: a page of a game that buys in books a place before it joins — from a row of its table list, or from the
/// <c>ri</c> of 307, 308 or 313 (docs/HOP-DONG-LIENG.md §2.3; docs/THIET-KE-VI-BAN.md §8 K4). ALWAYS answered — the page
/// says the room is gone after 10 s without one (AloneBookRoomView.ts:76-91): with the booking
/// (<c>{cmd:315, tfb, rid, …}</c>; <see cref="ITableRooms.BookAsync"/>), or with words — <c>[5,{cmd:1, mgs}]</c>, a toast at
/// the table list (TableViewController.ts:445). Over its budget, or from a zone not logged in, answered too.
/// </summary>
internal sealed class BookRoomCommand(LobbyTables tables) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!FrameValues.TryInteger(request.Body["rid"], out var roomId) || roomId <= 0)
        {
            return request.Reply(TableFrames.Error(TableWords.TableGone));
        }

        return request.Reply(await tables.Rooms.Rooms.BookAsync(new RoomBookRequest(request.Session!, roomId), cancellationToken) switch
        {
            RoomBooking.Booked booked => TableFrames.Booked(booked.Ticket with { GameId = tables.ClientGameIdOf(booked.Ticket.GameId) }, booked.For),
            RoomBooking.Refused refused => TableFrames.Error(refused.Words),
            var other => throw new InvalidOperationException($"A booking answered {other.GetType().Name}."),
        });
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) =>
        request.Reply(TableFrames.Error(why == Unserved.NotLoggedIn ? IdentityMessages.SessionEnded : TableWords.Busy));
}

/// <summary>
/// A CANCEL_BOOKING_ROOM, <c>[6,"Simms","channelPlugin",{cmd:316,rid}]</c> (AloneBookRoomView.ts:141-146): the popup of a
/// booking was closed without joining — the place is given back (<see cref="ITableRooms.Unbook"/>). Never answered: the
/// page waits for nothing.
/// </summary>
internal sealed class CancelBookingCommand(LobbyTables tables) : IZoneCommandHandler
{
    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (FrameValues.TryInteger(request.Body["rid"], out var roomId))
        {
            tables.Rooms.Rooms.Unbook(request.Session!.PlayerId, roomId);
        }

        return Task.FromResult<Closing?>(null);
    }
}

/// <summary>
/// The invitation list, <c>[6,"Simms","channelPlugin",{cmd:303,rid}]</c> (GamePlayManager.ts:490-497): an empty seat
/// tapped at a table puts up an overlay with no deadline. Always <c>{cmd:303, us:[]}</c> — the client takes the overlay
/// down and says nobody waits in the lobby (docs/HOP-DONG-TIEN-LEN.md §2.1: no invitations in the first release).
/// </summary>
internal sealed class NobodyToInviteCommand : IZoneCommandHandler
{
    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(request.Reply(TableFrames.NobodyToInvite()));
}
