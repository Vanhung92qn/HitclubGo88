using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Games.Slots.ThoNgo;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.Infrastructure.Games.Slots.Cc30;
using static Games.Slots.ThoNgo.ThoNgoSymbols;

namespace Platform.GameHost.Games.Slots.ThoNgo;

/// <summary>
/// Thỏ Ngố's frames, key for key as the recorded server sent them (ktek_slotv3_9697/_frompack/9697_TutorialData_VND.json, called REC
/// below: nine steps of one trial session — a paid spin that opened the free round, and eight free spins, one of which popped the
/// jackpot and the last of which hit the round's ceiling; docs/cong/go88/HOP-DONG-THO-NGO.md). Its client has USE_SHORT_PARAM, so
/// every name is the short one and a step rides flat (<see cref="Cc30SlotDialect.Short"/>), the same dialect as Nhịp Điệu Sân Cỏ.
/// A key REC leaves out is left out: <c>mx0</c> where it would equal <c>mx</c>, <c>pl</c>, <c>wa</c>, <c>wat</c>, <c>fa</c>,
/// <c>iCA</c>, <c>fRe</c> and <c>fta</c> at zero, and the whole of a side of the board that is empty. One key REC always carries is
/// always carried: <c>mW</c>, which is a REAL boolean and not the dialect's "T"/"F" — the client reads it with a plain <c>if</c>
/// (C/T470/GameDataStore9697.ts, <c>R = f.mW</c>).
/// C = ktek_slotv3_9697/scripts, L = assets/scripts (the client's shared slotlib).
/// </summary>
internal sealed class ThoNgoFrames : ICc30SlotFrames
{
    /// <summary>GameConfig9697.ts GAME_ID, which is the cc30 service the frames carry (<c>sId</c>).</summary>
    public const string ServiceId = "9697";

    /// <summary>GameConfig9697.ts JP_PREFIX_EVENT: what the client strips off a pool's key before reading the rest (L/T322/Jackpot.ts:117-120).</summary>
    public const string Prefix = ServiceId + "_";

    /// <summary>What a step must pay, in total bets, for the big-win banner to play at all, for MEGA, and for SUPER.</summary>
    /// <remarks>
    /// C/T471/WinEffectModule9697.ts:48 WIN_RATE_THRESHOLD = [20, 50, 80], which the client falls back on when the server sends no
    /// <c>bw</c>; sending the same three keeps the two from drifting. REC agrees at every step: 19.08 total bets draws no banner,
    /// 80.5 and 12,001 both draw SUPER.
    /// </remarks>
    public const int BigWin = 20;

    /// <inheritdoc cref="BigWin"/>
    public const int MegaWin = 50;

    /// <inheritdoc cref="BigWin"/>
    public const int SuperWin = 80;

    /// <summary>The paid game's mode, and the free round's (REC: <c>s</c> and <c>ss</c> 1 on the paid spin, 2 on every free spin).</summary>
    private const int NormalMode = 1;

    private const int FreeMode = 2;

    /// <summary>GameConfig9697.ts TABLE_FORMAT: the rows of each reel, which the history's grid carries (a step does not: the client knows its own).</summary>
    private static readonly int[] Format = [Rows, Rows, Rows, Rows, Rows];

    public string PoolPrefix => Prefix;

    /// <summary>
    /// The twenty-five fixed lines, which the history's row shows in its own cell: the version pays lines, not ways
    /// (PaylineConfig9697.ts PAY_LINE_MATRIX, twenty-five rows).
    /// </summary>
    JsonNode? ICc30SlotFrames.BettingLines => JsonValue.Create(LineRows.Count);

    /// <summary>
    /// The join's <c>exD</c>: the bet levels (<c>mb</c>, keyed by the first character of each entry, L/T215/slotlib.js:9397-9410) and
    /// <c>ed</c>, a <c>#</c>-field string that TWO readers pull apart — slotlib splits it by "#" and takes <c>bw</c>
    /// (L:3916-3938 parseExtendData), and the version's own <c>Utils9697.regexExtra</c> (C/T470/CustomUtils9697.ts:4,
    /// <c>/#([a-zA-Z0-9_]+):([^#]*)/g</c>) takes <c>gp</c>. The leading "#" is there for the second of them: without it the regex
    /// finds no first field.
    /// </summary>
    JsonObject ICc30SlotFrames.Extend(Cc30SlotCarries carries) => new()
    {
        ["mb"] = Cc30SlotFrame.Ladder([.. ThoNgoGame.Ladder.All.Select(bet => bet.TotalBet)]),
        ["ed"] = ExtendData(carries),
    };

