using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Games.Aviator.SunPhung;

namespace Games.Aviator.Tests;

/// <summary>
/// Sun Phụng (Sunwin's Aviator, gid 506) pinned to what its rules did before the family could hold a second variant. Everything
/// a round of it computes is written down and hashed: the curve at every millisecond and the first millisecond of every rate;
/// thousands of skies, ordinary and popping, with every moment, the lane and the feathers at points of the flight and the crash
/// frame; the floor and the crash of every popping sky; crash points over seeded draws at several edges; the fate of seeded
/// open bets at the crash, with and without the jackpot; payouts, the levers' bounds and the reading of automatic rates. The
/// golden file holds those hashes as the rules of commit b029e592 wrote them: a change that changes anything a Sun Phụng round
/// does is red here, whatever the other tests say.
/// <para>
/// The file is written only by hand, from rules known to be right: set <c>AVIATOR_WRITE_SUN_PHUNG_GOLDEN=1</c> and run this test
/// once. Rewriting it to make the test green defeats it.
/// </para>
/// </summary>
public sealed class SunPhungGoldenTests
{
    private const string GoldenName = "sun-phung-golden.txt";

    private const string WriteVariable = "AVIATOR_WRITE_SUN_PHUNG_GOLDEN";

    private const int SkiesOfEachKind = 2_000;

    private const int SkiesALine = 100;

    private const int CrashDraws = 200_000;

    private const int CrashDrawsALine = 20_000;

    private const int Rounds = 4_000;

    private const int RoundsALine = 500;

    // The owner's edge and three others, so that a default edge slipping in anywhere shows.
    private static readonly int[] Edges = [CrashPoint.DefaultEdgeBp, 0, 150, 9_999];

