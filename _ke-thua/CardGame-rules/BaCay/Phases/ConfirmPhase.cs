using CardGame.Contracts;
using CardGame.Contracts.Games;
using CardGame.Server.Games.BaCay.Rules;
using CardGame.Server.Net;

namespace CardGame.Server.Games.BaCay.Phases;

/// <summary>
/// Chốt danh sách vào ván.
///
/// Bàn đã xét điều kiện vào cửa khi mở ván (<c>BaCayTable.MoVanMoi</c>); pha này chỉ công bố
/// kết quả và chặn ván nếu không đủ người.
///
/// KHÔNG thu tiền ở đây — xem <see cref="SettlementRequest"/> để biết vì sao tiền chỉ đi
/// đúng một lần vào cuối ván.
/// </summary>
public sealed class ConfirmPhase : IPhaseHandler
{
    public BaCayPhase Phase => BaCayPhase.Confirm;

    public void OnEnter(PhaseContext ctx)
    {
        var vao = ctx.Round.DangChoi.Select(p => p.SeatIndex).Order().ToArray();

        ctx.Broadcast(Envelope.Push(GameId.BaCay, BaCayCmd.Phase, JsonOpt.Data(new
        {
            phase = nameof(BaCayPhase.Confirm),
            endsInMs = (int)ctx.Options.Confirm.TotalMilliseconds,
            ante = ctx.Round.TienSan,
            seats = vao,
        })));
    }

    public BaCayPhase? OnExit(PhaseContext ctx)
    {
        // Một mình thì không có ai để ăn tiền. Kết thúc ngay, và vì chưa đụng ví lần nào
        // nên không có gì phải hoàn.
        var soNguoi = ctx.Round.DangChoi.Count();
        return soNguoi >= 2 ? BaCayPhase.Dealing : null;
    }
}
