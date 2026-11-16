# Hợp đồng dây — TÀI XỈU JACKPOT (gid 327, bàn C5 77782)

Ngày: 2026-11-16 · Trạng thái: 🟢 HIỆN HÀNH — mọi khung, lệnh, khoá mà bundle `c5_taixiujackpot` gửi / đọc, đọc từ mã client (G0 của làn
`game/live-c5taixiu`); thiết kế server: `THIET-KE-TAI-XIU-JACKPOT.md`. Bản `C5Jackpot` của họ Tài Xỉu, ngoại lệ "bản Live" của CLAUDE.md §2
(lớp tiền Live chung). Đối chiếu với **bản bắt sống upstream** 2026-11-16 (phiên game-live, chỉ-đọc, 6 phút ~7 ván:
`H:\game-live\capture\c5-327-77782-2026-11-16T1611.jsonl` + `.summary.txt`; viết tắt CAP) và một câu đọc prod của lead (6 392 ván). Ô còn mở: §10.

## Mục lục
0. Nguồn và chữ viết tắt · 1. Khởi động trang · 2. Socket game: lệnh lên · 3. Socket game: khung xuống · 4. Trạng thái và đếm ngược ·
5. Luật như client hiện · 6. REST · 7. Chat · 8. Video · 9. `result_raw` của 327 · 10. Còn mở

## 0. Nguồn và chữ viết tắt

