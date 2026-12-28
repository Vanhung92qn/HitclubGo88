# Hợp đồng — Sicbo Super (`ktek_rng_3932`, mã chuẩn **3407**)

Bản Ktek "Sicbo Siêu Hạng" của hai cổng Hitclub và Go88 — bản THỨ HAI của họ Sicbo trên dòng này, sau Dragon
(`HOP-DONG-SICBO-DRAGON.md`). Luật thuần và Tụ Phú Quý: [`THIET-KE-SICBO-SUPER.md`](THIET-KE-SICBO-SUPER.md).

🔴 **Đừng chép khung từ Dragon.** 3998 nói khoá DÀI (`KtekTableWire`); 3932 nói **tên ngắn** (`Cc30Wire`), và tên ô của nó
cũng **không** giống Sicbo Tài Phú 407: 3932 dùng dạng SỐ NHIỀU ở gần như mọi ô (`tbds`, `pbds`, `cps`, `gwrs`, `pwrs`,
`tbrs`, `lbds`, `ttbam`) ở chỗ 407 dùng `tbd`, `pbd`, `cp`, `gwr`, `pwr`, `tbr`, `lbd`, `ttb`. Mỗi ô dưới đây đọc từ chính
bundle 3932.

Mọi dòng dẫn `file:dòng` tính từ `Client/hitclub/assets/`. Chữ viết tắt:

| Tắt | Tệp |
|---|---|
| `W` | `subgames/ktek_rng_3932/scripts/T453/GameWriter3932.js` — nơi mọi khung được đọc ra |
| `CFG` | `subgames/ktek_rng_3932/scripts/T439/Config3932.js` — chip, tên cửa, ghế |
| `BCFG` | `subgames/ktek_rng_3932/scripts/T424/BTBaseConfig3932.js` — REST, số ghế |
| `DEF` | `subgames/ktek_rng_3932/scripts/T4*/GameDefine3932.js` — trạng thái, `MAP_BET_BOX`, bậc hiển thị |
| `DIR` | `subgames/ktek_rng_3932/scripts/T451/GameDirector3932.js` |
| `DS` | `subgames/ktek_rng_3932/scripts/T439/DataStore3932.js` |
| `HELP` | `subgames/ktek_rng_3932/scripts/T448/PopupHelp3932.js` |
| `MD5` | `subgames/ktek_rng_3932/scripts/T445/MD53932.js` |
| `KM` | `scripts/T419/BTKeyMapping3932.js` — tên khoá của khung nền |
| `TBL` | `scripts/T418/BTGameStateTable3932.js` — bàn: tên khoá ghi đè, lệnh cược |
| `BGS` | `scripts/T181/BTGameState.js` — khung nền của mọi game Ktek, nơi `pi` bị đọc lần thứ hai |
| `GS` | 🔴 `scripts/T452/gameState3932.js` — lớp **CUỐI**, lớp mà `globalNetworkV3.js:54` `require("gameState" + gameId)` dựng. Mọi thứ nó phủ quyết thắng `TBL` và `BGS`. Hitclub và go88 giống nhau từng dòng. |

---

## 1. Game, bundle, cảnh

| | |
|---|---|
| Mã chuẩn (cột `game_id`, sổ cái, admin) | **3407** = 3000 + 407 (`docs/cong/README.md` §5) |
| `serviceId` trên dây | **`"3932"`** — `CFG:19` đặt `gameID = "3932"`, `BCFG:90` đưa vào `GAME_ID`, `BCFG:93` để `SERVICE_ID: null` nên `BTIndex3932.js:30` lấy `GAME_ID` |
| Bundle, cảnh | `subgames/ktek_rng_3932`, cảnh `R3932` |
| `gameId` của REST lịch sử | `"ktrng_3932"` (`BTPopupController3932.js:145`) |
| Họ game | `Games.Sicbo` — **cùng 52 cửa, cùng thứ tự** với 407 (`DEF:98-152` `MAP_BET_BOX` khớp từng dòng với `Gate.cs`) |
| Số ghế | **7** (`BCFG:203` `MAX_SEAT: 7`) — như cả họ |
| Chip | `1000, 5000, 10000, 50000, 100000, 500000, 1000000, 5000000, 10000000, 50000000` (`CFG:27` `CHIPS.rob`) |
| Sảnh nhiều bàn | **KHÔNG** — `scripts/T418/BTGameState3932.js:419-422` `isLobbyMode()` trả `false`. Một bàn, như Tài Phú; rời bàn gửi `lg`. |

---

## 2. Tên khoá: NGẮN, cộng bốn ô ghi đè

`KM` là bảng khoá của khung nền, `TBL:131-139` `defineKeyMapping` ghi đè bốn tên cho bàn:

