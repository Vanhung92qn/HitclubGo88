# Hợp đồng dây Xóc Đĩa Live (gid 306)

Ngày: 2026-11-13 · Trạng thái: 🟢 HIỆN HÀNH — bản G0, chủ dự án duyệt 2026-11-13 · Hợp đồng dây giữa client `xocdia_livestream` và
server ta cho Xóc Đĩa Live (Sunwin type-1, zone `Livestream`, plugin `ShakeDiskLivestreamPlugin`): mọi khung client gửi / chờ, tên ô,
dạng `result_raw`, cửa và tỷ lệ. Thiết kế server và plan: `THIET-KE-XOC-DIA-LIVE.md`.

## Mục lục

0. Nguồn và cách đọc
1. Kết nối (lõi lo)
2. Lệnh client gửi
3. Khung server gửi
4. Cửa, tỷ lệ, kết quả
5. Đếm ngược và khoá cược
6. Thứ client bỏ qua hoặc không bao giờ gửi
7. Video
8. Ô bất di bất dịch

## 0. Nguồn và cách đọc

- **Mã client** (chỉ đọc, `C:\SourceCode\Client`, repo client `origin/main` `b5178747`). Viết tắt:
  - `NH` = `assets/xocdia_livestream/_restored_scripts/r001/XocDiaLiveStreamNetworkHandler.ts`
  - `VC` = `…/r001/XocDiaLiveStreamController.ts`
  - `ST` = `…/r000/GameXDLiveStruct.ts`
  - `BB` = `…/r001/XocDiaLiveStreamBetButton` → tệp thật `…/r001/XocDiaBetButton.ts`
  - `BH` = `…/r002/XocDiaLiveStreamBetHistoryView.ts`, `BHI` = `…/r002/XocDiaLiveStreamBetHistoryItemView.ts`
  - `JH` = `…/r003/XocDiaLiveStreamJackpotHistoryView.ts`
  - `CC` = `…/r001/XDLiveStreamChatController.ts`
  - `RF` = `…/r001/XocDiaLiveStreamReconnectFlowHandler.ts`
  - `GCM` = `assets/base/_restored_scripts/r000/GameConfigManager.ts`
  - `PF` = `assets/xocdia_livestream/data/prefabs/prefab_xocdialive.prefab`
- **Khung thật của upstream** (bắt gói 2026-04 → 2026-05, `H:\Backup_SOUCRE\DucLiveSunwin_backup\SunwinGateway\capture\ws-messages.jsonl`,
  575 khung của host `ws-xocdia-ls`, đọc bằng bộ quét che token / chữ ký / tên — không dòng thô nào vào tài liệu). Viết tắt `BG`.
  Bản bắt không có lệnh cược nào (tài khoản bắt không cược) ⇒ không có mẫu 1952 / 1953 / 1954 / 1961 / 1964.
- **Dashboard** `livestream.varder4.online/api/live/state` (2026-11-12 16:37 UTC): 306 sống, `result_raw` một chữ số `0`–`4`, phiên
  ~2 585 954, `timeBet` 30, một ván ~55 s.
- Mọi khung là mảng JSON văn bản (`NH:90-92` gửi `JSON.stringify`, `NH:166-170` đọc `JSON.parse`). Lõi phục vụ cả MessagePack (CLAUDE.md
  §4); client này chỉ dùng JSON.

## 1. Kết nối (lõi lo — `THIET-KE-LIVE.md` §6.1)

| Việc | Khung | Nguồn |
|---|---|---|
| URL socket | get-bid `livestreamConfigs.xd_livestream_ws_url` ⇒ `GCM.XdLiveWSURL`; `endpoints.json` `ws_xd_live` chỉ dự phòng | `base/…/r002/NetworkStandaloneBrigde.ts:287-288`, `GCM:60, 563-565` |
| Đăng nhập | `[1,"Livestream",username,password,{info,signature,pid:4,subi:true}]` ⇒ `[1,true]` | `NH:65-75`, `NH:172-174` |
| Từ chối / bị đá | `[2,true,R]` (R = 4 ⇒ "đăng nhập trên máy khác") | `NH:176-180`, `RF:92-100` |
| Ping | `[7,"Livestream",n,0]` mỗi 5 s ⇒ `[6,n]` trong 3 s, không thì nối lại | `NH:102-106`, `RF:67-86` |

