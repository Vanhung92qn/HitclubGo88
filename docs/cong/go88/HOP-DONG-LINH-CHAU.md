# Hợp đồng dây: Linh Châu Ất Tỵ (`kts_9848`, mã chuẩn 623)

Ngày: 2026-12-28 · Trạng thái: **CHỐT** — mọi mục dưới đây lấy từ mã client và bản ghi thật, và tám khung miễn phí của bản ghi
đã được dựng lại **từng khoá, từng ô** bằng `LinhChauFramesTests` (gói 3). Đọc cùng [`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md) (dây chung
của họ Ktek) và [`THEM-SLOT-KTEK.md`](THEM-SLOT-KTEK.md). Bản cùng biến thể dây đã làm trọn:
[`HOP-DONG-NGO-KHONG.md`](HOP-DONG-NGO-KHONG.md). Luật và tỉ lệ trả: [`THIET-KE-SLOT-LINH-CHAU.md`](THIET-KE-SLOT-LINH-CHAU.md).

Mục lục: 1 Phạm vi và nguồn · 2 Vào bàn · 3 Lệnh lên · 4 Khung xuống · 5 Bản ghi thật của server cũ · 6 REST và lịch sử ·
7 Hũ trên sảnh · 8 Từ chối · 9 Câu đã chốt

## 1. Phạm vi và nguồn

| | |
|---|---|
| Ô sảnh | `kts_9848`, cảnh `g9848`, biểu tượng `linhchauatty`, tên "Linh Châu Ất Tỵ" (sảnh đã bắt được của hai cổng) |
| Bundle | `assets/subgames/ktek_slot_9848` (14.318 dòng script) |
| Dịch vụ (`sId`) | `"9848"` (`T565/Config9848.js:120` `GAME_ID`) |
| Mã chuẩn | **623** (phiếu 39) |
| Biến thể dây | **B** — `USE_SHORT_PARAM: true` (`Config9848.js:202`) ⇒ tên ô ngắn, thân bước **phẳng** (`Cc30SlotDialect.Short`) |
| Bản ghi thật | `_frompack/TutorialDataVND_9848.json` — một phiên **9 bước** ở mức cược `"40"` (tổng cược 10.000), gọi tắt **TDATA** |
| Ảnh luật | `_autoatlas/trang_1504e4175/9848_Info_1.png` … `_7.png` (7 ảnh, nằm sẵn trong bundle) |
| Tiền tố hũ | `9848_` (`Config9848.js:121` `JP_PREFIX_EVENT`), một bậc `GRAND` (`:122` `JP_NAMES`) |

TDATA có lồng một tầng `{"9848": {"data": …}}` — vỏ của tệp hướng dẫn, không phải của dây (như 9831).

🔴 **Khung resume của bản này KHÔNG mang `lastEvent`** (khác biến thể A — 9999, 9998). `formatData` của nó
(`T565/DataStore9848.js:16-58`) đọc thẳng `matrix`, `normalGameMatrix`, `freeGameMatrix`, `payLines`, `nextMultiplierList`, không
hề chạm `lastEvent`; và `makeScriptResume` (`T565/NormalGameWriter9848.js:9-28`) đọc phiên từ kho mà lời gọi đó vừa nạp.

🔴 **Khung `v1` của TDATA là khung DỰNG SẴN của hướng dẫn, không phải khung của server**: `mx` là 15 ô `"2"` giống hệt nhau
(sẽ trúng cả 20 đường) nhưng không có `wa`, không có `pl`, và ví chỉ trừ đúng tiền cược. Chỉ lấy ở nó các số
`fg: 8` · `fRe: 8` · `fta: 8` · `tFl: 1` · `mul: [1]` · `bId: "40"`.

## 2. Vào bàn

Như mọi bản cc30 ([`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md) §2): socket.io v2 ở gốc trang, `q52`, XOR. `exD` của khung vào bàn
phải có:

