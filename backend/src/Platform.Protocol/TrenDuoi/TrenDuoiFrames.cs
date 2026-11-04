using System.Text.Json.Nodes;

namespace Platform.Protocol.TrenDuoi;

/// <summary>
/// Where Trên Dưới travels and its command numbers, as the client spells them (docs/HOP-DONG-TREN-DUOI.md). The client sends
/// <c>[6, Zone, Plugin, {cmd, …}]</c> on the minigame socket (TrenDuoiMessageHandler.ts:112) and reads <c>[5, {cmd, …}]</c>,
/// routing every cmd from 1500 to 1599 to this game (MiniGameNodeController.ts:904). Route by zone and plugin first (CLAUDE.md §8).
/// </summary>
public static class TrenDuoiWire
{
    public const string Zone = "MiniGame";

    public const string Plugin = "updownPlugin";

    // TrenDuoiMessageHandler.ts:21-25.
    public const long Info = 1500;
    public const long Start = 1501;
    public const long Guess = 1502;
    public const long Stop = 1503;
    public const long Jar = 1504;

    /// <summary>The minigame socket's error frame: the client toasts its <c>mgs</c> (MiniGameNodeController.ts:892-894).</summary>
    public const long Error = 1;

    /// <summary><c>aid</c>: the one asset the client plays in (TrenDuoiMessageHandler.ts:100, 104).</summary>
    public const long Asset = 1;
}

/// <summary>An open session on the wire: 1500's <c>ss</c> and what goes beside it. 🔴 It has no field for the next card.</summary>
/// <param name="Items">Every card shown, oldest first (TrenDuoiGameView.ts:379, 393).</param>
/// <param name="RmT">Milliseconds left of the step's time (TrenDuoiGameView.ts:396).</param>
public sealed record TrenDuoiShown(IReadOnlyList<int> Items, long Sid, long Crd, long B, long Up, long Down, long RmT);

/// <summary>What a step tells: 1502. 🔴 Only the card it has just revealed.</summary>
public sealed record TrenDuoiStepShown(int Iid, long Crd, long B, long Sid, long Up, long Down, bool IF, long? J, bool Ng);

/// <summary>
/// Trên Dưới's frames, each spelled exactly as the client reads it; abbreviations: TDMH = TrenDuoiMessageHandler.ts, TDGV =
/// TrenDuoiGameView.ts. Contract: docs/HOP-DONG-TREN-DUOI.md §5. Every name is written out — no naming policy: <c>Js</c>,
/// <c>J</c>, <c>rmT</c>, <c>iF</c>, <c>iJ</c> are case-exact.
/// </summary>
public static class TrenDuoiFrames
{
    private const long ExtensionResponse = 5;

    /// <summary>
    /// 1500 (TDMH:43-52; TDGV:375-399): <c>Js</c> always — the client reads its length unguarded; with a session, <c>ss</c> and,
    /// BESIDE it, <c>up</c>, <c>down</c>, <c>rmT</c>.
    /// </summary>
    public static JsonArray Info(IEnumerable<(long Stake, long Amount)> pools, TrenDuoiShown? session)
    {
        var body = new JsonObject { ["cmd"] = Int(TrenDuoiWire.Info), ["Js"] = Js(pools) };
        if (session is not null)
        {
            var items = new JsonArray();
            foreach (var card in session.Items)
            {
                items.Add(Int(card));
            }

            body["ss"] = new JsonObject
            {
                ["items"] = items,
                ["sid"] = Int(session.Sid),
                ["crd"] = Int(session.Crd),
                ["b"] = Int(session.B),
            };
            body["up"] = Int(session.Up);
            body["down"] = Int(session.Down);
            body["rmT"] = Int(session.RmT);
        }

        return Extension(body);
    }

    /// <summary>1501, the session opened (TDMH:59-66).</summary>
    public static JsonArray Started(int iid, long crd, long b, long sid, long up, long down) =>
        Extension(new JsonObject
        {
            ["cmd"] = Int(TrenDuoiWire.Start),
            ["iid"] = Int(iid),
            ["crd"] = Int(crd),
            ["b"] = Int(b),
            ["aid"] = Int(TrenDuoiWire.Asset),
            ["sid"] = Int(sid),
            ["up"] = Int(up),
            ["down"] = Int(down),
        });

    /// <summary>1501, refused: the client shows <c>mgs</c> and goes back to its start (TDMH:54-58).</summary>
    public static JsonArray StartRefused(string message)
    {
        ArgumentException.ThrowIfNullOrEmpty(message);
        return Extension(new JsonObject { ["cmd"] = Int(TrenDuoiWire.Start), ["mgs"] = message });
    }

    /// <summary>1502 (TDMH:69-80): <c>J</c> only with <c>iJ</c>, as the client reads it.</summary>
    public static JsonArray Step(TrenDuoiStepShown step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var body = new JsonObject
        {
            ["cmd"] = Int(TrenDuoiWire.Guess),
            ["iid"] = Int(step.Iid),
            ["crd"] = Int(step.Crd),
            ["b"] = Int(step.B),
            ["aid"] = Int(TrenDuoiWire.Asset),
            ["sid"] = Int(step.Sid),
            ["up"] = Int(step.Up),
            ["down"] = Int(step.Down),
            ["iF"] = step.IF,
            ["iJ"] = step.J is not null,
            ["ng"] = step.Ng,
        };
        if (step.J is { } jackpot)
        {
            body["J"] = Int(jackpot);
        }

        return Extension(body);
    }

    /// <summary>1503 (TDMH:83-86): without <c>crd</c> the client does nothing.</summary>
    public static JsonArray Stopped(long crd) => Extension(new JsonObject { ["cmd"] = Int(TrenDuoiWire.Stop), ["crd"] = Int(crd) });

    /// <summary>1504 (TDMH:89-90).</summary>
    public static JsonArray Jar(IEnumerable<(long Stake, long Amount)> pools) =>
        Extension(new JsonObject { ["cmd"] = Int(TrenDuoiWire.Jar), ["Js"] = Js(pools) });

    /// <summary>The minigame socket's error toast: 1502 has no refusal of its own (TDMH:68-81).</summary>
    public static JsonArray Error(string message)
    {
        ArgumentException.ThrowIfNullOrEmpty(message);
        return Extension(new JsonObject { ["cmd"] = Int(TrenDuoiWire.Error), ["mgs"] = message });
    }

    /// <summary><c>Js</c> (TDGV:470-474): matched by <c>aid</c> and <c>b</c>.</summary>
    private static JsonArray Js(IEnumerable<(long Stake, long Amount)> pools)
    {
        ArgumentNullException.ThrowIfNull(pools);
        var js = new JsonArray();
        foreach (var (stake, amount) in pools)
        {
            js.Add(new JsonObject { ["J"] = Int(amount), ["aid"] = Int(TrenDuoiWire.Asset), ["b"] = Int(stake) });
        }

        return js;
    }

    private static JsonArray Extension(JsonObject body) => new() { Int(ExtensionResponse), body };

    private static JsonValue Int(long value) => JsonValue.Create(value);
}
