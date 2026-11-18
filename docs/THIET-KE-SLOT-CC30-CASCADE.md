# Thiết kế và plan — làn rơi tầng (cascade) của họ slot cc30: Tứ Thần Thú (411), Santa Hậu Đậu (431)

Ngày: 2026-11-19 · Trạng thái: 🟢 HIỆN HÀNH — cách server chạy hai bản slot cc30 có rơi tầng, lõi họ phải thêm, các câu hỏi chờ chủ dự án chốt
và plan từng bước có tiêu chí verify. **Chủ dự án duyệt 2026-11-19 ("Duyệt Theo Đề Xuất"): mọi câu §3 (C1–C9, TT1–TT10, SA1–SA14) theo cột
"Đề xuất".** Tứ Thần Thú bắt đầu bước B; Santa chờ lead xác nhận điều kiện của prompt (§10).

Hợp đồng dây (có `file:dòng`): [`HOP-DONG-SLOT-CC30-CASCADE.md`](HOP-DONG-SLOT-CC30-CASCADE.md). Họ slot cc30 đã LIVE (Na Tra, Ông Đồ: khung chung,
đường tiền, phiên, hũ, đối soát, nén, admin): [`HOP-DONG-SLOT-CC30.md`](HOP-DONG-SLOT-CC30.md), [`THIET-KE-SLOT-CC30.md`](THIET-KE-SLOT-CC30.md) —
**không đổi**, chỉ thêm. Làn respin (L1 `rg`, L2 mức thứ 10, L4 thắng lớn): `THIET-KE-SLOT-CC30-RESPIN.md` trên `origin/game/cc30-respin`.
Chính sách can thiệp: [`TINH-NANG-CHO-PHEP.md`](TINH-NANG-CHO-PHEP.md).

Mục lục: 1 Tóm tắt · 2 Prompt và nguồn · 3 Câu hỏi chờ chốt · 4 Lõi họ thêm gì · 5 Đường tiền · 6 Lược đồ · 7 Tứ Thần Thú · 8 Santa ·
9 Plan · 10 Tệp dùng chung, phối hợp với lead · 11 Ngoài phạm vi, rủi ro

## 1. Tóm tắt

- Hai bản dùng **phong bì, phiên (`id`, `v`), chống trùng, đồng hồ chờ, lỗi, ví, sổ cái, hũ** của họ đã LIVE. Đường tiền không đổi: không ký quỹ,
  lượt trả tiền một giao dịch sổ cái, mỗi bước sau có tiền một giao dịch `cc30slot:<phiên>:<v>`, chuyển phiên bản bằng cập nhật có điều kiện.
- 🔴 **Rơi tầng ở cả hai bản là MỘT LỆNH CỦA CLIENT MỖI LẦN RƠI** (hợp đồng §1.2): Tứ Thần Thú gửi `fg`, Santa gửi `rg`, mỗi khung `v` + 1, mang
  `wa` của chính lần rơi đó. Vì vậy mỗi lần rơi là **một bước sau của phiên**, có tiền thì **một giao dịch riêng** — đúng đường `fg` của Na Tra,
  Ông Đồ đang chạy. Không làm được "cả chuỗi một bước, một giao dịch" như prompt (§3 C1).
- ⇒ Lõi **không** thêm phương thức hay bước mới cho rơi tầng: `ICc30Slot.Advance` của bản quyết mỗi lần rơi. Lõi chỉ thêm một phép thuần dùng chung
  **`Tumble`** (bỏ ô, dồn xuống, điền từ hàng 0 — đúng cách client vẽ). Mua tính năng của Santa là **một mức phụ có giá** của thang cược có sẵn: kho
  phiên, sổ cái không đổi (§4).
- Phụ thuộc:
  - **Tứ Thần Thú không phụ thuộc gì**: chỉ `ng` + `fg`, 8 mức, không `rg`, không 1024 cách (lưới 5×5 theo cụm). Làm trước, code được ngay khi duyệt.
  - **Santa cần L1 (`rg`) + L2 (mức thứ 10, khoá `a`) + L4 (`wt`/`bwa`)** của làn respin — **đã trên `main` từ `8d1e4a52` (2026-11-19, gộp Bí Ngô)**.
    1024 cách: `WaysTable.Read(cells, rows: 4, …)` trên `main` đã đọc được 5×4; làn ways (Lân Sinh 330) chưa gộp — có đổi gì thì Santa theo. Santa
    code khi lead xác nhận điều kiện "1024 cách trên `main`" của prompt (§10).
- 🔴 **Prompt mô tả sai nhiều chỗ** (§2) — thiết kế này theo nguồn (CLAUDE.md §5: mã nguồn thắng), như làn respin đã làm (R1).

## 2. Prompt và nguồn

| Prompt | Tứ Thần Thú (nguồn) | Santa (nguồn) |
|---|---|---|
| Dịch vụ `"9948"`, "doc ghi 9966 sai" | **`"9966"`** (`Config9948.ts:23`, mọi khung bản ghi, khoá hũ `9966_…`) — tài liệu cũ đúng | `"9780"` ✓ |
| Scene `R9948L` / `R9780L`, `GameInfo.ts:170–171 / 218–219` | `g9948P` **dọc**, `GameInfo.ts:184` | `g9780L`, `GameInfo.ts:216` |
| 5×4, 1024 ways | **5×5, trả theo cụm** ≥ 4 ô kề ngang/dọc (`TABLE_FORMAT [5,5,5,5,5]`, `Config9948.ts:122-126`; Info_1) | 5×4, 1024 cách ✓ (`Config9780.ts:119-123, 183`) |
| 4 hũ | **1 GRAND × 8 mức** (`JP_NAMES ["GRAND"]`, `Config9948.ts:25`; bản ghi `trialJpl` 8 khoá) | **1 GRAND × 10 mức**, khoá thứ 10 `a` (`Config9780.ts:24-25, 41-52`) |
| Cascade "trong cùng lượt … cùng bước phiên, cùng giao dịch" | mỗi lần rơi **một `fg`**, `v` + 1, `wa` riêng | mỗi lần rơi **một `rg`** (`s` 8), `v` + 1, `wa` riêng |
| "cluster cascade bởi lượt miễn phí (fg)" | không có lượt miễn phí thật: `fg` là bước rơi hoặc bước thần thú | có vòng miễn phí (`fg`), rơi trong vòng bằng `rg` |
| Collect bar lưu qua `cc30_slot_carry` | **về 0 mỗi lượt trả tiền** (Info_3; `RESET_FEATURE`, `SlotDirector9948.ts:102`; bản ghi phiên 1 bắt đầu lại ở `wst 30` sau phiên 0 dừng ở 7) ⇒ không mang sang | — |
| 8 mức nâng cấp | **8 mức cược**, một mức phụ khoá `0` | 10 mức cược; mức phụ `0` = lượt thường, `1` = **mua** |
| `SlotDirector`, `FreeDirector`, `MiniDirector` / `ResurrectDirector` | không có `MiniDirector` (không `mg`) | không có `ResurrectDirector`; "respin" chính là rơi tầng |
| "Santa có cả cascade VÀ respin" | — | một thứ: `rg` = một lần rơi |
| Mua: "lệnh mới? hay `ng` với cờ?" | — | `ng` với `bId = betKey + "1"`, giá = `eb[1]` × tổng cược (`Director.ts:359-373`); **client không có giá nào** |
| TDATA `scripts/tutorialData/TutorialData<id>VND.json` | `script/tutorial/TutorialData9948.json` | `data/tutorial/TutorialData9780.json` |
| Dựng 12 `.effect` từ `H:\go88_reverse\cc30-the-xmas-bag-9780` | không thiếu effect | `go88_reverse` **không có** bundle này; 12 material = **3 effect**; chỉ họ "JPG + mặt nạ" có bản gần (hợp đồng §3.19) |
| Dải dấu EF từ `20261112120000` | — | `main` đã có `20261120112000_Cc30SlotBiNgo` (làn respin, gộp 19/11) ⇒ dải được cấp xếp **trước** nó (§6) |
| Santa "ĐỢI `rg`" | — | `rg` (L1), mức thứ 10 (L2), thắng lớn (L4) **đã trên `main`** (`8d1e4a52`) |
| `HistoryWords.JackpotGate` + theory `GameHistoryTests` | **không cần**: hũ của họ là tiền của phiên, không qua `jackpot_pop` (THIET-KE-SLOT-CC30 §10, như làn respin) | như trái |

## 3. Câu hỏi chờ chốt

