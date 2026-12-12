# Thiết kế — Cờ Úp (họ game `CoUp`, gid 402, cc30 `"7993"`), luật thuần → tiền + bàn → bot → admin
Ngày: 2026-11-07 · Trạng thái: 🟢 HIỆN HÀNH — **ĐÃ DUYỆT 2026-11-07** (§15, theo đề xuất; admin §11 duyệt 2026-11-10); thiết kế server + plan của làn `game/coup` (`H:\game-coup`, đợt 8). Hợp đồng
dây: `HOP-DONG-CO-UP.md` (viết tắt client ở đó). Chính sách can thiệp: `TINH-NANG-CHO-PHEP.md`.

**Mục lục.** 0 Tóm tắt · 1 Phạm vi · 2 Họ game, dùng lại gì · 3 Kiến trúc · 4 Luật thuần · 5 Tiền (luật) · 6 Lược đồ · 7 Đường tiền ·
8 Bàn, sảnh, người lái, người kể · 9 🔴 Quân úp — bảo đảm phía server · 10 Bot · 11 Admin (can thiệp) · 12 Đối soát, P7b, vận hành ·
13 Kiểm chứng · 14 Plan · 15 Câu hỏi cho chủ dự án · 16 Tệp dùng chung · 17 Rủi ro · 18 Thuật ngữ đề xuất

---

## 0. Tóm tắt

Cờ Úp là **cờ tướng hai người, 15 quân mỗi bên úp** (trừ Tướng), quân úp đi theo loại quân của ô nó đứng rồi lật thành quân thật. Khác mọi game
cc30 đã làm (nhà cái ôm cửa hoặc slot): đây là **người đấu người**, ván dài (tới 20 phút), có đồng hồ cờ, có tiền theo **cách thắng** (quân bị
ăn, thế chiếu bí), và có **thông tin ẩn thật** (không ai — kể cả người cầm quân — biết quân úp là gì tới khi lật).

Sáu quyết định đề xuất:
1. **Họ `CoUp`, một bản** (gid 402, `"7993"`) ⇒ mã bản tạm ở tầng họ (`CLAUDE.md` §2). Luật thuần `Games.CoUp`: bàn, quân, sinh nước, chiếu/bí/ép
   bí, cấm lặp, 60 nước, đồng hồ, **tính tiền** — không I/O, RNG tiêm vào.
2. **Bộ sinh nước của server phải trùng bộ của client** (`XiangqiBoard.ts`): client tự gợi ý nước và tự đi quân trước khi gửi ⇒ lệch một nước là
   client đi được mà server từ chối (hoặc ngược lại). Kiểm bằng **so khác biệt** (differential) với chính mã JS của client trên hàng vạn thế cờ.
3. **Kiến trúc như Xì Hoàng Gia**: DB là sự thật; mỗi lệnh một giao dịch ở host của socket; **người lái** (lease 402) làm việc theo đồng hồ DB
   (hết giờ, hết pha, đuổi); **người kể** ở mọi host dựng khung từng socket. Hạ tầng bàn P6 không dùng được (chỉ nói Simms).
4. **Tiền: giữ 10 × tiền bàn của mỗi người vào ký quỹ ván lúc bắt đầu** (đúng "Cơ chế giữ tiền" của ảnh luật — thua tối đa đúng 10×) và
   **quyết toán MỘT giao dịch** lúc ván kết thúc: người thua trả người thắng, phế 2% vào `HouseRake`, phần còn lại về ví. Không có nhà cái ôm cửa.
5. **Thế xếp quân úp** rút bằng RNG mật mã lúc bắt đầu ván, lưu ở dòng ván, **không bao giờ ra dây/log/REST** — chỉ danh tính của quân **đã lật**
   (và quân bị ăn theo luật Q2) mới ra.
6. **Thứ tự giao:** luật thuần → lõi tiền + bàn (chơi được người–người bằng hai tài khoản) → bot (để chủ dự án chơi một mình) → admin.

## 1. Phạm vi

- **Lõi (bản 1):** sảnh (dòng theo mức × thời gian, chơi nhanh, tạo bàn riêng có mã, tra mã), bàn 2 ghế, sẵn sàng / tự sẵn sàng / xác nhận sẵn
  sàng, ván cờ đủ luật (đi, lật, ăn, chiếu, chiếu bí, ép bí, cấm chiếu nháy, cấm dọa bắt, 60 nước, cầu hoà, xin thua, hết giờ), đồng hồ cờ có phạt
  ×2/×3, quyết toán, tái đấu / tự tái đấu, rời bàn / đăng ký rời, nối lại (`glt`), `sync-time`, chat, ví cc30 + `310` sảnh, REST lịch sử + chi
  tiết + xem lại, `action/invite` (trả 200 rỗng), "lịch sử chơi" ở hồ sơ, công tắc 402 (migration chèn **đóng**), đối soát, nén P7b.
- **Sau lõi (giai đoạn 2):** bot ví (kind 2) ngồi vào bàn chờ của người, não tìm nước ba mức (§10).
- **Sau nữa (giai đoạn 3):** trang admin + cần gạt can thiệp (Q14 — chỉ hỏi hình dạng, không hỏi "có được phép").
- **Không làm:** hũ (client không có), `cmd 29`/`merge-table-request` (ghép bàn đã do server làm lúc vào nhóm), thống kê / top thắng / danh sách
  người / last result (client không gọi — hợp đồng §9.3), khán giả (client không có).

## 2. Họ game, dùng lại gì

| Lấy từ | Dùng lại | Không dùng lại — vì sao |
|---|---|---|
| **Đường cắm cc30** (`Games/Cc30/`) | `ICc30Game`/`ICc30Seat`, `Cc30Session` (`SendVersioned`, `SendChannel`, `SendPrivate`, chat), `Cc30Clock` (game **tự gọi `Observe`**), `Cc30Bus` (ví), `Cc30Sockets`, `Cc30Rest.AuthenticatedAsync` | — (chỉ thêm dòng đăng ký) |
| **Xì Hoàng Gia** (khung BT gần nhất) | khuôn session (vào game → sảnh/bàn, `glt`, rời, chat, watch), khuôn `Watch` (version + chống trùng + chống bản đọc cũ), vòng người kể (`seq` + mốc kế + chạm ghế), vòng người lái + lease, khuôn store (`CommandAsync`, `BumpAsync`, khoá dòng bàn, ngoại lệ `Refused`/`TransitionRefused`/`LockListOutdated`), khuôn đối soát + nhánh P7b | tên dây (7993 dùng **tên dài** + `commandId` — hợp đồng §3), luật, `tl` 5 ô (7993 có 8 ô), bàn solo, cược |
| **Sổ cái** | `PostgresLedger.PostWithinLockedAsync`, `EnsureAccountAsync`, `IdempotencyKey`, `AccountKind.HouseRake` | — |
| **Bot game bài** (`THIET-KE-BOT-GAME-BAI.md`) | ý tưởng nhịp nghĩ như người, kho bot ví kind 2, tách não thuần khỏi người điều phối | `CardBotDirector` (đi qua phòng Simms, không có đường cc30) |

**Họ `CoUp`** (tên riêng của game — ngoại lệ được phép của `CLAUDE.md` §2): `Games.CoUp`, bảng `game.coup_*` có `game_id`,
`AccountKind.CoUpRoundEscrow = 71`, `LedgerReferenceKind.CoUpRound = 29` (số lead cấp). Bản `7993` (gid 402) tạm ở tầng họ
(`Platform.GameHost/Games/CoUp/`). Migration V330–V339, dấu EF từ `20261107120000` (đổi sang `20261107150000`+ lúc gộp main `b52caa0`: prod đã tới `140000`).

## 3. Kiến trúc

```
                         PostgreSQL — sự thật duy nhất
 game.lease(402) · game.game_switch(402) · game.coup_table · _seat · _round (thế xếp úp) · _move · ledger.*
       ▲ chuyển trạng thái có điều kiện       ▲ mỗi lệnh một giao dịch                  ▲ đọc ảnh chụp bàn (~250 ms + đánh thức)
 ┌─────┴──── host giữ quyền lái 402 ──────────┴────────────────────┐   ┌──── host khác ──────────────┐
 │ CoUpDriver: hết pha (9→7→1, 5→6→0/7) · hết giờ nước (HG) · đuổi   │   │ lệnh của socket host này     │
 │   chờ quá hạn · quyết toán ván đã kết thúc · dọn ghế ma            │   │ CoUpNarrator (khung từng     │
 │ lệnh của socket host này · CoUpNarrator · sảnh (presence lobby)    │   │   socket, sync-time, sảnh)   │
 │ Cc30 (không sửa) ──► Sicbo │ Kim Tài │ … │ Xì Hoàng Gia │ **Cờ Úp** │   └─────────────────────────────┘
 └─────────────────────────────────────────────────────────────────┘
       sau COMMIT: outbox ⇒ worker ⇒ PlayerBalancesChanged ⇒ 310 (sảnh nền tảng) + wallet-updated (cc30)
```

