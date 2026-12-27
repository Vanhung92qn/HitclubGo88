using System.Globalization;
using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Games.Slots.LinhChau;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.Infrastructure.Games.Slots.Cc30;
using static Games.Slots.LinhChau.LinhChauSymbols;

namespace Platform.GameHost.Games.Slots.LinhChau;

/// <summary>
/// Linh Châu Ất Tỵ's frames, key for key as the vendor's own server sent them (ktek_slot_9848/_frompack/TutorialDataVND_9848.json,
/// called TDATA below — one session of nine steps at bet "40"; docs/cong/go88/HOP-DONG-LINH-CHAU.md). Its client HAS
/// USE_SHORT_PARAM (T565/Config9848.js:202), so every name is the short one and a step rides flat
/// (<see cref="Cc30SlotDialect.Short"/>); TDATA's own <c>{"9848": {"data": …}}</c> is the tutorial file's wrapper, not the wire's.
/// A boolean is "T"/"F", and a key with nothing to say is left out, as TDATA leaves it out (<c>pl</c> on a spin that wins nothing,
/// <c>wa</c> and <c>wat</c> at zero, <c>fRe</c> on the round's last spin, <c>fg</c> on every step but the one that opens the round).
/// K = ktek_slot_9848/scripts.
/// </summary>
/// <remarks>
/// 🔴 This version's resume carries NO <c>lastEvent</c>, unlike the variant-A versions (Sơn Tinh Thuỷ Tinh, Ăn Khế Trả Vàng): its
/// own <c>formatData</c> (K/T565/DataStore9848.js:16-58) reads the frame's fields straight — <c>matrix</c>, <c>normalGameMatrix</c>,
/// <c>freeGameMatrix</c>, <c>payLines</c>, <c>nextMultiplierList</c> — and never touches <c>lastEvent</c>, and its
/// <c>makeScriptResume</c> (K/T565/NormalGameWriter9848.js:9-28) reads the session off the store that call fills. What it DOES need
/// is <c>bId</c>, which it looks the bet up by (<c>steps[String(bId)[0]]</c>), and <c>tFl</c>, which must never be missing.
/// </remarks>
internal sealed class LinhChauFrames : ICc30SlotFrames
{
    public const string ServiceId = "9848";

    /// <summary>T565/Config9848.js:121 JP_PREFIX_EVENT: what the client strips off a pool's key before reading the rest.</summary>
    public const string Prefix = ServiceId + "_";

    /// <summary>
    /// What the join tells the client of its big wins, the part of <c>ed</c> that Director.js:309-321 reads: the totals, in bets,
    /// at which a win is called BIG, MEGA and SUPER MEGA. It MUST go out — K/T566/WinEffect9848.js:103-113 reads
    /// <c>bigWinConfig[0]</c> with no guard, so a client joined without it throws on its first win — and these three are what
    /// TDATA pays by (26.0 bets BIG at v3, 171.0 SUPER MEGA at v8).
    /// </summary>
    public const string BigWins = "bw:20;50;80";

    /// <summary>The names the client gives those three (TDATA <c>wt</c>), with the bets each needs, the dearest first.</summary>
    private static readonly (int Bets, string Name)[] WinTypes = [(80, "SUPER MEGA"), (50, "MEGA"), (20, "BIG")];

    /// <summary>How many rows each reel has, reel by reel: three on all five (Config9848.js:124 <c>TABLE_FORMAT</c>).</summary>
    private static readonly int[] Shape = [.. Enumerable.Repeat(LinhChauSymbols.Rows, LinhChauSymbols.Reels)];

    public string PoolPrefix => Prefix;

