# Khảo sát nhóm Ktek (Go88, Hitclub): 14 slot + 4 game bàn

Ngày: 2026-12-27 · Trạng thái: HỒ SƠ NỀN — nhóm game Ktek còn trống trên sảnh hai cổng nói dây gì, trùng Sunwin tới đâu, và
dựng theo thứ tự nào. Bước 1 của phiếu chat 35 đợt 4; hợp đồng dây từng game viết sau, khi tới lượt game đó.

**Đã dựng từ hồ sơ này:** The Witcher 9985 (mã chuẩn 620, biến thể A) — [`HOP-DONG-WITCHER.md`](HOP-DONG-WITCHER.md),
[`THIET-KE-SLOT-WITCHER.md`](THIET-KE-SLOT-WITCHER.md). Nó dựng lại ngăn xếp slot cc30 dùng chung, nên 13 slot còn lại chỉ
còn phần riêng của bản (luật, khung, khoá quỹ).

Mục lục: 1 Phạm vi, nguồn, ký hiệu · 2 Dây chung · 3 Ba biến thể của dây slot · 4 Dây game bàn · 5 Trùng Sunwin ·
6 Mỗi game một dòng · 7 Phần chung làm một lần · 8 Đề xuất thứ tự và mã chuẩn · 9 Việc phải hỏi · 10 Câu chưa rõ

## 1. Phạm vi, nguồn, ký hiệu

**Phạm vi:** 18 ô sảnh của nhà cung cấp Ktek chưa có server. Ngoài phạm vi: Xì Dách `ktc_7994` (mã chuẩn 2422, ĐÃ XÂY —
[`HOP-DONG-XI-DACH.md`](HOP-DONG-XI-DACH.md)), Bắn Cá `ktf_1999` (2400, ĐÃ XÂY), Bầu Cua Mini `ktmn_5998` (chat 22),
`kts_9967` Thần Xà (không có bundle, `gameremove` ẩn).

**Nguồn** (HEAD lúc đọc: repo `1f74e7e85`; client Hitclub `C:\Hitclubgo88\Client\hitclub`, Go88 `C:\Hitclubgo88\Client\go88-m1`,
chỉ đọc). Đường dẫn client tính từ `assets/`, đường dẫn server từ `backend/src/`.

🔴 **Thư viện Ktek dùng chung nằm cùng số `T###` ở hai cổng và trùng từng byte** (`cmp`, 2026-12-27): `scripts/T215/slotlib.js`,
`scripts/T320/MsgKeyMapping.js`, `scripts/T321/gameStateSlot.js`, `scripts/T310/Director.js`, `scripts/T240/game-network.js`,
`scripts/T241/globalNetworkV3.js`, `scripts/T412/gameState3998.js`. Bundle game cũng trùng (`diff -rq`, bỏ `.meta`); hai chỗ lệch
duy nhất là vô hại: `_bundle/GameBundleConfig.ts` thừa một dòng `"TestEditbox"` ở Hitclub, và thư mục autoatlas của 3919 tên
`Sprites/_8` (Hitclub) ↔ `Sprites/_7` (Go88). ⇒ **Một dây cho cả hai cổng**, nên tệp này dẫn một đường dẫn dùng chung cho cả hai.

Viết tắt:

| Viết tắt | Tệp |
|---|---|
| GSS | `scripts/T321/gameStateSlot.js` — máy trạng thái mạng của slot đời cũ |
| MKM | `scripts/T320/MsgKeyMapping.js` — bảng khoá, dùng cả hai chiều |
| SL | `scripts/T215/slotlib.js` — thư viện slot v3 (10.050 dòng) |
| DIR | `scripts/T310/Director.js` — đạo diễn chung của slot đời cũ |
| GNV3 | `scripts/T241/globalNetworkV3.js` (+ `T240/globalNetwork.js`, một thể hiện của nó) |
| GN | `scripts/T240/game-network.js` — vận chuyển (socket.io v2, XOR, `q52`) |
| GS98 | `scripts/T412/gameState3998.js` — máy trạng thái mạng của game bàn |
| KEH | `scripts/T021/KtekEventHandler.ts` — cầu nối sảnh ↔ bundle Ktek |
| GBC | `scripts/_bundle/GameBundleConfig.ts` — cảnh → bundle |
| HDSC | [`../../HOP-DONG-SLOT-CC30.md`](../../HOP-DONG-SLOT-CC30.md) — họ slot cc30 Sunwin ("mitek") |

Ký hiệu: không đánh dấu = người lập đã mở đúng dòng đó ngày 2026-12-27 · **[SUY]** = rút từ mã đã đọc, chưa chạy thử.

## 2. Dây chung — cùng một cửa cc30 với Xì Dách 7994

**Câu hỏi 1 của phiếu: có.** Mọi game Ktek ở đây — slot đời cũ, slot v3, bốn game bàn — đi qua đúng cửa mà 7994 đang dùng.
Chứng cứ: cả ba ngăn xếp đều lấy `globalNetwork`, là một thể hiện của GNV3 (`T240/globalNetwork.js:6`), và GNV3 gọi
`MessageManager.initSocket` của GN với `urlVerifyToken: "auth/token/login"` (GNV3:37), `SOCKET_URL` / `API_URL` của
`/app-config.json` (GNV3:22-23) và `ServiceRest.getInstance("cc")` (GNV3:9). Slot v3 lấy cùng GN qua `globalThis.GameNetwork`
(`scripts/T288/GameInit.ts:15`), slot đời cũ qua GSS:35, game bàn qua GS98:37.

Vì vậy phần vận chuyển **không phải làm lại**: phong bì `{id, v:"v4", da:{ev, ch, svt, sid, eid, da}}` XOR khoá
`socket-info.sId.substring(9,13)` (GN:1885, :2066), khung lên qua sự kiện `"q52"` (GN:2083), ack theo `messageId`, chống trùng
theo `eventId` — [`HOP-DONG-XI-DACH.md`](HOP-DONG-XI-DACH.md) §1 tả đủ, cổng `Platform.GameHost/Games/Cc30/**` đã làm.

Ba tên khung xuống được GN tự đổi (GN:376-380): `jgr`→`client-join-game-result`, `sud`→`state-updated`, `spu`→`state-pushed`,
`erp`→`error-pushed`, `mep`→`message-pushed`. Tên khác đi nguyên (`multi-state-pushed`, `client-join-table-result`,
`client-leave-table-result`, `jud`).

