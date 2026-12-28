using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.Aztec;
using Games.Slots.Cc30;
using Platform.GameHost.Games.C6;
using Platform.GameHost.Games.Slots.Aztec;
using Platform.Infrastructure.Games.Slots.Cc30;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Kho Báu Aztec's spin frame against the client that reads it. There is no recording to replay — the vendor ships none in
/// the bundle, only the scene, the art and the rule pages — so what is pinned here is every name and every number
/// T778/C6_AZTEC_FullApiAdapter.ts takes out of a frame, read off that file (AD below) line by line. A name that drifts
/// reaches the player as a board of tens and an empty win; a number that drifts reaches them as symbols that jump and
/// "[C6_AZTEC] Skip …" in the console.
/// </summary>
public sealed class AztecFramesTests
{
    private const long PlayerId = 167;
    private const long Balance = 9_000_000;

    private static readonly DateTimeOffset At = new(2026, 12, 29, 15, 10, 0, TimeSpan.FromHours(7));

    /// <summary>
    /// Every key AD:47-110 (<c>fromAbbrev</c>) reads off <c>spin_info</c>, and nothing else. Three the vendor's own server
    /// sends are deliberately NOT among them: <c>original_reel_layout</c> and <c>original_top_reel_layout</c>, which
    /// <c>gridFromRlTrl</c> (AD:218-236) PREFERS over the layout we send and would draw the board the step began on, and
    /// <c>positions_to_be_replaced_partial</c>, which only a server that bursts half a box needs.
    /// </summary>
    private static readonly HashSet<string> SpinInfoKeys = new(StringComparer.Ordinal)
    {
        "spin_id", "next_spin_id", "spin_type", "next_spin_type", "bet_amount", "coin_size", "step_bet",
        "global_multiplier", "number_of_ways", "number_of_ways_per_reel", "reel_layout", "top_reel_layout",
        "extra_box", "extra_box_before", "respin_state", "positions_to_be_replaced", "top_positions_to_be_replaced",
        "line_wins", "symbol_win_ways_count", "winning_positions", "top_winning_positions", "total_win",
        "single_step_amount_won", "current_balance", "free_spin_state", "game_mode_level", "next_game_mode_level",
    };

    /// <summary>The keys of <c>spin_info</c> a step always carries: the client reads each without asking whether it is there.</summary>
    private static readonly HashSet<string> AlwaysSent = new(StringComparer.Ordinal)
    {
        "spin_id", "next_spin_id", "spin_type", "next_spin_type", "bet_amount", "coin_size", "step_bet",
        "global_multiplier", "number_of_ways", "number_of_ways_per_reel", "reel_layout", "top_reel_layout",
        "extra_box", "positions_to_be_replaced", "top_positions_to_be_replaced", "line_wins", "symbol_win_ways_count",
        "winning_positions", "top_winning_positions", "total_win", "single_step_amount_won", "current_balance",
        "game_mode_level", "next_game_mode_level",
    };

    /// <summary>
    /// Every key a frame of ours writes is a key the client's adapter reads, and every key it always needs is one every step
    /// of ours carries. Bought rounds and plain spins together, so between them they cascade, open free rounds, turn boxes
    /// and burst them — a run of plain spins alone opens a round once in 143 and would leave the round's own keys unread.
    /// </summary>
    [Fact]
    public void A_frame_carries_exactly_the_keys_the_clients_adapter_reads()
    {
        var ours = new HashSet<string>(StringComparer.Ordinal);
        var steps = 0;
        foreach (var (_, frame) in Session(60, AztecGame.BuyExtraLevel).Concat(Session(200)))
        {
            var info = frame["spin_info"]!.AsObject();
            Assert.Equal(["created_at", "spin_info"], frame.AsObject().Select(pair => pair.Key).Order());
            foreach (var (key, _) in info)
            {
                Assert.Contains(key, SpinInfoKeys);
                ours.Add(key);
            }

            Assert.All(AlwaysSent, key => Assert.True(info.ContainsKey(key), $"a step carried no {key}"));
            steps++;
        }

        Assert.True(steps > 1_000, $"only {steps} steps were built: the keys were read off too little");
        Assert.Equal(SpinInfoKeys.Order(), ours.Order());   // and every key the adapter reads is one some step sends
    }

