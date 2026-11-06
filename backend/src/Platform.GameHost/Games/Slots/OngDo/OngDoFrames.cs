using System.Globalization;
using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Games.Slots.OngDo;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Games.Slots.OngDo;

/// <summary>
/// Ông Đồ's frames, key for key as the recorded server sent them (TutorialData9932.json; docs/HOP-DONG-SLOT-CC30.md §18): short keys,
/// <c>isF</c>/<c>isT</c> as "T"/"F", a pay line's amount and <c>ma</c>'s with two decimals, a key left out where the recording leaves
/// it out. The ribbon rides on every frame: <c>bro</c> the one over the reels, <c>abro</c> every bet level's — which a paid frame must
/// carry, since the client reads the ribbon of a paid spin from it (DataStore9932.ts:43-58) — and <c>nxbro</c> the next one. The
/// client never reads <c>pbro</c> nor <c>ma</c>'s absence: <c>pbro</c> is not sent. OD = cc30-ongdo-9932/_restored_scripts/.
/// </summary>
internal sealed class OngDoFrames : ICc30SlotFrames
{
    public const string ServiceId = "9932";

    /// <summary>
    /// The resumed session's paid ribbons, under a long key the client's key map does not hold (OD:r001/Director9932.ts:40-44; the
    /// map's <c>nbro</c> is <c>normalBonusRoll</c>, singular): every level, as <c>abro</c> — the client keeps them all, as from eData.
    /// </summary>
    public const string NormalBonusRolls = "normalBonusRolls";

    // StateGameMode (CustomEnum.ts): what s says a frame is.
    private const int NormalState = 1;
    private const int FreeState = 2;

    /// <summary>
    /// The join's <c>exD</c>: <c>mb</c> the eight bets by their totals (BETS, Config9932.ts:28-37) — no <c>eb</c>, the client keeps
    /// EXTRA_BETS {0: 1} (Director.ts:404-416) — and <c>ed</c> (eData) every level's ribbon (OD:r001/Director9932.ts:36-48). Nothing
    /// after a '#': the client would read it as a ribbon (DataStore9932.ts:91-109), and needs no big win thresholds of the server.
    /// </summary>
    public JsonObject Extend(Cc30SlotCarries carries)
    {
        ArgumentNullException.ThrowIfNull(carries);
        return new JsonObject
        {
            ["mb"] = Cc30SlotFrame.Ladder([.. OngDoGame.Ladder.All.Select(bet => bet.TotalBet)]),
            ["ed"] = AllRolls(OngDoGame.RollsOf(carries)),
        };
    }

    public JsonObject Step(Cc30SlotPlayed played, string userId)
    {
        ArgumentNullException.ThrowIfNull(played);
        var shown = OngDoGame.ReadShown(played.Shown);
        var bet = OngDoGame.Ladder.At(played.BetLevel, played.ExtraLevel) ?? throw new InvalidOperationException($"Session {played.SessionId} is of no bet of Ông Đồ.");
        var frame = Head(played.PublicId, played.Version, played.CommandId, played.BetId, played.Finished, userId);
        var spin = shown.Spin;
        frame["s"] = played.Command == PlayCommand.NormalSpin ? NormalState : FreeState;
        Reels(frame, spin, shown.After, bet);
        if (played.Command == PlayCommand.NormalSpin)
        {
            // A paid spin that opens the free game: its spins, and the free game's fresh ribbon the client flips to (OD:r001/FreeGameDirector9932.ts:44-65).
            if (shown.After.Free is { } opened)
            {
                frame["fg"] = opened.Total;
                frame["nxbro"] = shown.NextRoll!.ToString();
            }
        }
        else
        {
            var free = shown.After.Free ?? throw new InvalidOperationException($"Step {played.Version} of session {played.SessionId} is a free spin of no free game.");
            Spins(frame, free, bet);
            if (free.Left == 0)
            {
                // The last: the level's ribbon after the free game, which the client flips back to (OD:r001/FreeGameWriter9932.ts:221-249).
                frame["nxbro"] = shown.NextRoll!.ToString();
                BigWin(frame, bet.Pay(free.WonCoins), bet);
            }
        }

        if (played.Won > 0)
        {
            frame["wa"] = played.Won;
        }

        if (played.SessionWon > 0)
        {
            frame["wat"] = played.SessionWon;
        }

        if (played.JackpotTier is { } tier)
        {
            // The pool as it paid: the client reads the last entry's amount (OD:r001/FreeGameWriter9932.ts:156-160).
            frame["jp"] = new JsonArray(string.Concat(Cc30SlotFrame.PoolKey(ServiceId, played.BetLevel, tier), ";", Cc30SlotFrame.Amount(played.JackpotWon + played.Boost)));
        }

        return frame;
    }