    /// <summary>
    /// What the join tells, as one <c>#</c>-field string: the big win's three rates, and the paid game's board the player carries at
    /// each bet level. <c>gp</c> is read by C/T473/NormalGameDirectorModule9697.ts:80-99 saveToStorage, which splits the levels by
    /// "@" and a level by "|" into <c>betId|reelProgress|stickySymbols|matrix</c> — the very shape the client itself writes
    /// (C/T470/GameDataStore9697.ts saveBetDataResume → saveBetDataById). A level the player carries nothing of is left out
    /// altogether; so is the whole of <c>gp</c> when they carry nothing anywhere, because <c>saveToStorage</c> reads a missing field
    /// as "no board" and nothing else depends on it.
    /// </summary>
    internal static string ExtendData(Cc30SlotCarries carries)
    {
        ArgumentNullException.ThrowIfNull(carries);
        var text = new StringBuilder(string.Create(CultureInfo.InvariantCulture, $"#bw:{BigWin};{MegaWin};{SuperWin}"));
        var levels = new List<string>();
        foreach (var level in carries.BetLevels)
        {
            if (ThoNgoGame.CarryOf(carries, level) is not { } carry || carry.Board.IsEmpty)
            {
                continue;
            }

            // The extra level is always 0 here: the version has no extra bet, so every level's own key is its betId
            // (ThoNgoGame.Ladder, firstExtraKey 0), which is what the client stores its board under.
            levels.Add(string.Join(
                '|',
                BetLadder.KeyOf(level) + "0",
                string.Join('$', carry.Board.Boxes.Select(box => Box(box.Reel, box.Cakes))),
                string.Join(';', Standing(carry.Board).Select(sticky => sticky)),
                string.Join(';', Spell(carry.Cells, carry.Multipliers))));
        }

        if (levels.Count > 0)
        {
            text.Append("#gp:").Append(string.Join('@', levels));
        }

        return text.ToString();
    }

    public JsonObject Step(Cc30SlotPlayed played, string userId)
    {
        ArgumentNullException.ThrowIfNull(played);
        var shown = ThoNgoGame.ReadShown(played.Shown);
        var bet = ThoNgoGame.Ladder.At(played.BetLevel, played.ExtraLevel)
            ?? throw new InvalidOperationException($"Session {played.SessionId} is of no bet of Thỏ Ngố.");
        var spin = shown.Spin;
        var session = shown.After;
        var frame = Cc30SlotFrame.ShortHead(ServiceId, played.PublicId, played.Version, played.CommandId, played.BetId, played.Finished);

        // The mode of this step, and the one the client goes to next: 1 is the paid game, 2 the free round. fm is the tree a resume
        // walks (L:3826-3846 parseResumeTree splits it by ":"), which is "1" on the paid spin and once the session is over, and
        // "1:2" while the round runs (REC steps 1-7 against steps 0 and 8).
        var mode = spin.Free ? FreeMode : NormalMode;
        frame["s"] = mode;
        frame["ss"] = mode;
        frame["nm"] = played.Finished ? NormalMode : FreeMode;
        frame["fm"] = spin.Free && !played.Finished ? "1:2" : "1";
        Grid(frame, spin);
        Board(frame, spin, spin.Free, resume: false);
        Winnings(frame, played, shown, bet);
        Round(frame, session, spin, played, shown.Credited, played.SessionWon);
        return frame;
    }

