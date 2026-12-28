using System.Globalization;
using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Games.Slots.GuardianLions;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.Infrastructure.Games.Slots.Cc30;
using static Games.Slots.GuardianLions.GuardianLionsSymbols;

namespace Platform.GameHost.Games.Slots.GuardianLions;

/// <summary>
/// Sư Tử Hộ Vệ's frames, key for key as the recorded server sent them (ktek_slotv3_9775/_frompack/TutorialData9775_VND.json,
/// called REC below: twenty-six steps of one trial session — a paid spin of five Scatters and the twenty-five free spins it
/// opened, staked at <c>bId</c> "40"; docs/cong/go88/HOP-DONG-SU-TU-HO-VE.md). Its client has USE_SHORT_PARAM, so every name
/// is the short one, a boolean is "T" or "F", and a step rides flat (<see cref="Cc30SlotDialect.Short"/>; the tutorial file's
/// own <c>{service:{data}}</c> wrapper is unwrapped before the client reads it). A key the recording leaves out is left out:
/// <c>wa</c>, <c>wat</c>, <c>fa</c>, <c>cfa</c> and <c>fRe</c> at zero, <c>pl</c> without a win, <c>fg</c> on a spin that won
/// no free spin, <c>tScC</c> on an empty lion, and <c>mul</c> and <c>muliF</c> outside the free round.
///
/// Besides the names every cc30 slot shares, this version has six of its own, renamed by its own store and not by the
/// slotlib's table (C/T481/GameDataStore9775.ts:1172-1193 <c>mapDataPS</c>): <c>rScr</c> rowSizeCurrent, <c>rCgRl</c>
/// reelChoosenGigaReel, <c>gGbI</c> gigaBloxInfo, <c>mul</c> Multiplier, <c>tScC</c> totalScatterCollect and <c>muliF</c>
/// multiplierInfo. C = ktek_slotv3_9775/scripts, L = assets/scripts (the client's shared slotlib).
/// </summary>
internal sealed class GuardianLionsFrames : ICc30SlotFrames
{
    /// <summary>GameConfig9775.ts:565 GAME_ID, which is the cc30 service the frames carry (<c>sId</c>).</summary>
    public const string ServiceId = "9775";

    /// <summary>GameConfig9775.ts:566 JP_PREFIX_EVENT: what the client strips off a pool's key before reading the rest (L/T322/Jackpot.ts:117-120).</summary>
    public const string Prefix = ServiceId + "_";

    /// <summary>What a step must pay, in total bets, for the big-win banner to play at all.</summary>
    public const int BigWin = 10;

    /// <summary>What it must pay for MEGA, and for SUPER.</summary>
    public const int MegaWin = 50;

    /// <inheritdoc cref="MegaWin"/>
    public const int SuperWin = 100;

    /// <summary>
    /// The join's <c>ed</c>, which the client splits by "#" into <c>key:value</c> and reads <c>bw</c> of (L/T215/slotlib.js:3916-3938
    /// parseExtendData, parseBigwinConfig splitting it by ";"): the three rates of the big win, in TOTAL BETS, which
    /// C/T482/WinEffectModule9775.ts:119-120 reads as <c>megaRate</c> and <c>superRate</c> while the server names the banner itself
    /// (<c>wt</c>, :105-116). The only set that fits all eleven paying steps of REC: 9.25 total bets no banner, 92.95 MEGA,
    /// 453.125 and 5,000 SUPER.
    /// </summary>
    public static readonly string ExtendData = string.Create(
        CultureInfo.InvariantCulture,
        $"bw:{BigWin};{MegaWin};{SuperWin}");

    /// <summary>GameConfig9775.ts:569 TABLE_FORMAT: the rows of each reel, which the history's grid carries (a step does not: the client knows its own).</summary>
    private static readonly int[] Format = [Rows, Rows, Rows, Rows, Rows, Rows];

    /// <summary>The paid game and the free round (REC: <c>s</c> and <c>ss</c> 1 on the paid spin, 2 on every free spin).</summary>
    private const int NormalMode = 1;

    private const int FreeMode = 2;

    /// <summary>
    /// A respin, which REC has no step of. The client's own reader names all three (C/T481/GameDataStore9775.ts:13-14
    /// detectGameMode: 81 RESPIN_NORMAL_GAME, 82 RESPIN_FREE_GAME, 2 FREE_GAME, else NORMAL_GAME) and the slotlib's modes put
    /// the plain 8 beside them (L/T215/slotlib.js:277-278 RESPIN_GAME 8). This version respins in the paid chain alone — the
    /// free round already plays the whole board — so its substate is only ever 81.
    /// </summary>
    private const int RespinMode = 8;

