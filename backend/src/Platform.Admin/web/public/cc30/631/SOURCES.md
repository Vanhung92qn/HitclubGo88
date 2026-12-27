# Ảnh Nhịp Điệu Sân Cỏ (gid 631, dịch vụ 9710) — nguồn trong client
Ngày: 2026-12-27 · Trạng thái: 🟢 HIỆN HÀNH — 16 ảnh chép **nguyên byte** từ bundle `ktek_slotv3_9710` cho trang admin của bản
(`src/Cc30SlotPage.tsx`, khai ở `src/cc30Slots.ts`). Cách làm cho một bản Ktek mới: `docs/cong/go88/THEM-SLOT-KTEK.md` §6.1.

- **Nguồn**: `C:\Hitclubgo88\Client\hitclub\assets\subgames\ktek_slotv3_9710/` (chỉ đọc). Mọi đường dẫn dưới đây tính từ thư
  mục đó. Bản Go88 (`Client/go88-m1/assets/subgames/ktek_slotv3_9710/`) **giống hệt**: đã so `cmp` bốn tệp
  `_autoatlas/trang_191ae6a91/9710_2_c2913d57.png`, `…/9710_K1_Expand.png`, `_autoatlas/trang_15fa40493/9710_Logo.png` và
  `_frompack/SymbolPrefab9710.prefab` — khớp từng byte cả bốn.
- **Chép nguyên byte, chỉ đổi tên**: sha256 ghi ở đây = sha256 của tệp nguồn. Tổng **1.012.051 byte** (988 KB) — dưới trần
  ~1,5 MB một trang.
- **Tên tệp = mã ký hiệu của server** (`Games.Slots.PitchRhythm.PitchRhythmSymbols`) ⇒ trang không cần bảng tra: ô lưới mang
  mã, ảnh là `symbol-<mã>.png`.
- **Không chép gì in thương hiệu nhà vận hành cũ**: đã mở xem cả 16 ảnh, không ảnh nào có.

## Mã nào là ảnh nào — bằng chứng

Client tra ảnh bằng **tên frame** chứ không bằng tên tệp: `SlotSymbolResourceManager.initAssets`
(`assets/scripts/T279/SlotSymbolResourceManager.ts:49-55`) đánh khoá mảng `symbolSfList` theo trường `symbolCode`, rồi
`getSymbolFrame(code)` (:30) trả về khung cho mã đó. Mảng `symbolSfList` ấy nằm trong prefab
`_frompack/SymbolPrefab9710.prefab` (component `21079MNFipJZbGw3Qgq/2T5`) và có **18 mục**: `2 3 4 5 6 7 8 9 J Q A K K1 K2 K3
K1_EX K2_EX K3_EX`. Mỗi mục trỏ tệp bằng `__uuid__`, và uuid ấy giải ra tệp qua `subMetas` của `.png.meta` — bảng dưới ghi cả
chuỗi đó.

Server gửi đúng những tên ấy: `PitchRhythmSymbols.NameOf`
(`backend/src/Games.Slots/PitchRhythm/PitchRhythmSymbols.cs:191-208`) — `Shirt` → `"2"`, … `Queen` → `"Q"`, `Scatter` → `"A"`,
`SubWild` → `"K"`, `Maple` → `"K1"`, `Zayu` → `"K2"`, `Clutch` → `"K3"`.

🔴 **Chữ trên ảnh không phải mã.** Bốn ký hiệu rẻ nhất vẽ là các lá bài **A, K, Q, J**, nhưng mã client của chúng là `"8"`,
`"9"`, `"J"`, `"Q"` theo đúng thứ tự đó (`Sprites/9710_Info_6.png`, bảng trả của chính game). Vì vậy `symbol-9.png` là chữ
**Q** còn `symbol-10.png` là chữ **J** — không phải lỗi đặt tên.

Ba Linh Vật lấy ảnh **phủ cả cuộn** (`K1_EX`, `K2_EX`, `K3_EX`), không lấy ảnh một ô: chúng luôn phủ hết cuộn của mình, nên
trang vẽ một ảnh cao bằng bốn ô (`art.tall`). Ảnh một ô (`9710_K1.png`…) không chép, đỡ 136 KB.

## Bảng ảnh

Cột: **mã** = mã server · **frame** = tên frame client tra · **px** = rộng×cao · **byte** = cỡ tệp.

