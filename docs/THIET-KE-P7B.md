# Thiết kế P7b — Nén sổ cái (giữ 30 ngày chi tiết, sau đó chỉ giữ số đầu kỳ + thống kê)

Ngày: 2026-10-13 · Trạng thái: **ĐÃ DUYỆT 2026-10-13 (kể cả hai chỗ lệch: không bút toán "số dư mở màn", không lọc kiểm tra
theo mốc) · PHA 2 ĐÃ XÂY — §14** (chỗ pha 2 khác pha 1 ghi ở §14.2; câu hỏi mở đã có trả lời ở §14.1)
Nối tiếp: `docs/THIET-KE-P7.md` §5 ("CHỐT (B) 2026-10-11": giữ sổ sách 30 ngày, sau đó nén chỉ giữ số thống kê tổng),
`CLAUDE.md` §3 (đường tiền), §4 (chốt kiểm). Nguồn sự thật cho mọi tên bảng/cột dưới đây: `V002`, `V006`, `V007`, `V013`,
`V014` và `LedgerReconciler*.cs` trên `main` = `9ba6d05`.

---

## 0. Phạm vi và một câu tóm tắt

Mỗi ngày, mọi **ván đã kết thúc** quá 30 ngày được **xoá trọn** — dòng game của ván và **mọi giao dịch sổ cái tham chiếu
ván đó** — trong MỘT giao dịch DB, kèm một bản ghi **công khai, cân bằng, đối soát được** về số tiền vừa rời khỏi từng tài
khoản. Trước đó (ngay hôm sau), các ván của ngày đã được **kết thành thống kê** theo người chơi × game × ngày. Số dư không
đổi một đồng; đối soát hiểu "phần đã nén"; người đọc thống kê có một mốc đọc được để không bao giờ đếm hai lần.

**Không đổi đường tiền đang chạy:** `PostgresLedger`, cược/quyết toán/huỷ của Tài Xỉu, Sicbo, bàn bài giữ nguyên. P7b là
một đường riêng (lệnh worker + hàm `SECURITY DEFINER` + bảng mới + sửa đối soát). Vì nó **xoá hàng tiền**, nó có MỘT vòng soát
đối kháng (như trưởng nhóm đã định).

**"Chỉ ghi thêm" vẫn đúng theo nghĩa này:** không có lần xoá nào im lặng. Mỗi lần nén là một thao tác **tường minh** (ai chạy,
lúc nào, mốc nào), **được ghi lại** (bảng `ledger.compaction_*`, chỉ ghi thêm), **cân bằng** (Σ phần đã nén của mọi tài khoản = 0,
kiểm trong chính giao dịch xoá) và **được đối soát** trước, trong và sau (§7).

---

## 1. Số đo làm căn cứ

Trưởng nhóm đo trên production 29 giờ sau khi reset sandbox (~346.000 lượt cược, DB +~460 MB/ngày). Quy ra một ngày (× 24/29):

| Bảng | Đo sau 29 h | ≈ mỗi ngày | P7b |
|---|---|---|---|
| `outbox.message` | 151 MB | 125 MB | **không** — agent khác dọn |
| `ledger.entry` | 137 MB · 809.000 dòng | 113 MB · ~670.000 dòng | nén (phần thuộc ván) |
| `ledger.transaction` | 100 MB · 329.000 dòng | 83 MB · ~272.000 dòng | nén (phần thuộc ván) |
| `game.bet` | 69 MB | 57 MB | nén |
| `game.round_player` | 59 MB | 49 MB | nén |
| `game.sicbo_bet` | 23 MB | 19 MB | nén |
| còn lại (`sicbo_round_player`, `sicbo_round_gate`, `round`, `round_side`, `sicbo_round`, `card_round`, `card_round_seat`, tài khoản ký quỹ của ván) | chưa đo riêng | ước ≤ 15 MB | nén |

⇒ **~330 MB/ngày nén được** (≈ 10 GB/30 ngày, ≈ 120 GB/năm). Chi tiết ở §12.

---

## 2. Cái gì bị nén, cái gì KHÔNG BAO GIỜ

**Đơn vị nén = MỘT VÁN ĐÃ KẾT THÚC + mọi giao dịch sổ cái có `reference` trỏ vào nó**, xoá cùng một giao dịch DB. Không bao giờ
nén "một nửa ván", không bao giờ nén một giao dịch sổ lẻ.

| Game | Ván "đã kết thúc" (cột trạng thái) | Dòng game xoá cùng ván | Giao dịch sổ xoá cùng ván | Tài khoản xoá cùng ván |
|---|---|---|---|---|
| Tài Xỉu (gid 100) | `game.round.status IN (3 settled, 4 voided)` | `game.bet`, `game.round_player`, `game.round_side`, `game.round` | `reference_kind = 2 (GameRound)`: bet, settle, void | `round_escrow` (kind 20, owner = round id) — số dư 0 |
| Sicbo (gid 407) | `game.sicbo_round.status IN (3, 4)` | `game.sicbo_bet`, `game.sicbo_round_gate`, `game.sicbo_round_player`, `game.sicbo_round` | `reference_kind = 5 (SicboRound)` | `sicbo_round_escrow` (kind 21) — số dư 0 |
| Bầu Cua Lộc Thú (gid 16; V022, 2026-10-15) | `game.baucua_round.status IN (3, 4)` | `game.baucua_bet`, `game.baucua_round_gate`, `game.baucua_round_player`, `game.baucua_round` | `reference_kind = 7 (BauCuaRound)` | `bau_cua_round_escrow` (kind 23) — số dư 0 |
| Xóc Đĩa Tứ Linh (gid 14; V024, 2026-10-15) — giữ ván mới nhất của TỪNG PHÒNG (4 phòng, `gn` riêng mỗi phòng) | `game.xocdia_round.status IN (3, 4)` | `game.xocdia_bet`, `game.xocdia_round_gate`, `game.xocdia_round_player`, `game.xocdia_round` | `reference_kind = 6 (XocDiaRound)` | `xoc_dia_round_escrow` (kind 22) — số dư 0 |
| Lô Đề (gid 302, 303; V131, 2026-10-29) — giữ kỳ mới nhất của TỪNG dòng kỳ (303: `60`/`180`/`300`) hay đài (302) | `game.lode_draw.status IN (3, 4)` | `game.lode_ticket`, `game.lode_result_override` (từ V555; cả hai xoá theo `draw_id`), `game.lode_draw` | `reference_kind = 13 (LoDeDraw)`: bán vé (bet 20), settle, void | `lo_de_draw_escrow` (kind 26, owner = draw id) — số dư 0 |
| Bàn bài (gid 1, …) | `game.card_round.status IN (2 settled, 3 voided)` | `game.card_round_seat`, `game.card_round` (kể cả `record`) | `reference_kind = 3 (TableRound)`: hold, settle, void | — (bàn bài không có ký quỹ theo ván) |

**Không bao giờ nén (giữ mãi):**

- `ledger.account` của người chơi, bot, nhà cái (chỉ tài khoản **ký quỹ của chính ván bị nén**, số dư 0, hết bút toán, mới bị xoá).
- **Mọi giao dịch KHÔNG gắn ván:** cấp xu (`coin_issue`: thưởng đăng ký `signup:`, bơm bot `bot-refill:`, bù nhà
  `house-topup:`), chuyển khoản (`e2e-transfer:`…), gom phế bài (`tx:card-rake-collect:`, `reference_kind = 4`), tip của game Live
  (`live:tip:`, `reference_kind = 33`, live-core-3), lần nổ hũ Sunwin trả cho người thật (`live:jackpot:`, `reference_kind = 34`,
  live-core-4). Lý do: (1)
  "phát xu luôn nhận ra được" là một quy tắc của V002 — tài khoản `coin_issuance` giữ nguyên lịch sử; (2) khoá của chúng không có
  "chốt thứ hai" ngoài khoá (§3); (3) ít dòng. **Cần đo** số dòng thật mỗi loại trên production (câu hỏi mở Q6); nếu bơm bot
  hoá ra lớn, nén nó là một bước sau, có quy tắc riêng.
- Ván **chưa kết thúc** dưới mọi dạng: đang mở/đóng cược/đông cứng chờ huỷ (TX 1/2/5, Sicbo 1/2/5), bàn bài đang chơi (1),
  **bị cách ly** (4), **còn nghi vấn** (đang chơi dưới bàn đã đóng). Không có `ended_at`/`settled_at`/`voided_at` ⇒ không bao
  giờ lọt vào điều kiện "kết thúc trước mốc".
- **Ván mới nhất của mỗi game** (kể cả khi nó cũ hơn 30 ngày): `sid`/`gn` của ván sau = `max + 1`
  (`TaiXiuRoundStore.cs:248`, `SicboRoundStore.cs:188`), kiểm tra "game đứng yên" đọc ván mới nhất
  (`LedgerReconciler.cs` `GameIdleSql`) và thông báo "công tắc đóng quá lâu" hỏi "game đã từng có ván" (`ClosedSwitchSql`). Nén
  hết ván của một game nghỉ 30 ngày sẽ đánh số lại từ 1 và làm câm hai kiểm tra đó.
- `game.card_hold_answer` của ván bị nén — giữ làm **bia mộ** cho mã ván (§3). `game.card_table`, `game.card_host_switch`
  (nhật ký ai chuyển máy), `game.card_report` ("báo quây" — bằng chứng), `identity.*` — giữ.
