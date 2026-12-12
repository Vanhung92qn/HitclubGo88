# Quy ước viết tài liệu & bộ nhớ

Ngày: 2026-12-12 · Trạng thái: HIỆN HÀNH — viết docs và memory ở đâu, thế nào. Đọc tệp này TRƯỚC khi tạo hay sửa một tài
liệu (`docs/`) hay một memory.

Mục tiêu: ít tệp, dễ tìm, khó hiểu sai. Tài liệu to và nhiều chỉ thêm rối.

## A. Tài liệu trong `docs/`

### A.1 Cửa vào và quy tắc vàng

- `docs/README.md` là **cửa vào duy nhất**: bản đồ tài liệu + danh mục game. 🔴 Tạo, xoá, dời hay đổi vai trò một tệp ⇒
  cập nhật `README.md` trong cùng commit. `tools/doc_refs.py` báo tệp ở `docs/` hay `docs/huong-dan-thu/` mà bản đồ chưa liên
  kết, và game có công tắc trong migration mà danh mục thiếu dòng.
- Bản đồ chỉ ghi điều **ổn định**. Tình trạng hay đổi (game mở hay đóng, việc chờ ai, "chờ lead gộp") không ghi vào README
  hay vào câu trạng thái đầu tệp: nó ở `NHAT-KY.md`, ở trang admin, ở lệnh `game-status`. Ghi vào là sẽ sai.
- Chính sách sandbox chỉ ở `TINH-NANG-CHO-PHEP.md`; tệp khác trỏ về, không chép, không bàn lại.
- Mâu thuẫn giữa docs và mã ⇒ mã thắng (`CLAUDE.md` §5); sửa docs ngay.
- 🔴 Không bao giờ ghi bí mật (mật khẩu, khoá, token, chuỗi kết nối, tài khoản) vào docs (`CLAUDE.md` §1).

### A.2 Địa chỉ ổn định

Mã nguồn dẫn tài liệu theo địa chỉ: tên tệp (`THIET-KE-P6.md`), số quy tắc và số mục của `CLAUDE.md` ("CLAUDE.md rule 16",
"CLAUDE.md §3.3"), số mục của một tệp (`VAN-HANH.md` §15). Vì vậy:

- **Không đổi tên** một tệp mà mã đang dẫn; **không đánh số lại** quy tắc hay mục. Mục mới lấy số tiếp theo.
- Tệp hết vai trò mà mã còn dẫn ⇒ để nguyên chỗ, đổi nhãn trạng thái. Không ai dẫn nữa ⇒ dời vào `lich-su/`.
- Trước khi dời, xoá hay đổi tên: chạy `python -B tools/doc_refs.py` từ gốc repo. Nó đọc mọi tệp git theo dõi và báo mọi chỗ
  trỏ không tới: đường dẫn, tên tệp, liên kết, "CLAUDE.md rule N / §N", "VAN-HANH §N". Sửa các chỗ SỐNG. Lịch sử (`NHAT-KY.md`,
  `nhat-ky/`, `lich-su/`, `soat/`, `VA-CLIENT.md`) giữ đường dẫn cũ; tên tệp là duy nhất nên vẫn tra được.

### A.3 Đặt tên và chỗ đặt

| Loại | Tên, chỗ |
|---|---|
| Hợp đồng dây client của một game | `HOP-DONG-<GAME>.md` ở `docs/`; dây khác hẳn của một cổng khác: `cong/<cổng>/` |
| Thiết kế server, plan của một game hay một mục | `THIET-KE-<TÊN>.md` |
| Kế hoạch nhiều pha (cả nền tảng, một nhóm cổng) | `KE-HOACH-<TÊN>.md`: `KE-HOACH-NEN-TANG.md`, `cong/KE-HOACH-HITCLUB-GO88.md` |
| Hướng dẫn chủ dự án thử | `huong-dan-thu/HUONG-DAN-THU-<TÊN>.md` |
| Phần riêng một cổng | `cong/<cổng>/` (khuôn ở `cong/README.md`) |
| Biên bản soát một pha | `soat/pN/` |
| Tệp hết vai trò | `lich-su/` |

- Tên tệp viết hoa, gạch ngang, chữ Việt không dấu; thư mục chữ thường.
- Mỗi game: một hợp đồng, một thiết kế, thêm hướng dẫn thử nếu có. Không đẻ tệp thứ tư cho cùng game; không bản `-v2`, `-draft`:
  sửa tại chỗ.

