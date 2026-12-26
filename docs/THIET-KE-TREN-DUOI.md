# Thiết kế — TRÊN DƯỚI / Cao Thấp (gid 206), đi hết đường tiền
Ngày: 2026-11-01 · Trạng thái: 🟢 HIỆN HÀNH — thiết kế + plan của làn `game/trenduoi`; **chủ dự án duyệt theo đề xuất 2026-11-01** (Q1 hoà · Q2 `0,9795 × 12/n` · Q3 hũ thật H1 · Q4 mầm 20×, góp 1% · Q5 tự đoán tới khi thua · Q6 có trang admin · Q7 ký quỹ B). Đã gộp và lên production trong đợt 5 (2026-11-03). Trang admin làm lại (§9, V184) và bot giữ hũ (§16, V183) lên production `1f05a25` ngày 2026-11-06; bot mặc định tắt (`NHAT-KY.md`).

Hợp đồng dây (ký hiệu tệp như TDGV; số dòng theo client `main` `6050c506`, chỉnh 2026-12-13): `docs/HOP-DONG-TREN-DUOI.md`. Chính sách can thiệp: `docs/TINH-NANG-CHO-PHEP.md`. Làn: worktree `C:\game-trenduoi`, nhánh `game/trenduoi`; migration V180–V189, dấu EF từ `20261101030000`, `AccountKind` 29, `LedgerReferenceKind` 16.

Mục lục: 0 Tóm tắt · 1 Phạm vi · 2 Luật · 3 Kiến trúc · 4 Lược đồ · 5 Đường tiền · 6 Một lệnh đi thế nào · 7 Các kịch bản hỏng · 8 Hũ · 9 Can thiệp · 10 REST, lịch sử, đối soát · 11 Vá client · 12 Kế hoạch · 13 Câu hỏi · 14 Tệp dùng chung · 15 Đột biến

## 0. Tóm tắt

Game một người, trên socket MiniGame như Tài Xỉu nhưng **không có ván chung, không có lái ván**. Mỗi phiên là một dòng DB của một người: cược → lật lá → đoán Trên/Dưới nhiều lần → dừng lấy tiền hoặc thua.

Ba quyết định định hình mọi thứ còn lại:

1. **Toàn bộ trạng thái nằm trong dòng phiên trên PostgreSQL**, kể cả lá kế tiếp và hạn lượt. Host không giữ gì trong RAM ngoài chỗ gửi khung, nên rớt mạng và khởi động lại không cần cơ chế riêng.
2. **Ký quỹ phiên luôn bằng đúng `crd`** (đề xuất B, §5): mỗi bước đổi tiền là một giao dịch sổ kép trong cùng giao dịch DB với việc đổi trạng thái. Đối soát kiểm được `số dư ký quỹ = crd` cho mọi phiên mở.
3. **Socket giữ phiên** (`watch_token` trong dòng phiên): vì 1502 không mang số bước, chỉ socket vừa được thấy trạng thái mới lật được. Socket khác bị trả về 1500, không mất tiền.

## 1. Phạm vi

- **Làm:** bundle `slot_trenduoi`, gid 206; đủ 1500–1504, hai lệnh REST, dòng lịch sử popup hồ sơ, hũ, icon sảnh, đối soát, công tắc (đóng sẵn), trang admin (Q6).
- **Không làm:** bot, chat, bàn ảo (game một người, client không có chỗ hiện), khung `10000` và `lobbyPlugin 10001` (làn Mini Slot, xem hợp đồng §9).
- **Người ảo (chủ yêu cầu 26/12, chat 13):** Bảng xếp hạng có 20 người ảo (`THIET-KE-QUAN-LY-BOT.md` §16.4) và lịch sử nổ hũ có lần nổ ảo
  (`TrenDuoiVirtualPops`): năm mức nổ trung bình 1,5 · 3 · 5 · 8 · 15 ngày một lần, tiền = mầm và phần hũ lớn thêm từ lần nổ ảo trước. Một
  công tắc cho cả hai: ô "Top ảo" của game 206. Chỉ hiển thị: không tiền, không dòng DB, hũ thật không trừ.
- Chỉ một bản ⇒ mã ở tầng họ `TrenDuoi`; bảng có cột `game_id`, tầng họ không ghi cứng gid.

## 2. Luật (`Games.TrenDuoi`, thuần: không I/O, đồng hồ và RNG tiêm vào)

Nguồn: ảnh luật (hợp đồng §10) và mã client. Điểm ảnh không nói có nhãn **[Qn]**.

1. **Rút có hoàn lại:** mỗi lần lật lấy ngẫu nhiên 1 trong 52 lá ("rút … trong bộ bài 52 lá mỗi lượt"). Lá có thể lặp lại. RNG mật mã (`RandomNumberGenerator`).
2. **Hạng:** 2 thấp nhất … K, A cao nhất (TDGV:326-329). Trên lá A không đoán Trên; trên lá 2 không đoán Dưới (TDGV:334).
3. **Kết quả một lần đoán:** lá mới đúng hướng ⇒ `crd` mới = `up` (hoặc `down`). Sai hướng ⇒ thua, `crd` về 0, phiên kết thúc. **Trùng hạng [Q1]:** đề xuất hoà — `crd` giữ nguyên, lá mới thành lá hiện, không kết thúc.
4. **Bảng hệ số [Q2]:** suy từ ảnh (9♠: 2.350 và 1.679), `n` = số hạng thắng theo hướng đó:
   `up/down = ⌊crd × ⌊9795 × 12 / n⌋ / 10000⌋`. Số nguyên phần vạn; phần lẻ ở lại nhà cái (không có đồng nào bốc hơi vì ký quỹ theo đúng `crd`, §5).

   | n | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 10 | 11 | 12 |
   |---|---|---|---|---|---|---|---|---|---|---|---|---|
   | hệ số | 11,754 | 5,877 | 3,918 | 2,9385 | 2,3508 | 1,959 | 1,6791 | 1,4692 | 1,306 | 1,1754 | 1,0685 | 0,9795 |

   Hằng phải nằm trong [0,97942; 0,97958) mới cho đúng cả hai số ảnh khi làm tròn xuống. Bảng một mình **không** nói được lá trùng hạng tính sao: `0,9795 × 12/n` cũng chính là `0,9042 × 13/n`. Đây là suy luận từ một điểm dữ liệu, không phải bảng gốc.
