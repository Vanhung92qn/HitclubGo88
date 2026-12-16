using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.XocDia.Classic;
using Platform.GameHost.Games.XocDia.SevenGates;
using Platform.GameHost.Tests.Rooms;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Ledger;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Protocol.Tables;
using Platform.Protocol.XocDia.Classic;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// The classic game's virtual table end to end (docs/THIET-KE-XOC-DIA.md §12), switched on in a test host with crowd names of its
/// own (kind 3) for game 9: its guests are listed and seated with the player, their clicks and the crowd's money told in the 901s
/// and merged into the gates' totals, their payouts in the 907, their lines in the chat — and the database holds the player's rows
/// alone; no balance read ever names a guest (the lead, 2026-10-17: the ledger seam is watched, a guest's id there fails the test).
/// </summary>
public sealed partial class XocDiaClassicGatewayTests
{
    /// <summary>The crowd's names a test of the virtual table makes (kind 3): its guests are drawn from them.</summary>
    private const int NamesMade = 60;

    [Fact]
    public async Task The_virtual_table_is_shown_at_the_table_and_the_database_holds_only_the_players_own()
    {
        var (host, guests) = await VirtualHostAsync(chat: false);
        await using var hosted = host;
        var guestUids = guests.Select(id => id.ToString(CultureInfo.InvariantCulture)).ToHashSet();
        var player = await host.SignUpAsync("xdclassic11", "xdclassicshow11");
        var me = Uid(player);
        await using var client = await host.LogInAsync(player);
        var room = XocDiaClassicWire.RoomOf(1);
        var stake = XocDiaClassicWire.Stakes[1];

        // The lobby's rows count the guests too (owner, 2026-10-17), 50 at the most: no player at a table yet, its guests are there
        // — from the first round the roster was read for; the client asks for the list again every 5 s.
        JsonArray rows;
        var patience = System.Diagnostics.Stopwatch.StartNew();
        do
        {
            await client.SendAsync(Lobby(TableWire.TableList, new JsonObject { ["gid"] = 9, ["aid"] = 1 }));
            rows = (await client.NextAsync(TableWire.TableList))["rs"]!.AsArray();
            Assert.All(rows, row => Assert.InRange((long)row!["uC"]!, 0L, XocDiaClassicWire.Seats));
            if ((long)rows[1]!["uC"]! >= 1)
            {
                break;
            }

            await Task.Delay(500, Ct);
        }
        while (patience.Elapsed < TimeSpan.FromSeconds(20));

        Assert.True((long)rows[1]!["uC"]! >= 1, $"the table's guests are counted: {rows.ToJsonString()}");

        // The list as the client keeps it — its snapshot's, then every 200 — until a round begins.
        var listed = (await client.JoinAsync(room))["ps"]!.AsArray().Select(row => (string)row!["uid"]!).Where(uid => uid != me).ToHashSet();
        JsonObject frame;
        do
        {
            frame = await client.NextAsync((_, _) => true, within: TimeSpan.FromSeconds(20));
            switch ((long)frame["cmd"]!)
            {
                case TableWire.Snapshot:
                    listed = [.. frame["ps"]!.AsArray().Select(row => (string)row!["uid"]!).Where(uid => uid != me)];
                    break;
                case TableWire.SeatChange when (long)frame["t"]! == 1:
                    listed.Add((string)frame["p"]!["uid"]!);
                    break;
                case TableWire.SeatChange:
                    listed.Remove((string)frame["p"]!["uid"]!);
                    break;
            }
        }
        while ((long)frame["cmd"]! != XocDiaClassicWire.StartGame);

        Assert.InRange(listed.Count, 1, XocDiaClassicSeating.Listed);
        Assert.All(listed, uid => Assert.Contains(uid, guestUids));

        // The player's one bet, then every frame until the bowl opens — up to four rounds, until a guest clicked and the crowd bet.
        await Task.Delay(Short.Schedule.Shaking + TimeSpan.FromMilliseconds(300), Ct);
        await client.SendAsync(ClientFrames.Room(room, XocDiaClassicWire.SelfBet, new JsonObject { ["eid"] = 2, ["v"] = stake }));
        await client.NextAsync(XocDiaClassicWire.SelfBet);
        var crowd = 0;
        var clicks = 0;
        long even = 0;
        var paidGuests = 0;
        for (var round = 0; round < 4 && (crowd == 0 || clicks == 0 || paidGuests == 0); round++)
        {
            while ((frame = await client.NextAsync((cmd, _) => cmd is XocDiaClassicWire.OthersBet or XocDiaClassicWire.FinishGame, within: TimeSpan.FromSeconds(20)))["cmd"]!.GetValue<long>() != XocDiaClassicWire.FinishGame)
            {
                var bettors = frame["ps"]!.AsArray();
                for (var i = 0; i < bettors.Count; i++)
                {
                    var uid = (string)bettors[i]!["uid"]!;
                    var gates = bettors[i]!["b"]!.AsArray();
                    if (uid == XocDiaClassicFrames.CrowdUid)
                    {
                        // Last, of nobody's, with no gate: the client flies each gate's rise from its hidden players.
                        Assert.Equal(bettors.Count - 1, i);
                        Assert.Empty(gates);
                        crowd++;
                    }
                    else if (guestUids.Contains(uid))
                    {
                        // A guest's gates as a player's: what it holds there in all, whole stakes.
                        Assert.All(gates, gate => Assert.True((long)gate!["v"]! >= stake && (long)gate!["v"]! % stake == 0));
                        clicks += gates.Count;
                    }
                }

                even = Math.Max(even, (long)frame["ets"]!.AsArray()[2]!["v"]!);
            }

            var paid = frame["ps"]!.AsArray().Select(row => (string)row!["dn"]!).ToList();
            paidGuests += paid.Count(name => name.StartsWith("xcguestshow", StringComparison.Ordinal));
            if (round == 0)
            {
                Assert.Contains("xdclassicshow11", paid);
            }

            // Every winning gate's winners are the player and guests, none of anybody else's.
            Assert.All(frame["ew"]!.AsArray().SelectMany(gate => gate!["wns"]!.AsArray()), winner => Assert.True((string)winner! == me || guestUids.Contains((string)winner!)));
        }

        Assert.True(crowd > 0, "the crowd's money flew");
        Assert.True(clicks > 0, "the seated guests clicked");
        Assert.True(paidGuests > 0, "the guests that clicked were paid");
        Assert.True(even > stake, $"Chẵn holds the player's money and the table's: {even}");

        // Nothing of the virtual table in the database: the player's rows alone, no ledger entry for a name, no chat row.
        var others = string.Join(',', guests);
        var players = string.Join(',', new[] { AccountKind.PlayerMain, AccountKind.PlayerSafe, AccountKind.PlayerTableStack }.Select(kind => (short)kind));
        Assert.Equal(1L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.xocdia_bet WHERE player_id = {player.PlayerId}"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.xocdia_bet WHERE player_id <> {player.PlayerId}"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.xocdia_round_player WHERE player_id <> {player.PlayerId}"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.xocdia_chat"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>(
            $"""
            SELECT count(*)
              FROM ledger.entry AS e
              JOIN ledger.account AS a ON a.id = e.account_id
              JOIN ledger."transaction" AS t ON t.id = e.transaction_id
             WHERE a.kind IN ({players}) AND a.owner_id IN ({others})
               AND (t.kind <> {(short)TransactionKind.CoinIssue} OR t.reference_kind = {LedgerReferenceKind.XocDiaRound})
            """));

        // The round's gates hold the player's stake alone; the escrow took its one bet and paid out as much, no more.
        var betRound = await host.Db.ScalarAsync<long>($"SELECT round_id FROM game.xocdia_bet WHERE player_id = {player.PlayerId}");
        Assert.Equal(stake, await host.Db.ScalarAsync<long>($"SELECT coalesce(sum(stake), 0)::bigint FROM game.xocdia_round_gate WHERE round_id = {betRound}"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.xocdia_round_gate WHERE round_id <> {betRound}"));

        // No balance read named a guest: their money is the virtual table's.
        Assert.Empty(host.Guard.AskedForGuests);
        Assert.NotEmpty(host.Guard.Asked);
    }

    /// <summary>The seated guests talk (a switch of its own): a guest's line comes under its uid in the classic client's words or emotions — and nothing of it is written.</summary>
    [Fact]
    public async Task The_virtual_tables_guests_talk_at_the_table_and_nothing_of_it_is_written()
    {
        var (host, guests) = await VirtualHostAsync(chat: true);
        await using var hosted = host;
        var guestUids = guests.Select(id => id.ToString(CultureInfo.InvariantCulture)).ToHashSet();
        var player = await host.SignUpAsync("xdclassic12", "xdclassicshow12");
        await using var client = await host.LogInAsync(player);
        await client.JoinAsync(XocDiaClassicWire.RoomOf(0));

        var line = await client.NextAsync(TableWire.Chat, body => guestUids.Contains((string)body["uid"]!), within: TimeSpan.FromSeconds(30));

        string[] calls = ["Chẵn đê 😎", "Chẵn", "Chẵn đi anh em", "Lẻ nào 😀", "Lẻ", "Theo Lẻ", "4 đỏ!", "Đỏ hết đi", "4 trắng!", "Trắng hết đi", "3 đỏ 1 trắng", "3 trắng 1 đỏ"];
        var words = XocDiaSevenGatesChatComposer.IdleLines.Concat(XocDiaSevenGatesChatComposer.WonLines).Concat(XocDiaSevenGatesChatComposer.LostLines).Concat(calls)
            .Concat(Enumerable.Range(1, XocDiaSevenGatesChatComposer.EmotionCount).Select(n => $"emo_{n}"));
        Assert.Contains((string)line["mgs"]!, words);
        Assert.Equal(0L, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.xocdia_chat"));
        Assert.Empty(host.Guard.AskedForGuests);
    }

    /// <summary>
    /// A host with the classic virtual table on: game 9 open, <see cref="NamesMade"/> crowd names made before it starts — its roster
    /// is read when it does — and set aside for game 9 alone: 40 seat names, 12 standing guests at the peak.
    /// </summary>
    private async Task<(ClassicHost Host, IReadOnlyList<long> Guests)> VirtualHostAsync(bool chat)
    {
        var db = await fixture.CreateDatabaseAsync();
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(XocDiaClassicHosting.Options.GameId, open: true, "the tests", "open for the tests", Ct));
        var identity = new PostgresIdentityService(
            db.App,
            db.Ledger,
            new PasswordHashing(),
            new SignInThrottle(TimeProvider.System),
            IdentityOptions.FromConfiguration(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { [IdentityOptions.SignupGrantKey] = Grant.ToString(CultureInfo.InvariantCulture) })
                .Build()),
            new Platform.Infrastructure.Cluster.PostgresClusterBus(db.App, TimeProvider.System, NullLogger<Platform.Infrastructure.Cluster.PostgresClusterBus>.Instance, TestMeterFactory.Shared),
            TimeProvider.System,
            NullLogger<PostgresIdentityService>.Instance);
        var guests = new List<long>();
        for (var i = 1; i <= NamesMade; i++)
        {
            var provisioned = await identity.ProvisionCrowdIdentityAsync($"xcguest{i:00}", $"xcguestshow{i:00}", Ct);
            Assert.True(provisioned.Succeeded, provisioned.Error?.Message);
            guests.Add(provisioned.Value);
        }

        var host = new ClassicHost(db, Grant, new ClassicVirtual(chat, guests.ToHashSet()));
        await host.PlaysAsync();
        return (host, guests);
    }

    /// <summary>The classic virtual table's settings of a test host, and the watch on its balance reads.</summary>
    private sealed class ClassicVirtual(bool chat, IReadOnlySet<long> guests)
    {
        public GuestGuard Guard { get; } = new(guests);

        public void Configure(IWebHostBuilder builder)
        {
            builder.UseSetting(XocDiaClassicHosting.VirtualEnabledKey, "true");
            builder.UseSetting(CrowdUses.ReserveKey, NamesMade.ToString(CultureInfo.InvariantCulture));
            builder.UseSetting("Crowd:Uses:9:Seats:Size", "40");
            builder.UseSetting("Crowd:Uses:9:Guests:Size", "12");
            if (chat)
            {
                builder.UseSetting(XocDiaClassicHosting.VirtualChatEnabledKey, "true");
                builder.UseSetting(XocDiaClassicHosting.VirtualChatPerMinuteKey, "600");
            }
        }

        /// <summary>The host's ledger seam, every balance read through it watched (registered last: it is the one resolved).</summary>
        public void Watch(IServiceCollection services) =>
            services.AddSingleton<ILedgerAccounts>(provider => Guard.Over(provider.GetRequiredService<PostgresLedger>()));
    }

    /// <summary>
    /// The ledger's accounts seam as the host's balance reads reach it (BalanceReader, DatabaseWork): each read passed on, and a read
    /// or an account that names a guest recorded — and refused: a guest's money is the virtual table's, never the ledger's.
    /// </summary>
    private sealed class GuestGuard(IReadOnlySet<long> guests)
    {
        public ConcurrentBag<long> Asked { get; } = [];

        public ConcurrentBag<long> AskedForGuests { get; } = [];

        public ILedgerAccounts Over(ILedgerAccounts inner) => new Watched(this, inner);

        private void Check(long playerId)
        {
            Asked.Add(playerId);
            if (guests.Contains(playerId))
            {
                AskedForGuests.Add(playerId);
                throw new InvalidOperationException($"A balance read named guest {playerId}: a guest's money is the virtual table's.");
            }
        }

        private sealed class Watched(GuestGuard guard, ILedgerAccounts inner) : ILedgerAccounts
        {
            public Task<AccountId> EnsureAccountAsync(AccountKind kind, long? ownerId, CancellationToken cancellationToken)
            {
                if (ownerId is { } owner)
                {
                    guard.Check(owner);
                }

                return inner.EnsureAccountAsync(kind, ownerId, cancellationToken);
            }

            public Task<long> GetBalanceAsync(AccountId account, CancellationToken cancellationToken) => inner.GetBalanceAsync(account, cancellationToken);

            public Task<long?> FindBalanceAsync(AccountKind kind, long? ownerId, CancellationToken cancellationToken)
            {
                if (ownerId is { } owner)
                {
                    guard.Check(owner);
                }

                return inner.FindBalanceAsync(kind, ownerId, cancellationToken);
            }

            public Task<IReadOnlyList<PlayerBalances>> ReadPlayerBalancesAsync(IReadOnlyCollection<long> playerIds, CancellationToken cancellationToken)
            {
                foreach (var playerId in playerIds)
                {
                    guard.Check(playerId);
                }

                return inner.ReadPlayerBalancesAsync(playerIds, cancellationToken);
            }

            public Task<IReadOnlyList<PlayerBalances>> ReadPlayerBalancesTouchedByAsync(long transactionId, CancellationToken cancellationToken) =>
                inner.ReadPlayerBalancesTouchedByAsync(transactionId, cancellationToken);
        }
    }
}
