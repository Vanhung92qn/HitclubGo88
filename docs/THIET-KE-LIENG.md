# Thiết kế — Liêng (gid 5)

Ngày: 2026-10-26 (cắm khung 2026-10-27) · Trạng thái: 🟢 HIỆN HÀNH — thiết kế server của Liêng: luật đã chốt và đã viết
(`Games.Lieng`), **đã cắm vào khung bàn bài** trên tag `p6-framework-2` (§4), và đề xuất đường tiền ví bàn mà lead đã dựng thành
`THIET-KE-VI-BAN.md` (§5). Hợp đồng dây: `HOP-DONG-LIENG.md`. Khung nền: `THIET-KE-P6.md`, `THIET-KE-VI-BAN.md`.

**Mục lục.** 1 Phạm vi và trạng thái · 2 Sự thật nền · 3 Luật đã chốt · 4 Cắm vào khung · 5 Đường tiền ví bàn (đề xuất cho lead)
· 6 Kiểm chứng · 7 Câu hỏi còn mở · 8 Lộ trình.

---

## 1. Phạm vi và trạng thái

| Phần | Ai | Trạng thái |
|---|---|---|
| Luật thuần `Games.Lieng` (chấm, so, máy cược, nồi phụ, quyết toán, máy đánh hộ, bản chép ván) | làn `game/lieng` | ✅ xong, 65 test (100.000 ván), đột biến 15/15 |
| Máy đối chứng nhãn bài với client (`tools/lieng-diff`) | làn `game/lieng` | ✅ 22.100 bộ, 0 lệch |
| Hợp đồng dây `HOP-DONG-LIENG.md` + 7 probe client thật với stub (`e2e/probes-lieng`) | làn `game/lieng` | ✅ L1–L7, hai bộ mã |
| **Ví bàn buy-in** + **cách bắt đầu `204/708/698`** (mối nối, kho, khôi phục, đối soát, migration V050/V059) | **lead**, gói `p6-framework-2` (Liêng và Mậu Binh dùng chung) | ✅ tag `p6-framework-2` (`f007850`) |
| Cắm Liêng vào khung (`Platform.GameHost/Games/Lieng`, `Platform.Protocol/Lieng`, migration V060) | làn `game/lieng` | ✅ 2026-10-27 (§4, §6) — còn V5/V6 với client thật + server thật |
| Bot Liêng; can thiệp admin (bias chia, set kết quả) | — | ngoài bản đầu (B1); được phép (`TINH-NANG-CHO-PHEP.md`), đề xuất sau |

## 2. Sự thật nền

- Liêng là game **mua chip vào bàn**: chip (`m`) tách khỏi ví (`rM`), sống qua nhiều ván; client không có lệnh rút chip
  (`HOP-DONG-LIENG.md` §6). `THIET-KE-P6.md` §5.1 đã ghi: cần **mô hình tiền thứ hai** — một bản thiết kế và một vòng soát đường
  tiền nữa.
- Mối nối đóng băng của khung chỉ có **giữ-theo-ván** với một mức giữ chung mọi ghế (`TableGame.cs:13-16, 38`) và một cách bắt
  đầu (`StartPolicy.OwnerStarts`, `TableGame.cs:75-79`). Liêng cần chip **riêng từng ghế** và cách bắt đầu `204 → 5 → 708 → 698`
  (`HOP-DONG-LIENG.md` §5) — cả hai do lead dựng trong gói khung (chủ dự án chốt 2026-10-26).
- Client chỉ tự chấm **nhãn** bài của chính mình; không so bài, không tính tiền — trừ tiền sàn lúc chia (`HOP-DONG-LIENG.md` §7.1).

## 3. Luật đã chốt (chủ dự án 2026-10-26: "theo đề xuất")

Nguồn: ảnh luật `lc_lieng.png` (đã tách lớp nhiễu để đọc) và mã client; mã: `backend/src/Games.Lieng/`.

