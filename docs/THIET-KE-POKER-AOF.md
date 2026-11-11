# Thiết kế — Poker (họ game) · bản "AOF" — All-in or Fold (gid 426), đi hết đường tiền
Ngày: 2026-11-07 · Trạng thái: 🟢 HIỆN HÀNH — **ĐÃ DUYỆT 2026-11-07** (§13, theo đề xuất; Q13 chờ lead cấp số); thiết kế server + plan của làn `game/pokeraof`.
Hợp đồng dây: `HOP-DONG-POKER-AOF.md` (viết tắt client ở đó). Chính sách can thiệp: `TINH-NANG-CHO-PHEP.md`.

**Mục lục.** 0 Tóm tắt · 1 Phạm vi · 2 Họ game, bản, dùng lại gì · 3 Kiến trúc · 4 Luật và tham số · 5 Lược đồ · 6 Đường tiền ·
7 Người lái, đồng hồ, người kể, sảnh · 8 🔴 Lá úp · 9 Đối soát, P7b, vận hành · 10 Bot · 11 Can thiệp + trang admin · 12 Plan ·
13 Câu hỏi cho chủ dự án · 14 Tệp dùng chung · 15 Rủi ro · 16 Thuật ngữ đề xuất · 17 Hướng dẫn thử (viết sau lõi)

---

## 0. Tóm tắt

Poker AOF là **Texas Hold'em rút gọn**: mỗi người hai lá, **một quyết định duy nhất — Tất tay hoặc Bỏ bài**, ≥ 2 người tất tay thì lật 5 lá
chung và so. Client là bàn cc30 chế độ sảnh (dịch vụ `"7985"`): sảnh liệt kê **nhóm bàn** (mức mù × cỡ bàn 2 / 4 ghế), mỗi người có **ví
bàn** riêng (`stack`), rút tiền về ví chính giữ lại 8 BB, có tự rút. Server gửi cả **tỉ lệ thắng** (client chỉ hiện).

Năm quyết định đề xuất:
1. **Họ `Poker`, bản `Aof`** (CLAUDE.md §2): dùng lại `Games.Poker` (bộ chấm bài, nồi + nồi phụ, chia nồi, chip lẻ, phế — qua
   `Settlement.Settle`, cùng assembly); luật riêng của AOF đặt trong **`Games.Poker/Aof/`** (chỉ thêm tệp). Mã host / hạ tầng / dây ở thư mục
   con `Aof/`. Poker 6 (bàn Simms) **không đổi một byte** (Q2).
2. **Bảng riêng của họ trên khung cc30** `game.poker_*` (có `game_id`), không dùng `game.card_*` của bàn Simms (Q1).
3. **Ví bàn như Poker 6** (mô hình `TableStack`): ngồi = mua chip vào **tài khoản ví bàn của lần ngồi** (`AccountKind 69`); trong ván **không
   bút toán nào** — chỉ ghi; **quyết toán cả ván MỘT giao dịch** giữa các ví bàn + phế; rút / tự rút / đứng lên = chuyển về ví chính (Q3–Q6).
4. **Kiến trúc theo Xì Hoàng Gia / Blackjack**: DB là sự thật; mỗi lệnh một giao dịch ở host của socket; **người lái** (lease 426) làm các bước
   theo đồng hồ DB; **người kể** ở mọi host dựng góc nhìn từng socket. 5 lá chung **rút lúc đóng lượt** (sau quyết định cuối cùng), không tồn
   tại trước đó.
5. **Thứ tự giao:** lõi (luật + tiền + bàn 2 / 4 ghế + client thật) → bot (bàn có người chờ) → can thiệp + trang admin. Mỗi bước có hiện vật
   kiểm và đột biến (§12).

## 1. Phạm vi

- **Lõi (bản 1):** sảnh (`tg` nhóm bàn, `lu`), vào bàn theo nhóm / chơi ngay / theo id, ngồi (mua chip), đứng lên, rời / đăng ký rời, ngồi
  ngoài + quay lại, mù, chia, lượt Tất tay / Bỏ, hết giờ, đóng lượt, lật, 5 lá, tỉ lệ thắng, quyết toán (nồi phụ, hoà, chip lẻ, phế), rút tay,
  tự rút, nạp thêm, nối lại (`glt`/`msp`), chat bàn, `get-player-info`, REST `getPokerHandSummary`, "lịch sử chơi" sảnh nền tảng, công tắc 426
  (migration chèn ĐÓNG), đối soát, nén P7b.
- **Bước sau lõi:** bot ngồi bàn (§10), can thiệp chia bài + trang admin (§11).
- **Ngoài phạm vi:** hũ (client không có), mua chip bằng popup (client không mở, hợp đồng §4), bàn ảo / đám đông (bàn bài có ghế thật — bot
  là người ngồi thật).

## 2. Họ game, bản, dùng lại gì

| Lấy từ | Dùng lại | Không dùng lại — vì sao |
|---|---|---|
| **`Games.Poker`** (họ, LIVE gid 6) | `HandEvaluator`/`HandValue`/`BestFive`, `Card`/`Hole`, `Settlement.Settle` (nồi cắt theo mức, tiền người bỏ ở lại nồi, phần không ai theo về chủ, chip lẻ sau nút, phế 2 % trên phần lấy từ người khác — R14–R17 của `THIET-KE-POKER.md` §3), `PokerOdds.ShareKnown`, `HoleStrength.Preflop`, `IShuffleSource` | `Round` (máy trạng thái cược nhiều vòng: Xem/Theo/Tố, trần tố R8 ⇒ tất tay lớn bị "cắt" còn chip trên ghế — client AOF lại hiện **cả ví bàn vào nồi** rồi trả dư ở pha 5), não bot Simms |
| **Đường cắm cc30** (`Games/Cc30/`) | `ICc30Game`/`ICc30Seat`, `Cc30Session` (token, ví, `SendVersioned`, `SendChannel`, chat), `Cc30Sockets`, `Cc30Bus`, `Cc30Rest` + `Cc30SharedRoutes` | — (không sửa tệp nào) |
| **Xì Hoàng Gia** (bàn có ghế, sảnh, lá úp trên cc30) | khuôn lease một-game, `seq` bàn + người kể đọc ảnh chụp, góc nhìn từng socket, `le`-hiệu, phiếu vào bàn, dọn ghế ma, nhánh P7b | cược vào ký quỹ ván (AOF dùng ví bàn), nhà cái |
| **Poker 6 / P6 ví bàn** (`THIET-KE-VI-BAN.md`) | mô hình tiền `TableStack`: mua chip ⇒ ví bàn; giữ lúc chia không bút toán; quyết toán ròng giữa ví bàn; rút về ví chính; dọn ví bàn kẹt; `TransactionKind.TableBuyIn 24 / TableCashOut 25 / Settle 21` | bảng `card_*` + rào slot/epoch của `TableHost` (khung Simms, Q1) |
| **Bot game bài** (`THIET-KE-BOT-GAME-BAI.md`) | kho bot (người chơi máy có ví thật), `BotAudience` (độ đầy theo giờ), cài đặt bot theo game | `CardBotDirector`/`ICardBotPlayer` (đọc khung Simms) ⇒ bộ điều phối nhỏ riêng trong `Aof/` (§10) |

**Họ / bản** (CLAUDE.md §2): họ `Poker` — luật thuần `Games.Poker` (chung) + `Games.Poker.Aof` (riêng AOF); bảng `game.poker_*` có `game_id`
(họ; bộ lưu nhận gid làm tham số); `AccountKind.PokerSeatStack = 69`, `LedgerReferenceKind.PokerHand = 27` + `PokerSeat = 31` (họ). Phần riêng bản AOF:
`Platform.Protocol/Poker/Aof/`, `Platform.GameHost/Games/Poker/Aof/`, `Platform.Infrastructure/Games/Poker/Aof/` (nếu cần). Tên lớp mang
`Aof`: `PokerAofGame`, `PokerAofDriver`, `PokerAofNarrator`…

## 3. Kiến trúc

```
                         PostgreSQL — sự thật duy nhất
 game.lease(426) · game.game_switch(426) · game.poker_level · _table · _seat · _hand · _hand_seat · _action · _stack_move · ledger.*
       ▲ chuyển trạng thái có điều kiện       ▲ mỗi lệnh một giao dịch                ▲ đọc ảnh chụp bàn (~250 ms + đánh thức)
 ┌─────┴──────── host giữ quyền lái 426 ─────┴─────────────────────────┐   ┌──── host khác ──────────────┐
 │ PokerAofDriver: nạp thêm · mở ván (mù, nút) · chia · hết giờ ⇒ bỏ     │   │ lệnh của socket host này     │
 │   · đóng lượt (rút 5 lá) · quyết toán · tự rút · ngồi ngoài/mời ra    │   │ PokerAofNarrator (góc nhìn)  │
 │   · dọn ghế ma · (sau) bot                                            │   └──────────────────────────────┘
 │ lệnh của socket host này · PokerAofNarrator · PokerAofLobby (lu)      │
 │ Cc30 (đường cắm, không sửa) ──► Sicbo │ … │ Xì Hoàng Gia │ **Poker AOF (7985)**
 └───────────────────────────────────────────────────────────────────────┘
       sau COMMIT: outbox ⇒ worker ⇒ PlayerBalancesChanged ⇒ 310 (sảnh nền tảng) + wallet-updated (cc30)
```

