# Thiết kế — ROULETTE C5 (gid 435) trên lõi Live

Ngày: 2026-11-18 · Trạng thái: 🟢 HIỆN HÀNH — G0 duyệt 2026-11-18 (theo đề xuất, RL1 = B Lightning); G1–G4 xong (G2f `live-core-11`, G2g `live-core-12`; vá client #53 phát hành trong `6af69d92d4d1023a`; e2e client thật 37/37 + 25/25); `live-core-13`: ngân sách tin của trang 60 + 10/giây (`RouletteLiveGame.MessageBudget`), e2e bấm liền xanh. **LIVE prod `bda2cfd2` 2026-11-18, 435 mở; L5 xong (§12).** Bản Live của họ Roulette
(CLAUDE.md §2, ngoại lệ bản Live): tiền đi lớp Live chung của lõi, kết quả là số bi Dealer quay. Hợp đồng dây: `HOP-DONG-ROULETTE-C5.md`.

## Mục lục

0. Tóm tắt · 1. Phạm vi và điều đã chốt · 2. Kiến trúc và tệp · 3. Luật · 4. Kể ván · 5. Lệnh · 6. Vào giữa ván, vào lại, ván hoàn ·
7. Bàn ảo, chat, tip ảo, top ảo, cài đặt bot · 8. Nối client (vá #53) và video · 9. Kiểm · 10. Plan G1–G5 · 11. Câu hỏi cho chủ dự án ·
12. Cần ở lõi / lead · 13. Tệp dùng chung · 14. Thuật ngữ mới

## 0. Tóm tắt

- **Client** là bundle `c5-roullet`, **nhân bản gần nguyên của Bầu Cua Live 323** (cùng cấu trúc `r000…r007`, cùng lớp mạng — vẫn còn
  `roomName = "C5BauCuaLive"`, NWH:73) ⇒ họ C5 **A**; khuôn chép chính là `Platform.GameHost/Games/BauCua/Live` (323), phần cửa có tham số
  chép cách `SicboLiveGates` (322).
- **Đây là Lightning Roulette.** Ảnh hướng dẫn thật của bundle (`sprites/BigAtlas/Tut.png`) in bảng trả: **cược đơn 1:30 – 1000**, đôi
  1:18, dãy 1:12, góc 1:9, hai hàng 1:6, cột 1:3, tá 1:3, đỏ/đen 1:2, chẵn/lẻ 1:2, tài/xỉu 1:2 ("1:N" = trả N lần gồm vốn: đỏ/đen 1:2).
  Bàn vẽ huy hiệu "X40" trên số may mắn ở pha `waiting`/`starting`, hoạt cảnh "Tỉ lệ siêu thắng lớn", và dấu "X" ở thống kê. Upstream
  lộ hệ số ở pha `locked` (sau khi hết cược), gắn đúng `roundNumber` (bản bắt 17/11). ⇒ **Câu hỏi RL1 (§11) phải chốt trước G1.**
- **Luật thuần** `Games.Roulette/Live` dùng lại BẰNG THAM CHIẾU bảng 157 cửa, bánh xe, màu của họ (`Games.Roulette.Gates`, `Wheel`); chỉ
  bảng trả là riêng (số đơn 30× hoặc theo hệ số). 156 cửa client bấm được (cảnh `c5_roullet.scene`: 37 số, 60 đôi, 2 trio, 12 dãy, 22 góc,
  11 hai hàng, 12 cửa ngoài; ô `0_1_2_3` có trong cảnh nhưng `_active: false`).
- **Lõi làm mọi đường tiền.** Làn: luật, game C5 trên vỏ của lõi (game, seat, khung), bàn ảo + chat bot + tip ảo + top ảo, bản cài đặt
  bot (V455), vá client #53 (CHỜ GÓI), e2e client thật, hướng dẫn thử.

## 1. Phạm vi và điều đã chốt

| # | Điều | Nguồn |
|---|---|---|
| D1 | Kết quả từ Dealer (số bi `"0".."36"` của `game.live_round.result_raw`): không RNG, không người lái ván của làn, không cần gạt kết quả | prompt lead; THIET-KE-LIVE §1 |
| D2 | Lớp tiền Live chung: `game.live_bet_*`, AK 73 / RK 32, tip AK 74 / RK 33, quyết toán một giao dịch, huỷ-hoàn, đối soát, nén P7b — của lõi | CLAUDE.md §2 ngoại lệ bản Live |
| D3 | KHÔNG dùng kho ván / ký quỹ / đường cc30 của Roulette 427; không sửa luật / host 427 | prompt lead |
| D4 | Thư mục bản: `Games.Roulette/Live`, `Platform.GameHost/Games/Roulette/Live`; bản 427 giữ ở tầng họ (tiền lệ 507/320, 407/322) | prompt lead |
| D5 | Chuẩn 9 game Live: bàn ảo 200 khách × 15 phút, 9/10 cược; chat như người (giờ, cầu thật, không rep, không chữ "dealer", slang, biểu tượng hiếm, 24/7); tip ảo 12–18 s; chat C5 cần số dư ≥ 50.001 | prompt lead "CHUẨN ĐÃ CHỐT" |
| D6 | Núm bot nằm trong DB (bản cài đặt mới bằng migration V455); compose chỉ `Roulette__Live__Bots__Enabled` | THIET-KE-QUAN-LY-BOT §16 |
| D7 | Phế 0 | chủ dự án 2026-11-12 |
| D8 | Video là của lõi (vé C5, broker): làn chỉ thêm bản ghi `C5GameOptions` 435 (STREAM_NAME / GROUP_ID) — §8.3 | HUONG-DAN-VIET-GAME-LIVE §2.10 |
| D9 | Công tắc 435 do `live-core-10` tạo (ĐÓNG); làn không mở, không deploy, không phát hành client | prompt lead |

## 2. Kiến trúc và tệp

| Tầng | Tệp (mới) | Khuôn |
|---|---|---|
| Luật thuần | `Games.Roulette/Live/RouletteLiveRules.cs` (`ILiveRules`), `RouletteLiveGates.cs` (tên dây ↔ cửa lưu), `RouletteLivePaytable.cs`, `RouletteLiveResult.cs` (đọc `result_raw`, + hệ số nếu RL1 = B) | `Games.BauCua/Live`, `Games.Sicbo/Live/SicboLiveGates.cs` |
| Game C5 | `Platform.GameHost/Games/Roulette/Live/RouletteLiveGame.cs` (`IC5LiveGame`), `RouletteLiveSeat.cs`, `RouletteLiveFrames.cs` (thuần), `RouletteLiveWire.cs`, `RouletteLiveHosting.cs` | `BauCua/Live` (323) |
| Bàn ảo | `RouletteLiveVirtualTable.cs` (+ `…VirtualPlan`, `…GuestBet`), `RouletteLiveCrowd.cs` (+ `…CrowdRoster`) | `BauCuaLiveVirtualTable`, `SicboLiveVirtualTable` |
| Chat bot | `RouletteLiveChat.cs` (`…BotChatter`, `…ChatPace`, `…ChatComposer`, `…Road`) | `BauCuaLiveChat.cs`, `SicboLiveChat.cs` |
| Top ảo | `RouletteLiveVirtualTop.cs` (`IC5VirtualRacers`) | `BauCuaLiveVirtualTop` |
| Cài đặt bot | `V455_roulette_live_bot_settings.sql` + EF `20261119120000_RouletteLiveBotSettings` | `e2e/bot-admin-new-game.sql` |
| CONFIG của bundle | `Platform.Infrastructure/Games/Roulette/Live/RouletteLiveConfig.cs` (`Bundle = "c5-roullet"`, `Keys`) + MỘT dòng `C5BundleCatalog` | `XocDiaC5JackpotConfig.cs`, `SicboLiveConfig.cs` |
| Feed | MỘT bản ghi 435 trong `C5GameOptions.All` (sau `live-core-10`) | bản ghi dán sẵn của phiên game-live |
| Test | `Games.Roulette.Tests/RouletteLiveRulesTests.cs`; `Platform.GameHost.Tests`: `RouletteLiveFramesTests`, `RouletteLiveVirtualTests`, `RouletteLiveChatTests`, `SocketGatewayTests.RouletteLive.cs`; bài DB bản cài đặt | 323, 322 |
| e2e | `e2e/roulettec5-local.mjs`, `roulettec5-flow.mjs`, `roulettec5-tab.mjs` | `xocdiac5-*.mjs`, `roulette-flow.mjs` |

Lớp luật Live **không** sao chép bảng cửa: tra `Games.Roulette.Gates.All` (họ, chỉ đọc). `Games.Roulette.csproj` đã tham chiếu
`Platform.Core` (nơi có `ILiveRules`) ⇒ không dự án mới, không chạm `Platform.slnx` / Dockerfile; bài test vào `Games.Roulette.Tests` có sẵn.

## 3. Luật — `RouletteLiveRules`

### 3.1 Cửa và tên dây

- **Cửa lưu = mã cửa của họ** (`GateInfo.Id` của `Games.Roulette.Gates`, 1..160): số `N` ⇒ `N + 1`; đôi, dãy, trio, góc, hai hàng, cột,
  tá, đỏ/đen, chẵn/lẻ, xỉu/tài ⇒ mã của dòng có cùng nhóm và cùng tập số. Ổn định (bảng họ đã khoá bằng `tools/roulette-diff`), trong
  1..999 của lớp tiền, không bảng số thứ hai. `Gates` = 156 mã (bỏ 137 = góc 0-1-2-3: client không bấm được). Đã kiểm (G0, script đọc
  cảnh + `Gate.cs`): 157 tên node `selfBetItems` ↔ 157 dòng của họ, khớp từng tập số, 157 mã phân biệt; cửa ngoài 149–160 đúng nghĩa
  (149 = `column_1` = 1, 4, 7…; 157 = `odd`; 159 = `low`).
- **Tên dây** = `"<loại>:<số>_<số>…"` cho cửa trong, tên trần cho cửa ngoài — **đúng từng ký tự như node của cảnh**
  (`C5RoulletBetView.ts:162`: `BET_TYPES[betType] + ":" + betID`; danh sách 157 `selfBetItems` của `c5_roullet.scene`). Số tăng dần,
  nối `_`; trio là `trio:0_1_2`, `trio:0_2_3` (upstream viết `trio:0_3_2` — ta theo client, chỉ chuỗi của client hợp lệ).
- `RouletteLiveGates.TryGateOf(wire)` / `NameOf(gate)`: chỉ nhận đúng 156 chuỗi; chữ hoa, khoảng trắng, số thừa, thứ tự khác, `0_1_2_3`
  ⇒ không có cửa (lệnh bị từ chối trọn, §5).
- `ExclusiveGates`: rỗng (bàn Roulette cho cược cả đỏ lẫn đen; ảnh hướng dẫn không cấm).

### 3.2 Bảng trả (phần vạn, gồm vốn)

| Nhóm | Thắng khi | Trả | Nguồn |
|---|---|---|---|
| Số đơn | bi = số | **30×** (300 000) — số may mắn: theo RL1 | Tut.png "Cược đơn 1:30 – 1000" |
| Đôi | bi ∈ 2 số | 18× | "Cược đôi 1:18" |
| Dãy, trio | bi ∈ 3 số | 12× | "Cược dãy 1:12"; trio không có dòng riêng — đề xuất như dãy (RL4) |
| Góc | bi ∈ 4 số | 9× | "Cược góc 1:9" |
| Hai hàng | bi ∈ 6 số | 6× | "Cược hai hàng 1:6" |
| Cột, tá | bi ∈ 12 số | 3× | "Cược cột 1:3", "Cược tá 1:3" |
| Đỏ/đen, chẵn/lẻ, xỉu/tài | bi ∈ 18 số | 2× | "1:2" |

- Bi về 0: mọi cửa ngoài thua (bảng Âu, như họ; RL4).
- Ngoài số đơn, bảng trùng `Games.Roulette.Paytable.ReturnMultiple` của họ ⇒ dùng lại hàm đó; số đơn là dòng riêng của bản.
- `Returns(raw)`: đọc được ⇒ mọi cửa trong `Gates` có giá trị (0 hoặc trả); không đọc được ⇒ `null` (lõi hoàn ván, không bao giờ trả
  theo đoán). Dạng đọc được: §3.3.
- `Limits` (đề xuất RL2): `LeastBet` 10 000 (phỉnh nhỏ nhất `_listChips`, DM:158), `StakeUnit` 10 000 (mọi phỉnh là bội), `MostPerGate`
  500 000 000 (`_maxBetPerTable = 5e8`, BetView:94 — khai báo nhưng client không dùng), `MostPerRound` 3 000 000 000. `AreSound` kiểm bằng
  bài thuần. `RakeBp` 0.
- `GateWords`: chữ của trang (Tut.png): `17`, `Đôi 0-1`, `Dãy 1-2-3`, `Bộ ba 0-1-2`, `Góc 1-2-4-5`, `Hai hàng 1-6`, `Cột 1`, `Tá 1-12`,
  `Đỏ`, `Đen`, `Chẵn`, `Lẻ`, `Xỉu`, `Tài`. `ResultWords`: số kèm màu — `19 Đỏ`, `17 Đen`, `0` (RL1 = B: thêm `· X200` khi số về là số may mắn).

### 3.3 `result_raw` của 435 (hợp đồng của lõi, `live-core-11`, chốt 2026-11-18)

- **Dạng:** `"<số>|<hệ số>"` — số `"0".."36"` như upstream gửi; hệ số là `multipliers` của ván như lõi chuẩn hoá: mỗi `khoá=giá trị`, khoá
  NGUYÊN VĂN upstream (`straight:5`), các khoá xếp theo `string.CompareOrdinal` (nên `straight:15` trước `straight:5`), nối bằng `,`. Vd.
  `"2|straight:15=40,straight:26=50,straight:36=50,straight:5=200"`; ván không có số may mắn `"19|"`. DB ghép chuỗi từ cột hệ số ghi-một-lần
  ⇒ 104 và lịch sử 100 cho cùng chuỗi; chưa biết hệ số ⇒ lõi KHÔNG ghi kết quả (lịch sử bù, không thì ván hoàn theo `VoidAfter`).
- **Luật làn đọc** (`RouletteLiveResult.TryRead`): tách và kiểm dạng bằng bộ đọc DUY NHẤT của lõi `Platform.Core.Live.LiveLightning.TryRead`
  (tách ở `|` CUỐI, khoá theo ordinal, không lặp, giá trị nguyên 1..10 000, ≤ 16 mục) rồi áp giới hạn nghiệp vụ của bản: số 0..36 không số 0
  đứng đầu; mỗi khoá đúng `straight:N` (N 0..36); hệ số 30..1000 (giá trị đã thấy: 40, 50, 88, 200, 500, 888, 1000) — sai bất kỳ ⇒ `null` ⇒
  lõi hoàn ván (lõi giữ được 2000× nhưng bảng in của trang không có ⇒ không trả theo đoán). `Write` = `LiveLightning.Compose` của
  `Canonical` (bài `The_result_the_core_composes_is_the_one_the_rules_read`). Số đơn trên số về là số may mắn ⇒ trả `hệ số ×` gồm vốn (RL1b);
  không thì 30×; mọi cửa khác không đổi (hệ số chỉ nâng cửa số đơn của chính số đó).
- **Trước kết quả** bàn đọc `LiveDealerRound.LockedAt` (lần đầu feed thấy 101 khác `betting`, ghi một lần) và `Lightning` (bản tạm, chỉ phần
  sau `|`; `""` khi Dealer còn gửi `{}`; có thể đổi tới kết quả): đã khoá ⇒ không bao giờ `betting` nữa dù ván ta còn `Open` (lõi chỉ từ chối
  cược, không đóng ván ta); hệ số đọc được và khác rỗng ⇒ `waiting` + `multipliers`, không thì `locked`. `LiveResult.ResultRaw` của lịch sử
  đã là chuỗi ghép.
- Chốt chặn của lõi (live-core-11): gương ván đã khoá ⇒ không mở ván ta, không nhận lô cược (`ReadBettingAsync`, trigger V451).
- Dòng 435 trong bảng `result_raw` của `THIET-KE-LIVE.md` §4.3: lõi đã ghi ở live-core-11.

## 4. Kể ván (`RouletteLiveFrames`, thuần; `TimeProvider` của host)

### 4.1 Pha client

D = ván Dealer mới nhất, R = ván ta mới nhất (`LiveTableRead`), `t = R.ClosesAt − now`. Trạng thái client: `betting`, `locked`, `waiting`,
`result`, `starting` (DM:70-79).

| Bàn | `state` | `timer` | Ghi chú |
|---|---|---|---|
| R của D mở, `t ≥ 1 s` | `betting` | `⌊t⌋` | đếm tới giờ khoá **của ta** (Dealer − 3 s), như 323 BL3 |
| R của D khoá / chưa kết quả | `locked` | 0 (client hiện "00", GSI:156) | A/A′: ở `locked` tới khi có kết quả. B: chuyển `waiting` + `multipliers` khi gương ván có hệ số (GSI:165-166 chạy hoạt cảnh "Tỉ lệ siêu thắng lớn"; BetView:411-413 vẽ "X…" trên số) |
| D có kết quả đọc được | `result` + `result:"N"` rồi `starting` | 0 | như upstream (result ~0,2 s rồi starting tới ván sau); DM:286-290 thêm vào lịch sử + thống kê |
| D mới, chưa có ván ta, còn mở được | giữ pha ván trước | | không chớp "Ngưng cược" đầu ván (323 §4.1) |
| D mới, không còn mở được (vào muộn, công tắc đóng) | `locked` | 0 | |

- Upstream: betting 30 s → locked ~1 s → waiting ~52–60 s (bi quay) → result → starting ~9 s; ~90–100 s một ván (bản bắt). Pha `locked`
  ngắn của Dealer không ảnh hưởng ta: ta khoá TRƯỚC Dealer 3 s (`CloseMargin` mặc định) nên **không cần** `Live:Betting:Games:435:*`
  (RL5). `bet_close_at` của feed = lúc nhận khung 101 đầu + `timer` (`C5FeedClient.cs:199-202`) ⇒ khoá ta luôn trước lúc Dealer lộ hệ số,
  trừ khi feed trễ > 3 s (L2 xin thêm chốt chặn).
- Nhịp tim lõi mỗi 1 s gửi lại 101 "bàn lúc này": client nối lại sau **5 s** im lặng (`_timeReconnect = 5`, NWH:76-77, :226-229).

### 4.2 Khung (chi tiết từng ô: HOP-DONG §3)

| Khi | Khung |
|---|---|
| Lần kể đầu | 100 `{code, gameId, tableId:"77886", user, balance, roundNumber, roundId, state, history, players, chatRoomId:"roulette_77886"}` rồi 101; nếu người chơi có cược trong R ⇒ 103 tổng của mình (100 **không** đọc `userBets`, DM:217-231) |
| Mỗi thay đổi + mỗi nhịp tim | 101 `{code, gameId, roundId, roundNumber, state, timer, dealerName, players, tableBets, multipliers?, result?}` |
| D có kết quả và ván ta của nó đã kết (hoặc không có) | 104 `{code, gameId, roundId, tableId, result:"N", win_options:[…], win:{…}}` một lần mỗi (socket, ván Dealer); người có cược: rồi 102 |

- `history`: ≥ 50 dòng bắt buộc — client lặp CỨNG `n < 50` (DM:234-244), thiếu ⇒ `TypeError`, khung 100 dừng giữa chừng (mất thống kê,
  số người). Gửi `view.Results` mới nhất trước, ≤ 100 (thống kê đọc 100, `C5RoulletStatistic.ts:138-141`); `result` là CHUỖI (so `===` với
  khoá hệ số, Statistic:130); `multipliers` mỗi dòng: `{}` (A/A′) hoặc hệ số đã lưu (B). Gương ván prod có hàng trăm ván ngay khi feed chạy;
  e2e gieo ≥ 50 ván giả trước. Vá #53 thêm chặn `n < e.length` (§8).
- `tableBets`: tổng mỗi tên dây = ta (`Totals` của R) + phỉnh ảo; chỉ cửa có tiền; không bao giờ số upstream.
- `players`: `view.Table.Players` + số khách ảo của ván.
- `win_options`: như upstream — `straight:N` + màu + chẵn/lẻ + xỉu/tài (`low`/`high`) + tá + cột (bi 0: chỉ `straight:0`). Client chỉ dùng
  để thắp ô cửa ngoài (BetView:273-283, tên node `red`, `dozen_2`…).
- `win`: `{tên dây: tiền về gồm vốn}` chỉ cửa thắng của người này, tính bằng luật trên `ResultRaw`, tự khẳng định Σ = `Returned` (lệch ⇒
  `win:{}` + log); client cộng hết hiện "+tổng" (`C5RoulletMoneyWinNoti.ts:63-74`). Không cược / ván hoàn ⇒ `win:{}`.
- Không gửi 109 "Top winners": client không đọc (NWH:196-224 chỉ xử 100–104, 106, 114, 407).
- 102 vô tác dụng ở trang này (không ai nghe, HOP-DONG §3.3): tên + số dư chỉ hiện qua REST refresh-money của lõi, client tự gọi sau 100,
  103, 104, tip. Vẫn gửi 102 như 323.
- Client gửi 216 sau MỖI khung 101 (DM:291) ⇒ mỗi giây mỗi socket: game giữ top tip của ngày trong bộ đệm của host (đọc lại tối đa
  mỗi 5 s, một lời đọc cho mọi socket), không gọi `ReadTopTippersAsync` mỗi lần.

## 5. Lệnh

| code | Xử | Trả |
|---|---|---|
| 200 | `bets` mảng ≥ 1 `{type ∈ 156 tên, amount nguyên 1..2^53−1}`; `gameId` có mặt mà khác `lctp_roulette_77886` / `roul_77886` ⇒ bỏ qua; RL3 (≤ 32 số đơn) ⇒ 407 `{message:"Bet limit reached"}`; hợp lệ ⇒ `BetAsync(435, …)` một lô (đặt lại / x2 gửi nhiều dòng một khung, BetView:501-520) | như 323 §5: 103 `{bets: tổng mỗi cửa}` + 102; từ chối ⇒ 1 (client bỏ qua); không rõ ⇒ không gì, đọc lại vị thế ở lần kể sau |
| 201 | tip: `amount` ∈ quà của trang ⇒ `TipAsync(435, …)` | 102; dòng `DEALER_TIPS` do lõi kể ở chat |
| 211 | lịch sử cược của mình ⇒ `ReadPlayerRoundsAsync` | 106 (HOP-DONG §3.6) |
| 216 | top tip ngày ⇒ `ReadTopTippersAsync(435, 10)` | 114 `{code, data:[{displayName, amount}]}` |
| khác | — | không gì (ném = đóng 1011) |

Client tự chặn trước khi gửi 200: pha `betting` (BetView:160, "Hết thời gian…" qua `SHOW_END_BETTING_NOTI`), số dư ≥ phỉnh (:164).

## 6. Vào giữa ván, vào lại, ván hoàn

- Vào giữa ván / vào lại (client tự nối lại sau 5 s im lặng): 100 → 101 đúng pha, giây còn lại → 103 tổng của mình trên R nếu có. Client
  còn tự vẽ lại phỉnh từ `localStorage` (`CURRENT_BET_KEY` khi `CURRENT_SESSION` trùng, BetView:310-317); e2e kiểm không vẽ đôi.
- Ván ta hoàn (không kết quả 10 phút, kết quả trước giờ khoá, kết quả không đọc được, `live-void`): không khung nào — không 104; phỉnh xoá
  khi ván kế mở (BetView:318-331); số dư đúng qua 310 của socket sảnh và refresh-money. D có kết quả thì bàn vẫn hiện `result` của Dealer.

## 7. Bàn ảo, chat, tip ảo, top ảo, cài đặt bot

- **Bàn ảo (chỉ hiển thị, 0 dòng DB, 0 sổ cái):** khách = tên đám đông công dụng `Guests` của 435 (200 lúc đông × 15 phút); 9/10 khách
  cược mỗi ván (`LiveBotKnobs.BetChance`). Kế hoạch thuần gieo theo số ván Dealer (mọi host như nhau), phỉnh là giá trị chip của trang
  (10K…50M, nghiêng về nhỏ), rải trong thời gian cược, dừng trước 90 % cửa sổ (không phỉnh nào sau giờ khoá ta). **Rải như người:** cửa
  chẵn (đỏ/đen, chẵn/lẻ, xỉu/tài) ~45 % phỉnh, tá/cột ~25 %, số đơn ~18 %, cửa trong khác (đôi, dãy, góc, hai hàng, trio) ~12 %; một
  khách không cược hai mặt của cùng cửa chẵn; 1–4 phỉnh mỗi khách mỗi ván. Cộng vào `tableBets` và `players`.
- **Chat bot** (`RouletteLiveBotChatter`, mọi host, `ILivestreamChat.Tell`, bộ nhớ host): gọi cửa vừa đặt; **đọc cầu THẬT** từ kết quả trang
  đang hiện (số nóng: ≥ 3 lần trong 20 ván; đỏ / đen bệt ≥ 4; chẵn / lẻ bệt ≥ 4; vừa gãy; 1-1; số 0 vừa ra; RL1 = B: số may mắn vừa trúng
  "17 nổ x200") — không cầu thì không nói cầu; phản ứng thắng/thua theo luật; câu vu vơ theo buổi (`ILiveChatClock.NowPart`, câu đêm chỉ
  khuya); slang chủ duyệt; không rep, không "@"; nói với dealer: "em" (ưu tiên) / "chị" + tên người (`PersonNameOf`: bỏ tên có "dealer"
  hoặc chữ số), không hợp thì chỉ "em"/"chị", **không bao giờ chữ "dealer"**; biểu tượng hiếm (2/4/2 ‰ như live-polish-3); nhịp dồn quanh
  kết quả; **24/7 kể cả không ai xem** (`talk_unwatched`); giữ qua deploy bằng `KeptChat` + `BotChatTails`. Họ A: mọi từ ≤ ô từ dài nhất
  của trang, câu ≤ ô nhập (HOP-DONG §7).
- **Tip ảo** (chỉ chat): mỗi lượt 12–18 s; 1K 60 %, 5K 28 %, 10K 10 %, 20K/50K 1 % mỗi loại; tràng 2–3 lần cùng quà nhỏ, cách 0,5–2 s;
  `TellTip(435, tên, tiền, dealer)` ⇒ 0 dòng `game.live_chat`, 0 `game.live_tip`, 0 bút toán (bài host đếm trên PG thật; đột biến thử).
- **Top ảo** (`RouletteLiveVirtualTop`, `IC5VirtualRacers`): 20 người đua một ngày, người dẫn 200–800 triệu cuối ngày; số bịa chỉ trong câu
  trả lời xếp hạng; người thật giữ đúng số của mình.
- **Cài đặt bot (V455, `THIET-KE-QUAN-LY-BOT.md` §16):** bản mới = bản mới nhất chưa huỷ + dòng 435 (khách 200/15, người đua 20, chat
  1.200 câu/giờ, tip 12 s tối đa 24/phút, top 200–800 tr, `bet_percent` 90, `audience_peak` 100, `talk_unwatched` true, `history_lines`
  50, đường ngày như 324); `created_by` NULL, `effective_at = now() + 90 s`, không ghi số bản. Thêm 435 vào `CrowdDay.SeedPeak`;
  `AddCrowdTimeline()`; đọc núm lúc dùng qua `LiveBotKnobs`; log "không có tên" chờ `uses.IsKnown`; `Bots.tsx` (`NAMES`, `LIVE`,
  `familyOf`). Compose: chỉ `Roulette__Live__Bots__Enabled`. ⚠️ `CrowdNames` xếp chỗ theo gid ⇒ tên của 501–508 dời một lần khi bản áp.

## 8. Nối client (vá #53, CHỜ GÓI) và video

### 8.1 Phía server

- **CONFIG:** bundle đọc CONFIG_URL (đường get-bid không bao giờ chạy, HOP-DONG §1) ⇒ `RouletteLiveConfig.Keys` = `api_domain` (`/`),
  `sport_domain` (`/gw/live/sport/`), `c5_roulletlive_ws_url` (`C5Urls.GameSocket`), `c5_chat_ws_url` (`C5Urls.ChatSocket`),
  `c5_stream_token_api_url` (`C5Urls.StreamToken`) + MỘT dòng `C5BundleCatalog`. Thiếu `api_domain` / `sport_domain` là trang đứng ⇒ bài
  vàng kiểm đủ năm khoá, ASCII, base64 (đột biến: bỏ `sport_domain` ⇒ ĐỎ). Không cần lõi đổi `C5BootConfig`.
- **Phòng chat:** `LivestreamChatRoom(435, "roulette_77886", new LivestreamChatRules(LeastBalance: 50_001, MostLength: 40, MostWordLength:
  8))` — 50.001 của chủ (mọi C5), 40 = ô nhập của cảnh, 8 = từ dài nhất (CC:233).

### 8.2 Vá client #53 (nhánh `live-c5roulette/client` từ `origin/main` `6b2a149b`, worktree `H:\client-live-c5roulette`; dấu "CHỜ GÓI")

Bundle là nhân bản 323 ⇒ chép bộ vá 323 đã chạy prod sang `c5-roullet`, đổi tên lớp, kiểm từng chỗ trên tệp của bundle này:

| # | Việc | Khuôn | Người chơi thấy? |
|---|---|---|---|
| a | `GC.getLoginInfo`: đọc `user_token` / `refresh_token` của sảnh rồi `getAgentLoginAccessToken()` (không `loginAccessToken`) — phủ cả lời gọi của IDLE (IDLE:28 gọi đúng hàm này) | #35 (323), #44 (329) | không |
| b | `endpoints.json`: `CONFIG_URL` = `/gw/live/c5/config/c5-roullet`, `REFRESH_MONEY_API_URL` = `/api100/gameapi/public/user/refresh-money`, `RANKING_URL` = `/api100/gameapi/public/ranking?gameId=` (hai khoá không có trong CONFIG); mọi khoá khác `""` — CONFIG cấp `api_domain`, `sport_domain`, hai socket, vé video và thắng (khuôn #45/#48/#50) | #44 (329) | không |
| b′ | Làm mới token (lỗi gốc): `retryCount` đếm một chuỗi từ chối, về 0 khi lời gọi gốc thành công; hết lượt / làm mới hỏng ⇒ báo lời gọi; token sảnh đã làm mới thì lấy luôn | #50 (320), #45 (327) | không |
| c | Chat: `showLines` (dòng mới nhất ô đầu, ẩn ô thừa; khung BOTTOM_TO_TOP) + `onFetchChatBox` xoá `chatArray` trước khi nhận lịch sử, `loadChatHistory` cả khi rỗng | #35 `f9200b69` + `5460f32b`; #51 `46b3e277` | có — mỗi dòng một lần (chủ đã duyệt ở #35/#51) |
| d | Video: `data.url` của vé tới `loadAutoSoundVideo` ⇒ `getRoulletVideoURL(…, livePage)`; `allow` qua `GameConfigManager.allowLiveVideo` (tiếng) | #38 mục #5 (323) + #39, theo HUONG-DAN §2.10 "Bundle C5 mới" | không |
| e | Quay lại tab: đóng socket, GIỮ video ≤ 2 phút, nối lại không màn đen (`showAfter`), không xin vé video khi đang có | #41 `0af09350` (323) | có — chủ đã duyệt hình này ở #41/#47/#49 |
| f | IDLE 9 phút: nối lại vé nhưng GIỮ video, sau màn hình (`GameController.renewQuietly`: `closeAllConnect(true)` + `showAfter(4 s)` — `init()` của socket bật màn đen ngay) — RL7 | mới | có — chủ duyệt RL7 |
| g | Khung 100: `parseRoundHistory` lặp `n < Math.min(50, e.length)` — chặn `TypeError` khi lịch sử < 50 (DB trống, e2e) | lỗi gốc giòn | không |
| h | Ngưỡng chat của trang 20.000 → 50.000: CC:232 đổi `balance < 2e4` thành `balance <= 5e4`, chữ CC:198, :232 thành "…phải trên 50.000…", cho khớp luật phòng 50.001 — RL8 | mới (323 chưa vá) | có — theo luật chủ đã chốt |

- Không chạm tên thuộc tính prefab, hàm prefab gọi, uuid, sự kiện, lớp tra bằng chuỗi (CLAUDE.md §7).
- Không cần #40 (bundle này có bước lộ khung, WV:120-129).
- Build cục bộ chỉ để e2e (`tools/build-web.ps1`, một Cocos một lúc; trả `cards.plist.meta` nếu editor sửa). Ghi `VA-CLIENT.md` mục #53 dấu
  "CHỜ GÓI: chưa build/phát hành"; băm bundle kèm nguyên lệnh của lead (trong thư mục bundle: `find . -type f | LC_ALL=C sort | while read
  f; do sha256sum "$f"; done | sha256sum`).

### 8.3 Video (lõi)

- Bản ghi `C5GameOptions` 435 (`XpjSI-LixfJ`, nhóm `76073bcb-…`, `Page("c5_roullet_withautoplay_1_s.html")`, `VideoHasStreamName: true`,
  `Ws("api")` — không có host `roulette-api`) cho broker của lõi vé video; công tắc 435 đóng ⇒ stream-token không trả vé (đúng). Monitor của
  game-live đã có 435 (`backend/tools/live-monitor/Program.cs:102-103`; không phải tệp của làn).
- Chứng minh ở G4: trang thật trên domain ta, công tắc mở trên DB cục bộ, vé thật (broker) hoặc vé giả như `baucualive-tab.mjs`; bài canh
  CSP `e2e/live-video-csp.mjs` thêm bundle `c5-roullet`.

## 9. Kiểm

| Lớp | Loại | Nội dung |
|---|---|---|
| `RouletteLiveRulesTests` | thuần, vét cạn | **37 kết quả × 156 cửa** so với lời giải độc lập (tập số của cửa viết lại trong test từ tên dây, không từ bảng họ); mọi cửa có giá trị; 156 tên ↔ mã khứ hồi; tên lạ / chữ hoa / thứ tự khác / `0_1_2_3` / `trio:0_3_2` ⇒ không cửa; `result_raw` lạ (`"37"`, `"-1"`, `"07"`, `" 7"`, `""`, chữ) ⇒ `null`; B: mọi số may mắn × có/không trúng, hệ số ngoài 30..1000, cặp lặp, số > 36 ⇒ `null`; `Limits.AreSound`; chữ lịch sử |
| `RouletteLiveFramesTests` | thuần, vàng | bảng pha §4.1 (biên `t = 1 s`), tên ô đúng từng ký tự của 100/101/102/103/104/106/114/407/1; `history` ≥ 50 và `result` chuỗi; `win_options` 37 kết quả; `win` Σ = về |
| `RouletteLiveVirtualTests` | thuần | cùng số ván ⇒ cùng kế hoạch; không phỉnh sau giờ khoá; tỷ lệ họ cửa trong khoảng; không cược hai mặt; tổng hiện = ta + ảo |
| `RouletteLiveChatTests` | thuần + đồng hồ giả | cầu đúng sự thật (không cầu ⇒ không nói); không "dealer", không "@"; từ ≤ ô; trần câu và trần tip; tip ảo không đi `TipAsync` |
| `SocketGatewayTests.RouletteLive.cs` | host thật + PG thật + `LiveFakeFeed` | mở ⇒ 100 (≥ 50 history) + 101; 200 nhiều loại cửa ⇒ 103 + 102 đúng từng xu; từ chối (dưới tối thiểu, thiếu tiền, tên lạ, > 32 số) ⇒ sổ không đổi; khoá ⇒ `locked`; kết quả ⇒ `result` ⇒ 104 `win` đúng; vào lại ⇒ 103; `live-void` ⇒ hoàn đủ, không 104; 201/211/216; tip ảo 0 dòng; đối soát `Livestream*` sạch |
| bài DB cài đặt bot | PG thật | dòng 435 nằm trong bản mới nhất; `BotSettingsDatabaseTests` xanh sau migrate |

Đột biến (≤ 12, chỉ chốt mới): số đơn trả 36× · đôi trả 17× · bi 0 thắng cửa ngoài · nhận `trio:0_3_2` · nhận `"07"` · lệch cửa một (mã
họ +1) · `betting` không xét `t` · 104 trước quyết toán · `history` < 50 · `result` của history là số · tip ảo đi `TipAsync` · (B) hệ số 1001
được nhận.

## 10. Plan G1–G5 (mỗi bước một commit, ghi `NHAT-KY.md`)

1. **G1 luật thuần** → `RouletteLiveRules`, `RouletteLiveGates`, `RouletteLivePaytable`, dòng `[435]` của `LiveRulesCatalog` →
   verify: `RouletteLiveRulesTests` xanh, `Total` ≥ 5.772 ca vét cạn (37 × 156); đột biến "số đơn 36×", "bi 0 thắng đỏ", "nhận trio:0_3_2"
   ĐỎ rồi khôi phục (sha256 khớp). Làm được ngay sau khi chủ chốt RL1 (B: viết luôn phần đọc hệ số, bài dùng chuỗi dạng đề xuất; đổi nếu lõi
   chốt dạng khác).
   - **G1 xong (2026-11-18):** `RouletteLiveRules`, `RouletteLiveGates`, `RouletteLivePaytable`, `RouletteLiveResult` (dạng hợp đồng của lõi
     §3.3) + `[435]` trong `LiveRulesCatalog`. `RouletteLiveRulesTests` **70/70** (bài vét cạn tự đếm 37 số × 4 kiểu hệ số × 156 cửa =
     23.088 ô; 4 ván thật của Dealer — có ván bi về 0 mà 104 chỉ ghi `straight:0`); cả `Games.Roulette.Tests` 149/149 (427 không đổi). Đột
     biến 8/8 ĐỎ, khôi phục băm khớp: số đơn 36× · bi 0 thắng cửa ngoài · hệ số nâng mọi cửa · số trần đọc thành "không số may mắn" · khoá
     không theo thứ tự · trần hệ số 9999 · nhận `trio:0_3_2` · góc 0-1-2-3 bấm được.
2. **G2 game C5 + bàn ảo + chat + top + bản cài đặt bot** (`live-core-10` đã gộp: ván giả 435 chạy được) → `RouletteLiveGame/Seat/Frames/
   Wire/Hosting`, bàn ảo, chat, top, dòng `LiveGameCatalog`, V455, `SeedPeak`, `Bots.tsx`, compose, bản ghi `C5GameOptions` 435 →
   verify: các lớp §9 xanh trên PG `C:\pg-test:55433` (`PLATFORM_REQUIRE_DATABASE=1`, `Total > 0`); số dư sau ván so bằng `SELECT` sổ cái;
   đối soát 0 vi phạm; tip ảo: `count(*)` `game.live_chat` / `game.live_tip` / bút toán = 0; đột biến §9 ĐỎ.
   - **G2a xong (2026-11-18):** `RouletteLiveWire`, `RouletteLiveFrames` (thuần), `RouletteLiveGame` (top tip ngày đọc chung mỗi 5 s cho mọi trang
     của host — client hỏi 216 sau MỖI 101), `RouletteLiveSeat` (chốt 32 số đơn RL3 → 407; 103 sau khung 101 đầu khi vào lại), `RouletteLiveHosting`
     (phòng chat 50.001 / 40 / 8), `RouletteLiveConfig` + dòng `C5BundleCatalog`, dòng `LiveGameCatalog`. `RouletteLiveFramesTests` 12/12;
     `SocketGatewayTests.RouletteLive` 1/1 trên PostgreSQL thật (71 s: số may mắn ×200 trả đúng từng xu, chốt 32 số, từ chối, vào lại, lịch sử,
     chat, tip "10000-Fake", huỷ-hoàn, số trần bị lõi hoàn, đối soát `Livestream*` sạch); `LiveGamesTests` và bài C5 của lõi vẫn xanh. Đột biến
     4/4 ĐỎ (bỏ biên 1 s · nới chốt 32 · `result` lịch sử là số · CONFIG thiếu `sport_domain`). Còn chờ `live-core-11`: đọc
     `LiveDealerRound.Lightning` để kể `waiting` (`RouletteLiveFrames.LightningOf` hôm nay trả null ⇒ bàn `locked` tới kết quả).
   - **G2b xong (2026-11-18):** bàn ảo — `RouletteLiveBotOptions` (`Roulette:Live:Bots:*`; compose chỉ `Enabled`), `RouletteLiveCrowd`
     (tên công dụng Guests/Racers của 435, "không có tên" chỉ báo khi `uses.IsKnown`) + `RouletteLiveCrowdRoster` (đọc tên mỗi 5 phút bằng kho
     `RouletteLiveCrowdStore.ReadCrowdNamesAsync` — chỉ `identity.player`), `RouletteLiveVirtualPlan` (thuần, gieo theo số ván: 9/10 khách
     cược, 1–4 phỉnh, chẵn 45 · tá/cột 25 · số đơn 18 · cửa trong khác 12 — họ cửa `RouletteGateFamily` ở tầng họ Roulette; một mặt mỗi cặp chẵn; xong
     trước 90 % cửa sổ), `RouletteLiveVirtualTable` (núm DB lúc dùng: `Shown`, `BetChance`). Dòng của làn KHÔNG gọi `AddCrowdTimeline` (dịch vụ
     chung — bài lõi gỡ mọi thứ dòng làn thêm). `RouletteLiveVirtualTests` 6/6, đột biến "phỉnh sau giờ khoá" ĐỎ; bài host vẫn xanh.
   - **G2c xong (2026-11-18):** chat bot + tip ảo — `RouletteLiveChat.cs`: `RouletteLiveRoad` (cầu THẬT đọc từ kết quả trang hiện, ưu tiên:
     số may mắn vừa nổ · số 0 · bệt màu ≥ 4 · vừa gãy bệt · bệt chẵn/lẻ ≥ 4 · 1-1 ≥ 4 · số về ≥ 3 lần trong 20 ván), `RouletteLiveChatComposer`
     (gọi cửa theo chữ trang C5; kho thắng/thua/vu vơ của họ 427 chỉ đọc, lọc cho vừa trang; slang chủ duyệt; câu với dealer "em"/"chị" + tên
     người, không bao giờ "dealer"/"@"; từ ≤ 8, câu ≤ 40; biểu tượng `emo::N` hiếm), `RouletteLiveChatPace` (nhịp C5 như 323: tip 12–18 s, 1K ~60 %,
     tràng 2–3, trần riêng), `RouletteLiveBotChatter` (mọi host, 24/7 trừ khi cài đặt tắt `talk_unwatched`; tip ảo `TellTip` kèm tên dealer). Thêm
     435 vào `CrowdDay.SeedPeak` (thiếu thì cấu hình khách bị từ chối — bài host đỏ đúng chỗ này trước khi thêm). `RouletteLiveChatTests` 17/17;
     `SocketGatewayTests.RouletteLiveGuests` 1/1 trên PG thật: trang thấy phỉnh khách, `DEALER_TIPS` từ tên đám đông kèm dealer, khách 0 dòng
     `live_chat` / `live_tip` / `live_bet` / 0 bút toán (đối chứng dương: dòng thật của người chơi đếm đúng 1), đối soát sạch.
   - **G2d xong (2026-11-18):** top ảo `RouletteLiveVirtualTop` (`IC5VirtualRacers`, 20 người đua/ngày, người dẫn 200–800 tr, núm DB theo ngày),
     đăng ký trong dòng của làn; `RouletteLiveVirtualTopTests` 5/5. ⚠️ REST `ranking?gameId=435` của lõi chỉ phục vụ bàn có trong
     `C5GameOptions.All` (`C5Ranking.cs:48, 70`) ⇒ dòng feed 435 đi CÙNG field lightning của `live-core-11` (thêm sớm thì bài video của lõi
     `LiveVideoTests.cs:112, 131` — ghim cứng 7 bàn C5 — đỏ; đã nhắn Lõi Live cho bài suy từ danh sách). Bài host đọc REST xếp hạng 435 sau đó.
   - **G2e xong (2026-11-18):** V455 `V455_roulette_live_bot_settings.sql` + EF `20261119120000_RouletteLiveBotSettings` (bản mới = bản mới nhất
     chưa huỷ + dòng 435 bằng bộ số của 324; `created_by` NULL, +90 s, không ghi số bản); `LiveMigrationTests` thêm hằng + nối vào 4 danh sách;
     compose chỉ `Roulette__Live__Bots__Enabled: "true"`; `Bots.tsx` (`NAMES` 435 "Roulette C5", `LIVE` += 435 — `familyOf` suy từ `LIVE`);
     `HistoryRounds.LiveCodeOf` 435 ⇒ `LO`, `ServiceOf` 435 ⇒ "Roulette Live". Bài DB của làn `RouletteLiveBotSettingsTests` 1/1 (bản đầu tiên có
     435 = các game của bản gốc nó + 435, bền khi các làn khác thêm bản trước/sau); `BotSettingsDatabaseTests` 3/3, `LiveMigrationTests` 12/12,
     `DeployConsistencyTests` 11/11, `Platform.Architecture.Tests` 76/76; cả solution build sạch.
3. **G3 client** → vá #53 trên nhánh `live-c5roulette/client` (worktree `H:\client-live-c5roulette`), `VA-CLIENT.md` dấu "CHỜ GÓI", build
   cục bộ chỉ để e2e → verify: `git diff` chỉ chạm tệp đã kê; bản build mở trang tới 100 (CDP bắt khung); băm bundle KÈM LỆNH.
4. **G4 e2e client thật cục bộ** (ván giả `live-fake-round`) → vào bàn, phỉnh nhiều loại cửa (số, đôi, dãy, góc, hai hàng, trio, tá, cột,
   đỏ, chẵn…), đặt lại / x2, "Ngưng cược" đúng giờ khoá ta, kết quả, "+tiền thắng", số dư khớp sổ, vào lại giữa ván, ván hoàn, chuyển tab
   (không đóng socket, không mất video, không tải lại), chat (lịch sử thay khung khi nối lại), tip thật có tên dealer, 114, 106, video Dealer
   phát trên domain ta → verify: ảnh chụp + bảng khung bắt + `SELECT` sổ cái từng bước; viết `HUONG-DAN-THU-ROULETTE-C5.md`.
5. **G5 bàn giao** → gộp `origin/main`, build cả solution, chạy lại các lớp của làn, đẩy `origin game/live-c5roulette`, nhắn lead.

## 11. Quyết định của chủ dự án

**2026-11-18: duyệt G0 theo đề xuất, RL1 = B.** Tức: Lightning trả theo hệ số Dealer (L2 gửi Lõi Live cùng ngày); RL1b số may mắn "X200" trả
200× gồm vốn; RL2 10.000 / bội 10.000 / 500 tr mỗi cửa / 3 tỷ mỗi ván, phế 0; RL3 tối đa 32 số đơn khác nhau mỗi người mỗi ván (407); RL4
trio 12×, bi 0 thua cửa ngoài; RL5 khoá theo `CloseMargin` chung (3 s), không đè 435; RL6 popup lịch sử 30 ván kể cả ván đang chơi; RL7
IDLE 9 phút giữ video; RL8 trang chặn chat dưới 50.000.

Câu hỏi G0 (lưu lại):

- **RL1 — Lightning (số may mắn).** Client vẽ và hứa nó ở bốn chỗ (Tut.png "Cược đơn 1:30 – 1000"; huy hiệu "X…" trên số ở pha
  `waiting`/`starting`, BetView:411-413, WinlightItem:78-83; hoạt cảnh "Tỉ lệ siêu thắng lớn", GSI:104, 165-166; dấu "X" ở thống kê,
  Statistic:127-136). Gương ván của lõi hôm nay chỉ giữ số bi.
  - **A — ẩn, trả 30×:** đúng dòng "1:30" của bảng in; không bao giờ gửi `waiting`/`multipliers`. Không cần lõi. Cửa số đơn chỉ còn
    30/37 ≈ **81 %** (cửa khác 97,3 %) — người chơi đọc "1:30 – 1000" mà không bao giờ gặp số may mắn.
  - **A′ — ẩn, trả 36× (bảng Âu như 427):** cửa số đơn 97,3 %; nhưng lệch chữ "1:30" của ảnh hướng dẫn (client không vẽ bảng trả nào
    khác). Không cần lõi.
  - **B — trả theo hệ số của Dealer (đề xuất):** khớp mọi thứ client vẽ; hệ số lộ ở pha `locked` của Dealer, sau giờ khoá ta 3 s ⇒ không
    ai cược khi đã biết. Cần Lõi Live (L2): feed giữ hệ số của ván (khuôn đã có: slot hũ giữ từ 101 `locked…starting`,
    `C5FeedClient.cs:206-212`), dạng `result_raw` mới cho 435, bàn đọc hệ số trước kết quả (để kể `waiting`), ván giả có hệ số. Làn viết
    luật + khung song song; mọi thứ khác không đợi.
  - **RL1b (chỉ B):** số may mắn "X200" trả **200× gồm vốn** (đề xuất: bảng in dùng "1:N" = N lần gồm vốn — đỏ/đen 1:2 — nên "1:30 –
    1000" là 30× tới 1000× gồm vốn) hay 201×. Không đo được nếu không cược tiền thật ở upstream.
  - Tiền lệ: Bầu Cua 323 chọn A (BL1, `THIET-KE-BAU-CUA-LIVE.md` §10) — ở đó A vẫn trả 92 %; ở Roulette A cắt số đơn còn 81 %.
- **RL2 — Mức cược:** tối thiểu 10.000, bội 10.000, trần 500 tr/cửa, 3 tỷ/ván (như 323), phế 0. Với B: một số đơn 500 tr × 1000 = 500 tỷ
  (< 2^53; xu ảo) — chấp nhận, hay hạ trần số đơn (lõi chỉ có MỘT trần mỗi cửa ⇒ hạ thì hạ mọi cửa)?
- **RL3 — "Bạn chỉ được cược tối đa 32 số"** (GSI:107, :262-264, khi upstream gửi 407 `"Bet limit reached"`): làm lại ở seat — một người tối
  đa 32 số đơn khác nhau trong một ván (đề xuất; chỉ là chốt hiển thị như gốc, tiền vẫn do lõi xét). Hay bỏ?
- **RL4 — Trio 0-1-2 / 0-2-3 trả 12× như dãy** (bảng in không có dòng trio; chuẩn quốc tế 11:1); **bi 0 thua mọi cửa ngoài** (bảng Âu). Đề
  xuất cả hai.
- **RL5 — Giờ khoá:** đếm ngược tới giờ khoá của ta (Dealer − 3 s, `CloseMargin` chung) như 7 bàn C5; không đè `Live:Betting:Games:435:*`.
- **RL6 — Lịch sử cược (popup, 106):** 30 ván gần nhất của người đó, kể cả ván đang chơi (ô tiền trống — client chỉ hiện tiền khi `WIN` /
  `LOSE`); ván hoàn KHÔNG hiện (mã 323 thật: `BauCuaLiveFrames.BetHistory` bỏ ván hoàn — sửa lời đề xuất ban đầu cho khớp mã); như 323 BL5 (client không phân trang, mỗi cửa một dòng — một ván rải nhiều cửa có thể vài
  chục dòng).
- **RL7 — IDLE 9 phút** (chỉ bundle này có, HOP-DONG §1 bước 7): bản gốc cứ 9 phút đóng hai socket, XOÁ video và đăng nhập lại ⇒ người
  chơi thấy video Dealer tải lại từ đầu mỗi 9 phút. Đề xuất (vá #53 f): giữ việc xin vé lại mỗi 9 phút nhưng GIỮ video (như #41 khi quay
  lại tab). Khác: để nguyên như gốc.
- **RL8 — Ngưỡng chat:** server đòi ≥ 50.001 (chủ, mọi C5); trang tự chặn ở 20.000 và ghi "phải trên 20.000". Đề xuất (vá #53 h): đổi chặn
  và chữ của trang thành 50.000 — không thì người có 20.000–50.000 gửi được rồi nhận dòng đỏ "Số dư của bạn phải trên 20.000" (sai số).

## 12. Cần ở lõi / lead (DỪNG ở đó, không tự thêm)

- **L1 — xong (`live-core-10`, `origin/main` `b0ed1dd9`, chưa deploy; đã gộp vào nhánh làn 2026-11-18):** V450 (EF `20261119100000`) cho
  435 vào 4 `CHECK` Live, lease + công tắc ĐÓNG; `LiveBettingOptions.LiveGames` và `LiveFakeFeed.Games` đã có 435 — làn KHÔNG sửa hai danh
  sách này hay 4 ràng buộc (HUONG-DAN §6). Ván giả `live-fake-round 435` chạy được khi luật của làn có dòng `LiveRulesCatalog`.
- **L2 — XONG (`live-core-11`, `origin/main` `81d34445`, chưa deploy; gộp vào nhánh làn 2026-11-18):** V451 (EF `20261119101000`),
  `LiveDealerRound.Lightning` / `LockedAt`, `LiveLightning`, `HasLightning` trên dòng `C5GameOptions` (làn thêm dòng 435: `roul_77886` trên
  cổng `api` như bản bắt 17/11, `HasLightning: true`, không hũ), `live-fake-round --lightning`, `LiveFakeFeed.LockAsync` /
  `RevealWithLightningAsync`. Yêu cầu ban đầu: (a) feed giữ hệ số của ván (101 `locked…starting`, lịch sử 100), ghi một lần; (b) dạng `result_raw` của 435
  chứa hệ số, hai đường cho cùng chuỗi (khung 104 không có hệ số ⇒ chỉ ghi kết quả 435 khi đã biết hệ số của đúng ván, không thì để lịch
  sử bù); (c) `LiveDealerRound` cho bàn đọc hệ số khi ván đã khoá (để kể `waiting`); (d) chốt chặn: không nhận cược khi gương ván đã có hệ
  số; (e) `LiveFakeFeed` / `live-fake-round` có hệ số.
- **L3 — đã giải (lõi, `live-core-10`, HUONG-DAN §2.10 "Bundle C5 mới"):** làn chép ĐÚNG khuôn của #38 vào vá client của mình —
  `loadAutoSoundVideo(token, data.url)` ⇒ hàm dựng URL nhận `livePage` giữ nguyên query, `allow="autoplay; fullscreen; encrypted-media"`
  gán TRƯỚC `url`; backend không đổi (broker mint cho mọi bàn có trong `C5GameOptions.All`). Hướng dẫn nêu mục #9 (324, cho 328); bundle
  này là nhân bản 323 nên chép mục #5 (`C5BCLCallAPI.ts:88, 91`, `C5BCLWebview.ts:109, 118`, `C5BCLConfig.ts:62`) — cùng khuôn, cùng tên
  hàm — kèm bản `allow` của #39 (`GameConfigManager.allowLiveVideo`) như 323 đang chạy. Kiểm bằng `e2e/live-video-csp.mjs` (vá #53 mục d).
- **L4 — đã giải (không cần lõi):** bundle đọc CONFIG_URL (`c5_roulletlive_ws_url`…), không đọc get-bid ⇒ làn thêm dòng `C5BundleCatalog`
  như 321/322/324/327/329; `C5BootConfig` không đổi.
- **L6 — XONG (`live-core-12`, `origin/main` `77315ed7`; làn `b9510229`):** `RouletteLiveRules : ILiveResultDiagnosis` qua
  `RouletteLiveResult.Diagnose`, mã `empty`, `lightning-missing`, `not-a-number`, `number-out-of-range`, `lightning-unreadable`,
  `key-not-straight`, `multiplier-out-of-range`; chi tiết ≤ 100 ký tự; im lặng ĐÚNG KHI `Returns` định giá được (bài tương đương trên
  mọi số, hệ số biên và 10.000 chuỗi ngẫu nhiên). Yêu cầu ban đầu (lead giao 2026-11-18 theo yêu cầu chủ từ làn 328): khi lõi có giao diện tuỳ chọn
  `ILiveResultDiagnosis { LiveResultProblem? Diagnose(string resultRaw) }` (thuần, mã ổn định + lời Việt + chi tiết) thì luật 435 cài nó: số ngoài
  0..36, thiếu `|` (thiếu hệ số), khoá lạ, sai thứ tự, hệ số ngoài 30..1000… Ván vẫn hoàn 100 % (lõi lo); đây chỉ là chẩn đoán cho trang admin.
  Khuôn: `THIET-KE-BACCARAT-LONG-BAO.md` §3.5 (nhánh `game/live-c5longbao`).
- **L7 — XONG (`live-core-13`, `origin/main` `aa0e6a3d`; lead chốt A + B):** ngân sách tin theo game (`IC5LiveGame.MessageBudget`, mặc định
  20 + 4/giây) và vượt mức thì GIỮ tin, không đóng. 435: `new(60, TimeSpan.FromMilliseconds(100))` — mỗi phỉnh là 200 + 216 (trang gửi 216 sau
  MỌI 101). Đo trên client thật: 32 số bấm liền ở tốc độ máy tốn 38 tin trong 2,2 s (các 101 gộp ⇒ ít 216 hơn), xô còn tối thiểu 31,5/60;
  80 phỉnh Đen bấm liền vượt ngân sách ⇒ được giữ, trả lời đủ, đúng thứ tự, cùng socket. Lỗi mặc định cũ: lượt e2e đầu bị đóng ở tin 31.
- **L5 — dạng `result_raw` thật trên prod — XONG 2026-11-18** (sau deploy `bda2cfd2`): 121 ván thật trên gương ván (100 lịch sử + 21
  sống) qua luật của làn, 0 lỗi; cột `lightning` của lõi khớp phần sau `|` ở mọi dòng; số may mắn 1–8 mỗi ván, hệ số ×40…×1000, có
  `straight:0`; Dealer khoá trong ±0,8 s quanh `bet_close_at` ⇒ khoá ta (Dealer − 3 s) luôn trước. Chi tiết: `NHAT-KY.md` mục L5.

## 13. Tệp dùng chung (chỉ THÊM dòng của làn)

`LiveRulesCatalog.cs`, `LiveGameCatalog.cs`, `C5BundleCatalog.cs` (dòng `c5-roullet`), `C5GameOptions.cs` (bản ghi 435), `CrowdDay.cs` (`SeedPeak`), `Bots.tsx` (`NAMES`, `LIVE`,
`familyOf`), `deploy/compose.yml` (chỉ `Roulette__Live__Bots__Enabled`), `HistoryRounds.cs` (`LiveCodeOf` 435 ⇒ `LO`, đã grep: chưa ai
dùng; `RL` là của 427), `CLAUDE.md` (thuật ngữ), `docs/README.md`,
`docs/NHAT-KY.md`, `docs/VA-CLIENT.md`, `docs/THIET-KE-LIVE.md` §4.3 (dòng `result_raw` 435), `docs/HUONG-DAN-VIET-GAME-LIVE.md` §7 (một
dòng). Migration: V455 (+ V456 dự phòng), dấu EF `20261119120000`.

## 14. Thuật ngữ mới (cho bảng cuối `CLAUDE.md`)

| Tiếng Việt | Trong mã |
|---|---|
| luật Roulette C5 (gid 435) / tên cửa trên dây C5 (`straight:N`, `split:a_b`, `street:…`, `trio:0_1_2`, `corner:…`, `six_line:…`, `dozen_k`, `column_k`, `red`…) ↔ mã cửa của họ | `RouletteLiveRules` (`Games.Roulette.Live`) / `RouletteLiveGates` (`NameOf`, `TryGateOf`) |
| số may mắn / hệ số "siêu thắng lớn" (Lightning) | lucky number / `multipliers` (`RouletteLiveResult.Lucky`) |
| game Roulette C5 / phần trên một socket / khung / chữ trên dây / đăng ký | `RouletteLiveGame` / `RouletteLiveSeat` / `RouletteLiveFrames` / `RouletteLiveWire` / `RouletteLiveHosting` |
| bàn ảo, kế hoạch, phỉnh khách / tên đám đông / bot chat, nhịp, lời, cầu / top ảo / công tắc | `RouletteLiveVirtualTable` (`…VirtualPlan`, `…GuestBet`) / `RouletteLiveCrowd` / `RouletteLiveBotChatter` (`…ChatPace`, `…ChatComposer`, `…Road`) / `RouletteLiveVirtualTop` / `RouletteLiveBotOptions` (`Roulette:Live:Bots:*`) |
