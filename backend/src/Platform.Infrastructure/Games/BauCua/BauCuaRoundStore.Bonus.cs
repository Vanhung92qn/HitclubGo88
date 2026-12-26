using System.Data;
using Games.BauCua;
using Games.BauCua.Bonus;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Ledger;

namespace Platform.Infrastructure.Games.BauCua;

/// <summary>A round's bonus cells as its row keeps them (V710): what the Bonus version's narrator tells, and its history shows.</summary>
public interface IBauCuaBonusCells
{
    /// <summary>The round's cells, in the order drawn; none before its close, when refunded, or for a version without cells.</summary>
    Task<IReadOnlyList<BonusCell>> ReadBonusAsync(long roundId, CancellationToken cancellationToken);

    /// <summary>The cells of each of <paramref name="roundIds"/> that has some; a round without any is left out.</summary>
    Task<IReadOnlyDictionary<long, IReadOnlyList<BonusCell>>> ReadBonusAsync(IReadOnlyCollection<long> roundIds, CancellationToken cancellationToken);

    /// <summary>
    /// The newest <paramref name="count"/> PAID rounds, newest first, with their dice and cells (the Bonus table's history, contract
    /// §6.1 <c>htr</c>): a round is shown only once settled — its dice are on its row from the open, and nothing of them leaves before.
    /// </summary>
    Task<IReadOnlyList<BauCuaPaidRound>> ReadPaidRoundsAsync(int count, CancellationToken cancellationToken);
}

/// <summary>A settled round as the Bonus table's history shows it: its number, its dice and its cells.</summary>
public sealed record BauCuaPaidRound(long Id, long Gn, Dice Dice, IReadOnlyList<BonusCell> Cells);

/// <summary>
/// The Bonus version's part of the store (docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md §7, §8): a store given a <see cref="BonusSetting"/>
/// closes its rounds by drawing their cells, and opens none while the setting has no approved table. Every version's settlement pays
/// the cells the row holds (<see cref="SettlementPostingsAsync"/>): V710's CHECK holds that a round of the Bonus version is closed and
/// settled with its cells, and that no other version's round has any.
/// </summary>
public sealed partial class BauCuaRoundStore : IBauCuaBonusCells
{
    private const string BonusColumns = "r.bonus_gates, r.bonus_dice, r.bonus_payouts";

    /// <summary>Where the cells' draws come from: the cryptographic source (CLAUDE.md rule 15), a script in tests.</summary>
    private readonly IRandomSource _draws = draws ?? new CryptoRandomSource();

    /// <summary>This store's version draws bonus cells (it was given a setting).</summary>
    public bool DrawsBonus => bonus is not null;

