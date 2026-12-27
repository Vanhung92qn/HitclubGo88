using System.Text.Json.Nodes;
using Games.Sicbo;
using Platform.GameHost.Games.Sicbo;
using Platform.Infrastructure.Games.Sicbo;
using Platform.Protocol.Cc30;
using Platform.Protocol.Sicbo;

namespace Platform.GameHost.Tests;

/// <summary>What Sicbo's table tells, rule by rule: the phase a round is shown in, the history, the end of a round.</summary>
public sealed class SicboNarrationTests
{
    private static readonly DateTimeOffset Opens = new(2026, 10, 11, 12, 0, 0, TimeSpan.Zero);
    private static readonly RoundSchedule Schedule = RoundSchedule.Measured;

    [Fact]
    public void An_open_round_is_shown_by_the_clock_until_its_close()
    {
        var round = Round(SicboRoundStatus.Open);

        Assert.Equal((SicboPhase.Start, Opens, round.Times.Betting), SicboNarration.Shown(round, Schedule, Opens.AddSeconds(1)));
        Assert.Equal(
            (SicboPhase.Betting, round.Times.Betting, round.Times.Betting + Schedule.DeclaredBetting),
            SicboNarration.Shown(round, Schedule, round.Times.Betting.AddSeconds(10)));
        Assert.Equal(
            (SicboPhase.EndBetting, round.Times.Closes, round.Times.Closes + Schedule.DeclaredLocked),
            SicboNarration.Shown(round, Schedule, round.Times.Closes.AddSeconds(1)));
    }

    [Fact]
    public void An_open_round_past_its_reveal_is_shown_locked_never_with_its_result_and_its_end_pushed_on()
    {
        var round = Round(SicboRoundStatus.Open);
        var now = round.Times.Closes + Schedule.DeclaredLocked + TimeSpan.FromSeconds(5);

        Assert.Equal((SicboPhase.EndBetting, round.Times.Closes, now + SicboNarration.Hold), SicboNarration.Shown(round, Schedule, now));
    }

    [Fact]
    public void A_closed_round_shows_its_result_and_is_held_there_until_it_is_settled()
    {
        var round = Round(SicboRoundStatus.Closed);

        Assert.Equal(
            (SicboPhase.ShowResult, round.Times.Reveals, round.Times.Settles),
            SicboNarration.Shown(round, Schedule, round.Times.Reveals.AddSeconds(1)));
        var late = round.Times.Settles.AddSeconds(2);
        Assert.Equal((SicboPhase.ShowResult, round.Times.Reveals, late + SicboNarration.Hold), SicboNarration.Shown(round, Schedule, late));
    }

    [Fact]
    public void A_settled_round_is_finished_and_waits_for_the_next_one_past_its_end()
    {
        var round = Round(SicboRoundStatus.Settled);

        Assert.Equal(
            (SicboPhase.Finish, round.Times.Settles, round.Times.Ends),
            SicboNarration.Shown(round, Schedule, round.Times.Settles.AddSeconds(1)));
        var late = round.Times.Ends.AddSeconds(1);
        Assert.Equal((SicboPhase.Finish, round.Times.Settles, late + SicboNarration.Hold), SicboNarration.Shown(round, Schedule, late));
    }

    [Fact]
    public void A_refunded_round_is_shown_finished_without_its_result()
    {
        var voidedAt = Opens.AddSeconds(20);
        var round = Round(SicboRoundStatus.Voided) with { VoidedAt = voidedAt };
        var shown = SicboNarration.Shown(round, Schedule, voidedAt.AddSeconds(1));

        Assert.Equal((SicboPhase.Finish, voidedAt, round.Times.Ends), shown);
        Assert.False(View(round, shown.Phase).ResultShown);
        Assert.True(View(Round(SicboRoundStatus.Closed), SicboPhase.ShowResult).ResultShown);
        Assert.False(View(Round(SicboRoundStatus.Open), SicboPhase.EndBetting).ResultShown);
    }

    [Fact]
    public void The_commitment_is_told_until_the_result_is()
    {
        var round = Round(SicboRoundStatus.Closed);

        Assert.Equal(round.Draw.Md5, View(round, SicboPhase.EndBetting).Md5);
        Assert.Null(View(round, SicboPhase.ShowResult).Md5);

        // A round its close steered (V300) settles on other dice. The commitment is BINDING (the owner reverted V554): the MD5
        // is of the dice, so a steered draw's OWN md5 — worked out from the dice it now has — differs from the published one.
        // The view still tells the round's committed column, never a recomputation, so what the player was shown stands (the
        // owner's Q4 of 2026-11-06) and recomputing it from the result reveals the steer.
        var published = round.Md5;
        var steered = round with { Draw = new RoundDraw(new Dice(6, 6, 5), new RoundBonus(10, 88), Commitment.KeyROf(new Dice(6, 6, 5)), round.Draw.Key), Steered = true };
        Assert.NotEqual(published, steered.Draw.Md5);
        Assert.Equal(published, View(steered, SicboPhase.Start).Md5);
        Assert.Equal(published, View(steered, SicboPhase.EndBetting).Md5);
        Assert.Null(View(steered, SicboPhase.ShowResult).Md5);
    }

