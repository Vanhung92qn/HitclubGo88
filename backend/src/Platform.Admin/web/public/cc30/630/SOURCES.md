# Ảnh Bí Mật Cleopatra (gid 630, dịch vụ 9988) — nguồn trong client
Ngày: 2026-12-28 · Trạng thái: 🟢 HIỆN HÀNH — 14 ảnh chép **nguyên byte** từ bundle `ktek_slot_9988` cho trang admin của bản
(`src/Cc30SlotPage.tsx`, khai ở `src/cc30Slots.ts`). Cách làm cho một bản Ktek mới: `docs/cong/go88/THEM-SLOT-KTEK.md` §6.1.

- **Nguồn**: `C:\Hitclubgo88\Client\hitclub\assets\subgames\ktek_slot_9988/_autoatlas/trang_1d6bc5c6b/` (chỉ đọc). Cột
  *nguồn* dưới đây tính từ thư mục ấy. Bản Go88 (`Client/go88-m1/assets/subgames/ktek_slot_9988/_autoatlas/trang_1d6bc5c6b/`)
  **giống hệt**: đã băm đối chiếu **cả 14 tệp**, sha256 khớp từng tệp một.
- **Chép nguyên byte, chỉ đổi tên**: sha256 ghi ở đây = sha256 của tệp nguồn (kiểm lại lúc sinh bảng này: đọc cả hai tệp rồi so
  từng byte).
- **Tên tệp = mã ký hiệu của server** (`Games.Slots.Cleopatra.CleopatraSymbols`) ⇒ trang không cần bảng tra: ô lưới mang mã, ảnh
  là `symbol-<mã>.png`.
- **Không chép gì in thương hiệu nhà vận hành cũ**: đã mở xem cả 14 ảnh, không ảnh nào có.
- Bản này **không có ảnh tựa**: bundle không có tệp nào kiểu `Text_<tên game>.png` (atlas chỉ có chữ chung
  `trang_110028a1b/Text_LuatChoi.png`, `Text_NoHu.png`… dùng cho mọi bản Ktek), nên `cc30Slots.ts` của 630 không khai `title`.

## Mã nào là ảnh nào — bằng chứng

Client tra ảnh bằng **tên frame** trong mảng `symbols` của prefab `_frompack/SlotSymbol9988.prefab` (nút 4): 13 uuid, mà
`.meta` của chúng trỏ đúng 13 tệp `_autoatlas/trang_1d6bc5c6b/{2,3,4,5,6,7,8,9,10,A,J,K,R}.png` — tên tệp **chính là** tên
frame. Thần RA không nằm trong mảng ấy: prefab `_frompack/RespinSymbol9988.prefab` (nút 11) có `symbolSprites` = `[R, R1]`,
và `R1.png` là Thần RA.

Server gửi đúng những tên ấy: `CleopatraSymbols.NameOf`
(`backend/src/Games.Slots/Cleopatra/CleopatraSymbols.cs:108-125`) — `Pharaoh` → `"2"`, … `JackCard` → `"J"`, `Scatter` → `"A"`,
`Scarab` → `"R"`, `Wild` → `"K"`, `Ra` → `"R1"`. Nên **mã ⇄ frame ⇄ tệp** là một dây liền; bảng dưới ghi cả ba. Đã mở xem từng
ảnh một để chắc hình đúng tên.

Hai chỗ cần nói rõ:

- **`"J"` là HAI thứ**: bài J (mã 9, có trả thưởng) và ô trống của bàn bonus (mã 15, `CleopatraSymbols.Empty`). Hai thứ không
  bao giờ gặp nhau — bàn bonus không có bài J — nên trang admin vẽ `symbol-9.png` cho ô mang mã 9, còn ô trống của bàn bonus
  (mã 15) **không có ảnh**: trang để trống.
- **Mã 1 là Pharaoh, không phải Cleopatra**. Cleopatra là **Wild** (mã 13, `symbol-13.png`, có chữ WILD). Client không đặt tên
  cho ký hiệu nào — `_frompack/infoPage2Left.csv` / `…Right.csv` chỉ nói luật Scatter và Wild — nên tên tiếng Việt ở bảng này
  và ở `cc30Slots.ts` là **mô tả hình**, không phải chuỗi lấy từ client.

## Bảng ảnh

Cột: **mã** = mã server · **frame** = tên frame client tra · **px** = rộng×cao · **byte** = cỡ tệp.