| Ô | Giá trị | Vì sao |
|---|---|---|
| `mb` | mười tổng cược `1;1000,2;2000,3;5000,4;10000,5;20000,6;50000,7;100000,8;200000,9;500000,a;1000000` | `scripts/T310/Director.js:326-333` khoá mỗi mục bằng **ký tự đầu** của phần trước `;`, lấy số nguyên sau `;`. Giá cược một đường là `9848_Info_7.png`: 50 · 100 · 250 · 500 · 1.000 · 2.500 · 5.000 · 10.000 · 25.000 · 50.000, nhân 20 đường |
| `ed` | `"bw:20;50;80#lt:<bậc châu 1-3>"` | `Director.js:309-321` tách `eData` theo `#`, lấy đoạn có `bw`, `split(":")[1]`, tách `;` ⇒ `bigWinConfig`. `T565/Director9848.js:18-39` lấy đoạn có `lt`, `split(":")[1]` ⇒ bậc châu |

🔴 **Thiếu `bw` là client NÉM LỖI ở lần thắng đầu**: `T566/WinEffect9848.js:103-113` đọc `this.bigWinConfig[0]` sau khi gán
`bigWinConfig = content.bigWinConfig` **không chắn** — `undefined[0]`. Mặc định `[20, 50, 80]` chỉ có trong `testAnim`
(`:62-73`), không phải đường chạy thật.

🔴 **Bậc châu báo ở `lt` là bậc của MỨC CƯỢC ĐẦU TIÊN trong `mb`**, tức mức 1: `scripts/T245/MoneyDataStore.js:11-38`
`createDefaultBet` lấy `Object.values(mb)[0]` làm `currentBetData`, và `Config9848.js:152` `DEFAULT_BET: 100` chỉ dùng khi
server **không** gửi `mb`. Client không hỏi lại `lt` khi người chơi đổi mức cược (`Director.js:334-340` `BET_CHANGE` chỉ bắn
`CHANGE_JACKPOT`), nên viên châu vẽ trên bàn có thể lệch với bậc thật của mức đang chọn — **sai sót chỉ ở hình**, mọi quyết
định vòng miễn phí đọc bậc từ `game.cc30_slot_carry` của **đúng mức cược lượt đó** trong giao dịch của lượt.

`Director9848.js:28-34` chỉ chạy hoạt ảnh lên bậc khi `lt` khác `1` **và** khung vào bàn không mang `dataResume`.

## 3. Lệnh lên

Của họ, không có lệnh riêng: **`ng`** quay tính tiền (`NormalSpin`) và **`fg`** quay miễn phí (`FreeSpin`). Không có trò nhỏ
chọn tay, không có tuỳ chọn vòng miễn phí, không có quay lại ⇒ không `mg`, không `fo`, không `rg`.

## 4. Khung xuống

### 4.1 Đầu khung (mọi bước)

`id` · `sId` `"9848"` · `cId` · `v` (1, 2, 3… trong phiên) · `bId` · `isF` (`"T"` ở bước cuối, `"F"` trước đó) · `isT`.
Ô nào không có giá trị thì **không gửi**, đúng như TDATA.

### 4.2 Thân một bước

| Ô | Dài | Là gì |
|---|---|---|
| `s` / `ss` | `state` | **1** = lượt tính tiền · **2** = lượt miễn phí |
| `mx` | `matrix` | 15 ô của bàn vừa quay, **tên ký hiệu**: `"2"`…`"9"`, `"K"`, `"JP"`. Theo **cuộn trước, hàng sau**: ô `(cuộn, hàng)` ở chỉ số `cuộn * 3 + hàng`, hàng 0 trên cùng |
| `nMx` | `normalGameMatrix` | bàn của lượt tính tiền; chỉ khung resume cần |
| `fMx` | `freeGameMatrix` | bàn của lượt miễn phí cuối; chỉ khung resume cần |
| `pl` | `payLines` | các đường trúng (§4.4); **không gửi** khi không trúng đường nào |
| `mul` | `multiplier` | danh sách hệ số của viên châu (§4.5); `[1]` nghĩa là không có hệ số |
| `tFl` | `triggerFreeLevel` | bậc châu **sau** bước này, 1–3 (§4.5) |
| `mTf` | `missTriggerFreeGame` | `1` khi lượt tính tiền chạy hoạt ảnh hụt kích hoạt; cảnh trí |
| `nWw` / `nWm` | `nearWinWin` / `nearWinMiss` | `1` khi lượt miễn phí chạy hoạt ảnh châu chạy qua hệ số lớn; cảnh trí |
| `neMl` | `nextMultiplierList` | `1` khi lượt miễn phí **tiếp theo** chơi cuộn nâng cấp (§4.5) |
| `eMl` | `currentMultiplierList` | `1` khi lượt vừa quay **đã** chơi cuộn nâng cấp (§4.5) |
| `fg` | `freeGame` | số lượt miễn phí vừa được thưởng — **8**, và chỉ ở bước mở vòng |
| `fRe` | `freeGameRemain` | còn lại; **không gửi** khi bằng 0 (TDATA bỏ nó ở bước cuối) |
| `fta` | `freeGameTotal` | tổng của vòng — luôn 8 |
| `wa` | `winAmount` | **cộng dồn** tiền đường của cả phiên, **không** kể hũ |
| `wat` | `winAmountPS` | **cộng dồn** tất cả, kể cả hũ |
| `wt` / `bwa` | `winType` / `bigWinAmount` | thắng lớn (§4.6) |
| `jp` / `jpAmt` | `jackpot` | nổ hũ (§4.7) |
| `trialJpl` | — | mười quỹ chơi thử, một dòng mỗi mức (chỉ ở chế độ chơi thử) |

