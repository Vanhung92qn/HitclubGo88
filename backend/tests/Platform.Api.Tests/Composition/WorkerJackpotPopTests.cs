extern alias worker;

using Npgsql;
using worker::Platform.Worker;

namespace Platform.Api.Tests.Composition;

/// <summary>
/// The worker's <c>jackpot-pop</c> (docs/VAN-HANH.md "Hũ") as it is composed: the game a family's asker serves is one the operator can ask a
/// pop of. Bát Môn (601) on its eight gates (docs/cong/go88/HOP-DONG-BAT-MON.md §8.4): a worker without its asker answers "no jackpot for
/// the game" for 601 while the admin's lever and the game itself still have one. No database: an asker opens a connection only when asked.
/// </summary>
public sealed class WorkerJackpotPopTests
{
    [Fact]
    public async Task The_worker_s_jackpot_pop_asks_bat_mon_for_601_on_its_eight_gates()
    {
        await using var dataSource = NpgsqlDataSource.Create("Host=unused.invalid;Database=none");
        var askers = JackpotPopCommand.Askers(dataSource);

        // The list was read, not an empty one: the families before Bát Môn are in it too.
        Assert.Contains(askers, asker => asker.Games.Contains((short)2012));
        var batMon = Assert.Single(askers, asker => asker.Games.Contains((short)601));
        Assert.Equal(8, batMon.Gates(601));
    }
}
