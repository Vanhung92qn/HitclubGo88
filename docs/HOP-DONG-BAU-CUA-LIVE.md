# Hợp đồng dây — BẦU CUA LIVE (gid 323, C5 "Bầu Cua Techplay")

Ngày: 2026-11-12 · Trạng thái: 🟢 HIỆN HÀNH — mọi khung, lệnh, khoá mà bundle `c5-baucua-livestream` gửi/đọc, đọc từ mã client (G0 làn
`game/live-baucua`); thiết kế server: `THIET-KE-BAU-CUA-LIVE.md`. Bản Live của họ Bầu Cua (CLAUDE.md §2, ngoại lệ bản Live).

## Mục lục
0. Nguồn và chữ viết tắt · 1. Khởi động trang · 2. Socket game: lệnh lên · 3. Socket game: khung xuống · 4. Tên, trạng thái, đếm
ngược · 5. Luật như client hiện · 6. REST · 7. Chat · 8. Video · 9. `result_raw` của 323 · 10. Chưa xác minh (chờ khung thật)

## 0. Nguồn và chữ viết tắt

Mọi đường dẫn tính từ `Client/assets/c5-baucua-livestream/_restored_scripts/` (repo client, `origin/main` `b5178747`).

| Viết tắt | Tệp |
|---|---|
| NWH | `r006/C5BCLNetWorkHandler.ts` |
| DM | `r000/C5BCLDataManager.ts` |
| GC | `r000/C5BCLGameController.ts` |
| CFG | `r007/C5BCLConfig.ts` |
| TM | `r005/C5BCLTableManager.ts` |
| GSI | `r005/C5BCLGameStateInfo.ts` |
| RHP | `r003/C5BCLRoundHistoryPanel.ts` |
| HBP | `r002/C5BCLHistoryBetPopup.ts` (+ `HistoryBetItemView_2.ts` = HBI) |
| API | `r006/C5BCLCallAPI.ts` · HTTP = `r006/C5BCLHttpNetworkHandler.ts` |
| CHAT | `r006/C5BCLChatNetworkHandler.ts` · `r001/C5BCLChatController.ts` |
| WV | `r005/C5BCLWebview.ts` |

Khung JSON phẳng, văn bản; client chỉ dùng JSON (không MessagePack). `parseStringToResult` là hàm đồng nhất (`r007/C5BCLHelper.ts:23-25`):
tên con vật trên dây so **đúng từng ký tự, chữ thường**.

## 1. Khởi động trang

1. `GC.start` → `getRemoteConfig` (GC:56-70): cần **cả hai** `GameConfigManager.c5Config` (get-bid `c5_config`, CFG:81-83) và
   `localStorage.S_GAME_CONFIG` (CFG:85-88; sảnh ghi ở `base/…/r002/NetworkStandaloneBrigde.ts:106`). Thiếu một ⇒ trang đứng, không
   lỗi.
2. `parseConfig` (GC:72-78) đọc từ `c5_config`: `c5_baucualive_ws_url` → WSURL, `c5_chat_ws_url` → CHAT_WSURL, `c5_stream_token_api_url`
   → STREAM_TOKEN_API_URL, `c5_baucualive_video_app_url`, `c5_baucualive_video_web_url`. Lõi đã điền ba khoá đầu (`C5BootConfig`,
   THIET-KE-LIVE §6.2 bước 5). `parseBrandConfig` (GC:80-83) đọc `api_domain`, `sport_domain` của `S_GAME_CONFIG` — **ta không có** ⇒
   giữ giá trị endpoints.json (§6).
3. `getLoginInfo` (GC:85-93) gọi `ID_DOMAIN_URL + "id?command=loginAccessToken"` (CFG:53-55, API:29-31) — ta không có lệnh này
   (Q10 = B của lõi: **vá client**, THIET-KE §7).
4. `getAgentLoginAccessToken` (GC:100-106, API:37-44): GET `SPORT_DOMAIN_URL + "?command=get-token"`, `Authorization` = access token
   trần → `status == 0` ⇒ `GameInfo.agentToken = data.token`, rồi mở socket game + socket chat và phát `DONE_GET_AGENT_TOKEN` (mở video).
   `status ≠ 0` không có nhánh lỗi: trang đứng.