    /// <summary>
    /// Twenty fixed lines (Config9848.js:176 <c>PAY_LINE_ALLWAYS: false</c>), which the history's cell prints as it stands here.
    /// 🔴 TEXT, not a number, unlike every other version of the family: T568/BetCellHistory9848.js:8 calls its base before writing its own
    /// label, and that base is the old cc-common cell, which counts the commas of a list (<c>t.bettingLines.match(/,/g)</c>,
    /// T244/BetCellHistory.js:59). A JSON number there is <c>match is not a function</c> — the whole bet history draws no row at all.
    /// </summary>
    public JsonNode? BettingLines => JsonValue.Create(LinhChauSymbols.Lines.ToString(CultureInfo.InvariantCulture));

    /// <summary>
    /// The join's <c>exD</c>: the ten bet levels (<c>mb</c>, which Director.js:326-333 keys by the first character of each entry)
    /// and, in <c>ed</c>, the big wins' rates and where the pearl stands (<c>lt</c>, read by T565/Director9848.js:18-39).
    /// <para>
    /// 🔴 The pearl told here is the one of the FIRST bet level, because that is the bet the client opens on
    /// (T245/MoneyDataStore.js:11-38 <c>createDefaultBet</c> takes <c>Object.values(mb)[0]</c>), and the client never asks again
    /// when the player changes bet (Director.js:334-340 only fires CHANGE_JACKPOT). The drawing can therefore stand at the wrong
    /// level for another bet — a picture alone: every decision reads the carry of the level the spin was staked at, inside that
    /// spin's own transaction (<see cref="LinhChauGame.Spin"/>).
    /// </para>
    /// </summary>
    JsonObject ICc30SlotFrames.Extend(Cc30SlotCarries carries) => new()
    {
        ["mb"] = Cc30SlotFrame.Ladder([.. LinhChauGame.Ladder.All.Select(bet => bet.TotalBet)]),
        ["ed"] = string.Create(CultureInfo.InvariantCulture, $"{BigWins}#lt:{LinhChauGame.PearlOf(carries, 1)}"),
    };

    public JsonObject Step(Cc30SlotPlayed played, string userId)
    {
        ArgumentNullException.ThrowIfNull(played);
        var shown = LinhChauGame.ReadShown(played.Shown);
        var bet = Bet(played.BetLevel, played.ExtraLevel, played.SessionId);
        var session = shown.After;
        var spin = shown.Spin;
        var frame = Cc30SlotFrame.ShortHead(ServiceId, played.PublicId, played.Version, played.CommandId, played.BetId, played.Finished);

        // s alone: TDATA carries no ss, and the two modes are all this version has (1 the paid spin, 2 a free spin).
        frame["s"] = spin.Free ? 2 : 1;
        frame["mx"] = Names(spin.Matrix);
        if (spin.Wins.Count > 0)
        {
            frame["pl"] = Lines(spin, bet);
        }

        frame["mul"] = Multipliers(spin.Multipliers);
        frame["tFl"] = Pearl(spin.Free, session);
        if (session.MissedTrigger && !spin.Free)
        {
            frame["mTf"] = 1;
        }

        switch (session.Tease)
        {
            case LinhChauTease.Hit:
                frame["nWw"] = 1;
                break;
            case LinhChauTease.Miss:
                frame["nWm"] = 1;
                break;
            default:
                break;
        }

        if (session.NextExpanded)
        {
            frame["neMl"] = 1;
        }

        if (session.Expanded)
        {
            frame["eMl"] = 1;
        }

        // fg is the award itself, told once: on the paid spin that lit the round (TDATA v1 and no step after it).
        if (!spin.Free && session.FreeTotal > 0)
        {
            frame["fg"] = session.FreeTotal;
        }

        if (session.FreeLeft > 0)
        {
            frame["fRe"] = session.FreeLeft;
        }

        if (session.FreeTotal > 0)
        {
            frame["fta"] = session.FreeTotal;
        }

        // wa and wat are the SESSION's running totals, not the step's: wa the lines alone, wat everything including a pop.
        var lines = bet.Pay(session.WonCoins);
        if (lines > 0)
        {
            frame["wa"] = lines;
        }

        if (played.SessionWon > 0)
        {
            frame["wat"] = played.SessionWon;
        }

        // The banner is of the STEP, which is what the client measures against bigWinConfig (WinEffect9848.js:103-115 reads bwa
        // over the total bet and names the size itself; wt rides along as the vendor's server sent it).
        if (Named(played.Won, bet) is { } name)
        {
            frame["wt"] = name;
            frame["bwa"] = played.Won;
        }

        if (played.JackpotTier is { } tier)
        {
            frame["jpAmt"] = played.JackpotWon;
            frame["jp"] = new JsonArray(
                (JsonNode)string.Create(
                    CultureInfo.InvariantCulture,
                    $"{((ICc30SlotFrames)this).PoolKeyOf(played.BetLevel, tier)};{played.JackpotWon.ToString("0.0", CultureInfo.InvariantCulture)}"));
        }

        return frame;
    }

