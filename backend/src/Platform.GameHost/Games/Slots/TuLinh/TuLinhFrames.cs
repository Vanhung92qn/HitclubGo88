using System.Globalization;
using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Games.Slots.TuLinh;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.Infrastructure.Games.Slots.Cc30;
using static Games.Slots.TuLinh.TuLinhSymbols;

namespace Platform.GameHost.Games.Slots.TuLinh;

/// <summary>
/// Kho Báu Tứ Linh's frames, key for key as the recorded server sent them (ktek_slot_9991/_frompack/TutorialData9991.json, called
/// TDATA below; docs/cong/go88/HOP-DONG-KHO-BAU-TU-LINH.md). Its client has no USE_SHORT_PARAM, so the names are the long ones and
/// a step rides under the service and a <c>data</c> (<see cref="Cc30SlotDialect.Long"/>) — and, unlike Ngũ Long, the names inside
/// <c>lastEvent</c>'s result are the long ones too (<c>matrix</c>, <c>winAmount</c>, <c>payLines</c>). A key the recording leaves
/// out is left out: no <c>winAmount</c> on a spin that paid nothing, no <c>freeGameRemain</c> at zero, no
/// <c>normalGamePayLines</c> without a way. T = ktek_slot_9991/scripts.
/// </summary>
internal sealed class TuLinhFrames : ICc30SlotFrames
{
    public const string ServiceId = "9991";

    /// <summary>Config9991.js JP_PREFIX_EVENT: what the client strips off a pool's key before reading the rest.</summary>
    public const string Prefix = "TL_JP_";

    /// <summary>Config9991.js TABLE_FORMAT: five reels of three, which every frame with a grid carries.</summary>
    private static readonly int[] PaidFormat = [Rows, Rows, Rows, Rows, Rows];

    /// <summary>
    /// The golden bowl's shape as its frames carry it: [3, 3, 3, 3], four columns of three (TDATA session 2). The detail's own
    /// reader lays the twelve out four to a row whatever this says (T328/SlotTableHistory4LBase.js renderBonusTable, <c>a % 4</c>).
    /// </summary>
    private static readonly int[] BowlFormat = [TuLinhBowl.Rows, TuLinhBowl.Rows, TuLinhBowl.Rows, TuLinhBowl.Rows];

    /// <summary>What <c>freeSpinOption</c> offers: FREE GAME or TOP UP, in that order (TDATA sessions 3 and 4).</summary>
    private static JsonArray Options() => new(TuLinhFreeTypes.FreeGame, TuLinhFreeTypes.TopUp);

    Cc30SlotDialect ICc30SlotFrames.Dialect => Cc30SlotDialect.Long;

    public string PoolPrefix => Prefix;

    /// <summary>
    /// The two ladders as the join carries them (T310/Director.js:326-332 splits each on "," and keys every entry by the FIRST
    /// character of its key, so one entry a level). <c>mBet</c> is Config9991.js STEPS, the eight coins; <c>eBet</c> is its
    /// EXTRA_BET_STEPS, the five counts of coins a spin stakes. 🔴 <c>eBet</c> is not optional: the client builds its extraBetList
    /// from it and reads that list on every spin click, and a join without it throws before the spin leaves the page (the trap Ngũ
    /// Long met first). Kho Báu Tứ Linh carries nothing from one session to the next.
    /// </summary>
    JsonObject ICc30SlotFrames.Extend(Cc30SlotCarries carries) => new()
    {
        ["mBet"] = Cc30SlotFrame.Ladder([.. TuLinhGame.Ladder.Coins]),
        ["eBet"] = Cc30SlotFrame.Ladder([.. TuLinhGame.Ladder.ExtraCoins]),
    };

