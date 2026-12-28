# Hợp đồng — Baccarat Ktek 3997 (`ktek_rng_3997`, mã chuẩn **2420**)

Bản Ktek "Baccarat" của hai cổng Hitclub và Go88. Game bàn đông người thứ hai trên cửa cc30, sau Sicbo Dragon 3998
(phiếu 37). Mọi dòng dưới đây đọc từ mã client, dẫn `file:dòng` tính từ `Client/hitclub/assets/` (hai cổng trùng
từng byte ở bundle Ktek). Chữ viết tắt:

| Tắt | Tệp |
|---|---|
| `GS` | `scripts/T181/BTGameState.js` — máy trạng thái mạng (3997 dùng thẳng, không phải `BTGameStateTable`) |
| `GSB` | `scripts/T129/GameStateBacarat.js` — lớp giữa của họ Baccarat |
| `GS97` | `scripts/T346/gameState3997.js` — lớp của bản 3997 (17 dòng mã, chỉ bật lịch sử chat) |
| `KM` | `scripts/T182/BTKeyMapping.js` — bảng tên khung gốc |
| `CFG` | `subgames/ktek_rng_3997/scripts/T345/Config3997.js` — cửa, thời gian, chat gợi ý |
| `CFGB` | `subgames/ktek_rng_3997/scripts/T128/ConfigBacarat.js` — chip, số ghế, REST thống kê |
| `GD` | `subgames/ktek_rng_3997/scripts/T345/GameDefine3997.js` — năm pha |
| `GW` | `subgames/ktek_rng_3997/scripts/T132/GameWriterBacarat.js` — người viết của họ |
| `GW97` | `subgames/ktek_rng_3997/scripts/T351/GameWriter3997.js` — người viết của bản |
| `DIR` | `subgames/ktek_rng_3997/scripts/T347/Director3997.js` |
| `DIRB` | `subgames/ktek_rng_3997/scripts/T129/DirectorBacarat.js` |
| `GDIR` | `subgames/ktek_rng_3997/scripts/T129/GameDirectorBacarat.js` |
| `GDIR97` | `subgames/ktek_rng_3997/scripts/T347/GameDirector3997.js` |
| `FIN` | `subgames/ktek_rng_3997/scripts/T351/FinishState3997.js` |
| `NAN` | `subgames/ktek_rng_3997/scripts/T132/ShowNANResultStateBacarat.js` |
| `TH` | `subgames/ktek_rng_3997/scripts/T127/TableHistoryBacarat.js` |
| `HI` | `subgames/ktek_rng_3997/scripts/T350/HistoryItem3997.js` |
| `PH` | `subgames/ktek_rng_3997/scripts/T131/PopupHistoryBacarat.js` |
| `BGM` | `scripts/T183/bt-betting-gate-manager.js` |
| `CB` | `scripts/T189/BTCompoBet.js` + `scripts/T188/BTBetItem.js` |

---

## 1. Game, bundle, cảnh

| | |
|---|---|
| Mã chuẩn (cột `game_id`, sổ cái, admin) | **2420** = 2000 + 420 (`docs/cong/README.md` §5) |
| `serviceId` trên dây | **`"3997"`** (`CFG:52`, `gameID`) — mọi lệnh mang nó, mọi khung mang nó ở `sid` |
| Bundle | `subgames/ktek_rng_3997`, cảnh `R3997`, ô sảnh `ktrng_3997` |
| `gameId` của REST lịch sử | `"ktrng_3997"` (`PH:117`) |
| Họ game | `Games.Baccarat` — **cùng bài, cùng lượt rút, cùng giày** với Kim Tài 420, **khác đánh số cửa** (§4) |
| Số ghế hiện trên bàn | **6** (`CFGB:42` `MAX_SEAT: 6`; Kim Tài 3971 là 7) |
| Một bàn, không có sảnh | `GS:374-376` `isLobbyMode()` trả `false`, và bundle không có `RoomView`/`RoomContainer` |

Hai bản khác của họ (`Games.Baccarat/Live`, `Games.Baccarat/LongBao`) đang chạy thật và **không liên quan** tới bản này:
chúng không dùng `RoundRules.Settle` hay `Paytable`.

---

## 2. 🔴 Tên khung: 3997 nói khoá DÀI, không phải tên ngắn

Phiếu 43, phiếu chung của nhóm Ktek (lead, 27/12 22:45) và `KHAO-SAT-KTEK.md` §4 đều nói 3997 nói **tên ngắn như bản Sunwin**.
**Sai.** Đọc lại chuỗi kế thừa:

