---
name: feedback-parallel-agents
description: "2026-10-09 chủ dự án muốn ĐẨY NHANH bằng nhiều agent song song nhưng giữ chất lượng; đã chọn mức 3–4 agent, luồng soát sớm + công cụ + game kế tiếp, PostgreSQL test cục bộ"
metadata:
  node_type: memory
  type: feedback
  originSessionId: e98765c3-7656-4621-8bea-1c6a6aba085d
  modified: 2026-10-18T08:22:36.303Z
---

Chủ dự án thấy tiến độ (xây + test) chậm và yêu cầu dùng nhiều agent cùng lúc, chia việc, làm pha/game khác song song — miễn
vẫn bảo đảm chất lượng (2026-10-09, hệ mới `C:\SourceCode`, xem [[he-moi-sourcecode]]).

**Why:** thời gian chết chủ yếu ở VPS (staging ~50 phút/lượt, tải, thử sự cố — một VPS, không song song được) và ở việc soát
đối kháng nhiều vòng nối tiếp; một luồng làm việc để trống các khoảng chờ đó. Tài khoản trước cạn token ⇒ mức song song là đánh
đổi tốc độ ↔ token, do chủ dự án chọn.

**How to apply:**
- Mặc định mở **3–4 agent** (mức "Vừa" chủ dự án chọn); muốn nhiều hơn thì hỏi lại. Mỗi lúc VPS bận (stage/load) phải có agent
  làm việc khác: soát chỉ-đọc, công cụ, trinh sát game kế tiếp.
- Soát đối kháng bắt đầu SỚM (song song với đo tải), không đợi tới bước "soát và giao"; agent soát không bao giờ là agent viết.
- Mỗi luồng viết mã = một `git worktree` + nhánh riêng (`C:\SourceCode-b` `p5/chaos-tools`, `C:\SourceCode-c` `p6/tlmn`); CHỈ
  agent chính gộp vào `main` sau khi tự chạy lại test, đột biến và đọc diff. Báo cáo của agent con là lời khai, không phải sự thật.
- Đường tiền: mỗi lúc một người viết. VPS: một việc một lúc. Triển khai production vẫn xin duyệt.
- Test DB của các agent chạy trên **PostgreSQL 18.6 portable cục bộ** `C:\pg-test` (cổng 55433; chủ dự án duyệt cài) để không
  đè VPS production và không làm bẩn số đo tải; CI trên VPS vẫn là phán quyết cuối.
- Đột biến chạy song song trên nhiều worktree (`C:\mw\*`) thay vì tuần tự trên cây chính.

**Bổ sung 2026-10-10 (bài học khi chạy 5–7 agent):** (1) mọi prompt cho agent viết phải ghi rõ "không `git fetch` / `pull` / `push`" — remote duy nhất của `C:\SourceCode` là repo trần trên VPS, một agent đã lỡ `git fetch --all`; (2) "xanh ở máy trạm" chưa phải cổng gộp: ~150 test công cụ chỉ chạy trên POSIX bị skip ở Windows ⇒ sau mỗi lần gộp phải chạy CI trên VPS, và tự áp tay các mốc neo `sed` của hai kịch bản tự kiểm; (3) không commit lên `main` trong lúc một chuỗi lệnh `tools/vps.sh` nhiều bước đang chạy (mỗi bước đẩy HEAD hiện tại); (4) người soát chỉ đọc không tính vào tải máy, nhưng chủ dự án chọn mức 3–4 agent ⇒ khi vượt phải nói rõ và hỏi; (5) báo cáo của người soát lưu vào `docs/soat/<pha>/` trong repo, không để ở scratchpad.
(8) **2026-10-18 (lead server-2d nhắc server-fd): `main` của repo CLIENT cũng CHỈ lead gộp — kể cả gộp mã không build, kể cả khi
chủ dự án nói "cứ gộp vào main".** Làm trên nhánh/worktree riêng của repo Client, giao lead nhánh để lead fast-forward. (Lần đó
server-fd tự ff Client main `215342cc` — vô hại vì chưa push/phát hành, lead soát lại đạt.)
(6) **TaskStop không diệt hết một script nền đang `sleep` trong vòng lặp**: vỏ bọc chết, script sống mồ côi — đã có hai chuỗi VPS chạy song song ghi chung tệp. Sau mỗi TaskStop: `ps -ef | grep <tên script>` rồi `kill` script trước, con sau; nếu nó đã `ssh` thì dọn cả tiến trình chờ `flock` trên VPS. Và không truyền `timeout` cho lệnh nền dài. (7) Chạy chuỗi `tools/vps.sh` nhiều bước từ một worktree GHIM (`git worktree add --detach C:\SourceCode-vps <commit>`): `main` gộp được trong lúc VPS bận.
