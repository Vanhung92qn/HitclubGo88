using Games.Phom;
using Platform.GameHost.CardBots;
using Platform.Protocol.Phom;

namespace Platform.GameHost.Games.Phom;

/// <summary>Phỏm's bots (docs/THIET-KE-BOT-GAME-BAI.md §5.5): a player per bot, with the brain of its skill.</summary>
internal sealed class PhomBotGame : ICardBotGame
{
    public int GameId => PhomWire.GameId;

    /// <summary>The client's turn bar is 20 s and the table's turn a margin longer: a bot never thinks past 12 s over one move.</summary>
    public TimeSpan MostThink { get; } = TimeSpan.FromSeconds(12);

    /// <remarks>"Cao thủ" plays the baseline until Phỏm's expert brain is built (step 7 of the design's plan).</remarks>
    public ICardBotPlayer NewPlayer(long playerId, CardBotSkill skill, long buyIn) =>
        new PhomBotPlayer(playerId, skill == CardBotSkill.Novice ? new NoviceBrain() : new BaselineBrain(), new CryptoShuffleSource());
}
