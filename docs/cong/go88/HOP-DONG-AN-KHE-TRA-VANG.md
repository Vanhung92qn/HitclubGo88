# Hợp đồng dây: Ăn Khế Trả Vàng (`kts_9998`, mã chuẩn 624)

Ngày: 2026-12-27 · Trạng thái: ĐÃ DỰNG (phiếu 40) — luật thuần, migration, khung dây, sảnh, lịch sử cược và mục admin đã xong; công tắc game **đang đóng**, lead mở sau khi deploy.

Bản slot Ktek **biến thể A** (khoá dài, thân lồng dưới mã dịch vụ — như The Witcher 620):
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

Một ô sảnh `kts_9998` "Ăn Khế Trả Vàng", bundle `ktek_slot_9998`, **biến thể A** của dây slot Ktek
([`KHAO-SAT-KTEK.md`](KHAO-SAT-KTEK.md) §3.2: `USE_SHORT_PARAM` không khai ⇒ tên ô dài, thân lồng, boolean JSON thật).
Bản slot Ktek biến thể A, cùng phương ngữ dây với The Witcher 620.

Nguồn (chỉ đọc):

| Viết tắt | Tệp (tính từ `assets/`) |
|---|---|
| A | `subgames/ktek_slot_9998/scripts` — mã của bundle (`T521`, `T523`, `T524`, `T526`, `T527`, `T528`) |
| TDATA | `subgames/ktek_slot_9998/_frompack/TutorialData9998b.json` — **bản ghi khung THẬT của server Ktek**, sha256 `c9348e3…0b56a` |
| GSS | `scripts/T321/gameStateSlot.js` — máy trạng thái mạng slot đời cũ |
| DIR | `scripts/T310/Director.js` — đạo diễn chung slot đời cũ |
| GN | `scripts/T240/game-network.js` — vận chuyển (socket.io v2, XOR, `q52`) |
| JP | `scripts/T322/Jackpot.js` — đọc khoá hũ trong game (tầng họ) |
| HIST | `scripts/T328/BetHistory.js`, `T328/BetDetailHistory.js`, `T328/SlotHistorySummaryImagesv2.js` — lịch sử cược chung |
| LOBBY | `backend/src/Platform.Api/Dialects/SimmsJson/Lobby/{go88,hitclub}.capturedLobby.json` |

Mã, ảnh và prefab của bundle **trùng từng byte ở hai cổng** (`diff -rq` 2026-12-27: 68 mục lệch, **tất cả đều là `.meta`**
— uuid nhập của từng project dịch ngược, không phải nội dung).

Ảnh luật: `Sprites/9998_Info_1.png` … `9998_Info_4.png` (mini pick 12 đồng xu và bốn bậc hũ · bảng trả · vòng miễn phí và
ba cửa chim · 243 cách thắng và "một lượt 25 xu"). Đã có sẵn trong bundle ⇒ **không vẽ lại** (KTEK-CHUNG, lead chốt 2026-12-27).

## 2. Vào bàn

Cửa **cc30** (`Platform.GameHost/Games/Cc30/**`), đúng như The Witcher 620 và Xì Dách 2422: socket.io v2 ở `/socket.io/`,
phong bì XOR, uplink `q52`. `ICc30Game.ServiceId` của game này là `"9998"`; khung xuống lồng dưới
`data["9998"].data` (`Cc30SlotDialect.Long`), `maxConcurrentCommand = 1` (GSS:332).

- `extendData` của khung vào bàn mang **một ô**: `mBet` = `"1;250,2;1000,3;5000,4;25000,5;100000"`
  (`AnKheTraVangFrames.Extend`, `Cc30SlotFrame.Ladder`). Client đọc `mBet` và lấy **ký tự đầu** mỗi khoá làm bậc cược
  (DIR:325-331 → `MoneyDataStore.createDefaultBet`, `T245/MoneyDataStore.js:11-38`) ⇒ bậc cược **liền mạch 1..5**, server ghi
  đè `STEPS` / `BET_IDS` của `Config9998b.js` (vốn là bản dự phòng khi không có máy chủ). Game không mang gì từ phiên trước
  (`TrialCarries.None`) nên **không có `eb`** — client cũng không đọc ô nào khác (DIR:300-345).