    /// <summary>
    /// An open session as the join's <c>&lt;userId&gt;</c> carries it. A session of this version is open only inside its free
    /// round, and K/T565/NormalGameWriter9848.js:9-28 <c>makeScriptResume</c> reads exactly these: the bet it looks up by
    /// <c>bId</c>, the pearl (<c>tFl</c>), the boards (<c>nMx</c> and <c>fMx</c>, and it draws <c>fMx || nMx</c>, calling the
    /// round "not yet spun" when there is no <c>fMx</c>), the award and what is left (<c>fg</c>, <c>fRe</c>), the multipliers of
    /// the spin it stands on (<c>mul</c>), what the session has paid (<c>wat</c>) and whether the scroll is open (<c>neMl</c>).
    /// <c>mx</c> goes with them because the store's own <c>formatData</c> reads it to mark the Wilds (DataStore9848.js:33-35).
    /// </summary>
    public JsonObject Resume(Cc30OpenSession open, string userId)
    {
        ArgumentNullException.ThrowIfNull(open);
        var session = LinhChauGame.Read(open.State);
        var bet = LinhChauGame.BetOf(session);
        var frame = Cc30SlotFrame.ShortHead(ServiceId, open.PublicId, open.Version, null, bet.Id, finished: false);
        var spun = session.FreeMatrix.Count > 0;
        frame["s"] = 2;
        frame["mx"] = Names(spun ? session.FreeMatrix : session.Matrix);
        frame["nMx"] = Names(session.Matrix);
        if (spun)
        {
            frame["fMx"] = Names(session.FreeMatrix);
        }

        frame["mul"] = Multipliers(session.Multipliers);
        frame["tFl"] = Pearl(free: true, session);
        frame["fg"] = session.FreeTotal;
        if (session.FreeLeft > 0)
        {
            frame["fRe"] = session.FreeLeft;
        }

        frame["fta"] = session.FreeTotal;
        if (open.Won > 0)
        {
            frame["wat"] = open.Won;
        }

        if (session.NextExpanded)
        {
            frame["neMl"] = 1;
        }

        return frame;
    }

    // ---------------------------------------------------------------------------------------------------------------------------
    // The history's detail (docs/HOP-DONG-SLOT-CC30.md §13, docs/cong/go88/HOP-DONG-LINH-CHAU.md §6): K/T568/BetDetailHistory9848.js,
    // K/T568/SlotTableHistory9848.js and K/T568/SlotHistorySummary9848.js, over cc-common T328.
    // ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The steps of the session as its detail lists them: "index:mode", which is all the page reads
    /// (BetDetailHistory9848.js:36-39 takes <c>split(":")</c>[0] and [1] and nothing more). The paid spin is "normal", every free
    /// spin "free" — the page numbers those itself, "Free Game 1", "Free Game 2"…
    /// </summary>
    public JsonArray HistoryScroll(Cc30SessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return new JsonArray(
            [.. session.Steps.Select((played, at) => (JsonNode)string.Create(CultureInfo.InvariantCulture, $"{at}:{Mode(played)}"))]);
    }

