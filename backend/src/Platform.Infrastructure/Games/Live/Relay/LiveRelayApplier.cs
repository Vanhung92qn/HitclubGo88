using Npgsql;
using NpgsqlTypes;
using Platform.Core.Live;
using Platform.Infrastructure.Games.Volta;

namespace Platform.Infrastructure.Games.Live.Relay;

/// <summary>
/// What one read's rows did on a receiving server: written, passed over (nothing newer), held back, not writable here, or of a game this
/// server does not serve.
/// </summary>
public sealed record LiveRelayApplied(int Written, int Older, int Held, int Unwritable, int NotServed = 0)
{
    public static LiveRelayApplied None { get; } = new(0, 0, 0, 0);

    public LiveRelayApplied Add(LiveRelayRowFate fate) => fate switch
    {
        LiveRelayRowFate.Written => this with { Written = Written + 1 },
        LiveRelayRowFate.Older => this with { Older = Older + 1 },
        LiveRelayRowFate.Held => this with { Held = Held + 1 },
        LiveRelayRowFate.NotServed => this with { NotServed = NotServed + 1 },
        _ => this with { Unwritable = Unwritable + 1 },
    };
}

/// <summary>What became of one source row on a receiving server.</summary>
public enum LiveRelayRowFate
{
    /// <summary>Applied, in one transaction with its mark.</summary>
    Written,

    /// <summary>The receiver holds as new a version or newer: nothing to do (a row handed again, an old version behind a newer).</summary>
    Older,

    /// <summary>A Dealer round the receiver does not have yet, still open, while its clock check fails: no new round of ours on it.</summary>
    Held,

    /// <summary>
    /// A row the doors never write: a lightning out of its one form, a lightning table's round recorded plain before it carried a lightning
    /// (live-core-15), or one whose result does not end with its lightning. Passed over, logged: a row that fails every time would stop the
    /// relay for every game.
    /// </summary>
    Unwritable,

    /// <summary>
    /// A row of a game this server does not serve (not one of <see cref="LiveRelayApplier.Served"/>): a source that ignores the games a
    /// receiver names hands every game it has. Never written — the receiver's CHECKs admit only its own games, and a row refused every time
    /// would stop the relay for every game —; counted, logged, and the cursor goes on past it.
    /// </summary>
    NotServed,
}

/// <summary>
/// A relay's receiving server applying what its source handed (docs/THIET-KE-NGUON-LIVE-CHUNG.md §11), through the SAME doors the feeds write
/// with (<see cref="LiveRoundStore.On"/>, <see cref="VoltaMatchStore.On"/>, <see cref="LiveTokenVault"/>): the result written once (V353), a
/// differing one kept as a conflict and never applied, the source's instants kept.
/// <list type="bullet">
/// <item><b>One row, one transaction</b>, on the caller's connection — the one that holds the relay's advisory lock: the row's FOR NO KEY UPDATE, the
/// mark compared, the doors, the mark written. A round the receiver does not have is created whole in it (opened, its jackpot, its lock, its
/// result): the opener of our rounds never sees it half way.</item>
/// <item><b>Newer only</b>: a row is applied when its source writer (<c>written_xid</c>) is newer than the row's mark (<c>relay_xid</c>, V553).
/// After the source was restored into a new cluster (<paramref name="restored"/> in <see cref="ApplyAsync"/>) its numbers start low again:
/// that read's rows are applied whatever the marks say, and take the new numbers.</item>
/// <item><b>No new round while the clocks disagree</b>: a Dealer round the receiver does not have, still open, is held back — its open
/// rows come again at the source's next frame; a round already here goes on to its result.</item>
/// <item><b>Its own games only</b> (<see cref="Served"/>): a row of any other game is passed over before anything is read or written.</item>
/// </list>
/// </summary>
public sealed class LiveRelayApplier(LiveRoundStore rounds, LiveTokenVault vault, VoltaMatchStore volta)
{
    /// <summary>The games whose rows this server writes: its live games (<see cref="LiveFakeFeed.Games"/>), the ones it names to its source.</summary>
    internal IReadOnlySet<int> Served { get; init; } = LiveFakeFeed.Games;

