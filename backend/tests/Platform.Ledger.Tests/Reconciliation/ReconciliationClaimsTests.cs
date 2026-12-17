using System.Reflection;
using Games.Sicbo;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.Sicbo;

namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>
/// Money of a kind no set of the host claims is money no check of the host reads (docs/KE-HOACH-TAI-CAU-TRUC.md §4 B2): the run
/// says so, by kind — <see cref="ReconciliationCheck.ReferenceKindHasItsChecks"/>, <see cref="ReconciliationCheck.AccountKindHasItsChecks"/>.
/// </summary>
public sealed class ReconciliationClaimsTests(PostgresFixture fixture)
{
    private const int Xiu = 4;

    /// <summary>
    /// The kinds of the games this line no longer has (docs/KE-HOACH-DON-SUNWIN.md step 2): no set claims them, and step 4 takes them out of
    /// <see cref="LedgerReferenceKind"/> and <see cref="AccountKind"/> with this list. Each package of step 2 adds its own.
    /// </summary>
    private static readonly (string[] References, AccountKind[] Accounts) RetiredKinds = (
        // 2A: Sun Rồng (501), Xèng (404), Kỳ Lân (508). 2B: Blackjack (13), Chắn (408), Cờ Úp (402). 2C: the cc30 slots' sessions and pools
        // (421, 418, 412, 411, 330, 433, 431, 432, 429, 333). 2D: Keno (415), Poker AOF (426). 2E: Roulette 3D (427).
        [
            // 2A: Sun Rồng (501), Xèng (404), Kỳ Lân (508).
            nameof(LedgerReferenceKind.SunRongRound), nameof(LedgerReferenceKind.XengRound), nameof(LedgerReferenceKind.QilinRound),
            // 2B: Blackjack (13), Chắn (408), Cờ Úp (402).
            nameof(LedgerReferenceKind.BlackjackRound), nameof(LedgerReferenceKind.ChanRound), nameof(LedgerReferenceKind.CoUpRound),
            // 2C: the cc30 slots.
            nameof(LedgerReferenceKind.Cc30SlotSession),
            // 2D: Keno (415), Poker AOF (426).
            nameof(LedgerReferenceKind.KenoRound), nameof(LedgerReferenceKind.PokerHand), nameof(LedgerReferenceKind.PokerSeat),
            // 2E: Roulette 3D (427).
            nameof(LedgerReferenceKind.RouletteRound),
        ],
        [
            AccountKind.SunRongRoundEscrow, AccountKind.XengRoundEscrow, AccountKind.QilinRoundEscrow,
            AccountKind.BlackjackRoundEscrow, AccountKind.ChanRoundEscrow, AccountKind.CoUpRoundEscrow,
            AccountKind.Cc30SlotJackpot,
            AccountKind.KenoRoundEscrow, AccountKind.PokerSeatStack,
            AccountKind.RouletteRoundEscrow,
        ]);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// Every kind there is, of transaction and of account, is claimed by the catalog or by the reconciler, but the retired ones
    /// (<see cref="RetiredKinds"/>), which none is: what every host runs today reports no kind of its own code as unclaimed. A kind added
    /// without a claim turns this red before any run does, and so does a claim taken away without its kind retired, or a kind retired that
    /// is still claimed.
    /// </summary>
    [Fact]
    public void Every_kind_there_is_is_claimed_by_a_set_of_the_catalog_or_by_the_reconciler_but_the_retired_ones()
    {
        var sets = ReconciliationSets.Of(ReconciliationCatalog.CheckSets(), ReconciliationCatalog.NoticeSets());

        var references = typeof(LedgerReferenceKind).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && field.FieldType == typeof(short))
            .ToDictionary(field => field.Name, field => (short)field.GetRawConstantValue()!);
        Assert.True(references.Count >= 37, $"{references.Count} reference kinds read");
        Assert.Equal(37, references[nameof(LedgerReferenceKind.HouseFundMove)]);
        Assert.Equal(
            RetiredKinds.References.Order(StringComparer.Ordinal),
            references.Where(kind => !sets.ClaimedReferenceKinds.Contains(kind.Value)).Select(kind => kind.Key).Order(StringComparer.Ordinal));
        Assert.Empty(sets.ClaimedReferenceKinds.Except(references.Values));

