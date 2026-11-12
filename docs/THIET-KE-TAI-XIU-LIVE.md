# Tài Xỉu Live (gid 305) — thiết kế làn trên lõi Live

Ngày: 2026-11-12 · Trạng thái: 🟢 HIỆN HÀNH — bản G0, **chờ chủ dự án duyệt** (câu hỏi Q-TXL1…Q-TXL10 ở §6). Thiết kế làn Tài Xỉu Live
(`game/live-taixiu`): luật thuần, plugin `TaiXiuLivestreamPlugin` trên vỏ Sunwin của lõi, kể ván, nối client, kiểm thử. Hợp đồng dây (mọi
khung kèm `file:dòng` client): `HOP-DONG-TAI-XIU-LIVE.md`. Lõi: `HUONG-DAN-VIET-GAME-LIVE.md`, `THIET-KE-LIVE.md`.

## Mục lục
0. Tóm tắt · 1. Phạm vi · 2. Lõi cấp gì, làn viết gì · 3. Luật thuần · 4. Giao thức và kể ván · 5. Nối client và video ·
6. Câu hỏi cho chủ dự án · 7. Nhu cầu ở lõi (`live-core-2`) · 8. Kế hoạch G1–G5 · 9. Tệp dùng chung · 10. Thuật ngữ mới

---

## 0. Tóm tắt

- **Hình Dealer và kết quả là của upstream, ván và tiền là của ta.** Worker ghi ván Dealer vào `game.live_round`. Người lái của lõi mở
  ván của ta, khoá trước giờ khoá Dealer 3 s, quyết toán theo `result_raw` đã lưu (lõi). Làn chỉ viết:
  - luật thuần `TaiXiuLiveRules`: 4 cửa Tài, Xỉu, Chẵn, Lẻ; thắng trả 19.800 phần vạn;
  - các lệnh của plugin trên zone `Livestream`;
  - người kể đẩy 1955 / 1956 / 1957 / 1964 / 1967;
  - nối client, kiểm thử.
- **Không migration**, không AK/RK mới, không công tắc mới, không đụng `game.live_*` hay sổ cái. Chỗ cắm: một dòng `LiveRulesCatalog`,
  một dòng `LiveGameCatalog`.
- **Bằng chứng giao thức:**
  - mã client (`HOP-DONG-TAI-XIU-LIVE.md`);
  - bản bắt gói WS Sunwin thật trong backup tool cũ, trích bằng bộ quét có che token, chỉ ghi khuôn khung (lead 12/11: không chép dòng thô).
    Upstream trả **0,98 ăn ròng cho cả bốn cửa** (`odds` của 1950/1955/1956), cược 35 s, biên `stopBetSecond` 3 s, `htr` 200 phiên.
- **Lõi `live-core-2` đã có** (tag `2cff2e6f`, 13/11; nhánh làn đã gộp): số người mỗi cửa, lịch sử cược trong game, giờ bắt đầu ván
  Dealer, 200 kết quả không bao giờ đúng 100, chỗ cắm người kể (§7). Chỉ còn video chờ lõi C3a.2.

## 1. Phạm vi

**Làn làm:**
- `Games.TaiXiu/Live/` — luật thuần, tái dùng `Dice` của họ (`Games.TaiXiu/Dice.cs`).
- `Platform.Protocol/TaiXiu/Live/` — tên trên dây và dựng khung.
- `Platform.GameHost/Games/TaiXiu/Live/` — game, lệnh, người kể, watcher.
- Bài kiểm: thuần, khung vàng, host đầu–cuối trên PG thật.
- e2e client thật cục bộ, `docs/HUONG-DAN-THU-TAI-XIU-LIVE.md`.

**Làn KHÔNG làm:**
- đường tiền: mở, khoá, lô cược, quyết toán, huỷ-hoàn — lõi;
- feed, video, relogin — lõi và game-live;
- cần gạt kết quả: kết quả là của Dealer (`THIET-KE-LIVE.md` D2);
- chat proxy (D6);
- tiền cho hũ hay máy xèng (D7);
- tip có tiền (Q6);
- công tắc;
- `backend/tools/live-monitor`, `deploy/live-monitor`.

## 2. Lõi cấp gì, làn viết gì

