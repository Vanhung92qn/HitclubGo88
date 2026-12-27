# Ảnh Baccarat Classic (2420) — nguồn trong client
Ngày: 2026-12-28 · Trạng thái: 🟢 HIỆN HÀNH — ảnh riêng của bản Classic (gid 2420, bundle `ktek_rng_3997`) cho trang admin
(`src/Baccarat.tsx`); mỗi tệp: nguồn, cỡ, sha256.

- **Nguồn**: repo client `C:\Hitclubgo88\Client\hitclub`; đường dẫn tính từ `assets/subgames/ktek_rng_3997/`.
- **“chép”**: chép nguyên byte. **“cắt”**: cắt một khung của `_autoatlas/trang_1ae1f8bdd/Table_Text.png`
  (788×339, sha256 `dbd82a617eca21f946120a31b25ba3dc0da6a0c894d273205e4570626333bfa6`) — một ảnh chứa cả năm chữ trên chiếu; khung
  lấy bằng ô bao của từng vùng đục của kênh alpha, không chỉnh tay. sha256 dưới đây là của **tệp đã cắt**.
- Trang dùng ảnh của HỌ (`public/baccarat/`) cho phần còn lại. Hai tệp bản Classic **không** có hình riêng, nên vẫn là
  của họ: `ball_light.png` (vầng sáng đánh dấu hạt mới nhất — của trang, không phải của game nào) và `bg_num_pair.png`.
- Trang **không bọc da game** (chủ dự án đã chê kiểu đó): nền và màu hệ thống giữ nguyên, chỉ sân khấu và các thẻ mang màu
  của bản này: Con xanh lơ `#3ac4e1`, Cái đỏ `#dc2d2d`, Hoà xanh lá `#12810b`, đôi bạc `#939393` — lấy bằng cách lấy trung bình
  15 % điểm bão hoà nhất của chính mấy tệp dưới đây, không phải màu tự chọn.
- Tổng 54.390 byte, 19 tệp.