| Ai | Làm gì |
|---|---|
| **Lệnh** (host của socket) | mở giao dịch; khoá dòng bàn rồi dòng ván; đọc **trong** giao dịch; gọi luật thuần; ghi; `seq++` của bàn; `COMMIT`; đánh thức người kể; **trả lời sau COMMIT** (khung người có `commandId`, hoặc `error-pushed`). |
| **Người lái** (lease 10 s / gia hạn 2 s / tự rào 6 s, khuôn Xì Hoàng Gia) | chỉ việc theo đồng hồ DB, mỗi việc một cập nhật có điều kiện có rào lease; quyết toán ván `Ended`. |
| **Người kể** (mọi host) | bàn có socket ở host này: `seq` đổi hoặc tới mốc ⇒ đọc ảnh chụp ⇒ dựng **khung bàn** (presence, chung) và **khung người** (private, riêng từng ghế — §9) ⇒ gửi; `sync-time` mỗi 3 s ở pha 1; dòng sảnh lên `/p-7993-lobby` khi số người các nhóm đổi (gộp 1 s). |

Được: chết giữa ván, khởi động lại không mất gì (đồng hồ ở DB; host mới lấy lease chạy tiếp). Giá: đồng hồ cờ vẫn chạy trong lúc khởi động lại
(vài giây) — chấp nhận ở sandbox.

## 4. Luật thuần — `Games.CoUp` (chỉ tham chiếu `Platform.Core`)

### 4.1 Bàn, quân, thế xếp
- `Square` 0..89 (= cột + 9 × hàng, như dây); `Side.Red` = đội 1 = đi trước = hàng 0–4; `Side.Black` = đội 2.
- `PieceKind` 1..7 (mã dây); quân úp là **dữ kiện của ô**: `Hidden(origin)` — đi theo `OriginKind(square)` (thế chuẩn), danh tính thật nằm ở
  `Arrangement` (không thuộc thế cờ công khai).
- `Arrangement` = với mỗi bên, hoán vị 15 quân (2 Sĩ, 2 Tượng, 2 Mã, 2 Pháo, 2 Xe, 5 Tốt) lên 15 ô gốc không phải Tướng; rút bằng **xáo
  Fisher–Yates trên `IRandomSource`** (tiêm vào; host dùng `RandomNumberGenerator`).
- Tách **thế công khai** (`Board`: ô → {bên, loại hiện, úp hay không}) khỏi **sự thật** (`Arrangement`). Sinh nước, chiếu, bí **chỉ cần thế
  công khai** (quân úp tính theo loại gốc ô) ⇒ cùng một hàm cho server, bot (không thấy sự thật) và test so khác biệt với client.

### 4.2 Sinh nước — đúng như `XiangqiBoard.ts` (hợp đồng §2.3)
Quân úp theo loại gốc ô (Sĩ úp bị giới hạn cung); Sĩ/Tượng đã lật không giới hạn cung/sông; Tốt theo hướng bên, qua sông mới đi ngang; Pháo,
Xe, Mã, Tướng như cờ tướng; bỏ nước làm tướng mình bị chiếu hoặc lộ mặt tướng. **Chiếu** = một quân đối phương (úp tính theo loại gốc ô) đi được
tới ô tướng. **Bí** = bị chiếu + không còn nước; **ép bí** = không bị chiếu + không còn nước — cả hai: bên tới lượt **thua** (ảnh LC2).

### 4.3 Một nước đi (`Round.Play`)
Kiểm: đúng lượt, nước có trong `LegalMoves`, không phạm cấm lặp (§4.4). Áp: quân đi; nếu nó úp ⇒ **lật** (danh tính từ `Arrangement`); nếu ô
đích có quân ⇒ ăn (ghi loại thật của quân bị ăn — với quân úp lấy từ `Arrangement`, §9). Sau nước: tính `bs` (0/1/2/3) cho bên kia, hoà 60 nước
(§4.5), đổi lượt. Kết quả là `PlayedMove` (ô cũ, ô mới, loại thật, có lật, quân bị ăn, chiếu, kết cục nếu có) — thứ store ghi và người kể dựng
khung.

### 4.4 Cấm lặp — định nghĩa đề xuất (Q6), áp ở server, client không biết
- **Chiếu nháy** (`drs = "0043"`): từ chối nước của bên P nếu nó **chiếu** bằng một quân X và **thế cờ công khai sau nước** đã xuất hiện **2 lần
  trước đó** trong chuỗi nước chiếu **liên tiếp** của P bằng chính X (lần thứ 3 bị cấm). Chuỗi đứt khi P đi một nước không chiếu.
- **Dọa bắt** (`"0044"`): từ chối nước của P nếu sau nước đó có một quân Y của đối phương (không phải Tướng) **bị quân P tấn công** và Y đã bị tấn
  công liên tục sau **6 nước liền trước** của P (nước thứ 7 bị cấm). "Tấn công" = có nước hợp lệ của P ăn được Y. Chuỗi của Y đứt khi sau một
  nước của P, Y không còn bị tấn công (Y chạy, bị chắn, hoặc được đổi).
- **Không bao giờ để kẹt:** nếu mọi nước hợp lệ của P đều phạm cấm lặp thì cho đi (cấm lặp không được biến thành ép bí giả).
- 🔴 **Nước lật quân không bao giờ bị cấm lặp** (soát đối kháng 2026-11-07, H1): quân đó dọa bắt hay chiếu ai tuỳ loại **thật** của nó, mà lời từ
  chối để quân vẫn úp ⇒ `0044` sẽ cho chính chủ quân (và đối thủ không) biết quân úp là gì mà không cần đi (trái §9). Nó cũng không thể lặp thế cờ
  (ô xuất phát chưa từng trống). Đi xong thì nó được tính vào chuỗi như mọi nước (lúc đó loại đã lộ); lối thoát "mọi nước đều phạm" coi nước
  lật luôn được đi ⇒ câu trả lời không phụ thuộc quân úp.

### 4.5 Hoà, xin thua, hết giờ
- **60 nước** (`H60`): 60 nước đi liền (mỗi bên 30) **không có quân bị ăn** ⇒ hoà ngay sau nước thứ 60 (lật không tính là ăn) — Q7.
- **Cầu hoà** (`CH`): bên P được xin khi đang ở pha chơi, **đã bị ăn ≥ 5 quân**, chưa xin lần nào trong ván, không có lời xin đang chờ ⇒ `ac` có
  `"xh"`. Lời xin chờ tới khi bên kia trả lời, hoặc **bên kia đi một nước** (coi như từ chối), hoặc 30 s — Q8.
- **Xin thua** (`XT`), **hết giờ** (`HG`), **bỏ đấu** (`TB`, Q10) ⇒ thua ×10 (§5).

### 4.6 Đồng hồ — `CoUpClock` (thuần)
Quỹ giờ mỗi bên `bank` (300 000 / 600 000 ms), hạn nước `turn` (30 000 / 60 000 ms), hệ số phạt `rate` (2 / 3). Một lượt trôi `e` ms tiêu
`e` nếu `e ≤ turn`, không thì `turn + (e − turn) × rate`. Hết quỹ lúc `start + (bank ≤ turn ? bank : turn + ⌈(bank − turn)/rate⌉)`. Dây:
`ap = id:start:start+turn:start+bank:rate`, `op = id:bankKia` (hợp đồng §6.4). Mọi mốc tính từ **đồng hồ DB**.

### 4.7 Ký hiệu nước (lịch sử) — `Notation`
Như ảnh HD4 + hợp đồng §9.2: `h2-e2=P` (quân úp lật), `Pe2/e1` (quân đã biết); `.` tấn, `-` bình, `/` thoái **theo hướng của bên đi**; cột chữ
`a..i` = cột 8..0. Mỗi nước 5 trường `<ký hiệu>:<ms trận>:<ms còn lại>:<bs>:<mã quân bị ăn>`.

### 4.8 Bằng chứng
Test thế cờ biết trước (mỗi loại quân, quân úp ở từng loại ô, lộ mặt tướng, chiếu bằng quân úp, bí, ép bí, Pháo lồng); **so khác biệt với
`XiangqiBoard.ts`** (§13.2); **hàng vạn ván ngẫu nhiên** tới kết thúc với bất biến (số quân bảo toàn, quân úp chỉ ở ô gốc, hai tướng không đối mặt
sau nước hợp lệ, mỗi ván dừng ≤ giới hạn nhờ 60 nước, `Arrangement` mỗi bên đúng 15 quân đúng loại).

