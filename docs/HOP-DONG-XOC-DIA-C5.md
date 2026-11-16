# Hợp đồng dây — XÓC ĐĨA C5: Xóc Đĩa Techplay (gid 321) và Xóc Đĩa Jackpot (gid 329)

Ngày: 2026-11-16 · Trạng thái: 🟢 HIỆN HÀNH — mọi khung, lệnh, khoá mà hai bundle `c5-xocdialivestream` (321) và `c5-xocdiajackpot` (329)
gửi/đọc, đọc từ mã client (G0 làn `game/live-c5xocdia`); thiết kế server và plan: `THIET-KE-XOC-DIA-C5.md`. Hai bản C5 của họ Xóc Đĩa
(CLAUDE.md §2, ngoại lệ bản Live). Cùng họ client A với Bầu Cua Live (323): khuôn chung ở `HOP-DONG-BAU-CUA-LIVE.md`, tệp này ghi chỗ
**khác** và mọi tên ô của hai bundle.

## Mục lục
0. Nguồn và chữ viết tắt · 1. Khởi động trang · 2. Socket game: lệnh lên · 3. Socket game: khung xuống · 4. Cửa, trạng thái, đếm ngược ·
5. Luật như client hiện · 6. Hũ của 329 · 7. REST · 8. Chat · 9. Video · 10. `result_raw` · 11. Khác nhau giữa 321 và 329 ·
12. Chưa xác minh (chờ khung thật)

## 0. Nguồn và chữ viết tắt

