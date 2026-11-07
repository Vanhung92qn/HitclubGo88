# Hợp đồng dây — Cờ Úp (họ game `CoUp`, gid 402, bundle `cc30-co-up-7993`, dịch vụ cc30 `"7993"`)
Ngày: 2026-11-07 · Trạng thái: 🟢 HIỆN HÀNH — **ĐÃ DUYỆT 2026-11-07** (cùng `THIET-KE-CO-UP.md` §15, theo đề xuất); hợp đồng dây client Cờ Úp, đọc từ mã client và ảnh luật trong bundle.

**Nguồn:** mã client `C:\SourceCode\Client\assets\` (repo Client, chỉ đọc). Ký hiệu như `HOP-DONG-XI-HOANG-GIA.md`:
- **[TỰ ĐỌC]** — người lập tự mở dòng đó ngày 2026-11-07;
- **[AGENT]** — ba lượt trinh sát chỉ-đọc cùng ngày dẫn dòng, chưa tự mở lại (phải tự đọc trước khi cài phần dựa vào nó);
- **[ẢNH]** — đọc từ ảnh luật trong bundle (chữ sáng trên nền trong suốt — ghép nền tối mới đọc được);
- **[TÍNH]** — tính chính xác.

Chưa bắt khung bản live nào ⇒ mọi tham số (thời lượng pha, mức cược, nhịp) là **đề xuất** ở thiết kế, không phải số đo.

**Viết tắt** (gốc `Client/assets/`; `C/` = `cc30-co-up-7993/_restored_scripts/`, `CC/` = `cc-common/_restored_scripts/`):

| Viết tắt | Tệp |
|---|---|
| CFG / GSC / DIR / GW / DS | `C/r000/Config7993.ts` / `GameStatesConfig7993.ts` / `Director7993.ts` / `GameWriter7993.ts` / `DataStore7993.ts` |
| GS | `C/r002/gameState7993.ts` (kế thừa **`BTGameState`**, không phải `BTBonusGameState` như Xì Hoàng Gia) |
| XB / BV / CV | `C/r001/XiangqiBoard.ts` (bộ sinh nước của client) / `BoardView.ts` / `ChessView.ts` |
| TC / RMT | `C/r001/ThinkingClock.ts` / `C/r002/RealMatchTimer7993.ts` |
| GD / PLS / SS / CRS / PPS | `C/r006/GameDirector7993.ts` / `PlayingState7993.ts` / `StartState7993.ts` / `ConfirmReadyState7993.ts` / `PreparePlayingState7993.ts` |
| PR / PDL / PLT / RKD / RWD / KCH | `C/r005/PopupResult7993.ts` / `PopupDrawLose7993.ts` / `PopupLeaveTable7993.ts` / `C/r002/ResultKillChessDetail7993.ts` / `ResultWinTypeDetail7993.ts` / `KilledChessHistory7993.ts` |
| LB / RI / RL / PCR / PCJ / PTP / PWO / PWH / PCRd | `C/r003/Lobby7993.ts` / `RoomItem7993.ts` / `RoomList7993.ts` / `C/r005/PopupCreateRoom7993.ts` / `PopupConfirmJoinRoom7993.ts` / `PopupTablePassword7993.ts` / `PopupWaitForOpponentJoinGame7993.ts` / `PopupWaitForHostReadyGame7993.ts` / `PopupConfirmReady7993.ts` |
| PH / HI / DI / RG / RBV | `C/r005/PopupHistory7993.ts` / `HistoryItem7993.ts` / `DetailItem7993.ts` / `C/r000/ReplayGame7993.ts` / `C/r001/ReplayBoardView.ts` |
| BGS / BKM / BTD / BCFG / SR | `CC/r023/BTGameState.ts` / `CC/r024/BTKeyMapping.ts` / `CC/r025/BTDirector.ts` / `CC/r025/BTConfig.ts` / `CC/r003/serviceRest.ts` |
| GN | `_restored_scripts/_chunks_common/game-network.ts` |
| LC1–5 / HD1–4 | `cc30-co-up-7993/resources/Images/UI/Popup/Help_Info/nd_help_LC_1..5.png` (luật) / `nd_help_HD_1..4.png` (hướng dẫn) |
| HX / HS | `HOP-DONG-XI-HOANG-GIA.md` / `HOP-DONG-SICBO.md` (vận chuyển cc30) |

## Mục lục
1. Bản đồ và mở game · 2. Quân, toạ độ, bàn · 3. Vận chuyển — khác Xì Hoàng Gia · 4. Lệnh client gửi · 5. Khung server gửi ·
6. Ngữ pháp ô · 7. Vòng đời bàn và ván · 8. 🔴 Quân úp — client đọc gì, server không được gửi gì · 9. REST · 10. Luật (ảnh) ·
11. Đừng nhầm · 12. Câu hỏi mở về dây

---

## 1. Bản đồ và mở game

| Hạng mục | Giá trị | Nguồn |
|---|---|---|
| gid → bundle | **402** `COUP` → `cc30-co-up-7993`, scene `R7993L`, nền tải `coup.png`, **dọc** (`isPortrait`) | `base/…/r000/GameInfo.ts:58, 166-167` [TỰ ĐỌC] |
| Sảnh nền tảng | `{"gameID": 402, "prefabName": "data/prefabs/ico_coup", "position": 4, "type": 2, "isEnable": true}` | `deploy/client/available-games.json:67` [TỰ ĐỌC] |
| Mã dịch vụ trên dây | `"7993"` (khác gid) | CFG `setGameId` [TỰ ĐỌC] |
| Hũ | **không có**: `isJPMode()` = false ở BGS:493-495, GS không ghi đè | [TỰ ĐỌC] |
| Số người một bàn | **2** (`capacity: 2` viết cứng, GW:1131, 1276); `MAX_SEAT` = 3 chỉ là số ô dựng (CFG); không có khán giả | [TỰ ĐỌC] GW; [AGENT] không có khán giả |
| Chat | qua `chat-service` như mọi game cc30 (HS); gợi ý 6 câu Cờ Úp; cần ≥ 20.000 (`CHAT_TOOLTIP`) | CFG [TỰ ĐỌC] |

## 2. Quân, toạ độ, bàn

### 2.1 Mã quân (CFG `CHESS_NAME_ID`, `CHESS_NAME`, `MAX_CHESS`; CV skin) [TỰ ĐỌC]

| Mã | Chữ | Quân | Số / bên | Skin trên bàn |
|---|---|---|---|---|
| 1 | `B` | Tốt | 5 | `mat_tot` |
| 2 | `S` | Sĩ | 2 | `mat_si` |
| 3 | `T` | Tượng | 2 | `mat_tuongx` |
| 4 | `M` | Mã | 2 | `mat_ma` |
| 5 | `P` | Pháo | 2 | `mat_phao` |
| 6 | `X` | Xe | 2 | `mat_xe` |
| 7 | `Tg` | Tướng | 1 | `mat_tuong` |
| **8** | — | **quân úp** | 15 | `mat_up` (ảnh `RedChess/8.png`, `BlueChess/8.png` = mặt trơn) |

Khay quân bị ăn và màn kết quả tra ảnh theo **mã số** (`RedChess/1..8.png`): RWD đổi chữ → số qua `CHESS_NAME_ID` rồi tra; RKD và KCH
tra thẳng bằng giá trị trên dây [TỰ ĐỌC]; tên tệp ảnh theo số [TỰ ĐỌC] ⇒ ô quân trong `ce`, `edn`, `killChess` là **mã số**. Ký hiệu nước
đi (§9.2) dùng **chữ**.

### 2.2 Bàn và chỉ số ô (XB:11-17, 43-56) [TỰ ĐỌC]
- 90 ô, **chỉ số = cột + 9 × hàng**, hàng 0..9, cột 0..8. **Đội 1 ở hàng 0–4** (hàng 0 là hàng cuối của đội 1), đội 2 ở hàng 5–9.
- Thế chuẩn (`a`, XB:16): hàng 0 = `6 4 3 2 7 2 3 4 6` (Xe Mã Tượng Sĩ Tướng Sĩ Tượng Mã Xe), pháo ở ô 19, 25, tốt ở 27, 29, 31, 33, 35;
  đối xứng cho đội 2 (Tướng đội 2 ở ô 85). Tướng đội 1 ở ô 4.
- **Đội 1 = người đi trước = quân Đỏ**: ChessView chọn sprite đỏ khi `teamId == 1` (CV `setUpdata`), BV xoay bàn 180° cho người đi trước
  (BV:125-129) [TỰ ĐỌC]; ảnh luật: "Người cầm quân Đỏ được quyền đi trước" [ẢNH LC3].
- Bộ sinh nước của client dùng hộp thư 13 × 14 (`s`, `r` ở XB:11-12) — chỉ là cách tính; **trên dây luôn là chỉ số 0..89**.

### 2.3 Luật đi quân **như client tính** (XB) — server phải khớp đúng từng nước [TỰ ĐỌC]

| Quân | Client tính | Dòng |
|---|---|---|
| Quân úp (8) | `setupByDatas` thay 8 bằng **loại quân gốc của ô** (`a[n]`) ⇒ đi, ăn, chiếu đúng như quân gốc ở ô đó; riêng **Sĩ úp** bị giới hạn trong cung (`getMoveGeneration(i, true, isHidden)` ⇒ `_filterByInKingPalace`) | XB:51, 201, 349-354; BV:321-322 |
| Tốt | tiến 1 theo hướng đội (đội 1 xuống `+13` hộp thư); **đã qua sông** mới được đi ngang; không lùi | XB:340-347 |
| Sĩ (đã lật) | chéo 1, **không giới hạn cung** | XB:349-354 (cờ `e` = false) |
| Tượng (đã lật hay úp) | chéo 2, có mắt chặn; **không giới hạn sông** (úp ở ô gốc thì một nước cũng không qua sông được) | XB:356-367 |
| Mã | chữ L, có chân chặn | XB:369-385 |
| Pháo | đi như xe, ăn phải có đúng một ngòi | XB:321-338, 387-391 |
| Xe | thẳng, không nhảy | XB:393-396 |
| Tướng | trực giao 1, trong cung, không được đứng đối mặt tướng kia | XB:398-403, 142-152 |
| Lọc | bỏ nước làm tướng mình bị chiếu hoặc đối mặt tướng kia (`_filterForSafeKing`); "bị chiếu" = có quân đối phương (quân úp tính theo loại gốc ô) đi tới ô tướng | XB:224-249 |

Client **không** biết luật cấm lặp (§10.3) và không tự xử thắng/thua — đó là việc server (§5.6 `drs`, §6.6 `bs`).

## 3. Vận chuyển — khác Xì Hoàng Gia

Phong bì socket.io, XOR, `q52`/`"2"`/`"1"`, ack, `eid`/`id`, kênh `/p-…`: **y hệt HS §3** (cùng GN; cổng cc30 của backend đã có).

🔴 **GS kế thừa `BTGameState`** và `defineKeyMapping` chỉ trả `{CLIENT_JOIN_TABLE_WITH_CODE: "client-join-table-with-password-request"}`
(GS:55-59), không gọi lớp cha; `getKeyMapping(k)` trả `KEY_MAPPING[k]` nếu có, **không thì trả nguyên `k`** (BGS:464-466), mà mọi hằng
của BKM đã là tên dài [TỰ ĐỌC] ⇒ tên sự kiện **khác Xì Hoàng Gia**:

| Khoá | 7993 nghe / gửi | Xì Hoàng Gia (3966) |
|---|---|---|
| ERROR_PUSHED | **`error-pushed`** (BKM:32) | `ep` |
| CLIENT_JOIN_TABLE_RESULT | **`client-join-table-result`** (BKM:24) | `jtr` |
| CLIENT_LEAVE_TABLE_RESULT / …GAME_RESULT | **`client-leave-table-result`** / **`client-leave-game-result`** (BKM:26, 22) | `ltb` / `lg` |
| MULTI_STATE_PUSHED | **`multi-state-pushed`** (BKM:38) | `mst` |
| STATE_UPDATED / GLT | `state-updated` / `glt` (BKM:34, 36) | như nhau |

- Thư viện mạng đổi `jgr`/`sud`/`spu`/`erp`/`mep` sang tên dài (GN:388-394, 468) [AGENT] ⇒ server gửi tên dài (đọc dễ) hoặc tên ngắn đều được.
- 🔴 **Khớp trả lời bằng `data.commandId`** (không phải `cId`) cho `client-join-table-result` (GS:193, 200), `client-leave-table-result`/
  `…-game-result` (GS:663, 668, 671), `client-merge-table-result` (GS:237, 244), `state-updated` riêng (`commandId.includes`, GS:133-134),
  `lobby-data-update` (GS:532). Chỉ `client-join-game-result`/`nlr`/`jgs`/`join-game-denied` (GS:729-741) và `multi-state-pushed` (GS:815)
  nhận `commandId || cId` [TỰ ĐỌC] ⇒ server ghi **cả hai** `commandId` và `cId` cho mọi câu trả lời.
- `isLobbyMode()` = true (GS:100-102) ⇒ vào game mang `env: 1`, **không có `lang`** (GS:701-708) [TỰ ĐỌC]. Kênh: `presence-7993-lobby` (BGS:665)
  [AGENT], `presence-7993-notify` (GS:147-148) [TỰ ĐỌC], bàn `presence-<tableId>` (BGS:701) [AGENT].
- Tối đa **3** lệnh chờ cùng lúc (GS:796-798) [TỰ ĐỌC]; mỗi lệnh gửi lại 3 lần cùng `commandId`, chờ ack, không cho trùng (BGS:518-528) [AGENT].
- Lệnh chờ trả lời qua `_executeCommandWithResponse` (GS:123-142) [TỰ ĐỌC]: chờ **`state-updated` kênh private có `data["7993"].data.commandId`
  chứa mã lệnh**, hoặc `error-pushed`; hết hạn ⇒ Panic ⇒ `glt`. Hạn: **nước đi 3 s** (GS:349), auto-ready 3 s (GS:435), còn lại 10 s.

## 4. Lệnh client gửi

Mọi `data` mang `serviceId:"7993"`, `token` (và `commandId` do lớp mạng thêm). Cột "Trả" là thứ client chờ.

| `ev` | `data` (ngoài serviceId/token) | Trả — hạn | Nguồn |
|---|---|---|---|
| `client-join-game-request` | `{env: 1}`; hoặc khi localStorage có lời mời: `client-join-table-with-id-request {tableId, bet: Number, env: 1, matchTime}` | `client-join-game-result` (cũng nhận `nlr`/`jgs`), khớp `commandId‖cId`; `join-game-denied` ⇒ thoát; `error-pushed` khác `0028`/`0045` ⇒ thoát | GS:697-762 [TỰ ĐỌC] |
| `client-join-table-by-group-info` | `{groupId: <tableId của hàng sảnh>, matchTime: <giây>, betAmount: <xu>}` — bấm một hàng | `client-join-table-result` khớp `commandId` — 10 s | BGS:1222-1236 [TỰ ĐỌC]; RI:128-135 [AGENT] |
| `client-quick-join-table-request` | `{}` — nút "Chơi nhanh" | như trên | BGS:1268-1279 [TỰ ĐỌC]; LB:111-115 [AGENT] |
| `client-create-table-request` | `{betAmount: "<xu>" (chuỗi), time: 0 (5 phút) \| 1 (10 phút)}` | như trên | GS:547-560 [TỰ ĐỌC]; PCR:107-164 [AGENT] |
| `get-table-info-by-pass-request` | `{password}` (4 ký tự) | **`lobby-data-update` riêng** có `data.commandId` chứa mã lệnh, đọc `pi`, `a1`, `ti` — 5 s | GS:514-545 [TỰ ĐỌC] |
| `client-join-table-with-password-request` | `{password, resume: 0}` | `client-join-table-result` — 10 s | GS:562-577 [TỰ ĐỌC]; PCJ:89-99 [AGENT] |
| `merge-table-request` | `{tableId, bet, matchTime, ti}` — chỉ khi server gửi `cmd 29` (§6.9) | `client-merge-table-result` | GS:301-314, 598-617, 230-273 [TỰ ĐỌC] |
| `client-ready-request` | `{}` — nút Sẵn sàng (chỉ khi `wac` có `"r"`) | `state-updated` riêng có `commandId` — 10 s | GS:412-422 [TỰ ĐỌC] |
| `client-auto-ready-request` | `{active: bool}` | như trên — **3 s** | GS:424-436 [TỰ ĐỌC] |
| `confirm-ready` | `{}` — tự gửi khi vào pha 9 (và khi app hiện lại) | **không chờ** | GS:454-464 [TỰ ĐỌC]; CRS:34-35, 56-58 [AGENT] |
| `client-down-chess-request` | `{indexOld, indexNew, gn, tableId}` — chỉ số 0..89 | `state-updated` riêng có `commandId` — **3 s** | GS:336-350 [TỰ ĐỌC] |
| `client-xin-hoa-request` | `{gn, tableId}` — chỉ khi `ac` có `"xh"` | như trên — 10 s | GS:377-393 [TỰ ĐỌC] |
| `client-confirm-xin-hoa-request` | `{gn, agreeHoa: bool, alwaysDeny: bool, tableId}` | như trên — 10 s | GS:498-512 [TỰ ĐỌC] |
| `client-quit-info-request` | `{gn}` — chỉ khi `ac` có `"xh"`; câu trả lời không được đọc (`_makeScriptShowQuitInfo` rỗng, GW:716-718) | như trên | GS:395-410 [TỰ ĐỌC] |
| `client-xin-thua-request` | `{gn, tableId}` — chỉ khi `ac` có `"xt"`; nút "Xin thua" mở PLT hiện `-ml.total` rồi gửi | như trên — 10 s | GS:466-482; PDL `sendLose`; PLT `btnConfirm` [TỰ ĐỌC] |
| `client-start-game-request` | `{quickStart, cancel, gn, tableId}` — tái đấu: Đồng ý `1/0`; Từ chối/Huỷ `0/1`; tự tái đấu đang bật gửi **ngay** `0/0` | `state-updated` riêng; hoặc `client-leave-table-result` cùng `commandId` ⇒ về sảnh | GS:352-375 [TỰ ĐỌC]; PR:249-265, 315-333 [TỰ ĐỌC] |
| `client-auto-replay-request` | `{active, gn}` — hộp "Tự động tái đấu" | `state-updated` riêng — 10 s | GS:438-452; GD:363-376 [TỰ ĐỌC] |
| `player-active` | `{}` — sau `ACTIVE_TIME_BY_STATE[cs]` giây không lệnh nào (pha 0: 10 s; 1/5/6/7/9: 30 s; sảnh 30 s) hoặc khi ẩn app | **không chờ** | GS:484-496; GD:758-771; CFG `ACTIVE_TIME_*` [TỰ ĐỌC] |
| `client-leave-table-request` | `{tableId}` — rời ngay khi `ac` có `"lt"`, không thì **đăng ký rời** và gửi khi một khung sau có `"lt"` | `client-leave-table-result` / `client-leave-game-result` khớp `commandId` — 10 s; sau đó client **luôn gửi lại `client-join-game-request`** | GS:104-115, 646-695 [TỰ ĐỌC]; BGS:571-578 [AGENT] |
| `glt` | `{}` — Panic | `multi-state-pushed` khớp `commandId‖cId` — 5 s rồi gửi lại mãi | GS:800-824 [TỰ ĐỌC] |
| `get-chat-history` / `chat-message` | như HS (`chat-service`, `chatServiceId:"7993"`, `content = "<eui>:::<chữ>"`) | `chat-history` / `chat-message` | GW:1588-1601, 1743-1753 [TỰ ĐỌC] |
| REST `action/invite` (POST, **không** có tiền tố `API_URL`) | `{serviceId, tableId, moneyMin: 10·bam, bet: bam, tableType: 2, matchTime: mto, version: 1, env: 1}` — nút Mời | client bỏ qua câu trả lời | DIR:94-123 [TỰ ĐỌC] |

🔴 **Nước đi bị từ chối phải trả bằng khung nước (`cmd 2` có `drs` ≠ `"0000"`)**, không chỉ `error-pushed`: client đã đi quân trên bàn
**trước** khi gửi (BV:422-435) và chỉ trả quân về khi nhận `cmd 2` không hợp lệ (BV:265-286); `error-pushed 0053` bị Director bỏ qua
(DIR:528-530) [TỰ ĐỌC].

## 5. Khung server gửi

### 5.1 Vào game: `client-join-game-result` (GS:764-794) [TỰ ĐỌC]
- `extendData = data.extendData || data.userInfo`; **`extendData.mdu = {eui, dn, av}` bắt buộc** (DIR:388-394 đọc `dn.trim()`, `av`) —
  `mdu.eui` là id của mình ở bàn (GW:1052).
- `extendData.tableId` có ⇒ vào thẳng bàn: người ở `data[userId] || data.player`, bàn ở `data[extendData.tableId]` (hoặc `data[player.tbId]`);
  thiếu một trong hai ⇒ Panic. Không có ⇒ **sảnh**, phòng ở `data["7993"]` (không dự phòng `data.table`).
- Phòng phải có `sard` (DIR:397, 609-613 đọc thẳng) [TỰ ĐỌC].

### 5.2 Sảnh
- Phòng (`data["7993"]`): `tl` (và/hoặc `tlc`) — §6.1; `bl` (lưu nhưng **không ai đọc**, DIR:322-327 [TỰ ĐỌC], RL:65-67 [AGENT]); `sard`.
- Cập nhật phòng: **`state-updated` kênh presence `/p-7993-lobby`, phòng ở `data["7993"].data`** (BGS:667-672) [AGENT]; thiếu là ném lỗi.
  7993 **không** nghe `lu` [AGENT].
- `state-updated` riêng ở sảnh: `data["7993"].data.sard` ⇒ cập nhật hộp tự sẵn sàng (GS:152-158) [TỰ ĐỌC].
- `lobby-data-update` riêng (trả tra mật khẩu): `{commandId, pi: <chuỗi người của chủ bàn>, a1: <avatar>, ti: "bet/100:matchTimeGiây:turnTimeGiây"}`
  (GS:528-544 [TỰ ĐỌC]; PCJ:111-141 [AGENT]); không tìm thấy ⇒ `error-pushed` (`0021` "BÀN CHƠI KHÔNG TỒN TẠI.").

### 5.3 Vào bàn: `client-join-table-result` (GS:184-228) [TỰ ĐỌC]
`{groupId: <tableId>, <userId>|player: <người>, <tableId>: <bàn>, commandId, cId}` — bàn ở **`data[data.groupId]`**; thiếu ⇒ Panic.
Tới không mời khi đang ở sảnh vẫn được nhận như vào bàn (GS:159-181). Sau đó client mở kênh `presence-<tableId>`.

### 5.4 Khung bàn — `state-updated` kênh **presence** của bàn, `data[tableId].data` (BGS:760-812) [TỰ ĐỌC]
Chung cho cả hai người: `version` (tăng ngặt theo bàn), `gn`, `cs` = `"pha:st:nt"` (BGS:1803-1813), `tableId`, `bam`, `ma`, `mto`, `tto`, `ps`,
`a1`, `a2`, `cps`, `tc` (bàn riêng), `rh`, và `cmd.data` (§6.5 thế cờ `cmd 1`, `rp`, `oh`, `pl`), `ap`, `op`. Ở pha 1 client chỉ nhận khung
presence **cùng pha** (BGS:765) [TỰ ĐỌC]; đổi pha đi qua `_waitForSwitchTableState` — **chờ pha kế trong `nt − svt + 1000` ms, quá ⇒ Panic**
(BGS:1547-1585) [AGENT] ⇒ `nt` của pha 1 phải ≥ lúc ván có thể kết thúc muộn nhất.

### 5.5 Khung người — `state-updated` kênh **private**, `data["7993"].data` [TỰ ĐỌC]
**Bỏ nếu `gn` ≠ `gn` của bàn** (GS:298; BGS:769) và **bỏ nếu `version` không lớn hơn** (GS:299; BGS:770) ⇒ mỗi socket một chuỗi `version`
tăng ngặt. Ô: `version`, `gn`, `cs`, `pi`, `ac`, `wac`, `sard`, `tc`, `rt`, `a1`, `nAMM`, `commandId` (khi trả một lệnh), `cmd.data` (nước đi
`cmd 2`, `ce`, cầu hoà `cmd 14`/`16`, kết quả, `rp`, `pl`, `apr`/`opr`/`et`), `ap`, `op` (GW:1675-1741, 566-609, 634-691).

### 5.6 Nước đi — `cmd.data.cmd == 2` trong khung người (GW:532-609; BV:180-288) [TỰ ĐỌC]
Ô ở §6.6. Người đi nhận khung có `commandId`; người kia nhận cùng nước. Client: `bv` == bản đang giữ và còn lượt thử và `drs == "0000"` ⇒
**gửi lại nước cũ** (GW:575); chưa dựng bàn ⇒ `glt` (GW:575-577).

### 5.7 `sync-time` — kênh presence của bàn, chỉ nghe ở pha 1 (GS:275-288; GW:445-478) [TỰ ĐỌC]
`data[tableId] = {bv, apc: "<id người đang tới lượt>:<ms còn lại>", cmd?}` (không có `.data`). Client gọi `glt` khi: không có `cmd`, không có
nước đang chờ, `bv` ≠ bản đang giữ và ≠ 1; **hoặc** `apc` cùng người đang tới lượt mà lệch đồng hồ tự tính ≥ 3 s. Ở chế độ Idle, `sync-time` ⇒ Panic.

### 5.8 `multi-state-pushed` (trả `glt`) — BGS:990-1010 [AGENT]
Người ở `data[userId]|player`; có `tbId` ⇒ bàn ở `data[tbId]`, dựng lại bàn (`makeScriptResume`, GW:1255-1351 [TỰ ĐỌC]); không ⇒ phòng ở
`data["7993"]`. 🔴 Có người ở bàn thì **bắt buộc** mang `cId`/`commandId` (client `.split` thẳng) [AGENT BGS:998].

### 5.9 `client-leave-table-result`, `client-leave-game-result`, `error-pushed`
- Rời bàn: chỉ `commandId` được đọc; client tự gửi lại `client-join-game-request` [AGENT BGS:571-578]. Tới không mời khi đang ở bàn ⇒ về
  sảnh [AGENT BGS:958-960].
- `error-pushed`: **mảng**, phần tử **cuối** `{code, commandId, cId, metaData?}` (DIR:445-449) [TỰ ĐỌC]. Bảng mã §6.11.

## 6. Ngữ pháp ô

**Đơn vị tiền** [TỰ ĐỌC]: chuỗi người `pi[3]`/`ps[*][3]` và dòng sảnh `tl` (ô 1, 2), `ti[0]` là **xu ÷ 100** (client nhân 100: GW:217,
DIR:280-281, 298-299); `ttbam` ×100 (GW:1106). Còn **mọi số tiền của bàn và kết quả** (`bam`, `ma`, `ml`, `tam`, `fam`, `cam`, `sam`, `tax`,
`ed`) là **xu nguyên** (GD:536 `convertNumberToK(bam)`; PR `convertNumberToDecimal(x, 2)`). Client gửi `betAmount` lên đã là xu nguyên
(chuỗi ở lệnh tạo bàn). Đồng hồ: `mto`, `tto`, `ap`, `op`, `apc` là **ms**; `matchTime` ở sảnh và lệnh là **giây**.

### 6.1 Dòng sảnh `tl` / `tlc` — nối `,`, ô nối `:` (DIR:271-320) [TỰ ĐỌC]

| # | Ô | Ghi chú |
|---|---|---|
| 0 | `tableId` | gửi lại nguyên ở `groupId` khi bấm |
| 1 | `betAmount` | xu ÷ 100 |
| 2 | `minAmount` | xu ÷ 100 (RI bỏ qua) [AGENT] |
| 3 | `matchTime` | giây (300 / 600); biểu tượng "05"/"10" [AGENT] |
| 4 | `turnTime` | giây — chỉ ghi log [AGENT] |
| 5 | `capacity` | không dùng [AGENT] |
| 6 | `numPlayer` | 0 / 1 / ≥ 2 ⇒ số biểu tượng người [AGENT] |
| 7 | `percentPlayer` | `"a\|b"` ⇒ thanh = a/b; b = 0 ⇒ rỗng [AGENT] |

- Danh sách dựng `[tlc?, tl?]`; 🔴 RoomList bật số hàng theo **danh sách đầu**, rồi cả hai ghi đè lên cùng chỉ số [AGENT RL:69-91] ⇒ **chỉ gửi
  `tl`**.
- `betMatchTime = {xu: [matchTime…]}` dựng từ chính các dòng (DIR:311-318) [TỰ ĐỌC] ⇒ hộp "Tạo bàn" chỉ chọn được mức/thời gian **có dòng ở
  sảnh**; không dòng nào ⇒ PCR gặp `undefined` [AGENT PCR:159-160].

### 6.2 Chuỗi người `pi` / mỗi mục `ps` (nối `,`) — ô nối `:` (GW:211-221; BGS:1838-1846) [TỰ ĐỌC]

| # | Ô | Ghi chú |
|---|---|---|
| 0 | `externalId` | `pi[0]` phải trùng `mdu.eui` (client xếp mình ghế 1) |
| 1 | `displayName` | |
| 2 | `avatar` | `a1` ghi đè cho `ps[0]`/`pi`, `a2` cho `ps[1..]`; chuỗi rỗng bị bỏ qua |
| 3 | `displayMoney` | **xu ÷ 100** |
| 4 | `env` | `0` ⇒ client chuyển chế độ không-sảnh ⇒ server gửi **`1`** |
| 5 | `isHost` | 1 = chủ bàn (popup pha 0 khác nhau, §7.2) |
| 6 | `walletType` | `0` |

`ps` gồm **cả mình**; ai vào/ra client tự tính bằng so `ps` mới với cũ [AGENT BGS:1608-1631]. `ps` có đúng 2 mục lần đầu ⇒ hoạt cảnh "VS"
(GW:828-836).

### 6.3 Ô bàn [TỰ ĐỌC GW:1050-1253]
`tableId`, `bam` (tiền bàn, xu), `ma` (tối đa — có `bam` **và** `ma` thì nút Mời mới chạy, GW:1129-1136), `mto` (ms, quỹ giờ mỗi người; nhãn
`"<tto/1000>s - <m>'"`, GD:536-544), `tto` (ms, hạn một nước), `cps` (số người — không hiện), `tc` hoặc `cmd.data.tc` (mã bàn riêng), `ps`, `a1`,
`a2`, `rh`/`lhr`/`dr` (đồ thừa của khung chung — **không gửi**).

### 6.4 Đồng hồ — `ap`, `op` (GW:759-789; TC `setTime`/`_calculateTime`; PLS `_startTimer`) [TỰ ĐỌC]
- `ap = "<id người đang tới lượt>:<msStart>:<msDownChess>:<msNext>:<speedRate>"` (giờ server, epoch ms):
  `msStart` = lúc bắt đầu lượt; `msDownChess` = `msStart + tto` (hết hạn một nước — sau mốc này quỹ giờ trôi `speedRate` lần);
  `msNext` = **`msStart + quỹ giờ còn lại lúc bắt đầu lượt`** (không phải mốc hết giờ thật — client tự tính: còn lại =
  `(msNext − svt) − [đã trôi, phần sau msDownChess nhân speedRate]`); `speedRate` 2 hoặc 3 (hoạt cảnh "x2"/"x3").
- `op = "<id>:<ms quỹ giờ còn lại của người kia>"`.
- Thanh tiến trình dưới avatar đếm `tto` từ `msDownChess` (PlayerItem `startProgress`) [AGENT].
- Nối lại ở pha 5/6: `cmd.data.apr` / `opr` (ms còn lại của mình / đối thủ), `et` (thời lượng ván, ms) (GW:1178-1182, 1719-1726).
- `ctt` (lúc ván bắt đầu, epoch ms) ⇒ đồng hồ "thời gian trận đấu" đếm lên (RMT `startCount`).
- [ẢNH LC3, HD2] Bàn 5 phút: 30 s/nước, quá hạn ×2; bàn 10 phút: 60 s/nước, quá hạn ×3.

### 6.5 Thế cờ — `cmd.data.cmd == 1` trong **khung bàn** (GW:424-443, 480-518; BV:135-179) [TỰ ĐỌC]
- `pns` = id hai người **theo thứ tự đi** (người đầu = đội 1 = Đỏ); `myTeamId = vị trí của mình + 1`.
- `bi` = `"<mã>:<ô>;…|<mã>:<ô>;…"` — phần trước `|` là **đội 1**, sau là đội 2; mã 8 = úp (§8).
- `bv` = phiên bản bàn (bàn đầu `1`, mỗi nước +1 — `sync-time` coi `bv == 1` là không lệch, GW:451).
- `ido`, `idn` = nước cuối (ô cũ, ô mới) để vẽ dấu; `bs` = trạng thái (1 ⇒ mũi tên chiếu vào tướng bị chiếu); `st` / `ctt` = lúc ván bắt đầu.
- `ml = "<tiền bàn>:<ăn quân>:<chiếu>:<tổng>"` — **mức thua tối đa** (xu) ⇒ PLT hiện `-tổng` khi bấm Xin thua (GW:520-530; GD:643-649; PLT `updateUI`).
- `cmd.dt` = độ trễ lượt (ms, mặc định 2000, GW:432).
- Lúc vào bàn/nối lại, **bất kỳ** `cmd.data` của bàn được coi là `cmd 1` (GW:431) ⇒ khung bàn gửi lúc vào phải mang `cmd 1` đầy đủ.
- Client dựng lại toàn bàn mỗi khi nhận `cmd 1` có `bi` khác bản trước ⇒ **không** gửi `cmd 1` sau mỗi nước (nước đi đi qua khung người).

### 6.6 Nước đi — ô của `cmd 2` (GW:532-609; BV:180-288; PLS `_moveAChess`) [TỰ ĐỌC]

| Ô | Nghĩa |
|---|---|
| `bv` | phiên bản bàn sau nước |
| `np` | người đi tiếp, **1-based theo `pns`** (`isGotTurn = vị trí của mình == np − 1`) |
| `ido` | ô cũ |
| `idn` | `"<mã>:<đội>:<ô mới>"` — 🔴 **mã THẬT của quân vừa đi** (quân úp lật ra ngay khi đi: `openChess`, CV `setChess`) |
| `bs` | 0 thường · 1 chiếu · 2 chiếu bí · 3 ép bí (2, 3 ⇒ dừng đồng hồ, hoạt cảnh riêng) |
| `tie` | có ⇒ `status` = 6 (hoà, dừng đồng hồ) |
| `cc` | danh sách nối `,` (đề xuất: ô các quân đang chiếu) — client chỉ ghi log |
| `ikc` | có ăn quân (âm thanh ăn quân) |
| `drs` | `"0000"`/vắng = hợp lệ; `"0043"` chiếu nháy (toast "NƯỚC ĐI KHÔNG HỢP LỆ!") · `"0044"` dọa bắt quá lượt (cùng toast) · `"0068"` hết giờ ("ĐÃ HẾT GIỜ!") · mã khác ⇒ trả quân về, không toast |
| `ctt` | lúc ván bắt đầu ⇒ đồng hồ trận |
| `ce`, `end` | quân đã ăn — §6.7 |
| + `ap`, `op` (ô của khung người) | đồng hồ lượt mới (§6.4) |

Nước không hợp lệ: `ido` = ô cũ, `idn` = `"<mã đang hiện của quân>:<đội>:<ô client đã đi tới>"` — client tìm quân ở ô mới và đưa về ô cũ
(BV:265-286); `bv` giữ nguyên.

### 6.7 Quân đã ăn — `ce`, `end` (GW:579-632; GD:456-466; KCH) [TỰ ĐỌC]
`ce = "<mã>:<số>;…#<mã>:<số>;…"` — phần thứ i là **quân do đội i+1 ăn được**; phần của mình vào khay "mình ăn" (ảnh màu đối thủ). Client đặt
**số** cho từng mã (không cộng dồn) ⇒ gửi đầy đủ mỗi lần; `end` có ⇒ xoá hai khay trước. Mã 8 hiện được (ảnh quân trơn) — dùng cho §8.3.

### 6.8 Cầu hoà — `cmd 14`, `cmd 16`, `oh` (GW:584-605, 693-738; GD:490-526) [TỰ ĐỌC]
- `cmd 14 {pn: <id người xin>, nn: <tên>}` ⇒ hộp thoại `"%s" xin cầu hoà! Bạn có đồng ý không?` cho **người nhận**.
- `cmd 16 {pn, nn: <tên người trả lời>, iah: <đồng ý>, cou, adx}` ⇒ toast "`%s` đã chấp nhận / không chấp nhận hoà" cho **người xin**.
- `cmd.data.oh` (khung bàn hoặc người lúc vào/nối lại) = tên người đang xin ⇒ hiện lại hộp thoại.
- Nút "Cầu hoà" sáng khi `ac` có `"xh"` (GW:195-197; GD:351-355); trước khi gửi client cảnh báo "Bạn chỉ được cầu hoà 1 lần." (PDL `sendDraw`).

### 6.9 Ô khác của khung người [TỰ ĐỌC]
- `ac` (mảng hoặc chuỗi — client dùng `includes`): `"lt"` rời ngay được · `"xh"` cầu hoà · `"xt"` xin thua. `wac` ⊃ `"r"` ⇒ nút Sẵn sàng ở pha 0
  (PTP, PWO, PWH `updateButtonState`) [AGENT]. Không thấy giá trị nào khác được đọc.
- `sard` = tự sẵn sàng (đúng/sai; mặc định client `true`, DS:28).
- `rt = "<?>:<epoch ms hết chờ>"` ⇒ đếm ngược pha 0 = `((rt[1] ‖ nt) − svt)/1000` s (GW:398-421; SS `_updateStartState`).
- `tc` = mã bàn riêng (4 chữ số) ⇒ chủ bàn thấy popup mật khẩu (SS).
- `cmd.data.rp` = eui bật tự tái đấu, nối `,`; `""`/`null` = không ai (GD:651-660).
- `cmd.data.pl` (+ `a1`, `a2`) = danh sách người như `ps` (GW:1717).
- `nAMM` có ⇒ toast "Bạn sắp hết tiền" một lần.
- `cmd.data.cmd == 29 {tbId, b, tt, ti}` ở pha 0 ⇒ client tự gửi `merge-table-request` sang bàn `tbId` (GS:301-314) — **thiết kế không dùng** (§7).

### 6.10 Kết quả — `cmd.data` của khung người ở pha 5 (GW:634-691; PR:309-410; RKD; RWD) [TỰ ĐỌC]

| Ô | Nghĩa |
|---|---|
| `wp` | **bắt buộc** (thiếu ⇒ không hiện gì): `"<id thắng>;<id thua>:<đội của NGƯỜI NHẬN>"` — hoà thì `<id được tiền ăn quân>;<id mất>` |
| `rs` | `3` = hoà |
| `ld` | lý do: `CB` chiếu bí · `EB` ép bí · `XT` xin thua · `HG` hết giờ · `TB` thoát bàn · `CH` cầu hoà · `H60` 60 nước (CFG `REASON`) |
| `bam` | tiền bàn (xu) — "_" khi 0 |
| `cam` | tiền ăn quân |
| `tam` | tiền chiếu (thắng thế) |
| `fam` | **tổng** (người thắng: sau phế; người thua: tổng mất) |
| `tax` | phế (client 7993 không hiện ở PR) |
| `sam` | tổng khi `ld` = `XT`/`HG` (chỉ khối này hiện) |
| `ed` | `"<tiền ăn quân của mình>:<của đối thủ>:<cờ bảo vệ>"` — cờ > 0 ⇒ chữ "Luật bảo vệ người thắng…" thay cho số; `XT`/`HG` ⇒ ẩn số |
| `edn` | `"<mã>:<số>;…\|<mã>:<số>;…"` — quân **mình ăn** \| quân **đối thủ ăn** |
| `tn` / `tni` | client dùng `tni ‖ tn`: `"<thế chiếu>\|<quân tham gia>"`; vế trái mục `PT` (Pháo lồng, đếm P+2), `XPM` (X, P, M +1), hoặc `<chữ>[:số]`; vế phải `<chữ>[:số]`; tiêu đề vế trái "Thế Chiếu:" khi có vế phải, "Quân chiếu bí:" khi không, "Ép bí:" khi `ld = EB` |
| `st`, `nt` (khung người) | đếm ngược popup tái đấu |

Dấu ± do client tự thêm theo thắng/thua ⇒ server gửi **độ lớn**. Khối "kết quả theo lý do" (XT/HG) chỉ hiện `sam` (PR:392-410).

### 6.11 Mã lỗi `error-pushed` (DIR:445-545; CFG `extendErrorCodeID`) [TỰ ĐỌC] + PopupManager [AGENT PM:63-111]

| Mã | Client làm | Dùng khi (đề xuất) |
|---|---|---|
| `0045` | "mời ra sảnh — hết thời gian đợi đối thủ" | chờ quá 5'/10' ở pha 0 |
| `0046` | "mời ra sảnh — đối thủ đã bỏ cuộc" | |
| `0047` | "KHÔNG ĐỦ TIỀN TẠO BÀN." | ví < 10 × tiền bàn khi tạo |
| `0049` / `0050` | "Số dư trong ví không đủ." / "Đối thủ không đủ điều kiện vào bàn." | lúc bắt đầu ván, ký quỹ thiếu |
| `0053` | **không làm gì** | (không dùng — xem §4 cuối) |
| `0062` / `0063` / `0064` / `0065` / `0066` | bàn hết hạn / bị ẩn / vắng mặt / vắng mặt (riêng) / bàn đang khoá | |
| `0067` | "mời ra do không đủ tiền cược tối thiểu" | tái đấu mà ví < 10 × |
| `0069` / `0070` | "mời ra — không sẵn sàng" | quá hạn sẵn sàng / xác nhận sẵn sàng |
| `0028`, `0045` lúc vào game | không thoát game | |
| `0001` | toast `undefined` (lỗi có sẵn) + hộp "Số dư trong ví không đủ." | dùng `0047`/`0049` thay |
| `0021` | "BÀN CHƠI KHÔNG TỒN TẠI." | mật khẩu sai |
| `0027`, `0033`, `0034`, `0099`, `0100` | như mọi game cc30 (đuổi / thoát / nối lại / bảo trì / khoá) | |

## 7. Vòng đời bàn và ván

### 7.1 Pha (GSC; GS:61-94) [TỰ ĐỌC]
`0` START (chờ) · `9` CONFIRM_READY · `7` PREPARE · `1` PLAYING · `5` SHOW_RESULT · `6` FINISH. Chuyển hợp lệ: 0→{1, 9}; 9→{7, 1, 0}; 1→{0, 1, 5, 7};
7→{0, 1, 5}; 5→6; 6→{0, 7}. `cs` ngoài tập ⇒ hỏng [AGENT BGS:705]. Mỗi ván một `gn` mới (`gn` khác ⇒ `_clearPlayingSession`, GW:1368).

### 7.2 Mỗi pha client làm gì [TỰ ĐỌC SS, GD; AGENT CRS, PPS]
- **0** — ẩn đồng hồ. Khi `cs` **của người** = 0: chủ bàn + `tc` ⇒ popup mã bàn (nút Copy); chủ bàn không `tc` ⇒ popup "Đang chờ đối thủ…"
  (chữ khác nếu vừa chơi xong / vừa qua pha 9: `MSG_WAITING_REMAKE_NEW_MATCH`, `…NOT_CONFIRM_READY`); khách ⇒ popup "chờ chủ bàn"; nút Sẵn sàng
  theo `wac`; Huỷ ⇒ rời bàn. Đếm ngược về 0 client chỉ tắt nút, **không tự rời** — đuổi là việc server.
- **9** — popup đếm ngược `nt − svt` **của bàn** (GD:703); client tự gửi `confirm-ready`.
- **7** — xoá giao diện, hoạt cảnh VS.
- **1** — đồng hồ, nút menu (cầu hoà / xin thua), nghe `sync-time`.
- **5** — kết quả + popup tái đấu đếm ngược (`st`/`nt` của khung người); đăng ký rời ⇒ không hiện popup.
- **6** — đóng băng nhãn ví [AGENT].

### 7.3 Luật bàn từ ảnh [ẢNH HD2, HD3, LC3]
- Hai loại bàn: **10 phút (60 s/nước)**, **5 phút (30 s/nước)**. Vào bàn cần **≥ 10 × tiền bàn**; trong ván không được làm ví < 10 × tiền bàn
  ("Cơ chế giữ tiền").
- Tạo bàn riêng: chọn thời gian + tiền bàn ⇒ mã 4 chữ số; bạn nhập mã ở sảnh. Chơi nhanh: theo số dư, **ưu tiên tiền bàn thấp tới cao và bàn chờ
  đang thiếu 1 đối thủ**.
- Chờ đối thủ quá **5 phút** (bàn thường) / **10 phút** (bàn riêng) ⇒ mời ra sảnh.
- Tái đấu: hết ván chọn tái đấu; bật "tự động tái đấu" ⇒ hệ thống tự gửi lời mời; quá giờ hoặc đối thủ từ chối ⇒ người ở lại về màn chờ đợi
  đối thủ khác.
- Đi trước: ván đầu **ngẫu nhiên**; ván sau **người thua đi trước**; hoà ⇒ **đổi** người đi trước; một người thoát bàn ⇒ ngẫu nhiên lại.
- Thoát bàn khi ván đang chơi ⇒ thoát **sau** khi ván kết thúc; **bỏ đấu** vì bất kỳ lý do gì ⇒ thua ×10 tiền bàn.

## 8. 🔴 Quân úp — client đọc gì, server không được gửi gì

1. **Thế cờ** (`bi`): mọi quân chưa đi gửi **mã 8** ở ô gốc; client tự suy cách đi từ ô (§2.3). Danh tính quân úp **không** có ở ô nào khác
   của khung bàn hay khung người.
2. **Lật**: danh tính chỉ ra dây khi quân đó **đi** (`idn` của `cmd 2`), gửi cho cả hai người (lật là công khai).
3. **Quân úp bị ăn** (ô của khay `ce`): client vẽ được cả mã thật lẫn mã 8 (§6.7). Luật ảnh không nói ai được biết ⇒ câu hỏi Q2 ở thiết kế
   (đề xuất: luật Jieqi — **chỉ người ăn biết**; người bị ăn thấy 8 tới hết ván).
4. **Hết ván** (`edn`) và **lịch sử/xem lại** (§9): bàn đầu xem lại **dựng cứng** (mọi quân không phải Tướng là 8, RG:312-461 [AGENT]); danh tính chỉ
   lộ theo từng nước (`=Tên`) và theo quân bị ăn (ô `killChess`) ⇒ **thế xếp đầy đủ không bao giờ cần gửi**; quân chưa từng đi và chưa bị ăn
   không bao giờ lộ, kể cả sau ván.
5. **Gợi ý nước** (SuggestView) do client tự tính bằng XB — server **không** gửi gợi ý.

## 9. REST (gốc `API_URL` = `/cc30/`, client nối thẳng, `Authorization` = token thô, GET, lỗi trả **không body**) [AGENT]

### 9.1 Đường thật sự được gọi
| Đường | Query | Trả (`{data: …}`) | Nguồn |
|---|---|---|---|
| `history/getUserHistoryChess` | `gameId=ktc_7993&size=5&curPage=<n từ 1>` (tiền tố **`ktc_`**, không `type`) | `{curPage: number, totalPage, resultList: [≤ 5 × {gameNum, time (epoch ms), sessionId, betAmt, tableType, winLoss, boardStatus "w"\|"l"\|khác}]}` | PH:117-207; HI:92-117 |
| `history/getUserHistoryChessDetails` | `gameId=ktc_7993&pId=<sessionId>` | `{color (number 1/2), boardStatus "w"\|"l"\|"d", reason, enemyName (bắt buộc), enemyAvatar, displayName, betAmt, chessEatAtm, theCoAtm, taxAtm, sumAtm, winLoss, eatChessDetailAmt (= ed), eatChessDetail (= edn), theCoChieu (= tn), tni, history, duration (ms), gameNum, tableType}` | DI:213-387; RG:186-310 |

- `curPage` **phải là number** (client cộng 1, PH:168); tối đa 5 mục (5 ô dựng sẵn, mục thứ 6 làm hỏng, PH:94-125); rỗng ⇒ "Bạn chưa có Lịch Sử Chơi nào!".
- `tableType` in nguyên văn; xem lại đặt đồng hồ đầu 300000 nếu chuỗi chứa `"5"`, không thì 600000 (RG:692).
- Popup lịch sử tự gọi lại trang đang mở khi ván kết thúc (GW:1419-1424).

### 9.2 Chuỗi `history` (RG:222-266; RBV:53-171) [AGENT]
- Lượt nối `;`, mỗi lượt `<nước Đỏ>,<nước Đen>` (lượt cuối có thể chỉ có Đỏ). Mỗi nước **đúng 5 trường** `<ký hiệu>:<ms trận>:<ms còn lại
  của bên vừa đi>:<status 1|2|3|"">:<mã quân bị ăn hoặc rỗng>` — thiếu trường 5 ⇒ client ném lỗi.
- Ký hiệu: dấu tách `.` (tấn), `-` (bình), `/` (thoái); quân úp lật lần đầu: `<từ><dấu><tới>=<Chữ>` (vd. `h2-e2=P`); quân đã biết:
  `<Chữ><từ><dấu><tới>` (vd. `Pe2/e1`). Toạ độ: chữ `a..i` = cột **8..0**, số = hàng 0..9 (`index = cột + 9 × hàng`) [ẢNH HD4; AGENT RG:24-34].
- Nút xem lại chỉ bật khi lượt đầu có đủ hai nước và nước đầu có > 2 trường (DI:277-281).

### 9.3 Đường không được gọi (đồ thừa khung chung)
`history/getStatisticHistory`, `history/getLastResult`, `action/7993/getTopWinnersInfo`, `action/7993/getTablePlayers`, `jackpothistory/rng` —
không nút/scene nào gắn [AGENT]. `action/invite` **có** gọi (§4) nhưng client bỏ qua câu trả lời.

## 10. Luật (ảnh trong bundle — client không có mã luật thắng thua)

### 10.1 Quân và cách đi [ẢNH LC1, LC2]
32 quân, 16 Đỏ + 16 Đen, 7 loại; mọi quân trừ Tướng **úp** lúc đầu (15 úp mỗi bên). Nước đầu của quân úp đi theo **vị trí** nó đứng; đi xong
lật lên và từ đó đi theo **quân thật**. Bắt quân: đi tới ô có quân đối phương.

### 10.2 Thắng — thua — hoà [ẢNH LC2, LC3]
- **Thắng/thua:** chiếu bí; **ép bí** (tới lượt không còn nước hợp lệ, dù không bị chiếu) cũng thua; đối thủ xin thua; hết giờ.
- **Hoà:** 60 nước (mỗi bên 30) không có quân bị ăn; **cầu hoà** được đồng ý — chỉ người **đã bị ăn ≥ 5 quân** mới được chủ động cầu hoà, mỗi
  người **một lần** mỗi trận.

### 10.3 Cấm [ẢNH LC2]
- **Dọa bắt** một quân đối phương **quá 6 lượt liên tiếp** bằng một hay nhiều quân.
- **Chiếu nháy:** dùng 1 quân tham gia chiếu lặp lại vị trí đã chiếu **3 lần liên tiếp**.

### 10.4 Tính tiền [ẢNH LC4, LC5] — mọi hệ số × **tiền bàn**
- Thắng tối đa **×10**, tối thiểu **×1**; **phế 2% tổng tiền thắng**.
- Thắng: **tiền bàn + tiền ăn quân + tiền chiếu − phế**; thua: tiền bàn + tiền ăn quân + tiền bị chiếu.
- Tiền ăn quân = giá quân mình ăn − giá quân đối thủ ăn, tối đa **×4**; giá: Xe 0,75 · Pháo 0,3 · Mã 0,3 · Sĩ 0,2 · Tượng 0,2 · Tốt 0,1
  (ăn hết 15 quân = đúng 4 [TÍNH]).
- **Xin thua / hết giờ của bản thân / bỏ đấu ⇒ thua ×10.**
- **Hoà:** tổng tiền lời = tiền ăn quân.
- **Luật bảo vệ người thắng:** người thắng không tính tiền ăn quân khi âm; người thua không tính khi dương.
- **Tiền chiếu** = tổng tiền các thế chiếu + tiền các quân tham gia chiếu, tối đa **×5**:
  - Quân tham gia chiếu ("các quân chặn đường di chuyển của tướng khiến tướng không thể phá được thế chiếu"): Mã ×1 · Pháo ×1 · Tướng ×1,5 ·
    Xe ×1,5 · Tốt ×2 · Sĩ ×2 · Tượng ×2.
  - Thế chiếu đặc biệt: **Pháo lồng** (một pháo chiếu trực tiếp, pháo kia làm ngòi) ×5; **Xe-Pháo-Mã** (cả ba chiếu trực tiếp dẫn tới chiếu bí) ×5.
  - **Ép bí ×5.**
  - Ví dụ của ảnh: Pháo lồng + Xe-Pháo-Mã + Tốt = 5 + 5 + 2 = 12 ⇒ **5**.

## 11. Đừng nhầm

- Cờ Úp **không phải** Xì Hoàng Gia dù cùng khung BT: tên sự kiện dài (`error-pushed`, `client-join-table-result`…), khớp bằng `commandId`,
  không `lang`, không `lu`, lớp gốc `BTGameState`.
- Tiền ở `pi`/`tl`/`ti` là **xu ÷ 100**; tiền ở bàn/kết quả là **xu nguyên**.
- Đội 1 = người đi trước = Đỏ = hàng 0–4 của ma trận; client xoay bàn, server không xoay gì.
- Sĩ đã lật đi **khắp bàn**, Tượng qua sông được — khác cờ tướng; Sĩ **úp** vẫn chỉ trong cung.
- Nước bị từ chối trả bằng `cmd 2` + `drs`, **không** chỉ `error-pushed`.
- `cmd 1` (dựng lại cả bàn) chỉ gửi lúc vào bàn / bắt đầu ván / nối lại — mỗi nước đi qua `cmd 2` ở khung người.
- `wp` mang **đội của người nhận**, không phải đội người thắng (RWD/RKD chọn màu theo đó).

## 12. Câu hỏi mở về dây (không chặn plan — chốt bằng client thật ở bước e2e)
1. `nt` của pha 1 và `_waitForSwitchTableState` có được gia hạn mỗi khung bàn không (BGS:1547-1585 chưa tự đọc) — đề xuất đặt `nt` = lúc ván
   có thể kết thúc muộn nhất.
2. `rt[0]`, `ti` của `cmd 29`, `percentPlayer` — không chặn (không dùng `cmd 29`; `rt[0]` gửi `0`).
3. Nhịp `sync-time` của bản gốc — đề xuất 3 s.
4. `cc` (danh sách chiếu) chỉ được ghi log — đề xuất gửi ô các quân đang chiếu.
