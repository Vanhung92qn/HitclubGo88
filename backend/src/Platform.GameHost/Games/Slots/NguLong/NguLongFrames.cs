using System.Globalization;
using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Games.Slots.NguLong;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.Infrastructure.Games.Slots.Cc30;
using static Games.Slots.NguLong.NguLongSymbols;

namespace Platform.GameHost.Games.Slots.NguLong;

/// <summary>
/// Ngũ Long's frames, key for key as the recorded server sent them (ktek_slot_9987/_frompack/TutorialData9987.json, called TDATA
/// below; docs/cong/go88/HOP-DONG-NGU-LONG.md). Its client has no USE_SHORT_PARAM, so the frame's own names are the long ones and
/// a step rides under the service and a <c>data</c> (<see cref="Cc30SlotDialect.Long"/>) — but the names INSIDE
/// <c>lastEvent</c>'s result are this version's own short ones (<c>matrix</c>, <c>wAmt</c>, <c>pLines</c>, <c>nwm</c>), which is
/// where it differs from the Witcher. A key the recording leaves out is left out (<c>freeGameRemain</c> at zero,
/// <c>normalGamePayLines</c> without a win). N = ktek_slot_9987/scripts.
/// </summary>
internal sealed class NguLongFrames : ICc30SlotFrames
{
    public const string ServiceId = "9987";

    /// <summary>Config9987.js JP_PREFIX_EVENT: what the client strips off a pool's key before reading the rest.</summary>
    public const string Prefix = "FDRAGON_JP_";

    /// <summary>Config9987.js TABLE_FORMAT and TABLE_FORMAT_FREE: how many rows each reel shows, which every frame with a grid carries.</summary>
    private static readonly int[] PaidFormat = [Rows, Rows, Rows, Rows, Rows];

    Cc30SlotDialect ICc30SlotFrames.Dialect => Cc30SlotDialect.Long;

    public string PoolPrefix => Prefix;

    /// <summary>
    /// The two ladders as the join carries them (N/T503/Director9987.js:63-81 splits each on "," and keys every entry by the FIRST
    /// character of its key, so one entry a level). <c>mBet</c> is each bet level's total bet at the lowest extra level, exactly the
    /// client's own Config9987.js STEPS; <c>eBet</c> is each extra level's multiple of those fifty coins, exactly its
    /// EXTRA_BET_STEPS. <c>eBet</c> is not optional: the client builds its extraBetList from it and reads that list on every spin
    /// click (N/T505/MainGameWriter9987.js:508-513), and the branch that first shows the bet and the extra bet hangs off the same
    /// field (Director9987.js:65-80) — a join without it throws before the spin leaves the page. Ngũ Long carries nothing from one
    /// session to the next.
    /// </summary>
    JsonObject ICc30SlotFrames.Extend(Cc30SlotCarries carries) => new()
    {
        ["mBet"] = Cc30SlotFrame.Ladder([.. NguLongGame.Ladder.Coins.Select(coin => checked(coin * NguLongSpin.Credits))]),
        ["eBet"] = Cc30SlotFrame.Ladder([.. NguLongGame.Ladder.ExtraCoins.Select(coins => (long)(coins / NguLongSpin.Credits))]),
    };

