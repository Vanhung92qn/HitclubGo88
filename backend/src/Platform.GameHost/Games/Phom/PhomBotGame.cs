using Games.Phom;
using Platform.GameHost.CardBots;
using Platform.Protocol.Phom;

namespace Platform.GameHost.Games.Phom;

/// <summary>
/// Phỏm's bots (docs/THIET-KE-BOT-GAME-BAI.md §5.5): a player per bot, with the brain of its skill — every brain, and the player's
/// own reading of the table, under the rules of the version's id (<see cref="PhomVariants"/>).
/// </summary>
/// <param name="gameId">The version's canonical game id; one no version has throws.</param>
internal sealed class PhomBotGame(int gameId) : ICardBotGame
{
    private readonly PhomVariant _variant = PhomVariants.Of(gameId);

    private PhomRuleSet Rules => _variant.Rules;

    public int GameId => _variant.GameId;

    /// <summary>The client's turn bar is 20 s and the table's turn a margin longer: a bot never thinks past 12 s over one move.</summary>
    public TimeSpan MostThink { get; } = TimeSpan.FromSeconds(12);

    /// <inheritdoc/>
    public TimeSpan DealAnimation => PhomClock.DealAnimation;

    /// <remarks>
    /// The one brain of the seated bots is the super-expert (<see cref="SuperExpertBrain"/>, docs/THIET-KE-BOT-GAME-BAI.md §4.9); the
    /// admin's skill names the brain that decides only when the table showed no truth that fits.
    /// </remarks>
    public ICardBotPlayer NewPlayer(long playerId, CardBotSkill skill, long buyIn) =>
        new PhomBotPlayer(
            playerId,
            Rules,
            skill switch
            {
                CardBotSkill.Novice => new NoviceBrain(),
                CardBotSkill.Baseline => new BaselineBrain(),
                _ => new ExpertBrain(Rules),
            },
            new CryptoShuffleSource(),
            new SuperExpertBrain(Rules));
}
