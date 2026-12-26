using System.Text.Json.Nodes;

namespace Platform.Protocol.Slots;

/// <summary>The mini slots' names on the wire: zone "MiniGame", plugin "slotMachinePlugin" (MiniPokerMessageHandler.ts:44).</summary>
public static class SlotWire
{
    public const string Zone = "MiniGame";
    public const string Plugin = "slotMachinePlugin";
    public const string LobbyPlugin = "lobbyPlugin";

    public const long Subscribe = 1300;
    public const long Spin = 1302;
    public const long Jackpots = 1304;

    /// <summary>MiniGameNodeController.ts:223-230: the lobby's icons ask for the jackpots after a minigame LogIn.</summary>
    public const long LobbySubscribe = 10001;

    /// <summary>
    /// The generation-B lobby leaves (WSMiniGamesHandle.ts:94-100): sent when the lobby scene ends (LobbyViewController.ts:1034) and before
    /// a minigame LogOut (WSMiniGamesHandle.ts:59-61). Its host stops telling Tài Xỉu's lobby icon (docs/cong/go88/HOP-DONG-TAI-XIU.md §3.9).
    /// </summary>
    public const long LobbyUnsubscribe = 10002;

    /// <summary>MiniGameNodeController.ts:853: the jackpots pushed to the lobby's icons.</summary>
    public const long LobbyJackpots = 10000;

    /// <summary>The one asset the client knows (MiniPokerGameView.ts:103).</summary>
    public const long Asset = 1;
}

/// <summary>A jackpot as the wire shows it: <c>{J, aid, b}</c>, and <c>gid</c> to the lobby.</summary>
public readonly record struct SlotJackpotShown(short GameId, long Stake, long Jackpot);

/// <summary>
/// A row of the lobby's 10000 that is no mini slot's (docs/cong/go88/THIET-KE-SOCKET-MINI.md §4 step 6): <c>{J, aid, b, gid}</c> as a
/// slot's row, and <c>lRs</c> when <paramref name="Results"/> is given — Tài Xỉu's dice totals, oldest first, that the lobby's icon draws
/// (LobbySoiCauManager.ts:49-60 and 102-118 of generation B). Equal when every field is, the totals compared one by one: a reading that
/// shows the same rows moves nothing.
/// </summary>
public readonly record struct LobbyJackpotShown(short GameId, long Stake, long Jackpot, IReadOnlyList<int>? Results = null)
{
    public bool Equals(LobbyJackpotShown other) =>
        GameId == other.GameId && Stake == other.Stake && Jackpot == other.Jackpot
        && (Results is null ? other.Results is null : other.Results is not null && Results.SequenceEqual(other.Results));

    public override int GetHashCode() => HashCode.Combine(GameId, Stake, Jackpot, Results?.Count);
}

/// <summary>A line paid as the wire tells it: <c>{lid, iJ}</c>.</summary>
public readonly record struct SlotLineShown(int Line, bool Jackpot);

/// <summary>
/// A jackpot the generation-B lobby reads by its tile and a key, not by gid (docs/cong/THIET-KE-C5-DOI-B.md §2.12): the C5 Baccarat BigWin
/// tile <c>lctp_baccarat_77778</c> reads <c>BCR_BIGWIN_JP_GRAND</c> (JackpotConfigManager.ts:158-161 of both generation-B clients). Told in
/// <see cref="SlotFrames.LobbyKeyedJackpots"/> alone. Its amount goes out inside a string, which the codec's integer rule never sees: a
/// sum the client cannot hold exactly (more than 2^53 − 1, CLAUDE.md §3.2 rule 13), or below 0, is refused here, where it is read.
/// </summary>
public readonly record struct LobbyKeyedJackpot(string TileId, string Key, long Jackpot)
{
    public long Jackpot { get; } = Jackpot is >= 0 and <= 9_007_199_254_740_991
        ? Jackpot
        : throw new ArgumentOutOfRangeException(nameof(Jackpot), Jackpot, "A sum on the wire is between 0 and 2^53 - 1.");
}

/// <summary>
/// The mini slots' frames, each spelled exactly as the client reads it; contract: docs/HOP-DONG-MINI-SLOT.md. Every name is
/// written out, no naming policy: <c>mX</c>, <c>iJ</c>, <c>Js</c> are case-exact. 🔴 Every frame of 1300–1399 names its gid: the
/// client routes on nothing else (MiniGameNodeController.ts:898-903).
/// </summary>
public static class SlotFrames
{
    private const long ExtensionResponse = 5;

