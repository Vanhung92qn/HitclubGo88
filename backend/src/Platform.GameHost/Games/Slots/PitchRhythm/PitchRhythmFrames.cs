using System.Globalization;
using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Games.Slots.PitchRhythm;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.Infrastructure.Games.Slots.Cc30;
using static Games.Slots.PitchRhythm.PitchRhythmSymbols;

namespace Platform.GameHost.Games.Slots.PitchRhythm;

/// <summary>
/// Nhịp Điệu Sân Cỏ's frames, key for key as the recorded server sent them (ktek_slotv3_9710/_frompack/9710-Tutorials-VND.json, called
/// REC below: ten steps of one trial session, a paid spin and nine free spins; docs/cong/go88/HOP-DONG-NHIP-DIEU-SAN-CO.md). Its client
/// has USE_SHORT_PARAM, so every name is the short one, a boolean is "T" or "F", and a step rides flat — not under the service and a
/// <c>data</c> (<see cref="Cc30SlotDialect.Short"/>; slotlib.js:7931 reads <c>e.data</c> itself when the flag is set, and the tutorial
/// file's own <c>{service:{data}}</c> wrapper is unwrapped before that, :7686). A key the recording leaves out is left out:
/// <c>pl</c> without a win, <c>wa</c>, <c>wat</c>, <c>fa</c>, <c>iCa</c> and <c>fRe</c> at zero, <c>wFi</c> on a paid spin no Mascot
/// landed on, <c>pCL</c> on the spin that opens the free round, and <c>uId</c> and <c>stateType</c>, which no step of the recording has.
/// C = ktek_slotv3_9710/scripts, L = assets/scripts (the client's shared slotlib).
/// </summary>
internal sealed class PitchRhythmFrames : ICc30SlotFrames
{
    /// <summary>GameConfig9710.ts:13 GAME_ID, which is the cc30 service the frames carry (<c>sId</c>).</summary>
    public const string ServiceId = "9710";

    /// <summary>GameConfig9710.ts:17 JP_PREFIX_EVENT: what the client strips off a pool's key before reading the rest (L/T322/Jackpot.ts:117-120).</summary>
    public const string Prefix = ServiceId + "_";

    /// <summary>
    /// The join's <c>ed</c>, which the client splits by "#" into <c>key:value</c> and reads <c>bw</c> of
    /// (L/T215/slotlib.js:3916-3938 parseExtendData, parseBigwinConfig splitting it by ";"): the three rates of the big win, in TOTAL
    /// BETS, which its effect counts up through (L/T290/WinEffectModule.ts:68-73 takes [1] for MEGA and [2] for SUPER;
    /// C/T492/WinEffectModule9710.ts:294-301 takes the level itself from the server's <c>wt</c> and the rates as the count-up's stages).
    /// The only set that fits all four of the recording's steps: 6.6 total bets no banner, 47 BIG, 136.5 SUPER, 415 SUPER.
    /// </summary>
    public static readonly string ExtendData = string.Create(
        CultureInfo.InvariantCulture,
        $"bw:{BigWin};{MegaWin};{SuperWin}");

    /// <summary>What a step must pay, in total bets, for the big-win banner to play at all.</summary>
    public const int BigWin = 10;

    /// <summary>What it must pay for MEGA, and for SUPER.</summary>
    public const int MegaWin = 50;

    /// <inheritdoc cref="MegaWin"/>
    public const int SuperWin = 100;

    /// <summary>GameConfig9710.ts:14 TABLE_FORMAT: the rows of each reel, which the history's grid carries (a step does not: the client knows its own).</summary>
    private static readonly int[] Format = [Rows, Rows, Rows, Rows, Rows];

    /// <summary>The paid spin's mode, and the free round's (REC: <c>s</c> and <c>ss</c> 1 on the paid spin, 2 on every free spin).</summary>
    private const int NormalMode = 1;

    private const int FreeMode = 2;

    public string PoolPrefix => Prefix;

    /// <summary>
    /// The twenty fixed lines, which the history's row shows in its own cell: the version pays lines, not ways
    /// (PaylineConfig9710.ts:11 PAYLINE_TYPE Lines, GameConfig9710.ts:15 LINE_NUMBER 20).
    /// </summary>
    JsonNode? ICc30SlotFrames.BettingLines => JsonValue.Create(LineRows.Count);

    /// <summary>
    /// The join's <c>exD</c>: the bet levels (<c>mb</c>, keyed by the first character of each entry, L/T215/slotlib.js:9397-9410 reading
    /// <c>mBet</c> after the renaming) and the big win's rates (<c>ed</c>). The scatter bar the player carries is NOT told here — the
    /// client keeps its own count of it by bet and fills it from the frames of each spin (C/T494/NormalGameDirectorModule9710.js:300-320),
    /// so a level it has not played this visit draws empty until its next spin says otherwise.
    /// </summary>
    JsonObject ICc30SlotFrames.Extend(Cc30SlotCarries carries) => new()
    {
        ["mb"] = Cc30SlotFrame.Ladder([.. PitchRhythmGame.Ladder.All.Select(bet => bet.TotalBet)]),
        ["ed"] = ExtendData,
    };