Phía cổng, thêm một game Ktek chạm bốn chỗ ngoài mã game: `WireDialects.GamesOf(WireDialect.SimmsJson)` (cửa chỉ phục vụ game
của cổng — `Platform.GameHost/Realtime/Dialects/SimmsJsonCc30Dialect.cs:19, 23`), một `ICc30Game` đăng ký vào DI, công tắc game,
và — chỉ khi game gọi REST đường dẫn mới — một dòng `@genbKtekRest` ở `deploy/portal/Caddyfile:209` (hôm nay chỉ liệt kê
`/auth/token/login /history/getUserHistory /action/7994/*`).

**Bắn Cá không đi cửa này**: nó mở `new WebSocket(IPMaster1)` thô (`subgames/ktek_fish_1999/scripts/T236/gfNetworkParser.js:305`),
xem [`HOP-DONG-BAN-CA.md`](HOP-DONG-BAN-CA.md). Trong hai game Ktek đã chạy, chỉ 7994 là mẫu của nhóm này.

**Cầu nối sảnh** (KEH): bundle gọi `sendToUs("clear_cache", {scene})` để sảnh xoá bản tải về, và `setJoinRoomData` cho lời mời
bàn. Không có khung tiền nào đi qua đây — server không phải biết tới nó.

## 3. Ba biến thể của dây slot

14 slot chia làm hai ngăn xếp, và — điểm quan trọng nhất của khảo sát này — **ba biến thể dây**, không phải một.

### 3.1 Tập lệnh (giống nhau ở cả hai ngăn xếp)

Lên: `client-join-game-request`, `client-normal-spin-request`, `client-free-spin-request`, `client-free-spin-option-request`,
`client-mini-game-request`, `client-respin-request`, `client-gamble-spin-request`, `client-lightning-spin-request`,
`client-powerup-spin-request`, `glt`, và bảy lệnh chơi thử `…-trial-request` (GSS:301-316 bảng rút gọn; SL:7489-7503 bảng y hệt).
Tên rút gọn: `jg`, `ng`, `fg`, `fo`, `mg`, `rg`, `gg`, `lng`, `ngt`, `fgt`, `mgt`, `fot`, `rgt`, `lgt`, `lngt`.

Mã lệnh đi **trong thân**, do client sinh uuid, tên ô là `commandId` hoặc `cId` tuỳ biến thể (GN:284; GSS:332; SL:8544).
`maxConcurrentCommand = 1` ở cả hai (GSS:332, SL:8544) — khác Sunwin, chỗ đó là 3 (HDSC §2.1).

Bảng mã lỗi đầy đủ ở SL:319-382 (`0001` hết tiền, `0007` không có phiên, `0014` không có cửa miễn phí, `0029` bảo trì,
`0036` hết respin…) — trùng bảng HDSC đã tả.

### 3.2 Biến thể A — slot đời cũ, tham số DÀI (7 game: 9991, 9985, 9987, 9988, 9998, 9999, 9968)

`USE_SHORT_PARAM` không khai trong Config của bảy game này ⇒ `undefined` ⇒ GSS đi nhánh dài (DIR:244 truyền xuống GSS:325, :339):

- tên lệnh **nguyên** (`client-normal-spin-request`), khoá thân **nguyên** (`token`, `serviceId`, `commandId`, `betId`);
- khung xuống **lồng dưới `serviceId`**: client đọc `data[serviceId].data` (GSS:1173, :1182), không đọc `data` thẳng.

🔴 Đây là biến thể **họ slot cc30 Sunwin KHÔNG có** — mười bản mitek đều rút gọn (HDSC §2.1). Phải viết thêm.

### 3.3 Biến thể B — slot đời cũ, tham số NGẮN (3 game: 9831, 9848, 9906)

Ba Config khai `USE_SHORT_PARAM: true` (`subgames/ktek_slot_9831/scripts/T578/Config9831.js:131`,
`…/ktek_slot_9848/scripts/T565/Config9848.js:202`, `…/ktek_slot_9906/scripts/T544/Config9906.js:146`) ⇒ GSS:948-949 đổi cả tên
lệnh lẫn khoá, khung xuống **không lồng** (GSS:1182).

Khoá rút gọn lấy từ MKM — 🔴 **MKM gộp cả hai chiều vào một bảng**: ngoài 133 mục ngắn→dài để đọc, nó có mục dài→ngắn để gửi
`serviceId`→`sId` (MKM:255), `commandId`→`cId` (:258), `token`→`tkn` (:261), `betId`→`bId` (:264), `betLines`→`bLn` (:267),
`openCell`→`cOp` (:270), `option`→`opt` (:273), `code`→`c` (:348). Hai tập khoá rời nhau nên một bảng chạy được cả hai chiều.
⇒ **Đúng bằng dây mitek của Sunwin** (`Platform.Protocol/Slots/Cc30SlotWire.cs` ở `17a58ee9b~1`).

### 3.4 Biến thể C — slot v3 (4 game: 9697, 9710, 9775, 9809)

Ngăn xếp `slotlib` + khung module TypeScript ở `scripts/T258`–`T309` (`T309/SlotModuleExport.ts` gom 192 dòng export).
Vào mạng qua `GameInit.ts:130-135` → `eno.connectNetwork.loginScene` → `Game.initNetwork` (SL:9286-9310).

🔴 **`useShortParam: true` ghi cứng** (SL:9296) ⇒ mọi slot v3 nói đúng biến thể B. Chỉ khác chỗ nhỏ: `jackpot-updated` của
GSS thì slotlib đọc thẳng tên `jud` (SL:7909, :8117).

### 3.5 REST của slot

`history/getHistoryUserSpinSummary` và `history/getHistoryUserSpinDetails` (SL:3169), `history/getHistoryUserSpins` (SL:3587),
`jackpothistory/slot` (SL:6954; `scripts/T244/JackpotHistory.js:32`, tiền tố `kts_`), `history/update-settings`
(`scripts/T307/DeleteBetHistoryModule.ts:119`). Không cái nào nằm trong dòng `@genbKtekRest` hôm nay.

### 3.6 Khung thật của server cũ — nằm sẵn trong bundle

