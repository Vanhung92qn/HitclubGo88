using CardGame.Contracts;
using CardGame.Server.SoCai;
using CardGame.Contracts.Games;
using CardGame.Server.Games.BaCay.Commands;
using CardGame.Server.Games.BaCay.Phases;
using CardGame.Server.Games.BaCay.Rules;
using CardGame.Server.Games.BaCay.State;
using CardGame.Server.Net;
using CardGame.Server.Table;
using CardGame.Server.Wallet;

namespace CardGame.Server.Games.BaCay;

/// <summary>
/// Điểm cắm Ba Cây vào khung. Trách nhiệm DUY NHẤT: định tuyến lệnh tới đúng handler,
/// và mở bàn khi cần.
///
/// Không có một dòng luật game nào ở đây — đó là cả điểm của việc tách module.
/// Thêm Liêng chỉ là thêm một lớp tương tự; khung không đổi.
/// </summary>
public sealed class BaCayModule : IGameModule
{
    private readonly IReadOnlyDictionary<int, IBaCayCommand> _commands;
    private readonly TableRegistry _tables;
    private readonly IWallet _wallet;
    private readonly SoCaiVan _soCai;
    private readonly BaCayTableOptions _defaults;
    private readonly ILoggerFactory _lf;
    private readonly ILogger<BaCayModule> _log;

    public BaCayModule(
        IEnumerable<IBaCayCommand> commands,
        TableRegistry tables,
        IWallet wallet,
        SoCaiVan soCai,
        BaCayTableOptions defaults,
        ILoggerFactory lf)
    {
        _commands = commands.ToDictionary(c => c.Cmd);
        _tables = tables;
        _wallet = wallet;
        _soCai = soCai;
        // Nhịp pha lấy từ DI thay vì hardcode: chỉnh tốc độ game không phải build lại,
        // và test chạy được một ván trọn vẹn trong vài trăm mili giây.
        _defaults = defaults;
        _lf = lf;
        _log = lf.CreateLogger<BaCayModule>();
    }

    public int GameId => Contracts.GameId.BaCay;
    public string Name => Contracts.GameId.Name(Contracts.GameId.BaCay);

    /// <summary>Cào Rùa 9 ghế — theo Go88, server đẩy xuống chứ client KHÔNG hardcode.</summary>
    public int DefaultMaxSeat => 9;

    public bool IsMoneyCommand(int cmd) =>
        _commands.TryGetValue(cmd, out var c) && c.IsMoney;

    public async Task<Envelope> HandleAsync(GameContext ctx, Envelope env, CancellationToken ct)
    {
        if (!_tables.TryGet(ctx.RoomId, out var t) || t is not BaCayTable table)
        {
            return Envelope.Fail(env.I, (int)MsgRes.Extension, Err.NotInRoom, GameId, env.C);
        }

        var seat = table.SeatOf(ctx.UserId);
        if (seat is null)
        {
            return Envelope.Fail(env.I, (int)MsgRes.Extension, Err.NotInRoom, GameId, env.C);
        }

        if (!_commands.TryGetValue(env.C, out var cmd))
        {
            return Envelope.Fail(env.I, (int)MsgRes.Extension, Err.BadMessage, GameId, env.C);
        }

        return await cmd.ExecuteAsync(new BaCayCommandContext(table, seat, env), ct);
    }

    /// <summary>Tầng sảnh gọi qua đây khi cần mở bàn mới.</summary>
    GameTable IGameModule.CreateTable(long bet, string? password) => CreateTable(bet, null, password);

    /// <summary>
    /// Ảnh chụp đầy đủ cho MỘT người. Gửi lúc vào bàn và lúc <c>RESYNC</c> — đúng hai chỗ
    /// được phép gửi trạng thái đầy đủ (PROTOCOL.md §3).
    ///
    /// 🔒 Nội dung KHÁC NHAU theo người nhận: <c>myCards</c> chỉ của chính họ, bài người khác
    /// chỉ đếm số lá. Gửi nhầm ở đây là lộ bài cả bàn.
    /// </summary>
    public object BuildSnapshot(GameTable table, long forAccountId)
    {
        var t = (BaCayTable)table;
        var round = t.Round;
        var me = round?.Players.Values.FirstOrDefault(p => p.AccountId == forAccountId);

