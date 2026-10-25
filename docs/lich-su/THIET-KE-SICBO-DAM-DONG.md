# [LƯU-TRỮ] Thiết kế — Bàn Sicbo đông: đám đông tiền thật + bot ghế (gid 407)

> **ĐÃ BỎ — thay bằng bàn ảo (2026-10-13).** Chủ dự án chọn "Ảo toàn bộ": mọi bot Sicbo chỉ để hiển thị, không cược tiền
> thật (`docs/THIET-KE-SICBO.md` §4.12, `SicboVirtualTable`). **Không dựng** quỹ đám đông, cài đặt 407, trần dao động hay bot
> ghế tiền thật của bản nháp này. Giữ tệp vì **số đo live** của nó (§1.2, Phụ lục A) — nguồn của `SicboLiveShape`, thứ bàn ảo
> được vẽ theo. Bản gốc: commit `b14acec` (nhánh `sicbo/crowd`).

Ngày: 2026-10-13 · Trạng thái: **BẢN NHÁP — chờ soát (phiên giữ `Games/Bots`, trưởng nhóm) và chủ dự án duyệt. Chưa có dòng mã
nào.**

Nối tiếp chỉ thị chủ dự án 2026-10-13 ("Đám đông + bot ghế": quỹ tiền thật kiểu P7c rải 5–15 cửa mỗi ~1 s, phỉnh bay từ ô "người
khác"; bot ngồi ghế 2–4 lệnh/ván; số tiền như người thật nhưng là **tổng các phỉnh**; tiền thật, không số ảo). Dựa trên
`docs/THIET-KE-P7C.md` (đám đông Tài Xỉu), `docs/THIET-KE-P7B.md` (nén sổ), `docs/THIET-KE-SICBO.md`, `docs/HOP-DONG-SICBO.md` §4.
Nguồn sự thật cho mọi tên lớp/bảng/cột: mã trên `sicbo/crowd` = `b83c800` (`main` hơn đúng một commit, `0f8f544`: bot Tài Xỉu,
không chạm Sicbo). Migration: **V0xx (số do trưởng nhóm cấp)**.

---

## 0. Một câu

Một **ví quỹ** `kind = 3` của Sicbo đặt **tiền thật** qua đúng `SicboBetWriter`, khoảng mỗi giây một lệnh; mỗi lệnh nêu **tổng dồn**
của quỹ trên 5–15 cửa dưới một `idx` mới; tiền mỗi cửa theo **hình dạng bàn live đã đo** (52/52 cửa có tiền, Tài/Xỉu ~50–60 triệu,
Tổng 1–4 triệu…); mỗi phần thêm là **một chồng phỉnh bấm** (bội 1.000, đúng số phỉnh live hay bay một lượt). `lbd` gom mọi người
không ngồi ghế dưới `"a"` nên phỉnh bay từ ô "người khác". Bot đang ngồi ghế đặt 2–4 lệnh/ván, cũng tổng dồn. Đường tiền **không
thêm gì**: không bảng mới (chỉ một dòng cài đặt), không loại giao dịch mới, không tách tên.

---

## 1. Căn cứ (số đo, không đoán)

### 1.1 Production hôm nay (trưởng nhóm đo 50 ván, 2026-10-13)

- ~130 dòng cược/ván từ ~105 bot; mỗi bot đúng MỘT lệnh, `idx` 1, bắn-và-quên (`SicboBotDirector.cs:211-213`).
- Chỉ 22–31/52 cửa có phỉnh; Cặp số và Bộ ba trống 83–89% số ván — vì `SicboBotPlan.cs:79-91` cho 60% lựa chọn vào 4 cửa chẵn tiền,
  Cặp 2%, Bão + Bộ ba 1%.
- 0% số lẻ: mọi số là bội 10.000 (`StakeTable`, `SicboBotOptions.cs:25`, nhân hệ số `SicboBotPlan.cs:93-104`); hay gặp 1,5M, 300K,
  500K, 200K.
- Ngân sách cược bot cả hệ 25 lệnh/s (`BotBetBudget.cs:30-34`): Sicbo ~1,8/s, bot mặt Tài Xỉu ~1,9/s, đám đông Tài Xỉu ~0,6/s.

### 1.2 Bàn live (Sunwin): 18 ván trọn, 22:20–22:38 giờ VN ngày 2026-10-11 — đúng giờ ĐỈNH

Nguồn: tệp bắt khung của lần đo live (`THIET-KE-SICBO.md` §2.2, `HOP-DONG-SICBO.md` §5.3 "[LIVE, 1.363 `tbr`]"), nằm **ngoài repo**
vì có tên/chat người khác. Chỉ lấy **số tổng hợp** bằng một kịch bản đọc khung `tbr` (không in id, tên, chat). Số một ván trưởng nhóm
đưa (Tài ≈ 68,4 tr, Tổng 17 ≈ 1,95 tr, Đôi 6 ≈ 1,48 tr) nằm trong dải của 18 ván này.

| Đại lượng | Live |
|---|---|
| Nhịp `tbr` | 400 ms (p10 399 · p90 401), 78 khung/ván |
| Khung `tbr` có mục `"a"` | **1.363/1.363** |
| Số cửa trong mục `"a"` một khung | trung vị **24**, đều suốt cửa sổ cược (20–26 theo từng 10% thời gian) |
| Cửa có tiền lúc khoá | **52/52 ở 18/18 ván** |
| Tổng bàn một ván | 145–207 tr (trung vị 176 tr); σ(ln) giữa các ván 0,096 |
| Tiền theo họ cửa | Tài/Xỉu 64,2% · Tổng 23,8% · Bộ ba 3,1% · Chẵn/Lẻ 2,6% · Bão 2,2% · Cặp 1,9% · Đôi 1,4% · 1 mặt 0,8% |
| Tổng một cửa lúc khoá (trung vị; đủ 52 cửa ở Phụ lục A) | Tài 50,8 tr · Xỉu 57,7 tr · Chẵn 2,3 tr · Lẻ 1,6 tr · Tổng 1,1–3,9 tr · Bão 3,8 tr · Bộ ba 0,84–1,0 tr mỗi cửa · Đôi 0,27–0,53 tr · Cặp 0,05–0,38 tr · 1 mặt 0,08–0,30 tr |
| Dao động một cửa giữa các ván, σ(ln) | Bão 0,11 · Bộ ba 0,17 · Tài/Xỉu 0,23 · Tổng 0,33 · Đôi 0,35 · Cặp 0,51 · 1 mặt 0,75 · Chẵn/Lẻ 0,82 |
| Tổng một cửa lúc khoá | 100% bội 1.000; **92% có chữ số hàng nghìn ≠ 0** |
| Phần thêm của `"a"` mỗi (khung, cửa) | 32.886 mục: trung vị 12K (p25 5K · p75 50K · p90 130K · max 15,9 tr); 70% hàng nghìn ≠ 0 |
| Số phỉnh client vẽ cho một mục `"a"` | 1: 40% · 2: 23% · 3: 15% · 4: 10% · 5: 5% · 6+: 7% (theo họ: Phụ lục A) |
| Dốc tiền theo thời gian cược | 10% thời gian → 8% tiền · 50% → 40% · 80% → 71% · 90% → 83% |
| Ghế có cược trong một ván | 4–7 (trung vị 7) |
| Mục `lbd` của một ghế có cược, mỗi ván | trung vị **5** (p25 3 · p75 10 · max 26) |
| Một mục của ghế | 1 cửa 76% · 2: 15% · 3: 5% · 4+: 4%; **48% đặt thêm vào cửa đã giữ** |
| Tiền một mục của ghế | trung vị 50K · p90 300K · p99 3 tr · max 30 tr; 1 phỉnh 75%, 2 phỉnh 19%; hàng nghìn ≠ 0 chỉ 1% (tổng lẻ của ghế đến từ cộng dồn nhiều lần bấm) |
| Họ cửa của ghế | Tổng 36 · Bộ ba 25 · Tài/Xỉu 18 · Cặp 9 · Bão 6 · Đôi 5 · 1 mặt 1 · Chẵn/Lẻ 0 (%) |

### 1.3 Client vẽ thế nào (mã client, `Client/assets`)

- `tbr` mỗi 400 ms mang `lbd` = cược MỚI từ khung trước: người ngồi ghế dưới id của mình, mọi người khác cộng theo cửa dưới `"a"`
  (`SicboNarration.cs:141-176`; HOP-DONG §5.3, :196-204). Đơn vị dây là xu/100 (HOP-DONG :260); số Sicbo là bội 1.000 nên chia 100
  luôn nguyên (HOP-DONG :276-277).
- Mỗi khoá của `lbd` × mỗi cửa của nó ⇒ MỘT lượt bay `_otherPlayerBetting`, khi tổng cửa đã vượt số client dự đoán
  (`BetWriter3979.ts:35-55`); khoá không phải ghế ⇒ bay từ ô "người khác" `MAX_SEAT` (`BettingState3979.ts:280-288`,
  `Config3979.ts:51`).
- Một lượt bay ≤ 6 phỉnh, tách **tham lam** theo `rob` (`BTChipManager.ts:130-150` với `maxChipsOnColumn: 6`, `Config3979.ts:52-58`;
  `BTChipHolder.ts:236-251`).
- Cột phỉnh của cửa quá 6 thì **gộp lại theo TỔNG cửa**, tách tham lam, giữ ≤ 6 (`BTChipManager.ts:251-261, 288-303`;
  `BTChipBox.ts:61-65`): tổng lẻ (2.347K → 1M, 1M, 100K, 100K, 100K, 10K) cho cột nhiều màu, tổng tròn (3M → 1M ×3) cho cột đơn điệu.
- Không có nút all-in: mọi số tiền là tổng các phỉnh `1K 5K 10K 50K 100K 500K 1M 5M 10M 50M` (HOP-DONG :313-315).

---

## 2. Sicbo khác Tài Xỉu ở đâu — và vì sao đơn giản hơn P7c

1. **Nhà cái ăn từng cược** (`RoundRules.cs:33-43`): mỗi cược đứng một mình, không cân cửa, không phế. Đám đông **không bao giờ là
   đối thủ của người**: người thật được trả y hệt khi không có đám đông. Không có "bơm đối ứng", không có "nhịp cuối nhận phần hoàn"
   (P7C §5, §5.1).
2. **Không chỗ nào hiện tên người cược không ngồi ghế**: `lbd` và `pfe prd/pwr` gom `"a"` (HOP-DONG §5.3, §5.6), top thắng loại
   `kind = 3` (`SicboHistoryStore.cs:222, 246`), ghế chỉ lấy `kind = 2` (`SicboRoundStore.cs:994-1012`). ⇒ **không** `game.crowd_chunk`,
   **không** danh tính, **không** tách hiển thị, **không** kiểm `CrowdShownAsItBet` — đúng ghi chú P7C:313. Ràng buộc cho việc đang
   làm song song: popup danh sách người chơi (`getTablePlayers`) phải lấy thành viên + khách của `SicboRoom`, không bao giờ `kind = 3`.
3. **Một người được đặt cả 52 cửa**, trần mỗi người mỗi cửa (`mxa`, `BetAdmission.cs:129-151`) cao xa mức đám đông cần (chặt nhất:
   Bộ ba 12 tr so với ~1 tr; Tổng 4/17 24 tr so với ≤ 2 tr) ⇒ **một quỹ là đủ**.
4. Quỹ là tiền nhà đặt **với** nhà (`house_capital`): không có lỗ thật. Thứ phải chặn là **dao động sổ sách nhà↔nhà** (§5.5) và độ
   giống thật.

---

## 3. Quỹ (mục 1)

- **Một** quỹ: người chơi `kind = 3` ở `game.crowd_pool (game_id = 407, side = 1)`. Với game nhà cái, `side` chỉ là số thứ tự quỹ
  (luôn 1) — ghi ở đầu migration V0xx; ràng buộc `side IN (1, 2)` và trigger "quỹ phải là kind 3" (`V019_crowd.sql:71-98`) giữ nguyên.
  Đã cân hai quỹ thay nhau gửi: không mua được gì (lệnh vốn tuần tự, `lbd` gom `"a"`, trần mỗi cửa còn rộng) mà thêm một vị thế phải
  cộng khi kiểm trần.
- Tạo: `create-crowd-pools 407 <số dư đầu ≤ 1 tỷ>` (`IdentityOptions.cs:20`). Lệnh đòi game có dòng `game.crowd_settings`
  (`CreateCrowdPoolsCommand.cs:61-71`) và runtime không có quyền INSERT bảng đó (`V019_crowd.sql:120-124`) ⇒ **V0xx chèn dòng 407,
  tắt**. Lệnh hôm nay tạo quỹ cho cạnh 1 và 2 (`CreateCrowdPoolsCommand.cs:76`) ⇒ sửa một chỗ: game nhà cái chỉ cạnh 1 (không thì có
  một tài khoản có tiền mà không ai dùng).
- Không cần `create-crowd` (danh tính) cho Sicbo.
- Phiên đăng nhập của quỹ giữ sống bằng `BotLogins.KeepAsync` mỗi 30 phút (`keep_bot_logins` đã nhận `kind IN (2, 3)`,
  `V019_crowd.sql:128-153`), như `TaiXiuCrowdDirector.cs:266-277`.
- Bảng "mọi chỗ đọc `kind`" của P7C §4.1 đã đúng cho quỹ Sicbo: không vào đội bot (`SicboBotDirector.cs:241-268`, `kind = 2`), không
  ngồi ghế, không lên top, **có** trong `bot-report` (`BotReportQuery.cs:119-140`, một dòng mỗi `crowd_pool`).

---

## 4. Cài đặt — dòng `game.crowd_settings` của 407 (mục 2)

Cùng bảng, cùng lệnh `crowd-settings show|set 407 …`, cùng trang admin sau này (P7C §14); đọc lại **mỗi ván**; CHECK của V019 giữ
giới hạn. **Không thêm cột**: mỗi cột có một nghĩa Sicbo, ba cột cân kèo không dùng.

| Cột | Sicbo đọc là | V0xx chèn | Căn cứ |
|---|---|---|---|
| `enabled` | Bật "bàn đông": quỹ đám đông **và** bot ghế A-light (§6). Chỉ có tác dụng trên host chạy bot Sicbo (`Sicbo:Bots:Enabled`, `SicboBotOptions.cs:14`) | **false** | yêu cầu |
| `peak_bettors` | Số **lượt phỉnh** đám đông mỗi ván ở giờ đỉnh. Một lượt = một cửa trong một lệnh = một dòng `game.sicbo_bet` = một lượt bay từ ô "người khác". Nút quyết số dòng DB | 310 | chủ dự án "~1 s, 5–15 cửa" = 31 lệnh × 10 cửa; live ~1.880 (§8) |
| `peak_stake` | Tiền đám đông trên **cả bàn** (52 cửa) mỗi ván ở giờ đỉnh | 120.000.000 | live 145–207 tr; bot mặt hôm nay ước ~90 tr/ván (§10.1) |
| `hourly_percent` | Như Tài Xỉu | 24 số của `V019_crowd.sql:68` | live đo lúc 22h = đỉnh của đường cong |
| `jitter_percent` | ± của tiền và số lượt cả ván | 15 | live σ(ln tổng bàn) 0,096 ≈ đều ±17% |
| `chunk_ms` | Nhịp lệnh của quỹ (± 20%) | 1.000 | chủ dự án |
| `share_max` | Phần một lệnh thêm vào MỘT cửa, tối đa | 50.000.000 | một phỉnh 50M; live max 15,9 tr/khung, mật độ của ta ~1/6 live |
| `counter_cap` | **Trần dao động** một ván: phần đám đông có thể THẮNG nhiều nhất, trên mọi kết quả và mọi thưởng tới ×88 (§5.5) | 5.000.000.000 | bằng trần thua Tài Xỉu; giữ 97,6% tiền live (Q2) |
| `counter_step_max`, `counter_percent`, `counter_quiet_ms` | Không dùng: Sicbo không cân cửa | 0 · 0 · 0 | — |

Bảng nghĩa này vào `docs/VAN-HANH.md`, cạnh mục "Đám đông Tài Xỉu" (`VAN-HANH.md:2231`); trang admin P8 ghi nhãn theo game.

---

## 5. Bộ điều khiển đám đông — `SicboCrowdDirector` (mục 3)

### 5.1 Chạy ở đâu, nhìn thấy gì

- Lớp mới ở `Platform.GameHost/Games/Sicbo`, đăng ký trong `AddSicboBots` (`SicboBotHosting.cs:13-21`). Chạy trên mọi host, chỉ host
  **giữ quyền lái 407** đặt cược (`SicboDriver.Lease`, như `SicboBotDirector.cs:91-118`). Đầu pha cược mỗi ván: đọc dòng 407
  (`CrowdSettingsStore.ReadAsync`, `CrowdSettingsStore.cs:43-74`); tắt ⇒ không làm gì.
- Quy tắc 17: từ ván chỉ lấy id, `gn`, mốc pha, cược tối thiểu — **không bao giờ** `RoundDraw` (xúc xắc, thưởng, khoá chốt từ lúc mở,
  `THIET-KE-SICBO.md` §0). Kiểu đầu vào của kế hoạch không có thành phần kiểu `RoundDraw`/`Dice`/`RoundBonus` (có test). Không đọc
  `tbd` của người khác: đám đông không phản ứng với ai.
- Mốc thời gian theo đồng hồ DB (`SicboClock`, như người kể).

### 5.2 Kế hoạch một ván — `SicboCrowdPlan.ForRound` (thuần, RNG tiêm vào)

1. **Mức ván:** `share = hourly_percent[giờ]/100`, `j ~ U(1 ± jitter%)`; tiền `M = peak_stake·share·j`, lượt `E = peak_bettors·share·j`.
2. **Mục tiêu mỗi cửa:** `T_g = M · S_g · e^{σ·Z − σ²/2}` — `S_g` = trung vị live của cửa / Σ trung vị (Phụ lục A, một bảng 52 số
   ghim bằng test, ghi nguồn), `σ` = dao động live của họ cửa (§1.2). Kẹp `T_g ≤ mxa` (`GateLimits.Measured`); rồi **ép dưới trần
   dao động** (§5.5): còn vượt thì cắt 5% ở cửa đang quyết trường hợp xấu nhất, lặp.
3. **Lượt mỗi cửa `n_g`:** `E ≥ 52` ⇒ mỗi cửa 1 lượt, phần `E − 52` chia theo tần suất lượt live của họ cửa (Phụ lục A) bằng
   `CrowdPlan.Spread` (`CrowdPlan.cs:109-134`) ⇒ **52/52 cửa có phỉnh** như live; `E < 52` ⇒ rút `E` cửa theo tần suất, không lặp.
   `n_g ≤ R` (số lệnh).
4. **Lệnh:** lệnh đầu 0,5–2,5 s sau khi mở cược, rồi mỗi `chunk_ms·U(0,8; 1,2)`, lệnh cuối 1–2 s trước đóng (cùng cách
   `CrowdPlan.cs:20-22, 136-150`). Số cửa mỗi lệnh **đều theo thời gian** như live: `U(½; 1½)·E/R` ⇒ 5–15 ở mặc định giờ đỉnh. Gán
   lượt vào lệnh: mỗi lệnh rút các cửa còn nhiều lượt nhất (rút có trọng số), một cửa không hai lần trong một lệnh.
5. **Tiền dốc lên** (không phải số cửa): trọng số lệnh `ρ_j = (0,6 + 0,8·j/(R−1))·U(0,75; 1,25)` — đúng công thức
   `CrowdPlan.cs:155-158` — cho 6/40/74/86% tiền ở 10/50/80/90% thời gian, khớp live 8/40/71/83%. Mục tiêu `T_g` chia cho các lệnh có
   cửa g theo ρ (`Spread`); mỗi phần thành một chồng phỉnh (§5.3).

Kết quả là danh sách lệnh (giờ, [(cửa, phần thêm)]) — thuần, chạy được hàng vạn ván trong test.

### 5.3 Số tiền: chồng phỉnh bấm — `SicboChips` (thuần)

Người thật tạo số bằng cách **bấm phỉnh**; client vẽ lại bằng tách tham lam ≤ 6 phỉnh (§1.3). Một phần thêm (lệnh, cửa):

1. `x = phần dự kiến · e^{σZ − σ²/2}` (log-normal quanh phần dự kiến). Phần dự kiến tính lại sau mỗi lượt = phần mục tiêu còn lại
   của cửa chia theo ρ cho các lượt còn lại ⇒ phần hụt do cắt ở `K` phỉnh dồn sang lượt sau, tổng cửa bám mục tiêu.
2. Số lần bấm `K` rút theo **phân bố số phỉnh live của họ cửa đó** (Phụ lục A: Tài/Xỉu 6+ phỉnh 54%; Cặp 1 phỉnh 76%…).
3. Lấy tham lam tối đa `K` phỉnh của `rob` (`SicboNarration.cs:47-49`) từ `x`.
4. **Bấm thêm phỉnh nhỏ:** nếu chưa có phỉnh 1K/5K, với xác suất bằng tỷ lệ "hàng nghìn ≠ 0" live của họ (Phụ lục A) thay một hai lần
   bấm cuối bằng 1K hoặc 5K (vẫn ≤ `K` phỉnh) — người thật vẫn rải thêm phỉnh nhỏ (121K = 100K + 10K + 10K + 1K).
5. Tổng = phần thêm, ≥ 1.000, ≤ `share_max`, ≤ chỗ còn dưới `mxa`.

Kiểm được: mọi số là bội 1.000 (dây chia 100 nguyên); vì `rob` là hệ chính tắc (tham lam của một tổng các phỉnh ra lại chính các phỉnh
ấy), client tách ra **đúng** các phỉnh đã bấm. Mô phỏng mô hình này (300 ván, mã bỏ ngoài repo): số phỉnh một lượt bay lệch live
≤ ~8 điểm mỗi bậc; tổng cửa lúc khoá có hàng nghìn ≠ 0 ở **~87%** cửa ở mặc định và ~90% ở mật độ live (live 92%). **Bước 4 là cần:**
bỏ nó, ở mặc định chỉ còn ~62% (Cặp 45%, 1 mặt 37%, Chẵn/Lẻ 34%) — vì mật độ thấp hơn live thì mỗi lượt to hơn, phỉnh to là số tròn.

Không dùng `CrowdSplit.ShareAmount` (`CrowdSplit.cs:23-28, 75-98`): phân bố chữ số của nó đo trên Tài Xỉu, trong đó 43,9% "lẻ tới
đồng" là all-in — Sicbo không có all-in; Sicbo có số đo của chính nó, theo đúng đơn vị client vẽ (phỉnh).

### 5.4 Mỗi lệnh: tổng dồn, `idx` mới, chờ câu trả lời

`betAmount` là TỔNG của người chơi trên cửa (HOP-DONG §4, :147); server thu (tổng − đang giữ) (`BetAdmission.cs:208-247`); (người,
`idx`) đã có trong ván mà đòi hơn ⇒ từ chối (`SicboRoundStore.cs:626-651, 672-684`). Vậy:

- Lệnh = `BetRequest(Guid mới, login quỹ, quỹ, idx, [(cửa, đang giữ_g + phần thêm_g)])`; `idx` = 1, 2, 3… tăng mỗi lệnh, kể cả sau
  lệnh không được nhận; `Socket` null (lệnh bot, không dính luật `remains`, `BetAdmission.cs:22-33`).
- **Chờ** câu trả lời rồi mới gửi lệnh sau (như `TaiXiuCrowdDirector.cs:237-241`). "Đang giữ" lấy từ **câu trả lời**:
  `Taken`/`AlreadyTaken` mang `Stakes` = mọi cửa quỹ đang giữ sau lô (`SicboRecords.cs:80-86`) ⇒ thay bằng nó. `Refused`/`Busy` ⇒ giữ
  nguyên. `Refused(Malformed)` = "lệnh khác cùng số" (chỉ khi đổi quyền lái, §5.7) ⇒ đọc lại vị thế + `idx` lớn nhất
  (`ReadPlayerRoundAsync`, `SicboRoundStore.cs:897-918`) rồi đi tiếp. `Unknown` chỉ có khi bộ ghi dừng (`SicboBetWriter.cs:12-46`) ⇒
  dừng ván.
- Không bao giờ gửi lại một lệnh. Lệnh trễ hơn 500 ms so với giờ dự kiến thì bỏ (như `TaiXiuCrowdDirector.cs:48-52, 175-180`); lệnh
  bị bỏ hay bị từ chối thì phần của nó mất — bàn bớt một chút, đó là trang trí.
- Trước mỗi lệnh: vẫn quyền lái này (`HolderId` + `Epoch`), vẫn ván này (như `SicboBotDirector.cs:188-194`), còn ≥ 300 ms tới đóng
  (như `TaiXiuCrowdDirector.cs:48-49`).
- **Không thể làm hỏng lô của người thật:** giao dịch lô chạy READ COMMITTED và khoá ví chính của mọi người trong lô **trước** phần việc
  (`PostgresLedger.cs:191-206, 558, 607-611`), nên hai lô cùng có quỹ (hai host lúc đổi màu) chạy lần lượt; câu kiểm (người, `idx`) của
  lô sau chạy sau khi lô trước COMMIT, thấy dòng của nó và trả lời "gửi lại"/"khác số" — không bao giờ `unique_violation` — khác điểm
  chặn 2 của P7c (P7C §5), nơi lệnh chèn cược Tài Xỉu không có phép kiểm này. Có test (§9.2 D2).

### 5.5 Trần dao động — `SicboCrowdCeiling` (thuần)

`BestCase(giữ) = max trên 216 bộ xúc xắc [ Σ_g giữ_g·trả_g + max_{h ∈ Đôi/Cặp/Tổng thắng} giữ_h·trả_h·87 ] − Σ_g giữ_g` — phần đám
đông thắng nhiều nhất nếu thưởng ×88 rơi đúng chỗ tệ nhất. Tính bằng chính luật thuần (`Paytable.ReturnMultiple`,
`BonusOdds.Approved`, `BonusMultipliers.Highest`) — một luật, không chép; ~11.000 phép nhân, micro giây.

- Kế hoạch đã ép mục tiêu dưới trần (§5.2 bước 2). **Trước mỗi lệnh** kiểm lại trên vị thế thật + lệnh này — trạng thái giữa ván có
  thể vượt trạng thái cuối vì tiền ở các cửa sẽ thua chưa vào đủ: vượt ⇒ bỏ khỏi lệnh cửa đang quyết trường hợp xấu nhất, lặp; rỗng ⇒
  bỏ lệnh.
- Trần là của sổ sách (tiền nhà↔nhà, §7), không phải lỗ thật. Số tính chính xác (216 bộ × mọi cửa thưởng × bốn hệ số) trên hình dạng
  live 166,7 tr/ván:

| | Không trần | Trần 5 tỷ (mặc định) | Trần 2 tỷ |
|---|---|---|---|
| Tiền live giữ lại | 100% | 97,6% | 89,7% |
| Cửa bị cắt | — | Tổng 4 (1,66→0,89 tr), 5 (2,18→1,77), 6 (3,86→2,98), 15 (3,64→2,96), 16 (2,13→1,82), 17 (1,94→0,94) | 11 cửa Tổng, vd. Tổng 4 và 17 còn 0,37 tr |
| Đám đông thắng nhiều nhất một ván | +10,35 tỷ (Tổng 17 × 61 × 88) | +5,0 tỷ | +2,0 tỷ |
| Độ lệch chuẩn một ván | 89 tr | 75 tr | 47 tr |
| Đám đông thắng > 100 tr / > 1 tỷ | ~3% số ván (gần như mọi ván ra bão) / ~mỗi 2 ngày | như trái | như trái |
| Kỳ vọng của đám đông | −4,99% số đặt | −4,92% | −4,77% |

Bộ ba (×181) và Bão (×31) ở mức live **không** quyết trường hợp xấu nhất — thưởng ×88 trên cửa Tổng mới quyết. Trần nhỏ hơn chỉ cắt
thêm các cửa Tổng (Q2).

### 5.6 Ngân sách, nạp quỹ, nhà cái

- `budget.TryTake(407)` trước **mỗi lệnh** (`BotBetBudget.cs:83-131`); từ chối ⇒ bỏ lệnh, không xếp hàng. Ngân sách đếm lệnh, không
  đếm dòng: số dòng DB do `peak_bettors` quyết (§8).
- Nạp quỹ mỗi phút khi bật, khoá theo phút (`BotFund.cs:23-67`, như `TaiXiuCrowdDirector.cs:100-106, 279-289`): sàn =
  `peak_stake·(100 + jitter)%` (tiền một ván lớn nhất), đích = 2 × sàn (mặc định 138 → 276 tr). Quỹ mất tối đa số nó đặt; thắng thì
  giữ.
- `house_capital` vẫn do `SicboBotDirector` bù (sàn 100 tr → 1 tỷ, `SicboBotDirector.cs:43-45, 220-239`) — **một chỗ duy nhất**: hai
  nơi cùng khoá `house-topup:31:<phút>` mà khác số là lỗi trùng khoá (quy tắc 3). Sau một ván đám đông thắng lớn, `house_capital` có
  thể âm tới lần bù kế — được phép (`THIET-KE-SICBO.md` §0 mục 3).

### 5.7 Quyền lái đổi giữa ván

Host mới thấy ván đang mở: đọc vị thế quỹ + `idx` lớn nhất (một truy vấn), rút kế hoạch cho **phần còn lại** (lệnh đã quá giờ thì
bỏ), đi tiếp từ `idx + 1`. Lệnh cuối của host cũ có thể còn bay: trùng `idx` ⇒ bị từ chối sạch (§5.4) rồi đọc lại. Trần dao động có
thể bị vượt **tối đa một lệnh** đúng khoảnh khắc này (host mới chưa thấy lệnh còn bay) — chấp nhận vì là tiền nhà↔nhà; muốn kín
tuyệt đối thì thêm khoá tư vấn theo ván như P7c (`'CROW'`) — không đề xuất.

---

## 6. Bot ghế "A-light" (mục 4)

- **Ai là bot ghế:** đầu pha cược, director đọc `SicboRoom.Seats()` của chính host (`SicboRoom.cs:144-159`; người kể chọn ghế lúc
  thấy ván, `SicboNarrator.cs:189-195, 333-358`) và lấy các ghế mà người ngồi là bot đang ở Sicbo (`kind = 2`, trong đội của director).
  Cách **chọn** ghế không đổi ở đây: chủ dự án vừa chốt "ưu tiên người thật, bot lấp chỗ trống" thay luật "7 người giàu nhất"
  (`SicboRoom.cs:121-141`), đang làm ở hạng mục ghế — thiết kế này chỉ cần `Seats()`. Host lái thường là host phục vụ; lúc đổi màu
  hai host có thể chọn ghế khác nhau ⇒ vài lệnh của bot ghế hiện dưới `"a"` ở host kia — thoáng qua, chỉ hiển thị.
- **Mỗi bot ghế:** `k ∈ {2, 3, 4}` lệnh (chủ dự án; live trung vị 5 mục/ghế/ván — một hằng, §10.2), `idx` 1..k (đổi quyền lái giữa ván:
  đọc `idx` lớn nhất như §5.7), tổng dồn theo câu trả lời như §5.4, chờ từng câu trả lời (mỗi bot ghế một chuỗi nhỏ; bot không ngồi ghế
  vẫn bắn-và-quên như nay).
- **Giờ:** k mốc rút theo dốc tiền (mật độ ∝ 0,6 + 0,8u), cách nhau ≥ 2 s, mốc cuối ≥ 1,5 s trước đóng; trễ > 500 ms thì bỏ.
- **Mỗi lệnh (theo số đo ghế live, §1.2):** 1 cửa 76% · 2: 15% · 3: 5% · 4: 4%; 48% là đặt thêm vào cửa đã giữ — đây là cách tổng
  thành số lẻ (100K → 110K → 121K); họ cửa Tổng 36 · Bộ ba 25 · Tài/Xỉu 18 · Cặp 9 · Bão 6 · Đôi 5 · 1 mặt 1 (%). Phần thêm: 1 phỉnh
  75% · 2: 19% · 3: 5% · 4: 1%; mệnh giá quanh mức của hạng (thường ~50K, khá ×3, cá mập ×10 — cùng hệ số `BotPersona.cs:62-66`),
  **kẹp theo trần hạng mỗi lần** (1,5 tr / 6 tr / 20 tr, `BotPersona.cs:33-35, 51-55`), tổng mỗi cửa ≤ `mxa`.
- **Bot không ngồi ghế:** giữ nguyên `SicboBotPlan` (một lệnh, `idx` 1); kế hoạch bỏ bot ghế khỏi lượt rút (bot ghế đã có chuỗi riêng).
- **Công tắc:** cùng `enabled` của dòng 407 (tắt ⇒ bot ghế cược như hôm nay). `SicboBotDirector` đọc dòng 407 mỗi ván (một truy vấn
  nhỏ/58 s) và nhận thêm `SicboRoom`.
- Hiển thị có sẵn: lệnh bot ghế hiện dưới id của nó trong `lbd` (`SicboNarration.cs:154-170`) ⇒ phỉnh bay từ ghế; `psm` đổi theo số
  dư của ghế (bus).

---

## 7. Tiền, báo cáo, đối soát, nén (mục 5)

- **Nhà↔nhà:** quỹ cược vào ký quỹ ván; quyết toán: ký quỹ trả người thắng, `house_capital` bù hoặc nhận phần chênh
  (`THIET-KE-SICBO.md` §4.4). Người thật không đổi một đồng (§2.1).
- **Dòng tiền kỳ vọng:** nhà thắng đám đông trung bình 4,99% số đặt ở hình dạng live (RTP từng cửa có thưởng: Phụ lục B) — ~8 tr/ván
  ở giờ đỉnh; theo đường cong ngày (trung bình 0,64 đỉnh, ~1.480 ván/ngày) **~7,6 tỷ xu/ngày ở mức live, ~5,5 tỷ/ngày ở mặc định
  120 tr**. Tiền đó đi quỹ → `house_capital`; `BotFund` nạp quỹ từ `coin_issuance` ⇒ `coin_issuance` phình thêm đúng chừng ấy và
  `house_capital` dày thêm chừng ấy — cùng tính chất "phế quỹ tự khớp" P7C §8.5 mà chủ dự án đã chấp nhận ở Q1 của P7c.
- **Dao động:** §5.5 (σ ~75 tr/ván, thắng > 1 tỷ ~mỗi 2 ngày, không bao giờ quá trần).
- **Báo cáo:** `bot-report` đã liệt kê từng quỹ theo (game, side) với xu cấp/đang giữ/doanh số (`BotReportQuery.cs:37-52, 129-140`) ⇒
  quỹ 407 hiện riêng; `NetLoss` của nó = phần đám đông Sicbo đã thua nhà. Sửa nhỏ (C1): `NetPoolLoss` hôm nay cộng mọi quỹ
  (`BotReportQuery.cs:43`), trộn phế/cân kèo Tài Xỉu với lợi thế nhà Sicbo ⇒ in **tổng theo game**. Đề xuất thêm (cùng tinh thần
  "báo cáo tách" P7c Q1): với game nhà cái, kết quả nhà theo **loại người chơi** — người thật / bot / đám đông — từ
  `report.round_contributions` ∪ `report.player_day` (P7B §14.3), để thấy nhà thắng NGƯỜI THẬT bao nhiêu, không lẫn tiền nhà↔nhà.
- **Đối soát:** lệnh quỹ là lô cược Sicbo thường ⇒ 5 kiểm Sicbo (`ReconciliationReport.cs:124-140`: ký quỹ, vị thế = cược, trả đúng
  `returned`, lịch) soát luôn. Không thêm kiểm: không có quy tắc tiền mới.
- **Nén (P7b):** chỉ giao dịch loại 20/21/22 tham chiếu ván Sicbo (`LedgerPrimitives.cs:40-48`); ví chính của quỹ đi đúng như
  `sicbo_round_player` ⇒ LDG08 (a)(b)(c) (P7B §14.2 mục 2) qua. Nạp quỹ là `coin_issue` gắn người chơi, không gắn ván ⇒ không bao giờ
  nằm trong lô nén. Không bảng mới ⇒ `ledger.compact_rounds` không đổi (khác V020). `report.player_day` thêm một dòng/ngày cho quỹ:
  người đọc (VIP, xếp hạng) lọc `kind = 3` (P7C §4.1).
- **Top thắng** đã loại `kind = 3` (`SicboHistoryStore.cs:222, 246`); **ghế** chỉ `kind = 2` (`SicboRoundStore.cs:994-1012`); **`cp`**
  không đổi (`SicboCrowd.cs:53-54`, `BotAudience`).

---

## 8. Tải (mục 6)

Ván của ta 58,05 s (70,05 s khi có thưởng, 3% số ván) ⇒ ~1.480 ván/ngày; cửa cược 32 s (`RoundSchedule.cs:55-63`).

| | Hôm nay (bot Sicbo) | + đám đông (mặc định) | + bot ghế | Gần mật độ live (`chunk_ms` 500, `peak_bettors` 1.880) |
|---|---|---|---|---|
| Lệnh/ván | ~105 | +31 | +7…21 | +62 (~30 cửa/lệnh) |
| Lệnh/s trong 32 s cược | ~3,3 | +1,0 | +0,2…0,7 | +2,0 |
| Lệnh/s trung bình | ~1,8 | +0,53 | +0,12…0,36 | +1,06 |
| Dòng `game.sicbo_bet`/ván ở giờ đỉnh | ~130 | +310 | +10…30 | +1.880 |
| Dòng/ngày (đường cong ngày) | ~190 nghìn | +~290 nghìn | +~20 nghìn | +~1,8 triệu |

- **Ngân sách 25/s:** hôm nay ~4,3/s cả hệ ⇒ sau ~5,0–5,2/s (~21%). Sicbo luôn được ít nhất phần chia đều của phần dư (≥ ~10/s khi
  Tài Xỉu xin ~2,5/s, `BotBetBudget.cs:142-173`) ⇒ đỉnh ~5/s trong cửa cược không chạm trần; burst chỉ ~0,2 s (`BotBetBudget.cs:36-40`)
  ⇒ cổng giờ đầu đòi `skipped = 0`.
- **DB (ước, đo lại ở cổng):** một dòng `sicbo_bet` ~0,25–0,45 KB kể cả 4 chỉ mục (`V014_sicbo.sql:150-172`); một giao dịch sổ
  ~0,64 KB giữ 30 ngày + ~0,46 KB outbox giữ 24 h (P7B §1: 0,30 KB/giao dịch, 0,17 KB/bút toán, 151 MB outbox/329 nghìn giao dịch).
  Đám đông mặc định ⇒ ~75–130 MB/ngày dòng cược + ~30 MB/ngày sổ ⇒ **~0,1–0,16 GB/ngày, ~3–5 GB khi giữ 30 ngày** (nếu lịch nén P7b
  bật — `LEDGER_COMPACTION_SCHEDULE_ENABLED`, `deploy/compose.yml:43-45`) + ~20 MB outbox thoáng qua. Mật độ live: ~0,5–0,9 GB/ngày,
  15–26 GB — không đề xuất (Q1). Để so: cả hệ hôm nay +~460 MB/ngày (P7B §1).
- **Bộ ghi cược:** không đổi. Một lô bay, ≤ 256 lệnh (`SicboBetWriter.cs:79-83`); lệnh quỹ tuần tự ⇒ mỗi lô có ≤ 1 lệnh quỹ, thêm
  ~10–15 dòng chèn + cập nhật tổng cửa (ước +1–2 ms một lô). Lô gộp lệnh quỹ với lệnh bot/người ⇒ số giao dịch sổ ≤ số lệnh.
- **Người kể:** `tbr` mỗi 400 ms đọc dòng mới (`SicboNarrator.cs:162-180`) ~4–10 dòng/lần; `pfe` đọc ~500 dòng/ván
  (`SicboNarrator.cs:201-205`); khung `tbr` thêm ~10 mục cửa dưới `"a"`. Bộ nhớ: một kế hoạch ~31 lệnh — không đáng kể.

---

## 9. Kiểm chứng và triển khai (mục 7)

### 9.1 Test thuần (không I/O)

- **P1 `SicboChips`:** 10⁵ lần rút mỗi họ: mọi số bội 1.000, ≥ 1.000, ≤ trần; tách tham lam của số = đúng các phỉnh đã bấm; phân bố
  số phỉnh mỗi họ trong ±10 điểm của live (Phụ lục A).
- **P2 `SicboCrowdPlan` ở mức live** (giờ 22, `peak_stake` 166,7 tr, `peak_bettors` 1.880, `chunk_ms` 500, không trần): trung vị tổng
  mỗi họ lúc khoá trong [p25; p75] live; 52/52 cửa ở mọi ván; dốc 10/50/80/90% trong ±5 điểm của 8/40/71/83%; ≥ 85% tổng cửa có hàng
  nghìn ≠ 0.
- **P3 mặc định** (310 lượt, 1.000 ms): ~31 lệnh, 5–15 cửa ở ≥ 90% lệnh, không cửa nào hai lần trong một lệnh, lệnh cuối 1–2 s trước
  đóng, ≥ 80% tổng cửa có hàng nghìn ≠ 0 (đột biến: bỏ bước 4 của §5.3 ⇒ đỏ).
- **P4 `SicboCrowdCeiling`** = một oracle viết lại từ câu chữ ảnh luật (khuôn `BonusReturnTests`) trên 1.000 bộ vị thế ngẫu nhiên; ca
  biết trước: chỉ Tổng 17 1 tr ⇒ +5.367 tr (1 tr × 61 × 88 − 1 tr); chỉ Tài 1 tr ⇒ +1 tr; ×88 không bao giờ nhân Tài/Xỉu/Chẵn/Lẻ/1
  mặt/Bão/Bộ ba.
- **P5 ép trần:** 10⁴ kế hoạch ngẫu nhiên không cái nào vượt `counter_cap`; hình dạng live dưới 5 tỷ giữ ≥ 97% tiền, dưới 2 tỷ ≥ 89%
  (ghim §5.5).
- **P6 `SicboSeatPlan`:** k ∈ [2, 4], `idx` 1..k, cách ≥ 2 s, cuối ≥ 1,5 s trước đóng; tỷ lệ 1 cửa / đặt thêm / 1 phỉnh trong ±5 điểm
  live; mỗi phần thêm ≤ trần hạng; tổng ≤ `mxa`.
- **P7 quy tắc 17:** kiểu đầu vào của `SicboCrowdPlan`/`SicboSeatPlan` không có thành phần `RoundDraw`/`Dice`/`RoundBonus` (phản chiếu).
- **P8 bộ dựng lệnh:** lệnh k nêu "đang giữ + phần thêm" của các cửa của nó; `Taken`/`AlreadyTaken` ⇒ đang giữ := `Stakes`;
  `Refused`/`Busy` ⇒ giữ nguyên; `Malformed` ⇒ đọc lại (kho giả) và đi tiếp từ `idx` lớn nhất + 1; `Unknown` ⇒ dừng.

### 9.2 Test đường tiền (PostgreSQL thật)

- **D1 người đặt nhiều lệnh:** quỹ gửi 30 lệnh `idx` 1..30, mỗi lệnh 10 cửa tổng dồn ⇒ dòng `sicbo_bet` = đúng từng phần thêm; vị thế
  = ký quỹ = Σ; quyết toán = `RoundRules.Settle`; đối soát sạch. Biến thể: lệnh có tổng ≤ đang giữ trên mọi cửa ⇒ `AlreadyTaken`,
  không dòng nào.
- **D2 hai host, cùng quỹ, cùng `idx`:** lô A giữ khoá ví quỹ, chưa COMMIT; lô B chứa lệnh quỹ cùng `idx` khác tổng **và một lệnh người
  thật**. B chờ, rồi lệnh quỹ của B bị từ chối, **lệnh người thật của B vẫn được nhận**; không `23505`; không tiền nào đi hai lần.
- **D3 bot ghế** 100K → 110K → 121K trên Tài: thu 100K, 10K, 11K; giữ 121K; `NewBets` ra ba mục dưới id bot.
- **D4 nén** một ván có quỹ (khuôn `CompactionTests`): lô qua LDG08, N3 giữ, `report.player_day` có dòng của quỹ.
- **D5 host thật** (khuôn `SocketGatewayTests.The_crowd_bets_a_round_…` của P7c): một ván ngắn ⇒ ≥ N lệnh quỹ, `idx` liền từ 1, Σ dòng =
  vị thế, mọi cửa trong kế hoạch có tiền, socket thử nhận `tbr` có mục `"a"`, quyết toán xong đối soát sạch; mất quyền lái giữa ván ⇒
  không lệnh nào sau đó.

### 9.3 Đột biến (≤ 12, chỉ mã tiền mới)

| # | Đột biến | Test phải đỏ |
|---|---|---|
| M1 | Lệnh nêu phần thêm thay vì tổng dồn | D1 (quỹ giữ ít hơn Σ phần thêm) |
| M2 | `idx` không tăng | D1, P8 |
| M3 | "Đang giữ" từ cộng dồn của director, không từ câu trả lời | P8, D5 (đổi quyền lái) |
| M4 | Bỏ đọc lại sau `Malformed` | P8 |
| M5 | Trần bỏ thưởng ×88 | P4, P5 |
| M6 | Trần chỉ tính cửa thưởng, bỏ các cửa thắng khác của bộ xúc xắc | P4 |
| M7 | Bỏ kiểm trần trước mỗi lệnh (chỉ ép lúc lập kế hoạch) | P5 (trạng thái giữa ván) |
| M8 | Bỏ kẹp `mxa` | lệnh vượt `mxa` bị từ chối CẢ lệnh |
| M9 | Bỏ làm tròn 1.000 | P1, P2 |
| M10 | Phần thêm của bot ghế không kẹp trần hạng | P6 |
| M11 | Bỏ `TryTake(407)` | D5 (đếm `bots.bets`) |
| M12 | Bỏ kiểm quyền lái trước lệnh | D5 |

### 9.4 Lộ trình (mỗi bước một commit qua CI; production chỉ bật ở C5)

1. **C1** — V0xx (dòng 407 tắt; ghi nghĩa `side` của game nhà cái), `create-crowd-pools` một quỹ cho 407, `bot-report` tổng theo game
   (+ kết quả nhà theo loại người chơi nếu được duyệt), `VAN-HANH.md` → verify: test lược đồ/cấp quỹ/báo cáo, `LiveMigrationTests`.
   🔴 Trước khi đẩy CI: grep `DELETE FROM game.game_switch` trong tests — khoá ngoại `crowd_settings → game_switch` từng làm đỏ CI P7c
   (`397fc5b`, NHAT-KY P7c triển khai).
2. **C2** — thuần: `SicboCrowdPlan`, `SicboChips`, `SicboCrowdCeiling`, `SicboSeatPlan` + P1–P8.
3. **C3** — `SicboCrowdDirector` + đọc quỹ/vị thế → D1, D2, D4, D5, đột biến M1–M9, M11–M12.
4. **C4** — bot ghế trong `SicboBotDirector` (nhận `SicboRoom`, đọc dòng 407 mỗi ván) → D3, P6, M10.
5. **C5** — production (§9.5).

Staging giữ dòng 407 **tắt**: `sicbo-flow` đòi lúc khoá bàn chỉ có tiền của hai người của nó (`e2e/sicbo-flow.mjs:515-520`).

### 9.5 Cổng giờ đầu (C5)

1. Triển khai (dòng 407 tắt) ⇒ không gì đổi: số dòng/ván Sicbo như cũ.
2. `create-crowd-pools 407 1000000000` ⇒ `reconcile` sạch.
3. Mức thấp: `crowd-settings set 407 peak_stake 30000000`, `peak_bettors 155`, rồi `enabled true --by <tên>`.
4. Sau ~60 ván, tất cả phải đạt:
   - `reconcile` sạch (5 kiểm Sicbo);
   - `bots.bets{game=407, outcome=skipped}` = 0;
   - lệnh quỹ: `refused`/`busy` = 0 (trừ `Malformed` lúc đổi quyền lái, log nêu rõ);
   - cửa có tiền ≥ 50/52 ở ≥ 95% số ván (SQL dưới);
   - tiền của quỹ không phải bội 1.000 = 0 dòng (SQL dưới);
   - log mỗi ván của director (tiền, số lượt, cửa phủ, trường hợp xấu nhất): trường hợp xấu nhất ≤ `counter_cap` ở mọi ván;
   - dung lượng `game.sicbo_bet` + `ledger.*` tăng trong giờ ≈ ước §8 (±50%);
   - bot ghế: 2–4 lệnh mỗi bot ghế, `idx` 1..k;
   - chủ dự án nhìn bàn: phỉnh bay từ ô "người khác", tổng cửa lẻ, ghế có phỉnh bay.
5. Nâng tới mặc định (120 tr, 310) ⇒ lặp cổng một giờ. Tắt: `enabled false` (có hiệu lực từ ván sau).

```sql
-- Cửa có tiền mỗi ván, một giờ qua.
SELECT r.gn, count(*) FILTER (WHERE g.stake > 0) AS gates
  FROM game.sicbo_round AS r JOIN game.sicbo_round_gate AS g ON g.round_id = r.id
 WHERE r.opens_at > now() - interval '1 hour'
 GROUP BY r.gn ORDER BY r.gn;
-- Tiền của quỹ không phải bội 1.000 (phải 0).
SELECT count(*)
  FROM game.sicbo_bet AS b JOIN game.crowd_pool AS c ON c.player_id = b.player_id AND c.game_id = 407
 WHERE b.placed_at > now() - interval '1 hour' AND b.amount % 1000 <> 0;
-- Bot đặt nhiều lệnh trong một ván (bot ghế: 2–4).
SELECT b.round_id, b.player_id, count(DISTINCT b.idx) AS requests
  FROM game.sicbo_bet AS b JOIN identity.player AS p ON p.id = b.player_id
 WHERE p.kind = 2 AND b.placed_at > now() - interval '1 hour'
 GROUP BY b.round_id, b.player_id HAVING count(DISTINCT b.idx) > 1;
```

---

## 10. Phát hiện kèm

1. **Bot mặt dồn tiền vào Chẵn/Lẻ và 1 mặt.** `SicboBotPlan.cs:79-91` cho 60% lựa chọn vào 4 cửa chẵn tiền ngang nhau và 20% vào 1 mặt.
   Với ~130 dòng/ván và tiền trung bình ~0,7 tr/dòng (ước từ `StakeTable` × hệ số × trần hạng, `SicboBotPlan.cs:93-104`,
   `BotPersona.cs:33-55`): bot mặt góp ~90 tr/ván, mỗi cửa Chẵn/Lẻ ~14 tr (live 1,6–2,3 tr, 2,6% tiền bàn), mỗi cửa 1 mặt ~3 tr (live
   0,08–0,3 tr). Đám đông theo hình dạng live không sửa được chỗ này (nó chỉ cộng thêm) ⇒ Q3. Số chính xác đo bằng một câu SQL trên
   production trước khi chốt.
2. **Ghế live bận hơn 2–4 lệnh:** trung vị 5 mục/ghế/ván (p25 3, p75 10). Giữ 2–4 theo chủ dự án; là một hằng, đổi một dòng nếu muốn.
3. **`sicbo-flow`** đòi bàn lúc khoá chỉ có tiền của hai người của nó (`e2e/sicbo-flow.mjs:515-520`) ⇒ bật bàn đông ở staging là đỏ
   phép kiểm đó. Giữ tắt ở staging (V0xx chèn tắt); muốn bật thì phép kiểm phải học trừ tiền người khác.
4. **Đổi quyền lái giữa ván:** `SicboBotDirector` bắn ngay mọi lượt đã quá giờ (`SicboBotDirector.cs:181-186`) — một chùm lệnh, phần lớn
   bị từ chối "khác số" hoặc bị ngân sách bỏ. Vô hại, không sửa ở đây; mã mới bỏ lệnh trễ (§5.4).
5. **Đã kiểm, KHÔNG phải lỗi:** hai host gửi cùng (người, `idx`) không làm hỏng lô của người khác — khoá ví theo người trước phần việc,
   READ COMMITTED (`PostgresLedger.cs:191-206, 558, 607-611`), xếp hai lô lần lượt (§5.4; test D2 ghim điều này).
6. **Tên:** lớp `SicboCrowd` sẵn có là "người ở bàn ngoài socket: bot hiện diện + khán giả" (`SicboCrowd.cs:7-13`). Tầng mới đặt
   `SicboCrowdDirector`/`SicboCrowdPlan`; bảng thuật ngữ ghi rõ hai nghĩa. Đổi tên lớp cũ là việc riêng nếu trưởng nhóm muốn.
7. Server nhận số tiền không phải tổng phỉnh (vd 1.500 — `BetAdmission.cs:250-286` chỉ đòi ≥ tối thiểu, ≤ `mxa`). Client thật không gửi
   được; không sửa ở đây; quỹ và bot ghế tự bảo đảm (P1, P6).

---

## 11. Câu hỏi cho chủ dự án (mục 8)

- **Q1 — Mật độ.** Mặc định theo lời chủ dự án (~1 lệnh/s × 5–15 cửa ≈ 310 lượt phỉnh/ván ≈ 1/6 mật độ live) tốn thêm ~0,1–0,16 GB/ngày
  (~3–5 GB khi giữ 30 ngày). Gần live (~2 lệnh/s × ~30 cửa ≈ 1.880 lượt) tốn ~0,5–0,9 GB/ngày (15–26 GB). **Đề xuất:** mặc định, xem
  bàn thật rồi nâng `peak_bettors` dần nếu còn thưa.
- **Q2 — Trần dao động sổ một ván** (tiền nhà↔nhà, không phải lỗ thật): 5 tỷ (giữ 97,6% tiền live, chỉ hạ Tổng 4/5/6/15/16/17), 2 tỷ
  (giữ 89,7%, các cửa Tổng thấp rõ so với live), hay không trần (thắng lớn nhất ~10,4 tỷ một ván)? **Đề xuất:** 5 tỷ.
- **Q3 — Bot mặt Chẵn/Lẻ và 1 mặt** (§10.1) đang cao gấp ~7 và ~15 lần live. Chỉnh trọng số chọn cửa của bot mặt theo số đo live (một
  bảng, làm cùng đợt này) hay để nguyên? **Đề xuất:** chỉnh — người chơi so với Sunwin sẽ thấy hai họ cửa này lạ.

---

## 12. Thuật ngữ mới (thêm vào `CLAUDE.md` cùng commit mã)

đám đông Sicbo (một quỹ `kind = 3` cược nhiều cửa) → `SicboCrowdDirector` / `SicboCrowdPlan` (khác lớp `SicboCrowd` sẵn có: khách
ngoài socket) · lượt phỉnh (một cửa trong một lệnh của quỹ, một lượt bay) → `Entry` · chồng phỉnh bấm → `SicboChips` · trần dao động
(phần thắng lớn nhất có thể của đám đông một ván) → `SwingCeiling` / `BestCase` · bot ghế (bot đang ngồi ghế, nhiều lệnh/ván) →
`SeatedBot` / `SicboSeatPlan`.

---

## Phụ lục A — Số live theo cửa (18 ván, 22:20–22:38 giờ VN ngày 2026-10-11; chỉ số tổng hợp)

**Trung vị tổng một cửa lúc khoá** (hình dạng `S_g`; Σ = 166,7 tr):

| Họ | Cửa (id) | Trung vị |
|---|---|---|
| Chẵn, Lẻ, Tài, Xỉu | 1, 2, 3, 4 | 2,30 tr · 1,57 tr · 50,81 tr · 57,75 tr |
| Đôi 1–6 | 5–10 | 283K · 310K · 265K · 432K · 529K · 348K |
| Bão bất kỳ | 11 | 3,78 tr |
| Bộ ba 1–6 | 12–17 | 836K · 962K · 855K · 995K · 963K · 962K |
| Cặp 1-2…5-6 | 18–32 | 358K · 351K · 149K · 80K · 55K · 162K · 158K · 51K · 51K · 146K · 196K · 279K · 358K · 384K · 297K |
| 1 mặt 1–6 | 33–38 | 80K · 100K · 264K · 300K · 164K · 207K |
| Tổng 4–17 | 39–52 | 1,66 · 2,18 · 3,86 · 3,79 · 3,63 · 2,90 · 1,55 · 1,08 · 3,44 · 3,22 · 3,57 · 3,64 · 2,13 · 1,94 tr |

**Theo họ:** tổng lúc khoá p25 / trung vị / p75 của các cửa có tiền; mục `"a"` mỗi (khung, cửa): phần trăm số mục (= tần suất lượt),
p25 / p50 / p75 / p90, số phỉnh client vẽ 1 · 2 · 3 · 4 · 5 · 6+ (%), phần trăm có hàng nghìn ≠ 0.

| Họ | Tổng lúc khoá | Mục `"a"` | p25 / p50 / p75 / p90 | Số phỉnh 1·2·3·4·5·6+ | Hàng nghìn ≠ 0 |
|---|---|---|---|---|---|
| Tài/Xỉu | 47,0 / 55,4 / 66,1 tr | 8% | 167K / 410K / 847K / 1,50 tr | 3·6·10·13·13·54 | 69% |
| Chẵn/Lẻ | 0,94 / 1,89 / 3,17 tr | 3% | 10K / 40K / 100K / 200K | 59·21·12·7·1·0 | 26% |
| 1 mặt | 94K / 184K / 318K | 3% | 5K / 10K / 25K / 55K | 75·15·7·2·0·0 | 53% |
| Tổng | 1,91 / 2,67 / 3,72 tr | 47% | 8K / 17K / 51K / 101K | 30·26·19·13·7·6 | 71% |
| Đôi | 269K / 362K / 476K | 9% | 2K / 5K / 10K / 40K | 67·22·8·2·0·0 | 73% |
| Cặp | 87K / 185K / 336K | 9% | 2K / 5K / 11K / 50K | 76·15·6·2·0·0 | 60% |
| Bão | 3,49 / 3,86 / 4,06 tr | 4% | 10K / 25K / 56K / 105K | 17·18·21·17·13·14 | 82% |
| Bộ ba | 811K / 914K / 1,01 tr | 17% | 2K / 9K / 15K / 31K | 47·28·14·7·3·1 | 78% |

## Phụ lục B — Tỷ lệ hoàn trả từng cửa với thưởng đã duyệt (3%, Đôi/Cặp/Tổng, ×2/5/10/88 = 40/30/25/5%)

Tính chính xác trên 216 bộ × mọi cửa thưởng, cùng công thức `BonusReturnTests` (khớp hai số nó ghim: Tài/Xỉu 97,22%, Tổng 7/14 96,94%).

| Cửa | RTP | | Cửa | RTP |
|---|---|---|---|---|
| Tài, Xỉu, Chẵn, Lẻ | 97,22% | | Tổng 4, 17 | 91,67% |
| Đôi | 82,65% | | Tổng 5, 16 | 93,17% |
| Bão bất kỳ | 86,11% | | Tổng 6, 15 | 90,51% |
| Bộ ba | 83,80% | | Tổng 7, 14 | 96,94% |
| Cặp số | 88,80% | | Tổng 8, 13 | 93,65% |
| 1 mặt | 92,13% | | Tổng 9, 12 | 87,00% |
| | | | Tổng 10, 11 | 93,48% |

Lợi thế nhà trên hình dạng live (tiền làm trọng số): **4,99%**.