Sau `[1,true]` client gửi `1950` (`VC:999-1001, 1234-1236`). Bản bắt: upstream còn gửi `100` USER_INFO và `10000` hũ sảnh trên socket này;
client có nhánh cho cả hai (`NH:189-207`) nhưng sảnh đã đặt số dư, tên, `uid` — ta không gửi (luật L7 của cổng Dual, như Sun Rồng).

## 2. Lệnh client gửi

Mọi lệnh: `[6,"Livestream","ShakeDiskLivestreamPlugin",{cmd,…}]` (`ST:14-33` mã lệnh). Chuỗi `"TaiXiuLivestreamPlugin"` trong bundle chỉ nằm ở
`CC:185-191` (`subcribeChatBox`), hàm **không ai gọi** (grep cả `Client/assets`) ⇒ socket này không bao giờ gửi plugin Tài Xỉu.

| cmd | Thân | Khi | Trả lời | Nguồn |
|---|---|---|---|---|
| 1950 SUBSCRIBE_INFO | `{}` | sau đăng nhập; quay lại từ nền; mở game | `1950` ảnh chụp bàn | `NH:42-47`; `VC:839-842, 1234-1236` |
| 1951 UNSUBSCRIBE_INFO | `{}` | tắt game / chuyển game | `1951` (client không làm gì) | `NH:49-54`; `VC:834-838, 1010` |
| 1952 BET | `{b, eid, sid}`: `b` số xu, `eid` **chuỗi tên cửa**, `sid` phiên đang hiện | bấm một cửa; client tự chặn khi `current_count_down <= stopBetSecond` hoặc `b > gold` | `1952` hoặc lỗi `1` | `NH:135-145`; `BB:137-139`; `VC:897-899` |
| 1953 BET_MULTI | `{bs:[{b, eid}], sid}`: mọi cửa ván trước > 0, đã nhân 1 (Đặt lại) hoặc 2 (X2) | nút Đặt lại / X2 | `1952` (thân `1953` bị bỏ qua: `onBetMulti(){}` `VC:1002`) hoặc lỗi `1` | `NH:147-156`; `VC:906-933` |
| 1954 GET_BET_HISTORY | `{limit: 4, skip}` | popup lịch sử cược, mỗi trang 4 dòng | `1954` | `BH:41, 69-77` |
| 1958 CHAT | `{mgs}` | gõ chat (client tự chặn khi `gold < 20 000`) | `1958` phát lại cho phòng | `CC:163-176` |
| 1959 FETCH_CHAT_HISTORY | `{}` | sau `1950` | `1959` | `CC:178-183`; `VC:1237-1242` |
| 1960 FETCH_TOP | `{t:"BET"}` / `{t:"TIP"}` | nút xếp hạng | `1960` | `NH:108-122`; `VC:317-329` |
| 1961 SEND_TIP | `{m, sid}` | nút Tip (client tự chặn khi `gold <= m`) | `1961` hoặc lỗi `1` | `NH:124-133`; `VC:934-936, 1075-1080` |
| 1963 FETCH_JP_HISTORY | `{limit: 5, skip}` | popup lịch sử hũ | `1963` | `JH:87-95` |

## 3. Khung server gửi

Mọi khung: `[5,{cmd,…}]` (`NH:188`); upstream thêm `gid: 306` vào mọi khung (`BG`), client không đọc.

### 3.1 `1950` — ảnh chụp bàn (trả lời `1950`)

Client: `setGameState(t)` đọc `t[1]` (`VC:1005-1009, 1132-1185`). Ô client đọc:

