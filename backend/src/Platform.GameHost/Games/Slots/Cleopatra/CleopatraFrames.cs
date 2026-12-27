using System.Globalization;
using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Games.Slots.Cleopatra;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.Infrastructure.Games.Slots.Cc30;
using static Games.Slots.Cleopatra.CleopatraSymbols;

namespace Platform.GameHost.Games.Slots.Cleopatra;

/// <summary>
/// Bí Mật Cleopatra's frames, key for key as the recorded server sent them
/// (ktek_slot_9988/_frompack/TutorialData9988_VND.json, called TDATA below — thirty-three frames over five sessions, the last of
/// them three gamble rounds; docs/cong/go88/HOP-DONG-BI-MAT-CLEOPATRA.md). Its client has no USE_SHORT_PARAM, so every name is
/// the long one and a step rides under the service and a <c>data</c> (<see cref="Cc30SlotDialect.Long"/>); a boolean is a real
/// JSON boolean; a key the recording leaves out at zero is left out (<c>freeGameRemain</c>, <c>bonusGameRemain</c>,
/// <c>gambleSpin</c>, and <c>winAmount</c> where nothing was paid).
/// <para>
/// 🔴 ONE layout everywhere: the wire's <c>matrix</c>, the session's <c>normalGameMatrix</c> and the history's
/// <c>matrixResult</c> are all laid out BY REEL — <c>i[reel][row] = t[reel * rows + row]</c>, the client's
/// convertSlotMatrixTBLR (T249/utils.js:413-423), which every reader of this game uses (T511/DataStore9988.js:30,
/// T517/SlotTableHistory9988.js:7). The rules keep their cells by reel too, so nothing is reordered here.
/// </para>
/// A = ktek_slot_9988/scripts.
/// </summary>
internal sealed class CleopatraFrames : ICc30SlotFrames
{
    public const string ServiceId = "9988";

    /// <summary>A/T511/Config9988.js:79 JP_PREFIX_EVENT: what the client strips off a pool's key before reading the rest.</summary>
    public const string Prefix = "AICAP_JP_";

    /// <summary>A/T511/Config9988.js:92 TABLE_FORMAT: the rows of each reel, which every grid of this game carries beside it.</summary>
    private static readonly int[] Shape = [Rows, Rows, Rows, Rows, Rows];

    /// <summary>
    /// What the client is told the gamble offers on a paid spin it may be played on (TDATA step 1, <c>gambleGame</c>: 5). Nothing
    /// of this client reads it — its gamble director takes the count from its own GAMBLE_TOTAL_PLAY_TIMES
    /// (A/T511/GambleGameDirector9988.js:111, A/T511/SlotGameWriter9988.js:973) — and it is written because the recording has it.
    /// </summary>
    private const int GambleOffered = CleopatraGame.GambleRounds;

    /// <summary>
    /// The window the client counts down before it collects a win by itself, and when that window opened. 🔴 Both are 0, as the
    /// recorded step that the gamble rounds were played off carries them (TDATA step 27): the client then takes its own clock and
    /// gives the player 58 s (A/T511/SlotGameDirector9988.js:347 and A/T511/GambleGameDirector9988.js:87 both fall back to
    /// <c>new Date().getTime() + 58e3</c>, and A/T511/CountDownGamble9988.js:70-75 counts from there). Writing a real epoch here
    /// would mean a clock in the frames, which this family does not have — <see cref="Cc30SlotHosting"/> builds them with no
    /// services — and the server holds no deadline of its own: a win stands to be gambled until the player spins again.
    /// </summary>
    private const int ExpiresIn = 0;

    private const int OpenedAt = 0;

    Cc30SlotDialect ICc30SlotFrames.Dialect => Cc30SlotDialect.Long;

    public string PoolPrefix => Prefix;

    /// <summary>
    /// 243 ways, not fixed lines: the cell of a history row shows its own "243" where this is null
    /// (A/T517/BetCellHistory9988.js:55). PAY_LINE_LENGTH 50 of A/T511/Config9988.js:86 is dead for this — nothing of the client
    /// reads it as a line count, and Sprites/Info_Page1.png says "Game 243".
    /// </summary>
    JsonNode? ICc30SlotFrames.BettingLines => null;

