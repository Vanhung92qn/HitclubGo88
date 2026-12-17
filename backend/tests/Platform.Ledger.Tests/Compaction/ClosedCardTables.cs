using System.Collections.Immutable;
using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Tables;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Compaction;

/// <summary>
/// Card tables played through the card store as the runtime role, then CLOSED and moved back in time as the owner — for
/// ledger.compact_card_tables (V506, docs/THIET-KE-P7B-BAN-BAI.md part (b)):
/// <list type="bullet">
/// <item><see cref="Closed"/>, of the table stack (<see cref="CardTableStackWorld.Game"/>): Ann buys 50,000 and Bob 30,000; a round Ann
///   wins (+10,000, 9,800 after its 200 of rake; Bob −10,000); Ann buys 10,000 more; a round voided; both leave — Ann's cash-out pays
///   back 69,800, Bob's 20,000 — and the table closes.</item>
/// <item><see cref="Open"/>: Ann and Bob sit down again there, at a table of the same game left open — their LAST sittings.</item>
/// <item><see cref="Busy"/>: Fay and Gus play a round there afterwards (voided), still seated — the game's newest round, whose table
///   P7b keeps (V506), as it keeps every game's newest round.</item>
/// <item>The hold model: Cid and Dan play a round at <see cref="HoldClosed"/> (Cid wins 7,000, 6,860 after its 140), leave, and the
///   table closes; then they play a newer round at <see cref="HoldOpen"/>, still seated — the newest round of the game, which P7b
///   keeps.</item>
/// <item>With <c>housePays</c>: game 1 is given Cào Rùa's bound (3 stakes) and the house pays 3,000 into the round at
///   <see cref="HoldClosed"/> (docs/cong/go88/HOP-DONG-CAO-RUA.md §18): Dan, who lost it, is paid them.</item>
/// </list>
/// Every instant is then <see cref="Age"/> back: the tables closed long before the cut-off of a run.
/// </summary>
internal sealed class ClosedCardTables
{
    public static readonly TimeSpan Age = TimeSpan.FromDays(40);

    private ClosedCardTables(CardTableStackWorld stack) => Stack = stack;

    public CardTableStackWorld Stack { get; }

    public TestDatabase Db => Stack.Db;

    public CardTableStore Store => Stack.Store;

    public TestPlayer Ann { get; private set; } = null!;

    public TestPlayer Bob { get; private set; } = null!;

    public TestPlayer? Cid { get; private set; }

    public TestPlayer? Dan { get; private set; }

    /// <summary>The closed table of the table stack, and Ann's and Bob's sittings there.</summary>
    public long Closed { get; private set; }

    public long AnnAtClosed { get; private set; }

    public long BobAtClosed { get; private set; }

    public long Settled { get; private set; }

    public long Voided { get; private set; }

    /// <summary>The open table where Ann and Bob sat down again, and those sittings: their last.</summary>
    public long Open { get; private set; }

    public long AnnLater { get; private set; }

    public long BobLater { get; private set; }

    /// <summary>The open table of the game's newest round, and that round.</summary>
    public long Busy { get; private set; }

    public long BusyRound { get; private set; }

    public TestPlayer Fay { get; private set; } = null!;

    public TestPlayer Gus { get; private set; } = null!;

    /// <summary>The hold model's closed table and its round; the open table and the game's newest round.</summary>
    public long HoldClosed { get; private set; }

    public long HoldRound { get; private set; }

    public long HoldOpen { get; private set; }

    public long HoldNewest { get; private set; }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <param name="bobSitsAgain">False: Bob does not sit down again — his sitting at <see cref="Closed"/> stays his last.</param>
    /// <param name="housePays">True: the house pays 3,000 into the round at <see cref="HoldClosed"/> (game 1 given a bound of 3 stakes).</param>
    public static async Task<ClosedCardTables> PlayAsync(TestDatabase db, bool holdModelToo = true, bool age = true, bool bobSitsAgain = true, bool housePays = false)
    {
        var world = new ClosedCardTables(await CardTableStackWorld.CreateAsync(db));
        await world.PlayStacksAsync(bobSitsAgain);
        if (holdModelToo)
        {
            await world.PlayHoldAsync(housePays);
        }

        if (age)
        {
            await TableStackDays.AgeAsync(db, Age);
        }

        return world;
    }