## 5. Tiền (luật) — `CoUpPayout` (thuần), mọi hệ số × tiền bàn `S` (xu nguyên), phần vạn

| Phần | Công thức (ảnh LC4–LC5) |
|---|---|
| Giá quân (ăn quân) | Xe 7 500 · Pháo 3 000 · Mã 3 000 · Sĩ 2 000 · Tượng 2 000 · Tốt 1 000 (phần vạn của `S`) |
| Tiền ăn quân của A | `cap(Σgiá quân A ăn − Σgiá quân đối thủ ăn, ±4S)` |
| Tiền chiếu (chỉ khi `CB`) | `min(5S, Σ thế chiếu + Σ quân tham gia)`; thế: **Pháo lồng** 5S, **Xe-Pháo-Mã** 5S; quân: Mã S · Pháo S · Tướng 1,5S · Xe 1,5S · Tốt 2S · Sĩ 2S · Tượng 2S |
| Ép bí (`EB`) | tiền chiếu = 5S |
| Thắng `CB`/`EB` | `G = S + max(0, ăn quân của người thắng) + tiền chiếu` (≥ S, ≤ 10S) — luật bảo vệ: người thắng không trả ăn quân âm, người thua không nhận ăn quân dương ⇒ cờ bảo vệ `ed[2]` = 1 khi ăn quân của người thắng < 0 |
| `XT` / `HG` / `TB` | `G = 10S` (`sam`) |
| Hoà `H60` / `CH` | `G = |ăn quân|` từ bên âm sang bên dương (Q4: có phế) |
| Phế | `⌊G × 200 / 10 000⌋` vào `HouseRake`; người được nhận `G − phế`; người mất trả `G` |

**Quân tham gia chiếu — định nghĩa đề xuất (Q5)**, trên thế cờ sau nước chiếu bí, tướng bị chiếu `g`:
- **Quân chiếu** = quân người thắng đi được tới ô `g` (quân úp — chỉ có thể là quân chưa đi — tính theo loại gốc ô, cả về tiền).
- **Ô thoát** = các ô trong cung kề trực giao với `g` **không có quân của người thua**.
- **Quân chặn** = quân người thắng (khác quân chiếu) tấn công ít nhất một ô thoát, tính khi `g` đã rời ô của nó; gồm cả **Tướng** người thắng
  khi nó nhìn thẳng một ô thoát (lộ mặt tướng).
- **Pháo lồng** = có một pháo chiếu mà ngòi của nó là pháo kia của người thắng ⇒ 5S, hai pháo không tính lẻ. **Xe-Pháo-Mã** = trong các quân
  chiếu có đủ Xe, Pháo, Mã ⇒ 5S, ba quân đó không tính lẻ. Mỗi quân chỉ tính một lần.
- Dây `tn` = `"<thế/quân chiếu>|<quân chặn>"`, vd. `"PT|B:2"`, `"X|M,B"`, `"XPM"` (hợp đồng §6.10).

Kết quả ghi vào dòng ván (từng phần + chi tiết) để khung, REST và đối soát đọc **cùng một nguồn**.

## 6. Lược đồ — `V330_coup.sql` (EF `20261107150000_CoUp`)

| Bảng | Cột chính |
|---|---|
| `game.coup_table` | `id`, `game_id` (402), `kind` (1 thường / 2 riêng), `code` (4 chữ số, duy nhất trong bàn riêng đang mở), `stake`, `minutes` (5/10), `bank_ms`, `turn_ms`, `speed_rate`, `phase`, `phase_since`, `phase_until`, `seq`, `next_red` (ai đi trước ván sau, có thể NULL = ngẫu nhiên), `status` (mở/đóng), thời điểm |
| `game.coup_seat` | `id` (`SeatRowId`), `table_id`, `player_id`, `host` (bool), `ready`, `auto_ready`, `auto_rematch`, `confirmed_at`, `rematch` (chưa/có/không), `leave_registered`, `touched_at`, `sat_at`, `left_at` — một người tối đa một ghế đang mở (`UNIQUE … WHERE left_at IS NULL`) |
| `game.coup_round` | `id`, `game_id`, `table_id`, `red_player`, `black_player`, `stake`, `bank_ms`, `turn_ms`, `speed_rate`, **`arrangement`** (30 mã, bí mật), `status` (1 Playing · 2 Ended · 3 Settled · 4 Voided), `ply`, `last_capture_ply`, `turn_since`, `red_bank_ms`, `black_bank_ms`, `draw_offer_by`, `draw_offered_red/black`, `result_winner`, `result_reason`, các phần tiền (`table_money`, `capture_money`, `check_money`, `rake`, `total`, `protected`, `check_detail`), `started_at`, `ended_at`, `settled_at` |
| `game.coup_move` | PK (`round_id`, `ply`), `player_id`, `from_sq`, `to_sq`, `kind` (thật), `flipped`, `captured` (thật), `captured_hidden`, `status` (`bs`), `at`, `spent_ms`, `bank_after_ms` |

Ràng buộc: mọi bảng có khoá chính; `CHECK` miền giá trị (pha, trạng thái, ô 0..89, mã 1..7); `arrangement` đúng 30 phần tử, mỗi bên đúng 2/2/2/2/2/5
(trigger `BEFORE` **chỉ khẳng định**); `game.game_switch(402)` chèn **đóng**; `game.lease(402)`; dòng `ledger.account_kind(71)` (ký quỹ, không âm).
Quyền: vai trò runtime đọc/ghi các bảng `coup_*`; cột `arrangement` chỉ đọc qua store (không view công khai nào chọn nó).

## 7. Đường tiền (`CLAUDE.md` §3 — không thương lượng)

| Việc | Giao dịch (một giao dịch DB mỗi việc) | Khoá chống trùng |
|---|---|---|
| **Bắt đầu ván** (pha 9 → 7) | chèn `coup_round` (Playing) + `UPDATE coup_table SET phase=7 WHERE phase=9 AND …` (kiểm 1 dòng) + chuyển **10S từ ví mỗi người** vào `CoUpRoundEscrow(round)` (`TransactionKind.Bet`, tham chiếu `CoUpRound`). Số dư đọc **trong** giao dịch dưới khoá (`PostWithinLockedAsync`, khoá theo `account_id` tăng dần); thiếu ⇒ từ chối cả giao dịch, không ghi gì ⇒ `0049` cho người thiếu, `0050` cho người kia, bàn về pha 0 | `coup:start:<roundId>` (id ván lấy trước, ngoài vòng thử lại) |
| **Nước đi / xin thua / đồng ý hoà / hết giờ** | không tiền; `UPDATE coup_round … WHERE id=… AND status=1 AND ply=<đã đọc>` (kiểm 1 dòng) — nước đi và hết giờ **đua nhau đúng một bên thắng**; ván kết thúc ⇒ `status 1→2` + kết quả + các phần tiền tính bằng `CoUpPayout` | — |
| **Quyết toán** (người lái, hoặc host vừa kết thúc ván — ai tới trước) | `TransactionKind.Settle`: câu đầu `UPDATE … SET status=3 WHERE id=… AND status=2` (kiểm 1 dòng); kiểm ký quỹ **= 20S** (lệch ⇒ `CoUpEscrowMismatchException`, phanh, không trả); chân (từ ký quỹ): người được tiền nhận `10S + G − phế`, người mất tiền nhận `10S − G`, `HouseRake` nhận `phế`; ký quỹ về **0**; tổng bút toán = 0 | `coup:settle:<roundId>` |
| **Huỷ – hoàn** (chỉ lệnh admin / phanh) | `TransactionKind.VoidRefund`: `status 1|2 → 4`, trả mỗi người đúng 10S | `coup:void:<roundId>` |

- Chỉ báo "đã kết thúc + tiền" ra client **sau** `COMMIT` của quyết toán (người kể chỉ dựng khung kết quả khi `status = 3`).
- Kết quả không rõ (timeout lúc `COMMIT`) ⇒ gửi lại **cùng khoá** (người lái quét ván `Ended` mỗi nhịp); không bao giờ khoá mới.
- Ví hiển thị trên bàn (`pi[3]`) = ví chính + phần đang giữ (Q15) — đúng nghĩa "giữ" của bản gốc; `310` sảnh nền tảng vẫn là số dư dùng được.
- Bot (giai đoạn 2) dùng **ví thật** của tài khoản bot kind 2, đi y hệt đường tiền người.

## 8. Bàn, sảnh, người lái, người kể

### 8.1 Sảnh = các **nhóm** (mức × thời gian)
- Mỗi dòng `tl` là một nhóm `<mức>_<phút>` (ô 0 = mã nhóm). `numPlayer` = 1 khi nhóm có bàn đang chờ 1 người, 0 khi không; `percentPlayer` =
  `"<số người đang ở nhóm>|20"` (chỉ trang trí). Chỉ gửi `tl` (hợp đồng §6.1).
