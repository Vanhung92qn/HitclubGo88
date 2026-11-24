using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Identity;

/// <summary>
/// The players' Telegram bot as the hosts configure it: the key that seals its token, and where the Bot API is. The token itself is not
/// configuration: the admin's "Bot Telegram" page sets it, sealed, in identity.telegram_bot (V490; owner 2026-11-24).
/// </summary>
public sealed class TelegramOptions
{
    /// <summary><c>Telegram__BotKey</c> (TELEGRAM_BOT_KEY of the VPS .env): 32 bytes as 64 hex characters. Missing ⇒ the feature is closed.</summary>
    public const string BotKeyConfigKey = "Telegram:BotKey";

    /// <summary><c>Telegram__ApiBase</c>: the Bot API's address; a test or an e2e run points it at a fake one.</summary>
    public const string ApiBaseConfigKey = "Telegram:ApiBase";

    public static readonly Uri DefaultApiBase = new("https://api.telegram.org/");

    private const int KeyBytes = 32;

    /// <summary>The sealing key, or null when the host has none (the feature is then closed — never a crash, rule 16).</summary>
    public byte[]? BotKey { get; init; }

    public Uri ApiBase { get; init; } = DefaultApiBase;

    /// <summary>Why the key is unusable, for one log line at start (never the key); null when it is usable or simply absent.</summary>
    public string? KeyProblem { get; init; }

    public static TelegramOptions FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var apiBase = configuration[ApiBaseConfigKey] is { Length: > 0 } text
            ? new Uri(text.EndsWith('/') ? text : text + "/", UriKind.Absolute)
            : DefaultApiBase;

        var hex = configuration[BotKeyConfigKey]?.Trim();
        if (string.IsNullOrEmpty(hex))
        {
            return new TelegramOptions { ApiBase = apiBase };
        }

        byte[] key;
        try
        {
            key = Convert.FromHexString(hex);
        }
        catch (FormatException)
        {
            return new TelegramOptions { ApiBase = apiBase, KeyProblem = $"{BotKeyConfigKey} is not hexadecimal" };
        }

        return key.Length == KeyBytes
            ? new TelegramOptions { ApiBase = apiBase, BotKey = key }
            : new TelegramOptions { ApiBase = apiBase, KeyProblem = $"{BotKeyConfigKey} is {key.Length} bytes, not {KeyBytes}" };
    }
}

/// <summary>
/// Seals and opens the bot's token (AES-256-GCM, a fresh nonce each time; <c>nonce(12) || ciphertext || tag(16)</c>), bound to its purpose
/// by the associated data, so a sealed TOTP secret or anything else sealed under another key or purpose never opens as a token.
/// </summary>
public sealed class TelegramTokenSealer(TelegramOptions options)
{
    private const int NonceSize = 12;
    private const int TagSize = 16;

    private static readonly byte[] Purpose = "platform/telegram-bot-token/v1"u8.ToArray();

    /// <summary>Whether this host holds the key: without it nothing is sealed or opened, and the feature is closed.</summary>
    public bool HasKey => options.BotKey is not null;

    public byte[] Seal(string token)
    {
        ArgumentNullException.ThrowIfNull(token);
        var key = options.BotKey ?? throw new InvalidOperationException("No Telegram bot key: the token cannot be sealed.");
        var plaintext = Encoding.UTF8.GetBytes(token);
        var sealedToken = new byte[NonceSize + plaintext.Length + TagSize];
        var nonce = sealedToken.AsSpan(0, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(nonce, plaintext, sealedToken.AsSpan(NonceSize, plaintext.Length), sealedToken.AsSpan(NonceSize + plaintext.Length, TagSize), Purpose);
        return sealedToken;
    }

    /// <summary>The token, or null when it does not open under this host's key (another key, tampered bytes) — the feature is then closed.</summary>
    public string? Open(byte[] sealedToken)
    {
        ArgumentNullException.ThrowIfNull(sealedToken);
        if (options.BotKey is not { } key || sealedToken.Length < NonceSize + TagSize)
        {
            return null;
        }

        var length = sealedToken.Length - NonceSize - TagSize;
        var plaintext = new byte[length];
        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(
                sealedToken.AsSpan(0, NonceSize), sealedToken.AsSpan(NonceSize, length), sealedToken.AsSpan(NonceSize + length, TagSize), plaintext, Purpose);
        }
        catch (CryptographicException)
        {
            return null;
        }

        return Encoding.UTF8.GetString(plaintext);
    }
}