    [Fact]
    public void Every_computation_of_the_Sun_Phung_rules_does_what_it_did_before()
    {
        var lines = new List<string>();
        var tally = new Tally();
        Curve(lines);
        Skies(lines, tally);
        CrashPoints(lines, tally);
        Crashes(lines, tally);
        Small(lines);

        // The data pinned is of every kind there is to pin. (The run of b029e592: 2,000 popping skies all with a fifth feather,
        // crash points at the cap and at 1.00, bets won automatically, lost, and won at the crash by the jackpot.)
        Assert.True(
            tally.PoppingSkiesWithFive == SkiesOfEachKind && tally.OrdinarySkiesWithFive == 0 && tally.AtCap >= 100 && tally.AtLeast >= 1_000
            && tally.AutoWon >= 1_000 && tally.Lost >= 1_000 && tally.WonByJackpot >= 1_000,
            tally.ToString());

        var path = GoldenPath();
        if (Environment.GetEnvironmentVariable(WriteVariable) == "1")
        {
            File.WriteAllText(path, string.Join('\n', lines) + "\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            return;
        }

        var golden = File.ReadAllLines(path);
        Assert.Equal(lines.Count, golden.Length);
        for (var i = 0; i < lines.Count; i++)
        {
            Assert.True(golden[i] == lines[i], $"Line {i + 1} of {GoldenName}: the rules of b029e592 wrote '{golden[i]}', these write '{lines[i]}'.");
        }
    }

    // The curve at every millisecond (and one either side), the first millisecond of every rate, its length and its speed.
    private static void Curve(List<string> lines)
    {
        var atMs = new StringBuilder();
        for (var ms = -1L; ms <= SunPhungRules.Curve.FullFlightMs + 1; ms++)
        {
            atMs.Append(CultureInfo.InvariantCulture, $"{SunPhungRules.Curve.AtMs(ms)}\n");
        }

        var msOf = new StringBuilder();
        for (var rate = RateCurve.Least; rate <= SunPhungRules.Curve.Cap; rate++)
        {
            msOf.Append(CultureInfo.InvariantCulture, $"{SunPhungRules.Curve.MsOf(rate)}\n");
        }

        lines.Add($"curve full-flight {SunPhungRules.Curve.FullFlightMs.ToString(CultureInfo.InvariantCulture)} speed {SunPhungRules.Curve.Speed.ToString("R", CultureInfo.InvariantCulture)} least {RateCurve.Least} most {SunPhungRules.Curve.Cap}");
        lines.Add($"curve at-ms {Hash(atMs.ToString())}");
        lines.Add($"curve ms-of {Hash(msOf.ToString())}");
    }

    // Ordinary and popping skies of seeded seeds: every moment, the lane and the feathers at points of the flight, the fifth
    // feather, the crash frame at a few times; for a popping sky its crash floor and its crash over a few draws.
    private static void Skies(List<string> lines, Tally tally)
    {
        foreach (var jackpot in new[] { false, true })
        {
            var random = new Random(jackpot ? 5062 : 5061);
            var record = new StringBuilder();
            for (var sky = 0; sky < SkiesOfEachKind; sky++)
            {
                var seed = random.NextInt64(long.MinValue, long.MaxValue);
                var script = SunPhungFlightScript.Of(seed, jackpot);
                record.Append(CultureInfo.InvariantCulture, $"seed {seed}\n");
                foreach (var e in script.Events)
                {
                    record.Append(CultureInfo.InvariantCulture, $"{e.Ms} {e.Lane} {e.EventLane} {(int)e.Kind} {e.Shift}\n");
                }

                foreach (var ms in new long[] { 0, 999, 5_000, 17_500, 40_000, SunPhungRules.Curve.FullFlightMs })
                {
                    var crash = script.CrashAt(ms);
                    record.Append(CultureInfo.InvariantCulture, $"at {ms} lane {script.LaneAt(ms)} feathers {script.FeathersBy(ms)} crash {crash.Lane} {(int)crash.Kind}\n");
                }

                record.Append(CultureInfo.InvariantCulture, $"fifth {script.FifthFeatherMs?.ToString(CultureInfo.InvariantCulture) ?? "none"}\n");
                if (script.FifthFeatherMs is not null)
                {
                    tally.PoppingSkiesWithFive += jackpot ? 1 : 0;
                    tally.OrdinarySkiesWithFive += jackpot ? 0 : 1;
                }

                if (jackpot)
                {
                    record.Append(CultureInfo.InvariantCulture, $"floor {SunPhungJackpotFlight.CrashFloor(script)} crash");
                    foreach (var drawn in new[] { RateCurve.Least, 150, 500, 2_000, SunPhungRules.Curve.Cap })
                    {
                        record.Append(CultureInfo.InvariantCulture, $" {SunPhungJackpotFlight.Crash(drawn, script)}");
                    }

                    record.Append('\n');
                }

                if ((sky + 1) % SkiesALine == 0)
                {
                    lines.Add($"sky {(jackpot ? "popping" : "ordinary")} {sky + 1 - SkiesALine}-{sky} {Hash(record.ToString())}");
                    record.Clear();
                }
            }
        }
    }

    // Crash points of seeded draws over the whole range, the two ends, and Draw over a seeded source, at each edge.
    private static void CrashPoints(List<string> lines, Tally tally)
    {
        foreach (var edge in Edges)
        {
            var random = new Random(506 + edge);
            var record = new StringBuilder();
            record.Append(CultureInfo.InvariantCulture, $"ends {CrashPoint.FromDraw(0, edge, Caps.SunPhung)} {CrashPoint.FromDraw(CrashPoint.Draws - 1, edge, Caps.SunPhung)}\n");
            for (var i = 0; i < CrashDraws; i++)
            {
                var rate = CrashPoint.FromDraw(random.NextInt64(CrashPoint.Draws), edge, Caps.SunPhung);
                tally.AtCap += rate == SunPhungRules.Curve.Cap ? 1 : 0;
                tally.AtLeast += rate == RateCurve.Least ? 1 : 0;
                record.Append(CultureInfo.InvariantCulture, $"{rate}\n");
                if ((i + 1) % CrashDrawsALine == 0)
                {
                    lines.Add($"crash-point edge {edge} {i + 1 - CrashDrawsALine}-{i} {Hash(record.ToString())}");
                    record.Clear();
                }
            }

            var source = new Seeded(5060 + edge);
            for (var i = 0; i < 1_000; i++)
            {
                record.Append(CultureInfo.InvariantCulture, $"{CrashPoint.Draw(source, edge, Caps.SunPhung)}\n");
            }

            lines.Add($"crash-point draw edge {edge} {Hash(record.ToString())}");
        }
    }

    // The fate of seeded open bets at a seeded crash, as an ordinary round and as one that popped the jackpot.
    private static void Crashes(List<string> lines, Tally tally)
    {
        foreach (var jackpot in new[] { false, true })
        {
            var random = new Random(jackpot ? 5064 : 5063);
            var record = new StringBuilder();
            for (var round = 0; round < Rounds; round++)
            {
                var crashRate = CrashPoint.FromDraw(random.NextInt64(CrashPoint.Draws), CrashPoint.DefaultEdgeBp, Caps.SunPhung);
                var open = new List<OpenBet>();
                for (var bet = random.Next(9); bet > 0; bet--)
                {
                    var stake = random.Next(4) == 0 ? BetAdmission.MostStake : random.NextInt64(BetAdmission.LeastStake, BetAdmission.MostStake);
                    // Half the automatic rates low, where the bird reaches them often.
                    int? autoRate = random.Next(3) == 0 ? null : random.Next(BetAdmission.LeastAutoRate, random.Next(2) == 0 ? 301 : BetAdmission.MostAutoRate + 1);
                    open.Add(new OpenBet(random.NextInt64(1, long.MaxValue), random.NextInt64(1, long.MaxValue), stake, autoRate));
                }

                var outcome = RoundRules.Crash(open, crashRate, SunPhungRules.Version, jackpot);
                record.Append(CultureInfo.InvariantCulture, $"crash {crashRate} escrow {outcome.Escrow} returned {outcome.Returned} house {outcome.HouseNet}\n");
                foreach (var settled in outcome.Bets)
                {
                    record.Append(CultureInfo.InvariantCulture, $"{settled.BetId} {settled.PlayerId} {settled.Stake} {settled.Rate?.ToString(CultureInfo.InvariantCulture) ?? "-"} {settled.Returned} {settled.Jackpot}\n");
                    tally.AutoWon += settled.Rate is not null && !settled.Jackpot ? 1 : 0;
                    tally.Lost += settled.Rate is null ? 1 : 0;
                    tally.WonByJackpot += settled.Jackpot ? 1 : 0;
                }

                if ((round + 1) % RoundsALine == 0)
                {
                    lines.Add($"crash {(jackpot ? "popping" : "ordinary")} {round + 1 - RoundsALine}-{round} {Hash(record.ToString())}");
                    record.Clear();
                }
            }
        }
    }

    // Payouts, the levers' bounds, the reading of automatic rates off the wire.
    private static void Small(List<string> lines)
    {
        var record = new StringBuilder();
        foreach (var stake in new long[] { 1, 999, BetAdmission.LeastStake, 12_345, BetAdmission.MostStake })
        {
            foreach (var rate in new[] { RateCurve.Least, 101, 199, 250, 1_000, 9_999, SunPhungRules.Curve.Cap })
            {
                record.Append(CultureInfo.InvariantCulture, $"won {stake} {rate} {Payout.Won(stake, rate, SunPhungRules.Version)}\n");
            }
        }

        foreach (var rate in new[] { RateCurve.Least - 1, RateCurve.Least, 101, SunPhungRules.Curve.Cap, SunPhungRules.Curve.Cap + 1 })
        {
            record.Append(CultureInfo.InvariantCulture, $"crash-rate {rate} {CrashLevers.IsCrashRate(rate, SunPhungRules.Version)}\n");
        }

        foreach (var wire in new[] { 0, 1.01, 2.35, 99.99, 100, 100.01, 2.355, -1, double.NaN })
        {
            var read = BetAdmission.TryReadAutoRate(wire, Caps.SunPhung, out var rate);
            record.Append(CultureInfo.InvariantCulture, $"auto-rate {wire.ToString("R", CultureInfo.InvariantCulture)} {read} {rate?.ToString(CultureInfo.InvariantCulture) ?? "-"}\n");
        }

        lines.Add($"small {Hash(record.ToString())}");
    }

    private static string Hash(string record) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(record)))[..16].ToLowerInvariant();

    private static string GoldenPath([CallerFilePath] string here = "") => Path.Combine(Path.GetDirectoryName(here)!, "TestData", GoldenName);

    /// <summary>What the data pinned held: the floors above are asked of it.</summary>
    private sealed class Tally
    {
        public int PoppingSkiesWithFive { get; set; }

        public int OrdinarySkiesWithFive { get; set; }

        public int AtCap { get; set; }

        public int AtLeast { get; set; }

        public int AutoWon { get; set; }

        public int Lost { get; set; }

        public int WonByJackpot { get; set; }

        public override string ToString() =>
            $"popping skies with five {PoppingSkiesWithFive}, ordinary with five {OrdinarySkiesWithFive}, at the cap {AtCap}, at 1.00 {AtLeast}, "
            + $"won automatically {AutoWon}, lost {Lost}, won by the jackpot {WonByJackpot}";
    }
}
