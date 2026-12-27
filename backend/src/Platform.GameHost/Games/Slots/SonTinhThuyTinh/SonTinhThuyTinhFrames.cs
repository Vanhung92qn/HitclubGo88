using System.Globalization;
using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Games.Slots.SonTinhThuyTinh;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.Infrastructure.Games.Slots.Cc30;
using static Games.Slots.SonTinhThuyTinh.SonTinhThuyTinhSymbols;

namespace Platform.GameHost.Games.Slots.SonTinhThuyTinh;

/// <summary>
/// Sơn Tinh Thuỷ Tinh's frames, key for key as the recorded server sent them (ktek_slot_9999/_frompack/TutorialData9999b.json,
/// called TDATA below; docs/cong/go88/HOP-DONG-SON-TINH-THUY-TINH.md §4). Its client has no USE_SHORT_PARAM, so every name is the
/// long one and a step rides under the service and a <c>data</c> (<see cref="Cc30SlotDialect.Long"/>); a boolean is a real JSON
/// boolean; and a key the recording leaves out is left out — <c>winAmount</c> at zero, <c>payLines</c> without a line win,
/// <c>freeSpinRemain</c> and <c>miniGameRemain</c> at zero, <c>matrixFreeSpin</c> before the first free spin.
/// <para>
/// 🔴 The one turn of the grid. The rules and <see cref="Cc30SlotStep.Shown"/> keep cells column-major, as the whole family does
/// (<see cref="Cc30SlotGrid"/>); the client reads <c>matrix</c> and <c>matrixFreeSpin</c> ROW-major
/// (scripts/T249/utils.js:533-541 <c>convertSlotMatrixBatch1ToBase</c> takes cell <c>reel + 5 × row</c>), and the history's
/// <c>matrixResult</c> column-major (T328/SlotTableHistory.js:60-72 walks reel by reel). <see cref="ByRow"/> is the only place
/// either is turned; the history sends what the rules hold.
/// </para>
/// S = ktek_slot_9999/scripts.
/// </summary>
internal sealed class SonTinhThuyTinhFrames : ICc30SlotFrames
{
    public const string ServiceId = "9999";

    /// <summary>S/T537/Config9999b.js:11 JP_PREFIX_EVENT: what the client strips off a pool's key before reading the rest.</summary>
    public const string Prefix = "STTT_JACKPOT_";

    /// <summary>S/T537/Config9999b.js TABLE_FORMAT: the rows of each reel, which every frame with a grid carries.</summary>
    private static readonly int[] Format = [Rows, Rows, Rows, Rows, Rows];

    Cc30SlotDialect ICc30SlotFrames.Dialect => Cc30SlotDialect.Long;

    public string PoolPrefix => Prefix;

    /// <summary>
    /// 🔴 A pool's key: the prefix and the bet level's COIN, with no tier after it — "STTT_JACKPOT_2500". S/T537/Jackpot9999b.js:25
    /// overrides the family's own (T322/Jackpot.js:98-112) and reads
    /// <c>jackpotData[String(currentBetData / PAY_LINE_LENGTH).replace(".", "")]</c>, the bet divided by its twenty lines: the coin.
    /// The recorded frames spell the six keys the same (TDATA <c>trialJpl</c> "STTT_JACKPOT_25;…" … "STTT_JACKPOT_25000;…"), and so
    /// does the lobby (cau-hinh/jackpotConfig.json: kts_9999 reads STTT_JACKPOT_500, _2500 and _25000). One pool a bet level, unlike
    /// the Witcher's single shared one.
    /// </summary>
    public string PoolKeyOf(int betLevel, JackpotTier tier) => tier == JackpotTier.Grand
        ? KeyOf(betLevel)
        : throw new ArgumentOutOfRangeException(nameof(tier), tier, "Sơn Tinh Thuỷ Tinh has one jackpot, GRAND.");

    /// <inheritdoc cref="PoolKeyOf"/>
    public static string KeyOf(int betLevel) => Prefix + CoinOf(betLevel).ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// The join's <c>extendData</c>: the bet levels alone, as the totals a spin costs (T310/Director.js:325-332 reads <c>mBet</c> and
    /// keys each entry by the FIRST character of its key; T245/MoneyDataStore.js:11-38 then takes the first entry as the bet to open
    /// with and drops the bundle's own STEPS). The game carries nothing from one session to the next, and its one extra level is
    /// keyed "0", which the client does not offer.
    /// </summary>
    JsonObject ICc30SlotFrames.Extend(Cc30SlotCarries carries) => new()
    {
        ["mBet"] = Cc30SlotFrame.Ladder([.. SonTinhThuyTinhGame.Ladder.All.Select(bet => bet.TotalBet)]),
    };