    public JsonObject Step(Cc30SlotPlayed played, string userId)
    {
        ArgumentNullException.ThrowIfNull(played);
        var shown = TuLinhGame.ReadShown(played.Shown);
        var session = shown.After;
        var bet = BetOf(played.BetLevel, played.ExtraLevel, played.SessionId);
        var frame = Head(played.PublicId, played.Version, played.CommandId, played.BetId, played.Finished, userId);
        var jackpot = played.JackpotTier is null ? 0 : checked(played.JackpotWon + played.Boost);
        var pool = played.JackpotTier is { } tier ? PoolKeyOfBet(played.BetLevel, tier) : null;
        Boards(frame, session, bet);

        var last = new JsonObject();
        switch (played.Command)
        {
            case PlayCommand.NormalSpin when shown.Spin is { Free: false } spin:
            {
                last["normalGameResult"] = Drawn(spin, session, bet);
                break;
            }

            case PlayCommand.FreeSpinOption when shown.Spin is null:
            {
                // The choice draws no board: it says how many spins it granted, which free game they are, and repeats the
                // Scatters the TOP UP board is built on (TDATA session 3 frame 1, session 4 frame 1).
                last["freeGameOptionResult"] = new JsonObject
                {
                    ["freeSpin"] = shown.Granted,
                    ["freeGameType"] = session.FreeType,
                    ["scatter"] = Marks(session.Paid.Scatters),
                };
                break;
            }

            case PlayCommand.FreeSpin when session.FreeType == TuLinhFreeTypes.FreeGame && shown.Spin is { Free: true } spin:
            {
                last["freeGameResult"] = new JsonObject { ["freeGame"] = Gems(spin, session, bet, played.Won, jackpot, pool) };
                break;
            }

            case PlayCommand.FreeSpin when session.FreeType == TuLinhFreeTypes.TopUp && session.TopUp is { } board:
            {
                last["freeGameResult"] = new JsonObject { ["topUp"] = Filling(board, session, played.Won, jackpot, pool) };
                break;
            }

            case PlayCommand.MiniGame when shown.Pot > 0:
            {
                var pot = new JsonObject { ["symbolMini"] = (int)shown.Pot };
                if (pool is not null)
                {
                    // The bowl's own pop is told by key and amount, not by the "15;…" text the free games use
                    // (TDATA session 2 frame 7).
                    pot["jackpotId"] = pool;
                    pot["jackpot"] = jackpot;
                }

                last["bonusGameResult"] = pot;
                break;
            }

            default:
                throw new InvalidOperationException($"Step {played.Version} of session {played.SessionId} shows nothing of its command {played.Command}.");
        }

        // The client matches a state-pushed by the step's own commandId and its lastEvent's (GSS:819-821): both are this command.
        last["commandId"] = played.CommandId;
        frame["lastEvent"] = last;
        if (played.SessionWon > 0)
        {
            frame["winAmount"] = played.SessionWon;
        }

        if (played.JackpotTier is not null)
        {
            frame["winJackpotAmount"] = jackpot;
        }

        frame["extend"] = Extend(session, bet);
        return frame;
    }

    /// <summary>
    /// An open session as the join's <c>&lt;userId&gt;</c> carries it. 🔴 It must carry a <c>lastEvent</c> of exactly ONE result
    /// key, which is the group's own lesson from 625: the paid spin's while no free spin has been played, otherwise the last free
    /// one. Every number in it is read back out of the session, so a resume says what the step said. The pool of a bowl the
    /// session already paid is not repeated — the client's resume branches read <c>bonusGameRemain</c> and
    /// <c>extend.freeSpinOption</c> (T561/SlotGameWriter9991.js:14-230) and show the choice, not the banner that already played.
    /// </summary>
    public JsonObject Resume(Cc30OpenSession open, string userId)
    {
        ArgumentNullException.ThrowIfNull(open);
        var session = TuLinhGame.Read(open.State);
        var bet = BetOf(open.BetLevel, open.ExtraLevel, open.SessionId);
        var frame = Head(open.PublicId, open.Version, null, Cc30SlotPlayedBetId(open.BetLevel, open.ExtraLevel), finished: false, userId);
        Boards(frame, session, bet);

        var last = new JsonObject();
        if (session.FreePlayed > 0 && session.FreeType == TuLinhFreeTypes.TopUp && session.TopUp is { } board)
        {
            last["freeGameResult"] = new JsonObject
            {
                ["topUp"] = Filling(board, session, TuLinhGame.Pay(bet, session.FreeWonCoins), 0, null),
            };
        }
        else if (session.FreePlayed > 0 && session.LastFree is { } free)
        {
            last["freeGameResult"] = new JsonObject
            {
                ["freeGame"] = Gems(free, session, bet, TuLinhGame.Pay(bet, free.FreeCoins(session.Paid.ScatterCredits)), 0, null),
            };
        }
        else
        {
            last["normalGameResult"] = Drawn(session.Paid, session, bet);
        }

        frame["lastEvent"] = last;
        if (open.Won > 0)
        {
            frame["winAmount"] = open.Won;
        }

        frame["extend"] = Extend(session, bet);
        return frame;
    }

