using System.Globalization;
using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Games.Slots.SacXuanChoTet;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Protocol.Slots;
using static Games.Slots.SacXuanChoTet.SacXuanChoTetSymbols;

namespace Platform.GameHost.Games.Slots.SacXuanChoTet;

/// <summary>
/// Sắc Xuân Chợ Tết's frames, key for key as the recorded server sent them (ktek_slot_9906/_frompack/TutorialData9906.json,
/// called TDATA below — one session of 17 steps at bet "70", the free game from its first spin to its last;
/// docs/cong/go88/HOP-DONG-SAC-XUAN-CHO-TET.md). Its client HAS USE_SHORT_PARAM (Config9906.js:146), so every name the family
/// shares is the short one and a step rides flat (<see cref="Cc30SlotDialect.Short"/>); TDATA's own
/// <c>{"9906": {"data": …}}</c> wrapper is the tutorial file's, not the wire's — the recordings of the LONG-key versions carry
/// it too (ktek_slot_9987/_frompack/TutorialData9987.json, whose keys are <c>serviceId</c> and <c>commandId</c>).
///
/// A boolean is "T"/"F", and a key the recording leaves out is left out: <c>wa</c>, <c>wat</c>, <c>ltwa</c>, <c>rtwa</c> and
/// <c>fRe</c> at zero, <c>rRe</c> with no fall owed, <c>fa</c> on a step of a fall. K = ktek_slot_9906/scripts.
/// </summary>
internal sealed class SacXuanChoTetFrames : ICc30SlotFrames
{
    public const string ServiceId = "9906";

    /// <summary>Config9906.js:86 JP_PREFIX_EVENT: what the client strips off a pool's key before reading the rest.</summary>
    public const string Prefix = ServiceId + "_";

    /// <summary>
    /// The chain totals, in bets, at which a win is called BIG, MEGA and SUPER. TDATA v10 names a chain of 26.88 bets "BIG"
    /// and carries the three as <c>bwc</c> "20,50,80"; the join is told them as well, in the <c>ed</c> the shared join reads
    /// (T310/Director.js:308-317 splits <c>eData</c> on "#" and takes the part holding "bw").
    /// </summary>
    private static readonly (int Bets, string Name)[] WinTypes = [(80, "SUPER"), (50, "MEGA"), (20, "BIG")];

    /// <summary>Those same three as the join's <c>ed</c> carries them.</summary>
    public const string BigWins = "bw:20;50;80";

    /// <summary>And as a step's own <c>bwc</c> carries them (TDATA v10): commas, not semicolons.</summary>
    public const string BigWinConfig = "20,50,80";

    public string PoolPrefix => Prefix;

    /// <summary>
    /// The join's <c>exD</c>: the seven bet levels (<c>mb</c>, which Director.js:325-330 keys by the FIRST CHARACTER of each
    /// entry) and the big-win thresholds (<c>ed</c>). This version carries nothing from one session to the next, and its one
    /// extra level (Config9906.js:88 <c>EXTRA_BET_STEPS: [0]</c>, the key "0") costs nothing, so it is not offered.
    /// </summary>
    JsonObject ICc30SlotFrames.Extend(Cc30SlotCarries carries) => new()
    {
        ["mb"] = Cc30SlotFrame.Ladder([.. SacXuanChoTetGame.Ladder.All.Select(bet => bet.TotalBet)]),
        ["ed"] = BigWins,
    };

