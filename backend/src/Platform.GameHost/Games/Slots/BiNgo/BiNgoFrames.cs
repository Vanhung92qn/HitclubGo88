using System.Globalization;
using System.Text.Json.Nodes;
using Games.Slots.BiNgo;
using Games.Slots.Cc30;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Games.Slots.BiNgo;

/// <summary>
/// Bí Ngô's frames, key for key as the recorded server sent them (TutorialData9801.json; docs/HOP-DONG-SLOT-CC30-RESPIN.md §2): the
/// grid as it stops (<c>mx</c>) and as drawn before its Wilds turned (<c>mx0</c>, <c>sRw</c>), the lines with four decimals, the
/// level's moon on every frame (<c>tFp</c>), <c>rg</c> 1 on a frame whose Wilds are held for a respin — the client then respins and
/// sends rg (BN:r001/MainGameWriter9801.ts:188-191) — and the big win the client never reckons itself (<c>wt</c>, <c>bwa</c>). Every frame
/// carries <c>uId</c>, which the client checks (gameStateSlot.ts:932) and the tutorial's frames leave out; none carries the operator's
/// promotion (<c>pro</c>): the family gives no spins away. BN = cc30-haunted-pumpkins-9801/_restored_scripts/.
/// </summary>
internal sealed class BiNgoFrames : ICc30SlotFrames
{
    public const string ServiceId = "9801";

    /// <summary>The 15 fixed lines a history row tells: the client shows them in the row (Config9801.ts:155, PAY_LINE_ALLWAYS false).</summary>
    public int? BettingLines => BiNgoSymbols.Lines.Count;

    // StateGameMode: s says a frame is the paid game's (1), the free game's (2) or a respin's (8, the vendor's RESPIN: Config9812.ts:53-59);
    // ss the paid game's (1), a respin of it (81: the respin banner and the held Wilds, BN:r001/MainGameWriter9801.ts:107-115,
    // SlotTable9801.ts:117), the free game's (2).
    private const int NormalState = 1;
    private const int FreeState = 2;
    private const int RespinState = 8;
    private const int RespinSubState = 81;

    /// <summary>
    /// The join's <c>exD</c>: <c>mb</c> the ten bets by their totals, keyed 1 to 9 and "a" (BETS, Config9801.ts:27-38) — no <c>eb</c>,
    /// the client keeps EXTRA_BETS {0: 1} (Director.ts:404-416) — and <c>ed</c> (eData): the big wins' thresholds, then after a '#'
    /// every level's moon, keyed by its <c>bId</c> (BN:r001/Director9801.ts:84-96, which reads past the '#' unchecked).
    /// </summary>
    public JsonObject Extend(Cc30SlotCarries carries)
    {
        ArgumentNullException.ThrowIfNull(carries);
        var moons = BiNgoGame.MoonsOf(carries);
        var levels = string.Join(';', BiNgoGame.Ladder.All.Select(bet => string.Create(CultureInfo.InvariantCulture, $"{bet.Id}:{moons[bet.BetLevel - 1]}")));
        return new JsonObject
        {
            ["mb"] = Cc30SlotFrame.Ladder([.. BiNgoGame.Ladder.All.Select(bet => bet.TotalBet)]),
            ["ed"] = string.Concat(Cc30SlotFrame.BigWinThresholds, "#gp:", levels),
        };
    }