| Việc | Ai | Ở đâu |
|---|---|---|
| Ván Dealer, kết quả ghi một lần | lõi | `game.live_round`, `LiveRoundStore` |
| Ván của ta, lô cược, quyết toán, huỷ-hoàn, đối soát, nén, lịch sử hồ sơ (mã LT) | lõi | `LiveBetStore`, `LiveRoundDriver`, `LedgerReconciler.Live.cs`, `HistoryRounds.LiveAsync` |
| Đăng nhập `[1,"Livestream",…]`, từ chối `[2,true,R]`, ping, đá, xả, JSON + MessagePack | lõi | `SocketSession` (zone Livestream chạy trên máy zone Dual) |
| Bàn như host đọc (500 ms), bàn cược | lõi | `LiveTables`, `ILiveBetDesk` |
| `/ws/tx-live` + get-bid `tx_livestream_ws_url` | lõi | `RealtimeEndpoints.cs:25`, `ClientConfigEndpoints.cs:231` |
| Luật 305 | **làn** | `Games.TaiXiu/Live/TaiXiuLiveRules.cs` |
| Lệnh 1950–1966 của plugin, người kể, khung | **làn** | `Platform.GameHost/Games/TaiXiu/Live/`, `Platform.Protocol/TaiXiu/Live/` |

## 3. Luật thuần — `Games.TaiXiu.Live.TaiXiuLiveRules : ILiveRules`

### 3.1 Cửa

| Mã cửa (`live_bet.gate`) | `eid` trên dây | Chữ (lịch sử) | Thắng khi (đề xuất A của Q-TXL1) |
|---|---|---|---|
| 1 | `BIG` | Tài | tổng 3 viên > 10 |
| 2 | `SMALL` | Xỉu | tổng ≤ 10 |
| 3 | `EVEN` | Chẵn | tổng chẵn |
| 4 | `ODD` | Lẻ | tổng lẻ |

- Tên `eid` lấy từ client: `TaiXiuLiveStreamController.ts:644`, `getName()` của nút. Upstream dùng đúng bốn tên này trong `bs`, `odds`,
  `betTypeResult` (bắt gói).
- Tài / Xỉu là `Dice.Winner` của họ (`Dice.cs:23-27`: Tài khi tổng > 10, không có luật bộ ba). Client vẽ đúng như vậy:
  `TaiXiuLiveStreamController.ts:1389-1390` (Tài / Xỉu theo tổng, Chẵn / Lẻ theo tổng), `:1236` (cầu), `:630` (lịch sử).

### 3.2 `result_raw`

- Đúng 3 ký tự, mỗi ký tự là chữ số ASCII `1`–`6`, ví dụ `"345"` ⇒ [3, 4, 5], tổng 12. Nguồn: `THIET-KE-LIVE.md` §4.3, `SunwinResultParser.cs:33-48`,
  bắt gói (1956 `resultRaw`, `htr[].resultRaw`), dashboard sống 12/11.
- Mọi chuỗi khác (rỗng, 2 hay 4 ký tự, `0`, `7`, khoảng trắng, chữ số toàn chiều rộng…) ⇒ `Returns` trả `null` ⇒ lõi hoàn ván
  (`UnreadableResult`). Không cắt khoảng trắng, không đoán.

### 3.3 Trả

- Thắng: **19.800 phần vạn** (vốn + 0,98) — `odds[].rate = 0.98` cho cả bốn cửa trong mọi 1950/1955/1956 bắt được. Client không có bảng trả
  của riêng nó.
- Thua: 0.
- Bộ ba: Q-TXL1.

### 3.4 Giới hạn, cửa loại trừ, phế

- `LeastBet` 1.000 = phỉnh nhỏ nhất (`TaiXiuLiveStreamController.ts:253`). Client gửi đúng giá trị phỉnh (`:1077` → `TaiXiuLiveStreamNetwordHandler.ts:210-219`);
  đặt lại / x2 nhân tổng phỉnh với 1 hay 2 (`:1095-1111`).
- `StakeUnit` 1.000: mọi phỉnh là bội của 1.000.
- `MostPerGate`, `MostPerRound`: Q-TXL2. Phải `AreSound` — có bài thuần riêng (lõi ném lỗi mọi lô nếu không, `LiveBetAdmission.cs:102-105`).
- `ExclusiveGates`: Q-TXL3.
- `RakeBp` = 0 (chủ dự án chốt 2026-11-12).
- `GateWords`: "Tài", "Xỉu", "Chẵn", "Lẻ" — đúng chữ lịch sử trong game (`TaiXiuLiveStreamController.ts:644`).
- `ResultWords("345")` = `"3-4-5(Tài, Chẵn)"`, khuôn của Tài Xỉu thường (`HistoryRounds.cs:174`: `3-4-5(Tài)`). Chuỗi không đọc được ⇒ trả
  nguyên chuỗi.