| Tệp | Cách | Nguồn | px | byte | Hình gì | sha256 |
|---|---|---|---|---|---|---|
| `tu_player.png` | cắt | `_autoatlas/trang_1ae1f8bdd/Table_Text.png` — khung (1, 219, 151×109) | 151×109 | 17.432 | Chữ “NHÀ CON / PLAYER” của bản 3997 — nhãn ô Con trên chiếu. | `26e89cbf2553a47671833160ba2416db462877aa8167716124bc828b833ea8a3` |
| `tu_banker.png` | cắt | `_autoatlas/trang_1ae1f8bdd/Table_Text.png` — khung (634, 226, 154×101) | 154×101 | 16.869 | Chữ “NHÀ CÁI / BANKER” — nhãn ô Cái. | `06cf9c4053879ac0469980385a065541a9020b10a3f3eae0f13f6a1f23193f8a` |
| `tu_tie.png` | cắt | `_autoatlas/trang_1ae1f8bdd/Table_Text.png` — khung (357, 280, 68×59) | 68×59 | 3.159 | Chữ “HOÀ / TIE” — nhãn ô Hoà. | `d57492363a046ab1a43f3b94642db9d9d8a459c6003eb1e4262479f3c9d298de` |
| `tu_ppair.png` | cắt | `_autoatlas/trang_1ae1f8bdd/Table_Text.png` — khung (190, 171, 96×26) | 96×26 | 4.149 | Chữ “CON ĐÔI” — nhãn ô Con đôi. | `ca86fea1369d89df4ae5e87942d5df02bd5b767542b8ac73466544404f44777b` |
| `tu_bpair.png` | cắt | `_autoatlas/trang_1ae1f8bdd/Table_Text.png` — khung (504, 171, 85×26) | 85×26 | 3.581 | Chữ “CÁI ĐÔI” — nhãn ô Cái đôi. | `fb936f0532c9aa5f4f238458ef59d6e81cd7f0629a49b39b6451736bb36f49c2` |
| `ball_player.png` | chép | `_autoatlas/trang_1ae1f8bdd/Icon_Player.png` | 30×30 | 1.135 | Đĩa xanh đặc — hạt Con ở ô cầu, ô thống kê, thẻ lớp cầu. | `d0c5504662002ed5335b776c5fd9dc5ed4420048f5e1babf72238cc6ee661f24` |
| `ball_banker.png` | chép | `_autoatlas/trang_1ae1f8bdd/Icon_Banker.png` | 30×30 | 1.345 | Đĩa đỏ đặc — hạt Cái. | `d5d6ba2fe803c94c4f88c7d5316353d1dddb5cf44fecaa990146fae1ad297f98` |
| `ball_tie.png` | chép | `_autoatlas/trang_1ae1f8bdd/Icon_Tie.png` | 30×30 | 1.166 | Đĩa xanh lá đặc — hạt Hoà. | `ab5111639cfed9a39fdb845d01337507ec811b527051bb5f8cb4ad33a1f8043b` |
| `circle_player.png` | chép | `Sprites/_3/Icon_Circle_Blue.png` | 30×30 | 761 | Vòng xanh rỗng — Con trên cầu lớn. | `7cbc69047d99beb6a5c374d057e0b9fbc866d69f73b4d39dcef7c76193309bba` |
| `circle_banker.png` | chép | `Sprites/_2/Icon_Circle_Red.png` | 30×30 | 708 | Vòng đỏ rỗng — Cái trên cầu lớn. | `8450d63cf336573e5be643f172ef504705e72dc32fc7d07bab1bbe6a287443fc` |
| `circle_pair.png` | chép | `Sprites/Icon_Circle_silver.png` | 30×30 | 656 | Vòng bạc — dấu đôi ở chú thích và dòng thống kê. | `ca6454fe05630bca847c7ba6cbe9dddd1cfba15714e5724c268c3cbd6868d8e5` |
| `dot_player.png` | chép | `Sprites/Icon_Dot_Blue.png` | 30×30 | 584 | Chấm xanh nhỏ — Con trên cầu mắt to và cầu nhỏ. | `d986d2650139f066ba3888e4d272f3450f80ac7ad6ed02633770cd947da8e7b9` |
| `dot_banker.png` | chép | `Sprites/Icon_Dot_Red.png` | 30×30 | 588 | Chấm đỏ nhỏ — Cái trên cầu mắt to và cầu nhỏ. | `a8457fb94cd11b1b95225898636f2a0564be026a9e5e5a6eb38607dd72fad691` |
| `ic_slash_player.png` | chép | `Sprites/_3/Icon_Line_Blue.png` | 30×30 | 420 | Vạch xanh — Con trên cầu gián. | `b552db1b35a5faf5bef0989e6b42c96d805813ae7b25d060af3d32d5d0cb730c` |
| `ic_slash_banker.png` | chép | `Sprites/_3/Icon_Line_Red.png` | 30×30 | 376 | Vạch đỏ — Cái trên cầu gián. | `e1b525e49da644a1b72cc5a1c560326579244b6ee79690758dc8112140ecafb8` |
| `ic_slash_tie.png` | chép | `Sprites/Xet_green.png` | 24×24 | 403 | Vạch xanh lá — nét hoà vẽ đè lên vòng cầu lớn. | `583de2e704dfdf8483643a1d50387b41b0a151bc09537a4a4c1680f5252c40b5` |
| `ic_triangle_player.png` | chép | `Sprites/Icon_Triangle_Blue.png` | 30×30 | 368 | Tam giác xanh — Con trên cầu gián. | `8a904a3a8dbf8ec0cd210fa3139cc8008be75be78f70c8b944199869af0b5584` |
| `ic_triangle_banker.png` | chép | `Sprites/_3/Icon_Triangle_Red.png` | 30×30 | 333 | Tam giác đỏ — Cái trên cầu gián. | `87e596120095ade422f8237dfa6309df52d395f7daab46973db5f832dd5f3d73` |
| `ic_triangle_tie.png` | chép | `Sprites/_3/Icon_Triangle_Green.png` | 30×30 | 357 | Tam giác xanh lá — Hoà trên cầu gián. | `77c4b6d85e5669739424993a8a20c0d4f1c93bc96791be910ed1c4c7880675d0` |
