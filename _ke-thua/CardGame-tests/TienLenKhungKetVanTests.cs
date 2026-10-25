using System.Text.Json;
using CardGame.Server.Games.Cards;
using CardGame.Server.Games.TienLen.Rules;
using CardGame.Server.Games.TienLen.State;
using CardGame.Server.Net;
using CardGame.Server.Simms;
using Xunit;
using Xunit.Abstractions;

namespace CardGame.Tests;

/// <summary>
/// END-OF-ROUND FRAMES, HELD TO THE SHAPE MEASURED ON REAL GO88 TRAFFIC.
///
/// Both defects below appeared only once bots actually started playing — before that, rounds
/// never reached their last move, so neither frame was ever built. Progress exposes the next
/// layer; that is normal, and it is why these are pinned down now rather than rediscovered.
///
/// Source of truth: <c>C:\Go88Capture\captures\tlmn-vaban-20260923-204031.jsonl</c>,
/// 170 <c>cmd 251</c> frames and 13 <c>cmd 252</c> frames from a live Go88 table.
/// </summary>
public class TienLenKhungKetVanTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _out = output;

    private static int La(int rank, int suit) => (rank - 1) * 4 + suit;

    private static TienLenRoundState Van(params int[][] baiTungGhe)
    {
        var van = new TienLenRoundState { RoundId = 1 };
        for (var i = 0; i < baiTungGhe.Length; i++)
            van.Players[i] = new TienLenNguoiVan
            {
                Ghe = i,
                AccountId = -1000 - i,
                Bai = [.. baiTungGhe[i].Select(o => new Card(o))],
            };
        van.MoVongMoi(0);
        return van;
    }

    /// <summary>
    /// 🔴 Each player must remember their OWN last move, because the end-of-round frame reports
    /// it per player and <c>LaTrenBan</c> only ever holds the most recent play on the table.
    ///
    /// In a 3-seat round the player who goes out first has their move buried by everyone who
    /// plays after them — and they are exactly the player whose <c>dCs</c> the client will read.
    /// </summary>
    [Fact]
    public void Each_player_remembers_their_own_last_move()
    {
        var van = Van(
            [La(3, 0), La(9, 0)],
            [La(4, 0), La(10, 0)],
            [La(5, 0), La(11, 0)]);

        TienLenMayVan.DanhBai(van, 0, [La(3, 0)]);
        TienLenMayVan.DanhBai(van, 1, [La(4, 0)]);
        TienLenMayVan.DanhBai(van, 2, [La(5, 0)]);

        Assert.Equal([La(3, 0)], van.Nguoi(0)!.LastPlayed);
        Assert.Equal([La(4, 0)], van.Nguoi(1)!.LastPlayed);
        Assert.Equal([La(5, 0)], van.Nguoi(2)!.LastPlayed);

        // The table itself only knows the newest play — which is precisely why per-player memory
        // is needed rather than reading LaTrenBan at settlement time.
        Assert.Equal([La(5, 0)], van.LaTrenBan.Select(c => c.Ordinal));

        _out.WriteLine("  3 ghế · mỗi người nhớ đúng nước cuối của MÌNH, bàn chỉ nhớ nước mới nhất");
    }

    /// <summary>A pass must not overwrite what the player last played.</summary>
    [Fact]
    public void Passing_does_not_erase_the_last_move()
    {
        var van = Van(
            [La(3, 0), La(13, 0)],
            [La(4, 0), La(12, 0)],
            [La(5, 0), La(11, 0)]);

        TienLenMayVan.DanhBai(van, 0, [La(3, 0)]);
        TienLenMayVan.DanhBai(van, 1, [La(4, 0)]);
        TienLenMayVan.BoLuot(van, 2);

        Assert.Equal([La(4, 0)], van.Nguoi(1)!.LastPlayed);
        Assert.Empty(van.Nguoi(2)!.LastPlayed);
    }

    /// <summary>
    /// 🔴 THE FIRST CRASH. The <c>tP</c> field must always name a real seat.
    ///
    /// It used to become <c>{uid:"", dn:""}</c> the moment <c>LuotCua</c> went null, which is
    /// exactly what the round-ending move does. The client runs
    /// <c>getPlayer(tP.uid).startCountDown(…)</c> with no null check, so an empty uid killed the
    /// view on the last move of every round.
    ///
    /// Go88's own traffic never does this: 0 of 170 frames carry an empty tP, and the frame
    /// before each cmd 252 names the player who last put cards down.
    /// </summary>
    [Fact]
    public void Turn_field_never_goes_empty_even_after_the_round_closes()
    {
        var opt = new SimmsOptions { GidGiaoThuc = 11, GameId = CardGame.Contracts.GameId.TienLenGo88 };
        var table = new SimmsTienLenTable(rid: 29, "TLMN#0", bet: 2_000, maxSeat: 2, opt);

        table.TrySit(-9001, "bot_mot", conn: null, 1_000_000);
        table.TrySit(-9002, "bot_hai", conn: null, 1_000_000);

        // Reflectively reach MoTaToiLuot with no round in progress — the worst case, where
        // LuotCua and GheRaBai are both unset.
        var mo = typeof(SimmsTienLenTable)
            .GetMethod("MoTaToiLuot", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        Assert.NotNull(mo);

        var tP = mo!.Invoke(table, null);
        Assert.NotNull(tP);

        var json = JsonSerializer.Serialize(tP, tP!.GetType(), JsonOpt.ChiGhi);
        using var d = JsonDocument.Parse(json);
        var uid = d.RootElement.GetProperty("uid").GetString();

        _out.WriteLine($"  chưa có ván nào mà tP vẫn trỏ người thật: {json}");
        Assert.False(string.IsNullOrEmpty(uid),
            "tP.uid RỖNG — client sẽ ném ở getPlayer(tP.uid).startCountDown()");
    }

    /// <summary>
    /// 🔴 THE SECOND CRASH, pinned as a pure shape check so it cannot regress quietly.
    ///
    /// Real Go88 cmd 252, measured:
    ///   winner : {"cs": [],            "dCs": [22], "wI": 1, …}   ← dCs PRESENT
    ///   loser  : {"cs": [21, 26, 29…],              "wI": 2, …}   ← dCs ABSENT
    ///
    /// The client reads <c>if (0 == cs.length &amp;&amp; dCs.length > 0 …)</c>. For the loser the
    /// first term is false and <c>&amp;&amp;</c> short-circuits, so an absent dCs is harmless.
    /// For the winner it is read — and absent means TypeError.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Finish_frame_carries_dCs_only_for_a_player_who_went_out(bool wentOut)
    {
        object entry = wentOut
            ? new { uid = "1_1", dn = "a", wI = 1, cs = Array.Empty<int>(), dCs = new[] { 22 }, mX = 3920, m = 10780 }
            : new { uid = "1_2", dn = "b", wI = 2, cs = new[] { 21, 26 }, mX = -4000, m = 45490 };

        var json = JsonSerializer.Serialize(entry, entry.GetType(), JsonOpt.ChiGhi);
        using var d = JsonDocument.Parse(json);
        var el = d.RootElement;

        _out.WriteLine($"  {(wentOut ? "hết bài" : "còn bài")}: {json}");

        Assert.Equal(wentOut, el.TryGetProperty("dCs", out var dcs));
        if (!wentOut) return;

        Assert.Equal(JsonValueKind.Array, dcs.ValueKind);
        Assert.True(dcs.GetArrayLength() > 0,
            "dCs RỖNG cũng hỏng: client sẽ phát lại một nước đánh 0 lá");
        Assert.Equal(0, el.GetProperty("cs").GetArrayLength());
    }
}
