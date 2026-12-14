# Thiết kế — BACCARAT LONG BẢO (gid 328) trên lõi Live

Ngày: 2026-11-18 · Trạng thái: 🟢 HIỆN HÀNH — G0, **chờ chủ dự án duyệt §10**: luật, kể ván, bàn ảo, vá client, kiểm của bản Long Bảo họ Baccarat
(trang C5 `c5_baccaratlongbao`, bàn 77779); hợp đồng dây: `HOP-DONG-BACCARAT-LONG-BAO.md`. Lõi: `HUONG-DAN-VIET-GAME-LIVE.md`, `THIET-KE-LIVE.md`.
Khuôn chép: Baccarat Live 324 (`THIET-KE-BACCARAT-LIVE.md`).

## Mục lục
0. Tóm tắt · 1. Phạm vi và điều đã chốt · 2. Kiến trúc và tệp · 3. Luật · 4. Kể ván · 5. Lệnh · 6. Vào giữa ván, vào lại, ván hoàn ·
7. Bàn ảo, chat, tip, xếp hạng, cài đặt bot · 8. Nối client · 9. Kiểm và plan · 10. Câu hỏi cho chủ dự án · 11. Cần ở lõi / lead / game-live ·
12. Tệp dùng chung · 13. Thuật ngữ mới

## 0. Tóm tắt

- Làn **không viết đường tiền**: cược qua `ILiveBetDesk`, mở/khoá/quyết toán/hoàn là người lái của lõi (AK 73 / RK 32), tip qua `TipAsync`
  (AK 74 / RK 33). Không AK/RK mới, không đụng `ledger.*`, nén, công tắc.
- Làn viết: (1) `BaccaratLongBaoRules : ILiveRules` — đọc `result_raw` nguyên văn upstream `<lá Con>|<lá Cái>|<mục>-…`, **dựng lại ván bằng
  luật thuần họ Baccarat** (`Coup`, `ThirdCardRule`), tính 9 cửa (Long Bảo, đôi bất kỳ, đôi hoàn hảo) từ lá, **đòi tập mục upstream khớp đúng**;
  lệch ⇒ `null` (lõi huỷ-hoàn); trả theo bảng gốc, **không lightning**; (2) `BaccaratLongBaoGame : IC5LiveGame` (`bacca_77779`) — khung
  100/101/103/104/106/114/406 thuần từ `LiveTableView`; (3) CONFIG bundle (`entries_ratio` từ luật — mặc định của bundle sai); (4) bàn ảo + chat bot +
  tip ảo + top ảo chuẩn C5, núm trong cài đặt bot (một migration); (5) vá client #52; (6) kiểm thuần vét cạn + bài host PG thật + e2e client thật.
- Đã kiểm cách hiểu luật trên **57 ván thật** (bộ kiểm Python độc lập): 57/57 khớp bảng rút và tập mục (`HOP-DONG` §9).

## 1. Phạm vi và điều đã chốt

| # | Đã chốt | Nguồn |
|---|---|---|
| D1 | Lớp tiền Live chung; kết quả Dealer; không RNG, không người lái ván, không cần gạt kết quả; phế 0 | prompt làn; THIET-KE-LIVE §1, §9 |
| D2 | Tip là tiền thật, về nhà cái, qua `TipAsync` | THIET-KE-LIVE §5.13 |
| D3 | Chat của ta (phòng `baccarat_77779`), không chép chat upstream; chat bot + tip ảo chỉ trên chat (0 dòng `game.live_chat`, 0 `game.live_tip`, 0 bút toán) | chuẩn 3 vòng góp ý (prompt) |
| D4 | Không hũ (bundle không có, upstream 404) | `HOP-DONG` §10 |
| D5 | Đăng nhập bằng phiên sảnh (không `loginAccessToken`) | Q10 = B của lõi |
| D6 | Người / số người / tổng cược trên bàn = người ta + khách bàn ảo (chỉ hiển thị); không số upstream | chuẩn C5 (prompt) |
| D7 | Núm bot trong DB (bản cài đặt mới bằng migration), compose chỉ công tắc chính | `THIET-KE-QUAN-LY-BOT.md` §16 |
| D8 | Video là của lõi (vé, trang player, công tắc); làn chỉ thêm bản ghi `C5GameOptions` 328 | HUONG-DAN §2.10; prompt |
| D9 | Chat C5 cần số dư ≥ 50.001 | `LivestreamChatRules.LeastBalance` của C5 |

## 2. Kiến trúc và tệp

| Tầng | Tệp (mới) | Nội dung |
|---|---|---|
| Luật thuần | `backend/src/Games.Baccarat/LongBao/BaccaratLongBaoGates.cs` | `BaccaratLongBaoGate` (9 cửa, lưu 1..9) ↔ tên dây; chữ |
| | `…/Games.Baccarat/LongBao/BaccaratLongBaoResult.cs` | đọc `result_raw` ⇒ `Coup` + kết cục 9 cửa; khớp tập mục upstream hay không |
| | `…/Games.Baccarat/LongBao/BaccaratLongBaoRules.cs` | `ILiveRules` của 328, bảng trả, giới hạn |
| Host (thuần) | `backend/src/Platform.GameHost/Games/Baccarat/LongBao/BaccaratLongBaoFrames.cs` | cảnh + mọi khung |
| Host | `…/LongBao/BaccaratLongBaoGame.cs`, `…Seat.cs`, `…Wire.cs`, `…Hosting.cs` | `IC5LiveGame` (328, `bacca_77779`), seat (200/201/211/216), tên dây, đăng ký |
| | `…/LongBao/BaccaratLongBaoVirtualTable.cs`, `…Crowd.cs`, `…Chat.cs`, `…VirtualTop.cs` | bàn ảo, tên đám đông, bot chat + tip ảo, người đua |
| CONFIG | `backend/src/Platform.Infrastructure/Games/Baccarat/LongBao/BaccaratLongBaoConfig.cs` | khoá CONFIG cho `C5BundleCatalog` |
| Migration | `…/Persistence/Sql/V453_baccarat_longbao_bot_settings.sql` + EF `20261119110000_BaccaratLongBaoBotSettings` | bản cài đặt bot mới có dòng 328 (§7.5) |
| Đăng ký | `LiveRulesCatalog` `[328] = new global::Games.Baccarat.LongBao.BaccaratLongBaoRules(),` · `LiveGameCatalog` `services => Baccarat.LongBao.BaccaratLongBaoHosting.AddBaccaratLongBao(services),` · `C5BundleCatalog` `new("c5_baccaratlongbao", Baccarat.LongBao.BaccaratLongBaoConfig.Keys),` · `C5GameOptions.All` bản ghi 328 | mỗi chỗ MỘT dòng |