🔴 **`wa` và `wat` là cộng dồn, không phải tiền của bước.** TDATA: `wa` đứng yên 312.500 qua bốn bước không trúng
(`v4`…`v7`) rồi lên 2.022.500 ở `v8`. Tiền của riêng một bước nằm ở `bwa` và chỉ khi nó đủ lớn (§4.6).

🔴 **`posK`, `posK_JP` và hoạt ảnh gần nổ hũ là client TỰ TÍNH** từ `mx` (`T565/DataStore9848.js:33-35` `collectPosSymbol`,
`:109-116` `checkNearWinJackpot`) — khung không gửi.

🔴 **`tFl` phải có ở MỌI bước, và luôn ≥ 1.** `T565/DataStore9848.js:53-55` là `if (!u) { freeGameTrigger = u; }` — nó chỉ
**ghi đè** bậc châu khi `tFl` rỗng, nên khung thiếu `tFl` làm bậc châu của client thành `undefined`.

### 4.3 Phiên resume

`T565/NormalGameWriter9848.js:9-28` đọc: `nMx`, `fMx`, `tFl`, `fRe`, `fg`, `mul`, `wat`, `bId`, `neMl`. Bàn nó vẽ là
`fMx || nMx`, và "lượt miễn phí đầu tiên chưa quay" là `!fMx`. `bId` phải có: nó tra lại mức cược bằng **ký tự đầu**
(`:26` `steps[String(bId)[0]]`).

### 4.4 `pl` — một đường trúng

`"<số đường>;<số ô>;<tiền>.0000;<tên ký hiệu>;<tổng hệ số>"` (`T565/DataStore9848.js:132-141` `convertPayLine2` →
`:118-131` `convertPayLine`).

- **số đường** 1-based theo thứ tự `PAY_LINE_MATRIX` (`Config9848.js:179-200`);
- **tiền** = giá cược một đường × xu của bảng trả × **tổng** hệ số. TDATA `v2`: `"2;3;17500.0000;6;7"` = 500 × 5 × 7;
- **tổng hệ số** là tổng của `mul`, không phải tích: `v3` có `mul [5,5,10]` và trường thứ năm là `20`; `v8` có `[2,10,5,2]` và `19`;
- client tự sắp xếp lại theo tiền giảm dần rồi số đường (`:142-148` `sortPayline`), nên thứ tự gửi lên không mang nghĩa; ta gửi theo số đường tăng dần.

### 4.5 Viên châu: `mul`, `tFl`, `neMl`, `eMl`

- `mul` lượt tính tiền: `[1]` (không có) hoặc `[m]` với m ∈ {2, 5, 10}. Client coi "có hệ số" là `mul.length > 0 && mul[0] > 1`.
- `mul` lượt miễn phí: 2 hoặc 3 hệ số, hoặc **4** khi cuộn đã nâng cấp. Chúng **cộng** lại (`9848_Info_2.png`: x5 + x10 + x2 = x17).
- `tFl`: bậc châu **sau** bước. Lượt tính tiền nổ vòng ⇒ gửi `1` (châu về bậc 1, `T565/NormalGameDirector9848.js:219`
  `resetLevel(1)`). Trong vòng miễn phí TDATA gửi `3` ở cả tám bước — client không đọc bậc ở đó, nhưng ta gửi **3** cho giống bản ghi.