    private const int RespinNormalMode = 81;

    public string PoolPrefix => Prefix;

    /// <summary>
    /// The lines a row of the history shows (GameConfig9775.ts:568 LINE_NUMBER 40, PAY_SYSTEM LINES): the forty of the board the
    /// player is dealt, not the hundred a board grown to eight rows reads. A step of the detail tells its own board's count.
    /// A number, as every version but Linh Chau At Ty sends: this game's cell is the slotlib's own, which reads it with
    /// <c>Number(e)</c> (C/T481/BetCellHistoryModule9775.ts:12 extends T307/BetCellHistoryModule.ts:92-97, no updateBetLines of its own).
    /// </summary>
    JsonNode? ICc30SlotFrames.BettingLines => JsonValue.Create(LinesOnShortBoard);

    /// <summary>
    /// The join's <c>exD</c>: the bet levels (<c>mb</c>, each level's spin at the ordinary extra level), the two extra levels
    /// (<c>eb</c>) and the big win's rates (<c>ed</c>). The client keys every entry of both ladders by the FIRST character of
    /// its key and reads the value with <c>Number()</c> (L:2280-2296 parseBetConfig, :9400 reading <c>mBet</c> and <c>eBet</c>
    /// after the renaming), and prices a bought spin as <c>extraBets["1"] × mainBets[betKey]</c> (:2496-2498
    /// getTotalExtraBet) — so an extra level is written as its multiple of the ordinary spin, 1 and 9, and the client's own
    /// price is the same 360 coins the server charges. 🔴 <c>eb</c> is not optional for this version: without it the panel of
    /// the Buy Feature button prices the purchase at one ordinary spin (<c>extraBets["1"] || 1</c>), takes that from the
    /// wallet it draws, and the spin it then sends is refused.
    /// </summary>
    JsonObject ICc30SlotFrames.Extend(Cc30SlotCarries carries) => new()
    {
        ["mb"] = Cc30SlotFrame.Ladder([.. GuardianLionsGame.Ladder.Coins.Select(coin => checked(coin * CoinsASpin))]),
        ["eb"] = string.Join(
            ',',
            GuardianLionsGame.Ladder.ExtraKeys.Select(key => string.Create(
                CultureInfo.InvariantCulture,
                $"{key};{(decimal)GuardianLionsGame.Ladder.ExtraCoins[key - GuardianLionsGame.Ladder.FirstExtraKey] / CoinsASpin}"))),
        ["ed"] = ExtendData,
    };

    public JsonObject Step(Cc30SlotPlayed played, string userId)
    {
        ArgumentNullException.ThrowIfNull(played);
        var shown = GuardianLionsGame.ReadShown(played.Shown);
        var bet = Bet(played.BetLevel, played.ExtraLevel, played.SessionId);
        var spin = shown.Spin;
        var session = shown.After;
        var frame = Cc30SlotFrame.ShortHead(ServiceId, played.PublicId, played.Version, played.CommandId, played.BetId, played.Finished);

        // Where the step is and where the session goes next. nm is read as a mode of its own (L:3886-3890 names RESPIN_GAME for a
        // session that owes one), and fm is the tree a resume walks (L:3826-3846 parseResumeTree splits it by ":" and drops every
        // respin mode from it), which is why a respin's own fm is the paid game's "1".
        var (state, sub) = shown.Command switch
        {
            PlayCommand.NormalSpin => (NormalMode, NormalMode),
            PlayCommand.FreeSpin => (FreeMode, FreeMode),
            _ => (RespinMode, RespinNormalMode),
        };
        frame["s"] = state;
        frame["ss"] = sub;
        frame["nm"] = session.Phase switch
        {
            GuardianLionsPhase.Respin => RespinMode,
            GuardianLionsPhase.FreeGame => FreeMode,
            _ => NormalMode,
        };
        frame["fm"] = spin.Free && !played.Finished ? "1:2" : "1";
        Grid(frame, spin);

        // A board the respins have grown: rScr is how many rows it shows and rta how many respins grew it, the two the client takes
        // its expansion from (C/T484/NormalGameDirectorModule9775.ts:138 `o || (a > 0 ? a - 4 : 0)`). Neither goes out on a board
        // that has not grown — REC's paid spin sends no rScr and the client reads its absence as the four rows it deals — nor in the
        // free round, whose director expands to the whole board itself (C/T484/FreeGameDirectorModule9775.ts:118).
        if (!spin.Free && spin.RowSize > ShortBoard)
        {
            frame["rScr"] = spin.RowSize;
            frame["rta"] = spin.RowSize - ShortBoard;
        }

        if (session.Phase == GuardianLionsPhase.Respin)
        {
            frame["rRe"] = 1;
        }

        Winnings(frame, played, spin, session, bet);
        if (Collected(spin, session) is var collected && collected > 0)
        {
            frame["tScC"] = collected;
        }

        if (Awarded(spin, session) is var awarded && awarded > 0)
        {
            frame["fg"] = awarded;
        }

        if (played.JackpotTier is { } tier)
        {
            // What the pool held and what the house added, as one entry of a list whose LAST the client reads (L GameDataStore
            // .getJackpotInfo splits by ";" and takes Number of the second). REC frame 21: "9775_4_GRAND;5000050.0" beside jpAmt.
            var jackpot = checked(played.JackpotWon + played.Boost);
            frame["jp"] = new JsonArray(PoolKey(played.BetLevel, tier) + ";" + Cc30SlotFrame.Amount(jackpot));
            frame["jpAmt"] = jackpot;
        }

        return frame;
    }

