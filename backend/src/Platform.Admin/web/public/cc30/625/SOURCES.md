# Ảnh Sơn Tinh Thuỷ Tinh (gid 625, dịch vụ 9999) — nguồn trong client
Ngày: 2026-12-27 · Trạng thái: 🟢 HIỆN HÀNH — 15 ảnh **cắt từ atlas** của bundle `ktek_slot_9999` cho trang admin của bản
(`src/Cc30SlotPage.tsx`, khai ở `src/cc30Slots.ts`). Cách làm cho một bản Ktek mới: `docs/cong/go88/THEM-SLOT-KTEK.md` §6.1.

- **Nguồn**: `C:\Hitclubgo88\Client\hitclub\assets\subgames\ktek_slot_9999/` (chỉ đọc). Mọi đường dẫn dưới đây tính từ thư mục đó.
- 🔴 **Không chép nguyên byte được** — bản này khác Witcher 9985: ký hiệu tĩnh của nó **không có tệp PNG riêng**, chúng nằm đóng
  gói trong **một** tấm `_atlas/staticSymbols.png` (958×290). Nên 15 ảnh ở đây là **ảnh cắt** từ tấm ấy theo đúng khung mà
  `_atlas/staticSymbols.plist` ghi, không xoay (`rotated: false`), không lệch (`offset: {0,0}`), không cắt mép
  (`sourceSize` = `frame` ở cả 15 khung — kịch bản cắt **khẳng định** cả ba điều này). sha256 ở bảng dưới là **của tệp cắt ra**,
  không phải của tệp nguồn (nguồn chỉ có một: tấm atlas).
- **Tên tệp = mã ký hiệu của server** (`Games.Slots.SonTinhThuyTinh.SonTinhThuyTinhSymbols`) ⇒ trang không cần bảng tra: ô lưới
  mang mã, ảnh là `symbol-<mã>.png`.
- **Không chép gì in thương hiệu nhà vận hành cũ**: đã mở xem cả 15 ảnh (bảng ảnh ghép), không ảnh nào có.

## Mã nào là ảnh nào — bằng chứng

Client không tra ảnh bằng tên tệp mà bằng **tên frame** trong mảng `symbols` của prefab `_frompack/SlotSymbol9999b.prefab`
(`scripts/T543/SlotSymbol9999b.js`, kế thừa `scripts/T331/SlotSymbol.js`: `changeToSymbol(t)` lấy `this.assets[t]`, mà `assets` là
mảng ấy đánh khoá theo tên frame — `convertAssetArrayToObject`, `scripts/T249/utils.js`). Mảng ấy có 15 uuid, và **cả 15 tra ra
`_atlas/staticSymbols.plist`** (subMeta), theo thứ tự: `2 3 4 5 6 7 8 9 10 A J KMN KST KTT R`.

🔴 **Đừng lấy `Sprites/*.png`**: mảng **`blurSymbols`** của chính prefab ấy mới là 15 tệp rời, tức ảnh **nhoè lúc cuộn quay** —
`Sprites/_9/2.png`, `Sprites/_13/3.png`, … `Sprites/KMN.png`, `Sprites/KST.png`, `Sprites/KTT.png`, `Sprites/_2/R.png`. Tên trùng
y hệt frame tĩnh nên **rất dễ chép nhầm** (đã thử: `Sprites/_9/2.png` là một vệt nhoè dọc, không phải Vua Hùng).

Server gửi đúng tên frame: `SonTinhThuyTinhSymbols.NameOf` (`backend/src/Games.Slots/SonTinhThuyTinh/SonTinhThuyTinhSymbols.cs:151-167`)
— `King` → `"2"`, … `Crab` → `"J"`, `Wild` → `"K"`, `Scatter` → `"A"`, `Bonus` → `"R"`. Nên **mã ⇄ frame ⇄ khung atlas** là một dây
liền; bảng dưới ghi cả ba.

Một chỗ **ba ảnh một mã**:

