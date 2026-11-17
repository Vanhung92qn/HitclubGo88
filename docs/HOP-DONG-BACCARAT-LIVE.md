# Hợp đồng dây — BACCARAT LIVE (gid 324, C5 bàn 77778)

Ngày: 2026-11-16 · Trạng thái: 🟢 HIỆN HÀNH — mọi khung, lệnh, khoá mà bundle `c5_baccaratlivestream` gửi/đọc, đọc từ mã client (G0 làn
`game/live-baccarat`), đối chiếu khung thật bàn 77778 (§3.0) và 5768 kết quả prod (§9); thiết kế server: `THIET-KE-BACCARAT-LIVE.md`. Bản
Live của họ Baccarat (CLAUDE.md §2, ngoại lệ bản Live).

## Mục lục
0. Nguồn và chữ viết tắt · 1. Khởi động trang · 2. Socket game: lệnh lên · 3. Socket game: khung xuống · 4. Trạng thái, đếm ngược, pha ·
5. Cửa và tỷ lệ như client hiện · 6. REST · 7. Chat · 8. Video · 9. `result_raw` của 324 · 10. Hũ · 11. Chưa xác minh (chờ khung thật)

## 0. Nguồn và chữ viết tắt

Mọi đường dẫn tính từ `Client/assets/c5_baccaratlivestream/_restored_scripts/` (repo client, `origin/main` `1e2b2e25`).

| Viết tắt | Tệp |
|---|---|
| CTL | `r000/C5_BaccaratLiveController.ts` |
| WSH | `r000/C5_BaccaratLiveWebSocketHandler.ts` · BWS = `r001/C5_BaseWebSocketHandler.ts` |
| DEF | `r001/C5BCRL_Define.ts` |
| INIT | `r001/C5_Initor.ts` · HTTP = `r001/C5_BaccBaseHttpNetwork.ts` · GB = `r001/C5_GameBridge.ts` |
| BB | `r000/C5_BaccaratLiveBetButton.ts` · BBB = `r001/C5_BaseBetButton.ts` |
| BHV / BHI / BHD | `r004/C5BCRL_BetHistoryView.ts` / `…ItemView.ts` / `…DetailItemView.ts` |
| SAV / SHV | `r005/C5BCRL_SessionAnalyticsView.ts` (cầu lớn + bảng đĩa) / `r006/C5BCL_SessionHistoryView.ts` (dải cầu trên bàn) |
| JV / JID | `r004/C5BCRL_JackpotView.ts` / `r004/C5BCRL_JackpotItemDetail.ts` |
| RV | `r004/C5BCRL_RankView.ts` (xếp hạng và top tip dùng chung lớp) |
| CC / CV / CWS | `r002/C5BCL_ChatController.ts` / `r002/C5BCL_ChatView.ts` / `r002/C5BCL_ChatWebSocketHandler.ts` |
| CM / SU | `r000/C5BCRL_CardManager.ts` / `r002/C5_StringUtils.ts` |
| SCENE | `../scenes/c5_baccarat_livestream.scene` |

Khung JSON phẳng, văn bản; client chỉ dùng JSON (`WSH:17`, `JSON.parse(e.data)`; không MessagePack). Họ B của C5 (cùng Sicbo 322,
`HUONG-DAN-VIET-GAME-LIVE.md` §7).

## 1. Khởi động trang

1. `INIT.start` → `getRemoteConfig` (INIT:32-46): `GET CONFIG_URL?t=<ms>`, không token; thân base64, giải bằng `atob` (HTTP:33-52). Thân
   rỗng hoặc lỗi ⇒ `n(null)` ⇒ trang đứng (không gọi gì tiếp).
2. `parseConfig` (INIT:48-59) — tên khoá đúng từng ký tự: `c5_bacclive_ws_url` → WEBSOCKET_URL, `api_domain` → ID_DOMAIN_URL,
   `sub_api_domain` → SUB_API_DOMAIN_URL, `sport_domain` → SPORT_DOMAIN_URL, `c5_bacclive_chat_ws_url` → CHAT_WEBSOCKET_URL,
   `c5_bacclive_stream_token_api_url` → STREAM_TOKEN_API_URL, `stream_name`, `stream_group_id`, `c5_bacclive_video_url_app` →
   STREAM_VIDEO_URL (chỉ bản native), **`entries_ratio` → ENTRIES_RATIO** (tỷ lệ hiện trên bàn và trong luật, §5). Khoá vắng ⇒ giữ mặc định
   (DEF:84-116 — endpoints.json, rồi `https://khong-cau-hinh.invalid/…`).
