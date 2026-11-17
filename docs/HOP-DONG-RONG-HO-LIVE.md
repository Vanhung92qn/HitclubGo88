# Hợp đồng dây — RỒNG HỔ LIVE (gid 320, C5 họ C, bundle `c5-rongho-livestream`)

Ngày: 2026-11-17 · Trạng thái: 🟢 HIỆN HÀNH — điều client `c5-rongho-livestream` gửi, đọc và hiện (đọc mã client `main` `1e2b2e25`),
đối chiếu bản bắt khung thật của upstream (phiên game-live, 2026-11-16, §11). Thiết kế server: `THIET-KE-RONG-HO-LIVE.md`. Lõi: `THIET-KE-LIVE.md`,
`HUONG-DAN-VIET-GAME-LIVE.md`.

## Mục lục
0. Nguồn và chữ viết tắt · 1. Khởi động trang · 2. Socket game — lệnh lên · 3. Socket game — khung xuống · 4. Trạng thái, đếm ngược, nút
cược lại · 5. Luật như client hiện · 6. REST · 7. Chat · 8. Video · 9. `result_raw` của 320 · 10. Điều đã xác minh và còn mở · 11. Bản bắt khung thật

## 0. Nguồn và chữ viết tắt

Mọi đường dẫn tính từ `Client/assets/c5-rongho-livestream/`. Bundle chỉ nói **JSON văn bản** (không MessagePack): gửi `JSON.stringify` (`BC:51`), đọc `JSON.parse` (`VC:566`).

| Viết tắt | Tệp |
|---|---|
| VC | `_restored_scripts/r000/C5_RHLViewController.ts` (màn chính: mọi khung game, trạng thái, nút cược) |
| DF | `_restored_scripts/r002/C5_RHLDefine.ts` (mã khung, tên cửa, chip, trạng thái, URL, chữ thông báo) |
| IN | `_restored_scripts/r002/C5_RHLInitor.ts` (CONFIG, đăng nhập, vé agent, ẩn/hiện tab) |
| NC | `_restored_scripts/r000/C5_RHLNetworkController.ts` (hai socket, đóng khi im 3 s) |
| HN | `_restored_scripts/r002/C5_RHLBaseHttpNetwork.ts` (REST, làm mới token) |
| BC | `_restored_scripts/r000/C5_RHLBetController.ts` (lệnh 200) |
| HB / HI | `_restored_scripts/r000/C5_RHLHistoryBetViewController.ts` / `C5_RHLHistoryBetItemViewController.ts` (lịch sử cược 211 → 106) |
| RK | `_restored_scripts/r000/C5_RHLRankViewController.ts` (xếp hạng thắng REST, xếp hạng tip 216 → 114) |
| GP | `_restored_scripts/r000/C5_RHLGiftPopupViewController.ts` (tip 201) |
| CV / CI | `_restored_scripts/r000/C5_RHLChatViewController.ts` / `C5_RHLChatItemViewController.ts` (chat) |
| LS | `_restored_scripts/r000/C5_RHLLiveStreamViewController.ts` (iframe video) |
| SH | `_restored_scripts/r001/StringHelper.ts` (`getCardValue`, `convertEmoji`, định dạng tiền) |
| SC | `Scenes/c5_rongholive.scene` |
| IMG | `Data/assets_brand_s/Sprites/Popup/spr_introduce.png` (ảnh "HƯỚNG DẪN CHƠI RỒNG HỔ LIVESTREAM") |

## 1. Khởi động trang

