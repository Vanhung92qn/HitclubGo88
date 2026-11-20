using System.Globalization;
using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Games.Slots.LocMaNhuY;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Games.Slots.LocMaNhuY;

/// <summary>
/// Lộc Mã Như Ý's frames, key for key as the recorded server sent them (the client's data/tutorial/9756_Data_Tutorial_VND.json;
/// docs/HOP-DONG-LOC-MA-NHU-Y.md §3): the client is the vendor's slot library, as Frankenstein's (SL), which reads every key through its
/// short-to-long map both ways; this game's own keys it renames itself (GameDataStore9756.mapDataPS): <c>mWr</c> the multiplier of each reel,
/// <c>sSm</c> the two bonus cells, <c>iCa</c> the Firework's hot prize, <c>hpT</c> the drop of the Horses that left, <c>jPr</c> the free
/// game's bar. Every frame carries <c>s</c> (1 the paid spin, 2 a free spin), <c>nm</c> (2 while free spins are left, else 1) and
/// <c>fm</c> "1", as the recording does; <c>mx0</c> only when a Horse came onto reel 5. Never <c>opt</c> (a mode "21" the scene has not).
/// </summary>
internal sealed class LocMaNhuYFrames : ICc30SlotFrames
{
    public const string ServiceId = "9756";

    /// <summary>The 20 fixed lines a history row tells (r110/BetCellHistoryModule.ts:113-115).</summary>
    public int? BettingLines => LocMaNhuYSymbols.LineCount;

    // The library's modes (SL:3761-3763): the paid game, the free game.
    private const int NormalMode = 1;
    private const int FreeMode = 2;

    // The path of modes every frame of the recording tells, the free spins' too (TD: "1").
    private const string Path = "1";

    /// <summary>
    /// The join's <c>exD</c>: <c>mb</c> the ten totals keyed 1 to 9 and "a" (the bundle declares no bets); <c>ed</c> the big wins'
    /// thresholds, then after a <c>#</c> the boards the player's levels carry (Q7) — read unchecked by the client
    /// (NormalGameDirectorModule9756.ts:153-165: <c>split("#")[1]</c>), so the <c>#</c> is always there. <c>"nmx"</c> and one entry a level
    /// that has a Horse or a Scatter on its board, <c>"&lt;bId&gt;@m:&lt;15 cells&gt;@w:&lt;5 multipliers&gt;@s:&lt;2 bonus cells&gt;"</c>
    /// joined by <c>;</c>: the client draws each level's board as the player left it, and a session the join resumes has its paid spin's
    /// Scatters. A player who never played the game is told no <c>nmx</c>, and the client plays its welcome (:147-151).
    /// </summary>
    public JsonObject Extend(Cc30SlotCarries carries)
    {
        ArgumentNullException.ThrowIfNull(carries);
        var boards = string.Empty;
        if (carries.BetLevels.Any())
        {
            var entries = LocMaNhuYGame.Ladder.All
                .Select(bet => (bet, board: LocMaNhuYGame.CarryOf(carries, bet.BetLevel)))
                .Where(level => level.board.HasHorses || level.board.Left == LocMaNhuYBonus.Scatter || level.board.Right == LocMaNhuYBonus.Scatter)
                .Select(level => string.Concat(
                    level.bet.Id,
                    "@m:", string.Join(',', level.board.Matrix.Select(LocMaNhuYSymbols.Code)),
                    "@w:", string.Join(',', LocMaNhuYSymbols.MultipliersOf(level.board.Matrix).Select(multiplier => multiplier.ToString(CultureInfo.InvariantCulture))),
                    "@s:", LocMaNhuYSymbols.Code(level.board.Left), ",", LocMaNhuYSymbols.Code(level.board.Right)));
            boards = "nmx" + string.Join(';', entries);
        }

        return new JsonObject
        {
            ["mb"] = Cc30SlotFrame.Ladder([.. LocMaNhuYGame.Ladder.All.Select(bet => bet.TotalBet)]),
            ["ed"] = Cc30SlotFrame.BigWinThresholds + "#" + boards,
        };
    }

