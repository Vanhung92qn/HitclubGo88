using System.Globalization;
using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Games.Slots.TuThanThu;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Games.Slots.TuThanThu;

/// <summary>
/// Tứ Thần Thú's frames, key for key as the recorded server sent them (TutorialData9948.json; docs/HOP-DONG-SLOT-CC30-CASCADE.md §2.6–§2.12):
/// the grid (<c>mx</c>) and, once Chu Tước acts, the grid before it turned the gems (<c>mx0</c>); the clusters (<c>pl</c>, amounts with two
/// decimals); the bar (<c>wst</c>) and the guardians it freed (<c>wf</c>); the guardian a step ran or Chu Tước at every step after it
/// (<c>fr</c>); the guardian the next step runs (<c>uf</c>, a number: SlotTableFeature9948.ts:79 compares it with ===); what is left to
/// play (<c>fRe</c>). The client reckons its big win itself (≥ 10 bets, SlotGameWriter9948.ts:232): no <c>wt</c>, <c>bwa</c>. Every frame
/// carries <c>uId</c>, which the client checks (gameStateSlot.ts:932); none the operator's promotion (<c>pro</c>). TT =
/// cc30-tuthanthu-9948/_restored_scripts/.
/// </summary>
internal sealed class TuThanThuFrames : ICc30SlotFrames
{
    public const string ServiceId = "9966";

    /// <summary>
    /// The bar's thresholds as the join's eData tells them (TT:r001/ProgressBarFeature9948.ts:264-277: "level;max" by commas, all five, or the
    /// client keeps 500 for the GRAND) and as the history's configFeature lists them (TT:r005/SlotBetTableHistoryDetail9948.ts:141-147).
    /// </summary>
    public static IReadOnlyList<string> Thresholds { get; } =
        [.. TuThanThuGame.Thresholds.Append(TuThanThuGame.JackpotAt).Select((value, at) => string.Create(CultureInfo.InvariantCulture, $"{at + 1};{value}"))];

    // StateGameMode: the paid spin's frame is 1, every later step's — a tumble or a guardian — the free game's 2 (TT:r004/DataStore9948.ts:44).
    private const int NormalState = 1;
    private const int FreeState = 2;

    /// <summary>
    /// The join's <c>exD</c>: <c>mb</c> the eight bets by their totals, keyed 1 to 8 (the buttons know no other key: Bet9948.ts:57-58) — no
    /// <c>eb</c>, the client keeps EXTRA_BETS {0: 1} — and <c>ed</c> the bar's thresholds alone: Director9948.ts:34 hands eData to the bar and
    /// drops it, so a <c>bw:</c> would reach nothing.
    /// </summary>
    public JsonObject Extend(Cc30SlotCarries carries) => new()
    {
        ["mb"] = Cc30SlotFrame.Ladder([.. TuThanThuGame.Ladder.All.Select(bet => bet.TotalBet)]),
        ["ed"] = string.Join(',', Thresholds),
    };

    public JsonObject Step(Cc30SlotPlayed played, string userId)
    {
        ArgumentNullException.ThrowIfNull(played);
        var shown = TuThanThuGame.ReadShown(played.Shown);
        var bet = BetOf(played.BetLevel, played.ExtraLevel, played.SessionId);
        var frame = Head(played.PublicId, played.Version, played.CommandId, played.BetId, played.Finished, userId);
        frame["s"] = played.Command == PlayCommand.NormalSpin ? NormalState : FreeState;
        Board(frame, shown.Grid, shown.Before, shown.Lines, bet);
        Bar(frame, shown.After, shown.Lines.Count > 0);
        if (shown.Next > 0)
        {
            frame["uf"] = shown.Next;
        }

        if (shown.Feature > 0)
        {
            frame["fr"] = FeatureOf(shown.Feature);
        }

        if (shown.Remaining > 0)
        {
            frame["fRe"] = shown.Remaining;
        }

        if (played.Won > 0)
        {
            frame["wa"] = played.Won;
        }

        if (shown.After.FreeWonCoins > 0)
        {
            frame["fa"] = bet.Pay(shown.After.FreeWonCoins);
        }

        if (played.SessionWon > 0)
        {
            frame["wat"] = played.SessionWon;
        }

        if (played.JackpotTier is { } tier)
        {
            // The pool as it paid; the client reads the first entry (FreeGameWriter9948.ts:35, 166) and only on a later step's frame.
            frame["jp"] = new JsonArray(string.Concat(Cc30SlotFrame.PoolKey(ServiceId, played.BetLevel, tier), ";", Cc30SlotFrame.Amount(played.JackpotWon + played.Boost)));
        }

        return frame;
    }

