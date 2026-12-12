# Hướng dẫn viết một game Live trên lõi Live

Ngày: 2026-11-13 · Trạng thái: 🟢 HIỆN HÀNH — cho 8 làn game của đợt Live (9 gid). Tệp ghi lõi cấp gì, làn viết gì và kiểm thế nào. Làn
cắt nhánh từ tag mới nhất (`live-core-2`: đọc người chơi, giờ mở ván Dealer, 200 kết quả, đăng ký người kể; `live-core-3`: tip tiền
thật, chat của ta).

## Mục lục

0. Trước khi bắt đầu
1. Lõi cấp gì (đừng viết lại)
2. Làn viết gì
3. Thử với Dealer giả
4. Kiểm
5. Ràng buộc
6. Tệp dùng chung một làn chạm
7. Tra nhanh 9 bàn
8. Bàn giao cho lead

## 0. Trước khi bắt đầu

- **Cắt nhánh từ tag mới nhất của lõi** (`git fetch --tags`, rồi `git switch -c game/<làn> live-core-3`); làn đã cắt từ tag cũ thì
  gộp `origin/main` (đã chứa tag mới). Không cắt từ nhánh của làn khác.
- **Đọc trước:**
  - `THIET-KE-LIVE.md`: §5 đường tiền, §6.1 vỏ Sunwin, §6.2 vỏ C5, §9 quyết định của chủ dự án.
  - `CLAUDE.md`: §2, ngoại lệ "bản Live" (lớp tiền chung; luật và khung dây ở thư mục bản trong họ); §3 đường tiền.
  - `TINH-NANG-CHO-PHEP.md`.
- **Làn KHÔNG viết đường tiền.**
  - Mọi cược đi qua `ILiveBetDesk`.
  - Mở, khoá, quyết toán, huỷ-hoàn là việc của người lái ván của lõi.
  - Làn không đụng bảng `game.live_*`, sổ cái hay ký quỹ.
- **Không sửa tệp của lõi:**
  - `Platform.Core/Live/**`, `Platform.Infrastructure/Games/Live/**`, `Platform.GameHost/Games/Live/**`, V353–V359.
  - Ngoại lệ: các dòng "mỗi game một dòng" ở §6.
  - Thiếu chỗ cắm thì báo lead để lõi thêm; không tự vá.

## 1. Lõi cấp gì (đừng viết lại)

| Mảnh | Ở đâu | Làm gì |
|---|---|---|
| Gương ván Dealer | `game.live_round` (worker ghi, `LiveRoundStore`) | mọi ván Dealer của 9 bàn; kết quả ghi một lần vào `result_raw` |
| Lớp tiền Live | `LiveBetStore` (`Platform.Infrastructure/Games/Live/Money`), V356–V358 | ván của ta trên ván Dealer, lô cược (một giao dịch), quyết toán, huỷ-hoàn; AK 73, RK 32 |
| Người lái ván | `LiveRoundDriver`, một cho mỗi game có luật (`LiveHosting.cs`) | mở ván ta khi Dealer mở; khoá sớm hơn Dealer 3 s; quyết toán theo kết quả; quá 10 phút không có kết quả ⇒ huỷ-hoàn |
| Bàn như host đọc | `LiveTables`, `ILiveBetDesk` (`Platform.GameHost/Games/Live/Shell`) | `TableOf`, `WaitForChangeAsync`, `BetAsync`, `StandingAsync`, `ReadPlayerRoundsAsync`; số người (`Players`, `PlayersByGate`); 200 kết quả Dealer gần nhất, không bao giờ đúng 100 (§2.2) |
| Đối soát, nén, lịch sử | `LedgerReconciler.Live.cs` (9 kiểm `Livestream*`), V357, `HistoryRounds.LiveAsync` | có sẵn; mã dòng và tên dịch vụ đã chốt (`HistoryWords.LiveCodeOf`, `ServiceOf`) |
| Vỏ Sunwin (305, 306) | zone `Livestream` chạy trên máy của zone Dual, `/ws/tx-live`, `/ws/xd-live`, get-bid `livestreamConfigs` | đăng nhập, ping, đá, xả, cả JSON lẫn MessagePack |
| Vỏ C5 (7 bàn) | `LiveEndpoints` (Api), `/ws/c5-live`, `/ws/c5-chat`, get-bid `c5_config` | vé agent, REST, socket game với nhịp tim, socket chat (phòng do làn đăng ký, §2.7; không ai đăng ký thì câm) |
| Tip | `ILiveBetDesk.TipAsync`, `ReadTopTippersAsync` (`LiveTipStore`, V385; AK 74, RK 33) | một giao dịch một tip, trả lời sau COMMIT; top người tip của ngày nghiệp vụ (§2.6) |
| Chat của ta | `ILivestreamChat` (`Platform.GameHost/Games/Live/Chat`), `game.live_chat` (V386) | phòng một game, luật của trang, kể trên mọi host, lịch sử 50 dòng, bot của làn (§2.7) |
| Công cụ | `LiveFakeFeed`, lệnh worker `live-fake-round`, `live-void` | ván Dealer giả cho bài kiểm và thử cục bộ; huỷ-hoàn của người vận hành |
| Công tắc | V356 | 9 công tắc ĐÓNG; lead mở khi chủ dự án duyệt |

## 2. Làn viết gì

### 2.1 Luật — `ILiveRules` (mọi làn)

- **Giao diện:** `Platform.Core/Live/ILiveRules.cs`. Đặt ở thư mục bản trong họ (bảng §7, cột "Thư mục bản").
- **Các thành phần:**
  - `Gates`: số cửa 1..999 như lớp tiền lưu. Làn ánh xạ tên trên dây (`BIG`, `chicken`, `banker`…) sang số và ngược lại.
  - `Limits` (`LiveStakeLimits`: `LeastBet`, `StakeUnit`, `MostPerGate`, `MostPerRound`). Phải `AreSound`, không thì mọi lô cược của game
    ném lỗi (`LiveBetAdmission.cs:102-105`); kiểm bằng một bài thuần.
  - `ExclusiveGates`: nhóm cửa một người không được cược lẫn trong một ván.
  - `Returns(resultRaw)`: mỗi cửa trả bao nhiêu phần vạn của tiền cược, **gồm cả vốn** (0 thua, 10 000 hoàn vốn, 19 500 thắng 0,95).
    - Mọi cửa trong `Gates` phải có giá trị.
    - **Trả `null` khi chuỗi không phải kết quả của game này**: ván đó được hoàn, không bao giờ trả tiền theo phỏng đoán.
  - `RakeBp`: 0 (chủ dự án chốt 2026-11-12).
  - `GateWords`, `ResultWords`: chữ cho lịch sử hồ sơ, tiếng Việt như game hiện.
- **Dạng `result_raw`:**
  - Là chuỗi upstream gửi, giữ nguyên văn; riêng Rồng Hổ chỉ lưu cửa thắng (`dragon`, `tiger`, `tie`, `suited_tie`; `C5Results.cs`).
  - Muốn biết dạng thật thì xin lead một câu đọc chỉ-đọc `game.live_round` trên prod; xử đúng những dạng đó.