| Mã | Hình gì | Tệp | Nguồn | Frame | px | byte | sha256 |
|---|---|---|---|---|---|---|---|
| `1` | Áo đỏ (ký hiệu đắt nhất) | `symbol-1.png` | `_autoatlas/trang_191ae6a91/9710_2_c2913d57.png` | `2` | 200x200 | 38.379 | `537992fafa86a7828cbccb09011640694e6b773c8f4d482bb2dc6e2124bd9dc4` |
| `2` | Găng thủ môn | `symbol-2.png` | `_autoatlas/trang_191ae6a91/9710_3.png` | `3` | 200x200 | 41.353 | `78d2e3f9cf8e00d3db4f496d4b9d64fd76bfa4ed55b824af1ae6484bb7eca69a` |
| `3` | Giày đinh | `symbol-3.png` | `_autoatlas/trang_191ae6a91/9710_4_f23c49bd.png` | `4` | 200x200 | 38.911 | `f8c94fdc46404f0e402ac2f6448db93713f39c5b5ad79609330b5eecce18cfb9` |
| `4` | Thẻ đỏ (ví thẻ) | `symbol-4.png` | `_autoatlas/trang_191ae6a91/9710_5.png` | `5` | 200x200 | 18.244 | `f128ccdde4e0977326f006e57e433140378f503480588d41245f662723d5d793` |
| `5` | Bình nước | `symbol-5.png` | `_autoatlas/trang_191ae6a91/9710_6.png` | `6` | 200x200 | 18.212 | `c54e67e5f2d7be10084afa79ab6ba0115f0b2f64d38a3516261a3969b78af1bf` |
| `6` | Còi trọng tài | `symbol-6.png` | `_autoatlas/trang_191ae6a91/9710_7_dc743050.png` | `7` | 200x200 | 15.509 | `7d779a3cf0f2817d2e02d4983050531638dd5a740b575adb1815e53d0e31b26b` |
| `7` | Chữ **A** đỏ | `symbol-7.png` | `_autoatlas/trang_191ae6a91/9710_8_96705255.png` | `8` | 160x160 | 10.444 | `f8a730e302f1cc549b403fe36d805da26c7fa3cb5dac4ed0e1cb05bf411a241b` |
| `8` | Chữ **K** tím | `symbol-8.png` | `_autoatlas/trang_191ae6a91/9710_9.png` | `9` | 160x160 | 11.092 | `67739e1eb15abc6f90a28fd54335c3ec97219a521d6bffb95ab38e3913179b27` |
| `9` | Chữ **Q** xanh dương | `symbol-9.png` | `_autoatlas/trang_191ae6a91/9710_J.png` | `J` | 160x160 | 11.494 | `dfe75d2e396febd92fb31e60117ce45c5844558b83bba92823399f06ea1dad1a` |
| `10` | Chữ **J** xanh lá | `symbol-10.png` | `_autoatlas/trang_191ae6a91/9710_Q.png` | `Q` | 160x160 | 8.479 | `4cf844327d39781f67aa9e6d23a2807ee0b9d5b8a7b5baa8bb965894042710e9` |
| `11` | Scatter — bóng lửa, có chữ SCATTER | `symbol-11.png` | `_autoatlas/trang_191ae6a91/9710_A.png` | `A` | 220x220 | 43.921 | `3a3cbe178d3b514f21f09c35a0a2ba7b5b51e5a385b7ba8d4c5efef6fc7e37ea` |
| `12` | Wild phụ — huy chương vàng, chữ WILD | `symbol-12.png` | `_autoatlas/trang_191ae6a91/9710_K.png` | `K` | 240x240 | 62.088 | `c2b85c0420a693469aaf14db6b3e06ac300ccc1b1bb6d2b45a1fd37d34511441` |
| `13` | Maple (hươu đỏ) phủ cả cuộn | `symbol-13.png` | `_autoatlas/trang_191ae6a91/9710_K1_Expand.png` | `K1_EX` | 274x680 | 172.371 | `887e8a8f37aaa6c4e1f9e02dc17af75ae64ea2682ef51152b5d15e4f070230da` |
| `14` | Zayu (báo xanh lá) phủ cả cuộn | `symbol-14.png` | `_autoatlas/trang_191ae6a91/9710_K2_Expand.png` | `K2_EX` | 274x680 | 172.044 | `37b826b2dd7d100db3d1d935e095382a78595ae1199c86b02d43cf035d4060bc` |
| `15` | Clutch (đại bàng xanh dương) phủ cả cuộn | `symbol-15.png` | `_autoatlas/trang_191ae6a91/9710_K3_Expand.png` | `K3_EX` | 274x680 | 165.687 | `4aebf10b85d709872e1a8d02c578166b4dd4a37fd9cc5059c94e86c4c02ac61e` |
| `—` | Chữ tựa "NHỊP ĐIỆU SÂN CỎ" | `title.png` | `_autoatlas/trang_15fa40493/9710_Logo.png` | — | 502x316 | 183.823 | `0fc243a81f4833a93f61620ad76737cbb8e40d93151164d04bfdd8fd472a913e` |

Tổng: **1.012.051 byte** (988 KB).
