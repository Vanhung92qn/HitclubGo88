using Games.MauBinh;
using Platform.GameHost.CardBots;
using Platform.Protocol.MauBinh;

namespace Platform.GameHost.Games.MauBinh;

/// <summary>Mậu Binh's bots (docs/THIET-KE-BOT-GAME-BAI.md §5.3): a player per bot, with the arranger of its skill.</summary>
internal sealed class MauBinhBotGame : ICardBotGame
{
    public int GameId => MauBinhWire.GameId;

    /// <summary>The client's arranging bar is 60 s and the table lays out a seat 3 s after it: a bot is done by 50 s.</summary>
    public TimeSpan MostThink { get; } = TimeSpan.FromSeconds(50);

    /// <inheritdoc/>
    public TimeSpan DealAnimation => TimeSpan.FromMilliseconds(2_500);

    /// <remarks>
    /// The one way the seated bots arrange is the super-expert's (<see cref="SuperExpertArranger"/>, docs/THIET-KE-BOT-GAME-BAI.md §4.9);
    /// the admin's skill names the arranger only when the table showed no truth that fits.
    /// </remarks>
    public ICardBotPlayer NewPlayer(long playerId, CardBotSkill skill, long buyIn) => new MauBinhBotPlayer(
        playerId,
        skill switch
        {
            CardBotSkill.Novice => new NoviceArranger(),
            CardBotSkill.Baseline => new BaselineArranger(),
            _ => new ExpertArranger(),
        },
        new CryptoRandomSource(),
        new SuperExpertArranger());
}
