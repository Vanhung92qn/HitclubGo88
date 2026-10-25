using Npgsql;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Tables;

/// <summary>
/// WHICH SLOT SERVES (docs/THIET-KE-P6.md §4.4, the deploy's step 2; §5.16): the switch between the two colours, in one
/// transaction — the serving slot retires with its limit, the target serves — and the slots as an operator reads them.
/// </summary>
public sealed class CardTableServingTests(PostgresFixture fixture)
{
    private static readonly TimeSpan TenMinutes = TimeSpan.FromMinutes(10);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The world's slot 1, swept and READY; and slot 2 claimed by a second process start, swept too when asked.</summary>
    private static async Task<(CardTableWorld World, SlotClaim Blue, SlotClaim Green)> TwoColoursAsync(TestDatabase db, bool greenSwept = true)
    {
        var world = await CardTableWorld.CreateAsync(db);
        Assert.True(Assert.IsType<StoreAnswer<bool>.Done>(await world.Store.MarkSweptAsync(1, world.Host.Epoch, Ct)).Value);
        var green = await world.ClaimAsync(slot: 2);
        if (greenSwept)
        {
            Assert.True(Assert.IsType<StoreAnswer<bool>.Done>(await world.Store.MarkSweptAsync(2, green.Epoch, Ct)).Value);
        }

        return (world, world.Host, green);
    }

    /// <summary>The hosts of these claims beat now: a switch judges a heartbeat on the database's clock, and a slow machine must not make a slot stale.</summary>
    private static async Task BeatAsync(CardTableWorld world, params SlotClaim[] claims)
    {
        foreach (var claim in claims)
        {
            Assert.IsType<SlotBeat.Alive>(Assert.IsType<StoreAnswer<SlotBeat>.Done>(await world.Store.BeatAsync(claim, Ct)).Value);
        }
    }

    private static async Task<SlotStatus[]> SlotsAsync(CardTableWorld world) =>
        [.. Assert.IsType<StoreAnswer<System.Collections.Immutable.ImmutableArray<SlotStatus>>.Done>(await world.Store.ReadSlotsAsync(Ct)).Value];