- **Bấm dòng** (`client-join-table-by-group-info`): ngồi vào bàn thường đang chờ của nhóm (cũ nhất trước, không phải bàn của chính mình), không
  có thì mở bàn thường mới và chờ. **Chơi nhanh**: Q12. **Tạo bàn riêng**: bàn `kind 2`, mã 4 chữ số rút ngẫu nhiên (duy nhất trong bàn riêng
  đang mở), người tạo là chủ bàn. **Tra mã** ⇒ `lobby-data-update` (`pi` chủ bàn, `ti`). Mọi đường vào kiểm ví ≥ 10S (`0047` khi tạo, `0001`→
  dùng `0049` khi vào) và công tắc 402.

### 8.2 Pha của bàn (đề xuất thời lượng — Q9)
| Pha | Vào khi | Ra khi |
|---|---|---|
| 0 chờ | bàn mở / ván trước xong mà còn 1 người / tái đấu không thành | đủ 2 người **và** cả hai sẵn sàng (tự sẵn sàng mặc định bật) ⇒ 9 · chờ quá **5' (thường) / 10' (riêng)** ⇒ đuổi `0045` |
| 9 xác nhận | — | cả hai gửi `confirm-ready` ⇒ **bắt đầu ván** (§7) ⇒ 7 · quá **10 s** ⇒ ai chưa xác nhận bị đuổi `0070`, người kia về 0 |
| 7 chuẩn bị | ván đã có ký quỹ | **3 s** ⇒ 1 |
| 1 chơi | — | ván `Ended` ⇒ (sau quyết toán) 5 |
| 5 kết quả | ván `Settled` | **15 s** (đếm ngược tái đấu) ⇒ 6 |
| 6 xong | — | **1 s** ⇒ cả hai đồng ý tái đấu và đủ ví ⇒ 7 (ván mới, §7); không ⇒ người từ chối/hết giờ ra sảnh (`client-leave-table-result`), người còn lại về 0 (`MSG_WAITING_REMAKE_NEW_MATCH`); ví < 10S ⇒ `0067` |

Đi trước: ván đầu của cặp ngẫu nhiên (RNG mật mã); sau đó **người thua đi trước**, hoà ⇒ đổi (ảnh LC3).

### 8.3 Lệnh ở pha 1
`client-down-chess-request` (một giao dịch: khoá ván, kiểm lượt + hạn theo đồng hồ DB + `CoUpRound.Play`, ghi `coup_move` + cập nhật ván + `seq++`;
trả `cmd 2` có `commandId` cho người đi, `cmd 2` cho người kia; bị từ chối ⇒ `cmd 2` + `drs`), `client-xin-hoa-request`, `client-confirm-xin-hoa-request`,
`client-xin-thua-request`, `client-quit-info-request` (chỉ ack). Rời bàn giữa ván ⇒ đăng ký rời (client tự làm).

### 8.4 Người lái (lease 402, nhịp 200 ms)
Hết pha theo `phase_until` (bảng §8.2); **hết giờ nước**: ván Playing mà `clock_timestamp() ≥ deadline` của bên tới lượt ⇒ `status 1→2` (`HG`,
điều kiện `ply` không đổi); quyết toán ván `Ended`; đuổi ghế im (pha 0 không ping 60 s); bỏ lời xin hoà quá 30 s. Phanh khi ký quỹ lệch. Drain:
dừng và nhường lease (khuôn Xì Hoàng Gia). Lỗi DB tạm (`DatabaseWork.IsTransient`) ⇒ Warning, không Error.

### 8.5 Người kể (mọi host)
Khung bàn (presence `/p-<tableId>`, `version` = `seq` của bàn): `cs`, `ps`, `bam`/`ma`/`mto`/`tto`, `cmd 1` (thế công khai, `pns`, `bv`, `ml`) khi
vào pha 1/nối lại. Khung người (private, `version` riêng từng socket qua `SendVersioned`): `pi`, `ac`, `wac`, `sard`, `rt`, `tc`, `cmd 2`/`ce`, cầu hoà,
kết quả, `ap`/`op`. `sync-time` mỗi 3 s ở pha 1 (`bv`, `apc`). Người kể chỉ dựng khung từ **thế công khai + những gì người nhận được biết**
(§9); không đọc `arrangement`.

## 9. 🔴 Quân úp — bảo đảm phía server

1. `arrangement` chỉ được đọc bởi **một** chỗ: hàm áp nước của store (lật quân vừa đi, lấy loại quân úp bị ăn, tính tiền). Ảnh chụp bàn cho người
   kể **không có cột này** (kiểu dữ liệu riêng, không có trường thế xếp).
2. Khung bàn: quân chưa lật luôn mã 8. Khung người: thêm đúng những gì người đó được biết — quân **đã lật** (công khai) và, theo Q2, quân úp **mình
   ăn được**. Quân úp của mình bị đối thủ ăn ⇒ mã 8 trong `ce` của mình tới hết ván.
3. Hết ván: `edn` lộ loại thật của **mọi quân bị ăn** cho cả hai (ảnh kết quả cần để tính tiền); quân chưa từng đi và chưa bị ăn **không bao giờ**
   lộ — kể cả REST lịch sử (chuỗi `history` chỉ có `=Tên` lúc lật và mã quân bị ăn, đúng như client xem lại).
4. Không log, không lỗi, không metric nào mang `arrangement` hay loại thật của quân úp. REST chi tiết chỉ trả ván `Settled`/`Voided`.
5. Bot (giai đoạn 2) nhận **đúng khung người** của ghế nó (quy tắc 17) — không có đường nào từ bot tới `arrangement`.
6. Bằng chứng: bài host quét **mọi khung** gửi tới từng socket của một ván kịch bản (thế xếp tiêm vào) và đòi không khung nào chứa loại thật của quân
   chưa được phép biết (đếm số khung đã quét, đòi có mặt khung lật biết trước); bài log; đột biến (gửi mã thật thay 8; gửi loại quân bị ăn cho
   người bị ăn) phải làm bài đỏ.

## 10. Bot (giai đoạn 2 — sau lõi, chờ Q13)

- **Ghế:** bot ví kind 2 (kho bot sẵn có), ngồi vào **bàn thường đang chờ một người** sau 3–10 s (người ngồi trước); không vào bàn riêng; tái đấu theo
  xác suất; rời sau 1–5 ván. Không cần socket: người điều phối gọi store như một người chơi và nhận **khung người** của ghế mình.
- **Não** (`Games.CoUp.Bots`, thuần, chỉ nhận thế công khai + những gì ghế biết):
  - **Mới tập**: nước hợp lệ ngẫu nhiên, ưu tiên ăn quân không mất quân.
  - **Mốc**: alpha-beta lặp sâu dần có giới hạn thời gian, tìm yên tĩnh (ăn quân); quân úp đánh giá bằng **giá trị kỳ vọng của túi quân chưa lật**
    của bên đó (túi = 15 quân trừ quân đã lật và đã biết bị ăn); nước lật = giá trị kỳ vọng.
  - **Cao thủ**: Monte-Carlo **hoá giải thông tin ẩn** — rút N thế xếp phù hợp với những gì ghế biết, chạy alpha-beta trên từng thế, chọn nước
    có điểm trung bình tốt nhất.
- **Nhịp nghĩ** như người: theo độ khó của thế (số nước, đang bị chiếu, có ăn quân), luôn đi trước hạn nước − 3 s (không ăn phạt ×2/×3).
- Bằng chứng: Mốc thắng Mới tập ≥ 90% trên 200 ván, Cao thủ thắng Mốc > 55%; não không biên dịch được nếu đưa `Arrangement` vào (kiểu đầu vào chỉ
  là góc nhìn ghế); thời gian nghĩ ≤ ngân sách trên máy VPS.

## 11. Admin (giai đoạn 3) — **ĐÃ DUYỆT 2026-11-10** (Q18–Q22 theo đề xuất, §15)

Đã được phép (`TINH-NANG-CHO-PHEP.md` — không hỏi lại chính sách; Q14 đã chốt hình dạng). Mọi cần gạt chỉ đổi **thế xếp** lúc mở ván hoặc **nước đi
của bot** — đường tiền (ký quỹ, quyết toán, huỷ – hoàn) giữ nguyên, đối soát B4 vẫn phải sạch. 🔴 Thế xếp không bao giờ lên dây của client, kể
cả khi cần gạt chạy; chỉ trang admin (vai trò `backoffice_app`, qua hàm `SECURITY DEFINER` của vai trò NOLOGIN) và não bot Siêu cao thủ (trong
tiến trình host) đọc được.

### 11.1 Cần gạt

