# Thiết kế và plan — Lộc Mã Như Ý (gid 333, `LocMaNhuY`), bản thứ mười của họ slot cc30

Ngày: 2026-11-20 · Trạng thái: 🟢 HIỆN HÀNH — thiết kế server, quyết định luật, plan. Hợp đồng dây: [`HOP-DONG-LOC-MA-NHU-Y.md`](HOP-DONG-LOC-MA-NHU-Y.md).
Làn `game/locmanhuy` (`H:\game-locmanhuy`). Chủ dự án duyệt làm + Q1–Q9 theo đề xuất (2026-11-20, qua lead).

## 1. Đã chốt (HOP-DONG §7)

| # | Chốt |
|---|---|
| Q1 | Một dòng qua nhiều Ngọc Mã: **nhân** các hệ số |
| Q2 | 10 mức tổng cược 1.000 … 1.000.000, khoá `1…9`, `a`; một mức phụ khoá `0`; 20 xu một lượt (như Frankenstein) |
| Q3 | GRAND mỗi mức: mầm **500 × tổng cược** (10.000 xu), góp **1%** |
| Q4 | Phần Thưởng Nóng = **tổng cược × hệ số** của từng Wild Mã |
| Q5 | Vòng miễn phí chạy bàn riêng (không Wild lúc bắt đầu); bàn thường đóng băng, trở lại y nguyên sau vòng |
| Q6 | Cột 5 đang có Wild (Pháo hoa giữ đứng) ⇒ ô Bonus cột 5 không ra Mã |
| Q7 | `ed` = `bw:20;50;80#nmx<bId>@m:<15 ô>@w:<5 hệ số>@s:<2 ô>;…` — kiểm bằng client thật |
| Q8 | RTP khoảng **93,5%** gồm hũ |
| Q9 | Lệnh: Vòng miễn phí · Mã Đáo Thành Công · Không trúng gì. Auto thua: hai ô Bonus `E`, rút lưới nhiều lần lấy lượt trả ít nhất; Wild vẫn đi |

## 2. Luật server (quyết định bước B, rút từ nguồn — HOP-DONG §4)

- **Bàn** = 15 ô (cột 0–4 × hàng 0–2, ô = cột × 3 + hàng) + ô Bonus trái (`E` `A` `R1` Trống `R2` Pháo hoa) + ô Bonus phải (`E` `A` `R3` Đồng Mã
  `R4` Ngọc Mã). Wild Mã là **cả một cột** `K1` (Đồng) / `K2` (Ngọc). Cuộn không có Wild: Wild chỉ đến từ Mã.
- **Hệ số** Đồng Mã luôn 1. Ngọc Mã ở cột c (0-based) là **6 − c**: ×2 lúc vào cột 4, +1 mỗi cột đi, Trống đi 2 cột +2, Pháo hoa đứng yên không đổi
  (TD: ×2 → ×4 → ×5 → ×6). Hệ số suy từ cột, không lưu riêng.
- **Một lượt** (lượt trả tiền và lượt miễn phí cùng cách):
  1. Bước đi theo ô Bonus trái của lượt **trước**: Pháo hoa ⇒ 0, Trống ⇒ 2, còn lại 1. Wild ra khỏi cột 0 thì **rời bàn**.
  2. Rút 15 ô theo cuộn, đặt các Wild đã đi.
  3. Có Mã rời bàn ⇒ **thả**: một loại ký hiệu trả cao (`2`/`3`/`4`) cho cả lượt, mỗi Mã 1–5 ô, vào ô không phải Wild (có thể ở cột 4, rồi bị Mã mới
     phủ). Lưới lúc này là `mx0`.
  4. Rút ô Bonus trái, phải. Ô phải là Mã (và cột 4 trống) ⇒ phủ cột 4 thành Wild mới. Lưới là `mx`.
  5. Dòng: 20 dòng trên `mx`; Wild thay mọi ký hiệu; Wild 5 ô trả 150; hệ số của dòng = tích hệ số Ngọc Mã trong các cột tổ hợp lấy (Q1).
  6. Ô trái là Pháo hoa ⇒ Phần Thưởng Nóng cho **mỗi** Wild trên `mx` (kể cả Mã mới) = tổng cược × hệ số (Q4; TD[2] ×4 + ×1).
