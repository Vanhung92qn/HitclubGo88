# Thiết kế — BẦU CUA LIVE (gid 323) trên lõi Live

Ngày: 2026-11-12 · Trạng thái: 🟢 HIỆN HÀNH — thiết kế và plan của làn `game/live-baucua` (`H:\game-live-baucua`, cắt từ tag
`live-core-1` = `d7644a78`): luật trả, khung dây trên vỏ C5 của lõi, kể ván, chat + bot chat, tip, nối client. **Chủ dự án duyệt
2026-11-13 theo đề xuất, trừ hai điểm đổi: chat của ta + bot chat ảo, và tip có làm (tiền về nhà cái)** — §10. Hợp đồng dây:
`HOP-DONG-BAU-CUA-LIVE.md`. Lõi: `THIET-KE-LIVE.md`, `HUONG-DAN-VIET-GAME-LIVE.md` (hướng dẫn thắng khi mâu thuẫn).

## Mục lục
0. Tóm tắt · 1. Phạm vi và điều đã chốt · 2. Kiến trúc và tệp · 3. Luật · 4. Kể ván · 5. Lệnh · 6. Vào giữa ván, vào lại, ván hoàn ·
7. Nối client · 8. Kiểm · 9. Plan · 10. Câu hỏi cho chủ dự án · 11. Cần ở lõi / lead · 12. Tệp dùng chung · 13. Thuật ngữ mới

## 0. Tóm tắt

- Làn **không viết đường tiền**: cược đi qua `ILiveBetDesk`, mở/khoá/quyết toán/hoàn là người lái của lõi, tiền ở AK 73 / RK 32.
- Làn viết: (1) `BauCuaLiveRules : ILiveRules` — đọc `result_raw` `chicken-chicken-crab`, trả 2×/3×/4× gồm vốn như ảnh hướng dẫn của
  client (= `Games.BauCua.Paytable`); (2) `BauCuaLiveGame : IC5LiveGame` trên `/ws/c5-live` (`gameId` `bc_77784`) — khung 100/101/103/104/
  106/114/1 dựng thuần từ `LiveTableView`; (3) vá client đăng nhập (Q10 = B) + 4 khoá endpoints.json; (4) bài kiểm + e2e client thật
  với ván giả.
- **Không** migration, **không** dự án mới, **không** dòng `C5BundleCatalog` (bundle không gọi CONFIG_URL), **không** đụng `Program.cs`.
- **"Siêu thắng lớn"** (Dealer gán hệ số cho 0–4 con mỗi ván, tới x30): v1 không chép — chỉ 2×/3×/4× (BL1 = A).
- **Chat của ta + bot chat ảo** (§4.3) và **tip thật về túi nhà cái** (§4.4): trên chỗ cắm của lõi `live-core-3` (§11 C1, C2) — làn
  đăng ký phòng, gọi `TipAsync`, đọc top người tip; không tự sửa lõi, không tự viết đường tiền.

## 1. Phạm vi và điều đã chốt

| # | Đã chốt | Nguồn |
|---|---|---|
| D1 | Lớp tiền Live chung; kết quả Dealer; không RNG, không cần gạt kết quả; phế 0 | THIET-KE-LIVE §1, §9 Q4 |
| D2 | **Tip có làm**: xu của người chơi chuyển về tài khoản nhà cái, xử ở server ta, qua đường tiền của lõi (đổi Q6 cho 323) | chủ dự án 2026-11-13 |
| D3 | **Chat của ta + bot chat ảo**; chat upstream chỉ lấy nếu nhẹ — đánh giá §4.3: không lấy | chủ dự án 2026-11-13 (đổi Q7 cho 323) |
| D4 | Xếp hạng thắng (REST ranking) rỗng ở v1 | Q8 |
| D9 | **Người trên bàn, số người, tổng cược = người chơi ta + bot bàn ảo của làn** (chỉ hiển thị); không số upstream | chủ dự án 2026-11-13 (chốt ở phiên 305 cho cả 305/306/323, lead chuyển) — §4.5 |
| D5 | Tổng cược trên bàn = tiền người chơi ta (không số upstream) | Q9 (a) |
| D6 | Vá client, không làm `loginAccessToken` | Q10 = B |
| D7 | Bảng trả họ Bầu Cua 1/2/3 mặt → 2×/3×/4× gồm vốn | chủ dự án Q2 2026-10-15 (`THIET-KE-BAU-CUA.md` §10); ảnh hướng dẫn client nói đúng vậy |
| D8 | Vé video: lõi làm (C3a.2); làn không chế vé, không điền khoá video | HUONG-DAN §2.7 |

Ngoài phạm vi: hũ, top ảo (Q9 (c) để sau), trang admin (không có cần gạt kết quả). Bàn ảo: có, theo D9 (§4.5).

## 2. Kiến trúc và tệp

| Tầng | Tệp (mới) | Nội dung |
|---|---|---|
| Luật thuần | `backend/src/Games.BauCua/Live/BauCuaLiveRules.cs` | `ILiveRules` của 323 |
| | `backend/src/Games.BauCua/Live/BauCuaLiveAnimals.cs` | tên trên dây `deer…shrimp` ↔ `Animal` ↔ cửa lưu 1..6; đọc chuỗi kết quả |
| Host (thuần) | `backend/src/Platform.GameHost/Games/BauCua/Live/BauCuaLiveFrames.cs` | dựng mọi khung từ `LiveTableView` + giờ + điều seat biết; chọn pha (§4.1) |
| Host | `…/BauCua/Live/BauCuaLiveGame.cs` | `IC5LiveGame` (323, `bc_77784`), đếm người đang mở bàn trên host |
| | `…/BauCua/Live/BauCuaLiveSeat.cs` | `IC5LiveSeat`: trí nhớ của một socket, lệnh 200/201/211/216 |
| | `…/BauCua/Live/BauCuaLiveChatRoom.cs` | phòng chat `bau_cua_77784` trên chỗ cắm C1: lịch sử, kiểm tin, phát cho mọi socket chat |
| | `…/BauCua/Live/BauCuaLiveBotChatter.cs` (+ `BauCuaLiveBotOptions`) | bot chat ảo theo ván Dealer, tên đám đông, công tắc |
| Đăng ký | `LiveRulesCatalog.cs` +1 dòng `[323] = new Games.BauCua.Live.BauCuaLiveRules(),` · `LiveGameCatalog.cs` +1 dòng `services => services.AddSingleton<IC5LiveGame, BauCua.Live.BauCuaLiveGame>()` (dạng của `live-core-2`; socket C5 tự kể theo nhịp tim, không cần người kể riêng) | |

Hướng phụ thuộc: `Games.BauCua` chỉ `Platform.Core` (đã có, `Games.BauCua.csproj`); Infrastructure đã tham chiếu `Games.BauCua`; GameHost
dùng `Platform.Core.Live` + `Games.BauCua.Live`. Tầng họ (`Games.BauCua/*.cs`, host `BauCua/*`, `Classic`, `LocThu`) **không sửa**.

## 3. Luật — `BauCuaLiveRules`