- **Đăng ký:** MỘT dòng trong `LiveRulesCatalog` (`Platform.Infrastructure/Games/Live/Money/LiveRulesCatalog.cs`), theo thứ tự gid. Game
  chưa có dòng này thì không mở ván nào. Viết `[305] = new global::Games.TaiXiu.Live.TaiXiuLiveRules(),`: thiếu `global::` thì trong
  namespace của tệp đó `Games.TaiXiu` là `Platform.Infrastructure.Games.TaiXiu` (CS0234).
- **Thuần:** không I/O, không đồng hồ, không RNG; kết quả đến từ Dealer.

### 2.2 Trang Sunwin (305, 306) — một `IDualGame`

- **Cài `IDualGame`** (`Platform.GameHost/Games/Dual/IDualGame.cs:10-35`):
  - `GameId`;
  - `Plugins` = [`TaiXiuLivestreamPlugin`] cho 305, [`ShakeDiskLivestreamPlugin`] cho 306 (`LiveWire`);
  - `Commands`: các lệnh `cmd` kèm handler.
- **Đọc bàn:** `ILiveBetDesk.TableOf` / `WaitForChangeAsync`. Người kể của làn chờ phiên bản đổi rồi gửi khung ván mở, khoá, kết quả.
  - Khung bắt buộc theo client, vd. 1950 của Tài Xỉu phải có `coins`, `bs`, `b`, `htr` (`THIET-KE-LIVE.md` §6.1).
  - 🔴 `htr`: **≥ 101 dòng, hoặc < 100 — KHÔNG BAO GIỜ đúng 100.** Client đọc từ `d.length < 100 ? 0 : d.length - 101`
    (`TaiXiuLiveStreamController.ts:1199`): đúng 100 dòng là `d[-1]`, và 1950 chết. Lõi đã lo: `view.Results` giữ 200 (như upstream),
    gương ván non có đúng 100 thì đưa 99 (`LiveTables.ResultsKept`, `FatalResults`). Làn gửi đúng `view.Results`, không cắt bớt.
  - Giờ trên dây: `startTime` của ván = `view.Table.Dealer.OpensAt`; `htr[].st` = `LiveResult.OpensAt` — cả hai lấy từ upstream,
    `null` khi upstream không nói. `RecordedAt` là đồng hồ của ta: các dòng nạp cùng lúc từ một lịch sử có chung giá trị này.
  - `uC` = `view.Table.Players`; `bs[].uC` = `view.Table.PlayersByGate` (§2.5).
- **Tip, chat:** `1961` ⇒ `TipAsync` (§2.6); `1958`, `1959` ⇒ `ILivestreamChat` (§2.7) — khung là của làn.
- **Lõi lo:** đăng nhập `[1,"Livestream",…]`, từ chối `[2,true,R]`, ping, đá, xả, cả hai bộ mã hoá.
- **Đăng ký:** một dòng trong `LiveGameCatalog` (`Platform.GameHost/Games/Live/LiveGameCatalog.cs`), đăng ký game và người kể của nó:
  `services => services.AddSingleton<IDualGame, …Game>().AddHostedService<…Narrator>()`. Người kể là một `BackgroundService` do host
  quản vòng đời (dừng trước khi các dịch vụ nó dùng bị giải phóng), không phải vòng tự khởi ở lần 1950 đầu.
- **Mẫu:** `SocketGatewayTests.Live.cs` (`DeskGame`), một lệnh cược đi qua bàn cược.

### 2.3 Bàn C5 (320, 321, 322, 323, 324, 327, 329) — một `IC5LiveGame`

- **Giao diện** (`Platform.GameHost/Games/Live/C5/IC5LiveGame.cs`):
  - `GameId`;
  - `WireGameId` = `gameId` trong URL socket của trang, đúng từng ký tự (bảng §7);
  - `Seat(socket)` ⇒ `IC5LiveSeat`, phần của game trên một socket;
  - `MessageBudget` (tuỳ chọn, live-core-13): trang được gửi bao nhiêu tin. Mặc định `C5MessageBudget.Default` = 20 tin tức thì, rồi
    +1 mỗi 250 ms. Trang mà một cú bấm tốn hơn một tin thì làn đặt riêng, vd. Roulette 435
    (`public C5MessageBudget MessageBudget { get; } = new(60, TimeSpan.FromMilliseconds(100));`): mỗi phỉnh là 200 cược + 216
    TOP_TIP sau mỗi 101; làn đo lại trên client thật. Ngân sách vô lý (0 tin, khoảng 0) ⇒ host không khởi động.
  - Vượt ngân sách ⇒ socket GIỮ LẠI tin (đọc chờ tin kế), KHÔNG đóng, KHÔNG bỏ: tin tới trễ, đúng thứ tự; cược tới sau giờ khoá bị từ
    chối và được báo như thường. Trang spam chỉ làm chậm chính nó.
- **`TellAsync(view, heartbeat)`:**
  - Không phải nhịp tim ⇒ kể phần đã đổi từ lần trước. Lần gọi đầu là lúc mở trang: gửi khung khởi đầu (100 INITIAL…).
  - Nhịp tim (không gửi gì trong 1 s) ⇒ **BẮT BUỘC** gửi khung "bàn lúc này". Mỗi họ tự đóng socket im lặng: họ C sau 3 s, họ B khoảng
    6 s, họ A sau 10 s.
- **`HandleAsync(code, json)`:** lệnh của trang (200 cược, 201 tip, 211/218 lịch sử, 216 top tip…). `gameId` trong lệnh do seat tự xét: họ
  không luôn gửi đúng `gameId` của URL.
  - 201 ⇒ `TipAsync` (§2.6); 216 ⇒ 114 từ `ReadTopTippersAsync` (họ B cần nó để mở chat).
- **Gửi khung:** `socket.Send(JsonNode)`. Danh tính lấy từ `socket.PlayerId`, `LoginId`, `Session`.
  - Seat được gọi trên một vòng, mỗi lần một lời gọi.
  - Seat ném lỗi ⇒ socket đóng 1011.
- **Lõi lo:**
  - vé agent (đọc trước nâng cấp);
  - `{"code":400,"user":"Anonymous"}` cho vé chết hoặc login kết thúc;
  - xả 1012;
  - socket chat: cả phòng chat khi làn đăng ký phòng (§2.7).
- **Đăng ký:** một dòng trong `LiveGameCatalog` — `services => services.AddSingleton<IC5LiveGame, …Game>()` — CÙNG luật trong
  `LiveRulesCatalog`. Thiếu luật thì host không khởi động. Socket C5 tự kể theo nhịp tim, nên game C5 thường không cần người kể riêng.
- **Mẫu:** `SocketGatewayTests.C5Live.cs` (`EchoGame`).

### 2.4 Trả lời một lệnh cược (cả hai vỏ)

Gọi `ILiveBetDesk.BetAsync(gid, người chơi, login, các dòng (cửa, tiền))` ⇒ `LiveDeskAnswer`:

