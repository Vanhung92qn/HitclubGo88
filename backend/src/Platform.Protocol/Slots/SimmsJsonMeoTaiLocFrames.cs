using System.Text.Json.Nodes;

namespace Platform.Protocol.Slots;

/// <summary>
/// One symbol that paid on one tier of a tumble, as the client reads it: <c>{sbId, crd, sbC}</c> (T677/RollerCandy.ts:53-66 of
/// Hitclub, T676 of Go88 — the two files are the same line for line).
/// </summary>
/// <param name="Symbol"><c>sbId</c>: every cell showing it is cleared together, except the Scatter and the Jackpot, which only light.</param>
/// <param name="Count"><c>sbC</c>: how many cells showed it, printed in the bubble.</param>
/// <param name="Amount"><c>crd</c>: what it paid, the free spin's multiplier already in it (the client divides by <c>MG.rate</c> to print it).</param>
public readonly record struct MeoTaiLocWinShown(short Symbol, int Count, long Amount);

/// <summary>
/// A tumble as Mèo Tài Lộc's client reads it (docs/cong/go88/HOP-DONG-SLOT-LON.md §6.3, §6.4; SlotCandyController.ts:578-588).
/// </summary>
/// <param name="Grids">
/// <c>rssbs</c>: the whole first grid, then one refill a tier — the cells that fell into each column packed from its index 0, the rest
/// −1. There is always one more grid than there are tiers (ColumnCandy.ts:95-114).
/// </param>
/// <param name="Tiers">
/// <c>rwls</c>: what each tier paid. 🔴 No tier may total zero: the client pushes to <c>moneyItemWin</c> only for a tier with money and
/// to <c>idsItemWin</c> for every tier (RollerCandy.ts:53-66), so a tier of nothing shifts every money bubble after it.
/// </param>
/// <param name="Paid"><c>mX</c>: every tier, the Scatters and the pool together, the multiplier already in it.</param>
/// <param name="FreeSpinsLeft"><c>fss</c>, a NUMBER here where 1300's is an array (SlotCandyController.ts:585).</param>
/// <param name="Jackpot"><c>iJ</c>: the pop's screen, which counts up to <c>mX</c>; this client has no frame of its own for a pop.</param>
/// <param name="BigWin"><c>bw</c>: the big win screen; the client passes it over while <c>hFS</c> is set.</param>
/// <param name="FreeSpinsWon"><c>hFS</c>: it collected Scatters enough to award free spins, whose screen the client plays first.</param>
/// <param name="Multiplier">
/// <c>MG.rate</c> with <c>hMG</c>: what a free spin multiplied the pay by. 1 for a paid spin, which tells neither
/// (<c>hMG</c> with <c>rate</c> 0 would have the client divide by zero, SlotCandyController.ts:383, 707).
/// </param>
public sealed record SimmsJsonMeoTaiLocSpin(
    IReadOnlyList<IReadOnlyList<short>> Grids,
    IReadOnlyList<IReadOnlyList<MeoTaiLocWinShown>> Tiers,
    long Paid,
    int FreeSpinsLeft,
    bool Jackpot,
    bool BigWin,
    bool FreeSpinsWon,
    int Multiplier);

/// <summary>
/// Mèo Tài Lộc's frames on the generation-B wire (docs/cong/go88/HOP-DONG-SLOT-LON.md §6.3), each spelled exactly as the client reads
/// it, no naming policy: <c>Js</c>, <c>fss</c>, <c>rssbs</c>, <c>rwls</c>, <c>sbId</c>, <c>sbC</c>, <c>crd</c>, <c>mX</c>, <c>iJ</c>,
/// <c>bw</c>, <c>hFS</c>, <c>hMG</c>, <c>MG</c> are case-exact. Only what the client reads: it reads no <c>ls</c>, no <c>lss</c>, no
/// <c>sid</c> and no <c>sbs</c> anywhere, and its 1302 has no X2. 🔴 A spin's own frame never carries the key <c>mgs</c>: a non-empty
/// <c>mgs</c> is a refusal (SlotCandyController.ts:569) — and 🔴 1300 must carry <c>Js</c>, not empty: the client reads
/// <c>Js[indexBet].J</c> the moment it arrives (:558, :666-671). Its 1304 is the mini slots' (<see cref="SlotFrames.Jackpots"/>); its
/// refusals are <see cref="SlotFrames.SpinRefused"/>.
/// </summary>
public static class SimmsJsonMeoTaiLocFrames
{
    private const long ExtensionResponse = 5;