🔴 **Mỗi game có tệp `TutorialData*.json` là bản ghi khung THẬT của server Ktek** (như `TDATA` của Na Tra, HDSC):
`subgames/ktek_slotv3_9697/_frompack/9697_TutorialData.json` mở đầu bằng `{"9697":{"data":{"fg":6,"ss":1,"grp":"3","id":…,
"sId":"9697","cId":"9697---…","v":1,"s":1,"bId":"70","fRe":6,"fta":6,"isF":"F","isT":"F","bt":…,"mx":[20 ô],"fm":"1","nm":2,
"rt":…,"wallet":[…]}}}`. Có đủ cho **cả 14 slot** (9775 có `TutorialData9775_VND.json` và `_USD.json`, 9809 có `9809_Tutorial_VND.json`; riêng 9985
dùng tên `TutorialDataSpin9985.json`). Đây là đặc tả sống của khung xuống — dựng game nào thì đọc tệp của game đó trước.

## 4. Dây game bàn (3997, 3998, 3932, 3919)

🔴 **Sửa 2026-12-27 (phiếu 37), rồi sửa lại 2026-12-28 (phiếu 43).** Mục này trước đây nói cả bốn game bàn dùng
chung tập lệnh khoá dài của 7994 — sai, vì chỉ đo trên 3998. Bản sửa của phiếu 37 thì nói ba game kia **đều** nói tên
ngắn — cũng sai cho 3997. Đo lại từng máy trạng thái:

| Game | Máy trạng thái | Bảng đè tên | Khung |
|---|---|---|---|
| **3998** Sicbo Dragon | `scripts/T412/gameState3998.js` (riêng, 1.701 dòng) | — | **khoá dài** |
| **3997** Baccarat | `scripts/T346/gameState3997.js:63` → `scripts/T129/GameStateBacarat.js:78` → `scripts/T181/BTGameState.js` | **rỗng** (`BTGameState.js:359-362` trả `{}`) | 🔴 **khoá dài** — tên gốc của `scripts/T182/BTKeyMapping.js` |
| 3932 Sicbo Super | `scripts/T418/BTGameState3932.js:45` dùng `scripts/T419/BTKeyMapping3932.js` | có | **tên ngắn** |
| 3919 Rồng Hổ | `scripts/T366/gameState3919.js:82-84` dùng `scripts/T374/BTKeyMapping3919.js` | có | **tên ngắn** (`nlr`, `tsu`, `tbr`, `psu`, `cbr`, `pse`, `jgs`, :11-44) |

🔴 **3997 nói khoá dài như 3998.** Bảng đè của nó rỗng, nên `getKeyMapping` (`BTGameState.js:344-346`) trả về chính
tên gốc: `client-join-game-result`, `state-updated`, `multi-state-pushed`, `error-pushed`,
`client-leave-game-result`. Bộ tên ngắn `ep` / `mst` / `lg` chỉ sinh ra ở `scripts/T181/BTGameStateTable.js:84-92`,
mà 3997 **không** kế thừa — bản Sunwin thì có
(`C:\Sunwin\Client\assets\cc30-bacc-kimtai-3971/_restored_scripts/r000/GameState3971.ts:11` nhập `BTGameStateTable`).
Nên 3997 khác 3971 **đúng ba tên** đó, và dùng lại nguyên `Platform.Protocol/Cc30/KtekTableWire.cs`.
Chi tiết: [`HOP-DONG-BACCARAT-3997.md`](HOP-DONG-BACCARAT-3997.md) §2.

Bộ khung ngắn của Sunwin (`Cc30Wire.cs:47-55`) vẫn **dùng lại được** cho 3932 và 3919 — không xoá nó. Ba khác biệt
đã đo ở 3932 so với `Cc30Wire`: `pfe` → `player-finish-event`, `mst` → `multi-state-pushed`, `ep` → `error-pushed`
(`scripts/T419/BTKeyMapping3932.js`).

### 4.1 Khoá dài — chỉ 3998

| Chiều | Tên | Nguồn |
|---|---|---|
| Lên | `client-join-game-request`, `client-join-table-request`, `client-join-table-with-id-request`, `client-join-table-with-password-request`, `client-quick-join-table-request`, `client-create-table-request`, `client-leave-table-request`, `client-betting-request`, `chat-message`, `get-chat-history`, `glt` | GS98 (liệt kê bằng `grep 'event: "'`); `glt` ở :935; cược ở `scripts/T410/Config3998.js:31` |
| Xuống | `client-join-game-result`, `join-game-denied`, `client-join-table-result`, `client-leave-table-result`, `client-leave-game-result`, `state-updated`, `multi-state-pushed`, `error-pushed`, `chat-message`, `chat-history`, `chat-outdate`, `"1"` | GS98 |

Khoá **dài** cả hai chiều (`new CommandManager(serviceId, 1)` không truyền tên ô ⇒ mặc định `commandId`, GS98:55 + GN:246-249).
Tầng dùng chung của các game bàn Ktek nay ở `Platform.Protocol/Cc30/KtekTableWire.cs` (phiếu 37): tên khung, ba kênh,
khuôn mã bàn và các khung. Khung xuống của 7994 (`XiDachAutoDrawTo21Frames.cs`) đọc từ đó.

🔴 **Ba hình dạng khác nhau, sai một cái là hỏng im lặng** — đo ở 3998:
`state-updated` **lồng** (`data[khoá].data`, GS98:423, 546, 766); `client-join-game-result`, `client-join-table-result`,
`multi-state-pushed` thì **phẳng** (GS98:348, 1096, 836). Và khung của chính người chơi gọi bàn bằng `tbId` trong trả lời
`glt` (GS98:837) nhưng bằng `extendData.tableId` lúc vào game (GS98:350). Chi tiết:
[`HOP-DONG-SICBO-DRAGON.md`](HOP-DONG-SICBO-DRAGON.md) §3.

🔴 **Bốn game bàn đều KHÔNG có sảnh bàn: vào game là ngồi bàn, thoát là về sảnh của cổng.** `isLobbyMode()` trả cứng `false` ở 3998
(`scripts/T412/gameState3998.js:1026-1029`), 3932 (`scripts/T418/BTGameState3932.js:419-422`) và 3919
(`scripts/T373/BTGameState3919.js:419-422`); cảnh của 3997 không có node phòng nào, chỉ có menu `settingNoLobby`. Ở 3998 mã của màn
phòng vẫn còn (danh sách `tlc`/`tl`, `Director3998.js:1054-1091`) nhưng cảnh vẽ nó ở độ mờ 0, nên trả danh sách bàn thì người chơi chỉ
thấy nền trống. Trả lời vào game phải mang bàn, và trả lời lệnh rời phải là khung rời GAME (`client-leave-game-result`; tên ngắn `lg`).

