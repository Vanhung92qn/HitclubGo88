using System.Globalization;
using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Games.Slots.Santa;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Games.Slots.Santa;

/// <summary>
/// Santa Hậu Đậu's frames, key for key as the recorded server sent them (TutorialData9780.json; docs/HOP-DONG-SLOT-CC30-CASCADE.md §3.1–§3.13):
/// the mode (<c>s</c>, <c>ss</c>: 1 the paid spin, 2 a free spin, 8 a tumble — 81 in the paid game, 82 in the free one); the grid (<c>mx</c>)
/// and, at a spin's last step, the grid before Santa opened his gifts (<c>mx0N</c> / <c>mx0F</c>); the way wins (<c>pl</c>, amounts with
/// four decimals) and their cells (<c>tw</c>, <c>ctw</c>), or with none the Elves the next step takes away (<c>eMPN</c> / <c>eMPF</c>);
/// <c>rRe</c> while a tumble is to come; the gifts (<c>iCN</c> / <c>iCF</c>, <c>mulN</c> / <c>mulF</c>, <c>iNA</c> / <c>iFA</c>) and the
/// sleigh (<c>sMP</c>); what the spin paid so far (<c>cna</c> / <c>cfa</c>) and the Elves' multiplier (<c>eMN</c> / <c>eMF</c>); the
/// free game (<c>fg</c>, <c>fRe</c>, <c>fta</c>); the big win the client never reckons itself (<c>bwa</c>, with <c>wt</c>); the pop
/// (<c>jp</c>, <c>jpAmt</c>). Every frame carries <c>uId</c>, which the client checks (gameStateSlot.ts:932). SA =
/// cc30-the-xmas-bag-9780/_restored_scripts/.
/// </summary>
internal sealed class SantaFrames : ICc30SlotFrames
{
    public const string ServiceId = "9780";

    // StateGameMode and subState (MKM:304, 409): a tumble's subState tells the paid game (81, never recorded) from the free one (82).
    private const int NormalState = 1;
    private const int FreeState = 2;
    private const int TumbleState = 8;
    private const int NormalTumble = 81;
    private const int FreeTumble = 82;

    // The short keys the history's detail reads of a step (SlotBetHistoryDetail9780.ts:293-315; SlotBetTableHistoryDetail9780.ts:50-131).
    private static readonly string[] DetailKeys = ["ss", "eMPN", "eMPF", "eMN", "eMF", "iCN", "iCF", "mulN", "mulF", "cna", "cfa", "jpAmt", "ctw"];

    /// <summary>The bought free game's price in total bets, as <c>eb</c> and the history's <c>metaData.eb</c> tell it: 100 (SA1).</summary>
    public static int BuyTimes => SantaGame.Ladder.ExtraCoins[SantaGame.Bought] / SantaGame.Ladder.ExtraCoins[0];

    /// <summary>
    /// The join's <c>exD</c>: <c>mb</c> the ten bets by their totals, keyed 1 to 9 and "a" (Config's six BETS are another game's, §3.1);
    /// <c>eb</c> the paid spin's extra level and the bought free game's — "0;1" first, or every paid spin would be a bought one (Bet.ts:38-47)
    /// — and <c>ec</c>, which Director9780.ts:40-44 splits unchecked. No <c>ed</c>: the client keeps its own thresholds (SA10).
    /// </summary>
    public JsonObject Extend(Cc30SlotCarries carries) => new()
    {
        ["mb"] = Cc30SlotFrame.Ladder([.. SantaGame.Ladder.All.Where(bet => bet.ExtraLevel == 0).Select(bet => bet.TotalBet)]),
        ["eb"] = string.Create(CultureInfo.InvariantCulture, $"0;1,{SantaGame.Bought};{BuyTimes}"),
        ["ec"] = "",
    };

