using System.Text.Json.Nodes;
using Games.BauCua;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Ledger.Tests.BauCua;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Jackpot;

/// <summary>
/// The operator's jackpot commands as the worker runs them (docs/VAN-HANH.md §20; docs/THIET-KE-HU.md model A — LAB ONLY), on
/// real PostgreSQL: one JSON line on stdout, its Vietnamese as written, and the exit codes every game shares — 0 popped, 3 no
/// jackpot for the game, 4 could not run, 5 refused or cancelled, 6 still undecided after the wait; the status of a pool; and
/// create-account's guard of the strict gate's premise (while a jackpot runs, every kind-1 account is the owner's).
/// </summary>
public sealed class JackpotCommandsTests(PostgresFixture fixture)
{
    private const int Deer = (int)Animal.Deer;
    private const int Crab = (int)Animal.Crab;

    private static readonly Dice DeerDeerFish = new(Animal.Deer, Animal.Deer, Animal.Fish);
    private static readonly BauCuaReels FishGourd = new(Animal.Fish, Animal.Gourd);

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);

    private static readonly IConfiguration On = Settings(
        ("Jackpot:Games:16:Enabled", "true"), ("Jackpot:Games:12:Enabled", "true"), ("Identity:RegistrationOpen", "false"));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_ask_that_pops_at_its_rounds_close_prints_the_pop_and_its_shares_and_exits_0()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await BettingWithReelsAsync(world, lease);
        using var output = new StringWriter();
        using var errors = new StringWriter();

        var popping = PopAsync(db, On, output, errors, ["16", "--gate", "4", "--by", "owner", "--note", "thử"], Wait);
        await AskedAsync(db);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(22), Ct);
        // As in BauCuaJackpotTests: 1,000,000 shown staked adds 65,000; Crab's two names share 50,065,000 a quarter each way.
        var closed = await world.Store.CloseAsync(lease, round.Id, Shown(1_000_000, (Crab, 501, "anna", 10_000), (Crab, 502, "binh", 30_000), (Deer, 503, "chi", 5_000)), Ct);
        Assert.Equal(JackpotPopStatus.Popped, closed.Jackpot!.Status);

        Assert.Equal(JackpotCommands.Done, await popping);
        Assert.Equal(string.Empty, errors.ToString());
        var line = Parsed(output.ToString());
        Assert.True(line["ok"]!.GetValue<bool>());
        Assert.Equal(16, line["game"]!.GetValue<int>());
        var pop = line["pop"]!;
        Assert.Equal((closed.Jackpot.Id, round.Id, round.Gn, Crab, "owner", "thử", "popped", 50_065_000L), (
            pop["id"]!.GetValue<long>(), pop["roundId"]!.GetValue<long>(), pop["gn"]!.GetValue<long>(), pop["gate"]!.GetValue<int>(),
            pop["askedBy"]!.GetValue<string>(), pop["note"]!.GetValue<string>(), pop["status"]!.GetValue<string>(), pop["amount"]!.GetValue<long>()));
        Assert.Equal("[4,4,4,4,4]", pop["results"]!.ToJsonString());
        Assert.Equal(
            """[{"playerId":502,"name":"binh","stake":30000,"won":37548750},{"playerId":501,"name":"anna","stake":10000,"won":12516250}]""",
            line["shares"]!.ToJsonString());
    }

    [Fact]
    public async Task An_ask_refused_at_once_cancelled_at_once_or_cancelled_at_its_close_prints_why_and_exits_5()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        // No round taking bets: refused, nothing written — the reason as the operator reads it.
        var (code, line, _) = await RunPopAsync(db, On, ["16", "--gate", "4", "--by", "owner"], Wait);
        Assert.Equal(JackpotCommands.Refused, code);
        Assert.Equal("""{"ok":false,"game":16,"reason":"Bầu Cua không có ván đang nhận cược (giữa hai ván, hoặc game đang đóng) — thử lại sau vài giây."}""", line);

        // A wallet bet in the round: written cancelled at once, the reason told.
        var round = await BettingWithReelsAsync(world, lease);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(round.Id, Ct, BauCuaWorld.Request(player, 1, ((int)Animal.Fish, 1_000)));
        (code, line, _) = await RunPopAsync(db, On, ["16", "--gate", "4", "--by", "owner"], Wait);
        Assert.Equal(JackpotCommands.Refused, code);
        Assert.Equal($"Ván #{round.Gn} đang có người thật cược — lệnh nổ bị huỷ, không tác dụng.", Parsed(line)["reason"]!.GetValue<string>());
        Assert.Equal("cancelled", Parsed(line)["pop"]!["status"]!.GetValue<string>());

        // An ask that stands, of a gate nobody of the virtual table was shown on: cancelled at the close.
        var next = await NextBettingAsync(world, lease, round);
        using var output = new StringWriter();
        using var errors = new StringWriter();
        var popping = PopAsync(db, On, output, errors, ["16", "--gate", "4", "--by", "owner"], Wait);
        await AskedAsync(db, status: 1);
        await world.ShiftAsync(next.Id, TimeSpan.FromSeconds(22), Ct);
        Assert.Equal(JackpotPopStatus.Cancelled, (await world.Store.CloseAsync(lease, next.Id, Shown(1_000_000, (Deer, 503, "chi", 5_000)), Ct)).Jackpot!.Status);

        Assert.Equal(JackpotCommands.Refused, await popping);
        var cancelled = Parsed(output.ToString());
        Assert.False(cancelled["ok"]!.GetValue<bool>());
        Assert.Equal($"Ván #{next.Gn} không có ai cược cửa nổ — lệnh nổ bị huỷ.", cancelled["reason"]!.GetValue<string>());
        Assert.Equal(("cancelled", next.Id), (cancelled["pop"]!["status"]!.GetValue<string>(), cancelled["pop"]!["roundId"]!.GetValue<long>()));
    }

    [Fact]
    public async Task A_jackpot_that_does_not_run_or_a_game_no_family_asks_for_exits_3_saying_why_and_asks_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        await world.BettingAsync(await world.LeaseAsync(cancellationToken: Ct), DeerDeerFish, Ct);

        var (code, line, _) = await RunPopAsync(db, Settings(), ["16", "--gate", "4", "--by", "owner"], Wait);
        Assert.Equal((JackpotCommands.NoJackpot, """{"ok":false,"game":16,"off":"Jackpot:Games:16:Enabled is not true"}"""), (code, line));

        // Its switch on, sign-up not explicitly closed: off all the same.
        (code, line, _) = await RunPopAsync(db, Settings(("Jackpot:Games:16:Enabled", "true")), ["16", "--gate", "4", "--by", "owner"], Wait);
        Assert.Equal(JackpotCommands.NoJackpot, code);
        Assert.StartsWith("public sign-up is open", Parsed(line)["off"]!.GetValue<string>(), StringComparison.Ordinal);

        (code, line, _) = await RunPopAsync(db, Settings(("Jackpot:Games:14:Enabled", "true"), ("Identity:RegistrationOpen", "false")), ["14", "--gate", "1", "--by", "owner"], Wait);
        Assert.Equal((JackpotCommands.NoJackpot, """{"ok":false,"game":14,"off":"no game family asks for this game"}"""), (code, line));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop"));
    }

    [Fact]
    public async Task An_ask_its_round_has_not_decided_within_the_wait_exits_6_and_the_ask_still_stands()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var round = await BettingWithReelsAsync(world, await world.LeaseAsync(cancellationToken: Ct));

        var (code, line, _) = await RunPopAsync(db, On, ["16", "--gate", "4", "--by", "owner"], TimeSpan.FromSeconds(1));

        Assert.Equal(JackpotCommands.Undecided, code);
        var undecided = Parsed(line);
        Assert.True(undecided["undecided"]!.GetValue<bool>());
        Assert.Equal(("asked", round.Id), (undecided["pop"]!["status"]!.GetValue<string>(), undecided["pop"]!["roundId"]!.GetValue<long>()));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop WHERE status = 1"));
    }

    [Theory]
    [InlineData(new string[0], JackpotCommands.PopUsage)]
    [InlineData(new[] { "16" }, JackpotCommands.PopUsage)]
    [InlineData(new[] { "16", "--gate", "4" }, JackpotCommands.PopUsage)]
    [InlineData(new[] { "16", "--by", "owner" }, JackpotCommands.PopUsage)]
    [InlineData(new[] { "sixteen", "--gate", "4", "--by", "owner" }, JackpotCommands.PopUsage)]
    [InlineData(new[] { "16", "--gate", "-1", "--by", "owner" }, JackpotCommands.PopUsage)]
    [InlineData(new[] { "16", "--gate", "4", "--gate", "3", "--by", "owner" }, JackpotCommands.PopUsage)]
    [InlineData(new[] { "16", "--gate", "4", "--by", "owner", "--force" }, JackpotCommands.PopUsage)]
    [InlineData(new[] { "16", "--gate", "4", "--by", " " }, JackpotCommands.PopUsage)]
    [InlineData(new[] { "16", "--gate", "6", "--by", "owner" }, "jackpot-pop: game 16 has gates 0 to 5")]
    public async Task Arguments_it_refuses_exit_4_with_the_usage_and_ask_nothing(string[] arguments, string told)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        await BettingWithReelsAsync(world, await world.LeaseAsync(cancellationToken: Ct));

        var (code, line, errors) = await RunPopAsync(db, On, arguments, Wait);

        Assert.Equal((JackpotCommands.CouldNotRun, string.Empty, told), (code, line, errors.TrimEnd()));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop"));
    }

    [Fact]
    public async Task A_database_out_of_reach_exits_4_saying_no_pop_was_asked()
    {
        await using var unreachable = NpgsqlDataSource.Create("Host=127.0.0.1;Port=1;Database=none;Username=none;Timeout=2");
        using var output = new StringWriter();
        using var errors = new StringWriter();

        var code = await JackpotCommands.PopAsync(
            On, new JackpotStore(unreachable), [new BauCuaJackpotAsker(unreachable, [16, 12], [16])], ["16", "--gate", "4", "--by", "owner"], output, errors, Wait, TimeProvider.System, Ct);

        Assert.Equal(JackpotCommands.CouldNotRun, code);
        Assert.Equal(string.Empty, output.ToString());
        Assert.StartsWith("jackpot-pop could not run, so no pop was asked of game 16: ", errors.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_status_shows_whether_it_runs_the_pool_and_the_newest_asks_and_a_game_with_no_pool_exits_3()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var round = await BettingWithReelsAsync(world, await world.LeaseAsync(cancellationToken: Ct));
        Assert.True((await new BauCuaJackpotAsker(db.App, [16, 12], [16]).AskAsync(16, Crab, "owner", null, Ct)).Stands);

        var (code, text, _) = await RunStatusAsync(db, On, ["16"]);
        Assert.Equal(JackpotCommands.Done, code);
        var line = Parsed(text);
        Assert.Equal((true, true), (line["ok"]!.GetValue<bool>(), line["on"]!.GetValue<bool>()));
        Assert.Null(line["off"]);
        var pool = line["pool"]!;
        // V049: Lộc Thú's seed 50,000,000 and no cap.
        Assert.Equal((50_000_000L, 50_000_000L, 650, true), (pool["amount"]!.GetValue<long>(), pool["seed"]!.GetValue<long>(), pool["contributionBps"]!.GetValue<int>(), pool["cap"] is null));
        var ask = Assert.Single(line["asks"]!.AsArray())!;
        Assert.Equal(("asked", round.Id, Crab), (ask["status"]!.GetValue<string>(), ask["roundId"]!.GetValue<long>(), ask["gate"]!.GetValue<int>()));

        // Off: shown all the same, with why.
        (code, text, _) = await RunStatusAsync(db, Settings(), ["12"]);
        line = Parsed(text);
        Assert.Equal((JackpotCommands.Done, false, "Jackpot:Games:12:Enabled is not true"), (code, line["on"]!.GetValue<bool>(), line["off"]!.GetValue<string>()));
        Assert.Equal(5_000_000L, line["pool"]!["amount"]!.GetValue<long>());
        Assert.Empty(line["asks"]!.AsArray());

        (code, text, _) = await RunStatusAsync(db, On, ["99"]);
        Assert.Equal(JackpotCommands.NoJackpot, code);
        Assert.False(Parsed(text)["ok"]!.GetValue<bool>());

        (code, text, var errors) = await RunStatusAsync(db, On, ["16", "17"]);
        Assert.Equal((JackpotCommands.CouldNotRun, string.Empty, JackpotCommands.StatusUsage), (code, text, errors.TrimEnd()));
    }

    [Fact]
    public void Create_account_is_refused_while_a_jackpot_runs_unless_the_account_is_the_owners()
    {
        Assert.Null(JackpotCommands.RefusesAnAccount(Settings(), ownerAccount: false));
        // A switch on with sign-up open runs nothing: nothing to guard.
        Assert.Null(JackpotCommands.RefusesAnAccount(Settings(("Jackpot:Games:16:Enabled", "true")), ownerAccount: false));
        Assert.Equal(
            "the jackpot of game 12, 16 is on, and it pays no account but the owner's while sign-up is closed: add --owner-account if this account is the owner's",
            JackpotCommands.RefusesAnAccount(On, ownerAccount: false));
        Assert.Null(JackpotCommands.RefusesAnAccount(On, ownerAccount: true));
    }

    // ---- Helpers ----

    private static Task<int> PopAsync(TestDatabase db, IConfiguration configuration, TextWriter output, TextWriter errors, string[] arguments, TimeSpan wait) =>
        JackpotCommands.PopAsync(configuration, new JackpotStore(db.App), [new BauCuaJackpotAsker(db.App, [16, 12], [16])], arguments, output, errors, wait, TimeProvider.System, Ct);

    // The exit code, what stdout printed (one line, its line break off; empty if nothing) and stderr.
    private static async Task<(int Code, string Line, string Errors)> RunPopAsync(TestDatabase db, IConfiguration configuration, string[] arguments, TimeSpan wait)
    {
        using var output = new StringWriter();
        using var errors = new StringWriter();
        var code = await PopAsync(db, configuration, output, errors, arguments, wait);
        return (code, output.ToString().TrimEnd('\r', '\n'), errors.ToString());
    }

    private static async Task<(int Code, string Line, string Errors)> RunStatusAsync(TestDatabase db, IConfiguration configuration, string[] arguments)
    {
        using var output = new StringWriter();
        using var errors = new StringWriter();
        var code = await JackpotCommands.StatusAsync(configuration, new JackpotStore(db.App), arguments, output, errors, Ct);
        return (code, output.ToString().TrimEnd('\r', '\n'), errors.ToString());
    }

    // Exactly one line of JSON, parsed.
    private static JsonNode Parsed(string printed) =>
        JsonNode.Parse(Assert.Single(printed.Split('\n', StringSplitOptions.RemoveEmptyEntries)))!;

    private static IConfiguration Settings(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.Select(value => new KeyValuePair<string, string?>(value.Key, value.Value))).Build();

    private static JackpotClose Shown(long virtualStake, params (int Gate, long Id, string Name, long Amount)[] stakes) =>
        new(virtualStake, stakes.GroupBy(stake => stake.Gate).ToDictionary(gate => gate.Key, gate => (IReadOnlyList<JackpotStake>)[.. gate.Select(stake => new JackpotStake(stake.Id, stake.Name, stake.Amount))]));

    private static async Task<BauCuaRoundRecord> BettingWithReelsAsync(BauCuaWorld world, BauCuaLease lease)
    {
        var round = await world.Store.OpenAsync(lease, BauCuaWorld.Schedule, BauCuaWorld.MinimumStake, DeerDeerFish, FishGourd, Ct)
            ?? throw new InvalidOperationException("The round did not open.");
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(2), Ct);
        return round;
    }

    // Closes the round plainly, settles it, and opens the next past the end of the last.
    private static async Task<BauCuaRoundRecord> NextBettingAsync(BauCuaWorld world, BauCuaLease lease, BauCuaRoundRecord round)
    {
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(22), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(60), Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(60), Ct);
        return await BettingWithReelsAsync(world, lease);
    }

    // The command's ask is written (of that status, or of any).
    private static async Task AskedAsync(TestDatabase db, int? status = null)
    {
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        var sql = status is { } wanted ? $"SELECT count(*) FROM game.jackpot_pop WHERE status = {wanted}" : "SELECT count(*) FROM game.jackpot_pop";
        while (await db.ScalarAsync<long>(sql) == 0)
        {
            Assert.True(DateTime.UtcNow < until, "the command never asked");
            await Task.Delay(50, Ct);
        }
    }
}