    /// <summary>The session as its detail opens it (K/T568/SlotHistorySummary9848.js reads the five totals and the session's tail).</summary>
    public JsonObject HistorySummary(Cc30SessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        long normal = 0;
        long free = 0;
        long jackpot = 0;
        var total = 0;
        var pops = new JsonArray();
        foreach (var played in session.Steps)
        {
            if (played.Command == PlayCommand.NormalSpin)
            {
                normal += played.Won;
            }
            else
            {
                free += played.Won;
            }

            jackpot += played.JackpotWon + played.Boost;
            total = Math.Max(total, LinhChauGame.ReadShown(played.Shown).After.FreeTotal);
            if (played.JackpotTier is { } tier)
            {
                pops.Add(new JsonObject
                {
                    ["id"] = ((ICc30SlotFrames)this).PoolKeyOf(played.BetLevel, tier),
                    ["amt"] = played.JackpotWon + played.Boost,
                });
            }
        }

        var first = session.Steps.Count > 0 ? session.Steps[0] : throw new InvalidOperationException("A session of Linh Châu Ất Tỵ with no step.");
        var bet = Bet(first.BetLevel, first.ExtraLevel, first.SessionId);
        return new JsonObject
        {
            ["sessionId"] = session.PublicId.ToString("D"),
            ["totalBetAmount"] = bet.TotalBet,
            ["betDenom"] = bet.Coin,
            ["totalWinAmount"] = session.Won,
            ["totalNormalWinAmount"] = normal,
            ["totalFreeWinAmount"] = free,
            ["totalBonusWinAmount"] = 0,
            ["totalJpWinAmount"] = jackpot,
            ["freeGameTotal"] = total,
            ["selectedOption"] = 0,
            ["jpInfo"] = pops,
        };
    }

    /// <summary>
    /// A step of the session as its detail shows it: the grid, its shape, the lines again, and under <c>result.metaDataDetail</c>
    /// the pearl's own three — <c>mul</c>, which the paid spin's page draws as one symbol (SlotTableHistory9848.js:17-31 reads
    /// <c>mul[0]</c>) and a free spin's as the whole scroll (BetDetailHistory9848.js:99-108 <c>showMultiplier</c>), with
    /// <c>neMl</c> and <c>eMl</c>, which pick the scroll's picture.
    /// <para>
    /// 🔴 <c>latestWinJackpotInfo</c> is an ARRAY here: BetDetailHistory9848.js:95-97 reads <c>e[0].jackpotAmount</c>, and
    /// SlotTableHistory9848.js:63 the same. The base class's other reader, <c>updateTitleJP</c> (T328/BetDetailHistory.js:446-458),
    /// takes it as an object — dead in this version, because it stands behind <c>titleJP &amp;&amp; listJP.length > 0</c> and none of
    /// the three scenes of the bundle (g9848.fire, g9848H.fire, g9848L.fire) serializes either node.
    /// </para>
    /// </summary>
    public JsonObject? HistoryStep(Cc30SessionRecord session, int index, string userId)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (index < 0 || index >= session.Steps.Count)
        {
            return null;
        }

        var played = session.Steps[index];
        var shown = LinhChauGame.ReadShown(played.Shown);
        var bet = Bet(played.BetLevel, played.ExtraLevel, played.SessionId);
        var after = shown.After;
        var detail = new JsonObject { ["mul"] = Multipliers(shown.Spin.Multipliers) };
        if (after.NextExpanded)
        {
            detail["neMl"] = 1;
        }

        if (after.Expanded)
        {
            detail["eMl"] = 1;
        }

