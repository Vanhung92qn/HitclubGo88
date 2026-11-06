using System.Diagnostics;
using System.Globalization;
using System.Text;
using Platform.Infrastructure.Games.BanCa;
using Platform.Ledger.Tests.BanCa;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Performance;

/// <summary>
/// B1 (docs/THIET-KE-BAN-CA.md §6.4): what one Bắn Cá batch costs on the real <see cref="BanCaSessionStore"/> when 1, 4 or
/// 16 seated players each write one every 100, 150 or 250 ms — every batch a ledger transaction against the one
/// house_capital row, as in play. The rule written before any number: at 4 players and 150 ms, p99 at most 30 ms. NOT a
/// CI check: its numbers mean something only on the machine they were taken on.
/// </summary>
/// <remarks>
/// <para>Open loop: each player's batches are SCHEDULED at its period, and a batch's latency runs from its scheduled
/// instant to its result — a batch that waited for its player's previous one, or for a lock, shows it. Each batch fires
/// one bullet of 100 and hits the bullet of the batch before (a new fish each time): every other hit catches a fish of
/// 2, so batches pay as well as charge.</para>
/// <para>Knobs: <c>BANCA_BENCH=1</c> enables it; <c>BANCA_BENCH_SECONDS</c> (10) per point; <c>BANCA_BENCH_OUT</c> a file
/// the table of results is also written to.</para>
/// </remarks>
[Collection(typeof(LoadTestGroup))]
public sealed class BanCaBatchBenchmarkTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Batches_of_seated_players_against_the_house_row()
    {
        if (Environment.GetEnvironmentVariable("BANCA_BENCH") != "1")
        {
            Assert.Skip("Measurement B1 of docs/THIET-KE-BAN-CA.md §6.4, not a CI check: runs only with BANCA_BENCH=1.");
        }

        var duration = TimeSpan.FromSeconds(EnvironmentSetting.ReadInt("BANCA_BENCH_SECONDS", 10, minimum: 1));
        var report = new StringBuilder();
        void Say(string line)
        {
            report.AppendLine(line);
            TestContext.Current.TestOutputHelper?.WriteLine(line);
            if (Environment.GetEnvironmentVariable("BANCA_BENCH_OUT") is { Length: > 0 } path)
            {
                File.WriteAllText(path, report.ToString());
            }
        }

        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BanCaWorld.CreateAsync(db, Ct);
        Say(string.Create(CultureInfo.InvariantCulture, $"B1, {duration.TotalSeconds:0} s a point, {Environment.ProcessorCount} logical processors"));
        Say("players | period ms | batches | batches/s | p50 ms | p95 ms | p99 ms | max ms | refused");

        var failures = 0L;
        foreach (var players in new[] { 1, 4, 16 })
        {
            foreach (var period in new[] { 100, 150, 250 })
            {
                var seats = new List<(BanCaOpened Session, BanCaDeskRow Desk)>();
                BanCaDeskRow? desk = null;
                for (var i = 0; i < players; i++)
                {
                    if (i % 4 == 0)
                    {
                        desk = await world.DeskAsync(Ct);
                    }

                    var (_, session) = await world.OpenAsync(1_000_000_000, desk!.Id, (short)(i % 4), Ct);
                    seats.Add((session, desk));
                }

                var start = Stopwatch.GetTimestamp();
                var runs = await Task.WhenAll(seats.Select(seat => Task.Run(() => PlayAsync(world.Store, seat.Session, seat.Desk, period, start, duration), Ct)));
                var latencies = runs.SelectMany(run => run.Latencies).Order().ToArray();
                var refused = runs.Sum(run => run.Refused);
                failures += refused;
                Say(string.Create(
                    CultureInfo.InvariantCulture,
                    $"{players,7} | {period,9} | {latencies.Length,7} | {latencies.Length / duration.TotalSeconds,9:0.0} | {At(latencies, 0.50),6:0.0} | {At(latencies, 0.95),6:0.0} | {At(latencies, 0.99),6:0.0} | {latencies[^1],6:0.0} | {refused}"));

                foreach (var (session, _) in seats)
                {
                    await world.Store.CloseAsync(session.SessionId, Ct);
                }
            }
        }

        Assert.Equal(0, failures);
        var invariants = await LedgerInvariants.CheckAsync(db, Ct);
        Assert.Empty(invariants.Violations);
    }

    private static async Task<(List<double> Latencies, long Refused)> PlayAsync(
        BanCaSessionStore store, BanCaOpened session, BanCaDeskRow desk, int period, long start, TimeSpan duration)
    {
        var latencies = new List<double>();
        long refused = 0;
        long? previous = null;
        for (var seq = 1; ; seq++)
        {
            var scheduled = TimeSpan.FromMilliseconds((seq - 1) * (double)period);
            if (scheduled >= duration)
            {
                break;
            }

            var wait = scheduled - Stopwatch.GetElapsedTime(start);
            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait, Ct);
            }

            BanCaHit[] hits = previous is { } bullet ? [new(bullet, (session.SessionId * 1_000_000) + seq, 0, seq % 2 == 0 ? 2 : 0)] : [];
            var write = await store.WriteAsync(new BanCaBatch(session.SessionId, desk.Id, seq, [new(seq, 100)], hits, []), Ct);
            latencies.Add((Stopwatch.GetElapsedTime(start) - scheduled).TotalMilliseconds);
            refused += write.Written is null ? 1 : 0;
            previous = seq;
        }

        return (latencies, refused);
    }

    private static double At(double[] sorted, double quantile) => sorted[Math.Min(sorted.Length - 1, (int)Math.Ceiling(quantile * sorted.Length) - 1)];
}