    [Theory]
    [InlineData(1, 2, 3, 4)]
    [InlineData(4, 3, 3, 4)]
    [InlineData(4, 4, 3, 3)]
    [InlineData(6, 6, 5, 3)]
    [InlineData(2, 2, 2, 11)]
    [InlineData(6, 6, 6, 11)]
    public void The_result_type_is_Tai_Xiu_or_a_triple(int a, int b, int c, int type) =>
        Assert.Equal(type, SicboNarration.ResultType(new Dice(a, b, c)));

    [Fact]
    public void The_history_is_newest_first_and_the_last_bonus_counts_the_rounds_since_it()
    {
        // Newest first, as live: the first type of rh is the type of lhr in every capture.
        var shown = new[]
        {
            Round(SicboRoundStatus.Settled, gn: 120, dice: new Dice(3, 4, 2)),
            Round(SicboRoundStatus.Settled, gn: 119, dice: new Dice(6, 6, 5)),
            Round(SicboRoundStatus.Settled, gn: 118, dice: new Dice(6, 6, 5), bonus: new RoundBonus(10, 10)),
            Round(SicboRoundStatus.Settled, gn: 117, dice: new Dice(2, 2, 2), bonus: new RoundBonus(11, 5)),
        };

        var facts = SicboNarration.Facts(SicboVariants.TaiPhu, shown, currentGn: 121);

        Assert.Equal([4, 3, 3, 11], facts.ResultHistory);
        Assert.Equal(new SicboLastResult(3, 4, 2, 4), facts.LastResult);
        Assert.Equal(new SicboLastBonus(10, 10, 3), facts.LastBonus);
        Assert.Equal(52, facts.GateLimits.Count);
        Assert.Equal(1_000_000_000, facts.GateLimits[2]);
        Assert.Equal(181, facts.GateRates[11]);
        var table = SicboFrames.NewRound(State(), facts);
        Assert.Equal("4,3,3,11", table["rh"]!.GetValue<string>());
        Assert.Equal("3,4,2:9:4", table["lhr"]!.GetValue<string>());
        Assert.Equal("10:10|3", table["lbn"]!.GetValue<string>());
        Assert.Equal("1:2,1:3,1:4", table["er"]!.GetValue<string>());
        Assert.StartsWith("1|1:2,2|1:2,3|1:2,4|1:2,5|1:11,", table["gr"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public void Twelve_results_at_most_and_no_bonus_named_when_none_was_found()
    {
        var shown = Enumerable.Range(0, 20).Select(i => Round(SicboRoundStatus.Settled, gn: 100 - i, dice: new Dice(1, 2, 3))).ToList();

        var facts = SicboNarration.Facts(SicboVariants.TaiPhu, shown, currentGn: 101);

        Assert.Equal(SicboNarration.HistoryLength, facts.ResultHistory.Count);
        Assert.Null(facts.LastBonus);
        Assert.Null(SicboNarration.Facts(SicboVariants.TaiPhu, [], 1).LastResult);
    }

    /// <summary>
    /// The end of a round measured live (docs/HOP-DONG-SICBO.md §5.6), with the numbers of its first capture: 6-6-5, the bonus
    /// ×10 on Đôi 6 (gate 10). Seated players and the others get their GROSS per gate in prd and summed in pwr, the gates
    /// their NET over the table in tbr; the recipient its own wins apart.
    /// </summary>
    [Fact]
    public void A_finished_round_tells_gross_per_seat_and_net_per_gate_as_the_live_game()
    {
        var round = Round(SicboRoundStatus.Settled, dice: new Dice(6, 6, 5), bonus: new RoundBonus(10, 10));
        PlacedBet[] bets =
        [
            new(1, 501, 3, 500_000),      // a seat on Tài: 1 ăn 2
            new(2, 502, 52, 25_000),      // a seat on Tổng 17: 1 ăn 61
            new(3, 503, 10, 10_000),      // another player on Đôi 6 ×10: 1 ăn 110
            new(4, 503, 4, 10_000),       // and on Xỉu: lost
            new(5, 504, 3, 1_000),        // the recipient on Tài
            new(6, 504, 10, 2_000),       // and on Đôi 6 ×10
        ];

        var wins = SicboNarration.Wins(round, bets, seated: [501, 502, 509]);
        var pfe = SicboFrames.Finish(7, 120, SicboWire.TableId, 4, 1_000, 2_000, wins, recipientId: 504);

        Assert.Equal("2,3,10,32,37,38,52", pfe["gwr"]!.GetValue<string>());
        // Net over the table: Tài 500,000 + 1,000; Đôi 6: (10,000 + 2,000) × 109; Tổng 17: 25,000 × 60 — in hundredths.
        Assert.Equal("3:5010,10:13080,52:15000", pfe["tbr"]!.GetValue<string>());
        Assert.Equal("501:3|10000,502:52|15250,a:10|11000,504:3|20;10|2200", pfe["prd"]!.GetValue<string>());
        // The recipient's own last, as in prd: the client skips its own id in pwr (BTGameWriter.ts:161) and shows its own
        // "+amount" from wam, but only with a pwr that is not empty (:151, 174-178) — alone a winner, it saw nothing.
        Assert.Equal("501:10000,502:15250,a:11000,504:2220", pfe["pwr"]!.GetValue<string>());
        Assert.Equal(222_000, pfe["wam"]!.GetValue<long>());
        Assert.Equal("3:10:w,10:2180:w", pfe["brs"]!.GetValue<string>());
        Assert.Equal("4:1000:2000", pfe["cs"]!.GetValue<string>());
        Assert.Equal("#120", pfe["gn"]!.GetValue<string>());
    }

    [Fact]
    public void A_player_who_did_not_bet_still_learns_the_table_and_its_seats()
    {
        var round = Round(SicboRoundStatus.Settled, dice: new Dice(1, 2, 3));
        var wins = SicboNarration.Wins(round, [new PlacedBet(1, 501, 4, 1_000)], seated: [501]);

        var pfe = SicboFrames.Finish(3, 120, SicboWire.TableId, 4, 1_000, 2_000, wins, recipientId: 999);

        Assert.Equal("501:4|20,999:", pfe["prd"]!.GetValue<string>());
        Assert.Equal("501:20", pfe["pwr"]!.GetValue<string>());
        Assert.Equal(0, pfe["wam"]!.GetValue<long>());
        Assert.Equal(string.Empty, pfe["brs"]!.GetValue<string>());
    }

    [Fact]
    public void A_winner_alone_finds_its_own_entry_in_pwr_and_one_who_lost_none()
    {
        // 6-6-5: Tài wins (1 ăn 1), Xỉu loses. Nobody seated won: before, a lone winner's pwr was empty and it saw no "+amount".
        var round = Round(SicboRoundStatus.Settled, dice: new Dice(6, 6, 5));
        var wins = SicboNarration.Wins(round, [new PlacedBet(1, 504, 3, 1_000), new PlacedBet(2, 505, 4, 1_000)], seated: [501]);

        Assert.Equal("504:20", SicboFrames.Finish(7, 120, SicboWire.TableId, 4, 1_000, 2_000, wins, recipientId: 504)["pwr"]!.GetValue<string>());
        Assert.Equal("a:20", SicboFrames.Finish(7, 120, SicboWire.TableId, 4, 1_000, 2_000, wins, recipientId: 505)["pwr"]!.GetValue<string>());
    }

    /// <summary>
    /// gbr: what a player gets back on the bonus gate, in ITS pse only — the banner of its own bonus win (x2/x5/x10/x88 and the
    /// amount counted up) plays for a gbr alone (ShowResultState3979.ts:144-145); never sent, it never played.
    /// </summary>
    [Fact]
    public void The_bonus_win_of_a_player_is_its_return_on_the_bonus_gate_told_in_its_own_result_only()
    {
        var bonus = new RoundBonus(10, 10);
        var round = Round(SicboRoundStatus.Closed, dice: new Dice(6, 6, 5), bonus: bonus);
        PlacedBet[] bets = [new(1, 503, 10, 10_000), new(2, 504, 3, 1_000), new(3, 504, 10, 2_000), new(4, 505, 3, 5_000)];

        var bonusWins = SicboNarration.BonusWins(SicboNarration.Wins(round, bets, seated: []), bonus);

        // Đôi 6 ×10 (1 ăn 10, the whole return ×10): 10,000 → 1,100,000; 2,000 → 220,000. 505 is on Tài alone: none.
        Assert.Equal(new Dictionary<long, long> { [503] = 1_100_000, [504] = 220_000 }, bonusWins);
        var view = View(round, SicboPhase.ShowResult) with { BonusWins = bonusWins };
        Assert.Equal("10:2200", SicboNarrator.ShowResult(view, 1, 504)["gbr"]!.GetValue<string>());
        Assert.Null(SicboNarrator.ShowResult(view, 1, 505)["gbr"]);
        Assert.Equal("10:10", SicboNarrator.ShowResult(view, 1, 505)["gb"]!.GetValue<string>());
        Assert.Null(SicboNarrator.ShowResult(View(Round(SicboRoundStatus.Closed, dice: new Dice(6, 6, 5)), SicboPhase.ShowResult), 1, 504)["gbr"]);
    }

    [Fact]
    public void A_catch_up_answers_with_both_command_id_fields_and_rows_carry_stakes_only_once_there_are_some()
    {
        var empty = new SicboPlayerState(5, 120, SicboWire.TableId, new Cc30TableSeat(42, "an", "avatar_03", 10_000), new Dictionary<int, long>(), 0, 0);
        var row = SicboFrames.Player(empty);
        Assert.Equal(["v", "gn", "tId", "pi", "st", "mn"], row.Select(p => p.Key));
        Assert.Equal("42:an:avatar_03:100:0:", row["pi"]!.GetValue<string>());

        var betting = empty with { Stakes = new Dictionary<int, long> { [3] = 10_000, [1] = 5_000 }, Index = 4, LastIndex = 3 };
        var played = SicboFrames.Player(betting);
        Assert.Equal("1:50,3:100", played["pbd"]!.GetValue<string>());
        Assert.Equal(15_000, played["ttb"]!.GetValue<long>());
        Assert.Equal("4:3", played["idx"]!.GetValue<string>());

        var mst = SicboFrames.MultiState("42", SicboWire.TableId, row, new JsonObject(), "c-1");
        Assert.Equal("c-1", mst["cId"]!.GetValue<string>());
        Assert.Equal("c-1", mst["commandId"]!.GetValue<string>());
    }

    /// <summary>
    /// tbr as the live game (docs/HOP-DONG-SICBO.md §5.3): the bets since the last one — a seated bettor's under its id, in
    /// seat order whatever order they came in, everybody else's summed by gate under "a" — and the seats' money.
    /// </summary>
    [Fact]
    public void The_bets_since_the_last_tbr_fly_from_their_seats_or_from_the_crowd_and_the_seats_money_rides_along()
    {
        IReadOnlyList<long> seated = [504, 77];
        PlacedBet[] bets =
        [
            new(10, 900, 3, 10_000),
            new(11, 77, 1, 5_000),
            new(12, 504, 3, 20_000),
            new(13, 31, 3, 1_000),
            new(14, 77, 1, 1_000),
            new(15, 900, 44, 50_000),
        ];

        var tbr = SicboFrames.TableBetting(
            SicboWire.TableId,
            5,
            121,
            new Dictionary<int, long> { [1] = 6_000, [3] = 31_000, [44] = 50_000 },
            SicboNarration.NewBets(bets, seated),
            [new Cc30TableSeat(504, "an", "avatar_03", 9_980_000), new Cc30TableSeat(77, "binh", "avatar_07", 58_100_980)]);

        Assert.Equal("""[{"504":"3:200"},{"77":"1:60"},{"a":"3:110,44:500"}]""", tbr["lbd"]!.ToJsonString());
        Assert.Equal("504:99800,77:581009.8", tbr["psm"]!.GetValue<string>());
        Assert.Equal("1:60,3:310,44:500", tbr["tbd"]!.GetValue<string>());
        Assert.Equal((5L, "#121"), (tbr["v"]!.GetValue<long>(), tbr["gn"]!.GetValue<string>()));

        Assert.Same(SicboNewBets.None, SicboNarration.NewBets([], seated));
        var quiet = SicboFrames.TableBetting(SicboWire.TableId, 6, 121, new Dictionary<int, long>(), SicboNewBets.None, []);
        Assert.Equal(("[]", ""), (quiet["lbd"]!.ToJsonString(), quiet["psm"]!.GetValue<string>()));
    }

    private static SicboRoundRecord Round(SicboRoundStatus status, long gn = 120, Dice? dice = null, RoundBonus? bonus = null)
    {
        var rolled = dice ?? new Dice(1, 2, 3);
        var draw = new RoundDraw(rolled, bonus, Commitment.KeyROf(rolled), new string('a', Commitment.KeyLength));
        return new(gn, gn, status, 1_000, Schedule.TimesFrom(Opens, bonus is not null), null, null, null, draw, draw.Md5, Steered: false);
    }

    private static SicboView View(SicboRoundRecord round, SicboPhase phase) =>
        new(round, phase, Opens, Opens, new Dictionary<int, long>(), SicboNarration.Facts(SicboVariants.TaiPhu, [], round.Gn), null);

    private static SicboTableState State() =>
        new(SicboWire.TableId, 1, 121, 0, [], 0, 0, 0, new Dictionary<int, long>(), null);
}