### 3.5 Kiểm (G1)

- Cả 216 bộ có thứ tự × 4 cửa so với một bảng tính độc lập trong bài (tổng, chẵn lẻ). Với mỗi bộ có đúng một trong Tài / Xỉu và một
  trong Chẵn / Lẻ thắng (theo luật đã chốt ở Q-TXL1).
- Dạng lạ ⇒ `null`: một danh sách cố định.
- Mọi cửa trong `Gates` có giá trị trong mọi kết quả đọc được.
- `Limits.AreSound`, `GateWords` / `ResultWords`.
- Đột biến (mã tiền mới): 19.800 → 20.000; Tài khi tổng ≥ 10; đảo chẵn lẻ; nhận chữ số `0` / `7`; lật luật bộ ba — mỗi phép phải ĐỎ.

## 4. Giao thức và kể ván

### 4.1 Thành phần (`Platform.GameHost/Games/TaiXiu/Live/`, `Platform.Protocol/TaiXiu/Live/`)

| Lớp | Việc |
|---|---|
| `TaiXiuLiveGame : IDualGame` | gid 305, plugin `TaiXiuLivestreamPlugin`, các lệnh §4.2; một dòng trong `LiveGameCatalog.SunwinGames` |
| `TaiXiuLiveNarrator` | một mỗi host: chờ `ILiveBetDesk.WaitForChangeAsync(305, v)`, so hai lần đọc ⇒ khoảnh khắc ⇒ khung, đưa vào watcher |
| `TaiXiuLiveNarration` (thuần) | từ lần đọc trước / sau + đồng hồ ⇒ danh sách khoảnh khắc (ván mới, tổng đổi, kết quả, huỷ-hoàn); bài thuần không cần host |
| `TaiXiuLiveWatcher : IZoneWatch` | một mỗi zone đã 1950: chờ đến lượt của vòng việc, nhớ đã kể tới đâu, tụt lại thì nhận ảnh chụp 1950 (khuôn `BauCuaLocThuWatcher`) |
| `TaiXiuLiveWire`, `TaiXiuLiveFrames` | tên ô, mã lệnh, `eid`, dựng khung `[5,{cmd,…,gid}]` qua `DualFrames.Extension` |

Đăng ký: MỘT dòng `LiveGameCatalog` (`live-core-2`):
`services => services.AddSingleton<IDualGame, TaiXiu.Live.TaiXiuLiveGame>().AddHostedService<TaiXiu.Live.TaiXiuLiveNarrator>()`.
Người kể là `BackgroundService` do host quản vòng đời.

### 4.2 Lệnh client gửi

| cmd | Tên client | Trả lời | Hàng / ngân sách |
|---|---|---|---|
| 1950 | SUBSCRIBE_INFO | ảnh chụp 1950 (§4.4); zone theo dõi game từ đây | Ordered; 3 lần, rồi 1 / 2 s — quá thì vẫn trả (lớp phủ chờ nó) |
| 1951 | UNSUBSCRIBE_INFO | không trả (client không làm gì, `:668`); bỏ theo dõi | Ordered |
| 1952 | BET `{b, eid, sid}` | sau COMMIT: 1952 `{bs:[{eid,b}], m}`; từ chối: ERROR (§4.8) | Ordered; mỗi NGƯỜI 10 lần, rồi 1 / 200 ms |
| 1953 | BET_MULTI `{bs:[{eid,b}], sid}` | như 1952: trọn hoặc không; trả bằng KHUNG 1952 (`onBetMulti(){}` rỗng, `:660`) | như 1952 |
| 1954 | GET_BET_HISTORY `{limit: 4, skip}` | trang lịch sử của người đó: `ILiveBetDesk.ReadPlayerRoundsAsync(305, người chơi, skip, limit ≤ 100, inPlayToo: false)`. Chỉ ván đã kết: client TX không có cách hiện ván đang chơi (`TaiXiuLiveStreamBetHistoryItemView.ts:59-74`); Tài Xỉu thường cũng thế (`HOP-DONG-TAI-XIU.md` §8) | Ordered; truy vấn mỗi người: 5 lần, rồi 1 / 250 ms |
| 1958 | CHAT `{mgs}` | theo Q-TXL7 (A: một dòng hệ thống cho người gửi) | Droppable; mỗi người 3 lần, rồi 1 / 2 s |
| 1959 | FETCH_CHAT_HISTORY | `{d: []}` (Q-TXL7 = A) | Droppable |
| 1960 | FETCH_TOP `{t}` | `{t, d: []}` (Q8 của lõi: rỗng ở v1) — phải trả, client đang hiện lớp chờ | Ordered |
| 1961 | SEND_TIP `{m, sid}` | ERROR, không động tiền (Q6 của lõi) | Ordered |
| 1963 | FETCH_JP_HISTORY `{limit: 5, skip}` | `{items: [], count: 0}` (không hũ tiền) — phải trả, lớp chờ | Ordered |
| 1965 | SESSION_ANALYTIC `{sid}` | theo Q-TXL9 | Ordered; như 1954 |

