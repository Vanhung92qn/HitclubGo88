# Thiết kế P7b mở rộng — nén bàn bài theo BÀN ĐÃ ĐÓNG (mô hình ví bàn, và ghế/bàn của mô hình giữ)

Ngày: 2026-11-25 · Trạng thái: **CHỦ DUYỆT 25/11** (qua lead: Q1–Q4; lead: Q5–Q7, §12). Làm HAI phần, theo thứ tự bắt buộc:
**(a) thống kê ván ví bàn** (§6, V505) — lên prod, đối soát sạch, lead kiểm số dòng bổ sung trên prod; **rồi (b) nén bàn** (§2–§5,
§7–§10). (a): LIVE prod 25/11 (31 ngày / 28.127 dòng bổ sung, đối soát sạch). (b): LIVE prod 25/11 (main `f688e969`, V506–V508;
lượt đầu 1 bàn, đối soát sạch; lịch 04:30 nén tiếp từ đêm 28/11) — lead duyệt 25/11 hai chỗ sửa so với bản đầu: quy tắc 15 phút thay
khoá dòng bàn (§7), lô trượt kiểm ⇒ từ chối cả lô, họ bàn trượt không chặn họ khác (§2); và (sau soát vòng 2) hai chỉ mục `table_id` dựng
CONCURRENTLY (V507, V508) cùng phanh "chưa sẵn sàng" (§5).
Nối tiếp:
- `docs/THIET-KE-P7B.md` — P7b gốc: đơn vị "một ván + mọi giao dịch trỏ vào nó", `ledger.compaction_*`, số dư = Σ đã nén + Σ còn lại.
- `docs/THIET-KE-VI-BAN.md` — mô hình ví bàn: T1–T4, B1–B3, đối soát R1–R4 (§9), câu Q-F "lịch sử và nén làm sau" (§11).
- `docs/THIET-KE-VONG-DOI-DU-LIEU.md` §12 bước 12.

Mọi số dưới đây đo trên production ngày 25/11 (chỉ đọc). Mọi tên bảng/cột lấy từ `V013`, `V016`, `V050`, `V310`.

---

## 0. Tóm tắt

- **Hôm nay P7b chỉ nén ván bàn bài mô hình GIỮ** (`card_round.money_model = 1`, giao dịch tham chiếu loại 3). V050 cố ý loại mô
  hình VÍ BÀN (`V050_card_table_stack.sql:230-233`: "a round of the table stack is never … compactable"), chờ câu Q-F.
- Không gì nén: ván mô hình ví bàn (tham chiếu 9), lần ngồi (tham chiếu 10: mua chip, trả chip), `card_buy_in`, và **lần ngồi +
  bàn đã đóng của CẢ HAI mô hình** (P7b gốc giữ `card_seat`, `card_table`).
- **Đề xuất — đơn vị nén là MỘT BÀN ĐÃ ĐÓNG quá 30 ngày cùng mọi thứ ở bàn đó**: ván, lần ngồi, lần mua chip, và mọi giao dịch sổ
  cái trỏ vào chúng. Xoá trong MỘT giao dịch DB, cân bằng theo bản ghi nén của P7b, sau khi chính đơn vị qua các kiểm tra đối soát
  của nó.
