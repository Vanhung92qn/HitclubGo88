# Hợp đồng dây: Thỏ Ngố (`kts_9697`, mã chuẩn 632)

"Bánh Vàng Của Thỏ Ngố", slot Ktek **bản v3 thứ hai** của dòng Hitclub + Go88. Mọi thứ dùng chung của cửa cc30 —
socket.io v2, XOR, `q52`, `sId`, `cId`, `v`, ví, `jud` — ở [`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md) §2 và §3.4, và
[`HOP-DONG-NHIP-DIEU-SAN-CO.md`](HOP-DONG-NHIP-DIEU-SAN-CO.md) (cùng biến thể C). Tệp này chỉ ghi **cái riêng của 9697**.
Luật và tỉ lệ trả: [`THIET-KE-SLOT-THO-NGO.md`](THIET-KE-SLOT-THO-NGO.md).

## 1. Nguồn

| Thứ | Nguồn |
|---|---|
| Hằng số game | `scripts/T470/GameConfig9697.ts` của gói `ktek_slotv3_9697` |
| 25 đường | `scripts/T477/PaylineConfig9697.ts` `PAY_LINE_MATRIX` |
| Đọc khung | `scripts/T470/GameDataStore9697.ts` `parseDataPS` |
| Ván tính tiền, vòng miễn phí | `scripts/T473/NormalGameDirectorModule9697.ts`, `FreeGameDirectorModule9697.ts` |
| Chi tiết lịch sử | `scripts/T471/BetHistoryDetailModule9697.ts`, `scripts/T478/BetHistoryGameMode9697.ts` |
| Đổi tên khoá ngắn → dài | `assets/scripts/T215/slotlib.js` bảng `pt`, áp **đệ quy** (`sharelib.js:1032` `mapObjectKey`) |
| Bản ghi thật của server cũ | `_frompack/9697_TutorialData_VND.json` — một phiên 9 khung |
| Ảnh luật | `_autoatlas/trang_197cfd098/9697_Info_1..5,7.png`, `trang_15770c1e6/9697_Info_6.png` |

## 2. Lưới

`mx` và `mx0` là **20 tên ô xếp theo CUỘN**, 4 ô một cuộn, hàng 0 trên cùng: ô `(cuộn, hàng)` ở chỉ số `cuộn × 4 + hàng`.
(Chứng minh: `hasNearWinJackpot` lấy `getIndexFromRowCol(fmt, 0, reel)` rồi chạy `s < a + 4` liên tiếp trên cùng một cuộn;
và cả 9 khung của bản ghi chỉ đọc đúng `pl` theo cách này.)

Tên ô: `"2"`…`"9"` tám ký hiệu trả, `"A"` Scatter, `"K"` Cột WILD, `"K1"`…`"K4"` bốn bánh.
**Ô mang hệ số thì viết thêm `-<hệ số>`**: `K-3` (Cột WILD ×3), `K-10` (Cột May Mắn), `K3-2` (Matcha, luôn ×2).
`K1`, `K2`, `K4` không bao giờ có đuôi.

- `mx0` = lưới **trước khi thỏ ném**: ký hiệu trả + Scatter + Cột WILD + Khoai Môn giữ lại từ lượt trước.
- `mx` = `mx0` cộng các bánh của lượt này.
- 🔴 `mx0` **chỉ gửi khi khác `mx`**. Bản ghi bỏ nó ở đúng khung không có bánh, không có cột, không có sticky; client
  đã có đường lui (`this.getRandomWildMatrix(u || c)`).

## 3. Ô riêng của 9697 trong thân khung

| Ô | Nghĩa |
|---|---|
| `cRPN` / `cRPF` | Hộp Quà của ván tính tiền / của Free Game, **mỗi cuộn một mục** `"<cuộn>_<bánh>;<bánh>…"`, cuộn tăng dần; hộp rỗng viết `"0_"` |
| `lcRPN` / `lcRPF` | Bánh vừa trượt vào hộp ở lượt này, chỉ các cuộn có thu, **theo ô tăng dần** trong một cuộn |
| `sPN` / `sPF` | `"<ô>-<còn lại>"`: Khoai Môn mới ném (còn 1) **và** Cột WILD đang đứng (ô trên cùng của cuộn, còn lại > 0; Cột May Mắn luôn `99`) |
| `iCLN` / `iCLF` | `"<ô>:<tiền 4 số lẻ>"`: mỗi Thập Cẩm trên lưới (nửa tổng cược) và mỗi Cột WILD đang đứng (ô trên cùng) — **thứ tự theo HÀNG trước, rồi cuộn** |
| `iCA` | Tổng của các khoản khác 0 ở trên; bỏ khi bằng 0 |
| `wrInfo` | `"<cuộn>:<bánh>;…"` — công thức của **mọi** Cột WILD đang đứng, cuộn tăng dần |
| `grp` | Cuộn của Hộp Quà May Mắn, **là chuỗi** `"3"`; gửi từ lượt mở vòng cho tới hết vòng |
| `gWM` | Hệ số của Cột May Mắn sau khi nổ hũ: `10` |
| `nRP` | Cuộn vừa mọc hộp mới. Bản ghi không có; client chỉ gán thẳng (`newBoxIndexes`), không bắt buộc |
| `mW` | **Boolean thật**, không phải `"T"`/`"F"`: vòng chạm trần ×10.000. Gửi ở **mọi** khung |
| `jpAmt` | Tiền hũ của phiên. Gửi từ khung nổ hũ **cho tới hết vòng** (khung 8 vẫn có, để bảng TOTAL WIN giữ da "Jackpot", `TotalWinModule9697.ts:60`). Server tính bằng `wat − fa − (tiền lượt tính tiền)` — lượt tính tiền không bao giờ bị trần cắt |
| `lmW` | Số tiền lượt chạm trần thật sự được trả |
| `scWAmt` | 4 Scatter: 3 × tổng cược; 5 Scatter: 10 × — **nằm trong `wa` và `wat`**, client tự trừ ra |

### `pl` — một đường trúng

`"<đường>;<số cuộn>;<tiền 4 số lẻ>;<ký hiệu>;<hệ số>"` — hệ số là **số nguyên trần** (`20`), khác 9710 vốn viết `3.0`.
Chuỗi wild thuần khai **mã thật của ô đầu** (`K1`), không khai `K`.

### Nhịp các ô theo thời gian

Khung *N* nói về lưới của *N*, nhưng `lcRP` của *N* là các bánh của lưới *N−1*, và `cRP` của *N* là hộp **sau** lần thu đó.
Thứ tự vào hộp: **Khoai Môn hết hạn trước, rồi bánh mới**, mỗi nhóm theo ô tăng dần — chỉ cách này dựng lại đúng
`3_K1;K2;K1` của bản ghi.

## 4. Vào lại (`isResume`) — hai bẫy làm vỡ client

🔴 **Bẫy 1 — `fMx` phải đi cùng `grp` + `gWM`.** `parseDataPS` tính
`k = (grp && gWM) || (fMx && fMx.indexOf("K-10") !== -1)`, rồi `if (isResume && k) { var Z = P.indexOf("K-10"); … }` với
`P` = `fMx`, **không kiểm `P`**. Khung resume nào mang `grp` và `gWM` mà thiếu `fMx` thì bàn chết bằng TypeError
(`GameDataStore9697.ts`, dòng của `var Z = P.indexOf("K-10")`).

🔴 **Bẫy 2 — gửi `grp` thì `cRPF` phải đủ cuộn.** `hasNearWinJackpot(grp, cRPF, mx0)` gọi
`e.find(e => e.reelIndex === t).cakeInfos` **không kiểm `undefined`**. An toàn khi: `cRPF` rỗng (client thoát sớm vì
`!e.length`), hoặc `cRPF` liệt kê **cả năm cuộn**. Bản ghi luôn gửi cả năm trong Free Game, và không gửi `cRPF` nào ở
lượt tính tiền mở vòng. Không bao giờ gửi `cRPF` thiếu cuộn `grp`.

Cả hai bẫy đều có một bài kiểm khung riêng ở phía server (`ThoNgoFramesTests`, lead yêu cầu 27/12), và bài chơi thử có bước
**thoát rồi vào lại SAU khi nổ hũ**.

**Khung vào lại gửi gì.** Cả HAI bên bàn: `nMx` + `cRPN` + `sPN` (bên tính tiền) và `fMx` + `cRPF` + `sPF` (vòng đang chạy),
cộng `wrInfo` của **bên đang hiện** (ô này không chia bên, nên bên vòng ghi sau cùng). **Bỏ** `lcRPN`/`lcRPF` và
`iCLN`/`iCLF`: hai ô này là khoảnh khắc của một lượt (bánh trượt vào hộp, tiền nóng nảy lên) — vào lại mà gửi thì client
diễn lại hoạt cảnh đã diễn.

## 5. `exD` của lệnh vào bàn

`exD` = `{mb, ed}`; `ed` (slotlib đổi tên thành `eData`) là một chuỗi trường bắt đầu bằng `#`, bị **hai** bộ đọc phân
tích: slotlib tách theo `#` rồi `:` để lấy `bw`, và 9697 chạy `/#([a-zA-Z0-9_]+):([^#]*)/g` để lấy `gp`.

- `bw` — ba ngưỡng thắng lớn, `"20;50;80"` (client đã ghi cứng `WIN_RATE_THRESHOLD = [20, 50, 80]` ở
  `scripts/T471/WinEffectModule9697.ts`, và chỉ dùng `gameSettings.bigWinConfig` khi server gửi).
- `gp` — bàn của ván tính tiền mà người chơi mang theo, **mỗi mức cược một phần**, nối bằng `@`; một phần là
  `betId|reelProgress|stickySymbols|matrix`, trong đó `reelProgress` nối bằng `$` dạng `cuộn_bánh;bánh`, `stickySymbols`
  nối bằng `;` dạng `ô-còn lại`, `matrix` nối bằng `;`
  (`scripts/T473/NormalGameDirectorModule9697.ts` `saveToStorage` → `processBetPart`).
  Mức cược nào không mang gì thì **không có phần**; không mang gì ở đâu cả thì **không có `gp`**.
  🔴 `matrix` là **lưới của lượt tính tiền cuối**, phải gửi: `BaseDirectorModule9697.ts:162` đổi mức cược thì lấy nó làm
  `rawMatrix` rồi `getWildInfos(matrix, stickySymbols)` mới vẽ được cột WILD và Khoai Môn đang giữ. Thiếu nó thì
  `getWildInfos` trả mảng rỗng (không nổ) nhưng người chơi quay lại thấy lưới trơn dưới cái hộp họ vừa thấy đầy. Vì vậy
  `ThoNgoCarry` giữ thêm 20 ô và hệ số cột của lượt ấy.

## 6. Lịch sử cược

`result.metaDataDetail` **luôn phải mang mảng** cho `sPN`, `sPF`, `iCLN`, `iCLF`, `cRPN`, `cRPF`, cộng `ss`, `iCA`, `grp`,
`gWM`, `lmW`: `BetHistoryGameMode9697.renderExtendData` gọi `formatStickyList` / `formatInstantCashList` / `renderBoxes`
**không kiểm null**. Bước nào nổ hũ thì mục bước còn cần `customData.latestWinJackpotInfo` là **MẢNG**
`[{jackpotId, jackpotAmount}]` — `BetHistoryDetailModule9697` đọc `i[0].jackpotAmount`.

## 7. Hũ trên sảnh

Mười pool `9697_1_GRAND` … `9697_a_GRAND`, mầm **12.500 xu của mức cược** (= 500 tổng cược), góp **1 %**.
Ô sảnh `kts_9697` kiểu `SingleMini` đọc khoá cuối của `jackpotConfig.json`; ba thẻ mức cược của `capturedLobby` đọc
`9697_1_GRAND`, `9697_3_GRAND`, `9697_5_GRAND`. Dòng thêm vào `jackpotConfig.json`:
`"kts_9697": {"jackpotKeys": ["9697_a_GRAND"], "indexKey": "0"}` (tiền lệ 9710; lead duyệt 27/12).

## 8. Câu đã chốt

| Câu | Trả lời | Bằng chứng |
|---|---|---|
| Mấy bậc hũ? | **Một**, GRAND, mười pool theo mức cược | `DEFAULT_TRIAL_JACKPOT.VND` mười khoá |
| Mầm hũ? | 12.500 xu = 500 tổng cược | trial 50.001.000 ở mức 7 = mầm + 1 % của một lượt |
| Hệ số nhiều wild trên một đường? | **Cộng lại**, tối thiểu 1 | khung 9: 3+3+2+10+2 = 20 |
| Thập Cẩm trả mấy lần? | **Hai**: trên lưới, rồi lại từ hộp đầy | khung 6 và khung 9 |
| Cột May Mắn có trả nóng? | **Không**, dù hộp đầy Thập Cẩm | khung 8 `iCLF ["12:0.0000"]` với hộp `K1;K2;K1;K1` |
| Trần ×10.000 tính hũ? | **Không** | `wat` 1.050.001.000 = `fa` 1.000.000.000 + `jpAmt` 50.001.000 |
