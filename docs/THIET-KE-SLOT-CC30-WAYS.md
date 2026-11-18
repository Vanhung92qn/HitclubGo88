# Thiết kế và plan — slot cc30 "ways": Lân Sinh Phú Quý (330), rồi Tây Du (412)

Ngày: 2026-11-19 · Trạng thái: 🟢 HIỆN HÀNH — cách server chạy hai bản slot cc30 của làn "ways", câu hỏi chờ chủ dự án chốt và plan từng bước
có tiêu chí verify. **Chủ dự án duyệt toàn bộ W1–W6, LS1–LS11, TD1–TD12 theo đề xuất (2026-11-19): cột "Đề xuất" là quyết định.** W0, W1 xong; Lân Sinh LB–LK xong, LIVE prod 19/11; Tây Du TW–TJ xong (2026-11-19).

Hợp đồng dây: [`HOP-DONG-SLOT-CC30-WAYS.md`](HOP-DONG-SLOT-CC30-WAYS.md). Lõi họ (phiên, đường tiền, hũ, cổng, chơi thử, REST, đối soát, nén, trang
admin) đã chạy với Na Tra và Ông Đồ: [`THIET-KE-SLOT-CC30.md`](THIET-KE-SLOT-CC30.md) §4–§10, §16 — **dùng lại, không đổi đường tiền**. Chính sách
can thiệp: [`TINH-NANG-CHO-PHEP.md`](TINH-NANG-CHO-PHEP.md) (không hỏi lại).

Mục lục: 1 Tóm tắt · 2 Câu hỏi chung · 3 Lân Sinh: luật và câu hỏi · 4 Tây Du: luật và câu hỏi · 5 Lõi họ thêm gì · 6 Lược đồ · 7 Plan ·
8 Tệp dùng chung · 9 Rủi ro

## 1. Tóm tắt

- **Không bản nào cần ký quỹ, loại tài khoản hay tham chiếu mới**: hũ = AK 67 (`Cc30SlotJackpot`), phiên = RK 25 (`Cc30SlotSession`); một giao dịch sổ
  cái mỗi bước có tiền, khoá `cc30slot:<phiên>:<v>`, chuyển phiên bằng `UPDATE … WHERE version = v − 1` (THIET-KE-SLOT-CC30 §5). Nén P7b: V281 đã
  xử lý RK 25 cho mọi game của họ — **không migration nén**.
- Một bản = **luật thuần** (`ICc30Slot`, `Games.Slots/<Bản>/`) + **bộ viết khung** (`ICc30SlotFrames`, `Platform.GameHost/Games/Slots/<Bản>/`) +
  một dòng `Cc30Slots.All` + một dòng `Cc30SlotHosting` + một migration (hũ, công tắc đóng, `session_game`) + một mục trang admin.
- 🔴 **Lân Sinh không mở rộng lưới** (5×4 cố định, 1024 cách — hợp đồng §1, §2.3). `WaysTable` vẫn phải thêm hai thứ cho nó: **chuỗi 2 cột trả tiền**
  (ngựa, túi tím) và **nhiều Wild, mỗi ký hiệu một tập thay được** (`KS` không thay Scatter).
- **Tây Du mới mở rộng lưới** (lượt thường 5 × 3…6, đều cả 5 cột, tới 7.776 cách), nhưng `WaysTable.Read(cells, rows, wild)` đã nhận số hàng mỗi lần gọi
  ⇒ **không phải sửa** cho nó. Lõi chỉ thêm cho Tây Du đường REST chi tiết trả nhiều bước một lần (§5).
- Lân Sinh cần **thang 10 mức khoá `a`**: lấy nguyên commit L2 của làn respin (`0bbfd5ca`, V390) — không viết bản hai (§2 W3).

## 2. Câu hỏi chung