    public JsonObject Step(Cc30SlotPlayed played, string userId)
    {
        ArgumentNullException.ThrowIfNull(played);
        var shown = SacXuanChoTetGame.ReadShown(played.Shown);
        var bet = Bet(played.BetLevel, played.ExtraLevel, played.SessionId);
        var session = shown.After;
        var board = shown.Board;
        var frame = Cc30SlotFrame.ShortHead(ServiceId, played.PublicId, played.Version, played.CommandId, played.BetId, played.Finished);

        // 🔴 s is sent on every step and ss ONLY on a step of a fall (TDATA: v5, v8, v9, v10, v13, v14 alone carry it).
        // K/T544/MainGameWriter9906.js:140-147 makeScriptResultReceive reads `isDropSymbols: subState >= 1`, so a FRESH spin
        // given an ss would drop its symbols into place instead of spinning its reels. 81 and 82 are the client's own names
        // (Config9906.js:164-170 CURRENT_GAME_STATE RESPIN_NORMAL 81, RESPIN_FREE 82); the recorded session is one long free
        // game, so it shows 82 and never 81.
        var respin = shown.Command == PlayCommand.Respin;
        frame["s"] = respin ? 8 : shown.Free ? 2 : 1;
        if (respin)
        {
            frame["ss"] = shown.Free ? 82 : 81;
        }

        frame["mx"] = Names(board.Cells);
        frame["lmul"] = board.LeftMultiply;
        frame["rmul"] = board.RightMultiply;

        if (board.Left.Count > 0)
        {
            frame["pl"] = Lines(board.Left, board, bet);
            frame["ltwa"] = bet.Pay(board.LeftCoins);
        }

        if (board.Right.Count > 0)
        {
            frame["rpl"] = Lines(board.Right, board, bet);
            frame["rtwa"] = bet.Pay(board.RightCoins);
        }

        var won = bet.Pay(board.WonCoins);
        if (won > 0)
        {
            frame["wa"] = won;
        }

        if (played.SessionWon > 0)
        {
            frame["wat"] = played.SessionWon;
        }

        // 🔴 The client opens the free game on the step that ENDS the paid spin, and out of that frame alone: with a fall owed it plays
        // the fall and looks no further (K/T544/MainGameWriter9906.js:189-262 makeScriptShowResults), and it keeps nothing of the frame
        // before (DataStore9906.js formatData puts each one in playSession whole). So the award goes out with the spin that won it and,
        // when that spin fell, again with the last of its falls. Without it the client closed the round on a session that waited for fg,
        // and every spin after was refused (28/12). A retrigger inside the free game needs none of this: that writer reads fRe.
        var endsPaidSpin = !shown.Free && !board.Cascades;
        var awarded = endsPaidSpin ? session.FreeTotal : shown.FreeAwarded;
        if (awarded > 0)
        {
            frame["fg"] = awarded;

            // The free game's own multipliers go out with the spin that OPENS it, and never again (TDATA v1 alone has them):
            // K/T544/FreeGameWriter9906.js:28-42 resumes the free game at `freeLeftMultiply || 2`.
            if (!shown.Free)
            {
                frame["flmul"] = session.FreeLeftMultiply;
                frame["frmul"] = session.FreeRightMultiply;
            }
        }

        if (session.FreeLeft > 0)
        {
            frame["fRe"] = session.FreeLeft;
        }

        if (session.FreeTotal > 0)
        {
            frame["fta"] = session.FreeTotal;
        }

        // fa counts the free SPINS alone and a step of a fall carries none of it (TDATA: v5, v8, v9, v10, v13 and v14 leave it
        // out while v4, v6, v7, v11, v12 and v15 to v17 carry the running total). What the falls paid is its own running
        // total, fra inside the free game and nra outside it (DataStore9906.js:37-38 respinFreeGameWinAmount,
        // respinNormalGameWinAmount) — and that one IS carried on every step once it is not zero (TDATA v8 onwards).
        if (!respin && session.FreeWonCoins > 0)
        {
            frame["fa"] = bet.Pay(session.FreeWonCoins);
        }

        if (session.FreeRespinWonCoins > 0)
        {
            frame["fra"] = bet.Pay(session.FreeRespinWonCoins);
        }

        if (session.NormalRespinWonCoins > 0)
        {
            frame["nra"] = bet.Pay(session.NormalRespinWonCoins);
        }

        // cfa is the whole of the fall in play — the spin that began it and every step since — and goes out on the steps of
        // the fall alone (TDATA v5 19,200,000 for v4's win, v8 25,440,000 for v7's and v8's).
        if (respin && session.ChainWonCoins > 0)
        {
            frame["cfa"] = bet.Pay(session.ChainWonCoins);
        }

        if (board.Cascades)
        {
            frame["rRe"] = 1;
        }

        if (session.Respins > 0)
        {
            frame["rta"] = session.Respins;
        }

        // The name of the win comes when the fall is over and the whole of it is big enough (TDATA v10, the only one).
        if (!board.Cascades && Named(session.ChainWonCoins) is { } name)
        {
            frame["wt"] = name;
            frame["bwc"] = BigWinConfig;
            frame["bwa"] = bet.Pay(session.ChainWonCoins);
        }

        if (played.JackpotTier is { } tier)
        {
            // The pool alone, and no second number: this version gives the house no part in a pop, and TDATA v15 is the proof
            // — wat rises by exactly the 800,010,000 the key names.
            frame["jp"] = new JsonArray(
                (JsonNode)string.Create(
                    CultureInfo.InvariantCulture,
                    $"{((ICc30SlotFrames)this).PoolKeyOf(played.BetLevel, tier)};{played.JackpotWon.ToString("0.0", CultureInfo.InvariantCulture)}"));
        }

        return frame;
    }