- Phụ thuộc: `Games.Baccarat` chỉ `Platform.Core` (đã có); không dự án mới ⇒ không đụng `Platform.slnx`, `Dockerfile`.
- **Dùng lại 324 (Q12, đề xuất A):** 324 đang chạy prod và gắn chặt 5 cửa + dạng `W-P-…` + hũ ⇒ host 328 **chép-sửa** từ 324 vào `LongBao`.
  Dùng **bằng tham chiếu** các phần thuần, không gắn bản: `Card`, `Coup`, `ThirdCardRule`, `Winner` (họ); `BaccaratLiveResult.CardText` / `SuitCode`
  (ghi lá `sXvY`); `BaccaratLiveFrames.GateReturns` / `LastRoundOf` / `TipRanking`; `BaccaratLiveSeat.RefusalWords` / `TipRefusalWords` / `Busy`;
  `BaccaratLiveWire.Gifts`; kho câu chung của `BaccaratLiveChatComposer` (vu vơ theo buổi, dealer em/chị + tên, tip, biểu cảm, đọc cầu). Hai thay
  đổi NHỎ, cộng thêm, trong tệp 324 (chạy lại lớp test 324 phải xanh): `BaccaratLiveResult.TryReadCard` (công khai bộ đọc lá đang `private`) và
  `BaccaratLiveChatComposer.BoardOf(IReadOnlyList<Coup>)` (bản cũ nhận chuỗi 324 gọi lại nó).

## 3. Luật — `BaccaratLongBaoRules`

### 3.1 Cửa

`GameId` 328. `Gates` 1..9 — năm cửa đầu trùng số `Games.Baccarat.Gate` của họ:

| Lưu | `BaccaratLongBaoGate` | Dây (DEF:73-83) | Chữ |
|---|---|---|---|
| 1 | `Player` | `player` | Con |
| 2 | `Banker` | `banker` | Cái |
| 3 | `Tie` | `tie` | Hoà |
| 4 | `PlayerPair` | `player_pair` | Con Đôi |
| 5 | `BankerPair` | `banker_pair` | Cái Đôi |
| 6 | `EitherPair` | `either_pair` | Đôi Bất Kỳ |
| 7 | `PerfectPair` | `perfect_pair` | Đôi Hoàn Hảo |
| 8 | `PlayerDragon` | `player_dragon` | Con Long Bảo |
| 9 | `BankerDragon` | `banker_dragon` | Cái Long Bảo |

### 3.2 Đọc `result_raw` (`BaccaratLongBaoResult.TryRead`) — thiếu một điều ⇒ `null`

1. Đúng ba phần tách `|`.
2. Mỗi bên 2–3 lá `sXvY` nối `-` (`X ∈ 1..4`, `Y ∈ 1..13`, không số 0 đầu, không ký tự lạ — bộ đọc lá dùng chung với 324).
3. Bảng rút đúng (`Coup` không ném): lá thứ 3 có ⇔ luật rút.
4. Phần mục: các mục nối `-`, mỗi mục ĐÚNG `<cửa>:<loại>:<số>` (`<số>` thập phân dương — đọc để kiểm dạng, **không dùng**: lightning đã nhân vào).
   Cửa thuộc 9 tên; không mục trùng.
5. **Tập (cửa, loại) == tập dựng từ lá** (§3.3), và **mục đầu là bên thắng** (`player` / `banker` / `tie`, loại rỗng) — client lấy bên thắng từ
   mục đầu (`HOP-DONG` §9), mục khác đứng đầu thì cầu vẽ sai ⇒ không nhận.
6. Loại cho phép: rỗng (Con, Cái, Hoà, Con Đôi, Cái Đôi, Đôi Bất Kỳ); `1_pair` (Đôi Hoàn Hảo một bên); `2_pairs` (Đôi Hoàn Hảo hai bên, số
   trả 200); `natural_win`, `dragon_4` … `dragon_9` (Long
   Bảo); `natural_tie` (Hoà tự nhiên: **cả hai** Long Bảo, `tie::9-player_dragon:natural_tie:1-banker_dragon:natural_tie:1` — bản bắt 2026-11-18,
   6/6 ván). Đôi Hoàn Hảo hai bên: mẫu thật 2026-12-14 (phiên 276920, lead chung đọc chỉ-đọc trên prod), nhận từ đó; trước đó hoàn theo Q3
   (12 ván từ 19/11, đều đã hoàn đúng, không sửa tiền): `s3v13-s3v13-s1v4|s3v8-s3v8|banker::1.95-banker_pair::12-either_pair::6-player_pair::12-perfect_pair:2_pairs:200`. Thứ tự mục của upstream ở ván này
   (`banker_pair`, `either_pair`, `player_pair`) khác thứ tự ta viết — bộ đọc so TẬP, không so thứ tự.

### 3.3 Kết cục từ lá (định nghĩa, đã khớp 57/57 ván thật)

- Bên thắng theo điểm; **thắng tự nhiên** = bên thắng có 8–9 trên hai lá (ván kết thúc hai lá mỗi bên); **Hoà tự nhiên** = hai bên cùng điểm và là
  tự nhiên.
- Đôi = hai lá đầu cùng HẠNG (như 324, `Coup.PlayerPair`); Đôi Bất Kỳ = bên nào cũng được; Đôi Hoàn Hảo = hai lá đầu cùng hạng VÀ cùng chất
  (bộ 8 bộ bài), đếm số bên (1 hoặc 2).
- Long Bảo của bên thắng: thắng tự nhiên ⇒ `natural_win`; không tự nhiên và cách N ≥ 4 ⇒ `dragon_N`; cách < 4 ⇒ không mục. Long Bảo bên thua: không mục.

### 3.4 `Returns` (phần vạn, gồm vốn) — Q1

| Cửa | Thắng khi | Trả | Hoà |
|---|---|---|---|
| Con / Cái | bên đó thắng | 20 000 / 19 500 | 10 000 (hoàn) |
| Hoà | hai bên bằng điểm | 90 000 | — |
| Con Đôi / Cái Đôi | đôi bên đó | 120 000 | theo cờ |
| Đôi Bất Kỳ | có đôi bất kỳ bên nào | 60 000 | theo cờ |
| Đôi Hoàn Hảo | 1 bên / 2 bên | 250 000 / 2 000 000 | theo cờ |
| Con / Cái Long Bảo | bên đó thắng tự nhiên ⇒ 20 000; không tự nhiên cách 4/5/6/7/8/9 ⇒ 20 000 / 30 000 / 50 000 / 70 000 / **110 000** / 310 000 | | Hoà tự nhiên ⇒ 10 000 (hoàn); Hoà thường ⇒ 0 |