    public JsonObject Step(Cc30SlotPlayed played, string userId)
    {
        ArgumentNullException.ThrowIfNull(played);
        var shown = SonTinhThuyTinhGame.ReadShown(played.Shown);
        var session = shown.After;
        var bet = SonTinhThuyTinhGame.BetOf(session);
        var frame = Head(played.PublicId, played.Version, played.CommandId, bet, userId);
        var jackpot = played.JackpotTier is null ? 0 : checked(played.JackpotWon + played.Boost);
        if (played.SessionWon > 0)
        {
            // What the session has paid, the pool of its pop counted in (TDATA session 3: 269,635,000 = 250,010,000 + 19,625,000).
            frame["winAmount"] = played.SessionWon;
        }

        Session(frame, session);
        var last = new JsonObject();
        switch (played.Command)
        {
            case PlayCommand.NormalSpin when shown.Spin is { } spin:
                last["normalSpinResult"] = Result(spin, bet, jackpot);
                break;

            case PlayCommand.FreeSpin when shown.Free is { } free:
                last["freeSpinResult"] = Result(free, bet, jackpot);
                break;

            case PlayCommand.MiniGame when shown.Picked is not null:
                // A bare number, the chest's coins: the client multiplies by the coin itself (S/T541/MiniGameWriter9999b.js:35-61,
                // 110-112 getBonusWinAmount = currentBetData / 20 × coins). TDATA session 2: 100 at a coin of 25,000 paid 2,500,000.
                last["miniGameResult"] = shown.PickedCoins;
                break;

            default:
                throw new InvalidOperationException($"Step {played.Version} of session {played.SessionId} shows nothing of its command {played.Command}.");
        }

        if (jackpot > 0)
        {
            frame["jackpot"] = jackpot;
        }

        // The client matches a state-pushed by the step's own commandId and its lastEvent's (GSS:819-821): both are this command.
        last["commandId"] = played.CommandId;
        frame["lastEvent"] = last;
        frame["isFinished"] = played.Finished;
        frame["isTrialMode"] = false;
        frame["stateType"] = ServiceId;
        return frame;
    }

    /// <summary>
    /// An open session as the join's <c>&lt;userId&gt;</c> carries it. What the client redraws from is the frame's own fields
    /// (S/T541/MainGameWriter9999b.js:21-35 reads <c>matrix</c>, <c>payLines</c>, <c>miniGameRemain</c>, <c>winAmount</c>,
    /// <c>betValuePerLine</c>, <c>miniGameMatrix</c>, <c>freeSpinRemain</c>, <c>matrixFreeSpin</c> and <c>freeSpinCount</c>).
    /// 🔴 It must still carry a <c>lastEvent</c>, and one with a result in it: the resume goes through the family's own writer
    /// (T310/Writer.js:10-15 <c>makeScriptResume</c> calls <c>gSlotDataStore.formatData(t)</c> BEFORE the version's writer runs),
    /// and <c>formatData</c> reads <c>t.lastEvent</c> and then one of <c>miniGameResult</c>, <c>freeSpinResult</c> and
    /// <c>normalSpinResult</c> off it (S/T537/DataStore9999b.js:42-68). With none of them it takes the last branch and throws on
    /// <c>undefined.type</c>, which killed the scene on a rejoin mid mini game (the browser run of 27/12:
    /// "Cannot read properties of undefined (reading 'normalSpinResult')" in <c>formatData</c>).
    /// </summary>
    public JsonObject Resume(Cc30OpenSession open, string userId)
    {
        ArgumentNullException.ThrowIfNull(open);
        var session = SonTinhThuyTinhGame.Read(open.State).Session;
        var bet = SonTinhThuyTinhGame.BetOf(session);
        var frame = Head(open.PublicId, open.Version, null, bet, userId);
        if (open.Won > 0)
        {
            frame["winAmount"] = open.Won;
        }

        Session(frame, session);
        frame["lastEvent"] = ResumeEvent(session, bet);
        frame["isFinished"] = false;
        frame["isTrialMode"] = false;
        frame["stateType"] = ServiceId;
        return frame;
    }