    /// <summary>
    /// The three boards every frame of a session carries: the paid spin's, the golden bowl's once a pot is open, and the free
    /// game's once there is one (TDATA, where every frame from the first carries <c>normalGame*</c>).
    /// </summary>
    private static void Boards(JsonObject frame, TuLinhSession session, CoinBet bet)
    {
        frame["normalGameMatrix"] = Names(session.Paid.Matrix);
        frame["normalGameTableFormat"] = Format(PaidFormat);

        // The Scatter pays no line of its own, so a board of Scatters alone carries neither key (TDATA session 1).
        if (session.Paid.Wins.Count > 0)
        {
            frame["normalGamePayLines"] = Lines(session.Paid, bet);
            frame["normalGameWinAmount"] = TuLinhGame.Pay(bet, session.Paid.LineCoins);
        }

        if (session.HasBowl)
        {
            frame["bonusGameTotal"] = 1;
            if (session.Phase == TuLinhPhase.Bowl)
            {
                frame["bonusGameRemain"] = 1;
                frame["bonusPlayRemain"] = session.BowlLeft;
            }

            // The opening spin's frame has no grid of pots yet, only the count: the grid comes with the first one opened
            // (TDATA session 2, frame 0 against frames 1 to 7).
            if (session.Open.Any(pot => pot != 0))
            {
                frame["bonusGameMatrix"] = new JsonArray([.. session.Open.Select(pot => (JsonNode)(int)pot)]);
                frame["bonusGameTableFormat"] = Format(BowlFormat);
            }
        }

        if (session.FreeTotal > 0)
        {
            frame["freeGameTotal"] = session.FreeTotal;
            if (session.FreeLeft > 0)
            {
                frame["freeGameRemain"] = session.FreeLeft;
            }

            // 🔴 TOP UP shows the PAID board until its first spin: the client reads it to learn where the six sticky Scatters
            // fell (TDATA session 3 frame 1, which carries the paid grid under freeGameMatrix). FREE GAME carries none until it
            // has spun (session 4 frame 1 has no freeGameMatrix at all).
            var board = session.FreeType == TuLinhFreeTypes.TopUp
                ? session.FreePlayed == 0 ? session.Paid.Matrix : session.TopUp!.Matrix
                : session.LastFree?.Matrix;
            if (board is not null)
            {
                frame["freeGameMatrix"] = Names(board);
                frame["freeGameTableFormat"] = Format(PaidFormat);
            }

            if (session.FreeType == TuLinhFreeTypes.FreeGame && session.LastFree is { Wins.Count: > 0 } free)
            {
                frame["freeGamePayLines"] = Lines(free, bet);
            }

            // What the free spins have paid so far. TOP UP pays once, at its last spin, so this appears only there.
            if (session.FreeWonCoins > 0)
            {
                frame["freeGameWinAmount"] = TuLinhGame.Pay(bet, session.FreeWonCoins);
            }
        }
    }

