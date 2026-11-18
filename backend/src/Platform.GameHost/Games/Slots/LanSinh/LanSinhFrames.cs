using System.Globalization;
using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Games.Slots.LanSinh;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Games.Slots.LanSinh;

/// <summary>
/// Lân Sinh Phú Quý's frames, key for key as the recorded server sent them (TutorialData9738.json; docs/HOP-DONG-SLOT-CC30-WAYS.md §2):
/// short keys — the client renames ten of them and drops the short name (DataStore9738.ts:126-142) — <c>isF</c>/<c>isT</c> as "T"/"F",
/// a pay line's amount with four decimals, <c>mx0</c> the stopped grid and, after a Wild turned, the grid it left; a key left out where
/// the recording leaves it out. LS = cc30-lan-sinhphu-quy-9738/_restored_scripts/.
/// </summary>
internal sealed class LanSinhFrames : ICc30SlotFrames
{
    public const string ServiceId = "9738";

    /// <summary>
    /// The big wins the server tells (LS7; the client shows one only when a frame has <c>bwa</c>, LS:r001/MainGameWriter9738.ts:72): BIG,
    /// MEGA and SUPER at 10, 20 and 30 total bets, what the join's eData tells.
    /// </summary>
    public const string BigWinThresholds = "bw:10;20;30";

    // StateGameMode (CustomEnum.ts): what s says a frame is.
    private const int NormalState = 1;
    private const int FreeState = 2;
    private const int BonusState = 4;

    /// <summary>
    /// The join's <c>exD</c>: <c>mb</c> the ten bets by their totals, keyed 1 to 9 then "a" — no <c>eb</c>, the client keeps EXTRA_BETS
    /// {0: 1} — and <c>ed</c> the big win thresholds and every level's Lân, "amc:&lt;bId&gt;-&lt;wilds&gt;-&lt;level&gt;;…" (the client finds
    /// each part by its name among the '#'s: Director.ts:342-357, LS:r001/Director9738.ts:37-50, DataStore9738.ts:284-292).
    /// </summary>
    public JsonObject Extend(Cc30SlotCarries carries)
    {
        ArgumentNullException.ThrowIfNull(carries);
        var levels = LanSinhGame.Ladder.All.Select(bet =>
        {
            var carry = LanSinhGame.CarryOf(carries, bet.BetLevel);
            return string.Create(CultureInfo.InvariantCulture, $"{bet.Id}-{carry.Wilds}-{carry.Level}");
        });
        return new JsonObject
        {
            ["mb"] = Cc30SlotFrame.Ladder([.. LanSinhGame.Ladder.All.Select(bet => bet.TotalBet)]),
            ["ed"] = string.Concat(BigWinThresholds, "#amc:", string.Join(';', levels)),
        };
    }

    public JsonObject Step(Cc30SlotPlayed played, string userId)
    {
        ArgumentNullException.ThrowIfNull(played);
        var shown = LanSinhGame.ReadShown(played.Shown);
        var bet = BetOf(played.BetLevel, played.ExtraLevel, played.SessionId);
        var after = shown.After;
        var frame = Head(played.PublicId, played.Version, played.CommandId, played.BetId, played.Finished, userId);
        frame["s"] = played.Command switch
        {
            PlayCommand.NormalSpin => NormalState,
            PlayCommand.FreeSpin => FreeState,
            _ => BonusState,
        };
        frame["ami"] = Lion(after.Lion);
        if (shown.Spin is { } spin)
        {
            Reels(frame, spin, bet);
            if (spin.FreeSpinsWon > 0)
            {
                // A paid spin's free spins, or the five a free spin adds: the client plays the cutscene and counts on fRe.
                frame["fg"] = spin.FreeSpinsWon;
            }

            if (spin.Envelopes)
            {
                frame["bg"] = 1;
            }

            BigWin(frame, played.Won, bet);
        }
        else
        {
            Picked(frame, shown.Pick!, bet);
        }

        Free(frame, after, bet, played.Command);
        Envelopes(frame, after);
        if (played.Won + played.JackpotWon + played.Boost > 0)
        {
            frame["wa"] = played.Won + played.JackpotWon + played.Boost;
        }

        if (played.SessionWon > 0)
        {
            frame["wat"] = played.SessionWon;
        }

        if (played.JackpotTier is { } tier)
        {
            // The pool as it paid, without the house's extras (TutorialData9738.json frame 14: jp 1,000,000, jpAmt 1,000,000, wa 1,100,000).
            frame["jp"] = new JsonArray(string.Concat(Cc30SlotFrame.PoolKey(ServiceId, played.BetLevel, tier), ";", Cc30SlotFrame.Amount(played.JackpotWon)));
            frame["jpAmt"] = played.JackpotWon;
        }

        return frame;
    }

