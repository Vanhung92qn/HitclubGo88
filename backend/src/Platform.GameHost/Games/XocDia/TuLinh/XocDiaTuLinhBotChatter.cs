using Games.XocDia;

namespace Platform.GameHost.Games.XocDia.TuLinh;

/// <summary>
/// Tứ Linh's guests talk: the family's chatter (<see cref="XocDiaBotChatter"/>) in each of the four rooms, in the Tứ Linh client's
/// words (<see cref="XocDiaTuLinhChatComposer"/>). Off unless the virtual table and its chat are both on
/// (<see cref="XocDiaTuLinhHosting.VirtualChatEnabledKey"/>). Only the guests in the room's seats speak
/// (<see cref="XocDiaTuLinhSeating.SeatedGuests"/>) — seated in every zone's list, its own player left out of it — each under its
/// own id: its line shows in its seat's bubble (XocDiaTuLinhGameView.ts:1526-1544, 2143-2156).
/// </summary>
internal sealed class XocDiaTuLinhBotChatter : XocDiaBotChatter
{
    /// <param name="enabled">Whether the guests talk: the virtual table's switch and the chat's, both.</param>
    /// <param name="perMinute">The lines a room's guests may say a minute, all together.</param>
    public XocDiaTuLinhBotChatter(bool enabled, int perMinute, TimeProvider time, ILogger<XocDiaTuLinhBotChatter> logger)
        : this(enabled, perMinute, time, logger, Random.Shared)
    {
    }

    /// <param name="random">No money depends on it: <see cref="Random"/> is right here.</param>
    internal XocDiaTuLinhBotChatter(bool enabled, int perMinute, TimeProvider time, ILogger logger, Random random)
        : base(enabled, perMinute, XocDiaTuLinhOptions.AllRooms.Count, XocDiaTuLinhChatVoice.Instance, time, logger, random)
    {
    }

    /// <summary>The guests' clicks of round <paramref name="roundId"/> a 901 just told (<see cref="XocDiaBotChatter.Betting"/>).</summary>
    public void Betting(XocDiaTuLinhRoom room, long roundId, IReadOnlyList<PlacedBet> clicks) => Betting((int)room, roundId, clicks);

    /// <summary>Round <paramref name="roundId"/> paid its guests (<see cref="XocDiaBotChatter.Finished"/>).</summary>
    public void Finished(
        XocDiaTuLinhRoom room, long roundId, Coins coins, IReadOnlyList<PlayerOutcome> outcomes, IReadOnlyDictionary<long, IReadOnlyDictionary<int, long>> stakes) =>
        Finished((int)room, roundId, coins, outcomes, stakes);

    /// <summary>A tick of the narrator in a room (<see cref="XocDiaBotChatter.Tick"/>).</summary>
    public IReadOnlyList<XocDiaGuestLine> Tick(XocDiaTuLinhRoom room, long roundId, IReadOnlyList<long> listed, bool watched) =>
        Tick((int)room, roundId, listed, watched);
}
