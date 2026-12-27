using System.Globalization;
using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Games.Slots.CungHyPhatTai;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.Infrastructure.Games.Slots.Cc30;
using static Games.Slots.CungHyPhatTai.CungHyPhatTaiSymbols;

namespace Platform.GameHost.Games.Slots.CungHyPhatTai;

/// <summary>
/// Cung Hỷ Phát Tài's frames, key for key as the recorded server sent them (ktek_slot_9968/_frompack/TutorialData9968.json, called
/// TDATA below — two sessions, one paid spin and one free round of ten spins ending on a GRAND;
/// docs/cong/go88/HOP-DONG-CUNG-HY-PHAT-TAI.md §4). Its client has no USE_SHORT_PARAM, so every name is the long one and a step
/// rides under the service and a <c>data</c> (<see cref="Cc30SlotDialect.Long"/>); a boolean is a real JSON boolean; and a key the
/// recording leaves out is left out — <c>normalGameWinAmount</c> and <c>freeGameWinAmount</c> at zero, <c>normalGamePayLines</c>
/// and <c>freeGamePayLines</c> without a line win, <c>freeGameRemain</c> and <c>bonusGameRemain</c> at zero,
/// <c>freeGameMatrix</c> before the first free spin.
/// <para>
/// 🔴 The grid goes out BY REEL, the order the rules keep it in: S/T531/DataStore9968.js binds <c>convertSlotMatrixTBLR</c>
/// (T249/utils.js), which cuts the array in a run per reel by <c>TABLE_FORMAT</c> [3,3,3,3,3]. Ăn Khế Trả Vàng (9998) and Sơn Tinh
/// Thuỷ Tinh (9999) bind the row-major reader instead, so this version turns NOTHING and the two others do — and the history reads
/// it by reel here too (S/T529/SlotTableHistory9968.js:40-52 groups every three cells into a reel). Checked on TDATA [1][3]:
/// the grid "K K L | 2 Q 5 | Q 6 8 | 4 Q 7 | K K K" beside <c>swf</c> ["0;C","9;0","9;0","9;0","0;A1"] puts the two stacks on the
/// first and the last three cells of the array.
/// </para>
/// S = ktek_slot_9968/scripts.
/// </summary>
internal sealed class CungHyPhatTaiFrames : ICc30SlotFrames
{
    public const string ServiceId = "9968";

    /// <summary>S/T531/Config9968.js:8 JP_PREFIX_EVENT: what the client strips off a pool's key before reading the rest.</summary>
    public const string Prefix = "FTGONG_JP_";

    /// <summary>S/T531/Config9968.js:37 TABLE_FORMAT: the rows of each reel, which every frame with a grid carries.</summary>
    private static readonly int[] Format = [Rows, Rows, Rows, Rows, Rows];

    /// <summary>
    /// A reel the spin did not stack: the client reads the first field as the stack's offset and 9 puts it off the board
    /// (S/T535/SlotReel9968.js:157-275 switches on it, and only -2 … 2 lay a stack on the grid). Every recorded reel without a
    /// Wild carries exactly this.
    /// </summary>
    private const string NoStack = "9;0";

    /// <summary>A whole reel of Wilds with the Gong riding it: offset 0, form "C" (SlotReel9968.js:186-256, the Gong anywhere in the three).</summary>
    private const string GongStack = "0;C";

    /// <summary>A whole reel of Wilds and no Gong: offset 0, form "A1" — three more Wilds above the board (SlotReel9968.js:236-243). TDATA [1][3] reel 4.</summary>
    private const string WildStack = "0;A1";

    /// <summary>
    /// What a reel is nudged by (<c>nudge</c>): 6 is "do not move" (S/T535/SlotReel9968.js:288-315 maps 6 to an offset of 0). The
    /// recording nudges a reel now and then for the eye (2 is a feint, 9 moves three cells); this server stops its reels where it
    /// drew them, so every reel is told 6.
    /// </summary>
    private const int NoNudge = 6;

    /// <summary>What <c>feature</c> says when a Gong collected a free round or a jackpot: the client runs its gong anticipation (S/T531/MainGameWriter9968.js:333-341).</summary>
    private const int Featured = 1;

