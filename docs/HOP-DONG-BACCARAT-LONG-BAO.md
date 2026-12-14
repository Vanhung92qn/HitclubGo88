# Hợp đồng dây — BACCARAT LONG BẢO (gid 328, C5 bàn 77779)

Ngày: 2026-11-18 · Trạng thái: 🟢 HIỆN HÀNH — mọi khung, lệnh, khoá mà bundle `c5_baccaratlongbao` gửi/đọc, đọc từ mã client (G0 làn
`game/live-c5longbao`), đối chiếu khung thật bàn 77779 (§3.0) và 57 kết quả thật (§9); thiết kế server: `THIET-KE-BACCARAT-LONG-BAO.md`.
Bản Long Bảo của họ Baccarat, trên lớp tiền Live chung (CLAUDE.md §2, ngoại lệ bản Live). Khuôn: `HOP-DONG-BACCARAT-LIVE.md` (324, cùng họ C5 B).

## Mục lục
0. Nguồn và chữ viết tắt · 1. Khởi động trang · 2. Socket game: lệnh lên · 3. Socket game: khung xuống · 4. Trạng thái, đếm ngược, pha ·
5. Chín cửa và tỷ lệ như client hiện · 6. REST · 7. Chat · 8. Video và chuyển tab · 9. `result_raw` của 328 · 10. Hũ · 11. Khác 324 ở đâu ·
12. Chưa xác minh

## 0. Nguồn và chữ viết tắt

