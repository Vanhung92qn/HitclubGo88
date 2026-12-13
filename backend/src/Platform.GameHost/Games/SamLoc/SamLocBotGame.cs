using Games.SamLoc;
using Platform.GameHost.CardBots;

namespace Platform.GameHost.Games.SamLoc;

/// <summary>Sâm Lốc's bots (docs/THIET-KE-BOT-GAME-BAI.md §5.2): a player per bot, with the brain of its skill.</summary>
/// <param name="gameId">The version's canonical game id (<see cref="SamLocVariants"/>): its bots play its rules. One no version has throws.</param>
internal sealed class SamLocBotGame(int gameId) : ICardBotGame
{
    private readonly SamLocRules _rules = SamLocVariants.Of(gameId).Rules;

    public int GameId => gameId;

    /// <summary>The client's turn bar is 20 s and the table's turn a margin longer: a bot never thinks past 12 s.</summary>
    public TimeSpan MostThink { get; } = TimeSpan.FromSeconds(12);

    /// <inheritdoc/>
    public TimeSpan DealAnimation => SamLocClock.DealAnimation;

    /// <remarks>
    /// The one brain of the seated bots is the super-expert (<see cref="SuperExpertBrain"/>, docs/THIET-KE-BOT-GAME-BAI.md §4.9); the
    /// admin's skill names the brain that decides only when the table showed no truth that fits. Every brain plays the rules the
    /// table's rounds are played under (SamLocGame.Round).
    /// </remarks>
    public ICardBotPlayer NewPlayer(long playerId, CardBotSkill skill, long buyIn)
    {
        var rules = _rules;
        return new SamLocBotPlayer(
            playerId,
            rules,
            skill switch
            {
                CardBotSkill.Novice => new NoviceBrain(rules),
                CardBotSkill.Baseline => new BaselineBrain(rules),
                _ => new ExpertBrain(rules),
            },
            new CryptoShuffleSource(),
            new SuperExpertBrain(rules));
    }
}