- **Quy tắc then chốt: bàn còn giữ lần ngồi CUỐI của bất kỳ người nào thì chưa nén** — và lần ngồi SAU (thứ làm nó hết là cuối)
  phải bắt đầu từ 15 phút trước trở lên (§7). Nhờ vậy R1, R4, lượt quét ví mắc kẹt và lần trả chip của ghế đã kết (cả bốn đọc "lần
  ngồi cuối") không đổi nghĩa; ví mắc kẹt luôn còn đủ dữ liệu để người vận hành xem.
- **Lợi:** chặn đà tăng ~25 MB/ngày và chặn đà tăng của các kiểm tra đối soát bàn bài nặng nhất (23 s mỗi lượt 5 phút, đang tăng
  ~0,6–0,8 s mỗi ngày dữ liệu). **Không giảm ngay**: dữ liệu bàn bài mới 29 ngày tuổi — nén bắt đầu có việc từ ~27/11.
- Poker AOF: để sau (23 ván, 57 lần ngồi cả đời).
- **Chủ chốt Q3 (25/11): ván ví bàn VÀO `report.player_day`** (P&L bot, lãi lỗ trọn đời của admin, VIP về sau) — phần (a), §6. Nó phải lên
  prod và bổ sung xong các ngày đã kết (từ 25/10) TRƯỚC lượt nén bàn đầu tiên; hàm nén từ chối bàn có ván ở ngày chưa bổ sung (§2 điều 7).

---

## 1. Số đo (production 25/11, chỉ đọc)

| Bảng / nhóm | Dòng | Dung lượng | Mỗi ngày (7 ngày qua) | Quá 30 ngày hôm nay |
|---|---|---|---|---|
| `card_round` mô hình giữ (1) | 92.393 | — | ~3.900 ván | 0 (ván đầu 27/10) |
| `card_round` mô hình ví bàn (2) | 107.014 | — | ~5.000 ván | 0 (ván đầu 28/10) |
| `card_round` + `card_round_seat` | 196k + 478k | 61 + 117 MB | — | — |
| `card_seat` mô hình giữ / ví bàn | 316.969 / 231.367 | 87 MB | 13.551 / 10.893 | 1 / 0 |
| `card_table` đã đóng, giữ / ví bàn | 143.094 / 31.460 | 32 MB | 6.227 / 1.545 | 1 / 0 |
| `card_buy_in` | 231.348 | 26 MB | ~10.900 | 0 |
| `card_hold_answer` (bia mộ) | 183.513 | 25 MB | ~8.900 | — |
| giao dịch tham chiếu 3 (ván giữ) | 184.790 | — | — | P7b đã lo |
| giao dịch tham chiếu 9 (ván ví bàn) | 105.961 | — | ~5.000 | **không nén** |
| giao dịch tham chiếu 10 (lần ngồi) | 462.546 | — | ~21.800 | **không nén** |
| Poker AOF (`poker_hand` / `poker_seat`) | 23 / 57 | < 0,3 MB | ~0 | — |

- Giao dịch tham chiếu 9 + 10 = 568.507, tức **75 % giao dịch bàn bài** và 22 % toàn sổ (2,55 triệu). Ví bàn: 454 tài khoản, đã nhận
  1.183.828 bút toán.
- Ước tăng không nén được hôm nay: sổ cái ~18 MB/ngày (≈ 27.000 giao dịch + ~55.000 bút toán) + dòng game ~8 MB/ngày (ván ví bàn, mọi
  lần ngồi, mọi bàn đã đóng, lần mua chip) ≈ **25 MB/ngày**.
- Đối soát (log CheckClock, lượt 07:04 UTC, 65,2 s cả lượt): `CardSittingMovesItsPlayersOwnChips` 6.339 ms (đọc mọi giao dịch tham
  chiếu 10) · `CardStackMovesOnlyAtTheTables` 5.446 ms (mọi bút toán của mọi ví bàn: tham chiếu 3, 9, 10) · `CardRoundPostsWhatItsRowsSay`
  4.916 ms (hai câu: mô hình giữ và ví bàn) · `CardRoundRowsAddUp` 4.474 ms · `CardSittingPaysBackItsChips` (R3) 2.052 ms. Cả năm lớn
  theo số ván, lần ngồi, giao dịch giữ lại.

---

## 2. Đơn vị nén và điều kiện

**Đơn vị = một bàn đã đóng `t` (`card_table`) và mọi thứ ở bàn đó:** ván ở `t` (`card_round` + `card_round_seat`), lần ngồi ở `t`
(`card_seat`), lần mua chip của chúng (`card_buy_in`), và mọi giao dịch sổ cái trỏ vào các ván ấy (tham chiếu 9) hay lần ngồi ấy
(tham chiếu 10).

Vì sao bàn, không phải ván hay lần ngồi: một ván ví bàn chuyển chip giữa ví của các ghế ĐANG NGỒI ở bàn đó, và một lần ngồi gom chip
qua nhiều ván ở bàn đó. Ván và lần ngồi buộc vào nhau, nhưng chỉ trong một bàn — một người ngồi một ghế một lúc
(`uq_card_seat_player`), mọi ghế của một ván ở cùng bàn của ván. Bàn là đơn vị nhỏ nhất tự đủ.

Một bàn nén được khi, kiểm trong chính giao dịch nén, SAU khi người gọi nêu danh sách bàn (`ledger.compactable_card_tables` đọc lại
cho đúng các bàn được hỏi) — không khoá dòng nào ngoài dòng của lượt (§7):

1. Bàn đã đóng (`status = 2`) và `closed_at` < mốc (§5): mốc của lượt, không bao giờ trẻ hơn 30 ngày và không vượt mốc kết thống kê,
   dù người gọi đưa mốc nào (cả hai nằm trong chính hàm ứng viên).
2. Mọi ván ở bàn đã kết (`status` 2 hoặc 3), `ended_at` < mốc. Ván đang chơi (1) hay cách ly (4) ⇒ bàn chưa nén.
3. Mọi lần ngồi ở bàn đã kết (`left_at` có giá trị), `left_at` < mốc.
4. **Không lần ngồi nào ở bàn là lần ngồi CUỐI của người ngồi** (người đó đã ngồi lại sau đó, bàn nào cũng được) — **và lần ngồi sau
   đó bắt đầu từ `ledger.runtime_transaction_bound()` (15 phút) trước trở lên** (§7). Lần ngồi cuối giữ nguyên ⇒ R1, R4, `StrandedSql`
   (quét ví mắc kẹt) và `EndedSittingSql` (trả chip của ghế đã kết phải là lần ngồi cuối) không đổi nghĩa. Số bàn bị giữ vì quy tắc này
   ≤ số người từng ngồi (454 hôm nay).
5. Bàn không có "báo quây" (`card_report` là bằng chứng, có khoá ngoại tới `card_table`). Bàn có báo quây giữ nguyên cả đơn vị.
6. **Chính đơn vị qua các kiểm tra đối soát của nó** (§7), trong cùng giao dịch, ngay trước khi xoá. Một lần ngồi không trả đủ (R3), một
   ván kết lệch (R2)… ⇒ **cả lô bị từ chối** (LDG08, nêu mã bàn và lý do, không xoá gì) — như `ledger.compact_rounds` (lead duyệt 25/11).
   Lượt chỉ chạy trên sổ sạch, và với bàn đóng ≥ 30 ngày các kiểm theo đơn vị trùng kiểm toàn cục ⇒ trượt nghĩa là có lỗi MỚI. Họ bàn
   dừng ở lượt đó (`CompactedTables.Failed` nêu các bàn của lô; log Error; JSON `card_tables.failed`; thoát 2); **mọi họ khác vẫn nén
   xong** (họ bàn chạy cuối) và lượt vẫn kết thúc. Ứng viên bàn không đọc được cũng không chặn họ khác: lượt chỉ hỏi chúng khi không
   còn ván nào để nén, và lỗi ⇒ vẫn bắt đầu lượt (vòng lô của họ bàn hỏi lại và nêu lỗi); dry run cũng thế.
   Lỗi nói gì về lô — theo PHA (lead, 25/11; lô chạy trong giao dịch riêng của nó, `CardTablesFailureKind`): trước COMMIT (lỗi, mất
   kết nối, hết giờ) ⇒ **refused** (lùi hết); ERROR sạch ở COMMIT ⇒ **refused**; COMMIT không có câu trả lời sạch (mất kết nối, phiên bị
   ngắt — FATAL `57P0x`, `08xxx`) ⇒ **unknown** (có thể đã commit; lượt sau đọc hiện trạng); commit rồi mà đọc lại bản ghi lỗi ⇒
   **unread**; thiếu chỉ mục ⇒ **not ready** (§5). Không phải mọi `PostgresException` đều là "đã lùi".
7. **Mọi ván của bàn đã nằm trong thống kê** (lead, 25/11 — điều kiện mạnh): ngày kết của mỗi ván ≤ `rolled_up_until`, không trước ngày
   đầu tiên đã kết (bản trước V505 có thể bắt đầu kết SAU một ván ví bàn — `supplement_day` từ chối ngày đầu đó) VÀ ngày đó có dòng
   `report.rollup_supplement` (§6). Kiểm trong SQL của hàm ứng viên, không tin C#.
8. **Không giao dịch nào của một lần ngồi ở bàn trẻ hơn mốc** (tham chiếu 10, `created_at` ≥ mốc; lead 25/11 mục 7). Lần trả chip chạy
   lâu sau khi lần ngồi kết (lượt quét ví mắc kẹt trả chip của lần ngồi CUỐI cũ, trước khi người đó ngồi lại) giữ **trọn bàn** 30 ngày
   chi tiết như mọi giao dịch — không bao giờ xoá nửa bàn, không bao giờ để lại giao dịch tham chiếu 10 mồ côi. Test: lần trả chip muộn
   dưới khoá của lần ngồi cũ ⇒ bàn còn nguyên, đối soát toàn bộ sạch; 31 ngày sau bàn đi.
9. **Bàn của ván mới nhất của mỗi game ví bàn ở lại** — như P7b gốc giữ ván mới nhất của mỗi game: thông báo "game tắt công tắc lâu"
   (`ClosedSwitchSql`) tìm một ván của game.

---

## 3. Xoá gì, giữ gì

| | Xoá cùng bàn | Giữ |
|---|---|---|
| Ván | `card_round_seat`, `card_round` (kể cả `record`) | `card_hold_answer` của các mã ván — bia mộ (§4 của P7b gốc) |
| Lần ngồi | `card_buy_in`, `card_seat` | — |
| Sổ cái | giao dịch tham chiếu 9 (kết ván ví bàn) + 10 (mua, trả chip) của đơn vị, và bút toán của chúng | mọi tài khoản (ví chính, ví bàn, phế chờ: tài khoản dùng mãi, số dư không đổi); giao dịch gom phế; mọi giao dịch không gắn bàn |
| Bàn | `card_table` | bàn có báo quây (cả đơn vị) |
| Ghi lại | — | `ledger.compaction_run/_batch/_account` như P7b gốc (§5) |

Thứ tự xoá theo khoá ngoại: bút toán → giao dịch → `card_round_seat` → `card_round` → `card_buy_in` → `card_seat` → `card_table`.

**Bản ghi lô** (lead 25/11: cột tường minh, không nhét nghĩa mới vào cột cũ): `ledger.compaction_batch` loại 10 có cột riêng `tables`,
`first_table_id`, `last_table_id`, `closed_from`, `closed_until`; `rounds`, `first_round_id`, `last_round_id`, `ended_from`, `ended_until`
giữ nghĩa VÁN (0 / NULL khi lô chỉ có bàn mô hình giữ). CHECK buộc: lô loại 10 nêu bàn; lô ván không nêu bàn và nêu ván. Soát mọi
người đọc `compaction_batch`: `LedgerCompactor` (đọc lại lô vừa ghi — lô bàn có đường đọc riêng), N1 `CompactionBatchSql` (câu báo
nói "bàn" cho loại 10), N2 `StatisticsRowsSql` (`max(ended_until)` = ván mới nhất mọi lô đã xoá — đúng nghĩa cho cả loại 10, NULL bị bỏ
qua), một test; không hàm SQL nào đọc nó.

Mô hình ví bàn **không có ký quỹ theo ván** — khác các game P7b đã nén — nên không tài khoản nào bị xoá. Bản ghi nén cho từng
(tài khoản × game) tổng âm và tổng dương của đúng các bút toán bị xoá: ví bàn, ví chính, tài khoản phế chờ.

---

## 4. Khoá chống trùng sau khi xoá (bổ sung bảng §3 của `THIET-KE-P7B.md`)

| Họ khoá | Bị quên? | Vì sao một lần gửi lại vẫn KHÔNG thể ghi lần hai |
|---|---|---|
| `tx:card-settle:{round}` (ván ví bàn) | quên cùng bàn | không có ván ⇒ `Refused(NoSuchRound)`, không ghi gì (test) |
| chia ván ví bàn (T2, không tiền) | — | bia mộ `card_hold_answer` còn, cùng ý định ⇒ store đi đường "gửi lại", không thấy ghế nào ⇒ **ném** `InvalidOperationException` ("answered applied … has no seat"), không ghi gì (test). Không phải "từ chối" như bản đầu viết; đóng kín, và không xảy ra được (lệnh chia gửi lại trong vài giây) |
| `tx:card-buyin:{sitting}:{n}` | quên cùng bàn | `BuyInCheckSql` giành câu trả lời `card_buy_in` trước: khoá ngoại tới dòng ghế đã xoá hỏng (23503) ⇒ `Invalid`, giao dịch tiền lùi hết (test) |
| `tx:card-cashout:{sitting}` | quên cùng bàn | `EndSittingSql` / `EndedSittingSql` đòi dòng ghế: đã xoá ⇒ kết thúc ghế trả `Done(false)`, lượt quét không thấy gì (test) |

Mã ván (`card_round_id`, `NO CYCLE`) và mã lần ngồi (`GENERATED ALWAYS AS IDENTITY`) không bao giờ quay lại. Một lần gửi lại sống
không quá vài phút; bàn chỉ nén sau 30 ngày.

---

## 5. Số dư, mốc, cách chạy — như P7b gốc

- Số dư không đổi một đồng: `balance = Σ (credited − debited) đã nén + Σ bút toán còn lại`. Không khoá dòng `ledger.account` nào ⇒ không
  bao giờ chặn tiền đang chạy.
- Mốc: `min(đầu(hôm nay − 30 ngày), mốc đã kết thống kê)`; trong chính hàm ứng viên: `least(p_limit, now() − 30 days, max(day_until))`
  — sàn cứng và chân trời thống kê độc lập C#.
- Hàm mới (V506): `ledger.compactable_card_tables(p_limit)` (nêu ứng viên; INVOKER, inline được; `lim` MATERIALIZED — tính MỘT lần:
  người gọi đưa `ledger.compaction_limit(...)`, hàm planner không inline được, và `lim` kéo lên thì gọi lại nó cho từng bàn / ván / lần
  ngồi — đo: 1,8 triệu buffer, 2,6 s ⇒ 1,5 s ở 172k bàn) và `ledger.compact_card_tables(p_run, p_table_ids)` (`SECURITY DEFINER`, chủ
  `ledger_compactor`, `search_path` ghim, `plan_cache_mode = force_custom_plan`): từ chối cả lô nếu một bàn không còn là ứng viên hay tiền
  không như dòng nói, tự khẳng định trước khi xoá (Σ ghi = 0, số bút toán ghi = số đếm, mỗi câu xoá đúng số đã đếm).
  `ledger.runtime_transaction_bound()` = 15 phút (§7).
- Một họ mới trong `LedgerCompactor`, chạy **cuối** mỗi lượt (sau mọi loại ván: bàn mô hình giữ đi được ngay khi ván cuối của nó vừa
  nén), lô ≤ 1.000 bàn (`TablesPerBatch`) và ≤ `TransactionsPerBatch` giao dịch (20.000), có `--dry-run`.
- **Hai chỉ mục (V507, V508; sửa sau soát vòng 2 — bản trước nói "không cần chỉ mục" là SAI).** Xoá một bàn kích kiểm khoá ngoại
  NO ACTION của `card_seat.table_id` và `card_round.table_id` cho TỪNG bàn bị xoá ("Trigger for constraint … calls=N"); không chỉ mục
  trên cột tham chiếu thì mỗi lần kiểm đọc trọn bảng ⇒ lô 1.000 bàn vượt `statement_timeout` 30 s, lùi, lượt nào cũng thế. Thêm
  `game.ix_card_seat_table (table_id)` (V507) và `game.ix_card_round_table (table_id)` (V508), dựng `CREATE INDEX CONCURRENTLY` (đọc/ghi
  game không bị chặn) — mỗi tệp hai câu, mỗi câu một lệnh ngoài giao dịch (`EmbeddedSql.ReadStatements`, `suppressTransaction`):
  `DROP INDEX CONCURRENTLY IF EXISTS` (xoá chỉ mục INVALID một lần dựng nhường để lại) rồi `CREATE INDEX CONCURRENTLY`. Vận hành:
  `VAN-HANH.md` mục Migration. `card_report.table_id` không cần chỉ mục: bảng nhỏ (0 dòng hôm nay; mỗi bàn bị xoá vẫn một lần kiểm, rẻ —
  đo dưới: 6,7 ms cho 1.000 bàn).
- **Phanh:** trước họ bàn, lượt đọc `pg_index` (`LedgerCompactor.TableIndexesSql`): cả hai chỉ mục phải có, đúng cột `table_id`, `indisvalid`
  và `indisready`. Thiếu / INVALID / đọc lỗi ⇒ không hỏi lô nào, lý do nêu tên chỉ mục (`CardTablesFailureKind.NotReady`, thoát 2) — mọi
  loại ván vẫn nén.
- **Số đo cỡ prod trên pg-test** (lead mục 4; 172.000 bàn, 602.000 lần ngồi, 202.433 ván, 404.866 ghế ván; `card_seat` 44 MB, `card_round`
  27 MB; 54k bàn là ứng viên):
  - dựng CONCURRENTLY: `ix_card_seat_table` 238–281 ms (8,3 MB), `ix_card_round_table` 89–101 ms (3,6 MB);
  - `DELETE` 1.000 bàn (EXPLAIN ANALYZE BUFFERS): `Trigger for constraint card_seat_table_id_fkey: time=7.5 calls=1000`,
    `fk_card_round_table: time=8.7 calls=1000`, `card_report_table_id_fkey: time=6.7 calls=1000`, tổng 24 ms;
  - trọn `ledger.compact_card_tables` 1.000 bàn (630 ván, 3.500 lần ngồi, 1.260 ghế ván) bằng vai runtime: **369–371 ms**;
  - tìm ứng viên (đếm hết) 1,5 s; lô kế tiếp của `LedgerCompactor` (`NextTablesSql`, 1.000) 1,7 s;
  - đột biến — bỏ `ix_card_seat_table`, cùng 50 bàn: kiểm khoá ngoại `card_seat` **0,307 ms ⇒ 1.258,9 ms** (×4.000; tổng 1,0 ms ⇒ 1.263 ms),
    tức ~25 s riêng `card_seat` cho 1.000 bàn ở 44 MB; prod (87 MB) gấp đôi, cộng `card_round` ⇒ vượt `statement_timeout` 30 s.

---

## 6. Thống kê — phần (a), V505 (chủ chốt Q3: đưa vào)

**Một ván ví bàn đóng góp như ván mô hình giữ** (`report.stack_round_positions`, tham chiếu 9): `rounds`/`voided_rounds`; `staked` = chip
của ghế lúc chia (`card_round_seat.hold`, số tối đa ghế có thể thua — như "hold" của mô hình giữ); `voided` = hold nếu ván huỷ; `refunded`
0; `won`/`lost` từ `net` sau phế của ghế; `rake` phế ghế chịu; `table_stake` = mức cược của ván đã kết (doanh số — báo cáo bot đọc cột
này cho bàn bài). Bot như người.

**Không kết lại trong migration** (lead, 25/11 — cùng dạng lỗi bước 5): V505 chỉ thêm cấu trúc, KHÔNG đổi hàm nào bản đang chạy gọi.
`report.round_positions`, `round_contributions`, `roll_up_day` giữ nguyên ⇒ worker bản cũ, chạy tiếp trên lược đồ mới tới lúc deploy tạo
lại nó, vẫn kết ngày như cũ (không có ván ví bàn), và đối soát CŨ của nó đọc đúng thứ nó luôn đọc — không báo đỏ giả trong cửa sổ deploy.
- `report.rollup_supplement` (PK ngày, khoá ngoại `rollup_day`): một dòng mỗi ngày đã kết khi ván ví bàn của ngày đã vào
  `player_day`, kèm số dòng thêm (0 nếu ngày không có ván ví bàn).
- `report.supplement_day(ngày, ai)` (`SECURITY DEFINER`, chủ `ledger_compactor`, `search_path` ghim): khoá tư vấn theo ngày; có dòng rồi
  ⇒ trả NULL, không ghi gì; ngày chưa kết ⇒ từ chối; ngày kết đầu tiên mà có ván ví bàn kết trước nó ⇒ từ chối (ván đó sẽ không bao giờ
  được đếm); một dòng `player_day` đã có cho (người, game, ngày) ⇒ khoá chính chặn (game đổi mô hình tiền — V050 cấm, game không đổi).
- Mã mới (`StatisticsSupplement`): mỗi ngày kết = MỘT giao dịch { `roll_up_day`; `supplement_day` } (cùng `xmin`, chặt hơn "ngay sau");
  quét mọi ngày thiếu dòng, cũ nhất trước, mỗi ngày một giao dịch, dừng ở ngày lỗi đầu tiên — **lúc worker khởi động** (việc đối soát
  định kỳ chạy nó trước lượt đầu: lượt đầu đọc ngày đã đủ, không gì khác phải chờ) và **đầu mỗi lượt nén, trước lần đối soát "trước"**
  (một ngày thiếu là vi phạm sổ sách, sẽ chặn lượt). Lỗi lúc khởi động chỉ ghi log, worker vẫn phục vụ.
- Người đọc: `report.uncounted_stack_positions` = ván ví bàn `player_day` CHƯA đếm (từ mốc kết trở đi + ngày đã kết chưa bổ sung).
  `report.player_lifetime` (lãi lỗ trọn đời ở các bảng admin) và báo cáo bot cộng nó ⇒ đúng ở mọi trạng thái của phần bổ sung, kể cả
  trong cửa sổ deploy.
- Đối soát: N2 so cả dòng ví bàn của ngày đã bổ sung, đếm `positions + dòng bổ sung`; kiểm mới `RolledUpDayHasItsTableStacks` (ngày đã
  kết thiếu dòng bổ sung — sổ sách, chặn nén); N3 tính phần ví bàn "còn đó" chỉ trên ngày đã bổ sung, và game mô hình 2 so RÒNG (ví chính
  credited − debited = Σ won − lost: ván chuyển ví bàn, chỉ mua/trả chip chuyển ví chính); kiểm mới `CompactedTableStacksNetToZero` (phần
  đã nén của ví bàn theo người × game tổng 0 — mọi lần ngồi đã nén trả đủ chip). Hai nhánh N3 / ví bàn chỉ có việc từ (b).
- Khoảng hở vốn có: với ngày đã nén, N2 chỉ còn đếm dòng, N3 nhánh ví bàn chỉ so ròng ⇒ một `staked` / `voided` / `rounds` sai trên dòng ví
  bàn của ngày đã nén không ai thấy (như dòng mô hình giữ của ngày đã nén hôm nay). Mọi ngày dùng chung một hàm bổ sung; ngày chưa nén so
  từng dòng.
- Bước bổ sung lúc khởi động chạy trong việc đối soát định kỳ, trước lượt đầu — không chặn worker lên, không chặn health (soát vòng 2).
  Dry run gác lại `RolledUpDayHasItsTableStacks` (lượt thật bổ sung trước khi đối soát).
- Prod (25/11, chỉ đọc): 31 ngày đã kết (25/10–24/11); bổ sung thêm **28.127 dòng** cho 28 ngày (28/10 trở đi; từ 05/11 ~1.340 dòng/ngày),
  25–27/10 dòng bổ sung 0 hàng. Chưa có dòng nào của game 5/6/7; không ván ví bàn nào kết trước ngày đầu.
- Phía admin đổi (lead báo chủ): báo cáo bot có doanh số Liêng/Poker/Xì Tố; lãi lỗ trọn đời (pnl) ở các bảng admin cộng ba game này;
  tài khoản thử (e2e) chỉ chơi ví bàn không đánh dấu thử được nữa khi đã có dòng thống kê (`TestAccountMark.cs:77`). Người chơi không
  thấy đổi (lịch sử, xếp hạng đọc dòng thô).

Nén (b) không đụng `player_day`. Đọc dòng thô, sau nén chỉ còn 30 ngày — đúng lựa chọn "30 ngày cho người chơi + admin" chủ đã chốt (Q1 của
  `THIET-KE-VONG-DOI-DU-LIEU.md`):
  - popup lịch sử chơi: `HistoryRounds.CardTablesAsync` (`Lobby/HistoryRounds.cs:920`);
  - admin: `CardStatsAdmin`, `CardRoundsAdmin`, phát lại ván (`CardReplays`), `CardPlayerStat`.
- Đọc trong ngày (gỡ lỗ bot `NetsSinceAsync`, ván dàn hôm nay): không chạm.

---

## 7. Đối soát

- Kiểm tra hiện có không lọc theo mốc (như P7b gốc §7.1). Xoá trọn đơn vị ⇒ mọi bất biến theo ván, theo lần ngồi, theo giao dịch vẫn
  đúng với phần còn lại.
- **Kiểm kê (lead, 25/11): mọi kiểm so số dư với tổng dòng thô** — phần đã xoá nằm trong `ledger.compaction_account`:

  | Kiểm | So gì | Sau nén bàn |
  |---|---|---|
  | `BalanceEqualsSumOfEntries` | số dư ↔ bút toán | đã cộng phần nén (P7b gốc) — (b) ghi đủ mọi tài khoản chạm: ví chính, ví bàn, phế chờ |
  | `CardRakeIsAccountedFor` | Σ phế ván đã kết ↔ phế chờ + đã gom | đã cộng phần nén của tài khoản phế chờ (`LedgerReconciler.CardTables.cs:502-505`); gom phế (tham chiếu 4) không bao giờ nén ⇒ "phế gom = phế các ván" vẫn đúng khi ván đã xoá (mục 2 của lead) |
  | `CardStackIsExplained` (R1) | ví bàn ↔ lần ngồi CUỐI (mua + thắng) | lần ngồi cuối không bao giờ nén; các lần trước tổng 0 (R3 + điều 4) ⇒ không đổi |
  | `CardTableStackHoldsItsLiveHolds` (R4) | ví bàn ↔ ván đang giữ | chỉ ván đang chơi / lần ngồi cuối ⇒ không đổi |
  | `StatisticsMatchCompactedLedger` (N3) | phần nén ví chính ↔ thống kê | nhánh ví bàn so ròng (phần (a)) |
  | `CompactedTableStacksNetToZero` (mới, (a)) | phần nén ví bàn | tổng 0 theo người × game |
  | `CompactionBatchBalances` (N1) | Σ lô = 0 | giao dịch xoá trọn ⇒ 0 |
  | R2, R3, M1, `CardStackMovesOnlyAtTheTables`, `CardRoundRowsAddUp`, `CardRoundHasExactlyItsTransactions` | theo từng ván / lần ngồi / giao dịch CÒN LẠI | đơn vị xoá trọn ⇒ không đổi; giao dịch trỏ vào ván / lần ngồi không còn ⇒ đã có kiểm |
  | `BalancesSumToZeroPerAsset`, `NegativeBalanceAllowedByKind`, `TransactionSumsToZeroPerAsset` | chỉ số dư / từng giao dịch còn lại | không đổi |

  Bài bắt buộc của (b): nén một bàn rồi chạy TOÀN BỘ đối soát ⇒ 0 vi phạm sổ sách.
- **Đua (mục 3 của lead) — sửa 25/11, lead duyệt.** Bản đầu viết "người ghi giữ dòng bàn `FOR SHARE`, hàm nén `FOR UPDATE`": SAI với lần
  trả chip — `EndSittingSql` / `EndedSittingSql` (`CardTableStore.Stack.cs`) không đọc dòng bàn; chỉ ngồi xuống, chia ván, mua chip giữ
  `FOR SHARE`. Hàm nén không khoá dòng nào (ngoài dòng của lượt) và không khoá tài khoản nào; đua được chặn bằng:
  - **Bàn đã đóng là chung cuộc** (trigger V013), mọi người ghi giữ dòng bàn `FOR SHARE` đều đòi bàn MỞ; ván đã kết là chung cuộc
    (trigger); kết ván / huỷ ván đòi `status` 1 hoặc 4.
  - **Lần trả chip của ghế đã kết** (lượt quét ví mắc kẹt) là người ghi duy nhất không giữ gì của bàn: nó chỉ áp khi câu kiểm của chính
    nó đọc lần ngồi là CUỐI. Lần ngồi sau đó làm nó hết là cuối; **lần ngồi sau bắt đầu từ 15 phút trước** thì đã commit trước khi bất kỳ
    lần trả chip nào còn đang bay đọc tới — vai runtime có `statement_timeout` 30 s và `idle_in_transaction_session_timeout` 30 s (V002,
    V030), một giao dịch tiền là vài câu lệnh. Cùng lập luận với ân hạn 15 phút của `report.roll_up_day` (V016) — MỘT hằng có tên:
    `ledger.runtime_transaction_bound()`, test buộc nó = `LedgerCompactor.RollUpGrace` = chữ của `roll_up_day`, và đòi thời hạn của hai vai.
  - **R3 không ân hạn** trong hàm nén: lần ngồi không có trả chip thì mua + thắng phải = 0 — lần trả chip còn phải tới thì bàn chưa đi.
  - Lần trả chip đã commit nhưng trẻ hơn mốc (điều 8) ⇒ bàn không là ứng viên: không lô nào xoá nửa bàn hay bỏ lại giao dịch đó.
  - Lần trả chip / mua chip đang bay của lần ngồi CUỐI ở bàn khác ⇒ bàn đó không là đơn vị (điều 4), không ảnh hưởng.
  - Hai lần nén cùng bàn cùng lúc, hay một dòng ai đó thêm sau khi đếm ⇒ số dòng xoá ≠ số đếm hoặc khoá ngoại ⇒ lỗi, lùi hết.
  - Bài PG thật: lần trả chip (đúng `EndedSittingSql`, khoá tài khoản như store) giữ mở CHƯA commit trong khi người đó ngồi lần mới ⇒
    bàn không là ứng viên, hỏi thì bị từ chối; trả chip commit, 16 phút sau bàn đi, sổ sạch. Bài biên: lần ngồi sau 14 phút ⇒ ở lại,
    16 phút ⇒ đi.
- Kiểm tra theo đơn vị trong giao dịch nén (dùng lại đúng câu của đối soát, giới hạn vào mã bàn):
  - R2 — ván ví bàn kết đúng (`CardStackRoundPostingsSql`, `CardRoundRowsSql`);
  - R3 — mỗi lần ngồi trả đủ (`CardSittingPaidBackSql`);
  - M1 — giao dịch lần ngồi chỉ chuyển ví chính ↔ ví bàn của chính người ngồi (`CardSittingTransfersSql`);
  - không giao dịch tham chiếu 9/10 nào của đơn vị nằm ngoài tập bị xoá; không giao dịch nào trỏ vào ván / lần ngồi không còn.
- Giao dịch tham chiếu 9 / 10 còn lại trỏ vào ván / lần ngồi không còn: **đã có sẵn**, không thêm kiểm — `CardRoundTransactionsSql`
  (`CardRoundHasExactlyItsTransactions`, tham chiếu 3 và 9) và `CardSittingTransfersSql` (`CardSittingMovesItsPlayersOwnChips`, tham chiếu 10,
  "there is no such sitting"). Bài "nén một bàn rồi chạy TOÀN BỘ đối soát ⇒ 0 vi phạm" đặt sau đó một giao dịch mỗi loại trỏ vào lần ngồi /
  ván đã xoá: đúng hai kiểm đó gọi tên chúng.
- Đối soát trước / sau mỗi lượt như P7b gốc (§7.3).

---

## 8. Mô hình giữ: lần ngồi và bàn đã đóng (không tiền)

Lần ngồi mô hình giữ không có giao dịch (tiền giữ theo ván, tham chiếu 3). Ván của chúng P7b đã nén sau 30 ngày, nhưng dòng
`card_seat` (317k) và `card_table` (143k) ở lại mãi: ~3 MB/ngày.

Đề xuất: cùng hàm, cùng điều kiện 1–5. Thêm "mọi ván của bàn đã được P7b nén" (bàn không còn `card_round` nào). Chỉ xoá
`card_seat` + `card_table`, không đụng sổ cái. (Đã làm: V506, điều 2 với `money_model = 1`.)

---

## 9. Poker AOF — để sau

Poker AOF có bàn, lần ngồi (tham chiếu 31, ví bàn AOF tài khoản 69) và ván (tham chiếu 27) riêng (`V310`). Hôm nay 23 ván, 57 lần ngồi
cả đời: chưa đáng làm. Cùng khuôn "bàn đã đóng" khi cần.

---

## 10. Kiểm và đột biến (PG thật)

- Tương đương trước/sau nén: số dư mọi tài khoản không đổi; bất biến `balance = Σ nén + Σ còn lại`; TOÀN BỘ đối soát sạch trước và sau.
- Từng điều kiện 1–9 một bàn riêng ở lại; bàn đủ điều kiện nén trọn, đúng số dòng từng bảng.
- Gửi lại sau nén: mua chip, trả chip, kết ván, chia — không đường nào ghi gì (§4).
- Đua: lần trả chip của ghế đã kết (đúng `EndedSittingSql`) giữ mở chưa commit trong khi người đó ngồi lại (§7); biên 14 / 16 phút.
- Phanh, cô lập, phân loại theo pha: chỉ mục thiếu / INVALID; lô bị từ chối giữa lượt; ứng viên không đọc được; ERROR ở COMMIT ⇒ refused,
  phiên bị ngắt trong COMMIT ⇒ unknown.
- Migration: dựng chỉ mục nhường một snapshot cũ rồi hồi phục, qua đúng đường migrator (`LiveMigration.ApplyAsync`).
- **Đột biến trên mã cuối: 39/41 ĐỎ** (từng phép: `NHAT-KY.md` 25/11, phần (b)). Hai phép sống có chủ ý: tắt riêng kiểm ròng theo người ×
  game, và tắt riêng tự khẳng định của bản ghi — lưới dự phòng suy ra từ các kiểm khác; tắt cùng kiểm chính của chúng thì đỏ.

---

## 11. Lợi ích, chi phí, rủi ro

- Lợi: dữ liệu bàn bài (cả hai mô hình) dừng ở ~30 ngày. Sổ cái bớt ~18 MB/ngày, dòng game ~8 MB/ngày. Năm kiểm tra đối soát bàn bài
  dừng tăng ở mức ~30 ngày dữ liệu (hôm nay 23 s), thay vì tăng ~0,6–0,8 s mỗi ngày (≈ 40–47 s sau 30 ngày nữa). Phần mô hình giữ của
  chúng đã được P7b gốc chặn từ nay; phần ví bàn (75 % giao dịch bàn bài) thì chưa.
- Không giảm ngay thời gian đối soát hôm nay. Muốn giảm hơn nữa: tách nhịp kiểm tra toàn lịch sử (§8 #3c của
  `THIET-KE-VONG-DOI-DU-LIEU.md`) — đổi lưới an toàn tiền, chủ duyệt riêng.
- Rủi ro: xoá hàng tiền (giao dịch tham chiếu 9, 10). Giảm bằng: đơn vị tự đủ, kiểm theo đơn vị trong giao dịch nén, sàn cứng SQL,
  dry-run, soát đối kháng 1–2 vòng, đột biến.

---

## 12. Câu hỏi

| # | Cho | Câu hỏi | Đã chốt (25/11) |
|---|---|---|---|
| Q1 | chủ | Duyệt đơn vị "bàn đã đóng quá 30 ngày" và quy tắc "bàn còn lần ngồi cuối của ai đó thì giữ"? | **duyệt** |
| Q2 | chủ | Lần ngồi + bàn đã đóng của mô hình giữ (không tiền, §8) xoá cùng bước này? | **có**, cùng quy tắc 30 ngày + giữ lần ngồi cuối |
| Q3 | chủ | Ván ví bàn chưa từng vào thống kê VIP / xếp hạng / P&L bot (V050). Có đưa vào không? | **CÓ — làm trước nén** (phần (a), §6); hàm nén chặn ngày chưa bổ sung |
| Q4 | chủ | Lần chạy đầu? | **sao lưu → dry-run → thật**, đối soát trước/sau (lead hỏi chủ lúc chạy) |
| Q5 | lead | Poker AOF để sau? | để sau |
| Q6 | lead | Bàn có báo quây: giữ cả đơn vị? | giữ cả đơn vị |
| Q7 | lead | `card_hold_answer` (bia mộ, ~0,9 MB/ngày) giữ mãi như P7b gốc? | giữ mãi (xem lại khi đáng kể) |

## 13. Ước lượng

(a) ~1 ngày (xong mã, chờ soát). (b) 3–4 ngày: migration (hai hàm, quyền), họ nén C#, kiểm theo đơn vị, test PG thật + đột biến, soát
đối kháng 2 vòng (xoá hàng tiền), tài liệu.
