using System.Globalization;
using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.Momotaro;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Games.Slots.Momotaro;

/// <summary>
/// Momotaro's frames, key for key as the recorded server sent them (TutorialData9812VND.json; docs/HOP-DONG-SLOT-CC30-RESPIN.md §4.5): the
/// grid as the reels stop (<c>mx0</c>, only when the figures changed it) and as the lines read it (<c>mx</c>), the lines with their multiplier
/// in the amount and in the fifth field, the pheasants' multipliers (<c>mul</c>), each figure's deed (<c>aWMD</c>, <c>aMD</c>, <c>aPD</c>), the
/// level's bar in the paid game (<c>oP</c>, a string: "0" is truthy where 0 is not, MGW:178) and the Oni King in the free game (<c>oKMD</c>,
/// <c>oKH</c>, <c>dOKH</c>, <c>oKM</c>, <c>aOK</c>); a dog's respin asked by <c>rRe</c> 1 — the client then sends rg (SGD9:105-108) — and the big
/// win told on the frame that ends a spin, its respin in (<c>wt</c>, <c>bwa</c>: MOT frame 3 wins 27.6 bets and tells none, its respin tells
/// 113,800,000). Every frame carries <c>uId</c>, which the client checks (gameStateSlot.ts:932) and the tutorial's frames leave out.
/// MO = cc30-momotaro-9812/_restored_scripts/ (MGW r000/MainGameWriter9812.ts, FGW r000/FreeGameWriter9812.ts, FGD r000/FreeGameDirector9812.ts).
/// </summary>
internal sealed class MomotaroFrames : ICc30SlotFrames
{
    public const string ServiceId = "9812";

    /// <summary>The 25 fixed lines a history row tells: the client shows them in the row (Config9812.ts:187, PAY_LINE_ALLWAYS false).</summary>
    public int? BettingLines => MomotaroSymbols.LineCount;

    // CURRENT_GAME_STATE (MOCFG:53-59): s says a frame is the paid game's (1), the free game's (2) or a respin's (8); ss the paid game's (1), the
    // free game's (2), a respin of the paid game (81) or of a free spin (82) — the history tells them apart by it (GameModeHistory9812.ts:38-40).
    private const int NormalState = 1;
    private const int FreeState = 2;
    private const int RespinState = 8;
    private const int NormalRespinSubState = 81;
    private const int FreeRespinSubState = 82;

    /// <summary>
    /// The join's <c>exD</c>: <c>mb</c> the ten bets by their totals, keyed 1 to 9 and "a" (DIR:404-416) — no <c>eb</c>, the client keeps
    /// EXTRA_BETS {0: 1} (MOCFG:35-38) — and <c>ed</c> (eData, MODIR:35-56): the big wins' thresholds, every level's bar keyed by its bet key
    /// (BET9:93-101 keeps a key of ONI_STEPS only), the King's full hearts and the bar's top. The client finds each part by
    /// <c>includes</c>, unchecked: one missing throws in the join (§4.10.1 1), and <c>op</c> is the bar's ceiling, not where it stands (OP9:47-55).
    /// </summary>
    public JsonObject Extend(Cc30SlotCarries carries)
    {
        ArgumentNullException.ThrowIfNull(carries);
        var bars = MomotaroGame.BarsOf(carries);
        var levels = string.Join(';', MomotaroGame.Ladder.All.Select(bet => string.Create(CultureInfo.InvariantCulture, $"{BetLadder.KeyOf(bet.BetLevel)}:{bars[bet.BetLevel - 1]}")));
        return new JsonObject
        {
            ["mb"] = Cc30SlotFrame.Ladder([.. MomotaroGame.Ladder.All.Select(bet => bet.TotalBet)]),
            ["ed"] = string.Create(CultureInfo.InvariantCulture, $"{Cc30SlotFrame.BigWinThresholds}#gp:{levels}#okh:{MomotaroGame.Hearts}#op:{MomotaroGame.FullBar}"),
        };
    }

