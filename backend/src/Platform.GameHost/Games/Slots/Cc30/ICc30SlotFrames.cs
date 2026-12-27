using System.Globalization;
using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Platform.Infrastructure.Games.Slots.Cc30;

namespace Platform.GameHost.Games.Slots.Cc30;

/// <summary>
/// One version's frames (docs/HOP-DONG-SLOT-CC30.md §3–§11): what its client reads of a step, of a resumed session and of its join.
/// A frame is built from what the store keeps of a step alone (<see cref="Cc30SlotPlayed"/>, its <see cref="Cc30SlotPlayed.Shown"/>),
/// so the frame of a command sent again, or of a glt, is the frame the command got the first time.
/// </summary>
internal interface ICc30SlotFrames
{
    /// <summary>
    /// How the version's client is written to (<see cref="Cc30SlotDialect"/>): the short spellings of the names every version
    /// shares, or the long ones, and whether a step is nested. The one place either is chosen; nothing else in the family branches
    /// on it.
    /// </summary>
    Cc30SlotDialect Dialect => Cc30SlotDialect.Short;

    /// <summary>
    /// What every key of the version's jackpots begins with (its client's JP_PREFIX_EVENT, which the client strips off before it
    /// reads the rest: Jackpot.js:63, 77-78; Jackpot.ts:117-120): the service and an underscore for most, a name of its own for the
    /// Witcher ("TWITCHER_JP_").
    /// </summary>
    string PoolPrefix { get; }

    /// <summary>
    /// A pool's key as this version's client reads it. The family keeps a pool at every bet level and names the level in the key
    /// (<see cref="Cc30SlotFrame.PoolKey"/>); a version whose client reads ONE key a tier — the Witcher, whose Jackpot9985.renderJackpot
    /// takes <c>jackpotData[JP_NAMES[0]]</c>, the bare name (T553/Jackpot9985.js:20-31) — leaves the level out and has one pool
    /// (<see cref="ICc30Slot.PoolBet"/>). Every key of a version goes out through here: the join, the channel's jud, and the trial.
    /// </summary>
    string PoolKeyOf(int betLevel, JackpotTier tier) => Cc30SlotFrame.PoolKey(PoolPrefix, betLevel, tier);

    /// <summary>
    /// The join's <c>exD</c>: the bets the client offers (<c>mb</c>, <c>eb</c>) and whatever else the version's join tells — what the
    /// player carries of each level, for a version that carries something (Ông Đồ's ribbons, <c>ed</c>).
    /// </summary>
    JsonObject Extend(Cc30SlotCarries carries);

    /// <summary>A step as <c>state-updated</c> carries it, and as a glt's <c>state-pushed</c> does with its <c>cIdt</c>.</summary>
    JsonObject Step(Cc30SlotPlayed played, string userId);

    /// <summary>An open session as the join's <c>&lt;userId&gt;</c> carries it: the client resumes it (GSS:877).</summary>
    JsonObject Resume(Cc30OpenSession open, string userId);

    /// <summary>
    /// The steps of a session as its history's detail lists them (<c>data.scroll</c> of getHistoryUserSpinSummary and …Details,
    /// docs/HOP-DONG-SLOT-CC30.md §13): one entry a step, "index:mode:…", the index the one …Details is asked with.
    /// </summary>
    JsonArray HistoryScroll(Cc30SessionRecord session);

    /// <summary>A session as its history's detail opens it (getHistoryUserSpinSummary's item).</summary>
    JsonObject HistorySummary(Cc30SessionRecord session);

    /// <summary>A step of a session as its history's detail shows it (getHistoryUserSpinDetails' item); null for an index the detail shows no step at.</summary>
    JsonObject? HistoryStep(Cc30SessionRecord session, int index, string userId);

    /// <summary>A session's <c>metaData</c> on its row of getHistoryUserSpins; null for none (every version but Santa: its row's bet is the bet).</summary>
    JsonObject? HistoryRowMetaData(Cc30SessionLine line) => null;

    /// <summary>
    /// The answer to a gamble request that stakes nothing — the player taking their win instead of gambling it
    /// (<c>gg</c>/<c>ggt</c> with a <c>totalBet</c> of 0). No money moves and nothing is written, so there is no step to build a
    /// frame from: the version writes one itself, out of the command and what the player keeps. Null for a version with no
    /// gamble (<see cref="Games.Slots.Cc30.ICc30SlotGamble"/>), whose seat never asks.
    /// </summary>
    /// <param name="publicId">The id the frame carries: the command's own, taken once and kept for every attempt of it.</param>
    /// <param name="won">What the player keeps: what their newest session paid.</param>
    JsonObject? Collected(Guid publicId, long won, string commandId) => null;

    /// <summary>
    /// The version's lines, as a row of getHistoryUserSpins tells them (<c>bettingLines</c>): read where the version pays fixed lines (its
    /// config's PAY_LINE_ALLWAYS false: cc-common r006/SlotBetCellHistory.ts:73; the slotlib cell r110/BetCellHistoryModule.ts:113-115);
    /// null for a version paying ways, whose cell shows its own text instead.
    /// 🔴 A node, not a number, because the two readings of this one field want different SPELLINGS of the same count. The slotlib cell
    /// takes either (<c>Number(e) &gt; 0 ? "" + Number(e)</c>, T307/BetCellHistoryModule.ts:92-97), but the older cc-common cell counts the
    /// commas of a LIST (<c>t.bettingLines.match(/,/g)</c>, T244/BetCellHistory.js:59), so a version whose own cell calls that base before
    /// writing its own label — Linh Châu Ất Tỵ's does — throws on a JSON number and needs the count as text. Every other version sends a
    /// number, as it always has.
    /// </summary>
    JsonNode? BettingLines => null;
}

