# Hồ sơ thiết kế P6 (khung bàn bài + Tiến Lên Miền Nam)

> 🗄️ **[LƯU-TRỮ — pha P6 ĐÃ XONG (Tiến Lên đã live). READ-ONLY.]** Phán quyết từng phát hiện ở
> `docs/soat/p5/findings.md`; thiết kế hiện hành `docs/THIET-KE-P6.md`; hợp đồng `docs/HOP-DONG-TIEN-LEN.md`.
> Các tệp `recon-*`, `cau-hoi-chu-du-an`, `tien-chat`, `phep-thu-client` còn giá trị tra cứu giao thức/quyết định.

| Tệp | Là gì |
|---|---|
| `recon-tlmn-client.md` | Trinh sát client TLMN (2026-10-09, tiếng Anh): client làm gì với từng khung, kèm `tệp:dòng` |
| `recon-tlmn-sources.md` | Trinh sát các nguồn kế thừa: luật, hệ cũ `C:\Server\CardGame` làm gì, 14 chỗ bảng luật im lặng |
| `critique-P6.md` | Phản biện độc lập bản nháp thiết kế (2026-10-10, tiếng Anh): 18 phát hiện, 0 chặn, 11 lớn |
| `thay-doi-sau-phan-bien.md` | Bản thiết kế v2 đã nhận / nhận khác / bác từng phát hiện ra sao, và những gì còn chưa quyết |
| `tien-chat.md` | Trinh sát "tiền chặt" (2026-10-10, tiếng Anh) theo chỉ dẫn của chủ dự án cho câu 1: Go88 có gì, game TLMN cũ của chính dự án trả chặt ra sao, client Sunwin hiện được gì, ba phương án kèm ví dụ bằng tiền và chứng minh mức giữ |
| `cau-hoi-chu-du-an.md` | Mười câu chủ dự án cần quyết trước khi viết mã, mỗi câu có phương án đề xuất và ví dụ bằng tiền |
| `phep-thu-client.md` | P6.0a (2026-10-10): chín phép thử client S1–S5, S7–S10 chạy bằng client thật với server giả — điều mong đợi viết trước khi chạy, kết quả, số đo, đối chứng, và 18 câu của bản thiết kế cần đổi. Chạy lại: `node e2e/probes/run.mjs` |
| `rf1-money.md` | Soát đối kháng lõi khung P6.4a, vòng 1 — đường tiền của bàn: giữ, quyết toán, huỷ, cách ly, sáu kết cục (FM-1 … FM-9). Phán quyết của người dẫn cho từng phát hiện: `docs/soat/p5/findings.md`, mục "P6.4a review, round 1" |
| `rf1-core.md` | Soát đối kháng lõi khung P6.4a, vòng 1 — actor như một máy đồng thời, ghế và lần gắn, mỗi socket được kể gì, bài úp (FC-1 … FC-11), kèm bốn điều lõi cần ở cổng |
| `rc1-chop.md` | Soát đối kháng luật tiền chặt (2026-10-10): chứng minh mức giữ được dựng lại bằng mã độc lập, giá chặt, thế nào là một cú chặt, các rào của quyết toán (CM-1 … CM-4, và ghi chú N-1 cho kho P6.2a) |
| `rf2-money.md` | Soát lõi khung, vòng 2 — chỉ soi lượt sửa và lần sửa mối nối thứ hai, phía tiền: bộ gỡ ván còn ngờ, huỷ trước khi chia, gốc tính phế (FM2-1 … FM2-8), kèm chín điều phải nói với người viết kho |
| `rf2-core.md` | Soát lõi khung, vòng 2 — luật "còn người đứng sau", lần ngồi theo dòng, phát lại sau khi bắt đầu bị từ chối (FC2-1 … FC2-8), kèm tám điều phải nói với người viết cổng |
| `rg1-tienlen-game.md` | Soát lớp game TLMN sau khung (P6.5a): bất-can-thiệp lá úp + ánh xạ tiền (1 MEDIUM do test chặn, 6 LOW) |
| `rs1-store.md` | Soát kho bàn + tiền thật (P6.2a, `CardTableStore`): 0 nghiêm trọng, 5 LOW |
| `rs2-switch-collect.md` | Soát switch/collect/void vận hành + host retire/heartbeat (P6.2b/P6.6): 2 MEDIUM, 3 LOW |
| `rw1-gateway.md` | Soát cổng phòng bài (P6.3a): 2 MEDIUM (điều kiện trước khi đăng ký `RoomServices` → P6.3b), 12 LOW |
| `m1-quyet-toan.md` | Phép đo M1 (P6.2a): ngưỡng quyết toán + quyết định thêm `house_rake_pending` 16 ngăn; để lại việc đo lại N1 ở P6.8 |
| `m1-so-lieu-0/1/2/3-*.md` | Số liệu thô bộ đo `CardSettlementBenchmarkTests` (chạy thử / phế 1 dòng / phế 16 ngăn / xem lại) — phụ lục của `m1-quyet-toan` |

Bản thiết kế hiện hành: `docs/THIET-KE-P6.md`. Bản nháp trước phản biện không được giữ trong kho.
Lời của người phản biện là **khẳng định**, không phải sự thật: chỗ nào bản v2 không kiểm được bằng cách đọc mã thì thành một
phép thử client ở bước P6.0 (S1–S10), ghi trong chính bản thiết kế.