3. `getLoginInfo` (INIT:61-69) gọi `ID_DOMAIN_URL + "id?command=loginAccessToken"` (DEF:162-172) — **ta không có lệnh này** (Q10 = B: vá
   client lấy phiên sảnh, `THIET-KE-BACCARAT-LIVE.md` §8). Bản gốc ghi `GB.tokenExpireTime = data.expireIn` (mốc ms).
4. `getAgentLoginAccessToken` (INIT:71-78): `GET SPORT_DOMAIN_URL + "?command=get-token"` (DEF:178-180), header `Authorization` = access
   token trần (HTTP:90) ⇒ `{status:0, data:{token}}` ⇒ `GB.agentToken`, phát `C5_CONFIG_INITED`.
5. `CTL.onRemoteConfigLoaded` (CTL:319-327): lần đầu dựng bảng phỉnh `[1e4, 2e4, 5e4, 1e5, 2e5, 5e5, 1e6, 5e6, 1e7, 2e7, 5e7]` (CTL:236)
   và nhãn tỷ lệ (CTL:329-345); mở socket game `WEBSOCKET_URL + "?token=" + agentToken + "&tableId=77778&gameId=bacca_77778"`
   (DEF:182-184) ⇒ **`WEBSOCKET_URL` phải là đường socket trần**, không query. Callback mở: `tickingTime = (tokenExpireTime − now)/1000`.
6. `update` (CTL:857-858): `tickingTime ≤ 0` khi trang không ẩn ⇒ đặt 30 rồi phát `C5_ON_AGENT_TOKEN_EXPIRED` ⇒ xin vé lại (INIT:28).
   `tickingTime` không bao giờ giảm (chỉ gán ở CTL:315, 325) ⇒ chỉ kêu khi mốc hết hạn đã qua lúc nối: **`tokenExpireTime` = 0 (mặc định
   GB:27) làm trang xin vé lại ngay sau lần nối đầu** — vá phải đặt mốc (§8).
7. Mở trang: `onSubcription` (100) mới tắt màn tải (CTL:535).

Hằng: `GAME_ID = "bacca_77778"`, `TABLE_ID = "77778"`, `BRAND_GAME_ID = 324`, `ROOM_ID = "baccarat_77778"` (đè bằng `chatRoomId` của 100),
`STREAM_NAME = "XpjSI-G2lCE"`, `STREAM_GROUP_ID = "28859792-d423-45e9-ac2f-b4065415d93e"` (DEF:94-112) — khớp `C5GameOptions.cs:65-66`.

## 2. Socket game: lệnh lên

Mọi lệnh có `code`; `tableId`, `gameId` là hằng của bundle (WSH:59-123). `sendData` chỉ gửi khi socket mở (BWS:66-68) — không hàng đợi.

| code | Khi | Thân | Nguồn |
|---|---|---|---|
| 200 BET | bấm ô cược, đặt lại, x2 | `{code, tableId, bets:[{type, amount}], gameId}` — `type` là tên cửa trên dây (§5); một ô một dòng, đặt lại nhiều dòng | WSH:59-66, BB:75-85, CTL:775-794 |
| 201 TIP | chọn quà ở popup tip | `{code, roomId, tableId, amount, gameId}` | WSH:68-76, CTL:796-798 |
| 211 FETCH_BET_HISTORY | bấm "Lịch sử cược" | `{code, tableId, gameId}` (không trang) | WSH:78-84, CTL:736-738 |
| 216 FETCH_TOP_TIP | sau mỗi 100 | `{code, tableId, gameId, type:"day", date:"YYYY-MM-DD"}` (ngày theo giờ máy) | WSH:86-100, CTL:541 |
| 219 FETCH_JACKPOT_HISTORY | bấm biểu tượng hũ | `{code, gameId, tableId, page, pageSize}` | WSH:102-110, CTL:949-951 |
| 220 FETCH_JACKPOT_HISTORY_ITEM | bấm một lần nổ trong popup | `{code, gameId, tableId, roundId, includesPlayerBets:true, onlyJackpotWinners:true, playerBetsPageSize, playerBetsPage}` | WSH:112-123 |