    /// <summary>
    /// The <c>lastEvent</c> of a resume: the spin the session stands on, in the same shape a step sends it. A session that has
    /// played a free spin stands on that one (<c>freeSpinResult</c>, the grid of <c>matrixFreeSpin</c>), any other on its paid
    /// spin (<c>normalSpinResult</c>, the grid of <c>matrix</c>) — which is what <c>formatData</c> sorts on
    /// (S/T537/DataStore9999b.js:46-60), and what the free game's own resume reads <c>miniGame</c> off to go back into the chests
    /// (S/T541/FreeGameWriter9999b.js:10-30).
    /// <para>
    /// 🔴 Never <c>miniGameResult</c> here, even mid mini game: that branch of <c>formatData</c> keeps the number alone and
    /// leaves <c>lastEvent.matrix</c> undefined, which the main writer reads (MainGameWriter9999b.js:559). And never
    /// <c>freeSpin</c>: the spin opened those free spins once, and saying so again would open the cutscene a second time. How
    /// many are left is <c>freeSpinRemain</c>, which the frame already carries.
    /// </para>
    /// </summary>
    private static JsonObject ResumeEvent(SonTinhThuyTinhSession session, CoinBet bet)
    {
        var onFree = session.FreeMatrix.Count > 0;
        var wins = onFree ? session.FreeWins : session.Wins;
        var result = new JsonObject { ["matrix"] = ByRow(onFree ? session.FreeMatrix : session.Matrix) };
        var coins = wins.Sum(win => win.Coins);
        if (coins > 0)
        {
            result["winAmount"] = bet.Pay(coins);
        }

        if (wins.Count > 0)
        {
            result["payLines"] = Texted(wins, bet);
        }

        if (session.MiniLeft > 0)
        {
            result["miniGame"] = 1;
        }

        return new JsonObject { [onFree ? "freeSpinResult" : "normalSpinResult"] = result };
    }

    // ---------------------------------------------------------------------------------------------------------------------------
    // The history's detail (docs/HOP-DONG-SLOT-CC30.md §13): S/T536/BetDetailHistory9999b.js and S/T536/SlotTableHistory9999b.js read
    // it, over cc-common T328/BetDetailHistory.js, T328/SlotTableHistory.js and T328/SlotHistorySummary.js.
    // ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The steps of the session as its detail lists them: "index:mode", the index the one the detail is asked with
    /// (S/T536/BetDetailHistory9999b.js:14-16 splits on ":" and reads the first two fields alone, then names the tabs Normal, Free1,
    /// Free2, Bonus1…). The paid spin is "normal", a free spin "free" and a chest "bonus". The four fields after them are the family's
    /// padding, which only cc-common's own reader looks at (BetDetailHistory.js:296 takes the third as "a free spin, not a top-up").
    /// </summary>
    public JsonArray HistoryScroll(Cc30SessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var scroll = new JsonArray();
        foreach (var played in session.Steps)
        {
            scroll.Add(string.Create(CultureInfo.InvariantCulture, $"{played.Version - 1}:{ModeOf(played.Command)}:1:0:0:{(played.JackpotTier is null ? 0 : 1)}"));
        }

        return scroll;
    }

    /// <summary>The session as its detail opens it (T328/SlotHistorySummary.js:51-105; this version has no reader of its own).</summary>
    public JsonObject HistorySummary(Cc30SessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        long normal = 0;
        long free = 0;
        long bonus = 0;
        long jackpot = 0;
        var total = 0;
        var pops = new JsonArray();
        foreach (var played in session.Steps)
        {
            switch (played.Command)
            {
                case PlayCommand.NormalSpin: normal += played.Won; break;
                case PlayCommand.FreeSpin: free += played.Won; break;
                default: bonus += played.Won; break;
            }

            jackpot += checked(played.JackpotWon + played.Boost);
            total = Math.Max(total, SonTinhThuyTinhGame.ReadShown(played.Shown).After.FreeTotal);
            if (played.JackpotTier is { } tier)
            {
                pops.Add(new JsonObject
                {
                    ["id"] = PoolKeyOf(played.BetLevel, tier),
                    ["amt"] = checked(played.JackpotWon + played.Boost),
                });
            }
        }

        var first = session.Steps.Count > 0 ? session.Steps[0] : throw new InvalidOperationException("A Sơn Tinh Thuỷ Tinh session of no step.");
        var bet = SonTinhThuyTinhGame.Ladder.At(first.BetLevel, first.ExtraLevel)
            ?? throw new InvalidOperationException($"Session {first.SessionId} is of no bet of Sơn Tinh Thuỷ Tinh.");
        return new JsonObject
        {
            ["sessionId"] = session.PublicId.ToString("D"),
            ["totalBetAmount"] = bet.TotalBet,
            ["betDenom"] = bet.Coin,
            ["totalWinAmount"] = session.Won,
            ["totalNormalWinAmount"] = normal,
            ["totalFreeWinAmount"] = free,
            ["totalBonusWinAmount"] = bonus,
            ["totalJpWinAmount"] = jackpot,
            ["freeGameTotal"] = total,
            ["selectedOption"] = 0,
            ["jpInfo"] = pops,
        };
    }