| # | Luật | Chốt | Mã |
|---|---|---|---|
| — | Số người | 2–9 ("tối thiểu là 2 và tối đa là 9 người") | `Deal.MinimumPlayers/MaximumPlayers` |
| — | Thứ hạng bộ | **Sáp > Liêng > Ảnh > Điểm** | `HandKind` |
| — | Điểm | A = 1, 2–9 theo mặt, 10 J Q K = 0; tổng mod 10 | `Card.Points` |
| L1 | J-Q-K | **Liêng** (theo mã client; ảnh luật lấy làm ví dụ "Ảnh") | `Hand` |
| — | Liêng | ba mặt liên tiếp, A đứng hai đầu: A-2-3 thấp nhất … Q-K-A cao nhất; K-A-2 **không** | `Hand.StraightHeight` |
| — | Ảnh ("Bộ Đội") | ba lá J/Q/K không phải Sáp, không phải Liêng (tức có đôi) | `HandKind.Pictures` |
| L2 | So cùng bộ | Sáp: theo mặt, 2 < … < K < A. Liêng: theo độ cao, rồi **lá có chất cao nhất**. Ảnh: lá có chất cao nhất. Điểm: theo điểm, rồi lá có chất cao nhất. Lá có chất cao nhất = lá thuộc chất mạnh nhất của tay (♦ > ♥ > ♣ > ♠), hai lá cùng chất thì lá hạng cao hơn (A > K > … > 2); hai lá so chất trước, hạng sau. **Bỏ** câu "đôi lớn hơn thắng" của ảnh luật (client không có nhãn đôi) | `Hand.Compare`, `Card.CompareTo` |
| — | Hoà | **không bao giờ**: hai tay cùng bộ bài khác lá nhau ⇒ lá có chất cao nhất khác nhau | `HandTests` (cả 22.100 bộ) |
| — | Tiền sàn | mỗi ghế được chia đặt **đúng mức cược** của bàn | `Round.Start` |
| L3 | Vòng cược | **một vòng**, tố lại không giới hạn (chip tự chặn). Tố ít nhất = mức cược bàn (hoặc toàn bộ phần còn trả lời được khi phần đó nhỏ hơn); tố nhiều nhất = min(chip mình sau khi theo, chip-sau-khi-theo lớn nhất của ghế khác còn lại) — **trùng trần popup client** [L4]. Hết vòng khi mọi ghế còn cược được đã hành động và bằng mức bàn Đây là bản Sunwin `OneBettingRound` (gid 5). Bản Hitclub/Go88 `ThreeBettingRounds` (mã chuẩn 2005) có **ba vòng trọn**: [`cong/SO-LUAT-NHOM-A.md`](cong/SO-LUAT-NHOM-A.md) §14.5. | `Round.RaiseRange`, `Round.Apply` |
| — | Theo khi không còn gì để theo | tính là **Xem** (client "Theo tất" gửi theo hoặc xem theo cách nó đếm) | `Round.Apply` |
| — | Tất tay | theo hoặc tố hết chip ⇒ `pS 5`; không hành động nữa, vẫn tranh phần mình đã đặt | `SeatAction.AllIn` |
| L4 | Người đi đầu | ghế ngay sau **người thắng nồi chính ván trước** (dù người đó còn ngồi hay không); ván đầu của bàn: chọn ngẫu nhiên | `Deal.ChooseFirstSeat`, `RoundOutcome.Winner` |
| L5 | Hết giờ lượt / rớt mạng | máy đánh hộ: **Xem** nếu đủ mức bàn, không thì **Úp**; ghế được giữ tới hết ván | `Round.TimeoutMove` |
| L6 | Rời bàn giữa ván | ghế đang được chia không rời giữa ván (`LiengRound.MayLeave` = false); client vốn tự giữ cờ "rời sau ván" và chỉ gửi `[4]` khi hết ván (`HOP-DONG-LIENG.md` §3.2). `[4]` giữa ván (hiếm) ⇒ khung trả câu "Bạn không thể rời phòng khi đang chơi" ⇒ client nối lại, dựng lại ván (BBG:339) — bản vẽ đầu là `[4,true,0,0,3,""]`, khung chưa có lối đó | khung |
| — | Lật bài | tối đa **2** lá, mỗi lá một lần, chỉ lá mình giữ, khi chưa úp; lúc nặn bài hay lúc cược, đúng lượt hay không | `Round.Show` |
| — | Nồi phụ | cắt cược ở mỗi mức một ghế còn lại dừng; mỗi nồi về tay mạnh nhất trong các ghế còn lại đã đặt tới nó; tiền ghế úp ở lại trong nồi; **nồi trên cùng lấy mọi thứ trên mức cuối** — không đồng nào thừa | `Settlement` |
| — | Tố không ai theo | thành một nồi chỉ ghế đó tranh — về lại ghế đó, không phế | `Settlement` |
| M3 | Phế | **2 %** (200 phần vạn) **từng nồi**, trên phần người thắng lấy **từ người khác**; làm tròn xuống, phần dư ở lại người thắng | `Settlement`, `Pot.Take`/`Pot.Rake` |
| — | So bài | hai ghế còn lại trở lên ⇒ lật bài các ghế còn lại; còn một ghế ⇒ ghế đó lấy hết, **không lật** | `RoundOutcome.Shown` |
| — | Không ai cược được lúc mở | (mọi ghế, hoặc mọi ghế trừ một, hết chip vì tiền sàn) ⇒ so bài ngay | `Round.OpenBetting` |
| M1 | Ghế, mức cược | bàn **5 và 9** ghế; **15 mức** như Tiến Lên (100 … 10 tr) | khung (§4) |
| M2 | Mua chip | `mMBI` = **10 ×** mức cược, `MMBI` = **100 ×** mức cược | khung (§5) |
| M4 | Chip < tiền sàn khi tới ván | không được chia; client tự mở popup nạp thêm; **30 s** không nạp ⇒ mời rời bàn, chip về ví | khung (§5) |
| B1 | Bot, can thiệp admin | chưa ở bản đầu | — |

