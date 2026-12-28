# Hợp đồng dây: Nhịp Điệu Sân Cỏ (`kts_9710`, mã chuẩn 631)

Ngày: 2026-12-27 · Trạng thái: ĐANG DỰNG (gói C chat 47 đợt 4) — luật, phép đo 95 %, dây và lịch sử đã xong và xanh;
migration, trang quản trị và công tắc `game.game_switch` 631 ở gói sau, công tắc **ĐÓNG** khi tạo.

Mục lục: 1 Phạm vi và nguồn · 2 Vào bàn · 3 Lệnh lên · 4 Khung xuống · 5 Bản ghi thật của server cũ · 6 REST và lịch sử ·
7 Hũ trên sảnh · 8 Từ chối · 9 Câu đã chốt

Thiết kế (luật, tỉ lệ trả, bảng DB, quản trị): [`THIET-KE-SLOT-NHIP-DIEU-SAN-CO.md`](THIET-KE-SLOT-NHIP-DIEU-SAN-CO.md).
Nền chung của nhóm Ktek: [`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md) · [`THEM-SLOT-KTEK.md`](THEM-SLOT-KTEK.md).
Nền chung của họ cc30: [`../../HOP-DONG-SLOT-CC30.md`](../../HOP-DONG-SLOT-CC30.md) · [`../../THIET-KE-SLOT-CC30.md`](../../THIET-KE-SLOT-CC30.md).

## 1. Phạm vi và nguồn

Một ô sảnh `kts_9710` "Nhịp Điệu Sân Cỏ", bundle `ktek_slotv3_9710`, **biến thể C** của dây slot Ktek (KHAO-SAT-KTEK.md §3.2:
`USE_SHORT_PARAM` bật ⇒ tên ô **ngắn**, thân **phẳng**, boolean là chữ `"T"` / `"F"`). Cảnh `g9710-VI`.

Nguồn (chỉ đọc, hai cổng trùng từng byte — `cmp` 2026-12-27):

| Viết tắt | Tệp (tính từ `assets/`) |
|---|---|
| C | `subgames/ktek_slotv3_9710/scripts` — mã của bundle |
| REC | `subgames/ktek_slotv3_9710/_frompack/9710-Tutorials-VND.json` — **bản ghi khung THẬT của server Ktek**, sha256 `7b1c615…331cbf` |
| L | `scripts/T215/slotlib.js` — thư viện slot v3 (vận chuyển, bảng đổi tên khoá `pt`, lịch sử cược) |
| LOBBY | `backend/src/Platform.Api/Dialects/SimmsJson/Lobby/{go88,hitclub}.capturedLobby.json`, `jackpotConfig.json` |

Ảnh luật: `C/../Sprites/_2/9710_Info_1.png` … `_Info_7.png` (Linh Vật, bảng trả, thanh điểm, vòng miễn phí, hũ).

🔴 **Thân phẳng, không lồng.** Tệp REC bọc mỗi bước trong `{"9710":{"data":{…}}}`, nhưng đó là hình của **tệp hướng dẫn**:
`L:7686` bóc lớp đó ra trước khi đưa vào máy trạng thái, còn `L:7931` đọc `s = this.useShortParam ? e.data : e.data[this.serviceId].data`
— bật cờ thì thân là `e.data` trơ. Vậy `state-updated` của bản này **phẳng** (`Cc30SlotDialect.Short`, `NestsSteps = false`).

## 2. Vào bàn

Cửa **cc30** (`Platform.GameHost/Games/Cc30/**`): socket.io v2 ở `/socket.io/`, phong bì XOR, uplink `q52`.
`ICc30Game.ServiceId` của game này là `"9710"`.

Khung vào bàn (`Cc30SlotGame`, tên ô ngắn): `cId`, `exD`, `jp`, `gCN`.

- `exD` mang **hai ô** (`PitchRhythmFrames.Extend`):
  - `mb` = `"1;1000,2;2000,3;5000,4;10000,5;20000,6;50000,7;100000,8;200000,9;500000,a;1000000"` — mười bậc cược, một vòng
    quay là 20 xu đường (`Cc30SlotFrame.Ladder`; client lấy **ký tự đầu** mỗi khoá nên bậc thứ mười là `a`, L:9397-9410).
  - `ed` = `"bw:10;50;100"` — ba ngưỡng thắng lớn, tính theo **tổng cược** (L:3916-3938 `parseExtendData` tách bằng `#`, phần
    `bw` tách tiếp bằng `;`). Đây là bộ duy nhất khớp cả bốn bước có thưởng của REC: 6,6 tổng cược không có biểu ngữ,
    47 → `BIG`, 136,5 → `SUPER`, 415,1 → `SUPER`.
  - Không có `eb`: bản này chỉ có một bậc phụ, khoá `0`, client không mời chọn.
  - **Thanh 5 điểm KHÔNG đi ở đây.** Client tự giữ đếm theo `betId` và chỉ nạp từ khung của từng vòng quay
    (`C/T494/NormalGameDirectorModule9710.js:300-320`), nên một mức cược chưa quay lần nào trong phiên này vẽ thanh rỗng.
    Server vẫn là nguồn sự thật: `pCL` của mỗi vòng tính tiền ghi đè nó (§4).
- Phiên đang mở gửi kèm dưới khoá `<userId>` (`PitchRhythmFrames.Resume`), §4.3.
- Hũ trong game: mười khoá `9710_1_GRAND` … `9710_a_GRAND` (§7).

## 3. Lệnh lên

| `cmd` | Nghĩa | Thân |
|---|---|---|
| `ng` | vòng tính tiền | `bId` (khoá mức cược + khoá bậc phụ, vd. `"70"`), `cId` |
| `fg` | một vòng miễn phí | `cId` |
| `glt` | xin khung mới nhất (bắt kịp sau mất mạng) | `cId` |
| `…-trial-request` | các lệnh chơi thử | như trên, không chạm tiền |

Biến thể C ⇒ tên ô **ngắn**: `cId`, `cd`, `exD`, `jp`, `gCN`; `state-pushed` mang thêm `cIdt`.

## 4. Khung xuống

### 4.1 Đầu khung (mọi bước)

`Cc30SlotFrame.ShortHead` viết đúng thứ tự REC: `id` (phiên chơi), `sId` `"9710"`, `cId` (không có ở khung resume),
`v` (số bước, đếm từ 1), `bId`, `isF` (`"T"`/`"F"`), `isT` (luôn `"F"`; chơi thử ghi thêm `isTrialMode: true` **sau** nó,
ô sau thắng — `Cc30SlotTrial`).

🔴 REC **không có** `uId` và `stateType` ở bất kỳ bước nào ⇒ không gửi (khác biến thể A của The Witcher).

### 4.2 Thân một bước

| Ô | Nghĩa | Khi nào có |
|---|---|---|
| `s`, `ss` | chế độ: 1 vòng tính tiền, 2 vòng miễn phí | luôn |
| `nm` | chế độ kế: 1 khi phiên xong, 2 khi còn vòng miễn phí | luôn |
| `fm` | cây resume: `"1"` ở vòng tính tiền và khi phiên xong, `"1:2"` khi vòng miễn phí còn chạy (L:3826-3846) | luôn |
| `mx0` | lưới sau khi Linh Vật phủ kín cuộn của mình | luôn |
| `mx` | `mx0` cộng các Wild phụ của Clutch — **đường được đọc từ đây** | luôn |
| `nMx` | lưới của vòng tính tiền đã mở vòng miễn phí (`normalGameMatrix`) | chỉ khung resume, §4.3 |
| `fMx` | lưới của vòng miễn phí cuối (`freeGameMatrix`) | chỉ khung resume, khi đã quay ít nhất một vòng |
| `mul` | hệ số nhân của vòng này: của Maple khi Maple xuống, không thì 1 | luôn |
| `pl` | các đường trúng, §4.4 | khi có đường trúng |
| `iCa` | thưởng nóng của Zayu, tính bằng tiền | khi Zayu xuống |
| `wa` | vòng này trả bao nhiêu (đã gồm `iCa`, **chưa** gồm quỹ hũ) | khi > 0 |
| `wat` | cả phiên đã trả bao nhiêu (đã gồm quỹ hũ) | khi > 0 |
| `fa` | riêng các vòng miễn phí đã trả bao nhiêu | khi > 0 |
| `fta` | tổng số vòng miễn phí của vòng này | khi > 0 |
| `fRe` | còn bao nhiêu vòng miễn phí | khi > 0 |
| `fg` | vòng này **cho thêm** bao nhiêu lượt: 7 khi mở, 2 khi kích lại | khi > 0 |
| `wFi` | ba Linh Vật đứng ở bậc nào, §4.5 | mọi vòng miễn phí, và vòng tính tiền có Linh Vật xuống |
| `pCL` | thanh điểm sau vòng này, 0…5 | vòng tính tiền **không** mở vòng miễn phí |
| `jp`, `jpAmt` | hũ nổ, §7 | khi nổ |
| `wt`, `bwa` | biểu ngữ thắng lớn, §4.6 | khi `wa` ≥ 10 tổng cược |

Ô nào REC bỏ trống thì bỏ hẳn, không gửi 0 — client đọc `undefined` là "không có" (vd. `setProgressBarCollected` bỏ qua
`pCL` giả, `C/T494/BaseDirectorModule9710.ts:186-190`).

### 4.3 Phiên resume

Phiên của bản này **chỉ mở được khi đang trong vòng miễn phí** (vòng tính tiền hoặc đóng phiên ngay, hoặc mở vòng miễn phí).
Client đọc khung resume bằng **chính mã đọc một bước** (`L:9470-9479` gọi `parseDataPS` rồi `parseResumeTree`), nên khung
resume mang: đầu khung không `cId`, `s`/`ss`/`nm` = 2, `fm` = `"1:2"`, lưới của **vòng miễn phí cuối** (chưa có vòng nào thì
của vòng tính tiền), `wFi`, `fta`, `fRe`, `fa`, `wat`, `pCL`.

🔴 **`nMx` là bắt buộc, và chỉ có ở khung resume.** `nMx` (`normalGameMatrix`) là lưới **vòng tính tiền đã mở vòng miễn phí**;
`fMx` (`freeGameMatrix`) là lưới **vòng miễn phí cuối**, chỉ gửi khi đã quay ít nhất một vòng. Lúc chế độ thường bàn giao vòng
cho chế độ miễn phí, `C/T494/NormalGameDirectorModule9710.js:254-256` đọc `normalGameMatrix.indexOf("K1")` **không kiểm null**;
thiếu `nMx` ⇒ `TypeError` **bị `L:4947-4951` nuốt vào catch của chính người chỉ huy** ⇒ vòng miễn phí không bao giờ chạy lại,
người chơi ngồi trước bàn chết, không một dòng lỗi nào nổi lên. Chế độ miễn phí thì ưu tiên `fMx` rồi mới tới `nMx` để dựng
lại các Linh Vật đang đứng (`C/T494/FreeGameDirectorModule9710.ts:144-170` `syncResumeTable`) — cả hai chỗ đó đều có kiểm null.
Bản ghi REC không có khung resume nào (nó là một phiên chơi liền mạch), nên hai ô này đọc ra từ mã client, và kiểm bằng e2e:
đi ra sảnh giữa vòng miễn phí rồi vào lại qua ô sảnh.

### 4.4 `pl` — một đường trúng

`"<đường>;<số cuộn>;<tiền 4 số lẻ>;<biểu tượng>;<hệ số>.0"`, vd. `"1;3;15000.0000;Q;3.0"`
(L:8980-8996 `convertPayLine`). Số đường đếm **từ 1** (`PaylineConfig9710.ts` `PAY_LINE_MATRIX` là một object khoá `1`…`20`).
Tiền đã nhân `mul`. Biểu tượng là mã của ô, trừ khi dãy trúng là dãy **của chính Wild** — khi đó là mã Linh Vật ở ô đầu đường
(REC bước 9: `"2;5;3500000.0000;K1;7.0"`).

### 4.5 `wFi` — ba Linh Vật

`"K1:<bậc>:<giá trị>;K2:<bậc>:<giá trị>;K3:<bậc>:<giá trị>"`, vd. `"K1:1:3;K2:1:3;K3:0:1"`. Luôn đủ ba, kể cả bậc 0.
Giá trị là **tác dụng ở bậc đó**: Maple hệ số ×2 ×3 ×5 ×7, Zayu thưởng nóng 1 3 5 7 tổng cược, Clutch 1 2 3 5 Wild phụ.
Client đọc bậc để vẽ ba thanh (`C/T500/BetHistoryGameMode9710.ts:112-127`) và đọc giá trị để ghi nhãn bên cạnh Wild (:129-137).
🔴 Nó đọc `wFi` **không kiểm null** ngay khi lưới có `K2` (`C/T491/GameDataStore9710.ts:29-31`), nên vòng tính tiền có Linh Vật
xuống cũng phải gửi.

### 4.6 `wt` / `bwa` — thắng lớn

**Server** quyết có biểu ngữ hay không: client bật nó khi có **cả hai** ô (`GameDataStore.isBigWin`), lấy bậc từ tên trong `wt`
(`C/T492/WinEffectModule9710.ts:299` đọc `WinEffectLevelEnum[winType]`) và dùng ba ngưỡng của `ed` làm các chặng đếm tiền
(`:294-301`, `winRate = winAmount / totalBet`). Bậc theo `wa` so với tổng cược: ≥ 100 → `SUPER`, ≥ 50 → `MEGA`, ≥ 10 → `BIG`,
dưới nữa thì không gửi gì. Quỹ hũ **không** tính vào (REC bước 9: `bwa` 41.510.000 cạnh `jpAmt` 50.001.000).

### 4.7 Thanh 5 điểm

`pCL` là số điểm đứng trên thanh **sau** vòng này, **kể cả điểm thứ năm**: client thắp viên thứ năm, bật hiệu ứng đầy, rồi
tự xoá thanh trước khi vòng sau dừng cuộn (`C/T501/ScatterProgressModule9710.ts:24-46`;
`C/T494/NormalGameWriterModule9710.ts:21-25` chạy `_playTriggerScatterProgress` ở pre-stop của vòng sau). Vì thế
`PitchRhythmSession.Bar` là **số đi trên dây** (0…5) còn phần mang sang phiên sau (`PitchRhythmCarry`) là số đó modulo 5.
Vòng mở vòng miễn phí không gửi `pCL`, và client cũng bỏ qua thanh ở vòng đó (`BaseDirectorModule9710.ts:32`).

## 5. Bản ghi thật của server cũ

REC là **một phiên, mười bước**: một vòng tính tiền mở 7 lượt miễn phí, rồi chín vòng miễn phí — kích lại +2 ở bước 3, và bước
cuối ba Linh Vật cùng đứng bậc 3 nên **nổ hũ** `9710_7_GRAND` 50.001.000 và vòng miễn phí dừng ngay dù còn lượt.

`PitchRhythmFramesTests` quay lại đúng phiên ấy từ lưới `mx0` / `mx` của từng bước và so **từng ô một**: khung của ta phải
có đúng tập khoá ấy, đúng giá trị ấy, không thừa ô nào — trừ các ô chơi thử ghi thêm sau (`bt`, `rt`, `wallet`, `trialJpl`,
`isTrialMode`) và `isFinishedTutorial` của riêng tệp hướng dẫn. Một ngoại lệ về **chữ viết**: `jp` của server cũ ghi số theo
lối Java (`"5.0001E7"`), client đọc bằng `Number()` nên ta ghi chữ số thường; phép so sánh so khoá và so **số**.

Các con số khớp đến từng xu: `wa` = đường × `mul` + `iCa`; `fa` cộng dồn trong vòng miễn phí; `wat` = `fa` + quỹ hũ;
`iCa` = giá trị Zayu × tổng cược; `mul` = giá trị Maple khi Maple xuống.

## 6. REST và lịch sử

Cùng một REST cho cả họ (`Cc30SlotRest`, docs/HOP-DONG-SLOT-CC30.md §13), mở khi cổng phục vụ **bất kỳ** bản nào của họ.
Phần riêng của bản này (`PitchRhythmFrames`):

- `bettingLines` = **20** (bản này trả theo đường cố định, `PAYLINE_TYPE.Lines`).
- `data.scroll`: `"<chỉ số>:<chế độ>:0"`, chế độ `normal` cho vòng tính tiền và `free` cho mỗi vòng miễn phí. Client slotlib
  chỉ đọc **ba** trường ấy và tự đánh số các tab miễn phí (L:3312-3371 `_formatScrollData`).
- Một bước của chi tiết: `mode`, `matrixResult` (= `mx`), `matrixFormat` `[4,4,4,4,4]`, `betDenom`, `totalBetAmount`,
  `bettingLines`, `paylines` (**mảng** chuỗi `pl`, không phải một chuỗi như biến thể A), `winAmount`, và
  `result.metaDataDetail` = `{pCL, wFi}` — hai thanh của chi tiết đọc đúng hai ô đó
  (`C/T500/BetHistoryGameMode9710.ts:106-127`). `wFi` đi ở **mọi** bước vì `updateWildInfo` (:129-137) tách nó bất kể chế độ.
  Bước không mang ô hũ nào: chi tiết của client này chỉ tô sáng biểu tượng và không đọc quỹ nào từ server
  (`L/T307/BetHistoryGameMode.ts:232-238`); phần hũ nằm ở dòng tổng của phiên (`totalJpWinAmount`).
- Lịch sử cược chung mọi game: `game_id` `"kts_9710"`, `game_name` "Nhịp Điệu Sân Cỏ" (client không có khoá
  `gameNameConvert` cho nó nên tên đi thẳng), ô "cược của bạn" bỏ trống — mã này không nằm trong `allowShowGameYourBet`.
- Mã vòng của lịch sử: `ND` (`HistoryRounds.Cc30CodeOf`). Lời tả: "Vòng miễn phí", "Nổ hũ GRAND".

## 7. Hũ trên sảnh

**Mười quỹ, một GRAND mỗi mức cược** — dạng mặc định của cả họ (`Cc30SlotFrame.PoolKey`): `9710_1_GRAND` … `9710_a_GRAND`,
tiền tố `9710_` (`GameConfig9710.ts:17 JP_PREFIX_EVENT`). REC chứng minh: mọi bước đều mang đủ mười khoá trong `trialJpl`,
và mỗi số đúng bằng 10.000 xu của mức cược ấy — là hạt giống (`PitchRhythmGame.Pools`). Kênh đẩy là `jud`, mặc định của họ.

Ô sảnh `kts_9710` đọc **sáu** khoá, mỗi khoá một dòng `LobbyKeyedJackpot` (`Cc30LobbyTiles`):

| Chỗ đọc | Khoá | Nguồn |
|---|---|---|
| bốn tab cược của ô | `9710_6_GRAND` … `9710_9_GRAND` | `go88.capturedLobby.json` :268, :508, :760, :952 · `hitclub` :274, :520, :778, :986 |
| ba nhãn hũ của ô (`jackPotType "Mini"`) | `9710_4_GRAND`, `9710_7_GRAND`, `9710_a_GRAND` | `jackpotConfig.json` :69 |

🔴 Bảng của chính client (`T588/JackpotConfigManager.ts:154-157`) chỉ nêu `9710_a_GRAND` trong khi ô có **ba** nhãn, nên hai nhãn đứng ở "0"
(chủ dự án thấy 29/12). `/api` trả bảng của mình thay bảng ấy: ba khoá, gieo 5 · 50 · 500 triệu, nhãn cuối vẫn là hũ to nhất như cũ.

Mỗi tab hiện số thật của mức cược nó chơi, đúng bằng số game hiện trong nhãn hũ của chính mức ấy (chủ dự án qua lead, 27/12).
Mức cược không có chỗ nào đọc thì không gửi dòng nào. Game đóng thì không có dòng nào cả — `ReadIconPoolsAsync` chỉ đọc game
đang mở, nên không bao giờ có số 0 bịa ra.

## 8. Từ chối

Như cả họ (`Cc30SlotRefusal`, docs/HOP-DONG-SLOT-CC30.md §12): `cd` mang mã, thân rỗng, chưa ghi gì.
`ng` khi phiên còn mở ⇒ `SessionOpen`, client vào bàn lại và resume. `fg` khi không có phiên ⇒ `NoSession`.

## 9. Câu đã chốt

| # | Câu | Trả lời |
|---|---|---|
| 1 | Thân khung lồng hay phẳng? | **Phẳng** — `L:7931`; lớp `{service:{data}}` của REC là của tệp hướng dẫn, `L:7686` bóc ra |
| 2 | Mấy bậc hũ? | **Một** bậc GRAND, **mười** quỹ (một mỗi mức cược). Phiếu ghi "ba bậc" là lead ghi nhầm, sửa 27/12 |
| 3 | Ô sảnh đọc mấy khoá? | **Sáu**: bốn tab cược (6…9) và ba nhãn của ô (4, 7, `a`) — lead chốt 27/12, thêm hai nhãn 29/12 (§7) |
| 4 | `pCL` khi thanh đầy là 0 hay 5? | **5** — client tự xoá thanh ở pre-stop của vòng sau; gửi 0 thì viên thứ năm không bao giờ sáng |
| 5 | Ngưỡng thắng lớn? | `bw:10;50;100` tổng cược — bộ duy nhất khớp cả bốn bước có thưởng của REC |
| 6 | Hệ số `mul` của vòng tính tiền? | Của Maple ở bậc mà vòng đó kết thúc (bậc = số Scatter của chính vòng đó), 1 khi Maple không xuống |