    /// <summary>
    /// The board: thirty main cells as the wire numbers them and four of the top row, exactly the board the step stood on,
    /// and the ways beside them (AD:218-236 reads <c>reel_layout</c> in slices of five, cell 0 of a slice the bottom).
    /// </summary>
    [Fact]
    public void The_board_a_step_sends_is_the_board_it_stood_on()
    {
        foreach (var (played, frame) in Session(50))
        {
            var stage = AztecGame.ReadShown(played.Shown).Stage;
            var info = frame["spin_info"]!.AsObject();
            Assert.Equal(stage.Main, Shorts(info["reel_layout"]!));
            Assert.Equal(stage.Top, Shorts(info["top_reel_layout"]!));
            Assert.Equal(AztecBoard.Reels * AztecBoard.Rows, info["reel_layout"]!.AsArray().Count);
            Assert.Equal(AztecBoard.TopCells, info["top_reel_layout"]!.AsArray().Count);
            Assert.Equal(stage.Ways, (int)info["number_of_ways"]!);
            Assert.Equal(stage.WaysPerReel, [.. info["number_of_ways_per_reel"]!.AsArray().Select(one => (int)one!)]);
            Assert.Equal(stage.Multiplier, (int)info["global_multiplier"]!);
        }
    }

    /// <summary>
    /// A tall box is keyed by its lowest cell, which is what the client looks it up by (AD:252-254), and says the same cell
    /// again in <c>first_position</c> with its highest in <c>last_position</c>.
    /// </summary>
    [Fact]
    public void The_boxes_are_keyed_by_the_cell_the_client_looks_them_up_by()
    {
        var boxes = 0;
        foreach (var (played, frame) in Session(60, AztecGame.BuyExtraLevel))
        {
            var stage = AztecGame.ReadShown(played.Shown).Stage;
            var sent = frame["spin_info"]!["extra_box"]!.AsObject();
            Assert.Equal(stage.Boxes.Count, sent.Count);
            foreach (var box in stage.Boxes)
            {
                var key = box.FirstPosition.ToString(CultureInfo.InvariantCulture);
                var one = Assert.IsType<JsonObject>(sent[key]);
                Assert.Equal(box.FirstPosition, (int)one["first_position"]!);
                Assert.Equal(box.LastPosition, (int)one["last_position"]!);
                Assert.Equal(box.BoxType, (short)one["box_type"]!);
                Assert.Equal(box.BoxType, (short)one["level_state"]!);
                Assert.Equal(box.FirstPosition + box.Height - 1, box.LastPosition);
                boxes++;
            }
        }

        Assert.True(boxes > 300, $"only {boxes} boxes were sent: the shape was read off too little");
    }

    /// <summary>
    /// 🔴 <c>current_balance</c> is the wallet right after THAT step and nothing else. A step that carried the session's
    /// total would tell the player the outcome of a cascade before the cascade has played it out — and the history popup
    /// draws the field straight (T786/C6_AZTEC_PopupHistoryDetail.ts:229).
    /// </summary>
    [Fact]
    public void A_steps_balance_is_the_balance_after_that_step_and_not_the_sessions_total()
    {
        var bet = Bet(AztecGame.PlainExtraLevel);
        var mid = 0;
        foreach (var (played, _) in Session(100))
        {
            // The wallet as it stood after this step: the stake off it once, then every step's win up to and including this.
            var wallet = checked(Balance - bet.TotalBet + played.SessionWon);
            var frame = Frame(played, wallet);
            var info = frame["spin_info"]!.AsObject();
            Assert.Equal(wallet, (long)info["current_balance"]!);
            Assert.Equal(played.SessionWon, (long)info["total_win"]!);
            Assert.Equal(played.Won, (long)info["single_step_amount_won"]!);
            if (played.SessionWon != played.Won)
            {
                mid++;
            }
        }

        // 🔴 And the two really are different numbers somewhere, or this test would pass on a frame that confuses them.
        Assert.True(mid > 20, $"only {mid} steps had a session total apart from their own win");
    }

