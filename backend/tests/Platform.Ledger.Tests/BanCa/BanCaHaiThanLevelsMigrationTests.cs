using Games.BanCa;
using Games.BanCa.HaiThan;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.BanCa;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.BanCa;

/// <summary>
/// V600 (step B3) on a database with rows (CLAUDE.md §4: a backfill tried on an empty template proves nothing): Thiềm Thừ's sessions,
/// pops and jackpot as B2a's hosts wrote them, Hải Thần's return set by the admin. After it, Hải Thần's rooms 1 and 3 hold its
/// client's seven levels, its room 3's jackpot seeds 5 000 000, every other row is as it was; the database refuses an eighth level
/// for 2400 and keeps ten for 400. It stops — changing nothing — while a 2400 desk exists or while 2400's jackpot account holds an
/// entry (a seed is posted once under its key with its amount: the lead's condition of B-7); an account with no entry yet is no stop.
/// </summary>
public sealed class BanCaHaiThanLevelsMigrationTests(PostgresFixture fixture)
{
    private const string V591 = "20261214061000_BanCaAdminVersions";

    private const string V600 = "20261215080000_BanCaHaiThanLevels";

    private const short ThiemThu = BanCaVersions.ThiemThuGameId;

    private const short HaiThan = BanCaVersions.HaiThanGameId;

    /// <summary>Hải Thần's rooms as V600 writes them, as values: Sunwin's first seven levels of each room.</summary>
    private const string Levels = "1:{100,200,500,1000,2000,5000,10000}:9600|3:{1000,2000,5000,10000,20000,50000,100000}:9500";

    private const string CheckViolation = "23514";

    /// <summary>Hải Thần's room 3 seed after V600 (the lead's B-7); Thiềm Thừ's stays <see cref="BossJackpots.Seed"/>.</summary>
    internal const long HaiThanSeed = 5_000_000;

    /// <summary>A version's room 3 seed on a database of every migration.</summary>
    internal static long SeedOf(short version) => version switch
    {
        ThiemThu => BossJackpots.Seed,
        HaiThan => HaiThanSeed,
        _ => throw new ArgumentOutOfRangeException(nameof(version), version, "No Bắn Cá version."),
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Hai_Thans_rooms_take_seven_levels_and_its_seed_five_million_and_every_other_row_stays()
    {
        var before = "";
        await fixture.MigrateThroughWithStoresAsync(
            V591,
            async db =>
            {
                // B2a's hosts: a session of 400 pops its dragon's jackpot. The admin sets Hải Thần's room 3 return.
                var world = await BanCaWorld.CreateAsync(db, Ct);
                await BanCaHaiThanTests.DragonPopAsync(world, ThiemThu);
                await db.ScalarAsync<object>($"SELECT game.admin_set_banca_rtp({HaiThan}::smallint, 3::smallint, 9500)");

                // What V590 left for 2400: 400's ten levels, 400's seed; no account for its jackpot (as on every stack, 14/12).
                Assert.Equal(
                    "1:{100,200,500,1000,2000,5000,10000,20000,50000,100000}:9600|3:{1000,2000,5000,10000,20000,50000,100000,200000,500000,1000000}:9500",
                    await LevelsAsync(db, HaiThan));
                Assert.Equal("3:50000000:100", await SeedsAsync(db, HaiThan));
                Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.account WHERE kind = 40 AND owner_id = {JackpotOwner}"));
                before = await OthersAsync(db);
                Assert.Contains("pops:1", before, StringComparison.Ordinal);
            },
            async db =>
            {
                Assert.Equal(Levels, await LevelsAsync(db, HaiThan));
                Assert.Equal("3:5000000:100", await SeedsAsync(db, HaiThan));
                Assert.Equal(before, await OthersAsync(db));

                // The store reads them: the rules' limits hold, and the dragon page pays 1 920 000 a ball at the seventh level.
                var store = new BanCaSessionStore(
                    db.App, db.Ledger, BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId), TimeProvider.System, NullLogger<BanCaSessionStore>.Instance);
                var rooms = await store.ReadRoomsAsync(HaiThan, Ct);
                Rooms.Validate(BanCaHaiThanRules.Rules, rooms);
                Assert.Equal([1_920_000L, 3_840_000, 5_760_000, 7_680_000, 9_600_000, 11_520_000],
                    DragonBalls.InfoPage(Rooms.Of(rooms, RoomKind.Dragon) with { RtpBasisPoints = 9_600 }));

                // Its seed is posted once, at the new amount, under its key.
                Assert.Equal(5_000_000L, await store.SeedJackpotAsync(HaiThan, RoomKind.Dragon, Ct));
                Assert.Equal(1L, await db.ScalarAsync<long>(
                    "SELECT count(*) FROM ledger.transaction WHERE idempotency_key = 'banca:seed:2400:3'"));

                // An eighth level for 2400 is refused by the database; 400 keeps its ten.
                var refused = await Assert.ThrowsAsync<PostgresException>(() => db.ScalarAsync<object>(
                    $"UPDATE game.banca_room SET bets = bets || 20000::bigint WHERE game_id = {HaiThan} AND room_kind = 1"));
                Assert.Equal((CheckViolation, "ck_banca_room_levels"), (refused.SqlState, refused.ConstraintName));
                await db.ScalarAsync<object>($"UPDATE game.banca_room SET bets = bets WHERE game_id = {ThiemThu}");
                Assert.Equal(3L, await db.ScalarAsync<long>(
                    $"SELECT count(*) FROM game.banca_room WHERE game_id = {ThiemThu} AND cardinality(bets) = 10"));
            },
            end: V600);
    }