- `GameId` 323. `Gates` = 1..6 = `Animal + 1` (lớp tiền nhận 1..999; `Animal` là 0..5). Không `ExclusiveGates`. `RakeBp` 0.
- `Returns(raw)`: đúng **3** phần tách bằng `-`, mỗi phần đúng một trong `deer gourd chicken fish crab shrimp` (chữ thường, không khoảng
  trắng) ⇒ `Dice` ⇒ mỗi cửa `Paytable.ReturnMultiple(animal, dice) × 10 000` (0 · 20 000 · 30 000 · 40 000). Mọi dạng khác ⇒ `null` (lõi
  hoàn ván, không bao giờ trả theo đoán). Thứ tự ba con không đổi tiền.
- `Limits` (đề xuất BL2): `LeastBet` 10 000, `StakeUnit` 10 000, `MostPerGate` 500 000 000, `MostPerRound` 3 000 000 000.
- `GateWords`: Nai · Bầu · Gà · Cá · Cua · Tôm (`C5BCLHelper.ts:27-42`). `ResultWords`: ba chữ nối dấu phẩy, không cách — `Gà,Gà,Cua` —
  như hai bản kia trong lịch sử hồ sơ (`HistoryRounds.cs:237-238`); chuỗi không đọc được ⇒ trả nguyên văn.
- Bỏ "Siêu thắng lớn" ở phương án A của BL1; phương án B đổi `Returns` sau khi lõi mở rộng hợp đồng `result_raw` (§11).

## 4. Kể ván (`BauCuaLiveFrames`, thuần, `TimeProvider` của host)

### 4.1 Pha client từ bàn host đọc

D = ván Dealer mới nhất, R = ván ta mới nhất (`LiveTableRead`), `now` = đồng hồ host, `t` = `R.ClosesAt − now`.

| Bàn | Kể | `state` | `timer` |
|---|---|---|---|
| R là ván của D, `R.Status = Open`, `t ≥ 1 s` | D | `betting` | `⌊t⌋` giây |
| R là ván của D, còn lại (khoá, quyết toán, đóng băng, hoàn, hay `t < 1 s`) — D chưa có kết quả | D | `locked` | 0 |
| D có kết quả (đọc được) | D | `showResults` + `result` (mảng) | 0 |
| D mới, chưa có ván ta, còn có thể mở (`now < D.ClosesAt − CloseMargin − LeastWindow`, `LiveBettingOptions` của 323) | ván trước, nguyên trạng | như ván trước | 0 |
| D mới, không còn có thể mở (vào muộn, công tắc đóng) | D | `locked` | 0 |

- **Khoá không bao giờ muộn hơn lõi:** client chỉ thấy `betting` khi còn ≥ 1 s, và một khung 101 tới ít nhất mỗi giây (nhịp tim của lõi)
  ⇒ khung `betting` cuối bị thay trước `R.ClosesAt`. Đếm ngược tới **giờ khoá của ta** (Dealer − 3 s; BL3).
- Hàng "chưa có ván ta" giữ pha cũ trong ~0,5–1,5 s người lái chưa mở: không có cái chớp "Ngưng cược" đầu mỗi ván.
- `waiting` không bao giờ gửi ở phương án A (nó mở hoạt cảnh "Tỉ lệ siêu thắng lớn", GSI:199-200): từ giờ khoá của ta tới khi Dealer
  có kết quả (~20–28 s) bàn ở `locked`. Phương án B: `locked` tới khi gương ván có hệ số của ván, rồi `waiting` + `multipliers` như
  upstream.

### 4.2 Khung

| Khi | Khung |
|---|---|
| Lần kể đầu | 100 `{code, user: DisplayName, balance, roundNumber, tableId:"77784", chatRoomId:"bau_cua_77784", history, players, userBets?}` rồi 101 |
| Mỗi thay đổi và mỗi nhịp tim | 101 `{code, roundNumber, state, timer, dealerName, players, tableBets, result?}` |
| Ván Dealer đang kể có kết quả và ván ta của nó đã kết (quyết toán hoặc hoàn; hay không có ván ta) | 104 `{code, result:"a-b-c", win:{…}}` cho **mọi** socket ở bàn, một lần mỗi (socket, ván Dealer), như upstream; người có cược: `win` đọc từ vị thế (`StandingAsync`, sau COMMIT) rồi 102 `{code, balance}`; không cược / ván hoàn: `win:{}` (vẫn làm client đọc lại số dư — hiện đúng tiền hoàn) |

- `history`: kết quả của `view.Results` (mới nhất trước, ≤ 100), chỉ chuỗi luật đọc được; nguyên văn. Bảng chưa có kết quả nào thì
  gửi `[]` (client vẽ hỏng cầu, `RHP:243` — chỉ xảy ra trên DB trống; e2e gieo trước một ván).
- `tableBets`: như upstream — chỉ những con có cược (`Totals` của R khi R là ván đang kể; ván không ai cược ⇒ `{}`).
- `players`: `view.Table.Players` của lõi (`live-core-2`, số người của ta có cược trong ván) **+ số khách ảo** của ván (D9, §4.5).
  `tableBets` cũng cộng phỉnh ảo. Không bao giờ số upstream.
- `dealerName`: `D.DealerName ?? ""`. `roundNumber`: `D.SessionId` (số người chơi thấy; ván giả ≥ 9·10¹⁵, vẫn < 2^53).
- `balance` của 100, 102: ví chính đọc qua `ILedger.ReadPlayerBalancesAsync` (chỉ đọc, như `Cc30Session.TellWalletAsync`). Đọc hỏng ⇒
  không gửi 100 lần này, lần kể sau thử lại (không bao giờ gửi 0 — quy tắc 20).
- 104 `win`: chỉ những cửa thắng của người này ⇒ `cược × Returns[cửa] / 10 000` = tiền về gồm vốn, khớp `returned` của vị thế (kiểm
  bằng `Σ = Returned`, khác ⇒ `win:{}` và ghi log). "Gồm vốn" là đề xuất: khung thật chưa có ván có cược (HOP-DONG §10); popup lịch sử
  của chính client tính `winAmount` theo nghĩa gồm vốn (HOP-DONG §3.6).
- Trí nhớ seat: đã mở chưa; tổng cược đã kể (103) theo ván; ván đã kể 104; cờ "đọc lại vị thế". Khi R đổi sang ván khác, seat đọc vị thế
  ván cũ một lần nếu chưa kể 104 cho nó (ván kết rồi mở ván kế giữa hai lần đọc vẫn có 104).

### 4.3 Chat của ta + bot chat ảo (D3)

- **Không lấy chat upstream** — đánh đổi nhiều: cần thêm một luồng feed ở worker (mỗi bàn một socket chat upstream với vé agent riêng,
  qua `live-gost`, `get-token` bị giới hạn tần suất), một đường chuyển tin từ worker sang các host (DB hoặc bus), và chở nguyên văn lời
  người lạ (quảng cáo, đường link, chửi bới, tên người thật của nhà cái khác) tới người chơi ta. Lõi cũng đã chốt không proxy (D6 của lõi).