| # | Câu hỏi | Đề xuất | Vì sao / đánh đổi |
|---|---|---|---|
| **W1** | Thứ tự? | **Lân Sinh trọn vẹn** (B–K, bàn giao) rồi **Tây Du** | Prompt; Lân Sinh gọn hơn (lưới cố định) |
| **W2** | Chỗ đặt luật? | `Games.Slots/LanSinh/` (`Games.Slots.LanSinh`), `Games.Slots/TayDu/` — **như Na Tra, Ông Đồ** | Prompt ghi `Games.Slots.Cc30.<Bản>`, nhưng hai bản đang chạy nằm ở `Games.Slots.NaTra`/`.OngDo`; phần chung ở `Games.Slots.Cc30`. Giữ một kiểu trong họ |
| **W3** | Thang 10 mức khoá `a` | **`git merge 0bbfd5ca`** (commit L2 của `origin/game/cc30-respin`, V390, dấu `20261120110000`) vào nhánh làn — cùng SHA nên lúc lead gộp hai làn không xung đột | Lead đã chốt 18/11 cho làn respin: L2 là commit riêng để làn ways và cascade lấy lại. `merge` kéo theo `b8a778df` (chỉ docs respin) — chấp nhận được. Cách khác: `cherry-pick` (SHA khác ⇒ gộp sau có thể trùng sửa) |
| **W4** | RTP | **93,5% tính cả hũ** (hũ tính ở mầm, cộng phần góp), mô phỏng **≥ 20 triệu lượt trả tiền** mỗi bản (Xoshiro256**), báo ± 1σ và tách phần: dòng, miễn phí, thưởng/hũ | Như cả họ (THIET-KE-SLOT-CC30 Q2) |
| **W5** | Bot quay giữ hũ, bot chat, top ảo | **Không** | Như Na Tra (Q5); không cần để client chạy đúng |
| **W6** | Dấu EF | Bắt đầu **`20261120130000`** (sau main `20261120101000` và làn respin `20261120110000`–`112000`); lead đóng dấu lại lúc gộp nếu cần | Prompt cấp `20261112110000` — đã thấp hơn main |

## 3. Lân Sinh Phú Quý: luật và câu hỏi

### 3.1 Luật rút từ nguồn (không phải lựa chọn) — hợp đồng §2

- 10 mức tổng cược 1.000 … 1.000.000, giá xu = tổng / 20, một mức phụ khoá `0` (`bId` `"10"`…`"a0"`); thắng = xu × giá xu.
- 5×4, 1024 cách từ cột 1, mỗi ký hiệu một chuỗi dài nhất; `2`, `3` trả từ 2 cột; **Scatter `A` trả theo cách** như ký hiệu thường (2/5/10 xu).
- Wild `K`, `K1` thay mọi ký hiệu kể cả Scatter; `KS` thay mọi ký hiệu trừ Scatter; Wild chỉ ở cột 2–4. `K` biến hình ⇒ `K1` + cả cột `KS`.
- Dải Vàng: cột phủ trọn một ký hiệu; trong vòng miễn phí, cột 2–4 phủ `KS`.
- Miễn phí: 3/4/5 Scatter liên tiếp từ cột 1 ⇒ 8/12/20 lượt; trong vòng +5.
- Lì Xì Phát Lộc: 12 ô (3 mỗi tầng), mở tới khi một tầng đủ 3 ⇒ nổ hũ tầng đó; trả = hũ + thưởng kèm của **hai** ô trước của tầng đó; thưởng kèm
  mỗi ô GRAND 500 · MAJOR 250 · MINOR 100 · MINI 50 xu. Kích hoạt được ở lượt thường **và** giữa vòng miễn phí (rồi vòng miễn phí chạy tiếp).
- 40 hũ (4 tầng × 10 mức), mầm MINI 1.000 · MINOR 2.000 · MAJOR 10.000 · GRAND 20.000 xu; góp GRAND 0,5% · MAJOR 0,3% · MINOR 0 · MINI 0.
- Thắng lớn do server báo (`bwa`, `wt`).
- Mức Lân theo người × mức cược (`ami`, `amc`) — trạng thái mang sang (`cc30_slot_carry`, có sẵn từ Ông Đồ).

**Số chốt ở bước LB** (dữ liệu `LanSinhOdds.cs`, chỉnh không đổi logic):
- RTP **93,51% ± 0,13%** (20 triệu lượt trả tiền, `LanSinhRtpTests`): cách 55,8 · miễn phí 25,5 · Lì Xì (hũ ở mầm + thưởng kèm) 11,4 · góp hũ 0,8.
- Vòng miễn phí 1 trong ~82 lượt; Lì Xì 1 trong ~1.084 lượt trả tiền; tầng thắng MINI 70 · MINOR 22 · MAJOR 6 · GRAND 2 (LS6).
- Dải Vàng (LS2): lượt thường 3% mỗi lượt, phủ 1/2/3 cột (60/30/10); lượt miễn phí 15%, 1/2/3/4 cột (50/30/15/5); ký hiệu ngựa 10 · túi tím 15 · cam
  20 · thỏi bạc 25 · pháo 30.
