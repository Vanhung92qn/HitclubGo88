# Thiết kế và plan — họ Slot lớn: Thần Tài (204) trước, rồi Thủy Cung (205), Avenger (218), Hải Tặc (217)

Ngày: 2026-11-05 · Trạng thái: 🟢 HIỆN HÀNH — **chủ dự án duyệt theo đề xuất 2026-11-05 (Q1–Q15)**: cách server chạy bốn bản slot lớn trên lõi họ
Mini Slot, các quyết định đã chốt và plan từng bước có tiêu chí verify. Thần Tài, Thủy Cung, Avenger LIVE (2026-11-06, 2026-11-07); **Hải Tặc: HT1–HT18 duyệt theo đề xuất 2026-11-07 (§18), E1–E9 xong, LIVE `df1ee97` (2026-11-07), hướng dẫn thử §18.3**. **Đợt 2 (bot quay hũ, chơi thử dễ trúng, lịch sử hũ ảo + vinh danh ảo, vá client #34): duyệt theo đề xuất 2026-11-08 (§19); F1–F7 xong, chờ lead gộp + deploy + phát hành #34 (§19.5)**.

> **Gói dọn 2C (V732, 2026-12-17):** dòng Hitclub + Go88 không còn bốn bản slot lớn của Sunwin — Thần Tài Classic (204), Thủy Cung (205), Hải
> Tặc (217), Avenger (218) mất công tắc, dây và host. Phần họ dùng chung vẫn chạy cho Thần Tài WildPops (2204, client vẫn gửi 204): lưới
> `ThanTaiGrid`, `LinePays`, `Gamble` (X2), `PickBonus`, kho lượt, đối soát, lịch sử. Luật thuần Avenger (`Games.Slots/Avenger`, Sáu viên đá) giữ
> cùng bài test luật, không game. Cơ chế chuỗi miễn phí của Hải Tặc (`FreeSpinChain`, `SlotChainPlaysAsItsStateSays`) còn trong mã, không game
> nào dùng (chờ bước 6.3). Mọi đoạn về bốn bản đó dưới đây là lịch sử.

Hợp đồng dây (có `file:dòng`): [`HOP-DONG-SLOT-LON.md`](HOP-DONG-SLOT-LON.md). Họ Mini Slot: [`THIET-KE-MINI-SLOT.md`](THIET-KE-MINI-SLOT.md). Chính sách
can thiệp: [`TINH-NANG-CHO-PHEP.md`](TINH-NANG-CHO-PHEP.md). Khuôn phiên nhiều bước có ký quỹ: [`THIET-KE-TREN-DUOI.md`](THIET-KE-TREN-DUOI.md) §5–§7.

Mục lục: 1 Tóm tắt · 2 Câu hỏi cần chốt · 3 Luật Thần Tài và RTP · 4 Kiến trúc · 5 Đường tiền · 6 Lược đồ · 7 Kịch bản hỏng · 8 Socket, REST, vá client ·
9 Can thiệp · 10 Đối soát, nén, lịch sử · 11 Plan Thần Tài · 12 Ba bản sau · 13 Tệp dùng chung · 14 Ngoài phạm vi · 15 Thử như người chơi ·
16 Thủy Cung · 17 Avenger · 18 Hải Tặc: duyệt 2026-11-07, E1–E9 xong (§18.3 hướng dẫn thử)

## 1. Tóm tắt

- Bốn bản là bản mới của họ `Games.Slots`: dùng lại `ISlotMachine`, `LineGrid`, `game.slot_pool`, `game.slot_spin`, `SlotSpinStore`, hũ `SlotJackpot` (28) và
  tham chiếu `SlotSpin` (15), tất cả nhận gid làm tham số. Họ có thêm ba tính năng Mini Slot không có: **quay miễn phí**, **vòng thưởng nhặt vật**, **X2**.
- Đọc client cho ba điều khác giả định ban đầu (`HOP-DONG-SLOT-LON.md` §2):
  1. **Vòng thưởng không kéo dài qua nhiều lệnh.** Kết quả đến sẵn trong khung 1302 (`hMG`, `MG`); client chỉ cho người chơi mở ra xem. Nó thuộc giao
     dịch của lượt quay.
  2. **Không bản nào gửi 1308.** Lượt miễn phí là quyền server giữ theo (người, game, mức cược), tiêu bằng 1302 thường. Quyền không phải tiền nên không
     cần ký quỹ: nó là một dòng DB, đổi bằng cập nhật có điều kiện **trong cùng giao dịch** với lượt quay.
  3. **Tiền chờ giữa các lệnh chỉ có ở X2** (1306 nhiều lần rồi 1309), và chỉ ở Thần Tài, Hải Tặc. Đề xuất: ký quỹ X2 luôn bằng tiền đang giữ
     (`AccountKind` 62, tham chiếu 19), theo khuôn ký quỹ phiên của Trên Dưới.
- Mỗi lượt quay, kể cả lượt miễn phí có vòng thưởng hay nổ hũ, vẫn là **một giao dịch sổ cái nguyên tử**.
- Đề xuất làm **Thần Tài trọn vẹn trước** (luật, tiền, socket, REST, đối soát, nén, admin), rồi nhân ra ba bản còn lại, mỗi bản một phase có câu hỏi riêng (§12).

## 2. Câu hỏi đã chốt

Chủ dự án duyệt theo đề xuất 2026-11-05: cột "Đề xuất" dưới đây là quyết định.

| # | Câu hỏi | Đề xuất | Vì sao / đánh đổi |
|---|---|---|---|
| **Q1** | Làm cả 4 bản cùng lúc hay một bản trước? | **Thần Tài trọn vẹn trước**, rồi Thủy Cung → Avenger → Hải Tặc | Thần Tài có đủ ba tính năng (miễn phí, vòng thưởng, X2) nên lõi họ được dựng và kiểm một lần. Thủy Cung dễ nhất (không Wild, không X2); Avenger thêm Wild phủ cột; Hải Tặc khó nhất (Wild dính, bộ ký hiệu miễn phí riêng, ×2 tổng, X2 có trần) |
| **Q2** | RTP mục tiêu? | **~93,5% tính cả hũ**, như Kim Cương, Dragon Ball. X2 tính riêng: **99% mỗi lần lật** (50% × 1,98) | X2 là lựa chọn của người chơi, không nằm trong RTP lượt quay. Phần chia giữa dòng, miễn phí, vòng thưởng, hũ chốt ở B1 và báo lại bằng số tính chính xác + mô phỏng |
| **Q3** | Hũ theo khuôn Mini Slot hay khác? | **Khuôn Mini Slot**: tiền thật trong sổ, một hũ mỗi (gid, mức), nổ tự nhiên khi 5 Jackpot trên một dòng, người trúng nhận cả hũ, hũ về mầm cùng giao dịch. Mầm **5.000 × mức cược** = 500K / 5 tr / 50 tr (đúng ảnh luật), góp **1% tổng cược**. Một lượt nổ tối đa một lần; dòng 5 Jackpot thứ hai trả như 4 Jackpot | Ảnh Thần Tài in đúng ba mầm này; Hải Tặc cũng in 5.000 × mức. Không phải Mô hình A (`THIET-KE-HU.md` §1 đã tách slot quay hũ ra) |
| **Q4** | Wild "2 - 8, 2 - 50, 2 - 1000, 2 - 5000"? | Đọc là **2 / 3 / 4 / 5 Wild** liên tiếp trả **8 / 50 / 1000 / 5000** × mức dòng; số "2" in lặp là lỗi ảnh | Cách khác: Wild không tự trả. Bảng đọc như vậy tăng dần đều và 5 Wild = 5.000 × mức, bằng mầm hũ |
| **Q5** | Wild có thay Jackpot? | **Không**: giải Jackpot và nổ hũ cần Jackpot thật | Ảnh Thần Tài chỉ trừ Scatter, Bonus; ảnh Hải Tặc trừ cả Jackpot. Thay cả Jackpot thì hũ nổ dễ hơn nhiều; chọn theo chữ thì chỉnh lại trọng số |
| **Q6** | Đọc dòng thế nào? | **Liên tiếp từ cuộn 1 sang phải**; mỗi dòng trả **một** giải cao nhất (so cách đọc Wild riêng với từng ký hiệu Wild thay); cộng mọi dòng đã chọn | Hải Tặc in đúng quy tắc này; Thần Tài không in, chọn cùng họ |
| **Q7** | Quay miễn phí? | Scatter ở **bất kỳ ô nào**: 3 / 4 / ≥5 ⇒ 3 / 6 / 18 lượt. Lượt giữ **mức cược và dòng** của lượt trúng; lượt kế ở đúng mức đó tự là lượt miễn phí tới hết; trúng thêm thì cộng; lượt miễn phí vẫn có vòng thưởng và nổ hũ; **không hết hạn** | Đúng ảnh ("tương đương quay thường và vẫn nhận được các giải khác") và đúng cách client đếm (`HOP-DONG-SLOT-LON.md` §5) |
| **Q8** | Ai trả tiền cược của lượt miễn phí? | **Nhà cái cược thay**, nên lượt miễn phí vẫn góp 1% vào hũ | Sổ cái đòi mỗi giao dịch chạm ít nhất hai tài khoản khác 0 (`Platform.Core/Ledger/LedgerCommand.cs:81-89`). Lượt miễn phí thua trắng mà không góp hũ thì không có bút toán nào: phải thêm một loại lượt không có giao dịch sổ cái, và chống trùng, đối soát, nén đều phải biết thêm loại đó. Nhà cái cược thay giữ một đường duy nhất qua sổ cái, `CHECK` "góp ≥ 1" của `slot_spin` giữ nguyên. Chi phí: nhà cái góp hũ thêm 1% tổng cược mỗi lượt miễn phí |
| **Q9** | Vòng thưởng Lucky Cat Treasure? | Server rút sẵn khi quay: **hệ số** đều trong bộ in theo số Bonus (3 ⇒ 1/2/3, 4 ⇒ 2/3/4, ≥5 ⇒ 3/4/5); **số vật** mở trước đèn vỡ 2–8, ít thì hay gặp hơn; **giá mỗi vật** là bội nguyên của tổng cược (khởi điểm 1, 2, 3, 5, 10). `m = Σ giá × tổng cược × hệ số`. Tiền vào ví trong giao dịch của lượt quay và nằm trong `mX`; có cả trong lượt miễn phí | Số chính xác (phân bố số vật, bảng giá) chốt ở B1 để đạt Q2, là dữ liệu như trọng số cuộn. Giá nguyên ⇒ không số thực trên dây, `b2` vẫn là số như client đòi |
| **Q10** | X2: tiền nằm đâu giữa các lần lật? | **A — ký quỹ luôn bằng tiền đang giữ** (bảng dưới) | Khuôn Trên Dưới (Q7 = B đã duyệt): tiền rủi ro nằm trên tài khoản tường minh, mỗi bước là một bút toán truy được, đối soát "ký quỹ = tiền đang giữ" một câu. B đơn giản hơn nhưng tiền đang giữ tiêu được ở game khác giữa hai lần lật |
| **Q11** | Luật X2? | Thắng **50%** (RNG mật mã), nhân **1,98** làm tròn xuống (ảnh 1.200 ⇒ 2.376). Mở cho lượt có `mX > 0`, trừ lượt nổ hũ và lượt chơi thử. Trần Thần Tài **5 lần** (ảnh không ghi; Hải Tặc in 3), tới trần thì tự trả vào ví. Tiền X2 còn treo (đóng bằng nút X, rớt mạng) tự về ví khi quay lượt kế hoặc sau **2 phút** không lật. Hai 1306 cách nhau dưới 1 s thì bỏ cái sau | Màn vẽ 2 trong 4 lá thắng ⇒ 50%. Trần và 2 phút chủ dự án đổi được (là cấu hình) |
| **Q12** | Chơi thử 1307? | Trả một lượt **ảo**: rút và tính như thật, không tiền, không ghi DB, không lượt miễn phí (`fss` 0), không X2; vòng thưởng vẫn hiện; nổ hũ hiện bằng mầm | Client có nút chơi thử và chờ trả lời mãi nếu server im (`HOP-DONG-SLOT-LON.md` §4) |
| **Q13** | Trang admin? | **Mở rộng `MiniSlot.tsx`**: công tắc, thống kê (lượt, vào/ra, RTP đo được tách theo nguồn, số vòng thưởng, lượt miễn phí, X2), hũ, auto thua %, ép lượt kế (lưới 5×3 + nút nhanh: nổ hũ, 3 Scatter, 3 Bonus), X2 thua % | Dựng trên trang admin Mini Slot bản 2 (V174), bản viết lại gần hết `MiniSlot.tsx`; nó đã vào `main` (`bc2c92f`) và đã gộp vào nhánh làn ngày 2026-11-05 |
| **Q14** | Bot quay hũ cho slot lớn (như Mini Slot §12)? | **Không trong đợt này**; đề xuất sau khi chủ dự án chơi thử | Không cần cho client chạy đúng; thêm nhịp, chi phí và câu hỏi riêng |
| **Q15** | Lịch sử? | "Lịch Sử Hũ": các lượt nổ hũ của game, mọi người, mới nhất trước, `description` "Nổ Hũ". Popup "Lịch sử chơi": `#TT<id> - Cược 2,500, Kết quả : 3 dòng, Thắng 1,200`; một phiên X2 là một dòng | Client không quyết chữ; giữ cùng kiểu Mini Slot |

**Q10, hai phương án X2.** `m` = tiền lượt thắng, `cₖ` = tiền đang giữ sau `k` lần thắng, `cₖ = ⌊cₖ₋₁ × 198 / 100⌋`, `c₀ = m`.

| | **A — ký quỹ = tiền đang giữ (đề xuất)** | B — tiền ở ví |
|---|---|---|
| Lần lật đầu | ví `−m`; thắng: ký quỹ `+c₁`, nhà cái `−(c₁ − m)`; thua: nhà cái `+m` | thắng: ví `+(c₁ − m)`, nhà cái `−(c₁ − m)`; thua: ví `−m`, nhà cái `+m` |
| Lần lật thứ k | thắng: nhà cái → ký quỹ phần chênh; thua: ký quỹ `−cₖ₋₁` → nhà cái | như lần đầu, trên ví |
| Dừng 1309 | ký quỹ `−c` → ví | không bút toán |
| Tiền đang giữ | trên một tài khoản riêng, không tiêu được | trong ví, tiêu được ở game khác giữa hai lần lật |
| Bỏ đi giữa chừng | cần tự thu (quay kế, 2 phút) | không có gì treo |
| Số mới | `AccountKind` 62, tham chiếu 19, nén cho tham chiếu 19 | tham chiếu 19 |

## 3. Luật Thần Tài và RTP

**Rút:** mỗi ô rút độc lập theo trọng số của cuộn đó (`WeightedSymbols`, `LineGrid.Draw`, như họ), RNG mật mã tiêm vào. Ký hiệu nào xuất hiện ở cuộn nào là
dữ liệu trọng số.

**Đọc một lượt** (thuần, không I/O; cùng đối số luôn ra cùng kết quả):

1. Mỗi dòng đã chọn: với mỗi ký hiệu trả tiền S, đếm chuỗi liên tiếp từ cuộn 1 gồm S hoặc Wild (Wild không thay Jackpot, Scatter, Bonus — Q5); đếm riêng
   chuỗi Wild. Dòng trả giải lớn nhất theo bảng (`HOP-DONG-SLOT-LON.md` §10.2). 5 Jackpot thật ⇒ dòng nổ hũ (`iJ`); dòng thứ hai như vậy trả như 4 Jackpot.
2. Scatter, Bonus: đếm trên cả 15 ô. Scatter ≥ 3 ⇒ lượt miễn phí (Q7). Bonus ≥ 3 ⇒ vòng thưởng (Q9).
3. Tiền của lượt: `W` (các dòng) + `B` (vòng thưởng) + `J` (hũ). `mX = W + B + J`. Mọi số là số nguyên; bảng trả và giá vật nhân với mức cược 100 trở lên
   luôn ra số nguyên, tầng bảng khẳng định lúc nạp (`PayRates.Pay`).

**Vòng thưởng** (thuần): `PickBonus.Draw(random, bonusCount, totalBet)` → hệ số, danh sách vật (vật cuối là đèn vỡ, giá 0), `m`. Khung `MG` dựng lại được
từ hệ số và danh sách vật đã lưu, nên gửi lại cùng lệnh ra đúng khung cũ.

**RTP** (B1, báo số cho chủ dự án):

- Tính chính xác từng phần: dòng (các ô độc lập ⇒ phân bố mỗi dòng là tích theo ô), số Scatter / Bonus (quy hoạch động trên 15 ô), chuỗi miễn phí có trúng
  thêm (kỳ vọng hình học), vòng thưởng (trung bình của bảng), hũ (tần suất nổ × mầm + 1% góp).
- Mô phỏng ≥ 20 triệu lượt trả tiền, mỗi lượt kèm cả chuỗi miễn phí nó sinh ra; báo RTP ± 1 độ lệch chuẩn và tần suất nổ hũ, miễn phí, vòng thưởng.
- Trọng số và bảng giá vật là đề xuất của B1, chỉnh được mà không đổi logic; client không biết chúng.

**Số đo B1 (2026-11-06, `ThanTaiRtpTests`; phần hũ đính chính 2026-12-14):**

| Phần | Tính chính xác | Ghi chú |
|---|---|---|
| Dòng | 79,352% | một dòng qua đủ 11⁵ cách bày 5 ô, qua `LinePays.Read` thật |
| Vòng thưởng | 6,319% | mở 1/252 lượt; trung bình 15,9 × tổng cược một vòng |
| Chuỗi miễn phí | 6,630% | trúng 1/49 lượt, 0,0709 lượt miễn phí trúng mỗi lượt ⇒ 0,0763 lượt miễn phí mỗi lượt trả tiền |
| Hũ | 1,264% mỗi lượt | 1% góp + nổ 1/75.627 lượt × mầm 200 tổng cược. Nổ khi có ít nhất một dòng 5 Jackpot trong 25 dòng; một lượt nổ một lần, dòng 5 Jackpot thứ hai trở đi trả như 4 Jackpot (`ThanTai/Classic/ThanTaiClassicMachine.cs:86-104`, `SlotSpinStore.cs:339`). **Đính chính 14/12**: bài cũ tính hũ mỗi dòng (1/72.631 là số dòng 5 Jackpot trung bình mỗi lượt), ra 1,275% và tổng 93,577%; mã chưa bao giờ trả như thế |
| **Tổng** | **93,566%** | `(dòng + vòng thưởng + hũ) × (1 + 0,0763)` |

Mô phỏng **20 triệu lượt trả tiền**, mỗi lượt kèm chuỗi miễn phí của nó, hũ là một quỹ được mọi lượt góp 1% và về mầm khi nổ: phần không hũ
**92,103% ± 0,094%** (chính xác 92,205%), hũ 1,353% (280 lần nổ; chính xác 1,360% kể cả lượt miễn phí, trước đính chính 14/12 ghi 1,372%). Trọng số mỗi cuộn (phần nghìn, năm cuộn như
nhau): Wild 90 · Jackpot 56 · Cóc 45 · Xu 54 · Pháo 63 · A 99 · K 138 · Q 176 · J 217 · Scatter 40 · Bonus 22. Vòng thưởng: 2–8 vật (trọng số
30 · 25 · 18 · 12 · 8 · 5 · 2), giá ×1 · ×2 · ×3 · ×5 · ×10 tổng cược (trọng số 45 · 30 · 15 · 8 · 2), đèn vỡ là vật 0.

## 4. Kiến trúc

Tầng họ không ghi gid (`CLAUDE.md` §2); phần riêng một bản nằm trong thư mục con của bản.

```
src/Games.Slots/                      luật thuần, họ
  ISlotMachine, SpinOutcome           + phần tính năng (lượt miễn phí trúng, vòng thưởng); Mini Slot trả rỗng
  LinePays                            đọc dòng trái → phải, Wild thay, một giải mỗi dòng (bảng trả là dữ liệu)
  Scatters                            đếm ký hiệu ở mọi ô
  PickBonus                           vòng thưởng nhặt vật: hệ số, vật, tổng
  Gamble                              X2: tỉ lệ thắng, hệ số 198/100, trần
  SpinChooser                         auto thua: lượt "không có gì" = không dòng, không miễn phí, không vòng thưởng, không nổ
  ThanTai/ThanTaiGrid                 phần chung của họ: ký hiệu, 25 đường, lượt miễn phí, bảng giá vật, mức cược
  ThanTai/Classic/ThanTaiClassicMachine  bản 204: bảng trả, trọng số, số thứ tự dòng, X2 trần 5
src/Platform.Infrastructure/Games/Slots/
  SlotSpinStore                       + quyền miễn phí (đọc dưới khoá, đổi có điều kiện), vòng thưởng; hành vi Mini Slot không đổi
  SlotGambleStore                     X2: lật, thu, đọc phiên dở
  SlotHistoryStore                    + fetchSlotJackpotHistory
src/Platform.GameHost/Games/Slots/
  SlotCommands                        + 1306, 1307, 1309
  SlotGambleSweeper                   thu X2 treo, chạy ở mọi host
  ThanTai/Classic/ThanTaiClassicWire  khung 1300 / 1302 / 1307 / 1304 / 1306 của Thần Tài
src/Platform.Protocol/Slots/          tên ô tường minh: crd, fss, fs, hMG, MG, rate, items, stg, b2, m, lsp, lss, ex2, gs, taxes, tax, iid
```

- Không thêm dự án ⇒ không đổi `Dockerfile`, `Platform.slnx`, `DependencyRulesTests` (vẫn chạy `python -B tools/test_service_tags.py` để chắc).
- 🔴 **Hồi quy Mini Slot ở mọi bước:** `Games.Slots.Tests`, `SlotSpinStoreTests`, `SlotBotSpinTests`, socket slot, `SlotEndpointContractTests` xanh nguyên
  trạng; khung Mini Slot không đổi một byte (không `crd`, `fss`, không `gid` trên dòng `Js`).

## 5. Đường tiền

### 5.1 Lượt quay — một giao dịch (khuôn `SlotSpinStore` hiện có)

1. Khoá theo `account_id` tăng dần: ví chính, `HouseCapital`, hũ (gid, mức cược).
2. Trong giao dịch: phiên còn sống, công tắc mở. Đọc **dưới khoá** dòng quyền miễn phí (người, gid, mức) `FOR UPDATE`: còn lượt ⇒ lượt miễn phí, chơi với
   dòng đã lưu; hết ⇒ lượt trả tiền, số dư ví (đọc dưới khoá) phải đủ.
3. Cần gạt (§9) → ký hiệu → đọc lượt → có vòng thưởng thì rút `MG` → có Scatter thì số lượt trúng thêm.
4. Bút toán, `S` tổng cược, `C = ⌊S × 1%⌋`, `T` phần bù hũ về mầm:

   | Tài khoản | Lượt trả tiền | Lượt miễn phí (nhà cái cược thay, Q8) |
   |---|---|---|
   | Ví người chơi | `−S + W + B + J` | `+W + B + J` |
   | Hũ | `+C − J + T` | `+C − J + T` |
   | `HouseCapital` | `+(S − C) − W − B − T` | `−C − W − B − T` |

   Tổng bằng 0; luôn có ít nhất hai tài khoản khác 0 vì `C ≥ 1`.
5. `INSERT game.slot_spin` (thêm cột §6); đổi quyền miễn phí bằng `UPDATE … WHERE … AND remaining = <số đọc được>`, kiểm đúng 1 dòng (rule 18).
6. `COMMIT`, rồi mới trả 1302 (rule 19).

- Khoá chống trùng giữ nguyên `sl:spin:<request_id>`; nội dung băm (intent) của lượt Mini Slot không đổi. Gửi lại cùng lệnh ⇒ đọc lại dòng và dựng lại đúng
  khung (`MG` từ hệ số và vật đã lưu, `fss` từ cột "còn lại").
- Lượt trả tiền ở mức khác không đụng quyền của mức này. Bản có X2: trước giao dịch quay, cùng lệnh, thu X2 đang dở của người đó (§5.2) bằng giao dịch riêng;
  thu không xong thì không quay, trả "bận".
- Không đẩy số dư sau lượt quay (`LedgerBalancePublisher` đã bỏ qua tham chiếu 15).

### 5.2 X2 — phương án A (Q10)

| Việc | Bút toán (tổng 0) | Dòng phiên |
|---|---|---|
| Lật lần đầu, thắng | ví `−m`; ký quỹ `+c₁`; nhà cái `−(c₁ − m)` | tạo phiên `playing`, bước 1, `credit = c₁` |
| Lật lần đầu, thua | ví `−m`; nhà cái `+m` | tạo phiên `lost` |
| Lật lần k, thắng | nhà cái `−(cₖ − cₖ₋₁)`; ký quỹ `+(cₖ − cₖ₋₁)` | bước k, `credit = cₖ` |
| Lật lần k, thua | ký quỹ `−cₖ₋₁`; nhà cái `+cₖ₋₁` | `lost`, `credit = 0` |
| Thu: 1309, quay lượt kế, 2 phút, chạm trần | ký quỹ `−c`; ví `+c` | `collected` |

- Lật lần đầu cần lượt có X2 mở là **lượt mới nhất** của người đó ở game đó, chưa ai lật, quay trong vòng một ngày (`OfferLife`, soát B9), và ví còn ít
  nhất `m` (đọc dưới khoá); không thì trả 1306 không `iid`.
  Không có dòng "đề nghị X2" nào được ghi khi quay: `lsp` suy từ kết quả lượt.
- Mỗi lệnh một giao dịch (`PostWithinAsync`: lần lật đầu mở ký quỹ ngay trong giao dịch, ví không đủ thì sổ cái từ chối và không để lại tài khoản
  nào). Khoá: `sl:x2:start:<gamble_id>` (id lấy một lần cho mỗi lệnh, trước giao dịch), `sl:x2:pick:<gamble_id>:<bước>`,
  `sl:x2:collect:<gamble_id>:<bước>:<người thu>` (soát B9: nội dung băm phải gồm mọi giá trị công việc ghi, kể cả `collected_by`); cập nhật có
  điều kiện `status = playing AND step = n`, kiểm 1 dòng. Hai 1306 cùng lúc đọc cùng bước ⇒ cùng khoá
  ⇒ cái sau đọc lại kết quả cái trước; nội dung băm của lần lật không gồm mã đăng nhập (hai socket một người là một lần lật). Hai lệnh thu đọc cùng bước
  (mỗi người thu một khoá): điều kiện của dòng phiên để một bên trả, bên kia không ghi gì; đọc bước cũ thì điều kiện trượt. Hai lần lật đầu cùng một lượt thắng: chỉ mục `uq_slot_gamble_spin` giữ một.
- Ký quỹ một tài khoản mỗi phiên (chủ = id phiên), mở trong giao dịch lật đầu như Trên Dưới.
- Thắng hay thua rút bằng RNG mật mã trong giao dịch, qua cần gạt X2 (§9); gửi lại cùng khoá thì đọc lại bước đã lưu.
- `cₖ` luôn ≤ 2^53 − 1; trần số lần (Q11) chặn trước.
- X2 cho `LedgerBalancePublisher` đẩy số dư: kết quả đã lộ trong 1306, và 1309 không có trả lời nên đẩy là cách client thấy tiền về.
- Game đóng: phiên X2 đang dở vẫn lật và thu được; lật lần đầu bị từ chối.

### 5.3 Kết quả không rõ (rule 10)

- Lượt quay: như Mini Slot — thử lại **cùng khoá** tối đa 3 lần; đã ghi thì đọc lại dòng; vẫn không rõ thì trả `mgs` "Chưa rõ kết quả lượt quay, vui lòng xem
  Lịch Sử Cược", không bao giờ khoá mới.
- X2: thử lại cùng khoá; vẫn không rõ thì trả 1306 không `iid` (màn đóng). Lần đăng ký 1300 sau cho thấy phiên còn dở hay đã xong; số dư cho thấy tiền.
  🔴 Một cú bấm được **ngắm một lần** khi tới (`SlotGambleStore.AimAsync` → `SlotGambleAim`: lượt thắng mới nhất để bắt đầu, hay phiên đang chơi ở
  bước n, hay một lời từ chối); mọi lần thử lại hành động trên đúng cái đã ngắm, cùng khoá. Soát B9 bắt được bản đầu đọc lại trạng thái ở mỗi lần thử:
  lần đầu đã COMMIT mà mất câu trả lời thì lần sau thấy bước n+1 và lật thêm một lá người chơi không bấm (trái rule 10).

## 6. Lược đồ (V220, game đóng sẵn)

- `game.slot_pool`: ba dòng 204 (100 / 1.000 / 10.000; mầm 5.000 ×; góp 100 phần vạn).
- `game.game_switch`: 204 **đóng** khi V220 tạo (production: lead mở theo lời chủ dự án sau deploy `31986e6`, 2026-11-06).
- `game.slot_spin` thêm cột, có mặc định để mọi dòng cũ hợp lệ:
  `free_spin boolean`, `bonus_won bigint`, `bonus_multiplier smallint NULL`, `bonus_items smallint[] NULL`, `free_spins_won smallint`, `free_spins_left integer`,
  `free_spins_from bigint NULL` (lượt đã đổi quyền miễn phí trước nó, đọc dưới khoá: mắt xích cho đối soát — soát B9).
  `CHECK`: `bonus_won ≥ 0`; có vòng thưởng ⇔ có hệ số và vật; lượt miễn phí cũng góp hũ (giữ `contribution BETWEEN 1 AND total_bet`). Quyền `INSERT` thêm các cột mới.
- `game.slot_free_spin (player_id, game_id, stake)` khoá chính; `remaining integer ≥ 0`, `lines smallint[]`, `last_spin_id`, `changed_at`.
  Trigger chỉ khẳng định: `lines` chỉ đổi khi `remaining` đi từ 0 lên; chỉ vai trò runtime ghi.
- `game.slot_gamble`: `id` (tham chiếu 19, chủ ký quỹ), `game_id`, `player_id`, `spin_id UNIQUE` (không khoá ngoại: lượt đi theo nén), `base`, `credit`, `step`,
  `status` (2 `playing` · 3 `collected` · 4 `lost`), `collected_by` (người chơi · lượt kế · hết giờ · trần), `created_at`, `last_step_at`, `ended_at`.
  Chỉ mục duy nhất một phiên `playing` mỗi (người, game). `game.slot_gamble_step (gamble_id, step)` khoá chính: thắng/thua, `credit_before`, `credit_after`,
  `steered`. Trigger chỉ khẳng định, như V180: trạng thái chỉ `2 → 3 | 4`; phiên đã đóng bất biến; `credit` chỉ đổi khi `step` tăng hoặc lúc đóng; `lost` có `credit = 0`.
- `ledger.account_kind (62, 'slot_gamble_escrow', false, false)`; `AccountKind.SlotGambleEscrow = 62`; `LedgerReferenceKind.SlotGamble = 19`.
- Migration: `V220_bigslot.sql` dấu `20261106010500_BigSlot` (lúc gộp; bản làn là `…010000…`, trùng tiền tố với `20261106010000_TrenDuoiAdminBoard` đã áp); `V221_bigslot_compaction.sql` `20261106011000_BigSlotCompaction` (§10);
  `V222_bigslot_admin.sql` `20261106012000_BigSlotAdmin` (§9). V223–V229 để ba bản sau. So dấu với `origin/main` ngay trước khi tạo.

## 7. Kịch bản hỏng

| Kịch bản | Xử lý | Bài test (PostgreSQL thật) |
|---|---|---|
| Rớt mạng khi chờ 1302 | Lượt nguyên tử: hoặc đã ghi đủ, hoặc chưa ghi gì. Client tự dừng cuộn khi đăng nhập lại; lịch sử cho thấy lượt | `Spin_lost_after_commit_is_read_back_with_its_bonus_and_free_spins` |
| Rớt mạng giữa chuỗi miễn phí | Quyền nằm ở DB; 1300 trả `fss`; lượt kế ở mức đó vẫn miễn phí | `Free_spins_survive_a_new_socket` |
| Rớt mạng giữa X2 | Tiền ở ký quỹ; 1300 trả `lss` có `gs` ⇒ client mở lại màn X2; hoặc tự thu sau 2 phút | `Gamble_resumes_on_subscribe`, `Idle_gamble_is_collected` |
| Host khởi động lại | Không có gì trong RAM; quét X2 chạy ở mọi host | `Sweeper_of_another_host_collects` |
| Giết phiên DB giữa giao dịch | Rollback: quyền miễn phí, hũ, ký quỹ nguyên | `Killed_spin_keeps_the_free_spin` (`pg_terminate_backend` ở từng điểm) |
| Gửi lại cùng lệnh quay | `sl:spin:<request_id>`: đọc lại, không tiền hai lần | `Same_order_is_read_back` (có miễn phí và vòng thưởng) |
| Nhiều lượt cùng lúc, cùng mức còn 1 lượt miễn phí | Khoá dòng quyền + điều kiện `remaining`: đúng một lượt miễn phí | `Last_free_spin_is_spent_once` (20 lượt song song) |
| Bấm nhanh hai lá X2 | Cùng socket: hàng `Ordered` + cửa sổ 1 s bỏ cái sau. Hai socket: cùng bước ⇒ cùng khoá | `Two_picks_at_once_gamble_once` |
| 1309 đua với lật, với quét, với lượt kế | Điều kiện `status, step` quyết một bên; bên kia 0 dòng | `Collect_races_the_pick`, `Collect_races_the_sweeper` (200 lần): tổng vào = tổng ra |
| Đóng màn X2 bằng nút X | Tiền ở ký quỹ tới lượt kế hoặc 2 phút | `Spin_collects_the_open_gamble_first` |
| Lật X2 đã COMMIT nhưng mất câu trả lời, lệnh thử lại | Cú bấm ngắm một lần; thử lại cùng khoá ⇒ đọc lại đúng lần lật đó, không lật thêm | `A_click_asked_again_after_its_answer_was_lost_tells_what_it_made_and_picks_nothing_more` |
| Phiên X2 đã xong bị nén khi lượt quay của nó còn (lượt mới nhất của game được giữ) | Lượt thắng chỉ gấp đôi được trong một ngày (`OfferLife`); nén giữ 30 ngày ⇒ lượt được giữ không gấp đôi lại | `A_win_kept_past_its_compacted_gamble_is_never_gambled_twice`, `A_win_older_than_a_day_is_not_gambled_and_nothing_is_written` |
| Ví không còn `m` khi lật đầu | Từ chối, không ghi gì | `First_pick_needs_the_win_in_the_wallet` |
| Đọc lỗi trên đường tiền | Ném lỗi, không mặc định 0 (rule 20); đọc cần gạt lỗi ⇒ không can thiệp (rule 16) | `Lever_read_failure_draws_plainly` |
| Lỗi DB tạm ở vòng quét | Ghi Warning (`DatabaseWork.IsTransient`), không Error | bài host với DB giả: không dòng Error |

## 8. Socket, REST, vá client

### 8.1 Lệnh

Khai báo thêm trong `SlotCommands.Declared`; `ZoneCommands.ForHost` không đổi (đã nhận tham số `slots`).

| Lệnh | Hàng | Ngân sách | Hành vi |
|---|---|---|---|
| 1302 | `Ordered` | như Mini Slot | thêm: thu X2 dở trước khi quay (bản có X2) |
| 1307 | `Ordered` | như 1302 | lượt ảo (Q12); **luôn trả lời**; bản không có chơi thử thì bỏ |
| 1306 | `Ordered` | theo người, 5 lần rồi 1 lần mỗi 250 ms | luôn trả lời trừ khi trùng trong 1 s (bỏ, không trả lời) |
| 1309 | `Ordered` | như 1306 | không trả lời (client không đọc) |
| 1300 | như Mini Slot | | bản lớn đọc thêm quyền miễn phí và X2 dở; đọc lỗi thì không trả lời, như Mini Slot |

### 8.2 Khung

`ISlotWire` thêm khung 1304 riêng mỗi bản (bản lớn có `gid` trên dòng `Js`), khung 1306 và lượt ảo; Mini Slot giữ nguyên khung cũ. Thần Tài:

- 1300: `{cmd, gid, ls:[{lid, poss[5]}], Js:[{gid, J, aid:1, b}×3], fss:[{aid:1, b, fs, ls}], lss:[…], taxes:[{aid:1, tax:0.02}]}`.
- 1302 / 1307: `{cmd, gid, aid, mX, sbs[15], wls:[{lid, iJ, crd}], fss}`, thêm `hMG:1, MG:{rate, items, stg, m}` khi có vòng thưởng, `lsp:{ex2:true, m, gs:false}`
  khi X2 mở. Lỗi: `{cmd, gid, mgs}`, không ô nào khác.
- 1306: `{cmd, gid, iid:0|1, crd}`; lỗi: `{cmd, gid, mgs}`.

### 8.3 REST

- `fetchSlotMachineHistory`: dòng của 204 như Kim Cương; `money` = `mX`; `totalBet` = số thật rời ví (0 với lượt miễn phí); `symbols` theo `sbs` (§9 hợp đồng).
- `fetchSlotJackpotHistory` (mới, tầng họ): lượt có `jackpot_won > 0` của game, mới nhất trước, `money` = tiền hũ, `description` "Nổ Hũ".
- `jackpot/all`, 10000: dòng 204 tự có khi công tắc mở (đọc `slot_pool`).

### 8.4 Vá client (không bắt buộc)

Server sống được với mọi tật ở `HOP-DONG-SLOT-LON.md` §14. Hai vá nhỏ đề xuất, chỉ làm nếu chủ dự án muốn, trên nhánh client `bigslot/client`
(`H:\client-bigslot`), số vá do lead cấp, ghi `docs/VA-CLIENT.md`, không phát hành:

1. Nút X của màn X2 hành xử như "Dừng" (gửi 1309): tiền về ví ngay thay vì chờ lượt kế hay 2 phút. Người chơi thấy thêm bảng "Chúc mừng…" khi đóng ⇒ cần duyệt.
2. Sửa điều kiện toast lỗi X2 (`TT/ASX2View.ts:139`) để chữ lỗi hiện ra.

## 9. Can thiệp (trang P8)

Theo `TINH-NANG-CHO-PHEP.md`: hợp lệ, ghi sổ như lượt thường, chỉ đổi kết cục. Cổng lab như mọi game: chỉ áp khi đăng ký công khai đóng.

- Lượt quay, thứ tự giữ như Mini Slot: **lệnh ép lượt kế** (ký hiệu đích danh, hoặc nổ hũ) > **auto thua %** (rút lại tới khi lượt không có gì: không dòng,
  không Scatter ≥ 3, không Bonus ≥ 3, không nổ) > RNG. Ép 3 Scatter là cách cho lượt miễn phí; ép 3 Bonus là cách mở vòng thưởng (nội dung vòng vẫn rút RNG).
  Lượt miễn phí cũng chịu auto thua. `slot_spin.outcome_from` ghi nguồn để RTP đo được tách phần can thiệp.
- X2: **X2 thua %** theo game (cột mới của `game.slot_lever`): trúng thì lần lật đó thua; bước bị can thiệp có `steered = true`.
- Hàm ghi và đọc của trang admin là `SECURITY DEFINER` thuộc vai trò `NOLOGIN` theo V140 (`result_setter` ghi, `admin_board_reader` đọc), dựng trên bản mới
  nhất của hàm bảng slot (V174 nếu đã gộp).

## 10. Đối soát, nén, lịch sử

- **Đối soát** (`LedgerReconciler.Slots.cs`, thêm):
  - mỗi lượt khớp đúng giao dịch của nó theo công thức §5.1, cả lượt miễn phí (ví không bị trừ);
  - quyền miễn phí: `remaining` bằng `free_spins_left` của lượt mới nhất cùng (người, game, mức) còn trong DB, và mỗi lượt có
    `free_spins_left` = lượt trước − (1 nếu miễn phí) + `free_spins_won` (chịu được nén 30 ngày: chỉ so các lượt còn lại);
  - X2: phiên `playing` có ký quỹ = `credit`; phiên đóng có ký quỹ 0; bút toán ví theo tham chiếu 19 = `−base` (+ `credit` lúc thu); chuỗi bước liền mạch;
    phiên `playing` quá hạn quét > 5 phút thì báo.
- **Nén P7b** (`V221_bigslot_compaction.sql`): chép năm hàm `CREATE OR REPLACE` từ định nghĩa mới nhất trên `origin/main` (hiện V201), thêm nhánh tham chiếu
  19: phiên X2 đã đóng quá 30 ngày đi cùng các bước và giao dịch, ký quỹ về 0; mỗi game giữ phiên mới nhất. Lượt quay (kể cả lượt miễn phí) vẫn là nhánh 15
  có sẵn. Dòng `slot_free_spin` không mang tham chiếu nên ở lại. 🔴 Lead dựng lại chuỗi khi gộp, so từng dòng.
- **Lịch sử:** `HistoryRounds` + `GameHistory` thêm nhánh 204 (`TT`) và tham chiếu 19 (một dòng mỗi phiên X2); `ServiceOf` 204.
- `game-probe`: 204 có `slot_pool` nên rơi vào loại "không có lease lái", như Mini Slot.
- **Soát B9 (2026-11-06, hai vòng):** mỗi loại nén theo luật bảng của chính nó — vòng 1 cho phiên X2 chờ lượt quay của nó bị nén trước (`NOT
  EXISTS slot_spin`), vòng 2 bắt được: lượt nén bị ngắt giữa loại 15 và 19 để lại phiên "quá hạn" dưới mốc của lượt xong gần nhất ⇒ kiểm
  `CompactionHorizonHolds` hỏng ⇒ mọi lượt nén sau bị từ chối. Thay bằng: lượt thắng chỉ gấp đôi trong một ngày (`SlotGambleStore.OfferLife`), nén giữ
  30 ngày ⇒ lượt được giữ sau khi phiên bị nén không gấp đôi lại được. Chuỗi quyền miễn phí nối bằng `slot_spin.free_spins_from` (lượt đã đổi quyền
  trước nó, đọc dưới khoá), dòng quyền so với `slot_free_spin.last_spin_id`: không đồng hồ (id giao dịch sổ cái lấy trước mọi khoá; đồng hồ có thể lùi),
  không phụ thuộc nén giữ lượt nào; liên kết tới lượt đã bị nén thì không xét.
- **Đã biết, chấp nhận (soát B9):** lần lật đầu đọc "lượt mới nhất" ngoài giao dịch — socket khác quay xen giữa thì phiên gắn vào lượt cũ, tiền vẫn khớp
  (ký quỹ = tiền đang giữ); nháy đúp hai lá chỉ thành hai lần lật nếu lần trước COMMIT và trả lời mất ≥ 1 s; đối soát không xét lượt có liên kết tới
  lượt đã bị nén; bản có X2 **một** lần lật (trần 1) sẽ làm N3 của nén từ chối phiên thắng (thắng ở lần đầu là trả
  ngay trong một giao dịch, ví ròng +(c − m) mà vị thế nói "cược m") — Thần Tài trần 5 nên không chạm; bản sau có trần 1 phải tách hoặc đổi vị thế.
- **Đã làm (B7, 2026-11-06):** chuỗi quyền miễn phí xếp theo **id giao dịch sổ cái** của lượt, không theo id lượt (id lượt lấy trước giao dịch:
  hai socket của một người có thể commit lệch thứ tự; quyền đọc dưới khoá nên thứ tự giao dịch là thứ tự tiêu). Kiểm "phiên X2 bị bỏ quá 5 phút" là kiểm
  **vận hành** (`ReconciliationChecks.IsOperational`): vòng quét chết không được chặn cả lượt nén. Lịch sử hồ sơ: "Thần Tài", mã `TT`; lượt miễn phí
  "Quay miễn phí", sau số dòng nói "vòng thưởng" và "+n lượt miễn phí"; phiên X2 đã xong một dòng `#TT<id lượt> X2 - Gấp đôi <tiền>, Kết quả : <n> lần
  lật` (chữ của dự án, chủ dự án đổi được).

## 11. Plan Thần Tài

Làn `H:/game-bigslot`, nhánh `game/bigslot`, V220–V229, dấu EF từ `20261106010000`, `AccountKind` 62, tham chiếu 19. Test có DB chạy trên `C:\pg-test`
(cổng 55433, chuỗi kết nối chỉ trong biến môi trường), chỉ lớp test của phần đổi, tuần tự `-parallelMode none`, không chạy trọn bộ, không CI VPS. Mỗi bước
xong: `docs/NHAT-KY.md`, thuật ngữ vào `CLAUDE.md`, commit, `git push origin game/bigslot`.

| Bước | Việc | Verify (hiện vật) | Đột biến (≤ 12, chỉ mã tiền mới) |
|---|---|---|---|
| **B1** | Luật thuần: `LinePays`, `Scatters`, `PickBonus`, `Gamble`, `SpinChooser` mở rộng, `ThanTai/ThanTaiMachine`; trọng số + bảng giá vật | Bảng trả từng ký hiệu; 25 dòng khớp bảng §10.3 hợp đồng; X2 1.200 ⇒ 2.376; công thức `Σ × tổng cược × hệ số = m`; hệ số luôn trong bộ in; vật cuối giá 0. **RTP tính chính xác + mô phỏng ≥ 20 triệu lượt trả tiền (kèm chuỗi miễn phí), báo ± 1σ** và tần suất nổ, miễn phí, vòng thưởng. `Games.Slots.Tests` cũ xanh; `GameRulesPurityTests` | M1 Wild thay Jackpot · M2 đếm Scatter chỉ trên dòng ⇒ đỏ |
| **B2** | V220 + dấu EF + `AccountKind` 62, tham chiếu 19 | Áp trên DB thật: `LiveMigrationTests`, enum khớp DB, `CardTableSchemaTests` (danh sách `account_kind`), `GameSwitchTests` (204 đóng); `SELECT` thấy 3 dòng hũ 204; dòng `slot_spin` cũ hợp lệ | (thuộc B3) |
| **B3** | `SlotSpinStore`: lượt miễn phí, vòng thưởng | Tổng bút toán 0; số dư từng đồng; lượt miễn phí không trừ ví và vẫn góp hũ; quyền giảm đúng 1; trúng thêm cộng dồn; mức khác không đụng quyền; gửi lại cùng lệnh ra đúng khung (`MG`, `fss`); giết phiên ở từng điểm; 20 lượt song song tiêu đúng lượt miễn phí cuối; hồi quy `SlotSpinStoreTests` 24, `SlotBotSpinTests` 7 | M3 lượt miễn phí trừ ví · M4 bỏ điều kiện `remaining` · M5 đọc quyền ngoài khoá · M6 bỏ `B` khỏi bút toán ví ⇒ đỏ |
| **B4** | `SlotGambleStore` + `SlotGambleSweeper` | Ký quỹ = `credit` sau từng bước; thua đưa ký quỹ về 0; thu một lần; trần thì tự thu; mọi kịch bản X2 ở §7 (đua 200 lần: tổng vào = tổng ra); quét ở host khác; lỗi DB tạm ghi Warning | M7 thắng không chuyển phần chênh vào ký quỹ · M8 bỏ điều kiện `step = n` · M9 thu hai lần ⇒ đỏ |
| **B5** | `ThanTaiWire`, `SlotCommands` (1306, 1307, 1309), 1300 đọc quyền + X2 | Socket thật qua `Platform.GameHost.Tests`, **cả MessagePack và JSON**: 1300 (`ls` 25 × 5, `Js` có `gid`, `fss`, `lss`, `taxes`), 1302 thường / miễn phí / có vòng thưởng / nổ hũ / lỗi, 1307, 1304, 1306 thắng / thua / lỗi, 1309; 1302 và 1307 luôn được trả lời; thành công chỉ sau `COMMIT`; khung Mini Slot không đổi | M10 bỏ `gid` trên dòng `Js` · M11 `crd` → `Crd` · M12 1300 thiếu `fss` ⇒ đỏ |
| **B6** | REST: lịch sử, `fetchSlotJackpotHistory`, `jackpot/all` | `Platform.Api.Tests` trên DB thật: phân trang, `items` luôn là mảng, `description` là chuỗi, chỉ thấy lượt của mình (lịch sử cược), `totalBet` 0 ở lượt miễn phí | — |
| **B7** | Đối soát, V221 nén, `HistoryRounds`, `GameHistory`, `game-status` | Đối soát sạch sau một buổi chơi thật cục bộ; sửa tay một dòng trên DB nháp thì báo đúng lỗi; nén xong số dư và đối soát không đổi; chữ lịch sử đúng | (làm lệch ký quỹ trên DB nháp ⇒ đối soát kêu: phép kiểm, không tính vào 12) · đã chạy thêm M13 nhánh lượt quay của `round_positions` công thức cũ · M14 bỏ ký quỹ 62 của tham chiếu 19 (đều đỏ) |
| **B8** | Admin: V222, `SlotAdmin`, endpoint, `MiniSlot.tsx` (trên bản 2, V174) | `SlotAdminTests`, `AdminDefinerTests` (hàm không thuộc superuser); lệnh ép áp đúng một lượt; auto thua đo được bằng mô phỏng; gọi endpoint thật; `tsc --noEmit`, `vite build`; xem trang bằng Chrome | — |
| **B9** | Soát đối kháng 1 vòng trên đường tiền (vòng 2 chỉ khi có lỗi cao về tiền); `python -B tools/test_service_tags.py`; build cả solution; test vùng làn; **hướng dẫn thử ngắn cho chủ dự án** (chơi như người thật); memory `lane-bigslot.md` | Biên bản soát trong `NHAT-KY`; test xanh; push `origin game/bigslot`; báo chủ dự án để lead gộp | — |

**Ngoài làn (lead):** gộp `main`, deploy, chạy client thật (đường 25 dòng, thứ tự ô chi tiết lịch sử, vòng thưởng, X2, màn nổ hũ), mở công tắc 204 —
**đã gộp + deploy `31986e6` và mở công tắc 204 (2026-11-06)**.

**Rủi ro đã thấy:**

- `worktree add -b` đặt nhánh theo dõi `origin/main`: đã bỏ upstream; luôn đẩy bằng `git push origin game/bigslot`.
- Trang admin Mini Slot bản 2 (V174) đã vào `main` và đã gộp vào nhánh: B8 dựng trên nó (Q13).
- `SlotSpinStore` là mã tiền đang chạy production của Mini Slot: mọi đổi phải giữ khung, nội dung băm và bút toán Mini Slot y nguyên (hồi quy ở B3, B5).
- Năm hàm nén: V221 viết trên V201; làn khác của đợt 6 cũng có thể thay chúng ⇒ lead dựng lại chuỗi theo dấu EF.

## 12. Ba bản sau

Mỗi bản một phase: đọc nốt client (hợp đồng §11–§13), câu hỏi luật riêng, rồi B1 (luật + RTP), B2 (migration V223–V229: hũ, công tắc đóng), B3/B5 (phần riêng
của bản), B6, B8 (thêm bản vào trang admin), B9. Lõi họ (miễn phí, vòng thưởng, X2) đã có từ Thần Tài.

| Bản | Phần mới cần làm | Câu hỏi sẽ hỏi |
|---|---|---|
| Thủy Cung | ký hiệu mã 2 đổi hình theo mức; vòng thưởng "Kho báu" hai màn; không X2; xếp hạng `fetchTopSlotMachine` | "BONUS ×1 / ×5 / ×8000" là gì; hình 20 dòng (không có ảnh, phải đọc prefab bảng chọn dòng hay đề xuất) |
| Avenger | hai Wild phủ cột (cột 2, cột 4), Jackpot chỉ cột 1-3-5; vòng thưởng `rate × mức × b2` | mẫu nổ hũ; Bonus "nhiều hơn 3 con" là ≥ 3 hay ≥ 4 |
| Hải Tặc | Wild phủ cột 2-3-4; chuỗi miễn phí dùng bộ ký hiệu riêng và Wild dính (lưu ô Wild trong dòng quyền miễn phí); "5 Free ⇒ tổng ×2"; X2 trần 3; mức 1K / 10K / 100K | mã ký hiệu của bộ miễn phí; ×2 trả từng lượt hay cuối chuỗi — đã đọc, câu hỏi HT1–HT18 ở §18 |

## 13. Tệp dùng chung (chỉ thêm dòng của làn)

`CLAUDE.md` (thuật ngữ), `LedgerPrimitives` (62, 19), `LedgerCompactor`, `LedgerReconciler*`, `ReconciliationReport`, `GameSwitches`, `HistoryRounds`,
`GameHistory`, `LiveMigrationTests`, `GameSwitchTests`, `GameStatusCoverageTests`, `CardTableSchemaTests`, `LedgerCompactionTests`, `CompactionWorld`,
`Platform.Admin/web/src` (`Games.tsx`, `App.tsx`, `AutoLose.tsx`, `api.ts`), `docs/README.md`, `docs/NHAT-KY.md`. Không dự kiến đụng `Dockerfile`,
`Platform.slnx`, csproj, `compose.yml`, `Caddyfile` (không dự án mới, không cổng mới).

## 14. Ngoài phạm vi

Ba bản sau (phase riêng, §12), bot quay hũ (Q14), top ảo, bot chat, gộp `main`, deploy, mở công tắc, phát hành client.

## 15. Thử như người chơi (cho chủ dự án)

Lead đã gộp, deploy (`31986e6`) và mở công tắc 204 ngày 2026-11-06: thử được ngay. (Trang "Công tắc game" không mở được slot: nó chỉ mở game có
người lái hay phiên — `GameAdmin.cs`, lý do `no_driver`; slot mở bằng lệnh worker `game-switch <gid> open`.) Dùng tài khoản thử của chủ dự án; cần gạt chỉ chạy khi đăng ký công khai đóng.
Lệnh ép đặt ở trang admin **Mini Slot → Thần Tài → Lệnh cho lượt kế tiếp** (gõ tên đăng nhập, "Đặt ký hiệu", bấm nút nhanh, "Đặt lệnh"); mỗi lệnh áp đúng
một lượt kế của tài khoản đó.

| # | Làm gì | Phải thấy |
|---|---|---|
| 1 | Vào Thần Tài từ sảnh, mức 100, 25 dòng, quay vài lượt | 25 đường đúng hình; ba hũ 500K / 5 tr / 50 tr nhích 1% mỗi lượt; số dư trừ đúng 2.500 một lượt |
| 2 | Ép "5 A hàng giữa", quay | Thắng 15.000 ở dòng 1; "Lịch Sử Cược" ghi đúng mức, 25 dòng, tổng cược 2.500, tiền thắng |
| 3 | Bấm X2, lật một lá; thắng thì "Dừng" | Thắng: tiền giữ 29.700; "Dừng" ⇒ số dư cộng đúng 29.700. Thua ⇒ mất 15.000, màn X2 đóng |
| 4 | Thắng lại, mở X2, đóng màn bằng nút X | Tiền chưa về ngay (tật client §14 hợp đồng); quay lượt kế hoặc chờ 2 phút ⇒ về ví đủ |
| 5 | Ép "3 Scatter" ở 10 dòng, rồi quay tiếp ba lượt | Được 3 lượt miễn phí; ba lượt sau không trừ tiền, chơi đúng 10 dòng; lịch sử ghi tổng cược 0 |
| 6 | Ép "3 Mèo" | Mở vòng thưởng mèo, nhặt tới đèn vỡ; tiền = tổng vật × tổng cược × hệ số, số dư tăng đúng |
| 7 | Ép "Nổ hũ" (chế độ "Nổ hũ") | Màn NỔ HŨ, nhận đúng số hũ đang hiện, hũ về mầm; trong game "Lịch sử hũ" có dòng "Nổ Hũ" |
| 8 | Quay ở mức thử (nút quay thử) | Không trừ tiền, không có trong lịch sử |
| 9 | Admin đặt "X2 thua %" = 100, gấp đôi một lần, rồi đặt lại 0 | Lần lật thua; bảng X2 của trang đếm 1 lần lật bị ép thua |
| 10 | Hồ sơ → Lịch sử chơi | Dòng "Thần Tài", `#TT…`; lượt miễn phí ghi "Quay miễn phí"; phiên X2 một dòng `#TT… X2 - Gấp đôi …` |
| 11 | Trang admin Mini Slot, ô Thần Tài | Lãi lỗ hôm nay khớp ví; "Đang chơi" thấy mình, lượt gần đây ghi Miễn phí / vòng thưởng / X2; ô X2 hiện số |
| 12 | Admin → Đối soát, chạy một lần | Sạch |

Sai ở đâu thì gửi lại số hàng, tên tài khoản, giờ (giờ Việt Nam) và ảnh màn hình. Tật client đã biết (không phải lỗi server): hợp đồng §14.

## 16. Thủy Cung (205) — câu hỏi luật, **chủ dự án duyệt theo đề xuất 2026-11-06**

Client đã đọc đủ (`HOP-DONG-SLOT-LON.md` §11, 2026-11-06): 5×3, **20 dòng có hình trong client**, mã 0–6, **không Wild, không X2**, vòng thưởng "Kho báu"
hai màn, xếp hạng `fetchTopSlotMachine`. Những điều client không quyết, kèm đề xuất — **cột "Đề xuất" là quyết định** (duyệt 2026-11-06):

| # | Câu hỏi | Đề xuất | Vì sao / đánh đổi |
|---|---|---|---|
| **TC1** | Đọc dòng thế nào? | Như Thần Tài (Q6): **20 dòng theo ảnh** (§11.4 hợp đồng), liên tiếp từ cuộn 1 sang phải, mỗi dòng trả **một** giải cao nhất, cộng mọi dòng đã chọn. Không Wild | Cùng họ; ảnh không in chiều đọc |
| **TC2** | Bonus, Free đếm ở đâu? | **Trên dòng**, như mọi ký hiệu (3/4/5 liên tiếp từ cuộn 1 trên một dòng đã chọn) | "×8000" chỉ hợp lý tính theo mức dòng: 5 Bonus ở mức 10.000 = 80 tr (cỡ mầm hũ); tính theo tổng cược là 1,6 tỷ. Ảnh xếp chúng cùng bảng ký hiệu dòng, không ghi "bất kỳ ô". Cách khác: tính như Scatter của Thần Tài (bất kỳ ô) — client không phân biệt |
| **TC3** | Bonus trả gì? | 3/4/5 Bonus trên một dòng trả **×1 / ×5 / ×8000 mức dòng** như ký hiệu thường, **và** mở vòng thưởng "Kho báu" — **một vòng mỗi lượt**, dòng Bonus dài nhất quyết cỡ vòng | Ảnh in số trả cho Bonus như ký hiệu thường; client mở vòng theo `hMG` |
| **TC4** | Free trả gì? | 3/4/5 Free trên một dòng ⇒ **1 / 5 / 15 lượt miễn phí** ("×" của ảnh là số lượt); nhiều dòng Free cùng lượt ⇒ lấy dòng cao nhất, không cộng. Lượt miễn phí như Thần Tài (Q7, Q8): giữ mức và dòng của lượt trúng, trúng thêm thì cộng, không hết hạn, nhà cái cược thay, vẫn có vòng thưởng và nổ hũ | Cộng mọi dòng thì một hàng 5 Free ăn nhiều dòng một lúc. Tật client §14.5: trúng thêm đúng 1 lượt trong chuỗi thì client đếm hụt một lượt (chỉ hiển thị; lượt kế vẫn miễn phí). Không vá trừ khi chủ muốn |
| **TC5** | Nội dung "Kho báu"? | Server rút trọn khi quay (như Q9): danh sách vật theo thứ tự mở — **ngọc** (`id 0`, giá 1–10 × mức dòng), **la bàn** (`id −1`, giá 0, hệ số +1, tối đa 3), **hũ** (`id 1..6`, mỗi id một giá cố định lớn hơn ngọc, tối đa 1 mỗi vòng); số vật theo cỡ vòng (3 / 4 / 5 Bonus), ≤ 16 để bấm hết. Tiền `m = mức dòng × (1 + số la bàn) × Σ b2`, trả trong giao dịch của lượt quay; `rate` gửi hệ số cuối (client không dùng). Bảng giá, số vật, tỉ lệ la bàn/hũ chốt ở C1 để đạt TC8 | Đúng công thức client tự cộng (§11.7 hợp đồng) nên hai số trên màn khớp; không có lệnh nào trong vòng |
| **TC6** | Hũ? | Khuôn Thần Tài (Q3): mầm **5.000 × mức** (500K / 5 tr / 50 tr), góp **1%** tổng cược, 5 Jackpot trên một dòng nổ, tối đa một lần mỗi lượt; dòng 5 Jackpot thứ hai trả như 4 Jackpot (×30) | Ảnh Thủy Cung không in mầm; giữ cùng họ |
| **TC7** | Chơi thử 1307? | Như Q12: lượt ảo, không tiền, không dòng DB, không lượt miễn phí; vòng thưởng vẫn hiện; nổ hũ hiện mầm | Client có nút chơi thử và chờ trả lời mãi |
| **TC8** | RTP? | Như Q2: **~93,5% tính cả hũ**; phần chia dòng / vòng thưởng / lượt miễn phí / hũ báo lại bằng số tính chính xác + mô phỏng ở bước luật | Cùng họ |
| **TC9** | Xếp hạng (`fetchTopSlotMachine`)? | Như Mini Slot: lượt thắng lớn nhất của game, mọi người, tiền = cả lượt (dòng + vòng thưởng + hũ); "Loại": "Nổ Hũ" / "Kho Báu" / "Thắng". Chỉ mục mới theo `won + bonus_won + jackpot_won` (chỉ mục của Mini Slot giữ nguyên) | Nút xếp hạng và nút "lịch sử hũ" của Thủy Cung cùng mở bảng này |
| **TC10** | Trang admin? | Thêm 205 vào trang Mini Slot như Thần Tài: lưới ép 5×3 bằng **ảnh ký hiệu thật** (Thủy Cung có ảnh rời `slot_sprites/symbols/thuycung_symbol_<mức>_<mã>.png`, chép nguyên byte), nút nhanh nổ hũ / 3 Bonus / 3 Free / không trúng, auto thua; **không** ô X2, **không** bot | Q13 |

**Phần mã mới**: luật đọc dòng không Wild và ký hiệu "đếm trên dòng nhưng trả lượt miễn phí" ở tầng họ; vòng thưởng kiểu "Kho báu" bên cạnh
kiểu nhặt vật của Thần Tài (cùng cột `bonus_multiplier`, `bonus_items`); `ThuyCung/ThuyCungMachine` + khung dây (như Thần Tài, không `lsp`/`lss`/`taxes`);
V223 (dấu `20261106080000`: lead đổi lúc gộp vì `…043000` đứng trước `20261106070000_KenoJackpot` đã áp): ba hũ 205, công tắc **đóng**, chỉ mục xếp hạng; trang admin. Lõi tiền (lượt miễn phí, vòng thưởng trong giao dịch quay,
đối soát, nén) đã có từ Thần Tài, không đổi. Plan C1–C9 theo khuôn B1–B9.

### 16.1 Cách làm "Kho báu" để dựng lại được từ dòng lượt quay

Client tra giá theo `id` và chỉ có **một** `id 0` (ngọc) ⇒ mọi ngọc của một vòng cùng giá. Để khung `MG` dựng lại đúng từ hai cột đã có
(`bonus_multiplier` = hệ số cuối 1 + số la bàn, `bonus_items` = các `id` theo thứ tự mở) mà không thêm cột: **số vật quyết cỡ vòng** — mỗi cỡ (3 / 4 / 5
Bonus) một dải số vật không chồng nhau — và **giá ngọc theo cỡ** (trong 1–10 × mức dòng); hũ `id 1..6` giá cố định. Bảng `stg` của một vòng vì vậy suy ra
từ chính vòng đó.

### 16.2 Plan Thủy Cung (khuôn B1–B9; V223, dấu EF `20261106080000` (lúc gộp; bản làn `…043000`); không có C4 — B4 là X2, Thủy Cung không có X2)

| Bước | Việc | Verify | Đột biến (chỉ mã tiền mới) |
|---|---|---|---|
| **C1** | Tầng họ: `LinePays` cho phép không Wild; `ISlotBonus` (vòng thưởng của một bản) — `PickBonus` của Thần Tài và `TreasureBonus` mới đều là nó. `ThuyCung/ThuyCungMachine`: 20 dòng, bảng trả, Bonus/Free trên dòng, trọng số | Bảng trả từng ký hiệu; 20 dòng khớp §11.4 hợp đồng; Free 1/5/15 lấy dòng cao nhất; Bonus mở một vòng theo dòng dài nhất; công thức `m`; RTP tính + mô phỏng ~93,5%; **mọi bài Thần Tài và Mini Slot cũ không đổi** | công thức `m` bỏ hệ số · Free cộng mọi dòng |
| **C2** | V223: ba hũ 205 (mầm 5.000 ×, góp 1%), công tắc 205 **đóng**, chỉ mục xếp hạng theo `won + bonus_won + jackpot_won` | `LiveMigrationTests`, `GameSwitchTests` (205 đóng), `SELECT` ba hũ | — |
| **C3** | `SlotSpinStore` qua `ISlotBonus` (không đổi đường tiền) | `BigSlotSpinStoreTests` thêm 205: lượt có "Kho báu" từng xu, lượt miễn phí từ dòng Free, nổ hũ; Thần Tài và Mini Slot xanh nguyên | vòng thưởng 205 không vào ví |
| **C5** | `ThuyCungWire`: 1300 (`ls` 20, `Js` có `gid`, `fss`, không `lss`/`taxes`), 1302/1307 (`wls`, `MG` có `stg` theo vòng, không `lsp`), 1304 | Socket thật, **MessagePack và JSON**: đăng ký, lượt có "Kho báu" (`m` = công thức client), lượt miễn phí, nổ hũ, chơi thử, lỗi | — |
| **C6** | REST: xếp hạng 205 (cả lượt, "Nổ Hũ" / "Kho Báu" / "Thắng"), lịch sử cược, lịch sử hồ sơ "Thủy Cung" mã `TC` | Bài API: xếp hạng, lịch sử, hồ sơ | — |
| **C7** | Đối soát, nén: dùng lại lõi họ | Một buổi chơi 205 đối soát sạch | — |
| **C8** | Admin: 205 vào trang Mini Slot với ảnh ký hiệu thật, nút nhanh, auto thua; `AutoLose.tsx`, `Games.tsx` | `tsc --noEmit`, `vite build`; bài admin đọc 205 | — |
| **C9** | Soát đối kháng 1 vòng trên mã tiền mới; hướng dẫn thử (§16.3); memory | Biên bản trong `NHAT-KY` | — |

### 16.3 Thử Thủy Cung như người chơi (cho chủ dự án)

Thử được **sau khi** lead gộp, deploy và mở công tắc 205 (lệnh worker `game-switch 205 open`; trang "Công tắc game" không mở được slot, §15); lead đã
mở ngày 2026-11-06. Dùng tài khoản thử của chủ dự án; cần gạt
chỉ chạy khi đăng ký công khai đóng. Lệnh ép đặt ở trang admin **Mini Slot → Thủy Cung → Lệnh cho lượt kế tiếp** (gõ tên đăng nhập, "Đặt ký hiệu",
bấm nút nhanh, "Đặt lệnh"; hoặc chế độ "Nổ hũ"); mỗi lệnh áp đúng một lượt kế của tài khoản đó. "Kho báu": 3 chai mở 3–5 vật (ngọc 5 × mức dòng), 4 chai
6–9 vật (ngọc 8), 5 chai 10–14 vật (ngọc 10); la bàn +1 hệ số (tối đa 3); một hũ 60–400 × mức dòng.

| # | Làm gì | Phải thấy |
|---|---|---|
| 1 | Vào Thủy Cung từ sảnh, mức 100, đủ 20 dòng, quay vài lượt | 20 đường đúng hình nút chọn dòng; ba hũ 500K / 5 tr / 50 tr, hũ 100 nhích 20 mỗi lượt (1% của 2.000); số dư trừ đúng 2.000 một lượt |
| 2 | Ép "4 linh vật hàng giữa (×20)", quay mức 100, 20 dòng | Thắng 2.000 ở dòng 1; "Lịch Sử Cược" ghi mức 100, 20 dòng, tổng cược 2.000, tiền 2.000, vẽ đúng dòng |
| 3 | Ép "3 Bonus hàng giữa", quay, bấm mở **hết** các vật | Dòng 1 thắng 100 rồi mở "Kho báu"; mỗi lần bấm mở vật kế; bảng tổng = Σ giá × 100 × (1 + số la bàn); số dư tăng đúng 100 + bảng tổng. Lần khác để hết 15 s không bấm: số dư vẫn tăng đủ và `mX` đúng; từ khi lead phát hành vá client §16.4 bảng tổng cũng bằng đúng số đó (trước vá: bảng chỉ nhân la bàn đã mở, có thể hiện ít hơn — tật client §14 mục 10) |
| 4 | Ép "4 Free hàng giữa", quay ở 10 dòng, rồi quay tiếp (chọn 20 dòng) | Được 5 lượt miễn phí; các lượt sau không trừ tiền và chơi đúng 10 dòng của lượt trúng; lịch sử ghi tổng cược 0. Trúng thêm đúng 1 lượt giữa chuỗi thì client đếm hụt một (tật client §14.5 hợp đồng, chỉ hiển thị) |
| 5 | Ép "Nổ hũ" (chế độ "Nổ hũ"), quay | Màn NỔ HŨ đếm tới `mX` = cả lượt; nhận đúng số hũ đang hiện; hũ về mầm |
| 6 | Bấm quay thử | Không trừ tiền, không có trong lịch sử; "Kho báu" / nổ hũ của lượt thử chỉ để xem |
| 7 | Mở bảng xếp hạng (nút Vinh danh ở thanh trên, hoặc "lịch sử hũ" trong cài đặt) | Lượt lớn nhất theo cả lượt (dòng + Kho báu + hũ); "Loại": "Nổ Hũ", "Kho Báu" hoặc "Thắng" |
| 8 | Hồ sơ → Lịch sử chơi | Dòng "Thủy Cung", mã `#TC…`; lượt miễn phí "Quay miễn phí"; lượt có Kho báu "…, vòng thưởng"; trúng sò "…, +5 lượt miễn phí" |
| 9 | Trang admin Mini Slot, ô Thủy Cung | Ảnh ký hiệu thật của game; không có ô X2, không có bot; khung "Lượt miễn phí · Kho báu" đếm đúng; lãi lỗ hôm nay khớp ví |
| 10 | Admin → Auto thua: đặt Thủy Cung 100%, quay vài lượt, đặt lại 0 | Các lượt đó không trúng gì: không dòng, không Kho báu, không lượt miễn phí, không nổ |
| 11 | Admin → Đối soát, chạy một lần | Sạch |

Sai ở đâu thì gửi lại số hàng, tên tài khoản, giờ (giờ Việt Nam) và ảnh màn hình. Tật client đã biết của Thủy Cung (không phải lỗi server, chỉ hiển thị): hợp đồng §14 mục 5–10 — vd. vào game khi còn lượt miễn phí treo thì lượt quay đầu hiện như vừa trúng; lượt trúng lượt miễn phí không hiện tiền thắng của chính nó.

### 16.4 Bảng tổng "Kho báu" của client (soát C9) — **chủ dự án duyệt A 2026-11-06**, vá client **#26** ở nhánh `bigslot/client` `169d7580`, chờ lead phát hành

Bảng tổng "Kho báu" của client nhân với các la bàn **đã mở**, nên hết giờ mà còn la bàn chưa mở thì bảng hiện ít hơn số tiền thật (hợp đồng §14 mục 10;
ví và `mX` vẫn đúng). Hai cách, người chơi đều thấy khác nên chờ chủ chọn:

| Cách | Làm gì | Được / mất |
|---|---|---|
| **A** (đề xuất) | Vá client (nhánh `bigslot/client`): `showTotalWinAfter` nhân `multiRateLast` (= `MG.rate`, hệ số cuối server gửi sẵn) thay vì `multiRate` | Bảng luôn bằng tiền nhận; một dòng client, kiểm bằng client thật; lead phát hành |
| B | Server xếp la bàn lên đầu `items` | Không đụng client; người bấm đủ số la bàn thì khớp, không bấm (tự quay) vẫn lệch; mất bất ngờ "la bàn ở giữa" |
| C | Giữ nguyên | Không làm gì; chủ biết bảng có thể hiện thiếu |

Đã làm A (`docs/VA-CLIENT.md`, mục Thủy Cung): `showTotalWinAfter` nhân `multiRateLast || multiRate` — `multiRateLast` là `MG.rate` client đã đọc ở
`MIBBonusView.ts:131` mà chưa dùng; khung nào thiếu `rate` thì giữ cách cũ. Server không đổi: `MG.rate` đã luôn là 1 + số la bàn.

## 17. Avenger (218) — câu hỏi luật, **chủ dự án duyệt theo đề xuất 2026-11-06**

Client đã đọc đủ (`HOP-DONG-SLOT-LON.md` §13, 2026-11-06): 5×3, hàng 0 dưới; **20 dòng cố định** (không có chọn dòng; **dòng 1 là hàng trên**); mã 0–14;
**hai Wild phủ cột** (Captain Marvel chỉ cuộn 2, Iron Man chỉ cuộn 4); Jackpot chỉ cuộn 1, 3, 5, nổ theo mẫu **J · W · J · W · J** trên một dòng; Free và
Bonus đếm "trên màn hình"; vòng thưởng **6 viên đá**, client in từng viên `rate × mức dòng × b2` và in thẳng `MG.m` ở bảng tổng; **không X2**; **không
xếp hạng**. Những điều client không quyết, kèm đề xuất — nhất quán với Q1–Q15 và TC1–TC10, trừ chỗ ảnh luật Avenger buộc khác (ghi rõ). **Cột "Đề xuất"
là quyết định** (duyệt 2026-11-06):

| # | Câu hỏi | Đề xuất | Vì sao / đánh đổi |
|---|---|---|---|
| **AV1** | Đọc dòng thế nào? | Như Q6/TC1: **20 dòng theo ảnh** (hợp đồng §13.4), **liên tiếp từ cuộn 1 sang phải**, mỗi dòng trả **một** giải cao nhất, cộng mọi dòng. Hai Wild (mã 0, 1) đọc như nhau. Wild không bao giờ ở cuộn 1 nên không tự trả (ảnh cũng không in giá Wild). Spider-Man trả từ 2: cuộn 1 Spider-Man, cuộn 2 Spider-Man hoặc Wild | Cùng họ; ảnh không in chiều đọc; bảng "2× / 3× / 4× / 5×" chỉ có nghĩa khi đếm liên tiếp từ cuộn 1 |
| **AV2** | Wild phủ cả cuộn: server tính và gửi `sbs` thế nào? | Wild 0 chỉ có ở bảng của cuộn 2, Wild 1 chỉ ở cuộn 4. Rút xong, cuộn 2 (hay 4) có Wild ở **bất kỳ** ô nào thì **cả ba ô của cuộn thành mã Wild đó**; server ghi như vậy vào `sbs` và `symbols` của lịch sử, **rồi** mới đọc dòng và đếm Free / Bonus. Lưới admin ép cũng được phủ như vậy; `Accepts` từ chối lưới có cột Wild chưa phủ. Wild không dính qua lượt | Thứ server gửi = thứ được tính. Ở siêu tốc client không vẽ lớp phủ (`AV:327`): gửi cả cột thì người chơi vẫn thấy ba ô Wild; chi tiết lịch sử cũng thấy cả cột (`AV/DiabloBetHistoryDetail.ts:59-67`). Free/Bonus nằm dưới lớp phủ thì người chơi không thấy ⇒ không tính là đúng mắt. Cách khác: gửi lưới thô, tính cột như Wild — chế độ thường vẫn đẹp, nhưng siêu tốc và lịch sử hiện 1 ô Wild + 2 ô khác, và phải quyết riêng Free/Bonus dưới Wild. "Dính" là luật Hải Tặc, ảnh Avenger không nói |
| **AV3** | Wild thay gì? | Thay mọi ký hiệu trả tiền (3–12) **và Jackpot (2)** trên dòng; **không** thay Free; Free và Bonus đếm ở mọi ô **chỉ bằng chính chúng** (Wild không được đếm là Free / Bonus) | Ảnh `bt_1`: "thay thế tất cả các biểu tượng khác trừ FREE". Thay Jackpot là **bắt buộc** vì mẫu nổ cần Wild ở cuộn 2, 4 — khác Q5 của Thần Tài, do ảnh Avenger buộc. Free/Bonus không đọc theo dòng nên "thay" không áp; đếm Wild là Bonus thì mỗi cột Wild gần như mở vòng thưởng |
| **AV4** | Nổ hũ đúng mẫu nào; nhiều dòng cùng thành mẫu thì sao? | Một dòng **nổ** khi ô cuộn 1, 3, 5 là Jackpot và cuộn 2, 4 là Wild (J · W0 · J · W1 · J) — chính là "5 Jackpot, Wild thay" vì mỗi ký hiệu chỉ ở cuộn của nó. **Một lần nổ mỗi lượt** (Q3): dòng nổ là `lid` nhỏ nhất thành mẫu, `iJ: 1`, `crd` = tiền hũ; các dòng khác thành mẫu **không trả gì** (Jackpot không có giá dòng) và không vào `wls`. Dòng có Jackpot mà thiếu mẫu (vd. J · W · J · W · Hulk) không trả. Người trúng nhận cả hũ, hũ về mầm cùng giao dịch | Ảnh `bt_1`; Q3 "một lượt nổ tối đa một lần". Vì cuộn 2, 4 phủ cả cột, mẫu chỉ phụ thuộc hàng của ba Jackpot: các dòng chung bộ hàng cuộn 1/3/5 nổ cùng lúc — hàng trên `lid` 0, 7, 15; hàng giữa 1, 5, 6; hàng dưới 2, 8, 16 (hợp đồng §13.4). Trả hũ nhiều lần một lượt thì hũ âm; Q3 đã chọn một lần. Đánh đổi: chỉ một đường sáng dù hai, ba đường "đủ mẫu"; muốn sáng hết thì liệt kê các dòng kia với `crd: 0` — "Số Line Trúng" của lịch sử sẽ đếm cả chúng |
| **AV5** | Hũ: mầm, phần góp? | Khuôn Q3/TC6: tiền thật trong sổ, một hũ mỗi (218, mức); mầm **5.000 × mức** = 500K / 5 tr / 50 tr; góp **1% tổng cược** (20 dòng ⇒ 20 / 200 / 2.000 mỗi lượt); lượt miễn phí cũng góp (Q8) | Ảnh Avenger không in mầm (`bt_1` không có số); Thần Tài, Hải Tặc in đúng 5.000 × mức. Nhãn ba phòng ở sảnh game cần ba dòng `Js` `aid` 1 (`AV:647-663`) |
| **AV6** | Bonus mở khi nào: "nhiều hơn 3 con" là ≥ 3 hay ≥ 4? | **≥ 4 Bonus ở bất kỳ ô** (đếm sau khi phủ Wild) — đọc đúng chữ; một vòng mỗi lượt; Bonus không trả tiền dòng | Cùng bộ ảnh, trang Free viết "**từ 3 con trở lên**" (`bt_4`) còn trang Bonus viết "**nhiều hơn 3 con**" (`bt_3`): khác chữ. Đọc đúng chữ thì người chơi không bao giờ thấy luật trái màn hình (3 Bonus không mở là đúng chữ; 3 Bonus mà mở là trái chữ). Cách khác: **≥ 3** (coi chữ viết lỏng; cùng mức Thần Tài "3 icon bonus trở lên") — vòng hay gặp hơn. Chọn cách nào cũng đạt AV11 bằng trọng số Bonus; đổi là một hằng số |
| **AV7** | Nội dung vòng thưởng 6 viên đá, tiền tính thế nào? | Server rút trọn khi quay (Q9), trả trong giao dịch lượt quay, có cả trong lượt miễn phí. **Không có vật kết thúc** (không "đèn vỡ"). Mã vật = giá vật: `stg` cố định `{id: g, b2: g}`, g ∈ {1, 2, 3, 5, 8} (bội nguyên mức dòng). `rate` theo số Bonus: 4 ⇒ ×1, ≥ 5 ⇒ ×2 (nếu AV6 chọn ≥ 3: 3 ⇒ ×1, 4 ⇒ ×2, ≥ 5 ⇒ ×3, giá chỉ tới 5). Số vật K = 3–6, ít thì hay gặp hơn. **`m = rate × mức dòng × Σ b2`**. **Trần** `rate × Σ b2 ≤ 100` (= 5 × tổng cược 20 dòng): bảng trên tối đa 2 × 6 × 8 = 96 (hay 3 × 6 × 5 = 90), test giữ trần. Trọng số chốt ở bước luật để đạt AV11. `MG` dựng lại được từ `bonus_multiplier` + `bonus_items` | Đúng công thức client in trên từng viên (`AV/DiabloBonusView.ts:128`) và số in thẳng ở bảng tổng (`:105, 108`) ⇒ hai số khớp; ≤ 6 vật để bấm hết (6 viên, mỗi viên một lần); ≥ 3 vật (DB đòi ≥ 2, `V220_bigslot.sql:48`); một vật giá 0 sẽ hiện "+0" nên không có đèn. "Có thể lên gấp 5 lần tổng tiền cược" (`bt_3`) đọc là trần của `m`. Cách khác: luôn mở đủ 6 viên (K = 6), chỉ giá đổi — người chơi không bị dừng đột ngột sau viên thứ K nhưng ít biến thiên; muốn chạm đúng 5 lần thì thêm giá 10 và K ≤ 5 (2 × 5 × 10 = 100) |
| **AV8** | Lượt miễn phí? | Free (14) ở **bất kỳ ô** (sau khi phủ Wild): 3 / 4 / ≥ 5 ⇒ **+5 / +10 / +20** lượt. Như Q7, Q8: giữ mức cược (và 20 dòng) của lượt trúng; lượt kế ở mức đó tự là miễn phí tới hết; trúng thêm thì cộng; không hết hạn; nhà cái cược thay (vẫn góp 1% hũ); lượt miễn phí vẫn có vòng thưởng, nổ hũ, trúng thêm. Một lượt vừa đủ Free vừa đủ Bonus: được cả hai | Ảnh `bt_4`: "trên màn hình", "Tăng 5 / 10 / 20 lượt", "tính dựa trên mức cược gần nhất trước đó"; "cộng dồn" = từng lượt vào ví (client không có bảng tổng như Thủy Cung). Mỗi ô rút độc lập nên có thể ≥ 6 Free ⇒ 20 như ×5 (Thần Tài: ≥ 5 ⇒ 18). Client đếm đúng khi trúng thêm (w − 1 ≥ 4, hợp đồng §13.6) |
| **AV9** | Server nhận lượt có bao nhiêu dòng? | Chỉ nhận `ls` **đúng 20 `lid` 0..19, mỗi số một lần** (thứ tự tùy); khác thì trả `mgs`. `fss.ls` vì thế luôn là 20 dòng | Client không có chọn dòng (không có mã; ảnh chọn dòng không được cảnh dùng; nhãn "20" tĩnh, `SC:27660`): `lineArr` là nguyên `ls` của 1300 (`AV:665-668`). RTP, trần vòng thưởng ("5 lần tổng cược"), thắng lớn đều tính trên 20 dòng; `setLines2(fss.ls)` giữ dòng của lượt miễn phí tới lần 1300 sau (`AV:674-676, 718`) — lưu ít dòng sẽ kẹt client ở ít dòng. Cách khác: nhận mọi tập con hợp lệ như Thần Tài / Thủy Cung (cùng đường mã), nhưng chỉ client bị sửa mới gửi tập con |
| **AV10** | Chơi thử 1307? | Như Q12/TC7: lượt **ảo**, rút và tính như thật ở mức 10.000, không tiền, không dòng DB, không lượt miễn phí (`fss` 0), vòng thưởng vẫn hiện, nổ hũ hiện bằng mầm | Client có nút chơi thử và chờ trả lời mãi (`AV:537`; hợp đồng §13.1) |
| **AV11** | RTP? | Như Q2/TC8: **~93,5% tính cả hũ**. Bảng trọng số **theo cuộn**: Wild 0 chỉ cuộn 2, Wild 1 chỉ cuộn 4, Jackpot chỉ 1, 3, 5; Free, Bonus và mười ký hiệu trả tiền ở cả năm cuộn. **Tính chính xác ngay ở bước luật** rồi mô phỏng ≥ 20 tr lượt (kèm chuỗi miễn phí) báo ± 1σ và tần suất nổ hũ, miễn phí, vòng thưởng | Cùng họ. Tính chính xác làm được dù Wild phủ cột: kỳ vọng mỗi dòng tuyến tính theo trạng thái "cuộn 2 / 4 có Wild hay không"; số Free / Bonus sau phủ bằng quy hoạch động trên cửa sổ 3 ô từng cuộn; nổ hũ theo vị trí Jackpot cuộn 1/3/5 (8 trạng thái mỗi cuộn) × hai cột Wild, chỉ 9 bộ hàng (hợp đồng §13.4); chuỗi miễn phí ×1/(1 − μ). Bài học Thủy Cung: mô phỏng đã che lệch 0,4 điểm. Wild phủ cột làm nhiều dòng thắng một lúc ⇒ trọng số Wild phải thấp |
| **AV12** | X2? | **Không có X2**: client không có màn X2, không đọc `lsp` / `lss` / `taxes`, không gửi 1306 / 1309 (hợp đồng §13.1). Khung 1300 / 1302 không có các ô đó (`BigSlotFrames` với `gambles: false`, `gamble: null`); 1306 / 1309 tới gid 218 thì không trả lời, như bản không X2 khác | Client buộc; ghi để đủ danh mục, không cần chọn |
| **AV13** | Lịch sử, xếp hạng, chữ? | "Lịch Sử Hũ" (`fetchSlotJackpotHistory`): các lượt nổ của 218, mọi người, mới nhất trước, `money` = tiền hũ, `description` **"Nổ Hũ"** (Q15). "Lịch Sử Cược": như họ — `money` = `mX`, `totalBet` = tiền thật rời ví (0 ở lượt miễn phí), `numLines` 20, `symbols` = `sbs` đã phủ, `payoutLines` = các `lid` của `wls`; luôn gửi `items: []` khi rỗng. Lịch sử hồ sơ: **"Avenger"**, mã `#AV<id>`, lượt miễn phí "Quay miễn phí", "…, vòng thưởng", "+n lượt miễn phí" như Thần Tài. **Không có xếp hạng** ⇒ không thêm chỉ mục xếp hạng | Client không quyết chữ (`AV/DiabloJackpotHistoryItemView.ts:41` chỉ `toString()`); Avenger không gọi `fetchTopSlotMachine` (khác TC9). `items` null thì popup không mở (`AV/DiabloBetHistoryView.ts:93-94`, `AV/DiabloJackpotHistoryView.ts:79-80`) |
| **AV14** | Trang admin? | Thêm 218 vào trang Mini Slot như Thần Tài / Thủy Cung (Q13/TC10): lưới ép 5×3 bằng **ảnh thật** `slot_avenger/data/res/avenger_sprites/avenger_symbols/avenger_symbol_1_<mã>.png` (chép nguyên byte, ghi nguồn + sha256); mỗi cột chỉ cho chọn mã cột đó giữ được (Wild 0 cột 2, Wild 1 cột 4, Jackpot cột 1/3/5); đặt Wild vào một ô cột 2 / 4 thì cả cột thành Wild (như AV2); nút nhanh **nổ hũ** (J · W · J · W · J trên một dòng), **Bonus đủ mở vòng** (4 hoặc 3 theo AV6), **3 Free**, **không trúng**; auto thua %; thống kê như Thần Tài (lượt, vào / ra, RTP theo nguồn, vòng thưởng, lượt miễn phí); **không** ô X2, **không** bot | Q13/TC10. Lưới ép đi qua `Accepts` như mọi lệnh ép; phủ cột ở giao diện thì lệnh đặt ra luôn hợp lệ |
| **AV15** | Bot quay hũ, top ảo, chat? | **Không** trong phase này (Q14) | Như Thần Tài, Thủy Cung; không cần cho client chạy đúng |
| **AV16** | Vá client? | **Không vá** trong phase này: mọi tật ở hợp đồng §13.10 chỉ là hiển thị, server sống được. Nếu chủ muốn sau, ứng viên đáng nhất: lượt trúng lượt miễn phí / có vòng thưởng không hiện tiền dòng và màn nổ hũ của chính nó (13.10 mục 2–3) — người chơi thấy khác nên cần duyệt riêng | `CLAUDE.md` §7: thay đổi người chơi thấy thì đề xuất trước; `THIET-KE-SLOT-LON.md` §8.4 cùng hướng |

**Phần mã mới** (khi duyệt; plan D1–D9 theo khuôn B1–B9 / C1–C9; dấu EF trong dải `2026110617xxxx` lead cấp, lead kiểm lại lúc gộp):

- **Luật thuần** (`Games.Slots/Avenger/AvengerMachine`): 20 dòng (hợp đồng §13.4), bảng trả 13.3, bảng trọng số theo cuộn, phủ cột Wild (AV2), mẫu nổ
  J·W·J·W·J (AV4), Free / Bonus đếm sau phủ (AV3, AV6, AV8). Tầng họ cần thêm (chi tiết hợp đồng §13.11): `LinePays` nhận hai mã Wild (hoặc bản quy 1 → 0)
  mà **không** đổi hành vi Thần Tài (Q5 giữ nguyên ở đó); vòng thưởng không đèn (`PickBonus` có tùy chọn, hoặc `ISlotBonus` mới — gọi tạm `StoneBonus`).
  🔴 Hồi quy: mọi bài Thần Tài, Thủy Cung, Mini Slot không đổi.
- **Đường tiền**: không đổi — lượt quay, lượt miễn phí, vòng thưởng trong giao dịch lượt quay, hũ đã có từ Thần Tài; không X2 nên không có ký quỹ mới,
  không `AccountKind` / tham chiếu mới.
- **Khung**: `AvengerWire` như `ThuyCungWire` (1300 `ls` 20 + `Js` có `gid` + `fss`, không `lss` / `taxes`; 1302 / 1307 `wls`, `MG`, không `lsp`; 1304).
  Kiểm socket thật cả MessagePack và JSON.
- **Migration**: ba hũ 218 (mầm 5.000 ×, góp 1%), công tắc 218 **đóng**; không chỉ mục xếp hạng (AV13). Số V và dấu EF do lead cấp (dải V223–V229 của làn,
  V223 đã dùng cho Thủy Cung; so dấu với `origin/main` trước khi tạo).
- **REST, đối soát, nén, lịch sử hồ sơ**: dùng lại tầng họ; thêm nhánh 218 ("Avenger", `AG` — chủ dự án chọn 2026-11-07, `AV` trùng Sun Phụng).
- **Admin**: AV14.
- **Đột biến gợi ý** (chỉ mã tiền / luật mới): bỏ phủ cột ⇒ đỏ; Wild thay Free ⇒ đỏ; nổ hũ hai lần một lượt ⇒ đỏ; `m` bỏ `rate` ⇒ đỏ; vật thứ 7 ⇒ đỏ.

### 17.1 Plan Avenger (khuôn C1–C9; V224, dấu EF `20261106170000` — lead cấp dải `2026110617xxxx`: sau lượt deploy 06/11 (Na Tra `…150000`–`…152000`, Xì Hoàng Gia J `…160000` / `…161000`) dấu mới nhất trên prod là `20261106161000`, dấu mới phải xếp sau mọi dấu prod đã áp; migration thứ hai nếu cần: `20261106171000`; làn khác gộp trước thì lead đổi dấu lúc gộp; không có D4 — không X2)

| Bước | Việc | Verify | Đột biến (chỉ mã tiền / luật mới) |
|---|---|---|---|
| **D1** | Tầng họ: `LinePays` **không đổi** (lúc làm: Iron Man đọc như Captain Marvel trong `AvengerMachine.ReadLine`, mẫu J·W·J·W·J trong `AvengerMachine.IsPopLine` — Thần Tài, Thủy Cung không có dòng mã nào đổi); `StoneBonus : ISlotBonus` (3–6 vật, giá 1/2/3/5/8, hệ số theo số Bonus, không đèn, trần `rate × Σ b2 ≤ 100`). `Avenger/AvengerMachine`: 20 dòng (hợp đồng §13.4, dòng 1 hàng trên), bảng trả §13.3, trọng số **theo cuộn**, phủ cột Wild sau khi rút (cả `DrawJackpot`; `Accepts` từ chối cột Wild chưa phủ), mẫu nổ J·W·J·W·J một lần mỗi lượt, Free / Bonus đếm mọi ô sau phủ | Bảng trả từng ký hiệu; 20 dòng; phủ cột; Wild thay Jackpot chỉ ở Avenger; một lần nổ; Bonus ≥ 4, Free 3/4/≥5 ⇒ 5/10/20; `m` = `rate × mức × Σ b2` ≤ 100 × mức; **RTP tính chính xác** ~93,5% (+ mô phỏng đối chiếu); mọi bài Thần Tài, Thủy Cung, Mini Slot không đổi | bỏ phủ cột · Wild thay Free · nổ hai lần một lượt · `m` bỏ `rate` · vật thứ 7 |
| **D2** | V224: ba hũ 218 (mầm 5.000 ×, góp 1%), công tắc 218 **đóng**; không chỉ mục xếp hạng | `LiveMigrationTests`, `GameSwitchTests` (218 đóng), `BigSlotSchemaTests` | — |
| **D3** | `SlotSpinStore` qua `ISlotBonus` (không đổi đường tiền) | `AvengerSpinStoreTests`: vòng 6 viên từng xu, lượt miễn phí từ Free mọi ô, nổ J·W·J·W·J, lịch sử ghi lưới đã phủ; Thần Tài, Thủy Cung, Mini Slot xanh nguyên | vòng 218 không vào ví |
| **D5** | `AvengerWire` (như `ThuyCungWire`): 1300 `ls` 20, `Js` có `gid`, `fss`; 1302/1307 `sbs` đã phủ, `wls`, `MG`; chỉ nhận đúng 20 dòng (AV9) | Socket thật **MessagePack và JSON**: đăng ký, vòng thưởng, lượt miễn phí, nổ, chơi thử, từ chối (dòng ≠ 20, mức sai, ví thiếu, game đóng) | — |
| **D6** | REST: lịch sử cược, lịch sử hũ "Nổ Hũ", lịch sử hồ sơ "Avenger" mã `AG` (chủ dự án đổi từ `AV` 2026-11-07); không xếp hạng | Bài API | — |
| **D7** | Đối soát, nén: dùng lại lõi họ | Một buổi chơi 218 đối soát sạch; nén không đổi số dư | — |
| **D8** | Admin: 218 vào trang Mini Slot, ảnh ký hiệu thật, mỗi cột chỉ cho mã cột đó giữ được, đặt Wild thì phủ cả cột, nút nhanh (nổ hũ, Bonus đủ mở vòng, 3 Free, không trúng), auto thua; `AutoLose.tsx`, `Games.tsx` | `tsc --noEmit`, `vite build`; bài admin 218 | — |
| **D9** | Soát đối kháng 1 vòng; hướng dẫn thử (§17.2); memory; báo lead | Biên bản trong `NHAT-KY` | — |

### 17.2 Thử Avenger như người chơi (cho chủ dự án)

Thử được **sau khi** lead gộp, deploy và mở công tắc 218 (lệnh worker `game-switch 218 open`; trang "Công tắc game" không mở được slot, §15); tới lúc
đó 218 đóng. Dùng tài khoản thử của chủ dự án; cần gạt
chỉ chạy khi đăng ký công khai đóng. Lệnh ép đặt ở trang admin **Mini Slot → Avenger → Lệnh cho lượt kế tiếp** (gõ tên đăng nhập, "Đặt ký hiệu",
bấm nút nhanh, "Đặt lệnh"; hoặc chế độ "Nổ hũ"); mỗi lệnh áp đúng một lượt kế của tài khoản đó.

Luật đã duyệt, tóm tắt:
- **Dòng:** luôn đủ 20 dòng, **dòng 1 là hàng trên**.
- **Wild:** Wild hiện ở một ô cuộn 2 hay 4 thì cả cuộn thành Wild.
- **Nổ hũ:** J · W · J · W · J trên một dòng, một lần mỗi lượt.
- **Sáu viên đá:** 4 Bonus mở vòng ×1, từ 5 Bonus ×2; mỗi viên 1 / 2 / 3 / 5 / 8 × mức dòng; bảng tổng = hệ số × mức dòng × Σ giá.
- **Lượt miễn phí:** 3 / 4 / ≥ 5 Free ⇒ 5 / 10 / 20 lượt.

| # | Làm gì | Phải thấy |
|---|---|---|
| 1 | Vào Avenger từ sảnh, mức 100, quay vài lượt | Nhãn "20" dòng; ba hũ 500K / 5 tr / 50 tr, hũ 100 nhích 20 mỗi lượt (1% của 2.000); số dư trừ đúng 2.000 một lượt. Lượt nào có Wild ở cuộn 2 / 4 thì cả cột phủ Wild |
| 2 | Ép "Wild phủ cuộn 2: 5 Khiên dòng 1 (×150)", quay mức 100 | Cột 2 phủ Wild; dòng 1 (hàng trên) sáng, thắng 15.000, cộng hai dòng ×5 (500 mỗi dòng): tổng 16.000. "Lịch Sử Cược" ghi tổng cược 2000, 20 dòng, 3 dòng trúng, tiền 16.000; chi tiết vẽ cả cột Wild |
| 3 | Ép "4 Bonus (sáu viên đá ×1)", quay, bấm mở **hết** các viên | Mở "Bonus Game"; mỗi viên hiện +(giá × 100); bảng tổng = tổng các viên; số dư tăng đúng bảng tổng. Lần khác để hết 10 s không bấm: bảng tổng và số dư vẫn đủ. Ép "5 Bonus": mỗi viên gấp đôi |
| 4 | Ép "3 Free (5 lượt miễn phí)", quay, rồi quay tiếp | Được 5 lượt miễn phí; các lượt sau không trừ tiền, vẫn 20 dòng; lịch sử ghi tổng cược 0 |
| 5 | Ép "Nổ hũ J·W·J·W·J (dòng 1, hàng trên)" (hoặc chế độ "Nổ hũ"), quay | Màn NỔ HŨ đếm tới `mX`; nhận đúng số hũ đang hiện; hũ về mầm |
| 6 | Bấm chơi thử | Không trừ tiền, không có trong lịch sử; vòng thưởng / nổ hũ của lượt thử chỉ để xem |
| 7 | Cài đặt → "Lịch Sử Hũ" | Lượt nổ ở bước 5, "Loại" là "Nổ Hũ" |
| 8 | Hồ sơ → Lịch sử chơi | Dòng "Avenger", mã `#AG…` (chủ dự án đổi từ `AV` 2026-11-07 vì trùng tiền tố với Sun Phụng); lượt miễn phí "Quay miễn phí"; lượt có vòng đá "…, vòng thưởng"; trúng Free "…, +5 lượt miễn phí"; lượt nổ "Kết quả : Nổ Hũ" |
| 9 | Trang admin Mini Slot, ô Avenger: thử đặt Wild vào một ô cột 2, rồi đặt Khiên lên cột đó | Đặt Wild ⇒ cả cột thành Wild; đặt Khiên ⇒ cột bỏ Wild, hai ô kia thành Hulk. Cột 1/3/5 không nhận Wild; cột 2/4 không nhận Jackpot. Không có ô X2, không có bot |
| 10 | Admin → Auto thua: đặt Avenger 100%, quay vài lượt, đặt lại 0 | Các lượt đó không trúng gì: không dòng, không vòng đá, không lượt miễn phí, không nổ |
| 11 | Admin → Đối soát, chạy một lần | Sạch |

Sai ở đâu thì gửi lại số hàng, tên tài khoản, giờ (giờ Việt Nam) và ảnh màn hình. Tật client đã biết của Avenger (chỉ hiển thị, không phải lỗi server):
hợp đồng §13.10. Ví dụ:
- Lượt trúng lượt miễn phí, hay lượt có vòng thưởng, không hiện tiền dòng / màn nổ hũ của chính lượt đó; tiền vẫn vào ví.
- Vào game khi còn lượt miễn phí treo thì lượt đầu hiện như vừa trúng.
- Ở siêu tốc không có lớp phủ Wild, nhưng cột vẫn hiện ba ô Wild vì server ghi cả cột.

## 18. Hải Tặc (217) — câu hỏi luật, **duyệt theo đề xuất 2026-11-07** ("duyệt theo đề xuất": HT1–HT18 như bảng dưới)

Client đã đọc đủ (`HOP-DONG-SLOT-LON.md` §12, 2026-11-07): 5×3, hàng 0 dưới; **25 dòng người chơi chọn** (hình dòng do server gửi trong 1300 `ls`); mã
0–10; mức 1.000 / 10.000 / 100.000, chơi thử 100.000; **Wild chỉ cuộn 2-3-4, phủ cả cột**; Jackpot trả 2 / 3 / 4 và nổ ở 5 trên một dòng; Bonus ≥ 3 ⇒
"Tìm Báu Vật" (12 ô, đầu lâu, ba cửa nhân); Free 4 / 5 ⇒ 8 lượt (5 Free: "tổng kết quả ×2") bằng **bộ ký hiệu và bảng trả riêng** (mã 0–8, tù và tới
5000 ×) với **Wild dính**; **X2 trần 3**. 🔴 Client **không có ô nào** cho lượt miễn phí (không cờ, không vị trí dính, không ×2, không tổng chuỗi) và
**không bao giờ hiện** lớp Wild dính: người chơi chỉ thấy `sbs`, `wls`, `mX`, `fss` của từng lượt. Dưới đây là những điều client và ảnh luật không quyết, kèm
đề xuất — nhất quán với Q1–Q15, TC1–TC10, AV1–AV16, trừ chỗ ảnh Hải Tặc buộc khác (ghi rõ):

| # | Câu hỏi | Đề xuất | Vì sao / đánh đổi |
|---|---|---|---|
| **HT1** | Đọc dòng thế nào? | Như Q6: 25 dòng, **liên tiếp từ cuộn 1 sang phải**, mỗi dòng trả **một** giải cao nhất, cộng mọi dòng đã chọn; bảng trả lượt thường hợp đồng §12.3, **một bảng cho cả ba phòng**. Wild (mã 0) thay A…8 (mã 2–8), **không** thay Jackpot, Free, Bonus; Wild chỉ ở cuộn 2–4 nên không tự trả. A, K, Q trả từ 2 ký hiệu (×2) | Ảnh `BT_1_1` in đúng chiều đọc; ba trang luật in cùng số (hai trang sau client còn không hiện); ảnh `BT_2` ghi Wild "thay … trừ Jackpot, Bonus và Free" (như Q5 của Thần Tài) |
| **HT2** | Số dòng theo **ảnh nút chọn dòng** hay **ảnh luật**? Hai nguồn đánh số khác nhau ở dòng 1↔2 và 22↔23 (hợp đồng §12.4) | **Theo ảnh nút chọn dòng**: dòng 1 hàng giữa, 2 hàng trên, 3 hàng dưới; dòng 22 hình chữ M (giữa · trên · dưới · trên · giữa), 23 hình chữ W. Server gửi bảng này trong 1300 `ls`; ảnh luật để nguyên | Ảnh nút là chỗ người chơi bấm chọn **từng** dòng, mỗi nút in số và hình của chính nó; nó cũng trùng bảng Thần Tài ở đúng các dòng ảnh luật Hải Tặc lệch. Hai nguồn cho cùng tập 25 hình nên chơi đủ 25 dòng (mặc định) thì tiền **như nhau**; khác chỉ khi chọn lẻ một dòng của cặp, và ở nút số sáng cạnh cuộn. Cách khác: theo ảnh luật — khi đó 4 nút chọn dòng (1, 2, 22, 23) vẽ sai hình. Hết lệch hẳn chỉ bằng vá ảnh (người chơi thấy, HT18) |
| **HT3** | Wild phủ cả cột ở lượt thường: server tính và gửi `sbs` thế nào? | Như AV2: rút xong, cuộn 2 / 3 / 4 có Wild ở **bất kỳ** ô thì **cả ba ô của cuộn thành mã 0**; server ghi lưới đã phủ vào `sbs` và lịch sử, **rồi** mới đọc dòng, đếm Free / Bonus. Lưới admin ép cũng được phủ; `Accepts` từ chối cột Wild chưa phủ | Client tự vẽ lớp phủ cho mọi cột có mã 0 (kể cả siêu tốc) nhưng không đổi mã ô, và đếm số Bonus (để chọn bộ cửa nhân) trên `sbs` **thô** (`HT:620-624`): gửi lưới đã phủ thì số Bonus client đếm bằng số server đếm. Free / Bonus nằm dưới lớp phủ thì người chơi không thấy ⇒ không tính |
| **HT4** | Hũ? | Khuôn Q3 / AV5: tiền thật trong sổ, một hũ mỗi (217, mức); **5 Jackpot trên một dòng** (Wild không thay) ⇒ nổ; mầm **5.000 × mức** = 5 tr / 50 tr / 500 tr (đúng ảnh `BT_4`); góp **1% tổng cược**; một lần nổ mỗi lượt, dòng 5 Jackpot thứ hai trả như 4 (× 200). Jackpot trả 2 / 3 / 4 = 5 / 50 / 200 × mức dòng. Lượt miễn phí vẫn góp 1% (Q8) dù không nổ được (HT7) | Ảnh in đủ; `LinePays` đã làm đúng kiểu này cho Thần Tài. Nhãn ba phòng ở sảnh game cần ba dòng `Js` `gid` 217 (hợp đồng §12.9) |
| **HT5** | Vòng thưởng "Tìm Báu Vật"? | Như Q9 (Thần Tài): ≥ 3 Bonus ở **bất kỳ ô** (đếm sau phủ) ⇒ một vòng; server rút trọn khi quay, trả trong giao dịch lượt quay, nằm trong `mX`. **k vật vàng rồi đúng một đầu lâu ở cuối** (k = 2–8, ít thì hay gặp hơn; k + 1 ≤ 12 ô); giá mỗi vật là bội nguyên của **tổng cược** (1, 2, 3, 5, 10 — bảng của Thần Tài); hệ số rút đều trong bộ theo số Bonus: 3 ⇒ {1, 2, 3}, 4 ⇒ {2, 3, 4}, ≥ 5 ⇒ {3, 4, 5}. **`m = hệ số × tổng cược × Σ giá`** | Đúng công thức client in (`HT/BigCityBonusView.ts:176-178`) và cách client sang cửa (vật **kế tiếp** giá 0, `:212`); dùng lại `PickBonus` của Thần Tài với đầu lâu là "đèn". Số chính xác chốt ở bước luật để đạt HT13. Không có trong lượt miễn phí (HT7) |
| **HT6** | Lượt miễn phí trúng thế nào? | Free (mã 9) ở **bất kỳ ô** (sau phủ): **4 ⇒ 8 lượt; ≥ 5 ⇒ 8 lượt ×2** (HT9); **3 Free ⇒ không gì**. Như Q7, Q8: giữ mức và dòng của lượt trúng; mọi lượt kế ở mức đó là miễn phí tới hết; không hết hạn; nhà cái cược thay (vẫn góp hũ). Lượt trúng tự trả dòng, vòng thưởng, hũ của nó như thường (không ×2). Một lượt vừa đủ Free vừa đủ Bonus: được cả hai | Ảnh `BT_3` chỉ in 4 và 5. Mỗi ô rút độc lập nên có thể ≥ 6 Free ⇒ như 5 |
| **HT7** | Lượt miễn phí chơi bằng gì? | **Bộ miễn phí**: mã 0 (Wild, chỉ cuộn 2–4) và mã 1–8 = tù và, hồng ngọc, nhẫn, sách, ngọc lục bảo, đồng xu, túi tiền, kiếm (bảng trả hợp đồng §12.3: 3 / 4 / 5 ký hiệu, tù và 300 / 500 / **5000**); Wild thay cả 8 mã. **Không** có Jackpot, Free, Bonus ⇒ trong chuỗi **không nổ hũ, không trúng thêm, không vòng thưởng**; chuỗi luôn đúng 8 lượt | Ảnh `BT_3`: "bộ biểu tượng riêng", bảng trả 8 ký hiệu. Ảnh bộ miễn phí của mã 9, 10 chỉ là bản chép ảnh tù và: gửi mã 9 / 10 thì người chơi thấy tù và mà server tính Free / Bonus (client còn đếm mã 10 cho cửa nhân). Mã 1 trong lượt miễn phí là **tù và**, không phải Jackpot |
| **HT8** | Wild trong lượt miễn phí "dính" thế nào? | **Wild vẫn phủ cả cột, và cột đã phủ giữ Wild tới hết chuỗi** (dính theo cột): lượt nào trong chuỗi có Wild ở cuộn 2 / 3 / 4 thì từ lượt đó tới lượt cuối, cột ấy là ba ô Wild; server ghi vào `sbs` mỗi lượt. Chuỗi bắt đầu không cột nào dính (Wild của lượt trúng không mang sang); hết chuỗi thì xoá | Client **không** hiện gì riêng cho Wild dính (`playStickyWildFx` không ai gọi) và không nhớ lượt trước ⇒ thứ người chơi thấy chính là `sbs`. Gửi cả cột ⇒ người chơi thấy ba ô Wild (ảnh bộ miễn phí); lượt cuối chuỗi client vẽ lớp phủ cột (nền đã đổi về trước, `HT:365-367`) — vẫn khớp. Đúng chữ ảnh "ô đó vẫn là Wild" (cả ba ô của cột là Wild). Cách khác: dính **theo ô**, không phủ ở lượt miễn phí — sát hình gốc hơn (prefab có ô dính 1×1, chưa bao giờ bật), nhưng ở lượt cuối mỗi chuỗi client phủ cả cột cho một ô Wild mà server chỉ tính một ô: người chơi thấy cả cột Wild mà không trả như Wild |
| **HT9** | "Tổng kết quả được ×2" (5 Free) trả thế nào? | **Mỗi lượt của chuỗi ×2 ngay trong giao dịch của nó**: `crd` từng dòng và `mX` đã nhân 2, ví nhận ngay; tổng chuỗi đúng ×2. Chỉ nhân tiền dòng (chuỗi không có vòng thưởng, hũ — HT7); không nhân lượt trúng; góp hũ vẫn 1% tổng cược | Client không có ô, không có màn nào cho ×2 hay tổng chuỗi (hợp đồng §12.6): trả ×2 từng lượt là cách duy nhất người chơi **thấy** được. Cách khác: trả phần ×2 một lần ở lượt cuối — cùng tổng, nhưng lượt cuối hiện `mX` lớn bất thường không màn nào giải thích, và chuỗi bỏ dở (không quay tiếp) không bao giờ nhận phần ×2 |
| **HT10** | X2? | Như Q10 (ký quỹ luôn bằng tiền đang giữ) và Q11: thắng **50%**, nhân **1,98** làm tròn xuống, **trần 3 lần** (ảnh `BT_5`), tới trần tự trả vào ví; mở cho lượt có `mX > 0` (cả lượt miễn phí), trừ lượt nổ hũ và chơi thử; X2 treo tự về ví khi quay lượt kế hoặc sau 2 phút; `taxes` 0,02; "X2 thua %" trên trang admin như Thần Tài | Cùng họ; ảnh in trần 3. Client Hải Tặc khoá 4 lá ngay khi gửi và không có nút đóng (hợp đồng §12.8). Tới trần client vẫn hiện "Tiếp": lần 1306 kế bị từ chối, màn đóng không toast, tiền đã ở ví |
| **HT11** | Mức cược, dòng nhận? | Mức ∈ {1.000, 10.000, 100.000} (ba phòng), chơi thử 100.000; `ls` = mọi tập **khác rỗng** các `lid` 0..24 không lặp, như Thần Tài; lượt miễn phí chơi dòng của lượt trúng | Client buộc (bảng chọn dòng, hợp đồng §12.1, §12.4); ghi để đủ danh mục |
| **HT12** | Chơi thử 1307? | Như Q12: lượt **ảo** ở mức 100.000, rút và tính như thật (bộ thường), không tiền, không dòng DB, **không lượt miễn phí** (`fss` 0, client ở bộ thường), vòng thưởng vẫn hiện, nổ hũ hiện bằng mầm; không X2 (client ẩn nút) | Client có phòng chơi thử và chờ trả lời mãi |
| **HT13** | RTP? | Như Q2: **~93,5% tính cả hũ**; X2 tính riêng (99% mỗi lần lật). Trọng số **theo cuộn**, bộ thường và bộ miễn phí riêng. **Tính chính xác ở bước luật** — lượt thường: kỳ vọng từng dòng theo trạng thái phủ của cuộn 2–4, đếm Free / Bonus sau phủ bằng quy hoạch động; chuỗi: xích Markov trên 8 trạng thái cột dính × 8 lượt, ×2 theo xác suất ≥ 5 Free — rồi mô phỏng ≥ 20 tr lượt báo ± 1σ, tần suất nổ hũ, chuỗi 4 / 5 Free, vòng thưởng, phân bố cột dính và lượt thắng lớn nhất. Không đặt trần thắng (ảnh không in) | Cùng họ. Bộ miễn phí trả rất cao (3 ký hiệu đã 20–300 × mức dòng) và cột dính làm mọi dòng thắng: hai cột dính (cuộn 2 và 3) ⇒ mỗi lượt sau tối thiểu 25 × 20 = 500 × mức dòng (20 × tổng cược). Vì vậy Wild của bộ miễn phí phải hiếm, và chuỗi là phần biến động lớn nhất của game — giá trị trung bình và đỉnh của chuỗi báo lại ở bước luật |
| **HT14** | Trang admin? | Thêm 217 vào trang Mini Slot như Thần Tài (Q13): lưới ép 5×3 bằng **ảnh thật** bộ 1 (phòng 1.000; chép nguyên byte, ghi nguồn + sha256), mỗi cột chỉ cho mã cột đó giữ được (Wild chỉ cột 2–4), đặt Wild thì cả cột thành Wild; nút nhanh **nổ hũ** (5 Jackpot trên một dòng), **Bonus 3 / 4 / 5**, **4 Free (8 lượt)**, **5 Free (8 lượt ×2)**, **không trúng**; auto thua %; **X2 thua %**; thống kê như Thần Tài (lượt, vào / ra, RTP theo nguồn, vòng thưởng, X2) thêm chuỗi miễn phí (số chuỗi, chuỗi ×2, tiền của chuỗi); không bot | Q13, AV14 |
| **HT15** | Cần gạt (lệnh ép, auto thua) có áp cho lượt miễn phí? | **Chỉ lượt trả tiền**: lượt miễn phí của Hải Tặc luôn rút từ bộ miễn phí với các cột dính, **không** nhận lệnh ép, **không** bị auto thua; lệnh ép chờ lượt trả tiền kế của người đó. Auto thua vẫn chặn chuỗi từ gốc: lượt auto thua không trúng gì nên không mở chuỗi | Lưới ép là lưới bộ thường (có Jackpot, Free, Bonus), vô nghĩa với bộ miễn phí; khi đã có hai cột dính thì **không tồn tại** lượt "không trúng gì" (mọi dòng đều trả) ⇒ auto thua sẽ từ chối lượt và chuỗi kẹt. Khác Thần Tài / Thủy Cung / Avenger (ở đó lượt miễn phí nhận cần gạt như lượt thường) — chỉ đổi cho bản này, ba bản kia giữ nguyên. Cách khác: lệnh ép riêng cho lượt miễn phí (lưới bộ miễn phí, kiểm cùng cột dính) và auto thua lượt miễn phí = "không thêm cột dính, trả ít nhất trong N lần rút" — thêm mã và một lưới thứ hai trên trang |
| **HT16** | Lịch sử, chữ? | "Lịch Sử Hũ" (`fetchSlotJackpotHistory`; nút "xếp hạng" của client cũng mở nó): lượt nổ của 217, mọi người, mới nhất trước, `description` **"Nổ Hũ"**. "Lịch Sử Cược": như họ — `money` = `mX`, `totalBet` = tiền thật rời ví (0 ở lượt miễn phí), `symbols` = `sbs` (đã phủ, đã dính), `payoutLines` = các `lid` của `wls`; luôn `items: []` khi rỗng. Lịch sử hồ sơ: **"Hải Tặc"**, mã **`#HT<id>`** (chưa game nào dùng), lượt miễn phí "Quay miễn phí" / "Quay miễn phí ×2", "…, vòng thưởng", "+8 lượt miễn phí" / "+8 lượt miễn phí ×2"; một phiên X2 một dòng như Thần Tài. Không có xếp hạng ⇒ không chỉ mục xếp hạng | Q15, AV13. Client không quyết chữ |
| **HT17** | Bot quay hũ, top ảo, chat? | **Không** trong phase này (Q14) | Như ba bản trước |
| **HT18** | Vá client? | **Không vá** trong phase này: mọi tật ở hợp đồng §12.11 chỉ là hiển thị, server sống được. Ứng viên nếu chủ muốn sau (người chơi thấy, cần duyệt riêng): (a) số dòng 1↔2, 22↔23 trên ảnh luật (theo HT2); (b) chuỗi hiện bằng bộ thường khi lượt trúng có cả vòng thưởng hay khi vào lại game giữa chuỗi — mã 1 khi đó hiện là rương Jackpot dù là tù và; (c) ô vòng thưởng đã mở bấm lại được; (d) nút "Tiếp" của X2 ở trần | `CLAUDE.md` §7: thay đổi người chơi thấy thì đề xuất trước; §8.4 cùng hướng |

**Phần mã mới** (khi duyệt; plan E1–E9 theo khuôn D1–D9; dấu EF dải `2026110619xxxx` lead cấp 07/11, lead kiểm lại lúc gộp):

- **Luật thuần** (`Games.Slots/HaiTac/HaiTacMachine`): 25 dòng (HT2), bảng trả thường và bảng trả miễn phí (hợp đồng §12.3), trọng số theo cuộn cho hai bộ,
  phủ cột Wild cuộn 2–4 (HT3, HT8), nổ hũ qua `LinePays` như Thần Tài (HT4), `PickBonus` với đầu lâu cuối (HT5), `Gamble(mostPicks: 3)` (HT10). Tầng họ
  thêm **trạng thái chuỗi miễn phí** (cột dính, hệ số) mà một bản có thể khai — gọi tạm `IFreeSpinChain`: rút và tính một lượt miễn phí từ trạng thái, trả
  trạng thái mới. Thần Tài, Thủy Cung, Avenger không khai ⇒ không đổi hành vi. 🔴 Hồi quy: mọi bài của ba bản đó và Mini Slot không đổi.
- **Đường tiền**: dòng quyền `game.slot_free_spin` thêm **cột dính** (mặt nạ cuộn 2–4) và **hệ số chuỗi** (1 / 2), đọc `FOR UPDATE` cùng `remaining`, đổi
  trong cùng `UPDATE … WHERE remaining = …`, về mặc định khi chuỗi hết; `game.slot_spin` ghi hệ số và cột dính sau lượt để đối soát dựng lại chuỗi; trigger
  của dòng quyền canh cả hai cột. Mặc định (0, 1) giữ đúng mọi dòng của ba bản kia. Lượt miễn phí Hải Tặc không đọc cần gạt (HT15). Không ký quỹ mới, không
  `AccountKind` / tham chiếu mới (X2 dùng 62 / 19 sẵn có).
- **Khung**: `HaiTacWire` như `ThanTaiClassicWire` (X2: `lss`, `taxes`, `lsp`, 1306 / 1309) với 25 dòng; `sbs` đã phủ, đã dính; `crd`, `mX` đã ×2 trong chuỗi ×2.
  Kiểm socket thật cả MessagePack và JSON.
- **Migration** (dấu `2026110716xxxx`, lead cấp lại 07/11; V227 thêm khi làm E2: `VALIDATE` phải ở giao dịch riêng): V225 ba hũ 217 (mầm 5.000 ×, góp 1%), công tắc 217 **đóng**; V226 **riêng, ngắn** cho các cột mới của dòng quyền
  và của `slot_spin` — hai bảng sống, Mini Slot, ba bản slot lớn và bot quay ghi cả ngày (lead 2026-11-07): `ADD COLUMN … NOT NULL DEFAULT <hằng số>` (PG 18
  chỉ đổi metadata, không ghi lại bảng; không mặc định biến động, không đổi kiểu, không gì quét bảng); `CHECK` mới `ADD CONSTRAINT … NOT VALID` rồi
  `VALIDATE CONSTRAINT` thành câu riêng (chỉ khoá SHARE UPDATE EXCLUSIVE); trigger / hàm của hai bảng đổi thì dựng lại từ **định nghĩa mới nhất trên
  `main`**, ghi tên tệp gốc trong commit. `LiveMigration` đã chạy dưới `lock_timeout` và tự thử lại.
- **REST, đối soát, nén, lịch sử hồ sơ**: tầng họ, thêm nhánh 217 ("Hải Tặc", `HT`); đối soát chuỗi miễn phí so cả cột dính và hệ số.
- **Admin**: HT14.
- **Đột biến gợi ý** (chỉ mã tiền / luật mới): bỏ phủ cột · cột dính không mang sang lượt sau · ×2 không nhân, hay nhân cả lượt trúng · Wild thay Jackpot ·
  đầu lâu không ở cuối · bộ miễn phí có mã 9 / 10 · lượt miễn phí tiêu lệnh ép · dòng quyền lệch cột dính mà đối soát không kêu.

### 18.1 Plan Hải Tặc (khuôn D1–D9; V225–V227, dấu EF `2026110716xxxx`; không có E4: X2 dùng lõi họ của Thần Tài, chỉ đổi trần — `Gamble(3)` ở E1, kiểm ở E3 và E5)

| Bước | Việc | Verify | Đột biến (chỉ mã tiền / luật mới) |
|---|---|---|---|
| **E1** ✅ 2026-11-07 | Tầng họ: `IFreeSpinChain` (`ISlotMachine.Chain`; `DrawFree`, `AcceptsFree`, `EvaluateFree`, `After`) và `ChainState` (cột dính, hệ số), `SpinOutcome.FreeSpinMultiplier`; `LinePays` nhận `jackpot: null` (bảng miễn phí không có hũ — dòng duy nhất đổi ở tầng họ, ba bản kia không đổi dòng mã nào). `HaiTac/HaiTacMachine`: 25 dòng theo ảnh nút (HT2), hai bảng trả, trọng số theo cuộn cho hai bộ (§18.2), phủ cột cả `DrawJackpot` (lưới nổ ép không có Wild), cột dính, ×2, `TreasureHunt` = `PickBonus` của Thần Tài với đầu lâu (vật 0) cuối, `Gamble(3)`; mã 10 tên `Flask` | Bảng trả hai bộ từng ký hiệu; 25 dòng; phủ cột; chuỗi 8 lượt có cột dính, ×2; vòng thưởng `m = hệ số × tổng cược × Σ giá`; **RTP tính chính xác** ~93,5% + mô phỏng 20 tr; Thần Tài, Thủy Cung, Avenger, Mini Slot xanh nguyên | bỏ phủ cột · dính không mang sang · ×2 · Wild thay Jackpot · đầu lâu giữa · mã 9 / 10 trong bộ miễn phí |
| **E2** ✅ 2026-11-07 | V225 (`20261107160000`): ba hũ 217, công tắc 217 đóng. V226 (`…161000`, riêng): `sticky_reels`, `multiplier` trên `game.slot_free_spin` và `game.slot_spin`, `NOT NULL DEFAULT` hằng, `CHECK … NOT VALID`, khoá theo thứ tự của một lượt quay (dòng quyền rồi `slot_spin`), hàm canh dòng quyền dựng lại từ `V220_bigslot.sql` (thêm: hệ số và cột dính giữ tới hết chuỗi, chỉ đổi cùng một lượt). **V227** (`…162000`): hai `VALIDATE` trong **migration riêng** — trong giao dịch của V226 phép quét sẽ giữ ACCESS EXCLUSIVE mà `ADD COLUMN` đã lấy; khuôn V050 / V059. Lead cấp dải `2026110716xxxx` | `LiveMigrationTests` (+ bài mới: `pg_relation_filenode` của hai bảng **không đổi** qua V226–V227, hai CHECK `convalidated`), `GameSwitchTests` (38 công tắc, 217 đóng), `BigSlotSchemaTests` (ba hũ ở mức 1K/10K/100K; chuỗi giữ hệ số và cột dính tới hết, không chuỗi thì không trạng thái; lượt trả tiền không nhân, không dính), `SlotAdminTests` (217 vào danh sách game của trang) — tất cả xanh trên PG thật | mặc định biến động (bảng bị ghi lại) · cột dính bỏ dính giữa chuỗi · lượt trả tiền được nhân — cả ba đỏ |
| **E3** ✅ 2026-11-07 | `SlotSpinStore`: trạng thái chuỗi (`sticky_reels`, `multiplier`) đọc `FOR UPDATE` cùng dòng quyền, lượt miễn phí của bản có chuỗi rút bằng `DrawFree` từ trạng thái, tính bằng `EvaluateFree` × hệ số, không đọc cần gạt (lệnh ép chờ lượt trả tiền, auto thua không chạm chuỗi); dòng quyền ghi trạng thái mới trong cùng `UPDATE … WHERE remaining = … AND sticky_reels = … AND multiplier = …`, về (0, 1) khi hết; `slot_spin` ghi cột dính sau lượt và hệ số đã trả; đọc lại lượt cũ bằng bảng miễn phí × hệ số đã lưu; lượt miễn phí của chuỗi mà trúng thêm / nổ / mở vòng thưởng thì không ghi gì (khoá đóng) | `HaiTacSpinStoreTests` trên PG thật: chuỗi 8 lượt có cột dính từng xu, chuỗi ×2, chuỗi hết thì xoá, gửi lại cùng khoá, hai lượt đua; lệnh ép chờ lượt trả tiền; X2 217 tới trần 3 tự trả; Thần Tài, Thủy Cung, Avenger xanh nguyên | dính không lưu · ×2 vào lượt trúng · lượt miễn phí tiêu lệnh ép |
| **E5** ✅ 2026-11-07 | `HaiTacWire` (= khung của Thần Tài, gid 217) trong `SlotWires.All`: 1300 (`ls` 25 theo ảnh nút, `Js` có `gid`, `fss`, `lss` / `taxes`), 1302 / 1307 (`sbs` đã phủ / dính, `wls`, `MG`, `lsp`), 1306 / 1309; khung dùng chung của họ không đổi dòng nào | Socket thật **MessagePack và JSON** (`SocketGatewayTests.HaiTac.cs`, 4 bài × 2 mã hoá = 8/8): đăng ký (25 dòng, dòng 1 hàng giữa, 22 chữ M, hũ theo gid, `lss`/`taxes`); chuỗi ×2 từng lượt (kho của host thay bằng bản rút lưới đặt sẵn: `sbs` có cột dính, 25 `crd` 160.000, `mX` 4.000.000, `lsp` cả lượt miễn phí); vòng thưởng (`stg` đầu lâu cuối, `m = rate × tổng cược × Σ b2`) và nổ (mầm + 2 × 1%, không `lsp`); chơi thử 100.000 không tiền không dòng; từ chối (mức sai, dòng 25, dòng lặp, chơi thử mức sai, ví thiếu, game đóng); X2 thắng 3 lần tự trả ví (204.000 ⇒ 1.583.526), lần 4 "Không còn tiền thắng để X2." | — |
| **E6** ✅ 2026-11-07 | REST tầng họ không đổi (lịch sử cược, lịch sử hũ "Nổ Hũ" đã chung); `HistoryRounds`: "Hải Tặc", mã `HT`, "Quay miễn phí ×2" (cột `multiplier` của lượt), "+8 lượt miễn phí ×2" (hệ số chuỗi đọc lại từ ký hiệu bằng `Evaluate` của chính bản — `HistoryWords.ChainMultiplier`) | `BigSlotEndpointContractTests` 8/8 (bài mới 217: lịch sử cược 4 dòng — lượt miễn phí `totalBet` 0, `sbs` có cột dính, 25 dòng trả; lịch sử hũ; hồ sơ `#HT…` đúng chữ) | — |
| **E7** ✅ 2026-11-07 | Đối soát mới `SlotChainPlaysAsItsStateSays` (C#, `LedgerReconciler.SlotChain.cs`): mỗi lượt miễn phí của chuỗi trong 2 ngày đọc lại bằng luật của bản từ trạng thái lượt trước để lại (lượt miễn phí: cột của nó; lượt trả tiền mở chuỗi: hệ số đọc lại từ ký hiệu, chưa cột nào dính) — lưới phải là lưới trạng thái đó hiện được, hệ số đúng, cột dính sau lượt đúng, tiền dòng và các dòng trả đúng bảng của chuỗi; dòng quyền đang chờ giữ đúng trạng thái lượt cuối để lại. Nén: tầng họ không đổi (V221) | Phiên `HaiTacSession` (vòng thưởng, chuỗi ×2 ba lượt dính 2 → 2 → 2+3, nổ 10.000) đối soát sạch; 4 kiểu sửa dòng (cột dính lượt, hệ số lượt, lưới lượt, cột dính dòng quyền) đều bị bắt; nén 40 ngày: giữ lượt mới nhất, số dư và lifetime không đổi, chuỗi chờ nguyên (5 lượt, dính 6, ×2), đối soát như trước — `BigSlotReconciliationTests` + `BigSlotCompactionTests` 27/27 | dòng quyền chỉ so hệ số (bỏ cột dính) · lượt chỉ so hệ số — cả hai đỏ |
| **E8** ✅ 2026-11-07 | Admin (HT14): 217 vào trang Mini Slot (`MiniSlot.tsx`, `api.ts`, `minislot.css`) — 11 ảnh thật bộ 1 + icon Top hũ chép nguyên byte (`public/minislot/SOURCES.md` §9, sha256), cuộn 1 và 5 không có Wild, đặt Wild ở cuộn 2–4 phủ cả cột (đặt thứ khác lên cột đã phủ thì bỏ phủ, các ô kia thành 8), 8 nút nhanh (không trúng, nổ hũ, 5 A, Bonus 3 / 4 / 5, 4 Free, 5 Free ×2), X2 thua %, ghi chú "lệnh ép và auto thua chỉ áp lượt trả tiền"; số chuỗi trên bảng — **V228** (`20261107163000`) dựng lại `game.admin_slot_board` từ V222: `chainsStarted` (lượt miễn phí đầu chuỗi trong kỳ: mắt xích là lượt trả tiền), `chainsDoubled`, `freeWon`, và `multiplier` trên dòng lượt gần đây | `tsc --noEmit`, `vite build` sạch; `BigSlotAdminTests` + `SlotAdminTests` 14/14 (bài mới 217: X2 thua % nhận, bot từ chối, lưới nửa Wild / Wild cuộn 1 từ chối, lệnh "5 Free" mở chuỗi ×2, bảng đếm 1 chuỗi ×2, 8 lượt trúng, tiền 4.000.000, dòng gần đây ×2); `LiveMigrationTests` 12/12 | — |
| **E9** ✅ 2026-11-07 | Soát đối kháng 1 vòng bằng agent độc lập (đường tiền: chuỗi, ×2, X2, migration, đối soát): 0 nghiêm trọng · 0 cao · 0 vừa · 3 thấp, cả ba đã sửa — (1) chuỗi mở "sạch" mới chỉ do C# giữ: hàm canh V226 nay chạy cả khi INSERT và từ chối mở chuỗi (INSERT, hay 0 → n) với cột đã dính; (2) HT15 chưa có chốt ngoài mã: đối soát chuỗi nay báo lượt miễn phí có `outcome_from` ≠ 1 và lệnh ép nào ghi là đã áp vào lượt miễn phí của chuỗi; (3) một dòng hỏng (dòng ≥ 25, …) làm sập cả lượt đối soát (và vì thế chặn nén): nay kiểm đọc được trước, bắt cả `IndexOutOfRange` / `InvalidOperation` / `Overflow`, báo thành vi phạm. Hướng dẫn thử §18.3 | Biên bản trong `NHAT-KY`; lược đồ + đối soát + migration + kho + nén 57/57 | mở chuỗi INSERT có cột dính · mở chuỗi 0 → 8 có cột dính · lượt miễn phí ghi "ép" · lệnh áp vào lượt miễn phí · dòng không đọc được (bỏ cả kiểm đọc được lẫn `catch` rộng = lỗi gốc) — cả năm đỏ |

Test theo chỉ thị chủ dự án 2026-11-07: build + chỉ các lớp bài của tệp bị chạm, không chạy lặp hay chạy dài các lớp GameHost.

### 18.2 Trọng số và RTP (E1, 2026-11-07)

Phần nghìn, theo cuộn (`HaiTacMachine.Reels`, `FreeReels`); client không biết gì về chúng.

| Bộ | Cuộn | 0 Wild | 1 Jackpot / tù và | 2 A / hồng ngọc | 3 K / nhẫn | 4 Q / sách | 5 J / ngọc lục bảo | 6 10 / đồng xu | 7 9 / túi tiền | 8 8 / kiếm | 9 Free | 10 Bonus |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| thường | 1, 5 | — | 56 | 40 | 48 | 60 | 108 | 132 | 170 | 303 | 60 | 23 |
| thường | 2, 3, 4 | 35 | 56 | 40 | 48 | 60 | 108 | 132 | 170 | 268 | 60 | 23 |
| miễn phí | 1, 5 | — | 20 | 30 | 50 | 60 | 80 | 120 | 250 | 390 | — | — |
| miễn phí | 2, 3, 4 | 6 | 20 | 30 | 50 | 60 | 80 | 120 | 250 | 384 | — | — |

**RTP chính xác** (`HaiTacRtpTests`, đi qua `LinePays.Read` / `Evaluate` thật, 25 dòng): **93,498%** = dòng 57,336% + vòng thưởng 6,504% (mở 1 / 244,8 lượt)
+ hũ 1,287% (góp 1% mọi lượt kể cả lượt miễn phí, nổ 1 / 93.793 lượt) + chuỗi miễn phí 28,370% (trúng 1 / 107,9 lượt, 13,4% chuỗi là ×2; một chuỗi ×1 trả
trung bình 26,99 tổng cược). Một lượt miễn phí trả theo số cột đang dính (tổng cược): 0 cột 2,10 · cuộn 4 2,83 · cuộn 2 hoặc 3 7,79 · cuộn 2+4 hoặc 3+4 10,77 ·
cuộn 2+3 52,63 · cả ba 77,95. Cuối chuỗi: 64,84% không cột nào dính, 30,21% một cột, 4,71% hai, 0,24% ba. Cách tính: dòng = mọi cách 5 ô sau phủ; Free / Bonus
= tích chập theo cuộn (cuộn phủ không đóng góp); nổ = mọi cách đặt Jackpot trên 15 ô khi không cuộn nào phủ; chuỗi = xích Markov 8 tập cột dính × 8 lượt. Python
dựng trọng số và C# tính lại cho cùng số (đối chiếu hai cách).

**Mô phỏng** 1.000.000 lượt trả tiền (hạt `20261107`, chuỗi chơi từng lượt bằng `DrawFree` / `EvaluateFree` / `After`): 93,92% ± 0,74%, 7 lần nổ, vòng
thưởng 1 / 245, chuỗi 1 / 106,7 (12,9% ×2), có dòng trúng ở 50,95% lượt; lượt trả tiền nhiều nhất 3.721 tổng cược (lần nổ hũ), chuỗi nhiều nhất 902 tổng cược;
cuối chuỗi 64,87% / 29,88% / 4,96% / 0,29% (0 / 1 / 2 / 3 cột dính). Chạy dài: `SLOTS_RTP_SPINS`.

**Đột biến E1** (mỗi phép làm bài đỏ, rồi khôi phục): bỏ phủ cột lượt thường (3 bài đỏ) · cột dính không mang sang lượt sau (3) · ×2 không nhân (1) · Wild thay
Jackpot (`LinePays` từ chối ngay khi dựng bảng: 61) · đầu lâu không ở cuối (3, cả `PickBonusTests`) · Free / Bonus lọt vào bộ miễn phí (3) · 4 Free đã ×2 (3).

### 18.3 Thử Hải Tặc như người chơi (cho chủ dự án)

Thử được **sau khi** lead gộp, deploy và mở công tắc 217 (lệnh worker `game-switch 217 open`; trang "Công tắc game" không mở được slot, §15); tới lúc đó
217 đóng. Dùng tài khoản thử của chủ dự án; cần gạt chỉ chạy khi đăng ký công khai đóng. Lệnh ép đặt ở trang admin **Mini Slot → Hải Tặc → Lệnh cho lượt kế
tiếp** (gõ tên đăng nhập, "Đặt ký hiệu", bấm nút nhanh, "Đặt lệnh"; hoặc chế độ "Nổ hũ"); mỗi lệnh áp đúng một **lượt trả tiền** kế của tài khoản đó —
lượt miễn phí không nhận lệnh (HT15).

Luật đã duyệt, tóm tắt:
- **Dòng:** 25 dòng người chơi tự chọn (mặc định đủ 25); **dòng 1 là hàng giữa**, 2 hàng trên, 3 hàng dưới, 22 chữ M, 23 chữ W (theo nút chọn dòng, HT2).
- **Wild:** chỉ ở cuộn 2, 3, 4; hiện ở một ô thì cả cuộn thành Wild; thay A…8, **không** thay Jackpot, Free, Bonus.
- **Nổ hũ:** 5 Jackpot trên một dòng, một lần mỗi lượt; Jackpot 2 / 3 / 4 trả 5 / 50 / 200 × mức dòng.
- **Tìm Báu Vật:** ≥ 3 Bonus; vàng rồi đầu lâu; cửa ×1-2-3 / ×2-3-4 / ×3-4-5 theo 3 / 4 / ≥ 5 Bonus; tiền = hệ số × tổng cược × Σ giá các vật.
- **Lượt miễn phí:** 4 Free ⇒ 8 lượt; ≥ 5 Free ⇒ 8 lượt và **mọi dòng của chuỗi ×2**; 3 Free không gì. Chuỗi dùng bộ ký hiệu riêng (tù và, hồng ngọc…),
  Wild trong chuỗi phủ cột và **cột đó Wild tới hết chuỗi**; chuỗi không nổ hũ, không trúng thêm, không vòng thưởng.
- **X2:** thắng 50%, ×1,98 làm tròn xuống, tối đa 3 lần thắng rồi tự trả vào ví; có cả ở lượt miễn phí; không ở lượt nổ hũ, chơi thử.

| # | Làm gì | Phải thấy |
|---|---|---|
| 1 | Vào Hải Tặc từ sảnh, phòng 1.000, quay vài lượt | 25 dòng; ba hũ 5 tr / 50 tr / 500 tr, hũ 1.000 nhích 250 mỗi lượt (1% của 25.000); số dư trừ đúng 25.000 một lượt. Lượt nào có Wild ở cột 2 / 3 / 4 thì cả cột phủ Wild |
| 2 | Bảng chọn dòng: chỉ giữ dòng 1, quay | Tổng cược 1.000; đường dòng 1 vẽ qua **hàng giữa** |
| 3 | Ép "5 A hàng giữa (×200)", quay phòng 1.000 đủ 25 dòng | Thắng 204.000: dòng 1 = 200.000, dòng 16 và 17 (A · A) 2.000 mỗi dòng. "Lịch Sử Cược": tổng cược 25000, 25 dòng, 3 dòng trúng, tiền 204.000. Nút X2 sáng |
| 4 | Bấm X2, chọn một lá; thắng thì "Tiếp" và chọn tiếp | Bấm một lá thì cả 4 lá khoá ngay. Thắng: 204.000 ⇒ 403.920 ⇒ 799.761 ⇒ 1.583.526; sau lần thắng thứ 3 tiền đã vào ví, bấm "Tiếp" lần nữa thì màn đóng không báo lỗi. Thua: mất tiền thắng. "Dừng" thì nhận tiền đang giữ |
| 5 | Ép "3 Bonus (Tìm Báu Vật, cửa ×1-2-3)", quay, mở các vật | Mỗi vật vàng hiện +(giá × 25.000); hết vàng thì tự sang ba cửa; cửa chọn là 1, 2 hoặc 3; bảng tổng "Σ x hệ số = tiền"; số dư tăng đúng tiền đó. Lần khác để hết giờ không bấm: tiền vẫn vào đủ. "4 Bonus" ⇒ cửa 2-3-4, "5 Bonus" ⇒ 3-4-5 |
| 6 | Ép "4 Free (8 lượt miễn phí)", quay, rồi quay hết 8 lượt | Đếm 8 lượt; các lượt sau không trừ tiền, vẫn 25 dòng của lượt trúng; hiện bộ ký hiệu miễn phí. Lượt nào có Wild ở cột 2 / 3 / 4 thì **từ lượt đó tới lượt cuối** cột ấy là ba ô Wild. Hết 8 lượt thì về bộ thường |
| 7 | Ép "5 Free (8 lượt miễn phí ×2)", quay hết chuỗi | Như bước 6, và mỗi lượt trúng tiền **gấp đôi** bảng trả miễn phí (ví dụ cột 2 và 3 dính, đồng xu ở cột 1 và 4: 25 dòng × 80 × 1.000 × 2 = 4.000.000) |
| 8 | Giữa một chuỗi: đặt lệnh "Nổ hũ" và auto thua 100% (admin), quay tiếp | Các lượt miễn phí vẫn quay như thường, có thể trúng; hết chuỗi thì lượt trả tiền đầu tiên mới nổ hũ (lệnh). Đặt lại auto thua 0 |
| 9 | Ép "Nổ hũ: 5 Jackpot hàng giữa (dòng 1)" (hoặc chế độ "Nổ hũ"), quay | Màn NỔ HŨ đếm tới `mX`; nhận đúng số hũ đang hiện (cộng 5.000 mỗi dòng 16, 17); hũ về mầm 5 tr; không có X2 |
| 10 | Phòng chơi thử | Không trừ tiền, không có trong lịch sử; vòng thưởng / nổ hũ của lượt thử chỉ để xem; không có lượt miễn phí, không X2 |
| 11 | Cài đặt → "Lịch Sử Hũ" | Lượt nổ ở bước 9, "Loại" là "Nổ Hũ" |
| 12 | Hồ sơ → Lịch sử chơi | Dòng "Hải Tặc", mã `#HT…`; lượt miễn phí "Quay miễn phí" / "Quay miễn phí ×2"; lượt trúng chuỗi "…, +8 lượt miễn phí" / "…, +8 lượt miễn phí ×2"; lượt có vòng thưởng "…, vòng thưởng"; lượt nổ "Kết quả : Nổ Hũ"; X2 một dòng riêng |
| 13 | Trang admin Mini Slot, ô Hải Tặc: đặt Wild vào một ô cột 2, rồi đặt số 8 lên cột đó; thử đặt Wild ở cột 1 | Wild ⇒ cả cột thành Wild; đặt 8 ⇒ cột bỏ Wild, hai ô kia thành 8; cột 1 / 5 không nhận Wild. Có ô X2 thua %; không có bot. Bảng "Chuỗi bắt đầu quay · ×2", "Chuỗi trúng", "Tiền các lượt miễn phí" khớp các bước 6–7 |
| 14 | Admin → Auto thua: đặt Hải Tặc 100%, quay vài lượt trả tiền, đặt lại 0 | Các lượt đó không trúng gì: không dòng, không vòng thưởng, không lượt miễn phí, không nổ |
| 15 | Admin → Đối soát, chạy một lần | Sạch |

Sai ở đâu thì gửi lại số hàng, tên tài khoản, giờ (giờ Việt Nam) và ảnh màn hình. Tật client đã biết của Hải Tặc (chỉ hiển thị, không phải lỗi server):
hợp đồng §12.11. Ví dụ:
- Lượt trúng lượt miễn phí không hiện tiền dòng / màn nổ hũ của chính lượt đó; tiền vẫn vào ví.
- Vào game khi còn lượt miễn phí treo thì lượt đầu hiện như vừa trúng; nếu lượt trúng chuỗi cũng có vòng thưởng thì cả chuỗi hiện bằng bộ thường (mã 1 lúc đó trông
  như rương Jackpot nhưng là tù và).
- Không có chỗ nào ghi "×2" hay tổng chuỗi: ×2 chỉ thấy qua số tiền từng lượt. Lượt cuối chuỗi có lớp phủ cột (nền đã đổi về).
- Ảnh luật đánh số dòng 1 ↔ 2 và 22 ↔ 23 ngược nút chọn dòng (HT2 theo nút chọn dòng; đủ 25 dòng thì tiền như nhau).
- Bảng chọn dòng không đồng bộ với dòng đang chơi; ô đã mở của vòng thưởng bấm lại được.

## 19. Đợt 2 — bot quay hũ, chơi thử dễ trúng, lịch sử hũ ảo + vinh danh ảo, vá client #34 (**chủ dự án duyệt theo đề xuất 2026-11-08**)

Nhánh `game/bigslot-2` (từ `origin/main` `4265f95`); client `bigslot/client-2` (từ `b903f6eb`). Lead cấp 2026-11-08: migration V350–V360, dấu EF
`2026110820xxxx`, một vá client **#34** cho cả bốn game. Làn Mini Slot đã xong: phần dùng chung của họ (`SlotHistoryStore`, `LobbyEndpoints.Slots`) do làn này sửa.

### 19.1 Quyết định

| # | Câu hỏi | Chốt |
|---|---|---|
| **BS1** | Nhịp bot, hũ tăng | Như Mini Slot §12: một lượt mỗi 40 s / 90 s / 4 phút ở giờ đông theo thứ tự mức cược, theo đường cong ngày; hũ tăng **3% mầm mỗi ngày**, phần góp lấy từ phần nhà cái giữ; bot quay **đủ dòng**. Số tiền: §19.2 |
| **BS2** | Bot có nổ hũ? | **Không** (như Mini Slot, chủ dự án 2026-11-05): lượt rút trúng hũ thì rút lại; store khẳng định lần nữa |
| **BS3** | Lượt miễn phí, X2, vòng thưởng của bot | Lượt bot trúng lượt miễn phí thì **rút lại** (bot không bao giờ giữ lượt miễn phí, nên không có chuỗi Hải Tặc); bot không gửi 1306 nên không có X2; **vòng thưởng được** — nó xong ngay trong lượt, nhà cái trả, không chạm hũ |
| **BS4** | Công tắc | `game.slot_bots` như Mini Slot (hàm ghi đã nhận mọi game có hũ — V173); **mặc định tắt**; trang admin bật / tắt từng game |
| **CT1** | Chơi thử (1307) dễ trúng tối đa | **Không lượt thử nào thua.** Mỗi "túi" 5 lượt có đủ 5 kiểu, thứ tự ngẫu nhiên, không hai lượt liền cùng kiểu: **nổ hũ** (hiện mầm, như Q12) · **thắng lớn** (≥ 100 × mức dòng — ngưỡng client hiện màn thắng lớn — không vòng thưởng) · **vòng thưởng** · **trúng lượt miễn phí** · **thắng thường** |
| **CT1b** | Lượt miễn phí thử | Client đọc khung 1307 như 1302, cả `fss` (`TT/ASFullScreenGameView.ts:737-753`). Server giữ lượt miễn phí thử trong **RAM theo socket và game** (mức, dòng, số còn, trạng thái chuỗi Hải Tặc); lượt 1307 kế ở cùng mức là lượt miễn phí thử, **luôn trúng**; 1300 của game đó xoá. Không tiền, không dòng DB. Game nào client không hiện đúng thì bỏ kiểu này ở game đó (kiểm ở F6) |
| **CT2** | Phạm vi chơi thử | Chỉ bốn slot lớn (Na Tra, Ông Đồ có chơi thử riêng ở làn cc30) |
| **VH1** | Lịch sử hũ ảo | Mỗi game × mức có **lần nổ ảo** theo nhịp: mức thấp ~1,5 ngày, giữa ~4 ngày, cao ~10 ngày một lần. Tiền = mầm × (1 + 3% × số ngày từ lần nổ ảo trước) + phần lẻ của người chơi. Tên từ kho tên đám đông. Ký hiệu và chữ "loại" lấy từ luật của chính bản (lưới nổ hũ rút bằng nguồn tất định). Trộn với lần nổ thật, mới nhất trước. Chỉ những lần đã qua "bây giờ" |
| **VT1** | Vinh danh ảo | Lần nổ ảo + **lần thắng lớn ảo** (mỗi game ~3 lần mỗi ngày, 30 ngày gần nhất; tiền đúng bằng số luật trả cho một lưới tất định thắng ≥ **100** × mức dòng — chỉnh ở F3 từ 200 × của đề xuất: đó là ngưỡng màn thắng lớn của client, và Mini Poker chỉ tới 200 × bằng Thùng Phá Sảnh). Trộn với lượt thật (cả bot), xếp theo tiền như hiện tại |
| **VH2** | Đánh đổi | **Cách A — chỉ hiển thị**: không tiền, không dòng DB, hũ thật không trừ; số hũ trên màn hình không tụt sau một lần nổ ảo |
| **VH3** | Phạm vi | **Cả 7 game** (199, 202, 219, 204, 205, 217, 218), mỗi game một công tắc trên trang admin (bảng mới, V350), **mặc định bật** (chủ dự án muốn thấy ngay). Dòng Hitclub/Go88 từ 26/12: 199, 2202, 2204 (V996); ở đây client chỉ có Lịch sử nổ hũ, không có Vinh danh. Từ 29/12 thêm 13 slot họ cc30 có hũ (V1129, nhịp và số tiền riêng: `docs/HOP-DONG-SLOT-CC30.md` §13) |
| **CL** | Vá client | **P1–P7** (§19.4) trong một vá #34; P8 (chỉ là hiển thị) không làm |

Tất định nghĩa là: cùng game, mức, ngày nghiệp vụ (`Asia/Ho_Chi_Minh`) thì mọi máy API, mọi lần khởi động ra cùng danh sách — không trạng thái, không dòng DB. Mốc bắt
đầu của lịch sử ảo: 2026-10-25 (để danh sách đã có vài trang khi lên prod).

**Popup nào hiện gì (đọc mã client 2026-11-08):** Thần Tài, Avenger, Hải Tặc có popup lịch sử hũ gọi `fetchSlotJackpotHistory`
(`TT/ASJackpotHistoryView.ts:70-98`, `AV/DiabloJackpotHistoryView.ts`, `HT/BigCityJackpotHistoryView.ts`) ⇒ thấy **lần nổ ảo**. Popup cùng tên của Thủy Cung
(`TC/MIBJackpotHistoryView.ts`) và Vinh danh của ba Mini Slot (`MiniPokerBetRankView.ts`, `KimCuongBetRankView.ts`, `DragonBallBetRankView.ts`) gọi
`fetchTopSlotMachine` (`Define.ts:1225`) ⇒ thấy **vinh danh ảo** (lần nổ ảo + thắng lớn ảo, xếp theo tiền). Không popup nào của bốn slot lớn gọi vinh danh.

### 19.2 Hũ tăng bao nhiêu khi bật bot (3% mầm mỗi ngày, cộng đều)

| Game | Mức | Mầm | Mỗi ngày | Mỗi tháng |
|---|---|---|---|---|
| Thần Tài, Thủy Cung, Avenger (mỗi game) | 100 | 500.000 | 15.000 | 450.000 |
| | 1.000 | 5.000.000 | 150.000 | 4.500.000 |
| | 10.000 | 50.000.000 | 1.500.000 | 45.000.000 |
| Hải Tặc | 1.000 | 5.000.000 | 150.000 | 4.500.000 |
| | 10.000 | 50.000.000 | 1.500.000 | 45.000.000 |
| | 100.000 | 500.000.000 | 15.000.000 | 450.000.000 |

Cộng cả bốn game ~21,6 tr/ngày (~650 tr/tháng), nhà cái trả. Người chơi thật: mỗi lượt vẫn góp 1%, tỉ lệ trúng không đổi, hũ to hơn khi họ nổ; bot không nổ nên
mọi đồng bot góp về tay người chơi thật nổ hũ.

**Bot thua cho nhà cái (đo ở F1, 2026-11-08):** lượt bot không nổ, không lượt miễn phí nên trả ít hơn người chơi — mô phỏng 400.000 lượt mỗi game bằng luật thật:
Thần Tài 86,2% · Thủy Cung 87,3% · Avenger 82,0% · **Hải Tặc 64,1%** (chuỗi miễn phí mang phần lớn tiền trả của Hải Tặc). Theo nhịp BS1 (cả ngày ~1.382 / 614 / 230
lượt mỗi hũ), bot cược và thua mỗi ngày:

| Game | Bot cược / ngày | Bot thua / ngày | Nhà cái góp vào hũ / ngày | Nhà cái ròng / ngày |
|---|---|---|---|---|
| Thần Tài | ~76 tr | ~10,5 tr | 1,67 tr | +8,9 tr |
| Thủy Cung | ~61 tr | ~7,7 tr | 1,67 tr | +6,1 tr |
| Avenger | ~61 tr | ~11 tr | 1,67 tr | +9,3 tr |
| Hải Tặc | ~763 tr | **~274 tr** | 16,65 tr | +257 tr |

Ví bot là ví của kho bot game bài (450 bot, ~67,9 tỷ trên prod 2026-11-08, ít nhất ~16,9 tr, trung vị ~102 tr) và **không tự nạp lại** (chỉ bot Tài Xỉu được
`BotFund.RefillAsync`): ~300 tr/ngày rút cạn kho trong ~7 tháng, và bot game bài cần ≥ 20 tr mới ngồi được. Hỏi chủ dự án 2026-11-08 (A nạp lại · B giảm nhịp ·
C để nguyên), báo trước "không trả lời thì làm A"; **chủ dự án chọn A (2026-11-08)** ⇒ **A (F1b)**: **khi bot của một slot lớn đang bật** (game có lượt miễn phí; chỉ bot
Mini Slot thì không nạp — deploy không đổi gì cho tới khi chủ bật bot slot lớn), mỗi lần đọc kho bot (1 phút), bot dưới **30 tr** được nạp lên **60 tr** bằng
`coin_issue` từ phát hành xu (`BotFund`, như bot Tài Xỉu — quyết định "không trần lỗ" 2026-10-11/12), khoá `bot-refill:<bot>:slot-<phút>` riêng của slot. Số
đúc quyết trên số dư đọc **dưới khoá**, trong chính giao dịch đúc (`PostComputedAsync`): soát F7 tái hiện được Tài Xỉu và slot (khoá khác nhau) cùng phút
đúc hai lần cho một bot. Kho là kho bot game bài: bot đang giữ chip ở bàn (ví chính thấp) cũng được nạp.
Bỏ A chỉ cần bỏ `fund` ở `SlotServiceCollectionExtensions`.

### 19.3 Plan

| Bước | Việc | Kiểm (hiện vật) | Đột biến |
|---|---|---|---|
| **F1** | Bot: `JackpotBots` mở cho 4 bản; `SpinLevers.NeverFreeSpins`; store khẳng định lượt bot không trúng lượt miễn phí; người lái lập kế hoạch 12 hũ mới | `SlotBotSpinTests` (Thần Tài, Hải Tặc: góp đúng, không nổ, không lượt miễn phí, vòng thưởng được); `SlotBotPlanTests` (12 hũ: phần góp ≤ tổng cược); trang admin nhận bật | bỏ rút lại lượt miễn phí · bỏ khẳng định của store · bỏ cổng `JackpotBots` |
| **F2** | Chơi thử: `TrialDeck` + `TrialDraw` (thuần, `Games.Slots`); lượt miễn phí thử trong RAM theo socket; 1307 dùng chúng; 1300 xoá | test thuần 10.000 lượt / bản (mọi lượt trúng; mỗi túi đủ kiểu; không hai lượt liền cùng kiểu; mỗi kiểu đúng định nghĩa); test cổng (khung 1307, `fss` đếm lùi, lượt miễn phí thử luôn trúng, không dòng DB) | lượt thử thua được · 1300 không xoá |
| **F3** | Lịch sử hũ ảo + vinh danh ảo: `SlotVirtualBoard` (thuần, tất định); V350 bảng công tắc + hàm ghi; `SlotHistoryStore` trộn; API | test thuần (tất định, nhịp, tiền tăng 3%/ngày từ lần trước, không lần nào sau "bây giờ"); test store / API trên PG (thứ tự, đếm, phân trang; tắt thì chỉ còn thật) | công tắc bị bỏ qua · lần tương lai lộ ra |
| **F4** | Trang admin: nút bot cho slot lớn; nút "lịch sử & vinh danh ảo" cho 7 game | build SPA; test endpoint (superadmin + CSRF, audit) | — |
| **F5** | Vá client #34 (P1–P7, §19.4) | build Cocos tái lập được; `VA-CLIENT.md` #34 | — |
| **F6** | Client thật cục bộ, 4 game (`e2e/bigslot-local.mjs` + `bigslot-flow.mjs`, khuôn `thuycung-local.mjs`) + soát tay bằng Chrome DevTools | luồng xanh; ảnh chụp từng vá, từng kiểu chơi thử, hai popup ảo; số trên client = DB | — |
| **F7** | Soát đối kháng 1 vòng (đường tiền của bot; chơi thử không chạm DB; ảo không tiền) + sửa; nhật ký; giao lead gộp + deploy + phát hành #34 | biên bản trong `NHAT-KY` | — |
| **F8** | Sau khi lead deploy: chơi lại trên prod bằng Chrome | ảnh chụp prod | — |

### 19.4 Vá client #34 (P1–P7)

| Vá | Game | Sửa | Nguồn tật |
|---|---|---|---|
| P1 | cả 4 | Vào game thấy ngay lượt miễn phí đang treo (đọc `fss` của 1300 đúng mức khi vào phòng) | `HOP-DONG-SLOT-LON.md` §14.3, §14.9, §13.10.1, §12.11.1 |
| P2 | Thủy Cung, Avenger, Hải Tặc | Lượt trúng lượt miễn phí hiện tiền dòng, thắng lớn, màn nổ hũ của chính nó | §14.8, §13.10.2, §12.11.2 |
| P3 | Thủy Cung, Avenger, Hải Tặc | Lượt có vòng thưởng vẫn hiện màn nổ hũ / thắng lớn / FREE sau vòng thưởng | §14.8, §13.10.3, §12.11.3 |
| P4 | Thủy Cung, Avenger, Hải Tặc | Vòng thưởng cũ không chạy lại (xoá `miniGameDict` khi vòng thưởng xong) | §14.7, §13.10.4, §12.11.4 |
| P5 | Thủy Cung | Đếm lượt miễn phí không lệch 1 khi trúng thêm đúng 1 lượt | §14.5 |
| P6 | Thần Tài, Hải Tặc | X2: chữ lỗi hiện; nút X trả tiền về ví ngay như "Dừng" (gửi 1309) | §14.1, §14.2, §12.11.7 |
| P7 | Hải Tặc | Chuỗi hiện đúng bộ ký hiệu miễn phí (vào lại giữa chuỗi; lượt trúng có cả vòng thưởng); số dòng 1↔2, 22↔23 trên ảnh luật; ô vòng thưởng đã mở không bấm lại; nút "Tiếp" ở trần X2 | §12.11.1, §12.11.3, §12.11.5, HT18 |

### 19.5 Trạng thái, bàn giao, hướng dẫn thử

**2026-11-08: F1–F7 xong** trên `game/bigslot-2` (`ec8ccc1` F1 · `e746e6e` F2 · `f255f51` F3 + F4 · `d673654` F1b · `6c78aac` F7 · F5–F6 trong commit e2e) và client
`bigslot/client-2` (`9466a707` + `3ca5063a`, vá #34). F8 (chơi lại trên prod bằng Chrome) sau khi lead deploy + phát hành.

| Mục | Mặc định khi lên prod | Bật / tắt |
|---|---|---|
| Bot quay hũ 4 slot lớn (BS1–BS4) | **TẮT** (`game.slot_bots`) | trang admin Mini Slot → ô "Bot quay hũ" của từng game |
| Nạp ví bot (F1b, A) | chạy **chỉ khi** bot của một slot lớn bật | bỏ `fund` ở `SlotServiceCollectionExtensions` |
| Chơi thử dễ trúng (CT1, CT1b) | luôn (4 slot lớn) | — |
| Lịch sử hũ ảo + vinh danh ảo (VH1–VH3) | **BẬT** cả 7 game (V350) | trang admin Mini Slot → ô "Lịch sử nổ hũ ảo" |
| Vá client #34 | khi lead phát hành | — |

**Thử như người chơi (chủ dự án):**
1. Vào một slot lớn → **Chơi thử** → quay ~10 lượt: lượt nào cũng trúng, lần lượt nổ hũ, thắng lớn, vòng thưởng, lượt miễn phí (đếm lùi, mỗi lượt đều trúng),
   thắng thường; không hai lượt liền cùng kiểu; ví không đổi.
2. Mở **Lịch sử hũ** (Thần Tài, Avenger, Hải Tặc) hay **Vinh danh** (Thủy Cung, Mini Poker, Kim Cương, Dragon Ball): có các lần nổ / thắng lớn của tên đám đông
   từ 25/10; tắt ô "Lịch sử nổ hũ ảo" thì sau ~30 s chỉ còn lượt thật.
3. Bật **Bot quay hũ** cho một slot lớn: hũ của game đó tăng ~3% mầm mỗi ngày (bảng §19.2), bot không bao giờ nổ; trang admin tách lượt bot khỏi người chơi.
4. Trên client mới (#34): trúng lượt miễn phí rồi tải lại trang, chọn đúng mức ⇒ thấy ngay số lượt còn (Hải Tặc: trên nền miễn phí); Thần Tài: thắng → X2 → lật
   thắng → bấm **X** ⇒ hiện bảng "Chúc mừng bạn đã thắng … từ minigame X2" và tiền về ví ngay.
