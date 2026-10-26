using System.Text.Json.Nodes;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Tables;

/// <summary>
/// What an operator does to the card tables' money before the host's own tools exist (step P6.2b; V36): the collection of
/// the pending rake into house_rake, and the void by hand of a round nobody else will end.
/// </summary>
public sealed class CardTableOperatorTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<long> PendingAsync(TestDatabase db) => db.ScalarAsync<long>("SELECT sum(balance)::bigint FROM ledger.account WHERE kind = 32");

    private static Task<long> HouseRakeOnlyAsync(TestDatabase db) => db.ScalarAsync<long>("SELECT balance FROM ledger.account WHERE kind = 30");

    /// <summary>
    /// The pending rake of rounds booked on different accounts is moved, all of it, into house_rake in ONE ledger
    /// transaction; asked again, there is nothing pending; what a later settlement books is collected next time.
    /// </summary>
    [Fact]
    public async Task The_pending_rake_is_collected_into_house_rake_whole_once_and_what_is_booked_after_it_the_next_time()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var ids = Assert.IsType<StoreAnswer<RoundIdBlock>.Done>(await world.Store.DrawRoundIdsAsync(3, Ct)).Value;
        for (var index = 0; index < 2; index++)
        {
            var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
            var table = await world.TableOfAsync(ann, bob);
            Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Store.HoldAsync(world.HoldOf(ids.First + index, table, ann, bob), Ct));
            Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(world.SettlementOf(ids.First + index, 7_000, -7_000, 7_000), Ct));
        }

        var first = Assert.IsType<MoneyOutcome<CollectedRake, RakeCollectionRefusal>.Applied>(await world.Store.CollectPendingRakeAsync(Ct));
        var nothing = await world.Store.CollectPendingRakeAsync(Ct);
        var (cho, dan) = (await world.PlayerAsync(), await world.PlayerAsync());
        var later = await world.TableOfAsync(cho, dan);
        Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Store.HoldAsync(world.HoldOf(ids.First + 2, later, cho, dan), Ct));
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(world.SettlementOf(ids.First + 2, 7_000, -7_000, 7_000), Ct));
        var second = Assert.IsType<MoneyOutcome<CollectedRake, RakeCollectionRefusal>.Applied>(await world.Store.CollectPendingRakeAsync(Ct));

        Assert.Equal((280L, 2, false), (first.Value.Amount, first.Value.Accounts, first.Replayed));
        Assert.Equal(RakeCollectionRefusal.NothingPending, Assert.IsType<MoneyOutcome<CollectedRake, RakeCollectionRefusal>.Refused>(nothing).Why);
        Assert.Equal((140L, 1), (second.Value.Amount, second.Value.Accounts));
        Assert.Equal((0L, 420L), (await PendingAsync(db), await HouseRakeOnlyAsync(db)));
        Assert.Equal(
            "1:4",
            await db.ScalarAsync<string>($"SELECT count(*) || ':' || max(reference_kind) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.CardRakeCollection} AND id = {first.TransactionId}"));
    }

    /// <summary>
    /// SAFE WHILE TABLES SETTLE: collections run again and again while settlements book on the pending accounts at the
    /// same moment, on parallel connections. No coin is collected twice or lost: what the rounds took is, at the end,
    /// exactly what is pending plus what reached house_rake; and two collections that read the same positions meet as
    /// one (the same key), the second answered with the first's transaction.
    /// </summary>
    [Fact]
    public async Task Collections_racing_settlements_collect_every_coin_of_rake_once_and_two_that_read_the_same_positions_meet_as_one()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        const int Rounds = 24;
        var block = Assert.IsType<StoreAnswer<RoundIdBlock>.Done>(await world.Store.DrawRoundIdsAsync(Rounds, Ct)).Value;
        var held = new List<long>(Rounds);
        for (var index = 0; index < Rounds; index++)
        {
            var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
            var table = await world.TableOfAsync(ann, bob);
            Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Store.HoldAsync(world.HoldOf(block.First + index, table, ann, bob), Ct));
            held.Add(block.First + index);
        }

        var settling = Task.WhenAll(held.Select(round => Task.Run(
            async () => Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.AnotherStore().SettleAsync(world.SettlementOf(round, 7_000, -7_000, 7_000), Ct)),
            Ct)));
        var collecting = Task.WhenAll(Enumerable.Range(0, 12).Select(_ => Task.Run(() => world.AnotherStore().CollectPendingRakeAsync(Ct), Ct)));
        await settling;
        var collections = await collecting;
        var last = await world.Store.CollectPendingRakeAsync(Ct);

        Assert.All(collections, outcome => Assert.True(
            outcome is MoneyOutcome<CollectedRake, RakeCollectionRefusal>.Applied or MoneyOutcome<CollectedRake, RakeCollectionRefusal>.Refused, outcome.ToString()));
        Assert.True(last is MoneyOutcome<CollectedRake, RakeCollectionRefusal>.Applied or MoneyOutcome<CollectedRake, RakeCollectionRefusal>.Refused, last.ToString());
        Assert.Equal((0L, Rounds * 140L), (await PendingAsync(db), await HouseRakeOnlyAsync(db)));

        // Every collection's transaction is one of the ledger's, applied once; a replayed answer names one of them.
        var applied = collections.Append(last).OfType<MoneyOutcome<CollectedRake, RakeCollectionRefusal>.Applied>().ToList();
        var transactions = await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.CardRakeCollection}");
        Assert.Equal(transactions, applied.Where(outcome => !outcome.Replayed).Select(outcome => outcome.TransactionId).Distinct().Count());
        Assert.All(applied.Where(outcome => outcome.Replayed), outcome => Assert.Contains(outcome.TransactionId, applied.Where(first => !first.Replayed).Select(first => first.TransactionId)));
    }

    /// <summary>
    /// A QUARANTINED round, voided by an operator: the void's own transaction and key, 4 → 3, reason "an operator", every
    /// hold back, each seat left the refund's words; asked again, a replay that writes nothing more.
    /// </summary>
    [Fact]
    public async Task An_operator_voids_a_quarantined_round_once_every_hold_back_and_each_seat_told()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (_, round) = await world.HeldAsync(ann, bob);
        Assert.Equal(CardRoundStatus.Quarantined, Assert.IsType<StoreAnswer<CardRoundStatus>.Done>(await world.Store.QuarantineAsync(round, CardTableWorld.UnderReview, Ct)).Value);

        var first = Assert.IsType<MoneyOutcome<VoidedRound, OperatorVoidRefusal>.Applied>(await world.Store.OperatorVoidAsync(round, SlotCommands.OperatorVoidNotice, "hung", "examined", Ct));
        var again = Assert.IsType<MoneyOutcome<VoidedRound, OperatorVoidRefusal>.Applied>(await world.Store.OperatorVoidAsync(round, SlotCommands.OperatorVoidNotice, "hung", "examined", Ct));
        var row = (await world.RoundAsync(round))!;

        Assert.Equal((false, true, first.TransactionId), (first.Replayed, again.Replayed, again.TransactionId));
        Assert.Equal([new SeatFunds(0, ann.Id, CardTableWorld.Funds, 0), new SeatFunds(1, bob.Id, CardTableWorld.Funds, 0)], first.Value.Seats);
        Assert.Equal((CardRoundStatus.Voided, VoidReason.Operator, true, true), (row.Status, row.Reason, row.Ended, row.Quarantined));
        Assert.Equal(((CardTableWorld.Funds, 0L), (CardTableWorld.Funds, 0L)), ((await world.MainAsync(ann), await world.StackAsync(ann)), (await world.MainAsync(bob), await world.StackAsync(bob))));
        Assert.Equal([CardTableWorld.UnderReview, SlotCommands.OperatorVoidNotice], await world.NoticesAsync(ann));
        Assert.Equal([TransactionKind.TableHold, TransactionKind.VoidRefund], await world.TransactionsOfAsync(round));

        // Who voided it by hand, and why, is kept on the round — written by that void, and by nothing else.
        Assert.Equal("hung|examined", await db.ScalarAsync<string>($"SELECT voided_by || '|' || void_note FROM game.card_round WHERE id = {round}"));
        var (cho, dan) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (_, byTheTable) = await world.HeldAsync(cho, dan);
        Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Applied>(await world.Store.VoidAsync(byTheTable, VoidReason.Operator, CardTableWorld.Refunded, Ct));
        Assert.Equal(0L, await world.CountAsync($"game.card_round WHERE id = {byTheTable} AND (voided_by IS NOT NULL OR void_note IS NOT NULL)"));
    }

    /// <summary>
    /// What an operator may void, and what not: a round IN DOUBT (its table's row closed) and one whose host's slot was
    /// taken since — yes; one playing at an open table of the host that holds its slot — no (that host plays it); a
    /// settled one — no (its result stands); no round — no. A quarantined round whose stacks no longer hold its holds is
    /// refused by the void's own brake: invalid, nothing moved.
    /// </summary>
    [Theory]
    [InlineData("in doubt", "voided")]
    [InlineData("of a slot taken since", "voided")]
    [InlineData("at a live table", "playing at a live table")]
    [InlineData("at an open table of a holder that no longer beats", "voided")]
    [InlineData("settled", "round settled")]
    [InlineData("none", "no such round")]
    [InlineData("quarantined with a stack drained", "invalid")]
    public async Task What_an_operator_may_void_and_what_not(string round, string answer)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (table, id) = await world.HeldAsync(ann, bob);
        switch (round)
        {
            case "in doubt":
                Assert.True(Assert.IsType<StoreAnswer<bool>.Done>(await world.Store.CloseTableAsync(table, Ct)).Value);
                break;
            case "of a slot taken since":
                await world.ClaimAsync();
                break;
            case "at an open table of a holder that no longer beats":
                // Review rs2, M1: a colour that died with its tables open — its claim still set, its heartbeat a minute old.
                await world.AsOwnerAsync(
                    $"UPDATE game.card_host SET heartbeat_at = clock_timestamp() - interval '{(long)CardTableStore.OperatorVoidHolderSilentFor.TotalSeconds + 1} seconds' WHERE slot = 1");
                break;
            case "settled":
                Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(world.SettlementOf(id, 7_000, -7_000, 7_000), Ct));
                break;
            case "none":
                id += 1_000;
                break;
            case "quarantined with a stack drained":
                Assert.IsType<StoreAnswer<CardRoundStatus>.Done>(await world.Store.QuarantineAsync(id, CardTableWorld.UnderReview, Ct));
                await world.StrandAsync(bob, -1);
                break;
            default:
                break;
        }

        var before = await LedgerProbe.SnapshotAsync(db, Ct);
        var outcome = await world.Store.OperatorVoidAsync(id, SlotCommands.OperatorVoidNotice, "hung", "examined", Ct);

        switch (answer)
        {
            case "voided":
                Assert.False(Assert.IsType<MoneyOutcome<VoidedRound, OperatorVoidRefusal>.Applied>(outcome).Replayed);
                Assert.Equal(CardRoundStatus.Voided, (await world.RoundAsync(id))!.Status);
                Assert.Equal((0L, 0L), (await world.StackAsync(ann), await world.StackAsync(bob)));
                return;
            case "invalid":
                Assert.IsType<MoneyOutcome<VoidedRound, OperatorVoidRefusal>.Invalid>(outcome);
                break;
            default:
                Assert.Equal(
                    answer switch
                    {
                        "playing at a live table" => OperatorVoidRefusal.PlayingAtALiveTable,
                        "round settled" => OperatorVoidRefusal.RoundSettled,
                        _ => OperatorVoidRefusal.NoSuchRound,
                    },
                    Assert.IsType<MoneyOutcome<VoidedRound, OperatorVoidRefusal>.Refused>(outcome).Why);
                break;
        }

        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
    }

    /// <summary>The worker's tables-void and tables-collect-rake: one JSON line each, and the exit codes a script branches on.</summary>
    [Fact]
    public async Task Tables_void_and_tables_collect_rake_answer_one_json_line_and_their_exit_codes()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (_, settled) = await world.HeldAsync(ann, bob);
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(world.SettlementOf(settled, 7_000, -7_000, 7_000), Ct));
        var (cho, dan) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (_, quarantined) = await world.HeldAsync(cho, dan);
        Assert.IsType<StoreAnswer<CardRoundStatus>.Done>(await world.Store.QuarantineAsync(quarantined, CardTableWorld.UnderReview, Ct));
        async Task<(int Code, JsonNode? Line, string Errors)> RunAsync(Func<TextWriter, TextWriter, Task<int>> command)
        {
            using var output = new StringWriter();
            using var errors = new StringWriter();
            var code = await command(output, errors);
            var text = output.ToString();
            Assert.True(text.Length == 0 || text.Count(c => c == '\n') == 1, text);
            return (code, text.Length == 0 ? null : JsonNode.Parse(text), errors.ToString());
        }

        var voided = await RunAsync((output, errors) => SlotCommands.VoidAsync(world.Store, ["--round", $"{quarantined}", "--by", "hung", "--note", "examined: a stack fault"], output, errors, Ct));
        var again = await RunAsync((output, errors) => SlotCommands.VoidAsync(world.Store, ["--note", "again", "--round", $"{quarantined}", "--by", "hung"], output, errors, Ct));
        var refused = await RunAsync((output, errors) => SlotCommands.VoidAsync(world.Store, ["--round", $"{settled}", "--by", "hung", "--note", "by mistake"], output, errors, Ct));
        var wrong = await RunAsync((output, errors) => SlotCommands.VoidAsync(world.Store, ["--round", $"{settled}", "--by", "hung"], output, errors, Ct));
        var collected = await RunAsync((output, errors) => SlotCommands.CollectRakeAsync(world.Store, [], output, errors, Ct));
        var nothing = await RunAsync((output, errors) => SlotCommands.CollectRakeAsync(world.Store, [], output, errors, Ct));

        Assert.Equal((SlotCommands.Done, "voided", "hung", "examined: a stack fault"), (voided.Code, (string)voided.Line!["outcome"]!, (string)voided.Line["by"]!, (string)voided.Line["note"]!));
        Assert.Equal(2, voided.Line["seats"]!.AsArray().Count);
        Assert.Equal((SlotCommands.Done, "already voided"), (again.Code, (string)again.Line!["outcome"]!));
        Assert.Equal((SlotCommands.Refused, "refused", "round settled"), (refused.Code, (string)refused.Line!["outcome"]!, (string)refused.Line["why"]!));
        Assert.Contains("nothing was changed", refused.Errors, StringComparison.Ordinal);
        Assert.Equal((SlotCommands.CouldNotRun, null, SlotCommands.VoidUsage), (wrong.Code, wrong.Line, wrong.Errors.Trim()));
        Assert.Equal((SlotCommands.Done, "collected", 140L, 1), (collected.Code, (string)collected.Line!["outcome"]!, (long)collected.Line["amount"]!, (int)collected.Line["accounts"]!));
        Assert.Equal((SlotCommands.Done, "nothing pending"), (nothing.Code, (string)nothing.Line!["outcome"]!));
        Assert.Equal(SlotCommands.CouldNotRun, (await RunAsync((output, errors) => SlotCommands.CollectRakeAsync(world.Store, ["now"], output, errors, Ct))).Code);
        await using var nowhere = NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(db.AppConnectionString) { Port = 1, Timeout = 1 }.ConnectionString);
        var unreachable = world.AnotherStore(nowhere, TestDatabase.LedgerOver(nowhere));
        var cannot = await RunAsync((output, errors) => SlotCommands.CollectRakeAsync(unreachable, [], output, errors, Ct));
        Assert.Equal((SlotCommands.CouldNotRun, null), (cannot.Code, cannot.Line));
    }

    /// <summary>
    /// THE WORKER'S RESOLVER (DoubtResolverService) beside a host's own pass, at the same moment, over the same rounds in
    /// doubt: every round is voided ONCE — its key, its row — each seat is left the refund's words once, and between them
    /// the two passes voided exactly the rounds there were. A round inside the grace is left alone by both.
    /// </summary>
    [Fact]
    public async Task The_workers_resolver_and_a_hosts_own_pass_at_once_void_each_round_in_doubt_once_and_leave_one_notice_a_seat()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        const int Rounds = 6;
        var seated = new List<(long Round, TestPlayer Ann, TestPlayer Bob)>();
        for (var index = 0; index < Rounds; index++)
        {
            var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
            var (table, round) = await world.HeldAsync(ann, bob);
            Assert.True(Assert.IsType<StoreAnswer<bool>.Done>(await world.Store.CloseTableAsync(table, Ct)).Value);
            seated.Add((round, ann, bob));
        }

        var (cho, dan) = (await world.PlayerAsync(), await world.PlayerAsync());
        var (fresh, young) = await world.HeldAsync(cho, dan);
        Assert.True(Assert.IsType<StoreAnswer<bool>.Done>(await world.Store.CloseTableAsync(fresh, Ct)).Value);
        await world.AsOwnerAsync($"UPDATE game.card_table SET closed_at = closed_at - interval '{(long)CardTableStore.DoubtGrace.TotalSeconds + 1} seconds' WHERE id <> {fresh}");
        var resolver = new DoubtResolverService(world.AnotherStore(), TimeProvider.System, Microsoft.Extensions.Logging.Abstractions.NullLogger<DoubtResolverService>.Instance);

        var passes = await Task.WhenAll(
            Task.Run(() => resolver.PassAsync(Ct), Ct),
            Task.Run(() => world.AnotherStore().SweepRoundsInDoubtAsync(CardTableStore.DoubtGrace, TableNotices.RoundRefunded, TableNotices.RoundUnderReview, Ct), Ct));

        var done = passes.Select(pass => Assert.IsType<StoreAnswer<DoubtSweep>.Done>(pass).Value).ToList();
        Assert.Equal(Rounds, done.Sum(pass => pass.RoundsVoided));
        Assert.All(done, pass => Assert.Equal(0, pass.RoundsQuarantined));
        foreach (var (round, ann, bob) in seated)
        {
            Assert.Equal(CardRoundStatus.Voided, (await world.RoundAsync(round))!.Status);
            Assert.Equal([TableNotices.RoundRefunded], await world.NoticesAsync(ann));
            Assert.Equal([TableNotices.RoundRefunded], await world.NoticesAsync(bob));
            Assert.Equal([TransactionKind.TableHold, TransactionKind.VoidRefund], await world.TransactionsOfAsync(round));
        }

        Assert.Equal(CardRoundStatus.Playing, (await world.RoundAsync(young))!.Status);
        Assert.Equal(new DoubtSweep(0, 0, 0), Assert.IsType<StoreAnswer<DoubtSweep>.Done>(await resolver.PassAsync(Ct)).Value);
    }
}