    /// <summary>
    /// The join's <c>extendData</c>: the five bet levels alone (T310/Director.js:326-332 reads <c>mBet</c> and keys each entry by
    /// the FIRST CHARACTER of its key). The game carries nothing from one session to the next and its one extra level costs
    /// nothing, so there is no <c>eb</c>.
    /// </summary>
    JsonObject ICc30SlotFrames.Extend(Cc30SlotCarries carries) => new()
    {
        ["mBet"] = Cc30SlotFrame.Ladder([.. CleopatraGame.Ladder.All.Select(bet => bet.TotalBet)]),
    };

    public JsonObject Step(Cc30SlotPlayed played, string userId)
    {
        ArgumentNullException.ThrowIfNull(played);
        var shown = CleopatraGame.ReadShown(played.Shown);
        if (played.Command == PlayCommand.GambleSpin)
        {
            return Round(played, shown);
        }

        var bet = BetOf(played.BetLevel, played.ExtraLevel, played.SessionId);
        var session = shown.After;
        var frame = Head(played.PublicId, played.CommandId, played.Version);
        frame["betId"] = played.BetId;
        Body(frame, session, bet, played.SessionWon);
        frame["isFinished"] = played.Finished;
        frame["isTrialMode"] = false;
        frame["extend"] = Extended(session);
        frame["lastEvent"] = Last(played, shown, bet);
        return frame;
    }

    /// <summary>
    /// An open session as the join's <c>&lt;userId&gt;</c> carries it. The client resumes it from the frame's own keys —
    /// A/T511/SlotGameWriter9988.js:26-45 reads <c>normalGameMatrix</c>, <c>normalGamePayLines</c>, <c>normalGameTableFormat</c>,
    /// <c>freeGameMatrix</c>, <c>freeGameRemain</c>, <c>bonusGameRemain</c>, <c>winAmount</c>, <c>betId</c>, and the whole of
    /// <c>extend</c> — which is why a step carries nearly all of them too: this client replaces the whole session with each
    /// frame it is sent (A/T511/DataStore9988.js:36).
    /// <para>
    /// 🔴 It must carry a <c>lastEvent</c> all the same, with ONE of the four result keys: the resume runs through the same
    /// reader as a step (T310/Writer.makeScriptResume → A/T511/DataStore9988.js:34-63), which reads <c>t.lastEvent</c> and then
    /// <c>bonusGameResult</c> / <c>freeGameResult</c> / <c>gambleResult</c> / <c>normalGameResult</c>; with none it throws on
    /// <c>undefined</c> and the scene dies on the way back in. The paid spin's is the one chosen: the resume reads the live
    /// state out of the frame's own keys, not out of the lastEvent, and the paid grid is what the client draws behind both the
    /// bonus board and the free game.
    /// </para>
    /// 🔴 And it carries two keys no step does: <c>freeGameMatrix</c>, the last free spin's grid, which a step never sends
    /// because the step's own lastEvent holds it; and <c>extend.bonusTransform</c> / <c>extend.bonus1Transform</c>, which the
    /// resume reads for the bonus board it hands to the bonus game (:70-98). Those two are the board AS IT STANDS, not as the
    /// last respin landed: the collecting the "transform" pair is there to animate is long over by the time a session is
    /// resumed.
    /// </summary>
    public JsonObject Resume(Cc30OpenSession open, string userId)
    {
        ArgumentNullException.ThrowIfNull(open);
        var session = CleopatraGame.Read(open.State);
        var bet = BetOf(open.BetLevel, open.ExtraLevel, open.SessionId);
        var frame = Head(open.PublicId, null, open.Version);
        frame["betId"] = string.Concat(BetLadder.KeyOf(open.BetLevel), open.ExtraLevel.ToString(CultureInfo.InvariantCulture));
        Body(frame, session, bet, open.Won);
        if (session.FreeMatrix.Count > 0)
        {
            frame["freeGameMatrix"] = Names(session.FreeMatrix);
        }

        frame["isFinished"] = false;
        frame["isTrialMode"] = false;
        var extend = Extended(session);
        if (extend["bonus"] is { } scarabs)
        {
            extend["bonusTransform"] = scarabs.DeepClone();
        }

        if (extend["bonus1"] is { } ra)
        {
            extend["bonus1Transform"] = ra.DeepClone();
        }

        frame["extend"] = extend;
        frame["lastEvent"] = new JsonObject { ["normalGameResult"] = Paid(session, bet, offersGamble: false) };
        return frame;
    }

