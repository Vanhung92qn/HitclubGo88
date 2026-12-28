using Games.RongHo.Ktek;
using Platform.Core.Ledger;
using Platform.Infrastructure.Lobby;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.RongHo;

/// <summary>
/// The generation-B all-games history over a Rồng Hổ Ktek round (2507; <see cref="GameHistory.ReadAllGamesAsync"/>): its bets are read
/// with the BUNDLE's nineteen gates, not the family's seven. A bet on gate 8 and up read through the Dual bundle's words would throw and
/// take the whole page with it, and a bet on gate 5 would be named "Hổ Đen" where the bundle shows "Rồng Đỏ" — the two boards are
/// numbered differently from gate 5 on. A round of 2507 voided and refunded is a line of its own, as the other generation-B games'
/// (ticket C, C2b); the Dual bundle 507 keeps reading its rounds settled alone.
/// </summary>
public sealed class RongHoKtekHistoryTests(PostgresFixture fixture)
{
    private const long Funds = 10_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_2507_round_is_read_with_the_bundles_nineteen_gates_and_its_void_is_a_line()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct, version: RongHoWorld.KtekGameId);
        var me = await world.Players.PlayerAsync(Funds, Ct);
        var history = new GameHistory(db.App);
        var from = DateTimeOffset.UtcNow - TimeSpan.FromMinutes(1);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        // A settled round: the Dragon's K of spades against the Tiger's 4 of hearts — Rồng, Rồng đen, Rồng tài and Rồng bích win.
        var coup = RongHoWorld.Deal("ks", "4h");
        var settled = await world.BettingAsync(lease, coup, Ct);
        var bets = RongHoWorld.KtekRequest(
            me,
            1,
            (RongHoKtekGate.Dragon, 20_000),
            (RongHoKtekGate.DragonRed, 3_000),
            (RongHoKtekGate.DragonHigh, 5_000),
            (RongHoKtekGate.TigerSpade, 1_000));
        Assert.Null((await world.BetAsync(settled.Id, Ct, bets)).Answers[bets.RequestId].Refusal);
        await world.CloseAndSettleAsync(lease, settled.Id, Ct);

        // A round voided and refunded, its only bet on a gate the family's board does not have at all.
        var voided = await world.BettingAsync(lease, RongHoWorld.Deal("2d", "qc"), Ct);
        var refunded = RongHoWorld.KtekRequest(me, 1, (RongHoKtekGate.TigerClub, 7_000));
        Assert.Null((await world.BetAsync(voided.Id, Ct, refunded)).Answers[refunded.RequestId].Refusal);
        Assert.True(await world.Store.FreezeForVoidAsync(lease, voided.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, voided.Id, Ct));

        var page = await history.ReadAllGamesAsync(me.Id, from, 0, 50, Ct);
        Assert.Equal(2, page.Total);

        var voidedLine = page.Lines[0];
        Assert.Equal(
            (LedgerReferenceKind.RongHoRound, voided.Id, (short)RongHoWorld.KtekGameId, HistoryEnd.Voided, 7_000L, 0L, (string?)null),
            (voidedLine.Kind, voidedLine.Id, voidedLine.Game, voidedLine.End, voidedLine.Stake, voidedLine.Net, voidedLine.Result));
        Assert.Equal("Đặt Hổ Tép(7,000)", voidedLine.Played);

        var settledLine = page.Lines[1];
        Assert.Equal(
            (LedgerReferenceKind.RongHoRound, settled.Id, (short)RongHoWorld.KtekGameId, HistoryEnd.Settled),
            (settledLine.Kind, settledLine.Id, settledLine.Game, settledLine.End));

        // 🔴 Gate 5 is Rồng Đỏ on this board and Hổ Đen on the family's: the words must be the bundle's.
        Assert.Equal("Đặt Rồng(20,000), Rồng Đỏ(3,000), Rồng Tài(5,000), Hổ Bích(1,000)", settledLine.Played);
        Assert.Equal("Rồng, Rồng Đen, Hổ Đỏ, Rồng Tài, Hổ Xỉu, Hổ Cơ, Rồng Bích", settledLine.Result);
    }
}
