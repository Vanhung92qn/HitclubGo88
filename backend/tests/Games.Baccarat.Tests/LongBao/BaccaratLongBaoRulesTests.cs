using System.Globalization;
using Games.Baccarat.LongBao;
using Platform.Core.Live;

namespace Games.Baccarat.Tests.LongBao;

/// <summary>
/// Baccarat Long Bảo's rules (docs/THIET-KE-BACCARAT-LONG-BAO.md §3). The oracle here is written from the page's rules image
/// (content_helpinfo_1.png: the points, "LUẬT CHIA BÀI LÁ THỨ 3", "TRẢ THƯỞNG" — "1 ăn N", the stake included) and the upstream's result
/// form (docs/HOP-DONG-BACCARAT-LONG-BAO.md §9) — its own tableau, its own points, its own writer —, never through the family's
/// <see cref="Coup"/> or <see cref="ThirdCardRule"/> the rules use. A string whose cards the tableau would not deal, whose entries its cards
/// do not give, or whose form is not known yet is no result: null, so the round is refunded, and <see cref="BaccaratLongBaoRules.Diagnose"/>
/// says why (the owner's Q3).
/// </summary>
public sealed class BaccaratLongBaoRulesTests
{
    private const int Player = 1;
    private const int Banker = 2;
    private const int Tie = 3;
    private const int PlayerPair = 4;
    private const int BankerPair = 5;
    private const int EitherPair = 6;
    private const int PerfectPair = 7;
    private const int PlayerDragon = 8;
    private const int BankerDragon = 9;

    private readonly BaccaratLongBaoRules _rules = new();

    // ---- The oracle: the rules image and the upstream's form, written again. ----

    private static int Points(int rank) => rank >= 10 ? 0 : rank;

    private static int Total(IEnumerable<int> ranks) => ranks.Sum(Points) % 10;

    /// <summary>"BÀI NHÀ CON": 0–5 rút thêm lá thứ 3, 6–7 dừng, 8–9 thắng tự nhiên (nobody draws on either natural).</summary>
    private static bool OraclePlayerDraws(int player2, int banker2) => player2 < 8 && banker2 < 8 && player2 <= 5;

    /// <summary>"BÀI NHÀ CÁI": 0–2 luôn rút; 3 rút trừ khi lá thứ 3 của nhà con là 8; 4 nếu 2–7; 5 nếu 4–7; 6 nếu 6–7; 7 dừng; 8–9 dừng.</summary>
    private static bool OracleBankerDraws(int player2, int banker2, int? playerThirdRank)
    {
        if (player2 >= 8 || banker2 >= 8)
        {
            return false;
        }

        if (playerThirdRank is not { } third)
        {
            return banker2 <= 5;
        }

        var drawn = Points(third);
        return banker2 switch
        {
            0 or 1 or 2 => true,
            3 => drawn != 8,
            4 => drawn is 2 or 3 or 4 or 5 or 6 or 7,
            5 => drawn is 4 or 5 or 6 or 7,
            6 => drawn is 6 or 7,
            _ => false,
        };
    }

    private sealed record OracleRound(int[] PlayerRanks, int[] PlayerSuits, int[] BankerRanks, int[] BankerSuits)
    {
        public int PlayerPoints => Total(PlayerRanks);

        public int BankerPoints => Total(BankerRanks);

        public int Winner => PlayerPoints > BankerPoints ? BaccaratLongBaoRulesTests.Player
            : PlayerPoints < BankerPoints ? BaccaratLongBaoRulesTests.Banker : Tie;

        /// <summary>"Nếu 2 lá đầu đạt 8 hoặc 9 thì thắng tự nhiên, ván bài kết thúc ngay."</summary>
        public bool Natural => Total(PlayerRanks.Take(2)) >= 8 || Total(BankerRanks.Take(2)) >= 8;

        public bool NaturalTie => Natural && Winner == Tie;

        public int Margin => Math.Abs(PlayerPoints - BankerPoints);

        public bool PlayerPairs => PlayerRanks[0] == PlayerRanks[1];

        public bool BankerPairs => BankerRanks[0] == BankerRanks[1];

        public int Perfect => (PlayerPairs && PlayerSuits[0] == PlayerSuits[1] ? 1 : 0) + (BankerPairs && BankerSuits[0] == BankerSuits[1] ? 1 : 0);

        public string? Dragon => Winner == Tie ? null
            : Natural ? "natural_win"
            : Margin >= 4 ? string.Create(CultureInfo.InvariantCulture, $"dragon_{Margin}")
            : null;

        /// <summary>The entries in the upstream's order, each with the pay it writes without lightning.</summary>
        public List<(string Gate, string Kind, string Pay)> Entries()
        {
            var entries = new List<(string, string, string)>
            {
                Winner switch { BaccaratLongBaoRulesTests.Player => ("player", "", "2"), BaccaratLongBaoRulesTests.Banker => ("banker", "", "1.95"), _ => ("tie", "", "9") },
            };
            if (NaturalTie)
            {
                // The capture of 2026-11-18: "tie::9-player_dragon:natural_tie:1-banker_dragon:natural_tie:1", six of six.
                entries.Add(("player_dragon", "natural_tie", "1"));
                entries.Add(("banker_dragon", "natural_tie", "1"));
            }
            else if (Dragon is { } dragon)
            {
                var pay = dragon switch
                {
                    "natural_win" or "dragon_4" => "2",
                    "dragon_5" => "3",
                    "dragon_6" => "5",
                    "dragon_7" => "7",
                    "dragon_8" => "11",
                    _ => "31",
                };
                entries.Add((Winner == BaccaratLongBaoRulesTests.Player ? "player_dragon" : "banker_dragon", dragon, pay));
            }

            if (PlayerPairs)
            {
                entries.Add(("player_pair", "", "12"));
            }

            if (BankerPairs)
            {
                entries.Add(("banker_pair", "", "12"));
            }

            if (PlayerPairs || BankerPairs)
            {
                entries.Add(("either_pair", "", "6"));
            }

            if (Perfect == 1)
            {
                entries.Add(("perfect_pair", "1_pair", "25"));
            }
            else if (Perfect == 2)
            {
                // Live 328's session 276920 (2026-12-14): "perfect_pair:2_pairs:200".
                entries.Add(("perfect_pair", "2_pairs", "200"));
            }

            return entries;
        }