    /// <summary>
    /// An open session as the join's <c>&lt;userId&gt;</c> carries it. The two writers read it differently and both are served:
    /// K/T544/MainGameWriter9906.js:9-36 makeScriptResume draws <c>nMx</c> and, when a fall is owed, <c>rMx</c> over it with the
    /// wins of the board it falls from (<c>rLn</c>, <c>rrLn</c>); K/T544/FreeGameWriter9906.js:10-42 draws <c>mx</c> and resumes
    /// the free game at <c>flmul</c>/<c>frmul</c>.
    /// </summary>
    public JsonObject Resume(Cc30OpenSession open, string userId)
    {
        ArgumentNullException.ThrowIfNull(open);
        var session = SacXuanChoTetGame.Read(open.State);
        var bet = Bet(open.BetLevel, open.ExtraLevel, open.SessionId);
        var frame = Cc30SlotFrame.ShortHead(ServiceId, open.PublicId, open.Version, null, bet.Id, finished: false);
        var respin = session.Phase == SacXuanChoTetPhase.Respin;
        frame["s"] = respin ? 8 : session.Free ? 2 : 1;
        if (respin)
        {
            frame["ss"] = session.Free ? 82 : 81;
        }

        frame["mx"] = Names(session.Cells);
        frame["nMx"] = Names(session.Paid);

        // The board as it stands reads the same way it did when it was played, so the resumed client shows the same wins and
        // the same multipliers it would have shown.
        var board = SacXuanChoTetGame.Board(session.Cells, session.Free ? session : null, respin ? session.Fell : null);
        frame["lmul"] = board.LeftMultiply;
        frame["rmul"] = board.RightMultiply;
        if (session.Free)
        {
            frame["flmul"] = session.FreeLeftMultiply;
            frame["frmul"] = session.FreeRightMultiply;
        }

        if (respin)
        {
            frame["rMx"] = Names(session.Cells);
            if (board.Left.Count > 0)
            {
                frame["rLn"] = Lines(board.Left, board, bet);
            }

            if (board.Right.Count > 0)
            {
                frame["rrLn"] = Lines(board.Right, board, bet);
            }

            frame["rRe"] = 1;
        }

        if (open.Won > 0)
        {
            frame["wat"] = open.Won;
        }

        if (session.FreeTotal > 0)
        {
            frame["fta"] = session.FreeTotal;
            if (session.FreeLeft > 0)
            {
                frame["fRe"] = session.FreeLeft;
            }

            if (session.FreeWonCoins > 0)
            {
                frame["fa"] = bet.Pay(session.FreeWonCoins);
            }
        }

        if (session.FreeRespinWonCoins > 0)
        {
            frame["fra"] = bet.Pay(session.FreeRespinWonCoins);
        }

        if (session.NormalRespinWonCoins > 0)
        {
            frame["nra"] = bet.Pay(session.NormalRespinWonCoins);
        }

        if (session.Respins > 0)
        {
            frame["rta"] = session.Respins;
        }

        return frame;
    }

    // ---------------------------------------------------------------------------------------------------------------------------
    // The history's detail (docs/HOP-DONG-SLOT-CC30.md §13).
    // ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The steps of the session as its detail lists them: "index:mode:option:…", the index the one …Details is asked with. A
    /// step of a fall is named "respin" so the list folds it into the spin it belongs to and names it "Normal Respin (n)" or
    /// "Free Respin (n)" by the <c>subState</c> the step itself carries (K/T547/BetDetailHistory9906.js:57-86, :114-120).
    /// </summary>
    public JsonArray HistoryScroll(Cc30SessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var scroll = new JsonArray();
        foreach (var played in session.Steps)
        {
            var shown = SacXuanChoTetGame.ReadShown(played.Shown);
            var mode = played.Command switch
            {
                PlayCommand.Respin => "respin",
                PlayCommand.FreeSpin when shown.Free => "free",
                _ => "normal",
            };
            scroll.Add(string.Create(CultureInfo.InvariantCulture, $"{played.Version - 1}:{mode}:0:0:0:{(played.JackpotTier is null ? 0 : 1)}"));
        }

        return scroll;
    }

    /// <summary>The session as its detail opens it (K/T547/SlotHistorySummary9906.js:35-52 reads these five).</summary>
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
            var shown = SacXuanChoTetGame.ReadShown(played.Shown);
            if (shown.Free)
            {
                free += played.Won;
            }
            else
            {
                normal += played.Won;
            }