```
GS97:63   gameState3997  →  require("../T129/GameStateBacarat")     (chỉ đè isEnableChatHistory)
GSB:78    GameStateBacarat →  require("../T181/BTGameState")        (đè defineStateTransition, onEnterStartTable,
                                                                     executeCommand, callApiGetPlayerList)
GS:359-362  BTGameState.defineKeyMapping()  →  return {}
GS:344-346  getKeyMapping(t)  →  KEY_MAPPING[t] ?? t
GS:114      this.KEY_MAPPING = this.defineKeyMapping()
```

Bảng rỗng ⇒ **mọi tên khung là tên gốc của `KM`**, tức tên DÀI. Bộ tên ngắn `ep`/`mst`/`lg` chỉ đến từ
`scripts/T181/BTGameStateTable.js:84-92`, mà 3997 **không kế thừa**. Bản Sunwin thì có:
`C:\Sunwin\Client\assets\cc30-bacc-kimtai-3971/_restored_scripts/r000/GameState3971.ts:11` nhập thẳng
`BTGameStateTable` — nên **3997 khác 3971 đúng ba tên**:

| Khung | 3997 (và 3998) | Kim Tài 3971 |
|---|---|---|
| lỗi | `error-pushed` | `ep` |
| mọi trạng thái một lần | `multi-state-pushed` | `mst` |
| rời game | `client-leave-game-result` | `lg` |

⇒ 3997 dùng lại được **nguyên** `Platform.Protocol/Cc30/KtekTableWire.cs` + `KtekTableFrames` của phiếu 37
(Sicbo Dragon), kể cả khuôn mã bàn, ba kênh và bốn khung `JoinGameResult` / `MultiState` / `LeaveGameResult` /
`Pushed`. Không dùng `Cc30Wire` (bộ của Sunwin).
Nhận xét ở `KtekTableWire.cs:8-12` và `KHAO-SAT-KTEK.md` §4 đã sửa trong cùng đợt này.

### 2.1 Bảng tên đầy đủ (`KM:6-37`, bảng đè rỗng)

| Chiều | Tên |
|---|---|
| Lên | `client-join-game-request`, `client-join-table-with-id-request`, `client-leave-table-request`, `client-betting-request`, `glt`, `chat-message`, `get-chat-history`, `player-active` |
| Xuống | `client-join-game-result`, `nlr`, `jgs`, `join-game-denied`, `client-join-table-result`, `client-leave-table-result`, `client-leave-game-result`, `state-updated`, `multi-state-pushed`, `error-pushed`, `cbr`, `psu`, `chat-message`, `chat-history`, `chat-outdate`, `"1"` |

Bốn tên vốn đã ngắn trong bảng gốc (`nlr`, `jgs`, `cbr`, `psu`, `glt`) **không phải** do bản này đổi: chúng ngắn với
mọi game dùng `KM`, Dragon 3998 cũng vậy.

🔴 **`cbr` là khung chết với 3997.** `KM:17` có `CLIENT_BETTING_RESULT: "cbr"` nhưng không chỗ nào trong `GS` đăng ký
nó: trả lời của lệnh cược đi bằng **`state-updated` riêng tư mang `commandId`** (§6.2). Đừng gửi `cbr`.

### 2.2 Mọi lệnh mang `version: 2`

`DIRB:11` đặt `supportVersionV2: true` lúc `registerGame`. `GSB:127-135` thì mọi lệnh **trừ** `chat-message` và
`get-chat-history` được gắn thêm `version: 2`. Server đọc và bỏ qua; không được từ chối vì ô lạ.

---

## 3. Ba hình dạng khung

Phong bì là `Cc30Envelope` chung (`{id, v, da:{ev, ch, svt, sid, eid, da}}`). Phần `da.da` có ba hình dạng:

| Khung | Hình dạng | Đọc ở |
|---|---|---|
| `state-updated` | **LỒNG**: `data[khoá].data` | `GS:637-645` (phòng), `GS:812-830` (người chơi), `GS:887-902` (bàn) |
| `client-join-game-result`, `client-join-table-result` | **PHẲNG**: `data[khoá]` | `GS:421-455` |
| `multi-state-pushed` | **PHẲNG** | `GS:1122-1178` |

`da.ch` (`channelType`) chia khung `state-updated`: `presence` + khoá `serviceId` ⇒ phòng; `presence` + khoá `tableId`
⇒ bàn; `private` + khoá `serviceId` ⇒ người chơi.