    /// <summary>
    /// The player taking their win instead of gambling it (<c>gg</c> with a <c>totalBet</c> of 0,
    /// A/T511/GambleGameDirector9988.js:595): nothing is staked, nothing is written, and the money is already in the wallet —
    /// the session that won it paid it. The frame is a gamble round that moved nothing: <c>gambleResult</c> with no
    /// <c>gambleSpin</c>, which is what makes the client leave the gamble (A/T511/SlotGameWriter9988.js:486-516 exits on
    /// <c>!gambleSpin</c>), and the win it keeps.
    /// <para>
    /// 🔴 The <c>id</c> is the command's own, not the id of the session being collected. The client counts versions only while
    /// the frame's id is the one it holds (GSS:838-868 <c>_checkMismatchData</c>, which checks nothing when the id differs), so
    /// re-sending the collected session's id at its own version would read as a step out of order and kill the scene.
    /// </para>
    /// </summary>
    public JsonObject Collected(Guid publicId, long won, string commandId)
    {
        var frame = Head(publicId, commandId, 1);
        if (won > 0)
        {
            frame["winAmount"] = won;
        }

        frame["expiredTime"] = ExpiresIn;
        frame["savedTimeOfPlaySession"] = OpenedAt;
        frame["lastEvent"] = new JsonObject { ["gambleResult"] = new JsonObject(), ["commandId"] = commandId };
        frame["isFinished"] = true;
        frame["isTrialMode"] = false;
        return frame;
    }

    // ---------------------------------------------------------------------------------------------------------------------------
    // A step's frame
    // ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// A gamble round, which is a session of its own and so carries no board and no bet (TDATA steps 28 to 30: the id, the
    /// service, the command, the version, the win, the two times, the lastEvent and the flags — nothing else).
    /// <para>
    /// 🔴 <c>isFinished</c> is the round's own, as the recording wrote it: false while rounds are left (TDATA v14 and v15,
    /// <c>gambleSpin</c> 4 and 3), true on the round that ends the gamble (TDATA v16, a <c>gambleResult</c> with no
    /// <c>gambleSpin</c>) — which is the loss, and the fifth round won. It is NOT <c>played.Finished</c>: the session row of a
    /// round is finished the moment it is written, because what the player holds is in the wallet after every round, and a frame
    /// saying so would let <c>_checkGambleAvailable</c> offer the gamble a second time over the round still being played
    /// (A/T511/SlotGameWriter9988.js:928-935 wants <c>isFinished</c> and a win). Leaving instead costs nothing: the join resumes
    /// only a session that is NOT finished (GSS:1129) and the store holds none open, so the client simply starts afresh.
    /// </para>
    /// <para>
    /// Each round carries the id of its OWN session at version 1, where the recorded server kept one id and counted on from the
    /// slot session's version (14, 15, 16). Both read the same to the client: it counts versions only while the frame's id is the
    /// one it holds (GSS:838-868 <c>_checkMismatchData</c>).
    /// </para>
    /// </summary>
    private static JsonObject Round(Cc30SlotPlayed played, CleopatraShown shown)
    {
        var round = shown.Round ?? throw new InvalidOperationException($"Step {played.Version} of session {played.SessionId} is a gamble round that shows none.");
        var frame = Head(played.PublicId, played.CommandId, played.Version);
        if (played.SessionWon > 0)
        {
            frame["winAmount"] = played.SessionWon;
        }

        frame["expiredTime"] = ExpiresIn;
        frame["savedTimeOfPlaySession"] = OpenedAt;
        var result = new JsonObject();
        if (round.RoundsLeft > 0)
        {
            result["gambleSpin"] = round.RoundsLeft;
        }

        frame["lastEvent"] = new JsonObject { ["gambleResult"] = result, ["commandId"] = played.CommandId };
        frame["isFinished"] = round.RoundsLeft == 0;
        frame["isTrialMode"] = false;
        return frame;
    }