| Ai | Làm gì |
|---|---|
| **Lệnh** (host của socket) | mở giao dịch; (tiền) khoá tài khoản tăng dần qua sổ cái; khoá dòng bàn; đọc **trong** giao dịch; luật thuần; ghi; tăng `seq` bàn; `COMMIT`; đánh thức người kể; **trả lời sau COMMIT** (`psd`/`pai`/`pf`/`co`… có `cId`, hoặc `ep`). |
| **Người lái** (lease 10 s / gia hạn 2 s / tự rào 6 s, khuôn Xì Dách) | mỗi 200 ms đọc mọi bàn một câu; mỗi việc là một cập nhật có điều kiện có rào lease. |
| **Người kể** (mọi host) | bàn có socket ở host này: `seq` đổi hoặc tới mốc ⇒ đọc ảnh chụp bàn (RepeatableRead) ⇒ dựng **góc nhìn từng socket** (lọc lá, §8) ⇒ so với góc nhìn đã gửi socket đó ⇒ gửi **các khung hiệu** theo thứ tự (`psi`, `sd`, `pai`… mỗi việc một khung, hợp đồng §5.4) bằng `SendVersioned` (ô `version`). |
| **Sảnh** (mọi host) | `jg` (phòng `tg`), `lt` (phòng); `lu` lên `/p-7985-lobby` khi số người các nhóm đổi (gộp 1 s). |

Được: chết giữa ván, khởi động lại không mất gì (host mới lấy lease, đọc ván, chạy tiếp theo đồng hồ DB). Giá: mỗi lệnh một giao dịch.

**Bài:** một bộ 52 lá mới mỗi ván. Hai lá mỗi ghế rút lúc chia (RNG mật mã). **5 lá chung rút một lần lúc đóng lượt** (mọi quyết định đã xong
— không quyết định nào còn phụ thuộc), từ các lá chưa ra. Ván thắng vì mọi người bỏ **không rút lá chung** (R18 của họ).

## 4. Luật và tham số

### 4.1 Luật — có nguồn (ảnh luật + client), chỉ cần xác nhận
| # | Luật | Nguồn |
|---|---|---|
| A1 | Mỗi ván chia 2 lá mỗi người được chia; một vòng duy nhất trước flop; hành động duy nhất **Tất tay** (đặt cả ví bàn) hoặc **Bỏ** | IMG1; GD:73-108 |
| A2 | ≥ 2 người tất tay ⇒ 5 lá chung, so 5 lá tốt nhất trong 7; hoà ⇒ chia đều | IMG1–3; trùng R14, R16 họ Poker |
| A3 | Bỏ bài mất phần đã đặt (mù) | IMG1 |
| A4 | Rút tay giữ lại 8 BB; tự rút theo ngưỡng 8–16 BB | GDR:944; ACO; IMG3 |

### 4.2 Luật — chỗ ảnh chưa nói (đề xuất theo Hold'em + họ Poker, chờ duyệt §13)
| # | Luật | Đề xuất |
|---|---|---|
| A5 | Mù | SB = `b`, BB = `2b`, không ante (như R3 họ Poker). Mù **đặt lúc mở ván** (hiện ở pha 1 qua `pid`) — chỉ là ghi, tiền đi lúc quyết toán |
| A6 | Nút, vị trí | như R4–R6 họ Poker: ván đầu của bàn rút ngẫu nhiên; sau đó ghế được chia kế tiếp sau nút cũ; SB sau nút, BB sau SB; **hai người: nút là SB, đi trước** |
| A7 | Thứ tự | từ ghế sau BB vòng tới BB (hai người: SB rồi BB); **mỗi ghế hành động đúng một lần**; mọi người bỏ tới BB ⇒ BB thắng ngay (không lượt) |
| A8 | Tất tay lớn hơn | ví bàn vào nồi trọn vẹn (client hiện vậy); phần không ai theo nổi **trả lại ở pha 5** (`ra`) — `Settlement.Settle` làm đúng điều này (nồi chỉ một người tranh, không phế) |
| A9 | Tất tay nhỏ hơn mù | không xảy ra: mọi ghế được chia có ≥ 8 BB (A11). Người có ví bàn < 8 BB lúc mở ván không được chia (Q4) |
| A10 | Hết giờ | máy **Bỏ** hộ (không có "Xem" trong AOF); ghế đó chuyển **ngồi ngoài** (`so`), ván sau không chia cho tới khi bấm "Quay lại" (Q8) |
| A11 | Tiền để được chia | ví bàn ≥ **8 BB** (= `minAmount`) lúc mở ván — sau bước nạp thêm (Q4) |
| A12 | Rời giữa ván | ghế được chia không rời / đứng lên giữa ván (`ac` không có `0`/`7` ⇒ client tự đăng ký rời) |
| A13 | Chip lẻ, phế | như R16–R17 họ Poker; phế **Q6** |

### 4.3 Tham số — đề xuất (không có số live)
| Tham số | Đề xuất | Vì sao |
|---|---|---|
| Mức (8) — `minAmount` khoá theo client (hợp đồng §6.6) | `minAmount` 4.000 · 8.000 · 16.000 · 32.000 · 160.000 · 320.000 · 800.000 · 1.600.000; **SB/BB = `minAmount`/16 : `minAmount`/8** ⇒ 250/500 · 500/1K · 1K/2K · 2K/4K · 10K/20K · 20K/40K · 50K/100K · 100K/200K | ví dụ ảnh luật 250/500 + "giữ lại 8 × BB"; `minAmount` = 8 BB = đúng mức giữ lại |
| Nhóm bàn | 8 mức × {2, 4} ghế = **16 nhóm**; `groupId` = `"<cỡ><mức>"` (`"21"`…`"28"`, `"41"`…`"48"`) | client cần cả hai tab |
| Bàn trong nhóm | tạo khi cần: vào nhóm ⇒ bàn còn ghế **đông người nhất**; hết bàn trống ghế ⇒ tạo bàn mới; bàn rỗng > 5 phút ⇒ đóng (giữ ≥ 1 bàn mỗi nhóm) | như Xì Hoàng Gia "phòng luôn chạy" |
| `isHot` | nhóm đông người nhất (một nhóm) | `_lastHotRoom` chỉ giữ một |
| Lượt | **15 s** mỗi lượt (`cp` `st:nt`) | `TIME_STATE.PRE_FLOP` 14 + nặn 5–7 s nằm trong lượt đầu |
| Pha 1 / 3 | 1,5 s / 1,5 s | mù 0,5 s; chia ≈ 0,8 s + lật 0,4 s |
| Pha 5 | 2,5 s (có lật) · 1,5 s (thắng vì bỏ) | gom chip 0,55 + chia nồi 0,5 + lật 0,4 |
| Pha 6 | 6 s | ≈ 5,7 s hoạt cảnh |
| Pha 7 | **8,5 s** khi có so bài (≥ 7,97 s ⇒ hoạt cảnh đầy đủ) · **3 s** khi thắng vì bỏ (đường tĩnh ≥ 2 s) | FIN `_showFinish` |
| Pha 8 | 3 s | `TIME_STATE.CONFIRM` 3 |
| Ngồi ngoài | quá **3 phút** (hoặc 10 ván) ⇒ đứng lên (trả ví bàn) + `ep 0019` | thông điệp client có sẵn |
| Ghế ma (mất socket) | ván vẫn chạy (hết giờ ⇒ bỏ ⇒ ngồi ngoài); không socket > 60 s và không trong ván ⇒ đứng lên | như Xì Hoàng Gia |

### 4.4 Tỉ lệ thắng (server gửi, hợp đồng §6.4) — chỉ hiển thị
- **Lúc chia** (`mhc.winRate`, riêng từng người): giá trị của **2 lá của mình** đấu với (số người được chia − 1) tay ngẫu nhiên — Monte-Carlo
  (`PokerOdds.Share`, 5.000 lần chia, RNG tiêm) — không đọc lá ai khác. `typeRate` 0.
- **Pha 5** (`ohc.winRate`): mọi tay còn bài **đã lật**; lá chung chưa biết ⇒ Monte-Carlo 20.000 bảng trên lá còn lại (đếm hoà theo phần
  chia). Hàm nhận **chỉ** các tay đã lật + lá chết — không có tham số "bảng" (chốt ở kiểu).
- **Pha 6** (`crp`/`crt`/`crr`): sau flop / turn / river — **đếm chính xác** (≤ 990 / ≤ 44 / 1 bảng). `typeRate` 1 + `lightFocus` 1 cho người
  dẫn; 0 cho người khác.
