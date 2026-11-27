using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Platform.Infrastructure.Maintenance;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Operations;

namespace Platform.Admin.Tests;

/// <summary>
/// Hệ thống › Máy chủ over HTTP, through the real admin host and database (docs/THIET-KE-VONG-DOI-DU-LIEU.md §15): the page reads
/// report.host_sample (V515) as backoffice_app — the newest sample whole, the charts of an hour, a day or a week as buckets of the samples'
/// averages, and what ServerVerdict warns of. The samples are written as the worker writes them, through the runtime role's function; every
/// age is told by the database's clock.
/// </summary>
public sealed class ServerEndpointTests(PostgresFixture fixture)
{
    private const string Page = "/api/admin/server";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_page_needs_a_session_and_a_range_it_knows()
    {
        await using var admin = new AdminOverDatabase(await fixture.CreateDatabaseAsync(), new FakeTimeProvider(DateTimeOffset.UtcNow));
        using (var client = admin.CreateClient(new() { BaseAddress = new Uri("https://localhost") }))
        using (var answer = await client.GetAsync(Page, Ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, answer.StatusCode);
        }

        using var signedIn = await admin.SignedInAsync(Ct);
        using var wrong = await signedIn.GetAsync(Page + "?range=year", Ct);
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
    }

    [Fact]
    public async Task No_sample_yet_is_red()
    {
        await using var admin = new AdminOverDatabase(await fixture.CreateDatabaseAsync(), new FakeTimeProvider(DateTimeOffset.UtcNow));
        using var client = await admin.SignedInAsync(Ct);
        using var view = await ReadAsync(client, "");
        var root = view.RootElement;
        Assert.Equal(JsonValueKind.Null, root.GetProperty("latest").ValueKind);
        Assert.Empty(root.GetProperty("series").EnumerateArray());
        var alert = Assert.Single(root.GetProperty("alerts").EnumerateArray());
        Assert.Equal(("urgent", ServerVerdict.NoSampleKind), (alert.GetProperty("level").GetString(), alert.GetProperty("kind").GetString()));
    }

    [Fact]
    public async Task An_hour_of_samples_is_calm_and_says_the_newest_whole()
    {
        var db = await fixture.CreateDatabaseAsync();
        var now = await ClockAsync(db);
        var store = new HostSampleStore(db.App);
        // An hour of minutes, the CPU climbing a little each minute, the newest a minute old.
        for (var i = 60; i >= 1; i--)
        {
            Assert.True(await store.RecordAsync(ProductionSample.Read(now.AddMinutes(-i)) with { CpuMilli = 3000 + (60 - i) * 10 }, Ct));
        }

        await using var admin = new AdminOverDatabase(db, new FakeTimeProvider(DateTimeOffset.UtcNow));
        using var client = await admin.SignedInAsync(Ct);
        using var view = await ReadAsync(client, "?range=hour");
        var root = view.RootElement;
        Assert.Equal("hour", root.GetProperty("range").GetString());
        Assert.Empty(root.GetProperty("alerts").EnumerateArray());
        var latest = root.GetProperty("latest");
        Assert.Equal(now.AddMinutes(-1), latest.GetProperty("takenAt").GetDateTimeOffset());
        Assert.Equal((3590, 16768798720L), (latest.GetProperty("cpuMilli").GetInt32(), latest.GetProperty("memoryBytes").GetInt64()));
        Assert.Equal("eth0", latest.GetProperty("network").GetProperty("interface").GetString());
        Assert.Equal(15, latest.GetProperty("containers").GetArrayLength());
        var postgres = latest.GetProperty("top")[1];
        Assert.Equal(("postgres", "platform-postgres-1", 31), (postgres.GetProperty("name").GetString(), postgres.GetProperty("container").GetString(),
            postgres.GetProperty("count").GetInt32()));
        Assert.Empty(root.GetProperty("unmeasured").EnumerateArray());
        // The last ten minutes: the samples of minutes -9 … -1 (minute -10 sits at the window's very edge).
        Assert.InRange(root.GetProperty("recentSamples").GetInt32(), 9, 10);
        Assert.InRange(root.GetProperty("recentCpuMilli").GetInt32(), 3540, 3550);
        var series = root.GetProperty("series").EnumerateArray().ToList();
        Assert.InRange(series.Count, 59, 60);
        Assert.Equal(3590, series[^1].GetProperty("cpuMilli").GetInt32());
        Assert.Equal(16768798720L - 9886326784L, series[^1].GetProperty("memoryUsedBytes").GetInt64());
        Assert.Equal(85.0, root.GetProperty("thresholds").GetProperty("cpuWarningPercent").GetDouble());
    }

