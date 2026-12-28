# Ảnh Rồng Hổ Ktek (2507): nguồn trong client
Ngày: 2026-12-28 · Trạng thái: 🟢 HIỆN HÀNH: ảnh của trang chỉnh cầu Rồng Hổ (`src/RongHoKtek.tsx`), lấy từ bundle `ktek_rng_3919`.

- **Nguồn**: repo client `C:\Hitclubgo88\Client\hitclub`, đường dẫn tính từ `assets/subgames/ktek_rng_3919/` (Go88 có cùng byte).
- **“chép”**: chép nguyên byte. **“cắt”**: cắt khung theo bảng khung đi kèm ảnh (`_atlas/cardPopup.plist`), khung nào nằm ngang thì xoay lại; ảnh gốc
  `_atlas/cardPopup.png`, sha256 `eb2e309a745e3d33564fe282b298cfb38c9019f01ba081e770cf3e0ee39e64dd`.
- Khung 0…51 của ảnh gốc xếp cơ, rô, tép, bích, mỗi chất từ A tới K; khung 52 là mặt lưng. Tên tệp ở đây: `Card_<hạng 1…13><chất>.png`, chất `C` cơ, `R` rô, `T` tép, `B` bích.
- Chỉ mặt bàn và dấu hai bên mang màu của game. Nền, nút và chữ của trang giữ màu hệ thống.

| Tệp | Cách | Nguồn | px | byte | sha256 |
|---|---|---|---|---|---|
| `ic_dragon.png` | chép | `_autoatlas/trang_1176bf92e/ic_dragon.png` | 174×144 | 19.204 | `07efd27aa198a329a5b7e00532a51b4cd39cd6a9bdd957ae63836000668bc263` |
| `ic_tiger.png` | chép | `_autoatlas/trang_1176bf92e/ic_tiger.png` | 142×131 | 18.353 | `4b59028fe5f66f1dbc981240932b2be953da540b1966248a9a145b7f54d08ea9` |
| `cards/back.png` | cắt | `_atlas/cardPopup.png`, khung 52 | 82×116 | 26.709 | `f84862672c8072648d6352f9f075da84b8416088c2150aa60628afce904909eb` |
| `cards/Card_*.png` (52 tệp) | cắt | `_atlas/cardPopup.png`, khung 0…51 | 82×116 | 618.627 (cả bộ) | của chuỗi 52 mã băm nối nhau theo thứ tự khung: `5d9a724e3bdf5b185f776ec07625f0a58290db9c67f5ab0a5dce9e0618c6a229` |
