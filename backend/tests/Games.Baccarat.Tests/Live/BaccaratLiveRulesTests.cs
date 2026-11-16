using System.Globalization;
using Games.Baccarat.Live;
using Platform.Core.Live;

namespace Games.Baccarat.Tests.Live;

/// <summary>
/// Baccarat Live's rules (docs/THIET-KE-BACCARAT-LIVE.md §3). The oracle here is written from the page's rules image
/// (content_helpinfo_1.png, content_helpinfo_2.png: the points, the third-card tableau, a pair, "Tỷ lệ thanh toán đã bao gồm tiền cược") and
/// the page's ratios (r001/C5BCRL_Define.ts:198-204) — its own tableau, its own points, its own writer —, never through the family's
/// <see cref="Coup"/> or <see cref="ThirdCardRule"/> the rules use. A string whose cards the tableau would not deal, or whose winner or
/// pair flag its cards do not give, is not a result: null, so the round is refunded and never paid on a guess.
/// </summary>
public sealed class BaccaratLiveRulesTests
{
    private const int Player = 1;
    private const int Banker = 2;
    private const int Tie = 3;
    private const int PlayerPair = 4;
    private const int BankerPair = 5;

    private readonly BaccaratLiveRules _rules = new();

    // ---- The oracle: the rules image, written again. ----

    private static int Points(int rank) => rank >= 10 ? 0 : rank;

    private static int Total(IEnumerable<int> ranks) => ranks.Sum(Points) % 10;

    /// <summary>"ĐIỂM 2 LÁ ĐẦU CỦA CON": 0–5 phải rút, 6–7 không cần rút, 8–9 thắng tự nhiên (nobody draws on either natural).</summary>
    private static bool OraclePlayerDraws(int player2, int banker2) => player2 < 8 && banker2 < 8 && player2 <= 5;

    /// <summary>
    /// "ĐIỂM 2 LÁ ĐẦU CỦA CÁI": a Player who stood (6, 7) ⇒ the Banker draws on 0–5; otherwise 0–2 phải rút; 3 rút nếu lá thứ 3 của CON khác
    /// 8; 4 nếu là 2–7; 5 nếu là 4–7; 6 nếu là 6–7; 7–9 không rút.
    /// </summary>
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

    /// <summary>The page's ratios, the stake included (r001/C5BCRL_Define.ts:198-204), and "Hoà ⇒ CON hay CÁI được hoàn trả lại tiền cược".</summary>
    private static int OracleReturn(int gate, int winner, bool playerPair, bool bankerPair) => gate switch
    {
        Player => winner == Player ? 20_000 : winner == Tie ? 10_000 : 0,
        Banker => winner == Banker ? 19_500 : winner == Tie ? 10_000 : 0,
        Tie => winner == Tie ? 100_000 : 0,
        PlayerPair => playerPair ? 130_000 : 0,
        BankerPair => bankerPair ? 130_000 : 0,
        _ => throw new ArgumentOutOfRangeException(nameof(gate)),
    };

    private sealed record OracleRound(int[] PlayerRanks, int[] BankerRanks, int[] PlayerSuits, int[] BankerSuits)
    {
        public int Winner
        {
            get
            {
                var player = Total(PlayerRanks);
                var banker = Total(BankerRanks);
                return player > banker ? BaccaratLiveRulesTests.Player : player < banker ? BaccaratLiveRulesTests.Banker : Tie;
            }
        }

        public bool PlayerPair => PlayerRanks[0] == PlayerRanks[1];

        public bool BankerPair => BankerRanks[0] == BankerRanks[1];

        public int PairFlag => (PlayerPair ? 1 : 0) + (BankerPair ? 2 : 0);

        public string Raw(int? winner = null, int? pairFlag = null) =>
            string.Create(CultureInfo.InvariantCulture, $"{winner ?? Winner}-{pairFlag ?? PairFlag}-{Hand(PlayerRanks, PlayerSuits)}-{Hand(BankerRanks, BankerSuits)}-");

        private static string Hand(int[] ranks, int[] suits) =>
            string.Join(':', ranks.Select((rank, i) => string.Create(CultureInfo.InvariantCulture, $"s{suits[i]}v{rank}")));
    }

    private void AssertPays(OracleRound round)
    {
        var returns = _rules.Returns(round.Raw());
        Assert.NotNull(returns);
        Assert.Equal(5, returns.Count);
        for (var gate = 1; gate <= 5; gate++)
        {
            Assert.Equal(OracleReturn(gate, round.Winner, round.PlayerPair, round.BankerPair), returns[(short)gate]);
        }
    }