Client này không gửi 1966, và không gửi 1952 qua `sendRebet` (`HOP-DONG` §2).

Khuôn chi tiết từng khung: `HOP-DONG-TAI-XIU-LIVE.md` §2–§3.

### 4.3 Kể ván

Người kể đọc `LiveTableView` (ván Dealer mới nhất, ván ta mới nhất, tổng theo cửa, 200 kết quả). Mỗi lần phiên bản đổi:

| Khoảnh khắc | Khi | Khung |
|---|---|---|
| Ván mới | ván Dealer số mới, chưa có kết quả; gửi khi ván ta của phiên đó đã mở, hoặc 1 s sau khi thấy ván Dealer mà ván ta chưa có (ván mở muộn, công tắc đóng) | 1955 |
| Tổng đổi | tổng theo cửa / số người của ván ta đang mở đổi; tối đa 1 lần / 500 ms | 1957 |
| Kết quả | kết quả Dealer có VÀ ván ta của phiên đó đã kết (quyết toán / hoàn) hoặc không có. Quá 10 s mà ván ta chưa kết thì vẫn gửi; khi đó `wns` rỗng, số dư tự làm mới ở 1955 kế (`CallRefreshMoney`, `:540`) | 1956 — phần chung một lần; `wns` / `m` riêng từng người |
| Ván ta huỷ-hoàn | ván ta sang Voided | 1964 chỉ cho người có cược trong ván đó: câu "Phiên #… đã bị huỷ…", `m` = số dư |
| Số người xem đổi | Q-TXL5 | 1967 |

- **Chỉ kể điều DB đã giữ.** `wns`, `m` đọc sau khi ván đã quyết toán; số dư qua `BalanceReader` — báo sau COMMIT, CLAUDE.md quy tắc 19.
- **Góc nhìn người chơi:** `wns` chỉ mang dòng của chính người nhận. Client chỉ đọc dòng có `uid` của nó (`:574-580`), nên không gửi tiền
  thắng của người khác.
- **Quy ước tiền trên dây** (chung với làn 306; bắt gói không có khung nào có tiền của người chơi):
  - `wm` của 1956 = tiền về GỒM vốn (client hiện "+Σwm");
  - `wm` của 1954 = ròng có dấu: client in `+` / `−` rồi trị tuyệt đối, `TaiXiuLiveStreamBetHistoryItemView.ts:74`;
  - `m` = số dư ví chính.

### 4.4 Ảnh chụp 1950 (vào bàn, vào lại giữa ván)

- **Phiên:** `sessionId`, `dealerName`, `startTime` = `view.Table.Dealer.OpensAt`.
- **Đếm ngược:** `timeBetCountdown` (§4.5; 0 khi đã khoá hay đã có kết quả), `stopBetSecond`.
- **Tiền trên bàn:**
  - `bs` 4 dòng `{eid, v, uC}`: `v` = `view.Table.Totals`, `uC` = `view.Table.PlayersByGate` — chỉ người chơi ta (Q9 của lõi = a);
  - `b`: cược của chính người đó, dòng `{eid, v}` — tên ô KHÁC 1952 (`:1151-1157` đọc `v`; 1952 đọc `b`, `:1135-1141`).
- **Lịch sử:** `htr` = `view.Results` đảo lại cho cũ → mới, gửi NGUYÊN (lõi giữ 200, không bao giờ đúng 100: đúng 100 làm client sập,
  `:1199`). Mỗi dòng `{resultRaw, sessionId, st}`, `st` = `LiveResult.OpensAt`.
- **Khác:**
  - `coins` = đúng 13 phỉnh mặc định của client. Client chỉ nhận danh sách ≥ 13 (`:1182-1184`), mà upstream gửi 9 nên bị bỏ.
  - `jackpotAmount`: Q-TXL6.
  - `maintain`: Q-TXL10.

Vào lại giữa ván ⇒ cùng ảnh chụp: đếm ngược còn lại, cược của mình, tổng bàn, lịch sử. Không cần nhánh riêng.

