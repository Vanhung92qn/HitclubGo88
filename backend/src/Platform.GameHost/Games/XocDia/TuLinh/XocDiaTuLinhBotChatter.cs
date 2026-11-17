using Games.XocDia;
using Platform.GameHost.Games.Bots;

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
    /// <param name="tableOn">Whether the virtual table is on.</param>
    /// <param name="chatOn">Whether its chat is on, as configured: the bot settings' switch stands in for it.</param>
    /// <param name="perMinute">The lines a room's guests may say a minute, all together, as configured.</param>
    /// <param name="knobs">The game's bot settings in force: where they say nothing, the options.</param>
    public XocDiaTuLinhBotChatter(Func<bool> tableOn, bool chatOn, int perMinute, TimeProvider time, ILogger<XocDiaTuLinhBotChatter> logger, IBotKnobs knobs)
        : base(tableOn, chatOn, perMinute, XocDiaTuLinhOptions.AllRooms.Count, XocDiaTuLinhChatVoice.Instance, time, logger, Random.Shared, knobs, XocDiaTuLinhOptions.GameId)
    {
    }

    /// <param name="enabled">Whether the guests talk: the virtual table's switch and the chat's, both.</param>
    /// <param name="perMinute">The lines a room's guests may say a minute, all together.</param>
    /// <param name="random">No money depends on it: <see cref="Random"/> is right here.</param>
    /// <param name="knobs">The game's bot settings in force, if any.</param>
    internal XocDiaTuLinhBotChatter(bool enabled, int perMinute, TimeProvider time, ILogger logger, Random random, IBotKnobs? knobs = null)
        : base(() => enabled, enabled, perMinute, XocDiaTuLinhOptions.AllRooms.Count, XocDiaTuLinhChatVoice.Instance, time, logger, random, knobs, XocDiaTuLinhOptions.GameId)
    {
    }

    /// <summary>The guests' clicks of round <paramref name="roundId"/> a 901 just told (<see cref="XocDiaBotChatter.Betting"/>).</summary>
    public void Betting(XocDiaTuLinhRoom room, long roundId, IReadOnlyList<PlacedBet> clicks) => Betting((int)room, roundId, clicks);

    /// <summary>Round <paramref name="roundId"/> paid its guests (<see cref="XocDiaBotChatter.Finished"/>).</summary>
    public void Finished(
        XocDiaTuLinhRoom room, long roundId, Coins coins, IReadOnlyList<PlayerOutcome> outcomes, IReadOnlyDictionary<long, IReadOnlyDictionary<int, long>> stakes) =>
        Finished((int)room, roundId, coins, outcomes, stakes);

    /// <summary>A tick of the narrator in a room (<see cref="XocDiaBotChatter.Tick"/>).</summary>
    public IReadOnlyList<XocDiaGuestLine> Tick(XocDiaTuLinhRoom room, long roundId, IReadOnlyList<long> listed, bool watched, bool plays = true) =>
        Tick((int)room, roundId, listed, watched, plays);
}