**Bất biến luật thuần đã kiểm** (`RoundPropertyTests`, 100.000 ván 2–9 ghế): ván luôn kết thúc; Σ nồi = Σ cược; Σ ròng + phế = 0;
ròng ≥ −cược ≥ −chip lúc chia; chip sau ≥ 0; phế mỗi nồi = ⌊phần lấy × tỉ lệ / 10.000⌋; người lấy nồi là tay mạnh nhất trong người
tranh; ghế úp không bao giờ có tên trong nồi nào và không bao giờ bị lật; mức bàn luôn thuộc một ghế còn lại; lời từ chối không
đổi gì; bản chép phát lại ra đúng kết quả và mã hoá–giải mã ra đúng từng byte.

## 4. Cắm vào khung (đã cắm 2026-10-27, mối nối sửa đổi 4 — tag `p6-framework-2`)

**Đã viết** (`backend/src/Platform.GameHost/Games/Lieng/`): `LiengGame` (`ITableGame`: gid 5, `Rules` = ghế {5, 9}, 15 mức cược,
≥ 2 người, `StartPolicy.ReadyThenCountdown(708, 15 s)`, `RulesVersion` 1, phế 200, `tfeg` 7 s, `TableListing.EveryTable`,
`BuyInRules(10, 100)`; `RoomCommands` = {704, 705, 706, 709, 710} — `699` là của khung; `HoldFor` ném `NotSupportedException` vì
khung không bao giờ hỏi game ví bàn; `ParametersOf` = `{"previousWinner":n|null}`; `Deal` lấy chip từng ghế từ
`DealRequest.Chips`; `Snapshot` dựng `202` của Liêng), `LiengRound` (`ITableRound`, giá trị bất biến, giữ `LiengRoundState` +
`LiengRoundTranscript` riêng tư), `LiengFrameTypes` (khung ghế: `DealFrame`, `ResumeFrame` — chỉ dựng từ `RoundView`; khung cả
bàn: `UndealtFrame`, `BettingOpenedFrame`, `ActedFrame`, `ShownFrame`, `ResultFrame` — chỉ dựng từ sự kiện của luật), `LiengClock`,
`LiengWords`, `LiengMemory`. `Platform.Protocol/Lieng/LiengFrames.Snapshot` / `ResumeSnapshot` dựng `202`. Đăng ký: một dòng ở
`CardTableHosting`. Migration **V060** (`20261027020000_Lieng`): `game_switch(5)` **đóng**, `card_game(5, money_model 2)`.
Từ bước L2 (2026-12-15) `LiengGame` và `LiengBotGame` nhận mã chuẩn của bản: mọi host đăng ký cả 5 và 2005 (bản ba vòng của
Hitclub/Go88, V604 đóng, `card_game(2005, money_model 2)`); luật, phế, cách bot đọc vòng cược và phát lại admin theo `LiengVariants`
([`cong/SO-LUAT-NHOM-A.md`](cong/SO-LUAT-NHOM-A.md) §14.5).

**Quyết định khi cắm** (trong khuôn hợp đồng, không vẽ thêm):