- Số tính **một lần lúc đóng lượt**, lưu theo ván (‰) để mọi host hiện như nhau; `winRate` gửi là % (làm tròn; 0 < x < 1 % gửi `0.5`).

## 5. Lược đồ — `V310_pokeraof.sql` (EF `20261107100000_PokerAof`; so dấu với `origin/main` và prod trước khi tạo)

| Bảng | Cột chính | Ràng buộc |
|---|---|---|
| `game.poker_level` | `game_id, level 1..8, capacity 2\|4, small_blind, big_blind, min_amount, tables_kept` | PK (`game_id, level, capacity`); `big_blind = 2 × small_blind`; `min_amount = 8 × big_blind` (CHECK); seed 16 dòng gid 426 |
| `game.poker_table` | `id, game_id, level, capacity, wire_id (text, "7985"+6 số), status 1 mở / 2 đóng, seq bigint, button_seat, hand_no, created_at, empty_since` | FK level; `uq(wire_id)` |
| `game.poker_seat` (một lần ngồi) | `id, table_id, game_id, seat_no 1..capacity, player_id, machine bool, sat_at, left_at, sitting_out_since, out_hands, auto_cash_out bigint null, last_seen_at, leave_after_hand bool` | **một ghế mở mỗi (bàn, số ghế)**; **một lần ngồi mở mỗi (game, người)** (partial unique `left_at IS NULL`) |
| `game.poker_hand` | `id, table_id, game_id, hand_no, status 0 mở · 1 đang lượt · 2 đã đóng · 3 đã quyết toán · 4 huỷ, small_blind, big_blind, rake_bp, button, sb_seat, bb_seat, board smallint[] null, opened_at, dealt_at, acting_from, turn_seat, turn_ends_at, closed_at, phase_at…, settled_at, collected, rake` | `uq(table_id) WHERE status IN (0,1,2)` (một ván sống mỗi bàn); trigger chỉ-khẳng-định chuyển 0→1→2→3, 0→4; `board` chỉ ghi ở 1→2 |
| `game.poker_hand_seat` | `hand_id, seat_no, seat_row_id, player_id, machine, chips_at_deal, hole smallint[2], action 0 chưa · 1 tất tay · 2 bỏ · 3 máy bỏ (hết giờ), acted_at, committed, odds_deal/odds_show/odds_flop/odds_turn (‰), won, rake, net, chips_after` | PK (`hand_id, seat_no`); `committed ≤ chips_at_deal`; khi đã quyết toán `chips_after = chips_at_deal + net` (CHECK); `action` đổi một lần (trigger) |
| `game.poker_action` | `hand_id, player_id, command_id uuid, kind, at` | PK (`hand_id, player_id, command_id`) — gửi lại cùng lệnh ⇒ trả lời lại, không làm lại |
| `game.poker_stack_move` | `id, seat_row_id, kind 1 mua · 2 nạp thêm · 3 rút tay · 4 tự rút · 5 trả hết (đứng / rời / mời ra / dọn), amount, command_id null, hand_no, key text unique, at` | ghi cùng giao dịch sổ cái; `uq(seat_row_id, command_id)` cho rút tay |
| `game.lease` (426) · `game.game_switch` (426, **ĐÓNG**) · `ledger.account_kind (69,'poker_seat_stack',false,false)` | | |

Trigger chỉ khẳng định (CLAUDE.md §3.3 — không tác dụng phụ ở `BEFORE`). Quyền cột cho `platform_app`. Bảng nào cũng có khoá chính.

## 6. Đường tiền (CLAUDE.md §3 — không thương lượng)

Mọi thao tác tiền: `PostWithinLockedAsync` (khoá tài khoản tăng dần) ⇒ trong callback **cập nhật có điều kiện** dòng ghế / ván (kiểm đúng 1
dòng) ⇒ đọc số dư **trong** giao dịch ⇒ luật thuần ⇒ ghi bút toán + hàng ⇒ một `COMMIT` ⇒ trả lời. Khoá chống trùng dựng **ngoài** vòng thử
lại, từ định danh bền (id lần ngồi, id ván, `commandId`).

| | Thao tác | Tiền | Khoá | Điều kiện dưới khoá |
|---|---|---|---|---|
| M1 | Ngồi (`player-sitdown {seat}` / tự ngồi khi vào nhóm, Q7) | ví chính −`min_amount` ⇒ ví bàn của lần ngồi +`min_amount` (`TableBuyIn` 24) | `pk:buyin:{seatRow}` | công tắc mở (đóng ⇒ `ep 0097`); ghế trống; người chưa ngồi bàn AOF khác; **ví ≥ `min_amount`** (không ⇒ `ep 0001`, chưa ghi gì); chèn dòng ghế + bút toán cùng giao dịch |
| M2 | Nạp thêm (người lái, trước khi mở ván, Q4) | ví chính −(8 BB − ví bàn) ⇒ ví bàn | `pk:topup:{seatRow}:{hand_no kế}` | ghế không trong ván sống; ví bàn < 8 BB; ví chính đủ ⇒ nạp; **không đủ ⇒ M5** (trả hết, đứng lên, `ep 0045`) |
| M3 | Mở + chia (người lái) | **không** | — | `INSERT` ván `WHERE` lease + công tắc mở + không ván sống; mỗi ghế được chia: ví bàn **đọc dưới khoá** ≥ 8 BB ⇒ ghi `chips_at_deal`; mù ghi vào `committed` (SB, BB); lá rút RNG mật mã |
| M4 | Hành động (`player-allin` / `player-fold`, hoặc máy bỏ khi hết giờ) | **không** | `poker_action` (`hand, player, commandId`) | ván trạng thái 1; **đúng lượt** (`turn_seat`) và trước `turn_ends_at` (giờ DB) — sai ⇒ `ep 0047`; tất tay ⇒ `committed = chips_at_deal`; lượt chuyển / kết thúc ⇒ cập nhật có điều kiện |
| M5 | Trả hết ví bàn (đứng lên / rời / mời ra / nạp thiếu / dọn) | ví bàn −toàn bộ ⇒ ví chính (`TableCashOut` 25) | `pk:out:{seatRow}` | ghế **không** trong ván sống (đang trong ván ⇒ đánh dấu `leave_after_hand`, người lái làm sau quyết toán); đóng dòng ghế cùng giao dịch |
| M6 | Rút tay (`player-cash-out {amount}`) | ví bàn −`amount` ⇒ ví chính | `pk:cash:{seatRow}:{commandId}` | ghế không trong ván sống (không ⇒ `ep 3002`); `0 < amount ≤ ví bàn − 8 BB` (không ⇒ `ep 3001`); trả `co` có `pcod` |
| M7 | Tự rút (người lái, pha 8, Q5) | ví bàn −x ⇒ ví chính | `pk:auto:{seatRow}:{hand}` | đã đăng ký và ví bàn > ngưỡng; x theo Q5 |
| M8 | Đóng lượt (người lái) | **không** | — | `1 → 2` khi mọi ghế đã hành động hoặc chỉ còn một người: rút 5 lá (chỉ khi ≥ 2 người tất tay), tính tỉ lệ (§4.4), ghi `board` |
| M9 | **Quyết toán** (người lái, ngay sau M8) | **MỘT** giao dịch `Settle` 21: mỗi ví bàn được chia **±net**; phế ⇒ tài khoản phế (Q6); Σ = 0 | `pk:settle:{hand}` | `2 → 3` câu đầu tiên (quy tắc 18); tính lại bằng `Games.Poker.Aof` từ **lá + hành động đã lưu**; mỗi ví bàn đọc dưới khoá **≥ phần thua** (đúng vì không gì khác được chạm ví bàn khi ghế trong ván sống); sai lệch ⇒ ném (phanh), không trả gì |
| M10 | Huỷ ván | không | — | chỉ từ 0 (chưa chia: lỡ giờ, công tắc đóng) ⇒ 4. Đã chia ⇒ **luôn** chơi tiếp (hết giờ ⇒ bỏ) và quyết toán |

- **Vì sao không ký quỹ ván:** đúng mô hình `TableStack` đã duyệt ở P6 (`THIET-KE-VI-BAN.md`): tiền "đang ở bàn" đã nằm ở ví bàn (tài khoản thật
  trong sổ), quyết toán một giao dịch ròng. Bất biến giữ bằng **khoá + điều kiện**: M1/M2/M5/M6/M7 đều từ chối khi ghế ở trong ván sống
  (đọc dưới khoá dòng ghế, cùng thứ tự khoá với M9) ⇒ giữa chia và quyết toán ví bàn của ghế được chia **không đổi** ⇒ M9 luôn trừ được.
  `CHECK balance ≥ 0` là lưới cuối (đột biến chứng minh).
- **Một người = một tài khoản ví bàn AOF** (chủ = `identity.player.id`, như `PlayerTableStack 3` của P6 — chốt khi viết mã 07/11: một
  người ngồi một bàn của họ một lúc, `uq_poker_seat_player`; giao dịch vẫn tham chiếu **lần ngồi** `31`): không còn ngồi thì ví bàn phải về 0
  (đối soát); ví bàn kẹt ⇒ bộ dọn M5.