### 3.1 Kênh

| Kênh | Khi nào | Nguồn |
|---|---|---|
| `presence-3997` | vào phòng | `GS:635` (`isLobbyMode()` false ⇒ **không** có đuôi `-lobby`) |
| `presence-<tableId>` | vào bàn | `GS:692` |
| `presence-3997-notify` | vào bàn | `GS:694` |

### 3.2 Phiên bản — khung cũ bị bỏ

Mỗi khung bàn và mỗi khung người chơi mang `version` **tăng đều**, và khung bàn phải mang `tableId`
(`_waitForSwitchTableState` đọc `tableState.tableId`). Khung cũ hơn bị bỏ im lặng.

### 3.3 Đồng hồ

Khung mang `st` (mốc bắt đầu pha), `nt` (mốc kết thúc), `clt` (để client tự đặt), và `svt` lấy từ `da.svt` của phong bì.
Ba mốc phải nhất quán `st ≤ svt ≤ nt`: `GW:229-254` tính độ dài pha là `(nt − st)/1000` và phần đã trôi là `svt − st`.

---

## 4. Năm cửa — đánh số của 3997

`CFG:145-152` `MAP_BET_BOX`, `CFG:168` `MAP_BET_BOX_ID = [1,2,3,4,5]` và `BOX_DEALER_ID = 6`:

| Id trên dây | Ô client | Nghĩa | Cửa của họ (`Games.Baccarat.Gate`) |
|---:|---|---|---|
| 1 | `condoi` | Con Đôi (2 lá đầu của Nhà Con là đôi) | `PlayerPair` (4) |
| 2 | `con` | Nhà Con | `Player` (1) |
| 3 | `hoa` | Hòa | `Tie` (3) |
| 4 | `cai` | Nhà Cái | `Banker` (2) |
| 5 | `caidoi` | Cái Đôi | `BankerPair` (5) |
| 6 | `DealerBox` | ô nhà cái, **không cược** | — |

🔴 Số của cửa trên dây **khác** số của cửa trong họ. Họ giữ nguyên `Gate` (bản `Live` và `LongBao` đang lưu số đó ở
`game.live_bet.gate`); bản Classic dịch hai chiều ở một bảng duy nhất, `Platform.Protocol/Baccarat/Classic/BaccaratClassicGates.cs`.

Bảng cửa của Kim Tài 3971 để đối chiếu: `1 Player, 2 Banker, 3 Tie, 4 PlayerPair, 5 BankerPair`.

### 4.1 Năm pha

`GD:5-11` và `GSB:88-118`:

| `cs` | Pha | Chuyển |
|---:|---|---|
| 0 | `Start_Table` | → 1 |
| 1 | `Betting` | → 2 |
| 2 | `End_Betting` | → 3 |
| 3 | `Show_Result` | → 4 |
| 4 | `Finish` | → 0 |

`CFG:153-157` `SHOW_RESULT_TIME` theo **tổng số lá**: 4 lá → 13,5 s · 5 lá → 16,5 s · 6 lá → 18,5 s.
`CFG:59-62` `FINISH_TIME`: `FULL` 8,5 s, `HALF` 4 s.

---

## 5. Bảng trả — đọc từ ảnh luật của bundle

Nguồn: `subgames/ktek_rng_3997/Sprites/Info_Baccarat.png`, nguyên văn:

> Người chơi có thể đặt cược vào: **Nhà Con (1 ăn 1)**, **Nhà Cái (1 ăn 0.95)** hoặc **Hòa (1 ăn 9)**.
> Trường hợp kết quả ra Hòa, người chơi cược vào các tụ Nhà Cái hay Nhà Con sẽ được hoàn trả lại tiền cược.
> Ngoài ra có thể cược vào **đôi (1 ăn 15)**. …
> Tiền cược tối đa: Nhà Con / Nhà Cái là **200M**; Hòa / Con Đôi / Cái Đôi là **60M**.

🔴 Ảnh này viết "1 ăn N" theo **lãi ròng**, không phải tổng — chứng cứ là "1 ăn 0.95": 0,95 chỉ có nghĩa khi là lãi
ròng, và lãi 0,95 chính là tổng 1,95 của Kim Tài (`Games.Baccarat/Paytable.cs:9`). Quy ra **tổng trả** (phần vạn):

