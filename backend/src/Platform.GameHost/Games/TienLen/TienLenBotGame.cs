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

    /// <remarks>"Cao thủ" plays the baseline until Tiến Lên's expert brain is built (step 3 of the design's plan).</remarks>
    public ICardBotPlayer NewPlayer(long playerId, CardBotSkill skill, long buyIn) =>
        new TienLenBotPlayer(playerId, skill == CardBotSkill.Novice ? new NoviceBrain() : new BaselineBrain(), new CryptoShuffleSource());
}
