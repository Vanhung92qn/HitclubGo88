using System.Text.Json.Nodes;

namespace Platform.Protocol.DaoVang;

/// <summary>A row of the "who is playing" popup: one session that paid (docs/cong/go88/HOP-DONG-DAO-VANG.md §9).</summary>
/// <param name="Uid">The player's id; the client paints its own rows red (PopupInfoUserBetMinesItem.ts:91-92).</param>
/// <param name="Dn">The name shown.</param>
/// <param name="B">The stake.</param>
/// <param name="MX">What it paid.</param>
/// <param name="FactorHundredths">Its factor in hundredths; the client prints <c>v.toFixed(2) + "x"</c>, so <c>v</c> is a number.</param>
public sealed record DaoVangPlayed(long Uid, string Dn, long B, long MX, long FactorHundredths);

/// <summary>
/// The session the subscribe frame carries in <c>lss[0]</c> (§6.1). 🔴 It has no field for an unbroken rock: the bombs reach the
/// client only when the session is over.
/// </summary>
/// <param name="Sid">The session's number, which the client prints as "#sid".</param>
/// <param name="Opened">Every rock broken, oldest first — <c>sPos</c>.</param>
/// <param name="Gold">How many of them were gold — <c>nVa</c>, which must be above 0 for the client to call it running.</param>
/// <param name="Held">What taking the money now pays — <c>cVa</c>.</param>
/// <param name="AutoTakeLeftMs">Milliseconds left before the game takes it — <c>acoRm</c>.</param>
public sealed record DaoVangOpenShown(long Sid, long Stake, int Mines, IReadOnlyList<int> Opened, int Gold, long Held, long AutoTakeLeftMs);

/// <summary>
/// The session the subscribe frame carries when the last one has ENDED: only what the client reads of it (§6.1) — the stake and
/// bomb count it should put back on the board, and, when the game took the money itself, the toast it owes.
/// </summary>
public sealed record DaoVangEndedShown(long Sid, long Stake, int Mines, bool AutoTaken, long Paid);

/// <summary>What one broken rock tells when the session goes on: 1501 without <c>iF</c> (§6.2).</summary>
/// <param name="Steps">The money the session holds at 1, 2, … rocks of gold — the client's <c>al</c>, <c>[{ma}, …]</c>.</param>
public sealed record DaoVangBrokenShown(IReadOnlyList<int> Opened, long Held, long AutoTakeLeftMs, IReadOnlyList<long> Steps, long? Online);

/// <summary>What the end of a session tells: 1501 with <c>iF</c> (§6.2).</summary>
/// <param name="Opened">Every rock broken; a bomb is the last of them (BoardGridMines.ts:107).</param>
/// <param name="Mined">Every bomb of the board — only ever sent here.</param>
/// <param name="Paid">What it paid; 0 for a bomb.</param>
/// <param name="AutoTaken">The game took the money when the time ran out.</param>
public sealed record DaoVangEndShown(long Sid, IReadOnlyList<int> Opened, IReadOnlyList<int> Mined, long Paid, bool AutoTaken);

/// <summary>
/// Đào Vàng's frames, each spelled exactly as the client reads it (docs/cong/go88/HOP-DONG-DAO-VANG.md §6). Abbreviations: MSC =
/// MineSweeperController.ts, PIU = PopupInfoUserBetMines.ts, PIM = PopupInfoUserBetMinesItem.ts, DRP = DaoVangRewardPanel.ts.
/// Every name is written out — no naming policy: <c>iF</c>, <c>sPos</c>, <c>bPos</c>, <c>cVa</c>, <c>nVa</c>, <c>mX</c>,
/// <c>acoMs</c>, <c>acoRm</c>, <c>tP</c>, <c>tPI</c>, <c>pS</c>, <c>al</c>, <c>ma</c>, <c>fg</c> are case-exact.
/// </summary>
public static class DaoVangFrames
{
    private const long ExtensionResponse = 5;

