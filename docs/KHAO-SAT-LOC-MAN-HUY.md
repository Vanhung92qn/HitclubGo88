# Khảo sát — Lộc Mã Như Ý (gid 333, "Lộc Mãn Huy" trong prompt), dịch vụ cc30 `"9756"`

Ngày: 2026-11-20 · Trạng thái: 🟢 HIỆN HÀNH — bước 1 của làn `game/locmanhuy`: chỉ đọc client, trả lời năm câu hỏi (khung, giao thức, luật,
đường tiền, nỗ lực). **Chưa code, chưa migration, chưa đăng ký game.** Chờ chủ dự án quyết làm hay bỏ. Nếu làm, nội dung tệp này chuyển vào
hợp đồng dây + thiết kế của bản (một cặp tệp như mọi game, `QUY-UOC-TAI-LIEU.md` A.2), và tệp này thành 🗄️ LƯU-TRỮ.

Mục lục: 0 Kết luận · 1 Định danh, prompt sai ở đâu · 2 (a) Khung · 3 (b) Giao thức · 4 (c) Luật · 5 (d) Đường tiền · 6 (e) Nỗ lực, đề
xuất · 7 Câu hỏi luật chưa có nguồn · 8 Ghi chú cho lead

Đường dẫn `file:dòng` tính từ `Client/assets/`. Viết tắt:

| Viết tắt | Tệp |
|---|---|
| `LM:` | `cc30-gallop-of-prosperity-9756/_restored_scripts/` |
| SL | `_restored_scripts/_chunks_common/slotlib.ts` (`eno.Game`, thư viện slot của nhà cung cấp; Frankenstein dùng cùng tệp này) |
| CC/ | `cc-common/_restored_scripts/` (khung "SlotModule" r079–r112) |
| TD[n] | `cc30-gallop-of-prosperity-9756/data/tutorial/9756_Data_Tutorial_VND.json`: **khung thật** của server cũ, 1 phiên chơi thử, 16 khung [0]…[15] (tệp `9756_Data_Tutorial.json` cùng phiên đó bằng USD) |
| IMG n | `cc30-gallop-of-prosperity-9756/data_multilang/VI/sprites/9756_Info/Info_n.png` (ảnh luật; chữ trắng trên nền trong suốt, phải ghép lên nền tối mới đọc được) |
| FR | Frankenstein (433): `docs/HOP-DONG-SLOT-CC30-RESPIN.md` §3 |

## 0. Kết luận

- **Không phải "khung khác hẳn" theo nghĩa phải làm lại.** Lộc Mã Như Ý khác Na Tra / Ông Đồ ở tầng client, nhưng **cùng ngăn xếp với
  Frankenstein (433)** — bản đã LIVE từ 20/11: thư viện `slotlib` + khung "SlotModule" của `cc-common`. Dây (lệnh, phong bì, phiên `id`/`v`,
  `cId`, `glt`, lỗi, ví, `jud`, REST) là dây chung của họ cc30. Lúc prompt được viết (11/11), Frankenstein chưa có backend; giờ đã có.
- Luật: **5×3, 20 dòng cố định**, thêm **hai ô Bonus** trên cột 1 và cột 5. **Wild Mã mở rộng phủ cột rồi đi sang trái từng lượt**, có
  hệ số. Có **vòng miễn phí** và **một hũ GRAND mỗi mức** (thanh 8 điểm trong vòng miễn phí). **Không có** vòng chọn ô, rơi tầng, respin,
  mua tính năng hay X2.
- **Điểm mới duy nhất về mô hình:** vị trí và hệ số của Wild Mã **mang sang giữa các lượt trả tiền, theo từng mức cược**. Lõi đã có sẵn chỗ
  cho việc này (`Cc30SlotCarries`, bảng `game.cc30_slot_carry`): Ông Đồ, Bí Ngô, Momotaro đang dùng.