5. CONFIG_URL **không ai gọi**: `C5BCLCallAPI.getRemoteConfig` (API:24-27) không có chỗ gọi (grep) ⇒ không cần dòng `C5BundleCatalog`.
6. Ẩn tab ⇒ đóng cả hai socket (GC:120-129); hiện lại ⇒ nối lại sau 1 s (`reduceCountdownReconnect`, GC:131-135, NWH:228-230); nối
   lại = xin vé mới (GC:95-98).

## 2. Socket game — lệnh lên

URL: `WSURL + "?token=" + agentToken + "&tableId=" + TABLE_ID + "&gameId=" + GAME_ID` (CFG:69-71); `TABLE_ID = "77784"`,
`GAME_ID = "bc_77784"` (CFG:19-21). Không khung đăng nhập, không ping (`sendPing` rỗng, NWH:96-98). Mở xong client gửi 211 rồi 216
(NWH:114-119).

| code | Tên (NWH:32-37) | Thân | Nguồn |
|---|---|---|---|
| 200 | BET | `{code, tableId, bets:[{type:"<con>", amount:<số>}], gameId}` | NWH:133-140; dòng từ TM:165-171 (một con), TM:179 (đặt lại: mọi con ván trước), TM:184-189 (x2) |
| 201 | TIP | `{amount, code, roomId:"bau_cua_77784", tableId, gameId}`; rồi tự đọc lại số dư | NWH:159-168; gửi ngay khi bấm quà (`r001/C5BCLGiftPopup.ts:143-154`) hoặc nút Tip (`r005/C5BCLTipController.ts:46-48`); 12 giá trị trong cảnh: 1.000 · 5.000 · 10.000 · 20.000 · 50.000 · 100.000 · 200.000 · 500.000 · 1.000.000 · 5.000.000 · 10.000.000 · 20.000.000; client chỉ chặn số dư ≥ giá trị |
| 211 | BET_HISTORY | `{code, tableId, gameId}` — lúc mở socket và mỗi lần mở popup lịch sử | NWH:170-176, HBP:111-113, :172 |
| 216 | TOP_TIP | `{code, tableId, type:"day", date:"yyyy-MM-dd" (UTC), gameId}` | NWH:142-157 |

Chặn ở client trước khi gửi 200 (TM:160-174): pha phải `betting` ("Hết thời gian đặt cược"); số dư ≥ chip ("Số dư của bạn không đủ");
tổng của mình trên cửa + chip ≤ `_maxBetPerTable = 5e8` ("Cược tối đa 500M/cửa", TM:81, `r005/C5BCLNoti.ts:63-66`). Đặt lại / x2 chỉ khi
chưa cược ván này và có cược ván trước; nút tắt khi số dư < 10.000 (TM:176-218).

## 3. Socket game — khung xuống

Client **chỉ xử** 100, 101, 102, 103, 104, 106, 114 (NWH:195-221). **1 ERROR và 110 USER_TIP bị bỏ qua** (có trong enum NWH:55-65,
không có nhánh). Mọi khung đặt lại đồng hồ im lặng: **10 s không khung nào ⇒ nối lại** (NWH:120-123, :223-226). (R) = thiếu là client ném
lỗi hoặc vẽ sai.

### 3.1 100 INITIAL (DM:169-223)

| Ô | Kiểu | Dùng | |
|---|---|---|---|
| `user` | chuỗi | tên trên nhãn (`r000/C5BCLUserInfo.ts:61-65`); so với `senderUserId` của chat | (R) |
| `balance` | số | số dư ban đầu | (R) — thiếu ⇒ "NaN" |
| `roundNumber` | số | "#" phiên | (R) |
| `tableId` | chuỗi | **ghi đè `TABLE_ID`** (DM:175) — mọi lệnh sau mang nó | (R) `"77784"` |
| `chatRoomId` | chuỗi | **ghi đè `CHAT_WSS_ROOM_NAME`** (DM:176) — URL chat lần sau, `roomId` của tip | (R) `"bau_cua_77784"` |
| `history` | mảng `{roundNumber, result:"a-b-c", roundId?}` | cầu + "Soi cầu"; client **đảo** (DM:236) ⇒ server gửi **mới nhất trước** | (R) và **không rỗng**: rỗng ⇒ `RHP:243` ném TypeError |
| `players` | số | số người (icon 888, GSI:185-187) | (R) — `t.toString()` |
| `userBets` | `{<con>: số}` | cược của mình ở ván hiện tại (vào lại giữa ván) | tuỳ chọn |