| Khái niệm | 3932 | Hằng ở ta |
|---|---|---|
| `CLIENT_JOIN_GAME_REQUEST` | `client-join-game-request` | `Cc30Wire.JoinGame` |
| `CLIENT_BETTING_REQUEST` | `client-betting-request` | `Cc30Wire.Bet` |
| `CLIENT_LEAVE_TABLE_REQUEST` | `client-leave-table-request` | `Cc30Wire.LeaveTable` |
| `GLT` | `glt` | `Cc30Wire.LatestState` |
| `CHAT_MESSAGE` / `GET_CHAT_HISTORY` / `CHAT_HISTORY` | `chat-message` / `get-chat-history` / `chat-history` | `Cc30Wire.SendChat` / `.ReadChat` / `.ChatHistory` |
| `CLIENT_NO_LOBBY_RESULT` | `nlr` | `Cc30Wire.JoinResult` |
| `TABLE_STATE_UPDATED` | `tsu` | `Cc30Wire.TableState` |
| `TABLE_BETTING_RESULT` | `tbr` | `Cc30Wire.TableBetting` |
| `PLAYER_LIST_UPDATE` | `psu` | `Cc30Wire.PlayerList` |
| `CLIENT_BETTING_RESULT` | `cbr` | `Cc30Wire.BetResult` |
| `PLAYER_SHOW_RESULT_EVENT` | `pse` | `Cc30Wire.ShowResult` |
| `CLIENT_LEAVE_TABLE_RESULT` | `client-leave-table-result` | `Cc30Wire.LeaveTableResult` |
| **ghi đè** `ERROR_PUSHED` | `error-pushed` → **`ep`** | `Cc30Wire.Error` |
| **ghi đè** `MULTI_STATE_PUSHED` | `multi-state-pushed` → **`mst`** | `Cc30Wire.MultiState` |
| **ghi đè** `CLIENT_LEAVE_GAME_RESULT` | `client-leave-game-result` → **`lg`** | `Cc30Wire.LeaveGameResult` |
| **ghi đè** `PLAYER_FINISH_EVENT` | `player-finish-event` → **`pfe`** | `Cc30Wire.Finish` |

⇒ **`Cc30Wire` dùng được nguyên vẹn**, không cần hằng tên khoá riêng cho 3932.

### 2.1 🔴 Tên ô SỐ NHIỀU là tên TRONG MÁY, không phải tên duy nhất trên dây

`GS:145-167` `_convertTableData` / `_convertPlayerData` gọi `_convertProp(t, <tên trong máy>, <tên trên dây>)`
(`BGS:2198-2204`: `if (void 0 != t[i]) { t[e] = t[i]; delete t[i]; }`). Nghĩa là **nếu** khung mang tên NGẮN thì nó được
ĐỔI sang tên số nhiều; nếu khung đã mang tên số nhiều thì không ai đụng vào, và phần còn lại của client đọc đúng nó.

| Khung | Đổi (tên trên dây → tên trong máy) |
|---|---|
| bàn (`GS:145-155`) | `v`→`version`, `tId`→`tableId`, `tbd`→`tbds`, `lbd`→`lbds`, `cp`→`cps`, `gwr`→`gwrs` |
| người (`GS:156-167`) | `v`→`version`, `tId`→`tbId`, `pbd`→`pbds`, `gwr`→`gwrs`, `ttb`→`ttbam`, `tbr`→`tbrs`, `pwr`→`pwrs` |

⇒ **Cả hai cách viết đều tới nơi.** Ta gửi tên SỐ NHIỀU (`tbds`, `pbds`, `cps`, `gwrs`, `pwrs`, `ttbam`, `tbrs`, `lbds`,
`version`, `tableId`) — đúng tên mà mọi chỗ còn lại của client đọc, và không đi qua phép đổi tên nào.

---

## 3. REST

`BCFG:187-193`:

| Đường | Dùng ở |
|---|---|
| `history/getStatisticHistory` | bảng cầu |
| `history/getLastResult` | kết quả ván trước |
| `history/getUserHistory` | lịch sử của mình |
| `action/3932/getTopWinnersInfo` | bảng xếp hạng |
| `action/3932/getTablePlayers` | danh sách người ở bàn, 15 người một trang (`BCFG:197` `DEFAULT_NUMBER_PLAYER_ON_LIST`) |
| `jackpothistory/rng` | **không dùng** — bản này không có hũ |

🔴 Khác Dragon: 3932 **khai** `getStatisticHistory` và **không** gọi `history/update-settings`.

