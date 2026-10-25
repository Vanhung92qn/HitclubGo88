using System.Data;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.Infrastructure.Games.XocDia;

/// <summary>
/// Where Xóc Đĩa keeps a jackpot (docs/THIET-KE-HU.md model A — LAB ONLY): Tứ Linh's (gid 14) Hoàng Kim Long room,
/// its six gates — the room the client shows the jackpot and its slot machine in (XocDiaTuLinhGameView.ts:2008-2013,
/// 1548-1556). One place for the game hosts, the store and the worker's asker; the pool is the shared core's (V033's row).
/// </summary>
public static class XocDiaJackpotRoom
{
    /// <summary>Tứ Linh's game: its row in game.jackpot_pool.</summary>
    public const short GameId = 14;

    /// <summary>Hoàng Kim Long, room 0 of game 14 (V023).</summary>
    public const short Room = 0;

    /// <summary>The room's gates, eid 0 to 5: no Sấp Đôi in Hoàng Kim Long.</summary>
    public const int Gates = 6;

    /// <summary>Whether <paramref name="gate"/> is one a pop can be asked on.</summary>
    public static bool IsGate(int gate) => gate is >= 0 and < Gates;
}

/// <summary>
/// Tứ Linh's jackpot as the narrator's one statement of a tick read it (<see cref="XocDiaRoundStore.ReadLatestRoundsSeenAsync"/>):
/// the pool now, and the jackpot room's newest round's pop when that round popped — read with the round itself, so a round
/// read closed is read with what its jackpot came to, and the narrator awaits no read of its own for it.
/// </summary>
public sealed record XocDiaJackpotSeen(long Pool, XocDiaJackpotPopSeen? Popped);

/// <summary>A popped round of the jackpot room: its gate, what popped, its results (the slot machine's faces) and every share, the largest first.</summary>
public sealed record XocDiaJackpotPopSeen(long RoundId, int Gate, long Amount, IReadOnlyList<int> Results, IReadOnlyList<(long PlayerId, long Won)> Shares);

/// <summary>
/// Xóc Đĩa's part of an operator's ask (<see cref="IJackpotRoundAsker"/>): Hoàng Kim Long's round open now — betting not yet
/// closed on the database's clock — held FOR SHARE as a bet batch holds it (the round's close waits for this ask, then reads
/// it, <see cref="XocDiaRoundStore.CloseAsync(XocDiaLease, long, JackpotClose, Func{int, IReadOnlyList{int}}, CancellationToken)"/>),
/// and whether any position is in it already: any account with a wallet that bet. The rest is the core's
/// (<see cref="JackpotStore.AskWithinAsync"/>), in this transaction.
/// </summary>
public sealed class XocDiaJackpotAsker(NpgsqlDataSource dataSource) : IJackpotRoundAsker
{
    public IReadOnlyCollection<short> Games { get; } = [XocDiaJackpotRoom.GameId];

    public int Gates(short gameId) => gameId == XocDiaJackpotRoom.GameId ? XocDiaJackpotRoom.Gates : 0;

    public async Task<JackpotAsked> AskAsync(short gameId, int gate, string by, string? note, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(gameId, XocDiaJackpotRoom.GameId);
        if (!XocDiaJackpotRoom.IsGate(gate))
        {
            throw new ArgumentOutOfRangeException(nameof(gate), gate, $"A gate of Hoàng Kim Long is 0 to {XocDiaJackpotRoom.Gates - 1}.");
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        long roundId;
        long gn;
        bool wallets;
        await using (var round = new NpgsqlCommand(
            $"""
            SELECT r.id, r.gn, EXISTS (SELECT 1 FROM game.xocdia_round_player AS p WHERE p.round_id = r.id)
              FROM game.xocdia_round AS r
             WHERE r.game_id = $1 AND r.room = $2 AND r.status = {(short)XocDiaRoundStatus.Open} AND r.closes_at > clock_timestamp()
             ORDER BY r.gn DESC
             LIMIT 1
               FOR SHARE OF r
            """,
            connection,
            transaction))
        {
            round.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
            round.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = XocDiaJackpotRoom.Room });
            await using var reader = await round.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return new JackpotAsked(null, "Hoàng Kim Long không có ván đang mở (giữa hai ván, hoặc game đang đóng) — thử lại sau vài giây.");
            }

            roundId = reader.GetInt64(0);
            gn = reader.GetInt64(1);
            wallets = reader.GetBoolean(2);
        }

        var asked = await JackpotStore.AskWithinAsync(connection, transaction, gameId, roundId, gn, gate, by, note, wallets, cancellationToken).ConfigureAwait(false);
        if (asked.Pop is not null)
        {
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        }

        return asked;
    }
}