| Chỗ | Chọn | Vì sao |
|---|---|---|
| Đồng hồ nặn bài | đồng hồ **cả bàn** 1,5 s (hoạt cảnh, đo 1,37 s) + 8 s + 1 s biên = **10,5 s** ⇒ `701` không `fP` | client tự đếm 8 s sau hoạt cảnh; server mở cược SAU khi thanh của client hết |
| Đồng hồ lượt | 20 s (thanh client) + 1 s biên = **21 s**; hết ⇒ nước máy (xem / úp, L5) | như Tiến Lên: không bao giờ đi trước thanh đang chạy |
| Lật bài `709` | bước giữ nguyên đồng hồ đang chạy (`ClockRequest.Keep`) | lật bài không được kéo dài lượt hay nặn bài |
| Pha kết quả | `tfeg` 7 s + 1,5 s biên = 8,5 s rồi khung mời `204` | client xoá bài ở `tfeg − 1` s, về chờ ở `tfeg` (L5: 7,02 s) |
| `202` cho người **chỉ xem** giữa ván (ngồi xuống giữa ván) | mỗi ghế được chia vẽ **như lúc chia**: `cb` = tiền sàn, `m` = chip − tiền sàn, `pS 0`, `mb` = mức cược, `pots []` | `ITableGame.Snapshot` không thấy ván (mối nối); các `701` sau đó cập nhật từng ghế bằng số tuyệt đối, `702` chốt lại. Cần đúng từng ghế ngay thì mối nối phải cho game một "góc nhìn công khai" của ván — **HANDOFF: cần lead gộp** nếu muốn |
| `202 re 1` (nối lại) | dòng của mình có `cs`; mọi ghế được chia có `pS` (6 cho ghế tới lượt), `cb`, `m` còn lại, `fc`; `rmT` = phần còn của thanh lượt (≤ 20 s), 0 lúc nặn bài | LMM:117-127, PPV:155 |
| `rM` | ví chính + chip (Q1) — chip lúc chia trong ván, chip sau quyết toán ở `702` (từ dòng sổ của quyết toán) | §7 Q1 |
| Lời từ chối | `LiengWords` (8 câu) — **chủ dự án đã duyệt 2026-10-28** (`HOP-DONG-LIENG.md` §11) | chỉ tới trang gửi lệnh muộn hoặc không phải client |

Bản vẽ ban đầu (giữ để đối chiếu):

| Liêng cần khung làm | Liêng tự viết (`Platform.GameHost/Games/Lieng/`, `Platform.Protocol/Lieng/`) |
|---|---|
| Sảnh dạng dòng: `300` một dòng một bàn thật, `315/316` đặt phòng (giữ chỗ — `TableActor` đã có `Reservation`), `307/308/313` trả `ri` có `MMBI/mMBI` | khai `Rules`: ghế {5, 9}, 15 mức cược, ít nhất 2 người, phế 200, `tfeg` 7 s, mua chip 10×/100× |
| `202`/`200` với ô của họ ván cược: `m`, `rM` (= ví chính + chip, §7 Q1), `cb`, `pS`, `pi`, `fc`, `mb`, `pots`, `mMBI`, `MMBI` (`HOP-DONG-LIENG.md` §4) | phần riêng ván của `202 re 1` (`cs` của mình, `pS 6`, `cb`, `fc`, `mb`, `pots`) từ `RoundView` |
| StartPolicy #2: `204` mời, `5`, `708 {T}` đếm ngược 15 s, `698` của chủ bàn; hết đếm ngược: đủ người ⇒ tự chia, không đủ ⇒ huỷ và `202` chờ (§7 Q2) | — |
| `699` mua chip / nạp thêm giữa hai ván (§5 T1), trả `699 {uid, m}` sau `COMMIT` | — |
| Giữ ghế rời giữa ván ⇒ `[4,true,0,0,3,""]`; trả chip khi ghế kết thúc (§5 T3) | `MayLeave(ghế)` = false khi ghế được chia |
| Đồng hồ: một đồng hồ cho cả bàn hoặc cho một ghế (`ClockRequest`) | **nặn bài**: đồng hồ cả bàn ≈ 1,4 s hoạt cảnh + 8 s + biên (đo L3) ⇒ `OpenBetting` ⇒ `701` không `fP`; **lượt**: 20 s + biên cho ghế tới lượt ⇒ hết giờ `TimeoutMove` (nước máy) |
| Lệnh của ván định tuyến theo bàn → game | `RoomCommands = {704, 705, 706, 709, 710}`; đọc thân lệnh bằng hàm toàn phần (`b` số nguyên an toàn, `cs` mảng 1–2 mã 0…51; còn lại là từ chối) |
| Kể chuyện ba loại lời | `700` **riêng từng ghế** (bài từ `RoundView`; ghế không được chia `cs []`), `701` / `709` công khai, `702` sau quyết toán (`m` = chip sau, `rM` = ví chính + chip sau, `cs`/`rh` chỉ ghế trong `RoundOutcome.Shown`) |
| Bộ nhớ bàn (`Memory`) | ghế thắng nồi chính ván trước (L4) |
| Biên bản ván | `LiengRoundTranscript` định dạng 1 |

Định tuyến `704` (TỐ ở Liêng, BÁO SÂM ở Sâm) là của khung — không định tuyến theo `cmd` (`CLAUDE.md` §8). Lá úp: bài người khác
không bao giờ vào khung gửi cho ai chưa được xem; bộ soi bất-can-thiệp của P6 (đổi lá người khác ⇒ khung tới X giống từng byte) áp
cho Liêng như Tiến Lên.

