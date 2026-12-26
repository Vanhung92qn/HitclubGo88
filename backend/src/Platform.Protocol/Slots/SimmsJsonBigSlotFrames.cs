using System.Text.Json.Nodes;

namespace Platform.Protocol.Slots;

/// <summary>
/// A big slot's spin as a generation-B client reads it (docs/cong/go88/HOP-DONG-SLOT-LON.md §3.3; T750/ThanTaiController.ts:416-436 of
/// Go88, Hitclub's the same): the lines it paid by id alone, and the screens the client shows told outright — <c>iJ</c> the pop's,
/// <c>bw</c> the big win's, <c>hFS</c> the free spins' — where Sunwin's client works them out itself.
/// </summary>
/// <param name="Paid"><c>mX</c>: the lines, the bonus round and the pool together.</param>
/// <param name="Lines">
/// The ids of the lines that paid, the pop's among them: the client draws each by its own table (T075/LinesBgController.ts:140-145).
/// </param>
/// <param name="FreeSpinsLeft">
/// <c>fss</c>, a number: the free spins left at the stake once it is spun, which the client takes as it is (ThanTaiController.ts:649).
/// </param>
/// <param name="FreeSpinsWon"><c>hFS</c>: it awarded free spins, whose screen the client plays first (ThanTaiController.ts:684-706).</param>
/// <param name="Bonus">The bonus round, its items as this client reads them (the one that ends the round <c>−1</c>); null for none.</param>
/// <param name="Gamble">What X2 may gamble (<c>lsp</c>); null when it may not.</param>
/// <param name="SpinId"><c>sid</c>; null for a trial, which writes no row.</param>
public sealed record SimmsJsonBigSlotSpin(
    long Paid,
    IReadOnlyList<short> Symbols,
    IReadOnlyList<int> Lines,
    int FreeSpinsLeft,
    bool Jackpot,
    bool BigWin,
    bool FreeSpinsWon,
    BigSlotBonusShown? Bonus,
    long? Gamble,
    long? SpinId)
{
    /// <summary>
    /// <c>b</c>, the line stake the spin was made at: told back for a client that keeps its own count of free spins per stake and picks the
    /// row by it (Tay Du Ky's AVGController.ts:407, which compares it to 100 and 1000 and takes the third row otherwise). Null for a client
    /// that reads no <c>b</c> in a spin (Than Tai's), whose frame then carries none.
    /// </summary>
    public long? Stake { get; init; }
}

/// <summary>
/// The big slots' frames on the generation-B wire (docs/cong/go88/HOP-DONG-SLOT-LON.md §3.3, §3.7), each spelled exactly as the client
/// reads it, no naming policy: <c>mX</c>, <c>iJ</c>, <c>hFS</c>, <c>hMG</c>, <c>MG</c>, <c>lss</c>, <c>fss</c> are case-exact. Only what
/// the client reads: it draws its lines from its own table and reads no <c>ls</c>, <c>Js</c> or <c>taxes</c> in 1300. 🔴 A spin's own
/// frame never carries the key <c>mgs</c>: the client reads its presence, whatever its value, as a refusal (ThanTaiController.ts:416).
/// Its 1304 is the mini slots' (<see cref="SlotFrames.Jackpots"/>); its refusals and X2's pick are <see cref="BigSlotFrames"/>. What one
/// client reads and another does not - <c>Js</c> in 1300, <c>b</c> in a spin - is told only where it is asked for.
/// </summary>
public static class SimmsJsonBigSlotFrames
{
    private const long ExtensionResponse = 5;

    /// <summary>The pop's sum (T075/SlotMessage.ts <c>WON_JACKPOT</c>); Sunwin's client has no such frame.</summary>
    public const long JackpotWon = 1310;

    /// <summary>
    /// 1310 (ThanTaiController.ts:447-448): <c>J</c>, the sum the pop's screen counts up to (:619). The client keeps it from one spin to the
    /// next and opens that screen once the reels of a spin with <c>iJ</c> stop (:729-741), so it is told BEFORE the pop's 1302, never after.
    /// </summary>
    public static JsonArray Popped(short gameId, long jackpot) =>
        Extension(new JsonObject { ["cmd"] = Int(JackpotWon), ["gid"] = Int(gameId), ["J"] = Int(jackpot) });