- **Phế** vào thẳng `HouseRake` (30) (chốt khi viết mã 07/11): `HouseRakePending` (32) của P6 bị đối soát khoá chỉ cho ván Simms
  (`LedgerReconciler.CardTables` — `CardRakeSql`), dùng nó phải sửa phép kiểm đang live.
- **Lời từ chối** = `ep` mã của client (hợp đồng §5.8) có `commandId` — chưa ghi gì. Kết quả không rõ ⇒ gửi lại **cùng khoá**; khác nội dung ⇒
  `IdempotencyConflictException` ném to (quy tắc 3).
- **Cuộc đua:** mọi thao tác của một bàn xếp hàng trên **dòng bàn** (`FOR UPDATE`, sau khi sổ cái khoá tài khoản tăng dần); M4 đua hết giờ (giờ
  DB quyết); M5/M6 đua M3 (M3 khoá dòng ghế ⇒ một trong hai thấy điều kiện kia); hai socket cùng người xếp hàng trên dòng bàn.
- **Tham chiếu sổ cái:** M9 ⇒ `(27 PokerHand, hand.id)`. M1/M2/M5/M6/M7 ⇒ `(31 PokerSeat, seat.id)` — lần ngồi (lead cấp, Q13; như P6 có
  `TableStackRound 9` + `CardSeat 10`).
- **Đọc lỗi ⇒ ném** (quy tắc 20). Lỗi DB tạm (`DatabaseWork.IsTransient`) ở người lái / người kể ⇒ **Warning**, không Error.

## 7. Người lái, đồng hồ, người kể, sảnh

### 7.1 Đồng hồ (`Games.Poker.Aof.AofClock`, thuần)
Mọi mốc là cột của dòng ván, pha = hàm của đồng hồ DB. Mở ván (M3) ghi `opened_at` (pha 1), `dealt_at` (pha 3), `acting_from` (pha 4) + lượt
đầu (`turn_ends_at`). Mỗi M4 ghi lượt kế. Đóng (M8) ghi pha 5/6/7/8 (`showdown_at`, `result_at`, `finish_at`, `confirm_at`, `ends_at`) theo
§4.3 — biết hết lúc vào pha 5. Bộ canh client (`nt` + 1 s, hạn lượt + 2 s) ⇒ người lái chạy mỗi 200 ms, người kể đánh thức theo mốc.

### 7.2 Lượt
`cp` = người tới lượt + `st:nt`; mỗi lượt mới gửi `ptu` (hợp đồng §5.4) với `cs` pha 4 có `nt` = hạn lượt (để bộ canh chờ đúng). `ac` của người
tới lượt = `5,6` (+ `0`? không — trong ván không rời được); người khác còn bài chưa tới lượt = `1,2` (đặt trước); người đã hành động / không
được chia = `7`/`0`… theo A12. Người đặt trước tự gửi lệnh khi thấy `5,6` (client).

### 7.3 Pha 5–8
- **≥ 2 người tất tay:** 5 (`ohc` lật tay còn bài + `winRate` + `sp` + `ra`) → 6 (`cc` + `crp/crt/crr`) → 7 (`mwa/pwa/wpd/cw/cl`) → 8.
- **Còn một người:** 5 (`ra` trả phần không ai theo; **không lật**) → 7 (`cw` = `"<eid>|0|-2|"`, không sức bài) → 8.
- Khung pha 7 chỉ gửi khi ván **đã quyết toán** (trạng thái 3, quy tắc 19); quyết toán chậm (phanh) ⇒ dừng ở pha 6 (bộ canh client ⇒ Panic ⇒
  `glt` ⇒ `msp` khi xong).

### 7.4 Sảnh, vào / ra bàn
- `jg`: phòng `{"7985": {tg}}` (trực tiếp, không `.data`), `extendData.mdu {av, dn, env: 1, eui, mn}`, `extendData.cma`; người đang ngồi một
  bàn ⇒ `userInfo.tableId` (vào thẳng bàn — nối lại).
- `client-join-table-request {tableGroupId}` / `client-quick-join-table-request` (nhóm cao nhất mà ví ≥ `minAmount`, ưu tiên bàn 4) /
  `client-join-table-with-id-request {tableId}`: một giao dịch — công tắc mở, chọn bàn (§4.3), **tự ngồi** ghế trống đầu tiên nếu ví đủ (Q7),
  không thì xem; đang ngồi bàn khác ⇒ trả bàn cũ ⇒ `jt` / `qjt` (`cId`) với góc nhìn ván đang chạy (vào giữa ván: ngồi chờ, ván sau mới chia).
- `client-leave-table-request`: không trong ván ⇒ M5 + đóng ghế + `lt` có phòng; trong ván ⇒ `ep 0017` (client tự đăng ký rời).
- `lu` (gộp 1 s): `tg` các nhóm đổi số người, ghi cả ở gốc và `data["7985"].data` (hợp đồng §5.2).

### 7.5 Người kể — khung hiệu
Góc nhìn của một socket = (bàn, ghế, các người, ván hiện tại theo đồng hồ, lá được thấy, `ac`). So với góc nhìn đã gửi: mỗi việc mới thành
**một khung** mang tên pha hiện tại, theo thứ tự xảy ra (ngồi `psi` — một người một khung; đứng `sd`; ngồi ngoài `so`; quay lại `sr`; hành
động `pai`; lượt `ptu`; đổi pha ⇒ khung pha mới với các ô của pha). Vào bàn / `msp` ⇒ ảnh chụp đầy đủ (hợp đồng §5.3). Không bảng sự kiện
— hiệu tính từ trạng thái (như Xì Hoàng Gia `le`).

## 8. 🔴 Lá úp — bảo đảm phía server

Bộ dựng khung nhận một `Viewer` (ghế của socket hoặc người xem) và **ném** nếu được trao lá chưa được phép (chốt ở kiểu dữ liệu):

| Thứ | Người nhận thấy khi |
|---|---|
| 2 lá của mình | từ pha 3 (`mhc`) |
| 2 lá người khác | người đó còn bài (tất tay) **và** pha ≥ 5; người bỏ bài và người thắng vì mọi người bỏ: **không bao giờ** |
| 5 lá chung | pha ≥ 6 (chỉ khi có so bài) |
| tỉ lệ lúc chia | chỉ người đó, tính từ 2 lá của họ |
| tỉ lệ pha 5–6 | cùng lúc với lá đã lật / bảng |
| ví bàn người khác (`ps[3]`) | giữa ván hiện **ví lúc chia − đã đặt** (không lộ kết quả trước pha 5/7) |

Kiểm: **đổi lá úp** (của người khác, và bảng) trong cùng một ván ⇒ mọi khung gửi người nhận trước mốc lật **giống từng byte** (host thật);
đột biến "gửi `mhc` cho người khác", "gửi `cc` ở pha 5" ⇒ đỏ. Bot (§10) nhận đúng góc nhìn người chơi (quy tắc 17) — không "nhìn bài đầy đủ".

## 9. Đối soát, P7b, vận hành

**Đối soát** (`LedgerReconciler.PokerAof.cs`, thêm cuối enum `ReconciliationReport`):
1. Ván đã quyết toán: Σ net + phế = 0; net khớp **tính lại** bằng `Games.Poker.Aof` từ lá + hành động đã lưu.
2. Giao dịch của ván chỉ chạm ví bàn của các lần ngồi được chia + tài khoản phế.
3. Ví bàn của một lần ngồi = Σ mua + nạp − rút − trả + Σ net các ván của nó; lần ngồi đóng ⇒ 0.
4. Ví bàn chỉ đổi bởi các giao dịch AOF (không game khác chạm kind 69).
5. Không giao dịch ví bàn nào của ghế xen giữa `dealt_at` và `settled_at` của ván chứa ghế đó (trừ chính M9).
6. Thông báo (không phải vi phạm): ván kẹt ở 1/2 quá hạn; lần ngồi đóng còn tiền (bộ dọn sẽ trả).

**P7b — KHÔNG nén ở bản 1 (chốt khi viết mã 07/11, đổi so với bản duyệt):** danh sách loại nén `ck_compaction_batch_kind` trên main là
`2, 3, 5, 6, 7, 11–23, 25, 26` — **không có 9** (`TableStackRound`): ván ví bàn của P6 (Poker 6, Liêng…) không được nén vì bút toán của chúng
nằm ở ví bàn, không ở ví chính mà `report.round_positions` tính. Đây là quyết định đã có của P6: `THIET-KE-VI-BAN.md` Q-F "Lịch sử chơi và nén sổ cái (P7b) ván mô hình 2 — làm **sau**". Ván AOF cùng mô hình ví bàn ⇒ để ngoài P7b như P6, **không** viết
`V311_pokeraof_compaction.sql`, không đụng chuỗi 5 hàm dùng chung. Nén ván ví bàn (P6 + AOF) là một việc chung về sau. Giao dịch lần ngồi
(`31 PokerSeat`) không bao giờ nén (như `CardSeat 10`).

