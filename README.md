# SourceCode — nền tảng game (sandbox xu ảo)

Backend .NET 10 + PostgreSQL, chạy bằng Docker Compose trên VPS Ubuntu, phục vụ các client game họ "Simms". Đây là sandbox
riêng của chủ dự án: chỉ xu ảo, không tiền thật, không người chơi bên ngoài (`CLAUDE.md`, mục Bối cảnh dự án).

**Một mã nguồn, mỗi cổng chạy riêng.** Mỗi cổng (Sunwin, Hitclub, Go88…) là một bản triển khai có client, tên miền,
database và tài khoản riêng — [`docs/cong/README.md`](docs/cong/README.md). Cổng đang chạy production: Sunwin.

- Luật làm việc: [`CLAUDE.md`](CLAUDE.md) — đọc trước khi làm bất cứ điều gì.
- Cửa vào tài liệu: [`docs/README.md`](docs/README.md) — bản đồ tài liệu và danh mục game.
- Vận hành, triển khai: [`docs/VAN-HANH.md`](docs/VAN-HANH.md); dựng một server mới: [`docs/HUONG-DAN-DEPLOY.md`](docs/HUONG-DAN-DEPLOY.md).

## Bố cục

| Thư mục | Nội dung |
|---|---|
| `backend/` | Solution .NET 10: luật game thuần (`src/Games.*`), các host `Platform.Api`, `Platform.GameHost`, `Platform.Worker`, `Platform.Migrator`, `Platform.Admin` (kèm SPA trang quản trị), và bộ test (`tests/`) |
| `deploy/` | Dockerfile, `compose*.yml`, Caddy, kịch bản triển khai (`scripts/`), `.env.example` |
| `docs/` | Tài liệu dự án — bắt đầu từ `docs/README.md` |
| `tools/` | Công cụ: kiểm khi gộp (`protected_paths.py`, `doc_refs.py`), máy so luật của ta với mã luật của client (`*-diff/`), bài kiểm của các kịch bản triển khai (`test_*.py`) |
| `e2e/` | Bộ chạy client thật (Node + Playwright): `*-local.mjs` dựng API, game host, worker trên một database riêng của cụm test rồi chạy `*-flow.mjs` — luồng bấm như người chơi |
| `_ke-thua/` | Mang sang từ hệ cũ (dưới) |
| `Client/` | Client của cổng Sunwin — repo git **riêng**; repo này bỏ qua thư mục đó ([`docs/cong/sunwin/README.md`](docs/cong/sunwin/README.md)) |

## `_ke-thua/` — mang sang từ hệ cũ

Hệ cũ đã khai tử; mã và bản lưu của nó ở máy cũ của team, không có trên máy này.

| Thư mục | Dùng làm gì |
|---|---|
| `CardGame-rules/` | Luật Ba Cây, Liêng, Mậu Binh, Tiến Lên — thuần, không I/O. Dùng lại được |
| `CardGame-tests/` | Bộ kiểm đã đối chiếu hàng triệu nước đi với engine thật |
| `tai-lieu-cu/` | Hợp đồng giao thức của hệ cũ: `PROTOCOL.md` (mô hình hai tầng SmartFoxServer) và hợp đồng Go88 (Sâm, Liêng, Mậu Binh, Ba Cây) lập từ bắt gói thật — tham khảo cho cổng Go88 |

Không mang sang tầng dây, mạng, ví, bàn, sảnh của hệ cũ: đọc để học mẫu, viết lại theo kiến trúc mới (`docs/BAI-HOC-TU-HE-CU.md`).

## Nguyên tắc nền

1. **Xây từ ngoài vào trong.** Hạ tầng (ví tiền, định danh, sổ cái, cấu hình, triển khai) vững trước; game lắp sau, lắp bao
   nhiêu cũng được mà không phải sửa móng.
2. **Nghiệp vụ trong C#, không trong stored procedure.** Hệ cũ có 1.924 SP và không một bộ kiểm tự động nào cho đường tiền.
3. **Mỗi chốt kiểm phải được đột biến thử.** Chốt chưa chứng minh là bắt được lỗi thì chỉ là đồ trang trí
   (`docs/BAI-HOC-TU-HE-CU.md` mục 2).
4. **Mã và comment 100% tiếng Anh; trao đổi và tài liệu tiếng Việt.**