/// <summary>The shape of a bot token (<c>&lt;bot id&gt;:&lt;secret&gt;</c>), checked before it is sealed; nothing of it is ever logged.</summary>
public static partial class TelegramTokens
{
    /// <summary>A token as @BotFather gives it: the bot's id, a colon, and its secret part.</summary>
    public static bool IsWellFormed(string? token) => token is not null && Shape().IsMatch(token);

    /// <summary>The bot's id: the digits before the colon (each bot numbers its own updates).</summary>
    public static long BotIdOf(string token)
    {
        if (!IsWellFormed(token))
        {
            throw new ArgumentException("Not a bot token.", nameof(token));
        }

        return long.Parse(token.AsSpan(0, token.IndexOf(':', StringComparison.Ordinal)), System.Globalization.CultureInfo.InvariantCulture);
    }

    // \z, not $: in .NET "$" also matches before a final "\n", and a pasted token often ends with one.
    [GeneratedRegex(@"\A[0-9]{5,15}:[A-Za-z0-9_-]{30,64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Shape();
}

/// <summary>
/// identity.telegram_bot as the Api and the worker read it. <see cref="Token"/> is opened only by a host holding the key, and only for a
/// version the worker found good. Never logged: there is no ToString that shows it.
/// </summary>
public sealed class TelegramBotState
{
    /// <summary>No row read yet, or the bot is off: closed.</summary>
    public static readonly TelegramBotState Closed = new() { Enabled = false };

    public required bool Enabled { get; init; }

    public int Version { get; init; }

    /// <summary>The sealed token of <see cref="Version"/> (null when none was ever set).</summary>
    public byte[]? SealedToken { get; init; }

    public int? CheckedVersion { get; init; }

    public long? BotId { get; init; }

    public string? Username { get; init; }

    public string? CheckError { get; init; }

    /// <summary>Whether the worker found the token of the current version good (getMe answered for it).</summary>
    public bool IsChecked => CheckedVersion == Version && Username is not null && CheckError is null;

    /// <summary>Open to players: on, a token, and that token checked good. The host still needs the key to use it.</summary>
    public bool IsOpen => Enabled && SealedToken is not null && IsChecked;

    public override string ToString() => $"TelegramBot(v{Version}, enabled {Enabled}, @{Username ?? "-"})";
}

/// <summary>Reads identity.telegram_bot and writes what the worker learns of it (V490); the admin writes the rest through its own functions.</summary>
public sealed class TelegramBotStore(NpgsqlDataSource dataSource, TimeProvider time)
{
    public async Task<TelegramBotState> ReadAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT enabled, version, token_sealed, checked_version, bot_id, username, check_error FROM identity.telegram_bot WHERE only_row");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("identity.telegram_bot has no row (V490 inserts it).");
        }

        return new TelegramBotState
        {
            Enabled = reader.GetBoolean(0),
            Version = reader.GetInt32(1),
            SealedToken = reader.IsDBNull(2) ? null : reader.GetFieldValue<byte[]>(2),
            CheckedVersion = reader.IsDBNull(3) ? null : reader.GetInt32(3),
            BotId = reader.IsDBNull(4) ? null : reader.GetInt64(4),
            Username = reader.IsDBNull(5) ? null : reader.GetString(5),
            CheckError = reader.IsDBNull(6) ? null : reader.GetString(6),
        };
    }

    /// <summary>
    /// What getMe said of the token of <paramref name="version"/>: the bot, or why it is not good. Written only while that version is the
    /// current one — a check that finishes after the admin set a newer token is dropped. True when written.
    /// </summary>
    public async Task<bool> RecordCheckAsync(int version, long? botId, string? username, string? error, CancellationToken cancellationToken)
    {
        if ((username is null) == (error is null) || (username is not null && botId is null))
        {
            throw new ArgumentException("A check is either a bot (id and username) or an error.");
        }

        await using var command = dataSource.CreateCommand(
            """
            UPDATE identity.telegram_bot
               SET checked_version = $1, bot_id = $2, username = $3, check_error = $4, checked_at = $5
             WHERE only_row AND version = $1
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = version });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (object?)botId ?? DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)username ?? DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)error ?? DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = time.GetUtcNow() });
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>The poller's last word: heard from Telegram now, or its last error (a short reason, never a URL or a token).</summary>
    public async Task RecordPollAsync(string? error, CancellationToken cancellationToken)
    {
        await using var command = error is null
            ? dataSource.CreateCommand("UPDATE identity.telegram_bot SET last_poll_at = $1, poll_error = NULL WHERE only_row")
            : dataSource.CreateCommand("UPDATE identity.telegram_bot SET poll_error = $1 WHERE only_row");
        command.Parameters.Add(error is null
            ? new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = time.GetUtcNow() }
            : new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = error });
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
