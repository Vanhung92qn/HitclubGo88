# Hợp đồng dây: Ăn Khế Trả Vàng (`kts_9998`, mã chuẩn 624)

Ngày: 2026-12-27 · Trạng thái: ĐANG DỰNG (phiếu 40) — luật thuần và migration đã xong, khung dây đang viết.

Bản slot Ktek thứ hai của dòng, **biến thể A** (khoá dài, thân lồng dưới mã dịch vụ — như The Witcher 620):
[`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md) §3.2, §6.1. Thiết kế và lựa chọn số:
[`THIET-KE-SLOT-AN-KHE-TRA-VANG.md`](THIET-KE-SLOT-AN-KHE-TRA-VANG.md). Mọi chỗ một bản mới phải chạm:
[`THEM-SLOT-KTEK.md`](THEM-SLOT-KTEK.md).

| | |
|---|---:|
| Dịch vụ (`GAME_ID`) | `9998` |
| Mã chuẩn | 624 |
| Bundle client | `assets/subgames/ktek_slot_9998` |
| Ô sảnh · cảnh | `kts_9998` · `g9998b` |
| Bàn | 5 cuộn × 3 hàng, **243 cách**, thắng mọi hướng từ cột 1 |
| Một lượt | **25 xu** (9998_Info_4.png; `T526/SlotGameWriter9998b.js:40` hiện `25 × betDenom`) |
| Mức cược | 250 · 1.000 · 5.000 · 25.000 · 100.000 (xu 10 · 40 · 200 · 1.000 · 4.000) |
| Chế độ | vòng miễn phí **có chọn cửa** (`fo`) · mini pick 12 đồng xu (`mg`) |
| Hũ | Mini · Minor · Major · Grand, khoá `AKTV_JP_<tổng cược / 250>_<TIER>` |

## 1. Phạm vi và nguồn

CHƯA VIẾT ĐẦY — viết ở gói cuối của phiếu 40. Nguồn đã đọc, dẫn `file:dòng` trong mã
(`backend/src/Games.Slots/AnKheTraVang/**`): `T523/Config9998b.js`, `T523/Jackpot9998b.js`, `T523/DataStore9998b.js`,
`T526/SlotGameWriter9998b.js`, `T526/FreeGameWriter9998b.js`, `T526/MiniGameWriter9998b.js`,
`T526/MiniGameDirector9998b.js`, `T527/TableMiniGame9998b.js`, `T524/FreeSpinOptionCutscene9998b.js`,
`T521/SlotTableHistory9998b.js`, `T521/BetCellHistory9998b.js`, `scripts/T249/utils.js`, `scripts/T310/Director.js`,
`scripts/T322/Jackpot.js`, `_frompack/TutorialData9998b.json`, `Sprites/9998_Info_1.png`…`9998_Info_4.png`.

## 2. Vào bàn

CHƯA VIẾT — gói khung.

## 3. Lệnh lên

CHƯA VIẾT — gói khung. Riêng hai lệnh mang đối số: `fo` mang cửa chim (`opt` / `option`, 1–3), `mg` mang ô đồng xu
(`cOp` / `openCell`, 0–11); host đã sẵn hai cửa này (`Cc30SlotGame.cs:120,122`).

## 4. Khung xuống

CHƯA VIẾT — gói khung. Hai điều đã chốt, vì luật thuần phụ thuộc:

- 🔴 **`matrix` trên dây xếp THEO HÀNG**, không theo cuộn: `scripts/T249/utils.js:533-542`
  (`convertSlotMatrixBatch1ToBase`) đọc ô `(cuộn, hàng)` ra khỏi `t[cuộn + 5 × hàng]`. Lưới trong luật và trong
  `Cc30SlotGrid` thì xếp **theo cuộn** — lớp khung của bản phải lật.
- 🔴 **`matrixResult` của lịch sử thì xếp THEO CUỘN** (`T521/SlotTableHistory9998b.js`, `renderGameTable` lặp
  `for d in format { for _ in format[d] }`). Một game, hai cách xếp — bẫy đã trả giá ở đây.
- `payLines` là chuỗi `"<tên ký hiệu>;<tiền 2 số lẻ>;<số cuộn>;<số cách>;<trả của bảng>"`
  (`utils.js:544-565`, `convertPayLineAllways`). **Không có trường thứ sáu** cho hệ số nhân, khác The Witcher.
  Thứ tự các mục trong mảng không theo giá trị ký hiệu (bản ghi khung 11: `4;…` trước `7;…`); client chỉ dùng để
  chạy hoạt ảnh thắng nên thứ tự không ràng buộc.

## 5. Bản ghi thật của server cũ

`_frompack/TutorialData9998b.json` — hai phiên máy chủ của hãng ghi lại cho phần hướng dẫn, `userId` `game_user2`,
`betDenom` 4.000 (mức cược đắt nhất, tổng cược 100.000). Chơi lại nguyên văn trong
`backend/tests/Games.Slots.Tests/AnKheTraVangRecordedTests.cs`: khớp từng ô, từng cách thắng, từng đồng.

**Phiên 1 — vòng miễn phí, 16 khung.** `normalSpinResult` ba SCATTER ở cột 2-3-4, không trả tiền, kèm
`freeSpinOption: [1, 2, 3]`. `freeSpinOptionResult: {"freeSpin": 12, "multiplier": 8}` (cửa đỏ), khung mang `sfo: 3`,
`freeSpinRemain: 12`, `freeSpinCount: 12`. Rồi 14 `freeSpinResult`, mỗi khung mang `matrix` (lưới ván tính tiền),
`matrixFreeSpin`, `winAmount` **cộng dồn cả phiên**, `freeSpinRemain` (vắng ở lượt cuối), `freeSpinCount` (tăng khi
tái kích hoạt), `multiplier: 8` ở mọi lượt. Hai lượt có SCATTER mang thêm `freeSpin: 1` ⇒ 12 lượt thành 14. Tổng trả
**512.960.000**.

🔴 Khung 13 là chỗ chứng minh **một ô WILD đếm thành `hệ số` ký hiệu BÊN TRONG tích số cách thắng**, chứ không nhân
tiền sau: lưới `["10","10","J","3","10","J","10","K","K","10","8","7","10","10","5"]` đọc theo hàng cho cuộn
`[10,J,8] [10,10,7] [J,K,10] [3,K,10] [10,10,5]`; ký hiệu `"10"` đếm `1 × 2 × (1+8) × (1+8) × 2 = 324` cách × 388 =
125.712 xu × 4.000 = **502.848.000**, đúng số server trả. Nhân tiền sau (16 cách × 8) ra 49.664 xu — sai.

**Phiên 2 — mini pick, 8 khung.** `normalSpinResult` ba BONUS ở cột 2-3-4 kèm `miniGame: 1`; khung mang
`miniGameRemain: 1`, `miniGameCount: 1`. Bảy `miniGameResult: {"symbolMini": n}` với n = 2, 4, 4, 1, 3, 3, 4;
`miniGameMatrix` **lấp tuần tự từ ô 0** theo thứ tự mở, không theo ô người chơi bấm. Khung cuối
`{"symbolMini": 4, "jackpotId": "AKTV_JP_400_GRAND", "jackpot": 400000600}`, `winAmount: 400000600`,
`isFinished: true` — mầm 100.000 xu × 4.000 = 400.000.000 cộng 600 quỹ đã góp.

## 6. REST và cửa

CHƯA VIẾT — gói sảnh và lịch sử cược.

## 7. Hũ: một quỹ mỗi mức cược, khoá theo tổng cược chia 250

🔴 **Khác The Witcher**: client của bản này đọc **một khoá cho mỗi mức cược**, không phải một khoá duy nhất.
`T523/Jackpot9998b.js` đè hàm của tầng họ (`scripts/T322/Jackpot.js`) và dựng hậu tố
`String(totalBet / PAY_LINE_LENGTH).replace(".", "")` + `_MINI|_MINOR|_MAJOR|_GRAND`, với `PAY_LINE_LENGTH = 250`
(`Config9998b.js:80`). Vậy khoá là `AKTV_JP_<tổng cược / 250>_<TIER>` ⇒ **1, 4, 20, 100, 400** cho năm mức cược —
**không phải** số bậc cược 1–5.

Sảnh nói đúng điều đó: ô `kts_9998` có hàng hũ ở tab 1K đọc `AKTV_JP_4_GRAND`, tab 5K đọc `AKTV_JP_20_GRAND`, tab 100K
đọc `AKTV_JP_400_GRAND` (`hitclub.capturedLobby.json`, `go88.capturedLobby.json`). Bản ghi của hãng trả
`AKTV_JP_400_GRAND` ở `betDenom` 4.000.

**Hai mươi quỹ** (4 bậc hũ × 5 mức cược), mầm tính bằng **xu của chính mức** nên tỉ lệ trả không đổi theo mức cược:
Mini 200 xu · Minor 600 · Major 5.000 · Grand 100.000. Đúng 24 dòng `DEFAULT_TRIAL_JACKPOT` của client
(`Config9998b.js:134-193`) chia cho xu — kể cả mức 1000 mà ladder hiện tại không dùng tới. Góp vào quỹ 2 · 8 · 30 ·
160 phần vạn (tổng 2 %). Migration: `V1025_an_khe_tra_vang.sql`.

## 8. Từ chối

CHƯA VIẾT — gói khung.

## 9. Câu đã chốt

| Câu | Trả lời | Nguồn |
|---|---|---|
| Bậc cược keyed mấy? | **1..5 liền mạch**, server quyết bằng `mb`; `STEPS`/`BET_IDS` keyed 1,3,5,7,9 của client chỉ là bản dự phòng khi không có máy chủ | `Director.js:327-331` lấy **ký tự đầu** của mỗi khoá `mBet`; `MoneyDataStore.js:11-38` |
| Một lượt mấy xu? | **25** | 9998_Info_4.png; `SlotGameWriter9998b.js:40` |
| Mini pick có mấy đồng mỗi bậc hũ? | **3 đồng mỗi bậc, 12 đồng**, mở tới khi đủ 3 đồng một bậc | 9998_Info_1.png; `T527/TableMiniGame9998b.js:75-112` ghi cứng `[3,3,3,3]` và tự lấp phần chưa mở |
| Hệ số nhân rút lúc nào? | **Một lần lúc chọn cửa**, giữ nguyên cả vòng | `freeSpinOptionResult {freeSpin, multiplier}`, mọi `freeSpinResult` lặp lại cùng `multiplier` |
| Mini game có mở được từ vòng miễn phí không? | **Không** — cuộn vòng miễn phí không có BONUS | bản ghi: không lượt miễn phí nào có `R` |
| `extraData` của lịch sử? | **Không cần** — `renderExtendData` / `renderExtendBonusData` của bản là hàm rỗng | `T521/SlotTableHistory9998b.js` |
