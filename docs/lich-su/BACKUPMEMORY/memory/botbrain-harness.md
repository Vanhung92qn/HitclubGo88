---
name: botbrain-harness
description: Pha 2 — BettingGame.BotBrain + BotBrain.Harness đã dựng và chạy đạt 100k ván offline; hợp đồng bộ não và 3 lỗi harness bắt được
metadata: 
  node_type: memory
  type: project
  originSessionId: 7dfcb026-2be1-4b17-b6c1-77656d30f6e6
  modified: 2026-09-06T01:22:34.570Z
---

Dựng 2026-09-06. Đã build sạch trong `Server.BettingGame.sln`, chạy 100.000 ván offline **ĐẠT** (exit 0).

**`BettingGame.BotBrain`** (net48, **zero dependency** — chỉ `System` + `System.Core`, KHÔNG SignalR/DB/System.Web). Đây là thứ cho phép test hàng trăm nghìn ván mà không cần dựng game.
- `Core/`: `BotPersona` (Moi/CanBang/San) · `IBotRng` + `XorShiftRng` · `BotPolicy` · `BotContext` · `ThinkTime`
- `BaCay/`: `BaCayAction` · `BaCaySnapshot` (+`BaCayPhase`) · `BaCayDecision` · `IBaCayBrain` · `BaCayBrain`

**HỢP ĐỒNG BỘ NÃO (5 điều, mọi cài đặt phải giữ):** hàm thuần (mọi ngẫu nhiên qua `ctx.Rng`, cấm `DateTime.Now`/`Guid.NewGuid`) · không I/O · không chặn (cấm Sleep) · không cấp phát đường nóng (<5ms) · tôn trọng `ctx.Policy` tuyệt đối. Không bao giờ ném exception.

**Quyết định KHÔNG dùng `RandomUtil` của repo:** nó dùng `static byte[]` chung không khoá (không thread-safe, đụng vào là hỏng RNG chia bài của engine), `NextByte` có modulo bias, và không seed lại được nên harness không tái hiện được lỗi. `XorShiftRng` dùng rejection sampling khử bias.

**Biểu diễn bài = `int` ordinal**, khớp cách engine đã dùng (`Card.FromOrdinalValue`, `FamilyFactory.GetTypeFromCards(List<int>)`) ⇒ BotBrain không cần tham chiếu assembly game nào. Tầng `Bots/` của từng game lo việc chuyển đổi.

**`BaCaySnapshot` CỐ Ý không chứa bài người khác** — bot chỉ thấy bài của chính nó. Ranh giới thiết kế, đừng thêm.

**HARNESS BẮT ĐƯỢC 3 LỖI THẬT ngay lần chạy đầu** (đây là lý do nó tồn tại):
1. **642 vi phạm** `DelayMs` vượt cửa sổ hành động (hẹn 4.500ms trong cửa sổ 4.000ms ở đường rời bàn) → thêm `ThinkTime.SampleInWindow()`, mọi hẹn giờ phải đi qua đó.
2. **Thời gian nghĩ dồn cục 5,94%** tại đúng giá trị max — do `clamp` vào biên, chính là dấu hiệu máy móc mà cơ chế này sinh ra để tránh. Sửa bằng **gập (reflect) + jitter** thay vì clamp → còn **0,03%**.
3. **Chấm sai chỉ số:** dùng MAX đơn lẻ trên 1,2 triệu mẫu (nhảy 7,8 → 9,0 → 23,4 ms qua các lần chạy = nhiễu GC/OS). Đổi sang **p99.9** = 0,1123 ms, dưới ngân sách 5ms 44 lần.

**Kết quả chạy chuẩn** (`BotBrain.Harness.exe 100000 20260906 4`): 1,2 triệu quyết định · 0 exception · 0 vi phạm chính sách · p50 0,0061ms · ~22 giây.

