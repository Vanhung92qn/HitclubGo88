using Games.Blackjack;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Blackjack;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Ledger.Tests.Blackjack;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.Ledger.Tests.Blackjack.BlackjackWorld;

namespace Platform.Ledger.Tests.Compaction;

/// <summary>
/// Blackjack's rounds in the ledger compaction and the statistics (V161): over 30 days they go whole — their hands, pair bets, positions, every ledger
/// transaction that names them, of which a round has several, and their escrow — and the game's newest is kept. Not one balance moves and not one player's
/// lifetime changes by a coin. A request sent again after its round was compacted is refused and moves no money.
/// </summary>
public sealed class BlackjackCompactionTests(PostgresFixture fixture)
{
    private static readonly TimeSpan Forty = TimeSpan.FromDays(40);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Blackjack_rounds_over_thirty_days_go_whole_its_newest_stays_and_no_balance_or_lifetime_moves()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var blackjack = await BlackjackWorld.CreateAsync(db, Ct);
        var lease = await blackjack.LeaseAsync(cancellationToken: Ct);
        var a = await blackjack.SeatedAsync(100_000, cancellationToken: Ct);
        var b = await blackjack.SeatedAsync(100_000, cancellationToken: Ct);

        // Settled, with a pair hit at the deal and a surrender on the way: three settle transactions in one round. The bets are kept as the
        // client sent them, under their request ids, to be sent again once the round is compacted.
        var settled = await blackjack.OpenAsync(lease, cancellationToken: Ct);
        BlackjackBetOrder[] settledBets =
        [
            new(Guid.NewGuid(), settled, Room, a.Id, 2_000),
            new(Guid.NewGuid(), settled, Room, b.Id, 1_000),
            new(Guid.NewGuid(), settled, Room, a.Id, 1_000, b.Id),
        ];
        foreach (var bet in settledBets)
        {
            Assert.Null((await blackjack.Store.PlaceBetAsync(bet, Ct)).Refusal);
        }

        await blackjack.DealAsync(lease, settled, new Stacked(C(9), C(8), C(10), C(7), C(8, 1), C(9)), cancellationToken: Ct);
        await blackjack.MoveAsync(settled, a, MoveKind.Surrender, cancellationToken: Ct);
        await blackjack.EndCheckingAsync(lease, settled, cancellationToken: Ct);
        await blackjack.MoveAsync(settled, b, MoveKind.Stand, cancellationToken: Ct);
        Assert.True(await blackjack.Store.SettleAsync(lease, settled, Room, new Stacked(), Ct));
        await EndAsync(db, settled);

        // Voided before the deal.
        var voided = await blackjack.OpenAsync(lease, cancellationToken: Ct);
        var voidedBet = new BlackjackBetOrder(Guid.NewGuid(), voided, Room, a.Id, 1_000);
        Assert.Null((await blackjack.Store.PlaceBetAsync(voidedBet, Ct)).Refusal);
        Assert.True(await blackjack.Store.FreezeForVoidAsync(lease, voided, Ct));
        Assert.True(await blackjack.Store.VoidAsync(lease, voided, Room, Ct));

        // Nobody bet: a row, no money.
        var empty = await blackjack.OpenAsync(lease, cancellationToken: Ct);
        await blackjack.DealAsync(lease, empty, new Stacked(), cancellationToken: Ct);

        // The newest, settled: kept.
        var newest = await blackjack.OpenAsync(lease, cancellationToken: Ct);
        await blackjack.BetAsync(newest, a, 1_000, cancellationToken: Ct);
        await blackjack.DealAsync(lease, newest, new Stacked(C(10), C(10, 1), C(9), C(8)), cancellationToken: Ct);
        await blackjack.EndCheckingAsync(lease, newest, cancellationToken: Ct);
        await blackjack.MoveAsync(newest, a, MoveKind.Stand, cancellationToken: Ct);
        Assert.True(await blackjack.Store.SettleAsync(lease, newest, Room, new Stacked(), Ct));