    public JsonObject Step(Cc30SlotPlayed played, string userId)
    {
        ArgumentNullException.ThrowIfNull(played);
        var shown = LocMaNhuYGame.ReadShown(played.Shown);
        var play = shown.Play;
        var after = shown.After;
        var bet = BetOf(played.BetLevel, played.ExtraLevel, played.SessionId);
        var frame = Head(played.PublicId, played.Version, played.CommandId, played.BetId, played.Finished);
        frame["s"] = played.Command == PlayCommand.NormalSpin ? NormalMode : FreeMode;
        frame["fm"] = Path;
        frame["nm"] = after.Phase == LocMaNhuYPhase.FreeGame ? FreeMode : NormalMode;
        Board(frame, play.Matrix, play.Left, play.Right);
        if (play.Before is { } before)
        {
            frame["mx0"] = Codes(before);
        }

        if (play.LineCoins > 0)
        {
            frame["pl"] = Lines(play.Matrix, bet);
        }

        if (play.Prize.Count > 0)
        {
            frame["iCa"] = string.Create(
                CultureInfo.InvariantCulture,
                $"{play.Prize.Count};{string.Join(',', play.Prize)};{bet.TotalBet * play.PrizeTimes:0.0000}");
        }

        if (play.Drop is { } drop)
        {
            frame["hpT"] = string.Concat(LocMaNhuYSymbols.Code(drop.Symbol), ":", string.Join(',', drop.Cells));
        }

        if (played.Won > 0)
        {
            frame["wa"] = played.Won;
        }

        if (shown.FreeSpinsWon > 0)
        {
            frame["fg"] = shown.FreeSpinsWon;
        }

        if (after.Free is { } free)
        {
            Spins(frame, free, played.Command != PlayCommand.NormalSpin);
        }

        if (played.SessionWon > 0)
        {
            frame["wat"] = played.SessionWon;
        }

        // The big win of a step, its own (TD[5]: 3,000,000, 30 total bets, BIG; TD[12]: 13,100,000, SUPER).
        if (played.Won > 0 && Cc30SlotFrame.WinType(played.Won, bet.TotalBet) is { } type)
        {
            frame["wt"] = type;
            frame["bwa"] = played.Won;
        }

        if (played.JackpotTier is { } tier)
        {
            // The pool as it paid (TD[15]: jpAmt 50001000, jp ["9756_7_GRAND;5.0001E7"]): wat counts it, wa does not.
            frame["jpAmt"] = played.JackpotWon + played.Boost;
            frame["jp"] = new JsonArray(string.Concat(Cc30SlotFrame.PoolKey(ServiceId, played.BetLevel, tier), ";", Cc30SlotFrame.Amount(played.JackpotWon + played.Boost)));
        }

        return frame;
    }

    /// <summary>
    /// An open session as the join resumes it (HOP-DONG §3.2): its path of modes <c>fm</c> "1", <c>nm</c> 2 — the free game; the paid spin's
    /// grid as <c>nMx</c> (the normal table, CC/r084/SlotTableData.ts:40); once a free spin was played, the free board's grid as <c>fMx</c>
    /// with its <c>mWr</c> and <c>sSm</c> — the client lays its Horses again (FreeGameDirectorModule9756.ts:175-205) — and the bar's points.
    /// </summary>
    public JsonObject Resume(Cc30OpenSession open, string userId)
    {
        ArgumentNullException.ThrowIfNull(open);
        var session = LocMaNhuYGame.Read(open.State);
        var free = session.Free ?? throw new InvalidOperationException($"Open session {open.SessionId} plays no free game.");
        var bet = BetOf(open.BetLevel, open.ExtraLevel, open.SessionId);
        var frame = Head(open.PublicId, open.Version, null, bet.Id, finished: false);
        frame["s"] = free.Played == 0 ? NormalMode : FreeMode;
        frame["fm"] = Path;
        frame["nm"] = FreeMode;
        var board = free.Played == 0 ? session.Paid : free.Board;
        Board(frame, board.Matrix, board.Left, board.Right);
        frame["nMx"] = Codes(session.Paid.Matrix);
        if (free.Played > 0)
        {
            frame["fMx"] = Codes(free.Board.Matrix);
        }
        else
        {
            frame["fg"] = free.Total;
        }

        Spins(frame, free, free.Played > 0);
        if (open.Won > 0)
        {
            frame["wat"] = open.Won;
        }

        return frame;
    }

