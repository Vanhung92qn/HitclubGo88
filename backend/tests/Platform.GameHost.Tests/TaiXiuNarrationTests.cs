using System.Net.WebSockets;
using Games.TaiXiu;
using Platform.GameHost.Games.TaiXiu;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;
using Platform.GameHost.Games.TaiXiu.Classic;

namespace Platform.GameHost.Tests;

/// <summary>
/// The narrator on real PostgreSQL (docs/THIET-KE-P5.md §4.9): rounds moved through the store as a driver moves them, and
/// what each zone is told of them — the money of the 1004 being what the close stored, the same that is paid.
/// </summary>
public sealed class TaiXiuNarrationTests(PostgresFixture fixture)
{
    /// <summary>A player who never bets.</summary>
    private const long Onlooker = 1;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// This host's clock, its wall clock <paramref name="ahead"/> of the database's (behind, when negative) and moved only by
    /// the test. Two clocks, as in a deployment whose database is another machine: the rounds' stamps are PostgreSQL's
    /// <c>clock_timestamp()</c>, and whether a close or an opening is told as it happened is decided on THAT clock (review
    /// P5.6 round 2, NC-4) — with the host's wall clock it was retold whenever the host ran a second ahead. What is left
    /// of real time in these tests is the rule itself: a change the round view reads more than
    /// <see cref="TaiXiuNarrator.ToldLateAfter"/> after the database stamped it is retold, by design.
    /// </summary>
    private static SteppedClock Off(TimeSpan ahead) => new(DateTimeOffset.UtcNow + ahead);

    [Theory]
    [InlineData(1_500)]
    [InlineData(-1_500)]
    public async Task A_round_is_told_from_its_bets_to_the_next_round_with_the_money_its_close_stored(int hostAheadMilliseconds)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var tai = await world.PlayerAsync(10_000, Ct);
        var xiu = await world.PlayerAsync(10_000, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var clock = Off(TimeSpan.FromMilliseconds(hostAheadMilliseconds));
        await using var harness = await NarratorHarness.StartedAsync(world.Store, clock);
        var taiZone = await harness.SubscribeAsync(tai.Id);
        var xiuZone = await harness.SubscribeAsync(xiu.Id, WebSocketMessageType.Text);
        var onlooker = await harness.SubscribeAsync(Onlooker);
        Assert.StartsWith($$"""[5,{"cmd":1005,"sid":{{round.Sid}},"gS":2,""", onlooker.Snapshot, StringComparison.Ordinal);

        await world.Store.PostBetBatchAsync(
            TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(tai, Side.Tai, 5_000), TaiXiuWorld.Bet(xiu, Side.Xiu, 3_000)), Ct);
        // The totals are read once a second of the narrator's clock.
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(["""[5,{"cmd":1008,"gi":[{"aid":1,"B":{"tB":5000,"tU":1},"S":{"tB":3000,"tU":1}}]}]"""], await onlooker.TurnAsync());

