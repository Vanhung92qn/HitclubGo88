---
name: feedback-focus-main-goal
description: "Hạ tầng sập do phía nhà cung cấp thì chủ dự án biết — báo ngắn, đừng điều tra dài; giữ tập trung vào mục tiêu chính"
metadata:
  node_type: memory
  type: feedback
  originSessionId: e98765c3-7656-4621-8bea-1c6a6aba085d
  modified: 2026-10-05T18:24:22.655Z
---

Khi VPS (varder4, 51.79.193.45) đột ngột không trả lời hay tự khởi động lại, chủ dự án thường đã biết nguyên nhân phía nhà cung
cấp (2026-10-05 17:56–18:17 UTC: nhà cung cấp chuyển server). Chủ dự án nói: "không cần điều tra, tập trung mục tiêu chính đi".

**Why:** điều tra sự cố hạ tầng từ bên trong máy khách (journal, dpkg, bộ nhớ…) tốn thời gian mà không đổi được gì khi nguyên
nhân nằm ở phía nhà cung cấp; việc chính (hoàn tất phase) bị chậm lại.

**How to apply:** VPS sập ⇒ kiểm nhanh mạng phía mình + chờ nó trở lại, rồi báo chủ dự án MỘT câu ("VPS không trả lời từ … — có
phải phía nhà cung cấp?"); chỉ điều tra sâu khi chủ dự án yêu cầu hoặc khi có dấu hiệu do chính hệ thống của ta (container
ăn hết bộ nhớ, lỗi lặp lại khi chạy lại cùng tải). Xem [[he-moi-sourcecode]].