    /// <summary>
    /// 🔴 What the client needs to carry the block it has already drawn over to the next board (AD:337-392,:394-443): the
    /// cells that burst, the boxes as they stood BEFORE, and what each box that took part turned into — keyed by a cell
    /// inside it. A cell out of place and the symbols jump and the console says "[C6_AZTEC] Skip …".
    /// </summary>
    [Fact]
    public void The_cells_to_replace_and_the_boxes_that_turned_are_what_the_client_carries_over()
    {
        var turns = 0;
        var cascades = 0;
        foreach (var (played, frame) in Session(60, AztecGame.BuyExtraLevel))
        {
            var stage = AztecGame.ReadShown(played.Shown).Stage;
            var info = frame["spin_info"]!.AsObject();
            Assert.Equal(stage.Replaced, [.. info["positions_to_be_replaced"]!.AsArray().Select(one => (int)one!)]);
            Assert.Equal(stage.TopReplaced, [.. info["top_positions_to_be_replaced"]!.AsArray().Select(one => (int)one!)]);
            Assert.All(stage.Replaced, at => Assert.InRange(at, 0, (AztecBoard.Reels * AztecBoard.Rows) - 1));
            Assert.All(stage.TopReplaced, at => Assert.InRange(at, 0, AztecBoard.TopCells - 1));

            // A step the cascade carried the board into says what the board looked like before it; one that opened a spin
            // has nothing to carry and says nothing, which is what tells the client to draw the board fresh.
            if (stage.BoxesBefore.Count == 0)
            {
                Assert.False(info.ContainsKey("extra_box_before"));
            }
            else
            {
                Assert.Equal(
                    stage.BoxesBefore.Select(box => box.FirstPosition.ToString(CultureInfo.InvariantCulture)).Order(),
                    info["extra_box_before"]!.AsObject().Select(pair => pair.Key).Order());
                cascades++;
            }

            if (stage.Transforms.Count == 0)
            {
                Assert.False(info.ContainsKey("respin_state"));
                continue;
            }

            var transitions = info["respin_state"]!["symbol_state_transition"]!.AsObject();
            Assert.Equal(stage.Transforms.Count, transitions.Count);
            foreach (var transform in stage.Transforms)
            {
                var one = transitions[transform.Position.ToString(CultureInfo.InvariantCulture)]!;
                Assert.Equal(transform.OldSymbol, (short)one["old_symbol"]!);
                Assert.Equal(transform.NewSymbol, (short)one["new_symbol"]!);
                Assert.Equal(transform.Position, stage.BoxesBefore.Single(box => box.FirstPosition == transform.Position).FirstPosition);
                turns++;
            }
        }

        Assert.True(cascades > 200, $"only {cascades} steps carried a board over");
        Assert.True(turns > 50, $"only {turns} boxes turned: the transitions were read off too little");
    }

