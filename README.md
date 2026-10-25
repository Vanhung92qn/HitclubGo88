# SourceCode — nền tảng game (sandbox xu ảo)

Backend .NET 10 + PostgreSQL + Docker (Ubuntu VPS), phục vụ client Cocos Creator 3.6.3 ở `Client/`.
Hệ cũ đã khai tử, không phát triển tiếp; phần dùng lại được đã mang sang `_ke-thua/` (xem dưới).
Hệ cũ (`C:\Server`, archive `C:\SumClub-LuuTru.zip`) nằm ở **máy cũ của team — KHÔNG có trên máy này**.

> 📦 **Trạng thái (2026-10-25):** hậu bàn giao cho chủ dự án trên máy mới. VPS bị reset rồi **dựng lại và đang chạy**
> (`https://varder4.online`, admin `https://admin.varder4.online`) — [`HUONG-DAN-DEPLOY/`](HUONG-DAN-DEPLOY/README.md) · [`docs/VAN-HANH.md`](docs/VAN-HANH.md).
> **Cửa vào tài liệu: [`docs/README.md`](docs/README.md).**

---

## Bố cục

| Thư mục | Nội dung |
|---|---|
| `Client/` | Client Cocos Creator **3.6.3** — 186.365 tệp, 97 bundle game. Kèm `_TAI_LIEU/` là công trình trinh sát đã có sẵn |
| `backend/` | Solution .NET 10: `api`, `gamehost`, `worker`, `migrator`, `admin` + bộ test |
| `deploy/` | Dockerfile, `compose.yml`, Caddy, script triển khai (`scripts/`) |
| `HUONG-DAN-DEPLOY/` | **Hướng dẫn triển khai** cho đội dev nhận bàn giao |
| `docs/` | Tài liệu dự án. **Bắt đầu từ [`docs/README.md`](docs/README.md)** (mục lục + trạng thái + sống/lưu-trữ) |
| `_ke-thua/` | Mã mang sang từ hệ cũ — xem bên dưới |

---

## 🔴 Điểm cắm backend: `Client/_TAI_LIEU/lop-client/build-templates/web-mobile/endpoints.json`

Client đã được **bứng sạch URL cứng** (GitHub/Bitbucket/pastebin/GitLab/FingerprintJS/cdnjs) về
một tệp cấu hình duy nhất. README của lớp client ghi thẳng: *"Gắn backend mới ở đây; KHÔNG sửa mã."*

Hợp đồng backend gồm bốn phần:

1. **`cau-hinh/swebv363.json`** — cấu hình web client tải lúc khởi động.
   Khoá cấp 1: `status`, `rs_domain`, `host_domain`, `lp_domain`, `tracking_url`,
   `availableGames`, `loginConfig`, `streamUrls`. Có bản mẫu ở `_TAI_LIEU/mock/cau_hinh_swebv363.json`.
2. **`api100`** — tiền tố REST API. Bỏ trống thì client **tự suy** `https://api100.<tên miền của services.id>`.
3. **Các khoá `ws_*`** — WebSocket theo họ game: `ws_mini_binary`, `ws_xdtl`, `ws_dual`,
   `ws_tx_live`, `ws_xd_live`, `ws_xdtt_live`, `ws_bc`, `ws_bacc_live`, `ws_bacc8_live`,
   `ws_aviator`, `qilin_socket`, `alone_api`/`alone_ws` (chế độ ALONE của game bài).
4. **Khoá Tier-2** (`<bundle>.<TRƯỜNG>`) — game **bên thứ ba**: `bti_games`, `evo_games`,
   `saba_games`, `sexy_games`, `via_games`, `vivo_games`, `sportbook`, `volta_*`, các `c5-*` livestream.
   **Không phải thứ mình xây** — chúng trỏ sang nhà cung cấp.

Quy ước an toàn đã cài sẵn: khoá rỗng `""` ⇒ trỏ về `https://khong-cau-hinh.invalid/...`,
tức **game đó không kết nối được cho tới khi được cấu hình** — hỏng thì ĐÓNG, không âm thầm đi tiếp.

### Máy chủ giả đã chạy được
`_TAI_LIEU/mock/mock_p7.py` (23 KB) phục vụ sẵn: `/gw/auth/authorize`, `/gw/auth/token`,
`/gameapi/public/server-time`, `/gameapi/public/history/config`,
`/gameapi/public/livestream/auth-stream`, `/jackpot/all`, `/lobby`, `/mini`, `/bundles`,
`/distributor`, `/acs`, `/rules/`, `/sa/`, `/tracking`, `/ws/`.

➜ **Đây là đặc tả sống của API.** Backend mới nên bắt đầu bằng cách làm cho client chạy được
với backend thật thay cho mock này, từng tuyến một.

---

## `_ke-thua/` — mang sang từ hệ cũ

| Thư mục | Dòng | Dùng làm gì |
|---|---|---|
| `CardGame-rules/` | 2.171 | Luật Ba Cây, Liêng, Mậu Binh, Tiến Lên — **thuần, không I/O, không phụ thuộc giao thức**. Dùng lại được |
| `CardGame-tests/` | 5.782 | Bộ kiểm đã đối chiếu hàng triệu nước đi với engine thật. Tài sản giá trị nhất |
| `tai-lieu-cu/` | — | Hợp đồng giao thức của hệ cũ. Giao thức đã chết, nhưng **cách lập hợp đồng** thì đáng học |

**Không mang sang:** tầng dây Simms, tầng mạng, ví, bàn, sảnh của hệ cũ — đọc để học mẫu,
viết lại theo kiến trúc mới. Lý do ở `docs/BAI-HOC-TU-HE-CU.md`.

---

## Nguyên tắc nền

1. **Xây từ ngoài vào trong.** Hạ tầng (ví tiền, định danh, sổ cái, cấu hình, triển khai) phải
   vững trước. Game lắp sau — và lắp bao nhiêu cũng được mà không phải sửa móng.
2. **Nghiệp vụ trong C#, không trong stored procedure.** Hệ cũ có 1.924 SP và không có một bộ kiểm
   tự động nào cho đường tiền.
3. **Mỗi chốt kiểm phải được đột biến thử.** Chốt kiểm chưa chứng minh là bắt được lỗi thì chỉ là
   đồ trang trí. Xem mục 2 của `BAI-HOC-TU-HE-CU.md`.
4. **Code và comment 100% tiếng Anh. Trao đổi và tài liệu tiếng Việt.**