**Bảng trả do server đẩy xuống**, không ghi cứng trong client: `UPDATE_GATE_RATE`, `UPDATE_GATE_EXTRA_RATE`,
`UPDATE_PAYOUT_VERSION`, `UPDATE_MAX_BET` (`scripts/T410/Config3998.js:127-130`) — giống Baccarat Kim Tài
(`Games.Baccarat/Paytable.cs:6` dẫn `DynamicPayout3971.ts`), nên tỉ lệ là của chủ dự án đặt, không phải đọc ra từ client.

REST: `history/getStatisticHistory`, `history/getLastResult`, `history/getUserHistory`, `jackpothistory/rng`
(`scripts/T187/BTBaseConfig.js:157-162`), `action/<gid>/getTopWinnersInfo`; các popup gửi `gameId: "ktrng_" + GAME_ID`
(vd. `scripts/T414/MatchHistoryContoller3998.js:144`).

## 5. Trùng Sunwin — trả lời §8 của [`../DOI-CHIEU-NHA-CUNG-CAP.md`](../DOI-CHIEU-NHA-CUNG-CAP.md)

§8 để ngỏ "slot / RNG Ktek có thể trùng cc30 của Sunwin [SUY]". Kết luận: **dây trùng, bộ game không trùng một con nào.**

### 5.1 Không game nào trùng số

Sunwin có 21 bundle cc30 (`C:\Sunwin\Client\assets\cc30-*`): 3971, 3979, 3959, 3995, 3966, 3985, 7985, 7992, 7993, 1993, 9738,
9756, 9765, 9780, 9801, 9812, 9929, 9932, 9947, 9948. Không số nào nằm trong 18 ô ở đây. ⇒ Mỗi game vẫn là **luật mới**; chỉ
khung và lớp tiền chép được.

### 5.2 Game bàn — ba trong bốn chép được gần trọn

| Game ở đây | Bản Sunwin | Cửa | Kết luận |
|---|---|---|---|
| **Sicbo Dragon 3998** | Sicbo Tài Phú 3979 (mã chuẩn 407) | 52 cửa, cùng thứ tự | 🟢 **Trùng bảng cửa**. `scripts/T410/Config3998.js` `MAP_GATE_NAME` và `MAP_MAX_BET_GATE_NAME` đều đúng 52 mục, nhóm 1–2 chẵn/lẻ, 3–4 tài/xỉu, 5–10 đôi, 11 bất kỳ, 12–17 bộ ba, 18–32 cặp số, 33–38 một mặt, 39–52 tổng 4–17 — đúng `Games.Sicbo/Gate.cs:68-110` (`Count = 52`, :42). Chép `Games.Sicbo` rồi chỉ sửa bảng trả và lịch ván |
| **Sicbo Super 3932** | như trên | 52 cửa, **tên trùng từng chữ** | 🟢 `subgames/ktek_rng_3932/scripts/T439/GameDefine3932.js` `MAP_BET_BOX` liệt kê `Chan, Le, Tai, Xiu, one-oneDice…six-sixDice, anyThree, one-one-oneDice…, one-twoDice…` — đúng chuỗi mà `Games.Sicbo/Gate.cs:68` trích từ `Config3979.ts:420-473`. Bản thứ hai của cùng họ |
| **Baccarat 3997** | Baccarat Kim Tài 3971 (mã chuẩn 420) | 5 cửa, **đánh số khác** | 🟡 Cùng năm cửa punto banco, khác thứ tự: 3997 là `1 condoi, 2 con, 3 hoa, 4 cai, 5 caidoi` + `6 DealerBox` không cược (`subgames/ktek_rng_3997/scripts/T345/Config3997.js:145-168`, `MAP_BET_BOX_ID [1,2,3,4,5]`); 3971 là `1 Player, 2 Banker, 3 Tie, 4 PlayerPair, 5 BankerPair` (`C:\Sunwin\Client\assets\cc30-bacc-kimtai-3971/_restored_scripts/r000/Config3971.ts:55-61, 239-245`). Chép `Games.Baccarat` (bài, coup, giày, tableau) và **viết lại `Gate.cs`** theo số của 3997 |
| **Rồng Hổ 3919** | Rồng Hổ 507 (cửa Dual, không cc30) | 19 cửa ⊃ 7 cửa | 🟠 `scripts/T367/GameDefine3919.js:18-38` có `1 dragon, 2 tiger, 3 tie, 4 dragon_black, 5 dragon_red, 6 tiger_black, 7 tiger_red, 8-11 hi/lo hai bên, 12-19 bốn chất hai bên`. `Games.RongHo/Gate.cs:8-29` chỉ 7 cửa và **xếp khác** (4 DragonBlack, 5 TigerBlack, 6 DragonRed, 7 TigerRed). Chép so bài / coup / giày, **viết mới cả bảng cửa và bảng trả** |

### 5.3 Slot — khung chép được, luật thì không

Mười bản slot cc30 của Sunwin đã bị **gói dọn 2C gỡ khỏi dòng này** (commit `17a58ee9b`, V732, 2026-12-17: 80.510 dòng xoá).
Giữ lại: luật thuần Na Tra (`Games.Slots/NaTra`), lõi họ `Games.Slots/Cc30`, bộ đọc hũ sảnh, **và mọi bảng dữ liệu** (migration
`20261106150000_Cc30Slot`, `…151000_Cc30SlotCompaction`, `…152000_Cc30SlotAdmin` vẫn ở trong cây ⇒ bảng đã có trên production).

Lõi `Games.Slots/Cc30/Cc30Slot.cs:7-27` khai đúng năm lệnh mà client ở đây gửi (`ng`, `fo`, `fg`, `mg`, `rg`), cộng
`Cc30SlotLevers` (lệnh admin + auto thua) và `CoinBet`, `Jackpots`, `Ways`. ⇒ **Lõi dùng lại được nguyên**.

Phần đã gỡ, lấy lại từ `17a58ee9b~1` (≈3.300 dòng đã chạy thật):