    private static JsonObject Head(Guid publicId, string? commandId, int version)
    {
        var frame = new JsonObject
        {
            ["id"] = publicId.ToString("D"),
            ["serviceId"] = ServiceId,
        };
        if (commandId is not null)
        {
            frame["commandId"] = commandId;
        }

        frame["version"] = version;
        return frame;
    }

    /// <summary>
    /// What a frame carries of the session itself, the same on a step and on a resume: the paid spin's grid and ways, which ride
    /// on every frame of the session to its last (TDATA, all twenty-seven board frames), and the counts of whichever of the two
    /// modes the spin opened.
    /// </summary>
    /// <param name="won">What the whole session has paid into the wallet so far: its ways, its board and its pool.</param>
    private static void Body(JsonObject frame, CleopatraSession session, CoinBet bet, long won)
    {
        if (won > 0)
        {
            frame["winAmount"] = won;
        }

        // The session's jackpot, which the recorded frames carry from the step that popped it to the session's last (TDATA steps
        // 10 to 14, "winJackpotAmount": 50002000 five times over). It is not a field of the session: the rules count coins, the
        // pool pays money, and the difference between what the session has paid and what its coins are worth IS the pool's share.
        // Nothing of THIS client reads it (only the slotlib stack's writer and the tutorial's player do:
        // T329/SlotGameWriter.js:337, T309/TutorialMgr.js:503), but the recording writes it, so it is written.
        var jackpot = checked(won - bet.Pay(session.WonCoins));
        if (jackpot > 0)
        {
            frame["winJackpotAmount"] = jackpot;
        }

        frame["normalGameMatrix"] = Names(session.Matrix);
        frame["normalGameTableFormat"] = Format();
        if (session.Wins.Count > 0)
        {
            frame["normalGamePayLines"] = Lines(session.Wins, bet, null);
            frame["normalGameWinAmount"] = bet.Pay(session.Wins.Sum(win => win.Coins));
        }

        if (session.FreeTotal > 0)
        {
            if (session.FreeLeft > 0)
            {
                frame["freeGameRemain"] = session.FreeLeft;
            }

            frame["freeGameTotal"] = session.FreeTotal;
            if (session.FreeMatrix.Count > 0)
            {
                frame["freeGameTableFormat"] = Format();
                frame["freeGameWinAmount"] = bet.Pay(session.FreeWonCoins);
            }
        }

        if (OpenedBonus(session))
        {
            if (session.BonusLeft > 0)
            {
                frame["bonusGameRemain"] = session.BonusLeft;
            }

            frame["bonusGameTotal"] = CleopatraBonus.Respins;

            // Always 1 in the recording, and read by no director of this game (its bonus extends T329/SlotGameDirector, not the
            // T315/MiniGameDirector that reads it): one bonus game a session, and the session has one.
            frame["bonusPlayRemain"] = 1;
        }
    }

