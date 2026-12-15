using Games.SamLoc;
using Games.TienLen;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Platform.Core.Time;
using Platform.GameHost.CardBots;
using Platform.GameHost.Games.Lieng;
using Platform.GameHost.Games.MauBinh;
using Platform.GameHost.Games.Phom;
using Platform.GameHost.Games.Poker;
using Platform.GameHost.Games.SamLoc;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Games.TienLen;
using Platform.GameHost.Games.XiTo;
using Platform.GameHost.Realtime;
using Platform.GameHost.Realtime.Dialects;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Persistence;
using Platform.Infrastructure.Tables;
using LiengVariants = Games.Lieng.LiengVariants;
using MauBinhVariants = Games.MauBinh.MauBinhVariants;
using PhomVariants = Games.Phom.PhomVariants;
using XiToVariants = Games.XiTo.XiToVariants;

namespace Platform.GameHost.Games;

internal static class CardTableHosting
{
    /// <summary>The category every line of the tables is written under.</summary>
    private const string LogCategory = "Platform.GameHost.Tables";

    /// <summary>The category every line of the card-game bots is written under.</summary>
    private const string BotLogCategory = "Platform.GameHost.CardBots";

    /// <summary>
    /// The key of the store the GATEWAY reads where a player stands through (a LogIn's <c>lr</c> and notices): the
    /// platform's own pool, under the socket's database door — the read it replaces, the balances, was there.
    /// </summary>
    public const string StandingKey = "card-tables:standing";

    /// <summary>
    /// The pool of a round's money — hold, settlement, void — and of the slot's statements and round ids: its OWN, so that
    /// no login storm and no seat-book statement stands between a table and its money (the store holds no permit of its
    /// own: every call takes a pooled connection). Four: as many as the sweep's voids in flight
    /// (<see cref="CardTableStore.SweepParallelism"/>); a table holds one for one call at a time.
    /// </summary>
    public const int MoneyConnections = 4;

    /// <summary>The pool of the tables' own seat book — the registry writer, a join's INSERT and its reads: two.</summary>
    public const int SeatBookConnections = 2;

    /// <summary>The heartbeat's connection: a pool of ONE, its own — a pool emptied by a login storm must never fence a healthy host (§5.16).</summary>
    public const int HeartbeatConnections = 1;

    internal const string HeartbeatKey = "card-tables:heartbeat";
    internal const string MoneyKey = "card-tables:money";
    internal const string SeatBookKey = "card-tables:seat-book";