Client tự chặn trước khi gửi (không cần server lặp lại, nhưng server vẫn xét — lõi `LiveBetAdmission`):
- `gameState ≠ BETTING` ⇒ "Hết thời gian cược!" (CTL:776, 793).
- Phỉnh > số dư hiển thị `GB.gold` ⇒ "Số dư không đủ để đặt cược!" (CTL:776, 792).
- Phỉnh + cược hiện có của ô > 500.000.000 ⇒ "Bạn không thể cược quá 500M một cửa!" (BB:78, CTL:769-773).
- Tip > `GB.gold` ⇒ "Số dư không đủ để tip!" (CTL:797).

## 3. Socket game: khung xuống

Mọi khung (kể cả lạ) làm client bấm lại đồng hồ "mất kết nối" (WSH:21, CTL:954-961): `repeat(5, delay 3 s, delay 3 s ⇒ reconnect)` ⇒
**im lặng 6 s là nối lại cùng URL** (CTL:967-973: xoá video, bật màn tải, đóng chat, `connect()`). Lõi gửi nhịp tim mỗi 1 s im lặng.

`"Anonymous" == user || code == 400` ⇒ đóng socket, xin vé mới (WSH:18-20) — lõi gửi cho vé chết.

| code | Client đọc | Bắt buộc | Nguồn |
|---|---|---|---|
| 100 SUBSCRIBE_INFO | `chatRoomId` (đè ROOM_ID), `user` (tên hiện), `history[]` `{result, roundId, roundNumber}` **mới nhất trước** (client `unshift` từng dòng ⇒ mảng cũ trước), `userBets{<cửa>: tiền}` | `history` có thể vắng; `chatRoomId` phải là phòng chat của ta | CTL:532-555 |
| 101 UPDATE_BET_INFO | `timer`, `state` (§4), `tableBets{<cửa>: tổng}`, `cards{P:[…],B:[…]}` (tuỳ), `roundNumber`, `players`, `dealerName`, `jackpotAmounts.jackpot`; khi chuyển sang `showResults`: `roundId`, `lastRoundId`, `result` | **`tableBets`** (CTL:618-620, `s[name]` ném nếu vắng), **`jackpotAmounts`** (CTL:639), **`roundId`/`lastRoundId` dạng `A-B`** ở lần đầu `showResults` (CTL:600-601, `split("-")[1]`) | CTL:586-640 |
| 102 BALANCE_UPDATE | — **không được xử lý** (WSH:21-56 không có nhánh): số dư chỉ đi qua REST refresh-money | — | WSH |
| 103 BET_RESPONSE | `bets{<cửa>: tổng của mình}` ⇒ đặt nhãn cược của mình, rồi refresh-money | `bets` | WSH:39-41, CTL:721-726 |
| 104 FINISH | `result`, `roundId`, `win{banker, player, tie, player_pair, banker_pair, jackpot}`, `isJackpot` | **`win`** (CTL:649-654 đọc từng ô; vắng ⇒ ném) | WSH:36-38, CTL:642-658 |
| 106 BET_HISTORY | `bets[]` dòng `{roundNumber, roundResult, status, betAmount, betOption, winAmount}` (§3.2) | `bets` mảng | WSH:42-44, CTL:740-763 |
| 111 NEW_SHOE_INSTALLED | `jackpotAmounts.jackpot`, `dealerName`; xoá cầu, xoá bàn, `players` "0" | khi gửi: `jackpotAmounts` | WSH:33-35, CTL:698-701 |
| 114 TOP_TIP | `data[]` `{displayName, amount}` ⇒ bảng top tip **và mở chat** (CC:82-89 `initChat`) | **`data` là mảng** — không có 114 thì chat không bao giờ mở | WSH:48-50, CC:82-89, RV:bindData |
| 116 SESSION_EXPIRED | xin vé mới | — | WSH:45-47 |
| 117 JACKPOT | `history.docs[]` `{id, number, result, createdAt (ISO UTC, client +7 giờ), jackpotProgressiveAmounts.jackpot}` | `history.docs` | WSH:51-53, JV:135-180 |
| 118 JACKPOT_ITEM | `detail.players.docs[]` `{displayName, betAmount, winJpAmount}` | `detail.players.docs` | WSH:54-55, JID:40-50 |
| 406 INSUFFICIENT_BET | `message`: `"Insufficient balance"` ⇒ hiện "Cược không hợp lệ", chữ khác hiện nguyên văn | `message` | WSH:28-32 |
| 107, 108, 109, 110, 112, 113, 115 | khai báo (DEF:52-60) nhưng **không xử lý** (upstream gửi 109 "Top winners" sau mỗi 104 — không gửi) | — | WSH |