| Tệp | Dòng | Việc |
|---|---|---|
| `Platform.Protocol/Slots/Cc30SlotWire.cs` | 99 | tên lệnh, khoá, mã lỗi, kênh hũ `presence-<sid>-jackpot` |
| `Platform.GameHost/Games/Slots/Cc30/Cc30SlotGame.cs` | 426 | `ICc30Game` của một bản slot |
| `…/Cc30SlotHosting.cs` · `…/Cc30SlotsModule.cs` | 237 · 13 | đăng ký DI |
| `…/Cc30SlotRest.cs` | 218 | REST lịch sử + lịch sử hũ |
| `…/Cc30SlotTrial.cs` | 204 | phiên chơi thử |
| `…/ICc30SlotFrames.cs` | 78 | khung của từng bản |
| `Platform.Infrastructure/Games/Slots/Cc30/Cc30SlotSessionStore.cs` | 908 | sổ phiên chơi, ký quỹ, hũ |
| `…/Cc30SlotHistoryStore.cs` · `…/Cc30SlotRecords.cs` | 205 · 100 | đọc lịch sử |
| `Platform.Infrastructure/Backoffice/Cc30SlotAdmin.cs` | 170 | lệnh admin |
| `Platform.Admin/AdminCc30SlotEndpoints.cs` · `web/src/Cc30SlotPanel.tsx` | 161 · 487 | trang quản trị |

Loại sổ cái còn nguyên số: `AccountKind.Cc30SlotJackpot = 67` (`Platform.Core/Ledger/LedgerPrimitives.cs:71`),
`ReferenceKind.Cc30SlotSession = 25` (:230) — V732 đã đẩy hai số này vào `RetiredKinds`, phải gỡ ra khi dựng lại.

`Cc30SlotWire.cs` ghi rõ nó phục vụ **cả hai ngăn xếp** của họ ("both stacks of the family read… slotlib reads `jud` only")
⇒ phủ biến thể B và C ở §3. Biến thể A (bảy slot khoá dài, khung lồng dưới `serviceId`) là phần **phải viết thêm**.

## 6. Mỗi game một dòng

Cột "dòng client" là số dòng `.js`/`.ts` trong `scripts/` của bundle — thước đo độ lớn phần hiển thị, không phải công server.
Cột "độ lớn" ước theo số chế độ chơi và cơ chế bánh. Ảnh luật: số tệp `.png` trong thư mục Info/Help của bundle.
Cột "Trả" ghi đúng hai khoá cấu hình: `PAY_LINE_ALLWAYS` (ghi "mọi hướng" khi `true`) và **PLL** = `PAY_LINE_LENGTH`.
PLL **không phải** số hướng thắng: nó là số đường cược — số chia để ra mệnh giá mỗi đường (`T322/Bet.js:171-172`) và số ô
trong bảng chọn đường (`T323/BetLineSelection.js:71`). Số hướng thắng thật do `TABLE_FORMAT` và máy chủ quyết.

### 6.1 Slot đời cũ, tham số dài (biến thể A)

| Game | Ô sảnh | Cảnh | Bánh × hàng | Trả | Mức cược | Hũ | Chế độ ngoài quay thường | Dòng client | Ảnh luật | Độ lớn |
|---|---|---|---|---|---|---|---|---|---|---|
| Kho Báu Tứ Linh | `kts_9991` | `g9991` | 5 × 3 | mọi hướng · PLL 50 | `BET_IDS "10…80"`, `STEPS 8/18/38/68/88`, cược thêm | GRAND·MINI·MINOR·MAJOR, `TL_JP_` | miễn phí, chọn lượt miễn phí, mini pick, **TopUp**, bát vàng chọn hũ | 9.273 | 5 | **lớn** |
| The Witcher | `kts_9985` | `g9985` | 5 × 3 | mọi hướng · PLL 40 | `"10…50"` | GRAND, `TWITCHER_JP_GRAND` | miễn phí | 5.464 | 10 | **nhỏ** |
| Ăn Khế Trả Vàng | `kts_9998` | `g9998b` | 5 × 3 | mọi hướng · PLL 250 | `"10-30-50-70-90"` | Mini·Minor·Major·Grand, `AKTV_JP_<n>_GRAND` | miễn phí (có chọn cửa), mini pick | 7.008 | 13 | vừa |
| Sơn Tinh Thuỷ Tinh | `kts_9999` | `g9999b` | 5 × 3 | PLL 20 | `"10…50"`, `STEPS 100…1000` | GRAND, `STTT_JACKPOT_<n>` | miễn phí, mini pick (có intro bonus) | 5.621 | 8 | vừa |
| Ngũ Long (5 Dragon) | `kts_9987` | `g9987` | 5 × 3 | mọi hướng · PLL 50 | `"10…50"`, `STEPS 1/2/4/6/10` | GRAND·MAJOR, `FDRAGON_JP_<n>_GRAND` | miễn phí, chọn lượt miễn phí, wild tự do, JackpotGameMode | 7.402 | 16 | vừa |
| Cung Hỷ Phát Tài | `kts_9968` | `g9968` | 5 × 3 | PLL 50 | `STEPS 100…1000` | GRAND·MINI·MINOR·MAJOR, `FTGONG_JP_<n>_GRAND`, có biểu tượng hũ | miễn phí, mini pick | 9.158 | 9 | **lớn** |
| Bí Mật Cleopatra | `kts_9988` | `g9988` | 5 × 3 | PLL 50 | `"10…80"` | GRAND | miễn phí, bonus, **gamble 5 lượt**, respin | 9.011 | 37 | **lớn** |

### 6.2 Slot đời cũ, tham số ngắn (biến thể B)

| Game | Ô sảnh | Cảnh | Bánh × hàng | Trả | Hũ | Chế độ | Dòng client | Ảnh luật | Độ lớn |
|---|---|---|---|---|---|---|---|---|---|
| Hắc Thoại Ngộ Không | `kts_9831` | `g9831` | 5 × **4** | mọi hướng · PLL 50 | GRAND, `9831_<n>_GRAND` | miễn phí, **respin** | 12.639 | 15 | vừa |
| Linh Châu Ất Tỵ | `kts_9848` | `g9848` | 5 × 3 | PLL 20 | GRAND, `9848_<n>_GRAND` | miễn phí **nhiều bậc** (`triggerFreeLevel`) | 14.318 | 19 | **lớn** |
| Sắc Xuân Chợ Tết | `kts_9906` | `g9906` | **[2,3,4,4,3,2]** 6 bánh | mọi hướng · PLL 25 | GRAND, `9906_<n>_GRAND` | miễn phí, **respin** (`RESPIN/RESPIN_NORMAL/RESPIN_FREE` = 8/81/82) | 7.074 | 14 | vừa |

### 6.3 Slot v3 (biến thể C)