**Lịch sử chơi ở sảnh nền tảng:** `GameHistory` chỉ đọc bút toán **ví chính** ⇒ ván ví bàn (Poker 6, Liêng, AOF) không hiện ở đó (như hiện
nay); lịch sử ván AOF xem trong game (`history/getPokerHandSummary`, hợp đồng §10). Mua chip / rút (31) là bút toán ví chính nhưng không phải
"ván" (`RoundRef.IsRound` không có 31) — như `CardSeat 10`.

**Vận hành:** công tắc 426 (ĐÓNG trong migration; mở bằng trang Công tắc game); `StatusSql` + `GameStatusCoverageTests` thêm nhánh
`poker_hand`; `HistoryRounds`/`GameHistory` thêm `PokerHand`; `HistoryWords.ServiceOf` 426 ⇒ "Poker AOF"; mã hai chữ đề xuất **`PF`**
(chưa ai dùng — đã đối chiếu TX, SB, BC, XD, RH, AV, SR, KL, BA, TD, BJ, RL, XG, KN, XH, TL, GB, MP, KC, TT, TC, DB, NT). — không cần ở bản 1 (không hiện ở lịch sử sảnh, không có hũ).

## 10. Bot (bước G — sau khi lõi được duyệt)

- **Ai:** người chơi máy trong kho bot game bài (ví chính thật, cùng sổ — quy tắc 5), ngồi bằng **cùng lệnh M1** như người, có `machine = true`.
- **Bao nhiêu:** theo `BotAudience` (độ đầy theo giờ) + cài đặt một dòng gid 426; mỗi nhóm giữ đủ để người vào luôn có đối thủ (bàn 2: một bot
  chờ; bàn 4: 1–3 bot); bot đứng dậy nhường chỗ khi bàn đầy người.
- **Não `AofBrain` (thuần):** bảng tất tay theo **phần trăm sức bài trước flop** (`HoleStrength.Preflop`), số người còn phải hành động, vị
  trí, độ sâu ví bàn (BB) và việc đã có người tất tay chưa; ba mức (mới tập / mốc / cao thủ) như `Skill`. Nhận **chỉ góc nhìn của ghế bot**
  (2 lá của mình + hành động công khai) — không bao giờ lá người khác hay bảng (quy tắc 17).
- **Chạy ở đâu:** host giữ lease 426 (người lái hỏi não khi tới lượt bot, chờ nhịp nghĩ 1–4 s, rồi gửi M4 như một lệnh). Không dùng
  `CardBotDirector` (đọc khung Simms) — bộ điều phối nhỏ `PokerAofBots` trong `Aof/`.

**Đã làm (bước G, 2026-11-07)** — chỗ khác / cụ thể hơn đoạn trên:
- **Cài đặt** `game.poker_bot_settings` (`V312`, EF `20261107101000_PokerAofBots`), một dòng gid 426 **TẮT**: `enabled`, `skill` 1–3 (mặc định 2),
  `waiting_per_group` 0–2 (mặc định 1), `join_*_ms` (2–6 s), `think_*_ms` (1–4,5 s, sàn 300 ms), `hands_*` (8–40 ván rồi rời). Chủ dự án bật bằng
  psql (`UPDATE game.poker_bot_settings SET enabled = true WHERE game_id = 426`) cho tới khi trang admin (bước H) có nút. Đọc mỗi 5 s; **đọc
  lỗi ⇒ đóng**: không bot nào ngồi thêm, bot đang ngồi rời sau ván.
- **Bot chờ:** mỗi nhóm (16) giữ `waiting_per_group` bot ở **bàn không có người** (bàn 2: bàn trống; bàn 4: còn ≥ 2 chỗ) — sảnh hiện có người,
  người bấm nhóm ngồi ngay với bot (chọn bàn "đầy nhất còn chỗ"). **Bàn chỉ có máy không chia ván** (`DealAsync` đòi ít nhất một người) — bot không
  bao giờ đánh với nhau, không có tiền bot–bot.
- **Bàn có người:** bàn 2 ⇒ 1 bot khi 1 người; bàn 4 ⇒ 1 người: 1 bot (2 khi `BotAudience.OfDay` ≥ 0,5), 2 người: 1 bot khi ≥ 0,75, ≥ 3 người: 0
  (`PokerAofBots.Wanted`). Thừa ⇒ bot mới nhất rời (sau ván nếu đang chơi). Tối đa 4 bot ngồi xuống mỗi lần nhìn (2 s).
- **Bot là ai:** kho bot game bài (`ICardBotReserve`: người chơi kind 2 có phiên sống), trừ ai **đang ngồi bất cứ đâu** (bàn AOF hoặc bàn bài
  `game.card_seat`); ví chính ≥ 4 lần tiền vào bàn của mức. ⚠️ `CardBotDirector` (bàn bài, mã chung đang live) **không** loại bot đang ngồi bàn
  AOF — có thể thấy cùng một tên bot ở hai game cùng lúc (không ảnh hưởng tiền: hai ví bàn khác loại, mua từ cùng ví chính có khoá). Ghi cho lead.
- **Nước đi:** khi lượt tới ghế máy, đọc ván, dựng `AofBotView.Of(ván, ghế, lá của chính ghế)` — kiểu dữ liệu chỉ có **một** chỗ chứa lá
  (bài kiểu `AofBrainTests.The_view_holds_no_card_but_the_seats_own_two`; **đột biến (11)** thêm `Hole? Peek` vào `AofSeenSeat` ⇒ đỏ, khôi
  phục ⇒ xanh). Nghĩ `think` tính từ đầu lượt, gửi muộn nhất 2 s trước hết lượt; mã lệnh `bot-{ván}-{ghế}` (gửi lại = đã áp).
- **Não** `AofBrain`: mở tất tay với top 55 % / 38 % / 28 % tay (1 / 2 / ≥ 3 người sau), ví sâu > 12 BB chặt hơn 15 %; theo một người tất tay
  top 36 % (hai: 17 %, ba: 10 %), mỗi người còn sau trừ 7 %, rẻ (≤ nửa nồi, một người tất tay) nới 12 %; Mới tập: sức bài lệch ±0,25 + 10 % tuỳ
  hứng; Cao thủ: gặp tất tay thì so khả năng thắng (trừ 7 % mỗi người tất tay) với giá theo.

## 11. Can thiệp + trang admin (bước H — sau bot)

Hợp lệ theo `TINH-NANG-CHO-PHEP.md`; khuôn `THIET-KE-CAN-THIEP-GAME-BAI.md`:
- **Lúc chia (lá tay):** bias theo nhãn (TEST > BOT > VIP > còn lại) và **set bài một ván** cho một người (mạnh nhất / yếu nhất / đích danh) —
  chọn trong nhiều cách chia ứng viên theo sức bài trước flop.
- **Lúc đóng lượt (5 lá):** **set người thắng** một ván (bảng làm người X thắng trong số người tất tay, nếu có) và **auto thua %** cho người
  thật khi so bài với bot — chọn bảng trong các bảng ứng viên. Can thiệp ở bảng chỉ xảy ra **sau** mọi quyết định (không ảnh hưởng ai đã chọn gì).
- Bảng riêng `game.poker_deal_override` / `poker_deal_bias` / nhật ký `poker_hand.steered` (không dùng `card_deal_*` — FK `card_game` của Simms).
- Hàm ghi `SECURITY DEFINER` thuộc `result_setter`; hàm đọc bảng thuộc `admin_board_reader` (V140). Trang admin "Poker AOF": bàn đang mở,
  ván đang chạy (lá chỉ admin thấy), lịch sử, thống kê lãi lỗ nhà (phế), cần gạt.

**Đã làm (bước H, 2026-11-07)** — chỗ khác / cụ thể hơn đoạn trên:
- **`V313`** (EF `20261107102000_PokerAofLevers`): `game.poker_deal_bias` (dòng 426 ở 0 %, hạng TEST 3 · BOT 2 · VIP 0 · còn lại 0 như game bài),
  `game.poker_hole_order` (mỗi người một lệnh chờ: 1 mạnh nhất · 2 yếu nhất · 3 đích danh `named[2]`), `game.poker_winner_order` (mỗi ván một
  lệnh chờ), trigger chỉ-khẳng-định (lệnh đi một lần từ "chờ"; điều đã đặt không đổi), `game.poker_steer` (cần gạt đã chạy trên ván — không lá
  nào). **Auto thua dùng chung `game.result_control`** (trang "Auto thua", thêm 426). Bias / set bài / huỷ / cài đặt bot: `backoffice_app` ghi
  thẳng (như cần gạt game bài, V093); set thắng qua `game.admin_order_poker_winner` (`result_setter`: phải đọc ván); bảng qua
  `game.poker_admin_table(gid, since)` (`admin_board_reader`, mọi lá). `poker_hand.steered` ghi được lúc chia (GRANT INSERT) và lúc đóng.
