using System.Text.Json.Nodes;

namespace Platform.Protocol.Slots;

/// <summary>What only the big slots send and are sent (docs/HOP-DONG-SLOT-LON.md §2): X2's picks and stop, and the trial spin.</summary>
public static class BigSlotWire
{
    /// <summary>X2: one card picked (ASX2View.ts:110-119), answered with <c>iid</c> and <c>crd</c>.</summary>
    public const long Gamble = 1306;

    /// <summary>A spin of the trial stake (ASFullScreenGameView.ts:584): answered as a spin, under this number.</summary>
    public const long Trial = 1307;

    /// <summary>X2: stop and take the credit (ASX2View.ts:213-223). The client reads no answer.</summary>
    public const long GambleStop = 1309;

    /// <summary>
    /// The client's X2 tax (ASX2View.ts:77), as 1300's <c>taxes</c> tells it: a figure the client shows, 2 − tax being what its
    /// screen promises. Money is never reckoned with it: the server keeps 198/100 of a credit, in whole coins (Games.Slots.Gamble).
    /// </summary>
    public const double Tax = 0.02;
}

/// <summary>A line paid as a big slot's 1302 tells it: <c>{lid, iJ, crd}</c>, <c>crd</c> the line's money (the pool's, on the pop line).</summary>
public readonly record struct BigSlotLineShown(int Line, bool Jackpot, long Credit);

/// <summary>A stake's free spins as 1300 tells them: <c>{aid, b, fs, ls}</c>.</summary>
public sealed record BigSlotFreeSpinsShown(long Stake, int Left, IReadOnlyList<int> Lines);

/// <summary>A bonus round as the client lays it out: <c>MG {rate, items, stg:[{id, b2}], m}</c>.</summary>
/// <param name="Table">Every item and what it holds: the client looks each of <paramref name="Items"/> up here.</param>
public sealed record BigSlotBonusShown(int Multiplier, IReadOnlyList<short> Items, IReadOnlyList<(short Item, int Prize)> Table, long Won);

/// <summary>
/// The big slots' frames, each spelled exactly as the client reads it (docs/HOP-DONG-SLOT-LON.md §3–§8). Every name is written
/// out, no naming policy: <c>mX</c>, <c>iJ</c>, <c>Js</c>, <c>hMG</c>, <c>MG</c> are case-exact. 🔴 Every frame names its gid, and so does
/// every row of <c>Js</c>: the big slots keep only the rows naming their own (ASFullScreenGameView.ts:631).
/// </summary>
public static class BigSlotFrames
{
    private const long ExtensionResponse = 5;

    /// <summary>
    /// 1300 (ASFullScreenGameView.ts:758-791): the lines, five rows each; every stake's jackpot; the free spins left, an array
    /// even when empty, for the client counts it unchecked (:764). A version with X2 adds <c>lss</c> - the gamble that plays,
    /// reopened at once (<c>gs</c>), or none - and the <c>taxes</c> the client then reads unchecked (:781-789).
    /// </summary>
    public static JsonArray Subscribed(
        short gameId,
        IReadOnlyList<SlotJackpotShown> jackpots,
        IReadOnlyList<IReadOnlyList<int>> lines,
        IReadOnlyList<BigSlotFreeSpinsShown> freeSpins,
        bool gambles,
        long? gambling)
    {
        ArgumentNullException.ThrowIfNull(jackpots);
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(freeSpins);
        var ls = new JsonArray();
        for (var id = 0; id < lines.Count; id++)
        {
            ls.Add(new JsonObject { ["lid"] = Int(id), ["poss"] = Ints(lines[id]) });
        }

        var fss = new JsonArray();
        foreach (var free in freeSpins)
        {
            fss.Add(new JsonObject { ["aid"] = Int(SlotWire.Asset), ["b"] = Int(free.Stake), ["fs"] = Int(free.Left), ["ls"] = Ints(free.Lines) });
        }

        var body = new JsonObject
        {
            ["cmd"] = Int(SlotWire.Subscribe),
            ["gid"] = Int(gameId),
            ["ls"] = ls,
            ["Js"] = Js(jackpots),
            ["fss"] = fss,
        };
        if (gambles)
        {
            var lss = new JsonArray();
            if (gambling is { } credit)
            {
                lss.Add(new JsonObject { ["ex2"] = JsonValue.Create(true), ["m"] = Int(credit), ["gs"] = JsonValue.Create(true) });
            }

            body["lss"] = lss;
            body["taxes"] = new JsonArray(new JsonObject { ["aid"] = Int(SlotWire.Asset), ["tax"] = JsonValue.Create(BigSlotWire.Tax) });
        }

        return Extension(body);
    }