    /// <summary>Applies <paramref name="changes"/>' rows one by one, each in a transaction of its own on <paramref name="connection"/>.</summary>
    public async Task<LiveRelayApplied> ApplyAsync(
        NpgsqlConnection connection, LiveRelayChanges changes, bool restored, bool newRoundsAllowed, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(changes);
        var applied = LiveRelayApplied.None;
        foreach (var round in changes.Rounds)
        {
            applied = applied.Add(
                Served.Contains(round.GameId)
                    ? await ApplyRoundAsync(connection, round, restored, newRoundsAllowed, cancellationToken).ConfigureAwait(false)
                    : LiveRelayRowFate.NotServed);
        }

        foreach (var token in changes.VideoTokens)
        {
            applied = applied.Add(
                Served.Contains(token.GameId)
                    ? await ApplyTokenAsync(connection, token, restored, cancellationToken).ConfigureAwait(false)
                    : LiveRelayRowFate.NotServed);
        }

        foreach (var match in changes.VoltaMatches)
        {
            applied = applied.Add(
                Served.Contains(match.GameId)
                    ? await ApplyMatchAsync(connection, match, restored, cancellationToken).ConfigureAwait(false)
                    : LiveRelayRowFate.NotServed);
        }

        foreach (var feed in changes.VoltaFeeds)
        {
            applied = applied.Add(
                Served.Contains(feed.GameId)
                    ? await ApplyFeedAsync(connection, feed, restored, cancellationToken).ConfigureAwait(false)
                    : LiveRelayRowFate.NotServed);
        }

        return applied;
    }

    /// <summary>The games of <paramref name="changes"/>' rows this server does not serve, in order.</summary>
    public IReadOnlyList<int> NotServedGames(LiveRelayChanges changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        return
        [
            .. changes.Rounds.Select(row => row.GameId)
                .Concat(changes.VideoTokens.Select(row => row.GameId))
                .Concat(changes.VoltaMatches.Select(row => (int)row.GameId))
                .Concat(changes.VoltaFeeds.Select(row => (int)row.GameId))
                .Where(game => !Served.Contains(game))
                .Distinct()
                .Order(),
        ];
    }

    /// <summary>Whether a source row is newer than what the receiver holds (a row it does not have always is).</summary>
    public static bool IsNewer(bool exists, ulong? held, ulong? incoming, bool restored) =>
        !exists || restored || (incoming is { } source && (held is not { } mark || source > mark));