### 3.0 Khung thật (bắt sống bàn 77778, 2026-11-16 16:11–16:17 UTC, phiên "game-live", socket chỉ-đọc riêng; tên người, token, `chatRoomId` đã che)

Tệp `H:\game-live\capture\c5-324-77778-2026-11-16T1611.jsonl` (408 khung: 100×1, 101×386, 104×6, 106, 109×6, 114, 117, 118).
- Mọi khung xuống mang `gameId: "lctp_baccarat_77778"`, `tableId: "77778"` — client không đọc hai ô này; URL và lệnh lên dùng `bacca_77778`.
- **100:** `{balance: 0, chatRoomId, code, gameId, history, jackpotAmounts:{jackpot}, players, qbPlayerCount, roundId, roundNumber, state,
  tableId, user, userBets:{}, user_uuid}` — `history` **10 ván, mới nhất trước** (`{result, roundId, roundNumber}`).
- **101 `betting`:** `{code, gameId, tableId, roundId, roundNumber, state, timer, dealerId, dealerName, players, qbPlayerCount,
  jackpotAmounts, tableBets, lastRoundId}` — `timer` 30 → 1, mỗi giây một khung; `tableBets` bắt đầu `{}`, sau đó đủ năm cửa.
- **101 `locked`:** `timer: 0`; `cards {P, B}` xuất hiện **trong pha này**: bốn lá đầu cùng lúc, lá thứ 3 Con rồi lá thứ 3 Cái cách nhau ~10 s.
- **101 `showResults`:** **không có `timer`**; `cards` cuối + `result`.
- **`roundId` = `"77778-<số dài>"`, `lastRoundId` = id của VÁN TRƯỚC ở mọi pha** (cả lúc `showResults`) ⇒ phép thử `roundId.B ⊇
  lastRoundId.B` của CTL:600-602 **không bao giờ đúng** với upstream: hoạt cảnh kết quả đến từ 104 (CTL:656), không từ 101.
- **104** (~0,3 s sau `showResults`): `{code, gameId, roundId, tableId, result, win_options:[…], isJackpot, win:{}}` — `win_options` liệt kê
  cửa thắng (vd. `["banker","player_pair"]`; client không đọc), `win:{}` với người không cược.
- **106:** `{code, message:"Bets history", gameId, tableId, bets:[]}` (người bắt không cược). **114:** `{code, gameId, tableId, message:"Top
  tips", data:[{displayName, amount}…]}`. **117:** `{code, message:"Jackpot history", gameId, tableId, history:{count, docs:[{id, number,
  tableId, gameId, gameName:"Baccarat", result, startTime, endTime (ms), dealerName, status:"CONCLUDED", jackpotAmounts, jackpotResultAmounts,
  jackpotProgressiveAmounts, bettingStartTime, bettingStopTime, createdAt, updatedAt, seqNo, jackpotWinnerCount}]}}`. **118:** `{code,
  message:"Round detail", …, detail:{<như một doc 117>, players:{count, docs:[{displayName, betAmount, winAmount, winJpAmount}]}}}`.

### 3.1 104 FINISH — điều client làm (CTL:642-658)

1. `parseRoundResult(result)` (§9), `roundNumber` lấy từ nhãn `#` đang hiện (CTL:645) ⇒ thêm vào cuối cầu, vẽ lại cầu (CTL:646-647).
2. Tổng `win` của sáu ô ⇒ `showResultText`: > 0 thì "+tiền" + tiếng thắng; luôn gọi refresh-money (CTL:515-525).
3. `showFinishGameFx`: sáng cửa thắng (+ cửa đôi theo cờ đôi), Hoà ⇒ ô Con và Cái của mình hiện "+cược" hoàn (CTL:708-719, BB:58-66).
4. `isJackpot` ⇒ hoạt cảnh hũ (CTL:657).