1. **CONFIG bắt buộc** (`IN:76-90`): `GET CONFIG_URL` (endpoints.json `c5-rongho-livestream.CONFIG_URL`, `DF:105`) → thân base64 → `atob` →
   JSON. Thân rỗng ⇒ trang đứng ở màn tải. Có `status == 500` ⇒ coi như hỏng (`HN:34-37`). Khoá trang đọc (`IN:92-105`), không có khoá thì
   giữ giá trị endpoints.json:

   | Khoá CONFIG | Gán vào | Dùng ở |
   |---|---|---|
   | `c5_rongholive_ws_url` | `WEBSOCKET_GAME_URL` | socket game, `DF:209-211` |
   | `c5_rongholive_chat_ws_url` | `WEBSOCKET_CHAT_URL` | socket chat, `DF:213-215` |
   | `api_domain` | `ID_DOMAIN_URL` | `+ "id"` ⇒ `id?command=loginAccessToken` / `refreshToken` (`DF:171-181`) |
   | `sport_domain` | `SPORT_DOMAIN_URL` | `+ "?command=get-token"` (`DF:183-185`) |
   | `refresh_money_api_url` | `REFRESH_MONEY_DOMAIN_URL` | số dư, `VC:752-764` |
   | `c5_rongholive_stream_token_api_url` | `STREAM_TOKEN_DOMAIN_URL` | vé video, `VC:791-801` |
   | `c5_rongholive_livestream_video_url_app` / `…_endpoint_web` | `VIDEO_STREAM_URL` / `VIDEO_STREAM_ENPOINT` | trang player — bản web dùng `data.url` của vé (vá #38, `DF:192-195`) |
   | `chat_ws_room_name` | `CHAT_ROOM_ID` (mặc định `dragontiger_314`, `DF:111`) | `room_id` của socket chat |
   | `table_id`, `stream_group_id`, `stream_name` | `TABLE_ID` (`314`), `GROUP_ID`, `STREAM_NAME` (`XpjSI-HKkpS`) | URL socket, vé video |

   **`GET_RANKING_DOMAIN_URL` KHÔNG có trong CONFIG** — chỉ endpoints.json (`DF:129, 187-189`).
2. **Đăng nhập trang** (`IN:107-116`): `GET <api_domain>id?command=loginAccessToken` (Authorization = `user_token` của trang). Server ta
   không có lệnh này (Q10 = B của lõi) ⇒ vá client (`THIET-KE` §7). Thân trả `status 400` ⇒ trang đóng game.
3. **Vé agent** (`IN:118-127`): `GET <sport_domain>?command=get-token` ⇒ `{status:0, data:{token}}` ⇒ `agentToken` ⇒ sự kiện
   `C5_CONFIG_INITED` ⇒ `VC:766-770`: hẹn `refresh-money` mỗi 3 s, nối hai socket, cứ 5 s kiểm hai socket còn mở không (thiếu một ⇒ nối lại
   cả hai, `VC:772-778`).
4. **Hai socket** (`VC:780-803`):
   - game: `WEBSOCKET_GAME_URL?gameId=dt_314&token=<agentToken>&tableId=314` (`DF:209-211`);
   - chat: `WEBSOCKET_CHAT_URL?access_token=<agentToken>&room_id=dragontiger_314` (`DF:213-215`);
   - socket game mở xong ⇒ `POST STREAM_TOKEN_DOMAIN_URL {streamId, site, groupId}` (§8).
5. **Socket game im 3 s là đóng** (`NC:66-75`); chỉ được mở lại ở lượt kiểm 5 s kế tiếp (`VC:772-778`). Nối lại dùng **cùng vé agent**:
   không xin vé mới (`VC:785`).

## 2. Socket game — lệnh lên

Mọi lệnh là một đối tượng JSON có `code` nguyên, `tableId: "314"`, `gameId: "dt_314"` (`DF:113-115`).

| code | Thân | Khi | Nguồn |
|---|---|---|---|
| 200 BET | `{code, tableId, gameId, bets:[{type, amount}]}` — `type` ∈ `dragon` `tiger` `tie` `suited_tie`; một dòng mỗi lần bấm chip (`amount` = chip đang chọn), nhiều dòng khi "Đặt lại" / "Đặt X2" (`amount` = tiền ván trước, ×2) | bấm cửa khi `canBet` | `BC:39-86`, `VC:332-362, 413-443, 521-535` |
| 201 TIP | `{code, tableId, roomId: "dragontiger_314", amount, gameId}` — `amount` là một trong 12 quà | bấm quà | `GP:121-139`, giá trị quà `SC:17907-18281` |
| 211 REQUEST_BETS_HISTORY | `{code, tableId, gameId}` | mở popup lịch sử cược | `HB:145-169` |
| 216 (xếp hạng tip) | `{code, type: "day", date: "yyyy-mm-dd" (UTC, `toISOString`), tableId, gameId}` | bấm "Đại gia tip" trong popup xếp hạng | `RK:139-151`, `r001/DateTimeHelper.ts:34-36` |

- **Không có mã yêu cầu** trong lệnh 200 ⇒ host sinh `request_id` mỗi khung (lõi, `THIET-KE-LIVE` §5.4).
- **Client tự chặn trước khi gửi:** `canBet` sai ⇒ "Đã hết thời gian cược" (`DF:167`); tổng của mình trên một cửa + chip > 500 tr ⇒ "Bạn không
  thể cược quá 500M một cửa" (`DF:95, 169`; `VC:521-535`); "Đặt lại" / "X2": tổng > `gold` ⇒ "Không đủ số dư" (`VC:339, 420`). Bấm chip
  KHÔNG kiểm số dư.
- **Chip** (`DF:62-73`, `C5_RHLChipViewController.ts:118-160`): 10K 50K 100K 500K 1M 2M 5M 10M 20M 50M; mặc định 10K. Mọi số client gửi là
  bội của 10.000.
- 12 quà tip: 1K 5K 10K 20K 50K 100K 200K 500K 1M 5M 10M 20M (`SC:17907-18281`; hình quà `DF:221-250` có thêm 2M, không quà nào dùng).

## 3. Socket game — khung xuống

`VC:563-750` đọc mọi khung. Thứ tự: (1) `user == "Anonymous"` ⇒ coi vé chết (`VC:569, 748`); (2) `switch(code)` (dưới); (3) với **mọi**
khung có `code`: các ô chung (`VC:711-746`).

### 3.1 Ô chung (mọi khung, `VC:711-746`)

| Ô | Kiểu | Client làm | Ghi chú |
|---|---|---|---|
| `dealerName` | chuỗi | nhãn tên dealer, CHỮ HOA | chỉ khi có giá trị |
| `user` | chuỗi | nhãn tên người chơi; lưu `user_name` (chat gửi nó làm `senderUserId`, `CV:63`) | `"Anonymous"` ⇒ đóng game / xin vé lại |
| `roundNumber` | số | nhãn `#<số>` | chỉ khi khác 0 |
| `players` | số | nhãn số người | **0 không vẽ** (`l && …`) |
| `state` | chuỗi | §4 | |
| `tableBets` | `{dragon, tiger, tie, suited_tie}` | tổng cược trên bàn mỗi cửa | chỉ đọc khi `state` = `betting` / `waiting`; cửa 0 không vẽ lại |
| `timer` | số nguyên giây | đếm ngược (2 chữ số) | chỉ đọc khi `state = betting` |

### 3.2 100 INITIAL_MESSAGE (`VC:581-616`)

- Gọi `refresh-money`, bật nhạc nền, xoá ô "cược của mình" bốn cửa.
- `userBets` `{dragon, tiger, tie, suited_tie}` (tuỳ): cược của mình trên ván đang chạy ⇒ vẽ lại ô cược của mình.
- `history` (mảng, mới nhất trước): lấy **35** đầu (`maxSoiCau`, `VC:152`) vẽ bảng soi cầu 5 × 7, và đếm Rồng / Hổ / Hoà (`VC:543-549`). Mỗi
  dòng đọc **`result` (chuỗi)** bằng `includes`: `dragon` → Rồng, `tiger` → Hổ, `tie` → Hoà (`suited_tie` cũng chứa `tie` nên rơi vào Hoà:
  cùng hình, `C5_RHLSpriteFrameController.ts:72-82`). `roundId`, `roundNumber` của dòng không vẽ. `history` vắng ⇒ bảng giữ nguyên.

### 3.3 103 BET_ACCEPTED (`VC:670-689`)

- `bets` `{dragon, tiger, tie, suited_tie}` = **tổng của mình trên từng cửa** của ván ⇒ vẽ ô cược của mình; nhớ làm "ván trước" cho "Đặt
  lại" / "X2" kèm `roundNumber` hiện tại. Cửa vắng ⇒ 0.
- Gọi `refresh-money` (số dư chỉ đến qua REST), tiếng chip.

### 3.4 104 ROUND_RESULT (`VC:617-669`)

- Tắt hoạt cảnh thắng cũ; gọi `refresh-money`.
- `win` `{dragon, tiger, tie, suited_tie}` (tuỳ): cộng các cửa > 0 ⇒ popup "+tiền thắng" (`C5_RHLNotifyWinMoneyViewController`); tổng 0 hoặc
  `win` vắng ⇒ thông báo "Trả kết quả".
- `result` **đúng một trong bốn chữ** `dragon` `tiger` `tie` `suited_tie` (so bằng `switch`, `VC:641-658`): tiếng + hoạt cảnh cửa thắng;
  `suited_tie` sáng **cả Hoà lẫn Hoà đồng hoa** (`VC:654-657`).
- Upstream gửi kèm `cards` `{dragon: "<giá trị>:<chất>", tiger: …}` và `win_options` (mảng cửa thắng; Hoà đồng hoa ⇒ `["tie","suited_tie"]`) —
  client không đọc hai ô này. Người không cược nhận `win: {}`.
- Đẩy `{roundId, roundNumber: -1, result}` vào đầu soi cầu, có hoạt cảnh dời (`VC:659-668`, `482-519`; ô mới đọc bằng
  `stringToEnum(result)` ⇒ phải đúng chữ).

### 3.5 106 BETS_HISTORY (`HB:71-95`, `113-143`; `HI:86-111`)

- `bets`: mảng phẳng, **một dòng mỗi (ván, cửa)**, các dòng cùng ván đứng liền nhau, ván mới trước. Mảng rỗng ⇒ "không có dữ liệu".
- Mỗi dòng: `betAmount` (số), `betOption` (tên cửa), `createdAt` (đưa vào `new Date(…)`, `r001/DateTimeHelper.ts:24-32`), `roundNumber`,
  `roundResult` (chuỗi), `status` (client không đọc), `winAmount` (số).
- Client gộp theo ván: tổng cược = Σ `betAmount`; "Tiền thắng" = Σ (`winAmount` − `betAmount`) (âm thì đỏ) ⇒ **`winAmount` là tiền về GỒM
  vốn**. Dòng chi tiết: "Rồng", "Hổ", "Hoà", "Hoà đồng hoa" (`HI:104-107`).
- 🔴 Hai lá bài của ván vẽ từ `roundResult` (`SH:103-110`): `split(":")` ⇒ lá Rồng = phần sau `-` của nửa đầu, lá Hổ = nửa sau; tên hình
  `s<chất>v<giá trị>` (`s1v1` … `s4v13` trong `Data/assets_brand_s/Sprites/Popup/`). `roundResult` chỉ có chữ cửa ⇒ hai ô lá trống, không
  lỗi. **`roundResult` không được `null`** (`split` của `null` ném).
- Bộ gộp chỉ cộng dòng khác `betOption` với dòng ĐẦU của ván (`HB:131-137`) ⇒ server gửi đúng một dòng mỗi (ván, cửa).

### 3.6 114 TOP_TIPS (`RK:75-103`)

`data`: mảng `{displayName, amount}`, tối đa 10 dòng vẽ; rỗng ⇒ "không có dữ liệu".

### 3.7 Mã lỗi và xác nhận (`VC:690-710`, `DF:15-49`)

| code | Client làm |
|---|---|
| 108 TIP_ACCEPTED | `refresh-money` + tiếng tip |
| 406 BET_INSUFFICIENT_BALANCE | bật lại "Đặt lại" / "X2" (nếu đang `betting`) + "Không đủ số dư" |
| 413 TIP_INSUFFICIENT_BALANCE | "Không đủ số dư" |
| 412 TIP_TRANSACTION_FAILED | "Không đủ số dư" (cùng chữ) |
| 417 NO_MESSAGE_RECEIVED | popup "Máy chủ không ổn định vui lòng thử lại sau" (nút OK) |
| 400 ANONYMOUS_NETWORK (hoặc `user: "Anonymous"`) | đóng video + hai socket; `IN:42-44` xin vé mới (`getLoginInfo`) |
| 1, 101, 102, 105, 107, 109–113, 115, 198, 199 | không có nhánh riêng; chỉ ô chung §3.1 |

- **Không có khung số dư nào**: 102 không được đọc; số dư chỉ qua REST `refresh-money` (`VC:752-764`).
- **Không có mã từ chối cược khác 406**: cược bị từ chối vì lý do khác thì client không hiện gì (nút cược lại bật lại ở khung kế: `VC:744-745`).

## 4. Trạng thái, đếm ngược, nút cược lại

`state` là CHỮ (`DF:74-84`); client so với tên: `idle` `betting` `locked` `waiting` `result` `starting` `hold` `newshoe` `none` (`VC:725-746`).

| `state` | Client làm |
|---|---|
| `betting` | `canBet = true`; đếm ngược = `timer`; tắt hoạt cảnh thắng; "Xin mời đặt cược" một lần mỗi ván (`isHavedNotifyBetting`, đặt lại ở 104); nếu vừa qua `starting` thì xoá ô cược của mình + tổng bàn (`isFirstTimeOnBetting`); "Đặt lại" / "X2" bật khi `roundNumber − ván đã nhớ == 1` |
| `starting` | đánh dấu `isFirstTimeOnBetting`; đặt lại bộ đếm cược trong ván |
| `locked` | đếm ngược "00"; thông báo "Ngưng cược" — **mỗi khung `locked` một lần** (không có cờ chặn lặp) |
| `waiting`, `result` | đếm ngược "00" |
| `newshoe` | một lần: xoá soi cầu + bộ đếm Rồng/Hổ/Hoà + mọi ô cược; "Đổi hộp bài" |
| mọi `state` ≠ `betting` | `canBet = false`; tắt "Đặt lại" / "X2" |

- **"Ngưng cược" lặp:** khung `locked` thứ hai, thứ ba… lại hiện thông báo ⇒ server chỉ gửi `locked` một lần mỗi ván rồi sang `waiting`.
- **Ô cược của mình chỉ được xoá** ở 100 hoặc ở khung `betting` đầu tiên sau một khung `starting` (`VC:738, 743`) ⇒ trước `betting` của
  ván mới, socket phải thấy một `starting`.
- `timer` là số giây tới lúc khoá (client không tự đếm; mỗi khung đặt lại nhãn).
- **Upstream thật (§11):** một ván ~45 s: `betting` (`timer` 20 → 0, ~19 s, mỗi giây một khung) → `locked` **đúng một khung** → `waiting`
  (`timer` 0, 8–14 s) → `result` **đúng một khung** (có `result` + `cards`) → 104 → 109 → `starting` (~6 s, vẫn mang SỐ VÁN VỪA XONG, `result`,
  `cards`, `tableBets` của nó) → `betting` của ván kế (số ván + 1). Sau một số ván: `newshoe` ~52 s (xáo 8 bộ bài) thay cho `starting`, kèm
  khung 111 `NEW_SHOE_INSTALLED` mỗi giây.

## 5. Luật như client hiện (IMG)

- **Cửa và tỷ lệ** (bảng "Tỷ lệ trả thưởng" của IMG): Rồng **1:2** · Hổ **1:2** · Hoà **1:11** · Hoà đồng hoa **1:51**. Cách viết "1:N" của
  ảnh = N lần tiền cược, GỒM vốn (Rồng 1:2 = ăn 1 được 2, như họ Rồng Hổ 507 và Xóc Đĩa: `Games.RongHo/Paytable.cs:4-7`).
- **Luật chữ của ảnh:** "Rồng/Hổ: Lá bài cửa nào cao hơn thì thắng." · "Hoà: Lá bài cửa Rồng giống cửa Hổ, **hoàn 1/2 tiền cược ở cửa Rồng và
  Hổ**." · "Hoà Đồng Hoa: Hai lá bài cùng điểm và đồng chất." · "A < 2 < 3 < … < 10 < J < Q < K".
- **Hoà đồng hoa cũng là Hoà** (cùng điểm): client sáng cả hai cửa ở `suited_tie` (`VC:654-657`). Ảnh không nói tách bạch cửa Hoà trả gì khi
  Hoà đồng hoa — câu hỏi R1 ở THIET-KE §10.
- Chip trên ảnh: 10K 50K 100K 500K (bản client có thêm tới 50M, §2). Trần 500M một cửa (`DF:95`). Không có hũ, không có cửa màu / chất.

## 6. REST (API, HTTP)

| Đường | Ai gọi | Thân trả client đọc |
|---|---|---|
| `CONFIG_URL` | `IN:76-90`, không token | base64(JSON) — §1 |
| `<api_domain>id?command=loginAccessToken` | `IN:107-116` | (vá bỏ — §1.2) |
| `<api_domain>id?command=refreshToken&refreshToken=<refresh_token>` | `HN:140-152` khi một REST trả `status 500` | `{status:0, data:{accessToken}}` |
| `<sport_domain>?command=get-token` | `IN:118-127`, `Authorization: <user_token>` (`HN:75`) | `{status:0, data:{token}}` |
| `refresh_money_api_url` | mỗi 3 s + sau 100/103/104/108 (`VC:312-317, 752-764`) | `{status:0, data:{balance}}` |
| `GET_RANKING_DOMAIN_URL + "320"` | nút xếp hạng (`VC:281-292`, `DF:187-189`) | `{code:0, data:[{displayName, total}]}` (`code ≠ 0` ⇒ "Lỗi kết nối") |
| `STREAM_TOKEN_DOMAIN_URL` (POST) | §8 | `{success, data:{token, url}}` |

- **`status 500` ⇒ làm mới token rồi gửi lại** (`HN:57-61`), tối đa 5 lần trong **đời trang** (`retryCount` tĩnh, không bao giờ về 0).
- 🔴 **Lỗi gốc `HN:140-152`:** làm mới xong ghi access token MỚI vào `refresh_token`, không vào `user_token` ⇒ lần gửi lại vẫn mang token cũ ⇒
  500 nữa; hết 5 lượt thì nhánh 500 trả về mà không gọi hàm lỗi ⇒ `isRefreshingMoney` (`VC:752-764`) kẹt `true` ⇒ **số dư đứng im**. Access
  token của ta sống 15 phút (`Platform.Core/Identity/IdentityContracts.cs:129`) ⇒ dính sau ~15 phút chơi. Vá: THIET-KE §7.

## 7. Chat (lõi, `/ws/c5-chat`)

- Mở socket chat ⇒ gửi `{type: "FRONT_ROOM_DATA"}` (`NC:93-97`). Server: `BACK_ROOM_DATA {body:{messages:[…]}}` — client lấy 20 cuối
  (`CV:78-98`).
- Gửi: `{type: "FRONT_MESSAGE", body:{senderUserId, message, type: "MESSAGE"}}` khi rời ô nhập (`CV:56-70`); số dư < 10.000 ⇒ "Số dư của bạn
  phải trên 10,000 để có thể chat" và không gửi (`CV:57`, `DF:163`); ô nhập tối đa 100 ký tự (`SC:18801`). Ô rỗng vẫn gửi `""`.
- Nhận: `BACK_MESSAGE` / `BACK_USER_EVENT` có `body.message` ⇒ một dòng (`CV:99-108`); `BACK_ERROR` `INSUFFICIENT_BALANCE` ⇒ "Không đủ số dư"
  (`CV:110-111`). Dòng `DEALER_TIPS`: `message` = `"<tiền>-<nhãn>"` ⇒ "[tên] đã tip <NHÃN>" + hình quà (`CI:122-132`); nhãn = tên dealer của ván
  (Live polish #1 của lõi, `C5ChatSocket.TipMessageOf`; tên rỗng hoặc có "-" ⇒ tiền như "10K"). Biểu cảm `emo::N`
  (`SH:43-97`).
- Hộp chat là một vòng ô có sẵn: lịch sử vào ô 0…n−1, dòng mới lấy ô 0 rồi đưa xuống cuối (`CV:116-136`). Lịch sử ngắn hơn số ô ⇒ dòng mới
  đè dòng lịch sử cũ nhất trong khi còn ô trống (nghi; kiểm bằng client thật ở G4).
- **Socket chat phải luôn mở:** thiếu ⇒ lượt kiểm 5 s nối lại CẢ hai socket (`VC:776`).

## 8. Video (lõi, C3a.2 — LIVE prod 13/11)

- Socket game mở ⇒ `POST STREAM_TOKEN_DOMAIN_URL {streamId: "XpjSI-HKkpS", site: location.hostname, groupId}` (`VC:785-801`) ⇒ `success` +
  `data.token` (+ `data.url` trang player của operator, vá #38) ⇒ `playLiveStreamVideo` (`LS:110-120`): sau 2 s gán url iframe (có
  `allow` của vá #38), 2 s sau đánh dấu đã tải ⇒ cứ 0,1 s đưa iframe lên khi không popup nào mở (`LS:62-83`). **Không chờ tín hiệu "đã
  phát"** ⇒ không dính lỗi ẩn khung của Bầu Cua (vá #40).
- Ẩn tab: chỉ tắt tiếng + dừng hoạt cảnh (`IN:50-54`, `VC:319-321`). Hiện lại: `connectViewToGameServer` (`VC:323-325, 780-803`) ⇒ xoá url
  iframe (`LS:89-94`), màn tải 0,5 s, nối lại hai socket, xin vé video mới, nạp lại iframe (≈ 4 s). Không tải lại cả game (khác Bầu Cua).

## 9. `result_raw` của 320

- Lõi chốt (V354, `C5Results.cs`; `THIET-KE-LIVE.md` §4.3): **cửa thắng** `dragon` | `tiger` | `tie` | `suited_tie`. Hai đường của feed (104
  trực tiếp, `history` của 100 lúc nối) cho cùng chuỗi.
- Nguyên văn upstream ở cột `result` (`{"result": "<chuỗi>"}`): ván chốt bằng 104 ⇒ chỉ chữ cửa; ván chốt bằng `history` ⇒ kèm hai lá
  `dragon-s1v10:s1v9` (lá Rồng : lá Hổ). Kết quả ghi một lần (`LiveRoundStore.cs:115-170`) ⇒ ván 104 đã chốt **không bao giờ** nhận lá từ
  `history` của lần nối sau.
- Đo trên prod (2026-11-16): 8.714 ván có kết quả, `result_raw` không bao giờ dạng dài; trong 15 ván mới nhất chỉ 1 ván có lá ở `result`.
- Lá không quyết tiền: bốn cửa quyết bằng chữ cửa (không có cửa màu / chất / điểm). Lá chỉ để vẽ popup lịch sử cược (§3.5).

## 10. Điều đã xác minh và còn mở

| # | Câu hỏi | Ảnh hưởng |
|---|---|---|
| ~~X1~~ | ✅ §4 "Upstream thật" | bảng pha THIET-KE §4.1 |
| ~~X2~~ | ✅ Có: `cards` `{dragon, tiger}` dạng `"<giá trị>:<chất>"` ở 101 `result` / `starting` / `newshoe` và ở 104 — khác hệ của `history` (`s<chất>v<giá trị>`). Feed của lõi không lưu ô này | R5 (chủ chọn A, xem THIET-KE §11 L1) |
| ~~X3~~ | ✅ Không cược ⇒ `win: {}`. Gồm vốn: khung 109 "Top winners" ván Hoà đồng hoa có 12.750.000 = 250.000 × 51 và 10.325.000 = 200.000 × 51 + ½ × 250.000 (Rồng hoàn ½) — số người thắng là tiền về gồm vốn, và Hoà đồng hoa hoàn ½ Rồng | §3.4 |
| X4 | Hình một dòng 106 (`createdAt`, `status`): observer không cược ⇒ `bets: []` — vẫn chưa biết | §3.5: gửi `createdAt` ms (client đưa vào `new Date`) |
| ~~X5~~ | ✅ **Đã đo (phiên game-live, prod 2026-11-16):** số ván 320 liền nhau chênh đúng 1 ở 8.712 / 8.718 cặp (chênh 2: 4, chênh 16: 1 — lỗ khi feed nối lại) | "Đặt lại" / "X2" bật như upstream (`VC:742`) |
| ~~X6~~ | ✅ 100 mang 80 dòng `history` dạng dài `{roundId, roundNumber, result: "dragon-s1v9:s1v1"}` (+ `balance`, `wallets`, `chatRoomId`, `qbPlayerCount` — client 320 không đọc) | R7 (chủ chọn: không reset theo hộp bài) |
| ~~X7~~ | ✅ **Đã đo (cùng nguồn):** 0 / 8.714 `result_raw` có `:` — luôn chữ cửa; lá chỉ thỉnh thoảng có trong cột `result` (vd. ván 1010609 `{"result":"tiger-s4v10:s1v11"}`: theo `SH:103-110` lá Rồng `s4v10` (10) < lá Hổ `s1v11` (J) ⇒ Hổ — khớp chữ cửa). `dealer_name` chưa xem | §9, R5 |

## 11. Bản bắt khung thật (phiên game-live, 2026-11-16 16:11–16:17 UTC)

- Tệp: `H:\game-live\capture\c5-320-314-2026-11-16T1611.jsonl` + `c5-320-314.summary.txt` (observer chỉ-đọc; đã che `user`, `user_uuid`,
  `displayName`, `chatRoomId`). 477 khung: 100 ×1, 101 ×404, 104 ×7, 106 ×1, 109 ×7, 111 ×53, 114 ×1; có một ván Hoà đồng hoa và một lần đổi
  hộp bài.
- `gameId` trong khung xuống là `lctp_dragontiger_314` (URL và lệnh lên vẫn `dt_314`); client không đọc `gameId` của khung xuống.
- 101 mang thêm `tableId`, `roundId` (`"314-<số>"`), `dealerId`, `qbPlayerCount`, `lastRoundId` — client không đọc.