### 4.5 Đếm ngược và khoá

- `timeBetCountdown` = ⌊(giờ khoá Dealer − bây giờ) / 1 s⌋, không âm. Giờ khoá Dealer là `LEAST(bet_close_at, first_seen_at + time_bet)`
  của lõi (`dealer_closes_at` của ván ta), nên số trên client khớp đồng hồ của Dealer. Upstream cũng gửi số nguyên (bắt gói).
- `stopBetSecond` = ⌈`dealer_closes_at` − `closes_at`⌉ của ván ta = biên khoá (mặc định 3 s, `Live:Betting:CloseMargin`).
- Client làm tròn (`Math.round`, `:1257`), đếm bằng tween 1 s, chặn cược khi số ≤ `stopBetSecond` (`:1077`, `:1097`, `:1266`). Lấy
  ⌊⌋ thì client đi trước 0–1 s nên chặn đúng hoặc sớm hơn lúc lõi khoá. Tween có thể trễ nhẹ (~1 khung hình mỗi giây): Q-TXL4.
- Lệnh vẫn tới sau giờ khoá ⇒ lõi từ chối (`RoundClosed`) ⇒ ERROR "Đã hết thời gian đặt cược." Ván đã khoá thì client không gửi.

### 4.6 Một lệnh cược

1. Đọc `b` (số nguyên ≥ 1, ≤ 2^53 − 1), `eid` (một trong bốn tên), `sid` (số nguyên). Sai ⇒ ERROR "Cược không hợp lệ", câu client tự giấu
   (`:705`) — client đúng không gửi được.
2. `sid` khác phiên của ván ta đang mở (theo lần đọc gần nhất) ⇒ "Đã hết thời gian đặt cược." Không có ván ta đang mở ⇒ cùng câu.
3. `ILiveBetDesk.BetAsync(305, người chơi, login, [(cửa, b)])` ⇒ `LiveDeskAnswer`:
   - `Taken` / `AlreadyTaken` ⇒ 1952 `{bs, m}`:
     - `bs` = những cửa người đó đang giữ (> 0), theo thứ tự cửa. Client gán `isPlaying` theo dòng CUỐI (`:1141`), nên không gửi dòng 0;
     - `m` = `Balance` của câu trả lời, vắng thì `BalanceReader`.
   - `Refused` ⇒ ERROR theo lý do (§4.8).
   - Bận ⇒ "Hệ thống đang bận, vui lòng thử lại."
   - `MayBeTaken` (không ai biết) ⇒ không nói gì ngay. Watcher đánh dấu "nợ sự thật": lượt sau (lần đọc bàn kế, ≤ 1 s) đọc
     `StandingAsync` + số dư rồi gửi 1952 đúng DB. Không nói "thua", không gửi lại bằng khoá mới (`HUONG-DAN-VIET-GAME-LIVE.md` §2.4).

### 4.7 Watcher tụt lại

Khuôn `BauCuaLocThuWatcher`: quá 32 khung chờ, lượt không vào được hàng, hay một khoảnh khắc chờ quá hạn ⇒ lượt sau là ảnh chụp 1950
thay cho các khung chờ. Không bao giờ đóng socket vì chuyện đó.

### 4.8 Câu chữ (ERROR, `{cmd: 1, mgs}`)

| Khi | Câu |
|---|---|
| `RoundClosed`, không có ván mở, `sid` lỗi thời | Đã hết thời gian đặt cược. |
| `InsufficientFunds` | Số dư không đủ. |
| `BelowLeast`, `NotAUnit` | Mức cược tối thiểu là 1.000. |
| `OverGateLimit`, `OverRoundLimit` | Vượt mức cược tối đa. (chỉ khi Q-TXL2 = B) |
| `ExclusiveGate` | Mỗi phiên chỉ được đặt một cửa Tài hoặc Xỉu, Chẵn hoặc Lẻ. (chỉ khi Q-TXL3 = B) |
| `SessionEnded` | Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại. |
| quá ngân sách lệnh | Thao tác quá nhanh, vui lòng thử lại. |
| bận | Hệ thống đang bận, vui lòng thử lại. |
| `Malformed`, `UnknownGate`, khung sai | Cược không hợp lệ (client giấu) |
| tip | theo Q-TXL8 |

Câu chữ của họ Tài Xỉu: `HOP-DONG-TAI-XIU.md` §7. Client tự chặn trước bằng câu của nó: "Ngưng đặt cược!", "Không đủ tiền để cược!",
"Hết thời gian đặt cược!", "Số dư của bạn không đủ!" (`:1077`, `:1097`, `:1110`, `:743`).