| Cần gạt | Chạy lúc | Cách làm | Nhật ký |
|---|---|---|---|
| **Bias theo nhãn** (mỗi game một dòng: `percent` 0–100) | `StartRoundAsync`, cùng giao dịch mở ván | hạng nhãn như game bài (TEST 3 · BOT 2 · còn lại 0); hai bên khác hạng thì `percent` % số ván: rút 64 thế xếp bằng RNG mật mã, giữ thế có **chênh sức** lớn nhất cho bên hạng cao (Q19) | `game.coup_rigging` (ván, cần gạt, chênh sức) |
| **Đặt thế xếp ván kế** | `mạnh` / `yếu cho người X`: ván kế của **người X** (bàn nào cũng được — nút ở bàn điền sẵn người); `nguyên 30 chữ số`: ván kế của **bàn**; **một lần** | áp trước bias (đơn của bàn trước, rồi đơn cũ nhất của hai người); chuyển chờ → đã áp bằng `UPDATE … WHERE status = 1` cùng giao dịch mở ván | đơn + `coup_rigging` |
| **Bot Siêu cao thủ** (`skill` 4) | mỗi nước của bot | não nhận **thế xếp thật** (`SeatTruth`, chỉ khi lab đóng; vượt quy tắc 17 có chủ đích, như game bài phần F): tìm kiếm của Mốc sâu hơn (240 000 nút, sâu 8) với mỗi quân lật thành đúng loại thật. Lab mở ⇒ đánh như Cao thủ. Đo 11/11: thắng Mốc 10/10, thắng Cao thủ 10/10 | — |
| **Tỉ lệ nhả** (`give_percent` 0–100) | lúc mở ván (cùng giao dịch, chỉ ván bot – người) | `give_percent` % số ván bot chơi để thua: mọi nước được tìm đủ như Mốc, trong các nước cách nước tốt nhất ≤ 1,5 tốt ("trông tự nhiên") chọn nước kém nhất, không chọn nước thắng ép khi còn nước khác; ván nhả bot không nhận hoà. Đo 11/11: thua Mốc 10/10, hoà Mới tập 10/10 (không bỏ quân lộ liễu ⇒ người không ăn thì hoà, không bao giờ thắng) | `coup_rigging` (cần gạt 5) |
| **Huỷ – hoàn** một ván đang chơi | trang admin ⇒ đơn; người lái (lease 402) thực hiện | `VoidAsync` sẵn có: mỗi người nhận lại 10 lần tiền bàn, khoá `coup:void:<id>` | đơn huỷ |
| **Cài đặt bot** (dòng V332) | đọc lại mỗi 5 s | bật/tắt, mức (1–4), quãng vào bàn, số ván, tỉ lệ tái đấu, trần mức cược, `give_percent` | `changed_at`, người đổi |

**Sức thế xếp** (Q19): `sức(bên) = Σ trọng số ô gốc × giá trị loại quân thật ở ô đó` — trọng số theo ô hay được đi sớm (đo trên 20 000 ván ngẫu nhiên
của `RandomRoundTests`: tần suất ô gốc được đi trong 20 nước đầu), giá trị như não bot (Tốt 1 · Sĩ/Tượng 2,5 · Mã 4 · Pháo 4,5 · Xe 9). "Mạnh cho
X" = thế có chênh sức lớn nhất cho X trong 64 thế rút; "yếu" = nhỏ nhất. Không có "thắng chắc" — Cờ Úp vẫn là cờ.
Số đo 2026-11-10 (phần nghìn ván, hai bên và hai cánh lấy trung bình — chênh nhau < 1 %), chỉ phụ thuộc loại quân gốc của ô: **Pháo 948** ·
Xe 491 · Mã 419 · Tượng 368 · Tốt 278 · Sĩ 228 (`ArrangementLevers.EarlyMoves`). Quân đứng ở ô Pháo gần như luôn ra trận đầu tiên.

### 11.2 Trang admin (mục "Chỉnh cầu → Cờ Úp", giao diện hệ thống như Xì Hoàng Gia)

- **Đang chơi:** mỗi bàn mở — nhóm, hai người (nhãn, ví), pha, ván (`gn`, nước thứ, đồng hồ), **thế cờ** vẽ lại (Q18: kèm loại thật của quân úp
  cho admin), đơn đang chờ của bàn; nút "Đặt thế xếp ván kế", "Huỷ – hoàn ván".
- **Lịch sử ván:** lọc theo ngày/người/bàn; mỗi ván: hai người, kết quả, lý do, tiền (bàn, ăn quân, chiếu, phế), nguồn thế xếp (ngẫu nhiên · bias ·
  đơn), có bị nhả không; **phát lại** từng nước trên bàn vẽ (đã xong ván ⇒ hiện cả thế xếp).
- **Lãi lỗ theo kỳ** (ngày nghiệp vụ): số ván, phế nhà cái, ròng của bot, ròng của người; theo người.
- **Cần gạt:** bias %, cài đặt bot (gồm Siêu cao thủ + nhả).

### 11.3 Lược đồ và quyền (một migration mỗi bước: V333–V336, EF `2026110717xxxx` do lead cấp)

- **V333 `coup_levers` (D1, EF `20261107170000_CoUpLevers`):** `game.coup_bias` (một dòng/game: `bias_percent`, hạng TEST/BOT/VIP/còn lại) ·
  `game.coup_arrangement_order` (`kind` 1 mạnh · 2 yếu cho `player_id` · 3 nguyên văn cho `table_id` + 30 chữ số; `CHECK` đúng bộ quân mỗi bên;
  chờ · đã áp · đã huỷ; một đơn chờ mỗi người và mỗi bàn; trigger chỉ khẳng định "rời chờ một lần, nội dung không đổi") · `game.coup_rigging`
  (nhật ký: ván, cần gạt 1 bias · 2 mạnh · 3 yếu · 4 nguyên văn · 5 nhả, đơn, người, chênh sức Đỏ − Đen; trigger khẳng định ghi lúc ván vừa mở,
  đúng người của ván, đúng đơn đã áp cho ván đó). Không khoá ngoại tới `coup_round` (P7b xoá ván cũ, nhật ký ở lại) ⇒ chuỗi nén không đổi.
- **V334 (D2):** `skill` tới 4, `give_percent`, người đổi ở `coup_bot_settings`.
- **V335 (D3):** hàm đọc `game.coup_admin_*` thuộc `admin_board_reader` (kèm thế xếp — Q18).
- **V336 (D4):** quyền ghi của `backoffice_app` + `game.coup_void_order` (người lái thực hiện `VoidAsync`).
- **Đổi so với bản trình duyệt:** ghi admin đi thẳng bằng `backoffice_app` kèm dòng kiểm toán `BackofficeAudit` **trong cùng giao dịch** (như
  Chắn), không qua hàm `result_setter` — cùng một mẫu với game gần nhất, quyền cột hẹp; không hàm nào của admin đụng sổ cái.

### 11.4 Plan D (mỗi bước: test trên PG thật + đột biến chỉ ở mã thế xếp/tiền mới)

| Bước | Việc | Kiểm | Đột biến |
|---|---|---|---|
| **D1** ✅ | V333 + `ArrangementLevers` thuần (sức thế xếp, chọn mạnh/yếu, bias theo hạng) + áp ở `StartRoundAsync` cùng giao dịch, nhật ký | đơn áp đúng **một** ván; bias chọn thế lợi cho bên hạng cao đúng `percent`; đối soát B4 sạch; ván có đơn vẫn đánh lại được từ nước đi | đơn áp hai lần ⇒ đỏ · bias bỏ qua nhãn ⇒ đỏ |
| **D2** ✅ | Não Siêu cao thủ + nhả (thuần) + người điều phối nối `skill` 4 / `give_percent` | sàn đấu: Siêu cao thủ thắng Cao thủ rõ; ván nhả bot thua nhiều hơn; **quét khung**: thế xếp không lên dây | não 4 nhận thế xếp ở mức 1–3 ⇒ bài kiểu đỏ |
| **D3** ✅ | Đọc admin: bảng, ván, phát lại, lãi lỗ kỳ (hàm `admin_board_reader`) + `CoUpAdmin` + endpoint | bài Identity/Admin như Xì Dách; vai trò không đọc được thứ ngoài hàm | — |
| **D4** ✅ | Ghi admin: bias, đơn thế xếp, huỷ đơn, cài đặt bot, đơn huỷ – hoàn (người lái thực hiện) | huỷ – hoàn trả đúng 10 lần mỗi người, một lần; đơn sai bị từ chối | đơn huỷ chạy hai lần ⇒ đỏ |
| **D5** ✅ | Trang SPA `CoUp.tsx` + e2e admin thật (đặt thế "mạnh cho X" ⇒ ván kế của bàn mở với thế đó; client không thấy gì khác) | e2e admin + client thật | — |