5. **Cộng dồn A:** lá đầu và mọi lá KHÔNG thua mà là A thì `aces + 1` (TDGV:330 đếm cả lá đầu). Đủ 3 ⇒ nổ hũ (§8), **một lần mỗi phiên** vì đèn client dừng ở 3 (TDGV:330). LƯỢT MỚI mất cộng dồn. Lá A làm thua (đoán Dưới) không tính.
6. **Trần tiền (`ng`):** `up`/`down` không được vượt `MaxCredit` (mặc định 100 tỷ, cấu hình) để giữ số tiền trong tầm JavaScript (rule 13) ⇒ `ng = true`, chỉ còn dừng. Đoán lúc đó bị từ chối: "Đã đạt mức tối đa, hãy nhấn Lượt mới".
7. **Hết giờ:** mỗi lần lật có 120 s (TDGV:142; ảnh). Hết giờ server chọn hướng ngẫu nhiên trong các hướng được phép, đoán thay. Trạng thái `ng`: dừng thay. Lặp lại mỗi 120 s tới khi phiên kết thúc **[Q5]**.

Mô phỏng 300.000 phiên, bảng trên, luôn đoán hướng có nhiều lá hơn (RTP tính đúng: một lần đoán trả `1/13 + 0,9795 × 12/13` = 98,1% khi hoà, 90,4% khi thua, bất kể lá và hướng; AAA là số mô phỏng):

| Cách chơi | Trùng hạng = hoà: RTP · AAA | Trùng hạng = thua: RTP · AAA |
|---|---|---|
| dừng sau 1 lần đoán | 98,1% · không | 90,4% · không |
| dừng sau 3 lần | 94,5% · 1/840 | 73,9% · không |
| dừng sau 6 lần | 89,2% · 1/243 | 54,6% · 1/1.829 |
| không dừng tới khi thua hoặc đủ AAA | 23,2% · 1/102 | 4,4% · 1/414 |

## 3. Kiến trúc

| Tầng | Chỗ | Nội dung |
|---|---|---|
| Luật thuần | `backend/src/Games.TrenDuoi` (mới) | `Card`, `Rank`, `Direction` (`Up`/`Down`, `udr`), `Paytable`, `SessionRules.Guess`, `IRandomSource` |
| Giao thức | `Platform.Protocol/TrenDuoi/` | `TrenDuoiWire` (zone, plugin, lệnh, 5 mức), `TrenDuoiFrames` — nhận `TrenDuoiShown`, kiểu **không có** lá kế tiếp |
| Lưu + sổ cái | `Platform.Infrastructure/Games/TrenDuoi/` | `TrenDuoiSessionStore` (mở, đoán, dừng, tự đoán, đọc), `TrenDuoiHistoryStore`, `TrenDuoiJackpots` |
| Host | `Platform.GameHost/Games/TrenDuoi/` | `TrenDuoiCommands` (4 lệnh + ngân sách), `TrenDuoiWatch` (`IZoneWatch` một zone), `TrenDuoiNarrator` (đẩy khung, 1504), `TrenDuoiSweeper` (hết giờ) |
| REST | `Platform.Api/Lobby/LobbyEndpoints.TrenDuoi.cs` | hai lệnh `/gw/sa/`; thêm 2 dòng vào `switch` |
| Đối soát | `LedgerReconciler.TrenDuoi.cs` | §10 |

**Số dư:** game không gửi khung số dư; `player.balance` của sổ cái đẩy `310` tới sảnh (hợp đồng §5.6).

**Không có lease:** `TrenDuoiSweeper` chạy ở mọi host, chọn phiên quá hạn và lật bằng cùng một giao dịch có điều kiện như người chơi. Hai host (xanh/lam) cùng lật một phiên thì một bên `0 dòng`. `TrenDuoiNarrator` mỗi 1 s đọc phiên của những người đang gắn trên host này và đẩy khung cho bước socket chưa được kể, nên đường này đúng cả khi host khác lật. Không thêm bus, không `NOTIFY`.

**`SIGTERM`:** không có việc riêng. Phiên không thuộc host; ngừng sweeper và xả socket như các game khác.

## 4. Lược đồ (V180, game đóng sẵn)

```
game.trenduoi_session
  id            bigint PK (sid trên dây)      game_id smallint CHECK (= 206)
  player_id     bigint FK                     stake bigint CHECK (5 mức)
  status        smallint   1 open · 2 stopped · 3 lost
  step          integer    số lần đã đoán (lá đầu: 0)
  credit        bigint     crd; CHECK (credit >= 0 AND credit <= js-safe)
  current_card  smallint   0..51
  next_card     smallint   0..51   -- lá kế, 🔴 không bao giờ lên dây trước khi đoán
  auto_dir      smallint   -1 | 1  -- hướng hết giờ, rút cùng next_card
  aces          smallint   CHECK 0..
  jackpot_won   bigint     NULL hoặc số đã trả
  watch_token   uuid       socket giữ phiên
  deadline_at   timestamptz        last_step_at timestamptz
  business_day  date       started_at · ended_at timestamptz

UNIQUE INDEX (player_id) WHERE status = 1          -- một người một phiên mở
INDEX (deadline_at) WHERE status = 1               -- sweeper

game.trenduoi_step (session_id, step) PK
  direction smallint (0 lá đầu)  drawn_card smallint  card smallint
  steered boolean  auto boolean  credit_before bigint  credit_after bigint  at timestamptz
  CHECK (steered OR card = drawn_card)             -- lá đã rút không đổi trừ khi admin can thiệp, và có dấu

game.trenduoi_jackpot (stake) PK                   -- cấu hình, tiền ở sổ cái
  seed bigint   contribute_bp integer
```

Trigger chỉ khẳng định (`BEFORE UPDATE`, không tác dụng phụ):
- status chỉ `1 → 2`, `1 → 3`; phiên đã kết thúc bất biến; `stake`, `player_id`, `started_at` bất biến.
- 🔴 `next_card`, `auto_dir` chỉ đổi khi `step` tăng đúng 1.
- `current_card`, `credit`, `aces` chỉ đổi khi `step` tăng, hoặc lúc kết thúc phiên.
- Phiên `stopped` hoặc `lost` có `ended_at`; `lost` có `credit = 0`.

Thêm `game.session_game (game_id)`: game không có người lái và không có ván, để `deploy/scripts/game-probe.*` và trang admin (`GameAdmin`) không coi là "chưa có host". Các game phiên khác (Mini Slot…) dùng lại được.

