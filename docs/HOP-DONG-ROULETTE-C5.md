# Hợp đồng dây — ROULETTE C5 (gid 435, C5 "Roulette" bàn 77886)

Ngày: 2026-11-18 · Trạng thái: 🟢 HIỆN HÀNH — mọi khung, lệnh, khoá mà bundle `c5-roullet` gửi / đọc, đọc từ mã client (G0 làn
`game/live-c5roulette`); thiết kế server: `THIET-KE-ROULETTE-C5.md`. Bản Live của họ Roulette (CLAUDE.md §2, ngoại lệ bản Live).

## Mục lục

0. Nguồn và chữ viết tắt · 1. Khởi động trang · 2. Socket game: lệnh lên · 3. Socket game: khung xuống · 4. Tên cửa, trạng thái, đếm
ngược · 5. Luật như client hiện · 6. REST · 7. Chat · 8. Video · 9. `result_raw` của 435 · 10. Khung upstream và điều chưa xác minh

## 0. Nguồn và chữ viết tắt

Mọi đường dẫn tính từ `Client/assets/c5-roullet/_restored_scripts/` (repo client, `origin/main` `6b2a149b`; bundle chưa từng được vá —
`git log origin/main -- assets/c5-roullet` chỉ có commit đầu `4efa9553`). Cảnh: `Client/assets/c5-roullet/scenes/c5_roullet.scene`.

| Viết tắt | Tệp |
|---|---|
| CFG | `r007/C5RoulletConfig.ts` |
| NWH | `r006/C5RoulletNetWorkHandler.ts` |
| DM | `r000/C5RoulletDataManager.ts` |
| GC | `r000/C5RoulletGameController.ts` |
| BV | `r000/C5RoulletBetView.ts` |
| BI | `r000/C5RoulletBetItem.ts` |
| WLI | `r000/C5RoulletWinlightItem.ts` |
| ST | `r000/C5RoulletStatistic.ts` |
| GSI | `r005/C5RoulletGameStateInfo.ts` |
| MWN | `r005/C5RoulletMoneyWinNoti.ts` |
| CHIP | `r005/C5RoulletChipController.ts` |
| API · HTTP | `r006/C5RoulletCallAPI.ts` · `r006/C5RoulletHttpNetworkHandler.ts` |
| CNH | `r006/C5RoulletChatNetworkHandler.ts` |
| CC · CV · CIV | `r001/C5RoulletChatController.ts` · `r001/C5RoulletChatView.ts` · `r001/C5RoulletChatItemView.ts` |
| GP | `r001/C5RoulletGiftPopup.ts` |
| HBP · HBI2 · HDI | `r002/C5RoulletHistoryBetPopup.ts` · `r002/C5RoulletHistoryBetItemView_2.ts` · `r002/C5RoulletHistoryDetailBetItem.ts` |
| RP | `r002/C5RoulletRankPopup.ts` |
| WV | `r005/C5RoulletWebview.ts` |
| IDLE | `r000/C5RoulletIdleDetector.ts` (lớp `RoulletIdleDetector`) |
| SU · HLP | `r007/C5RoulletStringUtils.ts` · `r007/C5RoulletHelper.ts` |

Mã chết (khuôn Bầu Cua, 0 thể hiện trong cảnh): `C5RoulletTipController`, `RoundHistoryPanel`, `RoundHistoryItemView`, `RoundResult`, `Dice`,
`TableManager`, `TableBet(Bonus)`, `InfinityScrollView`, `FixedLayout`, `MiniSpawn`, `AssetManager` — không phải hợp đồng.

Khung JSON phẳng, văn bản; client chỉ nói JSON. Bundle là **bản nhân bản của Bầu Cua Live 323** (`c5-baucua-livestream`: cùng tệp, cùng lớp
mạng — `roomName = "C5BauCuaLive"`, NWH:73) ⇒ họ C5 **A**. `parseStringToResult` là hàm đồng nhất (`r007/C5RoulletHelper.ts:52-54`).

## 1. Khởi động trang

1. `GC.onLoad`: `C5RoulletGameInfo.init()` đọc `localStorage` của sảnh `user_token`, `refresh_token`, `user_name`, `user_password`
   (`r007/C5RoulletGameInfo.ts:30-35`).