| Ô | Kiểu | Client làm gì | Nguồn |
|---|---|---|---|
| `maintain` | bool | ảnh bảo trì phủ bàn (`xd-baotri.png`) | `VC:1137-1138` |
| `jackpotAmount` | số | đồng hồ hũ (3 chỗ) | `VC:1139-1142` |
| `sessionId` | số | nhãn `#N`; client gửi lại trong `sid` | `VC:1143-1145, 1160` |
| `dealerName` | chuỗi | tên Dealer (gửi vào trang video bằng `setDealerName`) | `VC:1146-1147, 1398-1400` |
| `coins` | mảng số | **chỉ nhận khi dài ≥ 13** (mặc định 13 phỉnh 1 000 → 500 000 000, `VC:251`) | `VC:1148-1150` |
| `startTime` | mili giây | nhãn giờ | `VC:1151-1153` |
| `timeBetCountdown` | giây | đếm ngược (§5) | `VC:1154, 1159` |
| `stopBetSecond` | giây | ngưỡng "Ngưng đặt cược" (mặc định 3) | `VC:258, 1155` |
| `bs` | `[{eid, v}]` | tổng cược từng cửa (`v`) | `VC:1161-1162, 1260-1270` |
| `b` | `[{eid, v}]` | cược của mình từng cửa; `v ≠ 0` ⇒ `isPlaying` | `VC:1163-1164, 1117-1131, 1171-1173` |
| `uC` | số | nhãn số người; vắng ⇒ cộng `bs[].uC` | `VC:1165-1169` |
| `htr` | `[{resultRaw, sessionId}]` | lịch sử cầu: đẩy từng dòng rồi **đảo** ⇒ dòng cuối là mới nhất; cầu vẽ 50 ô | `VC:1174-1182, 1186-1233`; `PF` (`spr_cau` 50) |

Upstream (`BG`, 8 mẫu) gửi thêm: `status` (`BETTING` / `RESULTING` / `ENDED`), `timeBet`, `startBettingTime`, `endBettingTime`, `endTime`,
`ended`, `roundId` (chuỗi mili giây), `odds` `[{name, rate}]`, `resultRaw` + `betTypeResult` (khi `ENDED`), `jackpotResultRaw`,
`jackpotAccumulation`, `totalBetJackpotAmount`, `isJackpot`, `maintenance` (**không phải** `maintain` — client không bao giờ đọc được cờ
bảo trì của upstream). `bs` upstream là `[{eid, maxBet: 0, minBet: 0, v, uC}]` đủ 6 cửa; `b` là `[]` khi chưa cược; `htr` 200 dòng
`{resultRaw, st, sessionId}` xếp **cũ → mới**; `coins` 9 giá trị (client bỏ qua vì < 13).

### 3.2 `1955` — phiên mới

`startGame(t)` (`VC:524-550`): ẩn kết quả, gọi refresh-money của sảnh, nhãn số người về `"0"`, âm thanh, chữ "Bắt đầu phiên mới!", hũ
`jackpotAmount`, bật Đặt lại / X2 nếu có cược ván trước, xoá cửa, đếm `timeBetCountdown`, nhãn `#sid`, `dealerName`, `startTime`.

| Ô | Nguồn |
|---|---|
| `jackpotAmount`, `timeBetCountdown`, `sid`, `dealerName`, `startTime` | `VC:530-548` |

`BG` (6 mẫu): `{sessionId, sid, timeBet, timeBetCountdown, startBettingTime, endBettingTime, startTime, endTime: 0, roundId, status:
"BETTING", ended: false, stopBetSecond: 3, odds, dealerName, jackpotAmount, jackpotAccumulation, totalBetJackpotAmount, isJackpot,
maintenance}`. Một mẫu có `timeBet` 25 mà `endBettingTime − startBettingTime` = 30 s, `timeBetCountdown` 25 ⇒ đếm theo `timeBet`
(khớp `LEAST(bet_close_at, first_seen_at + time_bet)` của lõi, `THIET-KE-LIVE.md` §5.3).

### 3.3 `1956` — kết quả

