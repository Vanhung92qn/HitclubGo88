using System.Globalization;
using System.Text.Json.Serialization;
using Games.Slots;
using Games.Slots.Aztec;
using Games.Slots.Cc30;
using Platform.Infrastructure.Games.Slots.Cc30;

namespace Platform.GameHost.Games.Slots.Aztec;

/// <summary>
/// Kho Báu Aztec's spin frame: the one shape the client reads a spin, a cascade step, a free spin, the state it opens on and
/// every step of its history from (docs/cong/go88/HOP-DONG-AZTEC.md §4). Built from the step as the session store kept it
/// (<see cref="Cc30SlotPlayed.Shown"/>) and nothing else, so a frame read back out of the history is the frame the client was
/// given when it played.
/// <para>
/// Every name below is the client's, copied character for character from T778/C6_AZTEC_FullApiAdapter.ts
/// (<c>fromAbbrev</c>, <c>gridFromRlTrl</c>, <c>getWins</c>, <c>buildTransformTargetByCurrentId</c>) — the line each comes
/// from is on the property. A name that drifts here reaches the player as a board of tens and an empty win.
/// </para>
/// </summary>
internal static class AztecFrames
{
    /// <summary>The frame of one step. <paramref name="balance"/> is the wallet right after it, or null when it is not known.</summary>
    public static C6AztecFrame Of(long playerId, Cc30SlotPlayed played, long? balance, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(played);
        var shown = AztecGame.ReadShown(played.Shown);
        var bet = AztecGame.Ladder.At(played.BetLevel, played.ExtraLevel)
            ?? throw new InvalidOperationException($"Session {played.SessionId} of Kho Báu Aztec was played at a bet the ladder has not got.");
        return new C6AztecFrame(
            at.ToUnixTimeMilliseconds(),
            SpinInfoOf(playerId, played.SessionId, played.Version, played.CommandId, shown, bet, balance));
    }

    /// <summary>
    /// The frame a player with no session of the game is opened on: a board that pays nothing, drawn and thrown away — no
    /// session, no money, nothing written. 🔴 The client cannot open without one (<c>toDomain</c> throws on a payload with
    /// no <c>reel_layout</c>, AD:7-11), so even a player who has never spun is given a whole frame.
    /// </summary>
    public static C6AztecFrame Idle(long playerId, long lastSessionId, CoinBet bet, long balance, IRandomSource random, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(random);
        var board = AztecFill.Losing(random, free: false);
        var opening = AztecIds.Open(playerId, lastSessionId);
        return new C6AztecFrame(
            at.ToUnixTimeMilliseconds(),
            new C6AztecSpinInfo(
                SpinId: opening,
                NextSpinId: opening,
                SpinType: AztecSpinTypes.NormalSpin,
                NextSpinType: AztecSpinTypes.NormalSpin,
                BetAmount: bet.TotalBet,
                CoinSize: bet.Coin,
                StepBet: checked(bet.Coin * AztecGame.CoinsASpin),
                GlobalMultiplier: AztecOdds.BaseMultiplier,
                NumberOfWays: AztecWays.Count(board),
                NumberOfWaysPerReel: AztecWays.PerReel(board),
                ReelLayout: board.Main,
                TopReelLayout: board.Top,
                ExtraBox: BoxesOf(board.Boxes),
                ExtraBoxBefore: null,
                RespinState: null,
                PositionsToBeReplaced: [],
                TopPositionsToBeReplaced: [],
                LineWins: new Dictionary<string, long>(StringComparer.Ordinal),
                SymbolWinWaysCount: new Dictionary<string, int>(StringComparer.Ordinal),
                WinningPositions: new Dictionary<string, IReadOnlyList<int>>(StringComparer.Ordinal),
                TopWinningPositions: new Dictionary<string, IReadOnlyList<int>>(StringComparer.Ordinal),
                TotalWin: 0,
                SingleStepAmountWon: 0,
                CurrentBalance: balance,
                FreeSpinState: null,
                GameModeLevel: 0,
                NextGameModeLevel: 0));
    }