    /// <summary>
    /// The card tables in the game host (docs/THIET-KE-P6.md §5.16; the thin slice, step P6.L) — behind ONE switch,
    /// <see cref="TableHostOptions.SlotKey"/>, OFF unless set. A host without it gets NOTHING from here: no service, no
    /// loop, no room frame served — it is the host it was before the tables came. Reads the option NOW: a host with an
    /// invalid slot dies at startup.
    /// </summary>
    /// <remarks>
    /// <para>With the switch on, in this order: the store behind seam 1 (<see cref="CardTableStore"/>) over two pools of
    /// its own — a round's money and the slot's statements (<see cref="MoneyConnections"/>), the tables' seat book
    /// (<see cref="SeatBookConnections"/>) — and over the platform's pool for where a player stands; the games' switches as game #1 already reads them; the games this host's tables serve
    /// (Tiến Lên); what every table shares — its policy, its meters, its clock, the pool of round ids, the source of
    /// its shuffles, the host's reading of the switches, the registry writer; <see cref="TableServices"/> with the two
    /// things only the host can hand a table (the platform's rule for a chat line, and whether a game is open as the
    /// host last read it); the host of the slot — a hosted service whose loops are supervised (a fault stops the host),
    /// and a participant of the host's drain; and what the socket gateway reaches the tables through
    /// (<see cref="RoomServices"/>: the rooms, the seat registry, the door).</para>
    /// <para>Requires the platform's database and ledger, a <see cref="TimeProvider"/> and the realtime services
    /// (<see cref="RetryJitter"/>); call it after <c>AddRealtimeEndpoints</c>.</para>
    /// </remarks>
    public static IServiceCollection AddCardTables(this IServiceCollection services, IConfiguration configuration)
    {
        var options = TableHostOptions.FromConfiguration(configuration);
        if (options.Slot is not { } slot)
        {
            return services;
        }

        services.AddSingleton(options);

        // The host's wire, from the one choice its socket is made by (the portal layer's CardTablesWire) — read from the
        // configuration, not from the container: a host composed without the socket's services would otherwise fail, or worse, be
        // handed another wire. A table's snapshot and its own frames are drawn for it; Sunwin's host stays Sunwin's.
        var wire = configuration.CardTablesWire();

        // Seam 1, over two pools of its own (4 + 2: the design's six connections of the tables, §5.18) and the
        // platform's: a round's money and the slot on one; the tables' own seat book on the other; where a player stands,
        // for a LogIn, on the platform's pool. Each store keeps nothing between two calls: three instances are one store.
        var connectionString = configuration.GetConnectionString(DatabaseServiceCollectionExtensions.ConnectionStringName)
            ?? throw new InvalidOperationException($"Connection string '{DatabaseServiceCollectionExtensions.ConnectionStringName}' is not configured.");
        services.AddKeyedSingleton(MoneyKey, (_, _) => PoolOf(connectionString, MoneyConnections, "gamehost-tables-money"));
        services.AddKeyedSingleton(SeatBookKey, (_, _) => PoolOf(connectionString, SeatBookConnections, "gamehost-tables-seat-book"));
        services.AddKeyedSingleton(HeartbeatKey, (_, _) => PoolOf(connectionString, HeartbeatConnections, "gamehost-tables-heartbeat"));
        services.AddKeyedSingleton<ITableSlots>(HeartbeatKey, (provider, key) => StoreOver(provider, provider.GetRequiredKeyedService<NpgsqlDataSource>(key)));
        services.AddKeyedSingleton(MoneyKey, (provider, key) => StoreOver(provider, provider.GetRequiredKeyedService<NpgsqlDataSource>(key)));
        services.AddKeyedSingleton(SeatBookKey, (provider, key) => StoreOver(provider, provider.GetRequiredKeyedService<NpgsqlDataSource>(key)));
        services.AddKeyedSingleton<ISeatRegistry>(StandingKey, (provider, _) => StoreOver(provider, provider.GetRequiredService<NpgsqlDataSource>()));
        services.AddSingleton<ITableMoney>(provider => provider.GetRequiredKeyedService<CardTableStore>(MoneyKey));
        services.AddSingleton<ITableSlots>(provider => provider.GetRequiredKeyedService<CardTableStore>(MoneyKey));
        services.AddSingleton<ISeatRegistry>(provider => provider.GetRequiredKeyedService<CardTableStore>(SeatBookKey));
        services.TryAddSingleton<IGameSwitches, GameSwitchStore>();
        foreach (var variant in TienLenVariants.All)
        {
            // Every version on every host (Sunwin's 1, Hitclub's and Go88's Đếm Lá 2001 and Miền Nam 3001), as Sâm Lốc's below: a lobby
            // answers only the game its wire names (TableWireTable), and a version without an open switch stays closed (2001 and 3001
            // have none before V583 / V584). Bots sit at Sunwin's 1 alone: TienLenBotGame is 1's, and the director passes a game with no
            // bot game by (CardBots/CardBotDirector.cs).
            services.AddSingleton<ITableGame>(new TienLenGame(variant.GameId, wire));
        }

        foreach (var variant in SamLocVariants.All)
        {
            // Every version on every host (Sunwin's 2, Hitclub's and Go88's 2002): a lobby answers only the game its wire names
            // (TableWireTable), and a version no portal opens stays closed (its switch, V051 / V572). Its frames are drawn for the
            // host's wire.
            services.AddSingleton<ITableGame>(new SamLocGame(variant.GameId, wire));
        }

        foreach (var variant in MauBinhVariants.All)
        {
            // Sunwin's 4, Hitclub's and Go88's 2004 on every host, as Sâm Lốc's versions above (its switch, V080 / V580).
            services.AddSingleton<ITableGame>(new MauBinhGame(variant.GameId));
        }

        foreach (var variant in LiengVariants.All)
        {
            // Sunwin's 5, Hitclub's and Go88's 2005 on every host, as Sâm Lốc's versions above (its switch, V060 / V604). Its frames
            // are drawn for the host's wire.
            services.AddSingleton<ITableGame>(new LiengGame(variant.GameId, wire));
        }

        foreach (var variant in PhomVariants.All)
        {
            // Sunwin's 8, Hitclub's and Go88's 2008 on every host, as Sâm Lốc's versions above (its switch, V070 / V579).
            services.AddSingleton<ITableGame>(new PhomGame(variant.GameId));
        }

        // Sunwin's 6, and Hitclub's and Go88's 6 (the same rules: docs/cong/SO-LUAT-NHOM-A.md §15), its frames drawn for the host's wire.
        services.AddSingleton<ITableGame>(new PokerGame(wire));
        foreach (var variant in XiToVariants.All)
        {
            // Sunwin's 7, Hitclub's and Go88's 2007 on every host, as Sâm Lốc's versions above (its switch, V120 / V607).
            services.AddSingleton<ITableGame>(new XiToGame(variant.GameId, wire));
        }

        services.AddSingleton(TablePolicy.Default);
        services.AddSingleton<TableMetrics>();
        services.AddSingleton<TableClock>();
        services.TryAddSingleton<IRandomSource, CryptoRandomSource>();
        services.AddSingleton(provider => new RoundIdPool(
            provider.GetRequiredService<ITableMoney>(), provider.GetRequiredService<RetryJitter>(), provider.GetRequiredService<TimeProvider>(), Log(provider)));
        services.AddSingleton(provider => new GameSwitchCache(
            provider.GetRequiredService<IGameSwitches>(),
            provider.GetServices<ITableGame>().Select(game => game.GameId),
            provider.GetRequiredService<TimeProvider>(),
            Log(provider)));

        // The admin's levers over the deals (docs/THIET-KE-CAN-THIEP-GAME-BAI.md), on the platform's pool: read every two
        // seconds off the tables' loops — the labels of the players the HOST seats (asked of it at each read, as the
        // registry writer asks it) — and behind the lab gate every intervention shares. A bot's recovery
        // (docs/THIET-KE-BOT-GAME-BAI.md §12) takes its rule from the settings the bots' director read, asked at each read.
        services.AddSingleton<ICardDealLevers>(provider => new CardDealLeverStore(provider.GetRequiredService<NpgsqlDataSource>()));
        services.AddSingleton(provider => new DealLevers(
            provider.GetRequiredService<ICardDealLevers>(),
            () => provider.GetRequiredService<TableHost>().Players(),
            () => IdentityOptions.RegistrationClosed(configuration),
            provider.GetRequiredService<TimeProvider>(),
            Log(provider),
            () => provider.GetRequiredService<CardBotDirector>().Settings(),
            provider.GetService<BusinessCalendar>()));
        services.AddSingleton(provider => new TableDealer(provider.GetRequiredService<DealLevers>(), Log(provider)));

        // The writer asks the garbage rule's question of the tables the HOST holds — once its slot is swept; the host is
        // asked for them at each look, not when the writer is built (the host is built with the writer).
        services.AddSingleton(provider => new RegistryWriter(
            provider.GetRequiredService<ISeatRegistry>(),
            row => provider.GetRequiredService<TableHost>().HeldAs(row),
            provider.GetRequiredService<RetryJitter>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<TablePolicy>(),
            provider.GetRequiredService<TableMetrics>(),
            Log(provider)));
        services.AddSingleton(provider => new TableServices(
            provider.GetRequiredService<ITableMoney>(),
            provider.GetRequiredService<RoundIdPool>(),
            provider.GetRequiredService<TableClock>(),
            provider.GetRequiredService<IRandomSource>(),
            provider.GetRequiredService<RegistryWriter>(),
            provider.GetRequiredService<RetryJitter>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<TablePolicy>(),
            provider.GetRequiredService<TableMetrics>(),
            Log(provider))
        {
            // ONE rule for a chat line on the platform: the one game #1 learnt in its reviews.
            ChatLine = TaiXiuChatCommand.Line,
            GameIsOpen = provider.GetRequiredService<GameSwitchCache>().IsOpen,
            GameRefusal = provider.GetService<Realtime.PlayerRestrictions>() is { } restrictions ? restrictions.Refusal : static (_, _) => null,
            ChatRefusal = provider.GetService<Realtime.PlayerRestrictions>() is { } reader ? reader.ChatRefusal : static (_, _) => null,
            Dealer = provider.GetRequiredService<TableDealer>(),
            Wire = wire,
        });
        services.AddSingleton(provider => new TableHost(
            slot,
            provider.GetRequiredService<ITableSlots>(),
            provider.GetRequiredKeyedService<ITableSlots>(HeartbeatKey),
            provider.GetRequiredService<ISeatRegistry>(),
            provider.GetRequiredService<TableServices>(),
            provider.GetRequiredService<RegistryWriter>(),
            provider.GetRequiredService<GameSwitchCache>(),
            provider.GetServices<ITableGame>(),
            Log(provider)));
        services.AddHostedService(provider => provider.GetRequiredService<TableHost>());
        services.AddSingleton<IDrainParticipant>(provider => provider.GetRequiredService<TableHost>());

        // The admin's live view of this host's tables (docs/THIET-KE-ADMIN-GAME-BAI.md §7), on the platform's pool: a small read
        // a second, and a write a second for each table the admin's page watches.
        services.AddSingleton(provider => new CardTableLiveStore(provider.GetRequiredService<NpgsqlDataSource>()));
        services.AddHostedService(provider => new TableLiveWriter(
            provider.GetRequiredService<TableHost>(),
            provider.GetRequiredService<CardTableLiveStore>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<ILogger<TableLiveWriter>>()));
        services.AddSingleton(provider =>
        {
            var host = provider.GetRequiredService<TableHost>();
            return new RoomServices(new TableHostRooms(host), provider.GetRequiredKeyedService<ISeatRegistry>(StandingKey), host)
            {
                TakesNewSeats = () => host.TakesNewSeats,
            };
        });

        // The card-game bots (docs/THIET-KE-BOT-GAME-BAI.md): the admin's settings and the bots' reserve, read on the
        // platform's pool off every table's loop; the games whose bots play; and the director that seats them — each bot a
        // page without a socket, joining through the rooms the sockets use.
        services.AddSingleton<ICardBotSettings>(provider => new CardBotSettingsStore(provider.GetRequiredService<NpgsqlDataSource>()));
        services.AddSingleton<ICardBotReserve>(provider => new CardBotReserveStore(provider.GetRequiredService<NpgsqlDataSource>(), provider.GetRequiredService<TimeProvider>()));
        services.AddSingleton<ICardBotGame, TienLenBotGame>();
        foreach (var variant in SamLocVariants.All)
        {
            services.AddSingleton<ICardBotGame>(new SamLocBotGame(variant.GameId));
        }

        foreach (var variant in MauBinhVariants.All)
        {
            services.AddSingleton<ICardBotGame>(new MauBinhBotGame(variant.GameId));
        }

        foreach (var variant in LiengVariants.All)
        {
            services.AddSingleton<ICardBotGame>(new LiengBotGame(variant.GameId));
        }

        foreach (var variant in PhomVariants.All)
        {
            services.AddSingleton<ICardBotGame>(new PhomBotGame(variant.GameId));
        }

        services.AddSingleton<ICardBotGame, PokerBotGame>();
        foreach (var variant in XiToVariants.All)
        {
            services.AddSingleton<ICardBotGame>(new XiToBotGame(variant.GameId));
        }

        // How many bots sit in each pool (§4.6, §4.7) goes by the business day's hour; the director seats them only while the
        // host's slot takes new seats, and only for a game its switch leaves open.
        services.AddSingleton(provider => new CardBotDirector(
            provider.GetRequiredService<ICardBotSettings>(),
            provider.GetRequiredService<ICardBotReserve>(),
            () => provider.GetRequiredService<TableHost>().Look(),
            provider.GetRequiredService<RoomServices>().Rooms,
            provider.GetRequiredService<TableHost>(),
            provider.GetServices<ITableGame>(),
            provider.GetServices<ICardBotGame>(),
            new CardBotPresence(provider.GetServices<ICardBotGame>(), provider.GetRequiredService<BusinessCalendar>().TimeZone),
            () => provider.GetRequiredService<TableHost>().TakesNewSeats,
            provider.GetRequiredService<GameSwitchCache>().IsOpen,
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<ILoggerFactory>().CreateLogger(BotLogCategory)));
        services.AddHostedService(provider => provider.GetRequiredService<CardBotDirector>());
        return services;
    }

    private static ILogger Log(IServiceProvider provider) => provider.GetRequiredService<ILoggerFactory>().CreateLogger(LogCategory);

    /// <summary>A pool of its own over the platform's connection string: at most <paramref name="connections"/>, named for pg_stat_activity.</summary>
    private static NpgsqlDataSource PoolOf(string connectionString, int connections, string name) =>
        NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(DatabaseServiceCollectionExtensions.WithPlatformDefaults(connectionString))
        {
            MaxPoolSize = connections,
            ApplicationName = name,
        }.ConnectionString);

    /// <summary>The store over <paramref name="pool"/>, with a ledger over the same pool: a round's money is ONE transaction on one connection.</summary>
    private static CardTableStore StoreOver(IServiceProvider provider, NpgsqlDataSource pool) => new(
        pool,
        new PostgresLedger(pool, provider.GetRequiredService<OutboxWakeUp>(), provider.GetRequiredService<ILogger<PostgresLedger>>()),
        provider.GetRequiredService<TimeProvider>(),
        provider.GetRequiredService<ILogger<CardTableStore>>());
}
