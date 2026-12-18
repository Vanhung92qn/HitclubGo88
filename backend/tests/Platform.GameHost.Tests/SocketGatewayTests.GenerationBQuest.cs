using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.Infrastructure.Lobby;

namespace Platform.GameHost.Tests;

/// <summary>
/// A generation-B quest's reward reaches the lobby as every ledger move does (ticket C, C3b; HOP-DONG-DANG-NHAP.md §4.8): the claim the API's
/// <c>/api/quest/reward</c> makes — the store it calls, over the same database — commits its transfer, the worker's consumer publishes it, the
/// bus carries it, and the card socket is pushed cmd 317 with the main balance the ledger holds (BS:287-299). Nothing of the quests' own.
/// </summary>
public sealed partial class SocketGatewayTests
{
    [Fact]
    public async Task A_quest_reward_paid_is_pushed_to_the_generation_b_lobby_as_cmd_317_once_committed()
    {
        await using var host = await GenerationBHostAsync();
        await host.StartBusAsync();
        var player = await host.SignUpAsync("genbquest01", "genbqshow1");
        using var card = await ConnectJwtAsync(host, player.Tokens.WsToken);
        await SendTextAsync(card, $$"""[1,"Simms","","",{"agentId":"1","accessToken":"{{player.Tokens.Signature}}","reconnect":false}]""");
        Assert.Equal("[1,true]", await ReceiveTextAsync(card));
        Assert.Equal(await UserInfoAsync(host, player.PlayerId, verified: false), await ReceiveTextAsync(card));
        Assert.Equal("""[5,{"cmd":104,"ur":0,"bcm":[],"na":0}]""", await ReceiveTextAsync(card));
        var (before, safe) = await LedgerBalancesAsync(host, player.PlayerId);
        Assert.Equal(await BalancesPushedAsync(host, player.PlayerId), await ReceiveTextAsync(card));

        // The budget filled by the operator's command, D1 done: twenty Tài Xỉu rounds counted today.
        Assert.IsType<PromoBudgetOutcome.Done>(
            await new PromoBudgetStore(host.Db.App, host.Db.Ledger, NullLogger<PromoBudgetStore>.Instance)
                .MoveAsync("fill-for-the-socket", 100_000, "worker:tester", "the tests", Ct));
        await using (var rounds = host.Db.Admin.CreateCommand(
            $"""
            INSERT INTO lobby.quest_round (player_id, reference_kind, round_id, game_id, ended_at, stake, net)
            SELECT {player.PlayerId}, {LedgerReferenceKind.GameRound}, i, 100, now(), 1000, 0 FROM generate_series(1, 20) AS i
            """))
        {
            Assert.Equal(20, await rounds.ExecuteNonQueryAsync(Ct));
        }

        await using var consumer = await host.StartLedgerConsumerAsync();
        var quests = new QuestStore(
            host.Db.App, host.Db.Ledger, new GameHistory(host.Db.App), BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId), TimeProvider.System,
            NullLogger<QuestStore>.Instance);

        Assert.Equal(new QuestClaimOutcome.Paid(20_000, before + 20_000), await quests.ClaimAsync(player.PlayerId, "D1", "daily", Ct));

        Assert.Equal((before + 20_000, safe), await LedgerBalancesAsync(host, player.PlayerId));
        Assert.Equal($$$"""[5,{"cmd":317,"As":{"vip":0,"gold":{{{before + 20_000}}},"chip":0,"safe":{{{safe}}}}}]""", await ReceiveTextAsync(card));
    }
}