    private static C6AztecSpinInfo SpinInfoOf(
        long playerId, long sessionId, int version, string spinId, AztecShown shown, CoinBet bet, long? balance)
    {
        var stage = shown.Stage;
        var after = shown.After;
        var lineWins = new Dictionary<string, long>(StringComparer.Ordinal);
        var ways = new Dictionary<string, int>(StringComparer.Ordinal);
        var positions = new Dictionary<string, IReadOnlyList<int>>(StringComparer.Ordinal);
        var topPositions = new Dictionary<string, IReadOnlyList<int>>(StringComparer.Ordinal);
        foreach (var win in stage.Wins)
        {
            // AD:154-156 walks the keys of line_wins and looks every other table up by the same key, so each of the four
            // carries every winning symbol — the two position lists empty rather than absent when the win lit none there.
            var key = win.Symbol.ToString(CultureInfo.InvariantCulture);
            lineWins[key] = bet.Pay(win.Coins);
            ways[key] = win.Ways;
            positions[key] = win.Cells;
            topPositions[key] = win.TopCells;
        }

        return new C6AztecSpinInfo(
            SpinId: spinId,
            NextSpinId: after.Phase == AztecPhase.Finished
                ? AztecIds.Open(playerId, sessionId)
                : AztecIds.Step(sessionId, version + 1),
            SpinType: stage.SpinType,
            NextSpinType: after.Phase switch
            {
                AztecPhase.Cascade => after.Free ? AztecSpinTypes.FreeCascade : AztecSpinTypes.NormalCascade,
                AztecPhase.FreeSpin => AztecSpinTypes.FreeSpin,
                _ => AztecSpinTypes.NormalSpin,
            },
            BetAmount: bet.TotalBet,
            CoinSize: bet.Coin,
            StepBet: checked(bet.Coin * AztecGame.CoinsASpin),
            GlobalMultiplier: stage.Multiplier,
            NumberOfWays: stage.Ways,
            NumberOfWaysPerReel: stage.WaysPerReel,
            ReelLayout: stage.Main,
            TopReelLayout: stage.Top,
            ExtraBox: BoxesOf(stage.Boxes),
            ExtraBoxBefore: stage.BoxesBefore.Count == 0 ? null : BoxesOf(stage.BoxesBefore),
            RespinState: stage.Transforms.Count == 0
                ? null
                : new C6AztecRespinState(stage.Transforms.ToDictionary(
                    // The key is any cell inside the box; the client reads it only to find the box that covers it
                    // (AD:400-404), and a box's first cell is the one it is keyed by in extra_box.
                    one => one.Position.ToString(CultureInfo.InvariantCulture),
                    one => new C6AztecTransition(one.OldSymbol, one.NewSymbol),
                    StringComparer.Ordinal)),
            PositionsToBeReplaced: stage.Replaced,
            TopPositionsToBeReplaced: stage.TopReplaced,
            LineWins: lineWins,
            SymbolWinWaysCount: ways,
            WinningPositions: positions,
            TopWinningPositions: topPositions,
            TotalWin: bet.Pay(after.SpinWonCoins),
            SingleStepAmountWon: bet.Pay(stage.WonCoins),
            CurrentBalance: balance,
            FreeSpinState: after.FreeTotal == 0
                ? null
                : new C6AztecFreeState(
                    // 🔴 The free spins LEFT after this step, not the ones played: the history reads "spin
                    // total_spins - current_spin of total_spins" (T786/C6_AZTEC_PopupHistoryDetail.ts:222), and the popup
                    // that opens the round reads the same field as "you have won this many" (GM:329, :547) — which is what
                    // the step that opened it leaves behind.
                    CurrentSpin: after.FreeLeft,
                    AccumulatedWin: bet.Pay(after.FreeWonCoins),
                    AdditionalSpins: stage.Awarded,
                    ExtraSpinsFromScatter: stage.ExtraFromScatter,
                    TotalSpins: after.FreeTotal),
            GameModeLevel: 0,
            NextGameModeLevel: 0);
    }

    /// <summary>The tall symbols, keyed by their first cell — which is what the client looks them up by (AD:252-254).</summary>
    private static Dictionary<string, C6AztecBox> BoxesOf(IReadOnlyList<AztecBox> boxes) => boxes.ToDictionary(
        box => box.FirstPosition.ToString(CultureInfo.InvariantCulture),
        box => new C6AztecBox(box.BoxType, box.FirstPosition, box.LastPosition, box.BoxType),
        StringComparer.Ordinal);
}

/// <summary>
/// The spin ids. 🔴 They are worked out, never drawn: the client sends back the <c>next_spin_id</c> of the step before, and
/// sends the SAME one on every retry of a lost call (AC:311, :430), so the id a step hands out has to be the same every time
/// that step is built — out of the history as much as when it was played.
/// </summary>
internal static class AztecIds
{
    /// <summary>The id the step after version <paramref name="version"/> of a session must be asked with.</summary>
    public static string Step(long sessionId, int version) =>
        string.Create(CultureInfo.InvariantCulture, $"s{sessionId}v{version}");

    /// <summary>
    /// The id the player's NEXT paid spin must be asked with, named after the session before it (0 for a player with none):
    /// a player whose session has finished has exactly one id that opens another, so a retry of the spin that opens it
    /// carries the same one and is answered from its step rather than played twice.
    /// </summary>
    public static string Open(long playerId, long lastSessionId) =>
        string.Create(CultureInfo.InvariantCulture, $"p{playerId}o{lastSessionId}");
}

