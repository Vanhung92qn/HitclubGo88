using CardGame.Contracts;
using CardGame.Contracts.Games;
using CardGame.Server.Net;

namespace CardGame.Server.Games.BaCay.Phases;

/// <summary>
/// Nắn bài — cửa duy nhất người chơi được thao tác trong cả ván.
///
/// Lật hay không lật KHÔNG đổi kết quả một chút nào: bài đã chia xong ở pha trước và đã cố
/// định. Pha này tồn tại thuần tuý vì cảm giác chơi. Hết giờ, server lật hộ những ai chưa lật
/// để ván không bị treo bởi một người bỏ đi giữa chừng.
/// </summary>
public sealed class FlippingPhase : IPhaseHandler
{
    public BaCayPhase Phase => BaCayPhase.Flipping;

    public void OnEnter(PhaseContext ctx)
    {
        ctx.Broadcast(Envelope.Push(GameId.BaCay, BaCayCmd.Phase, JsonOpt.Data(new
        {
            phase = nameof(BaCayPhase.Flipping),
            endsInMs = (int)ctx.Options.Flipping.TotalMilliseconds,
        })));
    }

    public BaCayPhase? OnExit(PhaseContext ctx)
    {
        foreach (var p in ctx.Round.DangChoi)
        {
            p.SoLaDaLat = 3;
        }

        return BaCayPhase.Showdown;
    }
}