| Game | Ô sảnh | Cảnh | Bánh × hàng | Hũ | Cơ chế riêng | Dòng client | Ảnh luật | Độ lớn |
|---|---|---|---|---|---|---|---|---|
| Thỏ Ngố (Rabbit) | `kts_9697` | `g9697-VI` | 5 × 4 | SingleMini 3 tr | wild module, near-win hũ, InstantCash | 12.780 | 13 | **lớn** |
| Nhịp Điệu Sân Cỏ | `kts_9710` | `g9710-VI` | 5 × 4 | 3 bậc, `9710_<n>_GRAND` | biến hình biểu tượng (`TransformSymbolConfig`) | 7.449 | 20 | vừa |
| Khủng Long | `kts_9809` | `g9809-VI` | 5 × **5** | không | **cascade** + biểu tượng chạy + biểu tượng tiến bậc | 8.421 | 11 | **lớn** |
| Sư Tử Hộ Vệ | `kts_9775` | `g9775-VI` | — (không có `GameConfig`) | 3 bậc, `9775_<x>_GRAND` | respin, wild, nhân hệ số, thu thập scatter | 11.231 | 55 | **lớn** |

🔴 **9775 đang bị `gameremove` ẩn** (`Platform.Api/Dialects/SimmsJson/SimmsJsonProfile.cs:239` liệt `kts_9775`, đúng như hai
site thật ngày 16/12). Mở hay không là quyết định của lead, không phải việc của làn game.
🔴 **9775 không có tệp `GameConfig9775.ts`** — khác ba bản v3 kia. Cấu hình của nó nằm trong prefab/scene, phải đọc `.fire`.

### 6.4 Game bàn

| Game | Ô sảnh | Cảnh | Cửa | Bảng trả | Dòng client | Ảnh luật | Độ lớn |
|---|---|---|---|---|---|---|---|
| Baccarat | `ktrng_3997` | `R3997` | 5 (+ ô nhà cái) | server đẩy | 11.386 | 7 | vừa |
| Sicbo Dragon | `ktrng_3998` | `R3998` | 52 | server đẩy | 12.009 | 8 | vừa |
| Sicbo Super | `ktrng_3932` | `R3932` | 52 | server đẩy | 20.604 | 11 | vừa |
| Rồng Hổ | `ktrng_3919` | `R3919` | 19, `MAX_SEAT 5` | server đẩy | 18.163 | 8 | **lớn** |

### 6.5 Thiếu ảnh hay cảnh gì không

Không game nào thiếu cảnh hay ảnh luật: 14 slot đều có ba bản cảnh (`gNNNN`, `…H`, `…L`), 4 game bàn có `RNNNN` + `RNNNNL`, và
mọi cảnh đều có trong GBC. Ba hàng hũ thì sai cảnh — **ĐÃ SỬA 2026-12-27 ở sảnh của ta, không cần vá client** (gói 0):

1. 🔴 Hàng hũ của `kts_9987` ghi `sceneName "g9994"` (`Lobby/*.capturedLobby.json`, `configJackpotsNode.mucCuocJackpots`), mà GBC
   không có `g9994` (chỉ `g9987`, `g9987H`, `g9987L`). `lobbyInfo` của cùng ô thì đúng (`g9987`). 2 hàng.
2. 🔴 Hàng hũ của `kts_9999` ghi `"g9999"`; GBC chỉ có `g9999b`, `g9999bL`, `g9999H`. `lobbyInfo` đúng (`g9999b`). 3 hàng.
3. 🔴 `ktf_1999` hàng hũ ghi `DTGameScene_sd` còn `lobbyInfo` đã sửa thành `ktf1999Loading` — bản vá của Bắn Cá chưa chạm hàng hũ.
   4 hàng, và Bắn Cá **đang mở**.

Cả ba tên cảnh không có `.fire` nào ở cả hai client, cũng không có trong GBC. Hại thật: trong sảnh, bấm hàng hũ mở game **theo ô**
(`JackpotItem.ts:82-104`) nên không sao; nhưng mở bảng hũ **trong một game** thì hàng hũ mở thẳng `this.sceneName`
(`JackpotItem.ts:108` → `BaseScene.openSceneGame:486`), `BundleLoader.loadScene:91-94` không tra được bundle nên gọi
`cc.director.loadScene` với tên không có trong build ⇒ màn chờ đứng, và tên đã nằm trong `listSceneLoading` nên lần bấm sau chỉ
báo "Đang tải game xin vui lòng chờ". Cách sửa: `SimmsJsonLobby.Build` cho mỗi hàng hũ mượn đúng `sceneName` của ô game ấy —
bản chụp giữ nguyên từng byte. Quét toàn bộ (27 game có hàng hũ, 90 hàng ở Go88 / 95 ở Hitclub, 70 ô trong tab): ngoài ba chỗ
trên, mọi hàng và mọi ô đều trỏ một khoá có trong `SCENE_BUNDLE` của **cả hai** client.

Hai ô game có cảnh không tồn tại (`kts_9967` → `g9967`, `chan` → `ChanScene`) thì **không hại**: cả hai không nằm trong tab nào
(9967 còn bị `gameremove`, Chắn thì `comingSoon` nên bấm chỉ hiện thông báo). Bài test mới chặn luôn chuyện thêm chúng vào tab:
`GenerationBLobbyTests.Every_jackpot_line_and_every_tile_of_a_tab_opens_a_scene_the_clients_have`.

Hai tệp sảnh đã nắm đủ 22 ô Ktek và **giống hệt nhau giữa hai cổng** (`hitclub.capturedLobby.json`,
`go88.capturedLobby.json`), trong khi `configLobby.json` đóng gói trong client thì lệch (Hitclub 18 ô, Go88 12) — sảnh chạy theo
bản chụp của server, nên lệch đó không cản.

## 7. Phần chung làm một lần

1. **Lấy lại ngăn xếp slot cc30** từ `17a58ee9b~1` (bảng ở §5.3), đổi tên theo họ của cổng, gỡ `Cc30SlotSession` (RK 25) và
   `Cc30SlotJackpot` (AK 67) khỏi `RetiredKinds`. Bảng dữ liệu đã có sẵn trên production.
2. **Thêm biến thể A vào lớp khung**: một công tắc của bản — khoá dài hay ngắn, khung lồng dưới `serviceId` hay không — đặt ở
   `ICc30SlotFrames`, không rẽ nhánh trong từng game (§3.2).
