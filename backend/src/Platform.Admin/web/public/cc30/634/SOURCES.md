# Ảnh Sư Tử Hộ Vệ (gid 634, dịch vụ 9775) — nguồn trong client
Ngày: 2026-12-28 · Trạng thái: 🟢 HIỆN HÀNH — 12 ảnh chép **nguyên byte** từ bundle `ktek_slotv3_9775` cho trang admin của bản
(`src/Cc30SlotPage.tsx`, khai ở `src/cc30Slots.ts`). Cách làm cho một bản Ktek mới: `docs/cong/go88/THEM-SLOT-KTEK.md` §6.1.

- **Nguồn**: `C:\Hitclubgo88\Client\hitclub\assets\subgames\ktek_slotv3_9775/` (chỉ đọc). Mọi đường dẫn dưới đây tính từ thư
  mục đó. Bản Go88 (`Client/go88-m1/assets/subgames/ktek_slotv3_9775/`) **giống hệt**: đã `cmp` **cả 12 tệp nguồn** giữa hai
  cổng trước khi ghi, khớp từng byte.
- **Chép nguyên byte, chỉ đổi tên**: sha256 ghi ở đây = sha256 của tệp nguồn. Tổng **1.184.063 byte** (1.156 KB) — dưới trần
  ~1,5 MB một trang, nhưng là thư mục nặng nhất của họ (631 là 988 KB). Lý do ở mục "Vì sao ảnh 300×300" bên dưới.
- **Tên tệp = mã ký hiệu của server** (`Games.Slots.GuardianLions.GuardianLionsSymbols`) ⇒ trang không cần bảng tra: ô lưới
  mang mã, ảnh là `symbol-<mã>.png`.
- **Không chép gì in thương hiệu nhà vận hành cũ**: đã mở xem **cả 12 ảnh** (một tờ ảnh ghép), không ảnh nào có. Chữ duy nhất
  trên ảnh là chữ của chính game: `WILD`, `SCATTER` và tựa `GUARDIAN LIONS — GigaReel`.

## Mã nào là ảnh nào — bằng chứng

Client tra ảnh bằng **tên frame** chứ không bằng tên tệp: `SlotSymbolResourceManager.initAssets`
(`assets/scripts/T279/SlotSymbolResourceManager.ts:50-53`) đánh khoá mảng `symbolSfList` theo trường `symbolCode`, rồi
`getSymbolFrame(code)` (:32-33) trả về khung cho mã đó. Mảng `symbolSfList` ấy nằm trong **hai** prefab của bundle, cùng
component `21079MNFipJZbGw3Qgq/2T5`, và **hai bản khớp nhau từng uuid** cho mười mã server gửi:

- `_frompack/SymbolHistoryPrefab9775.prefab` — 11 mục: `2 3 4 5 6 7 8 9 A K KNT`;
- `_frompack/SymbolPrefab9775.prefab` — 12 mục: mười mã trên cộng `AD` và `KNT`.

Mỗi mục trỏ tệp bằng `__uuid__`, và uuid ấy giải ra tệp qua `subMetas` của `.png.meta` — bảng dưới ghi cả chuỗi đó.

Server gửi đúng những tên ấy: `GuardianLionsSymbols.NameOf`
(`backend/src/Games.Slots/GuardianLions/GuardianLionsSymbols.cs:191-204`) — Wild `"K"`, Scatter `"A"`, bốn con sư tử
`"2".."5"` và bốn chất bài `"6".."9"`.

🔴 **Chữ số của ký hiệu KHÔNG phải mã của server.** Client gọi con sư tử đỏ là `"2"` còn server gọi nó là mã `3`
(`RedLion`), vì mã 1 và 2 của server dành cho Wild và Scatter. Vì vậy `symbol-3.png` là con sư tử đỏ chứ không phải ô `"3"`
của client (con sư tử tím, ở `symbol-4.png`) — không phải lỗi đặt tên. Cột **frame** dưới đây là tên client, cột **mã** là
tên server.

**Hai mục của prefab KHÔNG chép**: `KNT` (`9775_K_NoText_6x6.png`, Wild không có chữ) và `AD` — server không bao giờ gửi
những tên ấy, `NameOf` không sinh ra chúng.

**Huy hiệu hệ số** (`mark.png`) không nằm trong `symbolSfList`: nó là tấm bia `Board_Multiply` mà chính trang lịch sử cược
của game vẽ lên ô mang huy hiệu (`_frompack/BetHistory.prefab`, nút `Board_Multiply`), đúng thứ `Cc30SlotGrid.Marks` đánh
dấu. Con số trên bia do client vẽ từ hệ số của lượt, nên ảnh là bia trống.

Tựa game lấy `9775_Logo_History.png` của `trang_12c67aed1` — bản mà trang lịch sử và cảnh chơi dùng (`_frompack/BetHistory.prefab`,
nút `9775_Logo_History`). Bundle còn một tệp **trùng tên** ở `trang_12d486637`, khác byte, chỉ cảnh tải `g9775-VI.fire` dùng:
đi qua uuid nên không lấy nhầm. Ảnh đọc là **"GUARDIAN LIONS — GigaReel"**; tên tiếng Việt "Sư Tử Hộ Vệ" là tên sảnh đặt
(`HistoryWords.ServiceOf(634)`), không có trong ảnh nào.