🔴 **3932 khai đường bảng cầu nhưng không bao giờ gọi.** Chỗ duy nhất gọi nó là
`updateRealTimeAnalyticPopup` (`T435/BTPopupController3932.js:141-153`, `T448/PopupController3932.js:49-62`), gắn vào sự
kiện `UPDATE_STATISTIC` — mà **không chỗ nào trong cây 3932 bắn sự kiện đó** (quét cả client: chỉ các game khác bắn nó,
mỗi game trong bundle của mình — `GameDirectorBar.js:362`, `GameDirectorRongHo.js:407`, `GameDirectorSicbo.js:454`,
`GameDirectorStudPoker.js:460`). Biểu đồ của popup lấy dữ liệu từ `getLastResult`: `PopupAnalytic3932.js:293-311
callApiGetPage` bắn `CALL_API_GET_LAST_RESULT` với `API_URL.LAST_RESULT`, và `:177` gắn `updateUI` vào
`ON_GET_LAST_RESULT_SUCCESS` ⇒ `onGetData(t)` đọc `t.data.resultList`.

⇒ Đường này mở **để triển khai khớp với cấu hình của bundle**, không phải vì bundle cần. 🔴 Bundle nào **thật sự** gọi nó
lại đòi dạng khác: `BTDirector3932.js:852-868` canh `data.results` khác rỗng rồi `reverse()`, không phải
`data.resultList`. Ai mở đường này cho một bundle có gọi thật phải đọc bundle đó và trả đúng thứ nó đọc.

`history/getStatisticHistory` **chưa có đường nào phục vụ** trước phiếu này: `Cc30Rest` chỉ mở `getLastResult`,
`getUserHistory` và `update-settings`. Nó trả **đúng dạng** của `getLastResult` — `PopupController3932.js:49-62` gửi
`{gameId, tableId, size}` (120), và `PopupAnalytic3932.js:338-343`, `:547-550` đọc mỗi dòng bằng `gameNum` / `score` /
`resultType` / `facesList`; cùng hàm `updateUI` mà `:177` gắn vào sự kiện `ON_GET_LAST_RESULT_SUCCESS`. Vì vậy
`Cc30Rest.StatisticHistoryPath` gửi vào đúng bộ xử lý của `LastResultPath` (`size` bị kẹp xuống `PageLimit` = 100, như Dragon). Hai bundle khác cùng dòng cũng gọi
đường này — Rồng Hổ 3919 (`BTBaseConfig3919.js:186`, bản cuối đổi thành `getStatisticHistoryFull`,
`Config3919.js:69`) và Baccarat 3997 (`TableHistory3997.js:20-27`) — nên đường này mở ở **tầng cc30**, không phải ở
riêng Sicbo Super.

---

## 4. Trạng thái ván

`DEF:8-15` `MAP_GAME_STATE`: `INIT 0`, `BETTING 1`, `END_BETTING 2`, `RESULT 3`, `FINISH 4`, `SQUEEZE 5`.

🔴 **Máy chủ chỉ gửi 0…4.** Trạng thái 5 không bao giờ đi trên dây: client tự đổi sang nó khi NGƯỜI CHƠI bật pha bóp
(`DIR:143-144`, công tắc cục bộ `DS:8,15-19`). Chi tiết: `THIET-KE-SICBO-SUPER.md` §6.

Mọi khung mang trạng thái đi kèm bốn mốc thời gian, **năm ô RỜI** (`W:346-371` `_makeScriptChangeState` đọc `t.gn`,
`t.cs`, `t.st`, `t.nt`, `t.svt`, `t.clt`): `cs` (trạng thái), `st` (mốc bắt đầu), `nt` (mốc kết thúc), `svt` (giờ máy
chủ), `clt` (giờ client gửi lên). Không có chuỗi gộp nào.

### 4.1 Đường đi hợp lệ, và cái phanh 1 giây

`GS:88-116` `defineStateTransition` — client chỉ nhận bước sau đúng bảng này:

| `cs` | tên | bước sau hợp lệ |
|---|---|---|
| 0 | `Start_Table` | 1 |
| 1 | `Betting` | 2 |
| 2 | `End_Betting` | 3 |
| 3 | `Show_Result` | 4 |
| 4 | `Finish` | 0 |

🔴 **Chậm là hoảng.** Vào mỗi pha, `TBL:949-968` `_waitForSwitchTableState` đặt đồng hồ `nt − svt + 1000` ms và chờ một
`tsu` mang bước sau hợp lệ. Hết giờ mà chưa thấy ⇒ `_gotoPanicMode("time out switch next state")`: client rơi vào chế độ
hoảng, xin `glt` và dựng lại bàn. ⇒ **khung đổi pha phải đi trong vòng 1 giây sau `nt`.**

🔴 `GS:140-143` `getTimeStopBetting` = **3000 ms**: client tự khoá tay cược 3 giây TRƯỚC `nt` của pha cược. Máy chủ vẫn
phải tự chặn cược sau `nt` — đây chỉ là phanh hiển thị.

---

## 5. 🔴 Hệ số tiền: `tableAmountMultiplier` và `playerAmountMultiplier`