## 5. Đường tiền ví bàn — ĐỀ XUẤT CHO LEAD (gói `p6-framework`; lead nhận 2026-10-26)

> **Nguồn hiện hành: `THIET-KE-VI-BAN.md`** (trên `main`, ĐÃ DUYỆT 2026-10-26 — món 4, ra cùng tag `p6-framework-2`). Mục này là
> đề xuất gốc của làn Liêng mà bản đó dựng trên; chỗ nào khác (tên khoá `tx:card-buyin:{seatRowId}:{n}`, T4 khi ván còn ngờ chỉ kết
> thúc dòng rồi bộ trả chip mắc kẹt trả sau, lần mua đầu ≥ `mMBI`) thì **bản đó thắng**.

**Ý chính (phương án A, chủ dự án chọn 2026-10-26):** chip là tiền thật nằm trong **ví bàn** của người chơi
(`player_table_stack`, loại 3 — đã có từ P1, không âm, mỗi người một ví cho mọi bàn); nó vào ví bàn khi mua, ở đó qua nhiều ván,
về ví chính khi ghế kết thúc. **Trong ván không có đồng nào di chuyển**: tiền sàn và cược nằm trong bộ nhớ của actor bàn, trần là
chip lúc chia; kết ván là MỘT giao dịch giữa các ví bàn. Một tài khoản chỉ ngồi một ghế trên mọi bàn (P6, V19) ⇒ một ví bàn là đủ.

### 5.1 Bốn bước, mỗi bước một giao dịch DB

| Bước | Khi | Tiền | Khoá chống trùng | Điều kiện — đọc **trong** giao dịch, dưới khoá dòng tài khoản (quy tắc 11, 18) |
|---|---|---|---|---|
| **T1 Mua chip / nạp thêm** | `699 {m}` giữa hai ván (lúc vào bàn hoặc sau ván) | ví chính → ví bàn: `a` | `buyin:<seatRowId>:<n>` — `n` là bộ đếm lần mua **của dòng ghế trong DB**, tăng bằng `UPDATE … WHERE buyins = n` cùng giao dịch | dòng ghế mở, của đúng người; **không có ván sống (status 1) hay ván còn ngờ có ghế này**; đề xuất thêm (§7 Q7): **khi bàn đang có ván, ghế đã có chip không mua** — client tự gửi `699` lúc nhận `202 gS 4` không `re` [L7]; `a ≥ 1`; chip sau ≤ `MMBI`, vượt thì **từ chối cả lệnh** (§7 Q3); ví chính ≥ `a` (`CHECK`) |
| **T2 Chia** (không tiền) | khi bàn chia | — | `deal:<roundId>` (khung đã có mã ván từ chuỗi DB) | khoá ví bàn các ghế được chia theo id tăng dần; **đọc số dư ví bàn dưới khoá** và ghi nó thành `chips_at_deal` của dòng ghế-ván; ghế có số dư < tiền sàn ⇒ không được chia; công tắc game mở; ghi dòng ván status 1 — tất cả MỘT giao dịch, `COMMIT` trước khi có lá nào (như "giữ trước, xáo sau" của P6) |
| **T3 Kết ván** | ván xong | giữa các ví bàn: ròng từng ghế; phế → `house_rake` | `settle:<roundId>` | `UPDATE game.card_round SET status = 2 WHERE id = … AND status = 1` ⇒ đúng 1 dòng; phanh: Σ ròng + phế = 0; ròng ≥ −`chips_at_deal`; 0 ≤ phế ≤ ⌊gốc × tỉ lệ / 10.000⌋; số dư ví bàn mỗi ghế lúc này = `chips_at_deal` (không ai đổi được nó giữa ván — T1/T4 bị chặn); dòng kết quả từng ghế + biên bản ván cùng giao dịch |
| **T4 Trả chip** | ghế kết thúc: rời giữa hai ván, bị mời ra, bàn đóng, host nghỉ, bộ quét | ví bàn → ví chính: **toàn bộ** số dư đọc dưới khoá (`PostComputedAsync`) | `cashout:<seatRowId>` | không có ván sống / còn ngờ có ghế này (xem T1); số dư 0 ⇒ không giao dịch tiền, chỉ đóng dòng ghế |
| **Huỷ ván** | host chết, quá hạn, không chia được | **không tiền** (chip vẫn ở ví bàn) | — (đổi trạng thái) | `UPDATE … SET status = 3 WHERE id = … AND status = 1` ⇒ loại trừ T3 bằng cấu trúc |

Mọi trả lời ra client (`699`, `702`) chỉ gửi **sau `COMMIT`** và mang số **đọc trong** giao dịch (quy tắc 19, 12).