### 11.5 Trang admin bản 2 (2026-11-12; chủ dự án 2026-11-11: "nhìn khá lộn xộn, đơn sơ … thiết kế lại mang chất riêng của Cờ Úp, hiện đại, animation, đầy đủ thông tin, dễ nhìn dễ sử dụng")

- **Khuôn:** mẫu Sun Rồng bản 2 trên mặt hệ thống (sáng, tối, One Dark); **đầu trang gọn** không ảnh, không đoạn giải thích, chữ to (như chủ chốt
  cho Chắn); chất game dồn vào **sân khấu**: nền đêm trăng của client sau bàn cờ, quân, dấu nước đi, chữ thư pháp "Chiếu Tướng", "Bí", "Ép",
  "Thắng", "Hòa", khung + ảnh đại diện (41 ảnh, `public/coup/SOURCES.md` mục bản 2). Không ô auto thua.
- **Chuyển động:** nước đi trượt tới điểm; quân úp lật mặt khi đặt xuống; ăn quân tung vệt mực; chiếu hiện chữ "Chiếu Tướng" rồi tan, tướng bị
  chiếu đỏ rực; ván vừa kết thúc hiện "Thắng" / "Hòa" với tia sáng, dấu "Bí" / "Ép", dải tiền (30 s); bàn chờ hiện "VS". Tất cả tắt khi máy xin ít
  chuyển động.
- **Thông tin:** thẻ bàn (hai người đối mặt, mức, nước, cần gạt); hai ghế (ảnh trong khung client, vòng đếm lượt, quỹ giờ + lượt + hệ số phạt,
  bên, nhãn, IP, ví, ví + két, Cờ Úp trọn đời + tỉ lệ thắng 30 ngày, mọi game, cần gạt của người, lệnh chờ, quân đã ăn và tiền của chúng); ván (nước,
  thời gian, ký quỹ, tiền ăn quân tạm theo luật LC4, đếm 60 nước không ăn quân, sức thế xếp, mọi nước có lật / ăn / chiếu); thanh **quân thật trên
  bàn**; công tắc **"Mắt admin · quân thật" / "Như người chơi thấy"** (nhớ theo người xem).
