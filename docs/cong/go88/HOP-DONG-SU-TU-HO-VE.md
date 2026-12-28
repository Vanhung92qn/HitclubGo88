# Hợp đồng dây: Sư Tử Hộ Vệ (`kts_9775`, mã chuẩn 634)

Ngày: 2026-12-28 · Trạng thái: ĐANG DỰNG (gói 2 chat 51 đợt 4) — luật, phép đo tỉ lệ trả và migration đã xong;
dây, sảnh và lịch sử ở gói này. Công tắc `game.game_switch` 634 **ĐÓNG** cho tới khi lead mở.

Mục lục: 1 Phạm vi và nguồn · 2 Vào bàn · 3 Lệnh lên · 4 Khung xuống · 5 Bản ghi thật của server cũ · 6 REST và lịch sử ·
7 Hũ trên sảnh · 8 Từ chối · 9 Câu đã chốt

Thiết kế (luật, tỉ lệ trả, bảng DB, quản trị): [`THIET-KE-SLOT-SU-TU-HO-VE.md`](THIET-KE-SLOT-SU-TU-HO-VE.md).
Nền chung của nhóm Ktek: [`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md) · [`THEM-SLOT-KTEK.md`](THEM-SLOT-KTEK.md).
Nền chung của họ cc30: [`../../HOP-DONG-SLOT-CC30.md`](../../HOP-DONG-SLOT-CC30.md) · [`../../THIET-KE-SLOT-CC30.md`](../../THIET-KE-SLOT-CC30.md).
Bản đi trước cùng biến thể dây: [`HOP-DONG-NHIP-DIEU-SAN-CO.md`](HOP-DONG-NHIP-DIEU-SAN-CO.md).

## 1. Phạm vi và nguồn

Một ô sảnh `kts_9775` "Sư Tử Hộ Vệ", bundle `ktek_slotv3_9775`, **biến thể C** của dây slot Ktek: `USE_SHORT_PARAM` bật
⇒ tên ô **ngắn**, thân **phẳng**, boolean là chữ `"T"` / `"F"`, kênh đẩy hũ tên `jud` (KHAO-SAT-KTEK.md §3.4).
Cảnh `g9775-VI`.

Nguồn (chỉ đọc, hai cổng trùng từng byte ở bundle Ktek):

| Viết tắt | Tệp (tính từ `assets/` của client) |
|---|---|
| C | `subgames/ktek_slotv3_9775/scripts` — mã của bundle |
| CFG | `scripts/T481/GameConfig9775.ts` — **cấu hình bàn, 100 đường, mầm hũ thử**; nằm ở cây dùng chung, KHÔNG ở trong bundle |
| REC | `subgames/ktek_slotv3_9775/_frompack/TutorialData9775_VND.json` — **bản ghi khung THẬT của server Ktek**, sha256 `8ca0b1a…eac1867` |
| REC-USD | `…/_frompack/TutorialData9775_USD.json` — cùng phiên ấy bằng USD, sha256 `d0ec293…5759ab`; dùng để chứng minh mầm hũ |
| L | `scripts/T215/slotlib.js` — thư viện slot v3 (vận chuyển, bảng đổi tên khoá, lịch sử cược) |
| LOBBY | `backend/src/Platform.Api/Dialects/SimmsJson/Lobby/{go88,hitclub}.capturedLobby.json`, `jackpotConfig.json` |

Ảnh luật: `subgames/ktek_slotv3_9775/Sprites/.../9775_Info_1.png` … `_Info_9.png` (sư tử, Wild, vòng miễn phí, thanh hệ số,
chuỗi quay lại, bảng trả).

🔴 **Thân phẳng.** REC bọc mỗi bước trong `{"9775":{"data":{…}}}`, nhưng đó là hình của **tệp hướng dẫn**: `L:7686` bóc lớp
đó ra, còn `L:7931` đọc `s = this.useShortParam ? e.data : e.data[this.serviceId].data`. Vậy `state-updated` của bản này
phẳng (`Cc30SlotDialect.Short`, `NestsSteps = false`).

## 2. Vào bàn

Cửa **cc30** (`Platform.GameHost/Games/Cc30/**`): socket.io v2 ở `/socket.io/`, phong bì XOR, uplink `q52`.
`ICc30Game.ServiceId` của game này là `"9775"`.

Khung vào bàn (`Cc30SlotGame`, tên ô ngắn): `cId`, `exD`, `jp`, `gCN`.

- `exD` mang **ba ô** (`GuardianLionsFrames.Extend`):
  - `mb` = `"1;1000,2;2000,3;3000,4;5000,5;10000,6;20000,7;30000,8;50000,9;100000,a;200000,b;300000,c;500000,d;1000000"` —
    **mười ba** bậc cược, một lượt quay là 40 xu đường (`Cc30SlotFrame.Ladder`; client lấy **ký tự đầu** mỗi khoá nên bậc
    thứ mười trở đi là `a`…`d`, L:9397-9410).
  - `ed` = `"bw:10;50;100"` — ba ngưỡng thắng lớn, tính theo **tổng cược** (L:3916-3938 `parseExtendData`). Đây là bộ duy
    nhất khớp cả mười một bước có thưởng của REC: 9,25 tổng cược không có biểu ngữ, 92,95 → `MEGA`, 453,125 và 5.000 →
    `SUPER`.
  - `eb` = `"0;1,1;9"` — **hai bậc phụ**: lượt thường `0` và lượt **mua vòng miễn phí** `1`, giá bằng 9 lượt thường
    (360 xu). Giá trị là **hệ số nhân**, không phải số xu: client tính tiền của nút Mua bằng
    `extraBets["1"] × mainBets[betKey]` (L:2496-2498 `getTotalExtraBet`), và bội số nguyên giữ ví client khớp sổ.
    🔴 Thiếu `eb` thì `extraBets["1"] || 1` ⇒ popup báo giá bằng một lượt thường, client trừ ví theo giá đó rồi server từ
    chối lệnh. `mb` và `eb` đều được khoá bằng **ký tự đầu** của mỗi mục (L:2280-2296 `parseBetConfig`), nên `mb` chỉ được
    có một mục mỗi **bậc cược**.
- Phiên đang mở gửi kèm dưới khoá `<userId>` (`GuardianLionsFrames.Resume`), §4.3.
- Hũ trong game: mười ba khoá `9775_1_GRAND` … `9775_d_GRAND` (§7).

## 3. Lệnh lên

| `cmd` | Nghĩa | Thân |
|---|---|---|
| `ng` | lượt quay trả tiền | `bId` (khoá mức cược + khoá bậc phụ, vd. `"40"`; `"41"` là lượt **mua**), `cId` |
| `rg` | một lượt quay lại | `cId` |
| `fg` | một lượt quay miễn phí | `cId` |
| `glt` | xin khung mới nhất (bắt kịp sau mất mạng) | `cId` |
| `…-trial-request` | các lệnh chơi thử | như trên, không chạm tiền |

`PlayCommand.Respin` của tầng họ là lệnh `rg` — bản này là **bản đầu của dòng dùng nó**.

🔴 **Nút "Mua vòng miễn phí" KHÔNG có lệnh riêng.** `HAS_BUY_FEATURE = true` (`CFG:572`; cảnh chơi `g9775L.fire` cắm
`BuyFeatureModule` 7 chỗ). Bấm xác nhận ⇒ `C/T259/BuyFeatureModule.ts onBtnConfirm` ⇒ `L:5375-5393 makeScriptBuyFeatureSpin`
dựng đúng một `_sendBuyFeatureSpinToNetwork` với `"" + betKey + extraBet`, và `L:9838 sendBuyFeatureSpin` gọi thẳng
`triggerSpinRequest` — tức một lệnh `ng` bình thường, chỉ khác `bId`. Server đọc bậc phụ 1 là "mua" và trả một lượt mở
vòng miễn phí (§5 thiết kế). Client tự trừ ví theo giá nó tính từ `eb` **trước khi** lệnh đi (`L:5701-5703`), nên giá hai
bên phải bằng nhau đến từng xu.

## 4. Khung xuống

### 4.1 Đầu khung (mọi bước)

`Cc30SlotFrame.ShortHead` viết đúng thứ tự REC: `id` (phiên chơi), `sId` `"9775"`, `cId` (không có ở khung resume),
`v` (số bước, đếm từ 1), `bId`, `isF` (`"T"`/`"F"`), `isT`; chơi thử ghi thêm `bt`, `rt`, `tJ`, `wallet`, `isTrialMode`
**sau** đó (`Cc30SlotTrial`). REC **không có** `uId` và `stateType` ở bất kỳ bước nào ⇒ không gửi.

### 4.2 Thân một bước

| Ô | Nghĩa | Khi nào có |
|---|---|---|
| `s`, `ss` | chế độ: 1 lượt trả tiền, 2 lượt miễn phí, 8/81 lượt quay lại | luôn |
| `nm` | chế độ kế: 8 còn nợ lượt quay lại, 2 còn vòng miễn phí, 1 khi phiên xong | luôn |
| `fm` | cây resume: `"1:2"` khi vòng miễn phí còn chạy, `"1"` ở mọi chỗ khác (L:3826-3846 bỏ mọi mã quay lại khỏi cây) | luôn |
| `mx0` | lưới **trước** khi sư tử bên phải ném Wild | luôn |
| `mx` | lưới sau khi ném — **đường được đọc từ đây** | luôn |
| `rCgRl` | các nhóm cuộn đã gộp, §4.5 | luôn |
| `gGbI` | các khối GigaBlox của những nhóm ấy, §4.5 | luôn |
| `rScr` | bàn đang cao mấy hàng | chỉ lượt của chuỗi trả tiền đã cao hơn 4 hàng |
| `rta` | chuỗi đã quay lại mấy lần (= `rScr` − 4) | cùng lúc với `rScr` |
| `rRe` | còn nợ một lượt quay lại | khi bước sau là `rg` |
| `mul` | hệ số của bảng ở lượt này | chỉ lượt miễn phí |
| `muliF` | các ô mang huy hiệu và hệ số của từng ô, §4.6 | chỉ lượt miễn phí |
| `pl` | các đường trúng, §4.4 | khi có đường trúng |
| `wa`, `cfa` | lượt này trả bao nhiêu (**chưa** gồm quỹ hũ); hai ô luôn bằng nhau trong REC | khi > 0 |
| `wat` | cả phiên đã trả bao nhiêu (**đã** gồm quỹ hũ) | khi > 0 |
| `fa` | riêng các lượt miễn phí đã trả bao nhiêu (**chưa** gồm quỹ hũ) | khi > 0 |
| `fta` | tổng số lượt miễn phí của vòng này | khi > 0 |
| `fRe` | còn bao nhiêu lượt miễn phí | khi > 0 |
| `fg` | lượt này **cho thêm** bao nhiêu lượt miễn phí | khi > 0 |
| `tScC` | sư tử bên trái đang giữ mấy Scatter, §4.6 | khi > 0 |
| `jp`, `jpAmt` | hũ nổ, §7 | khi nổ |
| `wt`, `bwa` | biểu ngữ thắng lớn, §4.7 | khi `wa` ≥ 10 tổng cược |

Ô nào REC bỏ trống thì bỏ hẳn, không gửi 0 — client đọc `undefined` là "không có" và mọi chỗ đọc trong lúc chơi đều có
mặc định (`C/T481/MascotLeft9775.ts:313` `t = 0`, `C/T481/ProgressBarManager9775.ts:53-67` `|| 0`). Một ngoại lệ ở **lịch
sử**, §6.

### 4.3 Phiên resume

Phiên của bản này mở được ở **hai** chỗ: đang nợ một lượt quay lại của chuỗi trả tiền, hoặc đang trong vòng miễn phí.
Client đọc khung resume bằng chính mã đọc một bước (`L:9470-9479` gọi `parseDataPS` rồi `parseResumeTree`), nên khung
resume mang: đầu khung không `cId`; lưới và hai ô GigaBlox của bước vừa chơi; `pl` nếu bước ấy trúng; `tScC`, `fta`,
`fRe`, `fa`, `wat` theo phiên.

| | nợ lượt quay lại | trong vòng miễn phí |
|---|---|---|
| `s` / `ss` / `nm` | 8 / 81 / 8 | 2 / 2 / 2 |
| `fm` | `"1"` | `"1:2"` |
| `rScr` | số hàng chuỗi đang đứng | **8** (bàn miễn phí) |
| `nmBrSC` | — | số hàng chuỗi trả tiền đang đứng |
| `rta`, `rRe` | có | — |
| `mul`, `muliF` | — | có |

🔴 **`nmBrSC` là bắt buộc ở resume giữa vòng miễn phí.** Kịch bản resume của người viết chế độ thường đọc
`normalBaseRowSizeCurrent` **trước tiên** khi `subState` khác 81 (`C/T484/NormalGameWriterModule9775.ts:12-24`:
`c = i || o || n; c -= 4`), và nếu nó rơi về `rowSizeCurrent` = 8 thì bàn trả tiền phía sau được dựng lại cao 8 hàng —
sai hẳn so với chuỗi mà người chơi bỏ dở.

Không gửi `nMx` / `fMx` / `nRCgRl` / `nGGbI`: bản này lấy lưới dựng lại từ lưới chính
(`C/T481/GameDataStore9775v3.ts:174-184` có đủ nấc rơi về `o.reelChoosenGigaReel`, `o.gigaBloxInfo`, và
`C/T484/FreeGameDirectorModule9775.ts` phát `RESUME_TABLE_MATRIX` từ chính nó).

### 4.4 `pl` — một đường trúng

`"<đường>;<số cuộn>;<tiền 4 số lẻ>;<biểu tượng>;<hệ số>"`, vd. `"58;5;6250.0000;7;10"` (L:8980-8996 `convertPayLine`).
Số đường đếm **từ 1**. Tiền đã nhân hệ số.

🔴 **Hệ số đi ở đây là hệ số CỦA ĐƯỜNG ẤY, không phải của bảng.** Huy hiệu chỉ nhân đường nào có chuỗi trả **chạm** một
ô mang huy hiệu; cùng một bước có đường ×10 và đường ×1 (REC bước 7). Bước ngoài vòng miễn phí luôn ghi `1`.
🔴 Và ghi **số nguyên trần** (`;10`), không phải `;10.0` như Nhịp Điệu Sân Cỏ — REC của bản này ghi vậy ở cả 11 bước có
thưởng.

### 4.5 `rCgRl` và `gGbI` — cuộn gộp và khối

- `rCgRl` = các **nhóm cuộn đã gộp**: số cuộn trong một nhóm nối bằng `;`, các nhóm nối bằng `,` (vd. `"0;1"`,
  `"1;2,3;4"`). Client tách đúng vậy và đánh dấu **mọi** cuộn nó kể là cuộn gộp, bất kể nhóm rộng bao nhiêu
  (`C/T481/GameDataStore9775.ts:520-536` `parseGigaReels`, `:558-569` `applyGigaReelsToMap`) — nên **cuộn lẻ không bao giờ
  được kể ở đây**.
- `gGbI` = một mục cho mỗi khối của những nhóm ấy: `"<biểu tượng>:<ô>;<ô>;…"`, các mục nối bằng `,`
  (`:463-516` `parseGigaBloxInfo` đọc góc khối từ chính danh sách ô). Biểu tượng đọc từ `mx` (**sau** khi ném Wild): REC
  bước 22 có khối `K` ở chỗ `mx0` còn là `6`. Thứ tự các mục và thứ tự ô trong một mục **không quan trọng** (REC bước 22
  kể khối hàng 0-2, rồi hàng 6-7, rồi hàng 3-5).

🔴 **Mỗi bàn luôn có ít nhất một nhóm.** `C/T489/SlotTableModule9775.ts:147-152` `checkSoundReelStop` đọc
`playSession.reelGigaMap[cuộn]` không kiểm null, mà bản đồ ấy chỉ được dựng khi `rCgRl` có mặt
(`C/T481/GameDataStore9775v3.ts:39`) ⇒ bàn không có nhóm nào làm client **ném lỗi ngay khi cuộn dừng**. Cả 26 bàn của REC
đều có: 25 bàn một nhóm, 1 bàn hai nhóm.

### 4.6 `mul`, `muliF`, `tScC` — hệ số của vòng miễn phí

- `tScC` là số Scatter sư tử bên trái **đang giữ**. Ở chuỗi trả tiền nó đếm Scatter của cả chuỗi; bước mở vòng miễn phí
  gửi đúng số ấy (REC bước 0: `tScC` 5 cạnh `fg` 5 và `fta` 5), rồi vòng miễn phí **đổ về 0** và gom lại từ đầu (bước 1:
  không có `tScC` nào).
- `mul` là hệ số của bảng **sau khi** cộng Scatter của chính lượt đó: `tScC` 0-1 → 2, 2-5 → 3, 6-11 → 5, từ 12 → 10
  (`C/T481/ProgressBarFree9775.ts:12`; REC bước 2 `tScC` 2 đi cùng `mul` 3, bước 11 `tScC` 12 đi cùng `mul` 10).
- `muliF` = `"<ô>:<hệ số>"` nối bằng `,`, một mục cho **mỗi ô** mang huy hiệu, mọi ô cùng một số là `mul`
  (`C/T481/GameDataStore9775.ts:235-252` `parseMultiplierInfo` đọc từng ô một).

Huy hiệu rơi theo **đơn vị**: hai đơn vị mỗi lượt, một phần ba số lượt có đơn vị thứ ba (REC: 9 trên 25 lượt). Một đơn vị
hoặc là **trọn một khối GigaBlox**, hoặc là **một ô** của cuộn lẻ (REC bước 1: trọn khối `2:8;9;16;17` cộng hai ô lẻ 36 và
45). Hai đơn vị rơi vào cùng một cuộn lẻ là chuyện thường (bước 6: cuộn 1 hàng 0 và hàng 2, cùng một dải).
⚠️ Một ngoại lệ trong bản ghi: bước 10 đánh dấu 12 trên 15 ô của khối; 24 bước còn lại đều trọn khối. Ta làm theo số đông.

### 4.7 `wt` / `bwa` — thắng lớn

Server quyết: client bật biểu ngữ khi có **cả hai** ô, lấy bậc từ tên trong `wt` và dùng ba ngưỡng của `ed` làm chặng đếm
tiền (`C/T482/WinEffectModule9775.ts:105-120`). Bậc theo `wa` so với tổng cược: ≥ 100 → `SUPER`, ≥ 50 → `MEGA`, ≥ 10 →
`BIG`, dưới nữa không gửi gì. Quỹ hũ **không** tính vào: REC bước 21 trả 46.250 (9,25 tổng cược) cạnh `jpAmt` 5.000.050
và **không** có `wt`.

## 5. Bản ghi thật của server cũ

REC là **một phiên, 26 bước**: một lượt trả tiền cho thấy 5 Scatter (không trúng đường nào) mở 5 lượt miễn phí, rồi 25
lượt miễn phí — Scatter rơi thêm ở các bước 2, 5, 7, 11, 12, 17 và 21 nâng tổng lên 25 lượt, và ở bước 21 sư tử gom đủ
**20** Scatter nên **nổ hũ** `9775_4_GRAND` 5.000.050; sau đó không Scatter nào rơi nữa và vòng chơi nốt 4 lượt còn lại.
Bước 15 cả bàn thành Wild, trả 25.000.000 = 100 đường × 200 xu × ×10 × 125 xu.

`GuardianLionsFramesTests` quay lại đúng phiên ấy từ `mx0` / `mx` / `muliF` của từng bước và so **từng ô một**: khung của
ta phải có đúng tập khoá ấy, đúng giá trị ấy, không thừa ô nào — trừ các ô chơi thử ghi thêm sau (`bt`, `rt`, `wallet`,
`tJ`, `tJW`, `isTrialMode`). Ba chỗ so **lỏng**, vì server cũ viết chúng không theo thứ tự: `gGbI` và `muliF` so theo
**tập**, còn `jp` so theo **số** (server cũ ghi `"5000050.0"` theo lối Java).

`tJ` của REC mang **cả hai** đồng tiền: 13 khoá VND `9775_<mức>_GRAND` và 12 khoá USD `9775_<mức>_USD_GRAND`. Ta phục vụ
một đồng tiền nên chỉ gửi 13 khoá VND.

## 6. REST và lịch sử

Cùng một REST cho cả họ (`Cc30SlotRest`, docs/HOP-DONG-SLOT-CC30.md §13). Phần riêng của bản này
(`GuardianLionsFrames`):

- `bettingLines` của dòng tổng = **40** (bàn người chơi được chia). Mỗi bước của chi tiết tự khai số đường của bàn
  **chính nó**: 40 + 15 × (số hàng − 4).
- `data.scroll`: `"<chỉ số>:<chế độ>:0"`, chế độ `normal`, `respin` hoặc `free`. Slotlib tự đánh số các tab quay lại nằm
  dưới lượt sinh ra chúng (L:3312-3371 `_formatScrollData`).
- Một bước của chi tiết: `mode`, `matrixResult` (= `mx`), `matrixFormat` `[8,8,8,8,8,8]`, `betDenom`, `totalBetAmount`,
  `bettingLines`, `paylines` (**mảng** chuỗi `pl`), `winAmount`, và `result.metaDataDetail` mang đúng các tên **ngắn** của
  một bước: `ss`, `rScr`, `rCgRl`, `gGbI`, `mul`, `muliF`, cộng `tScC`, `fg`, `jpAmt` khi có. Bảng đổi tên của slotlib
  chạy **đệ quy** (`T215/sharelib.js:1032-1055` `mapObjectKey`), rồi `C/T488/BetHistoryGameMode9775.ts:46-57` chạy tiếp
  `mapDataPS` lên `metaDataDetail` và trộn vào dòng.
- 🔴 **`ss` phải đi trong `metaDataDetail`**: dòng chế độ `respin` được xếp về phía game trả tiền bằng
  `metaDataDetail.subState`, thiếu nó thì bị vẽ như một lượt miễn phí (`L/T307/GameModeHistory.ts:47-50`).
- 🔴 **Bước miễn phí luôn mang `tScC`, kể cả 0** — khác với khung lúc chơi. Sư tử của chi tiết đọc thẳng `t.toString()`
  không kiểm null (`C/T488/BetHistoryGameMode9775.ts:143-152` gọi `C/T485/MascotHistory9775.ts:78-85`), nên một lượt miễn
  phí không gom được Scatter nào sẽ **ném lỗi ngay chỗ vẽ dòng**. Bước trả tiền thì đọc `fg` và có kiểm (`:68-77`).
- Lịch sử cược chung mọi game: `game_id` `"kts_9775"`, `game_name` "Sư Tử Hộ Vệ". Mã vòng: `SH` (`HistoryRounds.Cc30CodeOf`).
  Lời tả: "N lượt quay lại", "Vòng miễn phí", "Nổ hũ GRAND".

## 7. Hũ trên sảnh

**Mười ba quỹ, một GRAND mỗi mức cược** — dạng mặc định của cả họ (`Cc30SlotFrame.PoolKey`): `9775_1_GRAND` …
`9775_d_GRAND`, tiền tố `9775_` (CFG `JP_PREFIX_EVENT`). Mầm = **1.000 lần tiền cược của chính mức ấy** (40.000 xu), và
tỉ lệ góp là **1 %** của mỗi lượt trả tiền. Cả hai số do REC chứng minh: mầm `9775_4_GRAND` là 5.000.000 trên lượt 5.000
(REC-USD: 2.000 trên lượt 2.00 — 40.000 xu cả hai), và quỹ ấy trong phiên đứng ở **5.000.050**, hơn mầm đúng **50** = 1 %
của một lượt 5.000 mà phiên đã chơi. Kênh đẩy là `jud`.

Ô sảnh `kts_9775` đọc **bốn** khoá, mỗi khoá một dòng `LobbyKeyedJackpot` (`Cc30LobbyTiles`):

| Chỗ đọc | Khoá | Nguồn |
|---|---|---|
| bốn tab cược của ô | `9775_a_GRAND` … `9775_d_GRAND` | `go88.capturedLobby.json` :285, :517, :769, :961 · `hitclub` :291, :529, :787, :995 |
| bảng hũ của sảnh | cùng bốn khoá ấy | `jackpotConfig.json` :70 — client **không** có mục nào cho `kts_9775` trong `JackpotConfigManager`, nên nhãn của ô lấy khoá **cuối** (`T588/LobbyViewController.ts:1170-1193`) |

Chín mức cược rẻ hơn vẫn có quỹ, chỉ là sảnh không hiện. Game đóng thì không có dòng nào — `ReadIconPoolsAsync` chỉ đọc
game đang mở.

## 8. Từ chối

Như cả họ (`Cc30SlotRefusal`, docs/HOP-DONG-SLOT-CC30.md §12): `cd` mang mã, thân rỗng, chưa ghi gì.
`ng` khi phiên còn mở ⇒ `SessionOpen`, client vào bàn lại và resume. `rg` hay `fg` khi không có phiên ⇒ `NoSession`;
`rg` khi phiên không nợ lượt quay lại, hay `fg` khi vòng miễn phí đã hết ⇒ `WrongStep`.

## 9. Câu đã chốt

| # | Câu | Trả lời |
|---|---|---|
| 1 | Có tệp `GameConfig9775.ts` không? | **Có** — ở cây dùng chung `scripts/T481`, 707 dòng. Phiếu ghi là không, đã báo lead 28/12 |
| 2 | Mấy mức cược? | **13**, khoá `1`…`9`, `a`…`d` — nhiều hơn trần 11 của `CoinBet`, đã nới ở gói dùng chung V1080 |
| 3 | Ô sảnh đọc mấy khoá? | **Bốn**, bốn mức đắt nhất (`a`…`d`); `jackpotConfig.json` phải tự khai vì client không có mục nào |
| 4 | Tỉ lệ góp hũ? | **1 %** — quỹ mức 4 của REC đứng trên mầm đúng 50 xu sau một lượt 5.000 |
| 5 | Hệ số của `pl`: của bảng hay của đường? | **Của đường** — REC bước 7 có cả ×5 và ×1 trong một bước |
| 6 | `pl` ghi hệ số `10` hay `10.0`? | **`10`**, số nguyên trần — khác Nhịp Điệu Sân Cỏ |
| 7 | Bàn không có nhóm GigaBlox nào được không? | **Không** — client ném lỗi lúc cuộn dừng; mỗi bàn luôn có ít nhất một nhóm |
| 8 | Huy hiệu đánh dấu trọn khối hay từng ô? | **Trọn khối** với khối GigaBlox, **một ô** với cuộn lẻ (bước 10 của REC lệch, 24 bước kia thì không) |
| 9 | Lượt quay lại nằm ở đâu trong lịch sử? | Ở **game trả tiền**: `ss` 81 đi trong `metaDataDetail`, chế độ của dòng là `respin` |