### A.4 Đầu mỗi tệp

```
# <Tiêu đề>

Ngày: <ngày> · Trạng thái: <HIỆN HÀNH | HỒ SƠ NỀN | LƯU-TRỮ> — <một câu: tệp này là gì>
```

- **HIỆN HÀNH** — nguồn sự thật, cập nhật khi hệ đổi. **HỒ SƠ NỀN** — lịch sử thiết kế của hệ đang chạy, đọc để hiểu "vì sao".
  **LƯU-TRỮ** — hết vai trò; câu đầu trỏ nguồn thay thế.
- Câu trạng thái nói tệp LÀ gì, không kể tiến độ. Tiến độ ở `NHAT-KY.md`.

### A.5 Thân tệp

- Mục có số (`## 1.`, `### 1.1`). Tệp dài hơn khoảng 150 dòng mở đầu bằng mục lục ngắn.
- Khẳng định về giao thức hay mã ⇒ dẫn `file:dòng`. Trước khi nói "không có / không được" ⇒ đọc rồi nêu bằng chứng (`CLAUDE.md` §5).
- Một ý một chỗ; chỗ khác trỏ về, không chép.

### A.6 Nhật ký

- `NHAT-KY.md` giữ **tháng hiện tại**; mục mới ở trên cùng; năm dòng đầu không đổi (các nhánh thêm mục ngay dưới đó và gộp sạch).
- Sang tháng mới, người gộp (lead) dời các mục của tháng vừa qua, nguyên văn, sang một tệp của tháng đó trong `nhat-ky/` (đầu
  tệp theo `nhat-ky/2026-11.md`), sửa dòng chỉ ở cuối `NHAT-KY.md`, rồi kiểm: số mục trước bằng tổng số mục sau.
- Mã và tài liệu dẫn "`docs/NHAT-KY.md` <ngày>" của một tháng đã qua: mục đó ở tệp của tháng ấy.

### A.7 Thuật ngữ

- Bảng ở `THUAT-NGU.md`. Khái niệm mới ⇒ thêm một dòng vào cuối bảng, cùng commit với mã (`CLAUDE.md` §2).

## B. Bộ nhớ (`C:\Users\AdminPC\.claude\projects\c--SourceCode\memory\`)

- Bộ nhớ là cho thứ repo không ghi được: sở thích và góp ý của chủ dự án, chỉ dẫn tới tài nguyên bên ngoài, việc đang mở chờ
  quyết định. Tình trạng làn, đường đi của mã, lịch sử deploy đã ở docs và nhật ký: memory chỉ trỏ tới.
- Một việc một tệp. Frontmatter `name`, `description` (một câu để gợi nhớ), `metadata.type` ∈ {`user`, `feedback`, `project`,
  `reference`}. `feedback` và `project` có dòng **Why:** và **How to apply:**. Liên kết bằng `[[tên]]`.
- `MEMORY.md` là chỉ mục, nạp vào mọi phiên: mỗi memory một dòng, giữ **không quá 40 dòng**. Làn xong ⇒ điều còn mở chuyển vào
  memory việc mở, tệp của làn xoá đi.
- Ghi ngày tuyệt đối. 🔴 Không bí mật (token, mật khẩu, proxy, tài khoản) trong memory.

## C. Viết vào đâu — tra nhanh

| Nội dung | Nơi |
|---|---|
| Luật làm việc bất biến | `CLAUDE.md` |
| Tên tiếng Anh của một khái niệm | `docs/THUAT-NGU.md` |
| Chính sách sandbox | `docs/TINH-NANG-CHO-PHEP.md` |
| Hợp đồng dây, thiết kế của game | `docs/HOP-DONG-*`, `docs/THIET-KE-*` |
| Phần riêng một cổng | `docs/cong/<cổng>/` |
| Hướng dẫn chủ dự án thử | `docs/huong-dan-thu/` |
| Việc đã làm, quyết định đã chốt (có ngày) | `docs/NHAT-KY.md` (tháng này) |
| Vận hành VPS, deploy, lệnh | `docs/VAN-HANH.md`; dựng server mới: `docs/HUONG-DAN-DEPLOY.md` |
| Vá client | `docs/VA-CLIENT.md` (Sunwin); `docs/cong/<cổng>/VA-CLIENT.md` (cổng khác) |
| Ngữ cảnh, sở thích cho agent sau | memory |
| Biên bản soát một pha · tệp hết vai trò | `docs/soat/pN/` · `docs/lich-su/` |
