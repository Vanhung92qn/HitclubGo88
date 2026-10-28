using Games.SamLoc;
using Platform.GameHost.CardBots;
using Platform.Protocol.SamLoc;

namespace Platform.GameHost.Games.SamLoc;

/// <summary>Sâm Lốc's bots (docs/THIET-KE-BOT-GAME-BAI.md §5.2): a player per bot, with the brain of its skill.</summary>
internal sealed class SamLocBotGame : ICardBotGame
{
    public int GameId => SamLocWire.GameId;

    /// <summary>The client's turn bar is 20 s and the table's turn a margin longer: a bot never thinks past 12 s.</summary>
    public TimeSpan MostThink { get; } = TimeSpan.FromSeconds(12);

    /// <remarks>"Cao thủ" plays the baseline until Sâm's expert brain is built (step 4 of the design's plan).</remarks>
    public ICardBotPlayer NewPlayer(long playerId, CardBotSkill skill, long buyIn) =>
        new SamLocBotPlayer(playerId, skill == CardBotSkill.Novice ? new NoviceBrain() : new BaselineBrain(), new CryptoShuffleSource());
}
