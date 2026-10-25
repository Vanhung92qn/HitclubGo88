using CardGame.Contracts;
using CardGame.Contracts.Games;
using CardGame.Server.Games.BaCay.Rules;
using CardGame.Server.Net;

namespace CardGame.Server.Games.BaCay.Phases;

/// <summary>
/// Chia 3 lá cho mỗi người đang trong ván.
///
/// 🔒 Bản tin chia bài là bản tin RIÊNG cho từng người: mỗi người chỉ thấy bài của chính mình,
/// bài người khác chỉ lộ SỐ LÁ. Gửi nhầm ở đây là lộ bài cả bàn, và client "hứa không hiển thị"
/// không phải là một cơ chế bảo vệ.
/// </summary>
public sealed class DealingPhase : IPhaseHandler
{
    public BaCayPhase Phase => BaCayPhase.Dealing;

    public void OnEnter(PhaseContext ctx)
    {
        var deck = ((BaCayTable)ctx.Table).Deck;
        var nhanBai = ctx.Round.DangChoi.OrderBy(p => p.SeatIndex).ToList();

        foreach (var p in nhanBai)
        {
            p.Hand = new BaCayHand(deck.Draw(), deck.Draw(), deck.Draw());
            p.SoLaDaLat = 0;
        }

        foreach (var p in nhanBai)
        {
            var seat = ctx.SeatAt(p.SeatIndex);
            if (seat.Conn is null) continue;   // bot không có socket

            ctx.SendTo(seat, Envelope.Push(GameId.BaCay, BaCayCmd.Deal, JsonOpt.Data(new
            {
                myCards = p.Hand!.Cards.Select(c => c.Ordinal).ToArray(),
                othersCardCount = nhanBai
                    .Where(o => o.SeatIndex != p.SeatIndex)
                    .ToDictionary(o => o.SeatIndex.ToString(), _ => 3),
                ante = ctx.Round.TienSan,
            })));
        }

        ctx.Broadcast(Envelope.Push(GameId.BaCay, BaCayCmd.Phase, JsonOpt.Data(new
        {
            phase = nameof(BaCayPhase.Dealing),
            endsInMs = (int)ctx.Options.Dealing.TotalMilliseconds,
        })));
    }

    public BaCayPhase? OnExit(PhaseContext ctx) => BaCayPhase.Flipping;
}