    /// <summary>
    /// An open session as the join's <c>&lt;userId&gt;</c> carries it, which the client reads with the very code that reads a step
    /// (L:9470-9479 _onStateResume calls parseDataPS and parseResumeTree). A session of this version is open in one of two places:
    /// owing a respin of the paid chain, or inside its free round. Both show the spin played last and the standings after it; the
    /// two boards of a mode resume (<c>nMx</c>, <c>fMx</c>) are not sent, because this client takes the board it redraws from the
    /// main matrix (C/T484/FreeGameDirectorModule9775.ts:73, 436-446 _updateTableMatrixResumeGame emits RESUME_TABLE_MATRIX) and
    /// reads the mode pair only where the frame carries it (C/T481/GameDataStore9775v3.ts:39, 164-168).
    /// </summary>
    public JsonObject Resume(Cc30OpenSession open, string userId)
    {
        ArgumentNullException.ThrowIfNull(open);
        var session = GuardianLionsGame.Read(open.State);
        var bet = Bet(session.BetLevel, session.ExtraLevel, open.SessionId);
        var spin = session.Last;
        var free = session.Phase == GuardianLionsPhase.FreeGame;
        var frame = Cc30SlotFrame.ShortHead(ServiceId, open.PublicId, open.Version, null, bet.Id, finished: false);
        frame["s"] = free ? FreeMode : RespinMode;
        frame["ss"] = free ? FreeMode : RespinNormalMode;
        frame["nm"] = free ? FreeMode : RespinMode;
        frame["fm"] = free ? "1:2" : "1";
        Grid(frame, spin);

        // The rows the paid chain stands at. A resume inside the free round tells them as normalBaseRowSizeCurrent, which is what
        // the normal writer's resume script reads first (C/T484/NormalGameWriterModule9775.ts:12-24: 81 takes rowSizeCurrent, every
        // other mode normalBaseRowSizeCurrent first), and rowSizeCurrent as the free board the player is looking at.
        if (free)
        {
            frame["rScr"] = TallBoard;
            frame["nmBrSC"] = session.RowSize;
        }
        else
        {
            frame["rScr"] = session.RowSize;
            if (session.RowSize > ShortBoard)
            {
                frame["rta"] = session.RowSize - ShortBoard;
            }

            frame["rRe"] = 1;
        }

        if (spin.Wins.Count > 0)
        {
            frame["pl"] = Lines(spin, bet);
        }

        if (spin.Free)
        {
            frame["mul"] = spin.Multiplier;
            frame["muliF"] = Badges(spin);
        }

        if (session.Collected > 0)
        {
            frame["tScC"] = session.Collected;
        }

        if (session.FreeTotal > 0)
        {
            frame["fta"] = session.FreeTotal;
        }

        if (session.FreeLeft > 0)
        {
            frame["fRe"] = session.FreeLeft;
        }

        if (session.FreeWonCoins > 0)
        {
            frame["fa"] = bet.Pay(session.FreeWonCoins);
        }

        if (open.Won > 0)
        {
            frame["wat"] = open.Won;
        }

        return frame;
    }

