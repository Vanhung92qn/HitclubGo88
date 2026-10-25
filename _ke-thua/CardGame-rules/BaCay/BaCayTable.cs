using CardGame.Contracts.Games;
using CardGame.Server.SoCai;
using CardGame.Server.Games.BaCay.Phases;
using CardGame.Server.Games.BaCay.Rules;
using CardGame.Server.Games.BaCay.State;
using CardGame.Server.Net;
using CardGame.Server.Table;
using CardGame.Server.Games.Cards;

namespace CardGame.Server.Games.BaCay;

/// <summary>
/// Bàn Cào Rùa. Trách nhiệm DUY NHẤT: điều phối máy pha và giữ trạng thái ván.
///
/// Cố ý KHÔNG chứa: luật bài (ở <c>Rules/</c>), logic từng pha (ở <c>Phases/</c>),
/// xử lý lệnh (ở <c>Commands/</c>), truy cập ví (ở <c>Wallet/</c>).
/// Engine cũ dồn tất cả vào <c>BienGameLoop</c> — 2.000 dòng, sửa một chỗ là run cả sáu chỗ.
/// </summary>
public sealed class BaCayTable : GameTable
{
    private readonly IReadOnlyDictionary<BaCayPhase, IPhaseHandler> _phases;
    private readonly BaCayTableOptions _options;
    private readonly Action<SettlementRequest> _onSettle;
    private readonly ILogger _log;
    private readonly Deck _deck = new();

    private long _nextRoundId;

    public BaCayRoundState? Round { get; private set; }

    /// <summary>Bộ bài của ván hiện tại. Chỉ các pha trong bàn này được rút.</summary>
    internal Deck Deck => _deck;

    public BaCayTable(
        long rid, long bet, int maxSeat,
        BaCayTableOptions options,
        IEnumerable<IPhaseHandler> phases,
        Action<SettlementRequest> onSettle,
        ILogger log)
        : base(rid, Contracts.GameId.BaCay, bet, maxSeat)
    {
        _options = options;
        _phases = phases.ToDictionary(p => p.Phase);
        _onSettle = onSettle;
        _log = log;
        Phase = (int)BaCayPhase.Waiting;
    }

    // ── Vòng đời ───────────────────────────────────────────────────────────

    protected override void OnWake()
    {
        // Người thật đầu tiên vừa ngồi xuống bàn đang ngủ.
        // PROTOCOL.md §12 đòi mở ván trong ≤2 giây — đặt hẹn ngắn rồi vào ván.
        _log.LogInformation("Bàn {Rid} thức dậy", Rid);
        Phase = (int)BaCayPhase.Waiting;
        PhaseEndsAt = DateTime.UtcNow + _options.WakeDelay;
    }

    protected override void OnSleep()
    {
        // Người thật cuối cùng đã rời. Dừng mọi đồng hồ; bot ở nguyên ghế để sảnh
        // vẫn thấy bàn có người, nhưng KHÔNG chạy thêm ván nào nữa.
        //
        // Bỏ ván đang dở ở đây KHÔNG mất tiền của ai: tiền chỉ đi ở pha chia tiền,
        // mà pha đó chưa tới. Xem SettlementRequest.
        _log.LogInformation("Bàn {Rid} ngủ đông ({Bots} bot còn ngồi)", Rid, SeatedCount);
        Phase = (int)BaCayPhase.Waiting;
        PhaseEndsAt = null;
        Round = null;
    }

    public override void Tick(DateTime now)
    {
        // Ticker đã lọc bàn ngủ đông, nhưng giữ chốt này để lớp bàn tự đứng vững
        // kể cả khi có người gọi Tick từ chỗ khác (vd test).
        if (IsDormant || PhaseEndsAt is null || now < PhaseEndsAt) return;

        var hienTai = (BaCayPhase)Phase;

        // Pha "chờ" không có handler — nó chỉ là khoảng lặng giữa hai ván.
        var tiepTheo = hienTai == BaCayPhase.Waiting
            ? BaCayPhase.Confirm
            : _phases.TryGetValue(hienTai, out var h) ? h.OnExit(NewContext()) : null;

        if (tiepTheo is null)
        {
            KetThucVan();
            return;
        }

        VaoPha(tiepTheo.Value);
    }

    // ── Máy pha ────────────────────────────────────────────────────────────

    private void VaoPha(BaCayPhase phase)
    {
        if (phase == BaCayPhase.Confirm) MoVanMoi();

        Phase = (int)phase;
        PhaseEndsAt = DateTime.UtcNow + _options.DurationOf(phase);

        if (_phases.TryGetValue(phase, out var handler))
        {
            handler.OnEnter(NewContext());
        }
    }

    private void MoVanMoi()
    {
        var id = Interlocked.Increment(ref _nextRoundId);

        // Chốt mức cược lúc mở ván: đổi mức cược giữa chừng không được ảnh hưởng ván đang chạy.
        Round = new BaCayRoundState { RoundId = id, TienSan = Bet };
        _deck.Shuffle();

        var baoDam = BaCaySettlement.MucBaoDam(Bet);

        foreach (var s in Seats.Where(s => !s.IsEmpty))
        {
            var p = new BaCayPlayerRound
            {
                SeatIndex = s.Index,
                AccountId = s.AccountId,

                // 🔴 Điều kiện vào ván đọc SỐ DƯ ĐANG CÓ TRONG BỘ NHỚ GHẾ, không chạm DB.
                // Người không đủ bảo đảm thì ngồi xem ván này — KHÔNG được chia bài, và
                // cũng không mất gì, vì tiền chỉ đi ở pha chia tiền.
                DaTraTienSan = s.Balance >= baoDam,
            };

            Round.Players[s.Index] = p;
            s.InRound = p.DaTraTienSan;
        }
    }

    private void KetThucVan()
    {
        Round = null;

        if (IsDormant)
        {
            // Vừa mất người thật cuối cùng ngay lúc ván xong → ngủ, không mở ván mới.
            PhaseEndsAt = null;
            return;
        }

        Phase = (int)BaCayPhase.Waiting;
        PhaseEndsAt = DateTime.UtcNow + _options.WakeDelay;
    }

    private PhaseContext NewContext() =>
        new(this, Round!, _options, BroadcastToTable, SendTo, _onSettle);

    // ── Cho tầng lệnh dùng ─────────────────────────────────────────────────

    public void BroadcastToTable(CardGame.Contracts.Envelope env) => Broadcast(env);
}