- **Cổng lab ở C#** như mọi game: host — `PokerTableStore.LeversOn = IdentityOptions.RegistrationClosed` (đăng ký mở ⇒ mọi ván là rút thường,
  lệnh nằm chờ); admin — `PokerAofAdmin` từ chối cần gạt (bias > 0, set bài, set thắng) khi đăng ký mở (audit `…refused`); huỷ lệnh, bias = 0
  và cài đặt bot luôn được. **Đột biến (12)** bỏ cổng admin ⇒ `Disabled` thành `Ok`, đỏ; **(13)** bỏ cổng host ⇒ lệnh bị áp khi lab mở, đỏ.
- **Lúc chia** (`DealAsync`, cùng giao dịch, dòng lệnh `FOR UPDATE` — huỷ thì chờ ván): lệnh set bài cũ nhất của một người được chia trước; không có
  thì bias ở `percent` % số ván (bài mạnh nhất của ván về hạng cao nhất: `AofDealSteering`, 64 cách chia cho mạnh/yếu nhất).
- **Lúc đóng** (`CloseAsync`): lệnh set thắng của ván — chỉ chọn **bảng** (400 bảng thử) để người đó thắng một mình mọi nồi mình dự; không so bài
  hoặc không bảng nào được ⇒ lệnh vẫn "đã áp", `reached = false` + lý do; không có lệnh thì auto thua `percent` % khi **người và bot cùng so bài**:
  bảng để bot giữ nhiều nhất (`AofBoardSteering.BestFor`). Mọi quyết định đã xong trước đó.
- **Trang admin** "Chỉnh cầu → Poker AOF" (`PokerAof.tsx`): công tắc, auto thua, số ván / phế / người ± / bot ± / ván bị chỉnh trong ngày; form set
  bài (chọn người đang ngồi hoặc id), bias, bot (bật/tắt, sức chơi, số bot chờ, nhịp vào bàn, nghĩ, số ván); mỗi bàn: ghế, ví bàn, ván đang chạy
  với **mọi lá**, nút "Set thắng" cho từng ghế còn bài; lệnh gần nhất (huỷ được); 60 ván gần nhất với cần gạt đã chạy.
- Test: `AofSteeringTests` (6), `PokerLeverTests` (2, PG thật: set bài áp đúng một lần và chỉ khi lab đóng; set thắng bằng bảng; auto thua 100 % trao
  ván cho bot; bảng đọc bằng `backoffice_app`), `AdminDefinerTests` (+2 hàm), `LiveMigrationTests`; client thật + trang admin thật:
  `e2e/pokeraof-steer.mjs` (chạy qua `pokeraof-local.mjs` với `E2E_ADMIN=1`).

### 11.1 Trang admin bản 2 (2026-11-11, chủ dự án: "thiết kế lại, mang chất riêng Poker AOF, hiện đại, có animation, đủ thông tin")

Theo mẫu Sun Rồng bản 2 / Kỳ Lân bản 2 (chủ khen 08/11), nhánh `game/pokeraof-admin` cắt từ `origin/main` `c1a16092`. Cần gạt và quyền **không đổi**
(cùng endpoint, cùng hàm definer, cùng cổng lab); chỉ thêm một hàm **đọc**.
- **Ảnh client** (`public/pokeraof/`, `SOURCES.md` có sha256 từng tệp): 53 lá bài, mặt bàn (nửa trái, ghép gương như client), nền phòng, dấu D/SB/BB,
  10 nhãn kết quả (Mậu thầu … Thùng phá sảnh chúa), 8 huy hiệu mức bàn của sảnh — chép nguyên byte; 20 ảnh đại diện cắt từ atlas `avatar.png`
  theo `avatar.plist` (server chọn `avatar_` + (|id mod 20| + 1)).
- **Mỗi bàn vẽ như client**: mặt bàn, ghế quanh bàn (2 ghế đối diện; 4 ghế bốn phía), ảnh đại diện + nhãn TEST/BOT/VIP…, ví bàn (số chạy), **mọi
  lá lật ngửa** (admin), khả năng thắng lúc chia / lúc lật, dấu D/SB/BB, **vòng đếm giờ** quanh ghế đến lượt (15 s, 5 s cuối nhấp nháy đỏ), nhãn
  "Tất tay / Bỏ bài / Hết giờ", tổng cược giữa bàn, 5 lá chung **lật từng lá**, nhãn kết quả (ảnh client) dưới bài của ghế so bài, người thắng sáng
  + số tiền bay lên, ván bị chỉnh có **dải vàng "ĐÃ CHỈNH · …"**, lệnh set thắng đang chờ có vương miện + dải sọc. Nút "Set thắng" (ghế còn bài,
  ván đang lượt) và "Set bài" (người) hiện khi rê chuột vào bàn (luôn hiện trên màn hình cảm ứng).
- **Lọc bàn**: Đang chơi · Có người · Tất cả; theo mức (huy hiệu mức).
- **Khối cần gạt** (cột phải, dính khi cuộn): Set bài (chọn người đang ngồi hoặc id; Mạnh nhất / Yếu nhất / Đích danh với **lưới 52 lá ảnh client**
  để chọn hai lá), Lệnh can thiệp (chờ trước, huỷ được, kết quả đạt / không đạt), Bias theo nhãn (thanh trượt %, hạng 0–4 từng nhãn, mẫu "TEST trước"
  / "BOT trước"), Bot (bật/tắt, sức chơi, số bot chờ mỗi nhóm, số ván, giây vào bàn, giây nghĩ; số bot đang ngồi / ngồi chờ / chơi với người).
- **Hôm nay** (`game.poker_admin_day`, **V314**, EF `20261111100000_PokerAofAdminDay`, chủ `admin_board_reader`, chỉ đọc; trang đọc 15 s/lần):
  phế, người ±, bot ±, ván bị chỉnh theo từng cần gạt; biểu đồ cộng dồn 10 phút một điểm (phế, người, bot; rê chuột xem từng mốc); theo mức bàn;
  người chơi hôm nay (Người / Bot: ván, thắng, tất tay, phế đã trả, ±).
- **Lịch sử 60 ván**: lọc Tất cả / Bị chỉnh / So bài / Có người, tìm theo tên / id / số ván; bấm một ván ⇒ mở lại **cả bàn** của ván đó (mọi lá,
  bảng, nhãn kết quả, cần gạt đã chạy) + chi tiết từng ghế.
- Chuyển động tắt khi máy bật "giảm chuyển động". Auto thua vẫn chỉ chỉnh ở mục **Auto thua** (chỉ hiện % ở đầu trang).
- Kiểm: build SPA; `PokerLeverTests` (thêm phần đọc ngày), `AdminDefinerTests` (+`poker_admin_day`), `LiveMigrationTests`; trang thật + client thật
  `e2e/pokeraof-steer.mjs` (đã đổi theo giao diện mới: đọc lá bằng `alt` của ảnh, nút theo `data-player`, lưới lá theo `data-card`).

## 12. Plan — mỗi bước: việc → verify (hiện vật) + đột biến

Chủ dự án muốn tập trung viết mã: chỉ chạy lớp test của phần mình đổi, tuần tự (`-parallel none`), PG thật `C:\pg-test` cổng 55433; đột biến
tối đa ~12, chỉ ở mã tiền và lá úp mới; soát đối kháng 1 vòng (vòng 2 chỉ khi có lỗi cao về tiền).

