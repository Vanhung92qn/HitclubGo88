# Thiết kế — Blackjack (gid 13)

Ngày: 2026-11-01 · Trạng thái: 🟢 HIỆN HÀNH — thiết kế server + plan của làn `game/blackjack`. **Chủ dự án DUYỆT THEO ĐỀ XUẤT 2026-11-02** (§2 phương án A, §3, §11 mọi câu). **Lõi xong 2026-11-02, chờ lead gộp** (công tắc 13 đóng, chưa lên prod). Tiến độ: §10.
Hợp đồng dây: `HOP-DONG-BLACKJACK.md` (viết tắt client ở đó). Chính sách can thiệp: `TINH-NANG-CHO-PHEP.md`.

**Mục lục.** 1 Phạm vi · 2 Quyết định đầu tiên: mô hình tiền (A/B) · 3 Luật · 4 Kiến trúc · 5 Lược đồ · 6 Đường tiền · 7 Người lái, người kể, ghế
· 8 Đối soát, vận hành · 9 Kiểm chứng · 10 Plan · 11 Câu hỏi cho chủ dự án · 12 Tệp dùng chung.

---

## 1. Phạm vi

**Bản đầu:** luật, tiền, bàn, client chạy đúng hành vi gốc. Làn: migration V160–V169, EF từ `20261101010000`, `AccountKind` 27, `LedgerReferenceKind` 14, công tắc 13 đóng sẵn.
**Sau lõi:** set bài nhà cái + auto thua + trang admin (móng `THIET-KE-ADMIN-CAN-THIEP.md`; đã được phép, không hỏi lại). **Không ở bản đầu:** bot, bàn ảo, hũ.

## 2. Quyết định đầu tiên: mô hình tiền

**Vướng mắc.** Khung bàn bài đòi `Σ net ghế + phế = 0` (`CardTableStore.Money.cs:735`) và kiểm gốc phế theo các ghế khác (`:742`). Blackjack đấu với nhà cái: cả bàn có thể cùng thắng. Thêm nữa, đo trên hợp đồng:
cược **trước** khi chia (bước T2 của khung giữ tiền lúc chia), tiền đi **nhiều lần trong một ván** (`1001`, `1002`, trả đôi lúc chia, `1005`, `1006`, `1007`, `1010`, `1011`, `1012`), và không có chủ bàn / sẵn sàng. `THIET-KE-P6.md:682` đã xếp Blackjack "ngoài mô hình".

| | **A. Cắm `IHouseRoomGame` — tiền qua ký quỹ ván** ✅ đề xuất | **B. Mô hình tiền thứ ba trong khung bàn bài** |
|---|---|---|
| Tệp mối nối đóng băng | **Không đụng** cả 3 | Phải đổi cả 3 (`TableRules.Money`, hợp đồng kho, cổng phòng) ⇒ qua lead, một tag khung mới |
| Bán kính ảnh hưởng | Một game mới, sau công tắc đóng | Mọi game bài đang LIVE (Tiến Lên, Sâm, Mậu Binh, Liêng, Phỏm, Poker, Xì Tố) đi qua actor + kho đã sửa |
| Tiền | Khuôn đang chạy ở các game nhà cái (Bầu Cua, Xóc Đĩa, Baccarat, Rồng Hổ, Sicbo): `escrow` + `HouseCapital`, `Bet/Settle/VoidRefund` | Trigger GAM14, `ck_card_round_*`, phanh `:735`, đối soát `CardRound*`, nén P7b ván bài đều phải nới |
| Tiền giữa ván | Mỗi lệnh một giao dịch, tự nhiên | Actor đang thuần trong ván: phải thêm "bước có tiền", chờ DB giữa lượt, thêm đường kết quả không rõ giữa ván |
| Phải tự viết | Ghế, danh sách bàn, đồng hồ lượt, người kể (có khuôn Xóc Đĩa thường; ước khoảng 1.500–2.500 dòng) | Luật + khung dây; dùng lại actor, ghế, đồng hồ, nối lại, `lr`, tạo bàn |
| Bot về sau | Không dùng được `CardBotDirector`; bot phải dựng riêng | Gần như có sẵn |
| Nhiều host, đổi màu | Phòng trên mọi host; trạng thái ván ở DB ⇒ đổi màu không mất ván | Theo slot; đổi màu = nghỉ dần, quét epoch |
| Lịch | Làn tự làm được | Chờ lead và rà lại cả khung |