    /// <summary>
    /// An open session as the join resumes it (LS:r001/MainGameWriter9738.ts:24-49, 187-224; FreeGameWriter9738.ts:24-41;
    /// BonusDirector9738.ts:85-111): the paid spin from <c>nMx</c>, <c>nLn</c> and its strip <c>ngsi</c>; Lì Xì in play from <c>bRe</c>,
    /// the envelopes opened (<c>lreu</c>) and the extras (<c>bic</c>); the free game from <c>fRe</c>, on the last free spin's <c>fMx</c>
    /// and strip <c>fgsi</c> — Lì Xì between free spins is resumed inside the free game, which the client tells by <c>fMx</c>.
    /// </summary>
    public JsonObject Resume(Cc30OpenSession open, string userId)
    {
        ArgumentNullException.ThrowIfNull(open);
        var session = LanSinhGame.Read(open.State);
        var bet = BetOf(open.BetLevel, open.ExtraLevel, open.SessionId);
        var frame = Head(open.PublicId, open.Version, null, bet.Id, finished: false, userId);
        frame["s"] = session.Phase == LanSinhPhase.Envelopes ? BonusState : FreeState;
        frame["ami"] = Lion(session.Lion);
        frame["nMx"] = Names(session.Matrix);
        var paid = LanSinhSymbols.Pays.Read([.. session.Matrix], LanSinhSpin.Rows);
        if (paid.Count > 0)
        {
            frame["nLn"] = Lines(paid, bet);
        }

        if (session.Stack is { } stack)
        {
            frame["ngsi"] = Strip(stack);
        }

        if (session.FreeMatrix is { } last)
        {
            frame["fMx"] = Names(last);
            if (session.FreeStack is { } freeStack)
            {
                frame["fgsi"] = Strip(freeStack);
            }
        }

        if (session.Free is { } free)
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

        if (session.Phase == LanSinhPhase.Envelopes && session.Envelopes is { } envelopes)
        {
            frame["bRe"] = 1;
            frame["bTa"] = session.EnvelopesPlayed;
            frame["bpRe"] = envelopes.Closed.Count - 1;
            frame["lrea"] = Cells(envelopes.Closed);
            if (envelopes.Opened.Count > 0)
            {
                frame["lreu"] = Opened(envelopes);
                frame["bic"] = Extras(envelopes, bet);
            }
        }

        if (open.Won > 0)
        {
            frame["wat"] = open.Won;
        }

        return frame;
    }

    // ---------------------------------------------------------------------------------------------------------------------------
    // The history's detail (docs/HOP-DONG-SLOT-CC30-WAYS.md §2.11): LS:r004/SlotBetHistoryDetail9738.ts and SlotTableHistoryDetail9738.ts
    // read it, one step at a time as Na Tra's does — every step as the frame it was played with showed it.
    // ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// SlotBetHistoryDetail9738.ts:232-270: "normal" the paid spin, "free" each free spin ("Free" n), "bonus" each pick — a run of picks is
    /// one tab, at its last; the index is the step's version less one, the sixth field the pool a pick popped (0 for none).
    /// </summary>
    public JsonArray HistoryScroll(Cc30SessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var scroll = new JsonArray();
        foreach (var played in session.Steps)
        {
            var mode = ModeOf(played.Command);
            scroll.Add(string.Create(CultureInfo.InvariantCulture, $"{played.Version - 1}:{mode}:0:0:0:{played.JackpotWon}"));
        }

        return scroll;
    }