    /// <summary>
    /// The first start: no slot serves, and the target serves alone. Then a deploy: the serving slot retires — with its
    /// limit on the database's clock, and the count of the rounds it still plays — and the target serves, in one
    /// transaction. Its host reads "retiring" and the time left at its next heartbeat.
    /// </summary>
    [Fact]
    public async Task The_first_start_serves_alone_and_a_switch_retires_the_serving_slot_with_its_limit_and_serves_the_target()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, blue, green) = await TwoColoursAsync(db);

        await BeatAsync(world, blue);
        var first = await world.Store.SwitchServingAsync(1, TenMinutes, "hung", Ct);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        await world.HeldAsync(ann, bob);
        await BeatAsync(world, green);
        var deploy = await world.Store.SwitchServingAsync(2, TenMinutes, "hung", Ct);
        var slots = await SlotsAsync(world);
        var beat = Assert.IsType<SlotBeat.Alive>(Assert.IsType<StoreAnswer<SlotBeat>.Done>(await world.Store.BeatAsync(blue, Ct)).Value);

        var firstStart = Assert.IsType<ServingSwitch.Switched>(first);
        Assert.Equal((1, 0, null, 0), (firstStart.Slot, firstStart.Retiring.Length, firstStart.RetireBy, firstStart.RoundsPlayingOnRetiring));
        var switched = Assert.IsType<ServingSwitch.Switched>(deploy);
        Assert.Equal((2, 1, 1), (switched.Slot, Assert.Single(switched.Retiring), switched.RoundsPlayingOnRetiring));
        Assert.Equal((SlotState.Retiring, SlotState.Serving), (slots[0].State, slots[1].State));
        Assert.Equal(switched.RetireBy, slots[0].RetireBy);
        Assert.Null(slots[1].RetireBy);
        Assert.Equal((1, 1, 0), (slots[0].OpenTables, slots[0].RoundsPlaying, slots[0].RoundsQuarantined));
        Assert.Equal((true, true), (slots[0].Ready, slots[1].Ready));
        Assert.Equal((blue.Incarnation, green.Incarnation), (slots[0].Incarnation, slots[1].Incarnation));
        Assert.Equal(SlotState.Retiring, beat.State);
        Assert.InRange(beat.RetireIn!.Value, TenMinutes - TimeSpan.FromMinutes(1), TenMinutes);
    }

    /// <summary>
    /// The switch asked again — its answer was lost, or the deploy script runs again from the database's state — writes
    /// nothing: the slot that retires keeps the limit it was given the first time.
    /// </summary>
    [Fact]
    public async Task A_switch_asked_again_for_the_slot_that_serves_writes_nothing_and_the_retiring_slot_keeps_its_limit()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, blue, green) = await TwoColoursAsync(db);
        await BeatAsync(world, blue, green);
        Assert.IsType<ServingSwitch.Switched>(await world.Store.SwitchServingAsync(1, TenMinutes, "hung", Ct));
        var deploy = Assert.IsType<ServingSwitch.Switched>(await world.Store.SwitchServingAsync(2, TenMinutes, "hung", Ct));

        var again = await world.Store.SwitchServingAsync(2, TimeSpan.FromDays(1), "hung", Ct);
        var slots = await SlotsAsync(world);

        Assert.Equal(new ServingSwitch.AlreadyServing(2), again);
        Assert.Equal((SlotState.Retiring, SlotState.Serving), (slots[0].State, slots[1].State));
        Assert.Equal(deploy.RetireBy, slots[0].RetireBy);
    }

    /// <summary>
    /// No player is sent to a slot that is not READY — nobody holds it, its heartbeat is stale, or it has not swept what
    /// its earlier epochs left — nor to a slot the database does not have: refused, with why, and nothing is written.
    /// </summary>
    [Theory]
    [InlineData("nobody holds it")]
    [InlineData("its heartbeat is stale")]
    [InlineData("it has not swept")]
    [InlineData("there is no such slot")]
    public async Task A_switch_to_a_slot_that_is_not_ready_is_refused_with_why_and_writes_nothing(string why)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, blue, green) = await TwoColoursAsync(db, greenSwept: why != "it has not swept");
        await BeatAsync(world, blue, green);
        Assert.IsType<ServingSwitch.Switched>(await world.Store.SwitchServingAsync(1, TenMinutes, "hung", Ct));
        var target = 2;
        switch (why)
        {
            case "nobody holds it":
                await world.AsOwnerAsync("UPDATE game.card_host SET incarnation = NULL WHERE slot = 2");
                break;
            case "its heartbeat is stale":
                await world.AsOwnerAsync("UPDATE game.card_host SET heartbeat_at = clock_timestamp() - interval '7 seconds' WHERE slot = 2");
                break;
            case "there is no such slot":
                target = 5;
                break;
            default:
                break;
        }

        var before = await SlotsAsync(world);
        var refused = Assert.IsType<ServingSwitch.Refused>(await world.Store.SwitchServingAsync(target, TenMinutes, "hung", Ct));

        Assert.Equal(why == "there is no such slot" ? SwitchRefusal.NoSuchSlot : SwitchRefusal.TargetNotReady, refused.Why);
        Assert.Contains(
            why switch
            {
                "nobody holds it" => "no process holds it",
                "its heartbeat is stale" => "its last heartbeat is 7.",
                "it has not swept" => "it has not swept",
                _ => "has no row in game.card_host",
            },
            refused.Detail,
            StringComparison.Ordinal);
        Assert.Equal(before.Select(slot => (slot.State, slot.RetireBy)), (await SlotsAsync(world)).Select(slot => (slot.State, slot.RetireBy)));
    }

    /// <summary>
    /// One retirement at a time: while a slot still plays its rounds out, a switch to a THIRD slot is refused. Switching
    /// BACK to the slot that retires is what the deploy does when the new colour dies meanwhile: it serves again, its
    /// limit cleared, and the colour that served retires.
    /// </summary>
    [Fact]
    public async Task While_a_slot_retires_a_switch_to_a_third_is_refused_and_a_switch_back_to_it_serves_it_again()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, _, green) = await TwoColoursAsync(db);
        await world.AsOwnerAsync("INSERT INTO game.card_host (slot) VALUES (3)");
        var third = await world.ClaimAsync(slot: 3);
        Assert.True(Assert.IsType<StoreAnswer<bool>.Done>(await world.Store.MarkSweptAsync(3, third.Epoch, Ct)).Value);
        await BeatAsync(world, world.Host, green, third);
        Assert.IsType<ServingSwitch.Switched>(await world.Store.SwitchServingAsync(1, TenMinutes, "hung", Ct));
        Assert.IsType<ServingSwitch.Switched>(await world.Store.SwitchServingAsync(2, TenMinutes, "hung", Ct));

        var toTheThird = Assert.IsType<ServingSwitch.Refused>(await world.Store.SwitchServingAsync(3, TenMinutes, "hung", Ct));
        var back = Assert.IsType<ServingSwitch.Switched>(await world.Store.SwitchServingAsync(1, TimeSpan.Zero, "hung", Ct));
        var slots = await SlotsAsync(world);

        Assert.Equal(SwitchRefusal.RetirementUnderWay, toTheThird.Why);
        Assert.Contains("slot 1 is retiring", toTheThird.Detail, StringComparison.Ordinal);
        Assert.Equal((1, 2), (back.Slot, Assert.Single(back.Retiring)));
        Assert.Equal((SlotState.Serving, SlotState.Retiring, SlotState.Stopped), (slots[0].State, slots[1].State, slots[2].State));
        Assert.Null(slots[0].RetireBy);
        Assert.Equal(back.RetireBy, slots[1].RetireBy);
    }

    /// <summary>
    /// THE SWITCH JUDGES THE ROW IT LOCKED. A heartbeat, a sweep or a new claim of the target in flight is waited for, and
    /// the target is judged as that one left it: a heartbeat changes nothing; a sweep that marks it swept makes it ready;
    /// a new process start of it — its ready_at cleared, a new epoch to sweep — makes it not ready.
    /// </summary>
    [Theory]
    [InlineData("a heartbeat", true)]
    [InlineData("a sweep that marks it swept", true)]
    [InlineData("a new claim of it", false)]
    public async Task A_switch_waits_for_what_is_in_flight_on_the_target_and_judges_it_as_that_left_it(string inFlight, bool switches)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, blue, green) = await TwoColoursAsync(db, greenSwept: inFlight != "a sweep that marks it swept");
        await BeatAsync(world, blue, green);
        Assert.IsType<ServingSwitch.Switched>(await world.Store.SwitchServingAsync(1, TenMinutes, "hung", Ct));

        await using var owner = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await owner.BeginTransactionAsync(Ct);
        await using (var write = new NpgsqlCommand(
            inFlight switch
            {
                "a heartbeat" => $"UPDATE game.card_host SET heartbeat_at = clock_timestamp() WHERE slot = 2 AND epoch = {green.Epoch}",
                "a sweep that marks it swept" => $"UPDATE game.card_host SET ready_at = clock_timestamp() WHERE slot = 2 AND epoch = {green.Epoch}",
                _ => "UPDATE game.card_host SET epoch = epoch + 1, incarnation = gen_random_uuid(), heartbeat_at = clock_timestamp(), ready_at = NULL WHERE slot = 2",
            },
            owner,
            transaction))
        {
            Assert.Equal(1, await write.ExecuteNonQueryAsync(Ct));
        }

        var switching = world.Store.SwitchServingAsync(2, TenMinutes, "hung", Ct);
        var waited = await Backends.WaitForBlockedAsync(db.Admin, owner.ProcessID, atLeast: 1, Ct);
        await transaction.CommitAsync(Ct);
        var outcome = await switching;
        var slots = await SlotsAsync(world);

        Assert.True(waited >= 1, "The switch never waited for the write in flight on its target.");
        if (switches)
        {
            Assert.Equal(2, Assert.IsType<ServingSwitch.Switched>(outcome).Slot);
            Assert.Equal((SlotState.Retiring, SlotState.Serving), (slots[0].State, slots[1].State));
        }
        else
        {
            Assert.Equal(SwitchRefusal.TargetNotReady, Assert.IsType<ServingSwitch.Refused>(outcome).Why);
            Assert.Equal((SlotState.Serving, SlotState.Stopped), (slots[0].State, slots[1].State));
        }
    }

    /// <summary>Two switches at once, to the two colours: they queue on the slots' rows, and the slots end with ONE serving and ONE retiring.</summary>
    [Fact]
    public async Task Two_switches_at_once_queue_and_leave_one_slot_serving_and_one_retiring()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, blue, green) = await TwoColoursAsync(db);
        await BeatAsync(world, blue, green);
        Assert.IsType<ServingSwitch.Switched>(await world.Store.SwitchServingAsync(1, TenMinutes, "hung", Ct));

        var outcomes = await Task.WhenAll(
            Enumerable.Range(0, 8).Select(i => Task.Run(() => world.AnotherStore().SwitchServingAsync(i % 2 == 0 ? 2 : 1, TenMinutes, "hung", Ct), Ct)));
        var slots = await SlotsAsync(world);

        Assert.All(outcomes, outcome => Assert.True(outcome is ServingSwitch.Switched or ServingSwitch.AlreadyServing, outcome.ToString()));
        Assert.Equal(1, slots.Count(slot => slot.State == SlotState.Serving));
        Assert.Equal(1, slots.Count(slot => slot.State == SlotState.Retiring));
        Assert.All(slots, slot => Assert.Equal(slot.State == SlotState.Retiring, slot.RetireBy is not null));
    }

    /// <summary>A database that cannot be asked, and a caller that stopped waiting before anything was sent: "unavailable", a value — nothing written.</summary>
    [Fact]
    public async Task A_switch_that_could_not_be_sent_is_unavailable_and_the_slots_read_unavailable_too()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, _, _) = await TwoColoursAsync(db);
        await using var nowhere = NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(db.AppConnectionString) { Port = 1, Timeout = 1 }.ConnectionString);
        var unreachable = world.AnotherStore(nowhere, TestDatabase.LedgerOver(nowhere));
        using var stopped = new CancellationTokenSource();
        await stopped.CancelAsync();

        Assert.IsType<ServingSwitch.Unavailable>(await unreachable.SwitchServingAsync(2, TenMinutes, "hung", Ct));
        Assert.IsType<ServingSwitch.Unavailable>(await world.Store.SwitchServingAsync(2, TenMinutes, "hung", stopped.Token));
        Assert.IsType<StoreAnswer<System.Collections.Immutable.ImmutableArray<SlotStatus>>.Unavailable>(await unreachable.ReadSlotsAsync(Ct));
        Assert.All(await SlotsAsync(world), slot => Assert.Equal(SlotState.Stopped, slot.State));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => world.Store.SwitchServingAsync(0, TenMinutes, "hung", Ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => world.Store.SwitchServingAsync(2, TimeSpan.FromSeconds(-1), "hung", Ct));
    }

    /// <summary>
    /// The worker's two commands (SlotCommands): ONE JSON line each, and the exit codes of game-switch / game-status — 0
    /// done (switched, or already so; the slots read), 3 refused with why, 4 for arguments it refuses or a database it
    /// cannot reach.
    /// </summary>
    [Fact]
    public async Task Tables_switch_and_tables_list_answer_one_json_line_and_the_exit_codes_a_script_branches_on()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, blue, green) = await TwoColoursAsync(db);
        await BeatAsync(world, blue, green);
        Assert.IsType<ServingSwitch.Switched>(await world.Store.SwitchServingAsync(1, TenMinutes, "hung", Ct));
        async Task<(int Code, string Output, string Errors)> RunAsync(Func<TextWriter, TextWriter, Task<int>> command)
        {
            using var output = new StringWriter();
            using var errors = new StringWriter();
            var code = await command(output, errors);
            return (code, output.ToString(), errors.ToString());
        }

        var switched = await RunAsync((output, errors) => SlotCommands.SwitchAsync(world.Store, ["--to", "2", "--limit", "600", "--by", "hung"], output, errors, Ct));
        var again = await RunAsync((output, errors) => SlotCommands.SwitchAsync(world.Store, ["--by", "hung", "--to", "2", "--limit", "0"], output, errors, Ct));
        var refused = await RunAsync((output, errors) => SlotCommands.SwitchAsync(world.Store, ["--to", "5", "--limit", "600", "--by", "hung"], output, errors, Ct));
        var listed = await RunAsync((output, errors) => SlotCommands.ListAsync(world.Store, [], output, errors, Ct));
        string[][] wrong = [[], ["--to", "2", "--limit", "600"], ["--to", "0", "--limit", "600", "--by", "hung"], ["--to", "2", "--limit", "-1", "--by", "hung"],
                            ["--to", "2", "--limit", "600", "--by", " "], ["--to", "2", "--to", "1", "--by", "hung"], ["--to", "2", "--limit", "600", "--by", "hung", "--note", "x"]];

        Assert.Equal(SlotCommands.Done, switched.Code);
        var line = System.Text.Json.Nodes.JsonNode.Parse(switched.Output)!;
        Assert.Equal(("switched", 2, "hung", 600L, 1, 0), ((string)line["outcome"]!, (int)line["to"]!, (string)line["by"]!, (long)line["limit_seconds"]!,
            (int)line["retiring"]!.AsArray().Single()!, (int)line["rounds_playing_on_retiring"]!));
        Assert.EndsWith("Z", (string)line["retire_by"]!, StringComparison.Ordinal);
        Assert.Single(switched.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries));
        Assert.Equal((SlotCommands.Done, "already serving"), (again.Code, (string)System.Text.Json.Nodes.JsonNode.Parse(again.Output)!["outcome"]!));
        Assert.Equal((SlotCommands.Refused, "refused", "no such slot"),
            (refused.Code, (string)System.Text.Json.Nodes.JsonNode.Parse(refused.Output)!["outcome"]!, (string)System.Text.Json.Nodes.JsonNode.Parse(refused.Output)!["why"]!));
        Assert.Contains("nothing was changed", refused.Errors, StringComparison.Ordinal);
        Assert.Equal(SlotCommands.Done, listed.Code);
        var slots = System.Text.Json.Nodes.JsonNode.Parse(listed.Output)!["slots"]!.AsArray();
        Assert.Equal(
            ["1:retiring:True", "2:serving:True"],
            slots.Select(slot => $"{(int)slot!["slot"]!}:{(string)slot["state"]!}:{(bool)slot["ready"]!}"));
        foreach (var arguments in wrong)
        {
            var refusedArguments = await RunAsync((output, errors) => SlotCommands.SwitchAsync(world.Store, arguments, output, errors, Ct));
            Assert.Equal((SlotCommands.CouldNotRun, "", SlotCommands.SwitchUsage), (refusedArguments.Code, refusedArguments.Output, refusedArguments.Errors.Trim()));
        }

        Assert.Equal(SlotCommands.CouldNotRun, (await RunAsync((output, errors) => SlotCommands.ListAsync(world.Store, ["more"], output, errors, Ct))).Code);
        await using var nowhere = NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(db.AppConnectionString) { Port = 1, Timeout = 1 }.ConnectionString);
        var unreachable = world.AnotherStore(nowhere, TestDatabase.LedgerOver(nowhere));
        var cannot = await RunAsync((output, errors) => SlotCommands.ListAsync(unreachable, [], output, errors, Ct));
        Assert.Equal((SlotCommands.CouldNotRun, ""), (cannot.Code, cannot.Output));
    }

    /// <summary>
    /// WHO SWITCHED IS KEPT: one row of game.card_host_switch for every switch that happens — from which slot (none at a
    /// first start), to which, the limit and the retire_by it gave, and who asked — written in the switch's own
    /// transaction; none for a switch asked again or refused. The runtime role adds rows and changes none.
    /// </summary>
    [Fact]
    public async Task Every_switch_that_happens_leaves_one_row_of_who_switched_what_and_none_is_left_by_a_repeat_or_a_refusal()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, blue, green) = await TwoColoursAsync(db);
        await BeatAsync(world, blue, green);

        Assert.IsType<ServingSwitch.Switched>(await world.Store.SwitchServingAsync(1, TenMinutes, "first start", Ct));
        var deploy = Assert.IsType<ServingSwitch.Switched>(await world.Store.SwitchServingAsync(2, TimeSpan.FromSeconds(600), " hung ", Ct));
        Assert.IsType<ServingSwitch.AlreadyServing>(await world.Store.SwitchServingAsync(2, TenMinutes, "again", Ct));
        Assert.IsType<ServingSwitch.Refused>(await world.Store.SwitchServingAsync(5, TenMinutes, "nobody", Ct));

        Assert.Equal(
            $"-:1:600000:-:first start;1:2:600000:{deploy.RetireBy!.Value.ToUnixTimeMilliseconds()}:hung",
            await db.ScalarAsync<string>(
                "SELECT string_agg(concat_ws(':', coalesce(from_slot::text, '-'), to_slot, retire_limit_ms, coalesce(floor(extract(epoch FROM retire_by) * 1000)::bigint::text, '-'), switched_by), ';' ORDER BY id) FROM game.card_host_switch"));
        foreach (var sql in new[] { "UPDATE game.card_host_switch SET switched_by = 'someone else'", "DELETE FROM game.card_host_switch" })
        {
            var denied = await Record.ExceptionAsync(async () =>
            {
                await using var command = db.App.CreateCommand(sql);
                await command.ExecuteNonQueryAsync(Ct);
            });
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, Assert.IsType<PostgresException>(denied).SqlState);
        }

        await Assert.ThrowsAsync<ArgumentException>(() => world.Store.SwitchServingAsync(1, TenMinutes, " ", Ct));
    }

    /// <summary>
    /// A RETIRING SLOT IS MARKED STOPPED ONLY WITH NO OPEN TABLE OF ITS CLAIM (review rs2, L3): the database checks it, as
    /// it does for a release — the host's own count is in memory. A round left in doubt under a CLOSED table does not hold
    /// the slot: the resolver ends it.
    /// </summary>
    [Fact]
    public async Task A_retiring_slot_is_marked_stopped_only_once_no_table_of_its_claim_is_open_and_a_round_in_doubt_does_not_hold_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, blue, green) = await TwoColoursAsync(db);
        await BeatAsync(world, blue, green);
        Assert.IsType<ServingSwitch.Switched>(await world.Store.SwitchServingAsync(1, TenMinutes, "hung", Ct));
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (table, round) = await world.HeldAsync(ann, bob);
        Assert.IsType<ServingSwitch.Switched>(await world.Store.SwitchServingAsync(2, TenMinutes, "hung", Ct));

        var whileOpen = await Record.ExceptionAsync(() => world.Store.MarkStoppedAsync(blue, Ct));
        Assert.True(Assert.IsType<StoreAnswer<bool>.Done>(await world.Store.CloseTableAsync(table, Ct)).Value);
        var stopped = await world.Store.MarkStoppedAsync(blue, Ct);

        Assert.Contains("1 of its tables are open", Assert.IsType<InvalidOperationException>(whileOpen).Message, StringComparison.Ordinal);
        Assert.True(Assert.IsType<StoreAnswer<bool>.Done>(stopped).Value);
        Assert.Equal(SlotState.Stopped, (await SlotsAsync(world))[0].State);
        Assert.Equal(CardRoundStatus.Playing, (await world.RoundAsync(round))!.Status);
    }

    /// <summary>
    /// A SLOT NOBODY HOLDS IS NOT SET RETIRING (review rs2, M2's third fix): its colour is gone, so nothing would ever mark
    /// it stopped, and every later switch would be refused for "a retirement under way". A switch away from an unheld
    /// serving slot sends it straight to stopped; an unheld slot left retiring does not block the switch, and is stopped by it.
    /// </summary>
    [Fact]
    public async Task A_switch_sends_a_serving_or_retiring_slot_that_nobody_holds_straight_to_stopped()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, blue, green) = await TwoColoursAsync(db);
        await world.AsOwnerAsync("INSERT INTO game.card_host (slot) VALUES (3)");
        var third = await world.ClaimAsync(slot: 3);
        Assert.True(Assert.IsType<StoreAnswer<bool>.Done>(await world.Store.MarkSweptAsync(3, third.Epoch, Ct)).Value);
        await BeatAsync(world, blue, green, third);
        Assert.IsType<ServingSwitch.Switched>(await world.Store.SwitchServingAsync(1, TenMinutes, "hung", Ct));
        Assert.True(Assert.IsType<StoreAnswer<bool>.Done>(await world.Store.ReleaseAsync(blue, Ct)).Value);

        var away = Assert.IsType<ServingSwitch.Switched>(await world.Store.SwitchServingAsync(2, TenMinutes, "hung", Ct));
        var afterAway = await SlotsAsync(world);
        await world.AsOwnerAsync("UPDATE game.card_host SET state = 2, retire_by = clock_timestamp() + interval '10 minutes' WHERE slot = 1");
        await BeatAsync(world, third);
        var past = Assert.IsType<ServingSwitch.Switched>(await world.Store.SwitchServingAsync(3, TenMinutes, "hung", Ct));
        var afterPast = await SlotsAsync(world);

        Assert.Empty(away.Retiring);
        Assert.Equal([1], away.Stopped);
        Assert.Equal((SlotState.Stopped, SlotState.Serving), (afterAway[0].State, afterAway[1].State));
        Assert.Null(afterAway[0].RetireBy);
        Assert.Equal([2], past.Retiring);
        Assert.Equal([1], past.Stopped);
        Assert.Equal((SlotState.Stopped, SlotState.Retiring, SlotState.Serving), (afterPast[0].State, afterPast[1].State, afterPast[2].State));
        Assert.Equal(
            "-:2:1;2:3:1",
            await db.ScalarAsync<string>("SELECT string_agg(concat_ws(':', coalesce(from_slot::text, '-'), to_slot, array_to_string(stopped, ',')), ';' ORDER BY id) FROM game.card_host_switch WHERE id > 1"));
    }
}
