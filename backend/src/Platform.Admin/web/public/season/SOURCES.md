# Ảnh tám mùa của sảnh (Hitclub, Go88) — chụp từ client thật
Ngày: 2026-12-27 · Trạng thái: 🟢 HIỆN HÀNH — 16 ảnh của trang admin "Mùa & link sảnh" (`src/LobbyLook.tsx`), mỗi cổng tám ảnh.

- **Nguồn**: `e2e/genb-lobby-look.mjs` (pha `lobby-look` của `e2e/genb-local.mjs`) bật từng mùa bằng chính trang này, tải lại client rồi chụp sảnh
  1280×720, thu về 640×360, WebP chất lượng 0,8. Không chỉnh tay.
- **Bản client**: Hitclub commit `5ae4efb7b`, Go88 commit `7be4e0f3e` (hai bản phát hành 26/12).
- **Tên tệp**: `<cổng>/<số mùa>.webp`, số mùa là `ThemeType` của client (`T607/RMCThemeConfig.ts:3-12`): 0 mặc định · 1 EURO · 2 Năm mới · 3 Noel ·
  4 World Cup · 5 lễ 30/4 · 6 Trung thu · 7 Halloween.
- **Chụp lại** khi một bản client đổi hình của mùa: chạy pha trên, chép `season/<cổng>/` trong thư mục hiện vật vào đây.