    public JsonObject Step(Cc30SlotPlayed played, string userId)
    {
        ArgumentNullException.ThrowIfNull(played);
        var shown = MomotaroGame.ReadShown(played.Shown);
        var bet = BetOf(played.BetLevel, played.ExtraLevel, played.SessionId);
        var after = shown.After;
        var frame = Head(played.PublicId, played.Version, played.CommandId, played.BetId, played.Finished, userId);
        (frame["s"], frame["ss"]) = (played.Command, shown.OfFreeGame) switch
        {
            (PlayCommand.Respin, false) => (RespinState, NormalRespinSubState),
            (PlayCommand.Respin, true) => (RespinState, FreeRespinSubState),
            (_, false) => (NormalState, NormalState),
            _ => (FreeState, FreeState),
        };
        Grid(frame, shown, bet);
        Deeds(frame, shown.Deeds, played.SessionId);
        if (!shown.OfFreeGame)
        {
            // The bar after the step (MOT v 1 "10"); iOP is read for its truth alone (SGW9:45-60): the paid game's Oni slain.
            if (shown.Deeds.Slain > 0)
            {
                frame["iOP"] = shown.Deeds.Slain;
            }

            frame["oP"] = after.Progress.ToString(CultureInfo.InvariantCulture);
        }
        else
        {
            var game = after.Free ?? throw new InvalidOperationException($"Step {played.Version} of session {played.SessionId} is of no free game.");
            if (shown.KingBefore is { } from)
            {
                // The King's jump, rows then reels ("0;0" on the first free spin, where it starts: MOT v 2); none on a respin, where it stays.
                frame["oKMD"] = string.Create(CultureInfo.InvariantCulture, $"{game.King.Row - from.Row};{game.King.Reel - from.Reel}");
            }

            frame["oKH"] = game.Hearts.ToString(CultureInfo.InvariantCulture);
            if (shown.Deeds.Damage > 0)
            {
                frame["dOKH"] = shown.Deeds.Damage;
            }

            frame["oKM"] = shown.KingMultiplier;
            if (shown.Deeds.Attacks.Count > 0)
            {
                frame["aOK"] = string.Join(';', shown.Deeds.Attacks.Select(attack => string.Create(CultureInfo.InvariantCulture, $"{attack.Code}:{attack.Damage}")));
            }
        }

        if (shown.FreeSpinsWon > 0)
        {
            frame["fg"] = shown.FreeSpinsWon;
        }

        if (after.Free is { } free && (shown.OfFreeGame || shown.FreeSpinsWon > 0))
        {
            // fRe: the free spins left (none at the last: the client ends the free game, FGW:187-225); fta: all the game was given.
            if (free.Left > 0)
            {
                frame["fRe"] = free.Left;
            }

            frame["fta"] = free.Total;
        }

        if (after.Phase == MomotaroPhase.Respin)
        {
            frame["rRe"] = 1;
        }

        if (after.Respins > 0)
        {
            frame["rta"] = after.Respins;
        }

        Money(frame, played, shown, bet);
        if (played.JackpotTier is { } tier)
        {
            // The pool as it paid (MOT v 9: jpAmt, jp ["9812_9_GRAND;4.00005E8"]; the client reads the last entry's amount by Number(), FGW:235-243).
            frame["jpAmt"] = played.JackpotWon + played.Boost;
            frame["jp"] = new JsonArray(string.Concat(Cc30SlotFrame.PoolKey(ServiceId, played.BetLevel, tier), ";", Cc30SlotFrame.Amount(played.JackpotWon + played.Boost)));
        }

        return frame;
    }

    /// <summary>
    /// An open session as the join resumes it (MGW:23-116; FGW:24-80; FGD:30-58): the paid game's grid (<c>nMx</c>) and the level's bar
    /// (<c>oP</c>: read unchecked, MGW:68), then a respin (<c>rRe</c>: the client sends rg) or the free game (<c>fta</c> above 0) — on the last
    /// free spin's grid (<c>fMx</c>, where the client finds the King: MODS:109-124) once one was played, with its hearts, the spins left, and the
    /// blows of the spin whose dog's respin waits (<c>dOKH</c>, whose mark the client counts again: FGD:51-55). Never <c>mx</c>: the King would be
    /// sought on it first.
    /// </summary>
    public JsonObject Resume(Cc30OpenSession open, string userId)
    {
        ArgumentNullException.ThrowIfNull(open);
        var session = MomotaroGame.Read(open.State);
        var bet = BetOf(open.BetLevel, open.ExtraLevel, open.SessionId);
        var frame = Head(open.PublicId, open.Version, null, bet.Id, finished: false, userId);
        frame["s"] = session.Phase == MomotaroPhase.FreeGame ? FreeState : RespinState;
        frame["nMx"] = Names(session.NormalMatrix);
        frame["oP"] = session.Progress.ToString(CultureInfo.InvariantCulture);
        if (session.Free is { } free)
        {
            if (free.Played > 0)
            {
                frame["fMx"] = Names(session.Matrix);
            }

            if (free.Left > 0)
            {
                frame["fRe"] = free.Left;
            }

            frame["fta"] = free.Total;
            frame["oKH"] = free.Hearts.ToString(CultureInfo.InvariantCulture);
            if (session.Phase == MomotaroPhase.Respin && free.Struck > 0)
            {
                frame["dOKH"] = free.Struck;
            }
        }

        if (session.Phase == MomotaroPhase.Respin)
        {
            frame["rRe"] = 1;
        }

        if (session.Respins > 0)
        {
            frame["rta"] = session.Respins;
        }

        if (open.Won > 0)
        {
            frame["wat"] = open.Won;
        }

        return frame;
    }

