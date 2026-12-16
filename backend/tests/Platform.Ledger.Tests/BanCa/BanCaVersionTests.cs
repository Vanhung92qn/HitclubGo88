using Games.BanCa;
using Games.BanCa.HaiThan;
using Games.BanCa.ThiemThu;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.BanCa;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.BanCa;

/// <summary>
/// Bắn Cá's game id as a value (steps B1 and B2a of docs/cong/go88/HOP-DONG-BAN-CA.md): Thiềm Thừ (400) keeps the jackpot owners and the
/// seed keys production holds, Hải Thần (2400) seeds its own under a key of its own, the database names a version's jackpot and its seed
/// key as the code does, and a game id that names no version opens nothing and seeds nothing.
/// </summary>
public sealed class BanCaVersionTests(PostgresFixture fixture)
{
    /// <summary>A game id of no version of Bắn Cá.</summary>
    private const short NoVersion = 401;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Each_version_seeds_its_jackpots_under_a_key_of_its_own_and_Thiem_Thu_under_the_keys_production_holds()
    {
        Assert.Equal("banca:seed:3", BanCaSessionStore.SeedKeyOf(BanCaThiemThuRules.GameId, RoomKind.Dragon));
        Assert.Equal("banca:seed:4", BanCaSessionStore.SeedKeyOf(BanCaThiemThuRules.GameId, RoomKind.Frog));
        Assert.Equal(400_000_000_003, BanCaGame.JackpotOwnerOf(BanCaThiemThuRules.GameId, RoomKind.Dragon));
        Assert.Equal(400_000_000_004, BanCaGame.JackpotOwnerOf(BanCaThiemThuRules.GameId, RoomKind.Frog));
        Assert.Equal("banca:seed:2400:3", BanCaSessionStore.SeedKeyOf(BanCaHaiThanRules.GameId, RoomKind.Dragon));
        Assert.Equal(2_400_000_000_003, BanCaGame.JackpotOwnerOf(BanCaHaiThanRules.GameId, RoomKind.Dragon));

        // Every version's every jackpot room: a key and an owner of its own.
        var jackpots = BanCaVersions.All.SelectMany(game => new[] { RoomKind.Dragon, RoomKind.Frog }.Select(room => (game, room))).ToList();
        Assert.Equal(4, jackpots.Count);
        Assert.Equal(jackpots.Count, jackpots.Select(j => BanCaSessionStore.SeedKeyOf(j.game, j.room)).Distinct().Count());
        Assert.Equal(jackpots.Count, jackpots.Select(j => BanCaGame.JackpotOwnerOf(j.game, j.room)).Distinct().Count());

        Assert.Throws<ArgumentOutOfRangeException>(() => BanCaSessionStore.SeedKeyOf(NoVersion, RoomKind.Dragon));
    }