- **`K` (Wild, mã 11)**: server chỉ có **một** mã Wild và gửi `"K"`; client chọn ảnh **theo cuộn** —
  `scripts/T543/SlotReelTransformSymbol9999b.js:19` (`n = 1 == e ? "KST" : 3 == e ? "KTT" : "KMN"`), và `Config9999b.js:71-82`
  (`SYMBOL_NAME_LIST` / `SYMBOL_NAME_LIST_FREE`, một dòng một cuộn) ghi y hệt: cuộn 1 `KST`, cuộn 3 `KTT`, ba cuộn còn lại `KMN`.
  Trang admin làm y hệt bằng `art.swapped` — `symbol-11.png` Mị Nương, `symbol-11b.png` Sơn Tinh (cuộn 1), `symbol-11c.png`
  Thuỷ Tinh (cuộn 3). Đúng hai cuộn ấy là hai cuộn phủ Wild cả cuộn (`SonTinhThuyTinhReels.IsBigWildReel`), nên `art.tall: [11]`
  vẽ **một ảnh cao** ở đó, như game vẽ.
- 🔴 **Game phủ cuộn bằng Spine, không bằng PNG**: `Spines/STTT_Symbol_SonTinh_Wild_3o` và `…_ThuyTinh_Wild_3o` ("3o" = 3 ô) là
  **bộ xương** nhiều mảnh rời (`Axe Heat`, `BG`, `Dust`, `Arm Left`…), không có một khung tĩnh nào lấy ra được. Ghép lại thì là
  **vẽ mới**, không phải chép — nên ô cao ở trang admin dùng chính ảnh tĩnh của nhân vật ấy (`object-fit: contain`, `slot.css:220`),
  căn giữa trong ô cao ba hàng. Đây là chỗ trang **không** giống hệt game, và là chỗ duy nhất.
- **Không có ảnh chữ tựa game** trong bundle (bảng hiệu ở sảnh nằm ngoài bundle) ⇒ khối `art` **không có** `title`.
- **Không có ký hiệu phụ** (bản này không đánh dấu ô nào) ⇒ **không có** `mark`.

## Bảng ảnh

Cột: **mã** = mã server · **frame** = tên frame client tra · **khung** = `x,y w×h` trong `_atlas/staticSymbols.png` · **byte** = cỡ
tệp cắt ra · **sha256** = của tệp cắt ra.

