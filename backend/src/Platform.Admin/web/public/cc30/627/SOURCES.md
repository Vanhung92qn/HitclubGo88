# Ảnh Ngũ Long (gid 627, dịch vụ 9987) — nguồn trong client
Ngày: 2026-12-27 · Trạng thái: 🟢 HIỆN HÀNH — 14 ảnh chép **nguyên byte** từ bundle `ktek_slot_9987` cho trang admin của bản
(`src/Cc30SlotPage.tsx`, khai ở `src/cc30Slots.ts`). Cách làm cho một bản Ktek mới: `docs/cong/go88/THEM-SLOT-KTEK.md` §6.1.

- **Nguồn**: `C:\Hitclubgo88\Client\hitclub\assets\subgames\ktek_slot_9987/` (chỉ đọc). Mọi đường dẫn dưới đây tính từ thư mục
  đó. Bản Go88 (`Client/go88-m1/assets/subgames/ktek_slot_9987/`) **giống hệt**: đã băm đối chiếu **cả 14 tệp** nguồn, sha256
  khớp từng tệp một.
- **Chép nguyên byte, chỉ đổi tên**: sha256 ghi ở đây = sha256 của tệp nguồn. Tổng 465.461 byte; tệp lớn nhất 66.123 byte.
- **Tên tệp = mã ký hiệu của server** (`Games.Slots.NguLong.NguLongSymbols`) ⇒ trang không cần bảng tra: ô lưới mang mã, ảnh là
  `symbol-<mã>.png`.
- **Không chép gì in thương hiệu nhà vận hành cũ**: đã mở xem cả 14 ảnh, không ảnh nào có.

## Mã nào là ảnh nào — bằng chứng

Client không tra ảnh bằng tên tệp mà bằng **tên frame** trong mảng `symbols` của prefab `_frompack/SlotSymbol9987.prefab` (lớp
`scripts/T505/SlotSymbol9987.js` kế thừa `scripts/T331/SlotSymbol.js`, hàm `changeToSymbol(t)` lấy `this.assets[t]`, mà `assets`
là mảng ấy đánh khoá theo tên frame — `convertAssetArrayToObject`, `scripts/T249/utils.js`). Mảng có 25 frame:
`2 3 4 5 6 7 8 9 10 A J K K1 K2 K3 K4 K5 K6 K7 Q 2_FreeG 3_FreeG 4_FreeG 5_FreeG 6_FreeG`.

Server gửi đúng 13 trong số ấy: `NguLongSymbols.NameOf`
(`backend/src/Games.Slots/NguLong/NguLongSymbols.cs:114-130`) — `Phoenix` → `"2"`, … `Card9` → `"Q"`, `Scatter` → `"A"`,
`Wild` → `"K"`. Tên frame ở đây **không phải** chất bài: `"2"` là Phượng Hoàng (trả cao nhất) còn `"Q"` là số 9 (trả thấp
nhất) — đã mở xem từng ảnh một để chắc hình đúng mã, bảng dưới ghi cả ba (mã ⇄ frame ⇄ tệp).

Client còn đổi ảnh ở **vòng quay miễn phí**, trang admin thì không — và đó là chủ ý:

- **Wild theo con rồng đã chọn**: trong vòng miễn phí client vẽ `"K" + fgoi`, tức `K1`…`K7`, bảy đầu rồng bảy màu
  (`scripts/T505/SlotSymbol9987.js:98-106`). Lưới mà host gửi trang admin **không mang `fgoi`** (`Cc30SlotGrid` chỉ có ô, ô
  sáng, dấu và cờ `Free`), nên trang vẽ đầu rồng vàng gốc cho mọi vòng. Đổi được thì phải nới `Cc30SlotArt` của cả họ —
  không đáng, vì bảy ảnh chỉ khác màu.
- **Năm ký hiệu cao đổi nền**: `2`…`6` thành `2_FreeG`…`6_FreeG` trong vòng miễn phí (cùng hàm, dòng 107-112; `n` khai ở
  dòng 7). Cũng chỉ là cùng con vật trên nền khác — trang vẽ bản gốc.

Bảy đầu rồng ấy **xác nhận bảng rồng của luật** (`Games.Slots.NguLong.NguLongDragons`): `K1` bạc, `K2` đỏ, `K3` đen, `K4` tím,
`K5` xanh dương, `K6` vàng, `K7` xanh lá — đúng thứ tự `Ngân · Hoả · Hắc · Tử · Thanh · Kim · Lục` mà option 1…7 mang. Và
hai bộ chữ trên thẻ chọn rồng (`Sprites/Option_T1_<màu>.png`, `Option_T2_<màu>.png`) in thẳng số lượt và bộ hệ số:
trắng 25 lượt · 2, 3, 5 — đỏ 20 · 3, 5, 8 — đen 15 · 5, 8, 10 — **tím "RỒNG BÍ ẨN", "NGẪU NHIÊN số lần quay / hệ số nhân"** —
xanh dương 13 · 8, 10, 15 — vàng 10 · 10, 15, 30 — xanh lá 6 · 15, 30, 40. Khớp từng số với
`docs/cong/go88/THIET-KE-SLOT-NGU-LONG.md` §6.