    [Fact]
    public async Task A_day_is_drawn_in_five_minute_buckets_of_averages_and_most()
    {
        var db = await fixture.CreateDatabaseAsync();
        var now = await ClockAsync(db);
        var store = new HostSampleStore(db.App);
        // Ten samples a minute apart, two buckets of five at most: averages, with the most CPU of each beside.
        var start = new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, now.Minute - now.Minute % 5, 0, TimeSpan.Zero).AddMinutes(-10);
        for (var i = 0; i < 10; i++)
        {
            Assert.True(await store.RecordAsync(ProductionSample.Read(start.AddMinutes(i).AddSeconds(7)) with { CpuMilli = 1000 * (i % 5) }, Ct));
        }

        await using var admin = new AdminOverDatabase(db, new FakeTimeProvider(DateTimeOffset.UtcNow));
        using var client = await admin.SignedInAsync(Ct);
        using var view = await ReadAsync(client, "?range=day");
        var series = view.RootElement.GetProperty("series").EnumerateArray().ToList();
        Assert.Equal(2, series.Count);
        foreach (var point in series)
        {
            Assert.Equal((2000, 4000), (point.GetProperty("cpuMilli").GetInt32(), point.GetProperty("cpuMostMilli").GetInt32()));
        }

        Assert.Equal(start, series[0].GetProperty("at").GetDateTimeOffset());
        Assert.Equal(start.AddMinutes(5), series[1].GetProperty("at").GetDateTimeOffset());
    }

    [Fact]
    public async Task A_stale_sample_and_a_restarting_container_turn_the_page_red()
    {
        var db = await fixture.CreateDatabaseAsync();
        var now = await ClockAsync(db);
        var sample = ProductionSample.Read(now.AddMinutes(-7));
        var restarting = sample with { Containers = [.. sample.Containers!.Select(c => c.Name == "platform-worker-1" ? c with { State = "restarting" } : c)] };
        Assert.True(await new HostSampleStore(db.App).RecordAsync(restarting, Ct));

        await using var admin = new AdminOverDatabase(db, new FakeTimeProvider(DateTimeOffset.UtcNow));
        using var client = await admin.SignedInAsync(Ct);
        using var view = await ReadAsync(client, "?range=week");
        var kinds = view.RootElement.GetProperty("alerts").EnumerateArray().Select(a => (a.GetProperty("level").GetString(), a.GetProperty("kind").GetString())).ToList();
        Assert.Equal([("urgent", ServerVerdict.SampleStaleKind), ("urgent", ServerVerdict.ContainerRestartingKind)], kinds);
    }

    [Fact]
    public async Task A_sample_ahead_of_the_clock_is_left_out_and_said()
    {
        // The machine's clock set back after a sample was taken: that sample stands four minutes ahead of the database's clock. Taken as the
        // newest, it would keep the page fresh while the sampler might have stopped; it is left out, and said.
        var db = await fixture.CreateDatabaseAsync();
        var now = await ClockAsync(db);
        var store = new HostSampleStore(db.App);
        Assert.True(await store.RecordAsync(ProductionSample.Read(now.AddMinutes(-2)) with { CpuMilli = 1000 }, Ct));
        Assert.True(await store.RecordAsync(ProductionSample.Read(now.AddMinutes(4)) with { CpuMilli = 7000 }, Ct));

        await using var admin = new AdminOverDatabase(db, new FakeTimeProvider(DateTimeOffset.UtcNow));
        using var client = await admin.SignedInAsync(Ct);
        using var view = await ReadAsync(client, "?range=hour");
        var root = view.RootElement;
        Assert.Equal(now.AddMinutes(-2), root.GetProperty("latest").GetProperty("takenAt").GetDateTimeOffset());
        Assert.Equal([1000], root.GetProperty("series").EnumerateArray().Select(p => p.GetProperty("cpuMilli").GetInt32()));
        var alert = Assert.Single(root.GetProperty("alerts").EnumerateArray());
        Assert.Equal(("warning", ServerVerdict.ClockAheadKind), (alert.GetProperty("level").GetString(), alert.GetProperty("kind").GetString()));
        Assert.InRange(alert.GetProperty("amount").GetDouble(), 3.5, 4.0);
    }

    private static async Task<JsonDocument> ReadAsync(HttpClient client, string query)
    {
        using var answer = await client.GetAsync(Page + query, Ct);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        return JsonDocument.Parse(await answer.Content.ReadAsStringAsync(Ct));
    }

    private static async Task<DateTimeOffset> ClockAsync(TestDatabase db)
    {
        await using var command = db.Admin.CreateCommand("SELECT clock_timestamp()");
        await using var reader = await command.ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct));
        return DateTimeOffset.FromUnixTimeMilliseconds(reader.GetFieldValue<DateTimeOffset>(0).ToUnixTimeMilliseconds());
    }
}