    /// <summary>
    /// The whole win, the paid spin's, the free game's, Lì Xì's, and each pop by its pool's key. The popup has no bonus line: its
    /// jackpot line reads <c>totalJpWinAmount</c> (SlotBetSummaryHistory.ts:64-71), then the version's <c>metaData.totalJpBonusWinAmount</c>
    /// over it (SlotBetSummaryHistory9738.ts:25-27) — both Lì Xì's whole win, its pools and their extras.
    /// </summary>
    public JsonObject HistorySummary(Cc30SessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        long normal = 0;
        long free = 0;
        long bonus = 0;
        var pops = new JsonArray();
        foreach (var played in session.Steps)
        {
            switch (played.Command)
            {
                case PlayCommand.NormalSpin:
                    normal += played.Won;
                    break;
                case PlayCommand.FreeSpin:
                    free += played.Won;
                    break;
                default:
                    bonus += played.JackpotWon + played.Boost;
                    break;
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
            ["totalBonusWinAmount"] = bonus,
            ["totalJpWinAmount"] = bonus,
            ["metaData"] = new JsonObject { ["totalJpBonusWinAmount"] = bonus },
            ["jpInfo"] = pops,
        };
    }

    /// <summary>
    /// SlotTableHistoryDetail9738.ts:55-150: a spin's mode, grid by reel (<c>matrixFormat</c> five of four), its lines and its strip
    /// (<c>result.metaDataDetail.gsi</c>); a pick's envelopes (<c>…lreu</c>), its extras as <c>winAmount</c> and the pool it popped.
    /// </summary>
    public JsonObject? HistoryStep(Cc30SessionRecord session, int index, string userId)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (index < 0 || index >= session.Steps.Count)
        {
            return null;
        }

        var played = session.Steps[index];
        var shown = LanSinhGame.ReadShown(played.Shown);
        var bet = BetOf(played.BetLevel, played.ExtraLevel, played.SessionId);
        var detail = new JsonObject();
        var item = new JsonObject
        {
            ["mode"] = ModeOf(played.Command),
            ["matrixFormat"] = new JsonArray(4, 4, 4, 4, 4),
            ["result"] = new JsonObject { ["metaDataDetail"] = detail },
        };
        if (shown.Spin is { } spin)
        {
            item["matrixResult"] = Names(spin.Matrix);
            item["paylines"] = Lines(spin.Wins, bet);
            item["winAmount"] = played.Won;
            if (spin.Stack is { } stack)
            {
                detail["gsi"] = Strip(stack);
            }
        }
        else
        {
            var envelopes = shown.Pick!.After;
            detail["lreu"] = Opened(envelopes);
            item["winAmount"] = played.Boost;
        }

        item["totalFreeWinAmount"] = session.Steps.Where(step => step.Command == PlayCommand.FreeSpin).Sum(step => step.Won);
        if (played.JackpotTier is { } tier)
        {
            item["latestWinJackpotInfo"] = new JsonArray(new JsonObject
            {
                ["jackpotId"] = Cc30SlotFrame.PoolKey(ServiceId, played.BetLevel, tier),
                ["jackpotAmount"] = played.JackpotWon,
            });
        }

        return item;
    }

    private static string ModeOf(PlayCommand command) => command switch
    {
        PlayCommand.NormalSpin => "normal",
        PlayCommand.FreeSpin => "free",
        _ => "bonus",
    };

    private static CoinBet BetOf(int betLevel, int extraLevel, long sessionId) =>
        LanSinhGame.Ladder.At(betLevel, extraLevel) ?? throw new InvalidOperationException($"Session {sessionId} is of no bet of Lân Sinh.");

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

    // What every spin's frame shows: the stopped grid and the turned one (mx0), the grid it reads (mx), its ways, strip and turns.
    private static void Reels(JsonObject frame, LanSinhSpin spin, CoinBet bet)
    {
        var stopped = string.Join(':', spin.Stopped.Select(LanSinhSymbols.Name));
        frame["mx0"] = spin.Turned ? new JsonArray(stopped, string.Join(':', spin.Matrix.Select(LanSinhSymbols.Name))) : new JsonArray(stopped);
        frame["mx"] = Names(spin.Matrix);
        if (spin.Wins.Count > 0)
        {
            frame["pl"] = Lines(spin.Wins, bet);
        }

        if (spin.Stack is { } stack)
        {
            frame["gsi"] = Strip(stack);
        }

        if (spin.Turns.Count > 0)
        {
            frame["tfw"] = string.Join(',', spin.Turns.Select(turn => string.Create(CultureInfo.InvariantCulture, $"{turn.Cell}:{(turn.Turned ? 1 : 0)}")));
        }
    }