- **Thao tác:** soạn lệnh trong hộp thoại (người chọn bằng ảnh; nguyên văn: bàn soạn với sức thế xếp tính ngay, bộ quân mỗi bên, mẫu "Như cờ
  tướng", "Xáo", "Đỏ trội nhất", "Đen trội nhất"); huỷ – hoàn xác nhận trong hộp thoại; bias theo bậc hạng và thứ tự nó tạo; bot với bốn mức vẽ
  bằng quân.
- **Ngày nghiệp vụ** (`coup-day`, 15 s): ván, Đỏ · Đen · Hoà · Huỷ, phế, tiền đã chuyển, ròng người / bot, nước và thời gian trung bình, tiền bàn ·
  ăn quân · chiếu; đường cộng dồn phế và người thật; vòng kết cục; lý do kết thúc; **cần gạt đã làm gì** (mỗi cần gạt: số ván, % bên được giúp
  thắng / người bị yếu thua / bot thua); người chơi xếp được. **Lịch sử** 12 ván mỗi trang + lọc; ngăn xem lại có tốc độ ×1/×2/×4, dấu ăn quân và
  chiếu trên thanh thời gian, tiền từng phần.
- **Máy chủ — V337 (EF `20261111150000_CoUpAdminBoardV2`, chỉ đọc):** `game.coup_admin_players` (quyền người gọi, chủ `admin_board_reader`) ·
  `coup_admin_round_body` thêm tài khoản và loại người · `coup_admin_table` cùng chữ ký, thêm `players` và `last` (ván kết thúc trong 2 phút) ·
  `game.coup_admin_day` (definer, `backoffice_app` gọi). `CoUpAdmin` phát lại cả `last`, mỗi nước thêm `kind`, `flipped`, `movedAs`, `captured`,
  `capturedHidden`, `status`; ván đang chơi mang tới 200 nước. Không bảng nào đổi, không tiền nào đi.
- **V510 (EF `20261125110000_ChanCoUpAdminLifetime`, vòng đời dữ liệu bước 11, 2026-11-26):** `coupNet` và `coupRounds` đọc
  `report.player_lifetime` theo game, nên P7b nén ván cũ không làm chúng co lại. Thống kê không có cột "thắng", nên tỉ lệ thắng đếm trên các
  ván còn dòng thô (30 ngày P7b giữ): `coupWins` / `coupRounds30` (khoá mới). Trang ghi "thắng X% (30 ngày)".
  (`THIET-KE-VONG-DOI-DU-LIEU.md` §5.5.)

## 12. Đối soát, P7b, vận hành

- **Đối soát** (`LedgerReconciler.CoUp.cs`): ký quỹ ván Playing/Ended = 20S; ván Settled/Voided ký quỹ 0; tiền quyết toán khớp phần tiền đã ghi ở
  dòng ván và `CoUpPayout` tính lại từ `coup_move`; giao dịch của ván chỉ chạm ví hai người, ký quỹ của chính ván và `HouseRake`; ván Playing không
  quá `2 × bank + 1 phút`.
- **P7b** (`V331_coup_compaction.sql`, EF `20261107151000`): chép **mỗi** hàm trong năm hàm dùng chung từ tệp có dấu EF cao nhất định nghĩa nó trên
  `origin/main` lúc làm bước đó (đã làm: bốn hàm từ `V281_cc30slot_compaction.sql` dấu `20261106151000`, `ledger.compact_rounds` từ
  `V265_xihoanggia_guest_compaction.sql` dấu `20261106172000`; dựng lại lúc gộp main `b52caa0`: cả năm từ `V321_chan_compaction.sql`), chỉ thêm nhánh `coup` (tham chiếu 29,
  ký quỹ 71, ván kết theo `settled_at`); ghi tên tệp gốc trong commit. Thêm kind ở `ledger.compaction_batch` + `LedgerCompactor`.
- `GameSwitches.StatusSql` thêm `UNION ALL` cho `coup_round`; "lịch sử chơi" ở hồ sơ: mã `CU` (chưa ai dùng), chữ lý do; `GameHistory`.
- Tiến trình: không trạng thái trong RAM ngoài bộ đệm khung; `SIGTERM` ⇒ nhường lease, ván chạy tiếp ở host khác.

## 13. Kiểm chứng

### 13.1 Luật thuần (`tests/Games.CoUp.Tests`, không I/O)
Thế cờ biết trước cho từng luật; cấm lặp (chuỗi 3 chiếu, 7 lượt dọa bắt, trường hợp mọi nước đều cấm); 60 nước; đồng hồ (biên `turn`, `rate`);
tiền (bảng ví dụ ảnh: 5+5+2 ⇒ 5; ăn hết 15 quân = 4S; luật bảo vệ hai chiều; XT/HG = 10S; hoà; phế làm tròn xuống, tổng bảo toàn); ký hiệu nước
(ví dụ HD4 `h2-e2=P`, `Pe2/e1`); **≥ 20 000 ván ngẫu nhiên** tới kết thúc với bất biến §4.8.

### 13.2 So khác biệt với client (`tools/coup_diff/` — Node, đọc **nguyên văn** `XiangqiBoard.ts` từ repo Client, chỉ bỏ `import cc`)
Sinh ≥ 50 000 thế công khai từ các ván ngẫu nhiên (cả quân úp và đã lật), mỗi thế so **tập nước hợp lệ** của từng quân (cờ `isHidden` như BV:321)
và cờ "bị chiếu" giữa C# và JS ⇒ 0 khác biệt. Đột biến: cho Sĩ úp ra ngoài cung ⇒ phải đỏ.

### 13.3 Đường tiền trên PostgreSQL thật (`tests/Platform.Ledger.Tests/CoUp/`, cổng 55433)
Bắt đầu ván (ký quỹ 20S; thiếu tiền ⇒ không ghi gì, đúng mã cho đúng người); quyết toán từng loại kết cục; gửi lại cùng khoá ⇒ không đổi gì; hai
quyết toán song song ⇒ một; **nước đi đua hết giờ** (hai thứ tự) ⇒ đúng một kết cục; xin thua đua nước đi; huỷ – hoàn; ký quỹ lệch ⇒ phanh; đối soát
sạch + đối soát bắt được ván bị sửa tay; nén P7b ván đã quyết toán.

### 13.4 Host + socket (`tests/Platform.GameHost.Tests/CoUp/`, gom ít host — mỗi host ~50 s lúc tắt)
Hai client cc30 (JSON) đi trọn: vào sảnh → nhóm → ghép → 9 → 7 → 1 → ván kịch bản (**thế xếp tiêm** bằng nguồn ngẫu nhiên kịch bản, không để may
rủi quyết định xanh đỏ) → chiếu bí → 5 → tái đấu → ván 2 → xin thua; bàn riêng có mã; nối lại `glt` giữa ván; nước bị từ chối (`drs`); quét lộ
quân úp §9.6; REST lịch sử + chi tiết (chuỗi `history` đúng dạng). **Chỉ gom khung sau khi mọi người đã ngồi.**

### 13.5 Client thật
Chrome (buồng lái `e2e/cockpit`), hai tài khoản chơi một ván đủ: lật, ăn quân úp (khay hiện 8 phía bị ăn), chiếu, cầu hoà, xin thua, tái đấu, xem
lại lịch sử. Rồi viết `docs/huong-dan-thu/HUONG-DAN-THU-CO-UP.md` (chủ dự án chơi như người thật).

## 14. Plan — mỗi bước: việc → verify (hiện vật) + đột biến (tổng ≤ 12, chỉ ở mã tiền và quân úp)

| # | Việc | Verify | Đột biến |
|---|---|---|---|
| **A1** | `Games.CoUp`: bàn, quân, thế xếp (RNG tiêm), sinh nước, chiếu/bí/ép bí, lộ mặt tướng; dự án test; `DependencyRulesTests`/`GameRulesPurityTests` thêm dòng | test thế cờ xanh; **so khác biệt 0/≥ 50 000 thế** (§13.2) | M1: Sĩ úp ra ngoài cung ⇒ so khác biệt đỏ |
| **A2** | Một nước, lật, ăn, cấm lặp, 60 nước, cầu hoà/xin thua/hết giờ (kết cục), đồng hồ, ký hiệu | test luật + ≥ 20 000 ván ngẫu nhiên với bất biến | M2: tắt cấm chiếu nháy ⇒ bài chuỗi 3 chiếu đỏ |
| **A3** | `CoUpPayout`: ăn quân, quân chiếu/chặn, Pháo lồng, Xe-Pháo-Mã, ép bí, trần, bảo vệ, hoà, phế | bảng ví dụ ảnh + tính tay; tổng bảo toàn | M3: bỏ luật bảo vệ ⇒ đỏ · M4: bỏ trần 5S ⇒ đỏ |
| **B1** | `V330_coup.sql` + EF `20261107150000`; `CoUpRoundStore` (bàn, ghế, lease, bắt đầu ván + ký quỹ, nước đi, kết cục, quyết toán, huỷ – hoàn); `AccountKind 71`, `RefKind 29`; công tắc đóng; `CardTableSchemaTests`, `GameSwitchTests`, `LiveMigrationTests`, `GameStatusCoverageTests` | test §13.3 trên PG thật (`-parallel none`, chỉ lớp của làn) | M5: ký quỹ 9S ⇒ đối soát đỏ · M6: quyết toán không điều kiện `status=2` ⇒ bài song song đỏ · M7: khoá chống trùng có thời điểm ⇒ bài gửi lại đỏ · M8: nước đi không kiểm hạn DB ⇒ bài đua hết giờ đỏ |
| **B2** | Cổng 7993: `CoUpGame`/`CoUpSession` (sảnh, nhóm, chơi nhanh, bàn riêng, sẵn sàng, xác nhận, pha 1, tái đấu, rời, `glt`, chat), khung thuần `CoUpFrames`, `CoUpNarrator`, `CoUpDriver` | test khung thuần (tên ô, đơn vị ×100/xu); host test §13.4 | M9: khung bàn gửi mã thật thay 8 ⇒ quét lộ đỏ · M10: `ce` của người bị ăn mang mã thật ⇒ đỏ |
| **B3** | REST lịch sử + chi tiết (`ktc_7993`), `action/invite` 200; "lịch sử chơi" hồ sơ (`CU`) + `GameHistoryTests` | host test REST; chuỗi `history` đọc lại bằng chính bộ tách của client (Node) | — |
| **B4** | Đối soát + `V331_coup_compaction.sql` (EF `20261107151000`) + `LedgerCompactor`; `RoundReconciliationTests`, `LedgerCompactionTests`, `CompactionWorld` | đối soát sạch / bắt được sửa tay; nén xong đếm dòng | M11: quyết toán thiếu chân phế ⇒ đối soát đỏ · M12: bỏ nhánh `coup` ở `sweep_orphan_escrows` ⇒ bài nén đỏ |
| **B5** | Client thật (Chrome, 2 tài khoản) + `HUONG-DAN-THU-CO-UP.md`; soát đối kháng 1 vòng đường tiền + quân úp | biên bản e2e (ảnh chụp, khung đã bắt) | — |
| **C1** | Não bot ba mức (thuần) | §10 bằng chứng | — |
| **C2** | Người điều phối bot (kho bot kind 2, nhịp nghĩ, công tắc dòng bot) | host test bot ngồi vào bàn chờ, đi hết ván; e2e chủ dự án chơi với bot | — |
| **D** | Admin (theo Q14) — chi tiết D1–D5 ở §11.4 | §11.4 | §11.4 |

Xong mỗi bước: `docs/NHAT-KY.md`, thuật ngữ vào `CLAUDE.md`, memory `lane-coup.md`; commit tiếng Anh; đẩy `origin game/coup`. **Không gộp main, không
deploy, không mở công tắc, không phát hành client** — lead làm. Bàn giao: gộp `origin/main` vào nhánh, build cả solution, chạy lại test của làn, báo
lead (phiên "Prompt Game").

## 15. Câu hỏi cho chủ dự án (đề xuất ở cột giữa — trả lời "duyệt theo đề xuất" là đủ)

| # | Câu hỏi | Đề xuất | Vì sao |
|---|---|---|---|
| Q1 | Tên họ/bản | Họ `CoUp`, một bản ở tầng họ | `CLAUDE.md` §2 |
| Q2 | Quân **úp** bị ăn: ai được biết là quân gì, lúc nào? | **Luật Jieqi:** người ăn biết ngay (khay của họ hiện quân thật); người bị ăn thấy quân trơn (mã 8) tới hết ván; hết ván lộ hết quân bị ăn | Ảnh luật không nói; client có ảnh quân trơn cho khay (`8.png`) và `ce` nằm trong khung **riêng** ⇒ hợp với luật này. Phương án khác: lộ cho cả hai ngay khi ăn |
| Q3 | Mức cược + thời gian ở sảnh | 1K, 2K, 5K, 10K, 20K, 50K, 100K, 200K, 500K, 1M — **mỗi mức cả 5' và 10'** (20 dòng); bàn riêng chọn trong cùng danh sách | ảnh HD1 có 2K…100K "30s - 5'"; tạo bàn chỉ chọn được mức có ở sảnh (hợp đồng §6.1) |
| Q4 | Phế 2% có thu cả ở ván **hoà** (bên được tiền ăn quân) không? | **Có** — "Phế = 2% tổng tiền thắng" áp mọi khoản được | ảnh không tách riêng |
| Q5 | "Quân tham gia chiếu" | Định nghĩa §5 (quân chiếu + quân chặn ô thoát, kể cả Tướng; Pháo lồng / Xe-Pháo-Mã thay cho quân lẻ của nó) | ảnh chỉ có hình minh hoạ |
| Q6 | Cấm lặp | Định nghĩa §4.4 (chiếu nháy: lần thứ 3 cùng thế bằng cùng quân trong chuỗi chiếu liên tiếp; dọa bắt: nước thứ 7 liên tiếp tấn công cùng quân; mọi nước đều cấm thì cho đi) | ảnh chỉ một câu mỗi luật |
| Q7 | 60 nước | 60 nước đi liền không có quân bị ăn (lật không tính) ⇒ hoà | ảnh LC3 |
| Q8 | Lời xin hoà chờ bao lâu | Tới khi bên kia trả lời, **đi một nước** (= từ chối) hoặc 30 s | client không có đếm ngược cho hộp thoại |
| Q9 | Thời lượng pha | chờ đối thủ 5'/10' (ảnh); xác nhận sẵn sàng 10 s; chuẩn bị 3 s; kết quả + tái đấu 15 s; `sync-time` 3 s | không có số live |
| Q10 | Rớt mạng / "bỏ đấu" (`TB`) | Rớt mạng: **đồng hồ vẫn chạy** (về lại kịp thì chơi tiếp, không thì `HG`); `TB` khi phiên đăng nhập kết thúc/bị khoá giữa ván ⇒ thua 10S ngay | ảnh "bỏ đấu vì bất kỳ lý do gì ⇒ ×10" |
| Q11 | Đi trước | Ván đầu ngẫu nhiên (RNG mật mã), người thua đi trước, hoà đổi, đổi đối thủ ⇒ ngẫu nhiên | ảnh LC3 |
| Q12 | Chơi nhanh | Trong các mức ví ≥ 10S: bàn đang chờ 1 người, **mức thấp tới cao**; không có ⇒ mở bàn chờ ở **mức thấp nhất (1K)**, thời gian 5' — *chủ dự án đổi 2026-11-07 (trước: mức cao nhất ví đủ; một lần bấm trên prod đã mở bàn 1 000 000, giữ 10 000 000 mỗi người)* | ảnh HD2 "dựa trên số tiền… ưu tiên tiền bàn từ thấp tới cao và bàn chờ đang thiếu 1 đối thủ" |
| Q13 | Bot | **Có**, ba mức (Mới tập / Mốc / Cao thủ — §10), bot ngồi vào bàn chờ của người sau 3–10 s, không vào bàn riêng; bot **không** thấy quân úp (quy tắc 17) ở bản đầu | chủ dự án là người chơi duy nhất — không bot thì phải tự đánh hai tài khoản |
| Q14 | Admin giai đoạn 3 muốn cần gạt nào | Bảng ván + phát lại; bias thế xếp theo nhãn; đặt thế xếp ván kế; bot Siêu cao thủ nhìn quân úp + tỉ lệ nhả; huỷ – hoàn | chỉ hỏi hình dạng (đã được phép) |
| Q15 | Ví trên bàn trong lúc chơi | Hiện ví chính **+** phần đang giữ (như bản gốc "giữ" chứ không trừ); `310` sảnh hiện số dùng được | ký quỹ trừ ví thật |
| Q16 | `action/invite` | Trả 200 rỗng (không có người nhận ngoài chủ dự án) | client bỏ qua câu trả lời |
| Q17 | Chat bàn | Dùng chat cc30 sẵn có (≥ 20K) | như mọi game cc30 |

### Câu hỏi bước D (admin — §11; đề xuất ở cột giữa)

| # | Câu hỏi | Đề xuất | Vì sao hỏi |
|---|---|---|---|
| Q18 | Trang admin có hiện **loại thật của quân úp** khi ván **đang chơi** không? | **Có** (chỉ trang admin; dây client không bao giờ có) | thấy được thì dễ đặt cần gạt, nhưng là thấy bài của người đang chơi |
| Q19 | "Sức thế xếp" để bias / "mạnh – yếu" | Trọng số ô hay đi sớm × giá trị quân (§11.1), chọn trong 64 thế rút | Cờ Úp không có "bài mạnh" rõ như game bài; định nghĩa là tự đặt |
| Q20 | Thứ tự nhãn của bias | Như game bài: TEST 3 · BOT 2 · còn lại 0; bằng hạng thì không bias | giữ một quy ước cho mọi game |
| Q21 | Bot Siêu cao thủ + tỉ lệ nhả | Có, mức 4 trong cài đặt bot, mặc định **không dùng**; `give_percent` mặc định 0 | vượt quy tắc 17 có chủ đích |
| Q22 | Huỷ – hoàn: mọi ván đang chơi hay chỉ ván kẹt? | **Mọi ván đang chơi** (hộp xác nhận), người lái thực hiện, ghi nhật ký | huỷ ván đang chơi bình thường cũng hoàn đủ hai bên |
| Q23 | Làm D bây giờ, hay bàn giao lõi + bot (A–C) cho lead gộp trước rồi làm D sau? | **Bàn giao A–C trước** (lõi đã chạy client thật, bot tắt sẵn), D làm tiếp trên nhánh | gộp sớm thì chủ thử sớm; D không chặn ai |

### Chủ dự án đã chốt bước D (2026-11-10)
"Duyệt Tiếp Tục Bước Tiếp Theo" — Q18–Q22 đúng cột "Đề xuất" (Q23 đã qua: A–C bàn giao, LIVE `3740291`). Chi tiết cài đặt chốt thêm khi viết
mã: đơn "mạnh/yếu" theo **người** (ván kế của người đó ở bàn nào cũng được), đơn "nguyên văn" theo **bàn**; xem §11.1, §11.3.

### Chủ dự án đã chốt (2026-11-07)
"Duyệt theo đề xuất" — Q1–Q17 đúng cột "Đề xuất". Chi tiết cài đặt chốt thêm khi viết mã (không đổi ý đề xuất, ghi để soát):
- Q6 "dọa bắt": một nước của P chỉ được đếm vào chuỗi dọa bắt quân Y khi **chính quân vừa đi** tấn công Y sau nước đó (một hay nhiều quân thay
  nhau đuổi vẫn đếm) — tránh cấm nhầm nước không liên quan khi hai quân chỉ đứng nhìn nhau; nước chiếu bí/ép bí không bao giờ bị cấm.

## 16. Tệp dùng chung — chỉ THÊM dòng
`CLAUDE.md` (thuật ngữ), `backend/Dockerfile` (+ `tools/test_service_tags.py`), `Platform.slnx`, GameHost `Program.cs` (đăng ký **trước** `AddCc30`), Hosting,
`Platform.Infrastructure.csproj`, csproj test, `LedgerPrimitives` (71, 29), `LedgerCompactor`, `LedgerReconciler*`, `ReconciliationReport` (thêm **cuối** enum),
`GameSwitches` (`StatusSql`), `HistoryRounds`/`GameHistory`, `DependencyRulesTests`, `GameRulesPurityTests`, `LiveMigrationTests`, `GameSwitchTests`,
`GameStatusCoverageTests`, `CardTableSchemaTests`, `LedgerCompactionTests`, `CompactionWorld`, `RoundReconciliationTests`; giai đoạn 2–3:
`BotAudience`, `BackofficeServiceCollectionExtensions`, `AdminGameEndpoints`, `AdminDefinerTests`, `Platform.Admin/web/src` (`Games.tsx`, `App.tsx`, `api.ts`),
`docs/README.md`, `docs/NHAT-KY.md`. **Không sửa** `Games/Cc30/` ngoài dòng đăng ký (Sicbo, Baccarat, Roulette, Keno, Xèng, Xì Hoàng Gia, Na Tra đang live).

## 17. Rủi ro
- **Chưa có khung live**: thứ tự/tần suất khung, `nt` pha 1, nhịp `sync-time` là suy từ mã ⇒ bước B5 (client thật) là bằng chứng, không phải bài host.
- **Lệch bộ sinh nước** client/server ⇒ người chơi thấy gợi ý mà bị từ chối ⇒ chặn bằng so khác biệt §13.2 (chép nguyên văn mã client, không viết lại).
- **Cấm lặp** là luật tự định nghĩa (Q6) ⇒ có thể khác bản gốc ở ca hiếm; client chỉ hiện toast nên không hỏng giao diện.
- **CPU của não bot** trên gamehost ⇒ ngân sách thời gian cứng + giới hạn số bot đang nghĩ cùng lúc.
- **Dấu EF**: lead đổi dấu lúc gộp nếu làn khác lên prod trước với dấu cao hơn; chuỗi năm hàm P7b phải dựng lại từ bản mới nhất lúc làm B4.

## 18. Thuật ngữ đề xuất (thêm vào `CLAUDE.md` cùng commit mã đầu tiên — sau khi Q1 duyệt)
Cờ Úp (gid 402, cc30 `"7993"`) `CoUp` · quân úp / lật `Hidden` / `Flip` · thế xếp quân úp (bí mật của ván) `Arrangement` · loại quân gốc của ô
`OriginKind` · thế công khai `Board` · Đỏ/Đen (đội 1/2) `Side.Red`/`Side.Black` · Tốt/Sĩ/Tượng/Mã/Pháo/Xe/Tướng `Pawn`/`Advisor`/`Elephant`/`Horse`/
`Cannon`/`Chariot`/`General` · chiếu / chiếu bí / ép bí `Check` / `Checkmate` / `Stalemate` · lộ mặt tướng `FlyingGeneral` · chiếu nháy `PerpetualCheck` ·
dọa bắt `PerpetualChase` · hoà 60 nước `NoCaptureDraw` · cầu hoà / xin thua `DrawOffer` / `Resign` · quỹ giờ / hạn nước / hệ số phạt `Bank` / `TurnLimit` /
`SpeedRate` · tiền bàn `Stake` · tiền ăn quân `CaptureMoney` · tiền chiếu `CheckMoney` · quân chiếu / quân chặn `Checker` / `Guard` · Pháo lồng / Xe-Pháo-Mã
`DoubleCannon` / `ChariotCannonHorse` · luật bảo vệ người thắng `WinnerProtection` · nhóm sảnh (mức × thời gian) `Group` · bàn riêng + mã `PrivateTable` /
`TableCode` · ký quỹ ván Cờ Úp `AccountKind.CoUpRoundEscrow` (71) · tham chiếu `LedgerReferenceKind.CoUpRound` (29) · ký hiệu nước `Notation`.
