namespace Platform.GameHost.Games.Bots;

/// <summary>
/// The money a bot shows in a seat (owner, 2026-10-13): "bot ngồi ghế … hiện toàn tiền tỷ, tôi muốn nó tầm vài chục triệu
/// đến tầm 200Tr thôi cho thật, các game có ghế ngồi sau này cũng như thế thôi" — the seated bots showed billions; a real
/// table's seats hold a few tens of millions up to about 200 million, and so will the bots of every seated game to come.
/// Whole coins, both bounds inclusive. Sicbo's bots are display-only: its virtual table spreads their money as a real
/// table's, up to <see cref="MaxSeatMoney"/>, and seats the richest — at a full table, in this band (SicboVirtualTable).
/// A seated game whose bots play real money seats a bot only while <see cref="IsSeatable"/>.
/// </summary>
internal static class BotSeats
{
    /// <summary>The least a seated bot shows: twenty million coins.</summary>
    public const long MinSeatMoney = 20_000_000;

    /// <summary>The most a seated bot shows: two hundred million coins.</summary>
    public const long MaxSeatMoney = 200_000_000;

    /// <summary>Whether a bot holding <paramref name="balance"/> may sit: within [<see cref="MinSeatMoney"/>, <see cref="MaxSeatMoney"/>].</summary>
    public static bool IsSeatable(long balance) => balance is >= MinSeatMoney and <= MaxSeatMoney;
}
