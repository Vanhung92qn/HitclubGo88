# Thiết kế — RỒNG HỔ LIVE (gid 320) trên lõi Live

Ngày: 2026-11-17 · Trạng thái: 🟢 HIỆN HÀNH — thiết kế và plan của làn `game/live-rongho` (`H:\game-live-rongho`, cắt từ `origin/main`
`8af75ae3`, đã có `live-core-1..9` + `live-shared-1`): luật trả, khung dây trên vỏ C5 của lõi, kể ván, bàn ảo + chat + tip, nối client.
**Chủ dự án duyệt G0 2026-11-17** (R1 "Hoà cũng trả", R5 A, R9 vá giữ video, còn lại theo đề xuất — §10); đang làm G1. Hợp đồng dây: `HOP-DONG-RONG-HO-LIVE.md` (HD). Lõi: `THIET-KE-LIVE.md`,
`HUONG-DAN-VIET-GAME-LIVE.md` (hướng dẫn thắng khi mâu thuẫn). Khuôn đồng nhất: Bầu Cua Live 323 (`THIET-KE-BAU-CUA-LIVE.md`).

## Mục lục
0. Tóm tắt · 1. Phạm vi và điều đã chốt · 2. Kiến trúc và tệp · 3. Luật · 4. Kể ván · 5. Lệnh · 6. Vào giữa ván, vào lại, ván hoàn ·
7. Nối client · 8. Kiểm · 9. Plan · 10. Câu hỏi cho chủ dự án · 11. Cần ở lõi / lead · 12. Tệp dùng chung · 13. Thuật ngữ mới

## 0. Tóm tắt

- Làn **không viết đường tiền**: cược đi qua `ILiveBetDesk`; mở / khoá / quyết toán / hoàn là người lái của lõi (AK 73, RK 32); tip thật qua
  `TipAsync` (AK 74, RK 33). Không migration, không AccountKind / RefKind, không công tắc mới, không đụng `Program.cs`.
- Làn viết:
  1. `RongHoLiveRules : ILiveRules` — bốn cửa `dragon` `tiger` `tie` `suited_tie` của client (HD §2). Trả theo ảnh hướng dẫn: Rồng / Hổ
     1:2, Hoà 1:11, Hoà đồng hoa 1:51; Hoà ⇒ Rồng / Hổ hoàn ½ (HD §5). Kết quả `result_raw` = chữ cửa thắng (V354) ⇒ **mọi cửa quyết được từ
     đường trực tiếp**: bundle này KHÔNG có cửa màu / chất / điểm. Bảng trả họ 507 (Hoà 1:10, hoàn trọn, bốn cửa màu) khác ⇒ luật riêng.
  2. `RongHoLiveGame : IC5LiveGame` trên `/ws/c5-live` (`gameId` `dt_314`) — khung 100/101/103/104/106/108/114 + mã lỗi, dựng thuần từ
     `LiveTableView`.
  3. Một dòng `C5BundleCatalog` (bundle đọc CONFIG_URL bắt buộc) + hai khoá endpoints.json + một bản vá client (đăng nhập theo phiên sảnh,
     lỗi làm mới token làm số dư đứng im, và — nếu chủ duyệt — chuyển tab giữ video).
  4. Theo chuẩn 305/306/323: bàn ảo chỉ hiển thị, chat của ta + bot chat như người, tip ảo của bot (chỉ chat), xếp hạng thắng người thật + top ảo.
  5. Bài kiểm + e2e client thật với ván giả + hướng dẫn thử.

## 1. Phạm vi và điều đã chốt