**Đề xuất A.** Hợp đồng `HOP-DONG-PHONG-NHA.md` §1 đã loại đúng phương án uốn mô hình tiền của `ITableGame`; Xóc Đĩa thường và Bầu Cua thường là tiền lệ. Đánh đổi chấp nhận: viết thêm phần ghế/lượt và bot sau này tốn hơn.
Lối ra nếu chủ dự án chọn B: làn dừng, viết đề xuất đổi khung để chuyển lời lead; không tự sửa.

## 3. Luật

### 3.1 Đã có nguồn (client + ảnh luật) — chỉ cần xác nhận

| # | Luật | Nguồn |
|---|---|---|
| R1 | **8 bộ bài** (416 lá) | IMG |
| R2 | 2–10 theo mặt; J Q K = 10; A = 1 hoặc 11, lấy điểm tốt nhất không quá 21 | IMG, BPI:152-160 |
| R3 | **Xì Dách** = A + lá 10 điểm trong hai lá đầu; mạnh nhất, trả **3:2**; hai lá 21 **sau khi tách không tính** | IMG, BPI:178 |
| R4 | Quắc (> 21) thua ngay; hoà hoàn cược; thắng 1:1 | IMG |
| R5 | **Gấp đôi:** chỉ khi đúng 2 lá, x2 cược của tay, rút đúng 1 lá; cho phép cả sau khi tách | IMG, BFS:212, 1563, 1652 |
| R6 | **Tách:** cùng `N` (A…9), **hoặc hai lá bất kỳ từ 10 trở lên** (10-K tách được); **tách một lần**; mỗi tay rút ngay 1 lá, tiền thêm bằng cược | BFS:1504-1520, 1534 |
| R7 | **Bảo hiểm:** chỉ khi nhà cái ngửa A và mình không Xì Dách; trả **2:1** | IMG, BFS:302-303 |
| R8 | **Lấy tiền hoà:** nhà cái ngửa A, mình Xì Dách; trả 1:1 **ngay** | BFS:303, 1688-1700 |
| R9 | **Chịu thua:** chỉ trong pha kiểm tra, nhà cái **không** ngửa A, mình không 21; nhận lại 50 % | IMG, BFS:304-307 |
| R10 | **Nhà cái** rút sau khi mọi người xong, dừng khi điểm ≥ 17 (kể cả 17 mềm — "điểm" của client là điểm tốt nhất) | IMG, BPI:152-160 |
| R11 | **Cược đôi:** vào ghế bất kỳ đã đặt cược; trúng khi hai lá đầu cùng `N` (10-K **không** phải đôi); trả **11:1**; tính ngay lúc chia | IMG, BPB:54-60, BFS:727, 1072-1084, 1253 |
| R12 | Pha cược **10 s**, kiểm tra **7 s** (client ghi cứng) | BFS:641, 663, 1105 |
| R13 | **Không** Ngũ Linh, Xì Bàng | BPI:178, IMG |
| R14 | Nút chip 1/2/4/10 × mức cược; 12 mức 100…1 tr | BFS:554-557, CTP:88 |

### 3.2 Câu hỏi luật: xem §11. Đề xuất mặc định đã viết vào mọi mục dưới đây.

**Làm tròn:** `3/2 × cược`, `cược/2` đều chia nguyên làm tròn xuống; phần dư ở lại ký quỹ và về `HouseCapital` lúc quyết toán (quy tắc 8). Mọi mức cược chẵn nên thực tế không phát sinh, nhưng mã xử đủ.

## 4. Kiến trúc

```
Games.Blackjack                           luật thuần: Card, Shoe, Hand, Round, Settlement, Clock. Tiêm IRandomSource. Không I/O.
Platform.Protocol/Blackjack               khung dây + hằng client, khai báo tường minh tên ô.
Platform.Infrastructure/Games/Blackjack   BlackjackRoundStore: bảng + sổ cái, mỗi lệnh một giao dịch.
Platform.GameHost/Games/Blackjack         BlackjackGame : IHouseRoomGame, Driver, Narrator, Watcher, Seats, Hosting.
```

