# Thiết kế và plan — làn respin của họ slot cc30: Bí Ngô Ma Quái (429), Frankenstein (433), Momotaro (432)

Ngày: 2026-11-12 · Trạng thái: 🟢 HIỆN HÀNH — cách server chạy ba bản slot cc30 có lệnh quay lại (`rg`), phần lõi họ phải thêm, các câu hỏi
chờ chủ dự án chốt và plan từng bước có tiêu chí verify. **Chủ dự án duyệt 2026-11-18 ("Duyệt thiết kế"): mọi câu §3 theo cột
"Đề xuất", kể cả FK5 (vá client `LINE_NUMBER`).**

Hợp đồng dây (có `file:dòng`): [`HOP-DONG-SLOT-CC30-RESPIN.md`](HOP-DONG-SLOT-CC30-RESPIN.md). Họ slot cc30 (Na Tra, Ông Đồ — khung chung, đường
tiền, phiên, hũ, đối soát, nén, admin): [`HOP-DONG-SLOT-CC30.md`](HOP-DONG-SLOT-CC30.md), [`THIET-KE-SLOT-CC30.md`](THIET-KE-SLOT-CC30.md) — **không
đổi**, chỉ thêm. Chính sách can thiệp: [`TINH-NANG-CHO-PHEP.md`](TINH-NANG-CHO-PHEP.md).

Mục lục: 1 Tóm tắt · 2 Prompt và nguồn · 3 Câu hỏi chờ chốt · 4 Lõi họ thêm gì · 5 Đường tiền · 6 Lược đồ · 7 Bí Ngô · 8 Frankenstein ·
9 Momotaro · 10 Plan · 11 Tệp dùng chung, phối hợp với lead · 12 Ngoài phạm vi, rủi ro

## 1. Tóm tắt

- Ba bản dùng **phong bì, phiên (`id`, `v`), chống trùng, đồng hồ chờ, lỗi, ví, sổ cái, hũ** của họ đã LIVE (Na Tra, Ông Đồ). Đường tiền không
  đổi: không ký quỹ, mỗi bước có tiền một giao dịch sổ cái `cc30slot:<phiên>:<v>`, chuyển phiên bản bằng cập nhật có điều kiện.
- Cả ba gửi **`rg`** (respin, thân rỗng) như một **bước sau** của phiên — nhưng mỗi bản một nghĩa: Bí Ngô quay lại với Wild dính ở lượt thường;
  Momotaro (Chó) vẽ lại cả lưới trừ Wild Momotaro / Quỷ Binh / Quỷ Vương, ở cả lượt thường lẫn miễn phí; Frankenstein ("Tiếp Năng Lượng") chỉ
  trong vòng miễn phí: ≥ 5 Pin Mini ⇒ quay lại với Pin dính, hết chuỗi trả Tiền Thưởng theo số Pin.
  ⇒ lõi chỉ thêm **một loại bước** (`PlayCommand.Respin`); bản nào quyết bước đó làm gì, như `fg` hiện nay.
- 🔴 **Prompt mô tả sai cả ba bản** (§2): không bản nào là 5×4 / 1024 cách / 4 hũ / TopUp. Cả ba là **dòng cố định** (15, 20, 25 dòng), **một hũ
  GRAND × 10 mức**, thang cược 10 mức với khoá thứ 10 là chữ **`a`**. Thiết kế này theo nguồn (CLAUDE.md §5: mã nguồn thắng).
- Lõi họ phải thêm 4 thứ (§4): bước `rg`; thang 10 mức khoá `a`; bộ đọc **dòng** cho lưới bất kỳ (lõi chỉ có 243 cách); `wt`/`bwa` thắng lớn do server
  tính (hai bản đọc từ server, Na Tra tự tính). Trạng thái mang sang theo mức cược (mặt trăng Bí Ngô, thanh quỷ Momotaro) dùng `cc30_slot_carry`
  có sẵn của Ông Đồ.

## 2. Prompt và nguồn

