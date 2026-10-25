using System.Globalization;
using Games.XocDia;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.XocDia;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.XocDia;

/// <summary>
/// The family's two versions on one database (V027; the lead's ask of 2026-10-16): Tứ Linh (gid 14, four rooms) and the
/// classic game (gid 9, six rooms) share game.xocdia_* and the ledger, and a store is one version's. They play in the SAME
/// room index — room 0 of each — so nothing but the game tells their rows apart: bets, settlement, voids, history, the
/// ranking and the shown rounds are each the version's own, and a round id of the other version is, to a store, a round that
/// does not exist — no read returns its rows, no transition or payout moves it, and a bet batch for it is refused with no row
/// written and no coin moved (its escrow, the round's own account, may be made empty by the batch's lock list). The chat's:
/// XocDiaChatStoreTests; the reconciliation's: XocDiaReconciliationTests; the compaction's: XocDiaCompactionTests.
/// </summary>
public sealed class XocDiaTwoVersionsTests(PostgresFixture fixture)
{
    private const int FourRed = 0;
    private const int Even = 2;
    private const int Odd = 5;

    // rt = 0, four red: Chẵn and 4 Đỏ win, Lẻ loses.
    private static readonly RoundDraw Red = XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(0));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// Each version numbers its own rooms from #1 and has one live round per room of its own; the classic game has rooms 4 and
    /// 5, Tứ Linh has not, and the table refuses a round of a room its game does not have, or of a game not of the family.
    /// </summary>
    [Fact]
    public async Task Each_version_numbers_its_own_rooms_and_the_table_refuses_a_room_its_game_does_not_have()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var tuLinh = await XocDiaWorld.CreateAsync(db, Ct);
        var classic = await XocDiaWorld.CreateAsync(db, XocDiaWorld.ClassicGameId, XocDiaWorld.ClassicRooms, Ct);
        var tuLinhLease = await tuLinh.LeaseAsync(cancellationToken: Ct);
        var classicLease = await classic.LeaseAsync(cancellationToken: Ct);

        var tuLinhRoom0 = await tuLinh.OpenAsync(tuLinhLease, 0, Red, Ct);
        var classicRoom0 = await classic.OpenAsync(classicLease, 0, Red, Ct);
        var classicRoom5 = await classic.OpenAsync(classicLease, 5, Red, Ct);

        Assert.Equal((1L, 1L, 1L), (tuLinhRoom0.Gn, classicRoom0.Gn, classicRoom5.Gn));
        // Room 0 holds a live round in each version: a second is refused in each, by its own version's.
        Assert.Null(await classic.Store.OpenAsync(classicLease, 0, RoundSchedule.Default, XocDiaWorld.MinimumStake, Red, Ct));
        Assert.Null(await tuLinh.Store.OpenAsync(tuLinhLease, 0, RoundSchedule.Default, XocDiaWorld.MinimumStake, Red, Ct));
        // A lease drives its own version's rooms only.
        Assert.Null(await classic.Store.OpenAsync(tuLinhLease, 1, RoundSchedule.Default, XocDiaWorld.MinimumStake, Red, Ct));

        var tuLinhSeen = await tuLinh.Store.ReadLatestRoundsSeenAsync(Ct);
        var classicSeen = await classic.Store.ReadLatestRoundsSeenAsync(Ct);
        Assert.Equal([0, 1, 2, 3], tuLinhSeen.Rounds.Keys.Order().Select(room => (int)room));
        Assert.Equal([0, 1, 2, 3, 4, 5], classicSeen.Rounds.Keys.Order().Select(room => (int)room));
        Assert.Equal(tuLinhRoom0.Id, tuLinhSeen.Rounds[0]!.Id);
        Assert.Equal((classicRoom0.Id, classicRoom5.Id), (classicSeen.Rounds[0]!.Id, classicSeen.Rounds[5]!.Id));
        Assert.Equal(tuLinhRoom0.Id, (await tuLinh.Store.ReadLatestRoundAsync(0, Ct))!.Id);
        Assert.Equal(classicRoom0.Id, (await classic.Store.ReadLatestRoundAsync(0, Ct))!.Id);

        // The table itself: a copy of a round under a room or a game it may not have, written as the runtime role.
        foreach (var (game, room) in new (int Game, int Room)[] { (14, 4), (9, 6), (16, 0) })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => CopyRoundAsync(db, tuLinhRoom0.Id, game, room));
            Assert.Equal((PostgresErrorCodes.CheckViolation, "ck_xocdia_round_room"), (refused.SqlState, refused.ConstraintName));
        }

        Assert.Equal(3L, await db.ScalarAsync<long>("SELECT count(*) FROM game.xocdia_round"));
    }

    /// <summary>
    /// A bet batch of Tứ Linh's store for the classic game's round in the same room index is refused, and nothing of it is
    /// written: no bet, no gate total, no position, no ledger transaction, no coin moved — the round's escrow is its own,
    /// made by its own game's bet. Every read by a round id of the other version's round finds nothing; its own finds its own.
    /// </summary>
    [Fact]
    public async Task A_round_of_the_other_version_is_to_a_store_a_round_that_does_not_exist()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var tuLinh = await XocDiaWorld.CreateAsync(db, Ct);
        var classic = await XocDiaWorld.CreateAsync(db, XocDiaWorld.ClassicGameId, XocDiaWorld.ClassicRooms, Ct);
        var player = await tuLinh.Players.PlayerAsync(1_000_000, Ct);
        var tuLinhLease = await tuLinh.LeaseAsync(cancellationToken: Ct);
        var classicLease = await classic.LeaseAsync(cancellationToken: Ct);
        var tuLinhRound = await tuLinh.BettingAsync(tuLinhLease, 0, Red, Ct);
        var classicRound = await classic.BettingAsync(classicLease, 0, Red, Ct);
        await classic.BetAsync(classicRound.Id, Ct, XocDiaWorld.Request(player, (Even, 3_000)));
        var asked = XocDiaWorld.Batch(classicRound.Id, XocDiaWorld.Request(player, (Odd, 2_000)));

        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => tuLinh.Store.PostBetBatchAsync(asked, Ct));

        Assert.Contains($"round {classicRound.Id} does not exist in game 14", refused.Message, StringComparison.Ordinal);
        Assert.Equal(1_000_000 - 3_000, await tuLinh.BalanceAsync(player.Main, Ct));
        Assert.Equal(3_000, await classic.EscrowAsync(classicRound.Id, Ct));
        Assert.Equal("1:3000", await db.ScalarAsync<string>(Sql($"SELECT count(*) || ':' || sum(amount) FROM game.xocdia_bet WHERE round_id = {classicRound.Id}")));
        Assert.Equal($"{Even}:3000", await db.ScalarAsync<string>(Sql($"SELECT string_agg(gate || ':' || stake, ',') FROM game.xocdia_round_gate WHERE round_id = {classicRound.Id}")));
        Assert.Equal(3_000L, await db.ScalarAsync<long>(Sql($"SELECT stake FROM game.xocdia_round_player WHERE round_id = {classicRound.Id}")));
        Assert.Equal(1L, await db.ScalarAsync<long>(Sql($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.XocDiaRound} AND reference_id = {classicRound.Id}")));
        Assert.Equal(1L, await db.ScalarAsync<long>(Sql($"SELECT count(*) FROM ledger.account WHERE kind = {(short)AccountKind.XocDiaRoundEscrow} AND owner_id = {classicRound.Id}")));
        Assert.Null(await tuLinh.Store.ReadBetBatchFateAsync(asked, Ct));

        // Every read by a round id: nothing of the other version's round; the classic store reads its own.
        Assert.Null(await tuLinh.Store.ReadRoundAsync(classicRound.Id, Ct));
        Assert.Empty(await tuLinh.Store.ReadGateTotalsAsync(classicRound.Id, Ct));
        Assert.Empty(await tuLinh.Store.ReadRoundBetsAsync(classicRound.Id, Ct));
        Assert.Empty(await tuLinh.Store.ReadNamedBetsAfterAsync(classicRound.Id, 0, Ct));
        Assert.Empty(await tuLinh.Store.ReadRoundPlayersAsync(classicRound.Id, Ct));
        Assert.Empty(await tuLinh.Store.ReadPlayerStakesAsync(classicRound.Id, [player.Id], Ct));
        Assert.Equal(classicRound.Id, (await classic.Store.ReadRoundAsync(classicRound.Id, Ct))!.Id);
        Assert.Equal(new Dictionary<int, long> { [Even] = 3_000 }, await classic.Store.ReadGateTotalsAsync(classicRound.Id, Ct));
        Assert.Single(await classic.Store.ReadRoundBetsAsync(classicRound.Id, Ct));
        Assert.Single(await classic.Store.ReadNamedBetsAfterAsync(classicRound.Id, 0, Ct));
        Assert.Single(await classic.Store.ReadRoundPlayersAsync(classicRound.Id, Ct));
        Assert.Equal(new Dictionary<int, long> { [Even] = 3_000 }, (await classic.Store.ReadPlayerStakesAsync(classicRound.Id, [player.Id], Ct))[player.Id]);
        // And the other way round: the classic store finds nothing of Tứ Linh's round in room 0.
        Assert.Null(await classic.Store.ReadRoundAsync(tuLinhRound.Id, Ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => classic.BetAsync(tuLinhRound.Id, Ct, XocDiaWorld.Request(player, (Even, 1_000))));
        Assert.Equal(1_000_000 - 3_000, await tuLinh.BalanceAsync(player.Main, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>(Sql($"SELECT count(*) FROM game.xocdia_bet WHERE round_id = {tuLinhRound.Id}")));
        // Tứ Linh's round had no bet, so no escrow: the refused batch's lock list made it — the round's own account, which the
        // ledger names before the round is read (IXocDiaRoundStore) — and left it empty, with no entry.
        Assert.Equal(0L, await tuLinh.EscrowAsync(tuLinhRound.Id, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>(Sql($"""
            SELECT count(*) FROM ledger.entry AS e JOIN ledger.account AS a ON a.id = e.account_id
             WHERE a.kind = {(short)AccountKind.XocDiaRoundEscrow} AND a.owner_id = {tuLinhRound.Id}
            """)));
    }

    /// <summary>
    /// No transition of a store moves the other version's round, whoever holds which lease: not a freeze to void while it is
    /// betting, not the close once it is due, not the settlement, not the void. Its own store moves it, every step.
    /// </summary>
    [Fact]
    public async Task No_transition_of_a_store_moves_the_other_versions_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var tuLinh = await XocDiaWorld.CreateAsync(db, Ct);
        var classic = await XocDiaWorld.CreateAsync(db, XocDiaWorld.ClassicGameId, XocDiaWorld.ClassicRooms, Ct);
        var player = await tuLinh.Players.PlayerAsync(1_000_000, Ct);
        var tuLinhLease = await tuLinh.LeaseAsync(cancellationToken: Ct);
        var classicLease = await classic.LeaseAsync(cancellationToken: Ct);
        var played = await classic.BettingAsync(classicLease, 0, Red, Ct);
        var refunded = await classic.BettingAsync(classicLease, 1, Red, Ct);
        await classic.BetAsync(played.Id, Ct, XocDiaWorld.Request(player, (Even, 10_000)));
        await classic.BetAsync(refunded.Id, Ct, XocDiaWorld.Request(player, (Odd, 4_000)));

        foreach (var lease in new[] { tuLinhLease, classicLease })
        {
            Assert.False(await tuLinh.Store.FreezeForVoidAsync(lease, played.Id, Ct));
        }

        Assert.True(await classic.Store.FreezeForVoidAsync(classicLease, refunded.Id, Ct));
        Assert.False(await tuLinh.Store.VoidAsync(tuLinhLease, refunded.Id, Ct));
        Assert.False(await tuLinh.Store.VoidAsync(classicLease, refunded.Id, Ct));
        Assert.Equal(XocDiaRoundStatus.Voiding, (await classic.Store.ReadRoundAsync(refunded.Id, Ct))!.Status);
        Assert.True(await classic.Store.VoidAsync(classicLease, refunded.Id, Ct));

        await classic.ShiftAsync(played.Id, TimeSpan.FromSeconds(25), Ct);
        foreach (var lease in new[] { tuLinhLease, classicLease })
        {
            Assert.False(await tuLinh.Store.CloseAsync(lease, played.Id, Ct));
            Assert.False(await tuLinh.Store.FreezeMissedCloseAsync(lease, played.Id, Ct));
        }

        Assert.Equal(XocDiaRoundStatus.Open, (await classic.Store.ReadRoundAsync(played.Id, Ct))!.Status);
        Assert.True(await classic.Store.CloseAsync(classicLease, played.Id, Ct));
        // A batch's fate, asked once its round is no longer open (the bet writer's resend): of the other version's round, none.
        var resent = XocDiaWorld.Batch(played.Id, XocDiaWorld.Request(player, (Even, 10_000)));
        Assert.Null(await tuLinh.Store.ReadBetBatchFateAsync(resent, Ct));
        Assert.NotNull(await classic.Store.ReadBetBatchFateAsync(resent, Ct));
        await classic.ShiftAsync(played.Id, TimeSpan.FromSeconds(10), Ct);
        foreach (var lease in new[] { tuLinhLease, classicLease })
        {
            Assert.False(await tuLinh.Store.SettleAsync(lease, played.Id, Ct));
        }

        Assert.Equal(XocDiaRoundStatus.Closed, (await classic.Store.ReadRoundAsync(played.Id, Ct))!.Status);
        Assert.True(await classic.Store.SettleAsync(classicLease, played.Id, Ct));

        // Four red: Chẵn pays 10,000 × 1.98; the refund gave the 4,000 back. One settlement, one void: the classic store's.
        Assert.Equal(1_000_000 - 10_000 + 19_800, await tuLinh.BalanceAsync(player.Main, Ct));
        Assert.Equal("20:2,21:1,22:1", await db.ScalarAsync<string>(Sql($"""
            SELECT string_agg(kind || ':' || n, ',' ORDER BY kind)
              FROM (SELECT kind, count(*) AS n FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.XocDiaRound} GROUP BY kind) AS k
            """)));
    }

    /// <summary>
    /// A player who plays room 0 of both versions: each round is settled — or refunded — by its own version, and each version's
    /// history, ranking and shown rounds of room 0 are its own rounds only.
    /// </summary>
    [Fact]
    public async Task Settlement_history_ranking_and_shown_rounds_are_each_versions_own_in_the_same_room()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var tuLinh = await XocDiaWorld.CreateAsync(db, Ct);
        var classic = await XocDiaWorld.CreateAsync(db, XocDiaWorld.ClassicGameId, XocDiaWorld.ClassicRooms, Ct);
        var player = await tuLinh.Players.PlayerAsync(1_000_000, Ct);
        var tuLinhLease = await tuLinh.LeaseAsync(cancellationToken: Ct);
        var classicLease = await classic.LeaseAsync(cancellationToken: Ct);

        var tuLinhRound = await tuLinh.BettingAsync(tuLinhLease, 0, Red, Ct);
        var classicRound = await classic.BettingAsync(classicLease, 0, Red, Ct);
        await tuLinh.BetAsync(tuLinhRound.Id, Ct, XocDiaWorld.Request(player, (Even, 1_000)));
        await classic.BetAsync(classicRound.Id, Ct, XocDiaWorld.Request(player, (Odd, 3_000), (FourRed, 1_000)));
        await SettleAsync(tuLinh, tuLinhLease, tuLinhRound);
        await SettleAsync(classic, classicLease, classicRound);
        var classicRefunded = await classic.BettingAsync(classicLease, 0, Red, Ct);
        await classic.BetAsync(classicRefunded.Id, Ct, XocDiaWorld.Request(player, (Even, 1_000)));
        Assert.True(await classic.Store.FreezeForVoidAsync(classicLease, classicRefunded.Id, Ct));
        Assert.True(await classic.Store.VoidAsync(classicLease, classicRefunded.Id, Ct));
        var now = DateTimeOffset.UtcNow;

        // Four red: Tứ Linh's Chẵn pays 1,000 × 1.98; the classic game's 4 Đỏ pays 1,000 × 15.84 and its Lẻ loses 3,000.
        Assert.Equal(1_000_000 - 1_000 + 1_980 - 4_000 + 15_840, await tuLinh.BalanceAsync(player.Main, Ct));
        Assert.Equal(
            [(tuLinhRound.Gn, XocDiaRoundStatus.Settled, 1_000L, (long?)1_980)],
            (await tuLinh.Store.ReadPlayerHistoryAsync(0, player.Id, 10, 0, Ct)).Select(round => (round.Gn, round.Status, round.Stake, round.Returned)));
        Assert.Equal(
            [(classicRefunded.Gn, XocDiaRoundStatus.Voided, 1_000L, (long?)null), (classicRound.Gn, XocDiaRoundStatus.Settled, 4_000L, (long?)15_840)],
            (await classic.Store.ReadPlayerHistoryAsync(0, player.Id, 10, 0, Ct)).Select(round => (round.Gn, round.Status, round.Stake, round.Returned)));
        Assert.Equal(
            [(player.Id, 1_000L)],
            (await tuLinh.Store.ReadTopBettorsAsync(0, now.AddHours(-1), now.AddHours(1), 10, Ct)).Select(bettor => (bettor.PlayerId, bettor.Total)));
        Assert.Equal(
            [(player.Id, 4_000L)],
            (await classic.Store.ReadTopBettorsAsync(0, now.AddHours(-1), now.AddHours(1), 10, Ct)).Select(bettor => (bettor.PlayerId, bettor.Total)));
        Assert.Equal([tuLinhRound.Id], (await tuLinh.Store.ReadShownRoundsAsync(0, 10, Ct)).Select(round => round.Id));
        Assert.Equal([classicRefunded.Id, classicRound.Id], (await classic.Store.ReadShownRoundsAsync(0, 10, Ct)).Select(round => round.Id));
    }

    private static async Task SettleAsync(XocDiaWorld world, XocDiaLease lease, XocDiaRoundRecord round)
    {
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(25), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(120), Ct);
    }

    /// <summary>A copy of a round's row under another game and room, inserted as the runtime role as a store's opening would.</summary>
    private static async Task CopyRoundAsync(TestDatabase db, long roundId, int game, int room)
    {
        await using var command = db.App.CreateCommand(Sql($"""
            INSERT INTO game.xocdia_round (game_id, room, gn, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at,
                                           coin1, coin2, coin3, coin4, result_key, md5)
            SELECT {game}, {room}, r.gn + 100, r.min_stake, r.opens_at, r.betting_at, r.closes_at, r.reveals_at, r.settles_at, r.ends_at,
                   r.coin1, r.coin2, r.coin3, r.coin4, r.result_key, r.md5
              FROM game.xocdia_round AS r
             WHERE r.id = {roundId}
            """));
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static string Sql(FormattableString sql) => sql.ToString(CultureInfo.InvariantCulture);
}