- Wild biến hình (LS3): mỗi `K` 15%. Lì Xì (LS4): 0,0845% mỗi ô Wild ở lượt thường, 0,03% ở lượt miễn phí, trần 2%.
- Mức Lân (LS5): ngưỡng 30 / 100 / 250 Wild ⇒ phần lớn thời gian Lân ở mức cao nhất. Chỉ là hình; muốn dàn đều thì nâng `LanSinhOdds.LionLevels`.

### 3.2 Câu hỏi — client không quyết

| # | Câu hỏi | Đề xuất | Vì sao / đánh đổi |
|---|---|---|---|
| **LS1** | Vòng miễn phí: Wild thay Scatter có tính vào 3/4/5 không? | **Có** — đếm đúng chuỗi trả tiền của Scatter (mỗi cột có `A`, `K` hoặc `K1`, liên tiếp từ cột 1) | Ảnh luật cho Wild thay Scatter (LSIMG 1) và client tô dòng Scatter qua `K`, `K1` (`SCATTER_PAYLINES`, LSCFG:203) rồi mới vào vòng (`_playScatterPaylines`). Cách khác: chỉ đếm `A` thật — trọng số chỉnh lại để RTP không đổi |
| **LS2** | Dải Vàng xuất hiện thế nào? | Lượt thường: xác suất nhỏ mỗi lượt, phủ **1–3 cột liền nhau** (vị trí đều), một ký hiệu trả cao `2`…`6`; lượt miễn phí: dày hơn, **1–4 cột**, cột 2–4 thành `KS`. Số chốt ở bước B | Ảnh luật chỉ nói "giá trị trả thưởng cao", "nối dài … cùng 1 loại"; LST có 1, 2, 4 cột, ký hiệu `2`, `3`, `4`, luôn liền nhau |
| **LS3** | Wild biến hình | Mỗi `K` một lần rút độc lập (vài %), lượt thường và miễn phí; `tfw` liệt kê mọi `K` kèm cờ | LST khung 5; "mỗi lượt quay mới luôn có khả năng biến đổi" (LSIMG 1) |
| **LS4** | Lì Xì Phát Lộc kích hoạt | Chỉ khi lưới (sau biến hình, Dải Vàng) **có Wild**; cơ hội tăng theo số ô Wild, có trần; lượt thường và miễn phí; cùng lượt với vào miễn phí được (client chạy thưởng trước) | LSIMG 1; LST khung 7 (4 `KS`). Như Thiên Kiếp của Na Tra (Q8) |
| **LS5** | Mức Lân (`ami`/`amc`) | **Chỉ hình**: mỗi (người, mức cược) giữ số Wild đã thấy từ lần thưởng trước; mức 0/1/2/3 ở 0 / 30 / 100 / 250 Wild; vòng thưởng đưa về 0. **Cơ hội thưởng không phụ thuộc mức** | RTP như nhau dù người chơi mang mức nào ⇒ không có trạng thái "nuôi" để săn bằng cách đổi mức cược. LST: `<đếm>` 8 → 20 → 24 vẫn mức 0. Cách khác: cơ hội tăng theo mức (sống động hơn, nhưng RTP phụ thuộc trạng thái mang sang) |
| **LS6** | Tầng thắng của Lì Xì | **Rút sẵn lúc kích hoạt** (như Thiên Kiếp, Q8): tầng theo trọng số (đề xuất MINI 70 · MINOR 22 · MAJOR 6 · GRAND 2, chốt ở B), rồi một thứ tự mở đồng khả năng trong mọi thứ tự kết thúc đúng ở ô thứ ba của tầng đó; ô nào người chơi bấm cũng nhận giá trị kế. *Làm (soát LK):* "đồng khả năng" theo nghĩa **bàn xáo đều** — mỗi cách xếp cả 12 phong bao mà tầng đó đủ 3 trước là như nhau (như `JackpotPick` của Na Tra); bàn ngắn vì thế ra nhiều hơn bàn dài, như bàn thật. Tiền không đổi: chỉ tầng thắng quyết tiền | Lệnh admin "Lì Xì + tầng" chính xác; gửi lại cùng lệnh ra cùng khung |
| **LS7** | Thắng lớn | `bwa` = `wa` và `wt` khi `wa` ≥ 10 × tổng cược: BIG ≥ 10, MEGA ≥ 20, SUPER ≥ 30; `ed` có `bw:10;20;30`; không tính hũ (lần mở cuối hiện bảng nổ hũ) | Ngưỡng của họ (`Cc30SlotWire.BigWinConfig`); LST 128 × ⇒ SUPER, 6,4 × ⇒ không |
| **LS8** | Lệnh admin (lượt trả tiền kế của một người) | **Lì Xì + tầng** · **Miễn phí 8 / 12 / 20** · **Không trúng gì**; auto thua % chung (rút lại tới khi không dòng, không miễn phí, không thưởng) | Khuôn Na Tra (Q6) |
| **LS9** | `cst` (đổi loại đồng xu) | **Không gửi** | Chỉ hình; vắng thì mọi đồng là xu |
| **LS10** | Lịch sử chơi | Mã **`LS`**; chữ "Vòng miễn phí", "Lì Xì Phát Lộc nổ hũ <tầng>" | Prompt; `LS` chưa ai dùng (`HistoryRounds.cs` `Cc30CodeOf`) |
| **LS11** | Ảnh nạp `momotaro.png` (hợp đồng §2.12) | **Không sửa** trong làn | Người chơi thấy ⇒ đề xuất riêng (`CLAUDE.md` §7) |

