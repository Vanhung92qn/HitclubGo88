using System.Data;
using Games.BauCua;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.Infrastructure.Games.BauCua;

/// <summary>
/// The jackpot's pattern on Bầu Cua (docs/THIET-KE-HU.md, "Bầu Cua theo Mô hình A"; the rules the clients print): the asked
/// gate's animal on all three dice — and on both slot reels for Lộc Thú ("Tiền hũ Bầu Cua sẽ nổ khi: 3 xí ngầu trong bát giống
/// với 2 xí ngầu minislot"; the classic: "3 xí ngầu giống nhau thì nổ hũ"). The result a popped ask lays at its round's close,
/// and what its history shows: the dice first, then the reels. V032's trigger allows exactly this result and no other.
/// </summary>
public static class BauCuaJackpotPattern
{
    /// <summary>The result laid for <paramref name="gate"/>: its animal three times, five with the reels.</summary>
    public static IReadOnlyList<int> ResultsOf(int gate, bool reels)
    {
        if (!Gates.IsValid(gate))
        {
            throw new ArgumentOutOfRangeException(nameof(gate), gate, "A Bầu Cua gate is 0 to 5.");
        }

        return reels ? [gate, gate, gate, gate, gate] : [gate, gate, gate];
    }

    /// <summary>
    /// FourReels' result for <paramref name="gate"/> (2012; docs/cong/go88/HOP-DONG-BAU-CUA.md §9.2, §10): the round's
    /// <paramref name="dice"/> as they are — drawn, or set — then the gate's animal on the four mini-slot cells, seven numbers.
    /// </summary>
    public static IReadOnlyList<int> ResultsOf(int gate, Dice dice)
    {
        if (!Gates.IsValid(gate))
        {
            throw new ArgumentOutOfRangeException(nameof(gate), gate, "A Bầu Cua gate is 0 to 5.");
        }

        return [(int)dice.First, (int)dice.Second, (int)dice.Third, gate, gate, gate, gate];
    }

    /// <summary>The dice of <paramref name="gate"/>'s pattern.</summary>
    public static Dice DiceOf(int gate)
    {
        var animal = (Animal)ResultsOf(gate, reels: false)[0];
        return new Dice(animal, animal, animal);
    }
}

/// <summary>
/// Bầu Cua's part of an operator's ask (<see cref="IJackpotRoundAsker"/>) for both its versions: the version's round open now
/// — betting not yet closed on the database's clock — held FOR SHARE as a bet batch holds it (the round's close waits for this
/// ask, then reads it, V032), and whether any position is in it already: any account with a wallet that bet. A version with
/// slot reels (<paramref name="reelGames"/>, Lộc Thú) asks only of a round drawn with them: its pattern is five animals. A version
/// whose jackpot is shared with the real players (<paramref name="sharingGames"/>, FourReels: docs/THIET-KE-HU.md version 2) is
/// asked whoever bet: no wallet cancels its ask.
/// </summary>
public sealed class BauCuaJackpotAsker(
    NpgsqlDataSource dataSource,
    IReadOnlyCollection<short> games,
    IReadOnlyCollection<short>? reelGames = null,
    IReadOnlyCollection<short>? sharingGames = null) : IJackpotRoundAsker
{
    public IReadOnlyCollection<short> Games { get; } = games;

    public int Gates(short gameId) => Games.Contains(gameId) ? global::Games.BauCua.Gates.Count : 0;

    public async Task<JackpotAsked> AskAsync(short gameId, int gate, string by, string? note, CancellationToken cancellationToken)
    {
        if (!Games.Contains(gameId))
        {
            throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "Not a Bầu Cua version this asker asks for.");
        }

        if (!global::Games.BauCua.Gates.IsValid(gate))
        {
            throw new ArgumentOutOfRangeException(nameof(gate), gate, "A Bầu Cua gate is 0 to 5.");
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        long roundId;
        long gn;
        bool wallets;
        await using (var round = new NpgsqlCommand(
            $"""
            SELECT r.id, r.gn, EXISTS (SELECT 1 FROM game.baucua_round_player AS p WHERE p.round_id = r.id), r.reel1 IS NOT NULL
              FROM game.baucua_round AS r
             WHERE r.game_id = $1 AND r.status = {(short)BauCuaRoundStatus.Open} AND r.closes_at > clock_timestamp()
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
                return new JackpotAsked(null, "Bầu Cua không có ván đang nhận cược (giữa hai ván, hoặc game đang đóng) — thử lại sau vài giây.");
            }

            roundId = reader.GetInt64(0);
            gn = reader.GetInt64(1);
            wallets = reader.GetBoolean(2);
            if (reelGames?.Contains(gameId) == true && !reader.GetBoolean(3))
            {
                return new JackpotAsked(null, $"Ván #{gn.ToString(System.Globalization.CultureInfo.InvariantCulture)} mở trước khi có máy xèng lưu sẵn — thử ván sau.");
            }
        }

        var asked = await JackpotStore.AskWithinAsync(
                connection, transaction, gameId, roundId, gn, gate, by, note, wallets && sharingGames?.Contains(gameId) != true, cancellationToken)
            .ConfigureAwait(false);
        if (asked.Pop is not null)
        {
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        }

        return asked;
    }
}
