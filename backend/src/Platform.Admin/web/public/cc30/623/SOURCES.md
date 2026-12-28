# Ảnh Linh Châu Ất Tỵ (gid 623, dịch vụ 9848) — nguồn trong client
Ngày: 2026-12-28 · Trạng thái: 🟢 HIỆN HÀNH — 10 ảnh chép **nguyên byte** từ bundle `ktek_slot_9848` cho trang admin của bản
(`src/Cc30SlotPage.tsx`, khai ở `src/cc30Slots.ts`). Cách làm cho một bản Ktek mới: `docs/cong/go88/THEM-SLOT-KTEK.md` §6.1.

- **Nguồn**: `C:\Hitclubgo88\Client\hitclub\assets\subgames\ktek_slot_9848/_autoatlas/trang_1403a7310/` (chỉ đọc). Mọi đường
  dẫn ở cột "Nguồn" tính từ thư mục đó. Bản Go88 (`Client/go88-m1/assets/subgames/ktek_slot_9848/_autoatlas/trang_1403a7310/`)
  **giống hệt**: đã băm đối chiếu **cả mười** tệp, sha256 khớp từng cái một.
- **Chép nguyên byte, chỉ đổi tên**: sha256 ghi ở đây = sha256 của tệp nguồn. Tổng 373.409 byte; tệp lớn nhất 104.476 byte.
- **Tên tệp = mã ký hiệu của server** (`Games.Slots.LinhChau.LinhChauSymbols`) ⇒ trang không cần bảng tra: ô lưới mang mã, ảnh là
  `symbol-<mã>.png`.
- **Không chép gì in thương hiệu nhà vận hành cũ**: đã mở xem cả 10 ảnh, không ảnh nào có.

## Mã nào là ảnh nào — bằng chứng

Mã của server là **chỉ số trong `SYMBOL_NAME_LIST` + 1** (`scripts/T565/Config9848.js:96-101`:
`["2","3","4","5","6","7","8","9","K"]`, rồi `SYMBOL_NAME_LIST_FREE` thêm `"JP"` ở cuối ⇒ mã 10), đúng thứ tự
`LinhChauSymbols.Ingot … Jackpot`. Ảnh thì lấy từ mảng `symbols` của `_frompack/SlotSymbol9848.prefab`: mười uuid, tra qua
`.meta` ra mười khung `9848_2 … 9848_9`, `9848_JP`, `9848_K`.

🔴 **Mảng của prefab đảo hai mục cuối**: thứ tự của nó là `… 9848_9, 9848_JP, 9848_K`, nên chỉ số 8 là **JP** và chỉ số 9 là
**K** — ngược với `SYMBOL_NAME_LIST`. Bảng dưới tra theo **tên khung** (bỏ tiền tố `9848_` ra đúng tên server gửi), không theo
chỉ số của mảng; lấy theo chỉ số thì Wild và Cây Phát Tài đổi chỗ cho nhau.

Một chỗ nữa của bản dịch ngược: `cctool` tách tệp trùng tên sang thư mục con `2/`, nên `trang_1403a7310/9848_3.png` và
`trang_1403a7310/2/9848_3.png` là **hai tệp khác nhau** (một là ảnh nhoè lúc cuộn quay). Cột "Nguồn" ghi đúng tệp mà uuid của
prefab trỏ tới, không đoán theo tên.

## Bảng ảnh

Cột: **mã** = mã server · **frame** = tên frame client tra · **px** = rộng×cao · **byte** = cỡ tệp.

| Mã | Frame | Hình gì | Tệp | Nguồn | px | byte | sha256 |
|---|---|---|---|---|---|---|---|
| `1` | `2` | Thỏi vàng (5/4/3 cuộn: 80/40/20 xu) | `symbol-1.png` | `9848_2.png` | 220×220 | 37.433 | `da98ebd434307701f2a3f0ed02a8e9d4b2f92a8535f725bf9b4eab8604dd20bb` |
| `2` | `3` | Như ý — ngọc bội xanh (60/30/15) | `symbol-2.png` | `2/9848_3.png` | 220×220 | 30.746 | `9dd3dffffa22d4472d376abdeea1c9afbb33e93d5d768f6a6da64f0186e5b539` |
| `3` | `4` | Rắn ngọc trên thẻ bài (40/20/10) | `symbol-3.png` | `2/9848_4.png` | 220×220 | 33.673 | `1f835c38505df8bfbfca343e1fe7d5717c7d225aa560450a97c7e9a76147ea31` |
| `4` | `5` | Pháo xuân xanh (30/15/8) | `symbol-4.png` | `2/9848_5.png` | 220×220 | 35.393 | `e99f4a6a2c3e16f3c06087a9d7bdbd8dc03a812ea3ed1b8bd0e2434822b1995b` |
| `5` | `6` | Bao lì xì đỏ (20/10/5) | `symbol-5.png` | `2/9848_6.png` | 220×220 | 19.604 | `807bbab057a4b4e7d5bec8e9bcb23f294581c151cb1a6e368780e88692a8ce8d` |
| `6` | `7` | Nút thắt hồng kèm tua vàng (20/10/5) | `symbol-6.png` | `2/9848_7.png` | 220×220 | 21.787 | `8e905d5cec2927a0913cfff417e55927944cbfc34c53ef4b3ecdfd83bae74d08` |
| `7` | `8` | Dưa hấu (8/5/2) | `symbol-7.png` | `9848_8.png` | 220×220 | 22.302 | `3d641248f0e6062a397350271c5608c56732b7245104b4f410614c4affdb1c6a` |
| `8` | `9` | Quả quýt (8/5/2) | `symbol-8.png` | `2/9848_9.png` | 220×220 | 18.711 | `08640ccc43aa89331ee46c0f4453c5f798b5eb9ecc1b1dd297bd9d125ffdefe5` |
| `9` | `K` | Wild — rắn Ất Tỵ đội mũ. chữ WILD. đủ 5 cuộn trả 150 xu | `symbol-9.png` | `9848_K.png` | 220×220 | 49.284 | `25504b344f68fda3e7ee8e9bdc598514b7a70459c505ed4af6d6326c4c1af7e4` |
| `10` | `JP` | Cây Phát Tài — chữ JACKPOT. ba cây là nổ hũ | `symbol-10.png` | `9848_JP.png` | 240×240 | 104.476 | `807a56973832d8e6c39dbb20f455428b4beefaf6e1b2c0d31d462f4b9d53849c` |

Tổng: **373.409 byte** (364 KB) — dưới trần ~1,5 MB một trang.
