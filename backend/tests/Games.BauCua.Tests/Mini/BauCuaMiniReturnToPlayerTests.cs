using Games.BauCua.Mini;

namespace Games.BauCua.Tests.Mini;

/// <summary>
/// What Bầu Cua Mini gives back over many rounds (4012, docs/cong/go88/HOP-DONG-BAU-CUA-MINI.md §5). Its paytable is the
/// classic one — the rules board the client draws says an animal on one, two or three dice pays the stake 1×, 2× or 3× over,
/// so a winning bet gets 2×, 3× or 4× back — and <see cref="PaytableTests.Each_gate_returns_199_over_the_216_rolls"/> pins that
/// exactly at 199/216. This measures it instead: the production settlement, rolled by the production cryptographic source over
/// many rounds, so the measurement sees the dice the players will see rather than a table written beside them. It also pins the
/// version's own tickets, which no other version hands out, against the same stakes.
/// </summary>
public sealed class BauCuaMiniReturnToPlayerTests
{
    /// <summary>Enough rounds that the band below is narrow, and few enough that the suite does not wait on them.</summary>
    private const int Rounds = 60_000;

    /// <summary>The least the client takes on one cell (CFG:13), which is also one ticket's worth.</summary>
    private const long Stake = 1_000;

    /// <summary>
    /// 199/216 = 92.1296%. Over 60,000 rounds with all six cells covered the round's return is Σ over gates, which the rolls
    /// make nearly constant: three gates win out of six, so the band can be tight. One per cent of the stake is about 12
    /// standard deviations away — a swapped row of the paytable moves it by whole percents, a dropped multiple by more.
    /// </summary>
    private const double Band = 0.01;

    [Fact]
    public void Covering_every_cell_gives_back_199_in_216_over_sixty_thousand_rounds()
    {
        var source = new CryptoRandomSource();
        long staked = 0;
        long returned = 0;
        var rollsSeen = new int[Gates.Count];
        for (var round = 1; round <= Rounds; round++)
        {
            var dice = Dice.Roll(source);
            rollsSeen[(int)dice.First]++;
            rollsSeen[(int)dice.Second]++;
            rollsSeen[(int)dice.Third]++;
            var bets = Gates.All.Select((gate, index) => new PlacedBet(index + 1, 1, (int)gate, Stake)).ToArray();
            var outcome = RoundRules.Settle(bets, dice);
            staked += outcome.TotalStake;
            returned += outcome.TotalReturned;
        }

        // The measurement saw dice: every animal came up, and the round's stake is what the six bets cost.
        Assert.All(rollsSeen, seen => Assert.True(seen > 0, "an animal never came up: the measurement saw no dice"));
        Assert.Equal(Rounds * Gates.Count * Stake, staked);

        var measured = (double)returned / staked;
        Assert.InRange(measured, 199.0 / 216 - Band, 199.0 / 216 + Band);
    }

    /// <summary>
    /// One cell alone, over the same rounds: the same 199/216, because every gate's return is the same. The band is wider —
    /// a single gate wins about half the rounds, so the measurement swings — but still far inside what a wrong multiple moves.
    /// </summary>
    [Fact]
    public void One_cell_alone_gives_back_199_in_216_too()
    {
        var source = new CryptoRandomSource();
        foreach (var gate in Gates.All)
        {
            long staked = 0;
            long returned = 0;
            for (var round = 1; round <= Rounds; round++)
            {
                var outcome = RoundRules.Settle([new PlacedBet(1, 1, (int)gate, Stake)], Dice.Roll(source));
                staked += outcome.TotalStake;
                returned += outcome.TotalReturned;
            }

            Assert.Equal(Rounds * Stake, staked);
            Assert.InRange((double)returned / staked, 199.0 / 216 - 0.05, 199.0 / 216 + 0.05);
        }
    }

    /// <summary>
    /// The round always balances to the coin, whatever it rolled: what the players get back and what the house keeps add up to
    /// what was staked (CLAUDE.md rule 8). Measured over the same rounds, on a board where each cell carries a different stake
    /// so a gate paid as another would show.
    /// </summary>
    [Fact]
    public void Every_round_balances_to_the_coin()
    {
        var source = new CryptoRandomSource();
        long[] stakes = [1_000, 5_000, 10_000, 50_000, 100_000, 500_000];
        var bets = Gates.All.Select((gate, index) => new PlacedBet(index + 1, 1, (int)gate, stakes[index])).ToArray();
        for (var round = 1; round <= Rounds; round++)
        {
            var dice = Dice.Roll(source);
            var outcome = RoundRules.Settle(bets, dice);
            Assert.Equal(outcome.TotalStake, outcome.TotalReturned + outcome.HouseNet);
            Assert.Equal(stakes.Sum(), outcome.TotalStake);

            // The oracle, written from the board's words and not from the code under test.
            var oracle = Gates.All.Sum(gate => dice.CountOf(gate) switch
            {
                0 => 0,
                var matched => stakes[(int)gate] * (matched + 1),
            });
            Assert.Equal(oracle, outcome.TotalReturned);
        }
    }

    /// <summary>
    /// The tickets a round hands out, measured against the stakes it took: one per 1,000 coins, so the board's "Với mỗi 1,000đ
    /// cược" holds whatever the cells carry. The remainder earns none, which is where a round of odd stakes could drift.
    /// </summary>
    [Fact]
    public void A_round_hands_out_one_ticket_for_each_thousand_staked()
    {
        var source = new CryptoRandomSource();
        long staked = 0;
        long tickets = 0;
        for (var round = 1; round <= Rounds; round++)
        {
            var stake = (source.NextBelow(1_000) + 1) * BauCuaMiniTickets.CoinsPerTicket;
            var outcome = RoundRules.Settle([new PlacedBet(1, 1, (int)Animal.Gourd, stake)], Dice.Roll(source));
            staked += outcome.TotalStake;
            tickets += BauCuaMiniTickets.CountFor(outcome.Players[0].Stake);
        }

        Assert.Equal(staked / BauCuaMiniTickets.CoinsPerTicket, tickets);
        Assert.True(tickets >= Rounds, "a round of at least a thousand coins earns at least one ticket");
    }
}
