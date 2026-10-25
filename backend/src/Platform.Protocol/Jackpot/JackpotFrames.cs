using System.Globalization;
using System.Text.Json.Nodes;

namespace Platform.Protocol.Jackpot;

/// <summary>A winner a pop names on the wire: its uid (player id as a string) and what it won.</summary>
public readonly record struct JackpotWinnerShown(long PlayerId, long Won);

/// <summary>A game's pool as a lobby or a Dual socket shows it.</summary>
public readonly record struct JackpotPoolShown(long GameId, long Amount);

/// <summary>
/// The jackpot's payloads every game client reads alike (docs/THIET-KE-HU.md model A — LAB ONLY; docs/HOP-DONG-BAU-CUA.md
/// §10; server-39's Tứ Linh read the same): the pool's meter (207), a pop (206) and the Dual socket's list (10000). Payloads
/// only — each socket wraps them in its own frame (a Dual frame names its game; a Simms room's frame carries it too). The
/// clients never ask for any of them: the server pushes them.
/// </summary>
public static class JackpotFrames
{
    /// <summary>INGAME_JACKPOT: a pop — the meter goes to <c>ba</c>, each winner's avatar shows <c>mX</c>, the local winner's popup.</summary>
    public const long Pop = 206;

    /// <summary>INGAME_GET_JACKPOTS: the pool's meter, counted up to <c>ba</c>.</summary>
    public const long Meter = 207;

    /// <summary>JACKPOT_IN_GAME_DUAL: every Dual game's pool (<c>Js</c>, always an array: the clients <c>find</c> in it unguarded).</summary>
    public const long DualPools = 10000;

    /// <summary><c>{cmd: 207, ba}</c>.</summary>
    public static JsonObject MeterOf(long amount) => new() { ["cmd"] = Int(Meter), ["ba"] = Int(Amount(amount)) };

    /// <summary>
    /// <c>{cmd: 206, ba, wns: [{uid, mX}]}</c>: <paramref name="amount"/> the pool after the pop (its seed); one entry a uid
    /// (a uid twice restarts the client's popup with the last). The pop moves no money on the client.
    /// </summary>
    public static JsonObject PopOf(long amount, IReadOnlyList<JackpotWinnerShown> winners)
    {
        ArgumentNullException.ThrowIfNull(winners);
        var wns = new JsonArray();
        foreach (var winner in winners.DistinctBy(winner => winner.PlayerId))
        {
            wns.Add(new JsonObject { ["uid"] = winner.PlayerId.ToString(CultureInfo.InvariantCulture), ["mX"] = Int(Amount(winner.Won)) });
        }

        return new JsonObject { ["cmd"] = Int(Pop), ["ba"] = Int(Amount(amount)), ["wns"] = wns };
    }

    /// <summary><c>{cmd: 10000, Js: [{gid, ba}]}</c>.</summary>
    public static JsonObject DualPoolsOf(IReadOnlyList<JackpotPoolShown> pools)
    {
        ArgumentNullException.ThrowIfNull(pools);
        var js = new JsonArray();
        foreach (var pool in pools)
        {
            js.Add(new JsonObject { ["gid"] = Int(pool.GameId), ["ba"] = Int(Amount(pool.Amount)) });
        }

        return new JsonObject { ["cmd"] = Int(DualPools), ["Js"] = js };
    }

    private static long Amount(long amount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(amount, 9_007_199_254_740_991);
        return amount;
    }

    private static JsonValue Int(long value) => JsonValue.Create(value);
}
