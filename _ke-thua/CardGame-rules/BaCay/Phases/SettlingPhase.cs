using CardGame.Contracts;
using CardGame.Server.SoCai;
using CardGame.Contracts.Games;
using CardGame.Server.Games.BaCay.Rules;
using CardGame.Server.Net;

namespace CardGame.Server.Games.BaCay.Phases;

/// <summary>
/// Pha chia tiền: người cao nhất ôm trọn nồi.
///
/// Pha này chỉ TÍNH — mọi phép tính là hàm thuần trong <see cref="BaCaySettlement"/>.
/// Việc chạm ví là của bàn (xem <see cref="PhaseContext.Settle"/>).
/// </summary>
public sealed class SettlingPhase : IPhaseHandler
{
    public BaCayPhase Phase => BaCayPhase.Settling;

    public void OnEnter(PhaseContext ctx)
    {
        var round = ctx.Round;

        ctx.Broadcast(Envelope.Push(GameId.BaCay, BaCayCmd.Phase, JsonOpt.Data(new
        {
            phase = nameof(BaCayPhase.Settling),
            endsInMs = (int)ctx.Options.Settling.TotalMilliseconds,
        })));

        var nguoi = round.DangChoi
            .Select(p => new NguoiTrongVan(p.SeatIndex, p.AccountId, p.Hand!))
            .ToList();

        // Ván không phân định được (hoà tới hết trần rút thêm) → bỏ ván.
        // KHÔNG cần hoàn tiền: tiền chưa bao giờ rời ví.
        if (round.GheThang is not { } gheThang || nguoi.Count < 2)
        {
            ctx.Broadcast(Envelope.Push(GameId.BaCay, BaCayCmd.Settle, JsonOpt.Data(new
            {
                pot = 0,
                rake = 0,
                winner = (int?)null,
                bonusJQK = false,
                results = Array.Empty<object>(),
            })));
            return;
        }

        var kq = BaCaySettlement.ChiaTien(nguoi, gheThang, round.TienSan, ctx.Options.RakeRate);

        // Khoản TRỪ của người thua. Bàn ghi sổ theo đúng thứ tự: trừ hết rồi mới cộng,
        // và chỉ cộng đúng số thật sự thu được.
        var thu = nguoi
            .Where(p => p.SeatIndex != gheThang)
            .Select(p => new MoneyMove(
                p.SeatIndex, p.AccountId,
                -round.TienSan * (kq.ThuongJQK ? BaCaySettlement.HeSoThuongJQK : 1),
                kq.ThuongJQK ? "CaoRua thua (J♥Q♥K♥ x3)" : "CaoRua thua"))
            .ToList();

        ctx.Settle(new SettlementRequest(
            round.RoundId, thu, gheThang,
            round.Players[gheThang].AccountId,
            ctx.Options.RakeRate));

        ctx.Broadcast(Envelope.Push(GameId.BaCay, BaCayCmd.Settle, JsonOpt.Data(new
        {
            pot = kq.Pot,
            rake = kq.Phe,
            winner = gheThang,
            bonusJQK = kq.ThuongJQK,
            results = kq.Khoan
                .OrderBy(k => k.SeatIndex)
                .Select(k => new { seat = k.SeatIndex, delta = k.Delta })
                .ToArray(),
        })));
    }

    /// <summary>Chia tiền xong là hết ván. Bàn tự quyết mở ván mới hay ngủ đông.</summary>
    public BaCayPhase? OnExit(PhaseContext ctx) => null;
}
