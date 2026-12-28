# Vòng đời dữ liệu, dọn rác, bảo trì tự động và soát hiệu năng — phân tích (Pha 0)

Ngày: 2026-11-25 · Trạng thái: 🟢 HIỆN HÀNH — thiết kế của làn `ops/data-lifecycle`: số đo production (chỉ đọc), kiểm kê dữ liệu,
chính sách lưu giữ theo tầng, bảo trì VPS, soát hiệu năng, cache.
- Chủ trả lời Q1–Q9 ngày 25/11 (§11). Lead soát Pha 0: ĐẠT.
- Lead hỏi lại chủ trực tiếp. Chủ đổi hai điểm: **sao lưu một lần trước lượt nén đầu**, và **giữ build cache tới hết đợt dev** ("giờ chủ
  yếu rác game, nén dữ liệu game").
- Lead đã chạy trên prod ngày 25/11: P7b bật (lượt đầu sạch, lịch 04:30 VN), một bản sao lưu, journald/apt/logrotate, dọn khe CI và
  container chụp (§12, `NHAT-KY.md` `d8e2f737`).
- Pha mã (§12), LIVE prod 25/11: bước 5, 6, 8 (CPU Postgres 180 % → ~20 %; `pg_stat_statements` có trên prod); 7 (đối soát: bộ nhớ
  sort/hash, JIT, bể 2 kết nối), 8b, 8c, 9 (dọn không-tiền, lịch 05:15 VN bật); 12 (P7b bàn bài: (a) ván ví bàn vào thống kê, (b) nén
  bàn đã đóng — lịch 04:30 nén tiếp từ đêm 28/11). Bước 10 (giữ lần nổ khi nén, V509) LIVE prod 26/11. Bước 11 (trọn đời Chắn / Cờ Úp
  đọc thống kê, trang admin chỉ nhận 30 ngày, V510) LIVE prod 26/11. Bước 13 (autovacuum 2 % cho 9 bảng P7b xoá mỗi đêm, V511) LIVE
  prod 26/11. §8 #14 (ngưỡng game-probe theo nhịp từng bàn Live + chờ worker vừa khởi động) LIVE prod 26/11. Bước 14 (bảo trì định kỳ:
  `maintenance.sh` + lệnh worker `host-report`, V512) và 15 (trang admin "Hệ thống › Bảo trì", V513) làm xong 26/11 trong nhánh
  `ops/data-lifecycle-maint`, chờ gộp. Còn: 11.4 (lead xếp hàng việc); hàng việc: §8 #5, #9, nén Poker AOF.

Làn: worktree `H:\game-data-lifecycle`, nhánh `ops/data-lifecycle` (cắt từ `b33e0505`; `origin/main` vẫn là `b33e0505` lúc viết). Số
giữ: SQL V500–V519, mốc EF `20261125100000` trở đi. Pha 0 không tạo AccountKind / RefKind.

Viết tắt đường dẫn: **INF** `backend/src/Platform.Infrastructure/` · **SQL** `INF/Persistence/Sql/` · **GH** `backend/src/Platform.GameHost/`
· **WK** `backend/src/Platform.Worker/` · **ADM** `backend/src/Platform.Admin/` · **API** `backend/src/Platform.Api/`.

**Mục lục:** 0 Kết luận nhanh · 1 Cách đo · 2 Máy và ổ · 3 Kiểm kê dữ liệu · 4 Cơ chế dọn đã có · 5 Chính sách lưu giữ theo tầng ·
6 Xoá không làm treo server · 7 Dọn ổ và bảo trì VPS · 8 Soát hiệu năng · 9 Tầng cache · 10 An toàn và kiểm chứng · 11 Câu hỏi cho chủ ·
12 Chia pha · 13 Đối soát: vế "đã trả" · 14 Kết cục lượt nén · 15 Theo dõi máy chủ · 16 Sự cố P7b ở Lô Đề, khoá ngoại, cô lập loại
hỏng · 17 Cảnh báo đẩy · 18 Log qua deploy · Phụ lục A (lệnh đo) · Phụ lục B (thuật ngữ đề xuất)

---

## 0. Kết luận nhanh

1. 🔴 **Chưa có bản sao lưu nào.** `/home/deploy/backups` chỉ có `.lock` từ 25/10; không cron, không timer gọi `backup.sh`. Hỏng đĩa VPS
   là mất hết. Đề xuất ban đầu đặt sao lưu trước mọi việc dọn. **Chủ chốt 25/11: hiện chưa sao lưu, ưu tiên dọn dẹp** — hệ quả và cách
   giảm rủi ro khi bật P7b ở §7.5.
2. 🔴 **P7b (giữ 30 ngày chi tiết rồi nén) đã viết cho 24 loại ván nhưng chưa từng chạy trên production.**
   - Lịch TẮT: log worker `Compaction: the daily schedule is OFF`.
   - `ledger.compaction_run` 0 dòng, `report.rollup_day` 0, `report.player_day` rỗng, `ledger.entry` chưa xoá dòng nào (`n_tup_del` = 0).
   - Dữ liệu bắt đầu từ 25/10 (dựng lại VPS) ⇒ hôm nay vừa đủ 30 ngày. Bật P7b là đòn bẩy lớn nhất: DB đi ngang ở ~5 GB (§4, §5).
3. **Ổ 79% phần lớn là bộ đệm build co giãn.**
   - Build cache 42,45 GB, dọn được 34,6 GB.
   - BuildKit tự dọn khi ổ còn trống dưới 16,76 GiB, nên ổ luôn đứng quanh 80% và ngưỡng cảnh báo 80% không nói được gì.
   - Đặt trần cache 10 GB ⇒ ổ ~38% (§2.3, §7.1). DB tăng ~170–180 MB/ngày.