        var balances = await world.BalancesAsync();
        var lifetimes = await world.LifetimesAsync();
        Assert.Contains(lifetimes, line => line.StartsWith(FormattableString.Invariant($"{a.Id} 13 "), StringComparison.Ordinal));
        await world.AgeAsync(Forty);

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        var compacted = summary.Compacted.Single(kind => kind.ReferenceKind == LedgerReferenceKind.BlackjackRound);
        Assert.Equal("blackjack", compacted.Game);
        Assert.Equal(3L, compacted.Rounds);
        Assert.Equal(3L, compacted.RowsDeleted["game.blackjack_round"]);
        Assert.Equal(2L, compacted.RowsDeleted["game.blackjack_hand"]);
        Assert.Equal(1L, compacted.RowsDeleted["game.blackjack_pair_bet"]);
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(lifetimes, await world.LifetimesAsync());

        // Only the newest round is left, with its own transactions and escrow; nothing of the others.
        Assert.Equal(newest, await db.ScalarAsync<long>("SELECT string_agg(id::text, ',')::bigint FROM game.blackjack_round"));
        Assert.Equal(0L, await db.ScalarAsync<long>(FormattableString.Invariant($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.BlackjackRound} AND reference_id <> {newest}")));
        Assert.Equal(0L, await db.ScalarAsync<long>(FormattableString.Invariant($"SELECT count(*) FROM ledger.account WHERE kind = {(short)AccountKind.BlackjackRoundEscrow} AND owner_id IN ({settled}, {voided})")));
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));

        // Every request the store took for the three compacted rounds, sent again exactly: the bets and the pair bet under the client's
        // request ids, the deals, the surrender and the stand, the freeze, the void and the settlement. Their keys went with their rounds
        // (bj:bet|pair:{round}:{player}:{request}, bj:deal:{round}, bj:surrender:{round}:{player}:{hand}, bj:void:{round},
        // bj:settle:{round}): each is refused on its round being gone.
        var transactions = await world.TransactionsAsync();
        var written = await world.WrittenAccountsAsync();
        foreach (var bet in settledBets.Append(voidedBet))
        {
            Assert.Equal(BlackjackRefusal.WrongPhase, (await blackjack.Store.PlaceBetAsync(bet, Ct)).Refusal);
        }

        Assert.False(await blackjack.Store.DealAsync(lease, settled, Room, new Stacked(), Ct));
        Assert.False(await blackjack.Store.DealAsync(lease, empty, Room, new Stacked(), Ct));
        Assert.Equal(BlackjackRefusal.WrongPhase, (await blackjack.Store.MoveAsync(settled, Room, a.Id, MoveKind.Surrender, new Stacked(), Ct)).Refusal);
        Assert.Equal(BlackjackRefusal.WrongPhase, (await blackjack.Store.MoveAsync(settled, Room, b.Id, MoveKind.Stand, new Stacked(), Ct)).Refusal);
        Assert.False(await blackjack.Store.FreezeForVoidAsync(lease, voided, Ct));
        Assert.False(await blackjack.Store.VoidAsync(lease, voided, Room, Ct));

        // The settlement reads its round before anything else, and a round it cannot find is the refusal it throws for any round not
        // at the dealer's turn: thrown before an account is opened or locked.
        var settle = await Assert.ThrowsAnyAsync<Exception>(() => blackjack.Store.SettleAsync(lease, settled, Room, new Stacked(), Ct));
        Assert.Equal(typeof(BlackjackRoundStore), settle.GetType().DeclaringType);
        Assert.Equal("RefusedException", settle.GetType().Name);
        Assert.Equal("Refused: WrongPhase.", settle.Message);

        Assert.Equal(transactions, await world.TransactionsAsync());
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(written, await world.WrittenAccountsAsync());
        // The only trace: the empty escrow the bets and the surrender open before their transaction is refused — told, not a fault of the
        // books (the next run sweeps it).
        var report = await world.Reconciler().RunAsync(Ct);
        Assert.Empty(CompactionWorld.BooksViolations(report));
        Assert.Equal(
            new[] { settled, voided }.Order(),
            report.Notices.Where(n => n.Detail.Contains("was opened again by a request sent after it", StringComparison.Ordinal)).Select(n => n.Subject!.Value).Order());
    }

    private static async Task EndAsync(TestDatabase db, long round)
    {
        await using var command = db.Admin.CreateCommand(FormattableString.Invariant($"UPDATE game.blackjack_round SET ends_at = clock_timestamp() - interval '1 second' WHERE id = {round}"));
        await command.ExecuteNonQueryAsync(Ct);
    }
}