    /// <summary>
    /// A paid spin's result: its board, what its ways paid, its Scatters, the choice it opened and the bowl it opened
    /// (TDATA sessions 0 to 4, frame 0 of each).
    /// </summary>
    private static JsonObject Drawn(TuLinhSpin spin, TuLinhSession session, CoinBet bet)
    {
        var result = new JsonObject { ["matrix"] = Names(spin.Matrix) };
        if (spin.OpensFreeGame)
        {
            result["freeSpinOption"] = Options();
        }

        if (session.HasBowl)
        {
            result["bonusGame"] = 1;
        }

        var won = TuLinhGame.Pay(bet, spin.LineCoins);
        if (won > 0)
        {
            result["winAmount"] = won;
        }

        if (spin.Wins.Count > 0)
        {
            result["payLines"] = Lines(spin, bet);
        }

        Scatters(result, spin, bet);
        return result;
    }

    /// <summary>
    /// A FREE GAME spin's result: its board, what it paid — its ways and the round's Scatter credit once for every green gem —
    /// the credit added up over the round, and the pool it popped (TDATA session 4). <c>winScatterAmount</c> rides on every one of
    /// them, won or not: it is what ONE gem is worth, which the client prints on the gem.
    /// </summary>
    private static JsonObject Gems(TuLinhSpin spin, TuLinhSession session, CoinBet bet, long won, long jackpot, string? pool)
    {
        var result = new JsonObject { ["matrix"] = Names(spin.Matrix) };
        if (won > 0)
        {
            result["winAmount"] = won;
        }

        if (session.GemCoins > 0)
        {
            result["totalScatterCredit"] = session.GemCoins;
        }

        result["winScatterAmount"] = TuLinhGame.Pay(bet, session.Paid.ScatterCredits);
        if (spin.Wins.Count > 0)
        {
            result["payLines"] = Lines(spin, bet);
        }

        if (pool is not null)
        {
            result["jackpotInfo"] = JackpotInfo(pool, jackpot);
        }

        result["freeGameRealPlay"] = session.FreePlayed;
        return result;
    }

    /// <summary>
    /// A TOP UP spin's result: the sticky board, the three kinds of gem on it and their totals, and — at the round's last spin
    /// alone — what the whole board paid (TDATA session 3, where only frame 7 carries <c>winAmount</c>).
    /// </summary>
    private static JsonObject Filling(TuLinhTopUp board, TuLinhSession session, long won, long jackpot, string? pool)
    {
        var result = new JsonObject { ["matrix"] = Names(board.Matrix) };
        if (won > 0)
        {
            result["winAmount"] = won;
        }

        result["scatter"] = Marks(board.Blue);
        if (board.Green.Count > 0)
        {
            result["scatter1"] = Marks(board.Green);
        }

        if (board.Gold.Count > 0)
        {
            result["scatter2"] = Marks(board.Gold);
        }

        result["sumScatterInfo"] = Sums(board);
        if (pool is not null)
        {
            result["jackpotInfo"] = JackpotInfo(pool, jackpot);
        }

        result["freeGameRealPlay"] = session.FreePlayed;
        return result;
    }

    /// <summary>
    /// A frame's <c>extend</c>: the extra bet in play, the paid spin's Scatters (sticky all session), the choice still owed, the
    /// free game chosen and how far it has gone, and TOP UP's own gems.
    /// </summary>
    private static JsonObject Extend(TuLinhSession session, CoinBet bet)
    {
        // A string, not a number: Director9991.js keys the extra bets by the FIRST character of each key (T310/Director.js:326-332).
        var extend = new JsonObject
        {
            ["extraBetOption"] = session.ExtraLevel.ToString(CultureInfo.InvariantCulture),
        };
        Scatters(extend, session.Paid, bet);

        // The choice stays owed while no free game is chosen — including through a golden bowl played first, which is the very case
        // the client's first resume branch is written for (bonusGameRemain AND extend.freeSpinOption).
        if (session.FreeType == TuLinhFreeTypes.None && session.Paid.OpensFreeGame)
        {
            extend["freeSpinOption"] = Options();
        }
        else if (session.FreeType != TuLinhFreeTypes.None)
        {
            extend["freeGameType"] = session.FreeType;
        }

        if (session.GemCoins > 0)
        {
            extend["totalScatterCredit"] = session.GemCoins;
        }

        if (session.TopUp is { } board && session.FreePlayed > 0)
        {
            if (board.Green.Count > 0)
            {
                extend["scatter1"] = Marks(board.Green);
            }

            if (board.Gold.Count > 0)
            {
                extend["scatter2"] = Marks(board.Gold);
            }

            extend["sumScatterInfo"] = Sums(board);
        }

        if (session.FreePlayed > 0)
        {
            extend["freeGameRealPlay"] = session.FreePlayed;
        }

        return extend;
    }

