# Ảnh The Witcher (gid 620, dịch vụ 9985) — nguồn trong client
Ngày: 2026-12-27 · Trạng thái: 🟢 HIỆN HÀNH — 17 ảnh chép **nguyên byte** từ bundle `ktek_slot_9985` cho trang admin của bản
(`src/Cc30SlotPage.tsx`, khai ở `src/cc30Slots.ts`). Cách làm cho một bản Ktek mới: `docs/cong/go88/THEM-SLOT-KTEK.md` §6.1.

- **Nguồn**: `C:\Hitclubgo88\Client\hitclub\assets\subgames\ktek_slot_9985/` (chỉ đọc). Mọi đường dẫn dưới đây tính từ thư mục
  đó. Bản Go88 (`Client/go88-m1/assets/subgames/ktek_slot_9985/`) **giống hệt**: đã băm đối chiếu `Sprites/_6/2.png`,
  `Sprites/K1.png`, `Sprites/megaWildSymbol.png`, `Sprites/Text_TheWitcher.png` — sha256 khớp cả bốn.
- **Chép nguyên byte, chỉ đổi tên**: sha256 ghi ở đây = sha256 của tệp nguồn. Tổng 346.448 byte; tệp lớn nhất 64.272 byte.
- **Tên tệp = mã ký hiệu của server** (`Games.Slots.Witcher.WitcherSymbols`) ⇒ trang không cần bảng tra: ô lưới mang mã, ảnh là
  `symbol-<mã>.png`.
- **Không chép gì in thương hiệu nhà vận hành cũ**: đã mở xem cả 17 ảnh, không ảnh nào có.

## Mã nào là ảnh nào — bằng chứng

Client không tra ảnh bằng tên tệp mà bằng **tên frame** trong mảng `symbols` của prefab
`_frompack/SlotSymbol9985.prefab` (lớp `scripts/T554/SlotSymbol9985.js` kế thừa `scripts/T331/SlotSymbol.js`, hàm
`changeToSymbol(t)` lấy `this.assets[t]`, mà `assets` là mảng đó đánh khoá theo tên frame —
`convertAssetArrayToObject`, `scripts/T249/utils.js`). Mảng ấy có 16 frame: `2 3 4 5 6 7 8 9 10 A K J Q K1 K2 s1`.

Server gửi đúng những tên ấy: `WitcherSymbols.NameOf` (`backend/src/Games.Slots/Witcher/WitcherSymbols.cs:78-95`) — `Ciri` → `"2"`,
… `Caltrop` → `"Q"`, `Scatter` → `"A"`, `Geralt` → `"K"`, `Magic` → `"K1"`. Nên **mã ⇄ frame ⇄ tệp** là một dây liền; bảng dưới
ghi cả ba. Đã mở xem từng ảnh một để chắc hình đúng tên.

Hai chỗ **không** chép thẳng được:

- **`K` (Geralt, mã 13)**: frame `K` là `Sprites/_9/K.png`, **198 byte, trong suốt hoàn toàn** — client không vẽ ô, nó bật ảnh phủ
  cả cuộn `bigWildR1` (`scripts/T549/SlotTableHistory9985.js:61-63`) và Spine `Spines/TWSymbolGeraltWild`. Nên trang admin lấy
  chính ảnh phủ cuộn ấy, `Sprites/megaWildSymbol.png`, và vẽ **một ảnh cao bằng ba ô** khi cả cuộn là Geralt (`art.tall`).
- **`K1`/`K2` (mã 14)**: server chỉ có **một** mã Magic và gửi `"K1"`; client đổi sang `K2` ở cuộn 5
  (`scripts/T549/SlotTableHistory9985.js:50-52`: `if (4 == a && "K1" == t[o]) t[o] = "K2"`). Trang admin làm y hệt bằng
  `art.swapped` — `symbol-14.png` là Triss, `symbol-14b.png` là Yennefer.

## Bảng ảnh

Cột: **mã** = mã server · **frame** = tên frame client tra · **px** = rộng×cao · **byte** = cỡ tệp.