            jackpot += played.JackpotWon + played.Boost;
            total = Math.Max(total, shown.After.FreeTotal);
            if (played.JackpotTier is { } tier)
            {
                pops.Add(new JsonObject
                {
                    ["id"] = ((ICc30SlotFrames)this).PoolKeyOf(played.BetLevel, tier),
                    ["amt"] = played.JackpotWon + played.Boost,
                });
            }
        }

        var first = session.Steps.Count > 0 ? session.Steps[0] : throw new InvalidOperationException("A session of Sắc Xuân Chợ Tết with no step.");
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
    /// A step of the session as its detail shows it. The version reads its own four out of <c>result</c> and NOT out of a
    /// <c>metaDataDetail</c> under it (K/T547/SlotTableHistory9906.js:12-35 renderResult takes <c>leftMul</c>, <c>rightMul</c>
    /// and, for a step of a fall, <c>subState</c>; :37-67 highlightWinSymbols takes <c>payLineRight</c> beside the step's own
    /// <c>paylines</c>). <c>remainingFreeSpins</c> is read at :95-99 to light the Scatters of a spin that opened the free game.
    /// <c>latestWinJackpotInfo</c> is an ARRAY: :152 reads its <c>length</c> and <c>[0].jackpotAmount</c>.
    /// </summary>
    public JsonObject? HistoryStep(Cc30SessionRecord session, int index, string userId)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (index < 0 || index >= session.Steps.Count)
        {
            return null;
        }

        var played = session.Steps[index];
        var shown = SacXuanChoTetGame.ReadShown(played.Shown);
        var bet = Bet(played.BetLevel, played.ExtraLevel, played.SessionId);
        var board = shown.Board;
        var respin = played.Command == PlayCommand.Respin;

        var result = new JsonObject
        {
            ["leftMul"] = board.LeftMultiply,
            ["rightMul"] = board.RightMultiply,
        };
        if (respin)
        {
            result["subState"] = shown.Free ? 82 : 81;
        }

        if (board.Right.Count > 0)
        {
            result["payLineRight"] = Lines(board.Right, board, bet);
        }

        var item = new JsonObject
        {
            ["mode"] = respin ? "respin" : shown.Free ? "free" : "normal",
            ["matrixResult"] = Names(board.Cells),
            ["matrixFormat"] = Format(),
            ["betDenom"] = bet.Coin,
            ["totalBetAmount"] = bet.TotalBet,
            ["bettingLines"] = 1,
            ["paylines"] = Lines(board.Left, board, bet),
            ["winAmount"] = played.Won,
            ["remainingFreeSpins"] = shown.After.FreeLeft,
            ["result"] = result,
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

    private static CoinBet Bet(int betLevel, int extraLevel, long sessionId) =>
        SacXuanChoTetGame.Ladder.At(betLevel, extraLevel)
        ?? throw new InvalidOperationException($"Session {sessionId} is of no bet of Sắc Xuân Chợ Tết.");

    /// <summary>The name of a win of this many coins, the biggest it reaches; null for one no name fits.</summary>
    private static string? Named(long coins)
    {
        foreach (var (bets, name) in WinTypes)
        {
            if (coins >= (long)bets * SpinCoins)
            {
                return name;
            }
        }

        return null;
    }

    /// <summary>
    /// The grid's shape, the diamond [2, 3, 4, 4, 3, 2] the client's own config writes (Config9906.js:114 TABLE_FORMAT).
    /// 🔴 A node a cell: ONE <see cref="JsonValue"/> cannot stand in an array twice, so each is built on its own.
    /// </summary>
    private static JsonArray Format() => new([.. Heights.Select(rows => (JsonNode)rows)]);

    /// <summary>The grid as the wire carries it: EIGHTEEN names, reel by reel and top to bottom, each reel of its own height.</summary>
    private static JsonArray Names(IReadOnlyList<short> cells) => new([.. Pack(cells).Select(cell => (JsonNode)NameOf(cell))]);

    private static JsonArray Lines(IReadOnlyList<WayWin> wins, SacXuanChoTetBoard board, CoinBet bet) =>
        new([.. wins.Select(win => (JsonNode)Text(win, board, bet))]);

    /// <summary>
    /// A way's win as this version writes it: SIX fields where the rest of the family has five — the symbol, the money, the
    /// reels of the run, the ways it takes, the coins of the table, and the multiplier the whole board was paid by (TDATA
    /// "Q;9600000.0;6;2;10;12", "5;2400000.0;3;1;10;6"). The money is the way's own, times that multiplier, which is why a
    /// board that won on one side alone writes a smaller one (v7 × 6 against v4 × 12).
    ///
    /// The client reads the first five and ignores the sixth (T249/utils.js:543-564 convertPayLineAllways names a[0] to a[4]
    /// and takes its multiplier from its own argument), and it reads the money with <c>Number()</c>. The recording writes it
    /// the way a Java server does — "9600000.0" below ten million and "2.304E7" above — and one decimal is sent here for
    /// every size, which <c>Number()</c> reads to the same figure.
    /// </summary>
    private static string Text(WayWin win, SacXuanChoTetBoard board, CoinBet bet) => string.Create(
        CultureInfo.InvariantCulture,
        $"{NameOf(win.Symbol)};{(bet.Pay(win.Coins) * board.Multiply).ToString("0.0", CultureInfo.InvariantCulture)};{win.Reels};{win.Ways};{win.Pay};{board.Multiply}");
}