        var item = new JsonObject
        {
            ["mode"] = Mode(played),
            ["matrixResult"] = Names(shown.Spin.Matrix),
            ["matrixFormat"] = Format(),
            ["betDenom"] = bet.Coin,
            ["totalBetAmount"] = bet.TotalBet,
            ["bettingLines"] = LinhChauSymbols.Lines,
            ["paylines"] = Lines(shown.Spin, bet),
            ["winAmount"] = played.Won,
            ["result"] = new JsonObject { ["metaDataDetail"] = detail },
        };
        if (played.JackpotTier is { } tier)
        {
            item["latestWinJackpotInfo"] = new JsonArray(new JsonObject
            {
                ["jackpotId"] = ((ICc30SlotFrames)this).PoolKeyOf(played.BetLevel, tier),
                ["jackpotAmount"] = played.JackpotWon + played.Boost,
            });
        }

        return item;
    }

    /// <summary>The page a step is listed and drawn under: the paid spin "normal", a spin of the round "free".</summary>
    private static string Mode(Cc30SlotPlayed played) => played.Command == PlayCommand.NormalSpin ? "normal" : "free";

    private static CoinBet Bet(int betLevel, int extraLevel, long sessionId) =>
        LinhChauGame.Ladder.At(betLevel, extraLevel)
        ?? throw new InvalidOperationException($"Session {sessionId} is of no bet of Linh Châu Ất Tỵ.");

    /// <summary>
    /// The pearl a frame tells (<c>tFl</c>), which must never be missing: DataStore9848.js:53-55 is
    /// <c>if (!u) { freeGameTrigger = u; }</c>, so a frame without it leaves the client's pearl <c>undefined</c>.
    /// Inside the round the vendor's server told the TOP level on every one of the eight free spins, and that is what goes out
    /// here; the level the round is actually carried at is the carry's, which the client reads again at its next join.
    /// </summary>
    private static int Pearl(bool free, LinhChauSession session) => free ? LinhChauPearl.Levels : session.Pearl;

    /// <summary>The name of a step's win of this size, the biggest that fits; null for one no name fits.</summary>
    private static string? Named(long won, CoinBet bet)
    {
        foreach (var (bets, name) in WinTypes)
        {
            if (won >= bets * bet.TotalBet)
            {
                return name;
            }
        }

        return null;
    }

    private static JsonArray Multipliers(IReadOnlyList<int> multipliers) => new([.. multipliers.Select(value => (JsonNode)value)]);

    /// <summary>
    /// The grid's shape, five reels of three (Config9848.js:124 <c>TABLE_FORMAT</c>). 🔴 A node a cell: one <see cref="JsonValue"/>
    /// cannot stand in an array twice — <c>Enumerable.Repeat((JsonNode)Rows, Reels)</c> hands the same instance over five times and
    /// the array's constructor throws "The node already has a parent" (the detail of a step then answers 503; seen on the real
    /// client for Hắc Thoại Ngộ Không, 27/12).
    /// </summary>
    private static JsonArray Format() => new([.. Shape.Select(rows => (JsonNode)rows)]);

    private static JsonArray Names(IReadOnlyList<short> cells) => new([.. cells.Select(cell => (JsonNode)NameOf(cell))]);

    /// <summary>
    /// The lines a spin paid, in the client's own text (DataStore9848.js:118-131 <c>convertPayLine</c>):
    /// "line;run;money;symbol;multiplierSum". The money is the one-line bet times the table's coins times the SUM of the pearl's
    /// multipliers, with four decimals as TDATA writes it; the client sorts the list itself, so the order here is the line's.
    /// </summary>
    private static JsonArray Lines(LinhChauSpin spin, CoinBet bet)
    {
        var sum = spin.MultiplierSum;
        return new JsonArray(
            [.. spin.Wins.Select(win => (JsonNode)string.Create(
                CultureInfo.InvariantCulture,
                $"{win.Line};{win.Run};{Cc30SlotFrame.Decimals4(bet.Pay(checked(win.Coins * sum)))};{NameOf(win.Symbol)};{sum}"))]);
    }
}