| Prompt | Bí Ngô (nguồn) | Frankenstein (nguồn) | Momotaro (nguồn) |
|---|---|---|---|
| reel 5×4, 1024 ways | 5×3, **15 dòng** | 5×3, **20 dòng** | **6×4, 25 dòng** |
| TopUp / Resurrect, thanh năng lượng | không có; **Tiến Trình Mặt Trăng** 5 mốc theo mức ⇒ 8 lượt miễn phí | không có; "thanh pin" hai bên là **bảng Tiền Thưởng** (6–14 Pin ⇒ ×5…×500 tổng cược) | không có; **thanh diệt Quỷ Binh** 10 nấc theo mức ⇒ 5 lượt đánh Quỷ Vương |
| Respin "khi Wild xuất hiện, cuộn chứa nó khoá" | gần đúng: Wild mới ⇒ quay lại, **mọi Wild dính** (theo ô, không theo cuộn) | sai: **Pin Mini** dính, chỉ trong miễn phí, ≥ 5 Pin | **sai**: Chó ⇒ vẽ lại cả lưới trừ `K`/`R4`/`JP` |
| "Thanh năng lượng đủ ngưỡng ⇒ nổ hũ" | **sai**: hũ nổ khi vòng miễn phí phủ kín 15 Wild | gần đúng: **15 ô Pin** trong một lượt ⇒ GRAND (cả lượt thường) | **sai**: hũ nổ khi hạ Quỷ Vương trong miễn phí |
| 4 hũ Mini/Minor/Major/Grand | **1 GRAND** × 10 mức | **1 GRAND** × 10 mức | **1 GRAND** × 10 mức |
| Hoa chọn 1 trong 5 kiểu / 4 Scatter chọn kiểu | không có màn chọn, không `fo` | không có; Pin Mega 2×2 **đủ** ⇒ 10 lượt | không có Scatter, không `fo` |
| Tệp script `TopUpDirector…`, `FreePickFlower…`, `ResurrectDirector…` | không tồn tại | không tồn tại (chỉ `NormalGame*`, `FreeGame*`) | không tồn tại (grep `resurrect` toàn client: 0) |
| TDATA `scripts/tutorialData/…VND.json` | 🔴 `scripts/tutorial/TutorialData9801.json` | 🔴 `scripts/TutorialData9765.json` | đúng (`…VND.json`, scene trỏ uuid) |
| Dựng `.effect` từ `H:\go88_reverse\cc30-…` | không thiếu effect | `go88_reverse` **không có** bundle này (VA-CLIENT #33 "Còn lại") | như Frankenstein |
| slotlib: `nm` khung, `fm` miễn phí, `jud` nổ hũ, `pt` bảng trả | — | sai cả bốn: `nm` = chế độ kế, `fm` = đường chế độ, `jud` = sự kiện cập nhật số hũ, `pt` = bảng đổi khoá | — |

Bằng chứng từng dòng: hợp đồng §2.1, §3.0, §4.0.1.

## 3. Câu hỏi chờ chốt

Can thiệp (lệnh admin, auto thua, hũ) là hợp lệ — chỉ hỏi cách làm. Cột "Đề xuất" là thứ làn sẽ làm nếu chủ dự án duyệt nguyên.

### 3.1 Chung ba bản

| # | Câu hỏi | Đề xuất | Vì sao / đánh đổi |
|---|---|---|---|
| **R1** | Làm theo nguồn hay theo prompt? | **Theo nguồn** (client + ảnh luật + bản ghi khung thật), như mọi bản trước | Prompt mô tả cơ chế client không có (TopUp, 4 hũ, 1024 cách, màn chọn hoa) — làm theo đó thì client không chạy |
| **R2** | RTP? | **~93,5% tính cả hũ** mỗi bản, như cả họ; đo bằng mô phỏng **≥ 20 triệu lượt trả tiền** mỗi bản (xoshiro, Release), báo ± 1σ, tách phần dòng / respin / miễn phí / hũ, tần suất mỗi tính năng | Respin chuỗi, tiến trình mang sang, Wild dính không tính chính xác dễ như 243 cách; mô phỏng là cách đo, phần lượt thường không tính năng tính chính xác để soát mô phỏng |
| **R3** | Hũ? | **Một GRAND mỗi mức × 10 mức**, tiền thật trong sổ (bảng `game.cc30_slot_pool`, kiểu tài khoản 67 có sẵn); **mầm = mầm chơi thử của client**, **góp 1% tổng cược** (cả hai đọc ra từ `trialJpl` của bản ghi); nổ trả cả hũ, nhà cái đưa về mầm cùng giao dịch; nhãn sảnh = GRAND mức 1 như Na Tra | Bí Ngô: mầm 10.000 × cược dòng (= 666,7 × tổng cược); Frankenstein: 750 × tổng cược; Momotaro: 800 × tổng cược. Góp 1% khớp cả hai bản ghi. Mầm lớn (Momotaro mức `a`: 800 triệu) — muốn nhẹ hơn thì bớt mức cao (server gửi `mb`) |
| **R4** | Bot quay giữ hũ (khuôn Mini Slot V175)? | **Không trong làn này** (như Q5 của Na Tra); làm sau nếu muốn | Không cần để client chạy đúng; 30 hũ thêm |
| **R5** | Trang admin? | Khối "Slot cc30" ở trang Mini Slot thêm 3 bản (`Cc30SlotPanel.tsx` `VERSIONS`): hũ, đang chơi, lãi lỗ, người chơi, **lệnh lượt trả tiền kế** (kiểu riêng mỗi bản, §7–§9); auto thua % ở mục **Auto thua** (`AutoLose.tsx` `CC30_IDS`), không ô auto thua trên trang chỉnh cầu | Hàm đặt lệnh / bảng / auto thua của họ dùng chung (V282) |
| **R6** | Chơi thử, phiên bỏ dở, lịch sử? | Như Na Tra Q7, Q12, Q13: chơi thử trong bộ nhớ socket (thêm `rgt`); phiên dở giữ trong DB, vào lại client tự chạy tiếp (kể cả respin dở: client tự gửi lại `rg`); popup "Lịch sử chơi" mã **`BN`**, **`FK`**, **`MM`**; REST lịch sử trong game có tab "Respin" | Mã hai chữ theo prompt, chưa ai dùng |
| **R7** | Thắng lớn (`wt`, `bwa`) | Server gửi ở khung có tiền ≥ ngưỡng: `bw:20;50;80` ⇒ `BIG` / `MEGA` / `SUPER` (mặc định của client r011 `DataStore.ts:48`); khung kết thúc respin tính trên **tiền lượt gốc + chuỗi respin** (Momotaro; Frankenstein `cfa`) như bản ghi | Cả ba chỉ hiện thắng lớn khi server gửi; ba bản ghi khớp ngưỡng đó (10×, 12,2× không gửi; 20–39× BIG; 54,6×, 56× MEGA; ≥ 113× SUPER) |
| **R8** | Tài liệu: một cặp tệp riêng `…-RESPIN` (prompt) hay thêm vào `HOP-DONG-SLOT-CC30.md` / `THIET-KE-SLOT-CC30.md` (quy ước A.2: một game hai tệp)? | **Cặp riêng như prompt** (hai làn ways, cascade cùng sửa tệp chung một lúc ⇒ xung đột gộp); tệp chung thêm §17–§19 **trỏ** về đây và sửa ba mục khảo sát §15.5, §15.7, §15.8 cho khớp nguồn | Làn sau cùng có thể gộp lại thành một cặp |

### 3.2 Bí Ngô (429)

| # | Câu hỏi | Đề xuất | Vì sao / đánh đổi |
|---|---|---|---|
| **BN1** | Respin kéo dài thế nào? | **Chuỗi**: lượt trả tiền có Wild ⇒ respin; mỗi respin có **Wild mới** (rơi hoặc lan) ⇒ thêm một respin; hết khi không có Wild mới hoặc kín 15 ô. Mọi Wild đã có dính; mỗi lần quay tối đa 1 Wild **mới rơi** mỗi cột | BNIMG 1 "ma trận xuất hiện thêm Wild ⇒ nhận thêm 1 lượt quay; ở lượt đó tất cả Wild được Sticky". Cách khác: đúng một respin mỗi lượt trả tiền — client chịu cả hai |
| **BN2** | Mỗi bước trả gì? | **Mỗi bước trả dòng của chính nó** (`wa`), cộng dồn `wat`; Wild dính góp vào dòng của mọi bước sau | Client nháy dòng ở mỗi khung kết quả (`MainGameWriter9801.ts:187`), như vòng miễn phí của bản ghi |
| **BN3** | Wild lan ở lượt thường / respin ("có khả năng")? | Mỗi ký hiệu cao kề một Wild **có 35%** thành Wild mới (một lượt quét từ các Wild có trước khi lan, không lan nối tiếp); **vòng miễn phí luôn lan** (bản ghi khớp 6/6 lần) | Số là dữ liệu, chốt ở bước B theo RTP |
| **BN4** | Hệ số Wild (`K-2`, `K-3`)? | Chỉ **Wild lan** mới có thể mang ×2 / ×3 (bản ghi: 3/10 Wild lan, 0 Wild rơi); ở **cả** lượt thường và miễn phí; hệ số một dòng = **tổng** hệ số các Wild trong tổ hợp, tối thiểu 1 (bản ghi khớp) | Cách khác: chỉ trong miễn phí (bản ghi chỉ có miễn phí). Client đọc `K-n` ở mọi chế độ (`DataStore9801.ts:140-148`) |
| **BN5** | Scatter và mặt trăng? | Scatter chỉ ở bước lượt thường (lượt trả tiền **và** respin), tối đa 2 trên ma trận, tối đa 1 mỗi cột; mỗi Scatter rút có đẩy mặt trăng không (`A-1` / `A`); mặt trăng 0…4 theo **(người, mức cược)**, đủ 4 ⇒ **8 lượt miễn phí ở khung cuối của chuỗi respin**, mức đó về 0; đẩy quá 4 bỏ phần thừa | BNIMG 2; client vào miễn phí chỉ khi khung không còn respin (`MainGameWriter9801.ts:188-191`) |
| **BN6** | Vòng miễn phí? | 8 lượt; bắt đầu lưới trống Wild (Wild lượt thường không mang sang); Wild dính tới hết vòng; cột **mới** đủ 3 Wild ⇒ +2 (mỗi cột một lần); 15 Wild ⇒ nổ GRAND, vòng kết thúc ngay; không Scatter | BNIMG 3, 4; bản ghi khớp từng số |
| **BN7** | Lệnh admin (lượt trả tiền kế của một người)? | **Respin** (lượt rơi Wild ⇒ vào chuỗi) · **Vào miễn phí** (mỗi lượt kế của mức đó đặt 2 Scatter `A-1` tới khi đủ mặt trăng — mặt trăng người chơi đang thấy không bị sửa, tối đa 2 lượt; lệnh chờ như Ông Đồ) · **Vào miễn phí + GRAND** (vòng phủ kín ở một lượt rút ngẫu nhiên) · **Không trúng gì**. Auto thua: rút lại tới khi không dòng, không Wild, không Scatter đẩy trăng | Khuôn OD6 cách A: không đổi điều người chơi đã thấy |

### 3.3 Frankenstein (433)

| # | Câu hỏi | Đề xuất | Vì sao / đánh đổi |
|---|---|---|---|
| **FK1** | Respin "Tiếp Năng Lượng"? | Chỉ trong miễn phí: lượt `fg` có **≥ 5 Pin Mini** ⇒ respin; mỗi respin quay lại **mọi ô không phải Pin** (Pin dính); có ≥ 1 Pin mới ⇒ thêm một respin; không có ⇒ hết chuỗi, trả **Tiền Thưởng** theo số ô Pin cuối; 15 ô Pin ⇒ GRAND, chuỗi dừng. Respin **không tốn lượt miễn phí** | FRIMG Info_3, Info_4; bản ghi 3 chuỗi khớp từng ô (`rSi`, `nIr`, `rRe`, `rta`) |
| **FK2** | Bước respin có trả dòng trên lưới mới không? | **Không** — bước respin chỉ trả Tiền Thưởng / hũ ở bước cuối chuỗi | Bản ghi: 7 khung respin không có `pl`; luật in "không có Pin mới thì trả thưởng dựa vào ma trận hiện tại" nói về Pin. Client đọc được `pl` ở khung respin nếu muốn trả |
| **FK3** | Lượt thường? | Dòng (20 dòng, Wild thay mọi thứ trừ Pin, hoà chuỗi Wild ⇔ ký hiệu ⇒ báo ký hiệu như bản ghi) + **Tiền Thưởng** khi ≥ 6 ô Pin (Mega đủ 4 ô, nửa Mega 2 ô — đếm ô như client): ×5 ×10 ×20 ×30 ×50 ×100 ×200 ×300 ×500 tổng cược; **15 ô ⇒ GRAND**; Mega **đủ** ⇒ 10 lượt miễn phí — Tiền Thưởng và miễn phí trả được cùng lượt; hai Mega đủ vẫn 10 lượt | FRIMG Info_1–3, 5; client xử lý cả hai trong một khung (`NormalGameWriter9765.ts:23-86, 139-158`) |
| **FK4** | Vòng miễn phí? | 10 lượt, không Pin Mega, không trúng lại; hũ nổ trong respin **không** kết thúc vòng (bản ghi: `fg` tiếp sau lần nổ) | FRIMG Info_3; bản ghi khung 12 → 13 |
| **FK5** | Vá client `LINE_NUMBER 25` (bảng chọn cược hiện giá xu = tổng / 25, ví dụ 400 thay vì 500)? | **Vá** 25 → 20 (`GameConfig97652.ts:26`) cùng đợt vá 7 effect thiếu — người chơi thấy giá xu đúng như ảnh luật | Người chơi **thấy** ⇒ cần duyệt (CLAUDE.md §7). Không vá: tổng cược vẫn đúng, chỉ cột giá xu sai |
| **FK6** | Lệnh admin? | **Vào miễn phí** (Mega đủ) · **Tiền Thưởng** (số Pin chọn 6–14, lượt thường) · **Vào miễn phí + GRAND** (một chuỗi respin trong vòng đi tới 15 Pin) · **Không trúng gì**; auto thua: rút lại tới khi không dòng, < 6 Pin, không Mega đủ | Khuôn BN7 |

### 3.4 Momotaro (432)

| # | Câu hỏi | Đề xuất | Vì sao / đánh đổi |
|---|---|---|---|
| **MO1** | Respin Chó? | Chó (`R1`, hoặc `K1` khi có `K`) ⇒ `rRe 1` ⇒ respin vẽ lại **mọi ô trừ `K`, `R4`, `JP`**; lưới respin **không có Chó** ⇒ không chuỗi; kỹ năng các nhân vật khác vẫn chạy trong respin; respin không tốn lượt miễn phí | MOIMG 1, bản ghi khung 3 → 4 (`rRe 1` ⇒ `s 8 ss 82`). Chuỗi: client chịu được, luật chưa có nguồn ⇒ chọn đơn giản |
| **MO2** | Kỹ năng nhân vật? | `K` chém Quỷ Binh chữ thập; có `K` thì Chó / Khỉ / Trĩ thành Wild (`K1`–`K3`) và kỹ năng nâng cấp; **Khỉ** đổi các ô trong tầm (2×3; `K2` 3×3) thành một loại rút (đào / giáp), mỗi ô một lần rút (`K2` đổi hết); **Trĩ** ×2 một hàng (`K3` ×5 hai hàng); hệ số dòng = Σ hệ số ô trong tổ hợp + hệ số Quỷ Vương nếu tổ hợp có `JP`, tối thiểu 1 | MOIMG 1, 3; bản ghi khớp 98/98 dòng. Chọn ô / loại của Khỉ, hướng và hàng thứ hai của Trĩ: chưa có nguồn — rút đều |
| **MO3** | Thanh diệt quỷ? | 10 nấc theo **(người, mức cược)**; mỗi Quỷ Binh bị diệt +1 (mọi nhân vật); đủ 10 ⇒ **5 lượt miễn phí ở khung cuối của lượt thường** (sau respin nếu có), mức đó về 0; diệt vượt bỏ phần thừa; Quỷ Binh lượt thường không dính | MOIMG 2; `OniProgress9812.ts:47-55` kẹp ở trần |
| **MO4** | Vòng đánh Quỷ Vương? | 5 lượt; Quỷ Vương 2×2 máu 10, Wild ×2 (máu 10–6) / ×5 (5–3) / ×10 (2–0); mỗi lượt `fg` nhảy tới chỗ rút đều (trong lưới, không đè Quỷ Binh dính); máu < 6 ⇒ triệu hồi 1–2 Quỷ Binh dính mỗi lượt; máu xuống ≤ 5 và ≤ 2 ⇒ +3 lượt (mỗi mốc một lần); sát thương như bản ghi (`K` 1 nếu kề, Khỉ 1 nếu trong tầm, Trĩ = số hàng cắt qua); **máu 0 ⇒ nổ GRAND, kết thúc ngay** | MOIMG 3; bản ghi khung 1–8 khớp |
| **MO5** | Lệnh admin? | **Chó** (lượt có Chó ⇒ respin) · **Vào miễn phí** (đặt Quỷ Binh + Momotaro đủ diệt tới đầy thanh, tối đa vài lượt, lệnh chờ) · **Vào miễn phí + GRAND** (vòng hạ Quỷ Vương ở một lượt rút) · **Không trúng gì**; auto thua như Bí Ngô | Như BN7 |

## 4. Lõi họ thêm gì (tầng họ, không ghi gid; Na Tra, Ông Đồ không đổi hành vi — test có sẵn xanh không sửa)

| # | Thêm | Ở đâu | Vì sao |
|---|---|---|---|
| **L1** | `PlayCommand.Respin = 5` (`rg`), chơi thử `rgt` | `Games.Slots/Cc30/Cc30Slot.cs` (enum); `Platform.Protocol/Slots/Cc30SlotWire.cs` (`Respin`, `TrialRespin`); `Cc30SlotGame.HandleAsync` (hai nhánh); `Cc30SlotSessionStore.AdvanceAsync` (thêm vào danh sách bước sau, dòng 168); `Cc30SlotTrial`; V390 nới `ck_cc30_slot_session_next` (`IN (2, 3, 4, 5)`) và `ck_cc30_slot_step_command` (`BETWEEN 1 AND 5`) | Ba bản gửi `rg` (`gameStateSlot.ts:319, 998-1006`). Bước respin đi đúng đường của `fg`: có thể trả tiền, có thể nổ hũ (Momotaro hạ Quỷ Vương trong respin), không bao giờ góp hũ, không bao giờ mở phiên. Na Tra / Ông Đồ: `Advance(…, Respin, …)` trả null ⇒ `OutOfTurn` |
| **L2** | Thang **10 mức**, khoá thứ 10 = `a` | `BetLadder` (tối đa 10 mức hệ số; `KeyOf(level)`: `'1'…'9'`, `'a'`; `Of(betId)` đọc `a`); `CoinBet.Id`; `Cc30SlotFrame.Ladder` / `PoolKey`; `Cc30SlotRecords.cs:76`; V390 nới `bet_level BETWEEN 1 AND 10` ở `cc30_slot_pool`, `cc30_slot_session`, `cc30_slot_carry` | Client lấy **ký tự đầu** làm khoá (`Director.ts:404-416`): `"10;…"` sẽ đè mức 1; khoá hũ `"9801_a_GRAND"`. 🔴 Làn ways (Lân Sinh 330, cũng 10 mức) cần đúng thứ này — xem §11 |
| **L3** | Bộ đọc **dòng** cho lưới cột × hàng bất kỳ | `Games.Slots/Cc30/PayLines.cs` (thuần): dòng = hàng của từng cột; mỗi dòng đọc từ cột 1 sang phải, ký hiệu hay Wild, trả **tổ hợp có tiền cao nhất** (Wild riêng có bảng của nó), trả về (dòng, ký hiệu, số ô, bội số bảng, các ô của tổ hợp) — bản tự nhân hệ số từ các ô đó | Lõi chỉ có `WaysTable` (243 cách, 5 cuộn); `LinePays` của Slot lớn đọc lưới theo hàng, 3 hàng, không cho biết ô nào của tổ hợp. Ba bản đều là dòng, mỗi bản một cách nhân hệ số |
| **L4** | Thắng lớn `wt` / `bwa` | `Cc30SlotFrame.BigWin(tiền, tổng cược)` trong GameHost (R7) | Cả ba không tự tính (`SlotDirector9801.ts:326-353`; Frankenstein `cc-common/…/r091/GameDataStore.ts:109-134`; Momotaro `MainGameWriter9812.ts:181`) |
| — | Mang sang theo mức cược | **có sẵn** (`cc30_slot_carry`, `Cc30SlotCarries`, `Cc30SlotStep.Carry` — cả bước sau) | Mặt trăng Bí Ngô, thanh quỷ Momotaro. Trong một phiên, tiến trình của mức đang chơi giữ trong `state` của phiên (một phiên mở mỗi người mỗi game) và ghi `Carry` ở bước làm nó đổi |

## 5. Đường tiền — không đổi

- Lượt trả tiền (`ng`): như Na Tra §5.1 — một giao dịch: ví `−S + W`, hũ của mức `+C`, nhà cái `+(S − C) − W`; điều mang sang (mặt trăng / thanh quỷ)
  ghi `cc30_slot_carry` **cùng giao dịch**.
- Bước sau (`rg`, `fg`): như §5.2 — có tiền thì một giao dịch sổ cái khoá `cc30slot:<phiên>:<v>` (ví `+W (+J)`, hũ `−J + T`, nhà cái `−W − T`);
  không tiền thì chỉ cập nhật phiên + chèn bước; luôn `UPDATE … WHERE version = v − 1 AND status = 1`, kiểm 1 dòng. Bước respin **không bao giờ**
  góp hũ hay trừ ví (CHECK `ck_cc30_slot_step_paid_spin` có sẵn giữ điều đó).
- Chống trùng (`cId`), gửi lại, `glt`, kết quả không rõ: như §5.3. Ví: `Cc30Session.TellWalletAsync` khi phiên xong (có sẵn).
- Kịch bản hỏng thêm cho `rg` (PostgreSQL thật): `rg` khi phiên không chờ respin ⇒ từ chối, không ghi; `rg` gửi lại cùng `cId` ⇒ khung đã lưu, không
  tiền lần hai; giết phiên DB giữa bước respin có tiền ⇒ không gì đổi; hai `rg` cùng lúc ⇒ một bước.

## 6. Lược đồ

| Migration | Nội dung | Dấu EF |
|---|---|---|
| **V390** `cc30slot_ten_levels` | L2: nới ba CHECK mức cược của hũ / phiên / điều mang sang lên 1…10 — **một commit riêng** (lead 18/11: làn ways lấy lại commit này, không viết bản thứ hai) | `20261120110000` (sau `20261120101000` mới nhất của main lúc viết) |
| **V391** `cc30slot_respin` | L1: nới hai CHECK lệnh (lệnh chờ `IN (2, 3, 4, 5)`, lệnh của bước `BETWEEN 1 AND 5`) — commit riêng (làn cascade dùng lại) | `20261120111000` |
| **V392** `cc30slot_bingo` | 429: 10 hũ (`cc30_slot_pool`), công tắc **đóng**, `game.session_game` | `20261120112000` |
| **V393** `cc30slot_frankenstein` | 433: 10 hũ, công tắc đóng, `session_game` | `20261120140000` (đóng dấu lại sau V400 `20261120130000` của làn ways khi gộp main) |
| **V394** `cc30slot_momotaro` | 432: 10 hũ, công tắc đóng, `session_game` | sau |

Dấu EF: dải cấp ban đầu (`2026111210xxxx`) đã thấp hơn main ⇒ dấu theo sau dấu mới nhất của main lúc viết, **đóng dấu lại lúc bàn giao** nếu
main đã đi tiếp (như Ông Đồ). `LiveMigrationTests` giữ danh sách migration viết tay ở **bốn** chỗ: nối mỗi migration mới vào cả bốn.

- Không bảng mới, không kiểu tài khoản / tham chiếu mới (67, 25 dùng chung), **không đụng năm hàm nén** (V281 đã xử lý tham chiếu 25 cho cả họ).
- Hàm admin của họ (V282) đọc theo cột, không lọc gid ⇒ không sửa; lệnh `cc30_slot_force` `kind` 1–99 là của bản.

## 7. Bí Ngô (429) — luật server

- Mã: `Games.Slots/BiNgo/` (luật thuần: lưới 5×3, 15 dòng qua L3, Wild lan, hệ số, respin, mặt trăng, vòng miễn phí, lệnh), `Platform.GameHost/Games/
  Slots/BiNgo/BiNgoFrames.cs`. Đăng ký: một dòng `Cc30Slots.All`.
- Thang: 10 mức, cược dòng 100 … 100.000; `CoinBet(level, 0, coin = cược dòng, coins = 15)`; `mb` = tổng cược.
- Rút một bước lượt thường: mỗi ô theo bảng của cột; tối đa 1 Wild mới mỗi cột (kể cả cột đã có Wild dính); tối đa 2 Scatter, 1 mỗi cột ⇒ Wild lan
  (BN3) ⇒ hệ số Wild lan (BN4) ⇒ dòng ⇒ Scatter đẩy trăng (BN5) ⇒ còn respin không (BN1) ⇒ nếu chuỗi hết và trăng đủ: mở miễn phí.
- Trạng thái phiên (JSON của bản): pha (respin / miễn phí / xong), mức, Wild dính (ô + hệ số), ma trận lượt thường (`nMx` khi vào lại), mặt trăng
  của mức, vòng miễn phí (còn, tổng, cột đã +2, tiền).
- Kiểm bằng bản ghi: luật tái hiện **từng số** 14 khung (dòng `pl`, `wa`, `fa`, `wat`, `sRw`, `nFRi`, `fg`, `fRe`, `fta`, hũ) từ ma trận đã ghi.
- RTP dự kiến (chốt ở bước B): dòng lượt trả tiền + respin ~60% · miễn phí ~31% · hũ ~2,5% (góp 1% + phần mầm).
- 🟢 **Bước B xong (2026-11-19)** — chốt bằng mã (`Games.Slots/BiNgo/`, `Games.Slots/Cc30/PayLines.cs`):
  - **Tỉ lệ** (`BiNgoOdds.Approved`): cuộn lượt thường (mỗi ô rút độc lập) nhện 40 · mèo 46 · dơi 46 · ếch 54 · chim 60 · A 50 · K 54 · Q 54 ·
    J 54 · 10 58 · Scatter 2 · Wild 4; cuộn miễn phí nhện 13 · mèo 15 · dơi 15 · ếch 19 · chim 23 · A 100 · K 110 · Q 110 · J 110 · 10 120 ·
    Wild 3. BN3: Wild lan ở lượt thường **14,8%** (không phải 35% đề xuất: 35% cho respin trên 100%); BN4: Wild lan mang ×2 **16%**, ×3 **10%**
    (bản ghi 3/10); BN5: Scatter đẩy trăng **50%**.
  - **RTP** (20.000.000 lượt trả tiền, một mức, trăng mang từ lượt sang lượt, xoshiro hạt 429): **92,99% ± 0,47%** gồm hũ — dòng lượt trả
    tiền 14,1% · respin 45,7% (chuỗi 1 trên 9,2 lượt, 1,46 respin mỗi chuỗi, dài nhất 12) · miễn phí 30,7% (1 trên 123 lượt, 8,4 lượt, 37,8
    lần cược) · GRAND 2,5% (1 trên 44.500 lượt, tính ở mầm + 1% góp). Cách khác bị loại: lượt trả tiền đơn lẻ chỉ ~10–14% vì mỗi ô rút độc lập
    (ba ô liền cùng ký hiệu hiếm) ⇒ respin gánh phần "dòng + respin ~60%" đã duyệt. `BiNgoRtpTests` chạy 300.000 lượt (mặc định), so với
    con số dài; `BINGO_RTP_SPINS` cho lượt dài.
  - **Dòng** (L3, `PayLines`): mỗi dòng trả tổ hợp có tiền cao nhất trong hai cách (chuỗi Wild đứng đầu, hay chuỗi của ký hiệu đầu tiên khác
    Wild); **hoà thì báo ký hiệu** (bản ghi Frankenstein; bản ghi Bí Ngô không có hoà — cả hai cách đọc đều khớp 82/82 dòng).
  - **Ô lan và nguồn của nó** (`sRw`): ô lan đúng như luật (bản ghi 10/10 ô). Nguồn (Wild "đã lan sang") bản ghi **không theo thứ tự nào thấy
    được** (v 8 ô 4 ghi nguồn 7 chứ không 1; v 11 ô 12 nguồn 13 chứ không 9; v 13 ô 5 nguồn 4 chứ không 2 hay 8) — client chỉ dùng nó để vẽ
    hoạt cảnh ⇒ server báo **Wild có số ô nhỏ nhất** kề ô đó.
  - **Lưới kín 15 Wild trong miễn phí trả hũ, không trả dòng** (bản ghi v 14: không `pl`, không `wa`, `fa` giữ nguyên); không +2 cho cột đầy ở
    lượt đó.
  - Lệnh: `BiNgoOrders` FreeGame (1; hạng `Grand` hoặc không) · Nothing (2) · Respin (3). Lệnh vào miễn phí đặt hai `A-1` ở hai cột rút; từ
    trăng 0, 1 thì sau lượt chưa đầy ⇒ `OrderWaits` (chờ lượt kế) và **lượt chờ không rơi Wild** (soát đối kháng 19/11: không vậy thì respin của
    lượt ấy có thể tự đẩy trăng đầy, mở một vòng không GRAND mà lệnh vẫn chờ ⇒ hai vòng cho một lệnh). Đổi mức giữa chừng: mức mới cũng nhận hai
    Scatter (lệnh theo lượt trả tiền kế, như Ông Đồ). GRAND: lượt `1 + rút(8)` của vòng rơi Wild ở hàng giữa mỗi cột chưa có Wild
    giữa, các ô khác là ký hiệu cao, Wild lan hết ⇒ 15 Wild (lưới ấy lượt miễn phí thường rút được).
  - Đột biến: **M24** cộng hệ số thành nhân ⇒ bài bản ghi đỏ (v 8 dòng 3: 5 ⇒ 6); **M25** respin không giữ Wild ⇒ bài luật đỏ (respin, miễn phí).
- 🟢 **Bước C, D xong (2026-11-19):** V392 (10 GRAND, công tắc đóng, `session_game`); kho phiên không đổi mã — `BiNgoSessionStoreTests` trên DB
  thật (chuỗi respin, sai lượt, gửi lại, đồng thời, giết ở bốn điểm sổ cái, trăng cùng giao dịch). M28 đỏ; M27 bỏ (hai lớp cùng giữ).
- 🟢 **Bước E xong (2026-11-19)** — `Platform.GameHost/Games/Slots/BiNgo/BiNgoFrames.cs`, đăng ký ở `Cc30SlotHosting`; L4 `Cc30SlotFrame.WinType`
  (20 / 50 / 80 tổng cược ⇒ BIG / MEGA / SUPER, `bw:20;50;80` trong eData):
  - `s`/`ss`: lượt trả tiền 1/1 · respin **8/81** · miễn phí 2/2; `rg` **1** ở khung còn giữ Wild cho respin; `tFp` mọi khung (4 trong miễn phí).
  - Thắng lớn tính trên **`wa` của chính bước** (bản ghi: mọi khung miễn phí như vậy; lượt thường không có bản ghi ⇒ cùng cách).
  - Khung có `uId` (client kiểm, GSS:932; bản ghi chơi thử không có); không `pro` (khuyến mãi của nhà vận hành cũ), không `eb`.
  - Vào lại: `nMx` + `nLn` + `tFp` + `rg` (respin) hoặc `fRe`/`fta`/`fa`/`fMx` (miễn phí) — client tự gửi `rg`/`fg` tiếp.
  - Lịch sử: `scroll` "v−1:normal|respin|free:0:0:0:<nổ>", chi tiết `result.metaDataDetail` {tFp, ss, fg, jp}, tóm tắt có `totalJpWinAmount`.
  - Kiểm: khung vàng 14/14 khung bản ghi khớp từng khoá (trừ các khoá trên; `sRw` so theo ô lan; `jp` so theo số); socket thật: `jg` (10 hũ
    khoá `a`, eData), `ng "a0"` ⇒ `rg`… ⇒ hết chuỗi, rớt giữa chuỗi rồi vào lại, `glt`, `rg` sai lượt ⇒ `0036`, không phiên ⇒ `0007`, trăng đầy
    ⇒ miễn phí ở cuối chuỗi, công tắc đóng ⇒ `0029`. Na Tra / Ông Đồ (khung, cổng, chơi thử) 33/33 không sửa.
- 🟢 **Bước F–I xong (2026-11-19):** chơi thử (`BiNgoTrialTests`), lịch sử hồ sơ `BN` + đối soát (bài của họ), REST lịch sử (host thật), admin
  (`Cc30SlotPanel` + `AutoLose`, `Cc30SlotAdminTests`).
- 🟡 **Bước J một phần (2026-11-19)** — `e2e/bingo-local.mjs` + `e2e/bingo-flow.mjs`, client thật (bản web `H:/client-cc30slot/build/web-mobile`):
  lần chạy 1 **51/54**: vào game (10 mức, khoá `a`, eData, 10 GRAND), lượt rút, hai chuỗi respin do **chính client** gửi `rg` (8/81, Wild giữ),
  mạng chết đúng lúc `rg` đi ⇒ client nối lại, respin chơi đúng một lần, ví khớp sổ cái, `wallet-updated`, đối soát của worker sạch. Ba bước
  hỏng ở lượt 4 (vào lại sau khi về sảnh: luồng gọi `playGame` quá sớm — đã sửa, chờ 3 s + thử lại). Lần chạy 2–4 đứt vì **cụm DB thử dùng
  chung bị nghẽn** (mọi driver của host — Tài Xỉu, Bầu Cua, Live… — cùng hết hạn đọc một lúc; máy có 20 tiến trình dotnet, 101 node của phiên
  khác) ⇒ dừng thử lại. **Chưa thấy trên client thật:** trăng đầy ⇒ vòng miễn phí ⇒ GRAND (đã có ở bài host + DB thật); chạy lại
  `bingo-local.mjs` khi máy rảnh, hoặc chủ dự án thử bước 7 của `HUONG-DAN-THU-BI-NGO.md`.
- 🟢 **Bước K (2026-11-19):** soát đối kháng 1 vòng (một agent độc lập đọc diff): **không lỗi tiền**; một lỗi thấp về lệnh (trên) đã vá + bài.

## 8. Frankenstein (433) — luật server

- Mã: `Games.Slots/Frankenstein/`, `Platform.GameHost/Games/Slots/Frankenstein/FrankensteinFrames.cs` — **khung slotlib**: mọi khung có `nm` (1 / 2 / 8)
  và `s`; khung trả `rg` có `s 8`, `fm "1:2:8"`, `nIr`; khung miễn phí cuối `nm 1`; không bao giờ gửi `opt`; không `ec` (hoặc có `c:VND`); mã lỗi ở `cd`;
  `rg` không có respin ⇒ `0036`. Hũ đẩy `jud` (đã có); `jp` phải có ở `jg` (không thì client không nghe `jud`).
- Thang: 10 mức tổng 1.000 … 1.000.000; `CoinBet(level, 0, coin = tổng / 20, coins = 20)`; Tiền Thưởng và mầm hũ tính theo tổng cược (= 20 xu × hệ số).
- Lượt thường: 15 ô (Mega 2×2 đặt trước — đủ hay bị cắt mép, `fBi` / `hBi` phủ mọi ô `A`) ⇒ dòng ⇒ Tiền Thưởng / GRAND theo số ô Pin ⇒ Mega đủ: `fg 10`.
- Vòng miễn phí: lưới không Mega ⇒ dòng ⇒ ≥ 5 `A1`: `nm 8`, `rRe 1`, `rta` + 1, `rSi` = mọi ô không `A1` ⇒ chuỗi `rg` ⇒ cuối chuỗi `icAmt` / GRAND.
- Trạng thái phiên: pha, lượt còn / tổng, `rta`, ô Pin dính, tiền lượt miễn phí đang chơi (`cfa`), tiền miễn phí (`fa`).
- Kiểm bằng bản ghi: 18 khung, mọi `pl`, `icAmt`, `cfa`, `fa`, `wat`, hũ.
- Vá client (số lead cấp): 7 effect thiếu (`4c03be52-…` × 6 material, `9a3ff22d-…` đèn pin) + FK5 nếu duyệt.
- 🟢 **Bước B xong (2026-11-19)** — `Games.Slots/Frankenstein/` (ký hiệu, 20 dòng qua L3, Pin Mega đủ / bị cắt, Tiền Thưởng, vòng miễn phí, chuỗi
  respin, lệnh):
  - **Tỉ lệ** (`FrankensteinOdds.Approved`; mỗi ô rút độc lập): cùng một bộ ký hiệu ba cuộn — 2: 8 · 3: 10 · 4: 12 · 5: 16 · 6: 22 · 7: 36 · 8: 36 ·
    9: 80 · J: 80 — Wild 48 (lượt thường) / 47 (miễn phí, respin), Pin Mini 40 (lượt thường) / 92 (miễn phí) / 34 (ô quay lại của respin); Pin Mega đủ
    **0,68%** mỗi lượt trả tiền, bị cắt **10%** (8 chỗ mỗi loại, rút đều). Bộ tính chính xác nháp (dòng độc lập từng ô, chuỗi respin là xích Markov)
    khớp mô phỏng trong 0,2 điểm trước khi chốt.
  - **RTP** (20.000.000 lượt trả tiền, xoshiro hạt 433): **93,57% ± 0,15%** gồm hũ — dòng lượt thường 56,77% · Tiền Thưởng lượt thường 5,33%
    (1 trên 121 lượt) · vòng miễn phí 30,25% (1 trên 147 lượt; dòng 2,59%, Tiền Thưởng cuối chuỗi 27,66%; 1,90 chuỗi mỗi vòng, 2,12 respin mỗi
    chuỗi) · GRAND 1,21% (56 lần nổ, cả 56 trong miễn phí; tính ở mầm + 1% góp). `FrankensteinRtpTests` chạy 300.000 lượt (mặc định), so với con số
    dài; `FRANKENSTEIN_RTP_SPINS` cho lượt dài.
  - **Bản ghi** (`FrankensteinRecordedTests`): luật phát lại 18 khung từ lưới đã ghi — 28 dòng `pl`, Pin, `rSi` / `nIr` / `rRe` / `rta`, `icAmt`
    (×10 ở 7 Pin, ×50 ở 10 Pin), `cfa`, `fa`, GRAND 7.500.100 (mầm + 100 góp của lượt trả tiền), `wat` cuối **8.408.100** — đúng từng đồng.
    Bảy khung respin của bản ghi có cuộn 1 toàn Pin ⇒ không chứng minh được FK2 (respin không trả dòng) bằng bản ghi; FK2 là luật đã duyệt.
  - **Quyết định mở (§3.10.2)**: Pin Mega bị cắt đếm **2 ô** (như client đếm); hai Mega đủ cùng lượt: không rút (tối đa một Mega mỗi lượt);
    lượt thường vừa Tiền Thưởng vừa Mega đủ: trả cả hai (FK3); lượt thường 15 Pin: nổ hũ và (nếu có Mega đủ) vẫn vào miễn phí; respin kích hoạt ở
    lượt miễn phí cuối: chuỗi chơi hết, khung kết thúc `nm 1`, `isF "T"`; lượt miễn phí ra thẳng 15 Pin Mini: nổ ngay, không respin rỗng.
  - **Lệnh** (`FrankensteinOrders`): FreeGame (1; hạng `Grand` hoặc không) đặt một Pin Mega đủ ở chỗ rút; với GRAND, lượt `1 + rút(10)` của vòng có
    5–8 Pin Mini, mỗi respin thêm 1–4 Pin (không rút Pin nào khác) tới kín 15 ô — chuỗi tự nhiên tới 15 chỉ ~1 trên 2.400 vòng. Tiền Thưởng: kind
    **6…14** = số Pin Mini đặt, không Pin Mega, ô khác không ra Pin. Nothing (2) / auto thua: rút lại tới khi không dòng, dưới 6 Pin, không Mega đủ.
- 🟢 **Bước C, D, G xong (2026-11-19):** V393 (10 GRAND, công tắc đóng, `session_game`); kho phiên không đổi mã — `FrankensteinSessionStoreTests`
  trên DB thật (vòng miễn phí có respin: mỗi bước có tiền một giao dịch cân, không góp hũ; `rg` khi không có respin bị từ chối không ghi; gửi lại
  cùng lệnh; 20 lần cùng lúc; giết ở mọi điểm sổ cái; GRAND trong respin về mầm, vòng chơi tiếp). Lịch sử hồ sơ `FK`; đối soát của họ (một lần nổ
  bị sửa 1 đồng ⇒ gọi tên phiên).
- 🟢 **Bước E, F, H xong (2026-11-19)** — `FrankensteinFrames` (khung slotlib): `s` 1/2/8, `nm` mọi khung, `fm` "1:2" / "1:2:8", `fBi` / `hBi`,
  `rRe` + `rSi` khi còn respin, `rta` từ lần đầu, `nIr` chỉ ở khung respin, `icAmt` trong `wa`, thắng lớn trên `cfa` của lượt miễn phí (bản ghi [16]);
  không `opt`, không `ec`. Vào lại: lưới cuối (`mx`, kèm Mega khi còn là lưới lượt trả tiền), cây chế độ từ `fm` + `nm`, `rSi` cho Pin dính.
  Kiểm: khung vàng 18/18 khớp từng khoá; host + DB thật (vào game, chuỗi, vào lại giữa chuỗi, `glt`, `0036`, `0007`, `0029`, bốn REST); chơi thử
  `ngt`/`fgt`/`rgt`. Đột biến **M30** (`rg` trả `s 2`) đỏ ở khung vàng; **M31** (`rSi` gồm cả Pin) đỏ ở bản ghi + khung vàng; **M32** (Tiền Thưởng
  tính theo cược dòng) đỏ ở bản ghi.
- 🟢 **Bước I xong (2026-11-19):** `Cc30SlotPanel` (10 mức, 1 GRAND, lệnh FK6 gồm 9 mức Tiền Thưởng) + `AutoLose` (#433); `Cc30SlotAdminTests`.
- 🟢 **Bước J xong (2026-11-19)** — `e2e/frankenstein-local.mjs` + `frankenstein-flow.mjs` (móc slotlib: `SlotButtonNormal9765.onSpinClick`,
  `eno.SPIN_BUTTON.BUTTON_STATE`, `WalletLabel`, `JackpotWin9765`): bản đang phát hành 73/74 (đỏ duy nhất: 7 material thiếu effect, engine ném lỗi mỗi
  khung); bản vá client #56 **78/78**, 48/48 renderer có pass, đối soát sạch. Vào game, lượt rút, Tiền Thưởng 8 Pin, vòng miễn phí với chuỗi respin
  (client gửi `fg`/`rg` theo `nm`), mạng chết lúc một bước đi (chơi đúng một lần), GRAND trong respin rồi vòng chơi tiếp, vào lại giữa chuỗi.
- 🟢 **Bước K (2026-11-19):** soát đối kháng 1 vòng: **không lỗi tiền**; ba điểm thấp đã xử (thắng lớn ở khung kết thúc chuỗi không tiền, bài chốt FK2,
  vào lại giữa chuỗi trên client thật). Hướng dẫn thử: `HUONG-DAN-THU-FRANKENSTEIN.md`.

## 9. Momotaro (432) — luật server

- Mã: `Games.Slots/Momotaro/`, `Platform.GameHost/Games/Slots/Momotaro/MomotaroFrames.cs`.
- Thang: 10 mức, cược dòng 40 … 40.000; `CoinBet(level, 0, coin = cược dòng, coins = 25)`; `mb` = tổng cược 1.000 … 1.000.000.
- Bước lượt thường: rút 24 ô ⇒ ném bánh (có `K`: `R1`–`R3` thành `K1`–`K3`) ⇒ Momotaro chém ⇒ Khỉ ⇒ Trĩ (đúng thứ tự client, `SlotGameWriter9812.ts:22-63`)
  ⇒ dòng ⇒ thanh quỷ ⇒ có Chó: `rRe 1` (bước kế `rg`); không: nếu đầy thanh mở miễn phí.
- Bước miễn phí: Quỷ Vương nhảy (`oKMD`) ⇒ triệu hồi (máu < 6) ⇒ rút các ô còn lại ⇒ kỹ năng + đòn vào Quỷ Vương (`aOK`) ⇒ máu, hệ số, +3 ⇒ dòng
  ⇒ Chó ⇒ `rg` (`s 8 ss 82`, Quỷ Vương không nhảy) ⇒ máu 0 nổ GRAND.
- 🔴 Khung `eData` = `gp:1:<n>;…;a:<n>#okh:10#op:10` (thiếu đoạn nào client vỡ màn vào; `op` là **trần**, không phải tiến trình).
- Kiểm bằng bản ghi: 9 khung, 98 dòng `pl`, mọi số tiền (`wa`, `wat`, `bwa`, `cfa`, `fa`, `tfa`, hũ, ví).
- 🟢 **Bước B xong (2026-11-19)** — `Games.Slots/Momotaro/` (ký hiệu, 25 dòng qua L3, kỹ năng theo thứ tự client, thanh quỷ, respin của Chó,
  vòng miễn phí đánh Quỷ Vương, lệnh):
  - **Tỉ lệ** (`MomotaroOdds.Approved`; ô thường rút theo trọng số, mỗi nhân vật tối đa một trên lưới): đào 10 · giáp 12 · guốc 14 · cờ 14 · A 20 · K 20 ·
    Q 30 · J 30; lượt thường Momotaro 25,1% · Chó 10% · Khỉ 15,5% · Trĩ 15,5%, Quỷ Binh 0 / 1 / 2 / 3 con theo 50 / 30 / 14 / 6; lượt miễn phí Momotaro
    34% · Chó 12% · Khỉ 25% · Trĩ 25%, không rút Quỷ Binh — chỉ Quỷ Vương gọi (dưới 6 máu, 1 hoặc 2 con, đều); Khỉ thường biến từng ô 50%.
  - **RTP** (20.000.000 lượt trả tiền, xoshiro hạt 432): **93,61% ± 0,17%** gồm hũ — lượt thường 53,34% · respin của nó 7,58% (1 trên 10 lượt) ·
    vòng miễn phí 30,28% (1 trên 149 lượt, 5,12 lượt mỗi vòng) · GRAND 2,40% (351 lần, 1 trên 382 vòng; mầm + 1% góp). `MomotaroRtpTests` chạy
    300.000 lượt, so với con số dài; `MOMOTARO_RTP_SPINS` cho lượt dài.
  - **Bản ghi** (`MomotaroRecordedTests`): luật phát lại 9 khung từ lưới đã ghi và lựa chọn khung cho thấy (phía, loại, ô Khỉ biến; hàng của Trĩ) — mọi
    `mx`, `mul`, `aWMD`, `aMD`, `aPD`, `aOK`, `dOKH`, `iOP`, **98 dòng `pl`** với hệ số, thanh 9 → 10 ⇒ `fg 5`, Quỷ Vương nhảy (`oKMD`), máu, hệ số,
    hai mốc +3, respin `s 8 ss 82`, GRAND 400.005.000, `wat` cuối **1.010.805.000** — đúng từng đồng.
  - **Quyết định**: diệt vượt thanh thì kẹp ở 10 (không dồn); respin không ra Chó (không chuỗi); Quỷ Vương nhảy tới chỗ 2×2 bất kỳ không đè Quỷ Binh
    dính (không còn chỗ thì đứng yên), không nhảy ở lượt đầu; hai mốc +3 mỗi mốc một lần; máu 0 ⇒ nổ ngay, lượt còn lại bỏ.
  - **Lệnh** (`MomotaroOrders`): Chó (3) đặt một Chó ⇒ respin; vào miễn phí (1; `Grand` hoặc không) đặt Momotaro với Quỷ Binh trong chữ thập đúng số
    thanh còn thiếu, tối đa 4 một lượt, không Chó — chưa đầy thì lệnh chờ lượt trả tiền kế của mức; với GRAND mọi lượt miễn phí đặt Momotaro và Khỉ
    cạnh Quỷ Vương tới khi nó gục. Không trúng gì (2) / auto thua: rút lại tới khi không dòng, không diệt quỷ, không Chó.
- 🟢 **Bước C, D, G, I xong (2026-11-19):** V394 (10 GRAND mầm 800 tổng cược, góp 1%, công tắc đóng, `session_game`); kho phiên không đổi mã —
  `MomotaroSessionStoreTests` trên DB thật (respin của Chó và lượt miễn phí là bước sau, mỗi bước có tiền một giao dịch cân, không góp hũ; thanh quỷ ghi
  `cc30_slot_carry` cùng giao dịch, chỉ khi đổi; gửi lại cùng lệnh; giết ở mọi điểm sổ cái — `Multipliers` giữ thứ tự khoá vì jsonb sắp lại khoá).
  Lịch sử hồ sơ `MM`; đối soát của họ (một lần nổ bị sửa 1 đồng ⇒ gọi tên phiên); `Cc30SlotPanel` (4 lựa chọn lệnh) + `AutoLose` (#432);
  `Cc30SlotAdminTests` (từ thanh 0 lệnh vào miễn phí đầy sau ba lượt).
- 🟢 **Bước E, F, H xong (2026-11-19)** — `MomotaroFrames`: `s`/`ss` 1/1 · 2/2 · 8/81 · 8/82 (bước của vòng miễn phí: hệ số Quỷ Vương ≥ 2,
  `MomotaroShown.OfFreeGame`), `mx0` chỉ khi kỹ năng đổi lưới, `pl` có hệ số, `mul` theo ô, `aWMD`/`aMD`/`aPD`, lượt thường `iOP` + `oP` (chuỗi), vòng
  miễn phí `oKMD` (không ở respin) / `oKH` (chuỗi) / `dOKH` / `oKM` / `aOK`, `rRe 1` + `rta`, `fRe` vắng ở 0, tiền `na`/`ra`/`cna` · `fa`/`cfa`/`tfa`,
  thắng lớn chỉ ở khung kết thúc lượt (gồm respin). `eData` = `bw:20;50;80#gp:1:…;a:…#okh:10#op:10`. Vào lại không bao giờ gửi `mx`: `nMx` = lưới lượt
  thường cuối (`MomotaroSession.NormalMatrix`), `fMx` = lưới lượt miễn phí cuối, `dOKH` = đòn của lượt đang chờ respin (`MomotaroFree.Struck`), `oP`
  luôn có (client đọc không kiểm). Kiểm: khung vàng **9/9 khớp từng khoá**; host + DB thật (vào game, Chó ⇒ `rg`, vào lại lúc chờ respin, `glt`, `0007`,
  `0036`, `0029`, thanh 9 ⇒ vòng miễn phí, bốn REST); chơi thử `ngt`/`fgt`/`rgt`. Đột biến **M33** (hệ số Quỷ Vương cộng hai lần) đỏ ở bản ghi (2/4)
  + khung vàng; **M34** (respin vẽ lại Momotaro và Quỷ Binh; rồi vẽ lại Quỷ Vương) đỏ ở bài luật mới
  `A_respin_holds_momotaro_the_oni_and_the_king_and_draws_every_other_cell_again_with_no_dog`; **M35** (`eData` thiếu `op`) đỏ ở bài vào game.
- 🟢 **Bước J xong (2026-11-19)** — `e2e/momotaro-local.mjs` + `momotaro-flow.mjs` (móc r011: `SlotButton9812.spinClick`, `DataStore9812.oniProgressSteps`,
  `JackpotWin9812`): bản build #56 (chưa có vá #57) 75/76 (đỏ duy nhất: 6 material thiếu effect, 0 pass); bản vá #57 **76/76**, 48/48 renderer có pass,
  0 lỗi trang, đối soát sạch. Lượt rút; Chó ⇒ `rg` (`8/81`, Momotaro và Quỷ Binh đứng yên); mạng chết lúc `rg` đi ⇒ client gửi lại cùng `cId` trên socket
  mới, respin chơi một lần; thanh "10" = 9 trong DB ⇒ `gp:1:9` ⇒ client giữ 9; lệnh vào miễn phí + GRAND ⇒ 5 lượt, Quỷ Vương gục, bảng JACKPOT, hũ về mầm,
  thanh về 0 (DB và client).
- 🟢 **Bước K (2026-11-19):** soát đối kháng 1 vòng: **không lỗi tiền**; một điểm thấp đã sửa (đòn hạ Quỷ Vương vượt mốc máu không cấp lượt), một điểm
  chung của họ (`bettingLines`) sửa ở nhánh `fix/cc30-history-rows`. Tật client có sẵn (`_playStaticImpactMultiply` thiếu ở vòng miễn phí) sửa trong vá #57
  (chủ dự án duyệt). Hướng dẫn thử: `HUONG-DAN-THU-MOMOTARO.md`.

## 10. Plan

Làn `H:/game-cc30-respin`, nhánh `game/cc30-respin` (đẩy `origin game/cc30-respin`, không bao giờ `main`), V390–V399, AccountKind 67, RefKind 25. Test có DB:
`C:\pg-test` cổng 55433, chuỗi kết nối chỉ trong biến môi trường; chỉ lớp test của phần đổi, lọc bằng
`dotnet test --project <dự án test> --filter-class "<lớp đầy đủ>"` (hoặc `--filter-namespace`) và **đọc dòng total ≠ 0** — dạng `-- -class …` /
`-parallel none` trả mã 5, chạy 0 bài (xanh giả). Mỗi bước: `NHAT-KY.md`, thuật ngữ `CLAUDE.md`, commit,
đẩy. Đột biến tiếp số **M24–M35** (≤ 12 cả làn, chỉ mã tiền / dây mới). Soát đối kháng 1 vòng mỗi bản (vòng 2 chỉ khi có lỗi cao về tiền).

### 10.1 Bí Ngô (kèm lõi L1–L4)

| Bước | Việc | Verify (hiện vật) | Đột biến |
|---|---|---|---|
| **B** | Lõi L2 (thang 10 mức), L3 (dòng); luật thuần `BiNgo/` | **14 khung bản ghi tái hiện từng số**; bảng trả từng ký hiệu; 15 dòng khớp ảnh; RTP mô phỏng ≥ 20 triệu lượt ± 1σ + tần suất respin / chuỗi / miễn phí / GRAND; `GameRulesPurityTests`; test Na Tra, Ông Đồ **xanh không sửa** (chạy trên nhánh và trên `origin/main`) | M24 hệ số Wild nhân thay cộng · M25 Wild không dính sang respin |
| **C** | V391 (L1) + V392 (429) + dấu EF | `LiveMigrationTests`; `GameSwitchTests` (429 đóng, đếm +1); 10 hũ; `session_game`; phiên mức 10 và bước lệnh 5 ghi được, lệnh 6 bị CHECK chặn | M26 bỏ nới CHECK ⇒ phiên mức 10 đỏ |
| **D** | Kho phiên: `rg` là bước sau; mặt trăng ghi `carry` cùng giao dịch | Tổng bút toán 0; bước respin có tiền đúng một giao dịch, không góp hũ, không trừ ví; `rg` sai lượt bị từ chối không ghi; gửi lại cùng `cId` ra cùng khung; giết phiên giữa bước respin; hai `rg` cùng lúc; mặt trăng và tiền cùng còn / cùng mất | M27 nhận `rg` khi phiên chờ `fg` · M28 bước respin góp hũ |
| **E** | Cổng: `rg`/`rgt`; `BiNgoFrames` (`eData` có `#gp:`, khoá `a`, `s 8 ss 81`, `wt`/`bwa`) | Socket thật: `jg` (10 hũ khoá `a`, `eData`), `ng` ⇒ chuỗi `rg` ⇒ `fg`…, `glt`, phiên dở có respin, công tắc đóng; khung vàng bản ghi; Na Tra / Ông Đồ / năm game cc30 xanh không sửa | M29 `mb` viết `10;` thay `a;` |
| **F** | Chơi thử (`ngt`, `rgt`, `fgt`, `lgt`) | Đúng hình bản ghi; không dòng DB, không bút toán | — |
| **G** | Đối soát (kiểm cc30 có sẵn chạy theo `game_id`), lịch sử `BN`, `game-status` | Đối soát sạch sau buổi chơi có respin; chữ lịch sử | — |
| **H** | REST 4 đường (tab Respin: `scroll` mode `respin`, `metaDataDetail.tFp`) | Test trên DB thật | — |
| **I** | Admin: `VERSIONS` + kiểu lệnh BN7, `CC30_IDS` | Lệnh áp đúng, không đổi trăng người chơi đã thấy; endpoint thật; `tsc`, `vite build` | — |
| **J** | Client thật cục bộ (`e2e/bingo-local.mjs` + flow): respin chuỗi, mặt trăng từng mức, vào miễn phí bằng lệnh, GRAND bằng lệnh, rớt mạng giữa respin, về sảnh giữa miễn phí rồi vào lại, chơi thử | Ảnh + `reconcile` sạch + số dư khớp | — |
| **K** | Soát 1 vòng (respin + kho); build cả solution; test làn; `HUONG-DAN-THU-BI-NGO.md`; gộp `origin/main`, đóng dấu EF, đẩy, báo lead | Biên bản trong `NHAT-KY` | — |

### 10.2 Frankenstein

Như 10.1, không lõi mới. Khác: khung slotlib (E) — bài khung vàng 18 khung; respin chỉ trong miễn phí (D: `rg` ở lượt thường bị từ chối `0036`);
hũ nổ giữa vòng rồi vòng chơi tiếp (D, kiểm sổ cái). Vá client: 7 effect + FK5. Đột biến M30–M32: khung trả `rg` mang `s 2` · `rSi` thiếu / thừa ô Pin ·
Tiền Thưởng tính theo cược dòng thay tổng cược.

### 10.3 Momotaro

Như 10.1, không có lõi mới (L1–L4 đã có); thêm vá client 6 effect (số vá lead cấp, nhánh client `cc30-respin/client`, worktree `H:\client-cc30-respin`).
Đột biến M33–M35: hệ số Quỷ Vương cộng hai lần trên một tổ hợp · respin vẽ lại ô `K`/`R4`/`JP` · `eData` thiếu đoạn `op` ⇒ bài khung vàng đỏ.

## 11. Tệp dùng chung, phối hợp với lead

- Chỉ thêm dòng: `CLAUDE.md` (thuật ngữ), GameHost `Program`/hosting (không dự kiến: bản mới chỉ là một dòng `Cc30Slots.All`), `Cc30Slots.All`,
  `Cc30SlotWire`, `Cc30SlotGame` (hai nhánh `rg`/`rgt`), `Cc30SlotSessionStore` (một chữ trong danh sách bước), `HistoryRounds.Cc30CodeOf` (`BN`, `FK`, `MM`),
  `Cc30SlotPanel.tsx`, `AutoLose.tsx`, `GameSwitchTests`, `GameStatusCoverageTests`, `LiveMigrationTests`, `docs/README.md`, `docs/NHAT-KY.md`.
  `HistoryWords.JackpotGate`: **không cần** — hũ của họ là tiền của phiên, không qua `jackpot_pop` (THIET-KE-SLOT-CC30 §10).
- 🔸 **Phối hợp (nhắn lead "Prompt Game")**:
  1. L2 (thang 10 mức khoá `a`) — làn ways (Lân Sinh 330, 10 mức) cũng cần. Đề xuất: làn này làm ở bước B Bí Ngô, đẩy sớm thành một commit riêng để
     lead cho làn ways dùng lại (hoặc ngược lại — lead chọn), tránh hai bản khác nhau của cùng lõi.
  2. L3 (dòng) — làn cascade (Santa) là 1024 cách, không cần; làn ways không cần.
  3. Dấu EF: main đã có `20261112160000` ⇒ đóng dấu lại lúc bàn giao.
  4. `rg` lên main trước thì làn cascade (Santa `rg` rơi tầng) dùng lại L1.
  5. Vá client: Frankenstein 7 effect, Momotaro 6 effect — số vá do lead cấp; `go88_reverse` không có hai bundle, dựng từ effect gần (JPG + mặt nạ)
     như VA-CLIENT #33 ghi.

## 12. Ngoài phạm vi, rủi ro

- Ngoài phạm vi: bot quay giữ hũ (R4), bot chat / top ảo, gộp `main`, deploy, mở công tắc, phát hành client.
- Rủi ro: Momotaro nặng nhất (nhân vật, Quỷ Vương di chuyển, triệu hồi, respin ở cả hai chế độ) — làm cuối như prompt. Mầm GRAND lớn (Momotaro mức
  `a` 800 triệu; Bí Ngô mức `a` 1 tỷ) — RTP mô phỏng phải đủ dài để thấy phần hũ. Mặt trăng / thanh quỷ hiện sẵn trên màn ⇒ người chơi chọn mức theo
  tiến trình (vốn có của bản gốc, như dải Ông Đồ).