Thua: 0. Mọi cửa luôn có giá trị (lõi đòi). Số in đậm (cách 8) chưa thấy ở upstream — chuẩn Dragon Bonus phổ biến, mọi mức khác đã trùng (Q1).
**Không trả lightning** (`multipliers`, "Siêu thắng lớn" — Q2): số trong chuỗi kết quả không bao giờ quyết tiền.

### 3.5 Chẩn đoán ván lỗi (chủ dự án, Q3 2026-11-18)

Ván Dealer mà luật không đọc được ⇒ lõi huỷ-hoàn 100 % (`void_reason = 3` `UnreadableResult` trên `game.live_bet_round`); chuỗi upstream nằm mãi ở
`game.live_round.result_raw` (nén P7b xoá ván ta sau 30 ngày, không xoá ván Dealer). Vì vậy **không cần lưu thêm**: luật có hàm thuần
`BaccaratLongBaoRules.Diagnose(resultRaw)` trả **loại sự cố** (mã ổn định, lời Việt, chi tiết) — tất định, nên trang admin sau này gọi lại trên chuỗi đã
lưu, hôm nay hay một năm sau đều ra cùng câu. `Returns` = null ⇔ `Diagnose` có sự cố (một bộ đọc, hai đầu ra; bài kiểm khẳng định).

| Mã | Loại | Nghĩa cho admin | Ví dụ chi tiết |
|---|---|---|---|
| `malformed` | Dạng hỏng | chuỗi không đúng khuôn (thiếu phần, lá sai dạng, mục sai dạng) — feed hay upstream gửi rác | "phần lá Cái: `s5v3` không phải lá" |
| `impossible_deal` | Bài không thể chia | lá thứ 3 có/không trái luật rút — Dealer chia sai hoặc upstream ghi sai lá | "Con 5 điểm phải rút lá thứ 3" |
| `winner_disagrees` | Bên thắng sai | upstream nói một bên thắng, lá nói bên khác | "lá: Cái 7–5; upstream: player" |
| `entries_disagree` | Cửa phụ sai | tập mục lệch lá (thiếu / thừa đôi, Long Bảo, đôi hoàn hảo) | "thiếu `banker_dragon:dragon_6`; thừa `either_pair`" |
| `unknown_form` | Dạng chưa biết | tên cửa / loại upstream mới dùng mà luật chưa có (vd Đôi Hoàn Hảo hai bên trước mẫu 2026-12-14) — ván không lỗi, cần thêm dạng vào luật | "loại lạ `perfect_pair:2_pair`" |
| `main_not_first` | Thứ tự lạ | mục bên thắng không đứng đầu (client sẽ vẽ cầu sai) | "mục đầu: `player_pair`" |

- Các sự cố KHÔNG nằm trong chuỗi là của lõi và đã có mã: Dealer không ra kết quả trong 10 phút (`NoResultInTime`), kết quả ghi trước giờ khoá của ta
  (`ResultBeforeClose`), người vận hành huỷ (`Operator`), Dealer gửi hai kết quả khác nhau cho một ván (`game.live_round_conflict`).
- **Lõi đã có (live-core-12, origin/main `77315ed7`, `HUONG-DAN-VIET-GAME-LIVE.md` §2.14):** `BaccaratLongBaoRules` cài
  `Platform.Core.Live.ILiveResultDiagnosis` (tường minh, ánh xạ đúng mã / lời / chi tiết sang `LiveResultProblem`). Khi lõi đóng băng ván ta vì kết quả
  không đọc được (`UnreadableResult`), người lái ghi MỘT dòng cảnh báo kèm mã + chi tiết SAU COMMIT (không vé, không tên người); host 328 không còn
  dòng log riêng. Trang admin "Live › Ván có vấn đề" sau này gộp `void_reason` + xung đột + gọi lại `Diagnose` trên `result_raw` đã lưu. Hàm `static`
  `BaccaratLongBaoRules.Diagnose` (kiểu có `Kind`) giữ cho test và trang admin.

### 3.6 Phần còn lại

- `Limits` (Q4): `LeastBet` 10 000, `StakeUnit` 10 000 (phỉnh nhỏ nhất, CTL:220), `MostPerGate` 500 000 000 (client chặn, BB:131), `MostPerRound`
  4 500 000 000 (9 cửa × 500M, cùng cách tính của 324: 5 × 500M). `ExclusiveGates` rỗng (client không cấm cược hai bên). `RakeBp` 0.
- `ListedReturns`: năm cửa có nhãn chạy (Con 2, Cái 1.95, Hoà 9, hai đôi 12) ⇒ `entries_ratio` của CONFIG (§8.1) — nguồn duy nhất, bài vàng khẳng định
  khớp `Returns`.
- `GateWords`: chữ §3.1. `ResultWords`: các cửa thắng nối `", "` (vd `Cái, Cái Đôi, Đôi Bất Kỳ`, `Con, Con Long Bảo`); chuỗi không đọc được ⇒ nguyên văn.
- Thuần: không I/O, không đồng hồ, không RNG.

## 4. Kể ván (`BaccaratLongBaoFrames`, thuần, `TimeProvider` của host)

### 4.1 Pha client từ bàn host đọc (khuôn 324 §4.1)

D = ván Dealer mới nhất, R = ván ta mới nhất, `t = R.ClosesAt − now`.

| Bàn | `state` | `timer` | `playerCards` / `bankerCards` |
|---|---|---|---|
| R của D `Open`, `t ≥ 1 s` | `betting` | `⌊t⌋` | `""` / `""` |
| R của D còn lại; D chưa có kết quả | `locked` | vắng (như upstream) | `""` / `""` |
| D có kết quả đọc được | `result` (như upstream 328) | vắng | lá cuối, nguyên văn từ `result_raw` |
| D mới, chưa có R, còn mở được | ván trước nguyên trạng (`betting` ⇒ `locked`) | | |
| D mới, không mở được (vào muộn, công tắc đóng) | `locked` | vắng | `""` / `""` |
| D có kết quả KHÔNG đọc được | `locked` | vắng | `""` / `""` |

- `betting` chỉ khi còn ≥ 1 s, 101 ít nhất mỗi giây ⇒ đếm ngược về 0 ở **giờ khoá của ta** (Dealer − 3 s, Q7).
- Tên pha theo upstream 328 (`HOP-DONG` §3.0): client không có nhánh cho `result` ⇒ hoạt cảnh kết quả chỉ từ 104 (như upstream). Không gửi `waiting`
  (client như `locked`), `changingDealer`, `tableClosed`, 111 (gương ván không có tín hiệu — Q6).