    [Fact]
    public async Task It_stops_while_a_Hai_Than_desk_exists()
    {
        var stopped = await Assert.ThrowsAsync<PostgresException>(() => fixture.MigrateThroughWithStoresAsync(
            V591,
            async db =>
            {
                var world = await BanCaWorld.CreateAsync(db, Ct);
                Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(HaiThan, open: true, "the tests", "open for the tests", Ct));
                Assert.Equal(HaiThan, (await world.Store.OpenDeskAsync(HaiThan, RoomKind.Normal, seed: 1_999, preRoll: TimeSpan.FromSeconds(30), Ct)).GameId);
            },
            _ => throw new InvalidOperationException("V600 ran over a 2400 desk."),
            end: V600));
        Assert.Equal("P0001", stopped.SqlState);
        Assert.Contains("a desk of Ban Ca 2400 exists", stopped.MessageText, StringComparison.Ordinal);
    }

    /// <summary>
    /// The lead's condition of B-7: the seed changes only under an account with no entry — none yet, or one opened and never posted to.
    /// One seeded at V590's 50 000 000 (its key then carries that amount) stops the migration.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task It_changes_the_seed_only_while_the_jackpot_account_holds_no_entry(bool seeded)
    {
        var run = fixture.MigrateThroughWithStoresAsync(
            V591,
            async db =>
            {
                var world = await BanCaWorld.CreateAsync(db, Ct);
                if (seeded)
                {
                    Assert.Equal(50_000_000L, await world.Store.SeedJackpotAsync(HaiThan, RoomKind.Dragon, Ct));
                }
                else
                {
                    await db.Ledger.EnsureAccountAsync(AccountKind.JackpotReal, JackpotOwner, Ct);
                }

                Assert.Equal(seeded ? 1L : 0L, await db.ScalarAsync<long>(
                    $"SELECT entry_seq FROM ledger.account WHERE kind = 40 AND owner_id = {JackpotOwner}"));
            },
            async db => Assert.Equal("3:5000000:100", await SeedsAsync(db, HaiThan)),
            end: V600);

        if (seeded)
        {
            var stopped = await Assert.ThrowsAsync<PostgresException>(() => run);
            Assert.Equal("P0001", stopped.SqlState);
            Assert.Contains("holds entries", stopped.MessageText, StringComparison.Ordinal);
        }
        else
        {
            await run;
        }
    }

    private static long JackpotOwner => BanCaGame.JackpotOwnerOf(HaiThan, RoomKind.Dragon);

    private static Task<string> LevelsAsync(TestDatabase db, short gameId) => db.ScalarAsync<string>(
        $"SELECT string_agg(room_kind || ':' || bets::text || ':' || rtp_bp, '|' ORDER BY room_kind) FROM game.banca_room WHERE game_id = {gameId}");

    private static Task<string> SeedsAsync(TestDatabase db, short gameId) => db.ScalarAsync<string>(
        $"SELECT string_agg(room_kind || ':' || seed || ':' || contribute_bp, '|' ORDER BY room_kind) FROM game.banca_jackpot WHERE game_id = {gameId}");

    /// <summary>
    /// Every row V600 must leave: 400's rooms and jackpots, every desk, session and pop, every version's virtual board and guests,
    /// every account's balance and entries.
    /// </summary>
    private static Task<string> OthersAsync(TestDatabase db) => db.ScalarAsync<string>(
        $"""
        SELECT (SELECT string_agg(t::text, ';' ORDER BY t.room_kind) FROM game.banca_room AS t WHERE t.game_id = {ThiemThu})
               || '|' || (SELECT string_agg(t::text, ';' ORDER BY t.room_kind) FROM game.banca_jackpot AS t WHERE t.game_id = {ThiemThu})
               || '|' || (SELECT string_agg(t::text, ';' ORDER BY t.id) FROM game.banca_desk AS t)
               || '|' || (SELECT string_agg(t::text, ';' ORDER BY t.id) FROM game.banca_session AS t)
               || '|pops:' || (SELECT count(*) FROM game.banca_pop)
               || '|' || (SELECT string_agg(t::text, ';' ORDER BY t.game_id, t.room_kind) FROM game.banca_virtual_board AS t)
               || '|' || (SELECT string_agg(t::text, ';' ORDER BY t.game_id) FROM game.banca_bot_settings AS t)
               || '|' || (SELECT string_agg(t.id || ':' || t.balance || ':' || t.entry_seq, ';' ORDER BY t.id) FROM ledger.account AS t)
        """);
}
