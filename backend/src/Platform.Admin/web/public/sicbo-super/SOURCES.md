# Ảnh Sicbo Super (3407) — nguồn trong client
Ngày: 2026-12-28 · Trạng thái: 🟢 HIỆN HÀNH — ảnh riêng của bản Super (gid 3407, bundle `ktek_rng_3932`) cho trang admin
(`src/Sicbo.tsx`); mỗi tệp: nguồn, cỡ, sha256.

- **Nguồn**: repo client `C:\Hitclubgo88\Client\hitclub`; đường dẫn tính từ `assets/subgames/ktek_rng_3932/`.
- **"chép"**: chép nguyên byte (sha256 dưới đây = sha256 tệp nguồn, đã băm lại sau khi chép).
- Trang dùng ảnh của HỌU (`public/sicbo/`) cho mọi thứ còn lại — bát lắc, nắp, đồng xu, huy hiệu hạng, ảnh đại diện. Thư mục này
  chỉ đè đúng những tệp bản Super có hình riêng: xúc xắc và ba chữ kết quả. Trang không bọc da game (chủ dự án đã chê kiểu đó).
- 🔴 **Mặt phẳng lấy từ atlas, không lấy từ `Sprites/`**: trong bundle này có sáu tệp `Sprites/**/dice*.png` cũng 53×54 nhưng
  **nặng 6,2 MB mỗi tệp** (rác của bản dịch ngược). Bộ `_autoatlas/trang_116930980/` cùng hình, cùng cỡ, 2–4 KB — lấy bộ này.
- 🔴 **Bộ 3D nằm rải ba thư mục**: `Sprites/` (3, 4), `Sprites/_2/` (2, 5), `Sprites/_3/` (1, 6) — cả sáu cùng 122×136, đã xem từng
  tệp để chắc số chấm khớp tên. Ba chữ kết quả cũng vậy: `_2/text_tai`, `_5/text_xiu`, `_5/text_bao`, cả ba 45×25
  (bộ `*_history` trong atlas thì ba cỡ khác nhau 78×49 / 85×50 / 102×58 — không dùng).
- Tổng 166.629 byte, 15 tệp.

| Tệp | Cách | Nguồn | px | byte | Hình gì | sha256 |
|---|---|---|---|---|---|---|
| `dice-1.png` | chép | `_autoatlas/trang_116930980/dice1.png` | 53×54 | 2.223 | Mặt xúc xắc phẳng 1 (ô cầu, bảng ván, lịch sử). | `1135be1820de678b619134543b09d66e0c3e304a3e25043083a42d35abacbd8b` |
| `dice-2.png` | chép | `_autoatlas/trang_116930980/dice2.png` | 53×54 | 2.199 | Mặt xúc xắc phẳng 2 (ô cầu, bảng ván, lịch sử). | `dcfb0d6be37385fe52190f72fae217f0b301feb5edb4b7870768a914f27e81ef` |
| `dice-3.png` | chép | `_autoatlas/trang_116930980/dice3.png` | 53×54 | 2.596 | Mặt xúc xắc phẳng 3 (ô cầu, bảng ván, lịch sử). | `2e6885fe396e4e1d9de7f228e8cbe388eafb2702d234b597414d17dc8be77951` |
| `dice-4.png` | chép | `_autoatlas/trang_116930980/dice4.png` | 53×54 | 2.942 | Mặt xúc xắc phẳng 4 (ô cầu, bảng ván, lịch sử). | `91cf09fc6c925d7f00dda811205057c198c73c8ebcbb5d2b5c4423a3c1ce6870` |
| `dice-5.png` | chép | `_autoatlas/trang_116930980/dice5.png` | 53×54 | 3.375 | Mặt xúc xắc phẳng 5 (ô cầu, bảng ván, lịch sử). | `b4c3954b97e696309eeebbbb0a4b953552fa43c50f2c42c35e968c8d9c94af27` |
| `dice-6.png` | chép | `_autoatlas/trang_116930980/dice6.png` | 53×54 | 3.726 | Mặt xúc xắc phẳng 6 (ô cầu, bảng ván, lịch sử). | `b97f9fddf53d9e43f3412511da0637eaeabfd171322b350cd6be4509d924e87f` |
| `dice3d-1.png` | chép | `Sprites/_3/dice1.png` | 122×136 | 20.900 | Xúc xắc 3D mặt 1 (sân khấu, lúc mở bát). | `6d8eb06a20bf8e2f9074e26fad683cdf39c1a07a90e1bc76e644b035e6034a96` |
| `dice3d-2.png` | chép | `Sprites/_2/dice2.png` | 122×136 | 22.244 | Xúc xắc 3D mặt 2 (sân khấu, lúc mở bát). | `6a6cfcc26ff68c0bfee7e07176e44102d2c50dbe5608295395cc449659a657d8` |
| `dice3d-3.png` | chép | `Sprites/dice3.png` | 122×136 | 23.446 | Xúc xắc 3D mặt 3 (sân khấu, lúc mở bát). | `67ab4e8c598a1566dd0630ff3ba71d490242a5c3cd809e313e467ee421629616` |
| `dice3d-4.png` | chép | `Sprites/dice4.png` | 122×136 | 23.608 | Xúc xắc 3D mặt 4 (sân khấu, lúc mở bát). | `81e141c4307b6bcd056331b719870d46900424576bff14a4534e29fb9feabda4` |
| `dice3d-5.png` | chép | `Sprites/_2/dice5.png` | 122×136 | 23.306 | Xúc xắc 3D mặt 5 (sân khấu, lúc mở bát). | `d37ee6c23aa28354f31ccc6468afcb9a31f330efa8aafb18f0763d475c5cc188` |
| `dice3d-6.png` | chép | `Sprites/_3/dice6.png` | 122×136 | 24.815 | Xúc xắc 3D mặt 6 (sân khấu, lúc mở bát). | `ce2cbf5bac5e66fc3fe275d5cd047a5dc39b794a0543b7d45e57bfd394c19544` |
| `word-tai.png` | chép | `Sprites/_2/text_tai.png` | 45×25 | 3.936 | Chữ TÀI của bản này (kết quả trên sân khấu). | `d6053cdceef8b4fff6fd6aa15f9d29ff9b1c6c5f474c1de07048cec79574d63c` |
| `word-xiu.png` | chép | `Sprites/_5/text_xiu.png` | 45×25 | 4.311 | Chữ XỈU của bản này. | `9ac99dc37988feb144d2afaba874c96f560a17eb11b682f0d1351c115c00912c` |
| `word-bao.png` | chép | `Sprites/_5/text_bao.png` | 45×25 | 3.002 | Chữ BÃO (ba mặt giống nhau). | `1efeb3199e0f389703c4fda3980c8bc7fae865bd15fefff7d4145785cb2465e8` |
