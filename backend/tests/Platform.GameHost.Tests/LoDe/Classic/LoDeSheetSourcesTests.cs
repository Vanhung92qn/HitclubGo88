using System.Net;
using Games.LoDe;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.GameHost.Games.LoDe.Classic;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.LoDe;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.GameHost.Tests.LoDe.Classic;

/// <summary>
/// The two sources over HTTP (LoDeSheetSources) against pages a test serves, with real PostgreSQL for the readings' log: what a
/// page that will not answer whole costs the driver — its reading, never the turn.
/// </summary>
public sealed class LoDeSheetSourcesTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_page_that_sends_its_headers_then_stalls_is_given_up_within_the_timeout_and_its_reading_logged()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        using var metrics = new RealtimeMetrics(TestMeterFactory.Shared);
        using var gate = new DatabaseGate(metrics, TimeProvider.System);
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var pages = new StallingPages();
        var sources = new LoDeSheetSources(
            pages, new LoDeClassicStore(db.App), new DatabaseWork(db.Ledger, TimeProvider.System, gate), clock, NullLogger<LoDeSheetSources>.Instance);

        var reading = sources.ReadAsync(LoDeResultSource.Xskt, Region.South, Ct);
        await pages.BodyAsked.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        Assert.False(reading.IsCompleted);

        // HttpClient's own timeout stopped at the headers: only the reading's own budget ends it (review of step 5b, HIGH).
        clock.Advance(LoDeSheetSources.Timeout + TimeSpan.FromSeconds(1));

        Assert.Null(await reading.WaitAsync(TimeSpan.FromSeconds(10), Ct));
        Assert.Equal(
            "1 3 200 0 no whole answer within 00:00:20",
            await db.ScalarAsync<string>("SELECT concat_ws(' ', source, region, http_status, sheets, failure) FROM game.lode_sheet_fetch"));
    }

    /// <summary>Every page answers 200 at once, then sends nothing of its body.</summary>
    private sealed class StallingPages : IHttpClientFactory
    {
        public TaskCompletionSource BodyAsked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public HttpClient CreateClient(string name) => new(new Handler(this)) { Timeout = LoDeSheetSources.Timeout };

        private sealed class Handler(StallingPages pages) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new StallingBody(pages)) });
        }

        private sealed class StallingBody(StallingPages pages) : Stream
        {
            public override bool CanRead => true;

            public override bool CanSeek => false;

            public override bool CanWrite => false;

            public override long Length => throw new NotSupportedException();

            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            {
                pages.BodyAsked.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                return 0;
            }

            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
                ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            public override void Flush()
            {
            }

            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

            public override void SetLength(long value) => throw new NotSupportedException();

            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }
    }
}
