using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Platform.GameHost.Tables;

namespace Platform.GameHost.CardBots;

/// <summary>
/// The whole truth of a round as ONE machine seat is shown it (docs/THIET-KE-BOT-GAME-BAI.md §4.9, part F): every dealt seat's
/// own view, each of them the frame that seat alone would read, its cards in it. Only a table shows one and only a machine's
/// watch is given one (<see cref="IMachineWatch.SeeTruth"/>): a sandbox feature the owner asked for, no part of it on any wire.
/// The views stay in their bytes until a decision asks for them — a table shows the truth at every step, a bot decides at few.
/// </summary>
/// <param name="give">The table drew the round as one the bots give to the people at it.</param>
/// <param name="isBot">Whether a player is a bot: the director's word, safe from any thread.</param>
internal sealed class CardBotSight(ImmutableArray<SeatView> views, bool give, Func<long, bool> isBot)
{
    public bool Give => give;

    public bool IsBot(long playerId) => isBot(playerId);

    /// <summary>Each dealt seat's view, as its seat would read it: <c>[type, payload]</c>. Parsed anew at each call, for the one thread of the bot that asks.</summary>
    public IEnumerable<JsonArray> Frames()
    {
        foreach (var view in views)
        {
            if (JsonNode.Parse(view.Frame.Json) is JsonArray frame)
            {
                yield return frame;
            }
        }
    }
}
