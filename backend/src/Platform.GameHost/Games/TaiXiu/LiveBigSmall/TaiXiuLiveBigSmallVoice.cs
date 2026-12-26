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
        TaiXiuC5JackpotChatComposer.Road(TaiXiuC5JackpotRoad.Of(newestFirst), random);

    public string? Dealer(string? dealerName, Random random) =>
        TaiXiuC5JackpotChatComposer.Dealer(dealerName, random) is { } line
        && !line.Contains("chẵn", StringComparison.Ordinal) && !line.Contains("lẻ", StringComparison.Ordinal) ? line : null;
}
