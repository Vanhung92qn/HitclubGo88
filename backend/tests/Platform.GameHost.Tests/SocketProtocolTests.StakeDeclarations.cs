using Microsoft.Extensions.DependencyInjection;
using Platform.GameHost.Games.House;
using Platform.GameHost.Realtime;

namespace Platform.GameHost.Tests;

/// <summary>
/// Part B2 (docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §4.6, gates G1 and G3): the admin's game ban is asked only by a zone command that declares a
/// stake, and by a house room command that declares it stakes. A game added later that forgets it would take a banned person's bets with no
/// test turning red — so every command spending a bets or a spins budget on this host must declare one (the Live pages' bets are asked at
/// the desk instead, gate G5), and what goes on with a round already taken must not (a cash-out, a gamble, a Trên Dưới guess or stop).
/// </summary>
public sealed partial class SocketProtocolTests
{
    [Fact]
    public async Task Every_command_spending_a_bets_or_spins_budget_declares_its_stake_and_none_that_goes_on_with_a_round_does()
    {
        await using var host = new FakeHost();
        var commands = host.Services.GetRequiredService<ZoneCommands>();
        var all = Enumerable.Range(0, commands.Count).Select(i => commands[i]).ToArray();

        static bool Spends(RequestBudget? budget) =>
            budget is { Name: var name } && (name.EndsWith(" bets", StringComparison.Ordinal) || name == "slot spins") && !name.Contains("-live", StringComparison.Ordinal);

        var spending = all.Where(c => Spends(c.Budget)).ToArray();
        // It saw the host's zone commands: Tài Xỉu's bet, a slot's spin; the house rooms' are below.
        Assert.Contains(spending, c => (c.Plugin, c.Command) == ("taixiuPlugin", 1000));
        Assert.Contains(spending, c => (c.Plugin, c.Command) == ("slotMachinePlugin", 1302));
        Assert.All(spending, c => Assert.True(c.Stake is not null, $"{c.Zone}/{c.Plugin}/{c.Command} spends {c.Budget!.Name} and declares no stake"));

        // The house rooms by their games, named: a game that joins them is added here, and its bets are among houseSpending.
        var houses = host.Services.GetServices<IHouseRoomGame>().ToArray();
        Assert.Equal([2009L, 2012L], houses.Select(house => house.GameId).Order());
        var houseSpending = houses.SelectMany(house => house.Commands.Select(command => (house.GameId, Command: command))).Where(c => Spends(c.Command.Budget)).ToArray();
        Assert.Equal(houses.Select(house => house.GameId).Order(), houseSpending.Select(c => c.GameId).Distinct().Order());
        Assert.All(houseSpending, c => Assert.True(c.Command.Stakes, $"house {c.GameId}/{c.Command.Command} spends {c.Command.Budget!.Name} and declares no stake"));

        // Trên Dưới: only the start stakes; a guess and a stop go on with the session.
        var trenDuoi = all.Where(c => c.Plugin == "updownPlugin").ToArray();
        Assert.Equal(1, trenDuoi.Count(c => c.Stake is not null));
        // A gamble and its stop, Aviator's cash-outs: never refused for a ban.
        Assert.All(all.Where(c => c.Budget?.Name is "slot gambles" || (c.Budget?.Name.Contains("cash", StringComparison.OrdinalIgnoreCase) ?? false)), c => Assert.Null(c.Stake));
    }
}