    /// <summary>
    /// The free round's counters: the spins LEFT after this step, what the round has paid so far, and what this step itself
    /// added — the popup reads "spin total_spins − current_spin of total_spins"
    /// (T786/C6_AZTEC_PopupHistoryDetail.ts:222) and the one that opens the round reads <c>current_spin</c> as "you have won
    /// this many".
    /// </summary>
    [Fact]
    public void The_free_spin_state_counts_the_spins_that_are_left()
    {
        var opened = 0;
        var inside = 0;
        foreach (var (played, frame) in Session(60, AztecGame.BuyExtraLevel))
        {
            var shown = AztecGame.ReadShown(played.Shown);
            var info = frame["spin_info"]!.AsObject();
            if (shown.After.FreeTotal == 0)
            {
                Assert.False(info.ContainsKey("free_spin_state"));
                continue;
            }

            var state = info["free_spin_state"]!.AsObject();
            Assert.Equal(shown.After.FreeLeft, (int)state["current_spin"]!);
            Assert.Equal(shown.After.FreeTotal, (int)state["total_spins"]!);
            Assert.Equal(shown.Stage.Awarded, (int)state["additional_spins"]!);
            Assert.Equal(shown.Stage.ExtraFromScatter, (int)state["extra_spins_from_scatter"]!);
            Assert.InRange((int)state["current_spin"]!, 0, (int)state["total_spins"]!);
            if (shown.Stage.Awarded > 0)
            {
                opened++;
                Assert.Equal(AztecOdds.FreeSpins, shown.Stage.Awarded - shown.Stage.ExtraFromScatter);
            }
            else
            {
                inside++;
            }
        }

        Assert.True(opened >= 60, $"only {opened} steps opened a round: every bought spin has to open one");
        Assert.True(inside > 300, $"only {inside} steps were inside a round");
    }

    /// <summary>
    /// 🔴 The spin ids are worked out, never drawn: the client sends back the <c>next_spin_id</c> of the step before, and
    /// sends the SAME one on every retry of a lost call (T835/C6_ApiClient.ts:311,:430). So a step read back out of the
    /// history hands out the same id it handed out when it was played, and a finished session hands out the one id that
    /// opens the next.
    /// </summary>
    [Fact]
    public void A_spin_id_is_worked_out_and_the_next_one_is_what_the_client_must_send_back()
    {
        foreach (var (played, frame) in Session(50))
        {
            var info = frame["spin_info"]!.AsObject();
            // Built again out of the very same stored step -- which is what the history and a retry both do -- it hands
            // out the same two ids.
            var again = Frame(played, Balance)["spin_info"]!.AsObject();
            Assert.Equal((string?)info["spin_id"], (string?)again["spin_id"]);
            Assert.Equal((string?)info["next_spin_id"], (string?)again["next_spin_id"]);
            Assert.Equal(played.CommandId, (string?)info["spin_id"]);
            Assert.Equal(
                played.Finished
                    ? $"p{PlayerId}o{played.SessionId}"
                    : $"s{played.SessionId}v{played.Version + 1}",
                (string?)info["next_spin_id"]);
        }

        Assert.Equal("s7v3", AztecIds.Step(7, 3));
        Assert.Equal("p167o0", AztecIds.Open(PlayerId, 0));
    }

    /// <summary>
    /// A player with no session of the game is opened on a whole frame all the same — the client throws on one with no
    /// <c>reel_layout</c> (AD:7-11) — and that board pays nothing: it is drawn and thrown away, no session, no money.
    /// </summary>
    [Fact]
    public void An_idle_player_is_opened_on_a_board_that_pays_nothing()
    {
        var bet = Bet(AztecGame.PlainExtraLevel);
        for (var seed = 0; seed < 50; seed++)
        {
            var frame = JsonSerializer.SerializeToNode(
                AztecFrames.Idle(PlayerId, seed, bet, Balance, new Seeded((ulong)(63_5_200 + seed)), At),
                C6Wire.Json)!.AsObject();
            var info = frame["spin_info"]!.AsObject();
            Assert.All(AlwaysSent, key => Assert.True(info.ContainsKey(key), $"the idle frame carried no {key}"));
            Assert.Equal(AztecBoard.Reels * AztecBoard.Rows, info["reel_layout"]!.AsArray().Count);
            Assert.Equal(0L, (long)info["total_win"]!);
            Assert.Equal(0L, (long)info["single_step_amount_won"]!);
            Assert.Equal(Balance, (long)info["current_balance"]!);
            Assert.Empty(info["line_wins"]!.AsObject());
            Assert.False(info.ContainsKey("free_spin_state"));
            Assert.Equal($"p{PlayerId}o{seed}", (string)info["spin_id"]!);
            Assert.Equal((string)info["spin_id"]!, (string)info["next_spin_id"]!);

            // And it really pays nothing: the board is read back through the rules themselves.
            var board = new AztecBoard(Shorts(info["reel_layout"]!), Shorts(info["top_reel_layout"]!), []);
            Assert.Empty(AztecWays.Read(board, 1));
            Assert.True(board.Scatters() < AztecOdds.ScattersForFree);
        }
    }