        // 🔒 CHỐT LỘ BÀI — một chỗ duy nhất quyết định, không rải ra từng trường.
        //
        // Bài người khác chỉ công khai từ pha Showdown trở đi. Trước đó, ảnh chụp chỉ
        // được mang SỐ LÁ. Viết thành một biến có tên rõ ràng thay vì lặp lại điều kiện
        // ở bốn chỗ: lặp bốn lần là bốn cơ hội để lần sau sửa sót một chỗ, và sót ở đây
        // thì không ai thấy cho tới khi có người nhìn vào gói tin.
        var pha = (BaCayPhase)t.Phase;
        var daLoBai = pha is BaCayPhase.Showdown or BaCayPhase.Extratime or BaCayPhase.Settling;

        return new
        {
            rid = t.Rid,
            g = GameId,
            bet = t.Bet,
            ante = t.Bet,
            maxSeat = t.Seats.Length,
            phase = ((BaCayPhase)t.Phase).ToString(),
            endsInMs = t.PhaseEndsAt is { } het
                ? Math.Max(0, (int)(het - DateTime.UtcNow).TotalMilliseconds)
                : 0,
            mySeat = t.SeatOf(forAccountId)?.Index ?? -1,
            seats = t.Seats.Where(s => !s.IsEmpty).Select(s =>
            {
                var p = round?.Players.GetValueOrDefault(s.Index);
                return new
                {
                    seat = s.Index,
                    uid = s.AccountId,
                    name = s.NickName,
                    balance = s.Balance,
                    inRound = p?.DaTraTienSan ?? false,
                    // Số lá thôi. Nội dung bài người khác chỉ lộ từ pha Showdown.
                    cards = p?.Hand is null ? 0 : 3,

                    // Đã lật mấy lá. Thiếu con số này thì người nối lại giữa pha nắn bài
                    // thấy cả bàn úp sạch, kể cả những người đã lật xong từ lâu.
                    flipped = p?.SoLaDaLat ?? 0,

                    // 🔒 Bài người khác CHỈ kèm từ pha Showdown trở đi. Trước đó là null —
                    // không phải mảng rỗng, để bên nhận không nhầm "đã lộ, mà rỗng".
                    hand = daLoBai ? p?.Hand?.Cards.Select(c => c.Ordinal).ToArray() : null,
                    point = daLoBai ? p?.Hand?.Diem : null,
                    baTay = daLoBai && p?.Hand?.Rank == HandRank.BaTay,

                    // Lá rút thêm lúc hoà cũng là thông tin công khai ngay khi rút.
                    extra = p?.LaRutThem?.Ordinal,
                };
            }).ToArray(),
            myCards = me?.Hand?.Cards.Select(c => c.Ordinal).ToArray() ?? [],
            winner = round?.GheThang,
            extraRound = round?.VongRutThem ?? 0,
        };
    }

    /// <summary>Mở một bàn Ba Cây mới và đăng ký vào sổ sảnh.</summary>
    public BaCayTable CreateTable(long bet, BaCayTableOptions? options = null, string? password = null)
    {
        var opt = options ?? _defaults;
        var rid = _tables.NextRid();

        var table = new BaCayTable(
            rid, bet, DefaultMaxSeat, opt,
            PhaseHandlers(),
            req => _soCai.GhiNen(GameId, req, rid),
            _lf.CreateLogger<BaCayTable>())
        {
            // Điều kiện VÀO CỬA sảnh, không phải tiền chuyển lên bàn — xem PROTOCOL.md §13.2.
            // Riêng điều kiện vào TỪNG VÁN chặt hơn và do bàn tự xét: BaCaySettlement.MucBaoDam.
            MinBuyIn = bet * 20,
            MaxBuyIn = 0,
            Password = password,
        };

        _tables.Add(table);
        _log.LogInformation("Mở bàn Ba Cây {Rid}, mức cược {Bet}", rid, bet);
        return table;
    }

    /// <summary>Bộ pha của Ba Cây. Thêm/bớt pha chỉ sửa đúng danh sách này.</summary>
    private static IEnumerable<IPhaseHandler> PhaseHandlers() =>
    [
        new ConfirmPhase(),
        new DealingPhase(),
        new FlippingPhase(),
        new ShowdownPhase(),
        new ExtratimePhase(),
        new SettlingPhase(),
    ];
}
