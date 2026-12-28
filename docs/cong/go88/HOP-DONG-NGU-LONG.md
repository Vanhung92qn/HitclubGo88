# Hợp đồng dây: Ngũ Long — "5 Dragon" (`kts_9987`, mã chuẩn 627)

Ngày: 2026-12-27 · Trạng thái: **ĐỦ** — mọi mục đã chốt từ nguồn (gói 1 và gói 2, chat 42 đợt 4). Luật và tỉ lệ trả: [`THIET-KE-SLOT-NGU-LONG.md`](THIET-KE-SLOT-NGU-LONG.md).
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

Cửa **cc30** (`Platform.GameHost/Games/Cc30/**`), đúng như The Witcher 620 và cả nhóm Ktek: socket.io v2 ở `/socket.io/`,
phong bì XOR, uplink `q52`. `ICc30Game.ServiceId` của game này là `"9987"`.

- `extendData` của khung vào bàn mang **hai ô**: `mBet` = `"1;250,2;2500,3;10000,4;50000,5;250000"` và
  `eBet` = `"1;1,2;2,3;4,4;6,5;10"` (cả hai qua `Cc30SlotFrame.Ladder`). `mBet` đúng năm giá trị `Config9987.js STEPS`
  (250, 2.500, 10.000, 50.000, 250.000); client đọc nó và lấy **ký tự đầu** mỗi khoá làm bậc cược
  (`Director.js:326-332` → `T245/MoneyDataStore.js:11-36`), nên khoá `1`…`5` của server và khoá `10`…`50` của `STEPS`
  ra cùng năm bậc.
- 🔴 **`eBet` là bắt buộc** (khác The Witcher 620: game đó không có cược thêm). `N/T503/Director9987.js:63-81` dựng
  `gSlotDataStore.extraBetList` từ nó (cũng lấy **ký tự đầu** mỗi khoá), và **mọi lần bấm quay**
  `N/T505/MainGameWriter9987.js:508-513` đọc `extraBetList[currentExtraBetData]` để trừ nháp nhãn ví. Thiếu `eBet` ⇒
  `extraBetList` là `undefined` ⇒ client ném `TypeError` **trước khi** lệnh `ng` rời trang (đã gặp ở lượt e2e
  2026-12-27), và nhánh `if (i && i.eBet)` cũng là chỗ duy nhất phát `UPDATE_BET` / `UPDATE_EXTRA_BET` lúc vào bàn. Giá
  trị mỗi khoá là **bội số** của bậc thêm — `ExtraCoins / TOTAL_BET_CREDIT` — đúng `Config9987.js EXTRA_BET_STEPS`.
- **Bậc thêm người chơi đang chọn** không đi trên dây: client giữ nó trong kho của chính nó dưới `EXTRA_BET_KEY` =
  `"extraBetWithGame"` rồi gửi làm **ký tự thứ hai** của `betId`. Năm bậc thêm (1, 2, 4, 6, 10) nhân
  `TOTAL_BET_CREDIT` 50 ⇒ 50, 100, 200, 300, 500 xu (`NguLongGame.Ladder`) ⇒ 25 cặp `betId`, tổng cược từ 250 tới
  2.500.000.
- Game **không mang gì** từ phiên trước (`TrialCarries.None`) nên `extendData` không có ô nào ngoài hai thang trên.
- Phiên đang mở gửi kèm dưới khoá `<userId>` (`NguLongFrames.Resume`): lưới vòng tính tiền và cách thắng của nó,
  `freeGameTotal` / `freeGameRemain`, lưới miễn phí cuối và `freeGameWinAmount`, rồi `extend` (`fsor`, `fgoi`, `subSym`,
  `nnwm`, `fSubSym`). Không có `commandId` — chưa có lệnh nào của phiên mới.
  - 🔴 Và `lastEvent` với **đúng một** ô kết quả: `freeGameResult` của vòng miễn phí vừa chơi, chưa chơi vòng nào thì `normalGameResult`.
    Client gọi `formatData` trước khi đọc các ô trên (`T310/Writer.js:10-15` → `T503/DataStore9987.js:71-120`); thiếu là ném lỗi và ván
    không đi tiếp được. Không gửi `freeSpinOptionResult`: lượt chọn còn nợ nằm ở `extend.fsor`. Thiếu từ lúc mở game tới 28/12.