Khác hẳn 407 (nơi máy chủ chia sẵn cho 100): 3932 **để máy chủ khai hệ số**, trong khung vào bàn
(`W:659-663`), rồi nhân mọi số tiền với nó khi đọc:

| Ô | Nhân bằng | Dẫn |
|---|---|---|
| tiền của người trong `pi`, `ps`, `jps` | `tableAmountMultiplier` | `W:132-141` `_parsePlayerByStr` |
| `tbds` (tổng cược mỗi cửa của bàn) | `tableAmountMultiplier` | `W:237-241` |
| `pbds` (cược của chính mình) | `playerAmountMultiplier` | `W:242-246` |
| `pwrs`, `wam` (ai thắng bao nhiêu) | `tableAmountMultiplier` | `W:247-278` |
| `brs` (từng cửa mình thắng) | `playerAmountMultiplier` | `W:1484-1502` |
| `prd` (từng cửa người khác thắng) | `tableAmountMultiplier` | `W:1504-1527` |
| `ttbam` (tổng mình đã đặt) | `playerAmountMultiplier` | `W:1474-1480` |
| `lbds` (cược mới của người khác) | `tableAmountMultiplier` | `W:1202-1252` |
| **`mxa`** (trần mỗi cửa) | **KHÔNG nhân** | `W:1604-1616` `_parseMXA` |
| **`pdb`** (nổ to của mình) | **KHÔNG nhân** | `W:1528-1540` |

⇒ **Cả hai hệ số là 1, và máy chủ không quyết được điều đó.** `GS:168-177` `_setForeignCurrency` ĐÈ cả hai về `1` rồi
ghi đè luôn hai ô của khung vào bàn:

```js
this._playerAmountMultiplier = 1;
this._tableAmountMultiplier  = 1;
e.tableAmountMultiplier  = this._tableAmountMultiplier;   // e là tableData của khung nlr
e.playerAmountMultiplier = this._playerAmountMultiplier;
```

Nó chạy trước khi `W:659-663` đọc hai ô ấy (`BTGameState3932.js:518` trên `nlr`, `:1247` trên `mst`), nên `GameWriter`
luôn thấy 1 dù máy chủ khai gì. ⇒ **mọi số tiền trên dây là xu nguyên**; ta vẫn gửi `tableAmountMultiplier: 1` và
`playerAmountMultiplier: 1` cho đúng hình dạng khung. Mục 13 ý 3: **đã chốt, không cần e2e**.

(Mặc định của lớp cha là 100 — `BTGameState3932.js:129`, `:476`. Chỉ lớp cuối `GS` mới hạ xuống 1; đó là lý do phải đọc
lớp cuối chứ không phải lớp `BT`.)

---

## 6. Khung vào bàn (`nlr` → `makeScriptJoinTable`, `W:651-817`)

Ba khối: `extendData`, `tableData`, `playerData`.

- `extendData.mdu.eui` — id của chính người chơi (`W:654-656`).
- `tableData`: `tableAmountMultiplier`, `playerAmountMultiplier`, `gn`, `gv` (phiên bản game, chuỗi), `rh`, `ps`, `cps`,
  `rob`, `gr`, `mxa`, `er`, `tbds`, `lhr`, `md5`, `cs`, `st`, `nt`, `svt`, `clt`.
- `playerData`: `pi`, `gwrs`, `gb`, `gbw`, `pbds`, `pwrs`, `ttbam`, `wam`, `dr`, `key`, `keyI`, `keyR`.

Nếu `cs !== INIT_STATE` thì client chạy luôn `makeScriptPlayerState(playerData)` (`W:812-814`) — nghĩa là **một khung vào
bàn giữa ván phải mang đủ mọi ô của khung người chơi**, Tụ Phú Quý trong đó.

### Dạng của từng chuỗi