- **Dọn bàn khi ván không có 104** (ván hoàn không kết quả, kết quả không đọc được): client chỉ dọn bàn ở `startGame` (sau `SHOW_RESULTS`), `timer` của ta
  không bao giờ tới 30 (`HOP-DONG` §4) ⇒ cược của mình ở ván hoàn sẽ đứng trên bàn sang ván kế. Seat gửi MỘT 101 `showResults` (`roundId` /
  `lastRoundId` như mọi khung — phép thử CTL:565-567 sai như upstream, không đọc `result`) trước `betting` kế cho socket chưa nhận 104 của ván trước.
- `roundId = "77779-<D#>"`, `lastRoundId = "77779-<số Dealer trước>"` mọi khung (`BaccaratLiveFrames.LastRoundOf`).
- `multipliers` luôn `{}` (Q2) ⇒ client không vẽ "X<hệ số>".

### 4.2 Khung

| Khi | Khung |
|---|---|
| Lần kể đầu | 100 `{code, tableId:"77779", user: DisplayName, roundNumber, roundId, state, chatRoomId:"baccarat_77779", history, players, userBets}` rồi 101 |
| Mỗi thay đổi và mỗi nhịp tim | 101 `{code, tableId, roundId, roundNumber, state, timer?, playerCards, bankerCards, dealerName, players, tableBets, multipliers:{}, result?, lastRoundId}` |
| D có kết quả đọc được và R của D đã kết (quyết toán / hoàn / không có R) | 104 `{code, tableId, roundId, result, cards:{player:[…], banker:[…]}, win:{…}, win_options:[…], multipliers:{}}` cho **mọi** socket, một lần mỗi (socket, D#); `win_options` dạng upstream (`banker`, `banker_pair`, `either_pair`, `perfect_pair:1_pair`, `banker_dragon:natural_win`, `player_dragon:dragon_6`); Hoà tự nhiên: `["tie","player_dragon:natural_tie","banker_dragon:natural_tie"]` như upstream (bản bắt 2026-11-18) — client hoàn hai ô Long Bảo khi chuỗi có `natural_tie`, trong ván Hoà không sáng ô Long Bảo (CTL:739-743) |

- `history` (Q5): **50 ván** đầu của `view.Results` mà luật đọc được, mới nhất trước; cầu dài thêm theo từng 104 trong phiên.
- `tableBets`, `players`: của ta (`Totals`, `Players`) + khách ảo (D6); `tableBets` luôn có.
- `dealerName` = `D.DealerName ?? ""`.
- 104 `win`: mỗi cửa ⇒ `⌊Σ cược cửa × Returns / 10 000⌋` (`GateReturns`, tự khẳng định Σ = `Returned`, lệch ⇒ `win:{}` + log); Hoà: Con/Cái = tiền hoàn,
  Hoà tự nhiên: hai Long Bảo = tiền hoàn.
- Trí nhớ seat (khuôn `BaccaratLiveSeat`): đã mở chưa; tổng của mình đã kể theo ván; ván đã kể 104; ván trước có 104 chưa.

## 5. Lệnh

| code | Xử | Trả |
|---|---|---|
| 200 | `bets[]` ⇒ (cửa, tiền); dòng lạ (cửa không biết, tiền không nguyên dương, > 2^53) ⇒ từ chối cả lệnh; `ILiveBetDesk.BetAsync` | `Taken`/`AlreadyTaken` ⇒ 103 `{bets: tổng của mình theo cửa}` · `Refused` ⇒ 406 lời Việt (`RefusalWords` của 324) · `NoRound` ⇒ 406 "Hết thời gian cược!" · `Busy` ⇒ 406 "Hệ thống bận, vui lòng thử lại" · `MayBeTaken` ⇒ không gì |
| 201 | `amount` ∈ 12 quà (`Gifts`) ⇒ `TipAsync` | `Taken` ⇒ không khung (dòng `DEALER_TIPS` của lõi làm trang refresh-money, CC:121-123) · `Refused` ⇒ 406 · `Unknown` ⇒ không gì |
| 211 | `ReadPlayerRoundsAsync(328, mình, 0, 20, inPlayToo:false)` (Q8) | 106: mỗi ván mỗi cửa một dòng liền nhau (≤ 9); `status` `WIN`/`LOSE`; `winAmount` gồm vốn; ván hoàn bỏ |
| 216 | `ReadTopTippersAsync(328, 10)` | 114 `{message:"Top tips", data:[…]}` — luôn mảng (không có thì chat không mở) |
| khác | bỏ qua | — |

`gameId` / `tableId` trong lệnh: không tin (200/201/211 không mang `gameId`; lõi định tuyến theo URL).

## 6. Vào giữa ván, vào lại, ván hoàn

- Vào giữa ván: 100 (`userBets` = tổng của mình trên R nếu R mở/khoá) + 101 ⇒ client vẽ cược của mình và đếm ngược còn lại; cầu từ `history`.
- Vào lại (im 6 s, chuyển tab): như vào giữa ván; 104 của ván đã kết trước khi vào không gửi lại.
- Ván hoàn (không kết quả 10 phút, kết quả trước giờ khoá, kết quả lệch luật, `live-void`): có kết quả đọc được ⇒ 104 `win:{}`; không ⇒ không 104,
  101 `showResults` một lần (§4.1); số dư hiện qua refresh-money.

## 7. Bàn ảo, chat, tip, xếp hạng, cài đặt bot

### 7.1 Bàn ảo (D6, Q10)
Khách đứng (không ghế, không ví, 0 dòng DB, 0 sổ cái), kế hoạch thuần theo số ván Dealer + id khách; phỉnh cộng vào `tableBets` / `players`, mọi phỉnh
trước 90 % thời gian cược của ta. Mỗi khách chọn MỘT bên chính (Con hoặc Cái), thường thêm Long Bảo cùng bên, đôi khi Hoà / đôi / đôi bất kỳ / đôi hoàn
hảo — hình theo bàn thật lúc bắt (Cái 33 %, Con 17 %, Cái Long Bảo 17 %, Con Long Bảo 10 %, Con Đôi 6 %, Hoà 5 %, Cái Đôi 5 %, Đôi Bất Kỳ 5 %, Đôi Hoàn
Hảo 2 % số tiền). 9/10 khách của ván cược (`bet_percent` 90). Tên: `CrowdTimeline` gid 328, đọc tên qua kho của họ (`BaccaratHistoryStore(…, 328)`).

### 7.2 Chat bot (khuôn 324 vòng 3–4 + nhịp chuẩn C5)
Khách nói ở phòng `baccarat_77779` (`ILivestreamChat.Tell`, RAM host; lõi giữ đuôi chat qua deploy cho mọi phòng Live). Gọi cửa vừa cược (kể cả Long
Bảo, đôi hoàn hảo), phản ứng sau 104, câu vu vơ theo buổi (`ILiveChatClock.NowPart()`, câu khuya chỉ ra ban khuya), **đọc cầu thật** từ `view.Results`
(bệt ≥ 4, vừa gãy, 1-1, Hoà dày, đôi vừa ra — `BoardOf` trên `Coup`), câu với dealer xưng em/chị + **tên người** của `dealerName` (không bao giờ chữ
"dealer"; "Dealer 05" ⇒ không tên), slang chủ duyệt, biểu tượng hiếm (`icon_permille`), **không rep nhau**, nhịp dồn quanh kết quả, chạy 24/7. Mọi câu
**≤ 49 ký tự** (client chặn người ≥ 50 — `HOP-DONG` §7).

### 7.3 Tip ảo
`ILivestreamChat.TellTip(328, tên, tiền)` (chỉ chat; dòng tip mang tên dealer như lõi làm), lượt 12–18 s, 1K 60 % · 5K 28 % · 10K 10 % · 20K/50K 2 %,
tràng cùng quà nhỏ 2–3 lần cách 0,5–2 s, trần riêng. Chốt: bài host đếm 0 dòng `game.live_chat` / `game.live_tip` / giao dịch RK 33 do khách ảo.

### 7.4 Xếp hạng
`IC5VirtualRacers` của 328 (20 tên đua một ngày, người dẫn 200–800 tr theo bản đầu ngày nghiệp vụ); lõi trộn người thật.

### 7.5 Cài đặt bot (`THIET-KE-QUAN-LY-BOT.md` §16)
- **V453** (EF `20261119110000`): MỘT bản mới — base = bản mới nhất; mọi dòng của bản đứng (chưa huỷ) + dòng 328 = **giá trị dòng 324 của V441**
  (`visible` true, ghế 0/20, khách 200/15, đường ngày của 324, người đua 20, `bet_percent` 90, `audience_peak` 100, chat 1.200 câu/giờ,
  `icon_permille` 20, nói khi không ai xem, 50 dòng cũ, tip 12 s / 24 mỗi phút, top 200–800 tr); `created_by` NULL, `effective_at = now() + 90 s`,
  không ghi số bản cứng. Chạy SQL có chữ ngoài ASCII bằng `psql -f`.
- `CrowdDay.SeedPeak`: thêm 328 (`=> 100`) — thiếu ⇒ host từ chối cả bản.
- Mã: `services.AddCrowdTimeline()`; núm đọc LÚC DÙNG qua `LiveBotKnobs` (`Shown`, `Chats`, `Talks`, `LinesPerMinute`, `TipEvery`, `TipsPerMinute`,
  `Emotes`, `BetChance`, `TopOn`, `DayShape`, `Leader`); log "không có tên đám đông" chỉ sau `uses.IsKnown`.
- Compose: chỉ `Baccarat__LongBao__Bots__Enabled` (khuôn `Baccarat__Live__Bots__Enabled`).
- `Bots.tsx`: `NAMES[328] = 'Baccarat Long Bảo'`, `LIVE` thêm 328.
- **Tên đám đông dời:** `CrowdNames` xếp chỗ theo gid ⇒ thêm 328 làm tên của 329 và mọi gid lớn hơn dời một lần (dần trong 20 phút) — bình thường, ghi
  khi bàn giao. Σ phần ghế + khách: +0,0108 (≤ 0,5).

## 8. Nối client

### 8.1 CONFIG (`BaccaratLongBaoConfig.Keys`, `GET /gw/live/c5/config/c5_baccaratlongbao`)

| Khoá (INIT:48-60) | Giá trị |
|---|---|
| `c5_bacclivelongbao_ws_url` | `C5Urls.GameSocket` (đường trần) |
| `c5_bacclivelongbao_chat_ws_url` | `C5Urls.ChatSocket` |
| `api_domain` | `C5Urls.ApiDomain` |
| `sub_api_domain` | `https://host/api100/` — bài khẳng định `+ "gameapi/public/user/refresh-money"` = `C5Urls.RefreshMoney`, `+ "gameapi/public/ranking?gameId="` = `C5Urls.Ranking` |
| `sport_domain` | `C5Urls.SportDomain` |
| `c5_bacclivelongbao_stream_token_api_url` | `C5Urls.StreamToken` |
| `entries_ratio` | `{player: 2, banker: 1.95, tie: 9, player_pair: 12, banker_pair: 12}` = `ListedReturns / 10 000` |

Không gửi khoá video (`stream_name`, `stream_group_id`, `c5_bacclivelongbao_video_url_*`) — mặc định bundle khớp `C5GameOptions`; video là của lõi.

### 8.2 endpoints.json (chỉ khoá của bundle, + bản `_TAI_LIEU/lop-client`)
`c5_baccaratlongbao.CONFIG_URL` = `/gw/live/c5/config/c5_baccaratlongbao`; bảy khoá kia `""` (CONFIG thắng).

### 8.3 Vá client #52 (nhánh `live-c5longbao/client` từ `6b2a149b` repo client, worktree `H:\client-live-c5longbao`; **CHỜ GÓI**, không phát hành riêng)

| # | Tệp / hàm | Đổi | Loại |
|---|---|---|---|
| K1 | `r001/C5_Initor2.ts` `getLoginInfo` | không gọi `loginAccessToken`; lấy `localStorage` `user_token` / `refresh_token` của sảnh vào `C5_GameBridge`, rồi `getAgentLoginAccessToken()` (328 không có `tokenExpireTime`) | kỹ thuật (#48) |
| K2 | `r001/C5_BaccBaseHttpNetwork2.ts` `sendGET`, `refreshToken` | `retryCount` về 0 khi lời gọi gốc thành công; ưu tiên `user_token` mới của sảnh; làm mới hỏng / hết lượt ⇒ gọi callback lỗi của lời gọi gốc | kỹ thuật (#45 K2) |
| K3 | `r002/C5BCLLB_ChatController.ts` `onFetchChatBox` | đầu hàm ẩn item khung, `is_loaded_history = false`, xoá `chatArray`; luôn `loadChatHistory` kể cả rỗng ⇒ lịch sử THAY khung, phòng rỗng vẫn vẽ dòng mới | kỹ thuật (#48) |
| K4 | `r000/C5_BaccaratLiveLongBaoController.ts` `onHideGame` / `onShowGame` / `onSubcription` / `closeGame` | ẩn giữ video, hẹn 2 phút giải phóng; hiện trong 2 phút ⇒ giữ iframe, `connect()` như gốc, 100 không xin vé video khi còn video; quá 2 phút ⇒ như gốc. `reconnect()` (im 6 s) như gốc | **người chơi thấy khác** (#47/#49, Q11) |
| K5 | `…Controller.ts` `getLiveStreamToken` / `loadAutoSoundVideo` / `getWebViewUrl` | `data.url` (trang operator) ⇒ dựng URL trên trang đó, giữ query gốc (`groupID`, `muted`, `platform`); `allow="autoplay; fullscreen; encrypted-media"` trước khi gán `url`; server cũ (không `url`) ⇒ như gốc | **người chơi thấy khác** (có video), chép #38 mục 9 — Lõi Live đồng ý 2026-11-18 (§11) |
| K6 | `build-templates/web-mobile/endpoints.json` | §8.2 | kỹ thuật |

Không đổi tên thuộc tính prefab, hàm prefab gọi, uuid, sự kiện; trường mới không phải `@property`. Build cục bộ `tools/build-web.ps1` (một Cocos một
lúc; trả `cards.plist.meta` của Xì Hoàng Gia). Ghi `VA-CLIENT.md` dấu "CHỜ GÓI: chưa build/phát hành", băm bundle KÈM lệnh của lead.

### 8.4 Video
Bản ghi `C5GameOptions` 328 (dán từ `H:\game-live\capture\c5-new-tables-328-435.md`) ⇒ broker của lõi mint vé, `stream-token` ghép `groupId` + `streamId`.
Chứng minh Dealer phát trong client thật trên tên miền ta: chỉ được trên prod sau khi lead mở công tắc (V-B) — mục trong hướng dẫn thử; cục bộ e2e dùng
trang player giả + bài canh CSP `e2e/live-video-csp.mjs`.

## 9. Kiểm và plan

Mỗi bước một commit + `NHAT-KY.md`; chỉ lớp của làn, tuần tự, đọc `total` ≠ 0; PG thật `C:\pg-test:55433` (`ConnectionStrings__PlatformTest` trọn
chuỗi + `PLATFORM_REQUIRE_DATABASE=1`). Đột biến ≤ ~12, chỉ ở chốt mới; soát đối kháng 1 vòng.

| Bước | Việc | Verify (hiện vật) | Đột biến (phải ĐỎ) |
|---|---|---|---|
| **G1** luật (làm ngay, không chờ lõi) | `Games.Baccarat/LongBao` (gates, result, rules) + `TryReadCard` của 324 + dòng 328 ở `THIET-KE-LIVE.md` §4.3 | `BaccaratLongBaoRulesTests`: vét cạn bảng rút (mọi điểm 2 lá × lá thứ 3 × lá thứ 3) × mọi tổ hợp đôi/đôi hoàn hảo ⇒ dựng chuỗi upstream ⇒ đọc lại, `Returns` = bảng §3.4 tính độc lập (không qua `Coup`); mọi mục thiếu/thừa/sai loại/sai thứ tự ⇒ `null`; dạng hỏng ~30 ca; số lightning bất kỳ không đổi `Returns`; 100.000 ván shoe 8 bộ tất định; **57 ván thật** (CSV trong `TestData/`) đọc được 57/57; `Limits.AreSound`; `ListedReturns` khớp. Lớp test 324 (`BaccaratLiveRulesTests`) + `GameRulesPurityTests` xanh | Cái 19 500→20 000 · Hoà không hoàn Con/Cái · Hoà tự nhiên không hoàn Long Bảo · Long Bảo theo chênh dù thắng tự nhiên · đôi theo điểm · bỏ kiểm tập mục · bỏ kiểm mục chính đứng đầu |
| **G2** game + bot (sau khi live-core-10 lên `origin/main`) | gộp main; `C5GameOptions` 328; 4 dòng catalog; host `LongBao/*`; CONFIG; V453; `CrowdDay`; `HistoryWords` (LG); compose; `Bots.tsx` | `BaccaratLongBaoFramesTests` (bảng §4.1 từng hàng, 101 luôn `tableBets` + `multipliers {}` + hai chuỗi lá, 104 `win` gồm vốn, Hoà / Hoà tự nhiên hoàn, `win_options` dạng upstream, 106 ≤ 9 dòng liền, 101 `showResults` sau ván không 104); `BaccaratLongBaoConfigTests` (atob, ASCII, URL, `entries_ratio`); bàn ảo / chat / top thuần; **`SocketGatewayTests.BaccaratLongBao`** (host thật + PG + `LiveFakeFeed`): 100/101/103/104/106/114/406, trả đúng từng xu (cả Long Bảo, đôi hoàn hảo), Hoà hoàn, kết quả lệch lá ⇒ ván hoàn, tip thật, chat, khách ảo 0 dòng, đối soát `Livestream*` sạch; `BotSettingsDatabaseTests` + bài DB riêng (dòng 328 trong bản mới nhất); `DeployConsistencyTests` | 101 thiếu `tableBets` · `betting` dưới 1 s · 104 chỉ cho người cược · khách ảo phỉnh sau giờ khoá · tip ảo ghi `game.live_chat` |
| **G3** client #52 | K1–K6 trên nhánh client; build tái lập | `git diff` repo client chỉ chạm đúng tệp; `build-info.json` `dirty: false`; dấu vá trong mã đã build (grep); `VA-CLIENT.md` CHỜ GÓI + băm bundle kèm lệnh | (chốt e2e G4 chạy trên bản build chưa vá phải ĐỎ: chat vẽ chồng, xin vé video lần hai) |
| **G4** e2e client thật cục bộ | `e2e/baccaratlongbao-local.mjs` + `-flow.mjs` (khuôn 324) + chuyển tab (khuôn `xocdiac5-tab.mjs`); ván giả `live-fake-round 328 --result …` | vào từ sảnh bằng phiên sảnh; cược 9 cửa qua phỉnh, đặt lại, X2; "Ngưng Đặt Cược!" không muộn hơn giờ khoá ta; kết quả + "+tiền"; số dư khớp `SELECT` sổ cái từng bước; ván Hoà, Hoà tự nhiên (nếu đã có dạng), Long Bảo; lịch sử 106; vào lại giữa ván; ván hoàn (`live-void`); chuyển tab giữ video; chat + tip thật + tip ảo có tên dealer; 0 lỗi trang, 0 yêu cầu ra ngoài site; `HUONG-DAN-THU-BACCARAT-LONG-BAO.md` | |
| **G5** bàn giao | gộp `origin/main`, build cả solution, chạy lại lớp của làn, đẩy `origin game/live-c5longbao`, nhắn lead | commit, số bài (total ≠ 0), đột biến, tệp dùng chung, nhánh + commit client + băm bundle kèm lệnh, tên đám đông dời, V453 | |

Ước: G1 0,5 ngày · G2 1,5–2 · G3 0,5–1 · G4 1 · G5 0,5.

- **G1 XONG 2026-11-18:** `BaccaratLongBaoRulesTests` 60/60 (19 600 ca bảng rút, mọi mức Long Bảo, 676 tay đôi, 100.000 ván, 57/57 ván thật, số
  lightning không đổi tiền, 28 ca dạng hỏng, 19 ca sự cố); `Games.Baccarat.Tests` 217/217 (324 vẫn 55/55); kiến trúc 7/7. Đột biến 8/8 ĐỎ
  (`NHAT-KY.md` 2026-11-18). Hoà tự nhiên, Đôi Hoàn Hảo hai bên: chẩn đoán `unknown_form`, ván hoàn — chờ mẫu của bản bắt 24 h (Hoà tự nhiên
  đã mở ở bản vá sau, dòng cuối mục này).
- **G2 XONG 2026-11-18:** G2a `2b282dc9` (khung, seat, bàn ảo, CONFIG, bản ghi C5; khung 14/14, host PG 1/1, đột biến 4/4 ĐỎ); G2b/c chat bot + tip
  ảo (câu ≤ 49 ký tự, 9 cửa), top ảo, V453 (EF `20261119110000`, dòng 328 = 324), compose, `Bots.tsx` — chat 22/22, bàn ảo 6/6, cài đặt bot
  1/1 + 3/3, migration 12/12, host 2/2, đột biến 4/4 ĐỎ (`NHAT-KY.md` "Baccarat Long Bảo G2").
- **G3 XONG 2026-11-18:** vá #52 K1–K6 trên `live-c5longbao/client` @ `b95b9917` (CHỜ GÓI); build cục bộ sạch, dấu vá trong bundle đã build, băm bundle
  kèm lệnh ở `VA-CLIENT.md` #52.
- **G4 XONG 2026-11-18:** `e2e/baccaratlongbao-flow.mjs` trên client thật: 33/33 bước, 34/34 với bàn ảo (`E2E_VIRTUAL=1`) — đủ 9 cửa qua phỉnh, X2,
  đặt lại, ván Hoà, Long Bảo, lịch sử 106, vào lại giữa ván, ván hoàn (`live-void`), ván lệch lá hoàn bởi lõi, chuyển tab giữ video, chat + tip thật + khách
  ảo; chạy trên bản client chưa vá thì ĐỎ (`NHAT-KY.md` "Baccarat Long Bảo G3 + G4"). Gộp live-core-11 (328 không bật `HasLightning`) và live-core-12
  (`ILiveResultDiagnosis`).
- **Bản vá sau — Hoà tự nhiên (2026-11-18, nhánh `game/live-c5longbao-natural-tie` từ `origin/main` `ed6b6c2c`):** bản bắt giữa chừng của game-live
  (5,5 giờ, 335 ván) cho dạng Hoà tự nhiên (6/6 ván cùng một dạng) và `dragon_8:11` (1 ván; luật đã nhận theo mẫu) ⇒ luật nhận và trả Hoà tự
  nhiên (Long Bảo hai bên hoàn vốn). 104 ≡ lịch sử 100 từng ký tự (251/251 ván, 109 có lightning) ⇒ không cần nhánh `C5Results.Canonical`. Đôi Hoàn
  Hảo hai bên vẫn chưa gặp ⇒ vẫn hoàn (`NHAT-KY.md` "Baccarat Long Bảo: Hoà tự nhiên").

## 10. Câu hỏi cho chủ dự án (đề xuất in đậm) — **CHỐT 2026-11-18: chủ dự án duyệt mọi đề xuất in đậm Q1–Q13, Q12 = A**

Chủ dự án thêm cho **Q3** (2026-11-18): ván Dealer lỗi hoặc dạng lạ ⇒ huỷ và hoàn 100 % (lõi làm), **và phải ghi rõ loại sự cố** để sau này trang admin
quản lý game Live cho xem lại "ván nào, game nào, lỗi kiểu gì" mà quyết hướng xử lý ⇒ §3.5.

| # | Câu hỏi | Đề xuất |
|---|---|---|
| Q1 | Bảng trả (gồm vốn) | **Như ảnh luật của bundle và như upstream trả: Con 2, Cái 1,95, Hoà 9 (Hoà ⇒ Con/Cái hoàn), Con/Cái Đôi 12, Đôi Bất Kỳ 6, Đôi Hoàn Hảo 25 / 200, Long Bảo tự nhiên 2, cách 4/5/6/7/8/9 ⇒ 2/3/5/7/11/31, Hoà tự nhiên hoàn** (mức cách 8 = chuẩn ngành; bản bắt 2026-11-18 thấy đúng `dragon_8:11`) |
| Q2 | "Siêu thắng lớn" (lightning `multipliers`) | **Không trả, không hiện** (tiền lệ 322/323): 101 luôn `multipliers {}`; ảnh luật tĩnh vẫn còn đoạn "Siêu thắng lớn" — không sửa ảnh ở v1 |
| Q3 | Kết quả upstream lệch lá / dạng chưa biết | **Không quyết toán: ván hoàn qua lõi + log**. Hoà tự nhiên (~1,8 % ván, ~25 ván/ngày) và Đôi Hoàn Hảo hai bên (~0,04 %) chưa có mẫu ⇒ **hoàn cho tới khi có bản bắt thật** (đã nhờ game-live), rồi thêm dạng đó. Hoà tự nhiên có mẫu 2026-11-18 ⇒ đã nhận; Đôi Hoàn Hảo hai bên có mẫu 2026-12-14 (`2_pairs:200`) ⇒ đã nhận |
| Q4 | Giới hạn | **Tối thiểu 10K, bội 10K, tối đa 500M một cửa (client chặn), 4,5 tỷ một ván; được cược hai bên; phế 0** |
| Q5 | Cầu lúc vào bàn | **50 ván gần nhất** (gương ván không biết shoe). Upstream gửi cầu của shoe đang chơi và xoá cầu khi đổi shoe (khung 111) — muốn y vậy thì lõi phải ghi tín hiệu 111 (§11) |
| Q6 | Pha | **`betting` / `locked` / `result` như upstream 328**; không `waiting` (client vẽ như `locked`), không `changingDealer` / `tableClosed` / 111 |
| Q7 | Đếm ngược | **Tới giờ khoá của ta (Dealer − 3 s)** như 324 — khác đồng hồ trên video tối đa 3 s |
| Q8 | Lịch sử cược trong game | **20 ván gần nhất đã kết** |
| Q9 | Lỗi hiển thị gốc: ván Hoà hiện "+cược" trên MỌI ô có cược (cả ô đôi thua) — tiền vẫn đúng luật | **Giữ nguyên ở v1** (hành vi gốc; ghi trong hướng dẫn thử); sửa riêng nếu chủ muốn |
| Q10 | Bàn ảo, bot | **Chuẩn C5: dòng cài đặt bot chép 324** (200 khách/15 phút, 9/10 cược, chat 1.200 câu/giờ, tip 12–18 s, top 200–800 tr); hình phỉnh theo bàn thật (§7.1) |
| Q11 | Vá chuyển tab (K4) và video trang operator (K5) — người chơi thấy khác | **Làm cả hai** (K4 khuôn #47/#49 đã duyệt cho 322/324; K5 cần để có video) |
| Q12 | Tách phần chung với 324 | **A: chép host 324 vào `LongBao`, dùng lại bằng tham chiếu các phần thuần + 2 thay đổi cộng thêm nhỏ trong tệp 324** (§2). B: tầng chung `Baccarat/C5<TVersion>` như Xóc Đĩa C5 — ít trùng mã hơn nhưng đổi tên / chuyển mã 324 đang prod, chạy lại toàn bộ bài 324, thêm ~1 ngày |
| Q13 | Mã lịch sử hồ sơ, tên dịch vụ | **`LG`**, "Baccarat Long Bảo" |

## 11. Cần ở lõi / lead / game-live (DỪNG ở đó, không tự thêm)

- **live-core-10** (Lõi Live trả lời 2026-11-18): V450 (EF `20261119100000`) thêm 313/325/328/435 vào 4 CHECK (`live_round`, `live_bet_round`,
  `live_video_token`, `live_tip`; `live_chat` không có danh sách gid), lease + công tắc ĐÓNG, và 328 vào `LiveBettingOptions.LiveGames` +
  `LiveFakeFeed.Games` (của lõi — làn KHÔNG sửa hai danh sách này; `LiveGameListTests` + `LiveGamesTests` canh). Không hũ ⇒ không đụng 3 CHECK hũ.
  **Đã vào `origin/main` `b0ed1dd9` 2026-11-18** (tag `live-core-10` = `2d2527ae`; chưa deploy; CLAUDE.md "Ngoại lệ — bản Live" đã có 4 gid) ⇒ G2
  gộp `origin/main` vào nhánh làn khi tới phần cần DB; `live-fake-round 328` chạy được từ đây.
- **Video K5** (Lõi Live trả lời 2026-11-18): **làn làm trong #52**, chép ĐÚNG #38 mục 9 (324) — chép khuôn đã duyệt, không phải thiết kế video mới.
  Backend không đổi: `stream-token` đã trả `data.url`; vé 328 chỉ có sau dòng `C5GameOptions` + V450. Kiểm bằng `e2e/live-video-csp.mjs`. Lõi ghi một dòng
  `HUONG-DAN-VIET-GAME-LIVE.md` cho bundle mới.
- **`result_raw`** (Lõi Live 2026-11-18): nguyên văn được (trần 512 ký tự, `LiveSettlement.MostResultLength`); gương ghi MỘT lần, đường tới sau chỉ vào
  `live_round_conflict` ⇒ luật chỉ đọc lá + tập cửa (đã vậy). Game-live đo (2026-11-18): 104 và lịch sử 100 trùng từng ký tự 251/251 ván (109 có
  lightning) ⇒ **không** thêm nhánh 328 vào `C5Results.Canonical`.
- **Bản bắt dài bàn 77779** (game-live, đã nhờ 2026-11-18): bản giữa chừng đã cho Hoà tự nhiên, `dragon_8`, 104 ↔ lịch sử 100 (đã dùng); còn chờ
  Đôi Hoàn Hảo hai bên (bản 24 giờ, ~02:41Z 2026-11-19; xác suất thấp: ~1 ván / 3.500).
- **Q5 nếu muốn cầu theo shoe**: gương ván giữ tín hiệu 111 (lõi).
- Lead: số vá #52 đã cấp; V453–V454 + EF từ `20261119110000` đã cấp (đứng sau `20261119100000` của live-core-10).

## 12. Tệp dùng chung (chỉ THÊM dòng của làn)

`LiveRulesCatalog.cs`, `LiveGameCatalog.cs`, `C5BundleCatalog.cs`, `C5GameOptions.cs` (mỗi chỗ một dòng/bản ghi); `CrowdDay.cs` (SeedPeak — tệp NÓNG);
`Bots.tsx` (NAMES, LIVE — tệp NÓNG); `HistoryRounds.cs` (`HistoryWords.LiveCodeOf` / `ServiceOf`); `deploy/compose.yml` (công tắc chính 328);
`CLAUDE.md` (thuật ngữ); `docs/README.md`, `docs/NHAT-KY.md`, `docs/VA-CLIENT.md`, `docs/THIET-KE-LIVE.md` (§4.3 một dòng), `HUONG-DAN-VIET-GAME-LIVE.md`
§7 (một dòng); hai tệp 324 (`BaccaratLiveResult.cs`, `BaccaratLiveChat.cs`: chỉ thêm, Q12); repo client: endpoints.json (khoá bundle), vá §8.3.
Không `Program.cs`, không `Platform.slnx` / `Dockerfile` (không dự án mới).

## 13. Thuật ngữ mới (cho bảng cuối `CLAUDE.md`)

| Tiếng Việt | Trong mã |
|---|---|
| Baccarat Long Bảo (gid 328, C5 bàn 77779; bản Long Bảo của họ Baccarat) / luật / ván đọc từ `result_raw` / cửa (9, lưu 1..9) | `LongBao` (`Games.Baccarat.LongBao`) / `BaccaratLongBaoRules` / `BaccaratLongBaoResult` / `BaccaratLongBaoGate` (`BaccaratLongBaoGates`) |
| Long Bảo (cược Rồng: bên thắng cách ≥ 4 điểm hoặc thắng tự nhiên) / Đôi Bất Kỳ / Đôi Hoàn Hảo (cùng hạng, cùng chất) | `PlayerDragon` · `BankerDragon` (Dragon Bonus) / `EitherPair` / `PerfectPair` |
| thắng tự nhiên / Hoà tự nhiên / cách biệt (điểm) | `NaturalWin` / `NaturalTie` / `Margin` |
| siêu thắng lớn (hệ số lightning Dealer chọn mỗi ván; 328 không trả, không hiện) | `multipliers` (dây) |
| mục của chuỗi kết quả (cửa:loại:số) | result entry (`BaccaratLongBaoResult`) |
| game, seat, khung, đăng ký, CONFIG của Baccarat Long Bảo | `BaccaratLongBaoGame` · `BaccaratLongBaoSeat` · `BaccaratLongBaoFrames` (`BaccaratLongBaoWire`) · `BaccaratLongBaoHosting` · `BaccaratLongBaoConfig` |
| bàn ảo / tên đám đông / chat bot + tip ảo / top ảo của 328 | `BaccaratLongBaoVirtualTable` / `BaccaratLongBaoCrowd` / `BaccaratLongBaoBotChatter` / `BaccaratLongBaoVirtualTop` |
