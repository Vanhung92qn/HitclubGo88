using System.Text.Json;

namespace Platform.Ledger.Tests.Volta;

/// <summary>
/// The provider's frames as game-live captured them read-only on 2026-11-18 (docs/HOP-DONG-VOLTA.md §13.4): one 313 match (406258,
/// Portugal – England, Away won) seen before its start, live and with its result; one 325 match (537025, Manchester City – Paris Saint
/// Germain, Home won) Active, Finished, live and Settled; a 325 jackpot and statistics frame. Field "31" (the provider's players, real names)
/// is removed and the CDN hosts replaced; everything else is as it came.
/// </summary>
internal static class VoltaGoldenFrames
{
    private static readonly Lazy<JsonDocument> Document = new(() =>
    {
        using var stream = typeof(VoltaGoldenFrames).Assembly.GetManifestResourceStream(
            typeof(VoltaGoldenFrames).Assembly.GetManifestResourceNames().Single(name => name.EndsWith("volta-frames-2026-11-18.json", StringComparison.Ordinal)))!;
        return JsonDocument.Parse(stream);
    });

    /// <summary>The 313 match's number.</summary>
    public const long ClassicMatch = 406258;

    /// <summary>The 325 match's number.</summary>
    public const long BalanceMatch = 537025;

    /// <summary>A 313 frame as the socket sent it (<c>{"t":"current","d":"…"}</c>): <c>pre</c>, <c>live</c> or <c>result</c>.</summary>
    public static string Classic(string moment) => Text("313", moment);

    /// <summary>A 325 frame as the socket sent it: <c>active</c>, <c>finished</c>, <c>live</c>, <c>settled</c>, <c>jackpot</c> or <c>stats</c>.</summary>
    public static string Balance(string moment) => Text("325", moment);

    /// <summary>The <c>d</c> of a 313 frame: the JSON string of its leagues.</summary>
    public static string ClassicData(string moment)
    {
        using var frame = JsonDocument.Parse(Classic(moment));
        return frame.RootElement.GetProperty("d").GetString()!;
    }

    private static string Text(string game, string moment) =>
        Document.Value.RootElement.GetProperty(game).GetProperty(moment).GetProperty("text").GetString()!;
}