    /// <summary>
    /// 1300 (MiniPokerMessageHandler.ts:69-77): every stake's jackpot, for the client reads Js[0], Js[1] and Js[2 or 3] unchecked.
    /// <paramref name="lines"/> for a version that takes its lines from the server (Dragon Ball's <c>ls</c>,
    /// DragonBallGameView.ts:293-300), null for one that does not.
    /// </summary>
    public static JsonArray Subscribed(short gameId, IReadOnlyList<SlotJackpotShown> jackpots, IReadOnlyList<IReadOnlyList<int>>? lines)
    {
        ArgumentNullException.ThrowIfNull(jackpots);
        var body = new JsonObject
        {
            ["cmd"] = Subscribe(),
            ["gid"] = Int(gameId),
            ["Js"] = Js(jackpots, withGame: false),
        };
        if (lines is not null)
        {
            var ls = new JsonArray();
            for (var id = 0; id < lines.Count; id++)
            {
                var poss = new JsonArray();
                foreach (var row in lines[id])
                {
                    poss.Add(Int(row));
                }

                ls.Add(new JsonObject { ["lid"] = Int(id), ["poss"] = poss });
            }

            body["ls"] = ls;
        }

        return Extension(body);
    }

    /// <summary>1304 (MiniPokerMessageHandler.ts:62-68): every stake's jackpot, as 1300.</summary>
    public static JsonArray Jackpots(short gameId, IReadOnlyList<SlotJackpotShown> jackpots)
    {
        ArgumentNullException.ThrowIfNull(jackpots);
        return Extension(new JsonObject { ["cmd"] = Int(SlotWire.Jackpots), ["gid"] = Int(gameId), ["Js"] = Js(jackpots, withGame: false) });
    }

    /// <summary>
    /// 10000 (MiniGameNodeController.ts:853-878; TopJackpotPopup.ts:93-125): the lobby's icons, each row naming its gid — the mini slots'
    /// rows, then <paramref name="others"/> (none on Sunwin's wire, whose frame is the slots' alone).
    /// </summary>
    public static JsonArray LobbyJackpots(IReadOnlyList<SlotJackpotShown> jackpots, IReadOnlyList<LobbyJackpotShown> others)
    {
        ArgumentNullException.ThrowIfNull(jackpots);
        ArgumentNullException.ThrowIfNull(others);
        var js = Js(jackpots, withGame: true);
        foreach (var other in others)
        {
            var row = new JsonObject { ["J"] = Int(other.Jackpot), ["aid"] = Int(SlotWire.Asset), ["b"] = Int(other.Stake), ["gid"] = Int(other.GameId) };
            if (other.Results is { } results)
            {
                row["lRs"] = new JsonArray([.. results.Select(total => (JsonNode)Int(total))]);
            }

            js.Add(row);
        }

        return Extension(new JsonObject { ["cmd"] = Int(SlotWire.LobbyJackpots), ["Js"] = js });
    }

    /// <summary>
    /// 10000 of the keyed jackpots (generation B; docs/cong/THIET-KE-C5-DOI-B.md §2.12): <c>Js</c> empty, so the client hands <c>JsKt</c> to
    /// its lobby (WSMiniGamesHandle.ts:151) — a STRING it parses itself, <c>{tile: {key: amount}}</c>: LobbyViewController.updateSlotJackpot
    /// drops the first backslash, then JSON.parse (Go88 :1155-1172, Hitclub :1149-1166). A frame of its own: beside rows in <c>Js</c> the
    /// client never reads <c>JsKt</c>.
    /// </summary>
    public static JsonArray LobbyKeyedJackpots(IReadOnlyList<LobbyKeyedJackpot> jackpots)
    {
        ArgumentNullException.ThrowIfNull(jackpots);
        var tiles = new JsonObject();
        foreach (var jackpot in jackpots)
        {
            if (tiles[jackpot.TileId] is not JsonObject keys)
            {
                keys = new JsonObject();
                tiles[jackpot.TileId] = keys;
            }

            keys[jackpot.Key] = Int(jackpot.Jackpot);
        }

        return Extension(new JsonObject { ["cmd"] = Int(SlotWire.LobbyJackpots), ["Js"] = new JsonArray(), ["JsKt"] = tiles.ToJsonString() });
    }