2. `GC.start` → `getRemoteConfig` (GC:64-78), hai đường:
   - **get-bid** (`GameConfigManager.c5Config`, CFG:81-83) chỉ khi `c5Config.c5_roullet_ws_url` VÀ `S_GAME_CONFIG.api_domain` cùng có (GC:68).
     Lõi không gửi khoá đầu (`BootWireModels.cs:99-105`), sảnh không có khoá sau ⇒ **không bao giờ chạy**.
   - **CONFIG_URL** (thực tế): GET `CONFIG_URL` không Authorization, thân **base64** ⇒ `atob` ⇒ `JSON.parse`; nhận khi HTTP 200–399 và
     `status != 500` (API:24-27, HTTP:33-50, cờ base64 GC:77). Gọi MỘT lần lúc khởi động. Hỏng ⇒ trang đứng, không lỗi.
3. `parseConfig` (GC:80-86) đọc:

   | Khoá CONFIG | Đích | Thiếu thì |
   |---|---|---|
   | `api_domain` | `ID_DOMAIN_URL` | 🔴 thành `undefined` — không dự phòng endpoints.json (GC:81) |
   | `sport_domain` | `SPORT_DOMAIN_URL` | 🔴 như trên |
   | `c5_roulletlive_ws_url` | `WSURL` | giữ endpoints.json (≠ khoá cổng `c5_roullet_ws_url` của đường get-bid) |
   | `c5_chat_ws_url` | `CHAT_WSURL` | giữ endpoints.json |
   | `c5_stream_token_api_url` | `STREAM_TOKEN_API_URL` | giữ endpoints.json |
   | `c5_roullet_video_web_url` | web: `VIDEO_URL = <href trang trước "?"> + (khoá ‖ VIDEO_WEB_URL)` (GC:82-84) | dùng `VIDEO_WEB_URL` |
   | `c5_roullet_video_app_url` | native: `VIDEO_URL` (GC:85) | — |

   ⇒ lõi phục vụ CONFIG của bundle `c5-roullet` qua MỘT dòng `C5BundleCatalog` (khuôn `XocDiaC5JackpotConfig.cs`): `api_domain`,
   `sport_domain`, `c5_roulletlive_ws_url`, `c5_chat_ws_url`, `c5_stream_token_api_url`; khoá video là của lõi (HUONG-DAN §2.10).
