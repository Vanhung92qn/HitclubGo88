using System.Text.Json;
using System.Text.Json.Serialization;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games.Live.C5;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Persistence;

namespace Platform.GameHost.Games.Live.C5;

/// <summary>One name and winnings of the day on a C5 page's win ranking: a real player's, or a lane's virtual racer's.</summary>
/// <param name="PlayerId">A real player's id — the generation-B rows name it (<c>uid</c>, C5GenerationBRanking) —; a racer has none.</param>
public sealed record C5Racer(string DisplayName, long Amount, long? PlayerId = null);

/// <summary>
/// A lane's virtual racers for its C5 page's win ranking (live-core-7; the owner, 13/11: "the C5 ranking like 305/306"): the names and
/// winnings of the business day the page shows beside the real winners, display only — no account, no coin. Registered in the lane's
/// <c>LiveGameCatalog</c> line, at most one a game; the core merges them with the real winners, orders and cuts (<see cref="C5Ranking"/>).
/// </summary>
public interface IC5VirtualRacers
{
    /// <summary>The game the racers are for.</summary>
    short GameId { get; }

    /// <summary>
    /// The racers of <paramref name="businessDay"/> (Asia/Ho_Chi_Minh) as they stand at <paramref name="now"/>: pure, quick, no I/O but the
    /// lane's memory. Any order, any number; a racer with no name or no winnings is left out.
    /// </summary>
    IReadOnlyList<C5Racer> RacersOf(DateOnly businessDay, DateTimeOffset now);
}

/// <summary>
/// The C5 pages' win ranking (live-core-7), <c>GET /api100/gameapi/public/ranking?gameId=&lt;gid&gt;</c> — the game host's, Caddy routes this
/// one path here from the Api's <c>/api100/*</c>: the lanes' racers live in this host. The day's real winners of the game
/// (<see cref="ILiveBetDesk.ReadTopWinnersAsync"/>: what came back less what was staked, test accounts left out) merged with the lane's
/// racers, most first, the first <see cref="Rows"/>, in the one body every C5 family reads: <c>{"status":0,"code":0,"data":[{displayName,
/// total}]}</c> — Bầu Cua and both Xóc Đĩa check <c>status</c>, Rồng Hổ and Tài Xỉu JP <c>code</c> (C5_RHLViewController.ts:281-291),
/// Sicbo and Baccarat neither; Rồng Hổ and Tài Xỉu JP have ten rows and throw on an eleventh (C5_RHLRankView.ts:116-122, 170-171), Sicbo and
/// Baccarat ten fixed rows. Not a C5 table's game, or none given: the empty list. Anonymous, as before (the page's token is not asked for).
/// </summary>
internal static partial class C5Ranking
{
    /// <summary>The rows every family can draw: ten.</summary>
    public const int Rows = 10;

    private const int MostNameLength = 100;

    private static readonly HashSet<int> Tables = [.. C5GameOptions.All.Select(game => game.GameId)];

    /// <summary>
    /// The ranking a page shows: <paramref name="real"/> and <paramref name="racers"/> together, a name with no letters or winnings not above
    /// zero or past what a client can count left out, a name cut to 100 characters, most first (equal winnings by name), the first
    /// <paramref name="rows"/>.
    /// </summary>
    public static IReadOnlyList<C5Racer> Merge(IReadOnlyList<LiveWinner> real, IReadOnlyList<C5Racer> racers, int rows = Rows) =>
    [
        .. real.Select(winner => new C5Racer(winner.DisplayName, winner.Amount, winner.PlayerId))
            .Concat(racers)
            .Where(racer => racer is not null && !string.IsNullOrWhiteSpace(racer.DisplayName) && racer.Amount is > 0 and <= MoneyLimits.MaxAbsoluteAmount)
            .Select(racer => racer.DisplayName.Length > MostNameLength ? racer with { DisplayName = racer.DisplayName[..MostNameLength] } : racer)
            .OrderByDescending(racer => racer.Amount)
            .ThenBy(racer => racer.DisplayName, StringComparer.Ordinal)
            .Take(rows),
    ];

    public static async Task ServeAsync(HttpContext http)
    {
        var services = http.RequestServices;
        http.Response.Headers.CacheControl = "no-store";
        if (!short.TryParse(http.Request.Query["gameId"], out var gameId) || !Tables.Contains(gameId))
        {
            await WriteAsync(http, []).ConfigureAwait(false);
            return;
        }

        IReadOnlyList<LiveWinner> real;
        try
        {
            real = await services.GetRequiredService<ILiveBetDesk>().ReadTopWinnersAsync(gameId, Rows, http.RequestAborted).ConfigureAwait(false);
        }
        catch (Exception ex) when (DatabaseErrors.IsTransient(ex))
        {
            // Not a list made up: the page shows nothing, or its own "connection" toast, and asks again on its next click.
            http.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return;
        }

        var now = services.GetRequiredService<TimeProvider>().GetUtcNow();
        await WriteAsync(http, Merge(real, RacersOf(services, gameId, services.GetRequiredService<BusinessCalendar>().BusinessDayOf(now), now)))
            .ConfigureAwait(false);
    }

    /// <summary>
    /// The lane's racers of <paramref name="businessDay"/> as they stand at <paramref name="now"/>, or none: a lane's racers that throw leave the
    /// real winners alone (display only). A day gone by stands whole (the lanes' day share is 1 past its end).
    /// </summary>
    internal static IReadOnlyList<C5Racer> RacersOf(IServiceProvider services, short gameId, DateOnly businessDay, DateTimeOffset now)
    {
        if (services.GetServices<IC5VirtualRacers>().FirstOrDefault(racers => racers.GameId == gameId) is not { } lane)
        {
            return [];
        }

        try
        {
            return lane.RacersOf(businessDay, now) ?? [];
        }
#pragma warning disable CA1031 // Display only: a lane's racers that cannot be read are not shown; the real winners are.
        catch (Exception unread) when (unread is not OperationCanceledException)
#pragma warning restore CA1031
        {
            Log.RacersUnread(services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(C5Ranking)), gameId, unread);
            return [];
        }
    }

    private static Task WriteAsync(HttpContext http, IReadOnlyList<C5Racer> rows)
    {
        http.Response.ContentType = "application/json; charset=utf-8";
        return http.Response.WriteAsync(
            JsonSerializer.Serialize(new RankingReply(0, 0, [.. rows.Select(row => new RankingRow(row.DisplayName, row.Amount))])), http.RequestAborted);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "C5 ranking: game {GameId}'s virtual racers could not be read; the real winners alone are shown")]
        public static partial void RacersUnread(ILogger logger, short gameId, Exception exception);
    }

    private sealed record RankingReply(
        [property: JsonPropertyName("status")] int Status,
        [property: JsonPropertyName("code")] int Code,
        [property: JsonPropertyName("data")] IReadOnlyList<RankingRow> Data);

    private sealed record RankingRow(
        [property: JsonPropertyName("displayName")] string DisplayName,
        [property: JsonPropertyName("total")] long Total);
}