| Cửa dây | Cửa họ | Ảnh nói | Tổng trả | Phần vạn | Tỉ lệ ra (1 bộ) | Trả về |
|---:|---|---|---:|---:|---:|---:|
| 2 | Player | 1 ăn 1 | 2 | 20 000 | 49,36 % (hoà hoàn) | 98,7136 % |
| 4 | Banker | 1 ăn 0.95 | 1,95 | 19 500 | 45,89 % | 98,9883 % |
| 3 | Tie | 1 ăn 9 | 10 | 100 000 | 9,3615 % | 93,6154 % |
| 1, 5 | PlayerPair, BankerPair | 1 ăn 15 | 16 | 160 000 | 5,8824 % | 94,1176 % |

🔴 **Bản này chia MỘT bộ bài mỗi ván** (`BaccaratVariants.DecksOf(2420) == 1`), và đó là điều kiện để bảng trên đứng
được: cửa đôi trả 16 lần chỉ lãi khi một đôi hiếm. Một đôi là **5,8824 %** số ván khi chia 1 bộ (còn 3 lá cùng hạng
trong 51) nhưng **7,4699 %** khi chia 8 bộ (31 trong 415) ⇒ chia 8 bộ thì cửa đôi trả **119,52 %**, nhà cái lỗ.
Lead chốt 2026-12-27: **giữ nguyên tỉ lệ của ảnh luật, hạ số bộ bài xuống 1** — người chơi thấy đúng cái client ghi,
còn số bộ thì client không hiện (không có sự kiện "đổi shoe", mỗi ván một lượt chia mới). Bốn con số trên được ghim ở
`OddsTests.Classic_returns_less_than_it_takes`; con số 119,52 % ghim ở
`Classics_rates_lose_the_house_money_out_of_eight_decks` ⇒ ai đổi số bộ về 8 là test đỏ ngay. Chi tiết và bảng theo
từng số bộ: `docs/THIET-KE-BACCARAT.md` §4.1.

Trần cược mỗi cửa (`mxa`): cửa 2 và 4 là **200 000 000**, cửa 1, 3, 5 là **60 000 000**.

Mức cược nhỏ nhất: **1 000** (`RoundRules.StakeUnit`). Khay chip client **không đọc `rob` của server**
(`subgames/ktek_rng_3997/scripts/T352/ChipManager_v23997.js:465-470` đọc `CFGB:13` `CHIPS.rob`), nhưng `rob` vẫn phải
gửi: `GW:525-526` lấy `rangeOfBets[0]` làm `minBet`. Gửi đúng chuỗi của client:
`"1000,5000,10000,50000,100000,500000,1000000,5000000,10000000,50000000"`.

---

## 6. Lệnh của client

### 6.1 Vào game

`GS:488-502`: `client-join-game-request` với `{serviceId, token, env: 0}` (env 0 vì không có sảnh).
Trả lời nhận trên **một trong năm** tên: `client-join-game-result`, `client-join-table-result`, `nlr`, `jgs`,
`join-game-denied` (`GS:526-566`), lọc theo `commandId` (`cId` cũng được đọc).

`GS:421-455` `_handleJoinGame` đòi, trong khung PHẲNG:

- `extendData.tableId` (hoặc `userInfo.tableId`) — thiếu thì client coi là đang ở sảnh;
- `data[<id người chơi>]` — khung người chơi (hoặc `data[playerRow.tbId]` cho khung bàn);
- `data[<tableId>]` — khung bàn.

Thiếu một trong hai khung sau ⇒ `_gotoPanicMode()`.

`GW97:629-631` còn đọc `extendData.mdu.eui` làm `contextPlayerId`. Vậy `extendData` phải mang
`mdu = {av, dn, eui, mn}` — đúng khuôn `KtekTableFrames.JoinGameResult`.

### 6.2 Cược

`GS:1610-1620`:

```
event: "client-betting-request"
data : { serviceId, bettingDetails: [{betAmount, type}, …], token, gn, version: 2 }
```

`BGM:202-212` dựng từng mục `{betAmount, type}`; `type` là id cửa của §4, `betAmount` là **tổng của người chơi trên
cửa đó trong ván** tính bằng **xu nguyên** (không chia 100).

🔴 Khác Kim Tài 3971: **không có `idx`, không có `remains`**. Một lệnh là một ảnh chụp tổng mọi cửa.

🔴 `gn` phải là **chính chuỗi** server đã gửi (`"#1333"`), gửi lại nguyên văn.

Trả lời: một khung **`state-updated` riêng tư** (`ch = "private"`, khoá `serviceId`) có `data[serviceId].data.commandId`
bằng id lệnh. Khung từ chối là `error-pushed` (§6.5).

