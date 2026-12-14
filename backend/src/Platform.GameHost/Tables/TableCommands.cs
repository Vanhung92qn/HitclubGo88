using System.Collections.Frozen;
using Platform.GameHost.Realtime;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tables;

/// <summary>
/// The room commands a table of a game takes, as its sockets' loops must treat them (docs/THIET-KE-P6.md §5.9): the
/// frame's own and the game's. Built once a game; a room frame is routed socket → binding → table → game → cmd, so two
/// games may give one number two meanings.
/// </summary>
internal static class TableCommands
{
    /// <summary>"Ready" and the owner's "start" (one command, or 698 for a game that counts down): 3 at once, then one a second, per player.</summary>
    public static readonly RequestBudget ReadyBudget = new("table.ready", Burst: 3, TimeSpan.FromSeconds(1), PerPlayer: true);

    /// <summary>A buy-in at a table of the table stack (699): 3 at once, then one a second, per player.</summary>
    public static readonly RequestBudget BuyInBudget = new("table.buyin", Burst: 3, TimeSpan.FromSeconds(1), PerPlayer: true);

    /// <summary>A move of a game: 4 at once, then two a second, per player. Over it a frame is a flood, not a move.</summary>
    public static readonly RequestBudget MoveBudget = new("table.move", Burst: 4, TimeSpan.FromMilliseconds(500), PerPlayer: true);

    /// <summary>
    /// A chat line: three at once, then one every two seconds, per player (docs/THIET-KE-P6.md §5.13). Over it a line is
    /// dropped and counted: the player's own box shows nothing until a line comes back, so nothing is owed an answer.
    /// </summary>
    public static readonly RequestBudget ChatBudget = new("table.chat", Burst: 3, TimeSpan.FromSeconds(2), PerPlayer: true);

    /// <summary>
    /// "Báo quây": only the limit of a flood. The TABLE answers every report that reaches it and records one a minute a
    /// player (<see cref="TablePolicy.ReportEvery"/>) — a budget of one a minute here would leave the second press
    /// without the words the client waits to show.
    /// </summary>
    public static readonly RequestBudget ReportBudget = new("table.report", Burst: 2, TimeSpan.FromSeconds(5), PerPlayer: true);

    /// <summary>
    /// The buy-in a JoinRoom carried (<c>[3, zone, rid, pwd, null, {m}]</c>, a dialect that <see cref="Realtime.Dialects.ISocketDialect.BuysInAtJoin"/>;
    /// docs/cong/go88/THIET-KE-BAN-CHOI.md §8, B2b): handed to the table by the socket, right after the join it came with, never by a
    /// client. Below 0, so no frame names it: no game's command table holds it (<see cref="For"/>), and a room frame whose command is not
    /// in its table never reaches one. The table buys it as a 699 — the sitting's next number, the same transaction, the same words —
    /// when it is the sitting's first.
    /// </summary>
    public const long BuyInAtJoin = -TableWire.BuyIn;

    /// <summary>
    /// The room commands no game may claim: ready / start, the owner's start of a game that counts down, chat, report — and the
    /// socket's own buy-in at a join.
    /// </summary>
    private static readonly long[] Own = [TableWire.Ready, TableWire.StartNow, TableWire.Chat, TableWire.Report, BuyInAtJoin];

    /// <summary>
    /// The table of <paramref name="game"/>. "Ready", the owner's START (698, only at a game that counts down) and every
    /// command of the game are <see cref="QueueClass.Ordered"/>: a move dropped because a socket's work queue was busy is
    /// a turn lost, and money with it. A chat line and a report are <see cref="QueueClass.Droppable"/>: nothing of a
    /// round hangs on either.
    /// </summary>
    public static RoomCommandTable For(ITableGame game)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (Own.FirstOrDefault(game.RoomCommands.Contains) is var claimed and not 0)
        {
            throw new InvalidOperationException($"Game {game.GameId} claims room command {claimed}, which is the frame's own.");
        }

        var commands = new Dictionary<long, RoomCommand>
        {
            [TableWire.Ready] = new(TableWire.Ready, QueueClass.Ordered, ReadyBudget),
            [TableWire.Chat] = new(TableWire.Chat, QueueClass.Droppable, ChatBudget),
            [TableWire.Report] = new(TableWire.Report, QueueClass.Droppable, ReportBudget),
        };
        if (game.Rules.Start is StartPolicy.ReadyThenCountdown)
        {
            commands[TableWire.StartNow] = new(TableWire.StartNow, QueueClass.Ordered, ReadyBudget);
        }

        // The buy-in is the frame's at a table of the table stack — money, so never dropped; at any other table the number
        // is free for a game (Sâm's 699 is not a buy-in).
        if (game.Rules.BuyIn is not null)
        {
            if (game.RoomCommands.Contains(TableWire.BuyIn))
            {
                throw new InvalidOperationException($"Game {game.GameId} buys in at its tables and claims room command {TableWire.BuyIn}, which is the frame's buy-in.");
            }

            commands[TableWire.BuyIn] = new(TableWire.BuyIn, QueueClass.Ordered, BuyInBudget);
        }

        foreach (var command in game.RoomCommands)
        {
            commands[command] = new RoomCommand(command, QueueClass.Ordered, MoveBudget);
        }

        return new RoomCommandTable(game.GameId, commands.ToFrozenDictionary());
    }
}