- Thống kê (`report.*`) và bản ghi nén (`ledger.compaction_*`) — giữ mãi, chỉ ghi thêm.
- Lần nổ hũ của slot, slot cc30, Bắn Cá (V509, 2026-11-26): lô nén loại 15 / 25 / 30 chép chúng vào `game.slot_pop_kept` /
  `game.cc30_slot_pop_kept` / `game.banca_pop_kept` trong chính giao dịch của lô, trước khi xoá dòng thô; lịch sử hũ đọc cả hai
  trong một câu (`docs/THIET-KE-VONG-DOI-DU-LIEU.md` §5.5).

**Dọn không-phải-tiền** — ~~đề xuất (Q3)~~ **KHÔNG làm ở bước này** (trả lời Q3, §14.1): chat, thông báo đã hiện, chỗ ngồi đã rời
là lịch sử người chơi thấy, chủ dự án quyết riêng. P7b chỉ nén ván, giao dịch sổ của ván, dòng game của ván và ký quỹ của ván.

**Phương án đã loại — phân vùng theo ngày (`DETACH`/`DROP PARTITION`):** rẻ nhất về IO, nhưng PostgreSQL chỉ cho chỉ mục duy
nhất trên bảng phân vùng khi nó **chứa khoá phân vùng**. `uq_transaction_idempotency_key` phải là duy nhất **toàn bảng** — đó là
bảo đảm số 3 của `CLAUDE.md` §3.1. Phân vùng `ledger.transaction` = mất bảo đảm đó. Loại.

---

## 3. Khoá chống trùng cũ hơn 30 ngày có được quên không?

Câu hỏi đúng là: **sau khi khoá biến mất, một lần gửi lại có thể ghi tiền lần hai không?** Nguồn: mọi chỗ `IdempotencyKey.From` trong
`backend/src` (90 chỗ), soát lại cho đủ 24 loại ván và bàn bài ngày 12/12 (B5, `docs/NHAT-KY.md`).

### 3.1 Ba cách chặn — không cách nào là "hy vọng"

1. **Dòng của ván phải còn.** Lệnh đi kèm một thay đổi game một chiều trong cùng giao dịch DB: chèn dòng có khoá ngoại tới ván, hay
   `UPDATE … WHERE status = <cũ>` kiểm đúng 1 dòng (quy tắc 18), hay đọc ván rồi từ chối khi không thấy. Ván đã nén thì thay đổi đó hỏng
   ⇒ tiền không đi.
2. **Mã ván rút ngay trong lời gọi.** Lệnh mở ván hay phiên (Trên Dưới, Bắn Cá, Chắn, Cờ Úp) rút mã mới mỗi lần gọi: gửi lại là một lần
   chơi mới hợp lệ, không phải lần ghi thứ hai.
3. **Bia mộ có từ trước — chỉ giữ chỗ bàn bài.** Host bàn bài rút mã ván trước, theo khối (`CardTableStore.DrawRoundIdsAsync`), nên mỗi mã
   có một dòng trả lời riêng `game.card_hold_answer` (V013) mà cả nén theo ván lẫn nén theo bàn (V506) đều giữ lại: lần chia gửi lại dưới
   mã cũ gặp câu trả lời đã có ⇒ từ chối, hay ném lỗi khi bàn đã đi; không tiền.

Còn hai lớp phụ: **vật lý** (vai trò runtime có `statement_timeout`/`idle_in_transaction_session_timeout` 30 s, `lock_timeout` 5 s — V002;
một lần gửi lại sống không quá vài phút, 30 ngày là ~43.000 phút) và **phát hiện** (đối soát báo giao dịch trỏ vào ván không tồn tại; lô
cược bị từ chối để lại ký quỹ rỗng là thông báo, lượt nén sau quét).

Lỗ nằm ở chỗ không có cách nào trong ba: **mã rút TRƯỚC giao dịch và khoá đặt theo lệnh**, không có dòng nào phải "còn", không có bia mộ
(§3.3).

### 3.2 Bảng đủ 24 loại và bàn bài

Theo thứ tự P7b nén (`LedgerCompactor`). "Bài" là bài nén của loại đó: nó nén ván, rồi gửi lại đúng các lệnh cũ (cùng khoá lô, mã yêu cầu,
mã lệnh) và đòi số giao dịch, số dư, ký quỹ không đổi, đối soát không vi phạm.

| Loại (RK) | Khoá (tệp:dòng) | Lệnh gửi lại sau nén ⇒ kết cục | Bài |
|---|---|---|---|
| Tài Xỉu (2) | `tx:bet:{ván}:{lô}` (`TaiXiuRoundStore.cs:855`), `tx:settle\|void:{ván}` (`:692`) | lô cược: ném lỗi hoặc không thu gì, để lại ký quỹ rỗng (thông báo); quyết toán, huỷ: `false` | `LedgerCompactionTests.A_request_sent_again_for_a_compacted_round_moves_no_money` |
| Sicbo (5) | `sb:bet:…` (`SicboRoundStore.cs:778`), `sb:settle\|void:{ván}` (`:595`) | như Tài Xỉu | như trên |
| Bàn bài giữ theo ván (3) | `tx:card-hold\|settle\|void:{ván}` (`CardTableStore.cs:140, 143, 146`) | giữ chỗ: từ chối nhờ bia mộ `card_hold_answer` (cách 3); quyết toán: từ chối; huỷ: `NoSuchRound` | như trên |
| Bầu Cua (7) | `bc:bet:…` (`BauCuaRoundStore.cs:688`), `bc:settle\|void:{ván}` (`:518`) | lô cược: `InvalidOperationException` "round N does not exist" (đọc ván trước mọi tài khoản); đóng, quyết toán, đóng băng, huỷ: `false` | `BauCuaCompactionTests` |
| Xóc Đĩa (6) | `xd:bet:…` (`XocDiaRoundStore.cs:825`), `xd:settle\|void:{ván}` (`:664`) | lô cược: `InvalidOperationException`, để lại ký quỹ rỗng (thông báo — lô mở ký quỹ trước khi đọc ván là có chủ đích, lượt nén sau quét); đóng, quyết toán, đóng băng, huỷ: `false` | `XocDiaCompactionTests` |
| Rồng Hổ (12) | `rh:bet:…` (`RongHoRoundStore.cs:844`), `rh:settle\|void:{ván}` (`:674`) | lô cược: `InvalidOperationException`; đóng, quyết toán, đóng băng, huỷ: `false` | `RongHoCompactionTests` |
| Lô Đề (13) | `ld:bet:…` (`LoDeDrawStore.cs:670`), `ld:settle\|void:{kỳ}` (`:453`) | bán vé: `NoSuchDraw`, trước khi chạm tài khoản | `LoDeCompactionTests` |
| Baccarat (11) | `bac:bet:…` (`BaccaratRoundStore.cs:689`), `bac:settle\|void:{ván}` (`:516`) | lô cược: `InvalidOperationException`; đóng: `BaccaratClose(false, null)`; quyết toán, đóng băng, huỷ: `false` | `BaccaratCompactionTests` |
| Slot quay (15) | `sl:spin:{RequestId}` (`SlotSpinStore.cs:166`) | **trước B5: được chơi lần hai** (§3.3); nay `SlotSpinRefusal.Compacted` | `SlotCompactionTests`; đua với lô đang commit: `LedgerCompactionTests.A_spin_asked_again_while_its_compaction_commits_is_refused` |
| Trên Dưới (16) | `td:bet:{phiên}` (`TrenDuoiSessionStore.cs:119`, mã rút trong lời gọi), `td:step:…` (`:315`), `td:stop:…` (`:535`) | mở: một phiên mới (cách 2); bước, dừng: `TrenDuoiUnserved.Stale` | `TrenDuoiCompactionTests` |
| Roulette (17) | `rl:bet:…` (`RouletteRoundStore.cs:734`), `rl:cancel:{RequestId}` (`:1103`), `rl:settle\|void:{ván}` (`:558`) | lô cược, huỷ cược: `InvalidOperationException` (đọc ván trước); quyết toán, đóng băng, huỷ: `false` | `RouletteCompactionTests` |
| Aviator (18) | `av:bet:…` (`AviatorRoundStore.cs:864`), `av:cash:…` (`:1031`), `av:settle:…` (`:651`), `av:void:…` (`:747`) | cược gắn ván (như host gửi lại): `Closed`, không thu, để lại ký quỹ rỗng (thông báo); rút tay: `AlreadyCashedOut` (lệnh không mang ván, tới cược mới nhất — đã trả); tự rút đến hạn: rỗng; quyết toán, đóng băng, huỷ: `false` | `AviatorCompactionTests` |
| Sun Rồng (20) | `sr:bet:…` (`SunRongRoundStore.cs:867`), `sr:settle\|void:{ván}` (`:699`) | cược: `InvalidOperationException`; quyết toán, đóng băng, huỷ: `false` | `SunRongCompactionTests` (mới ở B5: trước đó không bài nào nén Sun Rồng) |
| Blackjack (14) | `bj:bet\|pair:{ván}:{người}:{RequestId}` (`BlackjackRoundStore.Play.cs:116`), `bj:deal:…` (`:278`), `bj:{nước}:{ván}:{người}:{tay}` (`:528`), `bj:settle:…` (`:865`), `bj:void:…` (`:1071`) | cược (cả cược đôi): `WrongPhase`, để lại ký quỹ rỗng (thông báo); chia: `false`; nước (chịu thua, ngưng): `WrongPhase`; đóng băng, huỷ: `false`; quyết toán: ném lỗi "Refused: WrongPhase." trước khi mở tài khoản nào | `BlackjackCompactionTests` |
| Xèng (22) | `xg:bet:…` (`XengRoundStore.cs:704`), `xg:settle\|void:{ván}` (`:486`) | lô cược: `InvalidOperationException`; quyết toán, đóng băng, huỷ: `false` | `XengCompactionTests` |
| Keno (21) | `kn:bet:…` (`KenoRoundStore.cs:995`), `kn:ticket:…` (`:1383`), `kn:settle\|void:{ván}` (`:762`) | lô cược, lệnh mua vé: `InvalidOperationException`; quyết toán, đóng băng, huỷ: `false` | `KenoCompactionTests` |
| X2 (19) | `sl:x2:start:{mã}` (`SlotGambleStore.cs:260`), `sl:x2:pick:…` (`:341`), `sl:x2:collect:…` (`:401`) | lần lật đầu: **trước B5: được chơi lần hai** (§3.3); nay `SlotGambleRefusal.Compacted`. Lần lật sau, lần thu: chỉ trả qua `UPDATE` có điều kiện ⇒ 0 dòng | `BigSlotCompactionTests` |
| Kỳ Lân (26) | `ql:bet:…` (`QilinRoundStore.cs:886`), `ql:settle\|void:{ván}` (`:718`) | cược: `InvalidOperationException`; đóng: `QilinClose(false, null)`; quyết toán: `false` | `QilinCompactionTests` |
| Xì Dách (23) | `xd:bet:{ván}:{người}:{lệnh}` (`XiDachRoundStore.Play.cs:152`), `xidach:settle\|void:{ván}` (`:990, :1193`) | lệnh cược (cùng `commandId`): `Refused(WrongPhase)`, để lại ký quỹ rỗng (thông báo); rút, dằn: `Refused(WrongPhase)`; nước của khách: `None`; quyết toán, huỷ: `false` | `XiDachCompactionTests` |
| cc30 slot (25) | `cc30slot:{phiên}:1` (`Cc30SlotSessionStore.cs:100`), `cc30slot:{phiên}:{bước}` (`:545`) | lượt trả tiền: **trước B5: được chơi lần hai** (§3.3); nay `Cc30SlotRefusal.Compacted`. Bước sau: `UPDATE` có điều kiện ⇒ từ chối | `Cc30SlotCompactionTests` |
| Chắn (28) | `chan:hold:…` (`ChanRoundStore.Play.cs:64`, mã rút trong lời gọi), `chan:settle:…` (`:429`), `chan:void:…` (`:527`) | giữ: một ván mới (cách 2, không gửi lại); nước của ghế (cùng mã lệnh): `NotPlaying`; nhịp đồng hồ: `(false, false)`; quyết toán, huỷ: `false` | `ChanCompactionTests` |
| Cờ Úp (29) | `coup:start:…` (`CoUpStore.Round.cs:71`, mã rút trong lời gọi), `coup:settle:…` (`:488`), `coup:void:…` (`:591`) | bắt đầu: một ván mới (cách 2, không gửi lại); nước đi (cùng mã lệnh): `Refused(WrongPhase)`; quyết toán, huỷ: `false` | `CoUpCompactionTests` |
| Bắn Cá (30) | `banca:in:{phiên}` (`BanCaSessionStore.cs:511`, mã rút trong lời gọi), `banca:up:…` (`:1943`), `banca:out:…` (`:2043`), `banca:b:{phiên}:{lô}` (`BanCaRecords.cs:239`) | lô đạn, đóng: `InvalidOperationException` "No session N."; nạp thêm: `null`; mở (cùng yêu cầu, cùng vé): `SessionEnded` — chỉ đăng nhập chặn, xem dưới bảng | `BanCaCompactionTests` |
| Live (32) | `live:bet:…` (`LiveBetStore.cs:573`), `live:settle:…` (`:386`), `live:void:…` (`:486`), `live:operator-void:…` (`LiveBetStore.Operator.cs:27`) | lô cược: `InvalidOperationException`; quyết toán, đóng băng, hoàn, huỷ tay của người vận hành: `false` | `LiveCompactionTests` |
| Bàn bài theo bàn (9, 10) | `tx:card-buyin:{ghế}:{n}`, `tx:card-cashout:{ghế}` (`CardTableStore.Stack.cs:33, 37`) | mua chip: `Invalid` (khoá ngoại tới lần ngồi, 23503); kết ghế: `false`; quyết toán: `NoSuchRound`; chia lại: ném lỗi; quét chip kẹt: không còn gì | `CardTableCompactionTests.Nothing_of_a_compacted_table_is_written_again` |