    /// <inheritdoc />
    public async Task<IReadOnlyList<BonusCell>> ReadBonusAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"SELECT {BonusColumns} FROM game.baucua_round AS r WHERE r.id = $1 AND r.game_id = $2");
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Smallint(GameId));
        return await ReadCellsAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<long, IReadOnlyList<BonusCell>>> ReadBonusAsync(IReadOnlyCollection<long> roundIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(roundIds);
        var cells = new Dictionary<long, IReadOnlyList<BonusCell>>();
        if (roundIds.Count == 0)
        {
            return cells;
        }

        await using var command = dataSource.CreateCommand(
            $"SELECT r.id, {BonusColumns} FROM game.baucua_round AS r WHERE r.id = ANY ($1) AND r.game_id = $2 AND r.bonus_gates IS NOT NULL");
        command.Parameters.Add(Bigints(roundIds));
        command.Parameters.Add(Smallint(GameId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            cells.Add(reader.GetInt64(0), CellsOf(reader, 1));
        }

        return cells;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<BauCuaPaidRound>> ReadPaidRoundsAsync(int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        // Walks the (game_id, gn) index down from the newest round, settled ones taken until `count`.
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT r.id, r.gn, r.die1, r.die2, r.die3, {BonusColumns}
              FROM game.baucua_round AS r
             WHERE r.game_id = $1 AND r.status = {(short)BauCuaRoundStatus.Settled}
             ORDER BY r.gn DESC
             LIMIT $2
            """);
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = count });
        var rounds = new List<BauCuaPaidRound>(count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var dice = new Dice((Animal)reader.GetInt16(2), (Animal)reader.GetInt16(3), (Animal)reader.GetInt16(4));
            rounds.Add(new BauCuaPaidRound(reader.GetInt64(0), reader.GetInt64(1), dice, CellsOf(reader, 5)));
        }

        return rounds;
    }

    /// <summary>
    /// The Bonus version's close (1 -> 2), in ONE transaction (contract §7, §8.3): the round is locked FOR UPDATE — that waits for every
    /// bet batch holding it FOR SHARE, and none can follow —; its cells are drawn NOW, after the last bet, from the approved table; then the
    /// admin's levers, as the family's close has them (docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2): a pending set-result first — its cells, if it
    /// lights any, in the place of the draw (V956) —, else "auto thua"
    /// judged UNDER the cells (<see cref="AutoLose.Worst(IReadOnlyList{PlacedBet}, IReadOnlyList{BonusCell}, IRandomSource)"/>); and the
    /// close writes the cells — and the forced dice, if any — with the status. Nothing is told before the COMMIT: the cells did not exist.
    /// False when the round is not open, not yet due, or the lease is not held (or was taken after the close time).
    /// </summary>
    private async Task<BauCuaClose> CloseWithBonusAsync(BauCuaLease lease, long roundId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var table = bonus?.Table
            ?? throw new InvalidOperationException($"Bầu Cua {GameId} has no approved bonus table: round {roundId} cannot close with its cells.");
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        await using (var locking = new NpgsqlCommand(
            $"""
            SELECT r.id
              FROM game.baucua_round AS r
             WHERE r.id = $4 AND r.status = {(short)BauCuaRoundStatus.Open} AND r.closes_at <= clock_timestamp()
               AND {HeldBy("r", "$1", "$2", "$3", PresentAtClose)}
               FOR UPDATE OF r
            """,
            connection,
            transaction))
        {
            AddLease(locking, lease);
            locking.Parameters.Add(Bigint(roundId));
            if (await locking.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is null)
            {
                return new BauCuaClose(false, null);
            }
        }

        var cells = BonusDraw.Draw(table, _draws);

        // A fresh statement: every batch the lock waited for has committed, and none can follow it.
        bool anyWallet;
        await using (var positions = new NpgsqlCommand(
            "SELECT EXISTS (SELECT 1 FROM game.baucua_round_player AS p WHERE p.round_id = $1)", connection, transaction))
        {
            positions.Parameters.Add(Bigint(roundId));
            anyWallet = (bool)(await positions.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        Dice? forced = null;
        long? appliedOverrideId = null;
        if (configuration is not null && IdentityOptions.RegistrationClosed(configuration))
        {
            // set-result (chỉnh cầu): a pending admin override for this game, taken for this transaction (SKIP LOCKED leaves a SET or
            // clear in flight alone). Precedence over auto-lose; marked applied with the close.
            await using (var pending = new NpgsqlCommand(
                "SELECT id, die1, die2, die3, bonus_gates, bonus_dice, bonus_payouts FROM game.baucua_result_override"
                + " WHERE game_id = $1 AND status = 1 FOR UPDATE SKIP LOCKED",
                connection,
                transaction))
            {
                pending.Parameters.Add(Smallint(GameId));
                await using var row = await pending.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                if (await row.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    appliedOverrideId = row.GetInt64(0);
                    forced = new Dice((Animal)row.GetInt16(1), (Animal)row.GetInt16(2), (Animal)row.GetInt16(3));

                    // The cells the set lights (V956), in its place of the draw above: a payout it left out is drawn from the
                    // version's table, as an unset round's is. The cell's own checks still hold — it is a BonusCell like any other.
                    if (!await row.IsDBNullAsync(4, cancellationToken).ConfigureAwait(false))
                    {
                        var gates = await row.GetFieldValueAsync<short[]>(4, cancellationToken).ConfigureAwait(false);
                        var counts = await row.GetFieldValueAsync<short[]>(5, cancellationToken).ConfigureAwait(false);
                        var payouts = await row.GetFieldValueAsync<int?[]>(6, cancellationToken).ConfigureAwait(false);
                        cells = [.. gates.Select((gate, at) =>
                            new BonusCell((Animal)gate, counts[at], payouts[at] ?? BonusDraw.PayoutFor(table, counts[at], _draws)))];
                    }
                }
            }

            // auto thua: only when no set-result won, and only with bets on the table; the house's net under the cells just drawn.
            if (forced is null && anyWallet)
            {
                int percent;
                await using (var control = new NpgsqlCommand(
                    "SELECT coalesce((SELECT auto_lose_percent FROM game.result_control WHERE game_id = $1), 0)", connection, transaction))
                {
                    control.Parameters.Add(Smallint(GameId));
                    percent = (int)(await control.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
                }

                if (AutoLose.Strikes(percent, AutoLoseRandom.NextBelow(100)))
                {
                    var bets = await ReadBetsAsync(new NpgsqlCommand(RoundBetsSql, connection, transaction), roundId, cancellationToken).ConfigureAwait(false);
                    forced = AutoLose.Worst(bets, cells, AutoLoseRandom);
                }
            }
        }

        await using (var close = new NpgsqlCommand(
            $"""
            UPDATE game.baucua_round AS r
               SET status = {(short)BauCuaRoundStatus.Closed}, closed_at = clock_timestamp(),
                   bonus_gates = $5, bonus_dice = $6, bonus_payouts = $7{(forced is null ? string.Empty : ", die1 = $8, die2 = $9, die3 = $10")}
             WHERE r.id = $4 AND r.status = {(short)BauCuaRoundStatus.Open} AND r.closes_at <= clock_timestamp()
               AND {HeldBy("r", "$1", "$2", "$3", PresentAtClose)}
            """,
            connection,
            transaction))
        {
            AddLease(close, lease);
            close.Parameters.Add(Bigint(roundId));
            close.Parameters.Add(Smallints(cells.Select(cell => (short)(int)cell.Gate)));
            close.Parameters.Add(Smallints(cells.Select(cell => (short)cell.Dice)));
            close.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Integer, Value = cells.Select(cell => cell.Payout).ToArray() });
            if (forced is { } f)
            {
                close.Parameters.Add(Smallint((short)(int)f.First));
                close.Parameters.Add(Smallint((short)(int)f.Second));
                close.Parameters.Add(Smallint((short)(int)f.Third));
            }

            if (await close.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new InvalidOperationException($"Bau Cua round {roundId} was locked to close and did not close.");
            }
        }

        if (appliedOverrideId is { } overrideId)
        {
            await using var mark = new NpgsqlCommand(
                "UPDATE game.baucua_result_override SET status = 2, applied_round_id = $2, applied_at = clock_timestamp() WHERE id = $1",
                connection,
                transaction);
            mark.Parameters.Add(Bigint(overrideId));
            mark.Parameters.Add(Bigint(roundId));
            await mark.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new BauCuaClose(true, null);
    }

    /// <summary>The cells the settlement pays, read in its transaction (the round's row is locked by its transition).</summary>
    private static async Task<IReadOnlyList<BonusCell>> ReadBonusWithinAsync(LedgerTransactionContext context, long roundId, CancellationToken cancellationToken)
    {
        var command = context.CreateCommand($"SELECT {BonusColumns} FROM game.baucua_round AS r WHERE r.id = $1");
        command.Parameters.Add(Bigint(roundId));
        return await ReadCellsAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The cells of one round's row, read by <paramref name="command"/> (its three bonus columns first): none when NULL.</summary>
    private static async Task<IReadOnlyList<BonusCell>> ReadCellsAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using (command)
        {
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException("The round whose bonus cells were asked for is not there.");
            }

            return CellsOf(reader, 0);
        }
    }

    /// <summary>The cells in the three columns from <paramref name="first"/> on. V710's CHECK holds them all three NULL or of one length.</summary>
    internal static IReadOnlyList<BonusCell> CellsOf(NpgsqlDataReader reader, int first)
    {
        if (reader.IsDBNull(first))
        {
            return [];
        }

        var gates = reader.GetFieldValue<short[]>(first);
        var dice = reader.GetFieldValue<short[]>(first + 1);
        var payouts = reader.GetFieldValue<int[]>(first + 2);
        if (dice.Length != gates.Length || payouts.Length != gates.Length)
        {
            throw new InvalidOperationException("A round's bonus columns differ in length.");
        }

        return BonusCell.Valid([.. gates.Select((gate, i) => new BonusCell((Animal)gate, dice[i], payouts[i]))], nameof(reader));
    }
}
