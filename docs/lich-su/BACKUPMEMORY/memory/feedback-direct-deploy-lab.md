---
name: feedback-direct-deploy-lab
description: "Chủ dự án 2026-10-11: giai đoạn lab (chưa có người chơi thật, chỉ chủ dự án test) — BỎ staging, CI đạt là triển khai thẳng production; chấp nhận dữ liệu rác (dọn trước Grand Opening); lỗi thì sửa trên server thật"
metadata:
  node_type: memory
  type: feedback
  originSessionId: e98765c3-7656-4621-8bea-1c6a6aba085d
  modified: 2026-10-17T10:18:42.563Z
---

Nguyên văn ý chủ dự án (2026-10-11 ~06:35 UTC, hệ mới [[he-moi-sourcecode]], khi cổng triển khai 3b vấp CI nhiều lần):
"Hệ thống hiện tại chưa có người chơi thật, chỉ có một mình tôi truy cập để test tính năng … Bỏ qua hoàn toàn bước dựng
Staging … Sau khi code vượt qua bộ test CI cơ bản trên VPS, hãy ghi đè thẳng bản build mới lên server Production … Chấp
nhận dữ liệu rác … Trước ngày Grand Opening, chúng ta sẽ chạy script dọn dẹp DB sau. … CỨ TRIỂN KHAI TRÊN SERVER THẬT
LỖI GÌ THÌ SỬA THÔI."

**Why:** mỗi lần triển khai tốn ~2 giờ (CI + staging 55 phút + bộ kiểm), CI/staging vấp test phụ thuộc tốc độ máy nhiều
lần; không có người chơi thật nên rủi ro production là của riêng chủ dự án; ưu tiên tốc độ hoàn thiện Tiến Lên để test tay.

**How to apply (diễn giải của tôi):**
- Triển khai = CI trên VPS đạt → `tools/vps.sh deploy` thẳng (cơ chế bỏ staging phải là cờ TƯỜNG MINH, có ghi lại, không
  phải sửa lén cổng). Kiểm sau triển khai: `ps` + bước dò + e2e trên production.
- Test e2e chạy thẳng trên production được; dữ liệu thử nằm trong DB thật — ghi lại để dọn trước Grand Opening.
- Vẫn giữ: CI đạt trước khi triển khai; xin phép là đã có cho giai đoạn này (chủ dự án nói "áp dụng ngay… từ bây giờ"),
  nhưng thao tác phá dữ liệu (xoá DB, rollback migration) vẫn hỏi.
- Khi có người chơi thật / gần Grand Opening: QUAY LẠI cổng staging đầy đủ — hỏi chủ dự án trước khi bỏ quy tắc này.

**CẬP NHẬT 2026-10-13 (chủ dự án):** "bản cập nhật nhỏ hoặc chỉnh thông số ⇒ bỏ CI, deploy thẳng production; đụng core logic mới dùng CI (server test dev)". Đã có cờ: `bash tools/vps.sh deploy --without-staging --without-ci` (cổng `stage-gate.sh` GATE_WITHOUT_CI, chỉ deploy, không rollback, ghi "CI NOT asked" vào kết quả). **Lõi = phải CI:** tiền/sổ cái, cược–quyết toán–cân cửa, migration/lược đồ DB, bảo mật/quyền, đối soát. **Nhỏ = bỏ CI:** hiển thị, kế hoạch/hành vi bot, thông số, tài liệu, công cụ — vẫn build + chạy test cục bộ các lớp liên quan trước khi deploy. Chỉnh `game.crowd_settings` thì KHÔNG cần deploy (đọc lại mỗi ván).

**CẬP NHẬT 2026-10-17 (chủ dự án):** Staging bỏ HOÀN TOÀN — không dựng staging, không chạy e2e tự động. Quy trình mới:
- Agent = thợ code + thiết kế. Chỉ chạy **unit test / integration test nhanh (≤ vài phút)** để tìm lỗi rõ ràng trước khi deploy.
- Deploy thẳng production bằng `--without-staging` (mặc định cho mọi deploy, không phân biệt nhỏ/lớn).
- **Chủ dự án = người test thật:** sau khi deploy, chủ tự vào thử; lỗi gì báo lại agent sửa.
- **Why:** server dev/sandbox 1 người, không có người chơi thật; staging chậm, chiếm tài nguyên, không thực tế hơn test tay của chủ.
- **Lead (server-2d) diễn giải lời chủ trong phiên lead 2026-10-17 ~17:20 VN** ("code → build + unit test nhanh (vài phút, nếu cần) → deploy thẳng production"): CI đầy đủ trên VPS (`vps.sh test`, chạy rất lâu, ăn CPU prod) cũng BỎ ⇒ deploy = `tools/vps.sh deploy --without-staging --without-ci` sau khi build + chạy CỤC BỘ các lớp test liên quan (`<proj>.exe -class/-method`); mã tiền/migration thì chạy đúng các lớp test tiền/migration đó, không chạy trọn bộ. Client: `tools/vps.sh client <dir> --without-staging --by owner --note …`. Không gọi `vps.sh stage` nữa. Deploy không cần hỏi lại; thao tác PHÁ dữ liệu vẫn hỏi; trước Grand Opening/có người chơi thật ⇒ hỏi chủ để bật lại cổng.
- **How to apply:** mọi deploy dùng `--without-staging`; chỉ giữ CI (build + unit test) nếu có, hoặc `--without-ci` cho thay đổi nhỏ theo rule cũ. KHÔNG bao giờ dựng staging environment nữa trong giai đoạn này.

- **2026-10-22 (hũ vào main):** chủ dự án nói thẳng với server-39: "cho phép gộp main không cần test, tôi sẽ là người test, server xu
  ảo nên không sợ cứ cho thẳng main" ⇒ giao lead gộp NGAY, không chờ lượt test nữa; vẫn BUILD (biên dịch) trước khi giao — rẻ, tránh
  giao bản không biên dịch được. Lời duyệt chuyển cho lead + server-74 nguyên văn (lead là người gộp main).

**CẬP NHẬT 2026-10-22 (chủ, phiên lead):** "cứ gộp hết main rồi deploy 1 lần không cần test" (hũ) và "không cần test cứ code deploy, tôi sẽ là người test" (chỉnh cầu). ⇒ Agent KHÔNG chạy test trước khi giao; lead KHÔNG chạy test trước deploy; chủ test trên prod. Lead VẪN đọc diff để kiểm điều kiện an toàn đã chốt (cổng lab: đăng ký đóng + --owner-account + audit; ép kết quả chỉ ván không vị thế; không await DB trong vòng narrator) và xem kết quả deploy (game-probe 7/7, log 0 Error, reconcile sạch). Bài học tuần này: lỗi narrator Tài Xỉu lọt prod vì không chạy SocketProtocolTests — khi chủ không cấm, ưu tiên chạy nhóm test đó cho thay đổi narrator.
