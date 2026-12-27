# Ảnh Hắc Thoại Ngộ Không (gid 621, dịch vụ 9831) — nguồn trong client
Ngày: 2026-12-27 · Trạng thái: 🟢 HIỆN HÀNH — 18 ảnh chép **nguyên byte** từ bundle `ktek_slot_9831` cho trang admin của bản
(`src/Cc30SlotPage.tsx`, khai ở `src/cc30Slots.ts`). Cách làm cho một bản Ktek mới: `docs/cong/go88/THEM-SLOT-KTEK.md` §6.1.

- **Nguồn**: `C:\Hitclubgo88\Client\hitclub\assets\subgames\ktek_slot_9831/` (chỉ đọc). Mọi đường dẫn dưới đây tính từ thư mục
  đó. Bản Go88 (`Client/go88-m1/assets/subgames/ktek_slot_9831/`) **giống hệt**: đã băm đối chiếu
  `_autoatlas/trang_11aaada23/9831_K.png`, `…/9831_A.png`, `…/9831_D6.png`, `…/9831_B.png`, `…/9831_3_09bef523.png` — sha256 khớp
  cả năm.
- **Chép nguyên byte, chỉ đổi tên**: sha256 ghi ở đây = sha256 của tệp nguồn. Tổng 812.973 byte; tệp lớn nhất 75.752 byte.
- **Tên tệp = mã ký hiệu của server** (`Games.Slots.NgoKhong.NgoKhongSymbols`) ⇒ trang không cần bảng tra: ô lưới mang mã, ảnh là
  `symbol-<mã>.png`.
- **Không chép gì in thương hiệu nhà vận hành cũ**: đã mở xem cả 18 ảnh, không ảnh nào có.

## Mã nào là ảnh nào — bằng chứng

Client không tra ảnh bằng tên tệp mà bằng **tên frame** trong mảng `symbols` của prefab
`_frompack/SlotSymbolHistory9831.prefab` (và `SlotSymbol9831.prefab`, cùng mảng): lớp `scripts/T581/SlotSymbol9831.js:37` dựng
`this.assets = convertAssetArrayToObject(this.symbols)`, mà hàm ấy (`scripts/T575/CustomUtils9831.js:141-148`) lấy `_name` của
sprite frame và **bỏ tiền tố `9831_`** làm khoá; `scripts/T331/SlotSymbol.js:43-49` vẽ `this.assets[t]` với `t` là tên server gửi.

Server gửi đúng những tên ấy: `NgoKhongSymbols.NameOf` (`backend/src/Games.Slots/NgoKhong/NgoKhongSymbols.cs`) — `Armour` → `"2"`,
… `Bell` → `"7"`, `Wukong` → `"K"`, `Scatter` → `"A"`, `Imp1..3` → `"C1".."C3"`, `Demon1..6` → `"D1".."D6"`, `Erlang` → `"B"`.
Mảng `symbols` có đúng 18 frame, một cho mỗi mã. Đã mở xem từng ảnh một để chắc hình đúng tên; thứ tự giải của sáu Yêu Vương
(`×10 ×14 ×24 ×50 ×70 ×100`) khớp ảnh luật `Sprites/9831_Info_2.png` đọc từ dưới lên, và khớp bản ghi thật
(`_frompack/TutorialData9831.json` bước 28: `D5` mang `700000.0` = ×70 ở mức cược 10.000; bước 37: `D6` mang `1000000.0` = ×100).

🔴 **Một chỗ hậu quả của việc đục bundle**: `cctool` dồn cả ảnh tĩnh lẫn ảnh nhoè vào **một** thư mục auto-atlas
`_autoatlas/trang_11aaada23/`, nên mười frame trùng tên đã bị thêm đuôi băm (`9831_3_09bef523`, `9831_C1_d59c83c2`…). Khoá sau khi
bỏ `9831_` thành `3_09bef523`, không còn khớp tên server gửi ⇒ client **vẽ ô trong suốt** cho các mã ấy
(`SlotSymbol.js:53-54` đặt `opacity = 0`). Đây là lỗi của bản dịch ngược, không phải của dây: xem mục "Chờ gói" trong báo cáo
gói 2 của phiếu 36. Bảng dưới lấy ảnh theo **mảng `symbols` (tĩnh)**, nên ảnh trong trang admin vẫn đúng hình dù tên frame sai.

## Bảng ảnh

Cột: **mã** = mã server · **frame** = tên frame client tra · **px** = rộng×cao · **byte** = cỡ tệp.