4. **Postgres ăn ~2 nhân, gần như toàn bộ vì câu "phòng Blackjack".**
   - Mỗi lần chạy 615 ms, đọc 1.188.892 buffer (EXPLAIN ANALYZE 25/11), khoảng 3 lần mỗi giây.
   - Chỉ mục khoá chính `blackjack_round` trả 5,6 nghìn tỉ dòng trong 30 ngày, tức 81% mọi dòng DB trả ra.
   - Chỉ mục đúng `ix_blackjack_round_room (game_id, room, id DESC)` có sẵn nhưng planner không dùng: tham số của LATERAL không biết
     trước, mà cột `room` chỉ có một giá trị.
   - Xì Dách cùng dạng (104 ms; 12% dòng trả ra).
   - Sửa bằng mã: phòng/bàn nhớ id ván mới nhất (§8 #1–#2). Lợi ~1,8 nhân.
5. **Đối soát 5 phút một lần, mỗi lượt 65–75 s và ~0,7 GB tệp tạm** (≈ 210 GB/ngày). Thời gian tăng theo lịch sử: 43 s với 863.727
   giao dịch đầu tháng 11 (`NHAT-KY.md`), 66–75 s với 2,59 triệu giao dịch ngày 24/11 (§8 #3).
6. **`DealLevers` (2 s một lần) đọc lại mọi ghế bot từ đầu ngày**, nặng dần tới nửa đêm. Đây là nguồn chính của 13,5 tỉ lượt dò
   `card_round_pkey` và 9,6 tỉ lượt dò `player_pkey` (§8 #4).
7. **Phần P7b không phủ đang tăng ~30 MB/ngày (~11 GB/năm):**
   - ví bàn Liêng/Poker/Xì Tố: RK 9 + RK 10 = 557.601 giao dịch, 21,5% sổ;
   - Poker AOF;
   - `card_seat` / `card_table` / `card_buy_in`;
   - chat Tài Xỉu;
   - gương ván Live `live_round` (§3.4–§3.5).
8. **Log và journald đã có trần**: daemon.json 5 × 50 MB mỗi container; journald mặc định trần 4 GB, đang 1,1 GB. Chỉ cần tinh chỉnh.
   - Không thấy lỗi lặp: 0 dòng Error ở 5 host trong cửa sổ đo.
   - Cảnh báo lặp nhiều nhất là tiếng ồn của bot bài (§8 #9).
   - Nhưng mỗi lần deploy xoá log cũ của worker/api/admin, nên không đếm được lỗi 24 giờ (§7.3).
9. **Không cần hạ tầng mới.** Cache hit 99,98%: DB nghẽn CPU vì kế hoạch truy vấn sai, không vì IO. Redis không sửa được nguyên nhân nào
   ở trên (§9).
   - Thứ "hạ tầng" duy nhất đề xuất là `pg_stat_statements`: có sẵn trong ảnh `postgres:18`, cần khởi động lại Postgres vài giây.

**Đã làm trên prod ngày 25/11** (lead chạy, sau khi hỏi lại chủ trực tiếp; `NHAT-KY.md` `d8e2f737`):
1. sao lưu một lần `platform-20261124T225254Z.dump` (1,09 GB, sha256 OK; chưa diễn tập — §7.5);
2. P7b: `--dry-run` rồi chạy thật — `done`, 138 s, cut-off 2026-10-25T17:00Z, `report.player_day` 67.873 dòng (25/10–24/11), nén 5.858 ván
   / 9.539 giao dịch / 19.399 bút toán, lô chậm nhất 1,1 s, đối soát trước/sau 0/0; lịch 04:30 VN bật;
3. journald trần 500 MB / 1 tháng (1,2 GB → 494 MB), `apt-get clean`, logrotate hai log cron;
4. xoá 3 khe CI cũ + 4 container chụp đã thoát. Ổ 80% → 77–78%.
- Build cache: chủ giữ tới hết đợt dev, chưa prune (§7.1).

Kế tiếp là mã (§12 bước 5–7): sửa câu Blackjack / Xì Dách, bật `pg_stat_statements` (lead xin chủ duyệt riêng lúc deploy vì Postgres phải
tạo lại), `DealLevers` đọc tăng dần, `work_mem` của phiên đối soát.

---

## 1. Cách đo (chỉ đọc)

- Thời điểm: 2026-11-24 21:52 → 22:30 UTC (25/11 04:52 → 05:30 giờ VN, thấp điểm). Production chạy ảnh `e7bc5eb4` (deploy 21:16 UTC).
- `ssh varder4-deploy` cho docker và psql. `ssh varder4` (root) chỉ cho `du`, `journalctl --disk-usage`, `sar`, `crontab -l`,
  `systemctl list-timers`.
- Mọi phiên psql mở bằng `SET default_transaction_read_only = on; SET statement_timeout = '5s'; SET lock_timeout = '1s'`.
  - SQL gửi qua stdin (`docker exec -i … psql -f -` < tệp cục bộ): không ghi tệp nào lên VPS.
  - Không `COUNT(*)` trên bảng lớn. Dùng `reltuples`, `pg_stat_user_tables`, `pg_total_relation_size`. Khoảng thời gian của một bảng =
    dòng đầu và dòng cuối theo khoá chính.
  - Hai `EXPLAIN (ANALYZE, BUFFERS)` (0,6 s và 0,1 s) chạy lúc 05:0x giờ VN.
  - Ngoại lệ, ghi ra vì đề bài dặn không đếm bảng lớn: sáu câu `GROUP BY … count(*)` — `ledger.transaction` theo `reference_kind`
    (2,59 triệu dòng), `chat_message` theo game, `card_round` theo `money_model`/game, `blackjack_round` theo phòng, `xidach_round` theo
    bàn, `live_round` theo game. Chạy lúc thấp điểm dưới `statement_timeout` 5 s, đều xong.
- Bộ đếm `pg_stat_*` tính từ lúc cụm dựng lại (`pg_postmaster_start_time` = 2026-10-25 12:58 UTC). "30 ngày" ở đây = 30,4 ngày.
  - Tốc độ "hiện tại" lấy từ hai ảnh chụp cách nhau 19 phút và từ `report.reconcile_run` (17→24/11). Hai nguồn khớp trung bình 30 ngày
    trong ±10%.
- Ba agent chỉ-đọc rà mã (đường xoá, màn hình đọc dữ liệu cũ, vòng lặp nền). Những dòng mã kết luận dựa vào đã đối chiếu tay.
- Số đo thô (ảnh chụp bảng/chỉ mục, mẫu bộ đếm) nằm ở scratchpad của phiên, không commit. Lệnh ở Phụ lục A chạy lại được.

---

## 2. Máy và ổ

### 2.1 Máy (25/11, 04:52 giờ VN)

| Mục | Số |
|---|---|
| CPU | 8 vCPU, `kvm-clock`; `pg_test_timing` 27 ns mỗi lần đọc giờ |
| RAM | 16 GB: 6,1 GB dùng, 9,3 GB đệm/cache, 9,8 GB còn dùng được. Swap 4 GB, dùng 737 MB (`swappiness` 10) |
| Tải | 3,2 / 4,0 / 4,6; uptime 29 ngày |
| CPU theo ngày (`sar -u`) | 16–21/11: user 78–82%, sys 12,5%, idle 2,5–3,5% (máy bão hoà). 22/11: idle 34% (tắt Chrome cào Live). 23–24/11: user 37,5%, sys 3,7%, idle 57–58% |
| Container (`docker stats`) | postgres **194%** CPU, 2,07/6 GB · ae-sexy 69%, 1,75 GB (không trần) · gamehost-blue 37%, 0,78/3 GB · sxx-collector 5,6%, 0,55 GB (không trần) · live-monitor 1,8% · worker 1% · api 0,7% |
| Zombie | 22: 18 con của `MainThread` trong ae-sexy, 4 con của caddy |

### 2.2 Ổ: 87 GB, 68 GB dùng, 19 GB trống (79%)

| Chỗ | Cỡ | Là gì | Tăng | Lấy lại được |
|---|---|---|---|---|
| `/var/lib/containerd` | 45 GB | ảnh Docker 7,1 GB + **build cache 42,45 GB**. Docker 29.9.2 dùng snapshotter containerd nên cache nằm ở đây | mỗi lần build; tự dọn khi trống < 16,76 GiB (§2.3) | 34,6 GB cache (`docker buildx du`: private 34,6 GB, shared 7,85 GB) + 0,9 GB ảnh |
| `/var/lib/docker/volumes` | 5,2 GB | dữ liệu PostgreSQL: DB 5,1 GB, WAL 80 MB | ~0,17–0,18 GB/ngày | qua §5. Chỗ trống được bảng dùng lại, không trả hệ điều hành (§6.4) |
| `/swapfile` | 4 GB | swap | — | — |
| `/home/deploy/ci` | 2,4 GB | 4 khe CI: `main` 877 MB (09/11), `dot5` 642 MB (02/11), `game-baccarat` 473 MB (29/10), `game-rongho` 457 MB (28/10) | không (CI không chạy từ 09/11) | ~1,6 GB: 3 khe của các làn đã xong |
| `/opt/live-monitor` | 3,0 GB | hồ sơ Chrome `hit-vnc` 1,1 GB (đang tạm dừng), `hit` 105 MB, `b52` 99 MB; `capture/` 291 MB (`sport-ws-2026-11-20T1600.jsonl` 208 MB, Volta 21 MB) | khi chụp tay | ~0,23 GB capture đã phân tích xong — hỏi người chụp |
| `/srv/client/releases` | 1,7 GB | 5 bản client (giữ 5: `tools/client_release.py:61`) | có trần | — |
| `/var/log` | 1,4 GB | journal 1,1 GB. **Không cấu hình** ⇒ mặc định 10% FS, trần 4 GB | tới 4 GB | đặt `SystemMaxUse=500M` |
| `/opt/ae-sexy` | 842 MB | hồ sơ Chrome AE Sexy | chậm | — |
| `/var/lib/docker/containers` | 718 MB | log container: `json-file`, 5 × 50 MB mỗi container (`/etc/docker/daemon.json`) | có trần | — |
| `/var/cache/apt` | 467 MB | gói đã tải | | `apt-get clean` |
| `/home/deploy/.nuget-ci` | 322 MB | cache NuGet của CI | | — |
| `/home/deploy/backups` | 0 | 🔴 rỗng — chỉ `.lock` (25/10); không cron/timer | | — |

### 2.3 Vì sao 79% không có nghĩa là "sắp đầy"

`docker buildx inspect default` (BuildKit v0.34.0): ba luật GC chung cùng có **Reserved Space 8,382 GiB · Max Used Space 64,26 GiB ·
Min Free Space 16,76 GiB**; luật thứ nhất thêm Keep Duration 1440 h. Cache được lấp chỗ trống tới khi ổ còn ~16,8 GiB, rồi tự dọn
xuống (không dưới 8,4 GiB). Hệ quả:

- ổ luôn đứng ~80%: cảnh báo "ổ > 80%" không có nghĩa, và không nhìn ra DB đang ăn bao nhiêu;
- chỗ thật sự còn dùng được ≈ 19 GiB + (42,45 − 8,38) ≈ **53 GiB**;
- GC của BuildKit chạy quanh lúc build. Một tuần không deploy mà DB vẫn tăng thì ổ có thể xuống dưới ngưỡng trong khi cache chưa dọn.

`prune-images.sh` (gọi ở `deploy/scripts/deploy.sh:49`) đã dọn ảnh: giữ 5 ảnh mỗi repo cùng mọi ảnh cần cho `rollback`. **Không chỗ
nào gọi `docker buildx prune`** (grep `deploy/`, `tools/`). Cờ `--keep-storage` mà đề bài gợi ý không có ở bản này; bản 0.38 dùng
`--max-used-space` / `--reserved-space` / `--min-free-space` (`docker builder prune --help` trên VPS).

### 2.4 Dự báo ngày đầy ổ

Giả định:
- DB +0,18 GB/ngày. Đo ba cách: 5.108 MB / 30,4 ngày = 168 MB/ngày; hai ảnh chụp cách 19 phút ⇒ 181 MB/ngày; sổ cái theo
  `report.reconcile_run` 17→24/11 tăng 87.000 giao dịch và 212.000 bút toán mỗi ngày ≈ 65 MB/ngày;
- journald lên tới trần 4 GB; log container có trần.

| Kịch bản | Ổ |
|---|---|
| Không làm gì, không build nào (GC cache không chạy) | 19 GiB, trừ 2,9 GB journald còn lên ⇒ đầy sau ~90 ngày (**~cuối 02/2027**) |
| Không làm gì, deploy đều (GC dọn cache khi trống < 16,8 GiB) | đầy sau ~9 tháng (~08/2027); ổ luôn đứng ~80% |
| Trần cache 10 GB + journald 500 MB + `apt clean` + 3 khe CI | dùng ~33 GB (~38%); chạm 80% sau ~7 tháng |
| + bật P7b (30 ngày) | DB đi ngang ~5–5,5 GB; còn tăng ~30 MB/ngày ở phần P7b không phủ (§3.4) ⇒ 80% sau nhiều năm |
| + phủ nốt phần còn hở (§5.3) | đi ngang |

---

## 3. Kiểm kê dữ liệu

### 3.1 Năm nhóm

| Nhóm | Bảng | Cỡ | Lớn nhất |
|---|---|---|---|
| 1. Tiền / sổ cái | 28 | 1.831 MB | `ledger.entry` 1.050 · `ledger.transaction` 768 · `ledger.account` 9 |
| 2. Ván và cược chi tiết | 124 | 1.454 MB | `game.bet` 372 · `xocdia_round` 254 · `card_round_seat` 116 · `card_seat` 86 · `slot_spin` 71 · `live_round` 61 · `card_round` 60 |
| 3. Hiển thị / ảo | 36 | 1.731 MB | `game.crowd_chunk` 1.613 · `chat_message` 103 · `volta_match` 11 |
| 4. Vận hành | 18 | 60 MB | `outbox.message` 58 |
| 5. Danh tính / cấu hình / kiểm toán | 65 | 15 MB | `identity.player` 12 (25.002 danh tính đám đông, 450 bot, 16 người — 5 tài khoản thử) |

- Tổng 271 bảng, 5.090 MB. 654 chỉ mục chiếm 1.657 MB (33%).
- `game.crowd_chunk` thuộc nhóm hiển thị: nó là cách chia một cục cược của quỹ đám đông thành các tên hiện ra (`identity_ids[]` 419 B
  + `amounts[]` 428 B ⇒ ~1 KB/dòng).
  - Nhưng nó gắn với ván Tài Xỉu: P7b xoá nó cùng ván (kind 2, `SQL/V357_live_compaction.sql:947, 1207, 1217`).
  - Đối soát `CrowdShownAsItBet` đọc nó.

### 3.2 45 bảng lớn nhất

"Thêm/ngày" và "MB/ngày" là trung bình kể từ dòng đầu của bảng (25/10, hoặc ngày game lên). "Đã xoá" = `n_tup_del` 30 ngày.

| # | Bảng | Nhóm | MB (bảng/chỉ mục) | Dòng ≈ | Thêm/ngày | MB/ngày | Đã xoá | Dọn hiện có |
|---|---|---|---|---|---|---|---|---|
| 1 | `game.crowd_chunk` | hiển thị/ảo | 1613,1 (1494/118) | 1.501.286 | 53.240 | 52,2 | 0 | P7b kind 2 (TẮT) |
| 2 | `ledger.entry` | tiền/sổ | 1050,1 (519/531) | 5.862.738 | 198.986 | 34,0 | 0 | P7b (TẮT) |
| 3 | `ledger.transaction` | tiền/sổ | 768,1 (377/391) | 2.545.338 | 83.742 | 24,8 | 0 | P7b (TẮT); RK 9/10 không |
| 4 | `game.bet` | ván-cược | 372,3 (212/160) | 1.642.159 | 53.249 | 12,0 | 0 | P7b 2 |
| 5 | `game.xocdia_round` | ván-cược | 254,1 (184/70) | 807.042 | 26.171 | 8,2 | 0 | P7b 6 |
| 6 | `game.card_round_seat` | ván-cược | 116,1 (61/55) | 478.072 | 15.790 | 3,8 | 0 | P7b 3 (chỉ money_model 1) |
| 7 | `game.chat_message` | hiển thị/ảo | 103,2 (60/44) | 571.649 | 18.695 | 3,3 | 0 | **không** |
| 8 | `game.card_seat` | ván-cược | 86,1 (43/43) | 522.228 | 17.417 | 2,8 | 0 | **không** |
| 9 | `game.slot_spin` | ván-cược | 71,2 (43/28) | 134.013 | 6.117 | 3,2 | 0 | P7b 15 |
| 10 | `game.live_round` | ván-cược | 61,3 (43/18) | 202.210 | 15.829 | 4,7 | 0 | **không** (cố ý, V357:10) |
| 11 | `game.card_round` | ván-cược | 59,8 (51/9) | 186.678 | 6.767 | 2,1 | 0 | P7b 3 (chỉ money_model 1) |
| 12 | `outbox.message` | vận hành | 58,0 (53/5) | 101.961 | 83.729 | xoay vòng | 2.485.486 | OutboxPrune 24 h |
| 13 | `game.blackjack_round` | ván-cược | 50,6 (26/24) | 167.983 | 7.742 | 2,3 | 0 | P7b 14 |
| 14 | `game.live_bet_round` | ván-cược | 47,2 (24/23) | 152.341 | 12.940 | 4,0 | 0 | P7b 32 |
| 15 | `game.baucua_round` | ván-cược | 36,7 (25/12) | 158.230 | 5.197 | 1,2 | 0 | P7b 7 |
| 16 | `game.lode_draw` | ván-cược | 36,6 (25/12) | 57.506 | 2.152 | 1,4 | 0 | P7b 13 |
| 17 | `game.card_table` | ván-cược | 31,7 (16/15) | 163.468 | 5.548 | 1,0 | 0 | **không** |
| 18 | `game.xidach_round` | ván-cược | 27,4 (14/13) | 85.723 | 4.662 | 1,4 | 0 | P7b 23 |
| 19 | `game.card_buy_in` | ván-cược | 25,4 (19/7) | 208.371 | 7.584 | 0,8 | 0 | **không** |
| 20 | `game.card_hold_answer` | ván-cược | 24,4 (14/10) | 183.513 | 6.767 | 0,8 | 0 | giữ (bia mộ) |
| 21 | `game.round_player` | ván-cược | 19,7 (10/10) | 79.045 | 2.565 | 0,6 | 0 | P7b 2 |
| 22 | `game.rongho_round` | ván-cược | 16,8 (12/5) | 70.658 | 2.573 | 0,6 | 0 | P7b 12 |
| 23 | `game.aviator_round` | ván-cược | 15,4 (11/4) | 57.775 | 2.665 | 0,7 | 0 | P7b 18 |
| 24 | `game.baccarat_round` | ván-cược | 14,7 (12/3) | 41.106 | 1.558 | 0,5 | 0 | P7b 11 |
| 25 | `game.sicbo_round` | ván-cược | 13,1 (10/3) | 43.364 | 1.424 | 0,4 | 0 | P7b 5 |
| 26 | `identity.player` | danh tính/cấu hình | 11,7 (5/6) | 25.468 | 1.085 | 0,4 | 0 | giữ |
| 27 | `game.volta_match` | hiển thị/ảo | 10,8 (9/1) | 15.618 | 2.272 | 1,6 | 0 | 7 ngày (worker) |
| 28 | `game.round` | ván-cược | 10,5 (6/4) | 39.067 | 1.279 | 0,3 | 0 | P7b 2 |
| 29 | `game.xeng_round` | ván-cược | 9,2 (6/3) | 34.488 | 1.919 | 0,5 | 0 | P7b 22 |
| 30 | `ledger.account` | tiền/sổ | 9,1 (5/4) | 41.580 | 1.346 | 0,3 | 0 | ký quỹ ván: P7b |
| 31 | `game.qilin_round` | ván-cược | 8,7 (6/3) | 33.305 | 1.880 | 0,5 | 0 | P7b 26 |
| 32 | `game.round_side` | ván-cược | 8,0 (6/2) | 78.938 | 2.559 | 0,3 | 0 | P7b 2 |
| 33 | `game.keno_round` | ván-cược | 6,5 (5/2) | 21.942 | 1.190 | 0,3 | 0 | P7b 21 |
| 34 | `game.sunrong_round` | ván-cược | 6,5 (4/2) | 27.162 | 1.456 | 0,3 | 0 | P7b 20 |
| 35 | `game.roulette_round` | ván-cược | 5,8 (4/2) | 25.317 | 1.161 | 0,3 | 0 | P7b 17 |
| 36 | `game.live_bet` | ván-cược | 4,4 (2/2) | 20.916 | 1.774 | 0,4 | 0 | P7b 32 |
| 37 | `game.cc30_slot_step` | ván-cược | 2,8 (2/0) | 1.906 | 111 | 0,2 | 0 | P7b 25 |
| 38 | `game.live_jackpot_share` | tiền/sổ | 1,6 (1/1) | 8.739 | 318 | — | 236 (một lần, V431) | giữ (hũ) |
| 39 | `game.cc30_slot_session` | ván-cược | 1,6 (1/0) | 1.091 | 62 | 0,1 | 0 | P7b 25 |
| 40 | `game.lode_sheet_fetch` | hiển thị/ảo | 1,3 (1/0) | 7.108 | 269 | 0,0 | 0 | **không** |
| 41 | `game.banca_bullet` | ván-cược | 1,0 (0/1) | 3.513 | 119 | 0,0 | 0 | P7b 30 |
| 42 | `game.banca_batch` | ván-cược | 0,9 (1/0) | 2.616 | 97 | 0,0 | 0 | P7b 30 |
| 43 | `report.reconcile_run` | tiền/sổ | 0,7 (0/0) | 2.019 | 188 | xoay vòng | 3.789 | 7 ngày |
| 44 | `game.live_guest_stake` | hiển thị/ảo | 0,6 (0/1) | 300 | 620.783 | xoay vòng | 19.189.647 | theo ván |
| 45 | `game.sicbo_bet` | ván-cược | 0,6 (0/0) | 698 | 24 | 0,0 | 0 | P7b 5 |

226 bảng còn lại cộng lại 8 MB: lệnh admin, cài đặt, bảng tạm của game, bảng nhỏ của từng game.

### 3.3 Ai ghi, ai đọc (các bảng quyết định chính sách)

| Bảng | Ghi | Đọc |
|---|---|---|
| `ledger.entry`, `ledger.transaction` | `PostgresLedger` (một cửa) | đối soát toàn lịch sử mỗi lượt, nghỉ 5 phút giữa hai lượt (`INF/Reconciliation/LedgerReconciler*.cs`); Lịch sử chơi hồ sơ ≤ 60 phút (`INF/Lobby/GameHistory.cs:240-248`); `BotReportQuery` |
| `game.crowd_chunk`, `game.bet` | lô cược Tài Xỉu, gồm cả quỹ đám đông | 1007 chi tiết phiên (`GH/Games/TaiXiu/TaiXiuQueries.cs:18` → `INF/Games/TaiXiu/TaiXiuRoundStore.cs:1271`, ≤ 20.000 cược); xếp hạng ngày (`TaiXiuRankingStore.cs:14`); đối soát |
| `game.card_round`, `card_round_seat` | `CardTableStore` | lịch sử ván admin (`CardRoundsAdmin.cs:82`); thống kê admin ≤ 92 ngày (`CardStatsAdmin.cs:77/146/198`); `DealLevers` mỗi 2 s (`INF/Tables/CardDealLevers.cs:133-145`); đối soát |
| `game.card_seat`, `card_table`, `card_buy_in` | khung bàn bài | bàn đang mở; đối soát ví bàn (`LedgerReconciler.CardTables.cs`) |
| `game.chat_message` | `TaiXiuChatStore.cs:12` (người chơi + `TaiXiuCrowdChatter`; chỉ gid 100: 578.075 dòng) | N dòng mới nhất lúc vào bàn và dòng chưa xem trên một id (`TaiXiuChatStore.cs:20-75`) — không gì đọc chat cũ |
| `game.slot_spin` | `SlotSpinStore` | lịch sử REST (`SlotHistoryStore.cs:29`); top "60 lần thắng lớn nhất" từ dòng thô (`:75/112`); lịch sử hũ từ dòng thô (`:160`); mục admin Slot ≤ 31 ngày |
| `game.live_round` | feed ở worker | bàn Live ≤ 200 ván gần nhất (`LiveBetStore.Table.cs:103`); cầu; quyết toán ván ta |
| `outbox.message` | sổ cái, cùng giao dịch | relay (chỉ đọc tin chờ) |

### 3.4 Tiền mà P7b không bao giờ nén

Đo `ledger.transaction` theo `reference_kind` (25/11):

| RK | Loại | Giao dịch | % | P7b |
|---|---|---|---|---|
| 2 | GameRound (Tài Xỉu) | 1.686.106 | 65,1 | nén (kind 2) |
| **10** | **CardSeat** — mua chip / trả chip ví bàn | **453.679** | **17,5** | **không** |
| 3 | TableRound (bài giữ theo ván) | 181.544 | 7,0 | nén |
| 15 | SlotSpin | 134.060 | 5,2 | nén |
| **9** | **TableStackRound** — ván Liêng / Poker / Xì Tố | **103.922** | **4,0** | **không** |
| 32 | LiveRound | 21.295 | 0,8 | nén |
| 30, 25, 6, 5, 20, 12, 18, 13, 7, 26, 16, 19, 11, 22, 21, 17, 23, 29, 28 | các game còn lại | 6.785 | 0,3 | nén |
| 1, 4, 8, 24, 33, 34, 35, NULL | cấp xu, gom phế, két, hũ, tip, nổ hũ Live, nạp/rút | 1.004 | 0,04 | giữ mãi (cố ý, nhỏ) |
| 27, 31 | Poker AOF (ván, lần ngồi) | 132 | — | **không** |

- RK 9 + 10 = 557.601 giao dịch (21,5% sổ) không có đường nén. Thêm vào đó `game.card_round` với `money_model = 2` = 104.952 ván (Liêng
  46.827, Poker 38.054, Xì Tố 20.071), mà `compactable_rounds` loại ra (`SQL/V357_live_compaction.sql:620-623`).
- Gộp lại ≈ 18.500 giao dịch/ngày ≈ 17 MB/ngày (sổ + ván) tăng mãi.

### 3.5 Bảng không có đường xoá nào và đang lớn

| Bảng | Cỡ | Tăng | Ghi chú |
|---|---|---|---|
| `game.chat_message` | 103 MB | 18.700 dòng/ngày ≈ 3,3 MB/ngày | chat Tài Xỉu; chat Live đã giữ 7 ngày |
| `game.card_seat` | 86 MB | 17.400/ngày | mỗi lần ngồi bàn bài (phần lớn là bot) |
| `game.card_table` | 32 MB | 5.500/ngày | bàn bài mở rồi đóng |
| `game.card_buy_in` | 25 MB | 7.600/ngày | câu trả lời mua chip (chống trùng) — đi cùng tiền RK 10 |
| `game.card_hold_answer` | 24 MB | 6.800/ngày | bia mộ chống gửi lại hold: **giữ có chủ đích** (`THIET-KE-P7B.md` §3, `V357:1296`) |
| `game.live_round` | 61 MB | 15.800 ván Dealer/ngày (13 game) ≈ 4,7 MB/ngày | V357 cố ý giữ: "lịch sử bàn đọc nó" (`V357:8-11`) |
| `game.lode_sheet_fetch` | 1,3 MB | 270/ngày | nhật ký đọc nguồn kết quả |
| `audit.event`, `game.admin_money_adjust`, `*_result_override`, `*_order`, `*_pop_order` | < 0,2 MB mỗi bảng | vài dòng/ngày | kiểm toán, lệnh admin |

Bảng xoay vòng (đã tự dọn): `outbox.message` (thêm 2,59 triệu, xoá 2,49 triệu); `live_guest_stake` (19,19 triệu thêm và xoá, 300 dòng sống,
autovacuum 16.903 lần); `live_guest_close`; `blackjack_event`; các token của `identity`; `reconcile_run`; `live_chat`; `live_agent_ticket`.

---

## 4. Cơ chế dọn đã có — trạng thái thật trên production

| # | Cơ chế | Bảng · hạn | Nhịp · tiến trình | Trên prod (25/11) | Mã |
|---|---|---|---|---|---|
| 1 | P7b: `LedgerCompactor` + `CompactionService` | 24 loại ván + giao dịch sổ + ký quỹ + `crowd_chunk` · ván kết thúc trước đầu ngày nghiệp vụ cách 30 ngày; sàn cứng trong SQL | 04:30 VN, worker; lệnh tay `ledger-compact` | 🔴 **TẮT, chưa chạy lần nào** (log worker; `compaction_run` 0; `rollup_day` 0) | `INF/Ledger/Compaction/CompactionOptions.cs:12,15`; `LedgerCompactor.cs:39`; `SQL/V016_ledger_compaction.sql:393-395`; `deploy/compose.yml:264-267` |
| 2 | `OutboxPruner` | `outbox.message` đã giao · 24 h (DB từ chối < 1 h) | mỗi giờ, worker; lô 5.000 | chạy; dòng cũ nhất 23/11 20:20 | `SQL/V015_outbox_prune.sql:45-74`; `INF/Outbox/OutboxPruner.cs:21-51` |
| 3 | `IdentityHousekeeping` | access token 1 ngày sau hết hạn; refresh token + chữ ký socket 7 ngày sau khi login kết thúc; login 180 ngày | mỗi giờ, worker; một giao dịch | chạy | `INF/Identity/IdentityHousekeeping.cs:17-20, 45-82` |
| 4 | Dọn SĐT / Telegram | `phone_request`, `phone_code` 7 ngày; `phone_miss` 1 ngày; `telegram_update` 2 ngày | mỗi giờ, worker | chạy | `INF/Identity/PhoneStore.cs:126-130, 485-505` |
| 5 | `LivestreamChatSweep` | `game.live_chat` 7 ngày | mỗi giờ, worker | chạy | `INF/Games/Live/Chat/LivestreamChatStore.cs:55, 144` |
| 6 | `LiveAgentTicketSweep` | `game.live_agent_ticket` hết hạn (≤ 12 h) | mỗi giờ, worker | chạy | `INF/Games/Live/LiveAgentTickets.cs:19, 85` |
| 7 | `ReconcileRunStore` | `report.reconcile_run` 7 ngày | sau mỗi lượt đối soát | chạy; dòng cũ nhất 17/11 | `INF/Reconciliation/ReconcileRunStore.cs:14, 46` |
| 8 | Blackjack quên khung kể | `game.blackjack_event` > 1 h | 10 phút, host giữ lease | chạy | `GH/Games/Blackjack/BlackjackDriver.cs:25-28, 205-209` |
| 9 | Volta | `game.volta_match` 7 ngày theo `first_seen_at` | một lần mỗi kết nối feed | chạy (dữ liệu từ 18/11, chưa tới hạn) | `INF/Games/Live/Volta/VoltaFeedCourse.cs:26, 51-55`; `INF/Games/Volta/VoltaMatchStore.cs:188-194` |
| 10 | `card_table_live` | bàn không còn ai xem hoặc đã đóng | 1 s, gamehost | chạy | `INF/Tables/CardTableLiveStore.cs:60-73` |
| 11 | `SlotDayBuilder` | dựng `report.slot_day` (giữ mãi) từ dòng thô | mỗi giờ, worker | chạy: 32 ngày đã dựng (24/10 → 24/11) | `INF/Games/Slots/SlotDayBuilder.cs:21, 103` |

Hai chỗ đề bài nêu tên mà thực ra khác:
- `LoginSweep` không xoá gì trong DB: nó chỉ dọn "bia mộ" trong RAM (`GH/Realtime/LoginSweep.cs:204`). Login được dọn ở #3, sau 180 ngày.
- "Xoá lịch sử" của popup Lịch sử chơi là **ẩn** theo người chơi (`history_hidden_before`, `API/Lobby/LobbyEndpoints.History.cs:59-63`).
  Popup chỉ nhìn tối đa 60 phút (`history_keep_minutes` 0/2/15/60). Đó không phải chính sách lưu của server.

### 4.1 P7b phủ gì, không phủ gì

Định nghĩa cuối nằm ở `SQL/V357_live_compaction.sql`: `compactable_rounds` :475-624, `overdue_rounds` :627-740, `compact_rounds` :743-1306.
Danh sách loại trong C#: `LedgerCompactor.cs:49-75`. CHECK 24 loại: `V357:27`.

- **Phủ**: Tài Xỉu (+ `crowd_chunk`), Sicbo, Bầu Cua, Xóc Đĩa, Rồng Hổ, Baccarat, Xèng, Sun Rồng, Kỳ Lân, bài giữ theo ván (money_model 1),
  Lô Đề, slot (mini + lớn), X2, Trên Dưới, Roulette, Aviator, Blackjack, Keno, Xì Dách (+ khách), slot cc30, Chắn, Cờ Úp, Bắn Cá, Live.
- **Không phủ**:
  - bài ví bàn (money_model 2: Liêng 5, Poker 6, Xì Tố 7) cùng RK 9/10;
  - Poker AOF (RK 27/31);
  - `live_round` (cố ý);
  - bảng hũ (`jackpot_pop`/`share`, `keno_jackpot_*`, `live_jackpot_*`), `live_tip`, `admin_money_adjust`;
  - RK 1/4/8 (cấp xu, gom phế, két);
  - lệnh admin `*_result_override` (trừ Trên Dưới), `aviator_crash_order`, `*_pop_order`, `card_void_order`, `coup_void_order`;
  - `card_hold_answer` (bia mộ).
- Thống kê ngày `report.player_day` đọc vị thế của **cả 24 loại** (`report.round_positions`, `V357:56-466`) ⇒ tổng trọn đời không mất khi nén.

---

## 5. Chính sách lưu giữ theo tầng (đề xuất)

### 5.1 Nguyên tắc

- **Một cửa cho tiền.** Mọi dòng tiền rời DB chỉ đi qua P7b (hàm `SECURITY DEFINER` của vai trò `ledger_compactor`, lô cân, đối soát trước
  và sau). Không việc dọn nào khác được `DELETE` bảng tiền. `BalanceEqualsSumOfEntries` (`LedgerReconciler.cs:69`) cộng cả
  `ledger.compaction_account`, nên mọi đường xoá khác sẽ làm đối soát đỏ ngay.
- **Tổng hợp trước, xoá sau.** P7b đã có: mốc nén = `min(cut-off, rolled_up_until)` (`V016:408-414`). Đối soát "tổng hợp khớp thô" chạy lúc
  dòng thô còn (N2/N3 của P7b; `SlotDayMatchesItsRawRows` của slot).
- **Hỏng thì đóng.** Ngày chưa tổng hợp ⇒ không xoá ngày đó. Đối soát sổ bẩn ⇒ không xoá gì (`LedgerCompactor.cs:111-116`).
- **Hiển thị khác lưu giữ.** "Người chơi xem N ngày" là một lớp lọc. Xoá là để DB đi ngang. Hai con số không buộc phải bằng nhau.

### 5.2 Bốn tầng

| Tầng | Là gì | Ở đâu |
|---|---|---|
| **Nóng** | chi tiết trong DB: ván, cược, nước đi, giao dịch sổ của ván | bảng game + `ledger.*` — 30 ngày (đã chốt 2026-10-11) |
| **Ấm** | tổng hợp giữ mãi | `report.player_day` (người × game × ngày, 24 loại) · `report.slot_day` (+ `_game`) · `ledger.compaction_account` (phần đã nén của từng tài khoản) · sổ chi tiết của phần không gắn ván (cấp xu, két, gom phế, hũ, tip, nạp/rút — giữ mãi vì nhỏ) |
| **Lạnh** (tuỳ chọn) | xuất nén ra ngoài VPS trước khi xoá | **không** cho chi tiết ván: sổ đã giữ phần nén và thống kê. Đề xuất ban đầu thay bằng **sao lưu toàn DB hằng ngày ra ngoài VPS** (§7.5) — chủ chốt 25/11: hiện chưa làm |
| **Xoá** | chi tiết quá hạn | P7b cho tiền; dọn không-tiền mới (§6) cho phần còn lại |

Nhà cái lãi lỗ theo game × ngày **không cần bảng mới**: đó là −Σ net của mọi người chơi (gồm bot) trong `player_day`, cộng phế. Thứ thật sự
mất sau 30 ngày là thống kê "theo ván" của các trang admin ngày (mặt xúc xắc, ô Kỳ Lân, cước Chắn…). Đề xuất chấp nhận: các trang đó chỉ
có 30 ngày.

### 5.3 Số ngày theo nhóm (chủ chốt 25/11: Q1–Q4 theo đề xuất)

| Nhóm | Chi tiết (nóng) | Tổng hợp | Cơ chế | Ghi chú |
|---|---|---|---|---|
| Ván + cược + sổ của ván (24 loại) | **30 ngày** | mãi | P7b — **bật** | quyết định 2026-10-11 |
| Bài ví bàn (RK 9, 10 + `card_round` money_model 2 + ghế ví bàn), Poker AOF (RK 27, 31) | 30 ngày | mãi | **P7b mở rộng** (việc dài, chạm tiền ⇒ một vòng soát đối kháng) | đang tăng ~17 MB/ngày |
| `crowd_chunk` | theo ván Tài Xỉu (30 ngày) | — | P7b kind 2 | đã có |
| Chat Tài Xỉu (`chat_message`) | **7 ngày** | không | dọn không-tiền mới | như chat Live; không gì đọc chat cũ |
| Gương ván Dealer `live_round` | 30 ngày, luôn giữ ván mới nhất mỗi game và mọi ván ta chưa xong | không | dọn không-tiền mới | bàn/cầu chỉ đọc ≤ 200 ván gần nhất |
| Bàn, ghế bàn bài đã đóng (`card_table`, `card_seat`) | 30 ngày sau khi đóng, khi mọi ván của nó đã nén | không | đi theo P7b mở rộng (ghế ví bàn mang tiền RK 10) | |
| `card_buy_in` | như ghế của nó | | P7b mở rộng | câu trả lời chống trùng của tiền RK 10 |
| `card_hold_answer` | giữ (bia mộ). Dọn bia mộ của bàn đã đóng là việc tiền ⇒ để sau, có chứng minh | | | 0,8 MB/ngày |
| `lode_sheet_fetch` | 30 ngày | | dọn không-tiền | nhỏ |
| Lệnh admin (`*_override`, `*_order`) | giữ mãi (kiểm toán, rất nhỏ) | | | |
| Nạp/rút (`admin_money_adjust` + RK 35) và `audit.event` | **giữ mãi** | | không dọn | vài dòng/ngày |
| outbox đã giao | 24 h (giữ như hiện) | | OutboxPrune | đề bài gợi ý 7 ngày — không cần: không gì đọc tin đã giao |
| login 180 ngày · token · `telegram_update` 2 ngày · `reconcile_run` 7 ngày · Volta 7 ngày · chat Live 7 ngày | giữ như hiện | | | |

### 5.4 Người chơi xem lịch sử 30 hay 7 ngày

- **A. 30 ngày (đề xuất — chủ chọn 25/11).** Khớp đúng phần chi tiết P7b giữ. Không sửa popup nào. Admin hỗ trợ được mọi ván người chơi
  còn thấy.
- **B. 7 ngày.** Thêm điều kiện thời gian vào từng truy vấn lịch sử người chơi (~25 chỗ, §5.5). Ổ **không** giảm, vì P7b vẫn giữ 30 ngày.
  - Muốn giảm thật thì phải hạ sàn 30 ngày của P7b: hằng số SQL + C# + test ép hai số bằng nhau. Đó là đổi quyết định 2026-10-11.
  - DB sẽ còn ~1/4, nhưng ổ không phải nút thắt sau khi đặt trần cache.

### 5.5 Màn hình đọc dữ liệu cũ — sau khi P7b chạy thì hiện gì

**Người chơi, trong từng game** — không truy vấn nào lọc theo thời gian; hầu hết cắt theo số ván. Sau khi nén, chúng chỉ ít dòng hơn:
- 500 ván gần nhất: Sicbo, Baccarat, Keno, Roulette, Xèng, Xì Dách, Bầu Cua, Rồng Hổ, Sun Rồng, Kỳ Lân.
  Ví dụ `SicboHistoryStore.cs:68`, `BaccaratHistoryStore.cs:49`, `XiDachRoundStore.History.cs:19`.
- Mọi ván đã kết, phân trang: Tài Xỉu 1009 (`TaiXiuRoundStore.cs:1356`), Aviator (`AviatorHistoryStore.cs:187`), Xóc Đĩa Tứ Linh
  (`XocDiaRoundStore.cs:1159`), Live (`LiveBetStore.PlayerRounds.cs:60`), slot (`SlotHistoryStore.cs:29`), slot cc30
  (`Cc30SlotHistoryStore.cs:41`), Chắn, Cờ Úp, Trên Dưới, Lô Đề Siêu Tốc.
- **Chữ người chơi thấy — chủ chốt 26/11 (bước 11.3): "30 ngày người chơi coi như mất, không cần hiện".** Không vá client, không thêm
  chữ nào, server không thêm ô mới vào khung 1007. Vì vậy Tài Xỉu 1007 hỏi một phiên đã nén vẫn hiện **"Phiên chưa kết thúc"** — chữ của
  client khi server trả "không có phiên" (`backend/src/Platform.Protocol/TaiXiu/Classic/TaiXiuClassicFrames.cs:148`, `GH/Games/TaiXiu/TaiXiuQueries.cs:14`).
- **Lô Đề thường /history và bảng thắng**: client tự chọn từ–đến, tối đa 400 ngày (`LoDeHistoryStore.cs:50, 421`; `LoDeClassicRest.cs:314`).
  Ngày quá 30 sẽ rỗng. Bảng giải `lode_sheet` thì giữ mãi.
- **Top dựng từ dòng thô — co về 30 ngày** (người chơi thấy khác; khớp lựa chọn 30 ngày của chủ, lead xác nhận 26/11: không giữ):
  - top "60 lần thắng lớn nhất" của Mini Slot (`SlotHistoryStore.cs:75/112`);
  - bảng quay Trên Dưới (`TrenDuoiHistoryStore.cs:80`). Đây cũng là chỗ DUY NHẤT Trên Dưới liệt kê lần nổ (dòng "Nổ hũ") ⇒ quá 30 ngày
    người chơi không còn thấy lần nổ cũ của Trên Dưới. Chủ muốn giữ thì giao riêng.
- **Lịch sử nổ hũ đọc dòng thô — ĐÃ GIỮ (bước 10, V509):** Mini Slot + slot lớn (`SlotHistoryStore`, `game.slot_spin`), slot cc30
  (`Cc30SlotHistoryStore`, `game.cc30_slot_step`), Bắn Cá (`BanCaSessionStore.ReadPopPageAsync`, `game.banca_pop`).
  - Lô nén chép lần nổ của nó vào `game.slot_pop_kept` / `game.cc30_slot_pop_kept` / `game.banca_pop_kept`, trong chính giao dịch
    của lô, trước khi xoá. Điều kiện chép đúng bằng điều kiện popup chọn lần nổ trong dòng thô; hàng giữ mang đúng giờ của dòng nguồn.
  - Popup đọc dòng thô và hàng giữ trong MỘT câu (UNION ALL), thứ tự và phân trang như cũ ⇒ mỗi lần nổ đúng một dòng ở mép nén.
  - Quét mọi lịch sử hũ (26/11, 19 chỗ): ngoài ba họ trên và bảng quay Trên Dưới, không lịch sử nào đọc dòng mà P7b xoá. Keno,
    Aviator, Sun Rồng, Kỳ Lân chỉ nhắc bảng ván trong `NOT EXISTS` ⇒ ván bị nén thì lần nổ vẫn hiện đủ.
- **Không ảnh hưởng**:
  - top ngày và bảng vàng (chỉ hôm nay, hôm qua);
  - lịch sử hũ đọc bảng giữ mãi (`JackpotStore.cs:174`, Aviator, Kỳ Lân, Sun Rồng, Keno, Live);
  - popup Lịch sử chơi hồ sơ (≤ 60 phút, `INF/Lobby/GameHistory.cs:94, 205-224`).

**Admin:**
- Trang "ngày" (hôm nay) và bảng chỉnh cầu (N ván gần nhất): không ảnh hưởng.
- Mở một ván theo số (`aviator-round/{gn}`, `card-rounds/{id}`, `xidach-round`…): ván đã nén ⇒ "không thấy". Ghi rõ "đã quá 30 ngày"
  là việc 11.4 — không làm ở bước 11, lead ghi vào hàng việc; chủ hỏi thì làm sau.
- **Trang khoảng ngày chỉ đọc dòng thô — ĐÃ CHẶN (bước 11):** trước đây nhận tới 62–92 ngày và ra 0 phần đã nén:
  - thống kê / người chơi game bài (trước ≤ 92 ngày); bảng Lô Đề 302 / 303 (≤ 62); bảng Mini Slot (≤ 62); bảng cc30 (≤ 92); Bắn Cá
    phiên · thống kê · người chơi (≤ 62); mục Slot lượt · người chơi · một người · lần nổ (≤ 31, không có sàn).
  - Nay tất cả qua MỘT luật `AdminDays.Answers` (`INF/Backoffice/AdminDays.cs`): "từ" không trước ngày cũ nhất P7b còn để nguyên
    (hôm nay − `LedgerCompactor.DetailDays` = hôm nay − 30, đúng ngày lượt nén cắt), tối đa 31 ngày tính cả hôm nay, "hôm nay" là ngày nghiệp
    vụ của `BusinessCalendar` lúc `TimeProvider` (đổi lúc nửa đêm giờ VN). Ngoài luật ⇒ 400 `bad_request` trước khi đọc DB.
  - Ô chọn ngày của SPA có `min` = hôm nay − 30 giờ VN; chữ "chỉ xem được 30 ngày gần nhất". Trang tự làm mới (Lô Đề, Bắn Cá, lần nổ
    mục Slot) nâng "từ" lên ngày cũ nhất lúc gửi, nên để mở qua nửa đêm vẫn đọc được.
  - Bài: `AdminDaysEndpointTests` (dự án `Platform.Admin.Tests`, host admin thật + DB, đăng nhập TOTP thật) — 13 trang, −30 nhận, −31 trả
    400, ngày dời lúc nửa đêm VN; 4 trang thống kê vẫn nhận −60.
- Mẫu đúng đã có — trang khoảng ngày lùi về tổng hợp, **giữ nguyên tầm của chúng**: Sicbo theo kỳ (`SQL/V301`, ≤ 92 ngày), Trên Dưới theo kỳ
  (`V184`, ≤ 92), Mini Slot theo dõi (`V222`, ≤ 92), thống kê Slot ≤ 367 ngày (`V473`: `slot_day` rồi dòng thô rồi `player_day`).
- **Trọn đời đọc từ dòng thô — ĐÃ SỬA (bước 11, V510):** trước đây co lặng lẽ về 30 ngày:
  - "Chắn trọn đời" (`game.chan_admin_players`, `V324:31-34`; `ADM/web/src/Chan.tsx:619`): `chanNet` + `chanRounds`;
  - "Cờ Úp trọn đời" (`game.coup_admin_players`, `V337:41-51`; `CoUp.tsx:778`): `coupNet` + `coupRounds`.
  - Nay đọc `report.player_lifetime` lọc theo game 408 / 402 (ngày đã kết + dòng thô sau mốc, cùng vị thế `report.round_positions`).
  - Thống kê không có cột "thắng" ⇒ tỉ lệ thắng Cờ Úp đếm trên dòng thô còn lại (30 ngày P7b giữ): `coupWins` / `coupRounds30` (khoá
    mới), trang ghi "thắng X% (30 ngày)".
- "Lãi/lỗ trọn đời" (`pnl`) của mọi bảng khác đọc `report.player_lifetime` (thống kê ≤ mốc + dòng thô sau mốc): an toàn khi nén.
  Nó thiếu Poker AOF và bài ví bàn — sẽ đủ khi P7b mở rộng.
- Nạp/rút (`MoneyAdjustmentAdmin.cs:159`), lịch sử thu ngân của người chơi (`Cashier.cs:150`), kiểm toán (50 dòng gần nhất): bảng không
  bao giờ dọn ⇒ không ảnh hưởng.

**Đối soát:**
- Kiểm tra theo ván đọc mọi ván còn lại. Đó là chủ đích của P7b §7.1: không lọc theo mốc.
- `BotReportQuery` "issued" quét `coin_issue` trên toàn sổ (`INF/Reporting/BotReportQuery.cs:84-111`). P7b không bao giờ nén `coin_issue`
  ⇒ an toàn.

---

## 6. Xoá không làm treo server

### 6.1 Theo lô — P7b đã làm đúng mẫu

- Mỗi lô gom ván theo thứ tự kết thúc cho tới khi giao dịch sổ của chúng chạm 20.000 (`CompactionOptions.cs:21`), chọn trong tối đa 2.000
  ứng viên.
- Một lô = một giao dịch DB, `statement_timeout` 120 s. Mỗi lệnh xoá phải đúng số dòng đã đếm trước, không thì `LDG08` và lô lùi.
- Nghỉ 200 ms giữa hai lô. Khoá tư vấn `COMPACT1` chặn hai lần chạy chồng nhau.
- Không khoá dòng `ledger.account` nào ⇒ không chặn tiền đang chạy (đột biến M12 của P7b).

**Dọn không-tiền mới** (chat, `live_round`, `lode_sheet_fetch`…) đi cùng một khuôn, nhỏ hơn:
- Mỗi họ bảng một hàm `SECURITY DEFINER` riêng (`housekeeping.prune_<họ>(p_before timestamptz, p_limit int)`) của một vai trò
  `NOLOGIN` riêng, giống `outbox.prune_delivered`. Hàm tự giữ hạn tối thiểu (từ chối `p_before` mới hơn hạn) và trần lô ≤ 5.000.
- Xoá theo khoá chính tăng dần: `DELETE … WHERE id IN (SELECT id … WHERE <điều kiện> ORDER BY id LIMIT p_limit)`.
- Mỗi lô một giao dịch: `SET LOCAL lock_timeout = '2s'`, `statement_timeout = '30s'`. Nghỉ 100–200 ms giữa lô.
- Hàm đầu tiên lỗi thì dừng cả lượt, không đi tiếp họ khác.

### 6.2 Giờ chạy

- Một cửa sổ 04:30 giờ VN (`BusinessCalendar`, như P7b). Sao lưu chạy trước, lúc 04:00. Tránh 19–23 h.
- Lượt đầu tiên của P7b chỉ có ~1 ngày để nén (dữ liệu bắt đầu 25/10 12:59 UTC). Từ đó mỗi đêm ~1 ngày của phần P7b phủ: ~70.000 giao
  dịch, ~165.000 bút toán, ~55.000 cược, ~27.000 ván Xóc Đĩa, ~55.000 dòng `crowd_chunk`.

### 6.3 Không giao dịch dài

Mỗi lô ≤ vài giây. Không câu đếm "dry-run" nào giữ snapshot qua nhiều lô. Bản sao lưu không chạy cùng lúc với nén (khoá `.lock` của
`backup.sh` chỉ chặn deploy; lịch đặt cách nhau).

### 6.4 "Giải phóng ổ" nghĩa là gì

- `DELETE` không trả chỗ cho hệ điều hành. Autovacuum đánh dấu chỗ trống để bảng dùng lại ⇒ **DB đi ngang, tệp không co**.
- `VACUUM FULL` lấy khoá `ACCESS EXCLUSIVE` ⇒ cấm khi đang chạy.
- `pg_repack` **không có** trong ảnh `postgres:18` (`pg_available_extensions` chỉ có `pgstattuple`, `amcheck`, `pg_buffercache`,
  `pg_stat_statements` trong các tên đã hỏi) ⇒ phải dựng ảnh riêng. Không đề xuất: ổ không còn là nút thắt (§2.4).
- Chỗ được trả cho hệ điều hành chỉ đến từ build cache, journal, khe CI, capture, apt (§7).

### 6.5 Phân vùng theo thời gian — không đáng lúc này

| Bảng | Đánh giá |
|---|---|
| `ledger.transaction` | **Không thể**: `uq_transaction_idempotency_key` phải duy nhất toàn bảng; bảng phân vùng chỉ cho chỉ mục duy nhất chứa khoá phân vùng (P7B §2) |
| `ledger.entry` | xoá theo ván chứ không theo ngày, và có FK tới `transaction` ⇒ không |
| `crowd_chunk` (52 MB/ngày) | lớn nhất, nhưng P7b xoá nó trong cùng giao dịch với ván. `DROP PARTITION` tách khỏi giao dịch đó và đụng `CrowdShownAsItBet`. Lợi: bỏ được ~1,6 triệu dòng xoá mỗi tháng — autovacuum đang thừa sức |
| chat, `live_round`, các bảng ván | < 10 MB/ngày mỗi bảng; `DELETE` theo lô đủ |

Giá chuyển đổi một bảng đang sống:
- viết lại bảng (khoá dài, hoặc thủ tục chép–đổi tên — migration nhường khoá 500 ms không làm nổi);
- khoá chính phải chứa khoá phân vùng;
- FK tới bảng phân vùng.

Xem lại khi có bảng xoá > 1 triệu dòng/ngày mà autovacuum không theo kịp.

### 6.6 Autovacuum

- Hiện khoẻ: tỉ lệ dòng chết ≤ 18% (`live_bet_round` 18,2%, `card_round` 14%, `blackjack_round` 11,8%, còn lại < 6%). Tổng thời gian
  autovacuum 30 ngày ~20 phút. Tham số mặc định (`scale_factor` 0,2, `naptime` 60 s, 3 worker).
- Khi P7b xoá mỗi đêm ~3% các bảng lớn, ngưỡng 20% nghĩa là ~6 ngày mới vacuum một lần ⇒ dòng chết dồn tới 20%.
- Đề xuất `ALTER TABLE … SET (autovacuum_vacuum_scale_factor = 0.02)` cho các bảng P7b xoá hằng ngày (`ledger.entry`, `ledger.transaction`,
  `game.crowd_chunk`, `game.bet`, `game.xocdia_round`, `game.card_round_seat`, `game.round_player`). Một migration, khoá `SHARE UPDATE
  EXCLUSIVE` ngắn, không chặn DML. Đo `n_dead_tup` sau một tuần.
- Đặt `log_autovacuum_min_duration = 1s` (đang 10 phút) để thấy vacuum làm gì (§8 #10).
- **ĐÃ LÀM (bước 13, V511 — lead chọn A, 26/11):** `autovacuum_vacuum_scale_factor = 0.02` cho 9 bảng lớn trong các bảng P7b xoá mỗi
  đêm (danh sách của lead): 7 bảng trên + `game.card_round`, `game.card_seat` (có UPDATE trạng thái; `card_round`, `card_round_seat` bị
  nén theo ván — loại "cards" của P7b —, `card_seat` theo bàn đã đóng từ 28/11). Mọi bảng khác P7b xoá giữ mặc định, kể cả `game.card_table` (lead chọn).
  - Lúc deploy: vacuum đang chạy trên một trong 9 bảng làm `migrator` nhường; vacuum dài hơn 60 lần thử (~90 s) thì rollout dừng (hỏng
    an toàn) ⇒ trước khi deploy xem `pg_stat_progress_vacuum` (`VAN-HANH.md`, mục migration nhường).
  - Số nền 26/11 03:54Z (prod, chỉ đọc), tỉ lệ dòng chết: `ledger.entry` 2,1 % (6,3 triệu dòng, 1,1 GB), `ledger.transaction` 2,2 %,
    `game.bet` 6,8 %, `game.crowd_chunk` 4,0 %, `game.xocdia_round` 18,1 %, `game.round_player` 11 %, `game.card_round_seat` 3,6 %,
    `game.card_round` 18,6 %, `game.card_seat` 9,5 %. Cả 9 bảng thuộc `platform_owner` (vai chạy migration); tuổi XID ~58 triệu / ngưỡng
    chống quay vòng 200 triệu.
  - Kiểm sau 7 đêm: dòng chết / dòng sống < 5 % ở 9 bảng, `last_autovacuum` mỗi ngày (log autovacuum ≥ 1 s đã bật, bước 8).

### 6.7 Thứ tự, chạy lại, chạy thử, ghi lại

- Xoá con trước cha (như P7b: cược → vị thế → ván). Với bàn bài: `card_buy_in` → `card_seat` → `card_table`, chỉ khi mọi ván của bàn đã nén.
- Chạy lại an toàn: mỗi hàm chỉ xoá thứ quá hạn; lần sau không còn gì.
- `--dry-run` đếm thứ sẽ xoá bằng đúng điều kiện của hàm (một câu đếm riêng, cùng định nghĩa).
- Mỗi lượt ghi một dòng `report.retention_run` (họ bảng, mốc, số dòng, số lô, thời gian, ai chạy) và một dòng log JSON. P7b có
  `ledger.compaction_*` riêng.

---

## 7. Dọn ổ và bảo trì VPS

### 7.1 Build cache

- Sau mỗi deploy (cuối `deploy.sh`, sau `prune-images.sh`) và mỗi tuần một lần: `docker buildx prune -f --max-used-space 10GB`.
- Giữ 10 GB để build sau vẫn còn lớp gần nhất (`dotnet restore`, lớp nền). Dọn sạch hết thì lần build kế chậm hơn vài phút.
- Cách khác: luật GC trong `daemon.json` (`builder.gc`). Cần khởi động lại dockerd (`live-restore` giữ container sống) ⇒ không đề xuất.
- **Chủ chốt 25/11 (lead hỏi lại trực tiếp): GIỮ build cache tới hết đợt dev, chưa prune.** Van an toàn còn lại là GC mặc định của BuildKit
  (dọn khi trống < 16,76 GiB, §2.3). Ổ vì thế vẫn đứng ~77–80%; ngưỡng cảnh báo của §7.7 phải tính phần cache (ổ trừ cache), không phải
  `df` trần.

### 7.2 Ảnh

Giữ như hiện: `prune-images.sh` giữ 5 ảnh mỗi repo, mọi ảnh container còn dùng, ảnh production chạy trước deploy và ảnh trong biên bản PASS
của 10 commit gần nhất — đúng thứ `tools/vps.sh rollback` cần (`deploy/scripts/prune-images.sh:2-12`). Chỉ 0,9 GB dọn được thêm.

### 7.3 Log container

- Đã có trần ở `daemon.json` (5 × 50 MB). Khối `logging:` trong compose không cần.
- Tốc độ hiện nay:
  - postgres ~100–120 MB/ngày (50 MB mỗi 10–12 h — phần lớn là dòng "câu chậm" của Blackjack);
  - live-monitor ~240 MB/ngày (50 MB mỗi ~5 h ⇒ log chỉ giữ được ~1 ngày);
  - gamehost ~11.000 dòng/giờ.
- 🔴 **Mỗi lần deploy, Compose tạo lại worker/api/admin ⇒ log cũ mất**. Hôm đo, log trước 21:16 UTC không còn: không đếm được lỗi 24 giờ.
  - Phương án A: đổi `log-driver` sang `journald`. Log sống qua lần tạo lại, xem bằng `journalctl CONTAINER_NAME=…`, trần do journald
    quyết. Cần khởi động lại dockerd; container chỉ đổi driver khi được tạo lại.
  - Phương án B: `rollout.sh` lưu `docker logs --since 24h` của container cũ vào tệp nén trước khi tạo lại.
  - Đề xuất B (không đụng dockerd), giữ 7 ngày. **Đã làm ở B4 (12/12), xem §18.** Khác đề xuất ở hai điểm: bọc cả rollout thay
    vì sửa `rollout.sh`, và giữ 14 ngày. Ngoài ra mỗi đêm lưu thêm một lượt.
- Giảm ồn:
  - cảnh báo `Card bots: bot N no longer sits at table N` (186 lần / 2 giờ) hạ xuống Information;
  - live-monitor giảm mức log;
  - Postgres tự bớt khi sửa câu Blackjack.

### 7.4 Hệ điều hành

- journald: `/etc/systemd/journald.conf.d/size.conf` với `SystemMaxUse=500M`, `MaxRetentionSec=1month`. Rồi `systemctl restart
  systemd-journald` (không đụng container).
- `apt-get clean` (467 MB). `apt-daily` và `apt-daily-upgrade` đang bật — giữ.
- Hai cron của root ghi log không xoay: `/opt/live-monitor/resolve-domains.log` và `/opt/ae-sexy/ensure-caddy.log` (352 KB mỗi tệp) ⇒ một
  luật `logrotate` (tuần, giữ 4).
- `/tmp` 19 MB, `/var/crash` và coredump rỗng, swap dùng 737 MB / 4 GB: không cần làm gì.
- Container chụp một lần đã thoát 4–6 ngày: `sport-cap`, `c5-jp-324`, `c5-lb-77779`, `c5-jp-329` ⇒ xoá (lớp ghi < 1 MB). Giữ `hit-keeper`,
  `hit-vnc`, `b52-vnc` (đang tạm dừng có chủ đích).

### 7.5 Sao lưu — hiện KHÔNG có bản nào

- Kịch bản đã có và đã diễn tập kỹ (`docs/VAN-HANH.md` §8), nhưng chạy tay và chưa chạy lần nào trên VPS mới (từ 25/10).
- Đề xuất:
  1. **Timer hằng ngày 04:00 VN** (user `deploy`) gọi `backup.sh`. Thoát 1 vì `… holds …/.lock` (đang deploy) = chạy lại lần sau, không
     phải sự cố (`VAN-HANH` §8 đã ghi).
  2. **Giữ 3 bộ trên VPS**, không phải 14: bộ nào cũng cùng đĩa với DB. Cỡ một bộ ước 0,7–1,2 GB (dữ liệu bảng 3,4 GB, chưa tính chỉ mục,
     nén zlib) — đo thật ở lần đầu. Cần thêm biến `BACKUP_KEEP` cho `backup.sh`.
  3. **Bản ngoài VPS** — chủ chọn (§11):
     - (a) máy của chủ kéo về mỗi đêm bằng khoá SSH sẵn có: miễn phí, phụ thuộc máy đó bật;
     - (b) object storage S3, mã hoá trước khi gửi: Cloudflare R2 (10 GB đầu miễn phí, rồi ~0,015 USD/GB-tháng) hoặc Backblaze B2 (~6
       USD/TB-tháng). Cần cài `rclone` trên VPS. *Giá tham khảo tới giữa 2026 — kiểm lại trước khi chọn;*
     - (c) không — không khuyên.
  4. **Diễn tập hằng tuần** bằng `restore-drill.sh`. 🔴 Bản nháp đang trên tmpfs 2 GB, trong khi DB đã 5,1 GB: tmpfs đủ chỗ cần ~11 GB RAM
     (máy còn 9,8 GB) ⇒ phải thêm chế độ bản nháp trên đĩa (`VAN-HANH` §8 đã nêu). Cần ~12 GB đĩa trống: đủ sau khi dọn build cache.
  5. Trước **lần nén P7b đầu tiên**: một bộ sao lưu + diễn tập PASS + `compaction-drill.sh` PASS trên bản sao (`VAN-HANH` §18).

**Chủ chốt 25/11: "hiện tại cứ không cần sao lưu, dọn dẹp chủ yếu."** Không timer sao lưu, không bản ngoài VPS. Các điểm 1–5 ở trên để đó,
làm khi chủ đổi ý. Hệ quả:

- Bước "diễn tập trên bản sao" trước lần nén đầu (`VAN-HANH` §18: `restore-drill.sh` + `compaction-drill.sh`) không làm được, vì nó cần một
  bộ sao lưu. Lịch nén sẽ được bật mà chưa diễn tập trên dữ liệu thật. Đây là lệch khỏi quy trình P7b đã viết, theo quyết định của chủ.
- Rủi ro: nén là xoá không đảo được. Nếu hàm nén có lỗi chưa thấy với dữ liệu thật, không có gì để khôi phục.
- Lưới còn lại (đã có trong mã):
  - đối soát toàn phần trước lượt chạy — sổ bẩn thì từ chối, không ghi gì (`LedgerCompactor.cs:111-116`);
  - mỗi lô tự kiểm trước khi xoá: ví từng người khớp vị thế, không bút toán nào trên `coin_issuance`, xoá đúng số dòng đã đếm (`LDG08`);
  - đối soát lại sau lượt, kết quả nằm trong dòng JSON; `--dry-run` chạy được trước.
- Lượt đầu tự nhỏ: dữ liệu bắt đầu 25/10 13:00 UTC, mốc nén là đầu ngày nghiệp vụ cách 30 ngày ⇒ lượt đầu chỉ có vài giờ tới ~1 ngày ván.
  Lệnh không có cờ `--max-batches` (`INF/Ledger/Compaction/CompactionCommand.cs:30`; bản thiết kế P7B §8 có nhắc, mã không làm).
- Ghi cho lead: một bản dump một lần ngay trước lượt nén đầu (~1 GB, xoá sau 7 ngày) sẽ làm bước này đảo được với giá rất rẻ. Chủ đã chọn
  không; lead hỏi lại chủ nếu thấy cần.

**Chủ đổi ý 25/11 (lead hỏi lại trực tiếp): sao lưu MỘT lần trước lượt nén đầu.** Lead đã chạy `backup.sh`:
`platform-20261124T225254Z.dump`, 1,09 GB (khớp ước 0,7–1,2 GB ở trên), sha256 OK.
- Chưa diễn tập khôi phục: DB 5,1 GB cần tmpfs ~8 GB trên máy 15 GB. Chế độ bản nháp trên đĩa (điểm 4) vẫn là việc phải làm trước khi tin
  bản sao lưu đó.
- `compaction-drill.sh` chưa chạy (lệch `VAN-HANH` §18 theo quyết định chủ).
- Không sao lưu định kỳ, không bản ngoài VPS — như chủ chốt.

### 7.6 Container Live ngoài compose

| Container | Trạng thái | CPU / RAM | Trần RAM | `--init` | Ghi chú |
|---|---|---|---|---|---|
| `ae-sexy` | chạy 12 ngày | 69% / 1,75 GB | không | không | 18 zombie; Chrome vẽ bằng CPU như b52/hit trước 22/11 — áp cách của `ops/live-chrome-light` |
| `sxx-collector` | chạy 2 ngày | 5,6% / 553 MB | không | có | đã sửa tay 22/11 |
| `live-monitor` | chạy 6 ngày | 1,8% / 100 MB | không | không | log ~240 MB/ngày |
| `live-gost` | chạy 2 tuần | 0,6% / 14 MB | không | không | |
| `hit-keeper`, `hit-vnc`, `b52-vnc` | Created (tạm dừng, cờ `PAUSED`) | — | — | có | hồ sơ Chrome 1,3 GB |

- Nhánh `ops/live-chrome-light` (5 commit tới `8fffc34b`) **vẫn chưa gộp** `main`. Máy đang chạy bản sửa tay ⇒ repo lệch máy. Đề xuất lead gộp.
- Đặt `--memory` cho bốn container không trần, để OOM rơi vào chúng chứ không vào Postgres.

### 7.7 Một việc bảo trì định kỳ: timer hệ thống hay lệnh worker

| | systemd timer trên VPS | lệnh/dịch vụ trong worker |
|---|---|---|
| Với tới | ổ, Docker, journald, tệp sao lưu | DB qua vai trò runtime và hàm definer; `BusinessCalendar` |
| Không với tới | luật nghiệp vụ, đối soát | máy chủ: worker là ảnh chiseled, không có socket Docker |
| Hợp cho | sao lưu, buildx prune, dọn container chụp, báo cáo ổ | P7b, dọn không-tiền, báo cáo dữ liệu |

Đề xuất **chia đôi**:
- `platform-maintenance.timer` (user `deploy`, 04:00 VN, có `--dry-run`): `buildx prune` → dọn container chụp có nhãn → một dòng JSON báo cáo
  (ổ, cache, cỡ DB, kết quả lần nén gần nhất đọc từ DB) → cảnh báo nếu vượt ngưỡng. Bước sao lưu (và chép ra ngoài) đứng đầu chuỗi khi chủ
  đổi ý; chủ chốt 25/11 là chưa.
- Phần DB vẫn trong worker (P7b 04:30, dọn không-tiền ngay sau).
- journald/apt/logrotate là cấu hình một lần (root), không cần chạy định kỳ.

Ngưỡng cảnh báo (sau khi đặt trần cache):
- ổ > 70% (cảnh báo), > 85% (gấp);
- (khi có sao lưu) bản sao lưu cũ hơn 26 h;
- lần nén gần nhất không `done`;
- đối soát không sạch;
- DB tăng > 500 MB/ngày.

### 7.8 Kênh cảnh báo

Hiện không có. Hai đường (chủ chọn, §11):
- (a) trang admin "Bảo trì": dung lượng, lần dọn/nén gần nhất, cảnh báo. Kéo về — chủ phải nhìn;
- (b) bot Telegram admin (Q19, chưa có token): dùng lại `TelegramBotApi` của làn SĐT, worker gửi vào một chat admin.

Đề xuất (a) trước, (b) khi có token. **Chủ chốt 25/11: (a) trang admin "Bảo trì" trước.**

**(b) làm ngày 11/12 (B1, V556):** bot Telegram vận hành riêng + healthchecks.io — §17.

---

## 8. Soát hiệu năng — bảng việc

Bằng chứng ở mỗi dòng: số đo 25/11 (§1) và `file:dòng`. "Duyệt": **L** lead (mã, deploy) · **C** chủ (hành vi, chi phí, khởi động lại).

| # | Hiện tượng | Bằng chứng | Nguyên nhân | Cách sửa | Lợi ước | Rủi ro | Duyệt |
|---|---|---|---|---|---|---|---|
| 1 | Postgres ~2 nhân | Câu phòng Blackjack: EXPLAIN ANALYZE 615 ms, **1.188.892 buffer/lần**, `Index Scan Backward using blackjack_round_pkey … Rows Removed by Filter: 155546` × 12 phòng. `blackjack_round_pkey`: 93 triệu lần quét, **5,6 nghìn tỉ dòng trả** (81% `tup_returned` của DB). Log câu chậm 24 h: 38.327/44.168 dòng > 500 ms, tổng 21.380 s | LATERAL "ván mới nhất của phòng" (`INF/Games/Blackjack/BlackjackRoundStore.cs:313-332`): tham số `r.room` không biết lúc lập kế hoạch, `room` chỉ có một giá trị (phòng 0: 169.687 ván, phòng 1–11: 0) ⇒ planner đi ngược khoá chính, phòng rỗng thì quét hết bảng. Người lái 200 ms (`BlackjackDriver.cs:19,186`) + người kể 250 ms (`BlackjackNarrator.cs:22,217`) ⇒ ~3 lần/giây | `game.blackjack_room.latest_round_id`, ghi cùng giao dịch mở ván (`BlackjackRoundStore.Play.cs` `OpenAsync`), đọc theo khoá chính. Test PG thật: 200.000 ván phòng 0, 11 phòng rỗng, đòi `EXPLAIN (ANALYZE, BUFFERS)` < 1.000 buffer. Đột biến: trả lại LATERAL ⇒ ĐỎ | ~1,8 nhân; log Postgres −85% | thấp: đường đọc + một UPDATE trong giao dịch mở ván (không tiền) | L |
| 2 | Câu bàn Xì Dách 104 ms | EXPLAIN: 224.371 buffer, ngược `xidach_round_pkey` 69.740 dòng × 6 bàn; 803 tỉ dòng trả / 30 ngày | như #1 (`XiDachRoundStore.cs:508-523`; bàn 1: 88.187 ván, bàn khác 0–2) | `xidach_table.latest_round_id`, cùng khuôn test | 0,2–0,3 nhân | thấp | L |
| 2b | Cùng dạng ở nơi khác | `PokerTableStore.Read.cs:122` (`poker_hand` theo bàn, nay 23 dòng); `GameSwitches.cs:290-320` (`StatusSql`: một LATERAL mỗi công tắc × mỗi bảng ván; `xocdia_round … WHERE game_id = s.game_id ORDER BY id DESC` không có chỉ mục `(game_id, id)` ⇒ công tắc không phải Xóc Đĩa có thể quét 809.000 dòng) | tham số LATERAL + cột ít giá trị | đo bằng `pg_stat_statements` (#11) rồi sửa cùng khuôn; các LATERAL `WHERE game_id = $1 ORDER BY gn DESC` (tham số hằng, có chỉ mục duy nhất) không nguy hiểm | nhỏ nay, lớn dần | thấp | L |
| 3 | Đối soát nặng dần | 65,7–74,8 s mỗi lượt / 5 phút (217 kiểm tra; chậm nhất `RoundPaidEachPlayerItsOutcome` 8,6 s, `CardSittingMovesItsPlayersOwnChips` 6,7 s, `CardStackMovesOnlyAtTheTables` 5,6 s). **+68 tệp tạm, +736 MB mỗi lượt** (mẫu 22:02 UTC); 2,0 TB tệp tạm / 30 ngày. Đầu tháng 11: 43 s với 863.727 giao dịch | kiểm tra trên toàn lịch sử + `work_mem` 16 MB ⇒ hash/sort tràn đĩa; vòng lặp lồng `account → entry → transaction` (15,8 tỉ lượt dò `transaction_pkey`) | (a) bật P7b — chặn đà tăng; (b) `SET LOCAL work_mem = '128MB'` trong giao dịch đối soát (một phiên), đo tệp tạm trước/sau; (c) tách nhịp: kiểm tra "ván sống" giữ 5 phút, kiểm tra toàn lịch sử 30–60 phút (P7B Q8 đã gợi ý) | ~0,2 nhân; −200 GB/ngày ghi tạm | (c) đổi lưới an toàn tiền ⇒ thiết kế riêng, soát; (b) RAM: một phiên, trần 6 GB của Postgres | L, C (c) |
| 4 | 13,5 tỉ lượt dò `card_round_pkey`, 9,6 tỉ `player_pkey`, 6,3 tỉ `uq_card_round_seat_player` | ~5.500 lượt dò/giây | `DealLevers` đọc mỗi 2 s (`GH/Tables/DealLevers.cs:48`) `NetsSinceAsync` (`INF/Tables/CardDealLevers.cs:133-145`): mọi ghế của bot từ đầu ngày, mỗi ghế một lần dò `card_round` + `EXISTS` qua `card_round_seat` ⋈ `identity.player` ⇒ nặng dần tới nửa đêm. Bật mặc định (`loss_cap` 500000, `recovery_mode` 1 — `V094:43-45`) | đọc tăng dần: giữ (người → tổng, id ván cuối) trong bộ nhớ của `DealLevers`, chỉ đọc `round_id > id cuối`; đọc lại trọn khi qua ngày hoặc khởi động lại | ~0,1–0,3 nhân, tăng theo số bot | thấp (chỉ đọc; quyết định nhả/gỡ vẫn như cũ) | L |
| 5 | Bảng nhỏ bị đọc rất dày | quét tuần tự / 30 ngày: `aviator_bet` 378 triệu (~200/s), `poker_seat` 94 triệu, `xidach_seat` 28 triệu, `game_switch` 27,5 triệu, `jackpot_pool` 25 triệu, `live_guest_close` 18,5 triệu… ≈ 250 câu/s | trang admin Aviator để mở thăm mỗi 2 s, mỗi lần 3 truy vấn con × 60 ván (`V204:99-101`, ~90 lần quét/s mỗi tab); người kể/lái đọc 50–250 ms; `jackpot_pool` đọc riêng ở từng người kể (`QilinRoundStore.cs:130`, `SunRongRoundStore.cs:129`, `XocDiaRoundStore.cs:178`); `live_guest_close` là kiểm FK của mỗi dòng `live_guest_stake` | (a) trang admin dừng thăm khi tab ẩn (`document.visibilityState`); (b) một "máy bơm" hũ mỗi host dùng chung cho mọi người kể; (c) mở rộng `GameSwitchCache` (2 s) cho mọi người lái — kiểm `EXISTS` công tắc trong câu tiền giữ nguyên | nhỏ từng cái; đo trước bằng #11 | thấp | L |
| 6 | Bộ đệm DB bị đọc 4 triệu buffer/giây | Δ`blks_hit` 21:58→22:01 UTC = 4,06 triệu/s; #1 chiếm ~3,6 triệu/s | #1 | #1 | — | — | — |
| 7 | `live_guest_stake` xoay vòng | 19,2 triệu thêm + 19,2 triệu xoá / 30 ngày cho 300 dòng sống; 16.903 lần autovacuum | viết lại cược khách mỗi lần khoá, xoá theo ván (`LiveBetStore.Guests.cs:180-204`) | cập nhật tại chỗ, hoặc ghi một dòng JSON mỗi ván | WAL, vacuum | thấp | L |
| 8 | `xocdia_round` 0% HOT | 1,62 triệu UPDATE, 0 HOT; 26.000 ván/ngày | cột trạng thái/thời điểm nằm trong chỉ mục bán phần (`uq_xocdia_round_live`, `ix_xocdia_round_ended`) ⇒ mọi UPDATE viết lại chỉ mục | chấp nhận (đúng thiết kế); P7b giữ bảng ở 30 ngày | — | — | — |
| 9 | Tiếng ồn trong log | `Card bots: bot N no longer sits at table N` 186 / 2 h (Warning); live-monitor ~240 MB/ngày; Postgres ~110 MB/ngày | sự kiện bình thường ghi mức Warning; #1 | hạ mức; #1 | đọc log được | không | L |
| 10 | Thiếu tín hiệu chẩn đoán | `track_io_timing` off (đồng hồ 27 ns ⇒ rẻ), `log_temp_files` −1, `log_autovacuum_min_duration` 10 phút, `log_lock_waits` off, `jit` on (OLTP) | mặc định | bật `track_io_timing`, `log_temp_files = 10MB`, `log_autovacuum_min_duration = 1s`, `log_lock_waits = on`; cân nhắc `jit = off` (đo câu đối soát trước/sau). Cờ nằm ở `command:` của compose ⇒ đi cùng lần khởi động lại #11 | thấy được tệp tạm, khoá, vacuum | không | C (khởi động lại) |
| 11 | Không biết câu nào tốn bao nhiêu | không có `pg_stat_statements`; phải suy từ chỉ số chỉ mục + log câu chậm | chưa bật | `shared_preload_libraries = pg_stat_statements` (compose) + `CREATE EXTENSION` (migration V5xx). Ảnh `postgres:18` có sẵn (bản 1.12). Chi phí: thường 1–3% CPU; một lần khởi động lại Postgres vài giây — mọi host nối lại, câu tiền đang bay ra "không rõ" và gửi lại cùng khoá | đo được mọi việc trên trong vài phút | khởi động lại Postgres | C |
| 12 | Giới hạn kết nối trên giấy | mỗi tiến trình `Maximum Pool Size=40` (`deploy/compose.yml:23`); gamehost thêm bể bàn bài 4 + 2 + 1; đối soát một bể riêng 40; admin 10. Lúc đổi màu: 2 × 47 + api 40 + worker 40 + đối soát 40 + admin 10 = 224 > `platform_app` CONNECTION LIMIT 180 (`max_connections` 200). Đang dùng: 28 | trần bể chưa từng chạm | hạ trần bể đối soát (một phiên là đủ — `Maximum Pool Size=2`) | an toàn lúc tải đột biến | thấp | L |
| 13 | Container Live không trần RAM, zombie, Chrome ăn CPU | §7.6 | — | `ops/live-chrome-light`: lead tự soát và gộp. ae-sexy (69% CPU, 18 zombie): đề xuất riêng — áp `chrome-light`, `--init`, `--memory` | ~0,7 nhân (ae-sexy) | phiên đăng nhập của keeper có thể mất | L, C |
| 14 | game-probe đỏ nhầm lúc deploy (lead gặp ba lần ngày 25/11) | 435 (Roulette C5): pha "đã khoá, chờ kết quả" dài ~60 s, probe đòi ván mới trong 30 s sau khi ván đóng; 305: feed câm 180 s sau khi worker khởi động lại | ngưỡng probe chung cho mọi bàn Live, không theo nhịp từng bàn | ngưỡng probe theo nhịp từng bàn Live (và nới sau khi worker vừa khởi động lại) — **ĐÃ LÀM 26/11, chờ gộp** (lead duyệt A + B): `game-status` trả `cadence` (p95 "đóng → có kết quả", "có kết quả → ván kế" của 200 ván ở `game.live_bet_round`); ngưỡng max(30 s, 2 × p95 theo trạng thái), dưới 20 ván ⇒ 30 s; ván Live đứng khi worker < 240 s tuổi ⇒ chờ; worker không chạy / khởi động lại trong lúc nhìn ⇒ hỏng ngay; trần 300 s / 330 lần nhìn (`VAN-HANH.md`). Đo 26/11, p95 "đóng": 435 58 s, 313 71 s, 325 86 s | deploy không báo nhầm | thấp | L |

Không thấy vấn đề: cache hit 99,982%; checkpoint 8.568 theo giờ / 1 theo yêu cầu (WAL 2,8 GB/ngày, `max_wal_size` 4 GB dư); không giao dịch
treo (`pg_stat_activity`: xmin già nhất 0,16 s); không slot replication, không giao dịch chuẩn bị; 0 OOM, 0 restart ở 19 container; RAM
container dưới trần.

---

## 9. Tầng cache

- **Đo trước:**
  - DB nghẽn CPU vì #1–#4 (kế hoạch sai, quét toàn lịch sử, đọc lại từ đầu ngày), không nghẽn IO (hit 99,98%).
  - Đọc dày còn lại là ~250 câu/s trên bảng 1–2 trang (#5), mỗi câu < 1 ms.
  - Redis không sửa được #1–#4. Nó cũng là thêm một nguồn sự thật phải đối soát (`CLAUDE.md` §8; đã bỏ Redis 2026-10-25).
- **Đã có trong tiến trình** (không có `IMemoryCache` nào):
  - `GameSwitchCache` 2 s (chỉ game bài + Blackjack, `GH/Tables/GameSwitchCache.cs:18`);
  - `BotSettingsCache` 10 s; `LobbyTables` 1–2 s; `TelegramBotGate` 10 s; `BotOverviewCache` 1 phút;
  - `BootReplies` dựng sẵn (nhưng `/jackpots` vẫn đọc DB mỗi lần khởi động client, `API/ClientConfig/ClientConfigEndpoints.cs:118-156`);
  - các ảnh chụp cài đặt 2–30 s.
- **Đề xuất**, sau khi #11 cho số đo:
  - (a) `GameSwitchCache` cho mọi người lái — chỉ để quyết "có mở ván không". Kiểm công tắc **trong câu tiền** giữ nguyên, nên cache trễ 2 s
    không mở được cửa;
  - (b) một máy bơm hũ mỗi host;
  - (c) `/jackpots` của Api đọc qua bản sao 1–2 s.
- 🔴 Cache không bao giờ giữ số dư hay thứ quyết định tiền (quy tắc 12): số dư và quyết định tiền luôn đọc trong giao dịch.

---

## 10. An toàn và kiểm chứng

- **Trước lần dọn thật đầu tiên trên prod** — đề xuất ban đầu:
  - sao lưu + diễn tập khôi phục và đếm (`restore-drill.sh`, bản nháp trên đĩa);
  - `compaction-drill.sh` trên bản sao: số dư và trọn đời giống hệt, khoá gửi lại không đi tiền;
  - đối soát sạch trước và sau.
  - **Chủ chốt 25/11: không sao lưu** ⇒ chỉ còn đối soát trước/sau, `--dry-run` và các chốt trong hàm nén (§7.5). Các dọn không-tiền mới
    (§12 bước 9) vẫn chạy `--dry-run` trên prod trước lần thật đầu, và lần thật đầu chỉ một lô.
- **Test** trên PostgreSQL thật (cụm `127.0.0.1:55433`, `ConnectionStrings__PlatformTest`, `PLATFORM_REQUIRE_DATABASE=1`), đếm số bài thật
  đã chạy (tránh bẫy "0 bài = xanh").
- **Đột biến** ở các chốt mới (P7b đã có 12 của nó):
  - xoá lố cửa sổ (`<` thành `<=`, hoặc `+ 30 days`);
  - xoá ván/bàn đang mở;
  - xoá khi ngày chưa tổng hợp;
  - đụng dòng tiền ngoài P7b (hàm dọn không-tiền chạm bảng có `ledger` ⇒ đối soát đỏ);
  - bỏ `lock_timeout` / trần lô;
  - `--dry-run` ghi thật;
  - với #1: trả lại LATERAL ⇒ test buffer ĐỎ.
  - Khôi phục bằng một lần ghi tệp mới (mtime = bây giờ), build lại `--no-incremental` (`CLAUDE.md` §4).
- **Thời gian:**
  - mốc chọn ở C# từ `TimeProvider` + `BusinessCalendar`, truyền vào SQL dạng `timestamptz`;
  - sàn cứng trong SQL dùng đồng hồ DB và chỉ là lưới thứ hai;
  - không trộn hai đồng hồ trong một phép lọc. Test lùi thời gian của dòng bằng vai trò chủ (`session_replication_role = replica`), như P7b —
    không ghim giờ C# khi SQL đọc `clock_timestamp()`.

---

## 11. Câu hỏi cho chủ (kèm đề xuất)

Hỏi bằng AskUserQuestion trong phiên làn, ngày 2026-11-25.

| # | Câu hỏi | Phương án | Đề xuất | **Chủ chốt 25/11** |
|---|---|---|---|---|
| Q1 | Người chơi xem lịch sử bao lâu? | A 30 ngày · B 7 ngày (§5.4) | A | **A — 30 ngày** |
| Q2 | Admin xem chi tiết ván bao lâu? | A 30 ngày (= P7b) · B 60–90 ngày (nâng sàn P7b, DB ×2–3) | A | **A — 30 ngày** |
| Q3 | Chat Tài Xỉu, gương ván Live | A chat 7 ngày, gương Live 30 ngày · B cả hai 30 ngày · C không dọn | A | **A** |
| Q4 | Nạp/rút và kiểm toán | A giữ mãi (vài dòng/ngày) · B 1 năm · C 2 năm | A | **A — giữ mãi** |
| Q5 | Việc nhanh nào duyệt ngay (lead chạy, báo hiện vật)? | sao lưu + diễn tập rồi bật P7b · dọn build cache + trần 10 GB · journald 500 MB + `apt clean` + logrotate · xoá 3 khe CI cũ + 4 container chụp | cả bốn | trong phiên làn: **cả bốn**. Lead hỏi lại trực tiếp: **giữ build cache tới hết đợt dev**; ba việc còn lại đã chạy 25/11 |
| Q6 | Sao lưu ngoài VPS | A máy của chủ kéo về · B object storage (R2 / B2) · C không | A | trong phiên làn: "hiện tại cứ không cần sao lưu, dọn dẹp chủ yếu". Lead hỏi lại trực tiếp: **sao lưu một lần trước lượt nén đầu** (đã chạy, 1,09 GB); không định kỳ, không bản ngoài VPS (§7.5) |
| Q7 | Bật `pg_stat_statements` (khởi động lại Postgres vài giây)? | A bật, gộp vào lần deploy sửa câu Blackjack · B không | A | **A** |
| Q8 | Blackjack khi không ai ngồi | A giữ phòng 0 chạy (game-probe cần), sửa câu #1, P7b dọn ván cũ · B ngừng chạy ván khi phòng không người (sửa probe) | A | **A** |
| Q9 | Kênh cảnh báo | A trang admin "Bảo trì" trước · B bot Telegram admin ngay · C chỉ log | A | **A** |

---

## 12. Chia pha và ước lượng

Mỗi dòng: `[Bước] → verify: [hiện vật] + [đột biến]`. Thứ tự theo lợi/rủi ro. Mọi việc trên prod đi qua lead và chủ duyệt.

**Việc nhanh** — không mã sản phẩm; chủ đã duyệt ngày 25/11, lead chạy và báo hiện vật trước/sau. **Trạng thái 25/11:** bước 2, 3, 4 ĐÃ
CHẠY (bước 4 kèm một bản sao lưu, theo chủ đổi ý — §7.5); bước 1 HOÃN tới hết đợt dev (§7.1). Hiện vật: `NHAT-KY.md` `d8e2f737`.
1. Dọn build cache + đặt trần → verify: `docker system df` trước/sau, `df -h` (~38%) + đột biến: đặt trần 0 ⇒ build kế tiếp phải dựng lại
   lớp (thấy trong log build). Dòng `docker buildx prune -f --max-used-space 10GB` cuối `deploy.sh` là một thay đổi kịch bản: đi qua nhánh
   này, lead gộp.
2. journald 500 MB + `apt clean` + logrotate hai cron → verify: `journalctl --disk-usage` ≤ 500 MB, `du /var/cache/apt` + đột biến:
   `logrotate -d` cho thấy luật áp đúng hai tệp.
3. Xoá 3 khe CI cũ (`dot5`, `game-baccarat`, `game-rongho`) + 4 container chụp đã thoát → verify: `du -sh /home/deploy/ci`,
   `docker ps -a` + đột biến: không có (xoá tệp).
4. Bật P7b — **không sao lưu, không diễn tập trên bản sao** (chủ chốt 25/11, rủi ro ở §7.5): `ledger-compact --by <tên> --dry-run` → đọc JSON
   → chạy thật → bật lịch 04:30 (`LEDGER_COMPACTION_SCHEDULE_ENABLED=true` + tạo lại worker) → verify: JSON `outcome: done`, đối soát
   trước/sau `books_violations` 0, `compaction_run.finished_at`, `report.player_day` có ngày đầu, `n_tup_del` của `ledger.entry` > 0;
   đêm sau log worker có `Compaction: next scheduled run at …` + đột biến: 12 đột biến của P7b đã chạy khi xây (P7B §14.5).
- (hoãn theo chủ) Sao lưu + diễn tập trên đĩa: §7.5 điểm 1–5, làm khi chủ đổi ý.

**Mã — ngắn** (V500+, test PG thật, lead deploy):

5. Câu Blackjack / Xì Dách (#1, #2) + quét cùng dạng (#2b) → verify: test buffer < 1.000; trên prod `docker stats` Postgres < 50%, log câu chậm
   24 h < 10% hôm nay + đột biến: trả lại LATERAL ⇒ ĐỎ.
   **LIVE prod 25/11** (lead gộp `3e031d0e`; `NHAT-KY.md`):
   - V500 Blackjack, V501 Xì Dách, V502 Poker AOF (`latest_round_id` / `latest_hand_id`, đọc theo khoá chính).
   - Ngưỡng bài là 100 buffer; câu mới chạm 7 / 6 / 10, câu cũ 43.983 / 10.474 / 1.365.
   - Trên prod sau deploy: CPU Postgres 180 % → 18–21 %; câu nhìn Blackjack 55 buffer cả 12 phòng, phần tìm ván 0,25 ms.
   - Quét cùng dạng: ba chỗ trên là tất cả các LATERAL "mới nhất" có tham số nối + `ORDER BY id DESC`. Các LATERAL
     `WHERE game_id = $1 ORDER BY gn DESC` (tham số hằng, chỉ mục duy nhất) và `StatusSql` (lọc `s.game_id = $1`) không mắc.
   - **Sửa chuyển tiếp lúc deploy** (lead bắt khi soát, commit `aaaf0808`): ván host mã cũ mở sau backfill không được ghi id ⇒ driver mới
     bắt kịp lúc giành lease (khoá phòng/bàn tăng dần rồi ghi id mới nhất); câu nhìn đọc ván sống trước (chỉ mục ván sống) vì "Ván mới"
     của Xì Dách không cần lease nên có thể tới sau lần bắt kịp. Lần deploy thật đã bắt kịp 1 phòng Blackjack và 1 bàn Xì Dách.
6. `DealLevers` đọc tăng dần (#4) → verify: số net bằng cách đọc cũ trên cùng dữ liệu (test so hai cách), qua ngày đọc lại; prod: chỉ số dò
   `card_round_pkey` / phút giảm > 90% + đột biến: bỏ đọc lại khi qua ngày ⇒ test qua nửa đêm ĐỎ.
   **Chủ chọn 25/11: sửa câu tìm mốc thay vì đọc tăng dần. LIVE prod 25/11** (`fca7ed63` = `545deb42`; `NHAT-KY.md`; trên prod câu cũ
   89,7 ms / 132.863 buffer → câu mới 16,4 ms / 37.822):
   - mốc "ván đầu tiên của ngày" đọc từ chính các ván kết trong ngày (`ix_card_round_ended`, sau `OFFSET 0`), không dò khoá chính qua mọi
     ván cũ. Trên prod phần này là 113.640 / 142.774 buffer và 233 / 254 ms.
   - Bài: 374 buffer trên 200.000 ván cũ; bỏ `OFFSET 0` ⇒ 4.657, ĐỎ.
   - Phần còn lại của câu (ghế của bot trong ngày + `EXISTS` người thật) vẫn lớn dần tới nửa đêm: ~29.000 buffer lúc đo trên prod. Đọc tăng
     dần vẫn là đường sau nếu `pg_stat_statements` (bước 8) cho thấy cần.
7. Đối soát: `work_mem` của phiên + bể 2 kết nối (#3b, #12) → verify: tệp tạm mỗi lượt (bộ đếm `pg_stat_database`) giảm, thời gian lượt giảm +
   đột biến: không có (cấu hình) — đo trước/sau. **Chủ chọn 25/11: chờ bước 8 (cờ `log_temp_files`) lên prod, đo tệp tạm thật rồi mới chọn
   `work_mem`.** **Đã đo trên prod 25/11 sau bước 8; LIVE prod 25/11** (gộp main `4621701f`, deploy trong lô `6e3663d7` cùng làn SĐT;
   `NHAT-KY.md`):
   - Đo: mỗi lượt ~62 s, ~970 MB tệp tạm (68 tệp), JIT ~4,5 s; không kiểm tra nào chạy song song lớn.
   - Chọn: `SET LOCAL work_mem = '256MB'` + `SET LOCAL jit = off` trong giao dịch đối soát; bể đối soát tối đa 2 kết nối.
   - Từng câu trên prod (EXPLAIN ANALYZE):
     - "giao dịch cộng 0 theo tài sản": 480 MB tạm / 4,9 s → 0 / 3,7 s (băm 368 MB trong bộ nhớ);
     - thống kê sau nén: 3,9 s → 1,6 s khi tắt JIT.
   - Sau deploy kiểm: dòng log lượt đối soát có "with 256MB to sort or hash and JIT off"; thời gian lượt; tệp tạm mỗi lượt
     (`VAN-HANH.md` §6.1); `docker stats` Postgres.
   - **Sửa 28/12 ở repo này**: `work_mem` 16 MB và một tiến trình mỗi câu. 256 MB là số của máy chủ 6 GB; Postgres của một cổng có 512 MB và `/dev/shm` 64 MB, nối băm song song vượt chỗ
     đó khi sổ cái được ~2,7 triệu bút toán. Đo cả 245 câu trên hai cổng (chỉ đọc): không câu nào chậm hơn ở 32 MB, nhiều nhất 87 MB bộ nhớ một câu, ~385 MB tệp tạm một lượt.
8. `pg_stat_statements` + cờ log (#10, #11), gộp một lần khởi động lại → verify: `SELECT … FROM pg_stat_statements ORDER BY total_exec_time DESC`
   có dữ liệu; `SHOW track_io_timing` on. **LIVE prod 25/11** (lead gộp `13fbc8ec`, Postgres tạo lại một lần; `6523fde2`: V503 +
   `compose.yml`, `VAN-HANH.md` §6.1). Thêm `pg_stat_statements.track_utility=off` (không giữ `ALTER ROLE … PASSWORD`
   của migrator) và `log_temp_files=64MB` (không phải 10 MB: đối soát tạo ~68 tệp tạm mỗi lượt).
   - Sót của V503 (lead báo 29/11): `CREATE EXTENSION` để PUBLIC `SELECT` hai view và `EXECUTE` hàm dưới chúng ⇒ mọi vai đọc được số câu
     của cả cụm; `LiveMonitorReaderTests` đỏ trên main. **V516** thu quyền PUBLIC trên mọi view và hàm của extension, không cấp cho ai;
     migration tự từ chối nếu PUBLIC còn giữ gì. Sau `ALTER EXTENSION … UPDATE` phải chạy lại (`VAN-HANH.md` §6.1).
8b. Quét ví bàn mắc kẹt (lead gọi là "mục 3"; đường tiền) → verify: câu mới trả ĐÚNG tập (ghế ngồi, người) như văn bản cũ, ở câu trang và
   câu đếm, mọi phạm vi; bài buffer < 5.000 với 60 bot ngồi có chip + đột biến bỏ `OFFSET 0` ⇒ ĐỎ; bước 5 của lượt quét slot đếm ví mắc
   kẹt chưa trả được, không đếm ví bị ván giữ. **LIVE prod 25/11** (gộp main `21ae03c7`, deploy cùng bước 7 + 9 trong lô `6e3663d7`; `NHAT-KY.md`):
   - Đo trên prod (`pg_stat_statements` 75 phút): lượt quét 15 s một lần, ~182 ms và ~248.000 buffer mỗi câu ≈ 2,4 % một nhân.
     EXPLAIN ANALYZE một câu đếm: 153.492 buffer, 132 ms, cho 0 ví mắc kẹt.
   - Nguyên nhân: planner tưởng chỉ có ~8 ví > 0 (thật là 172; 95 % tài khoản là ký quỹ ván ở 0), nên hỏi "ván giữ" (`HeldByARound`,
     đi qua mọi ghế người đó từng được chia, ~1.100 mỗi bot) TRƯỚC điều kiện rẻ "còn ghế mở".
   - Sửa (cách B, lead duyệt): chỉ `StrandedSql`. Các điều kiện rẻ đứng sau `OFFSET 0`; "ván giữ" hỏi sau cùng, chỉ cho ví còn lại.
     `EndedSittingSql` và 4 câu tiền khác không đổi (cách A để sau, nếu cần).
   - Trên dữ liệu dựng như prod: câu cũ 35.544 buffer, câu mới ~1.100. Trên prod dự kiến ~2.000 buffer, vài ms.
   - Sau deploy kiểm: `pg_stat_statements` của câu trang và câu đếm.
8c. Đối soát R1 (`CardStackIsExplained`) + R4 (`CardTableStackHoldsItsLiveHolds`): mỗi câu đọc lần ngồi cuối của TỪNG người, không còn
   của mọi người → verify: văn bản cũ nguyên văn trong test, câu mới cho đúng các dòng (subject, detail) và số đếm trên đủ ca; bài buffer:
   câu cũ > ngưỡng, câu mới < ngưỡng trên cùng dữ liệu + đột biến lấy lần ngồi ĐẦU ⇒ R1 bỏ sót vi phạm ⇒ ĐỎ. **LIVE prod 25/11**
   (gộp main `3cba457c`, deploy trong lô `6e3663d7`; `NHAT-KY.md`):
   - Đo prod (EXPLAIN ANALYZE): R1 2,78 s / 1,74 triệu buffer, R4 1,77 s / 1,14 triệu. Hai câu cùng dựng CTE `last` = `DISTINCT ON` trên cả
     547.311 dòng `card_seat` để giữ 454 dòng (1,14 triệu buffer, ~2 s mỗi câu).
   - Lead chọn A (không migration): helper `LastSittingOf(player)` tra `ix_card_seat_player_sittings` (player_id, id DESC), viết chặn hai
     phía (`>= X AND <= X`, `ORDER BY player_id, id DESC`) để planner không đi lùi khoá chính tới ví mắc kẹt cũ (test: 101.870 dòng cho
     một lần tra nếu viết `= X`). R1: chỉ cho chủ ví bàn, một dòng mỗi người. R4: tra theo từng dòng lệch, theo
     `coalesce(a.owner_id, h.player_id)`.
   - Câu cuối trên prod (chỉ đọc): R1 0,51 s / 0,62 triệu buffer (lần tra qua chỉ mục, 454 lần); R4 24,5 ms / 8.141.
   - Phần còn lại của R1 là "tiền thắng" (đi cả lịch sử ghế đã chia): cách B (chỉ mục `card_round (table_id, held_at)`) lead để lại —
     đòn bẩy đúng là gốc: bảng ván/ghế bàn bài không ngừng phình (bước 12).
   - Kế: phân tích (chỉ đọc) P7b mở rộng cho bàn bài (bước 12), gửi lead thiết kế + số đo trước.

**Mã — dài:**

9. Dọn không-tiền: chat Tài Xỉu 7 ngày, `live_round` 30 ngày (giữ ván mới nhất + ván ta chưa xong), `lode_sheet_fetch` 30 ngày, nhật ký
   `report.retention_run` → verify: hàm từ chối mốc mới hơn hạn; dry-run = số xoá thật; ván mới nhất còn; bàn Live vẫn vẽ cầu + đột biến: `<` →
   `<=`, bỏ giữ ván mới nhất, bỏ `LIMIT`. **LIVE prod 25/11** (gộp main `f69b9593`, deploy trong lô `6e3663d7`). Lượt tay
   đầu, chủ duyệt: dry-run rồi chạy thật, xoá 452.286 dòng chat; rồi lịch 05:15 VN bật. V504, `NHAT-KY.md`; cách chạy ở `VAN-HANH.md`
   "Dọn dữ liệu không tiền":
   - Ván Dealer còn được nhắc thì ở lại: ván ta chưa nén, lần nổ, lời Sunwin, kết quả lệch, khách chờ nổ.
   - "Ván mới nhất" thành 200 ván có kết quả mới nhất mỗi game — đúng thứ cầu bàn đọc.
   - Lịch 05:15 VN, TẮT mặc định; lần đầu lead chạy tay (dry-run rồi thật).
   - `game.chat_message` trên prod chỉ có game 100 (584.470 dòng, 448.524 quá 7 ngày — lead đếm 25/11). Chỉ `TaiXiuChatStore` ghi bảng
     này (`TaiXiuChatStore.cs:12`, `game_id` là tham số), nên hạn 7 ngày áp cho mọi game ghi vào nó. Xóc Đĩa và Lô Đề KHÔNG dùng bảng
     này: Xóc Đĩa có bảng riêng `game.xocdia_chat` (`V025_xocdia_chat.sql:6`; prod 2 dòng — chưa cần dọn); chat Lô Đề nằm trong bộ nhớ
     host + `BotChatTails` (`LoDeChatRoom.cs:22`).
10. Chép "lần nổ" của Mini Slot / cc30 / Bắn Cá sang bảng giữ mãi trước khi P7b xoá (§5.5) → verify: lịch sử hũ trước/sau nén giống hệt +
    đột biến: nén không chép ⇒ test ĐỎ. **LIVE prod 26/11 (V509; gộp `0f6ef0ea`, áp 04:12 VN)** (`NHAT-KY.md`):
    - Đo prod 25/11 (chỉ đọc): chưa lô nén nào thuộc loại 15/25/30 ⇒ chưa mất lần nổ nào (slot từ 03/11, cc30 từ 06/11, Bắn Cá từ 07/11
      — đều sau mốc 25/10); 49 lần nổ (slot 13, cc30 33, Bắn Cá 3). Lượt 04:30 đầu tiên chạm lần nổ: slot 06/12, Bắn Cá 09/12, cc30
      13/12 ⇒ phải LIVE trước 05/12 21:30Z. Không cần khôi phục từ sao lưu.
    - Lead chọn A: V509 định nghĩa lại `ledger.compact_rounds` (bản V357 nguyên văn + khối "pops kept"), không backfill trong migration.
    - Soát vòng 1: một lô đang chạy lúc V509 commit vẫn chạy thân hàm cũ tới hết ⇒ xoá lần nổ không chép. Vá: câu đầu V509 lấy khoá tư
      vấn của bộ nén (`COMPACT1`); có lượt nén thì V509 nhường. ⇒ **Deploy V509 ngoài 04:30–05:00 giờ VN và khi không có
      `ledger-compact` nào chạy** (ngân sách nhường của migrator ~90 s; cách tìm phiên giữ khoá: `VAN-HANH.md` §18).
    - Sau deploy (lead kiểm): lượt 06/12 ⇒ `game.slot_pop_kept` có 3 dòng (199/202/219), popup giống hôm trước.
11. Sửa "trọn đời" Chắn / Cờ Úp đọc `player_lifetime`; chữ "quá 30 ngày" cho 1007 và trang admin; giới hạn ô chọn ngày admin về 30 → verify:
    số trọn đời trước/sau nén bằng nhau + đột biến: đọc dòng thô ⇒ ĐỎ. Chữ người chơi thấy ⇒ chủ duyệt. **ĐÃ LÀM 26/11 (V510), chờ lead
    gộp** (`NHAT-KY.md`). Lead chốt 26/11:
    - 11.1 (A): `chanNet`/`chanRounds`, `coupNet`/`coupRounds` đọc `report.player_lifetime` theo game. Tỉ lệ thắng Cờ Úp trên các ván
      còn dòng thô (30 ngày): `coupRounds30`, chữ "thắng X% (30 ngày)" (§5.5).
    - 11.2: một luật `AdminDays` cho mọi trang khoảng ngày đọc dòng thô: −30 nhận, −31 trả 400, "hôm nay" qua `BusinessCalendar` +
      `TimeProvider`; trang đọc tổng hợp giữ nguyên tầm (§5.5).
    - 11.3: chủ chốt **"30 ngày người chơi coi như mất, không cần hiện"** — không vá client, không thêm chữ nào, không thêm ô mới vào khung 1007.
    - 11.4 (mở một ván đã nén ghi "đã quá 30 ngày", chỉ admin thấy): không làm ở bước này; lead ghi vào hàng việc, chủ hỏi thì làm sau.
    - Không có hạn chót: V510 đọc `player_day` (giữ mãi), nên lên prod lúc nào cũng ra đúng số, kể cả sau khi P7b đã nén ván Chắn / Cờ Úp.
12. **P7b mở rộng**: bài ví bàn (RK 9, 10, ghế + `card_buy_in`, bàn đã đóng), Poker AOF (RK 27, 31) → thiết kế riêng như `THIET-KE-P7B.md`
    (cân lô, kiểm theo người chơi, bia mộ), một vòng soát đối kháng, diễn tập + đột biến tiền (~10). **CHỦ DUYỆT 25/11**
    (`THIET-KE-P7B-BAN-BAI.md` §12): đơn vị = bàn đã đóng quá 30 ngày, giữ bàn còn lần ngồi cuối của ai đó; gồm cả ghế/bàn đã đóng của mô
    hình giữ; Poker AOF để sau (23 ván). Hai phần theo thứ tự: **(a)** ván ví bàn vào `report.player_day` (V505, bổ sung từng ngày ở
    worker, không kết lại trong migration) — LIVE prod 25/11 (31 ngày, 28.127 dòng, đối soát sạch); **(b)** nén bàn (V506: trọn bàn đã đóng,
    quy tắc 15 phút cho lần ngồi sau, lô trượt kiểm ⇒ từ chối cả lô, họ bàn chạy cuối và trượt không chặn họ khác; V507/V508: hai chỉ mục
    `table_id` dựng CONCURRENTLY — hai migration ngoài giao dịch đầu tiên — và phanh khi chúng chưa sẵn sàng) — LIVE prod
    25/11 (gộp main `f688e969`; hai chỉ mục valid + ready). Lượt đầu, chủ duyệt: sao lưu → dry-run → chạy thật, 1 bàn, đối soát sạch;
    lịch 04:30 nén tiếp từ đêm 28/11 (`NHAT-KY.md`).
13. Autovacuum theo bảng (§6.6) sau 1–2 tuần nén → verify: `n_dead_tup` / `n_live_tup` < 5%. **ĐÃ LÀM 26/11 (V511), chờ lead gộp** — lead
    chọn A (làm ngay, không đợi đo lại), 9 bảng (§6.6); bài `AutovacuumSettingsTests` đòi đúng 9 bảng có cài đặt autovacuum riêng
    (`NHAT-KY.md`). Kiểm sau 7 đêm như §6.6.
14. Bảo trì định kỳ (timer 04:00 VN: `buildx prune`, dọn container chụp có nhãn, báo cáo một dòng JSON + ngưỡng; chưa có sao lưu theo
    quyết định của chủ) và cập nhật `docs/VAN-HANH.md` (lịch, cách tắt, chạy tay, đọc báo cáo) → verify: `--dry-run` in đúng việc sẽ làm; giả
    ổ 90% (biến môi trường của kịch bản) ⇒ cảnh báo kêu.
    - **ĐÃ LÀM (26/11, lead duyệt cách A):** cron của user `deploy` 21:00 UTC (lead cài lúc deploy, sau khi xin chủ) thay cho timer;
      không `buildx prune` (chủ giữ cache, 25/11). `deploy/scripts/maintenance.sh` đo ổ + `docker system df`, xoá container đã thoát có
      nhãn `platform.scratch=1` quá 7 ngày, rồi đưa báo cáo qua stdin cho lệnh worker `host-report` — script không nối DB, không đọc
      mật khẩu; worker ghi `report.host_check` (V512) bằng vai runtime qua hàm của vai NOLOGIN `host_reporter`. Ngưỡng ổ (trừ phần build
      cache BuildKit lấy lại được) nằm ở `MaintenanceVerdict`, dùng chung với bước 15. "Giả ổ 90 %" làm bằng `df` đóng thế trong bài, không
      bằng biến môi trường của script; lời cảnh báo do C# tính, bài C# đòi nó (`NHAT-KY.md`).
15. Trang admin "Bảo trì" — kênh cảnh báo chủ chọn (Q9): dung lượng, lần nén/dọn gần nhất, ngưỡng → verify: e2e trang thật đọc đúng số của
    báo cáo + đột biến: báo cáo cũ hơn 26 h ⇒ trang báo đỏ.
    - **ĐÃ LÀM (26/11):** `GET /api/admin/maintenance` (`MaintenanceAdmin`, đọc bằng `backoffice_app`; V513 cấp SELECT hai nhật ký lượt
      chạy) + `Maintenance.tsx` (mẫu Sun Rồng bản 2). Ngưỡng của §7.7 ở `MaintenanceVerdict.OfPage`, thêm: ổ thật > 90 % (BuildKit chỉ
      dọn cache quanh lần build), nén kẹt sau 1 h, lượt dọn hỏng hay im 26 h; lượt chạy thử không được xét. **Chưa phủ** điều "lần nén gần
      nhất không `done`" của §7.7: lượt nén xong một phần (`DonePartly`) chỉ có trong log — muốn trang thấy thì `ledger.compaction_run`
      phải ghi kết quả của lượt (đụng P7b: đề xuất riêng). e2e trang thật cục bộ đọc đúng số của báo cáo do `host-report` thật ghi; báo cáo
      dời về 27 h ⇒ trang đỏ (`NHAT-KY.md`).

Ước lượng thô:
- việc nhanh 1–4: nửa ngày tới 1 ngày, kể cả chờ lead;
- 5–8: 1–2 ngày;
- 9–11: 2–3 ngày;
- 12: 3–4 ngày (đường tiền);
- 13–15: 2 ngày.

---

## 13. Đối soát: vế "đã trả" lật kế hoạch (RoundPaid và 17 kiểm tra cùng hình, 26/11)

Ngoài §12. Không migration, không chỉ mục: mỗi kiểm tra đã lật được rào cho planner. Lead duyệt 26/11: Tài Xỉu trước (§13.1, bản `+ 0`);
sau đó gộp `CardSittingPaysBackItsChips` (đã vượt 1 s) vào làn, commit riêng (§13.2). 16 kiểm tra cùng hình còn lại để nguyên và được theo
dõi (§13.3).

### 13.1 Tài Xỉu — `RoundPaidEachPlayerItsOutcome`

- **Số đo prod 26/11 (chỉ đọc):**
  - `pg_stat_statements` (từ 25/11 03:18Z): 368 lượt, trung bình 8.452 ms (7,4–12,9 s), 13,77 triệu buffer hit + 51 nghìn đọc mỗi lượt,
    không tệp tạm;
  - log worker: 9,0–9,3 s lúc 08:58–09:08Z, 8.382 ms lúc 10:51Z — kiểm tra chậm nhất của lượt 61–63 s (219 kiểm tra).
- **Việc thật nó cần:** 39.948 giao dịch settle/void (một mỗi ván), 139.900 bút toán (~3,5 mỗi giao dịch), 60.004 trên ví chính.
- **Nguyên nhân (EXPLAIN trên prod):** planner bắt đầu từ `ledger.account kind = 1` (468 ví chính), đọc MỌI bút toán của các ví đó (mọi
  game, cả lịch sử còn lại — phần lớn là cược của đám đông), dò `transaction_pkey` từng bút toán, sau cùng mới lọc ra Tài Xỉu. Hai ước
  lượng sai:
  1. settle/void của Tài Xỉu ước 238.706, thật 39.948: reference kind 2 còn giữ ~42 giao dịch cược mỗi ván, và planner nhân hai điều kiện
     lọc như thể chúng độc lập;
  2. bút toán mỗi ví chính ước ~600, thật hàng nghìn.
- **Các bản đã đo trên prod** (`EXPLAIN (ANALYZE, BUFFERS)`, chỉ đọc, ≤ 5 s, `work_mem` 256 MB, JIT tắt):

  | Bản | Thời gian | Buffer | Ghi chú |
  |---|---|---|---|
  | trước | 8.452 ms (trung bình) | 13,8 triệu | |
  | C2: bút toán qua `LATERAL … OFFSET 0` (plan gửi lead) | 866 ms | 273 nghìn | dữ liệu test ×10: planner chuyển sang `ix_transaction_reference`, buffer ×1,7 |
  | C1: `LATERAL` theo từng ván | 1.012 ms | 1,13 triệu | mỗi ván lọc bỏ 42 giao dịch cược |
  | **`t.reference_kind + 0 = 2`** (đã chọn) | 420 ms | 275 nghìn | |
  | `+ 0` và tài khoản thành tập `OFFSET 0` | 360 ms | 274 nghìn | không hơn gì trên prod |
  | `+ 0` và C2 | 718 ms | 394 nghìn | dò `account_pkey` từng bút toán |

- **Cách sửa:** `t.reference_kind + 0 = 2`. Với một biểu thức, planner không dùng được `ix_transaction_reference` (dưới kind 2 có ~1,7 triệu
  dòng, gần hết là cược), cũng không có thống kê để ước sai. Nó coi các settle là ít và bắt đầu từ chúng: một lượt đọc `ledger.transaction`,
  rồi bút toán của từng giao dịch qua `uq_entry_transaction_account`. Kết quả vẫn đúng các dòng cũ. Chú thích ngay cạnh `+ 0` nói nó là rào,
  không được "dọn" thành `= 2` (`LedgerReconciler.RoundPaidSql`).
- **Còn lại:** câu mới vẫn đọc một lượt MỌI giao dịch (prod ~50 nghìn trang). Lượt đó lớn theo sổ cái — P7b nén ván sau 30 ngày, nhưng vài
  loại không bao giờ nén (vd. chuyển két, reference kind 8) — không lớn theo bút toán trên ví chính.
- **Bài** (`RoundPaidCheckTests`, PG thật, vai runtime). Kế hoạch chạy dưới `ExplainedPlan.ReconcilerSettings`: `work_mem`, JIT và số tiến trình
  như lượt đối soát, `random_page_cost` 1,1 và `effective_cache_size` 4 GB như prod (`deploy/compose.yml`) — `SET LOCAL`, cụm test không đổi.
  - *tương đương:* câu cũ nguyên văn tại `ea587dd3` (`RoundPaidBeforeTheFence`) và câu mới trả CÙNG 7 dòng — khác rỗng, mỗi dòng biết trước:
    settle trả thiếu · trả thừa · void hoàn thiếu · hoàn thừa · trả nhầm người (hai vị thế đổi chỗ) · vừa trả vừa hoàn · trả vào két thay ví
    chính. Hai ván sạch không hiện;
  - *kế hoạch:* 200 ví chính, 2.000 ván (10 cược + 1 settle mỗi ván), 10.000 tài khoản khác với settle của game khác (kind 21 — để ước lượng
    settle vượt như prod: 8.337 so với 2.000 thật), id theo thời gian, bút toán ghi theo thứ tự giao dịch; rồi game khác ghi lên chính các
    ví chính 40.000 → 400.000 bút toán. Bài đòi:
    1. câu cũ ở 1× đi ĐÚNG đường của prod (`uq_account_owner` → `uq_entry_account_seq` → `transaction_pkey`, dò ≥ mọi bút toán trên ví
       chính) và đọc ≥ mọi bút toán đó (62.000) — không thì đỏ với lời "the data no longer reproduces production";
    2. ở 10× câu cũ đọc bút toán tăng ≥ 4× (đo: 62.000 → 422.000, ×6,8);
    3. buffer câu cũ ≥ 4 lần câu mới ở cả hai cỡ (đo: 231 nghìn so với 20,6 nghìn; 368 nghìn so với 8,6 nghìn);
    4. câu mới đọc ≤ 4.000 bút toán (đúng bút toán settle của các ván) ở cả hai cỡ; buffer 10× ≤ 1,25 × 1× (đo: 20,6 → 8,6 nghìn); mọi
       Aggregate/Materialize chạy đúng 1 lần — `+ 0` làm ước lượng vế đã trả sụp còn ~1 dòng, và một nested loop quét lại nó cho từng vị
       thế (bậc hai) thì không thêm buffer nào.

    Bỏ `+ 0` ⇒ câu mới là câu cũ ⇒ 3 và 4 đỏ. Bản đầu của bài (bút toán ghi theo tài khoản, `random_page_cost` mặc định 4) làm câu cũ lật
    theo đường khác prod; soát đối kháng bắt được, lead duyệt đổi điều bài đòi ngày 26/11 (bỏ "buffer câu cũ ×4 ở 10×": với dữ liệu giống
    prod, ở 10× bảng transaction còn nhỏ nên planner hash nó thay vì dò, buffer chỉ ×1,7 trong khi bút toán đọc ×6,8).
- **Sau deploy (lead):** `pg_stat_statements` của câu mới trung bình < 1,5 s; dòng `Reconciliation timing: RoundPaidEachPlayerItsOutcome took
  … ms` < 1,5 s; đối soát vẫn sạch.

### 13.2 Bàn bài — `CardSittingPaysBackItsChips` (R3)

- **Số đo prod 26/11:** cả kiểm tra (dòng timing của worker) 3.546 ms (09:08Z), 8.436 ms (10:51Z), 8.670 ms (một lượt sau đó). Đo riêng từng vế (`EXPLAIN (ANALYZE, BUFFERS)`, chỉ đọc, ≤ 5 s):
  - vế `transfers` như hiện nay: bị huỷ ở 5 s. Kế hoạch lật y Tài Xỉu: đi từ 454 ví bàn (`kind = 3`), mọi bút toán của chúng, dò
    `transaction_pkey` từng bút toán;
  - vế `transfers` với `t.reference_kind + 0 = 10`: 801 ms, 2,0 triệu buffer (487.500 giao dịch buy-in/cash-out — toàn bộ reference kind 10
    — mỗi cái 2 bút toán);
  - vế `rounds` (kèm CTE `sitting`): 1.159 ms, 4,75 triệu buffer. Phần lớn ở `card_seat` qua `ix_card_seat_table`: mỗi ván quét mọi lần ngồi
    của bàn rồi lọc theo giờ, ~31 dòng bị bỏ mỗi lần dò.
- **Đo trên dữ liệu test** (cả câu R3; buffer / bút toán đọc). Bản đầu của bài: bút toán ghi theo tài khoản, `random_page_cost` mặc định 4.
  Bản giống prod: id theo thời gian, bút toán ghi theo giao dịch, chi phí planner của prod (§13.1):

  | Bản | bản đầu, 1× | bản đầu, 10× | giống prod, 1× | giống prod, 10× |
  |---|---|---|---|---|
  | trước | 145 nghìn / 86.200 | 5,6 nghìn / 448.000 (hash join + seq scan) | 192 nghìn / 48.000 (đường của prod) | 372 nghìn / 408.000 |
  | α: `+ 0` | 88 nghìn / 16.000 | 53 nghìn / 448.000 (seq scan cả `entry`) | 84 nghìn / 16.000 | 36 nghìn / 16.000 |
  | **β: `LATERAL … OFFSET 0`** | 49 nghìn / 16.000 | 48 nghìn / 16.000 | 36,3 nghìn / 16.000 | 36,3 nghìn / 16.000 |

  Trên dữ liệu giống prod α cũng chỉ đọc bút toán của mình. Chỗ khác là α để planner chọn — dữ liệu bản đầu cho thấy nó có thể seq scan cả
  `entry` — còn β thì không.

- **Prod, vế `transfers`** (`EXPLAIN (ANALYZE, BUFFERS)`, chỉ đọc, ≤ 5 s): như hiện nay ≥ 5 s (bị huỷ) · α 801 ms, 2,0 triệu buffer (dò bút
  toán trong 3 tiến trình song song) · **β 1.800 ms, 2,44 triệu** · β và `+ 0` 1.737 ms, 2,0 triệu. β dò trong một tiến trình: subquery
  `LATERAL` nhận `t.id` làm tham số của vòng lặp ngoài, mà tham số đó không đưa được vào tiến trình song song — giao dịch được gom về rồi mới
  dò bút toán từng cái (không phải do `OFFSET 0`: `OFFSET 0` chỉ giữ subquery khỏi bị làm phẳng).
- **Quyết (lead 26/11): β** — bút toán của từng giao dịch buy-in/cash-out, qua `CROSS JOIN LATERAL (… WHERE en.transaction_id = t.id OFFSET 0)`;
  không `+ 0`. Lý do:
  - đối soát chạy 5 phút một lần: 1,8 s hay 0,8 s không đáng kể (cả lượt ~54 s);
  - α vẫn để planner tự chọn theo ước lượng — gốc của chính lỗi này: có thể sang seq scan `entry` (dữ liệu bản đầu), và bài không chứng
    minh được nó luôn chỉ đọc bút toán của mình;
  - β khoá cứng đường đọc: số bút toán đọc tỉ lệ số giao dịch reference kind 10. P7b giữ chúng ở khoảng 30 ngày bàn đã đóng, cộng những
    bàn nó phải giữ nguyên (còn lần ngồi cuối của một người, bàn có báo cáo); khối lượng nén bàn thật từ đêm 28/11.
- **Vì sao hai kiểm tra dùng hai cách:** dưới reference kind 10 (`CardSeat`) chỉ có buy-in và cash-out — đường chỉ mục `ix_transaction_reference`
  đọc đúng những giao dịch cần, chỗ phải rào là cách đọc bút toán. Dưới reference kind 2 (Tài Xỉu) có mọi giao dịch cược (~42 mỗi ván) —
  đường chỉ mục đó đọc ~1,7 triệu dòng, nên ở Tài Xỉu rào là `+ 0`, và ở đó `LATERAL` không mang tải (§13.1).
- **Bài** (`CardSittingPaidBackCheckTests`, PG thật, vai runtime; kế hoạch dưới `ExplainedPlan.ReconcilerSettings` như §13.1):
  - *tương đương:* câu cũ nguyên văn tại `ea587dd3` (`CardSittingPaidBackBeforeTheFence`, kiểm bằng dựng lại từ `git show`) và câu mới trả
    CÙNG 4 dòng — vi phạm R3 thật qua store thật: cash-out trả thiếu một xu · trả thừa một xu · cash-out trả bằng chip của người khác (bút
    toán ví bàn nằm trên ví bàn của người kia) · lần ngồi kết mà không cash-out. Ba lần ngồi sạch không hiện;
  - *kế hoạch:* 100 bàn, 4.000 lần ngồi đã kết (buy-in + cash-out), 200 ví bàn + ví chính, 10.000 tài khoản khác với settle của game khác, id
    gần theo thời gian (buy-in và cash-out của một lần ngồi đứng cạnh nhau — trên prod có ván xen giữa, nên buffer câu mới ở đây ít hơn prod;
    không điều nào dựa vào đó), bút toán ghi theo giao dịch; rồi settle ván trên ví bàn 40.000 → 400.000 bút toán. Bốn điều như §13.1: câu cũ ở 1× đi
    đường của prod và đọc mọi bút toán ví bàn (48.000); ở 10× đọc ×8,5 (408.000); buffer câu cũ ≥ 4 lần câu mới (192 nghìn so với 36,3
    nghìn; 372 nghìn so với 36,3 nghìn); câu mới đọc ≤ 16.000 bút toán ở cả hai cỡ, buffer phẳng, mọi Aggregate/Materialize chạy 1 lần.
    Bỏ `LATERAL` ⇒ câu mới là câu cũ ⇒ đỏ.
- **Sau deploy β (lead, 26/11, 4 lượt):** 4.846 / 4.097 / 4.012 / 4.016 ms; `pg_stat_statements` trung bình 4.241 ms — cao hơn ước 2,5–3,5 s
  và chạm ngưỡng 4 s lead đặt ⇒ làn đo phần chênh (dưới).
- **Vế `rounds` — phần chênh ~1 s (đo prod 26/11, chỉ đọc, thiết lập của lượt đối soát):**
  - cả câu (TIMING OFF) 4.183 ms, 8,17 triệu buffer: transfers ~1,8 s (đo riêng 1.622 ms, cache ấm; trong cả câu thêm ~0,2 s đọc đĩa) +
    rounds ~2,1 s (đo riêng 1.047 ms);
  - vì sao: trong cả câu CTE `sitting` được dùng hai lần (rounds và money), nên bị **materialize** — tính một lần, lập kế hoạch theo ước
    lượng. `card_game` (7 dòng) chưa từng được VACUUM hay ANALYZE (`reltuples` −1: planner coi như 10 trang, ~2.550 game, 1/200 khớp ⇒ ước
    13 game ví bàn) ⇒ ước 2.944 lần ngồi đã kết, thật 246.075. Planner đi từ TỪNG lần ngồi: 246.075 lần dò `card_round` theo bàn
    (`ix_card_round_table`), mỗi lần đọc ~16 ván rồi bỏ 15 — 4,23 triệu buffer, một tiến trình (CTE Scan không song song). Vế rounds
    ~2,1 s là tính theo hiệu (cả câu chạy TIMING OFF);
  - lần VACUUM đầu của `card_game` (chống wraparound, sẽ đến) đặt `reltuples` = 7 ⇒ ước lượng đổi, kế hoạch có thể đổi. Rào vẫn đúng: mỗi
    chỗ dùng tự lập kế hoạch;
  - đo riêng (CTE dùng một lần ⇒ được inline): planner đi từ 33.570 bàn ví bàn, có worker song song;
  - chỉ mục `card_seat` (phương án (a) cũ) KHÔNG giúp: kế hoạch của cả câu dò `card_round`, không dò `card_seat`.
- **Quyết (lead 27/11): `sitting AS NOT MATERIALIZED`** — chỉ đổi câu, không DDL. Prod cùng thiết lập: **2.882 ms** (từ 4.183 ms), vế rounds
  đi như khi đo riêng. Giá: phép nối lần ngồi chạy cho từng chỗ dùng (~290 nghìn buffer trên prod). Vẫn > 1 s (mốc §13.3): vế transfers 1,6–1,8 s là giá đã
  chọn (β).
- **Bài vế rounds** (`CardSittingPaidBackCheckTests`):
  - *tương đương:* câu trước khi inline, nguyên văn tại `5fd4814f` (`CardSittingPaidBackBeforeInlining`, kể cả hai dòng chú thích SQL, kiểm
    bằng dựng lại từ `git show`), câu trước rào (`ea587dd3`) và câu mới trả CÙNG 4 dòng vi phạm ở trên. Thêm hai lần ngồi vế rounds phải
    để ngoài: Hal kết không cash-out khi một ván của anh còn đang chơi (`live`); Jon kết không cash-out, ván của anh kết SAU khi anh rời —
    vừa xong, còn trong ân hạn (`ended`). Bỏ lọc `live`, hay bỏ `ended` khỏi `greatest` ⇒ bài đỏ;
  - *kế hoạch:* bàn bài của prod ở 1/10 — 3.400 bàn ví bàn (700 bàn bận: 17 phiên × 2 lần ngồi, mỗi lần ngồi một khoảng giờ riêng, 16 ván),
    15.000 bàn mô hình giữ cùng lần ngồi và ván của chúng; `card_game` để nguyên như prod (chưa ANALYZE; bài đòi điều đó). Câu cũ: có CTE
    Scan, dò `card_round` 24.600 lần — đúng mỗi lần ngồi một lần —, đọc 380.800 ván, 508 nghìn buffer (không thì đỏ "the data no longer
    reproduces production"). Câu mới: không CTE Scan, dò `card_round` 3.400 lần — mỗi bàn một lần —, đọc 11.200 ván, 137 nghìn buffer. (Số
    ván đọc theo EXPLAIN là trung bình mỗi vòng đã làm tròn — ~391 nghìn và ~11.186 —, nên giới hạn của bài chừa một phần trăm dòng mỗi
    vòng);
  - bỏ `NOT MATERIALIZED`, hay đổi thành `MATERIALIZED` ⇒ câu mới là câu cũ ⇒ bài đỏ ở cả ba điều.
- **Sau deploy (lead):** cả kiểm tra ~3 s. Rào còn chạy ⇔ `EXPLAIN` của câu: vế transfers không có `transaction_pkey` dò từng bút toán;
  vế rounds không có `CTE Scan on sitting` và không dò `card_round` theo từng lần ngồi. `pg_stat_statements` (queryid mới: `query LIKE
  '%WITH sitting AS NOT MATERIALIZED%'`) trung bình < 3,5 s; đối soát vẫn sạch.
- **Rào thứ ba (15/12): bàn ví bàn lọc bằng mảng game, `+ 0`.** Bài kế hoạch vế transfers
  (`The_check_reads_the_sittings_own_entries_however_many_the_rounds_post_to_the_stacks`) đỏ điều 4 trên main. Nguyên nhân là V607 thêm
  game ví bàn thứ sáu vào `card_game` (Xì Tố 2007). Bài này ANALYZE `card_game` và không có ván nào, nên vế rounds đi từ `card_game` ×
  `card_round`: một Materialize chạy mỗi game một lần (6 lần; 26 lần nếu thêm 20 game nữa).
  - *Kiểm nguyên nhân:* build ở `f6c610fc` (đã có V604, 14 dòng) xanh; ở `b12dc93b` (V607, 15 dòng) đỏ. Trên main, xoá dòng 2007 trong DB
    của bài ⇒ xanh.
  - *Sửa:* `t.game_id + 0 = ANY (ARRAY(SELECT game_id FROM game.card_game WHERE money_model = 2))`, hai rào:
    - mảng tính một lần (InitPlan), nên `card_game` ra khỏi cây nối;
    - `+ 0` để planner không dùng thống kê `card_table.game_id`. Có thống kê đó, planner ước phần lớn bàn là bàn ví bàn và đọc mọi ván
      (bài vế rounds: 41.200 ván thay vì 11.200).
    - Có cả hai rào, ước lượng cố định và nhỏ, như `card_game` chưa ANALYZE trên prod đang cho. Bài vế rounds ra đúng số cũ: dò
      `card_round` 3.400 lần, đọc 11.186 ván, 137 nghìn buffer.
    - `MATERIALIZED` (CTE riêng cho game ví bàn) không dùng được: bài vế rounds cấm mọi CTE Scan.
  - *Bài:* thêm điều 5 vào bài vế transfers: thêm 40 game (nửa là ví bàn), ANALYZE, kế hoạch phải như cũ (mọi Aggregate/Materialize chạy
    1 lần, buffer không tăng quá 2). Câu mới: 32.446 buffer với 13, 15, 25 hay 55 dòng `card_game`.
  - *Đột biến:* câu cũ ⇒ điều 4 và 5 đỏ (Materialize 6 lần, rồi 26 lần) · bỏ `+ 0` ⇒ bài vế rounds đỏ điều 3 (41.200 ván) · thay mảng bằng
    subquery tương quan theo từng bàn ⇒ cũng đỏ điều 3.
  - *Prod:* `card_game` chưa ANALYZE nên câu cũ không lật kế hoạch trên prod. Câu mới đổi ước lượng của prod sang mức cố định: kiểm sau
    deploy như mục trên (pg_stat_statements, queryid mới), và `EXPLAIN` không có vế rounds dò `card_round` theo từng lần ngồi.

### 13.3 Mười tám câu cùng vế "đã trả" — theo dõi

Cùng hình: `… JOIN ledger.account AS a … WHERE t.reference_kind = <kind> … GROUP BY t.reference_id, a.owner_id`. Cùng nguy cơ: khi một game
lớn lên, planner có thể lật sang bắt đầu từ tài khoản như Tài Xỉu. Thời gian: lượt đối soát 10:51Z ngày 26/11.

| Kiểm tra (tên trong dòng timing) | Câu (`LedgerReconciler.*`) | Reference kind | Thời gian | Trạng thái |
|---|---|---|---|---|
| `RoundPaidEachPlayerItsOutcome` | `RoundPaidSql` | `GameRound` (2) | 8.382 ms | **đã sửa** (§13.1) |
| `CardSittingPaysBackItsChips` | `CardSittingPaidBackSql` | `CardSeat` (10) | 8.436 ms | **đã sửa** vế transfers (`LATERAL`) và vế rounds (`NOT MATERIALIZED`, §13.2); còn ~2,9 s > 1 s: vế transfers β là giá đã chọn |
| `LivestreamRoundPaidEachPlayerItsReturn` | `LivestreamRoundPaidSql` | `LiveRound` | 45 ms | theo dõi |
| `QilinRoundPaidEachPlayerItsReturn` | `QilinRoundPaidSql` | `QilinRound` | 7 ms | theo dõi |
| `AviatorRoundPaidEachPlayerItsBets` | `AviatorRoundPaidSql` | `AviatorRound` | 2 ms | theo dõi |
| `SicboRoundPaidEachPlayerItsReturn` | `SicboRoundPaidSql` | `SicboRound` | 2 ms | theo dõi |
| `BaccaratRoundPaidEachPlayerItsReturn` | `BaccaratRoundPaidSql` | `BaccaratRound` | 1 ms | theo dõi |
| `BauCuaRoundPaidEachPlayerItsReturn` | `BauCuaRoundPaidSql` | `BauCuaRound` | 1 ms | theo dõi |
| `ChanRoundPaidEachSeatItsNet` | `ChanRoundPaidSql` | `ChanRound` | 1 ms | theo dõi |
| `LoDeDrawPaidEachBuyerItsReturn` | `LoDeDrawPaidSql` | `LoDeDraw` | 1 ms | theo dõi |
| `RongHoRoundPaidEachPlayerItsReturn` | `RongHoRoundPaidSql` | `RongHoRound` | 1 ms | theo dõi |
| `RouletteRoundPaidEachPlayerItsReturn` | `RouletteRoundPaidSql` | `RouletteRound` | 1 ms | theo dõi |
| `SunRongRoundPaidEachPlayerItsReturn` | `SunRongRoundPaidSql` | `SunRongRound` | 1 ms | theo dõi |
| `XengRoundPaidEachPlayerItsReturn` | `XengRoundPaidSql` | `XengRound` | 1 ms | theo dõi |
| `XiDachRoundPaidEachPlayerItsNet` | `XiDachRoundPaidSql` | `XiDachRound` | 1 ms | theo dõi |
| `XocDiaRoundPaidEachPlayerItsReturn` | `XocDiaRoundPaidSql` | `XocDiaRound` | 1 ms | theo dõi |
| `BlackjackRoundMoneyIsWhatItsRowsSay` | `BlackjackRoundMoneySql` | `BlackjackRound` | 0 ms | theo dõi |

- **Dấu hiệu:** BẤT KỲ kiểm tra nào vượt 1.000 ms. Dòng cuối mỗi lượt (`Reconciliation timing: the run took …`) nêu 5 kiểm tra chậm nhất;
  dòng `Reconciliation timing: <Check> took N ms` cho từng cái (5 phút một lượt). Hoặc `pg_stat_statements` của câu đó trung bình > 1 s.
  Bảng trên là những câu đã biết có cùng vế "đã trả"; kiểm tra khác vượt 1 s thì xem kế hoạch của nó như dưới. Cách đọc: `docs/VAN-HANH.md`
  §6.1.
- **Xác nhận** bằng `EXPLAIN` (không ANALYZE, chỉ đọc): một `Index Scan using transaction_pkey on transaction … Filter: (… reference_kind =
  …)` chạy cho TỪNG bút toán — số lần lớn hơn hẳn số giao dịch của game. Bút toán đọc qua `uq_account_owner` → `uq_entry_account_seq` (như
  prod) hay bằng seq scan `entry` (như dữ liệu nhỏ) đều là cùng một lật.
- **Cách sửa:** một rào cho planner, chú thích ngay cạnh, bài tương đương (câu cũ nguyên văn, vi phạm thật, tập dòng khác rỗng) và bài kế
  hoạch như `RoundPaidCheckTests` (câu cũ đi đường của prod; bỏ rào ⇒ đỏ). Rào nào tuỳ điều nằm dưới reference kind của câu: còn giao dịch
  khác (cược…) thì `t.reference_kind + 0 = <kind>` (§13.1); chỉ có đúng những giao dịch câu đọc thì bút toán qua `LATERAL … OFFSET 0` (§13.2).
---

## 14. Kết cục lượt nén trên trang Bảo trì (V514, 26/11)

Lead duyệt 26/11: A (bảng lần thử, V514) · DonePartly vàng, hai lần thử thật liền nhau thì đỏ · trang đọc `pg_locks`, không làm nhịp tim
trong giao dịch nén.

### 14.1 Vì sao

- Trước V514, `LedgerCompactor.RunAsync` chỉ ghi `ledger.compaction_run` khi **có ván để nén**. Verdict (Done · DoneNotClean · DonePartly
  · Refused · Planned) chỉ trả về cho bên gọi, nằm trong log và mã thoát của lệnh tay.
- Trang Bảo trì (bước 15) chỉ đọc lượt mới nhất, nên:
  - đêm không có gì để nén thành "không có lượt nén trong 26 giờ";
  - lượt chết giữa chừng trông như đang chạy;
  - DonePartly, DoneNotClean, Refused và lượt ném lỗi không thấy trên trang.

### 14.2 Lần thử: `report.compaction_attempt`

- **Mỗi lần gọi `RunAsync` kết thúc bằng ĐÚNG MỘT dòng**, đường nào cũng vậy: chạy thử, xong (có hay không có gì để nén), bị từ chối,
  xong một phần, xong mà sổ không sạch, hỏng.
- Cột:
  - `ended_at`: đồng hồ của DB;
  - `took_ms`;
  - `asked_by`: lịch, hoặc `--by` của lệnh tay;
  - `dry_run`;
  - `verdict` và `refusal`, mã theo bảng dưới;
  - `why`: tối đa 500 ký tự, không bao giờ cắt đôi một ký tự (cặp surrogate). Theo kết cục:
    - `failed`: chỉ **loại lỗi + SQLSTATE** (`PostgresException 42501`), không bao giờ lời của lỗi;
    - `done_partly`: từng loại ván dừng kèm SQLSTATE và lời của DB (V557), rồi lô bàn bài dừng, lý do và các bàn — như log và dòng JSON
      của `ledger-compact`;
    - `done_not_clean`: số vi phạm và vài vi phạm đầu;
    - `refused`: lý do từ chối;
  - `run_id`: lượt nó mở. NULL khi không nén gì.

| `verdict` | Nghĩa | `refusal` |
|---|---|---|
| 1 `done` | nén hết phần đến hạn — hoặc không có gì đến hạn (khi đó không có `run_id`) | — |
| 2 `done_not_clean` | đã nén, nhưng đối soát SAU nén thấy vi phạm sổ | — |
| 3 `refused` | không đổi gì | 1 `lock_held`: lượt khác đang giữ COMPACT1 · 2 `books_not_clean`: sổ không khớp từ trước |
| 4 `done_partly` | một loại ván dừng — lượt đóng một phần, không finish (V557, `why` nêu loại và SQLSTATE) — hoặc họ bàn bài dừng (`why` nêu lô và các bàn) | — |
| 5 `planned` | chạy thử (chỉ khi `dry_run`) | — |
| 6 `failed` | ném lỗi (`run_id` = lượt đã mở, nếu có) | — |

- **Ghi khi nào, ở đâu** (điều kiện của lead, đường P7b):
  - trong `finally` của `RunAsync`, sau mọi commit của lô, trước khi nhả khoá;
  - trên **chính kết nối đang giữ khoá COMPACT1**. Không xin kết nối thứ hai khi đang giữ kết nối nén (bài học P1);
  - một câu lệnh riêng (giao dịch riêng). Không có gì của dòng này nằm trong giao dịch nén nào;
  - hàm `compact_rounds`, `compact_card_tables` và luồng xoá không đổi.
- **Ghi hỏng thì chỉ log** Error `Compaction: the attempt (<verdict>) could not be written …`:
  - không đổi verdict, không đổi mã thoát của `ledger-compact`;
  - không che ngoại lệ gốc: `catch` giữ ngoại lệ rồi ném lại nguyên vẹn, `finally` ghi xong để nó bay tiếp; lỗi khi ghi dòng (loại nào cũng
    vậy) chỉ vào log, không bao giờ thay ngoại lệ gốc.
- **Không có dòng** khi:
  - lần gọi không mở được kết nối đầu tiên: không có kết nối để ghi, lỗi bay ra như cũ;
  - kết nối giữ khoá mất giữa lượt (DB khởi động lại, mạng): không còn kết nối để ghi (log Error);
  - một lô hỏng mà backend của nó còn chạy trên server (client bỏ cuộc vì quá hạn, mất mạng): lô giữ dòng lượt `FOR UPDATE`, khoá ngoại
    của dòng lần thử chờ `FOR KEY SHARE` trên đúng dòng đó tới hết `lock_timeout` của vai, rồi bỏ (log Error);
  - mọi trường hợp trên: `CompactionSummary.AttemptRecorded` = false. Ở lịch, log Error nói lý do; **lệnh tay** không có log (stdout chỉ
    mang dòng JSON) nên in một dòng stderr `…its row of report.compaction_attempt could not be written…` — kết quả và mã thoát không đổi.
- **Bị huỷ** (worker dừng giữa lượt, ví dụ deploy lúc 04:30): ghi `failed` với `OperationCanceledException` (hay `TaskCanceledException` nếu
  đang nghỉ giữa hai lô) — dòng vẫn được ghi dù token của lần thử đã huỷ. Trang đỏ tới lần thật sau, kèm `compaction_died` nếu lượt đã mở.
  VAN-HANH đã dặn không deploy trong 04:30–05:00.
- **Vai `compaction_reporter`:**
  - NOLOGIN, hạ quyền tường minh; kiểm thành viên hai chiều (có thì migration dừng, không tự gỡ);
  - chỉ có INSERT các cột của lần thử và SELECT `id`, không quyền nào trên `ledger.*`. Khoá ngoại tới `ledger.compaction_run` được kiểm
    bằng quyền của chủ bảng được tham chiếu, không bằng quyền vai này;
  - không có cả USAGE trên schema `ledger`: một hàm ledger mà PUBLIC chạy được cũng ngoài tầm của nó;
  - hàm `report.record_compaction_attempt`: SECURITY DEFINER, `search_path` cố định, REVOKE PUBLIC, EXECUTE chỉ cho `platform_app` (vai
    worker chạy nén). `platform_app` cũng là vai của API và game host, như với `report.record_host_check` (V512): tách ra cần một vai đăng
    nhập riêng cho worker — chưa làm. `backoffice_app` chỉ SELECT bảng.

### 14.3 Trang xét gì

- **Lần thử được xét** = lần thật (không `dry_run`) và không bị từ chối vì khoá. Trang đọc hai lần được xét mới nhất (lần mới nhất cũng
  được trả về trang: `lastJudged`, dù nó cũ hơn 14 dòng đang hiện).
  - Lần chạy thử và lần bị từ chối vì khoá được liệt kê ("không xét"), không đỏ, không vàng.
  - Chúng cũng không được tính là "nén đã chạy": nếu một lần chạy thử, hay một lượt treo trước khi mở lượt, giữ khoá chặn lịch thì sau 26
    giờ trang vẫn đỏ.

| Kind | Mức | Khi nào |
|---|---|---|
| `compaction_not_clean` | đỏ | lần được xét mới nhất `done_not_clean` |
| `compaction_refused` | đỏ | lần được xét mới nhất bị từ chối vì sổ không khớp |
| `compaction_failed` | đỏ | lần được xét mới nhất `failed` |
| `compaction_partly` | vàng — đỏ khi lần được xét trước nó cũng `done_partly`, hay khi một loại ván dừng trong lần đó (lượt của nó `ended_as = 1`, V557) | lần được xét mới nhất `done_partly` |
| `compaction_stale` | đỏ | lần được xét mới nhất cũ hơn 26 giờ (`subject` `attempts`). Trước lần được xét đầu tiên: lượt (`compaction_run`) mới nhất bắt đầu quá 26 giờ, như bước 15 (`subject` `runs`) |
| `compaction_died` | đỏ | lượt mới nhất chưa xong, chưa đóng (V557: lượt một phần hay bỏ dở không tính), không phiên nào giữ COMPACT1, bắt đầu quá 2 phút |
| `compaction_stuck` | đỏ | lượt mới nhất chưa xong, chưa đóng, có phiên giữ COMPACT1, quá 1 giờ |

- **Khoá COMPACT1** (`pg_locks`: advisory, `classid` = nửa cao, `objid` = nửa thấp của khoá bigint, `objsubid` 1, đúng DB, `granted`):
  - đọc **TRƯỚC** snapshot của trang: lượt xong commit `finish` rồi mới nhả khoá, nên lượt vừa xong không bao giờ bị đọc nhầm là "đã chết";
  - lượt mở sau lần đọc khoá trẻ hơn 2 phút, được biên `CompactionDeadAfter` che.
- **Lượt chết giữa chừng:** dòng `compaction_run` mãi `finished_at` NULL. Cảnh báo hết khi lượt sau mở lượt mới (trên prod đêm nào cũng có
  ván để nén).
- **Mã:**
  - ghi: `CompactionAttempts` (mã và lời);
  - lý do từ chối: `CompactionRefusalKind` (`CompactionSummary.RefusedFor`);
  - xét: `MaintenanceVerdict.OfCompaction`;
  - đọc: `MaintenanceAdmin` (`Attempts`, `CompactionLockHeld`, `CompactionLockHeldSql`);
  - trang: `Maintenance.tsx` (bản 2, 27/11: ô "Nén sổ cái" và khối "Nén sổ cái (P7b)" — các lần nén thành cột theo thời gian chạy, màu
    theo kết cục, 6 lần mới nhất thành dòng; lần không xét hiện màu mờ, kể cả chạy thử hỏng).

### 14.4 Kiểm chứng

- **PG thật:**
  - `CompactionAttemptTests`:
    - mỗi đường một dòng đúng: chạy thử, xong có lượt, xong không có gì, từ chối vì khoá (cả thật lẫn chạy thử), từ chối vì sổ, xong một
      phần;
    - ném giữa chừng ⇒ một dòng `failed` (`PostgresException 42501`, `run_id`) VÀ lời gọi ném đúng ngoại lệ cũ, khoá đã nhả;
    - bên gọi huỷ sau lô đầu ⇒ một dòng `failed`, ngoại lệ huỷ bay ra, khoá đã nhả;
    - trigger riêng của bài: dòng của đường thành công, đường hỏng và đường huỷ đều do **phiên đang giữ COMPACT1** ghi;
    - thứ trình điều khiển không chịu gửi (một nửa cặp surrogate trong `--by`: lỗi bộ mã hoá, không phải lỗi DB) ⇒ log, kết quả đứng
      nguyên — bài của catch-all;
    - khối kiểm thành viên của V514 chạy lại trong giao dịch có cấp quyền một chiều rồi rollback: từ chối cả hai chiều;
    - mỗi nửa CHECK có một dòng chỉ nó từ chối;
    - ghi hỏng ⇒ verdict và mã thoát giữ nguyên (0 rồi 3), log Error. Ném + ghi hỏng ⇒ vẫn ném ngoại lệ gốc;
    - vai: cờ, thành viên, quyền ledger, hàm, CHECK, khoá ngoại;
  - `MaintenanceVerdictTests`: từng ngưỡng ở mép;
  - `MaintenanceEndpointTests`: host admin thật, `backoffice_app` đọc `pg_locks`:
    - một phiên ở DB khác của cụm giữ COMPACT1 suốt bài: trang chỉ xét khoá của DB mình;
    - lượt xong (commit `finish`, rồi nhả khoá) trong lúc trang bị giữ sau snapshot: trang nói đúng điều nó thấy — chưa xong, khoá đang
      giữ — không báo "đã chết". Đọc khoá sau snapshot thì bài này đỏ.
- **e2e trang thật** (`e2e/maintenance-admin-local.mjs`):
  - hai lần `ledger-compact` thật của worker (chạy thử, không có gì để nén) được liệt kê;
  - một lượt chưa xong: còn phiên psql giữ khoá thì "đang có phiên giữ", phiên bị kết thúc thì đỏ "đã chết giữa chừng".
- **Đột biến:** ghi ở `docs/NHAT-KY.md` (26/11).

## 15. Theo dõi máy chủ: trang "Máy chủ" (V515, 27/11)

Chủ hỏi 27/11: ngoài ổ đĩa, muốn thấy CPU, RAM, các tiến trình… ngay trên admin, không phải vào terminal. Ví dụ đáng nhớ: ngày 22/11
Chrome ăn ~5 nhân (load 21) mà không trang nào cho thấy. Chủ duyệt cách tự làm trong admin, lấy mẫu mỗi phút. Lead đặt điều kiện cho
script (khoá riêng, có hạn, không `docker stats`, chỉ tên tiến trình, thư mục có trần), cấp V515–V516.

### 15.1 Đường đi của một mẫu

1. **Script trên máy** `deploy/scripts/host-sample.py` — cron của user `deploy`, mỗi phút:
   - khoá riêng `~/deploy-state/host-sample.lock` (`flock -n`); lượt trước chưa xong ⇒ bỏ lượt (mã 1). **Không** lấy
     `production.lock`: deploy không bao giờ phải chờ nó;
   - cả lượt có hạn 40 s (`SIGALRM`); `docker ps` có hạn 10 s;
   - đọc `/proc` (stat, meminfo, loadavg, uptime, net/route, net/dev, diskstats), cgroup v2 của từng container (`cpu.stat`,
     `memory.current`, `memory.stat` — đọc được không cần root, đã kiểm trên VPS) và `docker ps -a` (tên, trạng thái). **Không**
     `docker stats`;
   - của mỗi tiến trình chỉ đọc `stat`, `statm`, `cgroup`: **không bao giờ** `cmdline`, `environ`, `exe`, `cwd`, `fd` (có thể chứa mật
     khẩu). Các tiến trình cùng tên trong cùng container gộp một dòng (Postgres 31 tiến trình ⇒ một dòng);
   - bộ nhớ một tiến trình là phần **riêng** (`statm` resident − shared): mỗi backend Postgres ánh xạ shared buffers, tính cả thì mỗi
     cái như ăn 1,5 GB;
   - CPU và các tốc độ tính **trung bình cả phút** từ bộ đếm của lượt trước (tệp trạng thái `~/deploy-state/host-sample.state`: cùng
     lần khởi động — `boot_id` của kernel —, định dạng 2, cách 10 giây tới 5 phút); không có ⇒ đo trong 1 giây. Tiến trình khởi động
     trong phút được tính trọn thời gian của nó (renderer Chrome đến rồi đi);
   - nhóm không đo được, **hay bộ đếm bị lùi** (card mạng reset, container khởi động lại cùng id) ⇒ `null`, không bao giờ 0. CPU cả máy
     bị lùi ⇒ đo lại trong 1 giây;
   - ghi **một tệp JSON một mẫu** `sample-<ms>.json` vào `~/deploy-state/host-sample/`, đổi tên nguyên tử; tệp quá 1 giờ bị xoá, tối đa
     120 tệp. Ghi không được (đĩa đầy) ⇒ bỏ mẫu, nói một dòng, không động gì khác (mã 2);
   - `--print`: đo trong 1 giây rồi in, không ghi gì, không lấy khoá (đo tay).
2. **Worker** `HostSampleService` — đọc thư mục (mount read-only `/host-sample`) mỗi 15 s:
   - đọc chặt từng tệp mới (`HostSamples.Read`): trường lạ, thiếu, số ngoài khoảng, tên tệp và thời điểm lệch ⇒ bỏ, log một lần, không
     ghi gì;
   - ghi qua `report.record_host_sample` (SECURITY DEFINER, chủ là vai NOLOGIN `host_sampler`, kiểm thành viên hai chiều). **Khoá là
     thời điểm mẫu**: đọc lại cùng tệp (worker khởi động lại, hai worker lúc deploy) là một dòng;
   - DB không trả lời ⇒ dừng lượt, lượt sau gửi lại đúng mẫu đó; DB từ chối (22xxx, 23xxx) ⇒ log một lần, không thử lại;
   - tệp chưa đọc được (quyền, khoá) ⇒ thử lại mỗi lượt, không bao giờ bị coi là từ chối; mỗi chuyện kéo dài (thư mục không liệt kê
     được, DB không trả lời, một tệp không đọc được) chỉ log một lần tới khi hết;
   - cấu hình sai ⇒ chỉ vòng này đứng yên (log Error), không bao giờ làm dừng cả worker;
   - không chạm giao dịch tiền nào: mỗi mẫu một câu lệnh riêng.
3. **Bảng** `report.host_sample` — giữ **7 ngày**, họ thứ tư của DataRetention (`report.prune_host_sample`, vai `retention_pruner`, từ
   chối mốc trong 7 ngày). Hàm ghi từ chối thời điểm quá 5 phút trước đồng hồ DB (một mẫu "tương lai" sẽ đứng làm mới nhất mãi) hay cũ
   hơn 7 ngày.
4. **Trang admin** `GET /api/admin/server?range=hour|day|week` (`ServerAdmin`, đọc bằng `backoffice_app`, một snapshot): mẫu mới nhất
   đầy đủ, CPU trung bình 10 phút, chuỗi điểm (1 giờ: từng phút; 24 giờ: 5 phút; 7 ngày: 30 phút — trung bình, CPU kèm mức cao nhất).
   Mẫu ghi giờ **trước đồng hồ DB quá 1 phút** (đồng hồ máy bị chỉnh lùi sau khi đo) bị bỏ ra khỏi mọi phép đọc của trang — nếu không
   nó đứng làm "mới nhất", luôn tươi, che một script đã chết — và trang báo vàng `clock_ahead`.

### 15.2 Trang xét gì (`ServerVerdict`, ngưỡng gửi kèm trang)

- **Đỏ:** chưa có mẫu nào; mẫu mới nhất cũ hơn **5 phút** (cron, script hoặc worker dừng); CPU trung bình 10 phút > **95 %**; RAM trống
  < **5 %**; container đang khởi động lại liên tục.
- **Vàng:** CPU trung bình 10 phút > **85 %**; RAM trống < **10 %**; swap dùng > **50 %**; tải 15 phút > **2 lần số nhân**; từ **100**
  tiến trình zombie (22/11 có 1.286); Docker không trả lời lần đo; mạng, đĩa I/O hay cgroup của container đang chạy không đo được; có
  mẫu ghi giờ trước đồng hồ DB.
- CPU xét trên **trung bình 10 phút**, cần ít nhất 3 mẫu: một phút vọt lên không đỏ trang.
- Đọc hỏng, hoặc mẫu đã cũ ⇒ huy hiệu đỏ, số của lần đọc/mẫu trước còn đó nhưng **xám hẳn**.

### 15.3 Chi phí đo thật (VPS, 27/11, chỉ đọc — `--print` đưa qua stdin, không ghi tệp nào)

- Lượt cron (đọc trạng thái, một lần nhìn): CPU ~**0,06 s** mỗi phút (Python khởi động 0,016 s + script 0,018 s + `docker ps` 0,027 s),
  0,08–0,14 s đồng hồ ⇒ ~0,01 % sức máy 8 nhân. RSS tối đa 30 MB, chỉ trong lúc chạy.
- `--print` (hai lần nhìn cách 1 s): CPU 0,084–0,096 s.
- Một mẫu ~2,9 KB JSON (15 container, 12 dòng tiến trình) ⇒ ~4 MB/ngày thô, giữ 7 ngày (đo trên DB ở `docs/NHAT-KY.md`).
- Worker: liệt kê thư mục 15 s một lần, một INSERT mỗi phút.

### 15.4 Mã

- script: `deploy/scripts/host-sample.py` (bài: `tools/test_host_sample.py`, chạy dưới Linux/WSL);
- đọc tệp: `HostSamples` (`HostSample.cs`); ghi: `HostSampleStore`; vòng nền: `HostSampleService` (`HostSampleOptions`,
  `AddHostSampling`);
- SQL: `V515_host_sample.sql` (bảng, `host_sampler`, `record_host_sample`, `prune_host_sample`, CHECK họ dọn, quyền `backoffice_app`);
- trang: `ServerAdmin` + `ServerVerdict` (`AdminServerEndpoints`), `Server.tsx` + `server.css` (tiền tố `sv-`, dùng lại khối `mt-` của
  trang Bảo trì);
- deploy: bind mount read-only trong `deploy/compose.yml`, `mkdir` trong `deploy/scripts/deploy.sh`, dòng cron (`docs/VAN-HANH.md`).

### 15.5 Kiểm chứng

- **Script** (`tools/test_host_sample.py`, máy giả dưới `HOST_SAMPLE_ROOT`, docker giả trên PATH, 19 bài): số của phút đúng như bộ đếm;
  không có lượt trước cùng `boot_id`, cách 10 giây tới 5 phút ⇒ 1 giây; tiến trình khởi động trong phút được tính trọn; bộ đếm bị lùi
  ⇒ `null` (CPU cả máy ⇒ 1 giây); mọi tệp mở của tiến trình chỉ là `stat`, `statm`, `cgroup` (ghi lại từng lần mở) và mật khẩu cài
  trong `cmdline`/`environ` không bao giờ vào mẫu hay trạng thái; khoá bị giữ ⇒ bỏ lượt; khoá deploy bị giữ ⇒ vẫn chạy; tệp quá 1 giờ
  bị xoá, tối đa 120; ghi không được ⇒ bỏ mẫu, một dòng; docker từ chối hay treo ⇒ `null`; quá 200 container ⇒ giữ container đang chạy;
  quá hạn ⇒ không mẫu. 8 đột biến đều đỏ (NHAT-KY).
- **PG thật:** `HostSampleTests` (ghi qua hàm, cùng thời điểm hai lần là một dòng, quyền và vai, ngoài 7 ngày, CHECK, admin chỉ đọc,
  vòng nền: tệp mới một lần, tệp hỏng bỏ, tệp đang bị khoá thử lại, DB không trả lời thì gửi lại, cấu hình sai không dừng worker);
  `HostSampleReadTests`; `ServerVerdictTests` (mỗi ngưỡng ở mép, nhóm không đo được, mẫu giờ tương lai); `DataRetentionTests` (họ thứ
  tư); `ServerEndpointTests` (host admin thật, mẫu giờ tương lai bị bỏ và được báo).
- **Soát đối kháng 1 vòng** (agent độc lập, 27/11): không có lỗi nghiêm trọng, 7 điều kiện của lead đạt; các điểm sửa ghi ở NHAT-KY.
- **e2e trang thật** (`e2e/server-admin.mjs` qua `e2e/maintenance-admin-local.mjs`): tệp như script ghi → **worker thật** → DB → host admin
  thật → Chrome; tệp không phải mẫu không bao giờ được ghi.

---

## 16. Sự cố: P7b dừng ở Lô Đề mỗi đêm từ 29/11 (V555, 09/12)

Chủ thấy trên trang Bảo trì (09/12) hai cảnh báo đỏ: "Lần nén gần nhất hỏng (PostgresException 23503)" và "lượt nén … đã chết giữa
chừng". Chủ duyệt sửa ngày 09/12.

### 16.1 Nguyên nhân (log worker, DB prod chỉ đọc)

- Lỗi: `update or delete on table "lode_draw" violates foreign key constraint "lode_result_override_draw_id_fkey"`.
- `game.lode_result_override` (V133, lệnh set kết quả của Lô Đề Nhanh 303) có khoá ngoại tới kỳ. V131 đưa kỳ Lô Đề vào P7b cùng ngày
  29/10, nhưng `ledger.compact_rounds` (V131 → … → V509) chưa bao giờ biết bảng này.
- Prod có 3 lệnh set, đều đã áp: kỳ 1091 (29/10), 4801 (31/10), 74359 (02/12). Kỳ 1091 rơi vào cửa sổ 30 ngày ở lượt 29/11 04:31 VN
  (cutoff `2026-10-29 17:00 UTC`). Từ đó **11 lượt liền** (`ledger.compaction_run` 6 → 16) hỏng ở đúng lô Lô Đề.
- Soát cùng hình dạng: mọi khoá ngoại trên DB prod trỏ vào các bảng P7b xoá (54 khoá, `pg_constraint`). Chỉ khoá này là hàm nén
  không xử lý.

### 16.2 Ảnh hưởng

- **Tiền không sai.** Mỗi lô là một giao dịch, lô Lô Đề lùi trọn. Đối soát sạch suốt 11 ngày.
- Thứ tự `LedgerCompactor.Kinds`:
  - 6 loại trước Lô Đề vẫn nén mỗi đêm: Tài Xỉu, Sicbo, game bài, Bầu Cua, Xóc Đĩa, Rồng Hổ. Thống kê ngày vẫn kết.
  - 17 loại sau Lô Đề và các bàn bài đã đóng không được nén từ 29/11, nên dữ liệu chi tiết ở lại 41 ngày thay vì 30.
- Lượt mở `ledger.compaction_run` rồi ném lỗi, không đóng. Trang đọc lượt mới nhất, nên thấy "đã chết giữa chừng". Lượt đầu tiên xong
  sẽ xoá cảnh báo. Các dòng cũ còn mở là vô hại: `compacted_until` chỉ đọc `max` của lượt đã xong.

### 16.3 Sửa (V555, mốc `20261209100000_CompactionLoDeSetResults`)

- `ledger.compact_rounds` = bản V509 cộng ba chỗ sửa, mọi chỗ khác giữ nguyên:
  - đếm `game.lode_result_override` theo `draw_id` trong hàng của loại 13;
  - `draw_id` trong câu `DELETE` động;
  - chú thích phía trên câu đó.
- Lệnh set của kỳ bị nén bị xoá trước kỳ, trong cùng giao dịch của lô, ở mọi trạng thái. Cách này giống lệnh set Trên Dưới (V181) và
  lệnh slot cc30 đã áp (V281). Lệnh set cũ hơn 30 ngày đi cùng chi tiết kỳ của nó.
- `GRANT SELECT (draw_id), DELETE ON game.lode_result_override TO ledger_compactor`.
- Câu đầu lấy khoá tư vấn của bộ nén như V509. **Deploy ngoài 04:30–05:00 VN.**
- Lượt đầu sau deploy phải bù 11 ngày cho 17 loại, nên dài hơn thường lệ.
- Test:
  - `LoDeCompactionTests.Lo_De_set_results_go_with_their_draws_and_the_run_reaches_every_kind_after_it`: kỳ đặt, kỳ huỷ có lệnh, kỳ
    mới nhất giữ lệnh; lượt nén đi tới loại cuối và đóng.
  - `The_compaction_function_is_V509_s_but_for_the_set_results`: so V555 với V509 cộng ba chỗ sửa.
  - Bài so của V509 (`KeptJackpotPopTests`) nay tìm V509 theo id, không đòi nó là định nghĩa cuối.
- Đột biến: ghi ở `docs/NHAT-KY.md` (09/12).

### 16.4 Chốt kiểm: mọi khoá ngoại trỏ vào bảng P7b xoá (B2, 12/12)

V555 chỉ vá đúng một khoá. Một khoá thêm sau này sẽ lặp lại sự cố, và chỉ lộ ra trên prod khi dòng của nó già quá 30 ngày.
`CompactionForeignKeyTests` (Platform.Ledger.Tests) bắt chuyện đó ngay lúc chạy test. Đây chỉ là test: không migration, không đổi mã chạy.

**Test đọc gì** (trên DB test đã migrate đủ):
- Khoá ngoại: lấy từ `pg_constraint`, bỏ bản sao của partition.
- Lệnh xoá: lấy từ định nghĩa hàm mà DB đang giữ (`pg_get_functiondef`).
  - `ledger.compact_rounds`, theo từng loại lô:
    - bảng con: theo danh sách `jsonb_build_object … INTO game_rows`, xoá theo thứ tự `CASE` của vòng lặp;
    - sau đó các câu tĩnh: bút toán, giao dịch, ký quỹ;
    - cuối cùng là bảng ván (bảng nằm trong danh sách `CONTINUE` của vòng lặp).
  - `ledger.compact_card_tables`: một lô, xoá theo thứ tự câu lệnh.

**Luật cho mỗi khoá** trỏ vào một bảng mà hàm nén xoá:
- Ở mọi loại lô xoá bảng được trỏ, bảng chứa khoá phải bị xoá **trong cùng lô và trước** bảng được trỏ.
  - Hai bảng cùng hạng trong vòng lặp nghĩa là không có thứ tự giữa chúng, nên tính là đỏ.
  - Khoá trỏ vào chính bảng của nó thì bỏ qua: một câu xoá cả hai đầu.
- Nếu không, khoá phải nằm trong danh sách `Kept`, kèm một điều kiện đọc được từ thân hàm. Điều kiện mất thì đỏ. Hiện có hai khoá:
  - `card_report_table_id_fkey`: `compactable_card_tables` không bao giờ chọn bàn có báo cáo (V506, luật 5).
  - `compaction_account_account_id_fkey`: dòng tổng của lô không ghi đúng các ký quỹ mà lô xoá; `compact_card_tables` không xoá
    tài khoản nào.
- `ON DELETE CASCADE / SET NULL / SET DEFAULT` không được tính là đã xử lý: P7b đếm mọi dòng nó xoá và không sửa dòng nào.

**Chốt "đã nhìn thấy dữ liệu":**
- Phải thấy ít nhất 54 khoá. Trên schema tới V556, test thấy 80: số 54 ở §16.1 chỉ đếm khoá trỏ vào bảng ván, giao dịch và tài khoản,
  còn test đếm cả khoá giữa các bảng con.
- Phải thấy đủ 10 khoá biết trước, mỗi dạng một khoá.
- Phần đọc hàm phải thấy vòng lặp, `CASE`, ít nhất 20 loại lô, và lô Lô Đề có vé.

**Ba bài:**
- `Every_foreign_key_into_what_P7b_deletes_is_handled`: áp luật trên cho DB hiện tại.
- `The_definition_before_V555_is_caught_by_the_key_it_forgot`: đưa định nghĩa V509 (đọc từ migration) vào bộ kiểm. Kết quả phải là
  đúng một khoá đỏ, `lode_result_override_draw_id_fkey`.
- `A_child_deleted_after_its_parent_and_a_kept_key_without_its_keeper_are_caught`:
  - cho `game.banca_kill` xoá sau `game.banca_bullet` thì đỏ `fk_banca_kill_bullet`;
  - bỏ điều kiện giữ bàn có báo cáo thì đỏ `card_report_table_id_fkey`.

**Khi test đỏ vì một khoá mới**, có hai cách:
- Xoá bảng chứa khoá trong đúng loại lô, trước bảng được trỏ. V555 làm đúng như vậy với lệnh set Lô Đề.
- Nếu dòng của bảng đó không bao giờ đi cùng một lô: thêm khoá vào `Kept`, kèm điều kiện kiểm được trên thân hàm và lý do.

### 16.5 Một loại hỏng không còn chặn cả P7b (B3, V557, 12/12)

Sự cố §16 cho thấy một lỗi ở một loại ván làm P7b dừng hẳn. B3 cô lập lỗi theo từng loại. Thiết kế này thay cho "DonePartly" của bản
casino (chủ duyệt 12/12).

**Vì sao — chứng minh trên pg-test bằng mã trước B3** (test nháp, không commit):
- Kịch bản 1: một loại đứng sau `slots` hỏng. Test làm `trenduoi` hỏng bằng một trigger `BEFORE DELETE` ném `P0001`.
  - Lượt 1 ném lỗi giữa chừng. Lô của `slots` đã commit (1 lô), không lượt nào finish.
  - Đối soát thấy `SlotDayMatchesItsRawRows`: bản tổng hợp ngày ghi 4 lượt quay, vào 400; dòng thô chỉ còn 1 lượt, vào 100.
  - Sửa xong loại hỏng, lượt 2 vẫn bị từ chối `BooksNotClean`.
- Kịch bản 2: lượt bị huỷ (lệnh huỷ, tắt máy) sau khi `slots` đã nén. Lượt kế cũng bị từ chối `BooksNotClean`, cùng vi phạm.
- Gốc: ngày slot được coi là "thô" theo `max(compacted_until)` của lượt đã finish. Lượt chết sau `slots` không để lại mốc, nhưng lô của
  nó đã xoá dòng thô của các ngày đó. P7b đứng mãi cho tới khi có người sửa tay.

**Sửa:**
- **Mốc của ngày slot** tính theo những gì đã thật sự bị xoá: `greatest(compacted_until của lượt finish mới nhất, max(ended_until) của
  các lô loại 15 · 19 · 25)`.
  - Một dòng của ngày đi cùng lô khi mốc kết thúc của nó ≤ `ended_until` của lô: lượt quay theo lúc quay, X2 theo lúc kết thúc, phiên
    cc30 theo lúc xong. Không mốc nào sớm hơn đầu ngày của dòng.
  - Lô và lệnh xoá nằm trong cùng một giao dịch, nên mốc này luôn đúng.
  - Đối soát `SlotDaySql`: chỉ xét ngày có `day_from >= compacted` và `day_from > reached`. Thông báo "ngày bị nén mà chưa có bản tổng
    hợp" so với `greatest(compacted, reached)`.
  - `report.build_slot_day` (V557 thay bản V472, thêm đúng một khối): ngày có `p_from <= reached` thì không dựng lại (trả NULL).
  - `game.slot_admin_stats` (thống kê của mục Slot; V557 thay bản V473, chỉ đổi mốc): ngày chưa dựng chỉ đọc dòng thô khi chưa lô slot
    nào chạm tới nó (`since > reached`); đã chạm thì đọc lãi lỗ ròng (`net`), như ngày đã qua mốc. Chủ hàm (`admin_board_reader`) được
    đọc hai cột `reference_kind`, `ended_until` của `ledger.compaction_batch`. Thường thì không ngày nào rơi vào trường hợp này: bộ dựng
    dựng mọi ngày trong 29 ngày của nó, còn P7b chỉ cắt từ ngày thứ 30.
- **Bộ nén chạy tiếp qua loại hỏng.** Một lô hỏng chỉ dừng loại của nó:
  - các trường hợp tính là lô hỏng: DB từ chối, không hỏi được DB, không có câu trả lời sạch (có thể đã commit — lượt sau đọc lại cái
    còn đó), hoặc lô đã commit mà không đọc lại được bản ghi;
  - lô trước nó ở lại, nguyên vẹn; lỗi được ghi vào `CompactedRounds.Failed` (SQLSTATE và lời của DB);
  - lệnh huỷ hay tắt máy không phải lỗi của loại: vẫn dừng cả lượt.
- **Lượt có loại hỏng không finish.**
  - `finish_compaction` sẽ từ chối, vì còn ván quá hạn. Ngoài ra `compacted_until` phải giữ đúng nghĩa: mọi ván kết thúc trước mốc đã đi.
  - Thay vào đó `ledger.end_compaction(run, kinds)` đóng lượt: `ended_as = 1` (một phần) và `failed_kinds`.
  - Kết cục `DonePartly`, mã thoát 2 (`CompactionCommand.DonePartly`, trước là `CardTablesFailed`), dòng JSON `outcome` `done PARTLY`.
  - Họ bàn bài dừng thì vẫn như cũ: lượt vẫn finish, `outcome` vẫn là `done, card tables FAILED`.
- **Lượt mở sót từ lần chết trước** được đánh dấu bỏ dở:
  - lượt thật kế tiếp gọi `ledger.abandon_compactions()` trước mọi việc, trên kết nối đang giữ khoá COMPACT1, đặt `ended_as = 2`;
  - hàm từ chối nếu phiên gọi không giữ khoá (đọc `pg_locks`);
  - lô của lượt bỏ dở ở lại; dòng JSON và bản tóm tắt liệt kê chúng (`abandoned`).
- **Dọn dữ liệu:** một bảng hỏng thì vẫn dọn tiếp các bảng khác. Lượt vẫn báo `Failed` (mã thoát 1) và nêu từng bảng hỏng.
- **`ledger.compact_rounds` không đổi.** Nó chỉ kiểm lượt chưa finish, nên vẫn nhận lô cho một lượt đã đóng. Chỉ một lượt "xác sống"
  đã mất khoá mới làm vậy; lô của nó vẫn đúng và vẫn được tính vào mốc slot.

**Lược đồ (V557, mốc `20261211110000_CompactionPartialRuns`):**
- `ledger.compaction_run` thêm `ended_at`, `ended_as` (1 một phần · 2 bỏ dở), `failed_kinds text[]`. CHECK `ck_compaction_run_ended`:
  - `ended_at` và `ended_as` cùng có hoặc cùng không;
  - lượt đã đóng thì không finish được, và ngược lại;
  - `failed_kinds` có khi và chỉ khi `ended_as = 1`, gồm 1–30 tên, mảng một chiều.
- Hai hàm SECURITY DEFINER, chủ `ledger_compactor`, EXECUTE chỉ cho `platform_app`. `ledger_compactor` được UPDATE đúng ba cột mới.
- Thay hai hàm, mỗi hàm có bài so với bản trước: `report.build_slot_day` (thêm một khối) và `game.slot_admin_stats` (hai chỗ của mốc).
- `finish_compaction` không định nghĩa lại: CHECK chặn việc finish một lượt đã đóng.
- Chạy dưới khoá tư vấn của bộ nén, như V509 và V555.

**Trên prod lúc deploy:**
- Lượt thật đầu tiên sau deploy sẽ đánh dấu bỏ dở 11 lượt mở 6–16, sót lại từ sự cố Lô Đề 29/11 – 09/12. Lô của chúng ở lại.
- Ngày 12/12 có 23 lô slot, `ended_until` lớn nhất là 2026-11-10 16:59:54Z, nằm dưới mốc của lượt 18 (17:00Z). Vì vậy mốc slot hiện
  chưa đổi gì trên prod.

**Trang và cảnh báo:**
- Trang Bảo trì:
  - nhãn kết cục là "xong một phần" (bỏ "họ bàn bài dừng"); lý do của lần thử nêu loại hỏng kèm SQLSTATE, rồi tới họ bàn bài nếu có;
  - một loại ván dừng thì **đỏ ngay** từ lần đầu. Trước B3, loại hỏng làm cả lượt ném lỗi và trang báo đỏ (`compaction_failed`); B3
    không được làm tiếng báo động nhỏ đi, nhất là với `LDG08` (chốt của lô thấy tiền không khớp dòng). Trang biết qua lượt mà lần thử
    ghi (`run_id`): lượt đó `ended_as = 1` (`MaintenanceAttempt.KindsStopped`). Riêng họ bàn bài dừng vẫn theo thang cũ: vàng, hai lần
    liền thì đỏ;
  - lượt một phần hay bỏ dở không bị coi là chết giữa chừng;
  - ô "Lượt gần nhất" hiện "một phần (… dừng)" hoặc "bỏ dở".
- Cảnh báo đẩy (§17) dùng cùng câu chữ.

**Kiểm chứng:** `CompactionIsolationTests` (5 bài), `SlotDayTests` thêm hai bài, sửa bài của `DataRetentionTests`,
`MaintenanceVerdictTests`, `CompactionAttemptTests`; năm bài cũ đòi lô bị từ chối phải ném lỗi ra khỏi cả lượt nay đòi lượt "xong một
phần" kèm đúng lời đó (`CompactionGuardTests` ×3, `LedgerCompactionTests`, `KeptJackpotPopTests`). Kết quả chạy và các phép đột biến ghi
ở `docs/NHAT-KY.md` (12/12).

---

## 17. Cảnh báo đẩy: bot Telegram vận hành + healthchecks.io (B1, V556, 11/12)

Hai trang Bảo trì và Máy chủ chỉ là "kéo về": chủ phải mở trang mới thấy. P7b hỏng 11 đêm liền (29/11–09/12, §16) mà không ai biết.
Kế hoạch nâng vận hành (chủ duyệt B0 + B1 ngày 11/12) đẩy cảnh báo về điện thoại, và báo cả khi chính worker im lặng.

### 17.1 Hai đường

- **Bot Telegram vận hành** — một bot RIÊNG, không phải bot người chơi. Worker gửi cảnh báo của hai trang vào MỘT chat đã gắn.
  - Trang từ chối token có cùng id bot với bot người chơi (phần số trước dấu hai chấm).
  - Worker từ chối khi `getMe` trả id của bot người chơi.
- **healthchecks.io** — mỗi lượt xét xong, worker ping URL của check.
  - Worker chết, mất DB, hay không xét được ⇒ không ping ⇒ healthchecks.io báo chủ qua kênh của nó (Telegram @HealthchecksBot hoặc
    email).
  - Đây là đường DUY NHẤT báo được "worker chết": bot do chính worker chạy không báo được cái chết của nó.

### 17.2 Worker xét gì (`OpsAlertService`, mỗi phút)

- Một worker mỗi DB xét: khoá tư vấn "OPSALERT" trên kết nối riêng, không bể.
- Đọc đúng hai phép xét của trang: `MaintenanceAdmin.ReadAsync()` và `ServerAdmin.ReadAsync(Hour)`, bằng `platform_app`.
  - Không có ngưỡng nào riêng: trang và bot luôn nói cùng một điều.
  - Giờ lấy theo đồng hồ DB.
- Câu chữ: `OpsAlertWords` chép đúng `alertWords` của `Maintenance.tsx` và `Server.tsx`. Bài kiểm đòi mọi `*Kind` có câu tiếng Việt.
- Luật (`OpsAlertPolicy`, thuần):
  - **Khoá cảnh báo** = `nguồn/loại`, thêm `/đối tượng` cho bốn loại mà đối tượng là một thứ: `unmeasured`, `retention_failed`,
    `retention_stale`, `container_restarting`. Các loại khác thì đối tượng là chữ của lỗi, đổi theo đêm, nên không vào khoá.
  - **Mở:** khẩn báo ngay; chú ý báo khi thấy **2 lượt liền** (một phút vượt ngưỡng rồi về không nói gì).
  - **Nhắc lại:** khẩn mỗi **2 giờ**, chú ý mỗi **12 giờ**.
  - **Nặng lên** (chú ý → khẩn) báo ngay ("NÂNG LÊN KHẨN"). **Nhẹ đi** không báo: mức đã báo được giữ, nên cảnh báo dao động qua
    ngưỡng không reo mỗi lần.
  - **Hết:** **3 lượt liền** không thấy ⇒ "ĐÃ HẾT", chỉ với cảnh báo đã báo. Dòng ở lại tới khi tin "đã hết" được giao.
  - Mọi việc của một lượt gộp vào **một tin**; trần **20 tin/giờ** (đếm trên `report.ops_alert_message`).
  - **Giờ yên lặng** (mặc định 23:00–07:00 giờ VN, qua `BusinessCalendar`): tin vẫn gửi nhưng không chuông, trừ khi có cảnh báo khẩn
    mở, nặng lên hay nhắc lại. Hai giờ bằng nhau = không có giờ yên lặng.
  - **Không gửi được** (lỗi, tắt, chưa gắn, chạm trần) ⇒ trạng thái "chưa báo" giữ nguyên, lượt sau báo lại. Giao **ít nhất một
    lần**: ghi DB hỏng sau khi gửi thì có thể trùng tin, không bao giờ mất.
  - **Không có ai để báo** (bot tắt, chưa gắn, không mở được khoá): không lên kế hoạch gì; cảnh báo mới chờ, cảnh báo hết thì đi lặng
    lẽ. Bot báo được trở lại thì mọi cảnh báo còn mở được báo.
- **Heartbeat** (`OpsHeartbeat`, POST tới `https://hc-ping.com/<uuid>`, hạn 10 s):
  - lượt xét xong ⇒ ping `ok: N urgent, M warning`;
  - ping `/fail` khi bot đang bật mà không giao được (chưa gắn chat, token hỏng…), hoặc 3 lần gửi liền hỏng;
  - lượt không xét được ⇒ **không ping**. Sự im lặng của healthchecks.io chính là báo động.

### 17.3 Bí mật

- Token bot và URL ping niêm phong AES-GCM bằng `TELEGRAM_BOT_KEY` (`SealedSecrets`). Mỗi thứ có mục đích riêng làm dữ liệu kèm
  (`platform/ops-bot-token/v1`, `platform/ops-ping-url/v1`): bản niêm của mục đích này không mở được bằng mục đích khác.
  - Admin niêm TRƯỚC mọi câu SQL; các hàm nhận `bytea`, nên token và URL không bao giờ là tham số SQL hay nằm trong lỗi DB.
  - Không bao giờ nằm trong log, audit, trang hay tin.
- Thiếu khoá ⇒ **ĐÓNG**: admin không lưu (`no_key`); worker không mở, không gửi, không ping (`key`).
- HttpClient `telegram-player` và `ops-heartbeat` không có logger: URL chứa token hay khoá ping.
- **Gắn chat:**
  - Admin tạo link `t.me/<bot>?start=<mã>`: mã 24 byte RNG, DB chỉ giữ SHA-256, sống 15 phút.
  - Worker chỉ nhận `/start <mã>` từ chat riêng, của người (không phải bot). So băm bằng `FixedTimeEquals`, ghi có điều kiện (đúng
    phiên bản token, đúng băm, mã còn sống).
- **Bất biến DB `ck_ops_bot_enabled`:** bật ⇒ có token và chat. Token mới hay gỡ chat ⇒ tắt. "Đang bật" không bao giờ nghĩa là "không
  báo cho ai".

### 17.4 Lược đồ (V556, mốc `20261211100000_OpsAlerts`)

- Vai `ops_alert_admin` (NOLOGIN, kiểm thành viên hai chiều) là chủ 8 hàm SECURITY DEFINER của trang. EXECUTE chỉ cấp `backoffice_app`.
- Bảng:
  - `report.ops_bot` (một dòng): công tắc, token đã niêm, phiên bản, kết quả `getMe`, băm mã gắn, chat, URL ping đã niêm, giờ yên lặng,
    tin thử, lỗi gửi gần nhất;
  - `report.ops_alert`: cảnh báo đang mở, khoá = key;
  - `report.ops_alert_message`: tin đã gửi, worker tự dọn sau 30 ngày.
- `platform_app`:
  - SELECT `ops_bot` và UPDATE đúng các cột worker ghi;
  - mọi quyền trên `ops_alert`; SELECT/INSERT/DELETE trên `ops_alert_message`;
  - SELECT `report.host_check`, `report.compaction_attempt`, `report.host_sample` (ba bảng còn thiếu để đọc như trang).
- `backoffice_app` chỉ đọc `ops_alert` và `ops_alert_message`.
- Không chạm bảng tiền nào, không lấy khoá nào mà game giữ.

### 17.5 Trang "Hệ thống › Cảnh báo vận hành"

- `GET /api/admin/ops-alerts` và 7 lệnh POST: `token`, `enabled`, `bind`, `unbind`, `ping`, `quiet`, `test`.
- Đọc cần phiên; ghi cần superadmin + CSRF. Mỗi lần ghi có `audit.event` `ops.*`, không bao giờ chứa token, URL hay mã.
- Trang hiện: trạng thái bot, cảnh báo đang mở, 6 bước cài đặt, tin đã gửi, luật (con số lấy từ mã).

### 17.6 Mã

- Worker: `OpsAlertService` (`OpsAlertTimings`), `OpsAlertPolicy`, `OpsAlertWords`, `OpsAlertStore`, `OpsBotStore` (`OpsBotState`),
  `OpsSecrets`, `OpsPings`, `OpsHeartbeat`, `AddOpsAlerts` (`Platform.Infrastructure/Maintenance`).
- Dùng chung với bot người chơi: `SealedSecrets` (tách từ `TelegramTokenSealer`, mục đích cũ giữ nguyên); `TelegramBotApi.SendPlainAsync`.
- Admin: `OpsAlertAdmin` (`Backoffice`), `AdminOpsAlertEndpoints`, `OpsAlerts.tsx` + `opsalerts.css` (tiền tố `oa-`).
- SQL: `V556_ops_alerts.sql`.

### 17.7 Kiểm chứng

- Thuần: `OpsAlertPolicyTests`, `OpsAlertWordsTests` (38 bài).
- PG thật + Bot API giả + healthchecks.io giả (máy chủ HTTP cục bộ):
  - `OpsAlertServiceTests` (7): gắn chat đầu–cuối rồi 8 cảnh báo trong một tin rồi không gì mới; gửi hỏng 3 lần ⇒ `/fail`; token bị thu
    hồi; bot người chơi bị từ chối; host thiếu khoá không mở, không gửi, không ping; lượt không xét được không ping; một worker mỗi DB.
    Mọi bài đòi log và mọi dòng DB không chứa token, phần bí mật, URL ping hay mã gắn.
  - `OpsAlertAdminTests` (4): công tắc và bất biến, mã gắn chỉ lưu băm, kiểm URL ping và giờ, vai và quyền đúng như V556, niêm theo
    mục đích.
  - `OpsAlertEndpointTests` (3, host admin thật).
- Chạy lại: bài Telegram cũ (29), `LiveMigrationTests` (16), Architecture (83), `LedgerBypassTests` (18), `BackofficeSchemaTests` (134).
- Đột biến: 4 phép, đều đỏ (ghi ở `docs/NHAT-KY.md`, 11/12).
- Trang: `tsc --noEmit` và `vite build` qua; chưa chạy e2e trình duyệt.

### 17.8 Chưa làm

- Không có bản tin buổi sáng (chủ chưa chọn).
- Khi bot đang tắt, cảnh báo hết thì đi lặng lẽ, không có tin "đã hết".

---

## 18. Log qua deploy (B4, 12/12)

Docker chỉ giữ log của một container khi container đó còn (json-file, 5 × 50 MB mỗi container, `daemon.json`). Mỗi lần deploy tạo
lại api, worker, admin, migrator và một màu gamehost, nên log của chúng mất theo (§7.3). B4 làm phương án B bằng một script
`deploy/scripts/platform-logs.py` (chủ duyệt 12/12):
- không thêm container nào, không đụng `daemon.json`;
- không dùng Loki hay Alloy: chính ADR-0021 của casino coi Alloy chạy privileged kèm `docker.sock` là "tương đương root trên VPS dùng
  chung".

### 18.1 Ba lệnh

- **`save <project>`**: cron mỗi đêm lúc 21:15 UTC (04:15 VN).
  - Lưu mọi container của dự án Compose, đang chạy hay đã dừng, từ chỗ lần lưu trước dừng.
  - Container chưa lưu bao giờ thì lấy 24 giờ gần nhất, hoặc từ lúc nó được tạo nếu muộn hơn.
  - Lưu xong thì xoá tệp lưu trữ đã kết thúc quá 14 ngày.
- **`keep <project> -- <lệnh>`**: bọc một lệnh có thể tạo lại hay xoá container của dự án. Dùng ở hai chỗ: `deploy.sh` bọc cả rollout,
  `switch.sh` bọc lần đổi màu gamehost. Các bước:
  1. trước khi lệnh chạy: đọc dòng của từng container từ lần lưu trước tới 2 giây trước;
  2. trong lúc lệnh chạy: theo mọi thứ mỗi container viết, tới dòng cuối. Container do lệnh tạo ra (kể cả màu không lên nổi rồi bị xoá)
     được theo từ dòng đầu tiên;
  3. sau khi lệnh xong: phần của container đã **đi** được ghi thành tệp lưu trữ. Phần của container còn đó bị bỏ, vì Docker vẫn giữ và
     lượt lưu đêm sẽ lấy.
- **`search`**: đọc các tệp lưu trữ cùng phần log container hiện còn trong Docker (phần chưa tệp nào giữ), xếp theo thời điểm, in
  `<dịch vụ> <thời điểm> <dòng>`.
  - Lọc theo dịch vụ, mức log, khoảng thời gian, biểu thức.
  - Mức đọc được ở ba dạng: `LogLevel` trong JSON của các host .NET, `level` của Caddy, mức của PostgreSQL. DETAIL, HINT, STATEMENT và
    các dòng tiếp của một câu lệnh dài mang mức của thông điệp đứng trước.
  - Dòng không đọc được mức (không phải JSON, không có mức — vd. lời một runtime in ra lúc chết) **luôn hiện**.

### 18.2 Lưu ở đâu

- Gốc: `~/deploy-state/logs/<project>/`. Thư mục này mode 0700, chỉ user `deploy` đọc được.
- Một tệp lưu trữ: `<dịch vụ>/<từ>--<tới>--<12 ký tự đầu id container>.log.gz`. Mốc viết gọn `YYYYMMDDTHHMMSS.nnnnnnnnnZ`. Tệp chứa
  **mọi dòng** container đó viết trong đoạn kín [từ, tới], mỗi dòng y như `docker logs --timestamps` in: mốc RFC 3339 chín chữ số kèm
  Z, một dấu cách, rồi dòng.
- `state.json`: mỗi container đã được lưu tới đâu. Khi một container đi cùng lệnh, mục của nó được bỏ. Một `state.json` không đọc được
  thì được đổi tên `state.json.unread-<ns>` kèm một cảnh báo, và lần đó chạy như chưa từng lưu.
- `.lock`: khoá `flock` dùng chung cho `save` và `keep`. `search` không cần khoá.

### 18.3 Mỗi dòng đúng một lần

- Đã kiểm trên Docker thật (§18.7): cửa sổ `--since`/`--until` là đoạn kín theo nano giây, nên lần lưu sau bắt đầu ở `tới + 1 ns`.
- Lần lưu dừng **2 giây trước bây giờ** (`MARGIN_NS`). Lý do: dòng được đóng dấu giờ lúc Docker đọc rồi mới ghi vào tệp, nên dòng của
  vài phần giây cuối có thể chưa có trong tệp.
- `keep` nhìn lại đến `T` = bây giờ − 2 s, rồi theo (`docker logs --follow`) từ `T + 1 ns`. Lần theo tự kết thúc khi container dừng.
  Nhờ vậy có cả những dòng container in ra lúc Compose tắt nó.
- Container do lệnh tạo ra: một luồng (`Watcher`) hỏi `docker ps` mỗi giây và theo container mới từ lúc nó được tạo. Một container sống
  2,5 giây rồi bị xoá vẫn được giữ đủ (bài kiểm). `docker ps -a` thấy cả container đã dừng, nên chỉ container được tạo rồi bị **xoá**
  giữa hai lần hỏi (dưới một giây) mới có thể lọt.
- Sau lệnh, mỗi container đã đi được chờ tối đa 30 s cho lần theo kết thúc, rồi tệp được đổi tên thành tệp lưu trữ [từ, bây giờ].
- Chỉ đọc container của đúng dự án: lọc nhãn `com.docker.compose.project` ở `docker ps`, **rồi** đọc lại nhãn từ `docker inspect`. Lý
  do: Docker trên VPS dùng chung với casino.

### 18.4 Không bao giờ cản đường lệnh

- Lệnh chạy **đúng một lần**, dù việc giữ log ra sao. Mã thoát của lệnh là mã thoát của script: 127 khi không chạy được lệnh, 128 + số
  tín hiệu khi lệnh chết vì tín hiệu.
  - SIGTERM gửi tới script được chuyển cho lệnh.
  - Ngắt (Ctrl-C) hay mất terminal thì lệnh tự nhận, vì cùng nhóm tiến trình. Script đứng chờ lệnh, không chết trước.
- Không có khoá trong 120 s (lượt lưu đêm đang chạy) ⇒ lệnh chạy không được giữ log, kèm một dòng cảnh báo. Ngược lại, lượt lưu đêm chờ
  `keep` tối đa 1 giờ.
- Ổ (cũng là ổ của DB) còn dưới **5 GiB** trống ⇒ không ghi gì. Không có log nào đáng một ổ đầy.
- Docker không trả lời ⇒ cảnh báo, lệnh vẫn chạy.
- Bất kỳ lỗi nào trước khi lệnh chạy, kể cả lỗi không lường trước, chỉ làm lần đó không giữ log. Mọi lần theo đã khởi động đều bị
  dừng trên mọi đường ra: lần theo một container đang chạy không bao giờ tự kết thúc. `Watcher` không khởi động lần theo nào sau khi
  đã được bảo dừng.
- Không lệnh `docker` nào của script đọc stdin (`stdin=DEVNULL`). Một deploy có thể là kịch bản mà bash đọc qua stdin của ssh: lệnh docker
  đọc stdin sẽ nuốt phần còn lại của kịch bản, đúng bẫy `docker exec -i` đã gặp.
- Lệnh được bọc nhận nguyên stdin và umask mà script nhận. Thư mục lưu trữ được khoá bằng mode của chính nó, không bằng umask, vì
  rollout sẽ thừa hưởng umask.
- Chỉ log của production được giữ. Rollout của staging, đo tải và các bài diễn tập không được bọc.

### 18.5 Số đo thật (VPS, 11/12, chỉ đọc)

Log 24 giờ của từng container, nén `gzip -6`:

| Container | Dòng | Thô | Nén | Ghi chú |
|---|---:|---:|---:|---|
| postgres | 199.299 | 19,8 MB | 3,7 MB | đọc mất 3,8 s; 191.882 dòng là dòng tiếp của câu chậm |
| gamehost-blue | 248.503 | 107,9 MB | 9,5 MB | 21 giờ; đọc mất 2,2 s |
| gamehost-green | 29.669 | 12,9 MB | 1,1 MB | mới chạy 3 giờ, tức ≈ 100 MB thô mỗi ngày |
| worker | 17.456 | 7,4 MB | 0,52 MB | 17.291 Information, 186 Warning, 0 dòng không phải JSON |
| api | 13.014 | 5,0 MB | 0,19 MB | |
| admin | 2.886 | 1,2 MB | 45 KB | |
| caddy | 130 | 36 KB | 5 KB | |
| migrator | 15 | 52 KB | 7 KB | |

- **Đĩa:** ≈ 15 MB nén mỗi ngày, tức ≈ 210 MB cho 14 ngày (kế hoạch ước 50 MB/ngày). Ổ lúc đo: 87 GB, dùng 69 GB, trống 18 GB (80 %).
- **RAM:** không thêm container nào.
  - Mỗi lần theo (`docker logs --follow`) tốn ≈ 23 MB (đo trên máy viết code). 6–8 lần theo trong lúc deploy ≈ 150–190 MB, chỉ trong
    vài phút của lần deploy.
  - Lượt lưu đêm đọc tuần tự từng container.
- **Thời gian deploy:** ước dài thêm tối đa khoảng 10 s, là lúc đọc lại từng container từ lần lưu đêm trước (24 giờ của postgres đọc
  mất 3,8 s, của một màu gamehost 2,2 s). Phải đọc cả container sẽ còn lại (postgres, caddy), vì trước khi lệnh chạy không biết
  container nào sẽ bị tạo lại.

### 18.6 Khác kế hoạch

- Kế hoạch ghi "`rollout.sh` lưu log container cũ trước khi tạo lại". Thực tế bọc **cả** rollout trong `deploy.sh` và lần đổi màu trong
  `switch.sh`. Lý do:
  - một chỗ phủ được mọi container mà rollout tạo lại hay xoá, kể cả màu gamehost do `gamehost.sh` dựng và màu không lên được bị
    `rm -sf`;
  - giữ được cả các dòng lúc tắt;
  - `rollout.sh` và `gamehost.sh` không đổi một dòng nào. Năm bộ kiểm chép hai tệp này vào sandbox: `test_load_chaos`,
    `test_migrator_drill`, `test_stage`, `test_switch_drill`, `test_gamehost`.
- Giữ 14 ngày, không phải 7 như §7.3 đề xuất: kế hoạch được duyệt ghi 14.

### 18.7 Kiểm chứng

- `tools/test_platform_logs.py`, 22 bài, chạy với một docker giả. Docker giả có container của nhiều dự án, dòng và thời điểm của từng
  container; bài kiểm đổi chúng trong lúc script chạy. `tools/test_switch.py` thêm bài: `switch.sh` chạy dưới `keep` và mã thoát đi qua.
  Chạy trong WSL (Python 3.12.3, như VPS): 29/29. CI chạy chúng qua `unittest discover -s tools`.
- Docker thật 29.1.3 (máy viết code; dự án nháp `pllogs-smoke`, ảnh busybox; VPS chạy 29.9.2):
  - `keep` quanh một lần `up -d` tạo lại container: một tệp lưu trữ, 44 dòng (21 stdout, 21 stderr, 2 dòng lúc tắt). Container mới
    không bị lưu.
  - Một container tạo rồi xoá trong lúc lệnh chạy được giữ cả dòng đầu (stdout) lẫn dòng cuối (stderr).
  - Mã thoát 7 và stdout của lệnh đi qua nguyên vẹn.
  - `save` hai lần liền: lần sau bắt đầu ở `tới + 1 ns`.
  - `search` ra 386 dòng, cả 386 khác nhau, từ dòng đầu tới dòng cuối. Đúng bằng 44 + 171 × 2: không thiếu dòng nào, không dòng nào hai
    lần.
- Đột biến, mỗi phép làm đúng bài của nó đỏ (14/14):
  - bỏ việc đọc lại nhãn dự án;
  - lần lưu bắt đầu 2 s trước chỗ lần trước dừng;
  - đảo phép thử "đã đi";
  - không chạy `Watcher`;
  - lần theo bắt đầu muộn 1 s;
  - dòng tiếp của PostgreSQL mất mức;
  - mã thoát luôn 0;
  - `docker ps` đọc stdin;
  - lần theo đọc stdin;
  - khoá thư mục bằng umask;
  - thư mục theo umask;
  - trước lệnh chỉ bắt lỗi đã lường (`Failed`, `OSError`);
  - `Watcher` chưa khởi động mà vẫn bị chờ (`join`);
  - `prepare` giữ riêng các lần theo nó khởi động.

  Phép "lần theo đọc stdin" lần đầu vẫn xanh: `cat` của lệnh đọc trước khi docker giả kịp khởi động. Đã sửa bài để lệnh đọc muộn
  1 giây, lần chạy lại đỏ.

### 18.8 Lúc deploy (lead, xin chủ trước)

- Cài cron trong crontab của user `deploy`:
  ```
  15 21 * * * cd /opt/platform && python3 -B deploy/scripts/platform-logs.py save platform >> /home/deploy/deploy-state/platform-logs.log 2>&1
  ```
- Chính lần deploy mang B4 đã chạy dưới `keep`, vì `deploy.sh` mới nằm trong checkout. Log của các container nó tạo lại được giữ ngay
  từ lần này.
- Quay lui về một commit trước B4 thì `deploy.sh` cũ không có `keep`: log không được giữ nữa, nhưng các tệp lưu trữ vẫn còn.
- Tắt: xoá dòng cron thì lượt lưu đêm dừng. Muốn deploy cũng thôi giữ log thì phải bỏ dòng `keep` trong `deploy.sh` và `switch.sh`.

---

## 19. Nhập lại TOTP cho thao tác nguy hiểm (B6, V559, 12/12)

Kế hoạch nâng vận hành, mục 3.2 của bản lead casino (chủ duyệt B2–B10 ngày 12/12). Một phiên admin bị chiếm (cookie lộ, máy để mở)
không đủ để làm thao tác nguy hiểm: cần thêm mã TOTP mới.

### 19.1 Cách chạy

- Phiên mang `backoffice.session.elevated_until` (V559). Thao tác nguy hiểm trên phiên chưa nâng ⇒ 403 `step_up_required`, **trước khi
  ghi gì**: không dòng nào đổi, không audit nào của thao tác.
- Trang hỏi mã trong một hộp thoại (`StepUp.tsx`) và gửi `POST /api/admin/step-up {totp}`. Mã được nhận thì trang gửi lại **đúng** yêu
  cầu cũ một lần, cùng thân, cùng mã yêu cầu (`api.guarded`). Nhiều thao tác cùng chờ thì dùng chung một hộp thoại.
- Mã đúng ⇒ `elevated_until = bây giờ + 5 phút` (`StepUp.Lifetime`), chỉ cho phiên đó. Phiên khác của cùng admin không được nâng.
- Hạn so bằng đồng hồ của host (`TimeProvider`), như hạn idle và hạn tuyệt đối của phiên: phiên còn nâng khi `bây giờ < elevated_until`.
- Huỷ hộp thoại ⇒ trang nhận lại câu 403 và nói "Thao tác này cần nhập lại mã TOTP. Chưa nhập mã nên chưa làm gì." (`api.STEP_UP_WORDS`).

### 19.2 Mã chỉ dùng một lần, chung với đăng nhập

- Cùng `Totp.Match` (cửa sổ ±1 bước 30 s) và cùng câu chống phát lại của đăng nhập:
  `UPDATE backoffice.admin_user SET totp_last_step = $2 WHERE id = $1 AND (totp_last_step IS NULL OR totp_last_step < $2)`.
  - Mã vừa đăng nhập không nâng được phiên. Mã đã nâng không đăng nhập được.
  - Nhiều lần dùng một mã cùng lúc (nâng ở hai phiên, đăng nhập) chỉ một lần thắng, nhờ khoá dòng admin.
- Thứ tự khoá: dòng admin trước, dòng phiên sau — như đăng nhập (admin rồi INSERT phiên).
- Phiên đã kết thúc (đăng xuất, hết idle, hết hạn tuyệt đối) hay admin bị khoá ⇒ không nâng. **Mã không bị tiêu**: giao dịch lùi cả lần
  tiêu bước.
- Đoán mã đếm vào ngân sách của đăng nhập (`SignInThrottle`: 10 lần trong 15 phút mỗi tài khoản).
  - Hết ngân sách ⇒ cả nâng lẫn đăng nhập bị từ chối (429 `throttled`), kể cả với mã đúng.
  - Nâng được ⇒ quên các lần sai, như đăng nhập đúng.
- `POST /api/admin/step-up` dùng hạn mức `admin-sign-in` của đăng nhập (20 lần/phút mỗi địa chỉ).

### 19.3 Câu trả lời

| Kết cục | HTTP | `error` |
|---|---|---|
| nâng được | 200 `{until}` | — |
| mã sai | 403 | `bad_totp` |
| mã đã dùng (lúc đăng nhập hay lần trước) | 409 | `totp_used` |
| quá số lần | 429 | `throttled` |
| phiên đã kết thúc, admin bị khoá | 401 | `unauthenticated` |
| thiếu CSRF | 403 | `csrf` |
| thân không đọc được | 400 | `bad_request` |

### 19.4 Audit

- Mỗi lần nhập ghi một `audit.event`:
  - `step_up.success`: target `session:<id>`, chi tiết `{"until": …}`;
  - `step_up.failure` với lý do `throttled`, `disabled`, `totp-unreadable`, `bad-totp`, `totp-replay` hay `session-ended`.
- Mã không bao giờ nằm trong câu trả lời, dòng audit hay dòng log. Bài kiểm đòi cả ba (§19.9).

### 19.5 Thao tác cần nhập lại mã

| Thao tác | Đường |
|---|---|
| Đóng/mở game nhà cái | `POST /api/admin/games/{id}/switch` |
| Đóng/mở game bài | `POST /api/admin/card-games/{id}/switch` |
| Token bot người chơi | `POST /api/admin/telegram-bot/token` |
| Cài đặt cảnh báo vận hành | `POST /api/admin/ops-alerts/` `token`, `enabled`, `bind`, `unbind`, `ping`, `quiet` |
| Cộng/trừ tiền lớn (\|số tiền\| ≥ 100.000.000) | `POST /api/admin/players/{id}/adjust` |
| Duyệt yêu cầu nạp/rút lớn (≥ 100.000.000) | `POST /api/admin/money-adjustments/{id}/decide`, chỉ khi duyệt |
| Cài đặt nạp/rút và ngân hàng | `POST /api/admin/money-requests/settings`, `POST /api/admin/money-requests/banks` |
| Chạy ngay, tạm dừng lịch nén / dọn (B7, §20.2) | `POST /api/admin/background-tasks/{task}/run`, `…/{task}/pause` |

- Không hỏi mã: tin thử cảnh báo (`/ops-alerts/test`), công tắc bot người chơi (`/telegram-bot/enabled`), từ chối yêu cầu nạp/rút,
  cộng/trừ và duyệt dưới ngưỡng, chạy thử và chạy tiếp lịch nén / dọn (B7).
- Ngưỡng `StepUp.LargeAmount` = 100.000.000, tính cả hai chiều. Chọn theo số thật trên prod (12/12, chỉ đọc):
  - admin cộng 1–50 tr (trung vị 10 tr); một lần trừ 55,8 tr;
  - người chơi nạp tới 200 tr; rút ≤ 324.234;
  - trần cài đặt nạp và rút: 500 tr.
- Duyệt: số tiền của yêu cầu đọc trước (`MoneyAdjustmentAdmin.AmountOfAsync`). Số tiền một yêu cầu không bao giờ đổi, nên đọc trước an toàn.

### 19.6 Khác kế hoạch

- Kế hoạch ghi "cài đặt ngân hàng". Làn hỏi mã cả ở cài đặt quy định nạp/rút (bật/tắt, min/max, số chờ): cùng trang, cùng mức nguy hiểm.
- Ngưỡng 100 tr do làn chọn. Kế hoạch chỉ nói "cộng/trừ tiền lớn", không nêu số.
- "Chạy nén/dọn": trang admin chưa có nút nào chạy nén hay dọn (chỉ có lệnh worker trên VPS). B7 (trang tác vụ nền) phải hỏi mã cho nút
  của nó — đã làm (V560, §20.2): Chạy ngay và Tạm dừng hỏi mã; Chạy thử và Chạy tiếp không hỏi.
- Ngoài danh sách đã duyệt, chưa hỏi mã: tạo/sửa giftcode, khoá/đóng tài khoản, cấm game/chat, set kết quả, bias… B9 (bài khai quyền
  endpoint) liệt kê chúng để chủ chọn.

### 19.7 Lược đồ (V559, mốc `20261211130000_SessionStepUp`)

- `ALTER TABLE backoffice.session ADD COLUMN elevated_until timestamptz` (chỉ catalog, không viết lại bảng) và
  `GRANT UPDATE (elevated_until)` cho `backoffice_app`.
- Chỉ host admin dùng bảng này. Không chạm bảng tiền, không lấy khoá nào mà game giữ ⇒ deploy giờ nào cũng được.

### 19.8 Mã

- Host admin:
  - `BackofficeAuth.StepUpAsync` (`StepUpOutcome`, `StepUpResult`); `AdminSession.SteppedUp`, đọc trong `AuthenticateAsync`;
  - `StepUp` (`Lifetime`, `LargeAmount`, `IsLarge`);
  - `AdminHttp.StepUpRefusal` / `StepUpRequired`; `AdminOpsAlertEndpoints.SettingWriterAsync`;
  - `AdminAuthEndpoints` (`/api/admin/step-up`); `MoneyAdjustmentAdmin.AmountOfAsync`.
- Trang: `api.guarded`, `stepUp`, `onStepUp`, `STEP_UP_REQUIRED`, `STEP_UP_WORDS`; `StepUp.tsx` (lớp `su-` trong `index.css`).
- SQL: `V559_session_step_up.sql`.

### 19.9 Kiểm chứng

Mọi bài chạy trên PostgreSQL 18 thật (cụm thử cổng 55433, `PLATFORM_REQUIRE_DATABASE=1`, `skipped: 0`).

- `StepUpEndpointTests` (`Platform.Admin.Tests`): host admin thật qua `AdminOverDatabase`, đăng nhập bằng mật khẩu và mã TOTP thật như
  trang. Bốn bài:
  - `Every_dangerous_write_waits_for_a_code_and_writes_nothing_while_its_neighbours_do_not`: mọi đường ở §19.5 trả 403
    `step_up_required` và không ghi gì (công tắc, bot, cài đặt cảnh báo, lệnh, yêu cầu, quy định, ngân hàng như cũ; audit chỉ có lần tạo
    admin và lần đăng nhập). Các đường lân cận ở §19.5 không hỏi mã. Số tiền đúng bằng 100 tr phải hỏi mã;
  - `The_same_requests_pass_once_the_session_steps_up_and_for_five_minutes_only`: nâng xong, gửi lại đúng các yêu cầu vừa bị từ chối,
    cùng mã yêu cầu, thì qua. Hết 5 phút thì hỏi lại; mã mới mở thêm 5 phút;
  - `The_step_up_answers_its_refusals_by_name_and_a_code_works_once`: mã đăng nhập ⇒ 409, mã sai ⇒ 403, mã kế ⇒ 200 đúng một lần (lần hai
    409; đăng nhập bằng mã đó cũng hỏng); hết ngân sách ⇒ 429, cả với mã đúng và với đăng nhập đúng mật khẩu;
  - `No_answer_audit_row_or_log_line_carries_a_code`: mã sai, mã đúng, mã đã dùng không có trong câu trả lời, dòng audit, dòng log nào.
    Bộ ghi log giữ mọi dòng ở mọi mức, kèm giá trị có cấu trúc và ngoại lệ. Bài đòi nó đã thấy host làm việc: bộ ghi im thì chẳng chứng
    minh gì.
- `BackofficeAuthTests` (`Platform.Identity.Tests`, vai `backoffice_app` như host admin), ba bài mới:
  - `A_step_up_lifts_its_own_session_only_and_for_five_minutes`: chỉ phiên đó được nâng. Còn ở giây cuối, hết đúng ở mốc
    `elevated_until`;
  - `Two_step_ups_and_a_login_racing_one_code_leave_one_winner`: 10 vòng, mỗi vòng nâng hai phiên và một lần đăng nhập cùng lúc với một
    mã ⇒ đúng một bên thắng. Số dòng audit và số phiên khớp kết quả từng vòng;
  - `A_session_that_ended_takes_no_step_up_and_spends_no_code`: phiên đã đăng xuất, phiên hết idle, admin bị khoá ⇒ không nâng. Lần đăng
    nhập sau vẫn dùng được đúng mã đó.
- `BackofficeSchemaTests`: `backoffice_app` UPDATE được `elevated_until`, không INSERT được. `LiveMigrationTests`: V559 trong cả sáu danh
  sách migration.
- Trình duyệt thật (`e2e/stepup-admin-local.mjs`: DB riêng, host admin thật, HTTPS, CSP thật; luồng `e2e/stepup-admin.mjs`): 20/20.
  - Lưu ngân hàng trong hộp ngân hàng thì hộp hỏi mã hiện **trên** nó. Huỷ ⇒ lời "Chưa nhập mã nên chưa làm gì". Mã sai ⇒ "Mã không
    đúng". Mã vừa đăng nhập ⇒ "Mã này vừa dùng". Mã kế ⇒ ngân hàng được lưu. Audit đúng thứ tự `bad-totp`, `totp-replay`, `success`.
  - Đóng Tài Xỉu trong 5 phút sau đó không hỏi mã. Lùi `elevated_until` bằng psql ⇒ lưu giờ yên lặng cảnh báo hỏi lại; Esc ⇒ lời trên
    trang.
  - Ở bề ngang 400 px hộp vẫn vừa. Huỷ không tiêu mã. Không vi phạm CSP, không lỗi trang, không 5xx.
- Đột biến (build `--no-incremental`, khôi phục bằng ghi tệp mới; bản sau khôi phục so khớp từng byte với bản trước đột biến):

  | # | Đột biến | Bài đỏ, lời đỏ |
  |---|---|---|
  | 1 | `StepUpRefusal` luôn null | đường nguy hiểm: "/api/admin/games/100/switch answered 200" |
  | 2 | cửa ghi cài đặt cảnh báo bỏ hỏi mã | đường nguy hiểm: "ops-alerts/token answered 409 no_key" |
  | 3 | bỏ chốt chống phát lại của lần nâng | lời từ chối: "Expected (Conflict, totp_used), Actual (OK, null)" |
  | 3b | như 3 | bài đua cũ (một lần nâng đua một lần đăng nhập): **xanh** ⇒ viết lại thành bài đua hai lần nâng |
  | 3c | như 3 | bài đua mới: "round 0: the step-ups came to SteppedUp and SteppedUp" |
  | 4 | phiên đã nâng không bao giờ hết | 5 phút: "/api/admin/ops-alerts/quiet answered 204" sau mốc hết |
  | 5 | `<` thành `<=` ở mốc hết | phiên của mình: `Assert.False` ở đúng mốc `elevated_until` |
  | 6 | lần nâng không đếm vào ngân sách | lời từ chối: "Expected (TooManyRequests, throttled), Actual (OK, null)" |
  | 7 | phiên đã đăng xuất vẫn nâng | phiên đã kết thúc: "Expected Ended, Actual SteppedUp" |
  | 8 | phiên đã kết thúc vẫn tiêu mã (commit thay rollback) | phiên đã kết thúc: lần đăng nhập sau không dùng được mã |
  | 9 | ngưỡng tính từ trên 100 tr | đường nguy hiểm: "players/…/adjust answered 202" ở đúng 100 tr |
  | 10 | ghi mã vào log (lần nâng và đăng nhập) | không mang mã: 3/3 mã có trong log |
  | 10b | ghi mã vào log, chỉ ở lần nâng | không mang mã: 3/3 mã có trong log |
  | 11 | mã trong lý do audit | không mang mã: `bad-totp-000000` trong audit |
  | 12 | trang nhận mã nhưng không gửi lại yêu cầu (`api.guarded`) | trình duyệt 9/11: "the next code is taken … the bank is saved" — ngân hàng giữ nguyên, hộp ngân hàng không đóng |

  Khôi phục xong: trình duyệt chạy lại 20/20; lượt kiểm cuối build lại cả solution từ đầu và chạy lại mọi bài ở trên (số liệu ở `NHAT-KY.md`, mục B6).

### 19.10 Lúc deploy

- V559 thêm một cột nullable: khoá ACCESS EXCLUSIVE trên `backoffice.session` trong tích tắc. Chỉ host admin dùng bảng.
- Sau deploy, mọi thao tác ở §19.5 hỏi mã: chủ cần ứng dụng xác thực trong tay.

---

## 20. Trang tác vụ nền (B7, V560, 12/12)

Kế hoạch nâng vận hành, mục 4.1 + 2.4 của bản lead casino (chủ duyệt B2–B10 ngày 12/12). Hai việc đêm xoá dữ liệu — nén sổ cái (P7b,
§8) và dọn dữ liệu không tiền (V504, §6.1) — có trang "Hệ thống › Tác vụ nền": chạy thử, chạy ngay, tạm dừng lịch, chạy tiếp lịch.
Trước đây muốn chạy ngoài giờ phải SSH vào VPS gõ lệnh worker, với tên người gõ tay.

### 20.1 Cách chạy

- Mỗi tác vụ một thẻ: trạng thái (đang chạy, chờ, tạm dừng), lịch (bật/tắt theo cấu hình worker, giờ, lần chạy kế), lần chạy gần nhất
  (theo bản ghi của chính tác vụ: `report.compaction_attempt`, `report.retention_run`), ô ghi chú (≤ 200 ký tự), bốn nút.
- Mỗi lần bấm là một lệnh (`report.background_order`) mang mã yêu cầu trang sinh cho lần bấm đó — khoá chống trùng của lệnh:
  - gửi lại cùng mã ⇒ câu trả lời của lần đầu (`replayed`), không ghi gì thêm;
  - mã đó đã là lệnh khác (khác tác vụ, hành động, ghi chú hay người) ⇒ 409 `request_conflict` (DB nói `BGT01`).
- Chạy thử, chạy ngay: lệnh chờ worker (trạng thái 0).
  - Worker (`BackgroundOrderService`, mỗi 5 s) nhận lệnh bằng `FOR UPDATE SKIP LOCKED`, commit việc nhận trước khi chạy.
  - Lượt chạy đi qua đúng cửa của tác vụ — `LedgerCompactor.RunAsync`, `DataRetention.RunAsync` — mang tên "admin:&lt;tên&gt;" của người
    bấm (lấy từ phiên, không gõ tay). Cùng khoá `COMPACT1` / `RETAIN01`: gặp lượt khác đang chạy (lịch, lệnh tay) thì tác vụ từ chối, và
    lệnh ghi đúng lời từ chối đó (`refused` + `lock_held`, `busy`).
  - Nén và dọn chạy song song: lượt nén vài phút không giữ chân lệnh dọn. Mỗi tác vụ tối đa một lượt mỗi lúc trong worker.
  - Bấm lần nữa khi lệnh cùng tác vụ, cùng hành động còn chờ ⇒ gộp vào lệnh đó (6, `merged`): không chạy hai lần.
  - Không worker nào nhận trong 10 phút ⇒ hết hạn (4): admin muốn chạy lúc đó, không phải vài giờ sau.
  - Worker biến mất giữa lượt ⇒ lệnh "mất" (5): nhận hơn 2 phút trước, không phải lượt worker này đang chạy, và không phiên nào giữ khoá
    của tác vụ. Lệnh mất mà sau đó lượt vẫn kết thúc được thì kết quả thật ghi đè.
  - Worker tắt (deploy) giữa lượt ⇒ lượt dừng giữa hai lô (mỗi lô trọn vẹn), lệnh "hỏng" với lời `Stopped: the worker shut down mid-run`.
  - Kết quả ghi vào lệnh: bản tóm tắt nhỏ của chính tác vụ (≤ 2.500 byte, quá thì bỏ danh sách chi tiết). Lỗi chỉ ghi loại lỗi và
    SQLSTATE, không bao giờ lời của ngoại lệ (§14.2).
- Tạm dừng, chạy tiếp: áp ngay trong giao dịch của lệnh (2), hoặc không đổi gì (7: đang dừng mà bấm dừng, không dừng mà bấm chạy tiếp).
  - Tạm dừng là tạm dừng **lịch**: `CompactionService` / `RetentionService` đọc trước mỗi lượt theo lịch, đang dừng thì bỏ qua lượt đó.
    Lệnh chạy ngay vẫn chạy (thử một lượt khi lịch đang dừng). Lượt đang chạy không bị dừng.
  - Không đọc được trạng thái dừng ⇒ bỏ qua lượt (đóng, quy tắc 16), ghi log lỗi.
- Lịch được worker "nói" lên trang lúc khởi động và sau mỗi lượt: bật/tắt, giờ, lần chạy kế. Nói không được thì lịch vẫn chạy.
- Lịch sử: lệnh giữ 30 ngày (worker xoá mỗi giờ, tối đa 500 dòng một lần). Trang hiện 200 lệnh mới nhất trong 30 ngày, 10 lần nén gần
  nhất, lượt dọn mới nhất của mỗi bảng (kể cả chạy thử).

### 20.2 Đường và hỏi mã TOTP (B6)

| Nút | Đường | Hỏi mã |
|---|---|---|
| Chạy thử | `POST /api/admin/background-tasks/{task}/dry-run` | không |
| Chạy ngay | `POST /api/admin/background-tasks/{task}/run` | có |
| Tạm dừng lịch | `POST /api/admin/background-tasks/{task}/pause` | có |
| Chạy tiếp lịch | `POST /api/admin/background-tasks/{task}/resume` | không |

- `{task}`: `compaction` (nén) hay `retention` (dọn). Thân `{requestId, note?}`.
- Ra lệnh: chỉ superadmin, có CSRF. Đọc (`GET /api/admin/background-tasks`): mọi admin đã đăng nhập.
- Hỏi mã chỉ ở hai nút đổi dữ liệu hay đổi lịch xoá. Chạy thử không đổi gì; chạy tiếp đưa lịch về như cấu hình.

### 20.3 Câu trả lời

| Kết cục | HTTP | `error` |
|---|---|---|
| lệnh mới | 200 `{order, replayed: false}` | — |
| gửi lại cùng mã | 200 `{order, replayed: true}` | — |
| chạy ngay, tạm dừng khi phiên chưa nâng | 403 | `step_up_required` |
| không phải superadmin | 403 | `forbidden` |
| thiếu CSRF | 403 | `csrf` |
| tác vụ lạ, hành động lạ | 404 | `task_not_found`, `action_not_found` |
| thân không đọc được, thiếu mã yêu cầu | 400 | `bad_request` |
| ghi chú quá 200 ký tự | 400 | `bad_note` |
| mã yêu cầu của lệnh khác | 409 | `request_conflict` |
| chưa đăng nhập | 401 | `unauthenticated` |

Mọi lời từ chối trả trước khi ghi gì.

### 20.4 Audit

- Mỗi lệnh ghi một `audit.event` `background.order` trong cùng giao dịch: target `background_task:<tác vụ>`, chi tiết
  `{order, action, status, request, note}`, người làm là admin của phiên. Gửi lại và lời từ chối không ghi.
- Lượt chạy mang tên "admin:&lt;tên&gt;" trong bản ghi của chính tác vụ (`compaction_attempt.asked_by`, `retention_run.ran_by`).

### 20.5 Báo hỏng (kênh B1)

- Lượt theo lệnh đi qua đúng cửa của tác vụ, nên hỏng thì các cảnh báo sẵn có của trang Bảo trì báo, và B1 đẩy Telegram: nén hỏng, từ
  chối vì sổ, xong một phần (`compaction_*`, §14), bảng dọn hỏng (`retention_failed`).
- Ba cảnh báo mới, đều mức "chú ý", có lời tiếng Việt ở trang và ở bot (`OpsAlertWords`):
  - `order_waiting`: lệnh chờ quá 15 phút — không worker nào nhận lệnh (worker còn chạy thì lệnh đã hết hạn ở phút 10);
  - `order_lost`: lệnh mất worker giữa chừng, báo trong 24 giờ;
  - `task_paused`: lịch đang tạm dừng. Nó **thay** cảnh báo "lâu không chạy" (`compaction_stale` / `retention_stale`) của chính tác vụ
    đó: lịch dừng thì không chạy là đương nhiên. Với nén, nghĩa là mức chú ý (bot nhắc 12 giờ một lần) thay vì "khẩn" (nhắc 2 giờ một
    lần); với dọn, chú ý thay chú ý nhưng nói đúng lý do. Mọi cảnh báo khác của tác vụ vẫn báo như cũ.
- Chạy tiếp sau nhiều ngày dừng: cảnh báo "lâu không chạy" quay lại tới lượt theo lịch kế tiếp — hoặc bấm Chạy ngay.

### 20.6 Lược đồ (V560, mốc `20261212100000_BackgroundTasks`)

- Vai NOLOGIN `background_task_admin` (kiểm thành viên hai chiều, hạ quyền tường minh) là chủ hàm `report.admin_order_background`
  (`SECURITY DEFINER`, `search_path` cố định; chỉ `backoffice_app` được EXECUTE). Hàm khoá dòng tác vụ trước: hai lệnh của một tác vụ,
  hay một lần dừng đua một lần chạy, đi lần lượt.
- `report.background_task` (hai dòng: 1 nén, 2 dọn): lịch worker nói (`schedule_on`, `schedule_at`, `next_run_at`, `said_at`) và trạng
  thái dừng (`paused_at`, `paused_by`, `pause_note`). CHECK giữ các cặp cột nhất quán.
- `report.background_order`: một dòng mỗi lệnh.
  - `request_id` UNIQUE; CHECK cho từng trạng thái (lệnh nào có `claimed_at` + `worker`, `finished_at`, `outcome` ≤ 4 KB, `error`
    ≤ 500 ký tự; dừng/chạy tiếp chỉ là "áp" hay "không đổi");
  - chỉ mục duy nhất `(task, action) WHERE status = 0`: đích gộp, mỗi tác vụ và hành động tối đa một lệnh chờ;
  - `merged_into` tự tham chiếu `ON DELETE SET NULL`: lệnh gộp sống lâu hơn lệnh nó gộp vào thì mất liên kết, không chặn việc xoá.
- Quyền:
  - `backoffice_app`: đọc hai bảng; ghi chỉ qua hàm;
  - `platform_app` (worker): nói lịch (4 cột), nhận / kết thúc / hết hạn / đánh dấu mất (6 cột trạng thái), xoá lệnh cũ — không bao giờ
    nội dung lệnh, không bao giờ trạng thái dừng;
  - `background_task_admin`: khoá dòng tác vụ, đặt/bỏ dừng (3 cột), chèn lệnh (cột có tên) — không xoá, không sửa trạng thái lệnh.
- Vai mới, hai bảng mới, một hàm, quyền: không khoá nào mà game hay đường tiền giữ ⇒ deploy giờ nào cũng được.

### 20.7 Khác kế hoạch

- Tạm dừng = tạm dừng lịch (đúng §2.4 của bản casino), không dừng lượt đang chạy. Không có nút "dừng ngay": dừng một lượt nén giữa chừng
  vẫn an toàn (mỗi lô trọn vẹn) nhưng chưa ai cần — đợt sau nếu chủ muốn.
- Hỏi mã chỉ ở Chạy ngay và Tạm dừng. Chạy thử và Chạy tiếp không hỏi.
- "Giữ lịch sử 30 ngày" là lịch sử lệnh. Lịch sử lượt chạy đã có ở bản ghi của chính tác vụ (`compaction_attempt`, `retention_run`),
  không thêm bảng thứ ba.
- "Báo qua kênh B1": bằng cảnh báo sẵn có của tác vụ (một cửa duy nhất) cộng ba cảnh báo mới. Không thêm luồng báo riêng cho lệnh.
- Ra lệnh chỉ superadmin (như trang Cảnh báo vận hành); mọi admin đọc được.
- Đợt đầu chỉ nén và dọn, như kế hoạch. Thêm tác vụ = thêm một số vào CHECK của hai bảng và một nhánh trong `BackgroundOrderService`.

### 20.8 Mã

- Worker: `BackgroundOrderService` (`AddBackgroundTasks`), `BackgroundTaskStore`, `BackgroundTasks`, `BackgroundOutcomes`;
  `CompactionService`, `RetentionService` (nói lịch, đọc trạng thái dừng).
- Host admin: `BackgroundTaskAdmin`, `AdminBackgroundTaskEndpoints`. `MaintenanceAdmin` đọc lệnh chờ, lệnh mất, lịch dừng;
  `MaintenanceVerdict.OfOrders`; `OpsAlertWords` (ba lời mới, `TaskNames`).
- Trang: `BackgroundTasks.tsx` (`backgroundtasks.css`, tiền tố `bt-`); `api.getBackgroundTasks`, `api.orderBackground` (qua
  `api.guarded`: hỏi mã rồi gửi lại cùng mã yêu cầu); `Maintenance.tsx` (ba cảnh báo, `TASK_NAMES`).
- SQL: `V560_background_tasks.sql`.

### 20.9 Kiểm chứng

Mọi bài chạy trên PostgreSQL 18 thật (cụm thử cổng 55433, `PLATFORM_REQUIRE_DATABASE=1`, `skipped: 0`).

- `BackgroundTaskTests` (`Platform.Ledger.Tests`, 14 bài):
  - hàm của trang: gửi lại cùng mã ⇒ lệnh cũ; mã của lệnh khác (khác hành động, tác vụ, ghi chú, người) ⇒ `Conflict`, DB nói `BGT01`;
    đúng một dòng audit, đúng người; bấm hai lần ⇒ gộp; dừng / dừng lại / chạy tiếp / chạy tiếp lại ⇒ `done`, `unchanged`, `done`,
    `unchanged`; ghi chú 201 ký tự bị từ chối trước khi ghi gì (và DB tự chặn `23514`);
  - quyền: vai chủ hàm không thành viên, không cờ; hàm chỉ `backoffice_app` EXECUTE; worker không sửa được nội dung lệnh hay trạng thái
    dừng; host admin không chèn được lệnh bằng tay (`42501` cả hai);
  - worker: nhận bỏ qua lệnh đang bị khoá mà không chờ (huỷ sau 5 s thì đỏ); hai worker cùng lúc ⇒ một lần nhận; hết hạn ở 10 phút
    (9 phút 55 giây còn chờ); mất ở 2 phút, trừ lượt đang chạy ở đây hay khoá của tác vụ còn bị giữ; lệnh mất kết thúc được, lệnh đã
    kết thúc thì không; xoá sau 30 ngày, lệnh gộp mất liên kết, lệnh chờ không bao giờ bị xoá;
  - chạy qua cửa thật: chạy thử nén + chạy thử dọn cùng lượt ⇒ bản ghi của tác vụ mang "admin:taskadmin"; chạy ngay của admin khác xoá
    đúng 3 dòng chat cũ; khoá bị giữ ⇒ `refused`/`lock_held` và `busy`; worker tắt giữa lượt ⇒ `Stopped: …`, lô đã commit ở lại;
  - lịch (cả nén và dọn, đồng hồ giả báo mỗi lần lịch chờ): dừng ⇒ tới giờ bỏ qua, nói lần kế, không chạy gì; chạy tiếp ⇒ giờ kế
    chạy, mang tên `worker-schedule`; không đọc được trạng thái dừng (bỏ quyền đọc cột dừng) ⇒ bỏ qua, ghi log một lần.
- `BackgroundTaskEndpointTests` (`Platform.Admin.Tests`, host admin thật, đăng nhập TOTP thật, 2 bài): chạy thử và chạy tiếp qua ngay;
  chạy ngay và tạm dừng trả `step_up_required`, không ghi gì; nâng phiên rồi gửi lại đúng mã yêu cầu thì qua; mọi lời từ chối ở §20.3
  đúng tên; admin không phải superadmin đọc được, không ra lệnh được; audit đúng người, đúng số.
- `StepUpEndpointTests`: thêm chạy ngay và tạm dừng vào danh sách hỏi mã (trạng thái "không ghi gì" đếm cả lệnh và lịch dừng); chạy thử
  và chạy tiếp vào danh sách lân cận.
- `MaintenanceVerdictTests` (+1: ngưỡng 15 phút, 24 giờ, dừng thay "lâu không chạy" của đúng tác vụ, hỏng vẫn báo); `OpsAlertWordsTests`
  (+3 câu); `LiveMigrationTests`: V560 trong cả sáu danh sách.
- Đột biến (build `--no-incremental`, khôi phục bằng ghi tệp mới, so từng byte với bản trước đột biến): xem `NHAT-KY.md` mục B7.

### 20.10 Lúc deploy

- Không cần làm gì thêm: worker nói lịch lên trang lúc khởi động; mặc định không tác vụ nào bị dừng.
- Lần deploy đầu: hai dòng tác vụ chưa có lịch cho tới khi worker mới khởi động (trang ghi "worker chưa báo").

---

## 21. Trang nhật ký kiểm toán (B8, 12/12)

Kế hoạch nâng vận hành, mục 3.3 của bản lead casino ("một trang xem audit chung, có lọc"). Mọi thao tác qua admin đã ghi `audit.event`
với người lấy từ phiên (V030 trở đi); trước B8 chỉ xem được phần nhắm vào một người chơi (tab Audit ở trang chi tiết người chơi), mục
menu "Nhật ký kiểm toán" còn là trang "Pha sau".

### 21.1 Trang

- Hệ thống › **Nhật ký kiểm toán**: mọi sự kiện, mới nhất trước, giờ Việt Nam. Mỗi dòng: thời gian, người, hành động (chữ Việt theo nhóm
  + mã gốc), đối tượng, chi tiết rút gọn, IP. Bấm dòng ⇒ chi tiết JSON đầy đủ.
- Lọc (một hay nhiều cùng lúc):
  - **Người**: một admin, hay "Không rõ người" — sự kiện không có admin (đăng nhập sai bằng tên không có, lần tạo đầu);
  - **Hành động**: một mã (`login.success`), hay một nhóm — phần trước dấu chấm đầu, kể cả dấu chấm (`login.` gồm `login.success`,
    `login.failure`, không gồm `loginbot.set`);
  - **Đối tượng**: loại (phần trước dấu hai chấm: `player`, `game`, `username`…), và mã nếu cần — khi có mã thì khớp **chính xác**
    (`player:12` không gồm `player:120`);
  - **Từ ngày / Đến ngày**: ngày nghiệp vụ giờ Việt Nam, tính cả hai đầu. Ngày đổi sang mốc UTC ở một chỗ duy nhất
    (`BusinessCalendar.StartOf`): ngày D là [00:00 D, 00:00 D+1) giờ VN.
- Bấm vào người, hành động hay đối tượng trong bảng ⇒ lọc theo nó (giữ các lọc khác).
- Trang đầu kèm số sự kiện khớp và danh sách giá trị cho các ô lọc (mọi hành động, mọi loại đối tượng, mọi admin — kể cả admin chưa làm
  gì —, số sự kiện không rõ người, tổng). "Xem thêm" đọc trang kế: theo id giảm dần, trang sau bắt đầu ngay dưới dòng cuối của trang
  trước — không trùng, không sót, kể cả khi có sự kiện mới chen vào giữa hai lần đọc.
- Mỗi lần đọc là một snapshot (`REPEATABLE READ`): dòng, số khớp và danh sách giá trị nói cùng một thời điểm.
- Chỉ đọc: `audit.event` chỉ-thêm với mọi vai runtime (V030: `backoffice_app` được `SELECT` + `INSERT` cột có tên, không `UPDATE`,
  không `DELETE`, không tự đặt `occurred_at`). Trang không ghi audit khi đọc.

### 21.2 Đường và câu trả lời

`GET /api/admin/audit?actor=&action=&target=&kind=&from=&to=&before=&limit=`

| Tham số | Nghĩa | Sai thì |
|---|---|---|
| `actor` | id admin, hay `none` | 400 `bad_actor` |
| `action` | mã, hay nhóm kết thúc bằng dấu chấm (`^[a-z0-9_.]{1,64}$`) | 400 `bad_action` |
| `target` | đối tượng chính xác (≤ 200 ký tự) | 400 `bad_target` |
| `kind` | loại đối tượng (`^[A-Za-z0-9_.-]{1,64}$`, không có dấu hai chấm) | 400 `bad_kind` |
| `from`, `to` | `yyyy-MM-dd`, ngày nghiệp vụ VN, `from ≤ to` | 400 `bad_range` |
| `before` | id sự kiện: trang sau dòng đó | 400 `bad_page` |
| `limit` | 1–200, mặc định 100 | 400 `bad_page` |

- Ô trống = không lọc. Một tham số gửi hai lần ⇒ 400 `bad_request`.
- Lọc không đọc được thì **từ chối theo tên**, không bao giờ bỏ qua: bỏ qua thì trang hiện cả những sự kiện người ta muốn loại.
- Chưa đăng nhập ⇒ 401 `unauthenticated`. Không phải superadmin ⇒ 403 `forbidden`.
- 200: `{rows, next, matched, facets}`; `next` = id để hỏi trang kế (null ở trang cuối); `matched`, `facets` chỉ có ở trang đầu.

### 21.3 Quyền

Chỉ superadmin đọc: sự kiện mang IP của admin và tên gõ ở lần đăng nhập sai (có thể là mật khẩu gõ nhầm ô). Tab Audit ở trang chi tiết
người chơi giữ luật cũ (mọi admin đọc, IP chỉ superadmin) — nó chỉ có sự kiện nhắm vào người chơi đó.

### 21.4 Lược đồ

Không migration. `audit.event` (V030) đã có chỉ mục theo thời gian, theo người (V030) và `(target, id DESC)` (V540). Prod 12/12 (chỉ
đọc): 363 sự kiện, 144 kB, 48 mã hành động, 17 loại đối tượng, khoảng 10 sự kiện/ngày ⇒ mọi câu lọc đọc trọn bảng vẫn rẻ.

### 21.5 Khác kế hoạch

- Phần **tuỳ chọn** của kế hoạch (mỗi ngày gửi mã băm chuỗi audit vào chat vận hành, làm mốc ngoài máy) **chưa làm**, chờ chủ quyết: cần
  thêm chuỗi băm cho `audit.event` (bảng niêm phong, việc niêm phong và việc kiểm hằng ngày, cảnh báo khi chuỗi gãy) và bot vận hành B1
  đã bật mới có chỗ gửi.
- Không có ô tìm chữ tự do (bản casino ghi "lọc và tìm"): bốn ô lọc của kế hoạch đã đủ cho 48 mã hành động hiện có.
- Chỉ superadmin (§21.3).

### 21.6 Mã

- `Backoffice/AuditAdmin.cs` (`AuditQuery`, `AuditPage`, `AuditLine`, `AuditFacets`, `AuditRefusal`, `RefusalOf`); `Platform.Admin/
  AdminAuditEndpoints.cs` (`QueryOf`, `ErrorOf`).
- Trang: `Audit.tsx` (`actionWords`: chữ Việt theo nhóm), `audit.css` (tiền tố `au-`), `api.getAudit`.

### 21.7 Kiểm chứng

PostgreSQL 18 thật (cụm thử cổng 55433, `PLATFORM_REQUIRE_DATABASE=1`, `skipped: 0`):
- `AuditAdminTests` (4 bài): mỗi lọc riêng và cùng lúc trên 7 sự kiện có giờ đặt sẵn (một ở 23:59:59,999999 VN ngày 11/12, một ở 00:00
  ngày 12/12; nhóm `login.` không gồm `loginbot.set`; `player:12` không gồm `player:120`); danh sách giá trị (kể cả admin chưa làm gì);
  trang nối trang không trùng không sót, trang vừa đủ thì không có trang kế, chỉ trang đầu có số đếm; truy vấn sai bị từ chối trước khi
  đọc; vai `backoffice_app` chỉ thêm được vào nhật ký (`UPDATE`, `DELETE` ⇒ `42501`).
- `AuditEndpointTests` (host admin thật, đăng nhập TOTP thật): lần tạo admin và lần đăng nhập của chính phiên có trong nhật ký, đúng người;
  mọi lọc qua URL; mọi lời từ chối đúng tên; admin không phải superadmin 403; chưa đăng nhập 401.
- Đột biến: xem `NHAT-KY.md` mục B8.

### 21.8 Lúc deploy

Chỉ host admin đổi; không migration, không bước tay.

---

## 22. Khai quyền từng endpoint admin (B9, 12/12)

Kế hoạch nâng vận hành, mục 3.1 của bản lead casino, **bản nhẹ** chủ đã chốt: "một bài kiểm liệt kê mọi endpoint admin; endpoint nào
chưa khai mức quyền (đọc, ghi, superadmin, cần step-up) thì bài đỏ". Vai trò nhiều bậc chưa làm, vì hiện chỉ có một admin.

### 22.1 Khai báo

Mỗi endpoint dưới `/api/admin` khai đúng một mức, ngay cạnh lệnh `Map…` của nó (`AdminAccess.cs`):

```csharp
app.MapPost(SwitchPath, SetSwitchAsync).Access(AdminLevel.SuperadminWrite, AdminStepUp.Always).RequireRateLimiting(AdminHttp.AddressPolicy);
```

| `AdminLevel` | Ai gọi được | CSRF |
|---|---|---|
| `Open` | không cần phiên — chỉ đăng nhập | không (chưa có phiên thì chưa có mã) |
| `Read` | mọi admin đã đăng nhập | không |
| `Write` | mọi admin đã đăng nhập | có |
| `SuperadminRead` | superadmin | không |
| `SuperadminWrite` | superadmin | có |

`AdminStepUp`: `Never`; `Always` — mọi yêu cầu đều cần phiên đã nâng (B6, §19), trả 403 `step_up_required` trước khi đọc thân;
`Sometimes` — chỉ một số yêu cầu, theo điều kiện riêng của endpoint (số tiền lớn, vài hành động).

Khai báo **không tự chặn**: handler vẫn tự kiểm phiên, vai trò, CSRF, mã TOTP như trước, không dòng chặn nào đổi. Bài kiểm (§22.2) giữ
khai báo khớp với việc handler làm.

### 22.2 Bài kiểm (`AdminAccessTests`, host admin thật + PostgreSQL thật)

1. Mọi endpoint dưới `/api/admin` (đọc từ bảng định tuyến của chính host, mỗi phương thức một dòng) khai **đúng một** `AdminAccess`:
   - `GET` thì là mức đọc, phương thức khác thì là mức ghi; `Open` chỉ cho `POST /api/admin/login`;
   - hỏi mã chỉ ở mức ghi; danh sách `Sometimes` đúng ba endpoint đã biết (§22.3);
   - bài đòi thấy ít nhất 240 endpoint, và đòi đúng mức của vài endpoint biết trước.
2. Gửi từng endpoint đúng những yêu cầu khai báo nói nó phải từ chối:
   - chưa đăng nhập ⇒ 401 `unauthenticated` (trừ đăng nhập);
   - superadmin **không** gửi mã CSRF ⇒ 403 `csrf` ở mọi lệnh ghi; lệnh đọc thì cho qua;
   - superadmin có CSRF nhưng phiên chưa nâng ⇒ 403 `step_up_required` ở mọi endpoint `Always`;
   - admin không phải superadmin (vai `viewer`, có CSRF) ⇒ 403 `forbidden` ở mọi endpoint superadmin; endpoint cho mọi admin thì cho qua.
   - Tham số đường dẫn: số ở chỗ ràng buộc `int`/`long`, chữ ở chỗ khác. Tham số handler đọc từ query: điền theo kiểu, để yêu cầu không
     bị bước bind từ chối trước khi tới phần kiểm của handler.
   - Không yêu cầu nào ghi gì: mỗi yêu cầu hoặc bị từ chối trước khi handler đọc thân, hoặc là lệnh đọc, hoặc mang thân `null` mà không
     lệnh ghi nào nhận. Đăng xuất gửi sau cùng, vì nó kết thúc phiên mang nó.
   - `Sometimes` không gửi thử chung (điều kiện là của endpoint): `StepUpEndpointTests` và `BackgroundTaskEndpointTests` chứng minh từng
     điều kiện.

### 22.3 Bảng hiện tại (12/12)

243 endpoint. Mọi mức khai **đúng như mã đang chạy** (đo bằng chính bài ở §22.2), không quyền nào đổi:

| Mức | Số | Gồm |
|---|---|---|
| `Open` | 1 | đăng nhập |
| `Read` | 105 | mọi trang đọc khác |
| `SuperadminRead` | 8 | nhật ký kiểm toán; ba trang Aviator (bảng, ngày, một ván); mã giftcode, tệp CSV mã, người dùng mã; giftcode của một người chơi |
| `Write` | 3 | đăng xuất, nhập lại mã TOTP, xem trước bản cài đặt bot |
| `SuperadminWrite` · `Always` | 11 | đóng/mở game nhà cái và game bài; token bot người chơi; sáu cài đặt cảnh báo vận hành; cài đặt nạp/rút và ngân hàng |
| `SuperadminWrite` · `Sometimes` | 3 | cộng/trừ tiền (từ 100 tr); duyệt yêu cầu nạp/rút (duyệt từ 100 tr); lệnh tác vụ nền (chạy ngay, tạm dừng) |
| `SuperadminWrite` · `Never` | 112 | §22.4 |

Sau đó B10 (§23.5) thêm 5 endpoint lịch bảo trì: 1 `Read`, 4 `SuperadminWrite` · `Always`, nâng tổng lên 248.

### 22.4 Lệnh ghi chỉ superadmin, chưa hỏi mã — chủ chọn

B6 hẹn B9 liệt kê các lệnh ghi chưa hỏi mã TOTP để chủ chọn (§19.6). Theo nhóm:

| Nhóm | Số | Endpoint |
|---|---|---|
| Tài khoản người chơi | 12 | khoá, mở khoá, đăng xuất hộ, đổi mật khẩu, đổi tên, đóng vĩnh viễn, cấm game (+ gỡ), cấm chat (+ gỡ), nhãn, gỡ SĐT |
| Giftcode | 5 | tạo chiến dịch, thêm mã, trạng thái, sửa cài đặt, thu hồi một mã |
| Can thiệp kết quả game | 60 | đặt/huỷ kết quả 14 game (kể cả điểm nổ Aviator); auto thua (nhà cái, slot, cc30); lệnh nổ hũ (nhà cái, Keno, Bắn Cá, Trên Dưới); bias, set bài, set thắng (Poker, Chắn, Cờ Úp, game bài); lệnh lượt slot, cc30; RTP Bắn Cá; X2 thua %; lá Trên Dưới; tiền hũ Trên Dưới |
| Huỷ ván, đóng bàn | 3 | huỷ – hoàn ván game bài, huỷ – hoàn ván Cờ Úp, đóng bàn game bài |
| Bot và bàn ảo | 13 | lưu, huỷ bản cài đặt bot; đám đông Tài Xỉu; bot game bài (dừng hết, một game); bot Poker, Cờ Úp, slot, Trên Dưới, Bắn Cá; cài đặt Chắn (bias, bot); bảng ảo slot, Bắn Cá |
| Sảnh | 17 | đăng, thu hồi tin; lịch tin; tin tự động, thư tự động; chữ chạy (thêm, sửa, xoá, đổi chỗ); gửi thư; banner (thêm, ảnh, sửa, đổi chỗ, xoá); link CSKH |
| Khác | 2 | tin thử cảnh báo vận hành, công tắc bot người chơi (B6 đã chọn không hỏi) |

Mỗi nhóm thêm hỏi mã chỉ là thêm `AdminHttp.StepUpRefusal` vào handler và đổi khai báo sang `Always` (hay `Sometimes`). Bài §22.2
đỏ nếu chỉ đổi một trong hai.

### 22.5 Khác kế hoạch

- Bài không chỉ đòi "có khai báo": nó gửi thử từng endpoint để khai báo không nói dối (kế hoạch chỉ đòi "chưa khai thì đỏ").
- Bài nằm ở `Platform.Admin.Tests`, không ở `Platform.Architecture.Tests`: phải dựng host thật để đọc bảng định tuyến và gửi thử; bài kiến
  trúc chỉ đọc mã nguồn.
- Khai báo không tự chặn (§22.1): không đổi hành vi nào của host. Muốn khai báo tự chặn thì phải dời phần kiểm của 243 handler vào một
  bộ lọc chung — việc lớn hơn bản nhẹ.

### 22.6 Thêm endpoint mới

Gắn `.Access(…)` ngay cạnh `Map…`. Quên khai, khai hai lần, khai sai phương thức, hay khai khác việc handler làm ⇒ `AdminAccessTests`
đỏ, nói rõ endpoint nào, ai gửi, nhận gì, khai gì.

### 22.7 Kiểm chứng

- `AdminAccessTests` 2/2 (cụm thử cổng 55433, `PLATFORM_REQUIRE_DATABASE=1`, `skipped: 0`); khoảng 740 yêu cầu, chừng 30 giây.
- Đột biến: xem `NHAT-KY.md` mục B9.

### 22.8 Lúc deploy

Chỉ host admin đổi, không đổi hành vi; không migration, không bước tay.

---

## 23. Lịch bảo trì (B10, V561, 12/12)

Kế hoạch nâng vận hành, **bản nhẹ** chủ đã chốt: "lịch đóng/mở game dùng lại cơ chế đóng êm hiện có; chữ chạy sảnh báo trước; chế độ
bảo trì toàn site trả `503`, client sẽ tự hiện câu bảo trì sẵn có; danh sách được vào là các tài khoản `admingame*`; ràng buộc EXCLUDE
chống chồng lịch". Lead sửa hai chỗ:
- danh sách được vào là bảng tường minh, không theo tiền tố tên (luật 5);
- chỉ cắt đăng nhập của người chơi (kind 1), để đăng nhập của bot sống.

Ba câu còn chờ chủ, đang làm theo mặc định của lead:
- Q1 = A: đăng nhập bị từ chối thì hiện hộp thoại có giờ mở lại;
- Q2 = KHÔNG: bảo trì toàn site không tự đóng game;
- Q3: chữ chạy báo trước 2 giờ.

Thay đổi so với lời chốt ghi ở §23.7.

### 23.1 Bảng và ràng buộc (V561)

| Thứ | Là gì |
|---|---|
| `game.maintenance_window` | Một lịch một dòng: một game (`game_id`) hay cả site (`game_id` NULL), từ `starts_at` tới `ends_at` (tối đa 7 ngày). Ghi chú 1–200 ký tự hoặc để trống. Có ai đặt, ai huỷ. Tiến độ do worker ghi: `began_at`, `closed_switch` (lịch game: lần đóng đó có đổi công tắc không), `ended_at`. Khoá chống trùng `request_id`: trang sinh một mã cho mỗi lần bấm |
| `ex_maintenance_window_overlap` | EXCLUDE: hai lịch cùng đích (cùng một game, hoặc cùng là cả site) không được chồng giờ. Chỉ xét lịch **còn hiệu lực**: chưa huỷ, hoặc đã huỷ khi đang chạy mà worker chưa kết thúc (công tắc của game còn chờ chính lịch đó mở lại). Đích là một `int4range` một điểm (-1 là site), nên không cần `btree_gist`. Lịch nối đuôi được phép (12:00 kết thúc, 12:00 bắt đầu), vì `tstzrange` là khoảng nửa mở |
| `game.maintenance_pass` | Danh sách người được vào khi cả site bảo trì. Tường minh, chỉ người chơi thật (`kind = 1`, khoá ngoại `(player_id, kind)`), không bao giờ là bot hay tên đám đông. Seed **đúng tên** `admingame`, `admingame2`, `admingame3`, `admingame4`, không theo mẫu: `admingame5` hay `xadmingame` không được vào. Tài khoản test (`leadqa…`, `e2e…`) không có sẵn; chủ tự thêm nếu muốn |
| `identity.login.revoke_reason` 9 | Đăng nhập kết thúc vì bảo trì (`LoginEnd.Maintenance`). Bản build chưa biết số 9 thì đọc nó là "đã kết thúc" |
| vai `maintenance_admin` | `NOLOGIN`, không thành viên theo cả hai chiều (migration kiểm và dừng nếu sai). Là chủ bốn hàm `SECURITY DEFINER` mà trang gọi (`backoffice_app`): tạo lịch, huỷ lịch, thêm người vào danh sách, bỏ người khỏi danh sách. Trang ghi audit trong cùng giao dịch |

Lỗi của các hàm:
- `MNT01`: cùng mã yêu cầu nhưng lịch khác.
- `MNT02`: giờ bắt đầu không sau bây giờ.
- `MNT03`: kết thúc không sau bắt đầu, hoặc dài quá 7 ngày.
- `MNT04`: game không có công tắc.
- `MNT05`: không có lịch đó.
- `MNT06`: không có người chơi tên đó (bot và tên đám đông không tính).
- `23P01`: chồng lịch (EXCLUDE).

Worker (`platform_app`) chỉ ghi tiến độ (`began_at`, `closed_switch`, `ended_at`); không bao giờ ghi nội dung lịch, cũng không huỷ lịch.
Mọi phán đoán giờ (worker, đăng nhập, trang) theo đồng hồ của DB.

### 23.2 Worker (`MaintenanceWindowService`, 15 giây một lượt)

Mỗi lịch xử trong một giao dịch riêng, khoá dòng và đọc lại. Vì vậy một lượt chạy lặp, hay hai worker chạy cùng lúc khi deploy, không làm
thêm được gì.

1. **Kết thúc lịch game đã hết** (tới giờ kết thúc, hoặc bị huỷ khi đang chạy). Game chỉ được mở lại khi **chính lịch đó** đã đóng nó
   **và** công tắc vẫn đóng với `changed_by = schedule:<id>`. Game admin đã mở tay, hay đóng lại tay, thì để nguyên.
2. **Bắt đầu lịch game tới giờ.** Game đóng qua đúng cửa công tắc (`GameSwitchStore.ToggleAsync`), như khi admin bấm đóng: không mở ván
   mới, ván đang chơi chơi tiếp (đóng êm). Game đã đóng sẵn thì không đụng; lịch ghi nhớ là nó không đóng game, nên hết lịch cũng không
   mở. Ghi chú công tắc:
   - lúc đóng: "Lịch bảo trì (#id)", hoặc "Lịch bảo trì: <ghi chú> (#id)";
   - lúc mở lại: "Hết lịch bảo trì (#id)".

   Bước 1 chạy trước bước 2, nên hai lịch nối đuôi trên cùng một game được mở rồi đóng lại ngay trong cùng một lượt.
3. **Lịch cả site.** Worker ghi lúc bắt đầu và lúc kết thúc. Trong khi lịch chạy (tính theo đồng hồ, kể cả khi chưa lượt nào ghi bắt
   đầu), worker cắt mọi đăng nhập còn sống của người chơi (kind 1) không có trong danh sách:
   - một câu lệnh đặt `revoke_reason = 9`, khoá dòng theo id tăng dần;
   - sau `COMMIT` báo các host (`LoginsEnded`, lý do `Maintenance`) để đóng socket; host vẫn quét định kỳ phòng mất báo;
   - bot (kind 2) và tên đám đông (kind 3) không bao giờ bị cắt: bot không đăng nhập lại (`BotLoginKeeper`), và quỹ bot game bài cần
     đăng nhập của nó còn sống.
4. **Lịch hết giờ mà worker chưa chạy qua lần nào** được đánh dấu "bị lỡ" và không đụng game.

Worker không chạy thì game đóng lâu hơn, không bao giờ mở sớm (luật 16). Lượt hỏng thì ghi log Error, lượt sau làm lại.
Log mỗi lượt có làm gì: `Maintenance schedule: N game(s) closed, N found closed, N reopened, N left as they are; site windows N begun,
N ended; N missed; N login(s) revoked`.

### 23.3 Đăng nhập khi cả site bảo trì

- Người không có trong danh sách đăng nhập bằng mật khẩu khi một lịch cả site đang chạy (theo đồng hồ DB) thì bị **từ chối, dù worker có
  chạy hay không**. Phép kiểm chạy dưới khoá dòng người chơi, trong cùng giao dịch tạo đăng nhập, **sau** phép kiểm mật khẩu: sai mật khẩu
  vẫn chỉ nghe "sai mật khẩu".
- Câu trả lời là thân `status: 404` với `data.message` = "Hệ thống đang bảo trì đến HH:mm ngày dd/MM. Vui lòng quay lại sau." (giờ Việt
  Nam, qua `BusinessCalendar`). Client hiện nó thành hộp thoại (LoginPopup.ts:491-504), và nút đăng nhập dùng lại được.
- Người đang chơi: worker cắt đăng nhập ⇒ host gửi LogOut lý do 0 (im lặng, về màn đăng nhập). Lý do 1 "bị xoá khỏi hệ thống" nghe như bị
  phạt. Socket đăng nhập lại bằng token cũ thì nhận "Phiên đăng nhập đã kết thúc do bảo trì hệ thống. Vui lòng đăng nhập lại sau."
- Đăng ký không bị chặn (đăng ký đã đóng). Người trong danh sách đăng nhập và chơi như thường.

### 23.4 Chữ chạy sảnh

Lịch đang chạy, hoặc sẽ bắt đầu trong 2 giờ tới (`MaintenanceWords.NoticeLead`, Q3), thì được đặt **trước** các dòng admin soạn. Host đọc
mỗi lượt chữ chạy, theo đồng hồ DB. Lịch huỷ hay đã hết thì thôi báo. Câu, theo giờ Việt Nam:
- "Hệ thống sẽ bảo trì từ 10:00 đến 12:30 ngày 13/12. Mong bạn thông cảm!" / "Hệ thống đang bảo trì đến 12:30 ngày 13/12. Mong bạn thông
  cảm!";
- "Sâm Lốc sẽ tạm đóng để bảo trì từ 10:00 đến 12:30 ngày 13/12." / "Tài Xỉu đang tạm đóng để bảo trì đến 12:30 ngày 13/12.";
- lịch qua ngày thì ghi ngày ở cả hai mốc.

Tên game lấy theo lịch sử sảnh (`HistoryWords.ServiceOf`). Ba game nó chưa đặt tên được `MaintenanceWords.NameOf` tự đặt: 302 "Lô Đề",
303 "Lô Đề Nhanh", 426 "Poker AOF". Game không ai đặt tên thì ghi "Game #id", không bao giờ ghi sai tên. Mỗi dòng ≤ 100 ký tự (bài kiểm
đi qua đủ 60 game production).

### 23.5 Trang admin (Hệ thống › Lịch bảo trì)

- **Đặt lịch:** chọn "một game" hay "toàn hệ thống (chặn đăng nhập)", giờ bắt đầu và kết thúc (giờ Việt Nam), ghi chú tuỳ chọn (chỉ
  admin thấy).
- **Huỷ lịch** (trước giờ bắt đầu thì lịch không chạy) / **Kết thúc ngay** (đang chạy thì worker kết thúc ở lượt kế, vài giây).
- **Danh sách được vào:** thêm theo tên đăng nhập, bỏ từng người. Cột "TK thử" đánh dấu tài khoản test. Dưới danh sách là 50 người chưa
  có trong danh sách, kèm tổng số.
- **Trạng thái lịch:** Sắp tới · Đang diễn ra · Đang kết thúc · Đã xong · Bị lỡ · Đã huỷ. Trang hiện lịch đang chạy, lịch sắp tới và lịch
  đã qua trong 30 ngày.
- Đọc: mọi admin (`Read`). Bốn lệnh ghi: chỉ superadmin, có CSRF, **luôn hỏi mã 6 số** (`SuperadminWrite · Always`, B6).
- Audit: `maintenance.window.create`, `maintenance.window.cancel` (đối tượng `maintenance_window:<id>`); `maintenance.pass.add`,
  `maintenance.pass.remove` (đối tượng `player:<id>`).

Endpoint `/api/admin/maintenance-schedule`:

| Endpoint | Trả |
|---|---|
| `GET` | bảng lịch + danh sách |
| `POST …/windows` | 200 `{window, replayed}`; 400 `bad_request` · `bad_note` · `starts_past` · `bad_period` · `no_game`; 409 `request_conflict` · `overlaps` (kèm lịch bị chồng) |
| `POST …/windows/{id}/cancel` | 200 `cancelled` · `already_cancelled` · `already_over`; 404 `window_not_found` |
| `POST …/passes` | 200 `added` · `unchanged`; 400 `bad_request`; 404 `player_not_found` |
| `POST …/passes/{id}/remove` | 200 `removed` · `unchanged` |

Bảng khai quyền của B9 (§22.3) có thêm 5 endpoint: 1 `Read` và 4 `SuperadminWrite · Always`, nâng tổng lên 248.

### 23.6 Giới hạn đã biết

- Đóng game và cắt đăng nhập trễ tới 15 giây (một lượt worker). Phép chặn đăng nhập thì đúng giờ, vì đọc đồng hồ DB ở mỗi lần đăng nhập.
- Hai lịch nối đuôi trên cùng game: lượt worker mở lại rồi đóng ngay, để hở vài mili giây. Một ván có thể mở trong khe đó rồi chơi tiếp
  (đóng êm).
- Lịch game không đụng game admin đã đóng sẵn, cũng không mở game admin đổi tay giữa chừng. Admin muốn mở thì mở tay.

### 23.7 Khác kế hoạch

1. **Không trả HTTP 503.** Đọc mã client thì thấy:
   - Bản web đăng nhập qua `getTime` (`GameHTTPNetwork.sendSimpleGET`) rồi `AuthenHandler`. Mọi lỗi HTTP ở hai bước này thành câu chung "Có
     lỗi xảy ra trong quá trình đăng nhập / Vui lòng thử lại" (GameHTTPNetwork.ts:44-58, LoginPopup.ts:334-350, AuthenHandler.ts:41-43 →
     LoginPopup.ts:302-312).
   - Câu sẵn có "Máy chủ đang bảo trì,xin vui lòng quay lại sau" chỉ hiện ở các lệnh khác của `GameHTTPNetwork`, khi HTTP ≥ 400 **và** thân
     có `status` 503. Nhánh đó không gọi callback nào (GameHTTPNetwork.ts:130, 180, 234, 292, 344, 411), nên màn đang chờ không bao giờ
     nhận được trả lời. Ở đường đăng nhập bản native (LoginPopup.ts:325-329), nút đăng nhập chết luôn vì `is_logging` kẹt
     (LoginPopup.ts:215-216).

   Vì vậy đăng nhập trả `status: 404` kèm câu của ta, có giờ mở lại (§23.3).
2. **Q1 = A làm bằng `status 404`** thay cho `status 1` + `type 1` như lời đề xuất. Hai cách cùng hiện hộp thoại chữ của ta. `404` là đường
   hộp thoại sẵn có cho tài khoản bị khoá (cả ở luồng đăng nhập từ trang đích), không phải thêm ô `type` vào thân trả lời.
3. Danh sách được vào là bảng tường minh, seed đúng 4 tên (lead sửa). Tài khoản test không có sẵn.
4. Chỉ cắt đăng nhập người chơi (lead sửa). Bot và tên đám đông giữ đăng nhập.
5. Tên 302/303/426 đặt ở `MaintenanceWords`, không sửa `HistoryWords.ServiceOf` (lịch sử sảnh không thuộc mục này).
6. Đăng ký không bị chặn khi bảo trì (đã đóng).

### 23.8 Kiểm chứng

- `MaintenanceWindowTests` 10 bài (PostgreSQL thật):
  - vai và quyền;
  - seed đúng tên (`MigrateThroughAsync` với người tên giống);
  - tạo lịch chống trùng và các lời từ chối;
  - EXCLUDE;
  - đóng và mở game, kể cả lịch không ghi chú;
  - game đổi tay;
  - huỷ và lỡ;
  - lịch cả site: cắt đăng nhập, từ chối đăng nhập, bot giữ đăng nhập;
  - danh sách;
  - trạng thái.
- `MaintenanceScheduleEndpointTests` 1 bài (host admin thật): mọi đầu ra của 5 endpoint, đòi mã TOTP, vai `viewer`.
- `MaintenanceWordsTests` 3 bài.
- Thêm bài: `LobbyTickerPumpTests` +1; `BackofficeSchemaTests`, `LiveMigrationTests` thêm dòng V561.
- Đột biến (8 lần, 8 đỏ đúng bài): xem `NHAT-KY.md` mục B10.

### 23.9 Lúc deploy

- Migration V561 tạo vai, hai bảng, bốn hàm và các quyền, rồi thay CHECK `ck_login_revoke_reason`. Lệnh thay CHECK giữ `ACCESS EXCLUSIVE`
  trên `identity.login` tới khi migration commit, quét vài mili giây (như V541).
- Mốc của V561 (20261212110000) nhỏ hơn mốc V570, mà V570 đã áp trên prod trước. Migrator áp mọi migration còn chờ, bất kể mốc, nên
  V561 vẫn chạy. Trong log migrator, dòng `Pending migrations: 1 [20261212110000_MaintenanceWindows]` là bằng chứng; dòng `Schema is
  current: … latest …` in V570.
- Seed trên prod: 4 tài khoản `admingame`…`admingame4` (id 1–4, kind 1; đếm chỉ đọc ngày 12/12). Prod có 16 người chơi; 4 tài khoản
  `leadqa…` không vào danh sách.
- Kiểm sau deploy:
  - `SELECT mp.player_id, p.username FROM game.maintenance_pass mp JOIN identity.player p ON p.id = mp.player_id ORDER BY 1;` ra đúng 4
    dòng;
  - trang Hệ thống › Lịch bảo trì mở được.
- Không bước tay. Chưa có lịch nào thì worker không làm gì.

---

## Phụ lục A. Lệnh đo (chạy lại được, chỉ đọc)

```bash
# Máy, ổ, Docker
ssh varder4-deploy 'uptime; df -h /; free -m; cat /etc/docker/daemon.json; docker system df; docker buildx du | tail -4; docker buildx inspect default' </dev/null
ssh varder4 'journalctl --disk-usage; du -xh --max-depth=1 / /var /var/lib /home /opt /srv 2>/dev/null | sort -h | tail -40; LC_ALL=C sar -u -f /var/log/sysstat/sa24 | tail -1' </dev/null
# Bảng và chỉ mục (tệp SQL mở bằng: SET default_transaction_read_only = on; SET statement_timeout = '5s'; SET lock_timeout = '1s';)
ssh varder4-deploy "docker exec -i platform-postgres-1 psql -X -U platform_owner -d platform -v ON_ERROR_STOP=1 -f -" < q2_tables.sql
#   q2_tables.sql: pg_total_relation_size / pg_relation_size / pg_indexes_size / reltuples + pg_stat_user_tables (n_tup_*, seq_*, idx_*, autovacuum)
#   và pg_stat_user_indexes (idx_scan, idx_tup_read) cho mọi bảng
# Câu chậm 24 h (log_min_duration_statement = 500 đã bật trong compose)
ssh varder4-deploy 'docker logs --since 24h platform-postgres-1 2>&1 </dev/null | grep -c "duration:"' </dev/null
# Thời gian đối soát
ssh varder4-deploy 'docker logs --since 15m platform-worker-1 2>&1 </dev/null | grep -o "the run took [0-9]* ms over [0-9]* checks, the slowest [^;]*"' </dev/null
```

## Phụ lục B. Thuật ngữ đề xuất (thêm vào bảng cuối `CLAUDE.md` khi có mã)

| Tiếng Việt | Trong mã |
|---|---|
| dọn không-tiền theo hạn / một họ bảng của nó | `RetentionSweep` / `RetentionFamily` |
| nhật ký một lượt dọn | `report.retention_run` |
| việc bảo trì định kỳ của VPS | `platform-maintenance` (timer) |
| id ván mới nhất phòng/bàn nhớ | `latest_round_id` |