- **Lượt trả tiền:** hai ô Bonus đều `A` ⇒ 8 lượt miễn phí. Bàn sau lượt là **nội dung mang sang** của mức (ghi mỗi lượt trả tiền).
- **Vòng miễn phí:** bàn riêng bắt đầu trống. Lượt đầu luôn có Mã ở ô phải. Ngọc Mã rời bàn +2 lượt, Đồng +1, mỗi `A` ở ô Bonus +1. Mỗi Mã rời
  bàn +1 điểm; **8 điểm** ⇒ nổ GRAND của mức: lượt đó **chỉ trả hũ** (không dòng, không Phần Thưởng Nóng, ký hiệu thả không đặt lên lưới — TD[15]),
  vòng kết thúc ngay. Lượt thêm của lượt nổ vẫn cộng vào `fta` (TD[15] 17 → 19).
- **Lệnh** (Q9): `FreeGame` (1) đặt hai `A`; với hạng GRAND, mỗi lượt miễn phí đặt một Mã ở ô phải (khi cột 4 trống) và ô trái không là Pháo hoa,
  tới khi nổ. `Nothing` (2) và auto thua: hai ô Bonus `E`, rút lưới (kể cả ký hiệu thả) tối đa 64 lần, lấy lượt trả ít nhất (dừng ở lượt 0).
- **Chơi thử:** không mang gì lúc bắt đầu (client xoá bàn thử, `UIManagerModule9756.ts:25`).

### 2.1 Bước B xong (2026-11-21)

- Mã: `Games.Slots/LocMaNhuY/` — `LocMaNhuYSymbols` (ký hiệu, ô Bonus, 20 dòng, bảng trả, hệ số), `LocMaNhuYOdds`, `LocMaNhuYGame` (bàn, lượt, vòng
  miễn phí, lệnh, auto thua). Nội dung mang sang = `LocMaNhuYBoard` (15 ô + hai ô Bonus); hệ số Ngọc Mã suy từ cột, không lưu.
- **Tỉ lệ** (`LocMaNhuYOdds.Approved`; mỗi ô rút độc lập): cuộn cả hai chế độ — 2: 8 · 3: 10 · 4: 12 · 5: 16 · 6: 22 · 7: 30 · 8: 40 · 9: 40 · J: 40.
  Ô trái lượt trả tiền E 76 · A 8 · Trống 8 · Pháo hoa 8; ô phải lượt trả tiền E 3461 · A 320 · Đồng Mã 172 · Ngọc Mã 47 (trên 4000). Ô trái miễn phí
  E 76 · A 6 · Trống 9 · Pháo hoa 9; ô phải miễn phí E 73 · A 6 · Đồng 19 · Ngọc 2. Thả: số ô mỗi Mã 1: 10 · 2: 20 · 3: 30 · 4: 25 · 5: 15; loại 2 / 3 / 4
  đều nhau. Ngọc Mã thưa vì hệ số nhân chồng (Q1) — RTP rất nhạy với nó (12‰ ⇒ 94,4%, 11‰ ⇒ 90,6%).
- **RTP** (20.000.000 lượt trả tiền liên tục ở một mức, bàn mang sang từng lượt, xoshiro hạt 333): **93,45% ± 0,35%** gồm hũ — dòng lượt thường 58,57% ·
  Phần Thưởng Nóng 3,64% · vòng miễn phí 29,31% (1 trên 156 lượt, 11,6 lượt mỗi vòng) · GRAND 1,94% (376 lần nổ, 1 trên 341 vòng). Trung bình 0,28 Mã trên bàn
  lượt thường. `LocMaNhuYRtpTests` chạy 300.000 lượt, so với con số dài; `LOCMANHUY_RTP_SPINS` cho lượt dài.
- **Bản ghi** (`LocMaNhuYRecordedTests`): luật dựng lại 16 khung TD từ lưới, ô Bonus, ký hiệu thả đã ghi — `mx0`, `mx`, `sSm`, `mWr`, mọi `pl` (6 trường),
  `wa`, `iCa`, `hpT`, `fg`, `fRe`, `fta`, `jPr`, `wat`, `isF`, `nm`, hũ 50.001.000 — đúng từng đồng.
- **Luật** (`LocMaNhuYRulesTests`, 12 bài): Q1 nhân (hai Ngọc ×4 × ×2 = ×8), đi bộ / Trống / Pháo hoa, thả, Q6, Phần Thưởng Nóng, bàn mang sang và đóng
  băng trong vòng miễn phí, lượt nổ chỉ trả hũ, lệnh (Mã Đáo Thành Công: mỗi lượt Đồng Mã + Trống ⇒ nổ đúng lượt 11), Không trúng gì / auto thua.