    /// <summary>The paid spin's Scatters and what they are worth, as both a frame's extend and a result carry them.</summary>
    private static void Scatters(JsonObject carrier, TuLinhSpin spin, CoinBet bet)
    {
        if (spin.Scatters.Count == 0)
        {
            return;
        }

        carrier["scatter"] = Marks(spin.Scatters);
        carrier["winScatterCredit"] = spin.ScatterCredits;
        carrier["winScatterAmount"] = TuLinhGame.Pay(bet, spin.ScatterCredits);
    }

    // ---------------------------------------------------------------------------------------------------------------------------
    // The history's detail (docs/HOP-DONG-SLOT-CC30.md §13): T328/SlotTableHistory4LBase.js over the shared T328/SlotTableHistory.js,
    // with T328/BetDetailHistory.js and T556/BetCellHistory9991.js reading the row and the summary.
    // ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The steps as the detail lists them (BetDetailHistory.js:279-312): "index:mode:option", the index the one …Details is asked
    /// with. The third field names the free game, which is how the list tells "Free1" from "Topup1" (:297). The choice drew no
    /// board, so no index points at it.
    /// </summary>
    public JsonArray HistoryScroll(Cc30SessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var scroll = new JsonArray();
        for (var index = 0; index < session.Steps.Count; index++)
        {
            var played = session.Steps[index];
            if (played.Command == PlayCommand.FreeSpinOption)
            {
                continue;
            }

            var mode = Mode(played.Command);
            var option = played.Command == PlayCommand.FreeSpin ? TuLinhGame.ReadShown(played.Shown).After.FreeType : 0;
            scroll.Add(string.Create(CultureInfo.InvariantCulture, $"{index}:{mode}:{option}"));
        }

        return scroll;
    }

    /// <summary>The session as its detail opens it, and as T556/BetCellHistory9991.js reads its row.</summary>
    public JsonObject HistorySummary(Cc30SessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        long normal = 0;
        long free = 0;
        long bowl = 0;
        long jackpot = 0;
        var total = 0;
        var option = 0;
        var pops = new JsonArray();
        foreach (var played in session.Steps)
        {
            normal += played.Command == PlayCommand.NormalSpin ? played.Won : 0;
            free += played.Command == PlayCommand.FreeSpin ? played.Won : 0;
            bowl += played.Command == PlayCommand.MiniGame ? played.Paid : 0;
            jackpot += played.JackpotWon + played.Boost;
            var after = TuLinhGame.ReadShown(played.Shown).After;
            total = Math.Max(total, after.FreeTotal);
            option = after.FreeType != TuLinhFreeTypes.None ? after.FreeType : option;
            if (played.JackpotTier is { } tier)
            {
                pops.Add(new JsonObject
                {
                    ["id"] = PoolKeyOfBet(played.BetLevel, tier),
                    ["amt"] = played.JackpotWon + played.Boost,
                });
            }
        }

        var first = session.Steps.Count > 0 ? session.Steps[0] : throw new InvalidOperationException("A Kho Báu Tứ Linh session of no step.");
        var bet = BetOf(first.BetLevel, first.ExtraLevel, first.SessionId);
        return new JsonObject
        {
            ["sessionId"] = session.PublicId.ToString("D"),
            ["totalBetAmount"] = bet.TotalBet,
            ["betDenom"] = bet.Coin,
            ["totalWinAmount"] = session.Won,
            ["totalNormalWinAmount"] = normal,
            ["totalFreeWinAmount"] = free,
            ["totalBonusWinAmount"] = bowl,
            ["totalJpWinAmount"] = jackpot,
            ["freeGameTotal"] = total,
            ["selectedOption"] = option,
            ["jpInfo"] = pops,
        };
    }