    Cc30SlotDialect ICc30SlotFrames.Dialect => Cc30SlotDialect.Long;

    public string PoolPrefix => Prefix;

    /// <summary>
    /// A pool's key, which is the family's own shape (<see cref="Cc30SlotFrame.PoolKey"/>): the prefix, the bet level's key and
    /// the tier - "FTGONG_JP_5_GRAND". The twenty-four recorded <c>trialJpl</c> entries of TDATA spell exactly these, and so
    /// does the lobby (jackpotConfig.json, kts_9968: FTGONG_JP_4_GRAND, _5_ and _6_). Named here so the lobby's tile and the
    /// history can ask for one without an instance.
    /// </summary>
    public static string PoolKeyAt(int betLevel, JackpotTier tier) => Cc30SlotFrame.PoolKey(Prefix, betLevel, tier);

    /// <summary>
    /// The join's <c>extendData</c>: the bet levels alone, as the totals a spin costs. T310/Director.js:324-328 reads <c>mBet</c>
    /// and keys each entry by the FIRST character of its id, then T245/MoneyDataStore.js:11-37 builds the client's ladder from it
    /// and drops the bundle's own STEPS. The extra levels are NOT sent: this client takes them from its own config
    /// (<c>EXTRA_BET_STEPS</c>, Config9968.js:123-129) and S/T531/Bet9968.js pins the extra bet to ×1 anyway. The game carries
    /// nothing from one session to the next.
    /// </summary>
    JsonObject ICc30SlotFrames.Extend(Cc30SlotCarries carries) => new()
    {
        ["mBet"] = Cc30SlotFrame.Ladder([.. CungHyPhatTaiGame.Ladder.All.Select(bet => bet.TotalBet)]),
    };

    public JsonObject Step(Cc30SlotPlayed played, string userId)
    {
        ArgumentNullException.ThrowIfNull(played);
        var shown = CungHyPhatTaiGame.ReadShown(played.Shown);
        var session = shown.After;
        var bet = CungHyPhatTaiGame.BetOf(session);
        var frame = Head(played.PublicId, played.Version, played.CommandId, bet, played.Finished, userId);
        Body(frame, session, bet, played.SessionWon);
        var last = new JsonObject();
        switch (played.Command)
        {
            // 🔴 The wheels a step may tell: those the session owes, and only on the step whose free round has just run out.
            // A Gong can lock the jackpot on any free spin, but telling it then takes the client out of the round (the rule and
            // its evidence are at the bonus keys in Body) - the wheel is announced once, at the end, however early it was won.
            case PlayCommand.NormalSpin when shown.Spin is { } spin:
                last["normalGameResult"] = Result(spin, bet, session.FreeLeft == 0 ? session.WheelsLeft : 0);
                break;

            case PlayCommand.FreeSpin when shown.Free is { } free:
                last["freeGameResult"] = Result(free, bet, session.FreeLeft == 0 ? session.WheelsLeft : 0);
                break;

            case PlayCommand.MiniGame when shown.Wheel is { } tier:
                // The wheel tells its pool and what it paid, in one string the client splits on ";" and reads with Number()
                // (S/T531/MiniGameWriter9968.js:20-47). TDATA [1][11]: "FTGONG_JP_5_GRAND;1.0000025E9" — the old server's Java
                // printed the amount in scientific notation; a plain integer is the same number to Number().
                last["bonusGameResult"] = new JsonObject
                {
                    ["jpInfo"] = PoolKeyAt(played.BetLevel, tier) + ";" + Cc30SlotFrame.Amount(checked(played.JackpotWon + played.Boost)),
                };
                break;

            default:
                throw new InvalidOperationException($"Step {played.Version} of session {played.SessionId} shows nothing of its command {played.Command}.");
        }

        // The client matches a state-pushed by the step's own commandId and its lastEvent's (GSS:819-821): both are this command.
        last["commandId"] = played.CommandId;
        frame["lastEvent"] = last;
        return frame;
    }