- `metaDataUser.currentWalletAmount` là số dư client hiển thị: trên client không có `USE_SHORT_PARAM` nó **chỉ** đến từ khung
  vào bàn (DIR:306), sau đó client tự trừ cộng lấy.
- `jackpot` mang **hai mươi quỹ** của game, mỗi quỹ dưới khoá của chính nó (§7); `groupChannelName` là kênh `jud`
  mọi người chơi cùng mở.
- Phiên đang mở gửi kèm trong khung vào bàn dưới khoá `<userId>` (`AnKheTraVangFrames.Resume`): `matrix` của vòng tính
  tiền, `payLines` của nó, `winAmount`, `betDenom`, `freeSpinOption` hoặc `sfo` / `freeSpinCount` / `freeSpinRemain` /
  `matrixFreeSpin`, `miniGameCount` / `miniGameRemain` / `miniGameMatrix`. **Không có `commandId`** (chưa có lệnh nào của
  phiên mới), nhưng **có `lastEvent`** — xem 🔴 dưới.
- 🔴 **Mỗi khung thay cả phiên**: `T523/DataStore9998b.js:22` gán `playSession = <khung>` — không trộn vào bản cũ. Vì vậy
  mọi khung (bước lẫn nối lại) phải mang **đủ** các ô trên, không chỉ phần đổi.
- 🔴 **Khung vào lại cũng phải có `lastEvent`**, mang MỘT trong ba ô kết quả. Nó đi qua đúng người đọc của một bước
  (`T310/Writer.makeScriptResume` → `DataStore9998b.formatData:19-66`): hàm đọc `t.lastEvent` rồi `miniGameResult` /
  `freeSpinResult` / `normalSpinResult`, và đặt `type` lên ô nào tìm thấy. Không có ô nào thì nó ném lỗi ở
  `undefined.type` và **cảnh game chết khi vào lại** (bắt được ở 625, cùng hình dạng, 27/12). Ô chọn cũng là thứ đưa
  client về đúng chế độ: `miniGameResult` (`symbolMini` = đồng mở sau cùng) khi đảo mini đang mở, `freeSpinResult`
  (không kèm `freeSpin` — đó là thứ client đếm nổ lại, mà vòng cho nó đã xong) khi đang trong vòng miễn phí, còn lại là
  `normalSpinResult` của vòng tính tiền, kèm `freeSpinOption` hoặc `miniGame` khi phiên đang chờ đúng cái đó.

## 3. Lệnh lên

Biến thể A ⇒ tên ô **dài**: `commandId`, `code`, `extendData`, `jackpot`, `groupChannelName`. Tầng họ nhận cả hai lối viết
và quy về tên ngắn (`Cc30SlotWire.ShortRequest`), nên bảng dưới ghi tên ngắn.

| `cmd` | Nghĩa | Thân |
|---|---|---|
| `jg` | vào bàn | `tkn` / `token`, `commandId` |
| `ng` | vòng tính tiền (25 xu) | `bId` / `betId` (bậc cược 1..5), `commandId` |
| `fo` | chọn cửa chim | `opt` / `option` = 1 trắng · 2 vàng · 3 đỏ, `commandId` |
| `fg` | một vòng miễn phí | `commandId` |
| `mg` | mở một đồng xu | `cOp` / `openCell` = 0..11, `commandId` |
| `glt` | xin khung mới nhất (bắt kịp sau mất mạng) | `commandId` |
| `…t` | năm lệnh chơi thử (`ngt`, `fot`, `fgt`, `mgt`, `lgt`) | như trên, không chạm tiền |

`rg` / `rgt` (quay lại) **không dùng** ở bản này — luật không có respin; host từ chối `0036`.

