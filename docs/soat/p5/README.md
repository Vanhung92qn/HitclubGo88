# Hồ sơ soát đối kháng P5 (Tài Xỉu)

> 🗄️ **[LƯU-TRỮ — pha P5.6 ĐÃ XONG (Tài Xỉu + Tiến Lên đã live). READ-ONLY.]** `findings.md` còn là sổ
> backlog sống; 18 báo cáo `r*`/`rl-*` là ảnh chụp theo commit — **số `file:dòng` chỉ đúng tại commit lúc
> soát**, đừng dùng để dò mã `main` hôm nay. `NHAT-KY.md` trỏ vào thư mục này ⇒ đừng xoá/di chuyển.

Báo cáo **nguyên văn** của những người soát (agent chỉ đọc, viết tiếng Anh) và sổ phát hiện của người dẫn. Lưu ở đây vì:
người sửa và vòng soát kế tiếp phải đọc lại chúng, và thư mục nháp của một phiên làm việc không sống lâu.

| Tệp | Là gì |
|---|---|
| `findings.md` | **Sổ phát hiện** — mỗi phát hiện một dòng: mã, mức, tóm tắt, trạng thái (ai sửa, gộp ở commit nào, hay được chấp nhận và vì sao). Cũng ghi kết quả các lượt chạy staging và các quyết định của người dẫn. Nguồn sự thật về "còn gì chưa đóng". |
| `r1-money.md` | Vòng 1 — đường tiền: kho ván, quyết toán, huỷ-hoàn, đối soát (M-1 … M-11) |
| `r1-driver.md` | Vòng 1 — người lái ván: quyền lái, khôi phục, xả (D-1 … D-8) |
| `r1-narrator.md` | Vòng 1 — người kể: phát khung, ảnh chụp, chat, xếp hạng (N-1 … N-11) |
| `r1-client-harness.md` | Vòng 1 — client, harness e2e, bộ sinh tải, cổng triển khai (C-1 … C-15) |
| `r2-money.md` | Vòng 2 — chỉ soi **bản vá** đường tiền của vòng 1 (M2-1 … M2-7) |
| `r2-driver.md` | Vòng 2 — chỉ soi **bản vá** người lái ván của vòng 1 (D2-1 … D2-7), kèm bước-từng-bước lần triển khai đầu của V010 |
| `r3-money.md` | Vòng 3 — chỉ soi **bản vá** đường tiền của vòng 2 (M3-1 … M3-6); M3-1 là lỗi thứ tự của `rollout.sh` |
| `r3-driver.md` | Vòng 3 — chỉ soi **bản vá** phần xả và quyền lái của vòng 2 (D3-1 … D3-8): "không phá được", chỉ còn LOW |
| `r4-money.md` | Vòng 4 — chỉ soi **bản vá** của vòng 3 phía đường tiền, `V012` và lần triển khai đầu của nó, lệnh worker, sổ tay (M4-1 … M4-10): tiền "không phá được" |
| `r4-driver.md` | Vòng 4 — chỉ soi **bản vá** của vòng 3 phía người lái, giới hạn kết nối chết (D3-1), công tắc trong người lái (D4-1 … D4-7); D4-1 là một lùi bước của chính bản vá D3-1 |
| `r5-driver.md` | Vòng 5 — chỉ soi **bản vá** của vòng 4 phần 1 (D5-1 … D5-5): bản sửa D4-1 đứng vững; D5-1 là một lời báo sai cho người vận hành |
| `rn2-core.md` | Soát bản vá người kể sau khi hoà giải với vòng 3 — lõi phát khung, độ trễ, khung đóng ván, ba luật của cược biết muộn (N2C-1 … N2C-6) |
| `rn2-requests.md` | Soát bản vá người kể — chat, thông báo hoàn, xếp hạng, ngân sách, phép kiểm V16 mới, tài liệu (N2R-1 … N2R-7), kèm bảng mô phỏng chính sách chat |
| `rn-core.md` | Soát bản vá người kể — lõi phát khung (NC-1 … NC-8) |
| `rn-requests.md` | Soát bản vá người kể — các lệnh hỏi, chat, ngân sách (NR-1 … NR-6) |
| `rp-balance-reader.md` | Soát bộ đọc gộp số dư `CoalescingReader` / `BalanceReader` (B-1 … B-6) |
| `rp2-balance-reader.md` | Vòng 2 của bộ đọc gộp số dư — chỉ soi **bản vá** của đợt 2 (B2-1 … B2-5): độ tươi không phá được; B2-1 là nửa còn lại của B-1 |
| `rl-lobby-totals.md` | Soát nhánh tổng cược thật ở sảnh, chưa gộp (L-1 … L-11) |

Cách đọc:
- Báo cáo là **lời khẳng định của người soát**, không phải sự thật: mỗi phát hiện phải có bài kiểm ĐỎ trước khi sửa. Có
  phát hiện đã bị bác hoặc được chấp nhận có lý do — xem cột trạng thái trong sổ.
- Số dòng (`file:line`) trong báo cáo đúng với cây mã **lúc soát** (ghi ở đầu mỗi báo cáo), không phải `main` hôm nay.
- Đường dẫn dạng `...\scratchpad\p56\...` và `C:\SourceCode-d` là thư mục nháp và worktree của phiên soát; nội dung cần
  giữ đã nằm trong thư mục này.
- Quy tắc soát (mỗi vòng tìm lỗi TRONG bản vá của vòng trước; người soát không viết; một người viết trên đường tiền):
  `CLAUDE.md` và `docs/NHAT-KY.md`.