## 4. Tây Du: luật và câu hỏi

### 4.1 Luật rút từ nguồn (không phải lựa chọn) — hợp đồng §3

- 6 mức tổng cược 2.000 … 500.000 = 100 × giá xu (20 … 5.000), một mức phụ khoá `0` (`bId` `"10"`…`"60"`); thắng = xu × giá xu. `BetLadder` hiện có đủ
  (6 mức, khoá phụ `0` như Ông Đồ).
- Lượt thường: rút **30 ô** (5 × 6); Kim Đan `K` (cột 2–4) liên tiếp từ cột 2 mở mỗi con một hàng (từ cột kế); R = 3 + số `K` đã đếm (≤ 6); tính tiền trên
  5 × R ô đáy; R = 6 (3 Kim Đan ở cột 2-3-4) ⇒ 8 lượt miễn phí; 3 Hồ Lô `R` (cột 1, 3, 5) ⇒ Tiệc Bàn Đào. Wild thay mọi ký hiệu thường.
- Miễn phí: 8 lượt 5×3, dải không `K`/`R`; Wild giữa (ô 7) có từ đầu, Wild dính giữ tới hết vòng, Wild mới do server đặt; `mul` từ 1, +1 mỗi loại vũ khí
  (`2`–`5`) có chuỗi 5 cột; cuối vòng tổng thắng × `mul`. Không thêm lượt, không hũ.
- Tiệc Bàn Đào: mở tới quả thứ ba cùng tầng (GRAND/MAJOR/MINOR, 3–7 lần) ⇒ trả **cả hũ** tầng đó (không phần thêm); hũ về mầm cùng giao dịch.
- 18 hũ, mầm MINOR 2.500 · MAJOR 10.000 · GRAND 50.000 xu (25 / 100 / 500 × tổng cược); góp MINOR 0,2% · MAJOR 0,5% · GRAND 1% mỗi lượt trả tiền.
- Thắng lớn client tự tính (không `wt`/`bwa`); vào game không cần `eb`, `ed`.

**Số chốt ở bước TB** (dữ liệu `TayDuOdds.cs`, chỉnh không đổi logic):
- RTP **93,41% ± 0,13%** (20 triệu lượt trả tiền, `TayDuRtpTests`): cách 56,6 (51% lượt có thắng) · miễn phí 21,9 · Tiệc Bàn Đào (hũ ở mầm) 13,2 · góp hũ 1,7.
- Hàng 3/4/5/6: 85,0 / 12,0 / 2,2 / 0,75%; miễn phí 1 trong ~133 lượt, trả trung bình 29,2 lần cược, hệ số trung bình 1,33 (×2 ~22%, ×3 ~4%, ×4+ <1%);
  Tiệc Bàn Đào 1 trong ~394 lượt (cùng lượt với miễn phí ~1/8.500); tầng MINOR 80 · MAJOR 17 · GRAND 3 (TD7).
- Ô thường: Kim Cang Trát 4 · Quạt 6 · Tịnh Bình 8 · Thừng 10 · A 15 · K 19 · Q 23 · J 27; ô miễn phí 3 · 5 · 6 · 8 · 14 · 18 · 22 · 24.
- Kim Đan: mỗi cột 2–4 có một con với xác suất 30%, hàng rút đều (TD1); Bonus: mỗi cột 1, 3, 5 có một quả với 25%; Wild mới mỗi lượt miễn phí 41% (TD4).
- TD5: trần "+3 mỗi lượt" không bao giờ cắt — cột 1 chỉ 3 ô và không có Wild ⇒ nhiều nhất 3 vũ khí có chuỗi 5 cột một lượt.