/// <summary>What every version's frames write alike.</summary>
internal static class Cc30SlotFrame
{
    /// <summary>
    /// The bet levels as <c>mb</c> carries them: "key;value" joined by commas; the client keys each by its first character (DIR:404-416),
    /// so the tenth is "a;…" and the eleventh "b;…" (<see cref="BetLadder.KeyOf"/>) — "10;…" would be read as a second level 1.
    /// </summary>
    public static string Ladder(IReadOnlyList<long> values) =>
        string.Join(',', values.Select((value, at) => string.Create(CultureInfo.InvariantCulture, $"{BetLadder.KeyOf(at + 1)};{value}")));

    /// <summary>
    /// A pool's key in the client's jackpots (Jackpot.ts:117-120): the version's prefix, the bet key ("a" for the tenth level, "b" for the eleventh) and the
    /// tier. The family's own shape; a version whose client reads one key a tier asks through <see cref="ICc30SlotFrames.PoolKeyOf"/>.
    /// </summary>
    public static string PoolKey(string prefix, int betLevel, JackpotTier tier) =>
        string.Create(CultureInfo.InvariantCulture, $"{prefix}{BetLadder.KeyOf(betLevel)}_{JackpotTiers.Name(tier)}");

    /// <summary>An amount as a pay line or a step's pool carries it in text: whole coins written plainly, a pay line's with two decimals.</summary>
    public static string Amount(long amount) => amount.ToString(CultureInfo.InvariantCulture);

    public static string Decimals(long amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>
    /// An amount with FOUR decimals, as a pay line of a slotlib client carries it ("1;3;15000.0000;Q;3.0": every <c>pl</c> entry of the
    /// recorded frames of Nhịp Điệu Sân Cỏ, ktek_slotv3_9710/_frompack/9710-Tutorials-VND.json). The client reads it with
    /// <c>Number()</c> (SlotUtils.convertPayLine, slotlib.js:8980-8996), so the places are the recording's shape, not its arithmetic.
    /// </summary>
    public static string Decimals4(long amount) => amount.ToString("0.0000", CultureInfo.InvariantCulture);

    /// <summary>
    /// A boolean as a frame of a client with USE_SHORT_PARAM carries it: the text "T" or "F", which the client's key mapping turns into a
    /// real boolean (slotlib's <c>pt</c> marks <c>isF</c> and <c>isT</c> Boolean). A client without it is sent a real JSON boolean.
    /// </summary>
    public static string Flag(bool value) => value ? "T" : "F";

    /// <summary>
    /// The head every frame of a client with USE_SHORT_PARAM carries, in the order the recorded frames of such a client have it: the play
    /// session, the service, the command (none on a resume), the step's number, the bet, and the two flags. <c>isT</c> is written here and
    /// nowhere else, because trial play adds its own <c>isTrialMode</c> AFTER it and the later of the two stands
    /// (<see cref="Platform.GameHost.Games.Slots.Cc30.Cc30SlotTrial"/>). A version adds its state, its grid and its winnings to this.
    /// </summary>
    public static JsonObject ShortHead(string serviceId, Guid publicId, int version, string? commandId, string betId, bool finished)
    {
        var frame = new JsonObject
        {
            ["id"] = publicId.ToString("D"),
            ["sId"] = serviceId,
        };
        if (commandId is not null)
        {
            frame["cId"] = commandId;
        }

        frame["v"] = version;
        frame["bId"] = betId;
        frame["isF"] = Flag(finished);
        frame["isT"] = Flag(false);
        return frame;
    }
}

/// <summary>
/// The two spellings of the names every cc30 slot shares, and the two shapes of a step (docs/cong/go88/KHAO-SAT-KTEK.md §3): a
/// client with USE_SHORT_PARAM renames the server's short keys into its long ones and reads a step flat (GSS:815, 1172-1182); one
/// without it is sent the long names, and reads a step under its service and a <c>data</c> — the shape the recorded frames of the
/// Witcher have (TutorialDataSpin9985.json). Everything else — the join's result, a state-pushed, an error — is flat for both.
/// </summary>
/// <param name="CommandId">The key a frame names its command by.</param>
/// <param name="Code">The key an <c>error-pushed</c> entry names its code by (GSS:1092-1095).</param>
/// <param name="ExtendData">The join's bets and the rest of what it carries (Director.js:303-330).</param>
/// <param name="Jackpots">The join's pools (Jackpot.js:76-83).</param>
/// <param name="Channel">The join's jackpot channel, which the client subscribes to (GSS:1127).</param>
/// <param name="NestsSteps">Whether a <c>state-updated</c> carries its step under the service and a <c>data</c>.</param>
internal sealed record Cc30SlotDialect(string CommandId, string Code, string ExtendData, string Jackpots, string Channel, bool NestsSteps)
{
    /// <summary>A client with USE_SHORT_PARAM (r011 and slotlib): short keys, a flat step.</summary>
    public static readonly Cc30SlotDialect Short = new("cId", "cd", "exD", "jp", "gCN", false);

    /// <summary>A client without it (the Ktek slots of the generation-B portals): long keys, a nested step.</summary>
    public static readonly Cc30SlotDialect Long = new("commandId", "code", "extendData", "jackpot", "groupChannelName", true);

    /// <summary>A step as a <c>state-updated</c> carries it: the step itself, or it under the service and a <c>data</c>.</summary>
    public JsonObject StateUpdated(string serviceId, JsonObject step)
    {
        ArgumentNullException.ThrowIfNull(step);
        return NestsSteps ? new JsonObject { [serviceId] = new JsonObject { ["data"] = step } } : step;
    }
}