    /// <summary>
    /// An open session as the join resumes it. The client's resume script (OD:r001/NormalGameWriter9932.ts:24-125) shows the paid spin
    /// from <c>nMx</c> and <c>nLn</c>, enters the free game when <c>fRe</c> is above zero, on the last free spin's <c>fMx</c> if any;
    /// the free game's director then flips the ribbon to <c>nxbro</c> if the frame has one, else to <c>bro</c> (FreeGameDirector9932.ts:37-66).
    /// So: no free spin played yet, the paid ribbon in <c>bro</c> and the free one in <c>nxbro</c>; else the free ribbon in <c>bro</c>. And
    /// every level's paid ribbon under <see cref="NormalBonusRolls"/> (Director9932.ts:39-44).
    /// </summary>
    public JsonObject Resume(Cc30OpenSession open, string userId)
    {
        ArgumentNullException.ThrowIfNull(open);
        var session = OngDoGame.Read(open.State);
        var bet = OngDoGame.Ladder.At(open.BetLevel, open.ExtraLevel) ?? throw new InvalidOperationException($"Session {open.SessionId} is of no bet of Ông Đồ.");
        var free = session.Free ?? throw new InvalidOperationException($"Open session {open.SessionId} plays no free game.");
        var frame = Head(open.PublicId, open.Version, null, bet.Id, finished: false, userId);
        frame["s"] = FreeState;
        frame["nMx"] = Names(session.Matrix);
        var paid = OngDoSymbols.Pays.Read([.. session.Matrix], 3, OngDoSymbols.Wild);
        if (paid.Count > 0)
        {
            frame["nLn"] = Lines(paid, bet);
        }

        if (session.FreeMatrix is { } last)
        {
            frame["fMx"] = Names(last);
        }

        frame["abro"] = AllRolls(session.Rolls);
        if (free.Played == 0)
        {
            frame["bro"] = session.Rolls[open.BetLevel - 1].ToString();
            frame["nxbro"] = free.Roll.ToString();
        }
        else
        {
            frame["bro"] = free.Roll.ToString();
        }

        Spins(frame, free, bet);

        if (open.Won > 0)
        {
            frame["wat"] = open.Won;
        }

        frame[NormalBonusRolls] = AllRolls(session.Rolls);
        return frame;
    }

    // ---------------------------------------------------------------------------------------------------------------------------
    // The history's detail (docs/HOP-DONG-SLOT-CC30.md §13): OD:r003/SlotBetHistoryDetail9932.ts, SlotBetSummaryHistory9932.ts and
    // SlotBetTableHistoryDetail9932.ts read it — every step as the frame it was played with showed it.
    // ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// SlotBetHistoryDetail9932.ts:210-220: "normal" the paid spin, "free" each free spin ("Free" n); the index is the step's version
    /// less one, the sixth field 1 on a step that popped. The third to fifth fields no class of Ông Đồ reads.
    /// </summary>
    public JsonArray HistoryScroll(Cc30SessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var scroll = new JsonArray();
        foreach (var played in session.Steps)
        {
            var (mode, option) = played.Command == PlayCommand.NormalSpin ? ("normal", 0) : ("free", 1);
            scroll.Add(string.Create(CultureInfo.InvariantCulture, $"{played.Version - 1}:{mode}:{option}:0:0:{(played.JackpotTier is null ? 0 : 1)}"));
        }

        return scroll;
    }

    /// <summary>SlotBetSummaryHistory9932.ts:31-55: the whole win, the paid spin's, the free game's, and each pop by its pool's key (MAJOR or not).</summary>
    public JsonObject HistorySummary(Cc30SessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        long normal = 0;
        long free = 0;
        var pops = new JsonArray();
        foreach (var played in session.Steps)
        {
            if (played.Command == PlayCommand.NormalSpin)
            {
                normal += played.Won;
            }
            else
            {
                free += played.Won;
            }

            if (played.JackpotTier is { } tier)
            {
                pops.Add(new JsonObject { ["id"] = Cc30SlotFrame.PoolKey(ServiceId, played.BetLevel, tier), ["amt"] = played.JackpotWon + played.Boost });
            }
        }

        return new JsonObject
        {
            ["totalWinAmount"] = session.Won,
            ["totalNormalWinAmount"] = normal,
            ["totalFreeWinAmount"] = free,
            ["jpInfo"] = pops,
        };
    }

