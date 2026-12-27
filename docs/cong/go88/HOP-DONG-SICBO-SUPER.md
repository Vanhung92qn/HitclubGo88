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

🔴 Khác Dragon: 3932 có `getStatisticHistory` và **không** gọi `history/update-settings`.

---

## 4. Trạng thái ván

`DEF:8-15` `MAP_GAME_STATE`: `INIT 0`, `BETTING 1`, `END_BETTING 2`, `RESULT 3`, `FINISH 4`, `SQUEEZE 5`.

🔴 **Máy chủ chỉ gửi 0…4.** Trạng thái 5 không bao giờ đi trên dây: client tự đổi sang nó khi NGƯỜI CHƠI bật pha bóp
(`DIR:143-144`, công tắc cục bộ `DS:8,15-19`). Chi tiết: `THIET-KE-SICBO-SUPER.md` §6.

Mọi khung mang trạng thái đi kèm bốn mốc thời gian, luôn đi cùng nhau (`W:346-371` `_makeScriptChangeState`):
`cs` (trạng thái), `st` (mốc bắt đầu), `nt` (mốc kết thúc), `svt` (giờ máy chủ), `clt` (giờ client gửi lên).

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

⇒ **Đặt cả hai hệ số = 1 và gửi xu nguyên.** Không có chỗ nào trong client đòi hệ số khác 1; làm thế thì mọi số trên dây
là xu thật, không có phép chia nào để sai số. Phải kiểm bằng e2e trước khi chốt (mục 13).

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

🔴 **Không có `gb` ở đây.** Tụ Phú Quý chỉ đi trên khung NGƯỜI CHƠI và lúc vào bàn (mục 6, 9) — khớp với yêu cầu "gửi sau
COMMIT": khung bàn phát liên tục, khung người chơi phát sau khi đóng cược đã ghi xong.

---

## 8. Khung cược bàn (`tbr` → `makeScriptOthersBetting`, `W:1202-1252`)

Ô: `tbds`, `psm`, `lbds`, `ps`.

`psm` là `externalId:money`, ngăn bằng `,` (`W:429-440` `_parseOtherUserBettingInfo`, nhân `tableAmountMultiplier`): số dư mới của người khác sau khi họ đặt.

🔴 `lbds` là **mảng các đối tượng**, mỗi đối tượng khoá theo id người chơi, giá trị `"gate:amount,gate:amount"`
(`W:1212-1240`) — khác hẳn `lbd` của 407 (mảng `{a: …}`).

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
- `CHAT_SUGGEST` của client (`CFG:44-50`) là câu nhanh **của người chơi**; bot của ta không dùng (xem quy ước bot).

---

## 12. MD5

`md5 = MD5(key[0:keyI] + keyR + key[keyI:])` — `keyR` chèn vào GIỮA `key` ở vị trí `keyI` (`MD5:131-146`).
Ba ô `key`, `keyI`, `keyR` đi trên khung người chơi (`W:760-763`).

🔴 Bẫy: `scripts/T437/BTMD5_v23932.js` nối `keyR + key` không dấu phân cách và là mã **CHẾT** — `DIR:16` đòi `T445/MD53932`.

---

## 13. Chưa khảo sát / chưa chốt

Những chỗ dưới đây **chưa** đọc đủ để viết mã; đừng coi là đã chốt:

1. `cbr` (kết quả một lệnh cược) và `makeScriptFailBetting` — mã lỗi nào làm client trả chip.
2. `gv` (phiên bản game) — máy chủ gửi gì.
3. Hai hệ số tiền: mục 5 đề nghị đặt 1; phải e2e xác nhận trước khi chốt.
4. `tbrs` ở khung FINISH — dạng giống `tbds` nhưng chưa dẫn được dòng.
5. `pmo` của khung nối lại (mục 6.1): dạng `externalId:balance`, nhưng chưa thấy máy chủ nào gửi nó — để trống.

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
| Tiền trên dây | chia sẵn 100 | — | **hệ số do máy chủ khai** |
| `gb` nghĩa là | Thiềm Thừ `gate:multiplier` | không có | **Tụ Phú Quý, danh sách bốn số** |
| Ô `pi` | sáu ô, không `uenv` | sáu ô | 🔴 **bảy ô, `uenv` = 0 ở ô 5** (§6.2) |
