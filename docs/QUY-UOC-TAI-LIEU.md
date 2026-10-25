# Quy ước viết tài liệu & bộ nhớ

> Agent đọc file này TRƯỚC khi tạo hoặc sửa bất kỳ tài liệu (`docs/`) hay bộ nhớ (memory) nào.
> Mục tiêu: docs/memory có cấu trúc, chia mục, **dễ tìm, khó hiểu sai**. `CLAUDE.md §0` trỏ về đây.

## A. Tài liệu trong `docs/`

### A.1 Cửa vào & quy tắc vàng
- `docs/README.md` là **cửa vào DUY NHẤT** — mục lục + trạng thái dự án + phân loại sống / nền / lưu-trữ.
  🔴 **Tạo / xoá / đổi vai trò một tệp ⇒ cập nhật `README.md` NGAY** (cùng lần sửa).
- Chính sách sandbox (tính năng can thiệp được phép) nằm DUY NHẤT ở `TINH-NANG-CHO-PHEP.md`; tệp khác chỉ **TRỎ về**, không chép lại, không bàn lại "có được phép không".
- Mâu thuẫn giữa docs và mã nguồn ⇒ **mã nguồn thắng** (`CLAUDE.md §5`), sửa docs ngay.
- 🔴 Không bao giờ ghi bí mật (mật khẩu, khoá, chuỗi kết nối) vào docs (`CLAUDE.md §1`).

### A.2 Đặt tên (giữ đúng quy ước đang có)
- `TÊN-VIẾT-HOA-GẠCH-NGANG.md`, chủ đề tiếng Việt không dấu.
- Mỗi game đúng **2 tệp sống**: `HOP-DONG-<GAME>.md` (hợp đồng dây client) + `THIET-KE-<GAME>.md` (thiết kế server). KHÔNG đẻ tệp thứ ba cho cùng game.
- Biên bản soát/trinh sát của một pha ⇒ `docs/soat/pN/`. Tệp hết vai trò ⇒ `docs/lich-su/`.

### A.3 Đầu mỗi tệp (BẮT BUỘC)
```
# <Tiêu đề>
Ngày: <ngày> · Trạng thái: <HIỆN HÀNH | HỒ SƠ NỀN | LƯU-TRỮ> — <1 câu: tệp này là gì>
```
Nhãn trạng thái (dùng đúng 3 nhãn này):
- 🟢 **HIỆN HÀNH** — nguồn sự thật, phải cập nhật khi hệ đổi.
- 📐 **HỒ SƠ NỀN** — mô tả hệ đang chạy nhưng là lịch sử thiết kế (đọc để hiểu "vì sao").
- 🗄️ **LƯU-TRỮ** — hết vai trò; banner đầu tệp TRỎ về nguồn hiện hành thay thế.

### A.4 Cấu trúc thân
- Chia mục có số: `## 1.`, `### 1.1`. Tệp dài (> ~150 dòng) mở đầu bằng mục lục ngắn.
- Khẳng định về giao thức/mã ⇒ dẫn `file:dòng`. Trước khi nói "không có/không được" ⇒ `grep`/đọc rồi nêu bằng chứng (`CLAUDE.md §5`).

### A.5 Khi thông tin đổi
- **Sửa TẠI CHỖ** tệp sống + cập nhật dòng Trạng thái. 🔴 **KHÔNG đẻ bản `-v2` / `-draft`** — hợp nhất vào bản chính.
- Tệp bị thay hẳn ⇒ đổi nhãn 🗄️ LƯU-TRỮ + banner trỏ nguồn mới. Trước khi **xoá/dời**: `grep` tên tệp toàn `docs/` để khỏi mồ côi tham chiếu; sửa các tham chiếu SỐNG (lịch sử như `NHAT-KY`/`soat/` có thể để đường dẫn cũ — README là nơi tra vị trí hiện tại).

## B. Bộ nhớ (`C:\Users\AdminPC\.claude\projects\c--SourceCode\memory\`)

- **Một việc = một tệp.** Frontmatter: `name`, `description` (1 câu để recall), `metadata.type` ∈ {`user`, `feedback`, `project`, `reference`}.
- `feedback` / `project` thêm dòng **Why:** và **How to apply:**. Liên kết tệp khác bằng `[[tên]]`.
- **Index `MEMORY.md`**: mỗi memory một dòng `- [Tiêu đề](file.md) — móc ngắn`. Thêm memory ⇒ thêm một dòng.
- 🔴 **Đừng chép lại thứ repo đã ghi** (code, docs, NHAT-KY, CLAUDE.md) — **TRỎ** tới docs, đừng nhân bản.
- Giữ gọn: sai thì sửa/xoá, đừng chất đống. Memory mô tả việc "đang làm" dễ lỗi thời ⇒ ghi **ngày tuyệt đối**.

## C. "Viết vào đâu?" — tra nhanh

| Nội dung | Nơi |
|---|---|
| Luật làm việc bất biến của dự án | `CLAUDE.md` (gốc repo) |
| Chính sách sandbox (được phép gì) | `docs/TINH-NANG-CHO-PHEP.md` |
| Hợp đồng dây client / thiết kế server của game | `docs/HOP-DONG-*` / `docs/THIET-KE-*` |
| Việc đã làm, quyết định đã chốt (có ngày) | `docs/NHAT-KY.md` |
| Cách vận hành VPS / deploy / test | `docs/VAN-HANH.md` |
| Ngữ cảnh / sở thích để agent SAU nhớ | memory (`.claude/.../memory/`) |
| Biên bản soát một pha | `docs/soat/pN/` |
| Tệp hết vai trò | `docs/lich-su/` |

---
*Tạo 2026-10-25. Khái niệm/tên riêng mới trong game ⇒ thêm vào bảng thuật ngữ cuối `CLAUDE.md` cùng lần sửa.*
