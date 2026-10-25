---
name: feedback-client-fit-new-server
description: "Chủ dự án (2026-10-05): sửa client cho hợp server mới, nâng cấp dứt điểm một lần, không chắp vá, không giữ lỗi cũ; và giao quyền cho agent tự chọn phương án"
metadata:
  node_type: memory
  type: feedback
  originSessionId: e98765c3-7656-4621-8bea-1c6a6aba085d
  modified: 2026-10-05T04:39:41.010Z
---

Hệ mới C:\SourceCode: chủ dự án nói "Nếu cần sửa client thì cứ sửa để thích hợp với server chứ đừng đi theo
lỗi cũ, cái gì nâng cấp được thay đổi được thì cứ làm thẳng tay, đã làm thì làm 1 lần cho hoàn hảo vững
chắc, đừng chắp vá" — và nhờ agent **tự lựa chọn** các phương án kỹ thuật cho phù hợp.

**Why:** backend "đập đi xây lại với công nghệ mới, vũ khí tối tân" — giữ cơ chế cũ của nhà vận hành
trước (dự phòng tên miền, service worker thử lại, tracking bên thứ ba…) là kéo lỗi cũ sang hệ mới.

**How to apply:**
- Quyết định kỹ thuật: tự chọn phương án bền nhất, nêu ngắn lý do, rồi làm — không bày 6 phương án bắt
  chọn. Vẫn hỏi khi là nghiệp vụ / tiền / thứ người chơi THẤY (giao diện, luật, thương hiệu).
- Sửa client ở nguồn + build lại bằng quy trình tái lập; mỗi thay đổi ghi `docs/VA-CLIENT.md`.
- Vẫn giữ giới hạn kỹ thuật chống hỏng im lặng (tên prefab property, uuid .meta, tên sự kiện...).
- CLAUDE.md §7 của C:\SourceCode đã ghi chỉ thị này. Xem [[he-moi-sourcecode]], [[feedback-evidence-based-pushback]].
