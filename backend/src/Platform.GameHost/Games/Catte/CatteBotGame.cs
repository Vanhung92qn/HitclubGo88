using Games.Catte;
using Platform.GameHost.CardBots;
using Platform.Protocol.Catte;

namespace Platform.GameHost.Games.Catte;

/// <summary>
/// Catte's bots (docs/cong/go88/HOP-DONG-CATTE.md §11, §16 C7; docs/THIET-KE-BOT-GAME-BAI.md §4.9): a player per bot, with the brain of
/// its skill. One version, so no variant: the rules are the family's.
/// </summary>
internal sealed class CatteBotGame : ICardBotGame
{
    public int GameId => CatteWire.CanonicalGameId;

    /// <summary>The client's turn bar is 18 s and the table's turn a margin longer (<see cref="CatteClock.Turn"/>): a bot never thinks past 12 s.</summary>
    public TimeSpan MostThink { get; } = TimeSpan.FromSeconds(12);

    /// <inheritdoc/>
    public TimeSpan DealAnimation => CatteClock.DealAnimation;

    /// <remarks>
    /// The one brain of the seated bots is the super-expert (<see cref="SuperExpertBrain"/>, docs/THIET-KE-BOT-GAME-BAI.md §4.9); the
    /// admin's skill names the brain that decides only when the table showed no truth that fits — Catte has no expert of its own, so
    /// the expert plays as the baseline (<see cref="CardBotSkill.Expert"/>).
    /// </remarks>
    public ICardBotPlayer NewPlayer(long playerId, CardBotSkill skill, long buyIn) =>
        new CatteBotPlayer(
            playerId,
            skill == CardBotSkill.Novice ? new NoviceBrain() : new BaselineBrain(),
            new CryptoShuffleSource(),
            new SuperExpertBrain());
}
