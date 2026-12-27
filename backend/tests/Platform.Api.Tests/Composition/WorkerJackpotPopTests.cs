extern alias worker;

using Npgsql;
using worker::Platform.Worker;

namespace Platform.Api.Tests.Composition;

/// <summary>
/// The worker's <c>jackpot-pop</c> (docs/VAN-HANH.md "Hũ") as it is composed: the game a family's asker serves is one the operator can ask a
/// pop of. Bát Môn (601) on its eight gates (docs/cong/go88/HOP-DONG-BAT-MON.md §8.4), Tam Hoa (602) on its three (HOP-DONG-TAM-HOA.md
/// §8.4), Hắc Hồng (610) on a suit's four (HOP-DONG-HAC-HONG.md §8.4), Xóc Đĩa 2009 on gate 7, "the bowl's gate" (HOP-DONG-XOC-DIA.md
/// "Hũ Phụng"): a worker without its asker answers "no jackpot for the game" while the admin's lever and the game itself still have one.
/// No database: an asker opens a connection only when asked.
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

    [Fact]
    public async Task The_worker_s_jackpot_pop_asks_tam_hoa_for_602_on_its_three_gates()
    {
        await using var dataSource = NpgsqlDataSource.Create("Host=unused.invalid;Database=none");
        var askers = JackpotPopCommand.Askers(dataSource);

        // The list was read, not an empty one: the families before Tam Hoa are in it too.
        Assert.Contains(askers, asker => asker.Games.Contains((short)601));
        var tamHoa = Assert.Single(askers, asker => asker.Games.Contains((short)602));
        // Gates 0..3 pass the command's range; 0 is no gate, refused by the asker with its reason.
        Assert.Equal(4, tamHoa.Gates(602));
    }

    [Fact]
    public async Task The_worker_s_jackpot_pop_asks_hac_hong_for_610_on_a_suit_s_gate_alone()
    {
        await using var dataSource = NpgsqlDataSource.Create("Host=unused.invalid;Database=none");
        var askers = JackpotPopCommand.Askers(dataSource);

        var hacHong = Assert.Single(askers, asker => asker.Games.Contains((short)610));
        // Gate 0 is red, 5..8 the suits: any other is refused by the asker with its reason, before it opens a connection.
        Assert.Equal(9, hacHong.Gates(610));
        var refused = await hacHong.AskAsync(610, 0, "worker", null, TestContext.Current.CancellationToken);
        Assert.Null(refused.Pop);
        Assert.Contains("5 bích", refused.Refusal, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_worker_s_jackpot_pop_asks_xoc_dia_for_2009_on_the_bowl_s_gate_alone()
    {
        await using var dataSource = NpgsqlDataSource.Create("Host=unused.invalid;Database=none");
        var askers = JackpotPopCommand.Askers(dataSource);

        // The list was read, not an empty one: the families before Xóc Đĩa 2009 are in it too.
        Assert.Contains(askers, asker => asker.Games.Contains((short)602));
        var phoenix = Assert.Single(askers, asker => asker.Games.Contains((short)2009));
        // Gates 0..7 pass the command's range; any but 7 is refused by the asker with its reason, before it opens a connection.
        Assert.Equal(8, phoenix.Gates(2009));
        var refused = await phoenix.AskAsync(2009, 3, "worker", null, TestContext.Current.CancellationToken);
        Assert.Null(refused.Pop);
        Assert.Contains("cửa 7", refused.Refusal, StringComparison.Ordinal);
    }
}
