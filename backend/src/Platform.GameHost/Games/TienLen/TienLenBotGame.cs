using Games.TienLen;
using Platform.GameHost.CardBots;
using Platform.Protocol.TienLen;

namespace Platform.GameHost.Games.TienLen;

/// <summary>Tiến Lên's bots (docs/THIET-KE-BOT-GAME-BAI.md §5.1): a player per bot, with the brain of its skill.</summary>
internal sealed class TienLenBotGame : ICardBotGame
{
    public int GameId => TienLenWire.GameId;

    /// <summary>The client's turn bar is 20 s and the table's turn a margin longer: a bot never thinks past 12 s.</summary>
    public TimeSpan MostThink { get; } = TimeSpan.FromSeconds(12);

    /// <inheritdoc/>
    public TimeSpan DealAnimation => TienLenClock.DealAnimation;

    /// <remarks>
    /// The one brain of the seated bots is the super-expert (<see cref="SuperExpertBrain"/>, docs/THIET-KE-BOT-GAME-BAI.md §4.9); the
    /// admin's skill names the brain that decides only when the table showed no truth that fits.
    /// </remarks>
    public ICardBotPlayer NewPlayer(long playerId, CardBotSkill skill, long buyIn) =>
        new TienLenBotPlayer(
            playerId,
            skill switch
            {
                CardBotSkill.Novice => new NoviceBrain(),
                CardBotSkill.Baseline => new BaselineBrain(),
                _ => new ExpertBrain(),
            },
            new CryptoShuffleSource(),
            new SuperExpertBrain());
}
