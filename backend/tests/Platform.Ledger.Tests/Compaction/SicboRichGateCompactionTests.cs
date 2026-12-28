using Games.Sicbo;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Sicbo;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Sicbo;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Compaction;

/// <summary>
/// Sicbo Super's raised gates in the ledger compaction (V1009): game.sicbo_round_rich_gate names its round by a foreign key,
/// so a batch holding a round that raised one would be refused whole (23503) and rolled back — the way Lô Đề's set results
/// stopped P7b for eleven nights (V555). A batch of kind 5 counts and deletes them with the round's other detail, before the
/// round; the newest round of the version stays with its own, and no balance moves.
/// </summary>
public sealed class SicboRichGateCompactionTests(PostgresFixture fixture)
{
    private const int DoubleTwo = 6;   // Đôi 2, 1:11
    private const int TotalNine = 44;  // Tổng 9, 1:7

    private static readonly TimeSpan Forty = TimeSpan.FromDays(40);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_super_round_over_thirty_days_takes_its_raised_gates_with_it_and_the_newest_keeps_its_own()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var super = await SicboWorld.CreateAsync(
            db,
            Ct,
            gameId: SicboVariants.SuperGameId,
            richGateDraws: new RaisingGates((DoubleTwo, GateBonusBadge.Doubled), (TotalNine, GateBonusBadge.Tripled)));
        var lease = await super.LeaseAsync(cancellationToken: Ct);
        var player = await super.Players.PlayerAsync(100_000, Ct);

        // Two rounds of 3407, each raising two gates: the older one is what a batch takes, the newest of a game always stays.
        var older = await PlayAsync(super, lease, player);
        var newest = await PlayAsync(super, lease, player);
        Assert.Equal(2, (await super.Store.ReadRichGatesAsync(older.Id, Ct)).Count);
        Assert.Equal(2, (await super.Store.ReadRichGatesAsync(newest.Id, Ct)).Count);
        Assert.Equal(4L, await db.ScalarAsync<long>("SELECT count(*) FROM game.sicbo_round_rich_gate"));

        var balances = await world.BalancesAsync();
        var lifetimes = await world.LifetimesAsync();
        await world.AgeAsync(Forty);

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        var compacted = summary.Compacted.Single(kind => kind.ReferenceKind == LedgerReferenceKind.SicboRound);
        Assert.Equal("sicbo", compacted.Game);
        // The batch counts the raised gates it deletes: the older round's two, and no more.
        Assert.Equal(2L, compacted.RowsDeleted["game.sicbo_round_rich_gate"]);

        // The older round and its gates are gone; the newest keeps all of its own.
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.sicbo_round WHERE id = {older.Id}"));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.sicbo_round_rich_gate WHERE round_id = {older.Id}"));
        RaisedGate[] kept =
        [
            new(DoubleTwo, 11, 22, GateBonusBadge.Doubled),
            new(TotalNine, 7, 21, GateBonusBadge.Tripled),
        ];
        Assert.Equal(kept, await super.Store.ReadRichGatesAsync(newest.Id, Ct));
        Assert.Equal(2L, await db.ScalarAsync<long>("SELECT count(*) FROM game.sicbo_round_rich_gate"));

        // Nothing of the money moved, and the books still add up.
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(lifetimes, await world.LifetimesAsync());
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));
    }

    /// <summary>
    /// V1009 redefines ledger.compact_rounds as V590 does but for ONE edit: a batch of kind 5 counts the raised gates of its
    /// rounds, so the loop deletes them before the rounds. Every migration is read in the order EF applies them.
    /// </summary>
    [Fact]
    public void The_compaction_function_is_V590_s_but_for_the_raised_gates()
    {
        const string V590 = "20261214060000_BanCaHaiThan";
        const string V1009 = "20261228214000_SicboSuper";
        var definitions = KeptJackpotPopTests.CompactRoundsDefinitions();
        var at = definitions.FindIndex(d => d.Id == V1009);
        Assert.True(at > 0);
        Assert.Equal(V590, definitions[at - 1].Id);

        var expected = KeptJackpotPopTests.FunctionOf(definitions[at - 1].Sql, KeptJackpotPopTests.CompactRoundsDefinition);
        const string Old =
            "                   'game.sicbo_round_player', (SELECT count(*) FROM game.sicbo_round_player AS x WHERE x.round_id = ANY (p_round_ids)),\n";
        const string New = Old +
            "                   'game.sicbo_round_rich_gate', (SELECT count(*) FROM game.sicbo_round_rich_gate AS x WHERE x.round_id = ANY (p_round_ids)),\n";
        Assert.Equal(1, expected.Split(Old).Length - 1);
        expected = expected.Replace(Old, New, StringComparison.Ordinal);

        var actual = KeptJackpotPopTests.FunctionOf(definitions[at].Sql, KeptJackpotPopTests.CompactRoundsDefinition);
        var from = Enumerable.Range(0, Math.Min(expected.Length, actual.Length)).FirstOrDefault(i => expected[i] != actual[i], Math.Min(expected.Length, actual.Length));
        Assert.True(
            expected == actual,
            $"V1009's ledger.compact_rounds differs from V590's but for the raised gates, from character {from}: " +
            $"\"{actual.Substring(from, Math.Min(80, actual.Length - from))}\" where V590 and the edit have \"{expected.Substring(from, Math.Min(80, expected.Length - from))}\". " +
            "Never edit V1009 once production has it: a change to the function goes in a migration after it, and this test learns it.");
    }

    /// <summary>One whole round of Sicbo Super: a bet on each of the two gates the script raises, closed and settled.</summary>
    private static async Task<SicboRoundRecord> PlayAsync(SicboWorld super, SicboLease lease, TestPlayer player)
    {
        var round = await super.BettingAsync(lease, super.DrawOf(CompactionWorld.Nine), Ct);
        await super.BetAsync(round.Id, Ct, SicboWorld.Request(player, 1, (DoubleTwo, 1_000), (TotalNine, 1_000)));
        await super.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        Assert.True(await super.Store.CloseAsync(lease, round.Id, Ct));
        await super.ShiftAsync(round.Id, TimeSpan.FromSeconds(26), Ct);
        Assert.True(await super.Store.SettleAsync(lease, round.Id, Ct));
        return round;
    }
}