    public JsonObject Step(Cc30SlotPlayed played, string userId)
    {
        ArgumentNullException.ThrowIfNull(played);
        var shown = SantaGame.ReadShown(played.Shown);
        var bet = BetOf(played.BetLevel, played.ExtraLevel, played.SessionId);
        var free = InFree(shown);
        var frame = Head(played.PublicId, played.Version, played.CommandId, played.BetId, played.Finished, userId);
        var (state, subState) = played.Command switch
        {
            PlayCommand.NormalSpin => (NormalState, NormalState),
            PlayCommand.FreeSpin => (FreeState, FreeState),
            _ => (TumbleState, free ? FreeTumble : NormalTumble),
        };
        frame["s"] = state;
        frame["ss"] = subState;
        if (free)
        {
            // Not read by the client (§3.1); sent as the recording sends it.
            frame["fm"] = played.Command == PlayCommand.Respin ? "1:2:82" : "1:2";
        }

        frame["mx"] = Names(shown.Grid);
        if (shown.Before is { } before)
        {
            frame[free ? "mx0F" : "mx0N"] = Names(before);
        }

        Wins(frame, shown.Grid, shown.Lines, shown.Elves, free, bet);
        if (shown.Removes)
        {
            frame["rRe"] = 1;
        }

        if (shown.After.Removals > 0)
        {
            frame["rta"] = shown.After.Removals;
        }

        if (shown.SpinCoins > 0)
        {
            frame[free ? "cfa" : "cna"] = bet.Pay(shown.SpinCoins);
        }

        if (shown.Elf > 0)
        {
            frame[free ? "eMF" : "eMN"] = shown.Elf;
        }

        if (shown.Before is not null)
        {
            Gifts(frame, shown.Grid, shown.GiftCoins, free, bet);
        }

        if (shown.Sleigh.Count > 0)
        {
            frame["sMP"] = string.Join(':', shown.Sleigh);
        }

        if (shown.FreeSpinsWon > 0)
        {
            frame["fg"] = shown.FreeSpinsWon;
        }

        if (shown.After.Free is { } game)
        {
            if (game.Left > 0)
            {
                frame["fRe"] = game.Left;
            }

            frame["fta"] = game.Total;
        }

        if (played.Won > 0)
        {
            frame["wa"] = played.Won;
        }

        // The spin's win at its last step, from 20 total bets: the client shows a big win only on bwa (SANW:206; SAFW:132), never the pool.
        if (!shown.Removes && Cc30SlotFrame.WinType(bet.Pay(shown.SpinCoins), SpinTotal(bet)) is { } type)
        {
            frame["wt"] = type;
            frame["bwa"] = bet.Pay(shown.SpinCoins);
        }

        if (played.SessionWon > 0)
        {
            frame["wat"] = played.SessionWon;
        }

        if (played.JackpotTier is { } tier)
        {
            // The pool as it paid; the client reads the first entry (SAGW:55-69) and finds the JP cell among the gifts (SAGW:534-548).
            var amount = played.JackpotWon + played.Boost;
            frame["jp"] = new JsonArray(string.Concat(Cc30SlotFrame.PoolKey(ServiceId, played.BetLevel, tier), ";", Cc30SlotFrame.Amount(amount)));
            frame["jpAmt"] = amount;
        }

        return frame;
    }

    /// <summary>
    /// An open session as the join resumes it (SANW:27-158, SAFD:26-76): the paid spin's grid always (<c>nMx</c>: CHANGE_MATRIX reads it
    /// unchecked); in the free game the last free spin's (<c>fMx</c>, absent before the first: SANW:65), what is left (<c>fRe</c>, or
    /// <c>fg</c> before the first spin: SAFD:54) and the game's Elves; mid-tumble <c>rRe</c> with the cells about to go — the wins'
    /// (<c>tw</c>, <c>ctw</c>, their lines in <c>rLn</c>) or the Elves' — so the client blows them and sends <c>rg</c>.
    /// </summary>
    public JsonObject Resume(Cc30OpenSession open, string userId)
    {
        ArgumentNullException.ThrowIfNull(open);
        var session = SantaGame.Read(open.State);
        var bet = BetOf(open.BetLevel, open.ExtraLevel, open.SessionId);
        var free = session.Phase == SantaPhase.Free;
        var game = session.Free;
        var frame = Head(open.PublicId, open.Version, null, bet.Id, finished: false, userId);
        var tumbled = session.Tumbles > 0;
        frame["s"] = tumbled ? TumbleState : free ? FreeState : NormalState;
        frame["ss"] = tumbled ? (free ? FreeTumble : NormalTumble) : free ? FreeState : NormalState;
        frame["nMx"] = Names(session.PaidGrid ?? session.Grid);
        if (free && game is { Played: > 0 })
        {
            frame["fMx"] = Names(session.Grid);
        }

        if (session.Next == PlayCommand.Respin)
        {
            // As the step that left the grid read it: its Elves first, its wins when it holds none (SantaGame.TakenOf).
            IReadOnlyList<int> elves = [.. Enumerable.Range(0, SantaSymbols.Cells).Where(cell => session.Grid[cell].Symbol == SantaSymbols.Elf)];
            var lines = elves.Count == 0 ? SantaLines.Read(session.Grid) : [];
            Wins(frame, session.Grid, lines, elves, free, bet);
            if (lines.Count > 0)
            {
                frame["rLn"] = Lines(lines, bet);
            }

            frame["rRe"] = 1;
        }

        if (session.SpinCoins > 0)
        {
            frame[free ? "cfa" : "cna"] = bet.Pay(session.SpinCoins);
        }

        var elf = free ? game!.Elf : session.SpinElf;
        if (elf > 0)
        {
            frame[free ? "eMF" : "eMN"] = elf;
        }

        if (game is not null)
        {
            if (game.Played == 0)
            {
                frame["fg"] = game.Left;
            }
            else if (game.Left > 0)
            {
                frame["fRe"] = game.Left;
            }

            frame["fta"] = game.Total;
        }

        if (session.Removals > 0)
        {
            frame["rta"] = session.Removals;
        }

        if (open.Won > 0)
        {
            frame["wat"] = open.Won;
        }

        return frame;
    }

