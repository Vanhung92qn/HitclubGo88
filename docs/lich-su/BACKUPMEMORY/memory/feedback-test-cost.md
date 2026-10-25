---
name: feedback-test-cost
description: "Chủ dự án 2026-10-11: kiểm thử quá lâu, quá tốn token — đột biến chỉ trên module mới/đổi, bỏ đột biến ở lõi đã hội tụ; tăng tốc mà KHÔNG cắt chất lượng; kèm số đo chỗ nào thật sự chậm"
metadata:
  node_type: memory
  type: feedback
  originSessionId: e98765c3-7656-4621-8bea-1c6a6aba085d
  modified: 2026-10-17T10:21:01.361Z
---

Chủ dự án nói (2026-10-11, hệ mới [[he-moi-sourcecode]], sau [[feedback-review-moderation]]): chi phí kiểm thử bắt buộc thì
hiểu, nhưng "làm quá lâu, quá tốn token… ngốn hàng triệu". Chỉ thị nguyên ý: **từ giờ test đột biến (mutation) chỉ chạy trên
module code mới / có thay đổi; module lõi đã hội tụ (sổ cái, WebSocket) thì bỏ đột biến ở các lần chạy hằng ngày; tối ưu cache
build Docker.** Và yêu cầu: đưa phương án tăng tốc **không giảm chất lượng, không cắt bỏ** — hoặc nói thẳng phải chấp nhận gì.

**Why:** 2–3 ngày chưa có Tiến Lên chơi được; chủ dự án thấy thời gian và token đổ vào kiểm thử mà không thấy kết quả.

**How to apply (số đo 2026-10-10 + cách tôi đã cam kết — diễn giải của tôi):**
- Đột biến KHÔNG nằm trong CI; nó là việc agent làm tay lúc viết ⇒ tiết kiệm ở đây là token + giờ agent: tối đa ~12 đột biến,
  chỉ cho mã MỚI về tiền / lá úp; không đột biến lại lõi đã hội tụ trừ khi chính tệp đó đổi.
- Cache Docker đã chạy tốt (build ảnh vài giây khi lớp restore còn; triển khai 27 s) — không phải nút cổ chai.
- Chỗ chậm thật: (1) bộ test công cụ Python ở máy trạm Windows 13–34 phút mỗi lần gộp, trong khi CI trên VPS chạy cùng bộ đó
  5,5 phút ⇒ ở máy trạm chỉ chạy khi nhánh chạm `tools/`, `deploy/`, `e2e/`; (2) agent tự chạy trọn bộ rồi người dẫn chạy lại
  ⇒ agent chạy test vùng của nó, người dẫn chạy MỘT lượt đầy đủ trên cây đã gộp; (3) staging 53 phút, trong đó 47 phút là 4 bộ
  kịch bản client thật chạy TUẦN TỰ × 2 bộ mã ⇒ chạy hai bộ mã song song (~25 phút) nếu VPS chịu được; (4) tải 10.000 người +
  3 bài sự cố (52 phút) chỉ khi đổi đường nóng / đường tiền / mở game mới; (5) gom triển khai, không chạy chuỗi VPS cho từng
  bản sửa.
- Token: soát đối kháng (~0,4 triệu token mỗi lượt + lượt sửa) chỉ cho module tiền / lá úp MỚI; không soát harness, test, tài
  liệu. Người dẫn viết sổ, ghi nhớ, commit message NGẮN (phần này cũng tốn).
- Phải chấp nhận: một vòng soát cho mỗi module tiền mới.
- 🔴 **CẬP NHẬT 2026-10-17:** KHÔNG còn chạy staging trước deploy. Deploy thẳng production `--without-staging`; CI (unit test) vẫn chạy cho thay đổi lớn. Xem [[feedback-direct-deploy-lab]].