    /// <summary>
    /// 1309's answer (ThanTaiController.ts:441-446): X2's screen closes, its button goes off, the balance is drawn again. The client waits
    /// for it — its stop is locked until it comes (X2Controller.ts:127-162) — and reads nothing in it: no money is told here.
    /// </summary>
    public static JsonArray Stopped(short gameId) =>
        Extension(new JsonObject { ["cmd"] = Int(BigSlotWire.GambleStop), ["gid"] = Int(gameId) });

    /// <summary>
    /// 1300 (ThanTaiController.ts:389-410): <c>lss</c> the gamble that plays, reopened at once (<c>gs</c>), or none; <c>fss</c> one row
    /// a stake, every stake in order, for the client names the stake by the row's place (<c>betTexts[i]</c>, ThanTaiController.ts:391-398):
    /// a stake with none left says <c>fs: 0</c>.
    /// </summary>
    public static JsonArray Subscribed(short gameId, IReadOnlyList<BigSlotFreeSpinsShown> freeSpins, long? gambling, IReadOnlyList<SlotJackpotShown>? jackpots)
    {
        ArgumentNullException.ThrowIfNull(freeSpins);
        var lss = new JsonArray();
        if (gambling is { } credit)
        {
            lss.Add(new JsonObject { ["m"] = Int(credit), ["ex2"] = JsonValue.Create(true), ["gs"] = JsonValue.Create(true) });
        }

        var fss = new JsonArray();
        foreach (var free in freeSpins)
        {
            fss.Add(new JsonObject { ["b"] = Int(free.Stake), ["fs"] = Int(free.Left), ["ls"] = Ints(free.Lines) });
        }

        var body = new JsonObject
        {
            ["cmd"] = Int(SlotWire.Subscribe),
            ["gid"] = Int(gameId),
            ["lss"] = lss,
            ["fss"] = fss,
        };
        if (jackpots is not null)
        {
            // A client that draws its jackpots from 1300 as well as 1304, and reads three rows unchecked (Tay Du Ky).
            body["Js"] = SlotFrames.JackpotRows(jackpots);
        }

        return Extension(body);
    }

    /// <summary>
    /// 1302, or 1307 for a trial (ThanTaiController.ts:424-436, 648-670): <c>sbs</c> the grid, <c>wls</c> the lines by id, <c>mX</c>,
    /// <c>fss</c>, the three screens' flags, <c>hMG</c> with <c>MG</c> when it opened the bonus round, <c>lsp</c> when its win may be
    /// gambled, <c>sid</c> its row. A key the client tests with <c>in</c> (<c>MG</c>, <c>lsp</c>) is left out when there is nothing to tell.
    /// </summary>
    public static JsonArray Spun(long command, short gameId, SimmsJsonBigSlotSpin spin)
    {
        ArgumentNullException.ThrowIfNull(spin);
        var wls = new JsonArray();
        foreach (var line in spin.Lines)
        {
            wls.Add(new JsonObject { ["lid"] = Int(line) });
        }

        var body = new JsonObject
        {
            ["cmd"] = Int(command),
            ["gid"] = Int(gameId),
            ["sbs"] = Ints(spin.Symbols.Select(symbol => (int)symbol)),
            ["wls"] = wls,
            ["mX"] = Int(spin.Paid),
            ["fss"] = Int(spin.FreeSpinsLeft),
            ["iJ"] = JsonValue.Create(spin.Jackpot),
            ["bw"] = JsonValue.Create(spin.BigWin),
            ["hFS"] = JsonValue.Create(spin.FreeSpinsWon),
            ["hMG"] = JsonValue.Create(spin.Bonus is not null),
        };
        if (spin.Stake is { } stake)
        {
            body["b"] = Int(stake);
        }

        if (spin.Bonus is { } bonus)
        {
            var stg = new JsonArray();
            foreach (var (item, prize) in bonus.Table)
            {
                stg.Add(new JsonObject { ["id"] = Int(item), ["b2"] = Int(prize) });
            }

            body["MG"] = new JsonObject
            {
                ["rate"] = Int(bonus.Multiplier),
                ["m"] = Int(bonus.Won),
                ["items"] = Ints(bonus.Items.Select(item => (int)item)),
                ["stg"] = stg,
            };
        }

        if (spin.Gamble is { } win)
        {
            body["lsp"] = new JsonObject { ["ex2"] = JsonValue.Create(true), ["m"] = Int(win) };
        }

        if (spin.SpinId is { } id)
        {
            body["sid"] = Int(id);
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
