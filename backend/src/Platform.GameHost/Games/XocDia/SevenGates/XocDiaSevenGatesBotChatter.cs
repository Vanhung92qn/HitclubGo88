using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.XocDia.SevenGates;
using Platform.Protocol.XocDia.SevenGates;

namespace Platform.GameHost.Games.XocDia.SevenGates;

/// <summary>
/// The house rooms' guests talk: the family's chatter (<see cref="XocDiaBotChatter"/>) in each of the ten rooms — the players' tables have
/// no guest —, in the words of <see cref="XocDiaSevenGatesChatComposer"/>. Off unless the version's virtual table is on (its master switch,
/// <see cref="XocDiaSevenGatesVersion.BotsEnabledKey"/>, and names in the bot settings) and its row's <c>chat_on</c>. Only the guests in
/// the room's seats speak (<see cref="XocDiaSevenGatesSeating.SeatedGuests"/>), each under its own id: its line shows in its seat's bubble.
/// </summary>
internal sealed class XocDiaSevenGatesBotChatter : XocDiaBotChatter
{
    /// <param name="gameId">The version's gid: the bot settings its guests talk by.</param>
    /// <param name="tableOn">Whether the version's virtual table is on.</param>
    /// <param name="chatOn">Whether its chat is on without bot settings: the bot settings' switch stands in for it.</param>
    /// <param name="perMinute">The lines a room's guests may say a minute, all together, without bot settings.</param>
    /// <param name="knobs">The game's bot settings in force: where they say nothing, the options.</param>
    /// <param name="jackpotShown">Whether the Phoenix room shows "Hũ Phụng" (<see cref="XocDiaSevenGatesJackpot.On"/>): its guests then speak of it too.</param>
    public XocDiaSevenGatesBotChatter(
        short gameId, Func<bool> tableOn, bool chatOn, int perMinute, TimeProvider time, ILogger<XocDiaSevenGatesBotChatter> logger, IBotKnobs knobs, bool jackpotShown)
        : base(tableOn, chatOn, perMinute, XocDiaSevenGatesWire.Rooms, VoiceOf(jackpotShown), time, logger, Random.Shared, knobs, gameId)
    {
    }

    /// <param name="gameId">The version's gid: the bot settings its guests talk by.</param>
    /// <param name="enabled">Whether the guests talk: the version's virtual table's switch and its chat's, both.</param>
    /// <param name="perMinute">The lines a room's guests may say a minute, all together.</param>
    /// <param name="random">No money depends on it: <see cref="Random"/> is right here.</param>
    /// <param name="knobs">The game's bot settings in force, if any.</param>
    /// <param name="jackpotShown">Whether the Phoenix room shows "Hũ Phụng".</param>
    internal XocDiaSevenGatesBotChatter(
        short gameId, bool enabled, int perMinute, TimeProvider time, ILogger logger, Random random, IBotKnobs? knobs = null, bool jackpotShown = false)
        : base(() => enabled, enabled, perMinute, XocDiaSevenGatesWire.Rooms, VoiceOf(jackpotShown), time, logger, random, knobs, gameId)
    {
    }

    private static XocDiaSevenGatesChatVoice VoiceOf(bool jackpotShown) => new(jackpotShown ? XocDiaSevenGatesJackpotRoom.Room : null);
}