`roundId` chỉ được lưu (DM:228), không ai đọc (grep). Sau 100 client gọi refresh-money (DM:222, :446-448).
**Khung thật (bắt 2026-11-12, §10):** upstream gửi thêm `code, gameId:"lctp_baucua_77784", qbPlayerCount, roundId, state, user_uuid` —
client không đọc; `players` là số (~1201); `userBets` luôn có mặt, `{}` khi chưa cược; `history` 100 ván, mỗi dòng
`{roundId, roundNumber, result:"a-b-c", multipliers:{…}}`.

### 3.2 101 ROUND_UPDATE (DM:250-315; TM:108-114; GSI:189-202)

| Ô | Kiểu | Dùng |
|---|---|---|
| `roundNumber` | số | "#" phiên; đổi phiên khi `state = betting` ⇒ client xoá cược trên bàn (TM:110) |
| `dealerName` | chuỗi | đưa vào trang video `setDealerName('…')` (WV) — dấu `'` làm hỏng lời gọi JS |
| `players` | số | (R) — `toString()` |
| `state` | chuỗi | §4; vắng ⇒ giữ pha cũ |
| `timer` | số nguyên giây | chỉ hiện ở `betting` (`≥ 10` ⇒ "17", dưới ⇒ "0"+n); pha khác hiện "00" (GSI:190) |
| `tableBets` | `{<con>: số}` | tổng cược cả bàn mỗi cửa (TableBet `setAllBetValue`) |
| `multipliers` | `{"<con>:<1\|2\|3>": số}` | huy hiệu "x<số>" cho cửa khi ra đúng 1/2/3 mặt (`r005/C5BCLTableBetBonus.ts:46-51`); chỉ hiện ở `waiting`/`showResults` (TM:112) |
| `result` | **MẢNG** `["<con>","<con>","<con>"]` | khi có: sáng cửa thắng ở `showResults` (TM:113) + thêm một ô cầu (DM:310-313, :240-248). Chuỗi thì bị duyệt từng ký tự |

Thêm ô cầu: RHP:197-235 — bỏ qua nếu trùng phiên ô cuối (khung lặp vô hại), cắt còn 100; **ném lỗi nếu chưa có danh sách đầy đủ**
(100 phải tới trước). Upstream còn gửi `roundId`, `dealerId`, `qbPlayerCount`, `lastRoundId` — client không đọc (grep).

**Khung thật theo pha (bắt 2026-11-12):**

| Pha | Ô đáng kể | `timer` | Dài |
|---|---|---|---|
| `betting` | `tableBets` **chỉ những con đã có cược** (vd `{"deer":180000,"fish":200000,"shrimp":150000}`); không `multipliers` | 30 → 0, khung ~1 s/lần | ~30 s |
| `locked` | `tableBets` đủ 6 con; **`multipliers` xuất hiện** (vd `{"crab:3":10,"shrimp:3":10}`) | vắng | ~0,3 s |
| `waiting` | như `locked` | `0` | 17–25 s (Dealer lắc, mở) |
| `showResults` | như `locked` + `result:["gourd","fish","deer"]` (mảng) | vắng | 5–6 s |

Cả ván ≈ 53–60 s. `multipliers`: 0–4 con mỗi ván, khoá `"<con>:<số mặt 1|2|3>"`, giá trị là số nguyên (đã thấy `deer:2` 5, `fish:3` 15,
`crab:3` 10, `shrimp:3` 10).

### 3.3 102 BALANCE (DM:374-377)

`{code, balance}` → phát `UPDATE_BALANCE` mà **không thành phần nào nghe** (grep): khung vô hại, không đổi nhãn. Nhãn số dư chỉ đổi qua
`UPDATE_USER_INFO` (DM:156-167): kết quả refresh-money, hoặc khung 310 của **socket sảnh** (`NetworkStandaloneBrigde.ts:201-203`,
`"update-money"` ← `As.gold`).

### 3.4 103 BET_ACCEPTED (DM:379-420; TM:116-146)

`{code, bets:{<con>: số}}` (R: `bets` vắng ⇒ TypeError) = **tổng của mình trên từng cửa** của ván (client xoá rồi vẽ lại đúng các cửa có
trong khung, đặt `_currentBets`/`_lastBets` theo nó). Phát tiếng cược khi tổng > 0; rồi refresh-money.

### 3.5 104 PLAYER_WIN_RESULT (DM:317-372; `r005/C5BCLMoneyWinNoti.ts:63, 76-78`)

