using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.XocDia;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.XocDia;

/// <summary>
/// The operator's <c>jackpot-pop 14</c> as the worker runs it (docs/VAN-HANH.md §20 — LAB ONLY):
/// Xóc Đĩa's asker for Tứ Linh's Hoàng Kim Long beside Bầu Cua's, the round's close deciding while the command waits — popped
/// to the names on the gate with four of its face, exit 0; a wallet in the round, cancelled with the reason, exit 5; a gate
/// Hoàng Kim Long has not, exit 4.
/// </summary>
public sealed class XocDiaJackpotCommandTests(PostgresFixture fixture)
{
    private const int Even = 2;
    private const int Odd = 5;

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);

    private static readonly IConfiguration On = new ConfigurationBuilder()
        .AddInMemoryCollection([new("Jackpot:Games:14:Enabled", "true"), new("Identity:RegistrationOpen", "false")])
        .Build();

    private static readonly int[] FaceOfGate = [2, 5, 6, 3, 4, 1];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_ask_of_hoang_kim_longs_round_pops_at_its_close_with_four_of_the_gates_face_and_exits_0()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XocDiaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, XocDiaWorld.HoangKimLong, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(1)), Ct);
        using var output = new StringWriter();
        using var errors = new StringWriter();

        var popping = PopAsync(db, output, errors, ["14", "--gate", "2", "--by", "owner", "--note", "thử Chẵn"]);
        await AskedAsync(db);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(25), Ct);
        // 2,000,000 shown staked adds 10,000: the pool is 50,010,000, Chẵn's two names share it three to one.
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Shown(2_000_000, (Even, 7_001, "anna", 300_000), (Even, 7_002, "binh", 100_000), (Odd, 7_003, "chi", 5_000)), Faces, Ct));

        Assert.Equal(JackpotCommands.Done, await popping);
        Assert.Equal(string.Empty, errors.ToString());
        var line = Parsed(output.ToString());
        Assert.Equal(14, line["game"]!.GetValue<int>());
        var pop = line["pop"]!;
        Assert.Equal((round.Id, round.Gn, Even, "popped", 50_010_000L), (
            pop["roundId"]!.GetValue<long>(), pop["gn"]!.GetValue<long>(), pop["gate"]!.GetValue<int>(), pop["status"]!.GetValue<string>(), pop["amount"]!.GetValue<long>()));
        Assert.Equal("[6,6,6,6]", pop["results"]!.ToJsonString());
        Assert.Equal(
            """[{"playerId":7001,"name":"anna","stake":300000,"won":37507500},{"playerId":7002,"name":"binh","stake":100000,"won":12502500}]""",
            line["shares"]!.ToJsonString());
    }

    [Fact]
    public async Task An_ask_of_a_round_a_wallet_bet_in_prints_why_and_exits_5_and_a_gate_the_room_has_not_exits_4()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XocDiaWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(1_000_000, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, XocDiaWorld.HoangKimLong, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(1)), Ct);
        await world.BetAsync(round.Id, Ct, XocDiaWorld.Request(player, (Odd, 1_000)));
        using var output = new StringWriter();
        using var errors = new StringWriter();

        Assert.Equal(JackpotCommands.Refused, await PopAsync(db, output, errors, ["14", "--gate", "2", "--by", "owner"]));
        Assert.Contains("người thật", output.ToString(), StringComparison.Ordinal);

        using var wrong = new StringWriter();
        Assert.Equal(JackpotCommands.CouldNotRun, await PopAsync(db, wrong, errors, ["14", "--gate", "6", "--by", "owner"]));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop"));
    }

    private static Task<int> PopAsync(TestDatabase db, TextWriter output, TextWriter errors, string[] arguments) =>
        JackpotCommands.PopAsync(On, new JackpotStore(db.App), [new XocDiaJackpotAsker(db.App)], arguments, output, errors, Wait, TimeProvider.System, Ct);

    private static IReadOnlyList<int> Faces(int gate) => [.. Enumerable.Repeat(FaceOfGate[gate], 4)];

    private static JackpotClose Shown(long virtualStake, params (int Gate, long Id, string Name, long Amount)[] stakes) =>
        new(virtualStake, stakes.GroupBy(stake => stake.Gate).ToDictionary(gate => gate.Key, gate => (IReadOnlyList<JackpotStake>)[.. gate.Select(stake => new JackpotStake(stake.Id, stake.Name, stake.Amount))]));

    // Exactly one line of JSON, parsed.
    private static JsonNode Parsed(string printed) => JsonNode.Parse(Assert.Single(printed.Split('\n', StringSplitOptions.RemoveEmptyEntries)))!;

    // The command's ask is written.
    private static async Task AskedAsync(TestDatabase db)
    {
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        while (await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop") == 0)
        {
            Assert.True(DateTime.UtcNow < until, "the command never asked");
            await Task.Delay(50, Ct);
        }
    }
}
