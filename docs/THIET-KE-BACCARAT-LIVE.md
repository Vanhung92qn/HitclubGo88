# Thiết kế — BACCARAT LIVE (gid 324) trên lõi Live

Ngày: 2026-11-17 · Trạng thái: 🟢 HIỆN HÀNH — G0 **chủ dự án duyệt 2026-11-17 theo mọi đề xuất §10**; đã đối chiếu khung thật + 5768 kết quả prod: luật, kể ván, vá client, kiểm của bản Live họ Baccarat;
hợp đồng dây: `HOP-DONG-BACCARAT-LIVE.md`. Lõi: `HUONG-DAN-VIET-GAME-LIVE.md`, `THIET-KE-LIVE.md`.

## Mục lục
0. Tóm tắt · 1. Phạm vi và điều đã chốt · 2. Kiến trúc và tệp · 3. Luật — `BaccaratLiveRules` · 4. Kể ván · 5. Lệnh · 6. Vào giữa ván, vào
lại, ván hoàn · 7. Bàn ảo, chat, tip, xếp hạng · 8. Nối client · 9. Kiểm và plan · 10. Câu hỏi cho chủ dự án · 11. Cần ở lõi / lead ·
12. Tệp dùng chung · 13. Thuật ngữ mới

## 0. Tóm tắt

- Làn **không viết đường tiền**: cược qua `ILiveBetDesk`, mở/khoá/quyết toán/hoàn là người lái của lõi (AK 73 / RK 32), tip qua `TipAsync`.
- Làn viết: (1) `BaccaratLiveRules : ILiveRules` — đọc `result_raw` `W-P-<lá Con>-<lá Cái>-`, **dựng lại ván bằng luật thuần họ Baccarat**
  (`Games.Baccarat.Coup` + `ThirdCardRule`: điểm, bảng rút, đôi) và **đòi khớp** bên thắng + cờ đôi upstream; lệch ⇒ `null` (lõi huỷ-hoàn);
  (2) `BaccaratLiveGame : IC5LiveGame` (`bacca_77778`) — khung 100/101/103/104/106/114/117/118/406 dựng thuần từ `LiveTableView`;
  (3) CONFIG của bundle (một dòng `C5BundleCatalog`) — gồm `entries_ratio` lấy từ chính luật ⇒ client hiện đúng tỷ lệ server trả;
  (4) bàn ảo + chat bot + tip ảo + top ảo theo chuẩn đang chạy của 323 (vòng 4, main `8af75ae3`); (5) vá client họ B (đăng nhập, chat lịch sử
  rỗng, chuyển tab); (6) kiểm thuần vét cạn + 100.000 ván + host thật PG thật + e2e client thật với ván giả.
- **Không** migration, **không** dự án mới, **không** sửa `Program.cs`, **không** sửa bản Kim Tài (420).

## 1. Phạm vi và điều đã chốt

