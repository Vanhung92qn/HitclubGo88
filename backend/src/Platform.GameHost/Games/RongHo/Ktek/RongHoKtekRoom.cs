using Games.RongHo.Ktek;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Cc30;
using Platform.Protocol.RongHo.Ktek;

namespace Platform.GameHost.Games.RongHo.Ktek;

/// <summary>
/// The Rồng Hổ table of the <c>ktek_rng_3919</c> bundle as this host holds it: the crowded cc30 table
/// (<see cref="Cc30Table"/>) — the sockets that joined it, their players' balances, the round's guests
/// (<see cref="RongHoKtekVirtualTable"/>), the five seats and the table's chat. One table for everybody, as the other Ktek
/// tables show it.
/// <para>
/// 🔴 Its chat rides a channel of its own: the bundle filters chat by language
/// (gameState3919.js:145-148 <c>isSupportFilterChatByLanguage</c> returns true), so lines go out on
/// presence-&lt;tableId&gt;-vi and name "&lt;tableId&gt;-vi" as their groupId
/// (<see cref="RongHoKtekWire.ChatGroup"/>) — unlike Sicbo 3979 and Baccarat 3971, whose chat rides the table's own channel.
/// A line sent without the suffix reaches nobody, and no error says so.
/// </para>
/// </summary>
internal sealed class RongHoKtekRoom : Cc30Table
{
    /// <summary>The table with its chat kept in memory alone and every line of it: the tests'.</summary>
    public RongHoKtekRoom(Cc30Clock clock)
        : this(clock, null, null)
    {
    }

    /// <param name="tails">The rooms' tails: the chat kept across a deploy (null: in memory alone).</param>
    /// <param name="knobs">The bot settings: how many lines a joining client gets (null: every line kept).</param>
    public RongHoKtekRoom(Cc30Clock clock, BotChatTails? tails, IBotKnobs? knobs)
        : base(
            clock,
            RongHoKtekVariant.GameId,
            RongHoKtekWire.ServiceId,
            RongHoKtekWire.TableId,
            RongHoKtekWire.SeatCount,
            tails,
            knobs,
            RongHoKtekWire.ChatGroup(RongHoKtekWire.TableId))
    {
    }
}