### 6.3 Xin lại trạng thái (`glt`)

Client tự gửi khi quá hạn pha (`GS` đặt `localEndBettingAt = nt − svt + Date.now()`, chờ thêm 1 000 ms).
Trả lời `multi-state-pushed`, PHẲNG: khung người chơi dưới id người chơi (mang `tbId` chỉ sang khung bàn),
khung bàn bên cạnh.

### 6.4 Rời bàn

`GS:1363` `client-leave-table-request`. Trả lời là **`client-leave-game-result`** (`GS:1390-1396`), mang `commandId`;
thân không được rỗng (`KtekTableFrames.LeaveGameResult`).

🔴 Không trả `client-leave-table-result`: client cũng nhận tên đó (`GS:1382-1389`) nhưng rồi **vào game lại** và ngồi
xuống đúng cái bàn vừa rời. Bài học của Sicbo Dragon, lead 27/12 23:15.

### 6.5 Lỗi

`error-pushed`, một **mảng** mà client đọc phần tử **cuối**: `{code, commandId}`. `commandId` được tách bằng `;`, nên
một khung lỗi trả lời được nhiều lệnh. Mã `0100` làm client dọn trạng thái (`GS:647-650`); mã `0031`, `W2001`,
`W2004`, `W2005`, `W2008`, `W2408`, `W2500`, `W29999` được bộ xử lý cược hiểu là "cược hỏng, trả chip về".

### 6.6 Chat

- Gửi: `chat-message`, `data = {serviceId: "chat-service", chatServiceId: "3997", groupId: <tableId>, …}` (`GS:1709-1720`).
- Xin lịch sử: `get-chat-history`, `numberRecord: 40`, cũng dưới `chat-service` (`GS:605-617`, gửi lúc rời Init).
- Nội dung một dòng: `"<id người gửi>:::<chữ>"` (`GW97:132-134`, `GW:908-920`).
- Nhận: `chat-message`, `chat-history`, `chat-outdate`, và `"1"` cho dòng của nhà.
- `GS97:71-74` bật lịch sử chat (`isEnableChatHistory() === true`).

---

## 7. Ô của khung bàn

Thân khung bàn (`GW97:153-361` `makeScriptResume`, `GW97:626-806` `makeScriptJoinTable`, `GW:696-767`
`makeScriptGameState`):

| Ô | Kiểu | Nghĩa |
|---|---|---|
| `tableId` | chuỗi | **bắt buộc** — `_waitForSwitchTableState` và `DIR:46-47` đọc nó |
| `tId` | chuỗi | như trên, viết cả hai cho chắc |
| `version` | số | tăng đều; khung cũ hơn bị bỏ |
| `gn` | **chuỗi** `"#N"` | số ván; 🔴 gửi số thì client ném lỗi giữa lúc mở kết quả |
| `cs` | chuỗi `"pha:st:nt"` | `_parseTableData` tách ra ba số rồi **ghi đè tại chỗ** |
| `st`, `nt`, `svt`, `clt` | số | mốc pha (§3.3) |
| `ps` | chuỗi | người ngồi: `"id:tên:avatar:tiền100:"`, ngăn bằng `,` (`GW:111-119`) |
| `cps` | số | tổng người trong phòng (ngồi + đứng) |
| `rob` | chuỗi | dải mức cược, `minBet` là mục đầu (§5) |
| `gr` | chuỗi | tỉ lệ cửa, **theo thứ tự**, 5 mục: `"1:15,1:1,1:9,1:0.95,1:15"` (§7.1) |
| `er` | bất kỳ khác rỗng | 🔴 `GW:451-461` đòi `mxa && gr && er` **đều** thật thì mới cập nhật bảng trả |
| `mxa` | chuỗi | trần mỗi cửa: `"cửa:trần,…"`, **xu nguyên** (`_getMaxBet` không nhân 100, và lấy **mục lớn nhất** làm `maxBet` chung) |
| `tbds` | chuỗi | tiền mỗi cửa của cả bàn: `"cửa:tiền100[:số người],…"` |
| `rh` | chuỗi | lịch sử kết quả, id cửa thắng ngăn bằng `,`, **mới nhất trước** (`TH:29-48` xếp từ `rh[length−1]` sang trái, `rh[0]` là ô nảy); client vẽ tối đa 12 (§10.3) |
| `lhr` | chuỗi | kết quả mới nhất: `"rs,pair,score"` (`GW:304-316`). 🔴 Client **không đọc nội dung** — `BTAnalytics_v2.js:70-84` vứt tham số và gọi lại REST thống kê; ô này chỉ là cái hích. Chưa có ván nào kết thúc thì bỏ hẳn |
| `le` | đối tượng | biến động người và cược của người khác (§7.2) |
| `gv` | chuỗi | phiên bản game hiện ở góc màn hình; rỗng được |