| Mã | Hình gì | Tệp | Nguồn (`_autoatlas/trang_11aaada23/`) | Frame | px | byte | sha256 |
|---|---|---|---|---|---|---|---|
| `2` | Giáp Hầu Vương (5/4/3 cuộn: 100/50/25 xu) | `symbol-2.png` | `9831_2.png` | `2` | 250×250 | 32.765 | `8864413978f06affbd28a9b05fbcfc819c5e270953066c5399523eb844fcc0d4` |
| `3` | Mũ giáp (60/30/15) | `symbol-3.png` | `9831_3_09bef523.png` | `3` | 250×250 | 30.425 | `d2acbefc36203581475abca973a747e0beac55a86bb0818e804bc7473bc2d55e` |
| `4` | Giày giáp (40/20/10) | `symbol-4.png` | `9831_4_533b1280.png` | `4` | 250×250 | 26.464 | `08da428983cd4c0ecf6682533b6b3388b418d64fa93f0a9bab808160742e4a2c` |
| `5` | Mặt nạ quỷ (20/10/5) | `symbol-5.png` | `9831_5.png` | `5` | 250×250 | 12.310 | `8060f1580f7bac1ac8ed05006c9574558d5618b70692cb03e36670f83f3bc624` |
| `6` | Thạch thú (10/6/3) | `symbol-6.png` | `9831_6.png` | `6` | 250×250 | 11.161 | `c017e130600acbca4258d5d274554fead8cf1b5079a59521e45f8015d8721b4b` |
| `7` | Chuông đá (8/5/2) | `symbol-7.png` | `9831_7.png` | `7` | 250×250 | 9.083 | `7283c3669ffbd6184a1abceaadda63ad91f29d99aada97705b52d7a50df1d8ce` |
| `10` | Wild Ngộ Không. chỉ cuộn 2-3-4 | `symbol-10.png` | `9831_K.png` | `K` | 280×280 | 61.488 | `a678d27e98c6934d7af655a112a73f7d0db52f529b93c1f2fc7a74ffd4888a35` |
| `11` | Scatter — cổng trời. chữ SCATTER | `symbol-11.png` | `9831_A.png` | `A` | 280×280 | 75.752 | `c171591028b3698fdbb2a759086ff0ff38708deae38974bc9971029c1ae52313` |
| `21` | Tiểu yêu xanh lam | `symbol-21.png` | `9831_C1_d59c83c2.png` | `C1` | 300×300 | 40.357 | `a0df8b0b8664b5a92c192f873d12b399ade770f854551e6d234b553cc57baefd` |
| `22` | Tiểu yêu xanh lục cầm đao | `symbol-22.png` | `9831_C2.png` | `C2` | 300×300 | 41.391 | `4a724cee4e2b75bfbf1b8f80ea7936812079dbe1e907bde147ea544c1021fdc0` |
| `23` | Tiểu yêu tím hai đầu | `symbol-23.png` | `9831_C3.png` | `C3` | 300×300 | 42.794 | `d54605a7a916bb4e22caa839d3f639bd44a6d01c1a9fc7a62d2e318a80cc9c63` |
| `31` | Yêu Vương 1 — gấu nâu (×10) | `symbol-31.png` | `9831_D1.png` | `D1` | 300×300 | 55.346 | `7c9057237f7a614d05d6c8ed0d79d25e513e51322d9b1e32d0d55014dd4f20f1` |
| `32` | Yêu Vương 2 — lợn vàng (×14) | `symbol-32.png` | `9831_D2.png` | `D2` | 300×300 | 71.012 | `f6aed683cb8972c7b0eb346b6f11fb3e02645706a917ade4aa8988816698435b` |
| `33` | Yêu Vương 3 — lực sĩ trọc (×24) | `symbol-33.png` | `9831_D3.png` | `D3` | 300×300 | 56.382 | `3bd0471acf43b4fbabdba4f26ce4f8a4ec13f22bede4ae41c66590ba1137994b` |
| `34` | Yêu Vương 4 — lão tóc bạc (×50) | `symbol-34.png` | `9831_D4.png` | `D4` | 300×300 | 62.356 | `c94d9c1f8941b217b2a67eed0d8fdc863c55396055fd819ff44bc317e57586b2` |
| `35` | Yêu Vương 5 — quỷ đỏ (×70) | `symbol-35.png` | `9831_D5.png` | `D5` | 300×300 | 62.333 | `3df1e97f67127308ff714ef5c41d5433aa1273c8650ed4f6233461c4ac42ba0d` |
| `36` | Yêu Vương 6 — sói bạc (×100). giết là nổ hũ | `symbol-36.png` | `9831_D6.png` | `D6` | 300×300 | 60.478 | `cdf0505e1d7943de16d93e55e1a301f09476a689ad338eb5900814a29f714b4a` |
| `40` | Nhị Lang Thần — nhiệm vụ ẩn. thưởng ×2 mầm hũ | `symbol-40.png` | `9831_B.png` | `B` | 280×280 | 61.076 | `0c2e358399b53a6d792a9744966315c54fae98de21de865756dad31c1e3e4ec3` |

Tổng: **812.973 byte** (794 KB) — dưới trần ~1,5 MB một trang.