// ---------------------------------------------------------------------------------------------------------------------
// The frame's shapes. Every name is the client's (AD), and the line it is read on is on each.
// ---------------------------------------------------------------------------------------------------------------------

/// <summary>AD:44-46: the whole answer of a spin, and of <c>game.last_state</c>, and of each entry of a ticket's <c>spins</c>.</summary>
internal sealed record C6AztecFrame(
    [property: JsonPropertyName("created_at")] long CreatedAt,
    [property: JsonPropertyName("spin_info")] C6AztecSpinInfo SpinInfo);

/// <summary>AD:47-110.</summary>
internal sealed record C6AztecSpinInfo(
    [property: JsonPropertyName("spin_id")] string SpinId,
    [property: JsonPropertyName("next_spin_id")] string NextSpinId,
    [property: JsonPropertyName("spin_type")] short SpinType,
    [property: JsonPropertyName("next_spin_type")] short NextSpinType,
    [property: JsonPropertyName("bet_amount")] long BetAmount,
    [property: JsonPropertyName("coin_size")] long CoinSize,
    [property: JsonPropertyName("step_bet")] long StepBet,
    [property: JsonPropertyName("global_multiplier")] int GlobalMultiplier,
    [property: JsonPropertyName("number_of_ways")] int NumberOfWays,
    [property: JsonPropertyName("number_of_ways_per_reel")] IReadOnlyList<int> NumberOfWaysPerReel,
    [property: JsonPropertyName("reel_layout")] IReadOnlyList<short> ReelLayout,
    [property: JsonPropertyName("top_reel_layout")] IReadOnlyList<short> TopReelLayout,
    [property: JsonPropertyName("extra_box")] IReadOnlyDictionary<string, C6AztecBox> ExtraBox,
    [property: JsonPropertyName("extra_box_before")] IReadOnlyDictionary<string, C6AztecBox>? ExtraBoxBefore,
    [property: JsonPropertyName("respin_state")] C6AztecRespinState? RespinState,
    [property: JsonPropertyName("positions_to_be_replaced")] IReadOnlyList<int> PositionsToBeReplaced,
    [property: JsonPropertyName("top_positions_to_be_replaced")] IReadOnlyList<int> TopPositionsToBeReplaced,
    [property: JsonPropertyName("line_wins")] IReadOnlyDictionary<string, long> LineWins,
    [property: JsonPropertyName("symbol_win_ways_count")] IReadOnlyDictionary<string, int> SymbolWinWaysCount,
    [property: JsonPropertyName("winning_positions")] IReadOnlyDictionary<string, IReadOnlyList<int>> WinningPositions,
    [property: JsonPropertyName("top_winning_positions")] IReadOnlyDictionary<string, IReadOnlyList<int>> TopWinningPositions,
    [property: JsonPropertyName("total_win")] long TotalWin,
    [property: JsonPropertyName("single_step_amount_won")] long SingleStepAmountWon,
    [property: JsonPropertyName("current_balance")] long? CurrentBalance,
    [property: JsonPropertyName("free_spin_state")] C6AztecFreeState? FreeSpinState,
    [property: JsonPropertyName("game_mode_level")] int GameModeLevel,
    [property: JsonPropertyName("next_game_mode_level")] int NextGameModeLevel);

/// <summary>AD:245-250: a tall symbol. <c>level_state</c> is read into the block and never looked at; it is its type again.</summary>
internal sealed record C6AztecBox(
    [property: JsonPropertyName("box_type")] short BoxType,
    [property: JsonPropertyName("first_position")] int FirstPosition,
    [property: JsonPropertyName("last_position")] int LastPosition,
    [property: JsonPropertyName("level_state")] short LevelState);

/// <summary>AD:395: what each box turned into between the board before and this one.</summary>
internal sealed record C6AztecRespinState(
    [property: JsonPropertyName("symbol_state_transition")] IReadOnlyDictionary<string, C6AztecTransition> SymbolStateTransition);

/// <summary>AD:424-425: <c>new_symbol</c> 0 means the box kept the symbol it had.</summary>
internal sealed record C6AztecTransition(
    [property: JsonPropertyName("old_symbol")] short OldSymbol,
    [property: JsonPropertyName("new_symbol")] short NewSymbol);

/// <summary>AD:98-104.</summary>
internal sealed record C6AztecFreeState(
    [property: JsonPropertyName("current_spin")] int CurrentSpin,
    [property: JsonPropertyName("accumulated_win")] long AccumulatedWin,
    [property: JsonPropertyName("additional_spins")] int AdditionalSpins,
    [property: JsonPropertyName("extra_spins_from_scatter")] int ExtraSpinsFromScatter,
    [property: JsonPropertyName("total_spins")] int TotalSpins);
