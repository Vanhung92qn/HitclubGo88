---
name: redis-nang-cap-5
description: Redis đã nâng 3.2.100 → 5.0.14.1 (2026-09-22); kèm BẪY bật AOF làm mất sạch 7 triệu key
metadata: 
  node_type: memory
  type: project
  originSessionId: 7dfcb026-2be1-4b17-b6c1-77656d30f6e6
  modified: 2026-09-21T18:41:13.442Z
---

**Redis trên máy này giờ là 5.0.14.1**, cổng 6379, `appendonly yes`, bind `127.0.0.1`.
Nhị phân: `C:\Program Files\Redis\` (bản 3.2 cũ giữ ở `_ban-3.2\`).
Cấu hình: `redis5.conf`. Script: `C:\Server\Database\Nang-Redis-5.ps1` (có cờ `-KhoiPhuc`).

Lý do nâng: hộp thư đi ghi sổ tiền game bài dùng **Redis Streams** (`XADD`/`XREADGROUP`/`XACK`),
mà 3.2 không có (`ERR unknown command 'XGROUP'`). Kèm theo bật **AOF** — bản cũ chạy
`appendonly no`, tức Redis chết có thể mất tới 15 phút bản tin ghi sổ.

## 🔴 BẪY ĐÃ LÀM MẤT SẠCH 7 TRIỆU KEY — đọc trước khi bật AOF ở bất kỳ đâu

Đặt sẵn `appendonly yes` trong cấu hình **rồi mới khởi động** Redis lần đầu:

> Redis khởi động với `appendonly yes` thì nạp **AOF, và CHỈ AOF**. Chưa có tệp AOF ⇒
> **dataset RỖNG**, nó **không hề đọc RDB**. Vài giây sau, chỉ thị `save` chạy và ghi đè
> dataset rỗng lên chính `dump.rdb`.

Đo được: **7.046.437 key → 28 key**. `dump.rdb` **216 MB → 34 KB**.

**Dấu hiệu trong log, rất rõ nếu biết tìm:** thiếu dòng `DB loaded from disk`. Nó nhảy thẳng
`Server initialized` → `Ready to accept connections`.

**Cách đúng** (đúng như tài liệu Redis khuyên):
1. khởi động với `appendonly no` ⇒ Redis nạp RDB
2. **soát số key** đã nạp
3. `CONFIG SET appendonly yes` ⇒ Redis dựng AOF từ dataset ĐANG CÓ
4. `CONFIG REWRITE` để ghi vào tệp cấu hình

## 🔴 Bài học thứ hai, quan trọng không kém: chốt kiểm chỉ IN thì là đồ trang trí

Script bản đầu **in ra** `db1:keys=28` rồi đi tiếp và kết luận *"du lieu cu giu nguyen"*.
Con số sai nằm ngay trên màn hình mà không ai chặn, vì không có phép SO nào.
Nay script chụp số key **trước** khi đụng, và `throw` nếu sau đó hụt quá 10%.

Cùng một lỗi với bài kiểm `HopThuDiTests` hôm đó: nó chờ `SoChoBaoNhan == 0` mà con số đó bằng 0
ngay từ đầu. **Phép kiểm phải so với thứ gì đó, không thì nó chỉ là dòng log.**

## Ghi chú môi trường

Chủ dự án xác nhận máy này là **DEV** — 7 triệu key kia là rác/bot/test, mất không sao.
Đừng suy từ "có 51 site IIS + ví BettingGameCore" mà kết luận là production; tôi đã suy vậy và
bị chỉnh. Hỏi, đừng suy.

Bản sao lưu RDB 3.2 (216 MB): `C:\Server\_backup\redis-3.2-dump-20260922.rdb` — còn nguyên,
khôi phục được bằng `Nang-Redis-5.ps1 -KhoiPhuc`.

Liên quan: [[bot-audit-traps]] (Redis noeviction) · [[cardgame-rebuild-net10]]
