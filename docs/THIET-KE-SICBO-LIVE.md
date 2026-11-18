# Thiết kế — SICBO LIVE (gid 322) trên lõi Live

Ngày: 2026-11-16 · Trạng thái: 🟢 HIỆN HÀNH — thiết kế và plan của làn `game/live-sicbo` (`H:\game-live-sicbo`, cắt từ `origin/main`
`8af75ae3`, đã có `live-core-1..9` + `live-shared-1`): luật trả, khung dây trên vỏ C5 của lõi, kể ván, bàn ảo, chat + bot chat, tip, nối
client. **Chủ dự án duyệt G0 theo đề xuất 2026-11-17** (§10); lead cấp vá client **#46** (P1) và **#47** (P2). **G1–G4 xong** (luật thuần; khung C5 + bài đầu–cuối host thật; bàn ảo, bot chat vòng 3, tip ảo, top ảo; vá client #46, #47 build + e2e client thật 29/29, bàn ảo 28/28). Hợp đồng dây: `HOP-DONG-SICBO-LIVE.md`. Lõi: `THIET-KE-LIVE.md`, `HUONG-DAN-VIET-GAME-LIVE.md`
(hướng dẫn thắng khi mâu thuẫn).

## Mục lục
0. Tóm tắt · 1. Phạm vi và điều đã chốt · 2. Kiến trúc và tệp · 3. Luật · 4. Kể ván · 5. Lệnh · 6. Vào giữa ván, vào lại, ván hoàn ·
7. Nối client · 8. Kiểm và xác minh · 9. Plan · 10. Câu hỏi cho chủ dự án · 11. Cần ở lõi / lead · 12. Tệp dùng chung · 13. Thuật ngữ mới ·
14. Chỗ lệch với prompt giao việc

## 0. Tóm tắt

- Làn **không viết đường tiền**: cược đi `ILiveBetDesk`, mở/khoá/quyết toán/hoàn là người lái của lõi, tiền ở AK 73 / RK 32, tip thật AK 74 /
  RK 33. Không migration, không dự án mới, không `Program.cs`.
- Làn viết: (1) `SicboLiveRules : ILiveRules` ở `Games.Sicbo/Live` — 52 cửa đánh số như họ (1..52 của `Games.Sicbo.Gates`), bảng trả **của
  ảnh luật client 322** (khác 407 ở Đôi, Bão, Tổng 4–8/13–17), dùng lại `Dice`, `GateKind`, `Gates` của họ; (2) `SicboLiveGame : IC5LiveGame`
  (`sb_77783`) — khung 100/101/103/104/116/114/406 dựng thuần từ `LiveTableView`; (3) bàn ảo + bot chat + tip ảo + top ảo theo chuẩn
  305/306/323; (4) một dòng CONFIG bundle (`C5BundleCatalog`) + một vá client kỹ thuật (đăng nhập, URL refresh-money/ranking, chat lịch sử rỗng)
  + một vá tuỳ chủ (chuyển tab giữ video); (5) bài kiểm + e2e client thật với ván giả.