- `neMl` / `eMl`: `T565/DataStore9848.js:43-48` dựng ba cờ —
  `isExpandMultiplier = (neMl == 1 && không có pl)` (mở cuộn) ·
  `isCloseMultiplier = (eMl == 1 && có pl)` (đóng cuộn) ·
  `isExpandedMultiplier = isExpandMultiplier && eMl` (mở khi **đang** mở ⇒ chạy hoạt ảnh thứ hai,
  `T565/SlotGameDirector9848.js:926-940` `playExandRoll2`). Vậy: gửi `eMl: 1` ở **mọi** lượt miễn phí đã chơi cuộn nâng cấp,
  và `neMl: 1` ở **mọi** lượt để lại cuộn nâng cấp cho lượt sau. TDATA `v7` chỉ có `neMl`, `v8` chỉ có `eMl` — đúng với
  "lượt 7 ăn nâng cấp, lượt 8 tiêu nó rồi đóng".
- Hoạt ảnh mở cuộn chỉ chạy khi **có Wild trên bàn**: `T565/FreeGameWriter9848.js:76-82` là
  `if (payLines.length > 0) … else if (isExpandMultiplier && posK.length > 0) addScriptExpandRollReel`.

### 4.6 `wt` / `bwa` — thắng lớn

`bwa` là tiền của **riêng bước đó**; `wt` là tên cỡ. Client **không đọc `wt`** — `T566/WinEffect9848.js:103-115` tự xếp cỡ
bằng `bwa / tổng cược` so với `bigWinConfig` của `ed` (`20 / 50 / 80`). TDATA: `v3` 260.000 / 10.000 = 26 ⇒ `"BIG"`;
`v8` 1.710.000 / 10.000 = 171 ⇒ `"SUPER MEGA"`. Ta gửi `BIG` ≥ 20×, `MEGA` ≥ 50×, `SUPER MEGA` ≥ 80×, kèm `bwa`.

### 4.7 `jp` / `jpAmt` — nổ hũ

`jp` là **mảng** chuỗi `"<khoá>;<số>.0"`, `jpAmt` là số nguyên của quỹ. TDATA `v6`: `["9848_4_GRAND;5000100.0"]` và
`jpAmt: 5000100`; `wat` cộng thêm đúng số đó còn `wa` đứng yên.

🔴 **Khoá phải đúng dạng `9848_<1 ký tự>_GRAND`**: `T565/SlotGameWriter9848.js:293-295` cắt tên bậc bằng `y[0].slice(7, 12)`
— **vị trí cố định**, không tìm dấu `_`. (`T565/DataStore9848.js:82-85` `getShortType` thì lại cắt theo `lastIndexOf("_")`;
chỉ cần một trong hai sai là hỏng, nên giữ đúng dạng.)

Nổ hũ **không** kết thúc vòng miễn phí: TDATA nổ ở lượt miễn phí thứ 5 rồi chơi nốt ba lượt.

## 5. Bản ghi thật của server cũ

Chín bước, mức cược `"40"` (xu 500, tổng cược 10.000), ví 100.000.000 → 99.990.000:

