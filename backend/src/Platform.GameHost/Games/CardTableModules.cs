using Platform.GameHost.CardBots;
using Platform.GameHost.Games.CaoRua;
using Platform.GameHost.Games.Catte;
using Platform.GameHost.Games.Lieng;
using Platform.GameHost.Games.MauBinh;
using Platform.GameHost.Games.Phom;
using Platform.GameHost.Games.Poker;
using Platform.GameHost.Games.SamLoc;
using Platform.GameHost.Games.TienLen;
using Platform.GameHost.Games.XiTo;
using Platform.GameHost.Realtime;
using Platform.GameHost.Realtime.Dialects;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Hosting.Modules;
using LiengVariants = Games.Lieng.LiengVariants;
using MauBinhVariants = Games.MauBinh.MauBinhVariants;
using PhomVariants = Games.Phom.PhomVariants;
using SamLocVariants = Games.SamLoc.SamLocVariants;
using TienLenVariants = Games.TienLen.TienLenVariants;
using XiToVariants = Games.XiTo.XiToVariants;

namespace Platform.GameHost.Games;

/// <summary>
/// The card tables' blocks (docs/THIET-KE-P6.md §5.16): their frame, then the games they serve. The games' blocks are here, beside the
/// frame, not in the games' folders: a card game plugs in through the table's seam alone (ITableGame; the plug-in tests of
/// Platform.Architecture.Tests), and its block names the host's composition.
/// </summary>
internal static class CardTableModules
{
    /// <summary>
    /// The card tables' blocks of a host configured as <paramref name="configuration"/> — none without
    /// <see cref="TableHostOptions.SlotKey"/>: the ONE place their switch is read. With it, their frame first, then the games, in the order
    /// their tables and their bots are listed (a lobby's list of games, the bots' director). Reads the option NOW: a host with an invalid
    /// slot dies at startup.
    /// </summary>
    public static IReadOnlyList<IGameHostModule> Of(IConfiguration configuration)
    {
        if (TableHostOptions.FromConfiguration(configuration).Slot is not { } slot)
        {
            return [];
        }

        return
        [
            new CardTablesModule(slot),
            new TienLenModule(),
            new SamLocModule(),
            new MauBinhModule(),
            new LiengModule(),
            new PhomModule(),
            new PokerModule(),
            new XiToModule(),
            new CatteModule(),
            new CaoRuaModule(),
        ];
    }
}

/// <summary>
/// The card tables' frame: the lobby's side of the tables of slot <paramref name="slot"/> (<see cref="RealtimeEndpoints.AddLobbyTables"/>)
/// and the tables themselves — their store, the host that runs them, the bots' director (<see cref="CardTableHosting.AddCardTables"/>).
/// </summary>
internal sealed class CardTablesModule(int slot) : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services
        .AddLobbyTables(slot)
        .AddCardTables(builder.Configuration);

    /// <summary>None of its own: the tables are reached through the realtime socket's rooms.</summary>
    public void MapEndpoints(WebApplication app)
    {
    }
}

/// <summary>
/// Tiến Lên at the card tables: its games and its bots. After the tables' frame, under their switch (<see cref="CardTableModules.Of"/>).
/// </summary>
internal sealed class TienLenModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder)
    {
        var wire = builder.Configuration.CardTablesWire();
        foreach (var variant in TienLenVariants.All)
        {
            // Every version on every host (Sunwin's 1, Hitclub's and Go88's Đếm Lá 2001 and Miền Nam 3001), as Sâm Lốc's: a lobby
            // answers only the game its wire names (TableWireTable), and a version without an open switch stays closed (2001 and 3001
            // have none before V583 / V584).
            builder.Services.AddSingleton<ITableGame>(new TienLenGame(variant.GameId, wire));
        }

        foreach (var variant in TienLenVariants.All)
        {
            // Every version's bots play its rules; they sit only where its row of card_bot_settings is on (V765 for 2001 and 3001).
            builder.Services.AddSingleton<ICardBotGame>(new TienLenBotGame(variant.GameId));
        }
    }

    /// <summary>None of its own: its tables are reached through the realtime socket's rooms.</summary>
    public void MapEndpoints(WebApplication app)
    {
    }
}

