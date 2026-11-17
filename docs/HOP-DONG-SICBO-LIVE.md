# Hợp đồng dây — SICBO LIVE (gid 322, bàn C5 77783)

Ngày: 2026-11-16 · Trạng thái: 🟢 HIỆN HÀNH — mọi khung, lệnh, khoá mà bundle `c5-sicbo-livestream` gửi/đọc, đọc từ mã client (G0 làn
`game/live-sicbo`); thiết kế server: `THIET-KE-SICBO-LIVE.md`. Bản Live của họ Sicbo (CLAUDE.md §2, ngoại lệ bản Live). Họ client C5 **B**
(cùng Baccarat 324; `HUONG-DAN-VIET-GAME-LIVE.md` §7).

## Mục lục
0. Nguồn và chữ viết tắt · 1. Khởi động trang · 2. Socket game: lệnh lên · 3. Socket game: khung xuống · 4. Trạng thái ván và đếm ngược ·
5. Cửa và luật như client hiện · 6. REST · 7. Chat · 8. Video · 9. `result_raw` của 322 · 10. Bẫy client đã soi · 11. Chưa xác minh

## 0. Nguồn và chữ viết tắt

Đường dẫn tính từ `Client/assets/c5-sicbo-livestream/_restored_scripts/` (repo client, `main` `1e2b2e25`, đã có vá #38 video).

| Viết tắt | Tệp |
|---|---|
| GC | `r000/C5SBL_GameController.ts` |
| DF | `r000/C5SBL_Define.ts` |
| WS | `r000/C5SBL_WebSocketHandler.ts` (+ `r000/C5SBL_BaseWebSocketHandler.ts`) |
| IN | `r000/C5SBL_Initor.ts` · HN `r000/C5SBL_BaseHttpNetwork.ts` · GB `r000/C5SBL_GameBridge.ts` |
| BB | `r000/C5SBL_BetButton.ts` (+ `C5SBL_BaseBetButton.ts`) · GU `r002/C5SBL_GameUltis.ts` |
| CC / CV / CW | `r001/C5SBL_ChatController.ts` / `C5SBL_ChatView.ts` / `C5SBL_ChatWebSocketHandler.ts` |
| SH / SSH | `r004/C5SBL_SessionHistory.ts` / `C5SBL_SmallSessionHistory.ts` |
| BHI / BHD | `r003/C5SBL_BetHistoryItemView.ts` / `C5SBL_BetHistoryDetailItemView.ts` |
| SCENE | `data/scene/c5-sicbo-livestream.scene` · ảnh luật `data/sprites/popup/rule-popup/spr_rules.png` · bàn `data/sprites/layer3/spr_full_board.png` |

Hằng của bàn (DF:142-160): `GAME_ID = "sb_77783"`, `BRAND_GAME_ID = 322`, `TABLE_ID = "77783"`, `ROOM_ID = "sicbo_77783"` (khung 100 ghi
đè, GC:477), `STREAM_NAME = "XpjSI-gzDej"`, `STREAM_GROUP_ID = "9cb5fda4-cd6c-4279-a9d6-eefa396b2d92"`.

## 1. Khởi động trang

1. `IN.start` ⇒ `GET CONFIG_URL?t=<ms>` (IN:36-46), thân là **base64** của JSON (`atob`, HN:36); JSON có `status: 500` ⇒ bỏ.
   `parseConfig` (IN:48-57) đọc đúng các khoá:

   | Khoá CONFIG | Gán vào | Dùng ở |
   |---|---|---|
   | `c5_sicbolive_ws_url` | `WEBSOCKET_URL` | `getWebSocketURL` (DF:220-222) |
   | `api_domain` | `ID_DOMAIN_URL` (thêm `/` nếu thiếu) | `id?command=refreshToken` (DF:200-206); `getDomainUrl` (DF:232-238) |
   | `sub_api_domain` | `SUB_API_DOMAIN_URL` (mặc định `https://api100.`) | refresh-money, ranking (DF:212-214, 228-230) |
   | `sport_domain` | `SPORT_DOMAIN_URL` | `?command=get-token` (DF:216-218) |
   | `c5_sicbolive_chat_ws_url` | `CHAT_WEBSOCKET_URL` | DF:224-226 |
   | `c5_sicbolive_stream_token_api_url` | `STREAM_TOKEN_API_URL` | vé video (GC:346-359) |
   | `c5_sicbolive_video_url_app` | `STREAM_VIDEO_URL` | chỉ bản native (GC:432) — **không điền** (video là của lõi) |

2. `getLoginInfo` (IN:59-67): gốc gọi `ID_DOMAIN_URL + "id?command=loginAccessToken"` — server ta không có lệnh này (Q10 = B: **vá client**,
   THIET-KE §7). Thành công ⇒ ghi `user_token`, `refresh_token`, `tokenExpireTime = data.expireIn` (mốc ms) rồi `getAgentLoginAccessToken`.
3. `GET SPORT_DOMAIN_URL + "?command=get-token"` (header `Authorization: <access token sảnh>`, HN:77) ⇒ `{status:0, data:{token}}` ⇒
   `agentToken` ⇒ sự kiện `C5SBL_CONFIG_INITED` (IN:69-75).
4. `onRemoteConfigLoaded` (GC:290-295): dựng bảng phỉnh `[10K 20K 50K 100K 200K 500K 1M 5M 10M 20M 50M]` (GC:212) rồi mở socket
   `WEBSOCKET_URL?token=<agentToken>&tableId=77783&gameId=sb_77783` (DF:220-222). Mở được ⇒ `tickingTime = (tokenExpireTime − bây giờ)/1000`
   (GC:292-294); `update()` kêu "vé hết" khi `tickingTime ≤ 0` và **không bao giờ giảm nó** (GC:762) ⇒ `tokenExpireTime` bằng 0 hay đã qua là
   trang xin vé lại sau MỖI lần nối.
5. Khung 100 tới ⇒ `refreshMoney` (REST), `getLiveStreamToken` (video), lệnh `216` (top tip) ⇒ khung 114 ⇒ **lúc đó mới mở chat** (CC:81-88).

Lỗi HTTP: thân có `status: 500` ⇒ `id?command=refreshToken&refreshToken=<refresh_token>` rồi gửi lại (HN:60-63, 112-124), tối đa 5 lần.

## 2. Socket game — lệnh lên (JSON văn bản)

| `code` | Khi | Thân | Nguồn |
|---|---|---|---|
| 200 BET | bấm một cửa (một dòng); "Cược lại" / "x2" (nhiều dòng) | `{code:200, tableId:"77783", gameId:"sb_77783", bets:[{type:"<tên cửa>", amount}]}` — `amount` là tiền **thêm** vào cửa (một phỉnh, hay cược ván trước × 1/× 2) | WS:50-57; BB:83-93; GC:663-691 |
| 201 TIP | bấm một quà | `{code:201, roomId:"sicbo_77783", tableId, gameId, amount}` — `amount` ∈ 1K 5K 10K 20K 50K 100K 200K 500K 1M 5M 10M 20M (`tipAmount`, SCENE) | WS:59-67; GC:693-695 |
| 218 FETCH_BET_HISTORY | nút lịch sử cược | `{code:218, tableId, gameId, page:1, pageSize:20}` | WS:69-77 |
| 216 FETCH_TOP_TIP | sau mỗi khung 100 | `{code:216, tableId, gameId, type:"day", date:"YYYY-MM-DD"}` (ngày theo đồng hồ máy người chơi) | WS:79-93; GC:481 |

- Không mã yêu cầu nào trong 200 ⇒ host sinh `request_id` mỗi khung; một lệnh nhiều dòng nhận trọn hoặc từ chối trọn (lõi).
- Client tự chặn trước khi gửi: ván không ở `BETTING` ⇒ "Hết thời gian cược!"; phỉnh > số dư ⇒ "Số dư không đủ để đặt cược!" (GC:665, 689);
  cửa vượt 500.000.000 ⇒ "Bạn không thể cược quá 500M một cửa!" (BB:86, GC:657-661); tip > số dư ⇒ "Số dư không đủ để tip!" (GC:694).
- Video page (cross-origin) gửi `postMessage` `"sendBetChan"` / `"sendBetLe"` (bấm Chẵn/Lẻ trên khung video) ⇒ như bấm nút Chẵn/Lẻ (GC:43-53).

## 3. Socket game — khung xuống (WS:16-48)

Mọi khung: `user == "Anonymous"` hoặc `code == 400` ⇒ đóng socket, xin vé mới (WS:18-19) — lõi lo khung 400. Mọi khung khác ⇒ khởi lại đồng hồ
"mất kết nối": **6 s không khung nào** (3 s + 3 s) ⇒ `reconnect()` — xoá video, hiện màn chờ, đóng chat, mở lại socket (GC:854-872). Lõi gửi
khung "bàn lúc này" mỗi 1 s im lặng ⇒ đủ.

### 3.1 100 SUBSCRIBE_INFO (GC:473-501)

| Ô | Kiểu | Đọc thế nào |
|---|---|---|
| `chatRoomId` | chuỗi | `ROOM_ID` (phòng chat) — `sicbo_77783` |
| `user` | chuỗi | tên hiện ở bàn + tên gửi chat (GB.displayName). **Bằng "Anonymous" là trang coi như vé hết** (WS:18) |
| `history` | mảng **mới nhất trước**, ≥ 1 (R) | mỗi dòng `{roundId, roundNumber, result, multipliers?}`; `result` đọc **từng ký tự** `parseInt(result[0..2])`; client `unshift` ⇒ cũ trước. Rỗng ⇒ `TypeError` ở GC:495 (trang chết). Ít hơn số ô cầu nhỏ (`spr_cau_00..43`) ⇒ SSH:102 đọc `undefined.d1` |
| `qbPlayerCount` | số | nhãn số người (`lbl_user_amount`) |
| `userBets` | `{<tên cửa>: tổng}` (tuỳ chọn) | cược của chính người này trong ván đang chạy (vào lại giữa ván) |

Không có ô trạng thái hay đồng hồ: pha đến bằng khung 101 kế tiếp.

### 3.2 101 UPDATE_BET_INFO (GC:531-574) — bị bỏ qua khi tab đang ẩn

| Ô | Đọc thế nào |
|---|---|
| `state` | `betting` · `locked` · `waiting` · `starting` · `changingDealer` · `tableClosed` (§4) |
| `timer` | giây đếm ngược (`|| 0`), gửi sang trang video `setCountDown` (hai chữ số) |
| `tableBets` (R) | `{<tên cửa>: tổng cược cả bàn}`; **thiếu ⇒ `Object.keys(undefined)` ném** (GC:559). Cửa có số > 0 thì bay phỉnh tới nhãn tổng |
| `multipliers` | `{<tên cửa>: hệ số}` — hiện nhãn "x N" Siêu thắng lớn trên cửa (BB `showBonus`) |
| `roundNumber` | `#N` (trang video `setSessionId`) |
| `qbPlayerCount` | số người |
| `dealerName` | trang video `setDealerName` |

### 3.3 103 BET_RESPONSE (GC:613-619)

`{code:103, bets:{<tên cửa>: tổng của người này}}` ⇒ `refreshMoney` (REST) + đặt số cược của mình trên từng cửa có trong `bets` (phỉnh bay).

### 3.4 406 INSUFFICIENT_BET (WS:28-31)

`{code:406, message:"<chữ>"}` ⇒ toast `message`; riêng chữ `"Insufficient balance"` hiện thành "Cược không hợp lệ". Đây là **khung lỗi duy nhất** của
trang (cược, tip).

### 3.5 104 FINISH (GC:576-601)

| Ô | Đọc thế nào |
|---|---|
| `result` | 3 ký tự (`parseInt(result[0..2])`), cũng gửi nguyên cho trang video `setDice` |
| `roundId` | chỉ lưu |
| `multipliers` | lưu vào dòng cầu |
| `win_options` (R) | **mảng tên cửa thắng**; `indexOf` trên `undefined` ném. Cửa có tên trong mảng ⇒ sáng, cửa khác ⇒ tối; không có `odd`/`even` ⇒ che Lẻ/Chẵn trên video |
| `win` | `{<tên cửa>: tiền}`; trang cộng `win[cửa]` của mọi cửa thắng ⇒ hiện `+N` (gọi `refundMoney`) rồi `refreshMoney` |

Số ván của dòng cầu mới lấy từ `#` của khung 101 cuối (GC:585), không từ 104.

Khung thật (ván 843879, người quan sát không cược): `{"code":104,"gameId":"lctp_sicbo_77783","roundId":"77783-1794845513121","tableId":"77783",
"result":"144","multipliers":{"dice:2:2":20,"dice:3:2":5,"pair:12":10,"pair:14":15,"points:10":20,"points:12":20},
"win_options":["small","odd","dice:1","dice:4","s_pair:4","pair:14","points:9"],"win":{}}` — `win_options` liệt kê mỗi cửa thắng một lần (Mặt 4
ra hai viên vẫn chỉ `dice:4`); `win` rỗng khi không cược; khoá `multipliers` có thể là `dice:<mặt>:<số viên>` (hệ số của Mặt theo số viên ra) —
nút cược chỉ tra `multipliers[<tên cửa>]` (GC:561) nên khoá đó không hiện trên nút. `multipliers` được chọn lúc khoá, trên cả cửa không thắng.
Ô `gameId` của khung (`lctp_sicbo_77783`) khác `gameId` trong URL (`sb_77783`, DF:142) — trang không đọc ô này.

### 3.6 116 (BET_HISTORY) (WS:39-41; GC:625-651)

`{code:116, rounds:{data:[…]}}`. Mã 116 trùng `SESSION_EXPIRED` nhưng `case BET_HISTORY` đứng trước ⇒ 116 luôn là lịch sử. Mỗi ván:
`{roundStatus, roundResult, roundNumber, multipliers?, bets:[{betOption:"<tên cửa>", betAmount, winAmount}]}`; chỉ `roundStatus == "CONCLUDED"`
được vẽ; `roundResult.toString()` đọc từng ký tự. **`winAmount` là tiền về gồm vốn**: trang hiện `winAmount − betAmount` từng cửa (BHD:64) và
`Σ win − Σ bet` từng ván (BHI:53). Trang không phân trang (luôn `page:1`).

### 3.7 114 TOP_TIP (WS:45-46; CC:81-88; `r003/C5SBL_RankView.ts` `bindData`)

`{code:114, data:[{displayName, amount}]}` — **phải là MẢNG**, rỗng được: chat chỉ mở trong `onFetchTopTip` (HUONG-DAN §2.6). 10 tên đầu có
huy hiệu ở chat (CC:161-193). Gửi 114 lần nữa là mở lại socket chat ⇒ chỉ trả cho lệnh 216.

### 3.8 Mã client có mà không đọc

102 BALANCE_UPDATE, 105, 107, 108 TIP_ACCEPTED, 109–113, 115, 117 (DF:42-60): không `case` nào ⇒ không gửi. Số dư chỉ qua REST refresh-money.

## 4. Trạng thái ván và đếm ngược (GC:531-556; DF:117-125)

| `state` | Chuyển `gameState` | Hiệu ứng |
|---|---|---|
| `betting` | từ `WAITING`/`LOCKED` ⇒ `startGame` (tiếng, "Bắt Đầu Đặt Cược!", **xoá bàn**, `resetState`); từ trạng thái khác ≠ `BETTING` ⇒ `continueGame` (không xoá bàn) | cho bấm cược |
| `locked` | khác `LOCKED` ⇒ tiếng + "Ngưng Đặt Cược!", tắt "Cược lại"; `timer` ép 0 | |
| `waiting` | khác `WAITING` ⇒ tiếng `showBonus_sfx` (cảnh Siêu thắng lớn) | |
| `starting` | ⇒ `WAITING`, im lặng | |
| `changingDealer`, `tableClosed` | ⇒ `CHANGING_DEALER`, `TABALE_CLOSED` | không cho cược |
| khung 104 | ⇒ `SHOW_RESULTS` | |

**Hệ quả quan trọng:** sau 104 (`SHOW_RESULTS`) mà khung kế là `betting` ⇒ `continueGame`: bàn **không được xoá** (cửa thắng còn sáng, cửa thua
còn tối, số cược ván trước còn). Phải có một khung `starting` (hoặc `locked`/`waiting`) giữa kết quả và `betting` của ván sau.

Đếm ngược: `timer` của 101, trang tự hiện và gửi sang trang video; trang không tự đếm.

**Upstream thật** (bắt chỉ-đọc 2026-11-16 16:11–16:17 UTC, phiên game-live: `H:\game-live\capture\c5-322-77783-2026-11-16T1611.jsonl`, 6 ván
843878–843884, không ván bão): mỗi ván ~60 s — `betting` (`timer` 31 → 0, ~30,5 s, `tableBets` rỗng lúc mở rồi đầy dần) → `locked` (một khung, có
`multipliers` vừa chọn) → `waiting` (~14–27 s, cùng `multipliers`) → 101 `result` (có `result`) → **104** → 101 `starting` (~3,4–4,5 s, vẫn số ván
cũ, có `result` + `multipliers`) → 109 "Top winners" → `betting` ván sau. Không có `showResults`. Trang không có `case` cho `result` ⇒ khung đó vô hại.

## 5. Cửa và luật như client hiện

### 5.1 52 cửa (GU:35-145; mỗi cửa một nút trong SCENE, `entryValue` 0..51 đúng một lần)

| Nhóm | Tên trên dây | `EntryType` (DF:63-115) |
|---|---|---|
| Lẻ, Chẵn, Xỉu, Tài | `odd` · `even` · `small` · `big` | 0 · 1 · 2 · 3 |
| Bão bất kỳ | `triple` | 4 |
| Bão cụ thể 1..6 | `s_triple:1` … `s_triple:6` | 5..10 |
| Mặt 1..6 | `dice:1` … `dice:6` | 11..16 |
| Đôi 1..6 | `s_pair:1` … `s_pair:6` | 17..22 |
| Cặp số (15) | `pair:12` `pair:13` `pair:14` `pair:15` `pair:16` `pair:23` `pair:24` `pair:25` `pair:26` `pair:34` `pair:35` `pair:36` `pair:45` `pair:46` `pair:56` | 23..37 |
| Tổng 4..17 | `points:4` … `points:17` | 38..51 |

### 5.2 Tỷ lệ — ảnh luật (`spr_rules.png`, bảng "Loại cược · Điều kiện thắng · Trả thưởng · Siêu thắng lớn") và ảnh bàn (`spr_full_board.png`)

"1:N" = một đồng cược thắng được về **N đồng, gồm vốn** (neo: Tài/Xỉu "1:2" chỉ có thể là ăn 1 — §5.3 của THIET-KE).

| Loại cược | Điều kiện thắng (nguyên văn) | Trả thưởng | Siêu thắng lớn |
|---|---|---|---|
| Tài / Xỉu | Tài: 11-17 điểm · Xỉu: 4-10 điểm | 1:2 | 1:2 |
| Chẵn / Lẻ | tổng 3 mặt xúc xắc là số chẵn / lẻ | 1:2 | 1:2 |
| Bão cụ thể | 3 mặt xúc xắc ra trùng số nhau và đúng với số người chơi đã đặt | 1:150 | 1:150-999 |
| Bão bất kỳ | 3 viên xúc xắc ra trùng số nhau (bất kỳ) — **"Chú ý: Tài/Xỉu/Chẵn/Lẻ được tính thua khi ra bão bất kỳ"** | 1:30 | 1:30-100 |
| Đôi | 2 trong 3 mặt xúc xắc ra trùng số đã cược | 1:9 | 1:9-88 |
| 2 xúc xắc | 2 trong 3 mặt xúc xắc ra một cặp số cụ thể | 1:6 | 1:6-25 |
| Tổng 4 / 17 · 5 / 16 · 6 / 15 · 7 / 14 · 8 / 13 · 9 / 12 · 10 / 11 | tổng số điểm là … | 1:51 · 1:25 · 1:16 · 1:11 · 1:8 · 1:7 · 1:7 | 1:51-250 · 1:25-150 · 1:16-88 · 1:11-50 · 1:8-30 · 1:7-30 · 1:7-30 |
| Mặt | điểm số đã cược xuất hiện 1 / 2 / 3 lần | 1:2 · 1:3 · 1:4 | 1:2 · 1:3-20 · 1:4-20 |

"Tỷ lệ trả thưởng và Siêu thắng lớn: Một số sẽ được chọn ngẫu nhiên trong ván, và tỷ lệ thanh toán tiêu chuẩn sẽ được thay thế bằng tỷ lệ
'Siêu thắng lớn' trước khi kết quả được tiết lộ. Cơ hội thắng lên đến 999 lần đặt cược." Ảnh không nói bão có làm thua Đôi hay Tổng không.

### 5.3 Khác họ Sicbo (Games.Sicbo, bản 407)

| Cửa | 407 (`Paytable.cs`) | 322 (ảnh luật) |
|---|---|---|
| Tài, Xỉu, Chẵn, Lẻ (bão thua) · Cặp số · Mặt 2/3/4 · Tổng 9–12 | như nhau | như nhau |
| Đôi | 11, **đúng hai** mặt (bão thua) | **9**, "2 trong 3 mặt" — **bão cũng thắng** (khung thật §11) |
| Bão bất kỳ · Bão cụ thể | 31 · 181 | **30 · 150** |
| Tổng 4/17 · 5/16 · 6/15 · 7/14 · 8/13 | 61 · 31 · 18 · 13 · 9 | **51 · 25 · 16 · 11 · 8** |
| Siêu thắng lớn | — (thưởng Thiềm Thừ là của 407) | hệ số Dealer chọn mỗi ván |

Giới hạn client hiện: phỉnh nhỏ nhất 10.000 (GC:212), 500.000.000 một cửa (BB:86). Không trần ván, không cấm cửa đối nhau ở client.

## 6. REST

| Đường (sau vá) | Xác thực | Thân trả | Nguồn |
|---|---|---|---|
| `GET /gw/live/c5/config/c5-sicbo-livestream` (endpoints.json `CONFIG_URL`) | không | base64 JSON (§1) | IN:36-46 |
| `GET <api_domain>id?command=refreshToken&refreshToken=` | — | `{status:0, data:{accessToken}}` | HN:112-124 |
| `GET <sport_domain>?command=get-token` | `Authorization` = access token trần | `{status:0, data:{token}}` | IN:69-75 |
| refresh-money (gốc: `SUB_API_DOMAIN_URL + getDomainUrl() + "gameapi/public/user/refresh-money"`, DF:212-214) | `Authorization` | `{status:0, data:{balance}}` — chỉ nhận `number` (GC:264-266) | GC:253-262 |
| ranking (gốc: `… + "gameapi/public/ranking?gameId=322"`, DF:228-230) | `Authorization` | `{…, data:[{displayName, total}]}` — 10 dòng, không xét `status` (`C5SBL_RankView.ts:53-58`) | GC:842-846 |
| `POST <c5_sicbolive_stream_token_api_url>` `{groupId, streamId, site}` | `Authorization` | `{success:1|true, data:{token, url}}` | GC:346-359 |

🔴 `getDomainUrl` cắt `api_domain` theo dấu chấm (`split("https://")[1].split(".")` ⇒ phần 2 + phần 3): với tên miền của ta ra chuỗi hỏng
(vd. `varder4.online/` hay `tld/.undefined`) ⇒ refresh-money và ranking **phải vá mã** (THIET-KE §7). Baccarat 324 thì không cần (dựng thẳng từ
`sub_api_domain`, làn 324 báo 2026-11-16).

## 7. Chat (lõi, `/ws/c5-chat`)

- Mở: `CHAT_WEBSOCKET_URL?access_token=<agentToken>&room_id=sicbo_77783` (DF:224-226), mở xong gửi `{type:"FRONT_ROOM_DATA"}` (CW:41-45).
- Lên: `{type:"FRONT_MESSAGE", gameId:"sb_77783", body:{message, senderUserId:<tên hiện>, type:"MESSAGE"}}` (CW:47-56). Trang chặn khi
  `gold <= 50.000` ("Số dư phải nhiều hơn 50.000đ để có thể chat!", CC:153) ⇒ lõi cần 50.001; ô nhập tối đa 100 ký tự (SCENE `_maxLength` 100);
  không giới hạn độ dài từ.
- Xuống (CW:28-38): `BACK_ROOM_DATA {body:{messages:[{type:"MESSAGE"|"DEALER_TIPS", senderFullName, message}]}}` · `BACK_MESSAGE {body:{type:"MESSAGE", …}}`
  · `BACK_USER_EVENT {body:{type:"DEALER_TIPS", senderFullName, message:"<tiền>-<nhãn>"}}` ⇒ dòng "<tên> đã tip <nhãn> <tiền>" (CC:94-105); nhãn = tên dealer của ván từ Live polish #1 (538f4704;
    tên rỗng hoặc có "-" thì vẫn là tiền viết gọn "10K"); tip của chính
  mình ⇒ refresh-money (CC:120-122) · `PONG` bỏ qua. Biểu cảm `emo::1..24` (CV item `convertEmoji`, `r001/C5SBL_ChatItemView.ts:102-157`) — cùng bảng
  với Bầu Cua Live.