    /// <summary>
    /// A step as the detail shows it (T328/SlotTableHistory.js:33-91): the grid COLUMN-major as the rules hold it, the mode, the coin,
    /// the twenty lines, the line wins as the text of a list, and what the step paid. A chest's step shows the chests opened so far
    /// instead of a grid (S/T536/SlotTableHistory9999b.js:48-71 reads each as a number and the coin beside it) — and only those: a
    /// chest the player never opened is not in the step at all, and the game makes the rest up itself when it shows them
    /// (S/T542/TableMiniGame9999b.js:53-78 draws them with Math.random).
    /// </summary>
    public JsonObject? HistoryStep(Cc30SessionRecord session, int index, string userId)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (index < 0 || index >= session.Steps.Count)
        {
            return null;
        }

        var played = session.Steps[index];
        var shown = SonTinhThuyTinhGame.ReadShown(played.Shown);
        var bet = SonTinhThuyTinhGame.BetOf(shown.After);
        var spin = shown.Free ?? shown.Spin;
        var item = new JsonObject
        {
            ["mode"] = ModeOf(played.Command),
            ["matrixResult"] = spin is null ? Numbers(shown.After.Revealed) : Names(spin.Matrix),
            ["matrixFormat"] = Rows3(),
            ["betDenom"] = bet.Coin,
            ["bettingLines"] = Lines,
            ["paylines"] = "[" + string.Join(", ", Texts(spin?.Wins ?? [], bet)) + "]",
            ["winAmount"] = played.Won,
            ["extraData"] = new JsonObject(),
        };
        if (played.JackpotTier is { } tier)
        {
            // One object, not a list: the detail reads latestWinJackpotInfo.jackpotAmount (BetDetailHistory.js:265-266, 448-452).
            item["latestWinJackpotInfo"] = new JsonObject
            {
                ["jackpotId"] = PoolKeyOf(played.BetLevel, tier),
                ["jackpotAmount"] = checked(played.JackpotWon + played.Boost),
            };
        }

