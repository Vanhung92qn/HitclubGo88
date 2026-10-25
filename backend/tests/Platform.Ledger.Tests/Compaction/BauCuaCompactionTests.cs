using System.Globalization;
using Games.BauCua;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Ledger.Tests.BauCua;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Compaction;

/// <summary>
/// Bầu Cua's rounds in the ledger compaction and the statistics (V022): over 30 days they go as Sicbo's do - whole, with
/// their bets, gate totals, positions, every ledger transaction that names them and their escrow - and each game's newest
/// is kept. Not one balance moves and not one player's lifetime changes by a coin: what a settled round staked and won,
/// and what a voided one gave back, is in the statistics before the detail goes.
/// </summary>
public sealed class BauCuaCompactionTests(PostgresFixture fixture)
{
    private static readonly TimeSpan Forty = TimeSpan.FromDays(40);

    private static readonly Dice DeerDeerCrab = new(Animal.Deer, Animal.Deer, Animal.Crab);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Bau_Cua_rounds_over_thirty_days_go_whole_its_newest_stays_and_no_balance_or_lifetime_moves()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var bauCua = await BauCuaWorld.CreateAsync(db, Ct);
        var lease = await bauCua.LeaseAsync(cancellationToken: Ct);
        var a = await bauCua.Players.PlayerAsync(100_000, Ct);
        var b = await bauCua.Players.PlayerAsync(100_000, Ct);

        // A settled round (a wins on deer, b loses), a voided one (both stakes back), and the newest, settled: kept.
        var settled = await PlaySettledAsync(bauCua, lease, a, b);
        var voided = await bauCua.BettingAsync(lease, DeerDeerCrab, Ct);
        await bauCua.BetAsync(voided.Id, Ct, BauCuaWorld.Request(a, 1, ((int)Animal.Fish, 4_000)), BauCuaWorld.Request(b, 1, ((int)Animal.Crab, 6_000)));
        Assert.True(await bauCua.Store.FreezeForVoidAsync(lease, voided.Id, Ct));
        Assert.True(await bauCua.Store.VoidAsync(lease, voided.Id, Ct));
        await bauCua.ShiftAsync(voided.Id, TimeSpan.FromSeconds(40), Ct);
        var newest = await PlaySettledAsync(bauCua, lease, a, b);

        var balances = await world.BalancesAsync();
        var lifetimes = await world.LifetimesAsync();
        // The statistics count Bầu Cua: game 16's rounds of a, a settled one and a voided one apart from the newest.
        Assert.Contains(lifetimes, line => line.StartsWith(string.Create(CultureInfo.InvariantCulture, $"{a.Id} 16 "), StringComparison.Ordinal));
        await world.AgeAsync(Forty);

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        var compacted = summary.Compacted.Single(kind => kind.ReferenceKind == LedgerReferenceKind.BauCuaRound);
        Assert.Equal("baucua", compacted.Game);
        Assert.Equal(2L, compacted.Rounds);
        Assert.Equal(2L, compacted.RowsDeleted["game.baucua_round"]);
        Assert.True(compacted.RowsDeleted["game.baucua_bet"] >= 4);
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(lifetimes, await world.LifetimesAsync());

        // Only the newest round is left, with its own transactions and escrow; nothing of the two compacted.
        Assert.Equal(newest.Id, await db.ScalarAsync<long>("SELECT string_agg(id::text, ',')::bigint FROM game.baucua_round"));
        Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.BauCuaRound} AND reference_id <> {newest.Id}
            """)));
        Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.account WHERE kind = {(short)AccountKind.BauCuaRoundEscrow} AND owner_id IN ({settled.Id}, {voided.Id})
            """)));
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));
    }

    /// <summary>
    /// Two Bầu Cua versions on one database (the lead, 2026-10-16): Lộc Thú's and Classic's rounds interleaved, 16, 12, 16, 12.
    /// The compaction keeps EACH game's newest — the newest of the table would be Classic's alone — and what it takes of one
    /// game it takes whole, leaving the other's untouched.
    /// </summary>
    [Fact]
    public async Task Rounds_of_two_versions_go_by_their_own_game_and_each_keeps_its_newest()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var locThu = await BauCuaWorld.CreateAsync(db, Ct);
        var classic = await BauCuaWorld.CreateAsync(db, Ct, BauCuaWorld.ClassicGameId);
        var lease16 = await locThu.LeaseAsync(cancellationToken: Ct);
        var lease12 = await classic.LeaseAsync(cancellationToken: Ct);
        var a = await locThu.Players.PlayerAsync(100_000, Ct);
        var b = await locThu.Players.PlayerAsync(100_000, Ct);

        var old16 = await PlaySettledAsync(locThu, lease16, a, b);
        var old12 = await PlaySettledAsync(classic, lease12, a, b);
        var newest16 = await PlaySettledAsync(locThu, lease16, a, b);
        var newest12 = await PlaySettledAsync(classic, lease12, a, b);
        Assert.True(old16.Id < old12.Id && old12.Id < newest16.Id && newest16.Id < newest12.Id);

        var balances = await world.BalancesAsync();
        var lifetimes = await world.LifetimesAsync();
        // The statistics count each game apart: a's lines of game 16 and of game 12.
        Assert.Contains(lifetimes, line => line.StartsWith(string.Create(CultureInfo.InvariantCulture, $"{a.Id} 16 "), StringComparison.Ordinal));
        Assert.Contains(lifetimes, line => line.StartsWith(string.Create(CultureInfo.InvariantCulture, $"{a.Id} 12 "), StringComparison.Ordinal));
        await world.AgeAsync(Forty);

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        var compacted = summary.Compacted.Single(kind => kind.ReferenceKind == LedgerReferenceKind.BauCuaRound);
        Assert.Equal(2L, compacted.Rounds);
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(lifetimes, await world.LifetimesAsync());

        // Each game's newest is left, with its own transactions and escrow; nothing of the two compacted.
        Assert.Equal(
            string.Create(CultureInfo.InvariantCulture, $"12:{newest12.Id},16:{newest16.Id}"),
            await db.ScalarAsync<string>("SELECT string_agg(game_id || ':' || id, ',' ORDER BY game_id) FROM game.baucua_round"));
        Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.transaction
             WHERE reference_kind = {LedgerReferenceKind.BauCuaRound} AND reference_id NOT IN ({newest16.Id}, {newest12.Id})
            """)));
        Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.account WHERE kind = {(short)AccountKind.BauCuaRoundEscrow} AND owner_id IN ({old16.Id}, {old12.Id})
            """)));
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));
    }

    /// <summary>One round played to its settlement: a stakes on deer (two of the three dice: x3 back), b on crab.</summary>
    private static async Task<BauCuaRoundRecord> PlaySettledAsync(BauCuaWorld world, BauCuaLease lease, TestPlayer a, TestPlayer b)
    {
        var round = await world.BettingAsync(lease, DeerDeerCrab, Ct);
        await world.BetAsync(round.Id, Ct, BauCuaWorld.Request(a, 1, ((int)Animal.Deer, 5_000)), BauCuaWorld.Request(b, 1, ((int)Animal.Gourd, 3_000)));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(22), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);
        return round;
    }
}