4. `getLoginInfo` (GC:88-96): GET `ID_DOMAIN_URL + "id?command=loginAccessToken"` (CFG:53-55) — **ta không có lệnh này** ⇒ vá đăng nhập
   bằng phiên sảnh (khuôn #35 / #44). `expireIn` ghi ở GC:94, không ai đọc.
5. `getAgentLoginAccessToken` (GC:103-109; API:37-44): GET `SPORT_DOMAIN_URL + "?command=get-token"`, `Authorization` = access token trần
   (HTTP:78) ⇒ `status == 0` ⇒ `agentToken = data.token` ⇒ mở socket game, socket chat, phát `DONE_GET_AGENT_TOKEN` (video). Lỗi ⇒ im lặng.
6. HTTP chung (HTTP:52-82): thân phải JSON; `status == 500` ⇒ `id?command=refreshToken&refreshToken=…` (HTTP:143-155, CFG:49-51) rồi gửi
   lại, tối đa 5 lần cả phiên (`retryCount` static không bao giờ đặt lại).
7. **IDLE** (có trong cảnh, chỉ bundle này có): `RECONNECT_INTERVAL = 54e4` — **mỗi 9 phút** kể từ lúc vào, bất kể người chơi làm gì ⇒
   `closeAllConnect()` (đóng hai socket, `CLEAN_WEBVIEW` xoá video) + `getLoginInfo()` (IDLE:23-28) ⇒ video tải lại từ đầu mỗi 9 phút.
8. Ẩn tab (GC:115-124): đóng popup, xoá video, đóng hai socket. Hiện tab (GC:126-131): đóng lại, xin vé mới, màn đen, đếm nối lại ≤ 1 s
   (NWH:231-233). Không tải lại cả game. `removeEventListener(…bind(this))` (GC:53) không gỡ được (lỗi gốc như 323, vô hại).

**endpoints.json** (`Client/build-templates/web-mobile/endpoints.json:51-59`): cả 9 khoá `c5-roullet.*` đang là `""` (⇒ mặc định
`khong-cau-hinh.invalid`, CFG:13-41). `REFRESH_MONEY_API_URL` và `RANKING_URL` không bị CONFIG ghi đè ⇒ phải đặt trong endpoints.json;
`CONFIG_URL` = `/gw/live/c5/config/c5-roullet` (HUONG-DAN §2.8).

## 2. Socket game — lệnh lên

URL: `WSURL + "?token=" + agentToken + "&tableId=" + TABLE_ID + "&gameId=" + GAME_ID` (CFG:69-71); `TABLE_ID = "77886"`, **`GAME_ID =
"lctp_roulette_77886"`** (CFG:19-21) — dạng DÀI, khác mọi bàn C5 khác; mọi lệnh mang đúng chuỗi này. Mở xong client gửi 211 rồi 216
(NWH:114-118 — `getHistoryBet`, `getTopTip`). Không khung đăng nhập, không ping: `sendPing` (NWH:98-100) chỉ `checkConnection`
gọi, và không tệp nào gọi `checkConnection` của socket game (grep: chỉ socket chat có `checkConnection` riêng).

| code | Tên (NWH:33-36) | Thân | Nguồn |
|---|---|---|---|
| 200 | BET | `{code, tableId:"77886", gameId:"lctp_roulette_77886", bets:[{type:"<tên dây>", amount:<số>}]}` | NWH:134-141; một phỉnh: BV:159-173 (`type = BET_TYPES[betType] + ":" + betID`, BV:162; cửa ngoài không có `:`); đặt lại: mọi dòng ván trước (BV:501-506); x2: mọi dòng ván trước × 2 (BV:508-520) |
| 201 | TIP | `{amount, code, roomId:"roulette_77886", tableId, gameId}`; rồi tự đọc lại số dư | NWH:143-152 |
| 211 | BET_HISTORY | `{code, tableId, gameId}` — lúc mở socket và mỗi lần mở popup lịch sử | NWH:154-160 |
| 216 | TOP_TIP | `{code, tableId, type:"day", date:"yyyy-MM-dd" (UTC), gameId}` | NWH:162-177 |

Client chặn trước khi gửi 200: pha phải `betting` (BV:160; không thì `SHOW_END_BETTING_NOTI`), số dư ≥ phỉnh đang chọn (BV:164; không thì
`SHOW_NOT_ENOUGH_MONEY_NOTI`). Đặt lại / x2 chỉ khi pha `betting`, chưa cược ván này và có cược ván trước (BV:247-271, :501-520).
`_maxBetPerTable = 5e8` khai báo (BV:94) nhưng không ai đọc (grep) ⇒ client KHÔNG tự chặn trần mỗi cửa.

Phỉnh: `_listChips` = 10K 20K 50K 100K 200K 500K 1M 2M 5M 10M 20M 50M (DM:158), giao với phỉnh có trong cảnh (CHIP:102-113) ⇒ mọi số tiền
một dòng là bội của 10.000 (đặt lại = tổng các phỉnh, x2 = gấp đôi tổng: vẫn bội 10.000).

## 3. Socket game — khung xuống

Client **chỉ xử** 100, 101, 102, 103, 104, 106, 114, 407 (NWH:196-224). **1 ERROR, 110 USER_TIP, 109 "Top winners" bị bỏ qua** (có trong
enum NWH:56-65 hoặc không có, không có nhánh). Mọi khung đặt lại đồng hồ im lặng: **5 s không khung nào ⇒ nối lại** (`_timeReconnect = 5`,
NWH:76-77, :119-122, :226-229) — khác 323 (10 s). (R) = thiếu là client ném lỗi hoặc vẽ sai.

### 3.1 100 INITIAL (DM:217-231)

| Ô | Kiểu | Client làm gì |
|---|---|---|
| `user` | chuỗi | tên người chơi (DM:219) |
| `balance` | số | số dư hiện (DM:220) |
| `roundNumber` | số | số phiên `#…` (DM:221-222) |
| `tableId` | chuỗi | **ghi đè `TABLE_ID`** (DM:223) (R): gửi `"77886"` |
| `chatRoomId` | chuỗi | **ghi đè tên phòng chat** (DM:224) (R): gửi `"roulette_77886"` |
| `history` | mảng | (R) **≥ 50 dòng**: vòng lặp cứng `n < 50` đọc `e[n].roundId` (DM:234-244) — thiếu ⇒ `TypeError`, các bước sau của khung (thống kê, số người, đọc số dư) không chạy. Mỗi dòng: `roundId`, `roundNumber`, `result` (CHUỖI `"0".."36"`), `multipliers` (`{"straight:N": hệ số}`). Thống kê đọc tối đa 100 dòng (ST:122-177: số nóng/lạnh, biểu đồ %); dấu "X" khi `multipliers` có khoá `straight:<result>` (ST:127-136) |
| `players` | số | số người ở bàn (DM:228-229, GSI:151-153) |

**Không đọc `userBets`** (khác 323 — DM:217-231 không có nhánh nào): vào lại giữa ván, client tự vẽ phỉnh từ `localStorage`
(`CURRENT_BET_KEY` khi `CURRENT_SESSION` trùng `roundNumber`, BV:310-317); server gửi 103 sau 100 để thiết bị khác cũng thấy (THIET-KE §6).
Upstream còn gửi `gameId`, `user_uuid`, `roundId`, `state`, `qbPlayerCount`, `userBets` (bản bắt §10) — client không đọc.

### 3.2 101 ROUND_UPDATE (DM:257-293; BV:285-416; GSI:155-168)

| Ô | Client làm gì |
|---|---|
| `roundNumber` | số phiên; đổi số = ván mới: xoá phỉnh của mình, cất ván vừa rồi làm "ván trước" cho đặt lại / x2 (BV:318-334) |
| `dealerName` | tên dealer hiện (DM:260-261) |
| `players` | số người (DM:262-263) |
| `state` | `betting` · `locked` · `waiting` · `result` · `starting` (DM:70-79; `none`, `idle`, `hold` có trong enum, không ai gửi) |
| `timer` | giây; chỉ hiện ở `betting` (GSI:156: ≥ 10 hiện thẳng, < 10 thêm "0"; pha khác "00") |
| `tableBets` | `{tên dây: tổng}` của cả bàn; ở `betting` client so với lần trước và bay phỉnh cho phần tăng (BV:335-409); pha khác xoá bộ nhớ đệm (BV:410) |
| `multipliers` | `{"straight:N": hệ số}`; ở `waiting`/`starting` vẽ huy hiệu `"X" + hệ số` trên ô số N (BV:411-413, WLI:78-83: `split(":")` lấy N và hệ số); pha khác ẩn |
| `result` | chuỗi số; có ⇒ thêm ván vào lịch sử + thống kê một lần mỗi `roundNumber` (DM:286-290, ST:95-114) |

GSI: `betting` ⇒ "Xin mời đặt cược"; `locked` ⇒ "Ngưng cược"; `waiting` ⇒ hoạt cảnh huy hiệu "Tỉ lệ siêu thắng lớn" (GSI:102-106, :155-168).
Mỗi 101 làm client gửi lại 216 (DM:291) — server trả 114 mỗi lần (rẻ: một câu đọc top tip, có thể đệm theo giây).

### 3.3 102 BALANCE (DM:324-327)

`{code, balance}` ⇒ DM phát lại `C5RoulletMessage.UPDATE_BALANCE` mà **không ai nghe** (grep: chỉ định nghĩa + DM:172, 185, 326) ⇒ không tác
dụng thấy được, không đổi cả số dư dùng để chặn cược. Tên và số dư CHỈ vẽ qua REST refresh-money (§6) hoặc sự kiện sảnh `"update-money"`
(DM:175-177, 204-215); khung 100 chỉ lưu `user`/`balance` (DM:218-220). Server vẫn gửi 102 như 323 (vô hại).

### 3.4 103 BET_ACCEPTED (DM:329-340; BV:439-499)

`{code, bets:{tên dây: TỔNG của người chơi trên cửa đó trong ván}}` — client giữ bộ đệm theo cửa, chỉ bay phỉnh cho phần tăng
(BV:444-481), ghi `localStorage` và thêm dòng "RUNNING" vào lịch sử cược (BV:482-496); rồi tự đọc lại số dư (DM:339).

### 3.5 104 PLAYER_WIN_RESULT (DM:295-322; BV:273-283; MWN:63-74)

| Ô | Client làm gì |
|---|---|
| `result` | chuỗi số; thắp ô số đó (BV:278) |
| `win_options` | mảng tên; thắp từng ô cửa ngoài trùng tên node (`red`, `odd`, `dozen_2`, `column_1`…; BV:279); có mặt ⇒ thêm ván vào lịch sử (DM:315-319, một lần mỗi `roundNumber`) |
| `win` | `{tên dây: tiền}`; client CỘNG mọi giá trị, > 0 ⇒ hiện "+tổng" (MWN:63-74) |
| `multipliers` | tuỳ chọn; đổi thành mảng chuỗi (DM:297-305) — upstream không gửi ở 104 |

Rồi tự đọc lại số dư (DM:321). Upstream gửi 104 cho mọi socket, `win:{}` khi không thắng (bản bắt).

### 3.6 106 BET_HISTORY

Trả lời 211 (NWH:154-160; gửi lúc mở socket và mỗi lần mở popup, HBP:120-122). `{code:106, bets:[…]}` — mỗi dòng MỘT cửa của một ván
(HBP:124-151):

| Ô | Client làm gì |
|---|---|
| `roundNumber` | `"#" + số`; dòng LIỀN KỀ cùng số gộp thành một ván (HBP:136) ⇒ server gửi các dòng của một ván liền nhau, mới nhất trước |
| `createdAt` | `new Date(createdAt)` theo giờ máy, "HH:mm:ss\nDD/MM/YYYY" (HBI2:181-194, SU:61-64) |
| `status` | `"WIN"` / `"LOSE"` ⇒ hiện tiền ròng + ảnh kết quả; khác (vd. `"RUNNING"`) ⇒ ô tiền rỗng (HBI2:181-194); trạng thái ván = dòng đầu |
| `roundResult` | CHUỖI, `.split("-")` (HBP:130) — **null ⇒ ném**; `[0]` là tên sprite kết quả `"0".."36"` ⇒ ván đang chơi gửi `""` |
| `betOption` | tên dây (§4); `HDI:87-112` tách `":"` ⇒ chữ loại (`formatResultToVN`, SU:123-177: Đơn, Đôi, Dãy, Góc, Hai Hàng, Ba, Cột 1..3, Tá, Tài, Xỉu, Chẵn, Lẻ, Đỏ, Đen) + tối đa 6 sprite số; không có `":"` ⇒ sprite tên chính `betOption` |
| `betAmount` | tiền cược của dòng |
| `winAmount` | tiền về GỒM vốn: ròng ván = Σ(`winAmount` − `betAmount`) (HBP:136) |

Không phân trang, không trần (mọi dòng dựng một node, HBP:142-150). Không có 218/219 (grep).

### 3.7 114 TIP_RANKING (DM:342-352)

`{code, data:[{displayName, amount}]}` — `data` PHẢI là mảng (DM:344 đọc `.length`). DM giữ NGUYÊN thứ tự server cho tiền tố "[TIP n]" ở
chat (`getTopTipRank`, DM:370-373; n ≤ 10 có biểu tượng, CIV:125-127); popup xếp hạng tự sắp `amount` giảm dần, cắt 10 (RP:215-242) ⇒
server gửi sẵn giảm dần. 🔴 Client gửi 216 lúc mở socket VÀ **mỗi khung 101** (DM:291) ⇒ với nhịp tim 1 s là một 216 mỗi giây mỗi socket:
server trả từ bộ đệm ngắn, không đọc DB mỗi lần. `date` của 216 theo UTC (NWH:168-174) — server bỏ qua, dùng ngày nghiệp vụ VN.

### 3.8 407 NOTI (GSI:262-264)

`{code, message}`; chỉ `message == "Bet limit reached"` được xử ⇒ "Bạn chỉ được cược tối đa 32 số" (GSI:107).

## 4. Tên cửa, trạng thái, đếm ngược

- **Tên dây** = `BET_TYPES[betType]` (BI:24-43: `red black even odd low high dozen_1 dozen_2 dozen_3 column_1 column_2 column_3 straight
  split street corner six_line trio`) + `":" + betID` cho cửa trong (BV:162). `betID` là thuộc tính của từng ô trong cảnh. Đếm từ cảnh (156
  ô bấm được):

  | Loại | Số ô | `betID` |
  |---|---|---|
  | `straight` | 37 | `0` … `36` |
  | `split` | 60 | `0_1` `0_2` `0_3` `1_2` `1_4` `2_3` `2_5` `3_6` … `34_35` `35_36` (cặp kề trên bàn, số nhỏ trước) |
  | `trio` | 2 | `0_1_2` `0_2_3` |
  | `street` | 12 | `1_2_3` … `34_35_36` |
  | `corner` | 22 | `1_2_4_5` … `32_33_35_36` |
  | `six_line` | 11 | `1_2_3_4_5_6` … `31_32_33_34_35_36` |
  | ngoài | 12 | `red` `black` `even` `odd` `low` `high` `dozen_1..3` `column_1..3` (không `betID`) |

  Ô `0_1_2_3` (kiểu mặc định `straight`) có trong cảnh nhưng node `_active: false` ⇒ không bấm được. 157 node `selfBetItems` (BV:83-86) mang
  tên dây đầy đủ (`straight:17`, `trio:0_2_3`, …, cả `corner:0_1_2_3`): 103 / `tableBets` dùng ĐÚNG các tên này để client tìm chỗ đặt phỉnh
  (BV:373-374, :468-470). Node thắp sáng (`_tableBets`, 49 node): `0`…`36` và 12 tên cửa ngoài.
- Upstream viết trio là `trio:0_3_2` (bản bắt 17/11) — client gửi `trio:0_2_3`; server chỉ nhận chuỗi của client.
- **Trạng thái** (DM:70-79): `betting`, `locked`, `waiting`, `result` (= `SHOW_RESULTS`), `starting`; client không gửi gì theo trạng thái.
- **Màu** client tự tính khi thắp kết quả từ 101 (BV:144-148, :297-304): đỏ 1 3 5 7 9 12 14 16 18 19 21 23 25 27 30 32 34 36; mảng đen của
  client có `" 33"` (khoảng trắng — lỗi gốc, BV:145) ⇒ client không tự thắp "black" cho 33 từ đường 101; đường 104 dùng `win_options` của
  server nên đúng.

## 5. Luật như client hiện

Client không tính tiền (tiền thắng đến trong 104 `win`). Bảng trả duy nhất client cho thấy là ảnh hướng dẫn thật của Roulette,
`sprites/BigAtlas/Tut.png` (popup hướng dẫn; "HƯỚNG DẪN CHƠI ROULETTE"), mục "CÁC LOẠI ĐẶT CƯỢC VÀ TRẢ THƯỞNG":

| Loại cược | Trả thưởng |
|---|---|
| Cược đơn | 1:30 – 1000 |
| Cược đôi | 1:18 |
| Cược dãy | 1:12 |
| Cược góc | 1:9 |
| Cược hai hàng | 1:6 |
| Cược cột | 1:3 |
| Cược tá | 1:3 |
| Đỏ / Đen | 1:2 |
| Chẵn / Lẻ | 1:2 |
| Tài / Xỉu | 1:2 |

"1:N" = trả N lần tiền cược, gồm vốn (đỏ/đen ăn 1 được 1 ⇒ 1:2). Trio không có dòng riêng. Ảnh `s_sprites/message_huong_dan_choi_text_1.png`
trong bundle là hướng dẫn **Bầu Cua** sót lại từ bản nhân bản — không dùng. Ảnh còn hiện bàn có huy hiệu `X38`, `X40`, `X88`, `X9`, `X90`,
`X25` trên số (Lightning). Chữ trên bàn: `XỈU (1-18)`, `TÀI (19-36)`, `1-12`, `13-24`, `25-36`, `CỘT 1..3`.

## 6. REST

| Đường | Ai gọi | Đọc | Của lõi |
|---|---|---|---|
| GET `CONFIG_URL` (thân base64) | GC:70-77, một lần | khoá §1 | `/gw/live/c5/config/c5-roullet` + dòng `C5BundleCatalog` của làn |
| GET `SPORT_DOMAIN_URL + "?command=get-token"` | GC:103-109, mỗi lần nối lại | `status`, `data.token` | `/gw/live/sport/` (vé agent) |
| GET `ID_DOMAIN_URL + "id?command=refreshToken&refreshToken=…"` | HTTP:143-155 khi thân `status == 500` | `status`, `data.accessToken` | `IdentityEndpoints` |
| GET `REFRESH_MONEY_API_URL` | DM:193-202: mỗi 1 s khi có cờ (sau 100, 103, 104, tip — DM:230, 339, 321, NWH:151) | `status == 0`, `data.balance` ⇒ vẽ tên + số dư (`C5RoulletUserInfo.ts:73-77`) | `/api100/gameapi/public/user/refresh-money` |
| GET `RANKING_URL + "435"` | mỗi lần mở popup xếp hạng (RP:256-258; API:101-109) | `status == 0`, `data[]{displayName, total}` — hiện mọi dòng, top 3 ảnh (RP:177-186, `RankItemView`) | `/api100/gameapi/public/ranking?gameId=` (lõi `C5Ranking`, người đua ảo của làn) |
| POST `STREAM_TOKEN_API_URL` | §8 | `success == 1`, `data.token` | `/gw/live/c5/stream-token` (C3a.2) |

Mọi GET mang `Authorization` = access token trần (HTTP:78), timeout 5 s; stream-token mang refresh token (HTTP:135).

## 7. Chat

- **Socket:** `CHAT_WSURL + "?access_token=" + agentToken + "&room_id=" + CHAT_WSS_ROOM_NAME` (CFG:65-67; CNH:84); phòng mặc định
  `"roulette_77886"` (CFG:29), khung 100 `chatRoomId` ghi đè (DM:224). Cùng vé agent với socket game.
- **Lên:** `{"type":"FRONT_ROOM_DATA"}` lúc mở (CNH:91-95, 125-129); `{"type":"FRONT_MESSAGE","body":{"message","senderUserId":<tên ô user
  của 100>,"type":"MESSAGE"}}` (CNH:131-140; CC:234). Client KHÔNG tự hiện câu mình gửi ⇒ server kể lại cho cả người gửi.
- **Xuống** (CNH:142-158 ⇒ CC:139-151): `BACK_ROOM_DATA` (`body.messages[]{senderFullName, type, message}`, chỉ xử `MESSAGE`,
  `DEALER_TIPS`, CC:72-77), `BACK_MESSAGE`, `BACK_USER_EVENT`, `BACK_ERROR`; `body.type` ∈ `MESSAGE`, `DEALER_TIPS`, `INSUFFICIENT_BALANCE`
  (dòng đỏ "Số dư của bạn phải trên 20.000 để có thể chat", CC:196-201), `MESSAGE_LENGTH_EXCEEDED` (toast "Bạn không thể spam chat", CC:202).
  Loại khác (PONG) bỏ qua nhưng vẫn đặt lại đồng hồ.
- **Tip ở chat:** `DEALER_TIPS` `message` = `"<tiền>-<nhãn>"` — `[0]` chọn ảnh quà (12 giá trị như GP), `[1]` hiện "đã tip <nhãn>"
  (CC:119-133, 186-195; CIV:166-169). Tên dài cắt 14 ký tự + "…" (CIV:147-149).
- **Luật của trang:** chặn gửi khi số dư `< 2e4` (CC:232 — cần ≥ 20.000; lõi đòi ≥ 50.001 cho mọi C5, chủ chốt 17/11); từ (tách `" "`) > 8 ký
  tự ⇒ không gửi (CC:233) và **bỏ CẢ dòng** khi nhận (lịch sử CC:109-113, trực tiếp CC:183-185); ô nhập `_maxLength` **40** (cảnh, phần tử
  1458, `cc.EditBox`). Gửi khi ô nhập mất focus / Enter (CC:52-55).
- **Biểu tượng:** câu chứa `"emo::N"` (N 1..24) ⇒ cả câu thành một emoji (CIV:136; HLP:214-272).
- **Đồng hồ:** 60 s không khung ⇒ nối lại bằng vé hiện có (CNH:53-54, 69-71, 160-163); lõi gửi `PONG` mỗi 30 s. Không ping phía client
  (`sendPing` rỗng CNH:73-75).
- **Lỗi gốc (vá #53):** (1) lịch sử nối vào `chatArray` không xoá ⇒ mỗi lần nối lại (60 s im, tab, IDLE 9 phút) mọi dòng hiện lại
  (CC:72-137) — khuôn #51; (2) vòng 24 ô vẽ lộn thứ tự (CV:63-91), khung chứa BOTTOM_TO_TOP — khuôn `showLines` của #35. Không dính lỗi
  lịch sử rỗng #36/#37 (dòng mới vẽ thẳng, CC:205-224). `chatArray` giữ 100 dòng (CC:41).

## 8. Video

- Kích: `DONE_GET_AGENT_TOKEN` (mỗi lần get-token thành công, GC:107) ⇒ `getLiveStreamToken` (WV:106-111 → API:78-89): POST
  `STREAM_TOKEN_API_URL` thân `{"groupId":"76073bcb-65cb-492b-ac9c-4592c2ff95f5","streamId":"XpjSI-LixfJ","site":<hostname của VIDEO_URL>}`
  (CFG:23-25; API:46-76) ⇒ `success == 1` ⇒ `data.token`. Chưa đọc `data.url` (vá #38 chưa áp cho bundle này).
- URL iframe: `VIDEO_URL + "?stream-name=" + STREAM_NAME + "&jwtoken=" + token + "&muted=…&platform=…"` (CFG:61-63; WV:113-119, 179-181);
  web: `VIDEO_URL = <trang> + "internal/livestream_page/c5_roullet_withautoplay_1_s.html"` (CFG:39, GC:82-84). Không `allow="autoplay"`.
- Vòng đời: đặt URL khi iframe ở `(99999, 99999)`, sau 2 s dời về `(0,0)` (WV:120-129 — CÓ bước lộ khung, không dính lỗi #40); ẩn khi mở
  popup (WV:62-70, 144-152); `CLEAN_WEBVIEW` ở mọi `closeAllConnect` (ẩn tab, nối lại, IDLE 9 phút, rời game) xoá URL (WV:154-157, 189-196);
  `video_paused_signal` ⇒ xin vé mới, tải lại (WV:198-209, như 323); `video_played_signal` ⇒ ẩn chấm chờ.
- Gửi xuống trang player: `postMessage("messagetogame://setCountDown('NN')")` mỗi `UPDATE_GAME_STATE`, `setDealerName`, `setSessionId('#…')`,
  `dark`/`light` (WV:26-37, 102-104, 159-173).
- Lõi lo vé (broker theo bản ghi `C5GameOptions` 435: `XpjSI-LixfJ`, nhóm `76073bcb-…`, trang `c5_roullet_withautoplay_1_s.html` — đã kiểm
  sống 17/11). Client cần vá khuôn #38 (`data.url`, `allow` qua `GameConfigManager.allowLiveVideo`) + #39 (tiếng) cho bundle này.

## 9. `result_raw` của 435

- Hợp đồng của lõi (`live-core-11`, chủ chọn RL1 = B 2026-11-18): `"<số>|<hệ số>"`, hệ số là `straight:N=M` khoá nguyên văn upstream, xếp theo
  ordinal, nối `,`; không số may mắn ⇒ `"19|"`. Ví dụ từ bản bắt: `"2|straight:15=40,straight:26=50,straight:36=50,straight:5=200"`. Chi tiết
  và luật đọc: `THIET-KE-ROULETTE-C5.md` §3.3.
- Phần số là `result` của upstream nguyên văn (cả 104 lẫn lịch sử 100 cho cùng chuỗi). Không có hệ số ⇒ lõi không ghi kết quả.
- Ván thật trên prod: chưa có; xin lead một câu `SELECT` chỉ-đọc `game.live_round` (game 435) khi feed đã ghi.

## 10. Khung upstream và điều chưa xác minh

Bản bắt sống 17/11 (phiên game-live, chỉ đọc, đã che): `H:\game-live\capture\c5-roulette-77886.summary.txt` + `…-2026-11-17T0643.jsonl`
(5 phút, ván 285214–285218), `c5-new-tables-328-435.md`.

- Nhịp: `betting` (timer 30) → `locked` (timer 1, ~1 s) → `waiting` (~52–60 s) → `result` (~0,2 s) → `starting` (~9 s) → ván sau.
- `multipliers` xuất hiện từ `locked` của chính ván đó tới `starting`; `betting` không có; mỗi ván 1–5 số (40, 50, 88, 200, 500, 888,
  1000 đã thấy trong lịch sử); chỉ khoá `straight:N`.
- 104: `{gameId, roundId, tableId, result, win_options, win}` — không có `multipliers`; `win_options` chỉ `straight:N` + 5 cửa ngoài thắng
  (vd. `["straight:19","red","odd","high","dozen_2","column_1"]`).
- 100: `history` 100 dòng `{roundId, roundNumber, result, multipliers}`.
- Bi về 0 (ván 285216): `win_options = ["straight:0"]` — không cửa ngoài nào thắng (khớp RL4).
- Chưa xác minh (không cược tiền thật ở upstream): `win` của số may mắn trả `hệ số ×` hay `(hệ số + 1) ×` — chủ chốt `hệ số ×` gồm vốn (RL1b).