    /// <summary>
    /// 1502 (MSC:148-155, :223-321). <c>lss</c> is always there — the client reads <c>lss[0]</c> unguarded (MSC:224).
    /// <c>al</c> here is the TABLE, an object keyed by bomb count as a string (DRP:56-58); at 1501 the same name carries a
    /// different shape, which is what the client reads there.
    /// </summary>
    /// <param name="table">Row <c>m</c> of the paytable, in hundredths, for every bomb count the client can send.</param>
    /// <param name="autoTakeMs">How long a session may sit before the game takes its money; above 0 the client shows the clock.</param>
    /// <param name="last">The player's newest session: open, ended, or neither.</param>
    /// <param name="settings">The stake and bomb count to put back on the board — <c>pS</c>.</param>
    /// <param name="online">How many are playing — <c>tP</c>; null hides the label (MSC:153).</param>
    /// <param name="played">The rows of the "who is playing" popup — <c>tPI</c>.</param>
    /// <param name="first">The player has never played: the client shows its four steps (MSC:151).</param>
    public static JsonArray Subscribed(
        IReadOnlyDictionary<int, IReadOnlyList<long>> table,
        long autoTakeMs,
        DaoVangOpenShown? open,
        DaoVangEndedShown? last,
        (long Stake, int Mines) settings,
        long? online,
        IReadOnlyList<DaoVangPlayed> played,
        bool first)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(played);
        var body = new JsonObject
        {
            ["cmd"] = Int(DaoVangWire.Subscribe),
            ["gid"] = Int(DaoVangWire.ClientGameId),
            ["aid"] = Int(DaoVangWire.Asset),
            ["acoMs"] = Int(autoTakeMs),
            ["al"] = Table(table),
            ["pS"] = new JsonObject { ["b"] = Int(settings.Stake), ["nBp"] = Int(settings.Mines) },
            ["tPI"] = Played(played),
            ["lss"] = Sessions(open, last),
            ["as"] = false,
        };
        if (online is { } count)
        {
            body["tP"] = Int(count);
        }

        if (first)
        {
            body["fg"] = true;
        }