    private void AssertNoOtherFlagsRead(OracleRound round)
    {
        for (var winner = 1; winner <= 3; winner++)
        {
            for (var flag = 0; flag <= 3; flag++)
            {
                if (winner != round.Winner || flag != round.PairFlag)
                {
                    Assert.Null(_rules.Returns(round.Raw(winner, flag)));
                }
            }
        }
    }

    // Two first cards of each two-card total that are never a pair: a ten-valued card beside the total (and a ten beside a king for 0).
    private static int[] FirstTwoOf(int total) => total == 0 ? [10, 13] : [total, 10];

    [Fact]
    public void Every_case_of_the_third_card_tableau_reads_back_only_as_the_tableau_deals_it_and_pays_what_the_page_says()
    {
        var dealt = 0;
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
                        var round = new OracleRound(playerRanks, bankerRanks, [2, 3, 4], [1, 4, 3]);
                        var deals = (playerThird is not null) == OraclePlayerDraws(player2, banker2)
                            && (bankerThird is not null) == OracleBankerDraws(player2, banker2, playerThird);
                        if (deals)
                        {
                            AssertPays(round);
                            AssertNoOtherFlagsRead(round);
                            dealt++;
                        }
                        else
                        {
                            Assert.Null(_rules.Returns(round.Raw()));
                            refused++;
                        }
                    }
                }
            }
        }

        // 100 two-card totals × 14 × 14 third-card choices, of which the tableau deals 5356 (counted again outside, docs/NHAT-KY.md).
        Assert.Equal(10 * 10 * 14 * 14, dealt + refused);
        Assert.Equal(5356, dealt);
    }

    [Fact]
    public void A_pair_is_the_first_two_cards_of_one_rank_on_either_hand_and_the_flag_must_say_so()
    {
        var seen = 0;
        for (var first = 1; first <= 13; first++)
        {
            for (var second = 1; second <= 13; second++)
            {
                // The other hand a natural 9 (a nine and a king — no pair), so nobody draws: the hand under test keeps its two cards.
                var player = new OracleRound([first, second], [9, 13], [1, 2], [3, 3]);
                AssertPays(player);
                AssertNoOtherFlagsRead(player);
                Assert.Equal(first == second, player.PlayerPair);

                var banker = new OracleRound([9, 13], [first, second], [4, 4], [2, 1]);
                AssertPays(banker);
                AssertNoOtherFlagsRead(banker);
                Assert.Equal(first == second, banker.BankerPair);
                seen += 2;
            }
        }

        Assert.Equal(13 * 13 * 2, seen);
        // A ten and a king count alike (0) but are no pair — as on every one of prod's 821 such rows.
        Assert.Equal(0, _rules.Returns("2-0-s1v10:s2v13-s3v9:s4v13-")![(short)PlayerPair]);
        Assert.Null(_rules.Returns("2-1-s1v10:s2v13-s3v9:s4v13-"));
    }

    [Fact]
    public void Over_100000_rounds_from_an_eight_deck_shoe_every_round_reads_back_and_each_gate_returns_what_the_odds_say()
    {
        const int rounds = 100_000;
        var random = new Random(324_2026); // a test's deterministic source; the rules have no randomness of their own.
        var staked = 0L;
        var returned = new long[6];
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

            var round = new OracleRound([.. playerRanks], [.. bankerRanks], [.. playerSuits], [.. bankerSuits]);
            var returns = _rules.Returns(round.Raw());
            Assert.NotNull(returns);
            staked += 10_000;
            for (var gate = 1; gate <= 5; gate++)
            {
                var expected = OracleReturn(gate, round.Winner, round.PlayerPair, round.BankerPair);
                Assert.Equal(expected, returns[(short)gate]);
                returned[gate] += expected;
            }

            // The family's writer writes the upstream's one form: the same string, character for character.
            Assert.Equal(round.Raw(), BaccaratLiveResult.Write(BaccaratLiveResult.TryRead(round.Raw())!.Coup));
            if (n % 97 == 0)
            {
                AssertNoOtherFlagsRead(round);
            }
        }

        // Exact eight-deck odds: P(Player) 0.446247, P(Banker) 0.458597, P(Tie) 0.095156, P(a hand's pair) 31/415. Each return to the
        // player within five standard errors of its odds, and below 1: the house keeps an edge on every gate.
        AssertReturn(returned[Player], staked, (2 * 0.446247) + 0.095156, 2);
        AssertReturn(returned[Banker], staked, (1.95 * 0.458597) + 0.095156, 2);
        AssertReturn(returned[Tie], staked, 10 * 0.095156, 10);
        AssertReturn(returned[PlayerPair], staked, 13 * 31.0 / 415, 13);
        AssertReturn(returned[BankerPair], staked, 13 * 31.0 / 415, 13);
    }

    private static void AssertReturn(long returned, long staked, double expected, int multiple)
    {
        var rtp = (double)returned / staked;
        var error = 5 * multiple * Math.Sqrt(0.25 / (staked / 10_000));
        Assert.InRange(rtp, expected - error, expected + error);
        Assert.True(expected < 1, $"the odds give {expected}");
    }

    /// <summary>
    /// Every Baccarat Live result prod held on 2026-11-16 (sessions 714231..720011, exported by the "game-live" session): all read, each
    /// written back to the same string, and the counts an independent Python reading of the same file gave (docs/NHAT-KY.md, 2026-11-17).
    /// </summary>
    [Fact]
    public void Every_result_prod_held_reads_back_to_itself_and_counts_as_measured()
    {
        var lines = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "TestData", "live-324-results.csv"));
        Assert.Equal("session_id,result_raw", lines[0].TrimEnd('\r'));
        var winners = new int[4];
        var flags = new int[4];
        var kingNines = 0;
        var read = 0;
        foreach (var line in lines.Skip(1))
        {
            var raw = line.TrimEnd('\r').Split(',')[1];
            var result = BaccaratLiveResult.TryRead(raw);
            Assert.True(result is not null, raw);
            Assert.Equal(raw, BaccaratLiveResult.Write(result.Coup));
            Assert.NotNull(_rules.Returns(raw));
            winners[(int)result.Coup.Winner]++;
            flags[(result.Coup.PlayerPair ? 1 : 0) + (result.Coup.BankerPair ? 2 : 0)]++;
            kingNines += result.WinsOnKingAndNine ? 1 : 0;

            // The jackpot's shape read by its own oracle: the winner's two cards, a king and a nine of one suit code.
            var winnerHand = raw.Split('-')[raw[0] == '2' ? 3 : 2].Split(':');
            var shape = raw[0] != '3' && winnerHand.Length == 2 && winnerHand[0][1] == winnerHand[1][1]
                && new[] { winnerHand[0][3..], winnerHand[1][3..] }.Order(StringComparer.Ordinal).SequenceEqual(["13", "9"]);
            Assert.Equal(shape ? [(short)(raw[0] - '0')] : [], _rules.PoppedGates(raw, "")!);
            read++;
        }

        Assert.Equal(5768, read);
        Assert.Equal("714231,2-0-s2v4:s1v11:s2v6-s4v10:s4v12:s4v1-", lines[1].TrimEnd('\r'));
        Assert.Equal([0, 2520, 2689, 559], winners);
        Assert.Equal([4934, 385, 420, 29], flags);
        Assert.InRange(kingNines, 1, 100);
    }

    public static TheoryData<string> NotResults() =>
    [
        "",
        "1-0-s1v7:s4v6:s3v5-s3v11:s4v1:s2v5",       // no empty tail
        "1-0-s1v7:s4v6:s3v5-s3v11:s4v1:s2v5--",     // a sixth part
        "1-0-s1v7:s4v6:s3v5-s3v11:s4v1:s2v5-x",     // a tail
        "0-0-s1v7:s4v6:s3v5-s3v11:s4v1:s2v5-",      // winner 0
        "4-0-s1v7:s4v6:s3v5-s3v11:s4v1:s2v5-",      // winner 4
        "01-0-s1v7:s4v6:s3v5-s3v11:s4v1:s2v5-",
        "1-4-s1v7:s4v6:s3v5-s3v11:s4v1:s2v5-",      // pair flag 4
        " 1-0-s1v7:s4v6:s3v5-s3v11:s4v1:s2v5-",
        "1-0-s1v7:s4v6:s3v5 -s3v11:s4v1:s2v5-",
        "1-0-s0v7:s4v6:s3v5-s3v11:s4v1:s2v5-",      // suit 0
        "1-0-s5v7:s4v6:s3v5-s3v11:s4v1:s2v5-",      // suit 5
        "1-0-s1v0:s4v6:s3v5-s3v11:s4v1:s2v5-",      // rank 0
        "1-0-s1v14:s4v6:s3v5-s3v11:s4v1:s2v5-",     // rank 14
        "1-0-s1v07:s4v6:s3v5-s3v11:s4v1:s2v5-",     // a leading zero
        "1-0-S1v7:s4v6:s3v5-s3v11:s4v1:s2v5-",
        "1-0-s1V7:s4v6:s3v5-s3v11:s4v1:s2v5-",
        "1-0-s1v7:s4v6::s3v5-s3v11:s4v1:s2v5-",
        "1-0-s1v7-s3v11:s4v1:s2v5-",                // one card
        "1-0-s1v7:s4v6:s3v5:s2v2-s3v11:s4v1:s2v5-", // four cards
        "1-0-s1v7:s4v6-s3v11:s4v1:s2v5-",           // the Player draws on 3, here it stood
        "1-0-s1v7:s4v6:s3v5-s3v11:s4v1-",           // the Banker draws on 1, here it stood
        "1-0-s1v7:s4v6:s3v5-s3v11:s4v1:s2v5:s2v5-",
        "2-0-s1v7:s4v6:s3v5-s3v11:s4v1:s2v5-",      // the cards say Player 8 against 6
        "1-1-s1v7:s4v6:s3v5-s3v11:s4v1:s2v5-",      // no pair there
        "dragon",
        "1,0,s1v7",
    ];

    [Theory]
    [MemberData(nameof(NotResults))]
    public void Anything_else_is_not_a_result_and_is_said_as_it_is(string raw)
    {
        Assert.Null(BaccaratLiveResult.TryRead(raw));
        Assert.Null(_rules.Returns(raw));
        Assert.Equal(raw, _rules.ResultWords(raw));
    }

    [Fact]
    public void No_string_is_no_result() => Assert.Null(BaccaratLiveResult.TryRead(null));

    [Fact]
    public void The_example_of_the_contract_reads_as_its_cards_say()
    {
        // Player 7 + 6 + 5 = 8, Banker J + A + 5 = 6: the Player wins, no pair (docs/HOP-DONG-BACCARAT-LIVE.md §9).
        var result = BaccaratLiveResult.TryRead("1-0-s1v7:s4v6:s3v5-s3v11:s4v1:s2v5-")!;
        Assert.Equal(8, result.Coup.PlayerPoints);
        Assert.Equal(6, result.Coup.BankerPoints);
        Assert.Equal(Card.Of(7, Suit.Spade), result.Coup.Player[0]);
        Assert.Equal(Card.Of(6, Suit.Club), result.Coup.Player[1]);
        Assert.Equal(Card.Of(5, Suit.Diamond), result.Coup.Player[2]);
        Assert.Equal(Card.Of(5, Suit.Heart), result.Coup.Banker[2]);
        Assert.Equal([Gate.Player], result.WinningGates);
    }

    [Fact]
    public void The_rules_name_324_five_gates_the_limits_the_owner_approved_and_no_rake()
    {
        Assert.Equal(324, _rules.GameId);
        Assert.Equal([1, 2, 3, 4, 5], _rules.Gates.Select(gate => (int)gate));
        Assert.Equal(new LiveStakeLimits(10_000, 10_000, 500_000_000, 2_500_000_000), _rules.Limits);
        Assert.True(_rules.Limits.AreSound);
        Assert.Empty(_rules.ExclusiveGates);
        Assert.Equal(0, _rules.RakeBp);
    }

    [Fact]
    public void What_the_page_lists_is_what_a_win_returns()
    {
        Assert.Equal(20_000, BaccaratLiveRules.ListedReturns[Gate.Player]);
        Assert.Equal(19_500, BaccaratLiveRules.ListedReturns[Gate.Banker]);
        Assert.Equal(100_000, BaccaratLiveRules.ListedReturns[Gate.Tie]);
        Assert.Equal(130_000, BaccaratLiveRules.ListedReturns[Gate.PlayerPair]);
        Assert.Equal(130_000, BaccaratLiveRules.ListedReturns[Gate.BankerPair]);
        foreach (var outcome in OutcomeClass.All)
        {
            foreach (var gate in Gates.All)
            {
                var wins = Gates.Winning(outcome).Contains((int)gate);
                var back = BaccaratLiveRules.ReturnOf(gate, outcome);
                Assert.Equal(wins ? BaccaratLiveRules.ListedReturns[gate] : back, back);
                Assert.True(wins || back is 0 or 10_000);
            }
        }
    }

    [Theory]
    [InlineData("2-1-s1v11:s1v11:s1v13-s2v4:s4v9:s2v6-", "Cái, Con Đôi", new[] { "banker", "player_pair" })]
    [InlineData("1-0-s3v2:s2v5-s4v1:s2v11:s2v13-", "Con", new[] { "player" })]
    [InlineData("3-0-s1v6:s2v4:s3v12-s4v1:s3v12:s3v9-", "Hoà", new[] { "tie" })]
    [InlineData("2-1-s1v5:s3v5-s3v1:s2v7-", "Cái, Con Đôi", new[] { "banker", "player_pair" })]
    public void A_result_is_said_by_the_gates_it_won_and_named_on_the_wire_as_the_upstream_names_them(string raw, string words, string[] wire)
    {
        Assert.Equal(words, _rules.ResultWords(raw));
        Assert.Equal(wire, BaccaratLiveResult.TryRead(raw)!.WinningGates.Select(BaccaratLiveGates.WireName));
    }

    [Fact]
    public void Each_gate_has_its_words_and_its_exact_wire_name()
    {
        Assert.Equal(["Con", "Cái", "Hoà", "Con Đôi", "Cái Đôi"], _rules.Gates.Select(_rules.GateWords));
        Assert.Equal("Cửa 9", _rules.GateWords(9));
        string[] names = ["player", "banker", "tie", "player_pair", "banker_pair"];
        for (var i = 0; i < names.Length; i++)
        {
            Assert.True(BaccaratLiveGates.TryGateOf(names[i], out var gate));
            Assert.Equal(i + 1, (int)gate);
            Assert.Equal(names[i], BaccaratLiveGates.WireName(gate));
        }

        foreach (var wrong in new string?[] { "Player", "BANKER", " tie", "pair", "", null })
        {
            Assert.False(BaccaratLiveGates.TryGateOf(wrong, out _));
        }
    }

    /// <summary>The ten newest pops of the upstream's jackpot history in the live capture (code 117, 2026-11-16): each a K + 9 of one suit.</summary>
    [Theory]
    [InlineData("1-0-s2v13:s2v9-s2v4:s4v11-")]
    [InlineData("1-0-s3v9:s3v13-s4v6:s4v12-")]
    [InlineData("1-0-s3v9:s3v13-s3v8:s2v9-")]
    [InlineData("1-2-s4v13:s4v9-s1v2:s2v2-")]
    [InlineData("2-0-s1v10:s4v2-s3v13:s3v9-")]
    [InlineData("2-0-s2v12:s1v13-s4v13:s4v9-")]
    [InlineData("1-0-s2v9:s2v13-s2v10:s2v4-")]
    [InlineData("1-0-s4v13:s4v9-s4v13:s1v3-")]
    [InlineData("1-2-s4v13:s4v9-s3v13:s1v13-")]
    [InlineData("2-0-s4v11:s1v6-s2v9:s2v13-")]
    public void Every_jackpot_the_upstream_popped_is_a_winner_on_a_king_and_a_nine_of_one_suit_and_pops_on_its_gate_alone(string raw)
    {
        Assert.True(BaccaratLiveResult.TryRead(raw)!.WinsOnKingAndNine);
        Assert.Equal([(short)(raw[0] == '1' ? Player : Banker)], _rules.PoppedGates(raw, ""));
    }

    // A K + 9 never loses (nine is the most a hand counts): the only losing side it can sit on is a tie's.
    [Theory]
    [InlineData("1-0-s2v13:s3v9-s2v4:s4v11-")] // the Player's K and 9 of two suits
    [InlineData("2-0-s1v1:s1v5-s2v13:s4v9-")]  // the Banker's K and 9 of two suits
    [InlineData("3-0-s2v13:s2v9-s3v13:s3v9-")] // a tie of two K + 9 of one suit: not a winner
    [InlineData("1-0-s2v9:s2v10-s2v4:s4v11-")] // a natural nine of a nine and a ten
    public void Nothing_else_is_the_jackpot_shape(string raw)
    {
        var result = BaccaratLiveResult.TryRead(raw);
        Assert.NotNull(result);
        Assert.False(result.WinsOnKingAndNine, raw);
        Assert.Empty(_rules.PoppedGates(raw, "")!);
    }

    [Fact]
    public void A_string_that_is_no_result_pops_on_no_gate_ever_whatever_the_slot_says() =>
        Assert.Null(_rules.PoppedGates("1-0-s1v7:s4v6:s3v3-s3v11:s4v1:s2v7-", "3,3"));
}