| # | Đã chốt | Nguồn |
|---|---|---|
| D1 | Lớp tiền Live chung; kết quả Dealer; không RNG, không cần gạt kết quả; phế 0 | `THIET-KE-LIVE.md` §1, §9 |
| D2 | Tip tiền thật của người chơi ⇒ `TipAsync` (về nhà cái) | `HUONG-DAN` §2.6 |
| D3 | Chat của ta (phòng của lõi) + bot chat ảo; không chép chat upstream | `HUONG-DAN` §2.7, chủ 13/11 |
| D4 | Người / số người / tổng cược = người ta + khách bàn ảo (chỉ hiển thị); không số upstream | chủ 13/11 (chuẩn 305/306/323) |
| D5 | Không gọi `loginAccessToken`: vá client lấy phiên sảnh | Q10 = B của lõi |
| D6 | Video là của lõi (vé `stream-token`, vá #38 đã chạm bundle này); làn chỉ đưa URL vé vào CONFIG (L2) | `HUONG-DAN` §2.10 |
| D7 | Chat bot theo chuẩn mới nhất của chủ (16/11, sau khi thử prod 323/306/305): **không rep nhau**, không chữ "dealer", gọi dealer bằng tên riêng (em ưu tiên / chị), câu theo buổi, đọc cầu thật, slang đã duyệt, tip ảo 12–18 s, tràng 2–8 lần, trần tip riêng | `THIET-KE-BAU-CUA-LIVE.md` §4.3 (bản mới nhất); prompt của làn còn ghi "rep nhau 5–10 s", "tip 25–40 s" — đã bị thay, làm theo bản mới |

Ngoài phạm vi: hũ (client không có), trang admin (không cần gạt kết quả), cửa màu / chất (client không có).

**Bố cục thư mục:** mã bản ở `Games.RongHo/Live` và `Platform.GameHost/Games/RongHo/Live`; tầng họ (bản 507 đang chạy prod, mã ở tầng họ)
**không sửa** — đúng tiền lệ Tài Xỉu Live 305 (`Games.TaiXiu/Live` cạnh mã Tài Xỉu 100 ở tầng họ; CLAUDE.md §2 ngoại lệ bản Live).

## 2. Kiến trúc và tệp

| Tầng | Tệp (mới) | Nội dung |
|---|---|---|
| Luật thuần | `backend/src/Games.RongHo/Live/RongHoLiveRules.cs` | `ILiveRules` của 320 |
| | `…/Games.RongHo/Live/RongHoLiveGates.cs` | tên dây `dragon…suited_tie` ↔ cửa lưu 1..4 ↔ chữ; đọc `result_raw` |
| | `…/Games.RongHo/Live/RongHoLiveCards.cs` | đọc lá `s<chất>v<giá trị>` và cửa thắng của hai lá — chỉ để kiểm lá trước khi vẽ (§4.2, R5), không quyết tiền |
| Host (thuần) | `backend/src/Platform.GameHost/Games/RongHo/Live/RongHoLiveFrames.cs` | chọn pha (§4.1) + dựng mọi khung từ `LiveTableView`, giờ host, trí nhớ seat |
| Host | `…/RongHo/Live/RongHoLiveWire.cs` | chữ trên dây: `dt_314`, `314`, `dragontiger_314`, mã khung, tên trạng thái, 12 quà |
| | `…/RongHo/Live/RongHoLiveGame.cs` · `RongHoLiveSeat.cs` | `IC5LiveGame` (320) · `IC5LiveSeat`: trí nhớ một socket, lệnh 200/201/211/216 |
| | `…/RongHo/Live/RongHoLiveConfig.cs` | khoá CONFIG của bundle (§7) |
| | `…/RongHo/Live/RongHoLiveHosting.cs` | dòng `LiveGameCatalog`: game, phòng chat, bàn ảo, chat bot, top ảo |
| | `…/RongHo/Live/RongHoLiveVirtualTable.cs` (+ `…VirtualPlan`, `…Crowd`, `…CrowdRoster`) | bàn ảo chỉ hiển thị (§4.5) |
| | `…/RongHo/Live/RongHoLiveBotChatter.cs` (+ `…ChatComposer`, `…ChatPace`, `…BotOptions`, `…Audience`) | bot chat + tip ảo (§4.3) |
| | `…/RongHo/Live/RongHoLiveVirtualTop.cs` | `IC5VirtualRacers` (§4.6) |
| Đăng ký | `LiveRulesCatalog.cs` +1 dòng `[320] = new global::Games.RongHo.Live.RongHoLiveRules(),` · `LiveGameCatalog.cs` +1 dòng `services => RongHo.Live.RongHoLiveHosting.AddRongHoLive(services)` · `C5BundleCatalog.cs` +1 dòng `new("c5-rongho-livestream", …)` | |

Hướng phụ thuộc: `Games.RongHo` chỉ `Platform.Core` (đã có); Infrastructure đã tham chiếu `Games.RongHo`. Không dự án mới ⇒ không chạm
`Platform.slnx`, Dockerfile.

## 3. Luật — `RongHoLiveRules`

- `GameId` 320. `Gates` 1 Rồng · 2 Hổ · 3 Hoà · 4 Hoà đồng hoa (= thứ tự enum của client + 1, `DF:50-55`). Không `ExclusiveGates` (client
  cho cược cả Rồng lẫn Hổ, `VC:521-535`; R3). `RakeBp` 0.
- `Returns(raw)` — phần vạn gồm vốn (đề xuất R1):

  | `result_raw` | Rồng | Hổ | Hoà | Hoà đồng hoa |
  |---|---|---|---|---|
  | `dragon` | 20 000 | 0 | 0 | 0 |
  | `tiger` | 0 | 20 000 | 0 | 0 |
  | `tie` | 5 000 | 5 000 | 110 000 | 0 |
  | `suited_tie` | 5 000 | 5 000 | 110 000 | 510 000 |

  Mọi chuỗi khác (chữ hoa, khoảng trắng, dạng dài có lá `dragon-s1v10:s1v9`, rỗng, lạ) ⇒ `null` (lõi hoàn ván, không trả theo đoán). Dạng dài
  không bao giờ có trong `result_raw` (V354); gặp thì hoàn là đúng phía an toàn.
- Tiền mỗi dòng: `⌊cược × phần vạn / 10 000⌋` (lõi). Cược là bội 10.000 ⇒ ½ luôn chẵn, không phần dư.
- RTP (để chủ biết; số bộ bài upstream chưa biết): Rồng / Hổ 96,15 % (bộ vô hạn) – 96,27 % (8 bộ); Hoà 84,6 % – 82,2 %; Hoà đồng hoa 98,1 % –
  86,0 %.
- `Limits` (đề xuất R2): `LeastBet` 10 000 (chip nhỏ nhất), `StakeUnit` 10 000, `MostPerGate` 500 000 000 (client tự chặn, `DF:95, 169`),
  `MostPerRound` 2 000 000 000 (4 × 500 tr). `AreSound` kiểm bằng bài thuần.
- `GateWords`: "Rồng", "Hổ", "Hoà", "Hoà đồng hoa" — chữ của popup lịch sử của chính trang (`HI:104-107`). `ResultWords`: chữ cửa thắng, chuỗi
  lạ ⇒ nguyên văn. Mã dòng lịch sử hồ sơ `LR` và tên "Rồng Hổ Live" lõi đã đặt (`HistoryRounds.cs:1054, 1069`).
- `RongHoLiveCards` (thuần, không vào tiền): `s1`–`s4`, `v1` (A, thấp nhất) – `v13` (K); cửa thắng của hai lá: điểm lớn hơn thắng, bằng điểm
  ⇒ `tie`, bằng điểm và cùng chất ⇒ `suited_tie` (IMG). Dùng để chỉ vẽ lá khi lá **khớp** chữ cửa đã quyết toán.

## 4. Kể ván (`RongHoLiveFrames`, thuần, `TimeProvider` của host)

### 4.1 Pha client từ bàn host đọc

D = ván Dealer mới nhất, R = ván ta mới nhất (`LiveTableRead`), `t = R.ClosesAt − now`. Seat nhớ: ván đã kể, đã gửi `starting` / `locked` /
104 cho ván nào.

| Bàn | `state` | `timer` |
|---|---|---|
| D có kết quả, R là ván của D và chưa kết (đang quyết toán, ≤ 1 s) | `waiting` | 0 |
| D có kết quả, ván ta của D đã kết (quyết toán / hoàn) hoặc không có ván ta | **một** 101 `result` (có `result`) + **104** (§4.2), một lần mỗi (socket, D) | — |
| … sau đó, tới khi có D mới | `starting` (số ván = D, có `result`) | 0 |
| D chưa kết quả, R của D đang mở, `t ≥ 1 s` | `betting` | `⌊t⌋` |
| D chưa kết quả, R của D đã khoá / `t < 1 s` / đóng băng / hoàn; hoặc không có ván ta và không còn mở kịp | `locked` **một khung**, rồi `waiting` | 0 |
| D mới, chưa có ván ta nhưng còn mở kịp (`now < D.ClosesAt − CloseMargin − LeastWindow`, `LiveBettingOptions` của 320) | `starting` | 0 |

Đúng nhịp upstream đã bắt (HD §4, §11): `betting` → `locked` ×1 → `waiting` → `result` ×1 → 104 → `starting` (số ván vừa xong) → `betting` ván kế.
Feed của lõi mở ván Dealer mới ở khung `betting` đầu tiên của upstream, nên quãng "D mới, chưa có ván ta" chỉ ≤ ~1,5 s, nằm trong `starting`.

- **`starting` trước mọi `betting` của ván mới:** seat đã kể ván cũ mà ván mới vào thẳng `betting` ⇒ cùng lượt kể gửi thêm một 101 `starting`
  trước — client chỉ xoá ô cược của mình sau `starting` (HD §4).
- **`locked` đúng một khung mỗi ván:** client hiện "Ngưng cược" ở mọi khung `locked` (HD §4); nhịp tim 1 s mà gửi `locked` là lặp thông báo.
- **Khoá không bao giờ muộn hơn lõi:** `betting` chỉ khi còn ≥ 1 s, một khung tới ít nhất mỗi giây (nhịp tim lõi) ⇒ khung `betting` cuối bị thay
  trước `R.ClosesAt`. Đếm ngược tới **giờ khoá của ta** (Dealer − 3 s; R4).
- Không bao giờ gửi `newshoe`, `idle`, `hold`, `none`: gương ván không biết lúc đổi hộp bài (R7). Lúc upstream xáo bài (~52 s) bàn ta ở
  `starting`; video cho thấy dealer xáo bài.

### 4.2 Khung

| Khi | Khung |
|---|---|
| Lần kể đầu (mở socket) | 100 `{code, user: DisplayName, roundNumber, roundId, dealerName, players, history, userBets?}` rồi 101 |
| Mỗi thay đổi và mỗi nhịp tim | 101 `{code, roundNumber, roundId, state, timer, dealerName, players, tableBets?}` |
| D có kết quả + ván ta của D đã kết (hoặc không có) | 104 `{code, roundId, roundNumber, result, win}` cho MỌI socket ở bàn, một lần mỗi (socket, D) |
| Cược nhận | 103 `{code, bets}` |

- `history`: 35 kết quả mới nhất của `view.Results` (đúng số ô soi cầu, `VC:152`), mỗi dòng `{roundId, roundNumber, result: <chữ cửa>}`; chỉ
  chuỗi luật đọc được. Gửi 35 chứ không 200: khung ≤ 16 KB của vỏ C5.
- `players` = `view.Table.Players` + số khách ảo; `tableBets` = `Totals` của R (khi R là ván đang kể) + phỉnh ảo, chỉ ở `betting` / `waiting`
  (client không đọc ở pha khác). Không số upstream.
- `roundNumber` = `D.SessionId` (số người chơi thấy, < 2^53 kể cả ván giả); `roundId` = chuỗi của số đó (client chỉ cất, không vẽ).
- `dealerName` = `D.DealerName ?? ""`.
- 104 `result` = chữ cửa (client so đúng chữ, HD §3.4). `win` = mỗi cửa có tiền về > 0 của người này ⇒ tiền về GỒM vốn
  `⌊cược cửa × Returns[cửa] / 10 000⌋`, đọc vị thế bằng `StandingAsync` sau COMMIT; tự khẳng định Σ = `Returned` (khác ⇒ `win:{}` + log, không
  bao giờ đoán). Không cược / ván hoàn ⇒ `win:{}` (client hiện "Trả kết quả" và tự đọc lại số dư — tiền hoàn hiện đúng). "Gồm vốn" như 323 và
  như chính `winAmount` của 106 (HD §3.5); X3.
- `userBets` (100) và `bets` (103): tổng của người này mỗi cửa trên R (`Stakes` của lời trả / `StandingAsync`), tên cửa dây.
- **106:** `ReadPlayerRoundsAsync(320, người, 0, 30, inPlayToo: false)` — 30 ván đã kết gần nhất (client không có trạng thái "chờ", ván đang
  chơi sẽ hiện lỗ cả tiền cược). Mỗi (ván, cửa) một dòng: `betAmount` = Σ cược cửa, `betOption`, `createdAt` = `FirstBetAt` (ms), `roundNumber`
  = số ván Dealer, `roundResult` = lá nếu biết và khớp (R5) không thì chữ cửa, ván hoàn ⇒ `""`, `status` (đề xuất `"WIN"`/`"LOSE"`/`"REFUND"`,
  client không đọc), `winAmount` = tiền về gồm vốn của cửa (ván hoàn = tiền cược). Tự khẳng định Σ cửa = `Returned`, lệch ⇒ bỏ ván đó.
- Ván Dealer chưa có ván ta: kể như thường (người chơi chỉ xem).

### 4.3 Chat của ta + bot chat ảo (D3, D7)

- **Phòng** = phòng của lõi: `LivestreamChatRoom(320, "dragontiger_314", luật)`. Luật của trang (họ C): số dư ≥ **10.000** (`CV:57`; client chặn
  `gold < 10 000`), ô nhập 100 (`SC:18801`), không giới hạn độ dài từ. Lõi lo socket chat, lịch sử 50 dòng, nhịp 3 + 1 dòng / 2 s, dòng rỗng.
- **Bot chat** (`RongHoLiveBotChatter`, mọi host, `ILivestreamChat.Tell` ⇒ bộ nhớ host, không DB, không tiền), người nói = khách bàn ảo:
  - gọi cửa vừa "cược" (chỉ khi ván còn nhận cược); phản ứng thắng / thua theo luật trả khi kết quả Dealer tới; câu vu vơ theo buổi
    (`ILiveChatClock.NowPart()`: câu "ai còn thức" chỉ Tối / Khuya);
  - **đọc cầu thật** từ đúng 35 kết quả trang đang hiện: bệt Rồng / Hổ ≥ 4 ván liền, vừa gãy bệt, 1-1 ≥ 4 ván; không có thì không nói;
  - **nói với dealer**: không bao giờ chữ "dealer"; xưng "em" (ưu tiên) / "chị"; tên riêng của phiên (`D.DealerName`; tên chung kiểu
    "Dealer 05" ⇒ câu không tên; tên làm câu > 50 ký tự ⇒ câu không tên);
  - slang đã duyệt (bú, dcm, clmm, vãi, xui điên, vợ ơi…) qua `BotPersonas.SlangChance`; kho câu họ (`RongHoChatComposer`, chỉ đọc) + câu riêng
    cho Hoà đồng hoa; biểu cảm `emo::N` của trang (`SH:43-97`: thắng 7 9 11 16, thua 2 10 12 15, nghĩ 13 20, vu vơ 4 17 24);
  - **không rep nhau**, không "@";
  - nhịp (`RongHoLiveChatPace`; **chủ dự án ghi chú thứ 7, 2026-11-17, mọi game C5 — "chat ảo RẤT ít"**, số chuẩn như 321/329): câu vu vơ
    10–20 s một câu, dồn tối đa 5, gọi cửa 40 ‰ mỗi khách mỗi ván, phản ứng 40 ‰, đọc cầu 55 % số ván cầu có chuyện; trần
    `RongHo:Live:Bots:ChatPerMinute` 20 (như 305/306; bản đầu là nhịp Bầu Cua Live — vu vơ 2–4 phút, 12 ‰, 25 %, trần 4 — chỉ ~1 câu/phút,
    không bao giờ chạm trần). Đo (đồng hồ giả, nửa giờ ván 45 s): 17 khách 5,9 câu/phút, 60 ⇒ 10,2, 500 ⇒ 18,4; không phút nào quá trần +
    dồn. Chỉ nói khi host có trang đang mở.
- **Tip ảo** (chỉ chat, 0 sổ cái): `ILivestreamChat.TellTip(320, tên, tiền)` ⇒ `BACK_USER_EVENT DEALER_TIPS`. Mỗi lượt cách
  `TipEverySeconds` tới gấp rưỡi (đề xuất 12 ⇒ 12–18 s); mệnh giá 1K 60 %, 5K 28 %, 10K 10 %, 20K và 50K 1 % mỗi loại; 25 % số lượt là tràng
  cùng một quà nhỏ (1K 80 %, còn lại 5K) 2–8 lần cách 0,5–2 s; trần riêng `TipsPerMinute` (đề xuất 24, dồn 8). Kiểm: 0 dòng `game.live_chat`,
  0 dòng `game.live_tip`, 0 bút toán (ĐỘT BIẾN THỬ).

### 4.4 Tip tiền thật (D2)

- 201 `{amount}`: `amount` phải là một trong 12 quà (`RongHoLiveWire.Gifts`, `SC:17907-18281`) ⇒ `TipAsync(320, phiên, amount)`.
- `Taken` ⇒ 108 (client tự đọc lại số dư); lõi kể dòng `DEALER_TIPS` cho cả phòng. `Refused InsufficientFunds` ⇒ 413. Không phải quà /
  `GameClosed` / `SessionEnded` / `Malformed` / `Busy` ⇒ 412 (client nói "Không đủ số dư" — chữ duy nhất nó có; R8). `Unknown` ⇒ không gì.
- 216 ⇒ 114 từ `ReadTopTippersAsync(320, 10)`; đọc lỗi ⇒ không gửi gì.

### 4.5 Bàn ảo (D4)

- Khách ảo (tên đám đông công dụng `Guests` của 320) "đặt" phỉnh ảo theo ván Dealer; cộng vào `tableBets`, `players`. Không cược, không dòng
  DB, không sổ cái.
- Kế hoạch thuần mỗi ván (gieo theo số ván Dealer ⇒ mọi host như nhau): số khách theo độ đầy của giờ (`BotAudience`, thêm dòng 320), phỉnh là
  chip của trang (10K…50M, nghiêng về chip nhỏ), Rồng / Hổ ~45 % mỗi bên, Hoà ~8 %, Hoà đồng hoa ~2 %; rải trong thời gian cược, ngưng trước
  giờ khoá của ta. **9/10 khách đang đứng đặt phỉnh mỗi ván** (`RongHoLiveVirtualPlan.BetChance` 0,9 — ghi chú thứ 7 của chủ, mọi game C5:
  số người trên trang là người đã đặt; KHÔNG dùng `RongHoLiveShape.BetChance` 0,57, đó là bàn đo của 507, giữ nguyên). Số đỉnh: **500 khách giờ
  cao điểm, mỗi khách ở 15 phút** như 305 (ghi chú thứ 7; bản đầu R6 như 323: 60 khách, 6 phút) — chưa đo live.
- Công tắc `RongHo:Live:Bots:Enabled` (bàn ảo), `ChatEnabled`, `VirtualTopEnabled`; compose `Crowd__Uses__320__Guests__*`, `…__Racers__Size`.

### 4.6 Xếp hạng thắng

REST `ranking?gameId=320` do lõi phục vụ ở game host (`C5Ranking`, live-core-7): người thật thắng trong ngày + người đua của làn
(`RongHoLiveVirtualTop : IC5VirtualRacers`, khuôn 323: 20 tên một ngày, dẫn đầu cuối ngày 200–800 tr, tăng theo ngày có trọng số khán giả,
tròn nghìn). Client đọc `code == 0` + `data[{displayName, total}]` (`VC:281-292`) — thân của lõi có đủ. Số bịa chỉ trong câu trả lời xếp hạng.

## 5. Lệnh

| code | Xử | Trả |
|---|---|---|
| 200 | `bets` mảng ≥ 1 dòng `{type ∈ 4 cửa, amount nguyên 1..2^53−1}`; `gameId` có mà khác `dt_314` ⇒ bỏ qua. Hợp lệ ⇒ `BetAsync(320, …)` | bảng dưới |
| 201 | §4.4 | 108 / 413 / 412 / không gì |
| 211 | §4.2 | 106 |
| 216 | §4.4 | 114 |
| khác | — | không gì (ném = đóng 1011) |

Trả lời 200 — chỉ sau COMMIT:

| Kết cục | Khung |
|---|---|
| khung hỏng / `NoRound` / `Refused` (khác thiếu tiền) | không gì: client đã tự chặn hết giờ / quá 500 tr; khung kế bật lại nút cược lại (`VC:744-745`) |
| `Taken` / `AlreadyTaken` | 103 `{bets: Stakes}` |
| `Refused InsufficientFunds` | 406 |
| `Busy` | 417 ("Máy chủ không ổn định vui lòng thử lại sau") |
| `MayBeTaken` | không gì; bật "đọc lại vị thế": lần kể sau đọc `StandingAsync`, gửi 103 nếu khác điều đã kể |

## 6. Vào giữa ván, vào lại, ván hoàn

- Vào giữa ván / vào lại (tab hiện lại, rớt socket): 100 mang `userBets` = vị thế trên R nếu R là ván đang kể và chưa hoàn, rồi 101 đúng pha và
  giây còn lại. Không gửi lại 104 của ván đã kể trước khi socket mở.
- Ván ta hoàn (không kết quả trong 10 phút, kết quả ghi trước giờ khoá, không đọc được, `live-void`): D có kết quả ⇒ vẫn 104 `win:{}` (soi cầu
  cập nhật đúng điều video cho thấy); D không có kết quả ⇒ không 104, ván kế mở như thường. Tiền hoàn hiện qua `refresh-money` (3 s).

## 7. Nối client (một vá — số do lead cấp; nhánh `live-rongho/client` từ `origin/main` repo client `1e2b2e25`, worktree `H:\client-live-rongho`)

- **CONFIG** (`RongHoLiveConfig.Keys`, dòng `C5BundleCatalog`; khoá đúng `IN:92-105`): `c5_rongholive_ws_url` = `GameSocket`,
  `c5_rongholive_chat_ws_url` = `ChatSocket`, `api_domain` = `ApiDomain`, `sport_domain` = `SportDomain`, `refresh_money_api_url` =
  `RefreshMoney`, `c5_rongholive_stream_token_api_url` = `StreamToken` (L2), `chat_ws_room_name` = `dragontiger_314` (cùng hằng với phòng
  chat). KHÔNG khoá trang player (`…_video_url_app`, `…_endpoint_web`): vé trả `data.url` (vá #38).
- **endpoints.json** (chỉ khoá của bundle): `c5-rongho-livestream.CONFIG_URL` = `/gw/live/c5/config/c5-rongho-livestream`;
  `.GET_RANKING_DOMAIN_URL` = `/api100/gameapi/public/ranking?gameId=` (không nằm trong CONFIG, HD §1). Còn lại `""` (CONFIG thắng).
- **Vá kỹ thuật** (người chơi không thấy, CLAUDE.md §7 "sửa thẳng"):
  - K1 `IN:107-116` `getLoginInfo`: không gọi HTTP — đọc `localStorage.user_token` / `refresh_token` của sảnh vào `C5_RHLGameBridge` rồi
    `getAgentLoginAccessToken()` (khuôn vá #35 của 323). Không đặt `expireIn`: `scheduledTrackingExpiredGameToken` (`VC:555-561`) không ai
    gọi trong bundle này (grep) — khác 327, nơi nó được gọi ở mỗi 100 (làn 327 xác nhận 16/11).
  - K2 `HN:140-152` `refreshToken`: ghi token mới vào `user_token` (bản gốc ghi nhầm vào `refresh_token`), đọc lại token của sảnh trước khi làm
    mới, `retryCount` về 0 khi làm mới thành công, hết lượt thì gọi hàm lỗi (gỡ cờ `isRefreshingMoney`). Không vá ⇒ số dư đứng im sau ~15 phút
    (HD §6). Làn 327 dính nửa sau, sửa cùng khuôn.
- **Vá người chơi thấy — đề xuất R9:** chuyển tab rồi quay lại trong ≤ 2 phút: GIỮ iframe video (không `cleanLiveStream`, không xin vé
  video mới), chỉ nối lại hai socket ngầm, không màn tải trừ khi nối chậm > 4 s; ẩn lâu hơn ⇒ như gốc. Khuôn #41 thu nhỏ (bundle này chỉ xoá
  video + nối lại, không tải lại cả game). Làn 327 chép y khuôn cho `c5_taixiujackpot`.
- **Bẫy C5 đã gặp, soi cho 320:** (1) chat không vẽ khi lịch sử rỗng — vòng ô của 320 vẽ dòng mới không phụ thuộc lịch sử (`CV:126-136`), kiểm
  ở G4; (2) chat lặp dòng — 320 xoay ô bằng `setSiblingIndex` sẵn; nghi dòng mới đè lịch sử khi lịch sử < 20 dòng (HD §7) — chỉ vá nếu G4 thấy
  (R10); (3) video kẹt ngoài màn hình (#40) — không dính (HD §8); (4) chuyển tab — R9.
- Build bằng `tools/build-web.ps1` (từ chối khi có CocosCreator khác chạy); ghi `VA-CLIENT.md`; không phát hành.

## 8. Kiểm

| Lớp | Loại | Nội dung |
|---|---|---|
| `Games.RongHo.Tests` · `RongHoLiveRulesTests` | thuần | 4 kết quả × 4 cửa so với lời giải độc lập; **52 × 52 cặp lá** ⇒ cửa thắng (`RongHoLiveCards`) so với lời giải độc lập, đếm đủ 2 704 ca và có mặt từng loại; dạng lạ ⇒ `null` (chữ hoa, khoảng trắng, dạng dài, rỗng, chuỗi dài, tên cửa khác); mọi cửa có giá trị; `Limits.AreSound`; chữ lịch sử |
| `Platform.GameHost.Tests` · `RongHoLiveFramesTests` | thuần, vàng | bảng pha §4.1 (biên `t = 1 s`, chưa có ván ta, `starting` chèn trước `betting`, `locked` một khung, 104 một lần); tên ô đúng từng ký tự của 100/101/103/104/106/108/114/406/412/413/417 kèm `file:dòng` client |
| `Platform.GameHost.Tests` · `SocketGatewayTests.RongHoLive.cs` | host thật + PG thật + `LiveFakeFeed`, **một host** | mở ⇒ 100 + 101; 200 hai cửa ⇒ 103 tổng, số dư đúng từng xu (`SELECT` sổ cái); thiếu tiền ⇒ 406, sổ không đổi; giờ khoá ⇒ đúng một `locked` rồi `waiting`; ván giả `suited_tie` ⇒ 104 `win` (Hoà 11×, Hoà đồng hoa 51×, Rồng ½) ⇒ số dư = trước − cược + về; socket thứ hai không cược ⇒ 104 `win:{}`; vào lại giữa ván ⇒ 100 `userBets`; `live-void` ⇒ hoàn đủ; 211 ⇒ 106 đúng dòng; 201 ⇒ 108 + sổ cái; 216 ⇒ 114; CONFIG qua `atob` có đúng khoá; đối soát `Livestream*` sạch |
| (cùng host) + `RongHoLiveVirtualTests`, `RongHoLiveChatTests` | thuần + host | bàn ảo (cùng số ván ⇒ cùng kế hoạch, không phỉnh sau giờ khoá, tổng = ta + ảo); bot (không "dealer", không "@", đọc cầu chỉ khi có, câu đêm chỉ Tối/Khuya); tip ảo: 0 `live_chat`, 0 `live_tip`, 0 bút toán |

Client C5 chỉ JSON ⇒ không nhánh MessagePack. Chạy tuần tự, chỉ các lớp trên, đòi `Total > 0`. **Đột biến (≤ 12):** Hoà đồng hoa không trả cửa
Hoà · Hoà trả Rồng 0 thay ½ · nhận chữ hoa · lệch cửa một · `betting` không xét `t` · `locked` mỗi nhịp tim · bỏ `starting` chèn · 104 trước
quyết toán · 103 gửi dòng thay tổng · khách ảo cược sau giờ khoá · tip ảo ghi sổ cái · CONFIG sai tên khoá ws.

## 9. Plan (mỗi bước một commit, ghi `NHAT-KY.md`)

1. **G1 luật** → `RongHoLiveRules`, `RongHoLiveGates`, `RongHoLiveCards`, dòng `LiveRulesCatalog` → verify: `RongHoLiveRulesTests` xanh,
   `Total` ≥ 2 704 + 16 ca; đột biến "Hoà đồng hoa không trả Hoà", "Hoà trả Rồng 0", "nhận chữ hoa" ĐỎ rồi khôi phục (sha256 khớp).
   - **G1 xong (2026-11-17):** `RongHoLiveRulesTests` 45/45 (16 ca kết quả × cửa + 2 704 cặp lá trong một bài), ba đột biến ĐỎ (3 / 4 / 5 bài).
2. **G2a khung + kể ván** → `RongHoLiveFrames`, `…Wire`, `…Game`, `…Seat`, `…Config`, dòng `LiveGameCatalog` + `C5BundleCatalog` → verify:
   `RongHoLiveFramesTests` + `SocketGatewayTests.RongHoLive` xanh trên PG `C:\pg-test:55433`; số dư so bằng `SELECT` sổ cái; đối soát 0 vi
   phạm; đột biến khung/pha của §8 ĐỎ.
   - **G2a xong (2026-11-17):** `RongHoLiveFramesTests` 15/15, `SocketGatewayTests.RongHoLive` 1/1 (host thật + PG thật, 1 phút 11 s). Quyết định
     "kể trạng thái nào" của seat là hàm thuần `RongHoLiveFrames.StatesOf` / `After` để kiểm được cả luật chèn `starting` (bài host không chạm
     tới: khoảng giữa hai ván vốn là `starting`). Đột biến 6/6 ĐỎ: `betting` dưới 1 s · `locked` mỗi lượt · bỏ chèn `starting` · kết quả trước khi
     ván ta kết · sai tên khoá CONFIG (thuần) · 103 gửi dòng thay vì tổng (host).
3. **G2b bàn ảo + chat + tip ảo + top ảo** → `…VirtualTable`, `…BotChatter`, `…VirtualTop`, compose, `BotAudience` → verify: các bài §8 + ca
   host "tip ảo 0 dòng"; `CrowdComposeTests` (tổng phần ghế + khách ≤ 0,5); đột biến "khách ảo cược sau khoá", "tip ảo ghi sổ" ĐỎ.
   - **G2b xong (2026-11-17):** `RongHoLiveBotTests` 20/20 (bàn ảo, lời, đọc cầu, dealer theo tên, câu theo buổi, nhịp + tip ảo ba giờ, top
     ảo), `SocketGatewayTests.RongHoLive` (bàn ảo tắt) + `…RongHoLiveGuests` (bàn ảo bật: phỉnh khách hiện trên bàn, tip ảo `DEALER_TIPS`,
     0 dòng `live_chat` / `live_tip` / `live_bet` / bút toán RK 32–33 của khách) trên PG thật; `CrowdComposeTests` 3/3, `BotAudienceTests` 6/6.
     Đột biến ĐỎ: khách đặt phỉnh sau giờ khoá · gọi bệt 3 ván (đọc cầu bịa) · tip ảo đi đường câu chat thường.
4. **G3 client** → vá (K1, K2, + R9 nếu duyệt) + 2 khoá endpoints.json, build tái lập → verify: `git diff` repo client chỉ chạm các tệp kê;
   bản build có mã vá (grep hiện vật); trang mở cục bộ tới 100.
   - **G3 xong (2026-11-17):** vá #50 ở `live-rongho/client` `49f23a0d` + `87696a10`; build tái lập `tools/build-web.ps1` từ `87696a10`
     (`build-info.json` `dirty: false`, 1 759 s); bundle `c5-rongho-livestream` mang `VIDEO_KEPT_HIDDEN_MS`, `hiddenAt`,
     `reconnectSocketsQuietly`, đọc `user_token` / `refresh_token` của sảnh; `endpoints.json` có hai khoá.
5. **G4 e2e client thật cục bộ** (`e2e/rongholive-local.mjs` + `rongholive-flow.mjs`, khuôn `baucualive-*`; ván giả `live-fake-round 320 --result …`)
   → vào bàn, cược (chip, đặt lại, X2), "Ngưng cược" đúng lúc ta khoá, kết quả ba loại (Rồng, Hoà, Hoà đồng hoa) "+tiền", số dư khớp sổ, lịch sử
   106, tip + 114, xếp hạng, vào lại giữa ván, ván hoàn, chuyển tab (nếu R9), token hết hạn ⇒ số dư vẫn chạy (K2: rút hạn token trong bài) →
   verify: ảnh chụp + bảng khung đã bắt + `SELECT` sổ cái từng bước; viết `HUONG-DAN-THU-RONG-HO-LIVE.md`.
   - **G4 xong (2026-11-17):** client thật trên bản build G3 — bàn ảo tắt 32/32, bàn ảo bật (`E2E_VIRTUAL=1`) 33/33 (phỉnh khách trên
     101 và trên trang, chat + tip ảo của khách tới trang, không chữ "dealer", 0 dòng cược / chat / tip của khách). R10 không cần: phòng hai dòng
     vẽ đúng, không khoảng trống, không đè. Không chạy trên client: đặt lại / X2, vào lại giữa ván, ván hoàn (bài host + `HUONG-DAN` bước 3, 8, §4).
6. **G5 bàn giao** → gộp `origin/main`, build cả solution, chạy lại các lớp, đẩy `origin game/live-rongho`, nhắn lead (commit, số test, đột
   biến, tệp dùng chung, nhánh client + commit, tên đám đông 320 đứng trước 323 nên dời tên 323… một lần lúc deploy).

## 10. Quyết định của chủ dự án

**2026-11-17 (hộp chọn của phiên làn):** R1 = **Hoà cũng trả** (Hoà đồng hoa ⇒ Hoà 1:11 + Hoà đồng hoa 1:51 + Rồng / Hổ hoàn ½; khung thật
xác nhận đúng luật upstream: `win_options ["tie","suited_tie"]`, HD §10 X3) · R5 = **A** (ô lá trống khi gương không có lá) · R9 = **vá giữ
video** · R2, R3, R4, R6, R7, R8, R10 **theo đề xuất**.

Bảng đề xuất lúc G0 (lưu lại):


| # | Câu hỏi | Đề xuất |
|---|---|---|
| **R1** | Bảng trả. Ảnh client: Rồng / Hổ 1:2, Hoà 1:11, Hoà đồng hoa 1:51, Hoà thì Rồng / Hổ hoàn ½. "1:N" đọc là N lần gồm vốn (như 507). Khi ra **Hoà đồng hoa**: cửa Hoà có trả 1:11 không, Rồng / Hổ có hoàn ½ không? | **Có cả hai** (Hoà đồng hoa cũng cùng điểm; client sáng cả cửa Hoà, `VC:654-657`). Khác: cửa Hoà thua khi Hoà đồng hoa ⇒ RTP cửa Hoà 63,5 % |
| R2 | Mức cược | tối thiểu 10.000, bội 10.000, trần 500 tr / cửa, 2 tỷ / ván; phế 0 |
| R3 | Một người được cược cả Rồng lẫn Hổ trong một ván? | **Được** (client cho, không thấy chặn) |
| R4 | Đếm ngược và "Ngưng cược" | tới **giờ khoá của ta** (Dealer − 3 s) — như 323 |
| R5 | Hai lá bài ở popup lịch sử cược. Gương ván chỉ có lá ở ván nạp từ lịch sử (hiếm); ván chốt bằng 104 không có lá | **A:** ô lá trống khi không có (không lõi) · **B:** xin lõi giữ lá từ lịch sử của lần nối sau (cột ghi-một-lần, migration của lõi) — chờ bắt khung (X2): nếu 101 pha kết quả có lá thì lõi lấy thẳng. Đề xuất **A ở v1**, B nếu chủ muốn thấy lá |
| R6 | Bàn ảo: số khách | như 323 — 60 khách giờ cao điểm, mỗi khách ở 6 phút; Rồng / Hổ ~45 % mỗi bên, Hoà ~8 %, Hoà đồng hoa ~2 %. **Đổi 2026-11-17 (ghi chú thứ 7 của chủ, mọi game C5):** 500 khách, 15 phút, 9/10 khách đặt mỗi ván; chat 20 câu/phút (§4.3, §4.5) |
| R7 | Soi cầu không reset theo hộp bài (gương không biết lúc đổi hộp) | luôn 35 ván gần nhất; không gửi `newshoe` |
| R8 | Tip bị từ chối vì lý do khác thiếu tiền: client chỉ có chữ "Không đủ số dư" | gửi 412 (chữ đó), như hành vi gốc của mã lỗi |
| **R9** | Chuyển tab rồi quay lại: bản gốc xoá video + màn tải + nạp lại video (~4 s) | **Vá:** ẩn ≤ 2 phút giữ video, nối lại ngầm; lâu hơn như gốc (cùng khuôn 327) |
| R10 | Nếu G4 thấy dòng chat mới đè lịch sử khi phòng ít dòng | vá luôn trong cùng số vá (người chơi thấy — xin duyệt trước, kèm ảnh) |

Chỉ báo để biết: không hũ (client không có); xếp hạng thắng + top ảo, xếp hạng tip, chat + bot, tip thật đều theo chuẩn đã chạy của 323.

## 11. Cần ở lõi / lead (DỪNG ở đó, không tự thêm)

- **L1** (R5 = A nên không cần cho v1): khung thật cho thấy lá có sẵn ở MỌI ván — ô `cards` của 104 và 101 `result` (HD §10 X2) — mà feed
  chỉ lưu `{"result": …}`. Nếu sau này chủ muốn thấy lá: lõi thêm `cards` vào JSON cột `result` lúc chốt (không migration: `result` là
  `jsonb`, ghi cùng lần) + một đường đọc cho làn. Báo lead khi bàn giao, không chặn.
- **L2** — **xong** (phiên Lõi Live xác nhận 2026-11-17: khoá là của làn, giá trị `C5Urls.StreamToken`): CONFIG của 320 mang `c5_rongholive_stream_token_api_url` = `C5Urls.StreamToken` — chỉ URL, không khoá trang
  player. `stream-token` của lõi tự tìm game theo `groupId` + `streamId` (`LiveEndpoints.Video.cs:83-99`).
- **L3** — phần prod **xong** (phiên game-live đọc chỉ-đọc 2026-11-16: số ván liền nhau, `result_raw` luôn chữ cửa — HD §10 X5, X7). Bản bắt
  khung upstream (X1–X4, X6): phiên game-live đang chạy observer chỉ-đọc.
- **L4** (lead): số vá client.
- Không migration, không dấu EF (dải V379–V381, `20261113160000` không dùng — trừ khi L1 cần, và khi đó là của lõi).

## 12. Tệp dùng chung (chỉ THÊM)

`LiveRulesCatalog.cs`, `LiveGameCatalog.cs`, `C5BundleCatalog.cs` (mỗi tệp 1 dòng), `BotAudience.cs` (1 dòng 320), `deploy/compose.yml` (chỉ khoá
`RongHo__Live__Bots__*`, `Crowd__Uses__320__*`), `CLAUDE.md` (bảng thuật ngữ), `docs/README.md`, `docs/NHAT-KY.md`, `docs/VA-CLIENT.md`; repo
client: `build-templates/web-mobile/endpoints.json` (2 khoá của bundle), các tệp của bundle `c5-rongho-livestream`. Nếu có bài liệt kê kiểu của
namespace `Platform.GameHost.Games.RongHo` (như `BauCuaHostingTests` loại `.Live`): thêm điều kiện loại `.Live`. **Không** chạm: `Program.cs`,
Dockerfile, `Platform.slnx`, migration, tệp lõi, tầng họ Rồng Hổ (kho câu `RongHoChatComposer` chỉ đọc).

## 13. Thuật ngữ mới (cho bảng cuối `CLAUDE.md`, thêm ở commit có mã)

| Tiếng Việt | Trong mã |
|---|---|
| luật Rồng Hổ Live (320; Rồng/Hổ 1:2, Hoà 1:11, Hoà đồng hoa 1:51, Hoà hoàn ½ Rồng/Hổ) / tên cửa trên dây C5 ↔ cửa lưu 1..4 / lá của ván để vẽ (`s<chất>v<giá trị>`) | `RongHoLiveRules` / `RongHoLiveGates` / `RongHoLiveCards` |
| Hoà đồng hoa (cùng điểm, cùng chất) | `suited_tie` (`RongHoLiveGates.SuitedTie`) |
| game Rồng Hổ Live trên socket C5 / phần của nó trên một socket / khung dựng từ bàn host đọc / CONFIG của bundle | `RongHoLiveGame` / `RongHoLiveSeat` / `RongHoLiveFrames` / `RongHoLiveConfig` |
| bàn ảo / bot chat / nhịp nói / lời / có trang đang mở / công tắc / top ảo | `RongHoLiveVirtualTable` / `RongHoLiveBotChatter` / `RongHoLiveChatPace` / `RongHoLiveChatComposer` / `RongHoLiveAudience` / `RongHoLiveBotOptions` (`RongHo:Live:Bots:*`) / `RongHoLiveVirtualTop` |