    /// <summary>
    /// An open session as the join resumes it (TT:r004/SlotGameWriter9948.ts:24-202): the frame of its last step as the session holds it —
    /// the grid, its clusters, the bar, the guardian waiting (<c>uf</c>), what is left (<c>fRe</c>) — and <c>rf</c>, the guardians that acted
    /// (Feature9948.ts:81-85). A <c>fr</c> of a guardian below Chu Tước other than <c>rf</c> would play its act again (SlotGameWriter9948.ts:91-111):
    /// the frame tells <c>fr</c> only once Chu Tước acts, which it plays at every step anyway.
    /// </summary>
    public JsonObject Resume(Cc30OpenSession open, string userId)
    {
        ArgumentNullException.ThrowIfNull(open);
        var session = TuThanThuGame.Read(open.State);
        var bet = BetOf(open.BetLevel, open.ExtraLevel, open.SessionId);
        var frame = Head(open.PublicId, open.Version, null, bet.Id, finished: false, userId);
        frame["s"] = open.Version == 1 ? NormalState : FreeState;
        var lines = TuThanThuClusters.Read([.. session.Grid]);
        Board(frame, session.Grid, null, lines, bet);
        Bar(frame, session, lines.Count > 0);
        var waiting = TuThanThuGame.FreedBy(session.Collected) - session.Ran;
        if (lines.Count == 0 && waiting > 0)
        {
            frame["uf"] = session.Ran + 1;
        }

        if (session.Ran >= 4)
        {
            frame["fr"] = FeatureOf(4);
        }

        frame["rf"] = session.Ran;
        frame["fRe"] = (lines.Count > 0 ? 1 : 0) + waiting;
        if (session.FreeWonCoins > 0)
        {
            frame["fa"] = bet.Pay(session.FreeWonCoins);
        }

        if (open.Won > 0)
        {
            frame["wat"] = open.Won;
        }

        return frame;
    }

