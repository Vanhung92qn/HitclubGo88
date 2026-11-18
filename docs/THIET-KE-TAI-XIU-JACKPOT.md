# Thiết kế — TÀI XỈU JACKPOT (gid 327) trên lõi Live

Ngày: 2026-11-16 · Trạng thái: 🟢 HIỆN HÀNH — thiết kế, plan và câu hỏi của làn `game/live-c5taixiu` (`H:\game-live-c5taixiu`, cắt từ
`origin/main` `8af75ae3`, đã có `live-core-1..9` + `live-shared-1`): luật trả, khung dây trên vỏ C5 của lõi, kể ván, bàn ảo + chat + tip,
nối client. **Chủ dự án duyệt 2026-11-16 (§10): hũ thật như 305/306, cho cược hai phía, chuẩn chat mới nhất, các câu còn lại theo đề xuất
(cả vá chuyển tab).** Đã đối chiếu bản bắt upstream (HOP-DONG §4, §5). Vá client **#45** (lead cấp). Hợp đồng dây: `HOP-DONG-TAI-XIU-JACKPOT.md`. Lõi: `THIET-KE-LIVE.md`,
`HUONG-DAN-VIET-GAME-LIVE.md` (hướng dẫn thắng khi mâu thuẫn). Khuôn: làn Bầu Cua Live (`THIET-KE-BAU-CUA-LIVE.md`, cùng vỏ C5, đã lên prod).

## Mục lục
0. Tóm tắt · 1. Phạm vi và điều đã chốt · 2. Kiến trúc và tệp · 3. Luật · 4. Kể ván · 5. Lệnh · 6. Vào giữa ván, vào lại, ván hoàn ·
7. Nối client · 8. Kiểm · 9. Plan · 10. Câu hỏi cho chủ dự án · 11. Cần ở lõi / lead · 12. Tệp dùng chung · 13. Thuật ngữ mới

## 0. Tóm tắt

- Làn **không viết đường tiền**: cược qua `ILiveBetDesk`, mở / khoá / quyết toán / hoàn là người lái của lõi; AK 73 / RK 32; tip thật qua
  `TipAsync` (AK 74 / RK 33). Không migration, không loại tài khoản mới, không công tắc mới.
