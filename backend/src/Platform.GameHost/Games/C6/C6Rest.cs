using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Platform.Core.Identity;
using Platform.GameHost.Realtime;

namespace Platform.GameHost.Games.C6;

/// <summary>
/// The C6 REST door (docs/cong/go88/HOP-DONG-AZTEC.md §2): four paths, one game answering each, told apart by the
/// <c>x-game-id</c> the client sends on every call (<see cref="IC6Game.ServiceId"/>). It owns the token check, the shape of
/// an answer and the shape of a refusal; what is in the answer is the game's.
/// </summary>
/// <remarks>
/// 🔴 Every failure that is not a refusal of ours — a database that could not answer, and a bug just the same — is told as
/// <see cref="C6Wire.NetworkBusy"/>, which is the ONE code the client sends the call again for, with the same
/// <c>spin_id</c> (AC:311, :430). That is deliberate and is the rule of CLAUDE.md §3.2.10: a call whose outcome we do not
/// know must be resolved by saying it again under the same key, never by calling it failed. The key makes the second call
/// safe; calling it "failed" would lose a spin the player paid for.
/// </remarks>
internal static partial class C6Rest
{
    /// <summary>The most rounds one page of the history may ask for; the client asks for ten (GM:432).</summary>
    private const int MostTicketsAPage = 50;

    /// <summary>The most bytes of a posted body read: a spin's is under a hundred.</summary>
    private const int JsonBodyLimit = 512;