        await world.MakeDueAsync(round.Id, Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, new Dice(2, 5, 6), Ct));

        // Tài wins 3,000 matched: 2,000 of its 5,000 refunded by balancing, 2 % of the 3,000 won taken as rake.
        const string Dice = """[5,{"cmd":1003,"d1":2,"d2":5,"d3":6}]""";
        Assert.Equal(["""[5,{"cmd":1004,"G":0,"GX":7940,"gR":2000,"gB":5000,"gBB":3000}]""", Dice], await taiZone.TurnBeyondTotalsAsync());
        Assert.Equal(["""[5,{"cmd":1004,"G":0,"GX":0,"gR":0,"gB":3000,"gBB":3000}]""", Dice], await xiuZone.TurnBeyondTotalsAsync());
        Assert.Equal(["""[5,{"cmd":1004,"gBB":3000}]""", Dice], await onlooker.TurnBeyondTotalsAsync());
        var stored = (await world.Store.ReadPositionsAsync(round.Id, Ct)).Single(position => position.PlayerId == tai.Id);
        Assert.Equal((5_000L, 2_000L, 5_940L), (stored.Stake, stored.Refund, stored.Payout));

        var tab = await harness.SubscribeAsync(tai.Id);
        Assert.Contains(""","gS":3,""", tab.Snapshot, StringComparison.Ordinal);
        Assert.Contains($$""","htr":[{"sid":{{round.Sid}},"d1":2,"d2":5,"d3":6}]""", tab.Snapshot, StringComparison.Ordinal);
        Assert.Contains(""","gi":[{"aid":1,"B":{"tB":3000,"tU":1},"S":{"tB":3000,"tU":1},"b":{"eid":1,"v":3000}}]""", tab.Snapshot, StringComparison.Ordinal);

        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        var next = await world.OpenAsync(lease, Ct);
        foreach (var zone in new[] { taiZone, xiuZone, onlooker, tab })
        {
            Assert.Equal([$$"""[5,{"cmd":1002,"sid":{{next.Sid}}}]"""], await zone.TurnBeyondTotalsAsync());
        }

        Assert.Equal(10_000 - 5_000 + 7_940, await world.BalanceAsync(tai.Main, Ct));
    }

    [Fact]
    public async Task A_round_refunded_is_told_to_its_bettors_then_the_next_round_to_everyone()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var bettor = await world.PlayerAsync(10_000, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        await using var harness = await NarratorHarness.StartedAsync(world.Store, Off(TimeSpan.FromMilliseconds(1_500)));
        var bettorZone = await harness.SubscribeAsync(bettor.Id);
        var onlooker = await harness.SubscribeAsync(Onlooker, WebSocketMessageType.Text);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(bettor, Side.Tai, 4_000)), Ct);

        // Refunded as a stop refunds: while it still takes bets (a round that is due is closed, not frozen).
        Assert.True(await world.Store.FreezeForVoidAsync(lease, round.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, round.Id, Ct));
        var next = await world.OpenAsync(lease, Ct);

        Assert.Equal(
            [$$"""[5,{"cmd":1,"mgs":"Phiên #{{round.Sid}} đã bị huỷ do sự cố máy chủ. Tiền cược đã được hoàn lại."}]""", $$"""[5,{"cmd":1002,"sid":{{next.Sid}}}]"""],
            await bettorZone.UntilAsync("""[5,{"cmd":1002,"""));
        Assert.Equal([$$"""[5,{"cmd":1002,"sid":{{next.Sid}}}]"""], await onlooker.UntilAsync("""[5,{"cmd":1002,"""));
        Assert.Equal(10_000, await world.BalanceAsync(bettor.Main, Ct));
    }

    /// <summary>
    /// The first test's round on the generation-B wire (docs/cong/go88/HOP-DONG-TAI-XIU.md section 3; Pha 3 step 4a), over JSON as its
    /// client reads it: the jackpot label in the snapshot and the 1003 (the pool, at its seed: the owner's numbers of V577), 1004 before 1003, the dice at the
    /// root of a result-phase snapshot with what the round returned as <c>GX</c>, then 1002 on time.
    /// </summary>
    [Fact]
    public async Task A_generation_b_round_is_told_with_the_jackpot_label_1004_before_1003_and_1002_on_time()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var tai = await world.PlayerAsync(10_000, Ct);
        var xiu = await world.PlayerAsync(10_000, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var clock = Off(TimeSpan.Zero);
        await using var harness = await NarratorHarness.StartedAsync(world.Store, clock, wire: TaiXiuClassicSimmsJsonWire.Instance);
        var taiZone = await harness.SubscribeAsync(tai.Id, WebSocketMessageType.Text);
        var onlooker = await harness.SubscribeAsync(Onlooker, WebSocketMessageType.Text);
        Assert.StartsWith($$"""[5,{"cmd":1005,"sid":{{round.Sid}},"gS":2,""", onlooker.Snapshot, StringComparison.Ordinal);
        Assert.EndsWith(""","cH":[],"tJpV":50000000}]""", onlooker.Snapshot, StringComparison.Ordinal);

        await world.Store.PostBetBatchAsync(
            TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(tai, Side.Tai, 5_000), TaiXiuWorld.Bet(xiu, Side.Xiu, 3_000)), Ct);
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(["""[5,{"cmd":1008,"gi":[{"aid":1,"B":{"tB":5000,"tU":1},"S":{"tB":3000,"tU":1}}]}]"""], await onlooker.TurnAsync());

        await world.MakeDueAsync(round.Id, Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, new Dice(2, 5, 6), Ct));

        // TXC:729-731: the label and whether the round popped, set from every 1003; HDTX §3.3: the 1004 first.
        const string Dice = """[5,{"cmd":1003,"d1":2,"d2":5,"d3":6,"tJpV":50000000,"iJp":false,"jpV":0}]""";
        Assert.Equal(["""[5,{"cmd":1004,"G":0,"GX":7940,"gR":2000,"gB":5000,"gBB":3000}]""", Dice], await taiZone.TurnBeyondTotalsAsync());
        Assert.Equal(["""[5,{"cmd":1004,"gBB":3000}]""", Dice], await onlooker.TurnBeyondTotalsAsync());

        // HDTX §3.1, gS 3: the dice at the root, the player's own bet with what the round returned (7,940: 2,000 back and 5,940 won).
        var tab = await harness.SubscribeAsync(tai.Id, WebSocketMessageType.Text);
        Assert.Contains(""","gS":3,""", tab.Snapshot, StringComparison.Ordinal);
        Assert.Contains(""","gi":[{"aid":1,"B":{"tB":3000,"tU":1},"S":{"tB":3000,"tU":1},"b":{"eid":1,"v":3000,"GX":7940}}]""", tab.Snapshot, StringComparison.Ordinal);
        Assert.EndsWith(""","tJpV":50000000,"d1":2,"d2":5,"d3":6}]""", tab.Snapshot, StringComparison.Ordinal);

        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        var next = await world.OpenAsync(lease, Ct);
        foreach (var zone in new[] { taiZone, onlooker, tab })
        {
            Assert.Equal([$$"""[5,{"cmd":1002,"sid":{{next.Sid}}}]"""], await zone.TurnBeyondTotalsAsync());
        }
    }

    /// <summary>A refunded round on the generation-B wire: its bettors' notice is the window's toast (c:1005, MGN:943-968).</summary>
    [Fact]
    public async Task A_generation_b_round_refunded_tells_its_bettors_in_the_windows_toast()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var bettor = await world.PlayerAsync(10_000, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        await using var harness = await NarratorHarness.StartedAsync(world.Store, Off(TimeSpan.Zero), wire: TaiXiuClassicSimmsJsonWire.Instance);
        var bettorZone = await harness.SubscribeAsync(bettor.Id, WebSocketMessageType.Text);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(bettor, Side.Tai, 4_000)), Ct);

        Assert.True(await world.Store.FreezeForVoidAsync(lease, round.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, round.Id, Ct));
        var next = await world.OpenAsync(lease, Ct);

        Assert.Equal(
            [$$"""[5,{"cmd":1,"mgs":"Phiên #{{round.Sid}} đã bị huỷ do sự cố máy chủ. Tiền cược đã được hoàn lại.","c":1005}]""", $$"""[5,{"cmd":1002,"sid":{{next.Sid}}}]"""],
            await bettorZone.UntilAsync("""[5,{"cmd":1002,"""));
    }
}
