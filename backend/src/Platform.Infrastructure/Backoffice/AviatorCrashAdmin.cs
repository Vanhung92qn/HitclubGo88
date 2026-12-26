using System.Data;
using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Games.Aviator;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Identity;

namespace Platform.Infrastructure.Backoffice;

/// <summary>What setting Aviator's crash came to.</summary>
public enum AviatorCrashSetResult
{
    /// <summary>The round has not flown: the order waits for its take-off.</summary>
    Waiting,

    /// <summary>The round is in flight: the crash is moved, now.</summary>
    Moved,

    /// <summary>Public sign-up is open: the lab gate.</summary>
    Disabled,

    /// <summary>No round can take it: between two rounds, frozen, or the bird is dead.</summary>
    Closed,

    /// <summary>In flight, a point less than a second ahead of the bird.</summary>
    TooSoon,

    /// <summary>In flight, a round that pops its jackpot: its crash is the jackpot's, never moved.</summary>
    Jackpot,

    /// <summary>
    /// The database refused the rate the host let through: its version's ceiling (game.aviator_version) is not the host's
    /// (<see cref="CrashLevers.IsCrashRate"/>). Said by its name, never as a closed round.
    /// </summary>
    Rate,
}

/// <summary>
/// What a set came to; <paramref name="Gn"/> is the round it is for (or was refused for), <paramref name="FromRate"/> what a moved crash was,
/// <paramref name="CrashRate"/> where the bird crashes after a crash-now (<see cref="AviatorCrashAdmin.CrashNowAsync"/> alone says it).
/// </summary>
public sealed record AviatorCrashSetOutcome(AviatorCrashSetResult Result, long? Gn = null, int? FromRate = null, int? CrashRate = null);

/// <summary>
/// The admin panel's lever on Aviator's crash (P8), connected as backoffice_app (docs/THIET-KE-AVIATOR.md §15). A set is for the round
/// running: game.admin_set_aviator_crash decides under the round's lock, before the flight an order its take-off applies, in flight
/// a move of the crash, at least a second ahead of the bird. Refused while public sign-up is open (the lab gate). Clearing cancels
/// an order that waits. Every set, refusal and clear writes an audit.event row in the same transaction.
/// </summary>
public sealed class AviatorCrashAdmin(NpgsqlDataSource dataSource, IConfiguration configuration)
{
    // A crash-now the way there made too late (TooSoon) is aimed again, further along the same flight.
    private const int CrashNowAttempts = 3;
    private const string FlightSavepoint = "crash_now";