**Số liệu nghiệp vụ đáng nhớ:** bàn TOÀN BOT với 4 tỷ tiền cược → rake nhà cái thu **72.052.000** (1,80% turnover, KHÔNG phải 4% — vì rake tính trên phần THẮNG mà bot chỉ thắng ~45% ván). Đây là con số định lượng cho cảnh báo "bàn bot-vs-bot vẫn bị trừ rake".

**`BotPolicy` mặc định** (từ trần lỗ 500k/ngày user chốt): `MaxTableStake` 10.000 · `MaxBetPerRound` 10.000 · `MinBalanceToSit` 50.000 · `AllowBuyOwner = false` (user cấm bot ôm chuông) · công thức `max_table_stake ≈ daily_loss_cap / 50`.

## PHA 2 XONG TOÀN BỘ 2026-09-06 — cả 3 game ĐẠT
`BotBrain.Harness.exe` có 3 chế độ, cả 3 exit 0:
- **Ba Cây** (mặc định): 100k ván · 1,2tr quyết định · 0 vi phạm chính sách
- **`tlmn`**: xem [[tlmn-move-generator]] — 9,17 triệu nước đối chiếu engine, 0 sai lệch
- **`poker`**: 200k bộ bài + equity + chạy ép

## Poker — "đứng trên vai người khổng lồ"
`Poker/PokerHandEval.cs` (7 lá chọn 5, duyệt đủ C(7,5)=21 tổ hợp) + `PokerTypes.cs` + `PokerBrain.cs`.

🔴 **ÁNH XẠ ORDINAL POKER NGƯỢC HẲN TLMN — nhầm là sai toàn bộ:**
| | TLMN | Poker |
|---|---|---|
| Số | `ord/4 + 3` (3..15, 15=heo) | **`ord % 13`** (0=Hai … 12=Át) |
| Chất | `ord % 4` | **`ord / 13`** |

Át vừa cao vừa thấp (sảnh A-2-3-4-5 hợp lệ; code engine ghi "Ace and 2 are adjacent").

**Kiểm chứng 2 tầng:**
1. Đối chiếu engine (`FamilyFactory.GetBestHandCards` + `Hand.CompareTo`): 400k bộ bài, 200k cặp so sánh → **0 sai lệch**. Phép so THỨ TỰ bao cả kicker, tức phần quyết ai thắng showdown.
2. **Đối chiếu EQUITY với hằng số chuẩn Poker** (kiểm chứng ĐỘC LẬP, số từ liệt kê toàn bộ trong tài liệu Poker): AA vs1 84,8% (chuẩn 85,2) · AA vs2 73,2% (73,4) · AA vs3 63,9% (63,8) · KK vs1 82,1% (82,3) · 72o vs1 34,6% (35,4) · AKs vs1 66,7% (67,0) · 22 vs1 50,6% (50,3). Lệch tối đa 0,83pp.

**Bộ não:** equity Monte Carlo → pot odds (`toCall/(pot+toCall)`) → theo khi `equity > potOdds + biên_persona`. Biên: Săn +0,06 · Cân bằng +0,02 · Mồi −0,02. Bluff 6–18% tuỳ persona, chỉ khi ≤2 đối thủ và có vị trí. **KHÔNG đọc bài úp đối thủ** — khác code bot cũ (`Poker/Bots/BotHandler.cs:757 IsExistGreaterThan` đọc thẳng `PokerPlayer.BestHand`).

**BÀI HỌC HIỆU NĂNG:** ban đầu số lần mô phỏng CỐ ĐỊNH → p99.9 = 4,758 ms, sát nút 5 ms. Sửa thành **chia theo ngân sách công việc** `soLan = nganSach / (1 + soDoiThu)` vì chi phí mỗi lần tỉ lệ với số đối thủ → **p99.9 còn 3,405 ms**, phân bố hành động KHÔNG đổi. Cùng chất lượng, rẻ hơn 28%.

**Đệm `[ThreadStatic]`** ở `PokerHandEval` và `PokerBrain`: dùng `static` thường thì hai bot quyết định đồng thời sẽ đè đệm của nhau và cho hạng bài SAI im lặng.

Xem [[cardgame-bot-plan]], [[bot-money-model]].
