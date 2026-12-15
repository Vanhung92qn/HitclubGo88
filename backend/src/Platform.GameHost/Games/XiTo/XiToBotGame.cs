using Games.XiTo;
using Platform.GameHost.CardBots;

namespace Platform.GameHost.Games.XiTo;

/// <summary>
/// Xì Tố's bots (docs/THIET-KE-BOT-GAME-BAI.md §5.7): a player per bot, with the brain of its skill and the chips it buys — and the
/// player's own reading of the table under the rules of the version's id (<see cref="XiToVariants"/>): how far a raise may go.
/// </summary>
/// <param name="gameId">The version's canonical game id; one no version has throws.</param>
internal sealed class XiToBotGame(int gameId) : ICardBotGame
{
    private readonly XiToVariant _variant = XiToVariants.Of(gameId);

    public int GameId => _variant.GameId;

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
            _variant.Rules,
            skill == CardBotSkill.Novice ? new NoviceBrain() : new BaselineBrain(),
            new CryptoShuffleSource(),
            buyIn,
            new SuperExpertBrain());
}
