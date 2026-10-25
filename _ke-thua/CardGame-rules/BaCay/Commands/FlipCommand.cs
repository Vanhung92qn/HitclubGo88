using CardGame.Contracts;
using CardGame.Contracts.Games;
using CardGame.Server.Net;

namespace CardGame.Server.Games.BaCay.Commands;

/// <summary>
/// Lật bài của chính mình. <c>d = { all }</c> — <c>all = true</c> thì lật sạch một lần.
///
/// Hành động DUY NHẤT của người chơi trong cả ván Cào Rùa, và nó <b>không đụng tiền</b>:
/// bài đã chia xong và cố định từ pha trước, lật chỉ là mở ra xem. Nên lệnh này KHÔNG cần
/// khoá chống trùng — gửi lại mười lần cũng chỉ ra đúng ba lá ấy.
/// </summary>
public sealed class FlipCommand : IBaCayCommand
{
    public int Cmd => BaCayCmd.Flip;

    /// <summary>Không — lật bài không chuyển một đồng nào.</summary>
    public bool IsMoney => false;

    public Task<Envelope> ExecuteAsync(BaCayCommandContext ctx, CancellationToken ct)
    {
        var table = ctx.Table;
        var round = table.Round;

        if (round is null || table.Phase != (int)BaCayPhase.Flipping)
        {
            return Task.FromResult(ctx.Fail(Err.WrongPhase));
        }

        if (!round.Players.TryGetValue(ctx.Seat.Index, out var me) || !me.DaTraTienSan)
        {
            return Task.FromResult(ctx.Fail(Err.NotInRoom));
        }

        if (me.SoLaDaLat >= 3)
        {
            return Task.FromResult(ctx.Fail(Err.InvalidAction));
        }

        me.SoLaDaLat = ctx.Bool("all") ? 3 : me.SoLaDaLat + 1;

        // Chỉ báo SỐ LÁ, tuyệt đối không kèm mặt bài: bài người khác chỉ lộ ở pha Showdown.
        table.BroadcastToTable(Envelope.Push(GameId.BaCay, BaCayCmd.Flipped, JsonOpt.Data(new
        {
            seat = ctx.Seat.Index,
            count = me.SoLaDaLat,
        })));

        return Task.FromResult(ctx.Ok());
    }
}
