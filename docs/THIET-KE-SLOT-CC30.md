# Thiết kế và plan — họ slot trên cổng cc30 ("mitek"): Na Tra (421) trước, rồi Ông Đồ (418) và bảy bản còn lại

Ngày: 2026-11-06 · Trạng thái: HỒ SƠ NỀN — cách server chạy chín bản slot "mitek" trên cổng cc30, các câu hỏi chủ dự án đã chốt (§2) và
plan từng bước có tiêu chí verify. **Chủ dự án duyệt Q1–Q14 theo đề xuất (2026-11-06).** Na Tra: đủ B–K (quyết định chi tiết §3.1, plan §11),
LIVE prod `5ad2f34` (2026-11-06), công tắc 421 đóng chờ chủ dự án thử theo hướng dẫn thử Na Tra (đã xoá ở gói dọn 2C). **Ông Đồ: §16, OD1–OD9 đã duyệt theo đề xuất (2026-11-07); bước B (§16.5), C (V283), D (kho), E (khung, ghế), F (chơi thử), G (lịch sử, đối soát), H (REST), I (admin) xong.**

> **Gói dọn 2C (V732, 2026-12-17):** dòng Hitclub + Go88 không còn game nào của họ slot cc30. Mười bản (421, 418, 429, 433, 432, 330,
> 412, 411, 431, 333) mất công tắc và lease (V732), dây và host (`Cc30SlotsModule`, `Cc30SlotWire`), kho phiên (`Cc30SlotSessionStore`), bộ
> đối soát (`Cc30SlotReconciliation`), trang admin và e2e. Còn lại: luật thuần Na Tra (`Games.Slots/NaTra`, kể cả Jackpot Pick) với bài test
> luật, lõi họ `Games.Slots/Cc30` (`ICc30Slot`, chỉ Na Tra hiện thực), và bảng/hàm/kind sổ cái của họ chờ bước 4. Các phần plan, chơi thử,
> e2e và mở công tắc dưới đây là lịch sử; các thiết kế respin, cascade, ways, Lộc Mã Như Ý và hướng dẫn thử từng bản đã xoá cùng gói.

Hợp đồng dây (có `file:dòng`): [`HOP-DONG-SLOT-CC30.md`](HOP-DONG-SLOT-CC30.md). Họ Slots: [`THIET-KE-MINI-SLOT.md`](THIET-KE-MINI-SLOT.md),
[`THIET-KE-SLOT-LON.md`](THIET-KE-SLOT-LON.md). Cổng cc30: [`THIET-KE-BACCARAT.md`](THIET-KE-BACCARAT.md) §3.1, [`lich-su/THIET-KE-KENO.md`](lich-su/THIET-KE-KENO.md)
§3.1b. Chính sách can thiệp: [`TINH-NANG-CHO-PHEP.md`](TINH-NANG-CHO-PHEP.md).

Mục lục: 1 Tóm tắt · 2 Câu hỏi chờ chốt · 3 Luật Na Tra và RTP · 4 Kiến trúc · 5 Đường tiền · 6 Lược đồ · 7 Kịch bản hỏng · 8 Dây và REST ·
9 Can thiệp, trang admin · 10 Đối soát, nén, lịch sử · 11 Plan Na Tra · 12 Tám bản sau · 13 Tệp dùng chung · 14 Ngoài phạm vi · 15 Rủi ro ·
16 Ông Đồ (418)

## 1. Tóm tắt

- Chín bản dùng chung **khung slot của `cc-common`** (`GameStateManager`, `Director`, `SlotDirector`…): cùng lệnh, cùng phong bì, cùng kiểm
  khung. Khác hẳn họ Slots trên socket MiniGame (1300–1309) và khác họ BT của Sicbo/Keno trên cùng cổng cc30.
- Đơn vị tiền của khung là **phiên chơi** (play session): một lượt thường (`ng`) cùng mọi bước nó mở (chọn kiểu miễn phí `fo`, lượt miễn phí
  `fg`, mở ô `mg`), mỗi bước một lệnh, client đánh số `v` 1, 2, 3… và thoát game nếu lệch (hợp đồng §2.3). Server giữ phiên trong DB.
- Đề xuất đường tiền: **mỗi bước một giao dịch DB nguyên tử**, chuyển phiên bản bằng cập nhật có điều kiện. Tiền người chơi chỉ rời ví ở bước 1
  và được quyết ngay trong bước đó; các bước sau chỉ có tiền **nhà cái / hũ → ví**. Vì vậy **không cần ký quỹ**.
- Hũ Na Tra: 4 tầng × 7 mức hệ số = **28 hũ tiền thật**, mầm in trên ảnh luật, nổ tự nhiên theo luật in; tài khoản kiểu mới, không chạm
  `slot_pool` của Mini Slot / Slot lớn.
- Cổng cc30 phải nhận khoá rút gọn `tkn`/`sId`/`cId` (hiện chỉ đọc `token`/`serviceId`/`commandId`): sửa nhỏ, chỉ thêm, chứng minh bằng test có
  sẵn của năm game cc30 không sửa.
- Bundle có **bản ghi khung thật** của server cũ (5 phiên, hợp đồng §5–§9): dùng làm khung vàng cho dây và để kiểm luật thuần tái hiện đúng từng
  số tiền.

## 2. Câu hỏi chờ chốt

Chủ dự án duyệt cả mười bốn câu **theo cột "Đề xuất"** (2026-11-06): cột đó là quyết định. Can thiệp (set kết quả, auto thua, hũ do admin) là
hợp lệ, không hỏi lại.

| # | Câu hỏi | Đề xuất | Vì sao / đánh đổi |
|---|---|---|---|
| **Q1** | Thứ tự? | **Na Tra trọn vẹn** (luật, RTP, tiền, dây, REST, đối soát, nén, admin, client thật) → **Ông Đồ** (chứng minh phần chung) → Lân Sinh Phú Quý → Bí Ngô Ma Quái → Frankenstein → Momotaro → Santa → Tây Du → Tứ Thần Thú (§12). Mỗi bản: câu hỏi luật → duyệt → mã | Prompt của lead; Na Tra có nhiều tính năng của khung nhất (nâng cấp, chọn miễn phí, hold & spin, chọn hũ). Khảo sát cho thấy tám bản kia chung phong bì, phiên, tiền nhưng **mỗi bản một bộ luật và bộ ô riêng** — không có "phần chung tự động" giữa các bản |
| **Q2** | RTP mục tiêu? | **~93,5% tính cả hũ**, như cả họ Slots; **bằng nhau ở cả 5 mức nâng cấp** (±0,5 điểm) và **hai lựa chọn miễn phí có kỳ vọng ngang nhau** (±1 điểm). Phần lượt thường tính chính xác; phần tính năng mô phỏng ≥ 20 triệu phiên trả tiền, báo ± 1σ | Mức nâng cấp đổi bảng trả (8 xu chỉ ký hiệu thường, 88 xu đủ ký hiệu nâng cấp) nên mỗi mức có trọng số cuộn riêng; client không biết trọng số |
| **Q3** | Hũ? | **Khuôn họ Slots**: tiền thật trong sổ, một tài khoản mỗi (mức hệ số, tầng) = 28 hũ; mầm đúng ảnh luật (MINI 5.000 · MINOR 50.000 · MAJOR 500.000 · GRAND 5.000.000 × hệ số); góp **~1% tổng cược**, chia cho 4 tầng (tỉ lệ chốt ở bước luật); nổ **tự nhiên theo luật in** (§3), người trúng nhận cả hũ, hũ về mầm cùng giao dịch; **Thưởng Thêm 25/50/100% mầm do nhà cái trả**, chỉ cho hũ trúng. Tài khoản kiểu mới **67** và bảng riêng | Luật in nổ theo bài (khác Mô hình A chỉ nổ khi admin đặt, `THIET-KE-HU.md` §0 đã tách slot ra). Bảng riêng vì `slot_pool` khoá `UNIQUE(game_id, stake)`, không có chỗ cho tầng; dùng chung kiểu 28 thì đối soát hũ Mini Slot kêu |
| **Q4** | Mức cược? | Giữ **đủ như client**: 7 hệ số ×1…×1000 (25…25.000 mỗi xu) × 5 mức nâng cấp 8…88 xu ⇒ tổng cược 200…2.200.000; GRAND ở ×1000 = 5 tỷ | Ảnh luật in mầm cho cả 7 hệ số. Muốn nhẹ hơn thì bỏ ×500, ×1000 (server gửi `mBet`, client theo) |
| **Q5** | Bot quay giữ hũ (như Mini Slot)? | **Không trong đợt Na Tra.** Nếu muốn: làm sau, khuôn V175 (bot không bao giờ nổ, lệnh admin không bao giờ cho bot), chỉ ở mức ×1, ×5, ×10 | 28 hũ mỗi bản, chín bản ⇒ nhịp và chi phí khác hẳn Mini Slot; không cần để client chạy đúng |
| **Q6** | Trang admin? | **Mở rộng trang Mini Slot**, không trang mới: thêm ô game Na Tra — Đang chơi, Lãi lỗ, Chỉnh cầu (28 hũ; lệnh lượt thường kế của một người: *Thiên Kiếp + hũ trúng*, *≥ 6 Scatter vào màn chọn*, *15 Scatter*, *không trúng gì*), Người chơi trong kỳ; auto thua % ở mục Auto thua chung | Khuôn trang Mini Slot bản 2 và Thần Tài (V174, V222) |
| **Q7** | Chơi thử? | Server trả **phiên ảo**: rút và tính như thật, không tiền, không dòng DB, ví ảo 200 tr và hũ ảo bằng mầm giữ trong bộ nhớ của socket (đúng hình khung TDATA có `wallet`, `trialJpl`). Làm **sau lõi**, trước bàn giao. *Khi làm (bước F): client tự giữ ví thử và không đọc `wallet` của khung ⇒ server không giữ ví, gửi `wallet: []` (§8)* | 5 phiên đầu client tự phát lại bản ghi; từ phiên thứ 6 nó gửi `ngt`…, không ai trả thì 10 s rồi "lỗi hệ thống" (hợp đồng §12). Như Q12 của Thần Tài |
| **Q8** | Thiên Kiếp? | Chỉ vào khi lượt thường **có Wild**, xác suất tăng theo số Wild (số chốt ở bước luật). Bàn 15 ô **đúng cấu tạo client**: 3 ô mỗi hũ + 3 ô Thưởng Thêm; ô khoá (MAJOR, GRAND ở mức 8–18; ô thưởng chưa mở) **có thể lật ra nhưng không bao giờ trúng** — vòng dừng khi một hũ mở khoá đủ 3 ô. **Server rút sẵn thứ tự lật lúc kích hoạt** ⇒ hũ trúng chốt ngay ở lượt thường; ô nào người chơi bấm cũng nhận giá trị kế tiếp; tiền trả ở lần lật cuối | Đúng IMG 3, 5, TDATA (giá trị 1–4 hũ, 5–7 thưởng) và `MiniTable9929.ts:116-149` (ô khoá `33 44 55 66 77`). Rút sẵn giúp lệnh admin "Thiên Kiếp + hũ" chính xác và gửi lại cùng lệnh ra cùng khung. Cách khác: không bao giờ lật ô khoá |
| **Q9** | 15 Scatter trên lưới thường nổ hũ nào? | **Hũ cao của cặp**: Tử Hỏa ở mức 8–18, Lam Hỏa ở 38–88 — cùng luật Luyện Công / Đại Chiến (IMG 7, 8) | IMG 5 ghi "Xích Hỏa / Tử Hỏa" và "Thanh Hỏa / Lam Hỏa" mà không nói chọn thế nào. Cách khác: rút một trong hai. Thực tế gần như chỉ xảy ra khi admin ép |
| **Q10** | Đại Chiến? | 8 lượt; Na Tra là Wild + Scatter; **mỗi Na Tra trả giá trị = tổng xu Scatter lúc vào × giá xu** và cộng vào "bí kíp" `tsc`; ≥ 3 Na Tra **+3 lượt**; mỗi Na Tra có xác suất nhỏ nổ hũ (Tử Hỏa / Lam Hỏa theo mức), số chốt ở bước luật | Khớp từng số TDATA phiên 4 (108 xu × 2.500 mỗi Na Tra; `tsc` 108 → 864) và IMG 8 |
| **Q11** | Luyện Công? | 6 lượt; lửa tím giữ Scatter lúc vào; xanh lá = Σ tím; xanh lam = Σ mọi lửa **trước** lượt đó; ô +1 SPIN thêm 1 lượt (không đặt lại số lượt); 15 ô đều là lửa ⇒ nổ Tử Hỏa / Lam Hỏa theo mức; **tiền = Σ xu × giá xu, trả ở lượt cuối** | Khớp từng số TDATA phiên 3 (19.920 xu × 2.500 = 49.800.000) và IMG 7 |
| **Q12** | Phiên bỏ dở (rớt mạng giữa Thiên Kiếp, màn chọn, lượt miễn phí)? | **Giữ trong DB**, vào lại game client tự chạy tiếp (đúng client, hợp đồng §11.3); không tự chơi hộ. Tiền đã thắng ở các bước trước đã ở ví | Đơn giản, đúng hành vi gốc. Cách khác: tự chơi nốt sau 24 giờ (thêm vòng quét) |
| **Q13** | Lịch sử? | Trong game: 4 REST như client (danh sách phiên, chi tiết bước, tóm tắt, lịch sử hũ của game). Popup "Lịch sử chơi": **một dòng mỗi phiên**, mã **`NT`** (Na Tra) — bản sau `OD` Ông Đồ, `TY` Tây Du, `TU` Tứ Thần Thú, `LS` Lân Sinh Phú Quý, `FK` Frankenstein, `SH` Santa, `MO` Momotaro, `BM` Bingo Ma Quái | `TT`, `TD` đã có chủ (`HistoryRounds.cs`); chữ do dự án đặt, chủ đổi được |
| **Q14** | (báo trước, kỹ thuật) Cổng cc30 dùng chung | `Cc30Session` đọc thêm `tkn`/`sId`/`cId` khi không có `token`/`serviceId`/`commandId`; ghế slot **không gia hạn token** (client slot giữ token cố định, hợp đồng §16.1). Không đổi hành vi Sicbo, Baccarat, Roulette, Keno, Xèng: test có sẵn của chúng xanh **không sửa**. *Khi làm (E1): socket **giữ** token client slot chụp lúc `jg` suốt đời (`Cc30Tokens.Pin`) và vẫn gia hạn theo lịch cho popup REST* | Không có cách cắm khác: client gửi đúng các khoá đó |