    /// <summary>
    /// SlotBetTableHistoryDetail9932.ts:56-90: the step's mode, its grid column by column, its ribbon (<c>result.bonusRoll</c>, its coins
    /// shown at <c>betDenom</c> a coin: MiniSymbols9932.ts:330-335), its win, the free game's, and the pop it paid.
    /// </summary>
    public JsonObject? HistoryStep(Cc30SessionRecord session, int index, string userId)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (index < 0 || index >= session.Steps.Count)
        {
            return null;
        }

        var played = session.Steps[index];
        var spin = OngDoGame.ReadShown(played.Shown).Spin;
        var bet = OngDoGame.Ladder.At(played.BetLevel, played.ExtraLevel) ?? throw new InvalidOperationException($"Session {played.SessionId} is of no bet of Ông Đồ.");
        var item = new JsonObject
        {
            ["mode"] = played.Command == PlayCommand.NormalSpin ? "normal" : "free",
            ["matrixResult"] = Names(spin.Matrix),
            // Config9932.ts NORMAL_TABLE_FORMAT: five columns of three.
            ["matrixFormat"] = new JsonArray(3, 3, 3, 3, 3),
            ["result"] = new JsonObject { ["bonusRoll"] = spin.Roll.ToString() },
            ["betDenom"] = bet.Coin,
            ["winAmount"] = played.Won,
            ["totalFreeWinAmount"] = session.Steps.Where(step => step.Command == PlayCommand.FreeSpin).Sum(step => step.Won),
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

    // What every spin's frame shows: the grid, its ways, the ribbon over the reels, every level's, and what the Scatters took (ma).
    private static void Reels(JsonObject frame, OngDoSpin spin, OngDoSession after, CoinBet bet)
    {
        frame["mx"] = Names(spin.Matrix);
        if (spin.Wins.Count > 0)
        {
            frame["pl"] = Lines(spin.Wins, bet);
        }

        frame["bro"] = spin.Roll.ToString();
        frame["abro"] = AllRolls(after.Rolls);
        if (spin.CellCoins > 0)
        {
            frame["ma"] = string.Join(';', Enumerable.Range(1, 5).Select(reel => Cc30SlotFrame.Decimals(bet.Pay(spin.CoinsOver(reel)))));
        }
    }

    // fRe: the free spins left (none at the last: the client ends the free game, FreeGameWriter9932.ts:221); fta: all it won; fa: the
    // free spins' wins without a jackpot.
    private static void Spins(JsonObject frame, OngDoFreeGame free, CoinBet bet)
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

    // The last free spin's win type by the free game's wins over the total bet, at 10, 20 and 30 of it (TutorialData9932.json's last
    // frame: wt "SUPER", bwc; no bwa).
    private static void BigWin(JsonObject frame, long won, CoinBet bet)
    {
        frame["bwc"] = Cc30SlotWire.BigWinConfig;
        var times = won / bet.TotalBet;
        if (times >= 10)
        {
            frame["wt"] = times >= 30 ? "SUPER" : times >= 20 ? "MEGA" : "BIG";
        }
    }

    /// <summary>Every level's ribbon, "10:&lt;ribbon&gt;,20:…,80:…": each keyed by its <c>bId</c> (DataStore9932.ts:91-109).</summary>
    private static string AllRolls(IReadOnlyList<BonusRoll> rolls) =>
        string.Join(',', rolls.Select((roll, at) => string.Create(CultureInfo.InvariantCulture, $"{at + 1}{OngDoGame.Ladder.FirstExtraKey}:{roll}")));

    private static JsonArray Names(IReadOnlyList<short> matrix) =>
        new([.. matrix.Select(symbol => (JsonNode)OngDoSymbols.NameOf(symbol))]);

    // "<symbol>;<amount, two decimals>;<reels>;<ways>;<coins of the table>" (SlotUtils.ts:94-108).
    private static JsonArray Lines(IReadOnlyList<WayWin> wins, CoinBet bet) =>
        new([.. wins.Select(win => (JsonNode)string.Create(
            CultureInfo.InvariantCulture,
            $"{OngDoSymbols.NameOf(win.Symbol)};{Cc30SlotFrame.Decimals(bet.Pay(win.Coins))};{win.Reels};{win.Ways};{win.Pay}"))]);
}