    /// <summary>
    /// An open session as the join's <c>&lt;userId&gt;</c> carries it. The client redraws it from the frame's own keys
    /// (S/T531/MainGameWriter9968.js:20-293 reads <c>normalGameMatrix</c>, <c>normalGamePayLines</c>, <c>normalGameTableFormat</c>,
    /// <c>freeGameMatrix</c>, <c>freeGameTableFormat</c>, <c>freeGameRemain</c>, <c>freeGameTotal</c>, <c>bonusGameRemain</c>,
    /// <c>bonusGameWinAmount</c>, <c>winAmount</c>, <c>betId</c> and all five fields of <c>extend</c>), which is why a step carries
    /// them too.
    /// <para>
    /// 🔴 It must still carry a <c>lastEvent</c> with ONE of the result keys in it. The resume runs through the family's writer
    /// first (T310/Writer.js:10-15 <c>makeScriptResume</c> calls <c>gSlotDataStore.formatData(t)</c>), and <c>formatData</c>
    /// (T310/DataStorev2.js:56-104) reads <c>t.lastEvent</c> and then <c>bonusGameResult</c>, <c>freeSpinOptionResult</c>,
    /// <c>freeGameResult</c>, <c>normalGameResult</c> in that order — with none of them it falls to the last branch and throws on
    /// <c>undefined.type</c>, which kills the scene on the way back in (624 and 625 both shipped that bug first).
    /// </para>
    /// <para>
    /// 🔴 And never <c>bonusGameResult</c> here: that branch keeps the jackpot string alone, so <c>lastEvent.matrix</c> is
    /// undefined for every reader after it. A session standing on its wheel resumes on its last FREE spin, which is where the
    /// client's own resume sends it (MainGameWriter9968.js:136-170: with <c>bonusGameRemain</c> and a <c>freeGameMatrix</c> it
    /// enters the free mode, and S/T531/FreeGameDirector9968.js:55-85 runs "Resume" there because a wheel is owed).
    /// </para>
    /// </summary>
    public JsonObject Resume(Cc30OpenSession open, string userId)
    {
        ArgumentNullException.ThrowIfNull(open);
        var session = CungHyPhatTaiGame.Read(open.State).Session;
        var bet = CungHyPhatTaiGame.BetOf(session);
        var frame = Head(open.PublicId, open.Version, null, bet, finished: false, userId);
        Body(frame, session, bet, open.Won);
        var onFree = session.FreeMatrix.Count > 0;
        var spin = onFree ? LastFree(session) : Paid(session);
        var result = Spun(spin, bet);

        // 🔴 Never fg and never bg: the spin that opened the free round, or won the wheel, did so once. Saying it again plays the
        // cutscene a second time. How many are left is freeGameRemain and bonusGameRemain, which the frame already carries.
        frame["lastEvent"] = new JsonObject { [onFree ? "freeGameResult" : "normalGameResult"] = result };
        return frame;
    }