    // ---------------------------------------------------------------------------------------------------------------------------
    // The history's detail (docs/HOP-DONG-SLOT-CC30-RESPIN.md §4.9.3): MO:r003/SlotBetHistoryDetail9812.ts, SlotBetSummaryHistory9812.ts,
    // SlotBetTableHistoryDetail9812.ts and GameModeHistory9812.ts read it — every step as the frame it was played with showed it.
    // ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// SlotBetHistoryDetail9812.ts:225-256: "normal" the paid spin, "respin" each respin ("Respin" n, counted again in each run), "free" each
    /// free spin; the index the step's version less one, the sixth field 1 on a step that popped.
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

    /// <summary>
    /// SlotBetSummaryHistory9812.ts:24-26: the whole win, the paid game's with its respin (<c>metaData.cna</c>), the free game's with its respins
    /// (<c>metaData.tfa</c>), the jackpot's, and each pop (<c>metaData.jpInfo</c>, SlotBetHistoryDetail9812.ts:138).
    /// </summary>
    public JsonObject HistorySummary(Cc30SessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var pops = new JsonArray();
        foreach (var played in session.Steps.Where(step => step.JackpotTier is not null))
        {
            pops.Add(new JsonObject { ["id"] = Cc30SlotFrame.PoolKey(ServiceId, played.BetLevel, played.JackpotTier!.Value), ["amt"] = played.JackpotWon + played.Boost });
        }

        var free = session.Steps.Where(step => MomotaroGame.ReadShown(step.Shown).OfFreeGame).Sum(step => step.Won);
        return new JsonObject
        {
            ["totalWinAmount"] = session.Won,
            ["totalJpWinAmount"] = session.Steps.Sum(step => step.JackpotWon + step.Boost),
            ["metaData"] = new JsonObject
            {
                ["cna"] = session.Steps.Sum(step => step.Won) - free,
                ["tfa"] = free,
                ["jpInfo"] = pops,
            },
        };
    }

    /// <summary>
    /// SlotBetTableHistoryDetail9812.ts:92-267: the step's mode, its grid, its lines, and what the step was (<c>result.metaDataDetail</c>, read
    /// unchecked on every step: its <c>ss</c> — 81, 82 open a respin's tab, GameModeHistory9812.ts:38-40 — the bar <c>oP</c> of a paid step, or
    /// the King's <c>oKH</c> and <c>oKM</c> of a free one, the pheasant's <c>aPD</c>), its win as a number (added to the pool's, :143-146) and the
    /// pop it paid.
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
        var detail = new JsonObject { ["ss"] = frame["ss"]!.DeepClone() };
        foreach (var key in new[] { "oP", "oKH", "oKM", "aPD", "fg", "jp" })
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
            // MOCFG:124-125 NORMAL_TABLE_FORMAT, FREE_TABLE_FORMAT: six columns of four.
            ["matrixFormat"] = new JsonArray([.. Enumerable.Range(0, MomotaroSymbols.Columns).Select(_ => (JsonNode)MomotaroSymbols.Rows)]),
            ["result"] = new JsonObject { ["metaDataDetail"] = detail },
            ["betDenom"] = bet.Coin,
            ["winAmount"] = played.Won,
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
        MomotaroGame.Ladder.At(betLevel, extraLevel) ?? throw new InvalidOperationException($"Session {sessionId} is of no bet of Momotaro.");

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

