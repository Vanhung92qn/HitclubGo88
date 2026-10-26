using System.Text.Json.Nodes;
using Platform.Core.Identity;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Tables;
using Log = Platform.GameHost.Realtime.SocketLog;

namespace Platform.GameHost.Realtime;

/// <summary>
/// A stake's tile, <c>[6,"Simms","channelPlugin",{cmd:313,gid,aid,b,Mu}]</c> (QUICK_PLAY_WITH_BET, GamePlayManager.ts:
/// 161-173), and the "create a table" popup, <c>{cmd:308,gid,aid,b,Mu,pwd,iJ}</c> (CREATE_TABLE, GamePlayManager.ts:
/// 189-203), on a host that holds card tables (docs/THIET-KE-P6.md §5.8; docs/HOP-DONG-TIEN-LEN.md §2.1, §2.3). ALWAYS
/// answered — the client's overlay has no deadline: with where to join (<c>ri</c>), or with words (<c>mgs</c>).
/// </summary>
/// <remarks>
/// <para>In the design's order, the first that applies:</para>
/// <list type="number">
/// <item>a notice the player has not read: its words — marked shown; the next tap goes on;</item>
/// <item>a game this host's tables do not serve: the words of a game without tables, as before them; a game closed by
///   its switch: sentence b;</item>
/// <item>a size a game of a choice (2 or 4 seats) does not serve — a game with ONE size takes it whatever Mu says —, a
///   stake off the game's list, a value that is no number: c; a password on a new table: f;</item>
/// <item>a seat the player holds: its own table, on the slot that holds it — whichever tile was tapped — while that
///   table lives; otherwise d, never a room at a dead table;</item>
/// <item>table money with no seat: v, and an Error line;</item>
/// <item>a balance below what the table holds for a round: a;</item>
/// <item>no table server can take a new seat now: d;</item>
/// <item>the POOL of that game, stake and size (<see cref="PoolNumber"/>; "create" for 308) on the table server that
///   takes new seats.</item>
/// </list>
/// <para>Steps 1, 4, 5 and 6 come from ONE read of where the player stands (<see cref="LobbyTables.StandingAsync"/>);
/// steps 2 and 7 from the lobby's shared read of the slots and switches. A read that fails answers d. Nothing here
/// decides money: the join and the hold read again.</para>
/// <para>Over its budget, or from a zone not logged in, a tile is answered too (<see cref="Refuse"/>) — never dropped.</para>
/// </remarks>
/// <param name="command">313 or 308.</param>
internal sealed class TableTileCommand(LobbyTables tables, long command) : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>A PLAYER's tiles and new tables together: five at once, then one a second (docs/THIET-KE-P6.md §5.8).</summary>
    public static readonly RequestBudget Budget = new("table tile", Burst: 5, TimeSpan.FromSeconds(1), PerPlayer: true);

    /// <summary>f — a new table with a password (docs/HOP-DONG-TIEN-LEN.md §12): there is none yet.</summary>
    public const string PasswordNotServed = "Bàn có mật khẩu chưa được hỗ trợ.";

    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var (answer, notice) = await AnswerAsync(request, cancellationToken);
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

    private async Task<(JsonArray Answer, long? Notice)> AnswerAsync(ZoneRequest request, CancellationToken cancellationToken)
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
        if (!FrameValues.TryInteger(body["gid"], out var gameId) || tables.Game(gameId) is not { } game)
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
        else
        {
            return (Words(TableWords.StakeNotOpen), null);
        }

        if (!FrameValues.TryInteger(body["b"], out var stake) || game.Rules.Stakes.IndexOf(stake) is var stakeIndex && stakeIndex < 0)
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
                return (Found(new TableTicket(room.RoomId, room.ServerId, room.GameId, seat.Stake, seat.Seats)), null);
            }

            return seat.Slot != tables.OwnSlot && LobbyTables.SeatLives(serving, seat)
                ? (Found(new TableTicket(seat.Key.TableId, seat.Slot, seat.GameId, seat.Stake, seat.Seats)), null)
                : (Words(TableWords.Busy), null);
        }

        // 5. Table money and no seat: stranded by a fault.
        if (standing.TableStack != 0)
        {
            Log.StrandedAtTile(request.Logger, player, standing.TableStack);
            return (Words(TableWords.StrandedStack), null);
        }

        // 6. What the table holds for a round, refused early on a read; the hold decides.
        var toSit = game.HoldFor(stake, seats);
        if (standing.Balances.Gold < toSit)
        {
            return (Words(TableWords.NeedsAtLeast(toSit, stake)), null);
        }

        // 7. A table server that takes new seats.
        if (LobbyTables.SlotForNewSeats(serving) is not { } slot)
        {
            return (Words(TableWords.Busy), null);
        }

        // 8. The pool.
        var pool = new PoolNumber(game.GameId, stakeIndex, seats, CreateNew: command == TableWire.CreateTable).Encode();
        return (Found(new TableTicket(pool, slot, game.GameId, stake, seats)), null);
    }

    private JsonArray Found(TableTicket ticket) => TableFrames.TableFound(command, ticket);

    private JsonArray Words(string words) => ServerFrames.NoTable(command, words);
}

/// <summary>
/// The table list, <c>[6,"Simms","channelPlugin",{cmd:300,gid,aid}]</c> (GamePlayManager.ts:513-523), on a host that
/// holds card tables (docs/THIET-KE-P6.md §5.8; docs/HOP-DONG-TIEN-LEN.md §2.2): a row a POOL — stake and size —, over
/// every table server: <c>uC</c> its seats taken, <c>mM</c> what its table holds for a round, its pool's number and the
/// table server that takes new seats. Which pools get a row is the game's client's to say (<see cref="TableRules.Listing"/>):
/// the client of Tiến Lên and Sâm draws a tile for each of the fifteen stakes of the size chosen whatever the list holds,
/// and adds the rows' <c>uC</c> to them (TableListView.ts:414-441) — a row for a pool somebody sits in; the client of Mậu
/// Binh and Phỏm draws a tile for a stake a row names and for no other (TableListView.ts:390-412) — a row for every
/// stake and size the game serves, <c>uC</c> 0 included. A row is sent only for a stake and a size the game serves. A
/// game the host's tables do not serve: <c>rs: []</c>, as before.
/// </summary>
internal sealed class TablePoolsCommand(LobbyTables tables) : IZoneCommandHandler
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!FrameValues.TryInteger(request.Body["gid"], out var gameId) || tables.Game(gameId) is not { } game)
        {
            return request.Reply(ServerFrames.TableList([]));
        }

        var counted = await tables.PoolsAsync(game.GameId, cancellationToken);
        var serving = await tables.ServingAsync(cancellationToken);
        var server = (serving is null ? null : LobbyTables.SlotForNewSeats(serving)) ?? tables.OwnSlot;
        IEnumerable<PoolCount> pools = game.Rules.Listing == TableListing.EveryStake
            ? game.Rules.Stakes.SelectMany(stake => game.Rules.TableSizes.Select(seats => new PoolCount(
                stake, seats, counted.Where(pool => pool.Stake == stake && pool.Seats == seats).Sum(pool => pool.Seated))))
            : counted.Where(pool => pool.Seated > 0);
        var rows = pools
            .Where(pool => game.Rules.TableSizes.Contains(pool.Seats) && game.Rules.Stakes.Contains(pool.Stake))
            .OrderBy(pool => pool.Stake)
            .ThenBy(pool => pool.Seats)
            .Select(pool => new TableRow(
                Inc: 0,
                game.GameId,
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
