namespace Games.TaiXiu;

/// <summary>
/// The two sides of a round. The values ARE the client's <c>eid</c> (TaiXiuGameView.ts:340-341: 1 Tài, 2 Xỉu) and the
/// codes stored in <c>game.bet.side</c>, so a side crosses the wire and the database without a mapping.
/// </summary>
public enum Side : byte
{
    /// <summary>Big: a total above 10.</summary>
    Tai = 1,

    /// <summary>Small: a total of 10 or less.</summary>
    Xiu = 2,
}

public static class SideExtensions
{
    public static Side Opposite(this Side side) => side switch
    {
        Side.Tai => Side.Xiu,
        Side.Xiu => Side.Tai,
        _ => throw new ArgumentOutOfRangeException(nameof(side), side, "Unknown side."),
    };

    /// <summary>The side the client sent as <c>eid</c>, or null for anything else.</summary>
    public static Side? FromWire(long eid) => eid switch
    {
        1 => Side.Tai,
        2 => Side.Xiu,
        _ => null,
    };
}