| Ô | Dạng | Dẫn |
|---|---|---|
| `pi`, mỗi mục của `ps`/`jps` | `externalId:displayName:avatar:money` | `W:132-141` |
| `ps` | các mục trên, ngăn bằng `,` | `W:329-345` |
| `tbds`, `pbds` | `gate:amount[:totalPlayers]`, ngăn bằng `,` | `W:216-236` |
| `rob` | các mệnh giá chip, ngăn bằng `,` | `W:688-693` |
| `gr` | 🔴 **`gate:rate`**, ngăn bằng `,` — KHÔNG phải `gate\|1:rate` của 407 | `W:456-473`, tra tên cửa bằng `MAP_BET_BOX[gate]` (`HELP:167-178`, `CFG:232-234`) |
| `er` | `bất_kỳ:rate`, ngăn bằng `,` — client **vứt nửa trái** và gán theo THỨ TỰ | `W:474-485` |
| `mxa` | `gate:limit`, ngăn bằng `,` | `W:1604-1616` |
| `rh` | các số, ngăn bằng `,` | `W:1618-1628` |
| `lhr`, `dr` | `d1,d2,d3:score:type` | `W:441-455`, `W:279-297` |
| `gwrs` | id các cửa thắng, ngăn bằng `,` | `W:1541-1551` |
| `gb` | **`gateType:normalPayout:payout:bonusType`**, ngăn bằng `,` | `W:298-319` |
| `gbw` | id các cửa thắng để đối chiếu `gb`, ngăn bằng `,` | `W:298-319` |
| `pwrs` | `externalId:wonAmount[:tieAmount]`, ngăn bằng `,` | `W:247-278` |
| `brs` | `gate:amount:typeWin`, ngăn bằng `,` | `W:1484-1502` |
| `prd` | `externalId:gate\|amount;gate\|amount`, ngăn bằng `,` | `W:1504-1527` |
| `pdb` | `type:bonus:money` — `type` 1 BIG_WIN, 2 MEGA_WIN | `W:1528-1540` |
| `owb` | id người khác trúng Tụ Phú Quý, ngăn bằng `,` | `W:1455-1457` |
| `key`, `keyI`, `keyR` | ba ô rời của cam kết MD5 | `W:1677-1681` |

---

### 6.1 Nối lại sau mất mạng — máy chủ KHÔNG có khung riêng

`makeScriptResume` (`W:818-963`) trông như một khung thứ hai, nhưng không phải: nó chạy trên `RELOAD_TABLE_EVENT`, mà sự
kiện ấy client **tự bắn cho chính mình** bằng `tableState` / `playerState` nó đang giữ (`TBL:598-612`,
`BTDirector3932.js:203-205`). Máy chủ chỉ cần gửi lại khung vào bàn như bình thường.

Một ô chỉ đường nối lại đọc: `playerData.pmo` — `externalId:balance`, ngăn bằng `,` (`W:873-885`). Để trống.

---

### 6.2 🔴 Ô `pi` phải có BẢY ô — nó bị đọc hai lần, ở hai lớp khác nhau

`pi` đi qua hai lớp, và mỗi lớp đếm ô theo cách của nó:

1. **Bàn** (`TBL:992-1013`): `currentWalletType = pi.split(":")[6]`, `null != l ? l : 0` — ô thứ **6** của chuỗi GỐC là
   loại ví (thiếu thì 0 = ví chính, `BTGameState3932.js:1946` so `0 == currentWalletType`).
2. Rồi `_reFormatUserData` (`TBL:1014-1022`) **xén bỏ ô thứ 4** và nối lại.
3. **Khung nền** (`BGS:2177-2193`, `_parseUserData` của lớp cha, chạy SAU bước 2): `_uenv = Number(pi.split(":")[4])` —
   tức ô thứ **5** của chuỗi gốc — rồi bắn `NO_LOBBY_MODE`. `BTDirector.js:742-745`: `isNoLobbyMode = (0 == uenv)`.

⇒ Dạng bắt buộc, **bảy ô**:

```
externalId : displayName : avatar : money : <bỏ đi> : uenv : walletType
     0           1           2        3        4        5         6
```

- Ô 4 bị xén, nội dung không quan trọng (407 để `"0"`), nhưng **không được để tiền ở đó**.
- 🔴 Ô 5 (`uenv`) phải là **`0`**. Thiếu nó thì `Number(undefined)` là `NaN`, `0 == NaN` sai ⇒ `isNoLobbyMode` false ⇒
  `BTSettingButton3932.js:49-50` lấy `contentLobby`, menu CÓ SẢNH, và người chơi **không có nút thoát bàn** (3932 không
  có sảnh bàn: `BTGameState3932.js:419-422`).
- Ô 6 là loại ví; `0` là ví chính.

⇒ Dạng sáu ô của 407 — `eid:name:avatar:money:0:` (`SicboFrames.PlayerInfo`) — **KHÔNG dùng lại được ở đây**: nó không
có `uenv`. Cùng bẫy với Rồng Hổ 3919 ([`HOP-DONG-RONG-HO-3919.md`](HOP-DONG-RONG-HO-3919.md) §4.3, chat 50 đo được trước và báo sang):
`grep -rl "_reFormatUserData" scripts/` cho đúng hai tệp, `T373/BTGameStateTable3919.js` và `TBL`, nên chỉ hai bundle này xén ô thứ 4.

`idx` trên khung người chơi là `"curIdx:lastIdx"` (`TBL:999-1005`), như 407.

---

## 7. Khung trạng thái bàn (`tsu` → `makeScriptGameState`, `W:975-1083`)

Ô: `gn`, `cps`, `cs`, `st`, `nt`, `svt`, `clt`, `tbds`, `ps`, `dr`, `md5`, `mxa`, `gr`, `er`, `lhr`.

