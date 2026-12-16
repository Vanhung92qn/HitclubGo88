# Ảnh Aviator Classic (Hitclub / Go88) — nguồn trong client
Ngày: 2026-12-16 · Trạng thái: 🟢 HIỆN HÀNH — 3 ảnh của Aviator Classic (gid 2506) chép nguyên byte từ client Go88 cho trang admin
(`src/AviatorClassic.tsx`); mỗi tệp: nguồn, cỡ, sha256.

- **Nguồn**: repo client Go88 `H:\clients\go88`, commit `e50fabe2a24eeea723756089e79fa4e9d07d458d`; đường dẫn tính từ
  `assets/subgames/r_aviator/`. Chép từ đối tượng git của commit đó (`git cat-file blob`), không từ thư mục làm việc. Đều là PNG.
- **Chép nguyên byte, chỉ đổi tên**: sha256 dưới đây = sha256 blob nguồn; đã băm lại cả 3 bản chép, khớp hết. Tổng 842.169 byte.
- **Chỉ chép đủ dùng** (theo duyệt của lead): nền trời, máy bay, khung hũ. Không chép cả bó: chip hệ số, ảnh đại diện, hành tinh,
  khung bảng xếp hạng không chép — trang vẽ bằng CSS.
- **Màu hệ số** không phải ảnh: trang tô chip bằng màu TRUNG BÌNH của 7 ảnh chip của client, theo ngưỡng của
  `PopupLSPAviator.setColorLSP` (`scripts/T655/PopupLSPAviator.ts:80-84`: < 1,5 · < 3 · < 5 · < 8 · < 15 · < 50 · còn lại), thứ tự ảnh
  là mảng `listColor` của `R_Aviator/MainAviator.fire:4740` (uuid → `_autoatlas/trang_125e2205c/*.png.meta`):
  `xam` #7d7d7d · `xanh` #515ec7 · `tim` #8746bc · `xanh la` #70c508 · `vang` #d8ba15 · `cam` #d35e16 · `do` #c82a1e.
- **Không chép gì in thương hiệu** (bỏ `logo.png` và mọi ảnh có chữ).

| Tệp | Nguồn | px | byte | Hình gì | sha256 |
|---|---|---|---|---|---|
| `sky.png` | `Sprites/BG_1_1120x620.png` | 1120×620 | 578.343 | Bầu trời đêm vũ trụ — nền cảnh bay và nền đầu trang. | `97ba202f9ca7bcae91d3dca98cf21bf209b7abff5d315cca1e25d2bff4a53046` |
| `plane.png` | `_autoatlas/trang_1cdc4f3de/may bay.png` | 542×289 | 229.579 | Máy bay — dấu máy bay trên đường bay, ảnh chờ cất cánh, trang trí đầu trang. | `e57fc92a95709f8e782c51816a59f96b5b45a77a7ceaf1efcea108db1f939550` |
| `jackpot-bar.png` | `_autoatlas/trang_125e2205c/hu bg.png` | 348×67 | 34.247 | Khung hũ viền vàng — nền dòng số tiền hũ. | `69a198da45dae9663df933d9721ccebf582b86db98161f730e2e5acdd19b9090` |