    public JsonObject Step(Cc30SlotPlayed played, string userId)
    {
        ArgumentNullException.ThrowIfNull(played);
        var shown = PitchRhythmGame.ReadShown(played.Shown);
        var bet = PitchRhythmGame.Ladder.At(played.BetLevel, played.ExtraLevel)
            ?? throw new InvalidOperationException($"Session {played.SessionId} is of no bet of Nhịp Điệu Sân Cỏ.");
        var spin = shown.Spin;
        var session = shown.After;
        var frame = Cc30SlotFrame.ShortHead(ServiceId, played.PublicId, played.Version, played.CommandId, played.BetId, played.Finished);

        // The mode of this step, and the one the client goes to next: 1 is the paid game, 2 the free round. fm is the tree a resume
        // walks (L:3826-3846 parseResumeTree splits it by ":"), which is "1" on the paid spin and once the session is over, and "1:2"
        // while the round runs (REC steps 1-8 against steps 0 and 9).
        var mode = spin.Free ? FreeMode : NormalMode;
        frame["s"] = mode;
        frame["ss"] = mode;
        frame["nm"] = played.Finished ? NormalMode : FreeMode;
        frame["fm"] = spin.Free && !played.Finished ? "1:2" : "1";
        Grid(frame, spin);
        Winnings(frame, played, spin, session, bet);
        if (spin.OpensFreeGame)
        {
            frame["fg"] = PitchRhythmSpin.FreeSpins;
        }
        else if (spin.Retriggers)
        {
            frame["fg"] = PitchRhythmSpin.Retrigger;
        }

        // The bar, as the client draws it: the points standing on it AFTER this spin, the fifth included — it lights the fifth ball,
        // shows the bar full and clears it itself before the next spin stops (C/T501/ScatterProgressModule9710.ts:24-46;
        // C/T494/NormalGameWriterModule9710.ts:21-25 runs _playTriggerScatterProgress at the next spin's pre-stop). The spin that opens
        // the free round sends none, and the client skips the bar on it (C/T494/BaseDirectorModule9710.ts:32).
        if (!spin.Free && !spin.OpensFreeGame)
        {
            frame["pCL"] = session.Bar;
        }

        if (played.JackpotTier is { } tier)
        {
            // What the pool held and what the house added, as one entry of a list whose LAST the client reads
            // (C/T491/GameDataStore9710 by way of L GameDataStore.getJackpotInfo: it splits by ";" and takes Number of the second).
            var jackpot = checked(played.JackpotWon + played.Boost);
            frame["jp"] = new JsonArray(PoolKey(played.BetLevel, tier) + ";" + Cc30SlotFrame.Amount(jackpot));
            frame["jpAmt"] = jackpot;
        }

        return frame;
    }

    /// <summary>
    /// An open session as the join's <c>&lt;userId&gt;</c> carries it, which the client reads with the very code that reads a step
    /// (L:9470-9479 _onStateResume calls parseDataPS and parseResumeTree): a session of this version is only ever open inside its free
    /// round, so the resume shows the free spin played last — or the paid spin, when the round has had none — and the round's standings.
    /// </summary>
    public JsonObject Resume(Cc30OpenSession open, string userId)
    {
        ArgumentNullException.ThrowIfNull(open);
        var session = PitchRhythmGame.Read(open.State);
        var bet = PitchRhythmGame.Ladder.At(session.BetLevel, session.ExtraLevel)
            ?? throw new InvalidOperationException($"Session {open.SessionId} is of no bet of Nhịp Điệu Sân Cỏ.");
        var spin = session.LastFree ?? session.Paid;
        var frame = Cc30SlotFrame.ShortHead(ServiceId, open.PublicId, open.Version, null, bet.Id, finished: false);
        frame["s"] = FreeMode;
        frame["ss"] = FreeMode;
        frame["nm"] = FreeMode;
        frame["fm"] = "1:2";
        Grid(frame, spin);
        // The two boards a resume names besides the one it shows. C/T494/NormalGameDirectorModule9710.js:254-256 reads nMx UNGUARDED
        // (`normalGameMatrix.indexOf("K1")`) the moment the normal mode hands the round over, so a resume without it throws inside the
        // director's own catch (L:4947-4951 swallows it) and the free round never starts again: the player is left on a dead board.
        // The free mode then prefers fMx over nMx to stand the Mascots back up (C/T494/FreeGameDirectorModule9710.ts:144-170
        // syncResumeTable), so fMx goes out only once a free spin has played — before that the board shown IS the paid one.
        frame["nMx"] = Names(session.Paid.Matrix);
        if (session.LastFree is not null)
        {
            frame["fMx"] = Names(session.LastFree.Matrix);
        }

        frame["wFi"] = WildInfo(session.Levels);
        frame["fta"] = session.FreeTotal;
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

        frame["pCL"] = session.Bar;
        return frame;
    }