    /// <summary>
    /// An open session as the join's <c>&lt;userId&gt;</c> carries it, which the client reads with the very code that reads a step
    /// (L:9470-9479 _onStateResume calls parseDataPS and parseResumeTree): a session of this version is only ever open inside its
    /// free round, so the resume shows the free spin played last — or the paid spin, when the round has had none — and the standings
    /// of BOTH sides of the board, which <c>parseDataPS</c> hands to saveBetDataResume once for each
    /// (C/T470/GameDataStore9697.ts: <c>if (B) { saveBetDataResume(p, P, W, …FREE); saveBetDataResume(p, N, H, …NORMAL); }</c>).
    /// </summary>
    /// <remarks>
    /// 🔴 Two unguarded reads in that same function make a resume frame able to KILL the table, so both are closed here and nowhere
    /// else (docs/cong/go88/HOP-DONG-THO-NGO.md §4; ThoNgoFramesTests holds each):
    /// <list type="bullet">
    /// <item><c>k = (grp &amp;&amp; gWM) || (fMx &amp;&amp; fMx.indexOf("K-10") !== -1)</c> and then, on a resume,
    /// <c>var Z = P.indexOf("K-10")</c> with <c>P</c> = <c>fMx</c> and no check of <c>P</c>: a frame carrying <c>grp</c> and
    /// <c>gWM</c> without <c>fMx</c> throws. <c>gWM</c> goes out only where a free spin has played, which is exactly where
    /// <c>fMx</c> does;</item>
    /// <item><c>hasNearWinJackpot</c> does <c>e.find(e =&gt; e.reelIndex === t).cakeInfos</c> over <c>cRPF</c>: safe only where
    /// <c>cRPF</c> is empty or lists EVERY reel. A free round always has a box under every reel
    /// (<see cref="ThoNgoBoard.FreeRound"/>), so what goes out here always lists five.</item>
    /// </list>
    /// </remarks>
    public JsonObject Resume(Cc30OpenSession open, string userId)
    {
        ArgumentNullException.ThrowIfNull(open);
        var session = ThoNgoGame.Read(open.State);
        var bet = ThoNgoGame.Ladder.At(session.BetLevel, session.ExtraLevel)
            ?? throw new InvalidOperationException($"Session {open.SessionId} is of no bet of Thỏ Ngố.");
        var spin = session.LastFree ?? session.Paid;
        var frame = Cc30SlotFrame.ShortHead(ServiceId, open.PublicId, open.Version, null, bet.Id, finished: false);
        frame["s"] = FreeMode;
        frame["ss"] = FreeMode;
        frame["nm"] = FreeMode;
        frame["fm"] = "1:2";
        Grid(frame, spin);

        // Both sides, whichever the spin shown belongs to: the paid board the player goes back to when the round ends, and the
        // round's own. nMx and fMx are the two grids those boards were last seen on. The free side goes LAST because wrInfo has no
        // side of its own and the round in play owns it; the paid side's columns the client reads back off nMx and sPN itself
        // (C/T470/GameDataStore9697.ts saveBetDataResume → getWildInfos).
        Board(frame, session.Paid, free: false, resume: true);
        frame["nMx"] = Names(session.Paid);
        if (session.LastFree is { } last)
        {
            Board(frame, last, free: true, resume: true);
            frame["fMx"] = Names(last);
        }
        else
        {
            // The round has had no spin yet: its boxes are the five empty ones it opens with, and no free grid has been seen.
            frame["cRPF"] = Boxes(ThoNgoBoard.FreeRound.Boxes);
        }

        Round(frame, session, spin, played: null, credited: null, open.Won);
        if (open.Won > 0)
        {
            frame["wat"] = open.Won;
        }

        return frame;
    }

    // ---------------------------------------------------------------------------------------------------------------------------
    // The history's detail (docs/HOP-DONG-SLOT-CC30.md §13): L/T215/slotlib.js:3169-3250 asks for it and maps the item's `result` by
    // the short-to-long table, L/T307/BetHistoryGameMode.ts and C/T478/BetHistoryGameMode9697.ts draw it.
    // ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The steps of the session as its detail lists them (L:3312-3371 _formatScrollData): "index:mode:option", and nothing more. The
    /// paid spin is "normal" and every free spin "free"; this version has no free option, so the third field is 0.
    /// </summary>
    public JsonArray HistoryScroll(Cc30SessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var scroll = new JsonArray();
        foreach (var played in session.Steps)
        {
            var mode = played.Command == PlayCommand.NormalSpin ? "normal" : "free";
            scroll.Add(string.Create(CultureInfo.InvariantCulture, $"{played.Version - 1}:{mode}:0"));
        }

        return scroll;
    }