- Hũ trong khung vào bàn: ô `jackpot` mang **mười** quỹ (§7); kênh đẩy là `presence-9987-jackpot`
  (`Cc30SlotWire.JackpotChannel`). Mọi người chơi mở cùng một kênh nên `jud` đẩy cả mười khoá, client tự lấy khoá của
  bậc thêm nó đang đặt (`T504/Jackpot9987.js:36-58`).

## 3. Lệnh lên

| `cmd` | Nghĩa | Thân |
|---|---|---|
| `jg` | vào bàn | `commandId` |
| `ng` | vòng tính tiền | `betId` (hai ký tự: bậc cược + bậc thêm), `commandId` |
| `fo` | chọn rồng | `option` 1–7, `commandId` |
| `fg` | một vòng miễn phí | `commandId` |
| `glt` | xin khung mới nhất (bắt kịp sau mất mạng) | `commandId` |
| `ngt`, `fot`, `fgt`, `lgt` | bốn lệnh chơi thử | như trên, không chạm tiền |

Game này **không có** `mg` (bàn phụ) lẫn `rg` (quay lại) — `Cc30SlotRefusal.OutOfTurn` là câu trả lời nếu chúng tới.

Biến thể A ⇒ tên ô **dài**: `commandId`, `code`, `extendData`, `jackpot`, `groupChannelName`, và khung xuống **lồng**
`data["9987"].data` (`Cc30SlotDialect.Long`). Client biến thể A cũng không đổi tên ô trong **thân lệnh** (GSS:947-949)
nên nó gửi `betId` và `option`; server đọc cả tên ngắn lẫn tên dài (`Cc30SlotWire.BetIdLongKey`, `OptionLongKey`).
`maxConcurrentCommand = 1` (GSS:332).

## 4. Khung xuống

Một bước = một khung `state-updated`. Ô của khung (`NguLongFrames.Step`):

| Ô | Khi nào | Nội dung |
|---|---|---|
| `id`, `userId`, `serviceId`, `stateType` | luôn | `id` là `public_id` của phiên; `serviceId` = `stateType` = `"9987"` |
| `commandId`, `version`, `betId`, `isFinished`, `isTrialMode` | luôn | `isTrialMode` **false** trên mọi khung thật |
| `normalGameMatrix`, `normalGameTableFormat` | luôn | lưới vòng tính tiền đi theo **mọi** bước của phiên; format `[3,3,3,3,3]` |
| `normalGamePayLines`, `normalGameWinAmount` | khi vòng tính tiền có cách thắng hoặc Scatter | tiền **cách thắng**, không gồm hũ |
| `freeGameTotal` | khi phiên có vòng miễn phí | tổng đã cộng dồn cả nổ lại (bản ghi: 10 → 16) |
| `freeGameRemain` | khi còn > 0 | **bỏ hẳn ô** khi hết (bản ghi khung 11 và 18) |
| `freeGameMatrix`, `freeGameTableFormat`, `freeGameWinAmount` | từ vòng miễn phí đầu tiên | format `[3,4,4,4,3]`, lưới **dồn 18 ô**; `freeGameWinAmount` cộng dồn cả loạt, **không** gồm hũ |
| `freeGamePayLines` | khi vòng miễn phí đó có cách thắng hoặc Scatter | |
| `extend` | luôn (rỗng `{}` nếu không có gì) | `fsor`, `fgoi`, `subSym`, `nnwm`, `fSubSym` |
| `lastEvent` | luôn | `commandId` + đúng một trong `normalGameResult` / `freeSpinOptionResult` / `freeGameResult` |
| `winAmount` | khi phiên đã được trả > 0 | **tổng cả phiên**, gồm hũ |
| `winJackpotAmount` | khi bước đó nổ hũ | tiền hũ + bù |