Tầng họ, vì mới có một bản (`CLAUDE.md` "Họ game và bản game"): tên trần `Blackjack`, bộ lưu nhận gid làm tham số; bản thứ hai đến thì tách.

**Sự thật ván nằm ở DB, không ở RAM một host.** Vì phòng nhà cái phục vụ trên mọi host (`HOP-DONG-PHONG-NHA.md` §3) và socket của người chơi có thể khác host giữ lease:

| Ai | Làm gì |
|---|---|
| **Lệnh** (host của socket) | Mở giao dịch; khoá; đọc trạng thái ván **trong** giao dịch; gọi luật thuần; ghi tay + sự kiện + tiền; `COMMIT`; đánh thức người kể host mình. |
| **Người lái** (host giữ lease `game.lease` 13) | Chỉ việc theo đồng hồ: mở ván, đóng cược + chia, hết kiểm tra, hết lượt, nhà cái rút + quyết toán. Cập nhật có điều kiện, có rào lease. |
| **Người kể** (mọi host) | Đọc `blackjack_event` theo `seq` (hỏi DB ~250 ms + đánh thức sau `COMMIT`), dựng khung, gửi cho socket của host mình. Mọi khung công khai, nên một lời kể cho cả bàn. Tụt ⇒ ảnh chụp `202` thay phần tụt. |

Được: chết giữa ván, đổi màu, khởi động lại đều không mất gì và không cần cơ chế quét riêng — host mới lấy lease, đọc ván sống, chạy tiếp theo đồng hồ DB. Giá: mỗi lệnh một giao dịch (~ms; quy mô sandbox không thành vấn đề), người ở host kia trễ tối đa ~250 ms.

**Bài:** không có shoe lưu sẵn. Mỗi lá được rút lúc cần bằng RNG mật mã từ phần còn lại của 416 lá, tính từ các lá đã ra trong ván (`Shoe.Draw(used, random)`); xáo mới mỗi ván (Q5). Ưu điểm: không có "lá tương lai" nào tồn tại để lộ; giá đỡ cho can thiệp sau này. Lá úp nhà cái rút lúc chia (cần cho peek), nằm ở `blackjack_round.dealer_cards`, không vào `blackjack_event` tới lúc lật.

## 5. Lược đồ `V160_blackjack.sql` (EF `20261101010000_Blackjack`)

| Bảng | Khoá chính | Nội dung |
|---|---|---|
| `game.blackjack_seat` | `id` | `room, seat, player_id, joined_at, left_at, last_seen_at`; duy nhất một phần `(room, seat)` và `(player_id)` khi còn ngồi |
| `game.blackjack_round` | `id` | `game_id, room, gn, status, stake, betting_ends_at, phase_ends_at, turn_seat, turn_hand, dealer_cards, seq, rules_version, fence, settled_at, voided_at`; một ván sống mỗi phòng; trigger cấm bước sai |
| `game.blackjack_round_player` | `(round_id, player_id)` | `seat, bet, insurance, pair_staked, stake, returned` (hình dạng vị thế cho P7b), trạng thái người: chịu thua / lấy tiền hoà |
| `game.blackjack_hand` | `(round_id, player_id, hand_no)` | `cards, bet, doubled, state, result, returned`; `CHECK hand_no IN (1, 2)` |
| `game.blackjack_pair_bet` | `(round_id, bettor_id, target_id)` | `amount, won, returned` |
| `game.blackjack_event` | `(game_id, room, seq)` | sự kiện công khai theo `seq` của **phòng** (`blackjack_room.seq`), người kể mọi host đọc; chỉ chèn, xoá sau 1 giờ. Không phải bản chép ván: bản ghi lâu dài là `blackjack_hand` + `dealer_cards` |
| `game.blackjack_room` | `(game_id, room)` | 12 bàn cố định với mức cược; dòng này cũng là **khoá phòng**: mọi lệnh khoá nó, sau tài khoản |