    /// <summary>
    /// AD:154-156 walks the keys of <c>line_wins</c> and looks every other table up by the same key, with no guard for a key
    /// one of them has not got: every winning symbol stands in all four, and the two position lists are empty rather than
    /// absent when the win lit nothing there.
    /// </summary>
    [Fact]
    public void Every_win_stands_in_all_four_of_the_tables_the_client_looks_up_by_key()
    {
        var wins = 0;
        var bet = Bet(AztecGame.BuyExtraLevel);
        foreach (var (played, frame) in Session(60, AztecGame.BuyExtraLevel))
        {
            var stage = AztecGame.ReadShown(played.Shown).Stage;
            var info = frame["spin_info"]!.AsObject();
            var lineWins = info["line_wins"]!.AsObject();
            Assert.Equal(stage.Wins.Count, lineWins.Count);
            foreach (var win in stage.Wins)
            {
                var key = win.Symbol.ToString(CultureInfo.InvariantCulture);
                Assert.Equal(bet.Pay(win.Coins), (long)lineWins[key]!);
                Assert.Equal(win.Ways, (int)info["symbol_win_ways_count"]![key]!);
                Assert.Equal(win.Cells, [.. info["winning_positions"]![key]!.AsArray().Select(one => (int)one!)]);
                Assert.Equal(win.TopCells, [.. info["top_winning_positions"]![key]!.AsArray().Select(one => (int)one!)]);
                wins++;
            }

            Assert.Equal(stage.Wins.Sum(win => bet.Pay(win.Coins)), (long)info["single_step_amount_won"]!);
        }

        Assert.True(wins > 300, $"only {wins} wins were sent: the tables were read off too little");
    }

    /// <summary>
    /// The spin type tells the client whether to carry the board over at all: only 4 and 22 are reconciled (AD:337-343), and
    /// <c>next_spin_type</c> is what the step after this one will be.
    /// </summary>
    [Fact]
    public void The_spin_type_says_what_the_step_is_and_what_the_next_one_will_be()
    {
        foreach (var (played, frame) in Session(100, AztecGame.BuyExtraLevel))
        {
            var shown = AztecGame.ReadShown(played.Shown);
            var info = frame["spin_info"]!.AsObject();
            Assert.Equal(shown.Stage.SpinType, (short)info["spin_type"]!);
            Assert.Equal(
                shown.After.Phase switch
                {
                    AztecPhase.Cascade => shown.After.Free ? AztecSpinTypes.FreeCascade : AztecSpinTypes.NormalCascade,
                    AztecPhase.FreeSpin => AztecSpinTypes.FreeSpin,
                    _ => AztecSpinTypes.NormalSpin,
                },
                (short)info["next_spin_type"]!);

            // 🔴 Nothing to carry over is ever sent on a step the client does not reconcile: it reads extra_box_before
            // and respin_state only for spin types 4 and 22 (AD:337-343), so one sent on any other step is one the client
            // silently drops -- and a board it then draws from scratch where the server meant it to keep a block.
            if (info.ContainsKey("extra_box_before") || info.ContainsKey("respin_state"))
            {
                Assert.True(
                    (short)info["spin_type"]! is AztecSpinTypes.NormalCascade or AztecSpinTypes.FreeCascade,
                    $"spin type {(short)info["spin_type"]!} carried a board over, and the client reconciles only 4 and 22");
            }
        }
    }

