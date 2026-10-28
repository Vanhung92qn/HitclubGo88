using Platform.Protocol.Tables;

namespace Platform.GameHost.Tables;

/// <summary>
/// What sitting down at a table of a game takes, as the lobby, the joins, the bookings and the tables say it — one place
/// for the numbers: a round's hold (<see cref="ITableGame.HoldFor"/>), or, for a game of the table stack, the least and
/// the most a sitting buys (<see cref="BuyInRules"/>, in stakes of the table).
/// </summary>
internal static class TableEntry
{
    /// <summary>What a sitting with no chips buys at least (<c>mMBI</c>).</summary>
    public static long LeastBuyIn(this BuyInRules rules, long stake) => checked(rules.LeastStakes * stake);

    /// <summary>What a sitting may hold at most after a buy-in (<c>MMBI</c>).</summary>
    public static long MostBuyIn(this BuyInRules rules, long stake) => checked(rules.MostStakes * stake);

    /// <summary>The least chips a seat is dealt in with (K2), and short below (K3): what the deal asks of each seat under the stacks' locks.</summary>
    public static long LeastDealt(this BuyInRules rules, long stake) => checked(rules.DealtFromStakes * stake);

    /// <summary>
    /// The least main balance a player is asked for before it is seated at a table of <paramref name="seats"/> seats at
    /// <paramref name="stake"/> — early, on a read: the hold, or the buy-in, decides under its lock.
    /// </summary>
    public static long ToSit(this ITableGame game, long stake, int seats) =>
        game.Rules.BuyIn is { } buyIn ? buyIn.LeastBuyIn(stake) : game.HoldFor(stake, seats);

    /// <summary>A room of <paramref name="game"/> as the lobby names it — with the least and the most a sitting buys there, for a game that buys in.</summary>
    public static TableTicket Ticket(this ITableGame game, long roomId, long serverId, long stake, int seats) =>
        game.Rules.BuyIn is { } buyIn
            ? new TableTicket(roomId, serverId, game.GameId, stake, seats, buyIn.LeastBuyIn(stake), buyIn.MostBuyIn(stake))
            : new TableTicket(roomId, serverId, game.GameId, stake, seats);
}
