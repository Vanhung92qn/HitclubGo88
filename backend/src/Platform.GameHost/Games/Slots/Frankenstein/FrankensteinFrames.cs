using System.Globalization;
using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Games.Slots.Frankenstein;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Games.Slots.Frankenstein;

/// <summary>
/// Frankenstein's frames, key for key as the recorded server sent them (TutorialData9765.json; docs/HOP-DONG-SLOT-CC30-RESPIN.md §3):
/// the client is the vendor's slot library, which reads every key through its short-to-long map both ways (SL:2579-3097) and plays its
/// modes by the server's word alone — <c>s</c> the mode of the frame (1, 2, 8 for a respin), <c>nm</c> the mode to run next (1, 2, 8),
/// <c>fm</c> the path of modes the session came by ("1:2", "1:2:8"; §3.5.5). A respin's frames carry the cells it drew again
/// (<c>nIr</c>), the ones the next draws again (<c>rSi</c>) and the respins the session was given (<c>rta</c>); the grid carries its
/// Mega pins as <c>fBi</c> / <c>hBi</c>, without which the client throws (§3.10.1 5). Never <c>opt</c>: the client would run a mode
/// "21" it has not (§3.5.1). Every frame carries <c>uId</c>; none the operator's promotion (<c>pro</c>).
/// </summary>
internal sealed class FrankensteinFrames : ICc30SlotFrames
{
    public const string ServiceId = "9765";

    /// <summary>
    /// The 20 fixed lines a history row tells: the slotlib cell writes them where its lines label is (r110/BetCellHistoryModule.ts:113-115,
    /// else its prefab's "18"); 9765's prefab keeps that node off, so nothing shows of it.
    /// </summary>
    public int? BettingLines => FrankensteinSymbols.LineCount;

    // The library's modes (SL:3761-3763, 4417-4428): the paid game, the free game, a respin.
    private const int NormalMode = 1;
    private const int FreeMode = 2;
    private const int RespinMode = 8;

    // The paths of modes a frame came by (TD: none at the paid spin, "1:2" a free spin, "1:2:8" a respin).
    private const string FreePath = "1:2";
    private const string RespinPath = "1:2:8";

    /// <summary>
    /// The join's <c>exD</c>: <c>mb</c> the ten totals keyed 1 to 9 and "a" (§3.3: the bundle declares no bets, the server's are the
    /// game's); no <c>eb</c> — the client keeps its one extra key "0"; <c>ed</c> the big wins' thresholds (§3.10.1 9). No <c>ec</c>:
    /// one without "c:" breaks the join (§3.10.1 3).
    /// </summary>
    public JsonObject Extend(Cc30SlotCarries carries)
    {
        ArgumentNullException.ThrowIfNull(carries);
        return new JsonObject
        {
            ["mb"] = Cc30SlotFrame.Ladder([.. FrankensteinGame.Ladder.All.Select(bet => bet.TotalBet)]),
            ["ed"] = Cc30SlotFrame.BigWinThresholds,
        };
    }

