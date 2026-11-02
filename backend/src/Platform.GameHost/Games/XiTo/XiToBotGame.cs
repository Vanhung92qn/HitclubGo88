using Games.XiTo;
using Platform.GameHost.CardBots;
using Platform.Protocol.XiTo;

namespace Platform.GameHost.Games.XiTo;

/// <summary>Xì Tố's bots (docs/THIET-KE-BOT-GAME-BAI.md §5.7): a player per bot, with the brain of its skill and the chips it buys.</summary>
internal sealed class XiToBotGame : ICardBotGame
{
    public int GameId => XiToWire.GameId;

    /// <summary>The client's turn bar is 20 s and the table's turn a margin longer: a bot never thinks past 12 s.</summary>
    public TimeSpan MostThink { get; } = TimeSpan.FromSeconds(12);

    /// <inheritdoc/>
    public TimeSpan DealAnimation => XiToClock.DealAnimation;

    /// <remarks>
    /// The one brain of the seated bots is the super-expert (<see cref="SuperExpertBrain"/>, docs/THIET-KE-BOT-GAME-BAI.md §4.9); the
    /// admin's skill names the brain that decides only when the table showed no truth that fits: there is no "Cao thủ" of its own.
    /// </remarks>
    public ICardBotPlayer NewPlayer(long playerId, CardBotSkill skill, long buyIn) =>
        new XiToBotPlayer(
            playerId,
            skill == CardBotSkill.Novice ? new NoviceBrain() : new BaselineBrain(),
            new CryptoShuffleSource(),
            buyIn,
            new SuperExpertBrain());
}