- **Ký quỹ rỗng sau lần gửi lại bị từ chối** (Tài Xỉu, Sicbo, Xóc Đĩa, Aviator, Blackjack, Xì Dách, mở phiên Bắn Cá): tài khoản ký quỹ phải có
  trước giao dịch để khoá được, nên được mở trước khi lệnh bị từ chối. Không tiền, không vi phạm: đối soát báo thông báo ("was opened again
  by a request sent after it"), lượt nén sau quét. Các bài đòi đúng tập ván có thông báo đó.
- **Mở phiên Bắn Cá — chỉ đăng nhập chặn.** Trước khi nén, cùng yêu cầu (cùng vé bàn) bị `AlreadyOpen` nhờ `uq_banca_session_ticket` trên
  mọi phiên (V340:158); dòng đó đi theo lô nén. Sau nén, nếu đăng nhập còn sống thì một phiên mới mở — thử tạm trên pg-test: ví chính
  100.000 → 0 vào ký quỹ phiên mới (tiền của chính người đó, đóng phiên là về). Trên prod không tới được:
  - đăng nhập của người sống 30 ngày từ lúc đăng nhập (`LoginPolicy.LoginLifetime`), còn P7b chỉ nén phiên đóng trước đầu ngày nghiệp vụ
    30 ngày trước ⇒ lúc phiên bị nén, đăng nhập đã mở nó đã chết: `SessionEnded`;
  - vé do server rút mới mỗi lần mở (`BanCaLobby.cs:235-237`); bot không mở phiên Bắn Cá (khách chỉ trong RAM).
  - Không bia mộ: vé do server sinh (luật của B5: bia mộ chỉ khi khoá không gắn với ván hay phiên do server sinh). Chốt: bài già hoá đăng
    nhập cùng phiên và đòi `LoginPolicy.LoginLifetime ≤ LedgerCompactor.DetailDays` — nâng tuổi đăng nhập là bài đỏ.
- **Lệnh mở ván rút mã trong lời gọi** (Trên Dưới, Chắn, Cờ Úp, Bắn Cá): gửi lại là một lần chơi mới, không phải lần ghi thứ hai; bài không
  gửi lại chúng. Bước do người lái tự làm mà không đi tiền (Blackjack đóng cược, hết pha kiểm; Xì Dách chia, lập kế hoạch) cũng không gửi.

### 3.3 Ba lỗ đã vá (B5): mã rút trước giao dịch, khoá đặt theo lệnh

| Lệnh | Khoá | Mã rút ở đâu | Vì sao lọt |
|---|---|---|---|
| Lượt quay slot (RK 15) | `sl:spin:{RequestId}` (`SlotSpinStore.cs:166`) | `SpinId` có sẵn trong lệnh trước khi gọi kho | lượt quay tạo dòng mới; không dòng cha nào phải còn |
| Lượt lật X2 đầu (RK 19) | `sl:x2:start:{mã}` (`SlotGambleStore.cs:260`) | `NewGambleId` rút một lần khi cú bấm tới, giữ trong `SlotGambleAim`; mọi lần thử lại dùng lại | `slot_gamble.spin_id` không có khoá ngoại: lượt thắng đã nén không chặn gì |
| Lượt quay trả tiền cc30 (RK 25) | `cc30slot:{phiên}:1` (`Cc30SlotSessionStore.cs:100`) | `SessionId` rút khi lệnh tới; ghế giữ 16 lệnh cuối của socket trong RAM (`OrdersKept`) | lệnh tạo phiên mới; không dòng cha |

- **Hậu quả trước khi vá:** gửi lại sau khi P7b đã nén dòng và giao dịch thì khoá trống, khoá duy nhất của dòng cũng trống ⇒ lệnh được
  chơi lần hai dưới mã cũ: trừ cược lần nữa, rút kết quả mới. Không in tiền, nhưng là một lần chơi không ai yêu cầu — phạm quy tắc 3. Chỉ
  đăng nhập hết hạn chặn được, do tình cờ: một đăng nhập sống 30 ngày, đúng bằng thời gian P7b chờ; đăng nhập của bot không bao giờ hết
  (V018).
- **Cách vá:** trong cùng giao dịch, ngay sau lần chèn dòng mới, kho gọi `LedgerTransactionContext.CompactionReachedAsync(loại, mã)`. Có
  lô P7b cùng loại với `last_round_id ≥ mã` ⇒ từ chối (`SlotSpinRefusal.Compacted`, `SlotGambleRefusal.Compacted`,
  `Cc30SlotRefusal.Compacted`), cả giao dịch lùi.
  - Lệnh mới không bao giờ bị từ chối nhầm: mọi mã P7b đã nén đều rút từ ≥ 30 ngày trước; sequence của ba loại không CACHE, chỉ tăng, một
    sequence cho cả họ ⇒ mã mới luôn lớn hơn mọi mã đã nén.
  - Đọc SAU lần chèn, không trước: dưới READ COMMITTED, lượt nén đang xoá dòng cùng khoá duy nhất làm lần chèn chờ nó commit (lần giành
    khoá sổ cái cũng chờ); câu đọc sau đó thấy lô vừa commit.
  - Chỉ lệnh TẠO được kiểm. Bước sau của phiên đang mở (lượt cc30 tiếp, lần lật X2 tiếp) không đọc bảng lô: phiên mở lâu không bị chặn.
  - Không bia mộ. Một chỉ mục: V558 `ix_compaction_batch_kind_last (reference_kind, last_round_id)` — câu đọc chạy ở MỌI lượt quay (cả
    bot), bảng lô lớn dần mỗi đêm (633 lô, 360 kB ngày 12/12; ~24 lô mỗi đêm).
  - Trên dây không gì đổi: các switch lời từ chối có nhánh mặc định (slot "hệ thống bận", X2 "không có gì để gấp đôi", cc30 lỗi hệ thống,
    bot slot ghi `SpinRefused`).
- **Bài:** `SlotCompactionTests`, `BigSlotCompactionTests`, `Cc30SlotCompactionTests` (gửi lại sau nén ⇒ `Compacted`, sổ không đổi);
  `LedgerCompactionTests.A_spin_asked_again_while_its_compaction_commits_is_refused` (gửi lại trong lúc lô nén đang commit). Đột biến:
  chốt luôn sai ⇒ 4 bài đỏ; `>=` → `>` ⇒ 4 bài đỏ.

### 3.4 Hai cặp game dùng chung khoá (B5)

| Cặp | Khoá chung | Hậu quả | Sửa |
|---|---|---|---|
| Bầu Cua ↔ Baccarat | `bc:settle:{ván}`, `bc:void:{ván}` | mã ván mỗi game một sequence ⇒ ván N của game đến sau gặp khoá của game đến trước, ý định khác ⇒ `IdempotencyConflictException`, ván không bao giờ quyết toán được | Baccarat sang `bac:` (cả `bac:bet:`) |
| Xóc Đĩa ↔ Xì Dách | `xd:settle:{ván}`, `xd:void:{ván}` | như trên | Xì Dách quyết toán/huỷ sang `xidach:`; cược giữ `xd:bet:` |

- **Trên prod (12/12, chỉ đọc):** chưa ván nào bị va, 0 ván ở cả bốn chiều. Mã ván Baccarat (≤ 69.145) và Xì Dách (≤ 168.952) nằm dưới
  vùng ván còn giữ của Bầu Cua (≥ 89.364) và Xóc Đĩa (≥ 450.019): khoá cũ đã bị P7b nén, và vùng giữ của hai game kia tiến nhanh hơn. Lỗi
  vẫn thật: cắn khi nén tạm dừng, hay ở một bản cài mới nơi hai game cùng chạy từ mã 1.
- **Đổi lúc deploy an toàn:** quyết toán/huỷ của cả hai game chuyển trạng thái có điều kiện (đúng 1 dòng) cùng giao dịch ⇒ lần làm lại
  dưới khoá mới sau lần đã xong dưới khoá cũ bị từ chối. Khoá lô cược Baccarat mang khoá lô của host (`{instance}:{n}`), không bao giờ
  được gửi sang host khác. Khoá cược Xì Dách giữ nguyên vì client gửi lại cùng `commandId` (`resendCount: 3`): lệnh gửi lại qua một lần
  deploy phải gặp lại đúng khoá; khoá cược Xóc Đĩa (`xd:bet:{ván}:{guid}:{n}`) không bao giờ trùng nó.
- **Các tiền tố còn lại:** không cặp nào khác. `tx:` của Tài Xỉu và `tx:card-…` của bàn bài khác chữ thứ hai; mỗi họ còn lại một tiền tố
  riêng (`sb` `rh` `ld` `sl` `td` `rl` `av` `sr` `bj` `xg` `kn` `ql` `cc30slot` `chan` `coup` `banca` `live`).
- **Bài:** `BaccaratRoundStoreTests.A_round_settles_whatever_Bau_Cua_round_has_its_id`,
  `XiDachRoundStoreTests.A_round_settles_whatever_Xoc_Dia_round_has_its_id`. Đột biến: trả tiền tố cũ ⇒ đỏ `IdempotencyConflictException`.

### 3.5 Khoá không bao giờ bị quên

Giao dịch của chúng không gắn loại ván nào P7b nén (§2) ⇒ khoá ở lại mãi:
- hũ: RK 24 `jackpot:pop:{lần nổ}` — phần hũ của người thật Aviator, Sun Rồng, Kỳ Lân, Rồng Hổ… đi bằng giao dịch riêng này, không theo
  ván; RK 34 `live:jackpot:{ván}`;
- tip Live RK 33 (`live:tip:`), lệnh cộng/trừ RK 35 (`admin-adjust:`, `money-request:`), giftcode RK 36, két RK 8 (`safe:`);
- không tham chiếu: `signup:`, `bot-refill:`, `house-topup:`, `e2e-transfer:`, `tx:card-rake-collect:`, `banca:seed:`, `td:seed:`,
  `td:jar:`;
- Poker AOF (RK 27, 31 — `pk:*`): chưa vào P7b.

Mã ván không bao giờ quay lại (`GENERATED ALWAYS AS IDENTITY`, sequence `NO CYCLE`) ⇒ một khoá gắn ván không bao giờ được tạo lại hợp lệ
cho một khoản khác — trong CÙNG họ khoá (§3.4 là chỗ hai họ từng chung một khoá).

---

## 4. Mốc cắt

- **Ngày của một ván = ngày nghiệp vụ (Asia/Ho_Chi_Minh) của lúc nó KẾT THÚC** (`settled_at`/`voided_at`/`ended_at` — đều là
  `clock_timestamp()` của DB trong giao dịch tiền). Trùng quy ước bảng xếp hạng ngày (`ix_round_settled`, V008). Câu hỏi Q1.
- Ranh giới ngày tính ở **một chỗ duy nhất**: `BusinessCalendar` (C#), quy tắc 14. SQL **không bao giờ** đổi múi giờ: C# truyền
  vào các **thời điểm** (`timestamptz`) đầu/cuối ngày; SQL chỉ so sánh thời điểm.
- **Kết thống kê ngày D** (`roll-up`): chỉ khi `now ≥ đầu(D+1) + 15 phút` (≫ 30 s sống tối đa của một giao dịch runtime), ngày
  D−1 đã kết (liên tục, không nhảy cóc), và đối soát toàn phần vừa sạch.
- **Nén** một ván: kết thúc **trước** `min(đầu(hôm nay − 30 ngày), mốc đã kết thống kê)`, trạng thái cuối, không phải ván mới nhất
  của game, và **chính nó qua các kiểm tra theo ván** của đối soát ngay trong giao dịch nén (§8). Chỉ ngày trọn vẹn.
- **Sàn cứng trong SQL**, độc lập với C#: hàm nén từ chối mọi ván có lúc kết thúc ≥ `now() − interval '30 days'` (phép trừ thời
  điểm, không phải ngày nghiệp vụ). Một bên gọi hỏng hay cố ý cũng không xoá được gì mới hơn 30 × 24 giờ. 30 là quyết định của
  chủ dự án: một hằng ở migration + một hằng ở C#, có test ép hai số bằng nhau.
- ~~**Chặn outbox**~~ — bỏ ở pha 2 (§14.2): bên nhận duy nhất (`LedgerBalancePublisher`) đọc lại sổ theo `transactionId`; giao
  dịch đã nén thì "không chạm người chơi nào", tin được xác nhận mà không làm gì — vô hại, không cần chặn.

---

## 5. Số dư sau nén: `số dư = Σ đã nén + Σ bút toán còn lại`

**Khác bản phác `THIET-KE-P7.md` §5 (bút toán "số dư mở màn") — và lý do:** chèn một bút toán vào `ledger.entry` sẽ **cộng vào
số dư** (`ledger.entry_apply`, AFTER ROW) và nhận `account_seq` mới; muốn nó "không đổi số dư" phải tắt trigger tiền — đúng thứ
quy tắc 9 cấm. Nó cũng phải **khoá dòng tài khoản**, kể cả các tài khoản nóng (`house_rake`, `house_capital`, 16 tài khoản phế
chờ, ví bot) ⇒ quyết toán đang chạy chờ khoá quá `lock_timeout` 5 s và **hỏng**.

**Thiết kế:** phần đã nén nằm ở một bảng **riêng, chỉ ghi thêm**; `ledger.account` (số dư, `entry_seq`) **không bị chạm**:

```
ledger.compaction_run     (id, by, started_at, cutoff, finished_at)          -- một lần chạy; finished_at ghi một lần
ledger.compaction_batch   (id, run_id, game_id, rounds, first/last round id, ended_from, ended_until,
                           transactions, entries, rows_deleted jsonb, escrows_deleted, at)
ledger.compaction_account (batch_id, account_id, game_id, debited ≥ 0, credited ≥ 0, entries > 0,
                           PRIMARY KEY (batch_id, account_id, game_id))
```

- Mỗi lô ghi, cho từng (tài khoản × game), **tổng âm và tổng dương của đúng các bút toán nó xoá** — tính từ chính các dòng bị
  xoá, trong cùng câu lệnh/giao dịch.
- Hàm nén **khẳng định trước khi COMMIT** (sai ⇒ ném lỗi, cả lô lùi): Σ(credited − debited) của lô = 0 (cả lô là các giao dịch
  trọn vẹn); mỗi tài khoản ký quỹ bị xoá có số dư 0 và mọi bút toán của nó nằm trong lô; không bút toán nào của
  `coin_issuance`; số bút toán ghi nhận = số dòng đã xoá.
- Bất biến đối soát mới: với mọi tài khoản, `balance = Σ (credited − debited) + Σ amount của bút toán còn lại`. Vì nén không đổi
  `balance` và xoá đúng số nó ghi, bất biến **được giữ ở mọi lần COMMIT** — không có thời điểm "đang nén dở".
- `account_seq` của bút toán còn lại vẫn đúng (không đánh lại); chuỗi `balance_after` không còn liên tục từ 1 — không kiểm tra hay
  mã nào dựa vào điều đó (đã đọc: `PostgresLedger.cs:396-409, 722-740` chỉ đọc bút toán của một giao dịch còn tồn tại).
- **Không khoá dòng `ledger.account` nào** (trừ dòng ký quỹ chết sắp xoá) ⇒ nén không bao giờ chặn tiền đang chạy. Đây là một
  đột biến (M12).

---

## 6. Thống kê (VIP, xếp hạng, P&L bot)

### 6.1 Chọn hình dạng (a): kết thống kê theo ngày, ghi bởi lệnh nén — chạy HẰNG NGÀY cho hôm qua

| | (a) Kết theo ngày, ngoài đường tiền | (b) Cộng dồn ngay trong giao dịch quyết toán |
|---|---|---|
| Đường tiền | **Không đổi một dòng** | Sửa quyết toán + huỷ của 3 game (thêm UPSERT N dòng mỗi ván, trong giao dịch giữ khoá ví/nhà) ⇒ soát đường tiền lại cả 3 |
| Độ tươi | Thống kê đến hết hôm qua; "hôm nay" đọc từ dòng thô (≤ 1 ngày, có chỉ mục theo người chơi) | Tức thì |
| Sai lệch | Tính từ dòng thô **đã đối soát**; còn dòng thô 30 ngày ⇒ đối soát thống kê = dòng thô hằng ngày (N2) | Một lỗi cộng dồn vẫn kiểm được trong 30 ngày (so dòng thô) — sau đó vĩnh viễn |
| Người đọc | Phải ghép: thống kê ≤ mốc + dòng thô > mốc (cho sẵn một hàm, §6.3) | Một bảng |

Chọn **(a)** vì nó không chạm đường tiền và mọi con số được tính lại từ dòng đã đối soát. Chạy kết **hằng ngày cho hôm qua**
(không đợi 30 ngày) nên phần dòng thô người đọc phải cộng chỉ là ~1 ngày. (b) có thể thêm sau nếu VIP cần tổng trọn đời tức thì
và rẻ — khi đó (a) thành chốt kiểm của nó.

### 6.2 Bảng `report.player_day` — theo người chơi × **game** × ngày (không cộng gộp qua game)

```
report.player_day (
    player_id     bigint   REFERENCES identity.player (id),
    game_id       smallint,             -- 100 Tài Xỉu · 407 Sicbo · 1 Tiến Lên · (game bài sau: gid của nó)
    business_day  date,                 -- ngày nghiệp vụ của lúc VÁN KẾT THÚC (do C# đặt, §4)
    rounds        integer,              -- ván đã quyết toán có người chơi này
    voided_rounds integer,              -- ván bị huỷ có người chơi này
    staked        bigint,               -- Σ tiền rời player_main vào ván (TX/Sicbo: Σ cược; bài: Σ hold), CẢ ván huỷ
    voided        bigint,               -- phần của staked thuộc ván bị huỷ (hoàn nguyên)
    refunded      bigint,               -- Tài Xỉu: hoàn do cân cửa; game khác 0
    won           bigint,               -- Σ max(net, 0) TỪNG VÁN (net = tiền về player_main − staked của ván đó)
    lost          bigint,               -- Σ max(−net, 0) từng ván
    rake          bigint,               -- phế người chơi chịu (TX: round_player.rake; bài: card_round_seat.rake; Sicbo 0)
    table_stake   bigint,               -- bàn bài: Σ mức cược bàn (card_round.stake) của ván đã quyết toán; game khác 0
    PRIMARY KEY (player_id, game_id, business_day),
    CHECK (mọi cột ≥ 0, voided ≤ staked, refunded ≤ staked)
)
```

- Ánh xạ từ dòng thô (một định nghĩa duy nhất, hàm SQL `report.round_contributions(from, until)` — dùng chung cho kết ngày, đối
  soát và người đọc): TX từ `round_player` (`net = refund + payout − stake`), Sicbo từ `sicbo_round_player` (`net = returned −
  stake`), bài từ `card_round_seat` (`staked = hold`, `net = net`, đã gồm phế). Ván huỷ: `net = 0`, đếm vào `voided_rounds`/`voided`.
- Đồng nhất thức kiểm được với sổ cái: **Σ ghi nợ player_main = staked**, **Σ ghi có player_main = staked + won − lost** (TX: cược
  ra, `refund + payout` về; Sicbo: cược ra, `returned` về; bài: `hold` ra, `hold + net` về; huỷ: về đúng `staked`).
- "Doanh số" kiểu VIP lấy được mọi biến thể: cược gộp `staked − voided`, cược khớp TX `staked − voided − refunded`, bài theo
  `table_stake` hoặc `won + lost`. **Phiên VIP chọn và duyệt bảng này trước khi chốt** — mọi số KHÔNG giữ ở đây sẽ **mất vĩnh
  viễn** cho các ngày đã nén (Q2).
- Kích thước: ~200 bot + vài người × 3 game ≈ 600 dòng/ngày ≈ 0,1 MB/ngày. Trọn đời = Σ theo ngày (không bảng trọn đời riêng —
  thêm một bản sao là thêm một thứ phải đối soát).
- Bot và tài khoản thử cũng có dòng; người đọc lọc theo `identity.player.kind` / `is_test_account`.

### 6.3 Mốc đọc được và tính "đúng tuyệt đối" khi nén đang chạy

```
report.rollup_day (business_day PRIMARY KEY, day_from timestamptz, day_until timestamptz, rows, rolled_at, by)  -- chỉ ghi thêm
report.horizon() → (rolled_up_day date, rolled_up_until timestamptz, compacted_until timestamptz)              -- STABLE
report.player_lifetime(player_id) → một dòng mỗi game_id                                                   -- STABLE, MỘT câu lệnh
```

- `rolled_up_until` = `day_until` của ngày đã kết mới nhất: **mọi ván kết thúc trước mốc này nằm trong thống kê; mọi ván kết thúc
  từ mốc này trở đi chỉ nằm trong dòng thô.** Trọn đời = `Σ report.player_day (ngày ≤ rolled_up_day)` + `Σ round_contributions
  (rolled_up_until, ∞)`. Người đọc lọc dòng thô **theo lúc kết thúc**, không theo "còn tồn tại" ⇒ dòng thô cũ hơn mốc (chưa
  xoá, hoặc ván mới nhất được giữ) không bao giờ bị đếm hai lần.
- **Kết ngày D là MỘT giao dịch:** chèn các dòng `player_day` của D **và** dòng `rollup_day` của D (mốc dời từ đầu D sang cuối D).
  Một câu lệnh (một snapshot) thấy hoặc (mốc cũ, chưa có D, dòng thô D được đếm) hoặc (mốc mới, có D, dòng thô D bị bỏ qua) — cả
  hai đúng tuyệt đối. Đột biến M8.
- **Xoá dòng thô chỉ ở dưới mốc** (hàm nén từ chối ván kết thúc ≥ `rolled_up_until`, M9) ⇒ người đọc không bao giờ đọc vùng đang
  bị xoá ⇒ việc xoá theo lô **vô hình** với mọi người đọc, ở mọi lô.
- Người đọc nhiều câu lệnh phải đặt chúng trong MỘT giao dịch `REPEATABLE READ`, hoặc gọi `report.player_lifetime` (một câu lệnh,
  hàm `STABLE` dùng snapshot của câu gọi). Pha 2 viết hàm này, phiên VIP dùng nó thay vì tự ghép.

---

## 7. Đối soát

### 7.1 Kiểm tra hiện có — KHÔNG lọc theo mốc (trả lời yêu cầu "giới hạn kiểm tra theo ván về ván mới hơn mốc")

Không kiểm tra nào đọc được một **ván nén dở**: một ván, các dòng của nó, giao dịch, bút toán và tài khoản ký quỹ của nó bị xoá
trong **một** giao dịch DB; đối soát đọc **một** snapshot `REPEATABLE READ READ ONLY` (`LedgerReconciler.RunAsync`) ⇒ thấy cả ván
hoặc không thấy gì. Có test chạy đối soát **giữa** một lô (chặn lô bằng khoá) — tách lô làm hai giao dịch thì đỏ (M3).

**Tôi đề nghị KHÔNG thêm bộ lọc "mới hơn mốc"**, với bằng chứng: những ván còn nằm **dưới** mốc chính là những ván nén **từ chối**
— chưa kết thúc, bị cách ly, không qua kiểm tra theo ván — hoặc ván mới nhất của game. Lọc theo mốc sẽ **giấu đúng những ván cần
nhìn nhất**. Các kiểm tra theo ván hiện nay đã chỉ đọc ván **còn tồn tại**, tức là đã "giới hạn" đúng cách. Chi phí (đọc 30 ngày
mỗi 5 phút) là chuyện riêng — đo ở diễn tập (Q8).

| Nhóm | Kiểm tra (tên `ReconciliationCheck`) | Sau nén |
|---|---|---|
| Tài Xỉu — theo ván, đi từ `game.round` | `EndedRoundEscrowIsEmpty`, `RoundOutcomeReturnsItsStakes`, `RoundRakeIsBooked`, `RoundOutcomeFollowsItsDice`, `RoundMatchedIsEachSidesStake`, `RoundPositionsEqualTheirBets`, `RoundPaidEachPlayerItsOutcome` | Không đổi. Ván bị xoá trọn ⇒ không còn dòng nào để đọc. |
| Tài Xỉu — chỉ ván sống | `LiveRoundEscrowHoldsItsBets`, `GameKeepsItsSchedule` (`GameScheduleSql`) | Không đổi (ván sống không bao giờ bị nén). |
| Tài Xỉu — ván mới nhất | `GameKeepsItsSchedule` (`GameIdleSql`), thông báo `ClosedSwitchSql`, `GameHasItsSwitch` | Không đổi nhờ quy tắc "giữ ván mới nhất mỗi game" (M10). |
| Sicbo — theo ván | `SicboEndedRoundEscrowIsEmpty`, `SicboPositionsEqualTheirBets`, `SicboRoundPaidEachPlayerItsReturn` | Không đổi (ván xoá trọn: vị thế, cược, cửa, giao dịch `reference_kind 5`, ký quỹ kind 21). |
| Sicbo — chỉ ván sống | `SicboLiveRoundEscrowHoldsItsBets`, `SicboGameKeepsItsSchedule` | Không đổi. |
| Bàn bài — theo ván | `CardRoundPostsWhatItsRowsSay`, `CardRoundRowsAddUp`, `CardRoundHasExactlyItsTransactions` (cả nhánh "giao dịch trỏ vào ván không tồn tại" — chính là máy dò gửi-lại) | Không đổi. |
| Bàn bài — chỉ ván sống/cách ly | `CardTableStackHoldsItsLiveHolds`, `NoQuarantinedCardRound`, `NoCardRoundLeftInDoubt`, `NoCardRoundOutlivesItsHost` | Không đổi. |
| Sổ cái — theo giao dịch | `TransactionSumsToZeroPerAsset`, `TransactionHasAtLeastTwoEntries`, `NegativeBalanceAllowedByKind`, `BalancesSumToZeroPerAsset`, `LedgerVisible` | Không đổi (xoá giao dịch trọn; số dư không đổi). |
| **Tổng trên toàn lịch sử** | **`BalanceEqualsSumOfEntries`** | **SỬA:** `balance = Σ(credited − debited) đã nén + Σ bút toán còn lại`. |
| **Tổng trên toàn lịch sử** | **`CardRakeIsAccountedFor`** (nhánh thứ ba: phế các ván đã quyết toán = phế chờ + đã gom) | **SỬA:** "phế các ván" = Σ `card_round.rake` còn lại **+ Σ credited đã nén của tài khoản phế chờ (kind 32)**. Gom phế (kind 4) không bao giờ bị nén nên vế "đã gom" giữ nguyên. |

### 7.2 Kiểm tra mới (5)

- **N1 `CompactionBatchBalances`** — mỗi lô: Σ(credited − debited) = 0; số bút toán ghi nhận khớp `compaction_batch.entries`.
- **N2 `StatisticsMatchRoundRows`** — với mọi ngày đã kết mà dòng thô còn (cửa sổ 30 ngày): `report.player_day` = `round_contributions`
  của ngày đó, theo (người chơi, game), hai chiều (thiếu dòng/thừa dòng/lệch số).
- **N3 `StatisticsMatchCompactedLedger`** — với mọi (người chơi, game): Σ debited/credited đã nén trên `player_main` = (thống kê
  của các ngày đã kết) − (đóng góp của các ván đã kết nhưng **còn** dòng thô). Tức là **"trọn đời = thống kê + dòng thô" đối chiếu
  độc lập với sổ cái**, đúng tới từng đồng: `debited = staked`, `credited = staked + won − lost`.
- **N4 `NoRoundTransactionOutlivesItsRound`** — giao dịch `reference_kind 2` (Tài Xỉu) / `5` (Sicbo) / `7` (Bầu Cua) / `6` (Xóc Đĩa) trỏ vào ván không tồn tại
  (bàn bài đã có); và tài khoản ký quỹ (kind 20/21) của ván không tồn tại. Vế sau có thật: một lần gửi lại lô cược gọi
  `EnsureAccountAsync(<ký quỹ>, roundId)` **trước** giao dịch tiền (`TaiXiuRoundStore.cs:723`, `SicboRoundStore.cs:545`) — giao
  dịch tiền bị từ chối (khoá ngoại) nhưng tài khoản ký quỹ rỗng được tạo lại. Vô hại về tiền (số dư 0), nhưng là dấu vết một lần gửi lại: báo, không im lặng.
- **N5 `CompactionHorizonHolds`** — `compacted_until ≤ rolled_up_until`; ngày kết liên tục; không ván nào kết thúc trước
  `compacted_until` còn lại, trừ ván mới nhất của game và ván chưa kết thúc. Một ván bị nén từ chối hiện ra ở đây (và ở kiểm tra
  theo ván đã từ chối nó) — không bao giờ im lặng.

### 7.3 Đối soát trước / sau

Lệnh nén: (1) chạy đối soát toàn phần — không sạch ⇒ **từ chối, thoát 3**, không đụng gì; (2) kết ngày + nén; (3) chạy đối soát
toàn phần lần nữa và in kết quả trong dòng JSON. Đối soát định kỳ (5 phút) có thêm 5 kiểm tra trên.

---

## 8. Cách chạy

**Lệnh worker `ledger-compact --by <tên> [--dry-run]`** (cờ `--max-batches <n>` của bản phác này không được làm —
`backend/src/Platform.Infrastructure/Ledger/Compaction/CompactionCommand.cs:30`; ghi 2026-11-25, làn vòng đời dữ liệu) — theo mẫu `tables-*`: một dòng JSON ra stdout, mã
thoát 0 xong · 3 từ chối · 4 không chạy được; thêm vào bảng lệnh `Program.cs`, nhãn Dockerfile, `tools/test_worker_commands.py`,
`docs/VAN-HANH.md`.

Trình tự:
1. **Một người nén:** khoá tư vấn phiên `pg_try_advisory_lock` — đang có người nén ⇒ thoát 3.
2. **Tiền kiểm:** đối soát sạch; không tin outbox chưa xử lý cũ hơn mốc.
3. **Kết ngày** cho từng ngày đã qua (+15 phút) chưa kết, theo thứ tự — mỗi ngày một giao dịch (§6.3). Lặp lại an toàn: ngày đã kết
   ⇒ bỏ qua (khoá chính `rollup_day`).
4. **Nén theo lô:** mỗi lô ≤ N ván của MỘT game (N ban đầu 500 — chỉnh theo số đo diễn tập để mỗi câu lệnh ≪ 30 s), mỗi lô MỘT giao
   dịch: chọn ván đủ điều kiện `FOR UPDATE` (ván chết — không ai khác cập nhật) → chạy **kiểm tra theo ván của đối soát** giới hạn
   vào đúng các ván đó (cùng SQL của `LedgerReconciler`, thêm tham số tập ván — một bản SQL, không chép) → gọi hàm nén → COMMIT.
   Nghỉ ~200 ms giữa các lô.
5. **Kết thúc:** ghi `finished_at`; đối soát lại; dọn không-phải-tiền (§2); in JSON (số ngày kết, số lô, ván/giao dịch/bút toán/dòng
   đã xoá theo bảng, thời gian, kết quả đối soát).

**Chết giữa chừng:** mỗi lô là một giao dịch ⇒ lô dở tự lùi; chạy lại tiếp từ ván còn lại. Lần chạy dở để lại `compaction_run`
không có `finished_at` — lần sau báo một dòng "lần trước không xong" rồi chạy tiếp; `compacted_until` chỉ dời theo lần chạy xong.

**Quyền (theo bài học P1, `CLAUDE.md` §3.3):** vai trò mới `ledger_compactor` **NOLOGIN**, không là thành viên/không có thành viên
(kiểm cả hai chiều như V002), sở hữu hai hàm `SECURITY DEFINER`: `report.roll_up_day(day, day_from, day_until, by)` và
`ledger.compact_rounds(run, game, round_ids, by)`. Chỉ nó có `DELETE` trên các bảng ở §2 và `INSERT` trên `report.*`/
`ledger.compaction_*`. `platform_app` **chỉ có `EXECUTE`** — không `DELETE` trực tiếp bảng nào. Hàm tự thực thi mọi luật (sàn 30
ngày, trạng thái cuối, dưới mốc thống kê, không phải ván mới nhất, cân bằng lô) và **từ chối cả lô** nếu một ván không đủ điều
kiện. Mã lỗi mới `LDG07…` cho từ chối của nén.

**Ảnh hưởng tới game đang chạy:** nén chỉ chạm dòng của ván đã chết; khoá bảng `ROW EXCLUSIVE` (tương thích mọi DML); không khoá
dòng tài khoản sống; không DDL. Rủi ro còn lại là **IO/WAL** (~1,5 triệu dòng xoá mỗi ngày) và autovacuum — diễn tập đo p99 quyết
toán khi có và không có nén (§10). Lịch chạy: 1 lần/ngày lúc vắng (đề xuất 04:30 giờ VN) — Q4.

**Người đọc phải sửa ở pha 2** (vì dòng thô cũ sẽ biến mất):
- `BotReportQuery` (`Reporting/BotReportQuery.cs`): "turnover" đang đọc `game.bet` (chỉ Tài Xỉu, toàn lịch sử) ⇒ đọc
  `report.player_lifetime`. "issued" đọc `coin_issue` — không bị nén, giữ nguyên.
- `TestAccountMark` (`Operations/TestAccountMark.cs:74`): "chưa từng cược" = không có `game.round_player` ⇒ thêm "không có dòng
  `report.player_day`" (không thì người đã cược > 30 ngày trước bị đánh dấu là tài khoản thử).
- Lịch sử cược (TX 1009, Sicbo) và bản ghi nước đi của ván bài (`card_round.record`): chỉ còn 30 ngày — đúng quyết định "giữ 30 ngày
  chi tiết". Bảng xếp hạng ngày đọc ván hôm nay — không ảnh hưởng.

---

## 9. Thuật ngữ mới (cho bảng `CLAUDE.md`, tôi không tự sửa)

nén sổ → `LedgerCompaction`; lô nén → `CompactionBatch`; phần đã nén của tài khoản → `compaction_account` (debited/credited); kết
thống kê ngày → `RollUp` / `report.rollup_day`; mốc thống kê → `report.horizon()` (`rolled_up_until`); thống kê người chơi-ngày →
`report.player_day`; đóng góp của ván → `report.round_contributions`.

---

## 10. Chứng minh

**Test (PostgreSQL thật, như mọi test đường tiền):** mỗi luật ở §4–§8 một test; đua song song (đối soát giữa lô; quyết toán trên
`house_rake` trong lúc một lô mở — không bị chặn; hai lệnh nén cùng lúc — một bị từ chối); chết giữa lô (huỷ kết nối trước COMMIT
⇒ không gì đổi, chạy lại xong). Ván "cũ 31 ngày" trong test được tạo bằng đường thật rồi **lùi đồng loạt mọi mốc thời gian** dưới
vai trò chủ DB (`session_replication_role = replica`) — sàn 30 ngày trong SQL không có đường tắt cho test.

**Diễn tập (theo yêu cầu "reconcile → compact → reconcile → replay a key"):**
1. Dựng DB mang **hình dạng production**: (A) cục bộ — chạy đúng các store thật của 3 game + bot ~1 ngày khối lượng (~300.000 cược);
   (B) **bản khôi phục từ sao lưu production** — tôi không được chạm VPS, cần trưởng nhóm/chủ dự án cung cấp bản dump hoặc tự chạy (Q5).
2. Lùi mọi mốc thời gian 31 ngày (một script SQL, ghi vào nhật ký).
3. **Đối soát** ⇒ sạch. Chụp: số dư mọi tài khoản; trọn đời mọi (người chơi, game) qua `report.player_lifetime`; số dòng mỗi bảng.
4. **Nén** (kết ngày + xoá) trong khi bot vẫn cược; đo thời gian mỗi lô, WAL sinh ra, p99 quyết toán.
5. **Đối soát** ⇒ sạch. Số dư mọi tài khoản **giống hệt**; trọn đời mọi (người chơi, game) **giống hệt**; số dòng giảm đúng như
   `compaction_batch` ghi; Σ mọi lô = 0.
6. **Gửi lại khoá:** với một ván đã nén của mỗi loại — bet/settle/void Tài Xỉu, bet/settle/void Sicbo, hold/settle/void bàn bài —
   gửi lại **đúng lệnh cũ** (cùng khoá, cùng ý định) ⇒ bị từ chối, số giao dịch sổ không đổi, đối soát sạch.
7. Giết worker giữa lô (`kill -9`) ⇒ chạy lại ⇒ xong, đối soát sạch.

Kết quả diễn tập ghi vào `docs/soat/p7b/` + `docs/NHAT-KY.md`, như M1 của P6.

---

## 11. Đột biến (12 — chỉ luật tiền của P7b)

| # | Đột biến | Test phải đỏ |
|---|---|---|
| M1 | Bỏ vế "đã nén" khỏi `BalanceEqualsSumOfEntries` **hoặc** `CardRakeIsAccountedFor` | nén xong ⇒ đối soát phải sạch |
| M2 | Lô ghi `compaction_account` thiếu một tài khoản (vd. bỏ tài khoản nhà) | khẳng định Σ lô = 0 trong hàm / N1 |
| M3 | Một ván nén thành hai giao dịch (game rows trước, sổ sau) | đối soát chạy giữa lô thấy nửa ván / N4 |
| M4 | Bỏ sàn 30 ngày trong SQL | ván kết thúc 29 ngày 23 giờ trước bị từ chối |
| M5 | Cho trạng thái chưa cuối lọt vào (TX 2/5, bài 1/4) | ván bị cách ly / đóng cược không bao giờ bị nén |
| M6 | Bỏ kiểm tra theo ván trong lô | ván bị sửa tay (chủ DB đổi `payout`) bị nén từ chối, nêu tên |
| M7 | Kết ngày đếm ván huỷ như ván chơi (hoặc bỏ `refunded`) | N2 + trọn đời trước/sau bằng nhau |
| M8 | Dời mốc ở giao dịch khác với chèn thống kê | người đọc chen giữa (chặn bằng khoá) thấy tổng sai |
| M9 | Bỏ chặn "chỉ xoá dưới `rolled_up_until`" | xoá ván chưa kết thống kê bị từ chối |
| M10 | Không giữ ván mới nhất của game | game nghỉ 31 ngày: ván sau tiếp `sid`/`gn`, `GameIdle` vẫn thấy ván |
| M11 | Xoá cả `card_hold_answer` của ván | gửi lại hold trên bàn mở đúng epoch ⇒ bị từ chối, không tiền nào đi |
| M12 | Lô khoá dòng tài khoản (`FOR NO KEY UPDATE` trên tài khoản bị chạm) | quyết toán chạm `house_rake` trong lúc lô mở không bị chặn |

Kèm (không tính là đột biến luật tiền): quyền — `platform_app` không `DELETE` được bảng nào của §2 (test quyền như V002).

---

## 12. Dung lượng giải phóng (theo nhịp hôm nay)

- **Nén được ≈ 330 MB/ngày** (§1): ~10 GB mỗi 30 ngày, ~120 GB mỗi năm không còn phải giữ.
- **Trạng thái ổn định:** các bảng trên giữ ~30 ngày ≈ **10 GB** (cộng chỉ mục) thay vì +330 MB/ngày mãi mãi. Từ ngày thứ 31, mỗi
  ngày nén trả lại ~1 ngày chỗ trống **để PostgreSQL dùng lại** (sau autovacuum) — DB **đi ngang**, tệp **không co lại** với hệ điều
  hành (muốn co phải `VACUUM FULL` — khoá độc quyền, không dùng — hoặc `pg_repack` — cần cài, xin duyệt; Q7).
- **Giữ thêm mãi:** thống kê ~0,1 MB/ngày; `compaction_account` ~0,3 MB/ngày (≈ vài lô × ~250 tài khoản); bia mộ
  `card_hold_answer` ~50 B/ván bài; giao dịch không gắn ván (cần đo, Q6).
- Đối chiếu đĩa: `THIET-KE-P7.md` §5 ghi 56 GB trống. Không nén: +460 MB/ngày ⇒ đầy sau ~120 ngày (≈ 170 ngày nếu outbox được dọn).
  Có nén + dọn outbox: tăng trưởng còn lại chỉ là phần giữ mãi ở trên.

---

## 13. Câu hỏi mở (cho chủ dự án / phiên VIP)

- **Q1** Ngày của ván = ngày **kết thúc** (khớp xếp hạng ngày hiện có). Đồng ý?
- **Q2** (phiên VIP) Duyệt cột `report.player_day` **trước lần nén đầu tiên** — số nào không giữ là mất vĩnh viễn cho ngày đã nén. Riêng
  bàn bài: `staked` là **hold** (mức lỗ tối đa), không phải "cược"; doanh số VIP bài nên lấy `table_stake`, `won + lost`, hay cách khác?
- **Q3** Chat, thông báo đã hiện, chỗ ngồi đã rời: xoá sau 30 ngày (không thống kê)? "Báo quây", nhật ký chuyển máy, bàn: giữ mãi?
- **Q4** Lịch: kết ngày phải chạy **mỗi ngày** để VIP có số. Dịch vụ nền trong worker (04:30) hay cron gọi lệnh? Bật tự động ngay hay
  chạy tay vài lần đầu?
- **Q5** Diễn tập trên **bản sao production**: ai cung cấp bản dump / ai chạy (tôi không chạm VPS)?
- **Q6** Đo trên production: `SELECT kind, reference_kind, count(*) FROM ledger.transaction GROUP BY 1, 2` — để biết phần "giữ mãi"
  (nhất là `bot-refill`) lớn cỡ nào.
- **Q7** DB đi ngang thay vì co lại — chấp nhận, hay muốn `pg_repack` (cài thêm)?
- **Q8** Đối soát định kỳ đọc toàn bảng mỗi 5 phút; ở mức 30 ngày (~10 GB) có thể quá nặng — diễn tập đo; nếu quá ngân sách thì tách
  nhịp (kiểm tra lịch sử N2/N3 chạy theo ngày) — đó là thay đổi riêng, không thuộc P7b.

---

## 14. Pha 2 — đã xây (2026-10-13)

### 14.1 Trả lời các câu hỏi mở

- **Q1** Ván tính vào ngày nó **KẾT THÚC** (như xếp hạng ngày).
- **Q2** Phiên VIP (`server-46`) **duyệt `report.player_day` đúng như thiết kế**: giữ mọi cột, không thêm cột nào cho các game
  hiện có; nó đọc `report.player_lifetime(player_id)`. Phân công: P7b giữ "sự thật hằng ngày đã kiểm toán" (`player_day`, kết
  ngày, mốc, `player_lifetime`, N2/N3); phiên VIP sau này tự giữ tổng chạy trọn đời của nó, đối soát với của P7b.
- **Q3** Không dọn chat / thông báo / chỗ ngồi ở bước này (§2).
- **Q4** Lệnh trước, trưởng nhóm chạy tay một lần sau diễn tập; rồi lịch hằng ngày 04:30 giờ VN trong worker, sau công tắc
  `Compaction:ScheduleEnabled` (`LEDGER_COMPACTION_SCHEDULE_ENABLED`) **TẮT** tới khi trưởng nhóm bật.
- **Q5** Trưởng nhóm chạy diễn tập trên VPS, trên **bản sao** (khôi phục bản sao lưu production vào DB tạm, `restore-drill.sh`);
  P7b viết kịch bản và chốt kiểm (`deploy/scripts/compaction-drill.sh`, `docs/VAN-HANH.md` §18).
- **Q6** Production (2026-10-13): `10|1|285` (cấp xu cho người chơi), `10|(null)|1` (bù nhà), `20|2|265132`, `20|5|68573`,
  `21|2|1388`, `21|5|692` — giao dịch không gắn ván: **286**, giữ mãi không đáng kể; mọi thứ còn lại gắn ván.
- **Q7** Không `pg_repack`: DB đi ngang là đủ.
- **Q8** Diễn tập đo thời gian đối soát trước/sau trên bản sao (kịch bản in ra).

### 14.2 Chỗ pha 2 khác pha 1 (và vì sao)

1. **Bỏ chặn outbox** (§4): xem trên — bằng chứng `Outbox/LedgerBalancePublisher.cs` ("A transaction that touched no player
   publishes nothing"). Chặn nó sẽ làm diễn tập trên bản sao (tin chưa xử lý lúc sao lưu) từ chối vô cớ.
2. **Kiểm tra theo ván trong lô → đối soát toàn phần trước lần chạy + kiểm tiền của chính lô** (§8). Đối soát trước lần chạy
   **KHÔNG đủ** (vòng soát P7b, F1): với ván ĐÃ KẾT THÚC của Tài Xỉu và Sicbo nó chỉ soát quyết toán và huỷ (`RoundPaidSql`,
   `SicboRoundPaidSql`), không soát giao dịch cược theo từng người chơi, cũng không soát giao dịch loại khác gắn vào ván — một
   ván dời 1.000 cược của Tài sang Xỉu vẫn đối soát sạch, và nén xong thì bằng chứng mất, N3 đỏ mãi. Thứ làm việc nén an toàn
   là kiểm tra **trong `ledger.compact_rounds`, trước mọi lệnh xoá** (LDG08, nêu tên ván / giao dịch / người chơi và hai số):
   (a) không bút toán nào trên `coin_issuance`; (b) không giao dịch loại nào ván loại đó không bao giờ ghi (cược / quyết toán /
   huỷ với Tài Xỉu, Sicbo; giữ chỗ / quyết toán / huỷ với bài); (c) ví chính của từng người chơi × game bị trừ đúng `staked` và
   được cộng đúng `staked + won − lost` theo vị thế của các ván trong lô — **cùng công thức N3**, nên một lô qua được thì N3
   không bao giờ đỏ vì nó. Cùng với đó: mỗi lệnh xoá đúng số dòng đã đếm trước, lô cộng về 0, ký quỹ chỉ đi khi rỗng và có mọi
   bút toán của nó trong lô. Sau lần chạy, đối soát lại; phán quyết của lần chạy là của nó. Mỗi kiểm tra (a)(b)(c) đã được tắt
   thử một lần: đúng test của nó đỏ (`CompactionGuardTests`).
   Phân loại kiểm tra "về sổ" / "về vận hành": `ReconciliationChecks.IsOperational` (một danh sách đóng — kiểm tra thêm sau mặc
   định là về sổ, tức chặn nén: hỏng thì đóng).
3. **`ledger.compactable_rounds(p_limit)` nhận thẳng mốc**; mốc của một lần chạy là `ledger.compaction_limit(cutoff)` = min(cut-off,
   `rolled_up_until`) — để chạy thử (`--dry-run`) tính được theo mốc *sau* các ngày nó sẽ kết.
4. **"Ván mới nhất của game được giữ" được kiểm bằng `ledger.overdue_rounds`** (vòng soát, F2): N5 và `finish_compaction` chỉ
   coi một ván là "đáng lẽ đã nén" nếu một ván MỚI HƠN của cùng game cũng kết thúc trước mốc. Trước đó cả hai tính "ván mới
   nhất" lúc đọc: một game nghỉ hơn 30 ngày mở lại ván thì ván được giữ thành vi phạm về sổ, mọi lần nén sau bị từ chối mãi.
5. **Ký quỹ rỗng mở lại sau nén được dọn** (vòng soát, M1): `ledger.sweep_orphan_escrows()` ở đầu mỗi lần chạy; N4 chỉ còn báo
   ký quỹ mồ côi có tiền hoặc bút toán, ký quỹ rỗng là một thông báo.

### 14.3 Giao diện cho người đọc (ĐÃ CHỐT — phiên VIP dựa vào)

```
report.player_day (player_id bigint, game_id smallint, business_day date,
                   rounds integer, voided_rounds integer,
                   staked bigint, voided bigint, refunded bigint, won bigint, lost bigint, rake bigint, table_stake bigint,
                   PRIMARY KEY (player_id, game_id, business_day))
report.horizon()                        → TABLE (rolled_up_day date, rolled_up_until timestamptz, compacted_until timestamptz)
report.player_lifetime(p_player bigint) → TABLE (game_id smallint, rounds, voided_rounds, staked, voided, refunded, won, lost,
                                                 rake, table_stake — bigint)
report.round_contributions(p_from timestamptz, p_until timestamptz)
                                        → TABLE (player_id bigint, game_id smallint, rounds, voided_rounds, staked, voided,
                                                 refunded, won, lost, rake, table_stake — bigint)   -- MỌI người chơi
report.round_positions(p_from timestamptz, p_until timestamptz, p_players bigint[] DEFAULT NULL)
                                        → một dòng mỗi người chơi × ván (thêm reference_kind, round_id, ended_at)
```

Nghĩa từng cột ghi ngay ở chỗ định nghĩa (V016): `rake` là phế **người chơi chịu**, 0 với Sicbo (nhà cái — lợi thế nằm ở tỉ lệ
trả), không phải "phần nhà thu"; với game bài `staked` là **hold**, cược là `table_stake`; `won`/`lost` cộng **riêng** theo từng
ván, không bao giờ gộp thành net. Dòng bot / tài khoản thử vẫn ở `player_day`; người đọc lọc theo `identity.player.kind` /
`is_test_account`. Bảng xếp hạng = Σ `player_day` (ngày ≤ mốc) ⊕ `round_contributions(rolled_up_until, now)` GROUP BY người chơi,
trong MỘT câu lệnh.

### 14.4 Mã

- `V016_ledger_compaction.sql` (+ `20261013120000_LedgerCompaction`; V015 là của việc dọn outbox, vào `main` cùng ngày): vai trò `ledger_compactor` (NOLOGIN, kiểm thành viên hai
  chiều), schema `report`, ba bảng `ledger.compaction_*`, chỉ mục ván theo lúc kết thúc, các hàm trên + `report.roll_up_day`,
  `ledger.start_compaction`, `ledger.compact_rounds`, `ledger.finish_compaction` (SECURITY DEFINER; mã lỗi LDG07/LDG08).
- `Ledger/Compaction/`: `LedgerCompactor`, `CompactionCommand` (lệnh `ledger-compact`), `CompactionService` (lịch), tuỳ chọn.
- Đối soát: `BalanceEqualsSumOfEntries` và `CardRakeIsAccountedFor` hiểu phần đã nén; N1–N5 ở `LedgerReconciler.Compaction.cs`.
- Người đọc: `BotReportQuery` (doanh số bot mọi game, trọn đời), `TestAccountMark` (đã cược = có vị thế hoặc có thống kê); thông
  điệp từ chối "hold gửi lại" của bàn bài nói thêm khả năng ván đã nén.
- `restore-drill.sh`: bất biến sổ cái hiểu nén; `DRILL_TMPFS_SIZE` / `DRILL_MEMORY_LIMIT` / `DRILL_THEN`. `compaction-drill.sh`.

### 14.5 Đột biến đã chạy (12/12 ĐỎ, 2026-10-13)

Khác bảng §11 ở bốn dòng, theo mã thật: M1 tách làm hai (mỗi vế "đã nén" một đột biến); "ván nén thành hai giao dịch" không
viết được trong một hàm SQL (hàm không commit giữa chừng) ⇒ thay bằng "nửa ván bị bỏ lại, không ai đếm" (M10); "bỏ kiểm tra
theo ván trong lô" ⇒ "bỏ đối soát trước khi nén" (§14.2 mục 2); "dời mốc ở giao dịch khác" ⇒ "người đọc đọc dòng thô theo *còn
tồn tại* thay vì theo mốc" (đúng chỗ đếm hai lần có thể xảy ra). "Không giữ ván mới nhất" vẫn có test (ván sau tiếp `sid`/`gn`),
không nằm trong 12.

| # | Đột biến | Test đỏ |
|---|---|---|
| M1 | `BalanceEqualsSumOfEntries` bỏ vế đã nén | 7/19 — nén xong đối soát không sạch |
| M2 | `CardRakeIsAccountedFor` bỏ phế của ván đã nén | 6/19 |
| M3 | Lô không ghi tài khoản nhà (30/31/32) vào `compaction_account` | 7/19 — hàm tự kiểm Σ lô ≠ 0, lô lùi |
| M4 | Sàn 30 ngày thành `+ 30 days` | 2/19 — cut-off 29 ngày 23 giờ được nhận |
| M5 | Ván bài chưa kết thúc (1/4) thành nén được | 1/19 — ván bị cách ly / đang chơi biến mất |
| M6 | Bỏ đối soát trước khi nén | 1/19 — sổ sai vẫn bị nén |
| M7 | Ván Tài Xỉu bị huỷ đếm như ván đã chơi | 1/19 — số liệu từng người lệch |
| M8 | Trọn đời đọc dòng thô theo "còn tồn tại" | 3/19 — đếm hai lần sau kết ngày |
| M9 | Mốc nén bỏ qua mốc thống kê | 1/19 — ván chưa kết thống kê bị nén |
| M10 | Bỏ lại giao dịch huỷ của ván và bỏ đếm | 7/19 — đối soát sau thấy nửa ván |
| M11 | Xoá cả câu trả lời hold của ván bài | 2/19 — hold gửi lại được ghi lần hai |
| M12 | Lô khoá dòng tài khoản nó ghi | 1/19 — quyết toán chờ khoá quá `lock_timeout` |