        return item;
    }

    /// <summary>The twenty fixed lines, which a row of getHistoryUserSpins shows as its own label (S/T536/BetCellHistory9999b.js:53).</summary>
    public JsonNode? BettingLines => JsonValue.Create(Lines);

    /// <summary>What the client calls each mode of a step, in the scroll and in the detail (BetDetailHistory9999b.js:18-26).</summary>
    private static string ModeOf(PlayCommand command) => command switch
    {
        PlayCommand.NormalSpin => "normal",
        PlayCommand.FreeSpin => "free",
        PlayCommand.MiniGame => "bonus",
        _ => throw new ArgumentOutOfRangeException(nameof(command), command, "Sơn Tinh Thuỷ Tinh plays a paid spin, a free spin and a chest."),
    };

    /// <summary>
    /// What a step and a resume both carry of the session: the paid spin's grid and lines, which ride to the last frame, the free
    /// spins and the last free grid, and the chests opened so far. TDATA carries a zero as an absent key throughout.
    /// </summary>
    private static void Session(JsonObject frame, SonTinhThuyTinhSession session)
    {
        frame["matrix"] = ByRow(session.Matrix);
        if (session.Wins.Count > 0)
        {
            frame["payLines"] = Texted(session.Wins, SonTinhThuyTinhGame.BetOf(session));
        }

        if (session.FreeLeft > 0)
        {
            frame["freeSpinRemain"] = session.FreeLeft;
        }

        if (session.FreeTotal > 0)
        {
            // Every free spin the session has given, retriggers counted: the closing cutscene tells it (S/T541/FreeGameWriter9999b.js:322).
            frame["freeSpinCount"] = session.FreeTotal;
        }

        if (session.FreeMatrix.Count > 0)
        {
            frame["matrixFreeSpin"] = ByRow(session.FreeMatrix);
        }

        if (session.MiniLeft > 0)
        {
            frame["miniGameRemain"] = session.MiniLeft;
        }

        if (session.MiniCount > 0)
        {
            frame["miniGameCount"] = session.MiniCount;
            frame["miniGameMatrix"] = Numbers(session.Revealed);
        }
    }

    /// <summary>A spin as its <c>lastEvent</c> result carries it (S/T541/MainGameWriter9999b.js:359-368, FreeGameWriter9999b.js:133-145).</summary>
    private static JsonObject Result(SonTinhThuyTinhSpin spin, CoinBet bet, long jackpot)
    {
        var result = new JsonObject { ["matrix"] = ByRow(spin.Matrix) };

        // 🔴 The result's winAmount is the spin's own pay WITHOUT the pool of a pop; the frame's is the session's, pool and all
        // (TDATA session 3 step 6: 14,500,000 here beside a jackpot of 250,010,000).
        if (spin.WonCoins > 0)
        {
            result["winAmount"] = bet.Pay(spin.WonCoins);
        }

        // 🔴 A Scatter's pay rides in winAmount alone: the client throws away every pay line of symbol "A"
        // (S/T537/DataStore9999b.js:9-21). TDATA session 3 step 1: three Scatters paid 1,000,000 with no payLines at all.
        if (spin.Wins.Count > 0)
        {
            result["payLines"] = Texted(spin.Wins, bet);
        }

        if (spin.PopsJackpot)
        {
            // The line of Wilds and what the pool paid, read as a pay line of its own (FreeGameWriter9999b.js:139, 166-174).
            result["payLineJackPot"] = new JsonArray(string.Create(
                CultureInfo.InvariantCulture,
                $"{spin.JackpotLine};{Reels};{Cc30SlotFrame.Decimals(jackpot)};{NameOf(Wild)}"));
            result["jackpot"] = jackpot;
        }

        if (spin.OpensFreeGame)
        {
            result["freeSpin"] = spin.FreeSpins;
        }

        if (spin.OpensMiniGame)
        {
            // The client reads it as a flag and opens its chests (FreeGameWriter9999b.js:13-17): TDATA has 1 for the one it opens.
            result["miniGame"] = 1;
        }

        return result;
    }

    private static JsonObject Head(Guid publicId, int version, string? commandId, CoinBet bet, string userId)
    {
        var frame = new JsonObject
        {
            ["id"] = publicId.ToString("D"),
            ["userId"] = userId,
            ["serviceId"] = ServiceId,
        };
        if (commandId is not null)
        {
            frame[Cc30SlotDialect.Long.CommandId] = commandId;
        }

        frame["version"] = version;

        // The coin, which the client multiplies by its twenty lines to show the bet (S/T541/MainGameWriter9999b.js:46-48).
        frame["betValuePerLine"] = bet.Coin;
        frame["betLines"] = new JsonArray([.. Enumerable.Range(1, Lines).Select(line => (JsonNode)line)]);
        return frame;
    }

    /// <summary>The coin of a bet level, which its pool's key is named by.</summary>
    private static long CoinOf(int betLevel) => SonTinhThuyTinhGame.Ladder.At(betLevel, SonTinhThuyTinhGame.Ladder.FirstExtraKey)?.Coin
        ?? throw new ArgumentOutOfRangeException(nameof(betLevel), betLevel, "Sơn Tinh Thuỷ Tinh has six bet levels.");

    private static JsonArray Rows3() => new([.. Format.Select(rows => (JsonNode)rows)]);

    /// <summary>🔴 The cells as the live frames carry them: ROW-major, the one turn from the column-major the rules hold.</summary>
    private static JsonArray ByRow(IReadOnlyList<short> cells)
    {
        var names = new JsonArray();
        for (var row = 0; row < Rows; row++)
        {
            for (var reel = 0; reel < Reels; reel++)
            {
                names.Add(NameOf(cells[(reel * Rows) + row]));
            }
        }

        return names;
    }

    /// <summary>The cells as the history carries them: column-major, exactly as the rules hold them.</summary>
    private static JsonArray Names(IReadOnlyList<short> cells) => new([.. cells.Select(cell => (JsonNode)NameOf(cell))]);

    private static JsonArray Numbers(IReadOnlyList<int> values) => new([.. values.Select(value => (JsonNode)value)]);

    private static JsonArray Texted(IReadOnlyList<PayLineWin> wins, CoinBet bet) => new([.. Texts(wins, bet).Select(text => (JsonNode)text)]);

    /// <summary>
    /// A line's win as the client parses it (S/T537/DataStore9999b.js:9-21): the line, how many cells ran, the money with two
    /// decimals and the symbol — "1;3;100000.00;3", TDATA session 1. Ordered by line, as <see cref="LineTable.Read"/> reads them.
    /// </summary>
    private static IEnumerable<string> Texts(IReadOnlyList<PayLineWin> wins, CoinBet bet) =>
        wins.Select(win => string.Create(
            CultureInfo.InvariantCulture,
            $"{win.Line};{win.Run};{Cc30SlotFrame.Decimals(bet.Pay(win.Coins))};{NameOf(win.Symbol)}"));
}