🔴 **Không có `gb` ở đây.** Tụ Phú Quý chỉ đi trên khung NGƯỜI CHƠI và lúc vào bàn (mục 6, 10) — khớp với yêu cầu "gửi sau
COMMIT": khung bàn phát liên tục, khung người chơi phát sau khi đóng cược đã ghi xong.

### 7.1 `version` phải tăng ngặt, nếu không khung bị BỎ QUA

Chỉ **một** bộ nghe `tsu` chạy ở luồng bàn: bộ mà `TBL:971-988` `_waitForSwitchTableState` đăng ký mỗi lần vào pha. Nó
lấy khung khi `!(tableState && tableState.version >= khung.version)` **và** `khung.cs !== pha hiện tại`; ngược lại khung
rơi xuống đất, **không hoảng**. ⇒ một bộ đếm tăng dần cho cả bàn là đủ: `clock.NextVersion()`, như 407.

🔴 Nhưng khung đổi pha mà rơi thì đồng hồ 1 giây của mục 4.1 sẽ nổ ⇒ hoảng. Tăng ngặt là bắt buộc.

🔴 `TBL:350-367` `_listenTableUpdate` (hoảng khi `version` không mới) là **mã chết ở luồng bàn**: chỉ lớp sảnh
`BTGameState3932.js:964`, `:984` gọi nó, mà `TBL:226-244` phủ quyết đúng hai hàm đó và bỏ lời gọi. Đừng đọc nhầm nó
thành luật của ta.

🔴 Một `tsu` **cùng pha** không bao giờ được client dùng ở luồng bàn (`khung.cs !== e` chặn lại). Tiền cược trong pha đi
bằng `tbr` (mục 8), không bằng `tsu`.

### 7.2 `mxa` nâng trần cửa

`GS:339-342` `_isChangePayout` trả `tableState.mxa`, và `GS:307-320` `onEnterTableState` chỉ dựng lại bộ quản lý cửa khi
ván đổi **và** `_isChangePayout()` đúng. ⇒ **khung mở ván (cs 0) phải mang `mxa`**, nếu không trần mỗi cửa của ván trước
còn nguyên trong bộ nhớ client.

---

## 8. Khung cược bàn (`tbr` → `makeScriptOthersBetting`, `W:1202-1252`)

Ô: `tbds`, `psm`, `lbds`, `ps`.

`psm` là `externalId:money`, ngăn bằng `,` (`W:429-440` `_parseOtherUserBettingInfo`, nhân `tableAmountMultiplier`): số dư mới của người khác sau khi họ đặt.

🔴 `lbds` là **mảng các đối tượng**, mỗi đối tượng khoá theo id người chơi, giá trị `"gate:amount,gate:amount"`
(`W:1212-1240`) — khác hẳn `lbd` của 407 (mảng `{a: …}`).

### 8.1 🔴 Hai cái phanh của `tbr` (`TBL:368-394`)

1. `khung.gn != tableState.gn` ⇒ **`_gotoPanicMode("outDate GameNum")`**.
2. `tableBettingVersion && khung.version − tableBettingVersion > 1` ⇒ **`_gotoPanicMode("tbr outdate version")`**.

Bộ nghe này được `TBL:257-266` `listenGeneralEvents` đăng ký lại ở MỖI lần đổi pha — `onEnterState` của `tableFSM` là
`onEnterTableState` (`BTGameState3932.js:337`), và `TBL:245-256` xoá hết rồi đăng ký lại (lần đổi pha ĐẦU TIÊN sau khi
vào bàn bị bỏ qua vì `_isFirstLoadTable`).

`tableBettingVersion` về `null` mỗi lần vào pha cược (`TBL:198`, `:97`). ⇒ **bộ đếm RIÊNG của `tbr`, đặt lại 0 ở đầu mỗi
pha cược, cộng ĐÚNG 1 mỗi khung** — không dùng chung bộ đếm với `tsu`, vì một `tsu` chen giữa hai `tbr` sẽ làm `tbr` nhảy
2 và client hoảng. Đúng như 407 làm (`SicboNarrator.cs:215`, `:272`).

---

## 9. Khung danh sách người (`psu` → `makeScriptPlayerList`, `W:1330-1383`)

Ô: `le` (`{lps, jps, cps}`), `cs`, `ps`.

- `lps` — id người RỜI bàn, ngăn bằng `,`
- `jps` — người VÀO bàn, mỗi mục dạng `pi`
- `cps` — tổng số người

🔴 Khác 407: đây là **sai phân** (ai đi, ai đến), không phải danh sách đầy đủ.

---

## 10. Khung người chơi (`pse` khi có kết quả, `pfe` khi kết thúc → `makeScriptPlayerState`, `W:1384-1483`)

Ô: `pbds`, `ttbam`, `pwrs`, `pi`, `brs`, `gwrs`, `wam`, `prd`, `tbrs`, `dr`, `gb`, `key`, `keyI`, `keyR`, `gbw`, `rh`,
`owb`, `pdb`, `cs`, `st`, `nt`, `svt`, `clt`.