- Lõi làm hết phần socket (HUONG-DAN §2.7); làn đăng ký phòng `sicbo_77783` với luật họ B (50.001, 100, —).

## 8. Video (lõi, C3a.2 — vá #38 đã có trong mã)

`getLiveStreamToken` (GC:346-359) POST tới `STREAM_TOKEN_API_URL` ⇒ `loadAutoSoundVideo(token, data.url)` ⇒ webview `data.url?stream-name=XpjSI-gzDej&jwtoken=…`
(GC:408-433). Webview đặt ngoài màn hình rồi 2 s sau `isLoadedWebView = true`, `update()` kéo vào màn hình mỗi khung (GC:414-417, 719-721, 763) ⇒
**không** dính bẫy #40 của Bầu Cua. Trang ⇒ video: `setDice`, `setCountDown`, `setSessionId`, `setDealerName`, `highlightLe/Chan`, `coverLe/Chan`,
`uncoverEntries`, `resetState`, `dark/light` (GC:247-758). Làn không làm gì ở phần video (HUONG-DAN §2.10).

## 9. `result_raw` của 322

- Hợp đồng lõi: "ba chữ số xúc xắc", vd. `111` (`THIET-KE-LIVE.md` §4.3); `C5Results.Canonical` giữ nguyên chuỗi upstream cho 322.
- Client đọc ba ký tự đầu của `result` (GC:485-488, 580-583, 630-633) ⇒ chuỗi upstream của bàn này phải là `"abc"` (nếu là `"1,3,4"` thì trang upstream
  cũng hỏng). Comment `C5FeedClient.cs:262` ghi "Sicbo/Tài Xỉu `1,3,4`" — là dạng của 327 Tài Xỉu JP.