    public static IServiceCollection AddC6Rest(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.AddSingleton(provider => new C6RestServices(
            provider.GetRequiredService<IC6Dialect>(),
            provider.GetRequiredService<DatabaseWork>(),
            Games(provider.GetServices<IC6Game>()),
            provider.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(C6Rest).FullName!)));
    }

    public static WebApplication MapC6Rest(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var rest = app.Services.GetRequiredService<C6RestServices>();
        // The answers are built outside the route handlers: the ASP0016 analyzer reads a Task<object> returned by a lambda
        // nested in a handler as the handler's own (as Cc30Rest and LobbyEndpoints).
        app.MapGet(C6Wire.GameInfoPath, (HttpContext http) => GameInfoAsync(http, rest));
        app.MapPost(C6Wire.SpinPath, (HttpContext http) => SpinAsync(http, rest));
        app.MapGet(C6Wire.TicketsPath, (HttpContext http) => TicketsAsync(http, rest));
        app.MapGet(C6Wire.TicketPath, (HttpContext http, string ticket) => TicketAsync(http, rest, ticket));
        return app;
    }

    /// <summary>The games by service id; two with one id are a configuration error, refused at start.</summary>
    internal static IReadOnlyDictionary<string, IC6Game> Games(IEnumerable<IC6Game> games)
    {
        var all = games.ToList();
        var twice = all.GroupBy(game => game.ServiceId, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1);
        return twice is null
            ? all.ToDictionary(game => game.ServiceId, StringComparer.Ordinal)
            : throw new InvalidOperationException($"Two C6 games serve service {twice.Key}.");
    }

    private static Task GameInfoAsync(HttpContext http, C6RestServices rest) =>
        AnsweredAsync(http, rest, (game, player, cancellationToken) => game.GameInfoAsync(player, cancellationToken));

    private static Task SpinAsync(HttpContext http, C6RestServices rest) =>
        AnsweredAsync(http, rest, async (game, player, cancellationToken) =>
        {
            var body = await JsonBodyAsync(http.Request, cancellationToken).ConfigureAwait(false)
                ?? throw C6RefusedException.Protocol("the spin carried no body");
            var spinId = body["spin_id"]?.GetValue<string>();
            if (string.IsNullOrEmpty(spinId) || spinId.Length > 64)
            {
                throw C6RefusedException.Protocol("the spin carried no usable spin_id");
            }

            return await game.SpinAsync(
                player,
                new C6SpinAsk(spinId, Whole(body["bet_type"]), Whole(body["feature_buy"]), Whole(body["bet_amount"])),
                cancellationToken).ConfigureAwait(false);
        });

    private static Task TicketsAsync(HttpContext http, C6RestServices rest) =>
        AnsweredAsync(http, rest, (game, player, cancellationToken) => game.TicketsAsync(
            player,
            Parameter(http.Request, "page", 1, 1, 1_000),
            Parameter(http.Request, "limit", 10, 1, MostTicketsAPage),
            cancellationToken));

    private static Task TicketAsync(HttpContext http, C6RestServices rest, string ticket) =>
        AnsweredAsync(http, rest, (game, player, cancellationToken) => game.TicketAsync(player, ticket, cancellationToken));

    /// <summary>
    /// The token checked, the game found, the answer built and wrapped — or a refusal with a code the client knows. The
    /// token is read on the database door like the answer, inside the same try.
    /// </summary>
    private static async Task AnsweredAsync(
        HttpContext http,
        C6RestServices rest,
        Func<IC6Game, Session, CancellationToken, Task<object>> answer)
    {
        object body;
        int status;
        try
        {
            var game = GameOf(http.Request, rest) ?? throw C6RefusedException.Forbidden();
            var token = http.Request.Headers[C6Wire.TokenHeader].ToString();
            var player = (token.Length == 0
                    ? null
                    : await rest.Database.BoundedAsync(ct => rest.Dialect.AuthenticateAsync(token, ct), http.RequestAborted)
                        .ConfigureAwait(false))
                ?? throw C6RefusedException.Unauthorized();
            body = new C6Reply<object>(await answer(game, player, http.RequestAborted).ConfigureAwait(false));
            status = StatusCodes.Status200OK;
        }
        catch (C6RefusedException refused)
        {
            body = new C6ErrorReply(new C6ErrorBody(refused.Code, refused.Message));
            status = refused.Status;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !http.RequestAborted.IsCancellationRequested)
        {
            if (DatabaseWork.IsTransient(ex))
            {
                Log.CallUnavailable(rest.Logger, http.Request.Path.ToString(), DatabaseWork.Describe(ex));
            }
            else
            {
                Log.CallFailed(rest.Logger, ex, http.Request.Path.ToString());
            }

            // 🔴 Say it again with the same key; see the remarks on the class.
            var busy = C6RefusedException.Busy();
            body = new C6ErrorReply(new C6ErrorBody(busy.Code, busy.Message));
            status = busy.Status;
        }

        await WriteAsync(http, status, body).ConfigureAwait(false);
    }

    /// <summary>
    /// The game the call names: <c>x-game-id</c>, which the client sets on every request (AC:539), and for the one call that
    /// also carries it in the query (<c>game-info?game_id=</c>, GM:178) the two must agree. Null for a game this portal's
    /// door does not serve, or one no game of the host answers.
    /// </summary>
    private static IC6Game? GameOf(HttpRequest request, C6RestServices rest)
    {
        var named = request.Headers[C6Wire.GameHeader].ToString();
        var asked = request.Query["game_id"].ToString();
        if (named.Length == 0)
        {
            named = asked;
        }
        else if (asked.Length > 0 && !string.Equals(asked, named, StringComparison.Ordinal))
        {
            return null;
        }

        return rest.Games.TryGetValue(named, out var game) && rest.Dialect.Serves(game.GameId) ? game : null;
    }

    private static async Task WriteAsync(HttpContext http, int status, object body)
    {
        var response = http.Response;
        response.StatusCode = status;
        response.Headers.CacheControl = "no-store";
        response.ContentType = "application/json; charset=utf-8";
        await JsonSerializer.SerializeAsync(response.Body, body, body.GetType(), C6Wire.Json, http.RequestAborted)
            .ConfigureAwait(false);
    }

    /// <summary>A whole number of a JSON body; 0 for anything else. The client sends numbers, never strings.</summary>
    private static int Whole(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<long>(out var number) && number is >= int.MinValue and <= int.MaxValue
            ? (int)number
            : 0;

    /// <summary>A whole-number query parameter within [<paramref name="min"/>, <paramref name="max"/>].</summary>
    private static int Parameter(HttpRequest request, string name, int fallback, int min, int max) =>
        int.TryParse(request.Query[name].ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? Math.Clamp(value, min, max)
            : fallback;

    /// <summary>A small JSON body, read whole; null for anything longer than <see cref="JsonBodyLimit"/> or not JSON.</summary>
    private static async Task<JsonObject?> JsonBodyAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        var buffer = new byte[JsonBodyLimit];
        var read = 0;
        while (read < buffer.Length
            && await request.Body.ReadAsync(buffer.AsMemory(read), cancellationToken).ConfigureAwait(false) is var count and > 0)
        {
            read += count;
        }

        if (read >= buffer.Length)
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(buffer.AsSpan(0, read)) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "A C6 call ({Path}) could not be answered: {Reason}")]
        public static partial void CallUnavailable(ILogger logger, string path, string reason);

        [LoggerMessage(Level = LogLevel.Error, Message = "A C6 call ({Path}) could not be answered")]
        public static partial void CallFailed(ILogger logger, Exception exception, string path);
    }
}

/// <summary>What the C6 calls are answered from: the portal's door, the host's database door and the games it serves.</summary>
internal sealed record C6RestServices(
    IC6Dialect Dialect,
    DatabaseWork Database,
    IReadOnlyDictionary<string, IC6Game> Games,
    ILogger Logger);