Repo client `origin/main` `1e2b2e25` (đã có vá #35–#39). Đường dẫn tính từ `Client/assets/`:
- **X/** = `c5-xocdialivestream/_restored_scripts/` (321), **J/** = `c5-xocdiajackpot/_restored_scripts/` (329).

| Viết tắt | 321 | 329 |
|---|---|---|
| NWH | `X/r006/C5XDLNetWorkHandler.ts` | `J/r007/C5XDLJPNetWorkHandler.ts` |
| DM | `X/r000/C5XDLDataManager.ts` | `J/r000/C5XDLJPDataManager.ts` |
| GC | `X/r000/C5XDLGameController.ts` | `J/r000/C5XDLJPGameController.ts` |
| CFG | `X/r007/C5XDLConfig.ts` | `J/r008/C5XDLJPConfig.ts` |
| HLP | `X/r007/C5XDLHelper.ts` | `J/r008/C5XDLJPHelper.ts` |
| TM | `X/r005/C5XDLTableManager.ts` | `J/r006/C5XDLJPTableManager.ts` |
| GSI | `X/r005/C5XDLGameStateInfo.ts` | `J/r006/C5XDLJPGameStateInfo.ts` |
| RHP | `X/r003/C5XDLRoundHistoryPanel.ts` | `J/r004/C5XDLJPRoundHistoryPanel.ts` |
| HBP | `X/r002/C5XDLHistoryBetPopup.ts` | `J/r003/C5XDLJPHistoryBetPopup.ts` |
| API · HTTP | `X/r006/C5XDLCallAPI.ts` · `X/r006/C5XDLHttpNetworkHandler.ts` | `J/r007/C5XDLJPCallAPI.ts` · `J/r007/C5XDLJPHttpNetworkHandler.ts` |
| CHAT | `X/r006/C5XDLChatNetworkHandler.ts` · `X/r001/C5XDLChatController.ts` · `X/r001/C5XDLChatView.ts` | `J/r007/…ChatNetworkHandler.ts` · `J/r001/C5XDLJPChatController.ts` · `J/r001/C5XDLJPChatView.ts` |
| WV | `X/r005/C5XDLWebview.ts` | `J/r006/C5XDLJPWebview.ts` |
| JVC | — | `J/r001/C5XDLJP_JackpotViewController.ts` |
| SCN | `c5-xocdialivestream/scenes/C5XocDiaLiveScene.scene` | `c5-xocdiajackpot/scenes/C5XDLJPScene.scene` |

Khung JSON phẳng, văn bản; client chỉ dùng JSON (không MessagePack). `parseStringToResult` là hàm đồng nhất (HLP:23-25): tên cửa trên dây
so **đúng từng ký tự, chữ thường**.

## 1. Khởi động trang

**321** (GC:55-108):
1. `getRemoteConfig` (GC:65-75) → `C5XDLCallApi.getRemoteConfig(cb, true)` (API:24-27) → GET `CONFIG_URL`, thân **base64** (`atob`,
   HTTP:30-47); `JSON.parse(...).status == 500` ⇒ coi như hỏng (callback `null`, trang đứng — không lỗi).
2. `parseConfig` (GC:77-85), **có giá trị dự phòng** (endpoints.json): `c5_xocdialive_ws_url` → WSURL · `api_domain` → ID_DOMAIN_URL ·
   `sport_domain` → SPORT_DOMAIN_URL · `c5_xocdialive_chat_ws_url` → CHAT_WSURL · `c5_xocdialive_stream_token_api_url` →
   STREAM_TOKEN_API_URL · `c5_xocdialive_video_app_url` · `c5_xocdialive_video_web_url` (hai khoá video: KHÔNG điền — lõi giữ, HUONG-DAN §2.10).
3. `getLoginInfo` (GC:87-95) gọi `ID_DOMAIN_URL + "id?command=loginAccessToken"` (CFG:56-58) — ta không có lệnh này ⇒ **vá client** (Q10 = B
   của lõi; khuôn #35 của 323).
4. `getAgentLoginAccessToken` (GC:102-108, API:37-44): GET `SPORT_DOMAIN_URL + "?command=get-token"` (CFG:60-62), `status == 0` ⇒
   `agentToken = data.token`, rồi mở socket game + chat, phát `DONE_GET_AGENT_TOKEN` (mở video).

**329** (GC:63-94) — khác 321:
- `getConfig` (GC:63-76): chỉ đi đường get-bid `c5_config` khi CÓ `c5_xocdiajackpot_ws_url` VÀ `S_GAME_CONFIG.api_domain`; `swebv363` của ta
  không có `api_domain` ⇒ **luôn đọc CONFIG_URL** (THIET-KE-LIVE §6.2 bước 5).
- `parseConfig` (GC:78-84) **KHÔNG có giá trị dự phòng**: `ID_DOMAIN_URL = e.api_domain || brand.api_domain`, `SPORT_DOMAIN_URL =
  e.sport_domain || …`, `WSURL = e.c5_xocdiajackpot_ws_url`, `CHAT_WSURL = e.c5_chat_ws_url || e.c5_xocdiajackpot_chat_ws_url`,
  `STREAM_TOKEN_API_URL = e.c5_stream_token_api_url || e.c5_xocdiajackpot_stream_token_api_url`; web: `VIDEO_URL = location + (e.c5_xocdiajackpot_video_web_url
  || VIDEO_WEB_URL)`. ⇒ CONFIG của 329 **phải** mang `api_domain`, `sport_domain`, `c5_xocdiajackpot_ws_url`, `c5_chat_ws_url`,
  `c5_stream_token_api_url`; thiếu một ô là `undefined` (trang đứng).
- Bước 3, 4 như 321 (GC:86-94; khoá localStorage `c5_xocdiajackpot_*`).

**Cả hai:** ẩn tab ⇒ `onHideGame` đóng hai socket + `CLEAN_WEBVIEW` (xoá video) (GC:120-129); hiện lại ⇒ màn tải + nối lại sau 1 s
(GC:131-135, NWH `reduceCountdownReconnect`); nối lại = xin vé agent mới (GC:97-100). Đây là hành vi #41 vá cho 323 (VA-CLIENT #41).

## 2. Socket game — lệnh lên

URL: `WSURL + "?gameId=" + GAME_ID + "&token=" + agentToken + "&tableId=" + TABLE_ID` (CFG:74-76; 329 CFG:77-79) — thứ tự tham số khác
323; lõi đọc theo tên. Không khung đăng nhập, không ping (`sendPing` rỗng). Mở xong client gửi **211** (NWH 321:110, 329:118) — KHÔNG gửi
216 lúc mở (khác 323).

| | 321 | 329 |
|---|---|---|
| `TABLE_ID` · `GAME_ID` | `"77786"` · `"xd_77786"` (CFG:18-20) | `"77785"` · `"xd_77785"` (CFG:24-26) |
| `CHAT_WSS_ROOM_NAME` | `"xocdia_77786"` (CFG:28) | `"xocdia_77785"` (CFG:34) |
| `GAME_ID_ON_SERVER` | `"321"` (CFG:42) | `"329"` (CFG:48) |
| `STREAM_NAME` · nhóm | `XpjSI-YY2G2` · `8a84663e-…` (CFG:22-24) | `XpjSI-MsrYO` · `4d0d259f-…` (CFG:28-30) |

| code | Tên | Thân | Nguồn |
|---|---|---|---|
| 200 | BET | `{code, gameId, tableId, bets:[{type:"<cửa>", amount:<số>}]}` (329: `tableId, bets, gameId`) | NWH 321:124-131, 329:132-139; dòng: một cửa (TM:157-176), đặt lại = mọi cửa ván trước (TM:178-183), x2 = mọi cửa ván trước ×2 (TM:185-194) |
| 201 | TIP | `{amount, code, gameId, roomId: CHAT_WSS_ROOM_NAME, tableId}`; rồi tự đọc lại số dư | NWH 321:150-159, 329:158-167; 329 có thêm nút Tip (`J/r006/C5XDLJPTipController.ts:47`) |
| 211 | BET_HISTORY | `{code, gameId, tableId}` — lúc mở socket và khi mở popup lịch sử | NWH 321:161-167, 329:169-175 |
| 216 | TOP_TIP | `{code, gameId, tableId, type:"day", date:"yyyy-MM-dd" (UTC)}` — khi mở bảng xếp hạng tip | NWH 321:133-148, 329:141-156; `X/r002/C5XDLRankPopup.ts:170` |
| 219 | JACKPOT_HISTORY (chỉ 329) | `{code, tableId, gameId, pageSize:5, page}` | NWH 329:177-185 |
| 220 | JACKPOT_HISTORY_DETAILS (chỉ 329) | `{code, gameId, includesPlayerBets:true, onlyJackpotWinners:true, playerBetsPage, playerBetsPageSize:20, roundId, tableId}` | NWH 329:187-197 |

Chặn ở client trước khi gửi 200 (TM:157-176): pha phải `betting` (khác ⇒ "Hết thời gian đặt cược"); tổng của mình trên cửa + chip ≤
`MAX_BET_MONEY_PER_TYPE = 5e8` (CFG 321:46, 329:50) ⇒ "Cược tối đa 500M/cửa"; số dư ≥ chip. Không chặn cửa đối nhau (cược Chẵn và Lẻ cùng
ván được). Đặt lại / x2 chỉ khi chưa cược ván này và có cược ván trước; tắt khi số dư < 10.000 (TM:196-…).

## 3. Socket game — khung xuống

Client **chỉ xử** 100, 101, 102, 103, 104, 106, 114 (+ 117, 118 ở 329) (NWH 321:169-194, 329:217-248). **1 ERROR và 110 USER_TIP bị bỏ
qua** (có trong enum, không có nhánh). Mọi khung đặt lại đồng hồ im lặng: **321: 10 s không khung nào ⇒ nối lại** (NWH:72, :196-199);
**329: 5 s** (NWH:76, :250-…). (R) = thiếu là client ném lỗi hoặc vẽ sai.

### 3.1 100 INITIAL (DM 321:169-231; 329:169-230)

| Ô | Kiểu | Dùng | |
|---|---|---|---|
| `user` | chuỗi | tên trên nhãn; so với tên người tip ở chat (`C5XDLChatController.ts:194`) | (R) |
| `balance` | số | số dư ban đầu | (R) |
| `roundNumber` | số | "#" phiên | (R) |
| `tableId` | chuỗi | **ghi đè `TABLE_ID`** (DM:176) | (R) `"77786"` / `"77785"` |
| `chatRoomId` | chuỗi | **ghi đè `CHAT_WSS_ROOM_NAME`** (DM:177) | (R) `"xocdia_77786"` / `"xocdia_77785"` |
| `history` | mảng `{roundNumber, result:"N", roundId?}` | cầu, Soi cầu; client **KHÔNG đảo** và cắt **60 phần tử đầu** (321, DM:242) / **40** (329, DM:241) ⇒ server gửi **mới nhất trước**; `isOdd = parseInt(result) % 2 != 0` (DM:239) | (R) mảng; rỗng thì không ném (RHP:141-146 xử `!e`) |
| `players` | số | số người (`toString()`, GSI:182-184) | (R) |
| `userBets` | `{<cửa>: số}` | cược của mình ở ván hiện tại (vào lại giữa ván), khoá là tên cửa trần (DM:182-229) | tuỳ chọn |

Sau 100 client gọi refresh-money (DM:230, :471-473).

### 3.2 101 ROUND_UPDATE (DM 321:261-333, 329:260-350; TM:107-…; GSI 321:186-199, 329:154-…)

| Ô | Kiểu | Dùng |
|---|---|---|
| `roundNumber` | số | "#" phiên; đổi phiên khi `state = betting` ⇒ client xoá cược trên bàn (TM:111) |
| `dealerName` | chuỗi | `setDealerName('…')` vào trang video (WV) |
| `players` | số | (R) — `toString()` |
| `state` | chuỗi | §4; vắng ⇒ giữ pha cũ (DM:269) |
| `timer` | số nguyên giây | chỉ hiện ở `betting` (`≥ 10` ⇒ "17", dưới ⇒ "0"+n), pha khác "00" (GSI 321:187); 329 còn đẩy nó vào overlay video (`J/r006/C5XDLJPWebview.ts:184-189`, tự đếm lùi mỗi giây: `:107-113`) |
| `tableBets` | `{<cửa>: số}` | tổng cược cả bàn mỗi cửa (DM:269-315) |
| `multipliers` | `{<cửa>: số}` | huy hiệu "x<số>" (X3 X5 X8 X20 X30 X100, SCN `resultType` "3"…"100") ở `waiting`/`result`/`starting`/`hold` (TM:113); `waiting` + có hệ số ⇒ hoạt cảnh "Siêu thắng lớn" (GSI 321:197). **Mảng rỗng ⇒ cả khung bị bỏ** (`0 === m.length` ⇒ `return`, DM:318): không bao giờ gửi `[]` |
| `result` | chuỗi `"N"` (hoặc số) — số mặt đỏ | `parseResultFromRaw` (HLP:65-85) ⇒ [Chẵn/Lẻ, `N_red`]; sáng cửa thắng ở `result`/`starting`/`hold` (TM:114) + thêm một ô cầu (DM:327-331, RHP:141-183; bỏ qua nếu trùng phiên ô đầu) |
| 329: `isJackpot` | bool | §6 — client CHỈ đọc ô này ở 101 (DM 329:333), không ở 104 |
| 329: `jackpot` | mảng 4 phần tử | §6 — `[ký hiệu 1, ký hiệu 2, ký hiệu 3, cửa thưởng]` (DM 329:333-341) |
| 329: `jackpotAmounts` | `{grandJP, minorJP}` | §6 — số hai hũ trên nhãn (DM 329:342-348, JVC:84, :88-91) |

**Khung thật** (phiên game-live bắt chỉ-đọc 2026-11-16 16:11–16:18 UTC, `H:\game-live\capture\c5-321-77786-2026-11-16T1611.jsonl`,
`c5-329-77785-…jsonl`; 7 ván 321, 7 ván 329):

| Pha (cả hai) | Dài | Ô đáng kể |
|---|---|---|
| `betting` | 28–31 s, `timer` 31 → 0, ~1 khung/s | `tableBets` chỉ cửa có cược; 329 có `jackpotAmounts`, **không** `jackpot` |
| `locked` | ~1–2,6 s, `timer` 0 | 329: `jackpot` xuất hiện |
| `waiting` | ~6–15 s, `timer` 0 | 321: `multipliers` xuất hiện (vd `{"4_red":20}`, `{"0_red":20,"3_red":5}`, `{"2_red":3}`; có ván không có) |
| `result` | tức thời | `result: "N"` (**chuỗi**); 321 `multipliers`, 329 `jackpot` giữ nguyên |
| `starting` | ~4–5 s, `timer` 0 | như `result`; rồi `betting` của ván kế |

Không thấy `none`, `hold`. Ô upstream gửi mà client không đọc (grep): `gameId` `"lctp_xocdia_77786"`/`"lctp_xocdia_77785"`, `roundId`, `dealerId`,
`lastRoundId`, `qbPlayerCount`. Mỗi ván upstream còn gửi **109** "Top winners" — client không xử.

### 3.3 102 BALANCE (DM:401-404)

`{code, balance}` → phát `UPDATE_BALANCE` (không thành phần nào nghe — như 323). Nhãn số dư chỉ đổi qua refresh-money hoặc khung 310 của
socket sảnh (`"update-money"`, DM 321:156-167; 329:153-167).

### 3.4 103 BET_ACCEPTED (DM 321:406-453)

`{code, bets:{<cửa>: số}}` (R) = **tổng của mình trên từng cửa** của ván (client xoá rồi vẽ lại, TM `onUpdateUserBetSignal`); phát
`BET_SINGLE_HISTORY_MESSAGE` (dòng "RUNNING" ở popup lịch sử) rồi refresh-money.

### 3.5 104 PLAYER_WIN_RESULT (DM 321:335-399; 329:352-418; `X/r005/C5XDLMoneyWinNoti.ts:77`, `J/r006/C5XDLJPMoneyWinNoti.ts:66`)

`{code, result:"N", multipliers?, win:{<cửa>: số}}` (329 thêm `win.grandJP` / `win.minorJP`, §6). Client cộng mọi giá trị `win`
(329: + `grandJP` + `minorJP`); tổng > 0 ⇒ "+<tổng>" + tiếng thắng; rồi refresh-money; popup lịch sử: `win` có ⇒ dòng "WIN", tiền dòng
= Σ`win` − Σcược (HBP 321:146-158) ⇒ **`win` = tiền về gồm vốn**. `multipliers: []` ⇒ cả khung bị bỏ (DM:343). Như 323: gửi cho mọi người
ở bàn một lần mỗi ván, `win:{}` khi không thắng.
**Khung thật:** `{"code":104,"gameId":"lctp_xocdia_77786","roundId":"77786-<ms>","tableId":"77786","result":"2","win":{},"win_options":["even","2_red"]}`,
~0,4 s sau `result`; 329 thêm `"isJackpot": false`. `win_options` (cửa thắng) và `isJackpot` ở 104: client không đọc.

### 3.6 106 BET_HISTORY (HBP 321:115-130; `X/r002/C5XDLHistoryBetItemView_2.ts:130`)

`{code, bets:[…]}` (R: mảng), mỗi phần tử một cửa của một ván, các phần tử **liền nhau** cùng `roundNumber` gộp một dòng:
`roundNumber`, `createdAt`, `status` (`"WIN"`/`"LOSE"`/khác ⇒ "Chờ Kết Quả"), `roundResult` (chuỗi `"N"`; ván chưa kết gửi `""` —
`parseInt("")` không ném), `betOption` (tên cửa), `betAmount`, `winAmount` (**tiền về gồm vốn**, 0 khi thua). Cửa trong dòng sắp theo
`getNumberFromType` (HLP:46-63).

### 3.7 114 TIP_RANKING (`X/r002/C5XDLRankPopup.ts:170-179`)

`{code, data:[{displayName, amount}]}` (R: mảng), tối đa 10.

### 3.8 117 / 118 — lịch sử hũ (chỉ 329; `J/r003/C5XDLJPJackpotHistoryPopup.ts:181-206`, `J/r003/C5XDLJPJackpotHistoryDetails.ts:133-157`)

- 117: `{code, history:{count, docs:[{id, number, updatedAt, jackpot:{jackpotKey:"grandJP"|"minorJP", betType:"<cửa thưởng>"},
  jackpotProgressiveAmounts:{grandJP, minorJP}, jackpotWinnerCount}]}}` — 5 dòng một trang; nút sau bật khi `trang < count / 5`.
- 118: `{code, detail:{id, number, updatedAt, players:{count, docs:[{displayName, betAmount, winJpAmount}]}}}` — 20 dòng một trang.

## 4. Cửa, trạng thái, đếm ngược

- **Cửa** (DM 321:48-57; tên Việt HLP:27-44; thứ tự HLP:46-63; SCN `_tableName`, vd `C5XocDiaLiveScene.scene:13939-14585`):

  | Dây | Chữ trên bàn | Thắng khi (số mặt đỏ R) | Cửa của họ (`Games.XocDia.Gate`, số trắng = 4 − R) |
  |---|---|---|---|
  | `even` | Chẵn | R ∈ {0, 2, 4} | `Even` |
  | `odd` | Lẻ | R ∈ {1, 3} | `Odd` |
  | `0_red` | 4 Trắng | R = 0 | `FourWhite` |
  | `1_red` | 3 Trắng | R = 1 | `ThreeWhite` |
  | `2_red` | Sấp Đôi | R = 2 | `DoublePair` |
  | `3_red` | 3 Đỏ | R = 3 | `ThreeRed` |
  | `4_red` | 4 Đỏ | R = 4 | `FourRed` |

- **Trạng thái** (DM 321:58-67): `none`, `starting`, `hold`, `betting` ("Xin mời đặt cược"), `locked` ("Ngưng cược"), `waiting`, **`result`**
  (KHÔNG phải `showResults` như 323). Chỉ `betting` cho bấm cược (TM:158). `result`/`starting`/`hold` sáng cửa thắng (TM:114);
  `starting → betting` xoá bàn (TM:109). `waiting` không có chữ, chỉ hoạt cảnh hệ số khi có (GSI 321:197).
- **Đếm ngược**: số `timer` của 101 vẽ nguyên (GSI); client không tự đếm ⇒ server gửi 101 mỗi giây (nhịp tim của lõi).

## 5. Luật như client hiện

- **Tỷ lệ trên ô cược** (nhãn `rate` trong cảnh; mã không đổi chúng — `C5XDLTableBet.ts` chỉ bật/tắt `rateNode`):

  | Cửa | 321 (SCN `…/TableBet/{top,bottom}/<cửa>/rate`) | 329 (+ ảnh hướng dẫn `c5-xocdiajackpot/sprites2/Popup/Huong Dan/text.png`) |
  |---|---|---|
  | Chẵn · Lẻ | 1:1.96 | 1:1.95 |
  | Sấp Đôi (2 đỏ 2 trắng) | 1:2.55 | 1:2.6 |
  | 3 Đỏ · 3 Trắng | 1:3.7 | 1:3.9 |
  | 4 Đỏ · 4 Trắng | 1:14.5 | 1:15.5 |

  Đọc "1:x" = **x lần tiền cược, gồm vốn**: đọc thành lãi thì Chẵn/Lẻ trả 2,96 trên xác suất 1/2 (RTP 148 %) — không nhà cái nào trả.
  Gồm vốn: RTP 321 = 98 % · 95,6 % · 92,5 % · 90,6 %; 329 = 97,5 % · 97,5 % · 97,5 % · 96,9 %. Popup lịch sử cũng đọc `winAmount` gồm vốn
  (§3.6). **Có bằng chứng upstream (329):** khung 118 của lần nổ #859441 (kết quả "3"): người cược 500.000 vào `3_red` có `winAmount −
  winJpAmount` = 1.950.000 = 500.000 × 3,9; người cược 400.000 ⇒ 1.560.000 = × 3,9. Câu hỏi XC1 ở THIET-KE.
- **Siêu thắng lớn** (chỉ ảnh `c5-xocdialivestream/sprites/hd.png`, chữ trắng trên nền trắng; huy hiệu X3 X5 X8 X20 X30 X100): một số cửa
  mỗi ván được hệ số của upstream, đi trong `multipliers` (§3.2). Hũ 329 thay chỗ đó (§6). Câu hỏi XC2.
- **Chip**: server-list `_listChips` = 10K, 20K, 50K, 100K, 200K, 500K, 1M, 2M, 5M, 10M, 20M, 50M (DM 321:112, 329:115), chỉ giá trị có chip
  trong cảnh mới hiện (`C5XDLChipController.ts:92`) ⇒ người chơi thấy 10K, 50K, 100K, 500K, 1M, 5M, 10M, 20M, 50M (329 thêm 2M). Mọi lệnh
  client dựng được là bội 10.000.
- **Trần**: 500.000.000 mỗi cửa (client tự chặn). Không trần ván, không cửa loại trừ. Không tỷ lệ phế nào trên giao diện.

## 6. Hũ của 329 (mã + ảnh hướng dẫn + khung thật 2026-11-16; chưa bắt được ván nổ trực tiếp)

- **Ảnh hướng dẫn** (`sprites2/Popup/Huong Dan/text.png`): hai hũ **Jackpot (GRAND)** và **Minor**, "tích luỹ dựa trên tổng tiền đặt cược
  của người chơi sau mỗi vòng chơi"; "vòng quay Slot chạy khi bắt đầu đặt cược và trả kết quả lúc dealer mở đĩa"; "**kết quả của vòng quay
  MiniSlot giống với kết quả trên dĩa thì nổ hũ**"; "Thưởng hũ = CƯỢC của bạn vào **cửa thưởng** / TỔNG CƯỢC đặt vào cửa thưởng × giá trị
  hũ khi nổ" (cả hai hũ).
- **Máy slot** (JVC:78-86): ba cuộn ký hiệu + một cuộn "cửa thưởng" (`C5XDLJP_JackpotBetBonusController.ts:41-45`, `getNumberFromType` của
  một tên cửa). 101 mang `jackpot = [s1, s2, s3, cửa]`; `stringToJackpotIndex` (HLP 329:168): `"grandJP"` ⇒ 0, `"minorJP"` ⇒ 1, còn lại
  `Number(...)` (chỉ số hình). Vào `betting` mà **không** có `jackpot` ⇒ cuộn quay; vào `waiting` hoặc `result` ⇒ dừng ở `jackpot`; ba ký hiệu
  trùng ⇒ hiệu ứng khớp; ở `result` có `isJackpot` ⇒ hoạt cảnh GRAND (s1 = 0) hoặc MINOR (s1 = 1).
- 🔴 **Bẫy:** vào `waiting`/`result` mà 101 thiếu `jackpot` ⇒ `t.jackpots.sym1` ném TypeError (JVC:85) trong bộ phát sự kiện ⇒ thành phần
  nghe sau nó không nhận khung. Khung `betting` có `jackpot` ⇒ cuộn KHÔNG quay ván đó. Server của ta phải tuân đúng hai điều này dù chọn
  phương án hũ nào.
- `jackpotAmounts {grandJP, minorJP}` có mặt khung nào thì nhãn hai hũ đổi khung đó (JVC:84).
- 104: `win.grandJP` / `win.minorJP` = phần hũ của người nhận; DM 329:413-414 gán nhầm `minorJP` vào `grandJP` (vô hại khi mỗi ván chỉ nổ một
  hũ: tổng "+" vẫn đúng).

**Khung thật (2026-11-16):**
- `jackpotAmounts {grandJP, minorJP}` ở **mọi** 101 (cả `betting`). `jackpot` = mảng 4 **chuỗi**, vắng ở `betting`, có từ `locked` tới
  `starting`, không đổi trong ván: vd `["6","minorJP","minorJP","2_red"]`, `["grandJP","minorJP","9","0_red"]` — ba cuộn là `"grandJP"`,
  `"minorJP"` hoặc một chữ số, cuộn 4 là một tên cửa. 100 `history[]` mang `minislot` (cùng 4 ô) — client không đọc. 7 ván bắt, không ván nào nổ:
  104 `isJackpot: false`; 101 không có `isJackpot` (ván nổ chưa bắt được trực tiếp — chưa biết 101 của ván nổ có mang nó không).
- **117** thật (`count` 838 lần nổ từ trước tới nay): mỗi `docs[]` có `id, number, result, startTime, endTime` (ms), `bettingStartTime`,
  `bettingStopTime`, `status: "CONCLUDED"`, `dealerName`, `jackpot {betType, values[4], jackpotKey}`, `jackpotAmounts`,
  `jackpotProgressiveAmounts`, `jackpotResultAmounts`, `jackpotWinnerCount`, `seqNo`, `createdAt`, `updatedAt`. **118** = cùng ô + `players
  {count, docs:[{displayName, betAmount, winAmount, winJpAmount}]}` — `winAmount`, `winJpAmount` là số **thực** (vd 42.003.040,99462365).
- **Luật nổ thấy được trên 5 lần nổ gần nhất** (#857934…#859441): ba cuộn cùng `"grandJP"` (hoặc cùng `"minorJP"`) VÀ cửa thưởng ăn kết quả đĩa
  (`3_red` + "3", `odd` + "1", `2_red` + "2"); hũ trả = `jackpotProgressiveAmounts[jackpotKey]` (GRAND 357–625 tr, MINOR 54–130 tr), tầng đó về 0
  ở `jackpotResultAmounts`; chia theo tỷ lệ cược cửa thưởng (#859441: 500.000 ⇒ 42.003.041 của 625.005.250, tức tổng cửa thưởng 7.440.000). Nhịp:
  5 lần nổ trên ~1.500 ván (~1 lần / 300 ván, vài giờ một lần).

## 7. REST (API, HTTP — như 323)

| Lời gọi | URL | Xác thực | Đọc |
|---|---|---|---|
| CONFIG | `CONFIG_URL` (base64 JSON, không token) | — | §1 |
| get-token | `SPORT_DOMAIN_URL + "?command=get-token"` | `Authorization: <access token trần>` (HTTP:75) | `status`, `data.token` |
| refresh-money | `REFRESH_MONEY_API_URL` (API:92-100) | như trên | `status`, `data.balance` |
| ranking | `RANKING_URL + "321"` / `"329"` (CFG 321:82-84) | như trên | `status`, `data[{displayName,total}]` (`C5XDLRankPopup.ts:143-149`) |
| refreshToken | `ID_DOMAIN_URL + "id?command=refreshToken&refreshToken=" + rt` (CFG:52-54) | access token cũ | khi thân `status = 500`, tối đa 5 lần (HTTP:58) |
| stream-token | POST `STREAM_TOKEN_API_URL` `{groupId, streamId, site}` (API:78-90) | `Authorization: <refresh token>` (HTTP:103) | `success == 1`, `data.token`, `data.url` (#38) — lõi |

Khoá endpoints.json: 321 `c5-xocdialivestream.{CONFIG_URL, ID_DOMAIN_URL, WSURL, CHAT_WSURL, SPORT_DOMAIN_URL, STREAM_TOKEN_API_URL,
REFRESH_MONEY_API_URL, VIDEO_APP_URL, RANKING_URL, PREVIEW_URL}` (CFG:12-44; `PREVIEW_URL` không ai đọc — grep); 329
`c5-xocdiajackpot.{CONFIG_URL, ID_DOMAIN_URL, WSURL, CHAT_WSURL, SPORT_DOMAIN_URL, STREAM_TOKEN_API_URL, REFRESH_MONEY_API_URL, VIDEO_URL,
RANKING_URL}` (CFG:18-46).

## 8. Chat (lõi, `/ws/c5-chat`)

- URL `CHAT_WSURL + "?access_token=" + agentToken + "&room_id=" + CHAT_WSS_ROOM_NAME` (CFG 321:70-72). Lên: `FRONT_ROOM_DATA`, `FRONT_MESSAGE`
  (CHAT:123, :133); xuống: `BACK_ROOM_DATA`, `BACK_MESSAGE`, `BACK_USER_EVENT`, `BACK_ERROR` (CHAT:142-…). **60 s im lặng ⇒ nối lại kèm màn
  chờ** (CHAT:50) — lõi gửi `PONG` mỗi 30 s.
- Như 323 (`C5XDLChatController.ts`): `MESSAGE` có từ > 8 ký tự bị bỏ (`:111-112`, `:184`), kể cả dòng bot; `DEALER_TIPS` `"<tiền>-<chữ>"`
  ⇒ "[tên] đã tip <chữ>" (`:186-195`); `INSUFFICIENT_BALANCE`, `MESSAGE_LENGTH_EXCEEDED`. Gửi: số dư < 20.000 ⇒ dòng nhắc; từ > 8 ký tự ⇒ "không
  thể spam" (`:228-235`). Client không tự hiện tin của mình.
- **Khác 323:** tiền tố "[TIP n]" đọc từ `body.statisticBadge.DAILY_TIP` của từng dòng (`:78-107`, `:152-181`), không từ 114 ⇒ lõi chưa gửi
  ô này thì không có tiền tố (vô hại).
- **Không có lỗi "lịch sử rỗng"** của #36/#37: dòng mới vẽ thẳng (`addChatMessage` → `updateChat`, `:204-212`).
- **Lỗi gốc vẽ lặp dòng** (`C5XDLChatView.ts:55-90`, `C5XDLJPChatView.ts` cùng khuôn): như 323 trước #35. Khung chứa của cả hai cảnh xếp
  **BOTTOM_TO_TOP** (Layout `_verticalDirection` 0: 321 SCN comp 818 trên node 51, 329 SCN comp 1162 trên node 83) — giống 323 ⇒ chép
  nguyên `showLines` của #35 (`f9200b69` + `5460f32b`), ô đầu = dòng mới nhất.
- Ô nhập: 321 dài nhất **60** (SCN:12847), 329 **128** (SCN:18714).

## 9. Video (lõi, C3a.2 + #38/#39)

- `DONE_GET_AGENT_TOKEN` → stream-token → `getVideoURL(STREAM_NAME, vé, data.url)` (CFG 321:65-68, 329:69-71) + `&muted=…&platform=…`
  (WV 321:99-118, 329:123-141). Cả hai bundle **có** bước lộ khung sau 2 s (WV 321:110-116, 329:134-138) ⇒ không dính lỗi #40.
- 🔴 Trang player gốc của 321 (`c5_xocdialive_withautoplay_03w.html`, CFG:38) đã 404 ở upstream; lõi trả `data.url` = trang JP
  `c5_xdlivejp_withautoplay_0_s.html` với stream của 321 (`C5GameOptions.cs:52-56`) — làn không làm gì, chỉ kiểm trên client thật.
- Không bundle nào có `video_paused_signal` tự tải lại (khác 323) — quan trọng cho bản bê #41 (THIET-KE §7).

## 10. `result_raw` (đo prod, lead, 2026-11-16, `BEGIN READ ONLY`)

- Cả 321 và 329: `result_raw` ∈ {`"0"`, `"1"`, `"2"`, `"3"`, `"4"`} = **số mặt đỏ**; `result` = `{"result":"N"}`. Phân bố nhị thức:
  321 (0: 492 · 1: 1.911 · 2: 2.773 · 3: 1.842 · 4: 444), 329 (0: 454 · 1: 1.792 · 2: 2.814 · 3: 1.754 · 4: 422).
- `is_jackpot` = false, `jackpot_raw` = NULL ở **mọi** dòng (`C5FeedClient.cs:205, 278` ghi cứng cho mọi bàn C5) ⇒ hũ 329 **không có** trong
  gương ván.
- `dealer_name` 321 = "Cheez" (tên người). `time_bet` ~31 s. Conflict: 321 = 1, 329 = 1 (cũ, chưa có tiền).
- Chuyển cho client: 100 `history[].result`, 101 `result`, 104 `result`, 106 `roundResult` = **chuỗi nguyên văn**.

## 11. Khác nhau giữa 321 và 329

| | 321 Xóc Đĩa Techplay | 329 Xóc Đĩa Jackpot |
|---|---|---|
| Tỷ lệ | 1.96 · 2.55 · 3.7 · 14.5 | 1.95 · 2.6 · 3.9 · 15.5 |
| Hũ | không (có "Siêu thắng lớn" `multipliers`) | GRAND + MINOR, máy slot, cửa thưởng (§6) |
| Lệnh thêm | — | 219 → 117, 220 → 118 |
| Im lặng ⇒ nối lại | 10 s | 5 s |
| CONFIG | có dự phòng endpoints.json | không dự phòng: CONFIG phải đủ 5 khoá |
| Cầu giữ | 60 ván | 40 ván |
| Ô chat | 60 ký tự | 128 ký tự |
| Chip thấy | 10K…50M (không 2M) | 10K…50M (có 2M) |

## 12. Khung thật — đã xác minh và còn mở

Phiên game-live bắt chỉ-đọc 2026-11-16 16:11–16:18 UTC (socket riêng, feed 321/329 không gián đoạn; tên người, token, `chatRoomId` đã che).
- ✅ Chuỗi pha `betting → locked → waiting → result → starting`, `timer` và độ dài (§3.2); `result` ở 101 là chuỗi.
- ✅ 321 `multipliers` có thật, khoá là tên cửa (`"4_red"`), giá trị 3 / 5 / 20 đã thấy, xuất hiện từ `waiting` — tức SAU giờ khoá (§3.2).
- ✅ 329: `jackpotAmounts` mọi khung, `jackpot` từ `locked`, 117/118 thật, luật nổ trên 5 lần nổ gần nhất (§6).
- ✅ 104 hai bàn (§3.5); `win` gồm vốn — bằng chứng từ 118 (§5).
- Còn mở (không chặn G1–G2 của 321): 101 của ván nổ có `isJackpot: true` không và 104 ván nổ trông ra sao (cần bắt đúng một ván nổ, ~1 lần /
  300 ván); 321 nghỉ ~3 phút ở nguồn thì gửi pha gì (không xảy ra trong 6 phút bắt). Hỏi lại phiên game-live khi tới J2.