Sổ cái: `ledger.account_kind (29, 'tren_duoi_session_escrow', false, false)`; `LedgerReferenceKind.TrenDuoiSession = 16`. Vai trò: `platform_app` đọc–ghi; hàm `SECURITY DEFINER` của trang admin thuộc `admin_board_reader` / `result_setter` (NOLOGIN, V140, V104).

## 5. Đường tiền — chọn A hoặc B (Q7)

Khoá: `td:<việc>:<phiên>:<bước>:<hướng>:<người|máy>`. `Bet` (20) lúc mở, `Settle` (21) cho mọi bước đổi tiền. Mọi giao dịch: `PostWithinLockedAsync`, khoá tài khoản tăng dần rồi khoá dòng phiên.

| | **A — ký quỹ chỉ giữ cược** | **B — ký quỹ luôn bằng `crd` (đề xuất)** |
|---|---|---|
| Mở phiên | ví −b → ký quỹ +b | như A |
| Đoán đúng | không đổi tiền, chỉ đổi `credit` trong dòng | nhà cái → ký quỹ phần chênh |
| Đoán thua | ký quỹ b → nhà cái | ký quỹ `crd` → nhà cái |
| Dừng | ký quỹ b + nhà cái (`crd−b`) → ví | ký quỹ `crd` → ví |
| Tiền đang rủi ro | **chỉ có b trên sổ**; phần thắng là con số trong một dòng game | **toàn bộ trên sổ**, đúng yêu cầu "tài khoản tường minh qua các bước" |
| Số giao dịch mỗi phiên | 2 | 2 + số lần đoán đúng |
| Đối soát | phải cộng lại bảng bước | `số dư ký quỹ = crd` một câu truy vấn |
| Bug đoán làm sai `crd` | chỉ lộ lúc dừng | lộ ngay ở bước đó, mỗi bước là bút toán truy được |

Bảng dưới theo B. Nhà cái = `house_capital` (cho phép âm, danh sách đóng).

| Việc | Bút toán (tổng 0) |
|---|---|
| Mở phiên | ví `−b`; ký quỹ `+b`; nhà cái `−c`; hũ mức `b` `+c` (`c = ⌊b × bp / 10000⌋`) |
| Đúng, `crd'` > `crd` | nhà cái `−(crd'−crd)`; ký quỹ `+(crd'−crd)` |
| Đúng, hệ số 0,9795 | ký quỹ `−(crd−crd')`; nhà cái `+(crd−crd')` |
| Hoà | không bút toán; chỉ `UPDATE` có điều kiện trong một giao dịch |
| Thua | ký quỹ `−crd`; nhà cái `+crd` |
| Dừng | ký quỹ `−crd`; ví `+crd` |
| Nổ hũ (cùng giao dịch với bước) | hũ `−J`; ví `+J`; nhà cái `−seed`; hũ `+seed` |

**Ký quỹ một tài khoản mỗi phiên** (chủ = `session.id`), như các game khác. `id` cấp trước từ sequence; tài khoản mở TRONG giao dịch mở phiên (`PostWithinAsync` + `context.EnsureAccountAsync`), nên phiên bị từ chối không để lại tài khoản nào.

## 6. Một lệnh đi thế nào

**Đoán (1502), người chơi hoặc sweeper — một giao dịch:**
1. Đọc dòng phiên ngoài giao dịch; phân loại (lỗi thời — gồm cả bước khác bước socket đã thấy —, lặp, không cho phép, trần). Luật thuần tính kết cục từ `current_card`, `next_card` **đã lưu**, hướng, `credit`, `aces` (qua cần gạt, §9); rút `next_card'`, `auto_dir'` mới bằng RNG mật mã.
2. Quyết định này chỉ đúng nếu dòng còn ở bước `n`: trigger V180 bảo đảm lá và tiền chỉ đổi khi bước đổi. Đó là lý do không cần `FOR UPDATE`.
3. `PostWithinLockedAsync`: khoá ký quỹ, `house_capital` (và ví, hũ nếu nổ) theo id tăng dần, rồi trong work:
4. `UPDATE … WHERE id AND status = 1 AND step = n AND (watch_token = mình AND hết quãng im | hết hạn + biên)` và kiểm **đúng 1 dòng** (rule 18); không thì ném, rollback, trả "lỗi thời". `INSERT` dòng bước (khoá chính `(session_id, step)` là chốt thứ hai).
5. Trả bút toán. Hoà không tiền (hoặc `crd` nhỏ tới mức không đổi): cùng các lệnh trong một giao dịch thường.
6. Nổ hũ: tiền hũ đọc từ số dư đã khoá; hũ về mầm cùng giao dịch.
7. Sau `COMMIT` mới xếp khung gửi (rule 19). Sau `COMMIT` không làm gì có thể ném lỗi.

**Kết quả không rõ** (`LedgerOutcomeUnknownException`, `LedgerUnavailableException`): gửi lại đúng khoá, tối đa như `LoDeSales.SellAsync`, không bao giờ khoá mới (rule 10). Vẫn không rõ ⇒ không trả kết quả; `[5,{cmd:1,mgs}]` bận, rồi đọc phiên trả 1500 khi đọc được.

**Dừng (1503):** như trên, `step` phải khớp, `step ≥ 1`, status mới 2.

**Mở (1501):** cấp `id`, ensure ký quỹ, đọc số dư dưới khoá; thiếu tiền ⇒ `{mgs}`. `INSERT` đụng chỉ mục một-phiên-mở ⇒ rollback, trả 1500 của phiên đang có. Công tắc đóng ⇒ `{mgs}` bảo trì; phiên đang mở vẫn chơi nốt.

**`rmT`:** `deadline_at − clock_timestamp()` đọc cùng câu với dòng phiên. Hạn tính bằng đồng hồ DB.

**Từ chối / ngân sách:** 1501–1503 `Ordered`, `IZoneCommandRefusal`, ngân sách mỗi người chơi 10 lần rồi 1 lần mỗi 250 ms; vượt thì trả lỗi + 1500, không đóng socket. 1500 `Foldable`, 5 lần rồi 1 lần mỗi 2 s.

## 7. Các kịch bản hỏng