- **Phòng chat của ta = phòng của lõi** (`live-core-3`, `ILivestreamChat`, `game.live_chat` V386 giữ 7 ngày, chung mọi host): làn chỉ
  đăng ký phòng trong `AddBauCuaLive` — `BauCuaLiveHosting.ChatRoom` = `LivestreamChatRoom(323, "bau_cua_77784", luật)`, luật của client:
  số dư ≥ 20.000 (`r001/C5BCLChatController.ts:232`), ô nhập 100 (`scenes/c5baucualive.scene:16094`), không từ nào > 8 ký tự (`:111`,
  `:233`). Lõi lo socket `/ws/c5-chat`: `FRONT_ROOM_DATA` ⇒ 50 dòng gần nhất, `FRONT_MESSAGE` ⇒ `BACK_MESSAGE` cho **mọi** socket của phòng
  kể cả người gửi, lỗi `BACK_ERROR` (`INSUFFICIENT_BALANCE`, `MESSAGE_LENGTH_EXCEEDED`) chỉ người gửi, 3 dòng rồi 1 dòng / 2 s mỗi người.
  Khung 100 mang `chatRoomId` = `bau_cua_77784` (client ghi đè tên phòng bằng nó, `r000/C5BCLDataManager.ts:176`).
- **Bot chat ảo** (`BauCuaLiveBotChatter`, mọi host, mỗi giây một lượt; `ILivestreamChat.Tell` ⇒ bộ nhớ host, không dòng DB, không tiền):
  - Người nói: khách của bàn ảo (§4.5) — tên đám đông công dụng `Guests` của 323. Chỉ khi cả bàn ảo và chat bật
    (`BauCua:Live:Bots:Enabled` + `ChatEnabled`; compose bật cả hai).
  - Lời (`BauCuaLiveChatComposer`): kho câu của họ (`BauCuaChatComposer`, chỉ đọc; bỏ câu vu vơ nhắc Lộc Thú), rút lại tới khi câu vừa
    trang (không từ > 8, ≤ 100 ký tự), không vừa thì không nói. Biểu cảm của trang `emo::N` (`r007/C5BCLHelper.ts:61-119`): thắng 😍 🤗 😆
    😀 (7 9 11 16), thua 😓 😭 😡 😤 (2 10 12 15), nghĩ 😲 🤨 (13 20), vu vơ 😛 😘 🙃 (4 17 24).
  - Nhịp (`BauCuaLiveChatPace`, thuần; số từ 2026-11-17, xem "Mật độ" dưới): **gọi cửa** — khách vừa đặt phỉnh đầu của ván ta có 40 ‰ gọi
    con mình đặt nhiều nhất (20 % là mặt nghĩ), chỉ khi ván còn nhận cược và phỉnh vừa đặt trong 3 s; **đọc cầu** — mỗi ván một lần, nếu
    một con đang **thật nóng** trong lịch sử trang hiện, 550 ‰ một khách gọi cầu đó; **phản ứng** — khi kết quả Dealer tới, khách thắng /
    thua theo luật trả có 40 ‰ nói (40 % biểu cảm); **vu vơ / hướng dealer** — mỗi 10–20 s một câu, 25 % trong số đó là câu nói với dealer.
  - **Đọc cầu đúng sự thật** (`BauCuaLiveChatComposer.HotGate`): chỉ gọi con nào xuất hiện trong ≥ 60 % của tối đa 8 ván gần nhất mà
    TRANG ĐANG HIỆN (khung 100 `history`, mới nhất trước), và chỉ khi có ≥ 4 ván. Người đọc lịch sử thấy đúng cầu đó (CLAUDE.md luật 17:
    bot chỉ nói điều người chơi thấy được). Không nóng ⇒ không đọc cầu.
  - **Câu hướng dealer** (`BauCuaLiveChatComposer.Dealer`, chỉ bản Live — họ RNG không có dealer): lời ước / trêu, không khẳng định gì.
    Chủ dự án chốt sau khi thử prod (2026-11-16): **không bao giờ có chữ "dealer"**, luôn xưng **"em"** (ưu tiên) hoặc **"chị"**; gọi
    **tên riêng** của dealer nếu bàn có tên người (`PersonNameOf` tên `LiveDealerRound.DealerName` — feed C5 ghi `dealerName` vào
    `game.live_round.dealer_name`, trang cũng hiện tên này): bỏ từ "dealer", phần còn lại phải toàn chữ cái và trang hiện được. Tên chung
    kiểu "Dealer 05" ⇒ không tên ⇒ "em ơi lắc đẹp đi", "chị xinh thế"…; tên người "Linh" ⇒ "em Linh xinh quá", "chị Linh ra Cua phát"…
  - **Slang chủ dự án duyệt** (2026-11-16, sandbox): câu cửa miệng (bú, dcm, clmm, vãi, xui điên, vợ ơi…) trong `WonSlangLive` /
    `LostSlangLive` / `IdleSlangLive`, dùng khi `BotPersonas.SlangChance` của khách bật (45 % câu slang là slang Live, còn lại của họ). Mọi
    từ ≤ 8 ký tự nên trang hiện; câu thua không nêu con, giữ đúng khuôn họ.
  - **Trần `ChatPerMinute`** (compose `BauCua:Live:Bots:ChatPerMinute`, mặc định 20 như compose, kẹp 1–60; trước là 4, và trước nữa trần
    24 câu/giờ ghi cứng), dồn tối đa 5 câu một lúc.
  - **Mật độ của trang live** (chủ dự án, ghi chú 7 ngày 2026-11-17 "chat ảo RẤT ít", cho MỌI trang C5 kể cả 323, qua lead): nhịp đầu
    (vu vơ 2–4 phút, gọi cửa và phản ứng 12 ‰, đọc cầu 25 %, dồn 3, trần 4) — nhịp các bàn C5 khác chép theo — chỉ nói chừng một câu mỗi
    phút và không bao giờ chạm trần. Nay như Tài Xỉu Live / Xóc Đĩa Live và như 321/329. Đo bằng bài thuần
    `The_room_talks_at_the_live_pages_density_and_never_past_its_ceiling` (nửa giờ ván 55 s, cầu thật, gieo cố định): 17 khách 5,71
    câu/phút, 60 khách 9,75, 500 khách 18,11; không phút nào quá 25 (trần + dồn). Nhịp đầu trên cùng bàn: 1,32 · 2,68 · 8,04; nhịp mới
    mà giữ trần 4 thì cả ba bị ghìm ở 4.
  - Chỉ nói khi host có trang đang mở (`BauCuaLiveAudience`: seat nào được kể bàn trong 5 s qua — mọi socket được kể ít nhất mỗi giây).
    Không có ai ⇒ bỏ hết câu đang chờ; câu vu vơ đầu tiên đến 10–20 s sau khi có người.
