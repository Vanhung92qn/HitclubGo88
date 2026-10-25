using CardGame.Contracts;
using CardGame.Contracts.Games;
using CardGame.Server.Games.BaCay.Rules;
using CardGame.Server.Net;

namespace CardGame.Server.Games.BaCay.Phases;

/// <summary>
/// Lật ngửa toàn bàn và phân định ai cao nhất.
///
/// Đây là chỗ DUY NHẤT bài người khác được phép lộ mặt. Trước pha này, mọi bản tin chỉ
/// mang số lá.
/// </summary>
public sealed class ShowdownPhase : IPhaseHandler
{
    public BaCayPhase Phase => BaCayPhase.Showdown;

    public void OnEnter(PhaseContext ctx)
    {
        var round = ctx.Round;

        ctx.Broadcast(Envelope.Push(GameId.BaCay, BaCayCmd.Showdown, JsonOpt.Data(new
        {
            hands = round.DangChoi
                .OrderBy(p => p.SeatIndex)
                .Select(p => new
                {
                    seat = p.SeatIndex,
                    cards = p.Hand!.Cards.Select(c => c.Ordinal).ToArray(),
                    point = p.Hand.Diem,
                    baTay = p.Hand.Rank == HandRank.BaTay,
                    jqkCo = p.Hand.LaJQKCo,
                })
                .ToArray(),
        })));

        ctx.Broadcast(Envelope.Push(GameId.BaCay, BaCayCmd.Phase, JsonOpt.Data(new
        {
            phase = nameof(BaCayPhase.Showdown),
            endsInMs = (int)ctx.Options.Showdown.TotalMilliseconds,
        })));
    }

    public BaCayPhase? OnExit(PhaseContext ctx)
    {
        var round = ctx.Round;
        var nguoi = round.DangChoi
            .Select(p => new NguoiTrongVan(p.SeatIndex, p.AccountId, p.Hand!))
            .ToList();

        var dinh = BaCaySettlement.TimCaoNhat(nguoi);

        if (dinh.Count == 1)
        {
            round.GheThang = dinh[0];
            return BaCayPhase.Settling;
        }

        // Hoà ở đỉnh: luật Cào Rùa bắt rút thêm lá để phân định, KHÔNG chia đôi nồi.
        round.DangHoa.Clear();
        round.DangHoa.AddRange(dinh);
        return BaCayPhase.Extratime;
    }
}