    // A pick: every envelope open so far (lreu), the closed ones (lrea), what the envelope just opened adds (lwb) and the extras of
    // every tier (bic). The pick that wins tells the lwb of the pick before it, as the recording does (frame 14), so that the client
    // shows the winner's extras once, with the jackpot (DataStore9738.ts:114-117).
    private static void Picked(JsonObject frame, EnvelopeReveal reveal, CoinBet bet)
    {
        var envelopes = reveal.After;
        var told = reveal.Won ? envelopes.RevealAt(envelopes.Opened.Count - 2) : reveal.Tier;
        frame["lwb"] = string.Concat(JackpotTiers.Name(told), "-", bet.Pay(LuckyEnvelopes.ExtraOf(told)).ToString(CultureInfo.InvariantCulture), ".0");
        frame["bic"] = Extras(envelopes, bet);
        frame["lreu"] = Opened(envelopes);
    }

    // The free game behind or in play: fRe the spins left (none at the end), fta all it has had, fa its wins (none at 0). A pick tells
    // the free game it waits in, as the recording's picks do, without its wins.
    private static void Free(JsonObject frame, LanSinhSession after, CoinBet bet, PlayCommand command)
    {
        if (after.Free is not { } free)
        {
            return;
        }

        if (free.Left > 0)
        {
            frame["fRe"] = free.Left;
        }

        frame["fta"] = free.Total;
        if (command == PlayCommand.FreeSpin && free.WonCoins > 0)
        {
            frame["fa"] = bet.Pay(free.WonCoins);
        }
    }

    // Lì Xì in play: bRe 1 until its last pick, bTa the session's count, bpRe the closed envelopes less one, lrea the closed ones. After
    // it, the free spins still tell bTa and lrea (the recording's frame 15).
    private static void Envelopes(JsonObject frame, LanSinhSession after)
    {
        if (after.Envelopes is not { } envelopes)
        {
            return;
        }

        if (after.Phase == LanSinhPhase.Envelopes)
        {
            frame["bRe"] = 1;
            frame["bpRe"] = envelopes.Closed.Count - 1;
        }

        frame["bTa"] = after.EnvelopesPlayed;
        frame["lrea"] = Cells(envelopes.Closed);
    }

    // The client shows a big win only when the frame has bwa: from 10 total bets, BIG, MEGA from 20, SUPER from 30 (LS7).
    private static void BigWin(JsonObject frame, long won, CoinBet bet)
    {
        if (won < checked(10 * bet.TotalBet))
        {
            return;
        }

        frame["wt"] = won >= checked(30 * bet.TotalBet) ? "SUPER" : won >= checked(20 * bet.TotalBet) ? "MEGA" : "BIG";
        frame["bwa"] = won;
    }

    private static string Lion(LanSinhCarry lion) => string.Create(CultureInfo.InvariantCulture, $"{lion.Level}:{lion.Wilds}");

    private static string Strip(GoldenStrip strip) =>
        string.Concat(LanSinhSymbols.Name(strip.Symbol), ":", string.Join(',', strip.Reels.Select(reel => reel.ToString(CultureInfo.InvariantCulture))));

    private static JsonArray Opened(EnvelopeState envelopes) =>
        new([.. envelopes.Opened.Select((cell, pick) => (JsonNode)string.Create(CultureInfo.InvariantCulture, $"{cell}:{JackpotTiers.Name(envelopes.RevealAt(pick))}"))]);

    // "TIER-amount.00;…", each tier opened so far, in the order first opened (the client reads them into a map: DataStore9738.ts:276-283).
    private static string Extras(EnvelopeState envelopes, CoinBet bet) =>
        string.Join(';', envelopes.Opened.Select((_, pick) => envelopes.RevealAt(pick)).Distinct().Select(tier =>
            string.Concat(JackpotTiers.Name(tier), "-", Cc30SlotFrame.Decimals(bet.Pay(envelopes.ExtraCoins(tier))))));

    private static JsonArray Cells(IReadOnlyList<int> cells) => new([.. cells.Select(cell => (JsonNode)cell)]);

    private static JsonArray Names(IReadOnlyList<short> matrix) => new([.. matrix.Select(symbol => (JsonNode)LanSinhSymbols.Name(symbol))]);

    // "<symbol>;<amount, four decimals>;<reels>;<ways>;<coins of the table>" (SlotUtils.ts:94-108; TutorialData9738.json "A;2000.0000;3;1;2").
    private static JsonArray Lines(IReadOnlyList<WayWin> wins, CoinBet bet) =>
        new([.. wins.Select(win => (JsonNode)string.Create(
            CultureInfo.InvariantCulture,
            $"{LanSinhSymbols.Name(win.Symbol)};{bet.Pay(win.Coins).ToString("0.0000", CultureInfo.InvariantCulture)};{win.Reels};{win.Ways};{win.Pay}"))]);
}