🔴 Tên ô **trong** `lastEvent` là tên **ngắn** của riêng bản này — chỗ khác The Witcher nhất. `normalGameResult` và
`freeGameResult` cùng một hình dạng (`NguLongFrames.Result`): `matrix` (lưới dồn), `wAmt` (tiền của bước, **gồm cả
hũ**), `pLines` (khi có), `nwm` (khi một cách thắng dùng wild), `jpInfo` (khi nổ hũ). `freeSpinOptionResult` chỉ có hai
ô: `fg` (số vòng **lần chọn này** cho) và `fgoi` (rồng đã chọn).

🔴 **Không gửi ô `freeGame`** của họ slot: không bản ghi nào mang nó, và client đọc nó đúng một chỗ —
`!freeGame` quyết định đồng hồ tự quay có chạy tiếp không (`T505/MainGameWriter9987.js:235, 442`) — nên gửi ra sẽ
**tắt** một đồng hồ mà server gốc để chạy.

Dòng `pLines` có **bảy** trường: `ký hiệu;tiền.00;số cuộn;số cách;trả mỗi cách;bội số.0;K|NK`. Dòng của Scatter đứng
**trước** các dòng cách thắng và không bao giờ nhân (`1.0;NK`).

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

Bốn tuyến của họ, dưới tiền tố `/cc30/` của cửa (`Cc30SlotRest`) — **dùng chung** với The Witcher, lịch sử cc-common:

| Tuyến client gọi | Hằng | Client hỏi ở |
|---|---|---|
| `history/getHistoryUserSpins` | `SpinsPath` | `scripts/T328/BetHistory.js:37` |
| `history/getHistoryUserSpinSummary` | `SummaryPath` | `scripts/T328/BetDetailHistory.js:125` |
| `history/getHistoryUserSpinDetails` | `DetailsPath` | `scripts/T328/BetDetailHistory.js:203` |
| `jackpothistory/slot` | `JackpotHistoryPath` | `scripts/T244/JackpotHistory.js:32` (tiền tố `kts_`) |

🔴 `deploy/portal/Caddyfile` **không phải sửa**: dòng `@genbKtekRest` (dòng 254) đã mở đúng bốn tuyến này cho 620, và
627 không thêm tuyến nào. `DeployConsistencyTests.PortalCc30` ghim danh sách ấy.

Trang chi tiết của riêng bản này: `NguLongFrames.HistoryScroll` / `HistorySummary` / `HistoryStep`
(`T509/SlotTableHistory9987.js`). Bước **chọn rồng** không vẽ lưới nên không nằm trong danh sách bước và không chỉ số
nào trỏ tới nó; `selectedOption` của trang tóm tắt mang con rồng cuối cùng đã chọn.

## 7. Hũ: mười quỹ, khoá theo bậc cược thêm

Khoá dây: `FDRAGON_JP_<bậc cược thêm>_<GRAND|MAJOR>` (`Config9987.js JP_PREFIX_EVENT` = `FDRAGON_JP_`, `JP_NAMES` =
`["GRAND", "MAJOR"]`), tức 10 khoá `FDRAGON_JP_1_MAJOR` … `FDRAGON_JP_5_GRAND` — đúng 10 mục `trialJpl` của bản ghi.

Vì sao theo bậc **thêm** chứ không bậc cược: `T504/Jackpot9987.js:36-58` ghi đè `renderJackpot` tra khoá bằng
`findKeyByValue(extraSteps, currentExtraBetData)`, trong khi lớp cha `T322/Jackpot.js:98-112` tra bằng `currentBetData`.
Bản ghi và `Info_page6.png` nói cùng điều (chi tiết: [`THIET-KE-SLOT-NGU-LONG.md`](THIET-KE-SLOT-NGU-LONG.md) §4).

Trong mã: `ICc30Slot.PoolBet` của 627 trả một `CoinBet` mang `BetLevel` = bậc thêm và `Coin` = số xu bậc thêm ấy, nên
hàng quỹ, `pool_level` của phiên và hạt giống đều đi theo bậc thêm. Phần **góp** vẫn tính trên tiền cược thật.

