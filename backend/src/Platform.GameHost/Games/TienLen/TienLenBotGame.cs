using Games.TienLen;
using Platform.GameHost.CardBots;

namespace Platform.GameHost.Games.TienLen;

/// <summary>Tiến Lên's bots (docs/THIET-KE-BOT-GAME-BAI.md §5.1): a player per bot, with the brain of its skill.</summary>
/// <param name="gameId">The version's canonical game id (<see cref="TienLenVariants"/>): its bots play its rules. One no version has throws.</param>
internal sealed class TienLenBotGame(int gameId) : ICardBotGame
{
    // The rules of every round but a table's first: the first differs only in its instant wins (TienLenVariant prices them
    // alike), which are the deal's and no brain reads.
    private readonly TienLenRules _rules = TienLenVariants.Of(gameId).OtherRounds;

    public int GameId => gameId;

    /// <summary>The client's turn bar is 20 s and the table's turn a margin longer: a bot never thinks past 12 s.</summary>
    public TimeSpan MostThink { get; } = TimeSpan.FromSeconds(12);

    /// <inheritdoc/>
    public TimeSpan DealAnimation => TienLenClock.DealAnimation;

    /// <remarks>
    /// The one brain of the seated bots is the super-expert (<see cref="SuperExpertBrain"/>, docs/THIET-KE-BOT-GAME-BAI.md §4.9) where
    /// it plays the version's rules; the admin's skill names the brain that decides when the table showed no truth that fits — and
    /// at every turn of a version whose rounds go on to every place (Miền Nam 3001), which the super-expert does not search: there
    /// a round is given or won by the deal alone (§5.1). Every brain plays the rules the table's rounds are played under.
    /// </remarks>
    public ICardBotPlayer NewPlayer(long playerId, CardBotSkill skill, long buyIn)
    {
        var rules = _rules;
        return new TienLenBotPlayer(
            playerId,
            rules,
            skill switch
            {
                CardBotSkill.Novice => new NoviceBrain(rules),
                CardBotSkill.Baseline => new BaselineBrain(rules),
                _ => new ExpertBrain(rules),
            },
            new CryptoShuffleSource(),
            SuperExpertBrain.Plays(rules) ? new SuperExpertBrain(rules) : null);
    }
}
