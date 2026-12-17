using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.GameHost.Games;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Rooms;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Hosting.Modules;
using Platform.Infrastructure.Tables;
using Platform.Protocol;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// The host of one table-server slot (docs/THIET-KE-P6.md §5.16; the thin slice, step P6.L): its ONE switch; the order
/// of its start-up — the claim, the sweep of the slot's earlier epochs until the database counts nothing left, the mark,
/// and only then the tables and the door; the resolver's pass on its own timer; what it owes at a stop; and that a
/// fault of any of its loops, or a slot taken by another start, stops the host. The slots are scripted here
/// (<see cref="ScriptedSlots"/>) and the money and the seat registry are the fake store: what the REAL store does of a
/// sweep is its own tests' and <see cref="TableHostOnPostgresTests"/>'.
/// </summary>
public sealed class TableHostTests
{
    private const int Slot = 1;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static JsonObject Body(long command) => (JsonObject)WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(new JsonObject { ["cmd"] = command }))!;

    // ---- The switch.

    [Fact]
    public void A_host_without_the_switch_gets_nothing_of_the_tables_not_one_service()
    {
        // OFF unless set: the host is, service for service, the host it was before the tables came — no block of the tables is listed
        // (CardTableModules.Of, the one place the switch is read).
        foreach (var settings in new[] { new Dictionary<string, string?>(), new Dictionary<string, string?> { [TableHostOptions.SlotKey] = "  " } })
        {
            var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
            builder.Configuration.AddInMemoryCollection(settings);
            builder.Services.AddSingleton(TimeProvider.System);
            var before = builder.Services.ToArray();

            var blocks = CardTableModules.Of(builder.Configuration);
            builder.AddModules(blocks);

            Assert.Empty(blocks);
            Assert.Equal(before, builder.Services);
        }

        // The tables' frame, composed without the switch anyway, refuses: a composition error, never a host with half the tables.
        var refused = Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddCardTables(new ConfigurationBuilder().Build()));
        Assert.Contains(TableHostOptions.SlotKey, refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task With_the_switch_a_rounds_money_and_the_tables_seat_book_each_have_a_pool_of_their_own_and_where_a_player_stands_is_read_on_the_platforms()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [TableHostOptions.SlotKey] = "1",
            ["ConnectionStrings:Platform"] = "Host=unused.invalid;Database=platform;Username=app;Maximum Pool Size=40",
        }).Build();
        var services = new ServiceCollection().AddLogging().AddMetrics().AddSingleton(TimeProvider.System);
        services.AddSingleton(_ => Npgsql.NpgsqlDataSource.Create(configuration.GetConnectionString("Platform")!));
        services.AddSingleton<Platform.Infrastructure.Outbox.OutboxWakeUp>();
        services.AddSingleton(RetryJitter.None);
        services.AddCardTables(configuration);
        await using var provider = services.BuildServiceProvider();

        var money = provider.GetRequiredKeyedService<Npgsql.NpgsqlDataSource>(CardTableHosting.MoneyKey);
        var seatBook = provider.GetRequiredKeyedService<Npgsql.NpgsqlDataSource>(CardTableHosting.SeatBookKey);
        Assert.Equal((CardTableHosting.MoneyConnections, "gamehost-tables-money"), PoolOf(money));
        Assert.Equal((CardTableHosting.SeatBookConnections, "gamehost-tables-seat-book"), PoolOf(seatBook));
        Assert.Equal(6, CardTableHosting.MoneyConnections + CardTableHosting.SeatBookConnections);

        // The money and the slot on one store, the seat book on another, where a player stands on a third — the platform's pool.
        Assert.Same(provider.GetRequiredService<ITableMoney>(), provider.GetRequiredService<ITableSlots>());
        Assert.NotSame(provider.GetRequiredService<ITableMoney>(), provider.GetRequiredService<ISeatRegistry>());
        var standing = provider.GetRequiredKeyedService<ISeatRegistry>(CardTableHosting.StandingKey);
        Assert.NotSame(provider.GetRequiredService<ISeatRegistry>(), standing);
        Assert.Same(standing, provider.GetRequiredService<RoomServices>().Registry);

        static (int, string?) PoolOf(Npgsql.NpgsqlDataSource pool)
        {
            var settings = new Npgsql.NpgsqlConnectionStringBuilder(pool.ConnectionString);
            return (settings.MaxPoolSize, settings.ApplicationName);
        }
    }

    [Fact]
    public void With_the_switch_the_host_registers_its_tables_the_loop_that_runs_them_its_part_of_the_drain_and_the_gateways_way_in()
    {
        var services = TableBlocks(new Dictionary<string, string?>
        {
            [TableHostOptions.SlotKey] = "2",
            ["ConnectionStrings:Platform"] = "Host=unused.invalid;Database=platform;Username=app",
        });

        Assert.Equal(2, Assert.IsType<TableHostOptions>(Assert.Single(services, service => service.ServiceType == typeof(TableHostOptions)).ImplementationInstance).Slot);
        Type[] expected =
        [
            typeof(ITableMoney), typeof(ISeatRegistry), typeof(ITableSlots), typeof(IGameSwitches), typeof(ITableGame), typeof(TablePolicy), typeof(TableMetrics),
            typeof(TableClock), typeof(IRandomSource), typeof(RoundIdPool), typeof(GameSwitchCache), typeof(RegistryWriter), typeof(TableServices), typeof(TableHost),
            typeof(Microsoft.Extensions.Hosting.IHostedService), typeof(IDrainParticipant), typeof(RoomServices),
        ];
        Assert.All(expected, type => Assert.Contains(services, service => service.ServiceType == type));
    }

    /// <summary>
    /// Every host seats every version of a card game and its bots — Sunwin's Sâm Lốc (2), Mậu Binh (4), Liêng (5), Xì Tố (7) and Phỏm (8),
    /// Hitclub's and Go88's (2002, 2004, 2005, 2007, 2008) — each id once: a lobby answers only the game a client asks for, and a version no
    /// portal opens stays closed.
    /// Tiến Lên's three (Sunwin's 1, Đếm Lá 2001, Miền Nam 3001) are each on it too, with bots at Sunwin's 1 alone.
    /// </summary>
    [Fact]
    public async Task With_the_switch_every_version_of_a_card_game_and_its_bots_is_on_the_host_each_once()
    {
        var services = TableBlocks(
            new Dictionary<string, string?>
            {
                [TableHostOptions.SlotKey] = "1",
                ["ConnectionStrings:Platform"] = "Host=unused.invalid;Database=platform;Username=app",
            },
            first => first.AddLogging().AddMetrics().AddSingleton(TimeProvider.System));
        await using var provider = services.BuildServiceProvider();

        var games = provider.GetServices<ITableGame>().Select(game => game.GameId).ToList();
        var bots = provider.GetServices<Platform.GameHost.CardBots.ICardBotGame>().Select(game => game.GameId).ToList();
        Assert.Equal(games.Count, games.Distinct().Count());
        Assert.Equal(bots.Count, bots.Distinct().Count());
        int[] versions = [2, 2002, 4, 2004, 5, 2005, 7, 2007, 8, 2008];
        Assert.All(versions, id => Assert.Contains(id, games));
        Assert.All(versions, id => Assert.Contains(id, bots));
        int[] tienLen = [1, 2001, 3001];
        Assert.All(tienLen, id => Assert.Contains(id, games));
        Assert.Contains(1, bots);
        Assert.DoesNotContain(2001, bots);
        Assert.DoesNotContain(3001, bots);
    }

    /// <summary>
    /// Every card game on a host has a pool number for each of its stakes and sizes, to join and to create: the lobby answers a
    /// stake tile with one (308, 313), a bot sits with one — a game whose id the number cannot carry closed the socket of whoever
    /// tapped its tile. Each number reads back as the pool it was made of.
    /// </summary>
    [Fact]
    public async Task With_the_switch_every_card_game_on_the_host_has_a_pool_number_for_each_stake_and_size()
    {
        var services = TableBlocks(
            new Dictionary<string, string?>
            {
                [TableHostOptions.SlotKey] = "1",
                ["ConnectionStrings:Platform"] = "Host=unused.invalid;Database=platform;Username=app",
            },
            first => first.AddLogging().AddMetrics().AddSingleton(TimeProvider.System));
        await using var provider = services.BuildServiceProvider();

        var pools = (
            from game in provider.GetServices<ITableGame>()
            from stakeIndex in Enumerable.Range(0, game.Rules.Stakes.Length)
            from seats in game.Rules.TableSizes
            from createNew in (bool[])[false, true]
            select new PoolNumber(game.GameId, stakeIndex, seats, createNew)).ToList();
        Assert.Contains(pools, pool => pool.GameId == Platform.Protocol.Catte.CatteWire.CanonicalGameId);
        Assert.All(pools, pool => Assert.True(PoolNumber.TryDecode(pool.Encode(), out var read) && read == pool, $"{pool}"));
    }

    /// <summary>
    /// A host's tables speak the wire its portal chooses for its socket (WireDialects.From), read from the configuration as the socket
    /// reads it — not from the container: a host composed without the socket's services (as here) still draws its tables for its
    /// portal, and Sunwin's — no portal set, or "sunwin" — stays Sunwin's.
    /// </summary>
    [Theory]
    [InlineData(null, TableWireKind.Sunwin)]
    [InlineData("sunwin", TableWireKind.Sunwin)]
    [InlineData("hitclub", TableWireKind.GenerationB)]
    [InlineData("go88", TableWireKind.GenerationB)]
    public async Task With_the_switch_the_tables_speak_the_wire_the_hosts_portal_chooses_for_its_socket(string? portal, TableWireKind wire)
    {
        var settings = new Dictionary<string, string?>
        {
            [TableHostOptions.SlotKey] = "1",
            ["ConnectionStrings:Platform"] = "Host=unused.invalid;Database=platform;Username=app",
        };
        if (portal is not null)
        {
            settings[Platform.Infrastructure.Hosting.Portal.ConfigurationKey] = portal;
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection().AddLogging().AddMetrics().AddSingleton(TimeProvider.System);
        services.AddSingleton(_ => Npgsql.NpgsqlDataSource.Create(configuration.GetConnectionString("Platform")!));
        services.AddSingleton<Platform.Infrastructure.Outbox.OutboxWakeUp>();
        services.AddSingleton(RetryJitter.None);
        services.AddCardTables(configuration);
        await using var provider = services.BuildServiceProvider();

        Assert.Equal(wire, provider.GetRequiredService<TableServices>().Wire);
        Assert.Equal(wire, Platform.GameHost.Realtime.Dialects.SocketDialects.TablesOf(Platform.Infrastructure.Hosting.WireDialects.From(configuration)).Kind);
    }

    /// <summary>
    /// The card tables' blocks as the game host composes them (Program.cs: <see cref="CardTableModules.Of"/>, then AddModules) on a host
    /// configured with <paramref name="settings"/>, over what <paramref name="first"/> registers: the frame and every game's block.
    /// </summary>
    private static IServiceCollection TableBlocks(Dictionary<string, string?> settings, Action<IServiceCollection>? first = null)
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.Configuration.AddInMemoryCollection(settings);
        first?.Invoke(builder.Services);
        builder.AddModules(CardTableModules.Of(builder.Configuration));
        return builder.Services;
    }

    [Theory]
    [InlineData("1", 1)]
    [InlineData("9", 9)]
    public void The_switch_names_the_slot_the_host_holds(string text, int slot) =>
        Assert.Equal(slot, TableHostOptions.FromConfiguration(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [TableHostOptions.SlotKey] = text }).Build()).Slot);

    [Theory]
    [InlineData("0")]
    [InlineData("10")]
    [InlineData("-1")]
    [InlineData("1.0")]
    [InlineData("on")]
    [InlineData("true")]
    public void A_host_with_a_slot_that_is_none_dies_at_startup(string text)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [TableHostOptions.SlotKey] = text }).Build();

        // Where the host lists its blocks: it reads the switch there, before anything is composed.
        var refused = Assert.Throws<InvalidOperationException>(() => CardTableModules.Of(configuration));
        Assert.Contains(TableHostOptions.SlotKey, refused.Message, StringComparison.Ordinal);
    }

    // ---- The start-up: nobody is served before the slot is swept.

    [Fact]
    public async Task The_slot_is_claimed_swept_until_the_database_counts_nothing_left_and_marked_before_any_table_is_served()
    {
        await using var bench = new Bench();

        // The database is slow to come: two claims without an answer; a sweep that leaves two rounds playing, then none;
        // a mark without an answer.
        bench.Slots.ClaimsUnanswered = 2;
        bench.Slots.LiveRoundsLeft.Enqueue(2);
        bench.Slots.LiveRoundsLeft.Enqueue(0);
        bench.Slots.MarksUnanswered = 1;
        bench.Store.Fund(1001, 1_000_000);

        await bench.Host.StartAsync(Ct);
        await bench.AdvanceUntilAsync(() => bench.Host.Serving is not null, TimeSpan.FromSeconds(30));

        // In that order, each sent again until answered — and at every one of them the door was shut and no table existed.
        Assert.Equal(["claim", "claim", "claim", "sweep", "sweep", "mark", "mark"], bench.Slots.Calls);
        Assert.All(bench.Slots.DoorAtEachCall, door => Assert.Equal((SlotPathAnswer.HoldLogIn, false), door));
        Assert.Equal(
            [(Slot, ScriptedSlots.Epoch, new SweepNotices(TableWords.RoundVoidedByFault, TableWords.RoundUnderReview, TableWords.TableGone))],
            bench.Slots.Sweeps.Distinct());

        // Now the door is open, for the slot this host holds — and for no other.
        Assert.Equal(SlotPathAnswer.Serve, bench.Host.AnswerFor(Slot));
        Assert.Equal(SlotPathAnswer.CloseForNow, bench.Host.AnswerFor(Slot + 1));
        Assert.Equal(new SlotClaim(Slot, ScriptedSlots.Epoch, bench.Slots.Incarnation), bench.Host.Serving!.Claim);
        var joined = Assert.IsType<RoomJoin.Joined>(await bench.JoinAsync(1001));
        Assert.True(bench.Rooms.IsSeatedAt(1001, joined.Binding.TableId));
        Assert.Empty(bench.Log.Errors);
    }

    [Fact]
    public async Task Before_the_slot_is_swept_the_rooms_seat_nobody_send_nobody_back_and_end_no_row()
    {
        await using var bench = new Bench();
        bench.Slots.ClaimsUnanswered = int.MaxValue;
        bench.Store.Fund(1001, 1_000_000);
        var theirs = bench.Store.OpenTable(TableWorld.Host, LowCardPays.Id, 100, 4);
        var row = bench.Store.LeaveRow(new SeatKey(theirs, 0, 1001));
        var standing = Assert.IsType<StoreAnswer<PlayerStanding>.Done>(await bench.Store.ReadStandingAsync(1001, Ct)).Value;
        await bench.Host.StartAsync(Ct);

        // A socket on the lobby's path reaches the rooms whatever the door says. The player's row is of the start that
        // died: the sweep's to end, with what it owes the player — nobody here ends it, and nobody is told "go back".
        Assert.Equal(SlotPathAnswer.HoldLogIn, bench.Host.AnswerFor(Slot));
        Assert.Null(await bench.Rooms.LastRoomAsync(standing, Ct));
        Assert.Equal(TableWords.Busy, Assert.IsType<RoomJoin.Refused>(await bench.JoinAsync(1001)).Words);
        Assert.IsType<RoomJoin.Close>(await bench.Rooms.JoinAsync(new RoomJoinRequest(RoomIdentity.SessionOf(1001), theirs, new RecordingWatch(bench.Time)), Ct));
        Assert.Equal(RoomLeave.Left, await bench.Rooms.LeaveAsync(new RoomLeaveRequest(RoomIdentity.SessionOf(1001), null, theirs), Ct));
        Assert.False(bench.Rooms.IsSeatedAt(1001, theirs));

        Assert.Equal(row, bench.Store.OpenRowOf(new SeatKey(theirs, 0, 1001)));
        Assert.DoesNotContain(bench.Store.Calls, call => call.What is "end seat" or "open table" or "seat");
    }

    [Fact]
    public async Task A_slot_that_another_start_took_while_this_one_swept_it_fences_the_host_its_door_never_opens_and_it_never_claims_again()
    {
        await using var bench = new Bench();
        bench.Slots.MarkAnswer = false;

        await bench.Host.StartAsync(Ct);
        await StagedClock.InRealTimeAsync(() => bench.Host.Fenced, () => "The host never learnt that its slot was taken.");
        await bench.AdvanceUntilAsync(() => false, TableHost.BeatEvery * 5, assertThere: false);

        // Fenced: it holds nothing — no tables, the slot's door closed — and it stays up, claiming nothing more: a
        // restart that took the slot back would fence the start that took it, and the two would take turns for ever.
        Assert.Null(bench.Host.Serving);
        Assert.Equal(SlotPathAnswer.CloseForNow, bench.Host.AnswerFor(Slot));
        Assert.Equal(1, bench.Slots.Claims);
        Assert.False(bench.Host.ExecuteTask!.IsCompleted);
        Assert.Equal(TableWords.Busy, Assert.IsType<RoomJoin.Refused>(await bench.JoinAsync(1001)).Words);
        Assert.Contains(bench.Log.Errors, line => line.Contains("was TAKEN by another start (found by the mark", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_slot_held_by_a_process_that_lives_is_not_claimed_until_that_process_is_gone()
    {
        await using var bench = new Bench();

        // Another process holds slot 1 and beats: two colours configured for one slot, or this colour back from a crash
        // before its old self was gone. Claiming would fence a host that plays rounds.
        bench.Slots.Own = bench.Slots.Own with { Held = true, HeartbeatAge = TimeSpan.FromSeconds(1) };
        await bench.Host.StartAsync(Ct);
        await bench.AdvanceUntilAsync(() => false, TableHost.BeatEvery * 4, assertThere: false);
        Assert.Equal(0, bench.Slots.Claims);
        Assert.Equal(SlotPathAnswer.HoldLogIn, bench.Host.AnswerFor(Slot));
        Assert.Contains(bench.Log.Lines, line => line.Line.Contains("held by a process that lives", StringComparison.Ordinal));

        // Its heartbeat grows old: it died. Now the slot is claimed — and swept.
        bench.Slots.Own = bench.Slots.Own with { HeartbeatAge = TableHost.LiveWithin + TimeSpan.FromSeconds(1) };
        await bench.AdvanceUntilAsync(() => bench.Host.Serving is not null, TableHost.BeatEvery * 3);
        Assert.Equal(1, bench.Slots.Claims);
    }

    // ---- While it serves.

    [Fact]
    public async Task The_resolver_of_rounds_in_doubt_takes_its_pass_every_fifteen_seconds_with_the_stores_grace_and_the_two_sentences()
    {
        await using var bench = new Bench();
        await bench.OpenAsync();
        Assert.Empty(bench.Slots.Resolves);

        await bench.AdvanceUntilAsync(() => bench.Slots.Resolves.Count >= 2, TableHost.ResolveEvery * 3);

        Assert.All(bench.Slots.Resolves, pass => Assert.Equal((CardTableStore.DoubtGrace, TableWords.RoundVoidedByFault, TableWords.RoundUnderReview), pass));
        Assert.Equal(TimeSpan.FromSeconds(60), CardTableStore.DoubtGrace);
    }

    [Fact]
    public async Task A_round_left_in_doubt_at_a_table_that_closed_is_voided_by_the_hosts_own_resolver_without_a_restart()
    {
        await using var bench = new Bench();
        await bench.OpenAsync();
        var (owner, guest, tableId) = await bench.RoundAsync();
        var round = bench.Store.Rounds.Single();

        // The round's settlement throws: nobody knows whether it committed. The table closes and voids nothing.
        bench.Store.Script("settle", Scripted.Throws);
        await bench.AdvanceUntilAsync(() => bench.Host.Serving!.Directory.Find(tableId) is null, LowCardPays.TableClock + TimeSpan.FromSeconds(2));
        Assert.Equal(CardRoundStatus.Playing, bench.Store.StatusOf(round));
        Assert.Equal((TableWords.RoundUnderReview, TableWords.RoundUnderReview), (owner.LeaveWords, guest.LeaveWords));

        // Past the store's grace the host's resolver ends it: every hold is back, and each seat has the words to read.
        await bench.AdvanceUntilAsync(() => bench.Store.StatusOf(round) == CardRoundStatus.Voided, CardTableStore.DoubtGrace + (TableHost.ResolveEvery * 2));
        Assert.Equal((1_000_000, 0, 1_000_000, 0), (bench.Store.MainOf(1001), bench.Store.StackOf(1001), bench.Store.MainOf(1002), bench.Store.StackOf(1002)));
        Assert.Equal([(1001L, TableWords.RoundVoidedByFault), (1002L, TableWords.RoundVoidedByFault)], bench.Store.Notices);
        Assert.Equal(1, bench.Meter.Sum("tables.doubt.swept", "voided"));
    }

    [Fact]
    public async Task A_heartbeat_that_finds_the_slot_taken_stops_every_table_where_it_is_voiding_nothing_and_the_host_takes_no_seat_again()
    {
        await using var bench = new Bench();
        await bench.OpenAsync();
        var (_, _, tableId) = await bench.RoundAsync();
        var round = bench.Store.Rounds.Single();

        // Another start took the slot; this host learns it at its next beat — not at the round's next money call.
        bench.Slots.Taken = true;
        await bench.AdvanceUntilAsync(() => bench.Host.Fenced, TableHost.BeatEvery * 2);

        Assert.Null(bench.Host.Serving);
        Assert.Equal(CardRoundStatus.Playing, bench.Store.StatusOf(round));
        Assert.DoesNotContain(bench.Store.Calls, call => call.What is "void" or "settle");
        Assert.Equal(SlotPathAnswer.CloseForNow, bench.Host.AnswerFor(Slot));
        Assert.False(bench.Rooms.IsSeatedAt(1001, tableId));
        Assert.Equal(TableWords.Busy, Assert.IsType<RoomJoin.Refused>(await bench.JoinAsync(1003)).Words);

        // Past the round's own clock: its table stopped where it was — nothing settled, nothing voided.
        await bench.AdvanceUntilAsync(() => false, LowCardPays.TableClock + TimeSpan.FromSeconds(2), assertThere: false);
        Assert.Equal(CardRoundStatus.Playing, bench.Store.StatusOf(round));
        Assert.DoesNotContain(bench.Store.Calls, call => call.What is "void" or "settle");
        Assert.Equal(1, bench.Slots.Claims);
        Assert.False(bench.Host.ExecuteTask!.IsCompleted);
    }

    [Fact]
    public async Task A_table_whose_money_call_finds_the_slot_taken_fences_the_host_at_the_resolvers_next_period()
    {
        await using var bench = new Bench();
        await bench.OpenAsync();
        await bench.RoundAsync();

        // Another start took the slot; the heartbeat has not said so yet. The round's settlement finds the fence.
        bench.Store.Fence();
        await bench.AdvanceUntilAsync(() => bench.Host.Fenced, LowCardPays.TableClock + TableHost.ResolveEvery + TimeSpan.FromSeconds(2));
        Assert.DoesNotContain(bench.Store.Calls, call => call.What == "void");
        Assert.False(bench.Host.ExecuteTask!.IsCompleted);
    }

    // ---- What the slot is meant to do: serving, stopped, retiring.

    [Fact]
    public async Task A_colour_whose_slot_does_not_serve_yet_takes_no_new_seat_until_the_switch_makes_it_serve()
    {
        await using var bench = new Bench();
        bench.Slots.State = SlotState.Stopped;
        await bench.OpenAsync();

        // Swept and ready — the deploy waits for that — and nobody sits here before the switch.
        Assert.Equal(SlotPathAnswer.Serve, bench.Host.AnswerFor(Slot));
        Assert.Equal(TableWords.Busy, Assert.IsType<RoomJoin.Refused>(await bench.JoinAsync(1001)).Words);

        bench.Slots.State = SlotState.Serving;
        await bench.AdvanceUntilAsync(() => bench.Host.TakesNewSeats, TableHost.BeatEvery * 2);
        Assert.IsType<RoomJoin.Joined>(await bench.JoinAsync(1001));
    }

    [Fact]
    public async Task A_tap_sent_here_by_the_switch_before_the_next_beat_asks_the_slot_at_once_and_sits_rather_than_reading_busy()
    {
        // The window behind CI's red of deploy 3b: the lobby sends a tap to the slot the database says serves (its read is a
        // second old at most), and this host learns of the switch at its next beat — up to two seconds later. A tap in
        // between asks the slot at once: never "busy" for a switch the database has made.
        await using var bench = new Bench();
        bench.Slots.State = SlotState.Stopped;
        await bench.OpenAsync();
        await bench.AdvanceUntilAsync(() => bench.Slots.Beats >= 2, TableHost.BeatEvery * 2);
        Assert.False(bench.Host.TakesNewSeats);

        // The switch. The clock does not move: no beat comes by itself.
        bench.Slots.State = SlotState.Serving;
        var beats = bench.Slots.Beats;
        Assert.IsType<RoomJoin.Joined>(await bench.JoinAsync(1001));
        Assert.Equal(beats + 1, bench.Slots.Beats);

        // A slot that still does not serve is asked once, and the tap reads "busy" as before.
        bench.Slots.State = SlotState.Stopped;
        await bench.AdvanceUntilAsync(() => !bench.Host.TakesNewSeats, TableHost.BeatEvery * 2);
        beats = bench.Slots.Beats;
        Assert.Equal(TableWords.Busy, Assert.IsType<RoomJoin.Refused>(await bench.JoinAsync(1002)).Words);
        Assert.Equal(beats + 1, bench.Slots.Beats);
    }

    [Fact]
    public async Task A_retiring_slot_plays_its_round_out_settles_it_closes_each_table_with_the_words_of_an_upgrade_and_says_it_has_stopped()
    {
        await using var bench = new Bench();
        await bench.OpenAsync();
        var (owner, guest, playing) = await bench.RoundAsync();
        var waitingAt = Assert.IsType<RoomJoin.Joined>(await bench.JoinAsync(1003, createNew: true));
        var round = bench.Store.Rounds.Single();

        // The deploy's switch: this slot retires, with ten minutes before its limit. (The database will not answer the
        // closing of a table's row twice: the writer sends it again after its pauses.)
        bench.Store.RegistryFails("close table", times: 2);
        bench.Slots.State = SlotState.Retiring;
        await bench.AdvanceUntilAsync(() => bench.Host.Serving!.Directory.Find(waitingAt.Binding.TableId) is null, TableHost.BeatEvery * 2);

        // At once: no new seat, and the waiting table is closed. The round in play is NOT touched.
        Assert.Equal(TableWords.Busy, Assert.IsType<RoomJoin.Refused>(await bench.JoinAsync(1004)).Words);
        Assert.Equal(CardRoundStatus.Playing, bench.Store.StatusOf(round));
        Assert.Equal(0, bench.Slots.Stops);

        // The round plays out: the table's clock ends it, it is SETTLED, its result is shown — and then the table
        // closes, each seat reading why. No round was voided.
        await bench.AdvanceUntilAsync(() => bench.Host.Serving!.Directory.Count == 0, LowCardPays.TableClock + LowCardPays.ResultPhaseOf(1) + TimeSpan.FromSeconds(4));
        Assert.Equal(CardRoundStatus.Settled, bench.Store.StatusOf(round));
        Assert.Single(owner.Watch.Of(LowCardPays.Result));
        Assert.Equal((TableWords.Upgraded, TableWords.Upgraded), (owner.LeaveWords, guest.LeaveWords));
        Assert.DoesNotContain(bench.Store.Calls, call => call.What == "void");

        // Every row written, no table left: the slot is marked stopped — what the deploy waits for to stop this colour.
        // (The database did not answer the closing of the last table's row at first: not before it is written.)
        await bench.AdvanceUntilAsync(() => bench.Slots.Stops == 1, TableHost.BeatEvery * 2);
        Assert.True(bench.Writer.Queued == 0, "The slot was marked stopped before its rows were written.");
        Assert.Equal(0, bench.Store.OpenSeats);
        Assert.False(bench.Store.TableIsOpen(playing) || bench.Store.TableIsOpen(waitingAt.Binding.TableId));
    }

    [Fact]
    public async Task A_slot_marked_stopped_waits_for_the_last_row_its_tables_handed_over()
    {
        await using var bench = new Bench();
        await bench.OpenAsync();
        var joined = Assert.IsType<RoomJoin.Joined>(await bench.JoinAsync(1001));

        // The waiting table closes at the first beat of the retirement — while the seat book does not answer: its rows wait
        // in the writer, and beat after beat the slot is not marked stopped.
        bench.Store.RegistryUnavailable = true;
        bench.Slots.State = SlotState.Retiring;
        await bench.AdvanceUntilAsync(() => bench.Host.Serving!.Directory.Count == 0, TableHost.BeatEvery * 2);
        await bench.AdvanceUntilAsync(() => false, TableHost.BeatEvery * 3, assertThere: false);
        Assert.True(bench.Writer.Queued > 0 && bench.Store.TableIsOpen(joined.Binding.TableId));
        Assert.Equal(0, bench.Slots.Stops);

        bench.Store.RegistryUnavailable = false;
        await bench.AdvanceUntilAsync(() => bench.Slots.Stops == 1, TableHost.RetryMost * 3);
        Assert.False(bench.Store.TableIsOpen(joined.Binding.TableId));
    }

    [Fact]
    public async Task A_colour_restarted_while_its_slot_retires_takes_no_new_seat_and_says_its_slot_has_stopped()
    {
        // A crash during a deploy's wait: the restart claims the slot, sweeps what the dead process left, and finds the
        // slot retiring — nobody is seated here again, not even before its first beat with tables.
        await using var bench = new Bench();
        bench.Slots.State = SlotState.Retiring;
        bench.Slots.BeatsHeld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await bench.OpenAsync();
        Assert.Equal(TableWords.Busy, Assert.IsType<RoomJoin.Refused>(await bench.JoinAsync(1001)).Words);

        bench.Slots.BeatsHeld.SetResult();
        await bench.AdvanceUntilAsync(() => bench.Slots.Stops == 1, TableHost.BeatEvery * 2);
    }

    [Fact]
    public async Task A_slot_switched_back_to_while_it_retires_serves_again_and_its_round_in_play_keeps_its_table()
    {
        // Review rs2, M2: the new colour died mid-retirement and the operator switched back to this slot (design §4.4
        // step 3, VAN-HANH §16). It must take seats again — and a table whose round was playing must not close at the end
        // of its result phase as a retiring table's would.
        await using var bench = new Bench();
        await bench.OpenAsync();
        var (owner, guest, playing) = await bench.RoundAsync();

        bench.Slots.State = SlotState.Retiring;
        await bench.AdvanceUntilAsync(() => !bench.Host.TakesNewSeats && bench.Slots.Beats >= 2, TableHost.BeatEvery * 2);
        Assert.Equal(TableWords.Busy, Assert.IsType<RoomJoin.Refused>(await bench.JoinAsync(1003)).Words);

        bench.Slots.State = SlotState.Serving;
        await bench.AdvanceUntilAsync(() => bench.Host.TakesNewSeats, TableHost.BeatEvery * 2);
        var again = await bench.JoinAsync(1003, createNew: true);
        Assert.True(again is RoomJoin.Joined, $"The join after the switch back read {again}.");

        // The round plays out and its result is shown — and its table stays: both seats are still there to play on.
        await bench.AdvanceUntilAsync(() => owner.Watch.Of(LowCardPays.Result).Count == 1, LowCardPays.TableClock + TimeSpan.FromSeconds(2));
        await bench.AdvanceUntilAsync(() => false, LowCardPays.ResultPhaseOf(1) + TimeSpan.FromSeconds(2), assertThere: false);
        Assert.NotNull(bench.Host.Serving!.Directory.Find(playing));
        Assert.Equal((null, null), (owner.LeaveWords, guest.LeaveWords));
        Assert.Equal(0, bench.Slots.Stops);
    }

    [Fact]
    public async Task A_retiring_slot_past_its_limit_voids_and_refunds_the_rounds_still_running_with_the_words_of_an_upgrade()
    {
        await using var bench = new Bench();
        await bench.OpenAsync();
        var (owner, guest, _) = await bench.RoundAsync();
        var round = bench.Store.Rounds.Single();

        bench.Slots.State = SlotState.Retiring;
        bench.Slots.RetireIn = TimeSpan.Zero;
        await bench.AdvanceUntilAsync(() => bench.Store.StatusOf(round) == CardRoundStatus.Voided, TableHost.BeatEvery * 2);

        Assert.Equal(VoidReason.RetireLimit, bench.Store.VoidReasonOf(round));
        Assert.Equal((1_000_000, 0, 1_000_000, 0), (bench.Store.MainOf(1001), bench.Store.StackOf(1001), bench.Store.MainOf(1002), bench.Store.StackOf(1002)));
        await bench.QuietAsync(owner.Binding.TableId);
        Assert.Equal((TableWords.RoundVoidedForUpgrade, TableWords.RoundVoidedForUpgrade), (owner.LeaveWords, guest.LeaveWords));
        await bench.AdvanceUntilAsync(() => bench.Slots.Stops == 1, TableHost.BeatEvery * 2);
    }

    [Fact]
    public async Task A_table_an_operator_asked_to_close_closes_at_the_next_heartbeat()
    {
        await using var bench = new Bench();
        await bench.OpenAsync();
        var joined = Assert.IsType<RoomJoin.Joined>(await bench.JoinAsync(1001));

        bench.Slots.TablesToClose = [joined.Binding.TableId];
        await bench.AdvanceUntilAsync(() => bench.Host.Serving!.Directory.Find(joined.Binding.TableId) is null, TableHost.BeatEvery * 2);
        // The table is gone from memory first; its seat rows are ended by the registry writer after it, on its own loop.
        await bench.AdvanceUntilAsync(() => !bench.Store.HasOpenSeat(1001), TableHost.BeatEvery * 2);
    }

    // ---- The other slot: its path, and a login sent back to it.

    [Theory]
    [InlineData(true, true, (int)SlotPathAnswer.CloseForNow)]
    [InlineData(false, true, (int)SlotPathAnswer.ServeWithoutTables)]
    [InlineData(false, false, (int)SlotPathAnswer.HoldLogIn)]
    public async Task A_socket_on_the_other_slots_path_is_met_as_that_slot_was_read_a_second_ago(bool held, bool swept, int answer)
    {
        await using var bench = new Bench();
        bench.Slots.Other = bench.Slots.Other with { Held = held, Swept = swept };
        await bench.OpenAsync();
        await bench.AdvanceUntilAsync(() => bench.Host.AnswerFor(2) == (SlotPathAnswer)answer, TableHost.SlotsEvery * 2);
    }

    [Fact]
    public async Task A_login_is_sent_back_to_a_seat_on_the_other_slot_only_while_that_slot_lives_and_is_swept()
    {
        await using var bench = new Bench();
        await bench.OpenAsync();
        bench.Store.Fund(1001, 1_000_000);
        var theirs = bench.Store.OpenTable(new SlotClaim(2, 4, Guid.NewGuid()), LowCardPays.Id, 100, 2);
        bench.Store.LeaveRow(new SeatKey(theirs, 0, 1001));
        var standing = Assert.IsType<StoreAnswer<PlayerStanding>.Done>(await bench.Store.ReadStandingAsync(1001, Ct)).Value;
        var seat = standing with { Seat = standing.Seat! with { Slot = 2, TableEpoch = 4 } };

        Assert.Equal(new TableLastRoom(theirs, 2, LowCardPays.Id), await bench.Rooms.LastRoomAsync(seat, Ct));

        // The other colour stops beating: its seats are not sent back to — and its row is not this host's to end.
        bench.Slots.Other = bench.Slots.Other with { HeartbeatAge = TableHost.LiveWithin + TimeSpan.FromSeconds(1) };
        await bench.AdvanceUntilAsync(() => false, TableHost.SlotsEvery * 2, assertThere: false);
        Assert.Null(await bench.Rooms.LastRoomAsync(seat, Ct));
        Assert.True(bench.Store.HasOpenSeat(1001));
    }

    [Fact]
    public async Task A_registry_writer_that_dies_stops_the_host()
    {
        await using var bench = new Bench();
        await bench.OpenAsync();
        var joined = Assert.IsType<RoomJoin.Joined>(await bench.JoinAsync(1001));

        // The seat registry throws — what the contract says it never does. The seat given up is gone from memory and
        // stays open in the database: a host that went on would shut its players out of every table for good.
        bench.Registry.EndSeatThrows = new InvalidOperationException("the data source was disposed");
        Assert.Equal(RoomLeave.Left, await bench.Rooms.LeaveAsync(new RoomLeaveRequest(RoomIdentity.SessionOf(1001), joined.Binding, joined.Binding.TableId), Ct));

        var fault = await Assert.ThrowsAsync<InvalidOperationException>(() => bench.Host.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(15), Ct));
        Assert.Equal("the data source was disposed", fault.Message);
        Assert.Contains(bench.Log.Errors, line => line.Contains("registry writer stopped", StringComparison.Ordinal));
    }

    // ---- The stop.

    [Fact]
    public async Task At_a_stop_a_round_still_running_is_voided_every_table_is_closed_and_every_row_is_written_before_the_drain_returns()
    {
        await using var bench = new Bench();
        await bench.OpenAsync();
        var (owner, guest, tableId) = await bench.RoundAsync();
        var waiting = Assert.IsType<RoomJoin.Joined>(await bench.JoinAsync(1003, createNew: true));
        var round = bench.Store.Rounds.Single();
        Assert.Equal((100, 100), (bench.Store.StackOf(1001), bench.Store.StackOf(1002)));

        await bench.Host.DrainAsync(Ct).WaitAsync(TimeSpan.FromSeconds(30), Ct);

        // The money first: the round is voided, every hold is back — and the seats read words that say so.
        Assert.Equal((CardRoundStatus.Voided, VoidReason.Stop), (bench.Store.StatusOf(round), bench.Store.VoidReasonOf(round)));
        Assert.Equal((1_000_000, 0, 1_000_000, 0), (bench.Store.MainOf(1001), bench.Store.StackOf(1001), bench.Store.MainOf(1002), bench.Store.StackOf(1002)));
        Assert.Equal((TableWords.RoundVoidedByFault, TableWords.RoundVoidedByFault), (owner.LeaveWords, guest.LeaveWords));

        // Then the book, WRITTEN when the drain returns: no seat's row is open, no table's.
        Assert.Equal(0, bench.Store.OpenSeats);
        Assert.False(bench.Store.TableIsOpen(tableId) || bench.Store.TableIsOpen(waiting.Binding.TableId));
        Assert.Equal(0, bench.Writer.Queued);
        Assert.Equal(TableWords.Busy, Assert.IsType<RoomJoin.Refused>(await bench.JoinAsync(1004)).Words);

        // And the slot is released: held by nobody, swept — a page still on its path goes back to the table list.
        Assert.Equal(1, bench.Slots.Releases);
        Assert.Empty(bench.Log.Errors);
    }

    [Fact]
    public async Task A_slot_with_a_round_left_in_doubt_is_not_released_at_the_stop_and_the_drain_ends_all_the_same()
    {
        await using var bench = new Bench();
        await bench.OpenAsync();
        bench.Slots.ReleaseThrows = new InvalidOperationException("1 round of its claim is still playing");

        await bench.Host.DrainAsync(Ct).WaitAsync(TimeSpan.FromSeconds(30), Ct);

        Assert.Equal(1, bench.Slots.Releases);
        Assert.Contains(bench.Log.Lines, line => line.Line.Contains("not released", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_drain_returns_only_once_the_book_is_written_however_long_the_database_takes_to_answer()
    {
        await using var bench = new Bench();
        await bench.OpenAsync();
        var joined = Assert.IsType<RoomJoin.Joined>(await bench.JoinAsync(1001));

        // The seat registry does not answer the ending of a seat, twice: the writer sends it again after its pauses.
        bench.Store.RegistryFails("end seat", times: 2);
        var drain = bench.Host.DrainAsync(Ct);
        await StagedClock.InRealTimeAsync(() => bench.Store.Calls.Count(call => call.What == "end seat") == 1, () => "The seat was never handed to the writer.");
        await Task.Delay(50, Ct);
        Assert.False(drain.IsCompleted);
        Assert.True(bench.Store.HasOpenSeat(1001));

        await bench.AdvanceUntilAsync(() => drain.IsCompleted, TableHost.RetryMost * 2);
        await drain;
        Assert.False(bench.Store.HasOpenSeat(1001) || bench.Store.TableIsOpen(joined.Binding.TableId));
    }

    [Fact]
    public async Task A_host_told_to_stop_while_its_slot_is_swept_opens_no_door_afterwards()
    {
        await using var bench = new Bench();
        bench.Slots.MarksUnanswered = 1;
        await bench.Host.StartAsync(Ct);
        await StagedClock.InRealTimeAsync(() => bench.Slots.Calls.Contains("mark"), () => "The slot was never swept.");

        await bench.Host.DrainAsync(Ct);
        bench.Time.Advance(TableHost.RetryMost);
        await StagedClock.InRealTimeAsync(() => bench.Slots.Calls.Count(call => call == "mark") == 2, () => "The mark was never sent again.");
        await Task.Delay(50, Ct);

        Assert.Null(bench.Host.Serving);
        Assert.Equal(SlotPathAnswer.HoldLogIn, bench.Host.AnswerFor(Slot));
    }

    // ---- The games' switches at the way in (the root lead's package A, 2026-12-15).

    /// <summary>
    /// A host whose every read of the games' switches fails from its start has read none of them open: to it every game is closed
    /// (<see cref="GameSwitchCache"/>: a game never read is closed; a brake that fails, closes). A join of a pool is refused with the
    /// closed game's words before anything is read, kept or written: no standing read, no table opened, no seat. Once the switch is
    /// read open the same join seats; once it is read closed again, a booking of that table, a join of the pool and the booking of a
    /// pool are refused alike — while the player already seated there comes back to its seat and books its own table as before.
    /// </summary>
    [Fact]
    public async Task A_game_whose_switch_the_host_never_read_open_books_and_seats_nobody_new_and_a_seat_already_taken_keeps_its_way_back()
    {
        await using var bench = new Bench();
        bench.Switches.Throws = new TimeoutException("no answer");
        await bench.OpenAsync();
        await bench.AdvanceUntilAsync(() => bench.Host.TakesNewSeats, TableHost.BeatEvery * 2);
        var calls = bench.Store.Calls.Count;

        Assert.Equal(TableWords.GameClosed, Assert.IsType<RoomJoin.Refused>(await bench.JoinAsync(1001)).Words);
        Assert.DoesNotContain(bench.Store.Calls.Skip(calls), call => call.What is "standing" or "open table" or "seat");
        Assert.Equal(0, bench.Host.Serving!.Directory.Count);

        // The database answers again: the switch is read open, and the same join seats.
        bench.Switches.Throws = null;
        await bench.AdvanceUntilAsync(() => bench.Cache.IsOpen(LowCardPays.Id), GameSwitchCache.Period * 3);
        var seated = Assert.IsType<RoomJoin.Joined>(await bench.JoinAsync(1001));
        var tableId = seated.Binding.TableId;

        // While the game is open, 1004 books the table's other place.
        bench.Store.Fund(1004, 1_000_000);
        var booked = RoomIdentity.SessionOf(1004);
        Assert.IsType<RoomBooking.Booked>(await bench.Rooms.BookAsync(new RoomBookRequest(booked, tableId), Ct));
        await bench.QuietAsync(tableId);
        Assert.Equal([1004L], bench.Host.Serving!.Directory.Find(tableId)!.Glance.Reserved);

        // The operator closes the game: read closed, it books and seats nobody new — the place booked before it closed is
        // refused at its JoinRoom and given back.
        bench.Switches.Open[LowCardPays.Id] = false;
        await bench.AdvanceUntilAsync(() => !bench.Cache.IsOpen(LowCardPays.Id), GameSwitchCache.Period * 3);
        calls = bench.Store.Calls.Count;
        Assert.Equal(TableWords.GameClosed, Assert.IsType<RoomJoin.Refused>(
            await Task.Run(() => bench.Rooms.JoinAsync(new RoomJoinRequest(booked, tableId, new RecordingWatch(bench.Time)), Ct).AsTask(), Ct)).Words);
        await bench.QuietAsync(tableId);
        bench.Store.Fund(1002, 1_000_000);
        var other = RoomIdentity.SessionOf(1002);
        Assert.Equal(TableWords.GameClosed, Assert.IsType<RoomBooking.Refused>(await bench.Rooms.BookAsync(new RoomBookRequest(other, tableId), Ct)).Words);
        Assert.Equal(TableWords.GameClosed, Assert.IsType<RoomJoin.Refused>(await bench.JoinAsync(1002)).Words);
        Assert.Equal(TableWords.GameClosed, Assert.IsType<RoomJoin.Refused>(await bench.JoinAsync(1003, createNew: true)).Words);
        Assert.DoesNotContain(bench.Store.Calls.Skip(calls), call => call.What is "standing" or "open table" or "seat");
        Assert.Equal(1, bench.Host.Serving!.Directory.Count);
        Assert.Empty(bench.Host.Serving.Directory.Find(tableId)!.Glance.Reserved);

        // The seated player: its booking of its own table is "booked" as it is, its join by the table's id a join back.
        var own = RoomIdentity.SessionOf(1001);
        Assert.IsType<RoomBooking.Booked>(await bench.Rooms.BookAsync(new RoomBookRequest(own, tableId), Ct));
        Assert.Equal(tableId, Assert.IsType<RoomJoin.Joined>(
            await Task.Run(() => bench.Rooms.JoinAsync(new RoomJoinRequest(own, tableId, new RecordingWatch(bench.Time)), Ct).AsTask(), Ct)).Binding.TableId);
    }

    // ---- The games' switches as the host reads them.

    [Fact]
    public async Task A_games_switch_is_closed_until_it_was_read_open_and_a_read_that_fails_changes_nothing_within_its_bound()
    {
        var switches = new ScriptedSwitches();
        var log = new RecordingLogger();
        var cache = new GameSwitchCache(switches, [LowCardPays.Id, TakeTurns.Id], TimeProvider.System, log);
        Assert.False(cache.IsOpen(LowCardPays.Id));

        // One game open, the other without a row: a game that has none opens nothing.
        switches.Open[LowCardPays.Id] = true;
        await cache.ReadAsync(Ct);
        Assert.Equal((true, false), (cache.IsOpen(LowCardPays.Id), cache.IsOpen(TakeTurns.Id)));

        // The database is away for three reads, within GameSwitchCache.StaleAfter: what the host knew stands, and it says so at the
        // first and the second (past the bound, the game closes: GameSwitchCacheTests).
        switches.Throws = new TimeoutException("no answer");
        for (var read = 0; read < 3; read++)
        {
            await cache.ReadAsync(Ct);
        }

        Assert.True(cache.IsOpen(LowCardPays.Id));
        Assert.Equal(2, log.Lines.Count(line => line.Line.Contains($"switch of game {LowCardPays.Id}", StringComparison.Ordinal)));
        Assert.DoesNotContain(log.Lines, line => line.Line.Contains("no answer", StringComparison.Ordinal));

        // The operator closes the game; the database is back.
        switches.Throws = null;
        switches.Open[LowCardPays.Id] = false;
        await cache.ReadAsync(Ct);
        Assert.False(cache.IsOpen(LowCardPays.Id));
    }

    /// <summary>The seat registry of the fake store — which throws from its ending of a seat when a test says so.</summary>
    private sealed class ThrowingRegistry(FakeTableStore store) : ISeatRegistry
    {
        public Exception? EndSeatThrows { get; set; }

        public Task<TableOpening> OpenTableAsync(SlotClaim claim, int gameId, long stake, int seats, CancellationToken cancellationToken) =>
            store.OpenTableAsync(claim, gameId, stake, seats, cancellationToken);

        public Task<Seating> SeatAsync(SlotClaim claim, SeatKey seat, CancellationToken cancellationToken) => store.SeatAsync(claim, seat, cancellationToken);

        public Task<StoreAnswer<bool>> EndSeatAsync(long seatRowId, CancellationToken cancellationToken) =>
            EndSeatThrows is { } fault ? Task.FromException<StoreAnswer<bool>>(fault) : store.EndSeatAsync(seatRowId, cancellationToken);

        public Task<StoreAnswer<bool>> CloseTableAsync(long tableId, CancellationToken cancellationToken) => store.CloseTableAsync(tableId, cancellationToken);

        public Task<StoreAnswer<long>> RecordReportAsync(TableReport report, CancellationToken cancellationToken) => store.RecordReportAsync(report, cancellationToken);

        public Task<StoreAnswer<PlayerStanding>> ReadStandingAsync(long playerId, CancellationToken cancellationToken) => store.ReadStandingAsync(playerId, cancellationToken);

        public Task<StoreAnswer<int>> MarkNoticesShownAsync(ImmutableArray<long> noticeIds, CancellationToken cancellationToken) =>
            store.MarkNoticesShownAsync(noticeIds, cancellationToken);

        public Task<StoreAnswer<ImmutableArray<PoolCount>>> ReadPoolsAsync(int gameId, CancellationToken cancellationToken) => store.ReadPoolsAsync(gameId, cancellationToken);

        public Task<StoreAnswer<ImmutableArray<TableCount>>> ReadTablesAsync(int gameId, CancellationToken cancellationToken) => store.ReadTablesAsync(gameId, cancellationToken);
    }

    /// <summary>
    /// The host of slot 1 as the composition root builds it, by hand: the frame's parts over the fake store, the REAL
    /// registry writer, the slots scripted, the toy games — its loops running, on a clock the test moves.
    /// </summary>
    private sealed class Bench : IAsyncDisposable
    {
        private readonly TestMeters _meters = new();

        public Bench()
        {
            Store = new FakeTableStore(Time);
            Registry = new ThrowingRegistry(Store);
            Slots = new ScriptedSlots(Store) { Door = () => (Host!.AnswerFor(Slot), Store.Calls.Any(call => call.What == "open table")) };
            var metrics = new TableMetrics(_meters);
            Meter = new MeterRecorder(metrics.Meter);
            Switches.Open[LowCardPays.Id] = true;
            Switches.Open[TakeTurns.Id] = true;
            ITableGame[] games = [new LowCardPays(), new TakeTurns()];
            var cache = Cache = new GameSwitchCache(Switches, games.Select(game => game.GameId), Time, Log);
            Writer = new RegistryWriter(Registry, row => Host!.HeldAs(row), RetryJitter.None, Time, TablePolicy.Default, metrics, Log);
            var services = new TableServices(
                Store, new RoundIdPool(Store, RetryJitter.None, Time, Log), new TableClock(Time), new ScriptedRandom(7, 3, 11, 5), Writer, RetryJitter.None, Time,
                TablePolicy.Default, metrics, Log)
            {
                Wire = global::Platform.Protocol.Tables.TableWireKind.Sunwin,
                ChatLine = Platform.GameHost.Games.TaiXiu.TaiXiuChatCommand.Line,
                GameIsOpen = cache.IsOpen,
            };
            Host = new TableHost(Slot, Slots, Slots, Registry, services, Writer, cache, games, Log);
            Rooms = new TableHostRooms(Host);
        }

        public StagedClock Time { get; } = new(new DateTimeOffset(2026, 10, 11, 9, 0, 0, TimeSpan.Zero));

        public FakeTableStore Store { get; }

        public ThrowingRegistry Registry { get; }

        public ScriptedSlots Slots { get; }

        public RecordingLogger Log { get; } = new();

        public MeterRecorder Meter { get; }

        public RegistryWriter Writer { get; }

        public TableHost Host { get; }

        public TableHostRooms Rooms { get; }

        /// <summary>The games' switches as the test sets them: both toy games open, unless it says otherwise before <see cref="OpenAsync"/>.</summary>
        public ScriptedSwitches Switches { get; } = new();

        /// <summary>The host's own read of the switches, every <see cref="GameSwitchCache.Period"/>: what a booking and a new seat are let in on.</summary>
        public GameSwitchCache Cache { get; }

        /// <summary>
        /// The host starts and its slot is swept: the door is open — and the host has read both games' switches once, unless the
        /// test made every read of them fail.
        /// </summary>
        public async Task OpenAsync()
        {
            await Host.StartAsync(Ct);
            await StagedClock.InRealTimeAsync(() => Host.Serving is not null, () => "The slot's door never opened.");
            await StagedClock.InRealTimeAsync(
                () => Switches.Throws is not null || (Answered(LowCardPays.Id) && Answered(TakeTurns.Id)), () => "The host never read the games' switches.");
        }

        // A read of the game's switch has answered: open, or closed (GameSwitchCache.ReadClosed replaced Known).
        private bool Answered(int gameId) => Cache.IsOpen(gameId) || Cache.ReadClosed(gameId);

        /// <summary>A JoinRoom into the pool of the toy game, as a socket's work loop passes it on.</summary>
        public async Task<RoomJoin> JoinAsync(long playerId, bool createNew = false)
        {
            Store.Fund(playerId, 1_000_000);
            var request = new RoomJoinRequest(RoomIdentity.SessionOf(playerId), TableBench.Pool(LowCardPays.Id, seats: 2, createNew), new RecordingWatch(Time));
            return await Task.Run(() => Rooms.JoinAsync(request, Ct).AsTask(), Ct);
        }

        /// <summary>Two players at a table of two, the guest ready, the owner's start: a round is dealt and its holds are taken.</summary>
        public async Task<(TestSeat Owner, TestSeat Guest, long TableId)> RoundAsync()
        {
            var owner = await SeatAsync(1001);
            var guest = await SeatAsync(1002);
            Assert.Equal(owner.Binding.TableId, guest.Binding.TableId);
            Rooms.Command(guest.Binding, TableWire.Ready, Body(TableWire.Ready));
            await QuietAsync(owner.Binding.TableId);
            Rooms.Command(owner.Binding, TableWire.Ready, Body(TableWire.Ready));
            await QuietAsync(owner.Binding.TableId);
            Assert.True(guest.Watch.Of(LowCardPays.Hand).Count == 1 && owner.Watch.Of(LowCardPays.Hand).Count == 1, "No round was dealt.");
            return (owner, guest, owner.Binding.TableId);
        }

        /// <summary>Until the table has nothing waiting or in hand — or is gone: only then is a seat's watch read (the table's loop writes it).</summary>
        public Task QuietAsync(long tableId) =>
            StagedClock.InRealTimeAsync(() => Host.Serving!.Directory.Find(tableId) is null or { Idle: true }, () => "The table never came to rest.");

        /// <summary>
        /// Moves the clock in small steps until <paramref name="there"/>, <paramref name="limit"/> of the clock at the
        /// most: the host's loops sleep on the clock one after the other, each registering its sleep a moment after
        /// the last one ended. Nothing is asserted of how many steps it took beyond the limit.
        /// </summary>
        /// <param name="assertThere">False: only let the clock run that long.</param>
        public async Task AdvanceUntilAsync(Func<bool> there, TimeSpan limit, bool assertThere = true)
        {
            var step = TimeSpan.FromMilliseconds(100);
            for (var moved = TimeSpan.Zero; !there() && moved < limit; moved += step)
            {
                Time.Advance(step);
                await Task.Delay(2, Ct);
            }

            if (assertThere)
            {
                await StagedClock.InRealTimeAsync(there, () => $"Not there within {limit} of the clock. The slots were asked: {string.Join(' ', Slots.Calls)}.");
            }
        }

        public async ValueTask DisposeAsync()
        {
            await Host.DisposeAsync();
            Meter.Dispose();
            _meters.Dispose();
        }

        private async Task<TestSeat> SeatAsync(long playerId)
        {
            Store.Fund(playerId, 1_000_000);
            var session = RoomIdentity.SessionOf(playerId);
            var watch = new RecordingWatch(Time);
            var joined = Assert.IsType<RoomJoin.Joined>(await Task.Run(() => Rooms.JoinAsync(new RoomJoinRequest(session, TableBench.Pool(LowCardPays.Id, seats: 2), watch), Ct).AsTask(), Ct));
            return new TestSeat(session, joined.Binding, watch);
        }
    }

    private sealed class TestMeters : System.Diagnostics.Metrics.IMeterFactory
    {
        private readonly List<System.Diagnostics.Metrics.Meter> _meters = [];

        public System.Diagnostics.Metrics.Meter Create(System.Diagnostics.Metrics.MeterOptions options)
        {
            var meter = new System.Diagnostics.Metrics.Meter(options);
            _meters.Add(meter);
            return meter;
        }

        public void Dispose()
        {
            foreach (var meter in _meters)
            {
                meter.Dispose();
            }
        }
    }
}

/// <summary>The games' switches as a test sets them: a game without an entry has no row.</summary>
internal sealed class ScriptedSwitches : IGameSwitches
{
    public ConcurrentDictionary<int, bool> Open { get; } = new();

    public Exception? Throws { get; set; }

    public Task<GameSwitchRow?> ReadAsync(short gameId, CancellationToken cancellationToken) =>
        Throws is { } fault
            ? Task.FromException<GameSwitchRow?>(fault)
            : Task.FromResult(Open.TryGetValue(gameId, out var open) ? new GameSwitchRow(gameId, open, DateTimeOffset.UnixEpoch, "a test", null) : null);
}

/// <summary>
/// The slots of the table servers as a test scripts them (<see cref="ITableSlots"/>): the claim, the sweep of a slot's
/// earlier epochs and the mark answer what the test says, and every call is written down with what the host's door
/// answered at that moment. The resolver's pass goes to the fake store, which has one.
/// </summary>
internal sealed class ScriptedSlots(FakeTableStore store) : ITableSlots
{
    /// <summary>The epoch every claim is given: the fake store's own, so that what the host does under its claim is not fenced there.</summary>
    public const long Epoch = 1;

    private readonly ConcurrentQueue<string> _calls = new();
    private readonly ConcurrentQueue<(SlotPathAnswer Door, bool TableOpened)> _doors = new();
    private int _claimsUnanswered;
    private int _marksUnanswered;
    private int _state = (int)SlotState.Serving;
    private int _claims;
    private int _beats;
    private int _stops;
    private int _releases;

    /// <summary>Claims that get no answer before one does.</summary>
    public int ClaimsUnanswered
    {
        get => Volatile.Read(ref _claimsUnanswered);
        set => Volatile.Write(ref _claimsUnanswered, value);
    }

    /// <summary>Marks that get no answer before one does.</summary>
    public int MarksUnanswered
    {
        get => Volatile.Read(ref _marksUnanswered);
        set => Volatile.Write(ref _marksUnanswered, value);
    }

    /// <summary>What each pass of the sweep says is still playing, in order; nothing left: 0.</summary>
    public ConcurrentQueue<int> LiveRoundsLeft { get; } = new();

    /// <summary>What each pass of the sweep says is left of the table stacks to cash out, in order; nothing left: 0.</summary>
    public ConcurrentQueue<int> StacksLeft { get; } = new();

    /// <summary>The mark's answer: false is "the slot's epoch has moved on".</summary>
    public bool MarkAnswer { get; set; } = true;

    /// <summary>What the host's door answers for its slot, and whether a table was opened, asked at every call.</summary>
    public Func<(SlotPathAnswer Door, bool TableOpened)>? Door { get; set; }

    public Guid Incarnation { get; private set; }

    public IReadOnlyList<string> Calls => [.. _calls];

    public IReadOnlyList<(SlotPathAnswer Door, bool TableOpened)> DoorAtEachCall => [.. _doors];

    public ConcurrentQueue<(int Slot, long Epoch, SweepNotices Notices)> Sweeps { get; } = new();

    public ConcurrentQueue<(TimeSpan Grace, string Voided, string Quarantined)> Resolves { get; } = new();

    public Task<StoreAnswer<SlotClaimed>> ClaimAsync(int slot, Guid incarnation, CancellationToken cancellationToken)
    {
        Called("claim");
        if (Interlocked.Decrement(ref _claimsUnanswered) >= 0)
        {
            return Task.FromResult<StoreAnswer<SlotClaimed>>(new StoreAnswer<SlotClaimed>.Unavailable());
        }

        Incarnation = incarnation;
        Interlocked.Increment(ref _claims);
        return Task.FromResult<StoreAnswer<SlotClaimed>>(new StoreAnswer<SlotClaimed>.Done(new SlotClaimed(new SlotClaim(slot, Epoch, incarnation), State)));
    }

    public Task<StoreAnswer<SlotSweep>> SweepEarlierEpochsAsync(int slot, long epoch, SweepNotices notices, CancellationToken cancellationToken)
    {
        Called("sweep");
        Sweeps.Enqueue((slot, epoch, notices));
        return Task.FromResult<StoreAnswer<SlotSweep>>(new StoreAnswer<SlotSweep>.Done(new SlotSweep(1, 1, 0, 2, LiveRoundsLeft.TryDequeue(out var left) ? left : 0, StacksCashedOut: 0, StacksLeft: StacksLeft.TryDequeue(out var stacks) ? stacks : 0)));
    }

    public Task<StoreAnswer<bool>> MarkSweptAsync(int slot, long epoch, CancellationToken cancellationToken)
    {
        Called("mark");
        return Task.FromResult<StoreAnswer<bool>>(Interlocked.Decrement(ref _marksUnanswered) >= 0 ? new StoreAnswer<bool>.Unavailable() : new StoreAnswer<bool>.Done(MarkAnswer));
    }

    public Task<StoreAnswer<DoubtSweep>> SweepRoundsInDoubtAsync(TimeSpan closedFor, string voidedNotice, string quarantinedNotice, CancellationToken cancellationToken)
    {
        Resolves.Enqueue((closedFor, voidedNotice, quarantinedNotice));
        return store.SweepRoundsInDoubtAsync(closedFor, voidedNotice, quarantinedNotice, cancellationToken);
    }

    public Task<StoreAnswer<StackSweep>> CashOutStrandedAsync(CancellationToken cancellationToken) =>
        Task.FromResult<StoreAnswer<StackSweep>>(new StoreAnswer<StackSweep>.Done(new StackSweep(0, 0)));

    public async Task<StoreAnswer<SlotBeat>> BeatAsync(SlotClaim claim, CancellationToken cancellationToken)
    {
        if (BeatsHeld is { } held)
        {
            await held.Task.WaitAsync(cancellationToken);
        }

        Interlocked.Increment(ref _beats);
        return new StoreAnswer<SlotBeat>.Done(Taken ? new SlotBeat.Fenced() : new SlotBeat.Alive(State, State == SlotState.Retiring ? RetireIn : null, TablesToClose));
    }

    /// <summary>While set, a heartbeat waits for its release before it is answered: the host has not heard its slot yet.</summary>
    public TaskCompletionSource? BeatsHeld { get; set; }

    public Task<StoreAnswer<bool>> MarkStoppedAsync(SlotClaim claim, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _stops);
        State = SlotState.Stopped;
        return Task.FromResult<StoreAnswer<bool>>(new StoreAnswer<bool>.Done(true));
    }

    public Task<StoreAnswer<bool>> ReleaseAsync(SlotClaim claim, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _releases);
        return ReleaseThrows is { } fault ? Task.FromException<StoreAnswer<bool>>(fault) : Task.FromResult<StoreAnswer<bool>>(new StoreAnswer<bool>.Done(true));
    }

    public Task<StoreAnswer<TableServing>> ReadServingAsync(CancellationToken cancellationToken) =>
        Task.FromResult<StoreAnswer<TableServing>>(new StoreAnswer<TableServing>.Done(new TableServing([Own, Other], [])));

    /// <summary>What the slot is meant to do: what the claim answers and every heartbeat says. Serving unless a test says otherwise.</summary>
    public SlotState State
    {
        get => (SlotState)Volatile.Read(ref _state);
        set => Volatile.Write(ref _state, (int)value);
    }

    /// <summary>What a heartbeat of a retiring slot says is left before its limit.</summary>
    public TimeSpan? RetireIn { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>The tables an operator asked to close, as every heartbeat reads them.</summary>
    public System.Collections.Immutable.ImmutableArray<long> TablesToClose { get; set; } = [];

    /// <summary>The heartbeat finds the slot taken by another start.</summary>
    public bool Taken { get; set; }

    /// <summary>The host's own slot (1) as the slots' read sees it: held by nobody, swept, unless a test says otherwise.</summary>
    public SlotRow Own { get; set; } = new(1, SlotState.Stopped, Epoch, Held: false, Swept: true, HeartbeatAge: TimeSpan.MaxValue, OpenTables: 0);

    /// <summary>The OTHER slot (2): held by the other colour, which lives, unless a test says otherwise.</summary>
    public SlotRow Other { get; set; } = new(2, SlotState.Serving, 4, Held: true, Swept: true, HeartbeatAge: TimeSpan.FromSeconds(1), OpenTables: 0);

    public Exception? ReleaseThrows { get; set; }

    public int Claims => Volatile.Read(ref _claims);

    public int Beats => Volatile.Read(ref _beats);

    public int Stops => Volatile.Read(ref _stops);

    public int Releases => Volatile.Read(ref _releases);

    private void Called(string what)
    {
        if (Door is { } door)
        {
            _doors.Enqueue(door());
        }

        _calls.Enqueue(what);
    }
}