Mọi đường dẫn tính từ `Client/assets/c5_baccaratlongbao/_restored_scripts/` (repo client, `origin/main` `6b2a149b` = bản đang chạy prod). Bundle
này **chưa có vá nào** (#38–#51 không chạm nó).

| Viết tắt | Tệp |
|---|---|
| CTL | `r000/C5_BaccaratLiveLongBaoController.ts` |
| WSH | `r000/C5_BaccaratLiveLongBaoWebSocketHandler.ts` · BWS = `r001/C5_BaseWebSocketHandler2.ts` |
| BB | `r000/C5_BaccaratLiveLongBaoBetButton.ts` · CM = `r000/C5BCRLLB_CardManager.ts` |
| DEF | `r001/C5BCRLLB_Define.ts` |
| INIT | `r001/C5_Initor2.ts` · HTTP = `r001/C5_BaccBaseHttpNetwork2.ts` · GB = `r001/C5_GameBridge2.ts` |
| CC / CV / CWS | `r002/C5BCLLB_ChatController.ts` / `r002/C5BCLLB_ChatView.ts` / `r002/C5BCLLB_ChatWebSocketHandler.ts` |
| SU | `r002/C5_StringUtils2.ts` |
| BHI / BHD | `r004/C5BCRLLB_BetHistoryItemView.ts` / `r004/C5BCRLLB_BetHistoryDetailItemView.ts` |
| RV | `r004/C5BCRLLB_RankView.ts` (xếp hạng thắng và top tip dùng chung lớp) |
| SAV / SHV | `r005/C5BCRLLB_SessionAnalyticsView.ts` (cầu lớn + bảng đĩa) / `r006/C5BCLLB_SessionHistoryView.ts` (dải cầu trên bàn) |
| TIP | `r006/C5BCRLLB_TipItemView.ts` |
| SCENE | `../scenes/c5_baccarat_longbao.scene` |
| RULE | `../data/sprites/popup/rule/content_helpinfo_1.png` (ảnh luật, popup "Hướng dẫn") |

Khung JSON phẳng, văn bản; client chỉ dùng JSON (`WSH:17`, `JSON.parse(e.data)`). Họ B của C5 (cùng 322, 324 — `HUONG-DAN-VIET-GAME-LIVE.md` §7).

## 1. Khởi động trang

1. `INIT.start` → `getRemoteConfig` (INIT:32-46): `GET CONFIG_URL?t=<ms>`, không token; thân base64, giải bằng `atob` (HTTP:31-50). Thân rỗng
   hoặc lỗi ⇒ trang đứng.
2. `parseConfig` (INIT:48-60) — tên khoá đúng từng ký tự (KHÁC 324: tiền tố `c5_bacclivelongbao_`):

   | Khoá CONFIG | Gán vào | Ghi chú |
   |---|---|---|
   | `c5_bacclivelongbao_ws_url` | `WEBSOCKET_URL` | đường socket trần — client tự thêm query (DEF:180-182) |
   | `api_domain` | `ID_DOMAIN_URL` | client thêm `id` (DEF:160-162) |
   | `sub_api_domain` | `SUB_API_DOMAIN_URL` | refresh-money, ranking dựng THẲNG từ đây (DEF:172-174, 188-190) |
   | `sport_domain` | `SPORT_DOMAIN_URL` | `?command=get-token` (DEF:176-178) |
   | `c5_bacclivelongbao_chat_ws_url` | `CHAT_WEBSOCKET_URL` | |
   | `c5_bacclivelongbao_stream_token_api_url` | `STREAM_TOKEN_API_URL` | |
   | `stream_name`, `stream_group_id` | `STREAM_NAME`, `STREAM_GROUP_ID` | mặc định `XpjSI-Tct8l`, `7d6aab0a-…` (DEF:114-116) |
   | `c5_bacclivelongbao_video_url_app`, `c5_bacclivelongbao_video_url_web` | `STREAM_VIDEO_URL`, `STREAM_VIDEO_URL_WEB` | khoá video — của lõi, làn không gửi |
   | `entries_ratio` | `ENTRIES_RATIO` | tỷ lệ in trên bàn (§5); mặc định của bundle SAI cho 328 |

3. `getLoginInfo` (INIT:62-70) gọi `ID_DOMAIN_URL + "id?command=loginAccessToken"` (DEF:168-170) — **ta không có lệnh này** (Q10 = B của lõi:
   vá client lấy phiên sảnh, `THIET-KE-BACCARAT-LONG-BAO.md` §8.3).
4. `getAgentLoginAccessToken` (INIT:72-79): `GET SPORT_DOMAIN_URL + "?command=get-token"`, header `Authorization` = access token trần (HTTP:87) ⇒
   `{status:0, data:{token}}` ⇒ `GB.agentToken`, phát `C5_CONFIG_INITED`.
5. `CTL.onRemoteConfigLoaded` (CTL:305-308): lần đầu dựng bảng phỉnh `[1e4, 2e4, 5e4, 1e5, 2e5, 5e5, 1e6, 5e6, 1e7, 2e7, 5e7]` (CTL:220) và nhãn
   tỷ lệ (CTL:310-326); mở socket game `WEBSOCKET_URL + "?token=" + agentToken + "&tableId=77779&gameId=bacca_77779"` (DEF:180-182).
6. **Không có** `tokenExpireTime` / `tickingTime` (khác 324: CTL không kiểm hạn vé, `update` CTL:841-845 chỉ lo video) ⇒ vé chết chỉ được biết qua
   khung `user: "Anonymous"` (WSH:18) hoặc 116.
7. `onSubcription` (100) gọi refresh-money, xin vé video, gửi 216 (CTL:502-510).

Hằng (DEF): `GAME_ID = "bacca_77779"` (:98), `BRAND_GAME_ID = 328` (:100), `TABLE_ID = "77779"` (:102), `ROOM_ID = "baccarat_77779"` (:110, đè bằng
`chatRoomId` của 100, CTL:505). Sảnh: `Define.ts:418` (`C5_BACCARAT_LONGBAO: 328`), `GameInfo.ts:146` (bundle `c5_baccaratlongbao`, scene
`c5_baccarat_longbao`), ô sảnh `ico-game-pack/data/prefabs/ico_c5-baclongbao.prefab` (`gameID: 328`).

## 2. Socket game: lệnh lên

`sendData` chỉ gửi khi socket mở (BWS:66-68) — không hàng đợi. **Ba lệnh không mang `gameId`** (khác 324): seat không dựa vào nó.

| code | Khi | Thân | Nguồn |
|---|---|---|---|
| 200 BET | bấm ô cược, đặt lại, x2 | `{code, tableId, bets:[{type, amount}]}` — `type` là tên cửa trên dây (§5); một ô một dòng; đặt lại / x2 nhiều dòng | WSH:52-58, BB:128-138, CTL:758-776 |
| 201 TIP | chọn quà ở popup tip | `{code, roomId, tableId, amount}` — `amount` một trong 12 quà (§7) | WSH:60-67, TIP, CTL:778-780 |
| 211 FETCH_BET_HISTORY | bấm "Lịch sử cược" | `{code, tableId}` | WSH:69-74, CTL:719-721 |
| 216 FETCH_TOP_TIP | sau mỗi 100 | `{code, tableId, type:"day", gameId:"bacca_77779", date:"YYYY-MM-DD"}` (ngày giờ máy) | WSH:76-90, CTL:509 |

Client tự chặn trước khi gửi (server vẫn xét — `LiveBetAdmission` của lõi):
- `gameState ≠ BETTING` ⇒ "Hết thời gian cược!" (CTL:759).
- Phỉnh > `GB.gold` ⇒ "Số dư không đủ để đặt cược!" (CTL:759, 775).
- Phỉnh + cược hiện có của ô > 500.000.000 ⇒ "Bạn không thể cược quá 500M một cửa!" (BB:131, CTL:752-756).
- Tip > `GB.gold` ⇒ "Số dư không đủ để tip!" (CTL:779).
- Không có lệnh 219/220 (bundle không có hũ — §10).

## 3. Socket game: khung xuống

Mọi khung (kể cả lạ) làm client bấm lại đồng hồ mất kết nối (WSH:20, CTL:937-949): `repeat(5, delay 3 s, delay 3 s ⇒ reconnect)` ⇒ **im 6 s là
nối lại cùng URL**; `reconnect` (CTL:955-959) xoá video, đóng chat, `connect()`. Lõi gửi nhịp tim mỗi 1 s im lặng.
`"Anonymous" == user` ⇒ phát vé hết hạn, đóng socket (WSH:18) — khung 400 `{code:400, user:"Anonymous"}` của lõi khớp.

| code | Client đọc | Bắt buộc | Nguồn |
|---|---|---|---|
| 100 SUBSCRIBE_INFO | `chatRoomId` (đè ROOM_ID), `user` (tên hiện), `history[]` `{result, roundId, roundNumber}` **mới nhất trước** (client `unshift`), `userBets{<cửa>: tiền}` | **`history`** (CTL:511 `forEach` — vắng ⇒ ném); `chatRoomId` phải là phòng của ta | CTL:502-522 |
| 101 UPDATE_BET_INFO | `timer`, `state` (§4), `tableBets{<cửa>: tổng}`, `multipliers`, `playerCards`, `bankerCards` (chuỗi), `roundNumber`, `players`, `dealerName`; chỉ ở `showResults`: `roundId`, `lastRoundId`, `result` | **`tableBets`** (CTL:583-586, vắng ⇒ ném); `playerCards` + `bankerCards` **cùng có** khi một trong hai khác rỗng (CTL:598-600, `e.playerCards.split` ném nếu vắng) | CTL:551-620 |
| 102 BALANCE_UPDATE | **không xử lý** (WSH:16-50): số dư chỉ qua REST refresh-money | — | WSH |
| 103 BET_RESPONSE | `bets{<cửa>: tổng của mình}` ⇒ nhãn cược của mình, refresh-money | `bets` | WSH:38-40, CTL:712-717 |
| 104 FINISH | `result`, `roundId`, `win{<9 cửa>}`, `win_options[]` | **`win`** (CTL:631-640) và **`win_options`** mảng (CTL:705, `.length`) — vắng ⇒ ném | WSH:35-37, CTL:622-643, 698-710 |
| 106 BET_HISTORY | `bets[]` `{roundNumber, roundResult, status, betAmount, betOption, winAmount}` (§3.2) | `bets` mảng | WSH:41-43, CTL:723-746 |
| 111 NEW_SHOE_INSTALLED | (không đọc ô nào) xoá cầu, xoá bàn, `players` "0", `gameState = LOCKED` | — | WSH:32-34, CTL:689-691 |
| 114 TOP_TIP | `data[]` `{displayName, amount}` ⇒ bảng top tip (RV `bindData`) **và mở chat** (CC:83-89) | **`data` mảng** — không có 114 thì chat không mở | WSH:47-48 |
| 116 SESSION_EXPIRED | xin vé mới | — | WSH:44-45 |
| 406 INSUFFICIENT_BET | `message`: `"Insufficient balance"` ⇒ "Cược không hợp lệ", chữ khác hiện nguyên văn | `message` | WSH:27-31 |
| 105, 107–110, 112, 113, 115, 117 | khai báo (DEF:44-64), **không xử lý** (upstream gửi 109 "Top winners" sau 104) | — | WSH |

### 3.0 Khung thật (bắt sống bàn 77779, 2026-11-17 06:43 UTC, phiên "game-live", socket chỉ-đọc; tên người, token, `chatRoomId` đã che)

Tệp `H:\game-live\capture\c5-longbao-77779-2026-11-17T0643.jsonl` (+ `.summary.txt`): 100×1, 101×239, 104×3, 106, 109×3, 111×62, 114, 404 (lệnh 219
⇒ "Invalid command": bàn không có hũ).
- Khung xuống mang `gameId: "lctp_baccarat_77779"`, `tableId: "77779"` — client không đọc; URL và 216 dùng `bacca_77779`.
- **100:** `{code, gameId, tableId, user, user_uuid, balance: 0, roundNumber, roundId, state, history, players, qbPlayerCount, chatRoomId, userBets:{}}` —
  `history` **54 ván, mới nhất trước**. Không `jackpotAmounts`.
- **101:** `{code, gameId, tableId, roundId, roundNumber, state, playerCards, bankerCards, timer?, dealerId, dealerName, players, qbPlayerCount,
  tableBets, lastRoundId, multipliers, result?}`.
  - `betting`: `timer` 30 → 1 mỗi giây, `tableBets` từ `{}`, `multipliers: {}`.
  - `locked` (~5–6 s): **không `timer`**; `multipliers` lightning xuất hiện ở đây (vd `{"tie": 15}`, `{"player_pair": 20}`, `{"either_pair": 20}`).
  - `waiting` (~20–35 s, chia bài): `timer: 0`; `playerCards`/`bankerCards` lớn dần từng lá (`"s4v12"` → `"s4v12-s3v5"` → …).
  - `result` (~6 s tới `betting` kế): không `timer`; khung đầu có `result`, khung sau không.
  - Ván ~60–75 s. `roundId` = `"77779-<số dài>"`, `lastRoundId` = id ván TRƯỚC ở mọi pha.
- **104** (~0,3 s sau `result`): `{code, gameId, roundId, tableId, result, cards:{player:[…], banker:[…]}, win:{}, win_options:[…], multipliers}` —
  `win_options` dạng `"banker"`, `"banker_pair"`, `"either_pair"`, `"banker_dragon:natural_win"` (tên:loại, không số trả).
- **111 = đổi shoe** (`{code, state:"locked", dealerName, players, gameId}`): 62 khung, MỖI GIÂY từ 06:44:32 tới 06:45:33 — quãng nghỉ 66 s giữa
  kết quả ván 242738 và lúc mở 242739 (các quãng khác ~6 s); số ván KHÔNG về 0 sau shoe mới. Client gặp 111 khi `gameState != LOCKED` (sau 104 là
  `SHOW_RESULTS`) thì XOÁ cầu, dọn bàn, `players` "0", đặt LOCKED (CTL:689-691) ⇒ các 111 sau không làm gì ⇒ **cầu upstream là cầu của shoe đang
  chơi**. `history` của 100 lúc bắt = 54 ván 242684…242737 = đúng các ván của shoe đó (shoe đổi ngay sau 242738) ⇒ upstream gửi lịch sử theo shoe,
  không theo số cố định. Gương ván của lõi không ghi 111 (feed bỏ qua, `C5FeedClient.cs` `HandleAsync`).
- 106 `{bets: []}`, 114 `{message:"Top tips", data:[{displayName, amount}…]}`.

### 3.1 104 FINISH — điều client làm (CTL:622-643, 698-710)

1. `parseRoundResult(result)` (§9), `roundNumber` lấy từ nhãn `#` đang hiện (CTL:626) ⇒ thêm cuối cầu, vẽ lại (CTL:629-630).
2. Tổng `win` của 9 cửa ⇒ `showResultText`: > 0 thì "+tiền" + tiếng thắng; luôn refresh-money sau 0,5 s (CTL:483-494).
3. `showFinishGameFx` (CTL:698-710), với `i` = chuỗi `result` nguyên văn:
   - chuỗi chứa `"tie"` ⇒ **mọi ô không phải Long Bảo** có cược của mình hiện "+<cược của ô>" (BB:74-98 `refundMoney`) — Con, Cái, cả Hoà và các
     ô đôi; hai ô Long Bảo chỉ hiện hoàn khi chuỗi chứa `"natural_tie"`. (Lỗi hiển thị gốc: ô đôi thua vẫn hiện "+cược" trong ván Hoà — tiền
     vẫn theo luật; xem `THIET-KE` Q9.)
   - mỗi phần tử `win_options` tách `:`, phần đầu trùng tên ô ⇒ ô sáng; ván Hoà không sáng hai ô Long Bảo.
   - `doCacheBet` chép cược ván này cho nút "Đặt lại" / "X2" (CTL:536-541).
4. Ván không ai của ta cược vẫn cần 104 (cầu chỉ thêm ván qua 104): gửi cho MỌI socket ở bàn, `win:{}` cho người không cược.

### 3.2 106 BET_HISTORY — gom dòng (CTL:723-746)

- Bỏ dòng `status == "RUNNING"` (CTL:724). Dòng **cùng `roundNumber` liền nhau**, ≤ **9 dòng một ván** (CTL:730, khác 324: 6); mỗi dòng một cửa.
- `roundResult` phải đọc được (`parseRoundResult` tách `|` — chuỗi không có hai `|` ⇒ ném) và có lá hai bên (CTL:727) ⇒ **chỉ ván đã quyết toán**.
- `isWin = status != "LOSE"` của dòng đầu (CTL:729). Mục hiện: `#roundNumber`, lá hai bên (SU:113-120, CM:47-60), tổng cược, `Σ winAmount −
  Σ betAmount` có dấu (BHI:78-112) ⇒ **`winAmount` là tiền về gồm vốn** (0 khi thua). Chi tiết mỗi cửa: biểu tượng cửa (BHD:69-98), cược,
  `winAmount − betAmount`, **`"X" + winAmount / betAmount`** (BHD:101 — bội số do server quyết, không đọc từ chuỗi kết quả).

## 4. Trạng thái, đếm ngược, pha (CTL:551-620)

| `state` | Client làm |
|---|---|
| `betting` | từ `SHOW_RESULTS` ⇒ `startGame` ("Bắt Đầu Đặt Cược!", `resetUI`); từ khác (trừ BETTING) ⇒ `continueGame`; nhận cược (CTL:554-557, 524-534) |
| `locked` | lần đầu: tiếng dừng, "Ngưng Đặt Cược!", tắt "Đặt lại"; đếm ngược 0 (CTL:558-562) |
| `showResults` | lần đầu: nếu `roundId.split("-")[1]` chứa `lastRoundId.split("-")[1]` ⇒ đọc `result`, sáng cửa (CTL:563-575) — ĐÒI `roundId`, `lastRoundId` |
| `changingDealer` / `tableClosed` | chỉ đổi trạng thái (CTL:576-580) |
| khác (`waiting`, `result` của upstream 328) | **không có nhánh**: chỉ `current_count_down = timer` (CTL:553) |

- **Đếm ngược = `timer` của khung** (CTL:553, 582, 794-795): client không tự đếm — nhịp tim 1 s của lõi là đồng hồ. `timer` vắng ⇒ không vẽ lại.
- `timer` 30 ⇒ `resetUI`; 30 hoặc 29 ⇒ ẩn hệ số lightning (CTL:796-798). Giờ khoá của ta sớm hơn Dealer 3 s ⇒ `timer` không bao giờ tới 30 ⇒ bàn chỉ
  được dọn bằng `startGame` (đi qua `SHOW_RESULTS`, tức 104 — §3.1).
- `multipliers` khác rỗng ⇒ ô có tên trùng khoá hiện "X<hệ số>" + hoạt cảnh (CTL:587-597, BB:66-72); `perfect_pair` khớp khoá chứa
  `"perfect_pair"` (CTL:592-593). Vắng hoặc `{}` ⇒ không gì.
- Lá: khi video đã nạp và có lá ⇒ điểm hai bên gửi vào trang video `showPointPlayer` / `showPointBanker` (CTL:598-610; điểm = Σ `min(v,10)`
  mod 10); hai chuỗi `""` ⇒ `"-1"` (ẩn) (CTL:611-612).
- `lbl_sessionID = "#" + roundNumber`, `lbl_user_amount = players`, trang video `setDealerName(dealerName)` (CTL:617-619).
- "Đặt lại" / "X2": cược ván trước theo thứ tự `betButtons` của SCENE (§5), chép lúc kết quả (CTL:536-541, 762-776).

## 5. Chín cửa và tỷ lệ như client hiện

| Cửa (dây, `EntryType` DEF:73-83) | Chữ (RULE) | Trả gồm vốn (RULE "TRẢ THƯỞNG") | Thứ tự `betButtons` (SCENE) |
|---|---|---|---|
| `player` | Con | 1 ăn 2 | 3 |
| `banker` | Cái | 1 ăn 1.95 | 1 |
| `tie` | Hoà | 1 ăn 9 | 2 |
| `player_pair` | Con Đôi | 1 ăn 12 | 5 |
| `banker_pair` | Cái Đôi | 1 ăn 12 | 4 |
| `either_pair` | Đôi Bất Kỳ | 1 ăn 6 | 7 |
| `perfect_pair` | Đôi Hoàn Hảo | 1 ăn 25 (một bên) · 1 ăn 200 (cả hai bên) | 9 |
| `player_dragon` | Con Long Bảo | thắng tự nhiên (8–9): 1 ăn 2 · thắng không tự nhiên cách 4–9 điểm: 1 ăn 2–31 · Hoà tự nhiên: hoàn tiền | 8 |
| `banker_dragon` | Cái Long Bảo | như trên | 6 |

- RULE: "Nếu 2 lá đầu đạt 8 hoặc 9 thì thắng tự nhiên… Hai bên có cùng điểm thắng tự nhiên thì HÒA, 9 điểm thắng 8 điểm"; luật rút lá thứ 3 =
  `Games.Baccarat.ThirdCardRule` (bảng trong RULE trùng từng dòng). Mục "SIÊU THẮNG LỚN": "ngẫu nhiên tăng thưởng ở một số cửa, tối đa 100 lần" =
  `multipliers` (§4). Hoà ⇒ Con, Cái hoàn: RULE không ghi chữ, nhưng client vẽ hoàn (CTL:704) và upstream không liệt kê Con/Cái thắng.
- Long Bảo cách 4–9: chỉ RULE "2–31"; số từng mức đo ở upstream (§9): 4 ⇒ 2, 5 ⇒ 3, 6 ⇒ 5, 7 ⇒ 7, 9 ⇒ 31; **8 chưa thấy** (§12).
- Nhãn tỷ lệ chạy theo `ENTRIES_RATIO` (CTL:310-326): SCENE gắn `lbl_ratios_player` = `lbl_con_ratio` + `lbl_rate_con` ("1 : 1"), `_banker` =
  `lbl_cai_ratio` + `lbl_rate_cai` ("1 : 0.95"), `_tie` = `lbl_hoa_ratio` + `lbl_rate_hoa` ("1 : 15"), `_player_pair` = `lbl_con_doi_ratio`,
  `_banker_pair` = `lbl_cai_doi_ratio` + `lbl_rate_doi` ("1 : 15"). Bốn cửa mới không có nhãn chạy (tỷ lệ in sẵn trong ảnh bàn).
- 🔴 **Mặc định `ENTRIES_RATIO` của bundle là của 324** (DEF:196-202: `tie: 10`, `player_pair: 13`, `banker_pair: 13`) — sai với RULE và upstream
  328 (Hoà 9, đôi 12) ⇒ CONFIG PHẢI gửi `entries_ratio` `{player: 2, banker: 1.95, tie: 9, player_pair: 12, banker_pair: 12}`.
- Phỉnh nhỏ nhất 10.000 (CTL:220) ⇒ mọi cược là bội của 10.000; tối đa 500M một cửa (BB:131). SCENE không có nhãn tối thiểu / tối đa.

## 6. REST

| Đường (bundle dựng) | Xác thực | Trả | Nguồn |
|---|---|---|---|
| `CONFIG_URL?t=` | không | base64(JSON) §1 | INIT:36-46 |
| `api_domain + "id?command=loginAccessToken"` | `Authorization` | — (vá bỏ) | INIT:62-70 |
| `api_domain + "id?command=refreshToken&refreshToken=…"` | `Authorization` | `{status:0, data:{accessToken}}` khi lời gọi trả `status: 500` (tối đa 5 lần **cả đời trang**, cách 2 s) | HTTP:52-91, 137-149 |
| `sport_domain + "?command=get-token"` | `Authorization` | `{status:0, data:{token}}` | INIT:72-79 |
| `sub_api_domain + "gameapi/public/user/refresh-money"` | `Authorization` | `{status:0, data:{balance}}` — nguồn số dư duy nhất | DEF:172-174, CTL:268-281 |
| `sub_api_domain + "gameapi/public/ranking?gameId=328"` | `Authorization` | `{data:[{displayName, total}]}` | DEF:188-190, CTL:925-928, RV `bindAndShow` |
| `STREAM_TOKEN_API_URL` (POST `{groupId, streamId, streamName, site}`) | `Authorization` | `{success:1, data:{token}}` — client chỉ đọc `token` (§8) | CTL:419-436 |

- Như 324: refresh-money và ranking dựng THẲNG từ `sub_api_domain` ⇒ không vá URL; CONFIG đặt `sub_api_domain = https://<host>/api100/`.
- 🔴 **Làm mới token kẹt** (bẫy (1)): `retryCount` tĩnh chỉ tăng (HTTP:65) ⇒ sau lần làm mới thứ 5 của đời trang (access token sống 15 phút ⇒ ~75
  phút) mọi `status: 500` bị nuốt, số dư đứng; làm mới hỏng không báo lời gọi gốc — như #45 K2 (327). Vá §8.3 của thiết kế.

## 7. Chat (socket riêng, họ B)

- Mở sau 114 (CC:83-89) bằng `CHAT_WEBSOCKET_URL + "?access_token=" + agentToken + "&room_id=" + ROOM_ID` (DEF:184-186). Mở ⇒ `{type:
  "FRONT_ROOM_DATA"}` (CWS:44-48).
- Gửi câu: `{type:"FRONT_MESSAGE", body:{message, senderUserId: displayName, type:"MESSAGE"}}` (CWS:50-59; không `gameId`). Client chặn
  `gold <= 50.000` ("Số dư phải nhiều hơn 50.000đ để có thể chat!") và **câu ≥ 50 ký tự** ("Bạn không thể spam chat!") (CC:165-168; ô nhập
  SCENE `_maxLength` 100). ⇒ luật phòng: số dư ≥ 50.001, dài nhất **49**.
- Nhận: `BACK_ROOM_DATA` `body.messages[]` · `BACK_USER_EVENT` `body{type:"DEALER_TIPS", senderFullName, message:"<tiền>-<nhãn>"}` ⇒ "… đã tip
  <nhãn>" (CC:95-106), người tip là mình ⇒ refresh-money (CC:121-123) · `BACK_MESSAGE` `body{type:"MESSAGE", senderFullName, message}` · `BACK_ERROR`
  (`USER_BLOCKED`, `USER_REMOVED`) · `PONG` (CWS:27-41). Lõi lo hết phía server (`HUONG-DAN-VIET-GAME-LIVE.md` §2.7).
- Quà tip (TIP `tipAmount`, SCENE): 1K 5K 10K 20K 50K 100K 200K 500K 1M 5M 10M 20M — đúng bộ C5 của lõi.
- 🔴 **Bẫy lịch sử rỗng** (như #36/#37/#46/#48): `CV.isUpdatable()` đòi `is_loaded_history` (CV:115-117), chỉ bật sau một lượt dàn trang dirty
  (CV:110); lịch sử rỗng ⇒ `onFetchChatBox` không gọi `loadChatHistory` (CC:117) ⇒ mọi dòng mới nằm mãi trong `chatArray`.
- 🔴 **Bẫy vẽ chồng khi nối lại** (như #48 `68db3ad8`): mỗi lần nối lại phòng gửi lại cả lịch sử; `onFetchChatBox` đẩy từng dòng qua
  `addChatMessage` / `addNotiMessage` (CC:116), vẽ ngay khi khung đã nạp ⇒ mỗi dòng đã hiện vẽ thêm một lần.

## 8. Video và chuyển tab

- `onSubcription` ⇒ `getLiveStreamToken` (CTL:419-436): POST ⇒ `success == 1` ⇒ `loadAutoSoundVideo(data.token)` (CTL:438-448): iframe ngoài màn hình,
  2 s sau `isLoadedWebView = true`, `update` kéo vào khi không popup nào che (CTL:811-845) ⇒ **không dính lỗi lộ khung #40**.
- `getWebViewUrl` (CTL:450-457): `location.href` (bỏ query) + `STREAM_VIDEO_URL_WEB` + `?stream-name=…&jwtoken=…&groupID=…&muted=0|1&platform=browser`
  — **trang trên tên miền của ta**. Vé C5 khoá tên miền operator (V-B, `THIET-KE-LIVE.md` §6.3) ⇒ bundle chưa có vá #38 thì video không phát. Lõi
  trả `data.url` = trang operator (tuyệt đối, không query) ở `/gw/live/c5/stream-token` khi ghép đúng `groupId` + `streamId` với `C5GameOptions`.
- **Chuyển tab** (bẫy (6)): `onHideGame` (CTL:289-294) chỉ tắt tiếng, KHÔNG đóng socket, KHÔNG xoá video (như Sicbo, khác 324); `onShowGame`
  (CTL:296-303) **xoá video** (`cleanUpWebView`), dọn bàn, `connect()` ⇒ 100 mới ⇒ vé video mới, tải lại iframe; chat mở lại sau 114 ⇒ bẫy vẽ chồng
  §7. Bundle không có tín hiệu "video dừng".

## 9. `result_raw` của 328

Giữ **nguyên văn chuỗi upstream** (`C5Results.Canonical` mặc định; hai đường 104 / lịch sử 100 — chờ phiên game-live xác nhận cùng chuỗi, §12):

```
<lá Con>|<lá Cái>|<mục>-<mục>-…
lá   = sXvY nối '-' (2 hoặc 3 lá theo thứ tự chia), X chất 1 bích · 2 cơ · 3 rô · 4 chuồn (CM:47-60), Y 1..13 = A..K
mục  = <cửa>:<loại>:<trả>      (loại rỗng ⇒ "<cửa>::<trả>")
```

Ví dụ: `s4v12-s3v5-s1v12|s4v8-s2v8|banker::1.95-banker_pair::12-either_pair::6` (Con Q-5-Q = 5, Cái 8-8 = 6 ⇒ Cái thắng, Cái đôi).

**Client đọc** (`parseRoundResult` CTL:661-687, chép y ở lịch sử): `split("|")` ⇒ lá Con, lá Cái, phần mục; **bên thắng = mục ĐẦU** (`r.toString().split("::")[0]`
chứa `player` / `banker` / `tie` — CTL:669-677); cờ đôi từ chuỗi con `player_pair` / `banker_pair` (1 / 2 / 3, CTL:682-685) ⇒ cầu (SAV:210, 261; SHV:56).
Client **không đọc số trả** (bội số lịch sử do server gửi, BHD:101) ⇒ mục chính phải đứng đầu, số không cần đúng.

**Mục đã thấy** (57 ván phân biệt: 54 lịch sử + 3 trực tiếp; số = tiền về gồm vốn, **lightning đã nhân sẵn**):

| Mục | Khi (dựng lại từ lá) | Số đã thấy |
|---|---|---|
| `player::` · `banker::` · `tie::` | bên thắng (đúng một mục, luôn đầu) | 2 · 1.95 · 9, **20** (lightning) |
| `player_pair::` · `banker_pair::` | hai lá đầu bên đó cùng HẠNG | 12 |
| `either_pair::` | bên nào cũng được, hai lá đầu cùng hạng | 6, **15** (lightning) |
| `perfect_pair:1_pair:` | đúng một bên có hai lá đầu cùng hạng VÀ cùng chất | 25 |
| `<bên>_dragon:natural_win:` | bên thắng thắng tự nhiên (hai lá, 8–9) | 2 |
| `<bên>_dragon:dragon_N:` | bên thắng KHÔNG tự nhiên, cách N ∈ 4..9 điểm (dưới 4 ⇒ không mục) | 4:2 · 5:3 · 6:5 · 7:7 · 8:11 · 9:31 |
| `player_dragon:natural_tie:` + `banker_dragon:natural_tie:` | Hoà tự nhiên (hai bên cùng 8 hoặc cùng 9 trên hai lá): **cả hai** mục, sau `tie::` | 1 (hoàn) |

- Kiểm độc lập (Python, cài lại bảng rút + các định nghĩa trên, 2026-11-18): **57/57** ván đúng bảng rút và **tập mục khớp từng ván** (0 lệch).
  Tệp: `H:\game-live\capture\c5-longbao-77779-2026-11-17T0643.jsonl`.
- **Bản bắt giữa chừng 2026-11-18** (game-live, 5,5 giờ, 335 ván; `H:\game-live\capture\c5-longbao-77779-interim-2026-11-18T0816.summary.txt`):
  - Hoà tự nhiên 6/6 ván đúng một dạng `…|tie::9-player_dragon:natural_tie:1-banker_dragon:natural_tie:1`, `win_options`
    `["tie","player_dragon:natural_tie","banker_dragon:natural_tie"]`; 26 ván Hoà thường không có mục Long Bảo nào.
  - `player_dragon:dragon_8:11` (1 ván: `s3v9-s4v6-s3v4|s3v1-s2v10-s4v13|player::2-player_dragon:dragon_8:11`).
  - Lightning THAY số trả trong chuỗi, chỉ khi cửa được nhân cũng thắng (`tie::20`, `banker_pair::20`, `player_pair::50`); không ghi kèm số gốc.
  - Hai lá đầu trùng hẳn nhau có thật (shoe 8 bộ: `s4v2-s4v2-…`, Đôi Hoàn Hảo `1_pair`).
- Đôi hoàn hảo hai bên: `perfect_pair:2_pairs:200` (Live 328, phiên 276920, lead chung đọc trên prod 2026-12-14): `s3v13-s3v13-s1v4|s3v8-s3v8|banker::1.95-banker_pair::12-either_pair::6-player_pair::12-perfect_pair:2_pairs:200`.

## 10. Hũ

Không có: bundle không có khung / lệnh hũ (WSH:16-50 không có 117/118; không `jackpotAmounts`); upstream trả 404 cho 219. `C5GameOptions` của 328
không có `Jackpot`.

## 11. Khác 324 ở đâu (đọc nhanh cho người quen 324)

| | 324 (`c5_baccaratlivestream`) | 328 (`c5_baccaratlongbao`) |
|---|---|---|
| Cửa | 5 | 9 (+ `either_pair`, `perfect_pair`, `player_dragon`, `banker_dragon`) |
| `result_raw` | `W-P-<lá:lá>-<lá:lá>-` | `<lá-lá>|<lá-lá>|<mục>-…` (lá nối `-`, mục có số trả + lightning) |
| Lá trong 101 | `cards{P:[…], B:[…]}` | `playerCards`, `bankerCards` chuỗi, luôn có |
| Pha upstream | `betting`/`locked`/`showResults` | `betting`/`locked`/`waiting`/`result` (client không có nhánh cho hai pha sau) |
| Lightning | không | `multipliers` (client vẽ "X<hệ số>") |
| Hũ | có (117/118, `jackpotAmounts`) | không |
| `tokenExpireTime` | có (bẫy xin vé lại) | không |
| `gameId` trong lệnh | có | 200/201/211 không có |
| 106 | ≤ 6 dòng/ván | ≤ 9 dòng/ván |
| Chat | dài nhất 100 | **≥ 50 ký tự bị chặn** |
| Chuyển tab | ẩn ⇒ xoá video | ẩn giữ video, hiện ⇒ xoá video |
| Video | vá #38 (dùng `data.url`) | chưa vá (dựng trang trên tên miền ta) |

## 12. Chưa xác minh (đã nhờ phiên "game-live" bắt dài hơn bàn 77779, 2026-11-18)

- ~~Chuỗi của **Hoà tự nhiên**~~ — có mẫu 2026-11-18 (§9). ~~`dragon_8:<số>`~~ — `dragon_8:11` (§9).
- ~~**Đôi hoàn hảo hai bên** (~0,03 %)~~ — `perfect_pair:2_pairs:200`, mẫu prod 2026-12-14 (§9).
- ~~Chuỗi của 104 và của lịch sử 100 có trùng từng ký tự không~~ — trùng 251/251 ván (109 có lightning), bản bắt 2026-11-18.
- 101 `changingDealer` / `tableClosed` (chưa gặp). Lịch sử 100 luôn = các ván của shoe đang chơi (một lần đổi shoe mới thấy; bản bắt dài hơn xác nhận).
- Video thật trên tên miền ta (chỉ được trên prod sau khi lead mở công tắc, V-B).
