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
