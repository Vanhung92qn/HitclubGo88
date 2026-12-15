using System.Text.Json.Nodes;
using Games.TienLen;
using Microsoft.Extensions.DependencyInjection;
using Platform.GameHost.CardBots;
using Platform.GameHost.Realtime;
using Platform.GameHost.Realtime.Dialects;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Games;
using Platform.Protocol.Tables;
using Platform.Protocol.TienLen;
using Platform.Protocol.TienLen.StakeMultiples;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// Sunwin's host and the two versions of Tiến Lên that only the generation-B portals play (Đếm Lá 2001, Miền Nam 3001; the merge
/// conditions of the portals' lead, (b)): no table, no room, no request of either reaches Sunwin's wire. Every host registers every
/// version, closed by its switch, as it does Sâm's, Mậu Binh's and Phỏm's (docs/cong/README.md §6); what keeps them off Sunwin's
/// socket is its wire's table of games, the one way a lobby request finds a game.
/// </summary>
public sealed partial class GenerationBTablesOnPostgresTests
{
    [Fact]
    public async Task A_sunwin_host_has_no_dem_la_or_mien_nam()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var sunwin = new GenerationBSlice(db, slot: 1, portal: null);
        await sunwin.ServeAsync(TienLenWire.GameId);

        // Their switches opened as by an operator's mistake on Sunwin's database: the switch is not what keeps them off.
        var switches = new GameSwitchStore(db.App);
        Assert.NotNull(await switches.SetAsync((short)TienLenVariants.HeavyBombsGameId, open: true, "the operator", null, Ct));
        Assert.NotNull(await switches.SetAsync((short)TienLenVariants.StakeMultiplesGameId, open: true, "the operator", null, Ct));

        // 2001 and 3001 as the generation-B portals' canonical games, 11 as their client's gid of Miền Nam.
        long[] named = [TienLenVariants.HeavyBombsGameId, TienLenVariants.StakeMultiplesGameId, StakeMultiplesWire.GameId];
        var wires = sunwin.Services.GetRequiredService<TableWireTable>();
        Assert.Same(SocketDialects.SunwinTables, wires);
        Assert.All(named, gid => Assert.Null(wires.CanonicalOf(gid)));
        Assert.Null(wires.ClientOf(TienLenVariants.HeavyBombsGameId));
        Assert.Null(wires.ClientOf(TienLenVariants.StakeMultiplesGameId));
        var lobby = sunwin.Services.GetRequiredService<LobbyTables>();
        Assert.All(named, gid => Assert.Null(lobby.GameNamed(gid)));

        // 311, a new table's stakes, is a request of the generation-B client only: Sunwin's host does not declare it.
        var commands = sunwin.Services.GetRequiredService<ZoneCommands>();
        var dialect = sunwin.Services.GetRequiredService<ISocketDialect>();
        Assert.All(named, gid => Assert.Equal(-1, commands.Find(TableWire.Zone, SunwinLobby(TableFrames.GenerationBCreateTable, gid), dialect)));

        var player = await sunwin.SignUpAsync("sunnotl01", "sunnotlshow1");
        using var client = await sunwin.SunwinAsync(player, slot: 1);
        foreach (var gid in named)
        {
            // A second between two requests: the lobby's budget (TableTileCommand.Budget) is not what answers.
            await sunwin.StepAsync(TimeSpan.FromSeconds(1));
            await client.SendAsync(SunwinLobby(TableWire.TableList, gid));
            Assert.Empty(Assert.IsType<JsonArray>((await client.NextAsync(TableWire.TableList))["rs"]));
            foreach (var command in new[] { TableWire.QuickPlay, TableWire.CreateTable })
            {
                await sunwin.StepAsync(TimeSpan.FromSeconds(1));
                await client.SendAsync(SunwinLobby(command, gid));
                var answer = await client.NextAsync(command);
                Assert.Equal(ZoneCommands.NoTableYetMessage, (string?)answer["mgs"]);
                Assert.Null(answer["ri"]);
            }

            await client.SendAsync(SunwinLobby(TableFrames.GenerationBCreateTable, gid));
            Assert.Empty(await client.FlushAsync());
        }

        // Seen: game 1 on the same host, the same socket, has its table and its player's seat. First the slot alive as the lobby reads
        // it: the test's clock ran ahead of the host's beats, each a write a loaded machine may lag behind, and the lobby answers
        // "busy" for a slot whose beat is stale (LobbyTables.SlotForNewSeats).
        await sunwin.StepAsync(TimeSpan.FromSeconds(1));
        await sunwin.AdvanceUntilAsync(
            async () => await lobby.ServingAsync(Ct) is { } serving && LobbyTables.SlotForNewSeats(serving) is not null,
            TableHost.BeatEvery * 3,
            "The lobby never saw slot 1 take new seats.");
        await client.SendAsync(SunwinLobby(TableWire.QuickPlay, TienLenWire.GameId));
        var found = await client.NextAsync(TableWire.QuickPlay);
        Assert.True(found["ri"] is JsonObject, $"Game 1's quick play found no table: {found.ToJsonString()}");
        var pool = (long)found["ri"]!["rid"]!;
        var tableId = await JoinAsync(client, pool);
        Assert.Equal(1, await db.ScalarAsync<long>($"SELECT count(*) FROM game.card_table WHERE id = {tableId} AND game_id = {TienLenWire.GameId}"));
        Assert.Equal(1, await db.ScalarAsync<long>($"SELECT count(*) FROM game.card_seat WHERE table_id = {tableId} AND player_id = {player.PlayerId}"));

        // The host's own loops, each through more than a round of its own: the beats and the sweeps of the tables (TableHost), the bots'
        // director (its pause when it has no bot, a minute, and its reserve), the live view of the tables. Reconciliation is the worker's.
        var through = CardBotDirector.ReserveEvery * 2 + TimeSpan.FromMinutes(1) + TableHost.ResolveEvery;
        for (var moved = TimeSpan.Zero; moved < through; moved += TimeSpan.FromMilliseconds(250))
        {
            await sunwin.StepAsync(TimeSpan.FromMilliseconds(250));
            await Task.Delay(5, Ct);
        }

        var theirs = $"{TienLenVariants.HeavyBombsGameId}, {TienLenVariants.StakeMultiplesGameId}, {StakeMultiplesWire.GameId}";
        Assert.Equal(0, await db.ScalarAsync<long>($"SELECT count(*) FROM game.card_table WHERE game_id IN ({theirs})"));
        Assert.Equal(0, await db.ScalarAsync<long>($"SELECT count(*) FROM game.card_round WHERE game_id IN ({theirs})"));
        Assert.Equal(0, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM game.card_seat s JOIN game.card_table t ON t.id = s.table_id WHERE t.game_id IN ({theirs})"));
        Assert.True(await db.ScalarAsync<long>($"SELECT count(*) FROM game.card_table WHERE game_id = {TienLenWire.GameId}") > 0);
    }

    /// <summary>A lobby request as Sunwin's client writes it: its gid and its stake index.</summary>
    private static JsonArray SunwinLobby(long command, long gid) =>
        [6, TableWire.Zone, "channelPlugin", new JsonObject { ["cmd"] = command, ["gid"] = gid, ["aid"] = 1, ["Mu"] = 4 }];
}