| Kịch bản | Xử lý | Bài test (PostgreSQL thật trừ khi ghi khác) |
|---|---|---|
| **Mất mạng giữa phiên** | Phiên ở DB, đồng hồ vẫn chạy; hết giờ sweeper đoán thay. Tiền nằm ở ký quỹ | `Session_survives_a_dropped_socket`: socket đóng, mở socket mới, 1500 đủ `ss`; đếm số dư ký quỹ = `crd` |
| **Mất mạng lúc chờ trả lời** | Giao dịch đã commit thì bước đã xảy ra; client (có vá §11) gửi 1500 lúc đăng nhập lại, thấy đúng lá hoặc thấy đã thua | `Answer_lost_after_commit_is_read_back` |
| **Client nối lại** | 1500: `ss{items,sid,crd,b}`, `up`, `down`, `rmT`; socket này thành chủ phiên | `Resume_shows_every_card_and_time_left` cả MessagePack và JSON; đèn A đếm lại đúng |
| **Hết giờ `rmT`** | Sweeper chạy ở `deadline + 2 s` để đồng hồ client về 0 trước; hướng = `auto_dir` đã lưu; đẩy 1502 tới socket giữ phiên; thua kèm 310 | `Sweeper_guesses_with_the_stored_direction_and_card`; lá A chỉ ra Dưới, lá 2 chỉ ra Trên (thuần: đếm 100.000 lần); `ng` thì dừng |
| **Host khởi động lại giữa phiên** | Không có gì trong RAM. Host mới quét tiếp theo `deadline_at`. Giết phiên DB giữa giao dịch ⇒ rollback, `next_card` không đổi, đoán lại ra cùng lá | `Killed_transaction_keeps_the_next_card` (`pg_terminate_backend`, `FaultInjector` ở từng điểm); `Sweeper_of_a_new_host_finds_due_sessions` |
| **Lệnh cắt ngang lượt máy đoán** | Lệnh mang bước socket đã được kể (`TrenDuoiWatch.SeenStep`): bước trong dòng khác ⇒ 1500, không lật. Một giây sau khi narrator kể lượt máy (client vẽ lá sau 0,5 s), lệnh tới cũng bị coi là cắt ngang. Soát vòng 1 và bài đua cùng bắt được lỗi này: lá 3 hiện, máy vừa lật K, bấm Trên là thua trên lá chưa thấy | `A_click_sent_as_the_game_guessed_lands_on_no_card_the_player_has_not_seen`; e2e `When_the_time_runs_out…` |
| **Gửi trùng 1502** | Không có số bước trên dây ⇒ đoán trong `last_step_at + 300 ms` là trùng, **bỏ không trả lời** (client khoá nút cho tới 0,5 s sau khi nhận, TDGV:430, 334). Chỉ với socket giữ phiên: socket khác không có câu trả lời nào đang trên đường, nên nhận 1500 | `Duplicate_guess_frame_moves_nothing`: hai khung liền nhau ⇒ `step` tăng 1, một bút toán |
| **Gửi trùng 1503** | Phiên đã dừng trong 5 s qua ⇒ bỏ không trả lời; cũ hơn ⇒ 1500 | `Duplicate_stop_pays_once` đếm bút toán trên ví |
| **Gửi trùng 1501** | Chỉ mục một-phiên-mở; trong 300 ms bỏ, sau đó 1500 | `Double_start_opens_one_session` song song 10 luồng |
| **Giao lại cùng khoá** | Sổ cái trả `AlreadyApplied`, không chạy lại work; khác nội dung ném lỗi | `Same_key_applies_once`, `Same_key_other_intent_throws` |
| **Hai socket cùng người** | `watch_token` trong dòng: 1500 hoặc 1501 chuyển chủ phiên về socket đó. Lệnh từ socket còn lại ⇒ 1500 (thấy đúng lá, không mất tiền) | `Stale_socket_guess_is_answered_with_the_game`; sang host khác cũng đúng vì token ở DB |
| **Dừng đua với hết giờ** | Khoá dòng phiên quyết bên nào trước. Dừng thắng: sweeper `0 dòng`. Sweeper thắng: bước tăng, dừng `0 dòng`, trả 1500 | `Stop_races_the_sweeper` 200 lần song song: tổng tiền vào = ra, đúng một kết cục mỗi lần |
| **Đoán đua với hết giờ** | Khoá khác nhau theo hướng và người/máy, không đụng khoá idempotency; khoá dòng + `step = n` quyết | `Guess_races_the_sweeper` |
| **Lá kế bị lộ** | `TrenDuoiFrames` chỉ nhận `TrenDuoiShown` (không có trường); lá kế chỉ ra dây khi đã thành lá hiện; không ở log, không ở REST | Thuần: 10.000 phiên, mọi khung trước đoán không chứa lá kế theo ô `iid`/`items`; `Architecture`: kiểu dây không có `NextCard` |
| **Lá đổi sau khi đoán** | `CHECK (steered OR card = drawn_card)` + trigger; luật đọc lá đã lưu | Đột biến M4, M5 (§15) |
| **Đọc lỗi trên đường tiền** | Ném lỗi, không mặc định `0` (rule 20); đọc cần gạt lỗi ⇒ không can thiệp (rule 16) | `Lever_read_failure_keeps_the_stored_card` |
| **Sweeper chết hẳn** | Tiền vẫn ở ký quỹ; đối soát báo phiên quá hạn > 5 phút | Đối soát: `TrenDuoiSessionOverdue` |

## 8. Hũ (Q3, Q4)

Ảnh luật viết thẳng: đủ 3 lá A thì **người chơi** thắng Jackpot, và client có popup nổ cho chính người chơi (`iJ`, `J`, TDGV:334-339). Game này một người, không có cửa, không có khách ảo ở bàn.

| | **H1 — hũ thật trên sổ (đề xuất)** | H2 — Mô hình A nguyên bản | H3 — số ảo, trả từ nhà cái |
|---|---|---|---|
| Tiền hũ | số dư tài khoản `JackpotReal` (40), một tài khoản mỗi mức | số trong bảng, ngoài sổ | số trong bảng, ngoài sổ |
| AAA | hũ → ví, trong giao dịch của bước | **không trả** ⇒ luật in trên màn hình sai | nhà cái → ví theo số hiện |
| Admin nổ | ép ba lá A bằng set lá (§9) | admin bấm, chia cho tên ảo; client không có khung hiện | như H1 |
| Khớp `THIET-KE-HU.md` | khác "hũ ảo", giống "Mô hình B4 trả người thật" | khớp | một nửa |

Với H1: chủ tài khoản `owner_id = gid × 10⁹ + stake` (`206000001000`), không va game khác. Mầm nạp lần đầu lúc host khởi động, khoá `td:seed:<stake>:0`; nổ thì nạp lại trong cùng giao dịch. `Js` đọc số dư; host đọc mỗi 5 s, có đổi mới đẩy 1504.