        public string Raw(IEnumerable<(string Gate, string Kind, string Pay)>? entries = null) =>
            Hand(PlayerRanks, PlayerSuits) + "|" + Hand(BankerRanks, BankerSuits) + "|"
            + string.Join('-', (entries ?? Entries()).Select(entry => $"{entry.Gate}:{entry.Kind}:{entry.Pay}"));

        private static string Hand(int[] ranks, int[] suits) =>
            string.Join('-', ranks.Select((rank, i) => string.Create(CultureInfo.InvariantCulture, $"s{suits[i]}v{rank}")));
    }

    /// <summary>"TRẢ THƯỞNG" of the rules image, in ten-thousandths, the stake included; a tie gives Con and Cái back, a natural tie the Long Bảo.</summary>
    private static int OracleReturn(int gate, OracleRound round) => gate switch
    {
        Player => round.Winner == Player ? 20_000 : round.Winner == Tie ? 10_000 : 0,
        Banker => round.Winner == Banker ? 19_500 : round.Winner == Tie ? 10_000 : 0,
        Tie => round.Winner == Tie ? 90_000 : 0,
        PlayerPair => round.PlayerPairs ? 120_000 : 0,
        BankerPair => round.BankerPairs ? 120_000 : 0,
        EitherPair => round.PlayerPairs || round.BankerPairs ? 60_000 : 0,
        PerfectPair => round.Perfect switch { 1 => 250_000, 2 => 2_000_000, _ => 0 },
        PlayerDragon => OracleDragon(Player, round),
        BankerDragon => OracleDragon(Banker, round),
        _ => throw new ArgumentOutOfRangeException(nameof(gate)),
    };

    /// <summary>"CƯỢC LONG BẢO": thắng tự nhiên 1 ăn 2; thắng không tự nhiên cách 4–9 điểm 1 ăn 2–31 (2, 3, 5, 7, 11, 31); Hòa tự nhiên hoàn tiền.</summary>
    private static int OracleDragon(int side, OracleRound round)
    {
        if (round.NaturalTie)
        {
            return 10_000;
        }

        if (round.Winner != side)
        {
            return 0;
        }

        return round.Natural ? 20_000 : round.Margin switch
        {
            4 => 20_000,
            5 => 30_000,
            6 => 50_000,
            7 => 70_000,
            8 => 110_000,
            9 => 310_000,
            _ => 0,
        };
    }

    private void AssertPays(OracleRound round)
    {
        var raw = round.Raw();
        var returns = _rules.Returns(raw);
        if (returns is null)
        {
            Assert.Fail(raw + " ⇒ " + BaccaratLongBaoRules.Diagnose(raw));
        }

        Assert.Null(BaccaratLongBaoRules.Diagnose(raw));
        Assert.Null(((ILiveResultDiagnosis)_rules).Diagnose(raw));
        Assert.Equal(9, returns.Count);
        for (var gate = 1; gate <= 9; gate++)
        {
            Assert.Equal(OracleReturn(gate, round), returns[(short)gate]);
        }
    }

    /// <summary>Another winner's entry, or one entry left out, makes the string no result.</summary>
    private void AssertOnlyItsOwnEntriesRead(OracleRound round)
    {
        var entries = round.Entries();
        foreach (var other in new[] { ("player", "", "2"), ("banker", "", "1.95"), ("tie", "", "9") })
        {
            if (other.Item1 != entries[0].Gate)
            {
                AssertProblem(round.Raw([other, .. entries.Skip(1)]), BaccaratLongBaoProblemKind.WinnerDisagrees);
            }
        }

        for (var i = 1; i < entries.Count; i++)
        {
            AssertProblem(round.Raw(entries.Where((_, j) => j != i)), BaccaratLongBaoProblemKind.EntriesDisagree);
        }
    }

    private void AssertProblem(string raw, BaccaratLongBaoProblemKind kind)
    {
        Assert.Null(_rules.Returns(raw));
        var problem = BaccaratLongBaoRules.Diagnose(raw);
        if (problem is null)
        {
            Assert.Fail(raw + " was read");
        }

        Assert.True(kind == problem.Kind, $"{raw} ⇒ {problem}");
        Assert.False(string.IsNullOrWhiteSpace(problem.Detail));
        // The core's view of it (live-core-12): what it logs when it freezes the round — the same code, words and detail.
        Assert.Equal(new LiveResultProblem(problem.Code, problem.Words, problem.Detail), ((ILiveResultDiagnosis)_rules).Diagnose(raw));
    }

    // Two first cards of each two-card total that are never a pair: a ten-valued card beside the total (and a ten beside a king for 0).
    private static int[] FirstTwoOf(int total) => total == 0 ? [10, 13] : [total, 10];

    [Fact]
    public void Every_case_of_the_third_card_tableau_reads_back_only_as_the_tableau_deals_it_and_pays_what_the_rules_image_says()
    {
        var read = 0;
        var naturalTies = 0;
        var refused = 0;
        int?[] thirds = [null, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13];
        for (var player2 = 0; player2 <= 9; player2++)
        {
            for (var banker2 = 0; banker2 <= 9; banker2++)
            {
                foreach (var playerThird in thirds)
                {
                    foreach (var bankerThird in thirds)
                    {
                        int[] playerRanks = playerThird is { } p ? [.. FirstTwoOf(player2), p] : FirstTwoOf(player2);
                        int[] bankerRanks = bankerThird is { } b ? [.. FirstTwoOf(banker2), b] : FirstTwoOf(banker2);
                        var round = new OracleRound(playerRanks, [2, 3, 4], bankerRanks, [1, 4, 3]);
                        var deals = (playerThird is not null) == OraclePlayerDraws(player2, banker2)
                            && (bankerThird is not null) == OracleBankerDraws(player2, banker2, playerThird);
                        if (!deals)
                        {
                            AssertProblem(round.Raw(), BaccaratLongBaoProblemKind.ImpossibleDeal);
                            refused++;
                        }
                        else
                        {
                            AssertPays(round);
                            AssertOnlyItsOwnEntriesRead(round);
                            read++;
                            naturalTies += round.NaturalTie ? 1 : 0;
                        }
                    }
                }
            }
        }

        // 100 two-card totals × 14 × 14 third-card choices, of which the tableau deals 5356 (as Baccarat Live's test counted), two of them
        // natural ties (8–8, 9–9): read and paid since the capture of 2026-11-18 gave their form.
        Assert.Equal(10 * 10 * 14 * 14, read + refused);
        Assert.Equal(5356, read);
        Assert.Equal(2, naturalTies);
    }

