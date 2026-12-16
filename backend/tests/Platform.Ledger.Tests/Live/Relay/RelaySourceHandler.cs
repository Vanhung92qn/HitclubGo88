using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Npgsql;
using Platform.Infrastructure.Games.Live.Relay;

namespace Platform.Ledger.Tests.Live.Relay;

/// <summary>
/// The relay's source endpoint as the Sunwin stack serves it (docs/THIET-KE-NGUON-LIVE-CHUNG.md §2.1, §10), in process over a source
/// database: <c>GET /gw/live-relay/v1/changes?after=&lt;cursor&gt;&amp;games=…</c>, a receiving server's key in <c>Authorization: Bearer</c>.
/// No key or an unknown one: 401. A cursor or a list that is none: 400. A long poll: the changes as soon as there are any (or at once for a
/// full read), read again every <paramref name="every"/> up to <paramref name="longest"/>, then the empty answer with its cursor; the
/// answer says how long it waited before the read it answers with (<c>waited_ms</c>).
/// </summary>
internal sealed class RelaySourceHandler(NpgsqlDataSource source, IReadOnlySet<string> keys, TimeSpan every, TimeSpan longest) : HttpMessageHandler
{
    public const string ChangesPath = "/gw/live-relay/v1/changes";

    // No naming policy: the contract's names are its records' [JsonPropertyName] alone.
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = null, WriteIndented = false };

    private readonly RelaySource _source = new(source);

    /// <summary>A source that answers fast: a read every 100 ms, a long poll of a second at most.</summary>
    public static RelaySourceHandler Fast(NpgsqlDataSource source, params string[] keys) =>
        new(source, keys.ToHashSet(StringComparer.Ordinal), TimeSpan.FromMilliseconds(100), TimeSpan.FromSeconds(1));

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Method != HttpMethod.Get || request.RequestUri?.AbsolutePath != ChangesPath)
        {
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        if (request.Headers.Authorization is not { Scheme: "Bearer", Parameter: { } key } || !keys.Contains(key))
        {
            return new HttpResponseMessage(HttpStatusCode.Unauthorized);
        }

        var query = Query(request.RequestUri.Query);
        RelayCursor? after = null;
        if (query.TryGetValue("after", out var asked) && (asked.Count > 1 || (after = RelayCursor.TryRead(asked[0])) is null))
        {
            return new HttpResponseMessage(HttpStatusCode.BadRequest);
        }

        HashSet<int>? games = null;
        if (query.TryGetValue(LiveRelayGames.QueryName, out var named))
        {
            games = [];
            foreach (var item in named.Count == 1 ? named[0].Split(',') : [])
            {
                if (!int.TryParse(item, NumberStyles.None, CultureInfo.InvariantCulture, out var game))
                {
                    return new HttpResponseMessage(HttpStatusCode.BadRequest);
                }

                games.Add(game);
            }

            if (games.Count == 0)
            {
                return new HttpResponseMessage(HttpStatusCode.BadRequest);
            }
        }

        var started = Stopwatch.StartNew();
        LiveRelayChanges changes;
        TimeSpan waited;
        while (true)
        {
            waited = started.Elapsed;
            changes = await _source.ReadAsync(after, games, cancellationToken);
            if (changes.Full || changes.Count > 0 || started.Elapsed + every > longest)
            {
                break;
            }

            await Task.Delay(every, cancellationToken);
        }

        changes = changes with { WaitedMs = (long)waited.TotalMilliseconds };
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(changes, Json), Encoding.UTF8, "application/json"),
        };
    }

    /// <summary>A query's values by name, unescaped.</summary>
    private static Dictionary<string, List<string>> Query(string query)
    {
        var values = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var item in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var equals = item.IndexOf('=', StringComparison.Ordinal);
            var name = Uri.UnescapeDataString(equals < 0 ? item : item[..equals]);
            var value = equals < 0 ? "" : Uri.UnescapeDataString(item[(equals + 1)..]);
            if (!values.TryGetValue(name, out var list))
            {
                values[name] = list = [];
            }

            list.Add(value);
        }

        return values;
    }
}