## 3. Luật Na Tra và RTP

**Rút:** mỗi ô rút độc lập theo trọng số của cuộn đó (`WeightedSymbols` của họ), RNG mật mã tiêm vào; **mỗi mức nâng cấp một bộ trọng số**
(ký hiệu khác nhau theo mức: hợp đồng §14). Wild `K` chỉ ở cuộn 2–4 (như dải cuộn của client). Giá trị Scatter rút trong bộ của mức
(`RANDOM_ACTIVE_SYMBOL`).

**Đọc một lượt thường** (thuần, cùng đối số luôn ra cùng kết quả):
1. 243 cách: mỗi ký hiệu trả tiền `S`, đếm số ô của `S` hoặc Wild ở từng cuộn từ cuộn 1, dừng ở cuộn đầu tiên không có; ≥ 3 cuộn ⇒ tiền =
   (tích số ô) × xu bảng trả × giá xu. Mỗi ký hiệu một dòng `pl` (hợp đồng §5). Wild không tự trả (bảng không có Wild).
2. Scatter: đếm cả 15 ô; ≥ 6 ⇒ `fso [1,2]`; = 15 ⇒ nổ hũ (Q9).
3. Có Wild **và lượt không vào màn chọn** ⇒ rút có vào Thiên Kiếp không (Q8); có ⇒ rút sẵn bàn và thứ tự lật (§3.1).
4. Tiền bước 1 = dòng + hũ 15 Scatter (nếu có). `wsc`/`wsa` chỉ hiển thị.

**Các bước sau** (thuần, trạng thái phiên đi vào và đi ra): `ChooseOption(opt)`, `FreeSpin(state, random)` (Đại Chiến), `TopUpSpin(state,
random)` (Luyện Công), `OpenCell(state, cell)` (Thiên Kiếp). Trạng thái phiên là một bản ghi bất biến tuần tự hoá được (lưu DB, §6).

**Kiểm luật bằng bản ghi thật (TDATA):** cho đúng ma trận / giá trị lửa của 5 phiên, luật thuần phải ra **đúng từng số** `pl`, `wa`, `fa`, `wat`,
`tsc`, `ssi`, `s1`, `s2` như server cũ.

**RTP** (bước B): lượt thường tính chính xác (các ô độc lập ⇒ phân bố số ô mỗi ký hiệu mỗi cuộn là nhị thức, ghép theo cuộn); Thiên Kiếp và hũ
tính từ tần suất × giá trị; Đại Chiến, Luyện Công mô phỏng (chuỗi Markov, ≥ 20 triệu phiên trả tiền kèm tính năng). Báo theo từng mức nâng
cấp: dòng, Đại Chiến, Luyện Công (cho thấy hai lựa chọn ngang nhau), Thiên Kiếp, hũ góp + nổ, tổng ± 1σ; tần suất mỗi tính năng và mỗi tầng hũ.
Trọng số và các xác suất là **dữ liệu**, chỉnh được không đổi logic.

### 3.1 Quyết định chi tiết của bước B (2026-11-06)

Mã: `backend/src/Games.Slots/Cc30/` (phần chung: `CoinBet`, `BetLadder`, `JackpotTier`, `JackpotLadder`, `WaysTable`, `ICc30Slot`) và
`backend/src/Games.Slots/NaTra/` (`NaTraGame`, `NaTraLevel`, `NaTraSpin`, `JackpotPick`, `FreeGame`, `TopUp`). Bài kiểm:
`NaTraRecordedTests` (5 phiên TDATA), `NaTraRulesTests`, `NaTraRtpTests` (`backend/tests/Games.Slots.Tests/`).

**Rút từ nguồn (không phải lựa chọn):**

- Góp hũ = **1% tổng cược của lượt trả tiền**, chia MINI 0,5% · MINOR 0,2% · MAJOR 0,1% · GRAND 0,2%. Nguồn: TDATA `trialJpl` ở cược "55" tăng
  +1.100 / +440 / +220 / +440 mỗi lượt 220.000. Các bước sau không góp. Mỗi tầng làm tròn xuống; phần lẻ ở lại nhà cái (lượt rẻ nhất 200 chỉ
  góp 1 vào MINI).
- Xanh lam = Σ tím + Σ xanh lá (kể cả xanh lá rơi cùng lượt) + Σ xanh lam **các lượt trước**. Nguồn: TDATA phiên 3, khớp cả 6 bước (hai xanh
  lam cùng lượt đều 2.988). Chữ hướng dẫn trong Config (`SCATTER_WIND`) nói gọn hơn; bản ghi thật thắng.
- ≥ 3 Nguyên Thần ⇒ đúng **+3 lượt** (`FreeWriter9929.ts:109-132`); `fta` tăng theo.
- `cOp` là chỉ số ô 0–14 (`MiniTable9929.initBoxes`), `bMx` đánh theo ô. Ô khoá gửi đúng giá trị khoá (33, 44, 55, 66, 77): client đếm theo giá
  trị khi tự điền các ô chưa mở (`MiniTable9929.updateCurrentMatrix`).
- Mã 7, 8, 9 = A, K, Q (sprite `staticSymbols/normal/7–9.png`), trả 5 / 9 / 12 xu (IMG 2; Config không có dòng này).

**Lựa chọn của làn (client không quyết, không thấy):**

- Mỗi ô rút độc lập theo bảng của cuộn (cuộn 1, 5 không có Wild). Mỗi mức nâng cấp một bộ bảng (`NaTraLevel`).
- Thiên Kiếp chỉ xét khi lượt **có Wild và không vào màn chọn**. Client chịu được cả hai cùng lượt (`SlotGameWriter9929.ts:283-315`), nhưng đường
  đó chưa ai thử; `bg` do server quyết. Cơ hội = số Wild × hệ số phần triệu của mức.
- Hũ trúng của Thiên Kiếp rút theo trọng số của mức: 8–18 xu Xích Hỏa 85 · Tử Hỏa 15; từ 38 xu 160 · 34 · 5 · 1. Rồi xáo bàn 15 ô tới khi hũ
  mở khoá đầu tiên đủ 3 ô là hũ đó; mọi thứ tự lật kết thúc ở hũ đó đều đồng khả năng. Ô khoá lật ra được nhưng không bao giờ trúng.
- Thưởng Thêm **cộng dồn** (25 + 50 + 100, tối đa 175%), chỉ trả cho hũ trúng: phần trăm × mầm của hũ đó, nhà cái trả (`JackpotPop.Boost`).
- 15 Scatter: nổ hũ cao của mức **và** mở màn chọn (vì ≥ 6).
- Đại Chiến: mỗi Nguyên Thần một lần rút nổ hũ (phần triệu theo mức), dừng ở lần nổ đầu ⇒ tối đa một lần nổ mỗi lượt. Dải cách thắng phải có ít
  nhất một ký hiệu thật (Nguyên Thần đứng riêng không trả) — luật chung của họ (`LinePays`).
- Luyện Công: mỗi ô trống mỗi lượt rơi xanh lá 2% · +1 SPIN 1,5% · xanh lam theo mức (5,36–8,06%) · còn lại trống. Ô +1 SPIN trống lại sau lượt.
  **Kín 15 ô thì Luyện Công dừng ngay** (không còn ô để rơi) và nổ hũ cao. Tiền trả ở lượt cuối.
  Xanh lá ít vì một xanh lá chỉ thêm một phần tím mà chiếm một ô. Khi xanh lá ngang xanh lam, bàn kín và nổ Lam Hỏa tới 1 trong 160 phiên Luyện Công.
  Hai hướng đã thử và loại: chỉ giảm xanh lá; làm ô cuối khó rơi (muốn bù giá trị thì xanh lam phải 30%, bàn càng mau kín).
- Thứ tự dòng `pl` theo bảng trả. TDATA có thứ tự khác, nhưng client đọc từng dòng độc lập (`SlotUtils.convertPayLineAlways`).