### 5.2 Vì sao đúng — các cuộc đua

- **T1 đua T2** (nạp thêm đúng lúc chia): cả hai khoá dòng ví bàn của ghế. T1 trước ⇒ T2 đọc số dư mới, `chips_at_deal` gồm phần
  nạp. T2 trước ⇒ T1 thấy ván sống, **từ chối, chưa ghi gì**. Không có trạng thái giữa.
- **T4 đua T3** (rời đúng lúc kết ván): T4 chỉ chạy khi không còn ván sống / còn ngờ của ghế; T3 chạy khi ván status 1. Ván còn ngờ
  (`Unknown` của quyết toán) ⇒ bộ gỡ ván còn ngờ của P6 phải **gỡ xong trước** khi T4 được phép — nếu không: T4 trả hết chip, rồi
  một lần gửi lại T3 cùng khoá thấy ví bàn thiếu ⇒ `InsufficientFunds` trên một ván người chơi đã thấy kết quả.
- **T3 đua huỷ**: điều kiện `AND status = 1` cùng giao dịch ⇒ đúng một bên thắng (như P6).
- **Host chết giữa ván**: không đồng nào đã đi ⇒ huỷ không phải hoàn gì; chip nằm nguyên ở ví bàn. **Trước khi slot mở lại**, bộ
  quét (P6 §5.16) đóng các ghế của lần chạy cũ và chạy T4 cho từng ghế — bài học hệ cũ "quét chip kẹt lúc khởi động trước khi mở
  cổng; cuối cùng **so sánh**" (`THIET-KE-P6.md` §3.1, DCK:9-27).
- **Gửi trùng `699`**: client gửi một lần mỗi lần bấm OK; hai lần bấm là hai lần mua (hai `n`). Khoá theo `n` trong DB, không theo bộ
  đếm RAM (bài học hệ cũ: khoá chứa bộ đếm RAM về 1 sau khởi động). Một lần thử lại cùng `n` ⇒ `AlreadyApplied`; cùng `n` khác số
  tiền ⇒ `IdempotencyConflict` (ném to, không im lặng).
- **Nối lại không mua lần hai** (bài học hệ cũ): client chỉ tự mua khi dòng mình `m == 0`, `cb == 0` và không `re`
  (`HOP-DONG-LIENG.md` §4.3, [L1, L6]); server vẫn chặn bằng T1 (chip sau ≤ `MMBI`).

### 5.3 Bất biến đối soát (thay luật P6 "ví bàn ≠ 0 ⇒ có ván sống" cho bàn mô hình ví bàn)

| # | Bất biến |
|---|---|
| R1 | Ví bàn của một người > 0 ⇒ người đó có **đúng một dòng ghế mở** ở bàn mô hình ví bàn, **hoặc** một ván Tiến Lên sống (giữ-theo-ván) |
| R2 | Không dòng ghế nào **đã kết thúc** mà ví bàn của người đó còn tiền và không có dòng ghế mở mới (khoản kẹt — `StrandedStack`) |
| R3 | Mỗi ván đã quyết toán: Σ ròng + phế = 0; mỗi ghế ròng ≥ −`chips_at_deal` |
| R4 | Mỗi ván status 1 quá hạn ⇒ cảnh báo (như P6) |
| R5 | Mỗi ván đã quyết toán: số dư ví bàn mỗi ghế ngay sau giao dịch T3 = `chips_at_deal` + ròng của ghế (đọc bút toán T3 theo tài khoản) |

### 5.4 Tiến Lên và Liêng cùng một loại tài khoản

Một người không ngồi hai ghế cùng lúc (chỉ mục duy nhất của khung) ⇒ ví bàn của họ thuộc **một** mô hình tại một thời điểm. Chỉ có
phép đối soát phải biết mô hình của bàn (R1). Mậu Binh (giữ-theo-ván, cách bắt đầu `204/698`) không cần ví bàn — chỉ cần cách bắt đầu.

### 5.5 Phép kiểm (PostgreSQL thật) và đột biến — cho lead

| Kiểm | Đột biến phải làm đỏ |
|---|---|
| 1.000 lệnh T1 cùng khoá song song ⇒ đúng 1 giao dịch, `COUNT(*)` | bỏ `UNIQUE` khoá |
| T1 lúc ghế đang trong ván ⇒ từ chối, 0 dòng mới | bỏ điều kiện "không ván sống" |
| T1 đua T2 1.000 lần ⇒ `chips_at_deal` luôn = số dư thật lúc chia | đọc số dư ngoài khoá |
| `kill -9` giữa ván ⇒ khởi động lại: ván huỷ, chip nguyên; sau quét: ví bàn = 0, ví chính đủ, R1–R2 xanh | bỏ bước T4 của bộ quét |
| T3 đua huỷ 1.000 ván ⇒ mỗi ván đúng một | bỏ `AND status = 1` |
| T4 khi ván còn ngờ ⇒ từ chối; gỡ xong mới trả | bỏ điều kiện "còn ngờ" |
| T3 với ròng < −`chips_at_deal` ⇒ phanh từ chối | bỏ phanh |
| Đối soát R2 kêu khi cố ý bỏ T4 một ghế | — |