- **Đã nối `live-shared-1` của lõi** (chủ duyệt 2026-11-16): **lọc câu vu vơ theo buổi** — `ILiveChatClock.NowPart()` (inject vào
  chatter) cho `DayPart`; Sáng/Trưa/Chiều bỏ câu có "thức" / "tối" (`IdleWordsDay`), Tối/Khuya dùng cả ("ai còn thức ko" chỉ Tối/Khuya).
  **Không rep nhau** — đã có (30 % một khách khác đáp sau 5–10 s) rồi **bỏ hẳn** theo chủ dự án sau khi thử prod (2026-11-16: người
  thật ở đây không chat kiểu đáp nhau / @tên); không câu nào có "@". **Tip ẢO** — chủ dự án nâng 2026-11-16 (thử prod: muốn nhiều hơn):
  - Nhịp: mỗi lượt cách `TipEverySeconds` tới gấp rưỡi (compose 12 ⇒ **12–18 s**, kẹp 1–3600); sau một tràng thì tính từ tip cuối của
    tràng (mỗi lúc một tràng).
  - Mệnh giá (`TipShares`, phần nghìn): **1K 60 %, 5K 28 %, 10K 10 %**, 20K và 50K 1 % mỗi loại (trên 10K hiếm) — đều là quà của trang.
  - **Tràng spam** (`TipBurstPercent` 25 % số lượt): một khách bấm **cùng một quà nhỏ** (`BurstTip`: 1K 80 %, còn lại 5K) **2–3 lần**
    (chủ dự án 2026-11-17, Live polish #2 của lõi `d3a462e7`: tràng dài như spam), cách nhau 0,5–2 s.
  - **Trần riêng của tip** (`TipsPerMinute`, compose 24/phút, dồn tối đa 3 — đúng một tràng lớn nhất): tip không phải câu chat nên
    không bị trần câu chat (20 câu/phút) giữ lại; trần riêng chống ngập trang. Bài đo 3 giờ (`BauCuaLiveChatTests`) giữ 300–600 tip/giờ.
  - Pace trả `Tips` riêng, chatter gọi `ILivestreamChat.TellTip(323, tên, tiền, dealer)` — `dealer` là tên dealer của bàn lúc đó (Live
    polish #1: dòng hiện "[khách] đã tip [dealer]", như tip thật §4.4) ⇒ Kind=Tip ⇒ `BACK_USER_EVENT DEALER_TIPS`, **0 dòng
    `game.live_chat`, 0 sổ cái, không `LiveTipStore`** (bài host `Bau_Cua_Live_guests_tip_the_dealer_shown_only_never_a_row_nor_the_ledger`
    đếm trên PostgreSQL thật). Narrator 323 (C5ChatSocket của lõi) đã render Kind=Tip, làn không sửa narrator.
- Lời người thật lưu ở `game.live_chat` của lõi (7 ngày); lời bot chỉ trong bộ nhớ host (gộp vào lịch sử 50 dòng của host đó).

### 4.4 Tip (D2)

- 201 `{amount}`: `amount` phải là một trong 12 giá trị quà của trang (`BauCuaLiveWire.Gifts`, `scenes/c5baucualive.scene:18840-19533`) ⇒
  `ILiveBetDesk.TipAsync(323, phiên, amount)` của lõi (`live-core-3`): **một giao dịch sổ cái** ví chính → tài khoản tip của nhà cái
  (AK 74, RK 33), kiểm số dư dưới khoá, trần 20.000.000 một tip, cùng giao dịch ghi dòng `DEALER_TIPS` của phòng chat; trả lời sau COMMIT.
- Nhận ⇒ 102 số dư sau tip cho người tip; lõi kể `BACK_USER_EVENT {senderFullName, type:"DEALER_TIPS", message:"10000-<dealer>"}`
  cho cả phòng (⇒ "[tên] đã tip [dealer]" + hình quà của 10000, `C5BCLChatController.ts:193-198`); client tự đọc lại số dư (NWH:167).
  `<dealer>` là tên dealer của ván Dealer mới nhất lúc tip (chủ dự án 2026-11-17, Live polish #1 của lõi `538f4704`; lưu ở
  `game.live_tip.dealer_name`, lịch sử phòng đọc lại từ đó); ván không có tên dealer, hoặc tên có dấu "-", thì vẫn là số tiền ("10K")
  như trước (`C5ChatSocket.TipMessageOf`). Ván giả của `live-fake-round` có dealer "Fake" ⇒ bài host và e2e đòi `10000-Fake`.
- Từ chối (không phải quà, thiếu tiền, phiên hết, bàn đóng) ⇒ khung 1 (client không đọc; nó đã tự chặn thiếu tiền trước khi gửi); bận ⇒
  khung 1 "Hệ thống bận"; **không rõ ⇒ không gì**, không tip lại — số dư thật hiện qua refresh-money.
- **114** (`216`): `ReadTopTippersAsync(323, 10)` — top người tip của ngày nghiệp vụ (giờ Việt Nam), tài khoản thử không vào (T1, chủ
  duyệt qua plan của lõi). Đọc lỗi ⇒ không gửi gì (không bao giờ một bảng rỗng giả); trang hỏi lại khi bấm nút xếp hạng tip.

### 4.5 Bàn ảo (D9)

- **Chỉ hiển thị:** khách ảo (tên đám đông của 323, công dụng `Guests`) "đặt" phỉnh ảo theo nhịp ván Dealer; tiền của họ cộng vào
  `tableBets` và số của họ cộng vào `players` của 100/101. Không cược, không dòng DB, không sổ cái, không ảnh hưởng tiền người thật.
- **Kế hoạch thuần mỗi ván** (khuôn `BauCuaVirtualPlan` của họ nếu khớp, không thì một kế hoạch riêng ở thư mục bản): số khách theo độ đầy
  của giờ (`BotAudience`), phỉnh là giá trị chip của trang (10K…50M), rải trong thời gian cược, ngưng trước giờ khoá của ta. Cùng một ván
  cho cùng một kết quả trên mọi host (gieo theo số ván Dealer).
- **Bao nhiêu khách cược** (`BauCuaLiveVirtualPlan.BetChance`, riêng 323): 9/10 khách đứng ở bàn cược mỗi ván — như 305, 306, 322, 327
  (chủ dự án, ghi chú 7 ngày 2026-11-17, cho mọi trang C5: số người trang hiện là số người đặt phỉnh). Số đo 0,57 của họ
  (`BauCuaLiveShape.BetChance`, bàn Lộc Thú) vẫn là của Lộc Thú và Bầu Cua thường; 323 trước đây dùng chung số đó.
- **Số khách** (`Crowd__Uses__323__Guests__*`): 500 lúc đông nhất buổi tối, mỗi tên đứng 15 phút — như 305 (cùng ghi chú 7; trước 60 khách,
  6 phút); một đề xuất, chưa đo live. Vừa ngân sách tên: `CrowdUses.From` đòi tổng phần ghế + khách mọi game ≤ phần tên không đua top
  (0,978), `CrowdComposeTests` giữ < 0,5 — ngày 2026-11-17, với 320, 321, 323, 324, 327, 329 ở 500/15, tổng là 0,452. Tên của các game
  đứng sau 323 trong thứ tự `CrowdNames` (324, 327, 329, 400 … 508) dịch một lần lúc deploy đổi phần này.
- Bot chat (§4.3) dùng đúng tên những khách đó: gọi cửa vừa "cược", phản ứng theo kết quả.
- Công tắc `BauCua:Live:Bots:Enabled` (bàn ảo) bên cạnh `ChatEnabled`; dòng `Crowd__Uses__323__Guests__*` trong compose.

### 4.6 Xếp hạng thắng: người thật + top ảo (vòng 2)

- **Chủ dự án chốt (2026-11-13, qua lead):** bảng "Xếp hạng" của trang GIỐNG 305/306 — người thật thắng trong ngày + 20 tên đám đông đua ảo.
  Đổi D4 (trước: rỗng ở v1).
- **Trang đọc gì:** REST `GET RANKING_URL + "323"` (`r007/C5BCLConfig.ts:41, 43, 77-78`) ⇒ `{status: 0, data: [{displayName, total}]}`
  (`r006/C5BCLCallAPI.ts:104-112`, `r002/C5BCLRankPopup.ts:141-154`); không qua socket game.
- **Lõi (`live-core-7` = `02453ae0`, `C5Ranking`):** REST ranking nay do GAME HOST phục vụ (Caddy đưa đúng đường đó tới host); điền người thật
  bằng `ReadTopWinnersAsync` (ròng ván đã quyết toán của ngày nghiệp vụ, bỏ tài khoản thử), trộn với người đua của làn (`IC5VirtualRacers`
  đăng ký trong dòng `LiveGameCatalog`), lọc tên trống / tiền ≤ 0, cắt tên 100, xếp nhiều nhất trước, 10 dòng, thân
  `{status:0, code:0, data:[{displayName, total}]}`. Hàm của làn ném lỗi ⇒ chỉ người thật.
- **Làn (`BauCuaLiveVirtualTop`):** khuôn Xóc Đĩa Live / Sun Rồng.
  - 20 tên một ngày nghiệp vụ (`Crowd:Uses:323:Racers`, không trùng khách của ngày đó), người dẫn đầu cuối ngày 200–800 triệu.
  - Tiền tăng theo phần ngày đã qua có trọng số khán giả (`BotAudience` của 323), dao động 3 % mỗi phút, tròn nghìn.
  - Đồng bộ, đọc tên từ bộ nhớ của `BauCuaLiveCrowd` (đọc lại mỗi 5 phút): hàm cắm của lõi không chờ DB.
  - 🔴 Số bịa chỉ có trong câu trả lời xếp hạng; không dòng DB, không chat, không lịch sử; người thật giữ đúng số của mình.
  - Công tắc `BauCua:Live:Bots:VirtualTopEnabled` (chỉ khi bàn ảo bật); compose bật cùng `Crowd__Uses__323__Racers__Size: "20"`.

## 5. Lệnh

| code | Xử | Trả |
|---|---|---|
| 200 | `bets` phải là mảng ≥ 1 dòng `{type ∈ 6 con, amount nguyên 1..2^53−1}`; `gameId` có mặt mà khác `bc_77784` ⇒ bỏ qua. Hợp lệ ⇒ `BetAsync(323, PlayerId, LoginId, dòng)` | xem dưới |
| 201 | tip (§4.4, D2) | dòng `DEALER_TIPS` ở chat + 102; từ chối ⇒ 1 |
| 211 | BL5 | 106 `{code, bets:[…]}` (HOP-DONG §3.6) |
| 216 | T1 | 114 `{code, data:[…]}` |
| khác | — | không gì (không ném: ném = đóng 1011) |

Trả lời 200 (HUONG-DAN §2.4) — chỉ sau COMMIT, client bỏ qua khung 1 (đúng hành vi gốc: không hiện gì):

| Kết cục | Khung |
|---|---|
| khung hỏng | 1 "Cược không hợp lệ"; không gì tới bàn cược |
| `NoRound` | 1 "Hết thời gian đặt cược" |
| `Taken` / `AlreadyTaken` | 103 `{bets: Stakes}` (tổng của người chơi mỗi cửa) + 102 nếu có `Balance` |
| `Refused` | 1, lời theo lý do (`InsufficientFunds` "Số dư của bạn không đủ", `OverGateLimit` "Cược tối đa 500M/cửa", …) |
| `Busy` | 1 "Hệ thống bận, vui lòng thử lại" |
| `MayBeTaken` | không gì; bật "đọc lại vị thế": lần kể sau đọc `StandingAsync` và gửi 103 nếu khác điều đã kể |

## 6. Vào giữa ván, vào lại, ván hoàn

- Vào giữa ván / vào lại (client nối lại sau 10 s im lặng hoặc khi hiện tab, mỗi lần một vé mới): 100 mang `userBets` = vị thế của người
  chơi trên R nếu R là ván đang kể và chưa hoàn, rồi 101 đúng pha và giây còn lại. Không gửi lại 104 của ván đã kể trước khi socket mở.
- Ván ta bị hoàn (không kết quả trong 10 phút, kết quả ghi trước giờ khoá, kết quả không đọc được, `live-void`): không có khung nào của
  client cho việc này — không gửi 104; ô cược ván đó xoá khi ván kế mở (TM:110); số dư hiện đúng qua khung 310 của socket sảnh
  (`NetworkStandaloneBrigde.ts:201-203`) và lần refresh-money kế. Nếu D có kết quả mà ván ta hoàn (kết quả trước giờ khoá), bàn vẫn hiện
  `showResults` của Dealer — đúng điều video cho thấy.

## 7. Nối client (vá **#35**, lead cấp 2026-11-12; nhánh `live-baucua/client` từ `origin/main` repo client, worktree `H:\client-live-baucua`)

- **Vá đăng nhập (Q10 = B, khuôn Qilin `THIET-KE-QILIN.md` §4.2):** `C5BCLGameController.getLoginInfo` không gọi HTTP — đọc lại
  `localStorage.user_token` / `refresh_token` của sảnh vào `C5BCLGameInfo` (như `C5BCLGameInfo.init`, `r007/C5BCLGameInfo.ts:30-35`) rồi
  `getAgentLoginAccessToken()`. Không đổi tên hàm, thuộc tính prefab, sự kiện. Họ A không có mốc `tokenExpireTime`/`expireIn` (HUONG-DAN
  §2.6 chỉ cho họ B, C): mỗi lần nối lại tự xin vé.
- **endpoints.json** (chỉ khoá của bundle): `ID_DOMAIN_URL` = `/` (dùng cho `id?command=refreshToken`, `IdentityEndpoints.cs:71-73`),
  `SPORT_DOMAIN_URL` = `/gw/live/sport/`, `REFRESH_MONEY_API_URL` = `/api100/gameapi/public/user/refresh-money`, `RANKING_URL` =
  `/api100/gameapi/public/ranking?gameId=`. `WSURL`, `CHAT_WSURL`, `STREAM_TOKEN_API_URL` để `""` (get-bid `c5_config` thắng); `CONFIG_URL`,
  `VIDEO_APP_URL` để `""`.
- Build bằng `tools/build-web.ps1` (từ chối khi có CocosCreator khác chạy); ghi `VA-CLIENT.md`; không phát hành.
- **Video:** không làm (D8). Tới C3a.2 stream-token trả 404 ⇒ `success` không phải 1 ⇒ không nạp video, phần còn lại chạy.

## 8. Kiểm

| Lớp | Loại | Nội dung |
|---|---|---|
| `Games.BauCua.Tests` · `BauCuaLiveRulesTests` | thuần | **216 bộ ba có thứ tự × 6 cửa** so với lời giải độc lập (đếm mặt, bảng 0/2/3/4); mọi cửa có giá trị; dạng lạ ⇒ `null` (2 hay 4 con, tên lạ, chữ hoa, khoảng trắng, `-` thừa, rỗng, chuỗi dài); `Limits.AreSound`; chữ lịch sử |
| `Platform.GameHost.Tests` · `BauCuaLiveFramesTests` | thuần, vàng | bảng pha §4.1 (biên `t = 1 s` đúng giây, chưa có ván ta, ván cũ, kết quả), tên ô đúng từng ký tự của 100/101/103/104/106/114/1, `result` mảng ở 101 và chuỗi ở 104/100 |
| `Platform.GameHost.Tests` · `SocketGatewayTests.BauCuaLive.cs` | host thật + PG thật + `LiveFakeFeed`, **một host** | mở ⇒ 100 + 101; 200 hai cửa ⇒ 103 tổng + 102 số dư đúng từng xu; từ chối (dưới tối thiểu, thiếu tiền) ⇒ 1, sổ không đổi; tới giờ khoá ⇒ 101 `locked`; ván giả `chicken-chicken-crab` ⇒ 101 `showResults` mảng ⇒ 104 `win` đúng (Gà 3×, Cua 2×, cửa thua vắng) ⇒ số dư = trước − cược + về; socket thứ hai không cược ⇒ 104 `win:{}`; vào lại giữa ván ⇒ 100 `userBets`; `live-void` ⇒ không 104, hoàn đủ; 201 ⇒ 1, sổ không đổi; 211 ⇒ 106; 216 ⇒ 114; đối soát `Livestream*` sạch (`LedgerReconciler`, mẫu `LiveOperatorVoidTests`) |

| `Platform.GameHost.Tests` · `BauCuaLiveChatTests` | thuần + đồng hồ giả | kiểm tin (số dư, từ > 8, độ dài, nhịp), phát cho cả người gửi, lịch sử 50 dòng; bot: chỉ câu ≤ 8 ký tự mỗi từ, trần theo giờ, im khi phòng trống |
| (cùng host trên) | host thật + PG thật | chat: hai trang cùng phòng thấy tin của nhau; tip 10.000 ⇒ sổ cái ví −10.000, tài khoản nhà cái +10.000 đúng một giao dịch, hai trang thấy dòng `DEALER_TIPS`; tip quá số dư ⇒ 1, sổ không đổi |

Client C5 chỉ nói JSON ⇒ không có nhánh MessagePack. Chạy tuần tự, chỉ ba lớp này, đòi `Total > 0`. **Đột biến (≤ 8):** ba mặt trả 3× · nhận
chữ hoa · lệch cửa một · `betting` không xét `t` · 104 trước quyết toán · `result` 101 là chuỗi · 100 thiếu `tableId` · 103 gửi dòng thay
vì tổng.

## 9. Plan (mỗi bước một commit, ghi `NHAT-KY.md`)

1. **G1 luật** → `BauCuaLiveRules`, `BauCuaLiveAnimals`, dòng `LiveRulesCatalog` → verify: `BauCuaLiveRulesTests` xanh với `Total` ≥ 1 296
   ca vét cạn; đột biến "ba mặt 3×" và "nhận chữ hoa" ĐỎ rồi khôi phục (sha256 khớp).
2. **G2 khung + kể ván** → `BauCuaLiveFrames`, `BauCuaLiveGame`, `BauCuaLiveSeat`, dòng `LiveGameCatalog` → verify: `BauCuaLiveFramesTests` +
   `SocketGatewayTests.BauCuaLive` xanh trên PG `C:\pg-test:55433`; số dư sau ván so bằng `SELECT` sổ cái; đối soát 0 vi phạm; đột biến
   §8 còn lại ĐỎ.
   - **G2a xong (2026-11-13):** `BauCuaLiveFramesTests` 9/9, `SocketGatewayTests.BauCuaLive` 1/1 (host thật + PG thật, ~1 phút), đột biến
     5/5 ĐỎ. Dòng `LiveGameCatalog` (`services => BauCua.Live.BauCuaLiveHosting.AddBauCuaLive(services)`) thêm sau khi C0 của `live-core-3`
     (`eaf836a6`) cho bài host của lõi gỡ game các làn (`LiveLaneGames.WithoutTheLanesGames`); `BauCuaHostingTests.OfBauCua` loại `.Live`.
   - **G2d bàn ảo** (§4.5) → kế hoạch thuần + cộng vào khung → verify: bài thuần (cùng số ván ⇒ cùng kế hoạch; không phỉnh nào sau giờ khoá;
     tổng hiện = ta + ảo) + ca của bài host (sổ cái chỉ có tiền người thật); đột biến "khách ảo cược sau giờ khoá" ĐỎ.
   - **G2d xong (2026-11-13):** `BauCuaLiveVirtualTests` 4/4 + compose/đường cong (`CrowdComposeTests`, `BotAudienceTests`) xanh; đột biến
     "phỉnh sau giờ khoá" ĐỎ. Bài host chạy với bàn ảo tắt (cấu hình thử không bật) nên số tiền thật giữ đúng từng xu.
   - **G2b chat + bot chat** (sau khi lõi có C1) → phòng của lõi (`BauCuaLiveHosting.ChatRoom`), `BauCuaLiveBotChatter`, công tắc
     `ChatEnabled` trong compose → verify: `BauCuaLiveChatTests` + ca chat của bài host xanh; đột biến "phòng nhận từ > 8 ký tự" và "bot
     nói câu có từ > 8 ký tự" ĐỎ. ("Không phát lại cho người gửi" giờ là việc của lõi — bài của lõi giữ.)
   - **G2c tip** (sau khi lõi có C2) → lệnh 201, 114 thật → verify: ca tip của bài host (số dư so bằng `SELECT` sổ cái, dòng `DEALER_TIPS`
     tới cả phòng, quà lạ và thiếu tiền không động gì, 114 có người tip); đối soát của lõi sạch; đột biến "nhận số tiền không phải quà"
     ĐỎ. ("Báo tip trước COMMIT" là việc của lõi: làn chỉ gửi 102 với số dư lõi trả sau COMMIT.)
   - **G2b + G2c xong (2026-11-13, trên `live-core-3`):** `BauCuaLiveChatTests` 9/9, `SocketGatewayTests.BauCuaLive` 1/1 (chat, tip,
     114, đối soát gồm phép kiểm tip của lõi); đột biến 4/4 ĐỎ (tip mọi số tiền, từ dài 10, gọi cửa sau khoá, nói khi không ai mở trang).
3. **G3 client** — vá #35 đã viết (`86d087a3` trên `live-baucua/client`, chưa build) → vá đăng nhập + 4 khoá endpoints.json, build tái lập → verify: `git diff` của repo client chỉ chạm hai tệp; bản build
   mở trang Bầu Cua Live cục bộ tới 100 (bắt khung bằng CDP).
4. **G4 e2e client thật cục bộ** (`e2e/baucualive-local.mjs` + `baucualive-flow.mjs`, khuôn `keno-local.mjs`; ván giả bằng
   `live-fake-round` với `Live:Fake:Allowed`) → vào bàn, cược (chip, đặt lại, x2), khoá đúng lúc, kết quả, "+tiền thắng", số dư khớp sổ,
   vào lại giữa ván (bàn hiện cược của mình), ván hoàn (`live-void`) → verify: ảnh chụp + bảng khung đã bắt + `SELECT` sổ cái từng bước;
   viết `HUONG-DAN-THU-BAU-CUA-LIVE.md` cho chủ dự án thử trên prod sau khi lead mở công tắc.
   - **G3 + G4 xong (2026-11-13):** build tái lập 2.564 s, cây sạch, hiện vật có vá #35 (`VA-CLIENT.md`); client thật cục bộ 24/24
     (sảnh → 100 → cược hai cửa → chat → tip 10K → 114 → "Ngưng cược" trước giờ khoá của ta → kết quả "+70,000" → 106; số dư khớp
     sổ cái từng bước). Chưa đi bằng client thật: "đặt lại / x2", vào lại giữa ván, ván hoàn — bài host thật phủ vào lại và ván hoàn ở
     tầng giao thức. Lộ ra một lỗi gốc của hộp chat (vẽ lặp dòng): chủ dự án duyệt sửa, gộp vào vá #35 (client `f9200b69` + `5460f32b`,
     `VA-CLIENT.md`); luồng thêm bước đọc hộp chat theo màn hình — 25/25 trên bản build `5460f32b`.
5. **G5 bàn giao** → gộp `origin/main`, build cả solution, chạy lại ba lớp, đẩy `origin game/live-baucua`, nhắn lead.
   - **Xong 2026-11-13, lên prod trong đợt Live #1** (backend `030f1fb5`, client release `2cc518698b16e1ee`); công tắc 323 đóng chờ chủ thử.
6. **Vòng 2 — top ảo của xếp hạng** (§4.6; nhánh `game/live-baucua-2` từ `origin/main` `8c67bdf9`) → `BauCuaLiveVirtualTop`, công tắc,
   `Crowd__Uses__323__Racers__Size` → verify: `BauCuaLiveVirtualTopTests` + `CrowdComposeTests` (trên cây gộp tạm 323 + 305-2 `bf7a602a` + 306
   `c22a22d2`: xanh, tổng phần ghế + khách ≤ 0,5); cắm vào chỗ của lõi khi `live-core-7` có, rồi bài host đọc REST xếp hạng.
   - **Xong (2026-11-13):** cắm `IC5VirtualRacers` của `live-core-7` (`02453ae0`, `C5Ranking` trên game host): `BauCuaLiveVirtualTop`
     cài nó, đăng ký trong `AddBauCuaLive`. Bài host đọc `GET /api100/gameapi/public/ranking?gameId=323` trên host: người thắng thật của
     ngày (Bob +20.000; Alice ròng âm không có). Luồng client thật thêm bước bảng thắng (người chơi +40.000); bộ chạy cục bộ đưa đường
     ranking tới host như Caddy.

## 10. Quyết định của chủ dự án

**2026-11-13:** BL1 = A (chỉ 2×/3×/4×), BL2, BL3, BL4, BL5 theo đề xuất bên dưới. **Đổi so với đề xuất:** chat — không cần chat upstream,
chat của ta + bot chat ảo, lấy chat upstream chỉ khi nhẹ (§4.3: không nhẹ ⇒ không lấy); tip — có làm, tiền tip xử ở server ta, về túi nhà
cái (§4.4). Sau đó:

- **T1 — Xếp hạng tip (khung 114, nút "Top tip" trong popup xếp hạng, tiền tố "[TIP n]" ở chat): CÓ** — top 10 của ngày nghiệp vụ (giờ
  Việt Nam) từ tip thật, tài khoản thử không vào (chủ duyệt qua plan `live-core-3` của lõi, 2026-11-13; làn dùng `ReadTopTippersAsync`).
- **T2 — Bot "tip" ảo ở chat:** đề xuất **không**, đã làm theo đề xuất (chờ chủ đổi nếu muốn) — một dòng "đã tip" của bot là tiền không
  có thật, không có trong 114, dễ lẫn với tip thật; bot chỉ nói.

Đề xuất ban đầu (lưu lại):

- **BL1 — "Siêu thắng lớn".** Client (ảnh hướng dẫn) hứa: một số cửa mỗi ván được hệ số ngẫu nhiên 1:3–5 / 1:5–15 / 1:10–30; hệ số do
  upstream chọn và gửi trong khung 101 (`multipliers`). Gương ván của lõi chỉ lưu ba con (`chicken-crab-gourd`), không lưu hệ số.
  - **A (đề xuất cho v1):** chỉ trả 2×/3×/4× (D7); không bao giờ gửi `waiting` hay `multipliers`. Không cần lõi đổi. Người chơi đọc
    hướng dẫn vẫn thấy dòng "Siêu thắng lớn" mà không bao giờ gặp.
  - **B:** chép hệ số của Dealer — làm được: khung thật mang `multipliers` ở **cả hai** đường kết quả (104 và từng dòng `history` của
    100) nên một dạng `result_raw` duy nhất vẫn giữ được; hệ số lộ lúc Dealer khoá, sau giờ khoá của ta 3 s ⇒ không ai cược khi đã biết
    hệ số. Cần lõi đổi hợp đồng kết quả 323 (feed lưu hệ số, lead: phải qua lõi). Kèm câu phụ **BL1b** — `"crab:3":10` trả bao nhiêu:
    **11× gồm vốn** (đọc "1:10" là lãi 10, như "x2" = "1:1"; ảnh: "thắng tới 30 lần đặt") hay **10× gồm vốn** (huy hiệu client ghi "x10";
    họ Bầu Cua tính bội gồm vốn — ý phiên game-live). Không đo được: muốn biết phải cược thật ở upstream, không làm. Chủ chọn. RTP cao hơn
    92,13% của A (xu ảo).
  - C: hệ số của ta bằng RNG — trái D1 (kết quả từ Dealer), không đề xuất.
- **BL2 — Mức cược:** tối thiểu **10.000** (chip nhỏ nhất client hiện), bội 10.000, trần **500 tr/cửa** (client tự chặn và ghi "Cược tối
  đa 500M/cửa"), trần ván **3 tỷ** (6 × 500 tr). Phế 0.
- **BL3 — Đếm ngược tới giờ khoá của ta** (sớm hơn Dealer 3 s, `CloseMargin`): chữ "Ngưng cược" hiện đúng lúc ta khoá. Khác: đếm tới giờ
  Dealer ⇒ 3 s cuối bấm cược bị từ chối im lặng. Đề xuất: của ta.
- **BL4 — Số người ở bàn (icon người):** theo lõi `live-core-2` — số người của ta có cược trong ván (cả 7 bàn C5 cùng nghĩa). Chỉ báo để
  chủ biết: bàn vắng sẽ hiện 0 hoặc số rất nhỏ, khác ~1.200 của upstream.
- **BL5 — Lịch sử cược của mình (popup, khung 106):** đọc 30 ván gần nhất của người đó, kể cả ván đang chơi ("Chờ Kết Quả"), bằng
  `ReadPlayerRoundsAsync` của `live-core-2`; ván hoàn hiện tiền về = tiền cược. Đề xuất 30 (client không phân trang, mỗi ván tối đa 6 dòng).
- **BL6 — Tip:** theo D2, bấm quà không trừ xu, không hiện dòng chat, không báo lỗi (client không đọc khung lỗi). Chỉ xác nhận.

## 11. Cần ở lõi / lead (DỪNG ở đó, không tự thêm)

- **L1 — xong (`live-core-2` = `2cff2e6f`, đã ở `origin/main`, 2026-11-13):** `ILiveBetDesk.ReadPlayerRoundsAsync(323, người, skip,
  limit ≤ 100, inPlayToo: true)` — `SessionId`, `Status`, `FirstBetAt`, `Stakes` theo cửa, `Returned` (null khi đang chơi; ván hoàn =
  tiền cược), `ResultRaw` (chỉ khi quyết toán). Tiền về từng cửa: làn tính bằng luật của mình, tự khẳng định Σ = `Returned`. Nhánh làn gộp
  `origin/main` lúc bắt đầu G1.
- **L2** (chỉ khi BL1 = B): đổi hợp đồng kết quả ở lõi — feed lưu `multipliers` của 101, quyết toán theo nó (lead: phải qua lõi).
- **L3 — xong:** dạng `result_raw` trên prod (HOP-DONG §9): 632/632 ván đúng một dạng; không có `multipliers` trong cột `result`.
- **L4 — xong:** vá client **#35** (nhánh `live-baucua/client`, worktree `H:\client-live-baucua`).
- **C1 — xong (`live-core-3` = `a10a9a98`, 2026-11-13):** `LivestreamChatRoom` + `ILivestreamChat` (HUONG-DAN-VIET-GAME-LIVE §2.7).
  Yêu cầu gốc: **chỗ cắm phòng chat ở socket chat C5** (cho D3): hôm nay `C5ChatSocket` bỏ qua `room_id`, trả phòng rỗng, bỏ `FRONT_MESSAGE`.
  Cần: một phòng do làn đăng ký theo `room_id` (`bau_cua_77784`) nhận `FRONT_ROOM_DATA` / `FRONT_MESSAGE` kèm phiên của socket, và gửi
  được tới một socket hoặc mọi socket của phòng trên host; `room_id` không ai đăng ký ⇒ câm như nay (6 bàn kia không đổi). Lõi giữ vận
  chuyển, vé, `PONG`, xả. Lõi có thể làm phòng chung cho cả 7 bàn C5 (họ A, B, C cùng `FRONT_*`/`BACK_*`) — lõi chọn.
- **C2 — xong (`live-core-3`):** `ILiveBetDesk.TipAsync` + `ReadTopTippersAsync` (AK 74, RK 33, V385; §2.6). Yêu cầu gốc: **lệnh tip
  trên lớp tiền Live** (cho D2; chủ đã duyệt tiền tip về nhà cái): một giao dịch sổ cái mỗi tip, ví chính → một tài khoản
  nhà cái có tên (đề xuất tài khoản riêng cho tip — AK 74 dự phòng — để thấy được tiền tip; hoặc `HouseCapital`, lõi chọn), tham chiếu
  riêng (RK 33 dự phòng), khoá chống trùng host sinh mỗi khung và gửi lại cùng khoá khi đường truyền lỗi, trả lời sau COMMIT (nhận + số
  dư / từ chối có kiểu / bận / không rõ — như `LiveDeskAnswer`), đối soát và nén P7b của nó. Nếu T1 = có: thêm một hàm đọc top người tip
  của một game trong một ngày nghiệp vụ.
- Migration V366–V368 và dấu EF `20261113120000` **không dùng** (bảng chung của lõi đủ, trừ khi L1 cần hàm SQL mới — lõi viết).

## 12. Tệp dùng chung (chỉ THÊM)

`LiveRulesCatalog.cs` (1 dòng), `LiveGameCatalog.cs` (1 dòng), `deploy/compose.yml` (chỉ 4 khoá của 323: `BauCua__Live__Bots__Enabled`,
`…ChatEnabled`, `Crowd__Uses__323__Guests__*`), `BotAudience.cs` (1 dòng 323), `BauCuaHostingTests.cs` (loại `.Live`), `CLAUDE.md` (bảng
thuật ngữ), `docs/README.md`, `docs/NHAT-KY.md`, `docs/VA-CLIENT.md`; repo client: `build-templates/web-mobile/endpoints.json` (4 khoá của
bundle), `assets/c5-baucua-livestream/_restored_scripts/r000/C5BCLGameController.ts`. **Không** chạm: `C5BundleCatalog.cs`, `Program.cs`,
Dockerfile, `Platform.slnx`, migration, tệp lõi, tầng họ Bầu Cua (kho câu `BauCuaChatComposer` chỉ đọc).

## 13. Thuật ngữ mới (cho bảng cuối `CLAUDE.md`)

| Tiếng Việt | Trong mã |
|---|---|
| luật Bầu Cua Live / tên con trên dây C5 (`deer`…`shrimp`) ↔ con ↔ cửa lưu 1..6 | `BauCuaLiveRules` / `BauCuaLiveAnimals` |
| game Bầu Cua Live trên socket C5 / phần của nó trên một socket / khung dựng từ bàn host đọc | `BauCuaLiveGame` / `BauCuaLiveSeat` / `BauCuaLiveFrames` |
| phòng chat Bầu Cua Live (phòng của lõi) / bot chat ảo / nhịp nói / lời theo trang / có trang đang mở ở host / công tắc | `BauCuaLiveHosting.ChatRoom` / `BauCuaLiveBotChatter` / `BauCuaLiveChatPace` / `BauCuaLiveChatComposer` / `BauCuaLiveAudience` / `BauCuaLiveBotOptions` (`BauCua:Live:Bots:*`) |
| quà tip của trang (12 giá trị) | `BauCuaLiveWire.Gifts` (`BauCuaLiveSeat.GiftOf`) |
| top ảo của xếp hạng / một người đua / tên đua của ngày | `BauCuaLiveVirtualTop` (`StandingsAt`) / `BauCuaLiveRacer` / `BauCuaLiveCrowd.RacersOn` |
