---
name: coding-standard-english
description: CHUẨN BẮT BUỘC từ 2026-09-24 — mã nguồn và chú thích trong tệp code 100% tiếng Anh; trao đổi với user bằng tiếng Việt
metadata: 
  node_type: memory
  type: feedback
  originSessionId: 7dfcb026-2be1-4b17-b6c1-77656d30f6e6
  modified: 2026-09-23T18:15:31.815Z
---

**Chỉ thị của chủ dự án, 2026-09-24 — áp dụng cho TOÀN BỘ dự án từ thời điểm đó trở đi.**

- **Trao đổi, báo cáo, giải thích lỗi, mô tả kiến trúc, thảo luận** → **tiếng Việt**.
- **Mã nguồn** (tên biến, hằng, hàm, lớp, tham số, interface) **và mọi chú thích bên trong tệp
  code** → **tiếng Anh 100%**.
- 🔴 **CẤM tiếng Việt không dấu** làm tên định danh: không `nguoiChoi`, `tienCuoc`, `baiDep`
  → phải là `player`, `betAmount`, `strongHand`.
- Khi **de-obfuscate** mã dịch ngược (đổi `var i, n, o, a` thành tên tường minh) bằng AST hoặc
  refactor: bắt buộc chọn **từ vựng tiếng Anh chuyên ngành game/phần mềm chuẩn xác nhất**.

**Why:** chủ dự án muốn mã nguồn chuyên nghiệp, hợp chuẩn quốc tế, và tin rằng tôi viết mã mạnh
hơn khi đặt tên bằng tiếng Anh. Đây là điều kiện để bộ mã sống lâu dài và người khác đọc được.

**How to apply:**
- Mã **mới** viết ra: tiếng Anh, không ngoại lệ.
- Tệp **đang sửa**: phần tôi viết bằng tiếng Anh. Nếu tệp nhỏ thì chuyển luôn chú thích cũ sang
  tiếng Anh (chú thích không ảnh hưởng hành vi nên rủi ro bằng 0).
- 🔴 **KHÔNG mass-rename mã cũ** đang chạy chỉ để hợp chuẩn — trái nguyên tắc 3 (surgical) của
  CLAUDE.md. Kho `C:\Server` hiện còn rất nhiều định danh tiếng Việt (`HoGame`, `KhaiHoGame`,
  `GidGiaoThuc`, `AnhChupBanTin`, `JsonOpt.ChiGhi`, `MoTaBanTin`…). Coi đó là **nợ kỹ thuật riêng**,
  phải xin duyệt thành một hạng mục độc lập trước khi đụng.
- 🔴 Ngoại lệ **bất di bất dịch**: tên do giao thức/prefab quy định thì **KHÔNG được đổi** dù nó
  xấu — tên `@property`, hàm nút prefab gọi (`clickEvents`), tên lớp tra bằng chuỗi, tên ô JSON
  trên dây (`MMBI`, `mMBI`, `rid`, `cs`…). Đổi là chết im lặng. Xem [[go88-kiem-toan-ban-be]].

Liên quan: [[cardgame-doi-ten-bien-an-toan]] (công cụ đổi tên chứng minh cây cú pháp không đổi —
giờ phải sinh tên **tiếng Anh**).
