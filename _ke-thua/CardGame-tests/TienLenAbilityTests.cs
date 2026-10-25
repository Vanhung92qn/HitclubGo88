using CardGame.Server.Bots;
using CardGame.Server.Games.TienLen;
using Xunit;
using Xunit.Abstractions;

namespace CardGame.Tests;

/// <summary>
/// WHAT EACH ABILITY IS ACTUALLY WORTH, IN CHIPS.
///
/// Tien Len bots play with house money and, because the ledgers are separate, a losing bot mints
/// real money. So an ability ships when the arena says it earns — not when it sounds clever.
///
/// Every measurement here is head-to-head, same seed, same deals: one contestant with the ability
/// on, the rest with it off. The difference in chips per round IS that ability's contribution.
/// Measuring them one at a time is the whole point; bundle five ideas together and a change that
/// quietly loses money hides behind the ones that gained.
///
/// 🔴 These tests assert the DIRECTION, not a specific figure. Pinning exact chip counts would
/// make the suite fail on any unrelated tuning and teach everyone to update the number until it
/// goes green — which is how a measurement stops measuring. What must hold is that an ability
/// kept in the codebase pays for itself.
/// </summary>
public class TienLenAbilityTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _out = output;

    private const int Rounds = 4000;
    private const long Bet = 2_000;
    private const int Seed = 20260924;

    private static IBotBrain Brain(TienLenBrainOptions opt) => new TienLenBotBrain(new BotPolicy(), opt);

    /// <summary>One contestant with <paramref name="on"/>, the rest on <paramref name="off"/>.</summary>
    private ArenaSeat[] DoiDau(string ten, TienLenBrainOptions on, TienLenBrainOptions off, int seats)
    {
        var ghe = new List<(string, IBotBrain)> { (ten, Brain(on)) };
        for (var i = 1; i < seats; i++) ghe.Add(($"moc_{i}", Brain(off)));

        var kq = TienLenArena.Run(ghe, Rounds, Bet, Seed);

        _out.WriteLine($"  {seats} ghế · {ten}: thắng {kq[0].WinRate:P1} · lãi/ván {kq[0].NetPerRound,8:N0} chip" +
                       $"   (mốc: {kq.Skip(1).Average(s => s.WinRate):P1} · {kq.Skip(1).Average(s => s.NetPerRound),8:N0})");

        Assert.Equal(0, kq.Sum(s => s.IllegalMoves));
        return kq;
    }

    /// <summary>
    /// Blocking a finisher, the one ability that survived measurement.
    ///
    /// It only engages once the round is down to two players still holding cards — the arena is
    /// what taught that, expensively. Applied at every table size it cost 499 chips a round at
    /// 4 seats; scoped to the endgame it earns.
    /// </summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void Blocking_a_finisher_pays_for_itself(int seats)
    {
        var kq = DoiDau("chan_ve_dich", new TienLenBrainOptions { BlockFinisher = true },
                        TienLenBrainOptions.Baseline, seats);

        Assert.True(kq[0].NetPerRound > kq.Skip(1).Average(s => s.NetPerRound),
            "Chặn người sắp về KHÔNG kiếm thêm được đồng nào — xem lại ngưỡng, hoặc bỏ");
    }

    /// <summary>
    /// 🔴 THE GUARD ON THE SCOPE. With four players it must stay out of the way, because that is
    /// exactly where it used to do damage. Equal to the baseline is the goal here, not better —
    /// and anything clearly worse means the gate has come loose.
    /// </summary>
    [Fact]
    public void Blocking_stays_out_of_the_way_at_a_full_table()
    {
        var kq = DoiDau("chan_ve_dich", new TienLenBrainOptions { BlockFinisher = true },
                        TienLenBrainOptions.Baseline, seats: 4);

        var moc = kq.Skip(1).Average(s => s.NetPerRound);
        var lech = kq[0].NetPerRound - moc;

        _out.WriteLine($"      ⇒ lệch so với mốc: {lech:N0} chip/ván (mong đợi ≈ 0)");
        Assert.True(lech > -0.05 * Bet,
            $"Ở bàn 4 ghế nó đang LỖ {lech:N0} chip/ván so với mốc — cổng chặn theo số người đã hở");
    }

    /// <summary>
    /// Valuing a hand by how few turns it needs, rather than by how cheap the cards are. This is
    /// how a strong human reads a hand, and it is the one idea here that is general rather than a
    /// special case.
    /// </summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Minimising_turns_pays_for_itself(int seats)
    {
        // Measured against All-with-this-switch-OFF, not against All. Once an ability joins All,
        // comparing `All with { X = true }` to `All` compares a thing with itself and asserts
        // nothing — a test that passes for no reason is worse than no test.
        var kq = DoiDau("it_luot_nhat", TienLenBrainOptions.All,
                        TienLenBrainOptions.All with { MinimiseTurns = false }, seats);

        Assert.True(kq[0].NetPerRound > kq.Skip(1).Average(s => s.NetPerRound),
            "Tính theo số lượt KHÔNG kiếm thêm được đồng nào — bỏ đi");
    }

    /// <summary>Owner's idea #2: spend the lead clearing junk, not whatever is cheapest.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Leading_with_garbage_pays_for_itself(int seats)
    {
        // Against All-with-it-off, not against All — see the note on Minimising_turns.
        var kq = DoiDau("dan_bai_rac", TienLenBrainOptions.All,
                        TienLenBrainOptions.All with { LeadGarbageFirst = false }, seats);
        Assert.True(kq[0].NetPerRound > kq.Skip(1).Average(s => s.NetPerRound),
            "Dẫn bài rác KHÔNG kiếm thêm được đồng nào — bỏ đi");
    }

    /// <summary>
    /// 🔴 THE ONE THAT DECIDES WHAT SHIPS. Everything on against the recorded baseline.
    /// If the full set does not beat the baseline, the full set does not go to a live table.
    /// </summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void The_full_set_beats_the_baseline(int seats)
    {
        var kq = DoiDau("day_du", TienLenBrainOptions.All, TienLenBrainOptions.Baseline, seats);

        var moc = kq.Skip(1).Average(s => s.NetPerRound);
        var loi = kq[0].NetPerRound - moc;

        _out.WriteLine($"      ⇒ hơn mốc {loi:N0} chip/ván ({loi / Bet:P1} mức cược)");

        // At 4 seats the one surviving ability is gated off by design, so "equal to baseline" is
        // the correct outcome there — demanding a gain would just invite re-loosening the gate
        // that cost 499 chips a round to discover.
        if (seats >= 4)
        {
            Assert.True(loi > -0.05 * Bet,
                $"Bản đầy đủ LỖ {loi:N0} chip/ván ở bàn {seats} ghế — cổng chặn đã hở");
            return;
        }

        Assert.True(loi > 0, "Bản đầy đủ KHÔNG hơn mốc — không được đưa lên bàn có tiền thật");
    }
}