    // ---------------------------------------------------------------------------------------------------------------------------
    // The history's detail: the library's own popup (CC/r110) with this game's board (LM:r007/BetHistoryGameMode9756.ts).
    // ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>"index:mode" a step (SL:3275-3330): "normal" the paid spin, "free" each free spin; the index its version less one.</summary>
    public JsonArray HistoryScroll(Cc30SessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var scroll = new JsonArray();
        foreach (var played in session.Steps)
        {
            scroll.Add(string.Create(CultureInfo.InvariantCulture, $"{played.Version - 1}:{ModeOf(played.Command)}"));
        }

        return scroll;
    }

    /// <summary>The session's totals as the summary shows them (_formatSummaryData, SL:3233-3272). No <c>selectedOption</c>.</summary>
    public JsonObject HistorySummary(Cc30SessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var first = session.Steps.Count > 0 ? session.Steps[0] : null;
        return new JsonObject
        {
            ["totalWinAmount"] = session.Won,
            ["totalNormalWinAmount"] = session.Steps.Where(step => step.Command == PlayCommand.NormalSpin).Sum(step => step.Won),
            ["totalFreeWinAmount"] = session.Steps.Where(step => step.Command != PlayCommand.NormalSpin).Sum(step => step.Won),
            ["totalJpWinAmount"] = session.Steps.Sum(step => step.JackpotWon + step.Boost),
            ["totalBonusWinAmount"] = 0,
            ["totalBetAmount"] = session.TotalBet,
            ["betDenom"] = first is null ? 0 : BetOf(first.BetLevel, first.ExtraLevel, first.SessionId).Coin,
        };
    }

    /// <summary>
    /// A step as the detail draws it (LM:r007/BetHistoryGameMode9756.ts): its mode, its 15 cells as <c>matrixResult</c> with
    /// <c>matrixFormat</c> [3,3,3,3,3] — the two bonus cells it draws apart, from <c>result.metaDataDetail.sSm</c> — its lines, win and pool,
    /// and in <c>result.metaDataDetail</c> the reels' multipliers (<c>mWr</c>), the hot prize (<c>iCa</c>) and the bar (<c>jPr</c>, free spins).
    /// </summary>
    public JsonObject? HistoryStep(Cc30SessionRecord session, int index, string userId)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (index < 0 || index >= session.Steps.Count)
        {
            return null;
        }

        var played = session.Steps[index];
        var frame = Step(played, userId);
        var bet = BetOf(played.BetLevel, played.ExtraLevel, played.SessionId);
        var detail = new JsonObject();
        foreach (var key in new[] { "mWr", "sSm", "iCa", "jPr", "jpAmt" })
        {
            if (frame[key] is { } value)
            {
                detail[key] = value.DeepClone();
            }
        }