    public JsonObject Step(Cc30SlotPlayed played, string userId)
    {
        ArgumentNullException.ThrowIfNull(played);
        var shown = NguLongGame.ReadShown(played.Shown);
        var bet = BetOf(played.BetLevel, played.ExtraLevel, played.SessionId);
        var session = shown.After;
        var frame = Head(played.PublicId, played.Version, played.CommandId, played.BetId, played.Finished, userId);
        var last = new JsonObject();
        Boards(frame, session, bet);

        switch (played.Command)
        {
            case PlayCommand.NormalSpin when shown.Spin is { Free: false } spin:
            {
                last["normalGameResult"] = Result(spin, bet, played);
                break;
            }

            case PlayCommand.FreeSpinOption when shown.Spin is null:
            {
                // The pick draws no board: it only says how many spins it granted and which dragon it settled on
                // (TDATA session 3, frames 1 and 12: "fg" is what THIS pick gave, 10 then 6, not the session's total).
                last["freeSpinOptionResult"] = new JsonObject { ["fg"] = shown.Granted, ["fgoi"] = session.Dragon };
                break;
            }

            case PlayCommand.FreeSpin when shown.Spin is { Free: true } spin:
            {
                last["freeGameResult"] = Result(spin, bet, played);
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
            frame["winJackpotAmount"] = checked(played.JackpotWon + played.Boost);
        }

        frame["extend"] = Extend(session);
        return frame;
    }

    /// <summary>
    /// An open session as the join's <c>&lt;userId&gt;</c> carries it: the client resumes it from the paid spin's board, the free
    /// spins left, the dragon in play and the last free board (N/T505/MainGameWriter9987.js reads exactly these).
    /// <para>
    /// 🔴 And a <c>lastEvent</c> with exactly one result, as the Witcher's: the family's writer (T310/Writer.js:10-15) hands the frame to
    /// <c>formatData</c> first, and that reads the result off <c>t.lastEvent</c> (N/T503/DataStore9987.js:71-120). Never
    /// <c>freeSpinOptionResult</c>: a pick is over once it is answered, and the choice still owed is <c>extend.fsor</c>.
    /// </para>
    /// </summary>
    public JsonObject Resume(Cc30OpenSession open, string userId)
    {
        ArgumentNullException.ThrowIfNull(open);
        var session = NguLongGame.Read(open.State);
        var bet = BetOf(open.BetLevel, open.ExtraLevel, open.SessionId);
        var frame = Head(open.PublicId, open.Version, null, bet.Id, finished: false, userId);
        Boards(frame, session, bet);
        if (open.Won > 0)
        {
            frame["winAmount"] = open.Won;
        }

        frame["extend"] = Extend(session);
        frame["lastEvent"] = session.LastFree is { } last
            ? new JsonObject { ["freeGameResult"] = Result(last, bet, null) }
            : new JsonObject { ["normalGameResult"] = Result(session.Paid, bet, null) };
        return frame;
    }

    /// <summary>
    /// The boards every frame of a session carries: the paid spin's, and — once a free spin has been played — the last free one
    /// (TDATA session 3, where every frame from the first carries <c>normalGame*</c> and every frame from the third also carries
    /// <c>freeGame*</c>).
    /// </summary>
    private static void Boards(JsonObject frame, NguLongSession session, CoinBet bet)
    {
        frame["normalGameMatrix"] = Cells(session.Paid);
        frame["normalGameTableFormat"] = Format(PaidFormat);
        if (session.Paid.Wins.Count > 0 || session.Paid.ScatterCoins > 0)
        {
            frame["normalGamePayLines"] = Lines(session.Paid, bet);
            frame["normalGameWinAmount"] = NguLongGame.Pay(bet, session.Paid.WonCoins);
        }

        if (session.FreeTotal > 0)
        {
            frame["freeGameTotal"] = session.FreeTotal;
            if (session.FreeLeft > 0)
            {
                frame["freeGameRemain"] = session.FreeLeft;
            }
        }

        if (session.LastFree is { } free)
        {
            frame["freeGameMatrix"] = Cells(free);
            frame["freeGameTableFormat"] = Format(FreeReelRows);
            if (free.Wins.Count > 0 || free.ScatterCoins > 0)
            {
                frame["freeGamePayLines"] = Lines(free, bet);
            }

            // The free game's running total is its spins' ways alone: a jackpot it popped rides on winJackpotAmount instead
            // (TDATA frame 18: freeGameWinAmount 323,900,000 and winAmount 524,910,000, which is 200,010,000 more with the pop).
            frame["freeGameWinAmount"] = NguLongGame.Pay(bet, session.FreeWonCoins);
        }
    }

    /// <summary>
    /// One spin's result inside <c>lastEvent</c>, with this version's short names: the board, what it paid — the pool of a pop
    /// counted in, as TDATA frame 18 counts it — its ways, the multiplier its wild carried if any way took it, and the pool it
    /// popped. No count of free spins: the paid spin that opens the free game grants none, the pick does
    /// (<c>freeSpinOptionResult.fg</c>), and no recorded result carries the family's <c>freeGame</c> key. The client reads it in one
    /// place only — <c>!freeGame</c> decides whether an auto-spin's timer resumes (N/T505/MainGameWriter9987.js:235, 442) — so
    /// sending it would stop a timer the vendor's server left running.
    /// </summary>
    /// <param name="played">The step this result answers; null for the spin a resumed session stands on, whose jackpot was told when it landed.</param>
    private static JsonObject Result(NguLongSpin spin, CoinBet bet, Cc30SlotPlayed? played)
    {
        var jackpot = played?.JackpotTier is null ? 0 : checked(played.JackpotWon + played.Boost);
        var result = new JsonObject { ["matrix"] = Cells(spin) };
        var paid = checked(NguLongGame.Pay(bet, spin.WonCoins) + jackpot);
        if (paid > 0)
        {
            result["wAmt"] = paid;
        }

        if (spin.Wins.Count > 0 || spin.ScatterCoins > 0)
        {
            result["pLines"] = Lines(spin, bet);
        }

        if (spin.ShowsMultiplier)
        {
            result["nwm"] = spin.Multiplier;
        }

        if (played?.JackpotTier is { } tier)
        {
            // 🔴 The recorded server left the level OUT of this key — "FDRAGON_JP__GRAND", two underscores (TDATA frame 18) — and
            // the client only looks for "GRAND" or "MAJOR" in it (N/T505/MainGameWriter9987.js:185-300). Spelled as it was
            // recorded, so the client meets what it met before (docs/cong/go88/HOP-DONG-NGU-LONG.md §5, §9).
            result["jpInfo"] = Prefix + "_" + JackpotTiers.Name(tier) + ";" + Cc30SlotFrame.Decimals(jackpot);
        }

        return result;
    }

    /// <summary>
    /// A frame's <c>extend</c>: the pick the session owes (<c>fsor</c>), the dragon in play (<c>fgoi</c>), where the jackpot symbol
    /// landed on the paid board (<c>subSym</c>) and on the last free one (<c>fSubSym</c>), and the multiplier the paid spin's wild
    /// carried (<c>nnwm</c>), which a resumed client puts back when it is above one.
    /// </summary>
    private static JsonObject Extend(NguLongSession session)
    {
        var extend = new JsonObject();
        if (session.OptionOwed)
        {
            extend["fsor"] = 1;
        }

        if (session.Dragon > 0)
        {
            extend["fgoi"] = session.Dragon;
        }

        if (session.Paid.Jackpot.Count > 0)
        {
            extend["subSym"] = Marks(session.Paid);
        }

        if (session.Paid.ShowsMultiplier)
        {
            extend["nnwm"] = session.Paid.Multiplier;
        }

        if (session.LastFree is { Jackpot.Count: > 0 } free)
        {
            extend["fSubSym"] = Marks(free);
        }

        return extend;
    }

    // ---------------------------------------------------------------------------------------------------------------------------
    // The history's detail (docs/HOP-DONG-SLOT-CC30.md §13): N/T509/SlotTableHistory9987.js, cc-common T328/BetDetailHistory.js and
    // T328/SlotHistorySummary.js read it.
    // ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The steps of the session as its detail lists them (BetDetailHistory.js:279-300): "index:mode:option", the index the one the
    /// detail is asked with. A pick of a dragon drew no board, so it is not listed and no index points at it — the paid spin is
    /// "normal" and every free spin "free", carrying the dragon it was spun under.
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

            var mode = played.Command == PlayCommand.NormalSpin ? "normal" : "free";
            var dragon = NguLongGame.ReadShown(played.Shown).After.Dragon;
            scroll.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"{index}:{mode}:{dragon}:0:0:{(played.JackpotTier is null ? 0 : 1)}"));
        }

        return scroll;
    }

    /// <summary>The session as its detail opens it (SlotHistorySummary.js:51-105).</summary>
    public JsonObject HistorySummary(Cc30SessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        long normal = 0;
        long free = 0;
        long jackpot = 0;
        var total = 0;
        var dragon = 0;
        var pops = new JsonArray();
        foreach (var played in session.Steps)
        {
            normal += played.Command == PlayCommand.NormalSpin ? played.Won : 0;
            free += played.Command == PlayCommand.FreeSpin ? played.Won : 0;
            jackpot += played.JackpotWon + played.Boost;
            var after = NguLongGame.ReadShown(played.Shown).After;
            total = Math.Max(total, after.FreeTotal);
            dragon = after.Dragon > 0 ? after.Dragon : dragon;
            if (played.JackpotTier is { } tier)
            {
                pops.Add(new JsonObject
                {
                    ["id"] = PoolKeyOfBet(played.BetLevel, played.ExtraLevel, tier),
                    ["amt"] = played.JackpotWon + played.Boost,
                });
            }
        }

        var first = session.Steps.Count > 0 ? session.Steps[0] : throw new InvalidOperationException("A Ngũ Long session of no step.");
        var bet = BetOf(first.BetLevel, first.ExtraLevel, first.SessionId);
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
            ["selectedOption"] = dragon,
            ["jpInfo"] = pops,
        };
    }

    /// <summary>
    /// A step of the session as its detail shows it (SlotTableHistory.js:33-58): the board, the mode, the coin, the ways as the text
    /// of a list, and Ngũ Long's own extras — where the jackpot symbol landed and the multiplier the wild carried. Null for a pick,
    /// which drew no board.
    /// </summary>
    public JsonObject? HistoryStep(Cc30SessionRecord session, int index, string userId)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (index < 0 || index >= session.Steps.Count)
        {
            return null;
        }

        var played = session.Steps[index];
        var shown = NguLongGame.ReadShown(played.Shown);
        if (shown.Spin is not { } spin)
        {
            return null;
        }

        var bet = BetOf(played.BetLevel, played.ExtraLevel, played.SessionId);
        var item = new JsonObject
        {
            ["mode"] = spin.Free ? "free" : "normal",
            ["matrixResult"] = Cells(spin),
            ["matrixFormat"] = Format(spin.Free ? FreeReelRows : PaidFormat),
            ["betDenom"] = bet.Coin,
            ["paylines"] = "[" + string.Join(", ", Texts(spin, bet)) + "]",
            ["winAmount"] = played.Won,
            ["extraData"] = new JsonObject
            {
                [spin.Free ? "fSubSym" : "subSym"] = Marks(spin),
                ["nwm"] = spin.Multiplier,
            },
        };
        if (played.JackpotTier is { } tier)
        {
            // One object, not a list: the detail reads latestWinJackpotInfo.jackpotAmount (BetDetailHistory.js:265-266, 448-452).
            item["latestWinJackpotInfo"] = new JsonObject
            {
                ["jackpotId"] = PoolKeyOfBet(played.BetLevel, played.ExtraLevel, tier),
                ["jackpotAmount"] = played.JackpotWon + played.Boost,
            };
        }

        return item;
    }

    /// <summary>The key of the pool a bet of these levels plays for: the EXTRA level's, which is what <see cref="NguLongGame.PoolBet"/> names.</summary>
    private string PoolKeyOfBet(int betLevel, int extraLevel, JackpotTier tier) =>
        ((ICc30SlotFrames)this).PoolKeyOf(Pool(betLevel, extraLevel).BetLevel, tier);

    private static CoinBet Pool(int betLevel, int extraLevel) => Rules.PoolBet(BetOf(betLevel, extraLevel, 0));

    private static readonly NguLongGame Rules = new();

    private static CoinBet BetOf(int betLevel, int extraLevel, long sessionId) =>
        NguLongGame.Ladder.At(betLevel, extraLevel)
        ?? throw new InvalidOperationException($"Session {sessionId} is of no bet of Ngũ Long.");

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

    /// <summary>
    /// A board as the client reads it: the cells reel by reel, PACKED — a free board is eighteen names, not twenty, because the
    /// client lays each reel out by its own row count (TDATA, where every <c>freeGameMatrix</c> is eighteen long beside a
    /// <c>freeGameTableFormat</c> of [3, 4, 4, 4, 3]). The rules keep the board as a rectangle with a cell that is not there left
    /// empty, so packing is dropping those.
    /// </summary>
    private static JsonArray Cells(NguLongSpin spin)
    {
        var names = new JsonArray();
        for (var reel = 0; reel < Reels; reel++)
        {
            for (var row = 0; row < spin.ReelRows[reel]; row++)
            {
                names.Add(NameOf(spin.Matrix[(reel * spin.RowsOf) + row]));
            }
        }

        return names;
    }

    /// <summary>
    /// Where the jackpot symbol landed, as cells of the PACKED board: TDATA frame 18 carries [0, 3, 7, 11, 15], which is one cell on
    /// each of the five reels only when read against [3, 4, 4, 4, 3] packed — read against the rectangle it would name reel 1 twice.
    /// </summary>
    private static JsonArray Marks(NguLongSpin spin)
    {
        var packed = new JsonArray();
        foreach (var cell in spin.Jackpot)
        {
            var reel = cell / spin.RowsOf;
            var row = cell % spin.RowsOf;
            var at = row;
            for (var before = 0; before < reel; before++)
            {
                at += spin.ReelRows[before];
            }

            packed.Add(at);
        }

        return packed;
    }

    private static JsonArray Lines(NguLongSpin spin, CoinBet bet) =>
        new([.. Texts(spin, bet).Select(text => (JsonNode)text)]);

    /// <summary>
    /// Each win as the client parses it (T249/utils.js convertPayLineAllways, N/T508/SlotTablePaylineInfo9987.js): the symbol, the
    /// money with two decimals, the reels of the run, the ways it takes, the coins of the table for one way, the multiplier the ways
    /// were paid at with one decimal, and "K" or "NK" for whether the run took the wild. Seven fields on every spin, paid or free,
    /// as every recorded pay line has them; the client reads the last one nowhere, but the recording sends it.
    /// The Scatter's own run comes first, before the ways, and is never multiplied.
    /// </summary>
    private static IEnumerable<string> Texts(NguLongSpin spin, CoinBet bet)
    {
        if (spin.ScatterCoins > 0)
        {
            yield return string.Create(
                CultureInfo.InvariantCulture,
                $"{NameOf(Scatter)};{Cc30SlotFrame.Decimals(NguLongGame.Pay(bet, spin.ScatterCoins))};{spin.Scatters};1;{ScatterBets(spin.Scatters)};1.0;NK");
        }

        foreach (var win in spin.Wins)
        {
            var multiplied = spin.Multiplied(win);
            yield return string.Create(
                CultureInfo.InvariantCulture,
                $"{NameOf(win.Symbol)};{Cc30SlotFrame.Decimals(NguLongGame.Pay(bet, (long)win.Ways * spin.PayOf(win)))};{win.Reels};{win.Ways};{win.Pay};{(multiplied ? spin.Multiplier : 1)}.0;{(multiplied ? "K" : "NK")}");
        }
    }
}