Trạng thái ván (`BlackjackRoundStatus`, trigger `blackjack_round_assert_step`): `1 betting → 2 dealing → 3 checking → 4 playing → 5 dealer turn → 6 settled`; `2 → 5` khi nhà cái Xì Dách ngửa 10; `mọi trạng thái sống → 7 voiding → 8 voided`. `CHECK` số tiền ≥ 0, `escrow` không âm do ràng buộc sổ cái.
Sổ cái: `AccountKind.BlackjackRoundEscrow = 27` (`ledger.account_kind`, `allow_negative = false`), `LedgerReferenceKind.BlackjackRound = 14`, giao dịch dùng lại `Bet 20 / Settle 21 / VoidRefund 22` (P7b từ chối loại lạ). `game.lease (13)`, `game.game_switch (13, false)`, quyền `platform_app` chỉ thêm + đi tới. Migration chạy được khi hệ đang sống; không có hàm `SECURITY DEFINER` ở bản đầu (nếu sau có: thuộc vai trò `NOLOGIN` theo V140).

## 6. Đường tiền

Mọi thao tác dùng `PostWithinLockedAsync`: khoá tài khoản theo id tăng dần, rồi trong callback **cập nhật có điều kiện** dòng ván (`… WHERE id AND status AND seq-hợp-lệ`, kiểm đúng 1 dòng), đọc số dư và tay **trong** giao dịch, gọi luật, ghi bút toán + hàng + sự kiện, cùng một `COMMIT`.

| | Thao tác | Tiền | Khoá chống trùng | Điều kiện dưới khoá |
|---|---|---|---|---|
| M1 | Cược chính `1001` | ví → ký quỹ `b` | `bj:bet:{round}:{player}:{reqId}` | `status 1`, chưa hết giờ DB, có ghế, tổng ≤ `MB`, `b` là bội của mức cược (Q3), ví đủ |
| M2 | Cược đôi `1002` | ví → ký quỹ `b` | `bj:pair:{round}:{player}:{reqId}` | như M1 + người cược đã có cược chính, ghế đích đã cược, `tổng đôi lên đích ≤ MB` |
| M3 | Đóng cược + chia | trả đôi: ký quỹ −(cược đôi tất cả) + người thắng + `HouseCapital` ± | `bj:deal:{round}` | `status 1 → 2 (hoặc → 4)`, `betting_ends_at` đã qua. **Một** giao dịch: khoá ghi, rút bài, chấm đôi. Không ai cược ⇒ không giao dịch sổ cái, kết thúc |
| M4 | Bảo hiểm `1006` | ví → ký quỹ `⌊bet/2⌋` | `bj:insurance:{round}:{player}:1` | `status 2`, ngửa A, không Xì Dách, chưa mua, ví đủ. Chỉ một lần cho mỗi ván: khoá theo người |
| M5 | Chịu thua `1007` | ký quỹ → ví `⌊bet/2⌋`; phần còn lại ở ký quỹ | `bj:surrender:{round}:{player}:1` | `status 2`, ngửa khác A, không 21, chưa làm gì |
| M6 | Lấy tiền hoà `1005` | ký quỹ −bet, `HouseCapital` −bet, ví +2·bet | `bj:takeevenmoney:{round}:{player}:1` | `status 2`, ngửa A, Xì Dách |
| M7 | Gấp đôi `1011` | ví → ký quỹ `bet` tay | `bj:doubledown:{round}:{player}:{hand}` | `status 3`, đúng lượt + tay, đúng 2 lá, ví đủ |
| M8 | Tách `1010` | ví → ký quỹ `bet` | `bj:split:{round}:{player}:1` | `status 3`, đúng lượt, chưa tách, cặp hợp lệ, ví đủ |
| M9 | Quyết toán | ký quỹ → các ví + `HouseCapital` ± | `bj:settle:{round}` | `status 2|3 → 4`, rào lease; ký quỹ phải **bằng đúng** phần cược còn mở, sai ⇒ `BlackjackEscrowMismatchException`, không trả |
| M10 | Huỷ-hoàn | ký quỹ → ví: đúng phần cược còn mở | `bj:void:{round}` | `→ 5 → 6`; khoản đã xong (chịu thua, tiền hoà, đôi) giữ nguyên. Chỉ dùng cho ván không chơi tiếp được (phanh, sự cố vận hành) |
| — | Rút, Ngưng, hết giờ | không tiền | — | giao dịch thường: cập nhật có điều kiện + tay + sự kiện |