- `NoRound`: không có ván ta đang nhận cược (lần đọc gần nhất). Nói "chưa mở / đã khoá" bằng lời của game.
- `Placement.Answer` mang `Fate`:
  - `Taken` hoặc `AlreadyTaken`;
  - `Refused`, kèm `Refusal`: `RoundClosed`, `SessionEnded`, `Malformed`, `UnknownGate`, `BelowLeast`, `NotAUnit`, `OverGateLimit`,
    `OverRoundLimit`, `ExclusiveGate`, `InsufficientFunds`.

  Kèm theo `Stakes` (tổng của người chơi trên từng cửa) và `Balance` (ví chính, đọc dưới khoá; có thể `null`).
- `Placement == Busy`: không được nhận (hàng đầy, hoặc không có gì được ghi).
- `Placement.MayBeTaken`: **KHÔNG AI BIẾT** cược có vào hay không.
  - Không bao giờ nói "thua" hay "bị từ chối". Bảo trang làm mới; lần kể bàn kế tiếp và refresh-money cho thấy sự thật (CLAUDE.md §3.2,
    quy tắc 10).
  - Không tự gửi lại một cược bằng yêu cầu mới.
- **Mã lệnh + hỏi số phận (live-core-12):** MỌI `LiveDeskAnswer` mang `RequestId` (Guid desk sinh — client live không đánh số lệnh). Trang
  nào tự hỏi trạng thái một lệnh (Volta 313: `GET /bet/getStatusByTicketId` mỗi 3 s) thì làn gọi
  `ILiveBetDesk.ReadRequestAsync(gid, người chơi, RoundId, RequestId)` ⇒ `LiveRequestFate`. `RoundId` và `RequestId` lấy từ CHÍNH
  `LiveDeskAnswer` (làn giữ chúng, vd. trong mã vé trả trang), người chơi từ phiên — KHÔNG BAO GIỜ từ thứ trang gửi lên:
  - `Taken`: lệnh có trong ván (vào trọn hoặc không vào gì).
  - `NotTaken`: CHẮC CHẮN không vào — không có dòng nào của lệnh ở đâu cả VÀ ván ta không còn `Open` (một câu lệnh, một ảnh chụp).
  - `Unknown`: ván còn mở (bộ ghi có thể còn gửi lại cùng khoá), ván không còn (P7b đã nén) hay không phải của game, hoặc dòng của lệnh
    nằm ở ván/người khác (hỏi sai) ⇒ trả "đang chờ", hỏi lại sau. KHÔNG BAO GIỜ nói "thất bại" ở `Unknown`. Lỗi đọc cũng không nói gì
    về lệnh: hỏi lại.
  - Làn chờ có hạn (token huỷ) mà hết hạn SAU khi lệnh đã giao cho bộ ghi ⇒ `BetAsync` ném `LiveBetCanceledException` (là
    `OperationCanceledException`, mang `RoundId` + `RequestId`): lệnh VẪN có thể vào — hỏi bằng hai mã đó.

### 2.5 Đọc người chơi (live-core-2)

- **Số người của ván đang chạy:** `view.Table.Players` (số người có cược trong ván ta mới nhất) và `view.Table.PlayersByGate` (số người
  trên từng cửa; một người cược hai cửa được tính ở cả hai). Chỉ người chơi của ta (Q9: v1 chưa có đám đông). Có sẵn trong câu đọc bàn
  mỗi 500 ms, không tốn thêm lời gọi.
- **Lịch sử cược trong game:** `ILiveBetDesk.ReadPlayerRoundsAsync(gid, người chơi, skip, limit, inPlayToo)` ⇒ `LivePlayerRounds`
  (`Count` + một trang `Rounds`).
  - Mới nhất trước, đi theo chỉ mục `ix_live_bet_player_player`.
  - `limit` tối đa `LiveBetStore.MostPlayerRoundsPerPage` (100). Làn chặn số client gửi trước khi gọi.
  - Chỉ vị thế CỦA CHÍNH người đó: không bao giờ đọc ván của người khác, dù đang chơi hay đã kết.
  - `inPlayToo: false` ⇒ chỉ ván đã kết (quyết toán hoặc hoàn). `true` ⇒ cả ván của người đó còn đang chơi (mở, đã khoá chờ kết quả, đang
    hoàn). `Count` đếm đúng tập mà trang được rút ra.
    - Bầu Cua Live hiện các ván này: `status` khác `WIN`/`LOSE` thì ô kết quả ghi "Chờ Kết Quả" (`C5BCLHistoryBetItemView_2.ts:130`).
    - Tài Xỉu Live thì không: lịch sử không có trạng thái đang chơi, ván chưa có `rs` hiện ô kết quả trống và "+0"
      (`TaiXiuLiveStreamBetHistoryItemView.ts:59-74`). Vì vậy 305 gọi với `false`.
  - Mỗi ván (`LivePlayerRound`):
    - `SessionId` (số ván Dealer), `Status`, `VoidReason`;
    - `FirstBetAt` (lô cược đầu của người đó), `EndedAt` (`null` khi đang chơi);
    - `Stakes` (Σ cược theo cửa), `Stake`;
    - `Returned` / `Rake` / `Net`: quyết toán ⇒ số đã trả; hoàn ⇒ tiền cược, phế 0; đang chơi ⇒ `null`;
    - `ResultRaw`: chỉ khi đã quyết toán.
  - **Ván đã nén P7b không còn:** ván kết quá 30 ngày (trừ ván mới nhất của mỗi game) bị xoá trọn — cược, vị thế, ván; chỉ còn thống kê
    ngày (report.*) và ván Dealer. Lịch sử và `Count` chỉ có các ván còn giữ.
- **Tiền về theo từng cửa: lõi không lưu và không tính.** Làn nào cần (vd. Bầu Cua 106) thì tính bằng luật của mình trên `ResultRaw`:
  - mỗi cửa: ⌊Σ cược cửa × phần vạn / 10 000⌋;
  - phế hiện là 0;
  - rồi tự khẳng định Σ các cửa = `Returned`.

  Quyết toán định giá từng dòng cược (`LiveSettlement`), nên tính trên tổng theo cửa chỉ khớp khi mỗi dòng nhân ra số chẵn. Điều đó đúng
  với các luật hiện có, vì tiền cược là bội của `StakeUnit`. Lệch thì chỉ hiện tổng, không bao giờ đoán.

### 2.6 Tip bằng tiền thật (live-core-3; cả hai vỏ)

Chủ dự án duyệt 2026-11-13: tip là tiền thật, từ ví chính người chơi về nhà cái.

- **Gọi** `ILiveBetDesk.TipAsync(gid, session, amount)` ⇒ `LiveTipAnswer`. Trước đó làn tự xét `amount` có phải một quà của trang:
  - C5 (7 bàn): 1K 5K 10K 20K 50K 100K 200K 500K 1M 5M 10M 20M (`code 201`, `amount`);
  - Sunwin (305, 306): 1K 5K 10K 50K 100K 500K 1M 10M, và nút "Tip Dealer 10k" ở sảnh (`1961 {m, sid}`).
