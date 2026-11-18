# Thiết kế — XÓC ĐĨA C5: Xóc Đĩa Techplay (gid 321) và Xóc Đĩa Jackpot (gid 329) trên lõi Live

Ngày: 2026-11-16 · Trạng thái: 🟢 HIỆN HÀNH — thiết kế, plan và câu hỏi của làn `game/live-c5xocdia` (`H:\game-live-c5xocdia`, cắt từ
`origin/main` `8af75ae3`: lõi `live-core-1…9` + gói chat `live-shared-1` + vòng 3 chat của 305/306/323). **Chủ dự án duyệt G0 2026-11-17: XC1–XC9 theo đề xuất (§10).**
Hợp đồng dây: `HOP-DONG-XOC-DIA-C5.md`. Lõi: `THIET-KE-LIVE.md`, `HUONG-DAN-VIET-GAME-LIVE.md` (hướng dẫn thắng khi mâu thuẫn). Mẫu sát
nhất: Bầu Cua Live 323 (cùng họ client A) — `THIET-KE-BAU-CUA-LIVE.md`.

## Mục lục
0. Tóm tắt · 1. Phạm vi và điều đã chốt · 2. Kiến trúc và tệp · 3. Luật · 4. Kể ván · 5. Lệnh · 6. Bàn ảo, chat, tip, xếp hạng ·
7. Hũ của 329 · 8. Nối client (vá #43, #44) · 9. Kiểm · 10. Câu hỏi cho chủ dự án · 11. Plan · 12. Cần ở lõi / lead ·
13. Tệp dùng chung · 14. Thuật ngữ mới

## 0. Tóm tắt

- Làn **không viết đường tiền**: cược qua `ILiveBetDesk`, mở / khoá / quyết toán / hoàn là người lái của lõi, tiền ở AK 73 / RK 32, tip thật
  AK 74 / RK 33. Không migration, không công tắc mới, không sửa `Program.cs`.
- Làn viết (mỗi bản một dòng ở ba sổ `LiveRulesCatalog`, `LiveGameCatalog`, `C5BundleCatalog`):
  1. luật `ILiveRules` của từng bản: đọc `result_raw` `"0"`…`"4"` (số mặt đỏ, đã đo prod), 7 cửa, tỷ lệ **của bản** như bàn cược hiện;
     ai thắng = luật họ `Games.XocDia.Gates.Wins` (số trắng = 4 − số đỏ);
  2. game `IC5LiveGame` trên `/ws/c5-live` (`xd_77786`, `xd_77785`): khung 100/101/102/103/104/106/114 (329 thêm 117/118), dựng thuần từ
     `LiveTableView`;
  3. bàn ảo + bot chat giống người + tip ảo + top ảo theo chuẩn 305/306/323 (vòng 3);
  4. CONFIG của hai bundle + vá client #43 (321), #44 (329): đăng nhập bằng phiên sảnh, chép #35 hộp chat, bê #41 chuyển tab có đường hồi;
  5. bài kiểm, e2e client thật với ván giả, hướng dẫn thử.
- **Hũ 329** không có trong gương ván (feed C5 không lưu) ⇒ mọi phương án trừ "tắt" cần **lõi mở rộng feed C5** (chung với 327) — câu XC5.
- Thứ tự: **321 trước** (không hũ), bàn giao riêng; rồi 329.

## 1. Phạm vi và điều đã chốt

| # | Đã chốt | Nguồn |
|---|---|---|
| D1 | Lớp tiền Live chung; kết quả Dealer; không RNG, không cần gạt kết quả; phế 0 | THIET-KE-LIVE §1, §9 |
| D2 | Tip là tiền thật về nhà cái, qua `TipAsync` của lõi | chủ 2026-11-13 (305/306/323) |
| D3 | Chat của ta (phòng của lõi) + bot chat giống người; không chép chat upstream | chủ 2026-11-13, 2026-11-16 |
| D4 | Người / số người / tổng cược trên bàn = người của ta + khách bàn ảo (chỉ hiển thị); không số upstream | chủ 2026-11-13 (D9 của 323) |
| D5 | Tip ẢO của bot: chỉ trên chat (`TellTip`), 0 dòng `game.live_chat`, 0 `game.live_tip`, 0 bút toán | chủ 2026-11-16 |
| D6 | Bot chat vòng 3: **không rep nhau**, câu với dealer chỉ xưng "em"/"chị", không bao giờ chữ "dealer", tên riêng khi tên bàn là tên người; tip dày + tràng | chủ 2026-11-16 (vòng 3, main `8af75ae3`) |
| D7 | Vé agent không bao giờ vào log; video là của lõi (vé, trang player); làn không chế vé, không điền khoá video | HUONG-DAN §2.10, §5 |
| D8 | Bảng xếp hạng thắng C5: người thật + người đua ảo của làn (`IC5VirtualRacers`, `live-core-7`) | chủ 2026-11-13 ("giống 305/306") |

Ghi chú lệch prompt: prompt nêu "rep nhau sau 5–10 s" và "tip mỗi 25–40 s"; chuẩn đã lên prod sau đó (vòng 3) bỏ rep và nâng tip lên 12–18 s —
làn theo **vòng 3** (D6). Ngoài phạm vi: trang admin (không cần gạt kết quả), "Siêu thắng lớn" (XC2), avatar (bundle C5 không có ô avatar).

## 2. Kiến trúc và tệp

Hai bản chia gần hết mã (cùng bundle họ A, cùng cửa, cùng khung; khác tỷ lệ, hũ, hai lệnh, vài con số). CLAUDE.md §2 cho tầng **họ** (mọi bản)
và tầng **bản**; phần "trang C5 của Xóc Đĩa" chung cho hai bản C5 nhưng không chung với TuLinh / Classic / Live 306 ⇒ câu **XC7**. Đề xuất
**A**: một thư mục con `C5` dưới họ cho phần chung hai bản C5, thư mục bản chỉ giữ cái riêng.

| Tầng | Tệp (mới) | Nội dung |
|---|---|---|
| Luật thuần, chung C5 | `backend/src/Games.XocDia/C5/XocDiaC5Gates.cs` | tên trên dây `even…4_red` ↔ `Gate` của họ ↔ cửa lưu 1..7; `TryReadReds` (đúng một ký tự `0`–`4`) |
| Luật bản | `Games.XocDia/C5Live/XocDiaC5LiveRules.cs` | `ILiveRules` 321 (tỷ lệ 321) |
| | `Games.XocDia/C5Jackpot/XocDiaC5JackpotRules.cs` | `ILiveRules` 329 (tỷ lệ 329) + `ILiveJackpotRules` nếu XC5 = (a) |
| Host, chung C5 | `backend/src/Platform.GameHost/Games/XocDia/C5/XocDiaC5Table.cs` | mô tả một bản: gid, `gameId` dây, `tableId`, phòng chat, luật chat, tỷ lệ, có hũ không |
| | `…/XocDia/C5/XocDiaC5Frames.cs` | dựng mọi khung (thuần) — §4 |
| | `…/XocDia/C5/XocDiaC5Game.cs` · `XocDiaC5Seat.cs` | `IC5LiveGame` / `IC5LiveSeat` theo mô tả bản; lệnh 200/201/211/216 |
| | `…/XocDia/C5/XocDiaC5VirtualTable.cs` · `XocDiaC5Crowd.cs` · `XocDiaC5VirtualTop.cs` | bàn ảo, tên đám đông, người đua — §6 |
| | `…/XocDia/C5/XocDiaC5Chat.cs` (chatter + pace + composer) | bot chat giống người, tip ảo — §6 |
| Host bản | `…/XocDia/C5Live/XocDiaC5LiveHosting.cs` | mô tả 321 + đăng ký (một dòng `LiveGameCatalog` gọi nó) |
| | `…/XocDia/C5Jackpot/XocDiaC5JackpotHosting.cs` (+ khung hũ, lệnh 219/220) | mô tả 329 + phần hũ |
| Đăng ký | `LiveRulesCatalog.cs` +2 dòng `[321] = new global::Games.XocDia.C5Live.XocDiaC5LiveRules(),` …; `LiveGameCatalog.cs` +2 dòng; `C5BundleCatalog.cs` +2 dòng (§8) | |

Hướng phụ thuộc: `Games.XocDia` → `Platform.Core` (có sẵn); GameHost → `Platform.Core.Live` + `Games.XocDia.C5*`. Tầng họ (`Games.XocDia/*.cs`,
host `XocDia/*.cs`, `TuLinh`, `Classic`, `Live` của làn 306) **không sửa**, chỉ đọc. Phương án B (không thư mục `C5`; 321 ở `C5Live`, 329 dùng lại
lớp của `C5Live`) để một bản phụ thuộc mã của bản khác — không đề xuất.

## 3. Luật

- Cửa lưu 1..7 = `(int)Gate + 1` của họ (FourRed 1, ThreeRed 2, Even 3, ThreeWhite 4, FourWhite 5, Odd 6, DoublePair 7). Không
  `ExclusiveGates` (XC3). `RakeBp` 0.
- `Returns(raw)`: đúng **một ký tự** `0`–`4` (không khoảng trắng, không dấu, không `"02"`) ⇒ R đỏ, số trắng 4 − R ⇒ mỗi cửa
  `Gates.Wins(gate, 4 − R) ? tỷ lệ của bản : 0`. Mọi dạng khác ⇒ `null` (lõi hoàn ván, không trả theo đoán). Mọi cửa có giá trị.
- **Tỷ lệ gồm vốn, phần vạn** (đề xuất XC1, đọc từ bàn cược — HOP-DONG §5):

  | Cửa | 321 | 329 | (306 để so) | (họ, TuLinh/Classic) |
  |---|---|---|---|---|
  | Chẵn · Lẻ | 19 600 | 19 500 | 19 800 | 19 800 |
  | Sấp Đôi | 25 500 | 26 000 | — | 26 400 |
  | 3 Đỏ · 3 Trắng | 37 000 | 39 000 | 39 100 | 39 600 |
  | 4 Đỏ · 4 Trắng | 145 000 | 155 000 | 154 000 | 158 400 |

  Không dùng `Paytable` của họ (bảng 1 % lợi thế cho game RNG); mỗi bản giữ bảng như client của nó hiện (cùng cách 306 làm).
- `Limits` (XC3): `LeastBet` 10 000, `StakeUnit` 10 000, `MostPerGate` 500 000 000, `MostPerRound` 3 500 000 000 (7 × 500 tr); `AreSound` kiểm
  bằng bài thuần.
- `GateWords`: Chẵn · Lẻ · 4 Trắng · 3 Trắng · Sấp Đôi · 3 Đỏ · 4 Đỏ (HLP:27-44). `ResultWords`: như 306 (số đỏ + Chẵn/Lẻ); chuỗi lạ ⇒ nguyên văn.
- Mã lịch sử hồ sơ: `LD` (321), `LJ` (329) — đã giữ cho đợt Live; lõi đặt ở `HistoryWords.LiveCodeOf` (grep lại lúc làm).

## 4. Kể ván (`XocDiaC5Frames`, thuần, `TimeProvider` của host)

### 4.1 Pha client từ bàn host đọc (khuôn 323 §4.1, đổi tên trạng thái)

D = ván Dealer mới nhất, R = ván ta mới nhất, `t = R.ClosesAt − now`.

| Bàn | Kể | `state` | `timer` | khác |
|---|---|---|---|---|
| R là ván của D, `R.Status = Open`, `t ≥ 1 s` | D | `betting` | `⌊t⌋` | — |
| R của D, còn lại (khoá, chờ kết quả, đóng băng, hoàn, `t < 1 s`) — D chưa có kết quả | D | `locked` | 0 | — |
| D có kết quả đọc được | D | **`result`** + `result: "N"` | 0 | 104 sau khi ván ta kết (§4.2) |
| D mới, chưa có ván ta, còn mở được (`now < D.ClosesAt − CloseMargin − LeastWindow`) | ván trước | như cũ (`betting` ⇒ `locked`) | 0 | không chớp "Ngưng cược" đầu ván |
| D mới, không mở được nữa (vào muộn, công tắc đóng) | D | `locked` | 0 | — |

- **Khoá không bao giờ muộn hơn lõi:** `betting` chỉ khi còn ≥ 1 s, và 101 tới ít nhất mỗi giây (nhịp tim) ⇒ khung `betting` cuối bị thay trước
  `R.ClosesAt`. Đếm ngược tới **giờ khoá của ta** (Dealer − 3 s, XC4) ⇒ "Ngưng cược" hiện đúng lúc lõi khoá.
- Upstream đi `betting → locked → waiting → result → starting` (HOP-DONG §3.2). Ta không gửi `waiting`, `starting`, `hold` (321: `waiting` chỉ có ý
  nghĩa khi có `multipliers`; 329: `waiting` dừng máy slot — bẫy §7; `starting` chỉ lặp `result` rồi xoá bàn, việc mà `betting` của ván mới cũng
  làm, TM:111). Từ giờ khoá tới khi Dealer mở đĩa (~10–20 s) bàn ở `locked`; nếu XC5 có hũ, 329 gửi thêm `waiting` kèm `jackpot` như upstream. Bàn 321 nghỉ ở nguồn ~3 phút (đổi dealer, NHAT-KY 12/11) ⇒ `locked` của ván cuối; nhịp tim
  vẫn chạy nên client không nối lại.
- Không bao giờ gửi `multipliers` (XC2 = A); không bao giờ gửi mảng rỗng (`[]` làm client bỏ cả khung — HOP-DONG §3.2).

### 4.2 Khung

| Khi | Khung |
|---|---|
| Lần kể đầu | 100 `{code, user: DisplayName, balance, roundNumber, tableId, chatRoomId, history, players, userBets}` rồi 101 |
| Mỗi thay đổi và mỗi nhịp tim | 101 `{code, roundNumber, state, timer, dealerName, players, tableBets, result?}` (+ ô hũ của 329, §7) |
| Ván Dealer đang kể có kết quả và ván ta của nó đã kết (hay không có ván ta) | 104 `{code, result:"N", win:{…}}` cho **mọi** socket ở bàn, một lần mỗi (socket, ván Dealer); người có cược: `win` = tiền về gồm vốn từng cửa thắng (tính bằng luật trên `Stakes`, tự khẳng định Σ = `Returned` của vị thế, lệch ⇒ `win:{}` + log), rồi 102 `{code, balance}`; không cược / ván hoàn ⇒ `win:{}` |

- `history`: `view.Results` mới nhất trước, chỉ chuỗi luật đọc được, tối đa 100 (client cắt 60 / 40). Bảng trống ⇒ `[]` (client chịu được, HOP-DONG §3.1).
- `tableBets`: chỉ cửa có cược (ta + khách ảo). `players`: `view.Table.Players` + số khách ảo (D4). `dealerName`: `D.DealerName ?? ""`.
  `roundNumber`: `D.SessionId` (ván giả ≥ 9·10¹⁵, < 2^53).
- `balance` của 100, 102: đọc ví chính (chỉ đọc); đọc hỏng ⇒ không gửi 100 lần này, lần kể sau thử lại (không bao giờ gửi 0 — quy tắc 20).
- Trí nhớ seat (như 323): đã mở chưa; tổng đã kể (103) theo ván; ván đã kể 104; cờ "đọc lại vị thế".

## 5. Lệnh

| code | Xử | Trả |
|---|---|---|
| 200 | `bets` mảng ≥ 1 dòng `{type ∈ 7 cửa, amount nguyên 1..2^53−1}`; `gameId` có mà khác `xd_77786`/`xd_77785` ⇒ bỏ qua ⇒ `BetAsync(gid, …)` | 103 `{bets: Stakes}` + 102 nếu có `Balance`; `NoRound` / `Refused` / `Busy` ⇒ khung 1 (client bỏ qua — đúng gốc); `MayBeTaken` ⇒ không gì + đọc lại vị thế lần kể sau |
| 201 | `amount` phải là một trong 12 quà của trang (1K…20M, cảnh) ⇒ `TipAsync(gid, phiên, amount)` | `Taken` ⇒ 102; lõi kể `DEALER_TIPS` cho cả phòng; từ chối / bận ⇒ 1; `Unknown` ⇒ không gì |
| 211 | `ReadPlayerRoundsAsync(gid, người, 0, 30, inPlayToo: true)` | 106 (ván đang chơi `status` khác WIN/LOSE ⇒ "Chờ Kết Quả", `roundResult ""`) |
| 216 | `ReadTopTippersAsync(gid, 10)` | 114; đọc lỗi ⇒ không gì |
| 219, 220 (329) | §7 | 117, 118 |
| khác | — | không gì (không ném: ném = đóng 1011) |

Vào giữa ván / vào lại (client nối lại sau 10 s / 5 s im lặng hoặc khi hiện tab, mỗi lần vé mới): 100 mang `userBets` của R nếu R là ván đang kể
và chưa hoàn, rồi 101 đúng pha. Ván hoàn (không kết quả 10 phút, kết quả trước giờ khoá, kết quả không đọc được, `live-void`): không 104; ô cược
xoá khi ván kế mở; số dư hiện qua refresh-money / khung 310 sảnh.

## 6. Bàn ảo, chat, tip, xếp hạng (chuẩn 305/306/323 vòng 3)

- **Bàn ảo** (D4, chỉ hiển thị): khách = tên đám đông công dụng `Guests` của 321 / 329 (`Crowd__Uses__321__Guests__*`, `…329…`), số theo độ đầy
  giờ (`BotAudience`, một dòng mỗi gid), phỉnh = chip của trang (10K…50M), rải trong thời gian cược, ngưng trước giờ khoá của ta, tất định
  theo số ván Dealer (mọi host thấy như nhau). Cộng vào `tableBets`, `players`. Không cược, không dòng DB, không sổ cái. Mỗi khách đặt phỉnh
  9/10 số ván (`BetChance` 0,9 như 306/322; ban đầu 0,6 — phản hồi #7 của chủ 2026-11-17: ô `players` chỉ đếm người đã đặt phỉnh).
  Số như XC6: 60 khách lúc đông nhất, **6 phút** mỗi lượt ở lại — **nay 500 khách, 15 phút** (phản hồi #7 của chủ 2026-11-17 "khá ít bot ảo",
  mọi game C5 cùng lên 500; Lõi Live tính tổng phần tên của cả đợt 0,471 < 0,5 trên kho 25.000). (J2 từng kéo lên 15 phút vì kho 15.000 tên chật — tổng phần tên vượt 0,5;
  main nâng kho lên 25.000 ngày 2026-11-17 cho chính các game C5 nên đã trả về 6 phút, `CrowdComposeTests` xanh.)
- **Bot chat** (`XocDiaC5Chat`, mỗi host; `ILivestreamChat.Tell`, bộ nhớ host):
  - người nói = khách bàn ảo; công tắc `XocDia:C5Live:Bots:Enabled` + `ChatEnabled` (321; 329 sẽ là `XocDia:C5Jackpot:Bots:*` — mỗi bản một mục, `XocDiaC5Table.BotsSection`);
  - **biết giờ** (`ILiveChatClock.NowPart()`): câu đêm ("ai còn thức") chỉ Tối/Khuya;
  - **đọc cầu thật** từ `history` trang đang hiện: bệt Chẵn/Lẻ ≥ 4, vừa gãy, 1-1, cửa 4 mặt vừa ra — chỉ nói khi cầu thật có;
  - **gọi cửa** vừa "cược", **phản ứng** khi Dealer mở đĩa (thắng/thua theo luật trả), **câu với dealer** xưng em/chị, tên riêng khi bàn có tên
    người (321 hiện "Cheez"), không chữ "dealer"; **slang** chủ duyệt qua `BotPersonas.SlangChance`; **không rep nhau**;
  - nhịp dồn quanh kết quả, thưa giữa ván, trần `ChatPerMinute` **20** như 305/306; chỉ nói khi host có trang mở. **Phản hồi #7 của chủ
    (2026-11-17, "chat ảo RẤT ít"):** nhịp đầu chép của 323 (câu vu vơ 2–4 phút, gọi cửa / phản ứng 12‰, đọc cầu 25 %, trần 4) chỉ ra
    ~1–2 dòng/phút và không bao giờ chạm trần. Nay: câu vu vơ mỗi 10–20 s, gọi cửa 40‰ mỗi người cược, phản ứng 40‰, đọc cầu 55 % số ván có
    cầu, dồn tối đa 5 dòng ⇒ đồng hồ giả, ván 60 s: ~5,8 dòng/phút với 17 khách (rạng sáng), ~8,6 với 60, ~17,8 với 500 (chạm trần 20)
    (`XocDiaC5BotsTests.The_room_talks_at_the_live_pages_density…`). Tip giữ nguyên (chờ thiết kế chat chung của Lõi Live);
  - họ A bỏ dòng có từ > 8 ký tự (kể cả dòng bot) ⇒ mọi câu rút tới khi mọi từ ≤ 8 ký tự và ≤ 60 ký tự (321; ô nhập 60) / ≤ 100 (329);
  - kho câu: **riêng của trang C5 Xóc Đĩa** (đề xuất A ở XC7): kho của 306 nằm trong bản `Live` của làn 306 (không phải tầng họ) và không giữ luật
    từ ≤ 8 ký tự; kho của 323 là Bầu Cua. Có thể đưa phần chung (pace, tip burst) lên lõi sau — việc của lead (L4).
- **Tip ảo** (D5): mỗi lượt cách `TipEverySeconds` tới gấp rưỡi (đề xuất 12 ⇒ 12–18 s), mệnh giá 1K 60 % · 5K 28 % · 10K 10 % · trên 10K hiếm;
  **tràng** 25 % số lượt: cùng một quà nhỏ (1K 80 %) 2–8 lần cách 0,5–2 s; trần riêng `TipsPerMinute` 24. `TellTip(gid, tên, tiền)` ⇒
  `BACK_USER_EVENT DEALER_TIPS`; đối soát / bài host đếm 0 dòng `game.live_chat`, 0 `game.live_tip`, 0 bút toán (ĐỘT BIẾN THỬ).
- **Tip thật** (D2): §5 lệnh 201. **114**: top tip ngày.
- **Xếp hạng thắng** (D8): `IC5VirtualRacers` của từng bản (20 tên `Racers`/ngày, người dẫn đầu cuối ngày 200–800 tr, tăng theo phần ngày có trọng số
  khán giả), lõi trộn với người thắng thật; endpoints.json `RANKING_URL` trỏ về ta (§8).
- Chat thật của người chơi: phòng của lõi `LivestreamChatRoom(321, "xocdia_77786", luật(20 000, 60, 8))`, `(329, "xocdia_77785", luật(20 000, 128, 8))`
  (số dư tối thiểu `C5XDLChatController.ts:230`, ô nhập SCN, từ ≤ 8 `:233`).

## 7. Hũ của 329

**Upstream** (HOP-DONG §6, khung thật 2026-11-16): hai hũ GRAND / MINOR, máy slot ba cuộn + cuộn "cửa thưởng" (`jackpot`, lộ từ `locked`);
nổ khi ba cuộn cùng `grandJP` (hoặc cùng `minorJP`) VÀ kết quả đĩa ăn cửa thưởng; người cược cửa thưởng chia trọn hũ tầng đó theo tỷ lệ cược.
Năm lần nổ gần nhất: GRAND 357–625 tr, MINOR 54–130 tr, khoảng một lần mỗi 300 ván (vài giờ). **Gương ván không có ô nào của hũ** (lead đo prod:
`is_jackpot` false, `jackpot_raw` NULL mọi dòng).

Phương án (XC5, chủ chọn):
- **(a) Hũ thật của ta qua lõi — như 305/306 (`live-core-4`, đề xuất để đồng nhất):** lõi mở rộng feed C5 ghi `isJackpot`, `jackpot`
  (4 ô), `jackpotAmounts` của 101 lúc mở / kết quả; khi chính upstream nói nổ (`isJackpot`, nguyên tắc `live-core-8`), lõi chia **trọn** số hũ của
  tầng đó (GRAND hoặc MINOR, số upstream lúc mở đĩa) cho người cược **cửa thưởng** ở bàn ta: người thật bằng xu (nhà cái nạp đúng số cần), khách
  ảo chỉ hiện (`ILiveShownStakes`). Làn viết `ILiveJackpotRules.PoppedGates` (cửa thưởng nếu nó ăn kết quả, rỗng nếu không), khung hũ ở 101/104,
  117/118 từ lần nổ của lõi. Cần lõi: feed C5 + hai tầng hũ + đọc lần nổ (L1).
- **(b) Chỉ hiện số + slot upstream, không trả:** cũng cần feed C5 ghi các ô đó (L1 phần đọc); khi upstream nổ, trang ta chạy hoạt cảnh GRAND/MINOR
  mà không ai nhận gì — dễ hiểu nhầm.
- **(c) Tắt:** không cần lõi; nhưng trang luôn vẽ máy slot và đòi `jackpot` ở `result` (bẫy TypeError) ⇒ hoặc server dựng một slot "không khớp"
  tất định (số liệu bịa trên giao diện), hoặc vá client ẩn khung hũ (người chơi thấy khác). Đề xuất (c2) vá ẩn nếu chủ chọn tắt.

Dù chọn gì: không gửi `jackpot` ở `betting` (cuộn mới quay), luôn có `jackpot` ở `result`. 327 (Tài Xỉu JP C5) cùng loại câu hỏi ⇒ L1 nên làm
một lần cho cả hai.

**Chủ chốt 2026-11-18: (a), chia như 305/306.** Lõi Live làm B2 (hai tầng, `PoolSource => ResultAmount`: cả hũ = ô số `jackpotAmount` của 104,
nổ sống 18/11 45.473.620). Lõi chia theo cược cho người thật + khách ảo đang hiện ở cửa nổ; nhà cái chỉ trả phần người thật. Phần của làn:
- **`PoppedGates`** giữ nguyên (lõi B2 hiểu giống làn): ba cuộn cùng một khoá tầng VÀ đĩa ăn cửa thưởng. Ba cuộn cùng một **số** (`5,5,5,1_red`)
  ⇒ `Tier` null ⇒ không nổ hũ; lõi thêm `FlagIsNotAPop` để đối soát không báo những ván upstream đặt `is_jackpot` như vậy. Số trên cuộn là ảnh
  hệ số `X2…X9` (`sprites2/Main UI/Jackpot/symbols/X*.png`, thứ tự `normalSymbols` của `C5XDLJPScene.scene`; `C5XDLJPHelper.ts:168`); trang chỉ
  chạy hoạt cảnh `vfx_matching` + tiếng JACKPOT, hoạt cảnh hũ chỉ cho `grandJP`/`minorJP` (`C5XDLJP_JackpotViewController.ts:85`); hướng dẫn
  trang không nói ba ô X trả gì.
- 🔴 **Nhưng upstream TRẢ hệ số X** (đo 2026-11-18, chi tiết 118 đủ người của 3 ván, `H:\game-live\capture\c5-329-TRIPLE-*.json`): 118 có
  `jackpot.multiplier` (5, 3, 2); MỌI người thắng cửa thưởng nhận `cược × (1 + (tỷ lệ − 1) × X)` — X5 trên 1 Đỏ (3,9) ⇒ 15,5 lần (13/13 người),
  X3 ⇒ 9,7 (4/4), X2 trên 2 Đỏ (2,6) ⇒ 4,2 (27/27); không ai nhận giá gốc. Gương ván prod: cờ `is_jackpot` lật ĐÚNG khi ba ô trùng VÀ đĩa ăn cửa
  thưởng (ba số trùng: 7/7 có cờ đều ăn, 8/8 không cờ đều trượt; ~1 ván / 290).
- **Chủ chốt (A) 2026-11-18: 329 trả hệ số X như upstream**, khoản thêm do nhà cái trả (lead kiểm prod: 0 ván 329 có cược người thật trước đó
  ⇒ không trả bù). Cách làm (live-core-15, Lõi Live + làn chốt cùng ngày):
  - **Dạng:** X nằm trong `result_raw` theo dạng một của `LiveLightning` (V451, như 435), để quyết toán và đối soát đọc cùng một chuỗi:
    `"<số đỏ>|<lightning>"`. Lightning = `"<cửa thưởng>=<X>"` khi ba cuộn cùng một số X (`"3,3,3,1_red"` ⇒ `"1|1_red=3"`), `""` khi không
    (`"4|"`). Hàm thuần của làn: `XocDiaC5JackpotSlot.LightningOf(jackpotRaw)`.
  - **X chỉ 2–9** (`LeastMultiplier`/`MostMultiplier`, `XocDiaC5JackpotSlot.Multiplier`): trang chỉ có ảnh X2…X9. Ba cuộn cùng số ngoài
    khoảng đó (`1`, `10`, `02`) hoặc slot không đọc được ⇒ `LightningOf` null ⇒ lõi không ghi kết quả ⇒ ván huỷ-hoàn khi quá hạn.
  - **Lõi:** khung 101 `locked` đầu tiên mang slot ⇒ lõi ghi lightning; kết quả 104 được ghép với lightning đó; lịch sử 100 ghép từ `minislot`.
    Tầng lưu ván của lõi từ chối dạng trơn cho game có `C5GameOptions.CarriesLightning`, nên ván 329 mới không bao giờ lưu dạng trơn
    (chỗ một hệ số có thể bị giấu).
  - **Luật** (`XocDiaC5JackpotRules.Returns`, `TryReadResult`): đọc CẢ HAI dạng. Dạng trơn `"4"` là ván cũ, giá gốc, không X: chúng còn
    trong cửa sổ đối soát lại 2 ngày. Dạng lightning: rỗng ⇒ giá gốc; đúng một mục, khoá là tên cửa, giá trị 2–9 ⇒ cửa đó, NẾU đĩa ăn, trả
    `MultipliedReturnBp` = `10 000 + (tỷ lệ − 10 000) × X` phần vạn (1_red X3 = 97 000; lớn nhất 4 Đỏ X9 = 1 315 000 < `MostReturnBp`;
    500 tr × 131,5 trong khoảng an toàn JS). Cửa có X mà đĩa trượt ⇒ 0; cửa thắng còn lại giá gốc. Mọi dạng khác ⇒ null (huỷ-hoàn). 321
    không đổi: chỉ dạng trơn.
  - **Hiển thị** (`XocDiaC5Gates.TryReadRedsInEitherForm`, `ShownResult`): khung 101/104, lịch sử 100, cầu chat, lịch sử cược 106, lịch sử hũ
    117, `ResultWords`, `PoppedGates`, `FlagIsNotAPop` đọc số đỏ của cả hai dạng; trang chỉ nhận số đỏ trong `result`. Cảnh (`XocDiaC5Scene.ResultRaw`)
    giữ chuỗi đầy đủ ⇒ `win` của 104 và `winAmount` của 106 lấy từ `Returns`, tự có X. Không gửi `multipliers` (upstream không gửi cho 329; trang
    hiện X bằng ba ảnh X trên máy slot).
  - Kiểm: bài thuần (lưới 5 kết quả × 7 cửa thưởng × X2…X9; ba ván bắt được trả đúng từng xu; 18 chuỗi lỗi không bao giờ trả), đột biến
    "bỏ X" · "X áp khi đĩa trượt cửa thưởng" · "từ chối dạng trơn" · "104 gửi chuỗi nguyên" đều đỏ; bài host thật trên PG
    (`SocketGatewayTests.A_xoc_dia_jackpot_round_whose_slot_names_a_multiplier_pays_its_bonus_gate_x_times_its_profit`): 104 `1_red` 194 000,
    `result_raw` `1|1_red=3`, đối soát sạch; đột biến bỏ X ⇒ đỏ.
  - Bật: `SlotLightning: XocDiaC5JackpotSlot.LightningOf` trên dòng 329 của `C5GameOptions.All`. Từ đó mọi kết quả 329 dạng trơn (feed,
    `LiveFakeFeed.RevealAsync`/`PlayAsync`, `live-fake-round` không `--lightning`) đều bị tầng lưu ván ném; bài và e2e dùng dạng lightning.
- **Cược khách lúc khoá** (`ILiveShownStakes`, chỉ đăng ký cho 329): `XocDiaC5VirtualTable<T>.AtClose(sessionId)` — một dòng mỗi (khách, cửa
  lưu), tổng mọi phỉnh của kế hoạch (đúng thứ trang hiện lúc khoá: mọi phỉnh xuống trước 90 % thời gian cược); `[]` khi bàn ảo tắt hoặc cài đặt bot
  ẩn khách lúc khoá; `null` khi host chưa vẽ ván đó (khởi động lại, chưa đọc được tên đám đông hoặc cài đặt bot) ⇒ lần nổ không trả ai (Q-J6).
  Bàn nhớ 4 ván (`PlansKept`, như 306), mỗi ván vẽ một lần; ván chưa đọc được tên thì KHÔNG vẽ (không bao giờ nhớ một ván thiếu khách mà host
  khác hiện).
- **Vẽ ở mọi host** (`XocDiaC5GuestFollower<T>`, chỉ 329): mỗi giây đọc bàn host đang đọc (`ILiveBetDesk.TableOf`) và vẽ kế hoạch ván ta mới
  nhất — không đợi trang hay chat hỏi —, vì lõi hỏi trên host GIỮ LEASE, không nhất thiết là host có trang.
- Đăng ký trước khi B gộp bị lõi bỏ qua (`LiveRoundDrivers` chỉ đưa bàn cho game có luật hũ) ⇒ gộp lúc nào cũng an toàn. Trên main làn KHÔNG khai
  `: ILiveJackpotRules`; lõi lật nó trong nhánh B.

## 8. Nối client — vá **#43** (321), **#44** (329) (lead cấp 2026-11-16)

Nhánh `live-c5xocdia/client` cắt từ `origin/main` repo client (`1e2b2e25`), worktree `H:\client-live-c5xocdia`; ghi `VA-CLIENT.md`; build bằng
`tools/build-web.ps1` (từ chối khi có CocosCreator khác chạy); không phát hành.

- **Đăng nhập (Q10 = B, khuôn #35):** `C5XDLGameController.getLoginInfo` / `C5XDLJPGameController.getLoginInfo` không gọi HTTP — đọc lại
  `localStorage.user_token` / `refresh_token` của sảnh vào `GameInfo` (như `C5XDLGameInfo.init`) rồi `getAgentLoginAccessToken()`.
- **Hộp chat (chép #35 `f9200b69` + `5460f32b`):** `showLines` cho `C5XDLChatView`, `C5XDLJPChatView` — khung chứa cả hai cảnh BOTTOM_TO_TOP
  (đã kiểm `_verticalDirection` 0) ⇒ dòng mới nhất ở ô đầu. Kiểm e2e đọc thứ tự theo `worldPosition.y`.
- **Chuyển tab (bê #41 `0af09350`, có đường hồi):** `closeAllConnect(keepVideo)`; ẩn ≤ 2 phút giữ iframe + video, nối lại socket ngầm,
  `LoadingView.showAfter(4 s)`; ẩn > 2 phút (hẹn giờ + `Date.now()` lúc hiện) ⇒ giải phóng và tải lại video như gốc. Hai bundle KHÔNG có
  `video_paused_signal` ⇒ không có đường "luồng chết thì tự tải lại" như 323: đường hồi là mốc 2 phút + mỗi lần nối lại lấy vé mới. Người chơi
  thấy khác (đã duyệt cho 323) — XC8.
- **Không cần #40** (cả hai có bước lộ khung — HOP-DONG §9), **không cần #36/#37** (chat vẽ thẳng).
- **endpoints.json** (chỉ khoá của bundle):
  - 321: `CONFIG_URL` = `/gw/live/c5/config/c5-xocdialivestream`, `ID_DOMAIN_URL` = `/`, `SPORT_DOMAIN_URL` = `/gw/live/sport/`,
    `REFRESH_MONEY_API_URL` = `/api100/gameapi/public/user/refresh-money`, `RANKING_URL` = `/api100/gameapi/public/ranking?gameId=`; còn lại `""`.
  - 329: `CONFIG_URL` = `/gw/live/c5/config/c5-xocdiajackpot`, `REFRESH_MONEY_API_URL`, `RANKING_URL` như trên; `ID_DOMAIN_URL`, `SPORT_DOMAIN_URL`
    như 321 (vô hại: 329 lấy từ CONFIG); còn lại `""`.
- **CONFIG** (`C5BundleCatalog`, base64 ASCII, `C5Urls`):
  - `c5-xocdialivestream`: `c5_xocdialive_ws_url` = GameSocket, `c5_xocdialive_chat_ws_url` = ChatSocket, `c5_xocdialive_stream_token_api_url` =
    StreamToken, `api_domain` = ApiDomain, `sport_domain` = SportDomain.
  - `c5-xocdiajackpot`: `c5_xocdiajackpot_ws_url`, `c5_chat_ws_url`, `c5_stream_token_api_url`, `api_domain`, `sport_domain` (đủ năm — 329 không có dự phòng).
  - Không khoá video (`*_video_app_url`, `*_video_web_url`).

## 9. Kiểm

| Lớp | Loại | Nội dung |
|---|---|---|
| `Games.XocDia.Tests` · `XocDiaC5RulesTests` | thuần | mỗi bản: 5 kết quả × 7 cửa so lời giải độc lập (bảng đếm mặt viết tay); mọi cửa có giá trị; dạng lạ ⇒ `null` (`""`, `" 2"`, `"5"`, `"-1"`, `"02"`, `"2.0"`, `"chẵn"`, dài); `Limits.AreSound`; chữ lịch sử; ánh xạ dây ↔ cửa (7 tên đúng từng ký tự) |
| `Platform.GameHost.Tests` · `XocDiaC5FramesTests` | thuần, vàng | bảng pha §4.1 (biên `t = 1 s`, chưa có ván ta, ván cũ, kết quả), tên ô 100/101/103/104/106/114/1 đúng từng ký tự (so từng ô — chữ có dấu thành `\uXXXX`), `result` là chuỗi, không `multipliers`, không mảng rỗng |
| `Platform.GameHost.Tests` · `XocDiaC5ChatTests` | thuần + đồng hồ giả | từ ≤ 8, độ dài ≤ 60/100, câu đêm chỉ ban đêm, cầu chỉ khi có, không rep, câu dealer không chữ "dealer", tip ảo: mệnh giá, tràng, trần |
| `Platform.GameHost.Tests` · `XocDiaC5VirtualTests` | thuần | cùng số ván ⇒ cùng kế hoạch; không phỉnh sau giờ khoá; tổng hiện = ta + ảo; người đua |
| `Platform.GameHost.Tests` · `SocketGatewayTests.XocDiaC5.cs` | host thật + PG thật (`C:\pg-test:55433`) + `LiveFakeFeed`, **một host** | mở ⇒ 100 + 101; 200 hai cửa ⇒ 103 + 102 đúng từng xu; từ chối (dưới tối thiểu, thiếu tiền) ⇒ 1, sổ không đổi; giờ khoá ⇒ `locked`; ván giả `"1"` ⇒ `result` ⇒ 104 `win` (Lẻ 1,96×, 3 Trắng 3,7×; cửa thua vắng) ⇒ số dư = trước − cược + về (SELECT sổ cái); socket thứ hai không cược ⇒ `win:{}`; vào lại giữa ván ⇒ `userBets`; `live-void` ⇒ không 104, hoàn đủ; tip 10K ⇒ sổ cái; 211 ⇒ 106; 216 ⇒ 114; ranking; CONFIG qua `atob` có đủ khoá; tip ảo 0 dòng / 0 bút toán; đối soát `Livestream*` sạch |

Client C5 chỉ nói JSON ⇒ không nhánh MessagePack. Chạy tuần tự, từng lớp, đòi `Total > 0`. **Đột biến (≤ 12, chỉ chốt mới):** Sấp Đôi ăn khi 1 đỏ ·
nhận `"5"` · tỷ lệ 321 dùng của 329 · `betting` không xét `t` · 104 trước quyết toán · `result` 101 là mảng · gửi `multipliers: []` · 100 thiếu `tableId`
· 103 gửi dòng thay tổng · tip ảo ghi `game.live_chat` · bot nói từ 9 ký tự · CONFIG 329 thiếu `api_domain`.

## 10. Câu hỏi cho chủ dự án (đề xuất in đậm)

**Quyết định 2026-11-17: "duyệt theo đề xuất"** — XC1 gồm vốn · XC2 A (không "Siêu thắng lớn") · XC3 10K / bội 10K / 500 tr mỗi cửa /
3,5 tỷ mỗi ván / phế 0 / không cấm Chẵn + Lẻ · XC4 đếm tới giờ khoá của ta · XC5 **(a) hũ thật qua lõi như 305/306** (lõi mở rộng feed C5,
chung 327 — lead điều phối) · XC6 bàn ảo + bot chat + tip ảo + top ảo, số như 323 · XC7 A (`XocDia/C5` chung) · XC8 #43/#44 gồm bê #41 ·
XC9 30 ván gồm ván đang chơi.

- **XC1 — Tỷ lệ:** "1:1.96" trên bàn cược đọc là **1,96 lần tiền cược, gồm vốn** (bảng §3) — đọc là lãi thì nhà cái trả 148 %. 321 và 329 mỗi
  bản bảng riêng như client hiện. Upstream xác nhận cho 329: khung 118 thật trả 500.000 × 3,9 = 1.950.000 cho cược 3 Đỏ thắng (HOP-DONG §5).
- **XC2 — "Siêu thắng lớn" của 321** (khung thật: 0–2 cửa mỗi ván, hệ số 3 / 5 / 20 đã thấy, lộ từ pha `waiting` — sau giờ khoá của ta): **A — không
  làm (như 323 BL1 = A)**; B — chép hệ số upstream (cần lõi lưu `multipliers`; nghĩa "x20" là trả 20× hay 21× chưa đo được vì không ai của ta cược ở
  upstream).
- **XC3 — Mức cược:** **tối thiểu 10.000, bội 10.000, 500 tr/cửa, 3,5 tỷ/ván, phế 0, KHÔNG cấm Chẵn + Lẻ cùng ván** (client 321/329 cho cược cả
  hai; 306 cấm vì client Sunwin cấm). Đổi thành cấm như 306 nếu chủ muốn đồng nhất.
- **XC4 — Đếm ngược tới giờ khoá của ta** (sớm hơn Dealer 3 s, như 323): **có**.
- **XC5 — Hũ 329:** **(a) hũ thật qua lõi như 305/306** · (b) chỉ hiện số upstream · (c) tắt (vá client ẩn khung hũ). (a), (b) cần lõi mở rộng feed
  C5 (chung với 327) — lead điều phối Lõi Live; 321 không chờ.
- **XC6 — Bàn ảo, bot chat, tip ảo, top ảo:** **có, theo chuẩn vòng 3, số như 323** (khách 60 lúc đông nhất · 6 phút; `ChatPerMinute` 4;
  `TipEverySeconds` 12; `TipsPerMinute` 24; 20 người đua). **Sau phản hồi #7 (2026-11-17):** `ChatPerMinute` 20 + nhịp dày (§6), `BetChance`
  0,9; khách 60 → 500, ở 15 phút (§6).
- **XC7 — Thư mục:** **A — `XocDia/C5` chung cho hai bản C5 + `C5Live`, `C5Jackpot` mỏng** · B — không thư mục chung.
- **XC8 — Vá client #43/#44:** đăng nhập + chép #35 chat + **bê #41 chuyển tab (giữ video khi ẩn ≤ 2 phút)** — người chơi thấy khác như đã duyệt cho 323.
- **XC9 — Lịch sử cược (popup):** **30 ván gần nhất, gồm ván đang chơi ("Chờ Kết Quả")**, như 323 BL5.

## 11. Plan (mỗi bước một commit, ghi `NHAT-KY.md`)

**321 — Xóc Đĩa Techplay (không hũ):**
1. **G1 luật** → `XocDiaC5Gates`, `XocDiaC5LiveRules`, dòng `LiveRulesCatalog` → verify: `XocDiaC5RulesTests` xanh, `Total` > 0 (≥ 35 ca vét cạn +
   dạng lạ); đột biến "Sấp Đôi ăn 1 đỏ", "nhận `5`" ĐỎ rồi khôi phục (sha256 khớp).
2. **G2a khung + kể ván** → `XocDiaC5Frames`, `XocDiaC5Game`, `XocDiaC5Seat`, `XocDiaC5LiveHosting`, dòng `LiveGameCatalog` + `C5BundleCatalog` →
   verify: `XocDiaC5FramesTests` + `SocketGatewayTests.XocDiaC5` (ván, tiền, hoàn, vào lại, CONFIG) xanh trên PG thật; số dư so bằng SELECT sổ cái;
   đối soát 0 vi phạm; đột biến khung ĐỎ.
3. **G2b bàn ảo + chat + tip + top** → `XocDiaC5VirtualTable`, `XocDiaC5Crowd`, `XocDiaC5Chat`, `XocDiaC5VirtualTop`, phòng chat, lệnh 201/216,
   compose (khoá bot của 321, `Crowd__Uses__321__*`), `BotAudience` +1 dòng → verify: `XocDiaC5ChatTests`, `XocDiaC5VirtualTests`, `CrowdComposeTests`
   + ca host (tip thật đúng sổ, tip ảo 0 dòng / 0 bút toán, ranking có người đua); đột biến tip ảo / từ 9 ký tự / phỉnh sau khoá ĐỎ.
4. **G3 client #43** → đăng nhập, `showLines`, bê #41, 5 khoá endpoints.json, build tái lập → verify: `git diff` repo client chỉ chạm các tệp đã kê;
   bản build có `getLoginInfo` đọc `user_token`, `showLines`, `showAfter`/`_hasVideo`; trang 321 cục bộ tới 100 (bắt khung CDP).
5. **G4 e2e client thật cục bộ** (`e2e/xocdiac5-local.mjs` + `xocdiac5-flow.mjs`, khuôn `baucualive-local.mjs`; `live-fake-round 321 --result N`
   với `Live:Fake:Allowed`) → vào bàn, cược (chip, đặt lại, x2), "Ngưng cược" trước giờ khoá của ta, kết quả + "+tiền", số dư khớp sổ cái từng bước,
   lịch sử, chat (thứ tự theo màn hình), tip, ẩn/hiện tab giữ video (trang player giả như #41), vào lại giữa ván, ván hoàn → verify: bảng khung bắt +
   ảnh + SELECT sổ cái; viết `HUONG-DAN-THU-XOC-DIA-C5.md` (phần 321).
6. **G5 bàn giao 321** → gộp `origin/main`, build cả solution, chạy lại các lớp của làn, đẩy `origin game/live-c5xocdia`, nhắn lead (commit, test,
   đột biến, tệp dùng chung, nhánh client + commit, tên đám đông dời khi deploy).

**329 — Xóc Đĩa Jackpot** (sau 321; phần hũ theo XC5 và lõi L1):
7. **J1 luật** → `XocDiaC5JackpotRules` (+ `PoppedGates` nếu (a)), dòng `LiveRulesCatalog` → verify: như G1 cho bảng 329 + mọi tổ hợp (kết quả ×
   cửa thưởng × khớp/không) của luật nổ; đột biến ở luật nổ ĐỎ.
8. **J2 khung + hũ** → mô tả 329, khung hũ 101/104 (bẫy §7), 219/220 ⇒ 117/118, phòng chat, bàn ảo/chat/top của 329 → verify: bài vàng (không `jackpot`
   ở `betting`, luôn có ở `result`), host thật (ván nổ giả nếu (a): phần hũ đúng sổ, đối soát của lõi sạch).
9. **J3 client #44**, **J4 e2e** (gồm hoạt cảnh hũ nếu (a)/(b)), **J5 bàn giao 329** — như 4–6.

## 12. Cần ở lõi / lead (DỪNG ở đó, không tự thêm)

- **L1 — hũ C5 (nếu XC5 = a hoặc b):** feed C5 lưu `isJackpot`, `jackpot`, `jackpotAmounts` của 101 (lúc mở và lúc kết quả) và đọc lại cho làn;
  (a) thêm: lõi chia hũ theo tầng (GRAND / MINOR), số hũ = số upstream, đọc lần nổ cho 117/118. Chung với 327. Lead điều phối Lõi Live.
  Lưu ý số: ở 117 thật, số đã trả là `jackpotProgressiveAmounts[jackpotKey]` (#859441: 625.005.250), KHÁC `jackpotAmounts` cùng dòng (624.419.490)
  ⇒ lõi phải chốt lấy số nào làm "số hũ của ván" (101 `jackpotAmounts` lúc `result`, hay đọc 117 sau lần nổ) — cần một ván nổ bắt trực tiếp.
- **L2 — xong:** dạng `result_raw` prod (lead 2026-11-16, HOP-DONG §10).
- **L3 — xong:** số vá client #43, #44.
- **L4 — tuỳ chọn (không chặn):** ô `statisticBadge.DAILY_TIP` trên dòng chat C5 (tiền tố "[TIP n]" của 321/329 đọc từ đó); phần chung "pace + tip
  burst" của bot chat C5 có thể lên lõi khi lead muốn (hôm nay mỗi làn tự viết).
- **L5 — xong (phiên game-live 2026-11-16):** khung thật hai bàn (HOP-DONG §3.2, §3.5, §6, §12). Còn mở: một ván nổ trực tiếp của 329 (cho J2),
  pha nghỉ của 321.
- Migration V369–V372 và dấu EF `20261113130000`: **không dùng** (trừ khi L1 cần, lõi viết).

## 13. Tệp dùng chung (chỉ THÊM)

`LiveRulesCatalog.cs`, `LiveGameCatalog.cs`, `C5BundleCatalog.cs` (mỗi bản 1 dòng), `deploy/compose.yml` (chỉ khoá bot của 321/329 +
`Crowd__Uses__321__*`, `…329…`), `BotAudience.cs` (1 dòng mỗi gid), `XocDiaHostingTests` (loại `.C5*` nếu bài họ quét thư mục), `CLAUDE.md` (bảng
thuật ngữ), `docs/README.md`, `docs/NHAT-KY.md`, `docs/VA-CLIENT.md`; repo client: `build-templates/web-mobile/endpoints.json` (khoá của hai bundle),
các tệp của #43/#44. **Không** chạm: `Program.cs`, Dockerfile, `Platform.slnx` (không dự án mới), migration, tệp lõi, tầng họ Xóc Đĩa, mã bản 306.

## 14. Thuật ngữ mới (cho bảng cuối `CLAUDE.md`, thêm khi mã có)

| Tiếng Việt | Trong mã |
|---|---|
| trang C5 của Xóc Đĩa (phần chung 321 + 329) / tên cửa trên dây (`even`…`4_red`) ↔ cửa của họ ↔ cửa lưu 1..7 | `XocDiaC5` / `XocDiaC5Gates` |
| luật Xóc Đĩa Techplay (321) / luật Xóc Đĩa Jackpot (329) | `XocDiaC5LiveRules` / `XocDiaC5JackpotRules` |
| mô tả một bản trên trang C5 / game / phần trên một socket / khung | `XocDiaC5Table` / `XocDiaC5Game` / `XocDiaC5Seat` / `XocDiaC5Frames` |
| hũ GRAND / MINOR của 329 / cửa thưởng (cuộn thứ tư của máy slot) | `grandJP` / `minorJP` / bonus gate (`jackpot[3]`) |