Ván không ai của ta cược vẫn cần 104 (cầu chỉ thêm ván qua 104 — CTL:646): gửi cho MỌI socket ở bàn, `win:{}` cho người không cược.

### 3.2 106 BET_HISTORY — gom dòng (CTL:740-763)

- Dòng **cùng `roundNumber` phải liền nhau**, ≤ 6 dòng một ván (CTL:747-757); mỗi dòng một cửa.
- `roundResult` phải đọc được (`parseRoundResult` gọi `split` — vắng ⇒ ném): **chỉ ván đã quyết toán**. Ván có `playerCards` và
  `bankerCards` mới thành mục (CTL:744).
- `isWin = status != "LOSE"` (CTL:746). Mục hiện: `#roundNumber`, lá hai bên (SU:143-150, CM:47-61), tổng cược, `Σ winAmount − Σ
  betAmount` có dấu (BHI:91-101) ⇒ **`winAmount` là tiền về gồm vốn** (0 khi thua). Chi tiết: mỗi cửa `betOption`, `betAmount`,
  `winAmount − betAmount` (BHD:47-71).
- Không phân trang: client dựng thêm ô khi cần (BHV:82-98).

## 4. Trạng thái, đếm ngược, pha (CTL:586-640)

| `state` (chữ trên dây) | Client làm |
|---|---|
| `betting` | từ `SHOW_RESULTS` ⇒ `startGame` ("Bắt đầu đặt cược!", xoá bàn); từ khác ⇒ `continueGame`; nhận cược (CTL:588-590, 557-569) |
| `locked` | lần đầu: tiếng dừng, "Ngưng đặt cược!", tắt nút đặt lại; đếm ngược 0 (CTL:592-597) |
| `showResults` | lần đầu: nếu `roundId.split("-")[1]` chứa `lastRoundId.split("-")[1]` ⇒ đọc `result`, sáng cửa thắng (CTL:598-610) |
| `changingDealer` / `tableClosed` | chỉ đổi trạng thái (không nhận cược) (CTL:611-616) |

- **Đếm ngược = `timer` của khung** (CTL:587, 812-814): client **không tự đếm** — một khung 101 mỗi giây là đồng hồ (nhịp tim của lõi).
- `cards` (khi video đã nạp): điểm hai bên gửi vào trang video `showPointPlayer` / `showPointBanker`; vắng ⇒ `"-1"` (ẩn) (CTL:621-634).
  Điểm = Σ `min(v, 10)` mod 10 (CTL:627-631).
- `lbl_sessionID = "#" + roundNumber`, `lbl_user_amount = players`, `lbl_dealerName = dealerName`, `lbl_jp = jackpotAmounts.jackpot`
  (CTL:636-639).
- Nút "đặt lại" / "x2": cược của ván trước (`my_bet`, theo thứ tự `betButtons` của scene: `banker, tie, player, banker_pair,
  player_pair`) chép lúc kết quả (CTL:571-576, 714).

## 5. Cửa và tỷ lệ như client hiện

| Cửa (dây, `EntryType` DEF:73-79) | Chữ | Nhãn tỷ lệ (bàn + popup luật) | Mặc định `ENTRIES_RATIO` (DEF:198-204) |
|---|---|---|---|
| `player` | Con | `"1:" + ratio` (CTL:329-345) | 2 |
| `banker` | Cái | | 1.95 |
| `tie` | Hoà | | 10 |
| `player_pair` | Con Đôi | | 13 |
| `banker_pair` | Cái Đôi | | 13 |

- Ảnh luật (`data/sprites/popup/rule/content_helpinfo_1.png`, `_2.png`): **"Tỷ lệ thanh toán đã bao gồm tiền cược"** ⇒ số là tiền về gồm
  vốn ("1 ăn N"). Hoà ⇒ cược Con và Cái **được hoàn**. Đôi: "2 lá đầu của CON hoặc CÁI là đôi (2 lá giống điểm nhau)". Luật rút lá thứ 3
  chuẩn punto banco (bảng trong ảnh `_2.png` = `Games.Baccarat.ThirdCardRule`).