    /// <summary>
    /// A step as the detail shows it (SlotTableHistory.js renderResult): the board, the mode, the coin, the ways, and this
    /// version's own <c>extraData</c> — the blue Scatters, the green gems and the gold ones, each of which the reader numbers on
    /// the grid (SlotTableHistory4LBase.js renderExtendData). Null for the choice, which drew no board.
    /// </summary>
    public JsonObject? HistoryStep(Cc30SessionRecord session, int index, string userId)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (index < 0 || index >= session.Steps.Count)
        {
            return null;
        }

        var played = session.Steps[index];
        if (played.Command == PlayCommand.FreeSpinOption)
        {
            return null;
        }

        var shown = TuLinhGame.ReadShown(played.Shown);
        var after = shown.After;
        var bet = BetOf(played.BetLevel, played.ExtraLevel, played.SessionId);
        var topUp = played.Command == PlayCommand.FreeSpin && after.FreeType == TuLinhFreeTypes.TopUp;
        var grid = played.Command switch
        {
            PlayCommand.MiniGame => new JsonArray([.. after.Open.Select(pot => (JsonNode)(int)pot)]),
            _ when topUp && after.TopUp is { } board => Names(board.Matrix),
            _ when shown.Spin is { } spin => Names(spin.Matrix),
            _ => null,
        };
        if (grid is null)
        {
            return null;
        }

        var extra = new JsonObject
        {
            // scaterA is the reader's own spelling (renderExtendData): it concatenates the three, so all three must be arrays.
            ["scaterA"] = topUp ? Marks(after.TopUp!.Blue) : Marks(after.Paid.Scatters),
            ["scatterA1"] = topUp ? Marks(after.TopUp!.Green) : new JsonArray(),
            ["scatterA2"] = topUp ? Marks(after.TopUp!.Gold) : new JsonArray(),
        };
        if (played.Command == PlayCommand.NormalSpin)
        {
            if (after.Paid.OpensFreeGame)
            {
                extra["opt"] = 1;
            }

            if (after.HasBowl)
            {
                extra["bg"] = 1;
            }
        }
        else if (played.Command == PlayCommand.FreeSpin && played.Won > 0)
        {
            // Any of lsa8, lsan and lta lights the gems on the grid and prints what they paid: the reader takes the first of the
            // three that is above zero (renderExtendData, bonusWinAmount = a || s || r).
            extra["lsan"] = played.Won;
        }

        var item = new JsonObject
        {
            ["mode"] = Mode(played.Command),
            ["selectedOption"] = after.FreeType,
            ["matrixResult"] = grid,
            ["matrixFormat"] = Format(played.Command == PlayCommand.MiniGame ? BowlFormat : PaidFormat),
            ["betDenom"] = bet.Coin,
            ["winAmount"] = played.Won,
            ["extraData"] = extra,
        };
        if (!topUp && shown.Spin is { } paying)
        {
            item["paylines"] = "[" + string.Join(", ", Texts(paying, bet)) + "]";
        }

        if (played.JackpotTier is { } tier)
        {
            // One object, not a list: the detail reads latestWinJackpotInfo.jackpotAmount, and 4LBase reads .jackpotId to know
            // which of the four treasures to leave lit (getTypeJackpot).
            item["latestWinJackpotInfo"] = new JsonObject
            {
                ["jackpotId"] = PoolKeyOfBet(played.BetLevel, tier),
                ["jackpotAmount"] = played.JackpotWon + played.Boost,
            };
        }