🔴 Ô `rh` chỉ gửi khi **đã có** kết quả; chưa có ván nào thì bỏ hẳn ô đó (lead, 27/12).

### 7.1 `gr` — tỉ lệ cửa là **vị trí**, không phải cặp khoá

`CB` (`BTCompoBet.js:54-63` → `BTBetItem.js:44-46`) lấy `gateRates[i]` cho ô cược thứ `i` (0 → cửa 1) và **in nguyên
chuỗi**. `GW:218-227` `_getGateRates` đổi `"a:b"` thành `"a : b"`. Nên mỗi mục là `"1:<lãi ròng>"` — **không** phải
khuôn `"1|1:N"` của Kim Tài. Năm mục, theo thứ tự cửa 1…5:

```
gr = "1:15,1:1,1:9,1:0.95,1:15"
```

### 7.2 `le` — biến động trong ván

`GW:859-907` `makeScriptOthersBetting` đọc `le.lbds`: một **mảng**, mỗi phần tử là `{<id người chơi>: "cửa:tiền100,…"}`.
`GW:957-1007` `makeScriptPlayerList` đọc `le.lps` (danh sách id rời bàn, ngăn `,`), `le.jps` (danh sách chuỗi `pi` của
người mới vào) và `le.cps`.

---

## 8. Ô của khung người chơi

| Ô | Kiểu | Nghĩa |
|---|---|---|
| `pi` | chuỗi | chính mình: `"id:tên:avatar:tiền100:uenv:"` |
| `version`, `cs`, `st`, `nt`, `svt`, `clt`, `gn` | | như khung bàn |
| `pbds` | chuỗi | tiền mình đã cược mỗi cửa: `"cửa:tiền100,…"` |
| `ttbam` | số | tổng tiền mình đã cược trong ván — 🔴 **xu nguyên**, không chia 100 (`BettingStateBacarat.js:191-196` in thẳng `convertNumberToK(t)`) |
| `gc` | số | cửa được bóp bài: **2** bóp Nhà Con, **4** bóp Nhà Cái (`NAN:71-79`) |
| `cif` | chuỗi | bài của ván (§8.1) |
| `gwrs` | chuỗi | id cửa thắng, ngăn `,`; hoà thì gửi `"3"` — client tự thêm `",2,4"` (`FIN:65-124`) |
| `tbrs` | chuỗi | tiền trả mỗi cửa của cả bàn: `"cửa:tiền100,…"` |
| `brs` | chuỗi | tiền mình được mỗi cửa: `"cửa:tiền100,…"` |
| `pwrs` | chuỗi | **người khác** được bao nhiêu: `"id:được100[:hoàn100],…"`; 🔴 không ghi dòng của chính mình (`GW:154` bỏ qua `contextPlayerId`, phần của mình đi bằng `wam`/`tam`) |
| `wam` | số | mình được bao nhiêu — 🔴 **xu nguyên** (`GW:143-174` nhân 100 cho `pwrs` nhưng lấy `wam`/`tam` nguyên; cả hai vào chung `showWonAmountFor`, `FIN:126-140`) |
| `tam` | số | mình được hoàn bao nhiêu — 🔴 **xu nguyên**, như `wam` |
| `prd` | chuỗi | chi tiết cược từng người: `"<id>:<cửa>\|<tiền>;<cửa>\|<tiền>,…"` (`FIN:65-124`) |
| `commandId` | chuỗi | chỉ ở khung riêng tư trả lời một lệnh |

### 8.1 `cif` — bài của ván

`GW97:388-428` `_parseCardResult`: hai nửa ngăn bằng `,`, mỗi nửa `"<lá;lá[;lá]>:<điểm 2 lá>:<điểm cuối>:<0|1 đôi>"`.

```
cif = "<p1;p2[;p3]>:<pFirst>:<pFinal>:<0|1>,<b1;b2[;b3]>:<bFirst>:<bFinal>:<0|1>"
```

