# Tài Xỉu Live (gid 305) — thiết kế làn trên lõi Live

Ngày: 2026-11-13 · Trạng thái: 🟢 HIỆN HÀNH — **chủ dự án duyệt G0 2026-11-13** (đổi Q-TXL3, Q-TXL6, Q-TXL7, Q-TXL8; còn lại theo đề xuất;
§6). **Đợt 2** (chủ dự án thử prod 13/11, nhánh `game/live-taixiu-2` trên `live-core-6`): bot đông hơn Sunwin (§14), bảng xếp hạng ngày có
tên ảo (§15), thống kê phiên có cược (§4.9), nhãn hũ ở sảnh (lõi), lịch sử hũ thật của Sunwin (§11.1, lõi `live-core-7`), video iOS (lõi, vá #39) —
§6 Q-TXL9, Q-TXL11–Q-TXL14. Thiết kế làn Tài Xỉu Live (`game/live-taixiu`): luật thuần, plugin `TaiXiuLivestreamPlugin` trên vỏ Sunwin
của lõi, kể ván, hũ theo Sunwin, chat + bot chat, tip, nối client, kiểm thử. Hợp đồng dây (mọi khung kèm `file:dòng` client):
`HOP-DONG-TAI-XIU-LIVE.md`. Lõi: `HUONG-DAN-VIET-GAME-LIVE.md`, `THIET-KE-LIVE.md`.

## Mục lục
0. Tóm tắt · 1. Phạm vi · 2. Lõi cấp gì, làn viết gì · 3. Luật thuần · 4. Giao thức và kể ván · 5. Nối client và video ·
6. Quyết định của chủ dự án · 7. Nhu cầu ở lõi · 8. Kế hoạch · 9. Tệp dùng chung · 10. Thuật ngữ mới · 11. Hũ theo Sunwin ·
12. Chat và bot chat · 13. Tip · 14. Bàn ảo (bot cược ở bàn ta) · 15. Bảng xếp hạng ngày (1960 "BET")

---

## 0. Tóm tắt

- **Hình Dealer và kết quả là của upstream, ván và tiền là của ta.** Worker ghi ván Dealer vào `game.live_round`. Người lái của lõi mở
  ván của ta, khoá trước giờ khoá Dealer 3 s, quyết toán theo `result_raw` đã lưu (lõi). Làn viết:
  - luật thuần `TaiXiuLiveRules`: 4 cửa Tài, Xỉu, Chẵn, Lẻ; thắng trả 19.800 phần vạn; cấm Tài + Xỉu, cấm Chẵn + Lẻ cùng ván;
    luật nổ hũ của ảnh luật;
  - các lệnh của plugin trên zone `Livestream`, người kể;
  - chat của người chơi ta + bot chat;
  - bàn ảo (bot cược để hiện, không tiền);
  - nối client, kiểm thử.
- **Hai việc tiền mới, chủ dự án duyệt 13/11, LÕI làm:**
  - hũ theo Sunwin: nổ đúng ván Sunwin nổ, số hũ là số Sunwin, trọn hũ chia cho người thật + bot ở 2 cửa nổ;
  - tip có tiền về nhà cái.
  Lõi làm theo `HUONG-DAN-VIET-GAME-LIVE.md` §0 ("làn KHÔNG viết đường tiền"); đã gửi lead (§7).
- **Lõi `live-core-2` đã có** (tag `2cff2e6f`, nhánh làn đã gộp): số người mỗi cửa, lịch sử cược trong game, giờ bắt đầu ván Dealer,
  200 kết quả không bao giờ đúng 100, chỗ cắm người kể. Video chờ lõi C3a.2.
- **Bằng chứng giao thức:**
  - mã client;
  - ảnh luật của game (đọc được, §11);
  - bản bắt gói WS Sunwin thật trong backup tool cũ, trích bằng bộ quét có che token, chỉ ghi khuôn khung (lead 12/11). Upstream trả
    0,98 ăn ròng cho cả bốn cửa, cược 35 s, biên 3 s, `htr` 200 phiên.

## 1. Phạm vi

**Làn làm:**
- `Games.TaiXiu/Live/` — luật thuần (tái dùng `Dice` của họ).
- `Platform.Protocol/TaiXiu/Live/` — tên trên dây, dựng khung.
- `Platform.GameHost/Games/TaiXiu/Live/` — game, lệnh, người kể, watcher, bàn ảo, bot chat.
- Chat: dùng bảng chat của họ `game.chat_message` với gid 305 — không migration.
- Bài kiểm; e2e client thật cục bộ; `docs/huong-dan-thu/HUONG-DAN-THU-TAI-XIU-LIVE.md`.

**Làn KHÔNG làm:**
- đường tiền — gồm cả tiền hũ và tiền tip: lõi (§7);
- feed, video, relogin: lõi và game-live;
- cần gạt kết quả: kết quả là của Dealer (D2);
- chép chat upstream (§12);
- công tắc;
- `backend/tools/live-monitor`, `deploy/live-monitor`.

## 2. Lõi cấp gì, làn viết gì

| Việc | Ai | Ở đâu |
|---|---|---|
| Ván Dealer, kết quả + minislot ghi một lần | lõi | `game.live_round` (`result_raw`, `jackpot_raw`), `LiveRoundStore` |
| Ván của ta, lô cược, quyết toán, huỷ-hoàn, đối soát, nén, lịch sử hồ sơ (LT) | lõi | `LiveBetStore`, `LiveRoundDriver`, `LedgerReconciler.Live.cs`, `HistoryRounds.LiveAsync` |
| Đăng nhập, từ chối `[2,true,R]`, ping, đá, xả, JSON + MessagePack | lõi | `SocketSession` (zone Livestream trên máy zone Dual) |
| Bàn như host đọc (500 ms, 200 kết quả, số người), bàn cược, lịch sử cược | lõi | `LiveTables`, `ILiveBetDesk` |
| `/ws/tx-live` + get-bid `tx_livestream_ws_url` | lõi | `RealtimeEndpoints.cs:25`, `ClientConfigEndpoints.cs:231` |
| Tiền hũ, tiền tip, số hũ Sunwin trong feed | **lõi (mới, §7)** | — |
| Luật 305 (cửa, trả, loại trừ, luật nổ hũ) | **làn** | `Games.TaiXiu/Live/TaiXiuLiveRules.cs`, `TaiXiuLiveJackpot.cs` |
| Lệnh 1950–1965, người kể, khung, chat, bot chat, bàn ảo | **làn** | `Platform.GameHost/Games/TaiXiu/Live/`, `Platform.Protocol/TaiXiu/Live/` |

## 3. Luật thuần — `Games.TaiXiu.Live.TaiXiuLiveRules : ILiveRules`

### 3.1 Cửa

| Mã cửa (`live_bet.gate`) | `eid` trên dây | Chữ (lịch sử) | Thắng khi |
|---|---|---|---|
| 1 | `BIG` | Tài | tổng 3 viên > 10 |
| 2 | `SMALL` | Xỉu | tổng ≤ 10 |
| 3 | `EVEN` | Chẵn | tổng chẵn |
| 4 | `ODD` | Lẻ | tổng lẻ |

- Tên `eid` lấy từ client: `TaiXiuLiveStreamController.ts:644`, `entry_name` của 4 nút (`TaiXiuBetButton.ts:132-134`).
- Tài / Xỉu là `Dice.Winner` của họ (`Dice.cs:23-27`).
- **Bộ ba theo tổng như mọi kết quả.** Ảnh luật nói 1-1-1 nổ hũ "ở 2 cửa Xỉu và Lẻ" (`HOP-DONG` §5.1). Client vẽ đúng như vậy
  (`TaiXiuLiveStreamController.ts:1236`, `:1389-1390`, `:630`).

### 3.2 `result_raw`

- Đúng 3 ký tự `1`–`6` (`THIET-KE-LIVE.md` §4.3, `SunwinResultParser.cs:33-48`, bắt gói, dashboard).
- Chuỗi khác ⇒ `Returns` trả `null` ⇒ lõi hoàn ván. Không cắt khoảng trắng, không đoán.

### 3.3 Trả

Thắng **19.800 phần vạn** (vốn + 0,98: `odds[].rate` của mọi 1950 / 1955 / 1956 bắt được); thua 0.

### 3.4 Giới hạn, cửa loại trừ, phế

- `LeastBet` 1.000 (phỉnh nhỏ nhất, `TaiXiuLiveStreamController.ts:253`); `StakeUnit` 1.000.
- `MostPerGate` = `MostPerRound` = 2^53 − 1: không trần ngoài số dư (Q-TXL2 = A). Bài thuần `AreSound`.
- `ExclusiveGates` = `[[1, 2], [3, 4]]`: không cả Tài lẫn Xỉu, không cả Chẵn lẫn Lẻ trong một ván (Q-TXL3, chủ dự án 13/11).
  - Lõi kiểm trong giao dịch của lô (`LiveBetAdmission`).
  - Một lệnh 1953 đặt lại mang cả hai cửa của một cặp thì bị từ chối trọn. Ván trước không thể có cả hai, nên client đúng không gửi vậy.
- `RakeBp` = 0.
- `GateWords`: "Tài", "Xỉu", "Chẵn", "Lẻ".
- `ResultWords("345")` = `"3-4-5(Tài, Chẵn)"`: khuôn `HistoryRounds.cs:174`; chuỗi lạ ⇒ nguyên chuỗi.

### 3.5 Luật nổ hũ — `TaiXiuLiveJackpot` (thuần)

- `PoppingGates(resultRaw, jackpotRaw)`:
  - ⇒ hai cửa nổ (cửa Tài / Xỉu và cửa Chẵn / Lẻ thắng theo tổng) khi `jackpotRaw` là `"X,X"` và `resultRaw` là `"XXX"` cùng X (6 trường hợp
    của ảnh luật, `HOP-DONG` §5.1);
  - ⇒ rỗng với mọi trường hợp khác, kể cả khi thiếu `jackpotRaw`.
- Dạng `jackpot_raw`: `"a,b"` hai chữ số 1–6 (bắt gói: `"3,4"`, `"2,2"`). Dạng khác ⇒ không nổ, không đoán.
- Lõi gọi hàm này lúc quyết toán (§11). Hình dạng giao diện do lõi định.
- **Từ `live-core-8` (`6e705f3a`, 13/11): có nổ hay không là lời của CHÍNH Sunwin** (`is_jackpot` của 1956); luật làn chỉ nói CỬA NÀO nổ —
  cửa nổ là cửa thắng: Tài/Xỉu và Chẵn/Lẻ của tổng bộ ba. Lõi chỉ chia khi cả cờ của Sunwin lẫn luật làn cùng nói nổ; lệch ⇒ không chia
  (đóng khi hỏng).
- **Điều kiện "cửa thắng"** (lead hỏi 13/11, sau bằng chứng prod ở 306: 4 mặt slot trùng chưa đủ, Sunwin chỉ nổ khi cửa của mặt đó thắng):
  ở 305 điều kiện này nằm sẵn trong luật — bàn phải ra đúng bộ ba X-X-X, nên hai cửa nổ CHÍNH LÀ hai cửa bộ ba thắng. Bằng chứng: 10
  khung 1956 của 305 trong bản bắt Sunwin (bộ quét có che), `isJackpot` của Sunwin đều `false`, luật đoán đúng cả 10. Ván 2.292.621
  phân biệt luật với cách đọc lỏng hơn: minislot 2,2, bàn 1-1-6 — Xỉu và Chẵn, đúng hai cửa của 2-2-2, đều thắng — mà Sunwin KHÔNG nổ
  ⇒ "đôi minislot + cửa thắng" là sai, phải có bộ ba. Bài `The_rule_says_what_sunwins_own_flag_said_on_every_captured_round` (10 ván);
  đột biến M27 (đôi minislot + cửa của bộ ba thắng, không đòi bộ ba) đỏ đúng ván đó. Prod chưa có lần nổ 305 nào (`is_jackpot` 0/1.116
  ván, 13/11; luật kỳ vọng ~0,9 lần) ⇒ lần nổ thật đầu tiên: đối chiếu luật với cờ (bộ ba + minislot cùng mặt, và đúng hai cửa thắng).
- **Lệch giữa cờ và luật đều đóng im lặng** (không trả, không ghi lịch sử): Sunwin nổ mà luật không ra cửa nào (luật HẸP hơn Sunwin), hoặc
  luật nói nổ mà cờ không bật (luật RỘNG hơn — ca 306 trước `live-core-8`). Từ `live-core-9` (`09474257`) đối soát ra **thông báo** (không
  phải vi phạm) cho các ván 305/306 trong 7 ngày qua, chủ thể là số phiên Dealer: "narrower than Sunwin's" (cờ bật mà luật không ra cửa,
  hoặc thiếu chuỗi 1962) và "wider than Sunwin's" (luật ra cửa mà cờ tắt). Soi tay trên gương (chỉ đọc):
  - luật hẹp hơn: `SELECT l.session_id, l.result_raw, l.jackpot_raw FROM game.live_round AS l WHERE l.game_id = 305 AND l.is_jackpot AND
    NOT EXISTS (SELECT 1 FROM game.live_sunwin_pop AS s WHERE s.game_id = l.game_id AND s.session_id = l.session_id)` — có dòng nào ⇒ sửa
    luật theo bằng chứng đó;
  - luật rộng hơn: các phiên có `result_raw` là bộ ba X-X-X và `jackpot_raw` = `"X,X"` cùng X mà `is_jackpot` không bật.

### 3.6 Kiểm (G1)

- 216 bộ × 4 cửa so với bảng tính độc lập trong bài; mỗi bộ đúng một trong Tài / Xỉu và một trong Chẵn / Lẻ thắng.
- 216 bộ × 36 minislot cho luật nổ hũ: nổ đúng 6 cặp, đúng 2 cửa.
- Dạng lạ của cả hai chuỗi ⇒ `null` / không nổ.
- Mọi cửa có giá trị; `AreSound`; cửa loại trừ; chữ lịch sử.
- Đột biến (mã tiền mới), mỗi phép phải ĐỎ:
  - 19.800 → 20.000;
  - Tài khi tổng ≥ 10;
  - đảo chẵn lẻ;
  - nhận chữ số `0` / `7`;
  - bỏ một cặp loại trừ;
  - nổ khi minislot X-X nhưng bàn không phải X-X-X;
  - đổi một cửa nổ.

## 4. Giao thức và kể ván

### 4.1 Thành phần (`Platform.GameHost/Games/TaiXiu/Live/`, `Platform.Protocol/TaiXiu/Live/`)

| Lớp | Việc |
|---|---|
| `TaiXiuLiveGame : IDualGame` | gid 305, plugin `TaiXiuLivestreamPlugin`, các lệnh §4.2 |
| `TaiXiuLiveNarrator : BackgroundService` | một mỗi host: chờ `ILiveBetDesk.WaitForChangeAsync(305, v)`, so hai lần đọc ⇒ khoảnh khắc ⇒ khung, đưa vào watcher |
| `TaiXiuLiveNarration` (thuần) | lần đọc trước / sau + đồng hồ ⇒ khoảnh khắc (ván mới, tổng đổi, kết quả, nổ hũ, huỷ-hoàn); bài thuần không cần host |
| `TaiXiuLiveWatcher : IZoneWatch` | một mỗi zone đã 1950: đã kể tới đâu, tụt lại thì nhận ảnh chụp 1950 (khuôn `BauCuaLocThuWatcher`) |
| `TaiXiuLiveVirtualTable`, `TaiXiuLiveBotChatter` | bàn ảo (§14), bot chat (§12) |
| `TaiXiuLiveWire`, `TaiXiuLiveFrames` | tên ô, mã lệnh, `eid`, dựng khung `[5,{cmd,…,gid}]` qua `DualFrames.Extension` |

Đăng ký: MỘT dòng `LiveGameCatalog` (`live-core-2`):
`services => services.AddSingleton<IDualGame, TaiXiu.Live.TaiXiuLiveGame>().AddHostedService<TaiXiu.Live.TaiXiuLiveNarrator>()`,
và các dịch vụ của bàn ảo / bot chat trong cùng dòng.

### 4.2 Lệnh client gửi

| cmd | Tên client | Trả lời | Hàng / ngân sách |
|---|---|---|---|
| 1950 | SUBSCRIBE_INFO | ảnh chụp 1950 (§4.4); zone theo dõi game từ đây | Ordered; 3 lần, rồi 1 / 2 s — quá thì vẫn trả |
| 1951 | UNSUBSCRIBE_INFO | không trả (`:668`); bỏ theo dõi | Ordered |
| 1952 | BET `{b, eid, sid}` | sau COMMIT: 1952 `{bs:[{eid,b}], m}`; từ chối: ERROR (§4.8) | Ordered; mỗi NGƯỜI 10 lần, rồi 1 / 200 ms |
| 1953 | BET_MULTI `{bs:[{eid,b}], sid}` | như 1952, trọn hoặc không; trả bằng KHUNG 1952 (`onBetMulti(){}` rỗng, `:660`) | như 1952 |
| 1954 | GET_BET_HISTORY `{limit: 4, skip}` | `ILiveBetDesk.ReadPlayerRoundsAsync(305, người chơi, skip, limit ≤ 100, inPlayToo: false)`: chỉ ván đã kết, client không hiện được ván đang chơi (`TaiXiuLiveStreamBetHistoryItemView.ts:59-74`) | Ordered; mỗi người 5 lần, rồi 1 / 250 ms |
| 1958 | CHAT `{mgs}` | §12 | Droppable; mỗi người 3 lần, rồi 1 / 2 s |
| 1959 | FETCH_CHAT_HISTORY | §12: các dòng gần nhất, cũ → mới | Droppable |
| 1960 | FETCH_TOP `{t}` | `"TIP"`: §13; `"BET"`: bảng xếp hạng ngày, người thật (lõi `live-core-6`) + tên ảo (§15) — phải trả, lớp chờ | Ordered |
| 1961 | SEND_TIP `{m, sid}` | §13: sau COMMIT 1961 `{m, ba, dn}`; từ chối: ERROR | Ordered; mỗi người 3 lần, rồi 1 / 2 s |
| 1963 | FETCH_JP_HISTORY `{limit: 5, skip}` | §11: các lần nổ hũ — phải trả, lớp chờ | Ordered |
| 1965 | SESSION_ANALYTIC `{sid}` | §4.9: đầu popup + xúc xắc của phiên trong 200 kết quả lõi giữ, và mọi cược của ván ta trên phiên đó (người thật + khách ảo); phiên ngoài số đó ⇒ `rs: null` | Ordered |

Client này không gửi 1966, và không gửi 1952 qua `sendRebet` (`HOP-DONG` §2).

### 4.3 Kể ván

Người kể đọc `LiveTableView` (ván Dealer mới nhất, ván ta mới nhất, tổng + số người theo cửa, 200 kết quả). Mỗi lần phiên bản đổi:

| Khoảnh khắc | Khi | Khung |
|---|---|---|
| Ván mới | ván Dealer số mới, chưa có kết quả; gửi khi ván ta của phiên đó đã nhận cược, hoặc 3 s sau khi thấy ván Dealer mà ván ta chưa có (ván mở muộn, công tắc đóng; 3 s > một lượt người lái 1 s + một lần đọc bàn 500 ms). Đã gửi với đếm ngược 0 mà sau đó ván ta mới mở ⇒ gửi lại 1955 MỘT lần với đếm ngược thật: trước đó không ai cược được, nên `resetUI` không xoá gì (thấy khi soát kịch bản bài host: chờ 1 s ban đầu ngắn hơn đường mở ván) | 1955 |
| Tổng đổi | tổng / số người của ván ta đang mở đổi, hoặc bàn ảo hiện thêm cược (§14); tối đa 1 lần / 500 ms | 1957 |
| Kết quả | kết quả Dealer có VÀ ván ta của phiên đó đã kết (quyết toán / hoàn) hoặc không có. Quá 10 s mà ván ta chưa kết thì vẫn gửi; khi đó `wns` rỗng, số dư tự làm mới ở 1955 kế (`CallRefreshMoney`, `:540`) | 1956 — phần chung một lần; `wns` / `m` / phần hũ riêng từng người |
| Nổ hũ | ván nổ theo §3.5; phần hũ người thật đã trả (§11) | trong 1956: `totalBetJackpotAmount` > 0, `Jws` |
| Ván ta huỷ-hoàn | ván ta sang Voided | 1964 chỉ cho người có cược trong ván đó: câu "Phiên #… đã bị huỷ…", `m` = số dư |
| Số người xem đổi | số người chơi ta đang mở bàn 305 trên host (Q-TXL5 = A), cộng khán giả bàn ảo (§14) | 1967 |

- **Chỉ kể điều DB đã giữ.** `wns`, `m`, phần hũ đọc sau khi ván đã quyết toán; số dư qua `BalanceReader` — CLAUDE.md quy tắc 19.
- **Góc nhìn người chơi:** `wns` / `Jws` của khung riêng chỉ mang dòng của chính người nhận. Tên + phần hũ của mọi người được chia chỉ
  hiện ở lịch sử nổ hũ 1963, như hũ bản 2 (`THIET-KE-HU.md` §10).
- **Quy ước tiền trên dây** (chung với làn 306; bắt gói không có khung nào có tiền của người chơi):
  - `wm` của 1956 = tiền về GỒM vốn (client hiện "+Σwm");
  - `wm` của 1954 = ròng có dấu (`TaiXiuLiveStreamBetHistoryItemView.ts:74`);
  - `m` = số dư ví chính.

### 4.4 Ảnh chụp 1950 (vào bàn, vào lại giữa ván)

- **Phiên:** `sessionId`, `dealerName`, `startTime` = `view.Table.Dealer.OpensAt`.
- **Đếm ngược:** `timeBetCountdown` (§4.5; 0 khi đã khoá hay đã có kết quả), `stopBetSecond`.
- **Tiền trên bàn:**
  - `bs` 4 dòng `{eid, v, uC}`: `v` = tổng của người chơi ta (`view.Table.Totals`) + bàn ảo đã hiện; `uC` = `view.Table.PlayersByGate` +
    khách ảo đã hiện ở cửa đó;
  - `b`: cược của chính người đó, dòng `{eid, v}` — tên ô KHÁC 1952 (`:1151-1157` đọc `v`; 1952 đọc `b`, `:1135-1141`).
- **Lịch sử:** `htr` = `view.Results` đảo lại cho cũ → mới, gửi NGUYÊN (lõi giữ 200, không bao giờ đúng 100: đúng 100 làm client sập,
  `:1199`). Mỗi dòng `{resultRaw, sessionId, st}`, `st` = `LiveResult.OpensAt`.
- **Khác:**
  - `coins` = đúng 13 phỉnh mặc định (client chỉ nhận ≥ 13, `:1182-1184`; upstream gửi 9);
  - `jackpotAmount` = số hũ Sunwin của ván (§11);
  - `maintain` = `false` (Q-TXL10 = A).

Vào lại giữa ván ⇒ cùng ảnh chụp: đếm ngược còn lại, cược của mình, tổng bàn, lịch sử. Không cần nhánh riêng.

### 4.5 Đếm ngược và khoá

- `timeBetCountdown` = ⌊(giờ khoá Dealer − bây giờ) / 1 s⌋, không âm. Giờ khoá Dealer = `LEAST(bet_close_at, first_seen_at + time_bet)`
  của lõi; upstream cũng gửi số nguyên.
- `stopBetSecond` = ⌈`dealer_closes_at` − `closes_at`⌉ của ván ta = biên khoá (mặc định 3 s).
- Không đệm thêm (Q-TXL4 = A). Hỏi chung với Xóc Đĩa Live 306.
- Client làm tròn (`Math.round`, `:1257`), chặn cược khi số ≤ `stopBetSecond` (`:1077`, `:1097`, `:1266`). Lấy ⌊⌋ thì client đi trước 0–1 s.
- Lệnh vẫn tới sau giờ khoá ⇒ lõi từ chối (`RoundClosed`) ⇒ ERROR "Đã hết thời gian đặt cược."

### 4.6 Một lệnh cược

1. Đọc `b` (số nguyên ≥ 1, ≤ 2^53 − 1), `eid` (một trong bốn tên), `sid` (số nguyên). Sai ⇒ ERROR "Cược không hợp lệ", câu client tự giấu
   (`:705`).
2. `sid` khác phiên của ván ta đang mở, hoặc không có ván ta đang mở ⇒ "Đã hết thời gian đặt cược."
3. `ILiveBetDesk.BetAsync(305, người chơi, login, [(cửa, b)])` ⇒ `LiveDeskAnswer`:
   - `Taken` / `AlreadyTaken` ⇒ 1952 `{bs, m}`:
     - `bs` = cửa người đó đang giữ (> 0), theo thứ tự cửa: client lấy `isPlaying` theo dòng CUỐI (`:1141`);
     - `m` = `Balance` của câu trả lời, vắng thì `BalanceReader`.
   - `Refused` ⇒ ERROR theo lý do (§4.8).
   - Bận ⇒ "Hệ thống đang bận, vui lòng thử lại."
   - `MayBeTaken` ⇒ không nói gì ngay. Watcher "nợ sự thật": lượt sau (≤ 1 s) đọc `StandingAsync` + số dư rồi gửi 1952 đúng DB. Không nói
     "thua", không gửi lại bằng khoá mới.

### 4.7 Watcher tụt lại

Khuôn `BauCuaLocThuWatcher`: quá 32 khung chờ, lượt không vào được hàng, hay một khoảnh khắc chờ quá hạn ⇒ lượt sau là ảnh chụp 1950. Không
bao giờ đóng socket vì chuyện đó.

### 4.8 Câu chữ (ERROR, `{cmd: 1, mgs}`)

| Khi | Câu |
|---|---|
| `RoundClosed`, không có ván mở, `sid` lỗi thời | Đã hết thời gian đặt cược. |
| `InsufficientFunds` | Số dư không đủ. |
| `BelowLeast`, `NotAUnit` | Mức cược tối thiểu là 1.000. |
| `ExclusiveGate` | Mỗi phiên chỉ được đặt Tài hoặc Xỉu, Chẵn hoặc Lẻ. |
| `SessionEnded` | Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại. |
| quá ngân sách lệnh | Thao tác quá nhanh, vui lòng thử lại. |
| bận | Hệ thống đang bận, vui lòng thử lại. |
| `Malformed`, `UnknownGate`, khung sai | Cược không hợp lệ (client giấu) |
| tip | §13 |

`OverGateLimit` / `OverRoundLimit` không xảy ra: trần 2^53 − 1 = số dư tối đa.

### 4.9 Thống kê phiên (1965) — đợt 2

- Đầu popup: phiên có trong 200 kết quả bàn giữ và đọc được (`TaiXiuLiveNarration.ResultOf`); không có ⇒ `rs: null`, client không mở.
- Danh sách (`htr`, đúng 4, theo cửa Tài, Xỉu, Chẵn, Lẻ; client đặt Tài + Lẻ cột trái, Xỉu + Chẵn cột phải, 7 dòng một trang): mỗi mục
  `{m, dn, st}` — tiền, tên, giờ đặt (ms); mỗi cửa xếp theo giờ đặt.
  - Người thật: `ILiveBetDesk.ReadRoundBetsAsync(305, sid, 1.000)` (lõi `live-core-6`): mọi dòng `game.live_bet` của ván ta, theo thứ tự
    nhận, cả tài khoản thử, cả ván đã huỷ-hoàn (cược đã đặt thật). `null` (không có ván ta trên phiên, hoặc còn nhận cược) ⇒ không có ai.
  - Khách ảo: kế hoạch bàn ảo vẽ lại cho đúng ván đó (`TaiXiuLiveVirtualTable.ShownIn`: `ForRound(sid, ClosesAt − OpensAt, crowd lúc
    OpensAt)`, giờ = `OpensAt` + `PlacedMs`). Bàn hiện MỌI cược của kế hoạch (khách không có ví, §14) nên vẽ lại = đã hiện, ở mọi host,
    kể cả sau khởi động lại. Giờ mở và đóng ván lấy từ `LiveBetStore.ReadRoundOfSessionAsync`. Tối đa 500 cược khách mỗi cửa
    (`TaiXiuLiveNarration.MostGuestBetsShown`); người thật không cắt.
- DB lỗi ⇒ đầu popup với 4 danh sách rỗng. Hai lần đọc (cược, rồi giờ ván) mỗi lần hỏi; ngân sách `Queries` mỗi người.

## 5. Nối client và video

- **Socket:** get-bid `livestreamConfigs.tx_livestream_ws_url` = `wss://<origin>/ws/tx-live` (lõi, `ClientConfigEndpoints.cs:231`). Khoá
  `ws_tx_live` của `endpoints.json` để `""`: khoá backend luôn thắng.
- **Vá client:** dự kiến KHÔNG cần. Cần thì xin lead số vá từ #35, nhánh `live-taixiu/client`.
- **Video (lõi C3a.2, chưa có):** làn không làm vé, không thêm trang player. Trước khi lõi có, game chạy không video — G3 kiểm là không
  sập. Khi lõi xong, chứng minh Dealer phát trong client thật trên tên miền ta.
- **Công tắc 305** (lõi, ĐÓNG): G4 kiểm đóng thì không ván nào mở. Lead mở trên prod khi chủ dự án duyệt.

## 6. Quyết định của chủ dự án (2026-11-13)

| # | Câu hỏi | Chốt |
|---|---|---|
| Q-TXL1 | Bộ ba | **A — không có luật bộ ba**: theo tổng như mọi kết quả. Ảnh luật xác nhận (`HOP-DONG` §5) |
| Q-TXL2 | Trần cược | **A — không trần ngoài số dư** |
| Q-TXL3 | Cược hai cửa đối nhau cùng ván | **CẤM**: cả Tài + Xỉu VÀ Chẵn + Lẻ (chủ dự án đổi đề xuất) |
| Q-TXL4 | Đệm 1 s đếm ngược | **A — không đệm** |
| Q-TXL5 | Số người online (1967) | **A — người chơi ta đang mở bàn**, cộng khán giả bàn ảo (§14) |
| Q-TXL6 | Hũ | **Hũ theo Sunwin** (chủ dự án đổi đề xuất): nổ đúng ván Sunwin nổ (luật ảnh, §3.5); số hũ = số hũ thật của Sunwin; trọn số hũ chia cho người thật VÀ bot của bàn ta ở 2 cửa nổ theo tiền cược — "người ta chỉ nhận được phần nhỏ như một khách trong bàn" (§11) |
| Q-TXL7 | Chat | **Chat của ta + bot chat ảo** (chủ dự án đổi đề xuất). Lấy chat Sunwin nếu nhẹ; không thì thôi — làn đánh giá là không nhẹ, chưa lấy (§12) |
| Q-TXL8 | Tip | **Có làm**: tiền tip trừ ví người chơi, về nhà cái ta (chủ dự án đổi đề xuất; §13) |
| Q-TXL9 | Thống kê phiên | ~~A — đầu popup + xúc xắc, danh sách rỗng~~ → **đợt 2 (chủ thử 13/11): liệt kê mọi cược** — tiền, tên, giờ; người thật + khách ảo (§4.9) |
| Q-TXL10 | Khung bảo trì | **A — luôn `false`** |
| Q-TXL11 | Số bot (đợt 2) | **Đông hơn Sunwin** (chủ chọn trong hộp hỏi 13/11; Sunwin ~200 người lúc 04:00, ~340 lúc 14:00) — §14 |
| Q-TXL12 | Bảng xếp hạng ngày (đợt 2) | **Có tên ảo**: 20 tên đua mỗi ngày, người dẫn đầu cuối ngày 200–800 triệu; người thật hiện số thật — §15 |
| Q-TXL13 | Lịch sử hũ / xếp hạng nổ hũ (đợt 2) | **(b) Nổ thật Sunwin, xếp hạng có khách ảo**: lõi ghi mọi lần Sunwin nổ trên feed; lần nổ không chia ở bàn ta thì ngăn xếp hạng hiện khách ảo (tiền giả, chỉ hiển thị) — §11.1; 306 làm theo cùng |
| Q-TXL14 | Video (đợt 2) | Chủ thử trên iPhone/iPad: Apple không cho tự phát tiếng khi chưa chạm khung video ⇒ hiện icon loa "tắt" để chạm (vá client #39 của lõi) |

Đã chốt ở lõi, không hỏi lại: phế 0 (Q4), xếp hạng rỗng ở v1 (Q8) — đợt 2: lõi `live-core-6` có top thắng ngày (§15).

**Bàn của riêng ta (chủ dự án 13/11, áp cho cả 306, 305, 323):**
- Người, số người, tổng cược và chat trên bàn là CỦA TA: người chơi thật + bot (bàn ảo §14).
- Không lấy số Sunwin, không chép chat Sunwin. Lý do của chủ dự án: giống hệt Sunwin thì khách lớn của ta đặt tiền to sẽ lộ ngay
  (tổng Sunwin không nhúc nhích), còn cộng chung Sunwin + ta thì không hợp.
- Đổi Q9 = a của lõi (chỉ tiền người chơi ta ở v1) thành bàn ảo; lead chuyển cho 306, 323 và lõi.
- Số hũ và lúc nổ vẫn theo Sunwin (Q-TXL6); mẫu số khi chia là cược của bàn ta (thật + ảo).

## 7. Nhu cầu ở lõi

### 7.1 Đã có trong `live-core-2` (tag `2cff2e6f`, 13/11)

| # | Cần | Tên ở lõi |
|---|---|---|
| 1 | Số người chơi ta mỗi cửa | `view.Table.Players`, `PlayersByGate` |
| 2 | Lịch sử cược trong game (1954) | `ILiveBetDesk.ReadPlayerRoundsAsync` ⇒ `LivePlayerRounds` |
| 3 | 200 kết quả, không bao giờ đúng 100 (đúng 100 ⇒ client sập, `:1199`) | `LiveTables.ResultsKept` |
| 4 | Giờ bắt đầu ván Dealer cho `startTime`, `htr[].st` | `LiveDealerRound.OpensAt`, `LiveResult.OpensAt` |
| 5 | Chỗ cắm người kể | `LiveGameCatalog`: `Action<IServiceCollection>` |

### 7.2 Mới (chủ dự án 13/11) — đã gửi lead, chờ lõi định hình

| # | Cần | Vì sao |
|---|---|---|
| 6 | Feed ghi số hũ Sunwin mỗi ván: `jackpotAmount` (1955 lúc mở, 1956 lúc có kết quả), `totalBetJackpotAmount`, `isJackpot`; bàn đọc ra cho làn | §11: số hũ hiện = số Sunwin; trọn số hũ của ván nổ được chia — **ĐÃ CÓ** ở `live-core-4` |
| 7 | Lúc khoá ván ta: ghi cược khách ảo đã hiện theo cửa (tên + tiền) do làn đưa | §11: phần người thật = hũ × cược ÷ tổng cược (thật + ảo) ở 2 cửa nổ; tiền phải tính lại được từ DB (đối soát) — **ĐÃ CÓ** ở `live-core-4` (`f558f659`), làn đã cắm |
| 8 | Lúc quyết toán: nếu luật làn nói nổ (§3.5) ⇒ chia trọn hũ (khuôn `JackpotShares.Split`), trả phần người thật từ `HouseCapital` bằng một giao dịch sổ cái TRƯỚC giao dịch quyết toán ván (khuôn hũ bản 2, `THIET-KE-HU.md` §5–§6), ghi lần nổ + suất (cả ảo) cho 1956 / 1963; đối soát | §11 — **ĐÃ CÓ** ở `live-core-4` (`f558f659`), làn đã cắm |
| 9 | Tip: `TipAsync` (người chơi ⇒ nhà cái), một giao dịch sổ cái, khoá chống trùng do host sinh, trả lời sau COMMIT (số dư); ghi lại để hiện dòng TIP | §13 — **ĐÃ CÓ** ở `live-core-3` (`a10a9a98`, AK 74 / RK 33), làn đã dùng |

### 7.3 Đợt 2 (chủ dự án thử prod 13/11) — lead giao lõi `live-core-6`, dùng chung 306 / 323

| # | Cần | Tên ở lõi / trạng thái |
|---|---|---|
| A | Nhãn hũ ở sảnh: dòng `{gameId: 305, gameName: "305", betting: 0, balance}` trong `/api100/gameapi/public/jackpot/all` (client đọc MỘT lần lúc khởi động, `BEConfigLoaderView.ts:461-471`) | **ĐÃ CÓ** (`live-core-6`, `8c67bdf9`): tự có khi công tắc mở và feed đã ghi số 1955 — làn không làm gì |
| B | Mọi cược của một ván ta (tên, cửa, tiền, giờ) cho 1965 | **ĐÃ CÓ**: `ILiveBetDesk.ReadRoundBetsAsync` ⇒ `LiveRoundBets` / `LiveRoundBet`; làn đã cắm (§4.9) |
| C | Top thắng ròng ngày nghiệp vụ cho 1960 "BET" | **ĐÃ CÓ**: `ILiveBetDesk.ReadTopWinnersAsync` ⇒ `LiveWinner` (Σ về − cược ván đã quyết toán + suất hũ vào ví; bỏ tài khoản thử và kind 3); làn đã cắm (§15) |
| D | Mọi lần Sunwin nổ thấy trên feed (phiên, giờ, số hũ, `result_raw`, `jackpot_raw`), kể cả khi bàn ta không chạy ván đó | **ĐÃ CÓ** (`live-core-7`, `02453ae0`): `LiveJackpotStore.ReadSunwinPopsAsync` ⇒ `LiveSunwinPops` / `LiveSunwinPop` (`OpensAt`, `Ours`); làn đã cắm (§11.1) |
| E | Video iOS: icon loa "tắt" để chạm | Vá client #39 của lõi (Q-TXL14) |

Xóc Đĩa Live 306 có hũ và tip cùng khuôn; lead cho lõi làm chung (`live-core-3`: tip + chat — đã có, làn đã dùng; `live-core-4`: hũ — chờ). Chủ dự án 13/11 bỏ
tổng 1957 và chat 1958 của Sunwin (§6), nên lõi không cần đưa hai thứ đó. AK 74–75 / RK 33–34 lõi đang để dành (lead cấp).

## 8. Kế hoạch

Mỗi bước: ghi `NHAT-KY.md`, commit tiếng Anh, chỉ chạy lớp test của bước, tuần tự (`-parallel none`), đòi `Total > 0`.

1. **G1 — luật thuần** (làm ngay). `TaiXiuLiveRules` + `TaiXiuLiveJackpot` + bài thuần + dòng `LiveRulesCatalog`.
   → verify: §3.6 xanh, `Total > 0`.
   + đột biến: 7 phép §3.6, mỗi phép ĐỎ, khôi phục, so sha256.
2. **G2 — giao thức + kể ván + chat + bàn ảo** (lõi `live-core-2` đã đủ). Game, lệnh, người kể, watcher, khung, chat của ta, bot chat,
   bàn ảo.
   → verify:
   - bài khung vàng: đúng từng ký tự tên ô, dẫn `file:dòng`;
   - bài thuần `TaiXiuLiveNarration` và kế hoạch bàn ảo;
   - bài host thật + PG thật + `LiveFakeFeed`, cả JSON lẫn MessagePack: 1950 có 200 `htr` ⇒ 1955 ⇒ 1952 ⇒ 1957 (gồm bàn ảo) ⇒ khoá ⇒
     1956 với `wns` / `m` đúng từng xu ⇒ 1953 ⇒ từ chối, có `ExclusiveGate` ⇒ vào lại giữa ván ⇒ huỷ-hoàn ⇒ 1964 ⇒ chat 1958 / 1959;
   - đối soát `Livestream*` sạch.
   + đột biến (≤ 7):
     - đổi `timeBetCountdown` ⇒ bài vàng ĐỎ;
     - ⌊⌋ ⇒ làm tròn ⇒ bài đếm ngược ĐỎ;
     - gửi `wns` của người khác ⇒ ĐỎ;
     - 1956 trước khi ván ta kết ⇒ ĐỎ;
     - nhận cược khi `sid` lỗi thời ⇒ ĐỎ;
     - `MayBeTaken` nói "bị từ chối" ⇒ ĐỎ;
     - dòng 0 cuối `bs` của 1952 ⇒ ĐỎ.
3. **G2b — hũ + tip** (sau khi lõi làm §7.2):
   - khung 1950 / 1955 / 1964 `jackpotAmount`, 1956 `totalBetJackpotAmount` + `Jws`, 1963 lịch sử nổ hũ;
   - 1961 tip + dòng TIP trong chat;
   - làn đưa cược khách ảo lúc khoá cho lõi.
   → verify: bài host trên PG thật, ván giả nổ hũ (minislot `"4,4"` + `"444"`): phần người thật đúng từng xu, cộng mọi suất (thật + ảo) =
   trọn số hũ; tip trừ ví đúng, nhà cái nhận đúng; đối soát sạch.
4. **G3 — nối client + video.** get-bid có `tx_livestream_ws_url`; client thật nối, đăng nhập, 1950, không lỗi console khi auth-stream
   còn 404. Khi lõi C3a.2 xong: Dealer phát trong client thật trên tên miền ta.
5. **G4 — e2e client thật cục bộ** (`e2e/taixiulive-local.mjs` + `taixiulive-flow.mjs`, khuôn `xihoanggia-local.mjs`): DB riêng, API +
   game host + worker thật, ván giả `live-fake-round 305` (+ minislot nếu lõi thêm), ≥ 101 kết quả mồi.
   → verify:
   - vào bàn; cược; cửa loại trừ bị từ chối; khoá đúng lúc; kết quả; trả thưởng;
   - số dư client = DB = sổ cái;
   - vào lại giữa ván; huỷ-hoàn ⇒ 1964;
   - chat; tip; một ván nổ hũ;
   - công tắc đóng thì không có ván.
   Kèm `docs/huong-dan-thu/HUONG-DAN-THU-TAI-XIU-LIVE.md`.
6. **G5 — bàn giao.** Gộp `origin/main`, build cả solution, chạy lại lớp test của làn, đẩy `origin game/live-taixiu`, nhắn lead.

## 9. Tệp dùng chung sẽ chạm (chỉ THÊM)

- `LiveRulesCatalog.cs`, `LiveGameCatalog.cs`: mỗi tệp một dòng.
- `CLAUDE.md`: bảng thuật ngữ.
- `docs/README.md`, `docs/NHAT-KY.md`.
- Không dự án mới (không `Platform.slnx`, `Dockerfile`), không migration của làn (chat dùng `game.chat_message`), không hàm definer.

## 10. Thuật ngữ mới (cho bảng cuối `CLAUDE.md`)

| Tiếng Việt | Trong mã |
|---|---|
| luật Tài Xỉu Live / cửa Tài · Xỉu · Chẵn · Lẻ (`eid` `BIG` · `SMALL` · `EVEN` · `ODD`) | `TaiXiuLiveRules` / `TaiXiuLiveGate` (`Tai` · `Xiu` · `Even` · `Odd`) |
| luật nổ hũ Tài Xỉu Live (minislot X-X + bàn X-X-X ⇒ 2 cửa nổ) / kết quả minislot | `TaiXiuLiveJackpot.PoppingGates` / `jackpot_raw` (`jackpotResultRaw`) |
| người kể / watcher / khoảnh khắc thuần của Tài Xỉu Live | `TaiXiuLiveNarrator` / `TaiXiuLiveWatcher` / `TaiXiuLiveNarration` |
| bàn ảo / bot chat của Tài Xỉu Live | `TaiXiuLiveVirtualTable` / `TaiXiuLiveBotChatter` |
| nợ sự thật (cược không rõ kết cục: đọc lại DB ở lượt sau) | `StandingOwed` |

## 11. Hũ theo Sunwin (chủ dự án 13/11; lõi `live-core-4`, HUONG-DAN-VIET-GAME-LIVE.md §2.11)

- **Khi nổ:** đúng ván Sunwin nổ, theo luật ảnh (§3.5): minislot "X,X" + bàn "XXX" cùng X ⇒ hai cửa (Tài / Xỉu theo tổng + Chẵn / Lẻ).
  Feed ghi minislot (`jackpot_raw`) và kết quả, nên ván nổ tính từ chính dữ liệu Dealer — không RNG, không lệnh admin. Xác suất mỗi ván
  6 / (36 × 216) = 1 / 1.296. Làn cài `ILiveJackpotRules.PoppedGates` trên `TaiXiuLiveRules` (gọi `TaiXiuLiveJackpot.PoppingGates`):
  rỗng khi không nổ, null khi một chuỗi không phải của game (không chia gì trên một phỏng đoán). Thuần, test đủ 216 × 36 kết hợp.
- **Số hũ hiện:** số hũ thật của Sunwin — feed ghi số lúc ván mở (1955) vào `game.live_round`, bàn đưa ra ở
  `LiveDealerRound.JackpotAmount`. Hũ không phải tài khoản sổ cái của ta (khuôn hũ bản 2, `THIET-KE-HU.md` §2).
- **Chia khi nổ (lõi làm — làn không viết tiền hũ, không đụng `game.live_jackpot_*`):**
  - trọn số hũ của ván (số lúc mở) chia cho MỌI người cược hai cửa nổ ở bàn ta theo tiền cược ở hai cửa đó, `JackpotShares.Split` (tổng
    các suất đúng bằng hũ);
  - "người" gồm người chơi thật và khách ảo đã hiện tới giờ khoá: làn đăng ký `ILiveShownStakes` (`TaiXiuLiveShownStakes` ⇒
    `TaiXiuLiveVirtualTable.AtClose(sessionId)`), lõi gọi TRONG giao dịch khoá (chỉ đọc bộ nhớ). 🔴 Bàn chưa được kể tới lệnh cuối của
    kế hoạch, hoặc đang ở ván khác ⇒ null ⇒ lần nổ ván đó không trả ai (Q-J6, đóng khi hỏng); bàn ảo tắt ⇒ danh sách rỗng ⇒ người thật chia hết;
  - phần người thật: một giao dịch sổ cái, nhà cái nạp đúng số cần (F1, không trần), TRƯỚC quyết toán ván; phần khách chỉ hiển thị;
  - phanh (ghi lần nổ, không trả): ván ta huỷ-hoàn, số hũ không biết hoặc lúc mở / lúc kết quả khác nhau, khách "không biết", không ai ở
    cửa nổ, ký quỹ không đủ.
- **Hiển thị:**
  - 1950 `jackpotAmount` = số hũ của ván Dealer mới nhất (bỏ ô khi chưa biết — client giữ nhãn); 1955 / 1964 luôn là số (thiếu ⇒ "NaN"),
    0 khi chưa biết;
  - 1956: `totalBetJackpotAmount` = trọn số hũ khi lõi đã chia ở bàn ta (hoặc nổ mà không ai ở cửa nổ) ⇒ client chạy hoạt cảnh nổ hũ; 0 khi
    không nổ hoặc phanh giữ (`TaiXiuLiveNarration.PoppedAmount`); `Jws` = dòng của CHÍNH người nhận nếu ví có suất (popup "nổ hũ"),
    `wns` vẫn là tiền ván về; số dư `m` đọc sau quyết toán đã gồm phần hũ (lõi trả trước quyết toán). Upstream luôn gửi 0 ở ô này — ta
    không dựa vào nó (lõi);
  - 1963: `ReadPopsAsync(305, bỏ qua, ≤ 25, 25)` + tổng ⇒ mỗi lần nổ `{jackpotValue, T, jackpotResult, sid, wns: [{wm, dn, bA}]}` gồm mọi
    suất (người + khách); `jackpotResult` = 3 xúc xắc bàn + 2 mặt minislot (`"3,3,3,3,3"`): khung lịch sử vẽ 4–5 viên từ đó, không kiểm
    (`TaiXiuLiveStreamJackpotHistoryItemView.ts:86-97`).

### 11.1 Lịch sử hũ theo Sunwin (đợt 2, Q-TXL13 = (b)) — đã làm trên `live-core-7`

- Chủ thử 13/11: "Xếp hạng nổ hũ" rỗng. Đó là ngăn "Chi Tiết Nổ Hũ" (Hạng, Tên Tài Khoản, Tiền Thắng, Tiền Cược; 25 dòng) mở ra khi bấm
  một lần nổ trong Lịch sử hũ — rỗng vì bàn ta chưa nổ lần nào (luật §3.5: 1/1.296 ván; ván Sunwin ~58 s ⇒ ~1 lần / ngày).
- Lead đưa ba phương án, chủ chọn **(b) "Nổ thật Sunwin, xếp hạng có khách ảo"** (306 làm theo cùng):
  - lõi ghi MỌI lần Sunwin nổ thấy trên feed (phiên, giờ, số hũ, 5 viên), kể cả khi bàn ta không chạy ván đó (§7.3 D);
  - lần nổ bàn ta đã chia (lõi, `live-core-4`): ngăn xếp hạng là các suất thật (người + khách) như nay;
  - lần nổ bàn ta không chia: ngăn xếp hạng là khách ảo của đúng phiên đó — kế hoạch bàn ảo vẽ lại (§4.9), những khách ở hai cửa nổ, số
    hũ chia theo tiền cược như lõi chia — CHỈ HIỂN THỊ: không DB, không sổ cái, không bao giờ trộn vào `game.live_jackpot_pop`.
- **Đã làm** (lõi `live-core-7`, `02453ae0`: bảng `game.live_sunwin_pop` V430, người ghi `LiveSunwinPopRecorder` ở worker mỗi 15 s, nhận
  lần nổ bằng `PoppedGates` của luật làn, lấp cả các lần đã có trong gương): 1963 = `LiveJackpotStore.ReadSunwinPopsAsync(305, bỏ qua, ≤ 25,
  25)`, mới trước theo số phiên, `count` = tổng.
  - Mỗi mục (`TaiXiuLiveNarration.SunwinPopShown`): `jackpotValue` = số hũ Sunwin (1956, không có thì 1955; null ⇒ 0), `T` = lúc DB ghi
    kết quả, `jackpotResult` = 3 xúc xắc + 2 mặt minislot, `sid`.
  - `wns` khi `Ours` ≠ null (bàn ta có ván trên phiên đó): đúng các suất lõi ghi — kể cả lần bị phanh (huỷ-hoàn, thiếu số…): hiện như
    đã ghi (thường rỗng), KHÔNG bù khách ảo, vì bàn ta có ván mà không chia.
  - `wns` khi `Ours` = null: `TaiXiuLiveNarration.GuestShares` — kế hoạch bàn ảo của đúng phiên (`ShownIn`: đám đông lúc `OpensAt` của
    Dealer, không có thì `PoppedAt` − 58 s; cửa sổ 32 s = 35 s cược của Sunwin − biên 3 s), khách có cược ở các cửa nổ, chia số hũ theo
    tiền cược bằng chính `JackpotShares.Split` của lõi (sàn, phần lẻ cho số dư lớn nhất ⇒ cộng đúng số hũ), tối đa 25 dòng. Không số hũ,
    hoặc không khách ở cửa nổ, hoặc bàn ảo tắt ⇒ rỗng.
- 🔴 Suất khách ảo chỉ hiển thị: không DB, không sổ cái, không ghi vào `game.live_jackpot_pop` (bài host khẳng định bảng đó chỉ có lần bàn
  ta chia).
- Lệch có chủ ý: một lần nổ bàn ta không chạy có khách ảo trong ngăn xếp hạng, nhưng Thống kê phiên (1965) của phiên đó không có cược —
  bàn ta không có ván ở đó.

## 12. Chat và bot chat (chủ dự án 13/11)

- **Chat của ta = phòng chat chung của lõi** (`live-core-3`, HUONG-DAN-VIET-GAME-LIVE.md §2.7; trước đó làn giữ 50 dòng trong RAM host):
  - phòng `LivestreamChatRoom(305, null, TaiXiuLiveHosting.ChatRules)` đăng ký trong dòng `LiveGameCatalog`; luật của trang: 20.000 mới
    được chat (`TXCH:139`), dòng tối đa 150 ký tự — đúng ô nhập của client (`prefab_taixiulive.prefab:101111`, `_maxLength: 150`), không
    giới hạn độ dài từ. Lõi cố định phần còn lại: cắt khoảng trắng, một dòng hiện được, 3 dòng rồi 1 / 2 s mỗi người, số dư đọc từ sổ cái;
  - lõi giữ dòng của người chơi và dòng tip ở `game.live_chat` (7 ngày), mọi host như nhau — hai màu cùng chạy vẫn thấy chat của nhau;
  - 1958 `{mgs}` của vùng đang ở bàn ⇒ `ILivestreamChat.SayAsync`; được nhận thì lõi kể lại cho cả phòng (người viết cũng nhận: client chỉ
    hiện dòng server đẩy lại); từ chối: quá nhanh ⇒ dòng đỏ không `dn` "Bạn không thể spam chat", thiếu số dư ⇒ "Số dư của bạn phải trên
    20.000 để có thể chat" (đúng chữ client), DB không với tới ⇒ "Hệ thống đang bận…"; dòng client đúng không gửi được thì bỏ im lặng;
  - 1959 ⇒ `RecentAsync(305)`: 50 dòng mới nhất, cũ → mới (dòng người chơi + tip của lõi, dòng bot của host này);
  - người kể nghe phòng (`Listen(305, this)` — `TaiXiuLiveNarrator.Heard`) và đẩy 1958 cho mọi vùng của host; dòng tip đi `t: "TIP"` với
    `dN`, `tA` (`TXCH:83-89`), `mgs` vẫn là chuỗi (client bỏ dòng thiếu `mgs`).
  - 🔴 Khung chat Dealer chèn `dn` / `mgs` vào RichText không thoát ký tự (`TXLiveStreamChatItem.ts:106-110`), nên MỌI dòng kể (người, tip,
    bot) đổi `<` `>` thành `‹` `›` ở lớp khung của làn (`TaiXiuLiveNarration.ChatLineOf` / `ShownChat`; dòng lõi lưu không đổi) — giữ nghĩa
    ("<3" ⇒ "‹3"), thẻ không còn tác dụng.
  - Dòng chat đi "bên lề" (`TaiXiuLiveWatcher.OfferAside`): không mang số phiên bản. Nó được kể từ luồng bơm của phòng, nên nếu mang số
    phiên bản mới thì có thể đến trước khung kể ván đang bay và làm khung đó bị coi là đã hiện (bỏ mất 1955 / 1956), hoặc vượt số đã kể
    và làm mỗi lần lấy bảng (1950 ⇒ client tải lại video) lặp lại. Bảng (1950) bỏ dòng bên lề: sau mỗi 1950 client tự xin lại 1959
    (`TXC:1246`), dòng đã ở trong đó.
  - 1966 SUBCRIBE_CHAT: không client nào gửi (`subcribeChatBox` chỉ được định nghĩa, `TXLiveStreamChatController.ts:158`); 305 không đăng ký.
- **Bot chat** (`TaiXiuLiveBotChatter`, khuôn `SunRongBotChatter`; đợt 3 — chủ dự án 16/11 "giống người", lead giao trọn gói):
  - khách của bàn ảo (§14) nói như người: gọi cửa vừa cược ảo (chỉ khi ván Dealer đó còn là ván đang kể), phản ứng SAU khi 1956 đã kể
    xúc xắc. Bàn đông bao nhiêu thì một ván cũng chỉ khoảng 5 câu gọi cửa, 4 câu thắng, 3 câu thua: tỉ lệ mỗi khách tự co theo số khách;
  - **giờ giấc** (đồng hồ chat của lõi `ILiveChatClock.NowPart()`, `DayPart` giờ VN: khuya 0–5 · sáng 5–11 · trưa 11–13 · chiều 13–18 ·
    tối 18–24): câu chào theo buổi ("chào buổi sáng ae",
    "tối rồi vào kiếm tí"); câu hỏi ai còn thức ("ai còn thức ko", "thức ko") CHỈ ra lúc khuya — họ Tài Xỉu thêm tham số `lateNight`
    (mặc định `true`: bot Tài Xỉu thường giữ nguyên câu cũ);
  - **đọc cầu** (`TaiXiuLiveRoad`, từ 30 kết quả mới nhất đã kể; người kể đưa vào lúc báo 1956): bệt = 4 ván cùng bên trở lên ⇒ "bệt tài
    rồi", "theo bệt tài", "sắp đảo" (từ 5 ván); bệt ≥ 4 vừa gãy ⇒ "gãy cầu rồi"; 4 ván xen kẽ ⇒ "cầu 1-1". Cầu không có gì thì không nói gì
    về cầu — không bao giờ nói bệt khi chưa bệt. Nói sau kết quả 1,5–5 s, 55 % số ván có gì để nói;
  - **slang + câu với Dealer** (sandbox, chủ duyệt): bú, dcm, clmm, vợ ơi, xui điên, vãi, bu…; người cược Tài chê Xỉu ("có cl xỉu") — chỉ khi
    tầng khách dùng slang (`BotPersonas.SlangChance`), và không bao giờ cổ vũ cửa đối diện; câu xin Dealer đúng cửa mình đặt ("em ơi mở
    tài đi", "chị cho con tài phát"), câu vu vơ với Dealer ("tay to thế ní", "em xinh vãi", "chị ơi nương tay"). 🔴 Không câu nào có chữ
    "dealer" (chủ 16/11 đợt 5: nghe như bot) — chỉ xưng "em" / "chị";
  - **gọi Dealer bằng tên thật** (chủ 16/11 đợt 4): người kể đưa tên Dealer của ván mới nhất vào chatter mỗi lần nhìn bàn
    (`TaiXiuLiveBotChatter.SeeDealer(dealer.DealerName)`, cắt khoảng trắng; tên có chữ "dealer" như "Dealer 05" không phải tên người ⇒
    coi như không có tên, `TaiXiuLiveChatComposer.NameOf`). Biết tên thì 65 % câu với Dealer có tên (`NamedChance`): gọi
    "em {tên}" là chính (55 %, khách xưng "anh": "em Linh xinh quá"), "chị {tên}" thỉnh thoảng (25 %, khách xưng "em": "chị Linh cho em xin
    vía"), còn lại gọi tên trống ("Linh ơi lắc mạnh lên"); câu xin cửa có tên vẫn chỉ nêu cửa mình đặt ("Linh ơi mở tài đi", "chị Linh cho
    con tài phát"); 10 % câu thắng / thua nói với Dealer ("cảm ơn em Linh", "em Linh ác thế"). Không có tên (rỗng, toàn khoảng trắng,
    tên chung chung) ⇒ cùng kiểu câu "em" / "chị" không tên; tên làm câu quá 50 ký tự ⇒ câu không tên, không cắt. Đổi ca: câu mới theo tên mới;
  - **không rep nhau** (chủ 16/11 đợt 5: "người thật không ai chat kiểu @phuongnam68 …"): khách KHÔNG BAO GIỜ trả lời câu của khách khác,
    không có "@tên". Chỉ còn **nói thêm**: chính người vừa nói đôi khi nói thêm 5–10 s sau (gọi cửa 12 %, thắng / thua 15 %, vu vơ 8 %;
    "chắc ăn", "ván sau gỡ"…), một tầng; khi nào: `LiveBanter.ReplyAfter` của lõi, câu chữ của làn;
  - **tip ảo** (chủ 16/11 đợt 4 + 5: tăng mạnh, tràng tip, rồi còn nhiều hơn): khoảng mỗi `TaiXiuLive:Bots:TipEverySeconds` (mặc định 15,
    rút trong 0,8–1,2 lần ⇒ 12–18 s) một lượt tip của một khách ở bàn; mệnh giá theo tỉ trọng (`TaiXiuLiveBotChatter.Gifts`, mọi tầng khách
    như nhau): 1K 60 % · 5K 28 % · 10K 10 % · 50K 1,5 % · 100K 0,5 % (bỏ 500K, 1M); 35 % lượt là một **tràng** cùng mệnh giá (1K 80 %, 5K
    20 %) 2–6 lần, cách nhau 0,5–2 s. Tính ra ~8 dòng tip / phút, tip 1K ~74 % số dòng. 6 % khách vừa báo thắng tip ngay. Một lượt (hoặc
    tràng) một lúc. Tip đi **trần riêng** (24 tip/phút, dồn được 6 — một tràng trọn), KHÔNG ăn trần câu `ChatPerMinute`, và không chặn câu
    vu vơ; chat không bao giờ toàn tip (bài: mọi phút ≤ 30 tip, tip ít hơn câu);
    kể qua `ILivestreamChat.TellTip` (lõi `live-shared-1`: dòng tip trong RAM host, có trong 1959, KHÔNG DB, KHÔNG sổ cái); dòng tip không
    tên Dealer ⇒ hiện tên Dealer đang trực (`ChatLineOf(line, dealerNow)`);
  - **nhịp**: dày quanh kết quả (15 s sau 1956: câu vu vơ 2–5 s một lần, cộng phản ứng, cầu, câu nói thêm), thưa giữa ván (8–16 s); khi
    trần ngắn, câu nói thêm / cầu nói trước, rồi thắng thua, rồi gọi cửa, câu vu vơ cuối; một câu chờ lượt tối đa 6 s rồi bỏ;
  - kể qua phòng của lõi (`ILivestreamChat.Tell`): chỉ cho các vùng của host này, giữ trong RAM host (gộp vào 1959), không DB, không tiền;
  - trần `TaiXiuLive:Bots:ChatPerMinute` (mặc định 20 dòng / phút cả bàn, cụm tối đa 5);
  - chạy ở mọi host, kể cả khi chưa ai xem: vào bàn là thấy bàn đang nói (1959) — điều chủ dự án đòi ở Sun Rồng 10/11;
  - công tắc cấu hình (KHÔNG phải công tắc game): `TaiXiuLive:Bots:ChatEnabled`, cần bàn ảo bật.
- **Không chép chat Sunwin** — chủ dự án chốt 13/11 "dùng của riêng ta" cho cả ba game (§6). Trước đó làn đã đánh giá là không nhẹ:
  - feed của lõi phải giữ và chuyển khung 1958 (hiện bỏ) sang các host;
  - phải lọc nội dung người lạ;
  - một lỗi ở đường đó chạm socket Sunwin duy nhất của worker.

## 13. Tip (chủ dự án 13/11; lõi `live-core-3`, HUONG-DAN-VIET-GAME-LIVE.md §2.6)

- 1961 `{m, sid}`: `m` phải là một trong 8 quà của prefab (1.000 · 5.000 · 10.000 · 50.000 · 100.000 · 500.000 · 1.000.000 · 10.000.000,
  `TXLiveStream_TipItemView.ts:22-33`; nút "Tip Dealer 10k" ở sảnh là một trong số đó) — mức khác ⇒ ERROR im lặng (client đúng không gửi
  được). `sid` không cần: tip không gắn ván.
- Tiền: `ILiveBetDesk.TipAsync(305, phiên đăng nhập, m)` — MỘT giao dịch sổ cái: ví chính −m, tài khoản tip của nhà cái (AK 74) +m, tham
  chiếu RK 33, cùng giao dịch ghi dòng `game.live_tip` và dòng tip của phòng chat. Lõi kiểm dưới khoá: login còn sống, công tắc game mở,
  số dư đủ; trần 20.000.000 một tip.
- Trả lời CHỈ sau COMMIT:
  - `Taken` ⇒ 1961 `{m, ba, dn}`: `ba` = số dư ví chính sau tip, `dn` = tên Dealer của ván mới nhất (`TXC:690-696`: client toast "Bạn Đã
    Tip <dn> <m>" rồi đặt số dư);
  - `Refused`: thiếu tiền ⇒ "Số dư không đủ."; công tắc đóng ⇒ "Tính năng Tip đang tạm đóng."; hết phiên ⇒ lời hết phiên;
  - `Busy` ⇒ "Hệ thống đang bận…" (một tip khác của người đó đang bay, hoặc không gì được ghi);
  - 🔴 `Unknown` ⇒ KHÔNG trả lời gì: không nói "thất bại", không tự tip lại; số dư thật hiện ở khung kế mang số dư.
- Sau tip: lõi kể dòng tip cho cả phòng ⇒ 1958 `{t: "TIP", dn: <người tip>, dN: <Dealer>, tA: m}` (`TXCH:83-89`).
- Xếp hạng tip 1960 `t: "TIP"` ⇒ `ReadTopTippersAsync(305, 10)`: top người tip của ngày nghiệp vụ hôm nay, tài khoản thử không vào; mỗi
  dòng `{r, dN, m}` (`TaiXiuLiveStreamTipRankView.ts:37-47`). Bảng cược (`t: "BET"`) vẫn rỗng (Q8 của lõi).

## 14. Bàn ảo — bot cược ở bàn ta (chủ dự án 13/11: "dùng của riêng ta", §6)

- Khuôn bàn ảo của Sun Rồng (bàn không ghế; `TaiXiuLiveVirtualPlan`, `TaiXiuLiveVirtualTable`, `TaiXiuLiveCrowd`):
  - khách ảo mang tên đám đông (kind 3, `TaiXiuLiveCrowdStore` đọc mỗi 5 phút, câu SQL của Sicbo), KHÔNG cược thật, KHÔNG dòng DB,
    KHÔNG sổ cái, KHÔNG đọc số dư;
  - kế hoạch thuần theo số ván Dealer + id khách (`Random` có hạt giống: chỉ là hình), giống nhau trên mọi host. Đợt 2 (chủ 13/11: "đông
    hơn Sunwin"), theo số thật của Sunwin đo trên 347 giờ khung của nó: 90 % khách cược một ván; chỉ Tài hoặc Xỉu 79 %, một bên + Chẵn
    hoặc Lẻ 10 %, chỉ Chẵn hoặc Lẻ 11 % ⇒ ~80 % phòng vào Tài/Xỉu, ~19 % vào Chẵn/Lẻ (Sunwin: 84 + 82 người Tài/Xỉu, ~20 + 20 Chẵn/Lẻ
    trên phòng ~208) — 🔴 không khách nào giữ hai cửa đối nhau (luật Q-TXL3 của người chơi);
  - mỗi lệnh = một phỉnh của client bấm 1–3 lần, hai bảng phỉnh: Tài/Xỉu 1.000 … 20.000.000 (~590 nghìn một người một cửa; Sunwin ~550
    nghìn: 46 triệu / 84 người), Chẵn/Lẻ 1.000 … 10.000.000 (~210 nghìn; Sunwin ~185 nghìn: 3,7 triệu / 20); mọi lệnh trong 90 % đầu cửa
    sổ cược của ta, nghiêng về cuối như người;
  - **không ví** (đợt 2): bàn hiện MỌI lệnh của kế hoạch (trước đây khách mang 1–200 triệu và bỏ lệnh khi thiếu tiền) ⇒ kế hoạch vẽ lại
    = đúng thứ đã hiện, ở mọi host và sau khởi động lại (thống kê phiên §4.9, `ShownIn`);
  - 🔴 không biết kết quả: chỉ được báo ván của ta đã mở bao lâu; biết xúc xắc (`TaiXiuLiveRules.Returns`, cho câu chat "ăn rồi" /
    "toang") CHỈ khi 1956 đã kể xúc xắc; ván huỷ-hoàn ⇒ không kể gì. Phép kiểm `The_crowds_code_never_reads_a_result` đỏ khi mã bàn ảo
    (cả `TaiXiuLiveVirtualTop`) đọc ván Dealer, bàn hay kết quả.
- Hiện ở:
  - `bs[].v` / `uC` của 1950 / 1957 (tổng = thật + ảo; `uC` đếm người mỗi cửa, khách hai cửa đếm ở cả hai);
  - số người 1967 (người xem thật trên host + khách);
  - bot chat (§12);
  - suất hũ (§11, G2b): `ShownToTheClose` cho lần khoá biết khách đã hiện gì ở từng cửa — `null` khi bàn chưa được kể tới lệnh cuối của
    kế hoạch (người kể tụt lại), để lần khoá không chia phần của khách cho ví.
- Ngoại lệ duy nhất có dòng DB (G2b): lúc khoá, làn đưa lõi cược ảo đã hiện theo cửa (tên + tiền) để phần hũ người thật tính lại được từ DB
  (§7.2 mục 7).
- Số (đợt 2, chủ chọn "đông hơn Sunwin"; `deploy/compose.yml`): `Crowd:Uses:305` Seats 150 (khách quen, cả stint 20 phút) + Guests 500
  lúc cao điểm tối (15 phút mỗi lượt) + Racers 20 (§15). Đo trên 15.000 tên của prod
  (`TaiXiuLiveCrowdTests.The_sizes_hold_over_the_names_production_has`, 13/11):

  | Giờ | Phòng (ta) | Sunwin | Người mỗi cửa Tài/Xỉu | Tiền giữa mỗi cửa Tài/Xỉu | Người mỗi cửa Chẵn/Lẻ | Tiền giữa Chẵn/Lẻ |
  |---|---|---|---|---|---|---|
  | 04:00 | ~289 | ~200 | ~115 | ~69 triệu | ~27 | ~5,9 triệu |
  | 14:00 | ~509 | ~340 | ~204 | ~120 triệu | ~48 | ~10 triệu |
  | 21:30 | ~616 | (không đo) | ~248 | ~152 triệu | ~57 | ~12,8 triệu |

  Phần kho tên của mọi game ~0,44 ≤ 0,5 (`CrowdComposeTests`; 305 giữ ~817 tên). 305 đứng trước 306, 323, 400, 404, 407, 415, 420, 422,
  427, 501, 506, 507, 508 theo thứ tự `CrowdNames`: tên của các game đó dịch một lần lúc deploy mang các dòng này. `BotAudience` 305 ⇒ 100
  (đường cong ngày như Sun Rồng; khách theo giờ = Guests × độ đầy).
- Công tắc cấu hình (KHÔNG phải công tắc game): `TaiXiuLive:Bots:Enabled` (compose: `"true"`, như Sun Rồng). Công tắc game 305 đóng thì
  không ván nào của ta mở ⇒ không khách nào ngồi.

## 15. Bảng xếp hạng ngày (1960 "BET") — đợt 2

- Bảng "Xếp Hạng / Tên Tài Khoản / Tiền Thắng", 10 dòng (`TaiXiuLiveStreamBetRankView`, prefab 10 item; client đọc `r, dN, m`).
- Người thật: `ILiveBetDesk.ReadTopWinnersAsync(305, 10)` (lõi `live-core-6`): Σ(về − cược) các ván ta đã quyết toán trong ngày nghiệp vụ
  (Asia/Ho_Chi_Minh) + suất hũ vào ví; chỉ số dương; bỏ tài khoản thử và kind 3.
- Tên ảo (`TaiXiuLiveVirtualTop`, khuôn `SunRongVirtualTop`; chủ duyệt dải 13/11): 20 tên đua mỗi ngày (`Crowd:Uses:305:Racers`, không bao
  giờ là khách bàn ảo của ngày đó); `CrowdRace` — người dẫn đầu cuối ngày 200–800 triệu, người thứ k ≈ dẫn đầu × k^-0,7 (± 15 %), mỗi
  người một nhịp (0,6–1,6); tiền tăng theo phần ngày đã qua, có trọng số theo đường khách `BotAudience` 305, lắc ± 3 % theo phút, tròn
  nghìn.
- Ghép: người thật + tên ảo xếp chung theo tiền giảm dần (bằng tiền ⇒ theo id), lấy 10, `r` từ 1; người thật giữ đúng số thật. Một lần đọc
  dùng chung 10 s; DB lỗi hoặc quá ngân sách ⇒ bảng lần trước (hay rỗng).
- 🔴 Luật như Sicbo / Sun Rồng: số bịa CHỈ hiện trong 1960 — không vào chat, lịch sử, báo cáo hay DB. Công tắc cấu hình
  `TaiXiuLive:Bots:VirtualTopEnabled` (compose: `${TAIXIU_LIVE_VIRTUAL_TOP_ENABLED:-true}`; chỉ bật khi bàn ảo bật).
- 306 làm cùng khuôn (`XocDiaLiveVirtualTop`, salt riêng).
