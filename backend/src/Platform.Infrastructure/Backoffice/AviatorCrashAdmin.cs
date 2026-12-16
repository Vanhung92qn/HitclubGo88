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

/// <summary>What a set came to; <paramref name="Gn"/> is the round it is for (or was refused for), <paramref name="FromRate"/> what a moved crash was.</summary>
public sealed record AviatorCrashSetOutcome(AviatorCrashSetResult Result, long? Gn = null, int? FromRate = null);

/// <summary>
/// The admin panel's lever on Aviator's crash (P8), connected as backoffice_app (docs/THIET-KE-AVIATOR.md §15). A set is for the round
/// running: game.admin_set_aviator_crash decides under the round's lock, before the flight an order its take-off applies, in flight
/// a move of the crash, at least a second ahead of the bird. Refused while public sign-up is open (the lab gate). Clearing cancels
/// an order that waits. Every set, refusal and clear writes an audit.event row in the same transaction.
/// </summary>
public sealed class AviatorCrashAdmin(NpgsqlDataSource dataSource, IConfiguration configuration)
{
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
    public async Task<AviatorCrashSetOutcome> SetAsync(
        short gameId, RateCurve curve, int crashRate, long actorUserId, string actorUsername, string? note, IPAddress? ip, CancellationToken cancellationToken)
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

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };
}
