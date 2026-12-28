# Ảnh Khủng Long (gid 633, dịch vụ 9809) — nguồn trong client
Ngày: 2026-12-28 · Trạng thái: 🟢 HIỆN HÀNH — 31 ảnh chép **nguyên byte** từ bundle `ktek_slotv3_9809` cho trang admin của bản
(`src/Cc30SlotPage.tsx`, khai ở `src/cc30Slots.ts`). Cách làm cho một bản Ktek mới: `docs/cong/go88/THEM-SLOT-KTEK.md` §6.1.

- **Nguồn**: `C:\Hitclubgo88\Client\hitclub\assets\subgames\ktek_slotv3_9809/` (chỉ đọc). Mọi đường dẫn dưới đây tính từ thư
  mục đó. Bản Go88 (`Client/go88-m1/assets/subgames/ktek_slotv3_9809/`) **giống hệt**: kịch bản chép đã so **từng byte cả 26 tệp
  nguồn** giữa hai cổng trước khi ghi, khớp hết.
- **Chép nguyên byte, chỉ đổi tên**: sha256 ghi ở đây = sha256 của tệp nguồn. Tổng **344.119 byte** (336 KB) — dưới trần
  ~1,5 MB một trang.
- **Tên tệp = mã ký hiệu của server** (`Games.Slots.KhungLong.KhungLongSymbols`) ⇒ trang không cần bảng tra: ô lưới mang mã,
  ảnh là `symbol-<mã>.png`.
- **Không chép gì in thương hiệu nhà vận hành cũ**: đã mở xem **cả 31 ảnh** (một tờ ảnh ghép), không ảnh nào có. Chữ duy nhất
  trên ảnh là chữ của chính game: `WILD`, `SCATTER` và tựa `AGE OF DINOSAURS`.

## Mã nào là ảnh nào — bằng chứng

Client tra ảnh bằng **tên frame** chứ không bằng tên tệp: `SlotSymbolResourceManager.initAssets`
(`assets/scripts/T279/SlotSymbolResourceManager.ts:49-55`) đánh khoá mảng `symbolSfList` theo trường `symbolCode`, rồi
`getSymbolFrame(code)` (:30) trả về khung cho mã đó. Mảng `symbolSfList` ấy nằm trong prefab
`_frompack/SymbolHistoryPrefab9809.prefab` (component `21079MNFipJZbGw3Qgq/2T5`) và có **32 mục**: `2 2O 2P 2Q 3 3O 3P 3Q 4 4O
4P 4Q 5 5O 5P 5Q A F1 F2 F3 F4 K M H F33 K2 K3 K4 K5 K1 F33 E`. Mỗi mục trỏ tệp bằng `__uuid__`, và uuid ấy giải ra tệp qua
`subMetas` của `.png.meta` — bảng dưới ghi cả chuỗi đó.

Server gửi đúng những tên ấy: `KhungLongSymbols.NameOf`
(`backend/src/Games.Slots/KhungLong/KhungLongSymbols.cs`) — bốn con khủng long là `"2".."5"`, thức ăn là chữ số của màu cộng
`O`/`P`/`Q` cho ba cấp, Wild `"K"`, Scatter `"A"`, bốn ô đặc biệt `"F1".."F4"`, ô đã dọn `"E"`, núi lửa đang phun
`"F33-<n>"` và hệ số `"M-<n>"`.

🔴 **Chữ số của màu KHÔNG phải thứ tự giá trị.** `"2"` là T-Rex, thịt của nó là thức ăn ĐẮT nhất; `"3"` là Prota, lá của nó rẻ
nhất. Vì vậy `symbol-5.png` (thịt cấp 1) trả 5 xu còn `symbol-8.png` (lá cấp 1) trả 1 xu — không phải lỗi đặt tên.

🔴 **Sáu mã hệ số dùng CHUNG một ảnh.** Prefab chỉ có một mục `M`: tấm bia đá trống, còn con số do client vẽ lên từ chính mã
(`T461/GameDataStore9809.ts:230-234` đọc số sau dấu `-`). Trang admin vẽ `symbol-<mã>.png` nên sáu tệp `symbol-25.png` …
`symbol-30.png` là **sáu bản sao của cùng một ảnh nguồn**, mỗi tệp một hệ số, và tên trong `cc30Slots.ts` nói rõ ×3 … ×99.

**Sáu mục của prefab KHÔNG chép**: `H`, `K1` (`9809_Static_TriggeredWild.png`), `K2`, `K3`, `K4`, `K5` và mục `F33` đầu tiên
(nó trỏ lại đúng tệp của `F3`). Server không bao giờ gửi những tên ấy — `NameOf` không sinh ra chúng — nên trang không cần
chúng; bỏ đi đỡ 115 KB.

Tựa game lấy `9809_Logo_History.png` (logo trên trang lịch sử của chính game). Ảnh đọc là **"AGE OF DINOSAURS"**; tên tiếng
Việt "Khủng Long" là tên sảnh đặt (`HistoryWords.ServiceOf(633)`), không có trong ảnh nào.

## Bảng ảnh