### 4.2 Câu hỏi — client không quyết

| # | Câu hỏi | Đề xuất | Vì sao / đánh đổi |
|---|---|---|---|
| **TD1** | Hai Kim Đan cùng cột? | **Không** ở lượt thường: mỗi cột 2–4 có nhiều nhất một `K` (rút "cột có `K` không" rồi "ở hàng nào") ⇒ 6 hàng ⇔ 3 Kim Đan ở **cả 3 cột 2-3-4** ⇔ vào miễn phí | Luật in đòi "cả 3 cột 2-3-4" (TDIMG 5) mà client "phá lò" với **mọi** lưới 6 hàng (TDST:184-186). Cách khác: cho phép, và mọi lưới 6 hàng đều vào miễn phí (lệch chữ luật) |
| **TD2** | `K` hiện trên lưới mà không mở hàng (cột trước nó không có `K`) có thay ký hiệu khi tính tiền không? | **Có** — mọi `K` trên lưới đang thấy là Wild | Cùng một mã, hình `K` có chữ WILD; TDT chỉ có `K` đã mở hàng. Cách khác: chỉ `K` đã mở hàng mới thay (Kim Đan chưa "nổ" là Scatter thuần) |
| **TD3** | Hàng ẩn của `mx0` (hàng 0–2) | Rút như mọi ô (cùng bảng của cột); `R` lộ ra ở hàng mới mở **có** tính vào 3 Hồ Lô; `K` lộ ra ở hàng mới mở tính như client (ở vùng thấy lúc quét cột đó) | TDIMG 4 "các symbol mới ở hàng mới được thêm vào để tính tổ hợp" |
| **TD4** | Wild dính mới trong miễn phí | Mỗi lượt một lần rút (vài chục %) đặt **một** Wild mới vào ô chưa có Wild ở cột 2–4; số chốt ở B | TDT: ≤ 1 mới mỗi lượt, luôn cột 2–4 |
| **TD5** | Trần `mul` | **Không trần tổng** (luật in không có; prompt "x10" không có nguồn); **mỗi lượt tăng tối đa 3** (client chỉ có `skill1`–`skill3`); hình hệ số có 24 ⇒ thực tế không chạm (8 lượt × 3 = 25 chỉ khi mọi lượt 3 loại vũ khí 5 cột) | Cách khác: trần 10 theo prompt, hoặc 24 theo số hình |
| **TD6** | Tiền vòng miễn phí trả lúc nào | **Một lần ở lượt cuối**: Σ`wa` × `mul` (các lượt giữa không có giao dịch tiền) | Đúng chữ luật "kết thúc … tổng thắng nhân hệ số"; khuôn Luyện Công của Na Tra (Q11). Cách khác: trả `wa` thô từng lượt rồi lượt cuối trả phần (`mul` − 1) — hai đường tiền cho một luật |
| **TD7** | Tầng thắng Tiệc Bàn Đào | **Rút sẵn lúc kích hoạt**: tầng theo trọng số (đề xuất MINOR 80 · MAJOR 17 · GRAND 3, chốt ở B), rồi thứ tự mở đồng khả năng trong mọi thứ tự kết ở quả thứ ba của tầng đó, hai tầng kia ≤ 2 | Như LS6 và Thiên Kiếp (Q8) |
| **TD8** | Cùng lượt có cả Tiệc Bàn Đào và miễn phí | **Cho**: phiên đi `mg`… rồi `fg`… (client chạy đào trước, TDMW:428) | Hai tính năng rút độc lập; chặn thì phải viết luật cấm không có trong ảnh |
| **TD9** | Lệnh admin | **Tiệc Bàn Đào + tầng** · **Đại Náo Thiên Cung** (miễn phí) · **Không trúng gì**; auto thua chung | Khuôn Na Tra (Q6) |
| **TD10** | `JPA` (băng rôn người khác nổ hũ) | **Không làm** trong làn | Một người chơi; cần thì làm cho cả họ sau |
| **TD11** | Nhãn hũ ở sảnh | GRAND mức 1 (mặc định của họ, `Cc30SlotPoolReader.ReadIconPoolsAsync`) | Client không cho biết |
| **TD12** | Mã lịch sử | **`TY`** (`TD` là Trên Dưới) | THIET-KE-SLOT-CC30 Q13 đã đề xuất `TY`; prompt ghi `TD` |