**Số đề xuất (Q4):** mầm **20 × mức cược**, góp **1% mức cược mỗi phiên**, lấy từ nhà cái (không trừ `crd`). Lý do: ảnh và prefab hiện 22.047, 22.373 ở mức 1K; ảnh sau hiện 11.955.405, nếu là mức 500K (ảnh không ghi, tôi đoán) thì 23,9×. AAA vào khoảng 1/100–1/800 phiên (§2), nên hũ dao động quanh 21–28 × mức cược, cùng cỡ các số đó. Cấu hình ở `game.trenduoi_jackpot`.

## 9. Can thiệp (Q6 — phạm vi, không phải chính sách)

Lá kế đã lưu **không bao giờ đổi**; cần gạt quyết lá HIỆN ở thời điểm đoán, ghi `steered = true`, `drawn_card` giữ nguyên để truy được. Thứ tự: set lá > lệnh bot nổ hũ (§16) > auto thua > lá đã lưu. Chỉ áp khi đăng ký đóng; đọc cần gạt lỗi ⇒ dùng lá đã lưu.

- **Set lá:** `game.trenduoi_result_override` (một lệnh chờ mỗi người: lá hoặc hạng), dùng một lần. Cách admin nổ hũ: đặt lá A cho đủ số lần đoán để phiên gom đủ 3 lá A. Lá A gom dồn trong phiên, không cần liền nhau (`SessionRules.Guess`); lá A làm thua thì không được tính.
- **Auto thua:** dùng lại `game.result_control` (`auto_lose_percent`, `AutoLose.Strikes`); trúng thì chọn ngẫu nhiên một lá làm thua. Không có lá thua (đoán Dưới trên A với Q1 = hoà) ⇒ giữ lá đã lưu.
- **Chỉnh hũ:** admin ghi một LỆNH (`game.trenduoi_jackpot_order`, không dưới mầm); vòng quét của game host thực hiện qua sổ cái, loại `Transfer`, cùng giao dịch với dòng lệnh. Có `audit.event`.
- **Bot nổ hũ theo lệnh:** admin bấm "Cho bot nổ" ở một mức cược ⇒ một lệnh chờ trong `game.trenduoi_pop_order`. Phiên bot kế tiếp ở mức đó nhận lệnh, các lần đoán gom lá A được hiện lá A cho tới lá thứ ba (§16).
- **Trang admin** (chủ dự án duyệt bố cục 2026-11-05): dòng công tắc ở `Games.tsx`; trang riêng `TrenDuoi.tsx` + `trenduoi.css`.
  - **Giao diện:** theo hệ thống, nền sáng/tối theo theme như trang Rồng Hổ. Ảnh của client chỉ làm điểm nhấn: chữ tựa trên bảng tên tối, mặt lá (dùng chung `rongho/cards/`), đèn lá A, mũi tên trên nền tròn tối, chip đỏ mức cược, xu, khung đồng hồ, bốn chất. Nguồn và sha256 ở `web/public/trenduoi/SOURCES.md`.
  - **Dữ liệu:** `game.trenduoi_admin_board(day, from)` (V184, thay hàm một tham số của V182), đọc 2 giây một lần; `game.trenduoi_admin_period(days, since, until)` (V184), đọc 30 giây một lần. Người thật và bot (`player.kind = 2`) luôn tách riêng.
  - **Đầu trang:** game mở/đóng, cần gạt (`leversOn` = đăng ký đóng), bot bật/tắt, % auto thua. Thêm 6 ô số liệu: nhà cái hôm nay (người thật: cược − trả về, cả hũ, phiên đã kết thúc), đang chơi (kèm số bot), phiên, người chơi, lần đoán (số bị chỉnh, số máy đoán), nổ hũ.
  - **Đang chơi** (chỉ người thật), mỗi phiên một thẻ:
    - người chơi: nhãn, tên đăng nhập, tên hiển thị, ID, IP và thiết bị của lần đăng nhập gần nhất;
    - tiền: cược, đang giữ, lãi/lỗ phiên (`credit − stake`), lãi/lỗ hôm nay, trọn đời (`report.player_lifetime`), số dư ví + két;
    - chuỗi mọi lá đã lật (hướng, tiền sau bước, dấu Chỉnh / Máy / Hoà / Hũ) và ô "Lá kế" úp hoặc lá đã đặt; đèn 3 lá A; đồng hồ lượt;
    - hệ số và tiền nếu thắng của Trên / Dưới (chép `Paytable`, chỉ để xem);
    - cần gạt lá kế: 52 lá xếp từ 2 tới A, tô theo cao / thấp / bằng lá đang lật, xem trước đoán Trên / Dưới ra sao, báo khi là lá A thứ ba; ghi chú vào nhật ký; huỷ lá.
  - **Lãi lỗ người thật:** Hôm nay · Hôm qua · 7 ngày · Tháng này · Tuỳ chọn (tối đa 92 ngày). Tính theo lúc phiên kết thúc, như phần nén P7b. Ngày đã nén đọc từ `report.player_day`: vẫn đủ tiền cược, chỉ thiếu số lần nổ hũ. Có tổng (nhà cái, cược, trả về, phiên, người, nổ hũ), người thắng / thua nhiều nhất, cột lãi lỗ từng ngày (có số khi rê chuột), bảng từng người (tối đa 300) xếp theo lãi lỗ.
  - **Hũ theo mức cược:** tiền thật trong sổ, mầm, góp, số lần nổ, phiên bot và phần bot góp hôm nay; đặt tiền hũ (không dưới mầm); "Cho bot nổ" / "Huỷ lệnh nổ".
  - **Bot giữ hũ:** bật/tắt, số liệu bot hôm nay, 20 phiên bot gần nhất.
  - **Số phiên mỗi giờ hôm nay** (người thật, giờ Việt Nam), **nổ hũ gần đây** (12, ghi rõ bot và "theo lệnh admin"), **phiên vừa kết thúc** (40 của người thật, kèm chuỗi lá).
  - 🔴 Không bao giờ có `next_card` hay `auto_dir`: V184 cấp quyền từng cột cho `admin_board_reader`, hai cột này không có. `drawn` của một bước bị chỉnh là lá đã bị thay, chỉ là lịch sử.

## 10. REST, lịch sử, đối soát