    // ---------------------------------------------------------------------------------------------------------------------------
    // The history's detail (docs/HOP-DONG-SLOT-CC30.md §13): L/T215/slotlib.js:3169-3250 asks for it and maps the item's `result`
    // by the short-to-long table, DEEPLY (T215/sharelib.js:1032-1055 mapObjectKey walks every object it meets), so the step's
    // metaDataDetail is written in the SAME short names a step is; this version's own six are renamed after that, by its own
    // store (C/T488/BetHistoryGameMode9775.ts:49-56 runs mapDataPS over the detail and merges it into the row).
    // ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The steps of the session as its detail lists them (L:3312-3371 _formatScrollData): "index:mode:option". A respin says so and
    /// the slotlib numbers it "respin 1", "respin 2" under the spin it grew from (:3334-3336, <c>isRespin</c>); this version has no
    /// free option, so the third field is 0.
    /// </summary>
    public JsonArray HistoryScroll(Cc30SessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var scroll = new JsonArray();
        foreach (var played in session.Steps)
        {
            scroll.Add(string.Create(CultureInfo.InvariantCulture, $"{played.Version - 1}:{Mode(played.Command)}:0"));
        }

        return scroll;
    }

    /// <summary>The session as its detail opens it (L:3267-3306 _formatSummaryData). A respin is part of the paid game, so what it paid is counted there.</summary>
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
            normal += played.Command == PlayCommand.FreeSpin ? 0 : played.Won;
            free += played.Command == PlayCommand.FreeSpin ? played.Won : 0;
            jackpot += played.JackpotWon + played.Boost;
            total = Math.Max(total, GuardianLionsGame.ReadShown(played.Shown).After.FreeTotal);
            if (played.JackpotTier is { } tier)
            {
                pops.Add(new JsonObject
                {
                    ["id"] = PoolKey(played.BetLevel, tier),
                    ["amt"] = played.JackpotWon + played.Boost,
                });
            }
        }

        var first = session.Steps.Count > 0 ? session.Steps[0] : throw new InvalidOperationException("A session of Sư Tử Hộ Vệ of no step.");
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
    /// A step of the session as its detail shows it: the board it stopped on, the lines it paid, and this version's own reading of
    /// <c>result.metaDataDetail</c> — the rows the board showed, how its reels merged, the panel's multiplier and where it lay, and
    /// the two numbers the mascots are drawn with (C/T488/BetHistoryGameMode9775.ts:49-85, :143-152 updateMascotHistory shows the free
    /// spins won in the paid game and the lion's Scatters in the free round). 🔴 <c>ss</c> rides here as well as on the step, because
    /// a row of mode "respin" is sorted into the paid game by <c>metaDataDetail.subState</c> alone and would otherwise be drawn as a
    /// free spin (L/T307/GameModeHistory.ts:47-50).
    /// </summary>
    public JsonObject? HistoryStep(Cc30SessionRecord session, int index, string userId)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (index < 0 || index >= session.Steps.Count)
        {
            return null;
        }

        var played = session.Steps[index];
        var shown = GuardianLionsGame.ReadShown(played.Shown);
        var bet = Bet(played.BetLevel, played.ExtraLevel, played.SessionId);
        var spin = shown.Spin;
        var detail = new JsonObject
        {
            ["ss"] = shown.Command switch
            {
                PlayCommand.NormalSpin => NormalMode,
                PlayCommand.FreeSpin => FreeMode,
                _ => RespinNormalMode,
            },
            ["rScr"] = spin.RowSize,
            ["rCgRl"] = Groups(spin),
            ["gGbI"] = Gigas(spin),
            ["mul"] = spin.Multiplier,
            ["muliF"] = Badges(spin),
        };
        // 🔴 A free step always carries tScC, even at zero, where a step of the game itself leaves it out: the detail's own mascot
        // reads it as `t.toString()` with nothing in front of it (C/T488/BetHistoryGameMode9775.ts:143-152 updateMascotHistory into
        // C/T485/MascotHistory9775.ts:78-85), so a free spin that collected nothing would throw where the row is drawn. Everything
        // else that reads it does so with a default or a `|| 0` (C/T481/MascotLeft9775.ts:313, ProgressBarManager9775.ts:53-67).
        if (Collected(spin, shown.After) is var collected && (collected > 0 || spin.Free))
        {
            detail["tScC"] = collected;
        }

        if (Awarded(spin, shown.After) is var awarded && awarded > 0)
        {
            detail["fg"] = awarded;
        }

        if (played.JackpotTier is not null)
        {
            detail["jpAmt"] = checked(played.JackpotWon + played.Boost);
        }

        return new JsonObject
        {
            ["mode"] = Mode(shown.Command),
            ["matrixResult"] = Names(spin.Cells),
            ["matrixFormat"] = new JsonArray([.. Format.Select(rows => (JsonNode)rows)]),
            ["betDenom"] = bet.Coin,
            ["totalBetAmount"] = bet.TotalBet,
            ["bettingLines"] = LineCount(spin.RowSize),
            ["paylines"] = Lines(spin, bet),
            ["winAmount"] = played.Won,
            ["result"] = new JsonObject { ["metaDataDetail"] = detail },
        };
    }

    /// <summary>
    /// The board before the lion on the right threw its Wilds and after it: the client shows the reels stopping on <c>mx0</c>, plays
    /// the throw, and reads the lines from <c>mx</c> (C/T481/GameDataStore9775v3.ts:39-58 builds both and merges them). Both ride on
    /// every step, as they do on all 26 of REC's, and the rows of the reels do not: the client has its own TABLE_FORMAT. The two
    /// GigaBlox keys ride with them: <c>rCgRl</c> the groups of merged reels, <c>gGbI</c> their blocks.
    /// </summary>
    private static void Grid(JsonObject frame, GuardianLionsSpin spin)
    {
        frame["mx0"] = Names(spin.Plain);
        frame["mx"] = Names(spin.Cells);
        frame["rCgRl"] = Groups(spin);
        frame["gGbI"] = Gigas(spin);
    }

    /// <summary>
    /// What the step paid and what the session stands at. <c>wa</c> is this step alone without the pool of a pop, <c>wat</c>
    /// everything the session has paid with it, <c>fa</c> the free spins' own total without it, and <c>cfa</c> what this step paid
    /// again — nothing reads <c>cfa</c> in this client (it is named only in the two key tables, L:2785-2787 and T320/MsgKeyMapping
    /// .js:192), and all eleven of REC's carry the step's own <c>wa</c>. <c>mul</c> and <c>muliF</c> are the free round's panel and
    /// the cells wearing it; neither goes out on a spin of the paid chain, which wears no multiplier at all.
    /// </summary>
    private static void Winnings(JsonObject frame, Cc30SlotPlayed played, GuardianLionsSpin spin, GuardianLionsSession session, CoinBet bet)
    {
        if (spin.Free)
        {
            frame["mul"] = spin.Multiplier;
            frame["muliF"] = Badges(spin);
        }

        if (spin.Wins.Count > 0)
        {
            frame["pl"] = Lines(spin, bet);
        }

        if (played.Won > 0)
        {
            frame["cfa"] = played.Won;
            frame["wa"] = played.Won;
        }

        if (played.SessionWon > 0)
        {
            frame["wat"] = played.SessionWon;
        }

        if (session.FreeLeft > 0)
        {
            frame["fRe"] = session.FreeLeft;
        }

        if (session.FreeTotal > 0)
        {
            frame["fta"] = session.FreeTotal;
        }

        if (session.FreeWonCoins > 0)
        {
            frame["fa"] = bet.Pay(session.FreeWonCoins);
        }

        if (Banner(played.Won, bet) is { } banner)
        {
            frame["wt"] = banner;
            frame["bwa"] = played.Won;
        }
    }

    /// <summary>
    /// The big win's tier, by what the step paid in total bets, or null for a step under <see cref="BigWin"/> of them. REC frame 21
    /// pays 9.25 total bets beside a GRAND of a thousand and names no banner, so the pool is not counted here either.
    /// </summary>
    private static string? Banner(long won, CoinBet bet) => won switch
    {
        _ when won >= checked(bet.TotalBet * SuperWin) => "SUPER",
        _ when won >= checked(bet.TotalBet * MegaWin) => "MEGA",
        _ when won >= checked(bet.TotalBet * BigWin) => "BIG",
        _ => null,
    };

    /// <summary>
    /// What the lion on the left holds after this step (<c>tScC</c>). In the paid chain it counts every Scatter the chain has shown;
    /// the step that ends the chain owing a free round shows the same count, which the round is then given as its spins and which the
    /// lion is emptied of before the round's first spin (REC frame 0: tScC 5 beside fg 5 and fta 5, frame 1: no tScC at all).
    /// </summary>
    private static int Collected(GuardianLionsSpin spin, GuardianLionsSession session) =>
        !spin.Free && session.Phase == GuardianLionsPhase.FreeGame ? session.FreeTotal : session.Collected;

    /// <summary>
    /// The free spins this step won (<c>fg</c>): the whole round on the paid step that opens it, and one for each Scatter a free spin
    /// shows (REC frames 2, 5, 7, 11, 12, 17 and 21 against their own Scatters).
    /// </summary>
    private static int Awarded(GuardianLionsSpin spin, GuardianLionsSession session) =>
        spin.Free ? spin.Scatters : session.Phase == GuardianLionsPhase.FreeGame ? session.FreeTotal : 0;

    /// <summary>
    /// The groups of merged reels (<c>rCgRl</c>): the reels of each, joined by ";", the groups by "," — the client splits it exactly
    /// so and marks every reel it names as merged, whatever the group's size (C/T481/GameDataStore9775.ts:520-536 parseGigaReels,
    /// :558-569 applyGigaReelsToMap), which is why a lone reel is never named here.
    /// </summary>
    private static string Groups(GuardianLionsSpin spin) => string.Join(
        ',',
        GuardianLionsReels.GroupsOf(spin.Blocks).Select(group => string.Join(';', Enumerable.Range(group.Reel, group.Width))));

    /// <summary>
    /// The blocks of those groups (<c>gGbI</c>): "symbol:cell;cell;…" a block, joined by "," — the client reads each block's corners
    /// off the cells it names (C/T481/GameDataStore9775.ts:463-516 parseGigaBloxInfo and findMinMaxRowGiga). Only a block two reels
    /// wide or more is named: a lone reel's band is drawn as its own symbols.
    /// </summary>
    private static string Gigas(GuardianLionsSpin spin) => string.Join(
        ',',
        spin.Blocks
            .Where(block => block.IsGiga)
            .Select(block => string.Create(
                CultureInfo.InvariantCulture,
                $"{NameOf(spin.Cells[block.CellsOf()[0]])}:{string.Join(';', block.CellsOf())}")));

    /// <summary>
    /// The cells wearing the panel's multiplier and what each is worth (<c>muliF</c>, "cell:multiplier" joined by ","): every badged
    /// cell carries the same number, the panel's (REC frame 1, "8:2,16:2,9:2,17:2,36:2,45:2" beside mul 2). Empty outside the free
    /// round, where the panel does not run at all.
    /// </summary>
    private static string Badges(GuardianLionsSpin spin) => string.Join(
        ',',
        spin.Badges.Select(cell => string.Create(CultureInfo.InvariantCulture, $"{cell}:{spin.Multiplier}")));

    /// <summary>
    /// The lines that paid, as the client parses them (L:8980-8996 convertPayLine): the line's number from 1, how many reels the run
    /// took, the money with four decimals, the symbol, and 🔴 the multiplier THAT LINE carries — not the panel's. A badge multiplies
    /// only the line whose run crosses it, so one step may pay some lines at ×5 and others at ×1 (REC frame 3, lines 4 and 10 of the
    /// same step; frame 24 pays at ×1 under a panel of ×10). The money already carries it.
    /// </summary>
    private static JsonArray Lines(GuardianLionsSpin spin, CoinBet bet)
    {
        var table = LinesOf(spin.RowSize);
        var badged = new HashSet<int>(spin.Badges);
        var lines = new JsonArray();
        foreach (var win in spin.Wins)
        {
            var on = false;
            foreach (var cell in table.Lit(win))
            {
                on |= badged.Contains(cell);
            }

            lines.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"{win.Line};{win.Run};{Cc30SlotFrame.Decimals4(bet.Pay(win.Coins))};{NameOf(win.Symbol)};{(on ? spin.Multiplier : 1)}"));
        }

        return lines;
    }

    /// <summary>What the detail's list and each of its steps call the mode they played (L:3312-3371 knows "normal", "respin" and "free").</summary>
    private static string Mode(PlayCommand command) => command switch
    {
        PlayCommand.NormalSpin => "normal",
        PlayCommand.FreeSpin => "free",
        _ => "respin",
    };

    private static CoinBet Bet(int betLevel, int extraLevel, long sessionId) =>
        GuardianLionsGame.Ladder.At(betLevel, extraLevel)
        ?? throw new InvalidOperationException($"Session {sessionId} is of no bet of Sư Tử Hộ Vệ.");

    /// <summary>A pool's key as this version's client reads it: the family's own, one pool a bet level, asked through the interface so the two can never drift.</summary>
    private string PoolKey(int betLevel, JackpotTier tier) => ((ICc30SlotFrames)this).PoolKeyOf(betLevel, tier);

    private static JsonArray Names(IReadOnlyList<short> cells) => new([.. cells.Select(cell => (JsonNode)NameOf(cell))]);
}