## 5. Lõi họ thêm gì (chỉ thêm, Na Tra và Ông Đồ không đổi một số)

| Thêm | Cho | Chỗ | Kiểm |
|---|---|---|---|
| Thang 10 mức khoá `a` (L2, V390) | Lân Sinh | `git merge 0bbfd5ca` | test của commit đó (`Cc30BetLadderTests`, `Cc30SlotFrameTests`, `Cc30SlotSchemaTests`, `LiveMigrationTests`) + Na Tra, Ông Đồ xanh không sửa |
| `WaysTable`: chuỗi **2 cột** trả tiền; **nhiều Wild**, mỗi ký hiệu một tập Wild thay nó | Lân Sinh | `Games.Slots/Cc30/Ways.cs`: thêm hàm dựng nhận xu 2/3/4/5 cột và một `Read` nhận tập Wild theo ký hiệu; `Read(cells, rows, wild)` cũ giữ nguyên chữ ký, gọi sang | bài mới `Cc30WaysTests`; `NaTra*Tests`, `OngDo*Tests` xanh không sửa (chạy cùng lớp trên `origin/main` và nhánh) |
| **Không đổi** cho lưới 5 × R của Tây Du | Tây Du | — `Read(cells, rows, wild)` đã nhận `rows` mỗi lần gọi | bài Tây Du gọi với R = 3…6 |
| REST chi tiết trả **nhiều bước** một lần | Tây Du | `ICc30SlotFrames`: phương thức mặc định `HistoryDetails(record, from, size, userId)` gọi `HistoryStep` (Na Tra, Ông Đồ giữ nguyên hành vi); `Cc30SlotRest` gọi nó | bài REST Na Tra/Ông Đồ xanh không sửa; bài Tây Du `size=20` |

Không đổi: kho phiên `Cc30SlotSessionStore`, cổng cc30, đối soát (6 kiểm của họ chạy theo bước, không theo bản), nén V281, chơi thử (`Cc30SlotTrial` chạy luật
của bản), hàm admin (đều nhận `p_game_id`, V282:47-186).

## 6. Lược đồ

- **V400** (Lân Sinh): 40 dòng `game.cc30_slot_pool` (330 × mức 1–10 × tầng 1–4: mầm, `contribution_bp`); `game.game_switch` 330 **đóng**;
  `game.session_game` 330. Cần V390 (mức 10) trước. `ck_cc30_slot_force_kind` đã cho 1–99 (V280:267) ⇒ không đổi. Dấu EF `20261120130000`.
- **V401** (Tây Du): 18 dòng hũ (412 × mức 1–6 × tầng 2–4); công tắc 412 **đóng**; `session_game` 412. Dấu EF `20261120150000` (viết với `20261120140000`; đóng dấu lại lúc bàn giao vì V393 Frankenstein lên main trước với đúng dấu đó).
- Không bảng mới, không loại tài khoản mới, không hàm định nghĩa mới. Hai migration theo khuôn V283 (Ông Đồ).

## 7. Plan

Làn `H:/game-cc30-ways`, nhánh `game/cc30-ways` (đẩy `origin game/cc30-ways`, không bao giờ `main`). V400–V409, AK 67, RK 25. Test có DB trên `C:\pg-test`
(cổng 55433, chuỗi kết nối chỉ trong biến môi trường), **chỉ lớp của phần đổi, từng lệnh một**; không chạy trọn bộ, không CI VPS. Mỗi bước xong:
`NHAT-KY.md`, thuật ngữ vào `CLAUDE.md`, commit, đẩy.

### 7.1 Lõi (trước Lân Sinh)

| Bước | Việc | Verify (hiện vật) | Đột biến |
|---|---|---|---|
| **W0** | `git merge 0bbfd5ca` (L2) | build cả solution; lớp test của commit đó xanh; `NaTra*`, `OngDo*` xanh | — (đã đột biến ở làn respin: M26, M29) |
| **W1** | `WaysTable`: 2 cột + tập Wild theo ký hiệu | bài mới (Scatter qua `K`/`K1` không qua `KS`, ngựa 2 cột, chuỗi dừng ở cột trống); `NaTra*`, `OngDo*` xanh trên nhánh **và** `origin/main` | W-M1 `KS` thay Scatter ⇒ đỏ · W-M2 bỏ trả 2 cột ⇒ đỏ |

### 7.2 Lân Sinh (330)

