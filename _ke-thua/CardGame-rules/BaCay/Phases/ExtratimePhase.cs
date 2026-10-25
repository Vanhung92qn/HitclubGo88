using CardGame.Contracts;
using CardGame.Contracts.Games;
using CardGame.Server.Games.BaCay.Rules;
using CardGame.Server.Games.BaCay.State;
using CardGame.Server.Net;

namespace CardGame.Server.Games.BaCay.Phases;

/// <summary>
/// Phân định hoà bằng cách rút thêm một lá — luật Cào Rùa của Go88.
///
/// Pha này chỉ chạy KHI CẦN, và có thể chạy nhiều vòng liên tiếp nếu lá rút thêm vẫn hoà.
/// Đây là thứ biến thể cũ không có: bản cũ so tiếp bằng "lá lớn nhất trong bài", một luật
/// ngầm mà người chơi không nhìn thấy. Rút thêm lá thì ai cũng thấy được vì sao mình thua.
///
/// Độ lớn lá rút thêm: <c>K = Q = J = 10 &lt; A &lt; 2 &lt; … &lt; 9</c> — chính là ĐIỂM của lá,
/// xem <see cref="BaCayHand.DiemLaRutThem"/>.
/// </summary>
public sealed class ExtratimePhase : IPhaseHandler
{
    public BaCayPhase Phase => BaCayPhase.Extratime;

    public void OnEnter(PhaseContext ctx)
    {
        var round = ctx.Round;
        var deck = ((BaCayTable)ctx.Table).Deck;

        round.VongRutThem++;

        var rut = new List<object>(round.DangHoa.Count);

        foreach (var seat in round.DangHoa.Order())
        {
            var p = round.Players[seat];
            var la = deck.Draw();
            p.LaRutThem = la;

            rut.Add(new
            {
                seat,
                card = la.Ordinal,
                value = BaCayHand.DiemLaRutThem(la),
            });
        }

        ctx.Broadcast(Envelope.Push(GameId.BaCay, BaCayCmd.Extratime, JsonOpt.Data(new
        {
            round = round.VongRutThem,
            draws = rut,
        })));

        ctx.Broadcast(Envelope.Push(GameId.BaCay, BaCayCmd.Phase, JsonOpt.Data(new
        {
            phase = nameof(BaCayPhase.Extratime),
            endsInMs = (int)ctx.Options.Extratime.TotalMilliseconds,
        })));
    }

    public BaCayPhase? OnExit(PhaseContext ctx)
    {
        var round = ctx.Round;

        var cao = round.DangHoa
            .Select(s => (Seat: s, Diem: BaCayHand.DiemLaRutThem(round.Players[s].LaRutThem!.Value)))
            .GroupBy(x => x.Diem)
            .OrderByDescending(g => g.Key)
            .First()
            .Select(x => x.Seat)
            .ToList();

        if (cao.Count == 1)
        {
            round.GheThang = cao[0];
            return BaCayPhase.Settling;
        }

        // Vẫn hoà. Thu hẹp danh sách rồi rút tiếp — nhưng có trần, vì bộ bài hữu hạn.
        round.DangHoa.Clear();
        round.DangHoa.AddRange(cao);

        if (round.VongRutThem < BaCayRoundState.VongRutThemToiDa)
        {
            return BaCayPhase.Extratime;
        }

        // Hết trần mà vẫn hoà: bỏ ván, KHÔNG chọn bừa một người thắng.
        // Không ai mất gì vì tiền chưa bao giờ rời ví — xem SettlementRequest.
        round.GheThang = null;
        return BaCayPhase.Settling;
    }
}
