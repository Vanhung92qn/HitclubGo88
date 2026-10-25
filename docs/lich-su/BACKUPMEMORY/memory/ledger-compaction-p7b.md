---
name: ledger-compaction-p7b
description: "Nén sổ cái P7b của hệ mới — LIVE prod 35a9c9c (2026-10-12), lịch 04:30 VN BẬT; giữ 30 ngày chi tiết; LDG08 = sự cố tiền; mọi loại giao dịch mới gắn ván phải khai trong compact_rounds"
metadata:
  node_type: memory
  type: project
  originSessionId: e98765c3-7656-4621-8bea-1c6a6aba085d
  modified: 2026-10-12T20:05:31.987Z
---

Nén sổ cái (P7b) chạy trên production của hệ mới [[he-moi-sourcecode]] từ 2026-10-12. Commit `35a9c9c`, migration V016 / EF `20261013120000_LedgerCompaction`. Thiết kế ở `docs/THIET-KE-P7B.md`, sổ tay ở `docs/VAN-HANH.md` §18. Chủ dự án ra lệnh "làm sớm, không đợi đĩa đầy 50%".

**Cơ chế đã chạy thật**
- Mỗi ngày dồn thống kê vào `report.player_day` (người chơi × game × ngày VN).
- Nén TRỌN ván đã kết thúc quá 30 ngày, cùng mọi giao dịch sổ và ký quỹ của ván. Không bao giờ nén ván mới nhất của mỗi game, cũng không nén giao dịch không gắn ván.
- Số dư = Σ `ledger.compaction_account` + Σ bút toán còn lại. `ledger.account.balance` không bị ghi.
- Lịch chạy hằng ngày 04:30 VN (21:30 UTC), BẬT bằng `LEDGER_COMPACTION_SCHEDULE_ENABLED=true` trong `/opt/platform-env/.env` từ 2026-10-12 20:04 UTC.
- Dữ liệu prod bắt đầu 2026-10-11, nên tới khoảng 2026-11-10 mỗi lần chạy chỉ dồn thống kê, CHƯA xoá gì và chưa giải phóng đĩa.

**Bẫy / quy tắc**
- Vòng soát duy nhất bắt 1 lỗi TIỀN: đối soát trước khi nén KHÔNG kiểm bút toán cược của ván Tài Xỉu/Sicbo đã kết thúc. Bản vá: mỗi lô tự kiểm trong `ledger.compact_rounds` trước khi xoá. Lô ném LDG08 nếu:
  - có bút toán trên coin_issuance,
  - có giao dịch loại lạ (Tài Xỉu/Sicbo chỉ 20/21/22, bài 23/21/22),
  - ví chính của người chơi không khớp vị thế (công thức N3).
  ⇒ **Game mới, hoặc đổi tiền khiến ván ghi thêm LOẠI giao dịch mới, PHẢI thêm vào danh sách đó**, không thì ván bị từ chối nén.
- LDG08 = sự cố tiền, không chạy lại cho qua. KHÔNG có cách cách ly riêng một ván Tài Xỉu/Sicbo đã kết thúc. Tắt lịch và báo chủ dự án.
- Lỗi đã sửa: N5 báo giả khi game nghỉ hơn 30 ngày rồi mở lại. Giờ dùng `ledger.overdue_rounds`: chỉ báo ván khi có ván MỚI HƠN cùng game cũng kết thúc trước mốc.
- Ký quỹ rỗng do lệnh cược gửi lại muộn mở lại thì được dọn đầu mỗi lần chạy (`ledger.sweep_orphan_escrows`). Đối soát chỉ ghi là notice.
- Doanh số: Tài Xỉu/Sicbo = staked − voided − refunded. Game bài = `table_stake` (`staked` của bài là tiền GIỮ CHỖ). Phiên VIP (server-46) dùng chung quy tắc này.

**Số đo diễn tập** (2026-10-12, bản sao 604 MB, lùi 32 ngày):
- Nén 361.483 → 390 giao dịch trong 32 s; số dư và thống kê trọn đời giữ nguyên (md5).
- Lô chậm nhất 1,7 s; đối soát 3,5 s.
- ⚠️ Cần đo lại trước khoảng 2026-11-10: lúc đó có ~30 ngày chi tiết (~8 triệu giao dịch), N2/N3 quét cả cửa sổ đó dưới `statement_timeout` 30 s của vai trò runtime.
- Lệnh diễn tập (chạy trên VPS bằng `deploy`): `DRILL_TMPFS_SIZE=4g DRILL_MEMORY_LIMIT=5g DRILL_THEN=/opt/platform/deploy/scripts/compaction-drill.sh bash /opt/platform/deploy/scripts/restore-drill.sh "$(bash /opt/platform/deploy/scripts/backup.sh)"`.

**P7c (2026-10-13, LIVE prod 397fc5b từ ~06:50 UTC; đám đông bật từ ván #2359, đã kiểm SQL: tiền tách khớp từng đồng, tU = số tên):** V020 (`edf6531`, nhánh `p7c/v020-compaction-crowd` trên V019 `e66af0f` của phiên bot) — `compact_rounds` đếm + xoá `game.crowd_chunk` cùng ván Tài Xỉu (CHỈ loại 2); khoá ngoại tới `game.round` KHÔNG CASCADE nên quên đếm ⇒ nén hỏng ồn ào. Đám đông ở game khác ⇒ phải mở rộng V020. C0 (`8eaf39f`, nhánh `p7c/c0-session-detail`): `1007` trả mọi lượt, trần an toàn 20.000.

**Game mới (2026-10-15, CHƯA lên main):** Bầu Cua P7b `e16cf3f` (đã gộp vào baucua/main) và Xóc Đĩa P7b `c97b507` (gửi server-58 gộp) — mỗi cái là V022 của nhánh mình, sinh bằng script `scratchpad/p7b/gen_v022.py` / `gen_xocdia_p7b.py` từ định nghĩa MỚI NHẤT + nhánh game cạnh Sicbo. Xóc Đĩa giữ ván mới nhất TỪNG PHÒNG (`overdue_rounds` có cột `part`). 🔴 BẪY GỘP: cả hai thay trọn 5 hàm chung (round_positions, compactable_rounds, overdue_rounds, compact_rounds, sweep_orphan_escrows) ⇒ game gộp SAU phải để lead SINH LẠI migration P7b từ `main` lúc đó (kèm nhánh game kia, cột `part`), đánh số sau. Mỗi game mới: thêm vào Kinds của LedgerCompactor, N4/notice, CompactionWorld (AgeAsync + loại ký quỹ khỏi BalancesAsync), LedgerCompactionTests [..,0], compaction-drill.sh (cả `NOT IN (2,3,5,…)` giao dịch không gắn ván).

**Phân công:** phiên này giữ player_day / roll-up / horizon / player_lifetime / N2–N3. Phiên VIP giữ tổng tích luỹ VIP, đối soát với `report.player_lifetime`. Xem [[bot-decisions-roadmap-p7]].