    private async Task PlayStacksAsync(bool bobSitsAgain)
    {
        Ann = await Stack.PlayerAsync();
        Bob = await Stack.PlayerAsync();
        var (table, rows) = await Stack.TableOfAsync(Ann, Bob);
        (Closed, AnnAtClosed, BobAtClosed) = (table, rows[0], rows[1]);
        await Stack.BuyAsync(table, rows[0], 0, Ann, 0, 50_000);
        await Stack.BuyAsync(table, rows[1], 1, Bob, 0, 30_000);

        (Settled, _) = await Stack.DealtAsync(table, Ann, Bob);
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(
            await Store.SettleAsync(Stack.Cards.SettlementOf(Settled, 10_000, 10_000, -10_000), Ct));
        await Stack.BuyAsync(table, rows[0], 0, Ann, 1, 10_000);

        (Voided, _) = await Stack.DealtAsync(table, Ann, Bob);
        Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Applied>(await Store.VoidAsync(Voided, VoidReason.Stop, CardTableWorld.Refunded, Ct));

        Assert.True(Done(await Store.EndSeatAsync(rows[0], Ct)));
        Assert.True(Done(await Store.EndSeatAsync(rows[1], Ct)));
        Assert.True(Done(await Store.CloseTableAsync(table, Ct)));

        var (open, later) = bobSitsAgain ? await Stack.TableOfAsync(Ann, Bob) : await Stack.TableOfAsync(Ann);
        (Open, AnnLater, BobLater) = (open, later[0], bobSitsAgain ? later[1] : 0);

        Fay = await Stack.PlayerAsync();
        Gus = await Stack.PlayerAsync();
        var (busy, seated) = await Stack.TableOfAsync(Fay, Gus);
        Busy = busy;
        await Stack.BuyAsync(busy, seated[0], 0, Fay, 0, CardTableStackWorld.Least);
        await Stack.BuyAsync(busy, seated[1], 1, Gus, 0, CardTableStackWorld.Least);
        BusyRound = await NewestRoundAtBusyAsync();
    }

    /// <summary>A round of Fay and Gus at <see cref="Busy"/>, dealt and voided: from now on the game's newest round.</summary>
    public async Task<long> NewestRoundAtBusyAsync()
    {
        var (round, _) = await Stack.DealtAsync(Busy, Fay, Gus);
        Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Applied>(await Store.VoidAsync(round, VoidReason.Stop, CardTableWorld.Refunded, Ct));
        return round;
    }

    private async Task PlayHoldAsync(bool housePays)
    {
        var cards = Stack.Cards;
        Cid = await cards.PlayerAsync();
        Dan = await cards.PlayerAsync();
        (HoldClosed, HoldRound) = await cards.HeldAsync(Cid, Dan);
        var settlement = cards.SettlementOf(HoldRound, 7_000, 7_000, -7_000);
        if (housePays)
        {
            await cards.AsOwnerAsync($"UPDATE game.card_game SET house_bonus_stakes = 3 WHERE game_id = {CardTableWorld.Game}");
            settlement = settlement with { Seats = [settlement.Seats[0], settlement.Seats[1] with { Net = -7_000 + 3_000 }], HousePaid = 3_000 };
        }

        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await Store.SettleAsync(settlement, Ct));
        foreach (var row in await SittingsAtAsync(HoldClosed))
        {
            Assert.True(Done(await Store.EndSeatAsync(row, Ct)));
        }