| Bước | Việc | Verify (hiện vật) | Đột biến |
|---|---|---|---|
| **LB** | Luật `Games.Slots/LanSinh/`: cuộn thường/miễn phí, Dải Vàng, Wild biến hình, miễn phí 8/12/20 (+5), Lì Xì rút sẵn, mức Lân (mang sang), hũ | **LST 16 khung tái hiện từng số** (`pl`, `wa`, `fa`, `wat`, `fg`/`fRe`/`fta`, `gsi`, `tfw`, `mx0`, `ami`, `lreu`/`lrea`/`lwb`/`bic`/`bpRe`, `jp`); RTP 93,5% ± 1σ trên ≥ 20 triệu lượt, tách dòng / miễn phí / Lì Xì / góp hũ; tần suất từng tính năng và tầng hũ; `GameRulesPurityTests` | L-M1 ô thứ ba cộng thưởng kèm ⇒ đỏ · L-M2 thưởng kèm tính cả tầng thua ⇒ đỏ · L-M3 `+5` thành `+8` ⇒ đỏ |
| **LC** | V400 | `LiveMigrationTests`, `GameSwitchTests` (đếm +1), `GameStatusCoverageTests`, `Cc30SlotSchemaTests` (40 hũ khớp `LanSinhGame.Jackpots`) | — |
| **LD** | Kho phiên với Lân Sinh (không sửa kho) | trên PG thật: lượt trả tiền → miễn phí → Lì Xì giữa vòng → miễn phí tiếp; nổ hũ trả hũ + thưởng kèm (nhà cái trả `Boost`), hũ về mầm; mức Lân mang sang mức cược; gửi lại cùng `cId`; đối soát sạch | L-M4 `Boost` vào hũ thay nhà cái ⇒ đối soát đỏ |
| **LE** | Khung `LanSinhFrames` + đăng ký `Cc30SlotHosting`, `Cc30Slots.All` | khung vàng từ LST (khoá ngắn, `mx0` một/hai chuỗi, `pl` 4 số lẻ, `ed` có `bw:` và `amc:` đủ 10 mức, `jp` 40 khoá); socket thật: `jg`, `ng`, `fg`, `mg`, `glt`, công tắc đóng; khung > 60 thì giãn 200 ms | L-M5 gửi `levelJP` thay `ami` ⇒ đỏ · L-M6 `amc` thiếu mức `a` ⇒ đỏ |
| **LF** | Chơi thử (họ có sẵn) | `ngt`/`fgt`/`mgt` đúng hình LST, 40 hũ ảo; không dòng DB | — |
| **LG** | Lịch sử chơi (`LS`, chữ), đối soát, nén | phiên Lân Sinh qua 6 kiểm của họ sạch; nén giữ số dư; dòng lịch sử | — |
| **LH** | REST (`gsi`, `lreu` trong `metaDataDetail`, tab thưởng) | gọi đường thật trên PG | — |
| **LI** | Admin: `Cc30SlotPanel.tsx` (mục 330: 10 mức, 4 tầng, lệnh LS8), `AutoLose.tsx` (`CC30_IDS` + 330), `Fits` | `AdminDefinerTests`; lệnh áp đúng một lượt; `tsc --noEmit`, `vite build`; gọi endpoint thật | — |
| **LJ** | Client thật: `e2e/lansinh-local.mjs` + `lansinh-flow.mjs` (khuôn Ông Đồ) — lượt thường, miễn phí, Lì Xì, nối lại giữa vòng, lệnh admin | ảnh màn hình + đối soát sạch + số dư khớp từng lượt | — |
| **LK** | Soát đối kháng 1 vòng (vòng 2 chỉ khi có lỗi cao về tiền); `HUONG-DAN-THU-LAN-SINH.md`; gộp `origin/main`; build cả solution; test làn; đẩy; SendMessage "Prompt Game" | biên bản trong `NHAT-KY`; tin bàn giao | — |

### 7.3 Tây Du (412) — sau khi Lân Sinh bàn giao