    public JsonObject Step(Cc30SlotPlayed played, string userId)
    {
        ArgumentNullException.ThrowIfNull(played);
        var shown = BiNgoGame.ReadShown(played.Shown);
        var bet = BetOf(played.BetLevel, played.ExtraLevel, played.SessionId);
        var frame = Head(played.PublicId, played.Version, played.CommandId, played.BetId, played.Finished, userId);
        (frame["s"], frame["ss"]) = played.Command switch
        {
            PlayCommand.NormalSpin => (NormalState, NormalState),
            PlayCommand.Respin => (RespinState, RespinSubState),
            _ => (FreeState, FreeState),
        };
        Grid(frame, shown.Spin, bet);
        frame["tFp"] = shown.After.Moon;
        if (shown.After.Phase == BiNgoPhase.Respin)
        {
            frame["rg"] = 1;
        }

        if (played.Command == PlayCommand.FreeSpin)
        {
            var free = shown.After.Free ?? throw new InvalidOperationException($"Step {played.Version} of session {played.SessionId} is a free spin of no free game.");
            if (shown.FreeSpinsWon > 0)
            {
                frame["fg"] = shown.FreeSpinsWon;
            }

            if (shown.FullReels.Count > 0)
            {
                frame["nFRi"] = string.Join(',', shown.FullReels);
            }

            Spins(frame, free, bet);
        }
        else if (shown.After.Phase == BiNgoPhase.FreeGame)
        {
            // The step that ends the paid game's chain on a full moon opens the free game (BNT v 1: fg 8, fRe 8, fta 8).
            frame["fg"] = shown.FreeSpinsWon;
            Spins(frame, shown.After.Free!, bet);
        }

        if (played.Won > 0)
        {
            frame["wa"] = played.Won;
            if (Cc30SlotFrame.WinType(played.Won, bet.TotalBet) is { } type)
            {
                frame["wt"] = type;
                frame["bwa"] = played.Won;
            }
        }

        if (played.SessionWon > 0)
        {
            frame["wat"] = played.SessionWon;
        }

        if (played.JackpotTier is { } tier)
        {
            // The pool as it paid (BNT v 14: jpAmt, jp ["9801_7_GRAND;…"]).
            frame["jpAmt"] = played.JackpotWon + played.Boost;
            frame["jp"] = new JsonArray(string.Concat(Cc30SlotFrame.PoolKey(ServiceId, played.BetLevel, tier), ";", Cc30SlotFrame.Amount(played.JackpotWon + played.Boost)));
        }

        return frame;
    }

    /// <summary>
    /// An open session as the join resumes it (BN:r001/MainGameWriter9801.ts:24-94): the paid game's grid and its lines (<c>nMx</c>,
    /// <c>nLn</c>, its Wilds held: <c>resumeNormalWilds</c>), the moon, and then a respin (<c>rg</c>: the client respins and sends rg)
    /// or the free game (<c>fRe</c>, on the last free spin's grid <c>fMx</c> with its Wilds, once a free spin was played).
    /// </summary>
    public JsonObject Resume(Cc30OpenSession open, string userId)
    {
        ArgumentNullException.ThrowIfNull(open);
        var session = BiNgoGame.Read(open.State);
        var bet = BetOf(open.BetLevel, open.ExtraLevel, open.SessionId);
        var frame = Head(open.PublicId, open.Version, null, bet.Id, finished: false, userId);
        frame["s"] = session.Phase == BiNgoPhase.FreeGame ? FreeState : RespinState;
        frame["nMx"] = Names(session.Matrix);
        if (BiNgoSpin.LinesOf(session.Matrix) is { Count: > 0 } lines)
        {
            frame["nLn"] = Lines(lines, bet);
        }

        frame["tFp"] = session.Moon;
        if (session.Phase == BiNgoPhase.Respin)
        {
            frame["rg"] = 1;
        }
        else
        {
            var free = session.Free ?? throw new InvalidOperationException($"Open session {open.SessionId} plays no free game.");
            if (free.Played > 0)
            {
                frame["fMx"] = Names(free.Matrix);
            }

            Spins(frame, free, bet);
        }

        if (open.Won > 0)
        {
            frame["wat"] = open.Won;
        }

        return frame;
    }

    // ---------------------------------------------------------------------------------------------------------------------------
    // The history's detail (docs/HOP-DONG-SLOT-CC30.md §13): BN:r003/SlotBetHistoryDetail9801.ts, SlotBetSummaryHistory9801.ts and
    // TableHistoryDetail9801.ts read it — every step as the frame it was played with showed it.
    // ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// SlotBetHistoryDetail9801.ts:47-60, 184-189: "normal" the paid spin, "respin" each respin ("Respin" n), "free" each free spin; the
    /// index the step's version less one, the sixth field 1 on a step that popped.
    /// </summary>
    public JsonArray HistoryScroll(Cc30SessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var scroll = new JsonArray();
        foreach (var played in session.Steps)
        {
            scroll.Add(string.Create(CultureInfo.InvariantCulture, $"{played.Version - 1}:{ModeOf(played.Command)}:0:0:0:{(played.JackpotTier is null ? 0 : 1)}"));
        }

        return scroll;
    }