    // ---------------------------------------------------------------------------------------------------------------------------
    // The history's detail (docs/HOP-DONG-SLOT-CC30-CASCADE.md §2.12): TT:r005/SlotBetHIstoryDetail9948.ts asks …Details four steps at a
    // time and never the summary; TT:r005/SlotBetTableHistoryDetail9948.ts draws each step.
    // ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>"0:normal" the paid spin, then "n:free" each later step, n from 1 without a gap (the detail asks its pages by these); the sixth field 1 on a pop.</summary>
    public JsonArray HistoryScroll(Cc30SessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var scroll = new JsonArray();
        foreach (var played in session.Steps)
        {
            scroll.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"{played.Version - 1}:{(played.Command == PlayCommand.NormalSpin ? "normal" : "free")}:0:0:0:{(played.JackpotTier is null ? 0 : 1)}"));
        }

        return scroll;
    }

    /// <summary>The client never asks the summary (SlotBetHIstoryDetail9948.ts: only when from &lt; 0, which no path sends); told as the family tells it.</summary>
    public JsonObject HistorySummary(Cc30SessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return new JsonObject
        {
            ["totalWinAmount"] = session.Won,
            ["totalNormalWinAmount"] = session.Steps.Where(step => step.Command == PlayCommand.NormalSpin).Sum(step => step.Won),
            ["totalFreeWinAmount"] = session.Steps.Where(step => step.Command != PlayCommand.NormalSpin).Sum(step => step.Won),
            ["totalJpWinAmount"] = session.Steps.Sum(step => step.JackpotWon + step.Boost),
        };
    }

    /// <summary>
    /// A step as the history draws it (SlotBetTableHistoryDetail9948.ts:83-257): its mode, its grid, its clusters as Java's List.toString wrote
    /// them — "[a, b]", which the client splits at the spaces — the guardians freed by then, the guardian about to act (<c>usingFeature</c>), the
    /// bar and its thresholds (<c>configFeature</c>, read unchecked), its win and the pop it paid.
    /// </summary>
    public JsonObject? HistoryStep(Cc30SessionRecord session, int index, string userId)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (index < 0 || index >= session.Steps.Count)
        {
            return null;
        }

        var played = session.Steps[index];
        var shown = TuThanThuGame.ReadShown(played.Shown);
        var bet = BetOf(played.BetLevel, played.ExtraLevel, played.SessionId);
        var item = new JsonObject
        {
            ["mode"] = played.Command == PlayCommand.NormalSpin ? "normal" : "free",
            ["totalBetAmount"] = session.TotalBet,
            ["matrixResult"] = Names(shown.Grid),
            ["matrixFormat"] = new JsonArray(5, 5, 5, 5, 5),
            ["paylines"] = string.Concat("[", string.Join(", ", shown.Lines.Select(line => Line(line, bet))), "]"),
            ["winAmount"] = played.Won,
            ["totalFreeWinAmount"] = session.Steps.Where(step => step.Command != PlayCommand.NormalSpin).Sum(step => step.Won),
            ["result"] = new JsonObject
            {
                ["numberWinFeatures"] = shown.Freed,
                ["usingFeature"] = shown.Next,
                ["configFeature"] = new JsonArray([.. Thresholds.Select(threshold => (JsonNode)threshold)]),
                ["totalWinSymbol"] = shown.After.Collected,
            },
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

    /// <summary>A guardian's act as <c>fr</c> tells it (TT:r004/DataStore9948.ts:68-93): its number, then the gems, cells or symbols it acts with.</summary>
    public static string FeatureOf(int guardian) => guardian switch
    {
        1 => "1;" + string.Join(", ", TuThanThuSymbols.Plain.Select(TuThanThuSymbols.Name)),
        2 => "2;" + string.Join(", ", TuThanThuGame.DragonCells),
        3 => "3;" + string.Join(", ", TuThanThuGame.TigerCells),
        4 => "4;" + string.Join(", ", TuThanThuSymbols.Special.Select(TuThanThuSymbols.Name)),
        _ => throw new ArgumentOutOfRangeException(nameof(guardian), guardian, "A guardian is 1 to 4."),
    };

    private static CoinBet BetOf(int betLevel, int extraLevel, long sessionId) =>
        TuThanThuGame.Ladder.At(betLevel, extraLevel) ?? throw new InvalidOperationException($"Session {sessionId} is of no bet of Tứ Thần Thú.");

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

    // The grid, the grid before Chu Tước turned it, and the clusters.
    private static void Board(JsonObject frame, IReadOnlyList<short> grid, IReadOnlyList<short>? before, IReadOnlyList<TuThanThuCluster> lines, CoinBet bet)
    {
        frame["mx"] = Names(grid);
        if (before is not null)
        {
            frame["mx0"] = Names(before);
        }

        if (lines.Count > 0)
        {
            frame["pl"] = new JsonArray([.. lines.Select(line => (JsonNode)Line(line, bet))]);
        }
    }

    // wst once the bar holds anything; wf with the clusters that filled it (the recording sends it on frames that pay, wst 10 and over).
    private static void Bar(JsonObject frame, TuThanThuSession session, bool pays)
    {
        if (session.Collected > 0)
        {
            frame["wst"] = session.Collected;
        }

        if (pays && TuThanThuGame.FreedBy(session.Collected) is > 0 and var freed)
        {
            frame["wf"] = freed;
        }
    }

    private static JsonArray Names(IReadOnlyList<short> grid) => new([.. grid.Select(cell => (JsonNode)TuThanThuSymbols.Name(cell))]);

    // "<symbol>;<cells>;<amount, two decimals>;<cells counted>" (TTDS:109-122; TD s0f0: "T;0,1,5,2,6,3,4;20000.00;7").
    private static string Line(TuThanThuCluster line, CoinBet bet) => string.Create(
        CultureInfo.InvariantCulture,
        $"{TuThanThuSymbols.Name(line.Symbol)};{string.Join(',', line.Cells)};{bet.Pay(line.Coins):0.00};{line.Size}");
}