    public JsonObject Step(Cc30SlotPlayed played, string userId)
    {
        ArgumentNullException.ThrowIfNull(played);
        var shown = FrankensteinGame.ReadShown(played.Shown);
        var after = shown.After;
        var bet = BetOf(played.BetLevel, played.ExtraLevel, played.SessionId);
        var frame = Head(played.PublicId, played.Version, played.CommandId, played.BetId, played.Finished, userId);
        frame["s"] = played.Command switch
        {
            PlayCommand.NormalSpin => NormalMode,
            PlayCommand.Respin => RespinMode,
            _ => FreeMode,
        };
        frame["nm"] = NextMode(after.Phase);
        if (played.Command != PlayCommand.NormalSpin)
        {
            frame["fm"] = played.Command == PlayCommand.Respin ? RespinPath : FreePath;
        }

        Grid(frame, shown.Matrix, shown.Megas);
        if (played.Command != PlayCommand.Respin && FrankensteinSymbols.LinesOf(shown.Matrix) is { Count: > 0 } lines)
        {
            frame["pl"] = Lines(lines, bet);
        }

        if (shown.CashCoins > 0)
        {
            frame["icAmt"] = bet.Pay(shown.CashCoins);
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
            Spins(frame, free, bet, spinWon: played.Command != PlayCommand.NormalSpin);
        }

        Respins(frame, after, played.Command == PlayCommand.Respin ? shown.Respun : null);
        if (played.SessionWon > 0)
        {
            frame["wat"] = played.SessionWon;
        }

        // The big win of a free spin is the free spin's with its respins, told on the frame that ends it (TD[16]: cfa 546,000, MEGA) —
        // whether that frame paid anything itself or not: a chain that ends on five pins pays nothing, the lines of its trigger were the
        // win. Never on a frame that holds the grid for a respin (the free spin is not over). Of a paid spin, its own.
        var big = played.Command == PlayCommand.NormalSpin ? played.Won : after.Free is { } spun ? bet.Pay(spun.SpinCoins) : 0;
        if (big > 0 && after.Phase != FrankensteinPhase.Respin && Cc30SlotFrame.WinType(big, bet.TotalBet) is { } type)
        {
            frame["wt"] = type;
            frame["bwa"] = big;
        }

        if (played.JackpotTier is { } tier)
        {
            // The pool as it paid (TD[12]: jpAmt, jp ["9765_4_GRAND;7500100.0"]): wat counts it, wa, cfa and fa do not.
            frame["jpAmt"] = played.JackpotWon + played.Boost;
            frame["jp"] = new JsonArray(string.Concat(Cc30SlotFrame.PoolKey(ServiceId, played.BetLevel, tier), ";", Cc30SlotFrame.Amount(played.JackpotWon + played.Boost)));
        }

        return frame;
    }

    /// <summary>
    /// An open session as the join resumes it (§3.9.1): the client builds its path of modes from <c>fm</c> and <c>nm</c> — the free game
    /// at <c>nm</c> 2, then a respin when <c>nm</c> is 8 or <c>rRe</c> above 0 (SL:4222-4233) — and shows the session's last grid
    /// (<c>mx</c>, its Mega pins while it is the paid spin's), its pins held again from <c>rSi</c> (FR:r008/SlotTableModule9765.ts:234-237).
    /// </summary>
    public JsonObject Resume(Cc30OpenSession open, string userId)
    {
        ArgumentNullException.ThrowIfNull(open);
        var session = FrankensteinGame.Read(open.State);
        var free = session.Free ?? throw new InvalidOperationException($"Open session {open.SessionId} plays no free game.");
        var bet = BetOf(open.BetLevel, open.ExtraLevel, open.SessionId);
        var frame = Head(open.PublicId, open.Version, null, bet.Id, finished: false, userId);
        var respun = session.Phase == FrankensteinPhase.Respin && session.Chain > 0;
        frame["s"] = free.Played == 0 ? NormalMode : respun ? RespinMode : FreeMode;
        frame["nm"] = NextMode(session.Phase);
        if (free.Played > 0)
        {
            frame["fm"] = respun ? RespinPath : FreePath;
        }

        Grid(frame, session.Matrix, session.Megas);
        if (free.Played == 0)
        {
            frame["fg"] = free.Total;
        }

        Spins(frame, free, bet, spinWon: free.Played > 0);
        Respins(frame, session, null);
        if (open.Won > 0)
        {
            frame["wat"] = open.Won;
        }

        return frame;
    }

    // ---------------------------------------------------------------------------------------------------------------------------
    // The history's detail (§3.9.3): the library's own popup (CC/r110), every step as the frame it was played with showed it.
    // ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>"index:mode" a step (SL:3275-3330): "normal" the paid spin, "free" each free spin, "respin" each respin; the index its version less one.</summary>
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

    /// <summary>
    /// The session's totals as the summary shows them (_formatSummaryData, SL:3233-3272): the paid game's, the free game's (its respins
    /// in it), the jackpots'. No <c>selectedOption</c>: 2 would show the free game's win as a top-up's.
    /// </summary>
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
    /// A step as the detail draws it (CC/r110/BetHistoryDetailModule.ts:180-197; FR:r006/BetHistoryGameMode9765.ts:27-40): its mode, grid
    /// and lines, its win and pool, and <c>result.metaDataDetail</c> — always there, read unchecked — with the instant cash and the Mega
    /// pins; <c>paylines</c> always an array, which the cash's view reads unchecked (FR:r006/BetHistoryPaytableView9765.ts:29-31).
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
        foreach (var key in new[] { "icAmt", "fBi", "hBi", "jpAmt" })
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
            // TABLE_FORMAT [3,3,3,3,3] (FR:r008/TableModuleConfig9765.ts:26).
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