Can thiệp (lệnh admin, auto thua, hũ) là hợp lệ — chỉ hỏi cách làm. **Chủ dự án duyệt nguyên cột "Đề xuất" (2026-11-19): cột đó là quyết định.**

### 3.1 Chung hai bản

| # | Câu hỏi | Đề xuất | Vì sao / đánh đổi |
|---|---|---|---|
| **C1** | Tiền của chuỗi rơi tầng ghi ở đâu? | **A — mỗi lần rơi một bước, có tiền thì một giao dịch** (đường có sẵn, như mọi `fg`). Bản rút mỗi lần rơi lúc lệnh tới; muốn dẫn chuỗi (lệnh admin) thì kế hoạch nằm trong `state` của phiên | Client đòi một khung mỗi lần rơi, `v` + 1, `wa` riêng (hợp đồng §1.2). **B (prompt)** — rút cả chuỗi ở lượt trả tiền, ghi hết tiền vào bước 1, các bước rơi không tiền: được về kỹ thuật nhưng (1) hũ bị lấy và về mầm ngay bước 1 ⇒ `jud` đẩy mầm mới cho client **trước khi** nó tới bước nổ (Tứ Thần Thú bước 18) — đồng hồ hũ tụt giữa chuỗi, lộ kết quả; (2) số hũ trên khung nổ khác số hũ đang chạy; (3) khác cả họ (Na Tra, Ông Đồ, ba bản respin) ⇒ đối soát, lịch sử, admin đọc lệch kiểu. Mỗi lần rơi là một sự kiện tiền người chơi thấy riêng ⇒ một giao dịch nguyên tử mỗi lần đúng quy tắc 4 |
| **C2** | Theo nguồn hay theo prompt? | **Theo nguồn** (client + ảnh luật + bản ghi khung thật) | Prompt sai ở §2 — làm theo đó thì client không chạy |
| **C3** | RTP? | **~93,5% tính cả hũ** mỗi bản (Santa: cả lượt mua), như cả họ; mô phỏng **≥ 20 triệu lượt trả tiền** mỗi bản (xoshiro, Release; prompt nói ≥ 10 triệu, họ dùng 20), báo ± 1σ, tách phần lượt trả tiền / chuỗi rơi / thần thú hay quà / miễn phí / hũ, tần suất mỗi tính năng | Chuỗi rơi tầng không tính chính xác được như 243 cách; phần lượt trả tiền không rơi tính chính xác để soát mô phỏng |
| **C4** | Hũ? | **Một GRAND mỗi mức**, tiền thật trong sổ (bảng `game.cc30_slot_pool`, kiểu 67 có sẵn); **mầm = mầm chơi thử của client** (Tứ Thần Thú 1.000 × tổng cược: 1 tr … 500 tr; Santa 500 × tổng cược: 500 nghìn … 500 tr); **góp 1%** mỗi lượt trả tiền (cả hai đọc từ `trialJpl` bản ghi); nổ trả cả hũ, nhà cái đưa về mầm cùng giao dịch; nhãn sảnh = GRAND mức 1 như Na Tra | Không có hũ thứ hai trong client (`JP_NAMES ["GRAND"]` cả hai). Tần suất GRAND chốt ở bước B (đề xuất ~1 trong 50–100 nghìn lượt ⇒ hũ ≈ 1–2% RTP + 1% góp) |
| **C5** | Bot quay giữ hũ? | **Không trong làn này** (như Na Tra Q5, respin R4) | Không cần để client chạy đúng |
| **C6** | Trang admin? | Khối "Slot cc30" ở trang Mini Slot thêm 2 bản (`Cc30SlotPanel.tsx` `VERSIONS`), **lệnh lượt trả tiền kế** kiểu riêng (TT8, SA14); auto thua ở mục **Auto thua** (`AutoLose.tsx` `CC30_IDS` += 411, 431) | Hàm đặt lệnh / bảng / auto thua của họ dùng chung (V282) |
| **C7** | Chơi thử, phiên bỏ dở, lịch sử? | Như Na Tra Q7, Q12, Q13: chơi thử trong bộ nhớ socket (Tứ Thần Thú `ngt`/`fgt`, client tự phát 3 phiên bản ghi; Santa `ngt`/`fgt`/`rgt`, 1 phiên, mua được ở chế độ thử — tiền ảo); phiên dở giữ DB, vào lại client tự chạy tiếp; popup "Lịch sử chơi" mã **`TU`**, **`SA`** | Hai mã chưa ai dùng (`HistoryRounds.cs:1103`); prompt đặt |
| **C8** | Tài liệu | **Cặp riêng `…-CASCADE`** như prompt và làn respin (R8); `HOP-DONG-SLOT-CC30.md` §15.3, §15.6 chỉ còn dòng trỏ về đây | Ba làn cùng sửa tệp chung một lúc ⇒ xung đột gộp |
| **C9** | Trần một chuỗi? | **Có trần mềm**: Tứ Thần Thú 100 bước một phiên, Santa 50 lần rơi một lượt; từ trần, ô điền mới rút lại (tối đa 1.000 lần) tới khi bàn không còn cụm / cách thắng ⇒ chuỗi kết thúc trong vài bước. RTP đo có trần; trần chạm < 1 trong 1 triệu phiên (đo ở B) | Chu Tước đổi mọi ký hiệu thường thành ký hiệu đặc biệt ⇒ bàn chỉ còn 5 loại ⇒ chuỗi rất dài là có thể. Không trần thì một phiên có thể kéo hàng chục phút |

### 3.2 Tứ Thần Thú (411)

| # | Câu hỏi | Đề xuất | Vì sao / đánh đổi |
|---|---|---|---|
| **TT1** | Rút bàn và ô mới? | Mỗi ô rút độc lập theo **một bảng trọng số** (lượt trả tiền và ô điền như nhau; `K` hiếm), tối đa một bảng cho cả 5 cột; số chốt ở B theo RTP | Client không biết trọng số; bản ghi là kịch bản dàn sẵn |
| **TT2** | Cụm toàn Wild (≥ 4 `K`, không ký hiệu thật)? | **Không trả, không tính thanh**; cụm 1 ký hiệu thật + 3 `K` hợp lệ; một Wild thuộc mọi cụm kề nó (nguồn) | Bảng trả không có hàng Wild (Info_2); "Wild thay thế tất cả" |
| **TT3** | Huyền Vũ (thần thú 1)? | `fr` luôn `"1;2, 3, 4, 5"`, xoá mọi ô `2 3 4 5` như bản ghi | Client chỉ đánh dấu ô theo danh sách |
| **TT4** | Bạch Hổ (thần thú 3)? | Một ký hiệu rút từ `T X Y Z K` (trọng số chốt ở B; bản ghi chọn `K`) cho 13 ô chẵn | Info_6 "1 biểu tượng đặc biệt được chọn ngẫu nhiên" |
| **TT5** | Chu Tước (thần thú 4)? | Như bản ghi (13/13 khung): **mỗi bước, mỗi loại thường ⇒ một loại đích** rút từ `T X Y Z K` (có `K`), áp mọi bước tới hết phiên | Cách khác (mỗi ô rút riêng) client vẽ được, nhưng bản ghi luôn theo loại |
| **TT6** | Thanh Long, thứ tự thần thú, nổ hũ | **Nguồn, không hỏi**: Thanh Long đặt `K` ở 6, 8, 16, 18 (client chỉ thay cột 2, 4); thần thú ra tay theo thứ tự mở, mỗi con một lần, chỉ khi bàn hết cụm; GRAND nổ một lần khi `wst` vượt 350, chuỗi chạy tiếp | Hợp đồng §2.5–§2.7 |
| **TT7** | Thắng lớn | **Nguồn**: client tự tính (≥ 10 × tổng cược khi `isF`); server không gửi `wt`/`bwa`; `eData` không mang `bw:` | Hợp đồng §2.8 |
| **TT8** | Lệnh admin (lượt trả tiền kế của một người)? | **Mở tới thần thú n** (n = 1…4: chuỗi được dẫn tới `wst` ≥ 10 / 30 / 50 / 70) · **Nổ hũ** (chuỗi tới 350) · **Không trúng gì**. Cách dẫn: bàn lượt trả tiền rút có cụm; **chỉ ô điền mới** (chưa ai thấy) rút có chủ đích tới khi đạt mục tiêu, rồi chuỗi kết thúc tự nhiên. Auto thua: lượt trả tiền rút lại tới khi không cụm nào ⇒ phiên xong ngay | Khuôn OD6 cách A: không đổi ô người chơi đã thấy. 350 cần nhiều bước ⇒ lệnh "Nổ hũ" đi qua Chu Tước (bàn toàn ký hiệu đặc biệt ⇒ cụm lớn) |
| **TT9** | Lịch sử hũ `betIds=10-…-60` (chỉ 6/8 mức) | **Bỏ qua** `betIds` (như Na Tra) | Client không cho biết server cũ lọc ra sao |
| **TT10** | Trường 3–5 của mục `scroll` lịch sử | Gửi `0` | Client không đọc |