/// <summary>
/// Sâm Lốc at the card tables: its games and its bots. After the tables' frame, under their switch (<see cref="CardTableModules.Of"/>).
/// </summary>
internal sealed class SamLocModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder)
    {
        var wire = builder.Configuration.CardTablesWire();
        foreach (var variant in SamLocVariants.All)
        {
            // Every version on every host (Sunwin's 2, Hitclub's and Go88's 2002): a lobby answers only the game its wire names
            // (TableWireTable), and a version no portal opens stays closed (its switch, V051 / V572). Its frames are drawn for the
            // host's wire.
            builder.Services.AddSingleton<ITableGame>(new SamLocGame(variant.GameId, wire));
        }

        foreach (var variant in SamLocVariants.All)
        {
            builder.Services.AddSingleton<ICardBotGame>(new SamLocBotGame(variant.GameId));
        }
    }

    /// <summary>None of its own: its tables are reached through the realtime socket's rooms.</summary>
    public void MapEndpoints(WebApplication app)
    {
    }
}

/// <summary>
/// Mậu Binh at the card tables: its games and its bots. After the tables' frame, under their switch (<see cref="CardTableModules.Of"/>).
/// </summary>
internal sealed class MauBinhModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder)
    {
        var wire = builder.Configuration.CardTablesWire();
        foreach (var variant in MauBinhVariants.All)
        {
            // Sunwin's 4, Hitclub's and Go88's 2004 on every host, as Sâm Lốc's versions (its switch, V080 / V580). Its frames are
            // drawn for the host's wire.
            builder.Services.AddSingleton<ITableGame>(new MauBinhGame(variant.GameId, wire));
        }

        foreach (var variant in MauBinhVariants.All)
        {
            builder.Services.AddSingleton<ICardBotGame>(new MauBinhBotGame(variant.GameId));
        }
    }

    /// <summary>None of its own: its tables are reached through the realtime socket's rooms.</summary>
    public void MapEndpoints(WebApplication app)
    {
    }
}

/// <summary>
/// Liêng at the card tables: its games and its bots. After the tables' frame, under their switch (<see cref="CardTableModules.Of"/>).
/// </summary>
internal sealed class LiengModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder)
    {
        var wire = builder.Configuration.CardTablesWire();
        foreach (var variant in LiengVariants.All)
        {
            // Sunwin's 5, Hitclub's and Go88's 2005 on every host, as Sâm Lốc's versions (its switch, V060 / V604). Its frames
            // are drawn for the host's wire.
            builder.Services.AddSingleton<ITableGame>(new LiengGame(variant.GameId, wire));
        }

        foreach (var variant in LiengVariants.All)
        {
            builder.Services.AddSingleton<ICardBotGame>(new LiengBotGame(variant.GameId));
        }
    }

    /// <summary>None of its own: its tables are reached through the realtime socket's rooms.</summary>
    public void MapEndpoints(WebApplication app)
    {
    }
}

/// <summary>
/// Phỏm at the card tables: its games and its bots. After the tables' frame, under their switch (<see cref="CardTableModules.Of"/>).
/// </summary>
internal sealed class PhomModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder)
    {
        var wire = builder.Configuration.CardTablesWire();
        foreach (var variant in PhomVariants.All)
        {
            // Sunwin's 8, Hitclub's and Go88's 2008 on every host, as Sâm Lốc's versions (its switch, V070 / V579). Its frames
            // are drawn for the host's wire.
            builder.Services.AddSingleton<ITableGame>(new PhomGame(variant.GameId, wire));
        }

        foreach (var variant in PhomVariants.All)
        {
            builder.Services.AddSingleton<ICardBotGame>(new PhomBotGame(variant.GameId));
        }
    }

    /// <summary>None of its own: its tables are reached through the realtime socket's rooms.</summary>
    public void MapEndpoints(WebApplication app)
    {
    }
}