`finishGame(t)` (`VC:551-603`), chỉ làm khi game đang mở:

| Ô | Client làm gì | Nguồn |
|---|---|---|
| `dealerName` | tên Dealer | `VC:554-556` |
| `wns` `[{uid, wm, m}]` | chỉ dòng `uid == uid của mình`: cộng `wm`, lấy `m` lớn nhất làm số dư (`m` = 0 ⇒ giữ số dư cũ) | `VC:557-567` |
| `betTypeResult` | chuỗi tên cửa thắng cách `,` ⇒ nhấp nháy đúng nút có `entry_name` đó | `VC:568, 574-576, 1370-1376` |
| `totalBetJackpotAmount`, `Jws` `[{uid, wM}]` | `> 0` ⇒ hoạt cảnh nổ hũ, `wM` của mình | `VC:577-592` |
| `resultRaw`, `id`, `startTime` | thêm vào đầu cầu (`id` là số phiên của ô cầu) | `VC:593-600` |
| (`wm` cộng lại) | hiện `+Σwm` nếu > 0 | `VC:601, 1329-1340` |

Trước đó client lưu cược hiện tại của mình làm "ván trước" cho Đặt lại / X2 (`VC:570-573`). Lúc nhận `1956` client cũng gọi refresh-money
của sảnh (`VC:553`).

`BG` (3 mẫu): `{resultRaw, betTypeResult, wns: [], Jws: [], sessionId, roundId, startTime, endTime, status: "ENDED", ended: true, odds,
dealerName, jackpotResultRaw, jackpotAmount, jackpotAccumulation, totalBetJackpotAmount: 0, isJackpot: false, …}` — **không có ô `id`**:
với upstream ô cầu mới mang `sessionID` = `undefined` (vô hại: chỉ trang cầu của tài khoản Dealer đọc nó). Ta gửi `id` = số phiên.

Nghĩa của `wm` (bản bắt không có người cược): theo quy ước họ Sunwin của ta (`HOP-DONG-SUN-RONG.md:142-143`): **tiền về gồm vốn, ≥ 0**.

### 3.4 `1952` — cược của mình (trả lời `1952` và `1953`)

`updateCurrentBet(t)` (`VC:1022-1025, 1271-1283`): `bs[{eid, b}]` — `b` là **tổng** cược của mình ở cửa đó ván này (gán, không cộng);
`m` = số dư sau cược (gán thẳng vào `gold`, `VC:1113-1116`) ⇒ **luôn có `m` thật**. Lần `1952` đầu của ván tắt Đặt lại / X2.
🔴 Chỉ gửi cho chính socket đã cược (client ghi số dư không kiểm `uid`).

### 3.5 `1957` — biến động cược

`updateBetInfo(t)` (`VC:1246-1259`): `bs[{eid, v}]` tổng từng cửa, `uC` nhãn số người. `BG`: `{bs:[{eid, v, uC}], uC, sid}` **mỗi giây**
(103 mẫu), `uC` = Σ `bs[].uC` (người cược của ván).

### 3.6 Khung khác

