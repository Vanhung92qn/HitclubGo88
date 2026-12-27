# Hợp đồng dây: Ngũ Long — "5 Dragon" (`kts_9987`, mã chuẩn 627)

Ngày: 2026-12-27 · Trạng thái: **KHUNG** — mục 1, 5, 7 đã chốt từ nguồn (gói 1 chat 42 đợt 4); mục 2, 3, 4, 6, 8 viết ở
gói 2 cùng lớp khung. Luật và tỉ lệ trả: [`THIET-KE-SLOT-NGU-LONG.md`](THIET-KE-SLOT-NGU-LONG.md).
Dây chung của nhóm: [`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md) §2, §3.

Mục lục: 1 Phạm vi và nguồn · 2 Vào bàn · 3 Lệnh lên · 4 Khung xuống · 5 Bản ghi thật của server cũ ·
6 REST và cửa · 7 Hũ: mười quỹ, khoá theo bậc cược thêm · 8 Từ chối · 9 Câu đã chốt

## 1. Phạm vi và nguồn

Bundle `ktek_slot_9987`, service `9987`, ô sảnh `kts_9987`, cảnh `g9987`, mã chuẩn **627**. Biến thể dây **A** của nhóm
Ktek: tên ô **dài**, thân lồng `data[serviceId].data` ([`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md) §3).

Nguồn, không đoán gì ngoài đây:

| Nguồn | Đường dẫn |
|---|---|
| Cấu hình client | `Client/hitclub/assets/subgames/ktek_slot_9987/scripts/T503/Config9987.js` |
| Ô hũ trong bàn | `…/scripts/T504/Jackpot9987.js` |
| Khung chính | `…/scripts/T505/MainGameWriter9987.js` |
| Kho trạng thái | `…/scripts/T503/DataStore9987.js` |
| Dòng cách thắng | `…/scripts/T508/SlotTablePaylineInfo9987.js` + `…/scripts/T249/utils.js` `convertPayLineAllways` |
| Màn chọn rồng | `…/scripts/T507/FreeGameOption9987.js` |
| **Bản ghi thật** | `…/_frompack/TutorialData9987.json` — 4 phiên, 22 khung |
| Ảnh luật | `…/Sprites/Info_page1.png`, `Info_page3.png` · `…/Sprites/_2/Info_page2.png`, `Info_page4.png`, `Info_page5.png`, `Info_page6.png` |
| Ô sảnh đã chụp | `backend/src/Platform.Api/Dialects/SimmsJson/Lobby/{hitclub,go88}.capturedLobby.json` |

Hai cổng đọc **cùng một bundle**, không khác byte nào ở phần Ktek.

## 2. Vào bàn

Gói 2.

## 3. Lệnh lên

Gói 2. Đã biết: `ng` (vòng tính tiền), `fo` (chọn rồng, đối số 1–7), `fg` (vòng miễn phí) — và các biến thể chơi thử.

## 4. Khung xuống

Gói 2. Đã biết những ô bản ghi mang (mục 5).

## 5. Bản ghi thật của server cũ

`TutorialData9987.json` là một mảng **4 phiên**, mỗi phiên là mảng khung (1, 1, 1 và 19 khung). Phiên 0 và 1 đặt `betId`
`"41"`, phiên 2 và 3 đặt `"52"`. Phiên 3 đi trọn một vòng miễn phí có nổ lại và nổ hũ.

Những điều bản ghi **chứng minh** (không phải suy):

| Điều | Bằng chứng |
|---|---|
| `betId` là **hai ký tự**: khoá bậc cược + khoá bậc thêm | `"41"` ⇒ cược 50.000 = 1.000 × 50; `"52"` ⇒ 500.000 = 5.000 × 100 |
| Quỹ hũ khoá theo **bậc cược thêm** | `"41"` đẩy `FDRAGON_JP_1_*`, `"52"` đẩy `FDRAGON_JP_2_*` |
| Góp quỹ Grand 1 %, Major 0,5 % | +500/+250 trên cược 50.000; +5.000/+2.500 trên cược 500.000 |
| Quỹ nổ xong về đúng hạt giống | khung 18: `FDRAGON_JP_2_GRAND` −10.000, về 200.000.000 |
| Lưới vòng miễn phí trên dây là **dồn 18 ô** | `freeGameMatrix` dài 18, `freeGameTableFormat` `[3,4,4,4,3]` |
| `extend.fSubSym` đánh chỉ số **theo lưới dồn** | `[0, 3, 7, 11, 15]` cắt theo 3+4+4+4+3 ⇒ đúng một ô mỗi cuộn, cả 5 cuộn |
| Hũ nổ được **trong vòng miễn phí** | khung 18, `winJackpotAmount` 200.010.000 |
| Nổ lại cho chọn **rồng mới** và **cộng** vòng | khung 12: `fg: 6`, `fgoi: 7`, `freeGameTotal` 10 → 16 |
| `fsor` giữ tới hết loạt đang chạy | bật ở khung 9, còn ở 10 và 11, khung 12 mới là `fo` |
| `freeGameRemain` **vắng mặt** khi bằng 0 | khung 11 và 18 |
| `lastEvent` dùng tên **ngắn** | `matrix`, `wAmt`, `pLines`, `nwm`, `jpInfo`, `fg`, `fgoi` |
| `nwm` chỉ có khi **một cách thắng dùng wild** | khung 0 phiên 3 có wild trên cuộn 4 nhưng chỉ Scatter thắng ⇒ không `nwm`, dòng ghi `1.0;NK` |
| Dòng cách thắng 7 ô | `ký hiệu;tiền.00;số cuộn;số cách;trả mỗi cách;bội số.0;K|NK` — ô thứ 7 client **không đọc** |
| `lastEvent.wAmt` **gồm cả tiền hũ** | khung 18: 4.500.000 + 120.000.000 + 120.000.000 + 200.010.000 = 444.510.000 |
| `winAmount` là tổng **cả phiên** | khung 2: 1.000.000 + 4.000.000 = 5.000.000 |