- **Đột biến:** M1 (Pháo hoa không giữ Wild) đỏ ở bản ghi; M2 (Trống đi 1 cột) đỏ ở bản ghi; M3 (hệ số dòng lấy max) đỏ ở bài Q1.
- **Soát 1 vòng (bước K, 2026-11-21, agent độc lập):** không lỗi tiền, không lỗi sập. Một lỗi vừa: vòng lặp thả ký hiệu đọc lại số ô còn trống
  sau mỗi lần rút nên đặt thiếu (TD[8] thả 6 ô, mã cũ tối đa 5); thả gì trả nấy nên tiền vẫn khớp khung. Đã sửa + bài chặn
  (`A_drop_lays_every_cell_it_drew_while_cells_are_open`), **M6** (khôi phục lỗi) đỏ; RTP đo lại sau sửa (số ở trên; trước sửa 92,77%). Ghi chú thấp:
  Q6 rút lại ô phải dồn tỉ trọng Mã sang ô trống / Scatter khi Pháo hoa giữ Mã ở cột 5 (Scatter 8,0% ⇒ ~8,5% lúc đó; đã nằm trong số RTP).

### 2.2 Bước C–I xong (2026-11-21)

- **C** — V420 (`20261121100000_Cc30SlotLocMaNhuY`): 10 GRAND (mầm 10.000 xu = 500 × tổng cược, góp 1%), công tắc 333 **đóng**, dòng
  `game.session_game`. `Cc30Slots.All` thêm bản. Kiểm: `Cc30SlotSchemaTests` (bảng hũ = `LocMaNhuYGame.Pools`), `GameSwitchTests` (59 ⇒ **60**),
  `LiveMigrationTests` (bốn danh sách) — 53 + 12 bài xanh.
- **D** — kho phiên không đổi mã. `LocMaNhuYSessionStoreTests` (DB thật, 7 bài): bàn của mức ghi cùng giao dịch lượt trả tiền, mức khác giữ nguyên,
  vòng miễn phí không chạm bàn (Q5); 12 lượt cùng mức gửi một lúc đi bộ trên **một** bàn theo thứ tự commit; giết ở mọi điểm sổ cái (mức `a`):
  bàn và tiền cùng đi hoặc cùng ở; Mã thứ 8 nổ GRAND, trả đúng số hũ, hũ về mầm. **M4** (lượt trả tiền không trả `Carry`) đỏ 6/7.
- **E–F** — `LocMaNhuYFrames` (khung slotlib, khoá như bản ghi; không `uId`), đăng ký host. `LocMaNhuYFramesTests`: khung vàng **16/16** khoá-đúng-khoá,
  `ed` `#nmx` đọc lại bằng đúng thuật toán của client, vào lại trước / sau lượt miễn phí đầu, lịch sử. **M5** (bỏ `mx0`) đỏ. `LocMaNhuYTrialTests`:
  chơi thử đi bộ Mã trong bộ nhớ socket. `LocMaNhuYGatewayTests` (host thật + DB thật): vào game, Mã Đáo Thành Công (11 lượt, nổ GRAND riêng),
  vào lại giữa vòng trên socket mới, `glt`, bốn REST lịch sử, game đóng `0029`, `fg` không phiên `0007`.
- **G** — lịch sử hồ sơ: tên "Lộc Mã Như Ý", mã `#LM`, chữ "Vòng miễn phí, Mã Đáo Thành Công - nổ hũ GRAND". Đối soát của họ đọc 333 như các bản
  khác (một lần nổ bị sửa 1 đồng ⇒ gọi tên phiên). `Cc30SlotHistoryTests` + `Cc30SlotReconciliationTests` 19/19.
- **I** — `Cc30SlotPanel.tsx` (`VERSIONS[333]`: 10 mức, 1 GRAND, ba lệnh) + `AutoLose.tsx` (`CC30_IDS` thêm 333); SPA build sạch. `Cc30SlotAdminTests` 13/13.

### 2.3 Bước J, K xong (2026-11-21)

- **J — vá client #59** (`locmanhuy/client` `788d36a7`, CHỜ GÓI; `VA-CLIENT.md` #59): effect "JPG + mặt nạ" ở uuid gốc `e08e100c-…` cho 3 material.
  `DEFAULT_LANGUAGE "EN"` **không đổi**: scene `g9756-VI` đặt VI, client thật hiện tiếng Việt, `ng` gửi `l: "VI"`.