    /// <summary>The session as its detail opens it (L:3267-3306 _formatSummaryData).</summary>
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
            normal += played.Command == PlayCommand.NormalSpin ? played.Won : 0;
            free += played.Command == PlayCommand.FreeSpin ? played.Won : 0;
            jackpot += played.JackpotWon + played.Boost;
            total = Math.Max(total, ThoNgoGame.ReadShown(played.Shown).After.FreeTotal);
            if (played.JackpotTier is { } tier)
            {
                pops.Add(new JsonObject
                {
                    ["id"] = PoolKey(played.BetLevel, tier),
                    ["amt"] = played.JackpotWon + played.Boost,
                });
            }
        }

        var first = session.Steps.Count > 0 ? session.Steps[0] : throw new InvalidOperationException("A session of Thỏ Ngố of no step.");
        var bet = ThoNgoGame.Ladder.At(first.BetLevel, first.ExtraLevel)
            ?? throw new InvalidOperationException($"Session {first.SessionId} is of no bet of Thỏ Ngố.");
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
    /// A step of the session as its detail shows it: the grid it stopped on, the lines it paid, and this version's own reading of
    /// <c>result.metaDataDetail</c>.
    /// </summary>
    /// <remarks>
    /// 🔴 C/T478/BetHistoryGameMode9697.ts renderExtendData hands <c>sPN</c>, <c>sPF</c>, <c>iCLN</c>, <c>iCLF</c>, <c>cRPN</c> and
    /// <c>cRPF</c> straight to formatStickyList / formatInstantCashList / renderBoxes WITHOUT a null check, so all six ride on every
    /// step of the detail even where a step sends none of them on the wire — an empty array where the step had nothing. A step that
    /// popped also needs <c>customData.latestWinJackpotInfo</c> as an ARRAY: C/T471/BetHistoryDetailModule9697.ts:22 reads
    /// <c>i[0].jackpotAmount</c>.
    /// </remarks>
    public JsonObject? HistoryStep(Cc30SessionRecord session, int index, string userId)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (index < 0 || index >= session.Steps.Count)
        {
            return null;
        }

        var played = session.Steps[index];
        var shown = ThoNgoGame.ReadShown(played.Shown);
        var bet = ThoNgoGame.Ladder.At(played.BetLevel, played.ExtraLevel)
            ?? throw new InvalidOperationException($"Session {played.SessionId} is of no bet of Thỏ Ngố.");
        var spin = shown.Spin;
        var meta = new JsonObject
        {
            ["ss"] = spin.Free ? FreeMode : NormalMode,
            ["sPN"] = spin.Free ? new JsonArray() : Array(Standing(spin)),
            ["sPF"] = spin.Free ? Array(Standing(spin)) : new JsonArray(),
            ["iCLN"] = spin.Free ? new JsonArray() : Cash(spin),
            ["iCLF"] = spin.Free ? Cash(spin) : new JsonArray(),
            ["cRPN"] = spin.Free ? new JsonArray() : Boxes(spin.Slide.Boxes),
            ["cRPF"] = spin.Free ? Boxes(spin.Slide.Boxes) : new JsonArray(),
            ["iCA"] = spin.CashMoney,
            ["grp"] = shown.After.LuckyReel >= 0
                ? shown.After.LuckyReel.ToString(CultureInfo.InvariantCulture)
                : null,
            ["gWM"] = spin.Slide.Standing.Any(column => column.Lucky) ? ThoNgoBoard.LuckyMultiplier : null,
            ["lmW"] = shown.Credited,
        };

        var step = new JsonObject
        {
            ["mode"] = spin.Free ? "free" : "normal",
            ["matrixResult"] = Names(spin),
            ["matrixFormat"] = Rows4(),
            ["betDenom"] = bet.Coin,
            ["totalBetAmount"] = bet.TotalBet,
            ["bettingLines"] = LineRows.Count,
            ["paylines"] = Lines(spin, bet),
            ["winAmount"] = played.Won,
            ["result"] = new JsonObject { ["metaDataDetail"] = meta },
        };

        if (played.JackpotTier is { } tier)
        {
            step["customData"] = new JsonObject
            {
                ["latestWinJackpotInfo"] = new JsonArray(new JsonObject
                {
                    ["jackpotId"] = PoolKey(played.BetLevel, tier),
                    ["jackpotAmount"] = played.JackpotWon + played.Boost,
                }),
            };
        }

        return step;
    }

    // ---------------------------------------------------------------------------------------------------------------------------
    // The pieces of a frame.
    // ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The grid before and after the rabbit throws: <c>mx0</c> is the cells with the WILD columns standing and the Khoai Môn held
    /// over, which the client shows first, and <c>mx</c> the same with this spin's mooncakes on them, which the lines are read from.
    /// <c>mx0</c> is left out where it would equal <c>mx</c>, as REC leaves it out of its first step: the client falls back on
    /// <c>mx</c> itself there (<c>this.getRandomWildMatrix(u || c)</c>).
    /// </summary>
    private static void Grid(JsonObject frame, ThoNgoSpin spin)
    {
        var expanded = Spell(spin.Expanded, spin.Slide.Multipliers);
        var matrix = Spell(spin.Matrix, spin.Slide.Multipliers);
        if (!expanded.SequenceEqual(matrix, StringComparer.Ordinal))
        {
            frame["mx0"] = Array(expanded);
        }

        frame["mx"] = Array(matrix);
    }

    /// <summary>
    /// One side of the board as the client draws it, under the four names that side owns: the gift boxes as this spin shows them
    /// (<c>cRPN</c> / <c>cRPF</c>), what each took at the start of it (<c>lcRPN</c> / <c>lcRPF</c>), the cells that hold a mooncake
    /// or a WILD column into the next spin (<c>sPN</c> / <c>sPF</c>), and the hot bonuses drawn on the grid
    /// (<c>iCLN</c> / <c>iCLF</c>). <c>wrInfo</c> — every standing column's recipe — has no side of its own and goes out whole.
    /// Each is left out where it is empty, as REC leaves all of them out of a step whose side has nothing.
    /// </summary>
    /// <remarks>
    /// <c>nRP</c>, the reels a new box appeared under, is not sent: REC never sends it, and the client stores it in
    /// <c>playSession.newBoxIndexes</c> and reads it nowhere (C/T473/NormalGameWriterModule9697.ts:31 destructures
    /// <c>newBoxProgress</c> and drops it). A RESUME leaves out the two that are a spin's own moment — the cakes that slid in
    /// (<c>latestProgress</c>, which the writer animates) and the hot bonuses drawn over the grid: a session picked up again must
    /// not play either a second time. What it stands at — the boxes, the cells that hold, the recipes — is all sent.
    /// </remarks>
    private static void Board(JsonObject frame, ThoNgoSpin spin, bool free, bool resume)
    {
        var side = free ? "F" : "N";
        if (spin.Slide.Boxes.Count > 0)
        {
            frame["cRP" + side] = Boxes(spin.Slide.Boxes);
        }

        if (!resume && spin.Slide.Collected.Count > 0)
        {
            frame["lcRP" + side] = Array([.. spin.Slide.Collected.Select(taken => Box(taken.Reel, taken.Taken))]);
        }

        if (Standing(spin) is { Count: > 0 } sticky)
        {
            frame["sP" + side] = Array(sticky);
        }

        if (!resume && spin.Cash.Count > 0)
        {
            frame["iCL" + side] = Cash(spin);
        }

        if (spin.Slide.Standing.Count > 0)
        {
            frame["wrInfo"] = Array([.. spin.Slide.Standing.Select(
                column => string.Create(CultureInfo.InvariantCulture, $"{column.Reel}:{string.Join(';', column.Recipe.Select(NameOf))}"))]);
        }
    }

    /// <summary>
    /// What the step paid. <c>wa</c> and <c>bwa</c> are what the spin WON, which the round's ceiling may be about to cut; what was
    /// really paid in is <c>lmW</c>, and REC's last step has all three (<c>wa</c> and <c>bwa</c> 1,200,100,000 beside an
    /// <c>lmW</c> of 987,918,000). <c>iCA</c> is the hot bonuses, which <c>wa</c> already counts, and <c>scWAmt</c> what four or
    /// five Scatters added, which it counts too (the client subtracts it itself to tell the two apart).
    /// </summary>
    private static void Winnings(JsonObject frame, Cc30SlotPlayed played, ThoNgoShown shown, CoinBet bet)
    {
        var spin = shown.Spin;
        if (spin.Wins.Count > 0)
        {
            frame["pl"] = Lines(spin, bet);
        }

        if (spin.CashMoney > 0)
        {
            frame["iCA"] = spin.CashMoney;
        }

        if (spin.ScatterMoney > 0)
        {
            frame["scWAmt"] = spin.ScatterMoney;
        }

        if (spin.WonMoney > 0)
        {
            frame["wa"] = spin.WonMoney;
        }

        if (played.SessionWon > 0)
        {
            frame["wat"] = played.SessionWon;
        }

        if (Banner(spin.WonMoney, bet) is { } banner)
        {
            frame["wt"] = banner;
            frame["bwa"] = spin.WonMoney;
        }
    }

    /// <summary>
    /// Where the free round stands, which rides on a step and on a resume alike: how many spins this one gave (<c>fg</c>), how many
    /// are left (<c>fRe</c>), how many the round has had in all (<c>fta</c>), what they have paid in (<c>fa</c>), the reel of the
    /// Lucky Box (<c>grp</c>, a STRING — the client reads it with <c>Number()</c> and spells it "3"), its column's multiplier once
    /// it has popped (<c>gWM</c>) and what the pool paid (<c>jpAmt</c>, which rides to the end of the round so the total-win banner
    /// keeps its Jackpot skin, C/T471/TotalWinModule9697.ts:60), and the ceiling (<c>mW</c>, always sent, and <c>lmW</c>).
    /// </summary>
    private static void Round(JsonObject frame, ThoNgoSession session, ThoNgoSpin spin, Cc30SlotPlayed? played, long? credited, long sessionWon)
    {
        if (played is not null && spin.FreeSpinsGiven > 0)
        {
            frame["fg"] = spin.FreeSpinsGiven;
        }

        if (session.FreeLeft > 0)
        {
            frame["fRe"] = session.FreeLeft;
        }

        if (session.FreeTotal > 0)
        {
            frame["fta"] = session.FreeTotal;
        }

        if (session.FreeWon > 0)
        {
            frame["fa"] = session.FreeWon;
        }

        if (session.LuckyReel >= 0)
        {
            frame["grp"] = session.LuckyReel.ToString(CultureInfo.InvariantCulture);
        }

        // What the pool has paid this session, which is what the session has paid in less what its spins won: the paid spin is
        // never cut (the ceiling is the free round's alone) and the free spins' credited total is fa, so the remainder is the
        // jackpot and nothing else. REC's last two steps read it so: 62,083,000 − 12,082,000 − 0 and 1,050,001,000 −
        // 1,000,000,000 − 0, both 50,001,000. It rides from the pop to the end of the round, with gWM, because the client takes
        // either as "this round popped" — the Lucky column's multiplier, and the Jackpot skin of the total-win banner
        // (C/T471/TotalWinModule9697.ts:60).
        var jackpot = checked(sessionWon - session.FreeWon - session.Paid.WonMoney);
        if (jackpot > 0)
        {
            frame["gWM"] = ThoNgoBoard.LuckyMultiplier;
            frame["jpAmt"] = jackpot;
        }

        if (played?.JackpotTier is { } tier)
        {
            // What the pool held and what the house added, as one entry of a list whose LAST the client reads (L
            // GameDataStore.getJackpotInfo splits by ";" and takes Number of the second).
            frame["jp"] = new JsonArray(
                PoolKey(played.BetLevel, tier) + ";" + Cc30SlotFrame.Amount(checked(played.JackpotWon + played.Boost)));
        }

        frame["mW"] = session.Maxed;
        if (session.Maxed && credited is { } paid)
        {
            frame["lmW"] = paid;
        }
    }

    /// <summary>
    /// The big win's tier, by what the step won in total bets, or null for a step under <see cref="BigWin"/> of them: the pool of a
    /// pop is not counted, as REC's popping step has it (no <c>wt</c> at 16.8 total bets beside a <c>jpAmt</c> of 50,001,000).
    /// </summary>
    private static string? Banner(long won, CoinBet bet) => won switch
    {
        _ when won >= checked(bet.TotalBet * SuperWin) => "SUPER",
        _ when won >= checked(bet.TotalBet * MegaWin) => "MEGA",
        _ when won >= checked(bet.TotalBet * BigWin) => "BIG",
        _ => null,
    };

    /// <summary>
    /// A pool's key as this version's client reads it: the family's own, one pool a bet level. The same string
    /// <see cref="ICc30SlotFrames.PoolKeyOf"/> hands the join and the channel, because both ask
    /// <see cref="Cc30SlotFrame.PoolKey"/> with <see cref="PoolPrefix"/>; static so a step's frame can reach it.
    /// </summary>
    private static string PoolKey(int betLevel, JackpotTier tier) => Cc30SlotFrame.PoolKey(Prefix, betLevel, tier);

    /// <summary>A gift box, or what one took: the reel, an underscore, and the mooncakes in the order they slid in (REC "3_K1;K2;K1", an empty box "2_").</summary>
    private static string Box(int reel, IReadOnlyList<short> cakes) =>
        string.Create(CultureInfo.InvariantCulture, $"{reel}_{string.Join(';', cakes.Select(NameOf))}");

    private static JsonArray Boxes(IReadOnlyList<ThoNgoBox> boxes) => Array([.. boxes.Select(box => Box(box.Reel, box.Cakes))]);

    /// <summary>
    /// The cells that hold into the next spin, as the client reads them ("&lt;cell&gt;-&lt;spins left&gt;",
    /// C/T473/NormalGameDirectorModule9697.ts:150-161 processStickySymbols): a Khoai Môn of this grid, and the TOP cell of every
    /// standing WILD column, the Lucky one at <see cref="ThoNgoBoard.LuckyHold"/> (REC "12-99"). Cell ascending.
    /// </summary>
    private static List<string> Standing(ThoNgoSpin spin)
    {
        var holds = new SortedDictionary<int, int>();
        foreach (var column in spin.Slide.Standing)
        {
            holds[TopOf(column.Reel)] = column.Left;
        }

        foreach (var cell in spin.After.Sticky)
        {
            holds[cell] = 1;
        }

        return [.. holds.Where(hold => hold.Value > 0).Select(hold => string.Create(CultureInfo.InvariantCulture, $"{hold.Key}-{hold.Value}"))];
    }

    /// <inheritdoc cref="Standing(ThoNgoSpin)"/>
    private static List<string> Standing(ThoNgoBoard board)
    {
        var holds = new SortedDictionary<int, int>();
        foreach (var column in board.Columns)
        {
            holds[TopOf(column.Reel)] = column.Left;
        }

        foreach (var cell in board.Sticky)
        {
            holds[cell] = 1;
        }

        return [.. holds.Where(hold => hold.Value > 0).Select(hold => string.Create(CultureInfo.InvariantCulture, $"{hold.Key}-{hold.Value}"))];
    }

    /// <summary>The hot bonuses the grid shows ("&lt;cell&gt;:&lt;money, four decimals&gt;", REC "0:50000.0000" and "8:0.0000").</summary>
    private static JsonArray Cash(ThoNgoSpin spin) => Array(
        [.. spin.Cash.Select(cash => string.Create(CultureInfo.InvariantCulture, $"{cash.Cell}:{Cc30SlotFrame.Decimals4(cash.Money)}"))]);

    /// <summary>
    /// The twenty cells as the client spells them: the symbol's name, and after it the multiplier the cell carries where it carries
    /// one — a WILD column's own ("K-3", "K-10" for the Lucky one) and a Matcha's, which is always two ("K3-2"). Nothing else takes
    /// a suffix.
    /// </summary>
    private static List<string> Spell(IReadOnlyList<short> cells, IReadOnlyList<int> multipliers)
    {
        var names = new List<string>(cells.Count);
        for (var cell = 0; cell < cells.Count; cell++)
        {
            var multiplier = MultiplierAt(cells[cell], ReelOf(cell), multipliers);
            names.Add(multiplier > 0
                ? string.Create(CultureInfo.InvariantCulture, $"{NameOf(cells[cell])}-{multiplier}")
                : NameOf(cells[cell]));
        }

        return names;
    }

    private static JsonArray Names(ThoNgoSpin spin) => Array(Spell(spin.Matrix, spin.Slide.Multipliers));

    private static JsonArray Rows4() => new([.. Format.Select(rows => (JsonNode)rows)]);

    private static JsonArray Array(IReadOnlyList<string> values) => new([.. values.Select(value => (JsonNode)value)]);

    /// <summary>
    /// The lines that paid, as the client parses them (L/T215/slotlib.js:8980-8996 convertPayLine): the line's number from 1, how
    /// many reels the run took, the money with four decimals, the symbol — the real code of the run's FIRST cell where the run is
    /// the wilds' own ("K1" where a Thập Cẩm opens it, "K" where a column does) — and the multiplier the money already carries,
    /// written as a plain whole number (REC ";20", where Nhịp Điệu Sân Cỏ writes ";3.0").
    /// </summary>
    private static JsonArray Lines(ThoNgoSpin spin, CoinBet bet) =>
        new([.. spin.Wins.Select(win => (JsonNode)string.Create(
            CultureInfo.InvariantCulture,
            $"{win.Line};{win.Run};{Cc30SlotFrame.Decimals4(bet.Pay(win.PaidCoins))};{NameOf(win.Symbol)};{win.Multiplier}"))]);
}