- **Lõi làm:**
  - MỘT giao dịch sổ cái: ví chính −x, tài khoản tip (AK 74 `LiveTips`) +x, tham chiếu RK 33; cùng giao dịch ghi dòng `game.live_tip`
    và dòng tip của phòng chat (§2.7).
  - Kiểm dưới khoá: login còn sống, công tắc game mở, số dư đủ. Trần 20.000.000 một tip (phanh).
  - Khoá chống trùng sinh mỗi lời gọi; kết quả không rõ thì tự hỏi lại đúng lệnh đó tối đa 3 lần.
- **Trả lời** (`Fate`), chỉ sau COMMIT:
  - `Taken`: `Balance` = số dư ví chính sau tip.
  - `Refused` + `Refusal`: `InsufficientFunds`, `GameClosed`, `SessionEnded`, `Malformed` — không gì được ghi.
  - `Busy`: một tip khác của cùng người đang bay trên host, hoặc không có gì được ghi.
  - `Unknown`: **KHÔNG AI BIẾT** — không nói "thất bại", không tự tip lại; số dư thật hiện qua refresh-money / lần kể kế.
- **Khung:**
  - Sunwin: `1961 {m: amount, ba: Balance, dn: tên Dealer}` (`XocDiaLiveStreamController.ts` onXDLiveSendTip: "Bạn Đã Tip <dn> <m>").
    Tên Dealer lấy từ `view.Table.Dealer.DealerName`.
  - C5: 102 số dư cho người tip; dòng `DEALER_TIPS` ở chat do lõi tự kể cho cả phòng (§2.7). Từ chối: theo khuôn lỗi của họ.
- **Xếp hạng:** `ILiveBetDesk.ReadTopTippersAsync(gid, n ≤ 100)` ⇒ top người tip của ngày nghiệp vụ hôm nay (giờ Việt Nam), tài khoản thử
  không vào (chủ chốt).
  - Dùng cho C5 114 (`{code, data:[{displayName, amount}]}`, tối đa 10) và Sunwin 1960 `t: "TIP"`.
  - 🔴 Họ B (322 Sicbo, 324 Baccarat) chỉ mở chat sau khi socket game trả lệnh `216` bằng khung `114` có `data` là MẢNG
    (`C5SBL_GameController.ts:478`, `C5SBL_ChatController.ts:81-88`): làn của họ B phải trả 114, rỗng cũng được.

### 2.7 Chat của ta (live-core-3; cả hai vỏ)

Không chép chat upstream (chủ dự án 2026-11-13). Một phòng một game, ở `game.live_chat` (giữ 7 ngày), giống nhau trên mọi host.

- **Đăng ký phòng** trong dòng `LiveGameCatalog`:
  `services.AddSingleton(new LivestreamChatRoom(gid, c5RoomId, new LivestreamChatRules(leastBalance, mostLength, mostWordLength)))`.
  - `c5RoomId`: `room_id` của trang C5 (`bau_cua_77784`…); null cho Sunwin.
  - Luật là của client trang:

    | Họ | Số dư tối thiểu | Dài nhất | Từ dài nhất |
    |---|---|---|---|
    | A (321, 323, 329) | 20.000 | 60 / 100 / 128 | 8 |
    | B (322, 324) | 50.001 | 100 | — |
    | C (320 Rồng Hổ, 327 TXJP) | 10.000 (Rồng Hổ) / 20.001 (TXJP) | 100 / 150 | — |
    | Sunwin (305, 306) | 20.000 | — | — |

    Họ B chặn khi `gold <= 50.000` nên cần 50.001; TXJP chặn khi `<= 20.000` nên cần 20.001. Dài nhất là ô nhập của bundle; ô nào
    không có thì làn tự chọn. Nguồn: báo cáo đọc client 2026-11-13; làn dẫn `file:dòng` client của mình.
- **Lõi cố định:** cắt khoảng trắng; dòng rỗng bỏ (họ C gửi ""); 3 dòng rồi 1 dòng / 2 s mỗi người; số dư đọc từ sổ cái.
- **C5 — lõi lo hết:** socket `/ws/c5-chat` tìm phòng theo `room_id`.
  - `FRONT_ROOM_DATA` ⇒ `BACK_ROOM_DATA` (50 dòng gần nhất, cũ trước).
  - `FRONT_MESSAGE` ⇒ dòng kể cho MỌI socket của phòng, người gửi cũng nhận: không trang nào tự hiện dòng của mình.
  - Dòng thường đi trong `BACK_MESSAGE`; tip đi trong `BACK_USER_EVENT` `DEALER_TIPS` `"<tiền>-<nhãn>"` (vd. `10000-10K`) — họ B chỉ
    hiện tip ở khung này.
  - Lỗi `BACK_ERROR` (`INSUFFICIENT_BALANCE`, `MESSAGE_LENGTH_EXCEEDED`) chỉ người gửi nhận; họ C vẽ dòng trống nếu lỗi nằm trong
    `BACK_MESSAGE`.
  - `room_id` không ai đăng ký ⇒ câm như trước.
  - Phòng phải khớp: họ A/B đọc `chatRoomId` ở khung 100 của làn; họ C đọc khoá `chat_ws_room_name` trong CONFIG của bundle.
- **Sunwin — làn mang khung:** gọi `ILivestreamChat` từ lệnh của plugin mình.
  - `1958 {mgs}` ⇒ `SayAsync(gid, session, mgs)`; refusal ⇒ lời lỗi của game, null ⇒ đã nhận.
  - `1959` ⇒ `RecentAsync(gid)` ⇒ `{d: [{dn, mgs, t}]}`.
  - Dòng mới: `Listen(gid, listener)` ⇒ `1958 {dn, mgs, t}` cho các socket của mình. Tip: `t: "TIP"`, `dN` = tên Dealer, `tA` = tiền
    (`XDLiveStreamChatController.ts` onReceivedChat).
  - `1966 SUBCRIBE_CHAT`: không client nào gửi — `subcribeChatBox` chỉ có định nghĩa (`XDLiveStreamChatController.ts:185`,
    `TXLiveStreamChatController.ts:158`; làn 306 chỉ ra). Cả hai đọc lịch sử bằng `1959` khi đã đăng ký (`onSubcription`:
    `XocDiaLiveStreamController.ts:1240`, `TaiXiuLiveStreamController.ts:1246`); một `1966 {sC: 1}` server gửi thì trang đọc lại lịch sử
    (`XocDiaLiveStreamController.ts:1027`, `TaiXiuLiveStreamController.ts:688`).
- **Bot chat ảo (của làn):** `Tell(gid, tên, câu)` — kể cho các socket của host này, giữ trong bộ nhớ host (gộp vào lịch sử của
  host), không DB, không tiền. Tên và kho câu là của làn.
  - `Tell` KHÔNG xét luật phòng: bot của họ A (321, 323, 329) tự giữ mọi từ ≤ 8 ký tự và độ dài ≤ ô nhập. Trang bỏ CẢ dòng có từ dài
    hơn, kể cả dòng bot (`C5BCLChatController.ts:111, 184`). Làn 323 rút câu lại cho tới khi vừa.