        return item;
    }

    private static string Mode(PlayCommand command) => command switch
    {
        PlayCommand.NormalSpin => "normal",
        PlayCommand.FreeSpin => "free",
        PlayCommand.MiniGame => "bonus",
        _ => throw new InvalidOperationException($"Kho Báu Tứ Linh shows no history of {command}."),
    };

    /// <summary>The key of the pool a bet of this level plays for: the BET level's, which is what the client's panel reads.</summary>
    private string PoolKeyOfBet(int betLevel, JackpotTier tier) => ((ICc30SlotFrames)this).PoolKeyOf(betLevel, tier);

    /// <summary>The "15;&lt;key&gt;;&lt;amount&gt;" a free game's pop carries; the client drops the first field (T557/Config9991.js:74-79).</summary>
    private static string JackpotInfo(string pool, long amount) =>
        string.Create(CultureInfo.InvariantCulture, $"15;{pool};{Cc30SlotFrame.Amount(amount)}");

    private static string Sums(TuLinhTopUp board) =>
        string.Create(CultureInfo.InvariantCulture, $"{board.BlueCoins};{board.GreenCoins};{board.GoldCoins}");

    private static CoinBet BetOf(int betLevel, int extraLevel, long sessionId) =>
        TuLinhGame.Ladder.At(betLevel, extraLevel)
        ?? throw new InvalidOperationException($"Session {sessionId} is of no bet of Kho Báu Tứ Linh.");

    /// <summary>A resumed session's <c>betId</c>: the two characters the client sent, the bet level's and the extra level's.</summary>
    private static string Cc30SlotPlayedBetId(int betLevel, int extraLevel) =>
        string.Concat(BetLadder.KeyOf(betLevel), extraLevel.ToString(CultureInfo.InvariantCulture));

    private static JsonObject Head(Guid publicId, int version, string? commandId, string betId, bool finished, string userId)
    {
        var frame = new JsonObject
        {
            ["id"] = publicId.ToString("D"),
            ["userId"] = userId,
            ["serviceId"] = ServiceId,
        };
        if (commandId is not null)
        {
            frame["commandId"] = commandId;
        }

        frame["version"] = version;
        frame["betId"] = betId;
        frame["isFinished"] = finished;
        frame["isTrialMode"] = false;
        frame["stateType"] = ServiceId;
        return frame;
    }

    private static JsonArray Format(IReadOnlyList<int> rows) => new([.. rows.Select(count => (JsonNode)count)]);

    /// <summary>A board as the client reads it: the fifteen cells by reel, <c>reel · 3 + row</c>, row 0 at the top.</summary>
    private static JsonArray Names(IReadOnlyList<short> matrix) => new([.. matrix.Select(cell => (JsonNode)NameOf(cell))]);

    /// <summary>Cells that carry a value, as "&lt;cell&gt;;&lt;value&gt;": the Scatters, and TOP UP's green and gold gems.</summary>
    private static JsonArray Marks(IReadOnlyList<TuLinhCell> cells) =>
        new([.. cells.Select(cell => (JsonNode)string.Create(CultureInfo.InvariantCulture, $"{cell.Cell};{cell.Value}"))]);

    private static JsonArray Lines(TuLinhSpin spin, CoinBet bet) =>
        new([.. Texts(spin, bet).Select(text => (JsonNode)text)]);

    /// <summary>
    /// Each win as the client parses it (T249/utils.js convertPayLineAllways): the symbol, the money with two decimals, the reels
    /// of the run, the ways it takes and the coins of the pay table for one way. FIVE fields, where Ngũ Long has seven — this
    /// version has neither a multiplier nor a "took the wild" flag (TDATA, every recorded pay line).
    /// </summary>
    private static IEnumerable<string> Texts(TuLinhSpin spin, CoinBet bet)
    {
        foreach (var win in spin.Wins)
        {
            yield return string.Create(
                CultureInfo.InvariantCulture,
                $"{NameOf(win.Symbol)};{Cc30SlotFrame.Decimals(TuLinhGame.Pay(bet, (long)win.Ways * win.Pay))};{win.Reels};{win.Ways};{win.Pay}");
        }
    }
}