    /// <summary>
    /// The frame's <c>extend</c>: the scarabs of the paid spin, the bonus board as it stands, and the gamble's two times. The
    /// board keys are written whenever the paid spin laid a scarab AT ALL — the recorded spin of one scarab, far short of the
    /// five the bonus game needs, still carried <c>bonusListInNormal</c>, <c>bonus</c> and <c>totalBonusCredit</c> (TDATA step
    /// 4), because the client paints the number on the scarab of the normal grid.
    /// </summary>
    private static JsonObject Extended(CleopatraSession session)
    {
        var extend = new JsonObject();
        var laid = session.Laid.Holding(Scarab);
        if (laid.Count > 0)
        {
            extend["bonusListInNormal"] = Marks(laid);
        }

        var scarabs = session.Board.Holding(Scarab);
        if (scarabs.Count > 0)
        {
            extend["bonus"] = Marks(scarabs);
        }

        var ra = session.Board.Holding(Ra);
        if (ra.Count > 0)
        {
            extend["bonus1"] = Marks(ra);
        }

        // The board's own cells, once a respin has changed it: before the first one the board IS what the paid spin laid, and the
        // recording sends no bonusMatrix (TDATA steps 4 and 15 against 16 onwards).
        if (!session.Board.Cells.SequenceEqual(session.Laid.Cells))
        {
            extend["bonusMatrix"] = Names(session.Board.Cells);
        }

        if (session.Board.Total > 0)
        {
            extend["totalBonusCredit"] = session.Board.Total;
        }

        extend["expiredTime"] = ExpiresIn;
        extend["savedTimeOfPlaySession"] = OpenedAt;
        return extend;
    }

    /// <summary>The step's own result, under the key that tells the client which mode it belongs to.</summary>
    private static JsonObject Last(Cc30SlotPlayed played, CleopatraShown shown, CoinBet bet)
    {
        var last = new JsonObject();
        switch (played.Command)
        {
            case PlayCommand.NormalSpin when shown.Spin is { } spin:
                last["normalGameResult"] = Paid(shown.After, bet, played.Finished && played.SessionWon > 0, spin);
                break;

            case PlayCommand.FreeSpin when shown.Free is { } free:
            {
                var result = new JsonObject { ["matrix"] = Names(free.Matrix) };
                if (free.WonCoins > 0)
                {
                    result["winAmount"] = bet.Pay(free.WonCoins);
                }

                if (free.Wins.Count > 0)
                {
                    result["payLines"] = Lines(free.Wins, bet, free.Multiplier);
                }

                // The pool as one string, "key;amount with two decimals" (TDATA step 10, "AICAP_JP_5_GRAND;50002000.00"), which the
                // client splits itself (A/T511/SlotGameWriter9988.js:524-525).
                if (played.JackpotTier is { } tier)
                {
                    result["jackpotInfo"] = PoolKey(played.BetLevel, tier) + ";" + Cc30SlotFrame.Decimals(checked(played.JackpotWon + played.Boost));
                }

                last["freeGameResult"] = result;
                break;
            }

            case PlayCommand.MiniGame when shown.Respin is { } respin:
            {
                // Both boards: the one that stays, which the client keeps, and the one that landed, which it animates the
                // collecting from (A/T511/SlotGameWriter9988.js:204-219 shows the transform first where there is one).
                var result = new JsonObject
                {
                    ["matrix"] = Names(respin.Board.Cells),
                    ["matrixTransform"] = Names(respin.Landed.Cells),
                };
                Marked(result, "bonus", respin.Board.Holding(Scarab));
                Marked(result, "bonusTransform", respin.Landed.Holding(Scarab));
                // Ra is sent at what it HOLDS in both keys, the board's and the transform's: the recorded respin that landed two
                // at once wrote "0;424", "10;424" in bonus1Transform as well, though at the moment of landing they held nothing
                // yet (TDATA step 16), and every later respin keeps the two the same.
                Marked(result, "bonus1", respin.Board.Holding(Ra));
                Marked(result, "bonus1Transform", respin.Board.Holding(Ra));
                result["totalBonusCredit"] = respin.Board.Total;
                if (shown.BonusPaidCoins > 0)
                {
                    result["winAmount"] = bet.Pay(shown.BonusPaidCoins);
                }

                last["bonusGameResult"] = result;
                break;
            }

            default:
                throw new InvalidOperationException($"Step {played.Version} of session {played.SessionId} shows nothing of its command {played.Command}.");
        }

        // The client matches a state-pushed by the step's own commandId and its lastEvent's (GSS:819-821): both are this command.
        last["commandId"] = played.CommandId;
        return last;
    }