- **`fetchUpdownBettingHistory`:** mỗi dòng `game.trenduoi_step` của người gọi, mới nhất trước, `count` là tổng số dòng. Chỉ bước đã hiện.
- **`fetchSpinBoard`:** phiên đã dừng có `credit > stake` hoặc có nổ hũ, sắp theo tiền thắng giảm dần, mọi thời gian. `description`: "Nổ hũ" / "Thắng lớn". Không có tên ảo.
- **Popup hồ sơ** (`HistoryRounds`): `#TD<sid> - Đặt 1,000, Kết quả : 5 lần lật, Thắng 2,350`. Tiền ròng đọc từ sổ cái như mọi game.
- **Đối soát** (`LedgerReconciler.TrenDuoi.cs`, mỗi kiểm có đột biến đỏ hoặc mục biết trước):
  - phiên mở: số dư ký quỹ = `credit`; phiên kết thúc: ký quỹ = 0;
  - bút toán ví theo tham chiếu 16 = `−stake + (credit lúc dừng) + jackpot_won`;
  - chuỗi bước liền mạch: `credit_after(n) = credit_before(n+1)`, số dòng = `step + 1`;
  - hũ: số dư = mầm + góp − đã nổ (tính từ bút toán);
  - phiên mở quá hạn > 5 phút.
- **Nén P7b** (`V181`, dấu `20261101032000`, sau V182): tham chiếu 16 vào `compact_rounds`, `compactable_rounds`, `overdue_rounds`, `sweep_orphan_escrows`, `report.round_positions`, chép từ định nghĩa mới nhất của `main` (V151). Phiên quá 30 ngày đi trọn cùng các bước, lệnh đặt lá đã áp, giao dịch và ký quỹ; phiên mới nhất của game được giữ. Mầm hũ và lệnh đặt tiền hũ không mang tham chiếu phiên nên ở lại. Vị thế một phiên: `stake`, và tiền về là tiền dừng cộng tiền hũ. 🔴 **Lúc gộp:** Minislot (V171), Roulette (V191), Aviator (V201) cũng thay đúng các hàm này từ V151, nên làn gộp sau phải viết lại trên hàm của làn gộp trước (nhánh Trên Dưới là các đoạn có `16` / `trenduoi`).

## 11. Vá client (nhánh `trenduoi/client`)

**Vá #N — gửi lại 1500 sau khi socket minigame đăng nhập lại.** Hợp đồng §3: không có vá này, rớt mạng đúng lúc chờ 1502 thì cuộn bài quay mãi. Người chơi không thấy khác gì ngoài hết kẹt ⇒ thuộc diện "được sửa thẳng" (`CLAUDE.md` §7).

`TrenDuoiGameView.onLoad` thêm `k.on(y.MiniSocketLoggedIn, this, this.onMinigameLoggedIn)`, hàm mới gọi `j.subcribe()` — đúng khuôn `DragonBallGameView.ts:145, 205-208`. Không đổi prefab, không đổi tên prefab gọi. Ghi `docs/VA-CLIENT.md`. **Không phát hành:** lead phát hành.

Không vá thì server vẫn đúng tiền: lệnh kế tiếp từ socket mới nhận 1500.

## 12. Kế hoạch (mỗi bước: commit + `NHAT-KY.md`; chạy test vùng, tuần tự `-parallel none`)

```
1. Luật thuần Games.TrenDuoi + Games.TrenDuoi.Tests
   → verify: đủ 13×13 hạng × 2 hướng; 100.000 phiên: RTP khớp §2 ±0,5%, tiền bảo toàn từng bước;
     mọi số ≤ 2^53−1 + đột biến M1, M2.
2. V180 + TrenDuoiSessionStore + hũ (dấu 20261101030000)
   → verify trên PostgreSQL thật: COUNT bút toán, số dư ký quỹ = crd sau từng bước, tổng ví+ký quỹ+nhà cái+hũ
     không đổi; LiveMigrationTests, GameSwitchTests (206 đóng), DependencyRules, GameRulesPurity, bài so `AccountKind` với `ledger.account_kind`
     + đột biến M3–M8.
3. TrenDuoiCommands, Watch, Narrator, Sweeper, ZoneCommands.ForHost (chỉ thêm tham số)
   → verify: socket thật đầu–cuối MỖI lệnh ở CẢ MessagePack và JSON (Platform.GameHost.Tests); mọi kịch bản §7
     + đột biến M9, M10.
4. REST hai lệnh, HistoryRounds, jackpot/all
   → verify: gọi endpoint thật, đối chiếu đủ tên ô với hợp đồng §8 bằng test đọc thẳng tên ô từ JSON.
5. Đối soát + V181
   → verify: mỗi kiểm đỏ khi cố ý sửa tay một dòng DB nháp; đếm số phiên đã kiểm > 0 + đột biến M11.
6. Admin (nếu Q6 duyệt): V182, cần gạt, trang
   → verify: set A ba lần ⇒ iJ = true, `steered`, sổ cân; đọc cần gạt lỗi ⇒ lá đã lưu + đột biến M12.
7. Vá client trên trenduoi/client, VA-CLIENT.md
   → verify: đối chiếu với DragonBall; build và thử thật do lead làm khi phát hành (làn không phát hành).
8. Soát đối kháng 1 vòng (đường tiền + lá úp); vòng 2 chỉ khi có lỗi cao về tiền. python -B tools/test_service_tags.py.
   Push, báo chủ dự án để lead gộp.
```

**Không nằm trong làn:** gộp `main`, deploy, mở công tắc, phát hành client. Thử bằng client thật làm sau khi lead deploy. `deploy/scripts/game-probe` sẽ thấy 206 đóng.

## 13. Câu hỏi cho chủ dự án — **đã chốt 2026-11-01: duyệt theo cột Đề xuất**

| # | Câu hỏi | Đề xuất | Vì sao |
|---|---|---|---|
| **Q1** | Lá mới trùng hạng lá hiện? | **Hoà:** giữ `crd`, lá mới thành lá hiện | Ảnh không nói, bảng hệ số không phân biệt được. Lý lẽ: nếu trùng là thua thì đoán Dưới trên lá A có rủi ro 1/13 mà trả chỉ 0,98 lần, vô lý; nếu hoà thì đoán đó không thể thua, trả dưới 1 lần là hợp lý. RTP một lần đoán: hoà 98,1%, thua 90,4% |
| **Q2** | Bảng hệ số §2.4? | **Duyệt công thức** `0,9795 × 12/n` | Chỉ có một điểm dữ liệu (9♠). Hệ số < 1 ở `n = 12` là cố ý: với Q1 = hoà, đoán đó không thể thua |
| **Q3** | Hũ: H1, H2 hay H3? | **H1** — hũ thật, AAA trả người chơi | Đúng luật in trên màn hình; khác `THIET-KE-HU.md` "hũ ảo" nên cần chủ dự án chốt |
| **Q4** | Mầm, góp? | **Mầm 20×, góp 1%** | Khớp số trong ảnh và prefab (§8) |
| **Q5** | Vắng mặt, hết giờ cứ tự đoán tới khi thua? | **Có, đúng như ảnh** | Hậu quả: bỏ đi là gần như chắc mất `crd`. Phương án khác: sau 3 lần tự đoán liên tiếp thì dừng thay và trả tiền (tự vẽ thêm) |
| **Q6** | Làm trang admin + cần gạt trong làn này? | **Có, bước 6, cuối cùng** | Chính sách đã cho phép; đây chỉ hỏi phạm vi đợt này |
| **Q7** | Tiền: A hay B (§5)? | **B** | Đúng yêu cầu tiền rủi ro nằm tài khoản tường minh; đổi lại nhiều giao dịch hơn |