## 5. Nối client và video

- **Socket:** get-bid `livestreamConfigs.tx_livestream_ws_url` = `wss://<origin>/ws/tx-live`, lõi đã có (`ClientConfigEndpoints.cs:231`).
  Khoá `ws_tx_live` của `endpoints.json` để `""`: nó chỉ là dự phòng, khoá backend luôn thắng (`_ghi_chu_c2`).
- **Vá client:** dự kiến KHÔNG cần — đường, khoá, mã lệnh đều đúng nguyên bản. Cần thì xin lead số vá từ #35, nhánh `live-taixiu/client`.
- **Video (lõi C3a.2, chưa có):** client gọi `POST <api100>/gameapi/public/livestream/auth-stream {gameId:305, platformId}`, rồi nạp
  `internal/livestream_page/taixiulive_withautoplay_213_017d.html` (`:983-1014`, `:935-956`).
  - Làn không làm vé, không thêm trang player.
  - Trước khi lõi có, game chạy không video. G3 kiểm là không sập.
  - Khi lõi xong, chứng minh Dealer phát trong client thật trên tên miền ta.
- **Công tắc 305** (lõi, ĐÓNG): G4 kiểm đóng thì không mở được ván nào, mở thì chạy. Lead mở trên prod khi chủ dự án duyệt.

## 6. Câu hỏi cho chủ dự án

| # | Câu hỏi | Đề xuất (in đậm) và đánh đổi |
|---|---|---|
| Q-TXL1 | Bộ ba (111…666) | **A: không có luật bộ ba**: như Tài Xỉu thường (`Dice.cs:23-27`); client không phân biệt bộ ba ở đâu (`:1236`, `:1389-1390`, `:630`). B: bộ ba ⇒ Tài và Xỉu cùng thua (luật Sicbo), Chẵn / Lẻ vẫn theo tổng. C: bộ ba ⇒ cả bốn cửa thua. Bắt gói không có kết quả bộ ba kèm `betTypeResult` (dòng `htr` không mang nó). Kiểm lại bằng `bet_type_result` của ván bộ ba ngay khi worker giữ socket Sunwin (THIET-KE-LIVE §4.7 c); lệch thì đổi một dòng luật. |
| Q-TXL2 | Trần cược | **A: không trần ngoài số dư** (như Tài Xỉu thường, E4; `MostPerGate` = `MostPerRound` = 2^53 − 1). B: trần mỗi cửa 500 triệu (phỉnh lớn nhất), mỗi ván 2 tỷ. |
| Q-TXL3 | Cược hai cửa đối nhau cùng ván (Tài + Xỉu) | **A: cho**: client không chặn; không có cân cửa, tỷ lệ 0,98 nên không thành mẹo. B: cấm như Tài Xỉu thường. |
| Q-TXL4 | Đệm 1 s cho đếm ngược | **A: không đệm**: ⌊⌋ đã cho client đi trước 0–1 s. B: `stopBetSecond` = biên + 1: client ngưng sớm hơn lõi 1 s, không bao giờ bị từ chối ở giây cuối, người chơi mất 1 s. Hỏi chung một câu với Xóc Đĩa Live 306 để hai game giống nhau. |
| Q-TXL5 | "Số người online" (1967 `uC`, `:707-711`) | **A: số người chơi ta đang mở bàn 305 trên host** (Q9 = a của lõi). B: không gửi 1967 (nhãn giữ giá trị của prefab). |
| Q-TXL6 | Ô hũ trong game | Game chính không xin server gì về tiền ở phần hũ. Nó chỉ hiện `jackpotAmount` và chạy hoạt cảnh nổ hũ khi 1956 có `totalBetJackpotAmount > 0` (`HOP-DONG` §3.2, §3.5). Cảnh máy xèng (10305 / 11305) chỉ cho màn hình phòng quay của nhà cái (`HOP-DONG` §3.14). **A: hũ hiện 0, không bao giờ nổ**: thật, không tiền (D7). B: một số trang trí cố định; dễ đọc thành "hũ thật", và "số liệu hiển thị bịa" là lỗi hệ cũ (`HOP-DONG-TAI-XIU.md` §9). |
| Q-TXL7 | Chat (1958 / 1959 / 1966) | **A: đóng ở v1**: 1959 rỗng; 1958 được trả MỘT dòng hệ thống đỏ "Chat đang tạm đóng." cho đúng người gửi (cách client tự báo, `HOP-DONG` §3.9). Không proxy chat upstream (D6). B: chat nội bộ giữa người chơi ta (việc thêm sau). |
| Q-TXL8 | Câu chữ của tip (Q6 lõi: trả lỗi, không chuyển tiền) | **"Tính năng Tip đang tạm đóng."** |
| Q-TXL9 | Thống kê phiên (1965: xúc xắc + danh sách người cược Tài / Xỉu của một phiên, `HOP-DONG` §3.12) | **A: đầu popup + xúc xắc của phiên đó, hai danh sách rỗng**: lấy từ 200 kết quả lõi giữ; lật trang tới phiên ngoài số đó ⇒ `rs: null`, popup đứng yên. B: luôn `rs: null` (nút không mở gì). C: danh sách cược của người chơi ta có tên (cần một câu đọc mới ở lõi; để sau, cùng bàn ảo). |
| Q-TXL10 | Khung "bảo trì" (`maintain` của 1950, `m` của 1967) | **A: luôn `false`**. B: `true` khi công tắc 305 đóng (người đang ở trong game thấy bảo trì; cần đọc công tắc). |

