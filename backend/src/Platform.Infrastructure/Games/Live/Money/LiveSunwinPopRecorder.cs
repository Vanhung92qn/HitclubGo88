using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Live.Money;

/// <summary>
/// One of Sunwin's own jackpot pops on a live game (<c>game.live_sunwin_pop</c>, V430; live-core-7), as the clients' jackpot history shows it.
/// </summary>
/// <param name="SessionId">The Dealer's round number.</param>
/// <param name="PoppedAt">When the database recorded the round's result.</param>
/// <param name="OpensAt">When the Dealer's round opened betting, as upstream timed it; null when the feed did not see it.</param>
/// <param name="Jackpot">The jackpot that popped: the round's amount at result (1956), else at open (1955); null when neither was recorded.</param>
/// <param name="Gates">The gates it popped on, by the game's rules.</param>
/// <param name="Ours">What OUR table shared on it, when it had a round there (<c>game.live_jackpot_pop</c>): null otherwise.</param>
public sealed record LiveSunwinPop(
    int GameId,
    long SessionId,
    DateTimeOffset PoppedAt,
    DateTimeOffset? OpensAt,
    long? Jackpot,
    string ResultRaw,
    string JackpotRaw,
    IReadOnlyList<short> Gates,
    LiveJackpotPop? Ours);

/// <summary>A page of a game's Sunwin pops, newest first, and how many it has in all.</summary>
public sealed record LiveSunwinPops(int Total, IReadOnlyList<LiveSunwinPop> Pops);