| cmd | Thân | Client làm gì | Nguồn |
|---|---|---|---|
| 1 (ERROR_MESSAGE) | `{mgs}` | hiện `mgs` — **trừ** đúng chuỗi `"Cược không hợp lệ"` (im lặng) | `NH:189` (`GLOBAL_MESSAGE.ERROR_MESSAGE = 1`, `base/…/r000/Define.ts:1156`); `VC:1041-1045` |
| 1954 | `{items:[{sid, et, bs:[{eid, b}], wm, gS, rs}], count}` | mỗi dòng: phiên, giờ `et` (ms), chữ kết quả từ `rs` (chuỗi số đỏ cách `,`), cược `b > 0` theo tên cửa, `wm` có dấu; `gS` 2 ⇒ "(Đã Huỷ)", 3 ⇒ "(Đã Đổi)" — chỉ hiện khi `rs` rỗng; số trang = `count / 4` | `VC:958-995`; `BHI:47-86`; `BH:78-87` |
| 1958 | `{t:"CHAT", mgs, dn, tA}` / `{t:"TIP", dn, mgs:"", dN, tA}` | một dòng chat / thông báo tip — trang bỏ dòng thiếu `mgs` (`CC:105, 127`) nên dòng TIP mang `mgs ""`; `dn`, `mgs`, `dN` vào RichText ở khung Dealer (`XDLiveStreamChatItem.ts:116, 121`) nên server đổi `<` `>` thành `‹` `›` | `CC:123-131`; `BG` |
| 1959 | `{d:[…như 1958]}` | lịch sử chat (`BG`: 31 dòng) | `CC:97-121`; `BG` |
| 1960 | `{t, d:[{r, dN, m}]}` | bảng xếp hạng cược / tip | `VC:1036-1040`; `r004/XocDiaLiveStreamBetRankView.ts:35-46` |
| 1961 | `{m, ba, dn}` | "Bạn Đã Tip `dn` `m`", số dư = `ba` | `VC:1029-1035` |
| 1963 | `{items:[{jackpotValue, T, jackpotResult, sid, wns:[{wm, dn, bA}]}], count}` | popup lịch sử hũ | `JH:97-131` |
| 1964 UPDATE_SESSION_INFO | `{jackpotAmount, msg, m}` | hũ, hiện `msg`, số dư = `m` | `VC:1011-1020` |
| 1966 SUBCRIBE_CHAT | `{sC}` | `sC == 1` ⇒ xin `1959` | `VC:1026-1028` (client không bao giờ gửi `1966`, §2) |
| 1967 | `{m}` | 🔴 **cờ bảo trì**: `maintain_node.active = m` (KHÔNG phải số người — Tài Xỉu khác) | `VC:943-946`; `BG`: `{m: false, uC}` 212 mẫu, `uC` client XD không đọc |
| 100 USER_INFO | `{As:{gold, safe}, id, dn, uid, a}` | đặt thông tin người chơi | `NH:189-207` (ta không gửi, §1) |
| 10000 | `{Js:[{gid, ba}]}` | hũ sảnh | `NH:189` (ta không gửi) |

`uid` client so là `GameConfigManager.uid`, sảnh đặt bằng mã người chơi dạng chuỗi (`Platform.GameHost/Realtime/ServerFrames.cs:47`); client so
`==` nên chuỗi hay số đều khớp.

## 4. Cửa, tỷ lệ, kết quả

### 4.1 `result_raw` — số mặt ĐỎ trên 4 đồng

| `result_raw` | Mặt | Chữ client (lịch sử, `VC:973-976`) | Cửa thắng | `betTypeResult` thật (`BG`) |
|---|---|---|---|---|
| `0` | 4 trắng | Chẵn/4 Trắng | EVEN, WHITE_X4 | — |
| `1` | 1 đỏ 3 trắng | Lẻ/3 Trắng | ODD, WHITE_X3 | — |
| `2` | 2 đỏ 2 trắng | Chẵn/ Sấp Đôi | EVEN | `EVEN` (raw `2`) |
| `3` | 3 đỏ 1 trắng | Lẻ/3 Đỏ | ODD, RED_X3 | `ODD,RED_X3` (raw `3`, 2 mẫu) |
| `4` | 4 đỏ | Chẵn/4 Đỏ | EVEN, RED_X4 | — |

Bằng chứng ba chiều: chữ client (`VC:973-976`), cầu (`VC:1222-1224`: chẵn/lẻ theo `h % 2`, `0` tứ trắng … `4` tứ đỏ), và cặp
`resultRaw`/`betTypeResult` thật. `THIET-KE-LIVE.md` §4.3: hai đường (khung 1956 và `htr` của 1950) cho cùng chuỗi. Client chỉ hiện SỐ
mặt đỏ, không hiện từng đồng (16 cách sắp chỉ có trong video).

### 4.2 Sáu cửa (`entry_name` của `PF:87653, 87779, 94276, 94368, 94460, 94552`; chữ `VC:981`)