- Đường tiền **giữ nguyên mô hình của họ**: mỗi bước một giao dịch sổ cái, không ký quỹ, dùng chung AK 67 / RK 25, không cần migration nén.
- **Nỗ lực: VỪA**, cỡ một bản Frankenstein (khoảng 3.500 dòng tính cả test và e2e) cộng RTP theo chuỗi Markov của trạng thái mang sang
  (như Ông Đồ). Dự kiến **không sửa lõi** họ cc30. Có **một vá client** (3 material mất effect, cùng họ "JPG + mặt nạ" mà vá #56 đã dựng).
- **Đề xuất: LÀM**, như **bản thứ mười của họ cc30**, không tách họ riêng. Trước khi code cần chủ chốt 9 câu hỏi ở §7.

## 1. Định danh, prompt sai ở đâu

| # | Prompt ghi | Thực tế | Bằng chứng |
|---|---|---|---|
| 1 | Tên "Lộc Mãn Huy" | Tên game là **"Lộc Mã Như Ý"**. `LOCMANHUY` chính là "Loc Ma Nhu Y" viết không dấu | IMG 7 dòng 1 ("LỘC MÃ NHƯ Ý có tổng cộng 20 dòng…"); `cc30-gallop-of-prosperity-9756/data_multilang/VI/LangVI.json` khoá `ACCOUNT_BLOCKED_IFRAME` ("…Lộc Mã Như Ý."); `base/_restored_scripts/r000/Define.ts:441` `LOCMANHUY: 333` |
| 2 | Ánh xạ ở `GameInfo.ts:200–201`, dòng 396 | `base/_restored_scripts/r000/GameInfo.ts:226-227`; `Define.ts:65`, `:441`, `:672-675` | grep |
| 3 | Scene `R9756L` | GameInfo nạp **`g9756-VI`** (cảnh tải, `LoadingScreenModule9756`). Cảnh đó chuyển sang `g9756`, rồi tới `g9756L` / `g9756H` | `GameInfo.ts:226`; `LM:r004/LoadingScreenModule9756.ts:25, 43-49`; `g9756.scene` chứa tên `g9756L`, `g9756H` |
| 4 | `r000` có `Config9756`, `Director9756` | `r000` chỉ chứa 8 lớp đa ngôn ngữ. Cấu hình là `LM:r001/GameConfig9756.ts`, đạo diễn là `LM:r003/NormalGameDirectorModule9756.ts` / `FreeGameDirectorModule9756.ts` (khung module của CC) | danh sách tệp `LM:` (86 tệp, r000–r012) |
| 5 | "Khung khác hẳn họ mitek" | Khác Na Tra / Ông Đồ (0 module `cc-common` dùng chung). Nhưng **trùng ngăn xếp Frankenstein**: 38 trên 55 module CC của bản này Frankenstein cũng dùng; mạng đi qua cùng SL | §2.1 |
| 6 | TutorialData ở `scripts/tutorialData/…` | Bản này để ở `data/tutorial/9756_Data_Tutorial_VND.json` | `ls` bundle |

`HOP-DONG-SLOT-CC30.md` §1 ghi bản này "dùng khung khác (0 tệp script trùng tên với Na Tra): ngoài đợt này". Câu đó đúng với Na Tra, nhưng
dễ hiểu sai. Đã thêm một dòng trỏ về tệp này.

Sảnh đang **bật** icon 333 (`deploy/client/available-games.json:50`, `isEnable: true`), trong khi backend chưa có gì cho 333: 0 lần xuất hiện
`"9756"` hay gid 333 trong `backend/src`. Chưa kiểm người chơi bấm vào thì thấy gì. Ghi lại để lead biết; ngoài phạm vi khảo sát.

## 2. (a) Khung — dùng chung gì, khác gì, mới gì

### 2.1 Client

| Tầng | Na Tra / Ông Đồ | Frankenstein (433) | Lộc Mã Như Ý |
|---|---|---|---|
| Vận chuyển (`game-network.ts`, socket.io v2, `q52`, phong bì XOR) | có | có | **có** (`CC/r091/GameInit.ts:20-21`) |
| Tầng lệnh | `gameStateSlot` (`CC/r011`) | SL (`eno.Game`) | **SL** (`CC/r091/GameInit.ts:26-41, 88`; `CC/r091/SlotBaseModule.ts:27`) |
| Khung game | `CC/r001, r007, r010, r011, r020` | CC r070–r112 ("SlotModule") | **CC r079–r112** — 38 trên 55 module trùng Frankenstein, 0 module trùng Na Tra / Ông Đồ |
| Tệp script riêng của bundle | 57 / 71 | 69 | 86 (`LM:r000`–`r012`), 0 trùng tên với Na Tra |

Module CC chỉ bản này dùng (17): `PaylineLineModule`, `SlotPaylineSchedule`, `SlotSymbolManager`, `LoadingScreenModule`,
`WaitingSceneModule`, `BaseDataModule`, `GameDirector`, `GameInit`, `GameInitHistory`, `BetModule`, `IconPromotion`, `TrialModeButton`,
`WinAmountModule`, `ScriptExecutor`, `PoolFactoryMultiple`, `BetHistoryDetailModule`, `ScrollModeItem`. Toàn là giao diện; lớp mạng SL
không đổi.

### 2.2 Backend — lõi họ cc30 trên `origin/main` (`accc48a8`)

| Thành phần lõi | Dùng? | Ghi chú |
|---|---|---|
| `PlayCommand` (`backend/src/Games.Slots/Cc30/Cc30Slot.cs:7-28`) | **có**: `NormalSpin`, `FreeSpin` | không `FreeSpinOption`, `MiniGame`, `Respin` (§3.1) |
| `CoinBet`, `BetLadder` (`Cc30/CoinBet.cs:13, 32`) | **có** | 10 mức khoá `1…9`, `a`; một mức phụ khoá `"0"`; 20 xu một lượt — **như Frankenstein** (`Frankenstein/FrankensteinGame.cs:100`) |
| `JackpotLadder`, `JackpotPop` (`Cc30/Jackpots.cs:34, 40`) | **có** | một tầng GRAND mỗi mức, như Frankenstein (`FrankensteinGame.cs:106`) |
| `PayLines`, `LineCell`, `LinePay` (`Cc30/PayLines.cs:6-62`) | **có** | 20 dòng cố định. Hàm định giá nhận các ô của tổ hợp ⇒ tính được hệ số theo cột Wild |
| `WaysTable` (`Cc30/Ways.cs`) | **không** | trả theo dòng, không theo cách |
| `Tumble` (`Cc30/Tumble.cs`) | **không** | không rơi tầng |
| `Cc30SlotCarries`, `Cc30SlotStep.Carry` (`Cc30Slot.cs:57-84`), bảng `game.cc30_slot_carry` (`Sql/V283_cc30slot_ongdo.sql:59-67`) | **có — điểm mấu chốt** | Wild Mã theo từng mức cược (§4.3). Kho ghi trong giao dịch của bước (`Cc30SlotSessionStore.cs:403, 497, 575`) và đọc khi vào game (`:643`) |
| `ICc30Slot` (`Cc30Slot.cs:90-122`), `Cc30Slots.All` (`:125-138`) | **có** | thêm một dòng vào `All` |
| `ICc30SlotFrames` (`Platform.GameHost/Games/Slots/Cc30/ICc30SlotFrames.cs:13-48`), `Cc30SlotFrame` (`:51`) | **có** | khung riêng của bản, theo khuôn `FrankensteinFrames` (khung SL). `Head` của Frankenstein là `private` (`FrankensteinFrames.cs:264`) ⇒ bản mới viết phần đầu khung của mình. Không sửa Frankenstein đang chạy |
| Cổng, ghế, chơi thử, REST, đẩy hũ (`Cc30SlotGame`, `Cc30SlotTrial`, `Cc30SlotRest`, `Cc30SlotJackpotPump`), cổng `Cc30Session` | **có, không đổi** | đã phục vụ Frankenstein (SL) |
| Trang admin `Cc30SlotPanel.tsx` / `AutoLose.tsx` / hàm `admin_*_cc30_slot_*` | **có** | thêm một mục `VERSIONS`, một gid trong `CC30_IDS` |

**Tệp hoàn toàn mới (nếu làm):** `Games.Slots/<Bản>/{…Game, …Symbols, …Odds}.cs` (luật thuần, trạng thái mang sang),
`Platform.GameHost/Games/Slots/<Bản>/…Frames.cs`, một migration (V420: 10 hũ GRAND có mầm, công tắc đóng, dòng `game.session_game`,
kiểu lệnh), bộ test (luật, RTP, khung bản ghi, khung, cổng, chơi thử, kho phiên) và e2e (`*-local.mjs`, `*-flow.mjs`).

## 3. (b) Giao thức

### 3.1 Lệnh lên — giống Frankenstein từng lệnh

Bundle không có lời gọi mạng nào của riêng nó: grep `send…`, `trigger…Request`, `executeCommand` trong `LM:` ra 0. Mọi lệnh đi qua SL như
Frankenstein (FR §3.1):

| Lệnh | Thân (sau đổi khoá) | Na Tra có? | Ghi chú |
|---|---|---|---|
| `jg` | `{c, env, tkn, sId:"9756", cId}` | có (thêm `eId`) | không `eId` như Frankenstein |
| `ng` | `{bId:"<k>0", l, tkn, sId, cId}` | có | `bId` = khoá mức + `"0"` (TD `"70"`) |
| `fg` | `{tkn, sId, cId}` | có | mỗi lượt miễn phí |
| `glt` | `{sId, objectId, stateType, tkn, cId}` | có | hết 5 s chưa có kết quả |
| `ngt`, `fgt`, `lgt` | như trên | có | chơi thử sau khi phát xong TD |
| `fo`, `mg`, `rg`, `gg`, `lng` | — | Na Tra có `fo`, `mg` | **không gửi**: scene chỉ có hai chế độ (`NormalGameDirectorModule9756`, `FreeGameDirectorModule9756`) |

### 3.2 Khung xuống

Bộ đọc khung là của SL: tên ngắn `jgr`/`sud`/`spu`/`erp`, kiểm `cId`, kiểm phiên `v`+1, đổi khoá hai chiều qua `pt` — không đổi so với FR
§3.2, §3.5. TD có **34 ô**; 29 ô SL đã biết (`pt`), 5 ô do `GameDataStore9756.mapDataPS` đổi tên (`LM:r001/GameDataStore9756.ts:47-57`):

| Ô | Nghĩa | Đã có ở Frankenstein? | Nguồn |
|---|---|---|---|
| `id v cId s bId isF isT fm nm mx pl wa wat fg fRe fta jp jpAmt wt bwa` (+ `bt rt pro wallet trialJpl isTrialMode isFinishedTutorial`) | như FR §3.5.1–3.5.3 | có | TD |
| `mx0` → `matrix0` | lưới **trước** khi Mã mới mở rộng: đã có Wild cũ và ký hiệu "thả", chưa có cột Mã mới. **Chỉ có khi `sSm` có Mã** (TD[1, 2, 4, 6, 7, 8, 9, 11]) | khoá có trong `pt` (SL:2895), Frankenstein không gửi | `CC/r084/SlotTableData.ts:24-40` |
| `sSm` → `subMatrix` | 2 ô Bonus: [trên cột 1, trên cột 5]. Mã: `A` Scatter, `R1` Trống, `R2` Pháo hoa, `R3` Đồng Mã, `R4` Ngọc Mã, `E` trống | **mới** | `LM:r007/BetHistoryConfig9756.ts:26-33`; `LM:r009/TableModuleConfig9756.ts:22` (cột 6: `A R1 R2`, cột 7: `A R3 R4`) |
| `mWr` → `mulReels` | 5 số, hệ số của Wild Mã ở mỗi cột (0 = không có Mã) | **mới** | TD; `LM:r011/InstantCashModule9756.ts:128-150` |
| `iCa` → `instantCashValues` | Phần Thưởng Nóng: `"<số Mã>;<hệ số,…>;<tiền>"` (TD[2] `"2;4,1;500000.0000"`) | **mới** (Frankenstein có `icAmt`, dạng khác) | `GameDataStore9756.ts:72-80` |
| `hpT` → `newHighpays` | ký hiệu "thả" khi Mã rời bàn: `"<mã>:<chỉ số>,…"` (TD[6] `"4:9,11,13,14"`) | **mới** | `GameDataStore9756.ts:62-70` |
| `jPr` → `jpProgress` | thanh hũ 0…8, **chỉ trong vòng miễn phí** | **mới** | `LM:r011/JackpotProgressModule9756.ts:55-79` |
| `pl` | `"dòng;số ô;tiền;mã;hệ số bảng trả;hệ số Mã"` — **6 trường** (Frankenstein 4). SL chỉ đọc 5 trường đầu (SL:8511-8524) | dạng mới | TD |
| `exD.ed` lúc vào | 🔴 **bắt buộc có `#`**: client đọc `split("#")[1]` không kiểm (`LM:r003/NormalGameDirectorModule9756.ts:153-165`). Đoạn sau `#` = `"nmx"` + danh sách theo mức `<bId>@…:<15 ô>@…:<5 hệ số>@…:<2 ô Bonus>` nối `;`. Có `nmx` ⇒ dựng bàn theo mức; không có ⇒ chạy cảnh chào (`:141-151`) | **mới** (Frankenstein chỉ `bw:`) | §7 Q7: chưa có mẫu |
| phiên dở | `fMx` (bàn miễn phí), `mWr`, `sSm`, `jPr` | `fMx` có | `LM:r003/FreeGameDirectorModule9756.ts:175-186`; `JackpotProgressModule9756.ts:55-59` |
| REST chi tiết | `result.metaDataDetail` có `mWr`, `iCa`, `jPr`, `sSm` | khung lịch sử SL có; ô mới | `LM:r007/BetHistoryGameMode9756.ts:200-217, 317` |

`FAKE_NEXT_MODE = true` (`LM:r001/GameConfig9756.ts:32`): thiếu `nm` thì client tự suy (SL:3750-3757). Khác Frankenstein (thiếu `nm` là hỏng).
TD vẫn gửi `nm`, và `fm "1"` ở **mọi** khung, kể cả khung miễn phí (Frankenstein gửi `"1:2"`) ⇒ chép đúng TD.

### 3.3 Dùng lại được bao nhiêu

- **Vận chuyển, phiên, mã lệnh, `glt`, lỗi, ví, `jud`, bốn đường REST: 100%.** Cổng đang phục vụ Frankenstein bằng đúng SL này.
- **Tập lệnh: 100%** — là tập con của Frankenstein (thiếu `rg`).
- **Thân khung: khoảng 85%** (29/34 ô của TD là ô SL mà họ đã gửi). Phần mới: 5 ô (`sSm mWr iCa hpT jPr`), `mx0`, `pl` 6 trường, đoạn
  `#nmx…` của `ed`, `metaDataDetail` của REST.
- So với Na Tra: dây giống nhau tới tầng phong bì, phiên và lệnh. Mã dựng khung thì lấy khuôn Frankenstein, không lấy Na Tra.

## 4. (c) Luật

### 4.1 Lưới, dòng, bảng trả

- **5 cột × 3 hàng + 2 ô Bonus** (`TABLE_FORMAT [3,3,3,3,3,1,1]`, `LM:r001/GameConfig9756.ts:31`; IMG 7). `mx` có 15 ô theo cột, hàng 0 ở
  trên. Client ghép `mx` + `sSm` thành 17 ô (`NormalGameDirectorModule9756.ts:181-187`).
- **20 dòng cố định**, tính từ cột trái; mỗi dòng trả tổ hợp cao nhất (IMG 6, IMG 7). Thứ tự dòng **khác Frankenstein**: `LM:r006/PaylineConfig9756.ts`
  trùng `LM:r007/BetHistoryConfig9756.ts:34-55`.
- Tổng cược = 20 × mức (IMG 7). TD: `bId "70"` trừ 100.000 ⇒ mỗi dòng 5.000.
- Bảng trả, hệ số × cược một dòng (IMG 5). Mã suy từ TD. Mã `5` suy bằng loại trừ (ký hiệu duy nhất còn lại). `8`/`9`/`J` là A/K/Q, cùng trả
  nên không cần biết thứ tự:

| Mã | Hình | 3 / 4 / 5 |
|---|---|---|
| `K1` / `K2` | Wild Đồng Mã / Ngọc Mã (cả cột) | – / – / 150 |
| `2` | túi vàng | 25 / 50 / 100 |
| `3` | cây tiền | 20 / 40 / 80 |
| `4` | ngọc bội | 15 / 30 / 60 |
| `5` | cuộn thư | 10 / 20 / 40 |
| `6` | nén bạc | 8 / 15 / 30 |
| `7` | cóc | 5 / 10 / 20 |
| `8` `9` `J` | A K Q | 2 / 5 / 10 |

Kiểm bằng TD: tính lại cả **172 dòng** của 16 khung từ `mx`, 20 dòng, bảng trên và `mWr` ⇒ **169 khớp từng số** (mã, số ô, tiền, hai hệ
số). 3 dòng "lệch" đều ở TD[15], **khung nổ hũ**: lưới có 3 J trên dòng 6, 16, 20 nhưng server cũ không trả dòng nào (§4.5). `wa` = Σ dòng
+ `iCa` và `wat` cộng dồn khớp ở cả 16 khung.

### 4.2 Wild Mã, Trống, Pháo hoa (IMG 1, IMG 2)

- Ô Bonus trên cột 5 ra **Đồng Mã** (`R3` ⇒ cột `K1`, hệ số 1) hoặc **Ngọc Mã** (`R4` ⇒ cột `K2`, hệ số bắt đầu ×2). Mã mở rộng phủ cả cột
  5 làm Wild. Mỗi ô Bonus một Mã ⇒ **tối đa một Mã mới mỗi lượt**.
- Mỗi lượt sau, mọi Wild Mã **đi sang trái 1 cột**; Ngọc Mã **+1** hệ số mỗi lần đi. Wild ở cột 1 thì lượt kế **rời bàn** và **thả 1–5 ký
  hiệu trả cao cùng loại** (`2`, `3` hoặc `4`) xuống lưới (`hpT`; TD: 4, 3, 3 ô cho một Mã; 6 ô cho hai Mã cùng rời; một loại cho cả lượt).
- Ô Bonus trên cột 1 ra **Trống** (`R1`) hoặc **Pháo hoa** (`R2`). Cả hai **có hiệu lực ở lượt kế**:
  - **Trống:** mọi Wild đi **2 cột**; Ngọc Mã **+2**. TD[1]→[2]: Ngọc ×2 cột 5 → ×4 cột 3. TD[11]→[12]: Đồng ở cột 2 rời bàn luôn.
  - **Pháo hoa:** Phần Thưởng Nóng **ngay lượt đó** cho mỗi Wild Mã trên bàn, rồi lượt kế mọi Wild **đứng yên**. TD[2]→[3] không đổi cột.
    Client tính đúng như thế: `getWildsMoveOut` (`LM:r001/GameDataStore9756.ts:130-142`) — Pháo ⇒ 0 Mã rời; Wild ở cột 1 ⇒ 1; Trống + Wild ở
    cột 2 ⇒ thêm 1.
- **Phần Thưởng Nóng = tổng cược × hệ số của từng Mã** (TD[2]: Ngọc ×4 + Đồng ×1 ⇒ 5 × 100.000 = 500.000; TD[10]: ×1 + ×1 ⇒ 200.000). Client
  vẽ đồng xu bằng `totalBet` × hệ số cột (`LM:r011/InstantCashModule9756.ts:132, 198`). IMG 2 ghi "x1 mức cược", nhưng "mức cược" ở IMG 7 là
  tổng / 20 ⇒ ảnh và khung thật lệch nhau. Đề xuất theo khung thật (§7 Q4).
- **Hệ số dòng:** dòng đi qua cột có Ngọc Mã nhân hệ số đó (trường 6 của `pl`; IMG 2 dòng cuối). Mọi dòng của TD khớp cả "nhân các hệ số"
  lẫn "lấy hệ số lớn nhất" (0 dòng phân biệt được) ⇒ §7 Q1.

### 4.3 🔴 Trạng thái mang sang giữa các lượt trả tiền, theo mức cược

- Wild Mã của lượt thường **ở lại bàn sang lượt trả tiền kế của cùng mức**. Client giữ lưới, hệ số và ô Bonus theo `bId`
  (`saveMatrixByBet`, `LM:r001/GameDataStore9756.ts:82-96`). Đổi mức thì vẽ bàn của mức đó (`NormalGameDirectorModule9756.ts:177-191`). Lúc
  vào game, server kể lại bàn của mọi mức trong `ed` (`#nmx…`, `:153-165`). Ô Bonus của lượt trước cũng mang sang, vì Trống / Pháo hoa có hiệu
  lực ở lượt kế (`getWildsMoveOut` đọc `subMatrix` của bàn đã lưu).
- Đúng kiểu dải thưởng Ông Đồ / mặt trăng Bí Ngô / thanh quỷ Momotaro ⇒ dùng `Cc30SlotCarries`. Nội dung mang sang của một mức: 15 ô, 5 hệ
  số, 2 ô Bonus.
- IMG 3 dòng cuối: "Vị trí của Wild Mã từ phần chơi thường được giữ nguyên cho đến khi Vòng Quay Miễn Phí kết thúc" ⇒ trong vòng miễn phí, bàn
  thường **đóng băng**. Vòng miễn phí chạy bàn riêng (cảnh mở đầu xoá ký hiệu: `FreeGameDirectorModule9756.ts:215-219`), xong vòng thì xoá bàn
  miễn phí (`:239-244`). TD[0] không có Wild cũ nên chưa chứng minh được ⇒ §7 Q5.

### 4.4 Vòng miễn phí (IMG 3)

- **2 Scatter "Cổng trời"** (`A`, cả hai ô Bonus) ⇒ **8 lượt** (TD[0]: `sSm ["A","A"]`, `fg = fRe = fta = 8`, `nm 2`).
- Lượt đầu luôn có Mã ở ô Bonus cột 5 (TD[1]: `R4`).
- Ngọc Mã rời bàn ⇒ +2 lượt; Đồng Mã rời bàn ⇒ +1; mỗi Scatter ở ô Bonus ⇒ +1. TD: `fg` 2, 2, 2, 1, 1, 1, 2 khớp từng lần.
- Chơi ở tổng cược của lượt kích hoạt (IMG 7).

### 4.5 Hũ (IMG 4)

- **Một hũ GRAND mỗi mức** (`DEFAULT_TRIAL_JACKPOT`, `LM:r001/GameConfig9756.ts:96-108`: 10 khoá `<k>_GRAND`; TD `trialJpl` 10 khoá).
- Trong vòng miễn phí, mỗi lần một Wild Mã rời bàn ⇒ **+1 điểm**. **8 điểm** ⇒ "Mã Đáo Thành Công" = nổ GRAND, vòng miễn phí **kết thúc
  ngay**. Lượt thường không có thanh: `NormalGameWriterModule9756` không có `_playUpdateJackpotProgress`; lịch sử chỉ vẽ thanh ở chế độ
  miễn phí (`LM:r007/BetHistoryGameMode9756.ts:124-130`).
- TD[15]: Ngọc Mã thứ 8 rời ⇒ `jPr 8`, `jp ["9756_7_GRAND;5.0001E7"]`, `jpAmt 50001000` (hũ thử của mức 7), `isF "T"`, `nm 1`, không `fRe`.
  **Không trả dòng nào, không `wa`**; `wat` = trước đó + đúng số hũ. Có `hpT` nhưng `mx` không chứa ký hiệu đã thả, và client không diễn
  cảnh thả khi có hũ (`LM:r003/FreeGameWriterModule9756.ts:34-39`).
- Hũ thử = **500 × tổng cược** mỗi mức (Frankenstein 750×). Mức 7 = 100.000 (TD) ⇒ thang 10 mức: **1.000 · 2.000 · 5.000 · 10.000 · 20.000 ·
  50.000 · 100.000 · 200.000 · 500.000 · 1.000.000** — trùng thang Frankenstein. Config không khai `BETS`, server gửi `mb`.

### 4.6 Có / không

| Tính năng | Có? |
|---|---|
| Cuộn / dòng / cách | 5×3 + 2 ô Bonus, **20 dòng cố định** |
| Quay miễn phí | **có** (8 lượt + thêm lượt) |
| Vòng thưởng chọn ô (`mg`) | không |
| Hũ | **có**, 1 GRAND × 10 mức |
| Rơi tầng / respin / mua tính năng / X2 | không / không / không / không |
| Wild mở rộng, đi bộ, có hệ số, mang sang theo mức | **có** — cơ chế chính |
| Phần thưởng tức thì | **có** (Pháo hoa) |

## 5. (d) Đường tiền

**Cùng mô hình của họ, không cần ký quỹ hay loại tài khoản mới:**

- Lượt trả tiền `ng`: **một giao dịch**. Trừ tổng cược khỏi ví; góp vào hũ GRAND của mức (AK 67); trả dòng + Phần Thưởng Nóng từ nhà cái; ghi
  nội dung mang sang mới của mức (`WriteCarryAsync` cùng giao dịch, `Cc30SlotSessionStore.cs:403`). Khoá `cc30slot:<phiên>:1`.
- Mỗi lượt miễn phí `fg`: **một giao dịch**, khoá `cc30slot:<phiên>:<v>`. Trả dòng + Phần Thưởng Nóng; lượt thứ 8 điểm thì nổ hũ (`JackpotPop`) và
  kết phiên. Không chạm nội dung mang sang của lượt thường (§4.3).
- RK 25 (`Cc30SlotSession`), nén P7b đã có (V281) ⇒ **không migration nén, không AK/RK mới**.
- **Cái mới là rủi ro, không phải cơ chế:** nội dung mang sang **có giá trị tiền**. Một Ngọc Mã ×5 ở cột 2 làm lượt kế của mức đó đáng tiền hơn.
  Vì vậy:
  - RTP phải tính theo **chuỗi Markov** của trạng thái bàn (như dải Ông Đồ: `THIET-KE-SLOT-CC30.md` §16), không mô phỏng từng lượt rời.
  - Người chơi chọn lúc quay theo bàn đang thấy là một phần thiết kế của game, không phải lỗ hổng. Mỗi mức một bàn ⇒ không chuyển giá trị
    giữa các mức.
  - Hai socket cùng người quay cùng mức cùng lúc: kho đã đọc và ghi nội dung mang sang dưới khoá trong giao dịch của lượt (như Ông Đồ). Cần
    một bài đua cho bản này.
- Chơi thử: trong bộ nhớ socket, không ví, không dòng DB (`Cc30SlotTrial`). Client xoá bàn thử khi vào thử (`clearSaveMatrixTrial`) ⇒ chơi
  thử bắt đầu không mang gì.

## 6. (e) Nỗ lực và đề xuất

**Mức: VỪA.** Là **bản thứ mười của họ cc30**, không phải họ riêng:

- Khung client = Frankenstein (đã chạy) ⇒ không cần lõi mới, chỉ cần khung dây riêng.
- Trạng thái mang sang = lõi đã có (Ông Đồ, Bí Ngô, Momotaro).
- Đường tiền = mô hình họ, không loại tài khoản mới.

| Phần | Ước lượng | So sánh |
|---|---|---|
| Luật thuần + odds + nội dung mang sang + test luật + mô phỏng RTP Markov | lớn nhất | Frankenstein ~700 dòng luật + ~640 dòng test; cộng phần Markov kiểu Ông Đồ |
| Khung (`ed` `#nmx`, `mx0`, `sSm`, `mWr`, `iCa`, `hpT`, `jPr`, `pl` 6 trường, phiên dở, REST `metaDataDetail`) + bài khung bản ghi (16 khung TD) | vừa | `FrankensteinFrames.cs` 351 dòng |
| Migration V420 (10 hũ, công tắc đóng, `session_game`, kiểu lệnh), đăng ký, admin (`VERSIONS`, `CC30_IDS`), lịch sử (`LM`, chữ kết quả) | nhỏ | như mỗi bản |
| Cổng + kho phiên + chơi thử (bài) + e2e client thật | vừa | Frankenstein: e2e 927 dòng, cổng 374, kho 217 |
| Vá client | nhỏ | §8 |

Không cần sửa lõi: `Games.Slots/Cc30/*`, kho phiên, cổng, REST chung. Nếu bước thiết kế thấy cần, chỉ thêm dòng.

**Thứ tự đề xuất** (chi tiết ở hợp đồng dây + thiết kế khi được duyệt, mỗi bước có tiêu chí kiểm + đột biến):

1. Luật thuần + RTP Markov → kiểm: tái hiện cả 16 khung TD từng số (lưới, `pl`, `iCa`, `fg`, `jPr`, hũ). Đột biến: đổi thứ tự hiệu lực
   Trống / Pháo ⇒ đỏ.
2. Migration + kho phiên → kiểm: nội dung mang sang ghi cùng giao dịch; bài đua hai socket cùng mức.
3. Khung + cổng + chơi thử → kiểm: khung vàng so TD.
4. Lịch sử / REST / đối soát → kiểm: đối soát sạch.
5. Admin (lệnh, auto thua) → kiểm: e2e admin.
6. e2e client thật + vá effect → kiểm: client thật đi hết luồng.
7. Soát 1 vòng.

## 7. Câu hỏi luật chưa có nguồn — kèm đề xuất

| # | Câu hỏi | Bằng chứng có | Đề xuất |
|---|---|---|---|
| Q1 | Một dòng đi qua **hai Ngọc Mã**: hệ số nhân với nhau, lấy lớn nhất, hay cộng? | TD: mọi dòng có tối đa một Ngọc Mã, nên "nhân" = "lớn nhất". "Cộng" có tính hệ số 1 của Đồng Mã thì TD loại | **Nhân** — đúng chữ "hệ số nhân" (IMG 2), khớp TD. Chủ chốt |
| Q2 | Thang cược | §4.5: suy từ hũ thử 500× + TD mức 7 = 100.000 | 10 mức 1.000…1.000.000, như Frankenstein |
| Q3 | Mầm và phần góp hũ GRAND | hũ thử 500× | Mầm **500 × tổng cược**; góp **1%** như Frankenstein (`FrankensteinGame.cs:106`) |
| Q4 | Phần Thưởng Nóng: × tổng cược (khung thật, mã client) hay × "mức cược" = tổng / 20 (chữ IMG 2)? | TD[2], TD[10]; `InstantCashModule9756.ts:132` | **× tổng cược** (nguồn sự thật là khung thật) |
| Q5 | Vòng miễn phí bắt đầu không có Wild, bàn thường đóng băng rồi trở lại y nguyên sau vòng? | IMG 3 dòng cuối; cảnh mở đầu xoá ký hiệu; TD không có Wild cũ | **Có** |
| Q6 | Ô Bonus cột 5 ra Mã mới khi cột 5 đang có Wild (Pháo hoa làm Wild đứng yên ở cột 5)? | không có | Không cho ra Mã khi cột 5 đang có Wild. Ô Bonus ra `E` hoặc Scatter |
| Q7 | Dạng chính xác của đoạn `#nmx…` trong `ed` | chỉ có bộ đọc (`NormalGameDirectorModule9756.ts:153-165`) | `bw:<a>;<b>;<c>#nmx<bId>@m:<15 ô>@w:<5 hệ số>@s:<2 ô>;…` — chỉ gửi mức có Wild. Kiểm bằng client thật |
| Q8 | Trọng số cuộn, xác suất Scatter / Trống / Pháo / Đồng / Ngọc, phân bố số ký hiệu "thả", mục tiêu RTP | client không có | Đặt ở bước 1; RTP quanh **93,5%** như các bản trước (Ông Đồ 93,50%, Frankenstein ~93,5%). Chủ chốt mục tiêu |
| Q9 | Lệnh admin và auto thua | Họ: auto thua = rút tới khi "không có gì". Ở đây Wild mang sang (vd. cột 1–3 là Wild) có thể làm "không thắng gì" **không tồn tại** | Lệnh: Vòng miễn phí · Mã Đáo Thành Công (vòng miễn phí tới 8 điểm) · Không trúng gì. Auto thua: hai ô Bonus `E`, rồi rút tới khi tiền ít nhất trong N lần; Wild vẫn đi. Chủ chốt |

Đã chốt theo nguồn, không cần hỏi:

- Hũ nổ ở lượt nào thì lượt đó **không trả dòng** (TD[15]).
- `fm "1"` ở mọi khung (TD).
- Đồng Mã luôn ×1 (TD `mWr`).
- Ngọc Mã +2 khi Trống (TD[2], TD[12]).

Tên trong mã: tên riêng của game là **Lộc Mã Như Ý**. Đề xuất `LocMaNhuY` (giữ như mọi tên game, `CLAUDE.md` §2); mã lịch sử **`LM`** (còn trống:
0 lần xuất hiện `"LM"` trong `backend/src`). Nếu chủ muốn giữ tên của hằng client, dùng `LocManHuy`.

## 8. Ghi chú cho lead

- **Vá client (một vá, nhỏ):**
  - 3 material trỏ effect **`e08e100c-ff9b-4120-8682-383fbf687313`**, không có trong dự án:
    - `data/spines/9756_Popup_BigWin(JPEG_Atlas)/9756_Popup_BigWin.mtl` (`USE_JPG_TEXTURE`);
    - `data/spines/JPG_Atlas/JPG_Atlas.mtl` (không define);
    - `data_multilang/EN/spines/9756_JackpotWin(JPEG_Atlas)/9756_JackpotWin.mtl` (`USE_JPG_TEXTURE`).
  - Cùng họ "JPG + mặt nạ" với `9765_JPG_Mask.effect` của vá #56 ⇒ dựng effect cùng logic ở đúng uuid gốc. `VA-CLIENT.md` (dòng ~706) đã
    liệt kê.
  - Cần kiểm thêm trên client thật: `DEFAULT_LANGUAGE = "EN"` (`LM:r001/GameConfig9756.ts:29`), trong khi Frankenstein theo mặc định CC là
    `"VI"`. Hàm chọn ngôn ngữ lấy `globalThis.languageCode`, rồi khoá `l` trong bộ nhớ, rồi mặc định này
    (`_restored_scripts/_chunks_common/cc-wrap-func.ts:873-879`). Nếu client hiện tiếng Anh thì đổi thành `"VI"` trong cùng vá.
- **Số cấp:**
  - V420–V429 còn trống trên main.
  - Dấu EF `20261112130000` của làn nay **thấp hơn** dấu cao nhất trên main (`20261120170000_Cc30SlotMomotaro`) ⇒ nếu làm, cần dấu sau
    `20261120170000`. Lead cấp.
  - Không cần AK 76 / RK 35.
- Sảnh đang bật icon 333 trong khi backend chưa có bản này (§1).
- Không chạm lõi, không chạm ba làn respin / ways / cascade (đã xong cả).