- **Một người bấm `1001` hai lần là hai cược** (`reqId` khác nhau, server sinh ở handler). Kết quả không rõ ⇒ gửi lại cùng `reqId` trong handler; vẫn không rõ ⇒ báo "đang xử lý" và `Stale()` để ảnh chụp nói thật (khuôn `XocDiaClassicBetCommand`).
- 🔴 **Số tay của Gấp đôi đọc MỘT lần ở handler, ngoài vòng gửi lại** (`ReadTurnHandAsync`, rồi `DoubleDownAsync(…, hand, …)`; `MoveAsync` từ chối `DoubleDown`). Gấp đôi tay đầu của bài tách đã commit thì lượt sang tay 2; đọc lại trong lần gửi lại là khoá mới ⇒ gấp đôi tay 2 mà người chơi không bấm (soát đối kháng 2026-11-02).
- **Đổi phòng:** `SitAsync` khoá **cả hai phòng theo số tăng dần** rồi mới xét cược ở phòng cũ; cược giữ khoá phòng tới `COMMIT` ⇒ không có cược nào mất ghế dưới chân.
- **Cùng khoá khác nội dung ⇒ ném to**: chuỗi ý định gồm số tiền và tay. Lệnh trùng (M4–M8) bị chặn bằng trạng thái trước, bằng khoá sau.
- **Tiền chỉ tính bằng luật:** M9 chạy `Settlement` trên các tay đọc trong giao dịch; `blackjack_round_player.returned` là kết quả, không phải nguồn.
- **Đọc cược, phanh, số dư lỗi ⇒ ném**, ván đứng + cảnh báo; không có giá trị mặc định (quy tắc 16, 20). Người lái thử lại cùng khoá.
- **Nhịp kể:** mọi khung dựng từ sự kiện đã `COMMIT` ⇒ không thể nói thắng trước khi tiền vào (quy tắc 19).

**Cuộc đua:** M1 đua M3: cùng khoá dòng ván; M3 trước ⇒ M1 thấy `status 2`, từ chối, chưa ghi. M9 đua M10: `status` có điều kiện, một bên thắng. Hết giờ đua Rút: `seq` có điều kiện, một bên thắng; bên thua không ghi gì. M7 đua người lái: cùng cơ chế. Hai socket cùng người: lệnh xếp hàng trên dòng ván.

**Đồng hồ** (`BlackjackClock`, thuần; đọc giờ DB):

| Pha | Thời lượng |
|---|---|
| Cược | 10 s |
| Kiểm tra | `1,6 + 0,5 + 0,18 × (2l − 1) + 0,9` + 7 + 0,5 biên (`l` = số mục `ps`); mọi người đã xong sớm ⇒ đóng sớm |
| Lượt | `tft` 15 s + 1 s biên (Q7) |
| Kết quả | `1 + thời gian fP + (số lá nhà cái − 1) + 1 + 5,5 + 1 biên`; nhánh từ pha cược cộng thêm hoạt cảnh chia |

## 7. Người lái, người kể, ghế