## 6. Kiểm chứng sau khi cắm (làn `game/lieng`)

**Kết quả 2026-10-27** (chi tiết `NHAT-KY.md`): V1 phần server ✅ (`LiengGameTests`: khung vàng `700`/`701`/`709`/`702`/`202`
waiting–viewing–resume viết tay từng chữ; `LiengFramesTests` hai bộ mã); V2 ✅ dạng quét (`LiengTableRunTests`: 120 bàn, ~430 ván qua
`TableActor` thật — mọi khung tới mọi socket: lá chỉ là của ghế mình, lá đã lật, hoặc bài so ở `702`) + cấu trúc
(`Platform.Architecture.Tests/LiengPlugInTests`); V4 ✅ (quét `702.cs` ⊆ `Shown`); V6 phần server ✅ (`LiengOnPostgresTests`: 24 ván
qua `CardTableStore` trên PostgreSQL thật, chip mua/nạp, rời bàn trả chip, đối soát sổ cái khớp, không đồng nào sinh/mất);
V5 (probe với server thật) ⏳; V7: corpus vẫn ghi từ luật thuần (lớp game đi qua cùng `Settlement`). Đột biến: 5/5 tiền & lá úp ở
host, 2/2 cấu trúc, V060 `money_model` 1 ⇒ đỏ.

| # | Verify | Đột biến |
|---|---|---|
| V1 | Khung vàng cả hai bộ mã cho mọi khung của `HOP-DONG-LIENG.md` (`202`, `200`, `204`, `708`, `699`, `700`, `701`, `709`, `702`, `315`, `300`) | đổi tên một ô (`mMBI` → `mmbi`; bỏ `As`) |
| V2 | Bất-can-thiệp lá úp: đổi lá của ghế khác ⇒ mọi khung tới X giống từng byte | chèn bài người khác vào `700` / `202` |
| V3 | Máy đối chứng nhãn chạy lại trên bundle phục vụ người chơi | sửa một nhánh `Hand` |
| V4 | `702.cs` chỉ ghế trong `Shown` | gửi bài ghế đã úp |
| V5 | Probe L1–L6 chạy với **server thật** thay stub, cả hai bộ mã | — |
| V6 | E2E ba người: tất tay + nồi phụ; rời bàn ⇒ chip về ví; đối soát 0 lệch, `COUNT` giao dịch đúng số | — |
| V7 | Bản đọc tiền thứ hai: `e2e/lieng-rules.mjs` (độc lập, bóc nồi theo cách khác) phát lại corpus `e2e/testdata/lieng-money.jsonl` — hôm nay ghi từ luật thuần (1.500/1.500 ván khớp từng đồng), sau khi cắm thì ghi từ ván chơi qua lớp game và khung `702` | phế trên cả nồi; xếp chất theo mã |

## 7. Câu hỏi đã chốt (lead, 2026-10-26)

