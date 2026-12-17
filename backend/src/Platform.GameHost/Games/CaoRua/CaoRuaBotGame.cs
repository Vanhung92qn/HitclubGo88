using Platform.GameHost.CardBots;
using Platform.GameHost.Tables;
using Platform.Protocol.CaoRua;

namespace Platform.GameHost.Games.CaoRua;

/// <summary>
/// Cào Rùa's bots (docs/cong/go88/HOP-DONG-CAO-RUA.md §16 R7; docs/THIET-KE-BOT-GAME-BAI.md): a player per bot. A round asks no
/// decision of anybody — the deal decides it, turning cards over changes nothing (contract §4.5) —, so there is no brain and no skill:
/// a bot says "ready" and turns its cards over as a person does (Q8). What the bots give away, or play to win, is drawn by the deal
/// (<see cref="CaoRuaGame.Strength"/>, the seat's true end of the deal).
/// </summary>
internal sealed class CaoRuaBotGame : ICardBotGame
{
    public int GameId => CaoRuaWire.CanonicalGameId;

    /// <summary>
    /// What a bot's reveal waits at the most once a held round runs again (<see cref="ICardBotPlayer.ClockRenewed"/>): the table's one
    /// clock is then a whole reveal again, 15 s, and the bot's last card goes well within it. Every other reveal goes at the time the bot
    /// planned (<see cref="CaoRuaBotPlayer"/>), whatever the admin's think.
    /// </summary>
    public TimeSpan MostThink { get; } = TimeSpan.FromSeconds(4);

    /// <inheritdoc/>
    public TimeSpan DealAnimation => CaoRuaClock.DealAnimation;

    /// <remarks>Every skill plays alike: there is nothing to play.</remarks>
    public ICardBotPlayer NewPlayer(long playerId, CardBotSkill skill, long buyIn) => new CaoRuaBotPlayer(playerId, new CryptoRandomSource());
}