- Bảng tỷ lệ của popup luật là các nhãn trong SCENE (`lbl_rate_con/cai/hoa/doi`, chữ mẫu "1 : 1", "1 : 0.95", "1 : 15") — runtime ghi đè
  bằng `ENTRIES_RATIO` (cặp đôi chỉ có một nhãn chung, lấy `banker_pair`).
- Tối thiểu mỗi cửa: nhãn SCENE `lbl_min_*` = **"10K"**; tối đa: `lbl_max_*` = **"Không giới hạn"**; trên bàn `lbl_limitBet` = "500M" và
  client chặn 500M một cửa (§2). Thời gian cược trong luật: `lbl_time` = "30" (giây).
- Phỉnh nhỏ nhất 10.000 (CTL:236) ⇒ mọi cược là bội của 10.000.
- **Upstream trả đúng mặc định client** (khung thật §3.0): CONFIG gốc không cần — 100 không mang `entries_ratio`; số của 109 "Top winners"
  (client không vẽ) là tiền về gồm vốn: ván Cái thắng 1.950.000 / 3.900.000 / 11.700.000 (= cược × 1,95), ván Con thắng 15.000.000 /
  2.000.000 (× 2), ván có Con đôi 5.200.000 (= 400.000 × 13, không chia hết cho 1,95); 118 của một ván nổ hũ: cược Con 3.000.000 ⇒
  `winAmount` 21.418.294 = 6.000.000 (× 2) + `winJpAmount` 15.418.294. Hoà (× 10) chưa gặp trong bản bắt.

## 6. REST

| Đường (bundle dựng) | Xác thực | Trả | Nguồn |
|---|---|---|---|
| `CONFIG_URL?t=` | không | base64(JSON) §1 | INIT:36-46 |
| `api_domain + "id?command=loginAccessToken"` | `Authorization` | — (vá bỏ, §8) | INIT:61-69 |
| `api_domain + "id?command=refreshToken&refreshToken=…"` | `Authorization` | `{status:0, data:{accessToken}}` khi một lời gọi trả `status:500` (tối đa 5 lần, cách 2 s) | HTTP:54-70, 141-156 |
| `sport_domain + "?command=get-token"` | `Authorization` | `{status:0, data:{token}}` | INIT:71-78 |
| `sub_api_domain + "gameapi/public/user/refresh-money"` | `Authorization` | `{status:0, data:{balance}}` — nguồn số dư duy nhất | DEF:174-176, CTL:278-291 |
| `sub_api_domain + "gameapi/public/ranking?gameId=324"` | `Authorization` | `{data:[{displayName, total}]}` (bảng thắng) | DEF:190-192, CTL:937-941, RV |
| `STREAM_TOKEN_API_URL` (POST) | `Authorization` | `{success:1, data:{token, url}}` (§8) | CTL:402-417 |

**Khác Sicbo (322):** Baccarat dựng refresh-money và ranking bằng `SUB_API_DOMAIN_URL + đường` THẲNG (DEF:174-176, 190-192) — không có
`getDomainUrl()` cắt tên miền như `C5SBL_Define.ts:212-238` ⇒ **không cần vá URL**: CONFIG đặt `sub_api_domain = https://<host>/api100/`
là đủ (`HUONG-DAN-VIET-GAME-LIVE.md` §2.9 nói họ B phải vá — đúng cho Sicbo, không đúng cho Baccarat).

## 7. Chat (socket riêng, họ B)

- Mở sau 114 (CC:82-89) bằng `CHAT_WEBSOCKET_URL + "?access_token=" + agentToken + "&room_id=" + ROOM_ID` (DEF:186-188). Mở ⇒ gửi
  `{type:"FRONT_ROOM_DATA"}` (CWS:41-45).
- Gửi câu: `{type:"FRONT_MESSAGE", gameId, body:{message, senderUserId: displayName, type:"MESSAGE"}}` (CWS:47-56); client chặn khi
  `gold ≤ 50.000` (CC:157); ô nhập dài nhất 100 (SCENE `cc.EditBox._maxLength`).