    // ---------------------------------------------------------------------------------------------------------------------------
    // The history's detail (docs/HOP-DONG-SLOT-CC30.md §13): S/T529/BetDetailHistory9968.js, S/T529/SlotTableHistory9968.js,
    // S/T529/MiniTableBetHistory9968.js and T529/SlotHistorySummary9968.js read it, over cc-common T328/BetDetailHistory.js,
    // T328/SlotTableHistory.js and T328/SlotHistorySummary.js.
    // ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The steps of the session as its detail lists them: "index:mode:…", the index the one …Details is asked with. Both readers
    /// take the first two fields alone — S/T529/BetDetailHistory9968.js:12-33 names the tabs Normal, Free 1, Free 2, Bonus 1 …,
    /// and T529/SlotHistorySummary9968.js:95-120 counts which jackpots came after a free spin. The four fields after them are the
    /// family's padding.
    /// </summary>
    public JsonArray HistoryScroll(Cc30SessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var scroll = new JsonArray();
        foreach (var played in session.Steps)
        {
            scroll.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"{played.Version - 1}:{ModeOf(played.Command)}:1:0:0:{(played.JackpotTier is null ? 0 : 1)}"));
        }

        return scroll;
    }

    /// <summary>
    /// The session as its detail opens it (T529/SlotHistorySummary9968.js:20-80): the stake and the coin, which it divides to show
    /// the fifty lines; the session's own total; what the free round paid ("Thắng biểu tượng") and how many spins it ran; and the
    /// pops as a list of <c>{id, amt}</c>. Its "Quay thường" line is the total less the free round and less the jackpots, which is
    /// exactly what the paid spin paid.
    /// </summary>
    public JsonObject HistorySummary(Cc30SessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        long normal = 0;
        long free = 0;
        long jackpot = 0;
        var spins = 0;
        var pops = new JsonArray();
        foreach (var played in session.Steps)
        {
            normal += played.Command == PlayCommand.NormalSpin ? played.Won : 0;
            free += played.Command == PlayCommand.FreeSpin ? played.Won : 0;
            jackpot += checked(played.JackpotWon + played.Boost);
            spins = Math.Max(spins, CungHyPhatTaiGame.ReadShown(played.Shown).After.FreeTotal);
            if (played.JackpotTier is { } tier)
            {
                pops.Add(new JsonObject
                {
                    ["id"] = PoolKeyAt(played.BetLevel, tier),
                    ["amt"] = checked(played.JackpotWon + played.Boost),
                });
            }
        }

        var first = session.Steps.Count > 0 ? session.Steps[0] : throw new InvalidOperationException("A Cung Hỷ Phát Tài session of no step.");
        var bet = CungHyPhatTaiGame.Ladder.At(first.BetLevel, first.ExtraLevel)
            ?? throw new InvalidOperationException($"Session {first.SessionId} is of no bet of Cung Hỷ Phát Tài.");
        return new JsonObject
        {
            ["sessionId"] = session.PublicId.ToString("D"),
            ["totalBetAmount"] = bet.TotalBet,
            ["betDenom"] = bet.Coin,
            ["totalWinAmount"] = session.Won,
            ["totalNormalWinAmount"] = normal,
            ["totalFreeWinAmount"] = free,
            ["totalBonusWinAmount"] = jackpot,
            ["totalJpWinAmount"] = jackpot,
            ["freeGameTotal"] = spins,
            ["selectedOption"] = 0,
            ["jpInfo"] = pops,
        };
    }

    /// <summary>
    /// A step as the detail shows it. The grid goes BY REEL (S/T529/SlotTableHistory9968.js:40-52 cuts it in threes), the bonus bar
    /// rides in <c>extraData</c> — <c>bonusRoll</c> and the spin's multiplier, which S/T529/MiniTableBetHistory9968.js:17-38 writes
    /// over the five cells (and forces cells 1 and 3 to "JP" on a paid spin, as the board locks them) — and a spin of the wheel
    /// shows no grid at all: this version overrides <c>renderBonusTable</c> with an empty body (SlotTableHistory9968.js:138) and
    /// draws its jackpot from <c>latestWinJackpotInfo</c> alone (:139-146, S/T529/JackpotBetHistory9968.js:17-47).
    /// </summary>
    public JsonObject? HistoryStep(Cc30SessionRecord session, int index, string userId)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (index < 0 || index >= session.Steps.Count)
        {
            return null;
        }

        var played = session.Steps[index];
        var shown = CungHyPhatTaiGame.ReadShown(played.Shown);
        var bet = CungHyPhatTaiGame.BetOf(shown.After);
        var spin = shown.Free ?? shown.Spin;
        var item = new JsonObject
        {
            ["mode"] = ModeOf(played.Command),
            ["matrixResult"] = spin is null ? new JsonArray() : Names(spin.Matrix),
            ["matrixFormat"] = Shape(),
            ["betDenom"] = bet.Coin,
            ["bettingLines"] = Lines,
            ["paylines"] = "[" + string.Join(", ", Texts(spin?.Wins ?? [], bet)) + "]",
            ["winAmount"] = played.Won,
            ["extraData"] = spin is null
                ? new JsonObject()
                : new JsonObject { ["bonusRoll"] = Bar(spin.Bar), ["luckyMultiplier"] = spin.Multiplier },
        };
        if (played.JackpotTier is { } tier)
        {
            // One object, not a list: the detail reads latestWinJackpotInfo.jackpotAmount (BetDetailHistory.js:265-266, 446-452).
            item["latestWinJackpotInfo"] = new JsonObject
            {
                ["jackpotId"] = PoolKeyAt(played.BetLevel, tier),
                ["jackpotAmount"] = checked(played.JackpotWon + played.Boost),
            };
        }

        return item;
    }

    // ---------------------------------------------------------------------------------------------------------------------------
    // What a step and a resume both carry.
    // ---------------------------------------------------------------------------------------------------------------------------

    private static JsonObject Head(Guid publicId, int version, string? commandId, CoinBet bet, bool finished, string userId)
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

        // The bet as the client names it, two characters: the resume splits it back into the two keys to redraw its buttons
        // (S/T531/MainGameWriter9968.js:31, 45-48). Not a coin: this client is never told one.
        frame["betId"] = bet.Id;
        frame["isFinished"] = finished;
        frame["isTrialMode"] = false;
        frame["stateType"] = ServiceId;
        return frame;
    }

    /// <summary>
    /// Everything the session itself says, the same on a step and on a resume (TDATA carries every one of these on all twelve
    /// steps of its free round). <paramref name="won"/> is what the session has paid into the wallet, the pools of its pops
    /// counted in.
    /// </summary>
    private static void Body(JsonObject frame, CungHyPhatTaiSession session, CoinBet bet, long won)
    {
        var paid = Paid(session);
        frame["normalGameMatrix"] = Names(session.Matrix);
        frame["normalGameTableFormat"] = Shape();
        if (session.Wins.Count > 0)
        {
            frame["normalGamePayLines"] = Lined(session.Wins, bet);
        }

        // What the PAID spin alone paid, lines and bar together; the free round's total is the rest of the session's
        // (TDATA [1][4]: winAmount 32,250,000 and freeGameWinAmount the same, the paid spin having paid nothing).
        var paidWon = bet.Pay(paid.WonCoins);
        if (paidWon > 0)
        {
            frame["normalGameWinAmount"] = paidWon;
        }

        if (session.FreeMatrix.Count > 0)
        {
            frame["freeGameMatrix"] = Names(session.FreeMatrix);
            frame["freeGameTableFormat"] = Shape();
            if (session.FreeWins.Count > 0)
            {
                frame["freeGamePayLines"] = Lined(session.FreeWins, bet);
            }

            var freeWon = bet.Pay(checked(session.WonCoins - paid.WonCoins));
            if (freeWon > 0)
            {
                frame["freeGameWinAmount"] = freeWon;
            }
        }

        if (session.FreeLeft > 0)
        {
            frame["freeGameRemain"] = session.FreeLeft;
        }

        if (session.FreeTotal > 0)
        {
            frame["freeGameTotal"] = session.FreeTotal;
        }

        // 🔴 The wheel is announced only once the free round is OVER, however early the Gong locked it in. TDATA's session
        // wins its wheel inside the round and still carries no bonus key at all on versions 1 to 10: all three appear together on
        // version 11, the step whose freeGameRemain is gone, and bonusGameTotal alone survives onto version 12, the turn itself.
        // The client is built on that: S/T531/MiniGameWriter9968.js:49-83 opens the wheel's board the moment a frame carries
        // bonusGameRemain, and from there it asks for no more free spins - it sends client-mini-game-request, which the server
        // refuses (error 9999) because what it owes is a free spin. Sent early, the round deadlocks on a board that cannot turn.
        if (session.FreeLeft == 0)
        {
            if (session.WheelsLeft > 0)
            {
                // The two names of the same count: the wheel's own writer reads bonusGameRemain to decide whether it turns again
                // (S/T531/MiniGameWriter9968.js:49-83), the family's mini reads bonusPlayRemain (T317/MiniBaseWriter.js:33-57).
                frame["bonusGameRemain"] = session.WheelsLeft;
                frame["bonusPlayRemain"] = session.WheelsLeft;
            }

            if (session.WheelsTotal > 0)
            {
                frame["bonusGameTotal"] = session.WheelsTotal;
            }
        }

        if (won > 0)
        {
            // Everything the session has paid, the pools of its pops counted in (TDATA [1][11]: 1,054,802,500 = 54,800,000 + the
            // GRAND of 1,000,002,500).
            frame["winAmount"] = won;
        }

        var jackpot = checked(won - bet.Pay(session.WonCoins));
        if (jackpot > 0)
        {
            frame["winJackpotAmount"] = jackpot;
        }

        frame["extend"] = Extend(session, paid);
    }

    /// <summary>
    /// The <c>extend</c> the resume reads field by field (S/T531/MainGameWriter9968.js:36-41, 100-107, 177-186).
    /// 🔴 <c>nbRoll</c> is the bar of the PAID spin, frozen for the whole free round, and <c>bRoll</c> the bar of the spin just
    /// played: all twelve steps of TDATA's session keep <c>nbRoll</c> at ["200","JP","FR","JP","100"] while <c>bRoll</c> changes
    /// every spin. On the paid spin itself the two are equal. <c>fswf</c> appears with the first free spin and not before.
    /// </summary>
    private static JsonObject Extend(CungHyPhatTaiSession session, CungHyPhatTaiSpin paid)
    {
        var last = session.FreeMatrix.Count > 0 ? LastFree(session) : paid;
        var extend = new JsonObject
        {
            ["bRoll"] = Bar(last.Bar),
            ["nbRoll"] = Bar(session.Bar),
            ["mul"] = session.Multiplier,
            ["nswf"] = Stacks(session.Matrix),
        };
        if (session.FreeMatrix.Count > 0)
        {
            extend["fswf"] = Stacks(session.FreeMatrix);
        }

        if (last.CreditCoins > 0)
        {
            // The coins the Gongs took off the bar, the multiplier already in them (TDATA [1][4]: a cell of 500 at mul 4 is 2,000).
            // The client maps it to creditWinAmount (S/T531/DataStore9968.js:53) and reads nothing off it: it adds the cells up
            // itself from bRoll and mul. Sent because the recording sends it.
            extend["crAmt"] = last.CreditCoins;
        }

        return extend;
    }

    /// <summary>A spin as its <c>lastEvent</c> result carries it, with what it opened (S/T531/MainGameWriter9968.js:298-364).</summary>
    private static JsonObject Result(CungHyPhatTaiSpin spin, CoinBet bet, int wheelsTold)
    {
        var result = Spun(spin, bet);
        if (spin.FreeSpinsWon > 0)
        {
            // The free spins this Gong gave: ten from a paid spin, two more from a free one (the client adds them to what is left).
            result["fg"] = spin.FreeSpinsWon;
        }

        if (wheelsTold > 0)
        {
            // What the SESSION owes, not what this spin won: by the time the round runs out the Gong that locked the jackpot may
            // be nine spins back, and the client opens the wheel's board on this key alone
            // (S/T531/FreeGameWriter9968.js:255-288 reads bonusGame and pushes _newGameMode "bonusGame").
            result["bg"] = wheelsTold;
        }

        if (spin.FreeSpinsWon > 0 || spin.WheelsWon > 0)
        {
            // 🔴 Only a Gong that collected the free round or the jackpot is "featured": the four recorded spins that collected
            // credits alone carry no feature at all (TDATA [1][3], [1][4], [1][7], [1][8]). This one stays with the SPIN - it is
            // that Gong's own animation - while bg above waits for the round to end; on TDATA's session the two coincide,
            // the Gong there having locked the jackpot on the last free spin of the round.
            result["feature"] = Featured;
        }

        return result;
    }

    /// <summary>What a spin shows of itself, on a step and on a resume alike: the grid, the stacks, the bar and what it paid.</summary>
    private static JsonObject Spun(CungHyPhatTaiSpin spin, CoinBet bet)
    {
        var result = new JsonObject
        {
            ["matrix"] = Names(spin.Matrix),
            ["swf"] = Stacks(spin.Matrix),
            ["nudge"] = Nudges(),
            ["bRoll"] = Bar(spin.Bar),
            ["mul"] = spin.Multiplier,
        };
        if (spin.CreditCoins > 0)
        {
            result["crAmt"] = spin.CreditCoins;
        }

        if (spin.WonCoins > 0)
        {
            // What this spin paid: its lines AND what its Gongs took off the bar (TDATA [1][3]: 85 coins of lines and 1,000 of the
            // bar at a coin of 10,000 make wAmt 10,850,000).
            result["wAmt"] = bet.Pay(spin.WonCoins);
        }

        if (spin.Wins.Count > 0)
        {
            result["pLines"] = Lined(spin.Wins, bet);
        }

        return result;
    }

    /// <summary>The paid spin the session was opened by, read back from what the session keeps of it.</summary>
    private static CungHyPhatTaiSpin Paid(CungHyPhatTaiSession session) =>
        CungHyPhatTaiSpin.Read(session.Matrix, session.Bar, CungHyPhatTaiReels.PaidMultiplier, free: false);

    /// <summary>The last free spin of the session; only called when the session has played one.</summary>
    private static CungHyPhatTaiSpin LastFree(CungHyPhatTaiSession session) =>
        CungHyPhatTaiSpin.Read(session.FreeMatrix, session.FreeBar, session.Multiplier, free: true);

    private static string ModeOf(PlayCommand command) => command switch
    {
        PlayCommand.NormalSpin => "normal",
        PlayCommand.FreeSpin => "free",
        PlayCommand.MiniGame => "bonus",
        _ => throw new ArgumentOutOfRangeException(nameof(command), command, "Cung Hỷ Phát Tài plays a paid spin, a free spin and a turn of the wheel."),
    };

    private static JsonArray Shape() => new([.. Format.Select(rows => (JsonNode)rows)]);

    private static JsonArray Nudges() => new([.. Format.Select(_ => (JsonNode)NoNudge)]);

    /// <summary>The cells as both the wire and the history read them: by reel, exactly as the rules keep them.</summary>
    private static JsonArray Names(IReadOnlyList<short> cells) => new([.. cells.Select(cell => (JsonNode)NameOf(cell))]);

    /// <summary>The five cells of the bonus bar, by name (<see cref="CungHyPhatTaiBar.NameOf"/>): "FR", "JP" or the credits.</summary>
    private static JsonArray Bar(IReadOnlyList<int> cells) => new([.. cells.Select(cell => (JsonNode)CungHyPhatTaiBar.NameOf(cell))]);

    /// <summary>
    /// The Wild stack of each reel. This version's Wild lands as a whole reel of three or not at all
    /// (<see cref="CungHyPhatTaiReels"/>), and the Gong only ever rides such a reel, so a reel is one of three things: no stack,
    /// a stack with the Gong, or a stack without it.
    /// </summary>
    private static JsonArray Stacks(IReadOnlyList<short> cells)
    {
        var stacks = new JsonArray();
        for (var reel = 0; reel < Reels; reel++)
        {
            var wild = false;
            var gong = false;
            for (var row = 0; row < Rows; row++)
            {
                var cell = cells[(reel * Rows) + row];
                wild |= cell == Wild;
                gong |= cell == Gong;
            }

            stacks.Add(gong ? GongStack : wild ? WildStack : NoStack);
        }

        return stacks;
    }

    private static JsonArray Lined(IReadOnlyList<PayLineWin> wins, CoinBet bet) =>
        new([.. Texts(wins, bet).Select(text => (JsonNode)text)]);

    /// <summary>
    /// A line's win as the client parses it (T249/utils.js convertPayLine, bound by S/T531/DataStore9968.js): the line, how many
    /// cells ran, the money with two decimals and the symbol — "5;5;250000.00;Q", TDATA [1][3]. The line is 1-based, as
    /// <see cref="LineTable.Read"/> numbers it, and the wins come ordered by line.
    /// </summary>
    private static IEnumerable<string> Texts(IReadOnlyList<PayLineWin> wins, CoinBet bet) =>
        wins.Select(win => string.Create(
            CultureInfo.InvariantCulture,
            $"{win.Line};{win.Run};{Cc30SlotFrame.Decimals(bet.Pay(win.Coins))};{NameOf(win.Symbol)}"));
}