    // The grid as the reels stopped when the figures changed it, as the lines read it, the lines, and the pheasants' multipliers by cell.
    private static void Grid(JsonObject frame, MomotaroShown shown, CoinBet bet)
    {
        var deeds = shown.Deeds;
        if (!deeds.Drawn.SequenceEqual(deeds.Grid))
        {
            frame["mx0"] = Names(deeds.Drawn);
        }

        frame["mx"] = Names(deeds.Grid);
        if (MomotaroSymbols.LinesOf(deeds.Grid, deeds.Multipliers, shown.KingMultiplier) is { Count: > 0 } lines)
        {
            // "<line>;<count>;<amount, four decimals, its multiplier in>;<symbol>;<multiplier>" (MODS:37-50; MOT v 1 "17;4;4000000.0000;3;5");
            // a run of Wilds alone is told by its first cell (MOT v 8 "1;6;60000000.0000;K3;15").
            frame["pl"] = new JsonArray([.. lines.Select(line => (JsonNode)string.Create(
                CultureInfo.InvariantCulture,
                $"{line.Line};{line.Count};{bet.Pay(line.Value):0.0000};{SymbolOf(line, deeds.Grid)};{MomotaroSymbols.MultiplierOf(line, deeds.Grid, deeds.Multipliers, shown.KingMultiplier)}"))]);
        }

        if (deeds.Multipliers.Count > 0)
        {
            frame["mul"] = new JsonArray([.. deeds.Multipliers.OrderBy(entry => entry.Key).Select(entry => (JsonNode)string.Create(CultureInfo.InvariantCulture, $"{entry.Key}:{entry.Value}"))]);
        }
    }

    // What each figure did, in the client's order of play (SGW9:22-63). A grid holds one of each figure at most: the client follows one monkey
    // and one pheasant (CharacterControl9812.ts: monkeyPosition, birdPosition).
    private static void Deeds(JsonObject frame, MomotaroDeeds deeds, long sessionId)
    {
        if (deeds.Slashed.Count > 0)
        {
            frame["aWMD"] = string.Concat(MomotaroSymbols.Code(MomotaroSymbol.OniSlain), ":", string.Join(';', deeds.Slashed));
        }

        if (deeds.Monkeys.Count > 0)
        {
            frame["aMD"] = One(deeds.Monkeys, sessionId).ToString();
        }

        if (deeds.Pheasants.Count > 0)
        {
            frame["aPD"] = One(deeds.Pheasants, sessionId).ToString();
        }
    }

    /// <summary>
    /// The money: <c>wa</c> the step's lines, <c>wat</c> the session's with its pop. The paid game tells its paid spin's (<c>na</c>), its respin's
    /// (<c>ra</c>) and both (<c>cna</c>); the free game its free spins' without their respins (<c>fa</c>, on a free spin), a respin's (<c>ra</c>),
    /// the spin in play with its respin (<c>cfa</c>) and all (<c>tfa</c>) — none of which the client reads. The big win is reckoned on the spin
    /// with its respin, and told once no respin of it waits.
    /// </summary>
    private static void Money(JsonObject frame, Cc30SlotPlayed played, MomotaroShown shown, CoinBet bet)
    {
        if (played.Won > 0)
        {
            frame["wa"] = played.Won;
            if (played.Command == PlayCommand.Respin)
            {
                frame["ra"] = played.Won;
            }
            else if (!shown.OfFreeGame)
            {
                frame["na"] = played.Won;
            }
        }

        if (played.SessionWon > 0)
        {
            frame["wat"] = played.SessionWon;
        }

        long spin;
        if (!shown.OfFreeGame)
        {
            spin = bet.Pay(shown.After.NormalCoins);
            if (spin > 0)
            {
                frame["cna"] = spin;
            }
        }
        else
        {
            var free = shown.After.Free!;
            if (played.Command == PlayCommand.FreeSpin && free.WonCoins > 0)
            {
                // The free spins' wins so far, not this spin's (MOT v 6: 34,800,000); a respin's frame tells none (MOT v 5).
                frame["fa"] = bet.Pay(free.WonCoins);
            }

            spin = bet.Pay(free.SpinCoins);
            if (spin > 0)
            {
                frame["cfa"] = spin;
            }

            if (free.TotalCoins > 0)
            {
                frame["tfa"] = bet.Pay(free.TotalCoins);
            }
        }

        if (shown.After.Phase != MomotaroPhase.Respin && Cc30SlotFrame.WinType(spin, bet.TotalBet) is { } type)
        {
            frame["wt"] = type;
            frame["bwa"] = spin;
        }
    }

    private static T One<T>(IReadOnlyList<T> deeds, long sessionId) =>
        deeds.Count == 1 ? deeds[0] : throw new InvalidOperationException($"Session {sessionId} shows {deeds.Count} of one figure on a grid: the client follows one.");

    private static string SymbolOf(LinePay line, IReadOnlyList<MomotaroSymbol> grid) =>
        MomotaroSymbols.Code(line.Symbol == (int)MomotaroSymbol.Hero ? grid[line.Cells[0]] : (MomotaroSymbol)line.Symbol);

    private static JsonArray Names(IReadOnlyList<MomotaroSymbol> grid) => new([.. grid.Select(symbol => (JsonNode)MomotaroSymbols.Code(symbol))]);
}