**Agent đã chọn (kỹ thuật), báo nếu muốn khác:** trần `MaxCredit` 100 tỷ; một lần nổ mỗi phiên, nổ xong chơi tiếp được; `fetchSpinBoard` chỉ người thật; không lease; vá client §11; câu từ chối: "Không đủ tiền.", "Game đang bảo trì.", "Thao tác quá nhanh.", "Đã đạt mức tối đa, hãy nhấn Lượt mới".

## 14. Tệp dùng chung (chỉ thêm dòng)

`CLAUDE.md` (thuật ngữ), `backend/Dockerfile`, `Platform.slnx`, GameHost `csproj` / `Program` / hosting, test `csproj`, `DependencyRulesTests`, `GameRulesPurityTests`, `LiveMigrationTests`, `GameSwitchTests`, `GameStatusCoverageTests`, `HistoryRounds`, `LedgerPrimitives` (29, 16), `LobbyEndpoints` (2 dòng), `ClientConfigEndpoints` + `BootReplies` (hũ sảnh), `RealtimeEndpoints` + `ZoneCommands.ForHost` (một tham số; làn Mini Slot cũng sửa, lead hoà giải), `Platform.Admin/web/src`: `Games.tsx`, `App.tsx`, `api.ts`, `docs/README.md`, `docs/NHAT-KY.md`.

## 15. Đột biến (12, chỉ mã tiền và lá úp mới; ghi kết quả vào `NHAT-KY.md`)

| # | Đột biến | Bài phải đỏ |
|---|---|---|
| M1 | Trùng hạng tính sai (hoà ↔ thua) | luật thuần 13×13 |
| M2 | Bỏ làm tròn xuống ở `Paytable` (tăng 1) | luật thuần, bảng số ảnh 2.350 / 1.679 |
| M3 | Bỏ chỉ mục một-phiên-mở | `Double_start_opens_one_session` |
| M4 | Rút lại `next_card` lúc đoán | `Killed_transaction_keeps_the_next_card` |
| M5 | Bỏ trigger bất biến `next_card` | test lược đồ `UPDATE` thẳng |
| M6 | Bỏ điều kiện `step = n` | `Stop_races_the_sweeper`, `Duplicate_guess_frame…` |
| M7 | Bỏ kiểm số dòng = 1 | `Guess_races_the_sweeper` |
| M8 | Ký quỹ không chuyển phần thắng | `escrow = crd` sau từng bước |
| M9 | Gửi `next_card` trong `iid` | quét 10.000 phiên, e2e |
| M10 | Đổi `rmT` → `rmt`, `Js` → `js` | e2e cả hai mã hoá |
| M11 | Sửa `credit` lệch ký quỹ trên DB nháp | đối soát phải báo |
| M12 | Đọc cần gạt lỗi trả "ép" | `Lever_read_failure_keeps_the_stored_card` |

## 16. Bot giữ hũ (chủ dự án duyệt 2026-11-05: "duyệt theo đề xuất, bot không tự nổ cũng được, chỉ nổ khi admin set")

**Mục đích.** Hũ là tiền thật trong sổ, chỉ lớn lên khi có phiên chơi. Không có người chơi thì hũ đứng im. Bot thỉnh thoảng chơi vài phiên để hũ nhích như có người chơi lác đác. Theo khuôn bot quay hũ của Mini Slot (`THIET-KE-MINI-SLOT.md` §12).

**Ai chơi, ở đâu.**

- Bot của kho bot game bài (`kind = 2`, có ví và đăng nhập sống, `ICardBotReserve`). Không tạo tài khoản mới. Mỗi phiên lấy ngẫu nhiên một bot đủ tiền và đang không chơi phiên nào.
- Người lái `TrenDuoiBotDriver` chạy trên game host, mỗi giây một nhịp. Chỉ host giữ khoá tư vấn `TRENDUOI` lái bot. Khoá nằm trên kết nối không dùng pool (`trenduoi-bots-lock`); cơ chế giữ và nhả khoá như Mini Slot.
- Mỗi phiên bot chạy riêng trong nền, tối đa 6 phiên cùng lúc. Lệnh nổ của admin không bị giới hạn này.

**Nhịp** (`TrenDuoiBotPlan`).

- Mỗi phiên đã góp sẵn 1% mức cược vào hũ (V180 `contribute_bp`), mầm bằng 20 lần mức cược. Để hũ tăng 3% mầm/ngày cần mầm × 3% ÷ phần góp = **60 phiên/ngày mỗi mức**: không đổi tỉ lệ góp, không có điều khoản riêng cho bot.
- Theo đường cong ngày của mọi bot (`BotAudience.OfDay`, cả ngày ≈ 15,36 giờ đông): giờ đông khoảng 15 phút một phiên mỗi mức, cả 5 mức khoảng 3 phút một phiên, ~300 phiên/ngày.
- Mỗi phiên bot nhích hũ: 1K +10 · 10K +100 · 50K +500 · 100K +1.000 · 500K +5.000.
- Kế hoạch lập lại từ mầm và phần góp trong DB mỗi 5 phút. Mức nào phải chơi dày hơn 10 giây một phiên, hoặc phần góp bằng 0, thì bị bỏ qua (báo một lần); các mức khác vẫn chạy.

**Bot chơi thế nào.** Bot chỉ dựa vào lá đang lật, như người chơi (rule 17).

