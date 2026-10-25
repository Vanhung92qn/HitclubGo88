---
name: feedback-evidence-based-pushback
description: "Chủ dự án muốn được phản biện lựa chọn công nghệ khi có bằng chứng/số đo; mục tiêu kiến trúc hiện đại, chi phí vận hành thấp, chịu tải cao, dễ mở rộng"
metadata:
  node_type: memory
  type: feedback
  originSessionId: e98765c3-7656-4621-8bea-1c6a6aba085d
  modified: 2026-10-04T20:43:50.785Z
---

Chủ dự án (2026-10-05) chốt sơ bộ stack nhưng nói rõ: được phản biện **nếu có số đo**, và muốn "kiến trúc hiện đại
mạnh mẽ 2026, tối ưu chi phí vận hành thấp, chịu tải cao, dễ mở rộng". Họ thà trả lời mười câu hỏi còn hơn nhận một
kiến trúc sai; thứ tự bắt buộc: đọc → quy tắc → kế hoạch + hỏi → duyệt 100% → mới code.

**Why:** hệ cũ chết vì "code trước nghĩ sau"; họ đánh giá cao kết luận có `file:dòng` hơn ý kiến chung chung.
**How to apply:** khi lựa chọn của họ va với bằng chứng (vd. SignalR vs giao thức thật của client), nói thẳng kèm
bằng chứng và đề xuất thay thế, rồi để họ quyết; không lặng lẽ làm theo cái sai, cũng không tự đổi mà không hỏi.
Mỗi thành phần hạ tầng thêm vào phải có lý do đo được. Xem [[he-moi-sourcecode]].