- Nhận: `BACK_ROOM_DATA` `body.messages[]` (lịch sử) · `BACK_USER_EVENT` `body{type:"DEALER_TIPS", senderFullName, message:"<tiền>-<nhãn>"}`
  ⇒ "… đã tip <nhãn>", và người tip là mình ⇒ refresh-money · `BACK_MESSAGE` `body{type:"MESSAGE", senderFullName, message}` · `PONG`
  (CWS:26-38, CC:95-129). Lõi lo hết phía server (`HUONG-DAN-VIET-GAME-LIVE.md` §2.7).
- 🔴 **Bẫy lịch sử rỗng** (cùng lỗi #36/#37): `CV.isUpdatable()` đòi `is_loaded_history` (CV:108-110), chỉ bật sau một lượt dàn trang có
  `is_chat_layout_dirty` (CV:103) — mà cờ này chỉ do `loadChatHistory`/`updateChat` đặt. Lịch sử rỗng ⇒ `onFetchChatBox` không gọi
  `loadChatHistory` (CC:118-122) ⇒ mọi dòng mới nằm trong `chatArray`, **không bao giờ vẽ**. Vá §8.

## 8. Video

`onSubcription` (100) ⇒ `getLiveStreamToken` (CTL:402-417): POST `{groupId, streamId, site}` ⇒ `success == 1` ⇒ `loadAutoSoundVideo(token,
url)` (vá #38): iframe đặt ngoài màn hình, 2 s sau `isLoadedWebView = true`, `update` kéo vào màn hình khi không popup nào che (CTL:466-481,
826-860) ⇒ **không dính lỗi lộ khung #40**. Vé, trang player, công tắc: của lõi (C3a.2) — làn không chạm hàm video.

**Chuyển tab** (bẫy #41): `onHideGame` xoá url iframe (CTL:299-305); `onShowGame` bật màn tải, xoá video lần nữa, xoá bàn, `connect()`
(CTL:307-317) ⇒ 100 mới ⇒ xin vé video mới, tải lại iframe. Bundle không có tín hiệu "video dừng" ⇒ vá kiểu #41 phải có đường hồi (§8 của
thiết kế).

## 9. `result_raw` của 324

Hợp đồng lõi (`THIET-KE-LIVE.md` §4.3; `C5Results.cs` giữ nguyên văn cho 324 — hai đường 104 và lịch sử 100 cho cùng chuỗi):
`W-P-<lá Con>-<lá Cái>-` , vd. `1-0-s1v7:s4v6:s3v5-s3v11:s4v1:s2v5-`.

Client đọc (`CTL.parseRoundResult` CTL:676-696, chép y ở JV:207-227):

| Phần | Nghĩa | Nguồn |
|---|---|---|
| `t[0]` = W | `1` Con thắng · `2` Cái thắng · `3` Hoà | CTL:684-693 |
| `t[1]` = P | cờ đôi: `0` không · `1` Con đôi · `2` Cái đôi · `3` cả hai | CTL:660-674, SAV:201 |
| `t[2]` | lá Con, `sXvY` nối `:` (2 hoặc 3 lá) | CTL:684, SU:143-150 |
| `t[3]` | lá Cái | CTL:684 |
| `t[4…]` | "đuôi" — client giữ (`tail`) mà không đọc; chuỗi thật kết thúc bằng `-` ⇒ `[""]` | CTL:682 |

- Lá: chất = **một ký tự** sau `s` (SU:147, `t[t.indexOf("s")+1]`), giá trị sau `v`. Chất: `1` bích · `2` cơ · `3` rô · `4` chuồn
  (CM:47-61); giá trị `1`..`13` = A..K.
- Ví dụ trên: Con 7+6+5 = 18 ⇒ 8, Cái J(0)+A+5 = 6 ⇒ Con thắng (`1`), không đôi (`0`); Con 7+6 = 3 rút, Cái 1 + lá thứ 3 Con (5) ⇒ rút — đúng
  bảng rút.
- **Dòng prod thật** (phiên "game-live", 2026-11-16, `game.live_round` 324): đuôi sau lá Cái **luôn rỗng**; tần suất W: `2` 2685 · `1` 2519 ·
  `3` 559 (Hoà ≈ 9,7 %). Mẫu soát tay khớp bảng rút chuẩn ở mọi dòng, và **`P = 1` là Con đôi** (`2-1-s1v5:s3v5-s3v1:s2v7-`: Con 5-5, Cái
  A-7 = 8 tự nhiên thắng; `1-1-s3v9:s4v9-s3v6:s1v5-`: Con 9-9). `time_bet` 30 (đôi khi 24), ván ~65–70 s, kết quả ghi ~48 s sau khi mở;
  `dealer_name` là tên dealer công khai (HONNEY, Andrea, Amelie…).
- **Đo trên TOÀN BỘ 5768 dòng prod** (session 714231..720011, xuất bởi phiên game-live 2026-11-16; bộ kiểm Python độc lập cài lại bảng rút):
  5768/5768 đúng dạng, đúng bảng rút lá thứ 3, bên thắng khớp điểm; **đôi = hai lá đầu CÙNG HẠNG** (821 dòng có hai lá đầu cùng điểm mà
  khác hạng, vd. 10 + K: cờ đều nói "không đôi") — đúng `Games.Baccarat.Coup.PlayerPair` của Kim Tài. Phân bố: W `1` 2520 · `2` 2689 · `3` 559;
  P `0` 4934 · `1` 385 · `2` 420 · `3` 29; số lá Con-Cái 2-2: 2100 · 2-3: 679 · 3-2: 1083 · 3-3: 1906. Đột biến bộ kiểm (bảng rút "Cái 3
  rút trừ khi lá thứ 3 Con là 7" ⇒ 56 dòng lệch; đôi theo điểm ⇒ 821 dòng lệch) — ĐỎ cả hai.

## 10. Hũ (🔴 chủ dự án 2026-11-17: hũ 324 là **HŨ THẬT** như 305/306 — thay Q11 "chỉ hiển thị" của 2026-11-12)

- Ảnh luật (`content_helpinfo_2.png`): nổ khi **một bên thắng tự nhiên bằng K + 9 đồng chất**; hoà tự nhiên không tính.
- Client: số hũ ở mọi 101 và 111 (`jackpotAmounts.jackpot`, **bắt buộc**), hoạt cảnh khi 104 `isJackpot`, phần thắng `win.jackpot`, popup
  lịch sử 117/118 (§3). Từ phần A hũ C5 của lõi (`34795fb2`, V433): gương ván giữ meter (`LiveDealerRound.JackpotAmount`) và cờ nổ
  (`IsJackpot`, từ 104 upstream); lần nổ được ghi vào `game.live_sunwin_pop` khi luật khai `ILiveJackpotRules` (bước B). 117 của ta: `{id: số
  ván Dealer (chuỗi), number, result, createdAt, jackpotProgressiveAmounts.jackpot}` — 220 gửi lại đúng `id` này (`JV:117`).
- Khung thật (§3.0): hũ upstream 117.640.080 lúc bắt; 117 có `count` 769 lần nổ, 10 lần gần nhất cách nhau 1–4 giờ, mỗi lần 51–94 triệu,
  10–74 người trúng. **Mọi lần nổ đều là bên thắng có hai lá đầu K + 9 cùng chất** (vd. `1-0-s2v13:s2v9-…`, `2-0-…-s3v13:s3v9-`, cả thứ tự
  9 trước K) — đúng ảnh luật; phần hũ chia theo tiền cược cửa thắng (118: 3.000.000 ⇒ 15.418.294, 1.000.000 ⇒ 5.139.431).

## 11. Chưa xác minh (chờ khung thật — đã nhờ phiên "game-live" bắt bàn 77778, 2026-11-16)

- ~~`roundId`/`lastRoundId`, `history`, `cards`, các pha, `entries_ratio`, nghĩa của số tiền~~ — **đã xác minh bằng khung thật** (§3.0, §4,
  §5). Pha đo được: `betting` ~29–30 s · `locked` 9–32 s (chia lá) · `showResults` ~9,4 s; ván ~60–70 s.
- Còn chưa thấy (6 phút bắt): `changingDealer`, `tableClosed`, 111 (đổi shoe); 104 của người CÓ cược (`win` có số) và Hoà × 10.
- ~~Định nghĩa đôi; mọi dòng prod khớp lá~~ — **đã xác minh 2026-11-16** trên 5768 dòng (§9): đôi = cùng hạng, 0 dòng lệch. Còn lại: chạy
  lại bằng bộ đọc C# của luật (G1) trên cùng tệp.