`{code, result:"a-b-c", multipliers?, win:{<con>: số}}`. Client cộng mọi giá trị `win`; tổng > 0 ⇒ hiện "+<tổng>" 3 s + tiếng thắng;
rồi refresh-money. **Khung thật:** `{"code":104,"gameId":"lctp_baucua_77784","roundId":"77784-<ms>","tableId":"77784","result":"gourd-fish-deer","multipliers":{"crab:3":10,"shrimp:3":10},"win":{}}`
— gửi **cho mọi người ở bàn**, một lần mỗi ván, ~2 s sau khi vào `showResults`; `win` luôn có mặt, `{}` khi người đó không thắng (map
thắng của chính người đó); không `roundNumber`. **Nghĩa của số trong `win` (tiền về gồm vốn, hay lãi) chưa xác minh** — người bắt không
cược.

Upstream còn gửi **109** "Top winners" `{code, gameId, tableId, roundNumber, winners:[{user, amount}]}` mỗi ván — client không xử
(NWH:195-221).

### 3.6 106 BET_HISTORY (HBP:115-134; HBI:126-139)

`{code, bets:[…]}` (R: mảng). Mỗi phần tử = một cửa của một ván:

| Ô | Kiểu | Dùng |
|---|---|---|
| `roundNumber` | số | "#" — các phần tử **liền nhau** cùng số gộp thành một dòng |
| `createdAt` | chuỗi ISO / ms | giờ của dòng (giờ máy người chơi) |
| `status` | `"WIN"` / `"LOSE"` / khác | khác ⇒ "Chờ Kết Quả" |
| `roundResult` | chuỗi `"a-b-c"` | (R) kể cả ván chưa kết (gửi `""`) — `null` ⇒ `.split` ném lỗi, hỏng cả danh sách |
| `betOption` | tên con | cửa |
| `betAmount` | số | tiền cược |
| `winAmount` | số | tiền dòng = Σ(`winAmount − betAmount`) ⇒ `winAmount` là **tiền về gồm vốn** (0 khi thua) |

Không phân trang: cả danh sách được vẽ, mới nhất trước, tối đa 6 cửa một dòng. Popup không nghe 103/104 (HBP:89-92); dòng "đang chạy"
chỉ có khi server gửi. Khung thật (người bắt chưa cược): `{code:106, message:"Bets history", gameId, tableId, bets:[]}`.

### 3.7 114 TIP_RANKING (DM:422-432; `r002/C5BCLRankPopup.ts:173-184`)

`{code, data:[{displayName, amount}]}` (R: mảng), hiện tối đa 10; tên khớp thêm tiền tố "[TIP n]" ở chat.

## 4. Tên, trạng thái, đếm ngược

- **Con vật** (DM:48-55) ↔ `Games.BauCua.Animal`: `deer` Nai (0) · `gourd` Bầu (1) · `chicken` Gà = `Rooster` (2) · `fish` Cá (3) ·
  `crab` Cua (4) · `shrimp` Tôm (5). Chữ Việt `r007/C5BCLHelper.ts:27-42`; thứ tự sắp `:44-59`.