| Mã | Hình gì | Tệp | Nguồn | Frame | px | byte | sha256 |
|---|---|---|---|---|---|---|---|
| `1` | Ciri | `symbol-1.png` | `Sprites/_6/2.png` | `2` | 180×170 | 24.462 | `de3702b5f8eb0201ab7ed14ee50849afe88b624977407dcb7c6d0f471f14bc34` |
| `2` | Renfri | `symbol-2.png` | `Sprites/_9/3.png` | `3` | 180×170 | 21.933 | `57d2d9b929543d3f0cca197f1cba2b113571a77e916b3bf22f42e37cfb3590a2` |
| `3` | Sabrina | `symbol-3.png` | `Sprites/_11/4.png` | `4` | 180×170 | 21.070 | `f1f405dce7a7c0150d1a96163fc76415135ae53e3af3d396b937f1ffdf27931d` |
| `4` | Jaskier | `symbol-4.png` | `Sprites/_17/5.png` | `5` | 180×170 | 20.879 | `1883ea54e357987265042679c91a76d40c68552110056ffca399cdf320484382` |
| `5` | Đá quý | `symbol-5.png` | `Sprites/_4/6.png` | `6` | 170×160 | 9.841 | `fee0a55fcc7c41a82c35517213730fa3c9ab367a76056c46df15c44c62c3116b` |
| `6` | Túi vàng | `symbol-6.png` | `Sprites/_19/7.png` | `7` | 170×160 | 15.648 | `1df3c059d477c89d2e395b582aa864dc2f863b975cac0a5c479e57758be8f69e` |
| `7` | Bản đồ (cuộn giấy + la bàn) | `symbol-7.png` | `Sprites/_13/8.png` | `8` | 170×160 | 16.518 | `6f891a5d831c440858d227d26a63b28e7c87c949c29eb8d6dcf206ed0b34f390` |
| `8` | Sách | `symbol-8.png` | `Sprites/_12/9.png` | `9` | 170×160 | 15.576 | `ed5a9ae151487bedc708e8229931606a8b44fa6f926fcce064fb85bc40e9ae13` |
| `9` | Huy hiệu sói | `symbol-9.png` | `Sprites/_9/10.png` | `10` | 180×170 | 15.186 | `9db657ca35dc6437560c41c14b834c98732dec02436552f725158e68822eea83` |
| `10` | Móng vuốt | `symbol-10.png` | `Sprites/_2/J.png` | `J` | 180×170 | 13.349 | `fe59b2a7c1232c8f5ab3670aa045887a3c3dfc930dd4b98d871e67407f8f486c` |
| `11` | Đinh ba cạnh | `symbol-11.png` | `Sprites/_5/Q.png` | `Q` | 180×170 | 14.263 | `7931cc7b366144cb46b563f3e4c11332612ae66cc51cfd050e9703917ae25608` |
| `12` | Scatter — bình thuốc. chữ SCATTER | `symbol-12.png` | `Sprites/_6/A.png` | `A` | 180×170 | 16.320 | `06269c45e638af7ad4de6a061bf5e0f793c4d37d1ce3b6e8132f6854391bb8ac` |
| `13` | Wild Geralt. phủ cả cuộn | `symbol-13.png` | `Sprites/megaWildSymbol.png` | — | 240×520 | 64.272 | `ebf8aef6d571260ed9baa4dac57e413fd06b4080ebeba8dd47957809248b4491` |
| `14` | Wild Triss (chữ WILD) | `symbol-14.png` | `Sprites/K1.png` | `K1` | 180×200 | 27.040 | `e8ac6ea244048a95707bf6e4ba61fdca84493ce66e47ef039800bf47737f10dc` |
| `14 ở cuộn 5` | Wild Yennefer (chữ WILD) | `symbol-14b.png` | `Sprites/K2.png` | `K2` | 180×200 | 26.316 | `a26f2accb6f3a790dac99b6e34461e2d517c2d8de6e13ad1fadbabaab8506110` |
| `—` | Song kiếm: ký hiệu phụ. đủ 5 cuộn thì nổ hũ | `mark.png` | `Sprites/s1.png` | `s1` | 180×170 | 16.694 | `dbfd025fe0482c1901ffbe99f4c51fb8d364e28eead4ea969d89a43960741c84` |
| `—` | Chữ tựa "THE WITCHER" | `title.png` | `Sprites/Text_TheWitcher.png` | — | 264×35 | 7.081 | `c4cdd7b151b257f68e3b3d1704b4e314326d43ff3c19fc2012ce0ebc94a16eb0` |

Tổng: **346.448 byte** (338 KB) — dưới trần ~1,5 MB một trang.