Đường dẫn tính từ `Client/assets/c5_taixiujackpot/_restored_scripts/` (repo client, `origin/main` = `1e2b2e25`, đã có vá #38/#39 video).

| Viết tắt | Tệp |
|---|---|
| VC | `r000/C5TXJP_ViewController.ts` (bộ điều khiển chính: mọi khung của socket game) |
| DEF | `r003/C5TXJP_Define.ts` (mã khung, tên cửa, trạng thái, URL) |
| INI | `r003/C5TXJP_Initor.ts` (cấu hình, đăng nhập, vé agent) |
| GB | `r003/C5TXJP_GameBridge.ts` |
| NET | `r000/C5TXJP_NetworkController.ts` (hai socket) |
| HTTP | `r003/C5TXJP_BaseHttpNetwork.ts` |
| BET | `r000/C5TXJP_BetController.ts` |
| HB / HBI | `r000/C5TXJP_HistoryBetViewController.ts` / `…HistoryBetItemViewController.ts` |
| JH / JHD | `r000/C5TXJP_JackpotHistoryViewController.ts` / `…JackpotHistoryDetailViewController.ts` |
| RK | `r000/C5TXJP_RankViewController.ts` |
| CHAT / CHI | `r000/C5TXJP_ChatViewController.ts` / `…ChatItemViewController.ts` |
| GIFT | `r000/C5TXJP_GiftPopupViewController.ts` |
| LS | `r000/C5TXJP_LiveStreamViewController.ts` |
| JP / JPR | `r002/C5TXJP_JackpotViewController.ts` / `r002/C5TXJP_JackpotReelController.ts` |
| SCN | `assets/c5_taixiujackpot/Scenes/c5_taixiujackpot.scene` |
| INTRO | `assets/c5_taixiujackpot/Data/assets_brand_s/Sprites/Popup/spr_introduce.png` (ảnh luật, popup "Hướng dẫn") |

Khung JSON phẳng `{code, …}`, văn bản; client chỉ dùng JSON (không MessagePack). Mọi khung xuống đi một đường: `NET` phát
`EVENT_ROOM_ON_MESSSAGE` (ba chữ S, DEF:156) với chuỗi thô (NET:73-76), VC `JSON.parse` rồi đọc `code` (VC:567-572). Họ C5 "C" (cùng
Rồng Hổ 320; `HUONG-DAN-VIET-GAME-LIVE.md` §7).

## 1. Khởi động trang

1. `INI.start` → `getRemoteConfig` (INI:70-90): GET `CONFIG_URL` (khoá endpoints.json `c5_taixiujackpot.CONFIG_URL`, DEF:120), giải `atob`
   (HTTP:30-47; bỏ khi `status == 500` hoặc thân rỗng). Không có CONFIG ⇒ trang đứng ở màn tải. `parseConfig` (INI:92-104) đọc:
   `c5_taixiujackpot_video_url_app`, `c5_taixiujackpot_video_url_endpoint_web`, `c5_taixiujackpot_ws_url`, `c5_taixiujackpot_chat_ws_url`,
   `api_domain`, `sport_domain`, `refresh_money_api_url`, `chat_ws_room_name`, `table_id`, `stream_group_id`, `stream_name` — khoá vắng ⇒
   giữ giá trị endpoints.json / hằng (DEF:120-152).
2. `getLoginInfo` (INI:106-115) GET `ID_DOMAIN_URL + "id?command=loginAccessToken"` (DEF:263-273) — server ta không có lệnh này (Q10 = B
   của lõi: **vá client**). Bản gốc ghi `GB.expireIn = data.expireIn` (INI:113).
3. `getAgentLoginAccessToken` (INI:117-126): GET `SPORT_DOMAIN_URL + "?command=get-token"` (DEF:275-277), `Authorization` = access token
   trần (HTTP:74) ⇒ `status == 0` ⇒ `GB.agentToken = data.token`, phát `C5_CONFIG_INITED`. `status ≠ 0` (khác 500): đứng.
4. `VC.onEventConfigInited` (VC:797-801): refresh-money mỗi 3 s (VC:244-249); `connectViewToGameServer` (VC:811-834): socket game, rồi khi
   nó mở thì xin vé video (§8), và socket chat; mỗi 5 s nếu một trong hai socket không mở thì nối lại cả hai (VC:803-809).
5. 🔴 **`GB.expireIn` khởi bằng `0`** (GB:29); mỗi khung 100 hẹn kiểm mỗi 2 s `expireIn - Date.now() <= 0` ⇒ phát
   `EVENT_ANONYMOUS_NETWORK` (VC:559-565, 611). Vá đăng nhập PHẢI đặt `expireIn` (mốc ms) không sớm hơn hạn vé, không thì trang tự
   bỏ vé 2 s sau khung 100 và lặp mãi. Rồng Hổ 320 không gọi hàm này (làn 320 kiểm, 2026-11-16) — hai bản khác nhau ở đây.
6. **`EVENT_ANONYMOUS_NETWORK`** (khung `user == "Anonymous"`, khung `code` 400, hay `expireIn` qua — VC:574, 607-608, 779): VC đóng
   socket, tắt video, dừng lịch (VC:317-324); INI xin đăng nhập + vé lại (INI:42-44). `closeGame` chỉ ở nhánh `loginAccessToken` trả 400
   (INI:113) và `LOGGED_IN_OTHER_DEVICE` (INI:46-48).
7. **Ẩn / hiện tab** (INI:50-60): ẩn ⇒ chỉ dừng hoạt cảnh, hũ về trạng thái thường, tắt tiếng video (VC:332-334); hiện ⇒
   `connectViewToGameServer` lại (VC:336-338): **xoá url iframe video** (`cleanLiveStream`), màn tải, nối lại hai socket, vé video mới.
8. **Socket game im 3 s** (không khung nào) ⇒ client đóng nó và nối lại (NET:66-75). Server phải gửi ít nhất mỗi giây (lõi: nhịp tim
   `C5LiveSocket.Heartbeat` = 1 s).

## 2. Socket game — lệnh lên

URL: `WEBSOCKET_GAME_URL + "?gameId=sb_77782&token=" + agentToken + "&tableId=77782"` (DEF:293-295; `C5_GAME_ID = "sb_77782"`,
`TABLE_ID = "77782"`, DEF:128-132). `GAME_ID = "327"` (DEF:130) chỉ dùng cho REST ranking (DEF:259-261). Không khung đăng nhập, không
ping. Mọi lệnh mang `tableId` và `gameId` (`"sb_77782"`).

| code | Tên (DEF:15-54) | Thân | Nguồn |
|---|---|---|---|
| 200 | BET | `{code, tableId, gameId, bets:[{type, amount}]}` — `type` ∈ `"big"` `"small"` `"even"` `"odd"` (DEF:55-60); một dòng mỗi lần bấm chip; "Đặt lại" / "X2" gửi một lệnh 1–4 dòng (tổng ván trước, hoặc gấp đôi) | BET:38-84; VC:345-375, 403-433 |
| 201 | TIP | `{code, tableId, roomId:"sicbo_77782", amount, gameId}`; 12 quà của cảnh: 1.000 · 5.000 · 10.000 · 20.000 · 50.000 · 100.000 · 200.000 · 500.000 · 1.000.000 · 5.000.000 · 10.000.000 · 20.000.000 | GIFT:130-138; SCN (12 nút quà) |
| 211 | REQUEST_BETS_HISTORY | `{code, tableId, gameId}` khi mở popup lịch sử cược | HB:163-167 |
| 216 | (không có trong enum) | `{code, type:"day", date:"YYYY-MM-DD"}` (ngày UTC, `toISOString`) — nút "Đại gia tip" | RK:145-152 |
| 219 | FETCH_JACKPOT_HISTORY | `{code, page, pageSize:5}` | JH:183-191 |
| 220 | FETCH_JACKPOT_HISTORY_DETAIL | `{code, includesPlayerBets:true, onlyJackpotWinners:true, playerBetsPage:1, playerBetsPageSize:25, roundId}` | JHD:117-127 |

Client tự chặn trước khi gửi: không trong `betting` ⇒ "Đã hết thời gian cược" (VC:527-541, DEF:180); tổng của mình một cửa + chip >
500.000.000 ⇒ "Bạn không thể cược quá 500M một cửa" (VC:528, DEF:106, 184); "Đặt lại" / "X2" thiếu số dư ⇒ "Không đủ số dư" (VC:352, 410).
Không chặn cược cả hai phía Tài–Xỉu hay Chẵn–Lẻ.

## 3. Socket game — khung xuống

### 3.1 Ô chung — đọc ở MỌI khung có `code` (VC:567-605, 745-778)

| Ô | Kiểu | Client làm | Nguồn |
|---|---|---|---|
| `code` | số ≠ 0 | không có ⇒ bỏ cả khung | VC:571-572 |
| `user` | chuỗi | `"Anonymous"` ⇒ §1.6; có ⇒ tên ở góc + `GB.user_name` (tô vàng dòng chat của mình, CHI) | VC:573-574, 596 |
| `roundNumber` | số | `"#" + n` ở bảng phiên; ván đang kể | VC:575, 596 |
| `state` | chuỗi | §4 | VC:576, 745-778 |
| `timer` | số giây | chỉ đọc khi `state == "betting"`: đếm ngược hai chữ số | VC:768-769 |
| `dealerName` | chuỗi | `setDealerName` cho trang video | VC:579, 592 |
| `tableBets` | `{big, small, even, odd}` số | CHỈ khi `state` là `waiting` hoặc `betting`; chỉ ô có giá trị (0 / vắng ⇒ nhãn giữ số cũ) | VC:745-758 |
| `tableBetsPlayers` | `{even, odd, small, big}` | số người mỗi cửa (`x \|\| "0"`) | VC:581, 596-605 |
| `jackpotAmounts` | `{jackpot}` số | số hũ ở khung hũ (`formatMoney`) | VC:580, 592-595 |
| `jackpot` | đánh chỉ số được, `[a, b]` hay `"ab"` | dừng hai cuộn slot ở mặt `a`, `b`; `a == b` và là 1 hoặc 6 ⇒ hoạt cảnh "đôi" | VC:582, 587-591; JP:101-105 |
| `history`, `result` | xem 3.2 / 3.4 | | |

- **Upstream (CAP):** mọi 101 mang `code, gameId:"lctp_sicbo_77782", roundId, roundNumber, state, timer, dealerName ("FIONA"), players, qbPlayerCount,
  tableBets{big,even,odd,small}, tableBetsPlayers{…} (số người), lastRoundId, jackpotAmounts{jackpot}`; `jackpot:["a","b"]` (chuỗi) **chỉ từ
  `locked` trở đi** (locked 22 · waiting 99 · starting 67 khung có, betting 0); `result` ở `starting`. `gameId`, `players`, `qbPlayerCount`, `roundId`,
  `lastRoundId` client không đọc.
- 🔴 Hai cuộn slot hũ quay từ khung `betting` đầu tiên của ván (`JP.startSpin`, VC:770) và **chỉ dừng khi một khung có `jackpot`** (JPR:69-105,
  `update` quay mãi khi `isSpinning`): upstream dừng nó lúc khoá. Server gửi `jackpot` khi gương ván có slot (feed ghi từ `locked`), không bao giờ
  ở khung `betting`; ván không có slot ⇒ cuộn quay tới khung có slot kế tiếp (THIET-KE §4.5).

### 3.2 100 INITIAL_MESSAGE (VC:610-647)

`{code:100, user, roundNumber, state, timer?, dealerName, tableBets?, tableBetsPlayers?, jackpotAmounts?, jackpot?, userBets?, history}`

- Lúc nhận: hẹn kiểm `expireIn` (§1.5), nhạc nền, đọc refresh-money, xoá nhãn tiền của mình rồi ghi lại từ `userBets` `{big, small, even, odd}`
  (tổng của mình mỗi cửa ván đang kể; cũng là mức client tự chặn 500M).
- `history`: mảng mới nhất trước `[{result:"a,b,c", roundNumber}]`; client lấy 35 dòng đầu (`maxSoiCau`, VC:195-196), cảnh có 32 ô cầu.
  Dòng 0 PHẢI có `roundNumber` (`.toString()`, VC:643) — nó là "ván trước" của khung video (`setSessionId`, `setDice`).
- Upstream (CAP): khoá `code, gameId, tableId, user, user_uuid, balance, roundNumber, roundId, state, history (100 dòng), players, qbPlayerCount,
  chatRoomId, userBets` (`{}` khi chưa cược); dòng `history` = `{roundId, roundNumber, result, minislot:["x","y"]}` (`minislot` client không đọc).

### 3.3 103 BET_ACCEPTED (VC:707-723)

`{code:103, bets:{big?, small?, even?, odd?}}` — **tổng** của người chơi mỗi cửa sau lệnh (ghi đè nhãn, làm mức "Đặt lại" / "X2" của ván
sau); client đọc lại refresh-money và phát tiếng cược.

### 3.4 104 ROUND_RESULT (VC:648-706)

`{code:104, roundId, result:"a,b,c", win_options:["small","odd"], win:{big?, small?, even?, odd?, jackpot?}, isJackpot?}`

- `win_options`: tên cửa thắng ⇒ hoạt cảnh cửa thắng (VC:668-681).
- `win`: client CỘNG mọi ô (cả `jackpot`) và hiện `"+" + tổng` 4 s nếu > 0 (VC:682-695, `r000/C5TXJP_NotifyWinMoneyViewController.ts`).
  **Gồm vốn** (chủ duyệt Q9): ảnh luật "Tỷ lệ thanh toán đã bao gồm tiền cược" (INTRO), lịch sử cược tính lãi = `winAmount − betAmount` (HB:130), và
  khung 118 thật: `winAmount − winJpAmount = 1,95 × betAmount` đúng từng đồng ở cả ba người của lần nổ 553278 (CAP).
- Upstream (CAP), người không cược: `{code:104, gameId, roundId, tableId, result:"2,5,6", jackpot:["1","1"], isJackpot:false, win:{},
  win_options:["big","odd"]}` — gửi cho mọi người ở bàn.
- `isJackpot == 1` ⇒ tiếng + trạng thái hũ nổ (VC:668; JP:60-81).
- Client đặt lại tổng phiên, đọc lại refresh-money, thêm `{roundId, result}` vào đầu cầu (VC:696-705).

### 3.5 Lỗi và khung khác của socket game

| code | Client làm | Nguồn |
|---|---|---|
| 108 TIP_ACCEPTED | đọc lại refresh-money, tiếng tip | VC:724-727 |
| 406 BET_INSUFFICIENT_BALANCE | "Không đủ số dư"; bật lại "Đặt lại" / "X2" khi đang cược | VC:731-733 |
| 412 TIP_TRANSACTION_FAILED · 413 TIP_INSUFFICIENT_BALANCE | "Không đủ số dư" | VC:728-736 |
| 417 NO_MESSAGE_RECEIVED | popup "Máy chủ không ổn định vui lòng thử lại sau" + OK | VC:737-743, DEF:178 |
| 400 ANONYMOUS_NETWORK (và `user:"Anonymous"`) | §1.6 | VC:607-608 |
| 106 BETS_HISTORY | §3.6 | HB:80-148 |
| 114 TOP_TIPS | §3.7 | RK:100-124 |
| 117 / 118 | §3.8 | JH, JHD |
| 101, 1, khác | không có nhánh riêng: chỉ phần ô chung 3.1 | VC:606-744 |
| 102 BALANCE_UPDATE | **không ai đọc** (grep cả bundle): số dư chỉ qua refresh-money (§6) | — |

### 3.6 106 — lịch sử cược của mình (HB:80-148, HBI:68-90)

`{code:106, bets:[{betAmount, betOption, createdAt, roundNumber, roundResult, status, winAmount}]}` — mỗi phần tử MỘT (ván, cửa):
- `betOption` ∈ `big` `small` `even` `odd`; `roundNumber` bắt buộc; `createdAt` thứ `new Date()` đọc được; `roundResult` `"a,b,c"` (đọc
  không được ⇒ "-"); `winAmount` = tiền về gồm vốn (lãi = Σ `winAmount − betAmount`, HB:130, 138); `status` chép, không hiện.
- Client gộp các dòng **liền nhau** cùng `roundNumber` ⇒ server xếp theo ván, mới nhất trước. Lỗi gốc: hai dòng cùng (ván, cửa) thì dòng
  sau bị bỏ (HB:136-141) ⇒ gửi sẵn tổng mỗi (ván, cửa).
- Rỗng ⇒ "Không có dữ liệu"; không gì trong 2 s ⇒ cũng vậy (HB:169-172). Hiện: `#ván`, giờ + ngày, lãi (đỏ khi âm), "Tài-Chẵn"… +
  `"a-b-c"`, tiền mỗi cửa "Tài:", "Chẵn:", "Xỉu:", "Lẻ:" (HBI:86-89, DEF:204-224).

### 3.7 114 — "Đại gia tip" (RK:100-124)

`{code:114, data:[{displayName, amount}]}` — chỉ 10 dòng đầu được vẽ (RK:113-120); rỗng ⇒ "Không có dữ liệu". Đọc cả khi popup đóng.

### 3.8 117 / 118 — lịch sử hũ (JH:119-138, JHD)

- 117: `{code:117, history:{count, docs:[{id, createdAt, number, result, jackpotProgressiveAmounts:{jackpot}}]}}`. `history` vắng ⇒ lỗi
  JS (JH:123); `docs` rỗng ⇒ "Không có dữ liệu". Trang kế khi `page × 5 < count`. Biểu tượng 1 / 6 sáng theo `result.indexOf("1")` /
  `indexOf("6")` (`r000/C5TXJP_JackpotHistoryItemViewController.ts:65`).
- 118: `{code:118, detail:{createdAt, players:{docs:[{displayName, betAmount, winJpAmount}]}}}`; hạng = vị trí + 1.
- Upstream (CAP): 117 `{message:"Jackpot history", history:{count:543, docs:[{id:"77782-<ms>", number, result:"6,6,6", startTime, endTime,
  status:"CONCLUDED", jackpotAmounts, jackpotResultAmounts, jackpotProgressiveAmounts:{jackpot}, jackpot:{betType:"big", values:["6","6"],
  jackpotKey:"jackpot"}, jackpotWinnerCount, createdAt, updatedAt, …}]}}`; 118 `{message:"Round detail", detail:{…cùng ô…, players:{docs:[{username,
  displayName, memberId, uid, betAmount, winAmount, winJpAmount}]}}}` (`winAmount`, `winJpAmount` số thực ở upstream; của ta là số nguyên).

## 4. Trạng thái và đếm ngược (DEF:85-95, VC:745-778, 836-838)

Chuỗi `state` client biết: `idle` `betting` `locked` `waiting` `result` `starting` `hold` `newshoe` `none`.

| `state` | Client làm |
|---|---|
| `starting` | đặt cờ "ván mới": khung `betting` kế xoá mọi nhãn tiền (của mình và cả bàn); bỏ dấu "đã báo Ngưng cược"; về 0 tổng phiên (VC:775) |
| `betting` | cho cược; `timer` → đếm ngược; lần đầu của ván: "Xin mời đặt cược" + cuộn slot quay (VC:760-774) |
| `locked` | đếm "00"; lần đầu của ván: "Ngưng cược" + hoạt cảnh nạp hũ (VC:775) |
| `waiting` · `result` | đếm "00" (`waiting` còn ghi `tableBets`) |
| `newshoe` | xoá nhãn, "Đổi hộp bài" (VC:775) |
| khác / vắng | không gì |

🔴 Cờ "đã báo Ngưng cược" chỉ được bỏ ở `starting` (VC:775) và lúc nạp màn (VC:469); cờ "đã báo Xin mời" bỏ ở 104 (VC:659). Không bao giờ gửi
`starting` ⇒ từ ván thứ hai: "Ngưng cược" không hiện, nhãn tiền ván trước không xoá. "Đặt lại" / "X2" bật khi `betting` và ván trước có cược
(`roundNumber` hơn ván cược 1, VC:774-777).

**Upstream (CAP, 6 ván liền):** `betting` (`timer` 20 → 0, ~19 s) → `locked` (~5 s, `timer` 0) → `waiting` (18–34 s, Dealer lắc) → `starting`
(~6,3 s, mang `result`; 104 cùng lúc) → `betting` của ván kế. **Không bao giờ có `result`, `idle`, `hold`, `newshoe`.** Ván ~50–68 s; prod:
`time_bet` 20 s (lead).

## 5. Luật như client hiện

- **Bốn cửa:** Tài `big`, Xỉu `small`, Chẵn `even`, Lẻ `odd` (DEF:55-60). Kết quả ba xúc xắc `"a,b,c"`: tổng ≤ 10 Xỉu, > 10 Tài; tổng chẵn
  Chẵn, lẻ Lẻ (DEF:188-198, cầu `r000/C5TXJP_SoicauItemViewController.ts`). **Bộ ba không có luật riêng** (grep "Bão", "triple": 0; INTRO
  không nêu): 1-1-1 là Xỉu + Lẻ, 6-6-6 là Tài + Chẵn.
- **Tỷ lệ `1:1.95` trên cả bốn ô** (SCN `Btn_BetBig|Small|Even|Odd/…/Lbl_TyleCuoc`); INTRO: "Tỷ lệ thanh toán đã bao gồm tiền cược" ⇒ cửa
  thắng trả 1,95 × tiền cược (19 500 phần vạn), cửa thua 0.
- **Chip** 10K 50K 100K 500K 1M 2M 5M 10M 20M 50M (DEF:73-84), mặc định 10K; trần 500M một cửa (DEF:106).
- **Hũ** (INTRO, nguyên văn): "Hũ Jackpot sẽ được tích lũy dựa trên tổng tiền đặt cược của toàn bộ người chơi sau mỗi vòng chơi. Vòng quay
  Slot bao gồm 2 biểu tượng xí ngầu xác định cửa thưởng sẽ chạy khi bắt đầu đặt cược và trả kết quả lúc máy lắc đang lắc xí ngầu." — "Hũ
  Jackpot nổ cho cửa XỈU + LẺ khi kết quả trên Vòng quay slot ra 1-1, và kết quả trên máy lắc xí ngầu ra 1-1-1." — "Hũ Jackpot nổ cho cửa
  TÀI + CHẴN khi kết quả trên Vòng quay slot ra 6-6, và kết quả trên máy lắc xí ngầu ra 6-6-6." — "Thưởng hũ Jackpot = CƯỢC của bạn đặt vào
  các cửa được thưởng / TỔNG CƯỢC vào các cửa được thưởng × Giá trị hũ Jackpot tại thời điểm nổ".
- **Hũ — kiểm bằng khung thật (CAP):**
  - Mặt slot chỉ là **1 hoặc 6** (100 ván lịch sử: 95 × "1", 105 × "6"); 57/100 ván slot ra đôi.
  - **Phải có bộ ba trùng mặt slot.** 21/100 ván có slot đôi VÀ bên của mặt đó thắng mà không bộ ba (vd 553684: `4,6,6` Tài, slot 6-6) — không ván
    nào nổ (lần nổ gần nhất 553278, trước cả 100 ván). Cả 5 lần nổ của trang 117 đầu đều là bộ ba trùng slot: 553278, 552369, 550988 `6,6,6` /
    6-6; 551694, 550208 `1,1,1` / 1-1 (cách nhau 675–909 ván). Luật "slot đôi + bên thắng" (không cần bộ ba) là SAI.
  - Bản ghi upstream chỉ nêu MỘT cửa: `jackpot.betType` `"big"` cho 6-6-6, `"small"` cho 1-1-1 — ảnh luật nói hai cửa (Tài + Chẵn, Xỉu + Lẻ).
    Khung 118 không phân biệt được (mỗi người: `winJpAmount / betAmount` = 24,7349 như nhau). Còn mở (§10).

## 6. REST (HTTP:49-78; mọi GET gắn `Authorization` = access token trần, `status == 500` ⇒ làm mới token rồi gửi lại)

| Đường (khoá) | Hỏi | Đọc | Nguồn |
|---|---|---|---|
| `CONFIG_URL` | GET, không token | base64 JSON (§1.1) | INI:76-90, HTTP:30-47 |
| `SPORT_DOMAIN_URL?command=get-token` | GET | `{status:0, data:{token}}` | INI:117-126 |
| `REFRESH_MONEY_DOMAIN_URL` | GET, mỗi 3 s + sau 100/103/104/108 | `{status:0, data:{balance}}` ⇒ nhãn số dư + `GB.gold` | VC:244-249, 784-795 |
| `GET_RANKING_DOMAIN_URL + "327"` | GET, nút "Xếp hạng" | xét **`code == 0`** (không xét `status`); `data` mảng `{displayName, total}`, **tối đa 10** (dòng 11 ném lỗi: chỉ có 10 ô, RK:172-180) | VC:293-305 |
| `ID_DOMAIN_URL + "id?command=refreshToken&refreshToken=…"` | GET | `{status:0, data:{accessToken}}` ⇒ `GB.user_token` | HTTP:139-151, DEF:267-269 |
| `STREAM_TOKEN_DOMAIN_URL` | POST `{streamId, site, groupId}` (lõi: `LiveEndpoints.StreamTokenPath` = `/gw/live/c5/stream-token`, `Platform.Api/Live/LiveEndpoints.cs:49`) | §8 | VC:816-832 |

Lỗi gốc: `retryCount` (HTTP:24) chỉ tăng, không bao giờ về 0, và nhánh 500 hết lượt thì không gọi callback lỗi (HTTP:57-61) ⇒ sau lần làm mới
token thứ năm trong đời trang (access token sống 15 phút: ~75 phút chơi), `isRefreshingMoney` kẹt `true` (VC:786-794): số dư đứng im. Vá
client (THIET-KE §7).

## 7. Chat (lõi, `/ws/c5-chat`)

- URL `WEBSOCKET_CHAT_URL + "?access_token=" + agentToken + "&room_id=sicbo_77782"` (DEF:126, 297-299; CONFIG `chat_ws_room_name` ghi đè).
  Mở xong gửi `{type:"FRONT_ROOM_DATA"}` (NET:93-96). Họ C: chat phải luôn mở (§1.4).
- Gửi khi ô nhập mất focus (`editing-did-ended`): `{type:"FRONT_MESSAGE", body:{senderUserId, message, type:"MESSAGE"}}` (CHAT:54-66).
  Chặn khi `gold <= 20.000` ("Số dư phải trên 20.000đ để có thể chat", DEF:108, 186) ⇒ lõi cần ≥ 20.001. Không chặn chuỗi rỗng (gửi `""`
  mỗi lần mất focus). Ô nhập dài nhất 150 (SCN `Node_EditBoxChat`, `_maxLength: 150`); không giới hạn độ dài từ.
- Nhận (CHAT:69-108): `BACK_ROOM_DATA` `body.messages[]` (20 dòng cuối); `BACK_MESSAGE` / `BACK_USER_EVENT` `body.{message, senderFullName, type,
  statisticBadge.DAILY_TIP?}` (dòng có `message` rỗng bị bỏ); `BACK_ERROR` chỉ xét `body.type == "INSUFFICIENT_BALANCE"` ("Không đủ số dư").
- `type` của dòng ∈ `MESSAGE` `USER_JOINED` `MOD_MESSAGE` `DEALER_TIPS` (CHI:252-272; khác ⇒ dòng trống). `DEALER_TIPS`: `message` =
  `"<tiền>-<tên quà>"` ⇒ hình quà theo tiền + " đã tip " + tên quà (6 ký tự, chữ hoa). Dòng thường `"tên(≤15): lời"`; `emo::N` thành biểu cảm.
- Vẽ: 20 ô có sẵn trong cảnh, dòng mới lấy ô đầu, chuyển cuối mảng, `setSiblingIndex(cuối)` (CHAT:121-127) — mỗi dòng một ô (không dính lỗi
  vẽ lặp #35 của Bầu Cua). `BACK_ROOM_DATA` gán ô 0..N−1 theo thứ tự mảng ô hiện tại và không xoá ô thừa ⇒ sau một lần nối lại có thể còn dòng
  cũ / lệch thứ tự: **(chưa xác minh — kiểm ở e2e)**. Lịch sử rỗng không chặn dòng mới (không có cờ "đã nạp" như #36/#37).

## 8. Video (lõi, C3a.2 + vá #38/#39)

- Khi socket game mở: POST `STREAM_TOKEN_DOMAIN_URL` `{streamId:"XpjSI-yZJhd", site:<hostname>, groupId:"33d04293-…"}` (VC:816-832; DEF:150-152)
  ⇒ `success` ⇒ `getVideoStreamURL(data.token, data.url)` (DEF:280-291, vá #38) ⇒ `playLiveStreamVideo`: `&isMuted=0|1`, `allowLiveVideo` (vá #39),
  gán url (LS:110-130).
- Lộ khung: iframe nạp ngoài màn hình; sau sự kiện `loaded` (tải trang), lịch 0,1 s kéo khung về chỗ khi không popup nào mở (LS:52-73) — **không
  chờ tín hiệu "đã phát"** ⇒ không dính lỗi #40 của Bầu Cua (VA-CLIENT #41 "không bundle nào dính lỗi tween #40"; làn 320 cùng kết luận).
- Lệnh cho trang video (`postMessage("messagetogame://…")`): `setDealerName`, `setSessionId("#ván trước")`, `setDice("abc")` (dấu phẩy bỏ,
  DEF:200-202), `soundOn`/`soundOff` (VC:583-592; LS). Trang → game: `"c5txjp_blackscreen_click"` (LS:24-26).
- Hiện tab lại ⇒ `cleanLiveStream` + vé mới + nạp lại (§1.7) — bẫy chuyển tab, vá kiểu #41 (THIET-KE §7).

## 9. `result_raw` của 327

- Hợp đồng lõi: **ba xúc xắc, dấu phẩy** — `"1,1,3"` (`THIET-KE-LIVE.md` §4.3; feed C5 ghi nguyên chuỗi upstream, hai đường 104 và lịch sử 100
  như nhau: `C5Results.Canonical` trả nguyên văn cho mọi gid khác 320, `C5FeedClient.cs:260-278`). Đúng chuỗi client đọc (DEF:188-209).
- `jackpot_raw` / `is_jackpot` của 327: feed C5 ghi `null` / `false` cho mọi bàn C5 (`C5FeedClient.cs:205, 278`); `LiveDealerRound.JackpotAmount`
  null cho bàn C5 (`LiveTableRecords.cs:19-22`) ⇒ gương ván **không có gì về hũ** của 327.
- **Prod (lead đọc chỉ-đọc, 2026-11-16):** 6 392 / 6 392 ván khớp `^[1-6],[1-6],[1-6]$` (vd `1,3,4`, `2,5,5`, `3,3,3`); `is_jackpot` = false và
  `jackpot_raw` = NULL mọi dòng; `dealer_name` "FIONA"; `time_bet` 20 s.

## 10. Còn mở

Đã đóng nhờ CAP và câu đọc prod: trạng thái và thứ tự (§4), hình và chỗ của `jackpot` / `jackpotAmounts` / `isJackpot` / `tableBetsPlayers`
(§3.1, §3.4), `win` gồm vốn (§3.4), 104 cho người không cược (§3.4), luật nổ cần bộ ba (§5), dạng `result_raw` (§9).

1. **Hũ chia trên một hay hai cửa:** ảnh luật nói Tài + Chẵn / Xỉu + Lẻ; bản ghi upstream chỉ nêu `betType` `big` / `small` (§5). Thiết kế theo ảnh
   luật (THIET-KE §3.3); bằng chứng phân biệt chỉ có khi bắt được 104 / 118 của một lần nổ mà có người cược Chẵn hay Lẻ.
2. Giá trị `status` của 106 (client không hiện; bản bắt có `bets: []`).
3. Hũ của ván nổ lấy số nào: `jackpotAmounts` (lúc mở / đang cược) hay `jackpotResultAmounts` (lúc kết quả) — lõi chốt khi làm L2/L3.