| Bước | Việc | Verify (hiện vật) | Đột biến |
|---|---|---|---|
| **A** | Hai tài liệu này + câu hỏi §13 | chủ dự án duyệt | — |
| **B** | Luật thuần `Games.Poker/Aof/`: thứ tự, mù, nút, lượt, hết giờ, đóng, quyết toán (gọi `Settlement.Settle`), tỉ lệ (§4.4), đồng hồ, đổi mã lá dây ↔ `Card` | test đơn vị + **vài nghìn ván ngẫu nhiên** (chạy < vài giây — chỉ thị "test cơ bản" 07/11): Σnet + phế = 0, ví bàn ≥ 0, chip lẻ có chủ, nồi phụ khớp bộ cắt nồi viết lại bằng tay, mỗi ghế hành động ≤ 1 lần; 52 lá đổi mã hai chiều; `Games.Poker.Tests` **giữ nguyên số bài xanh**; `GameRulesPurityTests` | — |
| **C** | `V310` + kho tiền + kho ván (M1–M10) | PG thật: gửi lại cùng khoá ⇒ "đã áp"; khác nội dung ⇒ ném; đua (rút ⇄ chia, đứng ⇄ quyết toán, hai quyết toán, hành động ⇄ hết giờ, hai socket một người); chết giữa đóng và quyết toán ⇒ host mới làm tiếp cùng khoá; `COUNT(*)` bút toán | (1) bỏ điều kiện "không trong ván sống" ở rút ⇒ đỏ; (2) quyết toán không có điều kiện trạng thái ⇒ trả hai lần ⇒ đỏ; (3) bỏ `CHECK` ví bàn ≥ 0 + rút quá ⇒ đỏ; (4) khoá mua chip có thành phần ngẫu nhiên ⇒ trùng tiền ⇒ đỏ; (5) phần dư phế bốc hơi ⇒ Σ ≠ 0 ⇒ đỏ |
| **D** | Host: `PokerAofGame` (cc30 `"7985"`), lệnh (§4 hợp đồng), người lái, người kể + khung hiệu, sảnh `lu` | bài cổng (host thật, socket thật, **nguồn lá tiêm**): bàn 2 thắng vì bỏ; bàn 2 tất tay–so; bàn 4 nồi phụ + chia hoà + chip lẻ; hết giờ ⇒ bỏ + ngồi ngoài + quay lại; nối lại `glt`/`msp` giữa ván; đăng ký rời; rút tay / tự rút / nạp thêm thiếu ⇒ `0045`; gom bài vào ít host; khung chỉ gom **sau khi mọi người đã ngồi** | (6) gửi `mhc` của người khác ⇒ bài byte-giống đỏ; (7) gửi `cc` ở pha 5 ⇒ đỏ; (8) lật tay người bỏ bài ⇒ đỏ |
| **E** | REST `getPokerHandSummary`, `pi`, lịch sử sảnh (`HistoryRounds`), đối soát §9, `V311` nén, công tắc / `StatusSql` + các bài dùng chung | bài REST; đối soát sạch trên dữ liệu bài C/D **và đếm được mục đã kiểm** (đòi có mặt một ván biết trước); nén: ván bị xoá bút toán, vị thế giữ, đối soát vẫn sạch | (9) đổi một net trong DB ⇒ đối soát 1 đỏ; (10) bút toán ví bàn xen giữa ván ⇒ đối soát 5 đỏ |
| **F** | Client thật (Chrome, cục bộ): 2 người, bàn 2 và bàn 4; hướng dẫn thử cho chủ (§17) | ảnh chụp + nhật ký mạng: đủ pha 0→1→3→4→5→6→7→8, nặn bài, tỉ lệ, nồi phụ, rút, tự rút, nối lại; không Panic | — |
| **G** | Bot (§10), migration `V312` nếu cần cài đặt | bàn có bot chơi 1.000 ván trên PG thật, đối soát sạch; não chỉ nhận góc nhìn ghế (bài kiểm kiểu) | (11) đưa lá người khác vào góc nhìn bot ⇒ bài kiểu đỏ |
| **H** | Can thiệp + trang admin (§11), `V313`/`V314` | set bài / set người thắng / auto thua trên PG + client thật + trang admin thật | (12) hàm set bỏ cổng lab ⇒ đỏ |
| **I** | Bàn giao: gộp `origin/main` vào `game/pokeraof`, build cả solution, chạy lại test của làn, đẩy **origin game/pokeraof**, báo lead (phiên "Prompt Game") | build xanh; số test; danh sách tệp dùng chung | — |

Mỗi bước xong: `NHAT-KY.md`, thuật ngữ `CLAUDE.md`, commit tiếng Anh. Không gộp main, không deploy, không mở công tắc, không phát hành client.
**Vá client:** chưa thấy cần (lá bài đủ ảnh `card/0..52.png`, khác Xì Hoàng Gia) — nếu bước F lộ lỗi, vá trên nhánh client `pokeraof/client`.

## 13. Câu hỏi cho chủ dự án (đề xuất ở cột giữa — trả lời "duyệt theo đề xuất" là đủ)

| # | Câu hỏi | Đề xuất | Lựa chọn khác |
|---|---|---|---|
| Q1 | Lưu ván AOF ở đâu? | **Bảng riêng của họ trên cc30** `game.poker_*` (có `game_id`) — người lái/người kể kiểu Xì Hoàng Gia | Dùng `game.card_round` của bàn Simms: phải sống trong rào slot/epoch của `TableHost` (khung Simms, `RoomGateway`), FK `card_table`, mọi bộ đọc `card_*` (admin Game bài, phát lại, đối soát P6) phải hiểu 426 — chạm mã đang live nhiều hơn |
| Q2 | CLAUDE.md §2 bảo "bản thứ hai tới thì tách ngay" — có chuyển mã Poker 6 (`PokerGame`, `PokerBotPlayer`… đang ở tầng họ) vào thư mục bản (`Games/Poker/Simms/`) trong làn này? | **Chưa** — làn này chỉ thêm (đề bài: không đổi Poker 6); AOF ở `Aof/` với tên mang `Aof`; ghi nợ đổi tên Poker 6 thành một việc riêng (thuần đổi tên, chứng minh bằng test của Poker) khi không làn nào đang chạm Poker (`game/poker-bots` đang mở) | Tách ngay trong làn này |
| Q3 | Mức mù / tiền vào bàn | 8 mức §4.3 (250/500 … 100K/200K), **tiền vào bàn = `minAmount` = 8 BB** (client khoá 8 giá trị `minAmount`) | số khác (vẫn phải giữ đúng 8 `minAmount`) |
| Q4 | Ví bàn tụt dưới 8 BB thì sao? | **Tự nạp thêm** từ ví chính lên 8 BB trước ván kế; ví chính thiếu ⇒ trả ví bàn về ví chính, đứng lên, hộp "không đủ tiền để chơi" (`0045` — mã client có sẵn) | không nạp: ghế < 8 BB ngồi xem tới khi tự rời |
| Q5 | Tự rút "khi tiền lớn hơn X" rút bao nhiêu? | rút **phần trên 8 BB** (giống "tối đa" của rút tay) — ở pha 8 | rút phần trên X (giữ lại X) |
| Q6 | Phế | **2 % như Poker 6** trên phần lấy từ người khác, **nhưng không phế ván thắng vì mọi người bỏ** (chỉ mù) | 2 % mọi ván (y hệt Poker 6) · 0 % |
| Q7 | Bấm nhóm / Chơi ngay: tự ngồi hay chỉ xem? | **Tự ngồi** ghế trống đầu tiên (mua 8 BB); ví không đủ ⇒ `0001`, không vào | vào xem, bấm ghế mới ngồi (client có hỗ trợ cả hai) |
| Q8 | Hết giờ | máy **Bỏ** + **ngồi ngoài**; ngồi ngoài 3 phút ⇒ đứng lên (trả ví bàn) + hộp "bị mời ra…" | chỉ bỏ, không ngồi ngoài |
| Q9 | Cỡ bàn | **cả hai**: 2 ghế (solo) và 4 ghế, lượt 15 s | chỉ một cỡ |
| Q10 | Tỉ lệ thắng | theo §4.4 (lúc chia: 2 lá của mình vs bài ngẫu nhiên; pha 5–6 từ bài đã lật) | ẩn lúc chia (gửi `typeRate −1` khi nối lại) |
| Q11 | Bot | **có** (bước G, sau lõi): bot ngồi chờ ở mỗi nhóm theo giờ, não bảng tất tay 3 mức, **không nhìn bài người khác** | bot "nhìn bài" như phần F bot game bài |
| Q12 | Can thiệp | **có** (bước H, sau bot): bias + set bài lúc chia, set người thắng + auto thua % lúc đóng lượt, trang admin riêng | chỉ một phần |
| Q13 | (lead) Tham chiếu sổ cái thứ hai cho **lần ngồi** (mua / nạp / rút) | xin lead cấp **thêm một `LedgerReferenceKind`** (vd. 31 `PokerSeat`) — như P6 dùng hai loại 9 + 10 | dùng chung 27 với một dãy id chung cho ván và lần ngồi (rối, không khuyên) |

### Chủ dự án đã chốt (2026-11-07)
"Duyệt theo đề xuất" — Q1–Q12 theo cột đề xuất. **Q13: lead cấp `LedgerReferenceKind 31 PokerSeat`** (id = `game.poker_seat.id`, các
giao dịch của lần ngồi: mua, nạp thêm, rút, trả hết / dọn ví bàn kẹt). Lead nhắc chỉ thị chủ dự án 07/11: **chỉ test phần cơ bản** (build + các
lớp mình chạm) — chủ dự án thử bằng cách chơi.

## 14. Tệp dùng chung — chỉ THÊM dòng

`CLAUDE.md` (thuật ngữ) · `backend/Dockerfile` (COPY `Games.Poker` đã có — kiểm `tools/test_service_tags.py`) · `Platform.slnx` (dự án test
mới nếu có) · GameHost `Program`/Hosting (`AddPokerAof`) · `LedgerPrimitives` (`PokerSeatStack = 69`, `PokerHand = 27`, + Q13) ·
`LedgerCompactor`, `LedgerReconciler*`, `ReconciliationReport` (thêm **cuối** enum) · `GameSwitches` (`StatusSql`) · `HistoryRounds`,
`GameHistory`, `HistoryWords` · `BackofficeServiceCollectionExtensions`, `AdminGameEndpoints`, `Platform.Admin/web/src` (bước H) ·
`BotAudience` (bước G) · test: `DependencyRulesTests`, `GameRulesPurityTests`, `LiveMigrationTests`, **`GameSwitchTests` (số công tắc)**,
`GameStatusCoverageTests`, **`CardTableSchemaTests` (danh sách `account_kind`)**, `LedgerCompactionTests`, `CompactionWorld`,
`RoundReconciliationTests`, `AdminDefinerTests` · `docs/README.md`, `docs/NHAT-KY.md`. `Games/Cc30/` **không sửa**.