/// <summary>
/// Records every upstream jackpot pop on the live games with a jackpot (<see cref="LiveJackpotStore.Games"/>) the relayed mirror holds
/// (docs/THIET-KE-LIVE.md §5.15, live-core-7; the owner's choice (b) of 13/11) — whatever our table did on it, open or closed, bet on or
/// not — once, for ever. A pop is a Dealer round of the mirror (<c>game.live_round</c>) that the upstream itself says popped (<c>is_jackpot</c>,
/// written once with its result — live-core-8), its gates those the game's own rules name (<see cref="LiveJackpotStore.GatesOf"/>, the reading the shares are paid by). Runs in ONE process, the
/// worker; moves no money.
/// <para>
/// Every <see cref="Every"/> it reads each game's rounds with a jackpot result newer than its cursor, a page of <see cref="PageSize"/> at a
/// time on the mirror's key — at most <see cref="MostPagesPerPass"/> pages a pass, each its own short statement, so the first pass after the
/// table was made (every round the mirror already holds) neither holds a long statement nor keeps the pass from ending: it goes on at the
/// next. Each pass reads <see cref="Overlap"/> rounds behind the newest it read, for a result the feed recorded late (from the upstream's
/// history, at most its last 100 results). A restarted worker starts <see cref="Overlap"/> rounds behind the newest pop recorded, or at the
/// mirror's first round when there is none. Writing is <c>INSERT … ON CONFLICT DO NOTHING</c>: reading a round twice records it once.
/// </para>
/// </summary>
public sealed partial class LiveSunwinPopRecorder(
    NpgsqlDataSource dataSource, ILiveRulesCatalog catalog, TimeProvider time, ILogger<LiveSunwinPopRecorder> logger) : BackgroundService
{
    /// <summary>How often a pass runs.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromSeconds(15);

    /// <summary>The rounds a statement reads.</summary>
    public const int PageSize = 500;

    /// <summary>The most pages a pass reads of a game: a long backlog is read over several passes.</summary>
    public const int MostPagesPerPass = 20;

    /// <summary>How many rounds behind the newest it read a pass reads again: the results the feed records late (upstream's last 100).</summary>
    public const int Overlap = 100;

    private const int MostResultLength = 512;
    private const int MostJackpotRawLength = 64;
    private static readonly TimeSpan QuickStatement = TimeSpan.FromSeconds(2);

    // Each game's cursor: the rounds after it are read at the next pass. One pass at a time (the timer's loop).
    private readonly Dictionary<short, long> _after = [];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Every, time);
        do
        {
            try
            {
                await RecordAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                // Nothing moved but the cursors: the next pass reads again from where this one stood.
                Log.PassFailed(logger, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    /// <summary>One pass over the games with a jackpot: returns how many pops it recorded (a pop recorded before is not counted again).</summary>
    public async Task<int> RecordAsync(CancellationToken cancellationToken)
    {
        var recorded = 0;
        foreach (var game in LiveJackpotStore.Games.Order())
        {
            var from = _after.TryGetValue(game, out var after) ? after : await StartAsync(game, cancellationToken).ConfigureAwait(false);
            var newest = from;
            for (var page = 0; page < MostPagesPerPass; page++)
            {
                var rounds = await ReadRoundsAsync(game, newest, cancellationToken).ConfigureAwait(false);
                foreach (var round in rounds)
                {
                    if (round.Holdable && LiveJackpotStore.GatesOf(catalog, game, round.ResultRaw, round.JackpotRaw, round.SunwinPopped) is { } gates
                        && await InsertAsync(game, round, gates, cancellationToken).ConfigureAwait(false))
                    {
                        recorded++;
                        Log.Popped(logger, game, round.SessionId, gates, round.Jackpot);
                    }
                }

                if (rounds.Count > 0)
                {
                    newest = rounds[^1].SessionId;
                }

                if (rounds.Count < PageSize)
                {
                    break;
                }
            }

            // Read again from Overlap rounds behind the newest read, never further back than this pass began.
            _after[game] = Math.Max(from, newest - Overlap);
        }

        return recorded;
    }

    /// <summary>Where a game's reading starts in this process: <see cref="Overlap"/> rounds behind its newest pop, or before any round.</summary>
    private async Task<long> StartAsync(short game, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT max(session_id) FROM game.live_sunwin_pop WHERE game_id = $1", QuickStatement);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = (int)game });
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long newest ? newest - Overlap : long.MinValue;
    }

    private async Task<List<MirrorRound>> ReadRoundsAsync(short game, long after, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT l.session_id, l.result_raw, l.jackpot_raw, l.result_recorded_at, l.bet_open_at, coalesce(l.jackpot_amount_at_result, l.jackpot_amount),
                   l.is_jackpot
              FROM game.live_round AS l
             WHERE l.game_id = $1 AND l.session_id > $2 AND l.phase = 2 AND l.jackpot_raw IS NOT NULL
             ORDER BY l.session_id
             LIMIT $3
            """,
            QuickStatement);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = (int)game });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = after });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = PageSize });
        var rounds = new List<MirrorRound>(PageSize);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var sessionId = reader.GetInt64(0);
            var result = reader.GetString(1);
            var raw = reader.GetString(2);
            // Strings the table could not hold are no pop anyone could be shown: not recorded (the cursor still moves past them).
            if (result.Length is 0 or > MostResultLength || raw.Length is 0 or > MostJackpotRawLength)
            {
                rounds.Add(new MirrorRound(sessionId, "", "", default, null, null, SunwinPopped: false, Holdable: false));
                continue;
            }

            var jackpot = reader.IsDBNull(5) ? (long?)null : reader.GetInt64(5);
            rounds.Add(new MirrorRound(
                sessionId,
                result,
                raw,
                reader.GetFieldValue<DateTimeOffset>(3),
                reader.IsDBNull(4) ? null : reader.GetFieldValue<DateTimeOffset>(4),
                jackpot is >= 1 and <= Platform.Core.Ledger.MoneyLimits.MaxAbsoluteAmount ? jackpot : null,
                SunwinPopped: reader.GetBoolean(6),
                Holdable: true));
        }

        return rounds;
    }

    /// <summary>Records a pop once: whether this call recorded it (false: it was already).</summary>
    private async Task<bool> InsertAsync(short game, MirrorRound round, List<short> gates, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            INSERT INTO game.live_sunwin_pop (game_id, session_id, popped_at, opens_at, jackpot, result_raw, jackpot_raw, gates)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8)
            ON CONFLICT (game_id, session_id) DO NOTHING
            """,
            QuickStatement);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = (int)game });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = round.SessionId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = round.PoppedAt });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = round.OpensAt is { } opens ? opens : DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = round.Jackpot is { } jackpot ? jackpot : DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = round.ResultRaw });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = round.JackpotRaw });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = gates.ToArray() });
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    private sealed record MirrorRound(
        long SessionId, string ResultRaw, string JackpotRaw, DateTimeOffset PoppedAt, DateTimeOffset? OpensAt, long? Jackpot, bool SunwinPopped, bool Holdable);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Live Sunwin pop recorded: game {GameId}, Dealer #{SessionId}, gates {Gates}, jackpot {Jackpot}")]
        public static partial void Popped(ILogger logger, short gameId, long sessionId, IReadOnlyList<short> gates, long? jackpot);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live Sunwin pop recorder: a pass failed; reading again at the next one")]
        public static partial void PassFailed(ILogger logger, Exception exception);
    }
}