    /// <summary>The bet of a step: what the session staked, the coin it is cut into, and the plain bet the ladder reads against.</summary>
    [Fact]
    public void The_bet_a_step_sends_is_the_stake_the_coin_and_the_plain_bet()
    {
        foreach (var extraLevel in new[] { AztecGame.PlainExtraLevel, AztecGame.BuyExtraLevel })
        {
            var bet = Bet(extraLevel);
            var (_, frame) = Session(1, extraLevel).First();
            var info = frame["spin_info"]!.AsObject();
            Assert.Equal(bet.TotalBet, (long)info["bet_amount"]!);
            Assert.Equal(bet.Coin, (long)info["coin_size"]!);
            Assert.Equal(bet.Coin * AztecGame.CoinsASpin, (long)info["step_bet"]!);
        }

        // 🔴 A bought spin stakes fifty times over but is still cut into the same coin, so the client's own bet panel reads
        // the plain bet back off step_bet and stays where the player left it.
        Assert.Equal(
            Bet(AztecGame.PlainExtraLevel).TotalBet,
            Bet(AztecGame.BuyExtraLevel).Coin * AztecGame.CoinsASpin);
    }

    // ----- the plumbing ----------------------------------------------------------------------------------------------

    private static CoinBet Bet(int extraLevel) =>
        AztecGame.Ladder.At(AztecGame.DefaultBetLevel, extraLevel)
        ?? throw new InvalidOperationException("No such bet of Kho Báu Aztec.");

    private static IReadOnlyList<short> Shorts(JsonNode node) => [.. node.AsArray().Select(one => (short)one!)];

    private static JsonObject Frame(Cc30SlotPlayed played, long balance) =>
        JsonSerializer.SerializeToNode(AztecFrames.Of(PlayerId, played, balance, At), C6Wire.Json)!.AsObject();

    /// <summary>Whole sessions played through the rules themselves, each step with the frame it would be told as.</summary>
    private static IEnumerable<(Cc30SlotPlayed Played, JsonObject Frame)> Session(
        int sessions, int extraLevel = AztecGame.PlainExtraLevel)
    {
        var game = new AztecGame();
        var bet = Bet(extraLevel);
        for (var seed = 0; seed < sessions; seed++)
        {
            var random = new Seeded((ulong)(63_5_300 + seed));
            var publicId = Guid.NewGuid();
            var step = game.Spin(bet, Cc30SlotCarries.None, Cc30SlotLevers.None, random);
            var command = PlayCommand.NormalSpin;
            var version = 1;
            var sessionWon = step.Won;
            while (true)
            {
                var played = Played(seed + 1, publicId, bet, version, command, step, sessionWon);
                yield return (played, Frame(played, Balance));
                if (step.Next is not { } next)
                {
                    break;
                }

                command = next;
                step = game.Advance(step.State, next, 0, random)!;
                version++;
                sessionWon = checked(sessionWon + step.Won);
            }
        }
    }

    private static Cc30SlotPlayed Played(
        long sessionId, Guid publicId, CoinBet bet, int version, PlayCommand command, Cc30SlotStep step, long sessionWon) =>
        new(
            sessionId,
            publicId,
            AztecGame.Gid,
            bet.BetLevel,
            bet.ExtraLevel,
            version,
            version == 1 ? AztecIds.Open(PlayerId, sessionId - 1) : AztecIds.Step(sessionId, version),
            command,
            step.Shown,
            step.Won,
            null,
            0,
            0,
            sessionWon,
            step.Next is null);

    /// <summary>
    /// A draw of fixed seed, so a frame that comes out wrong comes out wrong again on the next run. Nothing here decides
    /// money; the ledger never sees it.
    /// </summary>
    private sealed class Seeded(ulong seed) : IRandomSource
    {
        private ulong _a = seed | 1, _b = seed ^ 0x9E3779B97F4A7C15, _c = seed + 0x6A09E667F3BCC909, _d = seed * 0xBF58476D1CE4E5B9;

        public int NextBelow(int exclusiveMax)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(exclusiveMax);
            return (int)(Next() % (ulong)exclusiveMax);
        }

        private ulong Next()
        {
            var t = _b << 17;
            _c ^= _a;
            _d ^= _b;
            _b ^= _c;
            _a ^= _d;
            _c ^= t;
            _d = (_d << 45) | (_d >> 19);
            return _a + _d;
        }
    }
}
