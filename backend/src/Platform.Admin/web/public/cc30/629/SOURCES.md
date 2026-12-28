# Ảnh Cung Hỷ Phát Tài (gid 629, dịch vụ 9968) — nguồn trong client
Ngày: 2026-12-28 · Trạng thái: 🟢 HIỆN HÀNH — 11 ảnh **cắt từ atlas** của bundle `ktek_slot_9968` cho trang admin của bản
(`src/Cc30SlotPage.tsx`, khai ở `src/cc30Slots.ts`). Cách làm cho một bản Ktek mới: `docs/cong/go88/THEM-SLOT-KTEK.md` §6.1.

- **Nguồn**: `C:\Hitclubgo88\Client\hitclub\assets\subgames\ktek_slot_9968/` (chỉ đọc). Mọi đường dẫn dưới đây tính từ thư mục đó.
  Bản Go88 (`Client/go88-m1/assets/subgames/ktek_slot_9968/`) **giống hệt**: kịch bản cắt băm **cả hai tệp nguồn** ở cả hai cổng
  và dừng nếu lệch — `Symbols_Winline.png` `c5e283b84948985913ae5b4146201f41bcbbbd4ac11e1309ae86efa308e45283` (1.015.708 byte),
  `Symbols_Winline.plist` `0abe8f70b8962f11e375b87b225030c5a1e02bf2bc59c1aa5d0b2582e4dcd0b3` (11.407 byte).
- 🔴 **Không chép nguyên byte được** — như Sơn Tinh Thuỷ Tinh 9999: ký hiệu của bản này **không có tệp PNG riêng**, cả mười một
  nằm trong **một** tấm `_atlas/Symbols_Winline.png` (986×1234) mà `_atlas/Symbols_Winline.plist` (cocos2d format 2) chia thành 35
  khung. Nên sha256 ở bảng dưới là **của tệp cắt ra**, không phải của tệp nguồn.
- **Khác 9999 ở chỗ**: atlas này **có xoay và có cắt mép**. Năm khung (`6 8 9 K`, và `7` lệch một điểm) được xếp **xoay một phần
  tư**, và cả mười một đều bị cắt mép (`sourceSize` lớn hơn `frame`). Kịch bản xoay trả lại rồi **dán về đúng chỗ cũ trên khổ chưa
  cắt mép**, theo `offset` của chính plist — đúng phép tính mà `tools/minislot_admin_art.py` làm bằng Pillow. Giữ khổ chưa cắt mép
  là cố ý: nhờ vậy ký hiệu nào cũng đứng đúng tỉ lệ so với ô, như game vẽ.
- **Tên tệp = mã ký hiệu của server** (`Games.Slots.CungHyPhatTai.CungHyPhatTaiSymbols`) ⇒ trang không cần bảng tra: ô lưới mang
  mã, ảnh là `symbol-<mã>.png`.
- **Không chép gì in thương hiệu nhà vận hành cũ**: đã dán cả 11 ảnh thành một tấm rồi nhìn — chữ duy nhất trên ảnh là **tên của
  chính game** ("CUNG HỶ PHÁT TÀI" trên mặt chiêng, `symbol-9.png`) và chữ "Tài Lộc" trên câu đối.
- **Bản này không có**: ảnh chữ tựa riêng (chữ tựa nằm trên mặt chiêng và trong nền `Sprites/BG_MainG.jpg`) ⇒ `art.title` để
  trống; ký hiệu phủ cả cuộn (`tall`) — Wild rơi nguyên cuộn ba ô nhưng client vẽ **ba đồng tiền** chồng nhau trên một nền chung
  (`_frompack/SlotSymbol9968.prefab` có `wildBackgroundFrames`, ba khung nền **sau** ba ô), không vẽ một ảnh cao; ảnh đổi theo
  cuộn (`swapped`); ký hiệu phụ (`mark`) — `CungHyPhatTaiGame.ReadGrid` gửi `Marks` rỗng.

## Mã nào là ảnh nào — bằng chứng

Client không tra ảnh bằng tên tệp mà bằng **tên frame**: `scripts/T331/SlotSymbol.js` `changeToSymbol(t)` lấy `this.assets[t]`, mà
`assets` là mảng `symbols` của prefab đánh khoá theo tên frame (`convertAssetArrayToObject`, `scripts/T249/utils.js`). Mảng
`symbols` của `_frompack/SlotSymbol9968.prefab` có **đúng 11 uuid**, và **cả 11 tra ra subMeta của
`_atlas/Symbols_Winline.plist.meta`** — tên frame theo đúng thứ tự mảng: `2 3 4 5 6 7 8 9 L Q K`.

Server gửi đúng những tên ấy: `CungHyPhatTaiSymbols.NameOf` (`backend/src/Games.Slots/CungHyPhatTai/CungHyPhatTaiSymbols.cs`) —
`Buffalo` → `"2"`, `Carp` → `"3"`, `Toad` → `"4"`, `Sceptre` → `"5"`, `Envelope` → `"6"`, `Couplet` → `"7"`, `Ace` → `"8"`,
`King` → `"9"`, `Gong` → `"L"`, `Queen` → `"Q"`, `Wild` → `"K"`. Nên **mã ⇄ frame ⇄ khung atlas** là một dây liền; bảng dưới ghi
cả ba. Đã mở xem từng ảnh một (dán thành một tấm) để chắc hình đúng mã: tên frame ở đây **không phải** chất bài — `"2"` là Trâu
vàng (trả cao nhất) còn `"9"` là chữ K.