🔴 Hai ô **chỉ có trong bản ghi chơi thử**, server thật **không** gửi: `enableOption` (khung 0 ép lựa chọn 6 cho bài
hướng dẫn — gửi nó ra sẽ **tắt** sáu lựa chọn kia, `FreeGameOption9987.js`) và `isFinishedTutorial`.

🔴 Khoá hũ trong `jpInfo` của bản ghi **thiếu số bậc**: `"FDRAGON_JP__GRAND;200010000.00"` (hai gạch dưới). Client chỉ
xét `indexOf("GRAND")`/`indexOf("MAJOR")` (`MainGameWriter9987.js:185-300`) nên nó chạy. Bản này **chép đúng** bản ghi
(CLAUDE.md §5: client chạy đúng hành vi gốc) — quyết định ghi ở mục 9.

## 6. REST và cửa

Gói 2.

## 7. Hũ: mười quỹ, khoá theo bậc cược thêm

Khoá dây: `FDRAGON_JP_<bậc cược thêm>_<GRAND|MAJOR>` (`Config9987.js JP_PREFIX_EVENT` = `FDRAGON_JP_`, `JP_NAMES` =
`["GRAND", "MAJOR"]`), tức 10 khoá `FDRAGON_JP_1_MAJOR` … `FDRAGON_JP_5_GRAND` — đúng 10 mục `trialJpl` của bản ghi.

Vì sao theo bậc **thêm** chứ không bậc cược: `T504/Jackpot9987.js:36-58` ghi đè `renderJackpot` tra khoá bằng
`findKeyByValue(extraSteps, currentExtraBetData)`, trong khi lớp cha `T322/Jackpot.js:98-112` tra bằng `currentBetData`.
Bản ghi và `Info_page6.png` nói cùng điều (chi tiết: [`THIET-KE-SLOT-NGU-LONG.md`](THIET-KE-SLOT-NGU-LONG.md) §4).

Trong mã: `ICc30Slot.PoolBet` của 627 trả một `CoinBet` mang `BetLevel` = bậc thêm và `Coin` = số xu bậc thêm ấy, nên
hàng quỹ, `pool_level` của phiên và hạt giống đều đi theo bậc thêm. Phần **góp** vẫn tính trên tiền cược thật.

Ô sảnh chỉ công bố **hai** khoá: `FDRAGON_JP_4_GRAND` (tab "1K") và `FDRAGON_JP_5_GRAND` (tab "5K") —
[`THIET-KE-SLOT-NGU-LONG.md`](THIET-KE-SLOT-NGU-LONG.md) §9.

## 8. Từ chối

Gói 2.

## 9. Câu đã chốt

- **Quỹ hũ theo bậc cược thêm, mười quỹ** — lead duyệt 27/12 ("dùng luôn `ICc30Slot.PoolBet`, đừng tách thành hai thành
  viên mới"). Không xin AK/RK mới.
- **Ô sảnh hai hàng hũ, không phải ba** — phiếu ghi "3, 4, 5"; lead chốt theo bản chụp sảnh.
- **`jpInfo` chép đúng bản ghi, kể cả khoá thiếu bậc** — để bài so bản ghi khớp từng ô và client chạy đúng hành vi gốc.
- **Không gửi `enableOption`** — nó là ô của bài hướng dẫn; gửi ra sẽ khoá người chơi vào một lựa chọn.
- **Lưới trên dây dồn, lưới trong luật là hình chữ nhật có `NoCell`** — dồn/giãn làm trong lớp khung của bản
  ([`THEM-SLOT-KTEK.md`](THEM-SLOT-KTEK.md) §6.1).