- **Bài kiểm khung chat C5:** lõi mã hoá chữ có dấu thành `\uXXXX` (bộ mã hoá JSON mặc định). Client đọc đúng, nhưng bài so cả chuỗi
  JSON sẽ đỏ: so từng ô (làn 323 chỉ ra).

### 2.8 Cấu hình trang C5

- **Bundle đọc CONFIG_URL** (Xóc Đĩa 321, Xóc Đĩa JP 329, Sicbo 322, Baccarat 324, Rồng Hổ 320, Tài Xỉu JP 327):
  - Thêm MỘT dòng vào `C5BundleCatalog` (`Platform.Infrastructure/Games/Live/Shell/C5BundleCatalog.cs`):
    `new("<bundle>", urls => new JsonObject { ["<khoá như bundle đọc>"] = urls.GameSocket, … })`.
  - Tên khoá lấy từ hàm `parseConfig` của bundle (bảng §7, cột "Cấu hình").
  - `C5Urls` có `ApiDomain`, `SportDomain`, `RefreshMoney`, `Ranking`, `GameSocket`, `ChatSocket`, `StreamToken`, dựng từ
    `Platform:PublicOrigin`.
  - CONFIG phải là ASCII sau khi ghi; bộ mã hoá mặc định tự làm việc đó. Hai bundle trùng tên ⇒ host không khởi động.
- **endpoints.json:** `<bundle>.CONFIG_URL` = `/gw/live/c5/config/<bundle>`.
  - `__EP.url` trả nguyên chuỗi (`diem-cuoi.js:50-55`), nên đường tương đối dùng được cho XHR.
  - Đường socket thì chỉ lấy qua CONFIG hoặc get-bid: URL `wss://` tuyệt đối do lõi dựng. Đường ws tương đối tuỳ trình duyệt.
- **Bầu Cua (323)** đọc get-bid `c5_config` (lõi đã điền socket game, chat, vé video). `S_GAME_CONFIG` không có `api_domain` /
  `sport_domain`, nên làn điền trong endpoints.json:
  - `c5-baucua-livestream.ID_DOMAIN_URL` = `/`;
  - `.SPORT_DOMAIN_URL` = `/gw/live/sport/`;
  - `.REFRESH_MONEY_API_URL` = `/api100/gameapi/public/user/refresh-money`;
  - `.RANKING_URL` = `/api100/gameapi/public/ranking?gameId=`.
- **REST của lõi** (`THIET-KE-LIVE.md` §6.2 bước 2): get-token, refresh-money, ranking (rỗng, `code:0`), CONFIG. Hiện ranking luôn rỗng.

### 2.9 Vá client (Q10 = B)

- **Không gọi `loginAccessToken`.** Lấy thông tin đăng nhập của sảnh (localStorage `user_token`, `refresh_token`, chữ ký, thông tin đăng
  nhập), như Qilin đã làm (`THIET-KE-QILIN.md` §4.2).
- **Mốc hết hạn phải ≥ hạn vé** (tối đa 12 h, theo login):
  - Họ B dùng `tokenExpireTime` (mốc ms): qua mốc là xin vé lại (`C5SBL_GameController.ts:286, 759`).
  - Họ C dùng `expireIn` (mốc ms): qua mốc là đóng game (`C5_RHLViewController.ts:554-560`).
  - Đặt sai ⇒ trang tự thoát hoặc xin vé liên tục.
- **Sicbo 322:** URL refresh-money và ranking dựng bằng `sub_api_domain + <tên miền cắt từ api_domain> + đường`
  (`C5SBL_Define.ts:212-238`). Với tên miền của ta phần cắt ra hỏng, nên phải vá để trỏ thẳng `C5Urls.RefreshMoney` / `C5Urls.Ranking`.
- **Baccarat 324 KHÁC:** dựng URL thẳng từ `sub_api_domain` (không cắt từ api_domain), nên phần cắt không hỏng (theo làn 324). Đừng mặc
  định vá như Sicbo — làn 324 kiểm trang của mình và chỉ vá khi thực sự cần. Mỗi game họ B tự xét cách dựng URL của bản mình.
- **Số vá** do lead cấp; ghi `VA-CLIENT.md`; build lại theo quy trình tái lập được (CLAUDE.md §7).

### 2.10 Video — của lõi (C3a.2, `THIET-KE-LIVE.md` §6.3)

- Làn KHÔNG làm gì cho video: không vé, không mint, không `auth-stream` / `stream-token`, không khoá video (`*_video_app_url`,
  `*_video_web_url`) trong CONFIG.
- Lõi giữ vé cả 9 game (broker ở worker, tắt tới khi lead bật `LIVE_VIDEO_ENABLED`), trả qua `auth-stream` (305/306) và `stream-token`
  (C5) kèm trang player của operator, chỉ khi công tắc game mở.
- Vá client #38 (`7dabbaeb`) sửa các hàm dựng URL video và iframe của 9 trang. Vá client của làn đừng chạm các hàm đó
  (`GameConfigManager.getTaiXiuVideoURL*` / `getXocDiaVideoURL*`, `loadAutoSoundVideo` / `loadNoSoundVideo` / `authenLiveStream` của hai
  controller Sunwin; `getLiveStreamToken`, `loadAutoSoundVideo`, `getWebViewUrl` / `get*VideoURL` / `getVideoStreamURL`,
  `playLiveStreamVideo` của các bundle C5) — có việc thì báo lõi.
- **Bundle C5 mới (Đợt Live 2: 328, 435):** vá #38 không gồm chúng. Làn chép ĐÚNG mục #9 của #38 (bàn 324) vào vá client của mình:
  `loadAutoSoundVideo(token, data.url)` ⇒ `getWebViewUrl(…, livePage)` giữ nguyên query (cả `groupID`), và
  `allow="autoplay; fullscreen; encrypted-media"` gán TRƯỚC `url`. Đây là chép một khuôn đã duyệt, không phải thiết kế video mới. Backend
  không đổi: broker mint vé cho mọi bàn trong `C5GameOptions.All`, nên vé có khi dòng `C5GameOptions` của làn có. Kiểm bằng
  `e2e/live-video-csp.mjs`.

### 2.11 Hũ Sunwin (live-core-4; 305, 306)