    [Fact]
    public void Each_margin_of_a_win_pays_the_winners_dragon_bonus_its_own_and_the_losers_nothing()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);

        // Explicit coups for every kind (all dealt as the tableau says; checked by AssertPays reading them back).
        var coups = new[]
        {
            // Player 9 natural vs Banker 2: a natural win, margin 7 — natural_win, not dragon_7.
            new OracleRound([9, 10], [1, 2], [2, 10], [3, 4]),
            // Banker 8 natural vs Player 7: natural_win of the Banker.
            new OracleRound([7, 10], [1, 2], [8, 10], [3, 4]),
            // Player 7 stands; Banker 3 draws a 13 (0): 7 vs 3 — margin 4.
            new OracleRound([7, 10], [1, 2], [3, 10, 13], [3, 4, 1]),
            // Player 7 stands; Banker 2 draws a 10: 7 vs 2 — margin 5.
            new OracleRound([7, 10], [1, 2], [2, 10, 10], [3, 4, 1]),
            // Player 7 stands; Banker 1 draws a 10: 7 vs 1 — margin 6.
            new OracleRound([7, 10], [1, 2], [1, 10, 10], [3, 4, 1]),
            // Player 7 stands; Banker 0 draws a 10: 7 vs 0 — margin 7.
            new OracleRound([7, 10], [1, 2], [10, 13, 10], [3, 4, 1]),
            // Player 0 draws an 8 (8); Banker 0 draws a 10 (0): 8 vs 0 — margin 8, not a natural.
            new OracleRound([10, 13, 8], [1, 2, 3], [10, 12, 10], [3, 4, 1]),
            // Player 0 draws a 9 (9); Banker 0 draws a 10: 9 vs 0 — margin 9.
            new OracleRound([10, 13, 9], [1, 2, 3], [10, 12, 10], [3, 4, 1]),
            // Player 7 stands; Banker 4 draws a 13: 7 vs 4 — margin 3: the Dragon Bonus pays nothing.
            new OracleRound([7, 10], [1, 2], [4, 10, 13], [3, 4, 1]),
            // A tie not on naturals: 6 vs 6 standing — both dragons lose.
            new OracleRound([6, 10], [1, 2], [6, 13], [3, 4]),
        };
        foreach (var coup in coups)
        {
            AssertPays(coup);
            AssertOnlyItsOwnEntriesRead(coup);
            seen.Add(coup.Dragon ?? "none");
        }

        Assert.Equal(
            ["dragon_4", "dragon_5", "dragon_6", "dragon_7", "dragon_8", "dragon_9", "natural_win", "none"],
            seen.Order(StringComparer.Ordinal));

        // A natural tie, as the rules image says — Hoà tự nhiên: hoàn tiền the Long Bảo of both sides, the tie its 9, Con and Cái back —
        // and as the upstream writes it (both Long Bảo entries, "natural_tie"); a plain tie gives the Long Bảo nothing (coups[9]).
        foreach (var naturalTie in new[] { new OracleRound([8, 10], [1, 2], [8, 13], [3, 4]), new OracleRound([9, 10], [1, 2], [4, 5], [3, 4]) })
        {
            Assert.True(naturalTie.NaturalTie);
            AssertPays(naturalTie);
            AssertOnlyItsOwnEntriesRead(naturalTie);
            var returns = _rules.Returns(naturalTie.Raw())!;
            Assert.Equal(
                [10_000, 10_000, 90_000, 0, 0, 0, 0, 10_000, 10_000],
                Enumerable.Range(1, 9).Select(gate => returns[(short)gate]));
        }

        var eight = coups[6];
        Assert.Equal(110_000, _rules.Returns(eight.Raw())![(short)PlayerDragon]);
        Assert.Equal(0, _rules.Returns(eight.Raw())![(short)BankerDragon]);
        Assert.Equal(20_000, _rules.Returns(coups[0].Raw())![(short)PlayerDragon]);
        Assert.Equal(0, _rules.Returns(coups[9].Raw())![(short)PlayerDragon]);
        Assert.Equal(10_000, _rules.Returns(coups[9].Raw())![(short)Player]);
    }

    [Fact]
    public void A_pair_is_two_first_cards_of_one_rank_a_perfect_pair_of_one_suit_too_and_the_entries_must_say_so()
    {
        var seen = 0;
        for (var first = 1; first <= 13; first++)
        {
            for (var second = 1; second <= 13; second++)
            {
                foreach (var sameSuit in new[] { false, true })
                {
                    int[] suits = sameSuit ? [4, 4] : [4, 2];

                    // The other hand a natural 9 (a nine and a king — no pair), so nobody draws: the hand under test keeps its two cards.
                    var player = new OracleRound([first, second], suits, [9, 13], [3, 3]);
                    var banker = new OracleRound([9, 13], [1, 1], [first, second], suits);
                    foreach (var round in new[] { player, banker })
                    {
                        AssertPays(round);
                        AssertOnlyItsOwnEntriesRead(round);
                        seen++;
                    }

                    Assert.Equal(first == second && sameSuit ? 1 : 0, player.Perfect);
                }
            }
        }

        Assert.Equal(13 * 13 * 2 * 2, seen);

        // A ten and a king count alike but are no pair.
        var tenKing = new OracleRound([10, 13], [1, 2], [9, 13], [3, 4]);
        Assert.Equal(0, _rules.Returns(tenKing.Raw())![(short)PlayerPair]);
        Assert.Equal(0, _rules.Returns(tenKing.Raw())![(short)EitherPair]);

        // Two perfect pairs: read in the upstream's form ("2_pairs", seen 2026-12-14) and paid 200; a kind it has not written is still unknown,
        // and the round without its perfect-pair entry is one the cards do not agree with.
        var twoPerfect = new OracleRound([4, 4], [1, 1], [2, 2], [3, 3]);
        Assert.Equal(2, twoPerfect.Perfect);
        Assert.Equal(2_000_000, _rules.Returns(twoPerfect.Raw())![(short)PerfectPair]);
        AssertProblem(twoPerfect.Raw([.. twoPerfect.Entries().Where(entry => entry.Gate != "perfect_pair"), ("perfect_pair", "2_pair", "200")]), BaccaratLongBaoProblemKind.UnknownForm);
        AssertProblem(twoPerfect.Raw([.. twoPerfect.Entries().Where(entry => entry.Gate != "perfect_pair")]), BaccaratLongBaoProblemKind.EntriesDisagree);
        AssertProblem(twoPerfect.Raw([.. twoPerfect.Entries().Where(entry => entry.Gate != "perfect_pair"), ("perfect_pair", "1_pair", "25")]), BaccaratLongBaoProblemKind.EntriesDisagree);
        Assert.Equal(2_000_000, BaccaratLongBaoRules.ReturnOf(BaccaratLongBaoGate.PerfectPair, new BaccaratLongBaoOutcome(Winner.Player, 4, true, true, true, 2)));
    }

    [Fact]
    public void Over_100000_rounds_from_an_eight_deck_shoe_every_round_reads_back_pays_the_oracle_and_every_gate_keeps_a_house_edge()
    {
        const int rounds = 100_000;
        var random = new Random(328_2026); // a test's deterministic source; the rules have no randomness of their own.
        var staked = 0L;
        var returned = new long[10];
        var twoPerfect = 0;
        var naturalTies = 0;
        for (var n = 0; n < rounds; n++)
        {
            var shoe = Enumerable.Range(0, 416).Select(card => card % 52).ToArray();
            random.Shuffle(shoe);
            var next = 0;
            int Rank() => (shoe[next] % 13) + 1;
            int Suit() => (shoe[next++] / 13) + 1;

            List<int> playerRanks = [], bankerRanks = [], playerSuits = [], bankerSuits = [];
            for (var i = 0; i < 2; i++)
            {
                playerRanks.Add(Rank());
                playerSuits.Add(Suit());
                bankerRanks.Add(Rank());
                bankerSuits.Add(Suit());
            }

            var player2 = Total(playerRanks);
            var banker2 = Total(bankerRanks);
            int? playerThird = null;
            if (OraclePlayerDraws(player2, banker2))
            {
                playerThird = Rank();
                playerRanks.Add(playerThird.Value);
                playerSuits.Add(Suit());
            }

            if (OracleBankerDraws(player2, banker2, playerThird))
            {
                bankerRanks.Add(Rank());
                bankerSuits.Add(Suit());
            }

            var round = new OracleRound([.. playerRanks], [.. playerSuits], [.. bankerRanks], [.. bankerSuits]);
            staked += 10_000;
            for (var gate = 1; gate <= 9; gate++)
            {
                returned[gate] += OracleReturn(gate, round);
            }

            twoPerfect += round.Perfect == 2 ? 1 : 0;
            naturalTies += round.NaturalTie ? 1 : 0;
            var returns = _rules.Returns(round.Raw());
            Assert.NotNull(returns);
            for (var gate = 1; gate <= 9; gate++)
            {
                Assert.Equal(OracleReturn(gate, round), returns[(short)gate]);
            }

            // The writer writes the upstream's form with the rules' own pays: the same string, character for character.
            Assert.Equal(round.Raw(), BaccaratLongBaoResult.Write(BaccaratLongBaoResult.TryRead(round.Raw())!.Coup));
            if (n % 97 == 0)
            {
                AssertOnlyItsOwnEntriesRead(round);
            }
        }

        // Natural ties come about 1.8 % of rounds (two 8s or two 9s on two cards) and two perfect pairs about 0.03 % (7/415 × 7/413):
        // each read, each paid as the oracle pays it.
        Assert.InRange(naturalTies, 1_200, 2_400);
        Assert.InRange(twoPerfect, 10, 60);

        // The paytable keeps an edge on every gate (each return to the player below 1, by the oracle over all rounds), and the well-known
        // ones land where eight decks put them: Player 0.9876, Banker 0.9894, Tie 0.8564, a hand's pair 12 × 31/415 = 0.8964.
        for (var gate = 1; gate <= 9; gate++)
        {
            var rtp = (double)returned[gate] / staked;
            Assert.True(rtp < 1, $"gate {gate} returns {rtp}");
        }

        AssertReturn(returned[Player], staked, (2 * 0.446247) + 0.095156, 2);
        AssertReturn(returned[Banker], staked, (1.95 * 0.458597) + 0.095156, 2);
        AssertReturn(returned[Tie], staked, 9 * 0.095156, 9);
        AssertReturn(returned[PlayerPair], staked, 12 * 31.0 / 415, 12);
        AssertReturn(returned[BankerPair], staked, 12 * 31.0 / 415, 12);
    }

    private static void AssertReturn(long returned, long staked, double expected, int multiple)
    {
        var rtp = (double)returned / staked;
        var error = 5 * multiple * Math.Sqrt(0.25 / (staked / 10_000));
        Assert.InRange(rtp, expected - error, expected + error);
        Assert.True(expected < 1, $"the odds give {expected}");
    }

    /// <summary>
    /// Every distinct round of table 77779 the "game-live" session captured on 2026-11-17 (54 of a connection's history and 3 live): all read,
    /// with the counts an independent Python reading of the same file gave (docs/HOP-DONG-BACCARAT-LONG-BAO.md §9) — the lightning-multiplied
    /// pays among them (<c>tie::20</c>, <c>either_pair::15</c>) read as any other.
    /// </summary>
    [Fact]
    public void Every_captured_round_reads_and_counts_as_measured()
    {
        var lines = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "TestData", "live-328-results.csv"));
        Assert.Equal("session_id,result_raw", lines[0]);
        var winners = new int[4];
        var dragons = 0;
        var perfect = 0;
        var lightning = 0;
        var read = 0;
        foreach (var line in lines.Skip(1))
        {
            var raw = line.Split(',')[1];
            var result = BaccaratLongBaoResult.TryRead(raw);
            if (result is null)
            {
                Assert.Fail(raw + " ⇒ " + BaccaratLongBaoRules.Diagnose(raw));
            }

            Assert.NotNull(_rules.Returns(raw));
            winners[(int)result.Coup.Winner]++;
            dragons += result.Entries.Count(entry => entry.Gate is BaccaratLongBaoGate.PlayerDragon or BaccaratLongBaoGate.BankerDragon);
            perfect += result.Outcome.PerfectPairs;
            lightning += raw.Contains("tie::20", StringComparison.Ordinal) || raw.Contains("either_pair::15", StringComparison.Ordinal) ? 1 : 0;
            read++;
        }

        Assert.Equal(57, read);
        Assert.Equal("242684,s2v3-s4v3|s4v9-s1v7|tie::9-player_pair::12-either_pair::6", lines[1]);
        Assert.Equal([0, 25, 25, 7], winners);
        Assert.Equal(32, dragons);
        Assert.Equal(3, perfect);
        Assert.Equal(2, lightning);
    }

    /// <summary>
    /// The forms the "game-live" capture of 2026-11-18 gave (5.5 hours of table 77779, 335 rounds; its summary
    /// <c>c5-longbao-77779-interim-2026-11-18T0816.summary.txt</c>): every natural tie it met — <c>tie::9</c> and BOTH Long Bảo entries
    /// <c>natural_tie:1</c>, as its 104's <c>win_options</c> list them — and the one win by 8, <c>dragon_8:11</c>. Each verbatim: read, its
    /// entries the 104's, written back the same, paid by the table.
    /// </summary>
    public static TheoryData<string, string[]> CapturedForms() => new()
    {
        { "s2v9-s4v11|s3v7-s2v2|tie::9-player_dragon:natural_tie:1-banker_dragon:natural_tie:1", ["tie", "player_dragon:natural_tie", "banker_dragon:natural_tie"] },
        { "s3v8-s3v11|s4v3-s2v5|tie::9-player_dragon:natural_tie:1-banker_dragon:natural_tie:1", ["tie", "player_dragon:natural_tie", "banker_dragon:natural_tie"] },
        { "s4v5-s4v4|s4v7-s3v2|tie::9-player_dragon:natural_tie:1-banker_dragon:natural_tie:1", ["tie", "player_dragon:natural_tie", "banker_dragon:natural_tie"] },
        { "s1v8-s1v10|s4v8-s1v11|tie::9-player_dragon:natural_tie:1-banker_dragon:natural_tie:1", ["tie", "player_dragon:natural_tie", "banker_dragon:natural_tie"] },
        { "s4v13-s1v8|s4v6-s4v2|tie::9-player_dragon:natural_tie:1-banker_dragon:natural_tie:1", ["tie", "player_dragon:natural_tie", "banker_dragon:natural_tie"] },
        { "s4v1-s4v8|s2v6-s1v3|tie::9-player_dragon:natural_tie:1-banker_dragon:natural_tie:1", ["tie", "player_dragon:natural_tie", "banker_dragon:natural_tie"] },
        { "s3v9-s4v6-s3v4|s3v1-s2v10-s4v13|player::2-player_dragon:dragon_8:11", ["player", "player_dragon:dragon_8"] },
    };

    [Theory]
    [MemberData(nameof(CapturedForms))]
    public void Each_form_the_long_capture_gave_reads_as_its_104_lists_it_and_pays_the_table(string raw, string[] winOptions)
    {
        var result = BaccaratLongBaoResult.TryRead(raw);
        if (result is null)
        {
            Assert.Fail(raw + " ⇒ " + BaccaratLongBaoRules.Diagnose(raw));
        }

        Assert.Null(((ILiveResultDiagnosis)_rules).Diagnose(raw));
        Assert.Equal(winOptions, result.Entries.Select(entry => entry.Option));
        Assert.Equal(raw, BaccaratLongBaoResult.Write(result.Coup));
        var returns = _rules.Returns(raw)!;
        if (result.Outcome.NaturalTie)
        {
            // Con, Cái and both Long Bảo back, the tie ×9, no pair in these.
            Assert.Equal([10_000, 10_000, 90_000, 0, 0, 0, 0, 10_000, 10_000], Enumerable.Range(1, 9).Select(gate => returns[(short)gate]));
            Assert.Equal("Hoà tự nhiên", _rules.ResultWords(raw));

            // The tie's lightning in place of its 9 (the capture: "tie::20", "tie::15") changes nothing.
            Assert.Equal(returns, _rules.Returns(raw.Replace("tie::9", "tie::20", StringComparison.Ordinal))!);
        }
        else
        {
            // Con 9-6-4 (9), Cái A-10-K (1): the Player by 8 without a natural — its Long Bảo ×11.
            Assert.Equal([20_000, 0, 0, 0, 0, 0, 0, 110_000, 0], Enumerable.Range(1, 9).Select(gate => returns[(short)gate]));
            Assert.Equal("Con, Con Long Bảo", _rules.ResultWords(raw));
        }
    }

    /// <summary>
    /// The upstream's round of two perfect pairs, verbatim (Live 328, session 276920; read on prod 2026-12-14 by the lead, read-only):
    /// refunded as an unknown form until then (Q3), now read — in the upstream's own order of entries, which is not the one the cards are
    /// written in here — and paid 200 on the perfect pair, the rules image's "25 / 200".
    /// </summary>
    [Fact]
    public void The_upstreams_round_of_two_perfect_pairs_reads_in_its_own_order_and_pays_the_perfect_pair_200()
    {
        const string raw = "s3v13-s3v13-s1v4|s3v8-s3v8|banker::1.95-banker_pair::12-either_pair::6-player_pair::12-perfect_pair:2_pairs:200";

        var result = BaccaratLongBaoResult.TryRead(raw);
        if (result is null)
        {
            Assert.Fail(raw + " ⇒ " + BaccaratLongBaoRules.Diagnose(raw));
        }

        Assert.Null(((ILiveResultDiagnosis)_rules).Diagnose(raw));
        Assert.Equal(2, result.Outcome.PerfectPairs);
        Assert.Equal(["banker", "banker_pair", "either_pair", "player_pair", "perfect_pair:2_pairs"], result.Entries.Select(entry => entry.Option));
        // Con K-K-4 (4), Cái 8-8 (6): the Banker by 2, no Long Bảo; both pairs, either pair, two perfect pairs.
        Assert.Equal([0, 19_500, 0, 120_000, 120_000, 60_000, 2_000_000, 0, 0], Enumerable.Range(1, 9).Select(gate => _rules.Returns(raw)![(short)gate]));
        Assert.Equal("Cái, Cái Đôi, Đôi Bất Kỳ, Con Đôi, Đôi Hoàn Hảo", _rules.ResultWords(raw));
    }

    [Fact]
    public void The_pays_the_upstream_writes_lightning_or_not_never_change_what_a_round_pays()
    {
        var lines = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "TestData", "live-328-results.csv")).Skip(1).ToList();
        Assert.Equal(57, lines.Count);
        foreach (var line in lines)
        {
            var raw = line.Split(',')[1];
            var returns = _rules.Returns(raw)!;
            var parts = raw.Split('|');
            // A lightning multiplied in floating point prints its pay long ("5.8500000000000005" for 1.95 × 3): read, and paid the same.
            foreach (var pay in new[] { "99", "1", "100.5", "0.01", "5.8500000000000005", "9.000000000000002", "1234567.8901234567" })
            {
                var entries = parts[2].Split('-').Select(entry => entry[..(entry.LastIndexOf(':') + 1)] + pay);
                var other = parts[0] + "|" + parts[1] + "|" + string.Join('-', entries);
                Assert.Equal(returns, _rules.Returns(other)!);
            }
        }
    }

    public static TheoryData<string> Malformed() =>
    [
        "",
        "s4v12-s3v5|s4v8-s2v8",
        "s4v12-s3v5|s4v8-s2v8|banker::1.95|x",
        "s4v12|s4v8-s2v8|banker::1.95",
        "s4v12-s3v5-s1v12-s1v1|s4v8-s2v8|banker::1.95",
        "s5v12-s3v5-s1v12|s4v8-s2v8|banker::1.95-banker_pair::12-either_pair::6",
        "s0v12-s3v5-s1v12|s4v8-s2v8|banker::1.95-banker_pair::12-either_pair::6",
        "s4v0-s3v5-s1v12|s4v8-s2v8|banker::1.95",
        "s4v14-s3v5-s1v12|s4v8-s2v8|banker::1.95",
        "s4v012-s3v5-s1v12|s4v8-s2v8|banker::1.95",
        "S4v12-s3v5-s1v12|s4v8-s2v8|banker::1.95",
        " s4v12-s3v5-s1v12|s4v8-s2v8|banker::1.95",
        "s4v12-s3v5-s1v12 |s4v8-s2v8|banker::1.95",
        "s4v12--s1v12|s4v8-s2v8|banker::1.95",
        "s4v12-s3v5-s1v12|s4v8-s2v8|",
        "s4v12-s3v5-s1v12|s4v8-s2v8|banker:1.95-banker_pair::12-either_pair::6",
        "s4v12-s3v5-s1v12|s4v8-s2v8|banker::-banker_pair::12-either_pair::6",
        "s4v12-s3v5-s1v12|s4v8-s2v8|banker::x-banker_pair::12-either_pair::6",
        "s4v12-s3v5-s1v12|s4v8-s2v8|banker::0-banker_pair::12-either_pair::6",
        "s4v12-s3v5-s1v12|s4v8-s2v8|banker::1.9.5-banker_pair::12-either_pair::6",
        "s4v12-s3v5-s1v12|s4v8-s2v8|banker::.95-banker_pair::12-either_pair::6",
        "s4v12-s3v5-s1v12|s4v8-s2v8|banker::1.-banker_pair::12-either_pair::6",
        "s4v12-s3v5-s1v12|s4v8-s2v8|banker::1,95-banker_pair::12-either_pair::6",
        "s4v12-s3v5-s1v12|s4v8-s2v8|banker::1.95-banker_pair::12-either_pair::6-",
        "s4v12-s3v5-s1v12|s4v8-s2v8|:::1-banker::1.95-banker_pair::12-either_pair::6",
        "s4v12-s3v5-s1v12|s4v8-s2v8|banker::1.95-banker::1.95-banker_pair::12-either_pair::6",
        "s4v12-s3v5-s1v12|s4v8-s2v8|banker::1.95-banker_pair::12:x-either_pair::6",
        "s4v12-s3v5-s1v12|s4v8-s2v8|banker::1.95-banker_pair::1234567890123456789012345-either_pair::6",
        "s4v12-s3v5-s1v12|s4v8-s2v8|banker::1e2-banker_pair::12-either_pair::6",
    ];

    [Theory]
    [MemberData(nameof(Malformed))]
    public void A_string_not_of_the_form_is_malformed_and_said_as_it_is(string raw)
    {
        AssertProblem(raw, BaccaratLongBaoProblemKind.Malformed);
        Assert.Equal(raw, _rules.ResultWords(raw));
    }

    [Fact]
    public void No_string_is_no_result()
    {
        Assert.Null(BaccaratLongBaoResult.TryRead(null));
        Assert.Equal(BaccaratLongBaoProblemKind.Malformed, BaccaratLongBaoResult.Diagnose(null)!.Kind);
    }

    public static TheoryData<string, BaccaratLongBaoProblemKind, string> Problems() => new()
    {
        // The tableau: Player A-2 (3) must draw; Player 0 draws although the Banker is a natural 9.
        { "s1v1-s1v2|s1v13-s1v10|tie::9", BaccaratLongBaoProblemKind.ImpossibleDeal, "phải rút" },
        { "s1v10-s1v13-s2v5|s1v9-s1v13|banker::1.95-banker_dragon:natural_win:2", BaccaratLongBaoProblemKind.ImpossibleDeal, "không được rút" },
        // Banker 7 stands — a third card is impossible.
        { "s1v7-s1v10|s2v7-s2v10-s3v1|banker::1.95", BaccaratLongBaoProblemKind.ImpossibleDeal, "Cái 7 điểm" },
        // Forms not known yet.
        { "s4v12-s3v5-s1v12|s4v8-s2v8|banker::1.95-banker_pair::12-either_pair::6-lucky_six::12", BaccaratLongBaoProblemKind.UnknownForm, "cửa lạ 'lucky_six'" },
        { "s1v4-s1v4|s2v2-s2v2|player::2-player_dragon:natural_win:2-player_pair::12-banker_pair::12-either_pair::6-perfect_pair:2_pair:200", BaccaratLongBaoProblemKind.UnknownForm, "loại lạ 'perfect_pair:2_pair'" },
        { "s1v4-s1v4|s2v2-s2v2|player::2-player_dragon:natural_win:2-player_pair::12-banker_pair::12-either_pair::6", BaccaratLongBaoProblemKind.EntriesDisagree, "thiếu perfect_pair:2_pairs" },
        { "s1v7-s1v10|s1v13-s1v10-s1v10|player::2-player_dragon:dragon_3:1", BaccaratLongBaoProblemKind.UnknownForm, "loại lạ 'player_dragon:dragon_3'" },
        { "s1v7-s1v10|s1v13-s1v10-s1v10|player::2-player_dragon:dragon_10:1", BaccaratLongBaoProblemKind.UnknownForm, "loại lạ 'player_dragon:dragon_10'" },
        { "s4v12-s3v5-s1v12|s4v8-s2v8|banker:x:1.95-banker_pair::12-either_pair::6", BaccaratLongBaoProblemKind.UnknownForm, "loại lạ 'banker:x'" },
        // The winner the cards do not give: Con Q-5-Q (5), Cái 8-8 (6).
        { "s4v12-s3v5-s1v12|s4v8-s2v8|player::2-banker_pair::12-either_pair::6", BaccaratLongBaoProblemKind.WinnerDisagrees, "upstream: player" },
        { "s4v12-s3v5-s1v12|s4v8-s2v8|banker_pair::12-either_pair::6", BaccaratLongBaoProblemKind.WinnerDisagrees, "không mục bên thắng" },
        { "s4v12-s3v5-s1v12|s4v8-s2v8|banker::1.95-tie::9-banker_pair::12-either_pair::6", BaccaratLongBaoProblemKind.WinnerDisagrees, "banker, tie" },
        // Side entries the cards do not give — of a natural tie: without its Long Bảo entries, with one, or them on a plain tie or a win.
        { "s1v8-s1v13|s2v8-s2v10|tie::9", BaccaratLongBaoProblemKind.EntriesDisagree, "thiếu player_dragon:natural_tie, banker_dragon:natural_tie" },
        { "s1v9-s1v13|s2v9-s2v10|tie::9-player_dragon:natural_tie:1", BaccaratLongBaoProblemKind.EntriesDisagree, "thiếu banker_dragon:natural_tie" },
        { "s1v6-s1v10|s2v6-s2v13|tie::9-player_dragon:natural_tie:1-banker_dragon:natural_tie:1", BaccaratLongBaoProblemKind.EntriesDisagree, "thừa player_dragon:natural_tie, banker_dragon:natural_tie" },
        { "s1v9-s1v13|s2v2-s2v10|player::2-player_dragon:natural_tie:1", BaccaratLongBaoProblemKind.EntriesDisagree, "thiếu player_dragon:natural_win; thừa player_dragon:natural_tie" },
        { "s4v12-s3v5-s1v12|s4v8-s2v8|banker::1.95-either_pair::6", BaccaratLongBaoProblemKind.EntriesDisagree, "thiếu banker_pair" },
        { "s4v12-s3v5-s1v12|s4v8-s2v8|banker::1.95-player_pair::12-banker_pair::12-either_pair::6", BaccaratLongBaoProblemKind.EntriesDisagree, "thừa player_pair" },
        { "s1v7-s1v10|s1v1-s1v10-s1v10|player::2-player_dragon:dragon_5:3", BaccaratLongBaoProblemKind.EntriesDisagree, "thiếu player_dragon:dragon_6; thừa player_dragon:dragon_5" },
        { "s4v12-s3v5-s1v12|s4v8-s2v8|banker::1.95-banker_pair::12-either_pair::6-perfect_pair:1_pair:25", BaccaratLongBaoProblemKind.EntriesDisagree, "thừa perfect_pair:1_pair" },
        // The winner's entry not first: the page would draw the road from another.
        { "s4v12-s3v5-s1v12|s4v8-s2v8|banker_pair::12-banker::1.95-either_pair::6", BaccaratLongBaoProblemKind.MainNotFirst, "mục đầu: 'banker_pair'" },
    };

    [Theory]
    [MemberData(nameof(Problems))]
    public void Each_problem_is_said_by_its_kind_its_code_and_what_was_found(string raw, BaccaratLongBaoProblemKind kind, string detail)
    {
        AssertProblem(raw, kind);
        var problem = BaccaratLongBaoRules.Diagnose(raw)!;
        Assert.Contains(detail, problem.Detail, StringComparison.Ordinal);
        Assert.Equal(raw, _rules.ResultWords(raw));
    }

    [Fact]
    public void Each_problem_kind_has_a_stable_code_and_its_words()
    {
        var all = Enum.GetValues<BaccaratLongBaoProblemKind>();
        Assert.Equal(
            ["malformed", "impossible_deal", "unknown_form", "winner_disagrees", "entries_disagree", "main_not_first"],
            all.Select(kind => new BaccaratLongBaoProblem(kind, "x").Code));
        Assert.Equal(
            ["Dạng hỏng", "Bài không thể chia", "Dạng chưa biết", "Bên thắng sai", "Cửa phụ sai", "Thứ tự lạ"],
            all.Select(kind => new BaccaratLongBaoProblem(kind, "x").Words));
    }

    [Fact]
    public void The_example_of_the_contract_reads_as_its_cards_say()
    {
        const string raw = "s4v12-s3v5-s1v12|s4v8-s2v8|banker::1.95-banker_pair::12-either_pair::6";
        var result = BaccaratLongBaoResult.TryRead(raw)!;
        Assert.Equal(Winner.Banker, result.Coup.Winner);
        Assert.Equal(5, result.Coup.PlayerPoints);
        Assert.Equal(6, result.Coup.BankerPoints);
        Assert.Equal("s4v12-s3v5-s1v12", result.PlayerCards);
        Assert.Equal("s4v8-s2v8", result.BankerCards);
        Assert.Equal(["banker", "banker_pair", "either_pair"], result.Entries.Select(entry => entry.Option));
        Assert.Equal("Cái, Cái Đôi, Đôi Bất Kỳ", _rules.ResultWords(raw));
        Assert.Equal(raw, BaccaratLongBaoResult.Write(result.Coup));
        var returns = _rules.Returns(raw)!;
        Assert.Equal([0, 19_500, 0, 0, 120_000, 60_000, 0, 0, 0], Enumerable.Range(1, 9).Select(gate => returns[(short)gate]));
    }

    [Fact]
    public void The_rules_name_328_nine_gates_the_limits_the_owner_approved_and_no_rake()
    {
        Assert.Equal(328, _rules.GameId);
        Assert.Equal(Enumerable.Range(1, 9).Select(gate => (short)gate), _rules.Gates);
        Assert.True(_rules.Limits.AreSound);
        Assert.Equal(new LiveStakeLimits(10_000, 10_000, 500_000_000, 4_500_000_000), _rules.Limits);
        Assert.Empty(_rules.ExclusiveGates);
        Assert.Equal(0, _rules.RakeBp);
    }

    [Fact]
    public void What_the_page_lists_is_what_a_win_returns()
    {
        var playerWin = new BaccaratLongBaoOutcome(Winner.Player, 4, false, true, true, 0);
        var bankerWin = playerWin with { Winner = Winner.Banker };
        var tie = playerWin with { Winner = Winner.Tie, Margin = 0 };
        Assert.Equal(ListedOf(BaccaratLongBaoGate.Player), BaccaratLongBaoRules.ReturnOf(BaccaratLongBaoGate.Player, playerWin));
        Assert.Equal(ListedOf(BaccaratLongBaoGate.Banker), BaccaratLongBaoRules.ReturnOf(BaccaratLongBaoGate.Banker, bankerWin));
        Assert.Equal(ListedOf(BaccaratLongBaoGate.Tie), BaccaratLongBaoRules.ReturnOf(BaccaratLongBaoGate.Tie, tie));
        Assert.Equal(ListedOf(BaccaratLongBaoGate.PlayerPair), BaccaratLongBaoRules.ReturnOf(BaccaratLongBaoGate.PlayerPair, playerWin));
        Assert.Equal(ListedOf(BaccaratLongBaoGate.BankerPair), BaccaratLongBaoRules.ReturnOf(BaccaratLongBaoGate.BankerPair, playerWin));
        Assert.Equal(5, BaccaratLongBaoRules.ListedReturns.Count);

        // The page shows "1:" + N: 2, 1.95, 9, 12, 12 — the rules image, not the bundle's default (Tie 10, pairs 13).
        Assert.Equal(
            ["2", "1.95", "9", "12", "12"],
            BaccaratLongBaoRules.ListedReturns.OrderBy(entry => entry.Key).Select(entry => (entry.Value / 10_000.0).ToString(CultureInfo.InvariantCulture)));
    }

    private static int ListedOf(BaccaratLongBaoGate gate) => BaccaratLongBaoRules.ListedReturns[gate];

    [Fact]
    public void Each_gate_has_its_words_its_exact_wire_name_and_its_stored_number()
    {
        Assert.Equal(
            ["player", "banker", "tie", "player_pair", "banker_pair", "either_pair", "perfect_pair", "player_dragon", "banker_dragon"],
            BaccaratLongBaoGates.All.Select(BaccaratLongBaoGates.WireName));
        Assert.Equal(
            ["Con", "Cái", "Hoà", "Con Đôi", "Cái Đôi", "Đôi Bất Kỳ", "Đôi Hoàn Hảo", "Con Long Bảo", "Cái Long Bảo"],
            _rules.Gates.Select(_rules.GateWords));
        foreach (var gate in BaccaratLongBaoGates.All)
        {
            Assert.True(BaccaratLongBaoGates.TryGateOf(BaccaratLongBaoGates.WireName(gate), out var named));
            Assert.Equal(gate, named);
            Assert.True(BaccaratLongBaoGates.TryOfStored(BaccaratLongBaoGates.Stored(gate), out var stored));
            Assert.Equal(gate, stored);
        }

        Assert.False(BaccaratLongBaoGates.TryGateOf("Player", out _));
        Assert.False(BaccaratLongBaoGates.TryGateOf("player ", out _));
        Assert.False(BaccaratLongBaoGates.TryGateOf(null, out _));
        Assert.False(BaccaratLongBaoGates.TryOfStored(0, out _));
        Assert.False(BaccaratLongBaoGates.TryOfStored(10, out _));
        Assert.Equal("Cửa 10", _rules.GateWords(10));
    }

    [Fact]
    public void A_win_is_said_by_its_gates_in_the_upstreams_order_and_listed_as_its_104_lists_them()
    {
        const string raw = "s1v11-s3v11-s4v11|s1v13-s3v3-s4v6|banker::1.95-banker_dragon:dragon_9:31-player_pair::12-either_pair::6";
        var result = BaccaratLongBaoResult.TryRead(raw)!;
        Assert.Equal(["banker", "banker_dragon:dragon_9", "player_pair", "either_pair"], result.Entries.Select(entry => entry.Option));
        Assert.Equal("Cái, Cái Long Bảo, Con Đôi, Đôi Bất Kỳ", _rules.ResultWords(raw));
        Assert.Equal(310_000, _rules.Returns(raw)![(short)BankerDragon]);
    }
}
