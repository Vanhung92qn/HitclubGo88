using Games.BanCa;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.BanCa;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.BanCa;

/// <summary>
/// Bắn Cá's game id as a value (step B1 of docs/cong/go88/HOP-DONG-BAN-CA.md): Thiềm Thừ (400) keeps the jackpot owners and the seed
/// keys production holds, the database names a version's jackpot as the code does — Hải Thần's (2400) too, past a smallint's product —,
/// and a game id that names no version opens nothing and seeds nothing.
/// </summary>
public sealed class BanCaVersionTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Thiem_Thu_seeds_its_jackpots_under_the_keys_production_holds()
    {
        Assert.Equal("banca:seed:3", BanCaSessionStore.SeedKeyOf(BanCaVersions.ThiemThuGameId, RoomKind.Dragon));
        Assert.Equal("banca:seed:4", BanCaSessionStore.SeedKeyOf(BanCaVersions.ThiemThuGameId, RoomKind.Frog));
        Assert.Equal(400_000_000_003, BanCaGame.JackpotOwnerOf(BanCaVersions.ThiemThuGameId, RoomKind.Dragon));
        Assert.Equal(400_000_000_004, BanCaGame.JackpotOwnerOf(BanCaVersions.ThiemThuGameId, RoomKind.Frog));

        // Another version's key is B2a's to name with its rows: never Thiềm Thừ's, which would make one seed of two jackpots.
        Assert.Throws<ArgumentOutOfRangeException>(() => BanCaSessionStore.SeedKeyOf(2400, RoomKind.Dragon));
    }

    [Fact]
    public async Task The_database_names_a_versions_jackpot_as_the_code_does()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var command = db.Admin.CreateCommand($"SELECT {BanCaGame.JackpotOwnerSql("$1", "$2")}");
        var game = command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint });
        var room = command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint });
        var named = 0;
        foreach (var gameId in new short[] { BanCaVersions.ThiemThuGameId, 2400, short.MaxValue })
        {
            foreach (var kind in new[] { RoomKind.Dragon, RoomKind.Frog })
            {
                game.Value = gameId;
                room.Value = (short)kind;
                Assert.Equal(BanCaGame.JackpotOwnerOf(gameId, kind), (long)(await command.ExecuteScalarAsync(Ct))!);
                named++;
            }
        }

        Assert.Equal(6, named);
    }

    [Fact]
    public async Task A_game_id_of_no_version_opens_no_desk_and_seeds_no_jackpot()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BanCaWorld.CreateAsync(db, Ct);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => world.Store.OpenDeskAsync(2400, RoomKind.Dragon, seed: 1, TimeSpan.Zero, Ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => world.Store.OpenDeskAsync(2400, RoomKind.Normal, seed: 1, TimeSpan.Zero, Ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => world.Store.SeedJackpotAsync(2400, RoomKind.Frog, Ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => world.Store.FindSeatAsync(2400, RoomKind.Normal, Ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => world.Store.ReadJackpotsAsync(2400, Ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => world.Store.ReadLeversAsync(2400, RoomKind.Normal, Ct));

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.banca_desk"));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.account WHERE kind = {(short)AccountKind.JackpotReal}"));

        // Thiềm Thừ's, the same calls: what they refused is the game id, nothing else.
        await world.DeskAsync(RoomKind.Dragon, Ct);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.banca_desk"));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.account WHERE kind = {(short)AccountKind.JackpotReal}"));
    }
}