| `eid` trên dây | Chữ | Thắng khi `result_raw` ∈ | Nhãn trên nút (ảnh) | `odds[].rate` upstream (`BG`, 11 mẫu, không đổi) |
|---|---|---|---|---|
| `EVEN` | Chẵn | 0, 2, 4 | — (chữ hướng dẫn: "Tiền thắng = Tiền cược x2") | 0.98 |
| `ODD` | Lẻ | 1, 3 | — | 0.98 |
| `RED_X4` | 4 Đỏ | 4 | "1:16" | 14.4 |
| `WHITE_X4` | 4 Trắng | 0 | "1:16" | 14.4 |
| `RED_X3` | 3 Đỏ | 3 | "1:4" | 2.91 |
| `WHITE_X3` | 3 Trắng | 1 | "1:4" | 2.91 |

- `rate` là tỷ lệ **ăn ròng**: Chẵn/Lẻ 0.98 không thể là tiền về gồm vốn (sẽ lỗ khi thắng) ⇒ tiền về gồm vốn = `1 + rate`: 1,98 · 3,91 · 15,4.
- Ảnh hướng dẫn (`assets/xocdia_livestream/data/sprites/tutorial/tut_xd.png`) ghi "Cửa 1:4: Tiền thắng = Tiền cược x4", "Cửa 1:16: … x16" — là
  nhãn tròn số, khác bảng `odds` server gửi. **Chủ dự án chốt 2026-11-13: trả theo `odds` upstream** (`THIET-KE-XOC-DIA-LIVE.md` §11, Q1).
- Hũ: mặt xúc xắc trên nút cược (prefab) — `EVEN` 6 (`Ig_bet_chan`), `ODD` 1 (`Ig_bet_le`), `RED_X4` 2 (`Ig_bet_2`), `WHITE_X3` 3 (`Ig_bet_3`),
  `WHITE_X4` 4 (`Ig_bet_4`), `RED_X3` 5 (`Ig_bet_5`); ảnh hướng dẫn: "4 hột xúc xắc trùng nhau và trùng với điểm xúc xắc tượng trưng cho 6
  cửa cược thì hũ sẽ nổ", "Thưởng hũ = CƯỢC của bạn ở cửa nổ / TỔNG CƯỢC của cửa nổ × Số tiền hũ khi nổ" (`tut_xd.png`). Bản bắt: máy slot
  `jackpotResultRaw` 4 số cách `,` ("5,3,2,1"), `isJackpot`, `totalBetJackpotAmount` (0 khi không nổ), `Jws` — chưa bắt được ván nổ nào.
  Prod 2026-11-13 (gương `game.live_round`): ván 2586621 slot 3,3,3,3 kết quả 3 ⇒ `isJackpot` false (3 Trắng thua); ván 2586636 slot 1,1,1,1
  kết quả 1 ⇒ `isJackpot` true, hũ về mầm 10.000.000 (Lẻ thắng) ⇒ **Sunwin nổ khi 4 mặt trùng VÀ cửa của mặt đó thắng ván.**
- Client không có cửa Sấp Đôi (6 nút, `my_bet` 6 ô `VC:246`); `2` chỉ thắng Chẵn.

## 5. Đếm ngược và khoá cược

- Client đếm bằng số nguyên: `current_count_down = Math.round(timeBetCountdown)`, mỗi giây trừ 1 (tween `delay(1)`), khi
  `current_count_down <= stopBetSecond` đổi chữ thành "Ngưng đặt cược" (`VC:1291-1310`).
- Client tự chặn gửi cược khi `current_count_down <= stopBetSecond` ("Ngưng đặt cược!" `VC:898`, "Hết thời gian đặt cược!" `VC:918`).
- `stopBetSecond` chỉ đọc ở `1950` (`VC:1155`); `1955` không đổi nó.
- `timeBetCountdown = 0` ⇒ không đếm, chữ vẫn "THỜI GIAN ĐẶT CƯỢC" với `00`, mọi cược bị client chặn (`0 <= stopBetSecond`).
- Upstream gửi số nguyên (`BG`: 30, 25; `0` ở ảnh chụp ván đã kết).