- **J — client thật** (`e2e/locmanhuy-local.mjs` + `locmanhuy-flow.mjs`, build `788d36a7`): **PASS 81/81**, đối soát của worker sạch, 0 lỗi trang.
  Đã thấy trên client thật:
  - bàn đặt sẵn trong DB trước khi vào game được client đọc từ `ed` `#nmx` và vẽ đúng (Q7 xác nhận);
  - Trống đi 2 cột, Mã rời bàn thả ký hiệu, Ngọc Mã ×5 rồi ×6, bàn của mức ở DB = khung = bàn client giữ;
  - Mã Đáo Thành Công: 11 lượt Đồng Mã + Trống, mạng chết giữa vòng (lượt mất chơi đúng một lần), nổ GRAND riêng, cảnh nổ hũ hiện, hũ về mầm,
    bàn của mức đứng yên qua vòng (DB và client);
  - về sảnh giữa vòng, vào lại: phiên tiếp trên bàn miễn phí (`fMx`, `nMx`, `mWr`, `sSm`), `ed` kể bàn với hai Scatter;
  - ví: `wallet-updated` và nhãn ví đúng sau mỗi phiên.
  Đối chứng trên client `main` `a75afe41` (chưa vá): 80/81, đỏ duy nhất bước #59 (24/24 renderer 0 pass). Bộ móc dùng nút quay **đang hiển thị**
  (scene và `NormalSpinButton9756.prefab` đều có một `SlotButtonNormal9756`).
- **K — soát 1 vòng** (agent độc lập): xem §2.1 (một lỗi vừa ở phép thả, đã sửa + M6). Đột biến của làn: M1–M6, đều đỏ.

## 3. Đường tiền — không đổi

Mô hình họ (THIET-KE-SLOT-CC30 §5): mỗi bước một giao dịch, khoá `cc30slot:<phiên>:<v>`, AK 67, RK 25, không ký quỹ, nén V281. Nội dung mang sang
ghi trong giao dịch của lượt trả tiền (`Cc30SlotSessionStore`); bước miễn phí không ghi (Q5). Không sửa mã kho.

## 4. Plan

Mỗi bước: tiêu chí kiểm + đột biến (chỉ ở mã mới; tối đa ~12). Chạy đúng các lớp test làn chạm.

| Bước | Việc | Kiểm | Đột biến |
|---|---|---|---|
| B | Luật thuần `Games.Slots/LocMaNhuY/` (ký hiệu, bàn, lượt, vòng miễn phí, lệnh, auto thua, odds) + RTP chuỗi liên tục | phát lại 16 khung TD từng số (`mx0`, `mx`, `pl`, `iCa`, `hpT`, `mWr`, `fg`, `jPr`, hũ, `wat`); RTP ≈ 93,5% | M1 Pháo hoa không giữ Wild đứng; M2 Trống đi 1 cột; M3 hệ số dòng lấy max |
| C | V420 (10 GRAND, công tắc 333 đóng, `session_game`), EF `20261121100000` | `Cc30SlotSchemaTests`, `GameSwitchTests` (59 ⇒ 60), `LiveMigrationTests` | — |
| D | Kho phiên (không đổi mã) | bài DB thật: bàn ghi cùng giao dịch, đóng băng trong vòng miễn phí, hai lượt cùng mức song song, gửi lại cùng lệnh | M4 lượt trả tiền không trả `Carry` ⇒ đỏ |
| E–F | `LocMaNhuYFrames` (khung slotlib) + đăng ký host + chơi thử | khung vàng 16/16 so TD; `ed` `#nmx`; vào lại giữa vòng | M5 thiếu `mx0` khi có Mã mới |
| G–H | Lịch sử `LM` + chữ kết quả, REST (`metaDataDetail` `mWr` `iCa` `jPr` `sSm`), đối soát của họ | `Cc30SlotHistoryTests`, `Cc30SlotReconciliationTests` | — |
| I | Admin: `VERSIONS` (`Cc30SlotPanel.tsx`), `CC30_IDS` (`AutoLose.tsx`) | `Cc30SlotAdminTests`; SPA build | — |
| J | Vá client #59 (effect `e08e100c` ×3 + `DEFAULT_LANGUAGE` nếu cần), e2e `locmanhuy-local.mjs` / `-flow.mjs` | client thật đi hết luồng, đối soát sạch | — |
| K | Soát 1 vòng, `HUONG-DAN-THU-LOC-MA-NHU-Y.md`, gộp origin/main, bàn giao | build cả solution, test làn | — |
