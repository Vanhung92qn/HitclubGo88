using Games.Lieng;
using Platform.GameHost.CardBots;
using Platform.Protocol.Lieng;

namespace Platform.GameHost.Games.Lieng;

/// <summary>Liêng's bots (docs/THIET-KE-BOT-GAME-BAI.md §5.4): a player per bot, with the brain of its skill and the chips it buys.</summary>
internal sealed class LiengBotGame : ICardBotGame
{
    public int GameId => LiengWire.GameId;

    /// <summary>The client's turn bar is 20 s and the table's turn a margin longer: a bot never thinks past 12 s.</summary>
    public TimeSpan MostThink { get; } = TimeSpan.FromSeconds(12);

    /// <remarks>"Cao thủ" bets as the baseline until Liêng's expert brain is built (step 6 of the design's plan).</remarks>
    public ICardBotPlayer NewPlayer(long playerId, CardBotSkill skill, long buyIn) =>
        new LiengBotPlayer(playerId, skill == CardBotSkill.Novice ? new NoviceBrain() : new BaselineBrain(), new CryptoShuffleSource(), buyIn);
}