- Làn viết: (1) `TaiXiuC5JackpotRules : ILiveRules` — đọc `"1,1,3"`, Tài/Xỉu theo tổng (≤ 10 Xỉu), Chẵn/Lẻ theo tổng, cửa thắng trả
  **1,95 × gồm vốn** như client in (`1:1.95`, ảnh luật "đã bao gồm tiền cược"), bộ ba không ngoại lệ; (2) `TaiXiuC5JackpotGame : IC5LiveGame`
  trên `/ws/c5-live` (`gameId` `sb_77782`) — khung 100/103/104/106/108/114/117/118/406/412/413/417 + "bàn lúc này" mỗi giây, dựng thuần từ
  `LiveTableView`; (3) bàn ảo + bot chat + tip ảo + top ảo theo chuẩn 305/306/323; (4) vá client (đăng nhập theo phiên sảnh + `expireIn`,
  lỗi làm mới token, khoá endpoints.json, chuyển tab kiểu #41 cùng làn 320); (5) bài kiểm + e2e client thật với ván giả.
- **Hũ thật (Q1 = a, chủ duyệt):** luật nổ đã biết và đã kiểm trên khung thật (§3.3) nhưng gương ván của lõi **không có gì về hũ** của bàn C5, kho
  hũ chỉ nhận 305/306, và slot hai viên của trang quay mãi nếu server không bao giờ gửi `jackpot` ⇒ cần lõi mở rộng feed + kho hũ cho C5 (§11 L2, L3;
  lead điều phối chung cho 327 + 329). Làn làm phần không hũ trước (G1–G4), phần hũ (G2c) khi lõi có. **Cập nhật 2026-11-17:** lõi bước A
  (L2, main `34795fb2`) đã lên — trang hiện số hũ và slot của Dealer (G2c-hiển thị, xong); tiền nổ chờ lõi bước B (L3).

## 1. Phạm vi và điều đã chốt

| # | Đã chốt | Nguồn |
|---|---|---|
| D1 | Lớp tiền Live chung; kết quả Dealer; không RNG, không cần gạt kết quả; phế 0 | THIET-KE-LIVE §1, §9 Q4 |
| D2 | Tip là tiền thật, ví chính → nhà cái, qua lõi | THIET-KE-LIVE §9 (2026-11-13) |
| D3 | Chat của ta (phòng của lõi) + bot chat ảo; không chép chat upstream | THIET-KE-LIVE §9, D6 |
| D4 | Người / số người / tổng cược trên bàn = người của ta + khách bàn ảo của làn (chỉ hiển thị); không số upstream | prompt làn (chuẩn 305/306/323) |
| D5 | Xếp hạng thắng = người thật + người đua ảo (lõi `C5Ranking`, làn cài `IC5VirtualRacers`) | THIET-KE-LIVE §5.16 |
| D6 | Vá client, không làm `loginAccessToken` | Q10 = B |
| D7 | Vé video: lõi (C3a.2, vá #38/#39); làn không chế vé, không khoá video trong CONFIG | HUONG-DAN §2.10 |
| D8 | **Hũ thật như 305/306** (đổi Q11 "chỉ hiển thị" của 2026-11-12) | chủ dự án 2026-11-16 (Q1 = a) |
| D9 | Không cân cửa; cho cược cả hai phía một ván | chủ dự án 2026-11-16 (Q4, Q3 = B) |
| D10 | Chuẩn chat mới nhất trên main (không rep, không chữ "dealer", tip ảo 12–18 s + tràng, trần tip riêng) | chủ dự án 2026-11-16 (Q11) |

Ngoài phạm vi: trang admin (không cần gạt kết quả), "Siêu…"/cửa phụ (bundle không có), MessagePack (client chỉ JSON).

## 2. Kiến trúc và tệp

| Tầng | Tệp (mới) | Nội dung |
|---|---|---|
| Luật thuần | `backend/src/Games.TaiXiu/C5Jackpot/TaiXiuC5JackpotRules.cs` | `ILiveRules` + `ILiveJackpotRules` của 327; đọc `"a,b,c"` thành `Dice` của họ |
| | `…/C5Jackpot/TaiXiuC5JackpotGate.cs` | 4 cửa lưu 1..4 (Tài, Xỉu giữ giá trị `Side` của họ — như 305) |
| | `…/C5Jackpot/TaiXiuC5JackpotSlot.cs` | đọc slot hai viên; cửa nổ theo ảnh luật (1-1 + 1-1-1 ⇒ Xỉu + Lẻ, 6-6 + 6-6-6 ⇒ Tài + Chẵn) |
| Host (thuần) | `backend/src/Platform.GameHost/Games/TaiXiu/C5Jackpot/TaiXiuC5JackpotWire.cs` | tên trên dây (`sb_77782`, mã khung, `big`…, trạng thái), quà tip |
| | `…/TaiXiuC5JackpotFrames.cs` | chọn pha (§4.1), dựng mọi khung từ `LiveTableView` + giờ + điều seat nhớ |
| Host | `…/TaiXiuC5JackpotGame.cs` · `…Seat.cs` · `…Hosting.cs` | `IC5LiveGame` + trí nhớ một socket + lệnh; dòng đăng ký (phòng chat, bàn ảo, chatter, top ảo) |
| | `…/TaiXiuC5JackpotVirtualTable.cs` · `…Crowd.cs` · `…BotChatter.cs` (+ `ChatPace`, `ChatComposer`, `BotOptions`) · `…VirtualTop.cs` | bàn ảo, tên đám đông, bot chat + tip ảo, người đua — khuôn 323 |
| Hạ tầng | `…/Games/Live/Shell/C5BundleCatalog.cs` +1 dòng · `TaiXiuC5JackpotConfig.cs` (Infrastructure, thư mục bản) | CONFIG của bundle (§7.2) |
| Đăng ký | `LiveRulesCatalog.cs` +1 dòng `[327] = new global::Games.TaiXiu.C5Jackpot.TaiXiuC5JackpotRules(),` · `LiveGameCatalog.cs` +1 dòng `services => TaiXiu.C5Jackpot.TaiXiuC5JackpotHosting.AddTaiXiuC5Jackpot(services)` | không sửa `Program.cs` |

- Phụ thuộc: `Games.TaiXiu` chỉ `Platform.Core` (đã có). Tầng họ (`Dice`, `Side`) dùng chung, không sửa. Bản 305 (`Games.TaiXiu/Live`,
  `Platform.GameHost/Games/TaiXiu/Live`) và các bản Tài Xỉu đang chạy: **chỉ đọc** — dùng lại kho câu của họ (`TaiXiuChatComposer`) và phép
  thuần của lõi (`LiveBanter`, `ILiveChatClock`); không gọi chéo vào lớp của bản 305 (hai bản không lẫn tên — CLAUDE.md §2).
- Socket C5 tự kể theo nhịp tim ⇒ không người kể riêng (HUONG-DAN §2.3).

## 3. Luật — `TaiXiuC5JackpotRules`

### 3.1 Cửa, trả, giới hạn

- `GameId` 327. `Gates` = Tài 1 · Xỉu 2 · Chẵn 3 · Lẻ 4 (trên dây `big` `small` `even` `odd`). `RakeBp` 0.
- `Returns(raw)`: đúng `"d,d,d"` — ba chữ số ASCII 1–6 cách nhau một dấu phẩy, không khoảng trắng, không gì khác (5 ký tự) ⇒ `Dice` của họ ⇒
  Tài/Xỉu theo `Dice.Winner` (tổng > 10 Tài), Chẵn/Lẻ theo tổng; cửa thắng **19 500**, cửa thua 0. Mọi dạng khác ⇒ `null` (lõi hoàn ván).
  Bộ ba trả theo tổng như mọi bộ (§1, HOP-DONG §5).
- `Limits` (đề xuất Q2): `LeastBet` 10 000, `StakeUnit` 10 000 (mọi chip của trang là bội 10K), `MostPerGate` 500 000 000 (trang tự chặn và
  nói "500M một cửa"), `MostPerRound` 2 000 000 000 (4 × 500M). Phải `AreSound` (bài thuần). Chủ duyệt (Q2).
- `ExclusiveGates` rỗng (Q3 = B: cho cược cả hai phía, như trang gốc).
- `GateWords`: Tài · Xỉu · Chẵn · Lẻ. `ResultWords`: `"1-1-3(Xỉu, Lẻ)"` — khuôn họ (`HistoryRounds`: `3-4-5(Tài)`; 305 `3-4-5(Tài, Chẵn)`).

### 3.2 Cân cửa (Q4)

Không: ván do Dealer quyết, nhà cái nhận cả hai phía như 305; cân cửa của họ (hoàn phần lệch) không có trên client này (không khung, không chữ).

### 3.3 Hũ — luật nổ (ảnh luật, HOP-DONG §5)

- Nổ khi slot hai viên `X-X` VÀ bàn `X-X-X` với X = 1 (cửa **Xỉu + Lẻ**) hoặc X = 6 (cửa **Tài + Chẵn**). Khác 305 (mọi X) ở chỗ chỉ hai mặt.
- **Đã kiểm trên khung thật** (HOP-DONG §5): bộ ba là điều kiện cần — 21 ván slot đôi + bên của mặt đó thắng mà không bộ ba đều không nổ; 5 lần nổ
  gần nhất đều là bộ ba trùng slot. Mặt slot chỉ 1 hoặc 6. Luật vẫn đọc mọi mặt 1–6 (slot `"3,3"` + `"3,3,3"` ⇒ không nổ: ảnh chỉ nêu 1 và 6).
- **Cửa chia:** theo ảnh luật — hai cửa (Tài + Chẵn, Xỉu + Lẻ), như 305. Bản ghi upstream chỉ nêu một (`betType` big / small) và không phân biệt
  được (HOP-DONG §10.1); lệch thì đổi `PoppedGates` sau khi có bằng chứng (một dòng + bài).
- Phần mỗi người = cược của người đó ở các cửa nổ / tổng cược ở các cửa nổ × hũ lúc nổ — đúng cách lõi chia hũ 305/306 (§5.14 lõi).
- **Lời nổ là của upstream** (như live-core-8): lõi chỉ trả khi `isJackpot` của 104 nói nổ; luật làn chỉ nói CỬA NÀO. Luật thuần viết ở G1, test vét
  cạn 36 slot × 216 bộ.

## 4. Kể ván (`TaiXiuC5JackpotFrames`, thuần, đồng hồ `TimeProvider` của host)

### 4.1 Pha client từ bàn host đọc

D = ván Dealer mới nhất, R = ván ta mới nhất (`LiveTableRead`), `now` = đồng hồ host, `t = R.ClosesAt − now`.

Theo đúng chuỗi upstream (HOP-DONG §4: `betting` → `locked` ~5 s → `waiting` → `starting` mang `result` → `betting`; không bao giờ `result`):

| Bàn | `state` | `timer` |
|---|---|---|
| D có kết quả (luật đọc được) | `starting` + `result` (+ 104, §4.2) | 0 |
| D mới, chưa có R của D, còn mở được (`now < D.ClosesAt − CloseMargin − LeastWindow`, `LiveBettingOptions` của 327) | `starting` | 0 |
| R là ván của D, `Open`, `t ≥ 1 s` | `betting` | `⌊t⌋` |
| R là ván của D, khác (khoá, `t < 1 s`, hoàn…), D chưa kết quả, `now < D.ClosesAt + 5 s` | `locked` | 0 |
| như trên, `now ≥ D.ClosesAt + 5 s` (Dealer lắc; 5 s = `locked` đo được ở upstream) | `waiting` | 0 |
| D mới, không còn mở được (vào muộn, công tắc đóng) | `locked` / `waiting` theo `D.ClosesAt` | 0 |

- **Khoá không bao giờ muộn hơn lõi:** `betting` chỉ khi còn ≥ 1 s, khung tới ít nhất mỗi giây ⇒ khung `betting` cuối bị thay trước `R.ClosesAt`.
  Đếm ngược tới **giờ khoá của ta** (Dealer − 3 s; Q8) ⇒ "Ngưng cược" hiện đúng lúc lõi khoá.
- 🔴 **`starting` bắt buộc mỗi ván** (HOP-DONG §4): seat nhớ ván Dealer đã kể `starting`; khung `betting` đầu của một ván mà seat chưa kể
  `starting` thì gửi một khung `starting` ngay trước (ván mở trong cùng một lần đọc 500 ms vẫn có). Ván đang chạy lúc mở trang được tính là đã
  kể (khỏi xoá `userBets` vừa gửi ở 100).
- Giữa kết quả và ván kế, `starting` kéo dài như upstream (~6 s: tới khi Dealer mở ván kế và lõi mở ván ta). Upstream gửi `timer` 0 ở mọi pha
  ngoài `betting`; ta cũng vậy.

### 4.2 Khung

| Khi | Khung |
|---|---|
| Lần kể đầu | 100 `{code, user: DisplayName, roundNumber, state, timer, dealerName, tableBets, tableBetsPlayers, history, userBets, jackpotAmounts?, jackpot?}` |
| Mỗi thay đổi và mỗi nhịp tim | 101 `{code, user, roundNumber, state, timer, dealerName, tableBets, tableBetsPlayers, result?, jackpotAmounts?, jackpot?}` — client không có nhánh 101, chỉ đọc ô chung (HOP-DONG §3.1) |
| D có kết quả và R của D đã kết (quyết toán / hoàn) hay không có R | 104 `{code, roundId, result:"a,b,c", jackpot?, isJackpot, win_options, win}` một lần mỗi (socket, ván Dealer), cho **mọi** socket ở bàn (như upstream); người có cược: `win` đọc từ vị thế (`StandingAsync`, sau COMMIT) |

- `roundNumber` = `D.SessionId` (ván giả ≥ 9·10¹⁵, < 2^53). `dealerName` = `D.DealerName ?? ""`. `user` = `Session.DisplayName`.
- `history` = `view.Results` (mới nhất trước) `[{roundNumber, result}]`, chỉ chuỗi luật đọc được; trang lấy 35.
- `tableBets` `{big, small, even, odd}` = `Totals` của R khi R là ván đang kể **+ phỉnh khách ảo** (D4); `tableBetsPlayers` = `PlayersByGate` + khách ảo.
  Cửa 0 vẫn gửi `0` (trang giữ số cũ khi 0 — `starting` đã xoá nhãn đầu ván).
- `userBets` (100) / `bets` (103): tổng của người chơi mỗi cửa (`StandingAsync`), chỉ cửa > 0.
- `win_options`: tên hai cửa thắng theo luật. `win`: mỗi cửa thắng của người này ⇒ ⌊cược cửa × 19 500 / 10 000⌋ = tiền về **gồm vốn** (Q9); tự
  khẳng định Σ = `Returned` của vị thế, lệch ⇒ `win:{}` + log (khuôn 323 `GateReturns`). Ván hoàn / không cược ⇒ `win:{}`.
- Số dư: trang không đọc 102 (HOP-DONG §3.5) — chỉ refresh-money; server không gửi 102.

### 4.3 Chat của ta + bot chat ảo (chuẩn 305/306/323)

- **Phòng:** `LivestreamChatRoom(327, "sicbo_77782", new LivestreamChatRules(LeastBalance: 20_001, MostLength: 150))` — client chặn khi
  `gold <= 20.000` (DEF:108, CHAT:54-56), ô nhập 150 (SCN), không giới hạn từ (HUONG-DAN §2.7 bảng họ C). Lõi lo socket `/ws/c5-chat`,
  dòng `""` bị bỏ, `BACK_*`, tip `DEALER_TIPS "<tiền>-<nhãn>"`. CONFIG `chat_ws_room_name` = `sicbo_77782`.
- **Bot chat** (`TaiXiuC5JackpotBotChatter`, mọi host; `ILivestreamChat.Tell` ⇒ bộ nhớ host, không DB, không tiền), người nói = khách bàn ảo:
  - **Biết giờ:** `ILiveChatClock.NowPart()` ⇒ `DayPart`; câu đêm ("ai còn thức"…) chỉ Tối/Khuya.
  - **Đọc cầu thật** từ `history` trang đang hiện: bệt (≥ 4 cùng phía), vừa gãy, 1-1 — Tài/Xỉu và Chẵn/Lẻ; không cầu ⇒ không nói cầu.
  - **Gọi cửa** khách vừa đặt; **phản ứng** sau kết quả (thắng / thua theo luật); **câu vu vơ**; **slang** chủ duyệt (bú, dcm, clmm, vãi, xui điên,
    vợ ơi…) theo `BotPersonas.SlangChance`; nhịp dồn quanh kết quả, thưa giữa ván; trần `TaiXiuC5Jackpot:Bots:ChatPerMinute`.
  - **Nhịp (ghi chú 7 của chủ, 17/11 — số Techplay cho mọi game C5, "chat ảo RẤT ít"):** câu vu vơ mỗi 10–20 s, dồn tối đa 5 câu, gọi cửa
    40 ‰, phản ứng 40 ‰, đọc cầu 55 %; trần 20 câu/phút (như 305/306; mặc định mã + compose). Nhịp cũ (khuôn 323: vu vơ 2–4 phút, 12 ‰,
    25 %, trần 4) chỉ ra ~1–2 câu/phút. Đo 30 phút ván 60 s (cược 19 s, ta khoá 17 s): 17 khách 5,25 · 60 khách 8,43 · 500 khách 13,61
    câu/phút, không phút nào quá trần + dồn (thấp hơn 321 vì cửa sổ cược ngắn hơn: câu gọi cửa chờ quá giờ khoá thì bỏ).
  - **Nói với dealer:** nhóm câu riêng, xưng "em" (ưu tiên) / "chị", dùng **tên thật của dealer** (`LiveDealerRound.DealerName`) khi là tên người
    và câu ≤ 50 ký tự; tên chung kiểu "Dealer 05" ⇒ câu không tên; **không bao giờ chữ "dealer"**.
  - **Không rep nhau** và **tip ảo dày** theo chốt MỚI NHẤT của chủ (2026-11-16, sau khi thử prod 305/306/323 — đã trên main) — khác chữ của prompt
    làn (rep 5–10 s, tip 25–40 s): Q11.
- **Tip ảo của khách:** `ILivestreamChat.TellTip(327, tên, tiền)` — chỉ dòng chat (Kind = Tip ⇒ `DEALER_TIPS`), **0 dòng `game.live_chat`, 0
  `game.live_tip`, 0 bút toán** (bài host đếm trên PG thật + đột biến). Mệnh giá theo tỉ trọng 1K ~60 % · 5K ~28 % · 10K ~10 % · trên 10K hiếm
  (đều là quà của trang); tràng cùng một quà nhỏ 2–N lần cách 0,5–2 s; nhịp `TipEverySeconds` + trần riêng `TipsPerMinute` (số theo Q11).
- Chỉ nói khi host có trang đang mở (khuôn `BauCuaLiveAudience`).

### 4.4 Tip thật (D2)

201 `{amount}` ∈ 12 quà (HOP-DONG §2) ⇒ `TipAsync(327, phiên, amount)`. Trả lời (sau COMMIT của lõi):

| Kết cục | Khung |
|---|---|
| `Taken` | 108 (trang tự đọc refresh-money); lõi kể `DEALER_TIPS` cho cả phòng |
| `Refused InsufficientFunds` | 413 ("Không đủ số dư") |
| `Refused` khác (phiên hết, bàn đóng, không phải quà) | 1 `{code:1, message}` — trang không đọc (không có lời đúng cho các lý do này; 412 nói "Không đủ số dư" là sai) |
| `Busy` | 417 (popup "Máy chủ không ổn định…") |
| `Unknown` | không gì; không tip lại (số dư thật qua refresh-money) |

216 ⇒ 114 `ReadTopTippersAsync(327, 10)`; đọc lỗi ⇒ không gửi (không bao giờ bảng rỗng giả).

### 4.5 Hũ trên dây (Q1 = a, hũ thật; G2c — hiển thị xong trên L2, tiền khi lõi có L3)

| Ô | Nguồn | Khi |
|---|---|---|
| `jackpotAmounts.jackpot` | số hũ của ván Dealer (`LiveDealerRound.JackpotAmount`, feed C5 ghi từ `jackpotAmounts` mỗi 101 — lõi bước A) | 100 / 101 có số; chưa có số ⇒ vắng (trang giữ số đang hiện), không bao giờ 0 bịa — **xong** |
| `jackpot` `["a","b"]` | slot của ván Dealer (`LiveDealerRound.JackpotRaw`, feed ghi một lần từ `locked` của upstream), hai chuỗi | 100 / 101 / 104 khi gương có và đọc được; **không bao giờ ở khung `betting`** (trang dừng cuộn đang quay của ván) — **xong** |
| 104 `isJackpot` | `true` chỉ khi lõi đã quyết lần nổ trên ván ta (lời upstream + luật cửa) | giữ `false` tới lõi bước B: hoạt cảnh nổ mà không ai được chia thì người thắng thấy "nổ" mà không nhận gì |
| 104 `win.jackpot` | suất của chính người nhận (`Shares` của lõi, `Wallet`) | người có suất |
| 117 / 118 | lần nổ thật của Dealer + phần chia của bàn ta (khuôn `ReadSunwinPopsAsync`); ván ta không có ⇒ khách ảo tất định (chỉ hiện) | lệnh 219 / 220 |

- Ván không có slot trong gương (ván giả, feed lỡ khung `locked`): không gửi `jackpot` ⇒ slot quay tới khung có slot kế tiếp. Không tự chế slot
  hay số hũ.
- 🔴 Luật **không khai** `ILiveJackpotRules` tới lõi bước B (lead, 2026-11-17): bước A đưa 327 vào `LiveJackpotStore.Games`, nên khai báo sẽ làm
  `LiveHosting.HasJackpot` cấp kho hũ cho người lái 327 (trả tiền nổ) và đối soát đòi lần nổ lõi chưa làm. `PoppedGates` + bài + đột biến giữ nguyên;
  bước B thêm lại đúng một khai báo (và bỏ `SuppressMessage` CA1822 trên `PoppedGates`).
- Bàn ảo: đăng ký `ILiveShownStakes` (cược khách đã hiện tới giờ khoá) như 305/306 — khách được "chia" chỉ để hiện.
  **Xong 2026-11-18 (chủ chốt chia NHƯ 305/306; đặc tả của Lõi Live):** `TaiXiuC5JackpotVirtualTable : ILiveShownStakes`, đăng ký ở
  `TaiXiuC5JackpotHosting` (lõi chỉ dùng khi luật 327 là luật hũ — gộp main lúc nào cũng an toàn). `AtClose(sessionId)`: mọi phỉnh của kế hoạch
  ván đó, một dòng mỗi (khách, cửa), tên như đã hiện; `[]` khi bàn tắt hoặc ván vẽ lúc cài đặt bot ẩn game; `null` khi host không có kế hoạch
  của ván, hoặc vẽ nó lúc CHƯA biết ai đứng ở bàn (chưa đọc được cài đặt bot, hay tên đám đông lần nào — `TaiXiuC5JackpotCrowd.Knows`).
  - Kế hoạch nhớ theo ván (`PlansKept` 4, khuôn 306), mỗi ván vẽ MỘT lần (ngoài khoá, giữ dưới khoá: bản giữ trước thắng), không vẽ lại lúc khoá.
  - 🔴 Vẽ ở MỌI host lúc ván ta mở, không đợi trang: `TaiXiuC5JackpotGuestFollower` (mỗi 0,5 s, đọc bàn host đã đọc, không I/O riêng) — host
    giữ lease có thể không có trang nào; trước đây kế hoạch chỉ vẽ khi trang hoặc chat hỏi và chỉ nhớ một ván ⇒ lần nổ không trả ai.
  - Ẩn bot tính theo LÚC VẼ (như 306): ván vẽ lúc ẩn không có khách tới hết ván, kể cả khi hiện lại giữa ván; trước đây trang ẩn/hiện khách
    ngay giữa ván. Chat dùng đúng danh sách khách kế hoạch được vẽ cùng (`GuestsOf`).

### 4.6 Bàn ảo (D4)

- Khách ảo (tên đám đông, công dụng `Guests` của 327) "đặt" phỉnh ảo theo nhịp ván Dealer; tiền cộng vào `tableBets`, số người vào
  `tableBetsPlayers`. Không cược, không dòng DB, không sổ cái.
- Kế hoạch thuần mỗi ván, gieo theo số ván Dealer (mọi host như nhau); phỉnh = chip của trang (10K…50M); ngưng trước giờ khoá của ta; số khách
  theo `BotAudience` (+1 dòng 327). Bot chat dùng đúng tên khách.
- Công tắc `TaiXiuC5Jackpot:Bots:Enabled` (+ `ChatEnabled`, `VirtualTopEnabled`); compose `Crowd__Uses__327__Guests__*`, `…__Racers__Size`.
- **Số khách (ghi chú 7 của chủ, 17/11):** 500 lúc đỉnh tối, mỗi khách ở lại 15 phút (như 305; trước là 60 / 6 phút của 323); 9/10 khách
  cược mỗi ván (`BetChance` 90 — đã đúng số chuẩn từ đầu). `CrowdComposeTests`: tổng phần tên mọi game vẫn ≤ 0,5 của kho 25.000.
- 🔴 Tên đám đông chia theo gid (nhỏ trước): 327 lớn hơn 305/306/323 ⇒ lúc deploy tên dời một lần — ghi khi bàn giao.

### 4.7 Xếp hạng thắng (D5)

`IC5VirtualRacers` (`TaiXiuC5JackpotVirtualTop`): 20 tên một ngày nghiệp vụ, khuôn 323. Trang gọi `GET_RANKING_DOMAIN_URL + "327"` (khoá
endpoints.json §7.3); lõi phục vụ ở game host, thân `{status:0, code:0, data}` ≤ 10 dòng — đúng thứ trang 327 xét (`code`, 10 ô).

## 5. Lệnh

| code | Xử | Trả |
|---|---|---|
| 200 | `bets` 1–4 dòng `{type ∈ 4 tên, amount nguyên 1..2^53−1}`; `gameId` có mà khác `sb_77782` ⇒ bỏ qua. Hợp lệ ⇒ `BetAsync(327, PlayerId, LoginId, dòng)` | bảng dưới |
| 201 | §4.4 | |
| 211 | `ReadPlayerRoundsAsync(327, người, 0, 30, inPlayToo: false)` (Q7) | 106 `{bets:[…]}` một phần tử mỗi (ván, cửa), mới nhất trước; `winAmount` = tiền về cửa đó (luật trên `ResultRaw`, Σ = `Returned`; ván hoàn = tiền cược, `roundResult` null) |
| 216 | §4.4 | 114 |
| 219 | `{page, pageSize}` (trang chặn 5) ⇒ lần nổ của lõi (G2c); trước đó rỗng | 117 (luôn có `history`, kể cả rỗng `{count:0, docs:[]}`) |
| 220 | `roundId` = `id` của 117 ⇒ lần nổ đó | 118 |
| khác | — | không gì (không ném: ném = đóng 1011) |

Trả lời 200 (HUONG-DAN §2.4), chỉ sau COMMIT:

| Kết cục | Khung |
|---|---|
| khung hỏng | 1 "Cược không hợp lệ" |
| `NoRound` · `Refused RoundClosed` | 1 "Đã hết thời gian cược" (trang đã tự chặn khi hết `betting`) |
| `Taken` / `AlreadyTaken` | 103 `{bets}` (tổng của người chơi mỗi cửa) |
| `Refused InsufficientFunds` | 406 (trang "Không đủ số dư", bật lại Đặt lại / X2) |
| `Refused` khác (`OverGateLimit`, `ExclusiveGate`, `SessionEnded`…) | 1 với lời (trang không đọc — HOP-DONG §3.5) |
| `Busy` | 417 |
| `MayBeTaken` | không gì; seat đọc lại vị thế ở lần kể sau, gửi 103 nếu khác điều đã kể |

## 6. Vào giữa ván, vào lại, ván hoàn

- Vào giữa ván / vào lại (mỗi lần hiện tab, mỗi lần nối lại là vé mới và trang mới): 100 mang `userBets` = vị thế trên R nếu R là ván đang kể và chưa
  hoàn, `history`, rồi 101 đúng pha và giây còn lại. Không gửi lại 104 của ván đã có kết quả trước khi socket mở.
- Ván ta bị hoàn (không kết quả trong 10 phút, kết quả ghi trước giờ khoá, không đọc được, `live-void`): trang không có khung cho việc này — D có
  kết quả thì vẫn `result` + 104 `win:{}`; số dư đúng qua refresh-money mỗi 3 s.

## 7. Nối client (vá **#45**, lead cấp 2026-11-16; nhánh `live-c5taixiu/client` từ `origin/main` repo client `1e2b2e25`, worktree `H:\client-live-c5taixiu`)

### 7.1 Vá

| # | Tệp (`assets/c5_taixiujackpot/_restored_scripts/`) | Thay đổi | Loại |
|---|---|---|---|
| K1 | `r003/C5TXJP_Initor.ts` `getLoginInfo` (:106-115) | không gọi HTTP: đọc `localStorage.user_token` / `refresh_token` của sảnh vào `GameBridge`, đặt `expireIn` = bây giờ + 12 h (≥ hạn vé tối đa của lõi; vé chết sớm hơn ⇒ khung 400 của lõi ⇒ xin vé lại), rồi `getAgentLoginAccessToken()` — khuôn #35 / Qilin, làn 320 làm cùng khuôn | kỹ thuật |
| K2 | `r003/C5TXJP_BaseHttpNetwork.ts` (:24, :57-61, :139-151) | `retryCount` về 0 khi làm mới thành công; hết lượt thì gọi callback lỗi; đọc lại token của sảnh trước khi làm mới — sửa cùng làn 320 | kỹ thuật (lỗi gốc) |
| K3 | `build-templates/web-mobile/endpoints.json` (chỉ khoá của bundle) | `CONFIG_URL` = `/gw/live/c5/config/c5_taixiujackpot`; `STREAM_TOKEN_DOMAIN_URL` = `/gw/live/c5/stream-token` (đúng `LiveEndpoints.StreamTokenPath`, `Platform.Api/Live/LiveEndpoints.cs:49` — cùng đường get-bid `c5_stream_token_api_url` đưa cho 323, `ClientConfigEndpoints.cs:259`; CONFIG của bundle không có khoá này); `GET_RANKING_DOMAIN_URL` = `/api100/gameapi/public/ranking?gameId=`. Socket, `api_domain`, `sport_domain`, refresh-money đi trong CONFIG (§7.2); `VIDEO_STREAM_URL` chỉ bản native | kỹ thuật |
| K4 | `r000/C5TXJP_ViewController.ts` `onEventGameFocusing` / `connectViewToGameServer`, `r000/C5TXJP_LiveStreamViewController.ts` | **chuyển tab kiểu #41 thu nhỏ** (khớp làn 320): ẩn ≤ 2 phút ⇒ hiện lại giữ iframe video, chỉ nối lại socket ngầm, không màn tải; ẩn lâu hơn ⇒ như gốc | **người chơi thấy — chủ duyệt (Q12)** |
| K5 | `r000/C5TXJP_ChatViewController.ts` `binding` | `BACK_ROOM_DATA` tới lại (socket chat mở lại): xoá các ô của bể 20 ô mà lịch sử không lấp — phòng dưới 20 dòng từng hiện mỗi dòng, mỗi tip hai lần | kỹ thuật (lỗi gốc, lead báo 2026-11-17; e2e đỏ trước vá) |

Không đổi tên thuộc tính prefab, hàm prefab gọi, uuid, sự kiện. Không chạm các hàm video của #38/#39 (HUONG-DAN §2.10). Build `tools/build-web.ps1`;
ghi `VA-CLIENT.md`; không phát hành.

### 7.2 CONFIG (`C5BundleCatalog` +1 dòng, khoá đúng như `parseConfig` đọc, INI:92-104)

`c5_taixiujackpot_ws_url` = `C5Urls.GameSocket` · `c5_taixiujackpot_chat_ws_url` = `ChatSocket` · `api_domain` = `ApiDomain` · `sport_domain` =
`SportDomain` · `refresh_money_api_url` = `RefreshMoney` · `chat_ws_room_name` = `"sicbo_77782"` · `table_id` = `"77782"`. Không khoá video
(`…_video_url_*`), không `stream_group_id` / `stream_name` (hằng của bundle trùng `C5GameOptions` của lõi).

### 7.3 Bẫy C5 đã gặp — soi cho 327

| Bẫy | 327 |
|---|---|
| (1) chat không vẽ khi lịch sử rỗng (#36/#37) | không dính (không cờ "đã nạp") — kiểm ở e2e với phòng rỗng |
| (2) hộp chat vẽ lặp dòng (#35) | lần vào đầu không dính (mỗi dòng một ô, `setSiblingIndex`); **sau nối lại dính** khi phòng dưới 20 dòng ⇒ K5 |
| (3) video kẹt ngoài màn hình (#40) | không dính (lộ theo `loaded` + lịch 0,1 s, LS:52-73) — kiểm ở e2e |
| (4) chuyển tab tải lại (#41) | dính một phần (xoá video + nối lại, không tải lại cả game) ⇒ K4 |
| (5) thêm: `expireIn` 0 ⇒ bỏ vé mỗi 2 s | K1 (khác 320) |
| (6) thêm: `retryCount` không về 0 ⇒ số dư đứng sau ~75 phút | K2 |

## 8. Kiểm

| Lớp | Loại | Nội dung |
|---|---|---|
| `Games.TaiXiu.Tests` · `C5Jackpot/TaiXiuC5JackpotRulesTests` | thuần | **216 bộ có thứ tự × 4 cửa** so lời giải độc lập (tổng, chẵn lẻ, 19 500 / 0); bộ ba trả theo tổng; dạng lạ ⇒ `null` (`"113"`, `"1,1"`, `"1,1,3,"`, `" 1,1,3"`, `"0,1,1"`, `"7,1,1"`, `"1;1;3"`, chữ số toàn chiều rộng, rỗng, dài); mọi cửa có giá trị; `Limits.AreSound`; không cửa loại trừ; chữ lịch sử |
| `…/TaiXiuC5JackpotSlotTests` | thuần | **36 slot × 216 bộ**: nổ đúng 2 trường hợp, đúng cửa; các ván của bản bắt (21 ván "slot đôi + bên thắng" không bộ ba ⇒ không nổ; 5 lần nổ thật ⇒ đúng cửa); slot lạ (`"6"`, `"6,6,6"`, `"6;6"`, `["6","6"]` chưa chuẩn hoá) ⇒ `null` |
| `Platform.GameHost.Tests` · `TaiXiuC5JackpotFramesTests` | thuần, vàng | bảng pha §4.1 (biên `t = 1 s`, `starting` chèn trước `betting`, ván cũ, kết quả); tên ô đúng từng ký tự 100/101/103/104/106/114/117/118/406/413/417; `win` gồm vốn và tự khẳng định Σ |
| `…/SocketGatewayTests.TaiXiuC5Jackpot.cs` | host thật + PG thật `C:\pg-test:55433` + `LiveFakeFeed`, **một host** | mở ⇒ 100 + 101 mỗi ≤ 1 s; 200 hai cửa ⇒ 103 tổng, số dư (`SELECT` sổ cái) đúng từng xu; thiếu tiền ⇒ 406, sổ không đổi; tới giờ khoá ⇒ `locked`; ván giả `"1,1,3"` ⇒ `result` ⇒ 104 `win` đúng (Xỉu + Lẻ 1,95×) ⇒ số dư = trước − cược + về; socket không cược ⇒ `win:{}`; vào lại giữa ván ⇒ 100 `userBets`; `live-void` ⇒ hoàn đủ; 201 ⇒ 108 + sổ cái AK 74; 211 ⇒ 106; 216 ⇒ 114; 219 ⇒ 117; chat hai trang; **tip ảo của khách: 0 dòng `live_chat`, 0 `live_tip`, 0 bút toán**; đối soát `Livestream*` sạch (`LedgerReconciler`) |
| `…/TaiXiuC5JackpotVirtualTests`, `…ChatTests`, `…VirtualTopTests` | thuần + đồng hồ giả | cùng ván ⇒ cùng kế hoạch; không phỉnh sau giờ khoá; tổng hiện = ta + ảo; câu đêm chỉ ban đêm; đọc cầu chỉ khi có cầu; không "dealer"; tràng tip cùng một quà; trần câu / tip |
| Api · `LiveEndpointContractTests` (+1 ca) | Api thật | CONFIG `c5_taixiujackpot` qua `atob`, đúng khoá, ASCII |

Client C5 chỉ JSON ⇒ không nhánh MessagePack. Chạy từng lớp, tuần tự, đòi `Total > 0`. **Đột biến (≤ 12):** trả 2,0 thay 1,95 · 10 là Tài ·
chẵn lẻ đảo · nhận `"113"` · bộ ba thua cả hai phía · `betting` không xét `t` · bỏ khung `starting` · 104 trước quyết toán · tên ô `Big` thay
`big` · khách ảo cược sau giờ khoá · tip ảo đi qua `SayAsync` (ghi DB) · bot nói chữ "dealer".

## 9. Plan (mỗi bước một commit, ghi `NHAT-KY.md`; dừng ở G0 tới khi chủ duyệt)

1. **G1 luật** → `TaiXiuC5JackpotRules`, `…Gate`, `…Slot`, dòng `LiveRulesCatalog` → verify: `TaiXiuC5JackpotRulesTests` + `SlotTests` xanh,
   `Total` ≥ 864 + 7 776 ca vét cạn; đột biến "2,0 thay 1,95", "10 là Tài", "nhận 113", "nổ không cần bộ ba" ĐỎ rồi khôi phục (sha256 khớp).
   `PoppedGates` chỉ có tác dụng khi lõi nhận 327 (L3); trước đó là luật thuần có bài.
   - **G1 xong (2026-11-17):** `TaiXiuC5JackpotRules : ILiveRules, ILiveJackpotRules`, `TaiXiuC5JackpotGate`, `TaiXiuC5JackpotSlot`, dòng
     `[327]` của `LiveRulesCatalog`. `Games.TaiXiu.Tests` namespace `C5Jackpot` **113/113** (216 bộ × 4 cửa; 216 × 36 slot; 24 ván "không nổ"
     + 5 lần nổ của bản bắt; dạng lạ; giới hạn; cho cược hai phía qua `LiveBetAdmission`; quyết toán qua `LiveSettlement`); `Platform.Architecture.Tests`
     75/75. Đột biến ĐỎ rồi khôi phục (sha256 `e214a5da…` / `faaed4cd…` khớp): M1 trả 2,0 ⇒ 3 đỏ · M2 tổng 10 là Tài ⇒ 1 đỏ · M3 nhận `"113"` ⇒ 3 đỏ ·
     M4 nổ không cần bộ ba ⇒ 26 đỏ. Đối soát hũ của lõi đã có 327 trong danh sách game có luật hũ nhưng chỉ chọn ván có `jackpot_amount` +
     `jackpot_raw` (`LedgerReconciler.LiveJackpot.cs:246-255`) — 327 chưa có ván nào như vậy tới L2.
2. **G2 giao thức + kể ván** → `Wire`, `Frames`, `Game`, `Seat`, `Hosting`, dòng `LiveGameCatalog`, dòng `C5BundleCatalog` → verify:
   `TaiXiuC5JackpotFramesTests` + `SocketGatewayTests.TaiXiuC5Jackpot` xanh trên PG thật; số dư so bằng `SELECT` sổ cái; đối soát 0 vi phạm;
   đột biến khung ĐỎ.
   - **G2a xong (2026-11-17):** `TaiXiuC5JackpotWire`, `…Frames` (thuần: `SceneOf`, `FramesOf`), `…Game`, `…Seat`, `…Hosting` (phòng chat
     `sicbo_77782`, 20 001 / 150), dòng `LiveGameCatalog`; CONFIG `TaiXiuC5JackpotConfig` (Infrastructure) + dòng `C5BundleCatalog`.
     `TaiXiuC5JackpotFramesTests` **16/16**; `SocketGatewayTests` ca 327 **1/1** (host thật + PG thật `C:\pg-test:55433` + `LiveFakeFeed`: 100/101,
     cược hai phía, 406, cửa của người khác, vào lại giữa ván, khoá, `starting` + kết quả, 104 trả 1,95 đúng từng xu, xếp hạng REST trên host, 106, chat +
     dài quá 150 bị từ chối, tip thật 108 + `DEALER_TIPS`, 413, 114, 117 rỗng, `starting` trước betting ván kế, ván hoàn, đối soát `Livestream*` sạch).
     Đột biến ĐỎ rồi khôi phục (sha256 khớp): M5 betting không xét 1 s ⇒ 1 đỏ · M6 bỏ `starting` chèn ⇒ 2 đỏ · M8 `Big` thay `big` ⇒ 7 đỏ · M7 104
     trước quyết toán ⇒ bài host đỏ (`win:{}`).
   - **G2b bàn ảo + chat + tip ảo + top ảo** (khuôn 323 vòng 4) → verify: bài thuần + ca của bài host (0 dòng / 0 bút toán cho tip ảo); compose
     (`CrowdComposeTests`, `BotAudienceTests`); đột biến "tip ảo ghi DB", "phỉnh sau giờ khoá", "chữ dealer" ĐỎ.
   - **G2b xong (2026-11-17):** `TaiXiuC5JackpotBots.cs` (công tắc, tên đám đông, roster, audience), `…VirtualTable.cs` (kế hoạch thuần: 90 %
     khách cược, một cửa mỗi cặp, chip của trang, xong trước 90 % thời gian cược; cộng tiền + số người mỗi cửa vào khung), `…VirtualTop.cs`, `…Chat.cs`
     (lời, cầu, nhịp, bot chat: khuôn 323 vòng 4 — không rep, không chữ "dealer", em/chị + tên, câu theo buổi, slang, tip ảo 12–18 s, 25 % tràng 2–8 lần
     cùng một quà nhỏ, trần riêng 24/phút); kho tên `Platform.Infrastructure/Games/TaiXiu/C5Jackpot/TaiXiuC5JackpotCrowdStore.cs`; `BotAudience` +1 dòng;
     compose: `TaiXiuC5Jackpot__Bots__*` + `Crowd__Uses__327__Guests` 60 / 6 phút + `Racers` 20. `TaiXiuC5JackpotBotsTests` **16/16**, `CrowdComposeTests`
     3/3 (thêm 327 vào danh sách top ảo và bộ lọc khoá), `BotAudienceTests` 6/6, ca host khách ảo **1/1** (PG thật: khách hiện trên bàn, tip ảo tới phòng
     dạng `DEALER_TIPS`, 0 dòng `live_chat` / `live_tip` / `live_bet` của khách, đúng 1 giao dịch tip của người thật, đối soát sạch); ca host chính chạy
     lại 1/1. Đột biến ĐỎ rồi khôi phục (sha256 khớp): M9 phỉnh sau giờ khoá ⇒ 2 đỏ · M10 lời có "dealer" ⇒ 2 đỏ · M11 câu đêm ban ngày ⇒ 1 đỏ · M12 tràng
     nhiều quà ⇒ 1 đỏ.
   - **G2c-hiển thị xong (2026-11-17, trên lõi bước A):** gộp `origin/main` `34795fb2`; luật bỏ khai báo `ILiveJackpotRules` (§4.5); 100 / 101
     mang `jackpotAmounts.jackpot`, slot hai chuỗi ngoài `betting`, 104 mang slot, `isJackpot` false. `TaiXiuC5JackpotFramesTests` **18/18**, luật
     113/113, host **2/2** (PG thật: số hũ ghi qua `LiveRoundStore.RecordJackpotAsync` như feed ⇒ khung `locked` có 5 tỷ; slot `"1,1"` ⇒ `starting`
     và cả hai 104 có `["1","1"]`). Đột biến M13 (slot trong `betting`) ⇒ 1 đỏ, khôi phục (sha256 khớp).
   - **G2c tiền nổ**, chỉ sau khi lõi có L3 (bước B, lead điều phối) → khai `ILiveJackpotRules`, `isJackpot`, `ILiveShownStakes` của bàn ảo, 117 / 118 → verify: ca nổ
     trong bài host bằng `LiveFakeFeed` (slot + kết quả + cờ nổ), 104 `isJackpot` + `win.jackpot`, 117 / 118; số dư người thật tăng đúng suất lõi
     ghi (`SELECT` sổ cái), đối soát hũ của lõi sạch; ván "slot đôi + bên thắng, không bộ ba" ⇒ không nổ, không tiền.
3. **G3 client** — K1–K3 (+ K4 nếu Q12 duyệt) trên nhánh client → build tái lập → verify: `git diff` repo client chỉ chạm các tệp §7.1; bản build
   có chuỗi của vá (grep bundle); trang 327 cục bộ tới 100 (CDP).
4. **G4 e2e client thật cục bộ** (`e2e/c5taixiujackpot-local.mjs` + `…-flow.mjs`, khuôn `baucualive-local.mjs`; ván giả `live-fake-round 327 --result
   1,1,3`) → sảnh → 100 → cược (chip, Đặt lại, X2) → "Ngưng cược" trước giờ khoá của ta → kết quả "+tiền" → 106 → tip 10K → 114 → chat (phòng rỗng +
   có dòng) → xếp hạng → vào lại giữa ván → ván hoàn (`live-void`) → (K4) ẩn / hiện tab giữ video; số dư khớp `SELECT` sổ cái từng bước; 0 lỗi trang;
   video: trang player giả + iframe có `allow` → viết `HUONG-DAN-THU-TAI-XIU-JACKPOT.md`.
   - **G3 + G4 xong (2026-11-17):** vá #45 nhánh client `live-c5taixiu/client` (`ceea94ff` + `d4bf01c5`, đã đẩy), build tái lập dirty=false; e2e
     **34/34**, bàn ảo bật **33/33** (chi tiết: `VA-CLIENT.md` #45, `HUONG-DAN-THU-TAI-XIU-JACKPOT.md` §3). Lệch plan: **Đặt lại / X2 không thử
     được bằng ván giả** — trang chỉ bật hai nút khi số phiên ván này = ván trước + 1 (`isHaveBetCC`, r000/C5TXJP_ViewController.ts:801) mà số phiên
     của `live-fake-round` không liền nhau; phía server chúng là lệnh 200 nhiều dòng như mọi lệnh cược (bài host gửi một lệnh hai cửa). Chủ thử
     trên prod (bước 8 của hướng dẫn). Chat "phòng rỗng": lượt không bàn ảo vào phòng trống, dòng đầu vẫn hiện (không dính lỗi #36/#37).
   - **K5 (2026-11-17, lead báo lỗi chat trùng dòng khi quay tab ở các trang C5):** 327 dính khi phòng dưới 20 dòng; chốt đỏ trên `d4bf01c5`,
     vá `d65dd1d2`, e2e **36/36**, bàn ảo **35/35** (`VA-CLIENT.md` #45 K5).
5. **G5 bàn giao** → gộp `origin/main`, build cả solution, chạy lại các lớp của làn, đẩy `origin game/live-c5taixiu`, nhắn "Prompt Game" (commit,
   test, đột biến, tệp dùng chung, nhánh client + commit, tên đám đông dời khi deploy). Không gộp main, không deploy, không mở công tắc.

## 10. Câu hỏi cho chủ dự án (đề xuất in đậm)

**Chủ dự án trả lời 2026-11-16:** Q1 = **(a) hũ thật như 305/306**; Q3 = **B cho phép cược hai phía**; Q11 = **bản mới trên main**; **mọi câu còn lại
theo đề xuất**, kể cả vá chuyển tab (Q12). Câu hỏi gốc giữ dưới để đối chiếu.

- **Q1 — Hũ.** Client hứa hũ thật (ảnh luật: công thức chia, cửa nổ). Lõi hôm nay: feed C5 không ghi slot / số hũ / cờ nổ; kho hũ chỉ nhận 305, 306
  (`LiveJackpotStore.Games`). Mọi phương án trừ vá client đều cần lõi ghi slot + số hũ (L2), vì slot của trang quay mãi nếu không bao giờ nhận `jackpot`.
  - **(a) Hũ thật như 305/306** (đề xuất, đổi Q11 của 12/11 cho đồng nhất với quyết định 13/11 của 305/306): nhà cái nạp đúng số cần, chia trọn hũ theo
    cược ở cửa nổ trên bàn ta, người thật qua sổ cái, khách ảo chỉ hiện. Cần lõi L2 + L3. Làn: luật nổ + khung + 117/118.
  - (b) Chỉ hiển thị (Q11 nguyên): số hũ và slot của Dealer; không ai được trả, không hoạt cảnh "nổ". Cần L2. Người chơi đọc luật thấy hứa trả mà không
    bao giờ được.
  - (c) Tắt: số hũ "-", cần L2 (để dừng slot) hoặc vá client giấu khung hũ (người chơi thấy).
- **Q2 — Mức cược:** **tối thiểu 10K, bội 10K, 500M một cửa, 2 tỷ một ván** (1 tỷ nếu Q3 = A). Phế 0.
- **Q3 — Cược cả hai phía một ván** (Tài + Xỉu, Chẵn + Lẻ): client không chặn, ảnh luật không nói. A: cấm như 305 — trang KHÔNG có lời cho lỗi này,
  bấm phía kia thì không có gì xảy ra. **B: cho phép** (đúng hành vi trang; mỗi cửa nhà cái lợi 2,5 %). Nếu Q1 = a, A đáng cân nhắc: cược cả hai phía
  bảo đảm có suất hũ mỗi lần nổ.
- **Q4 — Cân cửa:** **không** (như 305; client không có khung / chữ cho phần hoàn).
- **Q5 — Bàn ảo, số liệu:** khách `Crowd__Uses__327__Guests__Size` **60**, ở lại **6 phút**, đường cong `BotAudience` **100 %** (như 323) — chủ chỉnh.
  **17/11 chủ chỉnh (ghi chú 7, số Techplay cho mọi game C5): 500 khách, 15 phút** (§4.6).
- **Q6 — Top ảo:** **20 người đua**, dẫn đầu cuối ngày 200–800 triệu (như 323).
- **Q7 — Lịch sử cược (106):** **30 ván gần nhất, chỉ ván đã kết** (trang không có trạng thái "đang chơi": ván chưa kết hiện như thua cả tiền cược).
- **Q8 — Đếm ngược tới giờ khoá của ta** (sớm hơn Dealer 3 s): **có** (như 323 BL3).
- **Q9 — `win` của 104 gồm vốn** (thông báo "+19.500" cho 10K thắng): **gồm vốn** (ảnh luật "đã bao gồm tiền cược"; lịch sử cược tính theo nghĩa đó).
  Chưa có khung upstream có cược để đối chiếu.
- **Q10 — Lệnh bận (cược / tip): popup 417** "Máy chủ không ổn định vui lòng thử lại sau" (**đề xuất**) hay im lặng.
- **Q11 — Chuẩn chat:** prompt làn ghi "rep nhau 5–10 s" và "tip ảo mỗi 25–40 s"; chủ đã đổi 2026-11-16 sau khi thử prod 305/306/323: **không rep,
  không chữ "dealer", tip 12–18 s + tràng 2–8 lần, trần tip riêng** (đã trên main: `ChatPerMinute` 4, `TipEverySeconds` 12, `TipsPerMinute` 24 của 323).
  **Đề xuất theo bản mới nhất** với cùng số của 323. **17/11 (ghi chú 7): trần 20, nhịp dày như 305/306** (§4.3); tip giữ nguyên.
- **Q12 — Vá chuyển tab (K4):** ẩn ≤ 2 phút giữ video, nối socket ngầm; lâu hơn như gốc — **có**, cùng khuôn làn 320.

## 11. Cần ở lõi / lead (DỪNG ở đó, không tự thêm)

- **L1 — xong (lead, 2026-11-16):** 6 392 / 6 392 ván 327 trên prod khớp `^[1-6],[1-6],[1-6]$`; hũ: `is_jackpot` false, `jackpot_raw` NULL mọi dòng.
- **L2 — xong (lõi bước A, main `34795fb2`, 2026-11-17):** `C5JackpotShape("jackpot", null, HasSlot: true)` cho 327; feed ghi số hũ, slot, cờ nổ.
  Yêu cầu gốc: **feed C5 ghi hũ của 327** (lead điều phối làn Lõi Live, MỘT lần mở rộng dùng chung 327 + 329): từ khung upstream đã bắt (HOP-DONG §3.1, §3.4,
  §3.8) — slot `jackpot:["a","b"]` (101 từ `locked`, 104), số hũ `jackpotAmounts.jackpot` (mọi 101), cờ nổ `isJackpot` (104) vào `game.live_round`
  (`jackpot_raw` dạng `"a,b"` như 305, `is_jackpot`) + `LiveJackpotSighting`; `LiveDealerRound.JackpotAmount` cho bàn C5.
- **L3 — kho hũ của lõi nhận 327** (Q1 = a): `LiveJackpotStore.Games`, lời nổ C5 (`isJackpot` của 104) thay "lời Sunwin", lịch sử lần nổ cho 117/118,
  nhãn hũ sảnh. AK 75 / RK 34 của lõi đã có (live-core-4). Làn cắm `PoppedGates` (G1) + `ILiveShownStakes` + khung (G2c).
- **L4 — xong:** vá client **#45** cho K1–K5 (K5 thêm 2026-11-17); K1/K2/K4 cùng khuôn với làn 320 (vá #50 của Rồng Hổ Live).
- **L5 — xong:** `STREAM_TOKEN_DOMAIN_URL` = `LiveEndpoints.StreamTokenPath` (`/gw/live/c5/stream-token`, `LiveEndpoints.cs:49`), đọc từ nguồn lõi —
  cùng đường get-bid đưa cho 323.
- Migration V373–V375, dấu EF `20261113140000`: **không dùng** (bảng chung của lõi đủ).

## 12. Tệp dùng chung (chỉ THÊM)

`LiveRulesCatalog.cs`, `LiveGameCatalog.cs`, `C5BundleCatalog.cs` (mỗi tệp 1 dòng), `BotAudience.cs` (1 dòng 327), `deploy/compose.yml` (chỉ khoá
`TaiXiuC5Jackpot__Bots__*`, `Crowd__Uses__327__*`), `LiveEndpointContractTests` (1 ca CONFIG), `CLAUDE.md` (thuật ngữ), `docs/README.md`,
`docs/NHAT-KY.md`, `docs/VA-CLIENT.md`; repo client: endpoints.json (3 khoá của bundle), tệp của bundle §7.1. **Không** chạm: `Program.cs`,
Dockerfile / `Platform.slnx` (không dự án mới), migration, tệp lõi, bản 305 và các bản Tài Xỉu đang chạy.

## 13. Thuật ngữ mới (cho bảng cuối `CLAUDE.md`, thêm ở commit đầu dùng chúng)

| Tiếng Việt | Trong mã |
|---|---|
| Tài Xỉu Jackpot (gid 327, bàn C5 77782; bản `C5Jackpot` của họ Tài Xỉu) / luật / cửa Tài · Xỉu · Chẵn · Lẻ (`big` `small` `even` `odd`) | `TaiXiuC5JackpotRules` / `TaiXiuC5JackpotGate` (`Tai` · `Xiu` · `Even` · `Odd`) |
| slot hai viên của hũ (nổ 1-1 + 1-1-1 ⇒ Xỉu + Lẻ; 6-6 + 6-6-6 ⇒ Tài + Chẵn) | `TaiXiuC5JackpotSlot` |
| game trên socket C5 / phần một socket / khung / chữ trên dây / đăng ký | `TaiXiuC5JackpotGame` / `…Seat` / `…Frames` / `…Wire` / `…Hosting` |
| bàn ảo / tên đám đông / bot chat + tip ảo / top ảo / công tắc | `TaiXiuC5JackpotVirtualTable` / `…Crowd` / `…BotChatter` (`…ChatPace`, `…ChatComposer`) / `…VirtualTop` / `…BotOptions` (`TaiXiuC5Jackpot:Bots:*`) |