/// <summary>
/// Poker at the card tables: its games and its bots. After the tables' frame, under their switch (<see cref="CardTableModules.Of"/>).
/// </summary>
internal sealed class PokerModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder)
    {
        var wire = builder.Configuration.CardTablesWire();
        // Sunwin's 6, and Hitclub's and Go88's 6 (the same rules: docs/cong/SO-LUAT-NHOM-A.md §15), its frames drawn for the host's wire.
        builder.Services.AddSingleton<ITableGame>(new PokerGame(wire));
        builder.Services.AddSingleton<ICardBotGame, PokerBotGame>();
    }

    /// <summary>None of its own: its tables are reached through the realtime socket's rooms.</summary>
    public void MapEndpoints(WebApplication app)
    {
    }
}

/// <summary>
/// Xì Tố at the card tables: its games and its bots. After the tables' frame, under their switch (<see cref="CardTableModules.Of"/>).
/// </summary>
internal sealed class XiToModule : IGameHostModule
{
    public void AddServices(WebApplicationBuilder builder)
    {
        var wire = builder.Configuration.CardTablesWire();
        foreach (var variant in XiToVariants.All)
        {
            // Sunwin's 7, Hitclub's and Go88's 2007 on every host, as Sâm Lốc's versions (its switch, V120 / V607).
            builder.Services.AddSingleton<ITableGame>(new XiToGame(variant.GameId, wire));
        }

        foreach (var variant in XiToVariants.All)
        {
            builder.Services.AddSingleton<ICardBotGame>(new XiToBotGame(variant.GameId));
        }
    }

    /// <summary>None of its own: its tables are reached through the realtime socket's rooms.</summary>
    public void MapEndpoints(WebApplication app)
    {
    }
}

/// <summary>
/// Catte at the card tables: its game and its bots (docs/cong/go88/HOP-DONG-CATTE.md). After the tables' frame, under their switch
/// (<see cref="CardTableModules.Of"/>).
/// </summary>
internal sealed class CatteModule : IGameHostModule
{
    /// <summary>
    /// 603 on every host, as the other card games' versions: a lobby answers only the game its wire names (TableWireTable) — the
    /// generation-B wire's 18, none of Sunwin's —, and the game stays closed until its switch opens (V760). Its bots sit only while a
    /// row of game.card_bot_settings turns them on: V764's, with the other generation-B versions'.
    /// </summary>
    public void AddServices(WebApplicationBuilder builder) => builder.Services
        .AddSingleton<ITableGame>(new CatteGame())
        .AddSingleton<ICardBotGame>(new CatteBotGame());

    /// <summary>None of its own: its tables are reached through the realtime socket's rooms.</summary>
    public void MapEndpoints(WebApplication app)
    {
    }
}

/// <summary>
/// Cào Rùa at the card tables: its game and its bots (docs/cong/go88/HOP-DONG-CAO-RUA.md). After the tables' frame, under their switch
/// (<see cref="CardTableModules.Of"/>).
/// </summary>
internal sealed class CaoRuaModule : IGameHostModule
{
    /// <summary>
    /// 604 on every host, as the other card games' versions: a lobby answers only the game its wire names (TableWireTable) — the
    /// generation-B wire's 15, none of Sunwin's —, and the game stays closed until its switch opens (V763). Its bots sit only while a
    /// row of game.card_bot_settings turns them on: V764's, with the other generation-B versions'.
    /// </summary>
    public void AddServices(WebApplicationBuilder builder) => builder.Services
        .AddSingleton<ITableGame>(new CaoRuaGame())
        .AddSingleton<ICardBotGame>(new CaoRuaBotGame());

    /// <summary>None of its own: its tables are reached through the realtime socket's rooms.</summary>
    public void MapEndpoints(WebApplication app)
    {
    }
}