- **Quãng im lặng:** `202` trả cho một JoinRoom được theo sau bởi **600 ms im lặng** (`BlackjackWatcher.SnapshotQuiet`, cùng số với bàn bài): client đang đổi cảnh, chỉ xếp hàng `202` (TVC:395-397), mọi khung khác rơi. Probe B1 đo khe 0,35 s và mất đúng khung `1000` của Q10. Hết quãng mới gửi `1000` (`tfb` đã trừ quãng) + các cược + khung kể đã chờ.
- **Phòng luôn chạy:** phòng 0 (`BlackjackRoundStore.AlwaysPlaying`) luôn mở ván kể cả không có người (ván không ai cược kết thúc sau pha cược), để `deploy/scripts/game-probe.py` thấy game "di chuyển" khi công tắc mở. Các phòng khác chỉ mở khi có người. Quyết định của làn, chưa có trong bản duyệt: báo chủ dự án.
- **Ghế:** vào phòng ⇒ chèn `blackjack_seat` (số ghế nhỏ nhất còn trống; `Mu` 5); đầy ⇒ `[3,false,…,"Bàn đã đủ người."]`. Người kể làm mới `last_seen_at` ~5 s cho socket của host mình.
- **Rời:** không có cược sống ⇒ đóng dòng ghế, `200 t:2`. Có cược sống ⇒ `RefusedWhilePlaying` (client đã tự giữ cờ rời sau ván).
- **Mất socket:** `Detached` nhớ phòng (khuôn `XocDiaSevenGatesAway`), `AwayRoom` trả về cho `lr`. Tay đang lượt: hết giờ thì Ngưng; ván đi tiếp, tiền vẫn đúng.
- **Ghế ma:** người lái đóng ghế có `last_seen_at` quá 30 s và không cược sống (host chết, đổi màu không nối lại).
- **Ngồi không cược:** quá `5` ván liên tiếp ⇒ `7 {t:3, message}` rồi đóng ghế (Q8). Không ai ngồi ⇒ bàn không mở ván (không có dòng rác).
- **Công tắc đóng / `SIGTERM`:** không mở ván mới; ván đang chạy chơi hết rồi quyết toán. Host đang giữ lease trả lease cho màu mới; ván đi tiếp từ DB.
- **Cổng vào:** công tắc đóng ⇒ `TableWords.GameClosed`; ví `< mM` ⇒ `TableWords.NeedsAtLeast`, trừ khi quay lại chỗ cũ. Ngân sách lệnh: `1001`, `1002` như cược Xóc Đĩa thường (Ordered, `IHouseRoomCommandRefusal` trả "quá nhanh"); lệnh lượt Ordered có ngân sách rộng; `102` Droppable.

## 8. Đối soát, vận hành

- `LedgerReconciler.Blackjack.cs`: ván đã kết ⇒ ký quỹ = 0; `stake`, `returned` khớp bút toán từng người; **tính lại từ lá bài bằng SQL** (`BlackjackRoundPaidByTheRules`: điểm từng tay và nhà cái ra đúng `result`; `result` ra đúng `returned`; đôi đúng hạng hai lá đầu của ghế đích và trả 12 lần; chịu thua, tiền hoà, bảo hiểm; `stake`) — không phát lại sự kiện vì `blackjack_event` chỉ giữ 1 giờ; `escrow` của ván sống = phần cược còn mở; ván sống quá hạn ⇒ cảnh báo; chỉ những giao dịch đã khai cho tham chiếu 14.
- `game-status` + `game-probe` đọc bảng ván riêng; `GameSwitchTests`, `GameStatusCoverageTests`, `LiveMigrationTests` thêm dòng.
- `HistoryRounds`: một dòng mỗi ván cho popup lịch sử hồ sơ.
- P7b: **`V161_blackjack_compaction.sql`** khuôn `V151` (nhánh Blackjack cạnh Baccarat trong 5 hàm mới nhất trên `main`). 🔴 Ván có nhiều giao dịch `Settle` (đôi, chịu thua, tiền hoà + cuối ván) khác mọi game nhà cái hiện có — phải đọc kỹ `ledger.compact_rounds` trước khi viết; nếu kiểm "một settle mỗi ván" thì nới có điều kiện cho kind 14 hoặc gộp thành một loại. Các làn khác cũng đang sửa 5 hàm này ⇒ báo lead thứ tự gộp.

## 9. Kiểm chứng