    private async Task<LiveRelayRowFate> ApplyRoundAsync(
        NpgsqlConnection connection, LiveRelayRound row, bool restored, bool newRoundsAllowed, CancellationToken cancellationToken)
    {
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        bool exists;
        short phase = 0;
        ulong? held = null;
        await using (var mark = new NpgsqlCommand(
            "SELECT phase, relay_xid FROM game.live_round WHERE game_id = $1 AND session_id = $2 FOR NO KEY UPDATE", connection, transaction))
        {
            mark.Parameters.Add(Integer(row.GameId));
            mark.Parameters.Add(Bigint(row.SessionId));
            await using var reader = await mark.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            exists = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            if (exists)
            {
                phase = reader.GetInt16(0);
                held = reader.IsDBNull(1) ? null : reader.GetFieldValue<ulong>(1);
            }
        }

        if (!IsNewer(exists, held, row.WrittenXid, restored))
        {
            return LiveRelayRowFate.Older;
        }

        if (!exists && row.Phase == 1 && !newRoundsAllowed)
        {
            return LiveRelayRowFate.Held;
        }

        var lightningTable = LiveRoundStore.CarriesLightning.Contains(row.GameId);
        if (!IsWritable(row, lightningTable))
        {
            // Decided before anything is written: a row that can never be written would fail its read for good, and with it every game's
            // (the doors refuse a lightning out of its one form with an ArgumentException, which no retry gets past).
            return LiveRelayRowFate.Unwritable;
        }

        var writer = rounds.On(connection, transaction);
        if (!exists || phase == 1)
        {
            await writer.OpenWithKeyAsync(
                row.GameId, row.SessionId, row.RoundKey, row.BetOpenAt, row.BetCloseAt, row.TimeBet, row.IsJackpot, row.DealerName, row.FirstSeenAt,
                cancellationToken).ConfigureAwait(false);
            await writer.RecordJackpotAsync(
                row.GameId, row.SessionId,
                new LiveJackpotSighting(row.JackpotAmount, row.JackpotAmountAtResult, row.JackpotAccumulation, row.JackpotRaw, row.JackpotAmountMinor),
                cancellationToken).ConfigureAwait(false);
            if (row.LockedAt is { } locked)
            {
                // A round still open shows the lightning it has so far; a result brings its own, final one.
                await writer.RecordLockAsync(row.GameId, row.SessionId, row.Phase == 1 ? row.Lightning : null, locked, cancellationToken).ConfigureAwait(false);
            }
        }

        if (row.Phase == 2)
        {
            var resultAt = row.ResultAt ?? row.ResultRecordedAt ?? row.FirstSeenAt;
            var recordedAt = row.ResultRecordedAt ?? resultAt;
            if (lightningTable)
            {
                await writer.SettleWithLightningAsync(
                    row.GameId, row.SessionId, PlainOf(row.ResultRaw!, row.Lightning)!, row.Lightning!, row.Result, row.JackpotRaw, row.IsJackpot,
                    resultAt, recordedAt, row.LockedAt, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await writer.SettleAsync(
                    row.GameId, row.SessionId, row.ResultRaw!, row.Result, row.BetTypeResult, row.JackpotRaw, row.IsJackpot, resultAt, recordedAt,
                    cancellationToken).ConfigureAwait(false);
            }

            // The one column the source writes after the result, in a transaction of its own (a round first seen in a history): a round
            // settled here before it came takes it now, through the source's door — only where ours has none (§13.10).
            if (row.BetOpenAt is { } openedAt)
            {
                await writer.RecordOpenTimeAsync(row.GameId, row.SessionId, openedAt, cancellationToken).ConfigureAwait(false);
            }
        }

        await MarkAsync(
            connection, transaction, "UPDATE game.live_round SET relay_xid = $3 WHERE game_id = $1 AND session_id = $2",
            [Integer(row.GameId), Bigint(row.SessionId)], row.WrittenXid, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return LiveRelayRowFate.Written;
    }

    private async Task<LiveRelayRowFate> ApplyTokenAsync(NpgsqlConnection connection, LiveRelayVideoToken row, bool restored, CancellationToken cancellationToken)
    {
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var (exists, held) = await HeldAsync(
            connection, transaction, "SELECT relay_xid FROM game.live_video_token WHERE game_id = $1 FOR NO KEY UPDATE", [Integer(row.GameId)], cancellationToken)
            .ConfigureAwait(false);
        if (!IsNewer(exists, held, row.WrittenXid, restored))
        {
            return LiveRelayRowFate.Older;
        }

        await vault.WriteVideoTokenAsync(
            connection, transaction,
            new LiveVideoToken(row.GameId, row.Provider, row.StreamName, row.Token, row.ObtainedAt, row.RenewAt, row.ExpiresAt, row.PlayerPage, row.PlayerPageNoSound),
            cancellationToken).ConfigureAwait(false);
        await MarkAsync(connection, transaction, "UPDATE game.live_video_token SET relay_xid = $2 WHERE game_id = $1", [Integer(row.GameId)], row.WrittenXid, cancellationToken)
            .ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return LiveRelayRowFate.Written;
    }

    private async Task<LiveRelayRowFate> ApplyMatchAsync(NpgsqlConnection connection, LiveRelayVoltaMatch row, bool restored, CancellationToken cancellationToken)
    {
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var (exists, held) = await HeldAsync(
            connection, transaction, "SELECT relay_xid FROM game.volta_match WHERE game_id = $1 AND event_id = $2 FOR NO KEY UPDATE",
            [Smallint(row.GameId), Bigint(row.EventId)], cancellationToken).ConfigureAwait(false);
        if (!IsNewer(exists, held, row.WrittenXid, restored))
        {
            return LiveRelayRowFate.Older;
        }

        await volta.On(connection, transaction).RecordMatchAsync(
            new VoltaMatchSighting(
                row.GameId, row.EventId, row.Home, row.Away, row.StartsAt, row.FinishesAt, row.HomeLogo, row.AwayLogo, row.VideoLink, row.Hash,
                row.ResultCode, row.HeadToHead),
            cancellationToken).ConfigureAwait(false);
        await MarkAsync(
            connection, transaction, "UPDATE game.volta_match SET relay_xid = $3 WHERE game_id = $1 AND event_id = $2",
            [Smallint(row.GameId), Bigint(row.EventId)], row.WrittenXid, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return LiveRelayRowFate.Written;
    }

    private async Task<LiveRelayRowFate> ApplyFeedAsync(NpgsqlConnection connection, LiveRelayVoltaFeed row, bool restored, CancellationToken cancellationToken)
    {
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var (exists, held) = await HeldAsync(
            connection, transaction, "SELECT relay_xid FROM game.volta_feed WHERE game_id = $1 FOR NO KEY UPDATE", [Smallint(row.GameId)], cancellationToken)
            .ConfigureAwait(false);
        if (!IsNewer(exists, held, row.WrittenXid, restored))
        {
            return LiveRelayRowFate.Older;
        }

        var writer = volta.On(connection, transaction);
        await writer.RecordFrameAsync(row.GameId, row.VideoBase, row.LastFrameAt, cancellationToken).ConfigureAwait(false);
        if (row.JackpotAmount is { } amount && row.JackpotSlots is { } slots)
        {
            await writer.RecordJackpotAsync(row.GameId, amount, slots, row.JackpotWon, row.JackpotSeenAt ?? row.LastFrameAt, cancellationToken).ConfigureAwait(false);
        }

        await MarkAsync(connection, transaction, "UPDATE game.volta_feed SET relay_xid = $2 WHERE game_id = $1", [Smallint(row.GameId)], row.WrittenXid, cancellationToken)
            .ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return LiveRelayRowFate.Written;
    }

    /// <summary>
    /// Whether the doors take the row: its lightning, if any, in its one form (<see cref="LiveLightning.TryReadLightning"/>); a result, if
    /// its round has one, with a lightning table's result ending with its lightning and something before it.
    /// </summary>
    private static bool IsWritable(LiveRelayRound row, bool lightningTable) =>
        (row.Lightning is null || LiveLightning.TryReadLightning(row.Lightning, out _))
        && (row.Phase != 2
            || (row.ResultRaw is not null && (!lightningTable || !string.IsNullOrWhiteSpace(PlainOf(row.ResultRaw, row.Lightning)))));

    /// <summary>
    /// A lightning table's result as its doors take it — the result without its lightning (the source stores it composed,
    /// '&lt;result&gt;|&lt;lightning&gt;') —, or null when the row carries none or its result does not end with it.
    /// </summary>
    private static string? PlainOf(string resultRaw, string? lightning) =>
        lightning is not null && resultRaw.EndsWith('|' + lightning, StringComparison.Ordinal) ? resultRaw[..^(lightning.Length + 1)] : null;

    private static async Task<(bool Exists, ulong? Held)> HeldAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, string sql, NpgsqlParameter[] key, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddRange(key);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? (true, reader.IsDBNull(0) ? null : reader.GetFieldValue<ulong>(0))
            : (false, null);
    }

    /// <summary>The row's mark: the source writer of what it holds now (a row of a full read written before V550 keeps none).</summary>
    private static async Task MarkAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, string sql, NpgsqlParameter[] key, ulong? writtenXid, CancellationToken cancellationToken)
    {
        if (writtenXid is not { } xid)
        {
            return;
        }

        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddRange(key);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Xid8, Value = xid });
        if (await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new InvalidOperationException($"Live relay: the row written is not there to mark ({sql}).");
        }
    }

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };
}