    /// <summary>1302 of a version without lines (MiniPokerMessageHandler.ts:57-61): <c>iJ</c> at the top. No <c>mgs</c>.</summary>
    /// <param name="spinId">
    /// The spin's id as its row holds it, for a client that shows it (<c>sid</c>, "#" + sid: HOP-DONG-MINI-SLOT.md §3.1 in docs/cong/go88);
    /// null for one that reads none.
    /// </param>
    public static JsonArray HandSpun(short gameId, long paid, IReadOnlyList<short> symbols, bool jackpot, long? spinId = null) =>
        WithSpinId(
            new JsonObject
            {
                ["cmd"] = Int(SlotWire.Spin),
                ["gid"] = Int(gameId),
                ["aid"] = Int(SlotWire.Asset),
                ["mX"] = Int(paid),
                ["sbs"] = Symbols(symbols),
                ["iJ"] = Int(jackpot ? 1 : 0),
            },
            spinId);

    /// <summary>1302 of a version with lines (KimCuongMessageHandler.ts:57-61; DragonBallMessageHandler.ts:56-62): <c>iJ</c> on the line. No <c>mgs</c>.</summary>
    /// <param name="spinId">
    /// The spin's id as its row holds it, for a client that requires it (<c>sid</c>: without it the generation-B Kim Cương throws before
    /// its reels stop, HOP-DONG-MINI-SLOT.md §3.2 in docs/cong/go88); null for one that reads none.
    /// </param>
    public static JsonArray LinesSpun(short gameId, long paid, IReadOnlyList<short> symbols, IEnumerable<SlotLineShown> lines, long? spinId = null)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var wls = new JsonArray();
        foreach (var line in lines)
        {
            wls.Add(new JsonObject { ["lid"] = Int(line.Line), ["iJ"] = Int(line.Jackpot ? 1 : 0) });
        }

        return WithSpinId(
            new JsonObject
            {
                ["cmd"] = Int(SlotWire.Spin),
                ["gid"] = Int(gameId),
                ["aid"] = Int(SlotWire.Asset),
                ["mX"] = Int(paid),
                ["sbs"] = Symbols(symbols),
                ["wls"] = wls,
            },
            spinId);
    }

    /// <summary>1302 refused (MiniPokerMessageHandler.ts:53-55): a toast, and the machine stops. The spelling is the client's: <c>mgs</c>.</summary>
    public static JsonArray SpinRefused(long gameId, string message)
    {
        ArgumentException.ThrowIfNullOrEmpty(message);
        return Extension(new JsonObject { ["cmd"] = Int(SlotWire.Spin), ["gid"] = Int(gameId), ["mgs"] = message });
    }

    private static JsonValue Subscribe() => Int(SlotWire.Subscribe);

    private static JsonArray WithSpinId(JsonObject body, long? spinId)
    {
        if (spinId is { } id)
        {
            body["sid"] = Int(id);
        }

        return Extension(body);
    }

    /// <summary>The <c>Js</c> rows of a game's own frame, <c>{J, aid, b}</c>: what a big slot's 1300 carries where its client reads them there.</summary>
    internal static JsonArray JackpotRows(IReadOnlyList<SlotJackpotShown> jackpots)
    {
        ArgumentNullException.ThrowIfNull(jackpots);
        return Js(jackpots, withGame: false);
    }

    private static JsonArray Js(IReadOnlyList<SlotJackpotShown> jackpots, bool withGame)
    {
        var js = new JsonArray();
        foreach (var jackpot in jackpots)
        {
            var row = new JsonObject { ["J"] = Int(jackpot.Jackpot), ["aid"] = Int(SlotWire.Asset), ["b"] = Int(jackpot.Stake) };
            if (withGame)
            {
                row["gid"] = Int(jackpot.GameId);
            }

            js.Add(row);
        }

        return js;
    }

    private static JsonArray Symbols(IReadOnlyList<short> symbols)
    {
        ArgumentNullException.ThrowIfNull(symbols);
        var sbs = new JsonArray();
        foreach (var symbol in symbols)
        {
            sbs.Add(Int(symbol));
        }

        return sbs;
    }

    private static JsonArray Extension(JsonObject body) => new(JsonValue.Create(ExtensionResponse), body);

    private static JsonValue Int(long value) => JsonValue.Create(value);
}
