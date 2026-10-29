using System.Data;
using Games.RongHo;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.Infrastructure.Games.RongHo;

/// <summary>
/// Rồng Hổ's part of an operator's ask (<see cref="IJackpotRoundAsker"/>; docs/THIET-KE-RONG-HO.md §8): the game's round open
/// now — betting not yet closed on the database's clock — held FOR SHARE as a bet batch holds it (the round's close waits for
/// this ask, then reads it), and whether any position is in it already: any account with a wallet that bet. Only the three
/// sides pop — 1 Rồng, 2 Hổ, 3 Hòa (<see cref="JackpotPattern"/>); a colour gate, or 0, is refused with the reason.
/// </summary>
public sealed class RongHoJackpotAsker(NpgsqlDataSource dataSource, short game = 507) : IJackpotRoundAsker
{
    public IReadOnlyCollection<short> Games { get; } = [game];

    /// <summary>The gates' ids go to 7; only 1 to 3 pop — the asker refuses the others.</summary>
    public int Gates(short gameId) => Games.Contains(gameId) ? global::Games.RongHo.Gates.Count + 1 : 0;

    public async Task<JackpotAsked> AskAsync(short gameId, int gate, string by, string? note, CancellationToken cancellationToken)
    {
        if (!Games.Contains(gameId))
        {
            throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "Not the Rồng Hổ game this asker asks for.");
        }

        if (!Enum.IsDefined((Gate)gate) || !JackpotPattern.Pops((Gate)gate))
        {
            return new JackpotAsked(null, "Rồng Hổ chỉ nổ hũ ở cửa 1 Rồng, 2 Hổ hoặc 3 Hòa.");
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        long roundId;
        long gn;
        bool wallets;
        await using (var round = new NpgsqlCommand(
            $"""
            SELECT r.id, r.gn, EXISTS (SELECT 1 FROM game.rongho_round_player AS p WHERE p.round_id = r.id)
              FROM game.rongho_round AS r
             WHERE r.game_id = $1 AND r.status = {(short)RongHoRoundStatus.Open} AND r.closes_at > clock_timestamp()
             ORDER BY r.gn DESC
             LIMIT 1
               FOR SHARE OF r
            """,
            connection,
            transaction))
        {
            round.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
            await using var reader = await round.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return new JackpotAsked(null, "Rồng Hổ không có ván đang nhận cược (giữa hai ván, hoặc game đang đóng) — thử lại sau vài giây.");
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