Mã lá bài **trùng khớp từng con** với `Games.Baccarat.Card` (`chất × 13 + hạng − 1`; cơ 0, rô 1, nhép 2, bích 3).
Đo bằng atlas `subgames/ktek_rng_3997/Spines/anim_squeeze/anim_squeeze.atlas`: `card_00` = A♥, `card_12` = K♥,
`card_13` = A♦, `card_25` = K♦, `card_26` = A♣, `card_38` = K♣, `card_39` = A♠, `card_51` = K♠; `card_52` là lưng.

---

## 9. Mọi số tiền trên dây chia 100

`GW:111-119` (`displayMoney = 100 × pi[3]`), `GW:122-140` (`betAmount = 100 × …`), `GW:143-174`, `GW97:339-347`:
client **nhân lại 100**. Nên mọi ô tiền của khung là `xu / 100`.

🔴 Hệ quả: mọi số tiền phải chia hết cho 100. Mức cược nhỏ nhất 1 000 và mọi tỉ lệ (2 · 1,95 · 10 · 16) cho bội của
100, nên điều này tự đúng — nhưng mọi bản vá bảng trả phải kiểm lại.

🔴 **Năm ô KHÔNG chia 100**, nằm ngay cạnh những ô có chia:

| Ô | Vì sao | Nguồn |
|---|---|---|
| `mxa` | `_getMaxBet` không nhân | `GW:204-217` |
| `rob` | khay chip là xu nguyên | `GW:525-526` |
| `ttbam` | in thẳng `convertNumberToK(t)` | `BettingStateBacarat.js:191-196` |
| `wam`, `tam` | `_parseWinnerResult` nhân 100 cho `pwrs` nhưng **không** cho hai ô này | `GW:143-174` |

Riêng `bettingDetails` **đi lên** cũng là **xu nguyên** (`BGM` dựng từ giá trị chip).

---

## 10. REST

`scripts/T187/BTBaseConfig.js:156-162`, với `CFGB:39-41` đè ô thống kê:

| Đường | Dùng ở | Đăng nhập |
|---|---|---|
| `history/getStatisticBaccarat` | popup thống kê (`AnalyticsBacarat`) | có token |
| `history/getLastResult` | popup thống kê | 🔴 **công khai** — `scripts/T256/serviceRest.js` hàm `get` không gắn token |
| `history/getUserHistory` | popup lịch sử cược (`PH:112-183`) | có token |
| `action/3997/getTopWinnersInfo` | bảng xếp hạng | có token |
| `action/3997/getTablePlayers` | danh sách người trong bàn, chia trang (§10.4) | có token |
| `jackpothistory/rng` | **không dùng** — game không có hũ | — |
| `history/update-settings` | popup "giữ lịch sử bao lâu" — cửa cc30 đã trả lời chung | có token |

🔴 **3997 không gọi `history/getStatisticHistory`** (hỏi 28/12). `TableHistory3997.js:20` lấy
`gameConfig.API_URL.STATISTIC`; `Config3997.js:22` kế thừa `T128/ConfigBacarat` và không khai `API_URL`;
`ConfigBacarat.js:39-41` đặt `STATISTIC: "history/getStatisticBaccarat"`, và `ConfigBacarat.js:77` trộn bằng
`BTBaseConfig.js:212-225` — chỉ điền khoá con mà con thiếu (`o[s] = o[s] || a[s]`), nên con luôn thắng.
`history/getStatisticHistory` của `BTBaseConfig.js:157` bị đè mất. Quét cả bundle `ktek_rng_3997`: đúng
**một** chuỗi `history/…`, là `history/getStatisticBaccarat`.

### 10.1 `getUserHistory`

`PH:112-183`: gửi `{gameId: "ktrng_3997", size: 1, curPage}`; trả
`data.{curPage, totalPage, resultList[0].{gameNum, timeMilli, items[], result[0].{bScore, pScore, bIds, pIds}}}`.

🔴 `HI:8-29`: `items[].code` phải là **tên chữ** `PLAYER` / `PLAYER_PAIR` / `TIE` / `BANKER` / `BANKER_PAIR`
(Kim Tài 3971 gửi số). `value` là tiền cược, `gain` là lãi ròng có dấu.

### 10.2 Thống kê

`scripts/T186/BTAnalytics_v2.js` + `subgames/ktek_rng_3997/scripts/T184/BTStatisticAnalyticItem.js`:
`results[]` mang `rs` là **id cửa của 3997** (3 là hoà, 6 quy về 4); `statistics` là một **mảng** các
`{tp, cWin, per}`, với `tp` là id cửa `"1"`…`"5"` theo tên nút ở
`subgames/ktek_rng_3997/_frompack/PopupAnalytics.prefab` nút 73 (`['4','2','3','5','1']`).