**RTP chính xác** (C# `NaTraRtpTests`, khớp mô hình Python của làn tới 4 chữ số). Hũ tính bằng mầm, cộng 1% góp hũ: phần hũ trả trên mầm đúng
bằng phần đã góp.

| Mức | Xu | Dòng | Đại Chiến | Luyện Công | Thiên Kiếp | Tổng nếu chọn ĐC / LC | Màn chọn | Thiên Kiếp | Kín bàn LC |
|---|---|---|---|---|---|---|---|---|---|
| 1 | 8 | 57,52% | 30,03% | 30,04% | 4,94% | 93,50% / 93,51% | 1/223 | 1/1.189 | 1/2.500 |
| 2 | 18 | 57,52% | 29,94% | 29,93% | 5,04% | 93,50% / 93,49% | 1/185 | 1/518 | 1/830 |
| 3 | 38 | 57,50% | 29,99% | 30,00% | 5,02% | 93,51% / 93,52% | 1/161 | 1/1.188 | 1/625 |
| 4 | 68 | 57,53% | 30,03% | 30,06% | 4,94% | 93,49% / 93,52% | 1/156 | 1/834 | 1/370 |
| 5 | 88 | 57,55% | 30,08% | 30,06% | 4,90% | 93,53% / 93,50% | 1/159 | 1/897 | 1/435 |

- Ở 38–88 xu, mầm Lam Hỏa gấp 2.300–5.300 lần một lượt cược. Phần hũ (tính bằng mầm, Thiên Kiếp gồm cả) chiếm 8,2–10,2% RTP khi luôn chọn
  Luyện Công, trong đó "kín bàn ⇒ Lam Hỏa" là 3,3–5,2%; khi luôn chọn Đại Chiến là 5,6–6,3%. Đó là bản chất của luật in (IMG 7), không phải lỗi
  bảng.
- Lam Hỏa ở 88 xu nổ khoảng 1 trong 50 nghìn lượt nếu luôn chọn Luyện Công, khoảng 1 trong 115 nghìn nếu luôn chọn Đại Chiến.

**Mô phỏng** (`NATRA_RTP_SPINS=20000000`: 20 triệu lượt trả tiền mỗi mức, 100 triệu tổng, cả hai lựa chọn chơi từ cùng một lần vào):
- Phần dòng thắng lệch −0,6σ…+0,2σ quanh số chính xác (σ ≈ 0,04 điểm).
- Phần không tính hũ của hai lựa chọn nằm trong ±1,8σ.
- Tần suất màn chọn, Thiên Kiếp, số lượt Đại Chiến mỗi lần vào đều khớp.
- Kiểm riêng từng tính năng (4 triệu phiên mỗi lần): Đại Chiến lệch ±0,8σ. Luyện Công gộp 20 triệu phiên lệch +1,45σ; kín bàn 1/516–1/523,
  số chính xác 1/523.
- 🔴 `System.Random` có hạt (bộ sinh trừ kiểu cũ của .NET) kéo phần dòng thắng xuống −1,8σ…−4,8σ ở **cả năm** mức. Bộ sinh mật mã và
  xoshiro256** thì quanh 0. Các bài thống kê của làn dùng `Xoshiro` (`Cc30TestRandom.cs`). Tiền thật luôn dùng `RandomNumberGenerator`.

## 4. Kiến trúc

Tầng họ không ghi gid (`CLAUDE.md` §2). Phần chung của khung mitek là tầng họ, đặt trong thư mục `Cc30`; phần riêng một bản ở thư mục của bản.

```
src/Games.Slots/
  Cc30/                         khung chung, thuần
    Ways                          đọc 243 cách (và 1024… cho bản 4×5 nếu có)
    ColumnMatrix                  ma trận theo cột, hàng 0 ở trên
    CoinBet                       mức hệ số × mức nâng cấp, giá xu, tổng cược
    JackpotTier                   Mini · Minor · Major · Grand
    PlaySession / IPlaySessionRules   máy phiên: bước 1 → các bước sau, phiên bản, xong
  NaTra/                        luật Na Tra: bảng trả theo mức, trọng số, Thiên Kiếp, Đại Chiến, Luyện Công
src/Platform.Infrastructure/Games/Slots/Cc30/
  Cc30SlotSessionStore          một giao dịch mỗi bước (mọi bản)
  Cc30SlotPoolReader, Cc30SlotHistoryStore
  Reconciliation/LedgerReconciler.Cc30Slot.cs
src/Platform.GameHost/Games/Slots/Cc30/
  Cc30SlotGame : ICc30Game      MỘT lớp, mỗi bản một thể hiện (dịch vụ, gid, luật) — không ghi gid
  Cc30SlotSeat : ICc30Seat      jg, ng, fo, fg, mg, glt; chơi thử ngt, fot, fgt, mgt, lgt (rg khi bản đầu tiên cần, §12)
  Cc30SlotTrial                 chơi thử của một socket: phiên + 28 hũ ảo trong bộ nhớ (Q7, §8)
  Cc30SlotFrames                khung vào game, state-updated, state-pushed, error-pushed, jackpot-updated
  Cc30SlotJackpotPump           đẩy jackpot-updated trên kênh hũ
  Cc30SlotRest                  4 đường REST, định tuyến theo serviceId
src/Platform.GameHost/Games/Slots/NaTra/   NaTraWire: phần khung riêng (ô s1/s2/tsc/eba…)
src/Platform.Protocol/Slots/Cc30/          tên ô tường minh (cId, sId, mx, pl, s0, isF…)
```

- `Games.Slots` đã có trong solution, Dockerfile, `DependencyRulesTests` ⇒ không thêm dự án (vẫn chạy `python -B tools/test_service_tags.py`).
- Dùng lại của họ: `IRandomSource`, `CryptoRandomSource`, `WeightedSymbols`, `OutcomeSource`. **Không** dùng `SlotSpinStore`, `slot_pool`,
  `slot_spin`: hình phiên khác (nhiều lệnh, có phiên bản), và để hành vi Mini Slot / Slot lớn không đổi một dòng.

### 4.1 Đăng ký

`Program.cs`/hosting thêm một dòng mỗi bản trước `AddCc30` (như Keno, Xèng); kiểm khởi động có sẵn bắt trùng `ServiceId`. Bản đăng ký chỉ là
dữ liệu: `("9929", gid 421, NaTraRules)`.

### 4.2 Sửa cổng cc30 (phần chung, chỉ thêm)

- `Cc30Session.HandleAsync`: `token ?? tkn`, `serviceId ?? sId`, `commandId ?? cId`. Lệnh họ BT không bao giờ mang ba khoá rút gọn (trừ
  `exTkn`, đã xử lý trước).
- Ghế slot: `Seated` = false ⇒ không gia hạn theo lịch; ghế không xin gia hạn lúc vào. Token của socket giữ nguyên ⇒ token client slot đã chụp
  luôn hợp lệ khi login còn sống.
- Kênh hũ: client mở `presence-…` ⇒ namespace `/p-…`, cổng đã nhận mọi `/p-*` (`Cc30Connection.cs:326-327`).
- Kiểm: `SicboGatewayTests`, `BaccaratGatewayTests`, `RouletteGatewayTests`, `KenoGatewayTests`, test cổng Xèng, `Cc30TokensTests`,
  `Cc30CodecTests` xanh không sửa; bài mới: lệnh slot qua cổng thật; đột biến bỏ nhánh `sId` ⇒ đỏ.

## 5. Đường tiền

### 5.1 Phiên — bước 1 (lượt thường `ng`), một giao dịch

1. Khoá theo `account_id` tăng dần: ví chính, `HouseCapital`, các hũ của mức hệ số đó.
2. Trong giao dịch: login còn sống, công tắc mở; **không có phiên dở** của (người, game) (chỉ mục duy nhất từng phần); số dư đọc dưới khoá đủ
   tổng cược `S`.
3. Cần gạt (§9) → ma trận → đọc lượt → Thiên Kiếp rút sẵn / màn chọn / nổ hũ.
4. Bút toán (`C` góp hũ chia 4 tầng, `W` tiền dòng, `J` hũ nổ, `T` bù hũ về mầm):

   | Tài khoản | Bút toán |
   |---|---|
   | Ví | `−S + W + J` |
   | Hũ (4 tầng) | `+C − J + T` |
   | `HouseCapital` | `+(S − C) − W − T` |

5. `INSERT` phiên (`version` 1, trạng thái, `finished` nếu không có tính năng) + bước 1; `COMMIT`, rồi mới trả khung (rule 19).

🔴 **Lượt trả đúng bằng tiền cược ở bản không có hũ** (2026-12-28, Khủng Long 633): mọi bút toán triệt tiêu (ví `−S + S`, nhà cái `S − S`,
không hũ nào nhận phần góp), mà sổ cái không nhận giao dịch không tiền (`PostingRules.Normalize`). Trước đó lượt ấy ném lỗi, không ghi gì,
client xin lại và nhận một lượt rút khác. Giờ có **hai lối ghi**: lối qua sổ cái thấy không có gì để chuyển thì huỷ, và chính lượt đã rút được
ghi bằng một giao dịch thường (`SpinWithoutMoneyAsync`): cùng khoá ví và nhà cái (`ledger.lock_accounts`), số dư đọc dưới khoá, không có giao
dịch sổ cái, như một bước sau không tiền. Lượt đã rút được dùng lại khi cần gạt, lệnh và phần mang theo còn như lúc rút; **không rút lại vì
kết quả là 1,0×**: rút lại là âm thầm bỏ mọi kết quả đúng bằng cược và tỉ lệ trả lệch khỏi số đã đo. Bản có hũ không gặp vì phần góp luôn còn
một bút toán.

### 5.2 Các bước sau (`fo`, `fg`, `mg`)

Đã viết ở bước D (`Platform.Infrastructure/Games/Slots/Cc30/Cc30SlotSessionStore.cs`), theo khuôn kho phiên Trên Dưới:
- Đọc phiên đang mở; lệnh phải là lệnh phiên chờ (màn chọn chờ `fo`; còn lượt chờ `fg`; Thiên Kiếp chờ `mg`), sai ⇒ từ chối, không ghi gì.
- Luật quyết bước **trước giao dịch**, trên phiên vừa đọc; rút ngẫu nhiên một lần, nên gửi lại khi kết quả không rõ mang đúng bước đó.
- Bước có tiền: một giao dịch sổ cái, khoá ví, nhà cái và hũ có thể nổ. Bút toán: ví `+W (+J) (+B)`, hũ `−J + T`, nhà cái `−W − B − T`;
  `B` = Thưởng Thêm. Hũ trả hết số nó giữ (ít nhất là mầm) rồi được nhà cái đưa về mầm.
- Bước không tiền (`fo`, phần lớn `mg`, mọi bước Luyện Công trừ bước cuối): một giao dịch riêng, không có giao dịch sổ cái (sổ cái không nhận
  giao dịch không tiền).
- Cả hai đường: `UPDATE phiên SET version = v, … WHERE id = … AND version = v − 1 AND status = 1`, kiểm đúng 1 dòng (rule 18); `INSERT` bước `v`.
  Cùng giao dịch. Không đúng 1 dòng ⇒ có lệnh khác vừa đi trước ⇒ đọc lại và quyết lại, tối đa 3 lần, rồi từ chối `Busy`.

### 5.3 Chống trùng và gửi lại

- Mỗi bước nhớ `cId` của lệnh: `UNIQUE (player_id, command_id)` trên bảng bước. Lệnh tới: tìm bước theo `cId` trước tiên — có ⇒ trả lại **đúng
  bước đã lưu**, không rút lại, không tiền. Hai lần gửi cùng `cId` chạy cùng lúc: một lần ghi, lần kia vấp khoá duy nhất rồi đọc lại bước đó.
- Khoá sổ cái `cc30slot:<phiên>:<v>` (một bước một khoá; sổ cái đòi khoá dài 8–200 ký tự, nên không dùng `c3s:`).
  - Lượt trả tiền: nội dung gồm mọi giá trị lệnh nêu; số rút trong giao dịch nên không vào nội dung.
  - Bước sau: nội dung gồm cả quyết định (tiền thắng, hũ, băm SHA-256 của điều bước cho thấy). Quyết định khác dưới cùng khoá ⇒ xung đột ⇒
    ghi cảnh báo, đọc lại, không bao giờ bù trừ.
- `glt` đọc bước mới nhất của phiên mới nhất ⇒ `state-pushed` với khung đó và `cIdt` = `cId` của bước ấy. Nếu lệnh client đang chờ chưa tới
  server, `cIdt` khác nên client hỏi lại (hợp đồng §11.2).
- Kết quả không rõ (rule 10): gửi lại **cùng khoá**, tối đa 3 lần. Vẫn không rõ thì ném ra; host không trả lời ⇒ client PANIC ⇒ `glt` đọc ra
  sự thật.
- Từ chối (không ghi gì): `InvalidBet`, `GameClosed`, `SessionEnded` (login không sống), `InsufficientFunds`, `SessionOpen` (lượt trả tiền khi phiên
  còn chờ), `NoSession`, `OutOfTurn`, `Busy`.

### 5.4 Số dư

Tham chiếu sổ cái **mới, kiểu 25** (`Cc30SlotSession`, id phiên): `LedgerBalancePublisher` đẩy số dư sau COMMIT như mọi game (client tạm dừng nhãn
ví tới khi phiên xong, hợp đồng §11.4). Không dùng kiểu 15 (bị bỏ không đẩy).

## 6. Lược đồ (V280, game đóng sẵn)

Đã viết ở bước C (`backend/src/Platform.Infrastructure/Persistence/Sql/V280_cc30slot.sql`; kiểm: `Cc30SlotSchemaTests`).

- `ledger.account_kind (67, 'cc30_slot_jackpot', false, false)`; `AccountKind.Cc30SlotJackpot = 67`; `LedgerReferenceKind.Cc30SlotSession = 25`.
- `game.cc30_slot_pool`:
  - `id` là chủ tài khoản 67; `game_id`, `bet_level` 1–9, `tier` 1–4, `seed`, `contribution_bp`; `UNIQUE(game_id, bet_level, tier)`.
  - 28 dòng của 421, khớp `NaTraGame.Pools` (bài kiểm giữ hai bên trùng nhau).
  - Tài khoản hũ tạo lười trong giao dịch (`EnsureAccountAsync`), như Mini Slot.
- `game.cc30_slot_session`:
  - Cột: `id` (lấy từ sequence trước giao dịch; tham chiếu 25), `public_id` uuid (khung `id`), `game_id`, `player_id`, `login_id`, `bet_level`,
    `extra_level`, `coin`, `total_bet`, `version`, `status` (1 mở · 2 xong), `next_command` (`PlayCommand` đang chờ; NULL khi xong), `won`,
    `outcome_from` (của lượt trả tiền), `business_day`, `opened_at`, `stepped_at`, `finished_at`.
  - `state jsonb` là bản ghi trạng thái riêng của bản, chỉ trạng thái tính năng; **mọi số tiền ở cột có kiểu**.
  - Chỉ mục duy nhất: một phiên mở mỗi (người, game).
- `game.cc30_slot_step`:
  - Khoá chính `(session_id, version)`; `command_id` với `UNIQUE(player_id, command_id)`; `command`, `argument`.
  - `shown jsonb` là bản ghi riêng của bản về điều bước cho thấy; khung dây dựng lại từ đây, lần đầu và lúc gửi lại như nhau.
  - Tiền: `contribution` (chỉ lượt trả tiền), `won`, `jackpot_tier` + `jackpot_won` (đi cùng nhau), `boost` (chỉ khi nổ), `top_up`.
- Trigger chỉ khẳng định (BEFORE không tác dụng phụ):
  - phiên mở bằng lượt trả tiền (`version` 1) và chỉ khi công tắc mở;
  - mỗi lần cập nhật phiên = đúng +1 phiên bản; điều phiên mở ra không đổi; `won` không giảm; phiên xong bất biến;
  - bước phải đúng phiên bản hiện tại của phiên và đúng người chơi; bước chỉ `INSERT` (quyền).
- `game.cc30_slot_lever` (auto thua %), `game.cc30_slot_force` (lệnh lượt kế: `kind` của bản, `tier`; một lệnh chờ mỗi (game, người)).
- `game.game_switch` 421 **đóng**; `game.session_game` thêm 421 (game-probe, game-status: "phục vụ theo phiên người chơi", không sửa kịch bản).
- Migration: `V280_cc30slot.sql` `20261106150000_Cc30Slot`; `V281_cc30slot_compaction.sql` `20261106151000_Cc30SlotCompaction`;
  `V282_cc30slot_admin.sql` `20261106152000`. V283–V289 cho tám bản sau (mỗi bản: hũ, công tắc, `session_game`; gộp hai bản một migration
  khi cùng đợt).
- 🔸 **Dấu EF dời sang `15xxxx`** (2026-11-06, đề xuất gửi lead, chờ lead chốt). Dải `11xxxx` được cấp xếp trước Kỳ Lân (`12xxxx`, LIVE).
  V280 chỉ tạo bảng và dòng mới nên thứ tự không đổi kết quả; nhưng V281 thay các hàm nén dùng chung (`CREATE OR REPLACE`, chạy sau thì
  thắng) nên **phải** xếp sau hàm nén có dấu cao nhất: `QilinCompaction` `121000`, và `XiHoangGiaCompaction` `125000` nếu làn đó gộp
  trước. Dải đã có người giữ trên origin: Xì Hoàng Gia `124000`/`125000`, Chỉnh cầu Sicbo `130000`/`131000`, Slot lớn Avenger `14xxxx`.

## 7. Kịch bản hỏng

| Kịch bản | Xử lý | Bài test (PostgreSQL thật) |
|---|---|---|
| Mất câu trả lời `ng` sau COMMIT | client PANIC ⇒ `glt` ⇒ `state-pushed` khung đã lưu | `A_lost_spin_answer_is_told_by_glt` |
| Gửi lại cùng `cId` | trả khung đã lưu, không tiền lần hai | `Same_command_is_answered_from_the_step` |
| Hai lệnh `fg` cùng lúc (hai socket) | khoá dòng phiên; lệnh sau thấy phiên bản đã đổi | `Two_free_spins_at_once_play_one_step` |
| `ng` khi còn phiên dở | từ chối, không ghi gì | `A_spin_with_an_open_session_is_refused` |
| Giết phiên DB ở từng điểm | rollback: phiên, hũ, ví nguyên | `Killed_step_leaves_nothing` (`pg_terminate_backend`) |
| Lỗi nối giữa Thiên Kiếp / Luyện Công | phiên ở DB; vào lại ⇒ `<userId>` ⇒ client chạy tiếp | `Open_session_is_resumed_on_join` |
| Hai lượt nổ cùng hũ | khoá hũ xếp hàng; lượt sau nhận mức sau lượt trước | `Two_pops_of_one_pool` |
| Lệnh sai trạng thái (`mg` khi không có Thiên Kiếp…) | `error-pushed`, không ghi | `A_step_out_of_turn_is_refused` |
| Đọc lỗi trên đường tiền | ném lỗi (rule 20); đọc cần gạt lỗi ⇒ lượt trả tiền **không chạy** (cả giao dịch dừng, không tiền nào đi, client hết giờ rồi hỏi `glt`): phanh hỏng thì đóng (rule 16). *Bước K sửa tài liệu cho khớp mã: bản trước ghi "quay không can thiệp" — không đúng mã và không có bài test tên đó* | `A_paid_spin_killed_anywhere_applies_nothing_and_the_same_command_applies_it_once` |
| Lỗi DB tạm ở vòng đẩy hũ | Warning (`DatabaseWork.IsTransient`), không Error | bài host với DB giả |

## 8. Dây và REST

- Khung đúng hợp đồng §3–§11, **khoá rút gọn như TDATA**; tên sự kiện đầy đủ (`client-join-game-result`, `state-updated`, `state-pushed`,
  `error-pushed`) — cả khung r011 lẫn `slotlib` của Frankenstein nhận; cập nhật hũ gửi **`jud`** (r011 dịch sang `jackpot-updated`, GSS:387-394;
  `slotlib` chỉ nghe `jud`, hợp đồng §15.5). Cổng cc30 chỉ có **một mã hoá** (JSON trong phong bì XOR, HOP-DONG-SICBO §3.2): "hai codec" của
  socket MiniGame không áp ở đây.
- Khung vàng: dựng lại 5 phiên TDATA từ trạng thái lưu ⇒ so từng khoá. Bản ghi là **chính tệp của client**, chép nguyên từng byte
  (`tests/Platform.GameHost.Tests/Slots/TutorialData9929.json`, kiểm SHA-256). Khung trả tiền bỏ 6 ô của chơi thử (`bt`, `rt`,
  `isTrialMode`, `wallet`, `trialJpl`, `trialJplWin`); mọi khung bỏ 2 ô của hướng dẫn (`enableOption` khoá lựa chọn theo bài dạy,
  `isFinishedTutorial` kết thúc hướng dẫn).
- Công tắc đóng: `jg` vẫn trả khung vào game (để client không treo), `ng` ⇒ `error-pushed 0029` (bảo trì).
- **Chơi thử** (Q7, bước F) — `Cc30SlotTrial`, một cho mỗi socket, chỉ trong bộ nhớ:
  - Client tự phát lại 5 phiên TDATA; từ phiên thứ 6 mới gửi `ngt` {`bId`} / `fot` {`opt`} / `fgt` / `mgt` {`cOp`} (GSS:461-559).
  - Rút và tính bằng chính luật của bản, không lệnh admin, không auto thua.
  - 28 hũ ảo bắt đầu ở mầm, mỗi lượt góp như hũ thật; nổ thì trả cả hũ rồi về mầm. TDATA chơi đúng như vậy: 28/28 khung khớp từng
    `trialJpl`, kể cả 3 lần nổ.
  - Khung = khung trả tiền + `bt`, `rt` (giờ đồng hồ), `isTrialMode: true` (**sau** `isT`: client đọc `isT` thành `isTrialMode` theo
    thứ tự khoá, U2:292-298), `wallet: []`, `trialJpl` (28 hũ), `trialJplWin` khi nổ (hũ lúc nổ, không gồm Thưởng Thêm).
  - **Không ví thử ở server**: client tự giữ ví thử (DEFAULT_TRIAL_WALLET, trừ cược lúc quay, cộng tiền thắng lúc xong phiên —
    DataStore.ts:75-77, SlotGameWriter.ts:557-561) và không đọc `wallet` của khung. Không bao giờ từ chối vì tiền: `0001` làm
    client lấy số dư thật đè lên ví thử (Director.ts:574-582).
  - Gửi lại cùng `cId` ⇒ trả đúng khung cũ, không rút lại (16 lệnh gần nhất). Từ chối như kho thật: `0007` không có phiên, `0014`
    `fot` sai lượt, `9999` còn lại.
  - Game đóng ⇒ `ngt` bị `0029`, như chơi thử Slot lớn; không đọc được công tắc ⇒ coi như đóng (quy tắc 16).
  - `lgt` ⇒ `lgtr {cId, status: "0"}` (GSS:963-967) và xoá chơi thử; `jg` cũng xoá (client vào lại game ở chế độ thật).
- REST: `history/getHistoryUserSpins`, `…SpinDetails`, `…SpinSummary`, `jackpothistory/slot` dưới `/cc30/` (đường mới, không đụng
  `Cc30SharedRoutes`). Sảnh: nhãn hũ icon Na Tra — đọc nguồn (`jackpot/all` hay khác) và làm ở bước H.
  *Khi làm (bước H)* — hình dây đủ ở hợp đồng §13:
  - `Cc30SlotRest`: bốn đường cho cả họ, tìm bản theo `serviceId` (`kts_`/`ktmn_` + mã dịch vụ cho lịch sử hũ). Đọc qua
    `Cc30SlotHistoryStore`. Danh sách = phiên **đã xong** của chính người chơi, mới nhất trước; `sessionId` = `public_id` (mã frame gọi phiên).
  - Tóm tắt và bước dựng từ **khung trực tiếp** của từng bước (`NaTraFrames.Step` ⇒ `HistoryScroll` / `HistorySummary` /
    `HistoryStep`): lịch sử hiện đúng điều người chơi đã thấy.
  - Lịch sử hũ = lần nổ của **mọi người** theo các tầng `type` (mặc định mọi tầng), mới nhất trước, kèm tên hiển thị. `betIds` bỏ qua:
    không là bet id nào của Na Tra.
  - Thêm chỉ mục `ix_cc30_slot_step_pop` vào V280 (chưa phát hành) cho lịch sử hũ.
  - 🔸 **Nhãn sảnh** (client không cho biết server cũ chọn hũ nào): `jackpot/all` thêm GRAND của **mỗi mức cược** của game cc30 đang mở,
    `betting` = mức cược ⇒ icon hiện **GRAND ×1** (5.000.000 lúc đầu). Theo tiền lệ Mini Slot (một mục mỗi mức, icon hiện mức nhỏ nhất),
    game đóng thì không có. Chủ dự án muốn GRAND ×1000 (5 tỷ) thì chỉ đổi một chỗ (`Cc30SlotPoolReader.ReadIconPoolsAsync`). Server
    chưa có đẩy `cmd 317` ⇒ nhãn cập nhật khi sảnh nạp lại cấu hình.
- Vá client: **không dự kiến**. Nếu phát sinh: nhánh `cc30slot/client` cắt từ `origin/main` của repo client (`064f9f2f`), worktree
  `H:\client-cc30slot`, số vá do lead cấp, ghi `VA-CLIENT.md`, không phát hành.

## 9. Can thiệp, trang admin

Theo `TINH-NANG-CHO-PHEP.md`: ghi sổ như lượt thường, chỉ đổi kết cục; chỉ áp khi đăng ký công khai đóng (cổng lab).

- Thứ tự ở lượt thường: **lệnh lượt kế** của (người, game) > **auto thua %** (rút lại tới khi lượt không có gì: không dòng, không tính năng, không
  hũ) > RNG. Lệnh tiêu bằng cập nhật có điều kiện, kiểm 1 dòng. Lệnh không bao giờ của bot.
- Loại lệnh (Q6): Thiên Kiếp + hũ trúng; ≥ 6 Scatter (màn chọn); 15 Scatter; không trúng gì. `outcome_from` ghi nguồn để RTP đo được tách phần
  can thiệp.
- Hàm ghi `SECURITY DEFINER` thuộc `result_setter`, hàm đọc thuộc `admin_board_reader` (V140); `AdminDefinerTests`.
- Trang: ô "Na Tra" trong `MiniSlot.tsx`; auto thua trong `AutoLose.tsx`; `api.ts`, `Games.tsx`, `App.tsx` chỉ thêm dòng.
- *Khi làm (bước I):*
  - V282: ba hàm ghi của `result_setter` — auto thua, đặt lệnh (người chơi, không bot; lệnh mới thay lệnh chờ), hủy lệnh — và **một**
    hàm đọc `game.admin_cc30_slot_board` của `admin_board_reader` (thay vì bốn hàm như Mini Slot). Hàm đọc trả trọn bốn ô của Q6 trong
    một ảnh chụp: đang chơi, lãi lỗ theo ngày và theo nguồn kết quả, 28 hũ + lệnh, người chơi trong kỳ, 30 phiên gần nhất. Quyền theo
    cột, không `state`.
  - `Cc30SlotAdmin` (Backoffice) + `AdminCc30SlotEndpoints` (`/api/admin/cc30-slots…`), cùng khuôn Mini Slot: cổng lab, kiểm toán
    cùng giao dịch, superadmin + CSRF. Lệnh hợp lệ khi **có ít nhất một mức cược** mà `Fits` nhận; lệnh chờ tới lượt hợp mức.
  - Trang: khối `Cc30SlotPanel.tsx` ở cuối trang Mini Slot (một import + một thẻ trong `MiniSlot.tsx`), nút chọn bản cho tám bản sau.
    Không sửa `Games.tsx`, `App.tsx`: không có trang mới. Auto thua: dòng Na Tra trong `AutoLose.tsx`, đọc từ bảng, ghi qua đường của
    họ.

## 10. Đối soát, nén, lịch sử

- **Đối soát** (`LedgerReconciler.Cc30Slot.cs`): mỗi bước có tiền khớp đúng giao dịch của nó (công thức §5); bước không tiền không có giao dịch;
  chuỗi phiên bản liền 1…v; hũ = Σ(C + T − J) (cộng phần đã nén); phiên mở quá 7 ngày ⇒ kiểm **vận hành** (không chặn nén).
  *Khi làm (bước G)* — sáu kiểm:
  1. `Cc30SlotStepMovedAsItSays`: bước có tiền ⇒ đúng một giao dịch khoá `cc30slot:<phiên>:<v>`. Ví chính đổi đúng tiền trả (lượt
     trả tiền trừ thêm cược); hũ của game + mức cược đổi đúng C + T − J. Ngoài nhà cái không tài khoản nào khác bị chạm. Bước không
     tiền không có giao dịch, kể cả lượt trả tiền trả đúng bằng cược ở bản không có hũ (§5.1); bước không có giao dịch mà số của nó nói có
     tiền đi là vi phạm.
  2. `Cc30SlotSessionHasOnlyItsSteps`: mọi giao dịch mang tên phiên là của một bước.
  3. `Cc30SlotStepsLeadToTheSession`: bước 1…v liền, cùng người chơi, cộng lại đúng `won` của phiên.
  4. `Cc30SlotPoolMovesOnlyWithItsSessions`: hũ chỉ đổi theo bước của phiên cùng game, cùng mức cược. Cùng kiểm 1, đây là
     "hũ = Σ(C + T − J)"; phần đã nén do kiểm số dư chung của sổ giữ.
  5. `Cc30SlotPoolHoldsItsSeed`: hũ đã ghi không dưới mầm.
  6. ~~`Cc30SlotSessionNotLeftWaiting`~~ — *bước K đổi:* phiên chờ quá 7 ngày là **thông báo** (`ReconciliationNotice`, như game bị
     công tắc đóng lâu), không phải vi phạm: phiên không giữ tiền, mà một phiên bỏ dở làm mọi lần đối soát "bẩn" và che lỗi mới.
  7. *Bước K thêm* `Cc30SlotPoolMovedByItsTier`: mỗi hũ một bước chạm đi đúng phần **tầng của nó** (lượt trả tiền: về mầm rồi cộng
     `total_bet × bp / 10000`; hũ nổ: về đúng mầm sau khi trả hết số đang giữ; bước sau không chạm hũ nào khác) — đọc trên bút toán
     của từng hũ (`balance_after`), thứ mà tổng của kiểm 1 không thấy (đổ nhầm tầng, nổ không trả hết hũ).
- **Nén P7b** (`V281`): chép năm hàm từ bản dấu cao nhất trên `origin/main` lúc làm (06/11: `V251_xeng_compaction.sql`; nếu Sun Rồng gộp trước
  thì V231), thêm nhánh kiểu 25: phiên xong quá 30 ngày đi cùng các bước và giao dịch; mỗi game giữ phiên mới nhất; hũ ở lại.
  `report.round_positions`: `staked` = tiền thật rời ví — cược trừ tiền lượt trả tiền trả, vì giao dịch lượt đó trừ ví **ròng một
  bút toán** (như Mini Slot, V170); `won`/`lost` = ròng cả phiên (mọi tiền trả − cược), như mọi nhánh khác. *Khi làm:* V281 dựng bằng
  kịch bản từ V291 (dấu cao nhất trên origin/main lúc làm); diff với V291 chỉ gồm nhánh kiểu 25. *Bước K (gộp `origin/main` 609b7a8):*
  dựng lại trên **V261** (Xì Dách, dấu `125000`, chạy sau V291) bằng `git merge-file --diff3` (gốc V291): CHECK có 23, 25, 26; bốn hàm
  có nhánh cc30 cạnh `xidach_round` và `qilin_round` (`sweep_orphan_escrows` không cần: kiểu 25 không ký quỹ). Nén xoá lệnh admin đã áp, các bước,
  rồi phiên. `ledger_compactor`, `admin_board_reader` đọc theo cột, **không bao giờ `state`** (hũ trúng và thứ tự lật Thiên Kiếp rút
  sẵn — như lá kế của Trên Dưới, V181). Ranh giới đã biết: sau nén, khoá chống trùng của bước đi cùng phiên; một `ng` gửi lại sau 30
  ngày sẽ là lượt mới — client chỉ gửi lại trong lúc chờ (vài giây), nên không xảy ra thực tế.
- **Lịch sử chơi** (`HistoryRounds`, `GameHistory`): một dòng mỗi phiên xong, mã `NT` (Q13), `ServiceOf` 421 ("Na Tra"). *Khi làm:*
  `#NT<số phiên> - Cược 220,000, Kết quả : Đại Chiến, nổ hũ Lam Hỏa, Thắng …` — Thiên Kiếp / Đại Chiến / Luyện Công và lửa nổ đọc từ
  các bước; phiên không mở gì chỉ "Cược …, Thua …"; phiên đang mở chưa có dòng. Hũ nổ ở đây là tiền của phiên (không
  qua `jackpot_pop`) ⇒ không cần `HistoryWords.JackpotGate`; nếu sau này dùng Mô hình A bản 2 thì thêm như prompt.
- `game-status`/`game-probe`: 421 trong `game.session_game` (§6).

## 11. Plan Na Tra

Làn `H:/game-cc30slot`, nhánh `game/cc30slot`, V280–V289, dấu EF từ `20261106150000` (lead cấp `11xxxx`, dời — §6), `AccountKind` 67,
tham chiếu 25. Test có DB chạy trên
`C:\pg-test` (cổng 55433, chuỗi kết nối chỉ trong biến môi trường), chỉ lớp của phần đổi, tuần tự `-parallelMode none`. Mỗi bước xong:
`NHAT-KY.md`, thuật ngữ vào `CLAUDE.md`, commit, `git push origin game/cc30slot`.

| Bước | Việc | Verify (hiện vật) | Đột biến (≤ 12, chỉ mã tiền / dây mới) |
|---|---|---|---|
| **B** | Luật thuần: `Cc30/` (Ways, ColumnMatrix, CoinBet, PlaySession) + `NaTra/` (bảng trả theo mức, trọng số, Thiên Kiếp, Đại Chiến, Luyện Công) | **5 phiên TDATA tái hiện đúng từng số**; bảng trả từng ký hiệu; ví dụ IMG 1 = 15.000; RTP tính chính xác phần lượt thường + mô phỏng ≥ 20 triệu phiên, ± 1σ, theo từng mức nâng cấp, hai lựa chọn; tần suất mỗi tính năng và tầng hũ; `GameRulesPurityTests` | M1 Wild thay Scatter · M2 xanh lam tính sau lượt ⇒ đỏ |
| **C** | V280 + dấu EF + kiểu 67, tham chiếu 25 | `LiveMigrationTests`; enum khớp DB; `CardTableSchemaTests` (danh sách `account_kind`); `GameSwitchTests` (421 đóng); 28 dòng hũ; `session_game` có 421 | (thuộc D) |
| **D** | `Cc30SlotSessionStore`: bước 1 và các bước sau, hũ, chống trùng, `glt` | Tổng bút toán 0; số dư từng đồng; bước không tiền không giao dịch; phiên bản tăng 1; gửi lại cùng `cId` ra cùng khung; giết phiên ở từng điểm; 20 lệnh song song; hai lượt nổ cùng hũ; mọi kịch bản §7 | M3 bỏ điều kiện `version` · M4 đọc hũ ngoài khoá · M5 bỏ `T` · M6 trả `W` hai lần khi gửi lại · M7 `ng` khi còn phiên dở được ghi |
| **E** | Cổng: `Cc30Session` nhận khoá rút gọn; `Cc30SlotGame`/`Seat`, khung, đẩy hũ trên kênh | Socket thật qua `Platform.GameHost.Tests`: `jg`, `ng`, `fo`, `fg`, `mg`, `glt`, lỗi, công tắc đóng; khung vàng TDATA; năm game cc30 có sẵn xanh không sửa | M8 gửi `commandId` thay `cId` · M9 bỏ nhánh `sId` · M10 `isF` boolean thay `"T"` ⇒ đỏ |
| **F** | (Q7) chơi thử: phiên ảo trong bộ nhớ socket | `ngt` / `fot` / `fgt` / `mgt` / `lgt` trả đúng hình TDATA; không dòng DB, không bút toán | — |
| **G** | Đối soát, V281 nén, `HistoryRounds`/`GameHistory`, `game-status` | Đối soát sạch sau buổi chơi; sửa tay một dòng trên DB nháp ⇒ báo đúng; nén xong số dư và đối soát không đổi; chữ lịch sử | M11 nhánh 25 thiếu trong `round_positions` ⇒ đỏ |
| **H** | REST 4 đường + nhãn hũ sảnh | `Platform.Api`/GameHost test trên DB thật: phân trang, chỉ thấy phiên của mình, lịch sử hũ mọi người | — |
| **I** | Admin: V282, `Cc30SlotAdmin`, endpoint, `MiniSlot.tsx`, `AutoLose.tsx` | `AdminDefinerTests`; lệnh áp đúng một lượt; auto thua đo bằng mô phỏng; gọi endpoint thật; `tsc --noEmit`, `vite build`; xem trang bằng Chrome | M12 lệnh không kiểm số dòng ⇒ áp hai lần ⇒ đỏ |
| **J** | Client thật cục bộ (Chrome): lượt thường, Thiên Kiếp, hai lựa chọn, rớt mạng giữa phiên, `glt` | Ảnh màn hình + đối soát sạch + số dư khớp từng lượt. *Khi làm: `natra-local.mjs` + `natra-flow.mjs` (e2e, đã xoá ở gói dọn 2C) (client thật + trang admin trong trình duyệt thứ hai, `reconcile` của worker sau cùng); hai kiểu mất mạng: socket chết lúc gửi (client gửi lại cùng `cId`) và mất lời đáp còn ack (client chờ 5 s ⇒ `glt` ⇒ `state-pushed`); thoát về sảnh giữa Luyện Công rồi vào lại. Tìm ra hũ đứng yên sau khi nối lại ⇒ đẩy hũ theo kênh (hợp đồng §10)* | — |
| **K** | Soát đối kháng 1 vòng trên đường tiền (vòng 2 chỉ khi có lỗi cao về tiền); `test_service_tags.py`; build cả solution; test vùng làn; **hướng dẫn thử cho chủ dự án**; memory; gộp `origin/main` vào nhánh, đẩy, báo lead | Biên bản soát trong `NHAT-KY`; test xanh; tin nhắn cho "Prompt Game" | — |

**Ngoài làn (lead):** gộp `main`, deploy, mở công tắc 421.

## 12. Tám bản sau

Khảo sát: hợp đồng §15. **Điều đổi thiết kế chung** (đã đưa vào §4–§6):

- Phần dùng chung thật là phong bì, phiên (`id`, `v`), chống trùng, đồng hồ chờ, lỗi, ví, hũ, sổ cái. **Mỗi bản tự viết khung** (ô riêng, bảng khoá
  riêng như `wf/wst/…` của Tứ Thần Thú, `tfw/gsi/…` của Lân), **tự dựng `eData` lúc vào** (dải thưởng của Ông Đồ, ngưỡng thu thập của Tứ Thần Thú,
  `amc:` của Lân) và **tự quyết dạng lưới** (5×3, 5×4, 5×5, 3→6 hàng) ⇒ đăng ký một bản = (mã dịch vụ, gid, luật, bộ viết khung).
- **Mã dịch vụ đi theo `GAME_ID`, không theo số bundle**: Tây Du `"9956"`, Tứ Thần Thú `"9966"` (cả khoá hũ `"9956_…"`).
- Bước sau của phiên không chỉ có lượt miễn phí: **rơi tầng** (Tứ Thần Thú, mỗi bước một `fg`) và **chọn ô** đánh số khác nhau (`openCell` 0–11 ở
  Lân, 1–9 ở Tây Du, theo ô ở Na Tra) — máy phiên chung phải coi "bước" là trừu tượng.
- **Thang cược do server gửi** (`mBet` = tổng cược mỗi khoá): ba bản có Config sai so với ảnh luật và TDATA.
- `JPA` (người khác nổ hũ): Tây Du, Tứ Thần Thú hiện popup; sandbox một người nên chỉ cần khi có bot hay người thứ hai — để bản đó quyết.

Mỗi bản sau một phase như Na Tra: đọc nốt client → câu hỏi luật riêng (trả lời "Đề xuất" cho các điểm hợp đồng §15 ghi "client không quyết") →
duyệt → B (luật + RTP + tái hiện TDATA của bản) → C (migration: hũ, công tắc đóng, `session_game`) → bộ viết khung + đăng ký → REST, admin, client
thật. Lõi tiền và cổng không đổi.

| Bản | Phần mới so với Na Tra | Độ khó |
|---|---|---|
| Ông Đồ (418) | dải thưởng 7 ô trôi mỗi lượt (trạng thái **giữa các phiên**, theo mức cược — lưu theo người); hũ do gom chữ | vừa — làm ngay sau Na Tra (Q1); **§16** |
| Lân Sinh Phú Quý (330) | 1024 cách 5×4; Scatter trả tiền; ba loại Wild, Dải Vàng; bonus 12 phong bao; mức hũ theo cược (`ami`/`amc`) | vừa–khó |
| Tây Du (412) | lưới mở 3→6 hàng; Wild dính + hệ số trong vòng miễn phí; bonus 9 ô | khó |
| Tứ Thần Thú (411) | cụm 5×5 + rơi tầng (mỗi bước một `fg`); 4 thần thú; thanh thu thập 350 ⇒ hũ | khó nhất |
| Bí Ngô Ma Quái (429) | 15 dòng; Wild hệ số, Wild lan, Wild dính + respin `rg`; **tiến trình mặt trăng theo mức cược** | vừa |
| Frankenstein (433) | 20 dòng; pin + Instant Cash; respin dính pin `rg` trong miễn phí; **client ngăn xếp `slotlib`** (đòi `nm`, nghe `jud`) | vừa |
| Momotaro (432) | 6×4, 25 dòng; Chó respin `rg`, Khỉ, Trĩ; **tiến trình quỷ theo mức cược**; Quỷ Vương 2×2 trong miễn phí | khó |
| Santa Hậu Đậu (431) | 1024 cách 5×4; **rơi tầng bằng `rg`**; **mua tính năng** (`ng` với khoá mua, giá theo `eBet`); quà, Elf hệ số | khó |

**Thứ tự đề xuất sau Na Tra:** Ông Đồ → Lân Sinh Phú Quý → Bí Ngô Ma Quái → Frankenstein → Momotaro → Santa → Tây Du → Tứ Thần Thú (từ gần khung
Na Tra nhất và ít trạng thái nhất, tới cơ chế xa nhất). Mỗi bản thêm vào lõi tối đa một loại bước hay một loại trạng thái mới (respin `rg`, trạng thái
mang sang, mua tính năng, rơi tầng, lưới đổi cỡ), nên lõi được kiểm từng phần.

**Lõi chung mở rộng dần (không làm trước khi có bản cần):**
- Bước `rg` (respin / rơi tầng) — Bí Ngô đầu tiên.
- `game.cc30_slot_carry (player_id, game_id, bet_level)` — trạng thái mang sang phiên sau (dải thưởng Ông Đồ, mặt trăng Bí Ngô, quỷ Momotaro, mức hũ
  Lân), đổi trong cùng giao dịch với bước; `eData` lúc vào đọc từ đây — Ông Đồ đầu tiên.
- Mua tính năng (tổng cược khác lượt thường) — Santa.

## 13. Tệp dùng chung (chỉ thêm dòng của làn)

`CLAUDE.md` (thuật ngữ), `LedgerPrimitives` (67, 25), `LedgerCompactor`, `LedgerReconciler*`, `ReconciliationReport` (cuối enum), `GameSwitches`,
`HistoryRounds`, `GameHistory`, `BackofficeServiceCollectionExtensions`, `AdminGameEndpoints`, GameHost `Program`/hosting, `Cc30Session` (§4.2 —
không chỉ thêm dòng, báo lead), `LiveMigrationTests`, `GameSwitchTests`, `GameStatusCoverageTests`, `CardTableSchemaTests`, `LedgerCompactionTests`,
`CompactionWorld`, `RoundReconciliationTests`, `AdminDefinerTests`, `Platform.Admin/web/src` (`Games.tsx`, `App.tsx`, `AutoLose.tsx`, `api.ts`,
`MiniSlot.tsx`), `docs/README.md`, `docs/NHAT-KY.md`. Không dự kiến: `Dockerfile`, `Platform.slnx`, csproj, `compose.yml`, `Caddyfile`.

## 14. Ngoài phạm vi

Lộc Mãn Huy (333); bot quay hũ (Q5) và bot chat / top ảo; gộp `main`, deploy, mở công tắc, phát hành client.

## 15. Rủi ro

- Na Tra lớn hơn Thần Tài nhiều (bốn chế độ, 28 hũ, chọn kiểu miễn phí): bước B và D là phần nặng nhất.
- `Cc30Session` là mã đang chạy production của năm game: sửa §4.2 chỉ thêm nhánh đọc, chứng minh bằng test có sẵn không sửa.
- Token: client slot giữ token cố định; popup lịch sử dùng token lúc vào game (hợp đồng §16.2) — kiểm bằng client thật ≥ 20 phút ở bước J.
- Số migration: 10 số cho 9 bản + nén + admin ⇒ bản sau có thể phải gộp hai bản một migration, hoặc xin lead thêm số.
- Năm hàm nén: dựng từ bản dấu cao nhất trên `origin/main` lúc làm bước G; lead dựng lại chuỗi khi gộp.

## 16. Ông Đồ (418)

Ngày 2026-11-06 · **chủ dự án duyệt OD1–OD9 theo đề xuất (2026-11-07)**; bước B xong — quyết định chi tiết ở §16.5. Hợp đồng dây: [`HOP-DONG-SLOT-CC30.md`](HOP-DONG-SLOT-CC30.md) §18. Lõi tiền,
cổng, phiên, hũ, đối soát, nén, trang admin của Na Tra dùng lại; phần mới là **dải thưởng mang sang giữa các phiên** (§16.3). Không cần vá client:
icon Ông Đồ đã bật ở sảnh (`deploy/client/available-games.json:41`; bundle kiểm lại ở bước J).

### 16.1 Luật rút từ nguồn (không phải lựa chọn)

- 5×3, 243 cách, Wild `K` cột 2–4 thay mọi ký hiệu trừ Scatter; bảng trả ODIMG 5 (hợp đồng §18.2). Scatter không trả theo cách.
- 8 mức **tổng cược** 1.000 … 1.000.000; giá xu = tổng / 50; thắng = xu × giá xu (§18.1). Không có mức nâng cấp ⇒ RTP bằng nhau ở mọi mức là
  tự nhiên (mọi số tính theo xu, kể cả mầm hũ).
- Dải thưởng 7 ô trôi một ô mỗi lượt (thường và miễn phí); **mỗi (người chơi, mức cược) một dải**; ô chữ mang 100 / 200 / 300 / 400 / 500 /
  1000 xu, ô vàng không xu (§18.3). Mức chưa chơi bắt đầu từ dải hằng `"X100;T100;T100;U100;U100;U100;U300"`.
- Lượt thường: Scatter chỉ ở cột 1, 3, 5, ô trên cột 2 và 4 khoá; vòng miễn phí: cả 5 cột.
- Scatter dưới ô chữ trả xu của ô; dưới ô vàng: 10 lượt miễn phí ở lượt thường, +2 trong vòng miễn phí (§18.4).
- 16 hũ (8 mức × GRAND, MAJOR). GRAND = Scatter dưới đủ Cung, Hỷ, Phát, Tài **trong một lượt** (chỉ vòng miễn phí làm được); MAJOR = dưới đủ Tấn,
  Tài, Lộc trong một lượt; ô vẫn trả xu; mầm 2.000 × / 200 × tổng cược; góp 1% / 0,5% mỗi lượt trả tiền (§18.6).

### 16.2 Câu hỏi — ĐÃ DUYỆT theo đề xuất (2026-11-07)

Can thiệp (lệnh admin, auto thua) là hợp lệ (`TINH-NANG-CHO-PHEP.md`) — chỉ hỏi cách làm.

| # | Câu hỏi | Đề xuất | Vì sao / đánh đổi |
|---|---|---|---|
| **OD1** | RTP? | **~93,5% tính cả hũ**, như Na Tra. Chia dự kiến: dòng ~50% · tiền ô ở lượt thường ~13% · vòng miễn phí ~28% · hũ ~2–3% (gồm 1,5% góp). Lượt thường tính chính xác; vòng miễn phí mô phỏng ≥ 20 triệu lượt trả tiền, báo ± 1σ | Ô chữ rẻ nhất đã bằng 2 × tổng cược ⇒ Scatter ở cột mở phải thưa. Mô hình thô của làn (chưa phải bảng thật): Scatter ở cột 1/3/5 ~1 lần mỗi 25–30 lượt; vòng miễn phí ~1/350 lượt, ~12 lượt, ~90 × tổng cược; **Hũ Lộc ~1/35 nghìn lượt** (gần như chỉ trong vòng miễn phí — ở lượt thường ~1/27 triệu vì cần đúng 3 Scatter dưới đúng 3 chữ); **Hũ Tài ~1/700 nghìn lượt**. Muốn hũ dày hơn: thêm chữ / Scatter trong vòng miễn phí, bớt phần khác |
| **OD2** | Ô mới của dải rút thế nào? | Mỗi ô mới rút độc lập: vàng (Phúc / An / Khang ngang nhau) hay chữ (6 chữ ngang nhau) kèm số xu theo bảng trọng số. **Dải thường**: vàng ~8%, xu 100…1000 nghiêng mạnh về 100–200. **Dải miễn phí**: vàng ~8%, xu 400 / 500 / 1000 (đúng ODT). Trọng số là dữ liệu, chốt ở bước B | ODT: dải thường 100–500, dải miễn phí 400–1000. Chữ ngang nhau để không hũ nào phụ thuộc một chữ hiếm |
| **OD3** | Scatter, Wild trên cuộn? | Mỗi ô rút độc lập theo trọng số của cột; **tối đa một Scatter mỗi cột**; lượt thường Scatter chỉ cột 1, 3, 5; Wild chỉ cột 2–4 | Đúng dải cuộn của client; ô trả và hiệu ứng tính theo cột (hợp đồng §18.4) — hai Scatter một cột không có nghĩa |
| **OD4** | Nhiều ô vàng trúng cùng lượt? | **Cộng**: lượt thường 10 lượt mỗi ô (2 ô = 20, 3 ô = 30); vòng miễn phí +2 mỗi ô; không trần (kỳ vọng < 0,1 ô vàng mỗi lượt ⇒ vòng luôn dừng) | Client vẽ "10" / "+2" cho từng ô. Cách khác: 10 dù mấy ô — người chơi thấy hai lần "10" mà chỉ được 10 |
| **OD5** | Dải thường sau vòng miễn phí? | **Dải mới** (7 ô rút từ bảng thường), gửi ở `nxbro` của khung cuối và vào `abro`; trong vòng miễn phí dải thường của mức đứng yên như lúc vào | ODT: `nxbro` cuối là dải mới. Cách khác: trả lại dải cũ — ô vàng vừa trúng còn đó, trôi tiếp tới cột 1/3 ⇒ dễ vào lại (tương quan, RTP khó tính) |
| **OD6** | Lệnh admin? | Khối "Slot cc30" ở trang Mini Slot thêm Ông Đồ (16 hũ, lệnh, người chơi, lãi lỗ). Kiểu lệnh cho lượt trả tiền kế của một người: **Vòng miễn phí** · **Vòng miễn phí + Hũ Lộc** · **Vòng miễn phí + Hũ Tài** · **Không trúng gì**; auto thua % ở trang Auto thua (lượt bị chọn = không trúng gì). **Cách A — không đổi ô người chơi đã thấy**: nếu dải sau khi trôi có ô vàng ở cột 1/3/5 thì Scatter rơi dưới ô đó ngay lượt kế; chưa có thì ô mới vào dải ở lượt kế là ô vàng (ô chưa ai thấy) và lượt sau nữa vào miễn phí — **tối đa 2 lượt**. Hũ trúng trong vòng miễn phí: dải miễn phí là dải mới, server xếp chữ vào đó, nổ ở một lượt miễn phí rút ngẫu nhiên | Ô sẽ nằm trên cột 1/3/5 ở lượt kế là ô người chơi đã thấy (ô cột 5 là ô 6 ẩn, đã gửi xuống). **Cách B**: áp đúng lượt kế bằng cách đổi thẳng ô cần — client cuộn xong rồi **đổi hình ô ngay trước mắt** (hợp đồng §18.3); làm được cả Hũ Lộc ở lượt thường. A chậm tối đa một lượt nhưng trông tự nhiên; giống Na Tra ở chỗ lệnh chờ lượt hợp (`Fits`) |
| **OD7** | Hũ? | 16 hũ tiền thật trong bảng `game.cc30_slot_pool` và kiểu tài khoản 67 có sẵn; nổ trả cả hũ, về mầm cùng giao dịch; không Thưởng Thêm; nhãn sảnh = GRAND mức 1 như Na Tra | Mầm và phần góp rút từ nguồn; lõi Na Tra có sẵn, không bảng mới |
| **OD8** | Chơi thử, phiên bỏ dở, lịch sử, bot? | Như Na Tra Q7, Q12, Q13, Q5: chơi thử trong bộ nhớ socket (dải thử từ `DEFAULT_TRIAL_BONUSROLL`, hũ thử từ `DEFAULT_TRIAL_JACKPOT`); phiên dở giữ trong DB, vào lại chạy tiếp (gửi `normalBonusRolls`); popup lịch sử mã `OD`; không bot | Không có gì riêng ngoài dải |
| **OD9** | (lead nhắc; ngoài luật Ông Đồ) Trigger DB giữ chuyển trạng thái lệnh can thiệp — soát K của Na Tra, mục L3 | Đưa vào migration của Ông Đồ cho bảng lệnh của họ cc30 (`game.cc30_slot_force`: chỉ đi chờ → đã áp / đã huỷ, đúng một lần, nội dung lệnh không đổi). Mini Slot, Slot lớn cùng mẫu thì đề xuất qua lead (bảng của làn khác) | Hiện chỉ mã giữ (cập nhật có điều kiện + kiểm số dòng, đột biến M12); trigger chỉ khẳng định bất biến (CLAUDE.md §8) nên được phép, và biến điều đó thành ràng buộc DB |

### 16.3 Thêm vào lõi (chỉ cái Ông Đồ cần)

1. **Dải mang sang**: bảng `game.cc30_slot_carry (player_id, game_id, bet_level)` khoá chính ba cột, `state jsonb` (dải thường của mức, dạng của
   bản), `updated_at`. Ghi **trong cùng giao dịch DB với bước** (lượt trả tiền: dải đã trôi; khung miễn phí cuối: dải mới); không có dòng = dải
   mặc định của bản. Không phải tiền: không bút toán; nén không đụng.
   - Dưới khoá có sẵn: lượt trả tiền giữ khoá ví chính (hai lượt của một người không chạy song song); bước miễn phí đi qua cập nhật có điều kiện
     của phiên (một phiên mở mỗi người mỗi game). Ghi bằng `INSERT … ON CONFLICT DO UPDATE`; không trigger có tác dụng phụ.
   - `Shown` của bước giữ **ảnh `abro` lúc đó** ⇒ gửi lại cùng lệnh, hay `glt`, ra đúng khung cũ dù người chơi đã chơi mức khác sau đó.
2. **`ICc30Slot` nhận và trả dải**: `Spin` nhận dải mọi mức của người chơi; `Cc30SlotStep` thêm `Carry` (dải mới của mức; null = không đổi); `Fits`
   nhận dải (lệnh vào miễn phí xem có ô vàng sắp vào cột mở không). Na Tra không mang gì: hành vi không đổi, test có sẵn xanh không sửa.
3. **Thang cược khoá 0**: `BetLadder` nhận mức phụ đánh khoá từ 0 (Ông Đồ: một mức `0` = 50 xu) và biết `mb` mang giá xu (Na Tra) hay tổng cược
   (Ông Đồ). V280 có `CHECK (extra_level BETWEEN 1 AND 9)` ở `cc30_slot_session` ⇒ migration của Ông Đồ nới thành `0 AND 9`.
4. **Khung**: `OngDoFrames : ICc30SlotFrames`; `Extend()` (`eData` = `abro`) và `Resume()` (`normalBonusRolls`) cần dải của người ⇒ chữ ký nhận dải.

Migration **V283** (418: 16 hũ, công tắc đóng, `session_game`, `cc30_slot_carry`, nới CHECK, trigger OD9 nếu duyệt), dấu EF **`20261107140000`**
(đóng dấu lại lúc gộp `origin/main`: dấu đầu `20261106180000` xếp trước Poker AOF `20261107100000`–`102000`; `14xxxx` nằm ngoài dải
`11xxxx`–`13xxxx` của các làn đợt 8).

### 16.4 Plan Ông Đồ

Như §11 (làn, cụm thử, test tuần tự chỉ lớp của phần đổi, mỗi bước: `NHAT-KY`, thuật ngữ, commit, đẩy). Đột biến tiếp số M13–M20.

| Bước | Việc | Verify (hiện vật) | Đột biến |
|---|---|---|---|
| **B** | Luật thuần `Games.Slots/OngDo/` (dải, cuộn, ô, vòng miễn phí, hũ gom chữ, lệnh) + lõi §16.3 mục 2–3 | **3 phiên ODT tái hiện từng số** (`pl`, `wa`, `ma`, `fa`, `wat`, `fg`, `fRe`, `fta`, `jp`, dải trôi); RTP: lượt thường chính xác, vòng miễn phí mô phỏng ≥ 20 triệu lượt trả tiền ± 1σ; tần suất vòng miễn phí và hai hũ; `GameRulesPurityTests`; test Na Tra xanh không sửa | M13 ô trả hai lần khi hai Scatter một cột · M14 gom chữ qua nhiều lượt · M15 ô khoá cột 2/4 trả ở lượt thường ⇒ đỏ |
| **C** | V283 + dấu EF | `LiveMigrationTests`; `GameSwitchTests` (418 đóng); 16 hũ; `session_game` có 418; phiên `extra_level` 0 ghi được | M16 bỏ trigger OD9 ⇒ bài "đổi trạng thái lệnh lần hai bằng SQL thẳng" đỏ |
| **D** | Kho phiên: dải đọc–ghi trong giao dịch bước, `abro` trong `Shown` | Dải trôi đúng một ô mỗi lượt trả tiền; khung miễn phí cuối thay dải; gửi lại cùng `cId` ra cùng khung (cả `abro`); giết giữa bước ⇒ dải và tiền cùng còn hoặc cùng mất; hai mức xen kẽ không lẫn dải | M17 ghi dải ngoài giao dịch bước · M18 khung gửi lại lấy dải hiện tại thay ảnh trong `Shown` ⇒ đỏ |
| **E** | `OngDoFrames` + đăng ký; cổng | Socket thật: `jg` (`eData`, 16 hũ), `ng`, `fg`, `glt`, phiên dở (`normalBonusRolls`), công tắc đóng; khung vàng ODT; Na Tra và năm game cc30 có sẵn xanh không sửa | M19 thiếu `abro` ở khung lượt thường · M20 gửi `normalBonusRoll` thay `normalBonusRolls` ⇒ đỏ |
| **F** | Chơi thử trong bộ nhớ socket | `ngt` / `fgt` / `lgt` đúng hình ODT; không dòng DB, không bút toán | — |
| **G** | Đối soát (kiểm cc30 có sẵn chạy theo `game_id`), lịch sử `OD`, `game-status` | Đối soát sạch sau buổi chơi; sửa tay một dòng trên DB nháp ⇒ báo đúng | — |
| **H** | REST 4 đường (chi tiết bước có dải), nhãn hũ sảnh | Test trên DB thật | — |
| **I** | Admin: kiểu lệnh Ông Đồ, khối 16 hũ, auto thua #418 | Lệnh áp đúng (tối đa 2 lượt, không đổi ô đã thấy); endpoint thật; `tsc`, `vite build`; xem bằng Chrome | — |
| **J** | Client thật cục bộ | `ongdo-local.mjs` + flow (e2e, đã xoá ở gói dọn 2C): dải trôi sau mỗi lượt; đổi mức thấy dải từng mức; vào miễn phí bằng lệnh admin, +2; hũ bằng lệnh; rớt mạng; về sảnh giữa vòng miễn phí rồi vào lại; lịch sử; auto thua; chơi thử; `reconcile` sạch | — |
| **K** | Soát đối kháng 1 vòng (dải + kho); build; test làn; hướng dẫn thử Ông Đồ (đã xoá ở gói dọn 2C); gộp `origin/main`, đẩy, báo lead | Biên bản trong `NHAT-KY` | — |

**Ngoài làn (lead):** gộp `main`, deploy, mở công tắc 418.

**Rủi ro riêng:** dải hiện sẵn trên màn ⇒ người chơi thấy trước ô của lượt kế, có thể chọn mức theo dải. Vốn có của bản gốc; lợi thế gần như không
có vì dải một mức chỉ trôi khi chơi chính mức đó (bỏ đoạn dải xấu nghĩa là bỏ hẳn mức). RTP tính ở trạng thái dừng khi chơi một mức.

### 16.5 Quyết định bước B (2026-11-07)

**Lõi họ** (đổi cho mọi bản; Na Tra không đổi hành vi, test có sẵn xanh không sửa):
- `Cc30SlotCarries`: điều người chơi mang sang giữa các phiên, theo mức cược, là JSON riêng của bản; mức chưa chơi thì không có.
  - `ICc30Slot.Fits(order, bet, carries)` và `ICc30Slot.Spin(bet, carries, levers, random)`.
  - `Cc30SlotStep.Carry`: điều mức của phiên mang sang sau bước; null = giữ nguyên.
  - Na Tra cài hai hàm đó tường minh: không đọc, không để lại gì. Hai hàm cũ `Fits(order, bet)` và `Spin(bet, levers, random)` giữ cho test có sẵn.
- `BetLadder(coins, extraCoins, firstExtraKey = 1)`: mức phụ khoá từ 1 hoặc 0, thêm `ExtraKeys` và `All` (mọi cược). `CanLay` của admin duyệt `Bets.All`.
- Kho phiên, chơi thử, admin tạm truyền `Cc30SlotCarries.None`: hiện chỉ Na Tra đăng ký. Bước D đọc–ghi dải thật, F dải chơi thử, I lệnh.
- `mb` mang tổng cược là việc của khung (`OngDoFrames`, bước E), không phải của thang (§16.3 mục 3 viết gộp).

**Ký hiệu** (`OngDoSymbols`, mã của làn): `2`…`9` giữ số; `B` = 11, `C` = 12, Scatter `A` = 100, Wild `K` = 101.

**Rút một lượt** (OD3, `OngDoSpin`), thứ tự cố định:
1. Ô vào dải: chữ hay ô vàng (`EnteringGlyphs`), rồi số xu nếu là chữ (`NormalCredits` / `FreeCredits`).
2. Mỗi cột 1 → 5: ba ô từ bảng của cột (không Scatter; cột 1 và 5 không Wild). Nếu Scatter rơi được ở cột đó: một lần rút cơ hội (phần triệu);
   trúng thì rút hàng 0–2 và Scatter đè ô hàng đó ⇒ tối đa một Scatter mỗi cột.
3. Lượt mở vòng miễn phí: dải miễn phí mới, 7 ô. Lượt miễn phí cuối: dải thường mới, 7 ô (OD5).

**Trọng số** (OD1–OD2, `OngDoOdds`):

| | |
|---|---|
| Cột 1, 5 | `2`:60 · `3`:70 · `4`:80 · `5`:90 · `6`:100 · `7`:100 · `8`:110 · `9`:110 · `B`:120 · `C`:120 |
| Cột 2–4 | như trên, thêm Wild 92 |
| Scatter lượt thường | 11.490 phần triệu ở mỗi cột 1, 3, 5 (~1 lượt trong 29 có Scatter ở cột mở) |
| Scatter vòng miễn phí | 170.000 phần triệu ở mỗi cột |
| Ô vào dải | 6 chữ × 23, 3 ô vàng × 4 ⇒ ô vàng 8% |
| Xu dải thường | 100:50 · 200:25 · 300:12 · 400:7 · 500:4 · 1000:2 (trung bình 204) |
| Xu dải miễn phí | 400:50 · 500:35 · 1000:15 (trung bình 525) |

**RTP** (OD1). Tính chính xác bằng chuỗi Markov trên "ô nào trong năm ô lượt kế sẽ hiện là ô vàng" (dải thường: chuỗi dừng, vòng miễn phí làm mới;
vòng miễn phí: theo (ô vàng, lượt còn) từ dải mới). Mô phỏng 20 triệu lượt trả tiền bằng xoshiro, bản Release, 22 giây:

| Phần | Chính xác | Mô phỏng 20 triệu lượt |
|---|---|---|
| Dòng (243 cách) | 50,775% | 50,775% ± 0,026% |
| Tiền ô ở lượt thường | 12,950% | |
| Vòng miễn phí | 27,329%: 1 trong 367 lượt, 11,66 lượt, 100,2 lần cược | 1 trong 365, 11,67 lượt |
| Không tính hũ | 91,055% | 91,224% ± 0,129% (+1,3σ) |
| Hũ: mầm + góp 1,5% | 2,447% (mầm 0,947%) | mầm 0,977% |
| **Tổng** | **93,502%** | |
| Hũ Tài | 1 trong 607.877 lượt | 36 lần (kỳ vọng 33) |
| Hũ Lộc | 1 trong 32.365 lượt (riêng lượt thường 1 trong 30,4 triệu) | 617 lần (kỳ vọng 618), 1 ở lượt thường |

Ô đã đi qua cột mở mà không bị ăn thì ít khả năng là ô vàng (ô vàng bị ăn thì mở vòng và dải làm mới) ⇒ tính "ô độc lập" (1 − (1 − s·g)³) lệch
nhẹ; chuỗi Markov tính đúng điều đó.

**Vòng miễn phí** (`FreeGame`): dải mới, mỗi lượt trôi một ô; mỗi ô vàng +2 lượt (cộng, OD4); không giữ chữ từ lượt này sang lượt sau (M14). Hết lượt
⇒ dải thường mới (OD5) và mức mang sang dải đó.

**Lệnh admin** (OD6, cách A). `OngDoOrders`: `FreeGame` = 1 (tầng null · MAJOR · GRAND), `Nothing` = 2; trang admin hiện bốn lựa chọn.
- Ô 2, 4, 6 của dải trước lượt (sẽ trôi lên cột 1, 3, 5) có ô vàng ⇒ Scatter ép ở một cột đó (rút đều) ngay lượt này; các cột khác rút như thường.
- Không có ô vàng nào như thế ⇒ ô vào dải ở lượt này là ô vàng (Phúc / An / Khang rút đều), nằm ở ô 6 ẩn, chưa ai thấy. Lệnh **vẫn chờ**
  (`Cc30SlotStep.OrderWaits`: kho phiên không tiêu nó). Dải không giữ gì của lệnh.
  - Lượt trả tiền kế tiếp của mức đó gặp ô vàng ở ô 6 (sắp lên cột 5) ⇒ ép Scatter ở cột 5, vào vòng, lệnh "Đã áp" cho phiên đó. Lệnh đi trước auto thua.
  - Lệnh chờ hiện trên trang admin như mọi lệnh: hủy được, đặt lệnh mới thì thay nó. Hủy rồi thì ô vàng chỉ là một ô như mọi ô: lượt sau rút như thường.
  - Lệnh áp cho lượt trả tiền kế tiếp của người chơi, ở mức nào cũng vậy. Đổi mức giữa chừng thì mức mới cũng nhận một ô vàng ẩn; quay lại mức cũ thì
    lượt đó ăn ô vàng đã gửi. Mỗi lệnh gửi nhiều nhất một ô vàng vào mỗi mức.
  - Bản đầu giữ "lời hứa" trong dải (`Primed`): lượt kế của mức mở vòng kể cả khi lệnh đã hết hiệu lực (cổng phòng thí nghiệm đóng), và admin không thấy,
    không hủy được. Vòng soát (bước K) bỏ nó.
- Lệnh có hũ (`FreeGame.OpenWith`):
  - Rút dải miễn phí mới như thường, rồi rút lượt nổ (1–10), các cột (4 cột cho GRAND, 3 cho MAJOR, rút đều), hoán vị chữ, rồi xu từng chữ.
  - Chữ rơi vào dải mới thì thay ô đó trước khi gửi; chữ còn lại vào dải đúng lượt nó tới (ô 6 ẩn). Ở lượt nổ, Scatter ép ở các cột đó.
  - Không ô nào đã gửi bị đổi: bài `A_jackpot_order_pops_in_its_free_game_changing_no_cell_the_player_saw` (200 hạt × 2 tầng).
  - Hũ đó nổ sớm hơn lượt định trước (do rút) ⇒ bỏ phần còn lại của kế hoạch: không ép Scatter, không gửi chữ nữa. Lệnh muốn hũ nổ một lần.
- `Nothing` và auto thua: ô vào dải rút một lần; cuộn rút lại tới khi không thắng dòng nào và không Scatter ở cột mở.
- Lượt gieo ô vàng và lượt ép đều ghi nguồn `Forced`.

**Bản ghi ODT.** Ba phiên tái hiện đúng từng số: lượt trả tiền qua đường rút thật, lượt miễn phí qua `FreeGame.Play`. Hai chỗ lệch có chủ đích:
- Khung 7 của vòng miễn phí có Wild ở cột 1: đọc được (khi đọc, Wild ở đâu cũng là Wild), không rút được (bảng cột 1 không có Wild).
- `abro` "80" ở khung vào vòng của ODT là một dải khác. Server gửi dải của mức như đang mang; client đọc `bro` ở khung đó.

**Đột biến** (đã khôi phục):
- M13, mỗi Scatter ăn ô một lần ⇒ 1 bài đỏ.
- M14, gom chữ qua các lượt ⇒ 3 bài đỏ (phiên ghi 2, bài gom chữ, bài lệnh hũ).
- M15, mở cột 2 và 4 ở lượt thường ⇒ 1 bài đỏ.

## 17. Bí Ngô Ma Quái (429)

Thiết kế, câu hỏi BN1–BN7 và plan: thiết kế respin (đã xoá ở gói dọn 2C) §3.2, §7, §10.1 (làn `game/cc30-respin`, đợt 10;
2026-11-12, chờ chủ dự án duyệt). Lõi họ thêm ở bản này: bước `rg` (`PlayCommand.Respin`), thang 10 mức khoá `a`, bộ đọc dòng, thắng lớn do server tính.

## 18. Frankenstein (433)

thiết kế respin (đã xoá ở gói dọn 2C) §3.3, §8, §10.2 — khung `slotlib` (`nm`, `fm`, `s 8`), respin Pin dính chỉ trong miễn phí.

## 19. Momotaro (432)

thiết kế respin (đã xoá ở gói dọn 2C) §3.4, §9, §10.3 — Chó respin ở cả lượt thường và miễn phí, thanh diệt quỷ theo mức cược,
vòng đánh Quỷ Vương.