    private static int NextMode(FrankensteinPhase phase) => phase switch
    {
        FrankensteinPhase.Respin => RespinMode,
        FrankensteinPhase.FreeGame => FreeMode,
        _ => NormalMode,
    };

    private static string ModeOf(PlayCommand command) => command switch
    {
        PlayCommand.NormalSpin => "normal",
        PlayCommand.Respin => "respin",
        _ => "free",
    };

    private static CoinBet BetOf(int betLevel, int extraLevel, long sessionId) =>
        FrankensteinGame.Ladder.At(betLevel, extraLevel) ?? throw new InvalidOperationException($"Session {sessionId} is of no bet of Frankenstein.");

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

    // The grid as it stops, by reel, and each Mega pin it shows: whole ones in fBi, cut ones in hBi (FR:r008/SlotTableData9765.ts:50-84).
    private static void Grid(JsonObject frame, IReadOnlyList<FrankensteinSymbol> matrix, IReadOnlyList<FrankensteinMega> megas)
    {
        frame["mx"] = new JsonArray([.. matrix.Select(symbol => (JsonNode)FrankensteinSymbols.Code(symbol))]);
        if (megas.Where(mega => mega.Full).Select(mega => (JsonNode)mega.ToString()).ToArray() is { Length: > 0 } whole)
        {
            frame["fBi"] = new JsonArray(whole);
        }

        if (megas.Where(mega => !mega.Full).Select(mega => (JsonNode)mega.ToString()).ToArray() is { Length: > 0 } cut)
        {
            frame["hBi"] = new JsonArray(cut);
        }
    }

    // fRe: the free spins left (none at the last: the client ends the free game, SL:4946-4957); fta: the game's ten; fa: what it paid,
    // its pools left out; cfa: what the free spin in play paid with its respins (none on the paid spin's frame).
    private static void Spins(JsonObject frame, FrankensteinFree free, CoinBet bet, bool spinWon)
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

        if (spinWon && free.SpinCoins > 0)
        {
            frame["cfa"] = bet.Pay(free.SpinCoins);
        }
    }

    // A respin to come: rRe 1 and rSi, every cell that holds no Mini pin (§3.6.3; the client throws without it); rta every frame once
    // the session was given one — the client clears the held pins at the chain's end only by it (FR:r008/StickySymbolData9765.ts:32-34);
    // nIr on a respin's own frame alone: the first frame of a chain has none (FR:r003/FreeGameWriter9765.ts:33-47).
    private static void Respins(JsonObject frame, FrankensteinSession after, IReadOnlyList<int>? respun)
    {
        if (after.Phase == FrankensteinPhase.Respin)
        {
            frame["rRe"] = 1;
        }

        if (after.Respins > 0)
        {
            frame["rta"] = after.Respins;
        }

        if (respun is not null)
        {
            frame["nIr"] = new JsonArray([.. respun.Select(cell => (JsonNode)cell)]);
        }

        if (after.Phase == FrankensteinPhase.Respin)
        {
            frame["rSi"] = new JsonArray([.. FrankensteinSymbols.RespunOf(after.Matrix).Select(cell => (JsonNode)cell)]);
        }
    }

    // "<line>;<count>;<amount, four decimals>;<symbol>" (TD[1]: "1;5;50000.0000;2").
    private static JsonArray Lines(IReadOnlyList<LinePay> lines, CoinBet bet) =>
        new([.. lines.Select(line => (JsonNode)string.Create(
            CultureInfo.InvariantCulture,
            $"{line.Line};{line.Count};{bet.Pay(line.Value):0.0000};{FrankensteinSymbols.Code((FrankensteinSymbol)line.Symbol)}"))]);
}