    /// <summary>SlotBetSummaryHistory9801.ts:24-27: the whole win, the paid game's (its respins in it), the free game's, the jackpot's, and each pop.</summary>
    public JsonObject HistorySummary(Cc30SessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var pops = new JsonArray();
        foreach (var played in session.Steps.Where(step => step.JackpotTier is not null))
        {
            pops.Add(new JsonObject { ["id"] = Cc30SlotFrame.PoolKey(ServiceId, played.BetLevel, played.JackpotTier!.Value), ["amt"] = played.JackpotWon + played.Boost });
        }

        return new JsonObject
        {
            ["totalWinAmount"] = session.Won,
            ["totalNormalWinAmount"] = session.Steps.Where(step => step.Command != PlayCommand.FreeSpin).Sum(step => step.Won),
            ["totalFreeWinAmount"] = session.Steps.Where(step => step.Command == PlayCommand.FreeSpin).Sum(step => step.Won),
            ["totalJpWinAmount"] = session.Steps.Sum(step => step.JackpotWon + step.Boost),
            ["jpInfo"] = pops,
        };
    }

    /// <summary>
    /// TableHistoryDetail9801.ts:95-130, 195-215: the step's mode, its grid, its lines, the moon and what the step was
    /// (<c>result.metaDataDetail</c>: tFp, ss, fg, jp), its win, the free game's, and the pop it paid.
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
        var detail = new JsonObject
        {
            ["tFp"] = frame["tFp"]!.DeepClone(),
            ["ss"] = frame["ss"]!.DeepClone(),
        };
        if (frame["fg"] is { } fg)
        {
            detail["fg"] = fg.DeepClone();
        }

        if (frame["jp"] is { } jp)
        {
            detail["jp"] = jp.DeepClone();
        }

        var item = new JsonObject
        {
            ["mode"] = ModeOf(played.Command),
            ["matrixResult"] = frame["mx"]!.DeepClone(),
            // Config9801.ts NORMAL_TABLE_FORMAT: five columns of three.
            ["matrixFormat"] = new JsonArray(3, 3, 3, 3, 3),
            ["result"] = new JsonObject { ["metaDataDetail"] = detail },
            ["betDenom"] = bet.Coin,
            ["winAmount"] = played.Won,
            ["totalFreeWinAmount"] = session.Steps.Where(step => step.Command == PlayCommand.FreeSpin).Sum(step => step.Won),
        };
        if (frame["pl"] is { } lines)
        {
            item["paylines"] = lines.DeepClone();
        }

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

    private static string ModeOf(PlayCommand command) => command switch
    {
        PlayCommand.NormalSpin => "normal",
        PlayCommand.Respin => "respin",
        _ => "free",
    };

    private static CoinBet BetOf(int betLevel, int extraLevel, long sessionId) =>
        BiNgoGame.Ladder.At(betLevel, extraLevel) ?? throw new InvalidOperationException($"Session {sessionId} is of no bet of Bí Ngô.");

    private static JsonObject Head(Guid publicId, int version, string? commandId, string betId, bool finished, string userId)
    {
        var frame = new JsonObject
        {
            ["id"] = publicId.ToString("D"),
            ["uId"] = userId,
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

    // The grid as it stops, as drawn when its Wilds turned anything, the turns, and the lines.
    private static void Grid(JsonObject frame, BiNgoSpin spin, CoinBet bet)
    {
        frame["mx"] = Names(spin.Matrix);
        if (spin.Before is { } before)
        {
            frame["mx0"] = Names(before);
            frame["sRw"] = string.Join(';', spin.Spreads.Select(spread => string.Create(CultureInfo.InvariantCulture, $"{spread.Source}:{string.Join(',', spread.Cells)}")));
        }

        if (spin.Lines.Count > 0)
        {
            frame["pl"] = Lines(spin.Lines, bet);
        }
    }

    // fRe: the free spins left (none at the last: the client ends the free game); fta: all the game has had; fa: its spins' wins.
    private static void Spins(JsonObject frame, BiNgoFree free, CoinBet bet)
    {
        if (free.Left > 0)
        {
            frame["fRe"] = free.Left;
        }

        frame["fta"] = free.Total;
        if (free.WonCoins > 0)
        {
            frame["fa"] = bet.Pay(free.WonCoins);
        }
    }

    private static JsonArray Names(IReadOnlyList<BiNgoCell> grid) => new([.. grid.Select(cell => (JsonNode)cell.ToString())]);

    // "<line>;<count>;<amount, four decimals>;<symbol>;<multiplier>" (BNT v 5: "2;4;80000.0000;8;1").
    private static JsonArray Lines(IReadOnlyList<BiNgoLine> lines, CoinBet bet) =>
        new([.. lines.Select(line => (JsonNode)string.Create(
            CultureInfo.InvariantCulture,
            $"{line.Line};{line.Count};{bet.Pay(line.Coins):0.0000};{BiNgoSymbols.Code(line.Symbol)};{line.Multiplier}"))]);
}
