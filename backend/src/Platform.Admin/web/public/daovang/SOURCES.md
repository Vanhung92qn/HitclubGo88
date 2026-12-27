# Ảnh Đào Vàng 607 (Hitclub / Go88) — nguồn trong client
Ngày: 2026-12-27 · Trạng thái: 🟢 HIỆN HÀNH — 3 ảnh của Đào Vàng (gid 607, client gid 230) **cắt ra** từ atlas Spine của client
cho trang admin (`src/DaoVang.tsx`, `src/daovang.css`); mỗi tệp: nguồn, cỡ, sha256.

- **Nguồn**: repo này, `Client/hitclub/assets/subgames/daovang/Spines/gold_miner/` (bó `subgames/daovang`), commit
  `5c4fc170c4634b1b5eebc77d7da95e4466f5f78e`. Một tệp duy nhất: `gold_miner.png`, 1921×491, sha256
  `44c30c4764428ff4c956fa46bf500fca9d931a5d99336c6bddf07fb37768df2c`. Client Go88 có cùng bó, cùng ảnh.
- 🔴 **KHÔNG chép nguyên byte**: hòn đá, cục vàng và quả bom của game không phải tệp PNG rời — chúng là **vùng trong atlas Spine**
  (`gold_miner.atlas`), skeleton vẽ từng ô của lưới 4×5. Nên mỗi ảnh ở đây là: cắt đúng ô mà `gold_miner.atlas` khai (`xy`, `size`,
  `rotate`), xoay lại nếu atlas xoay, rồi thu về cạnh dài 96 px (Lanczos) cho vừa ô 48 px của trang — gấp đôi cho màn hình 2×.
  Không sửa màu, không cắt thêm, không thêm chữ.
- **Cách cắt lại được** (chạy lại cho cùng kết quả): đọc `gold_miner.atlas`, lấy ba vùng dưới đây, `crop` theo `xy`/`size` (vùng
  `rotate: true` lưu xoay 90° theo chiều kim đồng hồ ⇒ `ROTATE_270` để trả về), rồi `thumbnail((96, 96), LANCZOS)`, lưu PNG
  `optimize=True`.
- **Chỉ cắt đủ dùng**: ba ô của lưới. Không cắt thợ mỏ, hiệu ứng nổ, bánh răng, băng chuyền, khung thắng — trang vẽ bằng CSS.
- **Không có chữ, không có thương hiệu** trong cả ba ảnh.

| Tệp | Vùng atlas | xy | size | px sau khi thu | byte | Hình gì | sha256 |
|---|---|---|---|---|---|---|---|
| `rock.png` | `Rock_board3` (rotate: true) | 411, 71 | 102×91 | 96×86 | 14.337 | Hòn đá chưa đập — ô của lưới 4×5. | `dc648f50a398b91002f5ec7cbdfac6aab28c29cbfa111ecae633a7299c563229` |
| `gold.png` | `Gold_board3` | 1505, 161 | 108×79 | 96×70 | 11.955 | Cục vàng — ô đã đập ra vàng. | `9cd833e66c70f381a3bd9705300fdfff0bf7067fe32217101d2abad9bfd7d3b8` |
| `bomb.png` | `bomb2` | 1016, 241 | 113×138 | 79×96 | 12.693 | Quả bom — ô đã đập trúng bom, và quả bom chưa lộ ở chi tiết ván. | `d97de010eb2cb0b73bca7343866f5b5eddfe5a2b2a6b4246e18f82f7d1e50adc` |

Tổng 38.985 byte (trần của phiếu: ~1,5 MB).