- **"Siêu thắng lớn"** (hệ số Dealer chọn mỗi ván, tới x999): đề xuất v1 không trả, không hiện (Q1 = A, như Bầu Cua BL1) — §3.3 có RTP để chủ cân.
- Video: của lõi (C3a.2 đã LIVE, vá #38 có trong mã client); làn chỉ đưa khoá `c5_sicbolive_stream_token_api_url` vào CONFIG.

## 1. Phạm vi và điều đã chốt

| # | Đã chốt | Nguồn |
|---|---|---|
| D1 | Lớp tiền Live chung; kết quả Dealer; không RNG, không cần gạt kết quả; phế 0 | THIET-KE-LIVE §1, §9 Q4 |
| D2 | Tip là tiền thật (ví chính → nhà cái) qua `TipAsync` | chủ dự án 2026-11-13 |
| D3 | Chat của ta (phòng lõi) + bot chat ảo; không proxy chat upstream | chủ dự án 2026-11-13; THIET-KE-LIVE D6 |
| D4 | Người / số người / tổng cược trên bàn = người chơi ta + khách bàn ảo của làn (chỉ hiển thị); không số upstream | chủ dự án 2026-11-13 (chuẩn 305/306/323) |
| D5 | Chat bot giống người theo **vòng 3** (16/11): biết giờ, đọc cầu thật, slang chủ duyệt, **không rep nhau**, câu với dealer chỉ xưng em/chị, gọi tên riêng khi tên bàn là tên người, **không chữ "dealer"**; tip ảo chỉ trên chat (0 sổ cái), dày, có tràng | memory `feedback-live-3game-polish` (main `8af75ae3`) |
| D6 | Vá client, không làm `loginAccessToken` | THIET-KE-LIVE Q10 = B |
| D7 | Video, vé video, trang player: của lõi; làn không chế vé | HUONG-DAN §2.10 |
| D8 | Không hũ (bundle 322 không có giao diện hũ — grep `jackpot` 0 chỗ ngoài Define) | HOP-DONG §5 |

Ngoài phạm vi: trang admin (không có cần gạt kết quả), hũ.

## 2. Kiến trúc và tệp

| Tầng | Tệp (mới) | Nội dung |
|---|---|---|
| Luật thuần | `backend/src/Games.Sicbo/Live/SicboLiveRules.cs` | `ILiveRules` của 322 |
| | `…/Games.Sicbo/Live/SicboLivePaytable.cs` | bảng trả 322 trên `Gate`/`Dice` của họ (§3) |
| | `…/Games.Sicbo/Live/SicboLiveGates.cs` | tên dây (`odd`, `big`, `s_triple:1`…) ↔ cửa 1..52 của họ; đọc chuỗi kết quả |
| Host (thuần) | `backend/src/Platform.GameHost/Games/Sicbo/Live/SicboLiveFrames.cs` | chọn pha (§4.1), dựng mọi khung từ `LiveTableView` + giờ + điều seat biết |
| Host | `…/Sicbo/Live/SicboLiveGame.cs` · `SicboLiveSeat.cs` · `SicboLiveWire.cs` | `IC5LiveGame` (322, `sb_77783`); `IC5LiveSeat` (lệnh 200/201/216/218); chữ trên dây |
| | `…/Sicbo/Live/SicboLiveCrowd.cs` · `SicboLiveVirtualTable.cs` · `SicboLiveVirtualPlan.cs` | tên đám đông của 322, bàn ảo chỉ hiển thị (§4.4) |
| | `…/Sicbo/Live/SicboLiveBotChatter.cs` · `SicboLiveChatComposer.cs` · `SicboLiveBotOptions.cs` | bot chat + tip ảo (§4.5) |
| | `…/Sicbo/Live/SicboLiveVirtualTop.cs` | `IC5VirtualRacers` cho bảng Xếp hạng (§4.6) |
| | `…/Sicbo/Live/SicboLiveHosting.cs` | `AddSicboLive` + phòng chat `sicbo_77783` |
| Infra | `backend/src/Platform.Infrastructure/Games/Sicbo/Live/SicboLiveConfig.cs` | khoá CONFIG của bundle từ `C5Urls` (§7.1) |
| Đăng ký | `LiveRulesCatalog.cs` +1 `[322] = new global::Games.Sicbo.Live.SicboLiveRules(),` · `LiveGameCatalog.cs` +1 `services => Sicbo.Live.SicboLiveHosting.AddSicboLive(services),` · `C5BundleCatalog.cs` +1 `new("c5-sicbo-livestream", global::Platform.Infrastructure.Games.Sicbo.Live.SicboLiveConfig.Keys),` | |

Hướng phụ thuộc: `Games.Sicbo` chỉ `Platform.Core` (có sẵn); Infrastructure đã tham chiếu `Games.Sicbo`. Tầng họ (`Games.Sicbo/*.cs`) và bản 407
(`Platform.GameHost/Games/Sicbo/*.cs`) **không sửa** — chỉ đọc (dùng lại `Dice`, `GateKind`, `Gates`; kho câu `SicboChatComposer` chỉ đọc).
Tên `SicboLiveShape` của 407 (số đo bàn ảo 407) có sẵn ở `Platform.GameHost.Games.Sicbo` — khác namespace với `Sicbo.Live`, không đụng.

## 3. Luật — `SicboLiveRules`

### 3.1 Cửa, đọc kết quả

- `GameId` 322. `Gates` = 1..52 = **đánh số của họ** (`Games.Sicbo.Gates`: 1 Chẵn, 2 Lẻ, 3 Tài, 4 Xỉu, 5–10 Đôi 1..6, 11 Bão bất kỳ, 12–17 Bão
  1..6, 18–32 Cặp số theo thứ tự từ điển, 33–38 Mặt 1..6, 39–52 Tổng 4..17) — dây đổi qua `SicboLiveGates` (bảng HOP-DONG §5.1; thứ tự 15 cặp của
  client trùng thứ tự 18–32 của họ).
- `Returns(raw)`: đúng dạng đã xác minh trên prod (HOP-DONG §9: **ba chữ số liền `1`–`6`**, 0 / 6 064 dòng có dấu phẩy) ⇒ `Dice` ⇒ mỗi cửa
  `SicboLivePaytable.ReturnMultiple(gate, dice) × 10 000`. Mọi dạng khác (`"1,3,4"`, `"0xx"`, `"7xx"`, 2 hoặc 4 ký tự, khoảng trắng, chữ, chữ số
  toàn chiều rộng) ⇒ `null` (lõi hoàn ván, không trả theo đoán). Thứ tự ba viên không đổi tiền.
- `ExclusiveGates`: theo Q6 (đề xuất `[[3,4],[1,2]]` — Tài–Xỉu, Chẵn–Lẻ). `RakeBp` 0.
- `GateWords`: chữ như trang (`Tài`, `Xỉu`, `Chẵn`, `Lẻ`, `Bão bất kỳ`, `Bão 1`…, `Đôi 1`…, `Cặp 1-2`…, `Mặt 1`…, `Tổng 4`…), `ResultWords`: `1-3-4`
  (như lịch sử hồ sơ của 407 nói xúc xắc — đối chiếu `HistoryRounds` lúc làm). Mã lịch sử `LC`, tên dịch vụ "Sicbo Live": lõi đã có.

### 3.2 Bảng trả (ảnh luật 322; "1:N" = về N đồng gồm vốn)

| Cửa | Thắng khi | × cược (gồm vốn) |
|---|---|---|
| Tài / Xỉu | tổng 11–17 / 4–10, **không phải bão** | 2 |
| Chẵn / Lẻ | tổng chẵn / lẻ, **không phải bão** | 2 |
| Đôi N | ít nhất hai viên ra N — **kể cả bão N** (khung thật ván bão `111`: `s_pair:1` thắng, HOP-DONG §11) | 9 |
| Bão bất kỳ | ba viên trùng | 30 |
| Bão N | ba viên đều N | 150 |
| Cặp a-b | có a và có b (a ≠ b) | 6 |
| Mặt N | N ra 1 / 2 / 3 viên | 2 / 3 / 4 |
| Tổng T | tổng = T — **kể cả khi bão** (khung thật ván bão `444`: `points:12` thắng, HOP-DONG §11) | 4,17: 51 · 5,16: 25 · 6,15: 16 · 7,14: 11 · 8,13: 8 · 9,12: 7 · 10,11: 7 |

Vì sao "gồm vốn": Tài/Xỉu ghi "1:2" — Tài/Xỉu không thể trả 2 ăn 1 ròng (RTP > 100 %); Mặt 1/2/3 viên "1:2/1:3/1:4" là chuẩn 1:1, 2:1, 3:1 ròng. Cùng
quy ước "1 ăn N" của 407 (`Paytable.cs` đầu tệp). Q4 xin chủ xác nhận vì đây là tiền.

### 3.3 RTP khi KHÔNG trả Siêu thắng lớn (đúng bảng 3.2; 216 bộ có thứ tự)

| Tài, Xỉu, Chẵn, Lẻ | Mặt | Bão bất kỳ | Cặp | Đôi (≥ 2 / đúng 2) | Bão N | Tổng 4 · 5 · 6 · 7 · 8 · 9 · 10 |
|---|---|---|---|---|---|---|
| 97,2 % | 92,1 % | 83,3 % | 83,3 % | 66,7 % / 62,5 % | 69,4 % | 70,8 · 69,4 · 74,1 · 76,4 · 77,8 · 81,0 · 87,5 % |

Upstream bù phần thấp bằng hệ số Siêu thắng lớn (tới 1:999). Bỏ hệ số (Q1 = A) thì các cửa xa thiệt cho người chơi so với bàn gốc — sandbox, chủ chọn.

### 3.4 Giới hạn (Q5)

`LeastBet` 10 000 · `StakeUnit` 10 000 (phỉnh nhỏ nhất, mọi phỉnh và "cược lại × 2" là bội của nó — GC:212) · `MostPerGate` 500 000 000 (trang tự
chặn và nói "500M một cửa" — BB:86, GC:658) · `MostPerRound` đề xuất 26 000 000 000 (= 52 × 500 tr: client không có trần ván). Bài thuần `AreSound`.

## 4. Kể ván (`SicboLiveFrames`, thuần, `TimeProvider` của host)

### 4.1 Pha client từ bàn host đọc

D = ván Dealer mới nhất, R = ván ta mới nhất (`LiveTableRead`), `t = R.ClosesAt − now`.

| Bàn | `state` 101 | `timer` |
|---|---|---|
| R là ván của D, `Open`, `t ≥ 1 s` | `betting` | `⌊t⌋` |
| R là ván của D, còn lại (khoá, đóng băng, `t < 1 s`), D chưa có kết quả | `locked` | 0 |
| D có kết quả, R đã kết (quyết toán / hoàn) hoặc D không có R | gửi **104** một lần mỗi (socket, D); sau đó `starting` | 0 |
| D có kết quả, R còn `Closed` (người lái chưa quyết toán, ≤ ~1 s) | `locked` (104 chờ R kết) | 0 |
| D mới, chưa có R, còn mở được (`now < D.ClosesAt − CloseMargin − LeastWindow`, `LiveBettingOptions` của 322) | `starting` | 0 |
| D mới, không còn mở được (vào muộn, công tắc đóng) | `locked` | 0 |

- **Luôn có `starting` giữa 104 và `betting`**: client chỉ xoá bàn khi `betting` tới từ `WAITING`/`LOCKED` (HOP-DONG §4) — `starting` đặt `WAITING` im
  lặng. Upstream làm đúng vậy (bản bắt 16/11: 104 ⇒ `starting` 3,4–4,5 s ⇒ `betting`, HOP-DONG §4). Khác Bầu Cua (giữ pha cũ): ở Sicbo pha
  `starting` không có tiếng, không chữ.
- Khác upstream có chủ đích: upstream `locked` một khung rồi `waiting` tới kết quả; ta giữ `locked` suốt quãng đó (Q1 = A: `waiting` chỉ để mở cảnh
  Siêu thắng lớn, kèm tiếng). Q1 = B thì kể `waiting` + `multipliers` như upstream.
- **Khoá không bao giờ muộn hơn lõi**: `betting` chỉ khi còn ≥ 1 s, và khung 101 tới ít nhất mỗi giây (nhịp tim lõi) ⇒ client chuyển `locked` trước
  `R.ClosesAt`. Đếm ngược tới **giờ khoá của ta** (Dealer − `CloseMargin`, mặc định 3 s) — số này cũng hiện trên trang video (`setCountDown`).
- Không bao giờ gửi `waiting` (mở tiếng cảnh Siêu thắng lớn), `multipliers`, `changingDealer`, `tableClosed` (Q1 = A; feed không cho biết hai pha sau).

### 4.2 Khung

| Khi | Khung |
|---|---|
| Lần kể đầu (`TellAsync` lần 1) | 100 `{code, user, chatRoomId:"sicbo_77783", history, qbPlayerCount, userBets?}` rồi 101 |
| Mỗi thay đổi và mỗi nhịp tim | 101 `{code, state, timer, roundNumber, dealerName, qbPlayerCount, tableBets}` |
| D có kết quả và R đã kết (hay không có R) | 104 `{code, roundId, result, win_options, win}` cho **mọi** socket ở bàn |

- `history`: kết quả đọc được của `view.Results`, mới nhất trước, tối đa 100 (SH chỉ giữ 100); mỗi dòng `{roundId:"<số ván>", roundNumber, result}`.
  Không bao giờ bịa dòng: bàn có ít kết quả hơn số ô cầu nhỏ thì client vỡ (HOP-DONG §3.1) — prod luôn có 200; e2e gieo trước ≥ 60 ván giả.
- `tableBets`: `{tên cửa: tổng}` của R khi R là ván đang kể — tiền người chơi ta (`Totals`) + phỉnh khách ảo đã hiện tới giờ (§4.4); chỉ cửa > 0; luôn
  có mặt (`{}` khi trống — thiếu là client ném).
- `qbPlayerCount`: `view.Table.Players` + số khách ảo đã đặt của ván (D4).
- `roundNumber`: `D.SessionId`; `dealerName`: `D.DealerName ?? ""`.
- `user`: `Session.DisplayName`. Tên đúng chữ `Anonymous` làm trang tưởng vé hết (WS:18) ⇒ seat thêm một khoảng trắng không ngắt ở cuối (chỉ trên
  dây, trang hiện như cũ). Rất hiếm; ghi để khỏi vòng lặp xin vé.
- 104 `result`: chuỗi kết quả (3 ký tự — §8 G0b); `roundId`: số ván; `win_options`: mọi cửa có `Returns > 0` theo **luật của ta** (tên dây);
  `win`: chỉ cửa thắng của người này ⇒ `⌊Σ cược cửa × Returns[cửa] / 10 000⌋` = tiền về gồm vốn, tự khẳng định Σ = `Returned` của vị thế
  (`StandingAsync`, sau COMMIT); lệch ⇒ `win:{}` + log (HUONG-DAN §2.5). Không cược / ván hoàn ⇒ `win:{}` (client vẫn gọi refresh-money ⇒ hiện đúng
  tiền hoàn).
- Trí nhớ seat: đã mở chưa; ván Dealer đã kể 104; tổng của mình đã kể (103) theo ván; cờ "đọc lại vị thế" (sau kết quả không rõ).

### 4.3 Số dư

Trang chỉ đọc số dư qua REST refresh-money (lõi), sau 100, 103, 104 và tip của chính mình (HOP-DONG §3). Khung 102 không ai đọc ⇒ không gửi.

### 4.4 Bàn ảo (D4; khuôn `BauCuaLiveVirtualTable`, chỉ hiển thị: 0 dòng DB, 0 tiền)

- Khách: tên đám đông công dụng `Guests` của 322 (`Crowd:Uses:322:Guests:*`, Q7 cỡ), đọc lại mỗi 5 phút (khuôn `BauCuaLiveCrowdRoster`).
- Kế hoạch thuần theo (số ván Dealer, id khách): ai đặt, giờ đặt trong cửa sổ cược (trước 90 % thời gian), cửa, phỉnh của trang (10K…50M). Hình bàn
  lấy theo **bàn thật** (bản bắt 16/11, 5 ván đủ): tỷ trọng tiền Tài/Xỉu 35–53 %, Tổng 25–37 %, Chẵn/Lẻ 10–15 %, Bão cụ thể 5,5–8,7 %, Bão bất kỳ
  3,6–5 %, Đôi 1,4–2,8 %, Cặp + Mặt < 2 %; 40–45 cửa có tiền; tổng 30–52 tr/ván; `qbPlayerCount` 61–65 — số của ta theo độ đầy phòng
  (`BotAudience.Fullness`). Cao điểm **500 khách, ở 15 phút** (như 305) từ ghi chú 7 của chủ 17/11 ("Techplay = mọi game C5"; trước đó ~60 như
  bàn thật, Q7); 9/10 khách cược mỗi ván (`SicboLiveVirtualPlan.BetChance` 0,9). Tổng phần tên mọi game: 0,414 khi 320/321/322/324/327/329 cùng ở 500 (trần 0,5, `CrowdComposeTests`; 323 lên 500 thì ~0,433).
- Cộng vào `tableBets` và `qbPlayerCount` từ lúc phỉnh "được đặt" tới hết ván; reset ở ván Dealer mới. Không bao giờ cộng vào `win`, `userBets`,
  lịch sử hay bất kỳ đường tiền nào.

### 4.5 Chat của ta, bot chat, tip ảo (D3, D5)

- **Phòng** = phòng lõi: `LivestreamChatRoom(322, "sicbo_77783", new LivestreamChatRules(LeastBalance: 50_001, MostLength: 100, MostWordLength: null))`
  (CC:153 chặn khi `gold <= 50.000`; ô nhập 100). Lõi lo socket `/ws/c5-chat`, lịch sử 50 dòng, `BACK_USER_EVENT DEALER_TIPS` cho tip.
- **Bot chat** (`SicboLiveBotChatter`, mọi host, nhịp 1 s, `ILivestreamChat.Tell` — bộ nhớ host, không DB, không tiền), người nói là khách bàn ảo:
  - **gọi cửa**: khách vừa đặt phỉnh đầu ván ⇒ gọi cửa mình nặng nhất (Tài/Xỉu/Chẵn/Lẻ/Bão…), chỉ khi ván còn nhận cược;
  - **phản ứng**: kết quả Dealer tới ⇒ khách thắng/thua theo luật trả của ta (biểu cảm `emo::N` của trang: thắng 7 9 11 16, thua 2 10 12 15, nghĩ 13 20,
    vu vơ 4 17 24);
  - **đọc cầu thật** từ `view.Results` (Tài/Xỉu, bão là gãy cầu): bệt ≥ 4, vừa gãy, 1-1, bão vừa ra — chỉ nói khi cầu thật có;
  - **vu vơ theo buổi**: `ILiveChatClock.NowPart()` (5 buổi); câu đêm ("ai còn thức…") chỉ `LateNight`;
  - **nói với dealer**: chỉ xưng em/chị, không bao giờ chữ "dealer"; gọi tên riêng (`D.DealerName`) khi tên là tên người (loại kiểu "Dealer 05", câu
    > 50 ký tự thì bỏ tên);
  - **không rep nhau** (vòng 3); slang chủ duyệt qua `BotPersonas.SlangChance`; nhịp dồn quanh kết quả, thưa giữa ván; trần
    `Sicbo:Live:Bots:ChatPerMinute` (20, như 305/306/321/329).
  - **Nhịp** (`SicboLiveChatPace`, bộ số chuẩn các trang Live từ ghi chú 7 của chủ 17/11, như 321/329): vu vơ mỗi 10–20 s, dồn tối đa 5 câu, gọi
    cửa 40‰ mỗi khách đặt phỉnh, phản ứng 40‰ mỗi khách thắng/thua, đọc cầu 55 % ván có cầu. Đo trên ván như bàn 77783 (31 s cược, kết quả
    ~25 s sau): 17 khách 4,8 câu/phút, 60 khách 8,0, 500 khách 14,8 — không phút nào quá trần + 5 (nhịp cũ: 1,3 · 3,2 · 9,2).
  - Kho câu: chép từ chuẩn 305/306/323 + đọc `SicboChatComposer` của họ (407, chỉ đọc), bỏ câu nói tới Thiềm Thừ / thưởng của 407.
- **Tip ảo**: `ILivestreamChat.TellTip(322, tên, tiền)` — chỉ dòng chat (`Kind = Tip`, bộ nhớ host). Nhịp `Sicbo:Live:Bots:TipEverySeconds` (mặc định
  15 ⇒ 12–18 s), trần riêng `TipsPerMinute` (không ăn trần câu); mệnh giá trong 12 quà của trang: 1K ~60 %, 5K ~28 %, 10K ~10 %, > 10K ~2 %; tràng
  25–35 % số lượt: cùng một quà nhỏ (ưu tiên 1K) bấm 2–8 lần cách 0,5–2 s. Chốt chặn: 0 dòng `game.live_chat`, 0 `game.live_tip`, 0 bút toán.
- **Tip thật** (201) đi `TipAsync` (§5).

### 4.6 Bảng Xếp hạng (live-core-7)

Lõi phục vụ `ranking?gameId=322` ở game host (người thật của ngày + người đua ảo). Làn đăng ký `SicboLiveVirtualTop : IC5VirtualRacers` (tên
đám đông công dụng `Racers`, số tiền thuần theo ngày nghiệp vụ + giờ, khuôn `BauCuaLiveVirtualTop`; công tắc `Sicbo:Live:Bots:VirtualTopEnabled`).
Trang chỉ gọi tới được sau vá URL (§7.2).

## 5. Lệnh

| `code` | Xử lý | Trả |
|---|---|---|
| 200 | đọc `bets[]` (1..52 dòng, `type` là tên dây biết, `amount` nguyên dương ≤ 2^53 − 1; trùng cửa trong một lệnh ⇒ cộng); dòng hỏng ⇒ 406 "Cược không hợp lệ", không gọi lõi. `BetAsync(322, …)` | `Taken`/`AlreadyTaken` ⇒ 103 `{bets: Stakes theo tên}` · `NoRound` / `RoundClosed` ⇒ 406 "Hết thời gian cược!" · `InsufficientFunds` ⇒ "Số dư không đủ để đặt cược!" · `OverGateLimit` ⇒ "Bạn không thể cược quá 500M một cửa!" · `OverRoundLimit` ⇒ "Vượt mức cược tối đa của ván!" · `ExclusiveGate` ⇒ "Không thể cược hai cửa đối nhau trong một ván!" · `BelowLeast`/`NotAUnit`/`UnknownGate`/`Malformed` ⇒ "Cược không hợp lệ" · `SessionEnded` ⇒ "Phiên đăng nhập đã hết, vui lòng vào lại!" · `Busy` ⇒ "Hệ thống đang bận, vui lòng thử lại!" · `MayBeTaken` ⇒ không nói gì, đặt cờ đọc lại: lần kể kế đọc `StandingAsync` rồi gửi 103 tổng thật (HUONG-DAN §2.4) |
| 201 | `amount` phải là một trong 12 quà ⇒ `TipAsync(322, session, amount)` | `Taken` ⇒ 103 `{bets:{}}` (trang đọc lại số dư, không phỉnh nào đổi; lõi kể `DEALER_TIPS` cho cả phòng) · `Refused`: `InsufficientFunds` ⇒ 406 "Số dư không đủ để tip!", `GameClosed` ⇒ "Bàn đang đóng!", `SessionEnded` ⇒ như trên, `Malformed` ⇒ "Tip không hợp lệ" · `Busy` ⇒ "Đang xử lý tip trước, vui lòng thử lại!" · `Unknown` ⇒ không nói gì |
| 216 | `ReadTopTippersAsync(322, 10)` | 114 `{data:[{displayName, amount}]}` — luôn mảng |
| 218 | `ReadPlayerRoundsAsync(322, người, 0, 20, inPlayToo: false)` | 116 `{rounds:{data:[…]}}`: ván quyết toán ⇒ `CONCLUDED`, `roundResult` = kết quả, `roundNumber` = số ván Dealer, `bets` từng cửa `{betOption, betAmount, winAmount}` (`winAmount` gồm vốn, tính theo luật, Σ = `Returned` — lệch ⇒ chỉ dòng tổng, log); ván hoàn ⇒ `roundStatus:"REFUNDED"` (trang không vẽ — như gốc chỉ vẽ `CONCLUDED`) |

`gameId`/`tableId` trong lệnh không dùng để định tuyến (lõi định tuyến theo URL socket).

## 6. Vào giữa ván, vào lại, ván hoàn

- **Vào giữa pha cược**: 100 (`userBets` = cược của mình trên R qua `StandingAsync`) rồi 101 `betting` — `gameState` từ `NONE` ⇒ `continueGame`
  (bàn mới, không cần xoá). Vào lúc khoá / chờ kết quả ⇒ 101 `locked` (trang nói "Ngưng Đặt Cược!" như upstream với người vào muộn).
- **Nối lại** (6 s im lặng, hay vé chết ⇒ 400 ⇒ vé mới): socket mới ⇒ seat mới ⇒ 100 đầy đủ — trang tự dựng lại cầu, cược của mình, video.
- **Ván hoàn có kết quả** (Dealer ghi kết quả trước giờ khoá của ta, hay kết quả không định giá nổi): 104 với `result`, `win_options`, `win:{}` ⇒ trang
  sáng cửa thắng, không "+N", refresh-money cho thấy tiền hoàn.
- **Ván hoàn không kết quả** (quá `VoidAfter`): bàn đứng `locked` tới ván Dealer mới ⇒ `starting`. Đề xuất Q9: người có cược nhận 406 "Ván #N đã bị
  huỷ, tiền cược đã được hoàn" + 103 `{bets:{}}` (khung 103 làm trang refresh-money mà không đổi phỉnh — GC:613-619).
- **Chuyển tab**: gốc bỏ 101/104 khi ẩn và nối lại toàn bộ khi hiện (HOP-DONG §10 bẫy 4) — server không cần gì thêm; vá P2 (§7.3) nếu chủ duyệt.

## 7. Nối client

### 7.1 CONFIG của bundle (`SicboLiveConfig.Keys`, một dòng `C5BundleCatalog`)

`c5_sicbolive_ws_url` = `GameSocket` · `c5_sicbolive_chat_ws_url` = `ChatSocket` · `c5_sicbolive_stream_token_api_url` = `StreamToken` ·
`api_domain` = `ApiDomain` · `sport_domain` = `SportDomain` · **mới (đọc sau vá P1):** `refresh_money_url` = `RefreshMoney`, `ranking_url` = `Ranking`.
Không `c5_sicbolive_video_url_app` (video của lõi), không `sub_api_domain` (không còn ai dùng sau vá). ASCII, base64 — lõi lo.

### 7.2 Vá P1 = #46 — kỹ thuật, người chơi không thấy khác (CLAUDE.md §7 "được sửa thẳng"; số vá lead cấp 2026-11-17)

Nhánh client `live-sicbo/client` cắt từ `origin/main` của repo client, worktree `H:\client-live-sicbo`; ghi `VA-CLIENT.md`; build `tools/build-web.ps1`.

| Tệp | Đổi | Lý do |
|---|---|---|
| `r000/C5SBL_Initor.ts` `getLoginInfo` (IN:59-67) | không gọi `loginAccessToken`; lấy `localStorage` `user_token`, `refresh_token` của sảnh vào `C5SBL_GameBridge`; `tokenExpireTime = Date.now() + 12 h`; rồi `getAgentLoginAccessToken()` (như vá #35 Bầu Cua) | server không có lệnh này (Q10 = B); mốc 0 làm trang xin vé lặp (GC:292-294, 762); vé sống tối đa 12 h, chết sớm thì lõi gửi 400 ⇒ trang tự xin vé |
| `r000/C5SBL_Initor.ts` `parseConfig` + `r000/C5SBL_Define.ts` `getRefreshMoneyURL`, `getFetchRankUrl` (DF:212-214, 228-230) | đọc `refresh_money_url`, `ranking_url` của CONFIG; có thì dùng (ranking nối `BRAND_GAME_ID` như cũ), không có thì như gốc | `getDomainUrl` cắt tên miền hỏng với tên miền ta (HOP-DONG §6) |
| `r001/C5SBL_ChatController.ts` `onFetchChatBox` (CC:114-118) | lịch sử rỗng ⇒ vẫn `loadChatHistory([])` | bẫy 1: không thì chat không bao giờ vẽ dòng (giống #36/#37; Baccarat 324 vá cùng cách) |
| `r001/C5SBL_ChatController.ts` `onFetchChatBox` (đầu hàm; thêm 2026-11-17 theo lead, khuôn #48 Baccarat) | ẩn các item của khung, `is_loaded_history = false`, xoá `chatArray`, rồi mới đẩy lịch sử | mỗi lần nối lại (tab hiện lại) phòng gửi lại cả lịch sử, bản gốc vẽ từng dòng ngay (`addChatMessage` khi `isUpdatable`) ⇒ câu và tip đã hiện bị vẽ thêm lần nữa |
| `build-templates/web-mobile/endpoints.json` (+ bản `_TAI_LIEU/lop-client/…`) | `c5-sicbo-livestream.CONFIG_URL` = `/gw/live/c5/config/c5-sicbo-livestream`; các khoá khác để `""` (CONFIG thắng) | HUONG-DAN §2.8 |

Không chạm: tên thuộc tính prefab, hàm prefab gọi, uuid `.meta`, sự kiện, các hàm video của vá #38.

### 7.3 Vá P2 = #47 — chuyển tab giữ video (người chơi THẤY khác — chủ duyệt Q10 2026-11-17)

Khuôn #41 Bầu Cua, thống nhất với làn Baccarat 324 (2026-11-16): `onHideGame` giữ iframe, chỉ đóng socket game + chat, hẹn 2 phút giải phóng
video; `onShowGame` huỷ hẹn — ẩn ≤ 2 phút (kiểm thêm `Date.now()`) thì không `cleanUpWebView`, không màn tải trừ khi sau ~4 s chưa có 100, và lần 100
sau đó không xin vé video mới khi iframe còn; ẩn lâu hơn thì như gốc. Không có `video_paused_signal` ở 322 ⇒ mốc 2 phút là đường hồi duy nhất.
`reconnect()` vì 6 s im lặng giữ như gốc.

## 8. Kiểm và xác minh

- **G0b — xác minh trước khi viết parser** (bài học Bầu Cua: kết quả C5 không như suy từ mã client):
  1. ✅ dạng `result_raw` của 322 trên dòng `game.live_round` thật — phiên game-live đọc prod 2026-11-16: ba chữ số liền, 0 / 6 064 dòng có dấu phẩy;
  2. ✅ khung thật 100/101/104 của `sicbo-api.streamingtp.com` — phiên game-live bắt chỉ-đọc 2026-11-16 (6 ván, che tên/vé,
     `H:\game-live\capture\c5-322-77783-2026-11-16T1611.jsonl`): chuỗi `state` + `timer`, 104 nguyên văn, `qbPlayerCount`, cỡ `tableBets` (HOP-DONG §4,
     §3.5, §11). Ván bão `111` (843899) và `444` (843902) ⇒ Q2, Q3 giải: Đôi và Tổng thắng khi bão, Tài/Xỉu/Chẵn/Lẻ thua. `win` gồm vốn
     hay lãi (Q4) không thấy được từ người quan sát không cược.
- Luật: bài thuần 216 bộ có thứ tự × 52 cửa so với **bảng tra độc lập** viết tay từ ảnh luật (không gọi lại `SicboLivePaytable`); chuỗi lạ ⇒ `null`;
  `AreSound`; 52 tên dây ↔ 52 cửa song ánh và khớp `stringToEntryType` của client (đọc từ tệp TS trong bài, như bài vàng của các làn).
- Khung: bài vàng từng khung, tên ô đúng từng ký tự, so từng ô (chữ có dấu thành `\uXXXX`).
- Đầu–cuối (host thật + PG thật `C:\pg-test` 55433 + `LiveFakeFeed`): mở → 100 → 200 → 103 → khoá (client thấy `locked` trước `closes_at`) → kết quả →
  104 → số dư đúng từng xu → đối soát `Livestream*` sạch. Trang chỉ nói JSON ⇒ chạy JSON (không có MessagePack trên vỏ C5).
- Client thật cục bộ (G4): `e2e/sicbolive-local.mjs` + `e2e/sicbolive-flow.mjs`.

## 9. Plan

Mỗi bước: commit tiếng Anh, `NHAT-KY.md`, chỉ chạy lớp test của bước, tuần tự. Đột biến ≤ 12, chỉ ở chốt kiểm mới.

| Bước | Việc | Verify (hiện vật) | Đột biến (phải ĐỎ) |
|---|---|---|---|
| G0b | Xác minh `result_raw` (✅) + khung thật (✅ 6 ván + 2 ván bão) (§8) | dòng `game.live_round` 322 thật; tệp khung đã che tên/vé; cập nhật HOP-DONG §9, §11 | — |
| G1 | `SicboLiveGates`, `SicboLivePaytable`, `SicboLiveRules` + `LiveRulesCatalog` 1 dòng | `Games.Sicbo.Tests` lớp `SicboLiveRulesTests` (216 × 52 so bảng tra; **cửa thắng khớp từng chữ `win_options` của 8 ván thật đã bắt** — gồm bão `111`, `444`; dạng lạ ⇒ `null`; `AreSound`; song ánh tên); `Total > 0` | M1 Tổng 4 trả 61 · M2 bỏ "bão thua Tài" · M3 đổi luật Đôi khi bão · M4 tráo `pair:12` ↔ `pair:13` |
| G2a | `SicboLiveWire`, `SicboLiveFrames`, `SicboLiveGame`, `SicboLiveSeat` (200, 216, 218), `SicboLiveConfig` + 2 dòng catalog | `SicboLiveFramesTests` (bảng pha §4.1, `starting` sau 104, `betting` chỉ khi ≥ 1 s, 104 `win_options`/`win` gồm vốn, 116 từng cửa, `tableBets` luôn có); `SocketGatewayTests.SicboLive.cs` một host: mở → cược đơn + cược lại nhiều cửa → 103 → khoá → kết quả → 104 → số dư = sổ cái; kết quả không rõ ⇒ 103 đọc lại; ván hoàn ⇒ `win:{}`; đối soát sạch; CONFIG `atob` đúng 7 khoá | M5 `betting` khi còn 0,5 s · M6 bỏ `starting` sau 104 · M7 `win` ròng thay gồm vốn · M8 thiếu `tableBets` khi trống |
| G2b | Phòng chat, tip thật (201), 114, bàn ảo, bot chat, tip ảo, top ảo, `compose.yml` | `SicboLiveVirtualTests`, `SicboLiveChatTests` (không rep, không chữ "dealer", câu đêm chỉ khuya, cầu thật), host: tip ảo ⇒ dòng chat `DEALER_TIPS` mà 0 `live_chat` / 0 `live_tip` / 0 bút toán; tip thật ⇒ AK 74 đúng | M9 tip ảo đi đường tip thật ⇒ chốt 0 dòng ĐỎ · M10 khách ảo lọt vào `win`/`userBets` · M11 câu đêm ban ngày |
| G3 | Vá P1 (+ P2 nếu duyệt) trên `live-sicbo/client`, build tái lập | bản build có `getLoginInfo` mới, `refresh_money_url`, `loadChatHistory([])`; `endpoints.json` có CONFIG_URL; `VA-CLIENT.md` | (P1 kiểm ở G4) |
| G4 | E2e client thật cục bộ + `HUONG-DAN-THU-SICBO-LIVE.md` | vào từ sảnh bằng phiên sảnh; cầu vẽ; cược đơn + cược lại x2; "Ngưng Đặt Cược!" trước giờ khoá lõi; kết quả "+N" đúng; số dư khớp sổ cái từng bước; lịch sử 116; chat: dòng đầu vẽ khi lịch sử rỗng, mỗi dòng một lần; tip; vào lại giữa ván (cược của mình còn); ván hoàn; (P2) ẩn/hiện tab không tải lại; 0 lỗi trang, 0 yêu cầu ra ngoài site (trừ video) | bản build không P1 ⇒ bước chat/đăng nhập ĐỎ (M12) |
| G5 | Bàn giao | gộp `origin/main`, build cả solution, chạy lại lớp của làn, đẩy `origin game/live-sicbo`, tin cho lead | — |

## 10. Câu hỏi cho chủ dự án (kèm đề xuất) — ✅ duyệt theo đề xuất 2026-11-17

| # | Câu hỏi | Đề xuất |
|---|---|---|
| Q1 | **Siêu thắng lớn**: bàn thật chọn hệ số lúc khoá cho 3–11 cửa mỗi ván (vd `points:4` ×88, `s_triple:2` ×999, `dice:2:2` ×20 — HOP-DONG §3.5), thay tỷ lệ thường nếu cửa đó thắng. A — không trả, không hiện (như Bầu Cua); B — chép hệ số Dealer và trả theo (cần lõi lưu `multipliers` của khung 101 `locked` vào gương ván + mở rộng hợp đồng `result_raw`, làm sau, mọi làn C5 có Siêu thắng lớn cùng hưởng) | **A** cho v1; RTP §3.3 |
| Q2 | ~~Ra bão N: cửa Đôi N thắng hay thua?~~ **Đã giải bằng khung thật** (ván 843899 `111`: `s_pair:1` thắng) ⇒ thắng | — |
| Q3 | ~~Ra bão: cửa Tổng thắng?~~ **Đã giải bằng khung thật** (ván 843902 `444`: `points:12` thắng) ⇒ thắng | — |
| Q4 | "1:N" = về N lần gồm vốn (Tài 1:2 = ăn 1) | **gồm vốn** |
| Q5 | Giới hạn: 10K tối thiểu, bội 10K, 500M/cửa, trần ván 26 tỷ (client không có trần ván) — hay trần ván thấp hơn? | như đề xuất |
| Q6 | Cấm cược hai cửa đối nhau cùng ván (Tài–Xỉu, Chẵn–Lẻ) như 305/306, hay để tự do như client gốc? | **cấm** như 305/306 |
| Q7 | Bàn ảo: ~60 người lúc cao điểm, tỷ trọng tiền như bàn thật (§4.4); `Racers` 20. Làm: `Guests` 60 tên, ở 6 phút, 9/10 khách cược mỗi ván (120 tên làm tổng phần tên của mọi game vượt trần 0,5 của `CrowdComposeTests`) | như đề xuất (chỉnh qua `.env`); **17/11 ghi chú 7 của chủ: 500 tên, ở 15 phút** (kho tên đã lên 25.000) |
| Q8 | Nhịp chat bot `ChatPerMinute` (305/306: 20, 323: 4) và tip ảo 12–18 s/lượt (vòng 3) — prompt giao việc ghi 25–40 s | `ChatPerMinute` 8; tip theo **vòng 3** (12–18 s); **17/11 ghi chú 7 của chủ: 20** + nhịp chuẩn §4.5 |
| Q9 | Ván bị huỷ không có kết quả: báo người có cược ("Ván #N đã bị huỷ, tiền cược đã được hoàn") + làm mới số dư, hay im lặng như gốc? | **báo** |
| Q10 | Vá P2 chuyển tab giữ video (§7.3) | **làm** (chủ đã duyệt #41 cho 323) |
| — | (đã giải, không cần chủ chọn) bắt khung upstream chỉ-đọc: phiên game-live tự làm 2026-11-16 | — |

## 11. Cần ở lõi / lead

- Không chặn với Q1 = A. Q1 = B ⇒ lõi lưu `multipliers` của 101/104 vào gương ván và `ILiveRules.Returns` nhận chúng (lead quyết, mọi làn C5 có Siêu thắng lớn
  cùng hưởng: 321, 323, 329…).
- Số vá client cho P1 (và P2 nếu duyệt) — lead cấp (kế tiếp #42).
- Comment `C5FeedClient.cs:262` ("Sicbo/Tài Xỉu `1,3,4`") sai với 322 (prod: 0 / 6 064 dòng có dấu phẩy) — lõi sửa khi tiện, không chặn.
- Gợi ý (không chặn): ba làn đã mỗi làn một hàm "tên dealer có phải tên người" (`XocDiaLiveChatComposer.IsPersonName`, `TaiXiuLiveChatComposer.NameOf`,
  `BauCuaLiveChatComposer.PersonNameOf`) — 322 sẽ là bản thứ tư; nếu lõi muốn gom vào `LiveBanter` thì báo trước G2b.

## 12. Tệp dùng chung (chỉ THÊM dòng của 322)

`LiveRulesCatalog.cs`, `LiveGameCatalog.cs`, `C5BundleCatalog.cs` (mỗi tệp một dòng) · `CLAUDE.md` (bảng thuật ngữ) · `deploy/compose.yml`
(`Sicbo__Live__Bots__*`, `Crowd__Uses__322__*`) · `docs/README.md`, `docs/NHAT-KY.md` · repo client: `endpoints.json` (khoá của bundle), `VA-CLIENT.md`.
**Tên đám đông dùng chung, rút theo gid nhỏ trước:** thêm công dụng của 322 làm tên khách / người đua của 323 (và gid lớn hơn có dùng tên) dời một lần lúc
deploy — ghi trong tin bàn giao. Không migration (V376–V378 không dùng), không `AdminDefinerTests`, không `LiveMigrationTests`.

## 13. Thuật ngữ mới (cho bảng cuối `CLAUDE.md`)

| Tiếng Việt | Trong mã |
|---|---|
| luật Sicbo Live (gid 322) / bảng trả của bản / tên cửa trên dây C5 (`odd`, `big`, `s_triple:1`, `pair:12`, `points:4`…) ↔ cửa 1..52 của họ | `SicboLiveRules` / `SicboLivePaytable` / `SicboLiveGates` |
| game Sicbo Live trên socket C5 / phần của nó trên một socket / chữ trên dây / khung dựng từ bàn host đọc / CONFIG của bundle | `SicboLiveGame` / `SicboLiveSeat` / `SicboLiveWire` / `SicboLiveFrames` / `SicboLiveConfig` |
| "Siêu thắng lớn" (hệ số Dealer chọn mỗi ván; v1 không trả, không hiện) | `multipliers` (dây) |
| bàn ảo Sicbo Live / kế hoạch một ván / tên đám đông 322 / bot chat + tip ảo / lời của khách / top ảo / công tắc | `SicboLiveVirtualTable` / `SicboLiveVirtualPlan` / `SicboLiveCrowd` / `SicboLiveBotChatter` / `SicboLiveChatComposer` / `SicboLiveVirtualTop` / `SicboLiveBotOptions` (`Sicbo:Live:Bots:*`) |

## 14. Chỗ lệch với prompt giao việc (đã theo nguồn mới hơn — báo lead)

- **Video**: prompt ghi "vé video CHƯA CÓ"; thực tế C3a.2 đã LIVE prod 13/11 và vá #38 có trong mã client — làn chỉ đưa khoá stream-token vào CONFIG.
- **Rep nhau**: prompt (c) bảo kéo khách khác hoạ lại; vòng 3 của chủ (16/11, main `8af75ae3`) đã BỎ rep ở cả 305/306/323 ⇒ 322 không rep.
- **Tip ảo**: prompt 25–40 s; vòng 3 là 12–18 s (323 compose `TipEverySeconds` 12) ⇒ đề xuất theo vòng 3 (Q8).
- **Chữ "dealer"**: vòng 3 cấm trong mọi câu bot ⇒ theo.
- **`result_raw` "335" và "1,3,4"**: dòng thật trên prod chỉ có dạng `335` cho 322 (0 / 6 064 có dấu phẩy); "1,3,4" là dạng của 327 ⇒ parser chỉ nhận
  ba chữ số liền.