### Vì sao ảnh 300×300

Ký hiệu trên cuộn của bản này **là spine, không phải ảnh tĩnh** (`SymbolPrefab9775.prefab` có 5 `sp.Skeleton`), nên ảnh
phẳng duy nhất mà prefab khoá theo mã là bộ `_6x6` 300×300 — bộ mà client vẽ ở lịch sử cược. Bundle có thêm một bộ 200×200
ở `_autoatlas/trang_11013a490/` (nhẹ hơn bốn lần), nhưng nó chỉ xuất hiện trong cảnh `g9775L.fire` dưới dạng **mảng
`smallSymbolFrames` không mang mã** (`38d96vmZ5lHgoYLNNgS8pPa`): thứ tự mảng là thứ duy nhất nối nó với ký hiệu, đúng cái
bẫy §6.1 cấm tin. Vậy nên lấy bộ prefab khoá theo mã, dù nặng hơn.

## Bảng ảnh

Cột: **mã** = mã server · **frame** = tên frame client tra · **px** = rộng×cao · **byte** = cỡ tệp.

| Mã | Hình gì | Tệp | Nguồn | Frame | px | byte | sha256 |
|---|---|---|---|---|---|---|---|
| `1` | Wild — mặt sư tử vàng, chữ WILD | `symbol-1.png` | `_autoatlas/trang_1edd3784e/9775_K_6x6.png` | `K` | 300×300 | 137.645 | `88ed6ebe55d8101a35dc75010d449eca266ef2caf867b922b86ef3006c5ef717` |
| `2` | Scatter — bàn chân sư tử, chữ SCATTER | `symbol-2.png` | `_autoatlas/trang_1edd3784e/9775_A_6x6.png` | `A` | 300×300 | 132.331 | `404400f754a5d03d1dde3bc73119a01eeba03d23cc8ef34036bcc9b6c3246c1f` |
| `3` | Sư tử đỏ — ký hiệu đắt nhất | `symbol-3.png` | `_autoatlas/trang_1edd3784e/9775_2_6x6.png` | `2` | 300×300 | 117.274 | `a05c19c0320b080e0b5c46dd07b7722eda7cb43c6b1b01a3230f3c38f580b676` |
| `4` | Sư tử tím | `symbol-4.png` | `_autoatlas/trang_1edd3784e/9775_3_6x6.png` | `3` | 300×300 | 128.433 | `84b6068e47a5fd7d7b4a25d1daab61d938c9fe0c221fa4dd64fcf0fc41e70faf` |
| `5` | Sư tử ngọc | `symbol-5.png` | `_autoatlas/trang_1edd3784e/9775_4_6x6.png` | `4` | 300×300 | 114.593 | `65425540d2752f31824f5c43ca72837235887169fa78ca419e8093335592af49` |
| `6` | Sư tử trắng ngà | `symbol-6.png` | `_autoatlas/trang_1edd3784e/9775_5_6x6.png` | `5` | 300×300 | 110.491 | `b427d0c1a876d5533a2f4cd8cf65abe7520cd37746da65a0ee2db148eb1e6247` |
| `7` | Cơ | `symbol-7.png` | `_autoatlas/trang_1edd3784e/9775_6_6x6.png` | `6` | 300×300 | 78.182 | `2f33b794bfa60e5961bfafb60c93a7fab8b33d4a75e63fdf7dcb7e6d412962da` |
| `8` | Rô | `symbol-8.png` | `_autoatlas/trang_1edd3784e/9775_7_6x6.png` | `7` | 300×300 | 75.779 | `a0916cde245c74cbc1075be8c07d158879c387a1f2fb9fdc33273da2da07a3af` |
| `9` | Nhép | `symbol-9.png` | `_autoatlas/trang_1edd3784e/9775_8_6x6.png` | `8` | 300×300 | 74.788 | `f5377ef8e0d223406e4731e1d0034d66e3fec4e97de6fdde1d90a950efc1e62e` |
| `10` | Bích | `symbol-10.png` | `_autoatlas/trang_1edd3784e/9775_9_6x6.png` | `9` | 300×300 | 77.105 | `0951d6a970e4cb357afb222e29d30675fd9297f2996af2bddecd2cc969e270f1` |
| `—` | Huy hiệu hệ số (ô `Marks`) | `mark.png` | `_autoatlas/trang_1d6a6c0cf/Board_Multiply.png` | `Board_Multiply` | 122×122 | 9.379 | `a10aaa784d7ce1cbbce70baae52bfb604913f90326b7efddcb719840a0754411` |
| `—` | Chữ tựa "GUARDIAN LIONS GigaReel" | `title.png` | `_autoatlas/trang_12c67aed1/9775_Logo_History.png` | `9775_Logo_History` | 370×206 | 128.063 | `7263e42588c570d08504d6024145883ea12de865ea24fd9ab913cbc8e3e09978` |

Tổng: **1.184.063 byte** (1.156 KB).