🔴 **Ô sảnh công bố BA khoá, không phải hai.** Nhãn hũ của ô `kts_9987` đọc
`jackpotConfig.jackpots["kts_9987"].jackpotKeys[indexKey]` (`T588/JackpotConfigManager.ts:97`,
`T589/LobbyViewController.ts:1117-1150`), và mặc định của chính client đã ghi ba khoá
`["FDRAGON_JP_3_GRAND", "FDRAGON_JP_4_GRAND", "FDRAGON_JP_5_GRAND"]` với `indexKey` `"0"`
(`Platform.Api/Dialects/SimmsJson/Lobby/jackpotConfig.json:60`) ⇒ **không phải sửa tệp ấy**. Khung 10000 của sảnh
(`JsKt`) vì vậy mang ba hàng của ô này (`Cc30LobbyTiles`), đúng như phiếu ghi "3, 4, 5".

**Bảng hũ** của sảnh thì chỉ hiện **hai** hàng cho cùng ô ấy: `mucCuocJackpots[0]` → `FDRAGON_JP_4_GRAND`,
`mucCuocJackpots[1]` → `FDRAGON_JP_5_GRAND` (cả hai bản chụp sảnh). Hai chuyện khác nhau: nhãn trên ô đọc
`jackpotKeys[indexKey]`, bảng hũ đọc `mucCuocJackpots`. Chi tiết:
[`THIET-KE-SLOT-NGU-LONG.md`](THIET-KE-SLOT-NGU-LONG.md) §9.

## 8. Từ chối

`error-pushed` `[{code, commandId}]`, mã của họ slot (SL:319-382). `Cc30SlotGame.Refuse` đổi `Cc30SlotRefusal` sang:

| `Cc30SlotRefusal` | Mã | Khi nào ở game này |
|---|---|---|
| `InsufficientFunds` | `0001` | không đủ xu cho tổng cược của `betId` |
| `GameClosed` | `0029` | công tắc 627 đóng, hoặc **đọc không được** (CLAUDE.md quy tắc 16) — kể cả lượt chơi thử |
| `NoSession` | `0007` | `fo` hay `fg` mà không có phiên mở |
| `OutOfTurn` ở `fo` | `0014` | phiên không nợ lần chọn nào (`fsor` tắt) |
| `InvalidBet`, `SessionEnded`, `SessionOpen`, `Busy`, `Compacted`, `OutOfTurn` ở `fg` | `9999` | còn lại |

Vào bàn thì **không** bị từ chối khi công tắc đóng: khung vào bàn vẫn đi để client dựng bàn và phiên dở vẫn hồi được;
cái bị chặn là vòng tính tiền.

## 9. Câu đã chốt

- **Quỹ hũ theo bậc cược thêm, mười quỹ** — lead duyệt 27/12 ("dùng luôn `ICc30Slot.PoolBet`, đừng tách thành hai thành
  viên mới"). Không xin AK/RK mới.
- **Ô sảnh ba khoá hũ** (`_3_`, `_4_`, `_5_` GRAND) — đọc ra từ mặc định `jackpotConfig.json` của chính client, đúng
  như phiếu ghi "3, 4, 5"; **bảng** hũ của sảnh thì hai hàng (`_4_`, `_5_`). Sửa lại ngày 27/12 sau khi đọc
  `JackpotConfigManager.ts` — bản nháp trước đó viết nhầm là "hai khoá".
- **`jpInfo` chép đúng bản ghi, kể cả khoá thiếu bậc** — để bài so bản ghi khớp từng ô và client chạy đúng hành vi gốc.
- **Không gửi `enableOption`** — nó là ô của bài hướng dẫn; gửi ra sẽ khoá người chơi vào một lựa chọn.
- **Lưới trên dây dồn, lưới trong luật là hình chữ nhật có `NoCell`** — dồn/giãn làm trong lớp khung của bản
  ([`THEM-SLOT-KTEK.md`](THEM-SLOT-KTEK.md) §6.1).