Đã chốt ở lõi, không hỏi lại: phế 0 (Q4), xếp hạng rỗng ở v1 (Q8), tổng và số người chỉ của người chơi ta ở v1 (Q9 = a), tip trả
lỗi (Q6), không proxy chat (Q7), hũ chỉ hiển thị (D7).

## 7. Nhu cầu ở lõi — ĐÃ CÓ trong `live-core-2` (tag `2cff2e6f`, 13/11)

Lõi cấp đủ cả năm việc (`HUONG-DAN-VIET-GAME-LIVE.md` §2.2, §2.5); nhánh làn đã gộp tag. Bảng dưới giữ để truy vì sao cần.

| # | Cần | Vì sao (client) |
|---|---|---|
| 1 | Số người chơi ta mỗi cửa của ván (`Players`) trong `LiveTableRead` | `bs[].uC` của 1950 / 1957 (`:1160-1171`, `:527-538`) — xin chung với 306 |
| 2 | Đọc lịch sử cược trong game của một người (`ReadPlayerRoundsAsync`) | 1954 (`:622-653`) — xin chung với 306; lịch sử hồ sơ của lõi không phải popup này |
| 3 | `LiveTables.ResultsKept` 100 → 200, sửa chữ "htr ≥ 100" thành "≥ 101" | đúng 100 dòng ⇒ `d[-1]` ⇒ TypeError (`:1199`); upstream gửi 200 |
| 4 | Giờ bắt đầu ván Dealer (`bet_open_at`) trong `LiveDealerRound` và `LiveResult` | `startTime` của 1950 / 1955 / 1956, `htr[].st` (`:560-562`, `:606-608`, `:1185-1187`, `:1206`); `result_at` của dòng `htr` đắp bù là giờ feed ghi (`SunwinFeedClient.cs:405-410`) |
| 5 | Chỗ cắm cho người kể của làn (dịch vụ chạy nền) | `LiveGameCatalog` chỉ nhận `Func<IServiceProvider, IDualGame>` (`LiveGameCatalog.cs:13-17`); lead nghiêng (a) mỗi dòng đăng ký được dịch vụ |

Làn không vá lõi. Tên đã có ở lõi:
- `view.Table.Players` / `PlayersByGate`;
- `ILiveBetDesk.ReadPlayerRoundsAsync` ⇒ `LivePlayerRounds`;
- `LiveDealerRound.OpensAt` / `LiveResult.OpensAt`;
- `LiveTables.ResultsKept` = 200;
- `LiveGameCatalog`: `Action<IServiceCollection>`.

## 8. Kế hoạch G1–G5

Mỗi bước: ghi `NHAT-KY.md`, commit tiếng Anh, chỉ chạy lớp test của bước, tuần tự (`-parallel none`), đòi `Total > 0`.

1. **G1 — luật thuần** (không chờ lõi). `TaiXiuLiveRules` + `TaiXiuLiveRulesTests` (Games.TaiXiu.Tests) + dòng `LiveRulesCatalog`.
   → verify: 216 × 4 khớp bảng độc lập; dạng lạ ⇒ `null`; `AreSound`; lớp test `Total > 0` xanh.
   + đột biến: 5 phép ở §3.5, mỗi phép ĐỎ, khôi phục, so sha256.