| # | Câu hỏi | Chốt |
|---|---|---|
| Q1 | `rM` là ví chính hay ví + chip? (`HOP-DONG-LIENG.md` §9.2: `rM 0` ẩn TỐ dù còn chip [L6]) | **ví chính + chip trên bàn** của người đó |
| Q2 | Hết đếm ngược `708` mà chủ bàn chưa bấm | **đủ người ⇒ server tự chia**; **không đủ ⇒ huỷ lượt bắt đầu**, gửi `202` chờ (bàn về "chờ phiên mới"). Đây là **StartPolicy #2** của gói khung, dùng chung với Mậu Binh |
| Q3 | Nạp thêm vượt `MMBI` | **TỪ CHỐI** cả lệnh — không cắt ngầm số tiền người chơi chọn |
| Q4 | Thời gian | pha kết quả `tfeg` **7.000 ms**; popup đặt phòng `315.tfb` **15.000 ms**; đếm ngược `708.T` **15.000 ms** |
| Q5 | Chống lệnh trùng khi lượt quay vòng nhanh | **lead xử ở mối nối**: game nhận lệnh `Handle` **theo đúng thứ tự tới**, từ chối sai lượt / trùng; cần thì khung cấp **số nhận lệnh**. Luật cược của Liêng giả định lệnh tới đúng thứ tự — `Games.Lieng.Round` đã vậy (sai lượt ⇒ `NotYourTurn`, không đổi gì) |
| Q6 | `701` có mang `pots` giữa ván không | **không** (một vòng cược; nồi chỉ ở `702`) — làn Liêng chọn |
| Q7 — **đã chốt** (lead, `THIET-KE-VI-BAN.md` §11 Q-C): `699` giữa ván từ ghế đã có chip ⇒ **bỏ qua im lặng**, trả `699 {uid, m}` với chip hiện tại; ghế chip 0 (vào giữa ván, không được chia) vẫn mua được. Lúc chia, ghế không được chia nhận `700 cs []` qua `Narration.Undealt` (sửa đổi 3 của mối nối, tag `p6-framework`). Bối cảnh: probe L7: ghế **đã có chip, không được chia** mà nhận `202 gS 4` không `re` thì client **tự gửi `699`** bằng số mua lần trước (LMM:121) — tiền thật di chuyển ngoài ý người chơi. Khung P6 báo người xem bằng `202`; nối lại giữa ván của ghế không được chia cũng nhận `202` | đề xuất hai chốt: (1) lúc chia, ghế không được chia nhận **`700 cs []`**, không `202` (khung cần một lời kể "mọi người trừ các ghế được chia", hoặc game tự kể); (2) T1 **từ chối `699` khi ván đang chạy từ ghế đã có chip** (chỉ ghế chip 0 — vào bàn giữa ván — được mua giữa ván), trả `699 {uid, m}` với chip **không đổi** (không toast: lệnh đó client tự gửi). Còn lại: ghế không được chia **nối lại giữa ván** nhận gì — đề xuất `202` `gS` khác 4 (chờ) rồi để `702` kết thúc ván trên màn nó; cần phép thử với server thật |

Ví bàn (§5) và StartPolicy #2 do lead dựng trong gói `p6-framework` theo các chốt trên.

~~**HANDOFF: cần lead gộp** — `TienLenPlugInTests` dò **tên trần** `RoundState`/`RoundTranscript`~~ — **lead đã xử ở món 1**
(`c615c07`, có trong tag `p6-framework`): phép dò chỉ soi tệp Tiến Lên. Làn Liêng giữ tiền tố (`LiengRoundState`,
`LiengRoundTranscript`).

**HANDOFF (gói khung) — đã có lối, sửa đổi 3:** game tự dựng `202` qua `ITableGame.Snapshot`, nên Liêng gửi `gS 4` của mình. Bối
cảnh: `TablePhase.Playing = 3` (`Platform.Protocol/Tables/TableWire.cs`), nhưng màn bàn Liêng
**chỉ coi `gS == 4` là đang chơi** (LMM:90: `4 === gS ? VIEWING : WAITING`); với `3`, người nối lại giữa ván bị đưa về pha chờ và
không dựng lại ván. Tiến Lên nhận cả 3 lẫn 4 (`HOP-DONG-TIEN-LEN.md` F15), nên đề xuất: `Playing = 4` cho mọi game của khung, hoặc
giá trị theo game. Mậu Binh (cùng họ `BaseBettingGame`) nên kiểm cùng chỗ trong client của nó.

**Đã làm trước tag (không đụng khung):** `Platform.Protocol/Lieng` — `LiengWire` (mã lệnh, hằng của client) và `LiengFrames`
(`700`, `701` có / không `fP`, `709`, `702`; các bản ghi `LiengMove`, `LiengSeatResult`, `LiengShownHand`, `LiengLastMove`,
`LiengPot`). Khung vàng hai bộ mã: `Platform.GameHost.Tests/LiengFramesTests` (13 bài). Phần riêng của `202`, `699`, `204/708` chờ
khung mới (`TableSnapshot` phải mang chip, `rM`, `As` và `gS` 4).

## 8. Lộ trình

1. ✅ Luật thuần + máy đối chứng + hợp đồng dây + probe stub (làn này).
2. ⏳ Lead: gói `p6-framework` (ví bàn §5, StartPolicy #2 `204/708/698` — §7 Q2).
3. ✅ Sau tag `p6-framework-2`: rebase `game/lieng`, migration **V060**, cắm §4, chạy §6 (2026-10-27). Test PostgreSQL trên
   `C:\pg-test` (chuỗi kết nối qua biến môi trường `ConnectionStrings__PlatformTest` — không ghi vào repo).
3b. ⏳ Probe L1–L7 với **server thật** (V5); VPS chỉ ở bước cuối, lần lượt từng làn.
4. Soát đối kháng đường tiền 1–2 vòng; e2e client thật với server thật; chủ dự án mở game bằng `game-switch`.
