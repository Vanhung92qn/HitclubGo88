using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Platform.Core.Identity;

namespace Platform.Infrastructure.Identity;

/// <summary>Why a call to the Bot API did not give what was asked — the only thing about it that is ever logged or shown.</summary>
public enum TelegramFailure
{
    /// <summary>401: the token is not (or no longer) a bot's.</summary>
    Unauthorized,

    /// <summary>409: another getUpdates is running for this bot, or a webhook is set.</summary>
    Conflict,

    /// <summary>403: the user blocked the bot (or never started it).</summary>
    Forbidden,

    /// <summary>400 "chat not found": the bot cannot write to that chat.</summary>
    ChatNotFound,

    /// <summary>429: too many messages; <see cref="TelegramCallException.RetryAfter"/> says how long to wait.</summary>
    RateLimited,

    /// <summary>Another 400.</summary>
    BadRequest,

    /// <summary>No answer: connection refused, DNS, TLS, or no reply within the call's limit. Telegram may or may not have acted.</summary>
    Unreachable,

    /// <summary>5xx, or an answer that is not the Bot API's JSON. Telegram may or may not have acted.</summary>
    ServerError,
}

/// <summary>
/// A failed Bot API call. Carries only what failed, the HTTP status and the method — never the URL (the token is in its path), never
/// Telegram's description (it may quote what was sent), never an inner exception (whose message may carry the URL).
/// </summary>
public sealed class TelegramCallException(string method, TelegramFailure failure, int? status = null, TimeSpan? retryAfter = null)
    : Exception($"Telegram {method}: {failure}" + (status is { } code ? $" (HTTP {code})" : string.Empty))
{
    public string Method { get; } = method;

    public TelegramFailure Failure { get; } = failure;

    public int? Status { get; } = status;

    public TimeSpan? RetryAfter { get; } = retryAfter;

    /// <summary>Whether Telegram may have carried out the call anyway (a message may have been delivered).</summary>
    public bool MayHaveActed => Failure is TelegramFailure.Unreachable or TelegramFailure.ServerError;
}

/// <summary>The bot as getMe describes it.</summary>
public sealed record TelegramMe(
    [property: JsonPropertyName("id")] long Id,
    [property: JsonPropertyName("is_bot")] bool IsBot,
    [property: JsonPropertyName("username")] string? Username);

public sealed record TelegramUser(
    [property: JsonPropertyName("id")] long Id,
    [property: JsonPropertyName("is_bot")] bool IsBot);

public sealed record TelegramChat(
    [property: JsonPropertyName("id")] long Id,
    [property: JsonPropertyName("type")] string Type);

/// <summary>A shared contact: <see cref="UserId"/> is the Telegram user whose number it is, when Telegram knows it.</summary>
public sealed record TelegramContact(
    [property: JsonPropertyName("phone_number")] string PhoneNumber,
    [property: JsonPropertyName("user_id")] long? UserId);

public sealed record TelegramMessage(
    [property: JsonPropertyName("message_id")] long MessageId,
    [property: JsonPropertyName("from")] TelegramUser? From,
    [property: JsonPropertyName("chat")] TelegramChat Chat,
    [property: JsonPropertyName("text")] string? Text,
    [property: JsonPropertyName("contact")] TelegramContact? Contact);

public sealed record TelegramUpdate(
    [property: JsonPropertyName("update_id")] long UpdateId,
    [property: JsonPropertyName("message")] TelegramMessage? Message);

/// <summary>
/// The few Bot API methods the players' bot (docs/THIET-KE-XAC-MINH-SDT.md §4, §6.1) and the operations bot (docs/THIET-KE-VONG-DOI-DU-LIEU.md
/// §17) use, JSON over the named HttpClient
/// <see cref="ClientName"/>, which is registered with no logger at all: the token sits in the URL's path (<c>/bot&lt;token&gt;/…</c>), and
/// HttpClient's own log lines print the URL. A failure is a <see cref="TelegramCallException"/> that carries no URL, no token, no text.
/// </summary>
/// <param name="callLimit">The limit of a call that is not a long poll (<see cref="CallLimit"/> unless a test shortens it).</param>
public sealed partial class TelegramBotApi(IHttpClientFactory clients, ILogger<TelegramBotApi> logger, TimeSpan? callLimit = null)
{
    public const string ClientName = "telegram-player";

    /// <summary>A call that is not a long poll answers within this, or is <see cref="TelegramFailure.Unreachable"/>.</summary>
    public static readonly TimeSpan CallLimit = TimeSpan.FromSeconds(10);

    /// <summary>A long poll is given this much beyond its own timeout before it counts as unreachable.</summary>
    public static readonly TimeSpan LongPollMargin = TimeSpan.FromSeconds(15);

    private static readonly string[] OnlyMessages = ["message"];

    private readonly TimeSpan _callLimit = callLimit ?? CallLimit;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public Task<TelegramMe> GetMeAsync(string token, CancellationToken cancellationToken) =>
        CallAsync<TelegramMe>(token, "getMe", new { }, _callLimit, cancellationToken);