3. **Hũ theo mức cược**: `Cc30SlotPoolReader` (còn trong cây) đã đọc một hàng mỗi mức cược; thêm tên hũ của từng game
   (`TL_JP_1_GRAND`, `FTGONG_JP_3_GRAND`… — bảng ở §6) để sảnh và `ClientConfigEndpoints.cs:132` phát đúng ô.
4. **Dòng `@genbKtekRest`** mở thêm `/history/getHistoryUserSpin*`, `/history/getHistoryUserSpins`, `/jackpothistory/slot`,
   `/history/update-settings` (slot) và `/history/getStatisticHistory`, `/history/getLastResult`, `/jackpothistory/rng` (game bàn).
5. **Chỗ ngồi người chơi ảo**: mọi gid mới phải có trong `CrowdDay.SeedPeak`. Slot không hiện người khác ⇒ **không cần dòng nào**
   (`00-CHUNG.md`); bốn game bàn thì cần — hỏi lead phần trần.
6. **Sửa ba `sceneName` ở §6.5** — việc của sảnh, làm sớm vì rẻ.

Không cần làm lại: vận chuyển cc30, đăng nhập token, ví `wallet-service-id`, chat cc30, lớp bàn/ghế — 7994 và Sicbo/Baccarat đã có.

## 8. Đề xuất thứ tự và mã chuẩn

### 8.1 Game đầu tiên: **The Witcher 9985**

Vì sao: nhỏ nhất trong 14 slot (5.464 dòng client, 1 hũ GRAND, chỉ chế độ miễn phí, 5 × 3, mọi hướng, `PAY_LINE_LENGTH` 40), nên nó đo được
ngăn xếp dựng lại mà không lẫn với cơ chế riêng. Nó lại là **biến thể A** — biến thể phải viết thêm — nên rủi ro lớn nhất được
trả trước. Có 10 ảnh luật và `TutorialDataSpin9985.json`.

Nếu lead muốn trả rủi ro theo hướng khác thì đổi sang **9831** (biến thể B, đúng dây mitek, chép gần như nguyên) — chạy sớm hơn
nhưng không chứng minh gì về biến thể A.

### 8.2 Thứ tự còn lại

1. **9985** (A, nhỏ) → dựng xong ngăn xếp + biến thể A.
2. **9831** (B, vừa) → chứng minh biến thể B trên ngăn xếp đã dựng; 5 × 4 + respin.
3. **3998 Sicbo Dragon** (chép `Games.Sicbo`) → game bàn đầu tiên, rẻ nhất vì bảng cửa trùng.
4. **3932 Sicbo Super** → bản thứ hai của cùng họ, đi ngay sau 3998 (CLAUDE.md §2: bản thứ hai đến thì tách trong cùng đợt).
5. **9906**, **9848** (B) → hết biến thể B của đời cũ.
6. **9998**, **9999**, **9987** (A, vừa) → ba bản có mini pick / chọn lượt miễn phí.
7. **3997 Baccarat** (chép `Games.Baccarat`, viết lại bảng cửa).
8. **9991**, **9968**, **9988** (A, lớn: TopUp, biểu tượng hũ, gamble).
9. **9710** (C, vừa) → bản v3 đầu tiên.
10. **9697**, **9809** (C, lớn: wild module, cascade).
11. **3919 Rồng Hổ** (19 cửa, bảng trả mới).
12. **9775** (C, lớn) — chỉ khi lead quyết mở nó khỏi `gameremove`.

Mỗi game một chat, như chủ dự án chốt 27/12.

### 8.3 Mã chuẩn đề xuất

Slot: họ mới của cổng ⇒ dải 601–999, phiếu đã cấp **620–639**. Theo thứ tự §8.2:

| Mã | Game | Mã | Game |
|---|---|---|---|
| 620 | The Witcher 9985 | 627 | Ngũ Long 9987 |
| 621 | Hắc Thoại Ngộ Không 9831 | 628 | Kho Báu Tứ Linh 9991 |
| 622 | Sắc Xuân Chợ Tết 9906 | 629 | Cung Hỷ Phát Tài 9968 |
| 623 | Linh Châu Ất Tỵ 9848 | 630 | Bí Mật Cleopatra 9988 |
| 624 | Ăn Khế Trả Vàng 9998 | 631 | Nhịp Điệu Sân Cỏ 9710 |
| 625 | Sơn Tinh Thuỷ Tinh 9999 | 632 | Thỏ Ngố 9697 |
| 626 | — (để trống, xem ghi chú) | 633 | Khủng Long 9809 |
| | | 634 | Sư Tử Hộ Vệ 9775 |

Ghi chú: để trống 626 và giữ 635–639 làm dự phòng; 14 game dùng 13 số nên dải 620–639 còn dư.

Game bàn: theo quy tắc "2000 + gid họ ở Sunwin" (`cong/README.md` §5):

| Mã | Game | Phép tính |
|---|---|---|
| **2407** | Sicbo Dragon 3998 | 2000 + 407 (Sicbo Tài Phú, `Platform.Infrastructure/Games/Sicbo/SicboRoundStore.cs:36`) |
| **3407** | Sicbo Super 3932 | bản chỉ-cổng **thứ hai** của họ Sicbo ⇒ 3000 + 407 |
| **2420** | Baccarat 3997 | 2000 + 420 (Baccarat Kim Tài, `Platform.Admin/AdminGameEndpoints.cs:57`) |
| **2507** | Rồng Hổ 3919 | 2000 + 507 (Rồng Hổ Sunwin, [`../../HOP-DONG-RONG-HO.md`](../../HOP-DONG-RONG-HO.md) §1.1) |

Cả bốn đều < 4096 nên qua được `PoolNumber.MostGames`; `3407` và `2507` không trùng số nào trong bảng đăng ký.

### 8.4 Đề xuất dải số cho 16 chat còn lại

Lead hỏi ngày 27/12, sau khi 620 lên LIVE. Dải trống lead cho: V **847–849** và từ **V1000**; mốc EF từ **20261228190000**;
RK từ **55**, AK từ **87**; mã game **621–639**. Cổng PG vẫn do lead cấp lúc mở chat.

🔴 Hai số trong dải ấy **đã bị tiêu** trước khi đề xuất này viết xong: V847 và mốc `20261228190000` là của
`V847_plinko_ranking_racers.sql` (lead, cùng ngày). Bảng dưới vì vậy bắt đầu từ **V1000** và từ mốc **20261228200000**; V848–V849
để trống làm số vá.

