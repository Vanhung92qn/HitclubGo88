using Platform.Core.Ledger;
using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Realtime;

namespace Platform.GameHost.Tests;

/// <summary>
/// What each wire's C5 page reads beyond its seat's Sunwin frames (step C4 of docs/cong/THIET-KE-C5-DOI-B.md §2.7): nothing on Sunwin's, for
/// every table; on the generation-B clients' the balance at every table and the Dealer round's number as <c>roundId</c> at the three whose
/// seats did not tell it. And the balance read itself: a read that failed is no balance — never a 0.
/// </summary>
public sealed class C5DialectExtrasTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Sunwins_pages_read_nothing_beyond_their_seats_frames_at_any_table()
    {
        var dialect = new SunwinC5Dialect(tickets: null!);
        var seen = 0;
        foreach (var sunwinGameId in SimmsJsonC5Dialect.WireGameIds.Values)
        {
            Assert.Equal(C5Extras.None, dialect.ExtrasOf(sunwinGameId));
            seen++;
        }

        Assert.Equal(8, seen);
    }

    [Fact]
    public void A_generation_b_page_reads_its_balance_at_every_table_and_a_round_id_at_xoc_dia_tai_xiu_jp_and_bau_cua_alone()
    {
        var dialect = new SimmsJsonC5Dialect(identity: null!);
        var told = SimmsJsonC5Dialect.WireGameIds.Keys
            .Order(StringComparer.Ordinal)
            .Select(pageGameId => $"{pageGameId}: {dialect.ExtrasOf(pageGameId)}");
        Assert.Equal(
            [
                "lctp_baccarat_77778: C5Extras { Balance = True, RoundId = False }",
                "lctp_baccarat_77779: C5Extras { Balance = True, RoundId = False }",
                "lctp_baucua_77784: C5Extras { Balance = True, RoundId = True }",
                "lctp_dragontiger_314: C5Extras { Balance = True, RoundId = False }",
                "lctp_roulette_77886: C5Extras { Balance = True, RoundId = False }",
                "lctp_sicbo_77782: C5Extras { Balance = True, RoundId = True }",
                "lctp_sicbo_77783: C5Extras { Balance = True, RoundId = False }",
                "lctp_xocdia_77786: C5Extras { Balance = True, RoundId = True }",
            ],
            told);

        // An id no bundle has: nothing is known of what it reads — never a guess.
        Assert.Throws<InvalidOperationException>(() => dialect.ExtrasOf("xd_77786"));
    }

    [Fact]
    public async Task A_balance_read_that_failed_is_no_balance_never_a_0_and_its_failure_is_told_to_the_seat()
    {
        using var gate = new DatabaseGate(RealtimeMetrics.Unread, TimeProvider.System);
        var failures = new List<Exception>();

        var failed = await C5Balance.ReadAsync(
            new DatabaseWork(new NoLedger(), TimeProvider.System, gate), new NoLedger(), playerId: 7, failures.Add, Ct);

        Assert.Null(failed);
        Assert.IsType<NotSupportedException>(Assert.Single(failures));

        var read = await C5Balance.ReadAsync(
            new DatabaseWork(new NoLedger(), TimeProvider.System, gate), new OneBalance(7, 123_456), playerId: 7, failures.Add, Ct);

        Assert.Equal(123_456, read);
        Assert.Single(failures);
    }

    /// <summary>A ledger that holds one player's balances: the main <paramref name="gold"/>, an empty safe.</summary>
    private sealed class OneBalance(long playerId, long gold) : ILedgerAccounts
    {
        public Task<IReadOnlyList<PlayerBalances>> ReadPlayerBalancesAsync(IReadOnlyCollection<long> playerIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PlayerBalances>>(playerIds.Contains(playerId) ? [new PlayerBalances(playerId, gold, 1, 0, 1)] : []);

        public Task<long?> FindBalanceAsync(AccountKind kind, long? ownerId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<AccountId> EnsureAccountAsync(AccountKind kind, long? ownerId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<long> GetBalanceAsync(AccountId account, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<PlayerBalances>> ReadPlayerBalancesTouchedByAsync(long transactionId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