        var accounts = Enum.GetValues<AccountKind>();
        Assert.True(accounts.Length >= 39, $"{accounts.Length} account kinds read");
        Assert.Contains(AccountKind.MoneyRequestHold, accounts);
        Assert.Equal(RetiredKinds.Accounts.Order(), accounts.Where(kind => !sets.ClaimedAccountKinds.Contains((short)kind)).Order());
        Assert.Empty(sets.ClaimedAccountKinds.Except(accounts.Select(kind => (short)kind)));
    }

    [Fact]
    public async Task A_kind_with_rows_that_no_set_of_the_host_claims_makes_the_run_unclean_by_kind()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (winner, _) = await PlaySicboAsync(db);

        // Everything claimed: clean.
        var all = await Reconciler(db, ReconciliationCatalog.CheckSets()).RunAsync(Ct);
        Assert.True(all.IsClean, string.Join("; ", all.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));

        // A host without a block whose kinds hold nothing here (Xì Dách: no round, no escrow): clean — what is not here needs no check.
        var withoutXiDach = await Reconciler(db, ReconciliationCatalog.CheckSets().Where(set => set is not XiDachReconciliation)).RunAsync(Ct);
        Assert.True(withoutXiDach.IsClean, string.Join("; ", withoutXiDach.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));

        // Nor without the card tables', whose accounts the migrations opened here (V013's 16 rake accounts) but no money ever reached.
        Assert.True(
            await CountAsync(db, $"SELECT count(*) FROM ledger.account WHERE kind = {(short)AccountKind.HouseRakePending} AND balance = 0 AND entry_seq = 0") > 0,
            "no rake account without money: the case reads nothing");
        var withoutCardTables = await Reconciler(db, ReconciliationCatalog.CheckSets().Where(set => set is not CardTablesReconciliation)).RunAsync(Ct);
        Assert.True(withoutCardTables.IsClean, string.Join("; ", withoutCardTables.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));

        // A host without Sicbo's block: its rounds' transactions (SicboRound, 5) and its escrows (SicboRoundEscrow, 21) are no one's.
        var withoutSicbo = await Reconciler(db, ReconciliationCatalog.CheckSets().Where(set => set is not SicboReconciliation)).RunAsync(Ct);
        Assert.Equal(
            [(ReconciliationCheck.ReferenceKindHasItsChecks, (long?)LedgerReferenceKind.SicboRound), (ReconciliationCheck.AccountKindHasItsChecks, (long?)(short)AccountKind.SicboRoundEscrow)],
            withoutSicbo.Violations.Select(v => (v.Check, v.Subject)));
        Assert.Contains("no set of this host claims", withoutSicbo.Violations[0].Detail, StringComparison.Ordinal);
        Assert.Contains("(sicbo_round_escrow)", withoutSicbo.Violations[1].Detail, StringComparison.Ordinal);

        // A kind no code knows, brought in by the owner. Its account alone, no money in it: clean.
        await OutboxTestSupport.ExecuteAsync(
            db.Admin,
            "INSERT INTO ledger.account_kind (code, name, allow_negative, singleton) VALUES (99, 'claims_unknown', false, false)");
        var stranger = new AccountId(await CountAsync(
            db, "INSERT INTO ledger.account (kind, allow_negative, singleton, owner_id, asset) VALUES (99, false, false, 1, 1) RETURNING id"));
        var empty = await Reconciler(db, ReconciliationCatalog.CheckSets()).RunAsync(Ct);
        Assert.True(empty.IsClean, string.Join("; ", empty.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));

        // A transfer about it, into that account: both kinds are no one's.
        await db.Ledger.PostAsync(
            LedgerCommand.Create(IdempotencyKey.From("claims:unknown:1"), TransactionKind.Transfer, [new Posting(winner, -1), new Posting(stranger, 1)], new LedgerReference(99, 1)),
            Ct);
        var unknown = await Reconciler(db, ReconciliationCatalog.CheckSets()).RunAsync(Ct);
        Assert.Equal(
            [(ReconciliationCheck.ReferenceKindHasItsChecks, (long?)99), (ReconciliationCheck.AccountKindHasItsChecks, (long?)99)],
            unknown.Violations.Select(v => (v.Check, v.Subject)));
        Assert.Contains("(claims_unknown)", unknown.Violations[1].Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// The scan of the reference kinds ends on a NULL (no kind above the last): it is no kind, and is not reported even when nothing is
    /// claimed — a host's run always claims the ledger's own Player, so no run reaches this case; the statement read directly does.
    /// </summary>
    [Fact]
    public async Task The_end_of_the_scan_of_reference_kinds_is_no_kind_even_when_nothing_is_claimed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await PlaySicboAsync(db);

        await using var command = db.App.CreateCommand(LedgerReconciler.ReferenceKindClaimSql);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = LedgerReconciler.MaxListedPerCheck });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = Array.Empty<short>() });
        var kinds = new List<long?>();
        await using (var reader = await command.ExecuteReaderAsync(Ct))
        {
            while (await reader.ReadAsync(Ct))
            {
                kinds.Add(await reader.IsDBNullAsync(0, Ct) ? null : reader.GetInt64(0));
            }
        }

        Assert.Contains((long?)LedgerReferenceKind.SicboRound, kinds);
        Assert.DoesNotContain(null, kinds);
    }

    /// <summary>One number the owner reads (or writes and returns).</summary>
    private static async Task<long> CountAsync(TestDatabase db, string sql)
    {
        await using var command = db.Admin.CreateCommand(sql);
        return Convert.ToInt64(await command.ExecuteScalarAsync(Ct), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static LedgerReconciler Reconciler(TestDatabase db, IEnumerable<IReconciliationCheckSet> checks) =>
        new(
            db.App,
            new OutboxMonitor(db.App),
            // A threshold no test reaches: no relay runs here, and the outbox fills with the rounds' balance changes.
            Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            new RecordingLogger<LedgerReconciler>(),
            checks: checks);

    /// <summary>A Sicbo round played to its settlement through the real store: its money under SicboRound and in its own escrow.</summary>
    private static async Task<(AccountId Winner, AccountId Loser)> PlaySicboAsync(TestDatabase db)
    {
        var world = await SicboWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var winner = await world.Players.PlayerAsync(100_000, Ct);
        var loser = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.BettingAsync(lease, SicboWorld.Draw(new Dice(2, 2, 5)), Ct);
        await world.BetAsync(round.Id, Ct, SicboWorld.Request(winner, 1, (Xiu, 10_000)), SicboWorld.Request(loser, 1, (3, 5_000)));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(26), Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        return (winner.Main, loser.Main);
    }
}