| # | Đã chốt | Nguồn |
|---|---|---|
| D1 | Lớp tiền Live chung; kết quả Dealer; không RNG, không cần gạt kết quả; phế 0 | THIET-KE-LIVE §1, §9 Q4 |
| D2 | Tip là tiền thật, về nhà cái, qua `TipAsync` (AK 74 / RK 33) | THIET-KE-LIVE §9 (13/11) |
| D3 | Chat của ta (phòng `baccarat_77778`), không chép chat upstream | §9 (13/11) |
| D4 | ~~Hũ 324 chỉ hiển thị~~ ⇒ **hũ THẬT như 305/306** (upstream báo nổ thì nổ, nhà cái trả người thật cửa nổ; khách ảo chỉ hiện) | chủ dự án 2026-11-17 (thay Q11) |
| D5 | Đăng nhập: vá client lấy phiên sảnh (không `loginAccessToken`) | §9 Q10 = B |
| D6 | Người / số người / tổng cược trên bàn = người của ta + khách bàn ảo (chỉ hiển thị); không số upstream | chuẩn 305/306/323 (chủ 13/11) |
| D7 | Chat bot giống người, tip ảo chỉ trên chat (0 dòng `game.live_chat`, 0 `game.live_tip`, 0 bút toán) | chuẩn 16/11 (main `8af75ae3`) |
| D8 | Video là của lõi (C3a.2, vá #38): làn không chạm vé, trang player, hàm video | HUONG-DAN §2.10 |

## 2. Kiến trúc và tệp

| Tầng | Tệp (mới) | Nội dung |
|---|---|---|
| Luật thuần | `backend/src/Games.Baccarat/Live/BaccaratLiveRules.cs` | `ILiveRules` của 324 |
| | `…/Games.Baccarat/Live/BaccaratLiveResult.cs` | đọc `result_raw` ⇒ `Coup` + cờ upstream; khớp hay không |
| | `…/Games.Baccarat/Live/BaccaratLiveGates.cs` | tên trên dây `player…banker_pair` ↔ cửa lưu 1..5 (= `Games.Baccarat.Gate`) |
| Host (thuần) | `backend/src/Platform.GameHost/Games/Baccarat/Live/BaccaratLiveFrames.cs` | mọi khung từ `LiveTableView` + giờ + trí nhớ seat; chọn pha (§4.1) |
| Host | `…/Baccarat/Live/BaccaratLiveGame.cs`, `BaccaratLiveSeat.cs`, `BaccaratLiveWire.cs`, `BaccaratLiveHosting.cs` | `IC5LiveGame` (324, `bacca_77778`), seat (lệnh 200/201/211/216/219/220), tên dây, đăng ký |
| | `…/Baccarat/Live/BaccaratLiveVirtualTable.cs`, `…Crowd.cs`, `…Chat.cs` (+ `BotOptions`), `…VirtualTop.cs` | bàn ảo, tên đám đông, bot chat + tip ảo, người đua xếp hạng (khuôn 323) |
| CONFIG | `backend/src/Platform.Infrastructure/Games/Baccarat/Live/BaccaratLiveConfig.cs` | `Keys(C5Urls)` cho `C5BundleCatalog` (ở Infrastructure vì `C5Urls` ở đó; Api đọc catalog) |
| Đăng ký | `LiveRulesCatalog.cs` `[324] = new global::Games.Baccarat.Live.BaccaratLiveRules(),` · `LiveGameCatalog.cs` `services => Baccarat.Live.BaccaratLiveHosting.AddBaccaratLive(services),` · `C5BundleCatalog.cs` `new("c5_baccaratlivestream", Baccarat.Live.BaccaratLiveConfig.Keys),` | mỗi chỗ MỘT dòng |

- Phụ thuộc: `Games.Baccarat` chỉ `Platform.Core` (đã có); Infrastructure và GameHost đã tới `Games.Baccarat`. Luật Live **tái dùng**
  `Card`, `Coup`, `ThirdCardRule`, `Gate` (thuần, đã kiểm của Kim Tài); **không** dùng `Paytable` của Kim Tài (tỷ lệ khác — §3, Q1).
- **Họ / bản (Q13):** Kim Tài (420) là bản đầu của họ, mã đang ở tầng họ (`Games.Baccarat/*.cs`, `GameHost/Games/Baccarat/*`). CLAUDE.md §2
  bảo bản thứ hai đến thì tách bản đầu vào thư mục riêng; nhưng bản Live là ngoại lệ (lớp tiền chung, không dùng bảng/kho ván của họ) và
  prompt làn cấm sửa mã Kim Tài đang chạy prod ⇒ đề xuất **không tách** trong làn này; Live nằm ở `…/Baccarat/Live`.

## 3. Luật — `BaccaratLiveRules`

- `GameId` 324. `Gates` = 1..5 theo `Games.Baccarat.Gate` (Player 1, Banker 2, Tie 3, PlayerPair 4, BankerPair 5); dây: `player`,
  `banker`, `tie`, `player_pair`, `banker_pair` (DEF:73-79), so đúng từng ký tự.
- **Đọc `result_raw`** (`BaccaratLiveResult.TryRead`), đòi tất cả, thiếu một ⇒ `null`:
  1. Đúng dạng `W-P-<Con>-<Cái>-` (5 phần tách `-`, phần cuối rỗng — prod: đuôi luôn rỗng, HOP-DONG §9; đuôi khác ⇒ `null`).
     `W ∈ {1,2,3}`, `P ∈ {0,1,2,3}` (`1` Con đôi, `2` Cái đôi — đã xác minh trên dòng prod).
  2. Mỗi bên 2–3 lá `sXvY` (`X ∈ 1..4`, `Y ∈ 1..13`, không số 0 đầu, không ký tự lạ).
  3. `new Coup(con, cái)` không ném — tức **bảng rút lá thứ 3 đúng** (lá thứ 3 có ⇔ luật rút).
  4. `Coup.Winner == W` và cờ đôi theo lá == `P` (`1` Con đôi, `2` Cái đôi, `3` cả hai). Đôi = cùng hạng (`Coup.PlayerPair` /
     `BankerPair`) — đúng định nghĩa upstream trên cả 5768 dòng prod (Q2).
- **Lệch ⇒ ván không quyết toán tự động**: `Returns` trả `null` ⇒ lõi đóng băng `UnreadableResult` và hoàn (THIET-KE-LIVE §5.6); lõi
  đã ghi log "kết quả không đọc được", đối soát `LivestreamRoundPaidAsItsResultSays` không bao giờ trả theo đoán (Q3).
- **`Returns`** (phần vạn, gồm vốn), theo bảng chủ chọn ở Q1 — đề xuất A = mặc định client:

  | Cửa | Thắng khi | Trả (A, đề xuất) | Hoà |
  |---|---|---|---|
  | Con | W = 1 | 20 000 | 10 000 (hoàn) |
  | Cái | W = 2 | 19 500 | 10 000 (hoàn) |
  | Hoà | W = 3 | 100 000 | — |
  | Con Đôi | cờ Con đôi | 130 000 | theo cờ |
  | Cái Đôi | cờ Cái đôi | 130 000 | theo cờ |

  Ván thua: 0. Mọi cửa luôn có giá trị (lõi đòi).
- `Limits` (đề xuất Q4): `LeastBet` 10 000, `StakeUnit` 10 000 (phỉnh nhỏ nhất, CTL:236), `MostPerGate` 500 000 000 (client chặn, BB:78),
  `MostPerRound` 2 500 000 000 (5 cửa × 500M). `ExclusiveGates` rỗng (client không cấm cược cả Con lẫn Cái — Q4). `RakeBp` 0.
- `ListedReturns`: map cửa ⇒ phần vạn khi THẮNG — nguồn duy nhất cho `entries_ratio` của CONFIG (§8.1).
- `GateWords`: Con · Cái · Hoà · Con Đôi · Cái Đôi (cùng chữ Kim Tài, `HistoryRounds.cs:1311-1317`). `ResultWords`: các cửa thắng nối
  `", "` như Kim Tài (`HistoryRounds.cs:410`), vd. `Con, Con Đôi`; chuỗi không đọc được ⇒ nguyên văn.

## 4. Kể ván (`BaccaratLiveFrames`, thuần, `TimeProvider` của host)

### 4.1 Pha client từ bàn host đọc (khuôn 323, `THIET-KE-BAU-CUA-LIVE.md` §4.1)

D = ván Dealer mới nhất, R = ván ta mới nhất, `t = R.ClosesAt − now`.

| Bàn | Kể | `state` | `timer` | `cards` |
|---|---|---|---|---|
| R của D, `R.Status = Open`, `t ≥ 1 s` | D | `betting` | `⌊t⌋` | vắng |
| R của D, còn lại; D chưa có kết quả | D | `locked` | 0 | vắng |
| D có kết quả đọc được | D | `showResults` + `result` | **vắng** (như upstream) | `{P:[…], B:[…]}` lá cuối |
| D mới, chưa có ván ta, còn có thể mở | ván trước, nguyên trạng | như ván trước | 0 | như ván trước |
| D mới, không thể mở (vào muộn, công tắc đóng) | D | `locked` | 0 | vắng |

- Khoá trên client không bao giờ muộn hơn lõi: `betting` chỉ khi còn ≥ 1 s, khung 101 ít nhất mỗi giây (nhịp tim) ⇒ đếm ngược chạy về 0
  ở **giờ khoá của ta** (Dealer − 3 s, `Live:Betting:CloseMargin`) — người chơi không bấm được rồi bị từ chối hàng loạt (Q10).
- Mọi 101 mang `roundId = "77778-<D#>"` và `lastRoundId = "77778-<số ván Dealer trước>"` (kết quả mới nhất khác D trong `view.Results`, không
  có thì `D# − 1`) — như upstream, `lastRoundId` là ván TRƯỚC cả lúc `showResults` (HOP-DONG §3.0) ⇒ phép thử CTL:600-602 không đúng, hoạt
  cảnh kết quả chỉ chạy một lần từ 104. Hai số Dealer khác nhau cùng số chữ số không bao giờ chứa nhau; khi số chữ số tăng
  (`1000000` sau `999999`) cũng không.
- `changingDealer` / `tableClosed` / 111: không gửi ở v1 — gương ván không có tín hiệu đổi Dealer / shoe; 6 phút bắt cũng không gặp.
- `cards` chỉ có lúc kết quả: gương ván không giữ lá đang chia (Q8) ⇒ điểm hiện trên video lúc kết quả, không theo từng lá như upstream (upstream
  lật bốn lá đầu rồi từng lá thứ 3 cách nhau ~10 s trong `locked`).

### 4.2 Khung

| Khi | Khung |
|---|---|
| Lần kể đầu | 100 `{code, user: DisplayName, tableId:"77778", chatRoomId:"baccarat_77778", history, userBets?}` rồi 101 |
| Mỗi thay đổi và mỗi nhịp tim | 101 `{code, roundNumber, state, timer, dealerName, players, tableBets, jackpotAmounts:{jackpot}, cards?, result?, roundId?, lastRoundId?}` |
| D có kết quả và R của nó đã kết (quyết toán / hoàn / không có R) | 104 `{code, roundId, result, win_options, win:{…}, isJackpot}` cho **mọi** socket (`isJackpot` = cờ nổ upstream của gương ván; người cược có phần hũ thì `win.jackpot`, của lõi), một lần mỗi (socket, D#); `win_options` = cửa thắng theo luật (như upstream); người cược: `win` từ vị thế (`StandingAsync`, sau COMMIT), người khác / ván hoàn: `win:{}` (client vẫn gọi refresh-money ⇒ thấy tiền hoàn) |

- `history`: **10 ván** đầu của `view.Results` (mới nhất trước, như client cần — CTL:544-549; upstream gửi đúng 10, HOP-DONG §3.0), chỉ chuỗi
  luật đọc được. Cầu dài thêm theo từng 104 trong phiên — như hành vi gốc.
- `tableBets`, `players`: tổng/số người của ta (`Totals`, `Players`) + khách ảo (D6); `tableBets` luôn có (rỗng `{}` được).
- `roundNumber` = `D.SessionId`; `dealerName` = `D.DealerName ?? ""`; `jackpotAmounts.jackpot` theo Q5 (luôn có — CTL:639).
- 104 `win`: mỗi cửa thắng ⇒ `⌊Σ cược cửa × Returns[cửa] / 10 000⌋` (gồm vốn); tự khẳng định Σ = `Returned` của vị thế, lệch ⇒ `win:{}` +
  log (HUONG-DAN §2.5). Hoà: `win.player`/`win.banker` = tiền hoàn (khớp "+cược" client tự vẽ, BB:58-66).
- Trí nhớ seat (khuôn `BauCuaLiveSeat`): đã mở chưa; tổng của mình đã kể (103) theo ván; ván đã kể 104; đọc vị thế ván cũ một lần khi R đổi.

## 5. Lệnh

| code | Xử | Trả |
|---|---|---|
| 200 | `bets[]` ⇒ (cửa, tiền) — dòng lạ (cửa không biết, tiền không nguyên dương, > 2^53) ⇒ từ chối cả lệnh; `ILiveBetDesk.BetAsync` | `Taken`/`AlreadyTaken` ⇒ 103 `{bets: tổng của mình theo cửa}` · `Refused` ⇒ 406 `{message}` lời Việt theo `Refusal` (Q11) · `NoRound` ⇒ 406 "Hết thời gian cược!" · `Busy` ⇒ 406 "Hệ thống bận, thử lại" · `MayBeTaken` ⇒ không gì (lần kể kế + refresh-money nói thật, HUONG-DAN §2.4) |
| 201 | `amount` phải là một quà của trang (1K…20M, HUONG-DAN §2.6) ⇒ `TipAsync` | `Taken` ⇒ không khung (dòng `DEALER_TIPS` của lõi làm client refresh-money, CC:125) · `Refused` ⇒ 406 lời Việt · `Unknown` ⇒ không gì |
| 211 | `ReadPlayerRoundsAsync(324, mình, 0, N, inPlayToo:false)` (N = 20, Q12) | 106 `{bets:[…]}`: mỗi ván mỗi cửa một dòng liền nhau; `status` `WIN`/`LOSE` theo ròng; `winAmount` gồm vốn theo luật; ván hoàn bỏ (không có `roundResult`) |
| 216 | `ReadTopTippersAsync(324, 10)` | 114 `{data:[{displayName, amount}]}` — luôn trả (rỗng cũng là mảng): không có 114 thì chat không mở |
| 219 / 220 | lịch sử hũ (của lõi) | 117: trang 4 lần nổ lõi đã ghi (`LiveJackpotStore.ReadSunwinPopsAsync`, mới nhất trước; `id` = số ván Dealer) / 118: người trúng của lần nổ ở bàn ta, 7 một trang (`ReadPopAsync`); chưa có lần nổ ⇒ trang rỗng |
| khác | bỏ qua | — |

`gameId` / `tableId` trong lệnh: không tin (lõi định tuyến theo URL); chỉ đọc các ô của lệnh.

## 6. Vào giữa ván, vào lại, ván hoàn

- Vào giữa ván: 100 (`userBets` = tổng của mình trên R nếu R đang mở/khoá) + 101 ⇒ client vẽ cược của mình và đếm ngược còn lại.
- Vào lại (socket mới sau 6 s im lặng, chuyển tab): như vào giữa ván; 104 của ván đã kết trước khi vào không gửi lại (cầu lấy từ `history`).
- Ván hoàn (không kết quả 10 phút, kết quả trước giờ khoá, kết quả lệch luật, `live-void`): 104 `{result: <nếu có, chỉ khi luật đọc được>,
  win:{}}` — không có kết quả thì không 104, bàn sang ván kế; số dư hiện qua refresh-money của 104 / 103 kế.

## 7. Bàn ảo, chat, tip, xếp hạng (chuẩn 323 vòng 4, main `8af75ae3`)

- **Bàn ảo (D6):** khách đứng (không ghế, không ví, 0 dòng DB, 0 sổ cái), kế hoạch thuần theo số ván Dealer: phỉnh của khách cộng vào
  `tableBets` và `players`, mọi phỉnh trước 90 % thời gian cược của ta; tên đám đông `Crowd__Uses__324__Guests__*`. Số khách / phỉnh: Q6.
- **Chat bot:** khách bàn ảo nói ở phòng `baccarat_77778` (`ILivestreamChat.Tell`, chỉ RAM host): gọi cửa vừa cược, phản ứng sau 104,
  câu vu vơ theo buổi (`ILiveChatClock.NowPart()`, câu khuya chỉ ra ban khuya), **đọc cầu thật** từ `view.Results` (bệt Con/Cái ≥ 4, vừa
  gãy, 1-1, nhiều Hoà, vừa ra đôi — chỉ nói khi cầu có thật), câu với dealer xưng em/chị, gọi **tên riêng** của `dealerName` chỉ khi là tên
  người (không bao giờ chữ "dealer"; "Dealer 05" ⇒ câu không tên), slang chủ duyệt qua `BotPersonas.SlangChance`; nhịp dồn quanh kết quả,
  trần `Baccarat:Live:Bots:ChatPerMinute`. **Không rep nhau** (chủ bỏ ở vòng 3, 16/11 — prompt làn còn ghi "rep nhau 5–10 s": theo quyết
  định mới nhất, Q7).
- **Tip ảo:** `ILivestreamChat.TellTip(324, tên, tiền)` (chỉ chat), lượt `TipEverySeconds` (đề xuất 12 ⇒ 12–18 s như 323; prompt ghi 25–40
  s — Q7), tỉ trọng 1K 60 % · 5K 28 % · 10K 10 % · 20K/50K 1 %, ~25 % lượt là tràng cùng một quà nhỏ 2–8 lần cách 0,5–2 s, trần riêng
  `TipsPerMinute`. Chốt chặn: ca host đếm 0 dòng `game.live_chat` / `game.live_tip` / giao dịch RK 33 do khách ảo (đột biến thử).
- **Chuỗi lời của họ B** (`BACK_MESSAGE`, `DEALER_TIPS` `"<tiền>-<nhãn>"`): lõi kể; làn không giới hạn từ (họ B không cắt từ dài) nhưng giữ
  câu ≤ 100 ký tự (ô nhập).
- **Xếp hạng:** `IC5VirtualRacers` của 324 (20 tên đua một ngày, chỉ trong câu trả lời ranking; lõi trộn người thật) — như 323.
- Công tắc cấu hình (không phải công tắc game): `Baccarat__Live__Bots__Enabled`, `ChatEnabled`, `ChatPerMinute`, `TipEverySeconds`,
  `TipsPerMinute`, `VirtualTopEnabled`; khoá compose chỉ của 324.
- 🔴 **Nhịp chuẩn C5 (đổi 2026-11-17, lead "unblock #7"):** chủ chốt số của Techplay (321/329) cho MỌI game C5 — nhịp đầu (của 323) chỉ
  ~1 câu/phút, không bao giờ chạm trần 4 ("chat ảo RẤT ít"). Nay: câu vu vơ / câu với dealer mỗi 10–20 s (`IdleEvery` 10 s), dồn tối đa 5
  (`MostBurst`), gọi cửa 40 ‰, phản ứng 40 ‰, đọc cầu 55 % (`BoardReadChance` 550 ‰), trần `ChatPerMinute` 20 (mặc định + compose), 9/10
  khách của ván cược (`BetChance` 0,9), khách `Crowd__Uses__324__Guests__Size` 500 ở 15 phút (phần tên +0,019 của 25.000). Không đổi: tip,
  tên dealer, bảo trì (lõi làm đợt sau), `LeastBalance` 50.001 (lõi #6). Đo (nửa giờ ván 1 phút, đồng hồ giả): 17 khách 5,86 câu/phút, 60 ⇒
  8,11, 500 ⇒ 18,11; không phút nào quá trần + dồn.

## 8. Nối client

### 8.1 CONFIG (`BaccaratLiveConfig.Keys`, `GET /gw/live/c5/config/c5_baccaratlivestream`)

| Khoá (INIT:48-59) | Giá trị |
|---|---|
| `c5_bacclive_ws_url` | `C5Urls.GameSocket` (đường trần — client tự thêm `?token=…`) |
| `c5_bacclive_chat_ws_url` | `C5Urls.ChatSocket` |
| `api_domain` | `C5Urls.ApiDomain` (`https://host/`; client thêm `id`) |
| `sub_api_domain` | `https://host/api100/` — dựng từ `ApiDomain`, có bài khẳng định `sub_api_domain + "gameapi/public/user/refresh-money" == C5Urls.RefreshMoney` và `… + "gameapi/public/ranking?gameId=" == C5Urls.Ranking` |
| `sport_domain` | `C5Urls.SportDomain` |
| `c5_bacclive_stream_token_api_url` | `C5Urls.StreamToken` (URL của lõi; vé vẫn là việc của lõi) |
| `entries_ratio` | `{player, banker, tie, player_pair, banker_pair}` = `ListedReturns / 10 000` (2, 1.95, 10, 13, 13 nếu Q1 = A) — bài vàng khẳng định khớp `Returns` |

Không gửi `stream_name`, `stream_group_id` (mặc định bundle khớp `C5GameOptions`), không gửi `c5_bacclive_video_url_app` (khoá video —
HUONG-DAN §2.10). CONFIG chỉ ASCII (lõi chốt).

### 8.2 endpoints.json (chỉ khoá của bundle)

`c5_baccaratlivestream.CONFIG_URL` = `/gw/live/c5/config/c5_baccaratlivestream`; bảy khoá kia để `""` (CONFIG thắng; `STREAM_VIDEO_URL`
chỉ bản native).

### 8.3 Vá client (số vá lead cấp; nhánh `live-baccarat/client` từ `origin/main` repo client `1e2b2e25`; worktree `H:\client-live-baccarat`)

Thống nhất với làn Sicbo (322, cùng họ B — đã nhắn 2026-11-16):
1. **Đăng nhập (kỹ thuật, Q10 = B)** — `INIT.getLoginInfo` (INIT:61-69): lấy `localStorage.user_token` / `refresh_token` của sảnh vào `GB`,
   `GB.tokenExpireTime = Date.now() + 12 h` (≥ hạn vé agent; vé chết sớm thì lõi gửi 400 ⇒ trang tự xin vé), rồi `getAgentLoginAccessToken()`.
2. **Chat lịch sử rỗng (lỗi gốc, như #36/#37)** — `CC.onFetchChatBox` (CC:118-122): lịch sử rỗng ⇒ `loadChatHistory([])` để bật dàn trang lần
   đầu; dòng mới vẽ được. Kiểm thêm lỗi vẽ lặp dòng (#35) trên client thật: hộp chat này dùng vòng ô `shift/push` + toạ độ tính tay (CV:56-130),
   khác Bầu Cua — chỉ sửa nếu e2e thấy lặp.
3. **Chuyển tab (người chơi thấy khác — Q14, kiểu #41)** — `CTL.onHideGame/onShowGame` (CTL:299-317): ẩn chỉ đóng socket game + chat, giữ
   iframe; hẹn 2 phút giải phóng video (kiểm thêm `Date.now()` khi hiện); hiện lại nối ngầm, màn tải chỉ khi sau ~4 s chưa có 100; 100 kế
   không xin vé video mới khi iframe còn. Bundle không có tín hiệu "video dừng" ⇒ mốc 2 phút là đường hồi duy nhất.
4. Không đụng hàm video của #38 (`getLiveStreamToken`, `loadAutoSoundVideo`, `getWebViewUrl`), tên thuộc tính prefab, hàm prefab gọi, uuid,
   sự kiện. Không vá URL refresh-money / ranking (HOP-DONG §6).

### 8.4 Video

Lõi phục vụ vé (`/gw/live/c5/stream-token`, so `groupId`+`streamId` với `C5GameOptions` 324) khi công tắc 324 mở. Chứng minh Dealer phát trong
client thật trên tên miền ta: chỉ được trên prod sau khi lead mở công tắc (vé ràng tên miền operator, V-B) — mục trong hướng dẫn thử; cục bộ
e2e dùng trang player giả như 323.

## 9. Kiểm và plan

Mỗi bước một commit, ghi `NHAT-KY.md`; chỉ chạy lớp của làn, tuần tự; đọc dòng `total` ≠ 0.

1. **G1 luật** → `BaccaratLiveResult`, `BaccaratLiveGates`, `BaccaratLiveRules`, dòng `LiveRulesCatalog` → verify:
   - `BaccaratLiveRulesTests` (thuần): **vét cạn bảng rút** — mọi (điểm 2 lá Con 0–9) × (điểm 2 lá Cái 0–9) × (lá thứ 3 Con: không / 13 hạng)
     × (lá thứ 3 Cái: không / 13 hạng), mỗi tổ hợp dựng chuỗi upstream: đúng bảng ⇒ đọc được và `Returns` đúng từng cửa; sai bảng (thiếu/thừa lá
     thứ 3) ⇒ `null`; W sai, P sai ⇒ `null`; dạng hỏng (thiếu phần, chất 0/5, giá trị 0/14, số 0 đầu, khoảng trắng, chữ hoa) ⇒ `null`.
   - **Tính chất trên 100.000 ván** từ shoe 8 bộ rút bằng nguồn tất định: chuỗi dựng ⇒ đọc lại đúng ván; `Returns` = bảng §3 tính độc lập
     (không qua `Coup`); không ván nào trả > 13×; tỷ lệ trả mỗi cửa ≤ 1 (lợi nhà).
   - `Limits.AreSound`; `ListedReturns` khớp `Returns` ván thắng.
   - **Hiện vật:** chạy `TryRead` trên MỌI `result_raw` 324 của prod (xuất chỉ-đọc từ phiên game-live/lead) ⇒ số dòng, số đọc được, danh sách
     dòng lệch (mong đợi 0) ghi vào NHAT-KY.
   - Đột biến (ĐỎ rồi khôi phục, sha256 khớp): Cái 19 500 → 20 000; Hoà không hoàn Con/Cái; bỏ kiểm W khớp lá; bỏ kiểm bảng rút; đôi theo P
     upstream thay vì lá (khi lệch).
   - **XONG 2026-11-17:** `BaccaratLiveRulesTests` 54/54 (cả dự án `Games.Baccarat.Tests` 156/156): 19 600 ca bảng rút (5356 được chia — đếm lại
     ngoài bằng Python), 338 cặp hai lá đầu, 100.000 ván shoe 8 bộ (tỷ lệ trả mỗi cửa trong 5 sai số chuẩn của xác suất chính xác), **5768/5768
     kết quả prod** (`tests/Games.Baccarat.Tests/TestData/live-324-results.csv`: đọc được, viết lại đúng từng ký tự, đếm W/P khớp bộ kiểm Python),
     10 lần nổ hũ upstream đều K + 9 cùng chất, 27 chuỗi hỏng ⇒ `null`. Đột biến 5/5 ĐỎ (4 · 3 · 4 · 4 · 2 bài). `Platform.Architecture.Tests`
     75/75. Dòng `LiveRulesCatalog` `[324]`.
2. **G2 khung + kể ván** → `BaccaratLiveFrames`, `Game`, `Seat`, `Wire`, `Hosting`, `Config`, dòng `LiveGameCatalog` + `C5BundleCatalog` → verify:
   - `BaccaratLiveFramesTests` (thuần): bảng pha §4.1 từng hàng; 101 luôn có `tableBets`, `jackpotAmounts`, `roundId`/`lastRoundId` dạng
     `A-B` với `lastRoundId` là ván trước (phép thử CTL:600-602 sai ở mọi pha), `showResults` không `timer`; `history` 10 ván mới nhất trước; 104 `win` gồm vốn, Hoà hoàn; 106 dòng liền nhau ≤ 5/ván,
     không ván hoàn; tên ô đúng từng ký tự (so từng ô, không so cả chuỗi JSON — chữ có dấu thành `\uXXXX`).
   - `BaccaratLiveConfigTests`: CONFIG qua `atob` nguyên vẹn, ASCII, đủ khoá §8.1, `entries_ratio` khớp luật, `sub_api_domain` dựng đúng hai URL.
   - `SocketGatewayTests.BaccaratLive` (host thật + PG `C:\pg-test:55433` + `LiveFakeFeed`, một host gom các ca): vé ⇒ 100 + 101 `betting`;
     200 ⇒ 103 + số dư đọc bằng `SELECT` sổ cái; cửa lạ / dưới tối thiểu / quá 500M / thiếu tiền ⇒ 406, sổ không đổi; khoá ⇒ 101 `locked`;
     kết quả ⇒ 101 `showResults` + 104 (người cược `win` đúng, người xem `win:{}`); Hoà ⇒ Con/Cái hoàn; kết quả lệch luật ⇒ ván hoàn + 104
     `win:{}`; 211 ⇒ 106; 216 ⇒ 114 mảng; 219 ⇒ 117 rỗng; 201 tip ⇒ số dư −quà, dòng `DEALER_TIPS` ở socket chat; vào lại giữa ván ⇒ 100
     có `userBets`; tip ảo + chat bot ⇒ 0 dòng chat/tip/giao dịch; đối soát `Livestream*` sạch sau ca. Chỉ JSON (client không MessagePack).
   - `BaccaratLiveVirtualTests`, `BaccaratLiveChatTests`, `BaccaratLiveVirtualTopTests` (thuần, khuôn 323).
   - Đột biến: 101 thiếu `jackpotAmounts`; `betting` khi còn < 1 s; 104 chỉ cho người cược; khách ảo phỉnh sau giờ khoá; tip ảo ghi
     `game.live_chat`; 216 không trả 114 khi chưa ai tip.
   - **G2a XONG 2026-11-17:** `BaccaratLiveFrames` (cảnh + mọi khung, thuần), `BaccaratLiveSeat`, `BaccaratLiveGame`, `BaccaratLiveWire`,
     `BaccaratLiveHosting` (phòng chat `baccarat_77778`: 50 001 / 100), `BaccaratLiveConfig` (`Platform.Infrastructure/Games/Baccarat/Live`); dòng
     `LiveGameCatalog` + `C5BundleCatalog`. Seat không đọc số dư (trang chỉ đọc REST refresh-money; không bao giờ gửi 102). Kiểm:
     `BaccaratLiveFramesTests` 15/15, `BaccaratLiveConfigTests` 1/1 (CONFIG qua `atob`, `sub_api_domain` + đường = đúng URL lõi, `entries_ratio`
     = luật), `SocketGatewayTests.A_baccarat_live_page_…` 1/1 (host thật + PG thật ~71 s: 100/101/103/104/106/114/117/118/406, trả đúng từng
     xu, Hoà hoàn Con, kết quả lệch lá ⇒ ván hoàn + không 104, chat, tip tiền thật, ranking, đối soát `Livestream*` sạch). Đột biến 4/4 ĐỎ:
     101 thiếu `jackpotAmounts` (3), `betting` dưới 1 s (1), `lastRoundId` = ván này (7), 104 chỉ cho người cược (bài host). Luật nổ hũ
     `PoppedGates` (thêm vào G1): 157/157 `Games.Baccarat.Tests`; đột biến "nổ cửa Con bất kể bên thắng" (4) và "K + 9 khác chất" (3) ĐỎ.
   - **G2b XONG 2026-11-17:** `BaccaratLiveCrowd` (+ `BaccaratLiveBotOptions`, `BaccaratLiveCrowdRoster` đọc tên qua `BaccaratHistoryStore(…, 324)`
     của họ), `BaccaratLiveVirtualTable` / `BaccaratLiveVirtualPlan` (khách chọn MỘT cửa Con hoặc Cái, đôi khi thêm Hoà/đôi; phỉnh của trang;
     mọi phỉnh trước 90 % cửa sổ; tiền ~85–95 % ở hai cửa chính như bản bắt), `BaccaratLiveVirtualTop` (`IC5VirtualRacers`, 20 tên, người dẫn
     200–800 tr). Chung: `BotAudience` thêm `324 => 100`; `CrowdComposeTests` thêm công tắc top ảo của 324 (17); compose `Baccarat__Live__Bots__*`,
     `Crowd__Uses__324__*` (60 khách, 6 phút; 20 người đua). Kiểm: `BaccaratLiveVirtualTests` 5/5, `CrowdComposeTests` + `BotAudienceTests` xanh.
     Đột biến 2/2 ĐỎ: phỉnh sau giờ khoá, khách cược cả hai cửa.
   - **G2c XONG 2026-11-17:** `BaccaratLiveChat.cs` — `BaccaratLiveAudience`, `BaccaratLiveChatComposer` (gọi cửa, phản ứng, vu vơ theo buổi,
     slang chủ duyệt, đọc cầu thật: bệt ≥ 4 · vừa gãy · 1-1 · Hoà dày · đôi; dealer chỉ em/chị + tên riêng, không chữ "dealer"; tip ảo 1K–50K +
     tràng), `BaccaratLiveChatPace` (khuôn 323: không rep, trần câu + trần tip riêng), `BaccaratLiveBotChatter` (`chat.Tell`/`TellTip`). Kiểm:
     `BaccaratLiveChatTests` 18/18, bài host khách + tip ảo 1/1 (0 dòng chat/tip/cược của khách, 0 giao dịch, đối soát sạch). Đột biến 5/5 ĐỎ.
     Khai báo `ILiveJackpotRules` gỡ tới bước B của lõi (giữ `PoppedGates` + bài kiểm).
   - **G2d XONG 2026-11-17 (sau khi gộp `origin/main` có phần A hũ C5 của lõi):** cảnh mang `IsJackpot` (cờ upstream, chỉ khi kết quả hiện);
     104 `isJackpot` cho mọi trang + `win.jackpot` = phần ví của chính người chơi (`ReadPopAsync`, đọc hỏng ⇒ 104 chờ lần kể sau); 219 ⇒ 117 từ
     `ReadSunwinPopsAsync` (4 một trang, bỏ lần nổ không có số hay lá không đọc được); 220 ⇒ 118 người trúng ở bàn ta (7 một trang, người
     được 0 không hiện). Kiểm: `BaccaratLiveFramesTests` 18/18 (+3), bài host trang 1/1 (ván giả có `is_jackpot` ⇒ 104 `isJackpot: true`,
     `win` chỉ cửa; lần nổ chèn như bộ ghi của lõi ⇒ 117 đúng từng ô, 118 rỗng; đối soát `Livestream*` sạch). Đột biến 4/4 ĐỎ: 104 không bao
     giờ nổ; cờ nổ khi đang cược; lần nổ không số hiện là 0; người được 0 vẫn liệt kê.
   - **G3 + G4 XONG 2026-11-17:** client `live-baccarat/client` @ `68db3ad8` (#48 `5bc293c1` + `68db3ad8`, #49 `7d17970d`) build tái lập 1.083 s,
     `dirty: false`, dấu vá có trong mã đã build (VA-CLIENT.md). e2e client thật cục bộ `e2e/baccaratlive-local.mjs` + `-flow.mjs`: 27/27, bàn ảo
     28/28. G4 tìm ra lỗi chat trùng dòng khi nối lại (lịch sử vẽ chồng) — sửa trong #48, chốt e2e đỏ trên bản build trước sửa. Hướng dẫn thử:
     `HUONG-DAN-THU-BACCARAT-LIVE.md`.
3. **G3 client** → vá §8.3 + endpoints.json, build tái lập (`tools/build-web.ps1`, không chạy khi Cocos khác đang mở) → verify: `git diff`
   repo client chỉ chạm đúng tệp; mã đã build có các dấu vá (grep); trang cục bộ tới 100.
4. **G4 e2e client thật cục bộ** (khuôn `e2e/baucualive-local.mjs` + flow; ván giả `live-fake-round 324 --result …`) → vào bàn từ sảnh, cược
   (chip, đặt lại, x2), "Ngưng đặt cược!" trước giờ khoá của ta, kết quả + "+tiền", số dư khớp sổ từng bước, ván Hoà (hoàn), cầu cập nhật, lịch
   sử 106, chat + tip thật + tip ảo, vào lại giữa ván, ván hoàn (`live-void`), chuyển tab giữ video (trang player giả) → verify: bảng khung đã
   bắt + `SELECT` sổ cái + ảnh chụp; viết `HUONG-DAN-THU-BACCARAT-LIVE.md`.
5. **G5 bàn giao** → gộp `origin/main`, build cả solution, chạy lại các lớp của làn, đẩy `origin game/live-baccarat`, nhắn lead (commit, số
   bài, đột biến, tệp dùng chung, nhánh client + commit, tên đám đông dời của gid > 324).

## 10. Câu hỏi cho chủ dự án (đề xuất in đậm) — **CHỐT 2026-11-17: chủ dự án "duyệt theo đề xuất" (mọi dòng in đậm)**

🔴 **ĐỔI 2026-11-17 (chủ dự án, qua lead): hũ 324 là HŨ THẬT** — "3 game trước sao thì mấy game còn lại như thế" (như 305/306,
`THIET-KE-LIVE.md` §5.14): upstream báo nổ (`isJackpot` của 104) thì ta nổ, nhà cái trả người thật cược cửa nổ, khách ảo chỉ hiện. Thay Q11 cũ
và Q5 (số hũ vẫn là số upstream — meter `jackpotAmounts.jackpot`). Lõi Live làm feed + tiền hũ C5 chung (descriptor 324: meter, không slot,
`isJackpot` ở 104 — làn gửi khung thật 2026-11-17); làn cài `ILiveJackpotRules.PoppedGates` = cửa BÊN THẮNG khi hai lá đầu của nó là K + 9
cùng chất (118 thật: chỉ cược cửa thắng được chia theo tiền cược) và cắm khung hũ (101 số hũ, 104 `isJackpot` + `win.jackpot`, 117/118 lịch
sử) khi lõi có API. **Đã cắm 2026-11-17 (G2d)** trên phần A của lõi (`34795fb2`): 101 hiện số hũ upstream, 104 `isJackpot` theo cờ
upstream, 117/118 đọc kho lần nổ của lõi; lần nổ của 324 chỉ được ghi và chia khi luật khai `ILiveJackpotRules` (thêm lại ở bước B). **Lead 2026-11-17:** đồng ý Q13 — không tách
Kim Tài (lớp tiền Live chung, không kho ván của họ; mã 420 đang chạy prod không sửa) ⇒ 420 ở tầng họ `Games.Baccarat`, Live ở `Baccarat/Live`;
số vá client **#48** (đăng nhập bằng phiên sảnh + chat lịch sử rỗng) và **#49** (chuyển tab giữ video, kiểu #41).

| # | Câu hỏi | Đề xuất |
|---|---|---|
| Q1 | Bảng trả (gồm vốn) | **A: như client hiện mặc định — Con 2, Cái 1.95, Hoà 10, mỗi đôi 13** (lợi nhà: Hoà ~4,8 %, đôi ~2,9 %) — **upstream trả đúng vậy** (khung 109/118 thật: × 2, × 1,95, × 13 gồm vốn; HOP-DONG §5). B: như Kim Tài — Hoà 9, đôi 12 (client hiện theo CONFIG) |
| Q2 | Đôi là cùng hạng hay cùng điểm (10 + K)? | **Đã giải bằng dữ liệu:** upstream tính **cùng hạng** trên cả 5768 dòng prod (HOP-DONG §9) = `Coup.PlayerPair` của họ; lá và cờ phải khớp. Chủ chỉ cần biết, không phải chọn |
| Q3 | Kết quả upstream lệch lá (bên thắng / đôi / bảng rút) | **Không quyết toán: ván hoàn qua lõi + log bất thường** (không bao giờ trả theo một trong hai) |
| Q4 | Giới hạn | **Tối thiểu 10K, bội 10K, tối đa 500M một cửa, 2,5 tỷ một ván; được cược cả Con lẫn Cái** (client không cấm) |
| Q5 | ~~Số hũ hiện khi hũ chỉ hiển thị (Q11)~~ — **thay bằng hũ thật 2026-11-17, xem trên** | **A: số hũ upstream** (~118 triệu lúc bắt, nổ mỗi 1–4 giờ khi bên thắng có K + 9 cùng chất) — cần lõi ghi `jackpotAmounts.jackpot` của 101 vào gương ván (§11); popup lịch sử hũ (117) liệt kê các ván Dealer có điều kiện nổ (làn tự nhận ra từ `result_raw`) với số hũ đã ghi; 118 không người trúng; **không bao giờ nổ / trả cho người của ta** (`isJackpot` false). B: số ảo của làn (tự vẽ thêm). C: một số cố định trong cấu hình, lịch sử rỗng |
| Q6 | Bàn ảo | **Như 323: 60 tên khách, ở 6 phút, phỉnh 10K–5M theo tỉ trọng, số khách theo độ đầy trong ngày** (**đổi 17/11: 500 khách, 15 phút, 9/10 cược — chuẩn C5, §7**) — chủ chỉnh số (tham khảo upstream lúc bắt: `players` ~505, tổng Cái ~32 tr, Con ~32 tr, Hoà ~3,6 tr, mỗi đôi ~2,1 tr một ván) |
| Q7 | Chat bot / tip ảo | **Theo chuẩn mới nhất trên main (vòng 3–4, 16/11): không rep, không chữ "dealer", tip 12–18 s + tràng, `ChatPerMinute` 4** (prompt làn còn ghi rep + 25–40 s) — **đổi 17/11: nhịp chuẩn C5, trần 20 (§7)** |
| Q8 | Điểm lá lúc đang chia | **v1: điểm hiện lúc kết quả** (gương ván không giữ lá đang chia); muốn từng lá như upstream thì lõi phải ghi `cards` của 101 (§11) |
| Q9 | Cầu nhiều hay một shoe | **Đã giải bằng khung thật:** 100 gửi 10 ván như upstream, cầu dài thêm theo 104; không có tín hiệu shoe ⇒ không xoá cầu giữa chừng |
| Q10 | Đếm ngược | **Tới giờ khoá của ta (Dealer − 3 s)** như 323 — khác đồng hồ trên video tối đa 3 s |
| Q11 | Lời từ chối cược (406) | Chữ Việt theo lõi `Refusal`: "Hết thời gian cược!", "Số dư không đủ để đặt cược!", "Bạn không thể cược quá 500M một cửa!", "Cược không hợp lệ" |
| Q12 | Lịch sử cược trong game | **20 ván gần nhất đã kết** |
| Q13 | Tách Kim Tài vào thư mục bản (CLAUDE.md §2) | **Không tách trong làn này** (ngoại lệ Live; mã 420 chỉ đọc) — lead/chủ xác nhận |
| Q14 | Vá chuyển tab kiểu #41 (người chơi thấy khác) | **Làm, cùng khuôn Sicbo**; số vá lead cấp |

## 11. Cần ở lõi / lead (DỪNG ở đó, không tự thêm)

- **Hũ thật (2026-11-17):** phần A của lõi (feed + hiển thị) đã có, làn đã cắm khung hũ (G2d). **Bước B (tiền hũ C5) cần thêm ở làn:** dòng
  `: ILiveJackpotRules` trên `BaccaratLiveRules` (bỏ `SuppressMessage` CA1822 của `PoppedGates`), và — nếu lõi chia hũ cho cả khách bàn ảo như
  305/306 — `ILiveShownStakes` của 324 (cược khách đã hiện lúc khoá, từ `BaccaratLiveVirtualPlan`); không khai thì lần nổ "không biết khách" ⇒
  không trả ai (Q-J6 của lõi). **Đã thử 2026-11-17** (nhánh nháp, không đẩy): khai `: ILiveJackpotRules` trên lõi hiện tại ⇒ ván Dealer nổ của 324
  KHÔNG quyết toán được — `ck_live_jackpot_pop_game` của lõi chỉ cho 305/306 (`23514` khi ghi `game.live_jackpot_pop`), lõi để ván đứng nguyên
  (đóng an toàn, không trả sai) tới khi huỷ-hoàn. Bước B cần trước: migration của lõi nới ràng buộc đó (và bảng phần chia nếu có) cho 324; rồi
  làn thêm dòng khai báo + `ILiveShownStakes` (nếu chia cho khách) + sửa bài host trang (ván nổ chèn tay ở `live_sunwin_pop` sẽ trùng khoá với bộ
  ghi; 104 có `win.jackpot`).
- 🔴 **CHỐT 2026-11-18 (chủ dự án, qua lead): hũ 324 trả THẬT, chia NHƯ 305/306** — cả pool (`jackpotAmount` của 104) chia theo cược cho
  người thật + khách ảo ĐANG HIỆN của bàn ta ở cửa nổ; nhà cái chỉ trả phần người thật. Nhánh B của lõi (`94e60116`) lật luật 324 (khai báo
  `ILiveJackpotRules` + CHECK + guard) — làn KHÔNG khai. **Làn ĐÃ LÀM `ILiveShownStakes` (nhánh `game/live-baccarat-shownstakes`, đặc tả của
  Lõi Live):** `BaccaratLiveVirtualTable.AtClose(sessionId)` = mọi phỉnh khách của kế hoạch ván đó, một dòng mỗi (khách, cửa lưu) kèm tên đã
  vẽ; `[]` khi bàn tắt hoặc ván được vẽ lúc cài đặt bot ẩn game (kế hoạch rỗng, không còn "không có kế hoạch"); `null` khi host không vẽ ván đó
  (khởi động lại, chưa đọc tên đám đông / cài đặt chia tên — `BaccaratLiveCrowd.Ready`). Kế hoạch giờ vẽ trên MỌI host lúc ván ta mở
  (`BaccaratLiveGuestFollower`, mỗi giây, có trang hay không — host giữ lease không cần trang), một lần mỗi ván, giữ `PlansKept` = 4 ván (như
  306); lúc khoá chỉ tra bộ nhớ. Đổi nhìn thấy được: ẩn bot giữa ván không xoá khách của ván đang chạy nữa (hiệu lực từ ván sau, như 306).
  Đăng ký `ILiveShownStakes` trước khi B gộp bị lõi bỏ qua (chỉ đưa khi luật là luật hũ) ⇒ gộp main lúc nào cũng an toàn.
- **Q8 nếu muốn từng lá:** gương ván giữ `cards {P,B}` của 101 lúc chia.
- **Q9 nếu muốn xoá cầu theo shoe:** gương ván giữ tín hiệu 111.
- Câu đọc chỉ-đọc mọi `result_raw` 324 trên prod (đã nhờ phiên game-live; không có thì xin lead).
- Sửa `HUONG-DAN-VIET-GAME-LIVE.md` §2.9: "họ B phải vá URL refresh-money/ranking" chỉ đúng cho Sicbo; Baccarat dựng thẳng từ `sub_api_domain`.

## 12. Tệp dùng chung (chỉ THÊM)

`LiveRulesCatalog.cs`, `LiveGameCatalog.cs`, `C5BundleCatalog.cs` (mỗi chỗ một dòng); `deploy/compose.yml` (khoá `Baccarat__Live__Bots__*`,
`Crowd__Uses__324__*`); `CLAUDE.md` (thuật ngữ); `docs/README.md`, `docs/NHAT-KY.md`, `docs/VA-CLIENT.md`; repo client: endpoints.json (khoá
của bundle), vá §8.3. Không migration, không `Platform.slnx`/`Dockerfile` (không dự án mới), không `Program.cs`.

## 13. Thuật ngữ mới (cho bảng cuối `CLAUDE.md`)

| Tiếng Việt | Trong mã |
|---|---|
| luật Baccarat Live (324) / ván đọc từ `result_raw` (lá + cờ upstream, khớp hay không) / tên cửa trên dây C5 ↔ cửa lưu | `BaccaratLiveRules` / `BaccaratLiveResult` (`TryRead`) / `BaccaratLiveGates` |
| tỷ lệ cửa như client hiện (`entries_ratio`, khi thắng) / CONFIG của bundle `c5_baccaratlivestream` | `BaccaratLiveRules.ListedReturns` / `BaccaratLiveConfig` |
| game, seat, khung, đăng ký của Baccarat Live | `BaccaratLiveGame` · `BaccaratLiveSeat` · `BaccaratLiveFrames` (`BaccaratLiveWire`) · `BaccaratLiveHosting` |
| bàn ảo / tên đám đông / chat bot + tip ảo / top ảo của 324 | `BaccaratLiveVirtualTable` / `BaccaratLiveCrowd` / `BaccaratLiveBotChatter` (`BaccaratLiveBotOptions`) / `BaccaratLiveVirtualTop` |
