using System.Security.Cryptography;
using System.Text;
using Games.LoDe;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.LoDe;

namespace Platform.GameHost.Games.LoDe.Classic;

/// <summary>One reading of a source's region page: what it read, or null when the page did not read (said and logged).</summary>
internal interface ILoDeSheetSources
{
    Task<SourceReading?> ReadAsync(LoDeResultSource source, Region region, CancellationToken cancellationToken);
}

/// <summary>
/// The two sources over HTTP (docs/THIET-KE-LO-DE.md §5.2): a plain GET of the region's page — at most <see cref="MostBytes"/>,
/// the whole of it within <see cref="Timeout"/>, under a User-Agent that says who reads —, read by the source's reader, and logged in
/// game.lode_sheet_fetch (the answer's status and sha256, the sheets read, the first problems), whatever came of it. A page that
/// does not read gives no reading: nothing is taken from a page that lost its shape, and nothing is retried here — the driver
/// reads again at its next time (no burst on the sources).
/// </summary>
internal sealed partial class LoDeSheetSources(
    IHttpClientFactory clients, LoDeClassicStore store, DatabaseWork database, TimeProvider time, ILogger<LoDeSheetSources> logger) : ILoDeSheetSources
{
    /// <summary>The named HttpClient (LoDeClassicHosting): its timeout and User-Agent.</summary>
    public const string ClientName = "lode-sources";

    public const string UserAgent = "lode-results/1.0 (+https://varder4.online; reads the published results twice a minute at most)";

    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    /// <summary>The most bytes of a page read: Minh Ngọc's region pages are under 200 KB.</summary>
    public const int MostBytes = 4 * 1024 * 1024;

    public static Uri PageOf(LoDeResultSource source, Region region) => (source, region) switch
    {
        (LoDeResultSource.Xskt, Region.North) => new("https://xskt.com.vn/rss-feed/mien-bac-xsmb.rss"),
        (LoDeResultSource.Xskt, Region.Central) => new("https://xskt.com.vn/rss-feed/mien-trung-xsmt.rss"),
        (LoDeResultSource.Xskt, Region.South) => new("https://xskt.com.vn/rss-feed/mien-nam-xsmn.rss"),
        (LoDeResultSource.MinhNgoc, Region.North) => new("https://www.minhngoc.net.vn/ket-qua-xo-so/mien-bac.html"),
        (LoDeResultSource.MinhNgoc, Region.Central) => new("https://www.minhngoc.net.vn/ket-qua-xo-so/mien-trung.html"),
        (LoDeResultSource.MinhNgoc, Region.South) => new("https://www.minhngoc.net.vn/ket-qua-xo-so/mien-nam.html"),
        _ => throw new ArgumentOutOfRangeException(nameof(source), (source, region), "No such page."),
    };

    public async Task<SourceReading?> ReadAsync(LoDeResultSource source, Region region, CancellationToken cancellationToken)
    {
        var status = 0;
        byte[]? hash = null;
        SourceReading? reading = null;
        string? failure = null;
        try
        {
            // The whole reading within Timeout, the page's body too: HttpClient's own stops at the headers when they are read
            // first, and a page that sent its headers and then stalled held the driver's turn — every draw's close, settlement
            // and void — for as long as its connection stayed up (review of step 5b, HIGH).
            using var budget = new CancellationTokenSource(Timeout, time);
            using var bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, budget.Token);
            using var request = new HttpRequestMessage(HttpMethod.Get, PageOf(source, region));
            using var response = await clients.CreateClient(ClientName).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, bounded.Token);
            status = (int)response.StatusCode;
            var body = await BodyOfAsync(response.Content, bounded.Token);
            hash = SHA256.HashData(body);
            if (!response.IsSuccessStatusCode)
            {
                failure = $"HTTP {status}";
            }
            else
            {
                var text = Encoding.UTF8.GetString(body);
                reading = source == LoDeResultSource.Xskt ? XsktSheetReader.Read(region, text) : MinhNgocSheetReader.Read(region, text);
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            failure = ex is OperationCanceledException ? $"no whole answer within {Timeout}" : $"{ex.GetType().Name}: {ex.Message}";
            reading = null;
        }

        var fetch = new LoDeSheetFetch((short)source, region, status, hash, reading?.Sheets.Count ?? 0, reading?.Problems ?? [], failure);
        try
        {
            await database.BoundedAsync(
                async token =>
                {
                    await store.LogFetchAsync(fetch, token);
                    return true;
                },
                cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // The log is for looking back: a reading that could not be logged is still a reading.
            Log.NotLogged(logger, source, region, DatabaseWork.Describe(ex));
        }

        if (failure is not null)
        {
            Log.Unread(logger, source, region, failure);
        }

        return reading;
    }

    private static async Task<byte[]> BodyOfAsync(HttpContent content, CancellationToken cancellationToken)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > MostBytes)
            {
                throw new InvalidDataException($"The page is over {MostBytes} bytes.");
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Lô Đề: {Source}'s page of the {Region} did not read: {Failure}; it is read again at its next time")]
        public static partial void Unread(ILogger logger, LoDeResultSource source, Region region, string failure);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Lô Đề: a reading of {Source}'s page of the {Region} could not be logged: {Reason}")]
        public static partial void NotLogged(ILogger logger, LoDeResultSource source, Region region, string reason);
    }
}