## 15. Rủi ro

| Rủi ro | Giảm |
|---|---|
| Bộ canh client (`nt` + 1 s) gây Panic khi người lái chậm | người lái 200 ms, đánh thức người kể theo mốc; pha ghi sẵn mốc; bài cổng đo độ trễ khung |
| Khung hiệu sai thứ tự / thiếu ⇒ client vẽ sai | mỗi việc một khung, `version` tăng ngặt; bài cổng so chuỗi khung; client thật bước F |
| `Settlement.Settle` là `internal` — đổi chữ ký sau này phá AOF | AOF trong cùng assembly + test so với bộ cắt nồi viết lại; `Games.Poker.Tests` chạy mỗi lần chạm |
| Tỉ lệ Monte-Carlo chậm ở 4 người | 20.000 mẫu ≈ 80.000 lần chấm (~0,1 s), tính một lần lúc đóng; đo ở bước B |
| Nhiều ván nhỏ (AOF nhanh) ⇒ sổ cái phình | nén P7b nhánh 27 (bước E) |

## 16. Thuật ngữ đề xuất (thêm vào `CLAUDE.md` cùng commit mã đầu tiên — sau khi Q1/Q2 được duyệt)

| Tiếng Việt | Trong mã |
|---|---|
| Poker AOF — All-in or Fold (gid 426, cc30 `"7985"`) / bản AOF của họ Poker | `Aof` (`Games.Poker.Aof`, `PokerAofGame`) |
| tất tay / bỏ bài (AOF) / đặt trước | `AllIn` / `Fold` (`AofMove`) / `PreSelected` (`type` của lệnh) |
| ván AOF / ghế trong ván / lần ngồi / ví bàn của lần ngồi | `PokerHand` / `PokerHandSeat` / `PokerSeat` / `PokerSeatStack` (`AccountKind` 69) |
| mức (mù + tiền vào bàn) / nhóm bàn (mức × cỡ) | `PokerLevel` / `TableGroup` (`groupId`) |
| nạp thêm lên 8 BB / rút tay / tự rút / trả hết ví bàn | `TopUp` / `CashOut` / `AutoCashOut` / `CashOutAll` |
| ngồi ngoài / quay lại | `SittingOut` / `ReturnSeat` |
| đóng lượt (rút 5 lá) | `CloseAction` (`Closed`) |
| tỉ lệ thắng hiển thị (lúc chia / pha 5 / sau flop, turn, river) | `ShownOdds` (`DealOdds`, `ShowdownOdds`, `StreetOdds`) |
| khung hiệu (mỗi việc một khung pha) | `DeltaFrame` |
| não bảng tất tay | `AofBrain` (`PushChart`) |

## 17. Hướng dẫn thử cho chủ dự án

Sau khi lead gộp, deploy và mở công tắc (`game-switch 426 open`). Cần **hai tài khoản** (vd. `admingame2` và `admingame3`) trên hai trình
duyệt / hai máy — bàn AOF chỉ chia khi có ít nhất hai người (bot ở bước G sẽ ngồi cùng khi bật). Mỗi tài khoản cần ≥ 4.000 xu cho mức thấp nhất.
Bộ chạy tự động làm đúng các bước 1–9, 12–13 trên máy cục bộ: `e2e/pokeraof-local.mjs` (lần chạy 07/11: 139/139).

| # | Làm gì | Phải thấy |
|---|---|---|
| 1 | Sảnh → biểu tượng **Poker AOF** | 16 nhóm: 2 ghế và 4 ghế × 8 mức (250/500 … 100K/200K), số người đang ngồi mỗi nhóm |
| 2 | Người 1 bấm nhóm **250/500 – 2 ghế** | tự ngồi, ví bàn **4.000** (8 BB), ví chính giảm đúng 4.000; một mình thì ngồi chờ |
| 3 | Người 2 bấm cùng nhóm | cùng bàn; ván tự chia sau ~3 s: dấu SB/BB/nút, **2 lá của mình + % thắng**, lá đối thủ **úp**; thanh đếm 15 s |
| 4 | Cả hai **Tất tay** | lật bài hai bên, 5 lá chung ra dần, % đổi theo từng lá, lá tạo bài thắng sáng lên, nhãn bài ("Thú", "Sám"…); người thắng nhận nồi **trừ phế 2 %** |
| 5 | Ván sau: người đi trước **Bỏ bài** | người kia ăn tiền mù, **không phế**, không lật lá nào |
| 6 | Bật **nặn bài** (nút cạnh bàn) trước ván | lá chia ra úp, kéo để nặn — chỉ là hình, server gửi như cũ |
| 7 | Không bấm gì 15 s | máy bỏ bài hộ, ghế hiện **"Giữ chỗ"**, ván sau không chia cho mình; bấm **"Quay lại"** ⇒ ván sau có mình. Giữ chỗ quá 3 phút ⇒ bị mời ra, ví bàn về ví chính |
| 8 | Tắt mạng vài giây giữa ván rồi bật lại | client tự nối lại, ván đang chơi hiện tiếp đúng chỗ, vẫn bấm được |
| 9 | Nút **Rút tiền** giữa hai ván (hoặc khi đang giữ chỗ) | tối đa = ví bàn − 8 BB; rút xong ví bàn giảm, ví chính tăng đúng số. Giữa ván: client báo không rút được |
| 10 | Trong popup rút: tick **"Tự động rút khi tiền lớn hơn"**, chọn ngưỡng | sau mỗi ván ví bàn vượt ngưỡng ⇒ phần trên 8 BB tự về ví chính |
| 11 | Thua hết ví bàn | ván sau tự nạp lại 8 BB từ ví chính; ví chính không đủ ⇒ về sảnh, hộp "không đủ tiền" |
| 12 | Nút **Lịch sử** | các ván ở bàn (mới nhất trước): lá của mình; lá người khác chỉ khi đã lật lúc so bài; tiền thắng/thua từng người |
| 13 | **Rời bàn** (menu) | ngoài ván: về danh sách nhóm, ví bàn về ví chính; giữa ván: đăng ký rời, rời sau ván |
| 14 | Bàn **4 ghế**, 3–4 người, ví bàn khác nhau (một người đã rút bớt) | nồi phụ: người ví bàn nhỏ thắng chỉ ăn phần mình theo được; chia hoà khi bằng bài |
| 15 | Trang admin → Đối soát | các phép `Poker*` sạch |

**Bot và can thiệp** (trang admin "Chỉnh cầu → Poker AOF"; cần gạt chỉ chạy khi đăng ký đóng — như mọi game):

| # | Làm gì | Phải thấy |
|---|---|---|
| 16 | Khối **Bot**: Bật, Lưu | trong ~10 giây mỗi nhóm ở sảnh có 1 người ngồi chờ (bot); bấm một nhóm ⇒ ngồi cùng bot, ván chia ngay; bot nghĩ 1–4,5 s rồi tất tay/bỏ |
| 17 | Một mình ở bàn 4 ghế | 1–2 bot ngồi cùng (theo giờ trong ngày); bàn chỉ còn bot thì **không chia ván** |
| 18 | Khối Bot: Tắt | bot rời sau ván đang chơi, ví bàn của bot về ví chính của bot |
| 19 | Trong một ván đang chạy, ở thẻ bàn: xem lá | trang thấy **mọi lá** của ván (client người chơi vẫn chỉ thấy lá mình) |
| 20 | Bấm **"Set thắng"** cho người có bài yếu hơn, rồi cả hai tất tay | 5 lá chung ra sao cho người đó thắng; lệnh "Đạt"; lịch sử ván ghi "Set thắng". Nếu có người bỏ bài (không so) ⇒ lệnh "Không đạt · Không so bài" |
| 21 | **Set bài** "Đích danh" A♠ A♥ cho một người | ván kế tiếp của người đó: đúng hai lá ấy trên client |
| 22 | **Set bài** "Mạnh nhất" / "Yếu nhất" | ván kế tiếp: bài rất mạnh / rất yếu (chọn trong 64 cách chia) |
| 23 | **Bias** 100 %, hạng TEST 3 | tài khoản nhãn TEST luôn nhận tay mạnh nhất của ván |
| 24 | Trang **Auto thua** → Poker AOF 100 %, rồi chơi so bài với bot | bot thắng (khi có bảng nào cho bot thắng trong 400 bảng thử); lịch sử ghi "Auto thua" |
| 25 | Huỷ một lệnh chờ | lệnh "Huỷ", ván kế tiếp như bình thường |

Thấy sai: chụp màn hình + giờ + tên tài khoản; số ván (`#n` trên bàn) đủ để tra `game.poker_hand`.