- `gb` + `gbw` ⇒ `_parseGateBonus` (`W:298-319`): từ đây client biết cửa nào được nâng và nâng lên bao nhiêu.
- Chỉ khi `cs === FINISH_STATE` client mới dựng bảng thắng thua (`W:1446-1472`), và chỉ ở đó mới đọc `brs`, `prd`,
  `tbrs`, `owb`, `pdb`.

---

## 11. Chat

- Nội dung `"<id>:::<text>"` (`W:1253-1280`, `W:1686-1699`) — như cả cc30.
- Lịch sử: `chat-history` với `listMessageChat` (`W:1281-1298`).
- Kênh: **`presence-<tableId>`**, không có hậu tố ngôn ngữ — `BTGameState3932.js:379-382` `isSupportFilterChatByLanguage()`
  trả `false` và `GS` KHÔNG phủ quyết nó, nên `TBL:160-163` không mở kênh thứ hai. (Rồng Hổ 3919 ngược lại: lớp cuối
  `T366/gameState3919.js:145-148` trả `true` ⇒ `presence-<tableId>-vi`. Đừng chép kênh của nó.)
- 🔴 **Số liệu chat đọc ở `CFG:181-187` `CHAT_CONFIG`, KHÔNG phải ở `BCFG:136-139`.** Hai nơi cùng khai, nhưng mọi chỗ
  dùng đều qua `getConfig().CHAT_CONFIG` (`ChatPopup3932.js:350`, `:355`, `:377`; `GameDirector3932.js:66`, `:68`):

  | | `CHAT_CONFIG` (dùng) | `BCFG` (không ai đọc) |
  |---|---:|---:|
  | Số biểu tượng `Emotion_1…n` | **14** | 20 |
  | Giãn cách giữa hai câu | **3 s** | 5 s |
  | Số câu giữ lại | **40** | 40 |
  | Số dư tối thiểu để chat | **20.000** (`MIN_CHAT`) | 20.000 |

- `CHAT_SUGGEST` của client (`BCFG:135`) là câu nhanh **của người chơi**; bot của ta không dùng (xem quy ước bot).

---

## 12. MD5

`md5 = MD5(key[0:keyI] + keyR + key[keyI:])` — `keyR` chèn vào GIỮA `key` ở vị trí `keyI` (`MD5:131-146`).
Ba ô `key`, `keyI`, `keyR` đi trên khung người chơi (`W:760-763`).

🔴 Bẫy: `scripts/T437/BTMD5_v23932.js` nối `keyR + key` không dấu phân cách và là mã **CHẾT** — `DIR:16` đòi `T445/MD53932`.

---

## 13. Chưa khảo sát / chưa chốt

Những chỗ dưới đây **chưa** đọc đủ để viết mã; đừng coi là đã chốt:

1. ~~`cbr` và mã lỗi nào làm client trả chip~~ — **ĐÃ CHỐT**: `BGS:1008-1012 _isBetFailError` liệt kê đúng **mười**
   mã — `0031`, `W2001`, `W2004`, `W2008`, `W2408`, `W2500`, `W29999`, `0101`, `0030`, `W2005`. Chỉ khi `ep` mang một
   trong mười mã đó, `TBL:461-486` mới gỡ lệnh khỏi `_bettingDetailsByCmdId` / `_mapPendingMapNumber` và trả chip
   (`bettingGateManager.checkBetFail`). 🔴 Mã **khác** mười mã này ⇒ lệnh nằm lại trong `_mapPendingMapNumber` tới hết
   ván: `remains` của mọi lệnh sau đều mang nó, và ví vẫn bị khoá (`setPauseWallet`). Máy chủ dùng `0031`, như Dragon.
   Hai mã riêng, đọc ở chỗ khác (`BGS:1299-1320`, nghe **một lần** lúc vào bàn): `0034` ⇒ client tự nối lại
   (`isHaveAutoReconnect` bị `GS` đè thành `true`), `0100` ⇒ hiện lỗi rồi thoát game. 🔴 Ở nhánh một-lần đó, ba mã
   `0101`, `0030`, `W2005` KHÔNG nằm trong danh sách loại trừ ⇒ nếu gửi chúng ngay lúc vào bàn thì client bắn
   `ERROR_EVENT`. Chỉ dùng `0031` cho cược bị từ chối.
2. ~~`gv` (phiên bản game)~~ — **ĐÃ CHỐT**: `"1.0.0"`, chuỗi client chỉ cất vào `gameDataStore.setBEVersion` và không
   so sánh với gì (`SicboSuperWire.GameVersion`).