🔴 Ô đồng xu client gửi lên (`cOp`) là **ô người chơi bấm trên màn hình**, còn `miniGameMatrix` trả về **lấp tuần tự từ ô 0**
theo thứ tự mở. Hai thang khác nhau; đừng đem `cOp` ra tra `miniGameMatrix`.

## 4. Khung xuống

Lớp khung của bản: `backend/src/Platform.GameHost/Games/Slots/AnKheTraVang/AnKheTraVangFrames.cs` (`ICc30SlotFrames`,
phương ngữ `Cc30SlotDialect.Long` — tên ô dài, thân lồng trong `data["9998"].data`). Một khung bước gồm **đầu**
(`id`, `userId`, `serviceId`, `commandId`, `version`, `betDenom`, `isFinished`, `isTrialMode`, `stateType`), **thân**
(`matrix`, `payLines`, `winAmount`, `freeSpinOption`, `sfo`, `freeSpinCount`, `freeSpinRemain`, `matrixFreeSpin`,
`miniGameCount`, `miniGameRemain`, `miniGameMatrix`) và `lastEvent` mang kết quả của đúng lệnh vừa chạy
(`normalSpinResult` · `freeSpinOptionResult` · `freeSpinResult` · `miniGameResult`). Khung bắt kịp (`Resume`) là đầu
**không** `commandId`, cộng thân, cộng `lastEvent` của bước mà phiên đang đứng (§2): client dựng lại cả phiên từ chính
các ô ấy (`T526/SlotGameWriter9998b.js:11-33`), nhưng vẫn đọc `lastEvent` trước đã. Ba điều của dây phải giữ đúng từng
ký tự:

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

**Không có tuyến mới.** Bốn tuyến của họ slot cc30 (`Cc30SlotRest`, tiền tố `/cc30/`) đã mở từ The Witcher 620 và phục vụ
mọi bản: `history/getHistoryUserSpins`, `…SpinSummary`, `…SpinDetails`, `jackpothistory/slot`
(`deploy/portal/Caddyfile:254` `@genbKtekRest`, ghim ở `DeployConsistencyTests.PortalCc30`) ⇒ **deploy không phải nạp lại cửa**.

Ba chỗ của game này cắm vào các tuyến đó:

| Cái gì | Viết ở đâu | Client đọc ở |
|---|---|---|
| Hàng lịch sử cược (`HistoryScroll` / `HistorySummary` / `HistoryStep`) | `AnKheTraVangFrames` | HIST, `A/T521/SlotTableHistory9998b.js`, `A/T521/BetCellHistory9998b.js` |
| Tên game trong "lịch sử tất cả game" | `SimmsJsonRest.AllGamesHistory.cs` — `[624] = ("kts_9998", "AKTV:An Khe Tra Vang")` | `T606/GamePlayManager.ts:129` đổi chuỗi đó ra "Ăn Khế Trả Vàng" |
| Dòng ván trong lịch sử sảnh (`ServiceOf` / `Cc30CodeOf` / `Cc30Result`) | `Platform.Infrastructure/Lobby/HistoryRounds.cs` | sảnh đời B |

🔴 Ô hũ trên sảnh: `jackpotConfig.json` của `kts_9998` để **một khoá `AKTV_JP_400_GRAND`** — xem §7.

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

### 7.1 Sảnh đọc khoá nào (lead chốt 2026-12-27)

Sảnh có **hai chỗ** đọc hũ của ô này, và chúng khác nhau:

1. **Bảng hũ (popup)** đọc **cả ba** khoá keyed mà hai bản chụp ghi: `AKTV_JP_4_GRAND` ở tab 1K, `AKTV_JP_20_GRAND` ở tab 5K,
   `AKTV_JP_400_GRAND` ở tab 100K (`T589/LobbyViewController.ts:1147-1193` `getJackpotSlotData`).
2. **Nhãn trên chính ô `kts_9998`** là loại `SingleJackPot` — **một nhãn**, và nó hiển `a[a.length - 1].jackPot`, tức
   **khoá CUỐI CÙNG** trong danh sách (`LobbyViewController.ts:1181-1193`).