    /// <summary>
    /// The updates from <paramref name="offset"/> on (calling with it confirms every update before it), waiting up to
    /// <paramref name="timeoutSeconds"/> for one: only messages are asked for.
    /// </summary>
    public async Task<IReadOnlyList<TelegramUpdate>> GetUpdatesAsync(
        string token, long offset, int timeoutSeconds, CancellationToken cancellationToken) =>
        await CallAsync<List<TelegramUpdate>>(
            token,
            "getUpdates",
            new { offset, timeout = timeoutSeconds, allowed_updates = OnlyMessages },
            TimeSpan.FromSeconds(timeoutSeconds) + LongPollMargin,
            cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// A message in Telegram HTML (<see cref="PhoneBotWords.ParseMode"/>: every text here is one of <see cref="PhoneBotWords"/>, whose
    /// inserts are escaped; HTML Telegram cannot parse is a 400, a <see cref="TelegramFailure"/> like any other). Links get no preview (the
    /// welcome names the game's domain). With <paramref name="shareButton"/>, the chat's keyboard is one button that shares the user's own
    /// number (request_contact).
    /// </summary>
    public Task SendMessageAsync(string token, long chatId, string text, string? shareButton, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(text);
        var noPreview = new { is_disabled = true };
        object body = shareButton is null
            ? new { chat_id = chatId, text, parse_mode = PhoneBotWords.ParseMode, link_preview_options = noPreview }
            : new
            {
                chat_id = chatId,
                text,
                parse_mode = PhoneBotWords.ParseMode,
                link_preview_options = noPreview,
                reply_markup = new
                {
                    keyboard = new[] { new[] { new { text = shareButton, request_contact = true } } },
                    resize_keyboard = true,
                },
            };
        return CallAsync<JsonElement>(token, "sendMessage", body, _callLimit, cancellationToken);
    }

    /// <summary>
    /// A message in plain text — no parse mode, so nothing in it is read as markup (the operations bot's alerts quote words of failures
    /// it does not control). <paramref name="silent"/>: delivered without a sound (Telegram's disable_notification). Links get no preview.
    /// </summary>
    public Task SendPlainAsync(string token, long chatId, string text, bool silent, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(text);
        return CallAsync<JsonElement>(
            token,
            "sendMessage",
            new { chat_id = chatId, text, disable_notification = silent, link_preview_options = new { is_disabled = true } },
            _callLimit,
            cancellationToken);
    }

    /// <summary>Removes a webhook someone may have set, which would make every getUpdates a 409; pending updates are kept.</summary>
    public Task DeleteWebhookAsync(string token, CancellationToken cancellationToken) =>
        CallAsync<JsonElement>(token, "deleteWebhook", new { drop_pending_updates = false }, _callLimit, cancellationToken);

    private async Task<T> CallAsync<T>(string token, string method, object body, TimeSpan limit, CancellationToken cancellationToken)
    {
        if (!TelegramTokens.IsWellFormed(token))
        {
            // Never a request with something else in the path; and the value is not repeated.
            throw new ArgumentException("Not a bot token.", nameof(token));
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(limit);
        try
        {
            using var client = clients.CreateClient(ClientName);
            // "./": without it, "bot123456789:AA…" reads as a URI whose scheme is "bot123456789" — an absolute URI, not a path.
            using var response = await client
                .PostAsJsonAsync(new Uri($"./bot{token}/{method}", UriKind.Relative), body, Json, timeout.Token)
                .ConfigureAwait(false);
            var reply = await ReadReplyAsync<T>(response, timeout.Token).ConfigureAwait(false)
                ?? throw Failed(method, TelegramFailure.ServerError, (int)response.StatusCode);
            if (reply.Ok && reply.Result is { } result)
            {
                return result;
            }

            throw Failed(method, Classify(response.StatusCode, reply), (int)response.StatusCode, reply.Parameters?.RetryAfter);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw Failed(method, TelegramFailure.Unreachable);
        }
        catch (HttpRequestException)
        {
            // The exception's message may name the URL: it is dropped, only the kind of failure is kept.
            throw Failed(method, TelegramFailure.Unreachable);
        }
    }

    /// <summary>The Bot API's reply, or null when the body is not its JSON (a proxy's page, a cut answer).</summary>
    private static async Task<Reply<T>?> ReadReplyAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content.ReadFromJsonAsync<Reply<T>>(Json, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            return null;
        }
    }

    private static TelegramFailure Classify<T>(HttpStatusCode status, Reply<T> reply) => (int)status switch
    {
        401 => TelegramFailure.Unauthorized,
        403 => TelegramFailure.Forbidden,
        409 => TelegramFailure.Conflict,
        429 => TelegramFailure.RateLimited,
        400 when reply.Description?.Contains("chat not found", StringComparison.OrdinalIgnoreCase) == true => TelegramFailure.ChatNotFound,
        400 => TelegramFailure.BadRequest,
        _ => TelegramFailure.ServerError,
    };

    private TelegramCallException Failed(string method, TelegramFailure failure, int? status = null, int? retryAfterSeconds = null)
    {
        Log.CallFailed(logger, method, failure, status);
        return new TelegramCallException(method, failure, status, retryAfterSeconds is { } seconds ? TimeSpan.FromSeconds(seconds) : null);
    }

    private sealed record Reply<T>(
        [property: JsonPropertyName("ok")] bool Ok,
        [property: JsonPropertyName("result")] T? Result,
        [property: JsonPropertyName("description")] string? Description,
        [property: JsonPropertyName("parameters")] ReplyParameters? Parameters);

    private sealed record ReplyParameters([property: JsonPropertyName("retry_after")] int? RetryAfter);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Telegram {Method} failed: {Failure} (HTTP {Status})")]
        public static partial void CallFailed(ILogger logger, string method, TelegramFailure failure, int? status);
    }
}
