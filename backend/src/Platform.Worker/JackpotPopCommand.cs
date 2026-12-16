using Npgsql;
using Platform.Infrastructure.Games.Aviator;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.Keno;
using Platform.Infrastructure.Games.RongHo;
using Platform.Infrastructure.Games.Roulette;
using Platform.Infrastructure.Games.SunRong;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Games.Qilin;
using Platform.Infrastructure.Games.XocDia;
using Platform.Infrastructure.Persistence;
using Platform.Infrastructure.Games.TaiXiu.Classic;

namespace Platform.Worker;

/// <summary>
/// <c>dotnet Platform.Worker.dll jackpot-pop &lt;game id&gt; --gate &lt;eid&gt; --by &lt;name&gt; [--note &lt;text&gt;]</c>: an operator
/// asks the game's round taking bets to pop its jackpot on a gate (docs/THIET-KE-HU.md model A — LAB ONLY; docs/VAN-HANH.md
/// "Hũ"), and waits for that round's close to decide (<see cref="JackpotCommands.PopAsync"/>): popped only in a round no
/// wallet bet in, with names of the virtual table on the gate. The families ask: Bầu Cua for 16, 12 and 2012 (Lộc Thú only of a
/// round drawn with its reels; FourReels, 2012, whoever bet: its pop is shared with the real players, docs/THIET-KE-HU.md
/// version 2), Xóc Đĩa for 14 (Tứ Linh's Hoàng Kim Long, gates 0 to 5). One JSON line; exit 0 popped, 3 no jackpot for the game, 4 could not run, 5 refused or
/// cancelled, 6 still undecided after the wait.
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
            IReadOnlyList<IJackpotRoundAsker> askers = [new BauCuaJackpotAsker(dataSource, [16, 12, 2012], [16, 2012], [2012]), new XocDiaJackpotAsker(dataSource), new RongHoJackpotAsker(dataSource), new RouletteJackpotAsker(dataSource), new AviatorJackpotAsker(dataSource, game: 506), new KenoJackpotAsker(dataSource), new SunRongJackpotAsker(dataSource), new QilinJackpotAsker(dataSource), new TaiXiuClassicJackpotAsker(dataSource)];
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
}