2. **G2 — giao thức + kể ván** (lõi `live-core-2` đã có). Game, lệnh, người kể, watcher, khung.
   → verify:
   - bài khung vàng: mỗi khung đúng từng ký tự tên ô, dẫn `file:dòng`;
   - bài thuần `TaiXiuLiveNarration`: chuỗi lần đọc ⇒ khoảnh khắc;
   - bài host thật + PG thật + `LiveFakeFeed`, cả JSON lẫn MessagePack: 1950 có ≥ 101 `htr` ⇒ 1955 ⇒ 1952 ⇒ 1957 ⇒ khoá ⇒ 1956 với
     `wns` / `m` đúng từng xu ⇒ 1953 ⇒ từ chối ⇒ vào lại giữa ván (1950 mang `b`) ⇒ ván huỷ-hoàn ⇒ 1964;
   - đối soát `Livestream*` sạch sau đó.
   + đột biến (≤ 7):
     - đổi `timeBetCountdown` ⇒ `timeBetCountDown` ⇒ bài vàng ĐỎ;
     - ⌊⌋ ⇒ làm tròn ⇒ bài đếm ngược ĐỎ;
     - gửi `wns` của người khác ⇒ bài góc nhìn ĐỎ;
     - 1956 trước khi ván ta kết ⇒ bài sau COMMIT ĐỎ;
     - nhận cược khi `sid` lỗi thời ⇒ ĐỎ;
     - `MayBeTaken` nói "bị từ chối" ⇒ ĐỎ;
     - `bs` của 1952 gửi dòng 0 ở cuối ⇒ bài `isPlaying` ĐỎ.
3. **G3 — nối client + video.** get-bid có `tx_livestream_ws_url`; client thật nối `/ws/tx-live`, đăng nhập, 1950.
   → verify: không lỗi console nào của bundle khi auth-stream còn 404. Khi lõi C3a.2 xong: Dealer phát trong client thật trên tên miền
   ta (ảnh chụp, phần tử video đang chạy).
4. **G4 — e2e client thật cục bộ** (`e2e/taixiulive-local.mjs` + `taixiulive-flow.mjs`, khuôn `xihoanggia-local.mjs`): DB riêng, API +
   game host + worker thật, ván giả `live-fake-round 305`, ≥ 101 kết quả mồi.
   → verify:
   - vào bàn; cược 2 cửa; "Ngưng đặt cược" đúng lúc lõi khoá; kết quả; trả thưởng;
   - số dư client = DB = sổ cái (tính lại từ xúc xắc);
   - vào lại giữa ván thấy đúng cược của mình;
   - ván huỷ-hoàn (`live-void`) ⇒ 1964 + số dư về đúng;
   - công tắc đóng thì không có ván.
   Kèm `docs/HUONG-DAN-THU-TAI-XIU-LIVE.md` cho chủ dự án thử trên prod.
5. **G5 — bàn giao.** Gộp `origin/main`, build cả solution, chạy lại lớp test của làn, đẩy `origin game/live-taixiu`, nhắn lead.
   Nội dung: commit, test, đột biến, tệp dùng chung, nhánh client (nếu có).

## 9. Tệp dùng chung sẽ chạm (chỉ THÊM)

- `LiveRulesCatalog.cs`: một dòng `[305] = new Games.TaiXiu.Live.TaiXiuLiveRules(),`.
- `LiveGameCatalog.cs`: một dòng (theo chỗ cắm của `live-core-2`).
- `CLAUDE.md`: bảng thuật ngữ.
- `docs/README.md`, `docs/NHAT-KY.md`.
- Không có dự án mới ⇒ không chạm `Platform.slnx`, `Dockerfile`, `DependencyRulesTests`. `GameRulesPurityTests` tự quét `Games.TaiXiu`.
- Không migration, không hàm definer.

## 10. Thuật ngữ mới (cho bảng cuối `CLAUDE.md`)

| Tiếng Việt | Trong mã |
|---|---|
| luật Tài Xỉu Live / cửa Tài · Xỉu · Chẵn · Lẻ (`eid` `BIG` · `SMALL` · `EVEN` · `ODD`) | `TaiXiuLiveRules` / `TaiXiuLiveGate` (`Tai` · `Xiu` · `Even` · `Odd`) |
| người kể / watcher / khoảnh khắc thuần của Tài Xỉu Live | `TaiXiuLiveNarrator` / `TaiXiuLiveWatcher` / `TaiXiuLiveNarration` |
| trạng thái bàn trong 1950 (đang cược · chờ kết quả · đã có kết quả) | `TaiXiuLivePhase` (`Betting` · `Resulting` · `Ended`) |
| nợ sự thật (cược không rõ kết cục: đọc lại DB ở lượt sau) | `StandingOwed` |