Vì nhãn chỉ có một chỗ, `jackpotConfig.json` của `kts_9998` để đúng **một khoá: `AKTV_JP_400_GRAND`** — quỹ Grand của mức cược
đắt nhất, số to nhất và là số client đã hiện ở bản chụp. Khoá `AKTV_JP_1000_*` của bản mặc định **bỏ đi**: `1000` không phải
một trong năm số `1, 4, 20, 100, 400` nên không có quỹ nào mang khoá đó — để lại chỉ làm sảnh đọc ra rỗng.

Đây là **mục duy nhất** của `jackpotConfig.json` không phải bản mặc định của client; lý do ghi ngay tại chỗ trong
`SimmsJsonLobby.cs`. Phía server, hai mươi quỹ vẫn đủ: `LobbyJackpotRows` gửi ba hàng keyed (mức 2, 3, 5 — tức khoá 4, 20, 400)
cho bảng hũ, và khung vào bàn gửi cả hai mươi (§2).

## 8. Từ chối

Bảng mã lỗi của họ slot (`Cc30SlotWire`, SL:319-382 bên client). `Cc30SlotGame` đổi `Cc30SlotRefusal` sang các mã đó;
bản này không thêm mã nào.

| Mã | Khi nào ở game này |
|---|---|
| `0001` | không đủ xu cho 25 xu của một lượt |
| `0007` | `fo` / `fg` / `mg` mà không có phiên đang mở, hoặc phiên đang ở pha khác |
| `0014` | `fo` với cửa không phải 1–3, hoặc khi phiên không ở pha chọn cửa |
| `0029` | công tắc game đóng (bảo trì) — **vào bàn vẫn được**, chỉ `ng` bị từ chối |
| `0036` | `rg` — bản này không có respin |

Phiên đã bị nén (P7b) trả `Cc30SlotRefusal.Compacted`.

## 9. Câu đã chốt

| Câu | Trả lời | Nguồn |
|---|---|---|
| Bậc cược keyed mấy? | **1..5 liền mạch**, server quyết bằng `mb`; `STEPS`/`BET_IDS` keyed 1,3,5,7,9 của client chỉ là bản dự phòng khi không có máy chủ | `Director.js:327-331` lấy **ký tự đầu** của mỗi khoá `mBet`; `MoneyDataStore.js:11-38` |
| Một lượt mấy xu? | **25** | 9998_Info_4.png; `SlotGameWriter9998b.js:40` |
| Mini pick có mấy đồng mỗi bậc hũ? | **3 đồng mỗi bậc, 12 đồng**, mở tới khi đủ 3 đồng một bậc | 9998_Info_1.png; `T527/TableMiniGame9998b.js:75-112` ghi cứng `[3,3,3,3]` và tự lấp phần chưa mở |
| Hệ số nhân rút lúc nào? | **Một lần lúc chọn cửa**, giữ nguyên cả vòng | `freeSpinOptionResult {freeSpin, multiplier}`, mọi `freeSpinResult` lặp lại cùng `multiplier` |
| Mini game có mở được từ vòng miễn phí không? | **Không** — cuộn vòng miễn phí không có BONUS | bản ghi: không lượt miễn phí nào có `R` |
| `extraData` của lịch sử? | **Không cần** — `renderExtendData` / `renderExtendBonusData` của bản là hàm rỗng | `T521/SlotTableHistory9998b.js` |
| Bản client nào mới mở được 624? | Bản build phải **chứa** `8bd0776d0` (Hitclub) / `096ac1d61` (Go88) — phép vá `AK1`. Không được đọc thành "mới hơn bản đang phát hành" (`e8e90d79e` Hitclub, `dfe04d110` Go88): một bản build mới hơn nhưng rẽ nhánh trước phép vá vẫn hỏng. Thiếu `AK1` thì 11/16 ký hiệu không vẽ được và vòng miễn phí treo ở `_moveCoinScatter` mỗi lần nổ lại | `SlotSymbol9998b.convertAssetArrayToObject:94`; `SlotTablePayline9998b.enableCoinAnimations` |