    /// <summary>
    /// The board, as one JSON document built by the read-only V202 gate; its jackpot says whether it runs (<c>on</c>: JackpotSwitch, the
    /// game's switch and sign-up closed — the setting the jackpot ask reads), so the page offers no ask the ask would refuse.
    /// </summary>
    public async Task<string> TableAsync(short gameId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.aviator_admin_table($1)::text", connection);
        command.Parameters.Add(Smallint(gameId));
        var text = (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        if (text is null || JsonNode.Parse(text) is not JsonObject board)
        {
            return text ?? "null";
        }

        if (board["jackpot"] is JsonObject jackpot)
        {
            jackpot["on"] = JackpotSwitch.Read(configuration, gameId).On;
        }

        return board.ToJsonString();
    }

    /// <summary>
    /// The rounds that ended since <paramref name="since"/> — the start of the business day, which the caller computes with the business
    /// calendar (CLAUDE.md rule 14) — as one JSON document built by the read-only V204 gate: totals, each player, the rounds bet in.
    /// </summary>
    public async Task<string> DayAsync(short gameId, DateTimeOffset since, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.aviator_admin_day($1, $2)::text", connection);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = since.ToUniversalTime() });
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "null";
    }

    /// <summary>Round <paramref name="gn"/> as the page opens it (V204): its bets and players, its real shares, its lever orders, its pop; null when there is none.</summary>
    public async Task<string?> RoundAsync(short gameId, long gn, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.aviator_admin_round($1, $2)::text", connection);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = gn });
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Sets the crash of the round running to <paramref name="crashRate"/>, in whole hundredths; the caller checks the game's version lets the admin set it (<see cref="CrashLevers.IsCrashRate"/>).
    /// <paramref name="curve"/> is the game's: it says when its bird reaches the rate.
    /// </summary>
    public Task<AviatorCrashSetOutcome> SetAsync(
        short gameId, RateCurve curve, int crashRate, long actorUserId, string actorUsername, string? note, IPAddress? ip, CancellationToken cancellationToken) =>
        SetAsync(gameId, curve, crashRate, flightGn: null, actorUserId, actorUsername, note, ip, cancellationToken);

    /// <summary>
    /// Crashes the bird in flight as soon as the lever lets it (<see cref="CrashLevers.CrashNowRate"/>: a little over a second ahead). A
    /// crash that comes sooner on its own is left as it is (<see cref="AviatorCrashSetOutcome.FromRate"/> null). 🔴 Only the flight seen: with
    /// no bird in the air it is refused as closed, and it never becomes an order for a round on the ground.
    /// </summary>
    public async Task<AviatorCrashSetOutcome> CrashNowAsync(
        short gameId, AviatorVersion version, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(version);
        for (var attempt = 1; ; attempt++)
        {
            if (await FlightAsync(gameId, cancellationToken).ConfigureAwait(false) is not { } flight)
            {
                await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
                await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
                return await NoFlightAsync(connection, transaction, gameId, gn: null, actorUserId, ip, cancellationToken).ConfigureAwait(false);
            }

            var rate = CrashLevers.CrashNowRate(flight.FlownMs, version);
            if (!flight.Jackpot && flight.CrashRate <= rate)
            {
                return new AviatorCrashSetOutcome(AviatorCrashSetResult.Moved, flight.Gn, FromRate: null, flight.CrashRate);
            }

            var outcome = await SetAsync(gameId, version.Curve, rate, flight.Gn, actorUserId, actorUsername, note: null, ip, cancellationToken).ConfigureAwait(false);
            if (outcome.Result != AviatorCrashSetResult.TooSoon || attempt == CrashNowAttempts)
            {
                return outcome.Result == AviatorCrashSetResult.Moved ? outcome with { CrashRate = rate } : outcome;
            }
        }
    }

    /// <summary>The bird in the air by the database's clock, or null: no round, one on the ground, or a bird already dead.</summary>
    private async Task<Flight?> FlightAsync(short gameId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(
            """
            SELECT x.gn, x.flown_ms, x.crash_rate, x.jackpot
              FROM (SELECT (board->'round'->>'gn')::bigint AS gn, (board->'round'->>'status')::int AS status,
                           (extract(epoch FROM (board->>'now')::timestamptz - (board->'round'->>'flyingAt')::timestamptz) * 1000)::bigint AS flown_ms,
                           (board->'round'->>'crashMs')::bigint AS crash_ms, (board->'round'->>'crashRate')::int AS crash_rate,
                           (board->'round'->>'jackpot')::boolean AS jackpot
                      FROM game.aviator_admin_table($1) AS board) AS x
             WHERE x.status = 2 AND x.flown_ms < x.crash_ms
            """, connection);
        command.Parameters.Add(Smallint(gameId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new Flight(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt32(2), reader.GetBoolean(3))
            : null;
    }

    // A crash-now with no flight to crash: refused as closed and audited, with nothing else written.
    private static async Task<AviatorCrashSetOutcome> NoFlightAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, short gameId, long? gn, long actorUserId, IPAddress? ip, CancellationToken cancellationToken)
    {
        await BackofficeAudit.WriteAsync(
            connection, transaction, actorUserId, "aviator.crash.set.refused", $"game:{gameId}",
            $"{{\"now\":true,\"gn\":{gn?.ToString(CultureInfo.InvariantCulture) ?? "null"},\"reason\":\"closed\"}}", ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new AviatorCrashSetOutcome(AviatorCrashSetResult.Closed, gn);
    }

    // flightGn: the flight the set is for and no other; null, whatever round is running.
    private async Task<AviatorCrashSetOutcome> SetAsync(
        short gameId, RateCurve curve, int crashRate, long? flightGn, long actorUserId, string actorUsername, string? note, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(curve);
        var rate = crashRate.ToString(CultureInfo.InvariantCulture);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        if (!IdentityOptions.RegistrationClosed(configuration))
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "aviator.crash.set.refused", $"game:{gameId}",
                $"{{\"crashRate\":{rate},\"reason\":\"sign_up_open\"}}", ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return new AviatorCrashSetOutcome(AviatorCrashSetResult.Disabled);
        }

        if (flightGn is not null)
        {
            await transaction.SaveAsync(FlightSavepoint, cancellationToken).ConfigureAwait(false);
        }

        JsonElement answer;
        await using (var set = new NpgsqlCommand("SELECT game.admin_set_aviator_crash($1, $2, $3, $4, $5)::text", connection, transaction))
        {
            set.Parameters.Add(Smallint(gameId));
            set.Parameters.Add(Integer(crashRate));
            set.Parameters.Add(Integer((int)curve.MsOf(crashRate)));
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = $"admin:{actorUsername}" });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)note ?? DBNull.Value });
            var text = (string?)await set.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException("game.admin_set_aviator_crash answered NULL.");
            using var document = JsonDocument.Parse(text);
            answer = document.RootElement.Clone();
        }

        long? gn = answer.TryGetProperty("gn", out var number) ? number.GetInt64() : null;
        var at = gn?.ToString(CultureInfo.InvariantCulture) ?? "null";
        if (answer.TryGetProperty("refused", out var refused))
        {
            // Each refusal by its own name (V670): a reason this host does not know is not a closed round — it throws, nothing written.
            var reason = refused.GetString();
            var result = reason switch
            {
                "closed" => AviatorCrashSetResult.Closed,
                "soon" => AviatorCrashSetResult.TooSoon,
                "jackpot" => AviatorCrashSetResult.Jackpot,
                "rate" => AviatorCrashSetResult.Rate,
                _ => throw new InvalidOperationException($"game.admin_set_aviator_crash refused for '{reason}', a reason this host does not know."),
            };
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "aviator.crash.set.refused", $"game:{gameId}",
                $"{{\"crashRate\":{rate},\"gn\":{at},\"reason\":\"{reason}\"}}", ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return new AviatorCrashSetOutcome(result, gn);
        }

        int? fromRate = answer.TryGetProperty("fromRate", out var from) ? from.GetInt32() : null;
        var phase = answer.GetProperty("phase").GetString();
        if (flightGn is not null && (phase != "flight" || gn != flightGn))
        {
            // The flight ended on the way here and the set reached the next round: undone, that round keeps what it had.
            await transaction.RollbackAsync(FlightSavepoint, cancellationToken).ConfigureAwait(false);
            return await NoFlightAsync(connection, transaction, gameId, flightGn, actorUserId, ip, cancellationToken).ConfigureAwait(false);
        }

        await BackofficeAudit.WriteAsync(
            connection, transaction, actorUserId, "aviator.crash.set", $"game:{gameId}",
            $"{{\"crashRate\":{rate},\"gn\":{at},\"phase\":\"{phase}\",\"fromRate\":{fromRate?.ToString(CultureInfo.InvariantCulture) ?? "null"}}}", ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new AviatorCrashSetOutcome(phase == "flight" ? AviatorCrashSetResult.Moved : AviatorCrashSetResult.Waiting, gn, fromRate);
    }

    /// <summary>Cancels the order that waits, if any. A crash already moved stays moved: set it again.</summary>
    public async Task<bool> ClearAsync(short gameId, long actorUserId, IPAddress? ip, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        int cancelled;
        await using (var command = new NpgsqlCommand(
            "UPDATE game.aviator_crash_order SET status = 3, reason = 'Admin huỷ lệnh.' WHERE game_id = $1 AND status = 1", connection, transaction))
        {
            command.Parameters.Add(Smallint(gameId));
            cancelled = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (cancelled > 0)
        {
            await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, "aviator.crash.clear", $"game:{gameId}", null, ip, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return cancelled > 0;
    }

    private readonly record struct Flight(long Gn, long FlownMs, int CrashRate, bool Jackpot);

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };
}