## 6. Thứ client bỏ qua hoặc không bao giờ gửi

- `1962` SLOTMACHINE_RESULT và máy slot hũ: chỉ cảnh `data/scene/xd_live_slotmachine*.scene` (lớp `XocDiaLiveStreamController_SlotMachine`,
  không có trong `PF`), mở cho tài khoản tên chứa `dealer_sun_slot_display` / `dealer_sun_xd_jp_slot` (`lobby/…/r002/LobbyViewController.ts:1761-1766`).
  Nút "cầu Dealer", "chat Dealer" chỉ hiện cho tên chứa `dealer_sun` (`VC:339`, `CC:66`). Không tài khoản nào của ta có tên đó.
- REST `xd_livestream_domain` (`GCM:435-476`: top-user, round/…, bet, bets, tip): chỉ có định nghĩa, không ai gọi (grep `Client/assets`).
- `1966` (§2), `1965`, `1962`: client không gửi.

## 7. Video

- `authenLiveStream` (`VC:802-833`): `POST <api100>/gameapi/public/livestream/auth-stream {gameId: 306, platformId}` (trình duyệt: không
  `hash`) ⇒ `{status: 0, data: {streamName, token, provider}}`; `provider == "JStream"` ⇒ đọc `S_GAME_CONFIG.streamUrls.j_stream`; `500` ⇒ thử
  lại một lần (`api100` từ `endpoints.json`, `GCM:623-625`).
- Trang: `<trang hiện tại>` + (`xd_livestream_video_url` của `S_GAME_CONFIG` hoặc mặc định `internal/livestream_page/xocdialive_withautoplay_213_017d.html`)
  `?stream-name=&jwtoken=&platform=browser` (+ `&putButtonSoundInLeft=true`, `&isMuted=0|1`); bản không tiếng `xocdialive_nosound_213_017d.html`
  (`GCM:508-524`; `VC:747-794`). Client gọi trong trang: `setDealerName`, `turnOnBlackScreen`, `turnOffBlackScreen`, `soundOff`
  (`VC:59-70, 464-466, 768`); trang báo `xdlive_click_black_screen` (`VC:55-58`).
- 🔴 Vé video là phần lõi C3a.2 (`HUONG-DAN-VIET-GAME-LIVE.md` §2.7): làn không làm vé, không thêm `auth-stream`.

## 8. Ô bất di bất dịch

Chép đúng từng ký tự (CLAUDE.md §2), khai báo tường minh trong `XocDiaLiveWire`:
- zone `Livestream`, plugin `ShakeDiskLivestreamPlugin`;
- cửa `EVEN` `ODD` `RED_X4` `WHITE_X4` `RED_X3` `WHITE_X3`;
- `1950`: `maintain` `jackpotAmount` `sessionId` `dealerName` `coins` `startTime` `timeBetCountdown` `stopBetSecond` `bs` `b` `uC` `htr`
  (`resultRaw`, `sessionId`) — `eid`, `v`;
- `1955`: `jackpotAmount` `timeBetCountdown` `sid` `dealerName` `startTime`;
- `1956`: `dealerName` `wns` (`uid` `wm` `m`) `betTypeResult` `totalBetJackpotAmount` `Jws` (`uid` `wM`) `resultRaw` `id` `startTime`;
- `1952`: `bs` (`eid` `b`) `m`; `1957`: `bs` (`eid` `v`) `uC`; `1964`: `jackpotAmount` `msg` `m`; `1967`: `m`; lỗi `1`: `mgs`;
- `1954`: `items` (`sid` `et` `bs` `wm` `gS` `rs`) `count`; `1959`: `d`; `1960`: `t` `d` (`r` `dN` `m`); `1961`: `m` `ba` `dn`; `1963`: `items` `count`;
- lệnh lên: `b` `eid` `sid` `bs` `limit` `skip` `t` `m` `mgs`.