🔴 **Không chat nào cần AK hay RK mới** — đây là phần đáng nói nhất của đề xuất:

- **13 slot**: ký quỹ hũ dùng `AccountKind.Cc30SlotJackpot = 67`, tham chiếu dùng `LedgerReferenceKind.Cc30SlotSession = 25`
  (`Platform.Core/Ledger/LedgerPrimitives.cs`), cả hai của **họ** và đã có cột `game_id` — đúng như 620 đang chạy.
- **4 game bàn**: ba bảng ván chép từ Sunwin đều **đã có `game_id`** (`V014_sicbo.sql:28`, `V100_rongho.sql:28`,
  `V150_baccarat.sql:34`), và kỳ ký quỹ của chúng là của họ, không của một bản (`BaccaratRoundEscrow = 24`: "every version of the
  family"). Sicbo Dragon và Sicbo Super là **bản** của họ Sicbo, Baccarat 3997 của họ Baccarat, Rồng Hổ 3919 của họ Rồng Hổ.
- ⇒ **RK 53–54 và AK 85–86 mà phiếu 35 giữ, trả lại dải trống.** Nếu khi làm thật một game bàn hoá ra cần ký quỹ riêng (bảng cửa
  khác hẳn, không nhét được vào bảng của họ) thì mới xin, và xin đúng một cặp: RK 55 / AK 87.

Mốc EF cấp mỗi chat một dải 10.000 (đủ 10 migration). Hết giờ 22 của 28/12 thì đi tiếp sang 29/12 (giờ 24 không có).

| # | Chat | Mã game | V | Mốc EF |
|---|---|---|---|---|
| 1 | Hắc Thoại Ngộ Không 9831 (B) | 621 | V1000–V1001 | 20261228200000–20261228210000 |
| 2 | Sicbo Dragon 3998 + Sicbo Super 3932 (một chat, §9.3) | 2407, 3407 | V1002–V1004 | 20261228210000–20261228220000 |
| 3 | Sắc Xuân Chợ Tết 9906 (B) | 622 | V1005–V1006 | 20261228220000–20261229000000 |
| 4 | Linh Châu Ất Tỵ 9848 (B) | 623 | V1007–V1008 | 20261229000000–20261229010000 |
| 5 | Ăn Khế Trả Vàng 9998 (A) | 624 | V1009–V1010 | 20261229010000–20261229020000 |
| 6 | Sơn Tinh Thuỷ Tinh 9999 (A) | 625 | V1011–V1012 | 20261229020000–20261229030000 |
| 7 | Ngũ Long 9987 (A) | 627 | V1013–V1014 | 20261229030000–20261229040000 |
| 8 | Baccarat 3997 | 2420 | V1015–V1017 | 20261229040000–20261229050000 |
| 9 | Kho Báu Tứ Linh 9991 (A, lớn) | 628 | V1018–V1019 | 20261229050000–20261229060000 |
| 10 | Cung Hỷ Phát Tài 9968 (A, lớn) | 629 | V1020–V1021 | 20261229060000–20261229070000 |
| 11 | Bí Mật Cleopatra 9988 (A, lớn) | 630 | V1022–V1023 | 20261229070000–20261229080000 |
| 12 | Nhịp Điệu Sân Cỏ 9710 (C) | 631 | V1024–V1025 | 20261229080000–20261229090000 |
| 13 | Thỏ Ngố 9697 (C, lớn) | 632 | V1026–V1027 | 20261229090000–20261229100000 |
| 14 | Khủng Long 9809 (C, lớn) | 633 | V1028–V1029 | 20261229100000–20261229110000 |
| 15 | Rồng Hổ 3919 | 2507 | V1030–V1032 | 20261229110000–20261229120000 |
| 16 | Sư Tử Hộ Vệ 9775 (C, lớn) — chỉ khi lead mở nó khỏi `gameremove` (§9.1) | 634 | V1033–V1034 | 20261229120000–20261229130000 |

Vì sao hai V cho một slot và ba cho một game bàn: 620 tiêu đúng một V cho phần dựng (`V960_witcher.sql`: hàng quỹ hũ + công tắc)
và một V nữa cho bản sửa sau khi chơi thử (`V961`, gộp bốn quỹ thành một). Game bàn còn phải nạp bảng cửa nên cho thêm một số.
Dư thì trả, thiếu thì xin — đừng mượn số của chat khác.

Phần còn lại của một chat slot: xem [`THEM-SLOT-KTEK.md`](THEM-SLOT-KTEK.md).

## 9. Việc phải hỏi

1. **9775 có mở không** (§6.3): đang trong `gameremove` đúng như site thật. Mở thì phải bỏ nó khỏi
   `SimmsJsonProfile.cs:239` — đổi hành vi người chơi thấy, nên là quyết định của lead.
2. **Chỗ người chơi ảo cho 4 game bàn** (§7.5): hôm nay dùng 0,349/0,5. Bốn bàn đông người ≈ 0,042 ⇒ vừa đủ, nhưng nên xin
   trước phần của 407 và 420 (đang đóng, 0,033).
3. **Đặt lại tên bản cho ba game bàn chép từ Sunwin**: `Games.Sicbo` hôm nay không có thư mục bản (một bản duy nhất). Thêm 3998
   và 3932 là **hai** bản mới ⇒ theo CLAUDE.md §2 phải tách tầng họ ngay trong cùng đợt. Nên để bước 3 và 4 của §8.2 đi liền
   nhau trong **một** chat, không tách hai chat.
4. **Mã 626 để trống hay cấp cho 9967 Thần Xà** nếu sau này có bundle.

## 10. Câu chưa rõ

- Server Ktek gốc trả hũ theo kênh `presence-<serviceId>-jackpot` (HDSC) hay tên khác ở client này: chưa đọc
  `registerJackpotUpdate` (SL:7909) tới nơi.
- `SERVER_VERSION` của slot v3 (SL:9291 đọc `_gameConfig.SERVER_VERSION`) không thấy trong `GameConfig96xx.ts` ⇒ nằm ở prefab;
  chưa đo.
- Bảy slot biến thể A có `glt` không: GSS:725 có gửi `glt`, nhưng khung trả lời cho biến thể dài (`multi-state-pushed` hay
  `state-pushed`) chưa đối chiếu với `TutorialData`.
- Bảng trả thật của 4 game bàn: client không giữ, server đẩy ⇒ phải lấy từ ảnh luật của từng bundle khi tới lượt.
