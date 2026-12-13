using System.Text.Json.Nodes;
using Games.Slots.MiniPoker;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Slots;
using Platform.Infrastructure.Games.Slots;

namespace Platform.GameHost.Tests;

/// <summary>
/// Pha 3, step 3 (docs/cong/go88/THIET-KE-SOCKET-MINI.md §3.2; HOP-DONG-MINI-SLOT.md §6) on the real database, the worker's consumer of
/// the ledger's outbox running: a generation-B client's mini slot spin is pushed to its card socket as cmd 317 once COMMITTED — the
/// balances read from the ledger after it, also for a spin whose command never learned its fate. A refused spin writes nothing and is
/// pushed nothing: the client heals itself by replaying the last 317 when the reels stop (MPC:321-324, 388-399; KCC:322-324, 111-129),
/// the LogIn's own among them. Sunwin's lobby is pushed no spin (LedgerBalancePublisher; BalancePushPolicy).
/// </summary>
public sealed partial class SocketGatewayTests
{
    [Fact]
    public async Task A_generation_b_spin_is_pushed_as_cmd_317_once_committed_and_a_refused_one_is_pushed_nothing()
    {
        await using var host = await GenerationBHostAsync(settings: LeversOn);
        await host.StartBusAsync();
        await OpenGenerationBSlotsAsync(host);
        var player = await host.SignUpAsync("genbpush01", "genbpushshow1");
        using var card = await ConnectJwtAsync(host, player.Tokens.WsToken);
        await SendTextAsync(card, $$"""[1,"Simms","","",{"agentId":"1","accessToken":"{{player.Tokens.Signature}}","reconnect":false}]""");
        Assert.Equal("[1,true]", await ReceiveTextAsync(card));
        Assert.Equal(await UserInfoAsync(host, player.PlayerId, verified: false), await ReceiveTextAsync(card));
        Assert.Equal("""[5,{"cmd":104,"ur":0,"bcm":[],"na":0}]""", await ReceiveTextAsync(card));
        Assert.Equal(await BalancesPushedAsync(host, player.PlayerId), await ReceiveTextAsync(card));
        using var mini = await GenerationBMiniAsync(host, player);
        await using var consumer = await host.StartLedgerConsumerAsync();

        // A spin: answered on the minigame socket, its balance pushed on the card socket — the ledger's row after its COMMIT.
        await SlotOrderAsync(host, player.PlayerId, MiniPokerMachine.Gid, Queens);
        await Task.Delay(SlotCommands.Spins.Interval, Ct);
        await SendTextAsync(mini, """[6,"MiniGame","slotMachinePlugin",{"cmd":1302,"aid":1,"b":100,"gid":199,"ls":[0]}]""");
        Assert.Equal(250, JsonNode.Parse(await ReceiveTextAsync(mini))![1]!["mX"]!.GetValue<long>());
        Assert.Equal((Grant + 150, 0L), await LedgerBalancesAsync(host, player.PlayerId));
        Assert.Equal(await BalancesPushedAsync(host, player.PlayerId), await ReceiveTextAsync(card));

        // A refused spin: its words on the minigame socket, nothing written, and no 317 — the next one the card socket reads is the
        // transfer's that follows.
        await Task.Delay(SlotCommands.Spins.Interval, Ct);
        await SendTextAsync(mini, """[6,"MiniGame","slotMachinePlugin",{"cmd":1302,"aid":1,"b":150,"gid":199,"ls":[0]}]""");
        Assert.Equal($$"""[5,{"cmd":1302,"gid":199,"mgs":"{{SlotMessages.InvalidBet}}"}]""", Unescape(await ReceiveTextAsync(mini)));
        Assert.Equal((Grant + 150, 0L), await LedgerBalancesAsync(host, player.PlayerId));
        await TransferToSafeAsync(host, player.PlayerId, "transfer:genbpush01:to-safe");
        Assert.Equal((Grant + 150 - 1_000, 1_000L), await LedgerBalancesAsync(host, player.PlayerId));
        Assert.Equal(await BalancesPushedAsync(host, player.PlayerId), await ReceiveTextAsync(card));

        // A spin whose command never learned its fate (an outcome not known): committed by the store alone, it is pushed all the same —
        // the push follows the COMMIT, not the command's answer.
        var store = host.Services.GetRequiredService<SlotSpinStore>();
        var loginId = await host.Db.ScalarAsync<long>($"SELECT id FROM identity.login WHERE player_id = {player.PlayerId} ORDER BY id DESC LIMIT 1");
        var order = new SlotSpinOrder(await store.NextSpinIdAsync(Ct), Guid.NewGuid(), MiniPokerMachine.Gid, player.PlayerId, loginId, 100, [0]);
        Assert.NotNull((await store.SpinAsync(order, Ct)).Taken);
        Assert.Equal(await BalancesPushedAsync(host, player.PlayerId), await ReceiveTextAsync(card));
    }

    /// <summary>Sunwin's label must not tell a spin while the reels turn: after a spin, the next push its lobby reads is a transfer's.</summary>
    [Fact]
    public async Task A_sunwin_lobby_is_pushed_no_spin_only_what_follows_it()
    {
        await using var host = await HostAsync(settings: LeversOn);
        await host.StartBusAsync();
        await OpenSlotsAsync(host);
        var player = await host.SignUpAsync("slotpush01", "slotpushshow1");
        await using var lobby = await host.ConnectAsync("cardgame-json", player.Tokens.WsToken, json: true);
        await lobby.LogInAndDrainAsync(player.Tokens.Signature);
        await using var mini = await MiniGameAsync(host, player, json: true);
        await using var consumer = await host.StartLedgerConsumerAsync();

        await SlotOrderAsync(host, player.PlayerId, MiniPokerMachine.Gid, Queens);
        await mini.SendAsync(SlotSpin(MiniPokerMachine.Gid, 100, 0));
        Assert.Equal(250, (await mini.ReceiveAsync())[1]!["mX"]!.GetValue<long>());
        await TransferToSafeAsync(host, player.PlayerId, "transfer:slotpush01:to-safe");

        Assert.Equal($$$"""[5,{"cmd":310,"As":{"gold":{{{Grant + 150 - 1_000}}},"safe":1000}}]""", (await lobby.ReceiveAsync()).ToJsonString());
    }

    private static async Task TransferToSafeAsync(GameHostOverDatabase host, long playerId, string key)
    {
        var main = await host.Db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, playerId, Ct);
        var safe = await host.Db.Ledger.EnsureAccountAsync(AccountKind.PlayerSafe, playerId, Ct);
        await host.Db.Ledger.PostAsync(
            LedgerCommand.Create(IdempotencyKey.From(key), TransactionKind.Transfer, [new Posting(main, -1_000), new Posting(safe, 1_000)]), Ct);
    }
}
