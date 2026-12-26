using System.Globalization;
using Games.TaiXiu.LiveBigSmall;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Live.GenerationB;
using Platform.GameHost.Games.TaiXiu.C5Jackpot;
using Platform.Protocol.TaiXiu.LiveBigSmall;

namespace Platform.GameHost.Games.TaiXiu.LiveBigSmall;

/// <summary>
/// What a guest of Tài Xỉu Live's gen-B table says: the family's words (<see cref="TaiXiuChatComposer"/>) and those of the family's other dealer
/// table (<see cref="TaiXiuC5JackpotChatComposer"/>: its hours, its road, its words to the dealer) — but none of Chẵn or Lẻ, which this table
/// has no gate for.
/// </summary>
internal sealed class TaiXiuLiveBigSmallVoice : ILiveGenerationBVoice
{
    public static TaiXiuLiveBigSmallVoice Instance { get; } = new();

    private TaiXiuLiveBigSmallVoice()
    {
    }

    public string? Call(short gate, bool slang, Random random) =>
        TaiXiuChatComposer.Compose(gate == TaiXiuLiveBigSmallWire.Tai ? TaiXiuChatEvent.CallTai : TaiXiuChatEvent.CallXiu, slang, random);

    public string? Won(short gate, bool slang, Random random) => TaiXiuC5JackpotChatComposer.Won(slang, random);

    public string? Lost(bool slang, Random random) => TaiXiuC5JackpotChatComposer.Lost(slang, random);

    public string? Idle(DayPart part, bool slang, Random random) => TaiXiuC5JackpotChatComposer.Idle(part, slang, random);

    public string? Road(IReadOnlyList<string> newestFirst, Random random) =>
        TaiXiuC5JackpotChatComposer.Road(TaiXiuC5JackpotRoad.Of([.. newestFirst.Select(AsRoad)]), random);

    public string? Dealer(string? dealerName, Random random) =>
        TaiXiuC5JackpotChatComposer.Dealer(dealerName, random) is { } line
        && !line.Contains("chẵn", StringComparison.Ordinal) && !line.Contains("lẻ", StringComparison.Ordinal) ? line : null;

    /// <summary>A result of ours, <c>"135"</c>, as the family's road reads one, <c>"1,3,5"</c>; as it is when it is no dice of ours (the road ends there).</summary>
    private static string AsRoad(string resultRaw) => TaiXiuLiveBigSmallRules.TryReadDice(resultRaw) is { } dice
        ? string.Create(CultureInfo.InvariantCulture, $"{dice.First},{dice.Second},{dice.Third}")
        : resultRaw;
}