- **Luật thuần** (`Games.Blackjack.Tests`): bảng chấm điểm vét cạn; từng luật R1–R13; 100.000 ván qua tất cả nước đi hợp lệ: ván luôn kết thúc, tiền cân, chi trả đúng tỷ lệ, không rút quá 8 bộ, lời từ chối không đổi gì, phát lại ra đúng; đo RTP mô phỏng để thấy không lệch thô.
- **Đối chứng client:** `tools/blackjack-diff` chạy `findBestPoint`, `setPoint`, `isBlackJack`, `canSplit` trích nguyên từ client trên mọi tổ hợp, so với `Hand` (khuôn `tools/xito-diff`). `e2e/blackjack-rules.mjs` bản đọc tiền thứ hai độc lập (khuôn `lieng-rules`).
- **Khung vàng** hai bộ mã từng khung; đột biến tên ô (`"2hand"`, `tar`, `tbP`, `wbpm`).
- **PostgreSQL thật** (`C:\pg-test`, `-parallel none`): mỗi M1–M10 gửi lại cùng khoá, khác nội dung; đua (M1–M3, M7–hết giờ, M9–M10); `pg_terminate_backend` giữa giao dịch; khởi động lại giữa từng pha; số đếm `COUNT(*)`; đối soát sạch trên dữ liệu thật và kêu trên dữ liệu cố ý sai.
- **Bất can thiệp lá úp:** cùng một ván, đổi lá úp ⇒ mọi khung trước `1012` giống từng byte, trên host thật.
- **Đầu–cuối:** từng tuyến ở cả hai bộ mã; probe B1–B10 với client thật (`HOP-DONG-BLACKJACK.md` §10).

**Đột biến (12, tiền và lá úp mới):** (1) bỏ điều kiện `status` của M1 — cược trễ; (2) M3 đọc cược ngoài khoá; (3) bỏ điều kiện của M9 — trả hai lần; (4) M7 không thu; (5) M8 không thu; (6) Xì Dách trả 2:1; (7) chịu thua làm mất phần dư; (8) đôi trả với khoá mới khi gửi lại; (9) cùng khoá khác số tiền trả lời cũ; (10) `cs` `1003` thêm lá úp; (11) `202` thêm lá úp; (12) huỷ-hoàn trả cả khoản đã xong. Mỗi cái phải làm đỏ đúng chốt của nó, ghi vào commit hoặc `NHAT-KY.md`. Soát đối kháng 1 vòng; vòng 2 chỉ khi có lỗi cao về tiền.

## 10. Plan

Sau mỗi bước: test vùng mình, `NHAT-KY.md`, thuật ngữ `CLAUDE.md`, commit.

```
1. Luật thuần Games.Blackjack + tools/blackjack-diff + bản đọc tiền JS
   → verify: 100.000 ván; lệch client = 0 trên mọi tổ hợp; hai bản đọc tiền khớp từng đồng + đột biến 6.
2. Khung dây Platform.Protocol/Blackjack + khung vàng
   → verify: khung vàng hai bộ mã, mỗi tên ô có file:dòng + đột biến tên ô.
3. V160 + EF + AccountKind/RefKind + đăng ký test dùng chung, test_service_tags
   → verify: COUNT trên DB thật, công tắc 13 đóng, LiveMigration xanh + phá CHECK để thấy đỏ.
4. BlackjackRoundStore M1–M10
   → verify: PG thật gửi lại, đua, giết phiên, COUNT giao dịch + đột biến 1–5, 7–9, 12.
5. Người lái + đồng hồ + khôi phục
   → verify: giết host giữa từng pha, chạy tiếp đúng tiền; lease đổi tay không trả hai lần.
6. BlackjackGame, ghế, người kể, watcher, sảnh + bất can thiệp lá úp
   → verify: host thật, từng tuyến hai bộ mã; đổi lá úp giống từng byte + đột biến 10, 11.
7. Đối soát, game-status, HistoryRounds, V161 P7b
   → verify: đối soát kêu trên dữ liệu sai; nén xong số dư và thống kê không đổi.
8. Probe client thật B1–B10 → verify: ảnh + khung từng kịch bản; sửa hợp đồng theo số đo; vá client (nếu có) trên nhánh blackjack/client, ghi VA-CLIENT.md.
   ✅ e2e/probes-blackjack (stub, hai bộ mã) + e2e/blackjack-local + blackjack-flow (API, host, PG thật). Không cần vá client.
9. Soát đối kháng + đẩy nhánh game/blackjack, báo chủ dự án để lead gộp. ✅ một vòng, các lỗi đã vá: NHAT-KY 2026-11-02.
Giai đoạn sau: set bài nhà cái, auto thua, trang admin (sau khi lõi lên prod).
```

