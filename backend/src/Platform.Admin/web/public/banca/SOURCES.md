# Ảnh Bắn Cá — nguồn trong client
Ngày: 2026-11-11 · Trạng thái: 🟢 HIỆN HÀNH — 1 ảnh của Bắn Cá (gid 400) chép nguyên byte từ client cho các trang admin Bắn Cá
(`src/BanCaParts.tsx`, `src/banca.css`); nguồn, cỡ, sha256.

- **Nguồn**: repo client `C:\SourceCode\Client`; đường dẫn nguồn tính từ `Client/assets/`. PNG nền trong suốt.
- **Chép nguyên byte, chỉ đổi tên**: sha256 dưới đây = sha256 tệp nguồn (đã băm lại bản chép, khớp).
- **Cách dùng**: trang Info "Hệ số cá" của game (5 nhóm: Cá nhỏ, Cá vừa, Cá to, Cá ngẫu nhiên, Cá đặc biệt — cá đầu đàn); trang admin cắt
  từng ô 128 × 102 bằng `background-position` (toạ độ góc trái trên từng ô đo trên chính ảnh, ghi ở `FISH` của `BanCaParts.tsx`) để làm biểu
  tượng loại cá (`Games.BanCa.FishKinds`). Mực Laser, Cá Bom, Vua Cá, Rồng, Thiềm Thừ không có ô trên ảnh này: trang vẽ huy hiệu chữ.
- Ảnh đại diện người chơi dùng bản chép của Sun Rồng (`public/sunrong/avatars/`, cùng quy tắc `avatar_` + (|id mod 20| + 1)).

| Tệp | Nguồn | px | byte | Hình gì | sha256 |
|---|---|---|---|---|---|
| `fish.png` | `cc30-fish4-1993/1_Data_MultiLang/vi/Sprites/BigImages/Info/Info_HSC.png` | 786×1360 | 447.585 | Bảng hệ số cá của popup thông tin trong game (32 ô cá, mỗi ô có hệ số). | `d77f67efff10a4ff619f722428e326e2a605dab376ce1206cf7efc3a8980dc78` |
