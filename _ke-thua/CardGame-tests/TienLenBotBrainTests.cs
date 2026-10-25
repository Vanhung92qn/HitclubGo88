using CardGame.Server.Bots;
using CardGame.Server.Games.Cards;
using CardGame.Server.Games.TienLen;
using CardGame.Server.Games.TienLen.Rules;
using CardGame.Server.Games.TienLen.State;
using Xunit;
using Xunit.Abstractions;

namespace CardGame.Tests;

/// <summary>
/// THE TIEN LEN BOT BRAIN, PLAYED OUT OFFLINE.
///
/// The brain is a pure function, so entire rounds can be driven through the real rules engine
/// with no socket, no wallet and no clock. That is the only way to know a bot is not doing
/// something stupid BEFORE it sits at a table with real money on it — the same discipline the
/// Lieng brain went through.
///
/// ── WHAT WOULD ACTUALLY HURT ────────────────────────────────────────────────────────────
///   1. An illegal move. It becomes a rejected command on a live table, the bot loses its turn,
///      and the log fills with noise.
///   2. Passing while holding a winning card. Worse than no bot at all: it loses money and it
///      looks broken to whoever is sitting opposite.
///   3. A round that never ends. Before Tien Len had a brain every bot turn ran the full clock;
///      a brain that deadlocks would be a step backwards, not forwards.
///   4. An instant reply. Zero think-time is the clearest possible tell that a seat is a bot.
/// Each of those has a test below.
/// </summary>
public class TienLenBotBrainTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _out = output;

    private static readonly BotPolicy Policy = new();
    private static readonly TienLenBotBrain Brain = new(Policy);

    /// <summary>Build the view the table would hand the brain for this seat, right now.</summary>
    private static BotView View(TienLenRoundState van, int ghe) => new(
        Phase: 1,
        SeatIndex: ghe,
        AccountId: -1000 - ghe,
        Balance: 1_000_000,
        TableBet: 2_000,
        SeatedCount: van.Players.Count,
        HumanCount: 0,
        MyHandPoint: 0,
        MyHandRank: 0,
        ConTrongVan: van.ConBai.Count(),
        DenLuot: van.LuotCua == ghe,
        MyCards: [.. van.Nguoi(ghe)!.Bai.Select(c => c.Ordinal)],
        TableCards: [.. van.LaTrenBan.Select(c => c.Ordinal)]);

    private static TienLenRoundState Deal(int soNguoi, Random rnd)
    {
        var bo = Enumerable.Range(0, 52).OrderBy(_ => rnd.Next()).ToArray();
        var van = new TienLenRoundState { RoundId = 1 };
        for (var i = 0; i < soNguoi; i++)
            van.Players[i] = new TienLenNguoiVan
            {
                Ghe = i,
                AccountId = -1000 - i,
                Bai = [.. bo.Skip(i * 13).Take(13).Select(o => new Card(o))],
            };
        van.MoVongMoi(0);
        return van;
    }

    /// <summary>
    /// 🔴 THE MAIN HARNESS. Bots play complete rounds against each other through the real rules
    /// engine. Every move they make is checked as it is made.
    /// </summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Bots_play_whole_rounds_without_an_illegal_move_or_a_missed_turn(int soNguoi)
    {
        var rnd = new Random(20260924 + soNguoi);
        int soVan = 0, soLuot = 0, soBoLuot = 0, soBoLuotDungLuc = 0;

        for (var lan = 0; lan < 400; lan++)
        {
            var van = Deal(soNguoi, rnd);
            var buoc = 0;

            while (!van.DaChot)
            {
                if (++buoc > 500)
                    Assert.Fail($"Ván KHÔNG KẾT THÚC sau 500 lượt — bot đang khoá lẫn nhau ({soNguoi} người)");

                var ghe = van.LuotCua;
                Assert.NotNull(ghe);

                var view = View(van, ghe!.Value);
                var viec = Brain.Decide(view);

                Assert.NotNull(viec);                                  // it is this seat's turn
                Assert.True(viec!.Value.Delay > TimeSpan.Zero, "bot phải 'nghĩ' > 0 ms");
                soLuot++;

                if (viec.Value.Cmd == 254)
                {
                    // Passing is only acceptable when passing is allowed at all, and it must not
                    // be hiding a legal, non-bomb move the brain simply failed to find.
                    var onTable = van.LaTrenBan.Count == 0
                        ? NuocDi.BanTrong
                        : TienLenLuat.Doc(van.LaTrenBan);

                    Assert.False(onTable.Bo == TienLenBo.Khong,
                        "KHÔNG được bỏ lượt ở vòng tự do — bàn sẽ treo vĩnh viễn");

                    var nuocThuong = TienLenMoveGenerator
                        .Generate(van.Nguoi(ghe.Value)!.Bai, onTable)
                        .Where(m => !TienLenLuat.LaBoChat(TienLenLuat.PhanLoai(m)))
                        .ToList();
                    Assert.True(nuocThuong.Count == 0,
                        $"Bot BỎ LƯỢT trong khi còn {nuocThuong.Count} nước thường đánh được");

                    soBoLuot++;
                    if (TienLenMoveGenerator.Generate(van.Nguoi(ghe.Value)!.Bai, onTable).Count == 0)
                        soBoLuotDungLuc++;

                    var kqBo = TienLenMayVan.BoLuot(van, ghe.Value);
                    Assert.True(kqBo.HopLe, "bỏ lượt bị luật từ chối");
                    continue;
                }

                Assert.Equal(253, viec.Value.Cmd);
                var cs = LayCs(viec.Value.Data);
                Assert.NotNull(cs);
                Assert.NotEmpty(cs!);

                var kq = TienLenMayVan.DanhBai(van, ghe.Value, cs!);
                Assert.True(kq.HopLe,
                    $"Bot đánh một nước KHÔNG HỢP LỆ [{string.Join(" ", cs!)}] — luật từ chối: {kq.TuChoi}");
                Assert.True(kq.DidPlay);
            }

            soVan++;
            // Everyone must be ranked when the round closes, or settlement has nothing to pay on.
            Assert.All(van.Players.Values, p => Assert.True(p.ThuHang > 0, "có người chơi không được xếp hạng"));
        }

        _out.WriteLine($"  {soNguoi} người · {soVan} ván · {soLuot} lượt · {soBoLuot} lần bỏ lượt " +
                       $"({soBoLuotDungLuc} lần vì thật sự hết nước) · {soLuot / (double)soVan:F1} lượt/ván");
        Assert.Equal(400, soVan);
    }

    /// <summary>
    /// A bomb is for a two or another bomb. Against an ordinary card the bot must answer with
    /// the smallest thing that wins and leave the set intact.
    ///
    /// The first version of this test expected a PASS here, which was simply wrong: holding four
    /// sevens also means holding four single sevens, and playing one of them is the correct move.
    /// The brain was right and the test was not — worth recording, because "the bot did something
    /// I did not expect" is not the same as "the bot did something wrong".
    /// </summary>
    [Fact]
    public void Answers_an_ordinary_card_with_one_card_and_keeps_the_set_intact()
    {
        var hand = Enumerable.Range(0, 4).Select(s => new Card((7 - 1) * 4 + s)).ToList();
        var six = new Card((6 - 1) * 4 + 3);

        var viec = Brain.Decide(TayVaBan(hand, [six]));

        Assert.NotNull(viec);
        Assert.Equal(253, viec!.Value.Cmd);
        Assert.Single(LayCs(viec.Value.Data)!);      // one seven, not the four-of-a-kind
        _out.WriteLine("  bàn 6♥, tay tứ quý 7 → bot đánh MỘT lá 7, giữ nguyên tứ quý");
    }

    /// <summary>
    /// The real bomb-hoarding case: the set is the ONLY move available. A three cannot beat a
    /// six as a single, so four threes leave nothing to answer with — and four-of-a-kind only
    /// bombs a two, never an ordinary card. The bot must pass rather than break the set for
    /// nothing.
    /// </summary>
    [Fact]
    public void Passes_rather_than_break_a_set_it_cannot_win_with()
    {
        var hand = Enumerable.Range(0, 4).Select(s => new Card((3 - 1) * 4 + s)).ToList();
        var six = new Card((6 - 1) * 4 + 3);

        var viec = Brain.Decide(TayVaBan(hand, [six]));

        Assert.NotNull(viec);
        Assert.Equal(254, viec!.Value.Cmd);
        _out.WriteLine("  bàn 6♥, tay tứ quý 3 → bot BỎ LƯỢT, giữ nguyên bộ");
    }

    /// <summary>…but it does spend one on a two, which is exactly what bombs exist for.</summary>
    [Fact]
    public void Does_spend_a_bomb_on_a_two()
    {
        var hand = Enumerable.Range(0, 4).Select(s => new Card((7 - 1) * 4 + s)).ToList();
        var two = new Card((2 - 1) * 4 + 3);    // 2♥ — the strongest single in the game

        var view = TayVaBan(hand, [two]);
        var viec = Brain.Decide(view);

        Assert.NotNull(viec);
        Assert.Equal(253, viec!.Value.Cmd);
        Assert.Equal(4, LayCs(viec.Value.Data)!.Length);
        _out.WriteLine("  bàn 2♥, tay tứ quý 7 → bot CHẶT");
    }

    /// <summary>A free lead must never open with a two while ordinary cards remain.</summary>
    [Fact]
    public void Does_not_lead_with_a_two_while_cheaper_cards_remain()
    {
        var hand = new List<Card>
        {
            new((2 - 1) * 4 + 3),   // 2♥
            new((5 - 1) * 4 + 0),   // 5♠
            new((9 - 1) * 4 + 1),   // 9♣
        };

        var viec = Brain.Decide(TayVaBan(hand, []));

        Assert.NotNull(viec);
        Assert.Equal(253, viec!.Value.Cmd);
        var cs = LayCs(viec.Value.Data)!;
        Assert.DoesNotContain(cs, o => TienLenLuat.LaHeo(new Card(o)));
        _out.WriteLine($"  vòng tự do, tay có heo → bot dẫn [{string.Join(" ", cs)}], không đụng heo");
    }

    /// <summary>The brain must stay silent for seats that are not to act.</summary>
    [Fact]
    public void Says_nothing_when_it_is_not_this_seats_turn()
    {
        var view = TayVaBan([new Card(20)], []) with { DenLuot = false };
        Assert.Null(Brain.Decide(view));
    }

    private static BotView TayVaBan(IReadOnlyList<Card> hand, IReadOnlyList<Card> table) => new(
        Phase: 1, SeatIndex: 0, AccountId: -1, Balance: 1_000_000, TableBet: 2_000,
        SeatedCount: 2, HumanCount: 1, MyHandPoint: 0, MyHandRank: 0,
        ConTrongVan: 2, DenLuot: true,
        MyCards: [.. hand.Select(c => c.Ordinal)],
        TableCards: [.. table.Select(c => c.Ordinal)]);

    private static int[]? LayCs(object? data) =>
        data?.GetType().GetProperty("cs")?.GetValue(data) as int[];
}