🔴 **Đừng lấy mảng `blurSymbols`** của chính prefab ấy: cũng 11 uuid, cũng tra ra `Symbols_Winline.plist`, nhưng là **ảnh nhoè lúc
cuộn quay** (`ffc49115…`, `5ecf6b41…`, …). Hai mảng nằm cạnh nhau trong cùng một nút, rất dễ lấy nhầm.

## Bảng: mã ⇄ frame ⇄ khung atlas ⇄ tệp

| Mã | Ký hiệu | Frame | Khung trong atlas (x,y w×h) | `offset` | Khổ chưa cắt mép | Byte | sha256 (tệp cắt ra) |
|---|---|---|---|---|---|---|---|
| `1` | Trâu vàng | `2` | `217,815 166×156` | `-4,5` | 200×200 | 57.772 | `b6cc6da29a303fbb082b299a75c574fb7eac9f4e223dadddc3b2208aa769bb87` |
| `2` | Cá vàng | `3` | `725,865 134×138` | `-1,0` | 200×200 | 42.684 | `a3b2984de275eb245e020345d1c964ab6d4f18b4808fc64ea4148cdfb61753fa` |
| `3` | Cóc ngọc | `4` | `699,729 128×130` | `0,0` | 200×200 | 36.043 | `a5070ee7a4779a1fdd7fed22c9380ae34d52ebd2d202e8232f3f98074ab1df53` |
| `4` | Ngọc Như Ý | `5` | `725,1009 120×110` | `-2,0` | 200×200 | 17.890 | `915ec6eac11a3d0f68a493f0e014927f0ef06c3b968891a53f0044f379c72dab` |
| `5` | Bao lì xì | `6` | `865,831 136×100 xoay` | `0,0` | 200×200 | 27.301 | `d398f9f9f41d034c541b962b29d3e4014cf4c76fd8f612ae9fdf853fba1eaab0` |
| `6` | Câu đối "Tài Lộc" | `7` | `865,973 116×114` | `0,1` | 200×200 | 22.457 | `aebed8174faffa2b1b53761758cf75359a51849d65c1624bfb4e8f9cc915b35e` |
| `7` | Chữ A | `8` | `267,1145 86×112 xoay` | `5,0` | 156×150 | 10.372 | `8850c1ec2a400aad38e588fbcb962353e84f3ff469103401de8c2ae56e57a7f5` |
| `8` | Chữ K | `9` | `703,1125 92×106 xoay` | `3,-1` | 156×150 | 12.742 | `de8b32c0cc12a2df23f87acb59be645252b906d1dd9faa6687e216e2bddee26b` |
| `9` | Chiêng (mặt in tên game) | `L` | `3,297 242×242` | `0,0` | 300×300 | 119.198 | `d42a5418f6bf10ffa853d41d6c95e263e861712f2e184dee35d999fe564f0d97` |
| `10` | Chữ Q | `Q` | `815,1125 96×106` | `-5,-1` | 156×150 | 12.457 | `7b18727b5cc41139589392930793ee8f04eea0631c12336ace7a8badcfd8b0f8` |
| `11` | Wild — đồng tiền vàng | `K` | `559,865 162×160 xoay` | `0,-8` | 200×200 | 47.880 | `99ce3414c4c77053680c8841a16477fe7ba50d8b61ecf6af58a61a826639e9b0` |

Tổng: **406.796 byte** (397 KB) — dưới trần ~1,5 MB một trang. Tệp lớn nhất là mặt chiêng, 119.198 byte (khổ 300×300, gấp rưỡi
các ký hiệu khác, đúng như atlas ghi).

## Lệnh cắt lại (chạy từ gốc repo)

```bash
python -B tools/cc30_slot_art_9968.py --go88 C:/Hitclubgo88/Client/go88-m1
```

Kịch bản chỉ dùng thư viện chuẩn (`zlib` + năm bộ lọc PNG — atlas là PNG RGBA 8 bit, không xen dòng), nên **không cần Pillow**;
máy này không có Pillow, mà `tools/minislot_admin_art.py` thì cần. Chạy lại cho ra **đúng từng byte** như bảng trên (đã chạy hai
lần, sha256 khớp cả 11 tệp) vì mọi dòng ghi ra đều không lọc và nén ở mức 9.

**Màu `accent` `'190, 22, 26'`**: trung bình **5.007** điểm ảnh đỏ của `symbol-5.png` (bao lì xì) và `symbol-6.png` (câu đối) —
hai ký hiệu đỏ duy nhất của bản — lọc theo `s > 0,5`, `0,25 < l < 0,65` và hue `< 18°` hoặc `> 345°`. Không lấy vàng (màu nhiều
nhất của game) vì ô ăn tiền của trang đã tô vàng hệ thống (`--sl-gold`, `slot.css:221`): hai thứ vàng chồng nhau thì không còn
thấy ô nào ăn tiền.