### 3.3 Santa Hậu Đậu (431)

| # | Câu hỏi | Đề xuất | Vì sao / đánh đổi |
|---|---|---|---|
| **SA1** | Giá mua tính năng? | **100 × tổng cược** (chủ đổi được: một số trong thang); trọng số vòng miễn phí chỉnh để **vòng mua ra 93,5% ± 1 điểm** như lượt thường | Client không có số nào (prefab chỉ chữ mẫu game khác). 100× là mức thường gặp của "mua vòng quay miễn phí" |
| **SA2** | Lượt mua cho gì? | Một **lượt thường có đúng 3 Scatter** (cột 1, 3, 5), phần còn lại rút như thường (có thể thắng, rơi, Santa, Elf), vào **8 lượt**; **góp hũ 1% trên giá đã trả**; lệnh "Vào miễn phí + GRAND" áp được; **auto thua và lệnh "Không trúng gì" không áp** (lệnh đó chờ lượt thường kế); mua ở chế độ thử được (tiền ảo) | Client không có nhánh riêng cho lượt mua: khung phải có 3 `A` và `fg 8`. Góp trên giá: không đổi lõi (`JackpotLadder.Contribution` tính trên `TotalBet`). Auto thua trên lượt mua thì trái điều đã mua |
| **SA3** | Scatter? | **Chỉ cột 1, 3, 5, tối đa một mỗi cột** (như bản ghi k0) ⇒ tối đa 3 ⇒ không có câu "4–5 Scatter"; trong vòng 3 Scatter ⇒ **+5 lượt**, không trần | Info_3 chỉ ghi "Đủ 3 Scatter"; kỳ vọng trúng lại < 1 mỗi vòng ⇒ vòng luôn dừng |
| **SA4** | Wild `K`? | Cột 2–5 (dải hiển thị cột 1 không có `K`), cả lượt thường lẫn miễn phí; thay mọi ký hiệu trừ Scatter, Santa, Elf (Info_5) | — |
| **SA5** | Elf `R2`? | Hệ số 1…5 mỗi Elf (phân bố chốt ở B, nghiêng thấp); nhiều Elf **cộng** (như bản ghi: 3 + 5 = 8); lượt thường: tổng Elf của lượt nhân (dòng + quà) của lượt; miễn phí: cộng dồn cả vòng (nguồn); **không nhân hũ** (nguồn) | Client thoáng hiện tích khi một bước có ≥ 2 Elf — chỉ là hình, tiền theo server (hợp đồng §3.5) |
| **SA6** | Một lần rơi đem tới cả Elf lẫn cách thắng | ~~Thắng trước~~ ⇒ **Elf trước** (sửa 2026-11-19 sau soát K, theo mã client): bàn có Elf ⇒ bước Elf (`eMP*`, `rRe 1`, không `pl`), thắng trả ở bước sau (cách thắng không mất: rơi chỉ bỏ ô Elf, mỗi cột giữ ký hiệu cũ) | Client lấy số của Elf từ `eMP*` của **chính khung nó rơi xuống** (`SlotReel9780.ts:65-69`, `DataStore9780.ts:75, 134`) và lịch sử không vẽ đường thắng nào trên lưới có Elf (`SlotBetTableHistoryDetail9780.ts:71`) ⇒ lưới có Elf luôn phải là bước Elf. Thắng trước làm Elf hiện số 0. Không gửi Elf và `tw` cùng khung (`NormalGameWriter9780.ts:227`) |
| **SA7** | Hai tuần lộc hệ số một lượt | **Nhân** (như client hiện) | Client nhân lần lượt (hợp đồng §3.4.1) |
| **SA8** | Quà của Santa? | Ba loại như Info_2: xu vàng ×0,1–×8 tổng cược, tuần lộc tiền tới ×12, tuần lộc hệ số ×2–×5; tỉ lệ chốt ở B; lượt thường có cả ba (`JP` chỉ miễn phí); **tối đa một Santa mỗi cột** (client không lọc ô trùng) | Bản ghi: xu vàng ×0,1–×0,5, tuần lộc tiền ×10–×12, hệ số ×2, ×5 |
| **SA9** | Hũ và xe trượt tuyết? | Quà `JP` **chỉ ở lượt miễn phí có xe trượt tuyết** (như bản ghi k7 và Info_3 "thỉnh thoảng Santa xuất hiện cùng cơn bão tuyết… có thể may mắn xuất hiện thêm hộp quà Tuần Lộc Mũi Đỏ"); xe thả 2–4 Santa vào các cột rút đều; tần suất chốt ở B | Gắn hũ với cảnh xe làm khoảnh khắc nổ hũ có hình như bản gốc |
| **SA10** | `eData` (`gp:`, `bw:`) | **Không gửi `ed`** (giữ ngưỡng "quà mạnh" và 20/50/80 mặc định của client); `ec` = `""` (bắt buộc là chuỗi) | `gp:` chỉ là hiệu ứng; thiếu `ec` ⇒ client vỡ lúc vào |
| **SA11** | Ô client không đọc | `ss` của bước rơi ở lượt thường = **81**; gửi `fm`, `rta` như bản ghi | Lịch sử coi `ss` chứa `1` là thường; `fm`/`rta` vô hại |
| **SA12** | Thắng lớn | `bwa` = tiền của lượt ở bước cuối khi ≥ 20 × tổng cược (không gồm hũ), kèm `wt` (L4 của làn respin) | Client chỉ dựa `bwa` |
| **SA13** | Lệnh admin? | **Vào miễn phí** (lượt trả tiền có 3 Scatter) · **Vào miễn phí + GRAND** (một lượt miễn phí rút có xe trượt tuyết + quà `JP`) · **Không trúng gì**; auto thua: lượt thường rút lại tới khi không cách thắng, không Elf, không Santa, < 3 Scatter | Khuôn BN7 / OD6 |
| **SA14** | Vá client 3 effect (12 material) | Dựng `ccf86e34-…` (10 material: nút quay, chuyển cảnh, cây hệ số, khung hũ, bảng tổng, số thắng, nổ rơi tầng, sắp vào, đường thắng, Santa rơi) theo họ **JPG + mặt nạ** của `go88_reverse` (`g9710`, `g9831`, cùng tên `JPG_Texture`/`JPG_Mask_Texture`). Hai effect thắng lớn (`3cee06de`) và cảnh hũ (`be29d5a6`) **không có bản gốc**: viết bản tối giản — ảnh × mặt nạ, bỏ quét sáng / dải màu | Người chơi **thấy** ⇒ cần duyệt (CLAUDE.md §7). Không vá: các phần đó không bao giờ hiện (như Na Tra trước vá #33). **Lead cấp số vá #58** (2026-11-19), ghi VA-CLIENT với dấu CHỜ GÓI |

## 4. Lõi họ thêm gì (tầng họ, không ghi gid; Na Tra, Ông Đồ, ba bản respin không đổi hành vi — test có sẵn xanh không sửa)

| # | Thêm | Ở đâu | Vì sao |
|---|---|---|---|
| **K1** | **`Tumble`** — phép rơi thuần trên lưới theo cột: bỏ một tập ô, ô còn lại giữ thứ tự dồn xuống đáy, ô mới lấp từ hàng 0 (hàm điền tiêm vào); trả lưới mới và ô nào là mới | `Games.Slots/Cc30/Tumble.cs` | Đúng cách cả hai client vẽ (hợp đồng §1.2); hai bản dùng chung một chỗ đúng — sai một lần là client hiện khác dữ liệu |
| **K2** | Mua tính năng = **mức phụ có giá**: thang Santa `BetLadder(coins, extraCoins: [20, 20 × giá], firstExtraKey: 0)` ⇒ `bId "<k>1"`, `TotalBet` = giá × tổng cược | dữ liệu của bản (`Santa/`), **không đổi lõi** | Kho phiên trừ `TotalBet`, góp hũ trên `TotalBet`, `total_bet` của phiên = giá: đúng tiền đã trả mà không thêm mã tiền. Khung ghi `eb "0;1,1;<giá>"` |
| — | `rg` (L1), mức thứ 10 khoá `a` (L2), `wt`/`bwa` (L4) | **của làn respin, đã trên `main`** (`PlayCommand.Respin`, `BetLadder.KeyOf`, `Cc30SlotFrame.WinType`) | Santa cần cả ba; không viết bản thứ hai |
| — | Mang sang theo mức cược | **không dùng** | Thanh Tứ Thần Thú về 0 mỗi lượt trả tiền; Santa không có tiến trình nào |
| — | Đọc cụm (Tứ Thần Thú) | `Games.Slots/TuThanThu/` (của bản, không phải tầng họ) | Một bản dùng ("đơn giản trước") |

## 5. Đường tiền — không đổi

- Lượt trả tiền (`ng`, kể cả lượt mua): như THIET-KE-SLOT-CC30 §5.1 — một giao dịch: ví `−S + W`, hũ của mức `+C`, nhà cái `+(S − C) − W`; `S` = tổng cược,
  hay giá mua.
- Mỗi lần rơi (`fg` của Tứ Thần Thú, `rg` của Santa), mỗi lượt miễn phí (`fg` của Santa), mỗi bước thần thú: như §5.2 — có tiền thì một giao dịch sổ cái
  khoá `cc30slot:<phiên>:<v>` (ví `+W (+J)`, hũ `−J + T`, nhà cái `−W − T`); không tiền thì chỉ cập nhật phiên + chèn bước; luôn
  `UPDATE … WHERE version = v − 1 AND status = 1`, kiểm 1 dòng. Bước sau **không bao giờ** góp hũ hay trừ ví (`ck_cc30_slot_step_paid_spin` có sẵn).
- Hũ nổ ở bước hiện nó: Tứ Thần Thú ở bước `fg` làm `wst` vượt 350; Santa ở lượt miễn phí có quà `JP`. Khung mang đúng số hũ đã trả.
- Chống trùng (`cId`), gửi lại, `glt`, kết quả không rõ: như §5.3. Ví: `Cc30Session.TellWalletAsync` khi phiên xong (có sẵn).
- Kịch bản hỏng (PostgreSQL thật), mỗi bản: chuỗi dài (≥ 20 bước) mỗi bước có tiền đúng một giao dịch, bước không tiền không có giao dịch; lần rơi gửi lại
  cùng `cId` ⇒ khung đã lưu, không tiền lần hai; giết phiên DB giữa bước rơi có tiền ⇒ không gì đổi; hai lệnh rơi cùng lúc ⇒ một bước; hũ nổ giữa chuỗi
  rồi chuỗi chạy tiếp; lệnh sai lượt (`rg` khi chờ `fg`, `fg` khi chờ `rg`) bị từ chối không ghi. Santa thêm: lượt mua trừ đúng giá, ví thiếu giá ⇒ `0001`.

## 6. Lược đồ

| Migration | Nội dung | Dấu EF (đề xuất) |
|---|---|---|
| **V410** `cc30slot_tuthanthu` | 8 hũ 411 (mầm 1.000 × tổng cược, góp 100 phần vạn); công tắc 411 **đóng**; `game.session_game` 411 | `20261120120000_Cc30SlotTuThanThu` |
| **V411** `cc30slot_santa` | 10 hũ 431 (mầm 500 × tổng cược, góp 100); công tắc 431 **đóng**; `session_game` 431. Cần V390 (`bet_level` 1…10) và V391 (lệnh 5) — đã trên `main` | `20261120121000_Cc30SlotSanta` |

- Dải dấu được cấp (`20261112120000`) xếp **trước** dấu mới nhất của `main` (`20261120112000_Cc30SlotBiNgo`, 2026-11-19) ⇒ đề xuất `2026112012xxxx`;
  đóng dấu lại sau dấu mới nhất của `main` lúc bàn giao.
- Không đổi hàm nén: cùng RefKind 25, V281 đã xử lý (prompt). Không loại tài khoản / tham chiếu mới (AK 67, RK 25 dùng chung).
- Lệnh admin, auto thua: bảng `game.cc30_slot_force` / `cc30_slot_lever` có sẵn; `kind` của bản (§7, §8).

## 7. Tứ Thần Thú (411) — luật server

- Mã: `Games.Slots/TuThanThu/` (`TuThanThuGame : ICc30Slot`, cụm, thần thú, trọng số), `Platform.GameHost/Games/Slots/TuThanThu/TuThanThuFrames.cs`.
- Thang: 8 mức tổng 1.000 … 500.000 (Info_1); `CoinBet(level, 0, coin = tổng / 20, coins = 20)` như Frankenstein; tiền dòng = xu × giá xu; `mb` = tổng cược.
- **Lượt trả tiền**: rút 25 ô ⇒ đọc cụm (vùng liên thông 4 hướng của S ∪ `K`, ≥ 4 ô, có ít nhất một S; Wild thuộc mọi cụm kề) ⇒ trả theo bảng 12 bậc
  (hợp đồng §2.3) ⇒ `wst` = Σ số ô các cụm ⇒ thần thú mở theo ngưỡng 10 / 30 / 50 / 70 ⇒ có cụm hoặc có thần thú chờ: `fRe` và bước kế `fg`.
- **Mỗi `fg`** là một trong hai:
  - **bước rơi** (khung trước có cụm): `Tumble` bỏ ô các cụm, điền ô mới; Chu Tước đang chạy thì đổi ký hiệu thường (`mx0` → `mx`); đọc cụm;
  - **bước thần thú** (bàn hết cụm, còn con chờ): khung trước mang `uf`; khung này mang `fr` và lưới sau tính năng; đọc cụm.
  - `fRe` = (1 nếu bàn còn cụm) + số thần thú mở chưa ra tay; hết cả hai ⇒ khung cuối `isF "T"`.
  - `wst` vượt 350 lần đầu ⇒ nổ GRAND ở bước đó (`jp`), chuỗi chạy tiếp.
- **Trạng thái phiên** (`state`, JSON của bản): lưới hiện tại, ô bỏ ở bước kế, `wst`, thần thú đã mở / đã ra tay, Chu Tước chạy chưa, đã nổ chưa, số bước,
  tiền các bước `fg` (`fa`), kế hoạch lệnh admin nếu có. Mọi số tiền ở cột có kiểu (họ).
- **Khung**: hợp đồng §2.6–§2.10 — `pl` cụm, `wst`, `wf`, `uf` (số), `fr`, `mx0`, `fRe`, `fa`, `jp` mảng (client đọc phần tử đầu, chỉ ở `s` 2); `jg`:
  `mb` 8 mức, `eData` `"1;10,2;30,3;50,4;70,5;350"` (không đoạn lạ), `jp` 8 khoá; nối lại = thân khung cuối + `rf`.
- **REST** (hợp đồng §2.12): chi tiết `size=4`, `paylines` là **chuỗi** kiểu Java, `result.configFeature` bắt buộc, `usingFeature`, `numberWinFeatures`,
  `totalWinSymbol`, `scroll` chỉ số liên tiếp; `dn` bắt buộc ở lịch sử hũ (`kts_9966`).
- Kiểm bằng bản ghi: **23 khung tái hiện từng số** (cụm — tập ô và thứ tự —, tiền, `wst`, `wf`, `uf`, `fr`, `fRe`, trọng lực, Chu Tước, `jp`, `wat`).
- Không vá client: bundle không thiếu effect (VA-CLIENT #33 "Còn lại" không có 9948).

### 7.1 Quyết định bước B (2026-11-19)

Mã: `Games.Slots/Cc30/Tumble.cs` (K1), `Games.Slots/TuThanThu/` (`TuThanThuSymbols`, `TuThanThuPaytable`, `TuThanThuClusters`, `TuThanThuOdds`,
`TuThanThuGame`). Bài: `TuThanThuRecordedTests` (23 khung), `TuThanThuRulesTests`, `TuThanThuRtpTests` (`backend/tests/Games.Slots.Tests/`).

**Rút từ nguồn (không phải lựa chọn):**
- Cụm, thứ tự dòng `pl`, bảng trả 8 × 12 bậc, trọng lực, `wst` (Wild đếm lại ở mỗi cụm), `wf`, `uf`, `fr`, `fRe` = (1 nếu còn cụm) + số thần thú mở
  chưa ra tay, `fa`, `wat`: **khớp từng số cả 23 khung** của bản ghi (bài C# lặp lại bộ kiểm Python của bước đọc).
- Thần thú ra tay **một bước riêng**, chỉ khi bàn hết cụm (hợp đồng §2.6.3); Chu Tước đổi ngọc ở **mọi** bước sau nó, `mx0` là bàn trước khi đổi (ở bước
  đầu của Chu Tước `mx0` = `mx`).
- GRAND chỉ nổ ở bước sau: một bàn cộng tối đa 8 × 25 = 200 vào thanh (mỗi ô một cụm của ký hiệu đó, mỗi Wild tối đa một cụm mỗi ký hiệu), dưới 350.
- Thang: coin = tổng / 20, `BetLadder([50 … 25.000], [20], firstExtraKey: 0)`; hũ mầm 20.000 xu = 1.000 × tổng cược, góp 100 phần vạn.

**Lựa chọn của làn (theo đề xuất đã duyệt):**
- TT1 một bảng trọng số cho mọi ô (lượt trả tiền và ô điền); TT4 Bạch Hổ rút `T X Y Z K` = 30 / 25 / 20 / 15 / 10; TT5 Chu Tước rút đích cho từng loại
  ngọc có trên bàn, `T X Y Z K` = 30 / 30 / 30 / 30 / 1 (đích đều làm hũ thưa hơn: đích nghiêng `K` đẩy hũ lên 1 trong 20 nghìn lượt).
- C9 trần mềm 100 bước sau: từ đó ô mới rút lại (tối đa 2.000 lần) tới khi bàn hết cụm. Mô phỏng chưa chạm trần lần nào (chuỗi dài nhất ~60 bước).
- TT8 lệnh dẫn chuỗi: bàn lượt trả tiền rút có cụm; mỗi bước sau (ô mới, ký hiệu của Bạch Hổ, đích của Chu Tước, ô điền của Huyền Vũ) rút lại tới khi
  chuỗi còn đi tiếp — còn cụm, hoặc còn thần thú được mở. Thanh Long không rút gì ⇒ bước **trước** nó được rút lại tới khi 4 Wild của nó tạo cụm (hoặc mở
  Bạch Hổ): không có thì chuỗi chết ở thanh 30–49 (bài đỏ lần đầu đã bắt được). Lệnh xong khi thanh đạt mức; chuỗi sau đó tự nhiên.
- Auto thua và lệnh "Không trúng gì": bàn lượt trả tiền rút lại tới khi không có cụm nào ⇒ phiên xong ngay.

**RTP** (C3): mô phỏng 20 triệu lượt trả tiền qua đúng các bước của game (xoshiro hạt 411, Release, mức 1; mọi mức như nhau vì mọi số tính theo xu,
mầm hũ cũng vậy). Trọng số ô `2 3 4 5 T X Y Z K` = 308 / 278 / 238 / 208 / 170 / 144 / 120 / 96 / 83, chọn bằng quét (bàn nhạt hơn ⇒ RTP tụt rất nhanh:
`K` 40 → 45 trên cùng bảng đẩy 89% lên 140%).

| Phần | 20 triệu lượt |
|---|---|
| Lượt trả tiền | 33,18% |
| Rơi trước khi thần thú nào ra tay | 10,45% (có chuỗi 1 trong 1,72 lượt, trung bình 2,35 bước) |
| Từ khi thần thú ra tay | 46,80% (Huyền Vũ 1 trong 5 lượt, Thanh Long 1 trong 32, Bạch Hổ 1 trong 54, Chu Tước 1 trong 124) |
| GRAND (mầm + 1% góp) | 3,30% (459 lần nổ ⇒ 1 trong 43.600 lượt) |
| **Tổng** | **93,73% ± 0,09%** |

- Chuỗi dài nhất 65 bước; trần 100 không chạm lần nào. 93,73% cao hơn 93,5% 0,23 điểm (trong ± 0,5 của đề xuất); muốn sát hơn thì tăng nhẹ trọng
  bốn ngọc (310 / 280 / 240 / 210 cho 93,19% ở 4 triệu lượt).
- Đột biến (đã khôi phục): **MC1** Wild chỉ vào một cụm ⇒ 5 bài đỏ (bản ghi: cụm, tiền, rơi); **MC2** ô mới điền ở đáy cột ⇒ 5 bài đỏ (bản ghi: rơi,
  thần thú; phép kiểm tính chất); **MC3** thần thú ra tay khi bàn còn cụm ⇒ 2 bài đỏ (phép kiểm tính chất — bài phát lại bản ghi tự chọn đường nên không
  thấy; vì thế có phép kiểm tính chất trên 6.000 chuỗi).
- 🟢 **Bước C, D xong (2026-11-19):** V410 (8 hũ, công tắc 411 đóng, `session_game`), dấu `20261120120000_Cc30SlotTuThanThu`; `Cc30SlotSchemaTests`,
  `TuThanThuSessionStoreTests` (chuỗi dẫn tới Chu Tước: mỗi bước có tiền một giao dịch, bước sau không góp hũ; GRAND nổ ở bước `fg`, hũ về mầm, chuỗi chơi
  tiếp; sai lượt; gửi lại; 20 lệnh cùng lúc; giết ở mọi điểm), `GameSwitchTests` (đếm 54), `LiveMigrationTests` (4 danh sách) — PostgreSQL thật, 67/67.
  Kho phiên không đổi một dòng.
- 🟢 **Bước E–I xong (2026-11-19):**
  - E: `TuThanThuFrames` + một dòng đăng ký; khung vàng 23/23 khung; socket thật một host (`TuThanThuGatewayTests`). MC4, MC5 đỏ.
  - F: chơi thử chung, `TuThanThuTrialTests`.
  - G: lịch sử `TU` ("Rơi tầng n bước, nổ hũ GRAND"; truy vấn chung thêm một cột đếm `fg`); đối soát của họ đọc 411 như có sẵn. 9/9 bài của cả họ.
  - H: chi tiết lịch sử dùng chung nhận `size` (mặc định 1, tối đa 10) và trả `total` **chỉ khi xin nhiều bước**. Bí Ngô đọc một `total` vắng
    (`SlotBetHistoryDetail9801.ts:158, 180-189`) nên phải giữ nguyên. Bài lịch sử REST của Na Tra, Ông Đồ, Bí Ngô xanh không sửa. MC6 đỏ.
  - I: `VERSIONS` (6 kiểu lệnh TT8), `CC30_IDS` += 411; `tsc` + `vite build` sạch; bài admin 7/7.
  - J: **không chạy client thật** — chủ dự án thử theo `HUONG-DAN-THU-TU-THAN-THU.md` (ý chủ dự án: viết mã trước, chủ tự thử).
  - K: soát đối kháng 1 vòng — không lỗi tiền, không lỗi dây; một chốt thiếu (lưới thần thú trên lượt rút thật) đã thêm và đột biến thử; vòng rút lại
    của lượt trả tiền chặn bằng `Tries`; bài RTP ngắn ghim chính số của nó. Biên bản: `NHAT-KY.md` 2026-11-19.

## 8. Santa Hậu Đậu (431) — luật server

- Mã: `Games.Slots/Santa/` (`SantaGame : ICc30Slot`), `Platform.GameHost/Games/Slots/Santa/SantaFrames.cs`.
- Thang: 10 mức tổng 1.000 … 1.000.000 (Info_6), khoá `1`…`9`, `a`; `CoinBet(level, 0, coin = tổng / 20, coins = 20)`; mua: `CoinBet(level, 1, coin,
  20 × giá)` (K2). `mb` = tổng cược; `eb` = `"0;1,1;<giá>"` (bắt buộc có `0;1`).
- **Một lượt** (lượt trả tiền, lượt mua, hay một lượt miễn phí) = một chuỗi bước:
  1. bước đầu (`ng` hoặc `fg`): rút 20 ô (Scatter cột 1, 3, 5; tối đa một Santa mỗi cột; xe trượt tuyết ở miễn phí);
  2. có Elf ⇒ `eMP*`, `rRe 1` (SA6: Elf trước); không Elf ⇒ đọc 1024 cách (`WaysTable`, 4 hàng, Wild cột 2–5): có cách thắng ⇒ `pl`, `tw`, `ctw`, `rRe 1`;
  3. mỗi `rg` (`s` 8, `ss` 81 / 82): `Tumble` bỏ ô `tw` (hay ô Elf), điền; đọc lại;
  4. **bước cuối** (không `rRe`): Santa mở quà (mọi ô từ hàng 0 tới Santa trong cột của nó: `mx0*` → `mx`, `iC*`, `mul*`, `JP`), Elf nhân, Scatter đủ ⇒
     `fg 8` hay +5, hũ nếu có `JP`; `cfa`/`cna` = (dòng + quà) × max(1, Elf); `wa` = phần tăng so với bước trước của lượt (hợp đồng §3.6).
- **Trạng thái phiên**: pha (lượt thường / miễn phí), lưới, ô bỏ ở bước kế, tiền dòng và quà của lượt đang chơi, Elf của lượt / cộng dồn vòng, lượt còn /
  tổng, số khung có `rRe` (`rta`), đã nổ chưa, kế hoạch lệnh admin.
- **Khung**: hợp đồng §3.1–§3.13 — `pl` 6 trường (≥ 5 bắt buộc), `s`/`ss`, `rRe`, `cfa`/`cna`, `eMF`/`eMN`, `iCF`/`iCN`, `iFA`/`iNA`, `mulF`/`mulN`,
  `sMP` (chỉ khung `fg`), `mx0F`/`mx0N` (chỉ bước cuối), `bwa` (+ `wt`), `jp` (phải đi cùng ô `JP`); `jg`: `ec ""`, `eb`, `mb` 10 mức khoá `a`, `jp`
  10 khoá; nối lại theo §3.13 (luôn `nMx`).
- **REST** (hợp đồng §3.15): `mode` bắt buộc (`normal` / `free` / `respin`), `matrixFormat [4,4,4,4,4]`, `metaDataDetail` (khoá ngắn, `ss` bắt buộc),
  `metaData.eb` (bội số mua; lượt thường 1).
- Kiểm bằng bản ghi: **13 khung tái hiện từng số** (`pl`, `tw`, trọng lực 4 lần rơi, quà, `iFA`, `cfa`, `wa`, `eMF`, `bwa`, `jp`, `wat`, ví).
- Vá client: SA14 (số lead cấp), nhánh client `cc30-cascade/client` từ `origin/main` của repo client, worktree `H:\client-cc30-cascade`; không build khi đang
  có Cocos khác chạy.

### 8.1 Quyết định bước B, C, E (2026-11-19)

Mã: `Games.Slots/Santa/` (`SantaSymbols`, `SantaLines`, `SantaOdds`, `SantaGame`), `Platform.GameHost/Games/Slots/Santa/SantaFrames.cs`, V411. Bài:
`SantaRecordedTests` (13 khung), `SantaRulesTests`, `SantaRtpTests` (`backend/tests/Games.Slots.Tests/`), `SantaFramesTests` (GameHost).

**Rút từ nguồn (không phải lựa chọn):**
- 1024 cách (`WaysTable.Read(cells, 4, K)`), bảng trả Info_5, trọng lực, quà từ hàng 0 tới Santa, `iFA` = Σ tiền quà × Π hệ số tuần lộc, Elf **cộng**
  (3 + 5 = 8), (dòng + quà) × max(1, Elf) ở bước cuối, `wa` = phần tăng, `fRe`/`fta`/`eMF`/`rta`/`bwa`/`jp`/`wat`: **khớp từng số cả 13 khung**.
- Thứ tự dòng `pl` của server cũ: theo **hàng đầu tiên ký hiệu đứng ở cột 1**, từ trên xuống (k2 `2` rồi `3`, k9 `5` rồi `4`, k10 `9` rồi `7`) — không theo
  bảng trả. Bài khung vàng bắt được ở lần chạy đầu.
- Danh sách quà (`iCF`, `mulF`) server cũ gửi theo thứ tự HashMap của Java (ô 16 trước ô 4, k7); client đọc thành bảng tra ⇒ ta gửi theo ô tăng dần, bài
  so như tập hợp. `jpAmt`: server cũ gửi lại ở mọi khung sau lần nổ, client chơi bỏ (SADS:57), lịch sử chỉ đọc ở bước nổ ⇒ ta gửi ở khung nổ.

**Lựa chọn của làn (theo đề xuất đã duyệt):**
- Lượt thường: trọng số mỗi ô `2 3 4 5 6 7 8 9 B C` = 30 / 40 / 50 / 60 / 70 / 90 / 90 / 110 / 110 / 110, Wild 19 (cột 2–5), Scatter 26 (cột 1, 3, 5), Santa 1,
  Elf 3. Miễn phí: cùng ký hiệu trả, Wild 32, Scatter 20, Santa 9, Elf 8. Elf ×1…×5 = 40 / 30 / 15 / 10 / 5. Quà: xu vàng 70 / tuần lộc tiền 20 / tuần lộc
  hệ số 10; xu vàng 2…160 xu (×0,1…×8 tổng cược), tuần lộc tiền 20…240 xu (×1…×12), hệ số ×2…×5. Xe trượt tuyết 6% lượt miễn phí, thả 2 / 3 / 4 Santa
  = 50 / 35 / 15; quà `JP` 2% lượt có xe.
- Hai núm chỉnh sau khi đo, mỗi lần một núm:
  - **quà `JP` 1,5% → 2%** (lượt mua đo 91,76% ± 0,69 ở 1,5%, ngoài 93,5 ± 1 của SA1; quét 4 cách trên 500 nghìn lượt mua: JP 2,2% ⇒ 93,89%, Santa 10 ⇒
    94,40%, xe 7,5% ⇒ 103,3%; chọn một núm, ít đổi lượt thường nhất);
  - **Wild lượt thường 20 → 19** sau khi đổi sang Elf trước (SA6): thắng chờ Elf bay đi rồi lớn thêm khi rơi ⇒ lượt thường lên 94,68% ± 0,46 (ngoài ± 1);
    quét 5 cách trên 2 triệu lượt phần lượt thường (độ lệch ± 0,16): Wild 19 ⇒ 64,57%, Wild 18 ⇒ 63,11%, Elf 2 ⇒ 63,14%, ký hiệu thấp nặng hơn ⇒ 65,22%.
- C9 trần mềm 50 lần rơi mỗi lượt: từ đó ô mới rút lại (tối đa 2.000 lần) tới khi bàn hết thắng và hết Elf. Ô còn lại vẫn có thể thắng khi rơi ⇒ trần mềm
  (bài: trần 2 ⇒ chuỗi dài nhất 4). Mô phỏng 20 triệu lượt: chuỗi dài nhất 16, không chạm trần.
- Trần tiền một lượt: 100.000 tổng cược (`SantaGame.MostSpinCoins`, 2.000.000 xu) cho quà và cho (dòng + quà) × Elf — tuần lộc hệ số nhân nhau, Elf vòng
  miễn phí cộng không giới hạn ⇒ không có trần thì một lượt cực hiếm vượt 2^53 − 1 trên dây (luật 13) và `checked` ném ở bước đó ⇒ phiên kẹt mãi. Odds
  không bao giờ chạm (lượt 1.000 tổng cược đã hiếm hơn một phần chục triệu); chủ dự án muốn trần thắng thật (vd. 5.000×) thì đổi một số.
- Lệnh: "Vào miễn phí" đặt 3 Scatter (cột 1, 3, 5) lên lưới rút; "+ GRAND" rút trước lượt nổ trong 8 lượt đầu, lượt đó luôn có xe (kể cả khi không cột nào
  trống: khi đó cột 2, 4 đã có Santa) và một quà là `JP`; lệnh đi qua các lần rơi của lượt trả tiền tới bước cuối mở vòng. "Không trúng gì" và auto thua:
  lượt trả tiền rút lại tới khi không thắng, không Elf, không Santa, < 3 Scatter; quá `Tries` thì lấy lưới rút, lệnh chờ lượt sau. Lượt mua không nhận auto
  thua, chỉ nhận "Vào miễn phí + GRAND".

**RTP** (C3, SA1): mô phỏng qua đúng các bước của game (xoshiro hạt 431 / 432, Release, mức 1; mọi mức như nhau vì mọi số tính theo xu, mầm hũ cũng vậy).

| Phần | 20 triệu lượt trả tiền | 500 nghìn lượt mua (giá 100 × tổng) |
|---|---|---|
| Dòng + quà của lượt trả tiền | 64,65% | — |
| Vòng miễn phí | 26,18% (1 trong 322 lượt, 8,06 lượt mỗi vòng) | 87,08% (cả lượt mua mở vòng) |
| GRAND (mầm 500 × tổng + 1% góp) | 2,45% (579 lần nổ ⇒ 1 trong 34.500 lượt) | 5,83% (4.829 lần ⇒ 1 trong 104 lượt mua) |
| **Tổng** | **93,27% ± 0,40%** | **92,91% ± 0,62%** |

- Độ lệch lớn (Elf cộng dồn cả vòng nhân mọi quà): lượt chạy ngắn mặc định của bài (100 nghìn / 4 nghìn) ra 87,22% ± 2,35 / 86,34% ± 3,39 — bài ghim
  chính hai số này (± 0,05 điểm) và đòi lần chạy nào cũng trong 5σ của lần dài.
- Đột biến (đã khôi phục): **MC7** Elf nhân thay cộng ⇒ 2 bài đỏ (bản ghi k5 ×15 thay ×8; RTP); **MC8** quà chỉ ở ô Santa ⇒ 4 bài đỏ (bản ghi: ô quà,
  tiền; trần mềm; RTP); **MC10** `pl` 4 trường ⇒ 4 bài khung đỏ; **MC11** Elf và thắng cùng bước: ở luật ⇒ phép kiểm tính chất của luật đỏ (khung không đổi
  vì bộ viết khung chỉ gửi Elf ở khung không thắng — chốt thứ hai), ở bộ viết khung ⇒ 2 bài khung đỏ (phép kiểm tính chất 3.000 phiên, bản ghi); **MC12**
  `ec` vắng ⇒ bài `jg` đỏ.
- Lỗi thật mà phép kiểm tính chất bắt được: lệnh GRAND mất khi lượt trả tiền còn rơi trước bước cuối (`jackpotAt` chỉ đi ở bước đầu) — đã sửa, chuỗi rơi
  mang lệnh theo.
- **Soát đối kháng K (1 vòng, agent độc lập đọc mã + client):** tiền, máy trạng thái, khoá dây, phát lại đúng. Sửa:
  - (vừa–cao) **SA6 đảo lại: Elf trước.** Thắng trước để Elf nằm trên lưới khung thắng không có `eMP*` ⇒ client cho Elf số 0 khi rơi xuống
    (`SlotReel9780.ts:65-69`) và lịch sử bỏ mọi đường thắng của bước đó (`SlotBetTableHistoryDetail9780.ts:71`). Mã client trả lời câu "chưa có nguồn".
    Thêm vào hai phép kiểm tính chất (luật, khung + phiên dở): mọi Elf trên lưới nằm trong `eMP*` của khung đó. **MC13** đưa thắng trước lại (luật /
    khung phiên dở) ⇒ mỗi chỗ một bài đỏ. RTP đo lại, Wild lượt thường 20 → 19 (trên).
  - (thấp) Trần tiền một lượt (trên); **MC14** bỏ trần ⇒ bài trần đỏ (tràn số).
  - (thấp, hết sau khi đổi Elf trước) trần mềm vô hiệu khi Elf cũ còn trên lưới.
  - (thấp, để lại) phiên dở ở lượt miễn phí **cuối** giữa lúc rơi không có `fg` lẫn `fRe` ⇒ client `UPDATE_SPINTIMES(undefined)`; khung sống của lượt cuối
    cũng không có `fRe` (bản ghi k12) ⇒ coi là hình.
  - Hai bài tự giả định "bước đầu của lượt mua đã mở vòng" (đúng khi lượt không rơi) — sửa: kiểm 3 Scatter và lượt miễn phí sau khi chơi hết.
- 🟢 **Bước C:** V411 (10 hũ GRAND, công tắc 431 đóng, `session_game`), dấu `20261120160000_Cc30SlotSanta` (đóng lại lúc bàn giao, sau `20261120150000_Cc30SlotTayDu` của main; Frankenstein lấy `20261120140000`);
  `Cc30SlotSchemaTests` 14/14, `GameSwitchTests` 35/35 (đếm ở **cả hai** chỗ đếm: 56, sau khi gộp Frankenstein + Tây Du 58), `LiveMigrationTests` 12/12 (4 danh sách) — PostgreSQL thật.
- 🟢 **Bước E (phần khung):** `SantaFrames` + một dòng đăng ký; khung vàng 13/13 khung từng khoá; phiên dở (`nMx` lưới lượt trả tiền — phiên giữ nó khi mở vòng,
  như Na Tra / Ông Đồ —, `fMx`, `fg` trước lượt đầu, `rRe` + `tw`/`rLn` hay `eMPF`); lịch sử (`mode`, `respin`, `metaDataDetail`, `metaData.eb`); phép kiểm tính
  chất 3.000 phiên rút (thường, mua, lệnh GRAND).
- 🟢 **Bước D–I:**
  - D: `SantaSessionStoreTests` 10/10 (giá mua + góp 1% giá, ví thiếu từ chối không ghi, `rg`/`fg` luân phiên, GRAND ở lượt có xe, gửi lại, 20 lệnh cùng
    lúc, giết ở mọi điểm); MC9 đỏ.
  - E: `SantaGatewayTests` một host thật (vào game, vòng có lệnh GRAND chơi `rg`/`fg` như client, nối lại socket mới, mua, `glt`, REST, đóng game).
  - F: `SantaTrialTests` (`rgt`, `fgt`, mua thử, 10 hũ ảo góp 1% chi phí).
  - G: lịch sử hồ sơ `#SA…` ("Vòng miễn phí" / "Mua vòng miễn phí", "nổ hũ GRAND"); đối soát của họ đọc 431 như có sẵn, giá mua sai bị nêu.
  - H: dòng danh sách lịch sử có `metaData.eb` (100 lượt mua, 1 lượt thường; mặc định của giao diện khung, các bản khác không đổi).
  - I: `VERSIONS` 431 (10 mức, GRAND, 3 kiểu lệnh), `CC30_IDS` += 431; `tsc` + `vite build` sạch; `Cc30SlotAdminTests` 9/9.
  - J: không chạy client thật (chủ thử theo `HUONG-DAN-THU-SANTA.md`); vá client #58 CHỜ GÓI.

## 9. Plan

Làn `H:/game-cc30-cascade`, nhánh `game/cc30-cascade` (đẩy `origin game/cc30-cascade`, không bao giờ `main`), V410–V419, AccountKind 67, RefKind 25. Test có DB:
`C:\pg-test` cổng 55433, chuỗi kết nối chỉ trong biến môi trường `ConnectionStrings__PlatformTest`; chỉ lớp test của phần đổi, từng lệnh một,
`dotnet test --project <dự án test> --filter-class "<lớp đầy đủ>"` và **đọc dòng total ≠ 0**. Mỗi bước: `NHAT-KY.md`, thuật ngữ `CLAUDE.md`, commit, đẩy.
Đột biến **MC1–MC12** (≤ 12 cả làn, chỉ mã luật / tiền / dây mới). Soát đối kháng 1 vòng mỗi bản (vòng 2 chỉ khi có lỗi cao về tiền). Test Na Tra, Ông Đồ
(và ba bản respin khi đã trên `main`) chạy cùng lớp trên nhánh **và** trên `origin/main` để chứng minh không đỏ.

### 9.1 Tứ Thần Thú (kèm K1) — code được ngay khi duyệt

| Bước | Việc | Verify (hiện vật) | Đột biến |
|---|---|---|---|
| **B** | `Cc30/Tumble.cs` (K1); luật thuần `TuThanThu/` (cụm, bảng trả, thanh, 4 thần thú, chuỗi, trần C9, lệnh TT8, auto thua) | **23 khung bản ghi tái hiện từng số**; bảng trả 8 × 12 bậc khớp ảnh; RTP mô phỏng ≥ 20 triệu lượt ± 1σ + tần suất từng thần thú, GRAND, độ dài chuỗi, trần; `GameRulesPurityTests`; test Na Tra, Ông Đồ xanh không sửa | MC1 Wild chỉ thuộc một cụm ⇒ `wst`/tiền lệch bản ghi · MC2 ô mới điền ở đáy cột ⇒ trọng lực đỏ · MC3 thần thú ra tay ngay sau khung có `pl` |
| **C** | V410 + dấu EF | `LiveMigrationTests`; `GameSwitchTests` (411 đóng, đếm +1); 8 hũ khớp `TuThanThuGame.Pools`; `session_game` có 411 | (thuộc D) |
| **D** | Kho phiên: không đổi mã; bài kho của bản trên DB thật | Chuỗi ≥ 20 bước: mỗi bước có tiền đúng một giao dịch, bước không tiền không giao dịch, tổng bút toán 0; GRAND nổ ở bước `fg`, về mầm; gửi lại cùng `cId`; giết phiên giữa bước; hai `fg` cùng lúc | — |
| **E** | `TuThanThuFrames` + đăng ký (`Cc30Slots.All`, hosting) | Socket thật: `jg` (`mb`, `eData`, 8 `jp`), `ng` ⇒ chuỗi `fg` ⇒ hết, `glt`, rớt giữa chuỗi rồi vào lại (`rf`), công tắc đóng ⇒ `0029`; khung vàng bản ghi (chép nguyên byte, SHA-256); Na Tra / Ông Đồ / năm game cc30 xanh không sửa | MC4 `uf` gửi chuỗi · MC5 `eData` thêm đoạn `bw:` |
| **F** | Chơi thử (`ngt`, `fgt`, `lgt`) | Đúng hình bản ghi (`trialJpl` 8 hũ + `snT`); không dòng DB, không bút toán | — |
| **G** | Đối soát (kiểm cc30 có sẵn theo `game_id`), lịch sử `TU` (`HistoryWords.Cc30Result`: thần thú mở, nổ hũ), `game-status` | Đối soát sạch sau buổi chơi có chuỗi dài; chữ lịch sử | — |
| **H** | REST (chi tiết `size=4`, `paylines` chuỗi, `configFeature`, `scroll`, lịch sử hũ `kts_9966` có `dn`) | Test trên DB thật | MC6 `paylines` gửi mảng |
| **I** | Admin: `VERSIONS` (8 mức, GRAND, kiểu TT8), `CC30_IDS` += 411 | Lệnh áp đúng (chuỗi tới mục tiêu, không đổi ô đã thấy); endpoint thật; `tsc`, `vite build` | — |
| **J** | Client thật cục bộ (`e2e/tuthanthu-local.mjs` + flow): chuỗi rơi, mở 4 thần thú bằng lệnh, GRAND bằng lệnh, rớt mạng giữa chuỗi, về sảnh giữa chuỗi rồi vào lại, lịch sử, chơi thử | Ảnh + `reconcile` sạch + số dư khớp | — |
| **K** | Soát 1 vòng; build cả solution; test làn; `HUONG-DAN-THU-TU-THAN-THU.md`; gộp `origin/main`, đóng dấu EF, đẩy, báo lead | Biên bản trong `NHAT-KY` | — |

### 9.2 Santa (kèm K2) — code khi lead xác nhận điều kiện của prompt (L1, L2, L4 đã trên `main`; 1024 cách)

| Bước | Việc | Verify (hiện vật) | Đột biến |
|---|---|---|---|
| **B** | Luật thuần `Santa/` (1024 cách, rơi bằng `Tumble`, Santa + quà, xe trượt tuyết, Elf, miễn phí, mua, trần C9, lệnh SA13, auto thua) | **13 khung bản ghi tái hiện từng số**; bảng trả khớp Info_5; RTP ≥ 20 triệu lượt ± 1σ, **lượt mua riêng** ± 1 điểm; tần suất miễn phí, xe, GRAND, độ dài chuỗi; `GameRulesPurityTests` | MC7 Elf nhân thay cộng · MC8 quà Santa chỉ ở ô Santa (không tới hàng 0) |
| **C** | V411 + dấu EF | `LiveMigrationTests`; `GameSwitchTests` (431 đóng, đếm +1); 10 hũ (mức 10); `session_game` | — |
| **D** | Kho phiên: lượt mua, `rg` xen `fg` | Lượt mua trừ đúng giá, góp 1% giá, ví thiếu ⇒ từ chối không ghi; chuỗi `rg` trong miễn phí, mỗi bước có tiền một giao dịch; `rg` khi chờ `fg` bị từ chối; hũ nổ ở lượt miễn phí; gửi lại; giết giữa bước | MC9 thang mua để `coins` 20 (lượt mua trừ tổng cược thường) |
| **E** | `SantaFrames` + đăng ký | Socket thật: `jg` (`ec`, `eb`, 10 hũ khoá `a`), `ng` thường + mua, chuỗi `rg`, vòng `fg`, `glt`, nối lại giữa rơi / giữa vòng (`nMx`), công tắc đóng; khung vàng bản ghi; Na Tra / Ông Đồ / bản respin xanh không sửa | MC10 `pl` 4 trường · MC11 Elf và `tw` cùng khung · MC12 `ec` vắng |
| **F** | Chơi thử (`ngt` cả mua, `fgt`, `rgt`, `lgt`) | Đúng hình bản ghi; không dòng DB, không bút toán | — |
| **G** | Đối soát, lịch sử `SA` (vòng miễn phí, mua, nổ hũ), `game-status` | Đối soát sạch | — |
| **H** | REST (`mode`, `matrixFormat`, `metaDataDetail.ss`, `metaData.eb`) | Test trên DB thật | — |
| **I** | Admin: `VERSIONS` (10 mức, GRAND, kiểu SA13), `CC30_IDS` += 431 | Lệnh áp đúng; lượt mua không nhận "Không trúng gì"; endpoint thật; `tsc`, `vite build` | — |
| **J** | Vá client SA14 + client thật cục bộ (`e2e/santa-local.mjs` + flow): rơi lượt thường, mua, vòng miễn phí + Elf, xe + GRAND bằng lệnh, rớt mạng giữa rơi, chơi thử; đếm tam giác các sprite đeo 12 material (khuôn #33) | Ảnh + `reconcile` sạch + số dư khớp; đối chứng bản chưa vá đỏ | — |
| **K** | Soát 1 vòng (mua + kho); build; test làn; `HUONG-DAN-THU-SANTA.md`; gộp `origin/main`, đóng dấu EF, đẩy, báo lead | Biên bản trong `NHAT-KY` | — |

## 10. Tệp dùng chung, phối hợp với lead

- Chỉ thêm dòng: `CLAUDE.md` (thuật ngữ: `Tumble`, `TuThanThu`, `Santa`, cụm, thần thú, quà, xe trượt tuyết, Elf, mua tính năng…), `Cc30Slots.All`,
  `Cc30SlotHosting` (hai bản), `HistoryRounds` (`Cc30CodeOf` `TU`/`SA`, `Cc30Result`), `Cc30SlotPanel.tsx`, `AutoLose.tsx`, `GameSwitchTests`,
  `GameStatusCoverageTests`, `LiveMigrationTests`, test csproj (bản ghi chép nguyên byte), `docs/README.md`, `docs/NHAT-KY.md`, `HOP-DONG-SLOT-CC30.md`
  (§15.3, §15.6 trỏ về đây). Không dự kiến: `Dockerfile`, `Platform.slnx`, csproj sản phẩm, `compose.yml`, `Caddyfile`, `LedgerPrimitives`, hàm nén,
  `Cc30SlotSessionStore`, `Cc30Session` (vẫn chạy `python -B tools/test_service_tags.py`).
- 🔸 **Phối hợp (nhắn lead "Prompt Game")**:
  1. Prompt sai so với nguồn (§2) — làn theo nguồn.
  2. Tứ Thần Thú không cần `rg`, 1024 cách, mức thứ 10 ⇒ code ngay sau khi chủ dự án duyệt, không đợi làn respin / ways.
  3. Santa: L1 + L2 + L4 đã trên `main` (`8d1e4a52`); `WaysTable` của `main` đọc được 5×4. **Lead (2026-11-19):** làn ways có W1 (`6da258f5` trên
     `origin/game/cc30-ways`, chưa gộp) đổi `Ways.cs` nhưng giữ đường mặc định `new WaysTable([(sym, 3, 4, 5)…])` + `Read(cells, rows, wild)` không đổi
     (làn ways xác nhận). Santa dùng đường đó, **không sửa `Ways.cs`**; ai gộp sau thì gộp lại bên kia và chạy bài của cả hai bản.
  - Lead nhắc khi soát: góp hũ **chỉ** ở lượt trả tiền, không ở bước rơi (như đột biến M28 của làn respin).
  4. Dấu EF `2026112012xxxx` (§6); lead đóng dấu lại khi gộp.
  5. Số vá client cho SA14.

## 11. Ngoài phạm vi, rủi ro

- Ngoài phạm vi: bot quay hũ (C5), bot chat / top ảo; gộp `main`, deploy, mở công tắc, phát hành client (lead).
- Rủi ro:
  - Tứ Thần Thú là bản khó nhất của họ: chuỗi dài, bốn thần thú, nhịp `uf` → `fr` mà client đòi đúng thứ tự (hợp đồng §2.6.3). Bản ghi 23 khung là chốt kiểm chính.
  - RTP của Chu Tước nhạy (bàn chỉ còn 5 loại) — cần trần C9 và mô phỏng đủ dài.
  - Santa dùng lõi của làn respin (đã gộp) và `WaysTable` mà làn ways có thể đổi.
  - Hai effect thắng lớn / hũ của Santa không có bản gốc: bản tối giản trông khác bản của nhà cung cấp (SA14).