- Mỗi phiên đặt mục tiêu: đoán 1–6 lần, dừng khi tiền đạt 1,5–4 lần mức cược.
- Nghĩ 2–6 giây mỗi lần, luôn dài hơn quãng im `Quiet`.
- Đoán phía có nhiều giá trị thắng hơn; 15% số lần đoán phía kia nếu lá cho phép. Bảy thì tung đồng xu. Không bao giờ đoán điều lá không cho phép.
- Câu trả lời "cũ" (phiên đã đi tiếp: vòng quét hoặc host khác) ⇒ đọc lại hàng phiên (`ClaimAsync`) rồi chơi tiếp từ đó. Lỗi khác ⇒ bỏ phiên; hết giờ thì vòng quét đoán thay như với người chơi (Q5).
- Host dừng ⇒ bot dừng phiên của mình nếu kịp trong 3 giây, không thì vòng quét lo.

**Bot nổ hũ: chỉ theo lệnh của admin.**

- Bot không bao giờ tự nổ. Admin bấm "Cho bot nổ" một mức ⇒ `game.admin_order_trenduoi_pop` ghi một lệnh chờ (mỗi mức tối đa một lệnh; bấm lại là cùng lệnh). Huỷ được khi lệnh còn chờ.
- Phiên mở cho lệnh (`OpenAsync(..., popOrder)`):
  - Từ chối nếu cần gạt không chạy (đăng ký công khai mở).
  - Trong chính giao dịch mở phiên: người chơi phải là bot (`kind = 2`), và lệnh được nhận bằng UPDATE có điều kiện (chờ → đã dùng, đúng mức cược, ghi `session_id`). Sai điều nào thì từ chối (`NotAllowed` / `PopOrderGone`), không ghi gì.
  - Hàng phiên mang `pop_order`. Cột này chỉ ghi lúc chèn: `platform_app` không có quyền UPDATE, và trigger bảo vệ phiên cũng từ chối đổi.
  - DB tự giữ ràng buộc, không chỉ C# (luật 1 và 5):
    - khoá ngoại ghép `(pop_order, id)` → `(id, session_id)` của lệnh: một lệnh chỉ trỏ đúng một phiên, phiên nào khác trỏ vào là bị từ chối;
    - trigger của lệnh chỉ cho đi chờ → đã dùng hoặc chờ → huỷ, một lần, không bao giờ quay lại;
    - trigger chèn phiên: phiên có lệnh phải của bot.
  - Huỷ một lệnh bot đã nhận thì admin được báo "không còn lệnh để huỷ" (409 `gone`); phiên nổ vẫn chạy tiếp.
- Cần gạt (`TrenDuoiCardLever`, thứ tự: lá admin đặt > lệnh nổ > auto thua > lá đã lưu): với phiên có lệnh và chưa nổ, lần đoán gom được lá A (`BotPop.Collects`: Trên từ lá dưới A, Dưới từ lá A, tức hoà) được hiện một lá A. Bước đó ghi `steered = true`, lá đã lưu vẫn giữ trong `drawn_card`. Lần đoán khác không bị lái, nên lệnh không bao giờ làm phiên thua.
- Bot của phiên nổ đoán theo `BotPop.Collecting` cho tới khi nổ (tối đa 8 lần), rồi dừng và nhận tiền. Hũ trả vào ví bot và được bơm lại mầm trong cùng giao dịch, như mọi lần nổ.
- Có lần đoán gom mà không ra lá A (đọc cần gạt lỗi thì hiện lá đã lưu, luật 16), hoặc bot mất dấu một bước: phiên dừng ngay. Lệnh coi như đã dùng; trang ghi "Lệnh nổ không thành" để admin ra lệnh lại.
- Phiên nổ cũng ăn hệ số của lần đoán đầu: Trên từ lá K trả ×11,75. Chấp nhận, vì đây là xu ảo và do admin chủ động bấm.

**Điều khiển.**

- `game.trenduoi_bots` (V183): một dòng, mặc định **tắt**. Người lái đọc lại 30 giây một lần, đọc lỗi thì coi như tắt (rule 16).
- Trang admin bật/tắt: `POST /api/admin/tren-duoi/bots {enabled}`. Đặt / huỷ lệnh nổ: `POST` / `DELETE /api/admin/tren-duoi/pop`.
- Cần superadmin và CSRF; mọi lần bấm ghi `audit.event` (`trenduoi.bots.set`, `trenduoi.pop.order`, `trenduoi.pop.cancel`).
- **Bật** bot và **đặt** lệnh bị từ chối khi đăng ký công khai mở. **Tắt** bot và **huỷ** lệnh luôn được: đó là phanh.

**Chi phí ước tính (xu ảo).**

- Nhà cái bù phần góp khoảng 0,4 tr/ngày (3% × 13,22 tr tổng mầm).
- Bot thua cho nhà cái khoảng 2–3 tr/ngày: lợi thế nhà cái ~2% mỗi lần đoán.
- Mỗi lần admin cho bot nổ: nhà cái bơm lại đúng mầm của mức đó.

**Kiểm.**

- Test trên PostgreSQL thật:
  - `TrenDuoiBotTests` 9: phiên nổ gom 3 lá A và trả hũ đúng sổ; không có lệnh thì không lái; người thường hoặc lúc đăng ký mở bị từ chối, không ghi gì; lệnh dùng một lần, không cho mức khác, không dùng được khi đã huỷ; `pop_order` không sửa được; DB buộc lệnh vào đúng phiên đã nhận và vào bot; huỷ lệnh đã bị nhận được báo `Gone`; công tắc và lệnh có audit, phanh không bị chặn; bảng và khoảng ngày tách bot khỏi người.
  - `TrenDuoiBotDriverTests` 4: bot chơi trọn phiên khi bật, hũ tăng đúng phần góp, tổng sổ không đổi; không chơi khi đăng ký mở hoặc bot tắt; lệnh nổ được một bot thực hiện; chỉ một người lái giữ khoá.
  - `TrenDuoiBotPlanTests` 8 (luật thuần).
- Đột biến (đều đỏ): bỏ kiểm loại người chơi · bỏ cổng lab của lệnh nổ · nhận lệnh không điều kiện · trigger quên `pop_order` · bỏ khoá tư vấn · bỏ công tắc · khoá ngoại chỉ theo `id` · trigger của lệnh cho quay về chờ · người thường mang được lệnh.
- Soát đối kháng 1 vòng (agent độc lập): không lỗi mức cao. Các điểm vừa và thấp đã sửa: ràng buộc trong DB, kết quả huỷ, hai cú bấm cùng lúc, phiên nổ dừng khi không ra lá A, số dư nhớ của bot, tràn số khi lập kế hoạch.