**Bước 1 xong 2026-11-02:** 69 bài (100.000 ván qua mọi nước đi, cả corpus tiền và corpus client); `tools/blackjack-diff` đối chứng mã client đang chạy trên 6.045 tay, 0 lệch; `e2e/blackjack-rules.mjs` đọc lại 1.500 ván khớp từng đồng. Xì Dách người chơi còn lại (không tay nào nhà cái đổi được) ⇒ nhà cái không rút, mở rộng tự nhiên của Q7.

## 11. Quyết định (chủ dự án duyệt theo đề xuất 2026-11-02)

| # | Câu hỏi | Đề xuất | Lựa chọn khác |
|---|---|---|---|
| Q1 | Mô hình tiền (§2) | **A** | B |
| Q2 | Bàn | **12 bàn cố định, mỗi mức một bàn 5 ghế** như Xóc Đĩa thường; `308` và dòng "tạo bàn" đưa vào bàn có sẵn của mức; `Mu 3` bỏ qua; mật khẩu từ chối | Tạo bàn thật 3/5 ghế + mật khẩu như client gốc: thêm bảng bàn + vòng đời, vừa phải |
| Q3 | `mM`, `MB`, bội số | `mM` = 10 × mức; `MB` = 100 × mức; cược chính là bội của mức (chip luôn vậy); cược đôi tối đa `MB` mỗi ghế đích | Số khác |
| Q4 | Phế | **0 %**: biên nằm trong luật | Có phế |
| Q5 | Xáo bài | **Xáo mới mỗi ván** như Rồng Hổ, Baccarat | Giữ shoe qua nhiều ván: thêm trạng thái shoe, người chơi đếm được |
| Q6 | Nhà cái Xì Dách | **Peek:** ngửa 10 ⇒ `1012` ngay sau pha cược; ngửa A ⇒ hết 7 s kiểm tra mới lật. Xì Dách hai bên ⇒ hoà | Không peek: chơi hết rồi mất cả phần gấp đôi, tách |
| Q7 | Lượt | `tft` **15 s**; hết giờ, rớt mạng ⇒ tự **Ngưng**; **21 điểm tự dừng**, Xì Dách không có lượt; ai cũng quắc / chịu thua ⇒ nhà cái chỉ lật, không rút thêm | Số khác |
| Q8 | Ngồi không cược | Quá **5 ván** liên tiếp ⇒ mời rời bàn | Không mời |
| Q9 | Tách A | **Như mọi cặp** (rút tiếp được): ảnh luật, client không nói gì khác | Mỗi tay A một lá rồi dừng (luật casino): client hỗ trợ `fP pS 5` |
| Q10 | Vào giữa pha cược (`HOP-DONG-BLACKJACK.md` §9) | **Sau `202` gửi thêm `1000 {tfb: phần còn lại}` + `1001` của những người đã đặt**: chỉ server, đặt được ngay; probe xác nhận | Giữ nguyên gốc: đợi ván sau |
| Q11 | Bảo hiểm | `⌊cược/2⌋` | Số khác |
| Q12 | Câu chữ lỗi | "Không đủ tiền cược,vui lòng nạp thêm để cược!" (đúng chuỗi client, BFS:522) · "Đã hết thời gian đặt cược." · "Vượt mức cược tối đa của bàn." · "Cần đặt cược chính trước khi cược đôi." · "Người này chưa đặt cược." · "Thao tác quá nhanh, vui lòng thử lại." · "Bạn đã rời bàn vì không đặt cược nhiều ván." | Sửa câu nào |

## 12. Tệp dùng chung — chỉ thêm dòng

`CLAUDE.md`, `backend/Dockerfile`, `Platform.slnx`, `Platform.GameHost` (csproj / `Program` / `Hosting`), test csproj, `DependencyRulesTests`, `GameRulesPurityTests`, `LiveMigrationTests`, `GameSwitchTests`, `GameStatusCoverageTests`, `HistoryRounds`, `Platform.Core/Ledger/LedgerPrimitives.cs` (27, 14), `ReconciliationReport`, `docs/README.md`, `docs/NHAT-KY.md`. Không đổi trong bản đầu: `TableGame.cs`, `RoomGateway.cs`, `TableStoreContract.cs`, các tệp admin web, `deploy/compose.yml`, `Caddyfile`.