| `v` | `s` | `mul` | `fRe` | Trúng | `wa` / `wat` | Khác |
|---|---|---|---|---|---|---|
| 1 | 1 | `[1]` | 8 | — | — / — | `fg: 8`, `fta: 8`, `tFl: 1` · khung dựng sẵn |
| 2 | 2 | `[2,5]` | 7 | 3 đường bao lì xì ×3 | 52.500 / 52.500 | |
| 3 | 2 | `[5,5,10]` | 6 | 2×quýt ×4, 2×quýt ×5 | 312.500 / 312.500 | `wt: "BIG"`, `bwa: 260000`, `nWw: 1` |
| 4 | 2 | `[2,2,5]` | 5 | — | 312.500 / 312.500 | |
| 5 | 2 | `[5,5]` | 4 | — | 312.500 / 312.500 | `nWm: 1` |
| 6 | 2 | `[5,2,2]` | 3 | — | 312.500 / **5.312.600** | `jp`, `jpAmt: 5000100` — ba cây phát tài |
| 7 | 2 | `[5,10]` | 2 | — | 312.500 / 5.312.600 | `neMl: 1` — ba Wild, không trúng ⇒ nâng cuộn |
| 8 | 2 | `[2,10,5,2]` | 1 | 9 đường thỏi vàng ×3 | 2.022.500 / 7.022.600 | `eMl: 1`, `wt: "SUPER MEGA"`, `bwa: 1710000` |
| 9 | 2 | `[2,5,2]` | — | 2 đường nút thắt ×4 | 2.112.500 / 7.112.600 | `isF: "T"`, `fRe` vắng |

Cả chín khung được dựng lại trong `LinhChauRulesTests.The_recorded_free_spins_pay_what_their_frames_said` (gói 1) và sẽ được
dựng lại **từng ô** trong bài khung vàng (gói 3).

## 6. REST và lịch sử

- `history/update-settings`: `Cc30Rest.HistorySettingsPath` của họ đã trả lời, không thêm gì.
- Danh sách cược: `SimmsJsonRest.AllGamesHistory.cs` + `HistoryRounds.cs` (tên "Linh Châu Ất Tỵ").
- Chi tiết một phiên, client đọc:
  - `T568/SlotHistorySummary9848.js` — `sessionId`, `totalWinAmount`, `totalNormalWinAmount`, `totalFreeWinAmount`, `totalJpWinAmount`, `totalBonusWinAmount`, `freeGameTotal`;
  - `T568/SlotTableHistory9848.js` — `mode` (`"normal"` / `"free"`), `matrixResult`, `matrixFormat`, `paylines`, `latestWinJackpotInfo`, và với `mode == "normal"` còn `result.metaDataDetail.mul`;
  - `T568/BetDetailHistory9848.js` — 🔴 `latestWinJackpotInfo` là **MẢNG** (`e[0].jackpotAmount`); với `mode == "free"` đọc `result.metaDataDetail.{mul, neMl, eMl}` và hiện `winAmount + jackpotAmount`; `scroll` là các mục `"<chỉ số>:<mode>:…"`.

## 7. Hũ trên sảnh

`Platform.Api/Dialects/SimmsJson/Lobby/jackpotConfig.json:65` **đã có sẵn**:
`"kts_9848": {"jackpotKeys": ["9848_8_GRAND","9848_9_GRAND","9848_a_GRAND"], "indexKey": "0"}` ⇒ không sửa tệp đó.
Sảnh đã bắt được của hai cổng có **bốn** dòng hũ (`9848_7_GRAND` nữa), nên `Cc30LobbyTiles.All` khai mức **7, 8, 9, 10**.

## 8. Từ chối

Của họ, không riêng: lệnh không phải `ng`/`fg`, mức cược không có trong thang, `fg` khi phiên không chờ nó ⇒ `Advance` trả
`null` và cổng từ chối. Phanh hỏng thì **đóng** (CLAUDE.md rule 16).

## 9. Câu đã chốt

1. **Một bậc hũ, mười quỹ** — `JP_NAMES: ["GRAND"]`, `trialJpl` mười dòng.
2. **Viên châu ba bậc**, đi theo mức cược, báo ở `lt` của mức 1 lúc vào bàn.
3. **Hệ số CỘNG**, không nhân; trường thứ năm của `pl` là tổng.
4. **Vòng miễn phí rút ở đầu lượt**, độc lập với bàn; Wild chỉ leo châu cho vòng SAU.
5. **Ba cây phát tài** trong lượt miễn phí ⇒ nổ hũ; cây chỉ ở cuộn 2–4 và chỉ trong lượt miễn phí.
6. **Nổ hũ không kết thúc vòng.**
7. **`wa`/`wat` cộng dồn**; tiền một bước nằm ở `bwa`.
8. `v1` của TDATA là khung dựng sẵn — không lấy `mx` của nó làm luật.