        var item = new JsonObject
        {
            ["mode"] = ModeOf(played.Command),
            ["matrixResult"] = frame["mx"]!.DeepClone(),
            ["matrixFormat"] = new JsonArray(3, 3, 3, 3, 3),
            ["paylines"] = frame["pl"]?.DeepClone() ?? new JsonArray(),
            ["result"] = new JsonObject { ["metaDataDetail"] = detail },
            ["betDenom"] = bet.Coin,
            ["winAmount"] = played.Won,
            ["totalFreeWinAmount"] = session.Steps.Where(step => step.Command != PlayCommand.NormalSpin).Sum(step => step.Won),
        };
        if (played.JackpotTier is { } tier)
        {
            item["latestWinJackpotInfo"] = new JsonArray(new JsonObject
            {
                ["jackpotId"] = Cc30SlotFrame.PoolKey(ServiceId, played.BetLevel, tier),
                ["jackpotAmount"] = played.JackpotWon + played.Boost,
            });
        }

        return item;
    }

    private static string ModeOf(PlayCommand command) => command == PlayCommand.NormalSpin ? "normal" : "free";

    private static CoinBet BetOf(int betLevel, int extraLevel, long sessionId) =>
        LocMaNhuYGame.Ladder.At(betLevel, extraLevel) ?? throw new InvalidOperationException($"Session {sessionId} is of no bet of Lộc Mã Như Ý.");

    // The recording's head: no uId (its frames carry none), no pro.
    private static JsonObject Head(Guid publicId, int version, string? commandId, string betId, bool finished)
    {
        var frame = new JsonObject
        {
            ["id"] = publicId.ToString("D"),
            ["sId"] = ServiceId,
        };
        if (commandId is not null)
        {
            frame["cId"] = commandId;
        }

        frame["v"] = version;
        frame["bId"] = betId;
        frame["isF"] = finished ? Cc30SlotWire.Yes : Cc30SlotWire.No;
        frame["isT"] = Cc30SlotWire.No;
        return frame;
    }

    // The grid as it stopped, by reel; each reel's multiplier; the two bonus cells (every frame of the recording carries all three).
    private static void Board(JsonObject frame, IReadOnlyList<LocMaNhuYSymbol> matrix, LocMaNhuYBonus left, LocMaNhuYBonus right)
    {
        frame["mWr"] = new JsonArray([.. LocMaNhuYSymbols.MultipliersOf(matrix).Select(multiplier => (JsonNode)multiplier)]);
        frame["sSm"] = new JsonArray(LocMaNhuYSymbols.Code(left), LocMaNhuYSymbols.Code(right));
        frame["mx"] = Codes(matrix);
    }

    private static JsonArray Codes(IReadOnlyList<LocMaNhuYSymbol> matrix) => new([.. matrix.Select(symbol => (JsonNode)LocMaNhuYSymbols.Code(symbol))]);

    // fRe: the free spins left (none at the last: the client ends the free game); fta: the game's spins in all; jPr: the bar, on a free
    // spin's frame once it has a point (TD: from the first Horse that left).
    private static void Spins(JsonObject frame, LocMaNhuYFree free, bool spun)
    {
        if (free.Left > 0)
        {
            frame["fRe"] = free.Left;
        }

        frame["fta"] = free.Total;
        if (spun && free.Points > 0)
        {
            frame["jPr"] = free.Points;
        }
    }

    // "<line>;<count>;<amount, four decimals>;<symbol>;<the paytable's rate>;<the multiplier>" (TD[4]: "9;5;750000.0000;6;30;5").
    private static JsonArray Lines(IReadOnlyList<LocMaNhuYSymbol> matrix, CoinBet bet) =>
        new([.. LocMaNhuYSymbols.LinesOf(matrix).Select(line => (JsonNode)string.Create(
            CultureInfo.InvariantCulture,
            $"{line.Line};{line.Count};{bet.Pay(line.Value):0.0000};{LocMaNhuYSymbols.Code((LocMaNhuYSymbol)line.Symbol)};{LocMaNhuYSymbols.PayOf((LocMaNhuYSymbol)line.Symbol, line.Count)};{LocMaNhuYSymbols.MultiplierOf(matrix, line.Cells)}"))]);
}