    [Fact]
    public async Task The_database_names_a_versions_jackpot_and_its_seed_key_as_the_code_does()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var command = db.Admin.CreateCommand(
            $"SELECT {BanCaGame.JackpotOwnerSql("$1", "$2")} || '|' || {BanCaSessionStore.SeedKeySql("$1", "$2")}");
        var game = command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint });
        var room = command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint });
        var named = 0;
        foreach (var gameId in BanCaVersions.All)
        {
            foreach (var kind in new[] { RoomKind.Dragon, RoomKind.Frog })
            {
                game.Value = gameId;
                room.Value = (short)kind;
                Assert.Equal(
                    $"{BanCaGame.JackpotOwnerOf(gameId, kind)}|{BanCaSessionStore.SeedKeyOf(gameId, kind)}",
                    (string)(await command.ExecuteScalarAsync(Ct))!);
                named++;
            }
        }

        // The owner past a smallint's product too: the game id is widened before it.
        await using var widest = db.Admin.CreateCommand($"SELECT {BanCaGame.JackpotOwnerSql($"{short.MaxValue}::smallint", "3::smallint")}");
        Assert.Equal(BanCaGame.JackpotOwnerOf(short.MaxValue, RoomKind.Dragon), (long)(await widest.ExecuteScalarAsync(Ct))!);
        Assert.Equal(4, named);
    }

    /// <summary>
    /// Room 3 of both versions seeded: two jackpots, two seeds, two keys — the house paid both. Under one key the second seed would be the
    /// first's (or a conflict), and one of the two jackpots would hold nothing.
    /// </summary>
    [Fact]
    public async Task Room_3_of_both_versions_is_seeded_twice_under_two_keys()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BanCaWorld.CreateAsync(db, Ct);
        var house = await world.HouseAsync(Ct);

        // Each its own seed: Thiềm Thừ's 50 000 000, Hải Thần's 5 000 000 (V600).
        const long haiThanSeed = BanCaHaiThanLevelsMigrationTests.HaiThanSeed;
        Assert.Equal(BossJackpots.Seed, await world.Store.SeedJackpotAsync(BanCaThiemThuRules.GameId, RoomKind.Dragon, Ct));
        Assert.Equal(haiThanSeed, await world.Store.SeedJackpotAsync(BanCaHaiThanRules.GameId, RoomKind.Dragon, Ct));
        // Asked again, each finds its own: nothing more moves.
        Assert.Equal(haiThanSeed, await world.Store.SeedJackpotAsync(BanCaHaiThanRules.GameId, RoomKind.Dragon, Ct));

        Assert.Equal(
            $"400000000003:{BossJackpots.Seed}:banca:seed:3,2400000000003:{haiThanSeed}:banca:seed:2400:3",
            await db.ScalarAsync<string>(
                $"""
                SELECT string_agg(a.owner_id || ':' || a.balance || ':' || x.idempotency_key, ',' ORDER BY a.owner_id)
                  FROM ledger.account AS a
                  JOIN ledger.entry AS e ON e.account_id = a.id
                  JOIN ledger.transaction AS x ON x.id = e.transaction_id
                 WHERE a.kind = {(short)AccountKind.JackpotReal}
                """));
        Assert.Equal(house - BossJackpots.Seed - haiThanSeed, await world.HouseAsync(Ct));
    }

    [Fact]
    public async Task A_game_id_of_no_version_opens_no_desk_and_seeds_no_jackpot()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BanCaWorld.CreateAsync(db, Ct);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => world.Store.OpenDeskAsync(NoVersion, RoomKind.Dragon, seed: 1, TimeSpan.Zero, Ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => world.Store.OpenDeskAsync(NoVersion, RoomKind.Normal, seed: 1, TimeSpan.Zero, Ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => world.Store.SeedJackpotAsync(NoVersion, RoomKind.Frog, Ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => world.Store.FindSeatAsync(NoVersion, RoomKind.Normal, Ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => world.Store.ReadJackpotsAsync(NoVersion, Ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => world.Store.ReadLeversAsync(NoVersion, RoomKind.Normal, Ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => world.Store.ReadRoomsAsync(NoVersion, Ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => world.Store.ReadBotSettingsAsync(NoVersion, Ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => world.Store.ReadVirtualRoomAsync(NoVersion, RoomKind.Dragon, Ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => world.Store.ReadPopsAfterAsync(NoVersion, 0, 10, Ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => world.Store.ReadPopPageAsync(NoVersion, (short)RoomKind.Dragon, [], 0, 5, Ct));

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.banca_desk"));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.account WHERE kind = {(short)AccountKind.JackpotReal}"));

        // Thiềm Thừ's, the same calls: what they refused is the game id, nothing else.
        await world.DeskAsync(RoomKind.Dragon, Ct);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.banca_desk"));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.account WHERE kind = {(short)AccountKind.JackpotReal}"));
    }

    /// <summary>
    /// Hải Thần's room 4 is in the database (V605): its row, the gods' two jackpots — Golden 79 and Silver 39, full at 80 000 000 and
    /// 10 000 000 — and no jackpot of the room's own; a desk of it seeds both, each under its owner and key with the pot in them. Its rules
    /// have it since step P4c (<see cref="BanCaRules.Rooms"/> of 2400: rooms 1, 3 and 4, room 4's boss the gods), so its hosts open it.
    /// </summary>
    [Fact]
    public async Task Hai_Than_has_room_4_with_the_gods_jackpots_in_the_database_and_in_its_rules()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BanCaWorld.CreateAsync(db, Ct);

        Assert.Equal([RoomKind.Normal, RoomKind.Dragon, RoomKind.Frog], BanCaRules.Of(BanCaHaiThanRules.GameId).Rooms);
        Assert.Equal(RoomBoss.Gods, BanCaRules.Of(BanCaHaiThanRules.GameId).PlanOf(RoomKind.Frog).Boss);
        Assert.Equal(
            [RoomKind.Normal, RoomKind.Dragon, RoomKind.Frog],
            (await world.Store.ReadRoomsAsync(BanCaHaiThanRules.GameId, Ct)).Select(room => room.Kind));
        Assert.Equal(
            "39:2000000:10000000|79:10000000:80000000",
            await db.ScalarAsync<string>("SELECT string_agg(format('%s:%s:%s', pot_kind, seed, full_at), '|' ORDER BY pot_kind) FROM game.banca_jackpot WHERE game_id = 2400 AND room_kind = 4"));

        var desk = await world.Store.OpenDeskAsync(BanCaHaiThanRules.GameId, RoomKind.Frog, seed: 1, TimeSpan.Zero, Ct);
        Assert.Equal((BanCaHaiThanRules.GameId, RoomKind.Frog), (desk.GameId, desk.Room));
        Assert.Equal(
            "2400000039004:2000000:banca:seed:2400:4:39|2400000079004:10000000:banca:seed:2400:4:79",
            await db.ScalarAsync<string>(
                $"SELECT string_agg(format('%s:%s:%s', a.owner_id, a.balance, x.idempotency_key), '|' ORDER BY a.owner_id) FROM ledger.account AS a JOIN ledger.entry AS e ON e.account_id = a.id JOIN ledger.transaction AS x ON x.id = e.transaction_id WHERE a.kind = {(short)AccountKind.JackpotReal}"));
        Assert.Equal(0L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM ledger.account WHERE kind = {(short)AccountKind.JackpotReal} AND owner_id = {BanCaGame.JackpotOwnerOf(BanCaHaiThanRules.GameId, RoomKind.Frog)}"));
    }
}