        return Extension(body);
    }

    /// <summary>1501 for a rock of gold that leaves the session running (MSC:367-402).</summary>
    public static JsonArray Broken(DaoVangBrokenShown broken)
    {
        ArgumentNullException.ThrowIfNull(broken);
        var steps = new JsonArray();
        foreach (var held in broken.Steps)
        {
            steps.Add(new JsonObject { ["ma"] = Int(held) });
        }

        var body = new JsonObject
        {
            ["cmd"] = Int(DaoVangWire.Spin),
            ["gid"] = Int(DaoVangWire.ClientGameId),
            ["aid"] = Int(DaoVangWire.Asset),
            ["sPos"] = Cells(broken.Opened),
            ["cVa"] = Int(broken.Held),
            ["acoRm"] = Int(broken.AutoTakeLeftMs),
            ["al"] = steps,
        };
        if (broken.Online is { } online)
        {
            body["tP"] = Int(online);
        }

        return Extension(body);
    }

    /// <summary>1501 for the end of a session: a bomb, the money taken, or the clock (MSC:322-366).</summary>
    public static JsonArray Ended(DaoVangEndShown end)
    {
        ArgumentNullException.ThrowIfNull(end);
        var body = new JsonObject
        {
            ["cmd"] = Int(DaoVangWire.Spin),
            ["gid"] = Int(DaoVangWire.ClientGameId),
            ["aid"] = Int(DaoVangWire.Asset),
            ["sid"] = Int(end.Sid),
            ["iF"] = true,
            ["sPos"] = Cells(end.Opened),
            ["bPos"] = Cells(end.Mined),
            ["mX"] = Int(end.Paid),
            ["cVa"] = Int(end.Paid),
        };
        if (end.AutoTaken)
        {
            body["aco"] = true;
        }

        return Extension(body);
    }

    /// <summary>1501 refused: the client toasts <c>mgs</c> and goes back to its start (MSC:156-163).</summary>
    public static JsonArray SpinRefused(string message)
    {
        ArgumentException.ThrowIfNullOrEmpty(message);
        return Extension(new JsonObject { ["cmd"] = Int(DaoVangWire.Spin), ["mgs"] = message });
    }

    /// <summary>1504: sessions of other players that have just paid (MSC:167-169, PIU:26-35).</summary>
    public static JsonArray Playing(IReadOnlyList<DaoVangPlayed> played) =>
        Extension(new JsonObject { ["cmd"] = Int(DaoVangWire.UpdatePlaying), ["d"] = Played(played) });

    /// <summary>1304: how many are playing. The client takes it only under its own gid (MSC:170-172).</summary>
    public static JsonArray Online(long count) => Extension(new JsonObject
    {
        ["cmd"] = Int(DaoVangWire.PlayerOnline),
        ["gid"] = Int(DaoVangWire.ClientGameId),
        ["tP"] = Int(count),
    });

    /// <summary>The minigame socket's error toast (MSC:177-179).</summary>
    public static JsonArray Error(string message)
    {
        ArgumentException.ThrowIfNullOrEmpty(message);
        return Extension(new JsonObject { ["cmd"] = Int(DaoVangWire.Error), ["mgs"] = message });
    }

    /// <summary><c>al</c> of 1502: keyed by the bomb count written out as a string, as the client looks it up (DRP:57).</summary>
    private static JsonObject Table(IReadOnlyDictionary<int, IReadOnlyList<long>> table)
    {
        var rows = new JsonObject();
        foreach (var mines in table.Keys.Order())
        {
            var row = new JsonArray();
            foreach (var factor in table[mines])
            {
                // The client prints the number it is given and multiplies the stake by it: two decimals, as "1.02x".
                row.Add(JsonValue.Create(factor / 100m));
            }

            rows[mines.ToString(System.Globalization.CultureInfo.InvariantCulture)] = row;
        }

        return rows;
    }

    private static JsonArray Played(IReadOnlyList<DaoVangPlayed> played)
    {
        ArgumentNullException.ThrowIfNull(played);
        var rows = new JsonArray();
        foreach (var row in played)
        {
            rows.Add(new JsonObject
            {
                ["uid"] = Int(row.Uid),
                ["dn"] = row.Dn,
                ["b"] = Int(row.B),
                ["mX"] = Int(row.MX),
                // PIM:102 calls v.toFixed(2): a number, never a string.
                ["v"] = JsonValue.Create(row.FactorHundredths / 100m),
            });
        }

        return rows;
    }

    /// <summary><c>lss</c>: the newest session, or an empty array when the player has none (MSC:224).</summary>
    private static JsonArray Sessions(DaoVangOpenShown? open, DaoVangEndedShown? last)
    {
        var sessions = new JsonArray();
        if (open is { } running)
        {
            sessions.Add(new JsonObject
            {
                ["sid"] = Int(running.Sid),
                ["iF"] = false,
                ["b"] = Int(running.Stake),
                ["nBp"] = Int(running.Mines),
                ["sPos"] = Cells(running.Opened),
                ["nVa"] = Int(running.Gold),
                ["cVa"] = Int(running.Held),
                ["acoRm"] = Int(running.AutoTakeLeftMs),
            });
        }
        else if (last is { } ended)
        {
            var body = new JsonObject
            {
                ["sid"] = Int(ended.Sid),
                ["iF"] = true,
                ["b"] = Int(ended.Stake),
                ["nBp"] = Int(ended.Mines),
                ["sPos"] = new JsonArray(),
                ["nVa"] = Int(0),
                ["cVa"] = Int(0),
            };
            if (ended.AutoTaken)
            {
                body["aco"] = true;
                body["m"] = Int(ended.Paid);
            }

            sessions.Add(body);
        }

        return sessions;
    }

    private static JsonArray Cells(IReadOnlyList<int> cells)
    {
        ArgumentNullException.ThrowIfNull(cells);
        var array = new JsonArray();
        foreach (var cell in cells)
        {
            array.Add(Int(cell));
        }

        return array;
    }

    private static JsonArray Extension(JsonObject body) => new() { Int(ExtensionResponse), body };

    private static JsonValue Int(long value) => JsonValue.Create(value);
}