- **Trạng thái** (DM:57-62): `none`, `betting` ("Xin mời đặt cược"), `locked` ("Ngưng cược"), `waiting` (hoạt cảnh "Tỉ lệ siêu thắng
  lớn" + huy hiệu hệ số), `showResults` (sáng cửa thắng) — GSI:141-145, :191-201; TM:112-113. Chỉ `betting` cho bấm cược (TM:161).
- **Đếm ngược**: số `timer` của khung 101 vẽ nguyên (GSI:190); client không tự đếm ⇒ server gửi 101 mỗi giây để số chạy.

## 5. Luật như client hiện

- **Ảnh hướng dẫn** (`sprites/s_sprites/message_huong_dan_choi_text_1.png`, "HƯỚNG DẪN CHƠI BẦU CUA TECHPLAY"):
  - "Tiền thắng = Tiền cược x2(3,4) nếu ra 1(2,3) xí ngầu" — tức trả **2×/3×/4× gồm vốn**, đúng `Games.BauCua.Paytable` (chủ dự án chốt
    Q2 2026-10-15).
  - **"Siêu thắng lớn"**: "Một số cửa đặt cược sẽ được chọn ngẫu nhiên và áp dụng tỷ lệ 'Siêu thắng lớn', cho phép người chơi thắng tới
    30 lần đặt": trúng 1 linh vật 1:3–5, 2 linh vật 1:5–15, 3 linh vật 1:10–30 (ví dụ x5 một Bầu, x15 hai Cua, x30 ba Cá). Trên dây: ô
    `multipliers` của 101/104 (§3.2), do upstream chọn mỗi ván.
- **Chip**: server-list `_listChips` = 10K, 20K, 50K, 100K, 200K, 500K, 1M, 2M, 5M, 10M, 20M, 50M (DM:110), chỉ những giá trị có chip
  trong cảnh mới hiện (`r005/C5BCLChipController.ts:90-101`; cảnh có 1K, 5K, 10K, 50K, 100K, 500K, 1M, 5M, 10M, 20M, 50M) ⇒ người chơi thấy
  **10K, 50K, 100K, 500K, 1M, 5M, 10M, 20M, 50M**. Mọi lệnh client dựng được là bội 10.000.
- **Trần**: 500.000.000 mỗi cửa (TM:81, Noti:66), client tự chặn. Không có trần ván, không có cửa loại trừ (cược cả 6 cửa được).
- Không có tỷ lệ phế nào trên giao diện.

## 6. REST (API, HTTP)

| Lời gọi | URL (CFG) | Xác thực | Đọc | Ghi chú |
|---|---|---|---|---|
| get-token | `SPORT_DOMAIN_URL + "?command=get-token"` | `Authorization: <access token trần>` | `status`, `data.token` | lõi: `/gw/live/sport/` |
| refresh-money | `REFRESH_MONEY_API_URL` | như trên | `status`, `data.balance` | gọi sau 100/103/104/tip (DM:145-154, :446-448), mỗi giây một lần, 2 lần |
| ranking | `RANKING_URL + "323"` (CFG:43, :77-79) | như trên | `status`, `data[{displayName,total}]` | lõi trả `data:[]` (Q8) |
| refreshToken | `ID_DOMAIN_URL + "id?command=refreshToken&refreshToken=" + rt` (CFG:49-51) | access token cũ | `data.accessToken` | HTTP:140-152; khi thân `status = 500` (HTTP:49-79), tối đa 5 lần mỗi phiên (đếm tĩnh, không bao giờ về 0) |
| stream-token | POST `STREAM_TOKEN_API_URL` `{groupId, streamId, site}` | `Authorization: <refresh token>` | `success == 1`, `data.token` | API:78-93; lõi làm ở C3a.2 |

Khoá endpoints.json của bundle (đều `""` ở `b5178747`): `CONFIG_URL`, `ID_DOMAIN_URL`, `WSURL`, `CHAT_WSURL`, `SPORT_DOMAIN_URL`,
`STREAM_TOKEN_API_URL`, `REFRESH_MONEY_API_URL`, `VIDEO_APP_URL`, `RANKING_URL` (CFG:13-41). `""` ⇒ giá trị `khong-cau-hinh.invalid`.

## 7. Chat (lõi, `/ws/c5-chat`)

URL `CHAT_WSURL + "?access_token=" + agentToken + "&room_id=" + CHAT_WSS_ROOM_NAME` (CFG:65-67). Mở ⇒ hiện màn chờ tới khung đầu (CHAT:83,
:89-99); **60 s không khung nào ⇒ nối lại kèm màn chờ** (CHAT:159-162). Lõi gửi `PONG` mỗi 30 s; từ `live-core-3` phòng `bau_cua_77784` là phòng của
ta (lõi giữ, làn đăng ký — THIET-KE-BAU-CUA-LIVE §4.3: chat của ta + bot chat, chủ dự án 2026-11-13). Hợp đồng client:

| Chiều | Khung | Nguồn |
|---|---|---|
| lên | `{"type":"FRONT_ROOM_DATA"}` lúc mở | CHAT:123-127 |
| lên | `{"type":"FRONT_MESSAGE","body":{"message":<chữ>,"senderUserId":<user của 100>,"type":"MESSAGE"}}` | CHAT:129-138; gửi từ `C5BCLChatController.ts:230-234` |
| xuống | `{"type":"BACK_ROOM_DATA","body":{"messages":[{senderFullName, type, message}]}}` — lịch sử | CHAT:145; `C5BCLChatController.ts:72-120` |
| xuống | `{"type":"BACK_MESSAGE"\|"BACK_USER_EVENT"\|"BACK_ERROR","body":{senderFullName, type, message}}` | CHAT:148-156; `C5BCLChatController.ts:147-202` |

- **Client không tự hiện tin của mình**: chỉ gửi (`:234`) ⇒ server phải phát lại tin cho cả người gửi.
- Chặn ở client trước khi gửi: số dư < 20.000 ⇒ dòng "Số dư của bạn phải trên 20.000 để có thể chat" (`:231-232`); có từ dài hơn 8 ký tự
  ⇒ "Bạn không thể spam chat" (`:233`). Khi nhận, mọi tin `MESSAGE` có từ dài hơn 8 ký tự **bị bỏ** (`:111`, `:184`) — kể cả tin bot.
- `body.type`: `MESSAGE` (dòng thường) · `DEALER_TIPS` (`message` = `"<giá trị>-<chữ>"` ⇒ "[tên] đã tip <chữ>" + hình quà khớp giá trị;
  tên trùng mình ⇒ tiếng tip, `:186-195`) · `INSUFFICIENT_BALANCE` (dòng đỏ, `:196-201`) · `MESSAGE_LENGTH_EXCEEDED` (thông báo spam,
  `:202`). Lịch sử chỉ giữ `MESSAGE` và `DEALER_TIPS`.
- Tên có tiền tố "[TIP n]" khi khớp người thứ n của 114 (`:78-108`). Hộp chat giữ 100 dòng (`:41`). Biểu cảm: `"emo::N"`, N 1–24
  (`r007/C5BCLHelper.ts:61-119`).

## 8. Video (lõi, C3a.2)

`DONE_GET_AGENT_TOKEN` → stream-token → `location.href.split("?")[0] + "/internal/livestream_page/c5_baucualive_withautoplay.html?stream-name=XpjSI-h4o0U&jwtoken=<vé>&muted=…&platform=…"`
(CFG:23, :39, :61-63; WV:102-125). Trang báo `video_played_signal` / `video_paused_signal` bằng `postMessage` (GC:32-34); tạm dừng ⇒
xin vé lại. Bản build chưa có trang player (THIET-KE-LIVE §2). Không có vé ⇒ không video, phần còn lại chạy.

## 9. `result_raw` của 323

- Gương ván `game.live_round.result_raw` giữ **nguyên văn chuỗi upstream**, cùng một dạng ở hai đường 104 và lịch sử của 100
  (`C5Results.Canonical`, THIET-KE-LIVE §4.3): **ba con, gạch nối**, ví dụ `chicken-chicken-crab`. Thứ tự là thứ tự upstream gửi.
- **Đo trên prod (lead, 2026-11-12, giao dịch chỉ-đọc):** 632 ván phase 2 (số ván 861187…861818), **cả 632** khớp
  `^(deer|gourd|chicken|fish|crab|shrimp)(-(deer|gourd|chicken|fish|crab|shrimp)){2}$`, 0 dòng lệch; đếm con: chicken 294 · crab 334 ·
  deer 296 · fish 349 · gourd 308 · shrimp 315 (= 632 × 3). Mẫu: 861818 `gourd-gourd-chicken` (`result` = `{"result": "gourd-gourd-chicken"}`),
  861817 `gourd-fish-deer`, 861816 `crab-deer-chicken`. Cột `result` không mang `multipliers`.
- Chuyển cho client: 100 `history[].result` và 104 `result` = **chuỗi nguyên văn**; 101 `result` = **mảng** của `split('-')`.

## 10. Khung thật và điều còn chưa xác minh

Phiên "game-live" bắt sống 3 ván bàn 77784 (2026-11-12, socket chỉ-đọc riêng, không đụng monitor, token và tên người đã che; 222 khung ván
đầu). Đã xác minh, ghi vào §3.1, §3.2, §3.5, §3.6:
1. ✅ `multipliers` ở 101 từ `locked` (cả `waiting`, `showResults`), ở 104 và ở từng dòng `history` của 100; không ở `betting`.
2. ✅ Thứ tự `betting → locked → waiting → showResults`, `timer` và độ dài từng pha.
3. ✅ 104 tới mọi người ở bàn, `win:{}` khi không thắng.
4. ✅ `result`: mảng ở 101 `showResults`, chuỗi ở 104 và `history`.
5. ✅ Dạng `result_raw` trên prod (§9).

Còn mở: **nghĩa của số trong `win`** (tiền về gồm vốn hay lãi) và **tỷ lệ trả của một cửa có hệ số** (`"crab:3":10` là trả 10× hay 11×
gồm vốn) — cần một ván có cược, người bắt không cược. Ảnh hướng dẫn viết "1:3–5 … thắng tới 30 lần đặt".