| Bước | Việc | Verify (hiện vật) | Đột biến |
|---|---|---|---|
| **TW** | REST chi tiết nhiều bước (§5) | REST Na Tra/Ông Đồ xanh không sửa | — |
| **TB** | Luật `Games.Slots/TayDu/`: 30 ô, mở hàng đúng thuật toán client, miễn phí Wild dính + `mul`, Tiệc Bàn Đào rút sẵn, hũ | **TDT 3 phiên tái hiện từng số** (`mx` = đáy `mx0`, R, `pl`, `fa` cuối × `mul`, `bMx`, `symV`, `jp`); mô phỏng thuật toán mở hàng của client trên mọi lưới rút được ⇒ cùng R; RTP 93,5% ± 1σ trên ≥ 20 triệu lượt | T-M1 không dừng ở cột trống ⇒ đỏ · T-M2 `mul` nhân từng lượt ⇒ đỏ · T-M3 trả thêm ngoài hũ ⇒ đỏ |
| **TC** | V401 | như LC (18 hũ) | — |
| **TD** | Kho phiên với Tây Du | lượt cuối miễn phí trả Σ × `mul` trong một giao dịch, lượt giữa không giao dịch; đào nổ trả cả hũ; đối soát sạch | T-M4 lượt giữa ghi tiền ⇒ đối soát đỏ |
| **TE** | Khung `TayDuFrames` + đăng ký | khung vàng từ TDT (`mx0` 30, `mx` 5 × R, `symV`, `bMx`, `jp[0]`, `mul`, ô 7 và mọi Wild cũ có trong `mx` miễn phí); socket thật | T-M5 bỏ Wild cũ khỏi `mx` miễn phí ⇒ đỏ |
| **TF–TK** | Chơi thử (3 phiên phát lại), lịch sử `TY`, REST (`paylines` chuỗi, `mode`, `size=20`), admin (mục 412: 6 mức, 3 tầng, lệnh TD9), client thật (`e2e/taydu-*.mjs`, màn dọc), soát, `HUONG-DAN-THU-TAY-DU.md`, bàn giao | như LF–LK | — |

Đột biến tổng cộng ≤ 12 lần chạy có tiền (L-M1…4, T-M1…4 cùng W-M1, W-M2 và hai đột biến khung); mỗi phép ghi trong commit và `NHAT-KY`.

## 8. Tệp dùng chung (chỉ thêm dòng của làn)

`CLAUDE.md` (thuật ngữ), `Games.Slots/Cc30/Cc30Slot.cs` (`Cc30Slots.All`), `Games.Slots/Cc30/Ways.cs` (W1), `Platform.GameHost/Games/Slots/Cc30/Cc30SlotHosting.cs`,
`ICc30SlotFrames.cs` + `Cc30SlotRest.cs` (TW), `Platform.Infrastructure/Lobby/HistoryRounds.cs` (`Cc30CodeOf`, `Cc30Result`), `GameSwitchTests`,
`GameStatusCoverageTests`, `LiveMigrationTests`, `Cc30SlotSchemaTests`, `Platform.Admin/web/src/Cc30SlotPanel.tsx` (`VERSIONS`), `AutoLose.tsx`
(`CC30`, `CC30_IDS`), `docs/README.md`, `docs/NHAT-KY.md`. Không dự kiến: `Dockerfile`, `Platform.slnx`, csproj, `compose.yml`, `Caddyfile`,
`LedgerPrimitives` (AK/RK dùng chung), nén. `python -B tools/test_service_tags.py` vẫn chạy ở bước K.

- **Không thêm** `HistoryWords.RoundCode`/`JackpotGate` dù prompt dặn: hũ họ cc30 nổ trong giao dịch của bước, không qua `jackpot_pop` (THIET-KE-SLOT-CC30 §10).
- **Không gửi bảng trả trong khung vào game** dù prompt dặn: client không đọc ô nào như thế (`_joinGameSuccess`, DIR:314-340 chỉ đọc `mBet`, `eBet`,
  `metaDataUser`, `eData`, `ec`, `jackpotInfo`); bảng trả nằm ở luật và trang admin. Gửi khoá client không đọc là tự vẽ thêm (`CLAUDE.md` §5).

## 9. Rủi ro

- Lõi dùng chung với làn respin (L2) và cascade: lấy L2 bằng `merge` cùng SHA; `WaysTable` chỉ thêm, chữ ký cũ không đổi. Làn cascade cần `WaysTable` 1024
  cố định — phần thêm không đổi hành vi đó.
- RTP của Lân Sinh có nhiều núm cùng lúc (Dải Vàng, biến hình, Lì Xì theo số Wild) ⇒ bước LB là phần nặng nhất; trọng số là dữ liệu, chỉnh không đổi logic.
- Tây Du: lệch thuật toán mở hàng với client là hoạt cảnh vỡ — TB kiểm bằng chép thuật toán client sang bài test và so trên mọi lưới rút.
- Dấu EF: main và các làn khác có thể vượt `20261120140000` trước khi gộp ⇒ đóng dấu lại lúc bàn giao.
- Bundle Tây Du màn dọc: e2e phải mở đúng hướng (`GameInfo.ts:58`).