- ✅ **Xác minh trên prod 2026-11-16** (phiên game-live đọc `game.live_round`): **3 chữ số liền, mỗi chữ `1`–`6`, thứ tự viên ra** — 0 / 6 064 dòng có
  dấu phẩy; 10 dòng mới nhất `145 335 446 134 226 126 125 136 446` (ván 843867–843875), cột `result` = `{"result":"<cùng chuỗi>"}`; bão là ba ký tự
  giống nhau (`444`). Comment `C5FeedClient.cs:262` ("Sicbo/Tài Xỉu `1,3,4`") sai với 322 (đúng cho 327). Luật chỉ nhận đúng dạng này; dạng khác ⇒
  `null` ⇒ lõi hoàn ván.

## 10. Bẫy client đã soi

| # | Bẫy | Có ở 322? | Bằng chứng |
|---|---|---|---|
| 1 | Lịch sử chat rỗng ⇒ chat không vẽ dòng nào (#36/#37) | **CÓ** | `onFetchChatBox` chỉ gọi `loadChatHistory` khi có dòng (CC:114-118); `is_loaded_history` chỉ bật trong `updateLayoutChat` khi bố cục bẩn (CV:103); `updateChat` đòi `isUpdatable()` (CV:108-110, CC:128-145) |
| 2 | Hộp chat vẽ lặp/lộn dòng (#35) | có lẽ KHÔNG | vị trí mỗi ô đặt tường minh theo thứ tự mảng, không dựa thứ tự con của Layout (CV:69-106); kiểm bằng e2e |
| 3 | Video kẹt ngoài màn hình (#40) | KHÔNG | §8 |
| 4 | Chuyển tab ⇒ tải lại cả game, video mất (#41) | **CÓ** | `onShowGame` hiện màn chờ, `cleanUpWebView`, nối lại socket ⇒ 100 ⇒ xin vé video mới (GC:278-287, 480); `onHideGame` chỉ đặt cờ, socket vẫn mở nhưng 101/104 bị bỏ (GC:533, 577) |
| 5 | Số dư 0 lúc vào (#42) | KHÔNG | 100 ⇒ `refreshMoney` (GC:479) |
| 6 | `loginAccessToken` (Q10) | **CÓ** | IN:59-67 |
| 7 | URL refresh-money / ranking dựng từ tên miền | **CÓ** | §6 |
| 8 | `tokenExpireTime` mặc định 0 ⇒ xin vé lặp | **CÓ** (do vá 6) | §1 bước 4 |

## 11. Đã xác minh và còn mở

Bản bắt thật 2026-11-16 (§4, §3.5; 6 ván, 434 khung) đã trả lời: chuỗi `state` và độ dài từng pha; 104 tới mọi socket, `win:{}` khi không cược;
`win_options` đúng các cửa thắng theo bảng trả (`156` ⇒ `big even dice:1 dice:5 dice:6 pair:15 pair:16 pair:56 points:12`); `multipliers` chọn lúc
khoá; `qbPlayerCount` 61–65 (ô `players` 649–663 trang không đọc); tổng `tableBets` 30–52 tr/ván, ~40–45 cửa có tiền. `history` của 100 = 100 ván.

Ván bão thật (game-live bắt riêng 322, ván 843899, `H:\game-live\capture\c5-322-BAO-2026-11-16T1632.json`): `result` `"111"` ⇒
`win_options` = `["triple","s_triple:1","dice:1","s_pair:1"]` — **Đôi thắng khi bão** (`s_pair:1`); **Tài/Xỉu/Chẵn/Lẻ thua** (không có
`big`/`small`/`odd`/`even`, đúng ảnh luật). `multipliers` của ván đó (`s_triple:6` ×500, `triple` ×50…) không trùng `win_options`: là hệ số chọn lúc
khoá, không phải danh sách cửa thắng.

Ván bão thứ hai (ván 843902, `H:\game-live\capture\c5-322-BAO-2026-11-16T1637.json`): `"444"` ⇒ `win_options` =
`["triple","s_triple:4","dice:4","s_pair:4","points:12"]` — **Tổng thắng khi bão** nếu tổng khớp cửa (Tổng 12); Tài/Xỉu/Chẵn/Lẻ lại vắng.

Còn mở: `win` gồm vốn hay tiền lãi (người quan sát không cược nên không thấy; popup lịch sử của chính client tính gồm vốn — §3.6).
