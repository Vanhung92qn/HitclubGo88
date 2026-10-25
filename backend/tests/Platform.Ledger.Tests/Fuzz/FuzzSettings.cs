using System.Security.Cryptography;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Fuzz;

/// <summary>
/// Size of a fuzz run. Defaults fit the CI budget; environment variables run it longer or replay a seed:
/// <c>LEDGER_FUZZ_SECONDS</c>, <c>LEDGER_FUZZ_SEED</c>, <c>LEDGER_FUZZ_ACCOUNTS</c>, <c>LEDGER_FUZZ_WORKERS</c>
/// (the plan's P1 run is 600 s, 1000 accounts, 64 workers).
/// </summary>
internal sealed record FuzzSettings(TimeSpan Duration, int Seed, int Accounts, int Workers)
{
    public static FuzzSettings FromEnvironment() => new(
        TimeSpan.FromSeconds(EnvironmentSetting.ReadInt("LEDGER_FUZZ_SECONDS", 30, minimum: 1)),
        EnvironmentSetting.ReadInt("LEDGER_FUZZ_SEED", RandomNumberGenerator.GetInt32(int.MaxValue), minimum: 0),
        EnvironmentSetting.ReadInt("LEDGER_FUZZ_ACCOUNTS", 200, minimum: 20),
        EnvironmentSetting.ReadInt("LEDGER_FUZZ_WORKERS", 32, minimum: 1));

    public override string ToString() =>
        $"seed={Seed} (replay with LEDGER_FUZZ_SEED={Seed}), {Duration.TotalSeconds:0} s, {Accounts} accounts, {Workers} workers";
}