    /// <summary>
    /// The paid spin as a <c>normalGameResult</c>: its grid, what it paid, what it opened, and the scarabs it laid.
    /// </summary>
    /// <param name="offersGamble">Whether the session ended here with a win, so the client may gamble it (TDATA step 1).</param>
    /// <param name="spin">The spin as the step showed it; the session's own grid on a resume, which is the same grid.</param>
    private static JsonObject Paid(CleopatraSession session, CoinBet bet, bool offersGamble, CleopatraSpin? spin = null)
    {
        var wins = spin?.Wins ?? session.Wins;
        var result = new JsonObject { ["matrix"] = Names(spin?.Matrix ?? session.Matrix) };
        if (offersGamble)
        {
            result["gambleGame"] = GambleOffered;
        }

        if (wins.Count > 0)
        {
            result["winAmount"] = bet.Pay(wins.Sum(win => win.Coins));
            result["payLines"] = Lines(wins, bet, null);
        }

        if (session.FreeTotal > 0)
        {
            result["freeGame"] = session.FreeTotal;
        }

        if (OpenedBonus(session))
        {
            result["bonusGame"] = CleopatraBonus.Respins;
        }

        Marked(result, "bonus", session.Laid.Holding(Scarab));
        return result;
    }

    // ---------------------------------------------------------------------------------------------------------------------------
    // The history's detail (docs/HOP-DONG-SLOT-CC30.md §13): A/T517/BetDetailHistory9988.js, A/T517/SlotTableHistory9988.js and
    // A/T517/GambleHistory9988.js over cc-common T328/BetDetailHistory.js, T328/SlotHistorySummary.js and T328/SlotTableHistory.js.
    // ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The steps of the session as its detail lists them (BetDetailHistory.js:279-315): "index:mode:…", the index the one …Details
    /// is asked with. A free spin's third field is 1, which is what makes the client number it Free1, Free2 … instead of Topup
    /// (:298 — this game's BetHistory sets no hasFreespinOption, having no option to set); a respin is <c>bonus</c>, numbered by
    /// the client. 🔴 A gamble round's mode holds the word "gamble", which is how the detail knows to skip its paging and show
    /// the gamble card instead (A/T517/BetDetailHistory9988.js:74, :91).
    /// </summary>
    public JsonArray HistoryScroll(Cc30SessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var scroll = new JsonArray();
        for (var index = 0; index < session.Steps.Count; index++)
        {
            var played = session.Steps[index];
            var free = played.Command == PlayCommand.FreeSpin ? 1 : 0;
            scroll.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"{index}:{ModeOf(played.Command)}:{free}:0:0:{(played.JackpotTier is null ? 0 : 1)}"));
        }

        return scroll;
    }

    /// <summary>The session as its detail opens it (SlotHistorySummary.js:51-105), and as its row of getHistoryUserSpins is built from.</summary>
    public JsonObject HistorySummary(Cc30SessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        long normal = 0;
        long free = 0;
        long bonus = 0;
        long jackpot = 0;
        var spins = 0;
        var pops = new JsonArray();
        foreach (var played in session.Steps)
        {
            normal += played.Command == PlayCommand.NormalSpin ? played.Won : 0;
            free += played.Command == PlayCommand.FreeSpin ? played.Won : 0;
            bonus += played.Command == PlayCommand.MiniGame ? played.Won : 0;
            jackpot += checked(played.JackpotWon + played.Boost);
            spins = Math.Max(spins, CleopatraGame.ReadShown(played.Shown).After.FreeTotal);
            if (played.JackpotTier is { } tier)
            {
                pops.Add(new JsonObject
                {
                    ["id"] = PoolKey(played.BetLevel, tier),
                    ["amt"] = checked(played.JackpotWon + played.Boost),
                });
            }
        }

        var first = session.Steps.Count > 0 ? session.Steps[0] : throw new InvalidOperationException("A Bí Mật Cleopatra session of no step.");
        var bet = BetOf(first.BetLevel, first.ExtraLevel, first.SessionId);
        return new JsonObject
        {
            ["sessionId"] = session.PublicId.ToString("D"),
            ["totalBetAmount"] = session.TotalBet,
            ["betDenom"] = bet.Coin,
            ["totalWinAmount"] = session.Won,
            ["totalNormalWinAmount"] = normal,
            ["totalFreeWinAmount"] = free,
            ["totalBonusWinAmount"] = bonus,
            ["totalJpWinAmount"] = jackpot,
            ["freeGameTotal"] = spins,

            // No option to choose: the summary's "Chọn FreeGame / Chọn Topup" lines are the 1 and the 2 of this, and 0 shows neither.
            ["selectedOption"] = 0,
            ["jpInfo"] = pops,
        };
    }

    /// <summary>
    /// A step of the session as its detail shows it (SlotTableHistory.js:33-58, A/T517/SlotTableHistory9988.js:19-58): the grid by
    /// reel, the mode, the coin, the ways as the text of a list, and — on a free spin — the free spins left, which is what the
    /// client turns into the multiplier it shows (:91-94, <c>10 - remainingFreeSpins</c>). A gamble round shows no grid at all:
    /// its card reads the win and the hand alone (A/T517/GambleHistory9988.js:25-42).
    /// </summary>
    public JsonObject? HistoryStep(Cc30SessionRecord session, int index, string userId)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (index < 0 || index >= session.Steps.Count)
        {
            return null;
        }

        var played = session.Steps[index];
        var shown = CleopatraGame.ReadShown(played.Shown);
        if (shown.Round is { } round)
        {
            return new JsonObject
            {
                ["totalWinAmount"] = played.Won,
                ["extraData"] = new JsonObject { ["userSelected"] = round.Option == CleopatraGame.RightHand ? "RIGHT" : "LEFT" },
            };
        }

        var bet = BetOf(played.BetLevel, played.ExtraLevel, played.SessionId);
        var after = shown.After;
        var board = shown.Respin?.Board;
        var cells = board?.Cells ?? shown.Free?.Matrix ?? after.Matrix;
        var item = new JsonObject
        {
            ["mode"] = ModeOf(played.Command),
            ["matrixResult"] = Names(cells),
            ["matrixFormat"] = Format(),
            ["betDenom"] = bet.Coin,
            ["remainingFreeSpins"] = after.FreeLeft,
            ["winAmount"] = played.Won,
            ["extraData"] = Painted(board ?? after.Laid),
        };
        if (played.JackpotTier is { } tier)
        {
            // One object, not a list: the detail reads latestWinJackpotInfo.jackpotAmount (BetDetailHistory.js:265-266, 446-452).
            item["latestWinJackpotInfo"] = new JsonObject
            {
                ["jackpotId"] = PoolKey(played.BetLevel, tier),
                ["jackpotAmount"] = checked(played.JackpotWon + played.Boost),
            };
        }

        return item;
    }

    /// <summary>
    /// A row of getHistoryUserSpins as the cell reads it (A/T517/BetCellHistory9988.js:56-58): a gamble round shows what it
    /// staked, not the bet of the session it came out of, and the word GambleX2 where a spin's row shows its 243 ways. The client
    /// reads <c>prevPlaySessionId</c> for whether this is such a row at all, so a row of any other kind carries no metaData.
    /// </summary>
    public JsonObject? HistoryRowMetaData(Cc30SessionLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.GambleFollows is { } previous
            ? new JsonObject
            {
                ["prevPlaySessionId"] = previous.ToString("D"),
                ["gambleUserBet"] = line.TotalBet,
            }
            : null;
    }

    // ---------------------------------------------------------------------------------------------------------------------------
    // What both halves write alike.
    // ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>Whether the paid spin of the session opened the bonus game: five scarabs, which the laid board still holds.</summary>
    private static bool OpenedBonus(CleopatraSession session) => session.Laid.Scarabs >= CleopatraBonus.ScarabsForBonus;

    private static string ModeOf(PlayCommand command) => command switch
    {
        PlayCommand.NormalSpin => "normal",
        PlayCommand.FreeSpin => "free",
        PlayCommand.MiniGame => "bonus",
        PlayCommand.GambleSpin => "gamble",
        _ => throw new ArgumentOutOfRangeException(nameof(command), command, "Not a command of Bí Mật Cleopatra."),
    };

    /// <summary>A pool's key, the family's shape over this version's prefix: what <see cref="ICc30SlotFrames.PoolKeyOf"/> gives, callable without an instance.</summary>
    private static string PoolKey(int betLevel, JackpotTier tier) => Cc30SlotFrame.PoolKey(Prefix, betLevel, tier);

    private static CoinBet BetOf(int betLevel, int extraLevel, long sessionId) =>
        CleopatraGame.Ladder.At(betLevel, extraLevel)
        ?? throw new InvalidOperationException($"Session {sessionId} is of no bet of Bí Mật Cleopatra.");

    private static JsonArray Format() => new([.. Shape.Select(rows => (JsonNode)rows)]);

    /// <summary>The cells by reel, each as the name its client knows it by.</summary>
    private static JsonArray Names(IReadOnlyList<short> cells) => new([.. cells.Select(cell => (JsonNode)NameOf(cell))]);

    /// <summary>
    /// What the cells of a board are worth, "cell;coins" ascending, which the client lays back out by reel
    /// (A/T511/DataStore9988.js:107-122 convertBonus: <c>cell / 3</c> is the reel, <c>cell % 3</c> the row).
    /// </summary>
    private static JsonArray Marks(IReadOnlyList<(int Cell, int Value)> held) =>
        new([.. held.Select(mark => (JsonNode)string.Create(CultureInfo.InvariantCulture, $"{mark.Cell};{mark.Value}"))]);

    private static void Marked(JsonObject result, string key, IReadOnlyList<(int Cell, int Value)> held)
    {
        if (held.Count > 0)
        {
            result[key] = Marks(held);
        }
    }

    /// <summary>The scarabs and Ra of a board as the history's grid paints them (A/T517/SlotTableHistory9988.js:36-41).</summary>
    private static JsonObject Painted(CleopatraBoard board)
    {
        var extra = new JsonObject();
        Marked(extra, "bonus", board.Holding(Scarab));
        Marked(extra, "bonus1", board.Holding(Ra));
        return extra;
    }

    private static JsonArray Lines(IReadOnlyList<WayWin> wins, CoinBet bet, int? multiplier) =>
        new([.. Texts(wins, bet, multiplier).Select(text => (JsonNode)text)]);

    /// <summary>
    /// A way's win as this client parses it (A/T511/DataStore9988.js:91-106, its own convertPayLine): the symbol, the money with
    /// two decimals, the reels of the run, the ways it takes, the coins of the table — and a sixth field, the multiplier, which
    /// the client reads as 1 where it is absent. A paid spin's line is five fields and a free spin's six, EVERY free spin's,
    /// the first one's ";1" included (TDATA step 5); the money of a free spin's line already has the multiplier in it (TDATA
    /// step 10: 40 coins × 27 ways × 5,000 × 6 = 32,400,000).
    /// </summary>
    /// <param name="multiplier">The free spin's multiplier, which puts the sixth field there; null for a paid spin's five.</param>
    private static IEnumerable<string> Texts(IReadOnlyList<WayWin> wins, CoinBet bet, int? multiplier) =>
        wins.Select(win => multiplier is { } times
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"{NameOf(win.Symbol)};{Cc30SlotFrame.Decimals(bet.Pay(checked(win.Coins * times)))};{win.Reels};{win.Ways};{win.Pay};{times}")
            : string.Create(
                CultureInfo.InvariantCulture,
                $"{NameOf(win.Symbol)};{Cc30SlotFrame.Decimals(bet.Pay(win.Coins))};{win.Reels};{win.Ways};{win.Pay}"));
}