        Assert.True(Done(await Store.CloseTableAsync(HoldClosed, Ct)));
        (HoldOpen, HoldNewest) = await cards.HeldAsync(Cid, Dan);
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await Store.SettleAsync(cards.SettlementOf(HoldNewest, 5_000, -5_000, 5_000), Ct));
    }

    public static bool Done(StoreAnswer<bool> answer) => answer is StoreAnswer<bool>.Done { Value: true };

    public async Task<ImmutableArray<long>> SittingsAtAsync(long table)
    {
        var rows = ImmutableArray.CreateBuilder<long>();
        await using var command = Db.Admin.CreateCommand("SELECT id FROM game.card_seat WHERE table_id = $1 ORDER BY id");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = table });
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            rows.Add(reader.GetInt64(0));
        }

        return rows.ToImmutable();
    }

    public LedgerReconciler Reconciler() =>
        new(Db.App, new OutboxMonitor(Db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance);

    public LedgerCompactor Compactor(ILogger<LedgerCompactor>? logger = null) =>
        new(Db.App, Reconciler(), CompactionWorld.Calendar, Options.Create(new CompactionOptions { PauseBetweenBatches = TimeSpan.Zero }),
            logger ?? NullLogger<LedgerCompactor>.Instance);

    /// <summary>The books' violations of a reconciliation (the checks of the running of the games set aside).</summary>
    public async Task<List<ReconciliationViolation>> BooksAsync() =>
        [.. (await Reconciler().RunAsync(Ct)).Violations.Where(v => !ReconciliationChecks.IsOperational(v.Check))];

    /// <summary>The books' violations of a reconciliation, as "check subject", in order.</summary>
    public async Task<List<string>> BooksViolationsAsync() =>
        [.. (await BooksAsync()).Select(v => string.Create(CultureInfo.InvariantCulture, $"{v.Check} {v.Subject}")).Order(StringComparer.Ordinal)];

    /// <summary>
    /// Every business day over rolled up — as the release before V505 did, from the day the first card round ended — and, unless
    /// <paramref name="supplement"/> is false, given its table-stack rounds (V505): what a compaction run does first, without it.
    /// </summary>
    /// <param name="from">The first day rolled up, if not the day the first card round ended.</param>
    public async Task RollUpAsync(bool supplement = true, DateOnly? from = null)
    {
        var calendar = CompactionWorld.Calendar;
        var now = await InstantAsync("SELECT clock_timestamp()");
        for (var day = from ?? calendar.BusinessDayOf(await InstantAsync("SELECT min(ended_at) FROM game.card_round WHERE status IN (2, 3)"));
             calendar.StartOf(day.AddDays(1)) + LedgerCompactor.RollUpGrace <= now;
             day = day.AddDays(1))
        {
            await RollUpBeforeV505.RollUpAsync(Db.App, new RolledUpDay(day, calendar.StartOf(day), calendar.StartOf(day.AddDays(1)), null), "the tests", Ct);
        }

        if (supplement)
        {
            await StatisticsSupplement.RunAsync(Db.App, "the tests", NullLogger.Instance, Ct);
        }
    }

    /// <summary>The business day an instant the database answers falls on.</summary>
    public async Task<DateOnly> DayOfAsync(string sql) => CompactionWorld.Calendar.BusinessDayOf(await InstantAsync(sql));

    /// <summary>The cut-off a run starts with today: the start of the business day <see cref="LedgerCompactor.DetailDays"/> days back.</summary>
    public async Task<DateTimeOffset> CutoffAsync()
    {
        var calendar = CompactionWorld.Calendar;
        return calendar.StartOf(calendar.BusinessDayOf(await InstantAsync("SELECT clock_timestamp()")).AddDays(-LedgerCompactor.DetailDays));
    }

    /// <summary>A run opened as the compactor opens one (ledger.start_compaction), with today's cut-off: its id.</summary>
    public async Task<long> StartRunAsync()
    {
        await using var command = Db.App.CreateCommand("SELECT ledger.start_compaction('the tests', $1)");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = await CutoffAsync() });
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    /// <summary>ledger.compact_card_tables as the runtime role calls it: the batch's id.</summary>
    public async Task<long> CompactTablesAsync(long run, params long[] tables)
    {
        await using var command = Db.App.CreateCommand("SELECT ledger.compact_card_tables($1, $2)");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = run });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = tables });
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    /// <summary>The tables ledger.compactable_card_tables names under today's cut-off and the horizon, as the runtime role reads them.</summary>
    public async Task<List<long>> CandidatesAsync()
    {
        var tables = new List<long>();
        await using var command = Db.App.CreateCommand(
            "SELECT c.table_id FROM ledger.compactable_card_tables(ledger.compaction_limit($1)) AS c ORDER BY c.table_id");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = await CutoffAsync() });
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            tables.Add(reader.GetInt64(0));
        }

        return tables;
    }

    /// <summary>Every row a table holds, as "tables sittings buy-ins rounds round-seats": what goes with it.</summary>
    public Task<string> RowsOfAsync(long table) =>
        Db.ScalarAsync<string>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT concat_ws(' ',
                   (SELECT count(*) FROM game.card_table WHERE id = {table}),
                   (SELECT count(*) FROM game.card_seat WHERE table_id = {table}),
                   (SELECT count(*) FROM game.card_buy_in AS b JOIN game.card_seat AS s ON s.id = b.seat_row_id WHERE s.table_id = {table}),
                   (SELECT count(*) FROM game.card_round WHERE table_id = {table}),
                   (SELECT count(*) FROM game.card_round_seat AS x JOIN game.card_round AS r ON r.id = x.round_id WHERE r.table_id = {table}))
            """));

    /// <summary>How many ledger transactions name these sittings (reference 10) or these rounds (reference 9).</summary>
    public async Task<long> TransactionsNamingAsync(long[] sittings, long[] rounds)
    {
        await using var command = Db.Admin.CreateCommand(
            """
            SELECT count(*) FROM ledger.transaction AS t
             WHERE (t.reference_kind = 10 AND t.reference_id = ANY ($1)) OR (t.reference_kind = 9 AND t.reference_id = ANY ($2))
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = sittings });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = rounds });
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    /// <summary>Every account's balance, as "id:balance" in id order: what a compaction must leave as it was, to the coin.</summary>
    public Task<string> BalancesAsync() =>
        Db.ScalarAsync<string>("SELECT string_agg(id || ':' || balance, ',' ORDER BY id) FROM ledger.account");

    /// <summary>Each player's lifetime, as report.player_lifetime reads it: "player: game rounds voided staked … | …".</summary>
    public async Task<string> LifetimesAsync()
    {
        var lines = new List<string>();
        foreach (var player in new[] { Ann, Bob, Cid, Dan }.Where(p => p is not null))
        {
            await using var command = Db.App.CreateCommand(
                "SELECT game_id, rounds, voided_rounds, staked, voided, refunded, won, lost, rake, table_stake FROM report.player_lifetime($1)");
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = player!.Id });
            await using var reader = await command.ExecuteReaderAsync(Ct);
            var games = new List<string>();
            while (await reader.ReadAsync(Ct))
            {
                games.Add(string.Join(' ', Enumerable.Range(0, reader.FieldCount).Select(i => Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture))));
            }

            lines.Add(string.Create(CultureInfo.InvariantCulture, $"{player.Id}: {string.Join(" | ", games)}"));
        }

        return string.Join('\n', lines);
    }

    public Task<long> CountAsync(string fromAndWhere) => Db.ScalarAsync<long>($"SELECT count(*) FROM {fromAndWhere}");

    public Task AsOwnerAsync(string sql) => Stack.Cards.AsOwnerAsync(sql);

    private async Task<DateTimeOffset> InstantAsync(string sql)
    {
        await using var command = Db.Admin.CreateCommand(sql);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct));
        return reader.GetFieldValue<DateTimeOffset>(0);
    }
}
