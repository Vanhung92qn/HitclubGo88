using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Live.Relay;

/// <summary>A receiving server a key stands for (game.live_relay_consumer, V552).</summary>
public sealed record LiveRelayConsumer(string Name);

/// <summary>
/// The receiving servers of a relay's source and their keys (docs/THIET-KE-NGUON-LIVE-CHUNG.md §10, V552): a key is 256 random bits from
/// the cryptographic generator, shown once when it is given; the table keeps only its SHA-256. One live key a name; a revoked key never
/// opens again. Given and revoked through the NOLOGIN live_relay_keeper's two functions; found by its hash at every call.
/// </summary>
public sealed partial class LiveRelayConsumers(NpgsqlDataSource dataSource)
{
    /// <summary>The longest value read as a key (a key is 43 characters): anything longer is no key, and is not hashed.</summary>
    public const int MostKeyLength = 64;

    /// <summary>A call notes the consumer's last call at most this often (a write a minute, not one a long poll).</summary>
    public static readonly TimeSpan SeenEvery = TimeSpan.FromMinutes(1);

    private static readonly TimeSpan QuickStatement = TimeSpan.FromSeconds(2);

    /// <summary>Whether <paramref name="name"/> is one the table takes (the CHECK of V552).</summary>
    public static bool IsName(string? name) => name is not null && NameForm().IsMatch(name);

    /// <summary>
    /// Gives <paramref name="name"/> a new key — the only time it is seen — or null when the name has a live key already (revoke it first).
    /// </summary>
    public async Task<string?> AddAsync(string name, CancellationToken cancellationToken)
    {
        if (!IsName(name))
        {
            throw new ArgumentException($"'{name}' is not a consumer name (a-z, 0-9 and '-', at most 48, a letter or digit first).", nameof(name));
        }

        var key = Base64Url(RandomNumberGenerator.GetBytes(32));
        await using var command = dataSource.CreateCommand("SELECT game.live_relay_add_key($1, $2)", QuickStatement);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = name });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bytea, Value = HashOf(key) });
        try
        {
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (PostgresException ex) when (ex.SqlState == "LRL02")
        {
            return null;
        }

        return key;
    }

    /// <summary>Revokes <paramref name="name"/>'s live key: whether it had one.</summary>
    public async Task<bool> RevokeAsync(string name, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT game.live_relay_revoke_key($1)", QuickStatement);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = name });
        return (int)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))! > 0;
    }

    /// <summary>
    /// The consumer <paramref name="key"/> stands for while it is not revoked, its call noted (at most once every <see cref="SeenEvery"/>);
    /// null for a revoked key, an unknown one, or a value that is no key at all.
    /// </summary>
    public async Task<LiveRelayConsumer?> ResolveAsync(string? key, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(key) || key.Length > MostKeyLength)
        {
            return null;
        }

        var hash = HashOf(key);
        string name;
        bool due;
        await using (var find = dataSource.CreateCommand(
            """
            SELECT c.name, c.last_seen_at IS NULL OR c.last_seen_at < clock_timestamp() - $2 * interval '1 second'
              FROM game.live_relay_consumer AS c
             WHERE c.key_hash = $1 AND c.revoked_at IS NULL
            """,
            QuickStatement))
        {
            find.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bytea, Value = hash });
            find.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = (int)SeenEvery.TotalSeconds });
            await using var reader = await find.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            name = reader.GetString(0);
            due = reader.GetBoolean(1);
        }

        if (due)
        {
            await using var seen = dataSource.CreateCommand(
                "UPDATE game.live_relay_consumer SET last_seen_at = clock_timestamp() WHERE key_hash = $1 AND revoked_at IS NULL", QuickStatement);
            seen.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bytea, Value = hash });
            await seen.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        return new LiveRelayConsumer(name);
    }

    private static byte[] HashOf(string key) => SHA256.HashData(Encoding.UTF8.GetBytes(key));

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,47}$", RegexOptions.CultureInvariant)]
    private static partial Regex NameForm();
}