    // ---------------------------------------------------------------------------------------------------------------------------
    // The history's detail (docs/HOP-DONG-SLOT-CC30.md §13): L/T215/slotlib.js:3169-3250 asks for it and maps the item's `result` by the
    // short-to-long table, L/T307/BetHistoryGameMode.ts and C/T500/BetHistoryGameMode9710.ts draw it.
    // ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The steps of the session as its detail lists them (L:3312-3371 _formatScrollData): "index:mode:option", and nothing more — the
    /// client reads those three fields alone and numbers the free tabs itself. The paid spin is "normal" and every free spin "free";
    /// this version has no free option, so the third field is 0.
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
            total = Math.Max(total, PitchRhythmGame.ReadShown(played.Shown).After.FreeTotal);
            if (played.JackpotTier is { } tier)
            {
                pops.Add(new JsonObject
                {
                    ["id"] = PoolKey(played.BetLevel, tier),
                    ["amt"] = played.JackpotWon + played.Boost,
                });
            }
        }

        var first = session.Steps.Count > 0 ? session.Steps[0] : throw new InvalidOperationException("A session of Nhịp Điệu Sân Cỏ of no step.");
        var bet = PitchRhythmGame.Ladder.At(first.BetLevel, first.ExtraLevel)
            ?? throw new InvalidOperationException($"Session {first.SessionId} is of no bet of Nhịp Điệu Sân Cỏ.");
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
    /// A step of the session as its detail shows it: the grid it stopped on, the lines it paid, and this version's own two readings of
    /// its <c>result.metaDataDetail</c> — the scatter bar on a paid step, the Mascots' standings on a free one
    /// (C/T500/BetHistoryGameMode9710.ts:106-127 updateProgressBar). <c>wFi</c> rides on EVERY step, free or paid, because
    /// updateWildInfo (:129-137) splits it whatever the mode. The step tells no jackpot: this client's detail highlights the symbols of
    /// a win and reads no pool from the server (L/T307/BetHistoryGameMode.ts:232-238), and the session's summary carries what it paid.
    /// </summary>
    public JsonObject? HistoryStep(Cc30SessionRecord session, int index, string userId)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (index < 0 || index >= session.Steps.Count)
        {
            return null;
        }

        var played = session.Steps[index];
        var shown = PitchRhythmGame.ReadShown(played.Shown);
        var bet = PitchRhythmGame.Ladder.At(played.BetLevel, played.ExtraLevel)
            ?? throw new InvalidOperationException($"Session {played.SessionId} is of no bet of Nhịp Điệu Sân Cỏ.");
        var spin = shown.Spin;
        return new JsonObject
        {
            ["mode"] = spin.Free ? "free" : "normal",
            ["matrixResult"] = Names(spin.Matrix),
            ["matrixFormat"] = Rows4(),
            ["betDenom"] = bet.Coin,
            ["totalBetAmount"] = bet.TotalBet,
            ["bettingLines"] = LineRows.Count,
            ["paylines"] = Lines(spin, bet),
            ["winAmount"] = played.Won,
            ["result"] = new JsonObject
            {
                ["metaDataDetail"] = new JsonObject
                {
                    ["pCL"] = shown.After.Bar,
                    ["wFi"] = WildInfo(spin.Levels),
                },
            },
        };
    }

    /// <summary>
    /// The grid before and after Clutch's sub wilds: <c>mx0</c> is the cells with the Mascot Wilds filling their reels, which the client
    /// shows first, and <c>mx</c> the same with the sub wilds laid on, which the lines are read from (REC step 3 and step 9 differ in
    /// exactly those cells). Both ride on every step, and the rows of the reels do not: the client has its own TABLE_FORMAT.
    /// </summary>
    private static void Grid(JsonObject frame, PitchRhythmSpin spin)
    {
        frame["mx0"] = Names(spin.Expanded);
        frame["mx"] = Names(spin.Matrix);
    }

    /// <summary>
    /// What the step paid and what the session stands at. <c>mul</c> rides on every step, 1 when Maple did not land; <c>wa</c> is this
    /// step alone without the pool of a pop, <c>wat</c> everything the session has paid with it, <c>fa</c> the free spins' own total,
    /// <c>iCa</c> Zayu's hot bonus, which <c>wa</c> already counts. <c>wFi</c> goes out on every free step and on a paid step a Mascot
    /// landed on — the client reads it unguarded as soon as the grid shows K2 (C/T491/GameDataStore9710.ts:29-31). <c>wt</c> and
    /// <c>bwa</c> are the banner the client plays, which the server names (L GameDataStore.isBigWin takes both to be set).
    /// </summary>
    private static void Winnings(JsonObject frame, Cc30SlotPlayed played, PitchRhythmSpin step, PitchRhythmSession session, CoinBet bet)
    {
        frame["mul"] = step.Multiplier;
        if (step.Wins.Count > 0)
        {
            frame["pl"] = Lines(step, bet);
        }

        if (step.CashCoins > 0)
        {
            frame["iCa"] = bet.Pay(step.CashCoins);
        }

        if (played.Won > 0)
        {
            frame["wa"] = played.Won;
        }

        if (played.SessionWon > 0)
        {
            frame["wat"] = played.SessionWon;
        }

        if (session.FreeWonCoins > 0)
        {
            frame["fa"] = bet.Pay(session.FreeWonCoins);
        }

        if (session.FreeTotal > 0)
        {
            frame["fta"] = session.FreeTotal;
        }

        if (session.FreeLeft > 0)
        {
            frame["fRe"] = session.FreeLeft;
        }

        if (step.Free || step.Landed(Maple) || step.Landed(Zayu) || step.Landed(Clutch))
        {
            frame["wFi"] = WildInfo(step.Levels);
        }

        if (Banner(played.Won, bet) is { } banner)
        {
            frame["wt"] = banner;
            frame["bwa"] = played.Won;
        }
    }

    /// <summary>
    /// The big win's tier, by what the step paid in total bets, or null for a step under <see cref="BigWin"/> of them: the pop's pool is
    /// not counted, as REC step 9 has it (<c>bwa</c> 41,510,000 beside a <c>jpAmt</c> of 50,001,000).
    /// </summary>
    private static string? Banner(long won, CoinBet bet) => won switch
    {
        _ when won >= checked(bet.TotalBet * SuperWin) => "SUPER",
        _ when won >= checked(bet.TotalBet * MegaWin) => "MEGA",
        _ when won >= checked(bet.TotalBet * BigWin) => "BIG",
        _ => null,
    };

    /// <summary>
    /// Where the three Mascots stand and what they are worth there (<c>wFi</c>, REC "K1:1:3;K2:1:3;K3:0:1"): the code, the level, and
    /// the function of that level — Maple's multiplier, Zayu's hot bonus in total bets, Clutch's sub wilds. All three are told on every
    /// frame that tells any, a Mascot at 0 included, which is how the client fills its three bars
    /// (C/T500/BetHistoryGameMode9710.ts:112-127) and reads a badge beside a wild (:129-137).
    /// </summary>
    private static string WildInfo(MascotLevels levels) => string.Create(
        CultureInfo.InvariantCulture,
        $"{NameOf(Maple)}:{levels.Maple}:{PitchRhythmSpin.MapleMultipliers[levels.Maple]};{NameOf(Zayu)}:{levels.Zayu}:{PitchRhythmSpin.ZayuTotalBets[levels.Zayu]};{NameOf(Clutch)}:{levels.Clutch}:{PitchRhythmSpin.ClutchSubWilds[levels.Clutch]}");

    /// <summary>
    /// A pool's key as this version's client reads it: the family's own, one pool a bet level, asked through the interface so the two
    /// can never drift (<see cref="ICc30SlotFrames.PoolKeyOf"/>).
    /// </summary>
    private string PoolKey(int betLevel, JackpotTier tier) => ((ICc30SlotFrames)this).PoolKeyOf(betLevel, tier);

    private static JsonArray Rows4() => new([.. Format.Select(rows => (JsonNode)rows)]);

    private static JsonArray Names(IReadOnlyList<short> cells) => new([.. cells.Select(cell => (JsonNode)NameOf(cell))]);

    /// <summary>
    /// The lines that paid, as the client parses them (L/T215/slotlib.js:8980-8996 convertPayLine): the line's number from 1, how many
    /// reels the run took, the money with four decimals, the symbol — the Mascot Wild's own code where the run is the wilds' own — and
    /// the multiplier the money already carries, with one decimal.
    /// </summary>
    private static JsonArray Lines(PitchRhythmSpin spin, CoinBet bet) =>
        new([.. spin.Wins.Select(win => (JsonNode)string.Create(
            CultureInfo.InvariantCulture,
            $"{win.Line};{win.Run};{Cc30SlotFrame.Decimals4(bet.Pay(checked(win.Coins * spin.Multiplier)))};{NameOf(win.Symbol)};{spin.Multiplier}.0"))]);
}
