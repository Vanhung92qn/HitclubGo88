using Games.Poker;
using Platform.GameHost.CardBots;
using Platform.Protocol.Poker;

namespace Platform.GameHost.Games.Poker;

/// <summary>Poker's bots (docs/THIET-KE-BOT-GAME-BAI.md §5.6): a player per bot, with the brain of its skill and the chips it buys.</summary>
internal sealed class PokerBotGame : ICardBotGame
{
    public int GameId => PokerWire.GameId;

    /// <summary>The client's turn bar is 20 s and the table's turn a margin longer: a bot never thinks past 12 s.</summary>
    public TimeSpan MostThink { get; } = TimeSpan.FromSeconds(12);

    /// <summary>The deal of the fullest table: the animation grows with the seats, and at a table of fewer a bot only looks a little longer.</summary>
    public TimeSpan DealAnimation { get; } = PokerClock.DealAnimation(PokerWire.MaximumPlayers);

    /// <remarks>
    /// The one brain of the seated bots is the super-expert (<see cref="SuperExpertBrain"/>, docs/THIET-KE-BOT-GAME-BAI.md §4.9); the
    /// admin's skill names the brain that decides only when the table showed no truth that fits.
    /// </remarks>
    public ICardBotPlayer NewPlayer(long playerId, CardBotSkill skill, long buyIn) =>
        new PokerBotPlayer(
            playerId,
            skill switch
            {
                CardBotSkill.Novice => new NoviceBrain(),
                CardBotSkill.Baseline => new BaselineBrain(),
                _ => new ExpertBrain(),
            },
            new CryptoShuffleSource(),
            buyIn,
            new SuperExpertBrain());
}