    /// <summary>1304 (ASFullScreenGameView.ts:755-757, :624-672): every stake's jackpot, each row naming its gid.</summary>
    public static JsonArray Jackpots(short gameId, IReadOnlyList<SlotJackpotShown> jackpots)
    {
        ArgumentNullException.ThrowIfNull(jackpots);
        return Extension(new JsonObject { ["cmd"] = Int(SlotWire.Jackpots), ["gid"] = Int(gameId), ["Js"] = Js(jackpots) });
    }

    /// <summary>
    /// 1302, or 1307 for a trial (ASFullScreenGameView.ts:737-754): <c>mX</c> the whole of what the spin paid; <c>wls</c> with each
    /// line's <c>crd</c>; <c>fss</c> the free spins left at its stake; <c>hMG</c> and <c>MG</c> when it opened the bonus round;
    /// <c>lsp</c> when its win may be gambled. No <c>mgs</c>.
    /// </summary>
    public static JsonArray Spun(
        long command,
        short gameId,
        long paid,
        IReadOnlyList<short> symbols,
        IEnumerable<BigSlotLineShown> lines,
        int freeSpinsLeft,
        BigSlotBonusShown? bonus,
        long? gamble)
    {
        ArgumentNullException.ThrowIfNull(symbols);
        ArgumentNullException.ThrowIfNull(lines);
        var wls = new JsonArray();
        foreach (var line in lines)
        {
            wls.Add(new JsonObject { ["lid"] = Int(line.Line), ["iJ"] = Int(line.Jackpot ? 1 : 0), ["crd"] = Int(line.Credit) });
        }

        var body = new JsonObject
        {
            ["cmd"] = Int(command),
            ["gid"] = Int(gameId),
            ["aid"] = Int(SlotWire.Asset),
            ["mX"] = Int(paid),
            ["sbs"] = Ints(symbols.Select(symbol => (int)symbol)),
            ["wls"] = wls,
            ["fss"] = Int(freeSpinsLeft),
        };
        if (bonus is not null)
        {
            var stg = new JsonArray();
            foreach (var (item, prize) in bonus.Table)
            {
                // A number: the client calls b2.toFixed(2) (ASBonusView.ts:192). Whole, so no fraction is ever on the wire.
                stg.Add(new JsonObject { ["id"] = Int(item), ["b2"] = Int(prize) });
            }

            body["hMG"] = Int(1);
            body["MG"] = new JsonObject
            {
                ["rate"] = Int(bonus.Multiplier),
                ["items"] = Ints(bonus.Items.Select(item => (int)item)),
                ["stg"] = stg,
                ["m"] = Int(bonus.Won),
            };
        }

        if (gamble is { } win)
        {
            body["lsp"] = new JsonObject { ["ex2"] = JsonValue.Create(true), ["m"] = Int(win), ["gs"] = JsonValue.Create(false) };
        }

        return Extension(body);
    }

    /// <summary>1306 (ASX2View.ts:128-145): <c>iid</c> 0 a win, then <c>crd</c> the credit it leaves; 1 a loss.</summary>
    public static JsonArray Picked(short gameId, bool won, long credit) =>
        Extension(new JsonObject { ["cmd"] = Int(BigSlotWire.Gamble), ["gid"] = Int(gameId), ["iid"] = Int(won ? 0 : 1), ["crd"] = Int(credit) });

    /// <summary>A refused spin, trial or pick: a toast for a spin (ASFullScreenGameView.ts:738-742); for a pick, the X2 window closes.</summary>
    public static JsonArray Refused(long command, long gameId, string message)
    {
        ArgumentException.ThrowIfNullOrEmpty(message);
        return Extension(new JsonObject { ["cmd"] = Int(command), ["gid"] = Int(gameId), ["mgs"] = message });
    }

    private static JsonArray Js(IReadOnlyList<SlotJackpotShown> jackpots)
    {
        var js = new JsonArray();
        foreach (var jackpot in jackpots)
        {
            js.Add(new JsonObject { ["gid"] = Int(jackpot.GameId), ["J"] = Int(jackpot.Jackpot), ["aid"] = Int(SlotWire.Asset), ["b"] = Int(jackpot.Stake) });
        }

        return js;
    }

    private static JsonArray Ints(IEnumerable<int> values)
    {
        var array = new JsonArray();
        foreach (var value in values)
        {
            array.Add(Int(value));
        }

        return array;
    }

    private static JsonArray Extension(JsonObject body) => new(JsonValue.Create(ExtensionResponse), body);

    private static JsonValue Int(long value) => JsonValue.Create(value);
}
