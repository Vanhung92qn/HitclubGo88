using Games.TaiXiu;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.TaiXiu.Classic;

/// <summary>
/// The crowd's names chat in the face bots' place (P7d; owner, 2026-10-16: "Tên đám đông chat"; docs/THIET-KE-BOT-CHUNG.md
/// §2.3, §3.2 step 4). With <c>TaiXiu:Bots:Enabled</c> false and <c>TaiXiu:Bots:ChatEnabled</c> true, the idle banter the face
/// bots made is said by a crowd name in the room now — at their cadence (<see cref="TaiXiuClassicBotDirector.NextIdleChat"/>), under
/// the same room budget (<see cref="TaiXiuBotChatter"/>, <c>TaiXiu:Bots:ChatPerMinute</c>) — and a big name calls the side of
/// its big entry now and then, as a face bot calls its bet. With the face bots on, the crowd says nothing: they chat, as
/// before.
/// <list type="bullet">
/// <item>The crowd's director drives it, on the host that holds the round lease only: one room, one voice.</item>
/// <item>A name in the room now: a crowd identity (kind 3, no pool) of the round in progress, made before now, held by no
///   other game's place now (Crowd:Uses), and present now as that round's crowd draws its names
///   (<see cref="CrowdSplit.Present"/>). No round of the crowd in progress — its settings off, or none drawn yet — nobody
///   speaks.</item>
/// <item>A big name brags as a whale, any other name as a regular (<see cref="BotPersonas.SlangChance"/>).</item>
/// </list>
/// A line is posted under the name's player id like a person's (game.chat_message holds any player) and shown under its
/// display name, with nothing else of it: no profile, no balance (TaiXiuChatLine).
/// </summary>
internal sealed class TaiXiuClassicCrowdChatter(TaiXiuBotChatter chatter, TaiXiuBotOptions options, CrowdTimeline uses, BusinessCalendar calendar)
{
    // Written by the crowd's round task, read by its director's loop.
    private Room? _room;

    // The director's loop only.
    private DateTimeOffset _nextIdle;

    /// <summary>Whether the crowd's names chat: the face bots off, their chat on.</summary>
    public bool On => !options.Enabled && options.ChatEnabled;

    /// <summary>
    /// Round <paramref name="roundId"/>'s crowd draws its names from <paramref name="identities"/>, those present as full as
    /// <paramref name="presence"/> (<see cref="CrowdSplit.Names"/>): the room the crowd's names chat in while that round is the
    /// current one.
    /// </summary>
    public void SetRoom(long roundId, IReadOnlyList<CrowdIdentity> identities, double presence)
    {
        ArgumentNullException.ThrowIfNull(identities);
        Volatile.Write(ref _room, new Room(roundId, identities, presence));
    }

    /// <summary>
    /// Idle banter, asked at every read of the crowd's director with the round it read: when due, a name in the room now says
    /// a line, the room budget permitting. Fire and forget: chat never holds the director up.
    /// </summary>
    public void Idle(long? currentRoundId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (!On || now < _nextIdle || Volatile.Read(ref _room) is not { } room || room.RoundId != currentRoundId)
        {
            return;
        }

        _nextIdle = TaiXiuClassicBotDirector.NextIdleChat(now);
        var inRoom = InRoom(room, now);
        if (inRoom.Count == 0)
        {
            return;
        }

        var speaker = inRoom[Random.Shared.Next(inRoom.Count)];
        _ = chatter.TrySayAsync(speaker, TaiXiuChatEvent.Idle, Slang(speaker), cancellationToken);
    }

    /// <summary>
    /// A big entry of <paramref name="identityId"/> on <paramref name="side"/> was placed (P7d): now and then its big name calls
    /// that side, as often as a face bot calls its bet (<see cref="TaiXiuClassicBotDirector.CallChatChance"/>), the room budget
    /// permitting — correct to the name: the side its entry is on. For the crowd's director, once the entry's bet was taken.
    /// Fire and forget.
    /// </summary>
    public void OnBigEntry(long identityId, Side side, CancellationToken cancellationToken)
    {
        if (!On || Random.Shared.Next(100) >= TaiXiuClassicBotDirector.CallChatChance)
        {
            return;
        }

        var call = side == Side.Tai ? TaiXiuChatEvent.CallTai : TaiXiuChatEvent.CallXiu;
        _ = chatter.TrySayAsync(identityId, call, Slang(identityId), cancellationToken);
    }

    /// <summary>The tier a crowd name chats as: a big name a whale, any other a regular.</summary>
    internal static BotPersona PersonaOf(long identityId) => CrowdSplit.IsBigName(identityId) ? BotPersona.Whale : BotPersona.Regular;

    // Whether a line of this name reaches for slang; Random.Shared is thread-safe (the director's loop and its round task).
    private static bool Slang(long identityId) => Random.Shared.Next(100) < BotPersonas.SlangChance(PersonaOf(identityId));

    // The room's names in it at `now`: made before now, held by no other game's place now, present now.
    private List<long> InRoom(Room room, DateTimeOffset now)
    {
        var free = uses.IsOn ? CrowdNames.Free(room.Identities, now, uses, calendar) : room.Identities;
        var inRoom = new List<long>();
        foreach (var identity in free)
        {
            if (identity.CreatedAt < now && CrowdSplit.Present(identity.Id, now, room.Presence))
            {
                inRoom.Add(identity.Id);
            }
        }

        return inRoom;
    }

    /// <summary>A round's crowd as it draws its names: the round, the identities it draws from, and how full the room is.</summary>
    private sealed record Room(long RoundId, IReadOnlyList<CrowdIdentity> Identities, double Presence);
}