| Mã | Hình gì | Tệp | Frame | Khung trong atlas | byte | sha256 |
|---|---|---|---|---|---|---|
| `1` | Vua Hùng | `symbol-1.png` | `2` | `120,126 112×129` | 24.636 | `5ffa8d2e69b28ad626b5989dccd891932dac904361e24089ada0be7978fccdcc` |
| `2` | Voi | `symbol-2.png` | `3` | `0,126 120×126` | 25.010 | `78014430fa721d39a8705e3d46b02dda1e949a0a00ad5d56d1b9e0ced60b5b20` |
| `3` | Ngựa | `symbol-3.png` | `4` | `587,0 116×123` | 22.744 | `3bfc313521371b95e3b45f038eba03a0bce66bb29736a53666f94ed877a6a3fb` |
| `4` | Gà | `symbol-4.png` | `5` | `474,0 113×119` | 23.048 | `a63af785a5483790f87e5989fe2d0b87130cb089a075dad4c2e9820011199392` |
| `5` | Hổ | `symbol-5.png` | `6` | `238,0 117×116` | 22.512 | `179ef24e9968b837d0b4766d79899adc6ca24894c38b604e0b5167822769dcb7` |
| `6` | Gấu | `symbol-6.png` | `7` | `703,0 128×124` | 24.923 | `48d0e1c0f7dd0da54cabdcbccac36424dc62d47e29ae2cd391aa5a202958dcf4` |
| `7` | Bánh chưng | `symbol-7.png` | `8` | `121,0 117×95` | 15.392 | `c38a5e3c14c58dedd20d35c03abbb36caafbd581fa1a43ece1d08e13ded9feb7` |
| `8` | Gạo nếp | `symbol-8.png` | `9` | `0,0 121×76` | 13.714 | `0cbb1247b8a64cfbfdbf66b15a97c5c142b30f3df1f1dadc22fdbc05c95bf890` |
| `9` | Cá | `symbol-9.png` | `10` | `831,0 122×126` | 20.956 | `e158796ddcb131e85493c77820db2abf28d6c6aeb84f470497ab1785ada9b8c0` |
| `10` | Cua | `symbol-10.png` | `J` | `355,0 119×118` | 22.276 | `ee9cdfd6026cd720e01b2295aece4416273058b025fc83bd9d414e32da7d5044` |
| `11` | Wild Mị Nương. chữ WILD | `symbol-11.png` | `KMN` | `689,126 134×163` | 32.860 | `ed3396a77cbb3920cf0d3dd220a8634f06ab524158f93d6f177195e07bc24433` |
| `11 ở cuộn 1` | Wild Sơn Tinh. chữ WILD | `symbol-11b.png` | `KST` | `554,126 135×159` | 33.696 | `7e6496654261b4af54e6d5b0b06d63997d3debd7187a3b0aac6f872f64a4d90a` |
| `11 ở cuộn 3` | Wild Thuỷ Tinh. chữ WILD | `symbol-11c.png` | `KTT` | `823,126 135×164` | 30.656 | `5123c213ffe635a51b4dcadfc4d9b7dc087822c16429a9406e7f053978878279` |
| `12` | Scatter — Sơn Tinh và Thuỷ Tinh. chữ SCATTER | `symbol-12.png` | `A` | `232,126 155×138` | 37.304 | `96fe5374eb927bea5da01fa36cbf1eaf5f82d2d26d9ce795463bd91ff32325ea` |
| `13` | Bonus — rương báu. chữ BONUS | `symbol-13.png` | `R` | `387,126 167×139` | 32.250 | `5693c91f9d49894ae887cbb47bd583bcda9be840e480509d172010b7bcd7e0cb` |

Tổng: **381.977 byte** (373 KB) — dưới trần ~1,5 MB một trang.

## Lệnh cắt lại (chạy từ `backend/src/Platform.Admin/web/public`)

```bash
python -B -c "
import plistlib, hashlib
from PIL import Image
src = r'C:/Hitclubgo88/Client/hitclub/assets/subgames/ktek_slot_9999/_atlas'
d = plistlib.load(open(src + '/staticSymbols.plist', 'rb'))
sheet = Image.open(src + '/staticSymbols.png').convert('RGBA')
names = {'2':'symbol-1','3':'symbol-2','4':'symbol-3','5':'symbol-4','6':'symbol-5','7':'symbol-6','8':'symbol-7','9':'symbol-8','10':'symbol-9','J':'symbol-10','KMN':'symbol-11','A':'symbol-12','R':'symbol-13','KST':'symbol-11b','KTT':'symbol-11c'}
nums = lambda s: [int(x) for x in s.replace('{','').replace('}','').split(',')]
for frame, out in names.items():
    v = d['frames'][frame]
    x, y, w, h = nums(v['frame'])
    assert v['rotated'] is False and nums(v['offset']) == [0, 0] and nums(v['sourceSize']) == [w, h], frame
    p = 'cc30/625/' + out + '.png'
    sheet.crop((x, y, x + w, y + h)).save(p)
    print(p, f'{w}x{h}', hashlib.sha256(open(p,'rb').read()).hexdigest())"
```

**Màu `accent` `'32, 120, 192'`**: màu xanh nước nhiều nhất của chính `symbol-11c.png` (Thuỷ Tinh) ở độ bão hoà > 0,4 và sáng > 0,45
— cũng là màu nền sau cuộn ở `Sprites/BG-MainScreen.jpg`. Không lấy màu vàng của khung game (`Sprites/Khung-Main.png`, ~`176,128,64`)
vì ô ăn tiền của trang đã tô vàng hệ thống (`--sl-gold`, `slot.css:221`) — hai thứ vàng chồng nhau thì không còn thấy ô nào ăn tiền.