    /// <summary>The cell a refill does not fill: the client draws nothing there (ColumnCandy.ts:146-150).</summary>
    public const short Empty = -1;

    /// <summary>
    /// 1300 (SlotCandyController.ts:409-563): <c>Js</c> one row a stake, IN THE ORDER OF THE STAKE BUTTONS, for the client reads the
    /// stake by the row's place (:960-981, :1114-1130); <c>fss</c> one row a stake, <c>{b, fs}</c> — the client looks for the row with
    /// <c>fs &gt; 0</c> and picks that stake's button (:504-522), so a stake with none left says <c>fs: 0</c>.
    /// </summary>
    public static JsonArray Subscribed(short gameId, IReadOnlyList<SlotJackpotShown> jackpots, IReadOnlyList<BigSlotFreeSpinsShown> freeSpins)
    {
        ArgumentNullException.ThrowIfNull(jackpots);
        ArgumentNullException.ThrowIfNull(freeSpins);
        if (jackpots.Count == 0)
        {
            throw new ArgumentException("1300 of this game must carry a jackpot for every stake: its client reads Js the moment it arrives.", nameof(jackpots));
        }

        var js = new JsonArray();
        foreach (var jackpot in jackpots)
        {
            js.Add(new JsonObject { ["J"] = Int(jackpot.Jackpot), ["aid"] = Int(SlotWire.Asset), ["b"] = Int(jackpot.Stake) });
        }

        var fss = new JsonArray();
        foreach (var free in freeSpins)
        {
            fss.Add(new JsonObject { ["b"] = Int(free.Stake), ["fs"] = Int(free.Left) });
        }

        return Extension(new JsonObject
        {
            ["cmd"] = Int(SlotWire.Subscribe),
            ["gid"] = Int(gameId),
            ["Js"] = js,
            ["fss"] = fss,
        });
    }

    /// <summary>
    /// 1302, or 1307 for a trial — the client reads the two on one branch (SlotCandyController.ts:567-588). <c>MG</c> is left out
    /// unless the spin was paid at a multiplier, for the client tests it with <c>!== null &amp;&amp; !== undefined</c>.
    /// </summary>
    public static JsonArray Spun(long command, short gameId, SimmsJsonMeoTaiLocSpin spin)
    {
        ArgumentNullException.ThrowIfNull(spin);
        if (spin.Grids.Count != spin.Tiers.Count + 1)
        {
            throw new ArgumentException(
                $"A tumble of {spin.Tiers.Count} tiers is drawn from {spin.Tiers.Count + 1} grids, not {spin.Grids.Count}: the client falls from rssbs[k+1] for every tier of rwls.",
                nameof(spin));
        }

        var rssbs = new JsonArray();
        foreach (var grid in spin.Grids)
        {
            rssbs.Add(Ints(grid.Select(cell => (int)cell)));
        }

        var rwls = new JsonArray();
        foreach (var tier in spin.Tiers)
        {
            long total = 0;
            var wins = new JsonArray();
            foreach (var win in tier)
            {
                wins.Add(new JsonObject { ["sbId"] = Int(win.Symbol), ["crd"] = Int(win.Amount), ["sbC"] = Int(win.Count) });
                total = checked(total + win.Amount);
            }

            if (total == 0)
            {
                throw new ArgumentException(
                    "A tier of rwls that pays nothing shifts every money bubble after it (RollerCandy.ts:53-66): the Scatters and the pool ride a tier that pays.",
                    nameof(spin));
            }

            rwls.Add(wins);
        }

        var body = new JsonObject
        {
            ["cmd"] = Int(command),
            ["gid"] = Int(gameId),
            ["rssbs"] = rssbs,
            ["rwls"] = rwls,
            ["mX"] = Int(spin.Paid),
            ["fss"] = Int(spin.FreeSpinsLeft),
            ["iJ"] = JsonValue.Create(spin.Jackpot),
            ["bw"] = JsonValue.Create(spin.BigWin),
            ["hFS"] = JsonValue.Create(spin.FreeSpinsWon),
            ["hMG"] = JsonValue.Create(spin.Multiplier > 1),
        };
        if (spin.Multiplier > 1)
        {
            body["MG"] = new JsonObject { ["rate"] = Int(spin.Multiplier) };
        }

        return Extension(body);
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