3. ~~Hai hệ số tiền~~ — **ĐÃ CHỐT**: `GS:168-177` đè cả hai về 1, máy chủ không đổi được (mục 5).
4. ~~`tbrs` ở khung FINISH~~ — **ĐÃ CHỐT**: `W:1453` đọc nó bằng `parseTableBetBoxesAmount`, cùng hàm với `tbds`
   (`W:237-241`) ⇒ cùng dạng `gate:amount[:totalPlayers]`.
5. `pmo` của khung nối lại (mục 6.1): dạng `externalId:balance`, nhưng chưa thấy máy chủ nào gửi nó — để trống.
6. 🔴 `pdb` (`type:bonus:money`) và ô thứ ba của `brs` (`typeWin`): client KHÔNG có ngưỡng nào cho BIG_WIN / MEGA_WIN —
   `GameDefine3932.js:322-325` chỉ khai `{BIG_WIN: 1, MEGA_WIN: 2}` và `:514-533` `getSkinMainWinTable` đổi da nhãn
   thắng theo số đó. Ngưỡng là quyết định của MÁY CHỦ. Tạm: không gửi `pdb`, `typeWin` = 0 (da Lv1); hỏi chủ dự án
   trước khi chọn ngưỡng.

---

## 14. Khác với Tài Phú 407 và Dragon 2407 — bảng bẫy

| | 407 | 2407 Dragon | 3932 Super |
|---|---|---|---|
| Phương ngữ | tên ngắn | **khoá dài** | tên ngắn |
| Sảnh bàn | không | không | không |
| Tổng cược mỗi cửa | `tbd` | — | **`tbds`** |
| Cược của mình | `pbd` | — | **`pbds`** |
| Số người | `cp` | — | **`cps`** |
| Cửa thắng | `gwr` | — | **`gwrs`** |
| Ai thắng | `pwr` | — | **`pwrs`** |
| Tổng mình đặt | `ttb` | — | **`ttbam`** |
| Cược mới | `lbd` (mảng `{a}`) | — | **`lbds`** (mảng theo id người) |
| Danh sách người | đầy đủ | — | **sai phân `lps`/`jps`** |
| Ô thứ hai của cam kết | `keyS` | — | **`keyI`** |
| Tỉ lệ cửa | `gate\|1:rate` | — | **`gate:rate`** |
| Tiền trên dây | chia sẵn 100 | — | **xu nguyên** — `GS:168-177` đè cả hai hệ số về 1 (§5) |
| `gb` nghĩa là | Thiềm Thừ `gate:multiplier` | không có | **Tụ Phú Quý, danh sách bốn số** |
| Ô `pi` | sáu ô, không `uenv` | sáu ô | 🔴 **bảy ô, `uenv` = 0 ở ô 5** (§6.2) |

---

## 15. Ghế ảo, khách ảo, chat ảo, bảng xếp hạng ảo

Phiếu đòi bàn **đông**. Lớp khách ảo là lớp chung của nhà (`SicboCrowd`, `SicboVirtualTable`, `SicboVirtualPlan`,
`SicboBotChatter`, `SicboVirtualTop`) — Super chỉ cắm vào, không viết lại:

- **Hàng ghế**: `SicboSuperWire.SeatCount` = 7. `W:329-345 _setupPlayerList` xếp người đang xem vào ghế 1, còn lại
  2, 3, … theo thứ tự đến; nhà gửi bảy người giàu nhất (người thật trước).
- **Số người ở bàn** (`cps`) và **danh sách** (`action/3932/getTablePlayers`, 15 một trang): người thật + khách ảo
  + khán giả.
- **Bật/tắt**: `Sicbo__Super__Bots__Enabled` ở `deploy/compose.portal.yml` (chỉ gamehost đọc). Mọi con số nằm ở hàng
  `game_id = 3407` của bảng cài đặt bot, do **V1010** tạo: 9 tên ghế giữ 6 phút, 60 khách đứng giữ 6 phút, 92 % đặt
  cược một ván, đỉnh 100, chat 600 câu/giờ với 20 ‰ biểu tượng, giữ 40 câu, **không tip**, 20 người trên bảng xếp
  hạng ngày, người dẫn đầu kết thúc 60–200 triệu.
- Kho tên chung đang ở khoảng 0,43 trên trần 0,5 (lead, 2026-12-28) nên hàng này xin **ít nhất có thể**:
  9 × 20 ÷ 6 + 60 × 20 ÷ 6 = **230** tên trên 24.750, tức 0,0093 — bằng 56 % phần của Dragon (407,3).
- **Chat của bot** theo quy ước chung: gõ như người thật, không dùng `CHAT_SUGGEST` của client (§11).
- **Tiền của khách ảo không bao giờ vào sổ**: chỉ hiện ở `tbds` / `lbds` / `psm` / `pwrs`, không có bút toán, không có
  hàng cược. Đây là quy ước "Ảo toàn bộ" của chủ dự án (2026-10-13).