    // ---------------------------------------------------------------------------------------------------------------------------
    // The history's detail (docs/HOP-DONG-SLOT-CC30-CASCADE.md §3.15): SA:r004/SlotBetHistoryDetail9780.ts asks the summary, then each
    // step by its index with size=1, and draws it by its mode; SA:r004/SlotBetTableHistoryDetail9780.ts reads the short keys.
    // ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// "0:normal" the paid spin, "n:free" each free spin, "n:respin" each tumble (shown "Vòng n", counted again after each free spin:
    /// SlotBetHistoryDetail9780.ts:212-237), n the step's index; the sixth field the pool a step popped.
    /// </summary>
    public JsonArray HistoryScroll(Cc30SessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var scroll = new JsonArray();
        foreach (var played in session.Steps)
        {
            scroll.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"{played.Version - 1}:{ModeOf(played.Command)}:0:0:0:{(played.JackpotTier is null ? 0 : played.JackpotWon + played.Boost)}"));
        }

        return scroll;
    }

    /// <summary>
    /// The session as the summary shows it (SlotBetSummaryHistory.ts:62-78): its wins — the paid game's, the free game's, the pool's —,
    /// what was bet, and <c>metaData.eb</c>: above 1 the summary shows a bought free game's price (SlotBetrSummaryHistory9780.ts:33-38).
    /// </summary>
    public JsonObject HistorySummary(Cc30SessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var free = session.Steps.Select(step => InFree(SantaGame.ReadShown(step.Shown))).ToList();
        return new JsonObject
        {
            ["totalBetAmount"] = session.TotalBet,
            ["totalWinAmount"] = session.Won,
            ["totalNormalWinAmount"] = session.Steps.Where((_, at) => !free[at]).Sum(step => step.Won),
            ["totalFreeWinAmount"] = session.Steps.Where((_, at) => free[at]).Sum(step => step.Won),
            ["totalJpWinAmount"] = session.Steps.Sum(step => step.JackpotWon + step.Boost),
            ["totalBonusWinAmount"] = 0,
            ["totalTopUpWinAmount"] = 0,
            ["metaData"] = MetaData(session),
        };
    }

    /// <summary>
    /// A step as the history draws it (SlotBetHistoryDetail9780.ts:289-315, SlotBetTableHistoryDetail9780.ts:50-195): its mode, its grid
    /// on five reels of four, its way wins, its win and the pool it popped; <c>result.subState</c> (with a 1: the paid game), and the
    /// frame's own short keys under <c>result.metaDataDetail</c> — <c>ss</c> first of all, which the detail reads unchecked.
    /// </summary>
    public JsonObject? HistoryStep(Cc30SessionRecord session, int index, string userId)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (index < 0 || index >= session.Steps.Count)
        {
            return null;
        }

        var played = session.Steps[index];
        var shown = SantaGame.ReadShown(played.Shown);
        var bet = BetOf(played.BetLevel, played.ExtraLevel, played.SessionId);
        var frame = Step(played, userId);
        var detail = new JsonObject();
        foreach (var key in DetailKeys.Where(key => frame[key] is not null))
        {
            detail[key] = frame[key]!.DeepClone();
        }

        var result = new JsonObject
        {
            ["subState"] = frame["ss"]!.GetValue<int>(),
            ["metaData"] = MetaData(session),
            ["metaDataDetail"] = detail,
        };
        var item = new JsonObject
        {
            ["mode"] = ModeOf(played.Command),
            ["totalBetAmount"] = session.TotalBet,
            ["matrixResult"] = Names(shown.Grid),
            ["matrixFormat"] = new JsonArray(4, 4, 4, 4, 4),
            ["paylines"] = Lines(shown.Lines, bet),
            ["winAmount"] = played.Won,
            ["result"] = result,
        };
        if (played.JackpotTier is { } tier)
        {
            // lastJPLine: the detail lights the JP cell when it is there (SlotBetTableHistoryDetail9780.ts:67, 89).
            result["lastJPLine"] = frame["jp"]![0]!.GetValue<string>();
            item["latestWinJackpotInfo"] = new JsonArray(new JsonObject
            {
                ["jackpotId"] = Cc30SlotFrame.PoolKey(ServiceId, played.BetLevel, tier),
                ["jackpotAmount"] = played.JackpotWon + played.Boost,
            });
        }

        return item;
    }

    /// <summary>
    /// A session's row of the history list (SA:r004/SlotBetCellHistory9780.ts:30-36): with <c>metaData</c> the row's bet is
    /// <c>totalBetAmount / eb</c> — a bought free game's spin bet, not its price.
    /// </summary>
    public JsonObject? HistoryRowMetaData(Cc30SessionLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return new JsonObject { ["eb"] = line.ExtraLevel == SantaGame.Bought ? BuyTimes : 1 };
    }

    // A step of the free game: the session has one, and this step did not open it (the paid spin's last step does, with fg 8).
    private static bool InFree(SantaShown shown) => shown.After.Free is not null && shown.FreeSpinsWon == 0;

    private static string ModeOf(PlayCommand command) => command switch
    {
        PlayCommand.NormalSpin => "normal",
        PlayCommand.FreeSpin => "free",
        _ => "respin",
    };

    private static JsonObject MetaData(Cc30SessionRecord session) => new()
    {
        ["eb"] = session.Steps.Count > 0 && session.Steps[0].ExtraLevel == SantaGame.Bought ? BuyTimes : 1,
    };

    // A spin's total bet: 20 coins, a bought free game's spins included (its price is 100 of them).
    private static long SpinTotal(CoinBet bet) => bet.Pay(SantaGame.Ladder.ExtraCoins[0]);

    private static CoinBet BetOf(int betLevel, int extraLevel, long sessionId) =>
        SantaGame.Ladder.At(betLevel, extraLevel) ?? throw new InvalidOperationException($"Session {sessionId} is of no bet of Santa.");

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

    // The way wins and their cells, or with none the Elves the next step takes away (never both in a frame: SANW:227).
    private static void Wins(JsonObject frame, IReadOnlyList<SantaCell> grid, IReadOnlyList<SantaLine> lines, IReadOnlyList<int> elves, bool free, CoinBet bet)
    {
        if (lines.Count > 0)
        {
            frame["pl"] = Lines(lines, bet);
            var cells = string.Join(',', lines.SelectMany(line => line.Cells).Distinct().Order());
            frame["tw"] = cells;
            frame["ctw"] = cells;
        }
        else if (elves.Count > 0)
        {
            frame[free ? "eMPF" : "eMPN"] = Pairs(elves.Select(cell => (cell, (long)grid[cell].Value)));
        }
    }

    // The gifts Santa opened: money ones with their amounts (four decimals), multiplying reindeer with their multipliers, and what they paid.
    private static void Gifts(JsonObject frame, IReadOnlyList<SantaCell> grid, long giftCoins, bool free, CoinBet bet)
    {
        var cells = Enumerable.Range(0, SantaSymbols.Cells).ToList();
        var money = cells.Where(cell => grid[cell].Symbol is SantaSymbols.Coin or SantaSymbols.Reindeer).ToList();
        var times = cells.Where(cell => grid[cell].Symbol == SantaSymbols.Multiplier).ToList();
        if (money.Count > 0)
        {
            frame[free ? "iCF" : "iCN"] = string.Join(
                ',',
                money.Select(cell => string.Create(CultureInfo.InvariantCulture, $"{cell}:{bet.Pay(grid[cell].Value):0.0000}")));
        }

        if (times.Count > 0)
        {
            frame[free ? "mulF" : "mulN"] = Pairs(times.Select(cell => (cell, (long)grid[cell].Value)));
        }

        if (giftCoins > 0)
        {
            frame[free ? "iFA" : "iNA"] = bet.Pay(giftCoins);
        }
    }

    private static string Pairs(IEnumerable<(int Cell, long Value)> pairs) =>
        string.Join(',', pairs.Select(pair => string.Create(CultureInfo.InvariantCulture, $"{pair.Cell}:{pair.Value}")));

    private static JsonArray Names(IReadOnlyList<SantaCell> grid) => new([.. grid.Select(cell => (JsonNode)SantaSymbols.Name(cell.Symbol))]);

    private static JsonArray Lines(IReadOnlyList<SantaLine> lines, CoinBet bet) => new([.. lines.Select(line => (JsonNode)Line(line, bet))]);

    // "<symbol>;<amount, four decimals>;<reels>;<ways>;<coins a way>;<multiplier>" (the recording's "2;10000.0000;3;1;20;1.0"); the client
    // splits the fifth field, so five at the least (DSC:75).
    private static string Line(SantaLine line, CoinBet bet) => string.Create(
        CultureInfo.InvariantCulture,
        $"{SantaSymbols.Name(line.Symbol)};{bet.Pay(line.Coins):0.0000};{line.Reels};{line.Ways};{line.Pay};1.0");
}