Cột: **mã** = mã server · **frame** = tên frame client tra · **px** = rộng×cao · **byte** = cỡ tệp.

| Mã | Hình gì | Tệp | Nguồn | Frame | px | byte | sha256 |
|---|---|---|---|---|---|---|---|
| `1` | T-Rex — khủng long đỏ, ăn thịt | `symbol-1.png` | `_autoatlas/trang_188a84a26/9809_2.png` | `2` | 110x110 | 9.609 | `f4a2bc33bf0956d4f7f238b07a8fcd95ea6405bae7ba6843e7e5c8854c4ad3b0` |
| `2` | Prota — khủng long xanh lá, ăn lá | `symbol-2.png` | `_autoatlas/trang_188a84a26/9809_3.png` | `3` | 120x120 | 10.888 | `864a96bd553c7f28de18ff17c592a90312727d749c13e3be32c0a0a5e904aa34` |
| `3` | Pisou — khủng long xanh dương, ăn cá | `symbol-3.png` | `_autoatlas/trang_188a84a26/9809_4.png` | `4` | 116x116 | 9.367 | `4e9c1d33c0b1f8b58467ff062139cd4bf96d8cc90c609e5559ed63ed0b053e8a` |
| `4` | Terou — khủng long vàng, ăn quả | `symbol-4.png` | `_autoatlas/trang_188a84a26/9809_5.png` | `5` | 120x120 | 9.549 | `b1ecb56615fcd1ee81445903e0fd5d13fdf1ba87b9fab64c6a612535227750f2` |
| `5` | Thịt cấp 1 (5 xu một ô) | `symbol-5.png` | `_autoatlas/trang_188a84a26/9809_2O.png` | `2O` | 68x68 | 4.555 | `23c17aa263693c947f260ec8ecf5fbec6838d73a38d387b08d1b3cc4eaa3ef59` |
| `6` | Thịt cấp 2 (10 xu một ô) | `symbol-6.png` | `_autoatlas/trang_188a84a26/9809_2P.png` | `2P` | 78x78 | 4.988 | `a00a7e6c37501fcd3cc1a942578ae005f246e703b2a7b7df4a4a979a5805ee3e` |
| `7` | Thịt cấp 3 (20 xu một ô) | `symbol-7.png` | `_autoatlas/trang_188a84a26/9809_2Q.png` | `2Q` | 80x80 | 5.925 | `ae63342b54014e829a115be025e24e8cd34491cd51df6cdc44e96153a1f53b63` |
| `8` | Lá cấp 1 (1 xu một ô) | `symbol-8.png` | `_autoatlas/trang_188a84a26/9809_3O.png` | `3O` | 74x74 | 4.645 | `6f47686850d0361b72526a67cdc3d19f7749ced701ad36bd9f1b09223d42c801` |
| `9` | Lá cấp 2 (3 xu một ô) | `symbol-9.png` | `_autoatlas/trang_188a84a26/9809_3P.png` | `3P` | 84x84 | 5.715 | `8fe1519078e630714377a7021e9ef64b3a5b2d5c51c8ff4057d0d79106275bad` |
| `10` | Lá cấp 3 (5 xu một ô) | `symbol-10.png` | `_autoatlas/trang_188a84a26/9809_3Q.png` | `3Q` | 94x94 | 6.670 | `6de0a3125e9a83f34361a6162e2dcfdd99c1c91b5930dcf3e277c3e43cebf0fc` |
| `11` | Cá cấp 1 (2 xu một ô) | `symbol-11.png` | `_autoatlas/trang_188a84a26/9809_4O.png` | `4O` | 68x68 | 4.200 | `e8800b57c622d484f1195b532d856dd1ea74fa8271b7aaf374c99949afff41ca` |
| `12` | Cá cấp 2 (5 xu một ô) | `symbol-12.png` | `_autoatlas/trang_188a84a26/9809_4P.png` | `4P` | 82x82 | 4.476 | `f5b2812b7755052b14d7c728af3a8606b8bce610b99e9397cbdad4a3bd7a47fa` |
| `13` | Cá cấp 3 (10 xu một ô) | `symbol-13.png` | `_autoatlas/trang_188a84a26/9809_4Q.png` | `4Q` | 88x88 | 5.292 | `97afc976501b5c0ecb336b6d289864c59246e9f4c3dc656a67a272d0a6386a46` |
| `14` | Quả cấp 1 (3 xu một ô) | `symbol-14.png` | `_autoatlas/trang_188a84a26/9809_5O.png` | `5O` | 80x80 | 5.063 | `ba0ea50091a8e95d00fea6f70f3be171d253f249b1ce15701f1de1e3fa2af485` |
| `15` | Quả cấp 2 (8 xu một ô) | `symbol-15.png` | `_autoatlas/trang_188a84a26/9809_5P.png` | `5P` | 80x80 | 5.873 | `afbf7375d0f358765515cfaa6a09617176bf7b2672c24fda4ba6e96a79fdd77d` |
| `16` | Quả cấp 3 (15 xu một ô) | `symbol-16.png` | `_autoatlas/trang_188a84a26/9809_5Q.png` | `5Q` | 88x88 | 6.723 | `032cec1c43b52a0401297e8a7ea598be380c85b8fbfcbf01354d9035ad6bed33` |
| `17` | Wild — thay mọi thức ăn, mang màu con ăn nó | `symbol-17.png` | `_autoatlas/trang_188a84a26/9809_K.png` | `K` | 126x126 | 23.609 | `ad36c7969bdb3b3cf6ae99c6c6c5cb7352e23b2a925b0c3bd3408c725fa6f1fb` |
| `18` | Scatter — đủ 3 cái: 5 vòng miễn phí | `symbol-18.png` | `_autoatlas/trang_188a84a26/9809_A.png` | `A` | 118x118 | 11.712 | `ce291a110706a682f9e1b72a60c5253506636279112cdacba874f8ae6b076760` |
| `19` | Mây mưa — ăn vào: thức ăn của chính con đó lên một cấp | `symbol-19.png` | `_autoatlas/trang_188a84a26/9809_F1.png` | `F1` | 116x116 | 14.762 | `5433bee7559b29e3a285bf643550987b474ac125337c888f68e70f03f46675d1` |
| `20` | Mây giông — ăn vào: CẢ BỐN loại thức ăn lên một cấp | `symbol-20.png` | `_autoatlas/trang_188a84a26/9809_F2.png` | `F2` | 116x116 | 15.678 | `09e2855d95926d44cfb7c8ea6d43def106346c3083745a71d1a7895a1970542a` |
| `21` | Núi lửa — ăn vào: bắt đầu phun thay vì biến mất | `symbol-21.png` | `_autoatlas/trang_188a84a26/9809_F3.png` | `F3` | 130x130 | 10.372 | `3b7ef968ece6a788f0c4283045a882a9ed89057f6a1d91844b809b0fa44f62c0` |
| `22` | Bão — ăn vào: đổi vài ô thành thức ăn của con đó hoặc thành ô đặc biệt | `symbol-22.png` | `_autoatlas/trang_188a84a26/9809_F4.png` | `F4` | 116x116 | 10.436 | `880c4cfbce54becc052d8014413c1bfb6e49ccfbf8c4b0c2a2e3c9e7e5a6c282` |
| `23` | Núi lửa đang phun — lần rơi sau nó nổ, dọn các ô quanh nó và làm bàn to ra | `symbol-23.png` | `_autoatlas/trang_188a84a26/9809_F33.png` | `F33` | 145x122 | 32.057 | `7327729c570d73e41e642cd7891c94a845472f3fe4a1846637d6bcf0944b0e3a` |
| `24` | Ô đã dọn, chưa có gì rơi xuống | `symbol-24.png` | `_autoatlas/trang_188a84a26/9809_EMP.png` | `E` | 23x25 | 1.283 | `3824ceec4d18be242165d1eca14ba7d6bc921f072eb929a4bf4c44b24727b1f8` |
| `25` | Hệ số — trả thẳng ×3 tổng cược | `symbol-25.png` | `_autoatlas/trang_188a84a26/9809_M.png` | `M` | 102x102 | 9.472 | `99a775e1807e86af7e385f3fe7096422f0f3deffa103b13a57248b4b99cad10f` |
| `26` | Hệ số — trả thẳng ×5 tổng cược | `symbol-26.png` | `_autoatlas/trang_188a84a26/9809_M.png` | `M` | 102x102 | 9.472 | `99a775e1807e86af7e385f3fe7096422f0f3deffa103b13a57248b4b99cad10f` |
| `27` | Hệ số — trả thẳng ×10 tổng cược | `symbol-27.png` | `_autoatlas/trang_188a84a26/9809_M.png` | `M` | 102x102 | 9.472 | `99a775e1807e86af7e385f3fe7096422f0f3deffa103b13a57248b4b99cad10f` |
| `28` | Hệ số — trả thẳng ×20 tổng cược | `symbol-28.png` | `_autoatlas/trang_188a84a26/9809_M.png` | `M` | 102x102 | 9.472 | `99a775e1807e86af7e385f3fe7096422f0f3deffa103b13a57248b4b99cad10f` |
| `29` | Hệ số — trả thẳng ×50 tổng cược | `symbol-29.png` | `_autoatlas/trang_188a84a26/9809_M.png` | `M` | 102x102 | 9.472 | `99a775e1807e86af7e385f3fe7096422f0f3deffa103b13a57248b4b99cad10f` |
| `30` | Hệ số — trả thẳng ×99 tổng cược | `symbol-30.png` | `_autoatlas/trang_188a84a26/9809_M.png` | `M` | 102x102 | 9.472 | `99a775e1807e86af7e385f3fe7096422f0f3deffa103b13a57248b4b99cad10f` |
| `—` | Chữ tựa "KHỦNG LONG" | `title.png` | `_autoatlas/trang_11ecfde09/9809_Logo_History.png` | `—` | 307x135 | 63.840 | `42ad74bf3a958c44deae50e411a1e97eff4753bf65f6a0365a50cb932934313b` |

Tổng: **344.119 byte** (336 KB).