Lõi chia TRỌN hũ Sunwin của ván cho người ở cửa nổ của bàn ta — người thật (trả bằng xu, nhà cái nạp đúng số) và khách bàn ảo đã hiện (chỉ
hiện) — trước quyết toán ván (`THIET-KE-LIVE.md` §5.14). Làn cắm ba thứ:
- **Luật nổ — chỉ nói CỬA NÀO (live-core-8):** lõi chỉ coi là nổ khi chính Sunwin nói nổ (`is_jackpot` của 1956); luật làn không bao giờ quyết
  CÓ nổ hay không. 13/11: 306 coi 4 mặt trùng là nổ bất kể kết quả, Sunwin chỉ nổ khi cửa của mặt đó thắng (`THIET-KE-LIVE.md` §5.17). Luật vẫn
  nên đúng (đối soát so luật với lần nổ): rỗng khi cửa của mặt thua. Luật lệch với lời Sunwin, chiều nào cũng vậy, hiện thành THÔNG BÁO
  đối soát (live-core-9: "narrower than Sunwin's" / "wider than Sunwin's", chủ thể là Dealer #) — gặp thì sửa luật theo bằng chứng đó.
- **Luật nổ:** lớp luật của bản cài thêm `ILiveJackpotRules.PoppedGates(resultRaw, jackpotRaw)` ⇒ các cửa nổ (gate của `ILiveRules.Gates`),
  rỗng khi không nổ, null khi chuỗi không phải của game. 305: minislot "X,X" + bàn "XXX" cùng X ⇒ hai cửa (Tài/Xỉu theo tổng + Chẵn/Lẻ);
  306: bốn viên slot trùng mặt ⇒ một cửa theo mặt. Thuần, test hết mọi kết quả. Không cài ⇒ game không có hũ.
- **Cược khách lúc khoá:** đăng ký `ILiveShownStakes` trong dòng catalog của làn (`LiveGameCatalog`). `AtClose(sessionId)` trả các dòng
  (id khách ≥ 0, tên đã hiện, cửa, tiền) đúng như bàn đã hiện tới giờ khoá, hoặc `null` khi host này không biết (người kể tụt lại, vừa khởi
  động) ⇒ lần nổ của ván đó không trả gì (Q-J6). Gọi TRONG giao dịch khoá: chỉ đọc bộ nhớ, không I/O, không chờ, không khoá dài.
- **Khung:** số hũ cho 1950/1955 từ `LiveDealerRound.JackpotAmount`; lần nổ của ván cho 1956 (`wm` của 305, `wM` của 306: phần của chính người
  nhận, đọc `LiveJackpotStore.ReadPopAsync(gid, Dealer #)` — `Shares` có `Wallet`, `PersonId`, `Won`); lịch sử 1963
  (`ReadPopsAsync(gid, bỏ qua, 5, 25)` + tổng). Số dư trên 1956 đọc SAU khi người lái quyết toán: phần hũ đã nằm trong ví từ trước đó.
- **Thử:** `LiveFakeFeed.OpenAsync(gid, sid, bet, new LiveFakeJackpot(amount, "3,3"), ct)` rồi `RevealAsync(gid, sid, raw, jackpot, ct)`.
- Làn KHÔNG viết tiền hũ, KHÔNG đụng `game.live_jackpot_*`, không tự xét phanh.

### 2.12 Nhãn hũ sảnh, cược của một ván, top thắng ngày (live-core-6; mọi làn)

- **Nhãn hũ ở icon sảnh** (`/api100/gameapi/public/jackpot/all`, client đọc MỘT lần lúc khởi động): lõi tự thêm cho 305 và 306 một mục
  `{gameId, gameName = gid, betting 0, balance}` — `balance` = số hũ Sunwin (1955) của ván Dealer mới nhất có số. Không có mục khi công tắc game
  đóng, hay feed chưa ghi số nào (không bao giờ gửi 0). Làn không làm gì.
- **Cược của một ván** (305: 1965 `{sid, st, rs, htr}`): `ILiveBetDesk.ReadRoundBetsAsync(gid, Dealer #, giới hạn ≤ 1.000)` ⇒ `LiveRoundBets`
  (ván ta, trạng thái, các lệnh theo thứ tự nhận, `More` khi còn). Mỗi `LiveRoundBet` là một dòng `game.live_bet` (một request × một cửa):
  `PlayerId`, `DisplayName`, `Gate`, `Amount`, `PlacedAt`. `null` khi ta không có ván trên số đó HOẶC ván còn nhận cược (chỉ hiện ai cược gì
  khi đã hết cược; client 305 cũng chỉ vẽ khi có `rs`). Mọi người chơi, kể cả tài khoản thử (đây là cược của ván, không phải bảng xếp hạng).
  Trên dây chỉ đưa tên hiện; cược khách ảo làn tự trộn.
- **Top thắng của ngày** (305: 1960 `t: "BET"`): `ILiveBetDesk.ReadTopWinnersAsync(gid, số dòng ≤ 100)` ⇒ `LiveWinner(PlayerId, DisplayName,
  Amount)` của ngày nghiệp vụ hôm nay (Asia/Ho_Chi_Minh): Σ(tiền về − tiền cược) các ván ĐÃ QUYẾT TOÁN trong ngày + suất hũ vào ví của các ván
  đó; chỉ người dương, nhiều nhất trước; bỏ tài khoản thử và đám đông (như top tip). Làn trộn tên ảo, người thật giữ đúng số thật.
- **Lịch sử hũ = nổ thật Sunwin** (live-core-7; 305, 306; `THIET-KE-LIVE.md` §5.15): `LiveJackpotStore.ReadSunwinPopsAsync(gid, bỏ qua, số,
  suất mỗi lần)` ⇒ `LiveSunwinPops(Total, Pops)`, mới trước. Mỗi `LiveSunwinPop`: `SessionId`, `PoppedAt` (lúc DB ghi kết quả), `OpensAt`
  (`bet_open_at` của Dealer, có thể null), `Jackpot` (null ⇒ không bịa), `ResultRaw`, `JackpotRaw`, `Gates` (theo luật của bạn), `Ours`
  (phần chia của bàn ta, hoặc null ⇒ làn dựng khách ảo tất định). Lõi ghi mọi lần luật của bạn nói nổ, kể cả khi bàn ta không ai cược.
- **Bảng "Xếp hạng" thắng của trang C5** (live-core-7; `THIET-KE-LIVE.md` §5.16): lõi phục vụ `ranking?gameId=` ở game host (người thật + người
  đua ảo, 10 dòng, thân mọi họ đọc được). Làn muốn có người đua ảo: đăng ký MỘT `IC5VirtualRacers` (GameId, `RacersOf(ngày nghiệp vụ, bây giờ)`
  ⇒ `C5Racer(tên, tiền)`, thuần, nhanh) trong dòng `LiveGameCatalog` của mình; lõi trộn, xếp, cắt. Trang chỉ gọi tới khi khoá ranking trong
  `endpoints.json` của bundle trỏ về ta (hôm nay chỉ Bầu Cua; Sicbo cần vá mã). Bộ chạy e2e cục bộ của làn: đường này phải tới HOST
  (Caddy làm thế), không tới Api.

### 2.13 Hệ số lightning của bàn C5 (live-core-11; chỉ bàn có hệ số — hiện 435)

- Bật: `HasLightning: true` trên dòng `C5GameOptions` của làn (không kèm `Jackpot`: bàn có hệ số không có hũ). Lõi coi MỌI trạng thái
  101 khác `betting` là "Dealer đã khoá" (trạng thái chưa biết cũng vậy: đóng). Trước khi bật, soát trên bản bắt rằng bàn không có
  trạng thái nào khác `betting` TRONG lúc nhận cược — có thì báo lõi (bàn sẽ không nhận cược được, không mất tiền).
- Soát trên bản bắt: dòng lịch sử 100 có `multipliers` không, và mấy khung 101 mang kết quả. 435: có, hai khung (`result`,
  `starting`). 328: KHÔNG, một khung ⇒ nếu bật thì mất khung đó là ván huỷ-hoàn theo VoidAfter — 328 KHÔNG bật (chủ chốt Q2 18/11:
  "Siêu thắng lớn" không trả, không hiện; kết quả từ 104 + lịch sử 100 như bàn không hệ số, luật bỏ qua phần lightning trong chuỗi).
- Lõi giữ khoá (`locked_at`) và hệ số; kết quả ghi là `<kết quả>|<hệ số>` từ khung mang CẢ kết quả lẫn hệ số (101 `result`/`starting`,
  lịch sử 100) — `THIET-KE-LIVE.md` §4.3. Khung 104 của bàn có hệ số không được dùng.
- Luật (`ILiveRules.Returns`): đọc bằng `Platform.Core.Live.LiveLightning.TryRead(resultRaw, out result, out entries)` (tách theo dấu `|`
  CUỐI: kết quả của làn được phép tự có `|`); `false` ⇒ trả `null` (lõi huỷ-hoàn). Giới hạn nghiệp vụ (khoá nào, hệ số bao nhiêu, ≤ 10.000)
  là của luật.
- Kể: `LiveDealerRound.LockedAt` / `Lightning` (null tới lúc khoá; hệ số có thể đổi tới lúc có kết quả) cho pha `waiting`/`starting`;
  lịch sử tách hệ số khỏi `LiveResult.ResultRaw`.
- Lõi đã chặn: không mở ván ta và không nhận cược khi ván Dealer đã khoá. Làn KHÔNG tự chặn thêm, KHÔNG ghi `result_raw` theo dạng khác.

### 2.14 Chẩn đoán kết quả không đọc được (live-core-12; tuỳ chọn, mọi làn)

- Lớp luật của làn có thể cài thêm `Platform.Core.Live.ILiveResultDiagnosis` (`LiveResultProblem? Diagnose(string resultRaw)`), như
  `ILiveJackpotRules`: lõi lấy qua `LiveRulesCatalog`, không cần dòng mới.
- `LiveResultProblem(Code, Words, Detail)`: `Code` ổn định, ASCII (vd. `lightning-missing`) — trang admin sau này gộp theo nó; `Words`
  là lời tiếng Việt cho trang admin; `Detail` là phần chuỗi không đọc được.
- Khi lõi đóng băng ván vì kết quả không đọc được (`LiveVoidReason.UnreadableResult`), người lái ghi MỘT dòng log cảnh báo kèm `Code` và
  `Detail`, SAU khi đóng băng đã COMMIT; chẩn đoán ném lỗi thì ghi lỗi, ván vẫn đóng băng và hoàn. Không có bảng mới: `void_reason` +
  `result_raw` nguyên văn + `live_round_conflict` đã đủ để trang admin gọi lại `Diagnose`.
- Thuần: không I/O, không đồng hồ, không ném trên chuỗi lạ — gọi đúng tên nó. 9 game cũ chưa cần; 328, 435, Volta nên cài.

### 2.15 Đường riêng của làn (live-core-12; làn không nói Dual cũng không nói C5 — Volta)

- Làn cài `ILiveRoutes` (`Platform.GameHost.Games.Live`): `void Map(WebApplication app)`, rồi đăng ký trong dòng `LiveGameCatalog` của
  mình: `services.AddSingleton<ILiveRoutes, VoltaRoutes>()`. Lõi gắn MỌI `ILiveRoutes` một lần, sau các đường C5
  (`LiveRoutes.MapLiveRoutes` trong Program.cs) — làn KHÔNG sửa Program.cs. Một lớp đăng ký hai lần ⇒ host không khởi động.
- Đường trang mở từ ngoài (REST, socket) đi dưới giới hạn theo địa chỉ của trang live:
  `.RequireRateLimiting(LiveRoutes.AddressPolicy)`, như C5.
- Caddy phải chuyển các đường đó tới gamehost: làn LIỆT KÊ ĐỦ đường trong bàn giao (vd. `/volta/*`, `/volta-s/*`, `/ws/volta*`,
  `/ws/sport`) để lead sửa Caddyfile; làn không sửa.
- get-bid: `sport_domain` = `…/gw/live/sport/` (get-token vé agent của lõi, live-core-12) — Volta ghép `+ "?command=get-token"`
  (VoltaConfig.ts:70, JVoltaConfig.ts:71), như mọi trang C5.

## 3. Thử với Dealer giả

- **Trong bài kiểm:** `LiveFakeFeed` (`Platform.Infrastructure/Games/Live/LiveFakeFeed.cs`).
  - Các lời gọi: `NextSessionId()`, `OpenAsync(gid, phiên, thời gian cược)`, `RevealAsync(gid, phiên, raw)`, `PlayAsync`.
  - Số phiên giả ≥ 9·10¹⁵, không bao giờ trùng số của upstream.
- **Thử cục bộ:** `live-fake-round <gid> --result <raw> [--bet-seconds 1-600] [--reveal-after 0-600] [--lightning k=v,…]` (lệnh worker).
  - `--lightning` (bàn có hệ số, live-core-11): Dealer nêu hệ số lúc hết giờ cược, kết quả ghi `<raw>|<hệ số>`; nhập thứ tự nào cũng được
    (lõi tự chuẩn hoá), vd. `--lightning straight:5=200,straight:15=40`. Trong bài kiểm: `LiveFakeFeed.LockAsync` /
    `RevealWithLightningAsync` / `PlayAsync(…, lightning)`.
  - Chỉ chạy khi `Live:Fake:Allowed=true` VÀ `Live:Enabled` tắt; compose không bao giờ đặt hai giá trị này (có bài canh).
- **Huỷ-hoàn của người vận hành:** `live-void --round <id> --by <tên> --note <lý do>` — trên VPS chỉ lead chạy.

## 4. Kiểm

- **Luật:** bài thuần mọi cửa × mọi dạng kết quả, kể cả dạng lạ ⇒ `null`. Đột biến ở `Returns`, vì đây là mã tiền.
- **Khung:** bài vàng cho từng khung; tên ô đúng từng ký tự, dẫn `file:dòng` của client (CLAUDE.md §2).
- **Đầu–cuối:** host thật + PG thật + `LiveFakeFeed`: mở → cược → khoá → kết quả → quyết toán.
  - Số dư đúng từng xu; sau đó đối soát `Livestream*` sạch (mẫu: `LiveOperatorVoidTests` gọi `LedgerReconciler`).
  - Sunwin: chạy cả JSON lẫn MessagePack.
  - Chạy `ConnectionStrings__PlatformTest` trên DB test, không bao giờ InMemory hay SQLite.
- **Chi phí:**
  - Chỉ chạy lớp của làn, tuần tự; không chạy trọn bộ.
  - Chạy một lớp, đứng trong `backend/` (ngoài đó không thấy `global.json`, chạy 0 bài):
    `dotnet test --project tests/<Dự án> --filter-class "<tên lớp đầy đủ>"`, hoặc chạy thẳng DLL đã build:
    `dotnet tests/<Dự án>/bin/Debug/net10.0/<Dự án>.dll -class "<tên lớp đầy đủ>"`. Dạng `dotnet test … -- -class …` chạy 0 bài (exit 5).
  - `-class` cùng `-method` của xUnit v3 là phép VÀ; luôn đòi `Total > 0`.
  - Đột biến chỉ cho mã tiền mới.

## 5. Ràng buộc

- 🔴 **Vé nằm trong query** ⇒ không ai log URL đầy đủ, không log vé hay token (`THIET-KE-LIVE.md` §6.2).
- **Công tắc:** đóng; làn không mở, không thêm công tắc.
- **Migration:** lõi dùng V353–V359 và V385–V386 (live-core-3). Làn cần bảng thì xin lead số. Thường không cần: tiền, ván, lịch sử,
  tip, chat đã có.
- **Tên:** họ / bản theo CLAUDE.md §2 (ngoại lệ bản Live).
- **Mã:** không static mang trạng thái; I/O luôn `async`; thời gian qua `TimeProvider`.

## 6. Tệp dùng chung một làn chạm

Mỗi game MỘT dòng:

- `LiveRulesCatalog.cs` — luật.
- `LiveGameCatalog.cs` — game, Sunwin hoặc C5, kèm người kể và phòng chat (`LivestreamChatRoom`) nếu có; làn có đường riêng thêm `ILiveRoutes` (§2.15).
  - Dòng chỉ đăng ký kiểu của chính game, không đăng ký dịch vụ dùng chung. Bài host của lõi đặt game giả trên gid của các làn, nên gỡ
    đúng những gì các dòng thêm trước (`LiveLaneGames.WithoutTheLanesGames`): hai game cùng wire id (C5) hay cùng gid (Dual) thì host
    không khởi động.
  - Bài host của làn chạy host thật có dòng của làn, không đặt thêm game giả trên gid của mình.
- `C5BundleCatalog.cs` — CONFIG, cho bundle đọc CONFIG_URL.
- `docs/THUAT-NGU.md` — bảng thuật ngữ.
- Repo client: endpoints.json của bundle, các bản vá.

Tệp nào khác cũng phải báo lead.

**Lõi giữ, làn KHÔNG sửa — danh sách các game Live** (live-core-10, Đợt Live 2): 4 CHECK của DB (V450: `ck_live_round_game`,
`ck_live_bet_round_game`, `ck_live_tip_game`, `ck_live_video_token_game`), `LiveBettingOptions.LiveGames` (GameHost: chỉ gid có ở
đây mới có driver và bàn) và `LiveFakeFeed.Games` (Dealer giả) đã có 313, 325, 328, 435. Bài canh `LiveGameListTests` (Ledger) +
`LiveGamesTests` (GameHost) đòi chúng khớp nhau. Game Live mới sau này: lõi thêm một lần, không phải làn.

## 7. Tra nhanh 9 bàn

| gid | Bàn | Bundle | `gameId` URL | tableId | Họ | Phòng chat | Cấu hình | Thư mục bản |
|---|---|---|---|---|---|---|---|---|
| 305 | Tài Xỉu Live | `tai_xiu_livestream` | — (plugin `TaiXiuLivestreamPlugin`) | — | Sunwin | — | get-bid `livestreamConfigs` | `Games.TaiXiu/Live` |
| 306 | Xóc Đĩa Live | `xocdia_livestream` | — (plugin `ShakeDiskLivestreamPlugin`) | — | Sunwin | — | get-bid `livestreamConfigs` | `Games.XocDia/Live` |
| 320 | Rồng Hổ | `c5-rongho-livestream` | `dt_314` | 314 | C | `dragontiger_314` | CONFIG_URL (`C5_RHLInitor.ts:92-105`) | `Games.RongHo/Live` |
| 321 | Xóc Đĩa | `c5-xocdialivestream` | `xd_77786` | 77786 | A | `xocdia_77786` | CONFIG_URL (`C5XDLGameController.ts:77-85`) | `Games.XocDia/C5Live` |
| 322 | Sicbo | `c5-sicbo-livestream` | `sb_77783` | 77783 | B | `sicbo_77783` | CONFIG_URL (`C5SBL_Initor.ts:48-57`) | `Games.Sicbo/Live` |
| 323 | Bầu Cua | `c5-baucua-livestream` | `bc_77784` | 77784 | A | `bau_cua_77784` | get-bid `c5_config` + endpoints.json (`C5BCLGameController.ts:66-84`) | `Games.BauCua/Live` |
| 324 | Baccarat | `c5_baccaratlivestream` | `bacca_77778` | 77778 | B | `baccarat_77778` | CONFIG_URL (`C5_Initor.ts:48-59`) | `Games.Baccarat/Live` |
| 327 | Tài Xỉu JP | `c5_taixiujackpot` | `sb_77782` | 77782 | C | `sicbo_77782` | CONFIG_URL (`C5TXJP_Initor.ts:92-104`) | `Games.TaiXiu/C5Jackpot` |
| 328 | Baccarat Long Bảo | `c5_baccaratlongbao` | `bacca_77779` | 77779 | B | `baccarat_77779` | CONFIG_URL (`C5_Initor2.ts:48-60`, khoá `c5_bacclivelongbao_*`) | `Games.Baccarat/LongBao` |
| 329 | Xóc Đĩa JP | `c5-xocdiajackpot` | `xd_77785` | 77785 | A | `xocdia_77785` | CONFIG_URL (`C5XDLJPGameController.ts:79-85`) | `Games.XocDia/C5Jackpot` |

**Họ C5 khác nhau ở đâu** (`THIET-KE-LIVE.md` §6.2):

| Họ | Socket game im lặng thì đóng sau | Chat | Vé hết | Ghi chú |
|---|---|---|---|---|
| A | 10 s; tự xin vé mới khi nối lại | nối lại sau 60 s im lặng; lõi gửi `PONG` mỗi 30 s | bỏ qua khung 400 | khung 100/101/102/103/104/106/110/114 |
| B | khoảng 6 s; nối lại cùng URL | không có đồng hồ | khung 400 ⇒ xin vé mới | lỗi 406; Sicbo trả lịch sử bằng 116 (trùng `SESSION_EXPIRED`) |
| C | 3 s | **phải luôn mở**, không thì nối lại cả hai socket mỗi 5 s | khung 400 ⇒ đóng game | khung theo `code` của họ |

## 8. Bàn giao cho lead

Mỗi bước của làn:

1. Ghi `docs/NHAT-KY.md`.
2. Commit bằng tiếng Anh.
3. Gộp `origin/main`.
4. Build cả solution.
5. Chạy các lớp test của làn.
6. Push nhánh của làn (không bao giờ push lên main).
7. Báo lead:
   - commit, test, đột biến;
   - tệp dùng chung đã chạm;
   - số vá client;
   - tên `.env` mới (thường là không có).
