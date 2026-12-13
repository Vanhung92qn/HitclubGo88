using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Identity;
using Platform.GameHost.Realtime;

namespace Platform.GameHost.Tests;

/// <summary>
/// Pha 3, step 1B (docs/cong/go88/THIET-KE-SOCKET-MINI.md §3.1): a host of a generation-B portal serves the mini slots its client
/// plays, Mini Poker 199 and Kim Cương 202, the second run as the AnyTwo machine 2202. The admin bans 2202, the canonical id; the
/// client spins and reads 202: the ban gate reads the first and tells its refusal under the second, in the frame KCC:316-324 reads.
/// </summary>
public sealed partial class SocketProtocolTests
{
    [Fact]
    public async Task A_generation_b_spin_of_kim_cuong_202_is_refused_for_a_ban_of_2202_under_the_gid_its_client_reads()
    {
        await using var host = new FakeHost(portal: "hitclub");
        var restrictions = host.Services.GetRequiredService<PlayerRestrictions>();
        host.Restrictions.Ban(42, 2202);
        await restrictions.ReadAsync(Ct);

        using var mini = await host.ConnectJwtAsync(MiniPath, "ws_fake");
        await SendTextRawAsync(mini, """[1,"MiniGame","","",{"agentId":"1","accessToken":"sg_fake","reconnect":false}]""");
        Assert.Equal("""[1,true]""", (await ReceiveTextAsync(mini)).ToJsonString());

        // SRH:57-66: Kim Cương's spin, its every line as KCC:345 resends it.
        await SendTextRawAsync(mini, """[6,"MiniGame","slotMachinePlugin",{"cmd":1302,"aid":1,"b":100,"gid":202,"ls":[0,1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19]}]""");
        Assert.Equal($$"""[5,{"cmd":1302,"gid":202,"mgs":"{{IdentityMessages.GameBanned}}"}]""", (await ReceiveTextAsync(mini)).ToJsonString(Unescaped));
    }

    /// <summary>
    /// Gate G1 on the generation-B wire (as <see cref="Every_command_spending_a_bets_or_spins_budget_declares_its_stake_and_none_that_goes_on_with_a_round_does"/>
    /// on Sunwin's): what its host serves that spends a spins budget declares its stake.
    /// </summary>
    [Fact]
    public async Task Every_command_a_generation_b_host_serves_that_spends_a_spins_budget_declares_its_stake()
    {
        await using var host = new FakeHost(portal: "hitclub");
        var commands = host.Services.GetRequiredService<ZoneCommands>();
        var all = Enumerable.Range(0, commands.Count).Select(i => commands[i]).ToArray();

        var spending = all.Where(c => c.Budget is { Name: var name } && (name.EndsWith(" bets", StringComparison.Ordinal) || name == "slot spins")).ToArray();
        // It saw the host's commands: a slot's spin.
        Assert.Contains(spending, c => (c.Zone, c.Plugin, c.Command) == ("MiniGame", "slotMachinePlugin", 1302));
        Assert.All(spending, c => Assert.True(c.Stake is not null, $"{c.Zone}/{c.Plugin}/{c.Command} spends {c.Budget!.Name} and declares no stake"));
    }
}