## Bảng ảnh

Cột: **mã** = mã server · **frame** = tên frame client tra · **px** = rộng×cao · **byte** = cỡ tệp.

| Mã | Hình gì | Tệp | Nguồn | Frame | px | byte | sha256 |
|---|---|---|---|---|---|---|---|
| `1` | Phượng Hoàng | `symbol-1.png` | `Sprites/_16/2.png` | `2` | 220×220 | 66.123 | `bfc1f277dafb62a89f7c28660f713b04895846da5aca492664d6d57f95a20cdf` |
| `2` | Kỳ Lân | `symbol-2.png` | `Sprites/_11/3.png` | `3` | 220×220 | 53.509 | `6e3ff02299f323f879e63989b997e443eb0773db4c3cff26584d9365b8d74cab` |
| `3` | Cá chép | `symbol-3.png` | `Sprites/_13/4.png` | `4` | 220×220 | 45.393 | `3b8997e81864a98c8af26ff370330a75b4f6a9fca8c384416fc9e9c51fde6e3a` |
| `4` | Rùa vàng | `symbol-4.png` | `Sprites/_13/5.png` | `5` | 220×220 | 53.428 | `1eff62c5ad367722cf47d188b0f5baeaa9b2195d087fc1825af5788d4e9bef84` |
| `5` | Bao lì xì | `symbol-5.png` | `Sprites/6.png` | `6` | 220×220 | 52.972 | `6122e101f3b8c5c1f050f8d8450b9b58ccfac62978aab9586eb9c21ccdd01674` |
| `6` | Chữ A | `symbol-6.png` | `Sprites/_11/7.png` | `7` | 200×200 | 10.882 | `7c8527a97c64f99e4e7337ccf4c791538ac62aea97e4603ec5f4bb05a8c08a43` |
| `7` | Chữ K | `symbol-7.png` | `Sprites/_2/8.png` | `8` | 200×200 | 11.055 | `81622755b641875d7f4263e22a87c138241502b2a204e8087dca795045d6f8cf` |
| `8` | Chữ Q | `symbol-8.png` | `Sprites/_8/9.png` | `9` | 200×200 | 12.962 | `c8e9859198b186b43c59c53a74b22cb78058c3a78184dbd466f05914d297e693` |
| `9` | Chữ J | `symbol-9.png` | `Sprites/_2/10.png` | `10` | 200×200 | 9.884 | `37bef724cf600ba83cda7330afa5d0e0d75994709a994ce18513c1193444fecd` |
| `10` | Số 10 | `symbol-10.png` | `Sprites/_4/J.png` | `J` | 200×200 | 13.775 | `71172621caa4c024e3e5dac59bd1f32a8c25cb3a95c771add51b2030bb3c7aa1` |
| `11` | Số 9 | `symbol-11.png` | `Sprites/_4/Q.png` | `Q` | 200×200 | 13.306 | `fca58aa271d5c35e99003908788c24da91d8c893ebf3439430d747d968aac9a0` |
| `12` | Scatter — đồng tiền vàng | `symbol-12.png` | `Sprites/_4/A.png` | `A` | 200×200 | 53.250 | `f0e28da46eeba8f2d8855693e8829eda62f96efff0082fa8cad5d931ffd918a9` |
| `13` | Wild — đầu rồng vàng | `symbol-13.png` | `Sprites/_5/K.png` | `K` | 200×420 | 46.904 | `16726792f0970e614c1a80f7bc3a760406937ab4275469250005cc77f79f52f9` |
| `—` | Biểu tượng hũ (sub-symbol) | `mark.png` | `Sprites/_3/JP.png` | `JP` | 200×200 | 22.018 | `486e9f19fb42d758a4f9292470374cc1c3ce042b4e689a975ee58468eb009a08` |

`symbol-13.png` cao gấp đôi một ô (200×420: đầu rồng tràn ra ngoài ô) — CSS của trang là `object-fit: contain`
(`src/slot.css:220`) nên ảnh thu vào giữa ô, không bị bóp méo. Wild chỉ đứng **một ô** (TDATA: không ván nào có `K` phủ cả
cuộn), nên không khai `art.tall`.

## Huy hiệu

`badge: '/cc30/627/symbol-13.png'` — đầu rồng vàng, dấu riêng của game và ảnh duy nhất còn đọc được ở cỡ huy hiệu. Màu nhấn
`150, 46, 172` lấy từ nền tím của chính game (`Sprites/BG_Loading.jpg`, hue 292°), làm sáng lên cho đọc được trên nền tối của
trang. Bundle không có ảnh tên game rời (The Witcher có `Text_TheWitcher.png`; ở đây tên nằm trong nền loading), nên mục
`art.title` để trống.
