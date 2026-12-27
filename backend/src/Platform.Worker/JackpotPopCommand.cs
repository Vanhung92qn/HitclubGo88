using Npgsql;
using Platform.Infrastructure.Games.BatMon;
using Platform.Infrastructure.Games.HacHong;
using Platform.Infrastructure.Games.TamHoa;
using Platform.Infrastructure.Games.RussianRoulette;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Persistence;
using Platform.Infrastructure.Games.TaiXiu.Classic;
using Platform.Infrastructure.Games.XocDia.SevenGates;

namespace Platform.Worker;

/// <summary>
/// <c>dotnet Platform.Worker.dll jackpot-pop &lt;game id&gt; --gate &lt;eid&gt; --by &lt;name&gt; [--note &lt;text&gt;]</c>: an operator
/// asks the game's round taking bets to pop its jackpot on a gate (docs/THIET-KE-HU.md model A — LAB ONLY; docs/VAN-HANH.md
/// "Hũ"), and waits for that round's close to decide (<see cref="JackpotCommands.PopAsync"/>): popped only in a round no
/// wallet bet in, with names of the virtual table on the gate; Bầu Cua's 2012 (FourReels) pops whoever bet, its pop shared with the
/// real players (docs/THIET-KE-HU.md version 2); Bát Môn's 601 on a gate 0 to 7, the client's eid less 100
/// (docs/cong/go88/HOP-DONG-BAT-MON.md §8.4); Tam Hoa's 602 on a gate 1 to 3, the client's eid (docs/cong/go88/HOP-DONG-TAM-HOA.md
/// §8.4); Hắc Hồng's 610 on a suit's gate, 5 to 8 (docs/cong/go88/HOP-DONG-HAC-HONG.md §8.4); Xóc Đĩa 2009's "Hũ Phụng" on gate 7
/// alone, "the bowl's gate": its Phoenix room's round pops on the gate of its bowl (docs/cong/go88/HOP-DONG-XOC-DIA.md "Hũ Phụng"). One
/// JSON line; exit 0 popped, 3 no jackpot for the game, 4 could not run, 5 refused or cancelled, 6 still undecided after the wait.
/// </summary>
internal static class JackpotPopCommand
{
    public const string Name = "jackpot-pop";

    public static async Task<int> RunAsync(string[] args)
    {
        try
        {
            var configuration = new ConfigurationBuilder().AddEnvironmentVariables().Build();
            // No logging provider: stdout carries the answer alone.
            await using var services = new ServiceCollection()
                .AddLogging()
                .AddPlatformDatabase(configuration)
                .BuildServiceProvider();
            var dataSource = services.GetRequiredService<NpgsqlDataSource>();
            var askers = Askers(dataSource);
            using var timeout = new CancellationTokenSource(JackpotCommands.DecisionWait + TimeSpan.FromSeconds(30));
            return await JackpotCommands.PopAsync(
                configuration, new JackpotStore(dataSource), askers, args[1..], Console.Out, Console.Error, JackpotCommands.DecisionWait, TimeProvider.System, timeout.Token);
        }
        catch (InvalidOperationException ex)
        {
            // No connection string: not a worker's container.
            await Console.Error.WriteLineAsync($"{Name} could not run: {ex.Message}");
            return JackpotCommands.CouldNotRun;
        }
    }

    /// <summary>The families the command asks, one asker each; internal for the test that holds a game to it (WorkerJackpotPopTests).</summary>
    internal static IReadOnlyList<IJackpotRoundAsker> Askers(NpgsqlDataSource dataSource) =>
        [new BauCuaJackpotAsker(dataSource, [2012, 4012], sharingGames: [2012, 4012]), new TaiXiuClassicJackpotAsker(dataSource),
         new BatMonJackpotAsker(dataSource), new TamHoaJackpotAsker(dataSource), new HacHongJackpotAsker(dataSource),
         new RussianRouletteJackpotAsker(dataSource), new XocDiaSevenGatesJackpotAsker(dataSource)];
}