### 10.3 `rh` — mã đường cầu

`TH:134-152` đổi mỗi mục của `rh` thành một khung ảnh: 4 → khung 0, 2 → khung 2, 3 → khung 1, 6 → khung 3.
Tức `rh` mang **id cửa thắng chính** (2 Con, 4 Cái, 3 Hòa), không mang cửa đôi.

### 10.4 `getTablePlayers` — danh sách người trong bàn, CHIA TRANG

🔴 Đo lại 28/12 bằng chơi thử: bản này **có** gọi `action/3997/getTablePlayers`. Danh sách người không nằm
trong bundle mà là `scripts/T200/BTPopupListUser.js` dùng chung, gắn ở `R3997L` nút `Game/Right/ListUserPopupNode`.
Luồng: `BTPopupListUser.js:136-151` `show()` → `:129-134` `_fetchFirstTime()` bắn `CALL_API_GET_PLAYER_LIST` →
`BTDirector.js:890-901` → `BTGameState.js:2030-2050` POST thân `{playerId, currPage, pageSize}`.

Trả `data.{currPage, totalPage, players}` — **không** phải `{totalHits, players}` của Kim Tài 3971.
`GameWriterBacarat.js:926-953` lấy `min(currPage, totalPage)` và **bỏ cả câu trả lời** khi `currPage` thiếu hay bằng 0.
`players` là chuỗi ghép phẩy `id:tên:avatar:phần-trăm:` — đúng `BaccaratFrames.Seats`, cũng là thứ `_parsePlayerByStr`
(`GameWriterBacarat.js:111-120`) đọc cho ô `ps` của khung bàn. Client tự bỏ dòng của chính mình và những người đã ngồi.

**Chia trang thật**: mở danh sách xin trang 1, cuộn tới đáy xin trang kế (`BTPopupListUser.js:115-122`).
Cỡ trang mặc định 15 (`BTBaseConfig.js:164-168` `DEFAULT_NUMBER_PLAYER_ON_LIST`). Khác Kim Tài: 3971 luôn đọc lại từ đầu.

---

## 11. Bàn đông người

Cắm thẳng vào `Cc30Table` (`GameHost/Games/Cc30/Cc30Table.cs`, phiếu 37): ai đã vào bàn, số dư, khách của ván, ghế,
danh sách người, chat và đuôi chat qua deploy. Bản này khai: dịch vụ `"3997"`, mã bàn `3997T000001`
(`KtekTableWire.TableId`), **6 ghế**.

Ảnh đại diện là **tên khung atlas** `Avatar0`…`Avatar59`, lấy từ `Cc30Table.AvatarOf(playerId)` /
`Cc30Session.Avatar` — không tự dựng `avatar_NN` (lead 27/12 23:15).

`GW:187-203` `_setupPlayerList`: ghế 1 luôn là chính mình; những người khác nhận ghế 2… theo thứ tự trong `ps`.
Ai có ghế > `MAX_SEAT` thì client coi là "đứng" và không vẽ (`GW:143-177`, `GW:859-907`).

### 11.1 🔴 Một nút của cảnh mang ký tự điều khiển trong tên

Số người đang xem nằm ở nhãn `txt` của nút `extendPlayers`. Nút cha của nó tên là
`extendPlayers<BS>Parent` — `<BS>` là U+0008, viết trong `R3997L.fire` dưới dạng `"extendPlayers\bParent"`.
Ký tự này **không hiện** khi in cây cảnh ra màn hình hay ra tệp, nên đọc cây thấy `extendPlayersParent`
rồi gõ lại đúng như vậy thì `getChildByName` trả `null`. Trong bài chơi thử, tìm nút theo **tên riêng của nó**
(`extendPlayers`) rồi ghi lại đường dẫn tìm được, đừng đi theo đường dẫn chép tay.

### 11.2 🔴 `game.baccarat_round.steered` không phải bằng chứng của lệnh đặt kết quả

`BaccaratRoundStore.CloseAsync`: nếu bài chia lúc MỞ ván **đã** đúng lớp mà người vận hành đặt thì bài đó đứng nguyên,
`steered` vẫn **false**, nhưng dòng lệnh vẫn được đánh dấu đã dùng. Muốn chứng minh lệnh đã ăn thì đọc
`game.baccarat_result_override`: `status = 2` và `applied_round_id` chính là ván đó.