| Mã | Hình gì | Tệp | Nguồn | Frame | px | byte | sha256 |
|---|---|---|---|---|---|---|---|
| `1` | Pharaoh: mặt vàng, khăn nemes xanh–vàng, rắn hổ mang ở trán | `symbol-1.png` | `2.png` | `2` | 170×160 | 19.503 | `4a7909877d4cf461667c8a5e5d818e9a65b31cee551d1bdd7fd5f50806226849` |
| `2` | Horus: đầu chim ưng vàng, mắt xanh lục | `symbol-2.png` | `3.png` | `3` | 170×160 | 19.098 | `644db6daae438983c5e846ccabd81cb369ea59b64ab37230b22b090a0e7cb3c8` |
| `3` | Anubis: đầu chó rừng đen, khăn sọc vàng | `symbol-3.png` | `4.png` | `4` | 170×160 | 15.997 | `58c4f9063eaf5e024b69535f91f54a09ca283dd1be3ca27c40e7b3f4cb89ed09` |
| `4` | Kim tự tháp dưới trời xanh | `symbol-4.png` | `5.png` | `5` | 170×160 | 15.421 | `52026c0b29c012bc0cbdc9a06e2e89791da7dc07b476e8d6f29aa01c12450a12` |
| `5` | Ankh vàng trên nền đá kim tự tháp | `symbol-5.png` | `6.png` | `6` | 170×160 | 14.285 | `c4cb78e77b9473fc4352c70c29c17a060d5b2a40855140d5f4e71f9c233ef189` |
| `6` | Bài A: chữ A xanh lục viền vàng–đỏ | `symbol-6.png` | `7.png` | `7` | 170×160 | 9.382 | `a27826399914f1f037088f8a96ed2f5a9d94504779faecb003784166ab403b4e` |
| `7` | Bài K: chữ K đỏ viền vàng | `symbol-7.png` | `8.png` | `8` | 170×160 | 10.334 | `1e9f5196be973ccbbaf2b193e6fd3fb4687c2fc6a95efc80ca3595d03202cf52` |
| `8` | Bài Q: chữ Q hồng viền vàng | `symbol-8.png` | `9.png` | `9` | 170×160 | 10.760 | `74ea12533c8d4163514ab4fbe7f1850b12a214a07a421d5ddaf9cd6111bfc715` |
| `9` | Bài J: chữ J xanh dương viền vàng | `symbol-9.png` | `J.png` | `J` | 170×160 | 8.540 | `c30979d1414050af227cfdd0c579fe27d6c9063a60b2cf9f95f522b08df165cd` |
| `10` | Bài 10: chữ 10 cam–vàng khắc chữ tượng hình | `symbol-10.png` | `10.png` | `10` | 170×160 | 12.503 | `3ad982f7ca6c3e391ce030b3d4ba2d378b40f8e53f1157854bd4bc29d4a8966f` |
| `11` | Scatter: mặt nạ pharaoh vàng, chữ SCATTER | `symbol-11.png` | `A.png` | `A` | 220×160 | 26.731 | `19d865276cbd53e6506c4c0569e1030d95b31158106b1252fb67877cc7ff720f` |
| `12` | Con Bọ hung xanh–vàng xoè cánh | `symbol-12.png` | `R.png` | `R` | 170×160 | 13.296 | `b482a4fc23d67cb189ff89ffa06d47512f616cb0d002e32cad17a7f386e4b8ed` |
| `13` | Wild: Cleopatra, chữ WILD | `symbol-13.png` | `K.png` | `K` | 170×160 | 20.932 | `84eb69c32d93e7cd1b1f315f2289e5dbcf6370ff83f3440e0562d621f4425eb5` |
| `14` | Thần RA: đầu chim ưng, đĩa mặt trời | `symbol-14.png` | `R1.png` | `R1` | 170×160 | 20.969 | `6ce8785840526cd4b667144a050ad1527e533ed8053511e20cfd628e48aa6a79` |

Tổng: **217.751 byte** (212 KB) — dưới trần ~1,5 MB một trang.

**Màu nhấn** `216, 179, 79`: vàng trội của nền bản này, đo từ `Sprites/bg_Cleo.png` (536×328) — điểm ảnh có sắc 40–50°, lấy
trung vị. Khai ở `cc30Slots.ts` dưới `art.accent`.
